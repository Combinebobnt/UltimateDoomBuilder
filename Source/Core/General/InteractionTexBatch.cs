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
	// surface part and how each surface relates to the one before. It writes no texture names: a name or
	// a surface appears only as a number counted up within the log session, kept in memory.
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

		// A texture copy's surface, brush and view; a batch keeps the one held at its first change
		private sealed class Source
		{
			internal MapElement Owner;
			internal int Part;
			internal int Own;
			internal int Name;
			internal string Brush;
			internal View? Cam;
		}

		// Camera position and unit view direction
		internal struct View
		{
			internal double X, Y, Z, DX, DY, DZ;
		}

		private sealed class ByReference : IEqualityComparer<MapElement>
		{
			public bool Equals(MapElement a, MapElement b) { return ReferenceEquals(a, b); }
			public int GetHashCode(MapElement e) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(e); }
		}

		private readonly Dictionary<Key, Entry> keys = new Dictionary<Key, Entry>();
		private readonly List<Entry> order = new List<Entry>();
		private double firstat = -1;
		private string action;
		private int overflow;
		private string srcrelation;
		private int srcpartofbatch = -1;
		private Source batchsrc;
		private View? batchcam;
		private int vsel = -1;

		// Outlive a flush: the surface changed last, the last copy source and the last paste's selection count
		private MapElement lastowner;
		private int lastpart;
		private Source src;
		private int pastesel;
		private string pasteaction;

		// The last batch that wrote srcfine: its token, target part and source part
		private string lasttoken;
		private int lasttargetpart;
		private int lastsrcpart;

		// Session-local numbers for names and surfaces; the surfaces go with their map
		private readonly Dictionary<string, int> names = new Dictionary<string, int>(StringComparer.Ordinal);
		private readonly Dictionary<MapElement, int> owners = new Dictionary<MapElement, int>(new ByReference());

		#endregion

		#region ================== Properties

		internal bool IsEmpty { get { return order.Count == 0 && overflow == 0; } }
		internal double FirstAt { get { return firstat; } }

		#endregion

		#region ================== Methods

		internal void Add(MapElement owner, int part, string oldname, string newname, double now, string actionname, Func<View?> camera)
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
				srcrelation = src != null && !src.Owner.IsDisposed ? Relation(src.Owner, src.Part, owner, part) : null;
				srcpartofbatch = srcrelation != null ? src.Part : -1;
				batchsrc = src;
				batchcam = src != null && src.Cam != null && camera != null ? camera() : null;
				vsel = pasteaction != null && pasteaction == actionname ? pastesel : -1;
				pasteaction = null;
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

		// Holds the copy as the source for later batches; returns the texcopy line's own and name fields
		internal string[] NoteCopy(MapElement owner, int part, string brush, View? cam)
		{
			Source s = new Source { Owner = owner, Part = part, Brush = brush != null ? Norm(brush) : null, Cam = cam };
			s.Own = Ordinal(owners, owner);
			s.Name = s.Brush != null ? NameOrdinal(s.Brush) : -1;
			src = s;
			List<string> f = new List<string>();
			Numbered(f, "own", "o", s.Own);
			Numbered(f, "name", "k", s.Name);
			// These read the live map: a failure leaves them out and keeps the line
			try { f.AddRange(Offer(s)); }
			catch(Exception) { }
			return f.ToArray();
		}

		// Where the pattern of the last batch that wrote srcfine points from this copy: how many surfaces fit and,
		// for exactly one, how far it is off the view axis. Left out while a batch is open (the pattern is stale).
		private List<string> Offer(Source s)
		{
			List<string> o = new List<string>();
			if(!IsEmpty || lasttoken == null || !Locates(lasttoken) || s.Owner.IsDisposed) return o;
			List<MapElement> fits = s.Part != lastsrcpart ? new List<MapElement>()
				: InteractionTexRelation.Candidates(s.Owner, s.Part, lasttoken, lasttargetpart, s.Brush, null, -1);
			o.Add("offercands"); o.Add(Num(fits.Count));
			double? deg = fits.Count == 1 && s.Cam != null ? InteractionTexRelation.ViewAngle(fits[0], lasttargetpart, s.Cam.Value) : null;
			if(deg != null) { o.Add("offerdeg"); o.Add(deg.Value.ToString("0.0", CultureInfo.InvariantCulture)); }
			return o;
		}

		// A paste is about to run under this action; the batch it starts carries the selection count
		internal void NotePaste(int selected, string actionname)
		{
			pastesel = selected;
			pasteaction = actionname;
		}

		// Drops the held surfaces, which belong to a map that is going away
		internal void DropHeld()
		{
			lastowner = null;
			src = null;
			pasteaction = null;
			lasttoken = null;
			owners.Clear();
		}

		internal void Reset()
		{
			Clear();
			DropHeld();
			names.Clear();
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
			batchsrc = null;
			batchcam = null;
			vsel = -1;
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
				// These read the live map: a failure leaves them out and keeps the line
				try { f.AddRange(Detail(kept)); }
				catch(Exception) { }
				return f.ToArray();
			}
			finally { Clear(); }
		}

		// The surface and names the batch touched, as numbers, and for one changed part with a copy source
		// held, where that part sits from the source and how many surfaces sit the same way
		private List<string> Detail(List<Entry> kept)
		{
			List<string> d = new List<string>();
			if(kept.Count == 0 || kept.Any(e => e.Owner.IsDisposed)) return d;
			MapElement owner = kept[0].Owner;
			int part = kept[0].Part;
			bool oneowner = overflow == 0 && kept.All(e => ReferenceEquals(e.Owner, owner));
			bool single = overflow == 0 && kept.Count == 1;
			if(oneowner) Numbered(d, "own", "o", Ordinal(owners, owner));
			if(single)
			{
				Numbered(d, "old", "k", NameOrdinal(kept[0].First));
				Numbered(d, "new", "k", NameOrdinal(kept[0].Last));
			}
			if(vsel >= 0) { d.Add("vsel"); d.Add(Num(vsel)); }
			if(oneowner && InteractionTexRelation.IsControl(owner)) { d.Add("ctl"); d.Add("1"); }

			Source s = batchsrc;
			if(!single || s == null || s.Owner.IsDisposed) return d;
			string token = InteractionTexRelation.Fine(s.Owner, s.Part, owner, part);
			List<string> t = new List<string> { "srcfine", token };
			if(Locates(token))
			{
				t.Add("srccands");
				t.Add(Num(InteractionTexRelation.Count(s.Owner, s.Part, token, part, s.Brush, owner, part)));
			}
			if(lasttoken != null && Locates(lasttoken))
			{
				t.Add("prevcands");
				t.Add(Num(s.Part != lastsrcpart ? 0 : InteractionTexRelation.Count(s.Owner, s.Part, lasttoken, lasttargetpart, s.Brush, owner, part)));
			}
			Numbered(d, "srcown", "o", s.Own);
			Numbered(d, "srcname", "k", s.Name);
			d.AddRange(t);
			lasttoken = token;
			lasttargetpart = part;
			lastsrcpart = s.Part;
			if(s.Cam != null && batchcam != null)
			{
				View a = s.Cam.Value, b = batchcam.Value;
				double dot = Math.Max(-1.0, Math.Min(1.0, a.DX * b.DX + a.DY * b.DY + a.DZ * b.DZ));
				double dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
				d.Add("cam_deg"); d.Add((Math.Acos(dot) * 180.0 / Math.PI).ToString("0.0", CultureInfo.InvariantCulture));
				d.Add("cam_move"); d.Add(Math.Sqrt(dx * dx + dy * dy + dz * dz).ToString("0.0", CultureInfo.InvariantCulture));
			}
			return d;
		}

		// Whether a token says where the surface is, so counting its candidates means something
		private static bool Locates(string token)
		{
			return token != InteractionTexRelation.SELF && token != InteractionTexRelation.FAR;
		}

		// Adds key=<prefix><ordinal>; an unnumbered surface or name (past the cap) is left out
		private static void Numbered(List<string> d, string key, string prefix, int ordinal)
		{
			if(ordinal < 0 || (ordinal == 0 && prefix == "o")) return;
			d.Add(key);
			d.Add(prefix + Num(ordinal));
		}

		// From 1 in first-seen order; 0 past the cap
		private static int Ordinal<T>(Dictionary<T, int> table, T key)
		{
			int n;
			if(table.TryGetValue(key, out n)) return n;
			if(table.Count >= MAX_KEYS) return 0;
			n = table.Count + 1;
			table.Add(key, n);
			return n;
		}

		// 0 is no texture; -1 past the cap
		private int NameOrdinal(string normname)
		{
			if(normname == "-") return 0;
			int n = Ordinal(names, normname);
			return n > 0 ? n : -1;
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
