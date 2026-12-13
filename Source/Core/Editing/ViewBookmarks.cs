#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.VisualModes;

#endregion

namespace CodeImp.DoomBuilder.Editing
{
	public enum ViewBookmarkKind { View2D, VisualCamera }

	public enum ViewBookmarkRoute { InPlace, SwitchToVisual, SwitchToClassic, Unavailable }

	// A saved place: a 2D view (centre and zoom) or a Visual mode camera (position and both angles)
	public sealed class ViewBookmark
	{
		public string Name;
		public ViewBookmarkKind Kind;
		public int Slot; // 0 = none, else 1 to ViewBookmarks.SLOTS
		public Vector3D Position; // z unused for a 2D view
		public double Scale; // 2D only
		public double AngleXY; // Visual only, radians
		public double AngleZ; // Visual only, radians

		public ViewBookmark Clone() { return (ViewBookmark)MemberwiseClone(); }

		public bool IsFinite()
		{
			return Finite(Position.x) && Finite(Position.y) && Finite(Position.z)
				&& Finite(Scale) && Finite(AngleXY) && Finite(AngleZ);
		}

		public string KindText { get { return Kind == ViewBookmarkKind.View2D ? "2D" : "Visual"; } }

		// Also refuses magnitudes the .dbs writer would print in exponent form
		internal static bool Finite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v) && Math.Abs(v) < 1e9; }
	}

	// Per-map named views, saved in the .dbs. Not part of undo, and changes don't mark the map changed.
	public sealed class ViewBookmarks
	{
		#region ================== Constants

		public const int SLOTS = 10;
		public const int MAX_NAME = 64;
		public const int MAX_COUNT = 100;
		private const int DECIMALS = 4;

		#endregion

		#region ================== Variables

		private readonly List<ViewBookmark> list = new List<ViewBookmark>();
		private int version;

		#endregion

		#region ================== Properties

		public int Count { get { return list.Count; } }
		public ViewBookmark this[int index] { get { return list[index]; } }

		// Bumped on every change, including config reads that raise no Changed event
		public int Version { get { return version; } }

		#endregion

		#region ================== Events

		public event EventHandler Changed;

		#endregion

		#region ================== Methods

		public List<ViewBookmark> CloneList()
		{
			List<ViewBookmark> result = new List<ViewBookmark>(list.Count);
			foreach(ViewBookmark b in list) result.Add(b.Clone());
			return result;
		}

		public static string CleanName(string name, string fallback)
		{
			string n = (name ?? string.Empty).Trim();
			if(n.Length > MAX_NAME) n = n.Substring(0, MAX_NAME).Trim();
			return n.Length > 0 ? n : fallback;
		}

		// False at the cap. The bookmark is stored as given (its name cleaned, its slot taken from any holder).
		public bool Add(ViewBookmark b)
		{
			if(b == null || list.Count >= MAX_COUNT) return false;
			b.Name = CleanName(b.Name, "Bookmark");
			int slot = (b.Slot >= 1 && b.Slot <= SLOTS) ? b.Slot : 0;
			b.Slot = 0;
			list.Add(b);
			if(slot != 0) TakeSlot(list.Count - 1, slot);
			Bump();
			return true;
		}

		public void RemoveAt(int index)
		{
			list.RemoveAt(index);
			Bump();
		}

		public bool Move(int index, int delta)
		{
			int target = index + delta;
			if(index < 0 || index >= list.Count || target < 0 || target >= list.Count || delta == 0) return false;
			ViewBookmark b = list[index];
			list.RemoveAt(index);
			list.Insert(target, b);
			Bump();
			return true;
		}

		public void Rename(int index, string name)
		{
			list[index].Name = CleanName(name, list[index].Name);
			Bump();
		}

		public void SetSlot(int index, int slot)
		{
			if(slot < 1 || slot > SLOTS) slot = 0;
			if(slot == 0) list[index].Slot = 0;
			else TakeSlot(index, slot);
			Bump();
		}

		public ViewBookmark FindSlot(int slot)
		{
			if(slot < 1 || slot > SLOTS) return null;
			foreach(ViewBookmark b in list) if(b.Slot == slot) return b;
			return null;
		}

		// Saves a view to a slot: an empty slot makes "Bookmark N", a used one keeps its name and place
		// in the list and takes the new view. Null at the cap or for a bad slot; else the stored bookmark.
		public ViewBookmark StoreSlot(int slot, ViewBookmark view)
		{
			if(slot < 1 || slot > SLOTS || view == null) return null;
			ViewBookmark holder = FindSlot(slot);
			if(holder == null)
			{
				if(list.Count >= MAX_COUNT) return null;
				holder = new ViewBookmark { Name = "Bookmark " + slot, Slot = slot };
				list.Add(holder);
			}
			holder.Kind = view.Kind;
			holder.Position = view.Position;
			holder.Scale = view.Scale;
			holder.AngleXY = view.AngleXY;
			holder.AngleZ = view.AngleZ;
			Bump();
			return holder;
		}

		// Replaces the whole list (the manager's commit). Entries are cloned and cleaned like Add.
		public void ReplaceAll(IEnumerable<ViewBookmark> items)
		{
			list.Clear();
			foreach(ViewBookmark src in items)
			{
				if(list.Count >= MAX_COUNT) break;
				ViewBookmark b = src.Clone();
				b.Name = CleanName(b.Name, "Bookmark");
				int slot = b.Slot;
				b.Slot = 0;
				list.Add(b);
				if(slot >= 1 && slot <= SLOTS && FindSlot(slot) == null) b.Slot = slot;
			}
			Bump();
		}

		public static ViewBookmarkRoute RecallRoute(ViewBookmarkKind kind, bool inClassic, bool inVisual)
		{
			if(kind == ViewBookmarkKind.View2D)
			{
				if(inClassic) return ViewBookmarkRoute.InPlace;
				if(inVisual) return ViewBookmarkRoute.SwitchToClassic;
			}
			else
			{
				if(inVisual) return ViewBookmarkRoute.InPlace;
				if(inClassic) return ViewBookmarkRoute.SwitchToVisual;
			}
			return ViewBookmarkRoute.Unavailable;
		}

		public static double ClampScale(double scale)
		{
			if(scale < ClassicMode.SCALE_MIN) return ClassicMode.SCALE_MIN;
			if(scale > ClassicMode.SCALE_MAX) return ClassicMode.SCALE_MAX;
			return scale;
		}

		public static double ClampAngleZ(double a)
		{
			if(a < VisualCamera.MAX_ANGLEZ_LOW) return VisualCamera.MAX_ANGLEZ_LOW;
			if(a > VisualCamera.MAX_ANGLEZ_HIGH) return VisualCamera.MAX_ANGLEZ_HIGH;
			return a;
		}

		internal void WriteToConfig(Configuration cfg, string path)
		{
			cfg.DeleteSetting(path);
			int i = 0;
			foreach(ViewBookmark b in list)
			{
				if(!b.IsFinite()) continue;
				string p = path + ".bookmark" + i + ".";
				cfg.WriteSetting(p + "name", b.Name);
				cfg.WriteSetting(p + "kind", b.Kind == ViewBookmarkKind.View2D ? "2d" : "visual");
				if(b.Slot >= 1 && b.Slot <= SLOTS) cfg.WriteSetting(p + "slot", b.Slot);
				cfg.WriteSetting(p + "x", Round(b.Position.x));
				cfg.WriteSetting(p + "y", Round(b.Position.y));
				if(b.Kind == ViewBookmarkKind.View2D)
				{
					cfg.WriteSetting(p + "scale", (float)ClampScale(b.Scale));
				}
				else
				{
					cfg.WriteSetting(p + "z", Round(b.Position.z));
					cfg.WriteSetting(p + "anglexy", Round(b.AngleXY));
					cfg.WriteSetting(p + "anglez", Round(b.AngleZ));
				}
				i++;
			}
		}

		// Never throws (it runs inside map open) and raises no Changed event: this runs mid map load or switch
		internal void ReadFromConfig(Configuration cfg, string path)
		{
			list.Clear();
			for(int i = 0; ; i++)
			{
				string p = path + ".bookmark" + i;
				bool exists;
				try { exists = cfg.SettingExists(p); } catch(Exception) { exists = false; }
				if(!exists) break;
				try
				{
					ViewBookmark b = ReadEntry(cfg, p + ".");
					if(b != null && list.Count < MAX_COUNT)
					{
						if(b.Slot != 0 && FindSlot(b.Slot) != null) b.Slot = 0;
						list.Add(b);
					}
				}
				catch(Exception) { }
			}
			version++;
		}

		private static ViewBookmark ReadEntry(Configuration cfg, string p)
		{
			object kindobj = cfg.ReadSettingObject(p + "kind", null);
			string kind = kindobj as string;
			ViewBookmark b = new ViewBookmark();
			if(kind == "2d") b.Kind = ViewBookmarkKind.View2D;
			else if(kind == "visual") b.Kind = ViewBookmarkKind.VisualCamera;
			else return null;

			double x, y;
			if(!ReadNumber(cfg, p + "x", out x) || !ReadNumber(cfg, p + "y", out y)) return null;

			if(b.Kind == ViewBookmarkKind.View2D)
			{
				double scale;
				if(!ReadNumber(cfg, p + "scale", out scale)) return null;
				b.Position = new Vector3D(x, y, 0);
				b.Scale = ClampScale(scale);
			}
			else
			{
				double z, axy, az;
				if(!ReadNumber(cfg, p + "z", out z) || !ReadNumber(cfg, p + "anglexy", out axy) || !ReadNumber(cfg, p + "anglez", out az)) return null;
				b.Position = new Vector3D(x, y, z);
				b.AngleXY = Angle2D.Normalized(axy % Angle2D.PI2); // Normalized loops per turn
				b.AngleZ = ClampAngleZ(az);
			}

			b.Name = CleanName(cfg.ReadSettingObject(p + "name", null) as string, "Bookmark");

			double slot;
			if(ReadNumber(cfg, p + "slot", out slot) && slot >= 1 && slot <= SLOTS && slot == Math.Floor(slot)) b.Slot = (int)slot;
			return b;
		}

		// Numeric primitives only: the parser stores "64.0" as an int, and a string or structure is refused
		private static bool ReadNumber(Configuration cfg, string key, out double value)
		{
			value = double.NaN;
			object o = cfg.ReadSettingObject(key, null);
			if(o == null || o is bool || o is char || !o.GetType().IsPrimitive) return false;
			value = Convert.ToDouble(o, System.Globalization.CultureInfo.InvariantCulture);
			return ViewBookmark.Finite(value);
		}

		// .NET's general format switches to exponent form below 1e-4, which the .dbs parser can't read
		private static double Round(double v)
		{
			double r = Math.Round(v, DECIMALS);
			return r == 0 ? 0.0 : r;
		}

		private void TakeSlot(int index, int slot)
		{
			foreach(ViewBookmark b in list) if(b.Slot == slot) b.Slot = 0;
			list[index].Slot = slot;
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
