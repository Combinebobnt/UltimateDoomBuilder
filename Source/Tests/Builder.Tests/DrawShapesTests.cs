using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Geometry;
using Xunit;

namespace Builder.Tests
{
	public class DrawShapesTests
	{
		private static readonly Vector2D S = new Vector2D(0, 0);
		private static readonly Vector2D E = new Vector2D(128, 64);

		private static void Bounds(Vector2D[] shape, out double minx, out double miny, out double maxx, out double maxy)
		{
			minx = miny = double.MaxValue;
			maxx = maxy = double.MinValue;
			foreach(Vector2D v in shape)
			{
				minx = Math.Min(minx, v.x);
				miny = Math.Min(miny, v.y);
				maxx = Math.Max(maxx, v.x);
				maxy = Math.Max(maxy, v.y);
			}
		}

		[Fact]
		public void RectangleOfAPointIsEmptyAndOfALineIsTwoPoints()
		{
			int bevel;
			Assert.Empty(DrawShapes.Rectangle(S, S, 0, 0, 16, 2, out bevel));
			Assert.Equal(0, bevel);

			Vector2D[] line = DrawShapes.Rectangle(S, new Vector2D(0, 64), 0, 64, 16, 2, out bevel);
			Assert.Equal(2, line.Length);
			Assert.Equal(0, bevel);
		}

		[Fact]
		public void RectangleBevelClampsToHalfTheShortSideKeepingItsSign()
		{
			int bevel;
			DrawShapes.Rectangle(S, E, 128, 64, 100, 0, out bevel);
			Assert.Equal(32, bevel);
			DrawShapes.Rectangle(S, E, 128, 64, -100, 0, out bevel);
			Assert.Equal(-32, bevel);
			DrawShapes.Rectangle(S, E, 128, 64, 8, 0, out bevel);
			Assert.Equal(8, bevel);
		}

		[Fact]
		public void RectanglePointCountFollowsSubdivisions()
		{
			int bevel;
			Assert.Equal(5, DrawShapes.Rectangle(S, E, 128, 64, 0, 4, out bevel).Length);
			foreach(int sub in new[] { DrawShapes.RECTANGLE_MIN_SUBDIVISIONS, 3, DrawShapes.RECTANGLE_MAX_SUBDIVISIONS })
			{
				Vector2D[] shape = DrawShapes.Rectangle(S, E, 128, 64, 16, sub, out bevel);
				Assert.Equal(4 * (sub + 2) + 1, shape.Length);
				Assert.True(shape[0] == shape[shape.Length - 1], "not closed at " + sub + " subdivisions");
			}
		}

		[Fact]
		public void EllipseOfAPointIsEmptyAndOfALineIsTwoPoints()
		{
			int bevel = 7;
			Assert.Empty(DrawShapes.Ellipse(S, S, 0, 0, 8, 0, 0, ref bevel));
			Assert.Equal(2, DrawShapes.Ellipse(S, new Vector2D(64, 0), 64, 0, 8, 0, 0, ref bevel).Length);
			Assert.Equal(7, bevel);
		}

		[Fact]
		public void EllipsePointCountAtTheLimitsAndFitsTheBox()
		{
			foreach(int sub in new[] { DrawShapes.ELLIPSE_MIN_SUBDIVISIONS, DrawShapes.ELLIPSE_MAX_SUBDIVISIONS })
			{
				int bevel = 0;
				Vector2D[] shape = DrawShapes.Ellipse(S, E, 128, 64, sub, 0, Angle2D.DegToRad(30), ref bevel);
				Assert.Equal(sub + 1, shape.Length);
				Assert.True(shape[0] == shape[sub], "not closed at " + sub);

				double minx, miny, maxx, maxy;
				Bounds(shape, out minx, out miny, out maxx, out maxy);
				Assert.True(Math.Abs(minx - S.x) < 1e-6 && Math.Abs(maxx - E.x) < 1e-6 && Math.Abs(miny - S.y) < 1e-6 && Math.Abs(maxy - E.y) < 1e-6,
					$"{sub} points: box {minx},{miny} - {maxx},{maxy}");
			}
		}

