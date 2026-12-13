#region ================== Namespaces

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.Config
{
	// What the radial menu opened on; the highlighted object decides it, never the selection
	public enum RadialTargetKind
	{
		Wall,
		Flat,
		Thing,
		None
	}

	public sealed class RadialSlice
	{
		// Full action name, e.g. buildermodes_resettexture
		public string Action;

		// Short wedge label; null or empty shows the action title
		public string Label;

		public RadialSlice(string action, string label = null)
		{
			Action = action;
			Label = label;
		}

		public RadialSlice Clone() { return new RadialSlice(Action, Label); }
	}

	// radialmenu { <kind> { slice<N> { action = "..."; label = "..."; } } }
	// A missing ring means the shipped defaults; a present, empty ring stays empty.
	public static class RadialMenuSettings
	{
		#region ================== Constants

		public const string SETTING = "radialmenu";
		public const int MAX_SLICES = 12;
		private const string SLICE_PREFIX = "slice";

		public static readonly RadialTargetKind[] Kinds = { RadialTargetKind.Wall, RadialTargetKind.Flat, RadialTargetKind.Thing, RadialTargetKind.None };

		#endregion

		#region ================== Shipped defaults

		private static readonly Dictionary<RadialTargetKind, RadialSlice[]> defaults = new Dictionary<RadialTargetKind, RadialSlice[]>
		{
			{ RadialTargetKind.Wall, new[] {
				new RadialSlice("buildermodes_visualautoalign", "Align X+Y"),
				new RadialSlice("buildermodes_visualautoalignx", "Align X"),
				new RadialSlice("buildermodes_visualautoaligny", "Align Y"),
				new RadialSlice("buildermodes_visualautoaligntoselection", "Align to Sel"),
				new RadialSlice("buildermodes_visualfittextures", "Fit..."),
				new RadialSlice("buildermodes_resettexture", "Reset UV"),
				new RadialSlice("buildermodes_togglelowerunpegged", "Lower Unpeg"),
				new RadialSlice("buildermodes_texturepalette", "Palette"),
				new RadialSlice("buildermodes_fliplinedefs", "Flip"),
				new RadialSlice("buildermodes_splitlinedefsmiddle", "Split Mid"),
				new RadialSlice("buildermodes_alignfloortofront", "Floor to Line"),
				new RadialSlice("buildermodes_alignceilingtofront", "Ceil to Line"),
			} },
			{ RadialTargetKind.Flat, new[] {
				new RadialSlice("buildermodes_raisesector8", "Raise 8"),
				new RadialSlice("buildermodes_lowersector8", "Lower 8"),
				new RadialSlice("buildermodes_raisesectortonearest", "Raise to Adj"),
				new RadialSlice("buildermodes_lowersectortonearest", "Lower to Adj"),
				new RadialSlice("buildermodes_resetslope", "Reset Slope"),
				new RadialSlice("buildermodes_raisebrightness8", "Bright +8"),
				new RadialSlice("buildermodes_texturepalette", "Palette"),
				new RadialSlice("buildermodes_makedoor", "Door"),
				new RadialSlice("buildermodes_joinsectors", "Join"),
				new RadialSlice("buildermodes_gradientfloors", "Floor Gradient"),
				new RadialSlice("buildermodes_thingtypepalette", "Thing..."),
				new RadialSlice("buildermodes_flooralignmode", "Align Mode"),
			} },
			{ RadialTargetKind.Thing, new[] {
				new RadialSlice("buildermodes_rotateclockwise", "Rotate CW"),
				new RadialSlice("buildermodes_rotatecounterclockwise", "Rotate CCW"),
				new RadialSlice("buildermodes_raisesector8", "Raise 8"),
				new RadialSlice("buildermodes_lowersector8", "Lower 8"),
				new RadialSlice("buildermodes_thingaligntowall", "To Wall"),
				new RadialSlice("buildermodes_thinglookatcursor", "Look At Cursor"),
				new RadialSlice("buildermodes_lookthroughthing", "Look Through"),
				new RadialSlice("buildermodes_copyproperties", "Copy Props"),
				new RadialSlice("buildermodes_pasteproperties", "Paste Props"),
				new RadialSlice("buildermodes_thingtypepalette", "Type..."),
			} },
			{ RadialTargetKind.None, new[] {
				new RadialSlice("builder_undo", "Undo"),
				new RadialSlice("builder_redo", "Redo"),
				new RadialSlice("builder_clearselection", "Clear Sel"),
				new RadialSlice("builder_insertpreviousprefab", "Last Prefab"),
				new RadialSlice("builder_testmapfromview", "Test Here"),
				new RadialSlice("builder_gztogglelights", "Lights"),
				new RadialSlice("builder_opencommandpalette", "Commands"),
				new RadialSlice("buildermodes_thingtypepalette", "Thing..."),
				new RadialSlice("builder_insertrecentprefab", "Prefabs..."),
				new RadialSlice("buildermodes_toggle2dcursorpivot", "2D Pivot"),
			} },
		};

		// A fresh copy of the shipped ring
		public static List<RadialSlice> Defaults(RadialTargetKind kind)
		{
			List<RadialSlice> result = new List<RadialSlice>();
			foreach(RadialSlice s in defaults[kind]) result.Add(s.Clone());
			return result;
		}

		#endregion

		#region ================== Names

		public static string ConfigKey(RadialTargetKind kind)
		{
			switch(kind)
			{
				case RadialTargetKind.Wall: return "wall";
				case RadialTargetKind.Flat: return "flat";
				case RadialTargetKind.Thing: return "thing";
				default: return "none";
			}
		}

		public static string DisplayName(RadialTargetKind kind)
		{
			switch(kind)
			{
				case RadialTargetKind.Wall: return "Wall";
				case RadialTargetKind.Flat: return "Floor / ceiling";
				case RadialTargetKind.Thing: return "Thing";
				default: return "Nothing targeted";
			}
		}

		public static RadialTargetKind KindOf(object highlighted)
		{
			if(highlighted is Linedef || highlighted is Sidedef) return RadialTargetKind.Wall;
			// Visual mode reports a picked floor or ceiling as its VisualSector
			if(highlighted is Sector || highlighted is VisualModes.VisualSector) return RadialTargetKind.Flat;
			if(highlighted is Thing) return RadialTargetKind.Thing;
			return RadialTargetKind.None;
		}

		#endregion

		#region ================== Reading / writing

		// Null when the ring isn't stored (use the defaults)
		public static List<RadialSlice> ReadRing(Configuration config, RadialTargetKind kind)
		{
			IDictionary block = config.ReadSettingObject(SETTING, null) as IDictionary;
			if(block == null || !block.Contains(ConfigKey(kind))) return null;
			List<RadialSlice> result = new List<RadialSlice>();
			IDictionary ring = block[ConfigKey(kind)] as IDictionary;
			if(ring == null)
			{
				General.WriteLogLine("Ignoring radial menu ring \"" + ConfigKey(kind) + "\": expected a block of slices; using the default slices");
				return null;
			}

			SortedList<int, RadialSlice> slices = new SortedList<int, RadialSlice>();
			foreach(DictionaryEntry de in ring)
			{
				string key = de.Key.ToString();
				int index;
				IDictionary entry = de.Value as IDictionary;
				string action = (entry != null && entry.Contains("action")) ? entry["action"] as string : null;
				if(!key.StartsWith(SLICE_PREFIX, StringComparison.Ordinal)
					|| !int.TryParse(key.Substring(SLICE_PREFIX.Length), NumberStyles.None, CultureInfo.InvariantCulture, out index)
					|| slices.ContainsKey(index) || string.IsNullOrEmpty(action))
				{
					General.WriteLogLine("Ignoring radial menu entry \"" + ConfigKey(kind) + "." + key + "\": expected slice<N> { action = \"...\"; }");
					continue;
				}
				string label = entry.Contains("label") ? entry["label"] as string : null;
				slices.Add(index, new RadialSlice(action, string.IsNullOrEmpty(label) ? null : label));
			}

			result.AddRange(slices.Values);
			if(result.Count > MAX_SLICES)
			{
				General.WriteLogLine("Radial menu ring \"" + ConfigKey(kind) + "\" has " + result.Count + " slices; keeping the first " + MAX_SLICES);
				result.RemoveRange(MAX_SLICES, result.Count - MAX_SLICES);
			}
			return result;
		}

		// Writes only the stored rings (non-null); titleof gives an action's title, so a label equal to it isn't written
		public static void WriteRings(Configuration config, IDictionary<RadialTargetKind, List<RadialSlice>> rings, Func<string, string> titleof)
		{
			ListDictionary block = new ListDictionary();
			foreach(RadialTargetKind kind in Kinds)
			{
				List<RadialSlice> ring;
				if(!rings.TryGetValue(kind, out ring) || ring == null) continue;
				ListDictionary entries = new ListDictionary();
				int count = 0;
				foreach(RadialSlice slice in ring)
				{
					if(count == MAX_SLICES) break;
					if(slice == null || string.IsNullOrEmpty(slice.Action)) continue;
					ListDictionary entry = new ListDictionary();
					entry.Add("action", slice.Action);
					string title = titleof != null ? titleof(slice.Action) : null;
					if(!string.IsNullOrEmpty(slice.Label) && slice.Label != title) entry.Add("label", slice.Label);
					entries.Add(SLICE_PREFIX + (++count).ToString(CultureInfo.InvariantCulture), entry);
				}
				block.Add(ConfigKey(kind), entries);
			}
			config.DeleteSetting(SETTING);
			if(block.Count > 0) config.WriteSetting(SETTING, block);
		}

		#endregion
	}

	// The Preferences tab's working copy of the rings: editing a ring makes it stored, Reset makes it default again
	public sealed class RadialRingsModel
	{
		private readonly Dictionary<RadialTargetKind, List<RadialSlice>> rings = new Dictionary<RadialTargetKind, List<RadialSlice>>();
		private readonly Dictionary<RadialTargetKind, bool> stored = new Dictionary<RadialTargetKind, bool>();

		public RadialRingsModel(IDictionary<RadialTargetKind, List<RadialSlice>> current)
		{
			foreach(RadialTargetKind kind in RadialMenuSettings.Kinds)
			{
				List<RadialSlice> ring;
				bool has = current != null && current.TryGetValue(kind, out ring) && ring != null;
				stored[kind] = has;
				rings[kind] = has ? current[kind].ConvertAll(s => s.Clone()) : RadialMenuSettings.Defaults(kind);
			}
		}

		// Actions that can sit in a ring: everything but held input and the menu itself
		public static bool IsPoolAction(string name)
		{
			return !string.IsNullOrEmpty(name) && name != Windows.MainForm.RADIAL_MENU_ACTION && !Macros.MacroRecording.HeldInputActions.Contains(name);
		}

		public IList<RadialSlice> Ring(RadialTargetKind kind) { return rings[kind].AsReadOnly(); }

		public bool IsStored(RadialTargetKind kind) { return stored[kind]; }

		public bool CanAdd(RadialTargetKind kind) { return rings[kind].Count < RadialMenuSettings.MAX_SLICES; }

		public bool Add(RadialTargetKind kind, string action)
		{
			if(!CanAdd(kind) || !IsPoolAction(action)) return false;
			rings[kind].Add(new RadialSlice(action));
			stored[kind] = true;
			return true;
		}

		public void Remove(RadialTargetKind kind, int index)
		{
			if(index < 0 || index >= rings[kind].Count) return;
			rings[kind].RemoveAt(index);
			stored[kind] = true;
		}

		// Returns the slice's new index
		public int Move(RadialTargetKind kind, int index, int delta)
		{
			List<RadialSlice> ring = rings[kind];
			int target = index + delta;
			if(index < 0 || index >= ring.Count || target < 0 || target >= ring.Count) return index;
			RadialSlice slice = ring[index];
			ring.RemoveAt(index);
			ring.Insert(target, slice);
			stored[kind] = true;
			return target;
		}

		public void SetLabel(RadialTargetKind kind, int index, string label)
		{
			if(index < 0 || index >= rings[kind].Count) return;
			string value = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
			if(rings[kind][index].Label == value) return;
			rings[kind][index].Label = value;
			stored[kind] = true;
		}

		public void Reset(RadialTargetKind kind)
		{
			rings[kind] = RadialMenuSettings.Defaults(kind);
			stored[kind] = false;
		}

		// For ProgramConfiguration.RadialRings: null for every ring left at the defaults
		public Dictionary<RadialTargetKind, List<RadialSlice>> Result()
		{
			Dictionary<RadialTargetKind, List<RadialSlice>> result = new Dictionary<RadialTargetKind, List<RadialSlice>>();
			foreach(RadialTargetKind kind in RadialMenuSettings.Kinds)
				result[kind] = stored[kind] ? rings[kind].ConvertAll(s => s.Clone()) : null;
			return result;
		}
	}
}
