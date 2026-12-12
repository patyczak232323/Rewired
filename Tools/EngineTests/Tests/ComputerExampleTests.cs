using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DLS.Description;
using DLS.Game;
using DLS.Simulation;
using NUnit.Framework;

namespace DLS.Tests
{
	// The Computer example: an 8-bit computer built from NAND gates (CPU, 64 bytes of RAM,
	// a program ROM, a 64 x 64 colour screen, a score display) that plays Snake.
	//
	// The CPU is checked instruction by instruction against a model written from the
	// instruction set (C8 below), with the tests playing the board around it; the whole
	// computer is then played by a small bot until the snake has eaten.
	public class ComputerExampleTests
	{
		[TearDown]
		public void TearDown()
		{
			SimKeyboardHelper.ClearReplayInputState();
			RewiredEngine.Reset();
		}

		static string SnakeSource => File.ReadAllText(Path.Combine(SavedChips.ProjectFolder("Computer"), "Programs", "snake.txt"));

		static uint[] SnakeProgram => ProgramFile.Read("snake.txt", System.Text.Encoding.UTF8.GetBytes(SnakeSource));

		// ---- The instruction set ----

		public static class C8
		{
			public static readonly string[] Ops = { "NOP", "LD", "ADD", "SUB", "AND", "OR", "XOR", "IN", "CMP", "ST", "LDX", "OUT", "JMP", "JZ", "JNZ", "JC" };

			// "LD 5", "LD [5]", "LD [X]", labels ending in ':'; numbers in decimal or 0x hex.
			public static uint[] Assemble(string source)
			{
				List<(string op, string arg)> lines = new();
				Dictionary<string, int> labels = new(StringComparer.OrdinalIgnoreCase);
				foreach (string raw in source.Split('\n'))
				{
					string line = raw.Split(';')[0].Trim();
					while (line.Contains(':'))
					{
						int colon = line.IndexOf(':');
						labels[line[..colon].Trim()] = lines.Count;
						line = line[(colon + 1)..].Trim();
					}
					if (line.Length == 0) continue;
					string[] parts = line.Split(new[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries);
					lines.Add((parts[0].ToUpperInvariant(), parts.Length > 1 ? parts[1].Trim() : ""));
				}

				int Value(string text) =>
					labels.TryGetValue(text, out int label) ? label
					: text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? int.Parse(text[2..], NumberStyles.HexNumber)
					: int.Parse(text);

				return lines.Select(l =>
				{
					int op = Array.IndexOf(Ops, l.op);
					if (op < 0) throw new FormatException("unknown instruction " + l.op);
					int mode = 0, n = 0;
					if (l.arg.Equals("[X]", StringComparison.OrdinalIgnoreCase)) mode = 3;
					else if (l.arg.StartsWith("[")) { mode = 1; n = Value(l.arg[1..^1]); }
					else if (l.arg.Length > 0) n = Value(l.arg);
					return (uint)(op << 12 | mode << 8 | n & 255);
				}).ToArray();
			}

			// What one instruction does to the machine.
			public sealed class Model
			{
				public uint[] Rom;
				public readonly byte[] Ram = new byte[64];
				public byte[] Screen = new byte[4096];
				public int Pc, A, X, Z, C, Score, Y;
				public int Keys, Random;

				public Model(uint[] rom) => Rom = rom.Concat(new uint[256]).Take(256).ToArray();

				public int PortIn(int port) => (port & 3) switch { 0 => Keys, 1 => Random, 2 => Screen[Pixel(A, Y)], _ => 0 };

				public static int Pixel(int x, int y) => (y & 63) * 64 + (x & 63);

				// OUT: 128 + colour draws pixel A, Y; 64 sets Y; 32 clears the screen; else the score.
				public void Out(int port, int a)
				{
					if ((port & 128) != 0) Screen[Pixel(a, Y)] = (byte)(port & 63);
					else if ((port & 64) != 0) Y = a;
					else if ((port & 32) != 0) Screen = new byte[4096];
					else Score = a;
				}

				public void Step()
				{
					uint w = Rom[Pc];
					int op = (int)(w >> 12), mode = (int)(w >> 8 & 3), n = (int)(w & 255);
					int addr = ((mode & 2) != 0 ? X : n) % Ram.Length;
					int v = (mode & 1) != 0 ? Ram[addr] : n;
					int next = (Pc + 1) & 255;
					string name = Ops[op];
					switch (name)
					{
						case "LD": case "ADD": case "SUB": case "AND": case "OR": case "XOR": case "IN": case "CMP":
							if (name == "IN") v = PortIn(n);
							int r = name switch
							{
								"LD" or "IN" => v,
								"ADD" => A + v,
								"SUB" or "CMP" => A + (v ^ 255) + 1,
								"AND" => A & v,
								"OR" => A | v,
								_ => A ^ v
							};
							if (name is "ADD" or "SUB" or "CMP") C = r >> 8;
							r &= 255;
							Z = r == 0 ? 1 : 0;
							if (name != "CMP") A = r;
							break;
						case "ST": Ram[addr] = (byte)A; break;
						case "LDX": X = v; break;
						case "OUT": Out(n, A); break;
						case "JMP": next = n; break;
						case "JZ": if (Z == 1) next = n; break;
						case "JNZ": if (Z == 0) next = n; break;
						case "JC": if (C == 1) next = n; break;
					}
					Pc = next;
				}
			}
		}

