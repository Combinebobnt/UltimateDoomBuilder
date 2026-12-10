using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Windows;
using CodeImp.DoomBuilder.ZDoom;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Text;

namespace Builder.Tests
{
	public partial class GeneratedPackTests
	{
		private static byte[] Name8(string name) { return Encoding.ASCII.GetBytes(name.PadRight(8, '\0')); }

		private static byte[] PatchNamesData(params string[] names)
		{
			return BitConverter.GetBytes(names.Length).Concat(names.SelectMany(Name8)).ToArray();
		}

		private static byte[] ClassicTextureData(string name, byte width = 64)
		{
			// A padded directory, so both readers have to honor the actual offset.
			var data = new byte[44];
			data[0] = 1;
			data[4] = 12;
			data[8] = 0xA9;
			Name8(name).CopyTo(data, 12);
			data[24] = width;
			data[26] = 64;
			data[32] = 1;
			return data;
		}

		private static GeneratedManifest NewClassicComposite(GeneratedPack pack, string name, string type = "WallTexture")
		{
			Assert.Null(pack.PrepareComposite(name, type + " " + name + ", 64, 64 { Patch STOCK, 0, 0 }", null,
				null, out var manifest, GeneratedOutputFormat.Boom));
			return manifest;
		}

		[Fact]
		public void ClassicCompositeCopiesEachLastTableAndAppendsWithoutChangingSourceRecords()
		{
			var config = FlatConfig();
			typeof(GameConfiguration).GetField("defaulttexturescale", Instance)!.SetValue(config, 1f);
			var map = (MapManager)RuntimeHelpers.GetUninitializedObject(typeof(MapManager));
			GC.SuppressFinalize(map);
			typeof(General).GetField("map", Static)!.SetValue(null, map);
			typeof(MapManager).GetField("config", Instance)!.SetValue(map, config);
			string first = Path.Combine(dir, "first.wad"), second = Path.Combine(dir, "second.wad"), third = Path.Combine(dir, "third.wad"), mapPath = Path.Combine(dir, "map.wad");
			byte[] texture1 = ClassicTextureData("FIRST"), texture2 = ClassicTextureData("OTHER"), pnames = PatchNamesData("STOCK", "STOCK2");
			WriteWad(first, ("TEXTURE1", texture1), ("PNAMES", PatchNamesData("WRONG")), ("TEXTURE2", ClassicTextureData("WRONG")));
			WriteWad(second, ("TEXTURE2", ClassicTextureData("BEFORE")), ("TEXTURE2", texture2));
			WriteWad(third, ("PNAMES", pnames));
			WriteWad(mapPath, ("MAP01", Array.Empty<byte>()));
			var pack = GeneratedPack.Open(Path.Combine(dir, "pack.wad"));
			var manifest = NewClassicComposite(pack, "NEW_WALL");
			using var a = new WADReader(Wad(first), config, true);
			using var b = new WADReader(Wad(second), config, true);
			using var c = new WADReader(Wad(third), config, true);
			using var m = new WADReader(Wad(mapPath), config, true);
			var tables = ClassicComposite.Read(new[] { a, b, c, m }, pack.Path, mapPath, GameType.DOOM);
			var lumps = tables.BuildTables(manifest);
			byte[] data(string name) => lumps.Single(l => l.Name == name).Data;
			Assert.Equal(first, manifest.ClassicTables["TEXTURE1"].Origin);
			Assert.Equal(second, manifest.ClassicTables["TEXTURE2"].Origin);
			Assert.Equal(third, manifest.ClassicTables["PNAMES"].Origin);
			Assert.Equal(texture1.Skip(8), data("TEXTURE1").Skip(12).Take(texture1.Length - 8));
			Assert.Equal(16, BitConverter.ToInt32(data("TEXTURE1"), 4));
			Assert.Equal(texture2, data("TEXTURE2"));
			Assert.Equal(pnames.Skip(4), data("PNAMES").Skip(4).Take(pnames.Length - 4));
			Assert.Equal(Name8("NEW_WALL"), data("PNAMES").Skip(pnames.Length).ToArray());
		var images = new List<ImageData>();
			var window = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
			GC.SuppressFinalize(window);
			using var bitmap = new Bitmap(1, 1);
			using var graphics = Graphics.FromImage(bitmap);
			typeof(MainForm).GetField("graphics", Instance)!.SetValue(window, graphics);
			var windowField = typeof(General).GetField("mainwindow", Static)!;
			var previousWindow = windowField.GetValue(null);
			try
			{
				windowField.SetValue(null, window);
				using var textureStream = new MemoryStream(data("TEXTURE1"));
				using var namesStream = new MemoryStream(data("PNAMES"));
				WADReader.LoadTextureSet("TEXTURE1", textureStream, ref images, new PatchNames(namesStream), true);
			}
			finally { windowField.SetValue(null, previousWindow); }
			Assert.Equal(new[] { "FIRST", "NEW_WALL" }, images.Select(i => i.Name).ToArray());
			var image = (TextureImage)images[1];
			var patch = Assert.Single(image.Patches);
			Assert.Equal("NEW_WALL", patch.LumpName);
			Assert.Equal(64, image.Width);
			Assert.Equal(64, image.Height);
			Assert.Equal(0, patch.X);
			Assert.Equal(0, patch.Y);
			foreach(var img in images) img.Dispose();
			lumps.Add(new GeneratedLump("NEW_WALL", GeneratedNamespace.Patches, new byte[] { 77 }));
			pack.Write(manifest, lumps);
			pack = GeneratedPack.Open(pack.Path);
			Assert.True(pack.IsWritable);
			Assert.Equal(3, pack.Manifest.Version);
			Assert.DoesNotContain("TEXTURES", Names(pack.Path));
			Assert.Null(tables.StaleReason(pack.Manifest));

			using(var loadedPack = new WADReader(Wad(pack.Path), config, true))
			{
				byte[] modified = ClassicTextureData("FIRST", 128);
				string changed = Path.Combine(dir, "changed.wad");
				WriteWad(changed, ("TEXTURE1", modified));
				using var d = new WADReader(Wad(changed), config, true);
				var changedTables = ClassicComposite.Read(new[] { a, b, c, d, loadedPack, m }, pack.Path, mapPath, GameType.DOOM);
				Assert.Contains("TEXTURE1", changedTables.StaleReason(pack.Manifest));
				manifest = GeneratedManifest.Parse(pack.Manifest.ToText());
				lumps = changedTables.BuildTables(manifest);
				Assert.Equal(GeneratedManifest.Sha256(modified), manifest.ClassicTables["TEXTURE1"].SourceHash);
				Assert.Null(changedTables.StaleReason(manifest));
			}

			pack.Write(manifest, lumps);
			Assert.DoesNotContain("TEXTURES", Names(pack.Path));
			GeneratedTexturesBookkeeping.Remove(manifest, new[] { "NEW_WALL" });
			pack.Write(manifest, tables.BuildTables(manifest));
			Assert.Equal(new[] { "UDBGEN", "PP_START", "PP_END" }, Names(pack.Path));
		}

