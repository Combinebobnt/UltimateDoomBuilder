using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Builder.Tests
{
	// The fast paths for sectors with many holes or islands must give upstream's triangulation bit for bit
	[Collection("GeneralStatics")]
	public class TriangulationIslandTests
	{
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
				typeof(MapManager).GetField("io", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(map, io);
				typeof(MapManager).GetField("maploading", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(map, true);
				field.SetValue(null, map);
			}

			public void Dispose()
			{
				typeof(General).GetField("map", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, previousmap);
			}
		}

		// One sector; vertices keyed by their bits, so -0.0 and 0.0 stay two vertices
		private sealed class Geo
		{
			public readonly MapSet Map = new MapSet();
			public readonly Sector S;
			private readonly Dictionary<(long, long), Vertex> vertices = new Dictionary<(long, long), Vertex>();

			public Geo() { S = Map.CreateSector(); }

			public Vertex V(double x, double y)
			{
				var key = (BitConverter.DoubleToInt64Bits(x), BitConverter.DoubleToInt64Bits(y));
				if(!vertices.TryGetValue(key, out Vertex? v)) vertices[key] = v = Map.CreateVertex(new Vector2D(x, y));
				return v;
			}

			public void Line(double x0, double y0, double x1, double y1, bool front = true)
			{
				Linedef l = Map.CreateLinedef(V(x0, y0), V(x1, y1));
				Map.CreateSidedef(l, front, S);
			}

			public void Loop(params (double x, double y)[] p)
			{
				for(int i = 0; i < p.Length; i++) Line(p[i].x, p[i].y, p[(i + 1) % p.Length].x, p[(i + 1) % p.Length].y);
			}

			// Clockwise: the sector is inside
			public void Room(double x0, double y0, double x1, double y1) { Loop((x0, y0), (x0, y1), (x1, y1), (x1, y0)); }

			// Counter-clockwise: the sector is outside
			public void Hole(double x0, double y0, double x1, double y1) { Loop((x0, y0), (x1, y0), (x1, y1), (x0, y1)); }

			// Star-shaped loop of n vertices around (cx, cy), counter-clockwise unless cw
			public void Star(Random r, double cx, double cy, double radius, int n, bool cw)
			{
				var p = new (double x, double y)[n];
				for(int i = 0; i < n; i++)
				{
					double a = 2 * Math.PI * (cw ? n - i : i) / n;
					double d = radius * (0.8 + 0.2 * r.NextDouble());
					p[i] = (cx + d * Math.Cos(a), cy + d * Math.Sin(a));
				}
				Loop(p);
			}
		}

		private sealed class Result
		{
			public int[] Islands = new int[0];
			public long[] Bits = new long[0];
			public Sidedef?[] Sides = new Sidedef?[0];
			public string? Error;
		}

		private enum Mode { Reference, Forced, LowThresholds }

		private static Result Run(Sector s, Mode mode)
		{
			bool? force = Triangulation.ForceFastPaths;
			int a = Triangulation.FastTracePasses, b = Triangulation.FastTreePolygons, c = Triangulation.FastCutHoles, d = Triangulation.FastReflexes;
			try
			{
				Triangulation.ForceFastPaths = mode == Mode.Reference ? false : mode == Mode.Forced ? true : (bool?)null;
				if(mode == Mode.LowThresholds)
				{
					Triangulation.FastTracePasses = 2;
					Triangulation.FastTreePolygons = 3;
					Triangulation.FastCutHoles = 1;
					Triangulation.FastReflexes = 4;
				}
				Triangulation t;
				try { t = Triangulation.Create(s); }
				catch(Exception ex) { return new Result { Error = ex.GetType().FullName }; }
				var r = new Result { Islands = t.IslandVertices.ToArray(), Sides = t.Sidedefs.ToArray() };
				r.Bits = new long[t.Vertices.Count * 2];
				for(int i = 0; i < t.Vertices.Count; i++)
				{
					r.Bits[2 * i] = BitConverter.DoubleToInt64Bits(t.Vertices[i].x);
					r.Bits[2 * i + 1] = BitConverter.DoubleToInt64Bits(t.Vertices[i].y);
				}
				return r;
			}
			finally
			{
				Triangulation.ForceFastPaths = force;
				Triangulation.FastTracePasses = a;
				Triangulation.FastTreePolygons = b;
				Triangulation.FastCutHoles = c;
				Triangulation.FastReflexes = d;
			}
		}

		private static string Differs(Result e, Result a)
		{
			if(e.Error != a.Error) return "exception " + (e.Error ?? "none") + " vs " + (a.Error ?? "none");
			if(!e.Islands.SequenceEqual(a.Islands)) return "islands " + string.Join(",", e.Islands) + " vs " + string.Join(",", a.Islands);
			if(e.Bits.Length != a.Bits.Length) return "vertex count " + e.Bits.Length / 2 + " vs " + a.Bits.Length / 2;
			for(int i = 0; i < e.Bits.Length; i++) if(e.Bits[i] != a.Bits[i]) return "vertex " + i / 2 + (i % 2 == 0 ? " x" : " y");
			if(e.Sides.Length != a.Sides.Length) return "sidedef count";
			for(int i = 0; i < e.Sides.Length; i++) if(!ReferenceEquals(e.Sides[i], a.Sides[i])) return "sidedef " + i;
			return "";
		}

		// Every mode equals the reference; returns the reference
		private static Result AssertAllSame(Geo g, string label)
		{
			Result expected = Run(g.S, Mode.Reference);
			foreach(Mode m in new[] { Mode.Forced, Mode.LowThresholds })
			{
				string diff = Differs(expected, Run(g.S, m));
				Assert.True(diff == "", label + " " + m + ": " + diff);
			}
			return expected;
		}

		private static double Area(Result r)
		{
			double area = 0;
			for(int i = 0; i + 5 < r.Bits.Length; i += 6)
			{
				double ax = BitConverter.Int64BitsToDouble(r.Bits[i]), ay = BitConverter.Int64BitsToDouble(r.Bits[i + 1]);
				double bx = BitConverter.Int64BitsToDouble(r.Bits[i + 2]), by = BitConverter.Int64BitsToDouble(r.Bits[i + 3]);
				double cx = BitConverter.Int64BitsToDouble(r.Bits[i + 4]), cy = BitConverter.Int64BitsToDouble(r.Bits[i + 5]);
				area += Math.Abs((bx - ax) * (cy - ay) - (cx - ax) * (by - ay)) / 2;
			}
			return area;
		}

		// Rooms on a coarse grid with holes, islands in some holes and holes in some islands, plus one-sided spurs
		private static void GridRooms(Geo g, Random r)
		{
			int rooms = r.Next(1, 4);
			for(int k = 0; k < rooms; k++)
			{
				double ox = k * 400, oy = 16 * r.Next(0, 3);
				int cols = r.Next(1, 7), rows = r.Next(1, 7);
				g.Room(ox, oy, ox + cols * 48 + 16, oy + rows * 48 + 16);
				for(int i = 0; i < cols; i++)
				{
					for(int j = 0; j < rows; j++)
					{
						int kind = r.Next(6);
						if(kind == 0) continue;
						// Margins of 0 make holes share corners and edges with their neighbours
						double x0 = ox + 8 + i * 48 + 4 * r.Next(0, 3), y0 = oy + 8 + j * 48 + 4 * r.Next(0, 3);
						double x1 = ox + 8 + (i + 1) * 48 - 4 * r.Next(0, 3), y1 = oy + 8 + (j + 1) * 48 - 4 * r.Next(0, 3);
						if(kind == 5) { g.Loop((x0, y0), (x1, y0), ((x0 + x1) / 2, y1)); continue; }
						g.Hole(x0, y0, x1, y1);
						if(kind >= 3) g.Room(x0 + 8, y0 + 8, x1 - 8, y1 - 8);
						if(kind == 4) g.Hole(x0 + 16, y0 + 16, x1 - 16, y1 - 16);
					}
				}
			}
			int spurs = r.Next(0, 4);
			for(int i = 0; i < spurs; i++)
			{
				double x = 400 * r.Next(0, rooms + 1) - 80 + 8 * r.Next(0, 8), y = 16 * r.Next(0, 20);
				g.Line(x, y, x + 8 * r.Next(1, 4), y + 8 * r.Next(-2, 3), r.Next(2) == 0);
			}
			// Sometimes a spur hangs off a room corner into the room
			if(r.Next(4) == 0) g.Line(0, 16 * r.Next(0, 3), 24, 40);
		}

		// Random-double coordinates, star-shaped holes of 40+ vertices, islands inside some of them
		private static void Fractional(Geo g, Random r)
		{
			double ox = r.NextDouble() * 100 - 50, oy = r.NextDouble() * 100 - 50;
			int cols = r.Next(1, 5), rows = r.Next(1, 4);
			double w = cols * 100, h = rows * 100;
			g.Loop((ox + r.NextDouble(), oy + r.NextDouble()), (ox + r.NextDouble(), oy + h + r.NextDouble()),
				(ox + w + r.NextDouble(), oy + h + r.NextDouble()), (ox + w + r.NextDouble(), oy + r.NextDouble()));
			for(int i = 0; i < cols; i++)
			{
				for(int j = 0; j < rows; j++)
				{
					if(r.Next(4) == 0) continue;
					double cx = ox + 50 + i * 100 + r.NextDouble() * 4, cy = oy + 50 + j * 100 + r.NextDouble() * 4;
					g.Star(r, cx, cy, 40, r.Next(40, 61), false);
					if(r.Next(3) == 0) g.Star(r, cx, cy, 25, r.Next(5, 45), true);
				}
			}
		}

		// Random segments on a small grid, either side in the sector
		private static void Garbage(Geo g, Random r)
		{
			int n = r.Next(3, 30);
			for(int i = 0; i < n; i++)
				g.Line(16 * r.Next(0, 8), 16 * r.Next(0, 8), 16 * r.Next(0, 8), 16 * r.Next(0, 8), r.Next(2) == 0);
		}

		[Fact]
		public void RandomGridRoomsMatchTheReference()
		{
			using(new FakeMap())
			{
				for(int seed = 0; seed < 300; seed++)
				{
					Geo g = new Geo();
					GridRooms(g, new Random(seed));
					AssertAllSame(g, "grid seed " + seed);
				}
			}
		}

		[Fact]
		public void RandomFractionalStarsMatchTheReference()
		{
			using(new FakeMap())
			{
				for(int seed = 0; seed < 100; seed++)
				{
					Geo g = new Geo();
					Fractional(g, new Random(1000 + seed));
					AssertAllSame(g, "fractional seed " + seed);
				}
			}
		}

		[Fact]
		public void RandomGarbageMatchesTheReference()
		{
			using(new FakeMap())
			{
				for(int seed = 0; seed < 50; seed++)
				{
					Geo g = new Geo();
					Garbage(g, new Random(2000 + seed));
					AssertAllSame(g, "garbage seed " + seed);
				}
			}
		}

		// A row of holes on one y, and a checkerboard whose holes share corners: cut rays run through shared vertices
		[Fact]
		public void HolesInARowAndSharedCornersMatch()
		{
			using(new FakeMap())
			{
				Geo g = new Geo();
				g.Room(0, 0, 1024, 512);
				for(int i = 0; i < 12; i++) g.Hole(32 + i * 64, 64, 64 + i * 64, 128);
				for(int i = 0; i < 8; i++)
					for(int j = 0; j < 4; j++)
						if((i + j) % 2 == 0) g.Hole(64 + i * 32, 192 + j * 32, 96 + i * 32, 224 + j * 32);
				Result r = AssertAllSame(g, "row");
				Assert.True(r.Error == null && r.Islands.Length > 0, "row triangulated");
			}
		}

		// Holes whose right-most x are equal: the first in child order goes first
		[Fact]
		public void EqualRightMostHolesMatch()
		{
			using(new FakeMap())
			{
				Geo g = new Geo();
				g.Room(0, 0, 512, 512);
				g.Hole(300, 400, 400, 450);
				g.Hole(100, 50, 400, 100);
				g.Hole(350, 200, 400, 300);
				g.Loop((200, 150), (400, 160), (200, 170));
				Result r = AssertAllSame(g, "equal x");
				Assert.Equal(512.0 * 512 - 100 * 50 - 300 * 50 - 50 * 100 - 200 * 20 / 2.0, Area(r), 6);
			}
		}

		[Fact]
		public void HoleTouchingTheOuterAtAVertexMatches()
		{
			using(new FakeMap())
			{
				Geo g = new Geo();
				g.Loop((0, 0), (0, 256), (256, 256), (256, 128), (256, 0));
				g.Loop((128, 100), (256, 128), (128, 156));
				g.Hole(20, 20, 60, 60);
				AssertAllSame(g, "touching");
			}
		}

		[Fact]
		public void TwoThousandDisjointSquaresMatch()
		{
			using(new FakeMap())
			{
				Geo g = new Geo();
				for(int i = 0; i < 2000; i++) g.Room((i % 50) * 32, (i / 50) * 32, (i % 50) * 32 + 16, (i / 50) * 32 + 16);
				Result r = AssertAllSame(g, "squares");
				Assert.Equal(2000, r.Islands.Length);
			}
		}

		// A tooth hangs down to 2^-60 above the cut ray: its edge's parameter rounds to exactly 1.0, so the cut must reach it
		[Fact]
		public void CutRayJustBelowAToothMatches()
		{
			using(new FakeMap())
			{
				Geo g = new Geo();
				var p = new List<(double, double)> { (0, -256), (0, 256) };
				for(int x = 16; x < 2048; x += 16) p.Add(x == 1024 ? (1016.0, Math.Pow(2, -60)) : (x, 256.0));
				p.Add((2048, 256));
				p.Add((2048, -256));
				g.Loop(p.ToArray());
				g.Loop((800, -50), (900, 0), (800, 50));
				AssertAllSame(g, "tooth");
			}
		}

		// Sawtooth floors with reflex corners on ear boxes. The grid is (int)sqrt(V) cells a side over the 256 box:
		// tooth 16 gives V=19, 4 cells of 64, and tooth 64 gives V=7, 2 cells of 128, so their reflex tips sit on cell lines;
		// tooth 32 (V=11, cells of 85.3) is the unaligned control
		[Theory]
		[InlineData(16, 64)]
		[InlineData(64, 128)]
		[InlineData(32, 64)]
		public void ReflexCornersOnCellEdgesMatch(int tooth, int height)
		{
			using(new FakeMap())
			{
				Geo g = new Geo();
				var p = new List<(double, double)> { (0, 0), (0, 256), (256, 256), (256, 0) };
				for(int x = 256 - tooth; x > 0; x -= tooth) p.Add((x, (x / tooth) % 2 == 0 ? height : 0));
				g.Loop(p.ToArray());
				AssertAllSame(g, "sawtooth " + tooth);
			}
		}

		// Nested loops sticking out of their parents through crossing lines: J is only found under C when the subtree
		// boxes of Q and P were widened by C (upstream walks P, Q, C by containment of first vertices alone)
		[Fact]
		public void OverhangingLoopWidensEveryAncestor()
		{
			using(new FakeMap())
			{
				Geo g = new Geo();
				g.Room(0, 0, 1000, 1000);
				g.Hole(400, 400, 600, 600);
				g.Room(420, 420, 580, 580);
				g.Hole(100, 450, 550, 550);
				g.Room(150, 480, 250, 520);
				AssertAllSame(g, "overhang");
			}
		}

		// The trace fixture's room at 24x24 holes, with its ties of equal right-most x and shared cut rays, against the reference
		[Fact]
		public void HoleGridMatchesTheReference()
		{
			using(new FakeMap())
			{
				Geo g = new Geo();
				g.Room(0, 7000, 1100, 8100);
				for(int i = 0; i < 24; i++)
					for(int j = 0; j < 24; j++)
						g.Hole(20 + i * 16, 7020 + j * 16, 28 + i * 16, 7028 + j * 16);
				Result r = AssertAllSame(g, "hole grid");
				Assert.Equal(1100.0 * 1100 - 24 * 24 * 64, Area(r), 6);
			}
		}

		// The trace fixture's island room: 4096 holes took seconds before the fast paths
		[Fact]
		public void FourThousandHolesAreFast()
		{
			using(new FakeMap())
			{
				Geo g = new Geo();
				g.Room(0, 7000, 1100, 8100);
				for(int i = 0; i < 64; i++)
					for(int j = 0; j < 64; j++)
						g.Hole(20 + i * 16, 7020 + j * 16, 28 + i * 16, 7028 + j * 16);
				Triangulation.Create(g.S);
				Stopwatch clock = Stopwatch.StartNew();
				Triangulation t = Triangulation.Create(g.S);
				clock.Stop();
				Assert.True(clock.ElapsedMilliseconds < 1500, "4096 holes took " + clock.ElapsedMilliseconds + " ms");
				Assert.Equal(1, t.IslandVertices.Count);
			}
		}

		// -0.0 and 0.0 tie as the largest x, for trace starts and for hole order
		[Fact]
		public void SignedZeroTiesMatch()
		{
			using(new FakeMap())
			{
				Geo g = new Geo();
				g.Room(-256, 0, 0.0, 256);
				g.Room(-256, 300, -0.0, 556);
				g.Room(-512, 600, 512, 856);
				g.Hole(-100, 650, 0.0, 700);
				g.Hole(-100, 750, -0.0, 800);
				g.Hole(-300, 650, -200, 800);
				AssertAllSame(g, "signed zero");
			}
		}
	}
}
