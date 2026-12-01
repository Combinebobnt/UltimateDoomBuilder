using System.Collections;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.GZBuilder.Data;
using CodeImp.DoomBuilder.IO;

namespace Builder.Tests
{
	// The per-commit material target index against the unindexed lookups it replaces
	public partial class ResourceImageRegistrationTests
	{
		private void ConfigureSprites(string engine)
		{
			var config = new Configuration();
			Assert.True(config.InputConfiguration("basegame = \"doom\"; engine = \"" + engine + "\"; longtexturenames = true; formatinterface = \"DoomMapSetIO\"; mixtexturesflats = false; decorategames = \"\"; sprites { standard1 { start = \"S_START\"; end = \"S_END\"; } }"));
			Set(General.Map, "config", new GameConfiguration(config));
		}

		private string Lumps(params string[] names)
		{
			string path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".wad");
			using(var wad = new WAD(path))
			{
				int position = 0;
				foreach(string name in names)
				{
					byte[] bytes = name == "TEXTURES" ? Encoding.ASCII.GetBytes("WallTexture MATCH, 16, 16 {}\nTexture EMBTEX, 16, 16 {}") : new byte[] { 1, 2, 3, 4 };
					wad.Insert(name, position++, bytes.Length).Stream.Write(bytes, 0, bytes.Length);
				}
			}
			return path;
		}

		private static KeyValuePair<string, byte[]> Bytes(string path, byte[] data) => new KeyValuePair<string, byte[]>(path, data);

