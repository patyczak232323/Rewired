using System.IO;
using System.Linq;
using DLS.Description;
using DLS.Game;
using DLS.Simulation;
using NUnit.Framework;
using UnityEngine;

namespace DLS.Tests
{
	// Small chips from Fixtures/Chips, simulated on the real engine.
	public class ExampleChipTests
	{
		ChipLibrary library;

		[SetUp]
		public void SetUp() => library = TestLibrary.Create();

		[TearDown]
		public void TearDown() => RewiredEngine.Reset();

		ChipDescription Load(string fileName) => SavedChips.Load(fileName, library);

		[Test]
		public void And2()
		{
			TestCircuit c = new(Load("And2"), library);
			for (uint i = 0; i < 4; i++)
			{
				c.Set("A", i & 1);
				c.Set("B", i >> 1);
				c.Step();
				Assert.AreEqual(i == 3 ? 1u : 0u, c.Get("Y"), $"A={i & 1} B={i >> 1}");
			}
		}

		[Test]
		public void HalfAdder()
		{
			TestCircuit c = new(Load("HalfAdder"), library);
			for (uint i = 0; i < 4; i++)
			{
				uint a = i & 1, b = i >> 1;
				c.Set("A", a);
				c.Set("B", b);
				c.Step();
				Assert.AreEqual((a + b) & 1, c.Get("SUM"), $"SUM A={a} B={b}");
				Assert.AreEqual((a + b) >> 1, c.Get("CARRY"), $"CARRY A={a} B={b}");
			}
		}

		[Test]
		public void FullAdder()
		{
			TestCircuit c = new(Load("FullAdder"), library);
			for (uint i = 0; i < 8; i++)
			{
				uint a = i & 1, b = (i >> 1) & 1, cin = i >> 2;
				c.Set("A", a);
				c.Set("B", b);
				c.Set("CIN", cin);
				c.Step();
				uint sum = a + b + cin;
				Assert.AreEqual(sum & 1, c.Get("SUM"), $"SUM {a}+{b}+{cin}");
				Assert.AreEqual(sum >> 1, c.Get("COUT"), $"COUT {a}+{b}+{cin}");
			}
		}

		[Test]
		public void Mux4()
		{
			TestCircuit c = new(Load("Mux4"), library);
			c.Set("A", 0b1010);
			c.Set("B", 0b0101);

			c.Set("SEL", 1);
			c.Step();
			Assert.AreEqual(0b1010u, c.Get("Y"), "SEL=1 selects A");

			c.Set("SEL", 0);
			c.Step();
			Assert.AreEqual(0b0101u, c.Get("Y"), "SEL=0 selects B");
		}

		[Test]
		public void DffCapturesOnlyOnRisingEdge()
		{
			TestCircuit c = new(Load("DffBit"), library);

			c.Set("D", 1);
			c.Tick();
			Assert.AreEqual(1u, c.Get("Q"), "captured 1 on rising edge");
			Assert.AreEqual(0u, c.Get("NOT_Q"));

			c.Set("D", 0);
			c.Step(3);
			Assert.AreEqual(1u, c.Get("Q"), "D change while CLK high is ignored");

			c.Set("CLK", 0);
			c.Step(3);
			Assert.AreEqual(1u, c.Get("Q"), "falling edge does not capture");

			c.Set("CLK", 1);
			c.Step();
			Assert.AreEqual(0u, c.Get("Q"), "captured 0 on next rising edge");
			Assert.AreEqual(1u, c.Get("NOT_Q"));
		}

		[Test]
		public void Reg4WriteEnableAndReset()
		{
			Load("DffBit");
			TestCircuit c = new(Load("Reg4"), library);

			c.Set("RESET", 1);
			c.Tick();
			c.Set("RESET", 0);
			Assert.AreEqual(0u, c.Get("Q"), "reset clears");

			c.Set("D", 0b1011);
			c.Set("WE", 1);
			c.Tick();
			Assert.AreEqual(0b1011u, c.Get("Q"), "write");

			c.Set("D", 0b0110);
			c.Set("WE", 0);
			c.Tick();
			Assert.AreEqual(0b1011u, c.Get("Q"), "WE=0 holds value");

			c.Set("RESET", 1);
			c.Tick();
			Assert.AreEqual(0u, c.Get("Q"), "synchronous reset");
		}

