using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Types;
using System.Reflection;

namespace Builder.Tests
{
	[Collection("GeneralStatics")]
	public partial class LightTexturePlannerTests : IDisposable
	{
		private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
		private static readonly LightCurve Linear = new LightCurve(Enumerable.Range(0, 256).Select(i => (byte)i).ToArray());
		private readonly MapReferenceIndexTests.FakeMap fakemap = new MapReferenceIndexTests.FakeMap();

		public void Dispose() { fakemap.Dispose(); }

		private static void Set(object o, string field, object value) { o.GetType().GetField(field, Instance)!.SetValue(o, value); }

		private sealed class FakeSource : ILightBakeSource
		{
			public readonly Dictionary<(int, bool), LightmapFlat> Flats = new Dictionary<(int, bool), LightmapFlat>();
			public readonly Dictionary<(int, LightmapWallPart), Vector2D[]> Walls = new Dictionary<(int, LightmapWallPart), Vector2D[]>();
			public Func<int, Vector2D, Vector3f> Light = (layer, uv) => new Vector3f();

			public LightmapFlat GetFlat(int sector, bool ceiling) { return Flats.TryGetValue((sector, ceiling), out var f) ? f : null!; }

			public Vector2D[] GetWallCorners(int sidedef, LightmapWallPart part, out int layer)
			{
				layer = 0;
				return Walls.TryGetValue((sidedef, part), out var c) ? c : null!;
			}

			public Vector3f Sample(int layer, Vector2D uv) { return Light(layer, uv); }

			// A square from (x0, y0) to (x1, y1) as two triangles, atlas uv over the unit square; layers per triangle (-1 unlit)
			public void Square(Sector s, bool ceiling, double x0, double y0, double x1, double y1, int layer0 = 0, int layer1 = 0)
			{
				var p = new[] { new Vector2D(x0, y0), new Vector2D(x0, y1), new Vector2D(x1, y1), new Vector2D(x0, y0), new Vector2D(x1, y1), new Vector2D(x1, y0) };
				Flats[(s.Index, ceiling)] = new LightmapFlat
				{
					Positions = p,
					Lightmap = p.SelectMany((v, i) => new[] { (float)((v.x - x0) / (x1 - x0)), (float)((v.y - y0) / (y1 - y0)), (i < 3 ? layer0 : layer1) + 1f }).ToArray(),
				};
			}

			public void Wall(Sidedef sd, LightmapWallPart part)
			{
				Walls[(sd.Index, part)] = new[] { new Vector2D(0, 1), new Vector2D(0, 0), new Vector2D(1, 0), new Vector2D(1, 1) };
			}
		}

		// Room A (0,0)-(128,128) and room B east of it (128,0)-(256,128), sharing line Shared (A in front)
		private sealed class Rooms
		{
			public readonly MapSet Map = new MapSet();
			public readonly Sector A, B;
			public readonly Linedef South, West, Shared;
			public readonly FakeSource Source = new FakeSource();
			public readonly LightBakeMapRules Rules = new LightBakeMapRules { Source = Linear };

			public Rooms(int floorB = 32, int ceilB = 96)
			{
				A = Sector(0, 128, 160);
				B = Sector(floorB, ceilB, 160);
				Vertex[] v =
				{
					Map.CreateVertex(new Vector2D(0, 0)), Map.CreateVertex(new Vector2D(128, 0)), Map.CreateVertex(new Vector2D(256, 0)),
					Map.CreateVertex(new Vector2D(0, 128)), Map.CreateVertex(new Vector2D(128, 128)), Map.CreateVertex(new Vector2D(256, 128)),
				};
				South = Line(v[0], v[1], A, null);
				Line(v[1], v[2], B, null);
				West = Line(v[3], v[0], A, null);
				Shared = Line(v[4], v[1], A, B);
				Line(v[5], v[2], B, null);
				Line(v[4], v[3], A, null);
				Line(v[5], v[4], B, null);
			}

			public Sector Sector(int floor, int ceil, int light)
			{
				Sector s = Map.CreateSector();
				Set(s, "floorheight", floor);
				Set(s, "ceilheight", ceil);
				Set(s, "brightness", light);
				Set(s, "floortexname", "FLOOR");
				Set(s, "ceiltexname", "CEIL");
				return s;
			}

			public Linedef Line(Vertex a, Vertex b, Sector front, Sector? back)
			{
				Linedef l = Map.CreateLinedef(a, b);
				Set(l, "length", Vector2D.Distance(a.Position, b.Position));
				Texture(Map.CreateSidedef(l, true, front), back == null ? "WALL" : "-", back == null ? "-" : "UPPER", back == null ? "-" : "LOWER");
				if(back != null) Texture(Map.CreateSidedef(l, false, back), "-", "UPPER", "LOWER");
				return l;
			}

			public static void Texture(Sidedef sd, string mid, string high, string low)
			{
				Set(sd, "texnamemid", mid);
				Set(sd, "texnamehigh", high);
				Set(sd, "texnamelow", low);
			}

			public LightBakeBase Resolve(string name, bool flat, out string refusal)
			{
				refusal = name == "ODD" ? "not opaque" : null!;
				return name == "ODD" ? null! : name == "TINY" ? new LightBakeBase(name, 8, 8) : new LightBakeBase(name, 64, name == "TALL" ? 72 : 64);
			}

			public List<LightBakeGroup> Plan()
			{
				return LightTexturePlanner.Plan(Map, Map.Sectors, Map.Sectors, Map.Sidedefs, Source, Resolve, Rules);
			}

			public LightBakeGroup Group(Sidedef sd) { return Plan().Single(g => g.Sidedef == sd); }
			public LightBakeGroup Group(Sector s, bool ceiling) { return Plan().Single(g => g.Sidedef == null && g.Sector == s && g.Ceiling == ceiling); }
		}

		private static void LineFlag(Linedef l, string flag, bool value)
		{
			((Dictionary<string, bool>)typeof(Linedef).GetField("flags", Instance)!.GetValue(l)!)[flag] = value;
		}

		private static void Field(UniFields fields, string key, object value)
		{
			fields[key] = new UniValue(value is bool ? UniversalType.Boolean : value is double ? UniversalType.Float : UniversalType.Integer, value);
		}

		[Fact]
		public void WallHeightKeepsNonPowerOfTwoBasesOnlyWhileRowsDoNotWrap()
		{
			Assert.Equal(144, LightTexturePlanner.WallHeight(0, 140, 72));
			Assert.Equal(0, LightTexturePlanner.WallHeight(-10, 60, 72));
			Assert.Equal(128, LightTexturePlanner.WallHeight(-10, 60, 64));
			Assert.Equal(64, LightTexturePlanner.WallHeight(-64, 0, 64));
		}

		[Fact]
		public void LitFloorGetsPowerOfTwoPartAndPlanesWithoutSurfacesAreLeftOut()
		{
			var r = new Rooms();
			r.Source.Square(r.A, false, 0, 0, 128, 128);
			r.Source.Light = (layer, uv) => new Vector3f(uv.x < 0.5 ? 0.25f : 0f);
			List<LightBakeGroup> groups = r.Plan();
			LightBakeGroup floor = Assert.Single(groups.Where(g => g.Sidedef == null));
			Assert.False(floor.Ceiling);
			Assert.Null(floor.Refusal);
			LightBakePart part = Assert.Single(floor.Parts);
			Assert.Equal((128, 128), (part.Width, part.Height));
			Assert.Equal(160, part.SourceLevel);
			Assert.Equal(160f / 255, part.Ambient);

			LightBakeOutcome outcome = LightTexturePlanner.Bake(floor, r.Source, Linear, CancellationToken.None);
			Assert.Equal(224, outcome.Level);
			int[] patch = outcome.Patches[0];
			Assert.Equal(128 * 128, patch.Length);
			Assert.Contains(unchecked((int)0xffffffff), patch);
			Assert.Contains(unchecked((int)0xffb6b6b6), patch);
		}

		[Fact]
		public void UnlitPlaneIsUntouchedAndUniformlyLitPlaneNeedsNoPatch()
		{
			var r = new Rooms();
			r.Source.Square(r.A, false, 0, 0, 128, 128);
			Assert.Equal(-1, LightTexturePlanner.Bake(r.Group(r.A, false), r.Source, Linear, CancellationToken.None).Level);
			r.Source.Light = (layer, uv) => new Vector3f(0.125f);
			LightBakeOutcome uniform = LightTexturePlanner.Bake(r.Group(r.A, false), r.Source, Linear, CancellationToken.None);
			Assert.Equal(192, uniform.Level);
			Assert.Null(uniform.Patches[0]);
		}

