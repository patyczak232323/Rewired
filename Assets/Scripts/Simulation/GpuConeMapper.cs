using System;
using System.Collections.Generic;

namespace DLS.Simulation
{
	// For GpuSweepEngine: covers the NANDs inside combinational chips, which need no gate delays
	// (see GpuNetlist.ClusterOf), with cones of a few NANDs each, so that a signal gets through
	// several of them in one sweep. A cone is a NAND with some of the NANDs it depends on. It
	// evaluates all of them one after the other, and only its last one's output is a signal on
	// the graphics card. A NAND can be in several cones; that is more work, but fewer sweeps.
	internal sealed class GpuConeMapper
	{
		public const int BlockNands = 16;
		public const int BlockOutputs = 8;

		// Cones that one invocation evaluates together.
		public sealed class Block
		{
			// Operands: a reference to a slot, or ~k for the block's kth NAND.
			public readonly List<(int a, int b)> Nands = new();
			public readonly List<(int slot, int nand)> Outputs = new();
			internal readonly Dictionary<int, int> IndexOf = new(); // of a NAND's operation
		}

		public readonly List<Block> Blocks = new();
		// The operations (NANDs) that stay as they are.
		public readonly List<int> PlainNands = new();
		// Splits to single bits that only NANDs read.
		public readonly List<int> Copies = new();
		// The other operations that the graphics card needs.
		public readonly List<int> OtherOps = new();
		// The operations that it does not. Evaluate works out what they would give.
		readonly List<int> LeftOut = new();

		readonly GpuNetlist netlist;

		readonly int[] opOfSlot;
		readonly int[] clusterOfOp; // -1 = keeps its delay
		readonly int[] operands; // of the NANDs, two each: references

		int Slot(int op) => netlist.Ops[op * GpuNetlist.OpInts + 1];
		int RawOperand(int op, int which) => netlist.Ops[op * GpuNetlist.OpInts + 2 + which];
		public int Operand(int op, int which) => operands[op * 2 + which];
		bool IsNand(int op) => netlist.Ops[op * GpuNetlist.OpInts] == (int)GpuNetlist.Op.Nand;

		// Splits, merges and buses only pass bits on. Where they need no delay, a NAND in cluster
		// reads what is behind them: the result is a reference to that slot or bit. Reading
		// another cluster's output takes the delay that cluster has.
		int BehindWiring(int slot, int cluster)
		{
			int bit = 0;
			while (Step(ref slot, ref bit, cluster)) { }

			int op = opOfSlot[slot];
			if (op < 0 || IsNand(op) || clusterOfOp[op] < 0) return GpuNetlist.Reference(slot, bit);

			int other = clusterOfOp[op];
			int behind = slot;
			int behindBit = bit;
			while (Step(ref behind, ref behindBit, other)) { }

			op = opOfSlot[behind];
			return op >= 0 && IsNand(op) && clusterOfOp[op] == other ? behind : GpuNetlist.Reference(slot, bit);
		}

		bool IsWiring(int op) => (GpuNetlist.Op)(netlist.Ops[op * GpuNetlist.OpInts] & 255) is
			GpuNetlist.Op.ShiftMask or GpuNetlist.Op.Nibble or GpuNetlist.Op.Merge4To8 or GpuNetlist.Op.MergeBits or GpuNetlist.Op.Copy;

		// References to what an operation reads.
		IEnumerable<int> Reads(int op)
		{
			int a = RawOperand(op, 0);
			int b = RawOperand(op, 1);
			switch ((GpuNetlist.Op)(netlist.Ops[op * GpuNetlist.OpInts] & 255))
			{
				case GpuNetlist.Op.Nand:
					yield return Operand(op, 0);
					yield return Operand(op, 1);
					break;
				case GpuNetlist.Op.TriState:
				case GpuNetlist.Op.Merge4To8:
					yield return a;
					yield return b;
					break;
				case GpuNetlist.Op.MergeBits:
				case GpuNetlist.Op.Join:
					for (int i = 0; i < b; i++) yield return netlist.Operands[a + i];
					break;
				case GpuNetlist.Op.Pixel64:
					yield return netlist.Operands[a];
					yield return netlist.Operands[a + 1];
					break;
				default:
					yield return a;
					break;
			}
		}

