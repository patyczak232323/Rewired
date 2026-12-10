using System;
using System.Collections.Generic;
using DLS.Description;

namespace DLS.Simulation
{
	// A whole circuit flattened to single gates for GpuSimulator. Custom chips are only a way
	// of drawing: what is left is every primitive (NAND, tri-state buffer, split, merge, bus,
	// ROM, display) as one operation per output, and the wires between them.
	//
	// Every distinct signal has a slot in one uint array, in the PinState format.
	internal sealed class GpuNetlist
	{
		// Numbers shared with the kernel (simulate_step.comp).
		public enum Op
		{
			Nand = 0, // A & B
			TriState = 1, // A if B
			ShiftMask = 2, // one bit of A, at Arg
			Nibble = 3, // four bits of A, from Arg
			Merge4To8 = 4, // A = high, B = low
			MergeBits = 5, // B operands from list A, one per bit
			Copy = 6,
			Join = 7, // several drivers on one wire: B operands from list A
			Memory = 8, // memory at B, 8-bit address A, shifted by Arg & 31, masked with Arg >> 5
			Pixel64 = 9 // memory at B, x and y from list A, shifted by Arg
		}

		public const int OpInts = 4; // op | arg << 8, destination, a, b
		public const int SequentialInts = 6; // kind, memory, pin list, output slot, display ops start, count

		public readonly List<int> Ops = new();
		public readonly List<int> Operands = new();
		public readonly List<int> Sequential = new();
		public readonly List<uint> InitialValues = new();
		public readonly List<uint> Memory = new();
		// The first words of Memory belong to these chips (displays, pulses) and change while
		// running; the rest is the contents of the ROMs.
		public readonly List<(SimChip chip, int offset)> SequentialChips = new();
		public readonly List<(SimChip chip, int offset)> Roms = new();
		public int SequentialMemoryLength;

		public readonly List<(SimChip chip, int slot)> Sources = new(); // clocks and keys
		public readonly List<(SimChip chip, int frequencySlot, int volumeSlot)> Buzzers = new();
		public readonly Dictionary<SimPin, int> RootInputs = new();

		// The pins of each slot: Pins[PinStart[s]..PinStart[s + 1]).
		public int[] PinStart;
		public SimPin[] Pins;
		public readonly List<(SimPin pin, SimPin[] drivers)> Joined = new();
		public int[] FanoutStart;
		public int[] Fanout;

		public int OpCount => Ops.Count / OpInts;
		public int SlotCount => InitialValues.Count;

		readonly List<SimChip> primitives = new();
		readonly List<SimPin> allPins = new();
		readonly Dictionary<SimPin, List<SimPin>> drivers = new();
		readonly Dictionary<SimPin, int> slots = new();
		readonly Dictionary<uint, int> constants = new();
		readonly HashSet<SimPin> resolving = new();

		public GpuNetlist(SimChip root)
		{
			Collect(root);

			HashSet<SimPin> known = new(allPins);
			foreach (SimPin source in allPins)
			{
				foreach (SimPin target in source.ConnectedTargetPins)
				{
					if (!known.Contains(target)) continue;
					if (!drivers.TryGetValue(target, out List<SimPin> list)) drivers.Add(target, list = new List<SimPin>());
					list.Add(source);
				}
			}

			foreach (SimPin pin in root.InputPins)
			{
				int slot = NewSlot(pin.State);
				slots[pin] = slot;
				RootInputs[pin] = slot;
			}

			foreach (SimChip chip in primitives)
			{
				foreach (SimPin pin in chip.OutputPins) slots[pin] = NewSlot(pin.State);
			}

			// Memory that changes comes first, so it can be read back in one piece.
			foreach (SimChip chip in primitives)
			{
				if (IsSequential(chip.ChipType)) SequentialChips.Add((chip, AddMemory(chip)));
			}

			SequentialMemoryLength = Memory.Count;
			foreach (SimChip chip in primitives)
			{
				if (chip.ChipType == ChipType.Rom_256x16) Roms.Add((chip, AddMemory(chip)));
			}

			Dictionary<SimChip, int> memoryOf = new();
			foreach ((SimChip chip, int offset) in SequentialChips) memoryOf[chip] = offset;
			foreach ((SimChip chip, int offset) in Roms) memoryOf[chip] = offset;

			foreach (SimChip chip in primitives) AddPrimitive(chip, memoryOf);

			// Pins nothing above asked for (e.g. an unused chip's inputs, root outputs).
			foreach (SimPin pin in allPins) Resolve(pin);

			BuildFanout();
			BuildPinIndex();
			drivers.Clear();
			constants.Clear();
		}

