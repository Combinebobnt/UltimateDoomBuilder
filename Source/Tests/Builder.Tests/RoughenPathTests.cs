using System;
using System.Collections.Generic;
using System.Linq;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Geometry;
using Xunit;

namespace Builder.Tests
{
	public class RoughenPathTests
	{
		private static RoughenOptions Opts(double segment = 32, double displacement = 8, int seed = 1, int decimals = 3)
		{
			return new RoughenOptions { Segment = segment, Displacement = displacement, Seed = seed, Decimals = decimals };
		}

		// Signed distance from p to the line a->b, positive on the left
		private static double Offset(Vector2D a, Vector2D b, Vector2D p)
		{
			Vector2D d = (b - a).GetNormal();
			return (p.x - a.x) * -d.y + (p.y - a.y) * d.x;
		}

		private static RoughenLine Line(List<Vector2D> points, int start, int end, bool unchanged = false)
		{
			return new RoughenLine { Points = points, StartVertex = start, EndVertex = end, Unchanged = unchanged };
		}

		private static RoughenOther Other(double x1, double y1, double x2, double y2, int start, int end)
		{
			return new RoughenOther { Start = new Vector2D(x1, y1), End = new Vector2D(x2, y2), StartVertex = start, EndVertex = end };
		}

		[Fact]
		public void PointCountRoundsHalfUpAndCaps()
		{
			Assert.Equal(0, RoughenPath.PointCount(7, 32));
			Assert.Equal(0, RoughenPath.PointCount(8, 32));
			Assert.Equal(1, RoughenPath.PointCount(64, 32));
			Assert.Equal(2, RoughenPath.PointCount(80, 32));
			Assert.Equal(2, RoughenPath.PointCount(100, 32));

			// 20 units at segment 2 would make 9 points; segments stay 4 units or longer
			Assert.Equal(4, RoughenPath.PointCount(20, 2));
			Assert.Equal(1, RoughenPath.PointCount(12, 8));

			List<Vector2D> p = RoughenPath.Points(new Vector2D(0, 0), new Vector2D(100, 0), 0, Opts());
			Assert.Equal(4, p.Count);
		}

		[Fact]
		public void SameSeedSameShapeEitherDirection()
		{
			Vector2D a = new Vector2D(10, 20);
			Vector2D b = new Vector2D(300, 140);
			List<Vector2D> p1 = RoughenPath.Points(a, b, 1, Opts(displacement: 24));
			List<Vector2D> p2 = RoughenPath.Points(a, b, 1, Opts(displacement: 24));
			Assert.Equal(p1, p2);

			// Reversed line, flipped side: the same points in reverse order
			List<Vector2D> rev = RoughenPath.Points(b, a, -1, Opts(displacement: 24));
			rev.Reverse();
			Assert.Equal(p1, rev);

			List<Vector2D> other = RoughenPath.Points(a, b, 1, Opts(displacement: 24, seed: 2));
			Assert.False(p1.SequenceEqual(other), "a different seed gave the same points");

			// Moving the ends keeps the random values: the key positions seed the line
			List<Vector2D> moved = RoughenPath.Points(a + new Vector2D(0, 5), b, a, b, 0, Opts(displacement: 24));
			List<Vector2D> unmoved = RoughenPath.Points(a, b, 0, Opts(displacement: 24));
			Assert.Equal(unmoved.Count, moved.Count);
			for(int i = 1; i < moved.Count - 1; i++)
			{
				double om = Offset(moved[0], b, moved[i]);
				double ou = Offset(a, b, unmoved[i]);
				Assert.True(Math.Abs(om - ou) < 0.003, $"point {i}: offset {om} on the moved line, {ou} on the original");
			}
		}

		[Fact]
		public void PointsStayWithinDisplacementAndSide()
		{
			Vector2D a = new Vector2D(0, 0);
			Vector2D b = new Vector2D(512, 64);
			for(int seed = 0; seed < 20; seed++)
			{
				foreach(int side in new[] { -1, 0, 1 })
				{
					List<Vector2D> p = RoughenPath.Points(a, b, side, Opts(displacement: 20, seed: seed));
					Assert.True(p[0] == a && p[p.Count - 1] == b, "ends moved");
					for(int i = 1; i < p.Count - 1; i++)
					{
						double off = Offset(a, b, p[i]);
						Assert.True(Math.Abs(off) <= 20.001, $"offset {off} beyond the displacement");
						if(side > 0) Assert.True(off >= -0.001, $"offset {off} on the wrong side");
						if(side < 0) Assert.True(off <= 0.001, $"offset {off} on the wrong side");

						// Taper: no point sits further from the line than from the nearer end along it
						double along = Vector2D.DotProduct(p[i] - a, (b - a).GetNormal());
						double nearer = Math.Min(along, (b - a).GetLength() - along);
						Assert.True(Math.Abs(off) <= nearer + 0.01, $"point {i} offset {off} at {nearer} from the end");
					}
				}
			}
		}

