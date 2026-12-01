#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.VisualModes
{
	// What the occlusion flood needs to know about a map, by sector and sidedef index
	internal interface IOcclusionTopology
	{
		int SectorCount { get; }
		int SideCount { get; }
		void GetSides(int sector, List<int> sides);
		void GetSide(int side, out Vector2D start, out Vector2D end, out bool isfront, out int othersector);

		// Flat floor and ceiling heights of a sector whose drawn shell is closed, false when it isn't
		bool GetSealedPlanes(int sector, out double floor, out double ceiling);
	}

	// One sidedef of a sector, as the seal test reads it
	internal struct SealSide
	{
		public int V1, V2;
		public Vector2D P1, P2;
		public bool IsFront;
		public bool SameSector;
	}

	// A set of directions seen from the camera, as disjoint sorted intervals of pseudo-angles in [0, 4]
	internal sealed class AngleSet
	{
		public const double FULL = 4.0;

		private List<double> v = new List<double>(16);
		private List<double> scratch = new List<double>(16);

		public int Count { get { return v.Count / 2; } }
		public bool IsEmpty { get { return v.Count == 0; } }
		public double Lo(int i) { return v[i * 2]; }
		public double Hi(int i) { return v[i * 2 + 1]; }

		public void Clear() { v.Clear(); }
		public void SetFull() { v.Clear(); v.Add(0.0); v.Add(FULL); }

		public void CopyFrom(AngleSet o)
		{
			v.Clear();
			v.AddRange(o.v);
		}

		// Unions in [lo, hi], which must not wrap
		public void Add(double lo, double hi)
		{
			if(!(hi > lo)) return;
			scratch.Clear();
			bool placed = false;
			for(int i = 0; i < v.Count; i += 2)
			{
				double a = v[i], b = v[i + 1];
				if(b < lo) { scratch.Add(a); scratch.Add(b); }
				else if(a > hi)
				{
					if(!placed) { scratch.Add(lo); scratch.Add(hi); placed = true; }
					scratch.Add(a); scratch.Add(b);
				}
				else { lo = Math.Min(lo, a); hi = Math.Max(hi, b); }
			}
			if(!placed) { scratch.Add(lo); scratch.Add(hi); }
			Swap();
		}

		// Unions in the arc going counterclockwise from lo through len (len >= 4 is the full circle)
		public void AddArc(double lo, double len)
		{
			if(len >= FULL) { SetFull(); return; }
			double hi = lo + len;
			if(hi <= FULL) Add(lo, hi);
			else { Add(lo, FULL); Add(0.0, hi - FULL); }
		}

		public void UnionWith(AngleSet o)
		{
			for(int i = 0; i < o.v.Count; i += 2) Add(o.v[i], o.v[i + 1]);
		}

		// Becomes src within the arc from lo through len
		public void SetIntersection(AngleSet src, double lo, double len)
		{
			v.Clear();
			if(len >= FULL) { v.AddRange(src.v); return; }
			double hi = lo + len;
			if(hi <= FULL) IntersectRange(src, lo, hi);
			else { IntersectRange(src, lo, FULL); IntersectRange(src, 0.0, hi - FULL); }
		}

		private void IntersectRange(AngleSet src, double c0, double c1)
		{
			for(int i = 0; i < src.v.Count; i += 2)
			{
				double lo = Math.Max(src.v[i], c0), hi = Math.Min(src.v[i + 1], c1);
				if(hi > lo) Add(lo, hi);
			}
		}

		public void Subtract(AngleSet o)
		{
			if(o.v.Count == 0 || v.Count == 0) return;
			scratch.Clear();
			for(int i = 0; i < v.Count; i += 2)
			{
				double cur = v[i], b = v[i + 1];
				for(int j = 0; j < o.v.Count && cur < b; j += 2)
				{
					double c = o.v[j], d = o.v[j + 1];
					if(d <= cur) continue;
					if(c >= b) break;
					if(c > cur) { scratch.Add(cur); scratch.Add(c); }
					cur = Math.Max(cur, d);
				}
				if(cur < b) { scratch.Add(cur); scratch.Add(b); }
			}
			Swap();
		}

		// True when any of the set lies within the arc, touching included
		public bool TouchesArc(double lo, double len)
		{
			if(v.Count == 0) return false;
			if(len >= FULL) return true;
			double hi = lo + len;
			if(hi <= FULL) return TouchesRange(lo, hi);
			return TouchesRange(lo, FULL) || TouchesRange(0.0, hi - FULL);
		}

		private bool TouchesRange(double c0, double c1)
		{
			for(int i = 0; i < v.Count; i += 2)
				if(Math.Min(v[i + 1], c1) >= Math.Max(v[i], c0)) return true;
			return false;
		}

		// Becomes the smallest arc holding the whole set: the circle minus its largest gap
		public void HullCircular()
		{
			int n = v.Count / 2;
			if(n <= 1) return;
			double bestgap = v[0] + FULL - v[v.Count - 1];
			int best = -1;
			for(int i = 0; i < n - 1; i++)
			{
				double gap = v[i * 2 + 2] - v[i * 2 + 1];
				if(gap > bestgap) { bestgap = gap; best = i; }
			}
			double lo, hi;
			if(best < 0) { lo = v[0]; hi = v[v.Count - 1]; v.Clear(); Add(lo, hi); }
			else
			{
				lo = v[best * 2 + 2]; hi = v[best * 2 + 1];
				v.Clear(); Add(0.0, hi); Add(lo, FULL);
			}
		}

		private void Swap()
		{
			List<double> t = v;
			v = scratch;
			scratch = t;
		}
	}

	// Visual mode occlusion: a flood from the camera's sector through open lines, marking the facing sides and sectors a ray
	// can reach. Unsealed sectors and sides near the camera put their window in an unoccluded set instead.
	internal sealed class VisualOcclusion
	{
		#region ================== Constants

		public const int INTERVAL_CAP = 8;
		public const double MIN_NEAR_RANGE = 4.0;

		#endregion

		#region ================== Variables

		private int frame;
		private IOcclusionTopology topo;
		private Vector2D cam;
		private double nearrange;
		private bool active;

		private int[] reachedstamp = new int[0];
		private int[] pendingstamp = new int[0];
		private int[] sealstamp = new int[0];
		private bool[] sealvalue = new bool[0];
		private double[] floorz = new double[0];
		private double[] ceilz = new double[0];
		private AngleSet[] covered = new AngleSet[0];
		private AngleSet[] pending = new AngleSet[0];
		private int[] sidestamp = new int[0];

		private readonly AngleSet unoccluded = new AngleSet();
		private readonly AngleSet window = new AngleSet();
		private readonly AngleSet part = new AngleSet();
		private readonly Queue<int> queue = new Queue<int>();
		private readonly List<int> sides = new List<int>(64);
		private readonly Vector2D[] segment = new Vector2D[2];
		private readonly Vector2D[] boxcorners = new Vector2D[4];

		#endregion

		#region ================== Properties

		public bool Active { get { return active; } }
		public bool Tripped { get; private set; }
		public int SectorVisits { get; private set; }
		public int SideVisits { get; private set; }
		public int ReachedSectors { get; private set; }
		internal AngleSet Unoccluded { get { return unoccluded; } }

		// The breaker: more sector visits than this many per reached sector, plus the base, switches occlusion off
		internal int VisitsPerSector { get; set; } = 4;
		internal int VisitsBase { get; set; } = 64;
		internal int SideVisitsPerSide { get; set; } = 4;

		#endregion

		#region ================== Flood

		// Runs the flood for one frame. viewhull is the 2D shadow of what is rendered (null for all directions), nearrange
		// the distance within which a wall may be clipped by the near plane. False when occlusion is off for the frame.
		public bool Run(IOcclusionTopology topology, int camsector, Vector2D campos, double camz, IList<Vector2D> viewhull, double nearrange)
		{
			frame++;
			topo = topology;
			cam = campos;
			this.nearrange = Math.Max(MIN_NEAR_RANGE, nearrange);
			active = false;
			Tripped = false;
			SectorVisits = 0;
			SideVisits = 0;
			ReachedSectors = 0;
			unoccluded.Clear();
			queue.Clear();
			Grow(topo.SectorCount, topo.SideCount);

			// Walls hide nothing from a camera outside the closed shell
			if(camsector < 0 || camsector >= topo.SectorCount || !IsSealed(camsector)) return false;
			if(!(camz > floorz[camsector] + this.nearrange && camz < ceilz[camsector] - this.nearrange)) return false;

			AngleSet start = Pending(camsector);
			start.Clear();
			double lo, len;
			if(viewhull == null || !WindowOfHull(campos, viewhull, this.nearrange, out lo, out len)) start.SetFull();
			else start.AddArc(lo, len);
			pendingstamp[camsector] = frame;
			queue.Enqueue(camsector);

			int sidebudget = SideVisitsPerSide * topo.SideCount;
			while(queue.Count > 0)
			{
				int s = queue.Dequeue();
				pendingstamp[s] = 0;
				window.CopyFrom(pending[s]);
				if(window.Count > INTERVAL_CAP) window.HullCircular();

				AngleSet cov = Covered(s);
				window.Subtract(cov);
				if(window.IsEmpty) continue;
				cov.UnionWith(window);

				SectorVisits++;
				if(SectorVisits > VisitsPerSector * ReachedSectors + VisitsBase) { Tripped = true; return false; }

				bool sealedhere = IsSealed(s);
				if(!sealedhere) unoccluded.UnionWith(window);

				topo.GetSides(s, sides);
				foreach(int side in sides)
				{
					Vector2D a, b;
					bool isfront;
					int other;
					topo.GetSide(side, out a, out b, out isfront, out other);
					if(!IsFacing(a, b, isfront)) continue;

					SideArc(a, b, out lo, out len);
					part.SetIntersection(window, lo, len);
					if(part.IsEmpty) continue;

					sidestamp[side] = frame;
					if(++SideVisits > sidebudget) { Tripped = true; return false; }
					if(Line2D.GetDistanceToLineSq(a, b, cam, true) < this.nearrange * this.nearrange) unoccluded.UnionWith(part);

					if(other < 0 || other == s || other >= topo.SectorCount) continue;
					if(sealedhere && IsSealed(other) && Math.Min(ceilz[s], ceilz[other]) <= Math.Max(floorz[s], floorz[other])) continue;

					AngleSet next = Pending(other);
					if(pendingstamp[other] != frame)
					{
						next.Clear();
						pendingstamp[other] = frame;
						queue.Enqueue(other);
					}
					next.UnionWith(part);
				}
			}

			active = true;
			return true;
		}

		// Facing as DoCulling decides it, and both sides of a line the camera is on
		private bool IsFacing(Vector2D a, Vector2D b, bool isfront)
		{
			double side = (cam.y - a.y) * (b.x - a.x) - (cam.x - a.x) * (b.y - a.y);
			if(isfront ? side < 0 : side >= 0) return true;
			double len = Vector2D.Distance(a, b);
			return Math.Abs(side) <= Slack(a, b) * len;
		}

		#endregion

		#region ================== Results

		public bool IsSideVisible(int side) { return side >= 0 && side < sidestamp.Length && sidestamp[side] == frame; }
		public bool IsSectorReached(int sector) { return sector >= 0 && sector < reachedstamp.Length && reachedstamp[sector] == frame; }

		// Whether a sector's shell is closed, asked once per frame
		public bool IsSealed(int sector)
		{
			if(sector < 0 || sector >= sealstamp.Length) return false;
			if(sealstamp[sector] != frame)
			{
				double f, c;
				sealvalue[sector] = topo.GetSealedPlanes(sector, out f, out c);
				floorz[sector] = f;
				ceilz[sector] = c;
				sealstamp[sector] = frame;
			}
			return sealvalue[sector];
		}

		public bool SegmentTouchesUnoccluded(Vector2D a, Vector2D b)
		{
			if(unoccluded.IsEmpty) return false;
			double lo, len;
			SideArc(a, b, out lo, out len);
			return unoccluded.TouchesArc(lo, len);
		}

		public bool BoxTouchesUnoccluded(RectangleF box)
		{
			if(unoccluded.IsEmpty) return false;
			Vector2D[] corners = boxcorners;
			corners[0] = new Vector2D(box.Left, box.Top);
			corners[1] = new Vector2D(box.Right, box.Top);
			corners[2] = new Vector2D(box.Right, box.Bottom);
			corners[3] = new Vector2D(box.Left, box.Bottom);
			double slack = Slack(corners[0], corners[2]);
			if(cam.x >= box.Left - slack && cam.x <= box.Right + slack && cam.y >= box.Top - slack && cam.y <= box.Bottom + slack) return true;
			double lo, len;
			ArcOfPoints(cam, corners, new Vector2D(box.Left + box.Width * 0.5, box.Top + box.Height * 0.5), nearrange, out lo, out len);
			return unoccluded.TouchesArc(lo, len);
		}

		#endregion

		#region ================== Angles

		// Monotonic in the true angle counterclockwise from +x, in [0, 4), and needs no trig
		internal static double PseudoAngle(double dx, double dy)
		{
			double sum = Math.Abs(dx) + Math.Abs(dy);
			if(sum == 0) return 0;
			double p = dy / sum;
			if(dx < 0) p = 2 - p;
			else if(dy < 0) p = 4 + p;
			return p >= 4 ? p - 4 : p;
		}

		// Float rounding on the way to the GPU, plus a hundredth of a unit, at this position
		private static double Slack(Vector2D a, Vector2D b)
		{
			double scale = Math.Max(Math.Max(Math.Max(Math.Abs(a.x), Math.Abs(a.y)), Math.Max(Math.Abs(b.x), Math.Abs(b.y))), 1.0);
			return 1e-6 * scale + 0.01;
		}

		// The arc a segment covers from the camera, widened for rounding; the full circle when the camera is on it
		private void SideArc(Vector2D a, Vector2D b, out double lo, out double len)
		{
			double slack = Slack(a, b);
			if(Line2D.GetDistanceToLineSq(a, b, cam, true) <= slack * slack) { lo = 0; len = AngleSet.FULL; return; }
			segment[0] = a;
			segment[1] = b;
			ArcOfPoints(cam, segment, (a + b) * 0.5, nearrange, out lo, out len);
		}

		// The arc a set of points covers from the camera, given a point whose direction lies inside it; it must span under
		// 180 degrees. Widened by each point's rounding slack over its distance, which in pseudo-angle units is at least as wide.
		internal static void ArcOfPoints(Vector2D cam, IList<Vector2D> points, Vector2D inner, double nearrange, out double lo, out double len)
		{
			double refangle = PseudoAngle(inner.x - cam.x, inner.y - cam.y);
			double min = 0, max = 0, widen = 0;
			foreach(Vector2D p in points)
			{
				double d = PseudoAngle(p.x - cam.x, p.y - cam.y) - refangle;
				if(d > 2) d -= 4;
				else if(d <= -2) d += 4;
				min = Math.Min(min, d);
				max = Math.Max(max, d);
				double slack = 1e-6 * Math.Max(Math.Max(Math.Abs(p.x), Math.Abs(p.y)), 1.0) + 0.01;
				widen = Math.Max(widen, slack / Math.Max(Vector2D.Distance(p, cam), nearrange));
			}
			len = max - min + 2 * widen;
			if(len >= 2) { lo = 0; len = AngleSet.FULL; return; }
			lo = refangle + min - widen;
			while(lo < 0) lo += 4;
			while(lo >= 4) lo -= 4;
		}

		// The directions of a convex view shadow (counterclockwise hull), false when the camera is inside it
		internal static bool WindowOfHull(Vector2D cam, IList<Vector2D> hull, double nearrange, out double lo, out double len)
		{
			lo = 0; len = AngleSet.FULL;
			if(hull.Count < 3) return false;
			Vector2D center = new Vector2D();
			bool inside = true;
			for(int i = 0; i < hull.Count; i++)
			{
				Vector2D a = hull[i], b = hull[(i + 1) % hull.Count];
				center += a;
				double slack = Slack(a, b) * Vector2D.Distance(a, b);
				if(Line2D.GetSideOfLine(a, b, cam) < -slack) inside = false;
			}
			if(inside) return false;
			ArcOfPoints(cam, hull, center * (1.0 / hull.Count), nearrange, out lo, out len);
			return len < AngleSet.FULL;
		}

		#endregion

		#region ================== Storage

		private void Grow(int sectors, int sidecount)
		{
			if(reachedstamp.Length < sectors)
			{
				int n = Math.Max(sectors, reachedstamp.Length * 2);
				Array.Resize(ref reachedstamp, n);
				Array.Resize(ref pendingstamp, n);
				Array.Resize(ref sealstamp, n);
				Array.Resize(ref sealvalue, n);
				Array.Resize(ref floorz, n);
				Array.Resize(ref ceilz, n);
				Array.Resize(ref covered, n);
				Array.Resize(ref pending, n);
			}
			if(sidestamp.Length < sidecount) Array.Resize(ref sidestamp, Math.Max(sidecount, sidestamp.Length * 2));
		}

		private AngleSet Pending(int s)
		{
			if(pending[s] == null) pending[s] = new AngleSet();
			return pending[s];
		}

		// The directions a sector was already entered with this frame; the first call marks it reached
		private AngleSet Covered(int s)
		{
			if(covered[s] == null) covered[s] = new AngleSet();
			if(reachedstamp[s] != frame)
			{
				covered[s].Clear();
				reachedstamp[s] = frame;
				ReachedSectors++;
			}
			return covered[s];
		}

		#endregion

		#region ================== Seal test

		// Topology half of the seal: sidedefs oriented with the sector on their right balance at every vertex and enclose
		// its triangulated area clockwise, and no line not naming it (foreignlines, start/end pairs) lies inside or crosses it
		internal static bool IsTopologySealed(IList<SealSide> sides, double trianglearea, IList<Vector2D> foreignlines, Dictionary<int, int> degree)
		{
			degree.Clear();
			double area2 = 0;
			int edges = 0;
			foreach(SealSide s in sides)
			{
				if(s.SameSector) continue;
				int from = s.IsFront ? s.V1 : s.V2, to = s.IsFront ? s.V2 : s.V1;
				Vector2D pf = s.IsFront ? s.P1 : s.P2, pt = s.IsFront ? s.P2 : s.P1;
				int d;
				degree.TryGetValue(from, out d); degree[from] = d + 1;
				degree.TryGetValue(to, out d); degree[to] = d - 1;
				area2 += pf.x * pt.y - pt.x * pf.y;
				edges++;
			}
			if(edges < 3) return false;
			foreach(int d in degree.Values) if(d != 0) return false;

			// Clockwise, so negative, and the same size as the triangles
			double area = -area2 * 0.5;
			if(area <= 1.0) return false;
			if(Math.Abs(area - trianglearea) > area * 1e-3 + 1.0) return false;

			if(foreignlines.Count < 2) return true;

			// Sides bucketed into y bands: a proper crossing or a parity flip of the ray at m.y needs a side whose y range
			// reaches the foreign line's, so each foreign line only meets the sides of the bands it spans
			double ymin = double.MaxValue, ymax = double.MinValue;
			foreach(SealSide s in sides)
			{
				if(s.SameSector) continue;
				ymin = Math.Min(ymin, Math.Min(s.P1.y, s.P2.y));
				ymax = Math.Max(ymax, Math.Max(s.P1.y, s.P2.y));
			}
			int bands = Math.Max(1, (int)Math.Sqrt(edges));
			double bandheight = (ymax - ymin) / bands;
			if(!(bandheight > 0)) { bands = 1; bandheight = 1; }
			List<int>[] bandsides = new List<int>[bands];
			for(int k = 0; k < bands; k++) bandsides[k] = new List<int>();
			for(int j = 0; j < sides.Count; j++)
			{
				if(sides[j].SameSector) continue;
				int lo = Band(Math.Min(sides[j].P1.y, sides[j].P2.y), ymin, bandheight, bands);
				int hi = Band(Math.Max(sides[j].P1.y, sides[j].P2.y), ymin, bandheight, bands);
				for(int k = lo; k <= hi; k++) bandsides[k].Add(j);
			}
			int[] tested = new int[sides.Count];

			for(int i = 0; i + 1 < foreignlines.Count; i += 2)
			{
				Vector2D p = foreignlines[i], q = foreignlines[i + 1], m = (p + q) * 0.5;
				if(Math.Max(p.y, q.y) < ymin || Math.Min(p.y, q.y) > ymax) continue;
				int stamp = i / 2 + 1;
				int lo = Band(Math.Min(p.y, q.y), ymin, bandheight, bands), hi = Band(Math.Max(p.y, q.y), ymin, bandheight, bands);
				for(int k = lo; k <= hi; k++)
				{
					foreach(int j in bandsides[k])
					{
						if(tested[j] == stamp) continue;
						tested[j] = stamp;
						if(CrossesProperly(sides[j].P1, sides[j].P2, p, q)) return false;
					}
				}

				bool inside = false;
				foreach(int j in bandsides[Band(m.y, ymin, bandheight, bands)])
				{
					Vector2D a = sides[j].P1, b = sides[j].P2;
					if((a.y > m.y) != (b.y > m.y) && m.x < a.x + (m.y - a.y) * (b.x - a.x) / (b.y - a.y)) inside = !inside;
				}
				if(inside) return false;
			}
			return true;
		}

		private static int Band(double y, double ymin, double bandheight, int bands)
		{
			double k = Math.Floor((y - ymin) / bandheight);
			return k >= bands ? bands - 1 : (k > 0 ? (int)k : 0);
		}

		// Segments crossing at a point interior to both; touching at an end doesn't count
		private static bool CrossesProperly(Vector2D a, Vector2D b, Vector2D p, Vector2D q)
		{
			double o1 = Line2D.GetSideOfLine(a, b, p), o2 = Line2D.GetSideOfLine(a, b, q);
			double o3 = Line2D.GetSideOfLine(p, q, a), o4 = Line2D.GetSideOfLine(p, q, b);
			return ((o1 < 0 && o2 > 0) || (o1 > 0 && o2 < 0)) && ((o3 < 0 && o4 > 0) || (o3 > 0 && o4 < 0));
		}

		#endregion
	}

	// The flood's view of the live map; the seal test's topology half is cached per sector until Invalidate
	internal sealed class MapOcclusionTopology : IOcclusionTopology
	{
		internal delegate bool SectorPlanesQuery(Sector s, out double floor, out double ceiling);

		private struct SealEntry
		{
			public bool Sealed;
			public int SideCount;
		}

		private readonly SectorPlanesQuery planes;
		private readonly Dictionary<Sector, SealEntry> sealcache = new Dictionary<Sector, SealEntry>();
		private readonly List<SealSide> sealsides = new List<SealSide>();
		private readonly List<Vector2D> foreign = new List<Vector2D>();
		private readonly HashSet<Linedef> seen = new HashSet<Linedef>();
		private readonly Dictionary<int, int> degree = new Dictionary<int, int>();
		private MapSet map;
		private VisualBlockMap blockmap;

		public MapOcclusionTopology(SectorPlanesQuery planes)
		{
			this.planes = planes;
		}

		public int SectorCount { get { return map.Sectors.Count; } }
		public int SideCount { get { return map.Sidedefs.Count; } }

		public void Begin(MapSet map, VisualBlockMap blockmap)
		{
			if(this.map != map) sealcache.Clear();
			this.map = map;
			this.blockmap = blockmap;
		}

		public void Invalidate() { sealcache.Clear(); }

		public void GetSides(int sector, List<int> sides)
		{
			sides.Clear();
			ICollection<Sidedef> all = map.GetSectorByIndex(sector).Sidedefs;
			LinkedList<Sidedef> list = all as LinkedList<Sidedef>;
			if(list == null) { foreach(Sidedef sd in all) sides.Add(sd.Index); return; }

			// Walked by node, since foreach over the interface boxes an enumerator every call
			for(LinkedListNode<Sidedef> n = list.First; n != null; n = n.Next) sides.Add(n.Value.Index);
		}

		public void GetSide(int side, out Vector2D start, out Vector2D end, out bool isfront, out int othersector)
		{
			Sidedef sd = map.GetSidedefByIndex(side);
			start = sd.Line.Start.Position;
			end = sd.Line.End.Position;
			isfront = sd.IsFront;
			Sidedef other = sd.Other;
			othersector = (other != null && other.Sector != null) ? other.Sector.Index : -1;
		}

		public bool GetSealedPlanes(int sector, out double floor, out double ceiling)
		{
			Sector s = map.GetSectorByIndex(sector);
			floor = ceiling = 0;
			return IsTopologySealed(s) && planes(s, out floor, out ceiling);
		}

		private bool IsTopologySealed(Sector s)
		{
			SealEntry e;
			if(sealcache.TryGetValue(s, out e) && e.SideCount == s.Sidedefs.Count) return e.Sealed;

			sealsides.Clear();
			foreach(Sidedef sd in s.Sidedefs)
			{
				sealsides.Add(new SealSide
				{
					V1 = sd.Line.Start.Index, V2 = sd.Line.End.Index,
					P1 = sd.Line.Start.Position, P2 = sd.Line.End.Position,
					IsFront = sd.IsFront,
					SameSector = sd.Other != null && sd.Other.Sector == s,
				});
			}

			double triarea = 0;
			if(s.Triangles != null)
			{
				IList<Vector2D> tv = s.Triangles.Vertices;
				for(int i = 0; i + 2 < tv.Count; i += 3)
					triarea += Math.Abs((tv[i + 1].x - tv[i].x) * (tv[i + 2].y - tv[i].y) - (tv[i + 2].x - tv[i].x) * (tv[i + 1].y - tv[i].y)) * 0.5;
			}

			// Lines with no sidedef naming this sector, near it
			foreign.Clear();
			seen.Clear();
			RectangleF box = s.BBox;
			foreach(VisualBlockEntry block in blockmap.GetBlocks(new RectangleF(box.X - 1, box.Y - 1, box.Width + 2, box.Height + 2)))
			{
				foreach(Linedef ld in block.Lines)
				{
					if(!seen.Add(ld)) continue;
					if((ld.Front != null && ld.Front.Sector == s) || (ld.Back != null && ld.Back.Sector == s)) continue;
					Vector2D p = ld.Start.Position, q = ld.End.Position;
					if(Math.Max(p.x, q.x) < box.Left || Math.Min(p.x, q.x) > box.Right || Math.Max(p.y, q.y) < box.Top || Math.Min(p.y, q.y) > box.Bottom) continue;
					foreign.Add(p);
					foreign.Add(q);
				}
			}

			bool result = VisualOcclusion.IsTopologySealed(sealsides, triarea, foreign, degree);
			sealcache[s] = new SealEntry { Sealed = result, SideCount = s.Sidedefs.Count };
			return result;
		}
	}
}
