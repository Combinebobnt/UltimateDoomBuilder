#region ================== Namespaces

using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Folds long runs of Edit and View entries into submenus, so the menus fit the screen
	partial class MainForm
	{
		#region ================== Variables

		private ToolStripMenuItem itemdrawingoptions;
		private ToolStripMenuItem itemgridmenu;
		private ToolStripMenuItem itemselectiongroups;
		private ToolStripMenuItem itemvisualrendering;

		private static readonly string menuheightdump = Environment.GetEnvironmentVariable("UDB_MENU_HEIGHT_DUMP");

		#endregion

		#region ================== Setup

		// Runs right after InitializeComponent, so the Designer's lists stay as upstream has them
		private void SetupMenuGroups()
		{
			itemdrawingoptions = GroupItems(menuedit, "Dra&wing Options", seperatoreditgeometry,
				itemmergegeoclassic, itemmergegeo, itemreplacegeo, null,
				itemsplitjoinedsectors, itemautoclearsidetextures);
			menuedit.DropDownItems.Remove(separatorgeomerge);

			itemgridmenu = GroupItems(menuedit, "Grid", item2dcursor,
				itemgridinc, itemgriddec, itemdynamicgridsize, null,
				itemdosnaptogrid, itemaligngridtolinedef, itemsetgridorigintovertex, itemresetgrid, itempolargrid, null,
				itemgridsetup);

			itemselectiongroups = GroupItems(menuedit, "S&election Groups", seperatoreditgrid,
				addToGroup, selectGroup, clearGroup);

			itemvisualrendering = GroupItems(menuview, "Visual Mo&de Rendering", itemtoggleeventlines,
				itemdynlightmodes, itemmodelmodes, itemtogglefog, itemtoggleanimatedtextures, itemtogglematerials,
				itemtogglelightmappreview, itemtogglesky, itemtoggleocclusionculling, itemtogglevisualgrid,
				itemtoggleminimap, itemtoggleclassicrendering, itemtogglevisualverts);
		}

		// Moves the items into a new submenu placed before the given entry; null adds a separator
		private static ToolStripMenuItem GroupItems(ToolStripMenuItem parent, string title, ToolStripItem insertbefore, params ToolStripItem[] items)
		{
			ToolStripMenuItem group = new ToolStripMenuItem(title);
			ToolStripItemCollection top = parent.DropDownItems;

			foreach(ToolStripItem item in items)
			{
				if(item == null)
				{
					group.DropDownItems.Add(new ToolStripSeparator());
					continue;
				}

				// Removed first: Mono's Add leaves a stale copy on the old strip
				top.Remove(item);
				group.DropDownItems.Add(item);
			}

			top.Insert(top.IndexOf(insertbefore), group);
			return group;
		}

		#endregion

		#region ================== Height dump

		// Test hook: one "<mode> <menu> <height> <row height>" line per menu-bar menu after each mode change
		private void DumpMenuHeights()
		{
			if(string.IsNullOrEmpty(menuheightdump)) return;

			string mode = (General.Editing != null && General.Editing.Mode != null) ? General.Editing.Mode.GetType().Name : "none";
			StringBuilder sb = new StringBuilder();
			foreach(ToolStripItem item in menumain.Items)
			{
				ToolStripMenuItem menu = item as ToolStripMenuItem;
				if(menu == null || !menu.Available) continue;
				int row = 0;
				foreach(ToolStripItem child in menu.DropDownItems)
					if(child.Available && child is ToolStripMenuItem) { row = MenuOverflowGuard.ItemHeight(child); break; }
				sb.AppendLine(mode + " " + menu.Text.Replace("&", "").Replace(' ', '_') + " " + MenuOverflowGuard.MenuHeight(menu) + " " + row);
			}

			try { File.AppendAllText(menuheightdump, sb.ToString()); }
			catch(IOException) { }
			catch(UnauthorizedAccessException) { }
		}

		#endregion
	}
}
