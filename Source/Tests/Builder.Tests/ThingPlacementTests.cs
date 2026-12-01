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
	}
}
