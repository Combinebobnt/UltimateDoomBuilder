using System;
using System.Collections.Generic;
using System.Linq;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Geometry;
using Xunit;

namespace Builder.Tests
{
	public class OutlineRingsTests
	{
		private static List<Vector2D> Points(params double[] xy)
		{
			List<Vector2D> result = new List<Vector2D>();
			for(int i = 0; i < xy.Length; i += 2) result.Add(new Vector2D(xy[i], xy[i + 1]));
			return result;
		}

		private static List<IList<Vector2D>> Loops(params List<Vector2D>[] loops)
		{
			return loops.Cast<IList<Vector2D>>().ToList();
		}

		// Counter-clockwise square: the inside is on the walk's left
		private static List<Vector2D> Square(double x1, double y1, double x2, double y2)
		{
			return Points(x1, y1, x2, y1, x2, y2, x1, y2);
		}

		// Clockwise square, as a hole's outline walks with the selection on its left
		private static List<Vector2D> Hole(double x1, double y1, double x2, double y2)
		{
			return Points(x1, y1, x1, y2, x2, y2, x2, y1);
		}

		private static void Bounds(IList<Vector2D> points, out double left, out double bottom, out double right, out double top)
		{
			left = points.Min(p => p.x);
			bottom = points.Min(p => p.y);
			right = points.Max(p => p.x);
			top = points.Max(p => p.y);
		}

		[Fact]
		public void SquareThreeRingsNest()
		{
			RingSet set = OutlineRings.Build(Loops(Square(0, 0, 256, 256)), null, null, 16, 3, 3);
			Assert.Equal(3, set.Fit);
			Assert.Null(set.Problem);
			for(int k = 1; k <= 3; k++)
			{
				double left, bottom, right, top;
				Bounds(set.Rings[k - 1][0].Points, out left, out bottom, out right, out top);
				Assert.Equal(16 * k, left, 3);
				Assert.Equal(16 * k, bottom, 3);
				Assert.Equal(256 - 16 * k, right, 3);
				Assert.Equal(256 - 16 * k, top, 3);
			}
		}

		[Fact]
		public void LShapeShortLegCollapsesOnRingTwo()
		{
			List<Vector2D> l = Points(0, 0, 256, 0, 256, 40, 128, 40, 128, 256, 0, 256);
			Assert.True(OutlineRings.SignedArea(l) > 0);
			RingSet set = OutlineRings.Build(Loops(l), null, null, 16, 4, 3);
			Assert.Equal(1, set.Fit);
			Assert.Equal(ExtrudeProblemKind.Collapse, set.Problem.Kind);

			// The failing ring is kept for the preview
			Assert.Equal(2, set.Rings.Length);
		}

		[Fact]
		public void HourglassNeckRefused()
		{
			List<Vector2D> h = Points(0, 0, 100, 0, 100, 100, 60, 100, 60, 140, 100, 140, 100, 240, 0, 240, 0, 140, 40, 140, 40, 100, 0, 100);
			RingSet set = OutlineRings.Build(Loops(h), null, null, 16, 1, 3);
			Assert.Equal(0, set.Fit);
			Assert.NotNull(set.Problem);
		}

		[Fact]
		public void SegmentDistanceSeesAVertexBetweenTheEnds()
		{
			// The closest points are a vertex and the middle of the other segment, not two endpoints
			Assert.Equal(8.0, OutlineRings.SegmentDistance(new Vector2D(0, 0), new Vector2D(100, 0), new Vector2D(50, 8), new Vector2D(50, 40)), 6);
			Assert.Equal(0.0, OutlineRings.SegmentDistance(new Vector2D(0, 0), new Vector2D(100, 0), new Vector2D(50, -8), new Vector2D(50, 40)), 6);
		}

