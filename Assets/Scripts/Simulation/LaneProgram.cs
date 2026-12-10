using System;
using System.Collections.Generic;
using Unity.IL2CPP.CompilerServices;

namespace DLS.Simulation
{
	// Settles a feedback GateProgram with similar NAND gates side by side in one word.
	//
	// A register is the same few gates repeated for every bit, and a clock edge changes all of
	// the bits' copies of a gate in the same sweep. Here such gates are the lanes (bits) of one
	// uint: one AND-NOT evaluates them all. Every gate is still simulated, in the same sweep
	// and with the same result as in GateProgram.Settle, only up to 32 at a time.
	//
	// Nothing here knows about registers. Any NANDs may share a word: a word's two operands are
	// words that hold, lane by lane, what its gates read. An operand is another gate word where
	// the lanes line up, else a wiring word that is kept equal to the slots it stands for
	// whenever one of them changes. Wiring takes no sweep, as in the circuit. So the grouping
	// decides only how fast this is, never what it computes.
	//
	// Memory cells split their data input into bits first. Where only words read those bits,
	// the split is one word too (a split word): the bus already holds its bits side by side.
	//
	// Gate words are only kept for gates whose outputs are plain 0 or 1, which every NAND is
	// once the program has settled: the executor's first Settle runs in GateProgram, then Pack
	// takes over from its state.
	[Il2CppSetOption(Option.NullChecks, false), Il2CppSetOption(Option.ArrayBoundsChecks, false)]
	internal sealed class LaneProgram
	{
		// Smaller groups do not pay for their wiring.
		const int MinLanes = 4;
		const int MaxLanes = 32;

		readonly GateProgram program;

		// Slots below slotCount are the GateProgram's. The words follow them in the state array:
		// first the gate words, then the wiring and split words.
		readonly int slotCount;
		readonly int gateWordCount;

		// Slot of each lane of each gate word, and the lanes something outside words reads:
		// their slots are updated with the word, the others only by Unpack.
		readonly int[][] laneSlots;
		readonly uint[] visibleLanes;

		// The slots the split words stand for, for Unpack.
		readonly List<(int slot, int bus, int bit)> splitSlots = new();
		// One record per operation (a gate word or a single operation); lists name it by offset.
		// [operandA, operandB, destination, lane mask, firstReader, endReader, firstLink, endLink]
		// operandA is SingleOperation for one that is not a NAND; operandB is then its index. It is
		// Split or SplitReversed for a split word; operandB is then the slot of the bus.
		const int SingleOperation = -1;
		const int Split = -2;
		const int SplitReversed = -3;
		const int Stride = 8;
		readonly int[] table;

		// The records that read each slot or word.
		readonly int[] readerStart;
		readonly int[] readers;

		// The wiring words each slot feeds, as pairs (word, lane bit or 0 for every lane).
		readonly int[] linkStart;
		readonly int[] links;

		// Working memory of Settle, shared by the executors: empty between converged settles.
		readonly bool[] dirty;
		int[] dirtyList;
		int[] batch;
		int dirtyCount;
		readonly int[] stagedRecord;
		readonly uint[] stagedValue;

		// Length of the state array Settle works on.
		public int StateLength { get; }
		// Gates that share a word with others.
		public int LaneCount { get; }

		// Null when too few gates of the program are alike. visibleSlots: the slots the caller
		// reads after Settle (all others are up to date only after Unpack).
		public static LaneProgram TryCreate(GateProgram program, int slotCount, IEnumerable<int> visibleSlots)
		{
			List<int[]> groups = FindGroups(program, slotCount);
			int lanes = 0;
			foreach (int[] group in groups) lanes += group.Length;
			return lanes * 2 < program.OperationCount ? null : new LaneProgram(program, slotCount, groups, visibleSlots, lanes);
		}

