using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.GZBuilder.Data;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.ZDoom;

namespace Builder.Tests
{
	[Collection("GeneralStatics")]
	public class MaterialOverlayTests : IDisposable
	{
		private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
		private readonly SndInfoParserTests.FakeMap map = new SndInfoParserTests.FakeMap("doom");
		private readonly string directory = Path.Combine(Path.GetTempPath(), "material-overlay-" + Guid.NewGuid().ToString("N"));
		private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
		private static readonly string[] statics = { "thisasm", "scriptconfigs", "settings" };
		private readonly object[] previous = statics.Select(name => typeof(General).GetField(name, Static)!.GetValue(null)).ToArray();
		private readonly List<DataReader> readers = new List<DataReader>();

		public MaterialOverlayTests()
		{
			try
			{
				Directory.CreateDirectory(directory);
				// GameConfiguration's constructor reads these, as in ResourceImageRegistrationTests
				typeof(General).GetField("thisasm", Static)!.SetValue(null, typeof(General).Assembly);
				typeof(General).GetField("scriptconfigs", Static)!.SetValue(null, new Dictionary<string, ScriptConfiguration>());
				typeof(General).GetField("settings", Static)!.SetValue(null, new ProgramConfiguration());
				var config = new Configuration();
				Assert.True(config.InputConfiguration("basegame = \"doom\"; engine = \"uzdoom\"; longtexturenames = true; formatinterface = \"DoomMapSetIO\";"));
				typeof(MapManager).GetField("config", Instance)!.SetValue(General.Map, new GameConfiguration(config));
			}
			catch { Dispose(); throw; }
		}

		public void Dispose()
		{
			foreach(DataReader reader in readers) reader.Dispose();
			for(int i = 0; i < statics.Length; i++) typeof(General).GetField(statics[i], Static)!.SetValue(null, previous[i]);
			map.Dispose();
			if(Directory.Exists(directory)) Directory.Delete(directory, true);
		}