		static bool IsSequential(ChipType type) =>
			type is ChipType.Pulse or ChipType.DisplayRGB or ChipType.DisplayDot or ChipType.DisplayRGB64;

		void Collect(SimChip chip)
		{
			allPins.AddRange(chip.InputPins);
			allPins.AddRange(chip.OutputPins);
			if (chip.ChipType != ChipType.Custom)
			{
				primitives.Add(chip);
				return;
			}

			foreach (SimChip child in chip.SubChips) Collect(child);
		}

		int NewSlot(uint value)
		{
			InitialValues.Add(value);
			return InitialValues.Count - 1;
		}

		int AddMemory(SimChip chip)
		{
			int offset = Memory.Count;
			Memory.AddRange(chip.InternalState);
			return offset;
		}

		// The slot a pin takes its state from: follows wires through custom chip boundaries.
		int Resolve(SimPin pin)
		{
			if (slots.TryGetValue(pin, out int slot)) return slot;
			if (!resolving.Add(pin)) throw new NotSupportedException("a loop of wires with no gate in it");

			if (!drivers.TryGetValue(pin, out List<SimPin> sources))
			{
				if (!constants.TryGetValue(pin.State, out slot)) constants.Add(pin.State, slot = NewSlot(pin.State));
			}
			else if (sources.Count == 1)
			{
				slot = Resolve(sources[0]);
			}
			else
			{
				int[] operands = new int[sources.Count];
				for (int i = 0; i < operands.Length; i++) operands[i] = Resolve(sources[i]);
				slot = NewSlot(pin.State);
				AddOp(Op.Join, 0, slot, AddOperands(operands), operands.Length);
				Joined.Add((pin, sources.ToArray()));
			}

			resolving.Remove(pin);
			slots[pin] = slot;
			return slot;
		}

		int AddOperands(params int[] operands)
		{
			int start = Operands.Count;
			Operands.AddRange(operands);
			return start;
		}

		void AddOp(Op op, int argument, int destination, int a, int b)
		{
			Ops.Add((int)op | (argument << 8));
			Ops.Add(destination);
			Ops.Add(a);
			Ops.Add(b);
		}

		void AddPrimitive(SimChip chip, Dictionary<SimChip, int> memoryOf)
		{
			int In(int i) => Resolve(chip.InputPins[i]);
			int Out(int i) => slots[chip.OutputPins[i]];

			switch (chip.ChipType)
			{
				case ChipType.Nand:
					AddOp(Op.Nand, 0, Out(0), In(0), In(1));
					break;

				case ChipType.TriStateBuffer:
					AddOp(Op.TriState, 0, Out(0), In(0), In(1));
					break;

				case ChipType.Split_4To1Bit:
				case ChipType.Split_8To1Bit:
					for (int i = 0; i < chip.OutputPins.Length; i++) AddOp(Op.ShiftMask, chip.OutputPins.Length - 1 - i, Out(i), In(0), 0);
					break;

				case ChipType.Split_8To4Bit:
					AddOp(Op.Nibble, 4, Out(0), In(0), 0);
					AddOp(Op.Nibble, 0, Out(1), In(0), 0);
					break;

				case ChipType.Merge_1To4Bit:
				case ChipType.Merge_1To8Bit:
				{
					int[] inputs = new int[chip.InputPins.Length];
					for (int i = 0; i < inputs.Length; i++) inputs[inputs.Length - 1 - i] = In(i);
					AddOp(Op.MergeBits, 0, Out(0), AddOperands(inputs), inputs.Length);
					break;
				}

				case ChipType.Merge_4To8Bit:
					AddOp(Op.Merge4To8, 0, Out(0), In(0), In(1));
					break;

				case ChipType.Bus_1Bit:
				case ChipType.Bus_4Bit:
				case ChipType.Bus_8Bit:
					AddOp(Op.Copy, 0, Out(0), In(0), 0);
					break;

				case ChipType.Rom_256x16:
					AddOp(Op.Memory, 8 | (0xFF << 5), Out(0), In(0), memoryOf[chip]);
					AddOp(Op.Memory, 0 | (0xFF << 5), Out(1), In(0), memoryOf[chip]);
					break;

				case ChipType.Clock:
				case ChipType.Key:
					Sources.Add((chip, Out(0)));
					break;

				case ChipType.Buzzer:
					Buzzers.Add((chip, In(0), In(1)));
					break;

				case ChipType.Pulse:
					AddSequential(chip, memoryOf[chip], Out(0), 0);
					break;

				case ChipType.DisplayRGB:
				{
					int address = In(0);
					for (int i = 0; i < 3; i++) AddOp(Op.Memory, (i * 4) | (0xF << 5), Out(i), address, memoryOf[chip]);
					AddSequential(chip, memoryOf[chip], -1, 3);
					break;
				}

				case ChipType.DisplayDot:
					AddOp(Op.Memory, 0xFFFF << 5, Out(0), In(0), memoryOf[chip]);
					AddSequential(chip, memoryOf[chip], -1, 1);
					break;

				case ChipType.DisplayRGB64:
				{
					int xy = AddOperands(In(0), In(1));
					for (int i = 0; i < 3; i++) AddOp(Op.Pixel64, i * 4, Out(i), xy, memoryOf[chip]);
					AddSequential(chip, memoryOf[chip], -1, 3);
					break;
				}

				// Nothing to compute: they only show or end a wire.
				case ChipType.BusTerminus_1Bit:
				case ChipType.BusTerminus_4Bit:
				case ChipType.BusTerminus_8Bit:
				case ChipType.SevenSegmentDisplay:
				case ChipType.DisplayLED:
					break;

				default:
					throw new NotSupportedException($"chips of type {chip.ChipType}");
			}
		}