		// Groups of NANDs that are likely to change together: gates that look the same from
		// their inputs back (a few gates deep), in program order, so the lanes of the groups
		// line up where a circuit repeats a part for every bit.
		static List<int[]> FindGroups(GateProgram program, int slotCount)
		{
			int count = program.OperationCount;
			ulong[] look = new ulong[slotCount];
			ulong[] next = new ulong[slotCount];
			for (int slot = 0; slot < slotCount; slot++) look[slot] = next[slot] = Mix(17, (ulong)slot);
			for (int i = 0; i < count; i++) look[program.DestinationOf(i)] = 1;

			const int depth = 24;
			for (int round = 0; round < depth; round++)
			{
				for (int i = 0; i < count; i++)
				{
					ulong hash = (ulong)program.KindOf(i) + 2;
					foreach (int operand in program.OperandsOfOperation(i))
					{
						hash = Mix(hash, operand >= 0 ? look[operand] : 3);
					}
					next[program.DestinationOf(i)] = hash;
				}

				(look, next) = (next, look);
			}

			Dictionary<ulong, List<int>> alike = new();
			List<List<int>> inOrder = new();
			for (int i = 0; i < count; i++)
			{
				if (!program.IsSlotNand(i)) continue;
				ulong key = look[program.DestinationOf(i)];
				if (!alike.TryGetValue(key, out List<int> members))
				{
					alike.Add(key, members = new List<int>());
					inOrder.Add(members);
				}
				members.Add(i);
			}

			List<int[]> groups = new();
			foreach (List<int> members in inOrder)
			{
				for (int start = 0; members.Count - start >= MinLanes; start += MaxLanes)
				{
					groups.Add(members.GetRange(start, Math.Min(MaxLanes, members.Count - start)).ToArray());
				}
			}

			return groups;
		}

		static ulong Mix(ulong hash, ulong value)
		{
			hash = (hash ^ value) * 0x9E3779B97F4A7C15UL;
			return hash ^ (hash >> 29);
		}