		[Theory]
		[InlineData("PNAMES")]
		[InlineData("TEXTURE1")]
		[InlineData("TEXTURE2")]
		public void ClassicCompositeRefusesAnyMapTextureTable(string name)
		{
			string path = Path.Combine(dir, "map.wad");
			WriteWad(path, (name, new byte[4]));
			using var reader = new WADReader(Wad(path), FlatConfig(), true);
			var pack = GeneratedPack.Open(Path.Combine(dir, "pack.wad"));
			var manifest = NewClassicComposite(pack, "NEW_WALL");
			var source = ClassicComposite.Read(new[] { reader }, pack.Path, path, GameType.DOOM);
			Assert.Contains("map WAD contains " + name, Assert.Throws<InvalidDataException>(() => source.BuildTables(manifest)).Message);
			var strife = ClassicComposite.Read(new[] { reader }, pack.Path, path, GameType.STRIFE);
			Assert.Contains("Strife", Assert.Throws<InvalidDataException>(() => strife.BuildTables(manifest)).Message);
		}

		[Fact]
		public void ClassicCompositeBakesFlatAndMaskedTallPatch()
		{
			var palette = new Playpal();
			var pack = GeneratedPack.Open(Path.Combine(dir, "pack.wad"));
			var flat = NewClassicComposite(pack, "NEW_FLAT", "Flat");
			var entry = flat.Find("NEW_FLAT");
			using var bitmap = new Bitmap(64, 64);
			var model = CompositeTexture.Parse(entry.Definition);
			bitmap.SetPixel(3, 5, Color.FromArgb(255, palette[22].r, palette[22].g, palette[22].b));
			pack.Write(flat, new[] { ClassicComposite.Bake(entry, model, bitmap, palette) });
			Assert.Equal(new[] { "UDBGEN", "FF_START", "NEW_FLAT", "FF_END" }, Names(pack.Path));
			Assert.True(GeneratedPack.Open(pack.Path).Manifest.Find("NEW_FLAT").IsClassicComposite);
			Assert.Equal(4096, ReadWad(pack.Path).Single(l => l.name == "NEW_FLAT").data.Length);

			var wall = NewClassicComposite(pack, "NEW_WALL").Find("NEW_WALL");
			model = CompositeTexture.Parse(wall.Definition);
			model.Width = 1;
			model.Height = 300;
			Assert.Contains("254", ClassicComposite.OutputRefusal(model, GeneratedOutputFormat.Vanilla, GameType.DOOM));
			Assert.Null(ClassicComposite.OutputRefusal(model, GeneratedOutputFormat.Boom, GameType.DOOM));
			using var tall = new Bitmap(1, 300);
			tall.SetPixel(0, 5, Color.FromArgb(127, 25, 25, 25));
			tall.SetPixel(0, 290, Color.FromArgb(128, 25, 25, 25));
			var lump = ClassicComposite.Bake(wall, model, tall, palette);
			Assert.Equal(GeneratedNamespace.Patches, lump.Namespace);
			Assert.Equal(new byte[] { 254, 0, 0, 0, 36, 1 }, lump.Data.Skip(12).Take(6).ToArray());
			Assert.Equal((byte)255, lump.Data.Last());
		}

