using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.ZDoom;
using System.Drawing;
using System.Reflection;
using System.Text;

namespace Builder.Tests
{
	[Collection("GeneralStatics")]
	public class LightBakePackTests : IDisposable
	{
		private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
		private static readonly string HashA = new string('a', 64), HashB = new string('b', 64), HashC = new string('c', 64);
		private readonly string dir = Path.Combine(Path.GetTempPath(), "udb-lightpack-" + Guid.NewGuid().ToString("N"));
		private readonly MapReferenceIndexTests.FakeMap fakemap = new MapReferenceIndexTests.FakeMap();
		private static readonly GeneratedUser Map01 = new GeneratedUser("/maps/a.wad", "MAP01"), Map02 = new GeneratedUser("/maps/a.wad", "MAP02");

		public LightBakePackTests() { Directory.CreateDirectory(dir); }

		public void Dispose()
		{
			fakemap.Dispose();
			Directory.Delete(dir, true);
		}

		#region ================== Helpers

		private static GeneratedEntry Patch(string name, string basename = "FLOOR0_1")
		{
			return new GeneratedEntry { Name = name, Kind = GeneratedEntryKind.LightPatch,
				Recipe = GeneratedRecipe.Stored(basename, GeneratedEntryKind.Flat, FlatOrientation.Identity, 0, 0, GeneratedOutputFormat.ZDoom) };
		}

		private static GeneratedEntry Lit(string name, string patch, string basename = "FLOOR0_1", string patchhash = null!, LightBakeRecord[]? records = null)
		{
			GeneratedEntry entry = new GeneratedEntry { Name = name, Kind = GeneratedEntryKind.Composite,
				Recipe = GeneratedRecipe.Stored(name, GeneratedEntryKind.Composite, FlatOrientation.Identity, 0, 0, GeneratedOutputFormat.ZDoom) };
			entry.Definition = LightBakeComposite.Definition(name, new LightBakeBase(basename, 64, 64), true, 128, 64, patch);
			entry.Light = new GeneratedLight { Base = basename, BaseKind = GeneratedEntryKind.Flat, BaseHash = HashA, Patch = patch,
				PatchHash = patchhash ?? HashB, Bake = HashC, Curve = "zandronum-gl" };
			foreach(LightBakeRecord r in records ?? new LightBakeRecord[0]) { entry.Light.Records.Add(r); entry.AddUser(r.User); }
			return entry;
		}

		private static LightBakeRecord Record(GeneratedUser user, LightBakeSurface surface, string geometry)
		{
			return new LightBakeRecord { User = user, Surface = surface, Geometry = geometry, Mapping = "pan 0,0" };
		}

		private static GeneratedManifest LitManifest()
		{
			GeneratedManifest manifest = new GeneratedManifest();
			manifest.Entries.Add(Patch("LP000001"));
			manifest.Entries.Add(Lit("LB000001", "LP000001", records: new[] { Record(Map01, LightBakeSurface.Floor, "0123456789abcdef") }));
			return manifest;
		}

		private static void Set(object o, string field, object value) { o.GetType().GetField(field, Instance)!.SetValue(o, value); }

		private static Sector Sector(MapSet map, int floor, int ceil)
		{
			Sector s = map.CreateSector();
			Set(s, "floorheight", floor);
			Set(s, "ceilheight", ceil);
			return s;
		}

		private static Linedef Line(MapSet map, Vertex a, Vertex b, Sector front, Sector? back)
		{
			Linedef l = map.CreateLinedef(a, b);
			map.CreateSidedef(l, true, front);
			if(back != null) map.CreateSidedef(l, false, back);
			return l;
		}

		// Two rooms side by side; created in either order, so indexes differ but positions don't
		internal static (MapSet map, Sector west, Sector east, Linedef shared) Rooms(bool eastfirst, int eastfloor = 16)
		{
			MapSet map = new MapSet();
			Sector west = null!, east = null!;
			if(eastfirst) { east = Sector(map, eastfloor, 112); west = Sector(map, 0, 128); }
			else { west = Sector(map, 0, 128); east = Sector(map, eastfloor, 112); }
			Vertex v0 = map.CreateVertex(new Vector2D(0, 0)), v1 = map.CreateVertex(new Vector2D(128, 0)), v2 = map.CreateVertex(new Vector2D(256, 0));
			Vertex v3 = map.CreateVertex(new Vector2D(0, 128)), v4 = map.CreateVertex(new Vector2D(128, 128)), v5 = map.CreateVertex(new Vector2D(256, 128));
			Line(map, v0, v1, west, null);
			Line(map, v3, v0, west, null);
			Line(map, v4, v3, west, null);
			Linedef shared = Line(map, v4, v1, west, east);
			Line(map, v1, v2, east, null);
			Line(map, v5, v4, east, null);
			Line(map, v2, v5, east, null);
			return (map, west, east, shared);
		}

		#endregion

		#region ================== Bake input

		[Fact]
		public void ABakeInputCarriesBaseNamesNotLightBakedNames()
		{
			GeneratedManifest manifest = LitManifest();
			manifest.Entries.Add(Patch("LP000002", "LB000002"));
			manifest.Entries.Add(Lit("LB000002", "LP000002", basename: "STARTAN2"));
			Dictionary<string, string> basenames = LightBakeBases.BaseNames(manifest);
			Assert.Equal(new[] { "LB000001", "LB000002" }, basenames.Keys.OrderBy(k => k));

			var (map, west, east, shared) = Rooms(false);
			west.SetFloorTexture("LB000001");
			west.SetCeilTexture("CEIL1_1");
			east.SetFloorTexture("FLOOR4_8");
			shared.Front.SetTextureHigh("LB000002");
			shared.Back.SetTextureLow("LB000002");
			shared.Front.SetTextureMid("-");
			Assert.Equal(3, LightBakeBases.SubstituteBaseNames(map, basenames));
			Assert.Equal(new[] { "FLOOR0_1", "CEIL1_1", "FLOOR4_8" }, new[] { west.FloorTexture, west.CeilTexture, east.FloorTexture });
			Assert.Equal(new[] { "STARTAN2", "-", "STARTAN2" }, new[] { shared.Front.HighTexture, shared.Front.MiddleTexture, shared.Back.LowTexture });
			Assert.Equal(Lump.MakeLongName("FLOOR0_1"), west.LongFloorTexture);

			// The emissive lookup maps names the same way; no pack maps nothing
			Assert.Equal("STARTAN2", LightBakeBases.BaseName(basenames, "LB000002"));
			Assert.Equal("CEIL1_1", LightBakeBases.BaseName(basenames, "CEIL1_1"));
			Assert.Equal("LB000002", LightBakeBases.BaseName(null!, "LB000002"));
			Assert.Empty(LightBakeBases.BaseNames(null!));
			Assert.Equal(0, LightBakeBases.SubstituteBaseNames(map, null!));

			// A light-baked name the pack doesn't list refuses the bake rather than reaching the baker
			Assert.Null(LightBakeBases.UnknownLightName(map, basenames));
			west.SetCeilTexture("LB00000Z");
			Assert.Equal("LB00000Z", LightBakeBases.UnknownLightName(map, basenames));
			west.SetCeilTexture("LBRICK1");
			Assert.Null(LightBakeBases.UnknownLightName(map, basenames));
		}

		#endregion

		#region ================== Manifest

		// The records block's exact text, in the order and layout real packs already hold
		[Fact]
		public void LightRecordsAreWrittenSortedAndNumberedInOrder()
		{
			GeneratedManifest manifest = new GeneratedManifest();
			manifest.Entries.Add(Patch("LP000001"));
			manifest.Entries.Add(Lit("LB000001", "LP000001", records: new[] { Record(Map02, LightBakeSurface.Floor, "b"),
				Record(Map01, LightBakeSurface.Ceiling, "c"), Record(Map01, LightBakeSurface.Floor, "b"), Record(Map01, LightBakeSurface.Floor, "a") }));
			string text = manifest.ToText().Replace("\r\n", "\n");
			int start = text.IndexOf("\t\t\trecords\n", StringComparison.Ordinal);
			Assert.True(start >= 0, text);
			Func<int, string, string, string> record = (n, map, rest) => "\t\t\t\t\n\t\t\t\trecord" + n + "\n\t\t\t\t{\n\t\t\t\t\tfile = \"/maps/a.wad\";\n"
				+ "\t\t\t\t\tmap = \"" + map + "\";\n" + rest + "\t\t\t\t\tmapping = \"pan 0,0\";\n\t\t\t\t}\n";
			string expected = "\t\t\trecords\n\t\t\t{\n"
				+ record(1, "MAP01", "\t\t\t\t\tsurface = \"floor\";\n\t\t\t\t\tgeometry = \"a\";\n")
				+ record(2, "MAP01", "\t\t\t\t\tsurface = \"floor\";\n\t\t\t\t\tgeometry = \"b\";\n")
				+ record(3, "MAP01", "\t\t\t\t\tsurface = \"ceiling\";\n\t\t\t\t\tgeometry = \"c\";\n")
				+ record(4, "MAP02", "\t\t\t\t\tsurface = \"floor\";\n\t\t\t\t\tgeometry = \"b\";\n")
				+ "\t\t\t}\n";
			Assert.Equal(expected, text.Substring(start, Math.Min(expected.Length, text.Length - start)));
		}