		LaneProgram(GateProgram program, int slotCount, List<int[]> groups, IEnumerable<int> visibleSlots, int laneCount)
		{
			this.program = program;
			this.slotCount = slotCount;
			LaneCount = laneCount;
			gateWordCount = groups.Count;

			laneSlots = new int[groups.Count][];
			bool[] grouped = new bool[program.OperationCount];
			int[] wordOfSlot = new int[slotCount];
			uint[] laneOfSlot = new uint[slotCount];
			Array.Fill(wordOfSlot, -1);
			Dictionary<string, int> words = new();
			for (int g = 0; g < groups.Count; g++)
			{
				laneSlots[g] = new int[groups[g].Length];
				for (int lane = 0; lane < groups[g].Length; lane++)
				{
					int operation = groups[g][lane];
					int slot = program.DestinationOf(operation);
					grouped[operation] = true;
					laneSlots[g][lane] = slot;
					wordOfSlot[slot] = g;
					laneOfSlot[slot] = 1u << lane;
				}
				words.Add(string.Join(",", laneSlots[g]), slotCount + g);
			}

			int wordCount = groups.Count;
			List<(int a, int b, int destination, uint mask)> records = new();
			List<(int source, int record)> reads = new();
			bool[] visible = new bool[slotCount];
			foreach (int slot in visibleSlots) visible[slot] = true;

			foreach ((int[] slots, int bus, bool reversed) in FindSplits(program, slotCount, groups, grouped, visible))
			{
				int word = slotCount + wordCount++;
				words.Add(string.Join(",", slots), word);
				reads.Add((bus, records.Count));
				records.Add((reversed ? SplitReversed : Split, bus, word, (1u << slots.Length) - 1));
				for (int lane = 0; lane < slots.Length; lane++) splitSlots.Add((slots[lane], bus, reversed ? slots.Length - 1 - lane : lane));
			}

			// The word that holds the given slots in its lanes: the gate word with exactly
			// these, or a wiring word. Every lane of the same slot needs no lane order.
			List<(int slot, int word, uint lane)> linkList = new();
			int WordOf(int[] slots)
			{
				bool same = Array.TrueForAll(slots, s => s == slots[0]);
				string key = same ? "all " + slots[0] : string.Join(",", slots);
				if (words.TryGetValue(key, out int word)) return word;

				word = slotCount + wordCount++;
				words.Add(key, word);
				for (int lane = 0; lane < (same ? 1 : slots.Length); lane++)
				{
					visible[slots[lane]] = true;
					linkList.Add((slots[lane], word, same ? 0 : 1u << lane));
				}
				return word;
			}

			for (int g = 0; g < groups.Count; g++)
			{
				int lanes = groups[g].Length;
				int[] slotsA = new int[lanes], slotsB = new int[lanes];
				for (int lane = 0; lane < lanes; lane++) program.NandOperands(groups[g][lane], out slotsA[lane], out slotsB[lane]);
				int a = WordOf(slotsA), b = WordOf(slotsB);
				reads.Add((a, records.Count));
				if (a != b) reads.Add((b, records.Count));
				records.Add((a, b, slotCount + g, lanes == 32 ? uint.MaxValue : (1u << lanes) - 1));
			}

			for (int i = 0; i < program.OperationCount; i++)
			{
				if (grouped[i]) continue;
				foreach (int operand in program.OperandsOfOperation(i))
				{
					if (operand < 0) continue;
					visible[operand] = true;
					if (!reads.Contains((operand, records.Count))) reads.Add((operand, records.Count));
				}

				int a = SingleOperation, b = i;
				if (program.IsSlotNand(i)) program.NandOperands(i, out a, out b);
				records.Add((a, b, program.DestinationOf(i), 1u));
			}

			StateLength = slotCount + wordCount;

			readerStart = new int[StateLength + 1];
			foreach ((int source, _) in reads) readerStart[source + 1]++;
			for (int i = 0; i < StateLength; i++) readerStart[i + 1] += readerStart[i];
			readers = new int[reads.Count];
			int[] fill = (int[])readerStart.Clone();
			foreach ((int source, int record) in reads) readers[fill[source]++] = record * Stride;

			linkStart = new int[StateLength + 1];
			foreach ((int slot, _, _) in linkList) linkStart[slot + 1] += 2;
			for (int i = 0; i < StateLength; i++) linkStart[i + 1] += linkStart[i];
			links = new int[linkList.Count * 2];
			fill = (int[])linkStart.Clone();
			foreach ((int slot, int word, uint lane) in linkList)
			{
				links[fill[slot]++] = word;
				links[fill[slot]++] = unchecked((int)lane);
			}

			visibleLanes = new uint[wordCount];
			for (int slot = 0; slot < slotCount; slot++)
			{
				if (visible[slot] && wordOfSlot[slot] >= 0) visibleLanes[wordOfSlot[slot]] |= laneOfSlot[slot];
			}

			table = new int[records.Count * Stride];
			for (int i = 0; i < records.Count; i++)
			{
				int at = i * Stride;
				int destination = records[i].destination;
				table[at] = records[i].a;
				table[at + 1] = records[i].b;
				table[at + 2] = destination;
				table[at + 3] = unchecked((int)records[i].mask);
				table[at + 4] = readerStart[destination];
				table[at + 5] = readerStart[destination + 1];
				table[at + 6] = linkStart[destination];
				table[at + 7] = linkStart[destination + 1];
			}

			dirty = new bool[table.Length];
			dirtyList = new int[records.Count];
			batch = new int[records.Count];
			stagedRecord = new int[records.Count];
			stagedValue = new uint[records.Count];
		}

