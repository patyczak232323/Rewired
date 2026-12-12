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
	//
	// Intel HEX (a .hex file whose lines start with ':', as assemblers and EPROM programmers
	// write it): its bytes are taken as in a .bin file, two a word, the low byte first.
	// Text saved as UTF-16 (Notepad's "Unicode") is read too.
	public static class ProgramFile
	{
		public const int MaxWords = 1 << 16;

		static readonly string[] extensions = { ".hex", ".bin", ".txt" };
		static readonly char[] separators = { ' ', '\t', ',', '\r' };

		public static bool IsProgramFile(string fileName) => Array.IndexOf(extensions, Path.GetExtension(fileName).ToLowerInvariant()) >= 0;

		// Throws InvalidDataException, with a message for the user, if the file makes no sense.
		public static uint[] Read(string fileName, byte[] contents)
		{
			if (Path.GetExtension(fileName).ToLowerInvariant() == ".bin") return ReadBinary(contents);
			string text = Decode(contents);
			return IsIntelHex(text) ? ReadIntelHex(text) : ReadText(text);
		}

		static string Decode(byte[] contents)
		{
			if (contents.Length >= 2 && contents[0] == 0xFF && contents[1] == 0xFE) return Encoding.Unicode.GetString(contents, 2, contents.Length - 2);
			if (contents.Length >= 2 && contents[0] == 0xFE && contents[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(contents, 2, contents.Length - 2);
			return Encoding.UTF8.GetString(contents);
		}

		static bool IsIntelHex(string text)
		{
			foreach (string line in text.Split('\n'))
			{
				string trimmed = line.Trim().TrimStart('\uFEFF');
				if (trimmed.Length > 0) return trimmed[0] == ':';
			}

			return false;
		}

		// Records ":LLAAAATT<data>CC": data (00), end of file (01), and the upper address bits
		// (02 segment, 04 linear); start addresses (03, 05) mean nothing to a ROM.
		static uint[] ReadIntelHex(string text)
		{
			List<byte> bytes = new();
			string[] lines = text.Split('\n');
			int upper = 0;
			for (int i = 0; i < lines.Length; i++)
			{
				string line = lines[i].Trim().TrimStart('\uFEFF');
				if (line.Length == 0) continue;
				if (line[0] != ':' || line.Length < 11 || line.Length % 2 == 0) throw NotARecord(i);

				byte[] record = new byte[(line.Length - 1) / 2];
				for (int k = 0; k < record.Length; k++)
				{
					if (!byte.TryParse(line.Substring(1 + k * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out record[k])) throw NotARecord(i);
				}

				int count = record[0];
				if (record.Length != count + 5) throw NotARecord(i);
				byte sum = 0;
				foreach (byte b in record) sum += b;
				if (sum != 0) throw new InvalidDataException($"line {i + 1}: the checksum is wrong");

				int address = upper + (record[1] << 8 | record[2]);
				switch (record[3])
				{
					case 0x00:
						if ((address + count + 1) / 2 > MaxWords) throw new InvalidDataException("the file is too big");
						while (bytes.Count < address + count) bytes.Add(0);
						for (int k = 0; k < count; k++) bytes[address + k] = record[4 + k];
						break;
					case 0x01:
						return ReadBinary(bytes.ToArray());
					case 0x02:
						upper = (record[4] << 8 | record[5]) << 4;
						break;
					case 0x04:
						upper = (record[4] << 8 | record[5]) << 16;
						break;
				}
			}

			return ReadBinary(bytes.ToArray());
		}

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

		static InvalidDataException NotARecord(int line) => new($"line {line + 1}: not an Intel HEX record");

		static InvalidDataException Bad(string token, int line) => new($"line {line + 1}: {token} is not a 16-bit word");
	}
}
