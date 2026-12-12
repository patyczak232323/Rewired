using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using DLS.Description;
using DLS.Game;
using DLS.Simulation;
using NUnit.Framework;

namespace DLS.Tests
{
	// The PORT chip, talking over TCP to a program on the same computer (the test).
	public class PortChipTests
	{
		static readonly string PortName = ChipTypeHelper.GetName(ChipType.Port);

		int port;
		TestCircuit c;
		TcpClient program;

		[SetUp]
		public void SetUp()
		{
			port = FreePort();
			c = new TestCircuit(PortTester(port), TestLibrary.Create());
			c.Step();
		}

		[TearDown]
		public void TearDown()
		{
			program?.Dispose();
			program = null;
			RewiredEngine.Reset();
		}

		[Test]
		public void BytesArriveInOrderAndWaitUntilTheyAreRead()
		{
			Connect();
			program.GetStream().Write(new byte[] { 0, 200, 7 }, 0, 3);

			WaitFor("READY", 1);
			Assert.AreEqual(0u, c.Get("DATA"));
			for (int i = 0; i < 5; i++) c.Tick();
			Assert.AreEqual(0u, c.Get("DATA"), "nothing is taken without READ");

			c.Set("READ", 1);
			c.Tick();
			c.Set("CLK", 0);
			WaitFor("DATA", 200);
			c.Step(10);
			Assert.AreEqual(200u, c.Get("DATA"), "one clock edge takes one byte");

			c.Set("CLK", 1);
			c.Step();
			WaitFor("DATA", 7);
			c.Tick();
			WaitFor("READY", 0);
			Assert.AreEqual(0u, c.Get("DATA"), "no byte shows as 0");
		}

		[Test]
		public void WriteSendsOneBytePerClockEdge()
		{
			Connect();
			foreach (byte value in new byte[] { 65, 255, 0 })
			{
				c.Set("SEND", value);
				c.Set("WRITE", 1);
				c.Tick();
				c.Step(5); // the clock stays high: still one byte
			}

			c.Set("WRITE", 0);
			c.Set("SEND", 99);
			c.Tick();

			CollectionAssert.AreEqual(new byte[] { 65, 255, 0 }, Receive(3));
			Thread.Sleep(50);
			Assert.AreEqual(0, program.Available, "no more bytes were sent");
		}

		[Test]
		public void ConnectedFollowsTheProgram()
		{
			Assert.AreEqual(0u, c.Get("CONNECTED"));
			Connect();
			program.Dispose();
			WaitFor("CONNECTED", 0);
			Connect();
		}

		[Test]
		public void EveryConnectedProgramGetsTheBytes()
		{
			Connect();
			using TcpClient second = new();
			second.Connect(IPAddress.Loopback, port);
			WaitUntil(() => PortHub.Describe(port) == "2 programs connected");

			c.Set("SEND", 42);
			c.Set("WRITE", 1);
			c.Tick();
			Assert.AreEqual(42, program.GetStream().ReadByte());
			second.ReceiveTimeout = 5000;
			Assert.AreEqual(42, second.GetStream().ReadByte());
		}

		[Test]
		public void PortClosesWhenTheCircuitIsGone()
		{
			Connect();
			RewiredEngine.Reset();
			Assert.AreEqual("closed", PortHub.Describe(port));
			program.ReceiveTimeout = 5000;
			Assert.AreEqual(0, program.GetStream().Read(new byte[1], 0, 1), "the program is hung up on");
			TcpListener next = new(IPAddress.Loopback, port); // the number is free again
			next.Start();
			next.Stop();
		}

		[Test]
		public void NumberInUseIsReported()
		{
			RewiredEngine.Reset();
			TcpListener other = new(IPAddress.Loopback, port);
			other.Start();
			try
			{
				c = new TestCircuit(PortTester(port), TestLibrary.Create());
				c.Step();
				Assert.AreEqual("another program uses this number", PortHub.Describe(port));
				Assert.AreEqual(0u, c.Get("CONNECTED"));
			}
			finally
			{
				other.Stop();
			}
		}

		[Test]
		public void PortOpensOnceTheOtherProgramLetsGoOfTheNumber()
		{
			RewiredEngine.Reset();
			int retry = PortHub.RetryMilliseconds;
			PortHub.RetryMilliseconds = 20;
			TcpListener other = new(IPAddress.Loopback, port);
			other.Start();
			try
			{
				c = new TestCircuit(PortTester(port), TestLibrary.Create());
				c.Step();
				Assert.AreEqual("another program uses this number", PortHub.Describe(port));
				other.Stop();
				WaitUntil(() => PortHub.Describe(port) == "waiting for a program");
				Connect();
			}
			finally
			{
				other.Stop();
				PortHub.RetryMilliseconds = retry;
			}
		}

