#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Linq;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// What Simplify Geometry looks for; game-dependent values come in here so the analysis needs no loaded map
	public sealed class SimplifyOptions
	{
		public bool Vertices = true;
		public bool Sectors = true;
		public bool RequireAlignedOffsets = true;

		// 0 = no limit
		public double MaxLineLength;

		public string DoubleSidedFlag = "twosided";

		// Line flags that don't stop a line from being removed
		public HashSet<string> NeutralLineFlags = new HashSet<string>();

		// Binary formats: the raw flag bits the configuration names; a line with other bits keeps them. -1 = all (UDMF)
		public int KnownRawFlags = -1;

		// Texture width in map units, 0 when unknown or scaled
		public Func<string, int> TextureWidth;
	}

	// The elements the operation may touch; a null set means the whole map
	public sealed class SimplifyScope
	{
		public HashSet<Vertex> Vertices;
		public HashSet<Linedef> Lines;
	}

	// The exact edit Analyze found; Apply carries it out without deciding anything again
	public sealed class SimplifyPlan
	{
		public List<Linedef> LinesToRemove = new List<Linedef>();

		// Sectors joined into one; [0] survives
		public List<List<Sector>> SectorGroups = new List<List<Sector>>();

		// In apply order
		public List<Vertex> VerticesToDissolve = new List<Vertex>();

		public int RemovedVertices, RemovedLinedefs, RemovedSidedefs, RemovedSectors;

		// Per dissolved vertex: the line that stays and the line that goes
		internal List<Linedef[]> DissolvePairs = new List<Linedef[]>();

		public IEnumerable<Linedef> LinesRemovedByDissolve { get { return DissolvePairs.Select(p => p[1]); } }

		// Candidates Select can show for an element type
		public bool HasVertices { get { return VerticesToDissolve.Count > 0; } }
		public bool HasLines { get { return LinesToRemove.Count > 0 || DissolvePairs.Count > 0; } }
		public bool HasSectors { get { return SectorGroups.Count > 0; } }

		public bool IsEmpty { get { return RemovedVertices + RemovedLinedefs + RemovedSidedefs + RemovedSectors == 0; } }
	}

	public static class GeometrySimplifier
	{
		#region ================== Constants

		private const double STRAIGHT_EPSILON = 0.001;
		private const double OFFSET_TOLERANCE = 1.0;
		private static readonly string[] PARTS = { "top", "mid", "bottom" };

		#endregion

		#region ================== Working graph

		// A sidedef as it will be after the edits planned so far
		private sealed class WSide
		{
			public Sidedef Sd;
			public Sector Sector;
			public int OffsetX;
			public Sidedef FieldSource; // whose offsetx_<part> fields this side carries
		}

		private sealed class WLine
		{
			public Linedef L;
			public Vertex S, E;
			public WSide F, B;
			public double Length { get { return Vector2D.Distance(S.Position, E.Position); } }
			public Vertex Far(Vertex v) { return S == v ? E : S; }
		}

		#endregion

		#region ================== Analyze

		public static SimplifyPlan Analyze(MapSet map, SimplifyScope scope, SimplifyOptions options)
		{
			SimplifyPlan plan = new SimplifyPlan();
			Dictionary<Sector, Sector> survivor = new Dictionary<Sector, Sector>();
			HashSet<Linedef> removed = new HashSet<Linedef>();
			if(scope == null) scope = new SimplifyScope();

			// Vertex degrees after the sector pass, which only lowers them
			Dictionary<Vertex, int> degree = new Dictionary<Vertex, int>();
			foreach(Vertex v in map.Vertices) degree[v] = v.Linedefs.Count;

			if(options.Sectors) AnalyzeSectors(map, scope, options, plan, survivor, removed, degree);
			if(options.Vertices) AnalyzeVertices(map, scope, options, plan, survivor, removed);

			plan.RemovedLinedefs = plan.LinesToRemove.Count + plan.VerticesToDissolve.Count;
			plan.RemovedVertices += plan.VerticesToDissolve.Count;
			plan.RemovedSidedefs += plan.LinesToRemove.Count * 2;
			foreach(Linedef[] pair in plan.DissolvePairs)
				plan.RemovedSidedefs += (pair[1].Front != null ? 1 : 0) + (pair[1].Back != null ? 1 : 0);
			foreach(List<Sector> g in plan.SectorGroups) plan.RemovedSectors += g.Count - 1;
			return plan;
		}

		#endregion

		#region ================== Sector pass

		private static void AnalyzeSectors(MapSet map, SimplifyScope scope, SimplifyOptions options, SimplifyPlan plan,
			Dictionary<Sector, Sector> survivor, HashSet<Linedef> removed, Dictionary<Vertex, int> degree)
		{
			// Sectors a join would change in play: an action line on their boundary or a vertex height
			HashSet<Sector> fixedsectors = new HashSet<Sector>();
			foreach(Linedef l in map.Linedefs)
			{
				bool pinned = l.Action != 0 || HasVertexHeight(l.Start) || HasVertexHeight(l.End);
				if(!pinned) continue;
				if(l.Front != null && l.Front.Sector != null) fixedsectors.Add(l.Front.Sector);
				if(l.Back != null && l.Back.Sector != null) fixedsectors.Add(l.Back.Sector);
			}

			// Adjacent pairs, (lower index, higher index), with whether every shared line qualifies
			Dictionary<long, bool> pairs = new Dictionary<long, bool>();
			Dictionary<long, List<Linedef>> pairlines = new Dictionary<long, List<Linedef>>();
			foreach(Linedef l in map.Linedefs)
			{
				if(l.Front == null || l.Back == null || l.Front.Sector == null || l.Back.Sector == null) continue;
				Sector a = l.Front.Sector, b = l.Back.Sector;
				if(a == b) continue;
				long key = PairKey(a, b);
				bool q = LineQualifies(l, scope, options);
				bool all;
				pairs[key] = pairs.TryGetValue(key, out all) ? all && q : q;
				List<Linedef> list;
				if(!pairlines.TryGetValue(key, out list)) pairlines[key] = list = new List<Linedef>();
				list.Add(l);
			}

			List<Sector> sectors = map.Sectors.ToList();
			HashSet<long> blocked = new HashSet<long>();
			List<long> joinable = new List<long>();
			foreach(KeyValuePair<long, bool> p in pairs)
			{
				Sector a = sectors[(int)(p.Key >> 32)], b = sectors[(int)(p.Key & 0xffffffff)];
				bool ok = p.Value && Joinable(a, fixedsectors) && Joinable(b, fixedsectors) && SectorsIdentical(a, b);
				if(ok) joinable.Add(p.Key); else blocked.Add(p.Key);
			}
			joinable.Sort();

			// Union-find; a union is skipped when it would join two sectors that must stay apart
			Dictionary<Sector, List<Sector>> component = new Dictionary<Sector, List<Sector>>();
			foreach(long key in joinable)
			{
				Sector a = sectors[(int)(key >> 32)], b = sectors[(int)(key & 0xffffffff)];
				List<Sector> ca = Component(component, a), cb = Component(component, b);
				if(ca == cb) continue;
				bool clash = false;
				foreach(Sector x in ca)
				{
					foreach(Sector y in cb)
						if(blocked.Contains(PairKey(x, y))) { clash = true; break; }
					if(clash) break;
				}
				if(clash) continue;
				ca.AddRange(cb);
				foreach(Sector y in cb) component[y] = ca;
			}

			// Groups by survivor index; a group that would leave a dangling vertex is dropped
			List<List<Sector>> groups = component.Values.Distinct().Where(g => g.Count > 1).ToList();
			foreach(List<Sector> g in groups) g.Sort((x, y) => x.Index.CompareTo(y.Index));
			groups.Sort((x, y) => x[0].Index.CompareTo(y[0].Index));
			foreach(List<Sector> g in groups)
			{
				HashSet<Sector> members = new HashSet<Sector>(g);
				List<Linedef> lines = new List<Linedef>();
				foreach(KeyValuePair<long, List<Linedef>> p in pairlines)
				{
					Sector a = sectors[(int)(p.Key >> 32)], b = sectors[(int)(p.Key & 0xffffffff)];
					if(members.Contains(a) && members.Contains(b)) lines.AddRange(p.Value);
				}

				Dictionary<Vertex, int> after = new Dictionary<Vertex, int>();
				foreach(Linedef l in lines)
					foreach(Vertex v in new[] { l.Start, l.End })
					{
						int d;
						after[v] = (after.TryGetValue(v, out d) ? d : degree[v]) - 1;
					}
				if(after.Values.Any(d => d == 1)) continue;

				// A group with no wall outside the removed lines would lose its last sidedef and dispose itself
				HashSet<Linedef> going = new HashSet<Linedef>(lines);
				if(!g.Any(s => s.Sidedefs.Any(sd => !going.Contains(sd.Line)))) continue;

				foreach(KeyValuePair<Vertex, int> a in after)
				{
					degree[a.Key] = a.Value;
					if(a.Value == 0) plan.RemovedVertices++;
				}
				lines.Sort((x, y) => x.Index.CompareTo(y.Index));
				plan.LinesToRemove.AddRange(lines);
				foreach(Linedef l in lines) removed.Add(l);
				plan.SectorGroups.Add(g);
				foreach(Sector s in g) survivor[s] = g[0];
			}
		}

		private static List<Sector> Component(Dictionary<Sector, List<Sector>> component, Sector s)
		{
			List<Sector> c;
			if(!component.TryGetValue(s, out c)) component[s] = c = new List<Sector> { s };
			return c;
		}

		private static long PairKey(Sector a, Sector b)
		{
			int lo = Math.Min(a.Index, b.Index), hi = Math.Max(a.Index, b.Index);
			return ((long)lo << 32) | (uint)hi;
		}

		private static bool LineQualifies(Linedef l, SimplifyScope scope, SimplifyOptions options)
		{
			if(scope.Lines != null && !scope.Lines.Contains(l)) return false;
			if(l.Action != 0 || l.Tags.Any(t => t != 0) || l.Fields.Count > 0) return false;
			if(!l.IsFlagSet(options.DoubleSidedFlag)) return false;
			if((l.RawFlags & ~options.KnownRawFlags) != 0) return false;
			foreach(string f in l.GetEnabledFlags())
				if(!options.NeutralLineFlags.Contains(f) && f != options.DoubleSidedFlag) return false;
			foreach(Sidedef sd in new[] { l.Front, l.Back })
				if(IsSet(sd.HighTexture) || IsSet(sd.MiddleTexture) || IsSet(sd.LowTexture)) return false;
			return true;
		}

		// Sectors whose behaviour is per sector are never joined
		private static bool Joinable(Sector s, HashSet<Sector> fixedsectors)
		{
			return s.Effect == 0 && s.Tags.All(t => t == 0) && !s.IsFlagSet("secret") && !fixedsectors.Contains(s);
		}

		public static bool SectorsIdentical(Sector a, Sector b)
		{
			return a.FloorHeight == b.FloorHeight && a.CeilHeight == b.CeilHeight
				&& a.FloorTexture == b.FloorTexture && a.CeilTexture == b.CeilTexture
				&& a.Brightness == b.Brightness && a.Effect == b.Effect
				&& a.Tags.OrderBy(t => t).SequenceEqual(b.Tags.OrderBy(t => t))
				&& a.GetEnabledFlags().SetEquals(b.GetEnabledFlags())
				&& SameVector(a.FloorSlope, b.FloorSlope) && SameNumber(a.FloorSlopeOffset, b.FloorSlopeOffset)
				&& SameVector(a.CeilSlope, b.CeilSlope) && SameNumber(a.CeilSlopeOffset, b.CeilSlopeOffset)
				&& UniFields.AllFieldsMatch(a.Fields, b.Fields);
		}

		#endregion

		#region ================== Vertex pass

		private static void AnalyzeVertices(MapSet map, SimplifyScope scope, SimplifyOptions options, SimplifyPlan plan,
			Dictionary<Sector, Sector> survivor, HashSet<Linedef> removed)
		{
			Dictionary<Vertex, List<WLine>> adj = new Dictionary<Vertex, List<WLine>>();
			foreach(Vertex v in map.Vertices) adj[v] = new List<WLine>(2);
			foreach(Linedef l in map.Linedefs)
			{
				if(removed.Contains(l)) continue;
				WLine w = new WLine { L = l, S = l.Start, E = l.End, F = Side(l.Front, survivor), B = Side(l.Back, survivor) };
				adj[w.S].Add(w);
				adj[w.E].Add(w);
			}

			// Sectors beside a vertex height; a dissolve that leaves one a triangle would turn its slope on
			HashSet<Sector> heightsectors = new HashSet<Sector>();
			foreach(Linedef l in map.Linedefs)
			{
				if(!HasVertexHeight(l.Start) && !HasVertexHeight(l.End)) continue;
				foreach(Sidedef sd in new[] { l.Front, l.Back })
					if(sd != null && sd.Sector != null) heightsectors.Add(Mapped(sd.Sector, survivor));
			}

			foreach(Vertex v in map.Vertices)
			{
				if(scope.Vertices != null && !scope.Vertices.Contains(v)) continue;
				List<WLine> lines = adj[v];
				if(lines.Count != 2) continue;
				WLine keep = lines[0].L.Index < lines[1].L.Index ? lines[0] : lines[1];
				WLine other = keep == lines[0] ? lines[1] : lines[0];
				if(!CanDissolve(v, keep, other, adj, heightsectors, options)) continue;

				// Commit to the working graph: keep takes other's offsets where other starts the texture
				bool samedir = (keep.S == v) == (other.E == v);
				WSide okf = samedir ? other.F : other.B, okb = samedir ? other.B : other.F;
				if(keep.S == v && keep.F != null) CopyOffsets(keep.F, okf);
				if(keep.E == v && keep.B != null) CopyOffsets(keep.B, okb);
				Vertex far = other.Far(v);
				if(keep.S == v) keep.S = far; else keep.E = far;
				adj[v].Clear();
				adj[far].Remove(other);
				adj[far].Add(keep);

				plan.VerticesToDissolve.Add(v);
				plan.DissolvePairs.Add(new[] { keep.L, other.L });
			}
		}

		private static bool CanDissolve(Vertex v, WLine keep, WLine other, Dictionary<Vertex, List<WLine>> adj,
			HashSet<Sector> heightsectors, SimplifyOptions options)
		{
			Vertex a = keep.Far(v), b = other.Far(v);
			if(a == b) return false;
			foreach(WLine w in adj[a]) if(w.Far(a) == b) return false;

			// Straight: v on the segment a-b, strictly between its ends
			Vector2D d = b.Position - a.Position, av = v.Position - a.Position;
			double lensq = d.GetLengthSq();
			if(lensq <= 0) return false;
			double t = Vector2D.DotProduct(av, d) / lensq;
			if(t <= 0 || t >= 1) return false;
			if(Math.Abs(av.x * d.y - av.y * d.x) / Math.Sqrt(lensq) > STRAIGHT_EPSILON) return false;

			if(HasVertexHeight(v) || v.Fields.Count > 0) return false;
			foreach(WSide s in new[] { keep.F, keep.B, other.F, other.B })
				if(s != null && heightsectors.Contains(s.Sector)) return false;

			Linedef k = keep.L, o = other.L;
			if(k.Action != 0 || o.Action != 0 || k.Activate != o.Activate) return false;
			if(!k.GetEnabledFlags().SetEquals(o.GetEnabledFlags())) return false;
			if((k.RawFlags & ~options.KnownRawFlags) != (o.RawFlags & ~options.KnownRawFlags)) return false;
			if(!k.Tags.SequenceEqual(o.Tags) || !k.Args.SequenceEqual(o.Args)) return false;
			if(!UniFields.AllFieldsMatch(k.Fields, o.Fields)) return false;

			// Pair each of keep's sides with other's side on the same geometric side
			bool samedir = (keep.S == v) == (other.E == v);
			WSide okf = samedir ? other.F : other.B, okb = samedir ? other.B : other.F;
			if(!SidesMatch(keep.F, okf) || !SidesMatch(keep.B, okb)) return false;

			if(options.RequireAlignedOffsets)
			{
				// A side's texture runs with the side on its right: start to end on a front, end to start on a back
				if(keep.F != null && !OffsetsContinue(keep.F, okf, keep.S == v, keep.Length, other.Length, options)) return false;
				if(keep.B != null && !OffsetsContinue(keep.B, okb, keep.E == v, keep.Length, other.Length, options)) return false;
			}

			if(options.MaxLineLength > 0 && keep.Length + other.Length > options.MaxLineLength + STRAIGHT_EPSILON) return false;
			return true;
		}

		private static bool SidesMatch(WSide x, WSide y)
		{
			if(x == null || y == null) return x == null && y == null;
			Sidedef a = x.Sd, b = y.Sd;
			return x.Sector == y.Sector
				&& a.HighTexture == b.HighTexture && a.MiddleTexture == b.MiddleTexture && a.LowTexture == b.LowTexture
				&& a.OffsetY == b.OffsetY
				&& a.GetEnabledFlags().SetEquals(b.GetEnabledFlags())
				&& FieldsMatchExceptOffsetX(a.Fields, b.Fields);
		}

		// otherfirst: the other line's side starts the texture run on this side
		private static bool OffsetsContinue(WSide keep, WSide other, bool otherfirst, double keeplength, double otherlength, SimplifyOptions options)
		{
			WSide first = otherfirst ? other : keep, second = otherfirst ? keep : other;
			double firstlength = otherfirst ? otherlength : keeplength;
			for(int i = 0; i < PARTS.Length; i++)
			{
				string tex = PartTexture(keep.Sd, i);
				if(!IsSet(tex)) continue;
				double want = PartOffset(first, i) + firstlength;
				double got = PartOffset(second, i);
				int width = options.TextureWidth != null ? options.TextureWidth(tex) : 0;
				bool scaled = Scaled(first.Sd, i) || Scaled(second.Sd, i);
				double diff = got - want;
				if(width > 0 && !scaled)
				{
					diff = diff % width;
					if(diff < 0) diff += width;
					diff = Math.Min(diff, width - diff);
				}
				if(Math.Abs(diff) > OFFSET_TOLERANCE) return false;
			}
			return true;
		}

		private static void CopyOffsets(WSide to, WSide from)
		{
			if(from == null) return;
			to.OffsetX = from.OffsetX;
			to.FieldSource = from.FieldSource;
		}

		private static WSide Side(Sidedef sd, Dictionary<Sector, Sector> survivor)
		{
			if(sd == null) return null;
			return new WSide { Sd = sd, Sector = Mapped(sd.Sector, survivor), OffsetX = sd.OffsetX, FieldSource = sd };
		}

		private static Sector Mapped(Sector s, Dictionary<Sector, Sector> survivor)
		{
			Sector m;
			return s != null && survivor.TryGetValue(s, out m) ? m : s;
		}

		#endregion

		#region ================== Apply

		public static void Apply(SimplifyPlan plan)
		{
			if(plan.IsEmpty) return;
			MapSet map = null;
			if(plan.LinesToRemove.Count > 0) map = plan.LinesToRemove[0].Map;
			else if(plan.DissolvePairs.Count > 0) map = plan.DissolvePairs[0][0].Map;
			map.BeginAddRemove();

			// Join before removing lines: a sector enclosed by its twin would lose every sidedef and dispose itself
			foreach(List<Sector> g in plan.SectorGroups)
				for(int i = 1; i < g.Count; i++) g[i].Join(g[0]);
			foreach(Linedef l in plan.LinesToRemove) l.Dispose();

			for(int i = 0; i < plan.VerticesToDissolve.Count; i++)
			{
				Vertex v = plan.VerticesToDissolve[i];
				Linedef keep = plan.DissolvePairs[i][0], other = plan.DissolvePairs[i][1];
				bool samedir = (keep.Start == v) == (other.End == v);
				Sidedef okf = samedir ? other.Front : other.Back, okb = samedir ? other.Back : other.Front;
				if(keep.Start == v) CopyOffsets(keep.Front, okf);
				if(keep.End == v) CopyOffsets(keep.Back, okb);
				Vertex far = other.Start == v ? other.End : other.Start;
				if(keep.Start == v) keep.SetStartVertex(far); else keep.SetEndVertex(far);
				other.Dispose();
			}

			map.EndAddRemove();
		}

		private static void CopyOffsets(Sidedef to, Sidedef from)
		{
			if(to == null || from == null) return;
			to.OffsetX = from.OffsetX;
			to.Fields.BeforeFieldsChange();
			foreach(string part in PARTS)
			{
				string key = "offsetx_" + part;
				UniValue value;
				if(from.Fields.TryGetValue(key, out value)) to.Fields[key] = new UniValue(value);
				else to.Fields.Remove(key);
			}
		}

		#endregion

		#region ================== Helpers

		private static bool IsSet(string texture)
		{
			return !string.IsNullOrEmpty(texture) && texture != "-";
		}

		private static bool HasVertexHeight(Vertex v)
		{
			return !double.IsNaN(v.ZFloor) || !double.IsNaN(v.ZCeiling);
		}

		private static string PartTexture(Sidedef sd, int part)
		{
			return part == 0 ? sd.HighTexture : part == 1 ? sd.MiddleTexture : sd.LowTexture;
		}

		private static double PartOffset(WSide side, int part)
		{
			return side.OffsetX + FieldNumber(side.FieldSource.Fields, "offsetx_" + PARTS[part], 0);
		}

		private static bool Scaled(Sidedef sd, int part)
		{
			return FieldNumber(sd.Fields, "scalex_" + PARTS[part], 1) != 1;
		}

		private static double FieldNumber(UniFields fields, string key, double fallback)
		{
			UniValue value;
			if(!fields.TryGetValue(key, out value) || value.Value == null) return fallback;
			try { return Convert.ToDouble(value.Value); }
			catch(FormatException) { return fallback; }
			catch(InvalidCastException) { return fallback; }
		}

		private static bool FieldsMatchExceptOffsetX(UniFields a, UniFields b)
		{
			int counta = 0, countb = 0;
			foreach(KeyValuePair<string, UniValue> f in a)
			{
				if(IsOffsetXKey(f.Key)) continue;
				counta++;
				UniValue other;
				if(!b.TryGetValue(f.Key, out other) || !UniFields.UniValuesMatch(f.Value, other)) return false;
			}
			foreach(string key in b.Keys) if(!IsOffsetXKey(key)) countb++;
			return counta == countb;
		}

		private static bool IsOffsetXKey(string key)
		{
			return key == "offsetx_top" || key == "offsetx_mid" || key == "offsetx_bottom";
		}

		private static bool SameNumber(double a, double b)
		{
			return a == b || (double.IsNaN(a) && double.IsNaN(b));
		}

		private static bool SameVector(Vector3D a, Vector3D b)
		{
			return SameNumber(a.x, b.x) && SameNumber(a.y, b.y) && SameNumber(a.z, b.z);
		}

		#endregion
	}
}
