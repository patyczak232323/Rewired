using Newtonsoft.Json;
using UnityEngine;

namespace DLS.Description
{
	public struct SubChipDescription
	{
		public string Name;
		public int ID; // Unique within parent chip. ID > 0
		public string Label;
		public Vector2 Position;
		public OutputPinColourInfo[] OutputPinColourInfo;
		public bool MirrorX;
		public bool MirrorY;

		// Arbitrary data for specific chip types:
		// ROM: stores memory contents
		// BUS: stores id of linked bus pair (origin/terminus), and horizontal flip value (0 = no, 1 = yes)
		// KEY: stores bound key code
		// Otherwise is null
		public uint[] InternalData;

		// ROM: the file in the project's Programs folder its contents come from (null: none), and
		// the word of the file they start at.
		[JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
		public string RomFile;

		[JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
		public int RomFileStart;

		public SubChipDescription(string name, int id, string label, Vector2 position, OutputPinColourInfo[] outputPinColInfo, uint[] internalData = null, bool mirrorX = false, bool mirrorY = false)
		{
			Name = name;
			ID = id;
			Label = label;
			Position = position;
			OutputPinColourInfo = outputPinColInfo;
			InternalData = internalData;
			MirrorX = mirrorX;
			MirrorY = mirrorY;
			RomFile = null;
			RomFileStart = 0;
		}
	}

	public struct OutputPinColourInfo
	{
		public PinColour PinColour;
		public int PinID;

		public OutputPinColourInfo(PinColour pinColour, int pinID)
		{
			PinColour = pinColour;
			PinID = pinID;
		}
	}
}