		[Fact]
		public void SidedefWithOneLitPartPatchesItsOtherPartsAtTheSharedLevel()
		{
			var r = new Rooms();
			Sidedef side = r.Shared.Front;
			r.Source.Wall(side, LightmapWallPart.Upper);
			r.Source.Light = (layer, uv) => new Vector3f(0.25f);
			LightBakeGroup group = r.Group(side);
			Assert.Null(group.Refusal);
			Assert.Equal(new[] { LightBakeSurface.Upper, LightBakeSurface.Lower }, group.Parts.Select(p => p.Surface));
			LightBakeOutcome outcome = LightTexturePlanner.Bake(group, r.Source, Linear, CancellationToken.None);
			int expected = (int)Math.Ceiling((group.Parts[0].Ambient + 0.25) * 255 - 1e-4);
			Assert.Equal(expected, outcome.Level);
			Assert.Null(outcome.Patches[0]); // uniformly lit: the base at the shared level suffices
			int lower = outcome.Patches[1].Distinct().Single();
			Assert.NotEqual(unchecked((int)0xffffffff), lower);
		}

		[Fact]
		public void MaskedMiddleRefusesTheWholeSidedef()
		{
			var r = new Rooms();
			Sidedef side = r.Shared.Front;
			Rooms.Texture(side, "GRATE", "UPPER", "LOWER");
			r.Source.Wall(side, LightmapWallPart.Upper);
			LightBakeGroup group = r.Group(side);
			Assert.Equal(LightTexturePlanner.MaskedMiddle, group.Refusal);
			Assert.Empty(group.Parts);
		}

		[Fact]
		public void WallSourceLevelFollowsUZDoomFakeContrast()
		{
			var r = new Rooms();
			Sidedef eastwest = r.South.Front, northsouth = r.West.Front;
			Assert.Equal(144, LightTexturePlanner.WallLevel(eastwest, LightBakeSurface.Middle, r.Rules));
			Assert.Equal(176, LightTexturePlanner.WallLevel(northsouth, LightBakeSurface.Middle, r.Rules));
			eastwest.SetFlag("nofakecontrast", true);
			Assert.Equal(160, LightTexturePlanner.WallLevel(eastwest, LightBakeSurface.Middle, r.Rules));
			eastwest.SetFlag("nofakecontrast", false);
			Field(eastwest.Fields, "light", 40);
			Field(eastwest.Fields, "lightabsolute", true);
			Assert.Equal(24, LightTexturePlanner.WallLevel(eastwest, LightBakeSurface.Middle, r.Rules));
			Field(eastwest.Fields, "light_mid", 8);
			Assert.Equal(32, LightTexturePlanner.WallLevel(eastwest, LightBakeSurface.Middle, r.Rules));
			Assert.Equal(24, LightTexturePlanner.WallLevel(eastwest, LightBakeSurface.Upper, r.Rules));
		}

		[Fact]
		public void FakeContrastIsAppliedAfterTheClampAsUZDoomGlDoes()
		{
			var r = new Rooms();
			Sidedef eastwest = r.South.Front, northsouth = r.West.Front;
			Func<Sidedef, int> level = sd => LightTexturePlanner.WallLevel(sd, LightBakeSurface.Middle, r.Rules);
			var failures = new List<string>();
			// sector light, east-west (-16), north-south (+16): 253 and up has no contrast; the darker side is capped at 256 + rel
			foreach(var (light, ew, ns) in new[] { (255, 255, 255), (253, 253, 253), (245, 240, 255), (240, 224, 255), (8, 1, 24), (0, 0, 0) })
			{
				Set(r.A, "brightness", light);
				if(level(eastwest) != ew || level(northsouth) != ns)
					failures.Add(light + ": got " + level(eastwest) + "/" + level(northsouth) + ", expected " + ew + "/" + ns);
			}
			// A relative sidedef light above 255 clamps before the contrast
			Set(r.A, "brightness", 200);
			Field(eastwest.Fields, "light", 100);
			if(level(eastwest) != 240) failures.Add("200+100 east-west: got " + level(eastwest));
			Assert.True(failures.Count == 0, string.Join("\n", failures));
		}

		[Fact]
		public void BottomPeggedMiddleAnchorsAtTheDestinationHeight()
		{
			var r = new Rooms();
			Set(r.A, "ceilheight", 96);
			Sidedef side = r.South.Front;
			r.Source.Wall(side, LightmapWallPart.Middle);
			LineFlag(r.South, "dontpegbottom", true);
			LightBakePart part = Assert.Single(r.Group(side).Parts);
			Assert.Equal((128, 128), (part.Width, part.Height));
			// Bottom left corner at the floor: destination height minus z, not the base's 64
			Assert.Equal(new Vector2D(0, 128), part.Triangles[0].A.Material);
			Assert.Equal(new Vector2D(0, 1), part.Triangles[0].A.Atlas);
			LineFlag(r.South, "dontpegbottom", false);
			Assert.Equal(new Vector2D(0, 96), Assert.Single(r.Group(side).Parts).Triangles[0].A.Material);
		}

		[Fact]
		public void UnlitOrInvisibleSurfacesAreLeftOutBeforeTheirRefusal()
		{
			var r = new Rooms();
			Field(r.A.Fields, "fadecolor", 0x202020);
			Field(r.B.Fields, "fadecolor", 0x202020);
			r.Source.Square(r.A, false, 0, 0, 128, 128, -1, -1);
			r.Source.Square(r.A, true, 0, 0, 128, 128, -1, 0);
			r.Source.Wall(r.West.Front, LightmapWallPart.Middle);
			r.Source.Wall(r.Shared.Back, LightmapWallPart.Upper); // B is inside A's height range: nothing drawn
			r.Source.Wall(r.Shared.Back, LightmapWallPart.Lower);
			List<LightBakeGroup> groups = r.Plan();
			Assert.DoesNotContain(groups, g => g.Sidedef == null && g.Sector == r.A && !g.Ceiling);
			Assert.Equal(LightTexturePlanner.Fog, r.Group(r.A, true).Refusal);
			Assert.Equal(LightTexturePlanner.Fog, r.Group(r.West.Front).Refusal);
			Assert.DoesNotContain(groups, g => g.Sidedef == r.Shared.Back || g.Sidedef == r.South.Front);
		}

		[Fact]
		public void EachTriangleSamplesItsOwnLayer()
		{
			var r = new Rooms();
			r.Source.Square(r.A, false, 0, 0, 128, 128, 2, 1);
			r.Source.Light = (layer, uv) => new Vector3f(layer == 1 ? 0.25f : layer == 2 ? 0.125f : 9f);
			LightBakeOutcome outcome = LightTexturePlanner.Bake(r.Group(r.A, false), r.Source, Linear, CancellationToken.None);
			int[] values = outcome.Patches[0].Distinct().ToArray();
			Assert.Equal(2, values.Length);
			Assert.Contains(unchecked((int)0xffffffff), values);
		}

		[Fact]
		public void UpperAndLowerAnchorsFollowPeggingAndSky()
		{
			var r = new Rooms();
			Sidedef side = r.Shared.Front;
			r.Source.Wall(side, LightmapWallPart.Upper);
			r.Source.Wall(side, LightmapWallPart.Lower);
			Func<LightBakeSurface, LightBakePart> part = s => r.Group(side).Parts.Single(p => p.Surface == s);
			// Pegged upper: the base's bottom row sits on the back ceiling (96), so z 96 maps to row H = 64
			Assert.Equal(new Vector2D(0, 64), part(LightBakeSurface.Upper).Triangles[0].A.Material);
			Assert.Equal(new Vector2D(0, 32), part(LightBakeSurface.Upper).Triangles[0].B.Material);
			LineFlag(r.Shared, "dontpegtop", true);
			Assert.Equal(new Vector2D(0, 32), part(LightBakeSurface.Upper).Triangles[0].A.Material);
			// Unpegged lower hangs from the front ceiling (128), or the back ceiling (96) when both are sky
			LineFlag(r.Shared, "dontpegbottom", true);
			Assert.Equal(new Vector2D(0, 128), part(LightBakeSurface.Lower).Triangles[0].A.Material);
			Set(r.A, "ceiltexname", "F_SKY1");
			Set(r.B, "ceiltexname", "F_SKY1");
			Assert.Equal(new Vector2D(0, 96), part(LightBakeSurface.Lower).Triangles[0].A.Material);
		}

		[Fact]
		public void BackSideUsesItsOwnSectorAsFront()
		{
			var r = new Rooms(floorB: -32, ceilB: 160);
			Sidedef back = r.Shared.Back;
			r.Source.Wall(back, LightmapWallPart.Upper);
			r.Source.Wall(back, LightmapWallPart.Lower);
			LightBakeGroup group = r.Group(back);
			Assert.Null(group.Refusal);
			Assert.Equal(new[] { LightBakeSurface.Upper, LightBakeSurface.Lower }, group.Parts.Select(p => p.Surface));
			// Lower from -32 to A's floor 0, pegged to that floor: z -32 is row 32
			Assert.Equal(new Vector2D(0, 32), group.Parts[1].Triangles[0].A.Material);
			// Light from the back side's own sector; the line is north-south from either side (+16)
			Set(r.B, "brightness", 200);
			Assert.Equal(216, LightTexturePlanner.WallLevel(back, LightBakeSurface.Upper, r.Rules));
			Assert.Equal(176, LightTexturePlanner.WallLevel(r.Shared.Front, LightBakeSurface.Upper, r.Rules));
		}