		[Test]
		public void Ram4x4StoresEveryWord()
		{
			Load("DffBit");
			Load("Reg4");
			TestCircuit c = new(Load("Ram4x4"), library);

			c.Set("RESET", 1);
			c.Tick();
			c.Set("RESET", 0);

			uint[] words = { 0x3, 0xA, 0x5, 0xC };
			c.Set("WE", 1);
			for (uint address = 0; address < 4; address++)
			{
				c.Set("A0", address & 1);
				c.Set("A1", address >> 1);
				c.Set("D", words[address]);
				c.Tick();
			}
			c.Set("WE", 0);

			// Reads are combinational: no clock edge between address changes.
			for (uint address = 0; address < 4; address++)
			{
				c.Set("A0", address & 1);
				c.Set("A1", address >> 1);
				c.Step();
				Assert.AreEqual(words[address], c.Get("Q"), $"word {address}");
			}
		}

		[Test]
		public void Cpu4RunsDocumentedTestProgram()
		{
			Load("DffBit");
			Load("Reg4");
			ChipDescription cpu = Load("Cpu4");

			// The program: LDI 3, ADDI 2, OUT, HLT.
			uint[] rom = new uint[256];
			rom[0] = 0x0013;
			rom[1] = 0x0022;
			rom[2] = 0x00E0;
			rom[3] = 0x00F0;

			string romName = ChipTypeHelper.GetName(ChipType.Rom_256x16);
			int romIndex = System.Array.FindIndex(cpu.SubChips, s => ChipDescription.NameMatch(s.Name, romName));
			Assert.GreaterOrEqual(romIndex, 0, "CPU4 should contain the stock ROM");
			cpu.SubChips[romIndex].InternalData = rom;

			TestCircuit c = new(cpu, library);
			c.Set("RESET", 1);
			c.Tick();
			c.Set("RESET", 0);

			for (int i = 0; i < 12; i++) c.Tick();

			Assert.AreEqual(5u, c.Get("ACC"), "ACC");
			Assert.AreEqual(5u, c.Get("OUT_PORT"), "OUT_PORT");
			Assert.AreEqual(1u, c.Get("HALTED"), "HALTED");
			Assert.AreEqual(0u, c.Get("Z"), "Z");
		}

		// Every accumulator instruction, one per clock tick,
		// checking ACC after each. One program keeps this to a single CPU build.
		[Test]
		public void Cpu4ExecutesEveryAccumulatorInstruction()
		{
			Load("DffBit");
			Load("Reg4");
			ChipDescription cpu = Load("Cpu4");

			(string name, uint word, uint acc)[] program =
			{
				("LDI 5", 0x15, 5),
				("ADDI 2", 0x22, 7),
				("SUBI 1", 0x31, 6),
				("ANDI 3", 0x43, 2),
				("ORI 8", 0x58, 10),
				("XORI 3", 0x63, 9),
				("NOT", 0xA0, 6),
				("INC", 0xB0, 7),
				("DEC", 0xC0, 6),
				("NOP", 0x00, 6),
				("reserved D", 0xD0, 6),
				("OUT", 0xE0, 6)
			};

			uint[] rom = new uint[256];
			for (int i = 0; i < program.Length; i++) rom[i] = program[i].word;
			rom[program.Length] = 0x00F0; // HLT
			string romName = ChipTypeHelper.GetName(ChipType.Rom_256x16);
			cpu.SubChips[System.Array.FindIndex(cpu.SubChips, s => ChipDescription.NameMatch(s.Name, romName))].InternalData = rom;

			TestCircuit c = new(cpu, library);
			c.Set("RESET", 1);
			c.Tick();
			c.Set("RESET", 0);

			foreach ((string name, uint _, uint acc) in program)
			{
				c.Tick();
				Assert.AreEqual(acc, c.Get("ACC"), $"ACC after {name}");
			}

			Assert.AreEqual(6u, c.Get("OUT_PORT"), "OUT_PORT");
		}
	}
}
