using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace Builder.Tests
{
	// A save writes the live map through a MapOutputView; it must equal the old write of a full copy
	[Collection("GeneralStatics")]
	public class SaveOutputViewTests : IDisposable
	{
		private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
		private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
		private static readonly string[] statics = { "thisasm", "scriptconfigs", "settings" };
		private readonly object[] previous = statics.Select(name => typeof(General).GetField(name, Static)!.GetValue(null)).ToArray();
		private readonly SndInfoParserTests.FakeMap fakemap = new SndInfoParserTests.FakeMap("doom");

		public SaveOutputViewTests()
		{
			typeof(General).GetField("thisasm", Static)!.SetValue(null, typeof(General).Assembly);
			typeof(General).GetField("scriptconfigs", Static)!.SetValue(null, new Dictionary<string, ScriptConfiguration>());
			typeof(General).GetField("settings", Static)!.SetValue(null, new ProgramConfiguration());
		}

		public void Dispose()
		{
			for(int i = 0; i < statics.Length; i++) typeof(General).GetField(statics[i], Static)!.SetValue(null, previous[i]);
			fakemap.Dispose();
		}

		private static void SetMap(string field, object? value) { typeof(MapManager).GetField(field, Instance)!.SetValue(General.Map, value); }

		private static GameConfiguration Load(string name)
		{
			string dir = Path.Combine(Path.GetDirectoryName(typeof(Configuration).Assembly.Location)!, "Configurations");
			var cfg = new Configuration(Path.Combine(dir, name), true);
			Assert.False(cfg.ErrorResult, name + ": " + cfg.ErrorDescription);
			return new GameConfiguration(cfg);
		}

		private static void UseConfig(string name, Type io)
		{
			SetMap("io", System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(io));
			SetMap("maploading", true);
			SetMap("config", Load(name));
			var info = (ConfigurationInfo)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ConfigurationInfo));
			GC.SuppressFinalize(info);
			info.LinedefColorPresets = new CodeImp.DoomBuilder.GZBuilder.Data.LinedefColorPreset[0];
			SetMap("configinfo", info);
		}

		// The two rooms plus a 3D start thing with flags, a plain thing, and a free one-sided line
		private static MapSet Fixture()
		{
			var (set, west, east, shared) = LightBakePackTests.Rooms(false);
			set.Linedefs.First().Front.SetTextureMid("STARTAN2");
			shared.Back.SetTextureLow("BROWN1");
			Thing start = set.CreateThing();
			typeof(Thing).GetField("type", Instance)!.SetValue(start, General.Map.Config.Start3DModeThingType);
			start.Move(new Vector3D(32, 32, 0));
			start.SetFlag("skill1", true);
			start.SetFlag("ambush", true);
			Thing plain = set.CreateThing();
			typeof(Thing).GetField("type", Instance)!.SetValue(plain, 3004);
			plain.Move(new Vector3D(64, 64, 0));
			plain.SetFlag("skill2", true);
			return set;
		}

		// The two-sided line: its two sides swap-remove the last two, which leaves the array out of walk order
		private static void DeleteMiddle(MapSet set) { set.Linedefs.ElementAt(3).Dispose(); }
		private static void Flip(MapSet set) { set.Linedefs.ElementAt(3).FlipSidedefs(); }
		private static void AddBack(MapSet set)
		{
			Linedef l = set.Linedefs.ElementAt(0);
			set.CreateSidedef(l, false, l.Front.Sector);
		}
		// A one-sided line flipped: back side only
		private static void BackOnly(MapSet set) { set.Linedefs.Last().FlipSidedefs(); }

		private static readonly (string name, Action<MapSet> edit)[] states =
		{
			("fresh", s => { }),
			("middle deleted", DeleteMiddle),
			("flipped", Flip),
			("back added", AddBack),
			("back only", BackOnly),
			("all", s => { DeleteMiddle(s); Flip(s); AddBack(s); BackOnly(s); }),
		};

		// The old path: CloneForOutput on the live set (copies are left undisposed: Sector.Dispose needs a loaded editor)
		private static MapSet CloneForOutput(MapSet set)
		{
			SetMap("map", set);
			try { return (MapSet)typeof(MapManager).GetMethod("CloneForOutput", Instance)!.Invoke(General.Map, null)!; }
			finally { SetMap("map", null); }
		}

		private static MapOutputView LiveView(MapSet set)
		{
			var start = set.Things.Where(t => t.Type == General.Map.Config.Start3DModeThingType).ToList();
			return new MapOutputView(set.SidedefsInWriteOrder(), start);
		}

		private static string Udmf(Action<UniversalStreamWriter, Stream> write)
		{
			var stream = new MemoryStream();
			write(new UniversalStreamWriter(), stream);
			return Encoding.GetEncoding(28591).GetString(stream.ToArray());
		}

		[Fact]
		public void WriteOrderIsTheCloneOrderInEveryEditState()
		{
			UseConfig("Zandronum_DoomUDMF.cfg", typeof(UniversalMapSetIO));
			foreach(var (name, edit) in states)
			{
				MapSet set = Fixture();
				edit(set);
				List<Sidedef> order = set.SidedefsInWriteOrder();
				MapSet copy = set.Clone();
				Assert.True(order.Count == copy.Sidedefs.Count, name + ": count");
				int i = 0;
				foreach(Sidedef c in copy.Sidedefs)
				{
					Assert.True(order[i].Line.Index == c.Line.Index && order[i].IsFront == c.IsFront, name + ": side " + i);
					i++;
				}
			}
		}

		[Fact]
		public void DisposingAMiddleLineLeavesTheLiveArrayOutOfWalkOrder()
		{
			// Guards the fixture: without this, the order cases would pass with array-order writers
			UseConfig("Zandronum_DoomUDMF.cfg", typeof(UniversalMapSetIO));
			MapSet set = Fixture();
			DeleteMiddle(set);
			Assert.NotEqual(set.Sidedefs.ToList(), set.SidedefsInWriteOrder());
		}

		[Fact]
		public void UdmfViewWriteOfTheLiveSetEqualsTheOldCopyWrite()
		{
			UseConfig("Zandronum_DoomUDMF.cfg", typeof(UniversalMapSetIO));
			foreach(var (name, edit) in states)
			{
				MapSet set = Fixture();
				edit(set);
				MapSet copy = CloneForOutput(set);
				string expected = Udmf((w, s) => w.Write(copy, s, "zandronum"));
				string actual = Udmf((w, s) => w.Write(set, LiveView(set), s, "zandronum"));
				Assert.Equal(expected, actual);
				Assert.Contains("skill1", Udmf((w, s) => w.Write(set, s, "zandronum")));
			}
		}

		[Fact]
		public void TheViewWriteLeavesTheLiveSetAlone()
		{
			UseConfig("Zandronum_DoomUDMF.cfg", typeof(UniversalMapSetIO));
			MapSet set = Fixture();
			DeleteMiddle(set);
			List<Sidedef> before = set.Sidedefs.ToList();
			Thing start = set.Things.First();
			Udmf((w, s) => w.Write(set, LiveView(set), s, "zandronum"));
			Assert.Equal(before, set.Sidedefs.ToList());
			Assert.True(start.IsFlagSet("skill1") && start.IsFlagSet("ambush"));
		}

		[Fact]
		public void ACompressedCopyIsWrittenInItsArrayOrder()
		{
			UseConfig("Zandronum_DoomUDMF.cfg", typeof(UniversalMapSetIO));
			MapSet set = Fixture();
			MapSet copy = CloneForOutput(set);
			int before = copy.Sidedefs.Count;
			copy.CompressSidedefs();
			Assert.True(copy.Sidedefs.Count < before, "the fixture has duplicate sides");
			string expected = Udmf((w, s) => w.Write(copy, s, "zandronum"));
			string actual = Udmf((w, s) => w.Write(copy, new MapOutputView(copy.Sidedefs.ToList(), null), s, "zandronum"));
			Assert.Equal(expected, actual);
			// Walk order repeats the shared sides, so it can never stand in for the array here
			Assert.ThrowsAny<ArgumentException>(() => Udmf((w, s) => w.Write(copy, new MapOutputView(copy.SidedefsInWriteOrder(), null), s, "zandronum")));
		}

		[Fact]
		public void ComputeRawFlagsMatchesWhatUpdateRawFlagsStoresAndStoresNothing()
		{
			UseConfig("Zandronum_DoomHexen.cfg", typeof(HexenMapSetIO));
			var (set, west, east, shared) = LightBakePackTests.Rooms(false);
			Thing t = set.CreateThing();
			typeof(Thing).GetField("rawflags", Instance)!.SetValue(t, (ushort)0x8000);
			t.SetFlag("1", true);
			t.SetFlag("4", false);
			t.SetFlag("8", true);
			typeof(Linedef).GetField("rawflags", Instance)!.SetValue(shared, (ushort)0x8000);
			shared.SetFlag("1", true);
			shared.Activate = General.Map.Config.LinedefActivates.Last(a => a.Index > 0).Index;

			ushort thing = t.ComputeRawFlags(false), cleared = t.ComputeRawFlags(true), line = shared.ComputeRawFlags();
			Assert.Equal((ushort)0x8000, t.RawFlags);
			Assert.Equal((ushort)0x8000, shared.RawFlags);
			Assert.Equal((ushort)(0x8000 | 1 | 8), thing);
			Assert.Equal((ushort)0x8000, cleared);
			Assert.True((line & shared.Activate) == shared.Activate && (line & 0x8001) == 0x8001, "line " + line);

			t.UpdateRawFlagsFromFlags();
			shared.UpdateRawFlagsFromFlags();
			Assert.Equal(thing, t.RawFlags);
			Assert.Equal(line, shared.RawFlags);
			foreach(string k in t.Flags.Keys.ToList()) t.Flags[k] = false;
			t.UpdateRawFlagsFromFlags();
			Assert.Equal(cleared, t.RawFlags);
		}

		[Fact]
		public void OutputPreservesLiteralSyntaxAcrossCultures()
		{
			var parser = new UniversalParser();
			Assert.True(parser.InputConfiguration(new[] { "big = 4294967296;" }));
			Assert.True(parser.Root[0].Value is long);
			var block = new UniversalCollection { Comment = "3" };
			block.Add("sideback", -1);
			block.Add("f", -1.25f);
			block.Add("f", -1.25);
			block.Add("flag", false);
			block.Add("text", "a\"b\\c");
			block.Add("empty", new UniversalCollection());
			parser.Root.Add("extra", block);
			var previous = CultureInfo.CurrentCulture;
			try
			{
				var culture = new CultureInfo("fr-FR");
				culture.NumberFormat.NegativeSign = "~";
				CultureInfo.CurrentCulture = culture;
				Assert.Equal("big = 4294967296;\r\n\r\nextra\t// 3\r\n{\r\n\tsideback = -1;\r\n" +
					"\tf = -1.250;\r\n\tf = -1.25;\r\n\tflag = false;\r\n\ttext = \"a\\\"b\\\\c\";\r\n" +
					"\t\r\n\tempty\r\n\t{\r\n\t}\r\n}\r\n", parser.OutputConfiguration());
				Assert.Equal("big=4294967296;|extra// 3|{|sideback=-1;|f=-1.250;|f=-1.25;|flag=false;|" +
					"text=\"a\\\"b\\\\c\";|empty|{|}|}|", parser.OutputConfiguration("|", false));
			}
			finally { CultureInfo.CurrentCulture = previous; }
		}

		[Fact]
		public void OutputConfigurationEqualsTheOldPerCollectionBuilder()
		{
			var parser = new UniversalParser();
			parser.Root.Add("namespace", "zandronum");
			parser.Root.Add("flag", true);
			parser.Root.Add("off", false);
			var outer = new UniversalCollection { Comment = "7" };
			outer.Add("x", 1.5);
			outer.Add("f", 2.25f);
			outer.Add("n", 42);
			outer.Add("s", "a \"quoted\" \\ name");
			var inner = new UniversalCollection { Comment = "" };
			inner.Add("deep", -3);
			inner.Add("innermost", new UniversalCollection());
			outer.Add("inner", inner);
			outer.Add("empty", new UniversalCollection { Comment = "e" });
			parser.Root.Add("thing", outer);
			parser.Root.Add("vertex", new UniversalCollection());

			foreach(bool ws in new[] { true, false })
				foreach(string nl in new[] { "\r\n", "\n" })
					Assert.Equal(OldOutput(parser.Root, 0, nl, ws), parser.OutputConfiguration(nl, ws));
			Assert.Equal(OldOutput(parser.Root, 0, "\r\n", true), parser.OutputConfiguration());
			Assert.Equal(OldOutput(parser.Root, 0, "\n", true), parser.OutputConfiguration("\n"));
		}

		// The implementation before the shared builder, kept as the reference
		private static string OldOutput(UniversalCollection cs, int level, string newline, bool whitespace)
		{
			MethodInfo escaped = typeof(UniversalParser).GetMethod("EscapedString", Static)!;
			string leveltabs = "";
			string spacing = "";
			StringBuilder db = new StringBuilder("");
			if(cs.Count > 0)
			{
				if(whitespace)
				{
					for(int i = 0; i < level; i++) leveltabs += "\t";
					spacing = " ";
				}
				for(int i = 0; i < cs.Count; i++)
				{
					if(cs[i].Value is UniversalCollection)
					{
						UniversalCollection c = (UniversalCollection)cs[i].Value;
						if(whitespace) { db.Append(leveltabs); db.Append(newline); }
						db.Append(leveltabs); db.Append(cs[i].Key);
						if(!string.IsNullOrEmpty(c.Comment))
						{
							if(whitespace) db.Append("\t");
							db.Append("// " + c.Comment);
						}
						db.Append(newline);
						db.Append(leveltabs); db.Append("{"); db.Append(newline);
						db.Append(OldOutput(c, level + 1, newline, whitespace));
						db.Append(leveltabs); db.Append("}"); db.Append(newline);
					}
					else if(cs[i].Value is bool)
					{
						db.Append(leveltabs); db.Append(cs[i].Key); db.Append(spacing); db.Append("="); db.Append(spacing);
						db.Append((bool)cs[i].Value ? "true;" : "false;"); db.Append(newline);
					}
					else if(cs[i].Value is float)
					{
						float f = (float)cs[i].Value;
						db.Append(leveltabs); db.Append(cs[i].Key); db.Append(spacing); db.Append("=");
						db.Append(spacing); db.Append(f.ToString("0.000", CultureInfo.InvariantCulture)); db.Append(";"); db.Append(newline);
					}
					else if(cs[i].Value is double)
					{
						double d = (double)cs[i].Value;
						db.Append(leveltabs); db.Append(cs[i].Key); db.Append(spacing); db.Append("=");
						db.Append(spacing); db.Append(d.ToString("0.0##############", CultureInfo.InvariantCulture)); db.Append(";"); db.Append(newline);
					}
					else if(cs[i].Value.GetType().IsPrimitive)
					{
						db.Append(leveltabs); db.Append(cs[i].Key); db.Append(spacing); db.Append("=");
						db.Append(spacing); db.Append(String.Format(CultureInfo.InvariantCulture, "{0}", cs[i].Value)); db.Append(";"); db.Append(newline);
					}
					else
					{
						db.Append(leveltabs); db.Append(cs[i].Key); db.Append(spacing); db.Append("=");
						db.Append(spacing); db.Append("\""); db.Append((string)escaped.Invoke(null, new object[] { cs[i].Value.ToString()! })!); db.Append("\";"); db.Append(newline);
					}
				}
			}
			return db.ToString();
		}
	}
}
