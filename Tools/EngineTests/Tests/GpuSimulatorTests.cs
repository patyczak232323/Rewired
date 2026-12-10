using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DLS.Description;
using DLS.Game;
using DLS.Simulation;
using NUnit.Framework;

namespace DLS.Tests
{
	// Runs circuits on the GPU and compares every pin with the gate-by-gate simulation on the
	// processor, step by step. Needs Vulkan: without a GPU the tests are skipped, unless
	// REWIRED_GPU_ANY_DEVICE=1 allows a Vulkan driver for the processor (CI uses Mesa's lavapipe).
	[TestFixture, NonParallelizable]
	public class GpuSimulatorTests
	{
		string device;
		static readonly List<(SimChip chip, CompiledChipExecutor executor)> executors = new();

		[SetUp]
		public void SetUp()
		{
			RewiredEngine.Reset();
			device = GpuSimulator.Devices.FirstOrDefault();
			if (device == null && Environment.GetEnvironmentVariable("REWIRED_GPU_REQUIRED") == "1") Assert.Fail(GpuSimulator.NoDeviceReason);
			if (device == null) Assert.Ignore(GpuSimulator.NoDeviceReason);
		}

		[TearDown]
		public void TearDown()
		{
			GpuSimulator.SelectedDevice = string.Empty;
			GpuEventEngine.FixedWideWork = 0;
			GpuSimulator.Mode = GpuMode.Changes;
			RewiredEngine.Reset();
		}

		// How the card simulates, as one number for the test cases: EveryGate, or how much work
		// makes GpuEventEngine run a cycle on the whole card.
		const int EveryGate = -1;

		static void Choose(int mode)
		{
			GpuSimulator.Mode = mode == EveryGate ? GpuMode.EveryGate : GpuMode.Changes;
			GpuEventEngine.FixedWideWork = Math.Max(mode, 0);
		}

		static (SimChip root, SimPin[] pins) Build(ChipDescription chip, ChipLibrary library)
		{
			RewiredEngine.Reset();
			SimChip root = RewiredEngine.BuildChip(chip, library);
			executors.Clear();
			void Remember(SimChip c)
			{
				if (c.CompiledExecutor != null) executors.Add((c, c.CompiledExecutor));
				foreach (SimChip child in c.SubChips) Remember(child);
			}

			Remember(root);
			EnginePaths.Force(EnginePath.Reference)(root);
			List<SimPin> pins = new();
			void Collect(SimChip c)
			{
				pins.AddRange(c.InputPins);
				pins.AddRange(c.OutputPins);
				foreach (SimChip child in c.SubChips) Collect(child);
			}

			Collect(root);
			return (root, pins.ToArray());
		}

		static uint[] State(SimPin[] pins) => pins.Select(p => p.State).ToArray();

		static uint[] Memory(SimChip chip) =>
			chip.SubChips.SelectMany(Memory).Concat(chip.ChipType == ChipType.Key ? Array.Empty<uint>() : chip.InternalState).ToArray();

		void AssertGpuIsRunning(SimChip root) => Assert.IsTrue(GpuSimulator.IsRunning(root), GpuSimulator.Status);