		[Fact]
		public void SharpCornerOutsetBevelsAndFits()
		{
			List<Vector2D> t = Points(0, 0, 200, 0, 0, 30);
			ExtrudeOffset offset = ExtrudePath.Offset(t, true, -8, 3);
			Assert.True(offset.Points.Count > 3, "the sharp corner should bevel");
			RingSet set = OutlineRings.Build(Loops(t), null, null, -8, 1, 3);
			Assert.Equal(1, set.Fit);
			Assert.Null(set.Problem);
		}

		[Fact]
		public void HoleRingsCollideOnRingTwo()
		{
			RingSet set = OutlineRings.Build(Loops(Square(0, 0, 256, 256), Hole(50, 100, 106, 156)), null, null, 20, 2, 3);
			Assert.Equal(1, set.Fit);
			Assert.Equal(ExtrudeProblemKind.RingsCollide, set.Problem.Kind);
		}

		[Fact]
		public void HoleRingSwallowingTheOuterRingFailsClearance()
		{
			// Ring 2 of the outline lies wholly inside the hole's ring 2: nothing crosses, but it passes over the hole
			RingSet set = OutlineRings.Build(Loops(Square(0, 0, 256, 256), Hole(100, 100, 156, 156)), null, null, 40, 2, 3);
			Assert.Equal(1, set.Fit);
			Assert.Equal(ExtrudeProblemKind.Collapse, set.Problem.Kind);
		}

		[Fact]
		public void PositiveDistanceShrinksOuterAndGrowsHole()
		{
			RingSet set = OutlineRings.Build(Loops(Square(0, 0, 256, 256), Hole(100, 100, 156, 156)), null, null, 16, 1, 3);
			Assert.Equal(1, set.Fit);
			double left, bottom, right, top;
			Bounds(set.Rings[0][0].Points, out left, out bottom, out right, out top);
			Assert.Equal(16, left, 3);
			Assert.Equal(240, right, 3);
			Bounds(set.Rings[0][1].Points, out left, out bottom, out right, out top);
			Assert.Equal(84, left, 3);
			Assert.Equal(172, right, 3);
		}

		[Fact]
		public void NegativeDistanceSkipsVoidHoleNeverOuter()
		{
			List<IList<Vector2D>> loops = Loops(Square(0, 0, 256, 256), Hole(100, 100, 156, 156));
			RingSet set = OutlineRings.Build(loops, new[] { true, true }, null, -16, 1, 3);
			Assert.False(set.Skipped[0]);
			Assert.True(set.Skipped[1]);
			Assert.Equal(1, set.Fit);
			Assert.Null(set.Rings[0][1]);

			// A positive distance never skips
			set = OutlineRings.Build(loops, new[] { false, true }, null, 16, 1, 3);
			Assert.False(set.Skipped[1]);
		}

		[Fact]
		public void NearMissIsTooCloseCrossingIsNot()
		{
			List<IList<Vector2D>> loops = Loops(Square(0, 0, 256, 256));
			Line2D near = new Line2D(new Vector2D(100, 16.5), new Vector2D(100, 100));
			RingSet set = OutlineRings.Build(loops, null, new[] { near }, 16, 1, 3);
			Assert.Equal(0, set.Fit);
			Assert.Equal(ExtrudeProblemKind.TooClose, set.Problem.Kind);

			Line2D crossing = new Line2D(new Vector2D(100, 0), new Vector2D(100, 100));
			set = OutlineRings.Build(loops, null, new[] { crossing }, 16, 1, 3);
			Assert.Equal(1, set.Fit);

			// A ring vertex within a unit of another line, off it
			Line2D corner = new Line2D(new Vector2D(16.5, 0), new Vector2D(16.5, 100));
			set = OutlineRings.Build(loops, null, new[] { corner }, 16, 1, 3);
			Assert.Equal(ExtrudeProblemKind.TooClose, set.Problem.Kind);
		}

