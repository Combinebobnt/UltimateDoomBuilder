using System.Collections.Generic;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Geometry;
using Xunit;

namespace Builder.Tests
{
	public class LinedefSplitTests
	{
		private static readonly Vector2D a = new Vector2D(0, 0);
		private static readonly Vector2D b = new Vector2D(100, 0);

		[Fact]
		public void ProjectionClampsToSegment()
		{
			Assert.Equal(new Vector2D(40, 0), LinedefSplit.CursorPoint(a, b, new Vector2D(40, 25), null));
			Assert.Equal(a, LinedefSplit.CursorPoint(a, b, new Vector2D(-30, 5), new List<Vector2D>()));
			Assert.Equal(b, LinedefSplit.CursorPoint(a, b, new Vector2D(130, -5), null));
		}

		[Fact]
		public void NearestGridCrossingWinsOverProjection()
		{
			// The cursor projects to (40,0), but the split must land on a grid crossing, never off the grid
			List<Vector2D> grid = new List<Vector2D> { new Vector2D(32, 0), new Vector2D(64, 0) };
			Assert.Equal(new Vector2D(32, 0), LinedefSplit.CursorPoint(a, b, new Vector2D(40, 25), grid));
			Assert.Equal(new Vector2D(64, 0), LinedefSplit.CursorPoint(a, b, new Vector2D(50, 0), grid));
		}

		[Fact]
		public void EmptyGridFallsBackToProjection()
		{
			// The right-click bug: with snap on and no grid line crossing, the vertex sat at the raw mouse position
			Vector2D p = LinedefSplit.CursorPoint(new Vector2D(0, 0), new Vector2D(10, 10), new Vector2D(2, 6), new List<Vector2D>());
			Assert.Equal(new Vector2D(4, 4), p);
		}

		[Fact]
		public void LineEndsInGridListAreIgnored()
		{
			// GetGridIntersections can return the line's own start; a one-cell line must still split at the cursor
			Vector2D e = new Vector2D(64, 0);
			List<Vector2D> grid = new List<Vector2D> { a, a };
			Assert.Equal(new Vector2D(20, 0), LinedefSplit.CursorPoint(a, e, new Vector2D(20, 9), grid));
			grid.Add(new Vector2D(32, 0));
			Assert.Equal(new Vector2D(32, 0), LinedefSplit.CursorPoint(a, e, new Vector2D(2, 0), grid));
		}

		[Fact]
		public void MidpointOfDiagonal()
		{
			Assert.Equal(new Vector2D(15, -5), LinedefSplit.Midpoint(new Vector2D(10, 0), new Vector2D(20, -10)));
		}

		[Fact]
		public void LandsOnEndRespectsFormatDecimals()
		{
			Vector2D s = new Vector2D(0, 0);
			Vector2D e = new Vector2D(1, 0);
			Vector2D mid = LinedefSplit.Midpoint(s, e);
			Assert.True(LinedefSplit.LandsOnEnd(mid, s, e, 0));
			Assert.False(LinedefSplit.LandsOnEnd(mid, s, e, 3));
			Assert.True(LinedefSplit.LandsOnEnd(new Vector2D(0.0001, 0), s, e, 3));
			Assert.True(LinedefSplit.LandsOnEnd(e, s, e, 3));
		}
	}
}
