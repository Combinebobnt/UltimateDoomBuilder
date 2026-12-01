using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.GZBuilder.Data;
using CodeImp.DoomBuilder.IO;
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
		private static object Call(DataManager target, string name, params object[] args) => typeof(DataManager).GetMethod(name, Instance)!.Invoke(target, args);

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

		private static GldefsParser ParseGldefs(DataManager data)
		{
			var parser = new GldefsParser();
			parser.OnInclude = (GldefsParser.IncludeDelegate)Delegate.CreateDelegate(typeof(GldefsParser.IncludeDelegate), data,
				typeof(DataManager).GetMethod("ParseGldefsInclude", Instance)!);
			Call(data, "ParseGldefsSources", parser);
			return parser;
		}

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
	}
}
