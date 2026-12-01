using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Geometry;
using Xunit;

namespace Builder.Tests
{
	public class ThingPlacementTests
	{
		private static readonly Vector2D C = new Vector2D(100, 100);

		[Fact]
		public void TurnKeepsDoomAnglesOnEighthsAndWraps()
		{
			for(int a = 0; a < 360; a += 45)
			{
				Assert.Equal((a + 45) % 360, PlacementAngles.Turn(a, 45, true));
				Assert.Equal((a + 315) % 360, PlacementAngles.Turn(a, -45, true));
			}
			Assert.Equal(355, PlacementAngles.Turn(0, -5, false));
			Assert.Equal(0, PlacementAngles.Turn(355, 5, false));
		}

		[Fact]
		public void RandomAnglesStayOnTheirSteps()
		{
			Random rng = new Random(1);
			for(int i = 0; i < 500; i++)
			{
				int d = PlacementAngles.Random(rng, true);
				int f = PlacementAngles.Random(rng, false);
				Assert.True(d >= 0 && d < 360 && d % 45 == 0, "doom angle " + d);
				Assert.True(f >= 0 && f < 360 && f % 5 == 0, "free angle " + f);
			}
		}

		[Fact]
		public void FacingPointsAtOrAwayFromTheTarget()
		{
			// Doom angles: 0 east, 90 north
			Assert.Equal(0, PlacementAngles.Facing(C, new Vector2D(200, 100), false, false));
			Assert.Equal(90, PlacementAngles.Facing(C, new Vector2D(100, 200), false, false));
			Assert.Equal(270, PlacementAngles.Facing(C, new Vector2D(100, 200), true, false));
			Assert.Equal(45, PlacementAngles.Facing(C, new Vector2D(200, 190), false, true));
		}

		[Fact]
		public void LineHitsSquareTable()
		{
			// (a, b, contained) -> hit, around C with half size 10
			var cases = new List<Tuple<Vector2D, Vector2D, bool, bool>>
			{
				Tuple.Create(new Vector2D(80, 100), new Vector2D(120, 100), false, true),   // crosses
				Tuple.Create(new Vector2D(80, 200), new Vector2D(120, 200), true, false),   // far
				Tuple.Create(new Vector2D(98, 100), new Vector2D(102, 100), true, true),    // inside, placement test
				Tuple.Create(new Vector2D(98, 100), new Vector2D(102, 100), false, false),  // inside, error check misses it
				Tuple.Create(new Vector2D(95, 100), new Vector2D(130, 100), false, true),   // one end inside: crosses an edge
			};
			List<string> failures = new List<string>();
			foreach(var c in cases)
				if(ThingPlacementCheck.LineHitsSquare(C, 10, c.Item1, c.Item2, c.Item3) != c.Item4)
					failures.Add(c.Item1 + "-" + c.Item2 + " contained=" + c.Item3);
			Assert.Empty(failures);
		}

		[Fact]
		public void BoxesOverlapAllowsTheStuckDistance()
		{
			double gap = 2 * ThingPlacementCheck.ALLOWED_STUCK_DISTANCE;
			// Two radius-20 things: overlapping by less than the allowance is fine, more is stuck
			Assert.True(ThingPlacementCheck.BoxesOverlap(C, 20, new Vector2D(100 + 40 - gap - 1, 100), 20));
			Assert.False(ThingPlacementCheck.BoxesOverlap(C, 20, new Vector2D(100 + 40 - gap + 1, 100), 20));
		}

		[Fact]
		public void HeightsOverlapUnlessApartAndNotFull()
		{
			Assert.True(ThingPlacementCheck.HeightsOverlap(0, 56, false, 40, 56, false));
			Assert.False(ThingPlacementCheck.HeightsOverlap(0, 56, false, 100, 56, false));
			Assert.True(ThingPlacementCheck.HeightsOverlap(0, 56, true, 100, 56, false));
		}

		private static ThingFlagsCompareResult R(int result, string[] required = null, string[] ignored = null)
		{
			ThingFlagsCompareResult r = new ThingFlagsCompareResult { Result = result };
			if(required != null) foreach(string s in required) r.RequiredGroups.Add(s);
			if(ignored != null) foreach(string s in ignored) r.IgnoredGroups.Add(s);
			return r;
		}

		[Fact]
		public void CombineFlagResultsAppliesRequiredAndIgnoredGroups()
		{
			Assert.True(ThingPlacementCheck.CombineFlagResults(new Dictionary<string, ThingFlagsCompareResult> { { "skills", R(1) }, { "modes", R(1) } }));
			Assert.False(ThingPlacementCheck.CombineFlagResults(new Dictionary<string, ThingFlagsCompareResult> { { "skills", R(1) }, { "modes", R(-1) } }));
			Assert.False(ThingPlacementCheck.CombineFlagResults(new Dictionary<string, ThingFlagsCompareResult> { { "skills", R(0) } }));

			// An overlapping group that ignores a disjoint one still overlaps
			Assert.True(ThingPlacementCheck.CombineFlagResults(new Dictionary<string, ThingFlagsCompareResult> { { "a", R(1, null, new[] { "b" }) }, { "b", R(-1) } }));

			// A group whose required group doesn't overlap is ignored
			Assert.True(ThingPlacementCheck.CombineFlagResults(new Dictionary<string, ThingFlagsCompareResult> { { "a", R(1, new[] { "c" }) }, { "b", R(1) }, { "c", R(0) } }));
		}