		// The stale check re-renders the stored definition and compares against this hash
		[Fact]
		public void ClassicBakeRecordsTheRenderHashOfAStoredDefinitionThatRoundTrips()
		{
			var palette = new Playpal();
			var pack = GeneratedPack.Open(Path.Combine(dir, "pack.wad"));
			const string definition = "Flat HASHED, 64, 64 { Patch STOCK, 3, -2 { FlipX Rotate 90 } Patch \"other\", 0, 0 }";
			Assert.Null(pack.PrepareComposite("HASHED", definition, null, null, out var manifest, GeneratedOutputFormat.Boom));
			var entry = manifest.Find("HASHED");
			using var bitmap = new Bitmap(64, 64);
			bitmap.SetPixel(3, 5, Color.FromArgb(255, 10, 20, 30));
			var lump = ClassicComposite.Bake(entry, CompositeTexture.Parse(entry.Definition), bitmap, palette);
			string hash = entry.SourceHash;
			Assert.Equal(ClassicComposite.PixelHash(AlignedFlatBaker.ToArgb(bitmap)), hash);
			bitmap.SetPixel(3, 5, Color.FromArgb(255, 10, 20, 31));
			Assert.NotEqual(hash, ClassicComposite.PixelHash(AlignedFlatBaker.ToArgb(bitmap)));

			pack.Write(manifest, new[] { lump });
			var stored = GeneratedPack.Open(pack.Path).Manifest.Find("HASHED");
			Assert.Equal(entry.Definition, stored.Definition);
			Assert.Equal(hash, stored.SourceHash);
			Assert.Equal(CompositeTexture.Parse(entry.Definition).Write(true), CompositeTexture.Parse(stored.Definition).Write(true));
		}

