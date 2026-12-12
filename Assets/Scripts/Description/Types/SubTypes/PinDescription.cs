using UnityEngine;

namespace DLS.Description
{
	public struct PinDescription
	{
		public string Name;

		// Optional one-line explanation shown under the pin name (hover tooltip, inspector and
		// the pin editor). Null or empty means "nothing to say", which is what projects saved
		// before this field existed load as.
		public string Description;

		public int ID;
		public Vector2 Position;
		public PinBitCount BitCount;
		public PinColour Colour;
		public PinValueDisplayMode ValueDisplayMode;

		public PinDescription(string name, int id, Vector2 position, PinBitCount bitCount, PinColour colour, PinValueDisplayMode valueDisplayMode, string description = null)
		{
			Name = name;
			Description = description;
			ID = id;
			Position = position;
			BitCount = bitCount;
			Colour = colour;
			ValueDisplayMode = valueDisplayMode;
		}

		public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
	}

	public enum PinBitCount
	{
		Bit1 = 1,
		Bit4 = 4,
		Bit8 = 8
	}

	public enum PinColour
	{
		Red,
		Orange,
		Yellow,
		Green,
		Blue,
		Violet,
		Pink,
		White
	}

	public enum PinValueDisplayMode
	{
		Off,
		UnsignedDecimal,
		SignedDecimal,
		HEX
	}
}
