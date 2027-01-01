using CodeImp.DoomBuilder.ZDoom.Scripting;

namespace Builder.Tests
{
	public class AcsObjectReaderTests
	{
		// ZDoom acc: script 1 (void), script 7 OPEN, script "NamedOne" (int a, int b), script "NamedTwo" ENTER
		internal const string ZDOOM_ACC =
			"41435300 6c000000 01010101 01000000 01000000 53505452 20000000 01000000" +
			"08000000 07000100 09000000 ffff0002 0a000000 feff0400 0b000000 534e414d" +
			"20000000 02000000 0c000000 15000000 4e616d65 644f6e65 004e616d 65645477" +
			"6f000000 14000000 41435365 02000000 01000000 0c000000 00000000 07000000" +
			"10000000 00000000 00000000";

		// Hexen acc -h, script 1 (void), script 7 OPEN, script 12 (int a)
		private const string HEXEN_ACS0 =
			"41435300 14000000 01000000 01000000 01000000 03000000 01000000 08000000" +
			"00000000 ef030000 0c000000 00000000 0c000000 10000000 01000000 00000000";

		// Hexen acc without -h, same source
		private const string HEXEN_ACSE =
			"41435300 40000000 01010100 01000000 01000000 01000000 53505452 18000000" +
			"01000000 08000000 07000100 09000000 0c000001 0a000000 18000000 41435365" +
			"03000000 01000000 0c000000 00000000 07000000 10000000 00000000 0c000000" +
			"14000000 01000000 00000000";

		// Offsets into ZDOOM_ACC
		private const int SNAM_SIZE = 0x40;
		private const int SNAM_COUNT = 0x44;

