using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Rendering;
using Xunit;

namespace Builder.Tests
{
	public class VisualDrawingTests
	{
		private static readonly Plane floor = new Plane(new Vector3D(0, 0, 1), 0);
		private static readonly Plane ceiling = new Plane(new Vector3D(0, 0, -1), 128);

		// A map with a 32 unit grid, at most one vertex and at most one line
		private sealed class FakeSource : IDrawSnapSource
		{
			public Vector2D? Vertex;
			public Line2D? Line;
			public List<Vector2D> Crossings = new List<Vector2D>();

			public double LeftBoundary { get { return -1024; } }
			public double RightBoundary { get { return 1024; } }
			public double TopBoundary { get { return 1024; } }
			public double BottomBoundary { get { return -1024; } }
			public int VertexDecimals { get { return 0; } }
			public bool GridIsUniform { get { return true; } }
			public Vector2D SnappedToGrid(Vector2D pos) { return new Vector2D(Math.Round(pos.x / 32.0) * 32.0, Math.Round(pos.y / 32.0) * 32.0); }
			public double ConstrainedGridStep(Vector2D dir) { return 32.0; }

			public bool NearestVertex(Vector2D pos, double range, out Vector2D vertex)
			{
				vertex = Vertex ?? new Vector2D();
				return Vertex.HasValue && Math.Abs(vertex.x - pos.x) <= range && Math.Abs(vertex.y - pos.y) <= range;
			}

			public bool NearestLine(Vector2D pos, double range, out Line2D line)
			{
				line = Line ?? new Line2D();
				return Line.HasValue && line.GetDistanceToLine(pos, true) <= range;
			}

			public List<Vector2D> GridIntersections(Line2D line) { return Crossings; }
		}

		private static DrawnVertex Point(double x, double y)
		{
			return new DrawnVertex { pos = new Vector2D(x, y), stitch = true, stitchline = true };
		}

		private static Vector2D Snap(Vector2D mouse, double range, bool nearest, bool grid, List<DrawnVertex> points, FakeSource source)
		{
			return DrawSnap.Position(mouse, range, nearest, grid, false, false, points, source).pos;
		}

		private static void AssertPoint(Vector3D expected, Vector3D actual)
		{
			Assert.True(actual.IsFinite(), "hit expected, got none");
			Assert.Equal(expected.x, actual.x, 6);
			Assert.Equal(expected.y, actual.y, 6);
			Assert.Equal(expected.z, actual.z, 6);
		}

		[Fact]
		public void RayHitsFloorCeilingAndSlope()
		{
			Vector3D eye = new Vector3D(0, 0, 64);
			AssertPoint(new Vector3D(64, 0, 0), VisualDrawing.RayPlanePoint(eye, new Vector3D(1, 0, -1), floor, 1000));
			AssertPoint(new Vector3D(0, 64, 128), VisualDrawing.RayPlanePoint(eye, new Vector3D(0, 5, 5), ceiling, 1000));

			// z = x / 2
			Plane slope = new Plane(new Vector3D(0, 0, 0), new Vector3D(100, 0, 50), new Vector3D(0, 100, 0), true);
			AssertPoint(new Vector3D(50, 10, 25), VisualDrawing.RayPlanePoint(new Vector3D(50, 10, 100), new Vector3D(0, 0, -1), slope, 1000));
		}

		[Fact]
		public void RayHitsEitherSideOfThePlane()
		{
			// A floor seen from below, and one whose normal points down: the hit is the same
			AssertPoint(new Vector3D(0, 0, 0), VisualDrawing.RayPlanePoint(new Vector3D(0, 0, -64), new Vector3D(0, 0, 1), floor, 1000));
			Plane flipped = new Plane(new Vector3D(0, 0, -1), 0);
			AssertPoint(new Vector3D(64, 0, 0), VisualDrawing.RayPlanePoint(new Vector3D(0, 0, 64), new Vector3D(1, 0, -1), flipped, 1000));
		}