		[Fact]
		public void ZeroDecimalsRoundToWholeUnits()
		{
			RingSet set = OutlineRings.Build(Loops(Points(0, 0, 101, 0, 101, 77, 0, 77)), null, null, 10.4, 2, 0);
			Assert.Equal(2, set.Fit);
			foreach(List<ExtrudeOffset> ring in set.Rings)
				foreach(Vector2D p in ring[0].Points)
					Assert.True(p.x == Math.Round(p.x) && p.y == Math.Round(p.y), p.ToString());
		}

		[Fact]
		public void ZeroDistanceIsAProblem()
		{
			RingSet set = OutlineRings.Build(Loops(Square(0, 0, 64, 64)), null, null, 0, 1, 3);
			Assert.Equal(0, set.Fit);
			Assert.Equal(ExtrudeProblemKind.ZeroDistance, set.Problem.Kind);
		}

		[Fact]
		public void RingsAreCapped()
		{
			RingSet set = OutlineRings.Build(Loops(Square(0, 0, 4096, 4096)), null, null, 8, 100, 3);
			Assert.Equal(OutlineRings.MAX_RINGS, set.Fit);
		}

		[Fact]
		public void LevelsInset()
		{
			List<IList<Vector2D>> loops = Loops(Square(0, 0, 256, 256));
			RingSet set = OutlineRings.Build(loops, null, null, 16, 3, 3);
			Assert.Equal(0, OutlineRings.LevelAt(new Vector2D(8, 128), loops, set, 16));
			Assert.Equal(1, OutlineRings.LevelAt(new Vector2D(20, 128), loops, set, 16));
			Assert.Equal(2, OutlineRings.LevelAt(new Vector2D(40, 128), loops, set, 16));
			Assert.Equal(3, OutlineRings.LevelAt(new Vector2D(128, 128), loops, set, 16));
		}

		[Fact]
		public void LevelsOutset()
		{
			List<IList<Vector2D>> loops = Loops(Square(0, 0, 256, 256));
			RingSet set = OutlineRings.Build(loops, null, null, -16, 2, 3);
			Assert.Equal(0, OutlineRings.LevelAt(new Vector2D(128, 128), loops, set, -16));
			Assert.Equal(1, OutlineRings.LevelAt(new Vector2D(-8, 128), loops, set, -16));
			Assert.Equal(2, OutlineRings.LevelAt(new Vector2D(-24, 128), loops, set, -16));
			Assert.Equal(-1, OutlineRings.LevelAt(new Vector2D(-40, 128), loops, set, -16));
		}

		[Fact]
		public void LevelsWithHole()
		{
			List<IList<Vector2D>> loops = Loops(Square(0, 0, 256, 256), Hole(100, 100, 156, 156));
			RingSet set = OutlineRings.Build(loops, null, null, 16, 1, 3);

			// Next to either loop is level 0, between both rings level 1, the hole itself never counts
			Assert.Equal(0, OutlineRings.LevelAt(new Vector2D(8, 128), loops, set, 16));
			Assert.Equal(0, OutlineRings.LevelAt(new Vector2D(92, 128), loops, set, 16));
			Assert.Equal(1, OutlineRings.LevelAt(new Vector2D(50, 128), loops, set, 16));
			Assert.Equal(0, OutlineRings.LevelAt(new Vector2D(128, 128), loops, set, 16));
		}

		[Fact]
		public void LevelsWithSkippedLoop()
		{
			List<IList<Vector2D>> loops = Loops(Square(0, 0, 256, 256), Hole(100, 100, 156, 156));
			RingSet set = OutlineRings.Build(loops, new[] { false, true }, null, -16, 1, 3);
			Assert.Equal(0, OutlineRings.LevelAt(new Vector2D(50, 50), loops, set, -16));
			Assert.Equal(1, OutlineRings.LevelAt(new Vector2D(-8, 50), loops, set, -16));

			// Inside the skipped hole: outside every region, so it never steps
			Assert.Equal(-1, OutlineRings.LevelAt(new Vector2D(128, 128), loops, set, -16));
		}
	}
}