		[Fact]
		public void EllipseSpikinessIsIgnoredUnderSixPointsAndClampedWhenNegative()
		{
			int bevel = 5;
			DrawShapes.Ellipse(S, E, 128, 64, 5, 16, 0, ref bevel);
			Assert.Equal(0, bevel);
			DrawShapes.Ellipse(S, E, 128, 64, 8, 16, 0, ref bevel);
			Assert.Equal(16, bevel);
			DrawShapes.Ellipse(S, E, 128, 64, 8, -100, 0, ref bevel);
			Assert.Equal(-31, bevel);
		}

		[Fact]
		public void RectangleCornersFromCentreDoubleTheBox()
		{
			Vector2D start, end;
			int w, h;
			Assert.True(DrawShapes.RectangleCorners(new Vector2D(0, 0), new Vector2D(10.4, -20.6), true, out start, out end, out w, out h));
			Assert.True(start == new Vector2D(-10.4, -20.6) && end == new Vector2D(10.4, 20.6), $"{start} - {end}");
			Assert.Equal(21, w);
			Assert.Equal(41, h);

			Assert.False(DrawShapes.RectangleCorners(new Vector2D(double.NaN, 0), new Vector2D(1, 1), false, out start, out end, out w, out h));
		}

		[Fact]
		public void GridCornersRelativeKeepTheFirstPointAndTruncate()
		{
			Vector2D start, end;
			int w, h;
			Assert.True(DrawShapes.GridCorners(new Vector2D(10.7, 0), new Vector2D(0, 5.9), true, out start, out end, out w, out h));
			Assert.True(start == new Vector2D(10.7, 0) && end == new Vector2D(0, 5.9), $"{start} - {end}");
			Assert.Equal(-10, w);
			Assert.Equal(5, h);

			Assert.True(DrawShapes.GridCorners(new Vector2D(10.7, 0), new Vector2D(0, 5.9), false, out start, out end, out w, out h));
			Assert.True(start == new Vector2D(0, 0) && end == new Vector2D(10.7, 5.9), $"{start} - {end}");
			Assert.Equal(10, w);
		}

		private static GridShapeOptions Grid(int h, int v, bool triangulate = false)
		{
			return new GridShapeOptions { HorizontalSlices = h, VerticalSlices = v, Triangulate = triangulate, LockMode = DrawGridMode.GridLockMode.NONE };
		}

		[Fact]
		public void GridOfALineIsSlicedAndOfAPointIsEmpty()
		{
			int sh, sv;
			Assert.Empty(DrawShapes.Grid(S, S, 0, 0, Grid(3, 3), 32, 32, 32, 32, true, out sh, out sv));

			List<Vector2D[]> line = DrawShapes.Grid(S, new Vector2D(96, 0), 96, 0, Grid(3, 3), 32, 32, 32, 32, true, out sh, out sv);
			Assert.Equal(3, line.Count);
			Assert.True(line[2][1] == new Vector2D(96, 0), "last slice ends at " + line[2][1]);
		}

		[Fact]
		public void GridOneCellTriangulatedIsOneSevenPointPath()
		{
			int sh, sv;
			List<Vector2D[]> one = DrawShapes.Grid(S, E, 128, 64, Grid(1, 1, true), 32, 32, 32, 32, true, out sh, out sv);
			Assert.Single(one);
			Assert.Equal(7, one[0].Length);
		}

		[Fact]
		public void GridLockBothTakesSlicesFromTheGridSize()
		{
			int sh, sv;
			GridShapeOptions o = Grid(3, 3);
			o.LockMode = DrawGridMode.GridLockMode.BOTH;
			List<Vector2D[]> g = DrawShapes.Grid(S, E, 128, 64, o, 32, 16, 32, 16, false, out sh, out sv);
			Assert.Equal(4, sh);
			Assert.Equal(4, sv);
			Assert.Equal(1 + 3 + 3, g.Count);
		}
	}
}