		// Runs the same steps from the same state on both, with set called before each step.
		void Compare(ChipDescription chip, ChipLibrary library, int warmUp, int steps, int clockSteps, Action<int, DevPinInstance[]> set = null)
		{
			(SimChip root, SimPin[] pins) = Build(chip, library);
			DevPinInstance[] inputs = chip.InputPins.Select(p => new DevPinInstance(p, true)).ToArray();
			RewiredEngine.StepsPerClockTransition = clockSteps;

			void Step(int i)
			{
				set?.Invoke(i, inputs);
				RewiredEngine.RunStep(root, inputs, null);
			}

			for (int i = -warmUp; i < 0; i++) Step(i);
			SimulationStateSnapshot start = SimulationStateSnapshot.Capture(root);
			int startFrame = RewiredEngine.SimulationFrame;

			uint[][] expected = new uint[steps][];
			for (int i = 0; i < steps; i++)
			{
				Step(i);
				expected[i] = State(pins);
			}
			uint[] expectedMemory = Memory(root);

			RewiredEngine.PrepareForSnapshotRestore(root);
			Assert.IsTrue(start.Restore(root, out string failure), failure);
			RewiredEngine.RestoreSimulationFrame(startFrame);
			// The GPU joins NANDs only inside chips that have one of these.
			foreach ((SimChip c, CompiledChipExecutor executor) in executors) c.CompiledExecutor = executor;
			GpuSimulator.SelectedDevice = device;

			for (int i = 0; i < steps; i++)
			{
				Step(i);
				AssertGpuIsRunning(root);
				Assert.IsTrue(RewiredEngine.Diagnostics.SettleConverged, $"step {i} did not settle");
				RewiredEngine.SynchronizePins();
				uint[] actual = State(pins);
				if (actual.AsSpan().SequenceEqual(expected[i])) continue;

				int at = Enumerable.Range(0, pins.Length).First(k => actual[k] != expected[i][k]);
				int wrong = Enumerable.Range(0, pins.Length).Count(k => actual[k] != expected[i][k]);
				SimChip owner = pins[at].parentChip;
				Assert.Fail($"step {i}: {wrong} of {pins.Length} pins differ; the first is pin {pins[at].ID} of {owner.Description.Name}[{owner.ID}]: {actual[at]:X8}, expected {expected[i][at]:X8}");
			}

			CollectionAssert.AreEqual(expectedMemory, Memory(root));
		}

		static (ChipDescription root, ChipLibrary library) LoadExample(string project)
		{
			string folder = Path.Combine(UnityEngine.Application.dataPath, "Resources", "BundledProjects", project);
			string startChip = Serializer.DeserializeProjectDescription(File.ReadAllText(Path.Combine(folder, "ProjectDescription.json"))).StartupChipName;
			ChipDescription[] chips = Directory.GetFiles(Path.Combine(folder, "Chips"), "*.json").OrderBy(f => f)
				.Select(f => Serializer.DeserializeChipDescription(File.ReadAllText(f))).ToArray();

			// CPU8's program ends in a jump to itself after some 40 steps; make it start over.
			foreach (SubChipDescription rom in chips.SelectMany(c => c.SubChips))
			{
				if (rom.InternalData?.Length > 11 && rom.InternalData[11] == 0xD80B) rom.InternalData[11] = 0xD800;
			}

			return (chips.Single(c => c.Name == startChip), TestLibrary.Create(chips));
		}

		// wideWork 1: every cycle runs on the whole card; a huge one: none.
		[TestCase("Snake", 1)]
		[TestCase("Snake", int.MaxValue)]
		[TestCase("Snake", EveryGate)]
		[TestCase("CPU8", EveryGate)]
		[TestCase("Core8", EveryGate)]
		[TestCase("PIX8", EveryGate)]
		[TestCase("CPU8", 1000)]
		[TestCase("CPU8", int.MaxValue)]
		[TestCase("Core8", 100)]
		[TestCase("PIX8", 1000)]
		[TestCase("PIX8", int.MaxValue)]
		public void ExampleProjectRunsTheSame(string project, int wideWork)
		{
			Choose(wideWork);
			(ChipDescription root, ChipLibrary library) = LoadExample(project);
			int clock = Array.FindIndex(root.InputPins, p => p.Name == "CLK");
			Compare(root, library, 300, 300, 1, (i, inputs) =>
			{
				if (clock >= 0) inputs[clock].Pin.PlayerInputState = (uint)(i & 1);
			});
		}

		static ChipLibrary Builtins => TestLibrary.Create();

