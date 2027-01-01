using CodeImp.DoomBuilder.GZBuilder.Data;
using CodeImp.DoomBuilder.ZDoom.Scripting;

namespace Builder.Tests
{
	public class AcsLibrariesTests
	{
		private static string Join(IEnumerable<string> items) { return string.Join(",", items.ToArray()); }

		// A library object: named scripts, numbered scripts and its own LOAD names
		internal static byte[] Library(string[] named, int[] numbered, params string[] imports)
		{
			List<byte> chunks = new List<byte>();
			if(named.Length + numbered.Length > 0)
			{
				List<byte> sptr = new List<byte>();
				for(int i = 0; i < named.Length; i++) { sptr.AddRange(BitConverter.GetBytes((short)(-1 - i))); sptr.AddRange(new byte[10]); }
				foreach(int n in numbered) { sptr.AddRange(BitConverter.GetBytes((short)n)); sptr.AddRange(new byte[10]); }
				Chunk(chunks, "SPTR", sptr.ToArray());

				List<byte> snam = new List<byte>(BitConverter.GetBytes(named.Length));
				List<byte> text = new List<byte>();
				foreach(string name in named)
				{
					snam.AddRange(BitConverter.GetBytes(4 + 4 * named.Length + text.Count));
					text.AddRange(System.Text.Encoding.ASCII.GetBytes(name + "\0"));
				}
				snam.AddRange(text);
				Chunk(chunks, "SNAM", snam.ToArray());
			}
			if(imports.Length > 0) Chunk(chunks, "LOAD", System.Text.Encoding.ASCII.GetBytes(string.Join("\0", imports) + "\0"));

			List<byte> b = new List<byte> { (byte)'A', (byte)'C', (byte)'S', (byte)'E' };
			b.AddRange(BitConverter.GetBytes(8));
			b.AddRange(chunks);
			return b.ToArray();
		}

		private static void Chunk(List<byte> b, string tag, byte[] body)
		{
			b.AddRange(tag.Select(c => (byte)c));
			b.AddRange(BitConverter.GetBytes(body.Length));
			b.AddRange(body);
		}

		private static AcsObjectScripts Collect(Dictionary<string, byte[]> wad, string[] imports, string[] loadacs,
			List<string> missing, List<string> loaded, List<string> asked = null)
		{
			return AcsLibraries.Collect(imports, loadacs, lump => {
				if(asked != null) asked.Add(lump);
				return wad.ContainsKey(lump) ? wad[lump] : null;
			}, missing, loaded);
		}

		[Fact]
		public void ParseLoadAcsReadsNamesCommentsAndQuotes()
		{
			Assert.Equal("osacs,two,three", Join(AcsLibraries.ParseLoadAcs("osacs two\r\n\tthree\n")));
			Assert.Equal("a,b,c", Join(AcsLibraries.ParseLoadAcs("a // b0 b1\n/* x\ny */ b/* z */c")));
			Assert.Equal("with space,d", Join(AcsLibraries.ParseLoadAcs("\"with space\" d")));
			Assert.Empty(AcsLibraries.ParseLoadAcs(""));
			Assert.Empty(AcsLibraries.ParseLoadAcs(null));
			Assert.Empty(AcsLibraries.ParseLoadAcs("// only a comment\n/* unterminated"));
			Assert.Equal("mylib,next,x", Join(AcsLibraries.ParseLoadAcs("mylib; note\nnext ; more\n\"x\";")));
		}

		[Fact]
		public void LumpNameUppercasesAndCutsAsTheEngineLookup()
		{
			Assert.Equal("OSACS", AcsLibraries.LumpName("osacs"));
			Assert.Equal("ABCDEFGH", AcsLibraries.LumpName("abcdefghij"));
			Assert.Equal("A.O", AcsLibraries.LumpName("a.o"));
			Assert.Null(AcsLibraries.LumpName("acs/xyzw.o"));
			Assert.Null(AcsLibraries.LumpName("long.name.o"));
			Assert.Null(AcsLibraries.LumpName(""));
		}

		[Fact]
		public void FileShortNameAlwaysCutsToEight()
		{
			Assert.Equal("OSACS", AcsLibraries.FileShortName("acs/osacs.o"));
			Assert.Equal("MY.LIBRA", AcsLibraries.FileShortName("acs/sub/my.library.o"));
			Assert.Equal("LONGLIBR", AcsLibraries.FileShortName("acs/longlibraryname.o"));
		}

		[Fact]
		public void CollectFollowsEngineOrderDepthFirst()
		{
			Dictionary<string, byte[]> wad = new Dictionary<string, byte[]>
			{
				{ "IMP", Library(new[] { "Imp" }, new int[0], "DEEP") },
				{ "DEEP", Library(new[] { "Deep" }, new int[0]) },
				{ "AUTO", Library(new[] { "Auto" }, new[] { 5 }) },
			};
			List<string> missing = new List<string>(), loaded = new List<string>(), asked = new List<string>();
			AcsObjectScripts r = Collect(wad, new[] { "imp" }, new[] { "auto" }, missing, loaded, asked);
			Assert.Equal("IMP,DEEP,AUTO", Join(asked));
			Assert.Equal("Imp,Deep,Auto", Join(r.Named.Select(x => x.Name)));
			Assert.Equal("5", Join(r.Numbered.Select(x => x.Index.ToString())));
			Assert.True(r.Named.All(x => x.IsInclude));
			Assert.Equal("imp (1 named, 0 numbered),DEEP (1 named, 0 numbered),auto (1 named, 1 numbered)", Join(loaded));
			Assert.Empty(missing);
		}