		[Fact]
		public void LightEntriesRoundTripAtTheLightVersion()
		{
			GeneratedManifest manifest = LitManifest();
			LightBakeRecord record = manifest.Find("LB000001").Light.Records[0];
			record.Fields.Add("light", 16);
			record.Fields.Add("lightfloor", -8);
			record.Fields.Add("xpanningfloor", 0.1);
			record.Fields.Add("comment", "a \"quoted\" note");
			record.Fields.Add("lightfloorabsolute", true);
			record.Absent.Add("lightabsolute");
			record.Flags.Add("nofakecontrast", false);

			string text = manifest.ToText();
			GeneratedManifest parsed = GeneratedManifest.Parse(text);

			Assert.Equal(GeneratedManifest.LIGHT_VERSION, parsed.Version);
			Assert.Equal(text, parsed.ToText());
			GeneratedLight light = parsed.Find("lb000001").Light;
			Assert.Equal("LP000001", light.Patch);
			Assert.Equal(GeneratedEntryKind.Flat, light.BaseKind);
			LightBakeRecord back = light.Records.Single();
			Assert.Equal(Map01, back.User);
			Assert.Equal(LightBakeSurface.Floor, back.Surface);
			Assert.Equal(16, back.Fields["light"]);
			Assert.Equal(0.1, back.Fields["xpanningfloor"]);
			Assert.Equal("a \"quoted\" note", back.Fields["comment"]);
			Assert.Equal(true, back.Fields["lightfloorabsolute"]);
			Assert.Equal(new[] { "lightabsolute" }, back.Absent);
			Assert.False(back.Flags["nofakecontrast"]);
			Assert.Equal(GeneratedEntryKind.LightPatch, parsed.Find("LP000001").Kind);
		}

		[Fact]
		public void OnlyALightEntryRaisesTheVersion()
		{
			GeneratedManifest manifest = new GeneratedManifest();
			manifest.Entries.Add(new GeneratedEntry { Name = "FLOOR_01", Kind = GeneratedEntryKind.Flat,
				Recipe = GeneratedRecipe.ForFlat("FLOOR0_1", GeneratedEntryKind.Flat, FlatOrientation.Identity, 3, 0, 64, 64, GeneratedOutputFormat.ZDoom) });
			Assert.Equal(1, GeneratedManifest.Parse(manifest.ToText()).Version);

			GeneratedManifest lit = LitManifest();
			GeneratedTexturesBookkeeping.Remove(lit, new[] { "LB000001", "LP000001" });
			Assert.Equal(1, GeneratedManifest.Parse(lit.ToText()).Version);
		}

		[Theory]
		[InlineData("lightpatch")]
		[InlineData("light")]
		public void OlderVersionsRefuseLightData(string what)
		{
			// The light block alone: its patch entry downgraded to a plain patch
			string text = LitManifest().ToText().Replace("version = " + GeneratedManifest.LIGHT_VERSION + ";", "version = 3;").Replace("\"lightpatch\"", "\"patch\"");
			if(what == "lightpatch")
			{
				GeneratedManifest patchonly = new GeneratedManifest();
				patchonly.Entries.Add(Patch("LP000001"));
				text = patchonly.ToText().Replace("version = " + GeneratedManifest.LIGHT_VERSION + ";", "version = 3;");
			}
			Assert.Contains("version = 3;", text);
			Assert.Contains(what == "light" ? "invalid light block" : "needs version", Assert.Throws<FormatException>(() => GeneratedManifest.Parse(text)).Message);
		}

		[Fact]
		public void ALightTextureNeedsItsPatchEntryAndMustDrawIt()
		{
			GeneratedManifest nopatch = new GeneratedManifest();
			nopatch.Entries.Add(Lit("LB000001", "LP000001"));
			Assert.Contains("no light patch", Assert.Throws<FormatException>(() => GeneratedManifest.Parse(nopatch.ToText())).Message);

			GeneratedManifest wrongpatch = LitManifest();
			wrongpatch.Find("LB000001").Light.Patch = "LP000002";
			wrongpatch.Entries.Add(Patch("LP000002"));
			Assert.Contains("doesn't draw", Assert.Throws<FormatException>(() => GeneratedManifest.Parse(wrongpatch.ToText())).Message);
		}

		[Fact]
		public void PatchesBelongToOneTextureAndNameItsBase()
		{
			GeneratedManifest otherbase = new GeneratedManifest();
			otherbase.Entries.Add(Patch("LP000001", "FLOOR0_2"));
			otherbase.Entries.Add(Lit("LB000001", "LP000001"));
			Assert.Contains("doesn't name the base", Assert.Throws<FormatException>(() => GeneratedManifest.Parse(otherbase.ToText())).Message);

			GeneratedManifest shared = LitManifest();
			shared.Entries.Add(Lit("LB000002", "LP000001", patchhash: HashC));
			Assert.Contains("more than one", Assert.Throws<FormatException>(() => GeneratedManifest.Parse(shared.ToText())).Message);

			GeneratedManifest badgeometry = LitManifest();
			badgeometry.Find("LB000001").Light.Records[0].Geometry = "not-a-hash";
			Assert.Throws<FormatException>(() => GeneratedManifest.Parse(badgeometry.ToText()));
		}

		[Fact]
		public void RecipeLookupAndDedupIgnoreEachOther()
		{
			GeneratedManifest manifest = LitManifest();
			// The light patch's recipe equals an identity ZDoom copy of its base
			Assert.Null(manifest.FindByRecipe(GeneratedRecipe.ForFlat("FLOOR0_1", GeneratedEntryKind.Flat, FlatOrientation.Identity, 0, 0, 64, 64, GeneratedOutputFormat.ZDoom)));
			Assert.Equal("LB000001", manifest.FindLight("floor0_1", GeneratedEntryKind.Flat, HashB)!.Name);
			Assert.Null(manifest.FindLight("FLOOR0_1", GeneratedEntryKind.Texture, HashB));
			Assert.Null(manifest.FindLight("FLOOR0_1", GeneratedEntryKind.Flat, HashA));
		}

		[Fact]
		public void CompositeEditorWontEditALightTexture()
		{
			string path = Path.Combine(dir, "lit.wad");
			GeneratedPack pack = GeneratedPack.Open(path);
			GeneratedManifest manifest = LitManifest();
			pack.Write(manifest, new[] { new GeneratedLump("LP000001", GeneratedNamespace.Patches, LightBakeComposite.PatchPng(new int[128 * 64], 128, 64)) });
			pack = GeneratedPack.Open(path);
			Assert.True(pack.IsWritable, pack.ReadOnlyReason);
			string definition = pack.Manifest.Find("LB000001").Definition;
			Assert.Contains("light-baked", pack.PrepareComposite("LB000001", definition, definition, null!, out _));
		}

		private static string Geometry(int i) { return i.ToString("x16"); }

		// The parse reads blocks unordered and restores order from the key numbers: record10 must follow record9, not record1
		[Fact]
		public void ManifestParseKeepsRecordOrderPastNine()
		{
			var records = new List<LightBakeRecord>();
			for(int i = 0; i < 13; i++) records.Add(Record(Map01, LightBakeSurface.Floor, Geometry(i < 9 ? i : i - 1)));
			// Same key and mapping, written as record9 and record10 by the stable sort; Find returns the later one
			records[8].Fields.Add("light", 1);
			records[9].Fields.Add("light", 2);
			records.Reverse(0, 8);
			GeneratedManifest manifest = new GeneratedManifest();
			manifest.Entries.Add(Patch("LP000001"));
			GeneratedEntry lit = Lit("LB000001", "LP000001", records: records.ToArray());
			for(int i = 13; i >= 2; i--) lit.AddUser(new GeneratedUser("/maps/a.wad", "MAP" + i.ToString("00")));
			manifest.Entries.Add(lit);

			string text = manifest.ToText();
			Assert.Contains("record10", text);
			GeneratedManifest parsed = GeneratedManifest.Parse(text);
			Assert.Equal(text, parsed.ToText());
			GeneratedLight light = parsed.Find("LB000001").Light;
			Assert.Equal(Enumerable.Range(0, 13).Select(i => Geometry(i < 9 ? i : i - 1)), light.Records.Select(r => r.Geometry));
			Assert.Equal(1, light.Records[8].Fields["light"]);
			Assert.Equal(2, light.Records[9].Fields["light"]);
			Assert.Equal(2, light.Records.Find(Map01, LightBakeSurface.Floor, Geometry(8))!.Fields["light"]);
			Assert.Equal(Enumerable.Range(1, 13).Select(i => "MAP" + i.ToString("00")), parsed.Find("LB000001").Users.Select(u => u.Map));
		}

