using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Geometry;
using Xunit;

namespace Builder.Tests
{
	public class DrawingSymmetryTests
	{
		private static readonly Vector2D P = new Vector2D(64, 32);

		private static List<DrawnVertex> Path(params double[] xy)
		{
			List<DrawnVertex> result = new List<DrawnVertex>();
			for(int i = 0; i < xy.Length; i += 2)
			{
				DrawnVertex v = new DrawnVertex();
				v.pos = new Vector2D(xy[i], xy[i + 1]);
				v.stitch = true;
				v.stitchline = true;
				result.Add(v);
			}
			return result;
		}

		private static void Equal(List<DrawnVertex> expected, List<DrawnVertex> actual)
		{
			Assert.True(expected.Count == actual.Count, $"expected {expected.Count} points, got {actual.Count}: {Show(actual)}");
			for(int i = 0; i < expected.Count; i++)
				Assert.True(Math.Abs(expected[i].pos.x - actual[i].pos.x) < 1e-9 && Math.Abs(expected[i].pos.y - actual[i].pos.y) < 1e-9,
					$"point {i}: expected {expected[i].pos}, got {actual[i].pos} in {Show(actual)}");
		}

		private static string Show(List<DrawnVertex> path)
		{
			List<string> parts = new List<string>();
			foreach(DrawnVertex v in path) parts.Add(v.pos.ToString());
			return string.Join(" ", parts);
		}

		private static double SignedArea(List<DrawnVertex> p)
		{
			double a = 0;
			for(int i = 0; i < p.Count - 1; i++) a += p[i].pos.x * p[i + 1].pos.y - p[i + 1].pos.x * p[i].pos.y;
			return a / 2;
		}

		[Fact]
		public void OpenPathOffAxisGetsReversedMirrorWithStitchFlags()
		{
			List<DrawnVertex> p = Path(0, 0, 32, 0, 32, 64);
			DrawnVertex loose = p[1];
			loose.stitch = false;
			p[1] = loose;

			List<List<DrawnVertex>> r = DrawingSymmetry.Mirror(p, P, true, false);
			Assert.Equal(2, r.Count);
			Equal(p, r[0]);
			Equal(Path(96, 64, 96, 0, 128, 0), r[1]);
			Assert.False(r[1][1].stitch);
			Assert.True(r[1][0].stitch);
		}

		[Fact]
		public void LastOrFirstPointOnAxisMergesIntoOneOpenPath()
		{
			List<List<DrawnVertex>> r = DrawingSymmetry.Mirror(Path(0, 0, 0, 64, 64, 64), P, true, false);
			Assert.Single(r);
			Equal(Path(0, 0, 0, 64, 64, 64, 128, 64, 128, 0), r[0]);

			r = DrawingSymmetry.Mirror(Path(64, 64, 0, 64, 0, 0), P, true, false);
			Assert.Single(r);
			Equal(Path(128, 0, 128, 64, 64, 64, 0, 64, 0, 0), r[0]);
		}

		[Fact]
		public void BothEndsOnAxisClosesOneLoopKeepingWinding()
		{
			List<DrawnVertex> p = Path(64, 0, 0, 32, 64, 64);
			List<List<DrawnVertex>> r = DrawingSymmetry.Mirror(p, P, true, false);
			Assert.Single(r);
			Equal(Path(64, 0, 0, 32, 64, 64, 128, 32, 64, 0), r[0]);

			List<DrawnVertex> closedhalf = new List<DrawnVertex>(p) { p[0] };
			Assert.Equal(Math.Sign(SignedArea(closedhalf)), Math.Sign(SignedArea(r[0])));
		}

		[Fact]
		public void BothEndsOnAxisButCrossingDoesNotMerge()
		{
			List<DrawnVertex> p = Path(64, 0, 0, 32, 96, 48, 64, 64);
			List<List<DrawnVertex>> r = DrawingSymmetry.Mirror(p, P, true, false);
			Assert.Equal(2, r.Count);
			Equal(p, r[0]);
			Equal(Path(64, 64, 32, 48, 128, 32, 64, 0), r[1]);
		}