		// ---- The CPU on its own, with the test as the board around it ----

		sealed class Board
		{
			public readonly TestCircuit Cpu;
			public readonly C8.Model Model; // the RAM, screen, ports and score of the board live here too
			readonly uint[] rom;

			public Board(uint[] program)
			{
				(ChipLibrary library, List<ChipDescription> chips) = SavedChips.LoadProject("Computer");
				Cpu = new TestCircuit(chips.Single(c => c.Name == "CPU"), library);
				rom = program.Concat(new uint[256]).Take(256).ToArray();
				Model = new C8.Model(rom);
				Cpu.Set("RESET", 1);
				Tick(apply: false);
				Tick(apply: false);
				Cpu.Set("RESET", 0);
			}

			public int Pc => (int)Cpu.Get("PC");
			public int A => (int)Cpu.Get("DATA");

			// One instruction: the board answers the CPU's addresses, then the clock rises and
			// the board stores what the CPU writes.
			public void Tick(bool apply = true)
			{
				Cpu.Set("CLK", 0);
				Cpu.Step();
				for (int i = 0; i < 3; i++)
				{
					uint word = rom[Cpu.Get("PC")];
					Cpu.Set("OP", word >> 8);
					Cpu.Set("ARG", word & 255);
					Cpu.Set("RAM", Model.Ram[Cpu.Get("ADDRESS") % 64]);
					Cpu.Set("PORT", (uint)PortIn((int)(word & 255), (int)Cpu.Get("DATA")));
					Cpu.Step();
				}

				bool write = Cpu.Get("WRITE") == 1, output = Cpu.Get("OUT") == 1;
				int address = (int)Cpu.Get("ADDRESS") % 64, data = (int)Cpu.Get("DATA"), arg = (int)(rom[Cpu.Get("PC")] & 255);
				Cpu.Set("CLK", 1);
				Cpu.Step();
				if (!apply) return;
				if (write) Model.Ram[address] = (byte)data;
				if (output) Model.Out(arg, data);
			}

			int PortIn(int port, int a) => (port & 3) switch { 0 => Model.Keys, 1 => Model.Random, 2 => Model.Screen[C8.Model.Pixel(a, Model.Y)], _ => 0 };
		}

		// The CPU and the model run the same program side by side; after every instruction the
		// program counter, A and the RAM must agree.
		static void Lockstep(string source, int instructions, Action<int, C8.Model, Board> each = null)
		{
			uint[] program = C8.Assemble(source);
			Board board = new(program);
			C8.Model model = new(program);
			for (int i = 0; i < instructions; i++)
			{
				each?.Invoke(i, model, board);
				board.Model.Keys = model.Keys;
				board.Model.Random = model.Random;
				board.Tick();
				model.Step();
				Assert.AreEqual(model.Pc, board.Pc, $"PC after instruction {i}");
				Assert.AreEqual(model.A, board.A, $"A after instruction {i} (PC {model.Pc})");
				CollectionAssert.AreEqual(model.Ram, board.Model.Ram, $"RAM after instruction {i}");
				CollectionAssert.AreEqual(model.Screen, board.Model.Screen, $"screen after instruction {i}");
				Assert.AreEqual(model.Score, board.Model.Score);
				Assert.AreEqual(model.Y, board.Model.Y);
			}
		}

