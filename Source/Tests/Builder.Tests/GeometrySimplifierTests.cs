using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Types;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Builder.Tests
{
	// Swaps General.map, so it must not run beside other tests that do
	[Collection("GeneralStatics")]
	public class GeometrySimplifierTests
	{
		private const BindingFlags PRIVATE = BindingFlags.NonPublic | BindingFlags.Instance;

		// As MapQueryTests' fake map, plus a 2D renderer shell: Sector.Dispose frees its surfaces
		private sealed class FakeMap : IDisposable
		{
			private readonly object previousmap;

			public FakeMap()
			{
				FieldInfo field = typeof(General).GetField("map", BindingFlags.NonPublic | BindingFlags.Static)!;
				previousmap = field.GetValue(null);
				var map = (MapManager)RuntimeHelpers.GetUninitializedObject(typeof(MapManager));
				GC.SuppressFinalize(map);
				var io = RuntimeHelpers.GetUninitializedObject(typeof(UniversalMapSetIO));
				typeof(MapManager).GetField("io", PRIVATE)!.SetValue(map, io);
				typeof(MapManager).GetField("maploading", PRIVATE)!.SetValue(map, true);
				var renderer = (Renderer2D)RuntimeHelpers.GetUninitializedObject(typeof(Renderer2D));
				GC.SuppressFinalize(renderer);
				var surfaces = RuntimeHelpers.GetUninitializedObject(typeof(SurfaceManager));
				GC.SuppressFinalize(surfaces);
				typeof(Renderer2D).GetField("surfaces", PRIVATE)!.SetValue(renderer, surfaces);
				typeof(MapManager).GetField("renderer2d", PRIVATE)!.SetValue(map, renderer);
				field.SetValue(null, map);
			}

			public void Dispose()
			{
				typeof(General).GetField("map", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, previousmap);
			}
		}

		private static void SetField(object o, string name, object value)
		{
			Type? t = o.GetType();
			while(t != null)
			{
				FieldInfo? f = t.GetField(name, PRIVATE);
				if(f != null) { f.SetValue(o, value); return; }
				t = t.BaseType;
			}
			throw new MissingFieldException(o.GetType().Name, name);
		}

		private static void Flag(Linedef l, string flag) { ((Dictionary<string, bool>)typeof(Linedef).GetField("flags", PRIVATE)!.GetValue(l)!)[flag] = true; }
		private static void Flag(Sidedef s, string flag) { ((Dictionary<string, bool>)typeof(Sidedef).GetField("flags", PRIVATE)!.GetValue(s)!)[flag] = true; }
		private static void Action(Linedef l, int action) { SetField(l, "action", action); }
		private static void OffsetX(Sidedef s, int x) { SetField(s, "offsetx", x); }
		private static void FloatField(MapElement e, string key, double value) { e.Fields[key] = new UniValue(UniversalType.Float, value); }

		// Builds sectors from clockwise outlines; an edge already drawn the other way gets the new sector as its back
		private sealed class Geo
		{
			public readonly MapSet Map = new MapSet();
			private readonly Dictionary<(double, double), Vertex> vertices = new Dictionary<(double, double), Vertex>();

			public Vertex V(double x, double y)
			{
				if(!vertices.TryGetValue((x, y), out Vertex? v)) vertices[(x, y)] = v = Map.CreateVertex(new Vector2D(x, y));
				return v;
			}

			public Linedef? Find(Vertex a, Vertex b)
			{
				return Map.Linedefs.FirstOrDefault(l => (l.Start == a && l.End == b) || (l.Start == b && l.End == a));
			}

			public Linedef Line(Vertex a, Vertex b, Sector front, Sector? back = null, string mid = "WALL")
			{
				Linedef l = Map.CreateLinedef(a, b);
				Sidedef f = Map.CreateSidedef(l, true, front);
				if(back == null) f.SetTextureMid(mid);
				else { Map.CreateSidedef(l, false, back); Flag(l, "twosided"); }
				return l;
			}

			public Sector Room(params (double x, double y)[] points)
			{
				Sector s = Map.CreateSector();
				s.SetFloorTexture("FLOOR");
				s.SetCeilTexture("CEIL");
				for(int i = 0; i < points.Length; i++)
				{
					Vertex a = V(points[i].x, points[i].y), b = V(points[(i + 1) % points.Length].x, points[(i + 1) % points.Length].y);
					Linedef? existing = Find(a, b);
					if(existing == null) { Line(a, b, s); continue; }
					existing.Front.SetTextureMid("-");
					Map.CreateSidedef(existing, false, s);
					Flag(existing, "twosided");
				}
				return s;
			}

			// Clockwise rectangle
			public Sector Rect(double x0, double y0, double x1, double y1)
			{
				return Room((x0, y0), (x0, y1), (x1, y1), (x1, y0));
			}
		}

		private static SimplifyOptions Options(bool vertices = true, bool sectors = true, bool aligned = true)
		{
			return new SimplifyOptions
			{
				Vertices = vertices, Sectors = sectors, RequireAlignedOffsets = aligned,
				DoubleSidedFlag = "twosided",
				NeutralLineFlags = new HashSet<string> { "twosided", "dontpegtop", "dontpegbottom", "dontdraw" },
				// 64 wide, so walls left at offset 0 line up as they do in the editor
				TextureWidth = name => 64,
			};
		}

		// Applies the plan and checks its counts against the map's element count deltas
		private static void ApplyAndCheck(MapSet map, SimplifyPlan plan)
		{
			int v = map.Vertices.Count, l = map.Linedefs.Count, sd = map.Sidedefs.Count, s = map.Sectors.Count;
			GeometrySimplifier.Apply(plan);
			Assert.Equal(plan.RemovedVertices, v - map.Vertices.Count);
			Assert.Equal(plan.RemovedLinedefs, l - map.Linedefs.Count);
			Assert.Equal(plan.RemovedSidedefs, sd - map.Sidedefs.Count);
			Assert.Equal(plan.RemovedSectors, s - map.Sectors.Count);
			foreach(Linedef line in map.Linedefs)
			{
				Assert.False(line.Start == line.End, "zero-length line " + line.Index);
				if(line.Front != null && line.Back != null) Assert.False(line.Front.Sector == line.Back.Sector, "line " + line.Index + " has one sector on both sides");
			}
		}

		// Square room 0..128 whose bottom wall is split at (64, 0): lines 3 (128,0)-(64,0) and 4 (64,0)-(0,0)
		private static Geo SplitRoom(double midy = 0)
		{
			Geo g = new Geo();
			g.Room((0, 0), (0, 128), (128, 128), (128, 0), (64, midy));
			return g;
		}

		private static SimplifyPlan Run(Geo g, SimplifyOptions o, SimplifyScope? scope = null)
		{
			return GeometrySimplifier.Analyze(g.Map, scope!, o);
		}

		#region ================== Vertex pass

		[Fact]
		public void Vertex_StraightPlain_Dissolved()
		{
			using(new FakeMap())
			{
				Geo g = SplitRoom();
				Linedef l3 = g.Map.Linedefs.ElementAt(3);
				SimplifyPlan p = Run(g, Options());
				Assert.Single(p.VerticesToDissolve);
				Assert.Equal(g.V(64, 0), p.VerticesToDissolve[0]);
				Assert.Equal(1, p.RemovedLinedefs);
				Assert.Equal(1, p.RemovedSidedefs);
				ApplyAndCheck(g.Map, p);
				Assert.Equal(4, g.Map.Linedefs.Count);
				Assert.Equal(new Vector2D(0, 0), l3.End.Position);
			}
		}

		[Fact]
		public void Vertex_Kept_WhenItChangesSomething()
		{
			using(new FakeMap())
			{
				var cases = new (string name, Action<Geo> setup)[]
				{
					("texture", g => g.Map.Linedefs.ElementAt(4).Front.SetTextureMid("OTHER")),
					("line flag", g => Flag(g.Map.Linedefs.ElementAt(4), "dontpegbottom")),
					("side flag", g => Flag(g.Map.Linedefs.ElementAt(4).Front, "lightabsolute")),
					("action", g => Action(g.Map.Linedefs.ElementAt(4), 80)),
					("vertex height", g => g.V(64, 0).ZFloor = 8),
					("vertex field", g => FloatField(g.V(64, 0), "user_x", 1)),
					("third line", g => g.Line(g.V(64, 0), g.V(64, 32), g.Map.Sectors.First(), g.Map.Sectors.First())),
					("broken offsets", g => OffsetX(g.Map.Linedefs.ElementAt(4).Front, 5)),
				};
				List<string> failures = new List<string>();
				foreach(var c in cases)
				{
					Geo g = SplitRoom();
					c.setup(g);
					if(Run(g, Options()).VerticesToDissolve.Contains(g.V(64, 0))) failures.Add(c.name);
				}
				Geo bent = SplitRoom(8);
				if(Run(bent, Options()).VerticesToDissolve.Count != 0) failures.Add("bent");
				Assert.True(failures.Count == 0, "dissolved: " + string.Join(", ", failures));
			}
		}

		[Fact]
		public void Vertex_TriangleCollapse_Kept()
		{
			using(new FakeMap())
			{
				Geo g = new Geo();
				Sector s = g.Map.CreateSector();
				g.Line(g.V(0, 0), g.V(64, 0), s);
				g.Line(g.V(64, 0), g.V(128, 0), s);
				g.Line(g.V(128, 0), g.V(0, 0), s);
				Assert.Empty(Run(g, Options()).VerticesToDissolve);
			}
		}

		[Fact]
		public void Vertex_SlopedTriangleLeftBehind_Kept()
		{
			using(new FakeMap())
			{
				// A triangle with a midpoint on its long side; a dissolve makes it a 3-sided sector
				Geo control = new Geo();
				control.Room((0, 0), (0, 128), (64, 64), (128, 0));
				Assert.Single(Run(control, Options(aligned: false)).VerticesToDissolve);

				Geo g = new Geo();
				g.Room((0, 0), (0, 128), (64, 64), (128, 0));
				g.V(0, 0).ZFloor = 16;
				Assert.Empty(Run(g, Options(aligned: false)).VerticesToDissolve);
			}
		}

		[Fact]
		public void Vertex_RunOfThree_FirstOffsetKept()
		{
			using(new FakeMap())
			{
				// Bottom wall 128 -> 0 in four 32-unit lines; line 0 is the last in texture direction
				Geo g = new Geo();
				g.Room((32, 0), (0, 0), (0, 128), (128, 128), (128, 0), (96, 0), (64, 0));
				Linedef[] l = g.Map.Linedefs.ToArray();
				OffsetX(l[4].Front, 10);
				OffsetX(l[5].Front, 42);
				OffsetX(l[6].Front, 74);
				OffsetX(l[0].Front, 106);
				SimplifyPlan p = Run(g, Options());
				Assert.Equal(3, p.VerticesToDissolve.Count);
				ApplyAndCheck(g.Map, p);
				Assert.Equal(4, g.Map.Linedefs.Count);
				Assert.Equal(new Vector2D(128, 0), l[0].Start.Position);
				Assert.Equal(new Vector2D(0, 0), l[0].End.Position);
				Assert.Equal(10, l[0].Front.OffsetX);

				// The length limit stops the run part way
				Geo h = new Geo();
				h.Room((32, 0), (0, 0), (0, 128), (128, 128), (128, 0), (96, 0), (64, 0));
				SimplifyOptions o = Options(aligned: false);
				o.MaxLineLength = 64;
				p = Run(h, o);
				Assert.Equal(2, p.VerticesToDissolve.Count);
				ApplyAndCheck(h.Map, p);
			}
		}

		[Fact]
		public void Vertex_OffsetAlignment()
		{
			using(new FakeMap())
			{
				// Line 3 starts the bottom wall's texture, line 4 continues it 64 units later
				var cases = new (string name, int second, int width, bool aligned, bool dissolved)[]
				{
					("continuous", 64, 0, true, true),
					("broken", 70, 0, true, false),
					("broken, option off", 70, 0, false, true),
					("continuous modulo width", 64 + 128, 64, true, true),
					("off by a width, width unknown", 64 + 128, 0, true, false),
				};
				List<string> failures = new List<string>();
				foreach(bool perpart in new[] { false, true })
				{
					foreach(var c in cases)
					{
						Geo g = SplitRoom();
						Sidedef second = g.Map.Linedefs.ElementAt(4).Front;
						if(perpart) FloatField(second, "offsetx_mid", c.second); else OffsetX(second, c.second);
						SimplifyOptions o = Options(aligned: c.aligned);
						o.TextureWidth = name => c.width;
						if(Run(g, o).VerticesToDissolve.Count == 1 != c.dissolved) failures.Add((perpart ? "offsetx_mid " : "") + c.name);
					}
				}

				// A part with no texture doesn't count
				Geo u = SplitRoom();
				FloatField(u.Map.Linedefs.ElementAt(4).Front, "offsetx_top", 13);
				if(Run(u, Options()).VerticesToDissolve.Count != 1) failures.Add("unset top texture");

				// A scaled part compares without the modulo
				Geo s = SplitRoom();
				OffsetX(s.Map.Linedefs.ElementAt(4).Front, 64 + 128);
				FloatField(s.Map.Linedefs.ElementAt(3).Front, "scalex_mid", 2);
				FloatField(s.Map.Linedefs.ElementAt(4).Front, "scalex_mid", 2);
				SimplifyOptions so = Options();
				so.TextureWidth = name => 64;
				if(Run(s, so).VerticesToDissolve.Count != 0) failures.Add("scaled");
				Assert.True(failures.Count == 0, string.Join("; ", failures));
			}
		}

		// Two rooms with different floors; their shared wall x = 64 is split at (64, 32)
		private static (Geo g, Linedef upper, Linedef lower) SplitSharedWall()
		{
			Geo g = new Geo();
			g.Room((0, 0), (0, 64), (64, 64), (64, 32), (64, 0));
			Sector b = g.Room((64, 0), (64, 32), (64, 64), (128, 64), (128, 0));
			b.FloorHeight = 16;
			return (g, g.Find(g.V(64, 64), g.V(64, 32))!, g.Find(g.V(64, 32), g.V(64, 0))!);
		}

		[Fact]
		public void Vertex_BackSideOffsetsComeFromTheOtherLine()
		{
			using(new FakeMap())
			{
				var (g, upper, lower) = SplitSharedWall();
				Assert.True(upper.Index < lower.Index);
				// The back side's texture runs bottom to top, so the lower line starts it
				upper.Back.SetTextureLow("STEP");
				lower.Back.SetTextureLow("STEP");
				OffsetX(lower.Back, 5);
				FloatField(lower.Back, "offsetx_bottom", 3);
				OffsetX(upper.Back, 40);
				SimplifyOptions o = Options();
				o.TextureWidth = name => 0;
				SimplifyPlan p = Run(g, o);
				Assert.Equal(new[] { g.V(64, 32) }, p.VerticesToDissolve);
				ApplyAndCheck(g.Map, p);
				Assert.Equal(5, upper.Back.OffsetX);
				Assert.Equal(3.0, upper.Back.Fields.GetValue("offsetx_bottom", 0.0));
				Assert.Equal(new Vector2D(64, 0), upper.End.Position);

				// Broken back-side continuity keeps it
				var (h, hu, hl) = SplitSharedWall();
				hu.Back.SetTextureLow("STEP");
				hl.Back.SetTextureLow("STEP");
				OffsetX(hu.Back, 40);
				Assert.Empty(Run(h, o).VerticesToDissolve);

				// Reversed direction would want 40 + 32 on the lower line: kept
				var (r, ru, rl) = SplitSharedWall();
				ru.Back.SetTextureLow("STEP");
				rl.Back.SetTextureLow("STEP");
				OffsetX(rl.Back, 72);
				OffsetX(ru.Back, 40);
				Assert.Empty(Run(r, o).VerticesToDissolve);
			}
		}

		[Fact]
		public void Vertex_OpposedLineDirections_Dissolved()
		{
			using(new FakeMap())
			{
				Geo g = new Geo();
				Sector a = g.Map.CreateSector(), b = g.Map.CreateSector();
				b.FloorHeight = 16;
				g.Line(g.V(64, 64), g.V(64, 32), a, b);
				g.Line(g.V(64, 0), g.V(64, 32), b, a);
				SimplifyPlan p = Run(g, Options());
				Assert.Single(p.VerticesToDissolve);
				ApplyAndCheck(g.Map, p);
				Linedef kept = g.Map.Linedefs.First();
				Assert.Equal(a, kept.Front.Sector);
				Assert.Equal(b, kept.Back.Sector);

				// Opposed lines with textures on both sides: each side takes its offsets from the line that starts its run
				Geo t = new Geo();
				Sector ta = t.Map.CreateSector(), tb = t.Map.CreateSector();
				tb.FloorHeight = 16;
				Linedef up = t.Line(t.V(64, 64), t.V(64, 32), ta, tb);
				Linedef down = t.Line(t.V(64, 0), t.V(64, 32), tb, ta);
				foreach(Sidedef sd in new[] { up.Front, up.Back, down.Front, down.Back }) sd.SetTextureLow("STEP");
				// West side (ta) runs top to bottom: up.Front first. East side (tb) runs bottom to top: down.Front first.
				OffsetX(up.Front, 7);
				OffsetX(down.Back, 39);
				OffsetX(down.Front, 11);
				FloatField(down.Front, "offsetx_bottom", 2);
				OffsetX(up.Back, 45);
				SimplifyOptions wo = Options();
				wo.TextureWidth = name => 0;
				p = Run(t, wo);
				Assert.Single(p.VerticesToDissolve);
				ApplyAndCheck(t.Map, p);
				Assert.Equal(7, up.Front.OffsetX);
				Assert.Equal(11, up.Back.OffsetX);
				Assert.Equal(2.0, up.Back.Fields.GetValue("offsetx_bottom", 0.0));

				// Swapped sectors on the second line: the sides no longer match
				Geo h = new Geo();
				Sector c = h.Map.CreateSector(), d = h.Map.CreateSector();
				d.FloorHeight = 16;
				h.Line(h.V(64, 64), h.V(64, 32), c, d);
				h.Line(h.V(64, 0), h.V(64, 32), c, d);
				Assert.Empty(Run(h, Options()).VerticesToDissolve);
			}
		}

		#endregion

		#region ================== Sector pass

		[Fact]
		public void Sector_TwoIdenticalRooms_Joined()
		{
			using(new FakeMap())
			{
				Geo g = new Geo();
				Sector a = g.Rect(0, 0, 64, 64);
				Sector b = g.Rect(64, 0, 128, 64);
				SimplifyPlan p = Run(g, Options(vertices: false));
				Assert.Single(p.LinesToRemove);
				Assert.Single(p.SectorGroups);
				Assert.Equal(new[] { a, b }, p.SectorGroups[0]);
				Assert.Equal(2, p.RemovedSidedefs);
				Assert.Equal(0, p.RemovedVertices);
				ApplyAndCheck(g.Map, p);
				Assert.Single(g.Map.Sectors);
				Assert.Equal(6, g.Map.Sidedefs.Count);

				// Both passes: the join leaves (64, 0) and (64, 64) straight, and they go in the same plan
				Geo h = new Geo();
				h.Rect(0, 0, 64, 64);
				h.Rect(64, 0, 128, 64);
				p = Run(h, Options());
				Assert.Equal(2, p.VerticesToDissolve.Count);
				ApplyAndCheck(h.Map, p);
				Assert.Equal(4, h.Map.Linedefs.Count);
			}
		}

		[Fact]
		public void Sector_Kept_WhenItChangesSomething()
		{
			using(new FakeMap())
			{
				var cases = new (string name, Action<Geo, Sector, Sector, Linedef> setup)[]
				{
					("height", (g, a, b, l) => b.FloorHeight = 8),
					("ceiling", (g, a, b, l) => b.CeilHeight = 8),
					("flat", (g, a, b, l) => b.SetFloorTexture("OTHER")),
					("brightness", (g, a, b, l) => b.Brightness = 100),
					("tag on one", (g, a, b, l) => b.Tags = new List<int> { 5 }),
					("equal tags", (g, a, b, l) => { a.Tags = new List<int> { 5 }; b.Tags = new List<int> { 5 }; }),
					("flag", (g, a, b, l) => b.SetFlag("noattack", true)),
					("secret on both", (g, a, b, l) => { a.SetFlag("secret", true); b.SetFlag("secret", true); }),
					("field", (g, a, b, l) => FloatField(b, "lightfloor", 16)),
					("slope", (g, a, b, l) => b.FloorSlope = new Vector3D(0, 0.1, 1)),
					("effect on both", (g, a, b, l) => { a.Effect = 1; b.Effect = 1; }),
					("blocking line flag", (g, a, b, l) => Flag(l, "blocksound")),
					("no two-sided flag", (g, a, b, l) => ((Dictionary<string, bool>)typeof(Linedef).GetField("flags", PRIVATE)!.GetValue(l)!).Clear()),
					("line texture", (g, a, b, l) => l.Back.SetTextureLow("STEP")),
					("line action", (g, a, b, l) => Action(l, 1)),
					("line tag", (g, a, b, l) => l.Tags = new List<int> { 3 }),
					("line field", (g, a, b, l) => FloatField(l, "user_x", 1)),
					("action line in front", (g, a, b, l) => Action(g.Find(g.V(0, 0), g.V(0, 64))!, 11)),
					("vertex height", (g, a, b, l) => g.V(128, 0).ZCeiling = 100),
				};
				List<string> failures = new List<string>();
				foreach(var c in cases)
				{
					Geo g = new Geo();
					Sector a = g.Rect(0, 0, 64, 64), b = g.Rect(64, 0, 128, 64);
					c.setup(g, a, b, g.Find(g.V(64, 0), g.V(64, 64))!);
					if(Run(g, Options(vertices: false)).SectorGroups.Count != 0) failures.Add(c.name);
				}
				Assert.True(failures.Count == 0, "joined: " + string.Join(", ", failures));
			}
		}

		[Fact]
		public void Sector_BackOfActionLine_Kept()
		{
			using(new FakeMap())
			{
				// A door line from C into A: A stays apart from its twin B
				Geo g = new Geo();
				Sector c = g.Rect(-64, 0, 0, 64);
				g.Rect(0, 0, 64, 64);
				g.Rect(64, 0, 128, 64);
				c.FloorHeight = 24;
				Linedef door = g.Find(g.V(0, 0), g.V(0, 64))!;
				Assert.Equal(c, door.Front.Sector);
				Action(door, 1);
				Assert.Empty(Run(g, Options(vertices: false)).SectorGroups);
			}
		}

		[Fact]
		public void Sector_OneFlaggedOfTwoSharedLines_NothingRemoved()
		{
			using(new FakeMap())
			{
				Geo g = new Geo();
				g.Room((0, 0), (0, 64), (64, 64), (64, 32), (64, 0));
				g.Room((64, 0), (64, 32), (64, 64), (128, 64), (128, 0));
				Flag(g.Find(g.V(64, 32), g.V(64, 0))!, "blocksound");
				SimplifyPlan p = Run(g, Options(vertices: false));
				Assert.Empty(p.LinesToRemove);
				Assert.True(p.IsEmpty);
			}
		}

		[Fact]
		public void Sector_MidpointOnSharedBoundary_Counted()
		{
			using(new FakeMap())
			{
				Geo g = new Geo();
				g.Room((0, 0), (0, 64), (64, 64), (64, 32), (64, 0));
				g.Room((64, 0), (64, 32), (64, 64), (128, 64), (128, 0));
				SimplifyPlan p = Run(g, Options(vertices: false));
				Assert.Equal(2, p.LinesToRemove.Count);
				Assert.Equal(1, p.RemovedVertices);
				ApplyAndCheck(g.Map, p);
			}
		}

		[Fact]
		public void Sector_BlockedTriple_OnlyOneUnion()
		{
			using(new FakeMap())
			{
				// A on the left, B top right, C bottom right; the A-C line blocks sound
				Geo g = new Geo();
				Sector a = g.Room((0, 0), (0, 128), (64, 128), (64, 64), (64, 0));
				Sector b = g.Rect(64, 64, 128, 128);
				Sector c = g.Rect(64, 0, 128, 64);
				Flag(g.Find(g.V(64, 64), g.V(64, 0))!, "blocksound");
				SimplifyPlan p = Run(g, Options(vertices: false));
				Assert.Single(p.SectorGroups);
				Assert.Equal(new[] { a, b }, p.SectorGroups[0]);
				Assert.Single(p.LinesToRemove);
				ApplyAndCheck(g.Map, p);
				Assert.Equal(2, g.Map.Sectors.Count);
			}
		}

		[Fact]
		public void Sector_ThreeInARow_LowestIndexSurvives()
		{
			using(new FakeMap())
			{
				Geo g = new Geo();
				Sector c = g.Rect(128, 0, 192, 64);
				Sector a = g.Rect(0, 0, 64, 64);
				Sector b = g.Rect(64, 0, 128, 64);
				SimplifyPlan p = Run(g, Options(vertices: false));
				Assert.Single(p.SectorGroups);
				Assert.Equal(c, p.SectorGroups[0][0]);
				Assert.Equal(3, p.SectorGroups[0].Count);
				ApplyAndCheck(g.Map, p);
				Assert.Single(g.Map.Sectors);
				Assert.False(c.IsDisposed);
			}
		}

		[Fact]
		public void Sector_IslandInsideItsTwin_BothIndexOrders()
		{
			using(new FakeMap())
			{
				foreach(bool islandfirst in new[] { false, true })
				{
					Geo g = new Geo();
					Sector outer, island;
					if(islandfirst)
					{
						island = g.Rect(64, 64, 128, 128);
						outer = g.Rect(0, 0, 256, 256);
					}
					else
					{
						outer = g.Rect(0, 0, 256, 256);
						island = g.Rect(64, 64, 128, 128);
					}
					// The island's outline, drawn with the island in front, faces the outer sector behind
					foreach(Linedef l in g.Map.Linedefs.Where(l => l.Front.Sector == island).ToList())
					{
						l.Front.SetTextureMid("-");
						g.Map.CreateSidedef(l, false, outer);
						Flag(l, "twosided");
					}
					SimplifyPlan p = Run(g, Options());
					Assert.Equal(4, p.LinesToRemove.Count);
					Assert.Equal(4, p.RemovedVertices);
					ApplyAndCheck(g.Map, p);
					Assert.Single(g.Map.Sectors);
					Assert.Equal(4, g.Map.Linedefs.Count);
				}
			}
		}

		[Fact]
		public void Sector_JoinThatLeavesADanglingVertex_Kept()
		{
			using(new FakeMap())
			{
				// A line inside the outer room hangs off an island corner, which would be left with one line
				Geo g = new Geo();
				Sector outer = g.Rect(0, 0, 256, 256);
				Sector island = g.Rect(64, 64, 128, 128);
				foreach(Linedef l in g.Map.Linedefs.Where(l => l.Front.Sector == island).ToList())
				{
					l.Front.SetTextureMid("-");
					g.Map.CreateSidedef(l, false, outer);
					Flag(l, "twosided");
				}
				g.Line(g.V(64, 64), g.V(32, 32), outer, outer);
				Assert.Empty(Run(g, Options()).SectorGroups);
			}
		}

		[Fact]
		public void UnknownRawFlagBits_KeepLinesAndVertices()
		{
			using(new FakeMap())
			{
				SimplifyOptions o = Options();
				o.KnownRawFlags = 4 | 8 | 16 | 128;
				Geo g = new Geo();
				g.Rect(0, 0, 64, 64);
				g.Rect(64, 0, 128, 64);
				SetField(g.Find(g.V(64, 0), g.V(64, 64))!, "rawflags", (ushort)(4 | 512));
				Assert.Empty(Run(g, o).SectorGroups);

				Geo v = SplitRoom();
				SetField(v.Map.Linedefs.ElementAt(4), "rawflags", (ushort)1024);
				Assert.Empty(Run(v, o).VerticesToDissolve);
				SetField(v.Map.Linedefs.ElementAt(3), "rawflags", (ushort)1024);
				Assert.Single(Run(v, o).VerticesToDissolve);
			}
		}

		#endregion

		#region ================== Scope

		[Fact]
		public void Scope_OneRoomOfThree()
		{
			using(new FakeMap())
			{
				// Rooms 0-1 and 1-2 are both joinable; the scope holds only the 0-1 line and room 0's vertices
				Geo g = new Geo();
				Sector a = g.Rect(0, 0, 64, 64);
				g.Rect(64, 0, 128, 64);
				g.Rect(128, 0, 192, 64);
				SimplifyPlan whole = Run(g, Options());
				Assert.Equal(2, whole.LinesToRemove.Count);

				SimplifyScope scope = new SimplifyScope
				{
					Lines = new HashSet<Linedef> { g.Find(g.V(64, 0), g.V(64, 64))! },
					Vertices = new HashSet<Vertex>(a.Sidedefs.SelectMany(sd => new[] { sd.Line.Start, sd.Line.End })),
				};
				SimplifyPlan part = Run(g, Options(), scope);
				Assert.Single(part.LinesToRemove);
				Assert.Equal(2, part.VerticesToDissolve.Count);
				ApplyAndCheck(g.Map, part);
				Assert.Equal(2, g.Map.Sectors.Count);
			}
		}

		#endregion
	}
}