		[Test]
		public void TwoChipsOnOneNumberTakeEachByteOnce()
		{
			RewiredEngine.Reset();
			c = new TestCircuit(TwoPortTester(port), TestLibrary.Create());
			c.Step();
			program = new TcpClient { ReceiveTimeout = 5000 };
			program.Connect(IPAddress.Loopback, port);
			WaitFor("CONNECTED", 1);
			program.GetStream().Write(new byte[] { 10, 20, 30 }, 0, 3);

			WaitFor("READY", 1);
			Assert.AreEqual(10u, c.Get("DATA"));
			Assert.AreEqual(10u, c.Get("DATA2"), "both chips show the same byte");

			c.Set("READ", 1);
			c.Tick(); // both chips read on the same edge
			c.Set("CLK", 0);
			c.Step(5);
			Assert.AreEqual(20u, c.Get("DATA"), "one edge takes one byte, not one per chip");
			Assert.AreEqual(20u, c.Get("DATA2"));
		}

		[Test]
		public void NewPortChipHasTheDefaultNumber()
		{
			SimChip chip = new(BuiltinDescription(), -1, null, Array.Empty<SimChip>());
			Assert.AreEqual(PortHub.DefaultPort, PortChip.Port(chip));
		}

		// ---- Helpers ----

		static ChipDescription BuiltinDescription()
		{
			Assert.IsTrue(TestLibrary.Create().TryGetChipDescription(PortName, out ChipDescription description));
			return description;
		}

		// A chip with every pin of one PORT chip as its own.
		static ChipDescription PortTester(int port)
		{
			ChipDescription d = BuiltinDescription();
			ChipBuilder b = new("PortTester");
			int chip = b.Chip(PortName);
			(string name, int index)[] inputs = { ("SEND", PortChip.PinSend), ("WRITE", PortChip.PinWrite), ("READ", PortChip.PinRead), ("CLK", PortChip.PinClock) };
			(string name, int index)[] outputs = { ("DATA", PortChip.PinData), ("READY", PortChip.PinReady), ("CONNECTED", PortChip.PinConnected) };
			foreach ((string name, int index) in inputs) b.Wire(b.Input(name, d.InputPins[index].BitCount), ChipBuilder.Pin(chip, d.InputPins[index].ID));
			foreach ((string name, int index) in outputs) b.Wire(ChipBuilder.Pin(chip, d.OutputPins[index].ID), b.Output(name, d.OutputPins[index].BitCount));

			ChipDescription tester = b.Build();
			tester.SubChips[0].InternalData = new[] { (uint)port };
			return tester;
		}

		// Two PORT chips on the same number, with their inputs shared.
		static ChipDescription TwoPortTester(int port)
		{
			ChipDescription d = BuiltinDescription();
			ChipBuilder b = new("TwoPortTester");
			int first = b.Chip(PortName);
			int second = b.Chip(PortName);
			(string name, int index)[] inputs = { ("SEND", PortChip.PinSend), ("WRITE", PortChip.PinWrite), ("READ", PortChip.PinRead), ("CLK", PortChip.PinClock) };
			foreach ((string name, int index) in inputs)
			{
				PinAddress input = b.Input(name, d.InputPins[index].BitCount);
				b.Wire(input, ChipBuilder.Pin(first, d.InputPins[index].ID));
				b.Wire(input, ChipBuilder.Pin(second, d.InputPins[index].ID));
			}

			b.Wire(ChipBuilder.Pin(first, d.OutputPins[PortChip.PinData].ID), b.Output("DATA", PinBitCount.Bit8));
			b.Wire(ChipBuilder.Pin(second, d.OutputPins[PortChip.PinData].ID), b.Output("DATA2", PinBitCount.Bit8));
			b.Wire(ChipBuilder.Pin(first, d.OutputPins[PortChip.PinReady].ID), b.Output("READY"));
			b.Wire(ChipBuilder.Pin(first, d.OutputPins[PortChip.PinConnected].ID), b.Output("CONNECTED"));

			ChipDescription tester = b.Build();
			tester.SubChips[0].InternalData = new[] { (uint)port };
			tester.SubChips[1].InternalData = new[] { (uint)port };
			return tester;
		}

		static int FreePort()
		{
			TcpListener listener = new(IPAddress.Loopback, 0);
			listener.Start();
			int free = ((IPEndPoint)listener.LocalEndpoint).Port;
			listener.Stop();
			return free;
		}

		void Connect()
		{
			program = new TcpClient { ReceiveTimeout = 5000 };
			program.Connect(IPAddress.Loopback, port);
			WaitFor("CONNECTED", 1);
		}

		byte[] Receive(int count)
		{
			List<byte> bytes = new();
			while (bytes.Count < count) bytes.Add((byte)program.GetStream().ReadByte());
			return bytes.ToArray();
		}

		// The network takes its time: steps the circuit until an output has a value.
		void WaitFor(string output, uint value) => WaitUntil(() =>
		{
			c.Step();
			return c.Get(output) == value;
		});

		static void WaitUntil(Func<bool> condition)
		{
			DateTime end = DateTime.UtcNow.AddSeconds(5);
			while (!condition())
			{
				if (DateTime.UtcNow > end) Assert.Fail("gave up waiting");
				Thread.Sleep(2);
			}
		}
	}
}
