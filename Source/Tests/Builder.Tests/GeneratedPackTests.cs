using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.IO;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace Builder.Tests
{
	[Collection("GeneralStatics")]
	public partial class GeneratedPackTests : IDisposable
	{
		private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
		private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
		private readonly string dir = Path.Combine(Path.GetTempPath(), "udb-genpack-" + Guid.NewGuid().ToString("N"));
		private readonly object previousmap = typeof(General).GetField("map", Static)!.GetValue(null);
		private readonly object previousconfigs = typeof(General).GetField("configspath", Static)!.GetValue(null);

		public GeneratedPackTests()
		{
			Directory.CreateDirectory(dir);
		}

		public void Dispose()
		{
			typeof(General).GetField("map", Static)!.SetValue(null, previousmap);
			typeof(General).GetField("configspath", Static)!.SetValue(null, previousconfigs);
			Directory.Delete(dir, true);
		}

		#region ================== Helpers

		private static byte[] Data(string text, int length)
		{
			byte[] data = new byte[length];
			byte[] pattern = Encoding.ASCII.GetBytes(text);
			for(int i = 0; i < length; i++) data[i] = pattern[i % pattern.Length];
			return data;
		}

		private static void WriteWad(string path, params (string name, byte[] data)[] lumps)
		{
			using(FileStream file = new FileStream(path, FileMode.Create))
			using(BinaryWriter writer = new BinaryWriter(file))
			{
				writer.Write(Encoding.ASCII.GetBytes("PWAD"));
				writer.Write(lumps.Length);
				writer.Write(12 + lumps.Sum(l => l.data.Length));
				foreach(var lump in lumps) writer.Write(lump.data);
				int offset = 12;
				foreach(var lump in lumps)
				{
					writer.Write(offset);
					writer.Write(lump.data.Length);
					byte[] name = new byte[8];
					Encoding.ASCII.GetBytes(lump.name).CopyTo(name, 0);
					writer.Write(name);
					offset += lump.data.Length;
				}
			}
		}

		private static List<(string name, byte[] data)> ReadWad(string path)
		{
			byte[] wad = File.ReadAllBytes(path);
			int count = BitConverter.ToInt32(wad, 4), directory = BitConverter.ToInt32(wad, 8);
			var lumps = new List<(string, byte[])>();
			for(int i = 0; i < count; i++)
			{
				int offset = BitConverter.ToInt32(wad, directory + i * 16), length = BitConverter.ToInt32(wad, directory + i * 16 + 4);
				string name = Encoding.ASCII.GetString(wad, directory + i * 16 + 8, 8).TrimEnd('\0');
				lumps.Add((name, wad.Skip(offset).Take(length).ToArray()));
			}
			return lumps;
		}

		private static string[] Names(string path) { return ReadWad(path).Select(l => l.name).ToArray(); }

		private static GeneratedRecipe Recipe(string source, int rotation = 0, int ox = 0, int oy = 0)
		{
			return GeneratedRecipe.ForFlat(source, GeneratedEntryKind.Flat, FlatOrientation.From(rotation, false, false), ox, oy, 64, 64, GeneratedOutputFormat.Boom);
		}

		private static GeneratedEntry Entry(string name, GeneratedRecipe recipe)
		{
			return new GeneratedEntry { Name = name, Kind = GeneratedEntryKind.Flat, Recipe = recipe, PaletteHash = "pal", SourceHash = "src" };
		}

		// A pack holding one generated flat, as UDB writes it
		private string NewPack(string name = "map_udbgen.wad")
		{
			string path = Path.Combine(dir, name);
			GeneratedPack pack = GeneratedPack.Open(path);
			GeneratedManifest manifest = new GeneratedManifest();
			manifest.Entries.Add(Entry("FLOOR_01", Recipe("FLOOR0_1", 1)));
			pack.Write(manifest, new[] { new GeneratedLump("FLOOR_01", GeneratedNamespace.Flats, Data("one", 4096)) });
			return path;
		}

		private static GameConfiguration FlatConfig()
		{
			var config = (GameConfiguration)RuntimeHelpers.GetUninitializedObject(typeof(GameConfiguration));
			GC.SuppressFinalize(config);
			var cfg = new Configuration(true);
			cfg.InputConfiguration("flats { standard2 { start = \"FF_START\"; end = \"FF_END\"; } }", true);
			typeof(GameConfiguration).GetField("cfg", Instance)!.SetValue(config, cfg);
			foreach(string field in new[] { "patchranges", "spriteranges", "textureranges", "hiresranges", "colormapranges", "voxelranges" })
				typeof(GameConfiguration).GetField(field, Instance)!.SetValue(config, new Hashtable());
			typeof(GameConfiguration).GetField("flatranges", Instance)!.SetValue(config, cfg.ReadSetting("flats", new Hashtable()));
			foreach(string field in new[] { "ignoredextensions", "ignoreddirectories" })
				typeof(GameConfiguration).GetField(field, Instance)!.SetValue(config, new HashSet<string>());
			return config;
		}

		private static DataLocation Wad(string path) { return new DataLocation(DataLocation.RESOURCE_WAD, path, false, false, false, null); }

		private static byte[] FlatData(WADReader reader, string name)
		{
			string location = null;
			using(Stream stream = reader.GetFlatData(name, false, ref location))
			{
				if(stream == null) return null;
				using(MemoryStream copy = new MemoryStream()) { stream.CopyTo(copy); return copy.ToArray(); }
			}
		}

		#endregion

		#region ================== Manifest

		[Fact]
		public void ManifestRoundTrips()
		{
			GeneratedManifest manifest = new GeneratedManifest();
			GeneratedEntry a = Entry("FLOOR_01", GeneratedRecipe.ForFlat("FLOOR0_1", GeneratedEntryKind.Flat, FlatOrientation.From(3, true, false), 13, -2, 64, 64, GeneratedOutputFormat.Vanilla));
			a.AddUser(new GeneratedUser("/maps/a.wad", "map01"));
			a.AddUser(new GeneratedUser("/maps/b \"x\".wad", "E1M1"));
			Assert.False(a.AddUser(new GeneratedUser("/maps/a.wad", "MAP01")));
			manifest.Entries.Add(a);
			manifest.Entries.Add(Entry("NUKAG_01", Recipe("NUKAGE1")));
			manifest.Retired.Add("OLD_01");
			manifest.Retired.Add("OLD_02");

			string text = manifest.ToText();
			GeneratedManifest parsed = GeneratedManifest.Parse(text);

			Assert.Equal(text, parsed.ToText());
			GeneratedEntry b = parsed.Find("floor_01");
			Assert.Equal(a.Recipe, b.Recipe);
			Assert.Equal(62, b.Recipe.OffsetY);
			Assert.Equal(GeneratedOutputFormat.Vanilla, b.Recipe.Format);
			Assert.Equal(2, b.Users.Count);
			Assert.Contains(new GeneratedUser("/maps/b \"x\".wad", "E1M1"), b.Users);
			Assert.Equal(new[] { "OLD_01", "OLD_02" }, parsed.Retired.ToArray());
		}

		private static GeneratedEntry AlignedFlat(string name, string source, int rotation, GeneratedOutputFormat format = GeneratedOutputFormat.ZDoom)
		{
			return Entry(name, GeneratedRecipe.ForFlat(source, GeneratedEntryKind.Flat, FlatOrientation.From(rotation, false, false), 0, 0, 64, 64, format));
		}

		private static string ParseRefusal(string text) { return Assert.Throws<FormatException>(() => GeneratedManifest.Parse(text)).Message; }

		[Fact]
		public void AlignedFlatTerrainRoundTripsAtTheFlatTerrainVersionAndDerivesTerrain()
		{
			GeneratedManifest manifest = new GeneratedManifest();
			GeneratedEntry wet = AlignedFlat("FLOOR_01", "FLOOR4_8", 1);
			wet.Terrain = "BakeHurt";
			manifest.Entries.Add(wet);
			manifest.Entries.Add(AlignedFlat("FLOOR_02", "FLOOR0_1", 2));
			string text = manifest.ToText();
			GeneratedManifest parsed = GeneratedManifest.Parse(text);
			Assert.Equal(GeneratedManifest.FLAT_TERRAIN_VERSION, parsed.Version);
			Assert.Equal(text, parsed.ToText());
			Assert.Equal(("BakeHurt", ""), (parsed.Find("FLOOR_01").Terrain, parsed.Find("FLOOR_02").Terrain));
			Assert.Equal(new[] { GeneratedManifest.TERRAIN }, parsed.SharedLumps);
			Assert.Contains(GeneratedManifest.TERRAIN, parsed.OwnedLumps);
			Assert.Equal("// Generated by Ultimate Doom Builder\nfloor FLOOR_01 \"BakeHurt\"\n", Encoding.UTF8.GetString(parsed.TerrainData()));

			// Removing the last carrier releases TERRAIN and the version falls back
			parsed.Entries.Remove(parsed.Find("FLOOR_01"));
			Assert.DoesNotContain(GeneratedManifest.TERRAIN, parsed.OwnedLumps);
			Assert.Equal(1, GeneratedManifest.Parse(parsed.ToText()).Version);
			Assert.DoesNotContain("terrain", parsed.ToText());

			// Entry-level terrain needs version 7, ZDoom output, a flat copied from a flat, and a name that can't break the quoted string
			Assert.Contains("needs version " + GeneratedManifest.FLAT_TERRAIN_VERSION,
				ParseRefusal(text.Replace("version = " + GeneratedManifest.FLAT_TERRAIN_VERSION + ";", "version = " + GeneratedManifest.TERRAIN_VERSION + ";")));
			Assert.Contains("invalid terrain", ParseRefusal(text.Replace("\"zdoom\"", "\"boom\"")));
			Assert.Contains("invalid terrain", ParseRefusal(text.Replace("sourcekind = \"flat\"", "sourcekind = \"texture\"")));
			Assert.Throws<FormatException>(() => GeneratedManifest.Parse(text.Replace("\"BakeHurt\"", "\"Bake\\\"Hurt\"")));
			Assert.Contains("invalid terrain", ParseRefusal(text.Replace("\"BakeHurt\"", "\"\"")));
			GeneratedManifest boom = new GeneratedManifest();
			boom.Entries.Add(AlignedFlat("FLOOR_01", "FLOOR4_8", 1, GeneratedOutputFormat.Boom));
			boom.Entries[0].Terrain = "BakeHurt";
			Assert.Contains("invalid terrain", ParseRefusal(boom.ToText()));
			GeneratedManifest composite = new GeneratedManifest();
			GeneratedEntry tile = new GeneratedEntry { Name = "TILE", Kind = GeneratedEntryKind.Composite,
				Recipe = GeneratedRecipe.Stored("TILE", GeneratedEntryKind.Composite, FlatOrientation.Identity, 0, 0, GeneratedOutputFormat.ZDoom) };
			tile.Definition = Floor;
			tile.Terrain = "BakeHurt";
			composite.Entries.Add(tile);
			Assert.Contains("invalid terrain", ParseRefusal(composite.ToText()));
		}

		[Fact]
		public void UnknownVersionOpensReadOnly()
		{
			string path = Path.Combine(dir, "future.wad");
			int future = GeneratedManifest.VERSION + 1;
			WriteWad(path, (GeneratedManifest.LUMP_NAME, Encoding.UTF8.GetBytes("version = " + future + ";\nentries { thing { shape = \"new\"; } }\n")), ("FF_START", new byte[0]), ("FUT_01", Data("f", 4096)), ("FF_END", new byte[0]));
			byte[] before = File.ReadAllBytes(path);

			GeneratedPack pack = GeneratedPack.Open(path);

			Assert.False(pack.IsWritable);
			Assert.Contains("version " + future, pack.ReadOnlyReason);
			Assert.Throws<InvalidOperationException>(() => pack.Write(new GeneratedManifest(), null));
			Assert.Equal(before, File.ReadAllBytes(path));
		}

		[Fact]
		public void ForeignFilesAreRefused()
		{
			string plain = Path.Combine(dir, "plain.wad");
			WriteWad(plain, ("FF_START", new byte[0]), ("MYFLAT", Data("m", 4096)), ("FF_END", new byte[0]));
			Assert.Contains("no UDBGEN", GeneratedPack.Open(plain).ReadOnlyReason);

			string text = Path.Combine(dir, "notes.wad");
			File.WriteAllText(text, "just some text, not a wad at all");
			Assert.Contains("can't be read as a WAD", GeneratedPack.Open(text).ReadOnlyReason);

			// A header claiming a huge directory is refused before anything allocates it
			string hostile = Path.Combine(dir, "hostile.wad");
			byte[] header = new byte[64];
			Encoding.ASCII.GetBytes("PWAD").CopyTo(header, 0);
			BitConverter.GetBytes(int.MaxValue).CopyTo(header, 4);
			BitConverter.GetBytes(12).CopyTo(header, 8);
			File.WriteAllBytes(hostile, header);
			Assert.Contains("outside the file", GeneratedPack.Open(hostile).ReadOnlyReason);

			// A lump claiming more bytes than the file holds
			string longlump = Path.Combine(dir, "longlump.wad");
			WriteWad(longlump, (GeneratedManifest.LUMP_NAME, Encoding.UTF8.GetBytes("version = 1;")));
			byte[] bytes = File.ReadAllBytes(longlump);
			BitConverter.GetBytes(0x7FFFFFF0).CopyTo(bytes, BitConverter.ToInt32(bytes, 8) + 4);
			File.WriteAllBytes(longlump, bytes);
			Assert.Contains("outside the file", GeneratedPack.Open(longlump).ReadOnlyReason);

			foreach(string manifest in new[]
			{
				"entries { e { name = \"X\"; } }",
				"version = 3000000000;",
				"version = 1; entries = 5;",
				"version { }",
				"version = 1; entries { a { name = \"UDBGEN\"; kind = \"flat\"; sourcekind = \"flat\"; source = \"S\"; } }",
				"version = 1; entries { a { name = \"FF_END\"; kind = \"flat\"; sourcekind = \"flat\"; source = \"S\"; } }",
				"version = 1; entries { a { name = \"A_01\"; kind = \"flat\"; sourcekind = \"flat\"; source = \"S\"; } b { name = \"A_01\"; kind = \"flat\"; sourcekind = \"flat\"; source = \"T\"; } }",
			})
			{
				string damaged = Path.Combine(dir, "damaged.wad");
				WriteWad(damaged, (GeneratedManifest.LUMP_NAME, Encoding.UTF8.GetBytes(manifest)), ("FF_START", new byte[0]), ("A_01", Data("a", 4096)), ("FF_END", new byte[0]));
				GeneratedPack pack = GeneratedPack.Open(damaged);
				Assert.True(pack.ReadOnlyReason != null && pack.ReadOnlyReason.Contains("damaged"), manifest + ": " + pack.ReadOnlyReason);
			}

			// An entry whose lump was deleted outside UDB
			string orphan = NewPack("orphan.wad");
			WriteWad(orphan, ReadWad(orphan).Where(l => l.name != "FLOOR_01").ToArray());
			Assert.Contains("removed outside UDB", GeneratedPack.Open(orphan).ReadOnlyReason);
		}

		[Fact]
		public void WriteRefusesALumpAddedSinceItWasOpened()
		{
			string path = NewPack();
			GeneratedPack pack = GeneratedPack.Open(path);
			Assert.Equal("FLOOR_02", pack.AllocateName("FLOOR0_1", Recipe("FLOOR0_1", 2), null));

			// SLADE adds the very name the allocator just picked, leaving UDBGEN alone
			var lumps = ReadWad(path);
			lumps.Insert(3, ("FLOOR_02", Data("user", 4096)));
			WriteWad(path, lumps.ToArray());
			byte[] before = File.ReadAllBytes(path);

			GeneratedManifest manifest = GeneratedManifest.Parse(pack.Manifest.ToText());
			manifest.Entries.Add(Entry("FLOOR_02", Recipe("FLOOR0_1", 2)));
			Assert.Throws<IOException>(() => pack.Write(manifest, new[] { new GeneratedLump("FLOOR_02", GeneratedNamespace.Flats, Data("two", 4096)) }));
			Assert.Equal(before, File.ReadAllBytes(path));
		}

		#endregion

		#region ================== Writing

		private const string Wall = "WallTexture Optional \"WALL\", 64, 64\r\n{\r\n\tPatch \"FLOOR_01\", 0, 0\r\n}\r\n";
		private const string Floor = "Flat TILE, 32, 32 { Patch WALL, 1, 2 { FlipX } }";

		private static GeneratedManifest Composite(GeneratedPack pack, string name, string definition, string previous = null)
		{
			GeneratedManifest manifest;
			Assert.Null(pack.PrepareComposite(name, definition, previous, null, out manifest));
			return manifest;
		}

		[Fact]
		public void CompositesShareOneLumpAcrossEditsAndRemovals()
		{
			string path = NewPack();
			var lumps = ReadWad(path);
			byte[] foreign = Data("private", 31);
			lumps.Add(("README", foreign));
			WriteWad(path, lumps.ToArray());
			GeneratedPack pack = GeneratedPack.Open(path);
			Assert.Equal(1, pack.Manifest.Version);
			pack.Write(Composite(pack, "wall", Wall), null);
			pack.Write(Composite(pack, "TILE", Floor), null);
			pack = GeneratedPack.Open(path);
			Assert.True(pack.IsWritable, pack.ReadOnlyReason);
			Assert.Equal(2, pack.Manifest.Version);
			Assert.Equal(new[] { "TEXTURES" }, pack.Manifest.SharedLumps.ToArray());
			Assert.Equal(Wall, pack.Manifest.Find("WALL").Definition);
			Assert.Equal(new[] { "UDBGEN", "FF_START", "FLOOR_01", "FF_END", "README", "TEXTURES" }, Names(path));

			string revised = Wall.Replace("0, 0", "4, 8");
			pack.Write(Composite(pack, "WALL", revised, Wall), null);
			Assert.Equal(revised + "\n" + Floor, Encoding.UTF8.GetString(ReadWad(path).Single(l => l.name == "TEXTURES").data));
			GeneratedManifest manifest = GeneratedManifest.Parse(pack.Manifest.ToText());
			GeneratedTexturesBookkeeping.Remove(manifest, new[] { "TILE" });
			pack.Write(manifest, null);
			Assert.Equal(revised, Encoding.UTF8.GetString(ReadWad(path).Single(l => l.name == "TEXTURES").data));
			GeneratedTexturesBookkeeping.Remove(manifest, new[] { "WALL" });
			pack.Write(manifest, null);
			Assert.Equal(1, GeneratedPack.Open(path).Manifest.Version);
			Assert.DoesNotContain("TEXTURES", Names(path));
			Assert.Equal(new[] { "TILE", "WALL" }, pack.Manifest.Retired.ToArray());
			Assert.Equal(foreign, ReadWad(path).Single(l => l.name == "README").data);
			Assert.Equal(Data("one", 4096), ReadWad(path).Single(l => l.name == "FLOOR_01").data);
		}

		[Fact]
		public void EditedDependenciesAreWrittenFirstAndCyclesCannotReplaceThePack()
		{
			GeneratedPack pack = GeneratedPack.Open(NewPack());
			string tile = Floor.Replace("Patch WALL", "Patch BASE");
			pack.Write(Composite(pack, "WALL", Wall), null);
			pack.Write(Composite(pack, "TILE", tile), null);
			string usesTile = Wall.Replace("FLOOR_01", "tile");
			pack.Write(Composite(pack, "WALL", usesTile, Wall), null);
			Assert.Equal(tile + "\n" + usesTile, Encoding.UTF8.GetString(ReadWad(pack.Path).Single(l => l.name == "TEXTURES").data));
			byte[] before = File.ReadAllBytes(pack.Path);
			Assert.Throws<FormatException>(() => pack.Write(Composite(pack, "TILE", Floor, tile), null));
			Assert.Equal(before, File.ReadAllBytes(pack.Path));
		}

		[Fact]
		public void CompositeCreateAndEditCannotTakeOverAnotherDefinition()
		{
			GeneratedPack pack = GeneratedPack.Open(NewPack());
			GeneratedManifest manifest;
			Assert.NotNull(pack.PrepareComposite("WALL", Wall, null, n => n == "WALL", out manifest));
			Assert.NotNull(pack.PrepareComposite("WALL", Wall, Wall, null, out manifest));
			Assert.NotNull(pack.PrepareComposite("WALL", Floor, null, null, out manifest));
			Assert.NotNull(pack.PrepareComposite("WALL", Wall + Floor, null, null, out manifest));
			pack.Write(Composite(pack, "WALL", Wall), null);
			Assert.NotNull(pack.PrepareComposite("WALL", Wall, null, null, out manifest));
			Assert.NotNull(pack.PrepareComposite("WALL", Wall, "stale", null, out manifest));
			Assert.Null(pack.PrepareComposite("WALL", Wall, Wall, n => true, out manifest));
		}

		[Theory]
		[InlineData("foreign")]
		[InlineData("edited")]
		[InlineData("duplicate")]
		[InlineData("missing")]
		public void ForeignOrChangedTexturesAreNeverOverwritten(string change)
		{
			GeneratedPack pack = GeneratedPack.Open(NewPack());
			if(change != "foreign") pack.Write(Composite(pack, "WALL", Wall), null);
			GeneratedManifest pending = Composite(pack, "TILE", Floor);
			var lumps = ReadWad(pack.Path);
			if(change == "edited" || change == "missing") lumps.RemoveAll(l => l.name == "TEXTURES");
			if(change != "missing") lumps.Add(("TEXTURES", Encoding.UTF8.GetBytes("Texture USER, 8, 8 {}")));
			WriteWad(pack.Path, lumps.ToArray());
			byte[] before = File.ReadAllBytes(pack.Path);
			Assert.Throws<IOException>(() => pack.Write(pending, null));
			GeneratedPack fresh = GeneratedPack.Open(pack.Path);
			if(change == "foreign")
			{
				Assert.True(fresh.IsWritable, fresh.ReadOnlyReason);
				Assert.NotNull(fresh.PrepareComposite("TILE", Floor, null, null, out _));
				Assert.Throws<ArgumentException>(() => fresh.Write(pending, null));
			}
			else Assert.False(fresh.IsWritable);
			Assert.Equal(before, File.ReadAllBytes(pack.Path));
		}

		[Fact]
		public void NewPackHasManifestFirstAndFlatsInRange()
		{
			string path = NewPack();
			Assert.Equal(new[] { GeneratedManifest.LUMP_NAME, "FF_START", "FLOOR_01", "FF_END" }, Names(path));
			GeneratedPack pack = GeneratedPack.Open(path);
			Assert.True(pack.IsWritable);
			Assert.Equal(Recipe("FLOOR0_1", 1), pack.Manifest.Find("FLOOR_01").Recipe);
		}

		[Fact]
		public void ForeignLumpsAreCopiedByteForByteAndKeepTheirPlace()
		{
			string path = NewPack();
			var lumps = ReadWad(path);
			byte[] readme = Data("readme", 777), myflat = Data("mine", 4096), patch = Data("patch", 300);
			// The user added lumps in SLADE: one before the flats, one flat of their own, a patch range after
			lumps.Insert(1, ("README", readme));
			lumps.Insert(3, ("MYFLAT", myflat));
			lumps.Add(("PP_START", new byte[0]));
			lumps.Add(("MYPATCH", patch));
			lumps.Add(("PP_END", new byte[0]));
			WriteWad(path, lumps.ToArray());

			GeneratedPack pack = GeneratedPack.Open(path);
			Assert.False(pack.IsNameFree("MYFLAT", Recipe("X"), null));
			GeneratedManifest manifest = GeneratedManifest.Parse(pack.Manifest.ToText());
			manifest.Entries.Add(Entry("FLOOR_02", Recipe("FLOOR0_1", 2)));
			manifest.Entries.Add(new GeneratedEntry { Name = "WALL_01", Kind = GeneratedEntryKind.Patch, Recipe = Recipe("WALL") });
			pack.Write(manifest, new[]
			{
				new GeneratedLump("FLOOR_02", GeneratedNamespace.Flats, Data("two", 4096)),
				new GeneratedLump("WALL_01", GeneratedNamespace.Patches, Data("wall", 100)),
			});

			var after = ReadWad(path);
			Assert.Equal(new[] { GeneratedManifest.LUMP_NAME, "README", "FF_START", "MYFLAT", "FLOOR_01", "FLOOR_02", "FF_END", "PP_START", "MYPATCH", "WALL_01", "PP_END" },
				after.Select(l => l.name).ToArray());
			Assert.Equal(readme, after.Single(l => l.name == "README").data);
			Assert.Equal(myflat, after.Single(l => l.name == "MYFLAT").data);
			Assert.Equal(patch, after.Single(l => l.name == "MYPATCH").data);
			Assert.Equal(Data("one", 4096), after.Single(l => l.name == "FLOOR_01").data);

			// A foreign lump can't be taken over by naming it in the manifest
			GeneratedPack reopened = GeneratedPack.Open(path);
			GeneratedManifest grab = GeneratedManifest.Parse(reopened.Manifest.ToText());
			grab.Entries.Add(Entry("MYFLAT", Recipe("Y")));
			Assert.Throws<ArgumentException>(() => reopened.Write(grab, new[] { new GeneratedLump("MYFLAT", GeneratedNamespace.Flats, Data("x", 4096)) }));
			Assert.Equal(myflat, ReadWad(path).Single(l => l.name == "MYFLAT").data);
		}

		[Fact]
		public void ReplacedLumpsStayInPlaceAndDroppedEntriesLoseTheirLump()
		{
			string path = NewPack();
			GeneratedPack pack = GeneratedPack.Open(path);
			GeneratedManifest manifest = GeneratedManifest.Parse(pack.Manifest.ToText());
			manifest.Entries.Add(Entry("FLOOR_02", Recipe("FLOOR0_1", 2)));
			pack.Write(manifest, new[] { new GeneratedLump("FLOOR_02", GeneratedNamespace.Flats, Data("two", 4096)) });

			manifest = GeneratedManifest.Parse(pack.Manifest.ToText());
			manifest.Entries.RemoveAll(e => e.Name == "FLOOR_01");
			manifest.Retired.Add("FLOOR_01");
			manifest.Entries.Add(Entry("FLOOR_03", Recipe("FLOOR0_1", 3)));
			pack.Write(manifest, new[] { new GeneratedLump("FLOOR_02", GeneratedNamespace.Flats, Data("new", 4096)), new GeneratedLump("FLOOR_03", GeneratedNamespace.Flats, Data("three", 4096)) });

			var after = ReadWad(path);
			Assert.Equal(new[] { GeneratedManifest.LUMP_NAME, "FF_START", "FLOOR_02", "FLOOR_03", "FF_END" }, after.Select(l => l.name).ToArray());
			Assert.Equal(Data("new", 4096), after[2].data);
			Assert.False(GeneratedPack.Open(path).IsNameFree("FLOOR_01", Recipe("FLOOR0_1", 1), null));
		}

		[Fact]
		public void WriteRefusesAPackChangedSinceItWasOpened()
		{
			string path = NewPack();
			GeneratedPack stale = GeneratedPack.Open(path);
			GeneratedPack other = GeneratedPack.Open(path);
			GeneratedManifest manifest = GeneratedManifest.Parse(other.Manifest.ToText());
			manifest.Entries.Add(Entry("FLOOR_02", Recipe("FLOOR0_1", 2)));
			other.Write(manifest, new[] { new GeneratedLump("FLOOR_02", GeneratedNamespace.Flats, Data("two", 4096)) });
			byte[] before = File.ReadAllBytes(path);

			GeneratedManifest mine = GeneratedManifest.Parse(stale.Manifest.ToText());
			mine.Entries.Add(Entry("FLOOR_03", Recipe("FLOOR0_1", 3)));
			Assert.Throws<IOException>(() => stale.Write(mine, new[] { new GeneratedLump("FLOOR_03", GeneratedNamespace.Flats, Data("three", 4096)) }));
			Assert.Equal(before, File.ReadAllBytes(path));
			Assert.Empty(Directory.GetFiles(dir, "*" + WadSaveTransaction.SIBLING_SUFFIX));
		}

		[Fact]
		public void WriteNeedsALumpForEveryNewEntry()
		{
			GeneratedPack pack = GeneratedPack.Open(Path.Combine(dir, "x_udbgen.wad"));
			GeneratedManifest manifest = new GeneratedManifest();
			manifest.Entries.Add(Entry("FLOOR_01", Recipe("FLOOR0_1")));
			Assert.Throws<ArgumentException>(() => pack.Write(manifest, null));
			Assert.False(File.Exists(pack.Path));
		}

		#endregion

		#region ================== Targets

		[System.Runtime.InteropServices.DllImport("libc", SetLastError = true)] private static extern int symlink(string target, string path);
		[System.Runtime.InteropServices.DllImport("libc", SetLastError = true)] private static extern int link(string target, string path);
		[System.Runtime.InteropServices.DllImport("libc", SetLastError = true)] private static extern int unlink(string path);

		[Fact]
		public void AliasesCannotBypassPackTargetRefusals()
		{
			if(Environment.OSVersion.Platform != PlatformID.Unix) return;
			string pack = NewPack(), alias = Path.Combine(dir, "alias.wad");
			Assert.Equal(0, symlink(pack, alias));
			var none = new List<DataLocation>();
			Assert.NotNull(GeneratedPack.TargetRefusal(alias, pack, null, none));
			Assert.NotNull(GeneratedPack.TargetRefusal(pack, alias, null, none));
			Assert.NotNull(GeneratedPack.TargetRefusal(alias, null, pack, new[] { Wad(pack) }));
			Assert.NotNull(GeneratedPack.TargetRefusal(pack, null, alias, new[] { Wad(alias) }));
			Assert.NotNull(GeneratedPack.TargetRefusal(pack, null, null, new[] { Wad(alias) }));
			Assert.NotNull(GeneratedPack.TargetRefusal(alias, null, pack, none));
			Assert.Null(GeneratedPack.TargetRefusal(pack, null, pack, new[] { Wad(pack) }));

			string other = Path.Combine(dir, "other.wad");
			Assert.Equal(0, link(pack, other));
			Assert.NotNull(GeneratedPack.TargetRefusal(other, pack, null, none));
			File.Delete(other);
			File.Delete(pack);
			Assert.NotNull(GeneratedPack.TargetRefusal(alias, null, null, none)); // Dangling link, not a new pack.
		}

		[Fact]
		public void NewPackResolvesItsParentAndTheResourceDirectory()
		{
			if(Environment.OSVersion.Platform != PlatformID.Unix) return;
			string folder = Directory.CreateDirectory(Path.Combine(dir, "textures")).FullName;
			string alias = Path.Combine(dir, "link");
			Assert.Equal(0, symlink(folder, alias));
			try
			{
				DataLocation real = new DataLocation(DataLocation.RESOURCE_DIRECTORY, folder, false, false, false, null);
				DataLocation linked = new DataLocation(DataLocation.RESOURCE_DIRECTORY, alias, false, false, false, null);
				Assert.Contains("directory resource", GeneratedPack.TargetRefusal(Path.Combine(alias, "new.wad"), null, null, new[] { real }));
				Assert.Contains("directory resource", GeneratedPack.TargetRefusal(Path.Combine(folder, "new.wad"), null, null, new[] { linked }));
				Assert.Null(GeneratedPack.TargetRefusal(Path.Combine(dir, "textures2", "new.wad"), null, null, new[] { linked }));
			}
			finally { Assert.Equal(0, unlink(alias)); }
		}

		[Fact]
		public void TargetRefusals()
		{
			string map = Path.Combine(dir, "map.wad");
			string loaded = Path.Combine(dir, "textures.wad");
			string current = Path.Combine(dir, "map_udbgen.wad");
			string folder = Path.Combine(dir, "folder");
			var resources = new List<DataLocation> { Wad(loaded), Wad(current), new DataLocation(DataLocation.RESOURCE_DIRECTORY, folder, false, false, false, null) };

			Assert.Contains("map's own file", GeneratedPack.TargetRefusal(map, map, current, resources));
			Assert.Contains("loaded resource", GeneratedPack.TargetRefusal(loaded, map, current, resources));
			Assert.Contains("directory resource", GeneratedPack.TargetRefusal(Path.Combine(folder, "sub", "gen.wad"), map, current, resources));
			Assert.Contains(".wad", GeneratedPack.TargetRefusal(Path.Combine(dir, "gen.pk3"), map, current, resources));
			Assert.Null(GeneratedPack.TargetRefusal(current, map, current, resources));
			Assert.Null(GeneratedPack.TargetRefusal(Path.Combine(dir, "other_udbgen.wad"), map, current, resources));
			Assert.Equal(current, GeneratedPack.DefaultPath(map));
		}

		#endregion

		#region ================== Names

		[Fact]
		public void NameAllocator()
		{
			GeneratedPack pack = GeneratedPack.Open(NewPack());
			GeneratedRecipe recipe = Recipe("FLOOR0_1", 2);
			var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			Func<string, bool> elsewhere = taken.Contains;

			// FLOOR_01 is the pack's own entry under another recipe
			Assert.Equal("FLOOR_02", pack.AllocateName("FLOOR0_1", recipe, elsewhere));
			taken.Add("FLOOR_02");
			Assert.Equal("FLOOR_03", pack.AllocateName("floor0_1", recipe, elsewhere));

			for(int i = 1; i <= 9; i++) taken.Add("FLOOR_0" + i);
			Assert.Equal("FLOOR_0A", pack.AllocateName("FLOOR0_1", recipe, elsewhere));
			for(int i = 10; i < 36; i++) taken.Add("FLOOR_" + GeneratedPack.Counter(i));
			Assert.Equal("FLOOR_10", pack.AllocateName("FLOOR0_1", recipe, elsewhere));
			for(int i = 36; i <= GeneratedPack.MAX_COUNTER; i++) taken.Add("FLOOR_" + GeneratedPack.Counter(i));
			Assert.Null(pack.AllocateName("FLOOR0_1", recipe, elsewhere));

			// Long names, paths and odd characters cap at 8 characters
			Assert.Equal("LONGF_01", pack.AllocateName("LONGFLATNAME", recipe, null));
			Assert.Equal("ROCKS_01", pack.AllocateName("textures/rock-s.wall.png", recipe, null));
			Assert.Equal("GEN_01", pack.AllocateName("[]--", recipe, null));
			Assert.All(new[] { "FLOOR_01", "LONGF_01", "GEN_01" }, n => Assert.True(n.Length <= 8));
		}

		[Fact]
		public void RetiredAndTypedNames()
		{
			string path = NewPack();
			GeneratedPack pack = GeneratedPack.Open(path);
			GeneratedManifest manifest = GeneratedManifest.Parse(pack.Manifest.ToText());
			manifest.Retired.Add("FLOOR_02");
			pack.Write(manifest, null);
			pack = GeneratedPack.Open(path);
			GeneratedRecipe recipe = Recipe("FLOOR0_1", 2);

			Assert.Equal("FLOOR_03", pack.AllocateName("FLOOR0_1", recipe, null));
			Assert.Contains("removed", pack.NameRefusal("floor_02", recipe, null));
			Assert.Contains("different generated texture", pack.NameRefusal("FLOOR_01", recipe, null));
			Assert.Null(pack.NameRefusal("FLOOR_01", Recipe("FLOOR0_1", 1), null));
			Assert.Contains("1 to 8", pack.NameRefusal("NINECHARS", recipe, null));
			Assert.Contains("1 to 8", pack.NameRefusal("BAD NAME", recipe, null));
			Assert.Contains("loaded resource", pack.NameRefusal("FLAT5", recipe, n => n == "FLAT5"));
			Assert.Null(pack.NameRefusal("MYNAME", recipe, n => n == "FLAT5"));
		}

		[Fact]
		public void SixteenOrientationsReduceToEight()
		{
			int[] q = { 0, -1, 1, 0 }, mx = { -1, 0, 0, 1 }, my = { 1, 0, 0, -1 }, id = { 1, 0, 0, 1 };
			Func<int[], int[], int[]> mul = (a, b) => new[] { a[0] * b[0] + a[1] * b[2], a[0] * b[1] + a[1] * b[3], a[2] * b[0] + a[3] * b[2], a[2] * b[1] + a[3] * b[3] };

			var recipes = new HashSet<GeneratedRecipe>();
			var matrices = new Dictionary<string, FlatOrientation>();
			List<string> wrong = new List<string>();
			for(int r = 0; r < 4; r++)
				foreach(bool x in new[] { false, true })
					foreach(bool y in new[] { false, true })
					{
						// R = Q^r * MY^y * MX^x, multiplied out independently of FlatOrientation
						int[] m = x ? mx : id;
						if(y) m = mul(my, m);
						for(int i = 0; i < r; i++) m = mul(q, m);

						FlatOrientation o = FlatOrientation.From(r, x, y);
						o.Matrix(out int xx, out int xy, out int yx, out int yy);
						if(!m.SequenceEqual(new[] { xx, xy, yx, yy })) wrong.Add("r" + r + (x ? " mx" : "") + (y ? " my" : "") + " -> " + o);
						string key = string.Join(",", m);
						if(matrices.TryGetValue(key, out FlatOrientation seen) && !seen.Equals(o)) wrong.Add(key + " has two forms");
						matrices[key] = o;
						recipes.Add(GeneratedRecipe.ForFlat("FLOOR0_1", GeneratedEntryKind.Flat, o, 5, 6, 64, 64, GeneratedOutputFormat.Boom));
					}

			Assert.Equal("", string.Join("; ", wrong));
			Assert.Equal(8, recipes.Count);
			Assert.Equal(8, matrices.Count);

			// Offsets wrap at the flat size, negative ones included
			Assert.Equal(Recipe("A", 0, 63, 1), Recipe("A", 0, -1, 65));
			Assert.NotEqual(Recipe("A", 0, 1, 0), Recipe("A", 0, 0, 1));
		}

		#endregion

		#region ================== Settings and launch

		[Fact]
		public void MapSettingsRoundTripAndPackGoesLast()
		{
			var cfg = new Configuration(true);
			new GeneratedTexturesMapSettings { PackPath = "/maps/x_udbgen.wad" }.Write(cfg);
			Assert.Equal("/maps/x_udbgen.wad", GeneratedTexturesMapSettings.Read(cfg).PackPath);
			new GeneratedTexturesMapSettings().Write(cfg);
			Assert.Null(GeneratedTexturesMapSettings.Read(cfg).PackPath);

			string pack = Path.Combine(dir, "x_udbgen.wad");
			var resources = new DataLocationList { Wad(Path.Combine(dir, "a.wad")) };
			Assert.True(GeneratedTexturesMapSettings.AppendPackResource(resources, pack));
			Assert.False(GeneratedTexturesMapSettings.AppendPackResource(resources, pack));
			Assert.Equal(pack, resources.Last().location);
			Assert.False(resources.Last().notfortesting);

			// Listed earlier by the user: moved last with its options
			DataLocation listed = Wad(pack);
			listed.notfortesting = true;
			resources = new DataLocationList { listed, Wad(Path.Combine(dir, "a.wad")) };
			Assert.True(GeneratedTexturesMapSettings.AppendPackResource(resources, pack));
			Assert.Equal(2, resources.Count);
			Assert.Equal(pack, resources.Last().location);
			Assert.True(resources.Last().notfortesting);
		}

		[Fact]
		public void OnlyAVanillaPackLeavesTheFileListForMerge()
		{
			string pack = Path.Combine(dir, "x_udbgen.wad");
			Assert.True(Launcher.IsMergedPack(Wad(pack), GeneratedOutputFormat.Vanilla, pack));
			Assert.False(Launcher.IsMergedPack(Wad(pack), GeneratedOutputFormat.Boom, pack));
			Assert.False(Launcher.IsMergedPack(Wad(pack), GeneratedOutputFormat.ZDoom, pack));
			Assert.False(Launcher.IsMergedPack(Wad(Path.Combine(dir, "other.wad")), GeneratedOutputFormat.Vanilla, pack));
			Assert.False(Launcher.IsMergedPack(Wad(pack), GeneratedOutputFormat.Vanilla, null));

			string other = Path.Combine(dir, "a.wad");
			var locations = new DataLocationList { Wad(other), Wad(pack) };
			string merge;
			Assert.Equal(new[] { other }, Launcher.WithoutMergedPack(locations, GeneratedOutputFormat.Vanilla, pack, out merge).Select(l => l.location).ToArray());
			Assert.Equal(pack, merge);
			Assert.Equal(new[] { other, pack }, Launcher.WithoutMergedPack(locations, GeneratedOutputFormat.Boom, pack, out merge).Select(l => l.location).ToArray());
			Assert.Null(merge);

			// Not for testing: neither %AP nor -merge
			DataLocation off = Wad(pack);
			off.notfortesting = true;
			Assert.Equal(new[] { other }, Launcher.WithoutMergedPack(new DataLocationList { Wad(other), off }, GeneratedOutputFormat.Vanilla, pack, out merge).Select(l => l.location).ToArray());
			Assert.Null(merge);

			Assert.Equal("-file \"a.wad\" -merge \"" + pack + "\"", Launcher.AddMergeParameter("-file \"a.wad\"", "-file %ap", pack));
			Assert.Equal("-warp 1", Launcher.AddMergeParameter("-warp 1", "-warp %L1", pack));
			Assert.Equal("-file \"a.wad\"", Launcher.AddMergeParameter("-file \"a.wad\"", "-file %AP", null));
		}

		[Theory]
		[InlineData("ZDoom_DoomDoom.cfg", "zdoom")]
		[InlineData("GZDoom_DoomHexen.cfg", "zdoom")]
		[InlineData("UZDoom_DoomUDMF.cfg", "zdoom")]
		[InlineData("Zandronum_DoomDoom.cfg", "zdoom")]
		[InlineData("Boom_Doom2Doom.cfg", "boom")]
		[InlineData("MBF21_Doom2Doom.cfg", "boom")]
		[InlineData("Eternity_Doom2Doom.cfg", "boom")]
		[InlineData("Eternity_DoomUDMF.cfg", "boom")]
		[InlineData("DSDADoom_DoomUDMF.cfg", "boom")]
		[InlineData("Helion_DoomUDMF.cfg", "boom")]
		[InlineData("EdgeC_Doom2Doom.cfg", "boom")]
		[InlineData("ZDaemon_DoomHexen.cfg", "boom")]
		[InlineData("Doom_Doom2Doom.cfg", "vanilla")]
		[InlineData("Heretic_HereticDoom.cfg", "vanilla")]
		public void GameConfigsNameTheirOutputFormat(string name, string format)
		{
			string configs = Path.Combine(Path.GetDirectoryName(typeof(Configuration).Assembly.Location), "Configurations");
			var cfg = new Configuration(Path.Combine(configs, name), true);
			Assert.False(cfg.ErrorResult, name + ": " + cfg.ErrorDescription);
			Assert.Equal(format, GeneratedFormats.Name(GeneratedFormats.ParseFormat(cfg.ReadSetting("generatedtextures", "vanilla"))));
		}

		[Fact]
		public void FormatNamesParseWithVanillaAsDefault()
		{
			Assert.Equal(GeneratedOutputFormat.ZDoom, GeneratedFormats.ParseFormat("ZDoom"));
			Assert.Equal(GeneratedOutputFormat.Boom, GeneratedFormats.ParseFormat(" boom "));
			Assert.Equal(GeneratedOutputFormat.Vanilla, GeneratedFormats.ParseFormat(null));
			Assert.Equal(GeneratedOutputFormat.Vanilla, GeneratedFormats.ParseFormat("png"));
		}

		#endregion

		#region ================== Reload

		[Fact]
		public void PackRewriteRebuildsOnlyThePackReader()
		{
			string pack = NewPack();
			string other = Path.Combine(dir, "other.wad");
			WriteWad(other, ("FF_START", new byte[0]), ("OTHERFL", Data("o", 4096)), ("FF_END", new byte[0]));
			GameConfiguration config = FlatConfig();

			// DetachReadersForReload checks the game config file, as a real reload does
			string configfile = Path.Combine(dir, "game.cfg");
			File.WriteAllText(configfile, "configuration");
			var map = (MapManager)RuntimeHelpers.GetUninitializedObject(typeof(MapManager));
			GC.SuppressFinalize(map);
			var info = (ConfigurationInfo)RuntimeHelpers.GetUninitializedObject(typeof(ConfigurationInfo));
			GC.SuppressFinalize(info);
			typeof(ConfigurationInfo).GetField("filename", Instance)!.SetValue(info, "game.cfg");
			typeof(MapManager).GetField("configinfo", Instance)!.SetValue(map, info);
			typeof(General).GetField("map", Static)!.SetValue(null, map);
			typeof(General).GetField("configspath", Static)!.SetValue(null, dir);

			var packreader = new WADReader(Wad(pack), config, true);
			var otherreader = new WADReader(Wad(other), config, true);
			try
			{
				var manager = (DataManager)RuntimeHelpers.GetUninitializedObject(typeof(DataManager));
				var containers = new List<DataReader> { otherreader, packreader };
				typeof(DataManager).GetField("containers", Instance)!.SetValue(manager, containers);
				typeof(DataManager).GetField("configurationfingerprint", Instance)!.SetValue(manager,
					ResourceFingerprint.Capture(Wad(configfile)));

				// The allocator sees other resources' lumps, not the pack's own
				HashSet<string> names = manager.LoadedLumpNames(pack);
				Assert.Contains("OTHERFL", names);
				Assert.DoesNotContain("FLOOR_01", names);

				Assert.True(manager.SuspendReader(pack));
				Assert.True(packreader.IsSuspended);
				Assert.False(otherreader.IsSuspended);
				GeneratedPack generated = GeneratedPack.Open(pack);
				GeneratedManifest manifest = GeneratedManifest.Parse(generated.Manifest.ToText());
				manifest.Entries.Add(Entry("FLOOR_02", Recipe("FLOOR0_1", 2)));
				generated.Write(manifest, new[] { new GeneratedLump("FLOOR_02", GeneratedNamespace.Flats, Data("two", 4096)) });

				using(var pool = manager.DetachReadersForReload())
				{
					Assert.True(pool.TryTake(Wad(other), out DataReader reused));
					Assert.True(ReferenceEquals(otherreader, reused));
					Assert.False(pool.TryTake(Wad(pack), out _));
				}
				Assert.Equal(new DataReader[] { packreader }, containers.ToArray());

				using(var rebuilt = new WADReader(Wad(pack), config, true))
				{
					Assert.Equal(Data("two", 4096), FlatData(rebuilt, "FLOOR_02"));
					Assert.Equal(Data("one", 4096), FlatData(rebuilt, "FLOOR_01"));
				}
			}
			finally
			{
				packreader.Dispose();
				otherreader.Dispose();
			}
		}

		#endregion
	}
}
