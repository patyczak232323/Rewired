using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DLS.Description;
using DLS.Game;
using DLS.SaveSystem;
using Newtonsoft.Json;
using Seb.Types;
using Seb.Vis;
using Seb.Vis.UI;
using UnityEngine;

namespace DLS.Graphics
{
	// A small drawing of the circuit a project opens with: its chips, pins and wires, read from
	// the saved files. Reading happens in the background, so the menu never waits for it.
	public class ProjectThumbnail
	{
		const long MaxFileBytes = 4_000_000;
		const int MaxParts = 400;
		const int MaxSegments = 900;

		readonly struct Part
		{
			public readonly Vector2 Centre;
			public readonly Vector2 Size;
			public readonly Color Col;

			public Part(Vector2 centre, Vector2 size, Color col)
			{
				Centre = centre;
				Size = size;
				Col = col;
			}
		}

		// What is needed to draw one chip inside the circuit: everything in its file before the
		// part that lists what it is made of.
		class ChipLook
		{
			public Vector2 Size;
			public Color Col;
			public PinDescription[] Inputs = Array.Empty<PinDescription>();
			public PinDescription[] Outputs = Array.Empty<PinDescription>();
		}

		static readonly Dictionary<string, (DateTime saved, Task<ProjectThumbnail> task)> cache = new();
		static Dictionary<string, ChipLook> builtinLooks;

		static readonly Color inputCol = new(0.95f, 0.36f, 0.38f);
		static readonly Color outputCol = new(0.3f, 0.56f, 1f);

		readonly List<Part> parts = new();
		readonly List<(Vector2 a, Vector2 b)> wires = new();
		readonly List<(Vector2 pos, Color col)> pins = new();
		Vector2 min = Vector2.one * float.MaxValue;
		Vector2 max = Vector2.one * float.MinValue;

		public static void ClearCache() => cache.Clear();

		// The project's drawing, or null while it is being read or if there is nothing to show.
		public static ProjectThumbnail Get(ProjectDescription project)
		{
#if UNITY_WEBGL && !UNITY_EDITOR
			return null; // no background threads in the browser
#else
			if (!cache.TryGetValue(project.ProjectName, out (DateTime saved, Task<ProjectThumbnail> task) entry) || entry.saved != project.LastSaveTime)
			{
				builtinLooks ??= BuiltinChipCreator.CreateAllBuiltinChipDescriptions()
					.ToDictionary(c => c.Name, c => new ChipLook { Size = c.Size, Col = c.Colour, Inputs = c.InputPins, Outputs = c.OutputPins }, ChipDescription.NameComparer);
				string chipsFolder = SavePaths.GetChipsPath(project.ProjectName);
				Dictionary<string, ChipLook> looks = new(builtinLooks, ChipDescription.NameComparer);
				entry = (project.LastSaveTime, Task.Run(() => TryCreate(project, chipsFolder, looks)));
				cache[project.ProjectName] = entry;
			}

			return entry.task.Status == TaskStatus.RanToCompletion ? entry.task.Result : null;
#endif
		}

		static ProjectThumbnail TryCreate(ProjectDescription project, string chipsFolder, Dictionary<string, ChipLook> looks)
		{
			try
			{
				return Create(project, chipsFolder, looks);
			}
			catch (Exception e)
			{
				Debug.Log("No picture of project " + project.ProjectName + ": " + e);
				// A picture is not worth an error: a project that cannot be read says so when it is opened.
				return null;
			}
		}

		static ProjectThumbnail Create(ProjectDescription project, string chipsFolder, Dictionary<string, ChipLook> looks)
		{
			string chipName = project.StartupChipName;
			string[] names = project.AllCustomChipNames ?? Array.Empty<string>();
			if (string.IsNullOrEmpty(chipName) && names.Length > 0) chipName = names[names.Length - 1];
			if (string.IsNullOrEmpty(chipName)) return null;

			FileInfo file = new(SavePaths.CombineContained(chipsFolder, chipName + ".json"));
			if (!file.Exists || file.Length > MaxFileBytes) return null;
			ChipDescription chip = Serializer.DeserializeChipDescription(File.ReadAllText(file.FullName));

			ProjectThumbnail drawing = new();
			drawing.Add(chip, name => Look(name, chipsFolder, looks));
			return drawing.parts.Count + drawing.pins.Count == 0 ? null : drawing;
		}

