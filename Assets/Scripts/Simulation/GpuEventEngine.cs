using System;
using System.Collections.Generic;
using System.Linq;

namespace DLS.Simulation
{
	// Follows the changes: evaluates only the gates whose inputs changed (simulate_step.comp).
	internal sealed class GpuEventEngine : GpuEngine
	{
		const int PreferredWorkGroupSize = 512;

		// Bindings in simulate_step.comp.
		const int ValuesBuffer = 4;
		const int MemoryBuffer = 8;
		const int ChangesBuffer = 10;
		const int ResultBuffer = 12;
		const int ParametersBuffer = 13;
		const int StateBuffer = 15;
		const int StateWords = 32;

		// For tests: how much work makes a cycle run on the whole card; 0 to find out what is fastest.
		public static int FixedWideWork;

		readonly GpuNetlist netlist;
		readonly int[] parameters;
		// How much work a cycle must have to run on the whole card, to try.
		static readonly int[] WideWorks = { int.MaxValue, 16384, 4096, 1024 };
		readonly GpuTuner tuner = new(WideWorks.Length);
		int expectedRounds;

		protected override int MemoryBinding => MemoryBuffer;

		public GpuEventEngine(GpuNetlist netlist, VulkanCompute.Device device, int maxChanges)
		{
			this.netlist = netlist;
			Result = new uint[ResultWords + netlist.Buzzers.Count * 2];
			int[] slotLists = SlotLists(netlist, out int clockCount);
			parameters = new[]
			{
				netlist.OpCount,
				netlist.SlotCount,
				netlist.SequentialChips.Count,
				netlist.Buzzers.Count,
				clockCount,
				// The limit of DeterministicSimulator, whose circuits have at least these gates.
				Math.Max(256, netlist.OpCount + 64),
				0, 0, 0, 0, 0, 0, 0 // set at every run
			};

			// In the order of simulate_step.comp.
			Array[] buffers =
			{
				netlist.Fanout,
				NotEmpty(netlist.Operands.ToArray()),
				netlist.FanoutStart,
				netlist.Ops.Concat(netlist.ConeOperands).ToArray(),
				netlist.InitialValues.ToArray(),
				new uint[netlist.SlotCount],
				new int[netlist.SlotCount * 2],
				new uint[netlist.SlotCount],
				NotEmpty(netlist.Memory.ToArray()),
				NotEmpty(netlist.Sequential.ToArray()),
				new uint[maxChanges * 2],
				NotEmpty(slotLists),
				Result,
				parameters,
				new uint[netlist.SlotCount + netlist.Fanout.Length / GpuNetlist.OpInts / 8 + 1],
				new int[StateWords]
			};
			int workGroupSize = Math.Min(PreferredWorkGroupSize, device.MaxWorkGroupSize);
			Session = new VulkanCompute.Session(device, Convert.FromBase64String(GpuKernel.SpirV), workGroupSize, CreateRuns(), buffers, new[] { ChangesBuffer, ResultBuffer, ParametersBuffer });
		}

		public override void Run(uint[] changes, int changeCount, bool evaluateAll, int firstFrame, int steps, int clockSteps)
		{
			if (changeCount > 0) Session.Write(ChangesBuffer, changes, 0, changeCount * 2);
			parameters[6] = changeCount;
			parameters[7] = evaluateAll ? 1 : 0;
			parameters[8] = firstFrame;
			parameters[9] = steps;
			parameters[10] = clockSteps;
			tuner.Begin();
			int wideWork = FixedWideWork > 0 ? FixedWideWork : WideWorks[tuner.Choice];
			parameters[11] = wideWork;

			int run = 0;
			if (wideWork != int.MaxValue)
			{
				for (run = 1; run < RunRounds.Length && RunRounds[run - 1] < expectedRounds; run++) { }
			}

			RunToTheEnd(parameters, ParametersBuffer, ResultBuffer, 12, run, RunRounds.Length);
			expectedRounds = (int)Result[3] - 1;
			tuner.End(steps);
		}

		public override void ReadValues(uint[] values)
		{
			Session.Read(ValuesBuffer, values, values.Length);
			GpuNetlist.EvaluateInnerNands(netlist.InnerNands, values);
		}

		// Runs of one to 64 cycles on the whole card (see simulate_step.comp).
		static readonly int[] RunRounds = { 1, 4, 16, 64 };

		static VulkanCompute.Pass[][] CreateRuns()
		{
			const int start = 0, resume = 1, apply = 2, size = 3, check = 4, finish = 5;
			VulkanCompute.Pass[][] runs = new VulkanCompute.Pass[RunRounds.Length + 1][];
			runs[0] = new[] { new VulkanCompute.Pass(start) };
			for (int i = 0; i < RunRounds.Length; i++)
			{
				List<VulkanCompute.Pass> passes = new() { new VulkanCompute.Pass(start) };
				for (int k = 0; k < RunRounds[i]; k++)
				{
					passes.Add(new VulkanCompute.Pass(apply, StateBuffer, 3));
					passes.Add(new VulkanCompute.Pass(size));
					passes.Add(new VulkanCompute.Pass(check, StateBuffer, 6));
					passes.Add(new VulkanCompute.Pass(finish));
					passes.Add(new VulkanCompute.Pass(resume, StateBuffer, 0));
				}

				runs[i + 1] = passes.ToArray();
			}

			return runs;
		}
	}
}
