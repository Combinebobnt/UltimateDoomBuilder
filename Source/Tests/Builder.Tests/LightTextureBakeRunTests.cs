using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Compilers;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Map.Conversion;
using CodeImp.DoomBuilder.Types;
using System.Reflection;
using System.Text;

namespace Builder.Tests
{
	[Collection("GeneralStatics")]
	public class LightTextureBakeRunTests : IDisposable
	{
		private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
		private static readonly string[] statics = { "thisasm", "scriptconfigs", "settings" };
		private readonly object[] previous = statics.Select(name => typeof(General).GetField(name, Static)!.GetValue(null)).ToArray();
		private readonly SndInfoParserTests.FakeMap fakemap = new SndInfoParserTests.FakeMap("doom");
		private readonly string directory = Path.Combine(Path.GetTempPath(), "udb-lighttexturebake-" + Guid.NewGuid().ToString("N"));

		public LightTextureBakeRunTests()
		{
			Directory.CreateDirectory(directory);
			// GameConfiguration's constructor reads these, as in MaterialOverlayTests
			typeof(General).GetField("thisasm", Static)!.SetValue(null, typeof(General).Assembly);
			typeof(General).GetField("scriptconfigs", Static)!.SetValue(null, new Dictionary<string, ScriptConfiguration>());
			typeof(General).GetField("settings", Static)!.SetValue(null, new ProgramConfiguration());
		}

		public void Dispose()
		{
			for(int i = 0; i < statics.Length; i++) typeof(General).GetField(statics[i], Static)!.SetValue(null, previous[i]);
			fakemap.Dispose();
			Directory.Delete(directory, true);
		}

		private static GameConfiguration Load(string name)
		{
			string dir = Path.Combine(Path.GetDirectoryName(typeof(Configuration).Assembly.Location)!, "Configurations");
			var cfg = new Configuration(Path.Combine(dir, name), true);
			Assert.False(cfg.ErrorResult, name + ": " + cfg.ErrorDescription);
			return new GameConfiguration(cfg);
		}

		[Fact]
		public void EachPurposeIsGatedByItsOwnConfigKeyAndFormat()
		{
			const LightmapBakePurpose L = LightmapBakePurpose.Lightmap, T = LightmapBakePurpose.Textures;
			const MapFormat U = MapFormat.Udmf, H = MapFormat.Hexen, D = MapFormat.Doom;
			const string notwin = "no UDMF configuration for this game to bake it as";
			// purpose, lightmapbaking, lighttexturebaking, format, conversion failure, refusal start (null: available)
			var cases = new (LightmapBakePurpose purpose, bool lm, bool lt, MapFormat format, string? conversion, string? refusal)[]
			{
				(L, true, false, U, null, null),
				(L, true, false, H, null, "UZDoom doesn't apply a Doom- or Hexen-format map's LIGHTMAP"),
				(L, true, false, D, null, "UZDoom doesn't apply a Doom- or Hexen-format map's LIGHTMAP"),
				(L, false, true, U, null, "The game configuration does not support lightmap baking"),
				(L, false, true, H, null, "The game configuration does not support lightmap baking"),
				(T, false, true, U, null, null),
				(T, false, true, U, notwin, null),
				(T, false, true, H, null, null),
				(T, false, true, H, notwin, "The map can't be baked as UDMF: " + notwin + "."),				(T, false, true, D, null, "Doom-format light things have no colour or radius"),
				(T, true, false, U, null, "This engine reads baked lightmaps"),
				(T, false, false, U, null, "The game configuration does not support baking light into textures"),
				(T, false, false, H, null, "The game configuration does not support baking light into textures"),
				(T, false, false, D, null, "The game configuration does not support baking light into textures"),
				(L, false, false, U, null, "The game configuration does not support lightmap baking"),
			};
			var failures = new List<string>();
			foreach(var c in cases)
			{
				string? got = MapManager.BakeUnavailable(c.purpose, c.lm, c.lt, c.format, c.conversion!);
				bool ok = c.refusal == null ? got == null : got != null && got.StartsWith(c.refusal);
				if(!ok) failures.Add(c.purpose + " lm=" + c.lm + " lt=" + c.lt + " " + c.format + " conversion=" + c.conversion + ": " + (got ?? "available"));
			}
			Assert.Empty(failures);
			// A reason ending in a full stop doesn't double it
			Assert.Equal("The map can't be baked as UDMF: the converter failed.", MapManager.BakeUnavailable(T, false, true, H, "the converter failed."));
		}