		[Fact]
		public void RefusalTable()
		{
			var cases = new List<(string name, Action<Rooms> setup, Func<Rooms, LightBakeGroup> group, string? expected)>
			{
				("plain floor", r => { }, r => r.Group(r.A, false), null),
				("light special 65", r => Set(r.A, "effect", 65), r => r.Group(r.A, false), LightTexturePlanner.LightSpecial),
				("light special overridden", r => { Set(r.A, "effect", 65); r.Rules.BakeLightSpecials = true; }, r => r.Group(r.A, false), null),
				("special 196 bakes", r => Set(r.A, "effect", 196), r => r.Group(r.A, false), null),
				("fog", r => Field(r.A.Fields, "fadecolor", 0x202020), r => r.Group(r.A, false), LightTexturePlanner.Fog),
				("coloured", r => Field(r.A.Fields, "lightcolor", 0xff8080), r => r.Group(r.A, false), LightTexturePlanner.Coloured),
				("white light colour bakes", r => Field(r.A.Fields, "lightcolor", 0xffffff), r => r.Group(r.A, false), null),
				("glow", r => Field(r.A.Fields, "floorglowcolor", 0x00ff00), r => r.Group(r.A, false), LightTexturePlanner.Glow),
				("glow disabled bakes", r => Field(r.A.Fields, "floorglowcolor", -1), r => r.Group(r.A, false), null),
				("GLDEFS glowing flat", r => r.Rules.GldefsGlow = (s, c) => s == r.A && !c, r => r.Group(r.A, false), LightTexturePlanner.Glow),
				("GLDEFS glow lights the walls", r => r.Rules.GldefsGlow = (s, c) => s == r.A && !c, r => r.Group(r.South.Front), LightTexturePlanner.Glow),
				("GLDEFS glow turned off by -1", r => { r.Rules.GldefsGlow = (s, c) => s == r.A && !c; Field(r.A.Fields, "floorglowcolor", -1); }, r => r.Group(r.A, false), null),
				("sky", r => { Set(r.A, "floortexname", "F_SKY1"); }, r => r.Group(r.A, false), LightTexturePlanner.Sky),
				("unresolved base", r => { Set(r.A, "floortexname", "ODD"); }, r => r.Group(r.A, false), "not opaque"),
				("floor light transfer", r => Transfer(r, 210), r => r.Group(r.A, false), LightTexturePlanner.LightTransfer),
				("ceiling of floor transfer bakes", r => Transfer(r, 210), r => r.Group(r.A, true), null),
				("ceiling light transfer", r => Transfer(r, 211), r => r.Group(r.A, true), LightTexturePlanner.LightTransfer),
				("door by tag", r => Special(r, 12, 5), r => r.Group(r.B, false), LightTexturePlanner.Moved),
				("other room of a door bakes", r => Special(r, 12, 5), r => r.Group(r.A, false), null),
				("wall beside a door", r => Special(r, 12, 5), r => r.Group(r.Shared.Front), LightTexturePlanner.Moved),
				("local door moves the back sector", r => Special(r, 12, 0), r => r.Group(r.Shared.Front), LightTexturePlanner.Moved),
				("fog refuses its walls", r => Field(r.A.Fields, "fadecolor", 0x202020), r => r.Group(r.South.Front), LightTexturePlanner.Fog),
				("fog behind a wall bakes", r => Field(r.B.Fields, "fadecolor", 0x202020), r => r.Group(r.Shared.Front), null),
				("3D floor target", r => { r.A.Tags = new List<int> { 5 }; Set(r.South, "action", 160); r.South.Args[0] = 5; }, r => r.Group(r.A, false), LightTexturePlanner.ThreeDFloor),
				("slope on the shared line", r => { Set(r.Shared, "action", 181); }, r => r.Group(r.Shared.Front), LightTexturePlanner.Slope),
				("slope in the neighbour", r => Set(EastOfB(r), "action", 181), r => r.Group(r.Shared.Front), LightTexturePlanner.Slope),
				("map fog", r => r.Rules.MapFog = true, r => r.Group(r.A, false), LightTexturePlanner.Fog),
				("outside fog under a sky ceiling", r => { r.Rules.OutsideFog = true; Set(r.A, "ceiltexname", "F_SKY1"); }, r => r.Group(r.A, false), LightTexturePlanner.Fog),
				("outside fog spares an indoor sector", r => { r.Rules.OutsideFog = true; Set(r.A, "ceiltexname", "F_SKY1"); }, r => r.Group(r.B, false), null),
				("outside fog sector type 87", r => { r.Rules.OutsideFog = true; Set(r.B, "effect", 87); }, r => r.Group(r.B, false), LightTexturePlanner.Fog),
				("timed door sector", r => Set(r.B, "effect", 74), r => r.Group(r.Shared.Front), LightTexturePlanner.Moved),
				("scrolling floor", r => Set(r.A, "effect", 205), r => r.Group(r.A, false), LightTexturePlanner.Scrolled),
				("carry sector scrolls its floor", r => Set(r.A, "effect", 227), r => r.Group(r.A, false), LightTexturePlanner.Scrolled),
				("ceiling over a scrolling floor bakes", r => Set(r.A, "effect", 205), r => r.Group(r.A, true), null),
				("texture scroller", r => Set(r.South, "action", 100), r => r.Group(r.South.Front), LightTexturePlanner.Scrolled),
				("model scroller by line ID", r => LineId(r, 222), r => r.Group(r.West.Front), LightTexturePlanner.Scrolled),
				("model scroller's own line bakes", r => LineId(r, 222), r => r.Group(r.South.Front), null),
				("Scroll_Wall by line ID", r => LineId(r, 52), r => r.Group(r.West.Front), LightTexturePlanner.Scrolled),
				("offset setter by line ID", r => LineId(r, 53), r => r.Group(r.West.Front), LightTexturePlanner.Moved),
				("explicit polyobject line", r => Set(r.South, "action", 5), r => r.Group(r.South.Front), LightTexturePlanner.Polyobject),
				("polyobject loop", r => Polyobject(r, false), r => r.Group(r.Map.Linedefs.Last().Front), LightTexturePlanner.Polyobject),
				("polyobject loop with a branch", r => Polyobject(r, true), r => r.Group(r.Map.Linedefs.Last().Front), LightTexturePlanner.Polyobject),
				("teleport destination bakes", r => { r.B.Tags = new List<int> { 5 }; Set(r.Shared, "action", 70); r.Shared.Args[1] = 5; }, r => r.Group(r.B, false), null),
				("offset scroller with an ID scrolls its own side", r => { LineId(r, 225); r.South.Args[0] = 0; r.South.Args[1] = 9; }, r => r.Group(r.South.Front), LightTexturePlanner.Scrolled),
				("copy scroller's front floor", r => { Set(r.South, "action", 58); r.South.Args[1] = 2; }, r => r.Group(r.A, false), LightTexturePlanner.Scrolled),
				("copy scroller's front ceiling bakes for floor only", r => { Set(r.South, "action", 58); r.South.Args[1] = 2; }, r => r.Group(r.A, true), null),
				("sector damage by tag bakes", r => Special(r, 214, 5), r => r.Group(r.B, false), null),
				("Static_Init gravity bakes", r => { Special(r, 190, 5); r.Shared.Args[1] = 0; }, r => r.Group(r.B, false), null),
				("Static_Init colour", r => { Special(r, 190, 5); r.Shared.Args[1] = 1; }, r => r.Group(r.B, false), LightTexturePlanner.Coloured),
				("Static_Init sector link", r => { Special(r, 190, 5); r.Shared.Args[1] = 3; }, r => r.Group(r.B, false), LightTexturePlanner.Moved),
				("72-high base over 4096 rows", r => { Rooms.Texture(r.West.Front, "TALL", "-", "-"); Set(r.A, "ceilheight", 5000); }, r => r.Group(r.West.Front), LightTexturePlanner.TooLarge),
				("scaled part", r => Field(r.Shared.Front.Fields, "scalex_top", 2.0), r => r.Group(r.Shared.Front), LightTexturePlanner.ScaledPart),
				("wall light transfer", r => { Set(r.South, "action", 16); r.South.Args[0] = 7; r.West.Tags = new List<int> { 7 }; }, r => r.Group(r.West.Front), LightTexturePlanner.WallLightTransfer),
				("72-high base on a wall that fits", r => Rooms.Texture(r.West.Front, "TALL", "-", "-"), r => r.Group(r.West.Front), null),
				("8x8 base tiled past the cap", r => { Set(r.A, "floortexname", "TINY"); r.Source.Square(r.A, false, 0, 0, 1024, 1024); }, r => r.Group(r.A, false), LightTexturePlanner.TooManyTiles),
				("8x8 base under the cap", r => { Set(r.A, "floortexname", "TINY"); r.Source.Square(r.A, false, 0, 0, 512, 512); }, r => r.Group(r.A, false), null),
				("72-high base on a wrapping wall", r => { Rooms.Texture(r.West.Front, "TALL", "-", "-"); Set(r.West.Front, "offsety", 20); }, r => r.Group(r.West.Front), LightTexturePlanner.NoSize),
				("switch on an action line", r => { SwitchOn(r, r.South.Front, "SWITCH", "-"); Set(r.South, "action", 80); }, r => r.Group(r.South.Front), LightTexturePlanner.Switch),
				("switch on a line with only an ID", r => { SwitchOn(r, r.South.Front, "SWITCH", "-"); r.South.Tags = new List<int> { 7 }; }, r => r.Group(r.South.Front), LightTexturePlanner.Switch),
				("switch with no action or ID bakes", r => SwitchOn(r, r.South.Front, "SWITCH", "-"), r => r.Group(r.South.Front), null),
				("back of a switch line with an action bakes", r => { BackSwitch(r); Set(r.Shared, "action", 80); }, r => r.Group(r.Shared.Back), null),
				("back of a GlassBreak switch", r => { BackSwitch(r); Set(r.Shared, "action", 49); }, r => r.Group(r.Shared.Back), LightTexturePlanner.Switch),
				("switch in an undrawn upper flips unseen, so the wall bakes", r => { SwitchOn(r, r.South.Front, "WALL", "SWITCH"); Set(r.South, "action", 80); }, r => r.Group(r.South.Front), null),
				("switch wins over a sector reason", r => { SwitchOn(r, r.South.Front, "SWITCH", "-"); Set(r.South, "action", 80); Field(r.A.Fields, "fadecolor", 0x202020); }, r => r.Group(r.South.Front), LightTexturePlanner.Switch),
				("action line without a switch texture bakes", r => { r.Rules.SwitchTexture = n => n == "SWITCH"; Set(r.South, "action", 80); }, r => r.Group(r.South.Front), null),
			};
			var failures = new List<string>();
			foreach(var c in cases)
			{
				var r = new Rooms();
				r.Rules.SectorTagArgument = (action, arg) => ((action == 12 || action == 190 || action == 214) && arg == 0) || (action == 70 && arg == 1);
				foreach(Sector s in r.Map.Sectors) { r.Source.Square(s, false, 0, 0, 128, 128); r.Source.Square(s, true, 0, 0, 128, 128); }
				foreach(Sidedef sd in r.Map.Sidedefs) foreach(LightmapWallPart p in Enum.GetValues(typeof(LightmapWallPart))) r.Source.Wall(sd, p);
				c.setup(r);
				string? actual;
				try { actual = c.group(r).Refusal; }
				catch(Exception e) { actual = e.GetType().Name; }
				if(actual != c.expected) failures.Add(c.name + ": expected " + (c.expected ?? "baked") + ", got " + (actual ?? "baked"));
			}
			Assert.True(failures.Count == 0, string.Join("\n", failures));
		}

