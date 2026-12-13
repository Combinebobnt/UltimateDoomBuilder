#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using CodeImp.DoomBuilder.Geometry;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public struct FillCell
	{
		public Vector2D Position;
		public double TypeRoll;
		public int AngleSeed;
	}

	// Lays a fill out on the brush's lattice. Each cell's rolls come from a hash of the seed and the cell,
	// so a layout doesn't depend on the order cells are visited and a smaller fill is a subset of a bigger one.
	// A cell belongs to the area its centre is in, so fills of neighbouring areas never both take a cell.
	public static class PlacementFill
	{
		#region ================== Constants

		public const int MAX_FILL_CELLS = 262144;

		#endregion

		#region ================== Layout

		// density is 0-1; jitter is the largest offset from a cell centre per axis; margin 0 skips the outline test.
		// Stops past limit (returning limit + 1 cells), and returns nothing when bounds holds too many cells.
		public static List<FillCell> Layout(RectangleF bounds, Func<Vector2D, bool> inside, IList<Line2D> outline,
			double spacing, Vector2D origin, double rotate, double density, double jitter, double margin,
			int seed, int limit, out bool toomanycells)
		{
			List<FillCell> cells = new List<FillCell>();
			toomanycells = false;
			spacing = Math.Max(1.0, spacing);

			// The bounds' corners in lattice space, grown by one cell
			double mini = double.MaxValue, maxi = double.MinValue, minj = double.MaxValue, maxj = double.MinValue;
			foreach(Vector2D corner in new[] { new Vector2D(bounds.Left, bounds.Top), new Vector2D(bounds.Right, bounds.Top),
											   new Vector2D(bounds.Left, bounds.Bottom), new Vector2D(bounds.Right, bounds.Bottom) })
			{
				Vector2D l = (corner - origin).GetRotated(-rotate) / spacing;
				mini = Math.Min(mini, l.x); maxi = Math.Max(maxi, l.x);
				minj = Math.Min(minj, l.y); maxj = Math.Max(maxj, l.y);
			}
			long i0 = (long)Math.Floor(mini) - 1, i1 = (long)Math.Ceiling(maxi) + 1;
			long j0 = (long)Math.Floor(minj) - 1, j1 = (long)Math.Ceiling(maxj) + 1;
			if((double)(i1 - i0 + 1) * (j1 - j0 + 1) > MAX_FILL_CELLS)
			{
				toomanycells = true;
				return cells;
			}

			double jl = Math.Max(0.0, jitter) / spacing;
			OutlineGrid near = (margin > 0 && outline.Count > 0) ? new OutlineGrid(outline, margin) : null;
			for(long i = i0; i <= i1; i++)
			{
				for(long j = j0; j <= j1; j++)
				{
					ulong state = Hash(seed, i, j);
					double densityroll = NextDouble(ref state);
					double jx = NextDouble(ref state);
					double jy = NextDouble(ref state);
					double typeroll = NextDouble(ref state);
					int angleseed = (int)(Next(ref state) & 0x7FFFFFFF);
					if(density < 1.0 && densityroll >= density) continue;

					Vector2D p = new Vector2D(i * spacing, j * spacing).GetRotated(rotate) + origin;
					if(!inside(p)) continue;
					if(jl > 0)
					{
						p = new Vector2D((i + (jx * 2 - 1) * jl) * spacing, (j + (jy * 2 - 1) * jl) * spacing).GetRotated(rotate) + origin;
						if(!inside(p)) continue;
					}
					if(near != null && near.TooClose(p)) continue;

					cells.Add(new FillCell { Position = p, TypeRoll = typeroll, AngleSeed = angleseed });
					if(cells.Count > limit) return cells;
				}
			}
			return cells;
		}

		// The index of the mix type a cell's roll picks, evenly over count types
		public static int TypeIndex(double roll, int count)
		{
			if(count <= 1) return 0;
			return Math.Min(count - 1, (int)(roll * count));
		}

		// The outline's lines by square buckets, each listing the lines within margin of some point in it
		private sealed class OutlineGrid
		{
			private readonly IList<Line2D> lines;
			private readonly double margin;
			private readonly double marginsq;
			private readonly double size;
			private readonly Dictionary<long, List<int>> buckets = new Dictionary<long, List<int>>();

			public OutlineGrid(IList<Line2D> lines, double margin)
			{
				this.lines = lines;
				this.margin = margin;
				marginsq = margin * margin;
				size = Math.Max(64.0, margin * 2);

				for(int n = 0; n < lines.Count; n++)
				{
					Vector2D a = lines[n].v1, b = lines[n].v2;
					double lox = Math.Min(a.x, b.x), hix = Math.Max(a.x, b.x);
					for(long ix = Cell(lox - margin); ix <= Cell(hix + margin); ix++)
					{
						// The line's y extent over this column grown by margin; a point within margin of the line
						// has its nearest line point within margin in x
						double x0 = Math.Max(lox, ix * size - margin), x1 = Math.Min(hix, (ix + 1) * size + margin);
						double ya = a.y, yb = b.y;
						if(hix - lox > 1e-9)
						{
							ya = a.y + (x0 - a.x) / (b.x - a.x) * (b.y - a.y);
							yb = a.y + (x1 - a.x) / (b.x - a.x) * (b.y - a.y);
						}
						for(long iy = Cell(Math.Min(ya, yb) - margin); iy <= Cell(Math.Max(ya, yb) + margin); iy++)
						{
							long key = Key(ix, iy);
							List<int> list;
							if(!buckets.TryGetValue(key, out list)) buckets[key] = list = new List<int>();
							list.Add(n);
						}
					}
				}
			}

			private long Cell(double v) { return (long)Math.Floor(v / size); }
			private static long Key(long ix, long iy) { return (ix << 32) ^ (iy & 0xFFFFFFFFL); }

			public bool TooClose(Vector2D p)
			{
				List<int> list;
				if(!buckets.TryGetValue(Key(Cell(p.x), Cell(p.y)), out list)) return false;
				foreach(int n in list)
					if(lines[n].GetDistanceToLineSq(p, true) < marginsq - 1e-9) return true;
				return false;
			}
		}

		#endregion

		#region ================== Hash

		private static ulong Hash(int seed, long i, long j)
		{
			ulong state = (ulong)(uint)seed;
			state = Mix(state ^ (ulong)i * 0x9E3779B97F4A7C15UL);
			state = Mix(state ^ (ulong)j * 0xC2B2AE3D27D4EB4FUL);
			return state;
		}

		// splitmix64's finaliser
		private static ulong Mix(ulong z)
		{
			z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
			z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
			return z ^ (z >> 31);
		}

		private static ulong Next(ref ulong state)
		{
			state += 0x9E3779B97F4A7C15UL;
			return Mix(state);
		}

		private static double NextDouble(ref ulong state)
		{
			return (Next(ref state) >> 11) * (1.0 / 9007199254740992.0);
		}

		#endregion
	}
}
