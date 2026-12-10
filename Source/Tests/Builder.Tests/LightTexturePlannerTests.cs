using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Types;
using System.Reflection;

namespace Builder.Tests
{
	[Collection("GeneralStatics")]
	public class LightTexturePlannerTests : IDisposable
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

			// A square from (x0, y0) to (x1, y1) as two triangles, atlas uv over the unit square
			public void Square(Sector s, bool ceiling, double x0, double y0, double x1, double y1)
			{
				var p = new[] { new Vector2D(x0, y0), new Vector2D(x0, y1), new Vector2D(x1, y1), new Vector2D(x0, y0), new Vector2D(x1, y1), new Vector2D(x1, y0) };
				Flats[(s.Index, ceiling)] = new LightmapFlat
				{
					Positions = p,
					Lightmap = p.SelectMany(v => new[] { (float)((v.x - x0) / (x1 - x0)), (float)((v.y - y0) / (y1 - y0)), 1f }).ToArray(),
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

			private Sector Sector(int floor, int ceil, int light)
			{
				Sector s = Map.CreateSector();
				Set(s, "floorheight", floor);
				Set(s, "ceilheight", ceil);
				Set(s, "brightness", light);
				Set(s, "floortexname", "FLOOR");
				Set(s, "ceiltexname", "CEIL");
				return s;
			}

			private Linedef Line(Vertex a, Vertex b, Sector front, Sector? back)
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
				return name == "ODD" ? null! : new LightBakeBase(name, 64, name == "TALL" ? 72 : 64);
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
				("slope beside", r => { Set(r.Shared, "action", 181); }, r => r.Group(r.Shared.Front), LightTexturePlanner.Slope),
				("scaled part", r => Field(r.Shared.Front.Fields, "scalex_top", 2.0), r => r.Group(r.Shared.Front), LightTexturePlanner.ScaledPart),
				("wall light transfer", r => { Set(r.South, "action", 16); r.South.Args[0] = 7; r.West.Tags = new List<int> { 7 }; }, r => r.Group(r.West.Front), LightTexturePlanner.WallLightTransfer),
				("72-high base on a wall that fits", r => Rooms.Texture(r.West.Front, "TALL", "-", "-"), r => r.Group(r.West.Front), null),
				("72-high base on a wrapping wall", r => { Rooms.Texture(r.West.Front, "TALL", "-", "-"); Set(r.West.Front, "offsety", 20); }, r => r.Group(r.West.Front), LightTexturePlanner.NoSize),
			};
			var failures = new List<string>();
			foreach(var c in cases)
			{
				var r = new Rooms();
				r.Rules.SectorTagArgument = (action, arg) => action == 12 && arg == 0;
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
	}
}
