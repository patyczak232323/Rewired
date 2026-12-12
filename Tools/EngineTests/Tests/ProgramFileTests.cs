using System.IO;
using System.Linq;
using System.Text;
using DLS.Description;
using NUnit.Framework;

namespace DLS.Tests
{
	// Files a ROM can take its contents from.
	public class ProgramFileTests
	{
		static uint[] Hex(string text) => ProgramFile.Read("program.hex", Encoding.UTF8.GetBytes(text));

		[Test]
		public void WordsAreHexadecimal() =>
			CollectionAssert.AreEqual(new uint[] { 0x1805, 0xFFFF, 0, 0xAB, 0x12 }, Hex("1805 ffff\r\n0,0xAB\t0x1_2\n"));

		[Test]
		public void CommentsAndEmptyLinesAreSkipped() =>
			CollectionAssert.AreEqual(new uint[] { 1, 2, 3, 4 }, Hex("; a program\n1 ; one\n\n2 // two\n3 # three\n  4\n"));

		[Test]
		public void BinaryWordsStartWith0b() =>
			CollectionAssert.AreEqual(new uint[] { 5, 0x8000, 0xB2 }, Hex("0b101 0b1000000000000000 0xB2"));

		[Test]
		public void AddressesSkipAhead() =>
			CollectionAssert.AreEqual(new uint[] { 1, 0, 0, 7, 8 }, Hex("1 @3 7 8"));

		[Test]
		public void LogisimFilesAreRead() =>
			CollectionAssert.AreEqual(new uint[] { 0, 0, 0, 0xAB, 1, 1 }, Hex("v2.0 raw\n3*0 ab 2*1\n"));

		[Test]
		public void FileWithAByteOrderMarkIsRead() => CollectionAssert.AreEqual(new uint[] { 0x12 }, Hex("﻿12"));

		[TestCase("1 2\n3 hello", "line 2: hello is not a 16-bit word")]
		[TestCase("12345", "line 1: 12345 is not a 16-bit word")]
		[TestCase("-1", "line 1: -1 is not a 16-bit word")]
		[TestCase("0x", "line 1: 0x is not a 16-bit word")]
		[TestCase("@", "line 1: @ is not a 16-bit word")]
		[TestCase("x*1", "line 1: x*1 is not a 16-bit word")]
		[TestCase("0b11111111111111111", "line 1: 0b11111111111111111 is not a 16-bit word")]
		public void MistakesAreExplained(string text, string message) =>
			Assert.AreEqual(message, Assert.Throws<InvalidDataException>(() => Hex(text)).Message);

		[Test]
		public void TooBigIsRejected()
		{
			Assert.AreEqual(ProgramFile.MaxWords, Hex("65536*1").Length);
			Assert.Throws<InvalidDataException>(() => Hex("65536*1 1"));
			Assert.Throws<InvalidDataException>(() => ProgramFile.Read("a.bin", new byte[ProgramFile.MaxWords * 2 + 1]));
		}

		// Notepad on Windows saves "Unicode" text as UTF-16 with a byte order mark.
		[Test]
		public void Utf16TextIsRead()
		{
			byte[] little = new byte[] { 0xFF, 0xFE }.Concat(Encoding.Unicode.GetBytes("1805 ff\r\n")).ToArray();
			byte[] big = new byte[] { 0xFE, 0xFF }.Concat(Encoding.BigEndianUnicode.GetBytes("1805 ff\r\n")).ToArray();
			CollectionAssert.AreEqual(new uint[] { 0x1805, 0xFF }, ProgramFile.Read("p.txt", little));
			CollectionAssert.AreEqual(new uint[] { 0x1805, 0xFF }, ProgramFile.Read("p.txt", big));
		}

		// What an assembler or an EPROM programmer writes: bytes, two a word, low byte first.
		[Test]
		public void IntelHexIsRead()
		{
			const string file = ":040000000518123499\r\n:02000800FF00F7\r\n:00000001FF\r\n";
			CollectionAssert.AreEqual(new uint[] { 0x1805, 0x3412, 0, 0, 0xFF }, Hex(file));
		}

		[TestCase(":04000000051812349A", "line 1: the checksum is wrong")]
		[TestCase(":050000000518123499", "line 1: not an Intel HEX record")]
		[TestCase(":04000000051812XX99", "line 1: not an Intel HEX record")]
		[TestCase(":0400", "line 1: not an Intel HEX record")]
		public void BrokenIntelHexIsExplained(string text, string message) =>
			Assert.AreEqual(message, Assert.Throws<InvalidDataException>(() => Hex(text)).Message);

		[Test]
		public void BinaryFilesHaveTheLowByteFirst() =>
			CollectionAssert.AreEqual(new uint[] { 0x1805, 0xFF }, ProgramFile.Read("PROGRAM.BIN", new byte[] { 0x05, 0x18, 0xFF }));

		[Test]
		public void SliceGivesOneRomOfALongProgram()
		{
			uint[] words = Enumerable.Range(0, 300).Select(i => (uint)i).ToArray();
			CollectionAssert.AreEqual(words.Take(256), ProgramFile.Slice(words, 0, 256));
			uint[] second = ProgramFile.Slice(words, 256, 256);
			Assert.AreEqual(256, second.Length);
			Assert.AreEqual(299u, second[43]);
			Assert.AreEqual(0u, second[44]);
			Assert.IsTrue(ProgramFile.Slice(words, int.MaxValue - 10, 256).All(w => w == 0));
		}

		[Test]
		public void OnlyProgramFilesAreListed()
		{
			Assert.IsTrue(ProgramFile.IsProgramFile("a.hex"));
			Assert.IsTrue(ProgramFile.IsProgramFile("A.BIN"));
			Assert.IsFalse(ProgramFile.IsProgramFile("a.png"));
			Assert.IsFalse(ProgramFile.IsProgramFile("hex"));
		}

		[Test]
		public void RomFileIsSavedOnlyWhenThereIsOne()
		{
			ChipDescription chip = new ChipBuilder("WithRom").Build();
			chip.SubChips = new[] { new SubChipDescription("ROM", 1, "", default, null), new SubChipDescription("ROM", 2, "", default, null) };
			chip.SubChips[1].RomFile = "game.hex";
			chip.SubChips[1].RomFileStart = 256;

			string json = Serializer.SerializeChipDescription(chip);
			Assert.AreEqual(1, json.Split(new[] { "\"RomFile\"" }, System.StringSplitOptions.None).Length - 1);
			ChipDescription loaded = Serializer.DeserializeChipDescription(json);
			Assert.IsNull(loaded.SubChips[0].RomFile);
			Assert.AreEqual("game.hex", loaded.SubChips[1].RomFile);
			Assert.AreEqual(256, loaded.SubChips[1].RomFileStart);
		}
	}
}
