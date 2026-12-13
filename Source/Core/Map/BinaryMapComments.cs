#region ================== Namespaces

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Types;

#endregion

namespace CodeImp.DoomBuilder.Map
{
	/// <summary>A comment whose map element could not be found when the map was loaded. Kept with its last known position until it is attached again or removed.</summary>
	public sealed class DetachedComment
	{
		public string Kind { get; private set; } // "thing", "linedef", "sector" or "vertex"
		public Vector2D Position { get; private set; }
		public string Text { get; private set; }

		/// <summary>Set by Attach to Selection. The entry stays until the next save, which drops it only when an element still carries its text, so Undo loses nothing.</summary>
		public bool Attached { get; set; }

		public DetachedComment(string kind, Vector2D position, string text)
		{
			Kind = kind;
			Position = position;
			Text = text;
		}
	}

	/// <summary>Stores map element comments in the per-map .dbs settings. Binary map formats have no custom fields, so their comments live there; a UDMF map stores only its detached comments.</summary>
	public static class BinaryMapComments
	{
		#region ================== Constants

		public const string SECTION = "comments";
		public const int VERSION = 1;
		private const double EPSILON = 0.001;

		public const string KIND_THING = "thing";
		public const string KIND_LINEDEF = "linedef";
		public const string KIND_SECTOR = "sector";
		public const string KIND_VERTEX = "vertex";

		#endregion

		#region ================== Shared

		/// <summary>The comment text of an element, or null when it has none.</summary>
		public static string GetComment(MapElement e)
		{
			UniValue v;
			if(!e.Fields.TryGetValue(UniFields.CommentField, out v)) return null;
			string s = v.Value as string;
			return string.IsNullOrEmpty(s) ? null : s;
		}

		/// <summary>A map restored from the crash backup already carries its comments in its fields, which are newer than the .dbs, so only the detached ones are read.</summary>
		public static bool ShouldReadElements(bool maprestored)
		{
			return !maprestored;
		}

		/// <summary>True when a detached comment still needs a home: never attached, or attached and since undone or edited away.</summary>
		public static bool IsDetached(MapSet map, DetachedComment c)
		{
			return !c.Attached || !AnyCarries(map, c.Kind, c.Text);
		}

		private static bool AnyCarries(MapSet map, string kind, string text)
		{
			foreach(MapElement e in Elements(map, kind))
				if(GetComment(e) == text) return true;
			return false;
		}

		private static IEnumerable<MapElement> Elements(MapSet map, string kind)
		{
			switch(kind)
			{
				case KIND_THING: foreach(Thing t in map.Things) yield return t; break;
				case KIND_LINEDEF: foreach(Linedef l in map.Linedefs) yield return l; break;
				case KIND_SECTOR: foreach(Sector s in map.Sectors) yield return s; break;
				case KIND_VERTEX: foreach(Vertex v in map.Vertices) yield return v; break;
			}
		}

		/// <summary>Where an element's comment is shown when it is detached: thing or vertex position, linedef centre, sector bounding-box centre.</summary>
		public static Vector2D PositionOf(MapElement e)
		{
			if(e is Thing) return ((Thing)e).Position;
			if(e is Vertex) return ((Vertex)e).Position;
			if(e is Linedef) { Linedef l = (Linedef)e; return (l.Start.Position + l.End.Position) * 0.5; }
			if(e is Sector) return SectorCentre((Sector)e);
			return new Vector2D();
		}

		private static Vector2D SectorCentre(Sector s)
		{
			// From the sidedefs, not Sector.BBox, so it needs no Update
			double minx = double.MaxValue, miny = double.MaxValue, maxx = double.MinValue, maxy = double.MinValue;
			foreach(Sidedef sd in s.Sidedefs)
			{
				foreach(Vertex v in new[] { sd.Line.Start, sd.Line.End })
				{
					minx = Math.Min(minx, v.Position.x); maxx = Math.Max(maxx, v.Position.x);
					miny = Math.Min(miny, v.Position.y); maxy = Math.Max(maxy, v.Position.y);
				}
			}
			return minx > maxx ? new Vector2D() : new Vector2D((minx + maxx) * 0.5, (miny + maxy) * 0.5);
		}

		private static int StoredVersion(Configuration cfg)
		{
			IDictionary section = cfg.ReadSetting(SECTION, (IDictionary)null);
			if(section == null || !section.Contains("version")) return section == null ? 0 : VERSION;
			try { return Convert.ToInt32(section["version"], CultureInfo.InvariantCulture); }
			catch(Exception) { return int.MaxValue; }
		}

		#endregion

		#region ================== Write

