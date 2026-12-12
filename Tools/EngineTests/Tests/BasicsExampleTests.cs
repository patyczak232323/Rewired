using System;
using System.Collections.Generic;
using System.Linq;
using DLS.Description;
using DLS.Game;
using DLS.Simulation;
using NUnit.Framework;

namespace DLS.Tests
{
	// The Basics and Clock example projects, chip by chip, on the real engine: every gate
	// against its truth table, the adder on all sums, the flip-flop and the counters on the
	// clock, the 7-segment decoder on every digit, and the whole clock over an hour.
	public class BasicsExampleTests
	{
		[TearDown]
		public void TearDown() => RewiredEngine.Reset();

		static TestCircuit Circuit(string project, string chip)
		{
			(ChipLibrary library, List<ChipDescription> chips) = SavedChips.LoadProject(project);
			return new TestCircuit(chips.Single(c => c.Name == chip), library);
		}

		static void TruthTable(string chip, string[] inputs, string[] outputs, Func<int[], int[]> expected)
		{
			TestCircuit c = Circuit("Basics", chip);
			for (int row = 0; row < 1 << inputs.Length; row++)
			{
				int[] values = inputs.Select((_, i) => row >> (inputs.Length - 1 - i) & 1).ToArray();
				for (int i = 0; i < inputs.Length; i++) c.Set(inputs[i], (uint)values[i]);
				c.Step();
				int[] want = expected(values);
				for (int o = 0; o < outputs.Length; o++)
				{
					Assert.AreEqual(want[o], (int)c.Get(outputs[o]), $"{chip} {outputs[o]} for {string.Join(" ", values)}");
				}
			}
		}

		[Test]
		public void Gates()
		{
			TruthTable("NOT", new[] { "IN" }, new[] { "OUT" }, v => new[] { 1 - v[0] });
			TruthTable("AND", new[] { "A", "B" }, new[] { "OUT" }, v => new[] { v[0] & v[1] });
			TruthTable("OR", new[] { "A", "B" }, new[] { "OUT" }, v => new[] { v[0] | v[1] });
			TruthTable("XOR", new[] { "A", "B" }, new[] { "OUT" }, v => new[] { v[0] ^ v[1] });
			TruthTable("MUX", new[] { "A", "B", "SEL" }, new[] { "OUT" }, v => new[] { v[2] == 1 ? v[1] : v[0] });
			TruthTable("AND 3", new[] { "A", "B", "C" }, new[] { "OUT" }, v => new[] { v[0] & v[1] & v[2] });
			TruthTable("OR 4", new[] { "A", "B", "C", "D" }, new[] { "OUT" }, v => new[] { v[0] | v[1] | v[2] | v[3] });
			TruthTable("HALF ADDER", new[] { "A", "B" }, new[] { "SUM", "CARRY" }, v => new[] { v[0] ^ v[1], v[0] & v[1] });
			TruthTable("FULL ADDER", new[] { "A", "B", "CIN" }, new[] { "SUM", "COUT" }, v => new[] { v.Sum() & 1, v.Sum() >> 1 });
		}

		[Test]
		public void Adder4AddsEveryPair()
		{
			TestCircuit c = Circuit("Basics", "ADDER 4");
			for (int a = 0; a < 16; a++)
			for (int b = 0; b < 16; b++)
			for (int carry = 0; carry < 2; carry++)
			{
				for (int i = 0; i < 4; i++)
				{
					c.Set($"A{i}", (uint)(a >> i & 1));
					c.Set($"B{i}", (uint)(b >> i & 1));
				}
				c.Set("CIN", (uint)carry);
				c.Step();
				int sum = Enumerable.Range(0, 4).Sum(i => (int)c.Get($"S{i}") << i) + ((int)c.Get("COUT") << 4);
				Assert.AreEqual(a + b + carry, sum, $"{a} + {b} + {carry}");
			}
		}

		[Test]
		public void LatchesRemember()
		{
			TestCircuit sr = Circuit("Basics", "SR LATCH");
			sr.Set("SET", 1); sr.Step(); sr.Set("SET", 0); sr.Step();
			Assert.AreEqual(1u, sr.Get("Q"));
			Assert.AreEqual(0u, sr.Get("NQ"));
			sr.Set("RESET", 1); sr.Step(); sr.Set("RESET", 0); sr.Step();
			Assert.AreEqual(0u, sr.Get("Q"));
			Assert.AreEqual(1u, sr.Get("NQ"));

			TestCircuit d = Circuit("Basics", "D LATCH");
			d.Set("EN", 1); d.Set("D", 1); d.Step();
			Assert.AreEqual(1u, d.Get("Q"));
			d.Set("EN", 0); d.Set("D", 0); d.Step();
			Assert.AreEqual(1u, d.Get("Q"), "closed: keeps the 1");
			d.Set("EN", 1); d.Step();
			Assert.AreEqual(0u, d.Get("Q"));
		}

		[Test]
		public void FlipFlopTakesDOnTheRisingEdge()
		{
			TestCircuit c = Circuit("Basics", "D FLIP-FLOP");
			c.Set("D", 1); c.Set("CLK", 0); c.Step();
			c.Set("CLK", 1); c.Step();
			Assert.AreEqual(1u, c.Get("Q"));
			c.Set("D", 0); c.Step();
			Assert.AreEqual(1u, c.Get("Q"), "D changing while the clock is high does nothing");
			c.Set("CLK", 0); c.Step();
			Assert.AreEqual(1u, c.Get("Q"), "nor does the falling edge");
			c.Set("CLK", 1); c.Step();
			Assert.AreEqual(0u, c.Get("Q"));
		}

