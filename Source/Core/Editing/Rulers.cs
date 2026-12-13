#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.Editing
{
	// A measurement between two fixed map points
	public struct Ruler
	{
		public readonly Vector2D Start;
		public readonly Vector2D End;

		public Ruler(Vector2D start, Vector2D end)
		{
			Start = start;
			End = end;
		}
	}

	// Per-map rulers drawn in every classic mode. Saved in the .dbs, not part of undo history,
	// and changes don't mark the map changed.
	public sealed class Rulers
	{
		#region ================== Constants

		public const int MAX_RULERS = 256;

		#endregion

		#region ================== Variables

		private readonly List<Ruler> list = new List<Ruler>();
		private readonly ReadOnlyCollection<Ruler> view;
		private int version;

		#endregion

		#region ================== Properties

		public IList<Ruler> Items { get { return view; } }
		public int Count { get { return list.Count; } }

		// Bumped on every change, including config reads that raise no Changed event
		public int Version { get { return version; } }

		#endregion

		#region ================== Events

		public event EventHandler Changed;

		#endregion

		#region ================== Constructor

		public Rulers()
		{
			view = list.AsReadOnly();
		}

		#endregion

		#region ================== Methods

		// Adds a ruler rounded to the current map format's vertex precision.
		// False when it is zero-length, non-finite or at the cap.
		public bool Add(Vector2D start, Vector2D end)
		{
			int decimals = (General.Map != null && General.Map.FormatInterface != null) ? General.Map.FormatInterface.VertexDecimals : 3;
			return Add(start, end, decimals);
		}

		internal bool Add(Vector2D start, Vector2D end, int decimals)
		{
			if(list.Count >= MAX_RULERS) return false;
			Vector2D s = new Vector2D(Math.Round(start.x, decimals), Math.Round(start.y, decimals));
			Vector2D e = new Vector2D(Math.Round(end.x, decimals), Math.Round(end.y, decimals));
			if(!Valid(s, e)) return false;
			list.Add(new Ruler(s, e));
			Bump();
			return true;
		}

		// Removes the newest ruler whose segment lies within range of pos. False if none does.
		public bool RemoveAt(Vector2D pos, double range)
		{
			int index = FindAt(pos, range);
			if(index < 0) return false;
			list.RemoveAt(index);
			Bump();
			return true;
		}

		// Index of the newest ruler whose segment lies within range of pos, or -1
		public int FindAt(Vector2D pos, double range)
		{
			double rangesq = range * range;
			for(int i = list.Count - 1; i >= 0; i--)
			{
				if(Line2D.GetDistanceToLineSq(list[i].Start, list[i].End, pos, true) <= rangesq) return i;
			}
			return -1;
		}

		public void Clear()
		{
			list.Clear();
			Bump();
		}

		// Readout shared by the map labels and Measure mode: "L:189; A:32", plus "; F:+64" for a floor
		// difference. Same wording and rounding as Draw Lines' length label.
		public static string FormatLabel(Vector2D start, Vector2D end, double? floordelta)
		{
			Vector2D delta = end - start;
			int displayangle = (int)Math.Round(Angle2D.RadToDeg(delta.GetAngle()));
			string text = "L:" + delta.GetLength().ToString("0", CultureInfo.InvariantCulture) + "; A:" + displayangle;
			if(floordelta.HasValue)
			{
				string f = floordelta.Value.ToString("0.##", CultureInfo.InvariantCulture);
				if(f != "0" && f != "-0") text += "; F:" + (floordelta.Value > 0 ? "+" : "") + f;
			}
			return text;
		}

		// End minus start floor height, or null when either end is outside every sector
		public static double? FloorDelta(Vector2D start, Vector2D end)
		{
			if(General.Map == null || General.Map.Map == null) return null;
			double? a = FloorHeightAt(SamplePoint(start, end));
			double? b = FloorHeightAt(SamplePoint(end, start));
			if(!a.HasValue || !b.HasValue) return null;
			return b.Value - a.Value;
		}

		// Nudged toward the other end so an end snapped to a vertex or line reads the sector the ruler runs through
		private static Vector2D SamplePoint(Vector2D p, Vector2D other)
		{
			Vector2D d = other - p;
			double len = d.GetLength();
			if(len <= 0) return p;
			return p + d * (Math.Min(0.5, len * 0.5) / len);
		}

		private static double? FloorHeightAt(Vector2D p)
		{
			Sector s = General.Map.Map.GetSectorByCoordinates(p);
			if(s == null) return null;
			if(s.FloorSlope.GetLengthSq() > 0 && !double.IsNaN(s.FloorSlopeOffset / s.FloorSlope.z))
				return new Plane(s.FloorSlope, s.FloorSlopeOffset).GetZ(p);
			return s.FloorHeight;
		}

		internal void WriteToConfig(Configuration cfg, string path)
		{
			cfg.DeleteSetting(path);
			for(int i = 0; i < list.Count; i++)
			{
				string p = path + ".ruler" + i + ".";
				cfg.WriteSetting(p + "x1", Round(list[i].Start.x));
				cfg.WriteSetting(p + "y1", Round(list[i].Start.y));
				cfg.WriteSetting(p + "x2", Round(list[i].End.x));
				cfg.WriteSetting(p + "y2", Round(list[i].End.y));
			}
		}

		// Never throws (it runs inside map open) and raises no Changed event: this runs mid map load or switch
		internal void ReadFromConfig(Configuration cfg, string path)
		{
			list.Clear();
			// The writer numbers entries without gaps, so the first missing one ends the list
			for(int i = 0; list.Count < MAX_RULERS; i++)
			{
				string p = path + ".ruler" + i;
				bool exists;
				try { exists = cfg.SettingExists(p); } catch(Exception) { exists = false; }
				if(!exists) break;
				try
				{
					double x1, y1, x2, y2;
					if(!ReadNumber(cfg, p + ".x1", out x1) || !ReadNumber(cfg, p + ".y1", out y1)
						|| !ReadNumber(cfg, p + ".x2", out x2) || !ReadNumber(cfg, p + ".y2", out y2)) continue;
					Vector2D s = new Vector2D(x1, y1), e = new Vector2D(x2, y2);
					if(Valid(s, e)) list.Add(new Ruler(s, e));
				}
				catch(Exception) { }
			}
			version++;
		}

		// Numeric primitives only: the parser stores "64.0" as an int, and a string or structure is refused
		private static bool ReadNumber(Configuration cfg, string key, out double value)
		{
			value = double.NaN;
			object o = cfg.ReadSettingObject(key, null);
			if(o == null || o is bool || o is char || !o.GetType().IsPrimitive) return false;
			value = Round(Convert.ToDouble(o, CultureInfo.InvariantCulture));
			return Finite(value);
		}

		// .NET's general format switches to exponent form below 1e-4, which the .dbs parser can't read
		private static double Round(double v)
		{
			double r = Math.Round(v, 4);
			return r == 0 ? 0.0 : r;
		}

		// Also refuses magnitudes the .dbs writer would print in exponent form
		private static bool Finite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v) && Math.Abs(v) < 1e9; }

		private static bool Valid(Vector2D s, Vector2D e)
		{
			return Finite(s.x) && Finite(s.y) && Finite(e.x) && Finite(e.y) && s != e;
		}

		private void Bump()
		{
			version++;
			EventHandler handler = Changed;
			if(handler != null) handler(this, EventArgs.Empty);
		}

		#endregion
	}
}
