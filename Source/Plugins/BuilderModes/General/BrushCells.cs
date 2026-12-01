#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Geometry;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// The cells one brush drag paints: a square lattice of spacing, anchored at the grid origin and turned
	// with the grid. Each cell is rolled against the density once per drag, and a hit places one thing.
	public sealed class BrushCells
	{
		#region ================== Constants

		public const double MIN_SPACING = 16.0;

		#endregion

		#region ================== Variables

		private readonly double spacing;
		private readonly Vector2D origin;
		private readonly double rotate;
		private readonly double density;
		private readonly double jitter;
		private readonly Random rng;
		private readonly HashSet<long> rolled = new HashSet<long>();

		#endregion

		#region ================== Properties

		public double Spacing { get { return spacing; } }
		public int RolledCount { get { return rolled.Count; } }

		#endregion

		#region ================== Constructor

		// density is 0-1; jitter is the largest offset of a thing from its cell centre, per axis
		public BrushCells(double spacing, Vector2D origin, double rotate, double density, double jitter, Random rng)
		{
			this.spacing = Math.Max(1.0, spacing);
			this.origin = origin;
			this.rotate = rotate;
			this.density = density;
			this.jitter = Math.Max(0.0, jitter);
			this.rng = rng;
		}

		#endregion

		#region ================== Spacing

		// Auto spacing: the largest diameter, at least MIN_SPACING
		public static double AutoSpacing(double diameter)
		{
			return Math.Max(MIN_SPACING, diameter);
		}

		// On the grid, spacing rounds up to a multiple of the grid size so every cell centre is a grid point
		public static double GridSpacing(double spacing, double gridsize)
		{
			if(gridsize <= 0) return spacing;
			return Math.Max(1, Math.Ceiling(spacing / gridsize - 1e-9)) * gridsize;
		}

		// Off the grid, a thing may move this far from its cell centre per axis without touching a neighbour
		public static double Jitter(double spacing, double diameter)
		{
			return Math.Max(0.0, (spacing - diameter) / 2.0);
		}

		#endregion

		#region ================== Cells

		private Vector2D ToLocal(Vector2D p)
		{
			return (p - origin).GetRotated(-rotate) / spacing;
		}

		private Vector2D ToMap(double x, double y)
		{
			return new Vector2D(x * spacing, y * spacing).GetRotated(rotate) + origin;
		}

		private static long Key(long i, long j)
		{
			return (i << 32) ^ (j & 0xFFFFFFFFL);
		}

		// The centre of the cell nearest to p
		public Vector2D NearestCentre(Vector2D p)
		{
			Vector2D l = ToLocal(p);
			return ToMap(Math.Round(l.x), Math.Round(l.y));
		}

		// Rolls every cell not rolled yet in this drag whose centre lies within radius of the segment from a
		// to b, plus the cell nearest to b, and returns where the hits go.
		public List<Vector2D> Stroke(Vector2D a, Vector2D b, double radius)
		{
			List<Vector2D> hits = new List<Vector2D>();
			Vector2D la = ToLocal(a);
			Vector2D lb = ToLocal(b);
			double r = Math.Max(0.0, radius) / spacing;

			long mini = (long)Math.Floor(Math.Min(la.x, lb.x) - r);
			long maxi = (long)Math.Ceiling(Math.Max(la.x, lb.x) + r);
			long minj = (long)Math.Floor(Math.Min(la.y, lb.y) - r);
			long maxj = (long)Math.Ceiling(Math.Max(la.y, lb.y) + r);
			Line2D seg = new Line2D(la, lb);
			double rsq = r * r + 1e-9;

			for(long i = mini; i <= maxi; i++)
				for(long j = minj; j <= maxj; j++)
				{
					Vector2D c = new Vector2D(i, j);
					double dsq = (la == lb) ? Vector2D.DistanceSq(c, la) : seg.GetDistanceToLineSq(c, true);
					if(dsq <= rsq) Roll(i, j, hits);
				}

			Roll((long)Math.Round(lb.x), (long)Math.Round(lb.y), hits);
			return hits;
		}

		private void Roll(long i, long j, List<Vector2D> hits)
		{
			if(!rolled.Add(Key(i, j))) return;
			if(density < 1.0 && rng.NextDouble() >= density) return;

			double x = i, y = j;
			if(jitter > 0)
			{
				double jl = jitter / spacing;
				x += (rng.NextDouble() * 2 - 1) * jl;
				y += (rng.NextDouble() * 2 - 1) * jl;
			}
			hits.Add(ToMap(x, y));
		}

		#endregion
	}
}
