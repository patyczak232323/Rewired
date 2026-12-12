using System;

namespace DLS.Simulation
{
	// GpuMode.Auto: runs a circuit on the processor for a moment, then on the graphics card, and
	// stays with whichever took less time per step. Starts over with another circuit.
	// Used from the simulation thread only.
	internal static class EngineChooser
	{
		const double WarmUpMs = 1500; // compiling and tuning; more than that does not count
		const double MeasureMs = 300;
		const int EnoughSteps = 3000; // when the simulation speed is limited
		// Faster than this on the processor, asking the graphics card takes longer than the step.
		const double NotWorthMs = 0.02;

		enum Phase
		{
			Processor,
			GraphicsCard,
			Decided
		}

		static SimChip root;
		static Phase phase;
		static bool warm;
		static double ms;
		static long steps;
		static double processorMsPerStep;
		static bool useGpu;

		public static void Reset()
		{
			root = null;
			useGpu = false;
			Enter(Phase.Processor);
		}

		public static bool Decided => phase == Phase.Decided;

		public static bool UseGpu(SimChip chip)
		{
			if (!ReferenceEquals(chip, root))
			{
				root = chip;
				useGpu = false;
				Enter(Phase.Processor);
			}

			return useGpu;
		}

		static void Enter(Phase next)
		{
			phase = next;
			warm = false;
			ms = 0;
			steps = 0;
		}

		// Some steps took elapsedMs; onGpu says where.
		public static void Measured(bool onGpu, int stepCount, double elapsedMs)
		{
			if (phase == Phase.Decided || root == null) return;

			// On the card, the first step still runs on the processor. If it stays there, the
			// card cannot do this circuit.
			if (onGpu != (phase == Phase.GraphicsCard))
			{
				if (phase == Phase.GraphicsCard && ++steps > 20)
				{
					useGpu = false;
					Enter(Phase.Decided);
				}

				return;
			}

			ms += elapsedMs;
			steps += stepCount;
			if (!warm)
			{
				if (ms < WarmUpMs && steps < EnoughSteps) return;
				warm = true;
				ms = 0;
				steps = 0;
				return;
			}

			if (ms < MeasureMs && steps < EnoughSteps) return;
			double msPerStep = ms / steps;
			if (phase == Phase.Processor)
			{
				processorMsPerStep = msPerStep;
				useGpu = msPerStep > NotWorthMs;
				Enter(useGpu ? Phase.GraphicsCard : Phase.Decided);
				return;
			}

			useGpu = msPerStep < processorMsPerStep;
			Enter(Phase.Decided);
		}
	}
}
