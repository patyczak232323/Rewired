using System;

namespace DLS.Simulation
{
	// Evaluates every gate at every gate delay (sweep.comp): more work than GpuEventEngine, but
	// work that the whole card shares.
	internal sealed class GpuSweepEngine : GpuEngine
	{
		const int PreferredWorkGroupSize = 256;
		const int PerWord = 8; // signals; as in sweep.comp

		// Gives up settling after this many gate delays, or what DeterministicSimulator allows.
		const int MaxDeltas = 8192;

		// Bindings in sweep.comp.
		const int BitsBuffer = 3;
		const int ValuesBuffer = 4;
		const int MemoryBuffer = 5;
		const int ChangesBuffer = 7;
		const int ResultBuffer = 9;
		const int ParametersBuffer = 10;
		const int StateBuffer = 11;
		const int StateWords = 16;

		// Numbers of work groups to try.
		static readonly int[] GroupCounts = { 1, 3, 6, 12, 24, 48, 96 };

		// For tests: the number of work groups; 0 to find out what is fastest.
		public static int FixedGroups;

		readonly int[] parameters;
		readonly int[] signalOf; // the program's number for each slot
		readonly int firstValue;
		readonly uint[] bits;
		readonly uint[] values;
		readonly uint[] signalChanges;
		readonly int[] groupCounts;
		readonly GpuTuner tuner;

		protected override int MemoryBinding => MemoryBuffer;

		// The netlist must not have cones: the inside of one has no gate delays.
		public GpuSweepEngine(GpuNetlist netlist, VulkanCompute.Device device, int maxChanges)
		{
			Result = new uint[ResultWords + netlist.Buzzers.Count * 2];
			signalChanges = new uint[maxChanges * 2];

			// ---- Number the signals: NANDs, other gates, the rest ----
			signalOf = new int[netlist.SlotCount];
			Array.Fill(signalOf, -1);
			int nandCount = 0;
			int opCount = 0;
			for (int i = 0; i < netlist.OpCount; i++)
			{
				if (netlist.Ops[i * GpuNetlist.OpInts] == (int)GpuNetlist.Op.Nand) nandCount++;
				else opCount++;
			}

			int Align(int n) => (n + PerWord - 1) & ~(PerWord - 1);
			firstValue = Align(nandCount);
			int nextNand = 0;
			int nextOp = firstValue;
			for (int i = 0; i < netlist.OpCount; i++)
			{
				bool nand = netlist.Ops[i * GpuNetlist.OpInts] == (int)GpuNetlist.Op.Nand;
				signalOf[netlist.Ops[i * GpuNetlist.OpInts + 1]] = nand ? nextNand++ : nextOp;
				if (!nand) nextOp += PerWord;
			}

			int next = nextOp;
			for (int slot = 0; slot < signalOf.Length; slot++)
			{
				if (signalOf[slot] < 0) signalOf[slot] = next++;
			}

			int signalCount = Align(next);
			int wordCount = signalCount / PerWord;
			int valueCount = Math.Max(1, signalCount - firstValue);

			// ---- Gates ----
			bool packed = signalCount <= 1 << 16;
			uint[] nands = new uint[Math.Max(4, firstValue) * (packed ? 1 : 2)];
			int[] ops = new int[Math.Max(1, opCount) * GpuNetlist.OpInts];
			nextNand = nextOp = 0;
			for (int i = 0; i < netlist.Ops.Count; i += GpuNetlist.OpInts)
			{
				int op = netlist.Ops[i];
				int a = netlist.Ops[i + 2];
				int b = netlist.Ops[i + 3];
				GpuNetlist.Op type = (GpuNetlist.Op)(op & 255);
				if (type == GpuNetlist.Op.Nand)
				{
					uint first = (uint)signalOf[a];
					uint second = (uint)signalOf[b];
					if (packed) nands[nextNand] = first | (second << 16);
					else
					{
						nands[nextNand * 2] = first;
						nands[nextNand * 2 + 1] = second;
					}

					nextNand++;
					continue;
				}

				bool listA = type is GpuNetlist.Op.MergeBits or GpuNetlist.Op.Join or GpuNetlist.Op.Pixel64;
				bool signalB = type is GpuNetlist.Op.TriState or GpuNetlist.Op.Merge4To8;
				ops[nextOp++] = op;
				ops[nextOp++] = netlist.Ops[i + 1]; // the slot, so that conflicts go as in GpuEventEngine
				ops[nextOp++] = listA ? a : signalOf[a];
				ops[nextOp++] = signalB ? signalOf[b] : b;
			}

			int[] operands = netlist.Operands.ConvertAll(slot => signalOf[slot]).ToArray();
			int[] sequential = netlist.Sequential.ToArray();
			for (int i = 3; i < sequential.Length; i += GpuNetlist.SequentialInts)
			{
				if (sequential[i] >= 0) sequential[i] = signalOf[sequential[i]];
			}

			int[] slotLists = Array.ConvertAll(SlotLists(netlist, out int clockCount), slot => signalOf[slot]);

			// ---- State, twice ----
			bits = new uint[wordCount * 2];
			values = new uint[valueCount * 2];
			for (int slot = 0; slot < signalOf.Length; slot++)
			{
				int signal = signalOf[slot];
				uint value = netlist.InitialValues[slot];
				for (int side = 0; side < 2; side++)
				{
					bits[side * wordCount + signal / PerWord] |= (value & 1) << (signal % PerWord);
					if (signal >= firstValue) values[side * valueCount + signal - firstValue] = value;
				}
			}

			parameters = new[]
			{
				nandCount,
				opCount,
				valueCount,
				wordCount,
				netlist.SequentialChips.Count,
				netlist.Buzzers.Count,
				clockCount,
				Math.Min(MaxDeltas, Math.Max(256, netlist.OpCount + 64)),
				0, 0, 0, 0, 0 // set at every run
			};

			// In the order of sweep.comp.
			Array[] buffers =
			{
				nands,
				ops,
				NotEmpty(operands),
				bits,
				values,
				NotEmpty(netlist.Memory.ToArray()),
				NotEmpty(sequential),
				new uint[maxChanges * 2],
				NotEmpty(slotLists),
				Result,
				parameters,
				new int[StateWords]
			};
			int workGroupSize = Math.Min(PreferredWorkGroupSize, device.MaxWorkGroupSize);

			// More invocations than words of gates would have nothing to do.
			int useful = (firstValue / PerWord + opCount) / workGroupSize + 1;
			groupCounts = FixedGroups > 0 ? new[] { FixedGroups } : Array.FindAll(GroupCounts, n => n <= useful);
			tuner = new GpuTuner(groupCounts.Length);
			int constant = packed ? 8 : 0;
			VulkanCompute.Pass[][] runs = Array.ConvertAll(groupCounts, n => new[] { new VulkanCompute.Pass(constant), new VulkanCompute.Pass(constant + 1, groups: n) });
			Session = new VulkanCompute.Session(device, Convert.FromBase64String(GpuSweepKernel.SpirV), workGroupSize, runs, buffers, new[] { ChangesBuffer, ResultBuffer, ParametersBuffer });
		}