		// displayOps: how many of the operations added last show what is in the chip's memory.
		void AddSequential(SimChip chip, int memory, int output, int displayOps)
		{
			int[] inputs = new int[chip.InputPins.Length];
			for (int i = 0; i < inputs.Length; i++) inputs[i] = Resolve(chip.InputPins[i]);

			// Resolving an input may have added a Join, so look the operations up.
			int firstOp = -1;
			for (int i = 0; i < OpCount && displayOps > 0; i++)
			{
				if (Ops[i * OpInts + 1] == slots[chip.OutputPins[0]]) firstOp = i;
			}

			Sequential.Add(chip.ChipType switch
			{
				ChipType.Pulse => 0,
				ChipType.DisplayRGB => 1,
				ChipType.DisplayDot => 2,
				_ => 3
			});
			Sequential.Add(memory);
			Sequential.Add(AddOperands(inputs));
			Sequential.Add(output);
			Sequential.Add(firstOp);
			Sequential.Add(displayOps);
		}

		void BuildFanout()
		{
			List<(int slot, int op)> reads = new();
			for (int i = 0; i < OpCount; i++)
			{
				int op = Ops[i * OpInts] & 255;
				int a = Ops[i * OpInts + 2];
				int b = Ops[i * OpInts + 3];
				switch ((Op)op)
				{
					case Op.Nand:
					case Op.TriState:
					case Op.Merge4To8:
						reads.Add((a, i));
						if (b != a) reads.Add((b, i));
						break;
					case Op.MergeBits:
					case Op.Join:
						for (int k = 0; k < b; k++) reads.Add((Operands[a + k], i));
						break;
					case Op.Pixel64:
						reads.Add((Operands[a], i));
						reads.Add((Operands[a + 1], i));
						break;
					default:
						reads.Add((a, i));
						break;
				}
			}

			FanoutStart = new int[SlotCount + 1];
			foreach ((int slot, _) in reads) FanoutStart[slot + 1]++;
			for (int i = 0; i < SlotCount; i++) FanoutStart[i + 1] += FanoutStart[i];
			Fanout = new int[Math.Max(OpInts, reads.Count * OpInts)]; // a copy of each reading operation
			int[] fill = (int[])FanoutStart.Clone();
			foreach ((int slot, int op) in reads)
			{
				int at = fill[slot]++;
				for (int k = 0; k < OpInts; k++) Fanout[at * OpInts + k] = Ops[op * OpInts + k];
			}
		}

		void BuildPinIndex()
		{
			PinStart = new int[SlotCount + 1];
			foreach (int slot in slots.Values) PinStart[slot + 1]++;
			for (int i = 0; i < SlotCount; i++) PinStart[i + 1] += PinStart[i];
			Pins = new SimPin[slots.Count];
			int[] fill = (int[])PinStart.Clone();
			foreach ((SimPin pin, int slot) in slots) Pins[fill[slot]++] = pin;
		}
	}
}