		static PinAddress In(ChipLibrary library, ChipType type, int chip, int pin) =>
			new(chip, library.GetChipDescription(ChipTypeHelper.GetName(type)).InputPins[pin].ID);

		static PinAddress Out(ChipLibrary library, ChipType type, int chip, int pin) =>
			new(chip, library.GetChipDescription(ChipTypeHelper.GetName(type)).OutputPins[pin].ID);

		// Every kind of chip in one circuit: an 8-bit input and a clock drive a ROM, both old
		// displays, a pulse, splits and merges, and two tri-state buffers taking turns on a wire.
		static ChipDescription EveryKindOfChip(ChipLibrary library)
		{
			ChipBuilder b = new("Everything");
			PinAddress a = b.Input("A", PinBitCount.Bit8);
			PinAddress clk = b.Input("CLK");
			PinAddress Add(ChipType type, params PinAddress[] inputs) => AddAll(type, inputs)[0];
			PinAddress[] AddAll(ChipType type, params PinAddress[] inputs)
			{
				int id = b.Chip(ChipTypeHelper.GetName(type));
				for (int i = 0; i < inputs.Length; i++) b.Wire(inputs[i], In(library, type, id, i));
				int count = library.GetChipDescription(ChipTypeHelper.GetName(type)).OutputPins.Length;
				return Enumerable.Range(0, count).Select(i => Out(library, type, id, i)).ToArray();
			}

			PinAddress[] nibbles = AddAll(ChipType.Split_8To4Bit, a);
			PinAddress[] bits = AddAll(ChipType.Split_8To1Bit, a);
			PinAddress[] low = AddAll(ChipType.Split_4To1Bit, nibbles[1]);
			PinAddress whole = Add(ChipType.Merge_4To8Bit, nibbles[1], nibbles[0]);
			PinAddress swapped = Add(ChipType.Merge_1To8Bit, Enumerable.Reverse(bits).ToArray());
			PinAddress four = Add(ChipType.Merge_1To4Bit, Enumerable.Reverse(low).ToArray());
			PinAddress[] rom = AddAll(ChipType.Rom_256x16, swapped);

			PinAddress enable = bits[0];
			PinAddress disable = Add(ChipType.Nand, enable, enable);
			PinAddress left = Add(ChipType.TriStateBuffer, rom[0], enable);
			PinAddress right = Add(ChipType.TriStateBuffer, whole, disable);
			int bus = b.Chip(ChipTypeHelper.GetName(ChipType.Bus_8Bit));
			b.Wire(left, In(library, ChipType.Bus_8Bit, bus, 0));
			b.Wire(right, In(library, ChipType.Bus_8Bit, bus, 0));
			PinAddress busOut = Out(library, ChipType.Bus_8Bit, bus, 0);

			PinAddress pulse = Add(ChipType.Pulse, bits[3]);
			PinAddress[] rgb = AddAll(ChipType.DisplayRGB, busOut, nibbles[0], four, nibbles[1], bits[1], bits[2], bits[4], clk);
			PinAddress dot = Add(ChipType.DisplayDot, busOut, pulse, bits[1], bits[5], bits[6], clk);
			PinAddress[] screen = AddAll(ChipType.DisplayRGB64, a, rom[1], nibbles[0], four, nibbles[1], bits[1], bits[2], bits[4], clk);

			b.Wire(busOut, b.Output("BUS", PinBitCount.Bit8));
			b.Wire(rgb[0], b.Output("R", PinBitCount.Bit4));
			b.Wire(dot, b.Output("DOT"));
			b.Wire(screen[2], b.Output("B", PinBitCount.Bit4));

			ChipDescription chip = b.Build();
			Random random = new(3);
			for (int i = 0; i < chip.SubChips.Length; i++)
			{
				if (chip.SubChips[i].Name == ChipTypeHelper.GetName(ChipType.Rom_256x16)) chip.SubChips[i].InternalData = Enumerable.Range(0, 256).Select(_ => (uint)random.Next(65536)).ToArray();
				if (chip.SubChips[i].Name == ChipTypeHelper.GetName(ChipType.Pulse)) chip.SubChips[i].InternalData = new uint[] { 3, 0, 0 };
			}

			return chip;
		}