		[Fact]
		public void CoreRunningAlongAxisSplitsAtTheRun()
		{
			// Each piece between on-axis runs merges on its own; the run is drawn once, by itself
			List<List<DrawnVertex>> r = DrawingSymmetry.Mirror(Path(64, 0, 0, 16, 64, 32, 64, 48, 0, 56, 64, 64), P, true, false);
			Assert.Equal(3, r.Count);
			Equal(Path(64, 0, 0, 16, 64, 32, 128, 16, 64, 0), r[0]);
			Equal(Path(64, 48, 0, 56, 64, 64, 128, 56, 64, 48), r[1]);
			Equal(Path(64, 32, 64, 48), r[2]);

			// Ends off the axis: each piece merges from its on-axis end
			r = DrawingSymmetry.Mirror(Path(0, 0, 64, 16, 64, 32, 0, 48), P, true, false);
			Assert.Equal(3, r.Count);
			Equal(Path(0, 0, 64, 16, 128, 0), r[0]);
			Equal(Path(128, 48, 64, 32, 0, 48), r[1]);
			Equal(Path(64, 16, 64, 32), r[2]);

			// A single interior touch still merges
			r = DrawingSymmetry.Mirror(Path(64, 0, 0, 16, 64, 32, 0, 48, 64, 64), P, true, false);
			Assert.Single(r);
			Assert.Equal(9, r[0].Count);
		}

		[Fact]
		public void BothAxesMirrorEndRunsToo()
		{
			// x-pass: loop plus the run (64,-32)-(64,0); y-pass (axis y=32) mirrors each
			List<List<DrawnVertex>> r = DrawingSymmetry.Mirror(Path(64, -32, 64, 0, 0, 16, 64, 24), P, true, true);
			Assert.Equal(4, r.Count);
			Equal(Path(64, -32, 64, 0), r[2]);
			Equal(Path(64, 64, 64, 96), r[3]);
		}

		[Fact]
		public void ClosedPathsNeverMergeAndKeepWinding()
		{
			List<DrawnVertex> square = Path(0, 0, 32, 0, 32, 32, 0, 32, 0, 0);
			List<List<DrawnVertex>> r = DrawingSymmetry.Mirror(square, P, true, false);
			Assert.Equal(2, r.Count);
			Assert.Equal(Math.Sign(SignedArea(r[0])), Math.Sign(SignedArea(r[1])));

			List<DrawnVertex> onaxis = Path(64, 0, 96, 0, 96, 32, 64, 32, 64, 0);
			Assert.Equal(2, DrawingSymmetry.Mirror(onaxis, P, true, false).Count);
		}

		[Fact]
		public void OnAxisEndRunsComeOutAsSeparatePaths()
		{
			// Leading run (64,-32)-(64,0), then out to the left and back to the axis
			List<List<DrawnVertex>> lead = DrawingSymmetry.Mirror(Path(64, -32, 64, 0, 0, 32, 64, 64), P, true, false);
			Assert.Equal(2, lead.Count);
			Equal(Path(64, 0, 0, 32, 64, 64, 128, 32, 64, 0), lead[0]);
			Equal(Path(64, -32, 64, 0), lead[1]);

			List<List<DrawnVertex>> trail = DrawingSymmetry.Mirror(Path(64, 0, 0, 32, 64, 64, 64, 96), P, true, false);
			Assert.Equal(2, trail.Count);
			Equal(Path(64, 0, 0, 32, 64, 64, 128, 32, 64, 0), trail[0]);
			Equal(Path(64, 64, 64, 96), trail[1]);

			// No output path doubles back on a segment
			foreach(List<List<DrawnVertex>> r in new[] { lead, trail })
				foreach(List<DrawnVertex> path in r)
					for(int i = 0; i + 2 < path.Count; i++)
						Assert.False(Same(path[i].pos, path[i + 2].pos), Show(path));
		}

