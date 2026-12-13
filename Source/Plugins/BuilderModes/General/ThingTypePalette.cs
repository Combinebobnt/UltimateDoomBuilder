using System;
using System.Collections.Generic;
using System.Linq;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Windows;

namespace CodeImp.DoomBuilder.BuilderModes
{
	// The Thing Type Palette action's ring: the map's recent and most used thing types, then the thing browser
	internal static class ThingTypePalette
	{
		internal const string BROWSE_LABEL = "Browse...";

		internal static List<int> Entries()
		{
			List<int> maptypes = new List<int>();
			foreach(Thing t in General.Map.Map.Things) maptypes.Add(t.Type);
			return ThingTypeHistory.WithMostUsed(General.Map.ThingTypeHistory.Entries, maptypes, ThingTypeHistory.CAPACITY);
		}

		private static string KnownTitle(int type)
		{
			ThingTypeInfo info = General.Map.Data.GetThingInfoEx(type);
			return info != null ? info.Title : null;
		}

		internal static string Title(int type)
		{
			return ThingTypeHistory.Labels(new[] { type }, KnownTitle)[0];
		}

		// current: where the browser starts. apply gets the chosen type, which is also recorded and made the default insert type
		internal static void Show(int current, Action<int> apply)
		{
			List<int> entries = Entries();
			if(entries.Count == 0)
			{
				Browse(current, apply);
				return;
			}
			List<string> labels = ThingTypeHistory.Labels(entries, KnownTitle);
			labels.Add(BROWSE_LABEL);
			General.Interface.ShowChoiceRing("Thing type", labels, index =>
			{
				if(index == entries.Count) Browse(current, apply);
				else Chosen(entries[index], apply);
			});
		}

		private static void Browse(int current, Action<int> apply)
		{
			int type;
			if(General.Interface.TryBrowseThingType(General.Interface, current, out type)) Chosen(type, apply);
		}

		private static void Chosen(int type, Action<int> apply)
		{
			if(type <= 0 || type < General.Map.FormatInterface.MinThingType || type > General.Map.FormatInterface.MaxThingType)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Thing type " + type + " can't be used in this map format.");
				return;
			}
			General.Map.ThingTypeHistory.Record(type);
			General.Settings.DefaultThingType = type;
			apply(type);
		}

		// Returns the things whose type changed; makes no undo level when none does
		internal static List<Thing> Retype(IEnumerable<Thing> things, int type)
		{
			List<Thing> changed = things.Where(t => t != null && !t.IsDisposed && t.Type != type).Distinct().ToList();
			string title = Title(type);
			if(changed.Count == 0)
			{
				General.Interface.DisplayStatus(StatusType.Info, "Already " + title + ".");
				return changed;
			}
			General.Map.UndoRedo.CreateUndo("Change thing type to " + title);
			foreach(Thing t in changed)
			{
				t.Type = type;
				t.UpdateConfiguration();
			}
			General.Map.IsChanged = true;
			General.Map.ThingsFilter.Update();
			General.Interface.DisplayStatus(StatusType.Action, "Changed " + changed.Count + (changed.Count == 1 ? " thing" : " things") + " to " + title + ".");
			return changed;
		}
	}
}
