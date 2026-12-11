using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DLS.Description
{
	// Reads the contents of a ROM from a file: 16-bit words, in one of two forms.
	//
	// Text (.hex, .txt): words in hexadecimal between spaces, commas or line ends. 0x may stand
	// before a word, 0b makes it binary, and ; # or // starts a comment. @100 continues at word 100
	// (hexadecimal), as in Verilog, and 16*0 is sixteen zeros, as in Logisim.
	//
	// Binary (.bin): two bytes a word, the low byte first.
	public static class ProgramFile
	{
		public const int MaxWords = 1 << 16;

		static readonly string[] extensions = { ".hex", ".bin", ".txt" };
		static readonly char[] separators = { ' ', '\t', ',', '\r' };

		public static bool IsProgramFile(string fileName) => Array.IndexOf(extensions, Path.GetExtension(fileName).ToLowerInvariant()) >= 0;

		// Throws InvalidDataException, with a message for the user, if the file makes no sense.
		public static uint[] Read(string fileName, byte[] contents) =>
			Path.GetExtension(fileName).ToLowerInvariant() == ".bin" ? ReadBinary(contents) : ReadText(Encoding.UTF8.GetString(contents));

		// The part of a program that a ROM holds; words past its end are 0.
		public static uint[] Slice(uint[] words, int start, int length)
		{
			uint[] slice = new uint[length];
			for (int i = 0; i < length; i++)
			{
				int index = start + i;
				if (index >= 0 && index < words.Length) slice[i] = words[index];
			}

			return slice;
		}

		static uint[] ReadBinary(byte[] contents)
		{
			int count = (contents.Length + 1) / 2;
			if (count > MaxWords) throw new InvalidDataException("the file is too big");

			uint[] words = new uint[count];
			for (int i = 0; i < contents.Length; i++) words[i / 2] |= (uint)contents[i] << (i % 2 * 8);
			return words;
		}

		static uint[] ReadText(string text)
		{
			List<uint> words = new();
			int address = 0;
			if (text.StartsWith("\uFEFF", StringComparison.Ordinal)) text = text.Substring(1); // a byte order mark
			string[] lines = text.Split('\n');

			for (int i = 0; i < lines.Length; i++)
			{
				string line = StripComment(lines[i]);
				// Logisim starts its files with the version of the format.
				if (line.StartsWith("v2.0", StringComparison.OrdinalIgnoreCase) || line.StartsWith("v3.0", StringComparison.OrdinalIgnoreCase)) continue;

				foreach (string token in line.Split(separators, StringSplitOptions.RemoveEmptyEntries))
				{
					if (token[0] == '@')
					{
						address = (int)ParseWord(token.Substring(1), token, i);
						continue;
					}

					int star = token.IndexOf('*');
					int repeat = 1;
					if (star >= 0 && (!int.TryParse(token.Substring(0, star), NumberStyles.None, CultureInfo.InvariantCulture, out repeat) || repeat > MaxWords)) throw Bad(token, i);

					uint word = ParseWord(token.Substring(star + 1), token, i);
					if (address + repeat > MaxWords) throw new InvalidDataException("the file is too big");
					while (words.Count < address + repeat) words.Add(0);
					for (int k = 0; k < repeat; k++) words[address++] = word;
				}
			}

			return words.ToArray();
		}

		static string StripComment(string line)
		{
			int end = line.Length;
			foreach (string mark in new[] { ";", "#", "//" })
			{
				int at = line.IndexOf(mark, StringComparison.Ordinal);
				if (at >= 0 && at < end) end = at;
			}

			return line.Substring(0, end).Trim();
		}

		static uint ParseWord(string digits, string token, int line)
		{
			digits = digits.Replace("_", string.Empty);
			bool binary = digits.StartsWith("0b", StringComparison.OrdinalIgnoreCase) && digits.Length > 2 && IsBinary(digits.Substring(2));
			if (binary || digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) digits = digits.Substring(2);

			uint value = 0;
			if (binary)
			{
				if (digits.Length > 16) throw Bad(token, line);
				foreach (char c in digits) value = value * 2 + (uint)(c - '0');
				return value;
			}

			if (!uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value) || value > 0xFFFF) throw Bad(token, line);
			return value;
		}

		static bool IsBinary(string digits)
		{
			foreach (char c in digits)
			{
				if (c is not ('0' or '1')) return false;
			}

			return true;
		}

		static InvalidDataException Bad(string token, int line) => new($"line {line + 1}: {token} is not a 16-bit word");
	}
}
