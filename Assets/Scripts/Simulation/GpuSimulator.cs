using System;
using System.Collections.Generic;
using System.Linq;
using DLS.Description;
using DLS.Game;

namespace DLS.Simulation
{
	// Experimental: runs the simulation on a graphics card (Settings > Simulation), through
	// Vulkan so that NVIDIA, AMD and Intel cards all work.
	//
	// DeterministicSimulator still powers a circuit on and settles it after every edit. Once it
	// has run a step, the whole circuit is flattened to gates (GpuNetlist) and the graphics
	// card simulates it from there. While it does, the card holds the state of every signal;
	// SynchronizePins copies it back to the SimPins when something wants to look at them, and
	// Release hands the circuit back to DeterministicSimulator. Anything the card cannot do,
	// and any error, ends in Release, so the simulation always goes on.
	//
	// Everything but Devices, SelectedDevice and Status is used from the simulation thread only.
	public static class GpuSimulator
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

		static volatile string selectedDevice = string.Empty;
		static volatile string status = string.Empty;

		static SimChip root;
		static GpuNetlist netlist;
		static VulkanCompute.Session session;
		static string sessionDevice;
		// Stays set until the selection or the circuit changes, so a failure is not retried on every step.
		static string failedDevice;
		static SimChip failedRoot;

		static bool evaluateAll;
		static bool pinsAreCurrent;

		static int[] parameters;
		static uint[] values; // the last copy of the signals
		static uint[] newValues;
		static uint[] sequentialMemory;
		static uint[] changes;
		static int changeCount;
		static uint[] result;
		static uint[] sourceValues;
		static uint[] pulseWidths;
		static uint[][] romContents;
		static DevPinInstance[] boundInputs;
		static DevPinInstance[] boundInputsCopy;
		static int[] inputSlots;
		static uint[] inputValues;

		// The GPUs that can simulate, fastest first. The first call loads the graphics drivers
		// and can take a moment.
		public static string[] Devices
		{
			get
			{
				VulkanCompute.Device[] devices = VulkanCompute.Devices;
				string[] names = new string[devices.Length];
				for (int i = 0; i < names.Length; i++) names[i] = devices[i].Name;
				return names;
			}
		}

		// Why Devices is empty, in a few words.
		public static string NoDeviceReason => VulkanCompute.Problem;

		// The name of the device to simulate on; empty for the processor.
		public static string SelectedDevice
		{
			get => selectedDevice;
			set => selectedDevice = value ?? string.Empty;
		}

		// For people: what is simulating now, or why the chosen device is not.
		public static string Status => status.Length > 0 ? status : "CPU";

		public static bool IsRunningOnGpu => session != null;

		public static int GateCount => netlist?.OpCount ?? 0;

		internal static bool IsRunning(SimChip chip) => session != null && chip != null && ReferenceEquals(chip, root);

		// Something looks at pins after every single step.
		internal static bool PinsAreWatched => SimulationWaveformRecorder.HasProbes || SimulationBreakpoints.Count > 0 || SimulationBenchmark.Active || SimulationProfiler.Enabled;

		internal static int LastDeltaCycles { get; private set; }
		internal static int LastGateEvaluations { get; private set; }
		internal static bool LastSettleConverged { get; private set; } = true;

		// Runs steps, which all see the same inputs and keys, if the graphics card is chosen and
		// can simulate this circuit.
		internal static bool TryRunSteps(SimChip chip, DevPinInstance[] inputPins, SimAudio audio, int steps)
		{
			string device = selectedDevice;
			if (session != null && (device != sessionDevice || !ReferenceEquals(chip, root) || SimulationReplayRecorder.Enabled)) Release();

			if (device.Length == 0)
			{
				if (status.Length > 0) status = string.Empty;
				failedDevice = null;
				return false;
			}

			// Recordings start from and compare with the pins on every step.
			if (chip == null || SimulationReplayRecorder.Enabled) return false;
			if (session == null && !TryTakeOver(chip, device, inputPins, audio)) return false;

			try
			{
				RunSteps(inputPins ?? Array.Empty<DevPinInstance>(), audio, steps);
				return true;
			}
			catch (Exception e)
			{
				Fail(chip, device, e.Message);
				return false;
			}
		}

		static void Fail(SimChip chip, string device, string reason)
		{
			Release();
			failedDevice = device;
			failedRoot = chip;
			status = "CPU (GPU: " + reason + ")";
		}