		void Add(ChipDescription chip, Func<string, ChipLook> look)
		{
			Dictionary<(int owner, int pin), Vector2> pinPositions = new();

			foreach (SubChipDescription sub in (chip.SubChips ?? Array.Empty<SubChipDescription>()).Take(MaxParts))
			{
				ChipLook l = look(sub.Name);
				if (l == null) continue;

				Color col = l.Col.maxColorComponent < 0.16f ? new Color(0.2f, 0.22f, 0.27f) : l.Col;
				parts.Add(new Part(sub.Position, l.Size, new Color(col.r, col.g, col.b, 1)));
				Include(sub.Position - l.Size / 2);
				Include(sub.Position + l.Size / 2);
				AddPins(l.Inputs, sub.MirrorX ? 1 : -1);
				AddPins(l.Outputs, sub.MirrorX ? -1 : 1);

				void AddPins(PinDescription[] list, int side)
				{
					float[] heights = PinHeights(list, l.Size.y);
					for (int i = 0; i < list.Length; i++)
					{
						pinPositions[(sub.ID, list[i].ID)] = sub.Position + new Vector2(side * l.Size.x / 2, sub.MirrorY ? -heights[i] : heights[i]);
					}
				}
			}

			AddDevPins(chip.InputPins, inputCol);
			AddDevPins(chip.OutputPins, outputCol);

			void AddDevPins(PinDescription[] list, Color col)
			{
				foreach (PinDescription pin in list ?? Array.Empty<PinDescription>())
				{
					pins.Add((pin.Position, col));
					pinPositions[(pin.ID, 0)] = pin.Position;
					Include(pin.Position);
				}
			}

			foreach (WireDescription wire in chip.Wires ?? Array.Empty<WireDescription>())
			{
				if (wires.Count >= MaxSegments) break;
				Vector2[] points = wire.Points ?? Array.Empty<Vector2>();
				int last = points.Length - 1;
				bool hasStart = pinPositions.TryGetValue((wire.SourcePinAddress.PinOwnerID, wire.SourcePinAddress.PinID), out Vector2 start);
				bool hasEnd = pinPositions.TryGetValue((wire.TargetPinAddress.PinOwnerID, wire.TargetPinAddress.PinID), out Vector2 end);

				// A wire that starts or ends on another wire has that point saved.
				if (wire.ConnectionType == WireConnectionType.ToWireSource && last >= 1) (hasStart, start) = (true, points[0]);
				if (wire.ConnectionType == WireConnectionType.ToWireTarget && last >= 1) (hasEnd, end) = (true, points[last]);
				if (!hasStart || !hasEnd) continue;

				Vector2 previous = start;
				for (int i = 1; i < last; i++)
				{
					wires.Add((previous, points[i]));
					Include(points[i]);
					previous = points[i];
				}

				wires.Add((previous, end));
			}
		}

		void Include(Vector2 point)
		{
			min = Vector2.Min(min, point);
			max = Vector2.Max(max, point);
		}

		// Heights of pins above the middle of a chip's side, the way SubChipInstance lays them out.
		static float[] PinHeights(PinDescription[] list, float chipHeight)
		{
			if (list.Length <= 1) return new float[list.Length];
			(float height, float[] pinGridY) = SubChipInstance.CalculateDefaultPinLayout(list.Select(p => p.BitCount).ToArray());
			float spacing = Mathf.Max(0, chipHeight - height) / (list.Length - 1);
			for (int i = 0; i < pinGridY.Length; i++) pinGridY[i] = chipHeight / 2 + pinGridY[i] * DrawSettings.GridSize - spacing * i;
			return pinGridY;
		}

		static ChipLook Look(string chipName, string chipsFolder, Dictionary<string, ChipLook> looks)
		{
			if (looks.TryGetValue(chipName, out ChipLook known)) return known;

			ChipLook look = null;
			string path = SavePaths.CombineContained(chipsFolder, chipName + ".json");
			if (File.Exists(path)) look = ReadLook(path);
			looks[chipName] = look;
			return look;
		}

		// Reads only the start of a chip's file, up to the list of its parts.
		static ChipLook ReadLook(string path)
		{
			ChipLook look = new() { Size = Vector2.one, Col = new Color(0.5f, 0.5f, 0.5f) };
			using StreamReader file = new(path);
			using JsonTextReader reader = new(file);
			JsonSerializer serializer = JsonSerializer.CreateDefault();

			while (reader.Read())
			{
				if (reader.TokenType != JsonToken.PropertyName || reader.Depth != 1) continue;
				string name = (string)reader.Value;
				if (name == nameof(ChipDescription.SubChips)) break;
				reader.Read();

				switch (name)
				{
					case nameof(ChipDescription.Size): look.Size = serializer.Deserialize<Vector2>(reader); break;
					case nameof(ChipDescription.Colour): look.Col = serializer.Deserialize<Color>(reader); break;
					case nameof(ChipDescription.InputPins): look.Inputs = serializer.Deserialize<PinDescription[]>(reader); break;
					case nameof(ChipDescription.OutputPins): look.Outputs = serializer.Deserialize<PinDescription[]>(reader); break;
					default: reader.Skip(); break;
				}
			}

			return look;
		}

		// Draws the circuit centred in an area, as large as fits.
		public void Draw(Bounds2D area, Color wireCol)
		{
			Vector2 size = Vector2.Max(max - min, Vector2.one * 0.5f);
			float scale = Mathf.Min(area.Width / size.x, area.Height / size.y);
			scale = Mathf.Min(scale, 2.2f); // a chip or two would otherwise fill the whole card
			Vector2 middle = (min + max) / 2;
			Vector2 Place(Vector2 p) => area.Centre + (p - middle) * scale;

			float thickness = Mathf.Clamp(scale * 0.06f, 0.05f, 0.11f);
			foreach ((Vector2 a, Vector2 b) in wires) UI.DrawLine(Place(a), Place(b), thickness, wireCol);
			foreach (Part part in parts)
			{
				Vector2 partSize = Vector2.Max(part.Size * scale, Vector2.one * 0.22f);
				UI.DrawRoundedPanel(Place(part.Centre), partSize, part.Col, Anchor.Centre, Mathf.Min(0.18f, partSize.y * 0.2f));
			}

			foreach ((Vector2 pos, Color col) in pins) UI.DrawCircle(Place(pos), Mathf.Clamp(scale * 0.14f, 0.13f, 0.3f), col);
		}
	}
}