		[Fact]
		public void ZeroDisplacementAndWholeCoordinates()
		{
			Vector2D a = new Vector2D(0, 0);
			Vector2D b = new Vector2D(256, 0);
			List<Vector2D> flat = RoughenPath.Points(a, b, 0, Opts(displacement: 0));
			Assert.Equal(9, flat.Count);
			Assert.All(flat, p => Assert.True(p.y == 0, "point off the line"));

			List<Vector2D> whole = RoughenPath.Points(new Vector2D(3, 7), new Vector2D(97, 41), 0, Opts(segment: 8, displacement: 3, decimals: 0));
			Assert.All(whole, p => Assert.True(p.x == Math.Round(p.x) && p.y == Math.Round(p.y), $"{p} is not whole"));
			for(int i = 1; i < whole.Count; i++) Assert.True(whole[i] != whole[i - 1], "duplicate point");
		}

		[Fact]
		public void CornerMovesAlongBisector()
		{
			Vector2D prev = new Vector2D(-100, 0);
			Vector2D corner = new Vector2D(0, 0);
			Vector2D next = new Vector2D(0, 100);
			Vector2D bisector = new Vector2D(-1, 1).GetNormal();
			for(int seed = 0; seed < 10; seed++)
			{
				Vector2D m = RoughenPath.Corner(prev, corner, next, 1, Opts(displacement: 16, seed: seed, decimals: 0));
				Vector2D d = m - corner;
				Assert.True(m.x == Math.Round(m.x) && m.y == Math.Round(m.y), "not rounded");
				Assert.True(d.GetLength() <= 16 + 1, "moved beyond the displacement");
				Assert.True(Vector2D.DotProduct(d, bisector) >= 0, "moved to the wrong side");
				Assert.True(Math.Abs(d.x + d.y) <= 1, $"{d} is off the bisector");

				Vector2D again = RoughenPath.Corner(prev, corner, next, 1, Opts(displacement: 16, seed: seed, decimals: 0));
				Assert.Equal(m, again);
				Vector2D reversed = RoughenPath.Corner(next, corner, prev, -1, Opts(displacement: 16, seed: seed, decimals: 0));
				Assert.Equal(m, reversed);
			}

			// Folded back: the normals cancel
			Assert.Equal(corner, RoughenPath.Corner(prev, corner, new Vector2D(-50, 0), 0, Opts(displacement: 16)));
		}

		[Fact]
		public void ValidateAcceptsCleanShapes()
		{
			RoughenOptions o = Opts(displacement: 16);
			List<RoughenLine> one = new List<RoughenLine> { Line(RoughenPath.Points(new Vector2D(0, 0), new Vector2D(256, 0), 0, o), 0, 1) };
			Assert.Null(RoughenPath.Validate(one, new List<RoughenOther>()));

			// One wall of a square room, the other three walls unselected
			List<RoughenOther> walls = new List<RoughenOther> { Other(256, 0, 256, 256, 1, 2), Other(256, 256, 0, 256, 2, 3), Other(0, 256, 0, 0, 3, 0) };
			for(int seed = 0; seed < 10; seed++)
			{
				List<RoughenLine> wall = new List<RoughenLine> { Line(RoughenPath.Points(new Vector2D(0, 0), new Vector2D(256, 0), 0, Opts(displacement: 16, seed: seed)), 0, 1) };
				Assert.Null(RoughenPath.Validate(wall, walls));
			}

			// Two selected lines at a right angle
			List<RoughenLine> right = new List<RoughenLine>
			{
				Line(RoughenPath.Points(new Vector2D(0, 0), new Vector2D(256, 0), 0, o), 0, 1),
				Line(RoughenPath.Points(new Vector2D(0, 0), new Vector2D(0, 256), 0, o), 0, 2),
			};
			Assert.Null(RoughenPath.Validate(right, new List<RoughenOther>()));
		}