		private static string P(Vector2D v)
		{
			return Math.Round(v.x, 3) + "," + Math.Round(v.y, 3);
		}

		[Fact]
		public void BrushFullDensityFillsTheSweptAreaOnceWithNoGaps()
		{
			Vector2D origin = new Vector2D(8, -4);
			double rotate = 0.3, spacing = 32, radius = 48;
			Vector2D a = new Vector2D(0, 0), b = new Vector2D(500, 120);
			BrushCells cells = new BrushCells(spacing, origin, rotate, 1.0, 0, new Random(1));

			// One long sample step, as a fast drag gives
			HashSet<string> got = new HashSet<string>();
			foreach(Vector2D v in cells.Stroke(a, a, radius)) got.Add(P(v));
			foreach(Vector2D v in cells.Stroke(a, b, radius)) Assert.True(got.Add(P(v)), "placed twice: " + P(v));

			// Every lattice point within radius of the stroke, by brute force
			Line2D seg = new Line2D(a, b);
			List<string> missing = new List<string>();
			for(int i = -40; i <= 40; i++)
				for(int j = -40; j <= 40; j++)
				{
					Vector2D c = new Vector2D(i * spacing, j * spacing).GetRotated(rotate) + origin;
					if(seg.GetDistanceToLineSq(c, true) <= radius * radius - 1e-6 && !got.Remove(P(c))) missing.Add(P(c));
				}
			Assert.Empty(missing);

			// Going over the stroke again in the same drag adds nothing
			Assert.Empty(cells.Stroke(b, a, radius));
			Assert.Empty(cells.Stroke(a, b, radius - 20));
		}

		[Fact]
		public void BrushSmallRadiusStillRollsTheNearestCell()
		{
			BrushCells cells = new BrushCells(64, new Vector2D(0, 0), 0, 1.0, 0, new Random(1));
			List<Vector2D> hits = cells.Stroke(new Vector2D(70, -5), new Vector2D(70, -5), 4);
			Assert.Equal(1, hits.Count);
			Assert.Equal("64,0", P(hits[0]));
			Assert.Equal("64,0", P(cells.NearestCentre(new Vector2D(70, -5))));
		}

		[Fact]
		public void BrushDensityRollsEachCellOnce()
		{
			BrushCells cells = new BrushCells(16, new Vector2D(0, 0), 0, 0.5, 0, new Random(7));
			int hits = cells.Stroke(new Vector2D(0, 0), new Vector2D(2000, 0), 200).Count;
			double ratio = (double)hits / cells.RolledCount;
			Assert.True(cells.RolledCount > 2000, "rolled " + cells.RolledCount);
			Assert.True(ratio > 0.45 && ratio < 0.55, "ratio " + ratio);
		}

		[Fact]
		public void BrushJitteredNeighboursKeepADiameterApart()
		{
			double diameter = 40;
			double spacing = BrushCells.AutoSpacing(diameter) + 24;
			BrushCells cells = new BrushCells(spacing, new Vector2D(3, 5), 0.7, 1.0, BrushCells.Jitter(spacing, diameter), new Random(3));
			List<Vector2D> hits = cells.Stroke(new Vector2D(0, 0), new Vector2D(600, 300), 150);
			Assert.True(hits.Count > 50, "hits " + hits.Count);

			bool moved = false;
			double closest = double.MaxValue;
			for(int i = 0; i < hits.Count; i++)
			{
				if(P(hits[i]) != P(cells.NearestCentre(hits[i]))) moved = true;
				for(int j = i + 1; j < hits.Count; j++) closest = Math.Min(closest, Vector2D.Distance(hits[i], hits[j]));
			}
			Assert.True(moved, "no thing was jittered");
			Assert.True(closest >= diameter - 1e-6, "closest " + closest);
		}

		[Fact]
		public void BrushOnGridPlacesOnGridPoints()
		{
			Assert.Equal(16.0, BrushCells.AutoSpacing(10));
			Assert.Equal(64.0, BrushCells.GridSpacing(40, 32));
			Assert.Equal(32.0, BrushCells.GridSpacing(32, 32));
			Assert.Equal(8.0, BrushCells.GridSpacing(4, 8));

			foreach(double rotate in new[] { 0.0, Math.PI / 6 })
			{
				double grid = 32;
				Vector2D origin = new Vector2D(12, 20);
				BrushCells cells = new BrushCells(BrushCells.GridSpacing(40, grid), origin, rotate, 1.0, 0, new Random(1));
				List<string> off = new List<string>();
				foreach(Vector2D v in cells.Stroke(new Vector2D(-100, 50), new Vector2D(300, 400), 120))
				{
					Vector2D l = (v - origin).GetRotated(-rotate) / grid;
					if(Math.Abs(l.x - Math.Round(l.x)) > 1e-6 || Math.Abs(l.y - Math.Round(l.y)) > 1e-6) off.Add(P(v));
				}
				Assert.Empty(off);
			}
		}
	}
}
