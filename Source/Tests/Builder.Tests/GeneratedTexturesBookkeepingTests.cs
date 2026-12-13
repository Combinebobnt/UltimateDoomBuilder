using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.IO;
using System.Text;

namespace Builder.Tests
{
	[Collection("GeneralStatics")]
	public class GeneratedTexturesBookkeepingTests : IDisposable
	{
		private readonly string dir = Path.Combine(Path.GetTempPath(), "udb-genbook-" + Guid.NewGuid().ToString("N"));

		public GeneratedTexturesBookkeepingTests() { Directory.CreateDirectory(dir); }
		public void Dispose() { Directory.Delete(dir, true); }

		private static GeneratedEntry Entry(string name, int ox = 0, GeneratedOutputFormat format = GeneratedOutputFormat.Boom, params GeneratedUser[] users)
		{
			GeneratedRecipe recipe = GeneratedRecipe.ForFlat("FLOOR0_1", GeneratedEntryKind.Flat, FlatOrientation.Identity, ox, 0, 64, 64, format);
			GeneratedEntry entry = new GeneratedEntry { Name = name, Kind = GeneratedEntryKind.Flat, Recipe = recipe, PaletteHash = "pal", SourceHash = "src" };
			foreach(GeneratedUser user in users) entry.AddUser(user);
			return entry;
		}

		[Fact]
		public void SetUsersMakesTheMapAUserOfExactlyWhatItShows()
		{
			GeneratedUser map01 = new GeneratedUser("/maps/a.wad", "MAP01"), map02 = new GeneratedUser("/maps/a.wad", "MAP02");
			GeneratedManifest manifest = new GeneratedManifest();
			manifest.Entries.Add(Entry("FLOOR_01", 1, GeneratedOutputFormat.Boom, map01, map02));
			manifest.Entries.Add(Entry("FLOOR_02", 2));
			manifest.Entries.Add(Entry("FLOOR_03", 3, GeneratedOutputFormat.Boom, map01));

			HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "floor_02", "FLOOR_03", "STARTAN3" };
			Assert.True(GeneratedTexturesBookkeeping.SetUsers(manifest, map01, used));
			Assert.Equal(new[] { map02 }, manifest.Find("FLOOR_01").Users);
			Assert.Equal(new[] { map01 }, manifest.Find("FLOOR_02").Users);
			Assert.Equal(new[] { map01 }, manifest.Find("FLOOR_03").Users);

			// A second save with nothing changed writes nothing
			Assert.False(GeneratedTexturesBookkeeping.SetUsers(manifest, map01, used));
		}

		[Fact]
		public void RemoveUnusedSelectsOnlyEntriesNothingHolds()
		{
			GeneratedUser other = new GeneratedUser("/maps/b.wad", "MAP01");
			// (stored user, open map shows it, undo history mentions it) -> removable only when all three are false
			int n = 0;
			var statuses = new List<GeneratedEntryStatus>();
			foreach(bool user in new[] { false, true })
			foreach(bool open in new[] { false, true })
			foreach(bool history in new[] { false, true })
			{
				string name = "GEN_" + GeneratedPack.Counter(++n);
				statuses.Add(new GeneratedEntryStatus { Entry = user ? Entry(name, n, GeneratedOutputFormat.Boom, other) : Entry(name, n), UsedByOpenMap = open, InHistory = history });
			}
			Assert.Equal(new[] { "GEN_01" }, GeneratedTexturesBookkeeping.Unused(statuses).Select(e => e.Name));
		}