		[Fact]
		public void ManifestParseKeepsEntryOrderPastNine()
		{
			GeneratedManifest manifest = new GeneratedManifest();
			// Composites are written in memory order, which here isn't name order
			foreach(int i in new[] { 7, 3, 12, 1, 10, 5, 8, 2, 11, 4, 9, 6 })
			{
				string n = i.ToString("000000");
				manifest.Entries.Add(Patch("LP" + n));
				manifest.Entries.Add(Lit("LB" + n, "LP" + n));
			}
			string text = manifest.ToText();
			Assert.Contains("entry24", text);
			List<string> written = System.Text.RegularExpressions.Regex.Matches(text, "\\bname = \"([A-Z0-9_]+)\";").Cast<System.Text.RegularExpressions.Match>()
				.Select(m => m.Groups[1].Value).ToList();
			Assert.Equal(24, written.Count);
			GeneratedManifest parsed = GeneratedManifest.Parse(text);
			Assert.Equal(written, parsed.Entries.Select(e => e.Name));
			Assert.Equal(text, parsed.ToText());
		}

		// A hand-written block with other keys reads numbered keys first, then the rest by ordinal key
		[Fact]
		public void ManifestParseOrdersUnnumberedKeysByName()
		{
			GeneratedManifest manifest = new GeneratedManifest();
			manifest.Entries.Add(Patch("LP000001"));
			manifest.Entries.Add(Lit("LB000001", "LP000001", records: new[] { Record(Map01, LightBakeSurface.Floor, Geometry(1)),
				Record(Map01, LightBakeSurface.Floor, Geometry(2)), Record(Map01, LightBakeSurface.Floor, Geometry(3)) }));
			string text = manifest.ToText();
			Assert.Contains("record3", text);
			text = text.Replace("record1", "b").Replace("record2", "a").Replace("record3", "record03");
			Assert.Equal(new[] { Geometry(3), Geometry(2), Geometry(1) }, GeneratedManifest.Parse(text).Find("LB000001").Light.Records.Select(r => r.Geometry));
		}

		private static double ManifestRoundTripSeconds(int n)
		{
			var records = new LightBakeRecord[n];
			for(int i = 0; i < n; i++) records[i] = Record(Map01, LightBakeSurface.Middle, Geometry(i));
			GeneratedManifest manifest = new GeneratedManifest();
			manifest.Entries.Add(Patch("LP000001"));
			manifest.Entries.Add(Lit("LB000001", "LP000001", records: records));
			System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
			GeneratedManifest parsed = GeneratedManifest.Parse(manifest.ToText());
			clock.Stop();
			Assert.Equal(n, parsed.Find("LB000001").Light.Records.Count);
			return clock.Elapsed.TotalSeconds;
		}

		[Fact]
		public void ManifestRoundTripStaysLinearInOneEntrysRecords()
		{
			ManifestRoundTripSeconds(200); // JIT warm-up, untimed
			// Best of two per size: a stall on a busy machine lands in one run, not both
			double small = Math.Min(ManifestRoundTripSeconds(4000), ManifestRoundTripSeconds(4000));
			double large = Math.Min(ManifestRoundTripSeconds(16000), ManifestRoundTripSeconds(16000));
			Console.WriteLine("manifest round trip: 4000 records " + small.ToString("0.000") + " s, 16000 records " + large.ToString("0.000")
				+ " s, ratio " + (large / small).ToString("0.00"));
			// Linear is 4 (a little over with the sorts); a parse that scans a block's keys per key gives about 12
			Assert.True(large <= 8 * small, "16000 records took " + large + " s, 4000 took " + small + " s");
		}

		#endregion

		#region ================== Pack and bookkeeping

		[Fact]
		public void RemovingALightTextureDropsItsDefinitionAndPatchLump()
		{
			string path = Path.Combine(dir, "lit.wad");
			GeneratedPack pack = GeneratedPack.Open(path);
			GeneratedManifest manifest = LitManifest();
			manifest.Entries.Add(Patch("LP000002"));
			manifest.Entries.Add(Lit("LB000002", "LP000002", patchhash: HashC));
			byte[] png = LightBakeComposite.PatchPng(new int[128 * 64], 128, 64);
			pack.Write(manifest, new[] { new GeneratedLump("LP000001", GeneratedNamespace.Patches, png), new GeneratedLump("LP000002", GeneratedNamespace.Patches, png) });
			pack = GeneratedPack.Open(path);
			Assert.True(pack.IsWritable, pack.ReadOnlyReason);

			// LB000002 has no user: Remove Unused offers it and its patch; LP000001 is held by LB000001
			var statuses = pack.Manifest.Entries.Select(e => new GeneratedEntryStatus { Entry = e, UsedByOpenMap = false }).ToList();
			GeneratedTexturesBookkeeping.MarkDependencies(statuses);
			List<string> unused = GeneratedTexturesBookkeeping.Unused(statuses).Select(e => e.Name).OrderBy(n => n).ToList();
			Assert.Equal(new[] { "LB000002", "LP000002" }, unused);

			GeneratedManifest removed = GeneratedManifest.Parse(pack.Manifest.ToText());
			GeneratedTexturesBookkeeping.Remove(removed, unused);
			pack.Write(removed, null);
			string[] names;
			using(WAD wad = new WAD(path, true)) names = wad.Lumps.Select(l => l.Name).ToArray();
			Assert.Contains("LP000001", names);
			Assert.DoesNotContain("LP000002", names);
			Assert.DoesNotContain("LB000002", Encoding.ASCII.GetString(ReadLump(path, "TEXTURES")));
			Assert.Contains("LB000001", Encoding.ASCII.GetString(ReadLump(path, "TEXTURES")));
		}

		private static byte[] ReadLump(string path, string name)
		{
			using(WAD wad = new WAD(path, true))
			{
				Lump lump = wad.FindLump(name);
				using(BinaryReader reader = new BinaryReader(lump.GetSafeStream())) return reader.ReadBytes(lump.Length);
			}
		}

		[Fact]
		public void LightNamesSharetheirCounterAndSkipTakenNames()
		{
			string path = Path.Combine(dir, "names.wad");
			GeneratedPack pack = GeneratedPack.Open(path);
			GeneratedManifest manifest = LitManifest();
			manifest.Retired.Add("LP000002");
			pack.Write(manifest, new[] { new GeneratedLump("LP000001", GeneratedNamespace.Patches, LightBakeComposite.PatchPng(new int[128 * 64], 128, 64)) });
			pack = GeneratedPack.Open(path);

			// 1 is an entry, 2's patch name is retired, 3's texture name is a loaded resource
			string texture, patch;
			int next = pack.AllocateLightNames(1, n => n == "LB000003", out texture, out patch);
			Assert.Equal(("LB000004", "LP000004", 5), (texture, patch, next));
			next = pack.AllocateLightNames(next, null!, out texture, out patch);
			Assert.Equal(("LB000005", "LP000005", 6), (texture, patch, next));
			Assert.Equal("00000Z", GeneratedPack.LightCounter(35));
			Assert.Equal("000010", GeneratedPack.LightCounter(36));
			Assert.Equal(-1, pack.AllocateLightNames(GeneratedPack.MAX_LIGHT_COUNTER + 1, null!, out texture, out patch));
		}

		[Fact]
		public void SavingKeepsRecordsAndDropsOnlyRetexturedSurfaces()
		{
			var (map, west, east, shared) = Rooms(false);
			Sidedef upper = shared.Back!;
			Set(west, "floortexname", "LB000001");
			Set(east, "floortexname", "LB000001");
			Set(upper, "texnamehigh", "LB000002");
			GeneratedManifest manifest = new GeneratedManifest();
			manifest.Entries.Add(Patch("LP000001"));
			manifest.Entries.Add(Patch("LP000002"));
			manifest.Entries.Add(Lit("LB000001", "LP000001", records: new[]
			{
				Record(Map01, LightBakeSurface.Floor, LightBakeGeometry.Plane(west, false)),
				Record(Map01, LightBakeSurface.Floor, LightBakeGeometry.Plane(east, false)),
				Record(Map02, LightBakeSurface.Floor, "elsewhere"),
			}));
			manifest.Entries.Add(Lit("LB000002", "LP000002", patchhash: HashC, records: new[] { Record(Map01, LightBakeSurface.Upper, LightBakeGeometry.Wall(upper, LightBakeSurface.Upper, "F_SKY1")) }));
			string[] lit = { "LB000001", "LB000002" };
			Func<GeneratedUser, string[], bool> save = (user, history) => GeneratedTexturesBookkeeping.UpdateAfterSave(manifest, user,
				GeneratedTexturesBookkeeping.UsedNames(map), LightBakeGeometry.Shown(map, lit, "F_SKY1"), history);

			// Unchanged: nothing to write
			Assert.False(save(Map01, null!));
			Assert.Equal(3, manifest.Find("LB000001").Light.Records.Count);

			// Retexturing the east floor drops its record only; another map's records stay
			Set(east, "floortexname", "FLOOR0_1");
			Assert.True(save(Map01, null!));
			Assert.Equal(new[] { LightBakeGeometry.Plane(west, false), "elsewhere" }, manifest.Find("LB000001").Light.Records.Select(r => r.Geometry));
			Assert.Single(manifest.Find("LB000002").Light.Records);

			// A surface still on its name but edited keeps its record (stale, not lost)
			Set(east, "floorheight", 40);
			Assert.False(save(Map01, null!));
			Assert.Single(manifest.Find("LB000002").Light.Records);

			// Retexturing it drops the user, but the record stays while undo can bring the name back
			Set(upper, "texnamehigh", "STARTAN3");
			Assert.True(save(Map01, new[] { "LB000002" }));
			Assert.DoesNotContain(Map01, manifest.Find("LB000002").Users);
			Assert.Single(manifest.Find("LB000002").Light.Records);
			Assert.True(save(Map01, new string[0]));
			Assert.Empty(manifest.Find("LB000002").Light.Records);
		}

