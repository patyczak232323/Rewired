using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace DLS.Simulation
{
	// Connects PORT chips to programs on the same computer. Each port number in use has a TCP
	// server on 127.0.0.1: bytes a circuit writes go to every program connected to it, bytes the
	// programs send wait in a queue until the circuit reads them. The simulation only touches the
	// queues, so it never waits for the network.
	public static class PortHub
	{
		public const int DefaultPort = 5050;
		public const int MinPort = 1024; // lower numbers belong to the system
		public const int MaxPort = 65535;

		// A program that sends faster than the circuit reads is made to wait (TCP does that once
		// nothing takes its bytes); a program that does not read loses the oldest bytes.
		const int MaxReceivedBytes = 1 << 16;
		const int MaxBytesToSend = 1 << 20;

		// How long to wait before trying again a number another program holds (tests shorten it).
		public static int RetryMilliseconds = 1000;

		public static bool IsValidPort(long port) => port is >= MinPort and <= MaxPort;

#if UNITY_WEBGL && !UNITY_EDITOR
		public static bool Supported => false; // a page cannot listen for connections
#else
		public static bool Supported => true;
#endif

		static readonly object serversLock = new();
		static Dictionary<int, Server> servers = new(); // replaced, never changed, so it can be read without the lock

		// Opens the ports the circuit uses now and closes the others.
		public static void SetPortsInUse(ICollection<int> ports)
		{
			lock (serversLock)
			{
				bool same = servers.Count == ports.Count;
				foreach (int port in ports) same &= servers.ContainsKey(port);
				if (same) return;

				Dictionary<int, Server> next = new();
				foreach (int port in ports) next[port] = servers.TryGetValue(port, out Server open) ? open : new Server(port);
				foreach (KeyValuePair<int, Server> old in servers)
				{
					if (!next.ContainsKey(old.Key)) old.Value.Close();
				}

				servers = next;
			}
		}

		public static void CloseAll() => SetPortsInUse(Array.Empty<int>());

		static Server Find(int port) => servers.TryGetValue(port, out Server server) ? server : null;

		// ---- For the simulation ----

		public static bool IsConnected(int port) => Find(port)?.ConnectionCount > 0;

		// The oldest byte that has arrived, and a ticket for it. Several PORT chips can share a
		// number; the ticket makes sure one byte shown to all of them is taken only once.
		public static bool TryPeek(int port, out byte value, out uint ticket)
		{
			value = 0;
			ticket = 0;
			Server server = Find(port);
			if (server == null) return false;
			ticket = server.TakenCount;
			return server.Received.TryPeek(out value);
		}

		public static bool TryPeek(int port, out byte value) => TryPeek(port, out value, out _);

		// Takes the byte that was shown with this ticket, unless it was taken already.
		public static void TakeReceived(int port, uint ticket) => Find(port)?.TakeReceived(ticket);

		public static void Send(int port, byte value) => Find(port)?.Send(value);

		// ---- For the editor ----

		// One line on how a port is doing.
		public static string Describe(int port)
		{
			if (!Supported) return "not available in the browser";
			Server server = Find(port);
			if (server == null) return "closed";
			if (server.Error != null) return server.Error;
			int count = server.ConnectionCount;
			return count == 0 ? "waiting for a program" : count == 1 ? "1 program connected" : count + " programs connected";
		}

		sealed class Server
		{
			public readonly ConcurrentQueue<byte> Received = new();
			public volatile string Error;

			readonly int port;
			TcpListener listener;
			readonly List<Connection> connections = new();
			volatile int connectionCount;
			volatile bool closed;
			int receivedCount;
			uint takenCount; // bytes taken so far; only the simulation changes it

			public int ConnectionCount => connectionCount;
			public uint TakenCount => takenCount;


			public Server(int port)
			{
				this.port = port;
				if (!Supported) return;
				if (TryListen()) StartThread("Port " + port, AcceptLoop);
				else StartThread("Port " + port, WaitForNumberThenAccept);
			}

			bool TryListen()
			{
				TcpListener next = new(IPAddress.Loopback, port);
				try
				{
					next.Start();
				}
				catch (SocketException)
				{
					Error = "another program uses this number";
					return false;
				}

				lock (connections)
				{
					if (closed)
					{
						next.Stop();
						return false;
					}

					listener = next;
				}

				Error = null;
				return true;
			}

			// The number was taken when the circuit started: keep trying, so the port opens as
			// soon as the other program lets go of it.
			void WaitForNumberThenAccept()
			{
				while (!closed)
				{
					Thread.Sleep(RetryMilliseconds);
					if (closed) return;
					if (TryListen())
					{
						AcceptLoop();
						return;
					}
				}
			}

			void AcceptLoop()
			{
				while (!closed)
				{
					try
					{
						TcpClient client = listener.AcceptTcpClient();
						client.NoDelay = true;
						Connection connection = new(this, client);
						lock (connections)
						{
							if (closed)
							{
								// Closed while this program was connecting.
								client.Close();
								return;
							}

							connections.Add(connection);
							connectionCount = connections.Count;
						}

						connection.Start();
					}
					catch (Exception)
					{
						// The listener was closed, or a program hung up while connecting.
						if (!closed) Thread.Sleep(50);
					}
				}
			}

			public void Send(byte value)
			{
				if (connectionCount == 0) return;
				lock (connections)
				{
					foreach (Connection connection in connections) connection.Send(value);
				}
			}

			public void TakeReceived(uint ticket)
			{
				if (ticket != takenCount) return; // another PORT chip on this number took it
				if (!Received.TryDequeue(out _)) return;
				takenCount++;
				Interlocked.Decrement(ref receivedCount);
			}

			void AddReceived(byte value)
			{
				while (Volatile.Read(ref receivedCount) >= MaxReceivedBytes && !closed) Thread.Sleep(1);
				Interlocked.Increment(ref receivedCount);
				Received.Enqueue(value);
			}

			void Remove(Connection connection)
			{
				lock (connections)
				{
					connections.Remove(connection);
					connectionCount = connections.Count;
				}

				connection.Close();
			}

			public void Close()
			{
				lock (connections)
				{
					closed = true;
					listener?.Stop();
					foreach (Connection connection in connections) connection.Close();
					connections.Clear();
					connectionCount = 0;
				}
			}

			static void StartThread(string name, ThreadStart run) => new Thread(run) { Name = name, IsBackground = true }.Start();

			sealed class Connection
			{
				readonly Server server;
				readonly TcpClient client;
				readonly NetworkStream stream;
				readonly Queue<byte> toSend = new();
				bool closed;

				public Connection(Server server, TcpClient client)
				{
					this.server = server;
					this.client = client;
					stream = client.GetStream();
				}

				public void Start()
				{
					StartThread("Port receive", ReceiveLoop);
					StartThread("Port send", SendLoop);
				}

				void ReceiveLoop()
				{
					byte[] buffer = new byte[4096];
					try
					{
						int count;
						while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
						{
							for (int i = 0; i < count; i++) server.AddReceived(buffer[i]);
						}
					}
					catch (Exception)
					{
						// The program hung up.
					}

					server.Remove(this);
				}

				void SendLoop()
				{
					try
					{
						while (true)
						{
							byte[] bytes;
							lock (toSend)
							{
								while (toSend.Count == 0 && !closed) Monitor.Wait(toSend);
								if (closed) return;
								bytes = toSend.ToArray();
								toSend.Clear();
							}

							stream.Write(bytes, 0, bytes.Length);
						}
					}
					catch (Exception)
					{
						server.Remove(this);
					}
				}

				public void Send(byte value)
				{
					lock (toSend)
					{
						if (toSend.Count >= MaxBytesToSend) toSend.Dequeue();
						toSend.Enqueue(value);
						Monitor.Pulse(toSend);
					}
				}

				public void Close()
				{
					lock (toSend)
					{
						closed = true;
						Monitor.Pulse(toSend);
					}

					client.Close();
				}
			}
		}
	}
}
