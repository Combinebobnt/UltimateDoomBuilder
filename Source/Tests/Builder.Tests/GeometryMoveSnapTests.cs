using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Geometry;
using Xunit;

namespace Builder.Tests
{
	public class GeometryMoveSnapTests
	{
		// A map with a 32 unit grid, at most one vertex and at most one line that stay in place
		private sealed class FakeSource : IMoveSnapSource
		{
			public Vector2D? Vertex;
			public Line2D? Line;
			public List<Vector2D> Crossings = new List<Vector2D>();
			public Vector2D? AskedGridOffset;

			public double LeftBoundary { get { return -1024; } }
			public double RightBoundary { get { return 1024; } }
			public double TopBoundary { get { return 1024; } }
			public double BottomBoundary { get { return -1024; } }
			public Vector2D SnappedToGrid(Vector2D pos) { return new Vector2D(Math.Round(pos.x / 32.0) * 32.0, Math.Round(pos.y / 32.0) * 32.0); }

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

			public List<Vector2D> GridIntersections(Vector2D gridoffset)
			{
				AskedGridOffset = gridoffset;
				return Crossings;
			}
		}

		private static readonly Vector2D item = new Vector2D(256, 256);

		// A move of one vertex at start, which is also the whole moving set
		private static MoveSnapResult Snap(Vector2D offset, Vector2D start, double range, bool grid, bool increment, bool nearest, FakeSource source)
		{
			FakeSource s = source ?? new FakeSource();
			return GeometryMoveSnap.Offset(offset, start, s.SnappedToGrid(start) - start, start, start, range, grid, increment, nearest, false, s);
		}

		private static void AssertVector(double x, double y, Vector2D actual)
		{
			Assert.Equal(x, actual.x, 9);
			Assert.Equal(y, actual.y, 9);
		}

		[Fact]
		public void GridPutsTheItemOnTheGrid()
		{
			MoveSnapResult r = Snap(new Vector2D(60, 30), item, 8, true, false, false, null);
			Assert.True(r.Valid);
			Assert.True(r.OnGrid);
			AssertVector(64, 32, r.Offset);
			AssertVector(320, 288, r.ItemPosition);
			Assert.True(r.Moves(item));
			Assert.Equal(DrawSnapKind.None, r.Target.Kind);

			// An item off the grid lands on it, so the offset is not a grid step
			Vector2D off = new Vector2D(250, 250);
			r = Snap(new Vector2D(60, 30), off, 8, true, false, false, null);
			AssertVector(70, 38, r.Offset);
			AssertVector(320, 288, r.ItemPosition);
		}

		[Fact]
		public void GridThatLeavesTheItemInPlaceMovesNothing()
		{
			MoveSnapResult r = Snap(new Vector2D(5, -7), item, 8, true, false, false, null);
			Assert.True(r.Valid);
			AssertVector(0, 0, r.Offset);
			Assert.False(r.Moves(item));
		}

		[Fact]
		public void GridIncrementKeepsTheItemsDistanceFromTheGrid()
		{
			Vector2D off = new Vector2D(250, 250);
			MoveSnapResult r = Snap(new Vector2D(60, 30), off, 8, false, true, false, null);
			Assert.True(r.OnGrid);
			AssertVector(64, 32, r.Offset);
			AssertVector(314, 282, r.ItemPosition);
		}

		[Fact]
		public void NoSnappingKeepsTheOffset()
		{
			MoveSnapResult r = Snap(new Vector2D(10.4, -7.3), item, 8, false, false, false, null);
			Assert.True(r.Valid);
			Assert.False(r.OnGrid);
			AssertVector(10.4, -7.3, r.Offset);
			Assert.True(r.Moves(item));

			// Without snap to nearest a vertex and a line in range are ignored
			FakeSource source = new FakeSource { Vertex = new Vector2D(268, 250), Line = new Line2D(0, 248, 1000, 248) };
			r = Snap(new Vector2D(10.4, -7.3), item, 8, false, false, false, source);
			AssertVector(10.4, -7.3, r.Offset);
			Assert.Equal(DrawSnapKind.None, r.Target.Kind);
		}

