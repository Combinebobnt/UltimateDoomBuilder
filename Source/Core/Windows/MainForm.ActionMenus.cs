#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.VisualModes;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Menu entries for core actions that otherwise only had a key
	partial class MainForm
	{
		#region ================== Variables

		private ToolStripMenuItem itemacceptmode;
		private ToolStripMenuItem itemcancelmode;
		private ToolStripMenuItem itemdeleteitem;
		private ToolStripMenuItem itemdissolveitem;
		private ToolStripMenuItem itemclearselection;
		private ToolStripMenuItem itemsmartgridtransform;
		private ToolStripMenuItem itemzoomin;
		private ToolStripMenuItem itemzoomout;
		private ToolStripMenuItem itemtogglehighlight;
		private ToolStripMenuItem itemenhancedrendering;
		private ToolStripMenuItem itemvisualmediumspeed;
		private ToolStripMenuItem itemcommandpalette;
		private ToolStripMenuItem itemradialmenu;
		private ToolStripMenuItem itemtestmapfromview;
		private ToolStripMenuItem itemlogtoggle;
		private ToolStripMenuItem itemlogmark;
		private ToolStripMenuItem itemcopymappath;
		private ToolStripMenuItem itemopenmapfolder;

		// Enabled only while the current mode binds their action
		private ToolStripMenuItem[] modeboundactionitems;

		#endregion

		#region ================== Setup

		private void SetupActionMenus()
		{
			itemacceptmode = ActionItem("&Accept", "builder_acceptmode");
			itemcancelmode = ActionItem("Ca&ncel", "builder_cancelmode");
			ToolStripItemCollection edit = menuedit.DropDownItems;
			edit.Insert(edit.IndexOf(seperatoreditundo), new ToolStripSeparator());
			edit.Insert(edit.IndexOf(seperatoreditundo), itemacceptmode);
			edit.Insert(edit.IndexOf(seperatoreditundo), itemcancelmode);

			itemdeleteitem = ActionItem("&Delete", "builder_deleteitem");
			itemdissolveitem = ActionItem("D&issolve", "builder_dissolveitem");
			edit.Insert(edit.IndexOf(itempastespecial) + 1, itemdeleteitem);
			edit.Insert(edit.IndexOf(itemdeleteitem) + 1, itemdissolveitem);

			itemsmartgridtransform = ActionItem("Smart Grid Transform", "builder_smartgridtransform");
			ToolStripItemCollection grid = itemgridmenu.DropDownItems;
			grid.Insert(grid.IndexOf(itemresetgrid) + 1, itemsmartgridtransform);

			itemclearselection = ActionItem("Clear Se&lection", "builder_clearselection");
			edit.Insert(edit.IndexOf(itemselectiongroups), itemclearselection);

			itemzoomin = ActionItem("Zoom &In", "builder_zoomin");
			itemzoomout = ActionItem("Zoom &Out", "builder_zoomout");
			menuzoom.DropDownItems.Insert(0, itemzoomin);
			menuzoom.DropDownItems.Insert(1, itemzoomout);
			menuzoom.DropDownItems.Insert(2, new ToolStripSeparator());

			itemtogglehighlight = ActionItem("&Highlight", "builder_togglehighlight");
			itemenhancedrendering = ActionItem("Enhanced Rendering Effects (Visual mode)", "builder_gztoggleenhancedrendering");
			ToolStripItemCollection view = menuview.DropDownItems;
			view.Insert(view.IndexOf(separatorrendering), itemtogglehighlight);
			itemvisualrendering.DropDownItems.Insert(0, itemenhancedrendering);
			itemvisualmediumspeed = ActionItem("Medium Move Speed (Visual mode)", "builder_togglevisualmediumspeed");
			view.Insert(view.IndexOf(itemvisualrendering) + 1, itemvisualmediumspeed);

			itemcommandpalette = ActionItem("Command &Palette...", "builder_opencommandpalette");
			itemradialmenu = ActionItem("&Radial Menu...", "builder_radialmenu");
			itemtestmapfromview = ActionItem("Test Map from Current &Position", "builder_testmapfromview");
			itemlogtoggle = ActionItem("Perf Trace (Interaction Log)", "builder_interactionlogtoggle");
			itemlogmark = ActionItem("Mark Interaction Log Moment", "builder_interactionlogmark");
			ToolStripItemCollection tools = menutools.DropDownItems;
			tools.Insert(0, itemcommandpalette);
			tools.Insert(1, itemradialmenu);
			tools.Insert(2, new ToolStripSeparator());
			tools.Insert(tools.IndexOf(itemtestmap) + 1, itemtestmapfromview);
			tools.Insert(tools.IndexOf(itemtestoptions) + 1, itemlogtoggle);
			tools.Insert(tools.IndexOf(itemlogtoggle) + 1, itemlogmark);

			itemcopymappath = ActionItem("Copy Map File &Path", "builder_copymapfilepath");
			itemopenmapfolder = ActionItem("Open Containing &Folder", "builder_openmapfolder");
			ToolStripItemCollection file = menufile.DropDownItems;
			file.Insert(file.IndexOf(itemsavemapinto) + 1, itemcopymappath);
			file.Insert(file.IndexOf(itemcopymappath) + 1, itemopenmapfolder);

			modeboundactionitems = new[] { itemdeleteitem, itemdissolveitem, itemclearselection, itemsmartgridtransform,
				itemzoomin, itemzoomout, itemtogglehighlight };

			menufile.DropDownOpening += actionmenus_DropDownOpening;
			menuedit.DropDownOpening += actionmenus_DropDownOpening;
			menuview.DropDownOpening += actionmenus_DropDownOpening;
			menutools.DropDownOpening += actionmenus_DropDownOpening;
		}

		private ToolStripMenuItem ActionItem(string text, string action)
		{
			ToolStripMenuItem item = new ToolStripMenuItem(text) { Tag = action };
			item.Click += InvokeTaggedAction;
			return item;
		}

		#endregion

		#region ================== Visual mode cursor

		public bool VisualCursorFree { get { return General.Editing?.Mode is VisualMode vm && vm.CursorUnlocked; } }

		#endregion

		#region ================== Visual mode quick menu

		private QuickMenuHost quickmenu;

		public void AddQuickMenuSection(QuickMenuSection section)
		{
			quickmenu.AddSection(section);
			UpdateQuickMenu();
		}

		public void RemoveQuickMenuSection(QuickMenuSection section)
		{
			quickmenu.RemoveSection(section);
			UpdateQuickMenu();
		}

		[BeginAction("togglevisualquickmenu")]
		internal void ToggleVisualQuickMenu()
		{
			General.Settings.VisualQuickMenu = !General.Settings.VisualQuickMenu;
			UpdateQuickMenu();
			DisplayStatus(StatusType.Action, General.Settings.VisualQuickMenu ? "Quick menu pinned in Visual mode." : "Quick menu unpinned.");
		}

		[BeginAction("resetquickmenuposition")]
		internal void ResetQuickMenuPosition()
		{
			General.Settings.QuickMenuPosition = QuickMenuPosition.UnderRing;
			UpdateQuickMenu();
			DisplayStatus(StatusType.Action, "Quick menu strip placed under the radial ring.");
		}

		internal void UpdateQuickMenu()
		{
			if(quickmenu == null) return;
			EditMode mode = General.Editing != null ? General.Editing.Mode : null;
			quickmenu.UpdateSections(mode);
			List<Control> applicable = quickmenu.ApplicableControls(mode);
			bool pinned = General.Settings != null && General.Settings.VisualQuickMenu;
			bool overlaysetting = General.Settings != null && General.Settings.QuickMenuOverlay;
			int capable = QuickMenuHost.OverlayCapable(applicable).Count;
			QuickMenuHost.Placement placement = QuickMenuHost.OverlayWanted(mode is VisualMode, pinned, stripunlockshown, VisualCursorFree,
				overlaysetting, QuickMenuHost.CanOverlay(applicable), applicable.Count, capable);
			LogQuickMenuDocked(placement == QuickMenuHost.Placement.Docked && overlaysetting, mode);
			// The cause, not the unlock: logged once while it lasts, not at every Z
			LogQuickMenuNotOnUnlock(mode is VisualMode && General.Settings != null && General.Settings.UnlockShows("strip") && capable == 0);

			bool docked = placement == QuickMenuHost.Placement.Docked;
			if(quickmenu.Visible != docked) quickmenu.Visible = docked;
			if(docked) quickmenu.Relayout();
			if(quickoverlay == null) return;
			if(placement == QuickMenuHost.Placement.OverlayPinned || placement == QuickMenuHost.Placement.OverlayUnlock)
			{
				quickoverlay.Pinned = placement == QuickMenuHost.Placement.OverlayPinned;
				if(!visualgadgets.IsShown(quickoverlay)) visualgadgets.Show(quickoverlay);
				quickoverlay.Relayout(display.ClientSize);
			}
			else visualgadgets.Hide(quickoverlay);
		}

		// Unlock Cursor showed the strip (the setting ticked); cleared on the relock and on a mode change
		private bool stripunlockshown;

		// Once per change of that state
		private bool quickmenunotonunlock;
		private void LogQuickMenuNotOnUnlock(bool notshown)
		{
			if(notshown == quickmenunotonunlock) return;
			quickmenunotonunlock = notshown;
			if(notshown) General.WriteLogLine("Quick menu: not shown on unlock, no section can be drawn over the view");
		}

		// Once per change of that state
		private bool quickmenuforceddocked;
		private void LogQuickMenuDocked(bool forced, EditMode mode)
		{
			if(forced == quickmenuforceddocked) return;
			quickmenuforceddocked = forced;
			if(forced) General.WriteLogLine("Quick menu: docked, a section can't draw over the view (" + string.Join(", ", quickmenu.NonOverlaySections(mode)) + ")");
		}

		// The strip docks inside the dockers space and toolbar edges, so it spans the display column only
		private void PlaceQuickMenu()
		{
			for(int i = 0; i < 3 && Controls.IndexOf(quickmenu) != Controls.IndexOf(display) + 1; i++)
				Controls.SetChildIndex(quickmenu, Controls.IndexOf(display) + 1);
		}

		// Showing or hiding the strip resizes the display after mouse look set its clip
		private void ReclipExclusiveMouse()
		{
			if(mouseexclusive && mouseexclusivebreaklevel == 0 && windowactive)
				Cursor.Clip = display.RectangleToScreen(display.ClientRectangle);
		}

		#endregion

		#region ================== Map file

		// The WAD, or the PK3 for a map inside one; null while no map is open or it was never saved
		private static string MapFilePath()
		{
			string path = (General.Map != null) ? General.Map.SourcePathName : null;
			return string.IsNullOrEmpty(path) ? null : path;
		}

		[BeginAction("copymapfilepath")]
		internal void CopyMapFilePath()
		{
			string path = MapFilePath();
			if(path == null) { DisplayStatus(StatusType.Warning, "The map isn't saved to a file yet."); return; }
			try
			{
				Clipboard.SetText(path);
				DisplayStatus(StatusType.Info, "Copied " + path);
			}
			catch(ExternalException e)
			{
				DisplayStatus(StatusType.Warning, "Could not copy to the clipboard: " + e.Message);
			}
		}

		[BeginAction("openmapfolder")]
		internal void OpenMapFolder()
		{
			string path = MapFilePath();
			if(path == null) { DisplayStatus(StatusType.Warning, "The map isn't saved to a file yet."); return; }
			try
			{
				if(Environment.OSVersion.Platform == PlatformID.Unix)
					Process.Start(new ProcessStartInfo("xdg-open", "\"" + Path.GetDirectoryName(path).Replace("\"", "\\\"") + "\"") { UseShellExecute = false });
				else
					Process.Start("explorer.exe", "/select,\"" + path + "\"");
			}
			catch(Exception e) when(e is Win32Exception || e is InvalidOperationException || e is FileNotFoundException)
			{
				DisplayStatus(StatusType.Warning, "The folder couldn't be opened: " + e.Message);
			}
		}

		#endregion

		#region ================== Events

		private void actionmenus_DropDownOpening(object sender, EventArgs e)
		{
			bool maploaded = (General.Map != null);
			EditMode mode = General.Editing.Mode;

			foreach(ToolStripMenuItem item in modeboundactionitems)
			{
				string action = (string)item.Tag;
				item.Enabled = maploaded && General.Actions.Exists(action) && General.Actions[action].BeginBound;
			}

			bool isvolatile = maploaded && (mode != null) && mode.Attributes.Volatile;
			itemacceptmode.Enabled = isvolatile;
			itemcancelmode.Enabled = isvolatile;

			itemtogglehighlight.Checked = General.Settings.UseHighlight;
			itemenhancedrendering.Checked = General.Settings.EnhancedRenderingEffects;
			itemenhancedrendering.Enabled = maploaded;
			itemvisualmediumspeed.Checked = General.Settings.VisualMediumMoveSpeed;

			itemcommandpalette.Enabled = true; // Rows that need a map say so and refuse to run
			itemradialmenu.Enabled = maploaded;
			itemtestmapfromview.Visible = maploaded;
			itemtestmapfromview.Enabled = (mode is VisualMode);
			itemlogtoggle.Checked = InteractionLog.Enabled;
			itemlogmark.Visible = InteractionLog.Enabled;

			bool hasfile = (MapFilePath() != null);
			itemcopymappath.Visible = maploaded;
			itemopenmapfolder.Visible = maploaded;
			itemcopymappath.Enabled = hasfile;
			itemopenmapfolder.Enabled = hasfile;
		}

		#endregion
	}
}