		[Fact]
		public void RestoreFindsSurfacesByGeometryAfterIndexesRenumber()
		{
			var built = Rooms(false);
			LightBakeRecord floor = Record(Map01, LightBakeSurface.Floor, LightBakeGeometry.Plane(built.west, false));
			floor.Fields.Add("lightfloor", 8);
			floor.Absent.Add("lightfloorabsolute");
			LightBakeRecord upper = Record(Map01, LightBakeSurface.Upper, LightBakeGeometry.Wall(built.shared.Back!, LightBakeSurface.Upper, "F_SKY1"));
			upper.Absent.UnionWith(LightBakeFields.Sidedef);
			upper.Flags.Add(LightBakeFields.NoFakeContrast, false);
			GeneratedManifest manifest = new GeneratedManifest();
			manifest.Entries.Add(Patch("LP000001"));
			manifest.Entries.Add(Lit("LB000001", "LP000001", records: new[] { floor }));
			manifest.Entries.Add(Patch("LP000002", "STARTAN2"));
			GeneratedEntry wall = Lit("LB000002", "LP000002", basename: "STARTAN2", patchhash: HashC, records: new[] { upper });
			wall.Light.BaseKind = GeneratedEntryKind.Texture;
			manifest.Entries.Add(wall);

			// The same rooms built in another order: every index differs, positions don't
			var (map, west, east, shared) = Rooms(true);
			Assert.NotEqual(built.west.Index, west.Index);
			west.SetFloorTexture("LB000001");
			east.SetFloorTexture("LB000001");
			LightBakeFields.SetBaked(west.Fields, LightBakeFields.Plane(false), 200);
			shared.Back!.SetTextureHigh("LB000002");
			LightBakeFields.SetBaked(shared.Back, 180);

			// Out of scope stays; the east floor has no record and is listed
			LightBakeRestoreResult none = LightBakeRestore.Restore(map, manifest, Map01, "F_SKY1", new LightBakeScope { Plane = (s, c) => false, Side = sd => false });
			Assert.Equal(0, none.Planes + none.Sidedefs);
			LightBakeRestoreResult result = LightBakeRestore.Restore(map, manifest, Map01, "F_SKY1", new LightBakeScope());
			Assert.Equal(1, result.Planes);
			Assert.Equal(1, result.Sidedefs);
			Assert.Equal(new[] { "sector " + east.Index + " floor" }, result.Unmatched);
			Assert.Equal("FLOOR0_1", west.FloorTexture);
			Assert.Equal(8, west.Fields.GetValue("lightfloor", 0));
			Assert.False(west.Fields.ContainsKey("lightfloorabsolute"));
			Assert.Equal("LB000001", east.FloorTexture);
			Assert.Equal("STARTAN2", shared.Back.HighTexture);
			Assert.False(shared.Back.Fields.ContainsKey("light"));
			Assert.False(shared.Back.IsFlagSet(LightBakeFields.NoFakeContrast));
			// Records stay: undo can bring the names back
			Assert.Single(manifest.Find("LB000001").Light.Records);
		}

		[Fact]
		public void SaveAsAdoptsTheRecordsOfTheSurfacesItShows()
		{
			var (map, west, east, shared) = Rooms(false);
			Set(west, "floortexname", "LB000001");
			Set(east, "floortexname", "LB000001");
			LightBakeRecord westrecord = Record(Map01, LightBakeSurface.Floor, LightBakeGeometry.Plane(west, false));
			westrecord.Fields.Add("lightfloor", 12);
			westrecord.Absent.Add("lightfloorabsolute");
			GeneratedManifest manifest = new GeneratedManifest();
			manifest.Entries.Add(Patch("LP000001"));
			// The east floor's only record is another map lump's, from an identical room
			GeneratedUser other = new GeneratedUser("/maps/a.wad", "MAP05");
			manifest.Entries.Add(Lit("LB000001", "LP000001", records: new[] { westrecord, Record(other, LightBakeSurface.Floor, LightBakeGeometry.Plane(east, false)) }));

			GeneratedUser saved = new GeneratedUser("/maps/b.wad", "MAP01");
			Assert.True(GeneratedTexturesBookkeeping.UpdateAfterSave(manifest, saved, GeneratedTexturesBookkeeping.UsedNames(map),
				LightBakeGeometry.Shown(map, new[] { "LB000001" }, "F_SKY1"), null!));
			GeneratedEntry entry = manifest.Find("LB000001");
			Assert.Contains(saved, entry.Users);
			List<LightBakeRecord> mine = entry.Light.Records.Where(r => r.User.Equals(saved)).OrderBy(r => r.Geometry == westrecord.Geometry ? 0 : 1).ToList();
			Assert.Equal(2, mine.Count);
			Assert.Equal(12, mine[0].Fields["lightfloor"]);
			Assert.Contains("lightfloorabsolute", mine[0].Absent);
			Assert.NotSame(westrecord.Fields, mine[0].Fields);
			// The originals stay with their files; a second save changes nothing
			Assert.Equal(4, entry.Light.Records.Count);
			Assert.False(GeneratedTexturesBookkeeping.UpdateAfterSave(manifest, saved, GeneratedTexturesBookkeeping.UsedNames(map),
				LightBakeGeometry.Shown(map, new[] { "LB000001" }, "F_SKY1"), null!));
		}

