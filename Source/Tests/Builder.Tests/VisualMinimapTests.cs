using System.Drawing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Rendering;

namespace Builder.Tests
{
	public class VisualMinimapTests
	{
		private static readonly RectangleF Inset = new RectangleF(500, 12, 200, 200);
		private static readonly Vector2D Camera = new Vector2D(1234.5, -987.25);

		private static void Near(double expected, double actual)
		{
			Assert.True(Math.Abs(expected - actual) < 1e-6, $"expected {expected}, got {actual}");
		}

		private static void Near(Vector2D expected, Vector2D actual)
		{
			Near(expected.x, actual.x);
			Near(expected.y, actual.y);
		}

		private static double Deg(double d) { return d * Math.PI / 180.0; }

		private static VisualMinimap.View MakeView(double anglexy, VisualMinimapMode mode, double range = 2048)
		{
			return new VisualMinimap.View(Camera, VisualMinimap.Facing(anglexy), range, Inset, mode);
		}

		[Fact]
		public void CameraMapsToInsetCentre()
		{
			Vector2D centre = new Vector2D(600.5, 112.5);
			foreach(VisualMinimapMode mode in new[] { VisualMinimapMode.NORTHUP, VisualMinimapMode.FOLLOW })
				foreach(double a in new[] { 0.0, 1.3, 4.0 })
					Near(centre, MakeView(a, mode).ToScreen(Camera));
		}

		[Fact]
		public void NorthUpPutsNorthAtTopAndEastAtRight()
		{
			VisualMinimap.View v = MakeView(Deg(217), VisualMinimapMode.NORTHUP);
			Near(new Vector2D(600.5, 12.5), v.ToScreen(Camera + new Vector2D(0, 2048)));
			Near(new Vector2D(700.5, 112.5), v.ToScreen(Camera + new Vector2D(2048, 0)));
		}

		[Fact]
		public void FollowPutsFacingAtTopAndRightAtRight()
		{
			foreach(double deg in new[] { 0.0, 90.0, 217.0 })
			{
				Vector2D f = VisualMinimap.Facing(Deg(deg));
				Vector2D right = new Vector2D(f.y, -f.x);
				VisualMinimap.View v = MakeView(Deg(deg), VisualMinimapMode.FOLLOW);
				Near(new Vector2D(600.5, 12.5), v.ToScreen(Camera + f * 2048));
				Near(new Vector2D(700.5, 112.5), v.ToScreen(Camera + right * 2048));
			}
		}

		[Fact]
		public void FacingIgnoresPitch()
		{
			foreach(double a in new[] { 0.0, 0.7, 2.5, 5.9 })
				foreach(double z in new[] { 91.0, 180.0, 269.0 })
				{
					Vector3D v = Vector3D.FromAngleXYZ(a, Deg(z));
					Vector2D xy = new Vector2D(v.x, v.y);
					Near(xy / xy.GetLength(), VisualMinimap.Facing(a));
				}
		}

		[Fact]
		public void ConeEdgesMirrorAboutVerticalInFollowMode()
		{
			VisualMinimap.View v = MakeView(Deg(33), VisualMinimapMode.FOLLOW);
			Vector2D c = v.ScreenCenter;
			Vector2D l = v.ConeEdge(Deg(59), true, 60) - c;
			Vector2D r = v.ConeEdge(Deg(59), false, 60) - c;
			Near(-l.x, r.x);
			Near(l.y, r.y);
			Near(60, l.GetLength());
			Assert.True(l.x < 0 && l.y < 0);
			Near(Deg(59), Math.Acos(-l.y / 60));
		}

		[Fact]
		public void ConeEdgeFollowsFacingInNorthUpMode()
		{
			// Facing east: the cone's axis points right on screen
			VisualMinimap.View v = MakeView(Deg(270), VisualMinimapMode.NORTHUP);
			Vector2D c = v.ScreenCenter;
			Vector2D l = v.ConeEdge(Deg(30), true, 50) - c;
			Vector2D r = v.ConeEdge(Deg(30), false, 50) - c;
			Near(l.x, r.x);
			Near(-l.y, r.y);
			Assert.True(l.x > 0 && l.y < 0);
		}