		[Fact]
		public void VertexInRangeTakesTheItemAndBeatsGridAndLine()
		{
			FakeSource source = new FakeSource { Vertex = new Vector2D(322, 285), Line = new Line2D(0, 286, 1000, 286) };
			MoveSnapResult r = Snap(new Vector2D(60, 30), item, 8, true, false, true, source);
			AssertVector(66, 29, r.Offset);
			Assert.True(r.SnappedToVertex);
			Assert.False(r.OnGrid);
			Assert.Equal(DrawSnapKind.Vertex, r.Target.Kind);
			Assert.Equal(new Vector2D(322, 285), r.Target.Position);
			Assert.True(r.Moves(item));

			// Out of range: the grid places the item
			source.Line = null;
			r = Snap(new Vector2D(60, 30), item, 3, true, false, true, source);
			AssertVector(64, 32, r.Offset);
			Assert.False(r.SnappedToVertex);
			Assert.Equal(DrawSnapKind.None, r.Target.Kind);
		}

		[Fact]
		public void VertexInRangeStillTakesTheGridIncrementStep()
		{
			// As the 2D drag always did: the increment's step from the aim is added to the offset onto the vertex
			Vector2D off = new Vector2D(250, 250);
			FakeSource source = new FakeSource { Vertex = new Vector2D(312, 285) };
			MoveSnapResult r = Snap(new Vector2D(60, 30), off, 8, false, true, true, source);
			Assert.True(r.SnappedToVertex);
			Assert.True(r.OnGrid);
			AssertVector(66, 37, r.Offset);
			AssertVector(314, 282, r.ItemPosition);
		}

		[Fact]
		public void LineWithoutGridTakesTheNearestPointOnIt()
		{
			FakeSource source = new FakeSource { Line = new Line2D(0, 0, 0, 300) };
			MoveSnapResult r = Snap(new Vector2D(-251, -6), item, 8, false, false, true, source);
			AssertVector(-256, -6, r.Offset);
			Assert.False(r.OnGrid);
			Assert.Equal(DrawSnapKind.Line, r.Target.Kind);
			Assert.Equal(new Vector2D(0, 300), r.Target.Line.v2);

			// Past the line's end, still in range: its end
			r = Snap(new Vector2D(-253, 48), item, 8, false, false, true, source);
			AssertVector(-256, 44, r.Offset);

			// Out of range of the line
			r = Snap(new Vector2D(-240, -6), item, 8, false, false, true, source);
			AssertVector(-240, -6, r.Offset);
			Assert.Equal(DrawSnapKind.None, r.Target.Kind);
		}

		[Fact]
		public void LineWithGridTakesTheNearestGridCrossing()
		{
			FakeSource source = new FakeSource { Line = new Line2D(0, 0, 0, 300) };
			source.Crossings.Add(new Vector2D(0, 224));
			source.Crossings.Add(new Vector2D(0, 256));
			MoveSnapResult r = Snap(new Vector2D(-251, -6), item, 8, true, false, true, source);
			AssertVector(-256, 0, r.Offset);
			Assert.False(r.OnGrid);
			Assert.Equal(DrawSnapKind.Line, r.Target.Kind);
			Assert.Equal(new Vector2D(), source.AskedGridOffset.Value);

			r = Snap(new Vector2D(-251, -20), item, 8, true, false, true, source);
			AssertVector(-256, -32, r.Offset);

			// Grid increment asks for the crossings of the grid shifted to the item
			Vector2D off = new Vector2D(250, 250);
			source.Crossings.Clear();
			source.Crossings.Add(new Vector2D(0, 218));
			r = Snap(new Vector2D(-246, -30), off, 8, false, true, true, source);
			AssertVector(-250, -32, r.Offset);
			Assert.Equal(new Vector2D(6, 6), source.AskedGridOffset.Value);

			// A line the grid never crosses joins nothing: the grid places the item
			source.Crossings.Clear();
			r = Snap(new Vector2D(-251, -6), item, 8, true, false, true, source);
			AssertVector(-256, 0, r.Offset);
			Assert.True(r.OnGrid);
			Assert.Equal(DrawSnapKind.None, r.Target.Kind);
		}

