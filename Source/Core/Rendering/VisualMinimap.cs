using System;
using System.Drawing;
using CodeImp.DoomBuilder.Geometry;

namespace CodeImp.DoomBuilder.Rendering
{
	// The Visual mode minimap inset: its placement, the map to screen transform and line clipping
	public static class VisualMinimap
	{
		public const int MARGIN = 12;
		public const int MIN_SIDE = 140;
		public const int MAX_SIDE = 320;
		public const int DEFAULT_RANGE = 2048;

		// Allowed ranges: the inset's half-width in map units
		public static readonly int[] RANGES = { 1024, 2048, 4096, 8192 };

		public static VisualMinimapMode Next(VisualMinimapMode mode)
		{
			switch(mode)
			{
				case VisualMinimapMode.NONE: return VisualMinimapMode.NORTHUP;
				case VisualMinimapMode.NORTHUP: return VisualMinimapMode.FOLLOW;
				default: return VisualMinimapMode.NONE;
			}
		}

		public static int NextRange(int range)
		{
			int i = Array.IndexOf(RANGES, range);
			if(i < 0) return DEFAULT_RANGE;
			return RANGES[(i + 1) % RANGES.Length];
		}

		// The allowed range nearest to the given value (the lower one on a tie)
		public static int ClampRange(int range)
		{
			int best = RANGES[0];
			foreach(int r in RANGES)
				if(Math.Abs((long)r - range) < Math.Abs((long)best - range)) best = r;
			return best;
		}

		// The inset's rectangle in pixels: top right, square, a quarter of the viewport height within limits
		public static Rectangle Rect(Size viewport)
		{
			int side = General.Clamp((int)Math.Round(viewport.Height * 0.25), MIN_SIDE, MAX_SIDE);
			return new Rectangle(viewport.Width - MARGIN - side, MARGIN, side, side);
		}

		// The area drawing is clipped to: pixel centres strictly inside the 1 px border
		public static RectangleF ClipRect(RectangleF r)
		{
			return RectangleF.FromLTRB(r.Left + 1.5f, r.Top + 1.5f, r.Right - 1.5f, r.Bottom - 1.5f);
		}

		// Unit view direction on the map, independent of pitch
		public static Vector2D Facing(double anglexy)
		{
			return new Vector2D(-Math.Sin(anglexy), Math.Cos(anglexy));
		}

		public struct View
		{
			private readonly Vector2D center;
			private readonly Vector2D forward;
			private readonly Vector2D right;
			private readonly double range;
			private readonly double scale;
			private readonly double cx, cy;
			private readonly bool follow;

			public Vector2D ScreenCenter { get { return new Vector2D(cx, cy); } }

			public View(Vector2D camera, Vector2D facing, double range, RectangleF rect, VisualMinimapMode mode)
			{
				center = camera;
				forward = facing;
				right = new Vector2D(facing.y, -facing.x);
				this.range = range;
				scale = rect.Width * 0.5 / range;
				cx = rect.Left + rect.Width * 0.5 + 0.5;
				cy = rect.Top + rect.Height * 0.5 + 0.5;
				follow = (mode == VisualMinimapMode.FOLLOW);
			}

			public Vector2D ToScreen(Vector2D map)
			{
				Vector2D d = map - center;
				if(follow) return new Vector2D(cx + (d.x * right.x + d.y * right.y) * scale, cy - (d.x * forward.x + d.y * forward.y) * scale);
				return new Vector2D(cx + d.x * scale, cy - d.y * scale);
			}

			// The map area the inset can show: the range square, enlarged to hold any rotation of it when following
			public RectangleF WorldBox()
			{
				double h = follow ? range * Math.Sqrt(2.0) : range;
				return new RectangleF((float)(center.x - h), (float)(center.y - h), (float)(2 * h), (float)(2 * h));
			}

			// Screen end point of a view cone edge, halfangle off the facing to the left or right
			public Vector2D ConeEdge(double halfangle, bool left, double length)
			{
				double f = Math.Cos(halfangle);
				double r = (left ? -1 : 1) * Math.Sin(halfangle);
				double sx, sy;
				if(follow)
				{
					sx = r;
					sy = -f;
				}
				else
				{
					sx = forward.x * f + right.x * r;
					sy = -(forward.y * f + right.y * r);
				}
				return new Vector2D(cx + sx * length, cy + sy * length);
			}
		}

		// The map gathered for the camera's cell: holds the world box of any camera position in that cell
		public static RectangleF GatherBox(Vector2D camera, int range, VisualMinimapMode mode, out int cellx, out int celly)
		{
			double cell = range * 0.25;
			cellx = (int)Math.Floor(camera.x / cell);
			celly = (int)Math.Floor(camera.y / cell);
			double h = (mode == VisualMinimapMode.FOLLOW ? range * Math.Sqrt(2.0) : range) + cell;
			double x = (cellx + 0.5) * cell, y = (celly + 0.5) * cell;
			return new RectangleF((float)(x - h), (float)(y - h), (float)(2 * h), (float)(2 * h));
		}

		// Half-pixel offset along a screen line's minor axis: the quad between a +- it and b +- it covers what a 1 px GL line does
		public static Vector2D LineOffset(Vector2D a, Vector2D b)
		{
			return Math.Abs(b.x - a.x) >= Math.Abs(b.y - a.y) ? new Vector2D(0.0, 0.5) : new Vector2D(0.5, 0.0);
		}

		// Liang-Barsky: cuts the line to the rectangle, false when nothing of it is inside
		public static bool ClipLine(ref Vector2D a, ref Vector2D b, RectangleF r)
		{
			double dx = b.x - a.x, dy = b.y - a.y;
			double t0 = 0.0, t1 = 1.0;
			if(!ClipEdge(-dx, a.x - r.Left, ref t0, ref t1)) return false;
			if(!ClipEdge(dx, r.Right - a.x, ref t0, ref t1)) return false;
			if(!ClipEdge(-dy, a.y - r.Top, ref t0, ref t1)) return false;
			if(!ClipEdge(dy, r.Bottom - a.y, ref t0, ref t1)) return false;

			Vector2D start = a;
			if(t1 < 1.0) b = new Vector2D(start.x + t1 * dx, start.y + t1 * dy);
			if(t0 > 0.0) a = new Vector2D(start.x + t0 * dx, start.y + t0 * dy);
			return true;
		}

		private static bool ClipEdge(double p, double q, ref double t0, ref double t1)
		{
			if(p == 0.0) return q >= 0.0;
			double t = q / p;
			if(p < 0.0)
			{
				if(t > t1) return false;
				if(t > t0) t0 = t;
			}
			else
			{
				if(t < t0) return false;
				if(t < t1) t1 = t;
			}
			return true;
		}
	}
}