		[Fact]
		public void WorldBoxCoversRangeAndRotations()
		{
			RectangleF n = MakeView(0, VisualMinimapMode.NORTHUP).WorldBox();
			Near(Camera.x - 2048, n.Left);
			Near(4096, n.Width);
			RectangleF f = MakeView(0, VisualMinimapMode.FOLLOW).WorldBox();
			Assert.True(Math.Abs(f.Width - 4096 * Math.Sqrt(2)) < 0.01);
			Assert.True(Math.Abs(f.Top - (Camera.y - 2048 * Math.Sqrt(2))) < 0.01);
		}

		[Fact]
		public void GatherBoxHoldsWorldBoxAnywhereInItsCell()
		{
			foreach(int range in VisualMinimap.RANGES)
			foreach(VisualMinimapMode mode in new[] { VisualMinimapMode.NORTHUP, VisualMinimapMode.FOLLOW })
			{
				double cell = range * 0.25;
				VisualMinimap.GatherBox(new Vector2D(-3 * cell + 1, 5 * cell + 1), range, mode, out int cx, out int cy);
				RectangleF first = RectangleF.Empty;
				for(int i = 0; i <= 10; i++)
				for(int j = 0; j <= 10; j++)
				{
					// Corners included, up to just short of the next cell
					Vector2D cam = new Vector2D((cx + i * 0.0999) * cell, (cy + j * 0.0999) * cell);
					RectangleF g = VisualMinimap.GatherBox(cam, range, mode, out int x, out int y);
					Assert.True(x == cx && y == cy, $"cell moved at {cam.x},{cam.y}");
					if(i == 0 && j == 0) first = g;
					Assert.True(g == first, "gather box differs within one cell");
					RectangleF w = new VisualMinimap.View(cam, VisualMinimap.Facing(Deg(37)), range, Inset, mode).WorldBox();
					Assert.True(g.Contains(w), $"range {range} {mode}: world box {w} outside gather box {g}");
				}
			}
		}

		[Fact]
		public void LineOffsetIsHalfPixelAcrossMinorAxis()
		{
			Near(new Vector2D(0, 0.5), VisualMinimap.LineOffset(new Vector2D(0, 0), new Vector2D(10, 3)));
			Near(new Vector2D(0, 0.5), VisualMinimap.LineOffset(new Vector2D(0, 0), new Vector2D(-10, -10)));
			Near(new Vector2D(0.5, 0), VisualMinimap.LineOffset(new Vector2D(0, 0), new Vector2D(3, -10)));
		}

		[Fact]
		public void ClipLineInsideUnchanged()
		{
			RectangleF r = new RectangleF(10, 10, 100, 100);
			Vector2D a = new Vector2D(20, 30), b = new Vector2D(90, 70);
			Assert.True(VisualMinimap.ClipLine(ref a, ref b, r));
			Near(new Vector2D(20, 30), a);
			Near(new Vector2D(90, 70), b);
		}

		private static void OnLine(Vector2D p, Vector2D a, Vector2D b)
		{
			Near(0, (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x));
		}

		[Fact]
		public void ClipLineCrossingEdgesEndsOnEdges()
		{
			RectangleF r = new RectangleF(10, 10, 100, 100);
			Vector2D oa = new Vector2D(50, 50), ob = new Vector2D(150, 80);
			Vector2D a = oa, b = ob;
			Assert.True(VisualMinimap.ClipLine(ref a, ref b, r));
			Near(oa, a);
			Near(110, b.x);
			OnLine(b, oa, ob);

			oa = new Vector2D(0, 20); ob = new Vector2D(120, 100);
			a = oa; b = ob;
			Assert.True(VisualMinimap.ClipLine(ref a, ref b, r));
			Near(10, a.x);
			Near(110, b.x);
			OnLine(a, oa, ob);
			OnLine(b, oa, ob);

			oa = new Vector2D(60, -40); ob = new Vector2D(60, 200);
			a = oa; b = ob;
			Assert.True(VisualMinimap.ClipLine(ref a, ref b, r));
			Near(new Vector2D(60, 10), a);
			Near(new Vector2D(60, 110), b);
		}

