using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DLS.Description;
using DLS.Game;
using DLS.SaveSystem;
using DLS.Simulation;
using NUnit.Framework;
using UnityEngine;

namespace DLS.Tests
{
	// The Snake project that comes with Rewired (Assets/Resources/BundledProjects/Snake): the PIX6
	// processor with Fixtures/Examples/PIX6/snake.pix6 in its ROM.
	public class BundledProjectTests
	{
		const string ProjectName = "Snake";

		[TearDown]
		public void TearDown() => RewiredEngine.Reset();

		// Opening the example must not report unsaved changes: the comparison sees the saved chip
		// as the editor describes it after loading (no colour on the chip's own outputs, the
		// colour of every subchip output, none for buses).
		[Test]
		public void SavedChipsMatchWhatTheEditorDescribes()
		{
			(ChipLibrary library, List<ChipDescription> chips) = LoadSnake();

			ChipDescription snake = chips.Single(c => c.Name == "Snake");
			ChipDescription normalized = Saver.WithEditorPinColours(snake, library);
			Assert.AreNotSame(snake, normalized, "the shipped chip should need the editor's defaults");
			Assert.IsTrue(normalized.OutputPins.All(p => p.Colour == default));

			foreach (SubChipDescription subChip in normalized.SubChips)
			{
				Assert.IsTrue(library.TryGetChipDescription(subChip.Name, out ChipDescription desc));
				if (ChipTypeHelper.IsBusType(desc.ChipType))
				{
					Assert.IsNull(subChip.OutputPinColourInfo, subChip.Name);
					continue;
				}

				CollectionAssert.AreEqual(desc.OutputPins.Select(p => (p.Colour, p.ID)).ToArray(),
					subChip.OutputPinColourInfo.Select(c => (c.PinColour, c.PinID)).ToArray(), subChip.Name);
			}

			// Already in the editor's form: nothing to change, and no copy is made.
			Assert.AreSame(normalized, Saver.WithEditorPinColours(normalized, library));
			Assert.IsFalse(Saver.HasUnsavedChanges(normalized, Saver.WithEditorPinColours(snake, library)));
		}

		[Test]
		public void SnakeContainsTheProgram()
		{
			uint[] program = Pix6Assembler.Assemble(File.ReadAllText(Path.Combine(TestPaths.Examples, "PIX6", "snake.pix6")));
			uint[] rom = new uint[256];
			Array.Copy(program, rom, program.Length);
			ChipDescription pix6 = LoadSnake().library.GetChipDescription("Pix6");
			CollectionAssert.AreEqual(rom, pix6.SubChips.Single(s => s.Name == ChipTypeHelper.GetName(ChipType.Rom_256x16)).InternalData);
		}

		// Four keys steer and one resets.
		[Test]
		public void SnakeKeysAreBound()
		{
			ChipDescription snake = LoadSnake().library.GetChipDescription(ProjectName);
			CollectionAssert.AreEquivalent("WASDR", snake.SubChips.Where(s => s.Name == ChipTypeHelper.GetName(ChipType.Key)).Select(s => (char)s.InternalData[0]));
		}

		// Every chip an example uses is either built in or shipped with it, and the project lists
		// exactly the chips in its folder.
		[Test]
		public void BundledProjectsAreComplete([Values("Snake", "CPU8", "Core8", "PIX8")] string projectName)
		{
			(ChipLibrary library, List<ChipDescription> chips) = SavedChips.LoadProject(projectName);
			string[] files = Directory.GetFiles(Path.Combine(SavedChips.ProjectFolder(projectName), "Chips"), "*.json");
			CollectionAssert.AreEquivalent(files.Select(Path.GetFileNameWithoutExtension), chips.Select(c => c.Name));
			foreach (SubChipDescription subChip in chips.SelectMany(c => c.SubChips)) Assert.IsTrue(library.HasChip(subChip.Name), subChip.Name);
		}

		static (ChipLibrary library, List<ChipDescription> chips) LoadSnake() => SavedChips.LoadProject(ProjectName);

		[Test]
		public void SnakeBootsWithoutPressingReset()
		{
			(ChipLibrary library, List<ChipDescription> chips) = LoadSnake();
			ChipDescription snake = chips.Single(c => c.Name == "Snake");

			RewiredEngine.Reset();
			RewiredEngine.StepsPerClockTransition = 1;
			SimChip root = RewiredEngine.BuildChip(snake, library);
			RewiredEngine.EnsureInitialized(root, Array.Empty<DevPinInstance>(), null);

			SimChip screen = Find(root, ChipType.DisplayRGB64);
			uint wall = DisplayRgb64.PackColour(4, 4, 4);
			for (int i = 0; i < 4000 && screen.InternalState[DisplayRgb64.FrontOffset] != wall; i++)
			{
				RewiredEngine.RunStep(root, Array.Empty<DevPinInstance>(), null);
			}

			Assert.AreEqual(wall, screen.InternalState[DisplayRgb64.FrontOffset], "the walls should be shown");
			Assert.AreEqual(wall, screen.InternalState[DisplayRgb64.FrontOffset + 63 * 64 + 63]);
		}

		[Test]
		public void InstallerWritesTheProjectOnce()
		{
			(_, List<ChipDescription> chips) = LoadSnake();
			string name = "Snake install test " + Guid.NewGuid().ToString("N");
			try
			{
				string projectJson = File.ReadAllText(Path.Combine(SavedChips.ProjectFolder(ProjectName), "ProjectDescription.json"));
				string[] chipJsons = chips.Select(Serializer.SerializeChipDescription).ToArray();

				Assert.IsTrue(BundledProjectInstaller.Install(name, projectJson, chipJsons));
				Assert.IsFalse(BundledProjectInstaller.Install(name, projectJson, chipJsons), "an existing project is left alone");

				ProjectDescription loaded = Loader.LoadProjectDescription(name);
				Assert.AreEqual(name, loaded.ProjectName);
				Assert.AreEqual("Snake", loaded.StartupChipName);
				foreach (ChipDescription chip in chips) Assert.IsTrue(File.Exists(SavePaths.GetProjectChipPath(name, chip.Name)), chip.Name);
			}
			finally
			{
				string path = SavePaths.GetProjectPath(name);
				if (Directory.Exists(path)) Directory.Delete(path, true);
			}
		}

		internal static SimChip Find(SimChip chip, ChipType type)
		{
			if (chip.ChipType == type) return chip;
			foreach (SimChip sub in chip.SubChips)
			{
				SimChip found = sub == null ? null : Find(sub, type);
				if (found != null) return found;
			}
			return null;
		}
	}
}