		static Action<int, DevPinInstance[]> RandomInputs(int seed)
		{
			uint Value(int step, int pin) => (uint)new Random(seed + step * 31 + pin).Next(256);
			return (i, inputs) =>
			{
				inputs[0].Pin.PlayerInputState = Value(i / 2, 0);
				inputs[1].Pin.PlayerInputState = (uint)(i & 1);
			};
		}

		[TestCase(1)]
		[TestCase(int.MaxValue)]
		[TestCase(EveryGate)]
		public void EveryKindOfChipRunsTheSame(int wideWork)
		{
			Choose(wideWork);
			ChipLibrary library = Builtins;
			Compare(EveryKindOfChip(library), library, 20, 400, 1, RandomInputs(7));
		}

		// The order in which the card's threads get to their work must not matter: the same start
		// gives the same pins after every step, however the work is shared out.
		[TestCase("Snake")]
		[TestCase("CPU8")]
		[TestCase("PIX8")]
		public void EveryRunIsTheSame(string project)
		{
			(ChipDescription chip, ChipLibrary library) = LoadExample(project);
			(SimChip root, SimPin[] pins) = Build(chip, library);
			foreach ((SimChip c, CompiledChipExecutor executor) in executors) c.CompiledExecutor = executor;
			EveryRunIsTheSame(root, pins, chip, 40, 150, int.MaxValue, int.MaxValue, 1, 1, 50, 1000, 4000, EveryGate, EveryGate);
		}

		[Test]
		public void EveryRunOfConflictsAndOscillationsIsTheSame()
		{
			ChipLibrary library = Builtins;
			ChipBuilder b = new("Unruly");
			PinAddress a = b.Input("A");
			PinAddress c = b.Input("B");
			for (int i = 0; i < 40; i++)
			{
				// Two NANDs that often disagree on one wire, a gate that oscillates while A is
				// high, and a latch that is let go of on both sides at the same time.
				int left = b.Nand(a, c);
				int right = b.Nand(c, c);
				int reader = b.Chip(ChipTypeHelper.GetName(ChipType.Nand));
				foreach (int driver in new[] { left, right }) b.Wire(ChipBuilder.NandOutput(driver), In(library, ChipType.Nand, reader, 0));
				b.Wire(a, In(library, ChipType.Nand, reader, 1));
				int ring = b.Chip(ChipTypeHelper.GetName(ChipType.Nand));
				b.Wire(ChipBuilder.NandOutput(reader), In(library, ChipType.Nand, ring, 0));
				b.Wire(ChipBuilder.NandOutput(ring), In(library, ChipType.Nand, ring, 1));
				int q = b.Chip(ChipTypeHelper.GetName(ChipType.Nand));
				int notQ = b.Nand(c, ChipBuilder.NandOutput(q));
				b.Wire(c, In(library, ChipType.Nand, q, 0));
				b.Wire(ChipBuilder.NandOutput(notQ), In(library, ChipType.Nand, q, 1));
			}

			ChipDescription chip = b.Build();
			(SimChip root, SimPin[] pins) = Build(chip, library);
			EveryRunIsTheSame(root, pins, chip, 5, 60, int.MaxValue, int.MaxValue, 1, 1, 50);
			EveryRunIsTheSame(root, pins, chip, 5, 60, EveryGate, EveryGate, EveryGate);
		}