		[Fact]
		public void RetainedCompositeProtectsItsGeneratedLayersTransitively()
		{
			var manifest = new GeneratedManifest();
			var layer = Entry("LAYER");
			var middle = Entry("MIDDLE");
			middle.Kind = GeneratedEntryKind.Composite;
			middle.Definition = "Texture MIDDLE, 32, 32 { Patch \"layer\", 0, 0 }";
			var top = Entry("TOP");
			top.Kind = GeneratedEntryKind.Composite;
			top.Definition = "Texture TOP, 32, 32 { Patch MIDDLE, 0, 0 }";
			manifest.Entries.AddRange(new[] { layer, middle, top, Entry("SPARE") });
			var statuses = manifest.Entries.Select(e => new GeneratedEntryStatus { Entry = e, InHistory = e == top }).ToList();
			GeneratedTexturesBookkeeping.MarkDependencies(statuses);
			Assert.Equal(new[] { "SPARE" }, GeneratedTexturesBookkeeping.Unused(statuses).Select(e => e.Name));

			// A request to remove only the layers also has to respect the surviving recipe.
			GeneratedTexturesBookkeeping.Remove(manifest, new[] { "MIDDLE", "LAYER" });
			Assert.Equal(4, manifest.Entries.Count);
			statuses.Single(s => s.Entry == top).InHistory = false;
			GeneratedTexturesBookkeeping.MarkDependencies(statuses);
			GeneratedTexturesBookkeeping.Remove(manifest, GeneratedTexturesBookkeeping.Unused(statuses).Select(e => e.Name));
			Assert.Empty(manifest.Entries);
		}

		private static GeneratedEntry Classic(string name, params string[] layers)
		{
			var entry = Entry(name);
			entry.Kind = GeneratedEntryKind.Composite;
			entry.Definition = "Flat " + name + ", 64, 64 { " + string.Join(" ", layers.Select(l => "Patch " + l + ", 0, 0")) + " }";
			return entry;
		}

		private static GeneratedEntry FlatFrom(string name, string source)
		{
			var entry = Entry(name);
			entry.Recipe = GeneratedRecipe.ForFlat(source, GeneratedEntryKind.Flat, FlatOrientation.Identity, 0, 0, 64, 64, GeneratedOutputFormat.Boom);
			return entry;
		}

		[Fact]
		public void CompositeStalenessDecisionTable()
		{
			var entry = Classic("COMP", "LAYER");
			entry.SourceHash = "img";
			// (render hash, render error, palette hash, stored hash) -> state, reason
			var cases = new (string hash, string error, string palette, string stored, GeneratedEntryState state, string reason)[]
			{
				("img", null, "pal", "img", GeneratedEntryState.Current, null),
				("IMG", null, "PAL", "img", GeneratedEntryState.Current, null),
				("new", null, "pal", "img", GeneratedEntryState.Stale, "a layer image changed"),
				("img", null, "pal2", "img", GeneratedEntryState.Stale, "the palette changed"),
				("new", null, "pal2", "img", GeneratedEntryState.Stale, "the palette changed"),
				("img", null, "pal", "", GeneratedEntryState.Stale, "a layer image changed"),
				(null, "Missing patch lump \"GONE\"", "pal", "img", GeneratedEntryState.SourceMissing, "layers don't render (Missing patch lump \"GONE\")"),
			};
			var failures = new List<string>();
			foreach(var c in cases)
			{
				entry.SourceHash = c.stored;
				var state = GeneratedTexturesBookkeeping.CompositeStaleness(entry, c.hash, c.error, c.palette, out string reason);
				if(state != c.state || reason != c.reason) failures.Add(c + " -> " + state + ", " + reason);
			}
			Assert.Empty(failures);
		}

		[Fact]
		public void DependentsFollowLayersAndFlatSourcesWithinThePackOnly()
		{
			var manifest = new GeneratedManifest();
			var lightpatch = Entry("LP");
			lightpatch.Kind = GeneratedEntryKind.LightPatch;
			// Nothing waits on a light entry: Regenerate never rebuilds one
			manifest.Entries.AddRange(new[] { Classic("A", "STOCK"), Classic("B", "a", "STOCK"), Classic("C", "B"), FlatFrom("F", "c"), Classic("SELF", "SELF"), Entry("PLAIN"), lightpatch, FlatFrom("G", "LP") });
			var dependents = GeneratedTexturesBookkeeping.Dependents(manifest);
			Assert.Equal(new[] { "A", "B", "C" }, dependents.Keys.OrderBy(k => k));
			Assert.Equal(new[] { "B" }, dependents["a"]);
			Assert.Equal(new[] { "F" }, dependents["C"]);
			Assert.True(GeneratedTexturesBookkeeping.LayersItself(manifest.Find("SELF")));
			Assert.False(GeneratedTexturesBookkeeping.LayersItself(manifest.Find("B")));
			Assert.Equal(new[] { "A", "B", "C", "F" }, GeneratedTexturesBookkeeping.WithDependents(new[] { "A" }, dependents).OrderBy(n => n));
		}