		[Fact]
		public void RayMissesGiveNoPoint()
		{
			Vector3D eye = new Vector3D(0, 0, 64);
			Assert.False(VisualDrawing.RayPlanePoint(eye, new Vector3D(1, 0, 0), floor, 1000).IsFinite());       // parallel
			Assert.False(VisualDrawing.RayPlanePoint(eye, new Vector3D(0, 0, 1), floor, 1000).IsFinite());       // plane behind
			Assert.False(VisualDrawing.RayPlanePoint(new Vector3D(), new Vector3D(1, 0, -1), floor, 1000).IsFinite()); // starts on it
			Assert.False(VisualDrawing.RayPlanePoint(eye, new Vector3D(0, 0, -1), floor, 50).IsFinite());        // beyond range
			Assert.True(VisualDrawing.RayPlanePoint(eye, new Vector3D(0, 0, -1), floor, 64).IsFinite());
			Assert.False(VisualDrawing.RayPlanePoint(eye, new Vector3D(), floor, 1000).IsFinite());
			Assert.False(VisualDrawing.RayPlanePoint(eye, new Vector3D(double.NaN, 0, 0), floor, 1000).IsFinite());
		}

		[Fact]
		public void WorldUnitsPerPixelScalesWithDistance()
		{
			// A 90 degree view is 2 * distance tall
			Assert.Equal(1.0, VisualDrawing.WorldUnitsPerPixel(500, Math.PI / 2, 1000), 9);
			Assert.Equal(2.0, VisualDrawing.WorldUnitsPerPixel(1000, Math.PI / 2, 1000), 9);
			Assert.Equal(0.0, VisualDrawing.WorldUnitsPerPixel(500, Math.PI / 2, 0), 9);
		}

		[Fact]
		public void PreviewLiesOnThePlane()
		{
			Plane slope = new Plane(new Vector3D(0, 0, 0), new Vector3D(100, 0, 50), new Vector3D(0, 100, 0), true);
			List<DrawnVertex> points = new List<DrawnVertex> { Point(0, 0), Point(64, 0), Point(64, 64) };
			PixelColor drawn = new PixelColor(255, 1, 2, 3), band = new PixelColor(255, 4, 5, 6);
			List<Line3D> lines = new List<Line3D>();

			VisualDrawing.PreviewLines(points, true, new Vector2D(128, 64), slope, drawn, band, lines);
			Assert.Equal(3, lines.Count);
			AssertPoint(new Vector3D(64, 0, 32), lines[0].End);
			AssertPoint(new Vector3D(64, 64, 32), lines[2].Start);
			AssertPoint(new Vector3D(128, 64, 64), lines[2].End);
			Assert.Equal(drawn.ToInt(), lines[1].Color.ToInt());
			Assert.Equal(band.ToInt(), lines[2].Color.ToInt());

			// No rubber band without a cursor, before the first point, or with the cursor on the last point
			lines.Clear();
			VisualDrawing.PreviewLines(points, false, new Vector2D(128, 64), slope, drawn, band, lines);
			VisualDrawing.PreviewLines(new List<DrawnVertex>(), true, new Vector2D(128, 64), slope, drawn, band, lines);
			Assert.Equal(2, lines.Count);
			lines.Clear();
			VisualDrawing.PreviewLines(points, true, new Vector2D(64, 64), slope, drawn, band, lines);
			Assert.Equal(2, lines.Count);

			lines.Clear();
			VisualDrawing.CursorCross(new Vector2D(100, 0), slope, 10, band, lines);
			Assert.Equal(2, lines.Count);
			AssertPoint(new Vector3D(90, 0, 45), lines[0].Start);
			AssertPoint(new Vector3D(110, 0, 55), lines[0].End);
			AssertPoint(new Vector3D(100, 10, 50), lines[1].End);
		}

