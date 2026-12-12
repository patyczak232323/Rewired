using System;
using System.IO;
using System.Linq;
using DLS.Description;
using DLS.Game;
using DLS.Simulation;
using NUnit.Framework;
using UnityEngine;

namespace DLS.Tests
{
	// Data and clock that change in the same step can set a latch oscillating, because every
	// gate switches at the same moment. The engine has to let one side win, never leave gates
	// whose outputs contradict their inputs.
	public class OscillationTests
	{
		[TearDown]
		public void TearDown() => RewiredEngine.Reset();

		[TestCase("Basics", "D FLIP-FLOP", EnginePath.Reference)]
		[TestCase("Basics", "D FLIP-FLOP", EnginePath.FeedbackJit)]
		[TestCase("Computer", "REGISTER 8", EnginePath.Reference)]
		[TestCase("Computer", "REGISTER 8", EnginePath.FeedbackJit)]
		[TestCase("Computer", "RAM 8", EnginePath.Reference)]
		[TestCase("Computer", "RAM 8", EnginePath.FeedbackJit)]
		public void LatchesAlwaysSettle(string project, string name, EnginePath path)
		{
			string folder = Path.Combine(Application.dataPath, "Resources", "BundledProjects", project, "Chips");
			ChipDescription[] chips = Directory.GetFiles(folder, "*.json").OrderBy(f => f)
				.Select(f => Serializer.DeserializeChipDescription(File.ReadAllText(f))).ToArray();
			ChipDescription chip = chips.Single(c => c.Name == name);
			TestCircuit circuit = new(chip, TestLibrary.Create(chips), EnginePaths.Force(path));
			Random random = new(7);

			for (int step = 0; step < 1000; step++)
			{
				foreach (PinDescription pin in chip.InputPins)
				{
					if (random.Next(3) == 0) circuit.Set(pin.Name, (uint)random.Next(1 << (int)pin.BitCount));
				}

				circuit.Step();
				Assert.IsTrue(circuit.Diagnostics.SettleConverged, $"step {step}: did not settle");
				// Accelerated chips do not update the gates inside them.
				if (path == EnginePath.Reference) CheckGates(circuit.Root, step);
			}
		}

		[Test]
		public void RingOscillatorIsStillReported()
		{
			ChipBuilder chip = new("Ring");
			PinAddress enable = chip.Input("EN");
			int first = chip.Chip(ChipTypeHelper.GetName(ChipType.Nand));
			int second = chip.Nand(ChipBuilder.NandOutput(first), ChipBuilder.NandOutput(first));
			int third = chip.Nand(ChipBuilder.NandOutput(second), ChipBuilder.NandOutput(second));
			chip.Wire(enable, new PinAddress(first, ChipBuilder.NandInA));
			chip.Wire(ChipBuilder.NandOutput(third), new PinAddress(first, ChipBuilder.NandInB));
			ChipDescription description = chip.Build();
			TestCircuit circuit = new(description, TestLibrary.Create(description));
			circuit.Step();
			Assert.IsTrue(circuit.Diagnostics.SettleConverged);
			circuit.Set("EN", 1);
			circuit.Step();
			Assert.IsFalse(circuit.Diagnostics.SettleConverged);
		}

		static void CheckGates(SimChip chip, int step)
		{
			if (chip.ChipType == ChipType.Nand)
			{
				uint expected = ~(chip.InputPins[0].State & chip.InputPins[1].State) & 1u;
				Assert.AreEqual(expected, chip.OutputPins[0].State, $"step {step}: a NAND contradicts its inputs");
			}

			foreach (SimChip sub in chip.SubChips) CheckGates(sub, step);
		}
	}
}