		private static List<GeneratedEntryStatus> Waiting(GeneratedManifest manifest, params (string name, GeneratedEntryState state)[] own)
		{
			var statuses = manifest.Entries.Select(e => new GeneratedEntryStatus { Entry = e, State = GeneratedEntryState.Current }).ToList();
			foreach(var o in own) statuses.Single(s => s.Entry.Name == o.name).State = o.state;
			GeneratedTexturesBookkeeping.MarkWaiting(statuses, GeneratedTexturesBookkeeping.Dependents(manifest));
			return statuses;
		}

		[Fact]
		public void MarkWaitingFlagsCurrentDependentsAndMissingWins()
		{
			var manifest = new GeneratedManifest();
			manifest.Entries.AddRange(new[] { Classic("A", "STOCK"), Classic("M", "STOCK"), Classic("B", "A"), Classic("C", "B", "M"), FlatFrom("F", "C") });

			var statuses = Waiting(manifest, ("A", GeneratedEntryState.Stale));
			string Shown(string n) { var s = statuses.Single(x => x.Entry.Name == n); return s.State + "/" + s.OwnState + "/" + s.WaitsOn + "/" + s.Reason; }
			Assert.Equal("Stale/Stale//", Shown("A"));
			Assert.Equal("Stale/Current/A/waits on A", Shown("B"));
			// Only an entry stale on its own is named: B and C merely wait
			Assert.Equal("Stale/Current/A/waits on A", Shown("C"));
			Assert.Equal("Stale/Current/A/waits on A", Shown("F"));
			Assert.Equal(GeneratedEntryState.Current, statuses.Single(s => s.Entry.Name == "M").State);

			// Downstream of a missing entry is missing even when a stale one is nearer, so the button never loops on it
			statuses = Waiting(manifest, ("A", GeneratedEntryState.Stale), ("M", GeneratedEntryState.SourceMissing));
			Assert.Equal("SourceMissing/Current/M/waits on M", Shown("C"));
			Assert.Equal("SourceMissing/Current/M/waits on M", Shown("F"));
			Assert.Equal("Stale/Current/A/waits on A", Shown("B"));

			// An entry stale on its own keeps its own reason
			statuses = Waiting(manifest, ("A", GeneratedEntryState.Stale), ("C", GeneratedEntryState.Stale));
			Assert.Null(statuses.Single(s => s.Entry.Name == "C").WaitsOn);
		}

		[Fact]
		public void MarkWaitingEndsOnALayerCycle()
		{
			var manifest = new GeneratedManifest();
			manifest.Entries.AddRange(new[] { Classic("X", "Y"), Classic("Y", "X"), Classic("Z", "Y") });
			var statuses = Waiting(manifest, ("X", GeneratedEntryState.Stale));
			Assert.Equal(GeneratedEntryState.Stale, statuses.Single(s => s.Entry.Name == "Y").State);
			Assert.Equal("X", statuses.Single(s => s.Entry.Name == "Z").WaitsOn);
			Assert.Equal(new[] { "X", "Y", "Z" }, GeneratedTexturesBookkeeping.WithDependents(new[] { "Z", "X" }, GeneratedTexturesBookkeeping.Dependents(manifest)).OrderBy(n => n));
		}