		void EveryRunIsTheSame(SimChip root, SimPin[] pins, ChipDescription chip, int warmUp, int steps, params int[] modes)
		{
			DevPinInstance[] inputs = chip.InputPins.Select(p => new DevPinInstance(p, true)).ToArray();
			RewiredEngine.StepsPerClockTransition = 1;
			void Step(int i)
			{
				for (int k = 0; k < inputs.Length; k++) inputs[k].Pin.PlayerInputState = (uint)(i >> k) & 1;
				RewiredEngine.RunStep(root, inputs, null);
			}

			for (int i = 0; i < warmUp; i++) Step(i);
			// Not a SimulationStateSnapshot: the engine may change the order of a chip's subchips.
			uint[] start = State(pins);
			List<(uint[] memory, uint[] copy)> memories = new();
			void Remember(SimChip c)
			{
				memories.Add((c.InternalState, (uint[])c.InternalState.Clone()));
				foreach (SimChip child in c.SubChips) Remember(child);
			}

			Remember(root);
			int startFrame = RewiredEngine.SimulationFrame;
			uint[][] first = null;
			foreach (int wideWork in modes)
			{
				GpuSimulator.SelectedDevice = string.Empty;
				RewiredEngine.PrepareForSnapshotRestore(root);
				for (int k = 0; k < pins.Length; k++) pins[k].State = start[k];
				foreach ((uint[] memory, uint[] copy) in memories) copy.CopyTo(memory, 0);
				RewiredEngine.RestoreSimulationFrame(startFrame);
				GpuSimulator.SelectedDevice = device;
				Choose(wideWork);
				uint[][] states = new uint[steps][];
				for (int i = 0; i < steps; i++)
				{
					Step(i);
					AssertGpuIsRunning(root);
					RewiredEngine.SynchronizePins();
					states[i] = State(pins);
					if (first == null) continue;
					int wrong = Enumerable.Range(0, pins.Length).Count(k => states[i][k] != first[i][k]);
					Assert.AreEqual(0, wrong, $"pins differ at step {i} (wideWork {wideWork})");
				}

				first ??= states;
			}
		}

		// A pulse as long as three gate delays, from a signal and its late inverse, sets a latch.
		// It only exists if every NAND keeps its delay.
		[TestCase(int.MaxValue)]
		[TestCase(EveryGate)]
		public void GateDelaysOutsideChipsAreKept(int wideWork)
		{
			Choose(wideWork);
			ChipLibrary library = Builtins;
			ChipBuilder b = new("Pulse");
			PinAddress a = b.Input("A");
			PinAddress reset = b.Input("R");
			PinAddress wire = a;
			for (int i = 0; i < 3; i++) wire = ChipBuilder.NandOutput(b.Nand(wire, wire));
			int pulse = b.Nand(a, wire);
			int q = b.Chip(ChipTypeHelper.GetName(ChipType.Nand));
			int notQ = b.Nand(ChipBuilder.NandOutput(q), reset);
			b.Wire(ChipBuilder.NandOutput(pulse), In(library, ChipType.Nand, q, 0));
			b.Wire(ChipBuilder.NandOutput(notQ), In(library, ChipType.Nand, q, 1));
			b.Wire(ChipBuilder.NandOutput(q), b.Output("Q"));

			TestCircuit t = new(b.Build(), library);
			GpuSimulator.SelectedDevice = device;
			t.Set("R", 0);
			t.Step(3);
			AssertGpuIsRunning(t.Root);
			t.Set("R", 1);
			t.Step(2);
			RewiredEngine.SynchronizePins();
			Assert.AreEqual(0, t.Get("Q"));
			t.Set("A", 1);
			t.Step(2);
			RewiredEngine.SynchronizePins();
			Assert.AreEqual(1, t.Get("Q"));
		}

