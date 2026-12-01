#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Geometry;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public enum PlacementShape
	{
		Rectangle,
		Ellipse,
		Triangle,
		RightTriangle,
	}

	// Where the Line and Shape tools put things: rows split evenly, outlines and filled lattices.
	// Each generator stops once it has more than limit positions, so the caller can tell a capped layout.
	public static class PlacementShapes
	{
		#region ================== Constants

		private const double EPSILON = 1e-6;
		private const int ELLIPSE_SAMPLES = 4096;

		#endregion

		#region ================== Divisions

		// How many even gaps a length gets: about length / spacing, but never shorter than mingap
		public static int Divisions(double length, double spacing, double mingap)
		{
			if(length < EPSILON) return 0;
			int n = Math.Max(1, (int)Math.Round(length / Math.Max(EPSILON, spacing)));
			if(mingap > EPSILON && length / n < mingap - EPSILON) n = Math.Max(1, (int)Math.Floor(length / mingap + EPSILON));
			return n;
		}

		#endregion

		#region ================== Line

		// Both ends and evenly between them; a zero-length line is one position
		public static List<Vector2D> Line(Vector2D a, Vector2D b, double spacing, double mingap, int limit)
		{
			List<Vector2D> result = new List<Vector2D>();
			AddEdge(result, a, b, spacing, mingap, limit, true);
			return result;
		}

		// Adds an edge's positions, with or without its end, stopping past limit
		private static void AddEdge(List<Vector2D> result, Vector2D a, Vector2D b, double spacing, double mingap, int limit, bool withend)
		{
			int n = Divisions(Vector2D.Distance(a, b), spacing, mingap);
			int last = withend ? n : n - 1;
			for(int i = 0; i <= last && result.Count <= limit; i++)
				result.Add((n == 0) ? a : a + (b - a) * ((double)i / n));
		}

		// The end of a line from a toward b, turned to the nearest 45° step; diagonals keep the larger axis
		public static Vector2D ConstrainLine(Vector2D a, Vector2D b)
		{
			Vector2D d = b - a;
			if(d.GetLengthSq() < EPSILON) return b;

			int step = (int)Math.Round(Math.Atan2(d.y, d.x) / (Math.PI / 4));
			step = ((step % 8) + 8) % 8;
			double m = Math.Max(Math.Abs(d.x), Math.Abs(d.y));
			switch(step)
			{
				case 0: return new Vector2D(a.x + Math.Abs(d.x), a.y);
				case 4: return new Vector2D(a.x - Math.Abs(d.x), a.y);
				case 2: return new Vector2D(a.x, a.y + Math.Abs(d.y));
				case 6: return new Vector2D(a.x, a.y - Math.Abs(d.y));
				default: return new Vector2D(a.x + Sign(d.x) * m, a.y + Sign(d.y) * m);
			}
		}

		// Left of the direction from a to b, or zero for a zero-length line
		public static Vector2D LeftNormal(Vector2D a, Vector2D b)
		{
			Vector2D d = b - a;
			double len = d.GetLength();
			if(len < EPSILON) return new Vector2D(0, 0);
			return new Vector2D(-d.y / len, d.x / len);
		}

		#endregion

		#region ================== Shapes

		private static double Sign(double v)
		{
			return (v < 0) ? -1.0 : 1.0;
		}

		// The far corner of a square box, or for the triangle a box half as high as wide (45° base angles)
		public static Vector2D ConstrainShape(PlacementShape shape, Vector2D a, Vector2D b)
		{
			double dx = Math.Abs(b.x - a.x), dy = Math.Abs(b.y - a.y);
			double sx = Sign(b.x - a.x), sy = Sign(b.y - a.y);
			if(shape == PlacementShape.Triangle)
			{
				if(dx >= 2 * dy) dy = dx / 2;
				else dx = dy * 2;
			}
			else
			{
				dx = dy = Math.Max(dx, dy);
			}
			return new Vector2D(a.x + sx * dx, a.y + sy * dy);
		}

		// The corners of a polygon shape in a box dragged from a to b
		public static Vector2D[] Corners(PlacementShape shape, Vector2D a, Vector2D b)
		{
			switch(shape)
			{
				// Base on the drag's start edge, apex at the middle of the far edge
				case PlacementShape.Triangle: return new[] { a, new Vector2D(b.x, a.y), new Vector2D((a.x + b.x) / 2, b.y) };
				// Right angle at the drag start
				case PlacementShape.RightTriangle: return new[] { a, new Vector2D(b.x, a.y), new Vector2D(a.x, b.y) };
				case PlacementShape.Rectangle: return new[] { a, new Vector2D(b.x, a.y), b, new Vector2D(a.x, b.y) };
				default: return null;
			}
		}

		// The shape's outline as a closed polyline, for drawing it
		public static List<Vector2D> Guide(PlacementShape shape, Vector2D a, Vector2D b, int segments)
		{
			List<Vector2D> result = new List<Vector2D>();
			if(shape == PlacementShape.Ellipse)
			{
				Vector2D c = (a + b) / 2;
				double rx = Math.Abs(b.x - a.x) / 2, ry = Math.Abs(b.y - a.y) / 2;
				for(int i = 0; i <= segments; i++)
				{
					double t = Angle2D.PI2 * i / segments;
					result.Add(new Vector2D(c.x + Math.Cos(t) * rx, c.y + Math.Sin(t) * ry));
				}
				return result;
			}

			result.AddRange(Corners(shape, a, b));
			result.Add(a);
			return result;
		}

		// The positions of a shape dragged from a to b: corners and evenly split edges (an ellipse evenly by
		// arc length), and when filled a lattice of spacing from the box's start corner, kept inside the shape
		// and at least mingap from every outline position. A box with no width or height is a line.
		public static List<Vector2D> Shape(PlacementShape shape, Vector2D a, Vector2D b, bool filled, double spacing, double mingap, int limit)
		{
			if(Math.Abs(b.x - a.x) < EPSILON || Math.Abs(b.y - a.y) < EPSILON) return Line(a, b, spacing, mingap, limit);

			List<Vector2D> result = (shape == PlacementShape.Ellipse) ? EllipseOutline(a, b, spacing, mingap, limit) : PolygonOutline(Corners(shape, a, b), spacing, mingap, limit);
			if(filled && result.Count <= limit) AddLattice(result, shape, a, b, spacing, mingap, limit);
			return result;
		}

		private static List<Vector2D> PolygonOutline(Vector2D[] corners, double spacing, double mingap, int limit)
		{
			List<Vector2D> result = new List<Vector2D>();
			for(int i = 0; i < corners.Length && result.Count <= limit; i++)
				AddEdge(result, corners[i], corners[(i + 1) % corners.Length], spacing, mingap, limit, false);
			return result;
		}

		private static List<Vector2D> EllipseOutline(Vector2D a, Vector2D b, double spacing, double mingap, int limit)
		{
			Vector2D c = (a + b) / 2;
			double rx = Math.Abs(b.x - a.x) / 2, ry = Math.Abs(b.y - a.y) / 2;

			// Cumulative length along a fine polyline, then positions at even fractions of the perimeter
			Vector2D[] pts = new Vector2D[ELLIPSE_SAMPLES + 1];
			double[] along = new double[ELLIPSE_SAMPLES + 1];
			for(int i = 0; i <= ELLIPSE_SAMPLES; i++)
			{
				double t = Angle2D.PI2 * i / ELLIPSE_SAMPLES;
				pts[i] = new Vector2D(c.x + Math.Cos(t) * rx, c.y + Math.Sin(t) * ry);
				if(i > 0) along[i] = along[i - 1] + Vector2D.Distance(pts[i - 1], pts[i]);
			}

			double perimeter = along[ELLIPSE_SAMPLES];
			int n = Math.Max(1, Divisions(perimeter, spacing, mingap));
			List<Vector2D> result = new List<Vector2D>();
			int seg = 0;
			for(int k = 0; k < n && result.Count <= limit; k++)
			{
				double s = perimeter * k / n;
				while(seg < ELLIPSE_SAMPLES - 1 && along[seg + 1] < s) seg++;
				double len = along[seg + 1] - along[seg];
				double f = (len > 0) ? (s - along[seg]) / len : 0;
				result.Add(pts[seg] + (pts[seg + 1] - pts[seg]) * f);
			}
			return result;
		}

		private static bool Inside(PlacementShape shape, Vector2D a, Vector2D b, Vector2D p)
		{
			if(shape == PlacementShape.Ellipse)
			{
				Vector2D c = (a + b) / 2;
				double rx = Math.Abs(b.x - a.x) / 2, ry = Math.Abs(b.y - a.y) / 2;
				double ex = (p.x - c.x) / rx, ey = (p.y - c.y) / ry;
				return ex * ex + ey * ey < 1.0;
			}

			// Inside a convex polygon: on the same side of every edge
			Vector2D[] corners = Corners(shape, a, b);
			int side = 0;
			for(int i = 0; i < corners.Length; i++)
			{
				Vector2D e0 = corners[i], e1 = corners[(i + 1) % corners.Length];
				double cross = (e1.x - e0.x) * (p.y - e0.y) - (e1.y - e0.y) * (p.x - e0.x);
				int s = (cross > EPSILON) ? 1 : (cross < -EPSILON) ? -1 : 0;
				if(s == 0) return false;
				if(side == 0) side = s;
				else if(s != side) return false;
			}
			return true;
		}

		private static void AddLattice(List<Vector2D> result, PlacementShape shape, Vector2D a, Vector2D b, double spacing, double mingap, int limit)
		{
			spacing = Math.Max(EPSILON, spacing);
			double gap = Math.Max(EPSILON, mingap);
			double sx = Sign(b.x - a.x), sy = Sign(b.y - a.y);
			int nx = (int)Math.Floor(Math.Abs(b.x - a.x) / spacing + EPSILON);
			int ny = (int)Math.Floor(Math.Abs(b.y - a.y) / spacing + EPSILON);

			// Outline positions by cell of gap, so each lattice point checks only its neighbours
			Dictionary<long, List<Vector2D>> outline = new Dictionary<long, List<Vector2D>>();
			foreach(Vector2D p in result)
			{
				long key = CellKey((long)Math.Floor(p.x / gap), (long)Math.Floor(p.y / gap));
				List<Vector2D> list;
				if(!outline.TryGetValue(key, out list)) outline[key] = list = new List<Vector2D>();
				list.Add(p);
			}

			for(int j = 0; j <= ny; j++)
				for(int i = 0; i <= nx; i++)
				{
					if(result.Count > limit) return;
					Vector2D p = new Vector2D(a.x + sx * i * spacing, a.y + sy * j * spacing);
					if(Inside(shape, a, b, p) && FarFrom(outline, p, gap)) result.Add(p);
				}
		}

		private static long CellKey(long i, long j)
		{
			return (i << 32) ^ (j & 0xFFFFFFFFL);
		}

		private static bool FarFrom(Dictionary<long, List<Vector2D>> cells, Vector2D p, double gap)
		{
			long ci = (long)Math.Floor(p.x / gap), cj = (long)Math.Floor(p.y / gap);
			double gapsq = gap * gap - EPSILON;
			for(long i = ci - 1; i <= ci + 1; i++)
				for(long j = cj - 1; j <= cj + 1; j++)
				{
					List<Vector2D> list;
					if(!cells.TryGetValue(CellKey(i, j), out list)) continue;
					foreach(Vector2D q in list)
						if(Vector2D.DistanceSq(p, q) < gapsq) return false;
				}
			return true;
		}

		#endregion
	}
}