		[Fact]
		public void RemovedEntriesLoseTheirLumpAndRetireTheirName()
		{
			string path = Path.Combine(dir, "map_udbgen.wad");
			GeneratedPack pack = GeneratedPack.Open(path);
			GeneratedManifest manifest = new GeneratedManifest();
			manifest.Entries.Add(Entry("FLOOR_01", 1));
			manifest.Entries.Add(Entry("FLOOR_02", 2));
			pack.Write(manifest, new[] { new GeneratedLump("FLOOR_01", GeneratedNamespace.Flats, new byte[4096]), new GeneratedLump("FLOOR_02", GeneratedNamespace.Flats, new byte[4096]) });

			GeneratedManifest removed = GeneratedManifest.Parse(pack.Manifest.ToText());
			GeneratedTexturesBookkeeping.Remove(removed, new[] { "FLOOR_01", "NOTANENTRY" });
			pack.Write(removed, null);

			GeneratedPack reopened = GeneratedPack.Open(path);
			Assert.True(reopened.IsWritable, reopened.ReadOnlyReason);
			Assert.Null(reopened.Manifest.Find("FLOOR_01"));
			Assert.NotNull(reopened.Manifest.Find("FLOOR_02"));
			Assert.Contains("FLOOR_01", reopened.Manifest.Retired);
			using(WAD wad = new WAD(path, true))
			{
				Assert.Equal(-1, wad.FindLumpIndex("FLOOR_01"));
				Assert.True(wad.FindLumpIndex("FLOOR_02") >= 0);
			}
			// The same recipe gets a new name, never the retired one
			Assert.Equal("FLOOR_03", reopened.AllocateName("FLOOR0_1", Entry("X", 1).Recipe, null));
		}

		[Fact]
		public void HistoryScanFindsNamesInASerializedSnapshot()
		{
			byte[] data;
			using(MemoryStream stream = new MemoryStream())
			{
				SerializerStream ss = new SerializerStream(stream);
				ss.Begin();
				ss.wInt(7);
				ss.wString("floor_01");
				ss.wString("STARTAN3");
				ss.End();
				data = stream.ToArray();
			}

			HashSet<string> found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			GeneratedTexturesBookkeeping.FindNames(data, new[] { "FLOOR_01", "FLOOR_02", "STARTAN3" }, found);
			Assert.Equal(new[] { "FLOOR_01", "STARTAN3" }, found.OrderBy(s => s));
			GeneratedTexturesBookkeeping.FindNames((byte[])null, new[] { "FLOOR_02" }, found);
			Assert.Equal(2, found.Count);
		}

		// The level still being recorded holds only string indexes until End, so its names come from the serializer
		[Fact]
		public void HistoryScanFindsNamesOfAnUnfinishedRecording()
		{
			using(MemoryStream stream = new MemoryStream())
			{
				SerializerStream ss = new SerializerStream(stream);
				ss.Begin();
				ss.wString("floor_01");
				string[] names = { "FLOOR_01", "FLOOR_02" };

				HashSet<string> fromdata = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				GeneratedTexturesBookkeeping.FindNames(stream.ToArray(), names, fromdata);
				Assert.Empty(fromdata);

				HashSet<string> found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				GeneratedTexturesBookkeeping.FindNames(ss.Strings, names, found);
				Assert.Equal(new[] { "FLOOR_01" }, found);
			}
		}

		[Fact]
		public void StalenessTable()
		{
			string reason;
			GeneratedEntry boom = Entry("FLOOR_01"), zdoom = Entry("FLOOR_02", 0, GeneratedOutputFormat.ZDoom);
			var table = new (GeneratedEntry entry, string hash, bool raw, string palette, GeneratedEntryState expected)[]
			{
				(boom, null, true, "pal", GeneratedEntryState.SourceMissing),
				(boom, "src", true, "pal", GeneratedEntryState.Current),
				(boom, "SRC", false, "pal", GeneratedEntryState.Current),
				(boom, "changed", true, "pal", GeneratedEntryState.Stale),
				// Raw indices are copied, so only a quantized bake cares about the palette
				(boom, "src", true, "newpal", GeneratedEntryState.Current),
				(boom, "src", false, "newpal", GeneratedEntryState.Stale),
				(zdoom, "src", false, "newpal", GeneratedEntryState.Current),
				(zdoom, "changed", false, "pal", GeneratedEntryState.Stale),
			};
			var failures = new List<string>();
			for(int i = 0; i < table.Length; i++)
			{
				var row = table[i];
				GeneratedEntryState state = GeneratedTexturesBookkeeping.Staleness(row.entry, row.hash, row.raw, row.palette, out reason);
				if(state != row.expected) failures.Add("row " + i + ": " + state + " != " + row.expected);
				if((state == GeneratedEntryState.Current) != (reason == null)) failures.Add("row " + i + ": reason " + (reason ?? "null"));
			}
			Assert.Empty(failures);
		}