		// The open map's format comes from its IO, and a Hexen-format Textures bake asks the twin lookup
		[Fact]
		public void TheMapsGateReadsItsFormatAndTheTwinLookup()
		{
			SetMap("config", Load("Zandronum_DoomHexen.cfg"));
			var info = (ConfigurationInfo)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ConfigurationInfo));
			GC.SuppressFinalize(info);
			SetMap("configinfo", info);
			// A cached lookup that found no twin
			SetMap("bakeconversionfor", info);
			SetMap("bakeconversion", null);
			SetMap("bakeconversionerror", "no UDMF configuration for this game to bake it as");
			SetMap("io", System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(HexenMapSetIO)));
			Assert.Equal("The map can't be baked as UDMF: no UDMF configuration for this game to bake it as.",
				General.Map.LightmapBakeUnavailable(LightmapBakePurpose.Textures));
			Assert.StartsWith("The game configuration does not support lightmap baking", General.Map.LightmapBakeUnavailable(LightmapBakePurpose.Lightmap));
			SetMap("bakeconversionerror", null);
			Assert.Null(General.Map.LightmapBakeUnavailable(LightmapBakePurpose.Textures));
			SetMap("io", System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(DoomMapSetIO)));
			Assert.StartsWith("Doom-format light things", General.Map.LightmapBakeUnavailable(LightmapBakePurpose.Textures));
			SetMap("io", System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(UniversalMapSetIO)));
			SetMap("bakeconversionerror", "unused");
			Assert.Null(General.Map.LightmapBakeUnavailable(LightmapBakePurpose.Textures));
		}

		[Theory]
		[InlineData("Zandronum_DoomUDMF.cfg", false, true)]
		[InlineData("Zandronum_HereticUDMF.cfg", false, true)]
		[InlineData("Zandronum_HexenUDMF.cfg", false, true)]
		[InlineData("Zandronum_StrifeUDMF.cfg", false, true)]
		[InlineData("Zandronum_DoomHexen.cfg", false, true)]
		[InlineData("Zandronum_HereticHexen.cfg", false, true)]
		[InlineData("Zandronum_HexenHexen.cfg", false, true)]
		[InlineData("Zandronum_StrifeHexen.cfg", false, true)]
		[InlineData("Zandronum_DoomDoom.cfg", false, false)]
		[InlineData("UZDoom_DoomUDMF.cfg", true, false)]
		[InlineData("GZDoom_DoomUDMF.cfg", false, false)]
		public void ConfigsDeclareWhichBakeTheirEngineUses(string name, bool lightmap, bool textures)
		{
			GameConfiguration config = Load(name);
			Assert.Equal(lightmap, config.LightmapBaking);
			Assert.Equal(textures, config.LightTextureBaking);
			// Unused-things exempts sources only where they are bake sources, and flags them (unless skill-less) elsewhere
			foreach(int type in new[] { 9876, 9881, 9890 })
				Assert.Equal(textures, LightBakeSources.IsSource(config, type));
			Assert.False(LightBakeSources.IsSource(config, 9800));
			if(textures && name.EndsWith("UDMF.cfg"))
			{
				// ZDRay reads the zdoom namespace: specials, 3D floors and slopes
				Assert.Equal("zdoom", config.EngineName);
				Assert.Contains("skill1", LightBakeSources.SkillFlags(config));
				Assert.Contains("skill5", LightBakeSources.SkillFlags(config));
			}
			else if(textures)
			{
				// Hexen format: the bake input is the UDMF twin's; skill flags are the Hexen thing flag bits
				Assert.Contains("1", LightBakeSources.SkillFlags(config));
				Assert.Contains("4", LightBakeSources.SkillFlags(config));
			}
		}

		[Fact]
		public void ASourceSpawnsOnlyWithASkillFlag()
		{
			string[] skills = { "skill1", "skill2", "skill3", "skill4", "skill5" };
			Assert.Empty(LightBakeSources.SkillFlagsSet(new Dictionary<string, bool> { { "skill1", false }, { "single", true }, { "dm", true } }, skills));
			Assert.Equal(new[] { "skill2", "skill4" }, LightBakeSources.SkillFlagsSet(new Dictionary<string, bool> { { "skill4", true }, { "skill2", true }, { "coop", true } }, skills));
			Assert.False(LightBakeSources.IsSource(null!, 9876));
		}

		[Fact]
		public void ATexturesBakeIsNeverFinishedAsTheMapsLightmap()
		{
			string input = Path.Combine(directory, "in.wad"), output = Path.Combine(directory, "out.wad");
			File.WriteAllBytes(input, new byte[] { 1 });
			using(var job = new LightmapBakeJob(LightmapBakePurpose.Textures, input, output, "fp"))
			{
				string message;
				Assert.Throws<InvalidOperationException>(() => General.Map.FinishLightmapBake(job, 0, out message));
			}
			using(var job = new LightmapBakeJob(LightmapBakePurpose.Lightmap, input, output, "fp"))
			{
				Assert.Throws<InvalidOperationException>(() =>
				{
					CodeImp.DoomBuilder.Map.LightmapPreview preview;
					string bakeid, message;
					General.Map.FinishLightTextureBake(job, 0, out preview, out bakeid, out message);
				});
			}
		}

		private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;

		private static void SetMap(string field, object? value) { typeof(MapManager).GetField(field, Instance)!.SetValue(General.Map, value); }

		// MapSet's create methods read the format's limits, as in MapReferenceIndexTests.FakeMap
		private static void UdmfMap()
		{
			SetMap("io", System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(UniversalMapSetIO)));
			SetMap("maploading", true);
		}

		[Fact]
		public void ChecksExemptAndListSourcesOnlyInLightTextureConfigs()
		{
			UdmfMap();
			MapSet set = new MapSet();
			Func<int, string[], Thing> add = (type, flags) =>
			{
				Thing t = set.CreateThing();
				typeof(Thing).GetField("type", Instance)!.SetValue(t, type);
				foreach(string f in flags) t.SetFlag(f, true);
				return t;
			};
			Thing bare = add(9876, new string[0]), spawning = add(9890, new[] { "skill2", "single" }), plain = add(3004, new string[0]);
			foreach(var (name, textures) in new[] { ("Zandronum_DoomUDMF.cfg", true), ("UZDoom_DoomUDMF.cfg", false) })
			{
				SetMap("config", Load(name));
				ICollection<string> skills = LightBakeSources.SkillFlags(General.Map.Config);
				Assert.True(textures == (CodeImp.DoomBuilder.BuilderModes.CheckUnusedThings.MissingFlags(bare) == null), name);
				Assert.NotNull(CodeImp.DoomBuilder.BuilderModes.CheckUnusedThings.MissingFlags(plain));
				Assert.Null(CodeImp.DoomBuilder.BuilderModes.CheckLightBakeSources.SpawningFlags(bare, skills));
				Assert.Null(CodeImp.DoomBuilder.BuilderModes.CheckLightBakeSources.SpawningFlags(plain, skills));
				Assert.Equal(textures ? new[] { "skill2" } : null, CodeImp.DoomBuilder.BuilderModes.CheckLightBakeSources.SpawningFlags(spawning, skills)?.ToArray());
			}

			// The fix clears skill flags and keeps the rest
			SetMap("config", Load("Zandronum_DoomUDMF.cfg"));
			CodeImp.DoomBuilder.BuilderModes.ResultLightBakeSourceSpawns.ClearSkillFlags(spawning);
			Assert.False(spawning.IsFlagSet("skill2"));
			Assert.True(spawning.IsFlagSet("single"));
			Assert.Null(CodeImp.DoomBuilder.BuilderModes.CheckLightBakeSources.SpawningFlags(spawning, LightBakeSources.SkillFlags(General.Map.Config)));
		}

		private static void SetField(object o, string field, object value) { MapReferenceIndexTests.SetField(o, field, value); }

		private static void Field(MapElement e, string key, UniversalType type, object value) { e.Fields[key] = new UniValue(type, value); }

		// Two rooms, a point light, a spotlight, a ZDRayInfo, a plain thing and a light on the rooms' shared vertex;
		// reversed builds everything in the other order
		private static (MapSet set, Sector west, Sector east, Thing point, Thing spot, Thing info, Thing plain) LitRooms(bool reversed)
		{
			var (set, west, east, shared) = LightBakePackTests.Rooms(reversed);
			foreach(Sector s in set.Sectors) s.UpdateBBox();
			Func<int, Vector3D, Thing> add = (type, pos) =>
			{
				Thing t = set.CreateThing();
				SetField(t, "type", type);
				t.Move(pos);
				t.SetFlag("skill1", true);
				return t;
			};
			var made = new Dictionary<int, Thing>();
			var specs = new List<(int type, Vector3D pos)> { (9876, new Vector3D(64.5, 64, 8)), (-9876, new Vector3D(128, 0, 0)),(9881, new Vector3D(200, 64, 0)), (9890, new Vector3D(10, 10, 0)), (3004, new Vector3D(30, 30, 0)) };
			if(reversed) specs.Reverse();
			foreach(var (type, pos) in specs) made[type] = add(Math.Abs(type), pos);
			made[9876].Args[0] = 128;
			Field(made[9876], "lm_falloff", UniversalType.Float, 1.5);
			return (set, west, east, made[9876], made[9881], made[9890], made[3004]);
		}

		[Fact]
		public void AStockBakeNamesEachThingTheMapUsesThatItIgnores()
		{
			UdmfMap();
			var (set, west, east, point, spot, info, plain) = LitRooms(false);
			LightmapBakerFeatures fork = LightmapBakerFeatures.Parse("zdray-features 1\nsunintensity\nbounce\nao\nsurfacelights\nemissive-table\nskylight\nsoftshadow\nfalloff\n");
			LightmapLighting lighting = LightmapLighting.Read(null, 0, 0);
			bool cpuonly = true;
			Func<LightmapBakerFeatures, int, string> line = (f, emissive) => LightmapBakeCompat.Line(LightmapBakeCompat.Ignored(f, lighting, set, emissive, cpuonly));

			// Defaults: ambient occlusion is on, and LitRooms' falloff of 1.5 is no mode the baker takes
			Assert.Equal("This baker ignores on this map: ambient occlusion.", line(LightmapBakerFeatures.None, 0));
			Assert.Null(line(fork, 4));

			// Stock ZDRay's GPU tracer always bakes ambient occlusion, its CPU tracer never does
			cpuonly = false;
			Assert.Equal("This baker ignores on this map: ambient occlusion unless it traces on the GPU.", line(LightmapBakerFeatures.None, 0));
			lighting["ao"] = false;
			Assert.Equal("This baker ignores on this map: ambient occlusion turned off, if it traces on the GPU.", line(LightmapBakerFeatures.None, 0));
			Assert.Null(line(fork, 0));
			cpuonly = true;
			Assert.Null(line(LightmapBakerFeatures.None, 0));

			lighting["sunintensity"] = 2.0;
			lighting["bounce"] = 2;
			lighting["skyintensity"] = 0.5;
			Sidedef wall = west.Sidedefs.First();
			Field(wall, "lm_lightdistance", UniversalType.Float, 128.0);
			Field(west, "lm_lightdistancefloor", UniversalType.Float, 64.0);
			Field(west, "lm_lightcolorfloor", UniversalType.Integer, 0xff0000);
			// Dark, zeroed or without a distance: the baker makes no emitter of these
			Field(east, "lm_lightdistanceceiling", UniversalType.Float, 64.0);
			Field(east, "lm_lightintensityceiling", UniversalType.Float, 0.0);
			Field(east, "lm_lightcolorfloor", UniversalType.Integer, 0xffffff);
			Field(east.Sidedefs.First(), "lm_lightdistance", UniversalType.Float, 64.0);
			Field(east.Sidedefs.First(), "lm_lightcolor", UniversalType.String, "#ff0000");
			Field(point, "lm_falloff", UniversalType.Integer, 2);
			Field(point, "light_softshadowradius", UniversalType.Float, 4.0);
			Field(spot, "light_softshadowradius", UniversalType.Float, 0.0);
			Field(plain, "lm_falloff", UniversalType.Integer, 2);
			Assert.Equal("This baker ignores on this map: the sun intensity, light bounces, sky light, 2 surface lights, 1 soft-shadow light, "
				+ "1 light with a falloff mode, EMITDEFS (4 entries used).", line(LightmapBakerFeatures.None, 4));
			Assert.Null(line(fork, 4));

			// Each feature a build has takes its own phrase off the line
			Assert.Equal("This baker ignores on this map: the sun intensity, light bounces, 2 surface lights, 1 soft-shadow light, EMITDEFS (1 entry used).",
				line(LightmapBakerFeatures.Parse("zdray-features 1\nskylight\nfalloff\n"), 1));

			lighting["sun"] = false;
			Assert.StartsWith("This baker ignores on this map: the sun turned off, light bounces", line(LightmapBakerFeatures.None, 0));
		}

		[Fact]
		public void TheLightSourceHashFollowsWhatTheBakerReads()
		{
			UdmfMap();
			var (set, west, east, point, spot, info, plain) = LitRooms(false);
			Sidedef wall = west.Sidedefs.First();
			string emissive = null!;
			Func<string> hash = () => LightBakeSourceHash.Compute(set, emissive);
			string baseline = hash();
			Assert.True(baseline.Length == 16 && baseline.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')), baseline);
			Assert.Equal(baseline, LightBakeSourceHash.Compute(LitRooms(true).set, null!));

			// Each change the baker sees changes the hash, and undoing it brings the hash back
			var changes = new (string what, Action change, Action undo)[]
			{
				("point moved a unit", () => point.Move(new Vector3D(65.5, 64, 8)), () => point.Move(new Vector3D(64.5, 64, 8))),
				("point raised", () => point.Move(new Vector3D(64.5, 64, 9)), () => point.Move(new Vector3D(64.5, 64, 8))),
				("arg0", () => point.Args[0] = 255, () => point.Args[0] = 128),
				("alpha", () => Field(point, "alpha", UniversalType.Float, 0.5), () => point.Fields.Remove("alpha")),
				("lm_falloff", () => Field(point, "lm_falloff", UniversalType.Float, 2.5), () => Field(point, "lm_falloff", UniversalType.Float, 1.5)),
				("floor under the light", () => SetField(west, "floorheight", 8), () => SetField(west, "floorheight", 0)),
				("spot turned", () => SetField(spot, "angledoom", 90), () => SetField(spot, "angledoom", 0)),
				("spot pitched", () => SetField(spot, "pitch", 20), () => SetField(spot, "pitch", 0)),
				("info pitched", () => SetField(info, "pitch", 30), () => SetField(info, "pitch", 0)),
				("info lm key", () => Field(info, "lm_sampledistance", UniversalType.Integer, 8), () => info.Fields.Remove("lm_sampledistance")),
				("soft shadow", () => Field(point, "light_softshadowradius", UniversalType.Float, 4.0), () => point.Fields.Remove("light_softshadowradius")),
				("spot arg0str", () => Field(spot, "arg0str", UniversalType.String, "ff0000"), () => spot.Fields.Remove("arg0str")),
				("far floor under a light on a shared vertex", () => SetField(east, "floorheight", 24), () => SetField(east, "floorheight", 16)),
				("surface light", () => Field(wall, "lm_lightintensity", UniversalType.Float, 2.0), () => wall.Fields.Remove("lm_lightintensity")),
				("sector light", () => Field(west, "lm_lightcolorfloor", UniversalType.Integer, 0xff0000), () => west.Fields.Remove("lm_lightcolorfloor")),
				("emissive table", () => emissive = "digest", () => emissive = null!),
			};
			foreach(var (what, change, undo) in changes)
			{
				change();
				Assert.True(hash() != baseline, what + " didn't change the hash");
				undo();
				Assert.True(hash() == baseline, what + " undone didn't restore the hash");
			}

			// What the baker ignores leaves it alone
			var ignored = new (string what, Action change)[]
			{
				("skill flag cleared", () => point.SetFlag("skill1", false)),
				("plain thing moved", () => plain.Move(new Vector3D(90, 90, 0))),
				("plain thing added", () => { Thing t = set.CreateThing(); SetField(t, "type", 2001); t.Move(new Vector3D(20, 20, 0)); }),
				("info moved", () => info.Move(new Vector3D(100, 100, 0))),
				("point turned", () => SetField(point, "angledoom", 45)),
				("point pitched", () => SetField(point, "pitch", 10)),
				("fraction under a unit", () => point.Move(new Vector3D(64.9, 64.2, 8.4))),
				("a hair under the unit, which 16.16 rounds up", () => point.Move(new Vector3D(63.99999999999999, 64, 8))),
				("comment", () => Field(point, "comment", UniversalType.String, "lamp")),
				("user field", () => Field(spot, "user_note", UniversalType.Integer, 3)),
				("falloff 2 as int", () => Field(point, "lm_falloff", UniversalType.Integer, 2)),
				("sector found", () => { point.DetermineSector(); spot.DetermineSector(); }),
			};
			Field(point, "lm_falloff", UniversalType.Float, 2.0);
			baseline = hash();
			foreach(var (what, change) in ignored)
			{
				change();
				Assert.True(hash() == baseline, what + " changed the hash");
			}
		}

		[Fact]
		public void TheLightSourceHashSurvivesASaveAndReload()
		{
			UdmfMap();
			SetMap("config", Load("Zandronum_DoomUDMF.cfg"));
			var info = (ConfigurationInfo)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ConfigurationInfo));
			GC.SuppressFinalize(info);
			info.LinedefColorPresets = new CodeImp.DoomBuilder.GZBuilder.Data.LinedefColorPreset[0];
			SetMap("configinfo", info);
			var (set, west, east, point, spot, zdray, plain) = LitRooms(false);
			SetField(west, "floorslope", new Vector3D(0.1, 0.05, 1).GetNormal());
			SetField(west, "flooroffset", -3.3);
			// Coordinates the writer's 15 decimals can't keep
			SetField(set.Vertices.First(v => v.Position.x == 0 && v.Position.y == 0), "pos", new Vector2D(0.1 + 0.2, 0));
			foreach(Sector s in set.Sectors) s.UpdateBBox();
			point.Move(new Vector3D(2.9999999999999996, 50.3, 16.5));
			SetField(spot, "angledoom", 90);
			SetField(spot, "pitch", 20);
			Field(point, "alpha", UniversalType.Float, 1.0 / 3);
			Field(spot, "arg0str", UniversalType.String, "ff8000");
			Field(west.Sidedefs.First(), "lm_lightintensity", UniversalType.Float, 0.7);
			Field(west, "lm_lightcolorfloor", UniversalType.Integer, 0xff8000);
			string before = LightBakeSourceHash.Compute(set, null!);

			byte[] textmap = MapManager.BakeInputTextmap(set.Clone(), null!, General.Map.Config.EngineName);
			MapSet loaded = new MapSet();
			loaded.BeginAddRemove();
			new UniversalStreamReader(new Dictionary<MapElementType, Dictionary<string, UniversalType>>()).Read(loaded, new MemoryStream(textmap));
			loaded.EndAddRemove();
			foreach(Sector s in loaded.Sectors) s.UpdateBBox();
			Assert.Equal(set.Things.Count, loaded.Things.Count);
			Assert.Equal(before, LightBakeSourceHash.Compute(loaded, null!));
		}

		[Fact]
		public void ATexturesBakeInputIsTheOutputTextmapWithBaseNames()
		{
			UdmfMap();
			var (set, west, east, shared) = LightBakePackTests.Rooms(false);
			west.SetFloorTexture("LB000001");
			east.SetFloorTexture("FLOOR4_8");
			shared.Front.SetTextureHigh("LB000002");
			SetMap("config", Load("Zandronum_DoomUDMF.cfg"));
			var info = (ConfigurationInfo)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ConfigurationInfo));
			GC.SuppressFinalize(info);
			info.LinedefColorPresets = new CodeImp.DoomBuilder.GZBuilder.Data.LinedefColorPreset[0];
			SetMap("configinfo", info);
			Func<IDictionary<string, string>?, string> textmap = names =>
			{
				MapSet copy = set.Clone();
				string text = Encoding.ASCII.GetString(MapManager.BakeInputTextmap(copy, names!, General.Map.Config.EngineName));
				Assert.Equal(names == null ? "LB000001" : "FLOOR0_1", copy.Sectors.First(s => s.Index == west.Index).FloorTexture);
				return text;
			};

			string baked = textmap(new Dictionary<string, string> { { "LB000001", "FLOOR0_1" }, { "LB000002", "STARTAN2" } });
			Assert.Contains("namespace = \"zdoom\"", baked);
			Assert.Contains("texturefloor = \"FLOOR0_1\"", baked);
			Assert.Contains("texturetop = \"STARTAN2\"", baked);
			Assert.Contains("texturefloor = \"FLOOR4_8\"", baked);
			Assert.DoesNotContain("LB00000", baked);
			// Only the copy changed; without names the input is the map as it is
			Assert.Equal("LB000001", west.FloorTexture);
			Assert.Contains("texturefloor = \"LB000001\"", textmap(null));
		}

		private static string ConfigPath(string name)
		{
			return Path.Combine(Path.GetDirectoryName(typeof(Configuration).Assembly.Location)!, "Configurations", name);
		}

		private static ConfigurationInfo Info(string name, bool enabled)
		{
			var info = (ConfigurationInfo)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ConfigurationInfo));
			GC.SuppressFinalize(info);
			SetField(info, "filename", name);
			SetField(info, "name", name);
			SetField(info, "config", new Configuration(ConfigPath(name), true));
			SetField(info, "enabled", enabled);
			return info;
		}

		// A Hexen-format map's bake input is its UDMF twin's TEXTMAP, of the map as a reload of the saved Hexen map holds it
		[Fact]
		public void AHexenMapsBakeInputIsItsConvertedUdmfTwin()
		{
			SetMap("io", System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(HexenMapSetIO)));
			SetMap("maploading", true);
			GameConfiguration hexen = Load("Zandronum_DoomHexen.cfg");
			SetMap("config", hexen);
			var info = (ConfigurationInfo)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ConfigurationInfo));
			GC.SuppressFinalize(info);
			info.LinedefColorPresets = new CodeImp.DoomBuilder.GZBuilder.Data.LinedefColorPreset[0];
			SetMap("configinfo", info);
			var (set, west, east, shared) = LightBakePackTests.Rooms(false);
			Linedef outer = set.Linedefs.First(l => l.Back == null);
			outer.SetFlag("1", true); // blocking
			shared.SetFlag("4", true); // two-sided
			SetField(shared, "action", 121); // Line_SetIdentification
			shared.Args[0] = 7;
			shared.Args[4] = 1; // ID high byte: 263
			Vertex corner = set.Vertices.First(v => v.Position.x == 256 && v.Position.y == 0);
			corner.Move(new Vector2D(255.6, 0.3));
			Thing light = set.CreateThing();
			SetField(light, "type", 9876);
			light.Move(new Vector3D(64.7, -10.5, 8.9));
			light.Args[3] = 300;
			light.SetFlag("1", true);
			light.SetFlag("2", true);
			light.SetFlag("4", true);
			foreach(Sector s in set.Sectors) s.UpdateBBox();

			var conversion = new BakeInputConversion(
				FormatProfile.FromConfigurationFile(ConfigPath("Zandronum_DoomHexen.cfg"), ""),
				FormatProfile.FromConfigurationFile(ConfigPath("Zandronum_DoomUDMF.cfg"), ""), hexen.LinedefActivationsFilter);
			MapSet copy = set.Clone();
			string text = Encoding.ASCII.GetString(MapManager.BakeInputTextmap(copy, null!, hexen.EngineName, conversion));

			Assert.Contains("namespace = \"zdoom\"", text);
			Assert.Matches(@"\bid = 263;", text);
			Assert.Matches(@"\bblocking = true;", text);
			Assert.Matches(@"\btwosided = true;", text);
			Assert.Matches(@"\bskill1 = true;", text);
			Assert.Matches(@"\bskill5 = true;", text);
			Assert.DoesNotMatch(@"(?m)^\s*\d+ = true;", text); // no numeric flag keys
			Assert.Matches(@"\barg3 = 44;", text);
			Assert.DoesNotContain("arg3 = 300", text);
			Assert.DoesNotContain("255.6", text);
			Assert.DoesNotContain("64.7", text);
			Assert.Matches(@"\bx = 64(\.0+)?;", text);
			Assert.Matches(@"\by = -10(\.0+)?;", text);
			// The open map is left as it is
			Assert.Equal(300, light.Args[3]);
			Assert.Equal(255.6, corner.Position.x);
			Assert.Equal(121, shared.Action);

			// No stored lighting and no ZDRayInfo thing: the baker's defaults, no thing added
			Assert.DoesNotContain("type = 9890;", text);
			Assert.DoesNotContain("type = 9890;", Encoding.ASCII.GetString(MapManager.BakeInputTextmap(set.Clone(), null!, hexen.EngineName, conversion,
				LightmapLighting.FromStore(new Dictionary<string, string>(), null))));
			// Stored lighting goes on a new ZDRayInfo thing in the copy only
			var stored = new Dictionary<string, string> { { "suncolor", "ff8000" }, { "sunangle", "90" }, { "sunelevation", "30" }, { "bogus", "1" }, { "bounce", "x" } };
			string lit = Encoding.ASCII.GetString(MapManager.BakeInputTextmap(set.Clone(), null!, hexen.EngineName, conversion, LightmapLighting.FromStore(stored, null)));
			Assert.Matches(@"type = 9890;", lit);
			Assert.Matches(@"lm_suncolor = ""ff8000"";", lit);
			Assert.Matches(@"\bangle = 90;", lit);
			Assert.Matches(@"\bpitch = 30;", lit);
			Assert.DoesNotContain("lm_bounce", lit); // unreadable: the default
			Assert.DoesNotContain(set.Things, t => t.Type == 9890);
			// A Hexen ZDRayInfo thing supplies the angle when the store has none, and takes the stored keys
			Thing zdrayinfo = set.CreateThing();
			SetField(zdrayinfo, "type", 9890);
			zdrayinfo.Rotate(45);
			string fromthing = Encoding.ASCII.GetString(MapManager.BakeInputTextmap(set.Clone(), null!, hexen.EngineName, conversion,
				LightmapLighting.FromStore(new Dictionary<string, string> { { "suncolor", "ff8000" } }, zdrayinfo.AngleDoom)));
			Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(fromthing, @"type = 9890;").Count);
			Assert.Matches(@"\bangle = 45;", fromthing);
			Assert.Matches(@"\bpitch = 59;", fromthing);
			Assert.Matches(@"lm_suncolor = ""ff8000"";", fromthing);
		}

		[Fact]
		public void ABinaryMapsStoredLightingRoundTripsThroughItsDbs()
		{
			LightmapLighting edited = LightmapLighting.FromStore(null, null);
			edited["suncolor"] = "102030";
			edited["sun"] = false;
			edited["skyintensity"] = 0.35;
			edited["sunelevation"] = -20;
			var settings = new LightmapBakeMapSettings { Info = edited.ToStore() };
			var cfg = new CodeImp.DoomBuilder.IO.Configuration(true);
			settings.Write(cfg);
			var reread = new CodeImp.DoomBuilder.IO.Configuration(true);
			Assert.True(reread.InputConfiguration(cfg.OutputConfiguration()));
			LightmapLighting back = LightmapLighting.FromStore(LightmapBakeMapSettings.Read(reread).Info, 123);
			Assert.False(back.DiffersFrom(edited));
			Assert.Equal(-20, back.Elevation);
			Assert.Equal(214, back.Angle); // stored, so the thing's angle doesn't replace it
			// Out-of-range values clamp, unknown ids and unreadable values are ignored
			LightmapLighting odd = LightmapLighting.FromStore(new Dictionary<string, string> { { "bounce", "99" }, { "gridsize", "abc" }, { "nope", "1" } }, null);
			Assert.Equal(8, odd["bounce"]);
			Assert.Equal(32.0, odd["gridsize"]);
			Assert.False(LightmapLighting.FromStore(null, null).HasThing);
			Assert.False((bool)LightmapLighting.FromStore(new Dictionary<string, string> { { "sun", "true" }, { "sunintensity", "0" } }, null)["sun"]);
		}

		[Fact]
		public void AStoredLightingEditChangesTheSourceHash()
		{
			UdmfMap();
			MapSet set = LitRooms(false).set;
			string none = LightBakeSourceHash.Compute(set, null!);
			// An empty store hashes as the lighting the thing's angle gives, which is what the bake input gets
			int thingangle = set.Things.Last(t => t.Type == 9890).AngleDoom;
			Assert.Equal(LightBakeSourceHash.Compute(set, null!, LightmapLighting.FromStore(null, thingangle).ToStore()),
				LightBakeSourceHash.Compute(set, null!, new Dictionary<string, string>()));
			LightmapLighting l = LightmapLighting.FromStore(null, null);
			string stored = LightBakeSourceHash.Compute(set, null!, l.ToStore());
			Assert.NotEqual(none, stored);
			l["suncolor"] = "ff0000";
			Assert.NotEqual(stored, LightBakeSourceHash.Compute(set, null!, l.ToStore()));
			// The stored angle wins over a ZDRayInfo thing's, so turning the thing changes nothing; unknown keys neither
			string full = LightBakeSourceHash.Compute(set, null!, l.ToStore());
			Thing zdrayinfo = set.Things.Last(t => t.Type == 9890);
			zdrayinfo.Rotate((zdrayinfo.AngleDoom + 90) % 360);
			var extra = l.ToStore();
			extra["bogus"] = "1";
			Assert.Equal(full, LightBakeSourceHash.Compute(set, null!, extra));
		}

		[Theory]
		[InlineData("Zandronum_DoomHexen.cfg", "Zandronum_DoomUDMF.cfg")]
		[InlineData("Zandronum_HereticHexen.cfg", "Zandronum_HereticUDMF.cfg")]
		[InlineData("Zandronum_HexenHexen.cfg", "Zandronum_HexenUDMF.cfg")]
		[InlineData("Zandronum_StrifeHexen.cfg", "Zandronum_StrifeUDMF.cfg")]
		public void AHexenConfigsBakeTwinIsItsPortsUdmfConfigEvenWhenDisabled(string source, string twin)
		{
			string dir = Path.GetDirectoryName(ConfigPath(source))!;
			List<ConfigurationInfo> configs = Directory.GetFiles(dir, "*.cfg").Select(Path.GetFileName)
				.Where(n => n!.EndsWith("UDMF.cfg") || n == source).Select(n => Info(n!, n != twin)).ToList();
			ConfigurationInfo self = configs.First(c => c.Filename == source);
			Assert.Equal(twin, CodeImp.DoomBuilder.Windows.ConvertMapFormatForm.Twin(configs, self, MapFormat.Udmf, true)?.Filename);
			// Convert Map Format still offers enabled configs only
			Assert.NotEqual(twin, CodeImp.DoomBuilder.Windows.ConvertMapFormatForm.Twin(configs, self, MapFormat.Udmf, false)?.Filename);
		}

		[Fact]
		public void AFailedTexturesBakeLeavesTheMapAlone()
		{
			SetMap("lightmapsourceversion", 7L);
			SetMap("changed", false);
			string input = Path.Combine(directory, "in.wad"), output = Path.Combine(directory, "out.wad");
			File.WriteAllBytes(input, new byte[] { 1 });
			using(var job = new LightmapBakeJob(LightmapBakePurpose.Textures, input, output, "fp"))
			{
				CodeImp.DoomBuilder.Map.LightmapPreview preview;
				string bakeid, message;
				Assert.False(General.Map.FinishLightTextureBake(job, 3, out preview, out bakeid, out message));
				Assert.StartsWith("Bake failed: the baker exited with code 3", message);
				Assert.Null(preview);
				Assert.Null(bakeid);
			}
			Assert.Null(typeof(MapManager).GetField("lightmapbake", Instance)!.GetValue(General.Map));
			Assert.Equal(7L, General.Map.LightmapSourceVersion);
			Assert.False(General.Map.IsChanged);
		}

		[Fact]
		public void BakeIdIsTheInflatedLightmapsSha()
		{
			byte[] raw = new byte[5000];
			new Random(5000).NextBytes(raw);
			string expected;
			using(var sha = System.Security.Cryptography.SHA256.Create())
				expected = BitConverter.ToString(sha.ComputeHash(raw)).Replace("-", "").ToLowerInvariant();
			Assert.Equal(expected, MapManager.InflatedLightmapSha(LightmapPreviewDataTests.Zlib(raw)));
			Assert.Null(MapManager.InflatedLightmapSha(null!));
		}
	}
}
