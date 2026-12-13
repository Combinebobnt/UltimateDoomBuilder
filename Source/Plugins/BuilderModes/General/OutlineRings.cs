#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Geometry;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// Nested offset rings of a selection's boundary loops. Loops are walked with the selection on their left.
	public sealed class RingSet
	{
		// Rings[k - 1][loop] is ring k of that loop, null for a skipped loop. Holds every fitting ring plus the first failing one.
		public List<ExtrudeOffset>[] Rings;

		// Rings that fit, counted from the outline
		public int Fit;

		// Why ring Fit + 1 failed, null when all requested rings fit
		public ExtrudeProblem Problem;

		// Loops left out (an outset into an empty hole)
		public bool[] Skipped;
	}

	public static class OutlineRings
	{
		#region ================== Constants

		public const int MAX_RINGS = 32;

		// Rounding slack for the clearance test
		private const double CLEARANCE_SLACK = 0.75;

		// A ring vertex closer than this to other geometry, but not on it, leaves a sliver
		private const double SLIVER_DISTANCE = 1.0;
		private const double ON_LINE = 0.01;

		private const double EPSILON = 1e-6;

		#endregion

		#region ================== Segments

		private struct Seg
		{
			public Vector2D A, B;

			// Loop index and segment index within the loop; -1 for others
			public int Loop, Index;

			// For a ring bevel: the source vertex it rounds, else -1
			public int Bevel;

			// Segments in its ring
			public int Count;

			public double MinX { get { return Math.Min(A.x, B.x); } }
			public double MinY { get { return Math.Min(A.y, B.y); } }
			public double MaxX { get { return Math.Max(A.x, B.x); } }
			public double MaxY { get { return Math.Max(A.y, B.y); } }
		}

		// Segments sorted by left edge, for pruning pair tests by bounding box. A long segment is entered as
		// several pieces, each with its own box, so one long wall doesn't widen every query's scan.
		private sealed class SegIndex
		{
			private const double PIECE = 64.0;

			private readonly Seg[] segs;
			private readonly double[] minx, maxx, miny, maxy;
			private readonly double widest;

			public SegIndex(List<Seg> source)
			{
				List<Seg> entries = new List<Seg>();
				List<double[]> boxes = new List<double[]>();
				foreach(Seg s in source)
				{
					int pieces = Math.Max(1, (int)Math.Ceiling(Math.Abs(s.B.x - s.A.x) / PIECE));
					for(int p = 0; p < pieces; p++)
					{
						Vector2D a = s.A + (s.B - s.A) * ((double)p / pieces);
						Vector2D b = (p == pieces - 1 ? s.B : s.A + (s.B - s.A) * ((double)(p + 1) / pieces));
						entries.Add(s);
						boxes.Add(new[] { Math.Min(a.x, b.x), Math.Max(a.x, b.x), Math.Min(a.y, b.y), Math.Max(a.y, b.y) });
					}
				}

				int[] order = new int[entries.Count];
				minx = new double[entries.Count];
				for(int i = 0; i < order.Length; i++) { order[i] = i; minx[i] = boxes[i][0]; }
				Array.Sort(minx, order);
				segs = new Seg[order.Length];
				maxx = new double[order.Length];
				miny = new double[order.Length];
				maxy = new double[order.Length];
				for(int i = 0; i < order.Length; i++)
				{
					double[] box = boxes[order[i]];
					segs[i] = entries[order[i]];
					maxx[i] = box[1];
					miny[i] = box[2];
					maxy[i] = box[3];
					widest = Math.Max(widest, box[1] - box[0]);
				}
			}

			// Fills found with the segments whose box meets the box grown by margin (a long one may come more than once)
			public void Query(double x1, double y1, double x2, double y2, double margin, List<Seg> found)
			{
				found.Clear();
				x1 -= margin; y1 -= margin; x2 += margin; y2 += margin;
				for(int i = LowerBound(x1 - widest); i < segs.Length && minx[i] <= x2; i++)
				{
					if(maxx[i] < x1 || miny[i] > y2 || maxy[i] < y1) continue;
					found.Add(segs[i]);
				}
			}

			public void Query(Seg s, double margin, List<Seg> found)
			{
				Query(s.MinX, s.MinY, s.MaxX, s.MaxY, margin, found);
			}

			private int LowerBound(double x)
			{
				int lo = 0, hi = minx.Length;
				while(lo < hi)
				{
					int mid = (lo + hi) >> 1;
					if(minx[mid] < x) lo = mid + 1; else hi = mid;
				}
				return lo;
			}
		}

		private static List<Seg> SourceSegs(IList<IList<Vector2D>> loops)
		{
			List<Seg> result = new List<Seg>();
			for(int l = 0; l < loops.Count; l++)
			{
				IList<Vector2D> p = loops[l];
				for(int i = 0; i < p.Count; i++)
					result.Add(new Seg { A = p[i], B = p[(i + 1) % p.Count], Loop = l, Index = i, Bevel = -1 });
			}
			return result;
		}

		// A ring's segments in point order, each bevel tagged with its source vertex
		private static void AddRingSegs(List<Seg> into, ExtrudeOffset ring, int loop)
		{
			Dictionary<int, int> bevels = new Dictionary<int, int>();
			for(int v = 0; v < ring.Start.Length; v++)
				if(ring.End[v] != ring.Start[v]) bevels[ring.End[v]] = v;

			int n = ring.Points.Count;
			for(int i = 0; i < n; i++)
			{
				int bevel;
				if(!bevels.TryGetValue(i, out bevel) || ring.Start[bevel] != (i + 1) % n) bevel = -1;
				into.Add(new Seg { A = ring.Points[i], B = ring.Points[(i + 1) % n], Loop = loop, Index = i, Bevel = bevel, Count = n });
			}
		}

		#endregion

		#region ================== Building

		public static RingSet Build(IList<IList<Vector2D>> loops, bool[] voidhole, IList<Line2D> others, double distance, int rings, int decimals)
		{
			rings = Math.Max(1, Math.Min(rings, MAX_RINGS));
			RingSet set = new RingSet { Skipped = new bool[loops.Count] };
			for(int l = 0; l < loops.Count; l++) set.Skipped[l] = (distance < 0.0 && voidhole != null && voidhole[l] && SignedArea(loops[l]) < 0.0);

			List<List<ExtrudeOffset>> built = new List<List<ExtrudeOffset>>();
			set.Rings = built.ToArray();
			if(Math.Abs(distance) < EPSILON)
			{
				set.Problem = new ExtrudeProblem(ExtrudeProblemKind.ZeroDistance);
				return set;
			}

			SegIndex sourceindex = new SegIndex(SourceSegs(loops));
			List<Seg> othersegs = new List<Seg>();
			if(others != null)
				foreach(Line2D o in others) othersegs.Add(new Seg { A = o.v1, B = o.v2, Loop = -1, Index = -1, Bevel = -1 });
			SegIndex otherindex = new SegIndex(othersegs);
			List<Seg> found = new List<Seg>();

			SegIndex previousindex = null;
			for(int k = 1; k <= rings; k++)
			{
				double d = k * distance;
				List<ExtrudeOffset> ring = new List<ExtrudeOffset>();
				List<Seg> segs = new List<Seg>();
				ExtrudeProblem problem = null;
				for(int l = 0; l < loops.Count; l++)
				{
					if(set.Skipped[l])
					{
						ring.Add(null);
						continue;
					}

					ExtrudeOffset offset = ExtrudePath.Offset(loops[l], true, d, decimals);
					ring.Add(offset);
					if(problem == null) problem = CheckSegments(loops[l], offset);
					AddRingSegs(segs, offset, l);
				}
				built.Add(ring);

				// ExtrudePath.Validate's self and source tests, plus the cross-loop ones, through an index: its pair loops are O(n squared) per ring
				SegIndex index = new SegIndex(segs);
				if(problem == null) problem = CheckCollisions(segs, index, previousindex, found);
				if(problem == null) problem = CheckClearance(segs, sourceindex, loops, Math.Abs(d), found);
				if(problem == null) problem = CheckSlivers(segs, index, othersegs, otherindex, found);

				if(problem != null)
				{
					set.Problem = problem;
					break;
				}

				set.Fit = k;
				previousindex = index;
			}

			set.Rings = built.ToArray();
			return set;
		}

		// Offset segments that shrank to nothing or turned around (as ExtrudePath.Validate)
		private static ExtrudeProblem CheckSegments(IList<Vector2D> points, ExtrudeOffset offset)
		{
			int count = points.Count;
			for(int i = 0; i < count; i++)
			{
				int j = (i + 1) % count;
				Vector2D source = points[j] - points[i];
				Vector2D moved = offset.Points[offset.End[j]] - offset.Points[offset.Start[i]];
				if(moved.GetLength() < ExtrudePath.MIN_SEGMENT_LENGTH || Vector2D.DotProduct(moved, source) <= 0.0)
					return new ExtrudeProblem(ExtrudeProblemKind.Collapse);
			}
			return null;
		}

		// Ring k against itself, another loop's ring k, and ring k - 1 of any loop
		private static ExtrudeProblem CheckCollisions(List<Seg> segs, SegIndex index, SegIndex previousindex, List<Seg> found)
		{
			foreach(Seg s in segs)
			{
				index.Query(s, EPSILON, found);
				foreach(Seg o in found)
				{
					if(o.Loop == s.Loop)
					{
						// Neighbours share a point
						int gap = Math.Abs(o.Index - s.Index);
						if(gap <= 1 || gap == s.Count - 1) continue;
						if(SegmentsTouch(s.A, s.B, o.A, o.B)) return new ExtrudeProblem(ExtrudeProblemKind.SelfIntersection);
					}
					else if(SegmentsTouch(s.A, s.B, o.A, o.B)) return new ExtrudeProblem(ExtrudeProblemKind.RingsCollide);
				}

				if(previousindex == null) continue;
				previousindex.Query(s, EPSILON, found);
				foreach(Seg o in found)
					if(SegmentsTouch(s.A, s.B, o.A, o.B)) return new ExtrudeProblem(ExtrudeProblemKind.RingsCollide);
			}
			return null;
		}

		// Every ring segment keeps its distance from every source segment; touching its own loop is a crossing
		private static ExtrudeProblem CheckClearance(List<Seg> segs, SegIndex sourceindex, IList<IList<Vector2D>> loops, double d, List<Seg> found)
		{
			double min = d - CLEARANCE_SLACK;
			foreach(Seg s in segs)
			{
				int count = loops[s.Loop].Count;
				sourceindex.Query(s, Math.Max(min, EPSILON), found);
				foreach(Seg o in found)
				{
					// A bevel cuts the corner of the two source segments meeting at its vertex
					if(s.Bevel >= 0 && o.Loop == s.Loop && (o.Index == s.Bevel || o.Index == (s.Bevel - 1 + count) % count)) continue;
					if(!SegmentsCloser(s.A, s.B, o.A, o.B, min)) continue;
					bool crosses = (o.Loop == s.Loop && SegmentsTouch(s.A, s.B, o.A, o.B));
					return new ExtrudeProblem(crosses ? ExtrudeProblemKind.CrossesSource : ExtrudeProblemKind.Collapse);
				}
			}
			return null;
		}

		// Near misses with other geometry, which would leave slivers. Plain crossings are fine: Draw Lines splits them.
		private static ExtrudeProblem CheckSlivers(List<Seg> segs, SegIndex index, List<Seg> othersegs, SegIndex otherindex, List<Seg> found)
		{
			if(othersegs.Count == 0) return null;
			foreach(Seg s in segs)
			{
				otherindex.Query(s.A.x, s.A.y, s.A.x, s.A.y, SLIVER_DISTANCE, found);
				foreach(Seg o in found)
					if(Sliver(PointSegmentDistance(s.A, o.A, o.B))) return new ExtrudeProblem(ExtrudeProblemKind.TooClose);
			}
			foreach(Seg o in othersegs)
			{
				foreach(Vector2D p in new[] { o.A, o.B })
				{
					index.Query(p.x, p.y, p.x, p.y, SLIVER_DISTANCE, found);
					foreach(Seg s in found)
						if(Sliver(PointSegmentDistance(p, s.A, s.B))) return new ExtrudeProblem(ExtrudeProblemKind.TooClose);
				}
			}
			return null;
		}

		private static bool Sliver(double distance)
		{
			return distance >= ON_LINE && distance < SLIVER_DISTANCE;
		}

		#endregion

		#region ================== Levels

		// The level a point inside a sector takes: for an inset, how many ring regions hold it (0 to Fit); for an
		// outset, 0 inside the selection, else the first ring region holding it, -1 outside them all
		public static int LevelAt(Vector2D p, IList<IList<Vector2D>> loops, RingSet set, double distance)
		{
			if(distance > 0.0)
			{
				int level = 0;
				for(int k = 1; k <= set.Fit; k++)
					if(InRegion(p, loops, set, k)) level++;
				return level;
			}

			if(InRegion(p, loops, set, 0)) return 0;
			for(int k = 1; k <= set.Fit; k++)
				if(InRegion(p, loops, set, k)) return k;
			return -1;
		}

		// Even-odd over every loop's ring k (k 0 is the outline itself; a skipped loop always counts its outline)
		private static bool InRegion(Vector2D p, IList<IList<Vector2D>> loops, RingSet set, int k)
		{
			bool inside = false;
			for(int l = 0; l < loops.Count; l++)
			{
				IList<Vector2D> poly = (k == 0 || set.Skipped[l] ? loops[l] : set.Rings[k - 1][l].Points);
				if(PointInPolygon(p, poly)) inside = !inside;
			}
			return inside;
		}

		public static bool PointInPolygon(Vector2D p, IList<Vector2D> poly)
		{
			bool inside = false;
			for(int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
			{
				Vector2D a = poly[i], b = poly[j];
				if((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x)
					inside = !inside;
			}
			return inside;
		}

		public static double SignedArea(IList<Vector2D> poly)
		{
			double area = 0.0;
			for(int i = 0; i < poly.Count; i++)
			{
				Vector2D a = poly[i];
				Vector2D b = poly[(i + 1) % poly.Count];
				area += a.x * b.y - b.x * a.y;
			}
			return area * 0.5;
		}

		#endregion

		#region ================== Geometry

		public static double PointSegmentDistance(Vector2D p, Vector2D a, Vector2D b)
		{
			Vector2D ab = b - a;
			double len = ab.GetLengthSq();
			double t = (len < EPSILON ? 0.0 : Math.Max(0.0, Math.Min(1.0, Vector2D.DotProduct(p - a, ab) / len)));
			return Vector2D.Distance(p, a + ab * t);
		}

		// 0 when the segments touch, else the smallest endpoint-to-segment distance
		public static double SegmentDistance(Vector2D a1, Vector2D a2, Vector2D b1, Vector2D b2)
		{
			if(SegmentsTouch(a1, a2, b1, b2)) return 0.0;
			return Math.Min(Math.Min(PointSegmentDistance(a1, b1, b2), PointSegmentDistance(a2, b1, b2)),
							Math.Min(PointSegmentDistance(b1, a1, a2), PointSegmentDistance(b2, a1, a2)));
		}

		// SegmentDistance(a1, a2, b1, b2) < min, without square roots
		private static bool SegmentsCloser(Vector2D a1, Vector2D a2, Vector2D b1, Vector2D b2, double min)
		{
			if(min <= 0.0) return false;
			double minsq = min * min;
			if(PointSegmentDistanceSq(a1, b1, b2) < minsq || PointSegmentDistanceSq(a2, b1, b2) < minsq ||
			   PointSegmentDistanceSq(b1, a1, a2) < minsq || PointSegmentDistanceSq(b2, a1, a2) < minsq) return true;
			return SegmentsTouch(a1, a2, b1, b2);
		}

		private static double PointSegmentDistanceSq(Vector2D p, Vector2D a, Vector2D b)
		{
			double abx = b.x - a.x, aby = b.y - a.y;
			double px = p.x - a.x, py = p.y - a.y;
			double len = abx * abx + aby * aby;
			double t = (len < EPSILON ? 0.0 : (px * abx + py * aby) / len);
			if(t < 0.0) t = 0.0; else if(t > 1.0) t = 1.0;
			double dx = px - abx * t, dy = py - aby * t;
			return dx * dx + dy * dy;
		}

		// Closed-interval segment intersection, touching endpoints and collinear overlap included
		public static bool SegmentsTouch(Vector2D a1, Vector2D a2, Vector2D b1, Vector2D b2)
		{
			Vector2D r = a2 - a1;
			Vector2D s = b2 - b1;
			double div = r.x * s.y - r.y * s.x;
			Vector2D q = b1 - a1;
			if(Math.Abs(div) < EPSILON)
			{
				if(Math.Abs(q.x * r.y - q.y * r.x) > EPSILON * Math.Max(1.0, r.GetLength())) return false;
				double rr = r.GetLengthSq();
				if(rr < EPSILON) return Vector2D.DistanceSq(a1, b1) < EPSILON;
				double t0 = Vector2D.DotProduct(q, r) / rr;
				double t1 = Vector2D.DotProduct(b2 - a1, r) / rr;
				return Math.Max(Math.Min(t0, t1), 0.0) <= Math.Min(Math.Max(t0, t1), 1.0);
			}

			double t = (q.x * s.y - q.y * s.x) / div;
			double u = (q.x * r.y - q.y * r.x) / div;
			return t >= -EPSILON && t <= 1.0 + EPSILON && u >= -EPSILON && u <= 1.0 + EPSILON;
		}

		#endregion
	}
}