		[Fact]
		public void LightStalenessFollowsTheBaseAndTheOpenMapsSurfaces()
		{
			var (map, west, east, shared) = Rooms(false);
			Sidedef upper = shared.Back!;
			Set(west, "floortexname", "LB000001");
			Set(upper, "texnamehigh", "LB000002");
			LightBakeMapRules rules = new LightBakeMapRules();
			LightBakeRecord floor = Record(Map01, LightBakeSurface.Floor, LightBakeGeometry.Plane(west, false));
			floor.Mapping = LightBakeFields.PlaneMapping(west, false);
			LightBakeRecord wall = Record(Map01, LightBakeSurface.Upper, LightBakeGeometry.Wall(upper, LightBakeSurface.Upper, rules.SkyFlat));
			wall.Mapping = LightBakeFields.WallMapping(upper, LightBakeSurface.Upper, rules);
			// Map02's record of the same floor has another mapping: only the open map's own records count
			LightBakeRecord other = Record(Map02, LightBakeSurface.Floor, floor.Geometry);
			other.Mapping = "elsewhere";
			GeneratedEntry flat = Lit("LB000001", "LP000001", records: new[] { floor, other });
			GeneratedEntry tex = Lit("LB000002", "LP000002", records: new[] { wall });
			string reason = null!;
			Func<GeneratedEntry, string?, string?, GeneratedEntryState> state = (entry, hash, refusal) =>
			{
				Dictionary<string, List<LightBakeShown>> shown = LightBakeGeometry.Shown(map, new[] { "LB000001", "LB000002" }, rules.SkyFlat, rules);
				shown.TryGetValue(entry.Name, out List<LightBakeShown>? surfaces);
				return GeneratedTexturesBookkeeping.LightStaleness(entry, hash == null ? null! : new LightBakeBase("FLOOR0_1", 64, 64, hash), refusal!, surfaces!, Map01, null!, out reason);
			};

			// Another map's record isn't checked; the hash compares without case
			Assert.Equal(GeneratedEntryState.Current, state(flat, HashA, null));
			Assert.Null(reason);
			Assert.Equal(GeneratedEntryState.Current, state(tex, HashA.ToUpperInvariant(), null));
			Assert.Equal(GeneratedEntryState.Stale, state(flat, HashB, null));
			Assert.Contains("FLOOR0_1 changed", reason);
			Assert.Equal(GeneratedEntryState.SourceMissing, state(flat, null, LightBakeBases.Missing));
			Assert.Equal(GeneratedEntryState.SourceMissing, state(flat, null, null));
			Assert.Equal(GeneratedEntryState.Stale, state(flat, null, LightBakeBases.Scaled));
			Assert.Contains(LightBakeBases.Scaled, reason);

			// Terrain compares after the hash, exactly; a pack whose TERRAIN texture blocks the carry ignores it
			Assert.Equal(GeneratedEntryState.Stale, GeneratedTexturesBookkeeping.LightStaleness(flat, new LightBakeBase("FLOOR0_1", 64, 64, HashA, terrain: "Water"), null!, null!, Map01, null!, out reason));
			Assert.Equal("FLOOR0_1 terrain changed", reason);
			flat.Terrain = "Water";
			Assert.Equal(GeneratedEntryState.Stale, state(flat, HashA, null));
			Assert.Equal("FLOOR0_1 terrain changed", reason);
			Assert.Equal(GeneratedEntryState.Current, GeneratedTexturesBookkeeping.LightStaleness(flat, new LightBakeBase("FLOOR0_1", 64, 64, HashA), null!, null!, Map01, null!, out reason, terrainblocked: true));

			// With no TERRAIN lump loaded only a lost mapping is ignored; a map not using the entry never checks its terrain
			Assert.Equal(GeneratedEntryState.Current, GeneratedTexturesBookkeeping.LightStaleness(flat, new LightBakeBase("FLOOR0_1", 64, 64, HashA), null!, null!, Map01, null!, out reason, terrainloaded: false));
			Assert.Equal(GeneratedEntryState.Stale, GeneratedTexturesBookkeeping.LightStaleness(flat, new LightBakeBase("FLOOR0_1", 64, 64, HashA, terrain: "Lava"), null!, null!, Map01, null!, out reason, terrainloaded: false));
			Assert.Equal(GeneratedEntryState.Current, GeneratedTexturesBookkeeping.LightStaleness(flat, new LightBakeBase("FLOOR0_1", 64, 64, HashA, terrain: "Lava"), null!, null!, new GeneratedUser("/maps/b.wad", "MAP01"), null!, out reason));
			Assert.Equal(GeneratedEntryState.Stale, state(flat, HashB, null));
			Assert.Equal("FLOOR0_1 changed", reason);
			flat.Terrain = string.Empty;

			west.Fields.Add("xpanningfloor", new UniValue(CodeImp.DoomBuilder.Types.UniversalType.Float, 8.0));
			Set(upper, "offsetx", 8);
			Assert.Equal(GeneratedEntryState.Stale, state(flat, HashA, null));
			Assert.Equal("1 surface(s) realigned", reason);
			Assert.Equal(GeneratedEntryState.Stale, state(tex, HashA, null));
			Assert.Equal("1 surface(s) realigned", reason);
			west.Fields.Remove("xpanningfloor");
			Set(upper, "offsetx", 0);
			Assert.Equal(GeneratedEntryState.Current, state(tex, HashA, null));

			// A reshaped room, and the name copied by hand onto a surface the bake never saw
			Set(west, "floorheight", 8);
			Set(east, "floortexname", "LB000001");
			Assert.Equal(GeneratedEntryState.Stale, state(flat, HashA, null));
			Assert.Equal("2 surface(s) moved or reshaped", reason);
		}

		[Fact]
		public void RecordsKeepTheirLightSourcesThroughTheManifest()
		{
			GeneratedManifest manifest = LitManifest();
			string plain = manifest.ToText();
			Assert.DoesNotContain("sources", plain);
			Assert.Equal("", GeneratedManifest.Parse(plain).Find("LB000001").Light.Records.Single().Sources);

			manifest.Find("LB000001").Light.Records.Single().Sources = "fedcba9876543210";
			string text = manifest.ToText();
			GeneratedManifest parsed = GeneratedManifest.Parse(text);
			Assert.Equal(GeneratedManifest.LIGHT_VERSION, parsed.Version);
			LightBakeRecord record = parsed.Find("LB000001").Light.Records.Single();
			Assert.Equal("fedcba9876543210", record.Sources);
			Assert.Equal("fedcba9876543210", record.CopyFor(Map02).Sources);
			Assert.Throws<FormatException>(() => GeneratedManifest.Parse(text.Replace("fedcba9876543210", "fedcba987654321")));
			Assert.Throws<FormatException>(() => GeneratedManifest.Parse(text.Replace("fedcba9876543210", "FEDCBA9876543210")));
		}

		[Fact]
		public void SurfacesBakedFromOtherLightSourcesAreStaleAndCounted()
		{
			const string Old = "1111111111111111", New = "2222222222222222";
			var (map, west, east, shared) = Rooms(false);
			Set(west, "floortexname", "LB000001");
			Set(east, "floortexname", "LB000001");
			LightBakeRecord tracked = Record(Map01, LightBakeSurface.Floor, LightBakeGeometry.Plane(west, false));
			tracked.Sources = Old;
			LightBakeRecord untracked = Record(Map01, LightBakeSurface.Floor, LightBakeGeometry.Plane(east, false));
			LightBakeRecord other = Record(Map02, LightBakeSurface.Floor, tracked.Geometry);
			other.Sources = Old;
			GeneratedManifest manifest = new GeneratedManifest();
			manifest.Entries.Add(Patch("LP000001"));
			manifest.Entries.Add(Lit("LB000001", "LP000001", records: new[] { tracked, untracked, other }));
			GeneratedEntry first = manifest.Find("LB000001");
			Func<Dictionary<string, List<LightBakeShown>>> shown = () => LightBakeGeometry.Shown(map, new[] { "LB000001", "LB000002" }, "F_SKY1");
			Func<GeneratedEntry, string, string> state = (entry, current) =>
			{
				shown().TryGetValue(entry.Name, out List<LightBakeShown>? surfaces);
				string why;
				return GeneratedTexturesBookkeeping.LightStaleness(entry, new LightBakeBase("FLOOR0_1", 64, 64, HashA), null!, surfaces!, Map01, current, out why) + ":" + why;
			};

			// Only a tracked record of the open map that differs counts; untracked and another map's records never do
			Assert.Equal("Current:", state(first, Old));
			Assert.Equal("Current:", state(first, null!));
			Assert.Equal("Stale:1 surface(s) lit by changed light sources", state(first, New));
			Assert.Equal(0, LightBakeSourceHash.StaleCount(manifest, shown(), Map01, Old));
			Assert.Equal(1, LightBakeSourceHash.StaleCount(manifest, shown(), Map01, New));
			Assert.Equal(0, LightBakeSourceHash.StaleCount(manifest, shown(), new GeneratedUser("/maps/b.wad", "MAP01"), New));

			// A re-bake gives west a new entry; the old one keeps its old record but no longer shows there
			LightBakeRecord rebaked = Record(Map01, LightBakeSurface.Floor, tracked.Geometry);
			rebaked.Sources = New;
			manifest.Entries.Add(Patch("LP000002"));
			manifest.Entries.Add(Lit("LB000002", "LP000002", patchhash: HashC, records: new[] { rebaked }));
			Set(west, "floortexname", "LB000002");
			Assert.Equal(0, LightBakeSourceHash.StaleCount(manifest, shown(), Map01, New));
			Assert.Equal("Current:", state(first, New));
			Assert.Equal("Current:", state(manifest.Find("LB000002"), New));

			// Restored to its base, nothing is left to flag
			Set(west, "floortexname", "LB000001");
			Assert.Equal(1, LightBakeSourceHash.StaleCount(manifest, shown(), Map01, New));
			Set(west, "floortexname", "FLOOR0_1");
			Assert.Equal(0, LightBakeSourceHash.StaleCount(manifest, shown(), Map01, New));
		}

		[Fact]
		public void GeometryHashesIgnoreIndexesAndFollowTheBoundingHeights()
		{
			var a = Rooms(false);
			var b = Rooms(true);
			Assert.NotEqual(a.west.Index, b.west.Index);
			Assert.Equal(LightBakeGeometry.Plane(a.west, false), LightBakeGeometry.Plane(b.west, false));
			Assert.NotEqual(LightBakeGeometry.Plane(a.west, false), LightBakeGeometry.Plane(a.west, true));
			Assert.NotEqual(LightBakeGeometry.Plane(a.west, false), LightBakeGeometry.Plane(a.east, false));
			foreach(LightBakeSurface part in new[] { LightBakeSurface.Upper, LightBakeSurface.Lower })
			{
				Assert.Equal(LightBakeGeometry.Wall(a.shared.Front, part, "F_SKY1"), LightBakeGeometry.Wall(b.shared.Front, part, "F_SKY1"));
				Assert.NotEqual(LightBakeGeometry.Wall(a.shared.Front, part, "F_SKY1"), LightBakeGeometry.Wall(a.shared.Back, part, "F_SKY1"));
			}

			// The back floor bounds the lower part, not the upper
			var c = Rooms(false, eastfloor: 24);
			Assert.Equal(LightBakeGeometry.Wall(a.shared.Front, LightBakeSurface.Upper, "F_SKY1"), LightBakeGeometry.Wall(c.shared.Front, LightBakeSurface.Upper, "F_SKY1"));
			Assert.NotEqual(LightBakeGeometry.Wall(a.shared.Front, LightBakeSurface.Lower, "F_SKY1"), LightBakeGeometry.Wall(c.shared.Front, LightBakeSurface.Lower, "F_SKY1"));
		}

