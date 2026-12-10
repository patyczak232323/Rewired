using System;
using System.Collections.Generic;

namespace DLS.Simulation
{
	// Evaluates every gate at every gate delay, or every short chain of gates inside a
	// combinational chip (see GpuConeMapper), with sweep.comp: more work than GpuEventEngine, but
	// work that the whole card shares.
	internal sealed class GpuSweepEngine : GpuEngine
	{
		const int PreferredWorkGroupSize = 256;
		const int MaxConeNands = 8; // more hardly saves sweeps
		const int PerWord = 8; // signals; as in sweep.comp
		const int LocalWords = 3000; // that fit into the memory of one work group; as in sweep.comp

		// Gives up settling after this many gate delays, or what DeterministicSimulator allows.
		const int MaxDeltas = 8192;

		// Bindings in sweep.comp.
		const int WordsBuffer = 3;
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
		readonly GpuConeMapper cones;
		readonly uint[] words;
		readonly uint[] signalChanges;
		readonly int[] groupCounts;
		readonly GpuTuner tuner;

		protected override int MemoryBinding => MemoryBuffer;

		// The netlist must not have the cones of GpuEventEngine; this makes its own.
		public GpuSweepEngine(GpuNetlist netlist, VulkanCompute.Device device, int maxChanges)
		{
			Result = new uint[ResultWords + netlist.Buzzers.Count * 2];
			signalChanges = new uint[maxChanges * 2];

			// ---- Number the signals: NANDs, blocks of cones, other gates, the rest ----
			cones = new GpuConeMapper(netlist, MaxConeNands);
			signalOf = new int[netlist.SlotCount];
			Array.Fill(signalOf, -1);
			int Align(int n) => (n + PerWord - 1) & ~(PerWord - 1);
			int nandCount = cones.PlainNands.Count;
			for (int i = 0; i < nandCount; i++) signalOf[netlist.Ops[cones.PlainNands[i] * GpuNetlist.OpInts + 1]] = i;

			int next = Align(nandCount);
			foreach (GpuConeMapper.Block block in cones.Blocks)
			{
				for (int k = 0; k < block.Outputs.Count; k++) signalOf[block.Outputs[k].slot] = next + k;
				next += PerWord;
			}

			int copyCount = cones.Copies.Count;
			for (int i = 0; i < copyCount; i++) signalOf[netlist.Ops[cones.Copies[i] * GpuNetlist.OpInts + 1]] = next + i;
			next = Align(next + copyCount);

			firstValue = next;
			int opCount = cones.OtherOps.Count;
			foreach (int op in cones.OtherOps)
			{
				signalOf[netlist.Ops[op * GpuNetlist.OpInts + 1]] = next;
				next += PerWord;
			}

			HashSet<int> leftOut = new(cones.LeftOutSlots());
			for (int slot = 0; slot < signalOf.Length; slot++)
			{
				if (signalOf[slot] >= 0 || leftOut.Contains(slot)) continue;
				signalOf[slot] = next;
				next += PerWord;
			}

			int signalCount = Align(next);
			int wordCount = signalCount / PerWord;

			// ---- Gates ----
			const int inBlock = 16; // the highest numbers are a block's own NANDs
			bool packed = signalCount <= (1 << 16) - inBlock;
			uint[] Pack(int length, Func<int, (uint a, uint b)> nand)
			{
				length = Math.Max(4, (length + 3) & ~3);
				uint[] pairs = new uint[length * (packed ? 1 : 2)];
				for (int i = 0; i < length; i++)
				{
					(uint a, uint b) = nand(i);
					if (packed) pairs[i] = (a & 0xFFFF) | (b << 16);
					else
					{
						pairs[i * 2] = a;
						pairs[i * 2 + 1] = b;
					}
				}

				return pairs;
			}

			uint Signal(int reference) => reference >= 0 ? (uint)(signalOf[GpuNetlist.SlotOf(reference)] + GpuNetlist.BitOf(reference)) : uint.MaxValue - inBlock + 1 + (uint)~reference;

			uint[] nands = Pack(Align(nandCount), i =>
			{
				if (i >= nandCount) return (0, 0);
				return (Signal(cones.Operand(cones.PlainNands[i], 0)), Signal(cones.Operand(cones.PlainNands[i], 1)));
			});

			uint[] blockNands = Pack(cones.Blocks.Count * GpuConeMapper.BlockNands, i =>
			{
				if (i >= cones.Blocks.Count * GpuConeMapper.BlockNands) return (0, 0);
				GpuConeMapper.Block block = cones.Blocks[i / GpuConeMapper.BlockNands];
				int k = i % GpuConeMapper.BlockNands;
				return k < block.Nands.Count ? (Signal(block.Nands[k].a), Signal(block.Nands[k].b)) : (0, 0);
			});

			// Splits: the bits they pass on.
			uint[] copies = new uint[Math.Max(4, Align(copyCount))];
			for (int i = 0; i < copyCount; i++)
			{
				int at = cones.Copies[i] * GpuNetlist.OpInts;
				copies[i] = (uint)(signalOf[netlist.Ops[at + 2]] + (netlist.Ops[at] >> 8));
			}

			// Which of its NANDs each output of a block is, four bits each.
			uint[] blockOutputs = new uint[Math.Max(1, cones.Blocks.Count)];
			for (int i = 0; i < cones.Blocks.Count; i++)
			{
				for (int k = 0; k < cones.Blocks[i].Outputs.Count; k++) blockOutputs[i] |= (uint)cones.Blocks[i].Outputs[k].nand << (k * 4);
			}

			int[] ops = new int[Math.Max(1, opCount) * GpuNetlist.OpInts];
			int nextOp = 0;
			foreach (int index in cones.OtherOps)
			{
				int i = index * GpuNetlist.OpInts;
				int op = netlist.Ops[i];
				int a = netlist.Ops[i + 2];
				int b = netlist.Ops[i + 3];
				GpuNetlist.Op type = (GpuNetlist.Op)(op & 255);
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
			words = new uint[wordCount * 2];
			for (int slot = 0; slot < signalOf.Length; slot++)
			{
				int signal = signalOf[slot];
				if (signal < 0) continue;
				uint value = netlist.InitialValues[slot];
				for (int side = 0; side < 2; side++)
				{
					words[side * wordCount + signal / PerWord] |= signal >= firstValue ? value : (value & 1) << (signal % PerWord);
				}
			}

			parameters = new[]
			{
				Align(nandCount) / PerWord,
				opCount,
				Align(copyCount) / PerWord,
				wordCount,
				netlist.SequentialChips.Count,
				netlist.Buzzers.Count,
				clockCount,
				Math.Min(MaxDeltas, Math.Max(256, netlist.OpCount + 64)),
				0, 0, 0, 0, 0, // set at every run
				cones.Blocks.Count
			};

			// In the order of sweep.comp.
			Array[] buffers =
			{
				nands,
				ops,
				NotEmpty(operands),
				words,
				copies,
				NotEmpty(netlist.Memory.ToArray()),
				NotEmpty(sequential),
				new uint[maxChanges * 2],
				NotEmpty(slotLists),
				Result,
				parameters,
				new int[StateWords],
				blockNands,
				blockOutputs
			};
			int workGroupSize = Math.Min(PreferredWorkGroupSize, device.MaxWorkGroupSize);

			// More invocations than words of gates would have nothing to do.
			int useful = (firstValue / PerWord + opCount) / workGroupSize + 1;
			groupCounts = FixedGroups > 0 ? new[] { FixedGroups } : Array.FindAll(GroupCounts, n => n <= useful);
			int constant = packed ? 8 : 0;
			List<VulkanCompute.Pass[]> runs = new();
			VulkanCompute.Pass initialise = new(constant);
			foreach (int n in groupCounts) runs.Add(new[] { initialise, new VulkanCompute.Pass(constant + 1, groups: n) });
			if (wordCount <= LocalWords && FixedGroups <= 0 && device.SharedMemory >= LocalWords * 8 + 1024) runs.Add(new[] { initialise, new VulkanCompute.Pass(constant + 17) });
			tuner = new GpuTuner(runs.Count);
			Session = new VulkanCompute.Session(device, Convert.FromBase64String(GpuSweepKernel.SpirV), workGroupSize, runs.ToArray(), buffers, new[] { ChangesBuffer, ResultBuffer, ParametersBuffer });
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
			Session.Read(WordsBuffer, words, words.Length / 2);
			for (int slot = 0; slot < result.Length; slot++)
			{
				int signal = signalOf[slot];
				if (signal < 0) continue;
				uint word = words[signal / PerWord];
				result[slot] = signal >= firstValue ? word : (word >> (signal % PerWord)) & 1;
			}

			cones.EvaluateLeftOut(result);
		}
	}
}