		[Fact]
		public void BoundsAreTheOutmostCoordinates()
		{
			Vector2D tl, br;
			GeometryMoveSnap.Bounds(new List<Vector2D> { new Vector2D(900, 950), new Vector2D(1000, 900), new Vector2D(940, 1000) }, out tl, out br);
			Assert.Equal(new Vector2D(900, 1000), tl);
			Assert.Equal(new Vector2D(1000, 900), br);
		}

		[Fact]
		public void OffsetKeepsTheMovingSetInsideTheMap()
		{
			FakeSource source = new FakeSource();
			// The item is on the grid; another moving vertex reaches x = 1000 and one y = 992
			Vector2D tl = new Vector2D(896, 992), br = new Vector2D(1000, 896), start = new Vector2D(896, 896);
			Func<double, double, bool, Vector2D> offset = (x, y, grid) =>
				GeometryMoveSnap.Offset(new Vector2D(x, y), start, new Vector2D(), tl, br, 8, grid, false, false, false, source).Offset;

			// Right and top: the outmost vertex stops on the boundary
			AssertVector(24, 32, offset(100, 100, false));
			AssertVector(10, 32, offset(10, 5000, false));

			// Left and bottom
			AssertVector(-1920, -1920, offset(-5000, -5000, false));
			AssertVector(-1920, 10, offset(-1930, 10, false));

			// The clamp comes after the grid, so it can leave the item off the grid
			AssertVector(24, 0, offset(100, 5, true));
			AssertVector(-32, -64, offset(-30, -70, true));
		}

		[Fact]
		public void OffsetThatIsNotANumberIsRefused()
		{
			Assert.False(Snap(new Vector2D(double.NaN, 0), item, 8, true, false, true, null).Valid);
			Assert.False(Snap(new Vector2D(0, double.PositiveInfinity), item, 8, false, false, false, null).Valid);
		}

		[Fact]
		public void WallGrabTakesAnEndInRangeElseTheLine()
		{
			Vector2D a = new Vector2D(0, 0), b = new Vector2D(128, 0);
			Assert.Equal(WallGrabKind.Start, VisualDrawing.WallGrab(a, b, new Vector2D(3, 0), 4));
			Assert.Equal(WallGrabKind.End, VisualDrawing.WallGrab(a, b, new Vector2D(126, 2), 4));
			Assert.Equal(WallGrabKind.Line, VisualDrawing.WallGrab(a, b, new Vector2D(64, 0), 4));

			// The range is a distance, its edge included
			Assert.Equal(WallGrabKind.Start, VisualDrawing.WallGrab(a, b, new Vector2D(4, 0), 4));
			Assert.Equal(WallGrabKind.Line, VisualDrawing.WallGrab(a, b, new Vector2D(3, 3), 4));
			Assert.Equal(WallGrabKind.Line, VisualDrawing.WallGrab(a, b, new Vector2D(64, 0), 0));

			// A wall shorter than the range: the nearer end, the start on a tie
			Vector2D c = new Vector2D(6, 0);
			Assert.Equal(WallGrabKind.End, VisualDrawing.WallGrab(a, c, new Vector2D(4, 0), 8));
			Assert.Equal(WallGrabKind.Start, VisualDrawing.WallGrab(a, c, new Vector2D(2, 0), 8));
			Assert.Equal(WallGrabKind.Start, VisualDrawing.WallGrab(a, c, new Vector2D(3, 0), 8));
		}
	}
}