		#endregion

		#region ================== Composite and patch

		[Fact]
		public void CompositeTilesTheBaseThenModulates()
		{
			string text = LightBakeComposite.Definition("LB000001", new LightBakeBase("STARTAN3", 64, 32, HashA, true), false, 128, 96, "LP000001");
			CompositeTexture parsed = CompositeTexture.Parse(text);

			Assert.Equal(TextureNamespace.TEXTURE, parsed.Namespace);
			Assert.Equal((128, 96), (parsed.Width, parsed.Height));
			Assert.True(parsed.WorldPanning);
			Assert.Equal(0f, parsed.XScale);
			Assert.Equal(0f, parsed.YScale);
			Assert.Empty(parsed.SkippedKeywords);
			List<CompositeLayer> tiles = parsed.Layers.Take(parsed.Layers.Count - 1).ToList();
			Assert.Equal(6, tiles.Count);
			Assert.All(tiles, l => Assert.Equal(("STARTAN3", TexturePathRenderStyle.COPY), (l.Name, l.RenderStyle)));
			Assert.Equal(new[] { (0, 0), (64, 0), (0, 32), (64, 32), (0, 64), (64, 64) }, tiles.Select(l => (l.X, l.Y)));
			CompositeLayer light = parsed.Layers.Last();
			Assert.Equal(("LP000001", 0, 0, TexturePathRenderStyle.MODULATE), (light.Name, light.X, light.Y, light.RenderStyle));

			Assert.Equal(TextureNamespace.FLAT, CompositeTexture.Parse(LightBakeComposite.Definition("LB000002", new LightBakeBase("F", 64, 64), true, 64, 64, "LP000002")).Namespace);
			Assert.Throws<ArgumentException>(() => LightBakeComposite.Definition("LB000003", new LightBakeBase("F", 64, 64), true, 96, 64, "LP000003"));
		}

		[Fact]
		public void PatchPngKeepsItsPixelsAndHashesBySizeAndPixels()
		{
			int[] pixels = Enumerable.Range(0, 6).Select(i => unchecked((int)0xff000000) | (i * 40 << 16) | (255 - i * 40) << 8 | 7).ToArray();
			byte[] png = LightBakeComposite.PatchPng(pixels, 3, 2);
			using(MemoryStream stream = new MemoryStream(png))
			using(Bitmap bitmap = new Bitmap(stream))
			{
				Assert.Equal((3, 2), (bitmap.Width, bitmap.Height));
				Assert.Equal(pixels, AlignedFlatBaker.ToArgb(bitmap));
			}
			Assert.NotEqual(LightBakeComposite.PixelHash(pixels, 3, 2), LightBakeComposite.PixelHash(pixels, 2, 3));
			int[] changed = (int[])pixels.Clone();
			changed[5] ^= 1;
			Assert.NotEqual(LightBakeComposite.PixelHash(pixels, 3, 2), LightBakeComposite.PixelHash(changed, 3, 2));
		}

		#endregion

		#region ================== Base resolver

		private static LightBakeBaseFacts Good()
		{
			int[] pixels = Enumerable.Range(0, 4).Select(i => unchecked((int)0xff102030) + i).ToArray();
			return new LightBakeBaseFacts { Found = true, Width = 2, Height = 2, Pixels = pixels, LayerPixels = (int[])pixels.Clone(), LayerWidth = 2, LayerHeight = 2 };
		}

		[Fact]
		public void BaseRefusals()
		{
			string refusal;
			LightBakeBase ok = LightBakeBases.Check("ROCK", Good(), out refusal);
			Assert.Null(refusal);
			Assert.Equal(("ROCK", 2, 2), (ok.Name, ok.Width, ok.Height));
			Assert.Equal(LightBakeComposite.PixelHash(Good().Pixels!, 2, 2), ok.Hash);

			var cases = new (Action<LightBakeBaseFacts> change, string reason)[]
			{
				(f => f.Found = false, LightBakeBases.Missing),
				(f => f.Animated = true, LightBakeBases.Animated),
				(f => f.ScaleX = 0.5, LightBakeBases.Scaled),
				(f => f.ScaleY = 2, LightBakeBases.Scaled),
				(f => f.Glows = true, LightBakeBases.Glowing),
				(f => f.Brightmap = true, LightBakeBases.Brightmapped),
				(f => f.Pixels = null, LightBakeBases.Unreadable),
				(f => f.Pixels![2] &= 0x7fffffff, LightBakeBases.Translucent),
				(f => f.LayerPixels = null, LightBakeBases.AmbiguousPatch),
				(f => f.LayerPixels![0] ^= 1, LightBakeBases.AmbiguousPatch),
				(f => f.LayerWidth = 4, LightBakeBases.AmbiguousPatch),
				(f => f.Shader = "shaders/water.fp", LightBakeBases.ShaderNotFound),
				(f => { f.Shader = "shaders/water.fp"; f.Brightmap = true; }, LightBakeBases.Brightmapped),
			};
			var failures = new List<string>();
			foreach(var c in cases)
			{
				LightBakeBaseFacts facts = Good();
				c.change(facts);
				LightBakeBase result = LightBakeBases.Check("ROCK", facts, out refusal);
				if(result != null || refusal != c.reason) failures.Add(c.reason + " -> " + (refusal ?? "baked"));
			}
			Assert.Empty(failures);

			LightBakeBaseFacts shaded = Good();
			shaded.Shader = "shaders/water.fp";
			shaded.ShaderSpeed = 0.5f;
			shaded.ShaderSource = "vec4 ProcessTexel() { return getTexel(gl_TexCoord[0].st * 2.0); }";
			LightBakeBase carried = LightBakeBases.Check("ROCK", shaded, out refusal);
			Assert.Null(refusal);
			Assert.Equal(("shaders/water.fp", LightBakeShaderSpace.Texture, 0.5f), (carried.Shader, carried.ShaderSpace, carried.ShaderSpeed));
			Assert.Equal((null, LightBakeShaderSpace.None, 1f), (ok.Shader, ok.ShaderSpace, ok.ShaderSpeed));
		}

		#endregion

		#region ================== Carried shaders

		private static GeneratedManifest ShaderManifest()
		{
			GeneratedManifest manifest = LitManifest();
			manifest.Entries.Add(new GeneratedEntry { Name = "LP000002", Kind = GeneratedEntryKind.LightPatch,
				Recipe = GeneratedRecipe.Stored("STARTAN3", GeneratedEntryKind.Texture, FlatOrientation.Identity, 0, 0, GeneratedOutputFormat.ZDoom) });
			GeneratedEntry wall = new GeneratedEntry { Name = "LB000002", Kind = GeneratedEntryKind.Composite,
				Recipe = GeneratedRecipe.Stored("LB000002", GeneratedEntryKind.Composite, FlatOrientation.Identity, 0, 0, GeneratedOutputFormat.ZDoom) };
			wall.Definition = LightBakeComposite.Definition("LB000002", new LightBakeBase("STARTAN3", 64, 64), false, 64, 64, "LP000002");
			wall.Light = new GeneratedLight { Base = "STARTAN3", BaseKind = GeneratedEntryKind.Texture, BaseHash = HashA, Patch = "LP000002", PatchHash = HashC,
				Bake = HashC, Curve = "zandronum-gl", Shader = "shaders/metal.fp", ShaderSpace = LightBakeShaderSpace.Texel };
			manifest.Entries.Add(wall);
			GeneratedLight flat = manifest.Find("LB000001").Light;
			flat.Shader = "shaders/water/caustic.fp";
			flat.ShaderSpace = LightBakeShaderSpace.Texture;
			flat.ShaderSpeed = 0.5f;
			return manifest;
		}

