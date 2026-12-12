using System;
using System.Diagnostics;

namespace DLS.Simulation
{
	// What is fastest depends on the graphics card and the circuit. This tries every choice for
	// a moment, keeps the fastest, and tries again later. The choices give the same results.
	internal sealed class GpuTuner
	{
		const int MaxRounds = 8; // through all the choices
		const double EnoughMs = 1000; // of trying, if every choice had its turn
		const int SamplesInARow = 3;
		const double RestMs = 20000;

		readonly double[] ms;
		readonly long[] steps;
		readonly Stopwatch run = new();
		readonly Stopwatch tuning = new();
		readonly Stopwatch rest = new();
		int trial; // counts through every choice, SamplesInARow times each, again and again
		int best;

		public GpuTuner(int choices)
		{
			ms = new double[choices];
			steps = new long[choices];
		}

		public int Choice => rest.IsRunning ? best : trial / SamplesInARow % ms.Length;

		public void Begin() => run.Restart();

		public void End(int stepCount)
		{
			if (ms.Length < 2) return;
			if (rest.IsRunning)
			{
				if (rest.Elapsed.TotalMilliseconds < RestMs) return;
				rest.Reset();
				tuning.Reset();
				trial = 0;
				Array.Clear(ms, 0, ms.Length);
				Array.Clear(steps, 0, steps.Length);
				return;
			}

			// The first run after a change of choice does not count.
			if (trial % SamplesInARow > 0)
			{
				ms[Choice] += run.Elapsed.TotalMilliseconds;
				steps[Choice] += stepCount;
			}

			tuning.Start();
			int round = ms.Length * SamplesInARow;
			if (++trial % round != 0) return;
			if (trial < round * MaxRounds && tuning.Elapsed.TotalMilliseconds < EnoughMs) return;
			best = 0;
			for (int i = 1; i < ms.Length; i++)
			{
				if (ms[i] * steps[best] < ms[best] * steps[i]) best = i;
			}

			rest.Restart();
		}
	}
}
