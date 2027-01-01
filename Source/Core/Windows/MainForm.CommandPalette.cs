#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.Controls;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// The command palette's view of the editor: one row per action, the same availability check for drawing
	// and running, and the dispatch, focus and mouse capture the palette needs
	partial class MainForm : ICommandPaletteHost
	{
		#region ================== Constants

		internal const string PALETTE_ACTION = "builder_opencommandpalette";
		internal const string REASON_NO_MAP = "Open a map first";
		internal const string REASON_MODE = "Not available in this mode";
		internal const string REASON_CONTEXT = "Unavailable in the current context";

		#endregion

		#region ================== Menu routes

		// A menu item tagged with an action, with its parents from the menu bar down
		internal sealed class MenuRoute
		{
			public ToolStripMenuItem Item;
			public List<ToolStripMenuItem> Parents = new List<ToolStripMenuItem>();

			// Shown: the item and every parent are meant to be visible, read without opening any drop-down
			public bool Reachable { get { return Item.Available && Parents.All(p => p.Available); } }
			public bool Runnable { get { return Reachable && Item.Enabled && Parents.All(p => p.Enabled); } }
			public string Path { get { return string.Join(" > ", Parents.Select(p => CleanMenuCaption(p.Text))); } }
		}

		internal static string CleanMenuCaption(string text)
		{
			if(string.IsNullOrEmpty(text)) return "";
			text = text.Replace("&&", "\u0001").Replace("&", "").Replace("\u0001", "&").Trim();
			if(text.EndsWith("...")) text = text.Substring(0, text.Length - 3).Trim();
			return text;
		}

		// Every action-tagged item under the given items, by action name, matched by tag and never by caption
		internal static Dictionary<string, List<MenuRoute>> CollectMenuRoutes(ToolStripItemCollection items)
		{
			Dictionary<string, List<MenuRoute>> routes = new Dictionary<string, List<MenuRoute>>(StringComparer.Ordinal);
			CollectMenuRoutes(items, new List<ToolStripMenuItem>(), routes);
			return routes;
		}

		private static void CollectMenuRoutes(ToolStripItemCollection items, List<ToolStripMenuItem> parents, Dictionary<string, List<MenuRoute>> routes)
		{
			foreach(ToolStripItem item in items)
			{
				ToolStripMenuItem menuitem = item as ToolStripMenuItem;
				if(menuitem == null) continue;
				string tag = menuitem.Tag as string;
				if(!string.IsNullOrEmpty(tag))
				{
					List<MenuRoute> list;
					if(!routes.TryGetValue(tag, out list)) routes[tag] = list = new List<MenuRoute>();
					list.Add(new MenuRoute { Item = menuitem, Parents = new List<ToolStripMenuItem>(parents) });
				}
				if(HasSubItems(menuitem))
				{
					parents.Add(menuitem);
					CollectMenuRoutes(menuitem.DropDownItems, parents, routes);
					parents.RemoveAt(parents.Count - 1);
				}
			}
		}

		// Menu state that is otherwise refreshed only when a drop-down opens; sets Enabled/Checked/Visible only
		private void RefreshDropDownMenuState()
		{
			actionmenus_DropDownOpening(this, EventArgs.Empty);
			itemeditmaterial.Enabled = EditMaterialAvailable();
		}

		#endregion

		#region ================== Availability

		// The single side-effect-free availability check: null when it may run, else the reason it can't
		internal static string CommandUnavailableReason(Actions.Action action, bool maploaded, List<MenuRoute> routes)
		{
			if(action == null) return REASON_MODE;
			if(!action.BeginBound && !action.EndBound) return maploaded ? REASON_MODE : REASON_NO_MAP;

			List<MenuRoute> reachable = (routes ?? new List<MenuRoute>()).Where(r => r.Reachable).ToList();

			bool core = action.Name.StartsWith("builder_", StringComparison.Ordinal);

			// Without a map only core commands with a shown menu entry are known to be safe; plugins fail closed
			if(!maploaded)
			{
				if(core && reachable.Any(r => r.Runnable)) return null;
				return (core && reachable.Count > 0) ? REASON_CONTEXT : REASON_NO_MAP;
			}

			// In a map core menu state decides (core keeps it current); plugin items may hold state from their last
			// drop-down, so their handlers validate. A command with no shown menu entry is not vetoed.
			if(!core || reachable.Count == 0 || reachable.Any(r => r.Runnable)) return null;
			if(action.Name == "builder_undo") return "Nothing to undo";
			if(action.Name == "builder_redo") return "Nothing to redo";
			return REASON_CONTEXT;
		}

		private static string CategoryName(Actions.Action action)
		{
			string cat;
			if(!string.IsNullOrEmpty(action.Category) && General.Actions.Categories.TryGetValue(action.Category, out cat) && !string.IsNullOrEmpty(cat))
				return cat;
			if(!string.IsNullOrEmpty(action.Category)) return action.Category;
			return ActionOwner(action.Name);
		}

		private static string ActionOwner(string name)
		{
			int i = name.IndexOf('_');
			return i > 0 ? name.Substring(0, i) : name;
		}

		internal static string[] ActionKeyDescriptions(Actions.Action action)
		{
			List<string> keys = new List<string>();
			if(action.ShortcutKey != 0) keys.Add(Actions.Action.GetShortcutKeyDesc(action.ShortcutKey));
			if(action.AlternateShortcutKey != 0) keys.Add(Actions.Action.GetShortcutKeyDesc(action.AlternateShortcutKey));
			return keys.Where(k => !string.IsNullOrEmpty(k)).ToArray();
		}

		private CommandEntry MakeCommandEntry(Actions.Action action, Dictionary<string, List<MenuRoute>> routes)
		{
			List<MenuRoute> list;
			routes.TryGetValue(action.Name, out list);
			string reason = CommandUnavailableReason(action, General.Map != null, list);

			// A single shown menu path, else the category for dynamic, absent or ambiguous paths
			List<string> paths = (list ?? new List<MenuRoute>()).Where(r => r.Reachable).Select(r => r.Path).Distinct().ToList();
			string path = (paths.Count == 1 && paths[0].Length > 0) ? paths[0] : CategoryName(action);

			string[] aliases;
			CommandSearch.Aliases.TryGetValue(action.Name, out aliases);

			return new CommandEntry
			{
				Id = action.Name,
				Title = string.IsNullOrEmpty(action.Title) ? action.Name : action.Title,
				Path = path,
				Owner = ActionOwner(action.Name),
				Keys = ActionKeyDescriptions(action),
				Description = action.Description ?? "",
				Aliases = aliases ?? new string[0],
				Enabled = reason == null,
				Reason = reason ?? "",
			};
		}

		#endregion

		#region ================== ICommandPaletteHost

		IList<CommandEntry> ICommandPaletteHost.SnapshotCommands()
		{
			RefreshDropDownMenuState();
			Dictionary<string, List<MenuRoute>> routes = CollectMenuRoutes(menumain.Items);
			List<CommandEntry> entries = new List<CommandEntry>();
			foreach(Actions.Action a in General.Actions.GetAllActions())
				if(a.Name != PALETTE_ACTION) entries.Add(MakeCommandEntry(a, routes));

			// Same-title rows from different owners stay distinguishable
			foreach(IGrouping<string, CommandEntry> g in entries.GroupBy(e => e.Title, StringComparer.OrdinalIgnoreCase))
				if(g.Select(e => e.Owner).Distinct().Count() > 1)
					foreach(CommandEntry e in g) e.Path = e.Path + " (" + e.Owner + ")";
			return entries;
		}

		CommandEntry ICommandPaletteHost.ResolveCommand(string id)
		{
			if(string.IsNullOrEmpty(id) || id == PALETTE_ACTION || !General.Actions.Exists(id)) return null;
			RefreshDropDownMenuState();
			return MakeCommandEntry(General.Actions[id], CollectMenuRoutes(menumain.Items));
		}

		void ICommandPaletteHost.DispatchCommand(string id)
		{
			General.Actions.InvokeUserAction(id);
		}

		void ICommandPaletteHost.FocusEditor()
		{
			// When the display can't take focus (no map) the form keeps it, so keys still reach the actions
			if(!FocusDisplay())
			{
				ActiveControl = null;
				Focus();
			}
		}

		Rectangle ICommandPaletteHost.DisplayBounds
		{
			get { return (display == null || !display.IsHandleCreated) ? ClientRectangle : RectangleToClient(display.RectangleToScreen(display.ClientRectangle)); }
		}

		bool ICommandPaletteHost.BreakMouseInput()
		{
			return TryBreakExclusiveMouseInput();
		}

		void ICommandPaletteHost.ResumeMouseInput()
		{
			ResumeExclusiveMouseInput();
		}

		void ICommandPaletteHost.ReleaseKeys()
		{
			ReleaseAllKeys();
		}

		#endregion
	}
}