		[TestCase("Basics", "COUNTER 4", 16)]
		[TestCase("Basics", "DECADE COUNTER", 10)]
		[TestCase("Clock", "MOD 6 COUNTER", 6)]
		public void CountersCountAndWrap(string project, string chip, int wrap)
		{
			TestCircuit c = Circuit(project, chip);
			c.Set("CLR", 1); c.Tick(); c.Set("CLR", 0);
			c.Set("EN", 1);
			for (int i = 1; i <= 2 * wrap + 3; i++)
			{
				c.Tick();
				int value = Enumerable.Range(0, 4).Sum(b => (int)c.Get($"Q{b}") << b);
				Assert.AreEqual(i % wrap, value, $"{chip} after {i} ticks");
				int carryNext = value == wrap - 1 ? 1 : 0;
				Assert.AreEqual(carryNext, (int)c.Get("CARRY"), $"{chip} carry at {value}");
			}
			c.Set("EN", 0);
			int held = Enumerable.Range(0, 4).Sum(b => (int)c.Get($"Q{b}") << b);
			c.Tick(); c.Tick();
			Assert.AreEqual(held, Enumerable.Range(0, 4).Sum(b => (int)c.Get($"Q{b}") << b), "EN = 0 holds the count");
		}

		// Segments A-G lit for each digit.
		static readonly string[] Segments = { "ABCDEF", "BC", "ABDEG", "ABCDG", "BCFG", "ACDFG", "ACDEFG", "ABC", "ABCDEFG", "ABCDFG" };

		[Test]
		public void DecoderShowsEveryDigit()
		{
			TestCircuit c = Circuit("Basics", "7-SEG DECODER");
			for (int digit = 0; digit < 10; digit++)
			{
				c.Set("1", (uint)(digit & 1));
				c.Set("2", (uint)(digit >> 1 & 1));
				c.Set("4", (uint)(digit >> 2 & 1));
				c.Set("8", (uint)(digit >> 3 & 1));
				c.Step();
				string lit = string.Concat("ABCDEFG".Where(s => c.Get(s.ToString()) == 1));
				Assert.AreEqual(Segments[digit], lit, $"digit {digit}");
			}
		}

		// What a 7-SEGMENT display shows, as a digit (-1 if it is not one).
		internal static int Shown(SimChip display)
		{
			string lit = string.Concat("ABCDEFG".Where((_, i) => PinState.FirstBitHigh(display.InputPins[i].State)));
			return Array.IndexOf(Segments, lit);
		}

		[Test]
		public void TheDemoAddsAndCounts()
		{
			TestCircuit c = Circuit("Basics", "BASICS");
			c.Set("A", 1); c.Set("B", 0);
			c.Set("X", 9); c.Set("Y", 12);
			c.Step();
			Assert.AreEqual(0u, c.Get("NOT A"));
			Assert.AreEqual(0u, c.Get("A AND B"));
			Assert.AreEqual(1u, c.Get("A OR B"));
			Assert.AreEqual(1u, c.Get("A XOR B"));
			Assert.AreEqual(21u, c.Get("X + Y"));

			// the counter runs on the CLOCK chip: one tick every two steps
			RewiredEngine.StepsPerClockTransition = 1;
			SimChip display = BundledProjectTests.Find(c.Root, ChipType.SevenSegmentDisplay);
			c.Set("RESET", 1); c.Step(4); c.Set("RESET", 0);
			c.Set("COUNT", 1);
			List<int> shown = new();
			for (int i = 0; i < 24; i++)
			{
				c.Step(2);
				shown.Add(Shown(display));
			}
			int start = shown[0];
			for (int i = 0; i < shown.Count; i++) Assert.AreEqual((start + i) % 10, shown[i], string.Join(",", shown));
		}

		// The flip-flops can start with anything in them; the pulse at power on clears them.
		[Test]
		public void TheClockStartsAtMidnight()
		{
			(ChipLibrary library, List<ChipDescription> chips) = SavedChips.LoadProject("Clock");
			TestCircuit c = new(chips.Single(ch => ch.Name == "DIGITAL CLOCK"), library);
			RewiredEngine.StepsPerClockTransition = 1;
			SimChip[] digits = BundledProjectTests.FindAll(c.Root, ChipType.SevenSegmentDisplay).ToArray();

			c.Step(4);
			Assert.AreEqual("000000", Time());
			c.Step(2 * 60);
			Assert.AreEqual("000100", Time());

			string Time() => string.Concat(digits.Select(d => Shown(d).ToString()));
		}

		[Test]
		public void TheClockKeepsTime()
		{
			(ChipLibrary library, List<ChipDescription> chips) = SavedChips.LoadProject("Clock");
			TestCircuit c = new(chips.Single(ch => ch.Name == "DIGITAL CLOCK"), library);
			RewiredEngine.StepsPerClockTransition = 1;
			SimChip[] digits = BundledProjectTests.FindAll(c.Root, ChipType.SevenSegmentDisplay).ToArray();
			Assert.AreEqual(6, digits.Length);

			SimKeyboardHelper.SetReplayInputState(new[] { 'R' });
			try
			{
				c.Step(4);
			}
			finally
			{
				SimKeyboardHelper.ClearReplayInputState();
			}
			Assert.AreEqual("000000", Time());

			// 1 hour, 2 minutes and 5 seconds: two steps a second
			c.Step(2 * 3725);
			Assert.AreEqual("010205", Time());

			// holding H moves the hours on, once a second
			SimKeyboardHelper.SetReplayInputState(new[] { 'H' });
			try
			{
				c.Step(2 * 23);
			}
			finally
			{
				SimKeyboardHelper.ClearReplayInputState();
			}
			Assert.AreEqual("000228", Time(), "past 23 the hours start again at 00");

			string Time() => string.Concat(digits.Select(d => Shown(d).ToString()));
		}
	}
}
