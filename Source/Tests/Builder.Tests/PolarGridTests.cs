using System.Drawing;
using CodeImp.DoomBuilder.Geometry;

namespace Builder.Tests
{
	public class PolarGridTests
	{
		private static readonly Vector2D Centre = new Vector2D(100.5, -37.25);
		private const double ROT = 0.3;

		// Distance of x from the nearest multiple of step, in steps
		private static double OffStep(double x, double step) { return Math.Abs(x / step - Math.Round(x / step)); }

		private static double AngleFrom(PolarGrid g, Vector2D p)
		{
			Vector2D d = p - g.Center;
			return Math.Atan2(d.y, d.x) - g.Rotation;
		}

		[Fact]
		public void SnapLandsOnRingAndSpokeCrossing()
		{
			Random rnd = new Random(16);
			foreach(int decimals in new[] { 3, 0 })
			{
				PolarGrid g = new PolarGrid(Centre, 32, 16, ROT, decimals);
				for(int i = 0; i < 300; i++)
				{
					Vector2D v = Centre + new Vector2D((rnd.NextDouble() * 2 - 1) * 2000, (rnd.NextDouble() * 2 - 1) * 2000);
					Vector2D s = g.Snap(v);
					double r = (s - Centre).GetLength();
					string at = " decimals " + decimals + " v " + v + " s " + s;

					// Rounding to decimals moves the point by at most half a unit per axis
					double tol = (decimals == 0 ? 0.75 : 0.001);
					Assert.True(Math.Abs(r - Math.Round(r / 32) * 32) <= tol, "radius on a ring:" + at);
					if(r > 16)
					{
						double arc = OffStep(AngleFrom(g, s), g.SpokeAngle) * g.SpokeAngle * r;
						Assert.True(arc <= tol, "angle on a spoke:" + at + " arc off " + arc);
					}
					Assert.Equal(Math.Round(s.x, decimals), s.x);
					Assert.Equal(Math.Round(s.y, decimals), s.y);
				}
			}
		}

		[Fact]
		public void SnapIsStableWhereCrossingsAreApart()
		{
			Random rnd = new Random(4);
			foreach(int decimals in new[] { 3, 0 })
			{
				PolarGrid g = new PolarGrid(Centre, 32, 16, ROT, decimals);
				for(int i = 0; i < 300; i++)
				{
					Vector2D v = Centre + new Vector2D((rnd.NextDouble() * 2 - 1) * 2000, (rnd.NextDouble() * 2 - 1) * 2000);
					Vector2D s = g.Snap(v);
					double r = (s - Centre).GetLength();

					// Neighbouring crossings on a ring are r * spoke angle apart; skip where that is under 4 units
					if(r * g.SpokeAngle < 4) continue;
					Vector2D s2 = g.Snap(s);
					Assert.True((s2 - s).GetLength() < 1e-9, "snap twice, decimals " + decimals + ": " + s + " then " + s2);
				}
			}
		}

		[Fact]
		public void NearCentreSnapsToCentre()
		{
			PolarGrid g = new PolarGrid(new Vector2D(64, 64), 32, 16, 0, 0);
			Assert.Equal(new Vector2D(64, 64), g.Snap(new Vector2D(70, 60)));
			Assert.Equal(new Vector2D(64, 64), g.Snap(new Vector2D(64, 64)));
		}

		[Fact]
		public void SegmentThroughCentreCrossesEachRingTwice()
		{
			PolarGrid g = new PolarGrid(new Vector2D(0, 0), 32, 16, 0.1, 3);
			// Along the x axis, off every spoke (rotation 0.1), from -100 to 100: rings 1..3 twice each, plus the centre
			List<Vector2D> pts = g.LineIntersections(new Vector2D(-100, 0), new Vector2D(100, 0));
			int ringpoints = 0;
			foreach(Vector2D p in pts)
			{
				double r = p.GetLength();
				Assert.False(double.IsNaN(p.x) || double.IsNaN(p.y));
				Assert.True(Math.Abs(p.y) < 1e-9, "on the segment: " + p);
				if(r > 1e-6 && Math.Abs(r - Math.Round(r / 32) * 32) < 1e-9) ringpoints++;
			}
			Assert.Equal(6, ringpoints);
			Assert.Contains(pts, p => p.GetLength() < 1e-9);
		}