		internal static byte[] Bytes(string hex)
		{
			hex = hex.Replace(" ", "");
			byte[] data = new byte[hex.Length / 2];
			for(int i = 0; i < data.Length; i++) data[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
			return data;
		}

		private static byte[] Patch(byte[] data, int offset, int value)
		{
			byte[] copy = (byte[])data.Clone();
			BitConverter.GetBytes(value).CopyTo(copy, offset);
			return copy;
		}

		private static string Numbers(AcsObjectScripts r) { return string.Join(",", r.Numbered.Select(x => x.Index.ToString()).ToArray()); }
		private static string Names(AcsObjectScripts r) { return string.Join(",", r.Named.Select(x => x.Name).ToArray()); }

		// A bare ACSE object with 12-byte SPTR entries: script 3, script "Bare" (SNAM index 0), then 2 stray bytes
		private static byte[] BareAcse()
		{
			List<byte> b = new List<byte>();
			b.AddRange(new byte[] { (byte)'A', (byte)'C', (byte)'S', (byte)'E' });
			b.AddRange(BitConverter.GetBytes(8));
			b.AddRange(new byte[] { (byte)'S', (byte)'P', (byte)'T', (byte)'R' });
			b.AddRange(BitConverter.GetBytes(26));
			b.AddRange(new byte[] { 3, 0, 0, 0 }); b.AddRange(BitConverter.GetBytes(64)); b.AddRange(BitConverter.GetBytes(0));
			b.AddRange(new byte[] { 0xff, 0xff, 0, 0 }); b.AddRange(BitConverter.GetBytes(64)); b.AddRange(BitConverter.GetBytes(1));
			b.AddRange(new byte[] { 0, 0 });
			b.AddRange(new byte[] { (byte)'S', (byte)'N', (byte)'A', (byte)'M' });
			b.AddRange(BitConverter.GetBytes(13));
			b.AddRange(BitConverter.GetBytes(1)); b.AddRange(BitConverter.GetBytes(8));
			b.AddRange(new byte[] { (byte)'B', (byte)'a', (byte)'r', (byte)'e', 0 });
			return b.ToArray();
		}

		[Fact]
		public void ZDoomAccObjectGivesNumbersAndSnamNames()
		{
			AcsObjectScripts r = AcsObjectReader.Read(Bytes(ZDOOM_ACC));
			Assert.Equal("ACSe", r.Format);
			Assert.Equal("1,7", Numbers(r));
			Assert.Equal("NamedOne,NamedTwo", Names(r));
			Assert.Equal("Script 7", r.Numbered[1].Name);
			Assert.Equal(int.MinValue, r.Named[0].Index);
			Assert.Equal(0, r.Named[0].GetArgumentsDescriptions(80).Skip(2).Count(x => x.Length > 0));
		}

		[Fact]
		public void HexenObjectDecodesNumberModuloThousand()
		{
			AcsObjectScripts r = AcsObjectReader.Read(Bytes(HEXEN_ACS0));
			Assert.Equal("ACS0", r.Format);
			Assert.Equal("1,7,12", Numbers(r));
			Assert.Empty(r.Named);

			// An OPEN script is stored as 1007; 2005 is a type-2 script 5
			Assert.Equal("1,5,12", Numbers(AcsObjectReader.Read(Patch(Bytes(HEXEN_ACS0), 0x24, 2005))));
		}

		[Fact]
		public void HexenEnhancedObjectWithoutSnamGivesNumbersOnly()
		{
			AcsObjectScripts r = AcsObjectReader.Read(Bytes(HEXEN_ACSE));
			Assert.Equal("ACSe", r.Format);
			Assert.Equal("1,7,12", Numbers(r));
			Assert.Empty(r.Named);
		}

		[Fact]
		public void BareObjectReadsTwelveByteEntriesAndIgnoresAPartialOne()
		{
			AcsObjectScripts r = AcsObjectReader.Read(BareAcse());
			Assert.Equal("bare ACSE", r.Format);
			Assert.Equal("3", Numbers(r));
			Assert.Equal("Bare", Names(r));
		}

		[Fact]
		public void NonObjectsGiveNull()
		{
			Assert.Null(AcsObjectReader.Read(null));
			Assert.Null(AcsObjectReader.Read(new byte[0]));
			Assert.Null(AcsObjectReader.Read(Bytes("41435300 1400")));
			Assert.Null(AcsObjectReader.Read(Bytes("50574144 00000000 0c000000")));
			Assert.Null(AcsObjectReader.Read(Bytes("41435358 08000000 00000000")));
			Assert.Null(AcsObjectReader.Read(Patch(Bytes(HEXEN_ACS0), 4, 1000)));
			Assert.Null(AcsObjectReader.Read(Patch(Bytes(HEXEN_ACS0), 4, -8)));
			Assert.Null(AcsObjectReader.Read(Patch(BareAcse(), 4, 4000)));
		}

		[Fact]
		public void ChunkOverrunningTheEndStopsTheWalkButKeepsWhatWasRead()
		{
			AcsObjectScripts r = AcsObjectReader.Read(Patch(Bytes(ZDOOM_ACC), SNAM_SIZE, 0x7ffffff0));
			Assert.NotNull(r);
			Assert.Equal("1,7", Numbers(r));
			Assert.Empty(r.Named);
			Assert.False(r.Complete);
		}

		// Only an intact object can unlock the SCRIPTS tab by holding no scripts
		[Fact]
		public void CompleteOnlyWhenNothingWasSkipped()
		{
			Assert.True(AcsObjectReader.Read(Bytes(ZDOOM_ACC)).Complete);
			Assert.True(AcsObjectReader.Read(Bytes(HEXEN_ACS0)).Complete);
			Assert.False(AcsObjectReader.Read(Patch(Bytes(ZDOOM_ACC), SNAM_COUNT, 1)).Complete);
			Assert.False(AcsObjectReader.Read(Patch(Bytes(HEXEN_ACS0), 0x14, 4)).Complete); // Directory count past the data
		}

		[Fact]
		public void SnamIndexOutOfRangeSkipsOnlyThatScript()
		{
			AcsObjectScripts r = AcsObjectReader.Read(Patch(Bytes(ZDOOM_ACC), SNAM_COUNT, 1));
			Assert.Equal("1,7", Numbers(r));
			Assert.Equal("NamedOne", Names(r));
		}

		[Fact]
		public void NegativeOrHugeCountsSkipEntriesWithoutThrowing()
		{
			AcsObjectScripts r = AcsObjectReader.Read(Patch(Bytes(ZDOOM_ACC), SNAM_COUNT, -1));
			Assert.Equal("1,7", Numbers(r));
			Assert.Empty(r.Named);

			// Count far past the chunk: only the offsets inside it are read, the rest aren't names
			r = AcsObjectReader.Read(Patch(Bytes(ZDOOM_ACC), SNAM_COUNT, int.MaxValue));
			Assert.Equal("1,7", Numbers(r));

			Assert.Empty(AcsObjectReader.Read(Patch(Bytes(HEXEN_ACS0), 0x14, -1)).Numbered);
			Assert.Equal("1,7,12", Numbers(AcsObjectReader.Read(Patch(Bytes(HEXEN_ACS0), 0x14, int.MaxValue))));
		}

		[Fact]
		public void BadSnamOffsetOrMissingNulSkipsTheName()
		{
			// NamedTwo's offset points past the body; NamedOne's name stays
			AcsObjectScripts r = AcsObjectReader.Read(Patch(Bytes(ZDOOM_ACC), SNAM_COUNT + 8, 0x1000));
			Assert.Equal("NamedOne", Names(r));

			// The body ends inside NamedTwo's text, so it has no NUL
			r = AcsObjectReader.Read(Patch(Bytes(ZDOOM_ACC), SNAM_SIZE, 0x1c));
			Assert.Equal("NamedOne", Names(r));
		}

		// ZDoom acc: `#library "testlib"`, script "LibOne" (void), script 3 (void)
		internal const string ACC_LIBRARY =
			"41435300 50000000 01010000 01000000 53505452 10000000 ffff0000 08000000" +
			"03000000 09000000 534e414d 10000000 01000000 08000000 4c69624f 6e650000" +
			"414c4942 00000000 10000000 41435365 00000000 00000000";

		// ZDoom acc: `#import "testlib.acs"`, script 1 (void)
		internal const string ACC_IMPORTER =
			"41435300 38000000 01000000 01000000 53505452 08000000 01000000 08000000" +
			"4c4f4144 08000000 74657374 6c696200 10000000 41435365 01000000 01000000" +
			"0c000000 00000000 00000000";

		// A bare ACSE object holding only the given chunk
		internal static byte[] BareWithChunk(string tag, byte[] body)
		{
			List<byte> b = new List<byte>();
			b.AddRange(new byte[] { (byte)'A', (byte)'C', (byte)'S', (byte)'E' });
			b.AddRange(BitConverter.GetBytes(8));
			b.AddRange(tag.Select(c => (byte)c));
			b.AddRange(BitConverter.GetBytes(body.Length));
			b.AddRange(body);
			return b.ToArray();
		}

		[Fact]
		public void CompiledImportListsTheLibraryName()
		{
			AcsObjectScripts r = AcsObjectReader.Read(Bytes(ACC_IMPORTER));
			Assert.Equal("1", Numbers(r));
			Assert.Equal("testlib", string.Join(",", r.Libraries.ToArray()));
			Assert.False(r.Numbered[0].IsInclude);
			Assert.Empty(AcsObjectReader.Read(Bytes(ACC_LIBRARY)).Libraries);
		}

		[Fact]
		public void LibraryScriptsAreMarkedIncluded()
		{
			AcsObjectScripts r = AcsObjectReader.Read(Bytes(ACC_LIBRARY), true);
			Assert.Equal("LibOne", Names(r));
			Assert.Equal("3", Numbers(r));
			Assert.True(r.Named[0].IsInclude);
			Assert.True(r.Numbered[0].IsInclude);
			Assert.False(AcsObjectReader.Read(Bytes(ACC_LIBRARY)).Named[0].IsInclude);
			Assert.True(AcsObjectReader.Read(Bytes(HEXEN_ACS0), true).Numbered[0].IsInclude);
		}

		[Fact]
		public void LoadChunkSkipsEmptyNamesAndKeepsAnUnterminatedLastOne()
		{
			// No SPTR: a library with no scripts can still import others
			byte[] body = System.Text.Encoding.ASCII.GetBytes("one\0\0two\0last");
			AcsObjectScripts r = AcsObjectReader.Read(BareWithChunk("LOAD", body));
			Assert.Equal("one,two,last", string.Join(",", r.Libraries.ToArray()));
			Assert.Empty(r.Named);
			Assert.Empty(r.Numbered);

			Assert.Empty(AcsObjectReader.Read(BareWithChunk("LOAD", new byte[0])).Libraries);
			Assert.Empty(AcsObjectReader.Read(Bytes(HEXEN_ACS0)).Libraries);
		}
	}
}
