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

		private static HashSet<string> Set(IEnumerable<Vector2D> points)
		{
			HashSet<string> s = new HashSet<string>();
			foreach(Vector2D v in points) Assert.True(s.Add(P(v)), "twice: " + P(v));
			return s;
		}

		[Fact]
		public void LineSplitsEvenlyAndNeverUnderTheGap()
		{
			List<Vector2D> line = PlacementShapes.Line(new Vector2D(0, 0), new Vector2D(100, 0), 64, 32, 2048);
			Assert.Equal(new[] { "0,0", "50,0", "100,0" }, line.ConvertAll(P).ToArray());

			// Gaps of 50 would overlap things 64 across, so the row drops a division
			line = PlacementShapes.Line(new Vector2D(0, 0), new Vector2D(100, 0), 64, 64, 2048);
			Assert.Equal(new[] { "0,0", "100,0" }, line.ConvertAll(P).ToArray());

			Assert.Equal(1, PlacementShapes.Line(C, C, 64, 32, 2048).Count);
			foreach(PlacementShape shape in Enum.GetValues(typeof(PlacementShape)))
				Assert.Equal(1, PlacementShapes.Shape(shape, C, C, true, 64, 32, 2048).Count);
		}

		[Fact]
		public void RectangleOutlineAndFillHaveExactPositions()
		{
			Vector2D a = new Vector2D(0, 0), b = new Vector2D(256, -128);
			HashSet<string> outline = Set(PlacementShapes.Shape(PlacementShape.Rectangle, a, b, false, 64, 40, 2048));
			HashSet<string> expected = new HashSet<string>();
			for(int x = 0; x <= 256; x += 64) { expected.Add(x + ",0"); expected.Add(x + ",-128"); }
			expected.Add("0,-64");
			expected.Add("256,-64");
			Assert.Equal(12, expected.Count);
			Assert.True(expected.SetEquals(outline), string.Join(" ", outline));

			HashSet<string> filled = Set(PlacementShapes.Shape(PlacementShape.Rectangle, a, b, true, 64, 40, 2048));
			expected.UnionWith(new[] { "64,-64", "128,-64", "192,-64" });
			Assert.True(expected.SetEquals(filled), string.Join(" ", filled));
		}

		[Fact]
		public void EllipsePointsAreEvenByArcLength()
		{
			Vector2D a = new Vector2D(-300, 40), b = new Vector2D(212, 296);
			Vector2D c = (a + b) / 2;
			double rx = 256, ry = 128;
			List<Vector2D> pts = PlacementShapes.Shape(PlacementShape.Ellipse, a, b, false, 64, 40, 2048);
			Assert.True(pts.Count > 10, "count " + pts.Count);

			// Arc length between consecutive points, integrated finely over the ellipse's parameter
			List<double> arcs = new List<double>();
			for(int k = 0; k < pts.Count; k++)
			{
				Vector2D p0 = pts[k], p1 = pts[(k + 1) % pts.Count];
				double t0 = Math.Atan2((p0.y - c.y) / ry, (p0.x - c.x) / rx);
				double t1 = Math.Atan2((p1.y - c.y) / ry, (p1.x - c.x) / rx);
				while(t1 <= t0) t1 += Math.PI * 2;
				double len = 0;
				Vector2D prev = p0;
				for(int i = 1; i <= 2000; i++)
				{
					double t = t0 + (t1 - t0) * i / 2000;
					Vector2D q = new Vector2D(c.x + Math.Cos(t) * rx, c.y + Math.Sin(t) * ry);
					len += Vector2D.Distance(prev, q);
					prev = q;
				}
				arcs.Add(len);
			}
			arcs.Sort();
			Assert.True(arcs[arcs.Count - 1] - arcs[0] < 1.0, "arcs " + arcs[0] + " to " + arcs[arcs.Count - 1]);
		}

		[Fact]
		public void TrianglesHaveTheirCorners()
		{
			Vector2D a = new Vector2D(0, 0), b = new Vector2D(256, 192);
			HashSet<string> tri = Set(PlacementShapes.Shape(PlacementShape.Triangle, a, b, false, 64, 40, 2048));
			Assert.Contains("0,0", tri);
			Assert.Contains("256,0", tri);
			Assert.Contains("128,192", tri);

			HashSet<string> right = Set(PlacementShapes.Shape(PlacementShape.RightTriangle, a, b, false, 64, 40, 2048));
			Assert.Contains("0,0", right);
			Assert.Contains("256,0", right);
			Assert.Contains("0,192", right);
		}

		[Fact]
		public void FillKeepsInsideAndADiameterFromTheOutline()
		{
			Vector2D a = new Vector2D(10, 20), b = new Vector2D(-500, 400);
			double diameter = 40;
			List<string> failures = new List<string>();
			foreach(PlacementShape shape in Enum.GetValues(typeof(PlacementShape)))
			{
				List<Vector2D> outline = PlacementShapes.Shape(shape, a, b, false, 48, diameter, 2048);
				List<Vector2D> filled = PlacementShapes.Shape(shape, a, b, true, 48, diameter, 2048);
				Assert.True(filled.Count > outline.Count + 20, shape + " filled " + filled.Count);
				for(int i = outline.Count; i < filled.Count; i++)
				{
					Vector2D p = filled[i];
					if(!InsideOracle(shape, a, b, p)) failures.Add(shape + " outside " + P(p));
					foreach(Vector2D q in outline)
						if(PlacementShapes.Reach(p, q) < diameter - 1e-6) failures.Add(shape + " " + P(p) + " near " + P(q));
				}
			}
			Assert.Empty(failures);
		}

		// Inside the shape, written independently: barycentric for triangles, the box and the ellipse equation
		private static bool InsideOracle(PlacementShape shape, Vector2D a, Vector2D b, Vector2D p)
		{
			double minx = Math.Min(a.x, b.x), maxx = Math.Max(a.x, b.x), miny = Math.Min(a.y, b.y), maxy = Math.Max(a.y, b.y);
			switch(shape)
			{
				case PlacementShape.Rectangle: return p.x > minx && p.x < maxx && p.y > miny && p.y < maxy;
				case PlacementShape.Ellipse:
					double ex = (p.x - (a.x + b.x) / 2) / ((maxx - minx) / 2), ey = (p.y - (a.y + b.y) / 2) / ((maxy - miny) / 2);
					return ex * ex + ey * ey < 1;
				default:
					Vector2D c = (shape == PlacementShape.Triangle) ? new Vector2D((a.x + b.x) / 2, b.y) : new Vector2D(a.x, b.y);
					Vector2D v0 = new Vector2D(b.x, a.y) - a, v1 = c - a, v2 = p - a;
					double d = v0.x * v1.y - v1.x * v0.y;
					double u = (v2.x * v1.y - v1.x * v2.y) / d, v = (v0.x * v2.y - v2.x * v0.y) / d;
					return u > 0 && v > 0 && u + v < 1;
			}
		}

		[Fact]
		public void LargeThingsNeverBlockEachOtherInOneLayout()
		{
			// A Cyberdemon's radius, at Auto spacing: diagonals and curves must keep the blocking squares apart
			double r = 40, d = 2 * r;
			Vector2D a = new Vector2D(0, 0);
			var layouts = new List<Tuple<string, List<Vector2D>>>
			{
				Tuple.Create("45 line", PlacementShapes.Line(a, new Vector2D(256, 256), d, d, 2048)),
				Tuple.Create("steep line", PlacementShapes.Line(a, new Vector2D(300, 700), d, d, 2048)),
			};
			foreach(PlacementShape shape in Enum.GetValues(typeof(PlacementShape)))
				foreach(bool filled in new[] { false, true })
				{
					layouts.Add(Tuple.Create(shape + " " + filled, PlacementShapes.Shape(shape, a, new Vector2D(512, 512), filled, d, d, 2048)));
					layouts.Add(Tuple.Create(shape + " thin " + filled, PlacementShapes.Shape(shape, a, new Vector2D(-700, 150), filled, d, d, 2048)));
				}

			List<string> failures = new List<string>();
			foreach(var layout in layouts)
			{
				List<Vector2D> pts = layout.Item2;
				if(pts.Count < 2) failures.Add(layout.Item1 + " has " + pts.Count);
				for(int i = 0; i < pts.Count; i++)
					for(int j = i + 1; j < pts.Count; j++)
						if(ThingPlacementCheck.BoxesOverlap(pts[i], r, pts[j], r)) failures.Add(layout.Item1 + ": " + P(pts[i]) + " and " + P(pts[j]));
			}
			Assert.Empty(failures);

			// Taking fewer points near the diagonals still leaves the circle well populated
			Assert.True(PlacementShapes.Shape(PlacementShape.Ellipse, a, new Vector2D(512, 512), false, d, d, 2048).Count >= 12);
		}

		[Fact]
		public void ShapesStopPastTheLimit()
		{
			Vector2D a = new Vector2D(0, 0), b = new Vector2D(8192, 8192);
			Assert.Equal(2049, PlacementShapes.Shape(PlacementShape.Rectangle, a, b, true, 16, 16, 2048).Count);
			Assert.Equal(1001, PlacementShapes.Shape(PlacementShape.Ellipse, a, b, false, 16, 16, 1000).Count);
			Assert.Equal(2049, PlacementShapes.Line(a, new Vector2D(65536, 0), 16, 16, 2048).Count);
		}

		[Fact]
		public void ShiftAltMakesSquaresAnd45DegreeShapes()
		{
			Vector2D a = new Vector2D(0, 0);
			Assert.Equal("100,-100", P(PlacementShapes.ConstrainShape(PlacementShape.Rectangle, a, new Vector2D(100, -40))));
			Assert.Equal("-90,90", P(PlacementShapes.ConstrainShape(PlacementShape.Ellipse, a, new Vector2D(-20, 90))));
			Assert.Equal("200,100", P(PlacementShapes.ConstrainShape(PlacementShape.Triangle, a, new Vector2D(200, 30))));
			Assert.Equal("160,80", P(PlacementShapes.ConstrainShape(PlacementShape.Triangle, a, new Vector2D(60, 80))));

			Assert.Equal("100,0", P(PlacementShapes.ConstrainLine(a, new Vector2D(100, 20))));
			Assert.Equal("0,-100", P(PlacementShapes.ConstrainLine(a, new Vector2D(15, -100))));
			Assert.Equal("-100,100", P(PlacementShapes.ConstrainLine(a, new Vector2D(-100, 80))));

			// Left of an eastward line is north
			Vector2D n = PlacementShapes.LeftNormal(a, new Vector2D(50, 0));
			Assert.True(Math.Abs(n.x) < 1e-9 && Math.Abs(n.y - 1) < 1e-9, P(n));
		}

		// The mix is saved in the user's settings, so a hand-edited or old value must still load
		[Fact]
		public void SavedMixLoadsCleanAndDropsUnknownTypes()
		{
			Assert.Empty(PlacementMix.Parse(null));
			Assert.Empty(PlacementMix.Parse("  "));
			List<int> mix = PlacementMix.Parse("3001, 3002;x 3001 -5 2035");
			Assert.Equal("3001 3002 2035", PlacementMix.Format(mix));
			Assert.Equal(mix, PlacementMix.Parse(PlacementMix.Format(mix)));

			string many = "";
			for(int i = 1; i <= PlacementMix.MAX_TYPES + 4; i++) many += i + " ";
			Assert.Equal(PlacementMix.MAX_TYPES, PlacementMix.Parse(many).Count);

			List<int> dropped = PlacementMix.DropUnknown(mix, t => t != 3002);
			Assert.Equal("3001 2035", PlacementMix.Format(mix));
			Assert.Equal("3002", PlacementMix.Format(dropped));
		}

		// The toolbar strip vanishes whole when a long type label pushes it past the menu bar's row
		[Fact]
		public void ShortLabelFitsAndKeepsTheTypeNumber()
		{
			Assert.Equal("Cyberdemon (16)", PlacementMix.ShortLabel("Cyberdemon (16)", 20));
			foreach(string label in new[] { "Hanging victim, guts and brain removed (74)", "Some very long title without a number" })
			{
				string s = PlacementMix.ShortLabel(label, 20);
				Assert.True(s.Length <= 20, s);
				Assert.Contains("...", s);
			}
			Assert.True(PlacementMix.ShortLabel("Hanging victim, guts and brain removed (74)", 20).EndsWith(" (74)"));
		}

		private static List<FillCell> Fill(System.Drawing.RectangleF bounds, Func<Vector2D, bool> inside, IList<Line2D> outline,
			double spacing, Vector2D origin, double rotate, double density, double jitter, double margin, int seed, int limit = 4096)
		{
			bool toomany;
			List<FillCell> cells = PlacementFill.Layout(bounds, inside, outline, spacing, origin, rotate, density, jitter, margin, seed, limit, out toomany);
			Assert.False(toomany);
			return cells;
		}

		private static HashSet<string> FillSet(List<FillCell> cells)
		{
			return Set(cells.ConvertAll(c => c.Position));
		}

		private static readonly System.Drawing.RectangleF SQUARE = new System.Drawing.RectangleF(0, 0, 256, 256);
		private static bool InSquare(Vector2D p) { return p.x > 0 && p.x < 256 && p.y > 0 && p.y < 256; }
		private static readonly Line2D[] SQUARE_OUTLINE = {
			new Line2D(0, 0, 256, 0), new Line2D(256, 0, 256, 256), new Line2D(256, 256, 0, 256), new Line2D(0, 256, 0, 0) };

		// An L: the 256 square minus its top right quarter
		private static bool InL(Vector2D p) { return InSquare(p) && !(p.x >= 128 && p.y >= 128); }

		[Fact]
		public void FillSquareHasExactLatticePositions()
		{
			HashSet<string> s = FillSet(Fill(SQUARE, InSquare, SQUARE_OUTLINE, 64, new Vector2D(32, 32), 0, 1.0, 0, 0, 5));
			HashSet<string> expected = new HashSet<string>();
			foreach(int x in new[] { 32, 96, 160, 224 })
				foreach(int y in new[] { 32, 96, 160, 224 }) expected.Add(x + "," + y);
			Assert.True(expected.SetEquals(s), string.Join(" ", s));
		}

		[Fact]
		public void FillJitterNeverLeavesTheArea()
		{
			double diameter = 20;
			double spacing = 40;
			List<FillCell> cells = Fill(SQUARE, InL, SQUARE_OUTLINE, spacing, new Vector2D(3, 7), 0.3, 1.0, BrushCells.Jitter(spacing, diameter), 0, 11);
			Assert.True(cells.Count > 20, "count " + cells.Count);
			bool moved = false;
			double closest = double.MaxValue;
			for(int i = 0; i < cells.Count; i++)
			{
				Assert.True(InL(cells[i].Position), "outside: " + P(cells[i].Position));
				for(int j = i + 1; j < cells.Count; j++) closest = Math.Min(closest, Vector2D.Distance(cells[i].Position, cells[j].Position));
				Vector2D l = (cells[i].Position - new Vector2D(3, 7)).GetRotated(-0.3) / spacing;
				if(Math.Abs(l.x - Math.Round(l.x)) > 1e-6) moved = true;
			}
			Assert.True(moved, "no thing was jittered");
			Assert.True(closest >= diameter - 1e-6, "closest " + closest);
		}

		[Fact]
		public void FillMarginKeepsAwayFromTheOutline()
		{
			Line2D[] louter = {
				new Line2D(0, 0, 256, 0), new Line2D(256, 0, 256, 128), new Line2D(256, 128, 128, 128),
				new Line2D(128, 128, 128, 256), new Line2D(128, 256, 0, 256), new Line2D(0, 256, 0, 0) };
			List<FillCell> cells = Fill(SQUARE, InL, louter, 16, new Vector2D(0, 0), 0, 1.0, 4, 24, 3);
			Assert.True(cells.Count > 10, "count " + cells.Count);
			foreach(FillCell c in cells)
				foreach(Line2D line in louter)
					Assert.True(line.GetDistanceToLine(c.Position, true) >= 24 - 1e-6, P(c.Position) + " near " + line);
		}

		// The bucketed margin test must keep exactly what a check against every outline line keeps
		[Fact]
		public void FillMarginMatchesABruteForceCheck()
		{
			List<Line2D> outline = new List<Line2D>(SQUARE_OUTLINE);
			outline.Add(new Line2D(-300, -280, 900, 700));
			outline.Add(new Line2D(128, -50, 128, 60));
			System.Drawing.RectangleF big = new System.Drawing.RectangleF(-64, -64, 400, 400);
			Func<Vector2D, bool> all = p => true;
			foreach(double margin in new[] { 10.0, 40.0, 100.0 })
			{
				HashSet<string> expected = new HashSet<string>();
				foreach(FillCell c in Fill(big, all, outline, 16, new Vector2D(1, 2), 0.4, 1.0, 5, 0, 9, 100000))
				{
					bool far = true;
					foreach(Line2D line in outline) if(line.GetDistanceToLineSq(c.Position, true) < margin * margin - 1e-9) far = false;
					if(far) expected.Add(P(c.Position));
				}
				HashSet<string> got = FillSet(Fill(big, all, outline, 16, new Vector2D(1, 2), 0.4, 1.0, 5, margin, 9, 100000));
				Assert.True(expected.SetEquals(got), "margin " + margin + ": " + expected.Count + " vs " + got.Count);
			}
		}

		// Two neighbouring fills with their own seeds never both take a cell on their shared edge; cell centres sit 4 from it
		[Fact]
		public void FillsSideBySideNeverCrowdTheirSharedEdge()
		{
			double diameter = 24;
			double spacing = 40;
			double jitter = BrushCells.Jitter(spacing, diameter);
			Func<Vector2D, bool> left = p => p.x > 0 && p.x < 128 && p.y > 0 && p.y < 256;
			Func<Vector2D, bool> right = p => p.x >= 128 && p.x < 256 && p.y > 0 && p.y < 256;
			for(int seed = 1; seed <= 20; seed++)
			{
				List<FillCell> cells = Fill(new System.Drawing.RectangleF(0, 0, 128, 256), left, new Line2D[0], spacing, new Vector2D(4, 0), 0, 1.0, jitter, 0, seed);
				cells.AddRange(Fill(new System.Drawing.RectangleF(128, 0, 128, 256), right, new Line2D[0], spacing, new Vector2D(4, 0), 0, 1.0, jitter, 0, seed + 100));
				for(int i = 0; i < cells.Count; i++)
					for(int j = i + 1; j < cells.Count; j++)
						Assert.True(Vector2D.Distance(cells[i].Position, cells[j].Position) >= diameter - 1e-6, "seed " + seed + ": " + P(cells[i].Position) + " near " + P(cells[j].Position));
			}
		}

		[Fact]
		public void FillSeedReproducesTheLayout()
		{
			Func<int, string> layout = seed => string.Join(" ", Fill(SQUARE, InSquare, SQUARE_OUTLINE, 24, new Vector2D(0, 0), 0, 0.6, 6, 0, seed).ConvertAll(c => P(c.Position) + "/" + c.TypeRoll + "/" + c.AngleSeed));
			Assert.Equal(layout(42), layout(42));
			Assert.NotEqual(layout(42), layout(43));
		}

		[Fact]
		public void FillLessIsASubsetOfMore()
		{
			Vector2D o = new Vector2D(5, 9);
			HashSet<string> full = FillSet(Fill(SQUARE, InSquare, SQUARE_OUTLINE, 24, o, 0.2, 1.0, 5, 0, 77));
			HashSet<string> half = FillSet(Fill(SQUARE, InSquare, SQUARE_OUTLINE, 24, o, 0.2, 0.5, 5, 0, 77));
			Assert.True(half.Count > 0 && half.Count < full.Count, half.Count + " of " + full.Count);
			Assert.True(half.IsSubsetOf(full));

			HashSet<string> margin = FillSet(Fill(SQUARE, InSquare, SQUARE_OUTLINE, 24, o, 0.2, 1.0, 5, 32, 77));
			Assert.True(margin.Count > 0 && margin.Count < full.Count);
			Assert.True(margin.IsSubsetOf(full));

			// Growing the area to the right keeps every earlier position
			System.Drawing.RectangleF wide = new System.Drawing.RectangleF(0, 0, 512, 256);
			HashSet<string> grown = FillSet(Fill(wide, p => p.x > 0 && p.x < 512 && p.y > 0 && p.y < 256, new Line2D[0], 24, o, 0.2, 1.0, 5, 0, 77));
			Assert.True(full.IsSubsetOf(grown));
			Assert.True(grown.Count > full.Count);
		}

		[Fact]
		public void FillSnappedPositionsAreGridPoints()
		{
			double grid = 32;
			Vector2D origin = new Vector2D(12, 20);
			double rotate = Math.PI / 6;
			List<FillCell> cells = Fill(SQUARE, InSquare, SQUARE_OUTLINE, BrushCells.GridSpacing(40, grid), origin, rotate, 1.0, 0, 0, 1);
			Assert.True(cells.Count > 5);
			foreach(FillCell c in cells)
			{
				Vector2D l = (c.Position - origin).GetRotated(-rotate) / grid;
				Assert.True(Math.Abs(l.x - Math.Round(l.x)) < 1e-6 && Math.Abs(l.y - Math.Round(l.y)) < 1e-6, P(c.Position));
			}
		}

		[Fact]
		public void FillStopsPastTheLimitAndRefusesHugeAreas()
		{
			Assert.Equal(11, Fill(SQUARE, InSquare, SQUARE_OUTLINE, 16, new Vector2D(0, 0), 0, 1.0, 0, 0, 1, 10).Count);

			bool toomany;
			System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
			List<FillCell> none = PlacementFill.Layout(new System.Drawing.RectangleF(-32768, -32768, 65536, 65536), p => true, new Line2D[0],
				16, new Vector2D(0, 0), 0, 1.0, 0, 0, 1, 4096, out toomany);
			Assert.True(toomany);
			Assert.Empty(none);
			Assert.True(sw.ElapsedMilliseconds < 100, "took " + sw.ElapsedMilliseconds + " ms");
		}

		[Fact]
		public void FillTypeIndexCoversEveryType()
		{
			Assert.Equal(0, PlacementFill.TypeIndex(0.99, 1));
			Assert.Equal(0, PlacementFill.TypeIndex(0.0, 3));
			Assert.Equal(2, PlacementFill.TypeIndex(0.999999, 3));
			Assert.Equal(1, PlacementFill.TypeIndex(0.5, 3));
		}
	}
}