		[Test]
		public void ArithmeticAndFlags()
		{
			Lockstep(@"
				LD 200
				ADD 100        ; 44, carry
				JC c1
				LD 1
		c1:     ST [1]
				SUB 44         ; 0: Z, no borrow
				JZ z1
				LD 2
		z1:     LD 5
				SUB 9          ; borrow: C = 0
				JC bad
				ST [2]
				LD 0xF0
				AND 0x3C
				OR 0x01
				XOR 0xFF
				ST [3]
				CMP 0xCE
				JNZ bad
				CMP 0xCF       ; A < 0xCF: C = 0
				JC bad
				LD 7
				ST [4]
		bad:    JMP bad", 30);
		}

		[Test]
		public void LoopsAndTheXRegister()
		{
			// 1 + 2 + ... + 10 into RAM[0], then a table in RAM[32..41] read back through X
			Lockstep(@"
				LD 0
				ST [0]
				LD 10
				ST [1]
		sum:    LD [0]
				ADD [1]
				ST [0]
				LD [1]
				SUB 1
				ST [1]
				JNZ sum
				LD 32
				ST [2]
		fill:   LDX [2]
				LD [2]
				XOR 0x55
				ST [X]
				LD [2]
				ADD 1
				ST [2]
				CMP 42
				JNZ fill
				LDX 40
				LD [X]
				ST [5]
		end:    JMP end", 200);
		}

		[Test]
		public void PortsAndScreen()
		{
			Lockstep(@"
				IN 0           ; keys
				ST [0]
				IN 1           ; random
				ST [1]
				LD 41
				OUT 64         ; Y = 41
				LD 0x37
				OUT 0x8C       ; pixel 55, 41 green
				IN 2           ; read it back
				ST [2]
				LD 9
				IN 2           ; pixel 9, 41: black
				ST [3]
				OUT 0          ; score
				OUT 32         ; clear the screen
				LD 0x37
				IN 2
				ST [4]
		end:    JMP end", 20, (i, model, board) => { model.Keys = 9; model.Random = 0xA5; });
		}

		[Test]
		public void SnakeRunsOnTheCpu()
		{
			Lockstep(SnakeAssembly, 3000, (i, model, board) =>
			{
				model.Random = (i * 37 + 11) & 255;
				model.Keys = i is > 1300 and < 1320 ? 1 : i is > 2000 and < 2010 ? 2 : 0;
			});
		}

		// The address of a label, from the comments of the program file ("1018 ;  57  loop: ...").
		static int Label(string name) => int.Parse(System.Text.RegularExpressions.Regex.Match(SnakeSource, $@";\s+(\d+)\s+{name}:").Groups[1].Value);

		// A snake of four going round a square: the head goes into the cell the tail leaves at
		// the same step, which is allowed (it used to be taken for a crash).
		[Test]
		public void TheHeadMayTakeTheCellTheTailLeaves()
		{
			C8.Model m = new(C8.Assemble(SnakeAssembly)) { Random = 20 };
			int loop = Label("loop");
			for (int i = 0; i < 20000 && m.Pc != loop; i++) m.Step();
			Assert.AreEqual(loop, m.Pc, "the game should be set up");

			// Away from the snake the game made: tail (10,10) -> (11,10) -> (11,11) -> head (10,11).
			foreach (int a in Enumerable.Range(0, 4096).Where(a => IsSnake(m.Screen[a]))) m.Screen[a] = 0;
			const byte right = 0x08, up = 0x09, left = 0x0C;
			m.Screen[C8.Model.Pixel(10, 10)] = right;
			m.Screen[C8.Model.Pixel(11, 10)] = up;
			m.Screen[C8.Model.Pixel(11, 11)] = left;
			m.Screen[C8.Model.Pixel(10, 11)] = right;
			const int dir = 0, next = 1, hx = 2, hy = 3, tx = 4, ty = 5, grow = 6;
			m.Ram[dir] = 5; // down
			m.Ram[next] = 5;
			(m.Ram[hx], m.Ram[hy], m.Ram[tx], m.Ram[ty], m.Ram[grow]) = ((byte)10, (byte)11, (byte)10, (byte)10, (byte)0);

			// Two steps down, to a whole step (not half of one): the head below where the tail was.
			for (int i = 0; i < 5000 && !(m.Pc == loop && m.Ram[hy] == 9); i++) m.Step();

			Assert.AreEqual(loop, m.Pc);
			Assert.AreEqual(9, m.Ram[hy], "the snake went on down instead of crashing into where its tail was");
			Assert.AreEqual(4, Enumerable.Range(0, 4096).Count(a => IsSnake(m.Screen[a])), "and is still four long");
		}

		// The score has two digits: after 99 it stays 99 instead of showing a broken digit.
		[Test]
		public void TheScoreStopsAt99()
		{
			C8.Model m = new(C8.Assemble(SnakeAssembly)) { Random = 20 };
			int loop = Label("loop");
			for (int i = 0; i < 20000 && m.Pc != loop; i++) m.Step();
			const int hx = 2, hy = 3, score = 7;
			foreach (int start in new[] { 0x98, 0x99 })
			{
				m.Ram[score] = (byte)start;
				m.Screen[C8.Model.Pixel(m.Ram[hx] + 1, m.Ram[hy])] = (byte)Red; // food right in front
				for (int i = 0; i < 2000 && m.Ram[score] == start; i++) m.Step();
				for (int i = 0; i < 2000 && m.Pc != loop; i++) m.Step();
				Assert.AreEqual(0x99, m.Ram[score]);
				Assert.AreEqual(0x99, m.Score, "the score display");
			}
		}

		// The program file holds the assembly as comments; take it back out.
		static string SnakeAssembly =>
			string.Join("\n", SnakeSource.Split('\n')
				.Select(l => l.Trim())
				.Where(l => l.Length > 4 && char.IsAsciiHexDigit(l[0]) && l.Contains(';'))
				.Select(l => l[(l.IndexOf(';') + 1)..].Trim())
				.Select(l => l[l.IndexOf(' ')..])
				.Select(Unequ));

		// The comments still use the names of constants; the assembler here has no EQU.
		static string Unequ(string line)
		{
			foreach ((string name, string value) in Constants)
			{
				line = System.Text.RegularExpressions.Regex.Replace(line, $@"(?<![A-Za-z_]){name}(\+1|\+2)?(?![A-Za-z_0-9])", m =>
					(int.Parse(value[2..], NumberStyles.HexNumber) + (m.Groups[1].Success ? int.Parse(m.Groups[1].Value[1..]) : 0)).ToString());
			}
			return line;
		}

		static IEnumerable<(string, string)> Constants =>
			SnakeSource.Split('\n')
				.Select(l => l.TrimStart(';', ' '))
				.Where(l => l.StartsWith("equ ", StringComparison.OrdinalIgnoreCase))
				.Select(l => l.Split(';')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries))
				.Select(p => (p[1], p[2].StartsWith("0x") ? p[2] : "0x" + int.Parse(p[2]).ToString("X")));

		[Test]
		public void TheAssemblyInTheProgramFileMakesTheProgram()
		{
			CollectionAssert.AreEqual(SnakeProgram, C8.Assemble(SnakeAssembly));
		}

		// ---- The whole computer ----

		sealed class Computer
		{
			public readonly TestCircuit Circuit;
			public readonly SimChip Screen;
			public readonly SimChip[] ScoreDigits;

			public Computer()
			{
				(ChipLibrary library, List<ChipDescription> chips) = SavedChips.LoadProject("Computer");
				Circuit = new TestCircuit(chips.Single(c => c.Name == "COMPUTER"), library);
				RewiredEngine.StepsPerClockTransition = 1;
				Screen = BundledProjectTests.Find(Circuit.Root, ChipType.DisplayRGB64);
				ScoreDigits = BundledProjectTests.FindAll(Circuit.Root, ChipType.SevenSegmentDisplay).ToArray();
			}

			// rrggbb, as the program writes colours; address = 64 * y + x
			public int Pixel(int address)
			{
				uint c = Screen.InternalState[DisplayRgb64.FrontOffset + address];
				return (int)(((c & 15) >> 2) << 4 | ((c >> 4 & 15) >> 2) << 2 | (c >> 8 & 15) >> 2);
			}

			public int Score => BasicsExampleTests.Shown(ScoreDigits[0]) * 10 + BasicsExampleTests.Shown(ScoreDigits[1]);

			public void Keys(params char[] keys) => SimKeyboardHelper.SetReplayInputState(keys);

			public void Run(int steps) => Circuit.Step(steps);
		}

		const int Wall = 0x15, Red = 0x30;

		// The body is green; its shade says where the next part of the snake is.
		static bool IsSnake(int colour) => colour is 0x08 or 0x09 or 0x0C or 0x0D;

		static IEnumerable<int> Pixels => Enumerable.Range(0, 4096);

		static string Map(Computer c, int head) => string.Join("\n", Enumerable.Range(0, 64).Reverse().Select(y =>
			string.Concat(Enumerable.Range(0, 64).Select(x => c.Pixel(y * 64 + x) switch
			{
				0 => '.', Wall => '#', Red => '*', var p when IsSnake(p) => y * 64 + x == head ? '@' : 'o', _ => '?'
			}))));

		// Until the walls are drawn and the snake is there.
		static void WaitForWalls(Computer c)
		{
			for (int i = 0; i < 60 && Pixels.Count(a => IsSnake(c.Pixel(a))) < 3; i++) c.Run(200);
		}

		[Test]
		public void SnakeStartsWithoutPressingAnything()
		{
			Computer c = new();
			WaitForWalls(c);
			Assert.AreEqual(Wall, c.Pixel(0), "the walls should be drawn");
			Assert.AreEqual(Wall, c.Pixel(4095));
			Assert.AreEqual(4 * 63, Pixels.Count(a => c.Pixel(a) == Wall), "a wall all round the screen");
			c.Run(400);
			Assert.AreEqual(3, Pixels.Count(a => IsSnake(c.Pixel(a))), "a snake of three");
			Assert.AreEqual(1, Pixels.Count(a => c.Pixel(a) == Red), "one piece of food");
			Assert.AreEqual(0, c.Score);
		}

		// A bot that watches the screen: the new head is the snake pixel that was not there a
		// moment ago. It steers towards the food and away from walls and its own body.
		[Test]
		public void TheSnakeEatsAndScores()
		{
			Computer c = new();
			WaitForWalls(c);
			HashSet<int> body = new(Pixels.Where(a => IsSnake(c.Pixel(a))));
			int head = body.Max(), dir = 1;
			for (int step = 0; step < 3000 && c.Score < 2; step++)
			{
				c.Run(60);
				HashSet<int> now = new(Pixels.Where(a => IsSnake(c.Pixel(a))));
				int[] added = now.Except(body).ToArray();
				body = now;
				if (added.Length == 1)
				{
					dir = added[0] - head;
					head = added[0];
				}

				int food = Pixels.FirstOrDefault(a => c.Pixel(a) == Red, -1);
				if (food < 0) continue;
				(int d, char key)[] moves = { (1, 'D'), (-1, 'A'), (64, 'W'), (-64, 'S') };
				int Distance(int a) => Math.Abs((a & 63) - (food & 63)) + Math.Abs((a >> 6) - (food >> 6));
				var best = moves
					.Where(m => m.d != -dir)
					.Where(m => c.Pixel(head + m.d) is 0 or Red)
					.OrderBy(m => Distance(head + m.d))
					.FirstOrDefault();
				if (best.key != '\0' && best.d != dir) c.Keys(best.key);
				else c.Keys();
			}

			Assert.AreEqual(2, c.Score, "the snake should have eaten twice\n" + Map(c, head));
			c.Keys();
			c.Run(2000); // a few more steps, so that the snake has grown
			// each piece of food makes it three longer
			int length = Pixels.Count(a => IsSnake(c.Pixel(a)));
			Assert.That(length, Is.InRange(3 + 3 * c.Score - 1, 3 + 3 * c.Score + 1), "three longer for each piece of food\n" + Map(c, head));
		}

		// The tail follows the body by the shades of green: after the snake has turned, the
		// length stays the same while it goes on.
		[Test]
		public void TheTailFollowsTheBodyRoundCorners()
		{
			Computer c = new();
			WaitForWalls(c);
			c.Keys('W');
			c.Run(800);
			c.Keys('A');
			c.Run(800);
			c.Keys();
			for (int i = 0; i < 6; i++)
			{
				c.Run(400);
				Assert.That(Pixels.Count(a => IsSnake(c.Pixel(a))), Is.InRange(3, 4), "the snake stays three long\n" + Map(c, -1));
			}
		}
	}
}