		// Operands of groups that are the bits of one input of the chip, in order, and that
		// nothing but the same operand of groups reads. The single operations that made those
		// bits are marked as grouped. (Only chip inputs: they hold still while the program
		// settles, so Unpack can read the bits off the bus.)
		static List<(int[] slots, int bus, bool reversed)> FindSplits(
			GateProgram program, int slotCount, List<int[]> groups, bool[] grouped, bool[] visible)
		{
			int[] operationOf = new int[slotCount];
			Array.Fill(operationOf, -1);
			for (int i = 0; i < program.OperationCount; i++) operationOf[program.DestinationOf(i)] = i;

			// How often each slot is read, and how often each operand of a group occurs.
			int[] readCount = new int[slotCount];
			for (int i = 0; i < program.OperationCount; i++)
			{
				foreach (int operand in program.OperandsOfOperation(i))
				{
					if (operand >= 0) readCount[operand]++;
				}
			}

			Dictionary<string, (int[] slots, int count)> operands = new();
			foreach (int[] group in groups)
			{
				int[] slotsA = new int[group.Length], slotsB = new int[group.Length];
				for (int lane = 0; lane < group.Length; lane++) program.NandOperands(group[lane], out slotsA[lane], out slotsB[lane]);
				foreach (int[] slots in new[] { slotsA, slotsB })
				{
					string key = string.Join(",", slots);
					operands[key] = (slots, operands.TryGetValue(key, out (int[] slots, int count) seen) ? seen.count + 1 : 1);
				}
			}

			List<(int[] slots, int bus, bool reversed)> splits = new();
			foreach ((int[] slots, int count) in operands.Values)
			{
				if (slots.Length > 8) continue;
				int bus = -1;
				bool ascending = true, descending = true;
				for (int lane = 0; lane < slots.Length && (ascending || descending); lane++)
				{
					int operation = operationOf[slots[lane]];
					if (operation < 0 || visible[slots[lane]] || readCount[slots[lane]] != count ||
					    !program.IsBitOfSlot(operation, out int source, out int bit) ||
					    operationOf[source] >= 0 || (bus >= 0 && source != bus))
					{
						ascending = descending = false;
						break;
					}

					bus = source;
					ascending &= bit == lane;
					descending &= bit == slots.Length - 1 - lane;
				}

				if (!ascending && !descending) continue;
				foreach (int slot in slots) grouped[operationOf[slot]] = true;
				splits.Add((slots, bus, descending));
			}

			return splits;
		}

		// Fills the words from the slots. The slots must be a settled state.
		public void Pack(uint[] state)
		{
			for (int g = 0; g < gateWordCount; g++)
			{
				uint word = 0;
				int[] slots = laneSlots[g];
				for (int lane = 0; lane < slots.Length; lane++) word |= (state[slots[lane]] & 1u) << lane;
				state[slotCount + g] = word;
			}

			Array.Clear(state, slotCount + gateWordCount, StateLength - slotCount - gateWordCount);
			for (int record = 0; record < table.Length && table[record] <= Split; record += Stride)
			{
				state[table[record + 2]] = SplitWord(table[record], state[table[record + 1]], unchecked((uint)table[record + 3]));
			}
			for (int slot = 0; slot < slotCount; slot++)
			{
				for (int i = linkStart[slot]; i < linkStart[slot + 1]; i += 2) SetLane(state, links[i], links[i + 1], state[slot]);
			}
		}

		// Brings every slot up to date with the words.
		public void Unpack(uint[] state)
		{
			for (int g = 0; g < gateWordCount; g++)
			{
				uint word = state[slotCount + g];
				int[] slots = laneSlots[g];
				for (int lane = 0; lane < slots.Length; lane++) state[slots[lane]] = (word >> lane) & 1u;
			}

			foreach ((int slot, int bus, int bit) in splitSlots) state[slot] = (state[bus] >> bit) & PinState.SingleBitMask;
		}