		private static void Set(object target, string name, object value) => target.GetType().GetField(name, Instance)!.SetValue(target, value);
		private static object Call(DataManager target, string name, params object[] args)
		{
			try { return typeof(DataManager).GetMethod(name, Instance)!.Invoke(target, args); }
			catch(TargetInvocationException e) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException!).Throw(); throw; }
		}

		private DataManager Data(MaterialOverlayStore store, params DataReader[] containers)
		{
			var data = (DataManager)RuntimeHelpers.GetUninitializedObject(typeof(DataManager));
			GC.SuppressFinalize(data);
			Set(data, "containers", containers.ToList());
			data.MaterialOverlays = store;
			return data;
		}

		private PK3Reader Archive(params (string path, string text)[] entries)
		{
			string path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".pk3");
			using(var stream = File.Create(path))
			using(var zip = new ZipArchive(stream, ZipArchiveMode.Create))
				foreach(var entry in entries)
					using(var output = zip.CreateEntry(entry.path).Open())
					{
						byte[] bytes = Encoding.ASCII.GetBytes(entry.text);
						output.Write(bytes, 0, bytes.Length);
					}
			return Track(new PK3Reader(new DataLocation(DataLocation.RESOURCE_PK3, path, false, false, false, null), General.Map.Config, true));
		}

		private WADReader Wad(params (string name, string text)[] lumps)
		{
			string path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".wad");
			using(var wad = new WAD(path))
				for(int i = 0; i < lumps.Length; i++)
				{
					byte[] bytes = Encoding.ASCII.GetBytes(lumps[i].text);
					wad.Insert(lumps[i].name, i, bytes.Length).Stream.Write(bytes, 0, bytes.Length);
				}
			return Track(new WADReader(new DataLocation(DataLocation.RESOURCE_WAD, path, false, false, false, null), General.Map.Config, true));
		}

		private T Track<T>(T reader) where T : DataReader
		{
			readers.Add(reader);
			return reader;
		}

		// DataManager.ParseGldefs's result object, and its parser
		private static object ParseResult(DataManager data, ICollection<MaterialSourceId> current = null)
			=> Call(data, "ParseGldefs", current);
		private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, Instance)!.GetValue(target)!;
		private static GldefsParser ParseGldefs(DataManager data, ICollection<MaterialSourceId> current = null)
			=> Field<GldefsParser>(ParseResult(data, current), "Parser");

		private static MaterialOverlay Overlay(MaterialOverlayStore store, MaterialSourceId id, MaterialSourceKind kind, string text)
		{
			MaterialOverlay overlay = store.GetOrAdd(id, kind);
			overlay.SetCurrent(text);
			overlay.PromoteCurrent();
			return overlay;
		}

		private static string Text(TextResourceData data)
		{
			using(var reader = new StreamReader(data.Stream)) return reader.ReadToEnd();
		}

		[Fact]
		public void BlocksRecordTheirFileAndLineAndMergeKeepsThemInOrder()
		{
			var reader = Archive(
				("GLDEFS", "// comment\r\n\r\nHardwareShader texture WALL\r\n{\r\n shader \"shaders/a.fp\"\r\n}\r\n#include \"inc/more.txt\"\nbrightmap texture WALL { map \"bm.png\" }\n"),
				("inc/more.txt", "\n\n\rmaterial texture WALL { shader \"shaders/b.fp\" }\n"));
			GldefsParser parser = ParseGldefs(Data(null, reader));
			Assert.False(parser.HasError, parser.ErrorDescription);
			var material = new GldefsMaterial();
			foreach(GldefsMaterial definition in parser.Materials)
			{
				Assert.Single(definition.Sources);
				material.Merge(definition);
			}
			var expected = new[] { ("GLDEFS", 2, true), ("inc/more.txt", 3, true), ("GLDEFS", 7, false) };
			Assert.Equal(expected, material.Sources.Select(source => (source.Id.Path, source.Line, source.SetsShader)).ToArray());
			Assert.All(material.Sources, source => Assert.Equal(new MaterialSourceId(reader.Location.location, source.Id.Path, -1), source.Id));
			Assert.Empty(GldefsMaterial.AddAutoLayers(null, "WALL", path => path).Sources);
		}

		[Fact]
		public void EachGldefsLumpInAWadIsItsOwnSource()
		{
			var wad = Wad(("GLDEFS", "brightmap texture A { map \"a\" }"), ("MAP01", ""), ("GLDEFS", "\nbrightmap texture B { map \"b\" }"));
			GldefsParser parser = ParseGldefs(Data(null, wad));
			Assert.False(parser.HasError, parser.ErrorDescription);
			Assert.Equal(new[] { (0, 0), (2, 1) }, parser.Materials.Select(m => (m.Sources[0].Id.LumpIndex, m.Sources[0].Line)).ToArray());
		}

		[Fact]
		public void BlockLineMatchesGetCurrentLineNumberAtEveryPosition()
		{
			string[] texts = { "", "a", "ab\ncd\n", "ab\r\ncd\r\n", "ab\rcd\r", "\r\r", "a\r\nb\nc\rd\n\re", "a\n\r", "a\r\n\n" };
			var failures = new List<string>();
			foreach(string text in texts)
			{
				var parser = new GldefsParser();
				var stream = new MemoryStream(Encoding.ASCII.GetBytes(text));
				typeof(ZDTextParser).GetField("datastream", Instance)!.SetValue(parser, stream);
				typeof(ZDTextParser).GetField("prevstreamposition", Instance)!.SetValue(parser, -1L);
				for(int pos = 0; pos <= text.Length; pos++)
				{
					stream.Position = pos;
					var expected = (int)typeof(ZDTextParser).GetMethod("GetCurrentLineNumber", Instance)!.Invoke(parser, null)!;
					stream.Position = pos;
					var actual = (int)typeof(GldefsParser).GetMethod("BlockLine", Instance)!.Invoke(parser, null)!;
					if(actual != expected || stream.Position != pos) failures.Add(text.Replace("\r", "\\r").Replace("\n", "\\n") + " @" + pos + ": " + actual + " vs " + expected);
				}
			}
			Assert.True(failures.Count == 0, string.Join("; ", failures));
		}

		[Fact]
		public void AnEmptyStoreChangesNoGldefsOrShaderLookup()
		{
			var reader = Archive(("GLDEFS", "#include \"inc.txt\"\nHardwareShader texture A { shader \"shaders/a.fp\" }"),
				("inc.txt", "brightmap texture B { map \"b\" }"), ("shaders/a.fp", "vec4 Process(vec4 c) { return c; }"));
			GldefsParser bare = ParseGldefs(Data(null, reader));
			DataManager data = Data(new MaterialOverlayStore(), reader);
			GldefsParser stored = ParseGldefs(data);
			Assert.Equal(bare.Materials.Select(m => (m.Name, m.Shader, m.Brightmap)), stored.Materials.Select(m => (m.Name, m.Shader, m.Brightmap)));
			Assert.Equal(2, stored.Materials.Count);
			Assert.Equal("vec4 Process(vec4 c) { return c; }", data.GetMaterialShaderSource("shaders/a.fp"));
			Assert.Equal("vec4 Process(vec4 c) { return c; }", Data(null, reader).GetMaterialShaderSource("shaders/a.fp"));
			Assert.Null(data.GetMaterialShaderSource("shaders/missing.fp"));
		}

		[Fact]
		public void LastGoodTextReplacesContainerFilesIncludesAndShaders()
		{
			var reader = Archive(("GLDEFS", "#include \"inc.txt\"\nHardwareShader texture A { shader \"shaders/a.fp\" }"),
				("inc.txt", "brightmap texture B { map \"b\" }"), ("shaders/a.fp", "old shader"));
			var store = new MaterialOverlayStore();
			string location = reader.Location.location;
			Overlay(store, new MaterialSourceId(location, "GLDEFS", -1), MaterialSourceKind.Gldefs, "#include \"inc.txt\"\nHardwareShader texture A { shader \"shaders/c.fp\" }");
			Overlay(store, new MaterialSourceId(location, "inc.txt", -1), MaterialSourceKind.Gldefs, "brightmap texture B { map \"edited\" }");
			Overlay(store, new MaterialSourceId(location, "shaders/a.fp", -1), MaterialSourceKind.Shader, "new shader");
			// Current alone is not previewed: only LastGood is read
			store.GetOrAdd(new MaterialSourceId(location, "shaders/c.fp", -1), MaterialSourceKind.Shader).SetCurrent("unparsed");
			DataManager data = Data(store, reader);
			GldefsParser parser = ParseGldefs(data);
			Assert.False(parser.HasError, parser.ErrorDescription);
			Assert.Equal(new (string, string, string)[] { ("B", null, "edited"), ("A", "shaders/c.fp", null) }, parser.Materials.Select(m => (m.Name, m.Shader, m.Brightmap)).ToArray());
			Assert.Equal("new shader", data.GetMaterialShaderSource("shaders/a.fp"));
			Assert.Null(data.GetMaterialShaderSource("shaders/c.fp"));
		}

		[Fact]
		public void VirtualFilesParseLastAndIncludeFromTheContainers()
		{
			var first = Archive(("GLDEFS", "HardwareShader texture A { shader \"shaders/a.fp\" }"), ("shared.txt", "brightmap texture S { map \"first\" }"));
			var second = Archive(("GLDEFS", "brightmap texture B { map \"b\" }"), ("shared.txt", "brightmap texture S { map \"second\" }"), ("shaders/v.fp", "container"));
			var store = new MaterialOverlayStore();
			Overlay(store, MaterialSourceId.Virtual("zz.txt"), MaterialSourceKind.Gldefs, "#include \"shared.txt\"\nHardwareShader texture A { shader \"shaders/v.fp\" }");
			Overlay(store, MaterialSourceId.Virtual("shaders/v.fp"), MaterialSourceKind.Shader, "virtual");
			Overlay(store, MaterialSourceId.Virtual("shaders/new.fp"), MaterialSourceKind.Shader, "brand new");
			store.GetOrAdd(MaterialSourceId.Virtual("aa.txt"), MaterialSourceKind.Gldefs).SetCurrent("never parsed {");
			DataManager data = Data(store, first, second);
			GldefsParser parser = ParseGldefs(data);
			Assert.False(parser.HasError, parser.ErrorDescription);
			Assert.Equal(new[] { "A", "B", "S", "A" }, parser.Materials.Select(m => m.Name).ToArray());
			Assert.Equal("second", parser.Materials[2].Brightmap);
			GldefsMaterial last = parser.Materials[3];
			Assert.Equal(MaterialSourceId.Virtual("zz.txt"), last.Sources[0].Id);
			Assert.Equal(1, last.Sources[0].Line);
			var merged = new GldefsMaterial();
			merged.Merge(parser.Materials[0]);
			merged.Merge(last);
			Assert.Equal("shaders/v.fp", merged.Shader);
			Assert.Equal("virtual", data.GetMaterialShaderSource("shaders/v.fp"));
			Assert.Equal("brand new", data.GetMaterialShaderSource("shaders/new.fp"));
		}

		[Fact]
		public void AWadInsideAnArchiveKeepsItsIdentityAcrossAReaderRebuild()
		{
			string wadpath = Path.Combine(directory, "inner.wad");
			using(var wad = new WAD(wadpath))
			{
				byte[] bytes = Encoding.ASCII.GetBytes("brightmap texture A { map \"original\" }");
				wad.Insert("GLDEFS", 0, bytes.Length).Stream.Write(bytes, 0, bytes.Length);
			}
			string archive = Path.Combine(directory, "outer.pk3");
			using(var stream = File.Create(archive))
			using(var zip = new ZipArchive(stream, ZipArchiveMode.Create))
			using(var output = zip.CreateEntry("inner.wad").Open())
			{
				byte[] bytes = File.ReadAllBytes(wadpath);
				output.Write(bytes, 0, bytes.Length);
			}
			// Embedded WADs are extracted under the map's temp path
			Set(General.Map, "temppath", directory);
			PK3Reader Open() => Track(new PK3Reader(new DataLocation(DataLocation.RESOURCE_PK3, archive, false, false, false, null), General.Map.Config, true));

			var store = new MaterialOverlayStore();
			PK3Reader first = Open();
			Assert.Single(first.Wads);
			GldefsParser parser = ParseGldefs(Data(store, first));
			Assert.False(parser.HasError, parser.ErrorDescription);
			MaterialSourceId id = Assert.Single(parser.Materials).Sources[0].Id;
			Assert.Equal(new MaterialSourceId(Path.Combine(archive, "inner.wad"), "GLDEFS", 0), id);
			Overlay(store, id, MaterialSourceKind.Gldefs, "brightmap texture A { map \"edited\" }");

			PK3Reader rebuilt = Open();
			Assert.NotEqual(first.Wads[0].Location.location, rebuilt.Wads[0].Location.location);
			DataManager data = Data(store, rebuilt);
			Assert.Equal("edited", Assert.Single(ParseGldefs(data).Materials).Brightmap);
			Assert.Same(rebuilt.Wads[0], data.FindMaterialSourceReader(id));
			Assert.Equal("brightmap texture A { map \"original\" }", data.LoadMaterialSourceText(id));
		}

		[Fact]
		public void MaterialEditFilesRoundTripThroughTheMapSettings()
		{
			var settings = new MaterialEditMapSettings();
			var lump = new MaterialSourceId("/res/a.wad", "GLDEFS", 3);
			var file = new MaterialSourceId("/res/b.pk3", "shaders/x.fp", -1);
			settings.SetFile(lump, "/out/GLDEFS.txt");
			settings.SetFile(file, "/out/x.fp");
			settings.SetFile(MaterialSourceId.Virtual("gone"), null);
			var cfg = new Configuration(true);
			settings.Write(cfg);
			MaterialEditMapSettings read = MaterialEditMapSettings.Read(cfg);
			Assert.Equal(2, read.Count);
			Assert.Equal("/out/GLDEFS.txt", read.GetFile(lump));
			Assert.Equal("/out/x.fp", read.GetFile(file));
			read.SetFile(lump, null);
			read.SetFile(file, null);
			read.Write(cfg);
			Assert.Equal(0, MaterialEditMapSettings.Read(cfg).Count);
		}

		[Fact]
		public void ANewVirtualFileNeverSavesToAnEarlierBuffersFile()
		{
			var settings = new MaterialEditMapSettings();
			var store = new MaterialOverlayStore();
			var first = new MaterialEditState(store, MaterialSourceId.Virtual("GLDEFS"), MaterialSourceKind.Gldefs, null, "HardwareShader texture A {}");
			settings.SetFile(first.Id, "/out/new.gld");
			first.MarkSaved("/out/new.gld");
			Assert.Equal("/out/new.gld", first.SaveTarget(settings));
			Assert.Equal(0, settings.Count);

			// A later buffer shares the id but not the save
			store.Remove(first.Id);
			var second = new MaterialEditState(store, MaterialSourceId.Virtual("GLDEFS"), MaterialSourceKind.Gldefs, null, "HardwareShader texture B {}");
			Assert.Null(second.SaveTarget(settings));

			// Nor through a settings file written before virtual files were skipped
			var cfg = new Configuration(true);
			var fields = new System.Collections.Specialized.ListDictionary { { "location", second.Id.Location }, { "path", second.Id.Path }, { "lump", -1 }, { "file", "/out/new.gld" } };
			cfg.WriteSetting("materialedits", new System.Collections.Specialized.ListDictionary { { "edit1", fields } });
			MaterialEditMapSettings old = MaterialEditMapSettings.Read(cfg);
			Assert.Equal(0, old.Count);
			Assert.Null(old.GetFile(second.Id));
		}

		[Fact]
		public void SavesNeverTargetALoadedArchiveAndNameTheDirectoryResourceTheyLandIn()
		{
			string archive = Path.Combine(directory, "mod.pk3");
			string folder = Path.Combine(directory, "res");
			var resources = new[]
			{
				new DataLocation(DataLocation.RESOURCE_PK3, archive, false, false, false, null),
				new DataLocation(DataLocation.RESOURCE_DIRECTORY, folder, false, false, false, null),
			};
			Assert.NotNull(MaterialEditing.SaveRefusal(archive, resources));
			Assert.NotNull(MaterialEditing.SaveRefusal(Path.Combine(directory, ".", "mod.pk3"), resources));
			Assert.Null(MaterialEditing.SaveRefusal(Path.Combine(directory, "out.fp"), resources));
			Assert.Null(MaterialEditing.SaveRefusal(Path.Combine(folder, "shaders", "a.fp"), resources));
			Assert.Equal(folder, MaterialEditing.DirectoryResourceHolding(Path.Combine(folder, "shaders", "a.fp"), resources));
			Assert.Null(MaterialEditing.DirectoryResourceHolding(folder + "2/a.fp", resources));
			Assert.Null(MaterialEditing.DirectoryResourceHolding(Path.Combine(directory, "out.fp"), resources));

			// A save keeps the loaded file's line endings, whatever the editor turned them into
			Assert.Equal("a\nb\n", MaterialEditing.WithLineEndings("a\r\nb\r\n", "x\ny\n"));
			Assert.Equal("a\r\nb\r\n", MaterialEditing.WithLineEndings("a\nb\r\n", "x\r\ny\r\n"));
			Assert.Equal("a" + Environment.NewLine + "b", MaterialEditing.WithLineEndings("a\r\nb", null));
			Assert.Equal("a" + Environment.NewLine + "b", MaterialEditing.WithLineEndings("a\r\nb", "one line"));

			string target = Path.Combine(directory, "out.fp");
			MaterialEditing.WriteFile(target, "first");
			MaterialEditing.WriteFile(target, "second");
			Assert.Equal("second", File.ReadAllText(target));
			Assert.False(File.Exists(target + ".saving"));
		}

		[Fact]
		public void AnEditStateKeepsTheOverlayInStepWithTheEditor()
		{
			var store = new MaterialOverlayStore();
			var id = new MaterialSourceId("/res/mod.pk3", "shaders/a.fp", -1);
			var state = new MaterialEditState(store, id, MaterialSourceKind.Shader, "loaded");
			Assert.Equal("loaded", state.Text);
			state.Edit("loaded");
			Assert.False(state.HasOverlay);
			state.Edit("edited");
			Assert.True(state.HasOverlay);
			Assert.False(state.HasPreview);
			Assert.Equal("edited", state.Text);
			store.Get(id).PromoteCurrent();
			Assert.True(state.HasPreview);
			// Back to the loaded text keeps the overlay, so the preview can return to it
			state.Edit("loaded");
			Assert.Equal("loaded", store.Get(id).Current);

			var created = new MaterialEditState(store, MaterialSourceId.Virtual("GLDEFS"), MaterialSourceKind.Gldefs, null, "HardwareShader texture A {}");
			Assert.True(created.HasOverlay);
			Assert.Equal("HardwareShader texture A {}", created.Text);

			// The Linux editor hands back CRLF for an LF file: still the loaded text, so no overlay
			var lf = new MaterialEditState(store, new MaterialSourceId("/res/mod.pk3", "shaders/b.fp", -1), MaterialSourceKind.Shader, "a\nb\n");
			lf.Edit("a\r\nb\r\n");
			Assert.False(lf.HasOverlay);
			lf.Edit("a\r\nc\r\n");
			Assert.True(lf.HasOverlay);
		}

		[Fact]
		public void AReloadRebindsByIdentityAndTurnsAVanishedFileVirtual()
		{
			var store = new MaterialOverlayStore();
			var id = new MaterialSourceId("/res/mod.pk3", "shaders/a.fp", -1);
			var state = new MaterialEditState(store, id, MaterialSourceKind.Shader, "old");
			state.Edit("good");
			store.Get(id).PromoteCurrent();
			state.Edit("current");

			Assert.False(state.Rebind(_ => "new on disk"));
			Assert.Equal(id, state.Id);
			Assert.Equal("new on disk", state.LoadedText);

			Assert.True(state.Rebind(_ => null));
			Assert.Equal(MaterialSourceId.Virtual("shaders/a.fp"), state.Id);
			Assert.Null(state.LoadedText);
			Assert.Null(store.Get(id));
			MaterialOverlay moved = store.Get(state.Id);
			Assert.Equal(("current", "good"), (moved.Current, moved.LastGood));
			Assert.False(state.Rebind(_ => throw new InvalidOperationException("virtual files are not looked up")));
		}

		[Fact]
		public void AnErrorItemMatchesAnEditByItsReaderLocation()
		{
			var id = new MaterialSourceId("/res/mod.pk3/inner.wad", "GLDEFS", 2);
			var state = new MaterialEditState(new MaterialOverlayStore(), id, MaterialSourceKind.Gldefs, "x");
			var wad = Wad(("GLDEFS", "x"));
			Assert.True(state.Matches(id.Location, "gldefs", 2, _ => null));
			Assert.True(state.Matches(wad.Location.location, "GLDEFS", 2, _ => wad));
			Assert.False(state.Matches(wad.Location.location, "GLDEFS", 1, _ => wad));
			Assert.False(state.Matches("/elsewhere", "GLDEFS", 2, _ => wad));

			var created = new MaterialEditState(new MaterialOverlayStore(), MaterialSourceId.Virtual("GLDEFS"), MaterialSourceKind.Gldefs, null, "x");
			Assert.True(created.Matches(created.Id.Location, "GLDEFS", -1, _ => throw new InvalidOperationException("virtual files have no reader")));
			Assert.False(created.Matches("/elsewhere", "GLDEFS", -1, _ => null));
		}

		[Fact]
		public void NewMaterialsAndThePassthroughNoticeFollowTheDialect()
		{
			MaterialEditing.NewMaterial("textures/walls/my wall.png", MaterialTarget.Flat, UserShaderDialect.UZDoom, out string gldefs, out string path, out string shader);
			Assert.Equal("shaders/my_wall.fp", path);
			Assert.StartsWith("HardwareShader flat \"textures/walls/my wall.png\"", gldefs);
			Assert.Contains("Shader \"shaders/my_wall.fp\"", gldefs);
			Assert.Contains("SetupMaterial", shader);
			MaterialEditing.NewMaterial("WALL1", MaterialTarget.Sprite, UserShaderDialect.Zandronum, out gldefs, out path, out shader);
			Assert.StartsWith("HardwareShader sprite \"WALL1\"", gldefs);
			Assert.Contains("vec4 Process(vec4 color)", shader);

			const string gated = "vec4 Process(vec4 c)\n{\n#ifdef DOOMLIGHTFACTOR\n return c * 2.0;\n#else\n return c;\n#endif\n}";
			Assert.NotNull(MaterialEditing.PassthroughNotice(gated, UserShaderDialect.UZDoom));
			Assert.NotNull(MaterialEditing.PassthroughNotice(gated.Replace("#ifdef DOOMLIGHTFACTOR", "#if defined(DOOMLIGHTFACTOR)"), UserShaderDialect.UZDoom));
			Assert.Null(MaterialEditing.PassthroughNotice(gated, UserShaderDialect.Zandronum));
			Assert.Null(MaterialEditing.PassthroughNotice("// DOOMLIGHTFACTOR is Zandronum's\nvec4 Process(vec4 c) { return c; }", UserShaderDialect.UZDoom));
		}

		[Fact]
		public void AVirtualIncludeOfAMissingFileIsAParseError()
		{
			var store = new MaterialOverlayStore();
			Overlay(store, MaterialSourceId.Virtual("v.txt"), MaterialSourceKind.Gldefs, "#include \"nowhere.txt\"");
			GldefsParser parser = ParseGldefs(Data(store, Archive(("GLDEFS", ""))));
			Assert.True(parser.HasError);
			Assert.Contains("nowhere.txt", parser.ErrorDescription);
		}

		[Fact]
		public void TheShippedGlslConfigurationLoadsCleanWithNoScriptType()
		{
			string path = Path.Combine(Path.GetDirectoryName(typeof(General).Assembly.Location)!, "Scripting", "GLSL.cfg");
			var cfg = new Configuration(path, true);
			Assert.False(cfg.ErrorResult, cfg.ErrorDescription);
			var script = new ScriptConfiguration(cfg);
			Assert.Equal(0, map.Logger.ErrorsCount);
			Assert.Equal(ScriptType.UNKNOWN, script.ScriptType);
			Assert.Contains("ProcessMaterial", script.Keywords);
			Assert.Contains("#ifdef", script.Properties);
			Assert.Contains("vTexCoord", script.Constants);
		}

		[Fact]
		public void OtherTextLookupsIgnoreOverlays()
		{
			// MAPINFO includes go through ParseFromLocation, ACS includes through GetTextResourceData
			var reader = Archive(("inc.txt", "brightmap texture B { map \"original\" }"), ("acs/inc.acs", "original"));
			var store = new MaterialOverlayStore();
			Overlay(store, new MaterialSourceId(reader.Location.location, "inc.txt", -1), MaterialSourceKind.Gldefs, "brightmap texture B { map \"edited\" }");
			Overlay(store, new MaterialSourceId(reader.Location.location, "acs/inc.acs", -1), MaterialSourceKind.Shader, "edited");
			Overlay(store, MaterialSourceId.Virtual("acs/inc.acs"), MaterialSourceKind.Shader, "edited");
			DataManager data = Data(store, reader);
			Assert.Equal("original", Text(data.GetTextResourceData("acs/inc.acs")));
			var parser = new GldefsParser();
			Set(data, "currentreader", reader);
			Call(data, "ParseFromLocation", parser, "inc.txt", true);
			Assert.False(parser.HasError, parser.ErrorDescription);
			Assert.Equal("original", Assert.Single(parser.Materials).Brightmap);
		}

		[Fact]
		public void APreviewParseReadsCurrentForPreviewedFilesAndLastGoodForTheRest()
		{
			var reader = Archive(("GLDEFS", "#include \"inc.txt\"\nbrightmap texture A { map \"a\" }"), ("inc.txt", "brightmap texture B { map \"b\" }"));
			var store = new MaterialOverlayStore();
			var gldefs = new MaterialSourceId(reader.Location.location, "GLDEFS", -1);
			var inc = new MaterialSourceId(reader.Location.location, "inc.txt", -1);
			Overlay(store, gldefs, MaterialSourceKind.Gldefs, "#include \"inc.txt\"\nbrightmap texture A { map \"good\" }").SetCurrent("#include \"inc.txt\"\nbrightmap texture A { map \"current\" }");
			Overlay(store, inc, MaterialSourceKind.Gldefs, "brightmap texture B { map \"incgood\" }").SetCurrent("brightmap texture B { map \"inccurrent\" }");
			DataManager data = Data(store, reader);
			Assert.Equal(new[] { "incgood", "current" }, ParseGldefs(data, new[] { gldefs }).Materials.Select(m => m.Brightmap).ToArray());
			Assert.Equal(new[] { "incgood", "good" }, ParseGldefs(data).Materials.Select(m => m.Brightmap).ToArray());
			Assert.Equal(new[] { "inccurrent", "current" }, ParseGldefs(data, new[] { gldefs, inc }).Materials.Select(m => m.Brightmap).ToArray());
		}

		[Fact]
		public void AFailedParseNamesTheIncludeAndHoldsItsWarningsUntilReleased()
		{
			var reader = Archive(("GLDEFS", "material texture A { material x }\n#include \"inc.txt\""), ("inc.txt", "\nbrightmap texture B {"));
			DataManager data = Data(null, reader);
			Set(data, "enginefold", new EngineArchiveFold(General.ErrorLogger.Add));
			object parse = ParseResult(data);
			GldefsParser parser = Field<GldefsParser>(parse, "Parser");
			Assert.True(parser.HasError);
			Assert.Equal(new MaterialSourceId(reader.Location.location, "inc.txt", -1), parser.SourceId);
			Assert.Single(Field<List<ErrorItem>>(parse, "Warnings"));
			Assert.Equal(0, map.Logger.ErrorsCount);

			parse = ParseResult(Data(null, Archive(("GLDEFS", "material texture A { material x }"))));
			Set(data, "enginefold", new EngineArchiveFold(General.ErrorLogger.Add));
			Assert.False(Field<GldefsParser>(parse, "Parser").HasError);
			Call(data, "ReleaseGldefsMessages", parse);
			Call(data, "ReleaseGldefsMessages", parse);
			Assert.Equal(1, map.Logger.ErrorsCount);
		}

		[Fact]
		public void SlotsAreNeverHandedOutWhileLive()
		{
			var slots = new CodeImp.DoomBuilder.Rendering.MaterialSlotAllocator(100);
			int a = slots.Allocate(), b = slots.Allocate(), c = slots.Allocate();
			Assert.Equal(new[] { 100, 101, 102 }, new[] { a, b, c });
			slots.Release(b);
			Assert.Equal(101, slots.Allocate());
			Assert.Equal(103, slots.Allocate());
			Assert.Throws<InvalidOperationException>(() => slots.Release(200));
			foreach(int slot in slots.Live.ToList()) slots.Release(slot);
			Assert.Empty(slots.Live);
			Assert.Equal(100, slots.Allocate());
		}

		private sealed class FakeDevice : CodeImp.DoomBuilder.Rendering.IMaterialShaderDevice
		{
			internal readonly Dictionary<int, string> Declared = new Dictionary<int, string>();
			internal string Log;
			public void DeclareShader(CodeImp.DoomBuilder.Rendering.ShaderName index, string name, string vertexsource, string fragmentsource)
			{
				if(string.IsNullOrEmpty(fragmentsource)) Declared.Remove((int)index);
				else Declared[(int)index] = fragmentsource;
			}
			public bool TryCompileShader(CodeImp.DoomBuilder.Rendering.ShaderName index, out string error)
			{
				error = Declared[(int)index].Contains("XBROKENX") ? Log : string.Empty;
				return error.Length == 0;
			}
			internal int Unbinds;
			public void UnbindMaterialTextures() { Unbinds++; }
		}

		[Fact]
		public void AShaderPreviewSwapsInOnlyWhenItCompiles()
		{
			var reader = Archive(("shaders/a.fp", "vec4 Process(vec4 c) { return c; }"));
			var store = new MaterialOverlayStore();
			var id = new MaterialSourceId(reader.Location.location, "shaders/a.fp", -1);
			var virtualid = MaterialSourceId.Virtual("shaders/new.fp");
			DataManager data = Data(store, reader);
			var device = new FakeDevice { Log = "Error compiling fragment shader \"x\":\r\n1:3(7): error: broken\r\nError compiling fragment shader \"x\":\r\n1:3(7): error: broken\r\n" };
			Set(data, "materialdevice", device);
			var programs = new Dictionary<string, CodeImp.DoomBuilder.Rendering.UserShaderProgram>();
			var materials = new Dictionary<ImageData, GldefsMaterial>();
			Set(data, "materialprograms", programs); Set(data, "materials", materials);
			Set(data, "resolvedmaterials", new Dictionary<ImageData, ResolvedMaterial>()); Set(data, "resolvedwarpmaterials", new Dictionary<ImageData, ResolvedMaterial>());
			var material = new GldefsMaterial { Shader = "shaders/a.fp" };
			var missing = new GldefsMaterial { Shader = "shaders/new.fp" };
			materials[new TargetImage()] = material;
			materials[new TargetImage()] = missing;
			Call(data, "DeclareMaterialPrograms", false);
			string key = Assert.Single(programs.Where(p => p.Value != null)).Key;
			int original = (int)programs[key].Index;

			MaterialOverlay overlay = store.GetOrAdd(id, MaterialSourceKind.Shader);
			overlay.SetCurrent("vec4 Process(vec4 c) { return c * 2.0; }");
			var first = data.PreviewMaterials(new[] { id });
			Assert.True(first.Count == 0, string.Join("; ", first.Select(e => e.description)));
			Assert.NotEqual(original, (int)programs[key].Index);
			Assert.Equal(new[] { (int)programs[key].Index }, device.Declared.Keys.ToArray());
			Assert.Equal(overlay.Current, overlay.LastGood);

			int good = (int)programs[key].Index;
			overlay.SetCurrent("vec4 Process(vec4 c) {\n\n XBROKENX }");
			var errors = data.PreviewMaterials(new[] { id });
			Assert.Equal(new[] { ("error: broken", 2) }, errors.Select(e => (e.description, e.linenumber)).ToArray());
			Assert.Equal(good, (int)programs[key].Index);
			Assert.Equal(new[] { good }, device.Declared.Keys.ToArray());
			Assert.Equal("vec4 Process(vec4 c) { return c * 2.0; }", overlay.LastGood);

			// The material whose shader was missing gets a program from a virtual file, in a slot nobody holds
			string missingkey = programs.Single(p => p.Value == null).Key;
			store.GetOrAdd(virtualid, MaterialSourceKind.Shader).SetCurrent("vec4 Process(vec4 c) { return c; }");
			Assert.Empty(data.PreviewMaterials(new[] { virtualid }));
			Assert.NotNull(programs[missingkey]);
			Assert.Equal(2, device.Declared.Count);
			Assert.NotEqual(good, (int)programs[missingkey].Index);
		}

		[Fact]
		public void ADialectCheckCompilesUnderBothDialectsInScratchSlotsOnly()
		{
			var reader = Archive(("shaders/a.fp", "vec4 Process(vec4 c) { return c; }"));
			var id = new MaterialSourceId(reader.Location.location, "shaders/a.fp", -1);
			DataManager data = Data(new MaterialOverlayStore(), reader);
			var device = new FakeDevice { Log = "Error compiling fragment shader \"x\":\n1:3(7): error: broken\n" };
			Set(data, "materialdevice", device);
			Set(data, "materials", new Dictionary<ImageData, GldefsMaterial> { { new TargetImage(), new GldefsMaterial { Shader = "shaders/a.fp" } } });

			Assert.Empty(data.CheckShaderDialects(id, "vec4 Process(vec4 c) { return c * 2.0; }"));
			Assert.Empty(device.Declared);

			var errors = data.CheckShaderDialects(id, "vec4 Process(vec4 c) {\n\n XBROKENX }");
			Assert.Equal(new[] { ("UZDoom: error: broken", 2), ("Zandronum: error: broken", 2) }, errors.Select(e => (e.description, e.linenumber)).ToArray());
			foreach(var error in errors) Assert.Equal(id.ToString(), error.filename);
			Assert.Empty(device.Declared);
		}

		[Fact]
		public void MaterialTabsAreExplicitSaveAndNeverRestoredOnReopen()
		{
			T Tab<T>() where T : class
			{
				var tab = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
				// An uninitialized control's finalizer would dispose fields it never set
				GC.SuppressFinalize(tab);
				return tab;
			}
			var material = Tab<CodeImp.DoomBuilder.Controls.MaterialSourceDocumentTab>();
			var untitled = Tab<CodeImp.DoomBuilder.Controls.ScriptFileDocumentTab>();
			Set(untitled, "filepathname", "");
			var saved = Tab<CodeImp.DoomBuilder.Controls.ScriptFileDocumentTab>();
			Set(saved, "filepathname", Path.Combine(directory, "a.acs"));

			// ImplicitSave writes only tabs without explicit save, so a test or map save never writes a material file
			Assert.True(material.ExplicitSave);
			Assert.False(CodeImp.DoomBuilder.Controls.ScriptEditorPanel.ShouldPersist(material));
			Assert.False(CodeImp.DoomBuilder.Controls.ScriptEditorPanel.ShouldPersist(untitled));
			Assert.True(CodeImp.DoomBuilder.Controls.ScriptEditorPanel.ShouldPersist(saved));
			Assert.True(CodeImp.DoomBuilder.Controls.ScriptEditorPanel.ShouldPersist(Tab<CodeImp.DoomBuilder.Controls.ScriptLumpDocumentTab>()));
		}

		// Every null collection field gets an empty instance, as the constructor and Load would leave them
		private static void FillCollections(DataManager data)
		{
			foreach(FieldInfo field in typeof(DataManager).GetFields(Instance))
			{
				Type type = field.FieldType;
				if(field.GetValue(data) != null || !type.IsGenericType) continue;
				Type definition = type.GetGenericTypeDefinition();
				if(definition == typeof(Dictionary<,>) || definition == typeof(List<>) || definition == typeof(HashSet<>))
					field.SetValue(data, Activator.CreateInstance(type));
			}
		}

		private const string LightAndObject = "pointlight L1 { color 1 0 0 size 64 }\nobject Foo { frame TNT1A { light L1 } }\n";

		[Fact]
		public void AReloadCommitsOnlyAGoodParseAndThenReplacesEveryBindingAndSlot()
		{
			var device = new FakeDevice();
			var actors = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { { "Foo", 5 } };
			DataManager Loaded(string gldefs)
			{
				DataManager data = Data(null, Archive(("GLDEFS", gldefs)));
				FillCollections(data);
				Set(data, "enginefold", new EngineArchiveFold(General.ErrorLogger.Add));
				Set(data, "materialdevice", device);
				// The parser checks object classes through General.Map.Data
				Set(General.Map, "data", data);
				return data;
			}
			var programs = new Dictionary<string, CodeImp.DoomBuilder.Rendering.UserShaderProgram>();
			var materials = new Dictionary<ImageData, GldefsMaterial> { { new TargetImage(), new GldefsMaterial() } };
			var stale = (DynamicLightData)RuntimeHelpers.GetUninitializedObject(typeof(DynamicLightData));
			var entries = new Dictionary<int, DynamicLightData> { { 5, stale }, { 7, stale } };
			void Seed(DataManager data)
			{
				Set(data, "materialprograms", programs); Set(data, "materials", materials); Set(data, "gldefsentries", entries);
				for(int i = 0; i < 2; i++)
					Call(data, "DeclareMaterialProgram", "key" + i, new CodeImp.DoomBuilder.Rendering.UserShaderProgram { FragmentSource = "f" + i });
			}

			DataManager broken = Loaded(LightAndObject + "brightmap texture A {");
			Seed(broken);
			Call(broken, "LoadGldefs", actors);
			Assert.Equal(2, programs.Count);
			Assert.Single(materials);
			Assert.Equal(new[] { 5, 7 }, entries.Keys.OrderBy(k => k).ToArray());
			Assert.Equal(2, device.Declared.Count);
			Assert.Equal(0, device.Unbinds);

			device.Declared.Clear();
			DataManager good = Loaded(LightAndObject);
			Seed(good);
			Call(good, "LoadGldefs", actors);
			Assert.Empty(programs);
			Assert.Empty(materials);
			Assert.Empty(device.Declared);
			Assert.Equal(1, device.Unbinds);
			Assert.Empty(Field<CodeImp.DoomBuilder.Rendering.MaterialSlotAllocator>(good, "materialslots").Live);
			Assert.Equal(new[] { 5 }, entries.Keys.ToArray());
			Assert.NotSame(stale, entries[5]);
		}

		[Fact]
		public void ShaderLogsReadEachDriverFormOnce()
		{
			string log = "Error compiling fragment shader \"s\":\r\n"
				+ "1:12(5): error: `x' undeclared\r\n0:40(2): error: stand-in\r\n"
				+ "Error compiling fragment shader \"s\":\r\n1:12(5): error: `x' undeclared\r\n"
				+ "1(7) : error C1008: undefined variable \"y\"\nERROR: 1:3: 'z' : syntax error\nERROR: 2:9: 'w' : bad\n"
				+ "Error compiling shader \"s\":\r\nerror: linking with uncompiled shader\r\n";
			var diagnostics = CodeImp.DoomBuilder.Rendering.ShaderLogParser.Parse(log);
			Assert.Equal(new[]
			{
				(11, "error: `x' undeclared"),
				(-1, CodeImp.DoomBuilder.Rendering.ShaderLogParser.StandInPrefix + "error: stand-in"),
				(6, "error C1008: undefined variable \"y\""),
				(2, "error: 'z' : syntax error"),
				(-1, CodeImp.DoomBuilder.Rendering.ShaderLogParser.StandInPrefix + "error: 'w' : bad"),
				(-1, "error: linking with uncompiled shader"),
			}, diagnostics.Select(d => (d.Line, d.Message)).ToArray());
			Assert.Empty(CodeImp.DoomBuilder.Rendering.ShaderLogParser.Parse(""));
		}

		private sealed class TargetImage : ImageData
		{
			protected override LocalLoadResult LocalLoadImage() { throw new NotSupportedException(); }
		}
	}
}