		private static bool Same(Vector2D a, Vector2D b)
		{
			return Math.Abs(a.x - b.x) < 1e-9 && Math.Abs(a.y - b.y) < 1e-9;
		}

		[Fact]
		public void ConsecutiveDuplicatesAreDropped()
		{
			List<List<DrawnVertex>> r = DrawingSymmetry.Mirror(Path(0, 0, 0, 0, 32, 0, 32, 0.0004, 32, 64), P, true, false);
			Assert.Equal(2, r.Count);
			Equal(Path(0, 0, 32, 0, 32, 64), r[0]);
			Assert.Equal(3, r[1].Count);
		}

		[Fact]
		public void SymmetricOrOnAxisPathsAreNotCopied()
		{
			List<DrawnVertex> box = Path(32, 0, 96, 0, 96, 64, 32, 64, 32, 0);
			Assert.Single(DrawingSymmetry.Mirror(box, P, true, false));

			// Same box started mid-edge
			Assert.Single(DrawingSymmetry.Mirror(Path(96, 0, 96, 64, 32, 64, 32, 0, 96, 0), P, true, false));

			Assert.Single(DrawingSymmetry.Mirror(Path(64, 0, 64, 64), P, true, false));
			Assert.Single(DrawingSymmetry.Mirror(Path(0, 0, 128, 0), P, true, false));
		}

		[Fact]
		public void FewerThanTwoPointsUnchanged()
		{
			Assert.Single(DrawingSymmetry.Mirror(Path(), P, true, true));
			List<List<DrawnVertex>> r = DrawingSymmetry.Mirror(Path(0, 0), P, true, true);
			Assert.Single(r);
			Equal(Path(0, 0), r[0]);
		}

		[Fact]
		public void BothAxesQuarterPathClosesOneLoop()
		{
			List<List<DrawnVertex>> r = DrawingSymmetry.Mirror(Path(64, 96, 0, 96, 0, 32), P, true, true);
			Assert.Single(r);
			List<DrawnVertex> loop = r[0];
			Assert.True(Same(loop[0].pos, loop[loop.Count - 1].pos), Show(loop));
			Assert.Equal(9, loop.Count);
			foreach(DrawnVertex v in Path(0, 96, 128, 96, 0, -32, 128, -32))
				Assert.True(loop.Exists(x => Same(x.pos, v.pos)), v.pos + " missing from " + Show(loop));
		}

		[Fact]
		public void BothAxesNoContactGivesFourCopies()
		{
			List<DrawnVertex> p = Path(0, 64, 16, 80, 32, 64);
			List<List<DrawnVertex>> r = DrawingSymmetry.Mirror(p, P, true, true);
			Assert.Equal(4, r.Count);
			Equal(p, r[0]);
			List<DrawnVertex> rotated = new List<DrawnVertex>();
			foreach(DrawnVertex v in p)
			{
				DrawnVertex m = v;
				m.pos = PivotMath.RotatedAbout(v.pos, P, Math.PI);
				rotated.Add(m);
			}
			Equal(rotated, r[3]);
		}

		[Fact]
		public void AxisToleranceKeepsOriginalCoordinate()
		{
			List<List<DrawnVertex>> r = DrawingSymmetry.Mirror(Path(0, 0, 63.9995, 64), P, true, false);
			Assert.Single(r);
			Assert.Equal(3, r[0].Count);
			Assert.Equal(63.9995, r[0][1].pos.x);

			Assert.Equal(2, DrawingSymmetry.Mirror(Path(0, 0, 63.99, 64), P, true, false).Count);
		}