		// The bits of a bus as lanes, with their tri-state flags in the high half: NANDs ignore
		// those, but like in GateProgram a sweep that changes only flags is still a change.
		static uint SplitWord(int kind, uint bus, uint mask)
		{
			bus &= mask | (mask << 16);
			if (kind == Split) return bus;

			// Reverse the bits of both halves; they are at most eight wide.
			bus = ((bus >> 1) & 0x00550055u) | ((bus & 0x00550055u) << 1);
			bus = ((bus >> 2) & 0x00330033u) | ((bus & 0x00330033u) << 2);
			bus = ((bus >> 4) & 0x000F000Fu) | ((bus & 0x000F000Fu) << 4);
			for (uint width = mask; width < 0xFF; width = (width << 1) | 1) bus = (bus >> 1) & 0x007F007Fu;
			return bus;
		}

		static void SetLane(uint[] state, int word, int lane, uint value)
		{
			bool high = (value & 1u) != 0;
			if (lane == 0) state[word] = high ? uint.MaxValue : 0u;
			else if (high) state[word] |= unchecked((uint)lane);
			else state[word] &= ~unchecked((uint)lane);
		}

		// Sets a slot and marks what reads it, directly or through wiring, for the next sweep.
		public void SetSlot(uint[] state, int slot, uint value)
		{
			state[slot] = value;
			Mark(readerStart[slot], readerStart[slot + 1]);
			Follow(state, linkStart[slot], linkStart[slot + 1], value);
		}

		void Follow(uint[] state, int link, int end, uint value)
		{
			for (; link < end; link += 2)
			{
				int word = links[link];
				uint before = state[word];
				SetLane(state, word, links[link + 1], value);
				if (state[word] != before) Mark(readerStart[word], readerStart[word + 1]);
			}
		}

		void Mark(int reader, int end)
		{
			for (; reader < end; reader++)
			{
				int record = readers[reader];
				if (dirty[record]) continue;
				dirty[record] = true;
				dirtyList[dirtyCount++] = record;
			}
		}

		// GateProgram.Settle on slots and words. Without convergence nothing stays marked; the
		// caller must Unpack and start again from GateProgram.
		public int Settle(uint[] state, int maxSweeps, out bool converged)
		{
			int[] table = this.table;
			bool[] dirty = this.dirty;
			int[] stagedRecord = this.stagedRecord;
			uint[] stagedValue = this.stagedValue;

			for (int sweep = 0; sweep < maxSweeps; sweep++)
			{
				int batchCount = dirtyCount;
				(batch, dirtyList) = (dirtyList, batch);
				dirtyCount = 0;
				int[] current = batch;

				int staged = 0;
				for (int i = 0; i < batchCount; i++)
				{
					int record = current[i];
					dirty[record] = false;
					int a = table[record];
					uint value = a >= 0
						? ~(state[a] & state[table[record + 1]]) & unchecked((uint)table[record + 3])
						: a == SingleOperation
							? program.Evaluate(table[record + 1], state)
							: SplitWord(a, state[table[record + 1]], unchecked((uint)table[record + 3]));
					if (value == state[table[record + 2]]) continue;
					stagedRecord[staged] = record;
					stagedValue[staged] = value;
					staged++;
				}

				if (staged == 0)
				{
					converged = true;
					return sweep + 1;
				}

				for (int i = 0; i < staged; i++)
				{
					int record = stagedRecord[i];
					int destination = table[record + 2];
					uint value = stagedValue[i];
					uint before = state[destination];
					state[destination] = value;
					Mark(table[record + 4], table[record + 5]);

					if (destination < slotCount)
					{
						if (table[record + 6] != table[record + 7]) Follow(state, table[record + 6], table[record + 7], value);
						continue;
					}

					uint changed = (before ^ value) & visibleLanes[destination - slotCount];
					if (changed == 0) continue;
					int[] slots = laneSlots[destination - slotCount];
					for (int lane = 0; changed != 0; lane++, changed >>= 1)
					{
						if ((changed & 1u) != 0) SetSlot(state, slots[lane], (value >> lane) & 1u);
					}
				}
			}

			Array.Clear(dirty, 0, dirty.Length);
			dirtyCount = 0;
			converged = false;
			return maxSweeps;
		}
	}
}