		[Fact]
		public void CollectReadsEachModuleOnceAndReportsMissingOnce()
		{
			Dictionary<string, byte[]> wad = new Dictionary<string, byte[]>
			{
				{ "A", Library(new[] { "FromA" }, new int[0], "B", "GONE") },
				{ "B", Library(new[] { "FromB" }, new int[0], "A", "GONE") },
				{ "JUNK", new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 } },
			};
			List<string> missing = new List<string>(), loaded = new List<string>(), asked = new List<string>();
			AcsObjectScripts r = Collect(wad, new[] { "A" }, new[] { "a", "B", "junk", "gone" }, missing, loaded, asked);
			Assert.Equal("A,B,GONE,JUNK", Join(asked));
			Assert.Equal("FromA,FromB", Join(r.Named.Select(x => x.Name)));
			Assert.Equal("GONE", Join(missing));
			Assert.Equal("A (1 named, 0 numbered),B (1 named, 0 numbered),junk (0 named, 0 numbered)", Join(loaded));
		}

		[Fact]
		public void ThrowingResolveIsReportedAndTheWalkGoesOn()
		{
			byte[] good = Library(new[] { "Good" }, new int[0]);
			List<string> missing = new List<string>(), loaded = new List<string>();
			AcsObjectScripts r = AcsLibraries.Collect(new string[0], new[] { "bad", "good" }, lump => {
				if(lump == "BAD") throw new IOException("reader is suspended");
				return good;
			}, missing, loaded);
			Assert.Equal("bad (error: reader is suspended)", Join(missing));
			Assert.Equal("Good", Join(r.Named.Select(x => x.Name)));
		}

		[Fact]
		public void RealAccLibraryResolvesThroughTheImporter()
		{
			byte[] importer = AcsObjectReaderTests.Bytes(AcsObjectReaderTests.ACC_IMPORTER);
			Dictionary<string, byte[]> wad = new Dictionary<string, byte[]> { { "TESTLIB", AcsObjectReaderTests.Bytes(AcsObjectReaderTests.ACC_LIBRARY) } };
			List<string> missing = new List<string>(), loaded = new List<string>();
			AcsObjectScripts r = Collect(wad, AcsObjectReader.Read(importer).Libraries.ToArray(), new string[0], missing, loaded);
			Assert.Equal("LibOne", Join(r.Named.Select(x => x.Name)));
			Assert.Equal("3", Join(r.Numbered.Select(x => x.Index.ToString())));
			Assert.Empty(missing);
		}

		private static ScriptItem Own(string name, bool skip = false) { return new ScriptItem(name, new List<string>(), 0, false, skip); }
		private static ScriptItem OwnNumber(int n) { return new ScriptItem(n, "Script " + n, new List<string>(), 0, false, false, false); }

		[Fact]
		public void MergeKeepsOwnAndEarlierScriptsFirst()
		{
			AcsObjectScripts first = AcsObjectReader.Read(Library(new[] { "OPENDOOR", "LibOnly", "Shared" }, new[] { 1, 9 }), true);
			AcsObjectScripts second = AcsObjectReader.Read(Library(new[] { "shared", "Later" }, new[] { 9, 10 }), true);

			// A source #import item: an include with argument names
			ScriptItem imported = new ScriptItem("FromSource", new List<string> { "int a" }, 0, true, false);
			AcsObjectScripts objectcopy = AcsObjectReader.Read(Library(new[] { "fromsource" }, new int[0]), true);

			List<ScriptItem> named = new List<ScriptItem> { Own("OpenDoor"), Own("Hidden", true), imported };
			List<ScriptItem> numbered = new List<ScriptItem> { OwnNumber(1) };
			AcsObjectScripts withhidden = AcsObjectReader.Read(Library(new[] { "hidden" }, new int[0]), true);

			AcsLibraries.Merge(named, numbered, objectcopy);
			AcsLibraries.Merge(named, numbered, withhidden);
			AcsLibraries.Merge(named, numbered, first);
			AcsLibraries.Merge(named, numbered, second);

			Assert.Equal("OpenDoor,Hidden,FromSource,LibOnly,Shared,Later", Join(named.Select(x => x.Name)));
			Assert.False(named[0].IsInclude);
			Assert.Same(imported, named[2]);
			Assert.Same(first.Named[2], named[4]);
			Assert.Equal("1,9,10", Join(numbered.Select(x => x.Index.ToString())));
			Assert.False(numbered[0].IsInclude);
			Assert.Same(first.Numbered[1], numbered[1]);
		}

		[Fact]
		public void MergeOfNothingLeavesTheListsUnchanged()
		{
			List<ScriptItem> named = new List<ScriptItem> { Own("A") };
			List<ScriptItem> numbered = new List<ScriptItem> { OwnNumber(2) };
			AcsLibraries.Merge(named, numbered, new AcsObjectScripts());
			AcsLibraries.Merge(named, numbered, AcsLibraries.Collect(new string[0], new string[0], lump => null, new List<string>(), new List<string>()));
			AcsLibraries.Merge(named, numbered, null);
			Assert.Equal("A", Join(named.Select(x => x.Name)));
			Assert.Equal("2", Join(numbered.Select(x => x.Index.ToString())));
		}
	}
}