		[Fact]
		public void SegmentAlongSpokeHasNoCrossingOfItself()
		{
			PolarGrid g = new PolarGrid(new Vector2D(0, 0), 32, 16, 0, 3);
			// Along spoke 0 (the +x axis), from 10 to 100: only the rings at 32, 64 and 96
			List<Vector2D> pts = g.LineIntersections(new Vector2D(10, 0), new Vector2D(100, 0));
			Assert.Equal(3, pts.Count);
			foreach(Vector2D p in pts)
			{
				Assert.False(double.IsNaN(p.x) || double.IsNaN(p.y));
				Assert.True(Math.Abs(p.x - Math.Round(p.x / 32) * 32) < 1e-9, "ring crossing: " + p);
			}
		}

		[Fact]
		public void TangentMissHasNoRingCrossings()
		{
			// A short segment outside ring 1 and inside ring 2, between two spokes
			PolarGrid g = new PolarGrid(new Vector2D(0, 0), 32, 4, Math.PI / 4, 3);
			List<Vector2D> pts = g.LineIntersections(new Vector2D(40, -5), new Vector2D(40, 5));
			Assert.Empty(pts);
		}

		[Fact]
		public void SpokeCrossingsLieOnSpokes()
		{
			PolarGrid g = new PolarGrid(Centre, 32, 12, ROT, 3);
			List<Vector2D> pts = g.LineIntersections(Centre + new Vector2D(-300, 50), Centre + new Vector2D(300, 80));
			int spokes = 0;
			foreach(Vector2D p in pts)
			{
				double r = (p - Centre).GetLength();
				bool onring = Math.Abs(r - Math.Round(r / 32) * 32) < 1e-6;
				bool onspoke = OffStep(AngleFrom(g, p), g.SpokeAngle) * g.SpokeAngle * r < 1e-6;
				Assert.True(onring || onspoke, "crossing on a ring or spoke: " + p);
				if(onspoke) spokes++;
			}
			// A line passing beside the centre crosses half the spokes
			Assert.Equal(6, spokes);
		}

		[Fact]
		public void IntersectionsAreCapped()
		{
			PolarGrid g = new PolarGrid(new Vector2D(0, 0), 0.125, 360, 0, 3);
			List<Vector2D> pts = g.LineIntersections(new Vector2D(-30000, 1), new Vector2D(30000, 1));
			Assert.True(pts.Count <= PolarGrid.MAX_INTERSECTIONS, "count " + pts.Count);
		}

		[Fact]
		public void VisibleRangeAroundCentre()
		{
			PolarGrid g = new PolarGrid(new Vector2D(0, 0), 32, 16, 0, 3);
			g.VisibleRange(new RectangleF(-100, -50, 200, 100), out double rmin, out double rmax, out double amin, out double amax);
			Assert.Equal(0.0, rmin);
			Assert.True(Math.Abs(rmax - Math.Sqrt(100 * 100 + 50 * 50)) < 1e-6);
			Assert.Equal(0.0, amin);
			Assert.True(Math.Abs(amax - Math.PI * 2) < 1e-12);
		}

		[Fact]
		public void VisibleRangeFarFromCentre()
		{
			PolarGrid g = new PolarGrid(new Vector2D(0, 0), 32, 16, 0, 3);
			// A 100 x 100 view 10000 units east: narrow span around angle 0
			g.VisibleRange(new RectangleF(10000, -50, 100, 100), out double rmin, out double rmax, out double amin, out double amax);
			Assert.True(Math.Abs(rmin - 10000) < 1e-6, "rmin " + rmin);
			Assert.True(amax - amin < 0.02 && amax - amin > 0, "span " + (amax - amin));
			Assert.True(amin < 0 && amax > 0, "span around 0: " + amin + " " + amax);

			// West, across the atan2 seam
			g.VisibleRange(new RectangleF(-10100, -50, 100, 100), out rmin, out rmax, out amin, out amax);
			Assert.True(amax - amin < 0.02 && amax - amin > 0, "seam span " + (amax - amin));
		}
	}
}