		// The slots of the left out operations.
		public IEnumerable<int> LeftOutSlots()
		{
			foreach (int op in LeftOut) yield return Slot(op);
		}

		// Fills in the slots of the operations left out, and whether copies are connected, from
		// the others.
		public void EvaluateLeftOut(uint[] values)
		{
			uint Get(int reference) => values[GpuNetlist.SlotOf(reference)] >> GpuNetlist.BitOf(reference);
			foreach (int op in Copies) values[Slot(op)] = (values[RawOperand(op, 0)] >> (netlist.Ops[op * GpuNetlist.OpInts] >> 8)) & PinState.SingleBitMask;
			foreach (int op in LeftOut)
			{
				int head = netlist.Ops[op * GpuNetlist.OpInts];
				int argument = head >> 8;
				uint value = 0;
				if (IsNand(op)) value = ~(Get(Operand(op, 0)) & Get(Operand(op, 1))) & 1;
				else
				{
					int a = RawOperand(op, 0);
					int b = RawOperand(op, 1);
					switch ((GpuNetlist.Op)(head & 255))
					{
						case GpuNetlist.Op.ShiftMask:
							value = (values[a] >> argument) & PinState.SingleBitMask;
							break;
						case GpuNetlist.Op.Nibble:
							value = (values[a] >> argument) & 0x000F000F;
							break;
						case GpuNetlist.Op.Merge4To8:
							value = (((values[b] & 0xFFFF) | ((values[a] & 0xFFFF) << 4)) & 0xFFFF) | (values[b] & 0x000F0000) | ((values[a] & 0x000F0000) << 4);
							break;
						case GpuNetlist.Op.MergeBits:
							for (int i = 0; i < b; i++) value |= (values[netlist.Operands[a + i]] & PinState.SingleBitMask) << i;
							break;
						case GpuNetlist.Op.Copy:
							value = values[a];
							break;
					}
				}

				values[Slot(op)] = value;
			}
		}

		// Goes through one split, merge or bus of the cluster.
		bool Step(ref int slot, ref int bit, int cluster)
		{
			int op = opOfSlot[slot];
			if (op < 0 || clusterOfOp[op] != cluster) return false;
			int a = RawOperand(op, 0);
			int b = RawOperand(op, 1);
			int head = netlist.Ops[op * GpuNetlist.OpInts];
			int argument = head >> 8;
			switch ((GpuNetlist.Op)(head & 255))
			{
				case GpuNetlist.Op.Copy:
					slot = a;
					return true;
				case GpuNetlist.Op.ShiftMask when bit == 0:
					(slot, bit) = (a, argument);
					return true;
				case GpuNetlist.Op.Nibble when bit < 4:
					(slot, bit) = (a, argument + bit);
					return true;
				case GpuNetlist.Op.Merge4To8 when bit < 8:
					(slot, bit) = bit < 4 ? (b, bit) : (a, bit - 4);
					return true;
				case GpuNetlist.Op.MergeBits when bit < b:
					(slot, bit) = (netlist.Operands[a + bit], 0);
					return true;
				default:
					return false;
			}
		}