		[TestCase("Snake", 1, int.MaxValue)]
		[TestCase("PIX8", 3, int.MaxValue)]
		[TestCase("Snake", 1, EveryGate)]
		[TestCase("PIX8", 3, EveryGate)]
		public void StepsRunTogetherAreTheSameAsOneByOne(string project, int clockSteps, int wideWork)
		{
			Choose(wideWork);
			(ChipDescription chip, ChipLibrary library) = LoadExample(project);
			(SimChip root, SimPin[] pins) = Build(chip, library);
			DevPinInstance[] inputs = chip.InputPins.Select(p => new DevPinInstance(p, true)).ToArray();
			RewiredEngine.StepsPerClockTransition = clockSteps;
			for (int i = 0; i < 50; i++) RewiredEngine.RunStep(root, inputs, null);
			SimulationStateSnapshot start = SimulationStateSnapshot.Capture(root);
			int startFrame = RewiredEngine.SimulationFrame;
			for (int i = 0; i < 201; i++) RewiredEngine.RunStep(root, inputs, null);
			uint[] expected = State(pins);
			uint[] expectedMemory = Memory(root);

			RewiredEngine.PrepareForSnapshotRestore(root);
			Assert.IsTrue(start.Restore(root, out _));
			RewiredEngine.RestoreSimulationFrame(startFrame);
			GpuSimulator.SelectedDevice = device;
			Assert.AreEqual(1, RewiredEngine.RunSteps(root, inputs, null, 50), "the first step takes the circuit over");
			for (int done = 1; done < 201; done += 50) Assert.AreEqual(50, RewiredEngine.RunSteps(root, inputs, null, 50));
			RewiredEngine.SynchronizePins();
			Assert.AreEqual(startFrame + 201, RewiredEngine.SimulationFrame);
			CollectionAssert.AreEqual(expected, State(pins));
			CollectionAssert.AreEqual(expectedMemory, Memory(root));
		}

		// State must survive every change of engine, in both directions.
		[TestCase(int.MaxValue)]
		[TestCase(EveryGate)]
		public void SwitchingEnginesWhileRunningChangesNothing(int wideWork)
		{
			Choose(wideWork);
			(ChipDescription chip, ChipLibrary library) = LoadExample("Core8");
			(SimChip root, SimPin[] pins) = Build(chip, library);
			DevPinInstance[] inputs = chip.InputPins.Select(p => new DevPinInstance(p, true)).ToArray();
			RewiredEngine.StepsPerClockTransition = 1;
			for (int i = 0; i < 200; i++) RewiredEngine.RunStep(root, inputs, null);

			SimulationStateSnapshot start = SimulationStateSnapshot.Capture(root);
			int startFrame = RewiredEngine.SimulationFrame;
			uint[] Run(bool switching)
			{
				for (int i = 0; i < 200; i++)
				{
					if (switching && i % 20 == 0) GpuSimulator.SelectedDevice = i % 40 == 0 ? device : string.Empty;
					RewiredEngine.RunStep(root, inputs, null);
					if (switching) Assert.AreEqual(i % 40 < 20, GpuSimulator.IsRunning(root), $"step {i}");
				}

				RewiredEngine.SynchronizePins();
				return State(pins);
			}

			uint[] expected = Run(false);
			RewiredEngine.PrepareForSnapshotRestore(root);
			Assert.IsTrue(start.Restore(root, out _));
			RewiredEngine.RestoreSimulationFrame(startFrame);
			CollectionAssert.AreEqual(expected, Run(true));
		}

		[TestCase(int.MaxValue)]
		[TestCase(EveryGate)]
		public void EditedRomIsUsed(int wideWork)
		{
			Choose(wideWork);
			ChipLibrary library = Builtins;
			ChipBuilder b = new("RomTest");
			int rom = b.Chip(ChipTypeHelper.GetName(ChipType.Rom_256x16));
			b.Wire(b.Input("A", PinBitCount.Bit8), In(library, ChipType.Rom_256x16, rom, 0));
			b.Wire(Out(library, ChipType.Rom_256x16, rom, 1), b.Output("D", PinBitCount.Bit8));

			TestCircuit c = new(b.Build(), library);
			GpuSimulator.SelectedDevice = device;
			c.Set("A", 5);
			c.Step(3);
			AssertGpuIsRunning(c.Root);
			c.Root.SubChips[0].UpdateInternalState(Enumerable.Repeat(0x7Bu, 256).ToArray());
			c.Step();
			RewiredEngine.SynchronizePins();
			Assert.AreEqual(0x7B, c.Get("D"));
		}