		[Fact]
		public void AnyOutsideFindsMirrorPastBoundary()
		{
			List<List<DrawnVertex>> r = DrawingSymmetry.Mirror(Path(-100, 0, -100, 64), new Vector2D(500, 0), true, false);
			Assert.True(DrawingSymmetry.AnyOutside(r, -1000, 1000, 1000, -1000));
			Assert.False(DrawingSymmetry.AnyOutside(r, -1000, 1200, 1000, -1000));
		}

		private static Vector2D Turned(Vector2D p, Vector2D pivot, int k, int n)
		{
			return PivotMath.RotatedAbout(p, pivot, k * Angle2D.PI2 / n);
		}

		private static void Exactly(Vector2D expected, Vector2D actual, string what)
		{
			Assert.True(expected == actual, $"{what}: expected {expected}, got {actual}");
		}

		[Fact]
		public void RadialQuarterTurnsCarryFlags()
		{
			List<DrawnVertex> p = Path(0, 0, 10, 0);
			DrawnVertex loose = p[1];
			loose.stitch = false;
			p[1] = loose;

			int skipped;
			List<List<DrawnVertex>> r = DrawingSymmetry.Radial(p, new Vector2D(0, 0), 4, 3, out skipped);
			Assert.Equal(0, skipped);
			Assert.Equal(4, r.Count);
			Equal(p, r[0]);
			Equal(Path(0, 0, 0, 10), r[1]);
			Equal(Path(0, 0, -10, 0), r[2]);
			Equal(Path(0, 0, 0, -10), r[3]);
			for(int k = 0; k < 4; k++)
			{
				Assert.True(r[k][0].stitch);
				Assert.False(r[k][1].stitch);
				Assert.True(r[k][1].stitchline);
			}
		}

		[Fact]
		public void RadialWedgeSeamsAndCenterRoundAlike()
		{
			// x offset 100.5 at 60 degrees puts every seam on a .5 rounding boundary
			Vector2D a = new Vector2D(P.x + 201, P.y);
			Vector2D b = Turned(a, P, 1, 6);
			List<DrawnVertex> p = Path(P.x, P.y, a.x, a.y, b.x, b.y, P.x, P.y);

			int skipped;
			List<List<DrawnVertex>> r = DrawingSymmetry.Radial(p, P, 6, 0, out skipped);
			Assert.Equal(0, skipped);
			Assert.Equal(6, r.Count);
			for(int k = 0; k < 6; k++)
			{
				Assert.Equal(4, r[k].Count);
				Exactly(P, r[k][0].pos, "center start of path " + k);
				Exactly(P, r[k][3].pos, "center end of path " + k);
				Exactly(r[k][2].pos, r[(k + 1) % 6][1].pos, "seam after path " + k);
				foreach(DrawnVertex v in r[k])
					Assert.True(v.pos.x == Math.Round(v.pos.x) && v.pos.y == Math.Round(v.pos.y), "not rounded: " + Show(r[k]));
			}
		}

		[Fact]
		public void RadialOpenArcChainsIntoOneLoop()
		{
			// Starts on .5 boundaries, so the wrap-around copy of A (off by ~1e-13) can round either way
			List<string> failures = new List<string>();
			foreach(int n in new[] { 5, 7, 9, 11 })
			{
				for(int i = 0; i < 8; i++)
				{
					Vector2D a = new Vector2D(P.x + 300.5 + 17 * i, P.y + 16.5 + 5 * i);
					Vector2D m = Turned(new Vector2D(a.x + 40, a.y), P, 1, 2 * n);
					Vector2D end = Turned(a, P, 1, n);
					int skipped;
					List<List<DrawnVertex>> r = DrawingSymmetry.Radial(Path(a.x, a.y, m.x, m.y, end.x, end.y), P, n, 0, out skipped);
					if(r.Count != n || skipped != 0) { failures.Add($"n={n} i={i}: {r.Count} paths, {skipped} skipped"); continue; }
					for(int k = 0; k < n; k++)
						if(r[k][2].pos != r[(k + 1) % n][0].pos)
							failures.Add($"n={n} i={i} seam after path {k}: {r[k][2].pos} vs {r[(k + 1) % n][0].pos}");
				}
			}
			Assert.True(failures.Count == 0, string.Join("; ", failures));
		}