		public GpuConeMapper(GpuNetlist netlist, int maxConeNands)
		{
			this.netlist = netlist;
			int count = netlist.OpCount;
			opOfSlot = new int[netlist.SlotCount];
			Array.Fill(opOfSlot, -1);
			clusterOfOp = new int[count];
			int[] cluster = new int[count]; // of the NANDs
			int[] nandOfSlot = new int[netlist.SlotCount]; // in a cluster
			Array.Fill(nandOfSlot, -1);
			for (int i = 0; i < count; i++)
			{
				opOfSlot[Slot(i)] = i;
				clusterOfOp[i] = netlist.ClusterOf.TryGetValue(Slot(i), out int c) ? c : -1;
				cluster[i] = IsNand(i) && maxConeNands > 1 ? clusterOfOp[i] : -1;
				if (cluster[i] >= 0) nandOfSlot[Slot(i)] = i;
			}

			operands = new int[count * 2];
			for (int i = 0; i < count; i++)
			{
				if (!IsNand(i)) continue;
				for (int k = 0; k < 2; k++) operands[i * 2 + k] = cluster[i] >= 0 ? BehindWiring(RawOperand(i, k), cluster[i]) : RawOperand(i, k);
			}

			int NandBehind(int reference) => GpuNetlist.BitOf(reference) == 0 ? nandOfSlot[reference] : -1;

			// The NAND of the same cluster that an operand comes from, or -1.
			int Source(int op, int which)
			{
				int source = NandBehind(Operand(op, which));
				return source >= 0 && cluster[source] == cluster[op] ? source : -1;
			}

			// ---- An order in which every NAND comes after the ones it reads ----
			List<int> order = new();
			int[] position = new int[count];
			byte[] state = new byte[count]; // 1 = being visited, 2 = done
			Stack<int> stack = new();
			for (int i = 0; i < count; i++)
			{
				if (cluster[i] < 0 || state[i] != 0) continue;
				stack.Push(i);
				while (stack.Count > 0)
				{
					int op = stack.Peek();
					if (state[op] == 2)
					{
						stack.Pop();
						continue;
					}

					bool ready = true;
					for (int k = 0; k < 2; k++)
					{
						int source = Source(op, k);
						if (source < 0 || state[source] == 2) continue;
						if (state[op] == 1) throw new InvalidOperationException("feedback inside a combinational chip");
						stack.Push(source);
						ready = false;
					}

					state[op] = 1;
					if (!ready) continue;
					state[op] = 2;
					position[op] = order.Count;
					order.Add(op);
					stack.Pop();
				}
			}

			// ---- The cone of each: the one through which signals get in the fewest sweeps ----
			int[] depth = new int[count];
			List<int>[] cones = new List<int>[count];
			foreach (int root in order)
			{
				List<int> cone = new() { root };
				List<int> best = null;
				while (true)
				{
					// The deepest of the cluster's NANDs that the cone reads.
					int deepest = -1;
					foreach (int member in cone)
					{
						for (int k = 0; k < 2; k++)
						{
							int source = Source(member, k);
							if (source < 0 || cone.Contains(source)) continue;
							if (deepest < 0 || depth[source] > depth[deepest]) deepest = source;
						}
					}

					int reached = deepest < 0 ? 1 : depth[deepest] + 1;
					if (best == null || reached < depth[root])
					{
						depth[root] = reached;
						best = new List<int>(cone);
					}

					if (deepest < 0 || cone.Count == maxConeNands) break;
					cone.Add(deepest);
				}

				best.Sort((x, y) => position[x].CompareTo(position[y]));
				cones[root] = best;
			}

			// ---- What the graphics card has to know ----
			// Wiring and NANDs inside cones that nothing on the card reads are left out.
			bool[] needed = new bool[count];
			Stack<int> todo = new();
			void Need(int reference)
			{
				int op = opOfSlot[GpuNetlist.SlotOf(reference)];
				if (op < 0 || needed[op]) return;
				needed[op] = true;
				todo.Push(op);
			}

			for (int i = 0; i < count; i++)
			{
				if (cluster[i] < 0 && !IsWiring(i)) Need(Slot(i));
			}

			for (int i = 0; i < netlist.SequentialChips.Count; i++)
			{
				int pins = netlist.Sequential[i * GpuNetlist.SequentialInts + 2];
				for (int k = 0; k < netlist.SequentialChips[i].chip.InputPins.Length; k++) Need(netlist.Operands[pins + k]);
			}

			foreach ((SimChip _, int frequency, int volume) in netlist.Buzzers)
			{
				Need(frequency);
				Need(volume);
			}

			while (todo.Count > 0)
			{
				int op = todo.Pop();
				if (cluster[op] < 0)
				{
					foreach (int reference in Reads(op)) Need(reference);
					continue;
				}

				foreach (int member in cones[op])
				{
					for (int k = 0; k < 2; k++)
					{
						int source = Source(member, k);
						if (source < 0 || !cones[op].Contains(source)) Need(Operand(member, k));
					}
				}
			}

			// ---- The rest, in an order in which each only reads what is known by then ----
			// A split may be reduced to its bit, unless something reads whether it is connected.
			bool[] readWhole = new bool[count];
			void ReadWhole(int slot)
			{
				if (opOfSlot[slot] >= 0) readWhole[opOfSlot[slot]] = true;
			}

			foreach (int slot in netlist.Operands) ReadWhole(slot);
			for (int i = 0; i < count; i++)
			{
				if (IsNand(i)) continue;
				foreach (int slot in Reads(i)) ReadWhole(slot); // never bits: those are only for NANDs
			}

			Array.Clear(state, 0, count);
			for (int i = 0; i < count; i++)
			{
				if (needed[i])
				{
					if (IsNand(i)) continue;
					bool split = netlist.Ops[i * GpuNetlist.OpInts] % 256 == (int)GpuNetlist.Op.ShiftMask;
					int source = split ? opOfSlot[RawOperand(i, 0)] : -1;
					bool sourceIsBit = source >= 0 && (IsNand(source) || netlist.Ops[source * GpuNetlist.OpInts] % 256 == (int)GpuNetlist.Op.ShiftMask);
					if (split && !readWhole[i] && !sourceIsBit) Copies.Add(i);
					else OtherOps.Add(i);
					continue;
				}

				stack.Push(i);
				while (stack.Count > 0)
				{
					int op = stack.Peek();
					if (state[op] == 2)
					{
						stack.Pop();
						continue;
					}

					bool ready = true;
					foreach (int reference in Reads(op))
					{
						int source = opOfSlot[GpuNetlist.SlotOf(reference)];
						if (source < 0 || needed[source] || state[source] == 2) continue;
						if (state[op] == 1) throw new NotSupportedException("a loop of wires with no gate in it");
						stack.Push(source);
						ready = false;
					}

					state[op] = 1;
					if (!ready) continue;
					state[op] = 2;
					LeftOut.Add(op);
					stack.Pop();
				}
			}

			// ---- Put the cones into blocks ----
			for (int i = 0; i < count; i++)
			{
				if (IsNand(i) && needed[i] && (cluster[i] < 0 || cones[i].Count == 1)) PlainNands.Add(i);
			}

			Block block = null;
			foreach (int root in order)
			{
				List<int> cone = cones[root];
				if (!needed[root] || cone.Count == 1) continue;

				bool Fits()
				{
					if (block == null || block.Outputs.Count == BlockOutputs) return false;
					int added = 0;
					foreach (int member in cone)
					{
						if (!block.IndexOf.ContainsKey(member)) added++;
					}

					return block.Nands.Count + added <= BlockNands;
				}

				if (!Fits()) Blocks.Add(block = new Block());
				foreach (int member in cone)
				{
					if (block.IndexOf.ContainsKey(member)) continue;

					// A NAND of the cluster that is already in the block is known, too.
					int Reference(int which)
					{
						int source = Source(member, which);
						return source >= 0 && block.IndexOf.TryGetValue(source, out int k) ? ~k : Operand(member, which);
					}

					(int, int) nand = (Reference(0), Reference(1));
					block.IndexOf.Add(member, block.Nands.Count);
					block.Nands.Add(nand);
				}

				block.Outputs.Add((Slot(root), block.IndexOf[root]));
			}
		}
	}
}