		[Fact]
		public void ClassicCompositeKeepsVanillaTestResourcesInOneOrderedMergeList()
		{
			Assert.Equal("-iwad \"%WP\" -merge \"%AP\" \"generated pack.wad\" \"%F\" -warp %L1",
				Launcher.MergeClassicResourceList("-iwad \"%WP\" -file \"%AP\" \"%F\" -warp %L1", "generated pack.wad"));
		Assert.Null(Launcher.MergeClassicResourceList("-file \"%F\"", "generated.wad"));
			Assert.Equal("-merge \"%AP\" \"generated.wad\" \"%F\"", Launcher.MergeClassicResourceList("-merge \"%AP\" \"%F\"", "generated.wad"));
			Assert.Null(Launcher.MergeClassicResourceList("-merge %AP %F -file override.wad", "generated.wad"));
			Assert.True(Launcher.HasClassicResourceOverride("-skill 4 -FILE \"extra.wad\""));
			Assert.False(Launcher.HasClassicResourceOverride("-skill 4 -nomonsters"));
		}

		[Fact]
		public void ClassicLayerSourceKindsRoundTripInTheEditableDefinitionOnly()
		{
			var model = CompositeTexture.Parse("WallTexture OUTPUT, 64, 64 { Patch SHARED, 0, 0 Patch SHARED, 32, 0 Patch SOURCE, 13, 0 }");
			model.Layers[0].Source = CompositeLayerSource.Wall;
			model.Layers[1].Source = CompositeLayerSource.Patch;
			model.Layers[2].Source = CompositeLayerSource.Flat;
			model.Layers[1].Hidden = true;
			Assert.Equal(new[] { CompositeLayerSource.Wall, CompositeLayerSource.Flat }, CompositeTexture.Parse(model.Write(true)).Layers.Select(l => l.Source).ToArray());
			Assert.All(CompositeTexture.Parse(model.Write()).Layers, l => Assert.Equal(CompositeLayerSource.Automatic, l.Source));
		}

		[Fact]
		public void ClassicCompositeDoesNotInsertAFrameIntoAnExistingAnimation()
		{
			string path = Path.Combine(dir, "animated.wad");
			var animation = new byte[24];
			animation[0] = 1;
			Name8("FRAME2").CopyTo(animation, 1);
			Name8("FRAME1").CopyTo(animation, 10);
			animation[19] = 8;
			animation[23] = 255;
			WriteWad(path, ("PNAMES", PatchNamesData("STOCK")), ("TEXTURE1", ClassicTextureData("FRAME1")), ("TEXTURE2", ClassicTextureData("FRAME2")), ("ANIMATED", animation));
			using var reader = new WADReader(Wad(path), FlatConfig(), true);
			var pack = GeneratedPack.Open(Path.Combine(dir, "pack.wad"));
			var manifest = NewClassicComposite(pack, "NEW_WALL");
			var source = ClassicComposite.Read(new[] { reader }, pack.Path, null, GameType.DOOM);
			Assert.Contains("Animation FRAME1 to FRAME2", Assert.Throws<InvalidDataException>(() => source.BuildTables(manifest)).Message);
		}

	[Fact]
	public void ClassicCompositeProtectsForeignTablesAndKeepsPackBeforeMap()
	{
		string path = Path.Combine(dir, "pack.wad");
		WriteWad(path, ("UDBGEN", Encoding.UTF8.GetBytes(new GeneratedManifest().ToText())), ("TEXTURE2", ClassicTextureData("FOREIGN")));
		var pack = GeneratedPack.Open(path);
		Assert.Contains("does not own", pack.PrepareComposite("NEW_WALL", "WallTexture NEW_WALL, 64, 64 { Patch STOCK, 0, 0 }", null, null, out _, GeneratedOutputFormat.Boom));
		Assert.False(pack.IsNameFree("PNAMES", null, null));
		Assert.False(pack.IsNameFree("TEXTURES", null, null));
		string map = Path.Combine(dir, "map.wad"), resource = Path.Combine(dir, "resource.wad");
		var resources = new DataLocationList { Wad(path), Wad(resource), Wad(map) };
		GeneratedTexturesMapSettings.MoveListedPackLast(resources, path, map);
		Assert.Equal(new[] { resource, path, map }, resources.Select(l => l.location).ToArray());
	}
	}
}
