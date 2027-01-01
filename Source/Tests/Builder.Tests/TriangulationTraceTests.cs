using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Builder.Tests
{
	// Sectors with lines that never close must triangulate fast and exactly as without those lines
	[Collection("GeneralStatics")]
	public class TriangulationTraceTests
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

		// One sector; every line is one-sided with its front in that sector
		private sealed class Geo
		{
			public readonly MapSet Map = new MapSet();
			public readonly Sector S;
			private readonly Dictionary<(double, double), Vertex> vertices = new Dictionary<(double, double), Vertex>();

			public Geo() { S = Map.CreateSector(); }

			public Vertex V(double x, double y)
			{
				if(!vertices.TryGetValue((x, y), out Vertex? v)) vertices[(x, y)] = v = Map.CreateVertex(new Vector2D(x, y));
				return v;
			}

			public void Line(double x0, double y0, double x1, double y1)
			{
				Linedef l = Map.CreateLinedef(V(x0, y0), V(x1, y1));
				Map.CreateSidedef(l, true, S);
			}

			public void Loop(params (double x, double y)[] p)
			{
				for(int i = 0; i < p.Length; i++) Line(p[i].x, p[i].y, p[(i + 1) % p.Length].x, p[(i + 1) % p.Length].y);
			}

			// Clockwise, so the fronts face inside
			public void Square(double x0, double y0, double size)
			{
				Loop((x0, y0), (x0, y0 + size), (x0 + size, y0 + size), (x0 + size, y0));
			}

			// Two-sided square whose back sides are in S, fronts in another sector outside it
			public void BackSquare(double x0, double y0, double size)
			{
				Sector outside = Map.CreateSector();
				(double x, double y)[] p = { (x0, y0), (x0 + size, y0), (x0 + size, y0 + size), (x0, y0 + size) };
				for(int i = 0; i < 4; i++)
				{
					Linedef l = Map.CreateLinedef(V(p[i].x, p[i].y), V(p[(i + 1) % 4].x, p[(i + 1) % 4].y));
					Map.CreateSidedef(l, true, outside);
					Map.CreateSidedef(l, false, S);
				}
			}
		}

		private static Triangulation Run(Geo g) { return Triangulation.Create(g.S); }

		// Same islands, same vertices bit for bit, and each vertex's sidedef on the same line and side
		private static void AssertSame(Triangulation expected, Triangulation actual)
		{
			Assert.Equal(expected.IslandVertices.ToArray(), actual.IslandVertices.ToArray());
			Assert.Equal(expected.Vertices.Count, actual.Vertices.Count);
			for(int i = 0; i < expected.Vertices.Count; i++)
			{
				Assert.Equal(expected.Vertices[i].x, actual.Vertices[i].x);
				Assert.Equal(expected.Vertices[i].y, actual.Vertices[i].y);
			}
			Assert.Equal(expected.Sidedefs.Count, actual.Sidedefs.Count);
			for(int i = 0; i < expected.Sidedefs.Count; i++) Assert.Equal(Describe(expected.Sidedefs[i]), Describe(actual.Sidedefs[i]));
		}

		private static string Describe(Sidedef? sd)
		{
			if(sd == null) return "-";
			return sd.Line.Start.Position + ">" + sd.Line.End.Position + (sd.IsFront ? " front" : " back");
		}

		private static double Area(Triangulation t)
		{
			double area = 0;
			for(int i = 0; i + 2 < t.Vertices.Count; i += 3)
			{
				Vector2D a = t.Vertices[i], b = t.Vertices[i + 1], c = t.Vertices[i + 2];
				area += Math.Abs((b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y)) / 2;
			}
			return area;
		}

		private static void Triangle(Geo g) { g.Loop((0, 0), (0, 256), (256, 0)); }

		[Fact]
		public void DisjointLinesRightOfAClosedSectorAreFastAndChangeNothing()
		{
			using(new FakeMap())
			{
				Geo plain = new Geo(); Triangle(plain);
				Geo filled = new Geo(); Triangle(filled);
				for(int i = 0; i < 20000; i++) filled.Line(1000 + (i % 200) * 16, (i / 200) * 16, 1008 + (i % 200) * 16, (i / 200) * 16);
				Stopwatch clock = Stopwatch.StartNew();
				Triangulation t = Run(filled);
				clock.Stop();
				Assert.True(clock.ElapsedMilliseconds < 2000, "20000 unclosed lines took " + clock.ElapsedMilliseconds + " ms");
				AssertSame(Run(plain), t);
			}
		}

		[Fact]
		public void LongOpenChainIsFastAndChangesNothing()
		{
			using(new FakeMap())
			{
				Geo plain = new Geo(); Triangle(plain);
				Geo chained = new Geo(); Triangle(chained);
				for(int i = 0; i < 5000; i++) chained.Line(1000 + i * 8, (i % 2) * 8, 1008 + i * 8, ((i + 1) % 2) * 8);
				Stopwatch clock = Stopwatch.StartNew();
				Triangulation t = Run(chained);
				clock.Stop();
				Assert.True(clock.ElapsedMilliseconds < 2000, "5000-line chain took " + clock.ElapsedMilliseconds + " ms");
				AssertSame(Run(plain), t);
			}
		}

		// Each loop vertex has a dead-end spur, so it can only close while the loop is still there
		[Fact]
		public void CombIsFastAndChangesNothing()
		{
			using(new FakeMap())
			{
				const int teeth = 12000;
				(double, double)[] outline = new (double, double)[teeth + 3];
				outline[0] = (0, 64);
				outline[1] = (teeth * 16, 64);
				for(int i = 0; i <= teeth; i++) outline[i + 2] = ((teeth - i) * 16, 0);
				Geo plain = new Geo(); plain.Loop(outline);
				Geo comb = new Geo(); comb.Loop(outline);
				for(int i = 0; i <= teeth; i++) comb.Line(i * 16, 0, i * 16, -32);
				comb.Line(teeth * 16 + 100, 0, teeth * 16 + 200, 0);
				// Tracing the long loop itself is slow, so the teeth are timed against the loop alone
				Stopwatch clock = Stopwatch.StartNew();
				Triangulation expected = Run(plain);
				long loopms = clock.ElapsedMilliseconds;
				clock.Restart();
				Triangulation t = Run(comb);
				long combms = clock.ElapsedMilliseconds;
				Assert.True(combms < loopms + 1000, "comb of " + teeth + " took " + combms + " ms, the loop alone " + loopms + " ms");
				AssertSame(expected, t);
			}
		}

		// Tracing once took a stack frame per edge, overflowing Windows' 1 MB thread stack on long loops
		[Fact]
		public void LongLoopTracesOnASmallStack()
		{
			const int edges = 20000;
			Exception? error = null;
			double area = 0;
			Thread thread = new Thread(() =>
			{
				try
				{
					using(new FakeMap())
					{
						(double, double)[] outline = new (double, double)[edges + 3];
						outline[0] = (0, 64);
						outline[1] = (edges * 16, 64);
						for(int i = 0; i <= edges; i++) outline[i + 2] = ((edges - i) * 16, 0);
						Geo g = new Geo(); g.Loop(outline);
						area = Area(Run(g));
					}
				}
				catch(Exception e) { error = e; }
			}, 256 * 1024);
			thread.Start();
			thread.Join();
			Assert.Null(error);
			Assert.Equal(edges * 16.0 * 64.0, area, 3);
		}

		// Back sidedefs run from the line's end to its start; a wrong direction would lose this polygon after a failed start
		[Fact]
		public void BackSidedLoopSurvivesAFailedStart()
		{
			using(new FakeMap())
			{
				Geo plain = new Geo(); plain.BackSquare(0, 0, 256);
				Geo spur = new Geo(); spur.BackSquare(0, 0, 256); spur.Line(300, 64, 400, 64);
				Triangulation expected = Run(plain);
				Assert.Equal(256.0 * 256.0, Area(expected), 6);
				AssertSame(expected, Run(spur));
			}
		}

		// The spur ends on the room's unique right-most vertex, where every trace starts
		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void SpurOnTheRightMostVertexChangesNothing(bool outward)
		{
			using(new FakeMap())
			{
				(double, double)[] room = { (0, 0), (0, 512), (512, 512), (640, 256), (512, 0) };
				Geo plain = new Geo(); plain.Loop(room);
				Geo spur = new Geo(); spur.Loop(room);
				if(outward) spur.Line(640, 256, 400, 256); else spur.Line(400, 256, 640, 256);
				spur.Line(100, 100, 200, 120);
				AssertSame(Run(plain), Run(spur));
			}
		}

		// A zero-length line is a self-loop the trace closes on but that adds no island; pruning must leave the result alone
		[Fact]
		public void ZeroLengthLineSurvivesAFailedStart()
		{
			using(new FakeMap())
			{
				Geo plain = new Geo(); plain.Square(0, 0, 256); plain.Line(64, 64, 64, 64);
				Geo spur = new Geo(); spur.Square(0, 0, 256); spur.Line(64, 64, 64, 64); spur.Line(300, 64, 400, 64);
				AssertSame(Run(plain), Run(spur));
			}
		}

		// Lines alternating direction close a loop on the map but no directed cycle
		[Fact]
		public void AlternatingLoopChangesNothing()
		{
			using(new FakeMap())
			{
				Geo plain = new Geo(); plain.Square(0, 0, 512);
				Geo loop = new Geo(); loop.Square(0, 0, 512);
				loop.Line(100, 100, 100, 200); loop.Line(200, 200, 100, 200); loop.Line(200, 200, 200, 100); loop.Line(100, 100, 200, 100);
				AssertSame(Run(plain), Run(loop));
			}
		}

		// The trace walks through the shared vertex, so both loops end up in one island
		[Fact]
		public void FigureEightCoversBothLoops()
		{
			using(new FakeMap())
			{
				Geo plain = new Geo(); plain.Square(0, 0, 128); plain.Square(128, 128, 128);
				Geo spur = new Geo(); spur.Square(0, 0, 128); spur.Square(128, 128, 128); spur.Line(300, 0, 400, 0);
				Triangulation t = Run(spur);
				Assert.Equal(2 * 128.0 * 128.0, Area(t), 6);
				AssertSame(Run(plain), t);
			}
		}
	}
}
