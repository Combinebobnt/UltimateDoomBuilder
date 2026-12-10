#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder
{
	// Collects the texture changes of one edit for the interaction log's tex line: the net change per
	// surface part and how each surface relates to the one before. It holds no texture names past the
	// flush and writes none.
	internal sealed class InteractionTexBatch
	{
		#region ================== Constants

		internal const int UPPER = 0;
		internal const int MID = 1;
		internal const int LOWER = 2;
		internal const int FLOOR = 3;
		internal const int CEIL = 4;
		internal static readonly string[] PartNames = { "upper", "mid", "lower", "floor", "ceil" };
		internal const int MAX_KEYS = 10000;

		#endregion

		#region ================== Variables

		private sealed class Entry
		{
			internal MapElement Owner;
			internal int Part;
			internal Linedef Line;
			internal string First;
			internal string Last;
			internal string Relation;
		}

		private struct Key : IEquatable<Key>
		{
			internal MapElement Owner;
			internal int Part;
			public bool Equals(Key o) { return ReferenceEquals(Owner, o.Owner) && Part == o.Part; }
			public override bool Equals(object o) { return o is Key && Equals((Key)o); }
			public override int GetHashCode() { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Owner) * 7 + Part; }
		}

		private readonly Dictionary<Key, Entry> keys = new Dictionary<Key, Entry>();
		private readonly List<Entry> order = new List<Entry>();
		private double firstat = -1;
		private string action;
		private int overflow;
		private string srcrelation;
		private int srcpartofbatch = -1;

		// Outlive a flush: the surface changed last, and the last copy source
		private MapElement lastowner;
		private int lastpart;
		private MapElement srcowner;
		private int srcpart;

		#endregion

		#region ================== Properties

		internal bool IsEmpty { get { return order.Count == 0 && overflow == 0; } }
		internal double FirstAt { get { return firstat; } }

		#endregion

		#region ================== Methods

		internal void Add(MapElement owner, int part, string oldname, string newname, double now, string actionname)
		{
			Key k = new Key { Owner = owner, Part = part };
			Entry e;
			if(keys.TryGetValue(k, out e))
			{
				e.Last = Norm(newname);
				return;
			}
			if(IsEmpty)
			{
				firstat = now;
				action = actionname;
				srcrelation = srcowner != null && !srcowner.IsDisposed ? Relation(srcowner, srcpart, owner, part) : null;
				srcpartofbatch = srcrelation != null ? srcpart : -1;
			}
			string relation = Relation(lastowner, lastpart, owner, part);
			lastowner = owner;
			lastpart = part;
			if(keys.Count >= MAX_KEYS)
			{
				overflow++;
				return;
			}
			Sidedef sd = owner as Sidedef;
			e = new Entry { Owner = owner, Part = part, Line = sd != null ? sd.Line : null, First = Norm(oldname), Last = Norm(newname), Relation = relation };
			keys.Add(k, e);
			order.Add(e);
		}

		internal void NoteCopy(MapElement owner, int part)
		{
			srcowner = owner;
			srcpart = part;
		}

		// Drops the held surfaces, which belong to a map that is going away
		internal void DropHeld()
		{
			lastowner = null;
			srcowner = null;
		}

		internal void Reset()
		{
			Clear();
			DropHeld();
		}

		private void Clear()
		{
			keys.Clear();
			order.Clear();
			firstat = -1;
			action = null;
			overflow = 0;
			srcrelation = null;
			srcpartofbatch = -1;
		}

		// The tex line's fields, or null when every change came back to its old name; empties the batch
		internal string[] Take(bool withdrawn)
		{
			if(IsEmpty) return null;
			try
			{
				List<Entry> kept = order.Where(e => e.First != e.Last).ToList();
				if(kept.Count == 0 && overflow == 0) return null;

				int[] parts = new int[PartNames.Length];
				HashSet<Linedef> lines = new HashSet<Linedef>();
				HashSet<MapElement> sectors = new HashSet<MapElement>();
				Dictionary<string, int> diff = new Dictionary<string, int>();
				Dictionary<string, int> chain = new Dictionary<string, int>();
				foreach(Entry e in kept)
				{
					parts[e.Part]++;
					if(e.Owner is Sector) sectors.Add(e.Owner);
					else if(e.Line != null) lines.Add(e.Line);
					Bump(diff, DiffClass(e.First, e.Last));
					if(e != kept[0]) Bump(chain, e.Relation);
				}

				List<string> f = new List<string> { "n", Num(kept.Count + overflow) };
				for(int i = 0; i < parts.Length; i++)
					if(parts[i] > 0) { f.Add(PartNames[i]); f.Add(Num(parts[i])); }
				f.AddRange(new[] { "lines", Num(lines.Count), "sectors", Num(sectors.Count) });
				if(diff.Count > 0) { f.Add("diff"); f.Add(Histogram(diff)); }
				f.Add("prev"); f.Add(kept.Count > 0 ? kept[0].Relation : "none");
				if(srcrelation != null) { f.Add("src"); f.Add(srcrelation); f.Add("srcpart"); f.Add(PartNames[srcpartofbatch]); }
				if(chain.Count > 0) { f.Add("chain"); f.Add(Histogram(chain)); }
				f.Add("action"); f.Add(action ?? "-");
				if(withdrawn) { f.Add("withdrawn"); f.Add("1"); }
				if(overflow > 0) { f.Add("capped"); f.Add("1"); }
				return f.ToArray();
			}
			finally { Clear(); }
		}

		#endregion

		#region ================== Classes

		internal static string Norm(string name)
		{
			return string.IsNullOrEmpty(name) ? "-" : name.ToUpperInvariant();
		}

		// How a texture name changed, without the names: same, set, clear, last1, tailnum, one, stem or other
		internal static string DiffClass(string oldname, string newname)
		{
			string a = Norm(oldname), b = Norm(newname);
			if(a == b) return "same";
			if(a == "-") return "set";
			if(b == "-") return "clear";
			int diffs = 0, at = -1;
			if(a.Length == b.Length)
			{
				for(int i = 0; i < a.Length; i++)
					if(a[i] != b[i]) { diffs++; at = i; }
				if(diffs == 1 && at == a.Length - 1) return "last1";
			}
			if(a.TrimEnd(Digits) == b.TrimEnd(Digits)) return "tailnum";
			if(diffs == 1) return "one";
			int common = 0, shorter = Math.Min(a.Length, b.Length);
			while(common < shorter && a[common] == b[common]) common++;
			if(common >= 3 && common * 2 >= shorter) return "stem";
			return "other";
		}

		private static readonly char[] Digits = "0123456789".ToCharArray();

		// Where surface b sits relative to the earlier surface a
		internal static string Relation(MapElement a, int apart, MapElement b, int bpart)
		{
			if(a == null || b == null || a.IsDisposed || b.IsDisposed) return "none";
			Sidedef sa = a as Sidedef, sb = b as Sidedef;
			Sector ca = a as Sector, cb = b as Sector;
			if(sa != null && sb != null)
			{
				if(sa == sb) return "same-side";
				Linedef la = sa.Line, lb = sb.Line;
				if(la == null || lb == null) return "far";
				if(la == lb) return "same-line";
				if(la.Start == lb.Start || la.Start == lb.End || la.End == lb.Start || la.End == lb.End) return "adjacent";
				if(sa.Sector != null && sa.Sector == sb.Sector) return "same-sector";
				return "far";
			}
			if(ca != null && cb != null)
			{
				if(ca == cb) return "same-sector";
				foreach(Sidedef sd in ca.Sidedefs)
				{
					Linedef l = sd.Line;
					if(l == null) continue;
					Sidedef other = l.Front == sd ? l.Back : l.Front;
					if(other != null && other.Sector == cb) return "neighbour";
				}
				return "far";
			}
			Sidedef s = sa ?? sb;
			Sector c = ca ?? cb;
			return s != null && c != null && s.Sector == c ? "same-sector" : "far";
		}

		private static void Bump(Dictionary<string, int> d, string key)
		{
			int n;
			d.TryGetValue(key, out n);
			d[key] = n + 1;
		}

		internal static string Histogram(Dictionary<string, int> d)
		{
			return string.Join(",", d.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal)
				.Select(p => p.Key + ":" + Num(p.Value)).ToArray());
		}

		private static string Num(int n)
		{
			return n.ToString(CultureInfo.InvariantCulture);
		}

		#endregion
	}
}
