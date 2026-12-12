namespace DLS.Simulation
{
	// What a PORT chip does on a simulation step (PortHub does the talking to programs).
	//
	// DATA shows the oldest byte that has arrived and READY says whether there is one. On a rising
	// edge of CLOCK, WRITE sends the byte on SEND, and READ takes the byte on DATA, so the next one
	// shows. CONNECTED says whether any program is connected.
	public static class PortChip
	{
		// Input pins, by index.
		public const int PinSend = 0;
		public const int PinWrite = 1;
		public const int PinRead = 2;
		public const int PinClock = 3;

		// Output pins, by index.
		public const int PinData = 0;
		public const int PinReady = 1;
		public const int PinConnected = 2;

		// Internal state.
		public const int PortIndex = 0;
		public const int ClockIndex = 1;
		public const int ShownTicketIndex = 2; // which arrived byte DATA shows (see PortHub.TryPeek)
		public const int StateLength = 3;

		public static int Port(SimChip chip) => (int)chip.InternalState[PortIndex];

		public static void Outputs(SimChip chip, out uint data, out uint ready, out uint connected)
		{
			int port = Port(chip);
			bool hasByte = PortHub.TryPeek(port, out byte value, out uint ticket);
			chip.InternalState[ShownTicketIndex] = ticket;
			data = value;
			ready = hasByte ? PinState.LogicHigh : PinState.LogicLow;
			connected = PortHub.IsConnected(port) ? PinState.LogicHigh : PinState.LogicLow;
		}

		public static void Advance(SimChip chip)
		{
			bool clockHigh = PinState.FirstBitHigh(chip.InputPins[PinClock].State);
			bool isRisingEdge = clockHigh && chip.InternalState[ClockIndex] == 0;
			chip.InternalState[ClockIndex] = clockHigh ? 1u : 0;
			if (!isRisingEdge) return;

			int port = Port(chip);
			if (PinState.FirstBitHigh(chip.InputPins[PinWrite].State)) PortHub.Send(port, (byte)PinState.GetBitStates(chip.InputPins[PinSend].State));
			// Only a byte the circuit has been shown is taken, never one that arrived during this step.
			if (PinState.FirstBitHigh(chip.InputPins[PinRead].State) && PinState.FirstBitHigh(chip.OutputPins[PinReady].State)) PortHub.TakeReceived(port, chip.InternalState[ShownTicketIndex]);
		}
	}
}