		static bool TryTakeOver(SimChip chip, string device, DevPinInstance[] inputPins, SimAudio audio)
		{
			if (failedDevice == device && ReferenceEquals(failedRoot, chip)) return false;

			VulkanCompute.Device found = Array.Find(VulkanCompute.Devices, d => d.Name == device);
			if (found == null)
			{
				Fail(chip, device, "device not found");
				return false;
			}

			DeterministicSimulator.EnsureInitialized(chip, inputPins, audio);
			if (!DeterministicSimulator.TryHandOver(chip)) return false;

			try
			{
				Start(chip, found);
				status = found.Name;
				return true;
			}
			catch (Exception e)
			{
				Fail(chip, device, e.Message);
				return false;
			}
		}

		static void Start(SimChip chip, VulkanCompute.Device device)
		{
			netlist = new GpuNetlist(chip);
			if (netlist.OpCount == 0) throw new NotSupportedException("the circuit has no gates");

			values = netlist.InitialValues.ToArray();
			newValues = new uint[values.Length];
			sequentialMemory = new uint[Math.Max(1, netlist.SequentialMemoryLength)];
			changes = new uint[Math.Max(1, (netlist.Sources.Count + netlist.RootInputs.Count) * 2)];
			result = new uint[GpuKernel.ResultWords + netlist.Buzzers.Count * 2];
			sourceValues = new uint[netlist.Sources.Count];
			for (int i = 0; i < sourceValues.Length; i++) sourceValues[i] = values[netlist.Sources[i].slot];
			pulseWidths = new uint[netlist.SequentialChips.Count];
			for (int i = 0; i < pulseWidths.Length; i++) pulseWidths[i] = PulseWidth(i);
			romContents = new uint[netlist.Roms.Count][];
			for (int i = 0; i < romContents.Length; i++) romContents[i] = (uint[])netlist.Roms[i].chip.InternalState.Clone();

			List<int> slotLists = new();
			foreach ((SimChip _, int frequency, int volume) in netlist.Buzzers)
			{
				slotLists.Add(frequency);
				slotLists.Add(volume);
			}

			int clockCount = 0;
			foreach ((SimChip source, int slot) in netlist.Sources)
			{
				if (source.ChipType != ChipType.Clock) continue;
				slotLists.Add(slot);
				clockCount++;
			}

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
				values,
				new uint[netlist.SlotCount],
				new int[netlist.SlotCount * 2],
				new uint[netlist.SlotCount],
				NotEmpty(netlist.Memory.ToArray()),
				NotEmpty(netlist.Sequential.ToArray()),
				changes,
				NotEmpty(slotLists.ToArray()),
				result,
				parameters,
				new uint[netlist.SlotCount + netlist.Fanout.Length / GpuNetlist.OpInts / 8 + 1],
				new int[StateWords]
			};
			int workGroupSize = Math.Min(PreferredWorkGroupSize, device.MaxWorkGroupSize);
			session = new VulkanCompute.Session(device, Convert.FromBase64String(GpuKernel.SpirV), workGroupSize, CreateRuns(), buffers, new[] { ChangesBuffer, ResultBuffer, ParametersBuffer });
			sessionDevice = device.Name;
			root = chip;

