using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.ZDoom;

namespace Builder.Tests
{
	// Swaps General.map like SndInfoParserTests, so it joins the same non-parallel collection
	[Collection("GeneralStatics")]
	public class TerrainParserTests
	{
		private const string GameBlocks = "ifdoom\nterrain DoomOnly { splash x }\nendif\nifheretic\nterrain HereticOnly { }\nendif\nterrain Shared { }\n";

		private static TerrainParser Parse(string text)
		{
			var parser = new TerrainParser();
			Assert.True(parser.Parse(CvarInfoParserTests.CreateTextResourceDataFromString(text), true));
			return parser;
		}

		// The engine's CheckGame(name, true) counts Chex as Doom for ifdoom
		[Fact]
		public void ChexBase_ReadsIfdoomBlocksAndSkipsTheOtherGame()
		{
			using(new SndInfoParserTests.FakeMap(GameType.CHEX))
			{
				TerrainParser parser = Parse(GameBlocks);
				Assert.True(parser.TerrainNames.Contains("DoomOnly"), "DoomOnly");
				Assert.True(parser.TerrainNames.Contains("Shared"), "Shared");
				Assert.False(parser.TerrainNames.Contains("HereticOnly"), "HereticOnly");
			}
		}

		private static string Floor(TerrainParser parser, string flat)
		{
			string terrain;
			return parser.FloorTerrains.TryGetValue(flat, out terrain) ? terrain : null;
		}

		[Fact]
		public void FloorLines_MapFlatsLastWinsQuotesStripped()
		{
			using(new SndInfoParserTests.FakeMap(GameType.DOOM))
			{
				TerrainParser parser = Parse("terrain Water { }\nfloor FWATER1 Water\nfloor fwater1 Lava\nfloor \"NUKAGE1\" \"Slime Pit\"\n");
				Assert.Equal("Lava", Floor(parser, "FWATER1"));
				Assert.Equal("Slime Pit", Floor(parser, "nukage1"));
				Assert.Equal(1, parser.TerrainNames.Count);
			}
		}

		// UDB's default tokenizer breaks at '-'; Zandronum's scanner doesn't
		[Fact]
		public void FloorLine_KeepsADashInTheFlatName()
		{
			using(new SndInfoParserTests.FakeMap(GameType.DOOM))
			{
				TerrainParser parser = Parse("floor WATR-A Water\n// comment\nfloor B+C:D Ice;\n");
				Assert.Equal("Water", Floor(parser, "WATR-A"));
				Assert.Equal("Ice", Floor(parser, "B+C:D"));
				Assert.Equal(2, parser.FloorTerrains.Count);
			}
		}

		[Fact]
		public void FloorLines_InAGameBlockFollowTheBaseGame()
		{
			const string text = "ifheretic\nfloor FLTWAWA1 Water\nendif\nfloor SHARED Ice\n";
			using(new SndInfoParserTests.FakeMap(GameType.DOOM))
			{
				TerrainParser parser = Parse(text);
				Assert.Null(Floor(parser, "FLTWAWA1"));
				Assert.Equal("Ice", Floor(parser, "SHARED"));
			}
			using(new SndInfoParserTests.FakeMap(GameType.HERETIC))
			{
				Assert.Equal("Water", Floor(Parse(text), "FLTWAWA1"));
			}
		}

		// An empty skipped block must not swallow the next block's endif, and endif matches in any case but not inside braces
		[Fact]
		public void SkippedGameBlocks_EndAtTheirOwnEndif()
		{
			using(new SndInfoParserTests.FakeMap(GameType.DOOM))
			{
				TerrainParser parser = Parse("ifheretic\nendif\nfloor A Water\nifhexen\nfloor B Lava\nendif\nfloor C Ice\n");
				Assert.Equal(("Water", "Ice"), (Floor(parser, "A"), Floor(parser, "C")));
				Assert.Null(Floor(parser, "B"));
				parser = Parse("ifheretic\nfloor B Lava\nENDIF\nfloor A Water\n");
				Assert.Equal("Water", Floor(parser, "A"));
				Assert.Null(Floor(parser, "B"));
				parser = Parse("ifstrife\nterrain T { splash endif }\nfloor B Lava\nEndIf\nfloor A Water\n");
				Assert.Equal("Water", Floor(parser, "A"));
				Assert.Null(Floor(parser, "B"));
			}
		}

		// Zandronum keeps a slash inside a name unless it starts a comment
		[Fact]
		public void FloorLine_KeepsASlashInTheFlatName()
		{
			using(new SndInfoParserTests.FakeMap(GameType.DOOM))
			{
				TerrainParser parser = Parse("floor flats/LAVA1 Lava // comment\nfloor B Water\n");
				Assert.Equal("Lava", Floor(parser, "flats/LAVA1"));
				Assert.Equal("Water", Floor(parser, "B"));
				Assert.Equal(2, parser.FloorTerrains.Count);
			}
		}

		// The engine archive's TERRAIN repeats the built-in table, so it changes nothing; a mod's line does
		[Fact]
		public void FloorChanges_CountOnlyNewOrChangedMappings()
		{
			using(new SndInfoParserTests.FakeMap(GameType.HEXEN))
			{
				TerrainParser parser = TerrainParser.LoadDefaults();
				int defaults = parser.FloorChanges;
				parser.Parse(CvarInfoParserTests.CreateTextResourceDataFromString("ifhexen\nfloor F_033 Ice\nfloor x_005 Water\nendif\nifheretic\nfloor FLTWAWA1 Lava\nendif\n"), true);
				Assert.Equal(defaults, parser.FloorChanges);
				parser.Parse(CvarInfoParserTests.CreateTextResourceDataFromString("floor F_033 Water\nfloor FWATER1 Water\n"), true);
				Assert.Equal(defaults + 2, parser.FloorChanges);
			}
		}

		[Fact]
		public void FloorLine_WithOneOperandIsAnError()
		{
			using(new SndInfoParserTests.FakeMap(GameType.DOOM))
			{
				var parser = new TerrainParser();
				Assert.False(parser.Parse(CvarInfoParserTests.CreateTextResourceDataFromString("floor FWATER1\n"), true));
				Assert.True(parser.HasError);
			}
		}

		[Fact]
		public void LoadDefaults_HoldsTheEngineTableForTheBaseGame()
		{
			using(new SndInfoParserTests.FakeMap(GameType.HEXEN))
			{
				TerrainParser parser = TerrainParser.LoadDefaults();
				Assert.Equal("Ice", Floor(parser, "F_033"));
				Assert.Equal(4, parser.FloorTerrains.Count);
				Assert.Equal(0, parser.TerrainNames.Count);
			}
			using(new SndInfoParserTests.FakeMap(GameType.DOOM))
			{
				Assert.Equal(0, TerrainParser.LoadDefaults().FloorTerrains.Count);
			}
		}
	}
}
