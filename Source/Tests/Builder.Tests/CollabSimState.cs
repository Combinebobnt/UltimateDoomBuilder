using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Map;
using System.Globalization;
using System.Text;

namespace Builder.Tests
{
	// A map as its elements' public properties show it, keyed by ID: the test's own view, which never goes through the image codec
	internal sealed class PublicState
	{
		public readonly Dictionary<ElementKey, ulong> Prints = new Dictionary<ElementKey, ulong>();
		public readonly Dictionary<ElementKey, int> Indices = new Dictionary<ElementKey, int>();

		// Elements in array order, type by type
		public readonly List<ElementKey> Order = new List<ElementKey>();

		// What is wrong with the map by itself: an element with no ID, a side its line does not hold
		public readonly List<string> Faults = new List<string>();

		// What a tool can leave behind on a degenerate map: a side whose sector is gone
		public readonly List<string> Broken = new List<string>();

		public static PublicState Read(MapSet map, ElementRegistry registry)
		{
			PublicState state = new PublicState();
			StringBuilder sb = new StringBuilder(256);
			foreach(Vertex v in map.Vertices) state.Add(v, registry, sb);
			foreach(Linedef l in map.Linedefs) state.Add(l, registry, sb);
			foreach(Sidedef sd in map.Sidedefs)
			{
				state.Add(sd, registry, sb);
				if(sd.Line == null || sd.Line.IsDisposed || (sd.Line.Front == sd) == (sd.Line.Back == sd)) state.Faults.Add("sidedef " + sd.Index + " is not one side of its line");
				if(sd.Sector == null || sd.Sector.IsDisposed) state.Broken.Add("sidedef " + sd.Index + " names " + (sd.Sector == null ? "no sector" : "a sector that is not in the map"));
			}
			foreach(Sector s in map.Sectors) state.Add(s, registry, sb);
			foreach(Thing t in map.Things) state.Add(t, registry, sb);
			return state;
		}

		private void Add(MapElement e, ElementRegistry registry, StringBuilder sb)
		{
			long id;
			if(!registry.TryGetId(e, out id))
			{
				Faults.Add(e.ElementType + " " + e.Index + " has no ID");
				return;
			}
			ElementKey key = new ElementKey(ElementRegistry.RecordTypeOf(e.ElementType), id);
			sb.Length = 0;
			Describe(e, registry, null, sb);
			Prints[key] = Fnv(sb);
			Indices[key] = e.Index;
			Order.Add(key);
		}

		// One element's fingerprint, or 0 when it is not in the map
		public static ulong PrintOf(MapElement e, ElementRegistry registry)
		{
			if(e == null || e.IsDisposed) return 0;
			StringBuilder sb = new StringBuilder(256);
			Describe(e, registry, null, sb);
			return Fnv(sb);
		}

		public static string TextOf(MapElement e, ElementRegistry registry)
		{
			if(e == null || e.IsDisposed) return "(not in the map)";
			StringBuilder sb = new StringBuilder(256);
			Describe(e, registry, null, sb);
			return sb.ToString();
		}

		// The same text with every other element written as the namer says
		public static string TextBy(MapElement e, Func<MapElement, string> namer)
		{
			if(e == null || e.IsDisposed) return "(not in the map)";
			StringBuilder sb = new StringBuilder(256);
			Describe(e, null, namer, sb);
			return sb.ToString();
		}

		private static ulong Fnv(StringBuilder sb)
		{
			ulong h = 14695981039346656037UL;
			for(int i = 0; i < sb.Length; i++)
			{
				h ^= sb[i];
				h *= 1099511628211UL;
			}

			// 0 means absent
			return h == 0 ? 1 : h;
		}