		[Fact]
		public void RadialSkipTreatsNegativeZeroAsZero()
		{
			// Copy rounds to -0 where the original rounds to +0, 0.6 apart so no clustering
			int skipped;
			List<List<DrawnVertex>> r = DrawingSymmetry.Radial(Path(0.3, 10, 0.3, -10), new Vector2D(0, 0), 2, 0, out skipped);
			Assert.Single(r);
			Assert.Equal(1, skipped);
		}

		[Fact]
		public void RadialReportsWhetherTheOriginalSurvived()
		{
			int skipped;
			bool originalkept;
			DrawingSymmetry.Radial(Path(0, 0, 10, 0), new Vector2D(0, 0), 3, 0, out skipped, out originalkept);
			Assert.True(originalkept);

			// Both ends round to (0, 1); the 45-degree copy rounds to (-0, 1) and (-1, 1)
			List<List<DrawnVertex>> r = DrawingSymmetry.Radial(Path(0.2, 0.6, 0.2, 1.4), new Vector2D(0, 0), 8, 0, out skipped, out originalkept);
			Assert.False(originalkept);
			Assert.True(r.Count >= 1, "expected a surviving copy");
		}

		[Fact]
		public void RadialClustersWithinStitchDistanceOnly()
		{
			int skipped;
			List<List<DrawnVertex>> r = DrawingSymmetry.Radial(Path(100, 0, -100.004, 0, -100.004, 50), new Vector2D(0, 0), 2, 6, out skipped);
			Assert.Equal(2, r.Count);
			Exactly(new Vector2D(-100.004, 0), r[1][0].pos, "0.004 away");
			Exactly(new Vector2D(100, 0), r[1][1].pos, "0.004 away");

			r = DrawingSymmetry.Radial(Path(100, 0, -100.006, 0, -100.006, 50), new Vector2D(0, 0), 2, 6, out skipped);
			Exactly(new Vector2D(-100, 0), r[1][0].pos, "0.006 away");
			Exactly(new Vector2D(100.006, 0), r[1][1].pos, "0.006 away");
		}

		[Fact]
		public void RadialSkipsCopiesRepeatingEarlierLines()
		{
			List<DrawnVertex> square = Path(P.x - 32, P.y - 32, P.x + 32, P.y - 32, P.x + 32, P.y + 32, P.x - 32, P.y + 32, P.x - 32, P.y - 32);
			int skipped;
			List<List<DrawnVertex>> r = DrawingSymmetry.Radial(square, P, 4, 0, out skipped);
			Assert.Single(r);
			Assert.Equal(3, skipped);
			Equal(square, r[0]);

			r = DrawingSymmetry.Radial(square, P, 8, 0, out skipped);
			Assert.Equal(2, r.Count);
			Assert.Equal(6, skipped);
		}

		[Fact]
		public void RadialDropsCollapsedEdgesAndPaths()
		{
			int skipped;
			List<List<DrawnVertex>> r = DrawingSymmetry.Radial(Path(0, 0, 10, 0, 10.4, 0, 10.4, 20), new Vector2D(0, 0), 2, 0, out skipped);
			Assert.Equal(0, skipped);
			Equal(Path(0, 0, 10, 0, 10, 20), r[0]);
			Equal(Path(0, 0, -10, 0, -10, -20), r[1]);

			r = DrawingSymmetry.Radial(Path(10, 0, 10.4, 0), new Vector2D(0, 0), 2, 0, out skipped);
			Assert.Empty(r);
			Assert.Equal(2, skipped);
		}

