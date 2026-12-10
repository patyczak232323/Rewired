using System;
using System.Collections.Generic;

namespace DLS.Simulation
{
	// A way of simulating a circuit on the graphics card: GpuEventEngine or GpuSweepEngine.
	// Both give the same results; which is faster depends on the circuit and the card.
	internal abstract class GpuEngine : IDisposable
	{
		// Words of Result before the buzzers: whether everything settled, delta cycles, gates
		// evaluated or changed, and 1 + how many rounds the run needed once it is done.
		public const int ResultWords = 4;

		public uint[] Result { get; protected set; }

		protected VulkanCompute.Session Session;

		// Runs steps. changes holds slots and their new values, in pairs.
		public abstract void Run(uint[] changes, int changeCount, bool evaluateAll, int firstFrame, int steps, int clockSteps);

		// The state of every slot.
		public abstract void ReadValues(uint[] values);

		protected abstract int MemoryBinding { get; }
		public void ReadMemory(uint[] words, int count) => Session.Read(MemoryBinding, words, count);
		public void WriteMemory(uint[] words, int offset) => Session.Write(MemoryBinding, words, offset, words.Length);

		public void Dispose()
		{
			Session?.Dispose();
			Session = null;
		}

		protected readonly uint[] notDone = new uint[1];

		// Starts run number run, and the longer ones after it, until the steps are done.
		// parameters[continues] tells the program that it goes on from an earlier run.
		protected void RunToTheEnd(int[] parameters, int parametersBinding, int resultBinding, int continues, int run, int lastRun)
		{
			parameters[continues] = 0;
			System.Diagnostics.Stopwatch timer = System.Diagnostics.Stopwatch.StartNew();
			while (true)
			{
				Session.Write(parametersBinding, parameters, 0, parameters.Length);
				Session.Write(resultBinding, notDone, 3, 1);
				Session.Run(run);
				Session.Read(resultBinding, Result, Result.Length);
				if (Result[3] != 0) return;
				if (timer.Elapsed.TotalSeconds > 60) throw new TimeoutException("the simulation did not get to the end of the step");

				parameters[continues] = 1;
				run = Math.Min(run + 1, lastRun);
			}
		}

		protected static T[] NotEmpty<T>(T[] array) => array.Length > 0 ? array : new T[4];

		// The buzzers' slots, then the clocks'.
		protected static int[] SlotLists(GpuNetlist netlist, out int clockCount)
		{
			List<int> slots = new();
			foreach ((SimChip _, int frequency, int volume) in netlist.Buzzers)
			{
				slots.Add(frequency);
				slots.Add(volume);
			}

			clockCount = 0;
			foreach ((SimChip source, int slot) in netlist.Sources)
			{
				if (source.ChipType != Description.ChipType.Clock) continue;
				slots.Add(slot);
				clockCount++;
			}

			return slots.ToArray();
		}
	}
}