		// Leaves out the index and what other elements say about this one, so a neighbour's edit is not this element's.
		// With no registry and no namer, other elements are named by index.
		private static void Describe(MapElement e, ElementRegistry registry, Func<MapElement, string> namer, StringBuilder sb)
		{
			if(e is Vertex v)
			{
				sb.Append("v ");
				Num(sb, v.Position.x); Num(sb, v.Position.y); Num(sb, v.ZFloor); Num(sb, v.ZCeiling);
			}
			else if(e is Linedef l)
			{
				sb.Append("l ");
				Ref(sb, l.Start, registry, namer); Ref(sb, l.End, registry, namer); Ref(sb, l.Front, registry, namer); Ref(sb, l.Back, registry, namer);
				sb.Append(l.RawFlags).Append(' ');
				Flags(sb, l.Flags);
				sb.Append(l.Action).Append(' ').Append(l.Activate).Append(" t[");
				foreach(int tag in l.Tags) sb.Append(tag).Append(',');
				sb.Append("] a[");
				foreach(int arg in l.Args) sb.Append(arg).Append(',');
				sb.Append("] ");
			}
			else if(e is Sidedef sd)
			{
				sb.Append("sd ");
				Ref(sb, sd.Sector, registry, namer);
				sb.Append(sd.OffsetX).Append(' ').Append(sd.OffsetY).Append(' ');
				Str(sb, sd.HighTexture); Str(sb, sd.MiddleTexture); Str(sb, sd.LowTexture);
				Flags(sb, sd.Flags);
			}
			else if(e is Sector s)
			{
				sb.Append("s ").Append(s.FloorHeight).Append(' ').Append(s.CeilHeight).Append(' ');
				Str(sb, s.FloorTexture); Str(sb, s.CeilTexture);
				sb.Append(s.Effect).Append(' ').Append(s.Brightness).Append(" t[");
				foreach(int tag in s.Tags) sb.Append(tag).Append(',');
				sb.Append("] ");
				Flags(sb, s.Flags);
				Num(sb, s.FloorSlope.x); Num(sb, s.FloorSlope.y); Num(sb, s.FloorSlope.z); Num(sb, s.FloorSlopeOffset);
				Num(sb, s.CeilSlope.x); Num(sb, s.CeilSlope.y); Num(sb, s.CeilSlope.z); Num(sb, s.CeilSlopeOffset);
			}
			else if(e is Thing t)
			{
				sb.Append("t ").Append(t.Type).Append(' ');
				Num(sb, t.Position.x); Num(sb, t.Position.y); Num(sb, t.Position.z);
				sb.Append(t.AngleDoom).Append(' ').Append(t.Pitch).Append(' ').Append(t.Roll).Append(' ');
				Num(sb, t.ScaleX); Num(sb, t.ScaleY);
				sb.Append(t.RawFlags).Append(' ');
				Flags(sb, t.Flags);
				sb.Append(t.Tag).Append(' ').Append(t.Action).Append(" a[");
				foreach(int arg in t.Args) sb.Append(arg).Append(',');
				sb.Append("] ");
			}

			sb.Append("f{");
			foreach(KeyValuePair<string, UniValue> f in e.Fields)
			{
				Str(sb, f.Key);
				sb.Append(f.Value.Type).Append(':');
				object value = f.Value.Value;
				if(value == null) sb.Append("null");
				else if(value is double d) { sb.Append("d "); Num(sb, d); }
				else sb.Append(value.GetType().Name).Append(' ').Append(Convert.ToString(value, CultureInfo.InvariantCulture));
				sb.Append(';');
			}
			sb.Append('}');
		}

		// -0.0 reads as 0.0 and every NaN as one NaN
		private static void Num(StringBuilder sb, double v)
		{
			if(double.IsNaN(v)) sb.Append("nan ");
			else if(v == 0.0) sb.Append("0 ");
			else sb.Append(v.ToString("R", CultureInfo.InvariantCulture)).Append(' ');
		}

		private static void Str(StringBuilder sb, string s)
		{
			if(s == null) sb.Append("(null) ");
			else sb.Append(s.Length).Append(':').Append(s).Append(' ');
		}

		private static void Flags(StringBuilder sb, Dictionary<string, bool> flags)
		{
			sb.Append("fl{");
			foreach(KeyValuePair<string, bool> f in flags) sb.Append(f.Key).Append(f.Value ? "+," : "-,");
			sb.Append("} ");
		}

		private static void Ref(StringBuilder sb, MapElement e, ElementRegistry registry, Func<MapElement, string> namer)
		{
			long id;
			if(e == null) sb.Append("- ");
			else if(namer != null) sb.Append('[').Append(namer(e)).Append("] ");
			else if(registry == null) sb.Append('#').Append(e.Index).Append(' ');
			else if(registry.TryGetId(e, out id)) sb.Append(ElementId.PeerOf(id)).Append(':').Append(ElementId.CounterOf(id)).Append(' ');
			else sb.Append("(no ID) ");
		}

		// The differences between two peers' maps, one line each; empty when they agree
		public static List<string> Compare(PublicState a, string aname, PublicState b, string bname, Func<ElementKey, string> atext, Func<ElementKey, string> btext)
		{
			List<string> lines = new List<string>();
			foreach(ElementKey key in a.Order)
			{
				ulong other;
				if(!b.Prints.TryGetValue(key, out other)) lines.Add(key + " is at " + aname + " only: " + atext(key));
				else if(other != a.Prints[key]) lines.Add(key + " differs: " + aname + " " + atext(key) + " | " + bname + " " + btext(key));
				else if(a.Indices[key] != b.Indices[key]) lines.Add(key + " has index " + a.Indices[key] + " at " + aname + " and " + b.Indices[key] + " at " + bname);
			}
			foreach(ElementKey key in b.Order)
				if(!a.Prints.ContainsKey(key)) lines.Add(key + " is at " + bname + " only: " + btext(key));
			return lines;
		}
	}
}
