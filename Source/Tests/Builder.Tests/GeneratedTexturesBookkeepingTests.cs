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
	}
}