		// A wire added while the GPU runs takes effect, and the GPU goes on with it.
		[TestCase(int.MaxValue)]
		[TestCase(EveryGate)]
		public void EditedCircuitGoesOn(int wideWork)
		{
			Choose(wideWork);
			ChipLibrary library = Builtins;
			ChipBuilder b = new("EditTest");
			PinAddress input = b.Input("A");
			PinAddress output = b.Output("Y");
			int nand = b.Chip(ChipTypeHelper.GetName(ChipType.Nand));
			b.Wire(input, In(library, ChipType.Nand, nand, 0));
			b.Wire(ChipBuilder.NandOutput(nand), output);

			TestCircuit c = new(b.Build(), library);
			GpuSimulator.SelectedDevice = device;
			c.Set("A", 1);
			c.Step(3);
			AssertGpuIsRunning(c.Root);
			RewiredEngine.SynchronizePins();
			Assert.AreEqual(1, c.Get("Y"), "the second input is not connected");

			RewiredEngine.AddConnection(c.Root, input, In(library, ChipType.Nand, nand, 1));
			RewiredEngine.ApplyPendingModifications();
			c.Step();
			AssertGpuIsRunning(c.Root);
			RewiredEngine.SynchronizePins();
			Assert.AreEqual(0, c.Get("Y"));
		}

		[TestCase(1)]
		[TestCase(int.MaxValue)]
		[TestCase(EveryGate)]
		public void OscillatorIsReportedAndRecovers(int wideWork)
		{
			Choose(wideWork);
			ChipLibrary library = Builtins;
			ChipBuilder b = new("Oscillator");
			PinAddress run = b.Input("RUN");
			PinAddress output = b.Output("Y");
			int nand = b.Chip(ChipTypeHelper.GetName(ChipType.Nand));
			b.Wire(run, In(library, ChipType.Nand, nand, 0));
			b.Wire(ChipBuilder.NandOutput(nand), In(library, ChipType.Nand, nand, 1));
			b.Wire(ChipBuilder.NandOutput(nand), output);

			TestCircuit c = new(b.Build(), library);
			GpuSimulator.SelectedDevice = device;
			c.Set("RUN", 0);
			c.Step(3);
			AssertGpuIsRunning(c.Root);
			c.Set("RUN", 1);
			c.Step();
			Assert.IsFalse(RewiredEngine.Diagnostics.SettleConverged);
			c.Set("RUN", 0);
			c.Step(2);
			Assert.IsTrue(RewiredEngine.Diagnostics.SettleConverged);
			RewiredEngine.SynchronizePins();
			Assert.AreEqual(1, c.Get("Y"));
		}

