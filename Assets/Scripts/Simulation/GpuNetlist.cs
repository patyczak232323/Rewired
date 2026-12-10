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
		// Numbers shared with the programs for the card (simulate_step.comp, sweep.comp).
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
			Pixel64 = 9, // memory at B, x and y from list A, shifted by Arg
			// B NANDs (at most MaxConeNands), two operands each from A in the operations' array,
			// after the last operation: slots, or ~k for the kth NAND.
			Cone = 10
		}

		public const int OpInts = 4; // op | arg << 8, destination, a, b
		// The cones' NANDs (see Op.Cone), behind Ops in the same array for the graphics card.
		public readonly List<int> ConeOperands = new();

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
		readonly List<(SimPin output, int cluster)> withoutDelay = new();
		int clusters;

		// The slots driven by gates inside the chips that DeterministicSimulator evaluates as one,
		// without delays, and for each the number of that chip.
		public readonly Dictionary<int, int> ClusterOf = new();
		readonly Dictionary<SimPin, List<SimPin>> drivers = new();
		readonly Dictionary<SimPin, int> slots = new();
		readonly Dictionary<uint, int> constants = new();
		readonly HashSet<SimPin> resolving = new();

		// mergeNands: join chains of NANDs into cones (see MergeNands).
		public GpuNetlist(SimChip root, bool mergeNands)
		{
			Collect(root, -1);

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

			foreach ((SimPin pin, int cluster) in withoutDelay) ClusterOf.Add(slots[pin], cluster);
			if (mergeNands) MergeNands();
			BuildFanout();
			BuildPinIndex();
			drivers.Clear();
			constants.Clear();
		}

		static bool IsSequential(ChipType type) =>
			type is ChipType.Pulse or ChipType.DisplayRGB or ChipType.DisplayDot or ChipType.DisplayRGB64;

		// cluster: the number of the chip it is inside that DeterministicSimulator evaluates as
		// one, or -1.
		void Collect(SimChip chip, int cluster)
		{
			allPins.AddRange(chip.InputPins);
			allPins.AddRange(chip.OutputPins);
			if (chip.ChipType != ChipType.Custom)
			{
				primitives.Add(chip);
				if (cluster >= 0)
				{
					foreach (SimPin output in chip.OutputPins) withoutDelay.Add((output, cluster));
				}

				return;
			}

			foreach (SimChip child in chip.SubChips) Collect(child, cluster >= 0 || child.CompiledExecutor == null ? cluster : clusters++);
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

		// The NANDs inside cones, in an order in which each only reads what is known by then:
		// slot, operand, operand. The graphics card never writes these slots.
		public readonly List<int> InnerNands = new();

		const int MaxConeNands = 4; // as many as the kernel reads

		// A NAND whose output only goes to NANDs that end in one other NAND does not need a delta
		// cycle of its own: all of them become one operation (a cone), in which one thread
		// evaluates them one after the other. Feedback never ends up inside a cone.
		//
		// That takes away the NANDs' delay, which a circuit can depend on (a pulse from a signal
		// racing its own inverse). So only NANDs inside combinational chips go into cones:
		// DeterministicSimulator evaluates those without delays too.
		void MergeNands()
		{
			int count = OpCount;
			int[] opOfSlot = new int[SlotCount];
			Array.Fill(opOfSlot, -1);
			List<int>[] readersOf = new List<int>[count];
			bool[] fixedOutput = new bool[count]; // read by something other than a NAND

			bool IsNand(int op) => Ops[op * OpInts] == (int)Op.Nand;
			for (int i = 0; i < count; i++)
			{
				if (!IsNand(i)) continue;
				opOfSlot[Ops[i * OpInts + 1]] = i;
				readersOf[i] = new List<int>();
			}

			void ReadByOther(int slot)
			{
				if (opOfSlot[slot] >= 0) fixedOutput[opOfSlot[slot]] = true;
			}

			for (int i = 0; i < count; i++)
			{
				int a = Ops[i * OpInts + 2];
				int b = Ops[i * OpInts + 3];
				if (IsNand(i))
				{
					if (opOfSlot[a] >= 0) readersOf[opOfSlot[a]].Add(i);
					if (b != a && opOfSlot[b] >= 0) readersOf[opOfSlot[b]].Add(i);
					continue;
				}

				switch ((Op)(Ops[i * OpInts] & 255))
				{
					case Op.TriState:
					case Op.Merge4To8:
						ReadByOther(a);
						ReadByOther(b);
						break;
					case Op.MergeBits:
					case Op.Join:
						break; // all operands are handled below
					case Op.Pixel64:
						break;
					default:
						ReadByOther(a);
						break;
				}
			}

			for (int i = 0; i < count; i++)
			{
				if (IsNand(i) && !ClusterOf.ContainsKey(Ops[i * OpInts + 1])) fixedOutput[i] = true;
			}

			foreach (int slot in Operands) ReadByOther(slot);
			foreach ((SimChip _, int frequency, int volume) in Buzzers)
			{
				ReadByOther(frequency);
				ReadByOther(volume);
			}

			// Readers before what they read, as far as feedback allows.
			List<int> order = new(count);
			byte[] visited = new byte[count];
			Stack<(int op, int next)> stack = new();
			for (int i = 0; i < count; i++)
			{
				if (!IsNand(i) || visited[i] != 0) continue;
				visited[i] = 1;
				stack.Push((i, 0));
				while (stack.Count > 0)
				{
					(int op, int next) = stack.Pop();
					if (next == readersOf[op].Count)
					{
						order.Add(op);
						continue;
					}

					stack.Push((op, next + 1));
					int reader = readersOf[op][next];
					if (visited[reader] != 0) continue;
					visited[reader] = 1;
					stack.Push((reader, 0));
				}
			}

			bool[] inner = new bool[count];
			List<int>[] cones = new List<int>[count]; // of a cone's last NAND: the others, last first
			bool[] done = new bool[count];
			int[] coneOf = new int[count];
			Array.Fill(coneOf, -1);
			foreach (int root in order)
			{
				done[root] = true;
				if (inner[root]) continue;
				coneOf[root] = root;
				List<int> cone = new() { root };
				for (int k = 0; k < cone.Count; k++)
				{
					for (int operand = 2; operand < 4; operand++)
					{
						int candidate = opOfSlot[Ops[cone[k] * OpInts + operand]];
						if (candidate < 0 || done[candidate] || inner[candidate] || fixedOutput[candidate] || cone.Count == MaxConeNands) continue;
						bool fits = true;
						foreach (int reader in readersOf[candidate]) fits &= coneOf[reader] == root;
						for (int input = 2; input < 4 && fits; input++)
						{
							int source = opOfSlot[Ops[candidate * OpInts + input]];
							fits = source < 0 || coneOf[source] != root;
						}

						if (!fits) continue;
						inner[candidate] = true;
						coneOf[candidate] = root;
						cone.Add(candidate);

						// Earlier members may have been waiting for this reader.
						k = -1;
						break;
					}
				}

				if (cone.Count > 1) cones[root] = cone;
			}

			// ---- Rewrite the operations ----
			List<int> merged = new(Ops.Count);
			int[] newIndex = new int[count];
			for (int i = 0; i < count; i++)
			{
				newIndex[i] = merged.Count / OpInts;
				if (inner[i]) continue;
				if (cones[i] == null)
				{
					for (int k = 0; k < OpInts; k++) merged.Add(Ops[i * OpInts + k]);
					continue;
				}

				// A member was added after all its readers, so backwards is an order to evaluate in.
				List<int> cone = cones[i];
				cone.Reverse();
				Dictionary<int, int> position = new();
				merged.Add((int)Op.Cone);
				merged.Add(Ops[i * OpInts + 1]);
				merged.Add(ConeOperands.Count / OpInts);
				merged.Add(cone.Count);
				foreach (int member in cone)
				{
					if (member != i) InnerNands.Add(Ops[member * OpInts + 1]);
					for (int operand = 2; operand < 4; operand++)
					{
						int slot = Ops[member * OpInts + operand];
						ConeOperands.Add(position.TryGetValue(slot, out int k) ? ~k : slot);
						if (member != i) InnerNands.Add(slot);
					}

					position[Ops[member * OpInts + 1]] = position.Count;
				}

				// The kernel always reads MaxConeNands; the rest do nothing.
				while (ConeOperands.Count % (MaxConeNands * 2) != 0) ConeOperands.Add(0);
			}

			Ops.Clear();
			Ops.AddRange(merged);
			for (int i = 0; i < Ops.Count; i += OpInts)
			{
				if (Ops[i] == (int)Op.Cone) Ops[i + 2] += OpCount;
			}

			for (int i = 4; i < Sequential.Count; i += SequentialInts)
			{
				if (Sequential[i] >= 0) Sequential[i] = newIndex[Sequential[i]];
			}
		}

		// Works out the outputs of the NANDs inside cones from the other signals.
		// One bit of a slot, as one number; bit 0 is the slot itself.
		public static int Reference(int slot, int bit) => slot | (bit << 27);
		public static int SlotOf(int reference) => reference & ((1 << 27) - 1);
		public static int BitOf(int reference) => reference >> 27;

		public static void EvaluateInnerNands(IReadOnlyList<int> nands, uint[] values)
		{
			uint Get(int reference) => values[SlotOf(reference)] >> BitOf(reference);
			for (int i = 0; i < nands.Count; i += 3) values[nands[i]] = ~(Get(nands[i + 1]) & Get(nands[i + 2])) & 1;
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
					case Op.Cone:
						HashSet<int> read = new();
						for (int k = 0; k < b * 2; k++)
						{
							int slot = ConeOperands[(a - OpCount) * OpInts + k];
							if (slot >= 0 && read.Add(slot)) reads.Add((slot, i));
						}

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