		[Fact]
		public void RadialOfOnePointIsThePathAlone()
		{
			int skipped;
			List<List<DrawnVertex>> r = DrawingSymmetry.Radial(Path(5.5, 7.25), P, 6, 0, out skipped);
			Assert.Single(r);
			Assert.Equal(0, skipped);
			Equal(Path(5.5, 7.25), r[0]);
		}

		private static SymmetryOptions Sym(bool mx, bool my, bool radial, int copies = 4)
		{
			return new SymmetryOptions { MirrorX = mx, MirrorY = my, Radial = radial, Copies = copies };
		}

		private static List<List<DrawnVertex>> Apply(List<List<DrawnVertex>> paths, SymmetryOptions o, bool pivotset, out string warning, out string suffix, double bound = 4096)
		{
			return DrawingSymmetry.Apply(paths, o, pivotset, P, -bound, bound, bound, -bound, 0, out warning, out suffix);
		}

		private static List<List<DrawnVertex>> One(List<DrawnVertex> p) { return new List<List<DrawnVertex>> { p }; }

		private static int SegmentCount(List<List<DrawnVertex>> paths, out int distinct)
		{
			HashSet<string> seen = new HashSet<string>();
			int total = 0;
			foreach(List<DrawnVertex> p in paths)
			{
				for(int i = 1; i < p.Count; i++)
				{
					Vector2D a = p[i - 1].pos, b = p[i].pos;
					bool swap = a.x > b.x || (a.x == b.x && a.y > b.y);
					seen.Add(swap ? b + "|" + a : a + "|" + b);
					total++;
				}
			}
			distinct = seen.Count;
			return total;
		}

		[Fact]
		public void ApplyWithNothingOnReturnsTheOriginals()
		{
			string warning, suffix;
			List<DrawnVertex> p = Path(0, 0, 32, 0, 32, 64);
			List<List<DrawnVertex>> r = Apply(One(p), Sym(false, false, false), false, out warning, out suffix);
			Assert.Single(r);
			Equal(p, r[0]);
			Assert.Null(warning);
			Assert.Equal("", suffix);
		}

		[Fact]
		public void ApplyMirrorOnlyEqualsMirror()
		{
			string warning, suffix;
			List<DrawnVertex> p = Path(0, 0, 32, 0, 32, 64);
			List<List<DrawnVertex>> r = Apply(One(p), Sym(true, true, false), true, out warning, out suffix);
			List<List<DrawnVertex>> m = DrawingSymmetry.Mirror(p, P, true, true);
			Assert.Equal(m.Count, r.Count);
			for(int i = 0; i < m.Count; i++) Equal(m[i], r[i]);
			Assert.Null(warning);
			Assert.Equal(" (mirrored)", suffix);
		}

		[Fact]
		public void ApplyRadialOnlyEqualsRadialWithCountsInSuffix()
		{
			string warning, suffix;
			List<DrawnVertex> p = Path(100, 32, 132, 32);
			List<List<DrawnVertex>> r = Apply(One(p), Sym(false, false, true, 3), true, out warning, out suffix);
			int skipped;
			List<List<DrawnVertex>> c = DrawingSymmetry.Radial(p, P, 3, 0, out skipped);
			Assert.Equal(c.Count, r.Count);
			for(int i = 0; i < c.Count; i++) Equal(c[i], r[i]);
			Assert.Equal(" (radial, 3 copies)", suffix);

			// A square centred on the pivot repeats itself: the skips are named
			List<DrawnVertex> square = Path(P.x - 32, P.y - 32, P.x + 32, P.y - 32, P.x + 32, P.y + 32, P.x - 32, P.y + 32, P.x - 32, P.y - 32);
			r = Apply(One(square), Sym(false, false, true, 4), true, out warning, out suffix);
			Assert.Single(r);
			Assert.Equal(" (radial, 4 copies, 3 skipped)", suffix);
		}