		#region ================== Aligned flat terrain

		private static readonly GeneratedUser OpenMap = new GeneratedUser("/maps/a.wad", "MAP01"), OtherMap = new GeneratedUser("/maps/b.wad", "MAP01");

		private sealed class TerrainRow
		{
			internal string Name = "";
			internal GeneratedOutputFormat Format = GeneratedOutputFormat.ZDoom;
			internal string Stored = "";
			internal GeneratedUser User = OpenMap;
			internal bool Made, BaseLoaded = true, TerrainLoaded = true, Blocked;
			// What TERRAIN maps FLOOR0_1 to now
			internal string Mapping = "Water";
			internal string Expected = "";
			internal int Updated, Cleared;
		}

		private static readonly TerrainRow[] TerrainRows =
		{
			new TerrainRow { Name = "made by the bake takes its source's terrain", Made = true, Expected = "Water" },
			new TerrainRow { Name = "Boom output carries nothing", Format = GeneratedOutputFormat.Boom, Made = true },
			new TerrainRow { Name = "Vanilla output carries nothing", Format = GeneratedOutputFormat.Vanilla },
			new TerrainRow { Name = "used by the open map, not in the bake, is updated", Expected = "Water", Updated = 1 },
			new TerrainRow { Name = "a changed mapping is updated", Stored = "Lava", Expected = "Water", Updated = 1 },
			new TerrainRow { Name = "an unchanged mapping is left", Stored = "Water", Expected = "Water" },
			new TerrainRow { Name = "base not loaded keeps its terrain", Stored = "Lava", BaseLoaded = false, Mapping = null!, Expected = "Lava" },
			new TerrainRow { Name = "only another map uses it", Stored = "Lava", User = OtherMap, Expected = "Lava" },
			new TerrainRow { Name = "lost mapping clears with a mod mapping loaded", Stored = "Lava", Mapping = null!, Cleared = 1 },
			new TerrainRow { Name = "lost mapping kept without a mod mapping", Stored = "Lava", Mapping = null!, TerrainLoaded = false, Expected = "Lava" },
			new TerrainRow { Name = "a blocked pack carries nothing", Made = true, Blocked = true },
			new TerrainRow { Name = "a blocked pack keeps a stored terrain", Stored = "Lava", Blocked = true, Expected = "Lava" },
		};

		private static GeneratedManifest TerrainRowManifest(TerrainRow row, out GeneratedEntry entry)
		{
			GeneratedManifest manifest = new GeneratedManifest();
			entry = Entry("FLOOR_01", 8, row.Format, row.User);
			entry.Terrain = row.Stored;
			manifest.Entries.Add(entry);
			// A texture named TERRAIN would collide with the derived lump
			if(row.Blocked) manifest.Entries.Add(Entry(GeneratedManifest.TERRAIN, 16, row.Format, row.User));
			return manifest;
		}

		private static GeneratedTerrainRefresh RefreshRow(TerrainRow row, GeneratedManifest manifest)
		{
			return GeneratedTerrain.Refresh(manifest, null, GeneratedTerrain.UsedBy(manifest.Entries, OpenMap),
				row.Made ? new[] { "FLOOR_01" } : new string[0], n => n == "FLOOR0_1" ? row.Mapping : null, n => row.BaseLoaded, row.TerrainLoaded);
		}