		/// <summary>Rewrites the comments section from the map. A section from a newer build is left untouched.</summary>
		public static void Write(MapSet map, IList<DetachedComment> detached, Configuration cfg, bool udmf)
		{
			if(StoredVersion(cfg) > VERSION) return;
			cfg.DeleteSetting(SECTION);

			ListDictionary section = new ListDictionary();
			if(!udmf)
			{
				AddGroup(section, "things", map.Things, t => Fingerprint((Thing)t));
				AddGroup(section, "linedefs", map.Linedefs, l => Fingerprint((Linedef)l));
				AddGroup(section, "sectors", map.Sectors, s => Fingerprint((Sector)s));
				AddGroup(section, "vertices", map.Vertices, v => Fingerprint((Vertex)v));
			}

			ListDictionary group = new ListDictionary();
			if(detached != null)
			{
				foreach(DetachedComment c in detached)
				{
					if(!IsDetached(map, c)) continue;
					ListDictionary d = new ListDictionary();
					d.Add("kind", c.Kind);
					d.Add("x", c.Position.x);
					d.Add("y", c.Position.y);
					d.Add("text", c.Text);
					group.Add("c" + group.Count, d);
				}
			}
			if(group.Count > 0) section.Add("detached", group);

			if(section.Count == 0) return;
			ListDictionary root = new ListDictionary();
			root.Add("version", VERSION);
			foreach(DictionaryEntry de in section) root.Add(de.Key, de.Value);
			cfg.WriteSetting(SECTION, root);
		}

		private static void AddGroup<T>(ListDictionary section, string name, IEnumerable<T> elements, Func<MapElement, ListDictionary> fingerprint) where T : MapElement
		{
			ListDictionary group = new ListDictionary();
			foreach(T e in elements)
			{
				string text = GetComment(e);
				if(text == null) continue;
				ListDictionary d = fingerprint(e);
				d.Add("index", e.Index);
				d.Add("text", text);
				group.Add("c" + group.Count, d);
			}
			if(group.Count > 0) section.Add(name, group);
		}

		private static ListDictionary Fingerprint(Thing t)
		{
			ListDictionary d = new ListDictionary();
			d.Add("x", t.Position.x);
			d.Add("y", t.Position.y);
			d.Add("type", t.Type);
			return d;
		}

		private static ListDictionary Fingerprint(Linedef l)
		{
			ListDictionary d = new ListDictionary();
			d.Add("x1", l.Start.Position.x);
			d.Add("y1", l.Start.Position.y);
			d.Add("x2", l.End.Position.x);
			d.Add("y2", l.End.Position.y);
			return d;
		}

		private static ListDictionary Fingerprint(Sector s)
		{
			Vector2D c = SectorCentre(s);
			ListDictionary d = new ListDictionary();
			d.Add("floor", s.FloorHeight);
			d.Add("ceil", s.CeilHeight);
			d.Add("ftex", s.FloorTexture ?? "");
			d.Add("ctex", s.CeilTexture ?? "");
			d.Add("sides", s.Sidedefs.Count);
			d.Add("cx", c.x);
			d.Add("cy", c.y);
			return d;
		}

		private static ListDictionary Fingerprint(Vertex v)
		{
			ListDictionary d = new ListDictionary();
			d.Add("x", v.Position.x);
			d.Add("y", v.Position.y);
			return d;
		}

		#endregion

		#region ================== Read

		/// <summary>Attaches the stored comments to the map's elements and returns the ones that found no element. Never marks the map changed. With detachedonly (a UDMF or restored map) only the detached group is read.</summary>
		public static List<DetachedComment> Read(Configuration cfg, MapSet map, bool detachedonly)
		{
			List<DetachedComment> detached = new List<DetachedComment>();
			int version = StoredVersion(cfg);
			if(version == 0) return detached;
			if(version > VERSION)
			{
				General.WriteLogLine("Warning: the map's stored comments were written by a newer version (section version " + version + ") and are left unread.");
				return detached;
			}

			if(!detachedonly)
			{
				ReadGroup(cfg, "things", KIND_THING, map.Things, (e, d) => Near(((Thing)e).Position.x, d, "x") && Near(((Thing)e).Position.y, d, "y") && Int(d, "type") == ((Thing)e).Type,
					d => new Vector2D(Num(d, "x"), Num(d, "y")), detached);
				ReadGroup(cfg, "linedefs", KIND_LINEDEF, map.Linedefs, (e, d) => LineMatches((Linedef)e, d),
					d => new Vector2D((Num(d, "x1") + Num(d, "x2")) * 0.5, (Num(d, "y1") + Num(d, "y2")) * 0.5), detached);
				ReadGroup(cfg, "sectors", KIND_SECTOR, map.Sectors, (e, d) => SectorMatches((Sector)e, d),
					d => new Vector2D(Num(d, "cx"), Num(d, "cy")), detached);
				ReadGroup(cfg, "vertices", KIND_VERTEX, map.Vertices, (e, d) => Near(((Vertex)e).Position.x, d, "x") && Near(((Vertex)e).Position.y, d, "y"),
					d => new Vector2D(Num(d, "x"), Num(d, "y")), detached);
			}

			IDictionary group = cfg.ReadSetting(SECTION + ".detached", (IDictionary)null);
			if(group != null)
			{
				foreach(DictionaryEntry de in group)
				{
					IDictionary d = de.Value as IDictionary;
					if(d == null) continue;
					string text = Str(d, "text");
					string kind = Str(d, "kind");
					if(string.IsNullOrEmpty(text) || kind == null) continue;
					detached.Add(new DetachedComment(kind, new Vector2D(Num(d, "x"), Num(d, "y")), text));
				}
			}

			return detached;
		}

