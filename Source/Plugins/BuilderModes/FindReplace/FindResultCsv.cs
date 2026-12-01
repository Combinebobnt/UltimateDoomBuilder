#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// One exported row of the Find and Replace results
	public sealed class FindResultRow
	{
		#region ================== Variables

		private static readonly Regex titleprefix = new Regex(@"^(Thing|Linedef|Sidedef|Sector|Vertex)\s+\d+\s*", RegexOptions.CultureInvariant);

		public string Kind;
		public int Index;
		public string Summary;
		public double X;
		public double Y;
		public readonly List<KeyValuePair<string, string>> Fields = new List<KeyValuePair<string, string>>();

		#endregion

		#region ================== Methods

		public static string KindOf(object o)
		{
			if(o is Thing) return "Thing";
			if(o is Linedef) return "Linedef";
			if(o is Sidedef) return "Sidedef";
			if(o is Sector) return "Sector";
			if(o is Vertex) return "Vertex";
			return (o == null) ? string.Empty : o.GetType().Name;
		}

		// Finder titles start with "<Kind> <index>", which the Element and Index columns already show
		public static string SummaryOf(string title)
		{
			if(string.IsNullOrEmpty(title)) return string.Empty;
			string rest = titleprefix.Replace(title, string.Empty, 1);
			if(rest.Length > 1 && rest[0] == '(' && rest[rest.Length - 1] == ')' && rest.IndexOf('(', 1) < 0)
				rest = rest.Substring(1, rest.Length - 2);
			return rest;
		}

		public static FindResultRow FromElement(MapElement e, string summary)
		{
			FindResultRow r = new FindResultRow { Kind = KindOf(e), Index = e.Index, Summary = summary ?? string.Empty };
			Vector2D p = new Vector2D();

			if(e is Thing)
			{
				Thing t = (Thing)e;
				p = t.Position;
				r.Add("type", t.Type);
				r.Add("angle", t.AngleDoom);
				r.Add("tag", t.Tag);
				r.Add("action", t.Action);
			}
			else if(e is Linedef)
			{
				Linedef l = (Linedef)e;
				p = l.GetCenterPoint();
				r.Add("action", l.Action);
				r.Add("tag", l.Tag);
				r.Add("front sector", (l.Front != null && l.Front.Sector != null) ? l.Front.Sector.Index.ToString(CultureInfo.InvariantCulture) : string.Empty);
				r.Add("back sector", (l.Back != null && l.Back.Sector != null) ? l.Back.Sector.Index.ToString(CultureInfo.InvariantCulture) : string.Empty);
			}
			else if(e is Sidedef)
			{
				Sidedef sd = (Sidedef)e;
				if(sd.Line != null) p = sd.Line.GetCenterPoint();
				r.Add("line", (sd.Line != null) ? sd.Line.Index : -1);
				r.Add("side", sd.IsFront ? "front" : "back");
				r.Add("upper", sd.HighTexture);
				r.Add("middle", sd.MiddleTexture);
				r.Add("lower", sd.LowTexture);
			}
			else if(e is Sector)
			{
				Sector s = (Sector)e;
				p = SectorPoint(s);
				r.Add("floor height", s.FloorHeight);
				r.Add("ceiling height", s.CeilHeight);
				r.Add("brightness", s.Brightness);
				r.Add("tag", s.Tag);
				r.Add("floor flat", s.FloorTexture);
				r.Add("ceiling flat", s.CeilTexture);
			}
			else if(e is Vertex)
			{
				p = ((Vertex)e).Position;
			}

			r.X = p.x;
			r.Y = p.y;
			return r;
		}

		// The average of the sector's line ends: needs no cached bounding box
		private static Vector2D SectorPoint(Sector s)
		{
			double x = 0, y = 0;
			int count = 0;
			foreach(Sidedef sd in s.Sidedefs)
			{
				if(sd.Line == null) continue;
				x += sd.Line.Start.Position.x + sd.Line.End.Position.x;
				y += sd.Line.Start.Position.y + sd.Line.End.Position.y;
				count += 2;
			}
			return (count > 0) ? new Vector2D(x / count, y / count) : new Vector2D();
		}

		private void Add(string name, int value) { Fields.Add(new KeyValuePair<string, string>(name, value.ToString(CultureInfo.InvariantCulture))); }
		private void Add(string name, string value) { Fields.Add(new KeyValuePair<string, string>(name, value ?? string.Empty)); }

		#endregion
	}

	// Writes results as RFC 4180 CSV: one header of the base columns plus every field name in first-seen order
	public static class FindResultCsv
	{
		public static readonly string[] BaseColumns = { "kind", "index", "summary", "x", "y" };

		public static void Write(IEnumerable<FindResultRow> rows, TextWriter writer)
		{
			List<FindResultRow> list = new List<FindResultRow>(rows);
			List<string> fieldnames = new List<string>();
			HashSet<string> seen = new HashSet<string>();
			foreach(FindResultRow r in list)
				foreach(KeyValuePair<string, string> f in r.Fields)
					if(seen.Add(f.Key)) fieldnames.Add(f.Key);

			List<string> header = new List<string>(BaseColumns);
			header.AddRange(fieldnames);
			WriteLine(writer, header);

			foreach(FindResultRow r in list)
			{
				Dictionary<string, string> values = new Dictionary<string, string>();
				foreach(KeyValuePair<string, string> f in r.Fields) values[f.Key] = f.Value;

				List<string> cells = new List<string>
				{
					r.Kind ?? string.Empty,
					r.Index.ToString(CultureInfo.InvariantCulture),
					r.Summary ?? string.Empty,
					r.X.ToString("0.###", CultureInfo.InvariantCulture),
					r.Y.ToString("0.###", CultureInfo.InvariantCulture),
				};
				foreach(string name in fieldnames)
				{
					string v;
					cells.Add(values.TryGetValue(name, out v) ? v : string.Empty);
				}
				WriteLine(writer, cells);
			}
		}

		// Writes beside the target, then swaps it in, so a failed export never leaves a half-written file
		public static void WriteFile(IEnumerable<FindResultRow> rows, string path)
		{
			string full = Path.GetFullPath(path);
			string temp = Path.Combine(Path.GetDirectoryName(full), "." + Path.GetFileName(full) + "." + Guid.NewGuid().ToString("N") + ".tmp");
			try
			{
				using(StreamWriter w = new StreamWriter(temp, false, new UTF8Encoding(false)))
					Write(rows, w);
				if(File.Exists(full))
					File.Replace(temp, full, null);
				else
					File.Move(temp, full);
			}
			finally
			{
				if(File.Exists(temp)) File.Delete(temp);
			}
		}

		public static string Quote(string cell)
		{
			if(cell == null) return string.Empty;
			if(cell.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0) return cell;
			return "\"" + cell.Replace("\"", "\"\"") + "\"";
		}

		private static void WriteLine(TextWriter writer, IEnumerable<string> cells)
		{
			bool first = true;
			foreach(string c in cells)
			{
				if(!first) writer.Write(',');
				writer.Write(Quote(c));
				first = false;
			}
			writer.Write("\r\n");
		}
	}
}