		[Fact]
		public void ApplyRadialReplacesMirrorWhenBothAreOn()
		{
			string warning, suffix;
			List<DrawnVertex> p = Path(100, 32, 132, 32);
			List<List<DrawnVertex>> r = Apply(One(p), Sym(true, false, true, 3), true, out warning, out suffix);
			int skipped;
			List<List<DrawnVertex>> c = DrawingSymmetry.Radial(p, P, 3, 0, out skipped);
			Assert.Equal(c.Count, r.Count);
			for(int i = 0; i < c.Count; i++) Equal(c[i], r[i]);
			Assert.StartsWith(" (radial", suffix);
		}

		[Fact]
		public void ApplyWithoutPivotWarnsAndDrawsTheOriginal()
		{
			string warning, suffix;
			List<DrawnVertex> p = Path(0, 0, 32, 0);
			List<List<DrawnVertex>> r = Apply(One(p), Sym(true, false, false), false, out warning, out suffix);
			Assert.Single(r);
			Equal(p, r[0]);
			Assert.Equal(DrawingSymmetry.MIRROR_NEEDS_CURSOR, warning);

			// Radial's warning wins when both are on
			Apply(One(p), Sym(true, false, true), false, out warning, out suffix);
			Assert.Equal(DrawingSymmetry.RADIAL_NEEDS_CURSOR, warning);
			Assert.Equal("", suffix);
		}

		[Fact]
		public void ApplyOutsideFallbackCoversEveryPath()
		{
			// Only the second path's mirror copy leaves the map: the whole drawing falls back
			string warning, suffix;
			List<List<DrawnVertex>> paths = new List<List<DrawnVertex>> { Path(0, 0, 32, 0), Path(-400, 0, -400, 32) };
			List<List<DrawnVertex>> r = Apply(paths, Sym(true, false, false), true, out warning, out suffix, 500);
			Assert.Equal(2, r.Count);
			Equal(paths[0], r[0]);
			Equal(paths[1], r[1]);
			Assert.Contains("outside the map", warning);
			Assert.Equal("", suffix);

			r = Apply(paths, Sym(false, false, true, 2), true, out warning, out suffix, 500);
			Assert.Equal(2, r.Count);
			Assert.Contains("radial copy was outside", warning);
		}

		[Fact]
		public void ApplyDropsSegmentsEarlierPathsAlreadyHold()
		{
			// A 2x2 grid centred on the pivot: outline, vertical and horizontal divider
			double l = P.x - 64, r0 = P.x + 64, b = P.y - 64, t = P.y + 64;
			List<List<DrawnVertex>> grid = new List<List<DrawnVertex>>
			{
				Path(l, b, l, t, r0, t, r0, b, l, b),
				Path(P.x, b, P.x, t),
				Path(l, P.y, r0, P.y),
			};
			string warning, suffix;
			foreach(SymmetryOptions o in new[] { Sym(false, false, true, 4), Sym(true, true, false) })
			{
				List<List<DrawnVertex>> r = Apply(grid, o, true, out warning, out suffix);
				int distinct;
				int total = SegmentCount(r, out distinct);
				Assert.True(total == distinct, $"{total} segments drawn, {distinct} distinct (radial {o.Radial})");
				Assert.Equal(6, distinct);
				Assert.Null(warning);
			}
		}