		// A Hexen-format map's line IDs and 3D floor tags reach the planner as its UDMF twin reads them
		[Fact]
		public void AHexenMapsLineIdsAndThreeDFloorHighBytesAreSeen()
		{
			string dir = Path.Combine(Path.GetDirectoryName(typeof(Configuration).Assembly.Location)!, "Configurations");
			var hexencfg = new Configuration(Path.Combine(dir, "Zandronum_DoomHexen.cfg"), true);
			var conversion = new CodeImp.DoomBuilder.Map.Conversion.BakeInputConversion(
				CodeImp.DoomBuilder.Map.Conversion.FormatProfile.FromConfiguration("hexen", hexencfg, ""),
				CodeImp.DoomBuilder.Map.Conversion.FormatProfile.FromConfigurationFile(Path.Combine(dir, "Zandronum_DoomUDMF.cfg"), ""),
				hexencfg.ReadSetting("linedefactivationsfilter", 0));
			var cases = new List<(string name, Action<Rooms> setup, Func<Rooms, LightBakeGroup> group, string? expected)>
			{
				// Line_SetIdentification gives West ID 7 + 256 * 1; the transfer names it
				("wall light transfer by Hexen line ID", r => { HexenId(r.West, 7, 1); Set(r.South, "action", 16); r.South.Args[0] = 263; },
					r => r.Group(r.West.Front), LightTexturePlanner.WallLightTransfer),
				("Hexen line ID's own line keeps no special", r => HexenId(r.West, 7, 1), r => r.Group(r.West.Front), null),
				("Scroll_Wall by Hexen line ID", r => { HexenId(r.West, 9, 0); Set(r.South, "action", 52); r.South.Args[0] = 9; },
					r => r.Group(r.West.Front), LightTexturePlanner.Scrolled),
				// Sector_Set3dFloor's arg4 is the tag's high byte without flag 8
				("3D floor tag with a high byte", r => { r.B.Tags = new List<int> { 5 + 256 * 2 }; Set(r.South, "action", 160); r.South.Args[0] = 5; r.South.Args[4] = 2; },
					r => r.Group(r.B, false), LightTexturePlanner.ThreeDFloor),
				("3D floor low byte alone misses", r => { r.B.Tags = new List<int> { 5 }; Set(r.South, "action", 160); r.South.Args[0] = 5; r.South.Args[4] = 2; },
					r => r.Group(r.B, false), null),
			};
			var failures = new List<string>();
			foreach(var c in cases)
			{
				var r = new Rooms();
				foreach(Sector s in r.Map.Sectors) { r.Source.Square(s, false, 0, 0, 128, 128); r.Source.Square(s, true, 0, 0, 128, 128); }
				foreach(Sidedef sd in r.Map.Sidedefs) foreach(LightmapWallPart p in Enum.GetValues(typeof(LightmapWallPart))) r.Source.Wall(sd, p);
				c.setup(r);
				r.Rules.ConvertedLines = conversion.Plan(r.Map).Lines;
				string? actual;
				try { actual = c.group(r).Refusal; }
				catch(Exception e) { actual = e.GetType().Name + ": " + e.Message; }
				if(actual != c.expected) failures.Add(c.name + ": expected " + (c.expected ?? "baked") + ", got " + (actual ?? "baked"));
			}
			Assert.True(failures.Count == 0, string.Join("\n", failures));
		}

		private static void HexenId(Linedef l, int low, int high)
		{
			Set(l, "action", 121);
			l.Args[0] = low;
			l.Args[4] = high;
		}

		private static List<KeyValuePair<LightBakeGroup, LightBakeOutcome>> BakeAll(List<LightBakeGroup> groups, ILightBakeSource source)
		{
			return groups.Select(g => new KeyValuePair<LightBakeGroup, LightBakeOutcome>(g,
				g.Refusal == null ? LightTexturePlanner.Bake(g, source, Linear, System.Threading.CancellationToken.None) : null!)).ToList();
		}

		[Fact]
		public void ARebakeStartsFromTheBaseAndTheOriginalFields()
		{
			// MapSet.Clone reads the linedef colour presets
			var info = (CodeImp.DoomBuilder.Config.ConfigurationInfo)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(CodeImp.DoomBuilder.Config.ConfigurationInfo));
			GC.SuppressFinalize(info);
			info.LinedefColorPresets = new CodeImp.DoomBuilder.GZBuilder.Data.LinedefColorPreset[0];
			typeof(MapManager).GetField("configinfo", Instance)!.SetValue(General.Map, info);
			var r = new Rooms();
			r.Source.Square(r.A, false, 0, 0, 128, 128);
			r.Source.Light = (layer, uv) => new Vector3f(0.3f * (float)uv.x, 0.3f * (float)uv.x, 0.3f * (float)uv.x);
			Field(r.A.Fields, "lightfloor", 16);
			GeneratedPack pack = GeneratedPack.Open(Path.Combine(Path.GetTempPath(), "udb-rebake-" + Guid.NewGuid().ToString("N") + ".wad"));
			GeneratedManifest manifest = new GeneratedManifest();
			GeneratedUser user = new GeneratedUser("/maps/m.wad", "MAP01");
			LightBakeScope all = new LightBakeScope();
			string sources = "1111111111111111";
			Func<LightBakeWrite> bake = () =>
			{
				MapSet copy = r.Map.Clone();
				LightBakeRestore.Restore(copy, manifest, user, "F_SKY1", all);
				Sector a = copy.GetSectorByIndex(r.A.Index);
				Assert.Equal("FLOOR", a.FloorTexture);
				Assert.Equal(16, a.Fields.GetValue("lightfloor", 0));
				Assert.False(a.Fields.GetValue("lightfloorabsolute", false));
				var groups = LightTexturePlanner.Plan(copy, new[] { a }, new Sector[0], new Sidedef[0], new ClonedMapBakeSource(r.Source, copy, r.Map), r.Resolve, r.Rules);
				LightBakeWrite w = LightBakeWriter.Prepare(pack, manifest, r.Map, copy, BakeAll(groups, r.Source), user, "bake", "linear", r.Rules, n => false, sources);
				LightBakeWriter.Apply(w, r.Map, manifest, user, "F_SKY1", all);
				return w;
			};