		[Fact]
		public void ClipLineOutsideIsRejected()
		{
			RectangleF r = new RectangleF(10, 10, 100, 100);
			Vector2D a = new Vector2D(120, 20), b = new Vector2D(200, 90);
			Assert.False(VisualMinimap.ClipLine(ref a, ref b, r));

			// Diagonal passing outside the top left corner
			a = new Vector2D(0, 15); b = new Vector2D(15, 0);
			Assert.False(VisualMinimap.ClipLine(ref a, ref b, r));
		}

		[Fact]
		public void ClipLineZeroLengthInsideIsKept()
		{
			RectangleF r = new RectangleF(10, 10, 100, 100);
			Vector2D a = new Vector2D(40, 40), b = a;
			Assert.True(VisualMinimap.ClipLine(ref a, ref b, r));
			Near(new Vector2D(40, 40), b);
		}

		[Fact]
		public void ClipLineCutsCrossArmAtEdge()
		{
			RectangleF r = new RectangleF(10, 10, 100, 100);
			Vector2D a = new Vector2D(109 - 3, 50), b = new Vector2D(109 + 3, 50);
			Assert.True(VisualMinimap.ClipLine(ref a, ref b, r));
			Near(106, a.x);
			Near(110, b.x);
		}

		[Fact]
		public void RectFollowsViewportHeightWithinLimits()
		{
			Rectangle small = VisualMinimap.Rect(new Size(800, 400));
			Assert.Equal(VisualMinimap.MIN_SIDE, small.Width);
			Assert.Equal(small.Width, small.Height);
			Rectangle big = VisualMinimap.Rect(new Size(3000, 2000));
			Assert.Equal(VisualMinimap.MAX_SIDE, big.Width);
			Rectangle mid = VisualMinimap.Rect(new Size(1200, 800));
			Assert.Equal(200, mid.Width);
			Assert.Equal(VisualMinimap.MARGIN, mid.Top);
			Assert.Equal(1200 - VisualMinimap.MARGIN, mid.Right);
		}

		[Fact]
		public void ClipRectIsInsideBorder()
		{
			RectangleF c = VisualMinimap.ClipRect(new RectangleF(10, 20, 100, 100));
			Near(11.5, c.Left);
			Near(21.5, c.Top);
			Near(108.5, c.Right);
			Near(118.5, c.Bottom);
		}

		[Fact]
		public void ModeAndRangeCycles()
		{
			Assert.Equal(VisualMinimapMode.NORTHUP, VisualMinimap.Next(VisualMinimapMode.NONE));
			Assert.Equal(VisualMinimapMode.FOLLOW, VisualMinimap.Next(VisualMinimapMode.NORTHUP));
			Assert.Equal(VisualMinimapMode.NONE, VisualMinimap.Next(VisualMinimapMode.FOLLOW));

			Assert.Equal(2048, VisualMinimap.NextRange(1024));
			Assert.Equal(4096, VisualMinimap.NextRange(2048));
			Assert.Equal(8192, VisualMinimap.NextRange(4096));
			Assert.Equal(1024, VisualMinimap.NextRange(8192));
			Assert.Equal(2048, VisualMinimap.NextRange(3000));

			Assert.Equal(1024, VisualMinimap.ClampRange(0));
			Assert.Equal(1024, VisualMinimap.ClampRange(1536));
			Assert.Equal(2048, VisualMinimap.ClampRange(1537));
			Assert.Equal(8192, VisualMinimap.ClampRange(100000));
			Assert.Equal(4096, VisualMinimap.ClampRange(4096));
		}
	}
}