			boundInputs = null;
			evaluateAll = true;
			pinsAreCurrent = true;
		}


		static T[] NotEmpty<T>(T[] array) => array.Length > 0 ? array : new T[4];

		static uint PulseWidth(int sequentialChip)
		{
			SimChip chip = netlist.SequentialChips[sequentialChip].chip;
			return chip.ChipType == ChipType.Pulse ? chip.InternalState[0] : 0;
		}

		static void RunSteps(DevPinInstance[] inputPins, SimAudio audio, int steps)
		{
			DeterministicSimulator.BeginExternalStep(audio);

			changeCount = 0;
			ApplyInputs(inputPins);
			UpdateKeys();
			UploadEditedMemory();
			if (changeCount > 0) session.Write(ChangesBuffer, changes, 0, changeCount * 2);
			parameters[6] = changeCount;
			parameters[7] = evaluateAll ? 1 : 0;
			parameters[8] = Simulator.simulationFrame + 1;
			parameters[9] = steps;
			parameters[10] = Simulator.stepsPerClockTransition;
			tuner.Begin();
			parameters[11] = tuner.WideWork;
			RunToTheEnd();
			tuner.End(steps);
			Simulator.simulationFrame += steps;

			evaluateAll = false;
			pinsAreCurrent = false;
			LastSettleConverged = result[0] != 0;
			LastDeltaCycles = (int)result[1] / steps;
			LastGateEvaluations = (int)result[2] / steps; // signals that changed

			if (audio != null)
			{
				for (int i = 0; i < netlist.Buzzers.Count; i++)
				{
					int at = GpuKernel.ResultWords + i * 2;
					audio.RegisterNote((int)(result[at] & 0xFF), PinState.GetBitStates(result[at + 1]));
				}
			}

			if (PinsAreWatched) SynchronizePins();
			DeterministicSimulator.EndExternalStep(LastDeltaCycles, LastGateEvaluations, LastSettleConverged);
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

		static void RunToTheEnd()
		{
			int run = 0;
			if (parameters[11] != int.MaxValue)
			{
				for (run = 1; run < RunRounds.Length && RunRounds[run - 1] < expectedRounds; run++) { }
			}

			parameters[12] = 0;
			for (int tries = 0;; tries++)
			{
				session.Write(ParametersBuffer, parameters, 0, parameters.Length);
				notDone[0] = 0;
				session.Write(ResultBuffer, notDone, 3, 1);
				session.Run(run);
				session.Read(ResultBuffer, result, result.Length);
				if (result[3] != 0) break;
				if (tries > 10000) throw new TimeoutException("the simulation did not get to the end of the step");

				parameters[12] = 1; // go on from where this run stopped
				run = Math.Min(run + 1, RunRounds.Length);
			}

			expectedRounds = (int)result[3] - 1;
		}

		static readonly uint[] notDone = new uint[1];
		static int expectedRounds;

		// How much work a cycle must have to run on the whole card depends on the card and the
		// circuit. This tries some limits for a moment, keeps the fastest, and tries again later.
		sealed class Tuner
		{
			static readonly int[] Limits = { int.MaxValue, 16384, 4096, 1024 };
			const int SamplesPerLimit = 24;
			const double RestMs = 20000;

			readonly double[] ms = new double[Limits.Length];
			readonly long[] steps = new long[Limits.Length];
			readonly System.Diagnostics.Stopwatch run = new();
			readonly System.Diagnostics.Stopwatch rest = new();
			int trial; // counts through every limit, SamplesPerLimit times
			int best;

			public int Fixed; // for tests; 0 = tune

			public int WideWork => Fixed > 0 ? Fixed : Limits[Limit];
			int Limit => rest.IsRunning ? best : trial / 3 % Limits.Length;

			public void Begin() => run.Restart();

			public void End(int stepCount)
			{
				if (rest.IsRunning)
				{
					if (rest.Elapsed.TotalMilliseconds < RestMs) return;
					rest.Reset();
					trial = 0;
					Array.Clear(ms, 0, ms.Length);
					Array.Clear(steps, 0, steps.Length);
					return;
				}

				// The first run of three after a change of limit does not count.
				if (trial % 3 > 0)
				{
					ms[Limit] += run.Elapsed.TotalMilliseconds;
					steps[Limit] += stepCount;
				}

				if (++trial < Limits.Length * SamplesPerLimit) return;
				best = 0;
				for (int i = 1; i < Limits.Length; i++)
				{
					if (ms[i] * steps[best] < ms[best] * steps[i]) best = i;
				}

				rest.Restart();
			}
		}

		static Tuner tuner = new();

		// For tests: how much work makes a cycle run on the whole card; 0 to find out what is fastest.
		internal static int WideWork
		{
			set => tuner = new Tuner { Fixed = value };
			get => tuner.WideWork;
		}

		static void AddChange(int slot, uint value)
		{
			changes[changeCount * 2] = (uint)slot;
			changes[changeCount * 2 + 1] = value;
			changeCount++;
		}

		static void ApplyInputs(DevPinInstance[] inputPins)
		{
			bool bound = ReferenceEquals(boundInputs, inputPins);
			for (int i = 0; bound && i < inputPins.Length; i++) bound = ReferenceEquals(boundInputsCopy[i], inputPins[i]);

			if (!bound)
			{
				// What the card holds for the inputs is only known after reading it back.
				SynchronizePins();
				boundInputs = inputPins;
				boundInputsCopy = (DevPinInstance[])inputPins.Clone();
				inputSlots = new int[inputPins.Length];
				inputValues = new uint[inputPins.Length];
				HashSet<int> used = new();
				for (int i = 0; i < inputPins.Length; i++)
				{
					inputSlots[i] = -1;
					if (inputPins[i]?.Pin == null) continue;
					foreach (SimPin pin in root.InputPins)
					{
						if (pin.ID != inputPins[i].Pin.Address.PinOwnerID) continue;
						int slot = netlist.RootInputs[pin];
						if (!used.Add(slot)) break;
						inputSlots[i] = slot;
						inputValues[i] = values[slot];
						break;
					}
				}
			}

			for (int i = 0; i < inputPins.Length; i++)
			{
				if (inputPins[i]?.Pin == null) continue;
				uint value = inputPins[i].Pin.PlayerInputState;
				inputPins[i].Pin.State = value;
				if (inputSlots[i] < 0 || inputValues[i] == value) continue;
				inputValues[i] = value;
				AddChange(inputSlots[i], value);
			}
		}

		static void UpdateKeys()
		{
			for (int i = 0; i < sourceValues.Length; i++)
			{
				(SimChip chip, int slot) = netlist.Sources[i];
				if (chip.ChipType == ChipType.Clock) continue; // the graphics card runs the clocks
				bool high = SimKeyboardHelper.KeyIsHeld((char)chip.InternalState[0]);
				uint value = high ? PinState.LogicHigh : PinState.LogicLow;
				if (sourceValues[i] == value) continue;
				sourceValues[i] = value;
				AddChange(slot, value);
			}
		}

		// ROM contents and pulse widths can be edited while the circuit runs.
		static void UploadEditedMemory()
		{
			for (int i = 0; i < pulseWidths.Length; i++)
			{
				uint width = PulseWidth(i);
				if (width == pulseWidths[i]) continue;
				pulseWidths[i] = width;
				session.Write(MemoryBuffer, new[] { width }, netlist.SequentialChips[i].offset, 1);
			}

			for (int i = 0; i < romContents.Length; i++)
			{
				uint[] contents = netlist.Roms[i].chip.InternalState;
				if (contents.AsSpan().SequenceEqual(romContents[i])) continue;
				romContents[i] = (uint[])contents.Clone();
				session.Write(MemoryBuffer, romContents[i], netlist.Roms[i].offset, romContents[i].Length);
				evaluateAll = true;
			}
		}

		// Copies the state on the graphics card to the circuit's pins and displays.
		internal static void SynchronizePins()
		{
			if (session == null || pinsAreCurrent) return;

			session.Read(ValuesBuffer, newValues, newValues.Length);
			netlist.EvaluateInnerNands(newValues);
			int[] pinStart = netlist.PinStart;
			SimPin[] pins = netlist.Pins;
			for (int slot = 0; slot < newValues.Length; slot++)
			{
				uint value = newValues[slot];
				if (value == values[slot]) continue;
				for (int i = pinStart[slot]; i < pinStart[slot + 1]; i++) pins[i].State = value;
			}

			(values, newValues) = (newValues, values);

			// The editor colours a wire by the pin that drives it.
			foreach ((SimPin pin, SimPin[] drivers) in netlist.Joined)
			{
				foreach (SimPin driver in drivers)
				{
					if (PinState.GetTristateFlags(driver.State) != 0) continue;
					pin.latestSourceID = driver.ID;
					pin.latestSourceParentChipID = driver.parentChip.ID;
					break;
				}
			}

			if (netlist.SequentialMemoryLength > 0)
			{
				session.Read(MemoryBuffer, sequentialMemory, netlist.SequentialMemoryLength);
				foreach ((SimChip chip, int offset) in netlist.SequentialChips)
				{
					// A pulse's first word is its width, which belongs to the editor.
					int skip = chip.ChipType == ChipType.Pulse ? 1 : 0;
					Array.Copy(sequentialMemory, offset + skip, chip.InternalState, skip, chip.InternalState.Length - skip);
				}
			}

			pinsAreCurrent = true;
		}

		// Hands the circuit back to DeterministicSimulator.
		internal static void Release()
		{
			if (session != null)
			{
				try
				{
					SynchronizePins();
				}
				catch (Exception)
				{
					// The device is gone: the circuit goes on from the last state that was read.
				}

				session.Dispose();
				DeterministicSimulator.InvalidateTopology();
			}

			session = null;
			sessionDevice = null;
			status = string.Empty;
			netlist = null;
			root = null;
			boundInputs = null;
			LastSettleConverged = true;
		}

		// Called when a circuit is edited or replaced: what failed before may work now.
		internal static void ForgetFailure()
		{
			failedDevice = null;
			failedRoot = null;
		}
	}
}
