using System;
using System.Collections.Generic;
using DLS.Description;
using DLS.Game;

namespace DLS.Simulation
{
	// Experimental: runs the simulation on a graphics card (Settings > Simulation), through
	// OpenCL so that NVIDIA, AMD and Intel cards all work.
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
		const int PreferredWorkGroupSize = 256;

		static volatile string selectedDevice = string.Empty;
		static volatile string status = string.Empty;

		static SimChip root;
		static GpuNetlist netlist;
		static OpenCl.Session session;
		static string sessionDevice;
		// Stays set until the selection or the circuit changes, so a failure is not retried on every step.
		static string failedDevice;
		static SimChip failedRoot;

		static IntPtr valuesBuffer;
		static IntPtr memoryBuffer;
		static IntPtr changesBuffer;
		static IntPtr resultBuffer;
		static int workGroupSize;
		static int firstStepArgument; // the kernel arguments that change on every step start here
		static bool evaluateAll;
		static bool pinsAreCurrent;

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

		// The GPUs that can simulate, fastest first. The first call loads the graphics drivers'
		// OpenCL and can take a moment.
		public static string[] Devices
		{
			get
			{
				OpenCl.Device[] devices = OpenCl.Devices;
				string[] names = new string[devices.Length];
				for (int i = 0; i < names.Length; i++) names[i] = devices[i].Name;
				return names;
			}
		}

		// The name of the device to simulate on; empty for the processor.
		public static string SelectedDevice
		{
			get => selectedDevice;
			set => selectedDevice = value ?? string.Empty;
		}

		// For people: what is simulating now, or why the chosen device is not.
		public static string Status => status.Length > 0 ? status : "CPU";

		public static int GateCount => netlist?.OpCount ?? 0;

		internal static bool IsRunning(SimChip chip) => session != null && chip != null && ReferenceEquals(chip, root);

		internal static int LastDeltaCycles { get; private set; }
		internal static int LastGateEvaluations { get; private set; }
		internal static bool LastSettleConverged { get; private set; } = true;

		// Runs one step if the graphics card is chosen and can simulate this circuit.
		internal static bool TryRunStep(SimChip chip, DevPinInstance[] inputPins, SimAudio audio)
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
				RunStep(inputPins ?? Array.Empty<DevPinInstance>(), audio);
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

			OpenCl.Device found = Array.Find(OpenCl.Devices, d => d.Name == device);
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