		[Fact]
		public void ApplyReopensAClosedPathAfterADroppedSegment()
		{
			// The second square shares its left edge with the first square's mirror copy across x = 64
			string warning, suffix;
			List<List<DrawnVertex>> paths = new List<List<DrawnVertex>>
			{
				Path(0, 0, 32, 0, 32, 32, 0, 32, 0, 0),
				Path(96, 0, 96, 32, 160, 32, 160, 0, 96, 0),
			};
			List<List<DrawnVertex>> r = Apply(paths, Sym(true, false, false), true, out warning, out suffix);
			int distinct;
			int total = SegmentCount(r, out distinct);
			Assert.Equal(distinct, total);

			// The first group is untouched; the second rectangle loses (96,0)-(96,32) and stays one open path
			Equal(paths[0], r[0]);
			List<DrawnVertex> open = r.Find(p => p.Count == 4 && p[0].pos == new Vector2D(96, 32));
			Assert.True(open != null, "no reopened path: " + string.Join(" / ", r.ConvertAll(Show)));
			Equal(Path(96, 32, 160, 32, 160, 0, 96, 0), open);

			// Its mirror copy loses the edge it shares with the first square, (32,32)-(32,0)
			List<DrawnVertex> mirror = r.Find(p => p.Count == 4 && p[0].pos == new Vector2D(32, 0));
			Assert.True(mirror != null, "no reopened mirror: " + string.Join(" / ", r.ConvertAll(Show)));
			Equal(Path(32, 0, -32, 0, -32, 32, 32, 32), mirror);
		}

		[Fact]
		public void ApplyKeepsOnePathsOwnSharedEdges()
		{
			// A closed square with its left edge on the axis: original and mirror share that edge, as before Apply
			string warning, suffix;
			List<DrawnVertex> p = Path(64, 0, 96, 0, 96, 32, 64, 32, 64, 0);
			List<List<DrawnVertex>> r = Apply(One(p), Sym(true, false, false), true, out warning, out suffix);
			List<List<DrawnVertex>> m = DrawingSymmetry.Mirror(p, P, true, false);
			Assert.Equal(m.Count, r.Count);
			for(int i = 0; i < m.Count; i++) Equal(m[i], r[i]);
		}

		[Fact]
		public void SnapToMirrorAxisInAndOutOfRange()
		{
			Vector2D s = DrawingSymmetry.SnapToMirrorAxis(new Vector2D(P.x + 3, P.y - 2), P, true, true, 4, null);
			Exactly(new Vector2D(P.x, P.y), s, "both axes in range");

			s = DrawingSymmetry.SnapToMirrorAxis(new Vector2D(P.x + 3, P.y + 5), P, true, false, 4, null);
			Exactly(new Vector2D(P.x, P.y + 5), s, "x axis only");

			s = DrawingSymmetry.SnapToMirrorAxis(new Vector2D(P.x + 4, P.y + 100), P, true, true, 4, null);
			Exactly(new Vector2D(P.x + 4, P.y + 100), s, "range is exclusive");

			s = DrawingSymmetry.SnapToMirrorAxis(new Vector2D(P.x + 3, P.y), P, true, false, 4, q => true);
			Exactly(new Vector2D(P.x + 3, P.y), s, "on geometry");
		}

		[Fact]
		public void SnapToRadialCopyMeasuresFromTheRawAim()
		{
			List<DrawnVertex> pts = Path(P.x + 100, P.y);
			Vector2D copy = DrawingSymmetry.RadialCopy(pts[0].pos, P, 1, 4);

			// The snapped position is far from the copy, the raw aim near it
			Vector2D s = DrawingSymmetry.SnapToRadialCopy(new Vector2D(0, 0), new Vector2D(copy.x + 2, copy.y - 2), P, 4, pts, 4, null);
			Exactly(copy, s, "raw aim in range");

			s = DrawingSymmetry.SnapToRadialCopy(new Vector2D(0, 0), new Vector2D(copy.x + 4, copy.y), P, 4, pts, 4, null);
			Exactly(new Vector2D(0, 0), s, "raw aim out of range");

			s = DrawingSymmetry.SnapToRadialCopy(new Vector2D(0, 0), copy, P, 4, pts, 4, q => true);
			Exactly(new Vector2D(0, 0), s, "on geometry");

			// The nearest of several copies wins
			Vector2D far = DrawingSymmetry.RadialCopy(pts[0].pos, P, 2, 4);
			s = DrawingSymmetry.SnapToRadialCopy(new Vector2D(0, 0), new Vector2D(far.x + 1, far.y), P, 4, pts, 8, null);
			Exactly(far, s, "nearest copy");
		}
	}
}