			LightBakeWrite first = bake();
			string name = r.A.FloorTexture;
			int level = r.A.Fields.GetValue("lightfloor", 0);
			Assert.StartsWith("LB", name);
			Assert.True(r.A.Fields.GetValue("lightfloorabsolute", false));
			Assert.Equal(2, first.Lumps.Count + first.NewTextures.Count);
			LightBakeRecord record = manifest.Find(name).Light.Records.Single();
			Assert.Equal(16, record.Fields["lightfloor"]);
			Assert.Contains("lightfloorabsolute", record.Absent);
			Assert.Equal("1111111111111111", record.Sources);

			// The same bake again reads the base and old fields, so it reuses the entry and its one record, now with the new sources
			sources = "2222222222222222";
			LightBakeWrite second = bake();
			Assert.Equal(name, r.A.FloorTexture);
			Assert.Equal(level, r.A.Fields.GetValue("lightfloor", 0));
			Assert.Empty(second.Lumps);
			Assert.Equal("2222222222222222", manifest.Find(name).Light.Records.Single().Sources);
			Assert.Equal(2, manifest.Entries.Count);

			// Restore puts the base and the old fields back
			LightBakeRestoreResult restored = LightBakeRestore.Restore(r.Map, manifest, user, "F_SKY1", all);
			Assert.Equal(1, restored.Planes);
			Assert.Equal("FLOOR", r.A.FloorTexture);
			Assert.Equal(16, r.A.Fields.GetValue("lightfloor", 0));
			Assert.False(r.A.Fields.ContainsKey("lightfloorabsolute"));
		}

		[Fact]
		public void ASessionBakesItsScopeAndKeepsABakedNameWithNoRecord()
		{
			var info = (CodeImp.DoomBuilder.Config.ConfigurationInfo)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(CodeImp.DoomBuilder.Config.ConfigurationInfo));
			GC.SuppressFinalize(info);
			info.LinedefColorPresets = new CodeImp.DoomBuilder.GZBuilder.Data.LinedefColorPreset[0];
			typeof(MapManager).GetField("configinfo", Instance)!.SetValue(General.Map, info);
			var r = new Rooms();
			foreach(Sector s in r.Map.Sectors) r.Source.Square(s, false, 0, 0, 128, 128);
			r.Source.Light = (layer, uv) => new Vector3f(0.3f * (float)uv.x, 0.3f * (float)uv.x, 0.3f * (float)uv.x);
			GeneratedPack pack = GeneratedPack.Open(Path.Combine(Path.GetTempPath(), "udb-bakescope-" + Guid.NewGuid().ToString("N") + ".wad"));
			GeneratedManifest manifest = new GeneratedManifest();
			var options = new LightTextureBakeOptions { SelectionOnly = true, Ceilings = false, Walls = false };
			string sources = "1111111111111111";
			Func<GeneratedUser, HashSet<int>, LightBakeWrite> bake = (user, sectors) =>
			{
				LightBakeScope scope = LightTextureBakeSession.Scope(options, sectors, new HashSet<int>());
				LightTextureBakePlan plan = LightTextureBakeSession.Plan(r.Map, r.Source, manifest, user, scope, r.Resolve, r.Rules);
				LightTextureBakeSession.Bake(plan, Linear, System.Threading.CancellationToken.None, null);
				LightBakeWrite w = LightBakeWriter.Prepare(pack, manifest, r.Map, plan.Planned, plan.Baked, user, "bake", "linear", r.Rules, n => false, sources);
				LightBakeWriter.Apply(w, r.Map, manifest, user, "F_SKY1", scope);
				return w;
			};

			// Selected sector A, floors only
			LightBakeWrite first = bake(new GeneratedUser("/maps/m.wad", "MAP01"), new HashSet<int> { r.A.Index });
			string name = r.A.FloorTexture;
			Assert.StartsWith("LB", name);
			Assert.Equal("FLOOR", r.B.FloorTexture);
			Assert.Equal("CEIL", r.A.CeilTexture);
			Assert.Single(first.Edits);
			var checks = new List<string>();
			Assert.Null(LightTextureBakeSession.DependencyRefusal(first, (n, patches) => { checks.Add(n + ":" + string.Join(",", patches)); return null; }));
			Assert.Equal(new[] { name + ":" + first.Lumps.Single().Name }, checks);

