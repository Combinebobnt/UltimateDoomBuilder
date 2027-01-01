using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.IO;

namespace Builder.Tests
{
	public class MapLumpListsTests : IDisposable
	{
		// Lump lists as the shipped Doom_misc.cfg, Hexen and ZDoom UDMF includes assemble them (script keys left out)
		private const string DOOM = @"maplumpnames {
			~MAP { required = true; blindcopy = true; nodebuild = false; }
			THINGS { required = true; nodebuild = true; allowempty = true; }
			LINEDEFS { required = true; nodebuild = true; allowempty = false; }
			SIDEDEFS { required = true; nodebuild = true; allowempty = false; }
			VERTEXES { required = true; nodebuild = true; allowempty = false; }
			SEGS { required = false; nodebuild = true; allowempty = false; }
			SSECTORS { required = false; nodebuild = true; allowempty = false; }
			NODES { required = false; nodebuild = true; allowempty = false; }
			SECTORS { required = true; nodebuild = true; allowempty = false; }
			REJECT { required = false; nodebuild = true; allowempty = false; }
			BLOCKMAP { required = false; nodebuild = true; allowempty = false; }
			BEHAVIOR { forbidden = true; }
		}";

		private const string HEXEN = @"maplumpnames {
			~MAP { required = true; blindcopy = true; nodebuild = false; }
			THINGS { required = true; nodebuild = true; allowempty = true; }
			LINEDEFS { required = true; nodebuild = true; allowempty = false; }
			SIDEDEFS { required = true; nodebuild = true; allowempty = false; }
			VERTEXES { required = true; nodebuild = true; allowempty = false; }
			SEGS { required = false; nodebuild = true; allowempty = false; }
			SSECTORS { required = false; nodebuild = true; allowempty = false; }
			NODES { required = false; nodebuild = true; allowempty = false; }
			SECTORS { required = true; nodebuild = true; allowempty = false; }
			REJECT { required = false; nodebuild = true; allowempty = true; }
			BLOCKMAP { required = false; nodebuild = true; allowempty = false; }
			BEHAVIOR { required = true; nodebuild = false; blindcopy = true; }
			SCRIPTS { required = false; nodebuild = false; }
		}";

		private const string UDMF = @"maplumpnames {
			~MAP { required = true; blindcopy = true; nodebuild = false; }
			TEXTMAP { required = true; nodebuild = true; allowempty = true; }
			BEHAVIOR { required = false; nodebuild = false; blindcopy = true; }
			DIALOGUE { required = false; nodebuild = false; }
			ZNODES { required = false; nodebuild = true; allowempty = false; }
			BLOCKMAP { required = false; nodebuild = true; allowempty = true; }
			REJECT { required = false; nodebuild = true; allowempty = true; }
			SCRIPTS { required = false; nodebuild = false; scriptbuild = true; }
			LIGHTMAP { required = false; nodebuild = true; }
			ENDMAP { required = true; nodebuild = false; allowempty = true; }
		}";

		private static readonly string[] DOOMLUMPS = { "THINGS", "LINEDEFS", "SIDEDEFS", "VERTEXES", "SEGS", "SSECTORS", "NODES", "SECTORS", "REJECT", "BLOCKMAP" };

		private readonly string directory = Path.Combine(Path.GetTempPath(), "map-lump-lists-tests-" + Guid.NewGuid().ToString("N"));

		public MapLumpListsTests()
		{
			Directory.CreateDirectory(directory);
		}

		public void Dispose()
		{
			Directory.Delete(directory, true);
		}

		private static Configuration Cfg(string text)
		{
			// Sorted keeps key order, as General loads game configurations
			Configuration cfg = new Configuration(true);
			cfg.InputConfiguration(text, true);
			return cfg;
		}

		private static MapLumpLists Lists()
		{
			return MapLumpLists.Build(new[] { Cfg(DOOM), Cfg(HEXEN), Cfg(UDMF) });
		}

		private static string[] Names(MapLumpLists.Entry[] list)
		{
			return list.Select(e => e.Name).ToArray();
		}

		// TITLEPIC, a Doom MAP01, a Hexen MAP02, a UDMF MAP03, MAP04 with nothing after it, a second MAP03, CREDIT
		private WAD MakeWad()
		{
			List<string> names = new List<string> { "TITLEPIC", "MAP01" };
			names.AddRange(DOOMLUMPS);
			names.Add("MAP02");
			names.AddRange(DOOMLUMPS);
			names.Add("BEHAVIOR");
			names.AddRange(new[] { "MAP03", "TEXTMAP", "ZNODES", "ENDMAP", "MAP04", "MAP03", "TEXTMAP", "ENDMAP", "CREDIT" });

			WAD wad = new WAD(Path.Combine(directory, Guid.NewGuid().ToString("N") + ".wad"));
			foreach(string name in names) wad.Insert(name, wad.Lumps.Count, 0, false);
			wad.WriteHeaders();
			return wad;
		}

		private static string[] LumpNames(WAD wad)
		{
			return wad.Lumps.Select(l => l.Name).ToArray();
		}

		[Fact]
		public void DedupeKeepsOnlyNameAndForbiddenDifferences()
		{
			string a = "maplumpnames { ~MAP { required = true; } THINGS { required = true; } BEHAVIOR { forbidden = true; } }";
			string b = "maplumpnames { ~MAP { required = false; nodebuild = true; } THINGS { script = \"x.cfg\"; } BEHAVIOR { forbidden = true; } }";
			string c = "maplumpnames { ~MAP { required = true; } THINGS { required = true; } BEHAVIOR { forbidden = false; } }";
			MapLumpLists lists = MapLumpLists.Build(new[] { Cfg(a), Cfg(b), Cfg(c) });

			Assert.Equal(3, lists.ConfigCount);
			Assert.Equal(2, lists.Lists.Count);
			Assert.Equal(new[] { "~MAP", "THINGS", "BEHAVIOR" }, Names(lists.Lists[0]));
			Assert.True(lists.Lists[0][2].Forbidden);
			Assert.False(lists.Lists[1][2].Forbidden);
		}

		[Fact]
		public void SameSourceAndConfigsReuseTheBuild()
		{
			List<Configuration> configs = new List<Configuration> { Cfg(DOOM), Cfg(HEXEN) };
			bool built;
			MapLumpLists first = MapLumpLists.For(configs, configs, out built);
			Assert.True(built);
			MapLumpLists second = MapLumpLists.For(configs, configs, out built);
			Assert.False(built);
			Assert.Same(first, second);
		}

		[Fact]
		public void ReplacedConfigOrNewSourceRebuilds()
		{
			List<Configuration> configs = new List<Configuration> { Cfg(DOOM), Cfg(HEXEN) };
			bool built;
			MapLumpLists first = MapLumpLists.For(configs, configs, out built);

			configs[1] = Cfg(UDMF);
			MapLumpLists replaced = MapLumpLists.For(configs, configs, out built);
			Assert.True(built);
			Assert.NotSame(first, replaced);
			Assert.Contains("TEXTMAP", Names(replaced.Lists[1]));

			List<Configuration> copy = new List<Configuration>(configs);
			MapLumpLists rebuilt = MapLumpLists.For(copy, copy, out built);
			Assert.True(built);
			Assert.NotSame(replaced, rebuilt);
		}

		[Theory]
		[InlineData("MAP01", 1)]
		[InlineData("MAP02", 12)]
		[InlineData("MAP03", 29)]
		[InlineData("MAP04", -1)]
		[InlineData("MAP05", -1)]
		public void FindOnlyReturnsTheLastMatchAndRemovesNothing(string map, int index)
		{
			using(WAD wad = MakeWad())
			{
				string[] before = LumpNames(wad);
				Assert.Equal(index, MapManager.FindAndRemoveMap(wad, map, false, Lists()));
				Assert.Equal(before, LumpNames(wad));
			}
		}

		[Fact]
		public void RemovingADoomMapKeepsItsNeighbours()
		{
			using(WAD wad = MakeWad())
			{
				Assert.Equal(1, MapManager.FindAndRemoveMap(wad, "MAP01", true, Lists()));
				string[] names = LumpNames(wad);
				Assert.Equal(new[] { "TITLEPIC", "MAP02", "THINGS" }, names.Take(3).ToArray());
				Assert.Equal(33 - 11, names.Length);
			}
		}

		[Fact]
		public void RemovingAHexenMapTakesItsBehaviorDespiteTheDoomForbiddenFlag()
		{
			using(WAD wad = MakeWad())
			{
				Assert.Equal(12, MapManager.FindAndRemoveMap(wad, "MAP02", true, Lists()));
				string[] names = LumpNames(wad);
				Assert.DoesNotContain("BEHAVIOR", names);
				Assert.Equal("MAP03", names[12]);
				Assert.Equal(33 - 12, names.Length);
			}
		}

		[Fact]
		public void RemovingAUdmfMapRemovesEveryCopy()
		{
			using(WAD wad = MakeWad())
			{
				Assert.Equal(25, MapManager.FindAndRemoveMap(wad, "MAP03", true, Lists()));
				string[] names = LumpNames(wad);
				Assert.DoesNotContain("MAP03", names);
				Assert.DoesNotContain("TEXTMAP", names);
				Assert.Equal(new[] { "BEHAVIOR", "MAP04", "CREDIT" }, names.Skip(names.Length - 3).ToArray());
				Assert.Equal(33 - 7, names.Length);
			}
		}

		[Fact]
		public void ForbiddenLumpRejectsTheDoomListWithoutAHexenList()
		{
			using(WAD wad = MakeWad())
			{
				string[] before = LumpNames(wad);
				MapLumpLists lists = MapLumpLists.Build(new[] { Cfg(DOOM), Cfg(UDMF) });
				Assert.Equal(-1, MapManager.FindAndRemoveMap(wad, "MAP02", true, lists));
				Assert.Equal(before, LumpNames(wad));
			}
		}

		[Fact]
		public void RemovingFindsACopyRightAfterTheRemovedMap()
		{
			WAD wad = new WAD(Path.Combine(directory, "adjacent.wad"));
			using(wad)
			{
				foreach(string name in new[] { "MAP03", "TEXTMAP", "ZNODES", "ENDMAP", "MAP03", "TEXTMAP", "ENDMAP", "CREDIT" })
					wad.Insert(name, wad.Lumps.Count, 0, false);
				wad.WriteHeaders();
				Assert.Equal(0, MapManager.FindAndRemoveMap(wad, "MAP03", true, Lists()));
				Assert.Equal(new[] { "CREDIT" }, LumpNames(wad));
			}
		}

		[Fact]
		public void RemovingAHeaderWithNoMapLumpsRemovesNothing()
		{
			using(WAD wad = MakeWad())
			{
				string[] before = LumpNames(wad);
				Assert.Equal(-1, MapManager.FindAndRemoveMap(wad, "MAP04", true, Lists()));
				Assert.Equal(before, LumpNames(wad));
			}
		}
	}
}