		[Fact]
		public void PointRules()
		{
			List<DrawnVertex> points = new List<DrawnVertex>();
			Func<double, double, bool, DrawPointResult> check = (x, y, stitch) =>
				DrawPointRules.Check(points, new Vector2D(x, y), stitch, -1024, 1024, 1024, -1024);

			Assert.Equal(DrawPointResult.Add, check(0, 0, true));
			Assert.Equal(DrawPointResult.Reject, check(1025, 0, true));
			Assert.Equal(DrawPointResult.Reject, check(0, -1025, true));
			Assert.Equal(DrawPointResult.Add, check(1024, 1024, true));

			// The only point again is a repeat, never a close
			points.Add(Point(0, 0));
			Assert.Equal(DrawPointResult.Skip, check(0, 0, true));
			Assert.Equal(DrawPointResult.Skip, check(0.0005, 0, true));

			points.Add(Point(64, 0));
			Assert.Equal(DrawPointResult.Skip, check(64, 0, true));
			points.Add(Point(64, 64));
			Assert.Equal(DrawPointResult.Add, check(0, 64, true));
			Assert.Equal(DrawPointResult.Close, check(0, 0, true));
			Assert.Equal(DrawPointResult.Add, check(0, 0, false));
			Assert.Equal(DrawPointResult.Reject, check(2000, 0, true));
		}

		[Fact]
		public void SnapToGrid()
		{
			FakeSource source = new FakeSource();
			List<DrawnVertex> none = new List<DrawnVertex>();
			Assert.Equal(new Vector2D(32, 64), Snap(new Vector2D(40, 50), 8, true, true, none, source));
			Assert.Equal(new Vector2D(40, 51), Snap(new Vector2D(40.4, 50.6), 8, true, false, none, source));

			// Past the right and bottom boundaries the grid point is pulled back in
			Assert.Equal(new Vector2D(1024, -1024), Snap(new Vector2D(1050, -1050), 8, false, true, none, source));
		}

		[Fact]
		public void SnapStitchesToVertexInRangeOnly()
		{
			FakeSource source = new FakeSource { Vertex = new Vector2D(45, 45) };
			List<DrawnVertex> none = new List<DrawnVertex>();
			Assert.Equal(new Vector2D(45, 45), Snap(new Vector2D(40, 50), 8, true, true, none, source));
			Assert.Equal(new Vector2D(32, 64), Snap(new Vector2D(40, 50), 3, true, true, none, source));

			// Auto-merge off: the vertex is ignored
			Assert.Equal(new Vector2D(32, 64), Snap(new Vector2D(40, 50), 8, false, true, none, source));
		}

		[Fact]
		public void SnapStitchesToLine()
		{
			FakeSource source = new FakeSource { Line = new Line2D(0, 0, 100, 0) };
			source.Crossings.Add(new Vector2D(32, 0));
			source.Crossings.Add(new Vector2D(64, 0));
			List<DrawnVertex> none = new List<DrawnVertex>();

			// Off the grid: the nearest point on the line, clamped to its ends
			Assert.Equal(new Vector2D(40, 0), Snap(new Vector2D(40, 5), 8, true, false, none, source));
			Assert.Equal(new Vector2D(100, 0), Snap(new Vector2D(104, 3), 8, true, false, none, source));

			// On the grid: where the grid crosses the line
			Assert.Equal(new Vector2D(32, 0), Snap(new Vector2D(40, 5), 8, true, true, none, source));
			Assert.Equal(new Vector2D(64, 0), Snap(new Vector2D(50, 5), 8, true, true, none, source));

			// Out of range of the line
			Assert.Equal(new Vector2D(32, 32), Snap(new Vector2D(40, 20), 8, true, true, none, source));
		}

		[Fact]
		public void SnapPrefersDrawnPoints()
		{
			FakeSource source = new FakeSource { Vertex = new Vector2D(5, 5) };
			List<DrawnVertex> points = new List<DrawnVertex> { Point(1, 1), Point(64, 1) };

			// A drawn point in range wins over a vertex and the grid
			Assert.Equal(new Vector2D(1, 1), Snap(new Vector2D(4, 4), 8, true, true, points, source));

			// Auto-merge off still closes on the first point, but not on later ones
			Assert.Equal(new Vector2D(1, 1), Snap(new Vector2D(4, 4), 8, false, true, points, source));
			Assert.Equal(new Vector2D(64, 0), Snap(new Vector2D(66, 3), 8, false, true, points, source));
		}