			// Another map has no record of A's bake, so A keeps it, and its older sources, and only B bakes
			sources = "2222222222222222";
			LightBakeWrite second = bake(new GeneratedUser("/maps/n.wad", "MAP01"), new HashSet<int> { r.A.Index, r.B.Index });
			Assert.Equal(1, second.Refused[LightTexturePlanner.NoRecord]);
			Assert.Equal(name, r.A.FloorTexture);
			Assert.StartsWith("LB", r.B.FloorTexture);
			Assert.Equal("1111111111111111", manifest.Find(name).Light.Records.Single(x => x.User.File == "/maps/m.wad").Sources);
			Assert.Equal("2222222222222222", manifest.Find(r.B.FloorTexture).Light.Records.Single(x => x.User.File == "/maps/n.wad").Sources);
		}

		[Fact]
		public void ASelectionRebakeLeavesTheRestOfTheMapsSources()
		{
			var info = (CodeImp.DoomBuilder.Config.ConfigurationInfo)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(CodeImp.DoomBuilder.Config.ConfigurationInfo));
			GC.SuppressFinalize(info);
			info.LinedefColorPresets = new CodeImp.DoomBuilder.GZBuilder.Data.LinedefColorPreset[0];
			typeof(MapManager).GetField("configinfo", Instance)!.SetValue(General.Map, info);
			var r = new Rooms();
			foreach(Sector s in r.Map.Sectors) r.Source.Square(s, false, 0, 0, 128, 128);
			r.Source.Light = (layer, uv) => new Vector3f(0.3f * (float)uv.x, 0.3f * (float)uv.x, 0.3f * (float)uv.x);
			GeneratedPack pack = GeneratedPack.Open(Path.Combine(Path.GetTempPath(), "udb-bakesources-" + Guid.NewGuid().ToString("N") + ".wad"));
			GeneratedManifest manifest = new GeneratedManifest();
			GeneratedUser user = new GeneratedUser("/maps/m.wad", "MAP01");
			var options = new LightTextureBakeOptions { SelectionOnly = true, Ceilings = false, Walls = false };
			Action<HashSet<int>, string> bake = (sectors, sources) =>
			{
				LightBakeScope scope = LightTextureBakeSession.Scope(options, sectors, new HashSet<int>());
				LightTextureBakePlan plan = LightTextureBakeSession.Plan(r.Map, r.Source, manifest, user, scope, r.Resolve, r.Rules);
				LightTextureBakeSession.Bake(plan, Linear, System.Threading.CancellationToken.None, null);
				LightBakeWriter.Apply(LightBakeWriter.Prepare(pack, manifest, r.Map, plan.Planned, plan.Baked, user, "bake", "linear", r.Rules, n => false, sources),
					r.Map, manifest, user, "F_SKY1", scope);
			};
			Func<Sector, string> sourcesof = s => manifest.Find(s.FloorTexture).Light.Records.Single(x => x.Geometry == LightBakeGeometry.Plane(s, false)).Sources;

			bake(new HashSet<int> { r.A.Index, r.B.Index }, "1111111111111111");
			Assert.Equal("1111111111111111", sourcesof(r.A));
			Assert.Equal("1111111111111111", sourcesof(r.B));
			bake(new HashSet<int> { r.B.Index }, "2222222222222222");
			Assert.Equal("1111111111111111", sourcesof(r.A));
			Assert.Equal("2222222222222222", sourcesof(r.B));
		}

		[Fact]
		public void ASessionPlansWallsOnItsCopyAndASectorSelectionLeavesTheNeighboursSides()
		{
			var info = (CodeImp.DoomBuilder.Config.ConfigurationInfo)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(CodeImp.DoomBuilder.Config.ConfigurationInfo));
			GC.SuppressFinalize(info);
			info.LinedefColorPresets = new CodeImp.DoomBuilder.GZBuilder.Data.LinedefColorPreset[0];
			typeof(MapManager).GetField("configinfo", Instance)!.SetValue(General.Map, info);
			var r = new Rooms();
			foreach(Sidedef sd in r.Map.Sidedefs) foreach(LightmapWallPart p in Enum.GetValues(typeof(LightmapWallPart))) r.Source.Wall(sd, p);
			r.Source.Light = (layer, uv) => new Vector3f(0.3f * (float)uv.x, 0.3f * (float)uv.x, 0.3f * (float)uv.x);

			// Sectors mode selects a sector's boundary lines with it, the shared line included
			r.A.Selected = true;
			foreach(Sidedef sd in r.A.Sidedefs) sd.Line.Selected = true;
			HashSet<int> sectors, lines;
			LightTextureBakeSession.Selection(r.Map, r.Rules, null, out sectors, out lines);
			Assert.Empty(lines);

			var options = new LightTextureBakeOptions { SelectionOnly = true, Floors = false, Ceilings = false };
			GeneratedManifest manifest = new GeneratedManifest();
			GeneratedUser user = new GeneratedUser("/maps/m.wad", "MAP01");
			LightBakeScope scope = LightTextureBakeSession.Scope(options, sectors, lines);
			LightTextureBakePlan plan = LightTextureBakeSession.Plan(r.Map, r.Source, manifest, user, scope, r.Resolve, r.Rules);
			Assert.All(plan.Groups, g => Assert.Equal(r.A.Index, g.Sidedef!.Sector.Index));
			Assert.Contains(plan.Groups, g => g.Refusal == null && g.Parts.Count > 0);
			Assert.DoesNotContain(plan.Groups, g => g.Refusal == LightTexturePlanner.TooLarge || g.Refusal == LightTexturePlanner.NoSize);

			// Records written from the copy match the real walls, so the manager sees them current until one is rescaled
			LightTextureBakeSession.Bake(plan, Linear, System.Threading.CancellationToken.None, null);
			GeneratedPack pack = GeneratedPack.Open(Path.Combine(Path.GetTempPath(), "udb-wallstale-" + Guid.NewGuid().ToString("N") + ".wad"));
			LightBakeWrite w = LightBakeWriter.Prepare(pack, manifest, r.Map, plan.Planned, plan.Baked, user, "bake", "linear", r.Rules, n => false, "");
			LightBakeWriter.Apply(w, r.Map, manifest, user, r.Rules.SkyFlat, scope);
			List<string> lit = manifest.Entries.Where(e => e.Light != null).Select(e => e.Name).ToList();
			Assert.NotEmpty(lit);
			Func<string, string> state = name =>
			{
				GeneratedEntry e = manifest.Find(name);
				Dictionary<string, List<LightBakeShown>> shown = LightBakeGeometry.Shown(r.Map, lit, r.Rules.SkyFlat, r.Rules);
				Assert.True(shown.ContainsKey(name));
				string why;
				return GeneratedTexturesBookkeeping.LightStaleness(e, new LightBakeBase(e.Light.Base, 64, 64, e.Light.BaseHash), null!, shown[name], user, null!, out why) + ":" + why;
			};
			Assert.All(lit, name => Assert.Equal("Current:", state(name)));
			var baked = r.Map.Sidedefs.SelectMany(sd => new[] { (sd, tier: "top", name: sd.HighTexture), (sd, tier: "mid", name: sd.MiddleTexture), (sd, tier: "bottom", name: sd.LowTexture) })
				.First(t => lit.Contains(t.name));
			baked.sd.Fields.Add("scaley_" + baked.tier, new UniValue(CodeImp.DoomBuilder.Types.UniversalType.Float, 2.0));
			Assert.Equal("Stale:1 surface(s) realigned", state(baked.name));
		}

		private static void Transfer(Rooms r, int action)
		{
			r.A.Tags = new List<int> { 3 };
			Set(r.South, "action", action);
			r.South.Args[0] = 3;
		}

		private static void Special(Rooms r, int action, int tag)
		{
			r.B.Tags = new List<int> { 5 };
			Set(r.Shared, "action", action);
			r.Shared.Args[0] = tag;
		}

		// Bases that carry a shader, by name: size and space; every other name as Rooms resolves it
		private static LightBakeBaseResolver Shaded(Rooms r, params (string name, int width, int height, LightBakeShaderSpace space)[] bases)
		{
			return (string name, bool flat, out string refusal) =>
			{
				foreach(var b in bases)
					if(b.name == name) { refusal = null!; return new LightBakeBase(name, b.width, b.height, "", false, "shaders/" + name + ".fp", b.space, 2f); }
				return r.Resolve(name, flat, out refusal);
			};
		}

		[Fact]
		public void ATextureSpaceShaderBaseBakesOnlyAtItsOwnSizeUnlessAllowed()
		{
			var r = new Rooms();
			LightBakeGroup group = null!;
			Action<LightBakeBaseResolver> plan = resolve => group = LightTexturePlanner.Plan(r.Map, new[] { r.A }, new Sector[0], new Sidedef[0], r.Source, resolve, r.Rules).Single();
			LightBakeBaseResolver texturespace = Shaded(r, ("FLOOR", 64, 64, LightBakeShaderSpace.Texture));

			r.Source.Square(r.A, false, 0, 0, 64, 64);
			plan(texturespace);
			Assert.Null(group.Refusal);
			LightBakePart part = Assert.Single(group.Parts);
			Assert.Equal((64, 64, "shaders/FLOOR.fp"), (part.Width, part.Height, part.Base.Shader));

			r.Source.Square(r.A, false, 0, 0, 70, 64);
			plan(texturespace);
			Assert.Equal(LightTexturePlanner.TextureSpaceShader, group.Refusal);
			r.Rules.BakeStretchedShaders = true;
			plan(texturespace);
			Assert.Null(group.Refusal);
			Assert.Equal((128, 64), (group.Parts[0].Width, group.Parts[0].Height));
			Assert.True(LightTexturePlanner.Stretches(group.Parts[0].Base, 128, 64));
			r.Rules.BakeStretchedShaders = false;

			// A texel-space shader keeps its look at any size
			r.Source.Square(r.A, false, 0, 0, 256, 256);
			plan(Shaded(r, ("FLOOR", 64, 64, LightBakeShaderSpace.Texel)));
			Assert.Null(group.Refusal);
			Assert.Equal((256, 256, LightBakeShaderSpace.Texel), (group.Parts[0].Width, group.Parts[0].Height, group.Parts[0].Base.ShaderSpace));
		}

		[Fact]
		public void ATextureSpaceShaderPartAtAnotherSizeRefusesTheWholeSidedef()
		{
			var r = new Rooms();
			Sidedef side = r.Shared.Front;
			r.Source.Wall(side, LightmapWallPart.Upper);
			Rooms.Texture(side, "-", "TSWIDE", "LOWER");
			LightBakeBaseResolver resolve = Shaded(r, ("TSWIDE", 128, 64, LightBakeShaderSpace.Texture), ("TS", 64, 64, LightBakeShaderSpace.Texture));
			Func<LightBakeGroup> group = () => LightTexturePlanner.Plan(r.Map, new Sector[0], new Sector[0], new[] { side }, r.Source, resolve, r.Rules).Single();
			LightBakeGroup whole = group();
			Assert.Null(whole.Refusal);
			Assert.Equal((128, 64), (whole.Parts[0].Width, whole.Parts[0].Height));

			Rooms.Texture(side, "-", "TSWIDE", "TS");
			LightBakeGroup refused = group();
			Assert.Equal(LightTexturePlanner.TextureSpaceShader, refused.Refusal);
			Assert.Empty(refused.Parts);
		}

		[Fact]
		public void ShaderRefusalsRestoreAShaderlessBakeAndOtherRefusalsKeepIt()
		{
			var info = (CodeImp.DoomBuilder.Config.ConfigurationInfo)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(CodeImp.DoomBuilder.Config.ConfigurationInfo));
			GC.SuppressFinalize(info);
			info.LinedefColorPresets = new CodeImp.DoomBuilder.GZBuilder.Data.LinedefColorPreset[0];
			typeof(MapManager).GetField("configinfo", Instance)!.SetValue(General.Map, info);
			var r = new Rooms();
			r.Source.Square(r.A, false, 0, 0, 128, 128);
			r.Source.Light = (layer, uv) => new Vector3f(0.3f * (float)uv.x, 0.3f * (float)uv.x, 0.3f * (float)uv.x);
			GeneratedPack pack = GeneratedPack.Open(Path.Combine(Path.GetTempPath(), "udb-shaderbake-" + Guid.NewGuid().ToString("N") + ".wad"));
			GeneratedManifest manifest = new GeneratedManifest();
			GeneratedUser user = new GeneratedUser("/maps/m.wad", "MAP01");
			var options = new LightTextureBakeOptions { Ceilings = false, Walls = false };
			Func<LightBakeBaseResolver, LightBakeWrite> bake = resolve =>
			{
				LightBakeScope scope = LightTextureBakeSession.Scope(options, new HashSet<int>(), new HashSet<int>());
				LightTextureBakePlan plan = LightTextureBakeSession.Plan(r.Map, r.Source, manifest, user, scope, resolve, r.Rules);
				LightTextureBakeSession.Bake(plan, Linear, CancellationToken.None, null);
				LightBakeWrite w = LightBakeWriter.Prepare(pack, manifest, r.Map, plan.Planned, plan.Baked, user, "bake", "linear", r.Rules, n => false, "");
				LightBakeWriter.Apply(w, r.Map, manifest, user, "F_SKY1", scope);
				return w;
			};

			// A bake from before shaders were carried, then the base's texture-space shader refuses the 2x floor: the base comes back
			bake(r.Resolve);
			string name = r.A.FloorTexture;
			Assert.StartsWith("LB", name);
			LightBakeWrite refused = bake(Shaded(r, ("FLOOR", 64, 64, LightBakeShaderSpace.Texture)));
			Assert.Equal(1, refused.Refused[LightTexturePlanner.TextureSpaceShader]);
			Assert.Equal(1, refused.ShaderRestored);
			Assert.Empty(refused.Edits);
			Assert.True(refused.HasChanges); // the dialog offers Apply for a restore alone
			Assert.Equal("FLOOR", r.A.FloorTexture);
			Assert.Contains("Restored to keep their shader: 1", LightTextureBakeSession.Summary(refused, 0));

			// Another refusal keeps the old bake
			bake(r.Resolve);
			Assert.Equal(name, r.A.FloorTexture);
			LightBakeBaseResolver odd = (string n, bool flat, out string refusal) => { refusal = "not opaque"; return null!; };
			LightBakeWrite kept = bake(odd);
			Assert.Equal(0, kept.ShaderRestored);
			Assert.False(kept.HasChanges);
			Assert.Equal(name, r.A.FloorTexture);

			// The same light under a texel-space shader reuses the entry and gives it the shader
			LightBakeWrite shaded = bake(Shaded(r, ("FLOOR", 64, 64, LightBakeShaderSpace.Texel)));
			Assert.Equal(name, r.A.FloorTexture);
			Assert.Empty(shaded.NewTextures);
			Assert.Equal(new[] { name }, shaded.ShaderTextures);
			Assert.Empty(shaded.StretchedTextures);
			GeneratedLight light = manifest.Find(name).Light;
			Assert.Equal(("shaders/FLOOR.fp", LightBakeShaderSpace.Texel, 2f), (light.Shader, light.ShaderSpace, light.ShaderSpeed));
			string summary = LightTextureBakeSession.Summary(shaded, 0);
			Assert.Contains("Kept the hardware shader on 1 texture(s).", summary);
			Assert.Contains("load the mod with the pack", summary);

			// A shader refusal on a bake that already carries a shader keeps it
			r.Rules.BakeStretchedShaders = true;
			LightBakeWrite stretched = bake(Shaded(r, ("FLOOR", 64, 64, LightBakeShaderSpace.Texture)));
			Assert.Equal(new[] { name }, stretched.StretchedTextures);
			Assert.Contains("(1 stretched)", LightTextureBakeSession.Summary(stretched, 0));
			r.Rules.BakeStretchedShaders = false;
			LightBakeWrite keepshader = bake(Shaded(r, ("FLOOR", 64, 64, LightBakeShaderSpace.Texture)));
			Assert.Equal(0, keepshader.ShaderRestored);
			Assert.Equal(name, r.A.FloorTexture);
		}

		// SWITCH is the only switch texture
		private static void SwitchOn(Rooms r, Sidedef sd, string mid, string high)
		{
			r.Rules.SwitchTexture = n => n == "SWITCH";
			Rooms.Texture(sd, mid, high, "-");
		}

		// B spans past A on both sides, so the shared line's back draws an upper and a lower; its upper is a switch
		private static void BackSwitch(Rooms r)
		{
			Set(r.B, "floorheight", -32);
			Set(r.B, "ceilheight", 160);
			r.Rules.SwitchTexture = n => n == "SWITCH";
			Rooms.Texture(r.Shared.Back, "-", "SWITCH", "LOWER");
		}

		[Fact]
		public void ASwitchRefusalPutsAnEarlierBakeBackToItsBase()
		{
			CloneablePresets();
			var r = new Rooms();
			Sidedef side = r.South.Front;
			r.Source.Wall(side, LightmapWallPart.Middle);
			r.Source.Light = (layer, uv) => new Vector3f(0.3f * (float)uv.x, 0.3f * (float)uv.x, 0.3f * (float)uv.x);
			Rooms.Texture(side, "SWITCH", "-", "-");
			Set(r.South, "action", 80);
			GeneratedPack pack = GeneratedPack.Open(Path.Combine(Path.GetTempPath(), "udb-switchbake-" + Guid.NewGuid().ToString("N") + ".wad"));
			GeneratedManifest manifest = new GeneratedManifest();
			GeneratedUser user = new GeneratedUser("/maps/m.wad", "MAP01");
			var options = new LightTextureBakeOptions { Floors = false, Ceilings = false };
			Func<LightBakeWrite> bake = () =>
			{
				LightBakeScope scope = LightTextureBakeSession.Scope(options, new HashSet<int>(), new HashSet<int>());
				LightTextureBakePlan plan = LightTextureBakeSession.Plan(r.Map, r.Source, manifest, user, scope, r.Resolve, r.Rules);
				LightTextureBakeSession.Bake(plan, Linear, CancellationToken.None, null);
				LightBakeWrite w = LightBakeWriter.Prepare(pack, manifest, r.Map, plan.Planned, plan.Baked, user, "bake", "linear", r.Rules, n => false, "");
				LightBakeWriter.Apply(w, r.Map, manifest, user, "F_SKY1", scope);
				return w;
			};
			Func<string> fields = () => string.Join(";", side.Fields.Keys.OrderBy(k => k).Select(k => k + "=" + side.Fields[k].Value)) + " nofakecontrast " + side.IsFlagSet("nofakecontrast");
			string before = fields();

			// Baked by a version that didn't know switches
			bake();
			Assert.StartsWith("LB", side.MiddleTexture);
			Assert.NotEqual(before, fields());

			r.Rules.SwitchTexture = n => n == "SWITCH";
			LightBakeWrite restored = bake();
			Assert.Equal(1, restored.Refused[LightTexturePlanner.Switch]);
			Assert.Equal(1, restored.SwitchRestored);
			Assert.Empty(restored.Edits);
			Assert.True(restored.HasChanges); // the dialog offers Apply for a restore alone
			Assert.Equal("SWITCH", side.MiddleTexture);
			Assert.Equal(before, fields());
			Assert.Contains("Restored so their switch flips: 1 sidedef(s).", LightTextureBakeSession.Summary(restored, 0));

			LightBakeWrite again = bake();
			Assert.Equal(0, again.SwitchRestored);
			Assert.False(again.HasChanges);
			Assert.Equal("SWITCH", side.MiddleTexture);
			Assert.DoesNotContain("Restored so their switch flips", LightTextureBakeSession.Summary(again, 0));
		}

		// A's floor (FLOOR), B's floor (FLAT2) and the south wall (WALL) are lit; FLOOR and WALL are what the terrain func maps
		private static Func<GeneratedUser, HashSet<int>, LightBakeWrite> TerrainRooms(Rooms r, GeneratedManifest manifest, string? packpath = null)
		{
			CloneablePresets();
			Set(r.B, "floortexname", "FLAT2");
			r.Source.Square(r.A, false, 0, 0, 128, 128);
			r.Source.Square(r.B, false, 128, 0, 256, 128);
			r.Source.Wall(r.South.Front, LightmapWallPart.Middle);
			r.Source.Light = (layer, uv) => new Vector3f(0.3f * (float)uv.x, 0.3f * (float)uv.x, 0.3f * (float)uv.x);
			GeneratedPack pack = GeneratedPack.Open(packpath ?? Path.Combine(Path.GetTempPath(), "udb-terrainbake-" + Guid.NewGuid().ToString("N") + ".wad"));
			return (user, sectors) =>
			{
				var options = new LightTextureBakeOptions { SelectionOnly = sectors != null, Ceilings = false };
				LightBakeScope scope = LightTextureBakeSession.Scope(options, sectors ?? new HashSet<int>(), new HashSet<int>());
				LightTextureBakePlan plan = LightTextureBakeSession.Plan(r.Map, r.Source, manifest, user, scope, r.Resolve, r.Rules);
				LightTextureBakeSession.Bake(plan, Linear, CancellationToken.None, null);
				LightBakeWrite w = LightBakeWriter.Prepare(pack, manifest, r.Map, plan.Planned, plan.Baked, user, "bake", "linear", r.Rules, n => false, "");
				if(w.HasChanges) LightBakeWriter.Apply(w, r.Map, manifest, user, "F_SKY1", scope);
				return w;
			};
		}

		private static readonly Func<string, string> Wet = n => n == "FLOOR" || n == "WALL" ? "Water" : null!;

		[Fact]
		public void ABakeCarriesTerrainAndRefreshesTheOpenMapsEntries()
		{
			var r = new Rooms();
			GeneratedManifest manifest = new GeneratedManifest();
			var bake = TerrainRooms(r, manifest);
			GeneratedUser user = new GeneratedUser("/maps/m.wad", "MAP01");
			HashSet<int> onlyB = new HashSet<int> { r.B.Index };
			// An aligned copy of the open map's carries terrain too: the light bake neither counts nor refreshes it
			GeneratedEntry aligned = new GeneratedEntry { Name = "FLOOR_01", Kind = GeneratedEntryKind.Flat, PaletteHash = "pal", SourceHash = "src",
				Recipe = GeneratedRecipe.ForFlat("FLOOR", GeneratedEntryKind.Flat, FlatOrientation.Identity, 8, 0, 64, 64, GeneratedOutputFormat.ZDoom), Terrain = "Lava" };
			aligned.AddUser(user);
			manifest.Entries.Add(aligned);

			// The floor's entry carries its terrain; the wall's base is a texture, so its entry carries nothing
			r.Rules.FloorTerrain = Wet;
			LightBakeWrite first = bake(user, null);
			Assert.Equal("Lava", aligned.Terrain);
			string afloor = r.A.FloorTexture, wall = r.South.Front.MiddleTexture;
			Assert.StartsWith("LB", afloor);
			Assert.StartsWith("LB", wall);
			Assert.Equal(("Water", "", ""), (manifest.Find(afloor).Terrain, manifest.Find(r.B.FloorTexture).Terrain, manifest.Find(wall).Terrain));
			Assert.Equal((1, 0, 0), (first.TerrainCarried, first.TerrainUpdated, first.TerrainCleared));
			Assert.Contains("TERRAIN (splashes, footclip, damage) carried to 1 light-baked texture(s).", LightTextureBakeSession.Summary(first, 0));

			// A pack baked before terrain was carried gets it from a bake that misses that floor, which keeps its bake
			foreach(GeneratedEntry e in manifest.Entries.Where(e => e.Light != null)) e.Terrain = string.Empty;
			LightBakeWrite second = bake(user, onlyB);
			Assert.NotEmpty(second.Edits);
			Assert.Equal(afloor, r.A.FloorTexture);
			Assert.Equal("Water", manifest.Find(afloor).Terrain);
			Assert.Equal((1, 1, 0), (second.TerrainCarried, second.TerrainUpdated, second.TerrainCleared));
			Assert.Contains("carried to 1 light-baked texture(s), 1 updated.", LightTextureBakeSession.Summary(second, 0));
			byte[] terrain = manifest.TerrainData();
			LightBakeWrite third = bake(user, onlyB);
			Assert.Equal(0, third.TerrainUpdated);
			Assert.Equal(terrain, manifest.TerrainData());
			Assert.DoesNotContain("updated", LightTextureBakeSession.Summary(third, 0));

			// A base that isn't loaded now keeps its terrain
			r.Rules.FloorTerrain = n => null!;
			r.Rules.BaseLoaded = n => n != "FLOOR";
			Assert.Equal(0, bake(user, onlyB).TerrainUpdated);
			Assert.Equal("Water", manifest.Find(afloor).Terrain);

			// An entry only another map uses keeps its terrain
			r.Rules.BaseLoaded = n => true;
			bake(new GeneratedUser("/maps/n.wad", "MAP01"), onlyB);
			Assert.Equal("Water", manifest.Find(afloor).Terrain);

			// With no mod's floor mappings loaded (the mod left out), a lost mapping clears nothing
			r.Rules.TerrainLoaded = () => false;
			LightBakeWrite kept = bake(user, onlyB);
			Assert.Equal(("Water", 1, 0, 0), (manifest.Find(afloor).Terrain, kept.TerrainCarried, kept.TerrainUpdated, kept.TerrainCleared));

			// A base that lost its mapping is cleared, and the summary says so
			r.Rules.TerrainLoaded = () => true;
			LightBakeWrite cleared = bake(user, onlyB);
			Assert.Equal(("", 0, 0, 1), (manifest.Find(afloor).Terrain, cleared.TerrainCarried, cleared.TerrainUpdated, cleared.TerrainCleared));
			string clearedsummary = LightTextureBakeSession.Summary(cleared, 0);
			Assert.Contains("TERRAIN removed from 1 light-baked texture(s).", clearedsummary);
			Assert.DoesNotContain("carried", clearedsummary);
		}

		[Fact]
		public void TerrainAloneIsNothingToBake()
		{
			var r = new Rooms();
			GeneratedManifest manifest = new GeneratedManifest();
			var bake = TerrainRooms(r, manifest);
			GeneratedUser user = new GeneratedUser("/maps/m.wad", "MAP01");
			bake(user, null);
			string afloor = r.A.FloorTexture;
			r.Rules.FloorTerrain = Wet;
			LightBakeWrite none = bake(user, new HashSet<int>());
			Assert.Empty(none.Edits);
			Assert.Equal(1, none.TerrainUpdated);
			Assert.False(none.HasChanges);
			Assert.Equal(afloor, r.A.FloorTexture);

			// The dialog's summary for a bake it won't write doesn't claim the terrain was carried
			string summary = LightTextureBakeSession.Summary(none, 0);
			Assert.Contains("TERRAIN changes to 1 light-baked texture(s) not written: terrain alone is nothing to bake.", summary);
			Assert.DoesNotContain("carried", summary);
			// A refused bake doesn't blame the terrain
			Assert.Contains("TERRAIN changes to 1 light-baked texture(s) not written.", LightTextureBakeSession.Summary(none, 0, "refused"));
		}

		[Fact]
		public void AnUnownedTerrainLumpInThePackBlocksTheCarryAtPrepare()
		{
			string path = Path.Combine(Path.GetTempPath(), "udb-terrainforeign-" + Guid.NewGuid().ToString("N") + ".wad");
			try
			{
				GeneratedPack.Open(path).Write(new GeneratedManifest(), null);
				byte[] own = System.Text.Encoding.ASCII.GetBytes("floor FLOOR Lava\n");
				using(var wad = new CodeImp.DoomBuilder.IO.WAD(path, false))
				{
					wad.Insert(GeneratedManifest.TERRAIN, wad.Lumps.Count, own.Length).Stream.Write(own, 0, own.Length);
					wad.WriteHeaders();
				}
				var r = new Rooms();
				GeneratedManifest manifest = new GeneratedManifest();
				var bake = TerrainRooms(r, manifest, path);
				r.Rules.FloorTerrain = Wet;
				LightBakeWrite blocked = bake(new GeneratedUser("/maps/m.wad", "MAP01"), null);
				Assert.Equal("", manifest.Find(r.A.FloorTexture).Terrain);
				Assert.Equal(0, blocked.TerrainCarried);
				string summary = LightTextureBakeSession.Summary(blocked, 0);
				Assert.Contains("Not carried: the pack has a TERRAIN lump UDB doesn't own; move it to another resource to carry terrain.", summary);
				Assert.DoesNotContain("carried to", summary);

				// So the write the summary leads to goes through and leaves the pack's own TERRAIN as it was (Rooms' bases have no hash)
				Assert.DoesNotContain(GeneratedManifest.TERRAIN, blocked.Manifest.SharedLumps);
				foreach(GeneratedEntry e in blocked.Manifest.Entries.Where(e => e.Light != null)) e.Light.BaseHash = new string('0', 64);
				GeneratedPack.Open(path).Write(blocked.Manifest, blocked.Lumps);
				using(var wad = new CodeImp.DoomBuilder.IO.WAD(path, true))
				{
					var lump = wad.FindLump(GeneratedManifest.TERRAIN);
					using(var reader = new BinaryReader(lump.GetSafeStream())) Assert.Equal(own, reader.ReadBytes(lump.Length));
				}
			}
			finally
			{
				File.Delete(path);
			}
		}

		[Fact]
		public void ATextureNamedTerrainBlocksTheCarry()
		{
			var r = new Rooms();
			GeneratedManifest manifest = new GeneratedManifest();
			manifest.Entries.Add(new GeneratedEntry { Name = GeneratedManifest.TERRAIN, Kind = GeneratedEntryKind.Composite,
				Recipe = GeneratedRecipe.Stored(GeneratedManifest.TERRAIN, GeneratedEntryKind.Composite, FlatOrientation.Identity, 0, 0, GeneratedOutputFormat.ZDoom) });
			var bake = TerrainRooms(r, manifest);
			r.Rules.FloorTerrain = Wet;
			LightBakeWrite blocked = bake(new GeneratedUser("/maps/m.wad", "MAP01"), null);
			Assert.Equal("", manifest.Find(r.A.FloorTexture).Terrain);
			Assert.Equal((0, 0), (blocked.TerrainCarried, blocked.TerrainUpdated));
			Assert.Contains("Not carried: the pack has a texture named TERRAIN; rename it to carry terrain.", LightTextureBakeSession.Summary(blocked, 0));
			Assert.DoesNotContain(GeneratedManifest.TERRAIN, manifest.SharedLumps);
		}

		private static Linedef EastOfB(Rooms r) { return r.Map.Linedefs.Single(l => l.Start.Position.x == 256 && l.End.Position.x == 256); }

		// South carries the special, West has line ID 9
		private static void LineId(Rooms r, int action)
		{
			Set(r.South, "action", action);
			r.South.Args[0] = 9;
			r.West.Tags = new List<int> { 9 };
		}

		// A lit 32x32 square loop inside room A whose first line is Polyobj_StartLine; with a branch, a dead-end
		// bar leaves the second vertex before the loop goes on, so a single chain walk would stop there.
		private static void Polyobject(Rooms r, bool branch)
		{
			Vertex[] p = new[] { new Vector2D(32, 32), new Vector2D(64, 32), new Vector2D(64, 64), new Vector2D(32, 64), new Vector2D(48, 48) }.Select(r.Map.CreateVertex).ToArray();
			for(int i = 0; i < 4; i++)
			{
				if(i == 1 && branch) r.Source.Wall(r.Line(p[1], p[4], r.A, null).Front, LightmapWallPart.Middle);
				Linedef l = r.Line(p[i], p[(i + 1) % 4], r.A, null);
				r.Source.Wall(l.Front, LightmapWallPart.Middle);
				if(i == 0) Set(l, "action", 1);
			}
		}
	}
}