		// Whatever it decides, the circuit has to go on as if nothing happened.
		[TestCase("Snake")]
		[TestCase("PIX8")]
		public void AutomaticChoiceChangesNothing(string project)
		{
			(ChipDescription chip, ChipLibrary library) = LoadExample(project);
			(SimChip root, SimPin[] pins) = Build(chip, library);
			DevPinInstance[] inputs = chip.InputPins.Select(p => new DevPinInstance(p, true)).ToArray();
			RewiredEngine.StepsPerClockTransition = 1;
			for (int i = 0; i < 50; i++) RewiredEngine.RunStep(root, inputs, null);
			uint[] start = State(pins);
			SimulationStateSnapshot snapshot = SimulationStateSnapshot.Capture(root);
			int startFrame = RewiredEngine.SimulationFrame;

			GpuSimulator.Mode = GpuMode.Auto;
			GpuSimulator.SelectedDevice = device;
			int steps = 0;
			System.Diagnostics.Stopwatch timer = System.Diagnostics.Stopwatch.StartNew();
			bool usedGpu = false;
			while (!EngineChooser.Decided && timer.Elapsed.TotalSeconds < 60)
			{
				steps += RewiredEngine.RunSteps(root, inputs, null, 20);
				usedGpu |= GpuSimulator.IsRunning(root);
			}

			Assert.IsTrue(EngineChooser.Decided);
			Assert.IsTrue(usedGpu, "the graphics card should have been tried; " + GpuSimulator.Status);
			for (int i = 0; i < 100; i++) steps += RewiredEngine.RunSteps(root, inputs, null, 20);
			RewiredEngine.SynchronizePins();
			uint[] actual = State(pins);

			GpuSimulator.SelectedDevice = string.Empty;
			RewiredEngine.PrepareForSnapshotRestore(root);
			Assert.IsTrue(snapshot.Restore(root, out string failure), failure);
			CollectionAssert.AreEqual(start, State(pins));
			RewiredEngine.RestoreSimulationFrame(startFrame);
			GpuSimulator.Mode = GpuMode.EveryGate; // not the processor: without its short cuts it would take long
			GpuSimulator.SelectedDevice = device;
			for (int i = 0; i < steps;) i += RewiredEngine.RunSteps(root, inputs, null, Math.Min(20, steps - i));
			RewiredEngine.SynchronizePins();
			CollectionAssert.AreEqual(State(pins), actual);
		}

		[Test]
		public void MissingDeviceFallsBackToTheProcessor()
		{
			(ChipDescription chip, ChipLibrary library) = LoadExample("Core8");
			TestCircuit c = new(chip, library);
			GpuSimulator.SelectedDevice = "no such card";
			c.Step(5);
			Assert.IsFalse(GpuSimulator.IsRunning(c.Root));
			StringAssert.Contains("not found", GpuSimulator.Status);
		}

		// Not part of a normal run: dotnet test --filter Name~GpuSpeed
		[TestCase("Snake")]
		[TestCase("CPU8")]
		[TestCase("Core8")]
		[TestCase("PIX8")]
		[Explicit]
		public void GpuSpeed(string project)
		{
			(ChipDescription chip, ChipLibrary library) = LoadExample(project);
			RewiredEngine.Reset();
			SimChip root = RewiredEngine.BuildChip(chip, library);
			DevPinInstance[] inputs = chip.InputPins.Select(p => new DevPinInstance(p, true)).ToArray();
			int clock = Array.FindIndex(chip.InputPins, p => p.Name == "CLK");
			RewiredEngine.StepsPerClockTransition = 1;

			Choose(int.Parse(Environment.GetEnvironmentVariable("WIDE") ?? "0"));
			int batch = int.Parse(Environment.GetEnvironmentVariable("BATCH") ?? "20");
			GpuSweepEngine.FixedGroups = int.Parse(Environment.GetEnvironmentVariable("GROUPS_") ?? "0");
			string line = project;
			foreach (string on in new[] { string.Empty, device })
			{
				GpuSimulator.SelectedDevice = on;
				void Run(int steps)
				{
					for (int i = 0; i < steps;)
					{
						if (clock >= 0) inputs[clock].Pin.PlayerInputState = (uint)(i & 1);
						i += RewiredEngine.RunSteps(root, inputs, null, clock >= 0 ? 1 : Math.Min(batch, steps - i));
					}
				}

				Run(500);
				System.Diagnostics.Stopwatch timer = System.Diagnostics.Stopwatch.StartNew();
				Run(4000);
				line += $" | {GpuSimulator.Status}: {4000 / timer.Elapsed.TotalSeconds:F0} steps/s, {RewiredEngine.Diagnostics.DeltaCycles} deltas";
			}

			TestContext.Progress.WriteLine(line);
		}
	}
}