		// The marker feedback names what the position stitched to, and nothing when it only snapped to the grid
		[Fact]
		public void SnapReportsItsTarget()
		{
			List<DrawnVertex> none = new List<DrawnVertex>();
			DrawSnapTarget t;

			FakeSource vsource = new FakeSource { Vertex = new Vector2D(45, 45) };
			DrawSnap.Position(new Vector2D(40, 50), 8, true, true, false, false, none, vsource, out t);
			Assert.Equal(DrawSnapKind.Vertex, t.Kind);
			Assert.Equal(new Vector2D(45, 45), t.Position);

			FakeSource lsource = new FakeSource { Line = new Line2D(0, 0, 100, 0) };
			lsource.Crossings.Add(new Vector2D(32, 0));
			DrawnVertex p = DrawSnap.Position(new Vector2D(40, 5), 8, true, true, false, false, none, lsource, out t);
			Assert.Equal(DrawSnapKind.Line, t.Kind);
			Assert.Equal(new Vector2D(100, 0), t.Line.v2);
			Assert.Equal(new Vector2D(32, 0), p.pos);

			List<DrawnVertex> points = new List<DrawnVertex> { Point(1, 1), Point(64, 1) };
			DrawSnap.Position(new Vector2D(4, 4), 8, false, true, false, false, points, new FakeSource(), out t);
			Assert.Equal(DrawSnapKind.Point, t.Kind);
			Assert.Equal(new Vector2D(1, 1), t.Position);

			DrawSnap.Position(new Vector2D(40, 20), 8, true, true, false, false, none, lsource, out t);
			Assert.Equal(DrawSnapKind.None, t.Kind);
		}

		[Fact]
		public void WallSnapsOnlyWhenThePlanePointIsNearItsLine()
		{
			Vector2D a = new Vector2D(0, 0), b = new Vector2D(128, 0);
			Assert.True(VisualDrawing.WallSnaps(new Vector2D(60, 5), a, b, 8));
			Assert.True(VisualDrawing.WallSnaps(new Vector2D(60, -8), a, b, 8));

			// Behind the wall (a doorway, the next room) and past its end the plane point wins
			Assert.False(VisualDrawing.WallSnaps(new Vector2D(60, -40), a, b, 8));
			Assert.False(VisualDrawing.WallSnaps(new Vector2D(150, 0), a, b, 8));
		}

		[Fact]
		public void WallPointLandsOnTheLine()
		{
			Vector2D a = new Vector2D(0, 0), b = new Vector2D(128, 0);

			// No grid: the aim projected onto the line, unrounded, so the commit's stitch splits the line there
			Assert.Equal(new Vector2D(40.5, 0), VisualDrawing.WallPoint(a, b, new Vector2D(40.5, 0), 4, null));

			// Snap to grid: the nearest crossing that isn't a line end, as the split actions do
			List<Vector2D> grid = new List<Vector2D> { a, new Vector2D(32, 0), new Vector2D(64, 0), new Vector2D(96, 0), b };
			Assert.Equal(new Vector2D(32, 0), VisualDrawing.WallPoint(a, b, new Vector2D(40, 0), 4, grid));
			Assert.Equal(new Vector2D(96, 0), VisualDrawing.WallPoint(a, b, new Vector2D(118, 0), 4, grid));

			// An end within range wins, grid or not
			Assert.Equal(b, VisualDrawing.WallPoint(a, b, new Vector2D(125, 0), 4, grid));
			Assert.Equal(a, VisualDrawing.WallPoint(a, b, new Vector2D(2, 0), 4, null));
		}
	}
}
