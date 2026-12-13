#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;

#endregion

namespace CodeImp.DoomBuilder.Geometry
{
	// Rings and spokes around a centre: ring k at radius k * Ring, spoke i at angle Rotation + i * 2pi / Spokes
	public struct PolarGrid
	{
		#region ================== Constants

		// Most crossings one line can return
		public const int MAX_INTERSECTIONS = 4096;

		#endregion

		#region ================== Variables

		public readonly Vector2D Center;
		public readonly double Ring;
		public readonly int Spokes;
		public readonly double Rotation;
		public readonly int Decimals;

		#endregion

		#region ================== Properties

		public double SpokeAngle { get { return Angle2D.PI2 / Spokes; } }

		#endregion

		#region ================== Constructor

		public PolarGrid(Vector2D center, double ring, int spokes, double rotation, int decimals)
		{
			Center = center;
			Ring = ring;
			Spokes = Math.Max(1, spokes);
			Rotation = rotation;
			Decimals = decimals;
		}

		#endregion

		#region ================== Methods

		// Nearest ring and spoke crossing, rounded to the map format's decimals
		public Vector2D Snap(Vector2D v)
		{
			Vector2D d = v - Center;
			double r = Math.Round(d.GetLength() / Ring) * Ring;
			if(r <= 0) return Rounded(Center);

			double step = SpokeAngle;
			double a = Math.Round((Math.Atan2(d.y, d.x) - Rotation) / step) * step + Rotation;
			return Rounded(new Vector2D(Center.x + Math.Cos(a) * r, Center.y + Math.Sin(a) * r));
		}

		private Vector2D Rounded(Vector2D v)
		{
			return new Vector2D(Math.Round(v.x, Decimals), Math.Round(v.y, Decimals));
		}

		// Where the segment crosses rings and spokes, end points excluded
		public List<Vector2D> LineIntersections(Vector2D v1, Vector2D v2)
		{
			List<Vector2D> coords = new List<Vector2D>();
			Vector2D dir = v2 - v1;
			double len2 = dir.GetLengthSq();
			if(len2 <= 0 || Ring <= 0) return coords;

			const double EPS = 1e-9;
			Vector2D w = v1 - Center;

			// Rings between the segment's nearest and farthest distance from the centre
			double tn = Math.Max(0, Math.Min(1, -Vector2D.DotProduct(w, dir) / len2));
			double dmin = (w + dir * tn).GetLength();
			double dmax = Math.Max(w.GetLength(), (v2 - Center).GetLength());
			int kmin = Math.Max(1, (int)Math.Ceiling(dmin / Ring - EPS));
			double kmaxd = Math.Floor(dmax / Ring + EPS);
			int kmax = (int)Math.Min(kmaxd, kmin + MAX_INTERSECTIONS);
			double b = 2 * Vector2D.DotProduct(w, dir);
			double c0 = w.GetLengthSq();
			for(int k = kmin; k <= kmax && coords.Count < MAX_INTERSECTIONS; k++)
			{
				double r = k * Ring;
				double disc = b * b - 4 * len2 * (c0 - r * r);
				if(disc < 0) continue;
				double sq = Math.Sqrt(disc);
				double t1 = (-b - sq) / (2 * len2);
				double t2 = (-b + sq) / (2 * len2);
				if(t1 > EPS && t1 < 1 - EPS) coords.Add(v1 + dir * t1);
				if(sq > 0 && t2 > EPS && t2 < 1 - EPS) coords.Add(v1 + dir * t2);
			}

			// Spokes: rays from the centre; a segment along a spoke never crosses it
			double step = SpokeAngle;
			double dlen = Math.Sqrt(len2);
			for(int i = 0; i < Spokes && coords.Count < MAX_INTERSECTIONS; i++)
			{
				double a = Rotation + i * step;
				Vector2D u = new Vector2D(Math.Cos(a), Math.Sin(a));
				double denom = Cross(u, dir);
				if(Math.Abs(denom) < EPS * dlen) continue;
				double s = Cross(w, dir) / denom;
				double t = Cross(w, u) / denom;
				if(s > EPS && t > EPS && t < 1 - EPS) coords.Add(v1 + dir * t);
			}

			// The centre lies on every spoke
			Vector2D cc = w + dir * tn;
			if(cc.GetLengthSq() < EPS && tn > EPS && tn < 1 - EPS) coords.Add(Center);

			if(coords.Count > MAX_INTERSECTIONS) coords.RemoveRange(MAX_INTERSECTIONS, coords.Count - MAX_INTERSECTIONS);

			return coords;
		}

		private static double Cross(Vector2D a, Vector2D b)
		{
			return a.x * b.y - a.y * b.x;
		}

		// Radius range of the view and, when the centre is outside it, the angle span it covers (full circle otherwise)
		public void VisibleRange(RectangleF view, out double rmin, out double rmax, out double amin, out double amax)
		{
			double left = Math.Min(view.Left, view.Right), right = Math.Max(view.Left, view.Right);
			double bottom = Math.Min(view.Top, view.Bottom), top = Math.Max(view.Top, view.Bottom);
			Vector2D[] corners = { new Vector2D(left, bottom), new Vector2D(right, bottom), new Vector2D(right, top), new Vector2D(left, top) };

			rmax = 0;
			foreach(Vector2D p in corners) rmax = Math.Max(rmax, (p - Center).GetLength());

			bool inside = Center.x >= left && Center.x <= right && Center.y >= bottom && Center.y <= top;
			if(inside)
			{
				rmin = 0;
				amin = 0;
				amax = Angle2D.PI2;
				return;
			}

			Vector2D nearest = new Vector2D(Math.Max(left, Math.Min(right, Center.x)), Math.Max(bottom, Math.Min(top, Center.y)));
			rmin = (nearest - Center).GetLength();

			// The view is convex and the centre outside it, so its corners span less than half a turn
			double reference = Math.Atan2(corners[0].y - Center.y, corners[0].x - Center.x);
			double lo = 0, hi = 0;
			for(int i = 1; i < corners.Length; i++)
			{
				double diff = Math.Atan2(corners[i].y - Center.y, corners[i].x - Center.x) - reference;
				while(diff > Math.PI) diff -= Angle2D.PI2;
				while(diff <= -Math.PI) diff += Angle2D.PI2;
				lo = Math.Min(lo, diff);
				hi = Math.Max(hi, diff);
			}
			amin = reference + lo;
			amax = reference + hi;
		}

		#endregion
	}
}