		[Fact]
		public void ValidateReportsContacts()
		{
			// A 10 degree corner with a large displacement
			double a = 10 * Math.PI / 180;
			RoughenOptions big = Opts(displacement: 128);
			List<RoughenLine> tight = new List<RoughenLine>
			{
				Line(RoughenPath.Points(new Vector2D(0, 0), new Vector2D(512, 0), 0, big), 0, 1),
				Line(RoughenPath.Points(new Vector2D(0, 0), new Vector2D(512 * Math.Cos(a), 512 * Math.Sin(a)), 0, big), 0, 2),
			};
			Assert.NotNull(RoughenPath.Validate(tight, new List<RoughenOther>()));

			// Through an unselected line
			List<RoughenLine> line = new List<RoughenLine> { Line(RoughenPath.Points(new Vector2D(0, 0), new Vector2D(256, 0), 1, Opts(displacement: 32)), 0, 1) };
			RoughenProblem through = RoughenPath.Validate(line, new List<RoughenOther> { Other(128, -100, 128, 100, 10, 11) });
			Assert.NotNull(through);
			Assert.Equal(0, through.Line);

			// A generated point on an unselected line's end that isn't a shared vertex
			List<RoughenLine> flat = new List<RoughenLine> { Line(RoughenPath.Points(new Vector2D(0, 0), new Vector2D(256, 0), 0, Opts(displacement: 0)), 0, 1) };
			Assert.NotNull(RoughenPath.Validate(flat, new List<RoughenOther> { Other(64, 0, 64, -50, 10, 11) }));

			// Two non-collinear lines whose generated points meet at (64, 0)
			List<RoughenLine> twins = new List<RoughenLine>
			{
				Line(RoughenPath.Points(new Vector2D(0, 0), new Vector2D(256, 0), 0, Opts(displacement: 0)), 0, 1),
				Line(RoughenPath.Points(new Vector2D(64, -64), new Vector2D(64, 64), 0, Opts(displacement: 0)), 2, 3),
			};
			Assert.True(twins[1].Points.Contains(new Vector2D(64, 0)), "fixture: no generated point at (64, 0)");
			Assert.NotNull(RoughenPath.Validate(twins, new List<RoughenOther>()));

			// A generated point closer than the stitch distance to an unselected line, without touching it
			List<RoughenLine> close = new List<RoughenLine> { Line(new List<Vector2D> { new Vector2D(0, 0), new Vector2D(64, 0.004), new Vector2D(128, 0) }, 0, 1) };
			Assert.NotNull(RoughenPath.Validate(close, new List<RoughenOther> { Other(64, 0, 64, -50, 10, 11) }));
			Assert.Null(RoughenPath.Validate(close, new List<RoughenOther> { Other(64, -0.1, 64, -50, 10, 11) }));

			// Across a selected line that got no points
			List<RoughenLine> cross = new List<RoughenLine>
			{
				Line(new List<Vector2D> { new Vector2D(128, -100), new Vector2D(128, 100) }, 5, 6, true),
				Line(RoughenPath.Points(new Vector2D(0, 0), new Vector2D(256, 0), 1, Opts(displacement: 32)), 0, 1),
			};
			RoughenProblem crossing = RoughenPath.Validate(cross, new List<RoughenOther>());
			Assert.NotNull(crossing);
			Assert.Equal(1, crossing.Line);
		}

		[Fact]
		public void ValidateExcusesUnchangedLines()
		{
			// Two selected lines left as they are may keep a contact the map already has
			List<RoughenLine> overlap = new List<RoughenLine>
			{
				Line(new List<Vector2D> { new Vector2D(0, 0), new Vector2D(128, 0) }, 0, 1, true),
				Line(new List<Vector2D> { new Vector2D(64, -64), new Vector2D(64, 64) }, 2, 3, true),
			};
			Assert.Null(RoughenPath.Validate(overlap, new List<RoughenOther>()));

			// An unchanged line isn't tested against unselected lines either
			Assert.Null(RoughenPath.Validate(new List<RoughenLine> { overlap[0] }, new List<RoughenOther> { Other(64, -64, 64, 64, 2, 3) }));

			// The same lines, changed, are refused
			overlap[0].Unchanged = false;
			Assert.NotNull(RoughenPath.Validate(overlap, new List<RoughenOther>()));
			Assert.NotNull(RoughenPath.Validate(new List<RoughenLine> { overlap[0] }, new List<RoughenOther> { Other(64, -64, 64, 64, 2, 3) }));
		}

		[Fact]
		public void BackOffsetDeltas()
		{
			List<Vector2D> straight = new List<Vector2D> { new Vector2D(0, 0), new Vector2D(32.5, 0), new Vector2D(65, 0), new Vector2D(100, 0) };
			Assert.Equal(new[] { 0, 0, 0 }, RoughenPath.BackOffsetDeltas(straight));

			// Truncating each term, not the difference: path 25.2 and straight 21.9 give 4, not 3
			double h = Math.Sqrt(12.6 * 12.6 - 10.95 * 10.95);
			List<Vector2D> zig = new List<Vector2D> { new Vector2D(-10, 0), new Vector2D(0, 0), new Vector2D(10.95, h), new Vector2D(21.9, 0) };
			Assert.Equal(new[] { 4, 0, 0 }, RoughenPath.BackOffsetDeltas(zig));
		}
	}
}