		[Fact]
		public void ShaderEntriesRoundTripAtTheShaderVersionAndDeriveGldefs()
		{
			GeneratedManifest manifest = ShaderManifest();
			string text = manifest.ToText();
			GeneratedManifest parsed = GeneratedManifest.Parse(text);
			Assert.Equal(GeneratedManifest.SHADER_VERSION, parsed.Version);
			Assert.Equal(text, parsed.ToText());
			GeneratedLight flat = parsed.Find("LB000001").Light;
			Assert.Equal(("shaders/water/caustic.fp", LightBakeShaderSpace.Texture, 0.5f), (flat.Shader, flat.ShaderSpace, flat.ShaderSpeed));
			Assert.Equal(1f, parsed.Find("LB000002").Light.ShaderSpeed);
			Assert.Contains(GeneratedManifest.GLDEFS, parsed.SharedLumps);

			// Sorted by name, the composite's own namespace keyword, Speed only when not 1, invariant under a comma-decimal culture
			var culture = System.Threading.Thread.CurrentThread.CurrentCulture;
			string gldefs;
			try
			{
				System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
				gldefs = Encoding.UTF8.GetString(parsed.GldefsData());
			}
			finally { System.Threading.Thread.CurrentThread.CurrentCulture = culture; }
			Assert.Equal("HardwareShader flat LB000001 { Shader \"shaders/water/caustic.fp\" Speed 0.5 }\n"
				+ "HardwareShader texture LB000002 { Shader \"shaders/metal.fp\" }\n", gldefs);
			var data = new TextResourceData(new MemoryStream(Encoding.UTF8.GetBytes(gldefs)),
				new DataLocation(DataLocation.RESOURCE_DIRECTORY, string.Empty, false, false, false, new List<string>()), "GLDEFS");
			var parser = new GldefsParser();
			Assert.True(parser.Parse(data, true), parser.ErrorDescription);
			Assert.Equal(new[] { ("LB000001", "shaders/water/caustic.fp", 0.5f, false), ("LB000002", "shaders/metal.fp", 1f, false) },
				parser.Materials.Select(m => (m.Name, m.Shader, m.Speed, m.Overridable)));

			// No shader left: back to the light version and no GLDEFS
			foreach(GeneratedEntry e in parsed.Entries.Where(e => e.Light != null)) e.Light.Shader = string.Empty;
			Assert.Equal(GeneratedManifest.LIGHT_VERSION, GeneratedManifest.Parse(parsed.ToText()).Version);
			Assert.DoesNotContain(GeneratedManifest.GLDEFS, parsed.SharedLumps);
			Assert.DoesNotContain("shader", parsed.ToText());

			// Shader keys need the shader version; a path can't break the GLDEFS string
			string older = text.Replace("version = " + GeneratedManifest.SHADER_VERSION + ";", "version = " + GeneratedManifest.LIGHT_VERSION + ";");
			Assert.Contains("needs version", Assert.Throws<FormatException>(() => GeneratedManifest.Parse(older)).Message);
			Assert.Throws<FormatException>(() => GeneratedManifest.Parse(text.Replace("\"shaders/metal.fp\"", "\"shaders/me\\\"tal.fp\"")));
			Assert.Throws<FormatException>(() => GeneratedManifest.Parse(text.Replace("\"texel\"", "\"pixel\"")));
		}

		[Fact]
		public void ThePackOwnsItsGldefsLikeItsTextures()
		{
			string path = Path.Combine(dir, "shaded.wad");
			Func<GeneratedLump[]> patches = () => new[]
			{
				new GeneratedLump("LP000001", GeneratedNamespace.Patches, LightBakeComposite.PatchPng(new int[128 * 64], 128, 64)),
				new GeneratedLump("LP000002", GeneratedNamespace.Patches, LightBakeComposite.PatchPng(new int[64 * 64], 64, 64)),
			};
			GeneratedPack pack = GeneratedPack.Open(path);
			Assert.False(pack.IsNameFree(GeneratedManifest.GLDEFS, null, null!));
			GeneratedManifest manifest = ShaderManifest();
			ArgumentException supplied = Assert.Throws<ArgumentException>(() => pack.Write(manifest,
				patches().Concat(new[] { new GeneratedLump(GeneratedManifest.GLDEFS, GeneratedNamespace.Global, new byte[1]) })));
			Assert.Equal("GLDEFS is not a physical entry in the manifest.", supplied.Message);
			pack.Write(manifest, patches());
			Assert.Equal(manifest.GldefsData(), ReadLump(path, GeneratedManifest.GLDEFS));
			pack = GeneratedPack.Open(path);
			Assert.True(pack.IsWritable, pack.ReadOnlyReason);

			// Dropping the last shader drops the lump
			GeneratedManifest plain = GeneratedManifest.Parse(pack.Manifest.ToText());
			foreach(GeneratedEntry e in plain.Entries.Where(e => e.Light != null)) e.Light.Shader = string.Empty;
			pack.Write(plain, null);
			using(WAD wad = new WAD(path, true)) Assert.Null(wad.FindLump(GeneratedManifest.GLDEFS));
			pack.Write(manifest, null);
			Assert.True(GeneratedPack.Open(path).IsWritable);

			// A GLDEFS changed by hand makes the pack read-only
			using(WAD wad = new WAD(path, false))
			{
				int index = wad.FindLumpIndex(GeneratedManifest.GLDEFS);
				wad.RemoveAt(index);
				byte[] changed = Encoding.ASCII.GetBytes("// edited\n");
				wad.Insert(GeneratedManifest.GLDEFS, index, changed.Length).Stream.Write(changed, 0, changed.Length);
				wad.WriteHeaders();
			}
			Assert.Equal("The owned GLDEFS lump was changed outside UDB.", GeneratedPack.Open(path).ReadOnlyReason);

			// A pack with its own GLDEFS refuses a write that would take it over, and is left as it was
			string foreign = Path.Combine(dir, "foreign.wad");
			GeneratedPack other = GeneratedPack.Open(foreign);
			other.Write(LitManifest(), patches().Take(1));
			using(WAD wad = new WAD(foreign, false))
			{
				wad.Insert(GeneratedManifest.GLDEFS, wad.Lumps.Count, 1).Stream.WriteByte((byte)'\n');
				wad.WriteHeaders();
			}
			byte[] before = File.ReadAllBytes(foreign);
			other = GeneratedPack.Open(foreign);
			Assert.True(other.IsWritable, other.ReadOnlyReason);
			Assert.Equal("The pack already contains a GLDEFS lump not owned by UDB.",
				Assert.Throws<ArgumentException>(() => other.Write(ShaderManifest(), patches().Skip(1))).Message);
			Assert.Equal(before, File.ReadAllBytes(foreign));
		}

		[Fact]
		public void AChangedShaderMakesTheEntryStale()
		{
			GeneratedManifest manifest = ShaderManifest();
			GeneratedEntry entry = manifest.Find("LB000001");
			Func<LightBakeBase, string> state = found =>
			{
				string why;
				return GeneratedTexturesBookkeeping.LightStaleness(entry, found, null!, null!, Map01, null!, out why) + ":" + why;
			};
			Func<string, LightBakeShaderSpace, float, LightBakeBase> shader = (path, space, speed) => new LightBakeBase("FLOOR0_1", 64, 64, HashA, false, path, space, speed);
			Assert.Equal("Current:", state(shader("SHADERS/Water/caustic.fp", LightBakeShaderSpace.Texture, 0.5f)));
			Assert.Equal("Stale:FLOOR0_1 shader changed", state(shader("shaders/water/other.fp", LightBakeShaderSpace.Texture, 0.5f)));
			Assert.Equal("Stale:FLOOR0_1 shader changed", state(shader("shaders/water/caustic.fp", LightBakeShaderSpace.Texel, 0.5f)));
			Assert.Equal("Stale:FLOOR0_1 shader changed", state(shader("shaders/water/caustic.fp", LightBakeShaderSpace.Texture, 1f)));
			Assert.Equal("Stale:FLOOR0_1 shader changed", state(new LightBakeBase("FLOOR0_1", 64, 64, HashA)));
		}

		#endregion

		#region ================== Carried terrain

		// LB000001 (flat FLOOR0_1) and LB000003 (flat FLAT5) carry terrain; ShaderManifest's LB000002 is a wall
		private static GeneratedManifest TerrainManifest()
		{
			GeneratedManifest manifest = ShaderManifest();
			manifest.Entries.Add(Patch("LP000003", "FLAT5"));
			manifest.Entries.Add(Lit("LB000003", "LP000003", "FLAT5", HashC));
			manifest.Find("LB000003").Terrain = "Slime Pit";
			manifest.Find("LB000001").Terrain = "Water";
			return manifest;
		}