		static void Start(SimChip chip, OpenCl.Device device)
		{
			netlist = new GpuNetlist(chip);
			if (netlist.OpCount == 0) throw new NotSupportedException("the circuit has no gates");

			session = new OpenCl.Session(device, GpuKernel.Source, GpuKernel.Name);
			sessionDevice = device.Name;
			root = chip;
			workGroupSize = Math.Min(PreferredWorkGroupSize, Math.Min(device.MaxWorkGroupSize, session.KernelMaxWorkGroupSize));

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

			int[] buzzers = new int[Math.Max(1, netlist.Buzzers.Count * 2)];
			for (int i = 0; i < netlist.Buzzers.Count; i++)
			{
				buzzers[i * 2] = netlist.Buzzers[i].frequencySlot;
				buzzers[i * 2 + 1] = netlist.Buzzers[i].volumeSlot;
			}

			valuesBuffer = session.CreateBuffer(values, false);
			memoryBuffer = session.CreateBuffer(NotEmpty(netlist.Memory.ToArray()), false);
			changesBuffer = session.CreateBuffer(changes, true);
			resultBuffer = session.CreateBuffer(result, false);

			int argument = 0;
			session.SetBuffer(argument++, session.CreateBuffer(netlist.Ops.ToArray(), true));
			session.SetBuffer(argument++, session.CreateBuffer(NotEmpty(netlist.Operands.ToArray()), true));
			session.SetBuffer(argument++, session.CreateBuffer(netlist.FanoutStart, true));
			session.SetBuffer(argument++, session.CreateBuffer(netlist.Fanout, true));
			session.SetBuffer(argument++, valuesBuffer);
			session.SetBuffer(argument++, session.CreateBuffer(new uint[netlist.OpCount], false));
			session.SetBuffer(argument++, session.CreateBuffer(new int[netlist.OpCount * 2], false));
			session.SetBuffer(argument++, session.CreateBuffer(new uint[Math.Max(netlist.OpCount, netlist.SequentialChips.Count)], false));
			session.SetBuffer(argument++, memoryBuffer);
			session.SetBuffer(argument++, session.CreateBuffer(NotEmpty(netlist.Sequential.ToArray()), true));
			session.SetBuffer(argument++, changesBuffer);
			session.SetBuffer(argument++, session.CreateBuffer(buzzers, true));
			session.SetBuffer(argument++, resultBuffer);
			session.SetInt(argument++, netlist.OpCount);
			session.SetInt(argument++, netlist.SequentialChips.Count);
			session.SetInt(argument++, netlist.Buzzers.Count);
			// The limits of DeterministicSimulator, whose circuits have at least these gates.
			session.SetInt(argument++, Math.Max(256, netlist.OpCount + 64));
			firstStepArgument = argument;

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

		static void RunStep(DevPinInstance[] inputPins, SimAudio audio)
		{
			DeterministicSimulator.BeginExternalStep(audio);
			Simulator.simulationFrame++;

			changeCount = 0;
			ApplyInputs(inputPins);
			UpdateSources();
			UploadEditedMemory();
			if (changeCount > 0) session.Write(changesBuffer, changes, 0, changeCount * 2);

			session.SetInt(firstStepArgument, changeCount);
			session.SetInt(firstStepArgument + 1, evaluateAll ? 1 : 0);
			session.SetInt(firstStepArgument + 2, Simulator.simulationFrame);
			session.Run(workGroupSize, workGroupSize);
			session.Read(resultBuffer, result, result.Length);

			evaluateAll = false;
			pinsAreCurrent = false;
			LastSettleConverged = result[0] != 0;
			LastDeltaCycles = (int)result[1];
			LastGateEvaluations = (int)result[2];

			if (audio != null)
			{
				for (int i = 0; i < netlist.Buzzers.Count; i++)
				{
					int at = GpuKernel.ResultWords + i * 2;
					audio.RegisterNote((int)(result[at] & 0xFF), PinState.GetBitStates(result[at + 1]));
				}
			}

			if (SimulationWaveformRecorder.HasProbes || SimulationBreakpoints.Count > 0) SynchronizePins();
			DeterministicSimulator.EndExternalStep(LastDeltaCycles, LastGateEvaluations, LastSettleConverged);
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

		static void UpdateSources()
		{
			int clockSteps = Simulator.stepsPerClockTransition;
			bool clockHigh = clockSteps != 0 && ((Simulator.simulationFrame / clockSteps) & 1) == 0;

			for (int i = 0; i < sourceValues.Length; i++)
			{
				(SimChip chip, int slot) = netlist.Sources[i];
				bool high = chip.ChipType == ChipType.Clock ? clockHigh : SimKeyboardHelper.KeyIsHeld((char)chip.InternalState[0]);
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
				session.Write(memoryBuffer, new[] { width }, netlist.SequentialChips[i].offset * 4, 1);
			}

			for (int i = 0; i < romContents.Length; i++)
			{
				uint[] contents = netlist.Roms[i].chip.InternalState;
				if (contents.AsSpan().SequenceEqual(romContents[i])) continue;
				romContents[i] = (uint[])contents.Clone();
				session.Write(memoryBuffer, romContents[i], netlist.Roms[i].offset * 4, romContents[i].Length);
				evaluateAll = true;
			}
		}

		// Copies the state on the graphics card to the circuit's pins and displays.
		internal static void SynchronizePins()
		{
			if (session == null || pinsAreCurrent) return;

			session.Read(valuesBuffer, newValues, newValues.Length);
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
				session.Read(memoryBuffer, sequentialMemory, netlist.SequentialMemoryLength);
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