		private static void ReadGroup<T>(Configuration cfg, string name, string kind, ICollection<T> elements, Func<MapElement, IDictionary, bool> matches,
			Func<IDictionary, Vector2D> position, List<DetachedComment> detached) where T : MapElement
		{
			IDictionary group = cfg.ReadSetting(SECTION + "." + name, (IDictionary)null);
			if(group == null) return;

			List<T> list = new List<T>(elements);
			foreach(DictionaryEntry de in group)
			{
				IDictionary d = de.Value as IDictionary;
				if(d == null) continue;
				string text = Str(d, "text");
				if(string.IsNullOrEmpty(text)) continue;

				T target = null;
				int index = Int(d, "index");
				if(index >= 0 && index < list.Count && GetComment(list[index]) == null && SafeMatch(matches, list[index], d))
				{
					target = list[index];
				}
				else
				{
					// Index shifted: attach only to the single element that matches
					int found = 0;
					foreach(T e in list)
					{
						if(GetComment(e) != null || !SafeMatch(matches, e, d)) continue;
						target = e;
						if(++found > 1) break;
					}
					if(found != 1) target = null;
				}

				if(target != null) target.Fields[UniFields.CommentField] = new UniValue(UniversalType.String, text);
				else detached.Add(new DetachedComment(kind, position(d), text));
			}
		}

		private static bool SafeMatch(Func<MapElement, IDictionary, bool> matches, MapElement e, IDictionary d)
		{
			try { return matches(e, d); }
			catch(Exception) { return false; } // a malformed number never matches
		}

		private static bool LineMatches(Linedef l, IDictionary d)
		{
			Vector2D a = l.Start.Position, b = l.End.Position;
			bool forward = Near(a.x, d, "x1") && Near(a.y, d, "y1") && Near(b.x, d, "x2") && Near(b.y, d, "y2");
			return forward || (Near(b.x, d, "x1") && Near(b.y, d, "y1") && Near(a.x, d, "x2") && Near(a.y, d, "y2"));
		}

		private static bool SectorMatches(Sector s, IDictionary d)
		{
			if(Int(d, "floor") != s.FloorHeight || Int(d, "ceil") != s.CeilHeight || Int(d, "sides") != s.Sidedefs.Count) return false;
			if(!string.Equals(Str(d, "ftex") ?? "", s.FloorTexture ?? "", StringComparison.OrdinalIgnoreCase)) return false;
			if(!string.Equals(Str(d, "ctex") ?? "", s.CeilTexture ?? "", StringComparison.OrdinalIgnoreCase)) return false;
			Vector2D c = SectorCentre(s);
			return Near(c.x, d, "cx") && Near(c.y, d, "cy");
		}

		private static bool Near(double value, IDictionary d, string key)
		{
			return d.Contains(key) && Math.Abs(Num(d, key) - value) < EPSILON;
		}

		private static double Num(IDictionary d, string key)
		{
			// Configuration writes a whole double without a fraction, which reads back as an int
			if(!d.Contains(key)) return 0.0;
			try { return Convert.ToDouble(d[key], CultureInfo.InvariantCulture); }
			catch(Exception) { return double.NaN; }
		}

		private static int Int(IDictionary d, string key)
		{
			double v = Num(d, key);
			return d.Contains(key) && !double.IsNaN(v) ? (int)Math.Round(v) : int.MinValue;
		}

		private static string Str(IDictionary d, string key)
		{
			return d.Contains(key) ? d[key] as string : null;
		}

		#endregion
	}
}