		// A WAD, a PK3 and a directory, each with sprites, textures and an embedded WAD where it can hold one
		private DataReader[] SpriteFixture()
		{
			var wad = new WADReader(new DataLocation(DataLocation.RESOURCE_WAD, Lumps("TEXTURES", "OUTSIDE", "S_START", "SPRTA0", "MATCH", "SHARED", "S_END", "LATE"), false, false, false, null), General.Map.Config, true);
			readers.Add(wad);
			var pk3 = Archive(Image("textures/MATCH.png"), Text("TEXTURES", "Texture MATCH, 64, 64 {}\nTexture SHARED, 8, 8 {}"),
				Image("sprites/SPRTB0.png"), Image("sprites/abcdefghij.png"), Image("sprites/sub/DEEPA0.png"), Image("graphics/SPRTC0.png"),
				Bytes("inner.wad", File.ReadAllBytes(Lumps("TEXTURES", "S_START", "BOTHA0", "SHARED", "S_END"))));
			string dir = Path.Combine(directory, "dir-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(Path.Combine(dir, "sprites")); Directory.CreateDirectory(Path.Combine(dir, "textures"));
			foreach(var entry in new[] { Image("sprites/DIRSA0.png"), Image("sprites/SPRTA0.png"), Image("textures/DIRTEX.png") })
				File.WriteAllBytes(Path.Combine(dir, entry.Key), entry.Value);
			File.Copy(Lumps("S_START", "EMBDA0", "S_END"), Path.Combine(dir, "e.wad"));
			var folder = new DirectoryReader(new DataLocation(DataLocation.RESOURCE_DIRECTORY, dir, false, false, false, null), General.Map.Config, true);
			readers.Add(folder);
			return new DataReader[] { wad, pk3, folder };
		}

		private static readonly string[] ProbeNames = { "SPRTA0", "sprta0", "MATCH", "SHARED", "OUTSIDE", "LATE", "SPRTB0", "SPRTC0", "abcdefghij", "ABCDEFGHIJ",
			"abcd", "abcdefghijk", "DEEPA0", "BOTHA0", "DIRSA0", "EMBDA0", "NOPE", "S_START", "TOOLONGNAME", "sub/DEEPA0", "A\\B", "x:y" };

		[Fact]
		public void FirstFileIndexEqualsGetFirstFileForEveryQuery()
		{
			string S(string p) => p.Replace('/', Path.DirectorySeparatorChar);
			var files = new DirectoryFilesList("test", null, true, new[] { "other/abcd.png", "sprites/abcdefghij.png", "sprites/abcd.png", "sprites/sub/zzzz.png",
				"sprites/QQQQ.png", "other/qqqq.png", "sprites/abcdzz.lmp", "sprites/abcdzzzzzzz.png", "sprites/longertitle.png", "sprites/zz.png" }
				.Select(n => new DirectoryFileEntry(S(n), FileTitleStyle.DEFAULT)).ToList());
			Func<string, string> index = files.CreateFirstFileIndex("sprites");
			var titles = new List<string> { "abcd", "abcdefghij", "zzzz", "qqqq", "abcdzz", "abcdzzzzzzz", "longertitle", "zz", "missing", "abcdefghijkl", "" };
			foreach(string title in titles.ToList()) for(int i = 1; i < title.Length; i++) titles.Add(title.Substring(0, i));
			var failures = new List<string>();
			foreach(string title in titles.Concat(titles.Select(t => t.ToUpperInvariant())).Distinct())
			{
				string expected = files.GetFirstFile("sprites", title, true), actual = index(title);
				if(expected != actual) failures.Add(title + ": " + expected + " != " + actual);
			}
			Assert.Empty(failures);
			// Enumeration order decides between an exact short title and an earlier matching long one
			Assert.Equal(S("sprites/abcdefghij.png"), index("abcd"));
		}

		[Fact]
		public void ReaderSpriteProbesEqualGetSpriteExists()
		{
			ConfigureSprites("gzdoom");
			var failures = new List<string>();
			int found = 0;
			foreach(DataReader reader in SpriteFixture())
			{
				Func<string, bool> probe = reader.CreateSpriteProbe();
				foreach(string name in ProbeNames)
				{
					bool expected = reader.GetSpriteExists(name);
					if(expected) found++;
					if(probe(name) != expected) failures.Add(reader.GetType().Name + " " + name);
				}
			}
			Assert.Empty(failures);
			Assert.True(found >= 10, "fixture sprites found: " + found);
		}

		[Theory]
		[InlineData("gzdoom")]
		[InlineData("zandronum")]
		public void IndexedTargetsEqualTheUnindexedLookup(string engine)
		{
			ConfigureSprites(engine);
			DataManager data = Load(SpriteFixture());
			AssertIndexMatchesOracle(data, ProbeNames);
		}

		[Theory]
		[InlineData("gzdoom")]
		[InlineData("zandronum")]
		public void IndexedTargetsEqualTheUnindexedLookupOnRegistrationFixtures(string engine)
		{
			Configure(engine);
			string old = Wad("WallTexture MATCH, 32, 32 {}");
			var oldreader = new WADReader(new DataLocation(DataLocation.RESOURCE_WAD, old, false, false, false, null), General.Map.Config, true);
			readers.Add(oldreader);
			var reader = Archive(Bytes("first.wad", File.ReadAllBytes(Wad("Texture MATCH, 64, 64 {}"))), Bytes("last.wad", File.ReadAllBytes(Wad("WallTexture MATCH, 128, 128 {}"))),
				Text("TEXTURES", "WallTexture MATCH, 32, 32 {}\nTexture MATCH, 64, 64 {}\nTexture OTHER, 8, 8 {}"), Image("textures/MATCH.png"), Image("flats/MATCH.png"), Image("textures/sub/PATHED.png"));
			DataManager data = Load(oldreader, reader);
			AssertIndexMatchesOracle(data, new[] { "MATCH", "OTHER", "textures/MATCH.png", "textures/sub/PATHED.png", "NOPE" });
		}

		private void AssertIndexMatchesOracle(DataManager data, IEnumerable<string> extra)
		{
			var registrations = Get<IDictionary>(data, "materialregistrations");
			var names = registrations.Keys.Cast<ImageData>().SelectMany(image => new[] { image.ShortName, image.Name }).Concat(extra).Where(n => n != null).Distinct().ToList();
			Type indextype = typeof(DataManager).GetNestedType("MaterialTargetIndex", BindingFlags.NonPublic)!;
			object shared = Activator.CreateInstance(indextype, Instance, null, new object[] { data }, null)!;
			MethodInfo indexed = typeof(DataManager).GetMethod("FindMaterialTargetIn", Instance)!;
			var failures = new List<string>();
			foreach(string name in names)
			foreach(MaterialTarget target in Enum.GetValues(typeof(MaterialTarget)))
			foreach(bool overridable in new[] { false, true })
			{
				var definition = new GldefsMaterial { Name = name, Target = target, Overridable = overridable };
				ImageData expected = Oracle(data, definition);
				if(!ReferenceEquals(expected, Call(data, "FindMaterialTarget", definition))) failures.Add("fresh " + name + " " + target + " " + overridable);
				if(!ReferenceEquals(expected, indexed.Invoke(data, new object[] { definition, shared, null }))) failures.Add("shared " + name + " " + target + " " + overridable);
			}
			Assert.Empty(failures);
		}

		// The lookup as it was before the index, kept verbatim as the reference
		private static ImageData Oracle(DataManager data, GldefsMaterial definition)
		{
			bool gzdoom = GldefsMaterial.IsGZDoom(General.Map.Config.MaterialEngineName);
			if(definition.Name.Contains("/"))
			{
				var all = Get<Dictionary<long, ImageData>>(data, "textures").Values.Concat(Get<Dictionary<long, ImageData>>(data, "flats").Values);
				ImageData exact = all.FirstOrDefault(image => string.Equals(image.Name.Replace('\\', '/'), definition.Name, StringComparison.OrdinalIgnoreCase));
				return exact ?? (gzdoom ? (ImageData)Call(data, "GetFullMaterialImage", definition.Name) : null);
			}
			var containers = Get<List<DataReader>>(data, "containers");
			var registrations = Get<IDictionary>(data, "materialregistrations");
			int Field(ImageData image, string name) { object r = registrations[image]!; return (int)r.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(r)!; }
			ImageData sprite = null;
			int spritereader = containers.FindLastIndex(reader => reader.GetSpriteExists(definition.Name));
			if(spritereader >= 0) sprite = data.GetSpriteImage(definition.Name);
			var candidates = registrations.Keys.Cast<ImageData>().Where(image => string.Equals(image.ShortName, definition.Name, StringComparison.OrdinalIgnoreCase) || string.Equals(image.Name, definition.Name, StringComparison.OrdinalIgnoreCase))
				.OrderByDescending(image => Field(image, "Resource")).ThenByDescending(image => Field(image, "Source"))
				.ThenByDescending(image => image.AnimationUseType == 2 ? 3 : image.AnimationUseType).ThenByDescending(image => Field(image, "Order")).ToList();
			if(sprite != null)
			{
				int position = candidates.FindIndex(image => Field(image, "Resource") < spritereader || (Field(image, "Resource") == spritereader && image.AnimationUseType != 2));
				candidates.Insert(position < 0 ? candidates.Count : position, sprite);
			}
			return GldefsMaterial.SelectTarget(candidates, definition.Target, gzdoom && definition.Overridable);
		}
	}
}