		[Fact]
		public void AlignedTerrainRefreshTable()
		{
			var failures = new List<string>();
			foreach(TerrainRow row in TerrainRows)
			{
				GeneratedTerrainRefresh result = RefreshRow(row, TerrainRowManifest(row, out GeneratedEntry entry));
				if(entry.Terrain != row.Expected) failures.Add(row.Name + ": terrain \"" + entry.Terrain + "\"");
				if(result.Updated != row.Updated || result.Cleared != row.Cleared) failures.Add(row.Name + ": counts " + result.Updated + "," + result.Cleared);
				bool withheld = row.Blocked && row.Format == GeneratedOutputFormat.ZDoom && row.Mapping != null;
				if((result.Blocked != null) != withheld || result.Withheld.Contains(entry) != withheld) failures.Add(row.Name + ": blocked " + (result.Blocked ?? "null"));
			}
			Assert.Empty(failures);
		}

		[Fact]
		public void AnAlignedRefreshNeverTakesLightEntries()
		{
			GeneratedEntry lit = Entry("LB000001", 0, GeneratedOutputFormat.ZDoom, OpenMap), flat = Entry("FLOOR_01", 8, GeneratedOutputFormat.ZDoom, OpenMap);
			lit.Light = new GeneratedLight { Base = "FLOOR0_1", BaseKind = GeneratedEntryKind.Flat };
			Assert.Equal(new[] { flat }, GeneratedTerrain.UsedBy(new[] { lit, flat }, OpenMap));
		}

		// After a refresh no entry may stay stale for terrain, or Regenerate Stale would never settle
		[Fact]
		public void AStalenessCheckAfterARefreshIsCurrent()
		{
			var failures = new List<string>();
			foreach(TerrainRow row in TerrainRows.Where(r => r.BaseLoaded))
			{
				GeneratedManifest manifest = TerrainRowManifest(row, out GeneratedEntry entry);
				RefreshRow(row, manifest);
				string terrain = GeneratedTerrain.For(n => row.Mapping, "FLOOR0_1", GeneratedEntryKind.Flat);
				GeneratedEntryState state = GeneratedTexturesBookkeeping.Staleness(entry, "src", true, "pal", out string reason,
					terrain, entry.Users.Contains(OpenMap), GeneratedTerrain.Block(null, manifest) != null, row.TerrainLoaded);
				if(state != GeneratedEntryState.Current) failures.Add(row.Name + ": " + state + " " + reason);
			}
			Assert.Empty(failures);
		}

		[Fact]
		public void AlignedTerrainStaleness()
		{
			GeneratedEntry zdoom = Entry("FLOOR_01", 8, GeneratedOutputFormat.ZDoom, OpenMap), boom = Entry("FLOOR_02", 8, GeneratedOutputFormat.Boom, OpenMap);
			zdoom.Terrain = "Lava";
			Func<GeneratedEntry, string, string, bool, bool, bool, string> state = (entry, hash, terrain, uses, blocked, loaded) =>
			{
				GeneratedEntryState s = GeneratedTexturesBookkeeping.Staleness(entry, hash, true, "pal", out string reason, terrain, uses, blocked, loaded);
				return s + (reason == null ? "" : ":" + reason);
			};
			Assert.Equal("Stale:FLOOR0_1 terrain changed", state(zdoom, "src", "Water", true, false, true));
			Assert.Equal("Stale:FLOOR0_1 terrain changed", state(zdoom, "src", "", true, false, true));
			Assert.Equal("Current", state(zdoom, "src", "Lava", true, false, true));
			Assert.Equal("Current", state(zdoom, "src", "Water", false, false, true));
			Assert.Equal("Current", state(zdoom, "src", "Water", true, true, true));
			Assert.Equal("Current", state(zdoom, "src", "", true, false, false));
			Assert.Equal("Current", state(zdoom, "src", null!, true, false, true));
			Assert.Equal("Current", state(boom, "src", "Water", true, false, true));
			// A source change still wins over terrain
			Assert.Equal("Stale:FLOOR0_1 changed", state(zdoom, "changed", "Water", true, false, true));
		}

		#endregion
	}
}
