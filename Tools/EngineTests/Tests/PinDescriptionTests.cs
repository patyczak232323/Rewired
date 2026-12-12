using System.Linq;
using DLS.Description;
using DLS.Game;
using NUnit.Framework;

namespace DLS.Tests
{
	// Every built-in part explains its pins (the hover tooltip and the inspector show that
	// text), and the explanation is saved with the chip without breaking projects that were
	// written before the field existed.
	public class PinDescriptionTests
	{
		static ChipDescription Builtin(ChipType type) =>
			BuiltinChipCreator.CreateAllBuiltinChipDescriptions().First(c => c.ChipType == type);

		[Test]
		public void EveryBuiltinPinExplainsItself()
		{
			foreach (ChipDescription chip in BuiltinChipCreator.CreateAllBuiltinChipDescriptions())
			{
				foreach (PinDescription pin in chip.InputPins)
				{
					Assert.That(pin.HasDescription, Is.True, "input pin without a description: " + chip.Name + " / " + pin.Name);
				}

				foreach (PinDescription pin in chip.OutputPins)
				{
					Assert.That(pin.HasDescription, Is.True, "output pin without a description: " + chip.Name + " / " + pin.Name);
				}
			}
		}

		[Test]
		public void ScreenPinsSayWhatTheyDo()
		{
			ChipDescription screen = Builtin(ChipType.DisplayRGB64);
			Assert.That(Describe(screen, "X"), Does.Contain("Column"));
			Assert.That(Describe(screen, "Y"), Does.Contain("Row"));
			Assert.That(Describe(screen, "WRITE"), Does.Contain("CLOCK"));
			Assert.That(Describe(screen, "REFRESH"), Does.Contain("back buffer"));
		}

		[Test]
		public void SplitAndMergePinsAreNumbered()
		{
			ChipDescription split = Builtin(ChipType.Split_8To1Bit);
			Assert.That(split.OutputPins[7].Description, Does.Contain("bit 0"), "OUT A is the lowest bit");
			Assert.That(split.OutputPins[0].Description, Does.Contain("bit 7"), "OUT H is the highest bit");
		}

		[Test]
		public void DescriptionSurvivesASaveAndLoad()
		{
			ChipDescription chip = Builtin(ChipType.DisplayRGB);
			ChipDescription loaded = Serializer.DeserializeChipDescription(Serializer.SerializeChipDescription(chip));

			for (int i = 0; i < chip.InputPins.Length; i++)
			{
				Assert.That(loaded.InputPins[i].Description, Is.EqualTo(chip.InputPins[i].Description));
			}
		}

		[Test]
		public void ProjectSavedBeforeDescriptionsStillLoads()
		{
			// A project written by version 1.0.0 has no "Description" in its pins at all.
			string json = Serializer.SerializeChipDescription(Builtin(ChipType.DisplayRGB));
			string legacy = string.Join("\n", json.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => !line.Contains("\"Description\"")));
			Assert.That(legacy, Does.Not.Contain("\"Description\""));

			ChipDescription loaded = Serializer.DeserializeChipDescription(legacy);
			Assert.That(loaded.InputPins[0].Name, Is.EqualTo("ADDRESS"));
			Assert.That(loaded.InputPins[0].HasDescription, Is.False);
			Assert.That(loaded.InputPins.Length, Is.EqualTo(8));
		}

		static string Describe(ChipDescription chip, string pinName) =>
			chip.InputPins.Concat(chip.OutputPins).First(p => p.Name == pinName).Description;
	}
}
