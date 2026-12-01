using CodeImp.DoomBuilder.Data;

namespace Builder.Tests
{
	public class MaterialDraftsTests : IDisposable
	{
		private readonly string root = Path.Combine(Path.GetTempPath(), "material-drafts-" + Guid.NewGuid().ToString("N"));

		public void Dispose()
		{
			if(Directory.Exists(root)) Directory.Delete(root, true);
		}

		private static MaterialDraft Draft(string location, string path, int lump, MaterialSourceKind kind, string text)
		{
			return new MaterialDraft(new MaterialSourceId(location, path, lump), kind, text);
		}

		[Fact]
		public void DraftsRoundTripWithIdentityKindAndText()
		{
			var drafts = new List<MaterialDraft>
			{
				Draft("/mods/a.pk3", "shaders/glow.fp", -1, MaterialSourceKind.Shader, "#define K 0.5 // \"quoted\" ü\r\nvoid main() {}\n"),
				Draft("/mods/b.wad", "GLDEFS", 3, MaterialSourceKind.Gldefs, "HardwareShader texture \"A\" { Shader \"x\" }"),
				Draft(@"C:\Mods\res", @"shaders\x.fp", -1, MaterialSourceKind.Shader, "\tx\\y"),
				new MaterialDraft(MaterialSourceId.Virtual("GLDEFS"), MaterialSourceKind.Gldefs, string.Empty),
			};
			MaterialDrafts.Write(root, "map", "/maps/m.wad", "MAP01", drafts);

			List<MaterialDraft> read = MaterialDrafts.Read(root, "map");
			Assert.Equal(drafts.Count, read.Count);
			for(int i = 0; i < drafts.Count; i++)
			{
				Assert.True(drafts[i].Id.Equals(read[i].Id), drafts[i].Id + " vs " + read[i].Id);
				Assert.Equal(drafts[i].Kind, read[i].Kind);
				Assert.Equal(drafts[i].Text, read[i].Text);
			}
			Assert.True(read[3].Id.IsVirtual);
		}

		// A shorter set must not bring back the text of a draft that was saved or discarded since
		[Fact]
		public void RewriteDropsStaleDraftsAndEmptyDeletesOnlyOwnFiles()
		{
			MaterialDrafts.Write(root, "map", "/maps/m.wad", "MAP01", new[] {
				Draft("/a", "one.fp", -1, MaterialSourceKind.Shader, "1"), Draft("/a", "two.fp", -1, MaterialSourceKind.Shader, "2") });
			MaterialDrafts.Write(root, "map", "/maps/m.wad", "MAP01", new[] { Draft("/a", "two.fp", -1, MaterialSourceKind.Shader, "2b") });
			string folder = Path.Combine(root, "map");
			Assert.Equal(new[] { "two.fp" }, MaterialDrafts.Read(root, "map").Select(d => d.Id.Path).ToArray());
			Assert.Equal(1, Directory.GetFiles(folder, "draft*.txt").Length);

			MaterialDrafts.Write(root, "map", "/maps/m.wad", "MAP01", new MaterialDraft[0]);
			Assert.False(Directory.Exists(folder));
			Assert.Empty(MaterialDrafts.Read(root, "map"));

			MaterialDrafts.Write(root, "map", "/maps/m.wad", "MAP01", new[] { Draft("/a", "one.fp", -1, MaterialSourceKind.Shader, "1") });
			File.WriteAllText(Path.Combine(folder, "notes.md"), "mine");
			MaterialDrafts.Delete(root, "map");
			Assert.Equal(new[] { "notes.md" }, Directory.GetFiles(folder).Select(Path.GetFileName).ToArray());
		}

		[Fact]
		public void EntriesWithMissingOrEscapingTextFilesAreSkipped()
		{
			MaterialDrafts.Write(root, "map", "/maps/m.wad", "MAP01", new[] {
				Draft("/a", "one.fp", -1, MaterialSourceKind.Shader, "1"), Draft("/a", "two.fp", -1, MaterialSourceKind.Shader, "2") });
			string folder = Path.Combine(root, "map");
			string[] files = Directory.GetFiles(folder, "draft*.txt").Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal).ToArray();
			File.Delete(Path.Combine(folder, files[0]));
			string index = Path.Combine(folder, "drafts.cfg");
			File.WriteAllText(index, File.ReadAllText(index).Replace("\"" + files[1] + "\"", "\"../" + files[1] + "\""));
			File.WriteAllText(Path.Combine(root, files[1]), "outside");
			Assert.Empty(MaterialDrafts.Read(root, "map"));
		}

		[Fact]
		public void MapKeysSeparateMapsAndAreFileNameSafe()
		{
			string[] keys = {
				MaterialDrafts.MapKey("/maps/my map.wad", null, "MAP01"),
				MaterialDrafts.MapKey("/maps/my map.wad", null, "MAP02"),
				MaterialDrafts.MapKey("/other/my map.wad", null, "MAP01"),
				MaterialDrafts.MapKey("/maps/x.wad", null, "../E1M1"),
				MaterialDrafts.MapKey("/mods/mod.zip", "maps/map01.wad", "MAP01"),
				MaterialDrafts.MapKey("/mods/mod.zip", "maps/map02.wad", "MAP01"),
			};
			Assert.Equal(keys.Length, keys.Distinct().Count());
			// Stable across sessions: an archive map is keyed by the archive and entry, not its temp working copy
			Assert.Equal(keys[0], MaterialDrafts.MapKey("/maps/my map.wad", null, "MAP01"));
			Assert.Equal(keys[4], MaterialDrafts.MapKey("/mods/mod.zip", "maps/map01.wad", "MAP01"));
			Assert.StartsWith("map01_MAP01_", keys[4]);
			foreach(string key in keys)
				Assert.True(System.Text.RegularExpressions.Regex.IsMatch(key, "^[A-Za-z0-9_-]+$"), key);
		}
	}
}
