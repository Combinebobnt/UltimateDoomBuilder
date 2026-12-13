#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Geometry;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public sealed class RoughenOptions
	{
		public double Segment;
		public double Displacement;
		public int Seed;
		public int Decimals;
	}

	// One selected line after roughening: the whole polyline, both ends included
	public sealed class RoughenLine
	{
		public List<Vector2D> Points;
		public int StartVertex;
		public int EndVertex;

		// The polyline is exactly the line as it is in the map, so its contacts were already there
		public bool Unchanged;
	}

	// An unselected line near the selection
	public sealed class RoughenOther
	{
		public Vector2D Start;
		public Vector2D End;
		public int StartVertex;
		public int EndVertex;
	}

	public sealed class RoughenProblem
	{
		// Index into the lines passed to Validate
		public readonly int Line;
		public readonly string Reason;

		public RoughenProblem(int line, string reason)
		{
			Line = line;
			Reason = reason;
		}
	}

	public static class RoughenPath
	{
		#region ================== Constants

		// No new segment gets shorter than this
		public const double MIN_SEGMENT_LENGTH = 4.0;

		// Above MapSet.STITCH_DISTANCE (0.005), so nothing validated gets merged on accept
		public const double NEAR_DISTANCE = 0.01;

		private const double EPSILON = 1e-9;
		private const ulong CORNER_SALT = 0xC0A4E5ul;

		#endregion

		#region ================== Points

		// Number of new points on a line of this length
		public static int PointCount(double length, double segment)
		{
			if(segment <= 0 || length < 2 * MIN_SEGMENT_LENGTH) return 0;
			int n = (int)Math.Floor(length / segment + 0.5) - 1;
			int cap = (int)Math.Floor(length / MIN_SEGMENT_LENGTH) - 1;
			return Math.Max(0, Math.Min(n, cap));
		}

		public static List<Vector2D> Points(Vector2D start, Vector2D end, int side, RoughenOptions o)
		{
			return Points(start, end, start, end, side, o);
		}

		// The polyline from start to end. keystart and keyend are the line's original ends, which seed it,
		// so moving a corner doesn't reshuffle the line. side: +1 left of start->end, -1 right, 0 both.
		public static List<Vector2D> Points(Vector2D start, Vector2D end, Vector2D keystart, Vector2D keyend, int side, RoughenOptions o)
		{
			// Work in a canonical direction, so the shape doesn't depend on which way the line points
			bool swap = !InOrder(keystart, keyend);
			if(swap)
			{
				Vector2D t = start; start = end; end = t;
				t = keystart; keystart = keyend; keyend = t;
				side = -side;
			}

			List<Vector2D> result = new List<Vector2D> { start };
			Vector2D d = end - start;
			double length = d.GetLength();
			int count = PointCount(length, o.Segment);
			if(count > 0)
			{
				Vector2D dir = d / length;
				Vector2D left = new Vector2D(-dir.y, dir.x);
				Rng rng = new Rng(Hash(Hash(Hash(Hash(Hash((ulong)o.Seed, keystart.x), keystart.y), keyend.x), keyend.y), 0ul));
				for(int i = 1; i <= count; i++)
				{
					double t = length * i / (count + 1);
					double r = Draw(rng, side);
					double taper = (o.Displacement > 0 ? Math.Min(1.0, Math.Min(t, length - t) / o.Displacement) : 0.0);
					Vector2D p = Round(start + dir * t + left * (r * o.Displacement * taper), o.Decimals);
					if(Same(p, result[result.Count - 1]) || Same(p, end)) continue;
					result.Add(p);
				}
			}
			result.Add(end);

			if(swap) result.Reverse();
			return result;
		}

		// Where a corner between two roughened lines moves, walking prev -> corner -> next. side as in Points.
		public static Vector2D Corner(Vector2D prev, Vector2D corner, Vector2D next, int side, RoughenOptions o)
		{
			if(!InOrder(prev, next))
			{
				Vector2D t = prev; prev = next; next = t;
				side = -side;
			}

			Vector2D d1 = corner - prev;
			Vector2D d2 = next - corner;
			if(d1.GetLengthSq() < EPSILON || d2.GetLengthSq() < EPSILON) return corner;
			Vector2D n1 = d1.GetNormal();
			Vector2D n2 = d2.GetNormal();
			Vector2D sum = new Vector2D(-n1.y, n1.x) + new Vector2D(-n2.y, n2.x);
			if(sum.GetLength() < 1e-6) return corner;

			Rng rng = new Rng(Hash(Hash(Hash((ulong)o.Seed, corner.x), corner.y), CORNER_SALT));
			double r = Draw(rng, side);
			return Round(corner + sum.GetNormal() * (r * o.Displacement), o.Decimals);
		}

		private static double Draw(Rng rng, int side)
		{
			double u = rng.NextDouble();
			if(side > 0) return u;
			if(side < 0) return -u;
			return 2.0 * u - 1.0;
		}

		private static bool InOrder(Vector2D a, Vector2D b)
		{
			return (a.x < b.x || (a.x == b.x && a.y <= b.y));
		}

		private static bool Same(Vector2D a, Vector2D b)
		{
			return Vector2D.DistanceSq(a, b) < EPSILON;
		}

		private static Vector2D Round(Vector2D p, int decimals)
		{
			return new Vector2D(Math.Round(p.x, decimals), Math.Round(p.y, decimals));
		}

		#endregion

		#region ================== Validation

		// The first crossing or touching the roughened lines would make, null when there is none. Points
		// closer than NEAR_DISTANCE to a line count as touching: stitching on accept would merge them.
		public static RoughenProblem Validate(IList<RoughenLine> lines, IList<RoughenOther> others)
		{
			for(int a = 0; a < lines.Count; a++)
			{
				List<Vector2D> p = lines[a].Points;
				for(int i = 0; i < p.Count - 1; i++)
				{
					for(int j = i + 2; j < p.Count - 1; j++)
					{
						if(SegmentsMeet(p[i], p[i + 1], p[j], p[j + 1], false, false, false, false))
							return new RoughenProblem(a, "a roughened line crosses itself");
					}
				}
			}

			Box[] boxes = new Box[lines.Count];
			for(int a = 0; a < lines.Count; a++) boxes[a] = new Box(lines[a].Points);

			for(int a = 0; a < lines.Count; a++)
			{
				for(int b = a + 1; b < lines.Count; b++)
				{
					if(lines[a].Unchanged && lines[b].Unchanged) continue;
					if(!boxes[a].Overlaps(boxes[b])) continue;
					if(Contact(lines[a].Points, lines[a].StartVertex, lines[a].EndVertex, lines[b].Points, lines[b].StartVertex, lines[b].EndVertex))
						return new RoughenProblem(lines[a].Unchanged ? b : a, "the roughened lines run into each other");
				}
			}

			for(int a = 0; a < lines.Count; a++)
			{
				if(lines[a].Unchanged) continue;
				foreach(RoughenOther o in others)
				{
					List<Vector2D> other = new List<Vector2D> { o.Start, o.End };
					if(!boxes[a].Overlaps(new Box(other))) continue;
					if(Contact(lines[a].Points, lines[a].StartVertex, lines[a].EndVertex, other, o.StartVertex, o.EndVertex))
						return new RoughenProblem(a, "a roughened line runs into another line");
				}
			}

			return null;
		}

		// Whether two polylines meet anywhere except where their end segments share a map vertex
		private static bool Contact(List<Vector2D> a, int astart, int aend, List<Vector2D> b, int bstart, int bend)
		{
			int la = a.Count - 1;
			int lb = b.Count - 1;
			for(int i = 0; i < la; i++)
			{
				for(int j = 0; j < lb; j++)
				{
					// Which of the two segments' endpoints sit on a vertex both lines share
					bool a1 = false, a2 = false, b1 = false, b2 = false;
					if(i == 0 && astart >= 0)
					{
						if(j == 0 && astart == bstart) a1 = b1 = true;
						if(j == lb - 1 && astart == bend) a1 = b2 = true;
					}
					if(i == la - 1 && aend >= 0)
					{
						if(j == 0 && aend == bstart) a2 = b1 = true;
						if(j == lb - 1 && aend == bend) a2 = b2 = true;
					}
					if(SegmentsMeet(a[i], a[i + 1], b[j], b[j + 1], a1, a2, b1, b2)) return true;
				}
			}
			return false;
		}

		// Crossing, touching, or an endpoint within NEAR_DISTANCE of the other segment. The flagged
		// endpoints are shared vertices, where contact is allowed.
		private static bool SegmentsMeet(Vector2D a1, Vector2D a2, Vector2D b1, Vector2D b2, bool shareda1, bool shareda2, bool sharedb1, bool sharedb2)
		{
			if(ExtrudePath.SegmentsCross(a1, a2, b1, b2, shareda1, shareda2)) return true;
			if(!shareda1 && Near(a1, b1, b2)) return true;
			if(!shareda2 && Near(a2, b1, b2)) return true;
			if(!sharedb1 && Near(b1, a1, a2)) return true;
			if(!sharedb2 && Near(b2, a1, a2)) return true;
			return false;
		}

		private static bool Near(Vector2D p, Vector2D s1, Vector2D s2)
		{
			Vector2D d = s2 - s1;
			double ll = d.GetLengthSq();
			double u = (ll < EPSILON ? 0.0 : Math.Max(0.0, Math.Min(1.0, Vector2D.DotProduct(p - s1, d) / ll)));
			return Vector2D.DistanceSq(p, s1 + d * u) < NEAR_DISTANCE * NEAR_DISTANCE;
		}

		private struct Box
		{
			private readonly double left, top, right, bottom;

			public Box(List<Vector2D> points)
			{
				left = top = double.MaxValue;
				right = bottom = double.MinValue;
				foreach(Vector2D p in points)
				{
					left = Math.Min(left, p.x);
					right = Math.Max(right, p.x);
					top = Math.Min(top, p.y);
					bottom = Math.Max(bottom, p.y);
				}
			}

			public bool Overlaps(Box o)
			{
				return !(o.left > right + NEAR_DISTANCE || o.right < left - NEAR_DISTANCE || o.top > bottom + NEAR_DISTANCE || o.bottom < top - NEAR_DISTANCE);
			}
		}

		#endregion

		#region ================== Texture offsets

		// Back-side X offset correction per piece of a split polyline (0 for the last). Split already
		// added the truncated straight distance from the piece's end to the line's end; the path is longer.
		public static int[] BackOffsetDeltas(IList<Vector2D> polyline)
		{
			int m = polyline.Count - 1;
			if(m < 1) return new int[0];
			int[] deltas = new int[m];
			Vector2D end = polyline[m];
			double path = 0.0;
			for(int k = m - 1; k >= 0; k--)
			{
				deltas[k] = (k == m - 1 ? 0 : (int)path - (int)Vector2D.Distance(polyline[k + 1], end));
				path += Vector2D.Distance(polyline[k], polyline[k + 1]);
			}
			return deltas;
		}

		#endregion

		#region ================== Random

		// splitmix64, so a seed gives the same shape on every runtime
		private sealed class Rng
		{
			private ulong state;

			public Rng(ulong seed) { state = seed; }

			public double NextDouble()
			{
				unchecked { state += 0x9E3779B97F4A7C15ul; }
				return (Mix(state) >> 11) * (1.0 / 9007199254740992.0);
			}
		}

		private static ulong Mix(ulong z)
		{
			unchecked
			{
				z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9ul;
				z = (z ^ (z >> 27)) * 0x94D049BB133111EBul;
				return z ^ (z >> 31);
			}
		}

		private static ulong Hash(ulong h, double v)
		{
			// Adding 0.0 turns -0 into +0
			return Hash(h, (ulong)BitConverter.DoubleToInt64Bits(v + 0.0));
		}

		private static ulong Hash(ulong h, ulong v)
		{
			unchecked { return Mix(h ^ Mix(v + 0x9E3779B97F4A7C15ul)); }
		}

		#endregion
	}
}