		public override void Run(uint[] changes, int changeCount, bool evaluateAll, int firstFrame, int steps, int clockSteps)
		{
			if (changeCount > 0)
			{
				for (int i = 0; i < changeCount * 2; i += 2)
				{
					signalChanges[i] = (uint)signalOf[changes[i]];
					signalChanges[i + 1] = changes[i + 1];
				}

				Session.Write(ChangesBuffer, signalChanges, 0, changeCount * 2);
			}

			parameters[8] = changeCount;
			parameters[9] = evaluateAll ? 1 : 0;
			parameters[10] = firstFrame;
			parameters[11] = steps;
			parameters[12] = clockSteps;

			tuner.Begin();
			Session.Write(ParametersBuffer, parameters, 0, parameters.Length);
			Session.Write(ResultBuffer, notDone, 3, 1);
			Session.Run(tuner.Choice);
			Session.Read(ResultBuffer, Result, Result.Length);
			if (Result[3] == 0) throw new TimeoutException("the card's work groups lost each other");
			tuner.End(steps);
		}

		public override void ReadValues(uint[] result)
		{
			Session.Read(BitsBuffer, bits, bits.Length / 2);
			Session.Read(ValuesBuffer, values, values.Length / 2);
			for (int slot = 0; slot < result.Length; slot++)
			{
				int signal = signalOf[slot];
				result[slot] = signal >= firstValue ? values[signal - firstValue] : (bits[signal / PerWord] >> (signal % PerWord)) & 1;
			}
		}
	}
}