		[Fact]
		public void TerrainEntriesRoundTripAtTheTerrainVersionAndDeriveTerrain()
		{
			GeneratedManifest manifest = TerrainManifest();
			string text = manifest.ToText();
			GeneratedManifest parsed = GeneratedManifest.Parse(text);
			Assert.Equal(GeneratedManifest.TERRAIN_VERSION, parsed.Version);
			Assert.Equal(text, parsed.ToText());
			Assert.Equal(("Water", "Slime Pit", ""), (parsed.Find("LB000001").Terrain, parsed.Find("LB000003").Terrain, parsed.Find("LB000002").Terrain));
			Assert.Equal(new[] { GeneratedManifest.TEXTURES, GeneratedManifest.GLDEFS, GeneratedManifest.TERRAIN }, parsed.SharedLumps);

			// Sorted by name, quoted, one comment line; TerrainParser reads it back
			string terrain = Encoding.UTF8.GetString(parsed.TerrainData());
			Assert.Equal("// Generated by Ultimate Doom Builder\nfloor LB000001 \"Water\"\nfloor LB000003 \"Slime Pit\"\n", terrain);
			var parser = new TerrainParser();
			Assert.True(parser.Parse(CvarInfoParserTests.CreateTextResourceDataFromString(terrain), true), parser.ErrorDescription);
			Assert.Equal(new[] { "LB000001=Water", "LB000003=Slime Pit" }, parser.FloorTerrains.Select(p => p.Key + "=" + p.Value).OrderBy(s => s));

			// No terrain left: back to the shader version, then the light version, and no TERRAIN
			foreach(GeneratedEntry e in parsed.Entries.Where(e => e.Light != null)) e.Terrain = string.Empty;
			Assert.Equal(GeneratedManifest.SHADER_VERSION, GeneratedManifest.Parse(parsed.ToText()).Version);
			Assert.DoesNotContain(GeneratedManifest.TERRAIN, parsed.SharedLumps);
			Assert.DoesNotContain("terrain", parsed.ToText());
			foreach(GeneratedEntry e in parsed.Entries.Where(e => e.Light != null)) e.Light.Shader = string.Empty;
			Assert.Equal(GeneratedManifest.LIGHT_VERSION, GeneratedManifest.Parse(parsed.ToText()).Version);

			// The terrain key needs the terrain version, a flat base, and a name that can't break the quoted string
			string older = text.Replace("version = " + GeneratedManifest.TERRAIN_VERSION + ";", "version = " + GeneratedManifest.SHADER_VERSION + ";");
			Assert.Contains("needs version", Assert.Throws<FormatException>(() => GeneratedManifest.Parse(older)).Message);
			Assert.Throws<FormatException>(() => GeneratedManifest.Parse(text.Replace("\"Water\"", "\"Wa\\\"ter\"")));
			Assert.Throws<FormatException>(() => GeneratedManifest.Parse(text.Replace("\"Water\"", "\"\"")));
			// A trailing backslash would escape the closing quote in the engine's scanner
			GeneratedManifest backslash = TerrainManifest();
			backslash.Find("LB000001").Terrain = "Water\\";
			Assert.Contains("invalid terrain", Assert.Throws<FormatException>(() => GeneratedManifest.Parse(backslash.ToText())).Message);
			Assert.Equal("", GeneratedTerrain.For(n => "Wa\\ter", "FLOOR0_1", GeneratedEntryKind.Flat));
			Assert.Equal("Water", GeneratedTerrain.For(n => "Water", "FLOOR0_1", GeneratedEntryKind.Flat));
			GeneratedManifest wall = TerrainManifest();
			wall.Find("LB000002").Terrain = "Water";
			Assert.Contains("invalid terrain", Assert.Throws<FormatException>(() => GeneratedManifest.Parse(wall.ToText())).Message);
		}

		[Fact]
		public void LightAndAlignedTerrainShareOneLumpAndKeepTheirPlaces()
		{
			GeneratedManifest manifest = TerrainManifest();
			Assert.Equal(GeneratedManifest.TERRAIN_VERSION, GeneratedManifest.Parse(manifest.ToText()).Version);
			GeneratedEntry aligned = new GeneratedEntry { Name = "FLOOR_01", Kind = GeneratedEntryKind.Flat, PaletteHash = "pal", SourceHash = "src",
				Recipe = GeneratedRecipe.ForFlat("FLOOR4_8", GeneratedEntryKind.Flat, FlatOrientation.From(1, false, false), 8, 0, 64, 64, GeneratedOutputFormat.ZDoom) };
			aligned.Terrain = "BakeHurt";
			manifest.Entries.Add(aligned);
			string text = manifest.ToText();
			GeneratedManifest parsed = GeneratedManifest.Parse(text);
			Assert.Equal(GeneratedManifest.FLAT_TERRAIN_VERSION, parsed.Version);
			Assert.Equal(text, parsed.ToText());
			Assert.Equal(("Water", "BakeHurt"), (parsed.Find("LB000001").Terrain, parsed.Find("FLOOR_01").Terrain));
			Assert.Equal("// Generated by Ultimate Doom Builder\nfloor FLOOR_01 \"BakeHurt\"\nfloor LB000001 \"Water\"\nfloor LB000003 \"Slime Pit\"\n",
				Encoding.UTF8.GetString(parsed.TerrainData()));
			Assert.Equal(1, parsed.SharedLumps.Count(n => n == GeneratedManifest.TERRAIN));

			// The light terrain stays inside its light block, the aligned one sits at entry level
			Configuration cfg = new Configuration(true);
			Assert.True(cfg.InputConfiguration(text, true));
			System.Collections.IDictionary entries = cfg.ReadSetting("entries", new System.Collections.Specialized.ListDictionary());
			Func<string, System.Collections.IDictionary> byname = n => entries.Values.Cast<System.Collections.IDictionary>().Single(f => (string)f["name"] == n);
			Assert.Equal("Water", (string)((System.Collections.IDictionary)byname("LB000001")["light"])["terrain"]);
			Assert.False(byname("LB000001").Contains("terrain"));
			Assert.Equal("BakeHurt", (string)byname("FLOOR_01")["terrain"]);

			// A light entry never takes entry-level terrain, even at version 7
			string moved = text.Replace("name = \"LB000001\";", "name = \"LB000001\";\n    terrain = \"Water\";");
			Assert.NotEqual(text, moved);
			Assert.Contains("invalid terrain", Assert.Throws<FormatException>(() => GeneratedManifest.Parse(moved)).Message);
		}

		[Fact]
		public void ThePackOwnsItsTerrainLikeItsGldefs()
		{
			string path = Path.Combine(dir, "terrain.wad");
			Func<GeneratedLump[]> patches = () => new[]
			{
				new GeneratedLump("LP000001", GeneratedNamespace.Patches, LightBakeComposite.PatchPng(new int[128 * 64], 128, 64)),
				new GeneratedLump("LP000002", GeneratedNamespace.Patches, LightBakeComposite.PatchPng(new int[64 * 64], 64, 64)),
				new GeneratedLump("LP000003", GeneratedNamespace.Patches, LightBakeComposite.PatchPng(new int[128 * 64], 128, 64)),
			};
			GeneratedPack pack = GeneratedPack.Open(path);
			Assert.False(pack.IsNameFree(GeneratedManifest.TERRAIN, null, null!));
			GeneratedManifest manifest = TerrainManifest();
			ArgumentException supplied = Assert.Throws<ArgumentException>(() => pack.Write(manifest,
				patches().Concat(new[] { new GeneratedLump(GeneratedManifest.TERRAIN, GeneratedNamespace.Global, new byte[1]) })));
			Assert.Equal("TERRAIN is not a physical entry in the manifest.", supplied.Message);
			pack.Write(manifest, patches());
			Assert.Equal(manifest.TerrainData(), ReadLump(path, GeneratedManifest.TERRAIN));
			pack = GeneratedPack.Open(path);
			Assert.True(pack.IsWritable, pack.ReadOnlyReason);

			// Dropping the last terrain drops the lump
			GeneratedManifest plain = GeneratedManifest.Parse(pack.Manifest.ToText());
			foreach(GeneratedEntry e in plain.Entries.Where(e => e.Light != null)) e.Terrain = string.Empty;
			pack.Write(plain, null);
			using(WAD wad = new WAD(path, true)) Assert.Null(wad.FindLump(GeneratedManifest.TERRAIN));
			pack = GeneratedPack.Open(path);
			pack.Write(manifest, null);
			Assert.True(GeneratedPack.Open(path).IsWritable);

			// A TERRAIN changed by hand makes the pack read-only
			using(WAD wad = new WAD(path, false))
			{
				int index = wad.FindLumpIndex(GeneratedManifest.TERRAIN);
				wad.RemoveAt(index);
				byte[] changed = Encoding.ASCII.GetBytes("// edited\n");
				wad.Insert(GeneratedManifest.TERRAIN, index, changed.Length).Stream.Write(changed, 0, changed.Length);
				wad.WriteHeaders();
			}
			Assert.Equal("The owned TERRAIN lump was changed outside UDB.", GeneratedPack.Open(path).ReadOnlyReason);

			// A pack with its own TERRAIN refuses a write that would take it over, and is left as it was
			string foreign = Path.Combine(dir, "foreign-terrain.wad");
			GeneratedPack other = GeneratedPack.Open(foreign);
			other.Write(LitManifest(), patches().Take(1));
			using(WAD wad = new WAD(foreign, false))
			{
				wad.Insert(GeneratedManifest.TERRAIN, wad.Lumps.Count, 1).Stream.WriteByte((byte)'\n');
				wad.WriteHeaders();
			}
			byte[] before = File.ReadAllBytes(foreign);
			other = GeneratedPack.Open(foreign);
			Assert.True(other.IsWritable, other.ReadOnlyReason);
			Assert.Equal("The pack already contains a TERRAIN lump not owned by UDB.",
				Assert.Throws<ArgumentException>(() => other.Write(TerrainManifest(), patches().Skip(1))).Message);
			Assert.Equal(before, File.ReadAllBytes(foreign));
		}

		#endregion
	}
}
