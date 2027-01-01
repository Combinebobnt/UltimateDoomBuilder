
#region ================== Copyright (c) 2007 Pascal vd Heiden

/*
 * Copyright (c) 2007 Pascal vd Heiden, www.codeimp.com
 * This program is released under GNU General Public License
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 */

#endregion

#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.Compilers;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.GZBuilder.Data;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Plugins;
using CodeImp.DoomBuilder.Properties;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.VisualModes;
using CodeImp.DoomBuilder.ZDoom;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	public partial class MainForm : DelayedForm, IMainForm
	{
		#region ================== Constants
		
		// Recent files
		private const int MAX_RECENT_FILES_PIXELS = 250;
		
		// Status bar
		internal const int WARNING_FLASH_COUNT = 10;
		internal const int WARNING_FLASH_INTERVAL = 100;
		internal const int WARNING_RESET_DELAY = 5000;
		internal const int INFO_RESET_DELAY = 5000;
		internal const int ACTION_FLASH_COUNT = 3;
		internal const int ACTION_FLASH_INTERVAL = 50;
		internal const int ACTION_RESET_DELAY = 5000;
		
		internal readonly Image[,] STATUS_IMAGES = new Image[,]
		{
			// Normal versions
			{
			  Resources.Status0, Resources.Status1,
			  Resources.Status2, Resources.Warning
			},
			
			// Flashing versions
			{
			  Resources.Status10, Resources.Status11,
			  Resources.Status12, Resources.WarningOff
			}
		};
		
		#endregion 

		#region ================== Delegates

		//private delegate void CallUpdateStatusIcon();
		//private delegate void CallImageDataLoaded(ImageData img);
		private delegate void CallBlink(); //mxd

		#endregion

		#region ================== mxd. Events

		public event EventHandler OnEditFormValuesChanged; //mxd

		#endregion

		#region ================== Variables

		// Position/size
		private bool displayresized = true;
		private bool windowactive;
		
		// Mouse in display
		private bool mouseinside;
		
		// Input
		private bool shift, ctrl, alt;
		private Keys popupwatchkey, popupheldkey; // a popup's opening key; still held after it closed until its key-up
		private bool popupwatchreleased;
		private MouseButtons mousebuttons;
		private readonly Cursor2DPick cursor2dpick = new Cursor2DPick();
		private Cursor cursor2dpickrestore;
		private MouseInput mouseinput;
		private bool mouseexclusive;
		private int mouseexclusivebreaklevel;
		
		// Last info on panels
		private object lastinfoobject;
		private readonly ControlTreePainter infopainter = new ControlTreePainter();
		
		// Recent files
		private ToolStripMenuItem[] recentitems;
		
		// View modes
		private ToolStripButton[] viewmodesbuttons;
		private ToolStripMenuItem[] viewmodesitems;

		//mxd. Geometry merge modes
		private ToolStripButton[] geomergemodesbuttons;
		private ToolStripMenuItem[] geomergemodesitems;
		
		// Edit modes
		private List<ToolStripItem> editmodeitems;
		
		// Toolbar
		private List<PluginToolbarButton> pluginbuttons;
		private EventHandler buttonvisiblechangedhandler;
		private bool preventupdateseperators;
		private bool updatingfilters;
		private bool toolbarContextMenuShiftPressed; //mxd
		private ToolbarDock toolbardock;
		private ToolbarDragController toolbardrag;
		private MenuRowFit menurowfit;
		
		// Statusbar
		private StatusInfo status;
		private string statustext; // the whole status text; the label may show it cut to fit
		private string fittedtext;
		private int fittedroom;
		private int statusflashcount;
		private bool statusflashicon;
		
		// Properties
		private IntPtr windowptr;
		
		// Processing
		private ProcessingGate processinggate;
		private int gridlabelwidth; // designed width of the grid size label, after DPI scaling
		private long lastupdatetime;
		private double lastupdatetimeprecise;
		private double processdelta;
		private FrameChain framechain;

		// Updating
		private int lockupdatecount;
		private bool mapchanged; //mxd

		//mxd. Hints
		private Docker hintsDocker;
		private HintsPanel hintsPanel;
		private ModifierHintTracker modifierhints;
		private Timer modifierhintstimer;
		private Timer modifierhintspoll;

		// Shows the cursor again when the UI thread stalls in exclusive mouse mode (Mono only)
		private Timer pointerstalltimer;
		private bool suppressstopwarp;

		//mxd
		private System.Timers.Timer blinkTimer; 
		private bool editformopen;

		//mxd. Misc drawing
		private Graphics graphics;

		private CommandPaletteControl commandpalette;
		
		#endregion

		#region ================== Properties

		public bool ShiftState { get { return shift; } }
		public bool CtrlState { get { return ctrl; } }
		public bool AltState { get { return alt; } }
		new public MouseButtons MouseButtons { get { return mousebuttons; } }
		public bool MouseInDisplay { get { return mouseinside; } }
		public RenderTargetControl Display { get { return display; } }
		public bool SnapToGrid { get { return buttonsnaptogrid.Checked; } }
		public bool AutoMerge { get { return buttonautomerge.Checked; } }
		public bool MouseExclusive { get { return mouseexclusive; } }
		internal bool MouseLocked { get { return mouseexclusive && mouseexclusivebreaklevel == 0; } } // Not during a break (a dialog, an unlocked cursor)
		new public IntPtr Handle { get { return windowptr; } }
		public bool IsInfoPanelExpanded { get { return (panelinfo.Height == heightpanel1.Height); } }
		public string ActiveDockerTabName { get { return dockerspanel.IsCollpased ? "None" : dockerspanel.SelectedTabName; } }
		public bool IsActiveWindow { get { return windowactive; } }
		public StatusInfo Status { get { return status; } }
		public static Size ScaledIconSize = new Size(16, 16); //mxd
		public static SizeF DPIScaler = new SizeF(1.0f, 1.0f); //mxd
		public int ProcessingCount { get { return processinggate.EnableCount; } }
		internal ProcessingGate Processing { get { return processinggate; } }

		#endregion

		#region ================== Constructor / Disposer

		// Constructor
		internal MainForm()
		{
			// Fetch pointer
			windowptr = base.Handle;
			
			//mxd. Graphics
			graphics = Graphics.FromHwndInternal(windowptr);
			
			//mxd. Set DPI-aware icon size
			DPIScaler = new SizeF(graphics.DpiX / 96, graphics.DpiY / 96);

			if(DPIScaler.Width != 1.0f || DPIScaler.Height != 1.0f)
			{
				ScaledIconSize.Width = (int)Math.Round(ScaledIconSize.Width * DPIScaler.Width);
				ScaledIconSize.Height = (int)Math.Round(ScaledIconSize.Height * DPIScaler.Height);
			}
			
			// Setup controls
			InitializeComponent();
			ModalKeyRelease.Attach(this, () => ReleaseAllKeys("ModalKeyRelease"));
			SetupMenuGroups();
			// StatusStrip defaults to the system renderer, which draws a white top edge
			if(UITheme.IsThemed) statusbar.RenderMode = ToolStripRenderMode.ManagerRenderMode;
			statusbar.Layout += (s, e) => FitStatusText();
			processinggate = new ProcessingGate(ApplyProcessing);

			//mxd. Resize status labels
			if(DPIScaler.Width != 1.0f)
			{
				gridlabel.Width = (int)Math.Round(gridlabel.Width * DPIScaler.Width);
				gridlabelwidth = gridlabel.Width;
				zoomlabel.Width = (int)Math.Round(zoomlabel.Width * DPIScaler.Width);
				xposlabel.Width = (int)Math.Round(xposlabel.Width * DPIScaler.Width);
				yposlabel.Width = (int)Math.Round(yposlabel.Width * DPIScaler.Width);
				warnsLabel.Width = (int)Math.Round(warnsLabel.Width * DPIScaler.Width);

				thingfilters.Size = new Size((int)(120 * DPIScaler.Width), (int)(22 * DPIScaler.Height));
				linedefcolorpresets.Size = new Size((int)(120 * DPIScaler.Width), (int)(22 * DPIScaler.Height));
				configlabel.Size = new Size((int)(280 * DPIScaler.Width), (int)(18 * DPIScaler.Height));
			}
#if MONO_WINFORMS
			// Mono puts right-aligned label text flush with the edge, ignoring padding, and cut the last glyph off. Sized to
			// its text, the padding holds the overhang; the spring status label keeps it on the right.
			configlabel.AutoSize = true;
			configlabel.TextAlign = ContentAlignment.MiddleLeft;
			configlabel.Padding = new Padding(0, 0, (int)Math.Round(4 * DPIScaler.Width), 0);
#endif

			SetupMacroInterface();
			SetupActionMenus();
			SetupBookmarkMenu();
			foreach(ToolStripActionButton button in new[] { buttontogglelightmappreview, buttontoggleocclusionculling, buttontogglevisualgrid, buttontoggleminimap })
				button.Text = General.Actions.GetActionByName((string)button.Tag).Title;

			SetupToolbarDock();

			// After the handlers above, which add and hide rows when a menu opens
			foreach(ToolStripItem item in menumain.Items)
				if(item is ToolStripMenuItem topmenu) MenuOverflowGuard.Attach(topmenu, this);

			pluginbuttons = new List<PluginToolbarButton>();
			editmodeitems = new List<ToolStripItem>();
			labelcollapsedinfo.Text = "";
			display.Dock = DockStyle.Fill;
			quickmenu = new QuickMenuHost(display);
			this.Controls.Add(quickmenu);
			PlaceQuickMenu();
			SetupVisualGadgets();
			
			// Make array for view modes
			viewmodesbuttons = new ToolStripButton[Renderer2D.NUM_VIEW_MODES];
			viewmodesbuttons[(int)ViewMode.Normal] = buttonviewnormal;
			viewmodesbuttons[(int)ViewMode.Brightness] = buttonviewbrightness;
			viewmodesbuttons[(int)ViewMode.FloorTextures] = buttonviewfloors;
			viewmodesbuttons[(int)ViewMode.CeilingTextures] = buttonviewceilings;
			viewmodesitems = new ToolStripMenuItem[Renderer2D.NUM_VIEW_MODES];
			viewmodesitems[(int)ViewMode.Normal] = itemviewnormal;
			viewmodesitems[(int)ViewMode.Brightness] = itemviewbrightness;
			viewmodesitems[(int)ViewMode.FloorTextures] = itemviewfloors;
			viewmodesitems[(int)ViewMode.CeilingTextures] = itemviewceilings;

			//mxd. Make arrays for geometry merge modes
			int numgeomodes = Enum.GetValues(typeof(MergeGeometryMode)).Length;
			geomergemodesbuttons = new ToolStripButton[numgeomodes];
			geomergemodesbuttons[(int)MergeGeometryMode.CLASSIC] = buttonmergegeoclassic;
			geomergemodesbuttons[(int)MergeGeometryMode.MERGE] = buttonmergegeo;
			geomergemodesbuttons[(int)MergeGeometryMode.REPLACE] = buttonplacegeo;
			geomergemodesitems = new ToolStripMenuItem[numgeomodes];
			geomergemodesitems[(int)MergeGeometryMode.CLASSIC] = itemmergegeoclassic;
			geomergemodesitems[(int)MergeGeometryMode.MERGE] = itemmergegeo;
			geomergemodesitems[(int)MergeGeometryMode.REPLACE] = itemreplacegeo;
			
			// Visual Studio IDE doesn't let me set these in the designer :(
			buttonzoom.Font = menufile.Font;
			buttonzoom.DropDownDirection = ToolStripDropDownDirection.AboveLeft;
			buttongrid.Font = menufile.Font;
			buttongrid.DropDownDirection = ToolStripDropDownDirection.AboveLeft;

			// Event handlers
			buttonvisiblechangedhandler = ToolbarButtonVisibleChanged;
			//mxd
			display.OnKeyReleased += display_OnKeyReleased;
			toolbarContextMenu.KeyDown += toolbarContextMenu_KeyDown;
			toolbarContextMenu.KeyUp += toolbarContextMenu_KeyUp;
			linedefcolorpresets.DropDown.MouseLeave += linedefcolorpresets_MouseLeave;
			this.MouseCaptureChanged += MainForm_MouseCaptureChanged;
#if MONO_WINFORMS
			dockerspanel.CollapsedWidthChanged += dockerspanel_CollapsedWidthChanged;
#endif

			// Apply shortcut keys
			ApplyShortcutKeys();
			
			// Make recent items list
			CreateRecentFiles();
			
			// Show splash
			ShowSplashDisplay();

			//mxd
			blinkTimer = new System.Timers.Timer {Interval = 500};
			blinkTimer.Elapsed += blinkTimer_Elapsed;

			//mxd. Debug Console
#if DEBUG
			modename.Visible = false;
#else
			console.Visible = false;
#endif

			//mxd. Hints
			hintsPanel = new HintsPanel();
			hintsDocker = new Docker("hints", "Help", hintsPanel);
			modifierhintstimer = new GuardedTimer { Interval = 500 };
			modifierhintstimer.Tick += (s, e) => modifierhints.TimerFired();
			modifierhintspoll = new GuardedTimer { Interval = 250 };
			modifierhintspoll.Tick += (s, e) => { modifierhints.Poll(ModifierKeys); UpdateModifierHintsPoll(); };
			if(MonoHelpKey.Enabled)
			{
				// Ticks keep pinging where a modal loop stops the processor
				pointerstalltimer = new GuardedTimer { Interval = 250 };
				pointerstalltimer.Tick += (s, e) => { PointerStallPing(); if(mouseinput != null) DebugStall.Poll(); };
			}
			modifierhints = new ModifierHintTracker(
				() => { modifierhintstimer.Stop(); modifierhintstimer.Start(); },
				() => modifierhintstimer.Stop(),
				SetModifierHintsOverlay,
				CanShowModifierHints);

			KeyPreview = true;
			PreviewKeyDown += new PreviewKeyDownEventHandler(MainForm_PreviewKeyDown);
		}
		
		#endregion
		
		#region ================== General

		// Editing mode changed!
		internal void EditModeChanged()
		{
			// ChangeMode already reset the pointer before the new mode engaged, so leave it alone
			if(cursor2dpick.IsArmed)
			{
				cursor2dpick.Cancel();
				cursor2dpickrestore = null;
			}

			// Check appropriate button on interface
			// And show the mode name
			if(General.Editing.Mode != null)
			{
				General.MainWindow.CheckEditModeButton(General.Editing.Mode.EditModeButtonName);
				General.MainWindow.DisplayModeName(General.Editing.Mode.Attributes.DisplayName + (General.Editing.Mode.Attributes.IsDeprecated ? " (deprecated)" : ""));
			}
			else
			{
				General.MainWindow.CheckEditModeButton("");
				General.MainWindow.DisplayModeName("");
			}

			// A strip shown by an unlock goes with the mode
			stripunlockshown = false;
			UpdateQuickMenu();

			// View mode only matters in classic editing modes
			bool isclassicmode = (General.Editing.Mode is ClassicMode);
			for(int i = 0; i < Renderer2D.NUM_VIEW_MODES; i++)
			{
				viewmodesitems[i].Enabled = isclassicmode;
				viewmodesbuttons[i].Enabled = isclassicmode;
			}

			//mxd. Merge geometry mode only matters in classic editing modes
			for(int i = 0; i < geomergemodesbuttons.Length; i++)
			{
				geomergemodesbuttons[i].Enabled = isclassicmode;
				geomergemodesitems[i].Enabled = isclassicmode;
			}

			// Mode items work only while their switch action is bound (Visual Mode binds only its own)
			foreach(ToolStripItem item in editmodeitems)
			{
				if(item.Tag is EditModeInfo modeinfo) item.Enabled = modeinfo.SwitchActionBound;
			}

			UpdateEditMenu();
			UpdatePrefabsMenu();
			DumpMenuHeights();
		}

		// This makes a beep sound
		public void MessageBeep(MessageBeepType type)
		{
			General.MessageBeep(type);
		}

		// This sets up the interface
		internal void SetupInterface()
		{
			// Setup docker
			if(General.Settings.DockersPosition != 2 && General.Map != null)
			{
				LockUpdate();
				dockerspanel.Visible = true;
				dockersspace.Visible = true;

				// We can't place the docker easily when collapsed
				dockerspanel.Expand();

				// Setup docker width
				if(General.Settings.DockersWidth < dockerspanel.GetCollapsedWidth())
					General.Settings.DockersWidth = dockerspanel.GetCollapsedWidth();

				// Determine fixed space required
				if(General.Settings.CollapseDockers)
					dockersspace.Width = dockerspanel.GetCollapsedWidth();
				else
					dockersspace.Width = General.Settings.DockersWidth;

				// Setup docker
				int targetindex = this.Controls.IndexOf(display) + 1; //mxd
				if(General.Settings.DockersPosition == 0)
				{
					dockersspace.Dock = DockStyle.Left;
					AdjustDockersSpace(targetindex); //mxd
					dockerspanel.Setup(false);
					dockerspanel.Location = dockersspace.Location;
					dockerspanel.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Bottom;
				}
				else
				{
					dockersspace.Dock = DockStyle.Right;
					AdjustDockersSpace(targetindex); //mxd
					dockerspanel.Setup(true);
					dockerspanel.Location = new Point(dockersspace.Right - General.Settings.DockersWidth, dockersspace.Top);
					dockerspanel.Anchor = AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom;
				}

				dockerspanel.Width = General.Settings.DockersWidth;
				dockerspanel.Height = dockersspace.Height;
				dockerspanel.BringToFront();

				if(General.Settings.CollapseDockers) dockerspanel.Collapse();

				UnlockUpdate();
			}
			else
			{
				dockerspanel.Visible = false;
				dockersspace.Visible = false;
			}

			PlaceQuickMenu();

			// The modes strip's automatic edge follows the docker position
			toolbardock.PerformLayout();
		}

		// Keeps the docker panel on its space after the toolbar edges around it changed
		private void PlaceDockers()
		{
			if(!dockerspanel.Visible || !dockersspace.Visible) return;
			int left = (General.Settings.DockersPosition == 0) ? dockersspace.Left : dockersspace.Right - dockerspanel.Width;
			dockerspanel.Location = new Point(left, dockersspace.Top);
			dockerspanel.Height = dockersspace.Height;
		}

		private void SetupToolbarDock()
		{
			toolbardock = new ToolbarDock(this, toolbarContextMenu);
			toolbardock.AddStrip("file", toolbar, "File");
			toolbardock.AddStrip("script", null, "Script", buttonscripteditor, seperatorscript);
			toolbardock.AddStrip("undo", null, "Undo", buttonundo, buttonredo, seperatorundo);
			toolbardock.AddStrip("clipboard", null, "Clipboard", buttoncut, buttoncopy, buttonpaste, seperatorcopypaste);
			toolbardock.AddStrip("prefabs", null, "Prefabs", buttoninsertprefabfile, buttoninsertpreviousprefab, seperatorprefabs);
			toolbardock.AddStrip(ToolbarLayoutModel.FILTERS, null, "Filters", buttonthingsfilter, thingfilters, separatorlinecolors, buttonlinededfcolors, linedefcolorpresets);
			toolbardock.AddStrip("view", null, "View", separatorfilters, buttonfullbrightness, buttontogglegrid, buttontogglecomments, buttontogglefixedthingsscale, buttonmapstatistics,
				separatorfullbrightness, buttonviewnormal, buttonviewbrightness, buttonviewfloors, buttonviewceilings, buttontoggleclassicrendering, seperatorviews);
			toolbardock.AddStrip("geometry", null, "Geometry", buttonmergegeoclassic, buttonmergegeo, buttonplacegeo, separatorgeomergemodes,
				buttonsnaptogrid, buttontoggledynamicgrid, buttonautomerge, buttonsplitjoinedsectors, buttonautoclearsidetextures, seperatorgeometry);
			toolbardock.AddStrip("rendering", null, "Rendering", dynamiclightmode, modelrendermode, buttontogglefog, buttontoggleanimatedtextures,
				buttontogglematerials, buttontogglelightmappreview, buttontogglesky, buttontoggleocclusionculling,
				buttontogglevisualgrid, buttontoggleminimap, buttontoggleeventlines, buttontogglevisualvertices, separatorgzmodes);
			toolbardock.AddStrip("testing", null, "Testing", buttontest, seperatortesting);
			toolbardock.AddStrip("macros", null, "Macros", buttonmacrorecord, buttonmacrorun);
			toolbardock.AddStrip(ToolbarLayoutModel.MODES, modestoolbar, "Editing Modes");
			toolbardock.Install(display, dockersspace, flowLayoutPanel, panelinfo);
			menurowfit = new MenuRowFit(flowLayoutPanel, modecontrolsloolbar);
			toolbardock.EdgesResized += delegate { PlaceDockers(); };
			// A taller menu row moves the space down without resizing an edge
			dockersspace.LocationChanged += delegate { PlaceDockers(); };
			toolbardrag = new ToolbarDragController(this, toolbardock);
			toolbardock.SetAllowed(ToolbarLayoutModel.MODES, false);
			toolbardock.PerformLayout();
			this.Shown += delegate { toolbardock.PerformLayout(); }; // Items measure their real size once shown
		}

		// The toolbar strip a plugin section's buttons go to, and the item they are inserted before (null appends)
		private ToolStrip SectionStrip(ToolbarSection section, out ToolStripItem anchor)
		{
			anchor = null;
			switch(section)
			{
				case ToolbarSection.File: anchor = seperatorfile; return toolbardock.Strip("file");
				case ToolbarSection.Script: anchor = seperatorscript; return toolbardock.Strip("script");
				case ToolbarSection.UndoRedo: anchor = seperatorundo; return toolbardock.Strip("undo");
				case ToolbarSection.CopyPaste: anchor = seperatorcopypaste; return toolbardock.Strip("clipboard");
				case ToolbarSection.Prefabs: anchor = seperatorprefabs; return toolbardock.Strip("prefabs");
				case ToolbarSection.Things: return toolbardock.Strip(ToolbarLayoutModel.FILTERS);
				case ToolbarSection.Views: anchor = seperatorviews; return toolbardock.Strip("view");
				case ToolbarSection.Geometry: anchor = seperatorgeometry; return toolbardock.Strip("geometry");
				case ToolbarSection.Helpers: anchor = separatorgzmodes; return toolbardock.Strip("rendering");
				case ToolbarSection.Testing: anchor = seperatortesting; return toolbardock.Strip("testing");
				default: return null;
			}
		}

		//mxd. dockersspace display index gets messed up while re-docking. This fixes it...
		private void AdjustDockersSpace(int targetindex)
		{
			while(this.Controls.IndexOf(dockersspace) != targetindex)
			{
				this.Controls.SetChildIndex(dockersspace, targetindex);
			}
			PlaceQuickMenu(); // Before the docker panel reads the space's height
		}
		
		// This updates all menus for the current status
		internal void UpdateInterface()
		{
			//mxd. Update title
			UpdateTitle();

			// Update the status bar
			UpdateStatusbar();
			
			// Update menus and toolbar icons
			UpdateFileMenu();
			UpdateEditMenu();
			UpdateViewMenu();
			UpdateModeMenu();
			UpdatePrefabsMenu();
			UpdateToolsMenu();
			UpdateToolbar();
			UpdateSkills();
			UpdateHelpMenu();
		}

		// Marco drew a blank caption for the U+25CF title on Mono/X11, so use ASCII there
		private static readonly string ChangedTitleMarker = (Environment.OSVersion.Platform == PlatformID.Unix ? "* " : "\u25CF ");

		//mxd
		private void UpdateTitle()
		{
			string programname = this.Text = Application.ProductName + " " + General.VersionLabel;
            if (Environment.Is64BitProcess)
                programname += " (64-bit)";
            else programname += " (32-bit)";

			// Map opened?
			if (General.Map != null)
			{
				// Get nice name
				string maptitle = (!string.IsNullOrEmpty(General.Map.Data.MapInfo.Title) ? ": " + General.Map.Data.MapInfo.Title : "");
				
				// Show map name and filename in caption
				this.Text = (mapchanged ? ChangedTitleMarker : "") + General.Map.DisplayTitle + " (" + General.Map.Options.CurrentName + maptitle + ") - " + programname;
			}
			else
			{
				// Show normal caption
				this.Text = programname;
			}
		}
		
		// Generic event that invokes the tagged action
		public void InvokeTaggedAction(object sender, EventArgs e)
		{
			string ilogprevious = InteractionLog.BeginAmbient(InteractionLog.Enabled ? InteractionLog.TriggerFor(sender) : null);
			try { InvokeTaggedActionCore(sender); }
			finally { InteractionLog.EndAmbient(ilogprevious); }
		}

		private void InvokeTaggedActionCore(object sender)
		{
			this.Update();
			
			if(sender is ToolStripItem)
				General.Actions.InvokeUserAction(((ToolStripItem)sender).Tag.ToString());
			else if(sender is Control)
				General.Actions.InvokeUserAction(((Control)sender).Tag.ToString());
			else
				General.Fail("InvokeTaggedAction used on an unexpected control.");
			
			this.Update();
		}

		// We're doing it in EndAction because it'll otherwise screw with the stored keys
		[EndAction("opencommandpalette")]
		public void OpenCommandPalette()
		{
			if (commandpalette == null)
			{
				// We have to add the command palette control manually because trying to use the designer will make the form explode
				commandpalette = new CommandPaletteControl(this);
				Controls.Add(commandpalette);
				display.Resize += delegate { if(commandpalette != null) commandpalette.Relayout(); };
			}

			commandpalette.Open();
		}

		#endregion

		#region ================== Window

		// This locks the window for updating
		internal void LockUpdate()
		{
			lockupdatecount++;
			if(lockupdatecount == 1) General.LockWindowUpdate(this.Handle);
		}

		// This unlocks for updating
		internal void UnlockUpdate()
		{
			lockupdatecount--;
			if(lockupdatecount == 0) General.LockWindowUpdate(IntPtr.Zero);
			if(lockupdatecount < 0) lockupdatecount = 0;
		}

		// This unlocks for updating
		/*internal void ForceUnlockUpdate()
		{
			if(lockupdatecount > 0) General.LockWindowUpdate(IntPtr.Zero);
			lockupdatecount = 0;
		}*/

		//mxd
		internal void UpdateMapChangedStatus()
		{
			if(General.Map == null || General.Map.IsChanged == mapchanged) return;
			mapchanged = General.Map.IsChanged;
			UpdateTitle();
		}
		
		// This sets the focus on the display for correct key input
		public bool FocusDisplay()
		{
			return display.Focus();
		}

		// Window is first shown
		private void MainForm_Shown(object sender, EventArgs e)
		{
			// Perform auto map loading action when the window is not delayed
			if(!General.DelayMainWindow) PerformAutoMapLoading();
		}

		// Auto map loading that must be done when the window is first shown after loading
		// but also before the window is shown when the -delaywindow parameter is given
		internal void PerformAutoMapLoading()
		{
			// Check if the command line arguments tell us to load something
			if(General.AutoLoadFile != null)
			{
				bool showdialog = false;
				MapOptions options = new MapOptions();

				// An archive always shows the open dialog, -map only preselecting a row
				bool archive = General.IsArchiveFile(General.AutoLoadFile);

				// Any of the options already given?
				if(General.AutoLoadMap != null)
				{
					Configuration mapsettings;

					// Try to find existing options in the settings file
					//string dbsfile = General.AutoLoadFile.Substring(0, General.AutoLoadFile.Length - 4) + ".dbs";
					string dbsfile = Path.ChangeExtension(General.AutoLoadFile, "dbs");
					if (!archive && File.Exists(dbsfile))
						try { mapsettings = new Configuration(dbsfile, true); }
						catch(Exception) { mapsettings = new Configuration(true); }
					else
						mapsettings = new Configuration(true);

					//mxd. Get proper configuration file
					bool longtexturenamessupported = false;
					string configfile = null;
					string compiler = null;

					// Set the script type of the map if provided.
					if (General.AutoLoadScriptConfig != null)
					{
						if(General.CompiledScriptConfigs.ContainsKey(General.AutoLoadScriptConfig))
						{
							compiler = General.AutoLoadScriptConfig;
						}
					}

					// Make sure the config file exists
					if(General.GetConfigurationInfo(General.AutoLoadConfig) != null)
						configfile = General.AutoLoadConfig;

					if (string.IsNullOrEmpty(configfile)) configfile = mapsettings.ReadSetting("gameconfig", "");
					if(configfile.Trim().Length == 0 || !General.ConfigurationInfoExist(configfile))
					{
						showdialog = true;
					}
					else
					{
						// Get if long texture names are supported from the game configuration
						ConfigurationInfo configinfo = General.GetConfigurationInfo(configfile);
						longtexturenamessupported = configinfo.Configuration.ReadSetting("longtexturenames", false);
					}

					// Set map name and other options
					options = new MapOptions(mapsettings, General.AutoLoadMap, longtexturenamessupported);

					// Set resource data locations
					options.CopyResources(General.AutoLoadResources);

					// Set strict patches
					options.StrictPatches = General.AutoLoadStrictPatches;
					
					// Set configuration file (constructor already does this, but we want this info from the cmd args if possible)
					options.ConfigFile = configfile;

					if (compiler != null)
					{
						options.ScriptCompiler = compiler;
					}
				}
				else
				{
					// No options given
					showdialog = true;
				}

				// Show open map dialog?
				if(archive)
				{
					General.OpenMapFile(General.AutoLoadFile, General.AutoLoadMap != null ? options : null);
				}
				else if(showdialog)
				{
					// Show open dialog
					General.OpenMapFile(General.AutoLoadFile, null);
				}
				else
				{
					// Open with options
					General.OpenMapFileWithOptions(General.AutoLoadFile, options);
				}
			}
		}

		// Window is loaded
		private void MainForm_Load(object sender, EventArgs e)
		{
			//mxd. Enable drag and drop
			this.AllowDrop = true;
			this.DragEnter += OnDragEnter;
			this.DragDrop += OnDragDrop;

			// For checking if the drop down should really be closed
			buttontest.DropDown.Closing += ButtonTestDropDown_Closing;

			// Info panel state?
			bool expandedpanel = General.Settings.ReadSetting("windows." + configname + ".expandedinfopanel", true);
			if(expandedpanel != IsInfoPanelExpanded) ToggleInfoPanel();

			StartFrameChain();
		}

		// Window receives focus
		private void MainForm_Activated(object sender, EventArgs e)
		{
			windowactive = true;

			//UpdateInterface();
			ResumeExclusiveMouseInput();
			ReleaseAllKeys();
#if MONO_WINFORMS
			if(!RestoreDockerInput()) FocusDisplay();
			ArmDisplayRecheck();
#else
			FocusDisplay();
#endif
		}

		// Window loses focus
		private void MainForm_Deactivate(object sender, EventArgs e)
		{
#if MONO_WINFORMS
			suppresscharkey = Keys.None;
			DisarmDisplayRecheck();
			RememberDockerInput();
			if(Enabled) dialoginput = null;
#endif
			windowactive = false;
			if(popupwatchkey == Keys.None) popupheldkey = Keys.None;

			BreakExclusiveMouseInput();
			ReleaseAllKeys();
		}

#if MONO_WINFORMS
		// A dialog closed before its first idle can leave Mono with no focus window, so no key reaches the map, and a
		// modal dialog's close can park it on a docker's split container. Rechecked at the first idle after activation;
		// after a modal dialog re-enables this window, until it is active again (at most RECHECK_MS).
		private const long RECHECK_MS = 500;
		private bool displayrecheck;
		private bool recheckposted;
		private readonly Stopwatch recheckdeadline = new Stopwatch();
		private Control dialoginput; // the docker input that had the keyboard when a modal dialog disabled this window

		protected override void OnEnabledChanged(EventArgs e)
		{
			base.OnEnabledChanged(e);
			if(Enabled)
			{
				ArmDisplayRecheck();
				recheckdeadline.Restart();
				// Idle may not come again before the next key, so also check once from the queue
				if(!recheckposted && IsHandleCreated && !IsDisposed)
				{
					recheckposted = true;
					BeginInvoke((System.Action)PostedDisplayRecheck);
				}
			}
			else
			{
				DisarmDisplayRecheck();
				recheckdeadline.Reset();
				dialoginput = (dockerspanel != null) ? dockerspanel.FocusedInput : null;
			}
		}

		private void ArmDisplayRecheck()
		{
			if(displayrecheck || IsDisposed) return;
			displayrecheck = true;
			Application.Idle += DisplayRecheckIdle;
		}

		private void DisarmDisplayRecheck()
		{
			if(!displayrecheck) return;
			displayrecheck = false;
			Application.Idle -= DisplayRecheckIdle;
		}

		private void DisplayRecheckIdle(object sender, EventArgs e) { DisplayRecheck(true); }

		// Mono may still move its focus window after this runs (onto a docker's split container), so the idle check stays armed
		private void PostedDisplayRecheck()
		{
			recheckposted = false;
			if(displayrecheck) DisplayRecheck(false);
		}

		private void DisplayRecheck(bool last)
		{
			// Re-enabled by a dialog's close but not active yet: stay armed for the next idle until the deadline
			if(!IsDisposed && Enabled && Visible && (Form.ActiveForm != this) && recheckdeadline.IsRunning
			   && (recheckdeadline.ElapsedMilliseconds < RECHECK_MS)) return;
			Control c = dialoginput;
			if(last)
			{
				DisarmDisplayRecheck();
				recheckdeadline.Reset();
				dialoginput = null;
			}
			if(IsDisposed || Disposing) return;
			if(KeyFocusLost() && FocusDockerInput(c)) return;
			if(DisplayFocusLost()) FocusDisplay();
		}

		// No focus window in this form, or Mono left it on a container (the end of the active control chain), which takes no keys
		private bool KeyFocusLost()
		{
			if(!ContainsFocus) return true;
			Control c = ActiveControl;
			while((c is IContainerControl) && (((IContainerControl)c).ActiveControl != null)) c = ((IContainerControl)c).ActiveControl;
			return (c is IContainerControl) && c.Focused;
		}

		// The map view is still the form's active control but has no keyboard focus, and nothing else claims it
		private bool DisplayFocusLost()
		{
			if(IsDisposed || Disposing || !Enabled || !Visible || (Form.ActiveForm != this)) return false;
			if((General.Map == null) || (display == null) || display.IsDisposed || !display.CanFocus) return false;
			if((ActiveControl != display) || display.Focused || ContainsFocus) return false;
			if((commandpalette != null) && commandpalette.Visible) return false;
			return (InputBlocker.Active == 0) && !MainMenuOpen();
		}

		private bool MainMenuOpen()
		{
			foreach(ToolStripItem item in menumain.Items)
				if((item is ToolStripDropDownItem) && ((ToolStripDropDownItem)item).Pressed) return true;
			return false;
		}

		private bool OtherFormsHidden()
		{
			foreach(Form f in Application.OpenForms)
				if((f != this) && f.Visible) return false;
			return true;
		}

		// The docker text input given the keyboard back on activation: the one that had it on deactivation, or the one
		// clicked to activate the window. Mono drops both before Activated runs, so they are recorded here.
		private Control dockerinput;
		private DockerClickWatch dockerclickwatch;

		private sealed class DockerClickWatch : IMessageFilter
		{
			private const int WM_LBUTTONDOWN = 0x201;
			private readonly MainForm form;

			public DockerClickWatch(MainForm form) { this.form = form; }

			public bool PreFilterMessage(ref Message m)
			{
				if(m.Msg != WM_LBUTTONDOWN) return false;
				Control c = Control.FromHandle(m.HWnd);
				if((c == null) || (c.FindForm() != form)) return false;
				// A click on a combo box's or spinner's inner edit
				if(!DockersControl.IsKeyboardInput(c) && DockersControl.IsKeyboardInput(c.Parent)) c = c.Parent;
				form.dockerinput = form.IsDockerInput(c) ? c : null;
				return false;
			}
		}

		private bool IsDockerInput(Control c)
		{
			return (c != null) && !c.IsDisposed && DockersControl.IsKeyboardInput(c) && (dockerspanel != null) && dockerspanel.Contains(c);
		}

		private void RememberDockerInput()
		{
			dockerinput = (dockerspanel != null) ? dockerspanel.FocusedInput : null;
			if(dockerclickwatch == null)
			{
				dockerclickwatch = new DockerClickWatch(this);
				Application.AddMessageFilter(dockerclickwatch);
			}
		}

		private void ForgetDockerInput()
		{
			dockerinput = null;
			if(dockerclickwatch == null) return;
			Application.RemoveMessageFilter(dockerclickwatch);
			dockerclickwatch = null;
		}

		// Gives the keyboard back to the recorded docker input when nothing else has taken it
		private bool RestoreDockerInput()
		{
			Control c = dockerinput;
			ForgetDockerInput();
			return FocusDockerInput(c);
		}

		private bool FocusDockerInput(Control c)
		{
			if(!IsDockerInput(c) || !c.CanFocus || dockerspanel.IsCollpased) return false;
			if((Form.ActiveForm != this) || (InputBlocker.Active != 0) || MainMenuOpen()) return false;
			if((commandpalette != null) && commandpalette.Visible) return false;
			return c.Focus();
		}

		protected override void OnFormClosed(FormClosedEventArgs e)
		{
			ForgetDockerInput();
			dialoginput = null;
			base.OnFormClosed(e);
		}
#endif

		//mxd. Looks like in some cases StartMouseExclusive is called before app aquires the mouse
		// which results in setting Cursor.Clip not taking effect.
		private void MainForm_MouseCaptureChanged(object sender, EventArgs e)
		{
			if(mouseexclusive && mouseexclusivebreaklevel == 0 && windowactive && mouseinside && Cursor.Clip != display.RectangleToScreen(display.ClientRectangle))
				Cursor.Clip = display.RectangleToScreen(display.ClientRectangle);
		}

		// Window is being closed
		protected override void OnFormClosing(FormClosingEventArgs e) 
		{
			base.OnFormClosing(e);
			if(e.CloseReason == CloseReason.ApplicationExitCall) return;

			// The map close below would defer the save offer to a message that never runs on exit
			if((General.Macros != null) && General.Macros.IsRecording) General.Macros.StopRecording(true);

			// Close the map
			if(General.CloseMap()) 
			{
				General.WriteLogLine("Closing main interface window...");

				// Stop timers
				statusflasher.Stop();
				statusresetter.Stop();
				blinkTimer.Stop(); //mxd

				// Stop exclusive mode, if any is active
				StopExclusiveMouseInput();
				StopProcessing();
				if(framechain != null) Application.Idle -= FrameChainIdle;
#if MONO_WINFORMS
				DisarmDisplayRecheck();
#endif

				// Unbind methods
				General.Actions.UnbindMethods(this);

				// Determine window state to save
				General.Settings.WriteSetting("windows." + configname + ".expandedinfopanel", IsInfoPanelExpanded);

				// Save recent files
				SaveRecentFiles();

				// Terminate the program
				General.Terminate(true);
			} 
			else 
			{
				// Cancel the close
				e.Cancel = true;
			}
		}

		//mxd
		private void OnDragEnter(object sender, DragEventArgs e) 
		{
			if(e.Data.GetDataPresent(DataFormats.FileDrop))
			{
				e.Effect = DragDropEffects.Copy;
			} 
			else 
			{
				e.Effect = DragDropEffects.None;
			}
		}

		//mxd
		private void OnDragDrop(object sender, DragEventArgs e)
		{
			if(e.Data.GetDataPresent(DataFormats.FileDrop)) 
			{
				string[] filepaths = (string[])e.Data.GetData(DataFormats.FileDrop);
				if(filepaths.Length != 1) 
				{
					General.Interface.DisplayStatus(StatusType.Warning, "Cannot open multiple files at once!");
					return;
				}

				if(!File.Exists(filepaths[0])) 
				{
					General.Interface.DisplayStatus(StatusType.Warning, "Cannot open \"" + filepaths[0] + "\": file does not exist!");
					return;
				}

				string ext = Path.GetExtension(filepaths[0]);
				if((string.IsNullOrEmpty(ext) || ext.ToLower() != ".wad") && !General.IsArchiveFile(filepaths[0]))
				{
					General.Interface.DisplayStatus(StatusType.Warning, "Cannot open \"" + filepaths[0] + "\": only WAD, PK3 and ZIP files can be loaded this way!");
					return;
				}

				// If we call General.OpenMapFile here, it will lock the source window in the waiting state untill OpenMapOptionsForm is closed.
				Timer t = new GuardedTimer { Tag = filepaths[0], Interval = 10 };
				t.Tick += OnDragDropTimerTick;
				t.Start();
			}
		}

		private void OnDragDropTimerTick(object sender, EventArgs e)
		{
			Timer t = sender as Timer;
			if(t != null)
			{
				t.Stop();
				string targetwad = t.Tag.ToString();
				this.Update(); // Update main window
				General.OpenMapFile(targetwad, null);
				UpdateGZDoomPanel();
			}
		}

		#endregion

		#region ================== Statusbar

		// This updates the status bar
		private void UpdateStatusbar()
		{
			// Map open?
			if(General.Map != null)
			{
				// Enable items
				xposlabel.Enabled = true;
				yposlabel.Enabled = true;
				poscommalabel.Enabled = true;
				zoomlabel.Enabled = true;
				buttonzoom.Enabled = true;
				gridlabel.Enabled = true;
				itemgrid05.Visible = General.Map.UDMF; //mxd
				itemgrid025.Visible = General.Map.UDMF; //mxd
				itemgrid0125.Visible = General.Map.UDMF; //mxd
				buttongrid.Enabled = true;
				configlabel.Text = General.Map.Config.Name;
				
				//mxd. Raise grid size to 1 if it was lower and the map isn't in UDMF
				if(!General.Map.UDMF && (General.Map.Grid.GridSizeF < GridSetup.MINIMUM_GRID_SIZE || General.Map.Grid.GridSizeYF < GridSetup.MINIMUM_GRID_SIZE))
					General.Map.Grid.SetGridSize(Math.Max(General.Map.Grid.GridSizeF, GridSetup.MINIMUM_GRID_SIZE));
			}
			else
			{
				// Disable items
				xposlabel.Text = "--";
				yposlabel.Text = "--";
				xposlabel.Enabled = false;
				yposlabel.Enabled = false;
				poscommalabel.Enabled = false;
				zoomlabel.Enabled = false;
				buttonzoom.Enabled = false;
				gridlabel.Enabled = false;
				buttongrid.Enabled = false;
				configlabel.Text = "";
			}
			
			UpdateStatusIcon();
		}
		
		// This flashes the status icon
		private void statusflasher_Tick(object sender, EventArgs e)
		{
			statusflashicon = !statusflashicon;
			UpdateStatusIcon();
			statusflashcount--;
			if(statusflashcount == 0) statusflasher.Stop();
		}
		
		// This resets the status to ready
		private void statusresetter_Tick(object sender, EventArgs e)
		{
			DisplayReady();
		}
		
		// This changes status text
		public void DisplayStatus(StatusType type, string message) { DisplayStatus(new StatusInfo(type, message)); }
		public void DisplayStatus(StatusInfo newstatus)
		{
			// Stop timers
			if(!newstatus.displayed)
			{
				statusresetter.Stop();
				statusflasher.Stop();
				statusflashicon = false;
			}
			
			// Determine what to do specifically for this status type
			switch(newstatus.type)
			{
				// Shows information without flashing the icon.
				case StatusType.Ready: //mxd
				case StatusType.Selection: //mxd
				case StatusType.Info:
					if(!newstatus.displayed)
					{
						statusresetter.Interval = INFO_RESET_DELAY;
						statusresetter.Start();
					}
					break;
					
				// Shows action information and flashes up the status icon once.	
				case StatusType.Action:
					if(!newstatus.displayed)
					{
						statusflashicon = true;
						statusflasher.Interval = ACTION_FLASH_INTERVAL;
						statusflashcount = ACTION_FLASH_COUNT;
						statusflasher.Start();
						statusresetter.Interval = ACTION_RESET_DELAY;
						statusresetter.Start();
					}
					break;
					
				// Shows a warning, makes a warning sound and flashes a warning icon.
				case StatusType.Warning:
					if(!newstatus.displayed)
					{
						MessageBeep(MessageBeepType.Warning);
						statusflasher.Interval = WARNING_FLASH_INTERVAL;
						statusflashcount = WARNING_FLASH_COUNT;
						statusflasher.Start();
						statusresetter.Interval = WARNING_RESET_DELAY;
						statusresetter.Start();
					}
					break;
			}
			
			// Update status description
			status = newstatus;
			status.displayed = true;
#if MONO_WINFORMS
			statustext = status.ToString() ?? string.Empty; //mxd. message -> ToString()
			FitStatusText();
#else
			statuslabel.Text = status.ToString(); //mxd. message -> ToString()
#endif
			
			// Update icon as well
			UpdateStatusIcon();
			
			// Refresh
			statusbar.Invalidate();
			//this.Update(); // ano - this is unneeded afaict and slow
		}
		
		// A status text wider than its label is cut with "..." and shown whole as the tooltip: Mono doesn't clip
		// it, so a long one painted over the labels beside it
		private void FitStatusText()
		{
			if(statustext == null) return; // the designer's startup text stays until the first status
			string full = statustext;
			// The room is what the other items leave: on Mono the spring label's own width follows its text
			int room = statusbar.DisplayRectangle.Width - statuslabel.Margin.Horizontal - statuslabel.Padding.Horizontal
				- (statuslabel.Image != null ? statuslabel.Image.Width + 4 : 0) - 8;
			foreach(ToolStripItem item in statusbar.Items)
				if(item != statuslabel && item.Available) room -= item.Width + item.Margin.Horizontal;
			if(full == fittedtext && room == fittedroom) return;
			fittedtext = full;
			fittedroom = room;

			string shown = full;
			if(room > 0 && TextRenderer.MeasureText(full, statuslabel.Font).Width > room)
			{
				int lo = 0, hi = full.Length;
				while(lo < hi)
				{
					int mid = (lo + hi + 1) / 2;
					if(TextRenderer.MeasureText(full.Substring(0, mid) + "...", statuslabel.Font).Width <= room) lo = mid;
					else hi = mid - 1;
				}
				shown = full.Substring(0, lo).TrimEnd() + "...";
			}
			if(statuslabel.Text != shown) statuslabel.Text = shown;
			string tip = (shown != full ? full : null);
			if(statuslabel.ToolTipText != tip) statuslabel.ToolTipText = tip;
		}

		// This changes status text to Ready
		public void DisplayReady()
		{
			DisplayStatus(StatusType.Ready, null);
		}
		
		// This updates the status icon
		private void UpdateStatusIcon()
		{
			int statusicon = 0;
			int statusflashindex = statusflashicon ? 1 : 0;
			
			// Loading icon?
			if((General.Map != null) && (General.Map.Data != null) && General.Map.Data.IsLoading)
				statusicon = 1;
			
			// Status type
			switch(status.type)
			{
				case StatusType.Ready:
				case StatusType.Info:
				case StatusType.Action:
				case StatusType.Selection: //mxd
					statuslabel.Image = STATUS_IMAGES[statusflashindex, statusicon];
					break;
				
				case StatusType.Busy:
					statuslabel.Image = STATUS_IMAGES[statusflashindex, 2];
					break;
					
				case StatusType.Warning:
					statuslabel.Image = STATUS_IMAGES[statusflashindex, 3];
					break;
			}
		}
		
		// This changes coordinates display
		public void UpdateCoordinates(Vector2D coords){ UpdateCoordinates(coords, false); } //mxd
		public void UpdateCoordinates(Vector2D coords, bool snaptogrid)
		{
			//mxd
			if(snaptogrid) coords = General.Map.Grid.SnappedToGrid(coords);
			
			// X position
			xposlabel.Text = (double.IsNaN(coords.x) ? "--" : coords.x.ToString("####0"));

			// Y position
			yposlabel.Text = (double.IsNaN(coords.y) ? "--" : coords.y.ToString("####0"));
		}

		// This changes zoom display
		internal void UpdateZoom(float scale)
		{
			// Update scale label
			zoomlabel.Text = (float.IsNaN(scale) ? "--" : (scale * 100).ToString("##0") + "%");
		}

		// Zoom to a specified level
		private void itemzoomto_Click(object sender, EventArgs e)
		{
			// In classic mode?
			if(General.Map != null && General.Editing.Mode is ClassicMode)
			{
				// Requested from menu?
				ToolStripMenuItem item = sender as ToolStripMenuItem;
				if(item != null)
				{
					// Get integral zoom level
					int zoom = int.Parse(item.Tag.ToString(), CultureInfo.InvariantCulture);

					// Zoom now
					((ClassicMode)General.Editing.Mode).SetZoom(zoom / 100f);
				}
			}
		}

		// Zoom to fit in screen
		private void itemzoomfittoscreen_Click(object sender, EventArgs e)
		{
			// In classic mode?
			if(General.Map != null && General.Editing.Mode is ClassicMode)
				((ClassicMode)General.Editing.Mode).CenterInScreen();
		}

		// This changes grid display
		internal void UpdateGrid(GridSetup grid)
		{
			string text = (grid == null ? "--" : grid.LabelText());
			itempolargrid.Checked = (grid != null && grid.Polar);

			// Longer forms ("64 x 32 mp", "32 mp, 16 spokes") widen the label, never below its designed width
			if(gridlabelwidth == 0) gridlabelwidth = gridlabel.Width;
			int needed = TextRenderer.MeasureText(text, gridlabel.Font).Width + gridlabel.Padding.Horizontal + (int)Math.Round(16 * DPIScaler.Width);
			int width = Math.Max(gridlabelwidth, needed);
			if(gridlabel.Width == width && gridlabel.Text == text) return;

			// A width change alone doesn't lay the status bar out again on Mono
			gridlabel.Width = width;
			gridlabel.Text = text;
			if(gridlabel.Owner != null) gridlabel.Owner.PerformLayout();
		}

		// Set grid to a specified size
		private void itemgridsize_Click(object sender, EventArgs e)
		{
			if(General.Map == null) return;

			// In classic mode?
			if(General.Editing.Mode is ClassicMode)
			{
				// Requested from menu?
				ToolStripMenuItem item = sender as ToolStripMenuItem;
				if(item != null)
				{
					//mxd. Get decimal zoom level
					float size = float.Parse(item.Tag.ToString(), CultureInfo.InvariantCulture);

					//mxd. Disable automatic grid resizing
					DisableDynamicGridResize();

					// Change grid size
					General.Map.Grid.SetGridSize(size);
					
					// Redraw display
					RedrawDisplay();
				}
			}
		}

		// Show grid setup
		private void itemgridcustom_Click(object sender, EventArgs e)
		{
			if(General.Map != null) GridSetup.ShowGridSetup();
		}
		
		#endregion

		#region ================== Display

		// This shows the splash screen on display
		internal void ShowSplashDisplay()
		{
			// Change display to show splash logo
			display.SetSplashLogoDisplay();
			display.Cursor = Cursors.Default;
			this.Update();
		}
		
		// This clears the display
		internal void ClearDisplay()
		{
			// Clear the display
			display.SetManualRendering();
			this.Update();
		}

		internal void ArmCursor2DPick()
		{
			// Some modes set their pointer only on engage, so put theirs back when the pick ends
			if(!cursor2dpick.IsArmed) cursor2dpickrestore = display.Cursor;
			cursor2dpick.Arm(General.Editing.Mode);
			SetCursor(Cursors.Cross);
			DisplayStatus(StatusType.Info, "Click on the map to place the 2D cursor. Right-click or Esc cancels.");
		}

		private void EndCursor2DPick(string status)
		{
			cursor2dpick.Cancel();
			SetCursor(cursor2dpickrestore ?? Cursors.Default);
			cursor2dpickrestore = null;
			if(status != null) DisplayStatus(StatusType.Info, status);
		}

		// This sets the display cursor
		public void SetCursor(Cursor cursor)
		{
			// Only when a map is open
			if(General.Map != null) display.Cursor = cursor;
		}

		// This redraws the display on the next paint event
		public void RedrawDisplay()
		{
			if((General.Map != null) && (General.Editing.Mode != null))
			{
				General.Plugins.OnEditRedrawDisplayBegin();
				General.Editing.Mode.OnRedrawDisplay();
				General.Plugins.OnEditRedrawDisplayEnd();
				FrameTiming.Lap(FrameBucket.Draw);
				statistics.UpdateStatistics(); //mxd
				FrameTiming.Lap(FrameBucket.Ui);
			}
			else
			{
				display.Invalidate();
			}
		}

		// This event is called when a repaint is needed
		private void display_Paint(object sender, PaintEventArgs e)
		{
			if(General.Map != null)
			{
				if(General.Editing.Mode != null)
				{
					if(!displayresized) General.Editing.Mode.OnPresentDisplay();
				}
				else
				{
					if(General.Colors != null)
						e.Graphics.Clear(Color.FromArgb(General.Colors.Background.ToInt()));
					else
						e.Graphics.Clear(SystemColors.ControlDarkDark);
				}
			}
		}
		
		// Redraw requested
		private void redrawtimer_Tick(object sender, EventArgs e)
		{
			// Disable timer (only redraw once)
			redrawtimer.Enabled = false;

			// Don't do anything when minimized (mxd)
			if(this.WindowState == FormWindowState.Minimized) return;

			// Resume control layouts
			//if(displayresized) General.LockWindowUpdate(IntPtr.Zero);

			// Map opened?
			if(General.Map != null)
			{
				// Display was resized? Skip the projection while a map load hasn't created its DataManager yet
				if(displayresized && General.Map.Data != null)
				{
					//mxd. Aspect ratio may've been changed
					General.Map.CRenderer3D.CreateProjection();
				}

				// This is a dirty trick to give the display a new mousemove event with correct arguments
				if(mouseinside)
				{
					Point mousepos = Cursor.Position;
					Cursor.Position = new Point(mousepos.X + 1, mousepos.Y + 1);
					Cursor.Position = mousepos;
				}
				
				// Redraw now
				RedrawDisplay();
			}

			// Display resize is done
			displayresized = false;
		}

		// Display size changes
		private void display_Resize(object sender, EventArgs e)
		{
			// Resizing
			//if(!displayresized) General.LockWindowUpdate(display.Handle);
			displayresized = true;
			ReclipExclusiveMouse();
			visualgadgets.OnDisplayResize(display.ClientSize);

			//mxd. Separators may need updating
			UpdateSeparators(false);
			
			// Request redraw
			if(!redrawtimer.Enabled) redrawtimer.Enabled = true;
		}
		
		// This requests a delayed redraw
		public void DelayedRedraw()
		{
			// Request redraw
			if(!redrawtimer.Enabled) redrawtimer.Enabled = true;
		}
		
		// Mouse click
		private void display_MouseClick(object sender, MouseEventArgs e)
		{
			if(cursor2dpick.MouseClick(e.Button)) return;
			if(RouteGadgetClick(e)) return;
			if((General.Map != null) && (General.Editing.Mode != null))
			{
				General.Plugins.OnEditMouseClick(e);
				General.Editing.Mode.OnMouseClick(e);
			}
		}

		// Mouse doubleclick
		private void display_MouseDoubleClick(object sender, MouseEventArgs e)
		{
			if(cursor2dpick.MouseDoubleClick(e.Button)) return;
			if(RouteGadgetClick(e)) return;
			if((General.Map != null) && (General.Editing.Mode != null))
			{
				General.Plugins.OnEditMouseDoubleClick(e);
				General.Editing.Mode.OnMouseDoubleClick(e);
			}
		}

		// Mouse down
		private void display_MouseDown(object sender, MouseEventArgs e)
		{
			int key = 0;
			
			LoseFocus(this, EventArgs.Empty);
			
			int mod = 0;
			if(alt) mod |= (int)Keys.Alt;
			if(shift) mod |= (int)Keys.Shift;
			if(ctrl) mod |= (int)Keys.Control;
			
			// Apply button
			mousebuttons |= e.Button;

			if(cursor2dpick.IsArmed && General.Map == null) cursor2dpick.Cancel();
			switch(cursor2dpick.MouseDown(e.Button, General.Editing.Mode))
			{
				case Cursor2DPickInput.Place:
					EndCursor2DPick(null);
					General.Map.PlaceCursor2DAtPoint(General.Map.Renderer2D.DisplayToMap(new Vector2D(e.X, e.Y)));
					return;
				case Cursor2DPickInput.Cancel:
					EndCursor2DPick("Cancelled placing the 2D cursor.");
					return;
			}

			// A press on a Visual mode gadget is the gadget's, with its release
			if(RouteGadgetDown(e)) return;
			
			// Create key
			switch(e.Button)
			{
				case MouseButtons.Left: key = (int)Keys.LButton; break;
				case MouseButtons.Middle: key = (int)Keys.MButton; break;
				case MouseButtons.Right: key = (int)Keys.RButton; break;
				case MouseButtons.XButton1: key = (int)Keys.XButton1; break;
				case MouseButtons.XButton2: key = (int)Keys.XButton2; break;
			}
			
			// Invoke any actions associated with this key
			General.Actions.KeyPressed(key | mod);
			
			// Invoke on editing mode
			if((General.Map != null) && (General.Editing.Mode != null))
			{
				General.Plugins.OnEditMouseDown(e);
				General.Editing.Mode.OnMouseDown(e);
			}
		}

		// Mouse enters
		private void display_MouseEnter(object sender, EventArgs e)
		{
			mouseinside = true;
			//mxd. Skip when in mouseexclusive (e.g. Visual) mode to avoid mouse disappearing when moving it
			// on top of inactive editor window while Visual mode is active
			if((General.Map != null) && (mouseinput == null) && (General.Editing.Mode != null) && !mouseexclusive)
			{
				General.Plugins.OnEditMouseEnter(e);
				General.Editing.Mode.OnMouseEnter(e);
				bool hoverfocus = (Application.OpenForms.Count == 1 || editformopen);
#if MONO_WINFORMS
				// A hidden tool window (Find and Replace, Map Analysis) stays in OpenForms
				if(!hoverfocus) hoverfocus = OtherFormsHidden() && DisplayFocusLost();
#endif
				// Leave docker typing alone until the user clicks the map.
				if(hoverfocus && (commandpalette == null || !commandpalette.Visible) && !dockerspanel.IsFocused)
					display.Focus();
			}
		}

		// Mouse leaves
		private void display_MouseLeave(object sender, EventArgs e)
		{
			mouseinside = false;
			RouteGadgetLeave();
			if((General.Map != null) && (mouseinput == null) && (General.Editing.Mode != null))
			{
				General.Plugins.OnEditMouseLeave(e);
				General.Editing.Mode.OnMouseLeave(e);
			}
		}

		// Mouse moves
		private void display_MouseMove(object sender, MouseEventArgs e)
		{
			// A button whose press the pick swallowed must not start a drag in the mode
			if((e.Button & cursor2dpick.Held) != 0)
				e = new MouseEventArgs(e.Button & ~cursor2dpick.Held, e.Clicks, e.X, e.Y, e.Delta);

			// Over a Visual mode gadget the mode keeps its last point, so its highlight stays the slice's target
			if(RouteGadgetMove(e)) return;

			if((General.Map != null) && (mouseinput == null) && (General.Editing.Mode != null))
			{
				General.Plugins.OnEditMouseMove(e);
				General.Editing.Mode.OnMouseMove(e);
			}

			// Modes set their own hover cursors on move; keep the crosshair while a pick is armed
			if(cursor2dpick.IsArmed) SetCursor(Cursors.Cross);
		}

		// Mouse up
		private void display_MouseUp(object sender, MouseEventArgs e)
		{
			int key = 0;
			
			int mod = 0;
			if(alt) mod |= (int)Keys.Alt;
			if(shift) mod |= (int)Keys.Shift;
			if(ctrl) mod |= (int)Keys.Control;
			
			// Apply button
			mousebuttons &= ~e.Button;
			if(cursor2dpick.MouseUp(e.Button)) return;
			if(RouteGadgetUp(e)) return;
			
			// Create key
			switch(e.Button)
			{
				case MouseButtons.Left: key = (int)Keys.LButton; break;
				case MouseButtons.Middle: key = (int)Keys.MButton; break;
				case MouseButtons.Right: key = (int)Keys.RButton; break;
				case MouseButtons.XButton1: key = (int)Keys.XButton1; break;
				case MouseButtons.XButton2: key = (int)Keys.XButton2; break;
			}
			
			// Invoke any actions associated with this key
			General.Actions.KeyReleased(key | mod);

			// Invoke on editing mode
			if((General.Map != null) && (General.Editing.Mode != null))
			{
				General.Plugins.OnEditMouseUp(e);
				General.Editing.Mode.OnMouseUp(e);
			}
		}
		
		#endregion

		#region ================== Input
		
		// This is a tool to lock the mouse in exclusive mode
		private void StartMouseExclusive()
		{
			// Not already locked?
			if(mouseinput == null)
			{
				// Start special input device
				mouseinput = new MouseInput(this);
				if(pointerstalltimer != null)
				{
					PointerStallWatchdog.Arm();
					pointerstalltimer.Start();
				}

				// Lock and hide the mouse in window
				Cursor.Position = display.PointToScreen(new Point(display.ClientSize.Width / 2, display.ClientSize.Height / 2)); //mxd
				Cursor.Clip = display.RectangleToScreen(display.ClientRectangle);
				Cursor.Hide();
			}
		}

		// This is a tool to unlock the mouse
		private void StopMouseExclusive()
		{
			// Locked?
			if(mouseinput != null)
			{
				// After a stall released the pointer, it stays where the user moved it
				bool keeppointer = suppressstopwarp;
				if(pointerstalltimer != null)
				{
					pointerstalltimer.Stop();
					PointerStallResume resume = PointerStallWatchdog.Disarm();
					if(resume != null)
					{
						keeppointer = true;
						LogPointerStallResume(resume, false, SyncPointerStallGrab(resume));
					}
				}

				// Stop special input device
				mouseinput.Dispose();
				mouseinput = null;

				// Release and show the mouse
				Cursor.Clip = Rectangle.Empty;
				if(!keeppointer) Cursor.Position = display.PointToScreen(new Point(display.ClientSize.Width / 2, display.ClientSize.Height / 2));
				Cursor.Show();
			}
		}
		
		private void PointerStallPing()
		{
			PointerStallResume resume = PointerStallWatchdog.Ping();
			if(resume != null) OnPointerStallResume(resume);
		}

		private void OnPointerStallResume(PointerStallResume resume)
		{
			bool grabreleased = SyncPointerStallGrab(resume);
			bool unlocked = false;
			Rectangle view = display.RectangleToScreen(display.ClientRectangle);
			if(!view.Contains(Cursor.Position) && (General.Editing.Mode is VisualMode) && !VisualCursorFree)
			{
				// The pointer left the view during the stall: unlock the cursor instead of pulling it back
				suppressstopwarp = true;
				try { General.Actions.InvokeAction("builder_unlockcursor"); }
				finally { suppressstopwarp = false; }
				unlocked = VisualCursorFree;
			}

			if(!unlocked)
			{
				// Still captured: hide the cursor again, and don't count the stall's motion as mouse look
				PointerStallWatchdog.Rehide();
				if(mouseinput != null) mouseinput.Rebaseline();
			}
			LogPointerStallResume(resume, unlocked, grabreleased);

			// Without the grab, a button let go outside the window never reported its release
			if(grabreleased) ReleaseAllKeys();
		}

		// The watchdog ungrabbed on the X server only: Mono's own grab state follows here, on the UI thread.
		// Only after an ungrab was sent, if late, so a capture taken since then is not dropped for nothing
		private static bool SyncPointerStallGrab(PointerStallResume resume)
		{
			bool sent = resume.Grab == PointerStallWatchdog.GrabSent
				|| (resume.Grab == PointerStallWatchdog.GrabTimedOut && PointerStallWatchdog.UngrabIdle);
			return sent && MonoPointerGrab.ReleaseManaged();
		}

		private static void LogPointerStallResume(PointerStallResume resume, bool unlocked, bool grabreleased)
		{
			General.WriteLogLine(resume.Describe(unlocked, grabreleased));
			InteractionLog.PointerRelease(resume, unlocked, grabreleased);
		}

		// This requests exclusive mouse input
		public void StartExclusiveMouseInput()
		{
			// Only when not already in exclusive mode
			if(!mouseexclusive)
			{
				General.WriteLogLine("Starting exclusive mouse input mode...");
				
				// Inside a break (e.g. a held cursor unlock released as a dialog opens) the last resume captures
				mouseexclusive = true;
				if(mouseexclusivebreaklevel == 0) StartMouseExclusive();
			}
		}
		
		// This stops exclusive mouse input
		public void StopExclusiveMouseInput()
		{
			// Only when in exclusive mode
			if(mouseexclusive)
			{
				General.WriteLogLine("Stopping exclusive mouse input mode...");

				// Stop special input device
				StopMouseExclusive();
				mouseexclusive = false;
				mouseexclusivebreaklevel = 0;
			}
		}

		// This temporarely breaks exclusive mode and counts the break level, also while the visual cursor is unlocked
		public void BreakExclusiveMouseInput()
		{
			TryBreakExclusiveMouseInput();
		}

		// The break, telling whether it was counted so a caller pairs exactly one resume with it
		internal bool TryBreakExclusiveMouseInput()
		{
			// Stop special input device
			if(mouseexclusive) StopMouseExclusive();

			// Count the break level, so a relock inside the break waits for the last resume
			if(!mouseexclusive && !VisualCursorFree) return false;
			mouseexclusivebreaklevel++;
			return true;
		}

		// This resumes exclusive mode from a break when all breaks have been called to resume
		public void ResumeExclusiveMouseInput()
		{
			// An unpaired resume (a dialog that never deactivated us) stays a no-op at level 0
			if(mouseexclusivebreaklevel > 0)
			{
				// Decrease break level
				mouseexclusivebreaklevel--;

				// All break levels resumed? Then lock the mouse again.
				if(mouseexclusive && mouseexclusivebreaklevel == 0) StartMouseExclusive();
			}
		}

		// This releases all keys
		internal void ReleaseAllKeys([CallerMemberName] string caller = "")
		{
			// The held actions end here with their keys still down: those ends must not pick (counted: an end may open a popup that releases again)
			ForcedEndDepth++;
			try
			{
				General.Actions.ReleaseAllKeys(caller);
				if(commandpalette != null) commandpalette.ForgetCloseKey();
				if(modifierhints != null) { modifierhints.Release(); UpdateModifierHintsPoll(); }
				mousebuttons = MouseButtons.None;
				shift = false;
				ctrl = false;
				alt = false;
			}
			finally { ForcedEndDepth--; }
		}
		
		// When the mouse wheel is changed
		protected override void OnMouseWheel(MouseEventArgs e)
		{
			int mod = 0;
			if(alt) mod |= (int)Keys.Alt;
			if(shift) mod |= (int)Keys.Shift;
			if(ctrl) mod |= (int)Keys.Control;

			// Only send key events when the main window can be focused (i.e. no modal dialogs are open)
			bool forview = CanFocus;
#if MONO_WINFORMS
			// Mono bubbles every wheel up here, including one the router sent to a docker's list
			forview = forview && MonoWheelRouter.DisplayOwnsWheel(display);
#endif
			// A gadget that takes the wheel (the quick menu strip) scrolls instead of the wheel bindings
			if(forview && RouteGadgetWheel(e)) forview = false;
			if (forview)
			{
				// Scrollwheel up?
				if (e.Delta > 0)
				{
					// Invoke actions for scrollwheel
					//for(int i = 0; i < e.Delta; i += 120)
					General.Actions.KeyPressed((int)SpecialKeys.MScrollUp | mod);
					General.Actions.KeyReleased((int)SpecialKeys.MScrollUp | mod);
				}
				// Scrollwheel down?
				else if (e.Delta < 0)
				{
					// Invoke actions for scrollwheel
					//for(int i = 0; i > e.Delta; i -= 120)
					General.Actions.KeyPressed((int)SpecialKeys.MScrollDown | mod);
					General.Actions.KeyReleased((int)SpecialKeys.MScrollDown | mod);
				}
			}
			
			// Let the base know
			base.OnMouseWheel(e);
		}

		// [ZZ]
		private void OnMouseHWheel(int delta)
		{
			int mod = 0;
			if (alt) mod |= (int)Keys.Alt;
			if (shift) mod |= (int)Keys.Shift;
			if (ctrl) mod |= (int)Keys.Control;

			// Scrollwheel left?
			if (delta < 0)
			{
				General.Actions.KeyPressed((int)SpecialKeys.MScrollLeft | mod);
				General.Actions.KeyReleased((int)SpecialKeys.MScrollLeft | mod);
			}
			else if (delta > 0)
			{
				General.Actions.KeyPressed((int)SpecialKeys.MScrollRight | mod);
				General.Actions.KeyReleased((int)SpecialKeys.MScrollRight | mod);
			}

			// base? what base?
		}
		
		private void MainForm_PreviewKeyDown(object sender, PreviewKeyDownEventArgs e)
		{
			if (e.KeyCode == Keys.F10)
				e.IsInputKey = true;
		}

#if MONO_WINFORMS
		private Keys suppresscharkey;

		// Mono runs menu mnemonics for WM_SYSCHAR even after SuppressKeyPress.
		protected override bool ProcessDialogChar(char charCode)
		{
			return suppresscharkey != Keys.None || base.ProcessDialogChar(charCode);
		}
#endif

		private void MainForm_KeyDown(object sender, KeyEventArgs e)
		{
			HandleEditorKeyDown(e);
#if MONO_WINFORMS
			suppresscharkey = e.SuppressKeyPress ? e.KeyCode : Keys.None;
#endif
		}

		private void HandleEditorKeyDown(KeyEventArgs e)
		{
			// Keys typed into the command palette are its own, Escape included
			if((commandpalette != null) && commandpalette.SwallowKeyDown(e.KeyCode))
			{
				// The auto-repeat of the key that closed it is not a new press either
				if(!commandpalette.OwnsKeys) { e.Handled = true; e.SuppressKeyPress = true; }
				return;
			}
			if(toolbardrag != null && toolbardrag.HandleKeyDown(e)) return;
			// Auto-repeat of a key that opened a popup and is still held: not a new press
			if(popupheldkey != Keys.None && e.KeyCode == popupheldkey)
			{
				e.Handled = true;
				e.SuppressKeyPress = true;
				return;
			}
			modifierhints.KeyDown(e.KeyData);
			UpdateModifierHintsPoll();
			int mod = 0;
			
			// Keep key modifiers
			alt = e.Alt;
			shift = e.Shift;
			ctrl = e.Control;
			if(alt) mod |= (int)Keys.Alt;
			if(shift) mod |= (int)Keys.Shift;
			if(ctrl) mod |= (int)Keys.Control;

			// Escape cancels a pending 2D cursor pick, wherever the focus is, instead of reaching builder_cancelmode
			if(cursor2dpick.KeyDown(e.KeyData))
			{
				EndCursor2DPick("Cancelled placing the 2D cursor.");
				e.Handled = true;
				return;
			}

			// Don't process any keys when they are meant for other input controls
			if((e.KeyData != Keys.None) && ((ActiveControl == null) || (ActiveControl == display)))
			{
				// Invoke any actions associated with this key
				UpdateModifiersForcedEnd(mod);
				e.Handled = General.Actions.KeyPressed((int)e.KeyData);
				
				// Invoke on editing mode
				if((General.Map != null) && (General.Editing.Mode != null))
				{
					General.Plugins.OnEditKeyDown(e);
					General.Editing.Mode.OnKeyDown(e);
				}

				// Handled
				if(e.Handled)
					e.SuppressKeyPress = true;
			}
			
			// F1 pressed?
			if((e.KeyCode == Keys.F1) && (e.Modifiers == Keys.None))
			{
				// No action bound to F1?
				Actions.Action[] f1actions = General.Actions.GetActionsByKey((int)e.KeyData);
				if(f1actions.Length == 0)
				{
					// If we don't have any map open, show the Main Window help
					// otherwise, give the help request to the editing mode so it
					// can open the appropriate help file.
					if((General.Map == null) || (General.Editing.Mode == null))
					{
						General.ShowHelp("introduction.html");
					}
					else
					{
						General.Editing.Mode.OnHelp();
					}
				}
			}

			if (e.KeyCode == Keys.F10)
			{
				Actions.Action[] f10actions = General.Actions.GetActionsByKey((int)e.KeyData);
				if (f10actions.Length > 0)
				{
					e.SuppressKeyPress = true;
					e.Handled = true;
				}
			}
		}

		// When a key is released
		private void MainForm_KeyUp(object sender, KeyEventArgs e)
		{
			HandleEditorKeyUp(e, false);
		}

		// The release of a key pressed here that an owned form received instead
		internal void ForwardHeldKeyRelease(KeyEventArgs e)
		{
			// A popup's still-held key left pressedkeys at the popup's ReleaseAllKeys
			if(popupheldkey != Keys.None && e.KeyCode == popupheldkey) popupheldkey = Keys.None;
			OwnedFormKeyRelease.Forward(e, General.Actions.IsKeyHeld, copy => HandleEditorKeyUp(copy, true));
		}

		// A forwarded release skips the focus test: its press already passed it
		private void HandleEditorKeyUp(KeyEventArgs e, bool forwarded)
		{
#if MONO_WINFORMS
			if(e.KeyCode == suppresscharkey) suppresscharkey = Keys.None;
#endif
			if(popupwatchkey != Keys.None && e.KeyCode == popupwatchkey) popupwatchreleased = true;
			if(popupheldkey != Keys.None && e.KeyCode == popupheldkey) popupheldkey = Keys.None;

			// The release of the key that closed the command palette, or of one typed into it, never reaches the mode
			if((commandpalette != null) && commandpalette.ConsumeKeyUp(e.KeyCode))
			{
				e.Handled = true;
				return;
			}
			if(toolbardrag != null && toolbardrag.HandleKeyUp(e)) return;
			modifierhints.KeyUp(e.KeyData);
			UpdateModifierHintsPoll();
			int mod = 0;

			// Keep key modifiers
			alt = e.Alt;
			shift = e.Shift;
			ctrl = e.Control;
			if(alt) mod |= (int)Keys.Alt;
			if(shift) mod |= (int)Keys.Shift;
			if(ctrl) mod |= (int)Keys.Control;
			
			// Don't process any keys when they are meant for other input controls
			if(forwarded || (ActiveControl == null) || (ActiveControl == display))
			{
				// Invoke any actions associated with this key
				UpdateModifiersForcedEnd(mod);
				e.Handled = General.Actions.KeyReleased((int)e.KeyData);
				
				// Invoke on editing mode
				if((General.Map != null) && (General.Editing.Mode != null))
				{
					General.Plugins.OnEditKeyUp(e);
					General.Editing.Mode.OnKeyUp(e);
				}
				
				// Handled
				if(e.Handled)
					e.SuppressKeyPress = true;
			}

			if (e.KeyCode == Keys.F10)
			{
				Actions.Action[] f10actions = General.Actions.GetActionsByKey((int)e.KeyData);
				if (f10actions.Length > 0)
				{
					e.SuppressKeyPress = true;
					e.Handled = true;
				}
			}
		}

		//mxd. Sometimes it's handeled by RenderTargetControl, not by MainForm leading to keys being "stuck"
		private void display_OnKeyReleased(object sender, KeyEventArgs e)
		{
			MainForm_KeyUp(sender, e);
		}
		
		// These prevent focus changes by way of TAB or Arrow keys
		protected override bool IsInputChar(char charCode) { return false; }
		protected override bool IsInputKey(Keys keyData) { return false; }
		protected override bool ProcessKeyPreview(ref Message m) { return false; }
		protected override bool ProcessDialogKey(Keys keyData) { return false; }
		protected override bool ProcessCmdKey(ref Message msg, Keys keyData) { return false; }
		
		// This fixes some odd input behaviour
		private void display_PreviewKeyDown(object sender, PreviewKeyDownEventArgs e)
		{
			if((ActiveControl == null) || (ActiveControl == display))
			{
				LoseFocus(this, EventArgs.Empty);
				KeyEventArgs ea = new KeyEventArgs(e.KeyData);
				MainForm_KeyDown(sender, ea);
			}
		}
		
		#endregion

		#region ================== Toolbar
		
		// This updates the skills list
		private void UpdateSkills()
		{
			// Clear list. Mono Winforms apparently tries to redraw the PlaceholderToolStripTextBox
			// after it got removed, so let us manually dispose it, which seems to fix the probelm.
			for (int i=0; i < buttontest.DropDownItems.Count; i++)
			{
				if (buttontest.DropDownItems[i] is PlaceholderToolStripTextBox item)
				{
					item.Dispose();
				}
			}
			buttontest.DropDownItems.Clear();

			// Map loaded?
			if (General.Map != null)
			{
				int maxwidth = 0;

				// Make the new items list
				List<ToolStripItem> items = new List<ToolStripItem>(General.Map.Config.Skills.Count * 2 + General.Map.ConfigSettings.TestEngines.Count + 2);
				
				// Positive skills are with monsters
				foreach(SkillInfo si in General.Map.Config.Skills)
				{
					ToolStripMenuItem menuitem = new ToolStripMenuItem(si.ToString());
					menuitem.Image = Resources.Monster2;
					menuitem.Click += TestSkill_Click;
					menuitem.Tag = si.Index;
					menuitem.Checked = (General.Settings.TestMonsters && (General.Map.ConfigSettings.TestSkill == si.Index));
					items.Add(menuitem);

					int width = (int)MeasureString(si.ToString(), menuitem.Font).Width;
					if (width > maxwidth)
						maxwidth = width;
				}

				// Add separator
				items.Add(new ToolStripSeparator { Padding = new Padding(0, 3, 0, 3) });

				// Negative skills are without monsters
				foreach(SkillInfo si in General.Map.Config.Skills)
				{
					ToolStripMenuItem menuitem = new ToolStripMenuItem(si.ToString());
					menuitem.Image = Resources.Monster3;
					menuitem.Click += TestSkill_Click;
					menuitem.Tag = -si.Index;
					menuitem.Checked = (!General.Settings.TestMonsters && (General.Map.ConfigSettings.TestSkill == si.Index));
					items.Add(menuitem);

					int width = (int)MeasureString(si.ToString(), menuitem.Font).Width;
					if (width > maxwidth)
						maxwidth = width;
				}

				//mxd. Add separator
				items.Add(new ToolStripSeparator { Padding = new Padding(0, 3, 0, 3) });

				//mxd. Add test engines
				for(int i = 0; i < General.Map.ConfigSettings.TestEngines.Count; i++)
				{
					if(General.Map.ConfigSettings.TestEngines[i].TestProgramName == EngineInfo.DEFAULT_ENGINE_NAME) continue;
					ToolStripMenuItem menuitem = new ToolStripMenuItem(General.Map.ConfigSettings.TestEngines[i].TestProgramName);
					menuitem.Image = General.Map.ConfigSettings.TestEngines[i].TestProgramIcon;
					menuitem.Click += TestEngine_Click;
					menuitem.Tag = i;
					menuitem.Checked = (i == General.Map.ConfigSettings.CurrentEngineIndex);
					items.Add(menuitem);

					int width = (int)MeasureString(General.Map.ConfigSettings.TestEngines[i].TestProgramName, menuitem.Font).Width;
					if (width > maxwidth)
						maxwidth = width;
				}

				// Add separator
				items.Add(new ToolStripSeparator { Padding = new Padding(0, 3, 0, 3) });

				// Text box for additional parameters
				PlaceholderToolStripTextBox ptstb = new PlaceholderToolStripTextBox();
				ptstb.BorderStyle = BorderStyle.FixedSingle;
				ptstb.PlaceholderText = "Additional parameters";
				ptstb.AutoSize = false;
				ptstb.Width = maxwidth;
				ptstb.Text = General.Map.ConfigSettings.TestAdditionalParameters;
				ptstb.TextChanged += (sender, e) => { General.Map.ConfigSettings.TestAdditionalParameters = ptstb.Text; };
				ptstb.KeyDown += (sender, e) => { if(e.KeyCode == Keys.Enter) General.Map.Launcher.TestAtSkill(General.Map.ConfigSettings.TestSkill); };
				items.Add(ptstb);

				// Add to list
				buttontest.DropDownItems.AddRange(items.ToArray());
			}
		}

		//mxd
		internal void DisableDynamicGridResize()
		{
			if(General.Settings.DynamicGridSize)
			{
				General.Settings.DynamicGridSize = false;
				itemdynamicgridsize.Checked = false;
				buttontoggledynamicgrid.Checked = false;
			}
		}

		//mxd
		private void TestEngine_Click(object sender, EventArgs e)
		{
			General.Map.ConfigSettings.CurrentEngineIndex = (int)(((ToolStripMenuItem)sender).Tag);
			General.Map.ConfigSettings.Changed = true;

			if(General.Settings.AutoLaunchOnTest)
				General.Map.Launcher.TestAtSkill(General.Map.ConfigSettings.TestSkill);

			UpdateSkills();
		}
		
		// Event handler for testing at a specific skill
		private void TestSkill_Click(object sender, EventArgs e)
		{
			int skill = (int)((sender as ToolStripMenuItem).Tag);
			General.Settings.TestMonsters = (skill > 0);
			General.Map.ConfigSettings.TestSkill = Math.Abs(skill);

			if(General.Settings.AutoLaunchOnTest)
				General.Map.Launcher.TestAtSkill(Math.Abs(skill));

			UpdateSkills();
		}
		
		// This loses focus
		private void LoseFocus(object sender, EventArgs e)
		{
			// Lose focus!
			try { display.Focus(); } catch(Exception) { }
			this.ActiveControl = null;
		}

		//mxd. Things filter selected
		private void thingfilters_DropDownItemClicked(object sender, EventArgs e)
		{
			// Only possible when a map is open
			if((General.Map != null) && !updatingfilters)
			{
				updatingfilters = true;
				ToolStripMenuItem clickeditem = sender as ToolStripMenuItem;

				// Keep already selected items selected
				if(!clickeditem.Checked)
				{
					clickeditem.Checked = true;
					updatingfilters = false;
					return;
				}

				// Change filter
				ThingsFilter f = clickeditem.Tag as ThingsFilter;
				General.Map.ChangeThingFilter(f);

				// Deselect other items...
				foreach(var item in thingfilters.DropDown.Items)
				{
					if(item != clickeditem && item is ToolStripMenuItem mi && mi.Tag is ThingsFilter) mi.Checked = false;
				}

				// Update button text
				thingfilters.Text = f.Name;

				updatingfilters = false;
			}
			
			// Lose focus
			LoseFocus(sender, e);
		}
		
		//mxd. This updates the things filter on the toolbar
		internal void UpdateThingsFilters()
		{
			// Only possible to list filters when a map is open
			if(General.Map != null)
			{
				ThingsFilter oldfilter = null;

				// Anything selected?
				foreach(var item in thingfilters.DropDown.Items)
				{
					if(item is ToolStripMenuItem mi && mi.Tag is ThingsFilter && mi.Checked)
					{
						oldfilter = mi.Tag as ThingsFilter;
						break;
					}
				}
				
				updatingfilters = true;

				// Clear the list
				thingfilters.DropDown.Items.Clear();

				// Add null filter
				if(General.Map.ThingsFilter is NullThingsFilter)
					thingfilters.DropDown.Items.Add(CreateThingsFilterMenuItem(General.Map.ThingsFilter));
				else
					thingfilters.DropDown.Items.Add(CreateThingsFilterMenuItem(new NullThingsFilter()));

				// Add all filters, select current one
				foreach(ThingsFilter f in General.Map.ConfigSettings.ThingsFilters)
					thingfilters.DropDown.Items.Add(CreateThingsFilterMenuItem(f));

				// The View > Things Filter submenu mirrors these too
				thingfilters.DropDown.Items.Add(new ToolStripSeparator());
				ToolStripMenuItem fromselection = new ToolStripMenuItem("New Things Filter from Selection") { Tag = "builder_thingsfilterfromselection" };
				fromselection.Click += InvokeTaggedAction;
				thingfilters.DropDown.Items.Add(fromselection);

				updatingfilters = false;
				
				// No filter selected?
				ToolStripMenuItem selecteditem = null;
				foreach(var i in thingfilters.DropDown.Items)
				{
					ToolStripMenuItem item = i as ToolStripMenuItem;
					if(item != null && item.Tag is ThingsFilter && item.Checked)
					{
						selecteditem = item;
						break;
					}
				}

				if(selecteditem == null)
				{
					ToolStripMenuItem first = thingfilters.DropDown.Items[0] as ToolStripMenuItem;
					first.Checked = true;
				}
				// Another filter got selected?
				else if(selecteditem.Tag != oldfilter)
				{
					selecteditem.Checked = true;
				}

				// Update button text
				if(selecteditem != null)
					thingfilters.Text = ((ThingsFilter)selecteditem.Tag).Name;
			}
			else
			{
				// Clear the list
				thingfilters.DropDown.Items.Clear();
				thingfilters.Text = "(show all)";
			}
		}

		// This selects the things filter based on the filter set on the map manager
		internal void ReflectThingsFilter()
		{
			if(!updatingfilters)
			{
				updatingfilters = true;
				
				// Select current filter
				bool selecteditemfound = false;
				foreach(var i in thingfilters.DropDown.Items)
				{
					ToolStripMenuItem item = i as ToolStripMenuItem;
					ThingsFilter f = (item != null ? item.Tag as ThingsFilter : null);
					if(f == null) continue;

					// Show all makes a fresh NullThingsFilter each time, so match it by kind
					if(f == General.Map.ThingsFilter || (f is NullThingsFilter && General.Map.ThingsFilter is NullThingsFilter))
					{
						item.Checked = true;
						thingfilters.Text = f.Name;
						selecteditemfound = true;
					}
					else
					{
						item.Checked = false;
					}
				}

				// Not in the list?
				if(!selecteditemfound)
				{
					// Select nothing
					thingfilters.Text = "(show all)"; //mxd
				}

				updatingfilters = false;
			}
		}

		//mxd
		private ToolStripMenuItem CreateThingsFilterMenuItem(ThingsFilter f)
		{
			// Make decorated name
			string name = f.Name;
			if(f.Invert) name = "!" + name;
			switch(f.DisplayMode)
			{
				case ThingsFilterDisplayMode.CLASSIC_MODES_ONLY: name += " [2D]"; break;
				case ThingsFilterDisplayMode.VISUAL_MODES_ONLY: name += " [3D]"; break;
			}

			// Create and select the item
			ToolStripMenuItem item = new ToolStripMenuItem(name) { CheckOnClick = true, Tag = f };
			item.CheckedChanged += thingfilters_DropDownItemClicked;
			item.Checked = (f == General.Map.ThingsFilter);
			
			// Update icon
			if(!(f is NullThingsFilter) && (!f.IsValid() || f.HasInvalidRules(ThingsFilterContext.FromMap(General.Map.ConfigSettings.ThingsFilters))))
			{
				item.Image = Resources.Warning;
				//item.ImageScaling = ToolStripItemImageScaling.None;
			}

			return item;
		}

		//mxd. Linedef color preset (de)selected
		private void linedefcolorpresets_ItemClicked(object sender, EventArgs e)
		{
			ToolStripMenuItem item = sender as ToolStripMenuItem;
			((LinedefColorPreset)item.Tag).Enabled = item.Checked;

			List<string> enablednames = new List<string>();
			foreach(LinedefColorPreset p in General.Map.ConfigSettings.LinedefColorPresets)
			{
				if(p.Enabled) enablednames.Add(p.Name);
			}

			// Update button text
			UpdateColorPresetsButtonText(linedefcolorpresets, enablednames);
			
			General.Map.Map.UpdateCustomLinedefColors();
			General.Map.ConfigSettings.Changed = true;

			// Update display
			if(General.Editing.Mode is ClassicMode) General.Interface.RedrawDisplay();
		}

		//mxd. Handle Shift key...
		private void linedefcolorpresets_DropDownItemClicked(object sender, ToolStripItemClickedEventArgs e)
		{
			linedefcolorpresets.DropDown.AutoClose = (ModifierKeys != Keys.Shift);
		}

		//mxd. Handles the mouse leaving linedefcolorpresets.DropDown and clicking on linedefcolorpresets button
		private void linedefcolorpresets_MouseLeave(object sender, EventArgs e)
		{
			linedefcolorpresets.DropDown.AutoClose = true;
		}

		//mxd. This updates linedef color presets selector on the toolbar
		internal void UpdateLinedefColorPresets()
		{
			// Refill the list
			List<string> enablednames = new List<string>();
			linedefcolorpresets.DropDown.Items.Clear();

			if(General.Map != null)
			{
				foreach(LinedefColorPreset p in General.Map.ConfigSettings.LinedefColorPresets)
				{
					// Create menu item
					ToolStripMenuItem item = new ToolStripMenuItem(p.Name)
					{
						CheckOnClick = true,
						Tag = p,
						//ImageScaling = ToolStripItemImageScaling.None,
						Checked = p.Enabled,
						ToolTipText = "Hold Shift to toggle several items at once"
					};

					// Create icon
					if(p.IsValid())
					{
						Bitmap icon = new Bitmap(16, 16);
						using(Graphics g = Graphics.FromImage(icon))
						{
							g.FillRectangle(new SolidBrush(p.Color.ToColor()), 2, 3, 12, 10);
							g.DrawRectangle(Pens.Black, 2, 3, 11, 9);
						}

						item.Image = icon;
					}
					// Or use the warning icon
					else
					{
						item.Image = Resources.Warning;
					}

					item.CheckedChanged += linedefcolorpresets_ItemClicked;
					linedefcolorpresets.DropDown.Items.Add(item);
					if(p.Enabled) enablednames.Add(p.Name);
				}
			}

			// Update button text
			UpdateColorPresetsButtonText(linedefcolorpresets, enablednames);
		}

		//mxd
		private static void UpdateColorPresetsButtonText(ToolStripItem button, List<string> names)
		{
			if(names.Count == 0)
			{
				button.Text = "No active presets";
			}
			else
			{
				string text = string.Join(", ", names.ToArray());
				if(TextRenderer.MeasureText(text, button.Font).Width > button.Width)
					button.Text = names.Count + (names.Count.ToString(CultureInfo.InvariantCulture).EndsWith("1") ? " preset" : " presets") + " active";
				else
					button.Text = text;
			}
		}

		//mxd
		public void BeginToolbarUpdate()
		{
			toolbardock.BeginUpdate();
			foreach(ToolStrip strip in toolbardock.Strips) strip.SuspendLayout();
			modecontrolsloolbar.SuspendLayout();
		}

		//mxd
		public void EndToolbarUpdate()
		{
			foreach(ToolStrip strip in toolbardock.Strips)
			{
				strip.ResumeLayout(true);
#if MONO_WINFORMS
				ToolbarDock.RepairOverflowBounds(strip);
#endif
			}
			modecontrolsloolbar.ResumeLayout(true);
			toolbardock.EndUpdate();
			menurowfit.Fit();
		}

		// This adds a button to the toolbar
		public void AddButton(ToolStripItem button) { AddButton(button, ToolbarSection.Custom, General.Plugins.FindPluginByAssembly(Assembly.GetCallingAssembly())); }
		public void AddButton(ToolStripItem button, ToolbarSection section) { AddButton(button, section, General.Plugins.FindPluginByAssembly(Assembly.GetCallingAssembly())); }
		private void AddButton(ToolStripItem button, ToolbarSection section, Plugin plugin)
		{
			// Fix tags to full action names
			ToolStripItem[] items = { button };
			RenameTagsToFullActions(items, plugin);

			// Add to the list so we can update it as needed
			PluginToolbarButton buttoninfo = new PluginToolbarButton();
			buttoninfo.button = button;
			buttoninfo.section = section;
			pluginbuttons.Add(buttoninfo);
			
			// Bind visible changed event
			if(!(button is ToolStripSeparator)) button.VisibleChanged += buttonvisiblechangedhandler;

			if (button is ToolStripActionButton) ((ToolStripActionButton)button).UpdateToolTip();
			
			// Insert the button in the right section
			switch(section)
			{
				case ToolbarSection.Modes: modestoolbar.Items.Add(button); break; //mxd
				case ToolbarSection.Custom: modecontrolsloolbar.Items.Add(button); modecontrolsloolbar.Visible = true; menurowfit.Fit(); break; //mxd
				default:
					ToolStripItem anchor;
					ToolStrip strip = SectionStrip(section, out anchor);
					if(anchor != null) strip.Items.Insert(strip.Items.IndexOf(anchor), button);
					else strip.Items.Add(button);
					break;
			}
			
			UpdateToolbar();
		}

		//mxd
		public void AddModesButton(ToolStripItem button, string group) 
		{
			// Set proper styling
			button.Padding = new Padding(0, 1, 0, 1);
			button.Margin = new Padding();
			
			// Fix tags to full action names
			ToolStripItem[] items = { button };
			RenameTagsToFullActions(items, General.Plugins.FindPluginByAssembly(Assembly.GetCallingAssembly()));

			// Add to the list so we can update it as needed
			PluginToolbarButton buttoninfo = new PluginToolbarButton();
			buttoninfo.button = button;
			buttoninfo.section = ToolbarSection.Modes;
			pluginbuttons.Add(buttoninfo);

			button.VisibleChanged += buttonvisiblechangedhandler;

			//find the separator we need
			for(int i = 0; i < modestoolbar.Items.Count; i++) 
			{
				if(modestoolbar.Items[i] is ToolStripSeparator && modestoolbar.Items[i].Text == group) 
				{
					modestoolbar.Items.Insert(i + 1, button);
					break;
				}
			}

			UpdateToolbar();
		}

		// Removes a button
		public void RemoveButton(ToolStripItem button)
		{
			// Find in the list and remove it
			PluginToolbarButton buttoninfo = new PluginToolbarButton();
			for(int i = 0; i < pluginbuttons.Count; i++)
			{
				if(pluginbuttons[i].button == button)
				{
					buttoninfo = pluginbuttons[i];
					pluginbuttons.RemoveAt(i);
					break;
				}
			}

			if(buttoninfo.button != null)
			{
				// Unbind visible changed event
				if(!(button is ToolStripSeparator)) button.VisibleChanged -= buttonvisiblechangedhandler;

				//mxd. Remove button from toolbars
				switch(buttoninfo.section) 
				{
					case ToolbarSection.Modes:
						modestoolbar.Items.Remove(button);
						break;
					case ToolbarSection.Custom:
						modecontrolsloolbar.Items.Remove(button);
						modecontrolsloolbar.Visible = (modecontrolsloolbar.Items.Count > 0);
						menurowfit.Fit();
						break;
					default:
						ToolStrip strip = toolbardock.StripOf(button);
						if(strip != null) strip.Items.Remove(button);
						break;
				}
				toolbardock.RestoreItemStyle(button);

				UpdateSeparators();
			}
		}

		// This handle visibility changes in the toolbar buttons
		private void ToolbarButtonVisibleChanged(object sender, EventArgs e)
		{
			if(!preventupdateseperators)
			{
				// Update the seeprators
				UpdateSeparators();
			}
		}

		// This hides redundant separators
		internal void UpdateSeparators() { UpdateSeparators(true); }

		// A display resize changes no item's visibility, so it skips the toolbar relayout
		private void UpdateSeparators(bool relayout)
		{
			if(toolbardock == null) return;
			// A trailing separator is shown, then hidden again: a layout in between makes Mono overflow the
			// strip's last items and leave them painted over the first ones
			foreach(ToolStrip strip in toolbardock.Strips)
			{
				strip.SuspendLayout();
				UpdateToolStripSeparators(strip.Items, strip == modestoolbar);
				strip.ResumeLayout(true);
#if MONO_WINFORMS
				ToolbarDock.RepairOverflowBounds(strip);
#endif
			}
			UpdateToolStripSeparators(menumode.DropDownItems, true);

			//mxd
			UpdateToolStripSeparators(modecontrolsloolbar.Items, true);

			// Strips show and hide with their items
			if(relayout) toolbardock.RequestLayout();
		}
		
		// This hides redundant separators
		private static void UpdateToolStripSeparators(ToolStripItemCollection items, bool defaultvisible)
		{
			ToolStripItem pvi = null;
			foreach(ToolStripItem i in items) 
			{
				bool separatorvisible = false;

				// This is a seperator?
				if(i is ToolStripSeparator) 
				{
					// Make visible when previous item was not a seperator
					separatorvisible = !(pvi is ToolStripSeparator) && (pvi != null);
					i.Visible = separatorvisible;
				}

				// Keep as previous visible item. Available, since Visible is false while the strip is hidden.
				if(i.Available || separatorvisible || (defaultvisible && !(i is ToolStripSeparator))) pvi = i;
			}

			// Hide last item if it is a seperator
			if(pvi is ToolStripSeparator) pvi.Visible = false;
		}
		
		// This enables or disables all editing mode items and toolbar buttons
		private void UpdateToolbar()
		{
			long start = Editing.EditingManager.SwitchStart();
			preventupdateseperators = true;
			
			// Show/hide items based on preferences
			bool maploaded = (General.Map != null); //mxd
			buttonnewmap.Visible = General.Settings.ToolbarFile;
			buttonopenmap.Visible = General.Settings.ToolbarFile;
			buttonsavemap.Visible = General.Settings.ToolbarFile;
			buttonscripteditor.Visible = General.Settings.ToolbarScript && maploaded && General.Map.Config.HasScriptLumps(); // Only show script editor if there a script lumps defined
			buttonundo.Visible = General.Settings.ToolbarUndo && maploaded;
			buttonredo.Visible = General.Settings.ToolbarUndo && maploaded;
			buttoncut.Visible = General.Settings.ToolbarCopy && maploaded;
			buttoncopy.Visible = General.Settings.ToolbarCopy && maploaded;
			buttonpaste.Visible = General.Settings.ToolbarCopy && maploaded;
			buttoninsertprefabfile.Visible = General.Settings.ToolbarPrefabs && maploaded;
			buttoninsertpreviousprefab.Visible = General.Settings.ToolbarPrefabs && maploaded;
			buttonthingsfilter.Visible = General.Settings.ToolbarFilter && maploaded;
			thingfilters.Visible = General.Settings.ToolbarFilter && maploaded;
			separatorlinecolors.Visible = General.Settings.ToolbarFilter && maploaded; //mxd
			buttonlinededfcolors.Visible = General.Settings.ToolbarFilter && maploaded; //mxd
			linedefcolorpresets.Visible = General.Settings.ToolbarFilter && maploaded; //mxd
			separatorfilters.Visible = General.Settings.ToolbarViewModes && maploaded; //mxd
			buttonfullbrightness.Visible = General.Settings.ToolbarViewModes && maploaded; //mxd
			buttonfullbrightness.Checked = Renderer.FullBrightness; //mxd
			buttontogglegrid.Visible = General.Settings.ToolbarViewModes && maploaded; //mxd
			buttontogglegrid.Checked = General.Settings.RenderGrid; //mxd
			buttontogglecomments.Visible = General.Settings.ToolbarViewModes && maploaded; //mxd
			buttontogglecomments.Checked = General.Settings.RenderComments; //mxd
			buttontogglefixedthingsscale.Visible = General.Settings.ToolbarViewModes && maploaded; //mxd
			buttontogglefixedthingsscale.Checked = General.Settings.FixedThingsScale; //mxd
			buttonmapstatistics.Visible = General.Settings.ToolbarViewModes && maploaded;
			separatorfullbrightness.Visible = General.Settings.ToolbarViewModes && maploaded; //mxd
			buttonviewbrightness.Visible = General.Settings.ToolbarViewModes && maploaded;
			buttonviewceilings.Visible = General.Settings.ToolbarViewModes && maploaded;
			buttonviewfloors.Visible = General.Settings.ToolbarViewModes && maploaded;
			buttonviewnormal.Visible = General.Settings.ToolbarViewModes && maploaded;
			separatorgeomergemodes.Visible = General.Settings.ToolbarGeometry && maploaded; //mxd
			buttonmergegeoclassic.Visible = General.Settings.ToolbarGeometry && maploaded; //mxd
			buttonmergegeo.Visible = General.Settings.ToolbarGeometry && maploaded; //mxd
			buttonplacegeo.Visible = General.Settings.ToolbarGeometry && maploaded; //mxd
			buttonsnaptogrid.Visible = General.Settings.ToolbarGeometry && maploaded;
			buttontoggledynamicgrid.Visible = General.Settings.ToolbarGeometry && maploaded; //mxd
			buttontoggledynamicgrid.Checked = General.Settings.DynamicGridSize; //mxd
			buttonautomerge.Visible = General.Settings.ToolbarGeometry && maploaded;
			buttonsplitjoinedsectors.Visible = General.Settings.ToolbarGeometry && maploaded; //mxd
			buttonsplitjoinedsectors.Checked = General.Settings.SplitJoinedSectors; //mxd
			buttonautoclearsidetextures.Visible = General.Settings.ToolbarGeometry && maploaded; //mxd
			buttontest.Visible = General.Settings.ToolbarTesting && maploaded;
			UpdateMacroInterface();
			buttontoggleclassicrendering.Visible = General.Settings.ToolbarViewModes && maploaded;

			//mxd
			modelrendermode.Visible = General.Settings.GZToolbarGZDoom && maploaded;
			dynamiclightmode.Visible = General.Settings.GZToolbarGZDoom && maploaded;
			buttontogglefog.Visible = General.Settings.GZToolbarGZDoom && maploaded;
			buttontoggleanimatedtextures.Visible = General.Settings.GZToolbarGZDoom && maploaded;
			buttontogglematerials.Visible = General.Settings.GZToolbarGZDoom && maploaded;
			buttontogglelightmappreview.Visible = General.Settings.GZToolbarGZDoom && maploaded;
			buttontogglesky.Visible = General.Settings.GZToolbarGZDoom && maploaded;
			buttontoggleocclusionculling.Visible = General.Settings.GZToolbarGZDoom && maploaded;
			buttontogglevisualgrid.Visible = General.Settings.GZToolbarGZDoom && maploaded;
			buttontoggleminimap.Visible = General.Settings.GZToolbarGZDoom && maploaded;
			buttontoggleeventlines.Visible = General.Settings.GZToolbarGZDoom && maploaded;
			buttontogglevisualvertices.Visible = General.Settings.GZToolbarGZDoom && maploaded && General.Map.UDMF;
			separatorgzmodes.Visible = General.Settings.GZToolbarGZDoom && maploaded;

			foreach(ToolStrip strip in toolbardock.Strips)
			{
				if(strip == modestoolbar) continue;
				foreach(ToolStripItem item in strip.Items)
				{
					if(item is ToolStripActionButton)
						((ToolStripActionButton)item).UpdateToolTip();
				}
			}

			//mxd. Show/hide additional panels
			toolbardock.SetAllowed(ToolbarLayoutModel.MODES, maploaded);
			panelinfo.Visible = maploaded;
			modecontrolsloolbar.Visible = (maploaded && modecontrolsloolbar.Items.Count > 0);
			menurowfit.Fit();

			// Update plugin buttons
			foreach(PluginToolbarButton p in pluginbuttons)
			{
				switch(p.section)
				{
					case ToolbarSection.File: p.button.Visible = General.Settings.ToolbarFile; break;
					case ToolbarSection.Script: p.button.Visible = General.Settings.ToolbarScript; break;
					case ToolbarSection.UndoRedo: p.button.Visible = General.Settings.ToolbarUndo; break;
					case ToolbarSection.CopyPaste: p.button.Visible = General.Settings.ToolbarCopy; break;
					case ToolbarSection.Prefabs: p.button.Visible = General.Settings.ToolbarPrefabs; break;
					case ToolbarSection.Things: p.button.Visible = General.Settings.ToolbarFilter; break;
					case ToolbarSection.Views: p.button.Visible = General.Settings.ToolbarViewModes; break;
					case ToolbarSection.Geometry: p.button.Visible = General.Settings.ToolbarGeometry; break;
					case ToolbarSection.Helpers: p.button.Visible = General.Settings.GZToolbarGZDoom; break;
					case ToolbarSection.Testing: p.button.Visible = General.Settings.ToolbarTesting; break;
				}

				// Update the tooltips of all buttons added by plugins
				if (p.button is ToolStripActionButton)
					((ToolStripActionButton)p.button).UpdateToolTip();
			}

			preventupdateseperators = false;

			UpdateSeparators();
			Editing.EditingManager.SwitchPhase("toolbar.updatems", ref start, "count.toolbar.updates");
		}

		// This checks one of the edit mode items (and unchecks all others)
		internal void CheckEditModeButton(string modeclassname)
		{
			// Go for all items
			//foreach(ToolStripItem item in editmodeitems)
			int itemCount = editmodeitems.Count;
			for(int i = 0; i < itemCount; i++)
			{
				ToolStripItem item = editmodeitems[i];
				// Check what type it is
				if(item is ToolStripMenuItem)
				{
					// Check if mode type matches with given name
					(item as ToolStripMenuItem).Checked = ((item.Tag as EditModeInfo).Type.Name == modeclassname);
				}
				else if(item is ToolStripButton)
				{
					// Check if mode type matches with given name
					(item as ToolStripButton).Checked = ((item.Tag as EditModeInfo).Type.Name == modeclassname);
				}
			}
		}
		
		// This removes the config-specific editing mode buttons
		internal void RemoveEditModeButtons()
		{
			// Go for all items
			//foreach(ToolStripItem item in editmodeitems)
			int itemCount = editmodeitems.Count;
			for (int i = 0; i < itemCount; i++)
			{
				ToolStripItem item = editmodeitems[i];
				// Remove it and restart
				menumode.DropDownItems.Remove(item);
				item.Dispose();
			}
			
			// Done
			modestoolbar.Items.Clear(); //mxd
			editmodeitems.Clear();
			UpdateSeparators();
		}
		
		// This adds an editing mode seperator on the toolbar and menu
		internal void AddEditModeSeperator(string group)
		{
			// Create a button
			ToolStripSeparator item = new ToolStripSeparator();
			item.Text = group; //mxd
			item.Margin = new Padding(0, 3, 0, 3); //mxd
			modestoolbar.Items.Add(item); //mxd
			editmodeitems.Add(item);
			
			// Create menu item
			int index = menumode.DropDownItems.Count;
			item = new ToolStripSeparator();
			item.Text = group; //mxd
			item.Margin = new Padding(0, 3, 0, 3);
			menumode.DropDownItems.Insert(index, item);
			editmodeitems.Add(item);
			
			UpdateSeparators();
		}
		
		// This adds an editing mode button to the toolbar and edit menu
		internal void AddEditModeButton(EditModeInfo modeinfo)
		{
			string controlname = modeinfo.ButtonDesc.Replace("&", "&&");
			
			// Create a button
			ToolStripItem item = new ToolStripActionButton(modeinfo.ButtonDesc, modeinfo.ButtonImage, EditModeButtonHandler);
			item.DisplayStyle = ToolStripItemDisplayStyle.Image;
			item.Padding = new Padding(0, 2, 0, 2);
			item.Margin = new Padding();
			item.Tag = modeinfo;
			item.Enabled = modeinfo.SwitchActionBound;
			((ToolStripActionButton)item).UpdateToolTip();
			modestoolbar.Items.Add(item); //mxd
			editmodeitems.Add(item);
			
			// Create menu item
			int index = menumode.DropDownItems.Count;
			item = new ToolStripMenuItem(controlname, modeinfo.ButtonImage, EditModeButtonHandler);
			item.Tag = modeinfo;
			item.Enabled = modeinfo.SwitchActionBound;
			menumode.DropDownItems.Insert(index, item);
			editmodeitems.Add(item);
			item.Visible = true;
			
			ApplyShortcutKeys(menumode.DropDownItems);
			UpdateSeparators();
		}

		// This handles edit mode button clicks
		private void EditModeButtonHandler(object sender, EventArgs e)
		{
			this.Update();
			EditModeInfo modeinfo = (EditModeInfo)((sender as ToolStripItem).Tag);
			string ilogprevious = InteractionLog.BeginAmbient(InteractionLog.Enabled ? InteractionLog.TriggerFor(sender) : null);
			try { General.Actions.InvokeUserAction(modeinfo.SwitchAction.GetFullActionName(modeinfo.Plugin.Assembly)); }
			finally { InteractionLog.EndAmbient(ilogprevious); }
			this.Update();
		}

		//mxd
		public void UpdateGZDoomPanel() 
		{
			if(General.Map != null && General.Settings.GZToolbarGZDoom) 
			{
				foreach(ToolStripMenuItem item in modelrendermode.DropDownItems)
				{
					item.Checked = ((ModelRenderMode)item.Tag == General.Settings.GZDrawModelsMode);
					if(item.Checked) modelrendermode.Image = item.Image;
				}

				foreach(ToolStripMenuItem item in dynamiclightmode.DropDownItems)
				{
					item.Checked = ((LightRenderMode)item.Tag == General.Settings.GZDrawLightsMode);
					if(item.Checked) dynamiclightmode.Image = item.Image;
				}

				foreach (ToolStripMenuItem item in buttontoggleeventlines.DropDownItems)
				{
					item.Checked = ((EventLinesRenderMode)Convert.ToInt32(item.Tag) == General.Settings.GZShowEventLines);
					if (item.Checked) buttontoggleeventlines.Image = item.Image;
				}

				buttontogglefog.Checked = General.Settings.GZDrawFog;
				buttontoggleanimatedtextures.Checked = General.Settings.GZAnimateTextures;
				buttontogglematerials.Checked = General.Settings.GZDrawMaterials;
				buttontogglesky.Checked = General.Settings.GZDrawSky;
				buttontoggleclassicrendering.Checked = General.Settings.ClassicRendering;
				buttontogglevisualvertices.Visible = General.Map.UDMF;
				buttontogglevisualvertices.Checked = General.Settings.GZShowVisualVertices;
			} 
		}

		/// <summary>
		/// Called when the test button drop down wants to close. Prevents closing when auto-launching is disabled
		/// </summary>
		/// <param name="sender">The sneder</param>
		/// <param name="e">The event</param>
		private void ButtonTestDropDown_Closing(object sender, ToolStripDropDownClosingEventArgs e)
		{
			if (General.Settings.AutoLaunchOnTest == false && e.CloseReason == ToolStripDropDownCloseReason.ItemClicked)
			{
				e.Cancel = true;
			}
		}

		#endregion

		#region ================== Toolbar context menu (mxd)

		private void toolbarContextMenu_Opening(object sender, CancelEventArgs e)
		{
			if(General.Map == null)
			{
				e.Cancel = true;
				return;
			}

			toggleFile.Image = General.Settings.ToolbarFile ? Resources.Check : null;
			toggleScript.Image = General.Settings.ToolbarScript ? Resources.Check : null;
			toggleUndo.Image = General.Settings.ToolbarUndo ? Resources.Check : null;
			toggleCopy.Image = General.Settings.ToolbarCopy ? Resources.Check : null;
			togglePrefabs.Image = General.Settings.ToolbarPrefabs ? Resources.Check : null;
			toggleFilter.Image = General.Settings.ToolbarFilter ? Resources.Check : null;
			toggleViewModes.Image = General.Settings.ToolbarViewModes ? Resources.Check : null;
			toggleGeometry.Image = General.Settings.ToolbarGeometry ? Resources.Check : null;
			toggleTesting.Image = General.Settings.ToolbarTesting ? Resources.Check : null;
			toggleRendering.Image = General.Settings.GZToolbarGZDoom ? Resources.Check : null;
			toggleMacros.Image = General.Settings.ToolbarMacros ? Resources.Check : null;
		}

		private void toolbarContextMenu_Closing(object sender, ToolStripDropDownClosingEventArgs e) 
		{
			e.Cancel = (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked && toolbarContextMenuShiftPressed);
		}

		private void toolbarContextMenu_KeyDown(object sender, KeyEventArgs e) 
		{
			toolbarContextMenuShiftPressed = (e.KeyCode == Keys.ShiftKey);
		}

		private void toolbarContextMenu_KeyUp(object sender, KeyEventArgs e) 
		{
			toolbarContextMenuShiftPressed = (e.KeyCode != Keys.ShiftKey);
		}

		private void toggleFile_Click(object sender, EventArgs e) 
		{
			General.Settings.ToolbarFile = !General.Settings.ToolbarFile;
			UpdateToolbar();

			if(toolbarContextMenuShiftPressed) 
				toggleFile.Image = General.Settings.ToolbarFile ? Resources.Check : null;
		}

		private void toggleScript_Click(object sender, EventArgs e) 
		{
			General.Settings.ToolbarScript = !General.Settings.ToolbarScript;
			UpdateToolbar();

			if(toolbarContextMenuShiftPressed) 
				toggleScript.Image = General.Settings.ToolbarScript ? Resources.Check : null;
		}

		private void toggleUndo_Click(object sender, EventArgs e) 
		{
			General.Settings.ToolbarUndo = !General.Settings.ToolbarUndo;
			UpdateToolbar();

			if(toolbarContextMenuShiftPressed) 
				toggleUndo.Image = General.Settings.ToolbarUndo ? Resources.Check : null;
		}

		private void toggleCopy_Click(object sender, EventArgs e) 
		{
			General.Settings.ToolbarCopy = !General.Settings.ToolbarCopy;
			UpdateToolbar();

			if(toolbarContextMenuShiftPressed) 
				toggleCopy.Image = General.Settings.ToolbarCopy ? Resources.Check : null;
		}

		private void togglePrefabs_Click(object sender, EventArgs e) 
		{
			General.Settings.ToolbarPrefabs = !General.Settings.ToolbarPrefabs;
			UpdateToolbar();

			if(toolbarContextMenuShiftPressed) 
				togglePrefabs.Image = General.Settings.ToolbarPrefabs ? Resources.Check : null;
		}

		private void toggleFilter_Click(object sender, EventArgs e) 
		{
			General.Settings.ToolbarFilter = !General.Settings.ToolbarFilter;
			UpdateToolbar();

			if(toolbarContextMenuShiftPressed) 
				toggleFilter.Image = General.Settings.ToolbarFilter ? Resources.Check : null;
		}

		private void toggleViewModes_Click(object sender, EventArgs e) 
		{
			General.Settings.ToolbarViewModes = !General.Settings.ToolbarViewModes;
			UpdateToolbar();

			if(toolbarContextMenuShiftPressed) 
				toggleViewModes.Image = General.Settings.ToolbarViewModes ? Resources.Check : null;
		}

		private void toggleGeometry_Click(object sender, EventArgs e) 
		{
			General.Settings.ToolbarGeometry = !General.Settings.ToolbarGeometry;
			UpdateToolbar();

			if(toolbarContextMenuShiftPressed) 
				toggleGeometry.Image = General.Settings.ToolbarGeometry ? Resources.Check : null;
		}

		private void toggleTesting_Click(object sender, EventArgs e) 
		{
			General.Settings.ToolbarTesting = !General.Settings.ToolbarTesting;
			UpdateToolbar();

			if(toolbarContextMenuShiftPressed) 
				toggleTesting.Image = General.Settings.ToolbarTesting ? Resources.Check : null;
		}

		private void toggleRendering_Click(object sender, EventArgs e) 
		{
			General.Settings.GZToolbarGZDoom = !General.Settings.GZToolbarGZDoom;
			UpdateToolbar();

			if(toolbarContextMenuShiftPressed) 
				toggleRendering.Image = General.Settings.GZToolbarGZDoom ? Resources.Check : null;
		}

		#endregion

		#region ================== Menus

		// This adds a menu to the menus bar
		public void AddMenu(ToolStripItem menu) { AddMenu(menu, MenuSection.Top, General.Plugins.FindPluginByAssembly(Assembly.GetCallingAssembly())); }
		public void AddMenu(ToolStripItem menu, MenuSection section) { AddMenu(menu, section, General.Plugins.FindPluginByAssembly(Assembly.GetCallingAssembly())); }
		private void AddMenu(ToolStripItem menu, MenuSection section, Plugin plugin)
		{
			// Fix tags to full action names
			ToolStripItem[] items = { menu };
			RenameTagsToFullActions(items, plugin);

			// The anchors below are looked up by index
			MenuOverflowGuard.RestoreAll();

			// Insert the menu in the right location
			switch(section)
			{
				case MenuSection.FileNewOpenClose: menufile.DropDownItems.Insert(menufile.DropDownItems.IndexOf(seperatorfileopen), menu); break;
				case MenuSection.FileSave: menufile.DropDownItems.Insert(menufile.DropDownItems.IndexOf(seperatorfilesave), menu); break;
				case MenuSection.FileImport: itemimport.DropDownItems.Add(menu); break; //mxd
				case MenuSection.FileExport: itemexport.DropDownItems.Add(menu); break; //mxd
				case MenuSection.FileRecent: menufile.DropDownItems.Insert(menufile.DropDownItems.IndexOf(seperatorfilerecent), menu); break;
				case MenuSection.FileExit: menufile.DropDownItems.Insert(menufile.DropDownItems.IndexOf(itemexit), menu); break;
				case MenuSection.EditUndoRedo: menuedit.DropDownItems.Insert(menuedit.DropDownItems.IndexOf(seperatoreditundo), menu); break;
				case MenuSection.EditCopyPaste: menuedit.DropDownItems.Insert(menuedit.DropDownItems.IndexOf(seperatoreditcopypaste), menu); break;
				case MenuSection.EditGeometry: menuedit.DropDownItems.Insert(menuedit.DropDownItems.IndexOf(seperatoreditgeometry), menu); break;
				case MenuSection.EditGrid: menuedit.DropDownItems.Insert(menuedit.DropDownItems.IndexOf(seperatoreditgrid), menu); break;
				case MenuSection.EditMapOptions: menuedit.DropDownItems.Add(menu); break;
				case MenuSection.ViewHelpers: menuview.DropDownItems.Insert(menuview.DropDownItems.IndexOf(separatorhelpers), menu); break; //mxd
				case MenuSection.ViewRendering: menuview.DropDownItems.Insert(menuview.DropDownItems.IndexOf(separatorrendering), menu); break; //mxd
				case MenuSection.ViewThings: menuview.DropDownItems.Insert(menuview.DropDownItems.IndexOf(seperatorviewthings), menu); break;
				case MenuSection.ViewViews: menuview.DropDownItems.Insert(menuview.DropDownItems.IndexOf(seperatorviewviews), menu); break;
				case MenuSection.ViewZoom: menuview.DropDownItems.Insert(menuview.DropDownItems.IndexOf(seperatorviewzoom), menu); break;
				case MenuSection.ViewScriptEdit: menuview.DropDownItems.Add(menu); break;
				case MenuSection.PrefabsInsert: menuprefabs.DropDownItems.Insert(menuprefabs.DropDownItems.IndexOf(seperatorprefabsinsert), menu); break;
				case MenuSection.PrefabsCreate: menuprefabs.DropDownItems.Add(menu); break;
				case MenuSection.ToolsResources: menutools.DropDownItems.Insert(menutools.DropDownItems.IndexOf(seperatortoolsresources), menu); break;
				case MenuSection.ToolsConfiguration: menutools.DropDownItems.Insert(menutools.DropDownItems.IndexOf(seperatortoolsconfig), menu); break;
				case MenuSection.ToolsTesting: menutools.DropDownItems.Add(menu); break;
				case MenuSection.HelpManual: menuhelp.DropDownItems.Insert(menuhelp.DropDownItems.IndexOf(seperatorhelpmanual), menu); break;
				case MenuSection.HelpAbout: menuhelp.DropDownItems.Add(menu); break;
				case MenuSection.Top:
					menumain.Items.Insert(menumain.Items.IndexOf(menutools), menu);
					if(menu is ToolStripMenuItem topmenu) MenuOverflowGuard.Attach(topmenu, this);
					break;
			}
			
			ApplyShortcutKeys(items);
		}

		//mxd
		public void AddModesMenu(ToolStripItem menu, string group) 
		{
			// Fix tags to full action names. A plain array, since Mono's ToolStripItemCollection.Add re-owns
			// the item without removing it from its strip, leaving a stale copy (blank menu rows)
			ToolStripItem[] items = { menu };
			RenameTagsToFullActions(items, General.Plugins.FindPluginByAssembly(Assembly.GetCallingAssembly()));
			
			//find the separator we need
			for(int i = 0; i < menumode.DropDownItems.Count; i++) 
			{
				if(menumode.DropDownItems[i] is ToolStripSeparator && menumode.DropDownItems[i].Text == group) 
				{
					menumode.DropDownItems.Insert(i + 1, menu);
					break;
				}
			}

			ApplyShortcutKeys(items);
		}
		
		// Fills a menu-bar submenu with copies of a toolbar dropdown's items; a click is passed on to the toolbar item
		private void MirrorDropDownItems(ToolStripDropDownItem source, ToolStripMenuItem target)
		{
			target.DropDownItems.Clear();
			foreach(ToolStripItem src in source.DropDownItems)
			{
				if(src is ToolStripSeparator)
				{
					int count = target.DropDownItems.Count;
					if(count > 0 && !(target.DropDownItems[count - 1] is ToolStripSeparator))
						target.DropDownItems.Add(new ToolStripSeparator());
				}
				else if(src is ToolStripMenuItem srcitem && srcitem.Available)
				{
					ToolStripMenuItem item = new ToolStripMenuItem(srcitem.Text, srcitem.Image) { Checked = srcitem.Checked, Enabled = srcitem.Enabled, Tag = srcitem };
					item.Click += mirroreditem_Click;
					target.DropDownItems.Add(item);
				}
			}

			// Skipped items (the test parameters box) can leave a trailing separator
			int last = target.DropDownItems.Count - 1;
			if(last >= 0 && target.DropDownItems[last] is ToolStripSeparator) target.DropDownItems.RemoveAt(last);
			target.Visible = (target.DropDownItems.Count > 0);
		}

		private void mirroreditem_Click(object sender, EventArgs e)
		{
			ToolStripMenuItem src = (ToolStripMenuItem)((ToolStripItem)sender).Tag;
			if(src.CheckOnClick) src.Checked = !src.Checked;
			else src.PerformClick();
		}

		// Removes a menu
		public void RemoveMenu(ToolStripItem menu)
		{
			// We actually have no idea in which menu this item is,
			// so try removing from all menus and the top strip
			MenuOverflowGuard.RestoreAll();
			if(menu is ToolStripMenuItem topmenu) MenuOverflowGuard.Detach(topmenu);
			menufile.DropDownItems.Remove(menu);
			menuedit.DropDownItems.Remove(menu);
			menumode.DropDownItems.Remove(menu); //mxd
			menuview.DropDownItems.Remove(menu);
			menuprefabs.DropDownItems.Remove(menu);
			menutools.DropDownItems.Remove(menu);
			menuhelp.DropDownItems.Remove(menu);
			menumain.Items.Remove(menu);
		}
		
		// Public method to apply shortcut keys
		internal void ApplyShortcutKeys()
		{
			// Apply shortcut keys to menus
			ApplyShortcutKeys(menumain.Items);
		}
		
		// This sets the shortcut keys on menu items
		private static void ApplyShortcutKeys(System.Collections.IEnumerable items)
		{
			// Go for all controls to find menu items
			foreach(ToolStripItem item in items)
			{
				// This is a menu item?
				if(item is ToolStripMenuItem)
				{
					// Get the item in proper type
					ToolStripMenuItem menuitem = (item as ToolStripMenuItem);

					// Tag set for this item?
					if(menuitem.Tag is string)
					{
						// Action with this name available?
						string actionname = menuitem.Tag.ToString();
						if(General.Actions.Exists(actionname))
						{
							// Put the action shortcut key on the menu item
							menuitem.ShortcutKeyDisplayString = Actions.Action.GetShortcutKeyDesc(General.Actions[actionname].ShortcutKey);
						}
					}
					// Edit mode info set for this item?
					else if(menuitem.Tag is EditModeInfo)
					{
						// Action with this name available?
						EditModeInfo modeinfo = (EditModeInfo)menuitem.Tag;
						string actionname = modeinfo.SwitchAction.GetFullActionName(modeinfo.Plugin.Assembly);
						if(General.Actions.Exists(actionname))
						{
							// Put the action shortcut key on the menu item
							menuitem.ShortcutKeyDisplayString = Actions.Action.GetShortcutKeyDesc(General.Actions[actionname].ShortcutKey);
						}
					}

					// Recursively apply shortcut keys to child menu items as well
					if(HasSubItems(menuitem)) ApplyShortcutKeys(menuitem.DropDownItems);
				}
			}
		}

		// Mono gives a leaf item a drop-down window as soon as DropDownItems is read, and disposing the item keeps it
		private static bool HasSubItems(ToolStripMenuItem item)
		{
#if MONO_WINFORMS
			return item.HasDropDownItems;
#else
			return item.DropDownItems.Count > 0; // HasDropDownItems skips a submenu whose items are all hidden
#endif
		}

		// This fixes short action names to fully qualified
		// action names on menu item tags
		private static void RenameTagsToFullActions(System.Collections.IEnumerable items, Plugin plugin)
		{
			// Go for all controls to find menu items
			foreach(ToolStripItem item in items)
			{
				// Tag set for this item?
				if(item.Tag is string)
				{
					// Check if the tag does not already begin with the assembly name, or name a core action
					if(!((string)item.Tag).StartsWith(plugin.Name + "_", StringComparison.OrdinalIgnoreCase) && !((string)item.Tag).StartsWith("builder_", StringComparison.Ordinal))
					{
						// Change the tag to a fully qualified action name
						item.Tag = plugin.Name.ToLowerInvariant() + "_" + (string)item.Tag;
					}
				}

				// This is a menu item?
				if(item is ToolStripMenuItem)
				{
					// Get the item in proper type
					ToolStripMenuItem menuitem = (item as ToolStripMenuItem);
					
					// Recursively perform operation on child menu items
					if(HasSubItems(menuitem)) RenameTagsToFullActions(menuitem.DropDownItems, plugin);
				}
			}
		}
		
		#endregion

		#region ================== File Menu

		// This sets up the file menu
		private void UpdateFileMenu()
		{
			//mxd. Show/hide items
			bool show = (General.Map != null); //mxd
			itemclosemap.Visible = show;
			itemsavemap.Visible = show;
			itemsavemapas.Visible = show;
			itemsavemapinto.Visible = show;
			itemopenmapincurwad.Visible = show; //mxd
			itemimport.Visible = show; //mxd
			itemexport.Visible = show; //mxd
			seperatorfileopen.Visible = show; //mxd
			seperatorfilesave.Visible = show; //mxd

			// Toolbar icons
			buttonsavemap.Enabled = show;
		}

		// This sets the recent files from configuration
		private void CreateRecentFiles()
		{
			bool anyitems = false;

			// Where to insert
			int insertindex = menufile.DropDownItems.IndexOf(itemnorecent);
			
			// Create all items
			recentitems = new ToolStripMenuItem[General.Settings.MaxRecentFiles];
			for(int i = 0; i < General.Settings.MaxRecentFiles; i++)
			{
				// Create item
				recentitems[i] = new ToolStripMenuItem("");
				recentitems[i].Tag = "";
				recentitems[i].Click += recentitem_Click;
				menufile.DropDownItems.Insert(insertindex + i, recentitems[i]);

				// Get configuration setting
				string filename = General.Settings.ReadSetting("recentfiles.file" + i, "");
				if(!string.IsNullOrEmpty(filename) && File.Exists(filename))
				{
					// Set up item
					int number = i + 1;
					recentitems[i].Text = "&" + number + "  " + GetDisplayFilename(filename);
					recentitems[i].Tag = filename;
					recentitems[i].Visible = true;
					anyitems = true;
				}
				else
				{
					// Hide item
					recentitems[i].Visible = false;
				}
			}

			// Hide the no recent item when there are items
			itemnorecent.Visible = !anyitems;
		}
		
		// This saves the recent files list
		private void SaveRecentFiles()
		{
			// Go for all items
			for(int i = 0; i < recentitems.Length; i++)
			{
				// Recent file set?
				if(!string.IsNullOrEmpty(recentitems[i].Text))
				{
					// Save to configuration
					General.Settings.WriteSetting("recentfiles.file" + i, recentitems[i].Tag.ToString());
				}
			}

			// Save program configuration
			General.SaveSettings();
		}
		
		// This adds a recent file to the list
		internal void AddRecentFile(string filename)
		{
			//mxd. Recreate recent files list
			if(recentitems.Length != General.Settings.MaxRecentFiles)
			{
				UpdateRecentItems();
			}

			int movedownto = General.Settings.MaxRecentFiles - 1;
			
			// Check if this file is already in the list
			for(int i = 0; i < General.Settings.MaxRecentFiles; i++)
			{
				// File same as this item?
				if(string.Compare(filename, recentitems[i].Tag.ToString(), true) == 0)
				{
					// Move down to here so that this item will disappear
					movedownto = i;
					break;
				}
			}
			
			// Go for all items, except the last one, backwards
			for(int i = movedownto - 1; i >= 0; i--)
			{
				// Move recent file down the list
				int number = i + 2;
				recentitems[i + 1].Text = "&" + number + "  " + GetDisplayFilename(recentitems[i].Tag.ToString());
				recentitems[i + 1].Tag = recentitems[i].Tag.ToString();
				recentitems[i + 1].Visible = !string.IsNullOrEmpty(recentitems[i].Tag.ToString());
			}

			// Add new file at the top
			recentitems[0].Text = "&1  " + GetDisplayFilename(filename);
			recentitems[0].Tag = filename;
			recentitems[0].Visible = true;

			// Hide the no recent item
			itemnorecent.Visible = false;

			SaveRecentFiles();
		}

		//mxd
		private void UpdateRecentItems()
		{
			foreach(ToolStripMenuItem item in recentitems)
				menufile.DropDownItems.Remove(item);

			//SaveRecentFiles();
			CreateRecentFiles();
		}

		// This returns the trimmed file/path string
		private string GetDisplayFilename(string filename)
		{
			// String doesnt fit?
			if(MeasureString(filename, this.Font).Width > MAX_RECENT_FILES_PIXELS)
			{
				// Start chopping off characters
				for(int i = filename.Length - 6; i >= 0; i--)
				{
					// Does it fit now?
					string newname = filename.Substring(0, 3) + "..." + filename.Substring(filename.Length - i, i);
					if(MeasureString(newname, this.Font).Width <= MAX_RECENT_FILES_PIXELS) return newname;
				}

				// Cant find anything that fits (most unlikely!)
				return "wtf?!";
			}
			else
			{
				// The whole string fits
				return filename;
			}
		}
		
		// Exit clicked
		private void itemexit_Click(object sender, EventArgs e) { this.Close(); }

		// Recent item clicked
		private void recentitem_Click(object sender, EventArgs e)
		{
			// Get the item that was clicked
			ToolStripItem item = (sender as ToolStripItem);

			// The case of the filename might be different when the file was renamed, due to case sensitivity, so we need to find the exact file
			string filename = item.Tag.ToString();
			string[] possiblefiles = Directory.GetFiles(Path.GetDirectoryName(filename), Path.GetFileName(filename));

			if (!possiblefiles.Contains(filename))
			{
				// This should never happen
				if (possiblefiles.Length == 0)
				{
					General.Interface.DisplayStatus(StatusType.Warning, $"The file '{filename}  could not be found.");
					return;
				}

				// Just pick the first matching file
				filename = possiblefiles[0];
			}

			// Open this file
			General.OpenMapFile(filename, null);
		}

		//mxd
		private void menufile_DropDownOpening(object sender, EventArgs e)
		{
			UpdateRecentItems();
		}
		
		#endregion

		#region ================== Edit Menu

		// This sets up the edit menu
		private void UpdateEditMenu()
		{
			// No edit menu when no map open
			menuedit.Visible = (General.Map != null);
			
			// Enable/disable items
			itemundo.Enabled = (General.Map != null) && (General.Map.UndoRedo.NextUndo != null);
			itemredo.Enabled = (General.Map != null) && (General.Map.UndoRedo.NextRedo != null);
			itemcut.Enabled = (General.Map != null) && (General.Editing.Mode != null) && General.Editing.Mode.Attributes.AllowCopyPaste;
			itemcopy.Enabled = (General.Map != null) && (General.Editing.Mode != null) && General.Editing.Mode.Attributes.AllowCopyPaste;
			itempaste.Enabled = (General.Map != null) && (General.Editing.Mode != null) && General.Editing.Mode.Attributes.AllowCopyPaste;
			itempastespecial.Enabled = (General.Map != null) && (General.Editing.Mode != null) && General.Editing.Mode.Attributes.AllowCopyPaste;
			itemsplitjoinedsectors.Checked = General.Settings.SplitJoinedSectors; //mxd
			itemautoclearsidetextures.Checked = General.Settings.AutoClearSidedefTextures; //mxd
			itemdynamicgridsize.Enabled = (General.Map != null); //mxd
			itemdynamicgridsize.Checked = General.Settings.DynamicGridSize; //mxd

			// Determine undo description
			if(itemundo.Enabled)
				itemundo.Text = "Undo " + General.Map.UndoRedo.NextUndo.Description;
			else
				itemundo.Text = "Undo";

			// Determine redo description
			if(itemredo.Enabled)
				itemredo.Text = "Redo " + General.Map.UndoRedo.NextRedo.Description;
			else
				itemredo.Text = "Redo";

			// Discarded redo branch
			itemundobranch.Enabled = (General.Map != null) && General.Map.UndoRedo.HasDiscardedBranch;
			itemundobranch.Text = itemundobranch.Enabled ? "Restore Discarded Changes (" + General.Map.UndoRedo.DiscardedBranchCount + ")" : "Restore Discarded Changes";

			// Toolbar icons
			buttonundo.Enabled = itemundo.Enabled;
			buttonredo.Enabled = itemredo.Enabled;
			buttonundo.ToolTipText = itemundo.Text;
			buttonredo.ToolTipText = itemredo.Text;
			buttonautoclearsidetextures.Checked = itemautoclearsidetextures.Checked; //mxd
			buttoncut.Enabled = itemcut.Enabled;
			buttoncopy.Enabled = itemcopy.Enabled;
			buttonpaste.Enabled = itempaste.Enabled;

			//mxd. Geometry merge mode items
			if(General.Map != null)
			{
				for(int i = 0; i < geomergemodesbuttons.Length; i++)
				{
					// Check the correct item
					geomergemodesbuttons[i].Checked = (i == (int)General.Settings.MergeGeometryMode);
					geomergemodesitems[i].Checked = (i == (int)General.Settings.MergeGeometryMode);
				}
			}
		}

		//mxd
		private void menuedit_DropDownOpening(object sender, EventArgs e) 
		{
			if(General.Map == null) 
			{
				selectGroup.Enabled = false;
				clearGroup.Enabled = false;
				addToGroup.Enabled = false;
				return;
			}

			//get data
			ToolStripItem item;
			GroupInfo[] infos = new GroupInfo[10];
			for(int i = 0; i < infos.Length; i++) infos[i] = General.Map.Map.GetGroupInfo(i);

			//update "Add to group" menu
			addToGroup.Enabled = true;
			addToGroup.DropDownItems.Clear();
			foreach(GroupInfo gi in infos) 
			{
				item = addToGroup.DropDownItems.Add(gi.ToString());
				item.Tag = "builder_assigngroup" + gi.Index;
				item.Click += InvokeTaggedAction;
			}

			//update "Select group" menu
			selectGroup.DropDownItems.Clear();
			foreach(GroupInfo gi in infos) 
			{
				if(gi.Empty) continue;
				item = selectGroup.DropDownItems.Add(gi.ToString());
				item.Tag = "builder_selectgroup" + gi.Index;
				item.Click += InvokeTaggedAction;
			}

			//update "Clear group" menu
			clearGroup.DropDownItems.Clear();
			foreach(GroupInfo gi in infos) 
			{
				if(gi.Empty) continue;
				item = clearGroup.DropDownItems.Add(gi.ToString());
				item.Tag = "builder_cleargroup" + gi.Index;
				item.Click += InvokeTaggedAction;
			}

			selectGroup.Enabled = selectGroup.DropDownItems.Count > 0;
			clearGroup.Enabled = clearGroup.DropDownItems.Count > 0;
		}

		//mxd. Action to toggle comments rendering
		[BeginAction("togglecomments")]
		internal void ToggleComments()
		{
			// Cycles off, icons, icons and text
			CommentDisplay next = NextCommentDisplay(General.Settings.CommentDisplay);
			General.Settings.CommentDisplay = next;
			buttontogglecomments.Checked = next != CommentDisplay.Off;
			itemtogglecomments.Checked = buttontogglecomments.Checked;
			DisplayStatus(StatusType.Action, CommentDisplayStatus(next));

			// Redraw display to show changes
			RedrawDisplay();
		}

		[BeginAction("togglerulers")]
		internal void ToggleRulers()
		{
			General.Settings.ShowRulers = !General.Settings.ShowRulers;
			itemtogglerulers.Checked = General.Settings.ShowRulers;
			DisplayStatus(StatusType.Action, General.Settings.ShowRulers ? "Rulers are SHOWN." : "Rulers are HIDDEN.");
			RedrawDisplay();
		}

		internal static CommentDisplay NextCommentDisplay(CommentDisplay current)
		{
			switch(current)
			{
				case CommentDisplay.Off: return CommentDisplay.Icons;
				case CommentDisplay.Icons: return CommentDisplay.IconsAndText;
				default: return CommentDisplay.Off;
			}
		}

		internal static string CommentDisplayStatus(CommentDisplay display)
		{
			switch(display)
			{
				case CommentDisplay.Icons: return "Comments: icons only";
				case CommentDisplay.IconsAndText: return "Comments: icons and text";
				default: return "Comments: hidden";
			}
		}

		//mxd. Action to toggle fixed things scale
		[BeginAction("togglefixedthingsscale")]
		internal void ToggleFixedThingsScale()
		{
			buttontogglefixedthingsscale.Checked = !buttontogglefixedthingsscale.Checked;
			itemtogglefixedthingsscale.Checked = buttontogglefixedthingsscale.Checked;
			General.Settings.FixedThingsScale = buttontogglefixedthingsscale.Checked;
			DisplayStatus(StatusType.Action, "Fixed things scale is " + (buttontogglefixedthingsscale.Checked ? "ENABLED" : "DISABLED"));

			// Redraw display to show changes
			RedrawDisplay();
		}
		
		//mxd. Action to toggle fixed things scale
		[BeginAction("togglealwaysshowvertices")]
		internal void ToggleAlwaysShowVertices()
		{
			General.Settings.AlwaysShowVertices = !General.Settings.AlwaysShowVertices;
			itemtogglealwaysshowvertices.Checked = General.Settings.AlwaysShowVertices;
			
			DisplayStatus(StatusType.Action, "Always show vertices is " + (General.Settings.AlwaysShowVertices ? "ENABLED" : "DISABLED"));

			// Redraw display to show changes
			RedrawDisplay();
		}

		// Action to toggle snap to grid
		[BeginAction("togglesnap")]
		internal void ToggleSnapToGrid()
		{
			buttonsnaptogrid.Checked = !buttonsnaptogrid.Checked;
			itemsnaptogrid.Checked = buttonsnaptogrid.Checked;
			DisplayStatus(StatusType.Action, "Snap to grid is " + (buttonsnaptogrid.Checked ? "ENABLED" : "DISABLED"));
		}

		// Action to toggle auto merge
		[BeginAction("toggleautomerge")]
		internal void ToggleAutoMerge()
		{
			buttonautomerge.Checked = !buttonautomerge.Checked;
			itemautomerge.Checked = buttonautomerge.Checked;
			DisplayStatus(StatusType.Action, "Snap to geometry is " + (buttonautomerge.Checked ? "ENABLED" : "DISABLED"));
		}

		//mxd
		[BeginAction("togglejoinedsectorssplitting")]
		internal void ToggleJoinedSectorsSplitting()
		{
			buttonsplitjoinedsectors.Checked = !buttonsplitjoinedsectors.Checked;
			itemsplitjoinedsectors.Checked = buttonsplitjoinedsectors.Checked;
			General.Settings.SplitJoinedSectors = buttonsplitjoinedsectors.Checked;
			DisplayStatus(StatusType.Action, "Joined sectors splitting is " + (General.Settings.SplitJoinedSectors ? "ENABLED" : "DISABLED"));
		}

		//mxd
		[BeginAction("togglebrightness")]
		internal void ToggleBrightness() 
		{
			Renderer.FullBrightness = !Renderer.FullBrightness;
			buttonfullbrightness.Checked = Renderer.FullBrightness;
			itemfullbrightness.Checked = Renderer.FullBrightness;

			string shorttext = "Full brightness is now " + (Renderer.FullBrightness ? "ON" : "OFF") + ".";
			string text = shorttext;
			string key = Actions.Action.GetShortcutKeyDesc(General.Actions.Current.ShortcutKey);

			if (!string.IsNullOrEmpty(key))
				text += $" Press '{key}' to toggle.";

			General.ToastManager.ShowToast("togglebrightness", ToastType.INFO, "Changed full brightness", text, shorttext);

			// Redraw display to show changes
			General.Interface.RedrawDisplay();
		}

		//mxd
		[BeginAction("togglegrid")]
		protected void ToggleGrid()
		{
			if (General.Map == null)
				return;

			General.Settings.RenderGrid = !General.Settings.RenderGrid;
			itemtogglegrid.Checked = General.Settings.RenderGrid;
			buttontogglegrid.Checked = General.Settings.RenderGrid;
			General.Interface.DisplayStatus(StatusType.Action, "Grid rendering is " + (General.Settings.RenderGrid ? "ENABLED" : "DISABLED"));

			// Redraw display to show changes
			General.Map.CRenderer2D.GridVisibilityChanged();
			General.Interface.RedrawDisplay();
		}
		
		[BeginAction("aligngridtolinedef")]
		protected void AlignGridToLinedef()
		{
			if (General.Map == null)
				return;

			if (General.Map.Map.SelectedLinedefsCount != 1)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Exactly one linedef must be selected");
				General.Interface.MessageBeep(MessageBeepType.Warning);
				return;
			}
			Linedef line = General.Map.Map.SelectedLinedefs.First.Value;
			Vertex vertex = line.Start;
			General.Map.Grid.SetGridRotation(line.Angle);
			General.Map.Grid.SetGridOrigin(vertex.Position.x, vertex.Position.y);
			General.Map.CRenderer2D.GridVisibilityChanged();
			General.Interface.RedrawDisplay();
		}

		[BeginAction("setgridorigintovertex")]
		protected void SetGridOriginToVertex()
		{
			if (General.Map == null)
				return;

			if (General.Map.Map.SelectedVerticessCount != 1)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Exactly one vertex must be selected");
				General.Interface.MessageBeep(MessageBeepType.Warning);
				return;
			}
			Vertex vertex = General.Map.Map.SelectedVertices.First.Value;
			General.Map.Grid.SetGridOrigin(vertex.Position.x, vertex.Position.y);
			General.Map.CRenderer2D.GridVisibilityChanged();
			General.Interface.RedrawDisplay();
		}

		[BeginAction("resetgrid")]
		protected void ResetGrid()
		{
			if (General.Map == null)
				return;

			General.Map.Grid.SetGridRotation(0.0f);
			General.Map.Grid.SetGridOrigin(0, 0);
			General.Map.CRenderer2D.GridVisibilityChanged();
			General.Interface.RedrawDisplay();
		}

		[BeginAction("togglepolargrid")]
		protected void TogglePolarGrid()
		{
			if(General.Map == null) return;

			GridSetup grid = General.Map.Grid;
			grid.SetPolar(!grid.Polar);
			if(grid.Polar && !grid.PolarActive)
				General.Interface.DisplayStatus(StatusType.Warning, "Polar grid is on. It appears once the 2D cursor is placed (Edit > 2D Cursor).");
			else
				General.Interface.DisplayStatus(StatusType.Action, "Polar grid is " + (grid.Polar ? "ON" : "OFF"));
			General.Interface.RedrawDisplay();
		}

		//mxd
		[BeginAction("toggledynamicgrid")]
		protected void ToggleDynamicGrid()
		{
			General.Settings.DynamicGridSize = !General.Settings.DynamicGridSize;
			itemdynamicgridsize.Checked = General.Settings.DynamicGridSize;
			buttontoggledynamicgrid.Checked = General.Settings.DynamicGridSize;
			General.Interface.DisplayStatus(StatusType.Action, "Dynamic grid size is " + (General.Settings.DynamicGridSize ? "ENABLED" : "DISABLED"));

			// Redraw display to show changes
			if(General.Editing.Mode is ClassicMode) ((ClassicMode)General.Editing.Mode).MatchGridSizeToDisplayScale();
			General.Interface.RedrawDisplay();
		}

		//mxd
		[BeginAction("toggleautoclearsidetextures")]
		internal void ToggleAutoClearSideTextures() 
		{
			buttonautoclearsidetextures.Checked = !buttonautoclearsidetextures.Checked;
			itemautoclearsidetextures.Checked = buttonautoclearsidetextures.Checked;
			General.Settings.AutoClearSidedefTextures = buttonautoclearsidetextures.Checked;
			DisplayStatus(StatusType.Action, "Auto removal of unused sidedef textures is " + (buttonautoclearsidetextures.Checked ? "ENABLED" : "DISABLED"));
		}

		//mxd
		[BeginAction("viewusedtags")]
		internal void ViewUsedTags() 
		{
			if (General.Map == null)
				return;

			using(MapStatisticsForm form = new MapStatisticsForm(MapStatisticsTab.Tags))
				form.ShowDialog(this);
		}

		//mxd
		[BeginAction("viewthingtypes")]
		internal void ViewThingTypes()
		{
			if (General.Map == null)
				return;

			using(MapStatisticsForm form = new MapStatisticsForm(MapStatisticsTab.Things))
				form.ShowDialog(this);
		}

		[BeginAction("viewmapstatistics")]
		internal void ViewMapStatistics()
		{
			if(General.Map == null)
				return;

			using(MapStatisticsForm form = new MapStatisticsForm(null))
				form.ShowDialog(this);
		}

		//mxd
		[BeginAction("geomergeclassic")]
		private void GeoMergeClassic()
		{
			General.Settings.MergeGeometryMode = MergeGeometryMode.CLASSIC;
			UpdateToolbar();
			UpdateEditMenu();
			DisplayStatus(StatusType.Action, "\"Merge Dragged Vertices Only\" mode selected");
		}

		//mxd
		[BeginAction("geomerge")]
		private void GeoMerge()
		{
			General.Settings.MergeGeometryMode = MergeGeometryMode.MERGE;
			UpdateToolbar();
			UpdateEditMenu();
			DisplayStatus(StatusType.Action, "\"Merge Dragged Geometry\" mode selected");
		}

		//mxd
		[BeginAction("georeplace")]
		private void GeoReplace()
		{
			General.Settings.MergeGeometryMode = MergeGeometryMode.REPLACE;
			UpdateToolbar();
			UpdateEditMenu();
			DisplayStatus(StatusType.Action, "\"Replace with Dragged Geometry\" mode selected");
		}
		
		#endregion

		#region ================== View Menu

		// The mirrored toolbar dropdowns and the side panel list change while the menu is closed
		private void menuview_DropDownOpening(object sender, EventArgs e)
		{
			MirrorDropDownItems(thingfilters, itemthingsfilterlist);
			MirrorDropDownItems(linedefcolorpresets, itemlinedefcolorpresetlist);
			RebuildSidePanelsMenu();
			UpdateBookmarkMenu();
		}

		// Lists the side panel tabs in tab order, checking the one shown
		private void RebuildSidePanelsMenu()
		{
			itemsidepanels.DropDownItems.Clear();
			Docker selected = (dockerspanel.IsCollpased ? null : dockerspanel.SelectedDocker);
			foreach(Docker d in dockerspanel.Dockers)
			{
				ToolStripMenuItem item = new ToolStripMenuItem(d.Title.Replace("&", "&&")) { Tag = d, Checked = (d == selected) };
				item.Click += sidepanelitem_Click;
				itemsidepanels.DropDownItems.Add(item);
			}
			itemsidepanels.Enabled = (dockerspanel.Visible && itemsidepanels.DropDownItems.Count > 0);
		}

		// With auto-hide on, the panel stays open until the cursor enters and leaves it
		private void sidepanelitem_Click(object sender, EventArgs e)
		{
			Docker d = (Docker)((ToolStripItem)sender).Tag;
			if(!dockerspanel.Contains(d)) return;
			ReleaseAllKeys();
			dockerspanel.Expand();
			dockerspanel.SelectDocker(d);
		}

		// This sets up the View menu
		private void UpdateViewMenu()
		{
			menuview.Visible = (General.Map != null); //mxd
			
			// Menu items
			itemfullbrightness.Checked = Renderer.FullBrightness; //mxd
			itemtogglegrid.Checked = General.Settings.RenderGrid; //mxd
			itemtoggleinfo.Checked = IsInfoPanelExpanded;
			itemtogglecomments.Visible = (General.Map != null); //mxd
			itemtogglecomments.Checked = General.Settings.RenderComments; //mxd
			itemtogglefixedthingsscale.Visible = (General.Map != null); //mxd
			itemtogglefixedthingsscale.Checked = General.Settings.FixedThingsScale; //mxd
			itemrulers.Visible = (General.Map != null);
			itemtogglerulers.Checked = General.Settings.ShowRulers;
			itemmeasuremode.Enabled = (General.Map != null && General.Editing.GetEditModeInfo("MeasureMode") != null);
			itemtogglefog.Checked = General.Settings.GZDrawFog;
			itemtoggleanimatedtextures.Checked = General.Settings.GZAnimateTextures;
			itemtogglematerials.Checked = General.Settings.GZDrawMaterials;
			itemtogglelightmappreview.Checked = General.Settings.LightmapPreview;
			buttontogglelightmappreview.Checked = General.Settings.LightmapPreview;
			buttontoggleocclusionculling.Checked = General.Settings.VisualOcclusionCulling;
			buttontogglevisualgrid.Checked = General.Settings.VisualGridMode != VisualGridMode.NONE;
			buttontoggleminimap.Checked = General.Settings.VisualMinimapMode != VisualMinimapMode.NONE;
			itemtogglesky.Checked = General.Settings.GZDrawSky;
			itemtoggleocclusionculling.Checked = General.Settings.VisualOcclusionCulling;
			foreach(ToolStripMenuItem item in itemtogglevisualgrid.DropDownItems)
				item.Checked = ((VisualGridMode)Convert.ToInt32(item.Tag) == General.Settings.VisualGridMode);
			itemminimapoff.Checked = (General.Settings.VisualMinimapMode == VisualMinimapMode.NONE);
			itemminimapnorthup.Checked = (General.Settings.VisualMinimapMode == VisualMinimapMode.NORTHUP);
			itemminimapfollow.Checked = (General.Settings.VisualMinimapMode == VisualMinimapMode.FOLLOW);
			itemminimaprange1024.Checked = (General.Settings.VisualMinimapRange == 1024);
			itemminimaprange2048.Checked = (General.Settings.VisualMinimapRange == 2048);
			itemminimaprange4096.Checked = (General.Settings.VisualMinimapRange == 4096);
			itemminimaprange8192.Checked = (General.Settings.VisualMinimapRange == 8192);
			itemtoggleclassicrendering.Checked = General.Settings.ClassicRendering;
			foreach (ToolStripMenuItem item in itemtoggleeventlines.DropDownItems) //Check mark to show which Event Lines mode is currently active
				{
					item.Checked = ((EventLinesRenderMode)Convert.ToInt32(item.Tag) == General.Settings.GZShowEventLines);
					if(item.Checked) itemtoggleeventlines.Image = item.Image;
				}
			itemtogglevisualverts.Visible = (General.Map != null && General.Map.UDMF);
			itemtogglevisualverts.Checked = General.Settings.GZShowVisualVertices;

			// Update Model Rendering Mode items...
			foreach(ToolStripMenuItem item in itemmodelmodes.DropDownItems)
			{
				item.Checked = ((ModelRenderMode)item.Tag == General.Settings.GZDrawModelsMode);
				if(item.Checked) itemmodelmodes.Image = item.Image;
			}

			// Update Dynamic Light Mode items...
			foreach(ToolStripMenuItem item in itemdynlightmodes.DropDownItems)
			{
				item.Checked = ((LightRenderMode)item.Tag == General.Settings.GZDrawLightsMode);
				if(item.Checked) itemdynlightmodes.Image = item.Image;
			}
			
			// View mode items
			if(General.Map != null)
			{
				for(int i = 0; i < Renderer2D.NUM_VIEW_MODES; i++)
				{
					// Check the correct item
					viewmodesbuttons[i].Checked = (i == (int)General.Map.CRenderer2D.ViewMode);
					viewmodesitems[i].Checked = (i == (int)General.Map.CRenderer2D.ViewMode);
				}
			}
		}

		//mxd
		[BeginAction("gztoggleenhancedrendering")]
		public void ToggleEnhancedRendering()
		{
			General.Settings.EnhancedRenderingEffects = !General.Settings.EnhancedRenderingEffects;

			General.Settings.GZDrawFog = General.Settings.EnhancedRenderingEffects;
			General.Settings.GZAnimateTextures = General.Settings.EnhancedRenderingEffects;
			General.Settings.GZDrawMaterials = General.Settings.EnhancedRenderingEffects;
			General.Settings.GZDrawSky = General.Settings.EnhancedRenderingEffects;
			General.Settings.GZDrawLightsMode = (General.Settings.EnhancedRenderingEffects ? LightRenderMode.ALL : LightRenderMode.NONE);
			General.Settings.GZDrawModelsMode = (General.Settings.EnhancedRenderingEffects ? ModelRenderMode.ALL : ModelRenderMode.NONE);

			string shorttext = "Enhanced rendering effects are " + (General.Settings.EnhancedRenderingEffects ? "ENABLED" : "DISABLED") + ".";
			string text = shorttext;
			string key = Actions.Action.GetShortcutKeyDesc(General.Actions.Current.ShortcutKey);

			if (!string.IsNullOrEmpty(key))
				text += $" Press '{key}' to toggle.";

			General.ToastManager.ShowToast("gztoggleenhancedrendering", ToastType.INFO, "Changed enhanced rendering", text, shorttext);

			UpdateGZDoomPanel();
			UpdateViewMenu();
		}

		//mxd
		[BeginAction("gztogglefog")]
		internal void ToggleFog()
		{
			General.Settings.GZDrawFog = !General.Settings.GZDrawFog;

			itemtogglefog.Checked = General.Settings.GZDrawFog;
			buttontogglefog.Checked = General.Settings.GZDrawFog;

			General.MainWindow.DisplayStatus(StatusType.Action, "Fog and distance lighting are " + (General.Settings.GZDrawFog ? "ENABLED" : "DISABLED"));
			General.MainWindow.RedrawDisplay();
			General.MainWindow.UpdateGZDoomPanel();
		}

		[BeginAction("gztogglematerials")]
		internal void ToggleMaterials()
		{
			General.Settings.GZDrawMaterials = !General.Settings.GZDrawMaterials;
			UpdateViewMenu();
			UpdateGZDoomPanel();
			DisplayStatus(StatusType.Action, "Materials rendering is " + (General.Settings.GZDrawMaterials ? "ENABLED" : "DISABLED"));
			RedrawDisplay();
		}

		[BeginAction("togglelightmappreview")]
		internal void ToggleLightmapPreview()
		{
			General.Settings.LightmapPreview = !General.Settings.LightmapPreview;
			UpdateViewMenu();
			if(General.Map == null) return;
			// In Visual mode the bake is checked now, and the next processed frame rebuilds geometry and redraws
			if(General.Editing.Mode is VisualMode) General.Map.RefreshLightmapPreview();
			else RedrawDisplay();
			DisplayStatus(StatusType.Action, General.Map.LightmapPreviewStatus ?? "No current lightmap to preview");
		}

		[BeginAction("gztoggleanimatedtextures")]
		internal void ToggleAnimatedTextures()
		{
			General.Settings.GZAnimateTextures = !General.Settings.GZAnimateTextures;
			UpdateViewMenu();
			UpdateGZDoomPanel();
			DisplayStatus(StatusType.Action, "Texture animation is " + (General.Settings.GZAnimateTextures ? "ENABLED" : "DISABLED"));
			RedrawDisplay();
		}

		//mxd
		[BeginAction("gztogglesky")]
		internal void ToggleSky()
		{
			General.Settings.GZDrawSky = !General.Settings.GZDrawSky;

			itemtogglesky.Checked = General.Settings.GZDrawSky;
			buttontogglesky.Checked = General.Settings.GZDrawSky;

			General.MainWindow.DisplayStatus(StatusType.Action, "Sky rendering is " + (General.Settings.GZDrawSky ? "ENABLED" : "DISABLED"));
			General.MainWindow.RedrawDisplay();
			General.MainWindow.UpdateGZDoomPanel();
		}

		[BeginAction("toggleocclusionculling")]
		internal void ToggleOcclusionCulling()
		{
			General.Settings.VisualOcclusionCulling = !General.Settings.VisualOcclusionCulling;
			buttontoggleocclusionculling.Checked = General.Settings.VisualOcclusionCulling;
			itemtoggleocclusionculling.Checked = General.Settings.VisualOcclusionCulling;

			General.MainWindow.DisplayStatus(StatusType.Action, "Occlusion culling is " + (General.Settings.VisualOcclusionCulling ? "ENABLED" : "DISABLED"));
			General.MainWindow.RedrawDisplay();
		}

		[BeginAction("togglevisualmediumspeed")]
		internal void ToggleVisualMediumSpeed()
		{
			General.Settings.VisualMediumMoveSpeed = !General.Settings.VisualMediumMoveSpeed;
			itemvisualmediumspeed.Checked = General.Settings.VisualMediumMoveSpeed;

			string shorttext = General.Settings.VisualMediumMoveSpeed
				? $"Medium move speed is ON ({General.Settings.VisualMediumMovePercent} % of Move speed)."
				: "Medium move speed is OFF.";
			string text = shorttext;
			string key = Actions.Action.GetShortcutKeyDesc(General.Actions.Current.ShortcutKey);
			if(!string.IsNullOrEmpty(key)) text += $" Press '{key}' to toggle.";

			General.ToastManager.ShowToast("togglevisualmediumspeed", ToastType.INFO, "Changed Visual mode move speed", text, shorttext);
		}

		[BeginAction("togglevisualgrid")]
		internal void ToggleVisualGrid()
		{
			General.Settings.VisualGridMode = VisualGrid.Next(General.Settings.VisualGridMode);
			string shorttext;
			switch(General.Settings.VisualGridMode)
			{
				case VisualGridMode.AIMED: shorttext = "Visual grid on the AIMED surface"; break;
				case VisualGridMode.ALL: shorttext = "Visual grid on ALL floors and ceilings"; break;
				default: shorttext = "Visual grid DISABLED"; break;
			}

			string text = shorttext;
			string key = Actions.Action.GetShortcutKeyDesc(General.Actions.Current.ShortcutKey);
			if(!string.IsNullOrEmpty(key)) text += $" Press '{key}' to cycle mode";
			General.ToastManager.ShowToast("togglevisualgrid", ToastType.INFO, "Changed Visual mode grid", text, shorttext);

			UpdateViewMenu();
			RedrawDisplay();
		}

		[BeginAction("toggleminimap")]
		internal void ToggleVisualMinimap()
		{
			General.Settings.VisualMinimapMode = VisualMinimap.Next(General.Settings.VisualMinimapMode);
			string shorttext;
			switch(General.Settings.VisualMinimapMode)
			{
				case VisualMinimapMode.NORTHUP: shorttext = "Visual mode minimap NORTH UP"; break;
				case VisualMinimapMode.FOLLOW: shorttext = "Visual mode minimap FOLLOWS the camera"; break;
				default: shorttext = "Visual mode minimap DISABLED"; break;
			}
			ShowMinimapToast("toggleminimap", "Changed Visual mode minimap", shorttext);
		}

		[BeginAction("cycleminimaprange")]
		internal void CycleVisualMinimapRange()
		{
			General.Settings.VisualMinimapRange = VisualMinimap.NextRange(General.Settings.VisualMinimapRange);
			ShowMinimapToast("cycleminimaprange", "Changed Visual mode minimap range", "Visual mode minimap range " + General.Settings.VisualMinimapRange);
		}

		private void ShowMinimapToast(string action, string title, string shorttext)
		{
			string text = shorttext;
			string key = Actions.Action.GetShortcutKeyDesc(General.Actions.Current.ShortcutKey);
			if(!string.IsNullOrEmpty(key)) text += $" Press '{key}' to cycle";
			General.ToastManager.ShowToast(action, ToastType.INFO, title, text, shorttext);

			UpdateViewMenu();
			RedrawDisplay();
		}
		
		//mxd
		[BeginAction("toggleclassicrendering")]
		internal void ToggleClassicRendering()
		{
			General.Settings.ClassicRendering = !General.Settings.ClassicRendering;

			itemtoggleclassicrendering.Checked = General.Settings.ClassicRendering;
			buttontoggleclassicrendering.Checked = General.Settings.ClassicRendering;

			General.MainWindow.DisplayStatus(StatusType.Action, "Classic rendering is " + (General.Settings.ClassicRendering ? "ENABLED" : "DISABLED"));
			General.MainWindow.RedrawDisplay();
			General.MainWindow.UpdateGZDoomPanel();
		}

		[BeginAction("gztoggleeventlines")]
		internal void ToggleEventLines() //Hotkey updated to cycle between the three modes for the Event Lines
		{
			// The cycle goes: None --> Highlight --> Selection --> None etc.
			string shorttext;
			switch (General.Settings.GZShowEventLines)
			{
				case EventLinesRenderMode.NONE:
					General.Settings.GZShowEventLines = EventLinesRenderMode.HIGHLIGHT;
					shorttext = "Event lines show on HIGHLIGHT";
					break;
				case EventLinesRenderMode.HIGHLIGHT:
					General.Settings.GZShowEventLines = EventLinesRenderMode.SELECTION;
					shorttext = "Event lines show on SELECTION";
					break;
				default: 
					General.Settings.GZShowEventLines = EventLinesRenderMode.NONE;
					shorttext = "Event lines DISABLED";
					break;
			}
			
			string text = shorttext;
			string key = Actions.Action.GetShortcutKeyDesc(General.Actions.Current.ShortcutKey);
			if (!string.IsNullOrEmpty(key))
				text += $" Press '{key}' to cycle mode"; //Tweaked as its a cycle rather than a toggle now
			General.ToastManager.ShowToast("gztoggleeventlines", ToastType.INFO, "Changed event line visibility", text, shorttext);

			General.MainWindow.UpdateViewMenu(); //Needed to get the view menu to update the tick mark properly
			if (General.Map != null && General.Editing.Mode != null)
			{
				General.Editing.Mode.UpdateSelectionInfo();
			}
			General.MainWindow.RedrawDisplay();
			General.MainWindow.UpdateGZDoomPanel();
		}

		[BeginAction("gztogglevisualvertices")]
		internal void ToggleVisualVertices()
		{
			General.Settings.GZShowVisualVertices = !General.Settings.GZShowVisualVertices;

			itemtogglevisualverts.Checked = General.Settings.GZShowVisualVertices;
			buttontogglevisualvertices.Checked = General.Settings.GZShowVisualVertices;

			General.MainWindow.DisplayStatus(StatusType.Action, "Visual vertices are " + (General.Settings.GZShowVisualVertices ? "ENABLED" : "DISABLED"));
			General.MainWindow.RedrawDisplay();
			General.MainWindow.UpdateGZDoomPanel();
		}

		#endregion

		#region ================== Mode Menu

		// This sets up the modes menu
		private void UpdateModeMenu()
		{
			menumode.Visible = (General.Map != null);
		}
		
		#endregion

		#region ================== Help Menu
		
		// This sets up the help menu
		private void UpdateHelpMenu()
		{
			itemhelpeditmode.Visible = (General.Map != null); //mxd
			itemhelpeditmode.Enabled = (General.Map != null && General.Editing.Mode != null);
		}

		//mxd. Check updates clicked
		private void itemhelpcheckupdates_Click(object sender, EventArgs e)
		{
            UpdateChecker.PerformCheck(true);
		}

		//mxd. Github issues clicked
		private void itemhelpissues_Click(object sender, EventArgs e)
		{
			General.OpenWebsite("https://github.com/jewalky/GZDoom-Builder-Bugfix/issues");
		}
		
		// About clicked
		private void itemhelpabout_Click(object sender, EventArgs e)
		{
			// Show about dialog
			using(AboutForm aboutform = new AboutForm())
			{
				aboutform.ShowDialog(this);
			}
		}

		// Reference Manual clicked
		private void itemhelprefmanual_Click(object sender, EventArgs e)
		{
			General.ShowHelp("introduction.html");
		}

		// About this Editing Mode
		private void itemhelpeditmode_Click(object sender, EventArgs e)
		{
			if((General.Map != null) && (General.Editing.Mode != null))
				General.Editing.Mode.OnHelp();
		}

		//mxd
		private void itemShortcutReference_Click(object sender, EventArgs e) 
		{
			const string columnLabels = "<tr><td width=\"240px;\"><strong>Action</strong></td><td width=\"120px;\"><div align=\"center\"><strong>Shortcut</strong></div></td><td width=\"120px;\"><div align=\"center\"><strong>Modifiers</strong></div></td><td><strong>Description</strong></td></tr>";
			const string categoryPadding = "<tr><td colspan=\"4\"></td></tr>";
			const string categoryStart = "<tr><td colspan=\"4\" bgcolor=\"#333333\"><strong style=\"color:#FFFFFF\">";
			const string categoryEnd = "</strong><div style=\"text-align:right; float:right\"><a style=\"color:#FFFFFF\" href=\"#top\">[to top]</a></div></td></tr>";
			const string fileName = "GZDB Actions Reference.html";

			Actions.Action[] actions = General.Actions.GetAllActions();
			Dictionary<string, List<Actions.Action>> sortedActions = new Dictionary<string, List<Actions.Action>>(StringComparer.Ordinal);

			foreach(Actions.Action action in actions) 
			{
				if(!sortedActions.ContainsKey(action.Category))
					sortedActions.Add(action.Category, new List<Actions.Action>());
				sortedActions[action.Category].Add(action);
			}

			System.Text.StringBuilder html = new System.Text.StringBuilder();

			//head
			html.AppendLine("<!DOCTYPE html PUBLIC \"-//W3C//DTD XHTML 1.0 Transitional//EN\" \"http://www.w3.org/TR/xhtml1/DTD/xhtml1-transitional.dtd\">" + Environment.NewLine +
								"<html xmlns=\"http://www.w3.org/1999/xhtml\">" + Environment.NewLine +
								"<head><meta http-equiv=\"Content-Type\" content=\"text/html; charset=utf-8\" /><title>GZDoom Builder Actions Reference</title></head>" + Environment.NewLine +
								"<body bgcolor=\"#666666\">" + Environment.NewLine +
									"<div style=\"padding-left:60px; padding-right:60px; padding-top:20px; padding-bottom:20px;\">" + Environment.NewLine);

			//table header
			html.AppendLine("<table bgcolor=\"#FFFFFF\" width=\"100%\" border=\"0\" cellspacing=\"6\" cellpadding=\"6\" style=\"font-family: 'Trebuchet MS',georgia,Verdana,Sans-serif;\">" + Environment.NewLine +
							"<tr><td colspan=\"4\" bgcolor=\"#333333\"><span style=\"font-size: 24px\"><a name=\"top\" id=\"top\"></a><strong style=\"color:#FFFFFF\">GZDoom Builder Actions Reference</strong></span></td></tr>");

			//categories navigator
			List<string> catnames = new List<string>(sortedActions.Count);
			int counter = 0;
			int numActions = 0;
			foreach(KeyValuePair<string, List<Actions.Action>> category in sortedActions) 
			{
				catnames.Add("<a href=\"#cat" + (counter++) + "\">" + General.Actions.Categories[category.Key] + "</a>");
				numActions += category.Value.Count;
			}

			html.AppendLine("<tr><td colspan=\"4\"><strong>Total number of actions:</strong> " + numActions + "<br/><strong>Jump to:</strong> ");
			html.AppendLine(string.Join(" | ", catnames.ToArray()));
			html.AppendLine("</td></tr>" + Environment.NewLine);

			//add descriptions
			counter = 0;
			foreach(KeyValuePair<string, List<Actions.Action>> category in sortedActions) 
			{
				//add category title
				html.AppendLine(categoryPadding);
				html.AppendLine(categoryStart + "<a name=\"cat" + counter + "\" id=\"cat" + counter + "\"></a>" + General.Actions.Categories[category.Key] + categoryEnd);
				html.AppendLine(columnLabels);
				counter++;

				Dictionary<string, Actions.Action> actionsByTitle = new Dictionary<string, Actions.Action>(StringComparer.Ordinal);
				List<string> actionTitles = new List<string>();

				foreach(Actions.Action action in category.Value) 
				{
					actionsByTitle.Add(action.Title, action);
					actionTitles.Add(action.Title);
				}

				actionTitles.Sort();

				foreach(string title in actionTitles) 
				{
					Actions.Action a = actionsByTitle[title];
					List<string> modifiers = new List<string>();

					html.AppendLine("<tr>");
					html.AppendLine("<td>" + title + "</td>");
					html.AppendLine("<td><div align=\"center\">" + a.ShortcutKeysDesc + "</div></td>");

					if(a.DisregardControl) modifiers.Add("Ctrl");
					if(a.DisregardAlt) modifiers.Add("Alt");
					if(a.DisregardShift) modifiers.Add("Shift");

					html.AppendLine("<td><div align=\"center\">" + string.Join(", ", modifiers.ToArray()) + "</div></td>");
					html.AppendLine("<td>" + a.Description + "</td>");
					html.AppendLine("</tr>");
				}
			}

			//add bottom
			html.AppendLine("</table></div></body></html>");

			//write
			string path;
			try 
			{
				path = Path.Combine(General.AppPath, fileName);
				using(StreamWriter writer = File.CreateText(path)) 
				{
					writer.Write(html.ToString());
				}
			} 
			catch(Exception) 
			{
				//Configurtions path SHOULD be accessible and not read-only, right?
				path = Path.Combine(General.SettingsPath, fileName);
				using(StreamWriter writer = File.CreateText(path)) 
				{
					writer.Write(html.ToString());
				}
			}

			//open file
			DisplayStatus(StatusType.Info, "Shortcut reference saved to \"" + path + "\"");
			Process.Start(path);
		}

		//mxd
		private void itemopenconfigfolder_Click(object sender, EventArgs e)
		{
			if(Directory.Exists(General.SettingsPath)) Process.Start(General.SettingsPath);
			else General.ShowErrorMessage("Huh? Where did Settings folder go?.." + Environment.NewLine
				+ "I swear it was here: \"" + General.SettingsPath + "\"!", MessageBoxButtons.OK); // I don't think this will ever happen
		}
		
		#endregion

		#region ================== Prefabs Menu

		// This sets up the prefabs menu
		private void UpdatePrefabsMenu()
		{
			menuprefabs.Visible = (General.Map != null); //mxd
			
			// Enable/disable items
			itemcreateprefab.Enabled = (General.Map != null) && (General.Editing.Mode != null) && General.Editing.Mode.Attributes.AllowCopyPaste;
			iteminsertprefabfile.Enabled = (General.Map != null) && (General.Editing.Mode != null) && General.Editing.Mode.Attributes.AllowCopyPaste;
			iteminsertpreviousprefab.Enabled = (General.Map != null) && (General.Editing.Mode != null) && General.Map.CopyPaste.IsPreviousPrefabAvailable && General.Editing.Mode.Attributes.AllowCopyPaste;
			iteminsertrecentprefab.Enabled = iteminsertprefabfile.Enabled;
			
			// Toolbar icons
			buttoninsertprefabfile.Enabled = iteminsertprefabfile.Enabled;
			buttoninsertpreviousprefab.Enabled = iteminsertpreviousprefab.Enabled;
		}
		
		#endregion
		
		#region ================== Tools Menu

		private void menutools_DropDownOpening(object sender, EventArgs e)
		{
			MirrorDropDownItems(buttontest, itemtestoptions);
			if(General.Map == null) itemtestoptions.Visible = false;
			itemeditmaterial.Enabled = EditMaterialAvailable();
		}

		private static bool EditMaterialAvailable()
		{
			return General.Map != null && General.Editing.Mode is VisualModes.VisualMode;
		}

		// This sets up the tools menu
		private void UpdateToolsMenu()
		{
			//mxd. Enable/disable items
			bool enabled = (General.Map != null);
			itemreloadresources.Visible = enabled;
			seperatortoolsconfig.Visible = enabled;
			itemsavescreenshot.Visible = enabled;
			itemsaveeditareascreenshot.Visible = enabled;
			separatortoolsscreenshots.Visible = enabled;
			itemtestmap.Visible = enabled;
			itembakelightmaps.Visible = (enabled && General.Map.Config.LightmapBaking);
			itemgeneratedtextures.Visible = enabled;
			itemnewcompositetexture.Visible = enabled;
			string lightbake = enabled ? General.Map.LightmapBakeUnavailable(LightmapBakePurpose.Textures) : null;
			itembakelighttextures.Visible = enabled;
			itembakelighttextures.Enabled = enabled && lightbake == null;
			itembakelighttextures.ToolTipText = lightbake;
			itemrestorebakedtextures.Visible = enabled;
			itemrestorebakedtextures.Enabled = enabled && General.Map.Config.LightTextureBaking;

			bool supported = (enabled && !string.IsNullOrEmpty(General.Map.Config.DecorateGames));
			itemReloadGldefs.Visible = supported;
			itemReloadModedef.Visible = supported;
			itemeditmaterial.Visible = supported;
			itemtestmap.ToolTipText = (supported ? Launcher.MATERIAL_EDITS_TOOLTIP : null);
		}
		
		[BeginAction("managegeneratedtextures")]
		internal void ShowGeneratedTextures()
		{
			if(General.Map == null) return;
			using(GeneratedTexturesForm form = new GeneratedTexturesForm())
			{
				if(form.ShowDialog(this) == DialogResult.OK && form.EditDefinition != null)
				{
					try { new CompositeTextureForm(CompositeTexture.Parse(form.EditDefinition), form.EditDefinition).Show(this); }
					catch(Exception ex) when(ex is FormatException || ex is InvalidDataException || ex is InvalidOperationException)
					{
						MessageBox.Show(this, ex.Message, "Edit Composite", MessageBoxButtons.OK, MessageBoxIcon.Warning);
					}
				}
			}
		}

		[BeginAction("bakelighttextures")]
		internal void ShowBakeLightTextures()
		{
			if(General.Map == null) return;
			string unavailable = General.Map.LightmapBakeUnavailable(LightmapBakePurpose.Textures);
			if(unavailable != null)
			{
				DisplayStatus(StatusType.Warning, unavailable);
				return;
			}
			using(BakeLightTexturesForm form = new BakeLightTexturesForm())
				if(form.ShowDialog(this) == DialogResult.OK) DisplayStatus(StatusType.Info, form.Result);
		}

		[BeginAction("restorebakedtextures")]
		internal void RestoreBakedTextures()
		{
			if(General.Map == null) return;
			if(!General.Map.Config.LightTextureBaking)
			{
				DisplayStatus(StatusType.Warning, General.Map.LightmapBakeUnavailable(LightmapBakePurpose.Textures));
				return;
			}
			GeneratedPack pack;
			try { pack = AlignedFlatBaker.OpenMapPack(); }
			catch(Exception e) when(e is IOException || e is UnauthorizedAccessException) { pack = null; }
			if(pack == null || !pack.Manifest.Entries.Any(e => e.Light != null))
			{
				DisplayStatus(StatusType.Warning, "The map's generated pack has no light-baked textures.");
				return;
			}

			HashSet<int> sectors, lines;
			GeneratedManifest manifest = pack.Manifest;
			int extended = LightTextureBakeSession.Selection(General.Map.Map, LightBakeMapRules.FromMap(General.Map),
				n => { GeneratedEntry e = manifest.Find(n); return e != null && e.Light != null; }, out sectors, out lines);
			LightBakeScope scope = LightTextureBakeSession.Scope(new LightTextureBakeOptions { SelectionOnly = sectors.Count + lines.Count > 0 }, sectors, lines);
			General.Map.UndoRedo.CreateUndo("Restore baked textures");
			LightBakeRestoreResult result = LightBakeRestore.Restore(General.Map.Map, pack.Manifest, AlignedFlatBaker.OpenMapUser, General.Map.Config.SkyFlatName, scope);
			if(result.Planes + result.Sidedefs == 0) General.Map.UndoRedo.WithdrawUndo();
			else
			{
				General.Map.Data.UpdateUsedTextures();
				General.Map.Map.Update();
				General.Map.IsChanged = true;
				RedrawDisplay();
				RefreshInfo();
			}

			string message = "Restored " + result.Planes + " plane(s) and " + result.Sidedefs + " sidedef(s)"
				+ (result.Sectors > 0 ? ", put back the light level of " + result.Sectors + " sector(s)" : "")
				+ (extended > 0 ? ". " + LightTextureBakeSession.SelectionExtended(extended).TrimEnd('.') : "");
			if(result.Unmatched.Count == 0)
			{
				DisplayStatus(StatusType.Info, message + ".");
				return;
			}
			foreach(string surface in result.Unmatched) General.WriteLogLine("Restore Baked Textures: no record for " + surface);
			DisplayStatus(StatusType.Warning, message + "; " + result.Unmatched.Count + " surface(s) have no record for this map and were left as they are.");
			MessageBox.Show(this, message + ". These surfaces show a light-baked texture this map has no record of, so their base is unknown:" + Environment.NewLine
				+ string.Join(Environment.NewLine, result.Unmatched.Take(20)) + (result.Unmatched.Count > 20 ? Environment.NewLine + "... and " + (result.Unmatched.Count - 20) + " more" : ""),
				"Restore Baked Textures", MessageBoxButtons.OK, MessageBoxIcon.Warning);
		}

		[BeginAction("newcompositetexture")]
		internal void NewCompositeTexture()
		{
			if(General.Map != null) ShowNewComposite(new CompositeTexture(), "TEX");
		}

		internal void ShowNewComposite(CompositeTexture model, string source)
		{
			string path = AlignedFlatBaker.PackPath;
			model.Name = GeneratedPack.NamePrefix(source) + "_01";
			if(!string.IsNullOrEmpty(path))
			{
				GeneratedPack pack = GeneratedPack.Open(path);
				var data = General.Map.Data;
				var taken = data.LoadedLumpNames(pack.Path);
				model.Name = pack.AllocateName(source, null, n => taken.Contains(n) || data.GetTextureExists(n) || data.GetFlatExists(n)) ?? "";
			}
			new CompositeTextureForm(model).Show(this);
		}

		// Errors and Warnings
		[BeginAction("showerrors")]
		internal void ShowErrors()
		{
			ErrorsForm errform = new ErrorsForm();
			errform.ShowDialog(this);
			errform.Dispose();
			//mxd
			UpdateWarningsCount(false);
		}
		
		// Game Configuration action
		[BeginAction("configuration")]
		internal void ShowConfiguration()
		{
			// Show configuration dialog
			ShowConfigurationPage(-1);
		}

		// This shows the configuration on a specific page
		internal void ShowConfigurationPage(int pageindex)
		{
			// Show configuration dialog
			ConfigForm cfgform;
			using(UITiming.Request(nameof(ConfigForm)))
				cfgform = new ConfigForm();
			if(pageindex > -1) cfgform.ShowTab(pageindex);
			if(cfgform.ShowDialog(this) == DialogResult.OK)
			{
				// Update stuff
				SetupInterface();
				UpdateInterface();
				General.Editing.UpdateCurrentEditModes();
				General.Plugins.ProgramReconfigure();

				// Save program configuration
				General.SaveSettings();

				// Reload resources if a map is open
				if ((General.Map != null) && cfgform.ReloadResources) General.Actions.InvokeAction("builder_reloadresources");
				
				// Redraw display
				RedrawDisplay();
			}

			// Done
			cfgform.Dispose();
		}

		[BeginAction("exportsettings")]
		internal void ExportSettings()
		{
			RunSettingsExport(this);
		}

		// Preferences runs this with itself as the owner, so its dialogs stay on top of it
		internal void RunSettingsExport(IWin32Window owner)
		{
			if(General.NoSettings) return;

			// So the file holds what is live now
			General.FlushSettings();

			List<SettingsGroup> groups;
			using(SettingsTransferForm form = new SettingsTransferForm(General.Settings.Config))
			{
				if(form.ShowDialog(owner) != DialogResult.OK) return;
				groups = form.SelectedGroups;
			}

			string path = NativeFileDialogs.Save(dialog =>
			{
				dialog.Title = "Export Settings";
				dialog.Filter = "Ultimate Doom Builder settings (*." + SettingsTransfer.FILE_EXTENSION + ")|*." + SettingsTransfer.FILE_EXTENSION + "|All files (*.*)|*.*";
				dialog.DefaultExt = SettingsTransfer.FILE_EXTENSION;
				dialog.AddExtension = true;
				dialog.OverwritePrompt = true;
				dialog.FileName = "UDBuilder-settings." + SettingsTransfer.FILE_EXTENSION;
			}, owner);
			if(path == null) return;

			try
			{
				Configuration export = SettingsTransfer.BuildExport(General.Settings.Config, groups, General.VersionLabel,
					SettingsTransfer.LocalPlatform, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), General.AppPath);
				SettingsTransfer.WriteFile(export, path);
				General.WriteLogLine("Settings exported to \"" + path + "\"");
				DisplayStatus(StatusType.Info, "Settings exported to \"" + path + "\".");
			}
			catch(Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)
			{
				General.ShowErrorMessage("Could not export the settings to \"" + path + "\":\n" + e.Message, MessageBoxButtons.OK);
			}
		}

		[BeginAction("importsettings")]
		internal void ImportSettings()
		{
			if(RunSettingsImport(this)) General.Exit(true);
		}

		// True when the user chose to close the editor now so the import applies
		internal bool RunSettingsImport(IWin32Window owner)
		{
			if(General.NoSettings) return false;

			string path = NativeFileDialogs.Open(dialog =>
			{
				dialog.Title = "Import Settings";
				dialog.Filter = "Settings files (*." + SettingsTransfer.FILE_EXTENSION + ";*.cfg)|*." + SettingsTransfer.FILE_EXTENSION + ";*.cfg|All files (*.*)|*.*";
			}, owner);
			if(path == null) return false;

			Configuration source = new Configuration(true);
			try
			{
				if(!source.LoadConfiguration(path, true))
				{
					General.ShowErrorMessage("Error in \"" + path + "\" near line " + source.ErrorLine + ": " + source.ErrorDescription, MessageBoxButtons.OK);
					return false;
				}
			}
			catch(Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				General.ShowErrorMessage("Could not read \"" + path + "\":\n" + e.Message, MessageBoxButtons.OK);
				return false;
			}

			SettingsFileInfo info = SettingsTransfer.ReadHeader(source);
			string error = SettingsTransfer.CheckImportable(info);
			if(error == null && SettingsTransfer.EnumerateUnits(source).Count == 0) error = "\"" + path + "\" holds no settings to import.";
			if(error != null)
			{
				General.ShowWarningMessage(error, MessageBoxButtons.OK);
				return false;
			}

			List<string> units;
			using(SettingsTransferForm form = new SettingsTransferForm(source, info))
			{
				if(form.ShowDialog(owner) != DialogResult.OK) return false;
				units = form.SelectedUnits;
			}

			Configuration pending = SettingsTransfer.BuildPending(source, new HashSet<string>(units), info, SettingsTransfer.LocalPlatform, General.AppPath);
			List<SettingsPathEntry> missing = SettingsTransfer.FindMissingPaths(pending, SettingsTransfer.PathExists);
			if(missing.Count > 0)
			{
				using(SettingsPathRemapForm form = new SettingsPathRemapForm(missing, info.HomePath))
				{
					if(form.ShowDialog(owner) != DialogResult.OK) return false;
					form.Apply(pending);
				}
			}

			string pendingfile = Path.Combine(General.SettingsPath, SettingsTransfer.PENDING_FILE);
			try
			{
				SettingsTransfer.WriteFile(pending, pendingfile);
			}
			catch(Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				General.ShowErrorMessage("Could not save the import to \"" + pendingfile + "\":\n" + e.Message, MessageBoxButtons.OK);
				return false;
			}
			General.WriteLogLine("Settings import from \"" + path + "\" queued for the next startup");

			DialogResult answer = MessageBox.Show(owner, "The settings will be applied the next time Ultimate Doom Builder starts. "
				+ "Settings you change before then are overwritten by the import where they overlap.\n\nClose Ultimate Doom Builder now?",
				"Import Settings", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
			return answer == DialogResult.Yes;
		}

		// Preferences action
		[BeginAction("preferences")]
		internal void ShowPreferences()
		{
			// Remember the old autostave state, so that we can enable/disable it
			bool oldautosavestate = General.Settings.Autosave;

			// Show preferences dialog
			PreferencesForm prefform;
			using(UITiming.Request(nameof(PreferencesForm)))
				prefform = new PreferencesForm();
			if(prefform.ShowDialog(this) == DialogResult.OK)
			{
				// Update stuff
				SetupInterface();
				UpdateInterface();
				ApplyShortcutKeys();
				General.Colors.CreateCorrectionTable();
				General.Plugins.ProgramReconfigure();
				// The strip's placement and opacity, then ring edits, reach the gadgets that are up
				UpdateQuickMenu();
				visualgadgets.OnSettingsChanged();

				// Save program configuration
				General.SaveSettings();
				
				// Map opened?
				if(General.Map != null)
				{
					// Reload resources!
					if(General.Map.ScriptEditor != null) General.Map.ScriptEditor.Editor.RefreshSettings();
					General.Map.Graphics.SetupSettings();
					General.Map.UpdateConfiguration();
					if(prefform.ReloadResources) General.Actions.InvokeAction("builder_reloadresources");

					// Autosave stats was changed, so we have to enable or disable it
					if(oldautosavestate != General.Settings.Autosave)
					{
						if (General.Settings.Autosave)
							General.AutoSaver.InitializeTimer();
						else
							General.AutoSaver.StopTimer();
					}
				}
				
				// Redraw display
				RedrawDisplay();
			}

			// Done
			bool exitafterimport = prefform.ExitAfterImport;
			prefform.Dispose();
			if(exitafterimport) General.Exit(true);
		}

		//mxd
		internal void SaveScreenshot(bool activeControlOnly) 
		{
			//pick a valid folder
			string folder = General.Settings.ScreenshotsPath;
			if(!Directory.Exists(folder)) 
			{
				if(folder != General.DefaultScreenshotsPath
					&& General.ShowErrorMessage("Screenshots save path \"" + folder
					+ "\" does not exist!\nPress OK to save to the default folder (\"" 
					+ General.DefaultScreenshotsPath
					+ "\").\nPress Cancel to abort.", MessageBoxButtons.OKCancel) == DialogResult.Cancel) return;


				folder = General.DefaultScreenshotsPath;
				if (!Directory.Exists(folder))
				{
					try
					{
						Directory.CreateDirectory(folder);
					}
					catch(Exception e)
					{
						General.ShowErrorMessage($"Could not create folder \"{folder}\":\n{e}", MessageBoxButtons.OK);
						return;
					}
				}
			}

			// Create name and bounds
			string name;
			Rectangle bounds;
			bool displayextrainfo = false;
			string mapname = (General.Map != null ? Path.GetFileNameWithoutExtension(General.Map.FileTitle) : General.ThisAssembly.GetName().Name);

			if(activeControlOnly)
			{
				if(Form.ActiveForm != null && Form.ActiveForm != this)
				{
					name = mapname + " (" + Form.ActiveForm.Text + ") at ";
					bounds = (Form.ActiveForm.WindowState == FormWindowState.Maximized ? 
						Screen.GetWorkingArea(Form.ActiveForm) : 
						Form.ActiveForm.Bounds);
				}
				else
				{
					name = mapname + " (edit area) at ";
					bounds = this.display.Bounds;
					bounds.Offset(this.PointToScreen(new Point()));
					displayextrainfo = true;
				}
			} 
			else
			{
				name = mapname + " at ";
				bounds = (this.WindowState == FormWindowState.Maximized ? Screen.GetWorkingArea(this) : this.Bounds);
			}

			Point cursorLocation = Point.Empty;
			//dont want to render the cursor in VisualMode
			if(General.Editing.Mode == null || !(General.Editing.Mode is VisualMode))
				cursorLocation = Cursor.Position - new Size(bounds.Location);

			//create path
			string date = DateTime.Now.ToString("yyyy.MM.dd HH-mm-ss.fff");
			string revision = (General.DebugBuild ? "DEVBUILD" : General.VersionLabel);
			string path = Path.Combine(folder, name + date + " [" + revision + "].jpg");

			//save image
			using(Bitmap bitmap = new Bitmap(bounds.Width, bounds.Height)) 
			{
				using(Graphics g = Graphics.FromImage(bitmap)) 
				{
					g.CopyFromScreen(new Point(bounds.Left, bounds.Top), Point.Empty, bounds.Size);

					//draw the cursor
					if(!cursorLocation.IsEmpty) g.DrawImage(Resources.Cursor, cursorLocation);

					//gather some info
					string info;
					if(displayextrainfo && General.Editing.Mode != null) 
					{
						info = General.Map.FileTitle + " | " + General.Map.Options.CurrentName + " | ";

						//get map coordinates
						if(General.Editing.Mode is ClassicMode) 
						{
							Vector2D pos = ((ClassicMode) General.Editing.Mode).MouseMapPos;

							//mouse inside the view?
							if(pos.IsFinite()) 
							{
								info += "X:" + Math.Round(pos.x) + " Y:" + Math.Round(pos.y);
							} 
							else 
							{
								info += "X:" + Math.Round(General.Map.Renderer2D.TranslateX) + " Y:" + Math.Round(General.Map.Renderer2D.TranslateY);
							}
						} 
						else 
						{ //should be visual mode
							info += "X:" + Math.Round(General.Map.VisualCamera.Position.x) + " Y:" + Math.Round(General.Map.VisualCamera.Position.y) + " Z:" + Math.Round(General.Map.VisualCamera.Position.z);
						}

						//add the revision number
						info += " | " + revision;
					} 
					else 
					{
						//just use the revision number
						info = revision;
					}

					//draw info
					Font font = new Font("Tahoma", 10);
					SizeF rect = g.MeasureString(info, font);
					float px = bounds.Width - rect.Width - 4;
					float py = 4;

					g.FillRectangle(Brushes.Black, px, py, rect.Width, rect.Height + 3);
					using(SolidBrush brush = new SolidBrush(Color.White))
					{
						g.DrawString(info, font, brush, px + 2, py + 2);
					}
				}

				try 
				{
					ImageCodecInfo jpegCodec = null;
					ImageCodecInfo[] codecs = ImageCodecInfo.GetImageDecoders();
					foreach(ImageCodecInfo codec in codecs) 
					{
						if(codec.FormatID == ImageFormat.Jpeg.Guid) 
						{
							jpegCodec = codec;
							break;
						}
					}

					EncoderParameter qualityParam = new EncoderParameter(Encoder.Quality, 90L);
					EncoderParameters encoderParams = new EncoderParameters(1);
					encoderParams.Param[0] = qualityParam;

					bitmap.Save(path, jpegCodec, encoderParams);
					DisplayStatus(StatusType.Info, "Screenshot saved to \"" + path + "\"");
				} 
				catch(ExternalException e) 
				{
					DisplayStatus(StatusType.Warning, "Failed to save screenshot...");
					General.ErrorLogger.Add(ErrorType.Error, "Failed to save screenshot: " + e.Message);
				}
			}
		}
		
		#endregion

		#region ================== Models and Lights mode (mxd)

		private void ChangeModelRenderingMode(object sender, EventArgs e)
		{
			General.Settings.GZDrawModelsMode = (ModelRenderMode)((ToolStripMenuItem)sender).Tag;

			switch(General.Settings.GZDrawModelsMode) 
			{
				case ModelRenderMode.NONE:
					General.MainWindow.DisplayStatus(StatusType.Action, "Models rendering mode: NONE");
					break;

				case ModelRenderMode.SELECTION:
					General.MainWindow.DisplayStatus(StatusType.Action, "Models rendering mode: SELECTION ONLY");
					break;

				case ModelRenderMode.ACTIVE_THINGS_FILTER:
					General.MainWindow.DisplayStatus(StatusType.Action, "Models rendering mode: ACTIVE THINGS FILTER ONLY");
					break;

				case ModelRenderMode.ALL:
					General.MainWindow.DisplayStatus(StatusType.Action, "Models rendering mode: ALL");
					break;
			}

			UpdateViewMenu();
			UpdateGZDoomPanel();
			RedrawDisplay();
		}

		private void ChangeLightRenderingMode(object sender, EventArgs e) 
		{
			General.Settings.GZDrawLightsMode = (LightRenderMode)((ToolStripMenuItem)sender).Tag;

			switch(General.Settings.GZDrawLightsMode) 
			{
				case LightRenderMode.NONE:
					General.MainWindow.DisplayStatus(StatusType.Action, "Dynamic lights rendering mode: NONE");
					break;

				case LightRenderMode.ALL:
					General.MainWindow.DisplayStatus(StatusType.Action, "Models rendering mode: ALL");
					break;

				case LightRenderMode.ALL_ANIMATED:
					General.MainWindow.DisplayStatus(StatusType.Action, "Models rendering mode: ANIMATED");
					break;
			}

			UpdateViewMenu();
			UpdateGZDoomPanel();
			RedrawDisplay();
		}

		private void ChangeVisualGridMode(object sender, EventArgs e)
		{
			General.Settings.VisualGridMode = (VisualGridMode)Convert.ToInt32(((ToolStripMenuItem)sender).Tag);
			UpdateViewMenu();
			RedrawDisplay();
		}

		private void ChangeVisualMinimapMode(object sender, EventArgs e)
		{
			General.Settings.VisualMinimapMode = (VisualMinimapMode)Convert.ToInt32(((ToolStripMenuItem)sender).Tag);
			UpdateViewMenu();
			RedrawDisplay();
		}

		private void ChangeVisualMinimapRange(object sender, EventArgs e)
		{
			General.Settings.VisualMinimapRange = Convert.ToInt32(((ToolStripMenuItem)sender).Tag);
			UpdateViewMenu();
			RedrawDisplay();
		}

		//New handler for the View menu to update the Event Lines variable
		private void ChangeEventLinesMode(object sender, EventArgs e)
		{
			ToolStripMenuItem item = (ToolStripMenuItem)sender;
			General.Settings.GZShowEventLines = (EventLinesRenderMode)Convert.ToInt32(item.Tag);
			UpdateViewMenu();
			if (General.Map != null && General.Editing.Mode != null)
			{
				General.Editing.Mode.UpdateSelectionInfo();
			}
			UpdateGZDoomPanel();
			RedrawDisplay();
		}

		#endregion

		#region ================== Info Panels

		// This toggles the panel expanded / collapsed
		[BeginAction("toggleinfopanel")]
		internal void ToggleInfoPanel()
		{
			if(IsInfoPanelExpanded)
			{
				panelinfo.Height = buttontoggleinfo.Height + buttontoggleinfo.Top;
				buttontoggleinfo.Image = Resources.InfoPanelExpand; //mxd
				if(linedefinfo.Visible) linedefinfo.Hide();
				if(vertexinfo.Visible) vertexinfo.Hide();
				if(sectorinfo.Visible) sectorinfo.Hide();
				if(thinginfo.Visible) thinginfo.Hide();
				modename.Visible = false;
#if DEBUG
				console.Visible = false; //mxd
#endif
				statistics.Visible = false; //mxd
				labelcollapsedinfo.Visible = true;
				itemtoggleinfo.Checked = false;
			}
			else
			{
				panelinfo.Height = heightpanel1.Height;
				buttontoggleinfo.Image = Resources.InfoPanelCollapse; //mxd
				labelcollapsedinfo.Visible = false;
				itemtoggleinfo.Checked = true;
				if(lastinfoobject is Vertex) ShowVertexInfo((Vertex)lastinfoobject);
				else if(lastinfoobject is Linedef) ShowLinedefInfo((Linedef)lastinfoobject);
				else if(lastinfoobject is Sector) ShowSectorInfo((Sector)lastinfoobject);
				else if(lastinfoobject is Thing) ShowThingInfo((Thing)lastinfoobject);
				else HideInfo();
			}

			dockerspanel.Height = dockersspace.Height; //mxd
			FocusDisplay();
		}

		// Mouse released on info panel toggle button
		private void buttontoggleinfo_MouseUp(object sender, MouseEventArgs e)
		{
			dockerspanel.Height = dockersspace.Height; //mxd
			FocusDisplay();
		}
		
		// This displays the current mode name
		internal void DisplayModeName(string name)
		{
			if(lastinfoobject == null) 
			{
				labelcollapsedinfo.Text = name;
				labelcollapsedinfo.Refresh();
			}
			modename.Text = name;
			modename.Refresh();
		}
		
		// This hides all info panels
		public void HideInfo()
		{
			// Hide them all
			// [ZZ]
			panelinfo.SuspendLayout();
			bool showModeName = ((General.Map != null) && IsInfoPanelExpanded); //mxd
			lastinfoobject = null;
			if(linedefinfo.Visible) linedefinfo.Hide();
			if(vertexinfo.Visible) vertexinfo.Hide();
			if(sectorinfo.Visible) sectorinfo.Hide();
			if(thinginfo.Visible) thinginfo.Hide();
			labelcollapsedinfo.Text = modename.Text;
			labelcollapsedinfo.Refresh();
#if DEBUG
			console.Visible = true;
#else
			modename.Visible = showModeName;
#endif
			modename.Refresh();
			statistics.Visible = showModeName; //mxd

			//mxd. Let the plugins know
			General.Plugins.OnHighlightLost();
			// [ZZ]
			panelinfo.ResumeLayout();
			PaintInfoPanelNow();
		}
		
		// Mono services one paint per message-loop pass, after expired timers, so with the processor
		// rendering a frame per tick the panel would otherwise repaint one control per frame.
		// Only controls that changed, moved or were re-shown repaint; the rest still show the right content.
		private void PaintInfoPanelNow()
		{
			if(Environment.OSVersion.Platform != PlatformID.Unix) return;
			if(processor.Enabled) infopainter.Paint(panelinfo);
			else infopainter.Reset();
		}

		// This refreshes info
		public void RefreshInfo()
		{
			if(lastinfoobject is Vertex) ShowVertexInfo((Vertex)lastinfoobject);
			else if(lastinfoobject is Linedef) ShowLinedefInfo((Linedef)lastinfoobject);
			else if(lastinfoobject is Sector) ShowSectorInfo((Sector)lastinfoobject);
			else if(lastinfoobject is Thing) ShowThingInfo((Thing)lastinfoobject);

			//mxd. Let the plugins know
			// [ZZ]
			panelinfo.SuspendLayout();
			General.Plugins.OnHighlightRefreshed(lastinfoobject);
			panelinfo.ResumeLayout();
			PaintInfoPanelNow();
		}

		//mxd
		public void ShowHints(string hintsText) 
		{
			if(!string.IsNullOrEmpty(hintsText)) 
			{
				hintsPanel.SetHints(hintsText);
			} 
			else 
			{
				ClearHints();
			}
		}

		private void SetModifierHintsOverlay(int mask)
		{
			if(General.Hints != null) General.Hints.SetModifierOverlay(mask);
		}

		private void UpdateModifierHintsPoll()
		{
			modifierhintspoll.Enabled = (modifierhints.HeldMask != 0);
		}

		// Checked when the delay runs out, never when clearing
		private bool CanShowModifierHints()
		{
			return General.Settings.HintsModifierOverlay && (General.Map != null) && (General.Editing.Mode != null)
				&& ((ActiveControl == null) || (ActiveControl == display)) && (ActiveDockerTabName == "Help")
				&& windowactive && CanFocus;
		}

		//mxd
		public void ClearHints() 
		{
			hintsPanel.ClearHints();
		}

		//mxd
		internal void AddHintsDocker() 
		{
			if(!dockerspanel.Contains(hintsDocker)) dockerspanel.Add(hintsDocker, false);
		}

		//mxd
		internal void RemoveHintsDocker() 
		{
			dockerspanel.Remove(hintsDocker);
		}

		//mxd. Show linedef info
		public void ShowLinedefInfo(Linedef l) 
		{
			ShowLinedefInfo(l, null);
		}
		
		//mxd. Show linedef info and highlight given sidedef
		public void ShowLinedefInfo(Linedef l, Sidedef highlightside)
		{
			// A sidedef removed in the edit dialog has a null Line by the time Visual Mode refreshes its info
			if(l == null || l.IsDisposed)
			{
				HideInfo();
				return;
			}

			// [ZZ]
			panelinfo.SuspendLayout();
			lastinfoobject = l;
			modename.Visible = false;
#if DEBUG
			console.Visible = console.AlwaysOnTop; //mxd
#endif
			statistics.Visible = false; //mxd
			if(vertexinfo.Visible) vertexinfo.Hide();
			if(sectorinfo.Visible) sectorinfo.Hide();
			if(thinginfo.Visible) thinginfo.Hide();
			if(IsInfoPanelExpanded) linedefinfo.ShowInfo(l, highlightside);

			// Show info on collapsed label
			if(General.Map.Config.LinedefActions.ContainsKey(l.Action)) 
			{
				LinedefActionInfo act = General.Map.Config.LinedefActions[l.Action];
				labelcollapsedinfo.Text = act.ToString();
			} 
			else if(l.Action == 0)
			{
				labelcollapsedinfo.Text = l.Action + " - None";
			}
			else
			{
				labelcollapsedinfo.Text = l.Action + " - Unknown";
			}
			labelcollapsedinfo.Refresh();

			//mxd. let the plugins know
			General.Plugins.OnHighlightLinedef(l);
			// [ZZ]
			panelinfo.ResumeLayout();
			PaintInfoPanelNow();
		}

		// Show vertex info
		public void ShowVertexInfo(Vertex v) 
		{
			if(v.IsDisposed) 
			{
				HideInfo();
				return;
			}
			
			// [ZZ]
			panelinfo.SuspendLayout();
			lastinfoobject = v;
			modename.Visible = false;
#if DEBUG
			console.Visible = console.AlwaysOnTop; //mxd
#endif
			statistics.Visible = false; //mxd
			if(linedefinfo.Visible) linedefinfo.Hide();
			if(sectorinfo.Visible) sectorinfo.Hide();
			if(thinginfo.Visible) thinginfo.Hide();
			if(IsInfoPanelExpanded) vertexinfo.ShowInfo(v);

			// Show info on collapsed label
			labelcollapsedinfo.Text = v.Position.x.ToString("0.##") + ", " + v.Position.y.ToString("0.##");
			labelcollapsedinfo.Refresh();

			//mxd. let the plugins know
			General.Plugins.OnHighlightVertex(v);
			// [ZZ]
			panelinfo.ResumeLayout();
			PaintInfoPanelNow();
		}

		//mxd. Show sector info
		public void ShowSectorInfo(Sector s) 
		{
			ShowSectorInfo(s, false, false);
		}

		// Show sector info
		public void ShowSectorInfo(Sector s, bool highlightceiling, bool highlightfloor) 
		{
			if(s.IsDisposed) 
			{
				HideInfo();
				return;
			}

			// [ZZ]
			panelinfo.SuspendLayout();
			lastinfoobject = s;
			modename.Visible = false;
#if DEBUG
			console.Visible = console.AlwaysOnTop; //mxd
#endif
			statistics.Visible = false; //mxd
			if(linedefinfo.Visible) linedefinfo.Hide();
			if(vertexinfo.Visible) vertexinfo.Hide();
			if(thinginfo.Visible) thinginfo.Hide();
			if(IsInfoPanelExpanded) sectorinfo.ShowInfo(s, highlightceiling, highlightfloor); //mxd

			// Show info on collapsed label
			if(General.Map.Config.SectorEffects.ContainsKey(s.Effect))
				labelcollapsedinfo.Text = General.Map.Config.SectorEffects[s.Effect].ToString();
			else if(s.Effect == 0)
				labelcollapsedinfo.Text = s.Effect + " - Normal";
			else
				labelcollapsedinfo.Text = s.Effect + " - Unknown";

			labelcollapsedinfo.Refresh();

			//mxd. let the plugins know
			General.Plugins.OnHighlightSector(s);
			// [ZZ]
			panelinfo.ResumeLayout();
			PaintInfoPanelNow();
		}

		// Show thing info
		public void ShowThingInfo(Thing t)
		{
			if(t.IsDisposed)
			{
				HideInfo();
				return;
			}

			// [ZZ]
			panelinfo.SuspendLayout();
			lastinfoobject = t;
			modename.Visible = false;
#if DEBUG
			console.Visible = console.AlwaysOnTop; //mxd
#endif
			statistics.Visible = false; //mxd
			if(linedefinfo.Visible) linedefinfo.Hide();
			if(vertexinfo.Visible) vertexinfo.Hide();
			if(sectorinfo.Visible) sectorinfo.Hide();
			if(IsInfoPanelExpanded) thinginfo.ShowInfo(t);

			// Show info on collapsed label
			ThingTypeInfo ti = General.Map.Data.GetThingInfo(t.Type);
			labelcollapsedinfo.Text = t.Type + " - " + ti.Title;
			labelcollapsedinfo.Refresh();

			//mxd. let the plugins know
			General.Plugins.OnHighlightThing(t);
			// [ZZ]
			panelinfo.ResumeLayout();
			PaintInfoPanelNow();
		}

		#endregion

		#region ================== Dialogs

		public DialogResult ShowPopupDialog(Form form)
		{
			if(form == null) throw new ArgumentNullException("form");
			using(SuspendProcessing())
			{
				BreakExclusiveMouseInput();
				bool lostfocus = false;
				EventHandler ondeactivate = (sender, e) => { if(form.DialogResult == DialogResult.None) lostfocus = true; };
				form.Deactivate += ondeactivate;
				// ReleaseAllKeys forgets the opening key, so if it is still held at close its auto-repeats would reopen the popup
				Keys watchkey = form.KeyPreview ? General.Actions.CurrentTriggerKey() : Keys.None;
				// A popup opened from another popup's pick: the first one's opening key may still be held
				if(form.KeyPreview && watchkey == Keys.None) watchkey = popupheldkey;
				popupwatchkey = watchkey;
				popupwatchreleased = false;
				KeyEventHandler onkeydown = (sender, e) => { if(e.KeyCode == watchkey) popupwatchreleased = false; };
				KeyEventHandler onkeyup = (sender, e) => { if(e.KeyCode == watchkey) popupwatchreleased = true; };
				form.KeyDown += onkeydown;
				form.KeyUp += onkeyup;
				// Only a popup aimed at the pointed surface hands it back; one opened from a menu keeps the crosshair
				bool pointerpicking = General.Editing.Mode is VisualMode visualmode && visualmode.PointerPicking;
				try
				{
					ReleaseAllKeys();
					return form.ShowDialog(this);
				}
				finally
				{
					form.Deactivate -= ondeactivate;
					form.KeyDown -= onkeydown;
					form.KeyUp -= onkeyup;
					popupheldkey = (watchkey != Keys.None && !popupwatchreleased && !lostfocus) ? watchkey : Keys.None;
					popupwatchkey = Keys.None;
					ResumeExclusiveMouseInput();
					// The window manager may not hand focus back after a borderless popup; don't steal it from another app
					if(!lostfocus)
					{
						Activate();
						FocusDisplay();
						// The popup's MouseLeave cleared the pointed surface; bring it back so the next action doesn't hit the crosshair
						if(pointerpicking && VisualCursorFree) RestoreDisplayPointer();
					}
				}
			}
		}

		// This browses for a texture
		// Returns the new texture name or the same texture name when cancelled
		public string BrowseTexture(IWin32Window owner, string initialvalue)
		{
			IDisposable suspend = SuspendProcessing();
			try
			{
				#if MONO_WINFORMS
				//Mono's Winforms treat dialogs a little differently
				//  they don't implicitly take focus from the parent window
				//  and keyboard input from focus window isn't reset when the dialog takes focus
				BreakExclusiveMouseInput();
				ReleaseAllKeys();
				#endif
				string tex = TextureBrowserForm.Browse(owner, initialvalue, false);//mxd
				#if MONO_WINFORMS
				ResumeExclusiveMouseInput();
				#endif
				return tex;
			}
			finally { suspend.Dispose(); }
		}

		// This browses for a flat
		// Returns the new flat name or the same flat name when cancelled
		public string BrowseFlat(IWin32Window owner, string initialvalue)
		{
			IDisposable suspend = SuspendProcessing();
			try
			{
				#if MONO_WINFORMS
				//Mono's Winforms treat dialogs a little differently
				//  they don't implicitly take focus from the parent window
				//  and keyboard input from focus window isn't reset when the dialog takes focus
				BreakExclusiveMouseInput();
				ReleaseAllKeys();
				#endif
				string tex = TextureBrowserForm.Browse(owner, initialvalue, true); //mxd. was FlatBrowserForm
				#if MONO_WINFORMS
				ResumeExclusiveMouseInput();
				#endif
				return tex;
			}
			finally { suspend.Dispose(); }
		}
		
		// This browses the lindef types
		// Returns the new action or the same action when cancelled
		public int BrowseLinedefActions(IWin32Window owner, int initialvalue)
		{
			return ActionBrowserForm.BrowseAction(owner, initialvalue, false);
		}
		
		//mxd. This browses the lindef types
		// Returns the new action or the same action when cancelled
		public int BrowseLinedefActions(IWin32Window owner, int initialvalue, bool addanyaction)
		{
			return ActionBrowserForm.BrowseAction(owner, initialvalue, addanyaction);
		}

		// This browses sector effects
		// Returns the new effect or the same effect when cancelled
		public int BrowseSectorEffect(IWin32Window owner, int initialvalue)
		{
			return EffectBrowserForm.BrowseEffect(owner, initialvalue, false);
		}

		//mxd. This browses sector effects
		// Returns the new effect or the same effect when cancelled
		public int BrowseSectorEffect(IWin32Window owner, int initialvalue, bool addanyeffect)
		{
			return EffectBrowserForm.BrowseEffect(owner, initialvalue, addanyeffect);
		}

		// This browses thing types
		// Returns the new thing type or the same thing type when cancelled
		public int BrowseThingType(IWin32Window owner, int initialvalue)
		{
			return ThingBrowserForm.BrowseThing(owner, initialvalue);
		}

		// This browses thing types; false when cancelled. Also for callers in mouse look
		public bool TryBrowseThingType(IWin32Window owner, int initialvalue, out int type)
		{
			IDisposable suspend = SuspendProcessing();
			BreakExclusiveMouseInput();
			try
			{
				ReleaseAllKeys();
				return ThingBrowserForm.TryBrowseThing(owner, initialvalue, out type);
			}
			finally
			{
				ResumeExclusiveMouseInput();
				suspend.Dispose();
			}
		}

		//mxd
		public DialogResult ShowEditVertices(ICollection<Vertex> vertices) 
		{
			return ShowEditVertices(vertices, true);
		}

		//mxd. This shows the dialog to edit vertices
		public DialogResult ShowEditVertices(ICollection<Vertex> vertices, bool allowPositionChange)
		{
			// Show sector edit dialog
			VertexEditForm f = new VertexEditForm();
			DialogResult result;
			IDisposable suspend = SuspendProcessing();
			try
			{
				#if NO_WIN32
				BreakExclusiveMouseInput();
				f.Closed += (object sender, EventArgs e) => {
					ResumeExclusiveMouseInput();
					suspend.Dispose();
				};
				#endif
				f.Setup(vertices, allowPositionChange);
				#if !NO_WIN32
				suspend.Dispose();
				#endif
				f.OnValuesChanged += EditForm_OnValuesChanged;
				editformopen = true; //mxd
				result = f.ShowDialog(this);
				editformopen = false; //mxd
				f.Dispose();
			}
			finally
			{
				suspend.Dispose();
			}

			return result;
		}
		
		// This shows the dialog to edit lines
		public DialogResult ShowEditLinedefs(ICollection<Linedef> lines)
		{
			return ShowEditLinedefs(lines, false, false);
		}
		
		// This shows the dialog to edit lines
		public DialogResult ShowEditLinedefs(ICollection<Linedef> lines, bool selectfront, bool selectback)
		{
			DialogResult result;
			
			// Show line edit dialog
			if(General.Map.UDMF) //mxd
			{
				LinedefEditFormUDMF f;
				using(UITiming.Request(nameof(LinedefEditFormUDMF)))
					f = new LinedefEditFormUDMF(selectfront, selectback);
				IDisposable suspend = SuspendProcessing();
				try
				{
					#if NO_WIN32
					BreakExclusiveMouseInput();
					f.Closed += (object sender, EventArgs e) => {
						ResumeExclusiveMouseInput();
						suspend.Dispose();
					};
					#endif
					f.Setup(lines, selectfront, selectback);
					#if !NO_WIN32
					suspend.Dispose();
					#endif
					f.OnValuesChanged += EditForm_OnValuesChanged;
					editformopen = true; //mxd
					result = f.ShowDialog(this);
					editformopen = false; //mxd
					f.Dispose();
				}
				finally
				{
					suspend.Dispose();
				}
			}
			else
			{
				LinedefEditForm f;
				using(UITiming.Request(nameof(LinedefEditForm)))
					f = new LinedefEditForm();
				IDisposable suspend = SuspendProcessing();
				try
				{
					#if NO_WIN32
					BreakExclusiveMouseInput();
					f.Closed += (object sender, EventArgs e) => {
						ResumeExclusiveMouseInput();
						suspend.Dispose();
					};
					#endif
					f.Setup(lines);
					#if !NO_WIN32
					suspend.Dispose();
					#endif
					f.OnValuesChanged += EditForm_OnValuesChanged;
					editformopen = true; //mxd
					result = f.ShowDialog(this);
					editformopen = false; //mxd
					f.Dispose();
				}
				finally
				{
					suspend.Dispose();
				}
			}

			return result;
		}

		// This shows the dialog to edit sectors
		public DialogResult ShowEditSectors(ICollection<Sector> sectors)
		{
			DialogResult result;

			// Show sector edit dialog
			if(General.Map.UDMF) //mxd
			{ 
				SectorEditFormUDMF f;
				using(UITiming.Request(nameof(SectorEditFormUDMF)))
					f = new SectorEditFormUDMF();
				IDisposable suspend = SuspendProcessing();
				try
				{
					#if NO_WIN32
					BreakExclusiveMouseInput();
					f.Closed += (object sender, EventArgs e) => {
						ResumeExclusiveMouseInput();
						suspend.Dispose();
					};
					#endif
					f.Setup(sectors);
					#if !NO_WIN32
					suspend.Dispose();
					#endif
					f.OnValuesChanged += EditForm_OnValuesChanged;
					editformopen = true; //mxd
					result = f.ShowDialog(this);
					editformopen = false; //mxd
					f.Dispose();
				}
				finally
				{
					suspend.Dispose();
				}
			}
			else
			{
				SectorEditForm f;
				using(UITiming.Request(nameof(SectorEditForm)))
					f = new SectorEditForm();
				IDisposable suspend = SuspendProcessing();
				try
				{
					#if NO_WIN32
					BreakExclusiveMouseInput();
					f.Closed += (object sender, EventArgs e) => {
						ResumeExclusiveMouseInput();
						suspend.Dispose();
					};
					#endif
					f.Setup(sectors);
					#if !NO_WIN32
					suspend.Dispose();
					#endif
					f.OnValuesChanged += EditForm_OnValuesChanged;
					editformopen = true; //mxd
					result = f.ShowDialog(this);
					editformopen = false; //mxd
					f.Dispose();
				}
				finally
				{
					suspend.Dispose();
				}
			}

			return result;
		}

		// This shows the dialog to edit things
		public DialogResult ShowEditThings(ICollection<Thing> things) 
		{
			DialogResult result;

			// Show thing edit dialog
			if(General.Map.UDMF) 
			{
				ThingEditFormUDMF f;
				using(UITiming.Request(nameof(ThingEditFormUDMF)))
					f = new ThingEditFormUDMF();
				IDisposable suspend = SuspendProcessing();
				try
				{
					#if NO_WIN32
					BreakExclusiveMouseInput();
					f.Closed += (object sender, EventArgs e) => {
						ResumeExclusiveMouseInput();
						suspend.Dispose();
					};
					#endif
					f.Setup(things);
					#if !NO_WIN32
					suspend.Dispose();
					#endif
					f.OnValuesChanged += EditForm_OnValuesChanged;
					editformopen = true; //mxd
					result = f.ShowDialog(this);
					editformopen = false; //mxd
					f.Dispose();
				}
				finally
				{
					suspend.Dispose();
				}
			} 
			else 
			{
				ThingEditForm f;
				using(UITiming.Request(nameof(ThingEditForm)))
					f = new ThingEditForm();
				IDisposable suspend = SuspendProcessing();
				try
				{
					#if NO_WIN32
					BreakExclusiveMouseInput();
					f.Closed += (object sender, EventArgs e) => {
						ResumeExclusiveMouseInput();
						suspend.Dispose();
					};
					#endif
					f.Setup(things);
					#if !NO_WIN32
					suspend.Dispose();
					#endif
					f.OnValuesChanged += EditForm_OnValuesChanged;
					editformopen = true; //mxd
					result = f.ShowDialog(this);
					editformopen = false; //mxd
					f.Dispose();
				}
				finally
				{
					suspend.Dispose();
				}
			}

			return result;
		}

		//mxd
		private void EditForm_OnValuesChanged(object sender, EventArgs e) 
		{
			if(OnEditFormValuesChanged != null) 
			{
				OnEditFormValuesChanged(sender, e);
			} 
			else 
			{
				//If current mode doesn't handle this event, let's at least update the map and redraw display.
				General.Map.Map.Update();
				RedrawDisplay();
			}
		}

        #endregion

        #region ================== Threadsafe updates

        UIActionQueue queuedActions = new UIActionQueue();

        internal void ProcessQueuedUIActions()
        {
            // The log only: ErrorLogger.Add takes a lock, and its warnings update may be the action that failed
            queuedActions.Process(e => General.WriteLogLine("Queued UI action failed: " + e));
        }

        public void RunOnUIThread(System.Action action)
        {
            if (!InvokeRequired)
            {
                action();
            }
            else
            {
                queuedActions.Add(action, () => General.InvokeUIActions(this));
            }
        }

        // Blocks until the UI thread has run work. The caller must hold no lock the UI thread takes
        internal T RunOnUIThreadAndWait<T>(Func<T> work)
        {
            return InvokeRequired ? (T)Invoke(work) : work();
        }

        public void UpdateStatus()
        {
            RunOnUIThread(() =>
            {
                DisplayStatus(status);
            });
        }

        public void ImageDataLoaded(string imagename)
        {
            RunOnUIThread(() =>
            {
                if ((General.Map != null) && (General.Map.Data != null))
                {
                    ImageData img = General.Map.Data.GetFlatImage(imagename);
                    ImageDataLoaded(img);
                }
            });
        }

        public void SpriteDataLoaded(string spritename)
        {
            RunOnUIThread(() =>
            {
                if ((General.Map != null) && (General.Map.Data != null))
                {
                    ImageData img = General.Map.Data.GetSpriteImage(spritename);
                    if (img != null && img.UsedInMap && !img.IsDisposed)
                    {
                        DelayedRedraw();
                    }
                }
            });
        }

        #endregion

        #region ================== Message Pump

        // This handles messages
        protected override void WndProc(ref Message m)
		{
			// Notify message?
			switch(m.Msg)
			{
                case General.WM_UIACTION:
                    ProcessQueuedUIActions();
                    break;

                case General.WM_SYSCOMMAND:
					// We don't want to open a menu when ALT is pressed
					if(m.WParam.ToInt32() != General.SC_KEYMENU)
					{
						base.WndProc(ref m);
					}
					break;

				case General.WM_MOUSEHWHEEL:
                    int delta = unchecked((short)(m.WParam.ToInt64() >> 16));
                    OnMouseHWheel(delta);
					m.Result = new IntPtr(delta);
					break;

				default:
					// Let the base handle the message
					base.WndProc(ref m);
					break;
			}
		}

		//mxd. Warnings panel
		internal void UpdateWarningsCount(bool blink)
		{
            RunOnUIThread(() =>
            {
                // Read it here: a worker's queued update can run after a newer one from this thread
                int count = General.ErrorLogger.ErrorsCount;

                // Update icon, start annoying blinking if necessary
                if (count > 0)
                {
                    if (blink && !blinkTimer.Enabled) blinkTimer.Start();
                    warnsLabel.Image = Resources.Warning;
                }
                else
                {
                    blinkTimer.Stop();
                    warnsLabel.Image = Resources.WarningOff;
                    warnsLabel.BackColor = SystemColors.Control;
                }

                // Update errors count
                warnsLabel.Text = count.ToString();
            });
		}

		//mxd. Bliks warnings indicator
		private void Blink() 
		{
			warnsLabel.BackColor = (warnsLabel.BackColor == Color.Red ? SystemColors.Control : Color.Red);
		}

		//mxd
		private void warnsLabel_Click(object sender, EventArgs e) 
		{
			ShowErrors();
		}

		//mxd
		private void blinkTimer_Elapsed(object sender, System.Timers.ElapsedEventArgs e) 
		{
			if(!blinkTimer.Enabled) return;
			try 
			{
                RunOnUIThread(() =>
                {
                    Blink();
                });
			} catch(ObjectDisposedException) { } //la-la-la. We don't care.
		}
		
		#endregion
		
		#region ================== Processing
		
		// This is called from the background thread when images are loaded
		// but only when first loaded or when dimensions were changed
		internal void ImageDataLoaded(ImageData img)
		{
			// Image is used in the map?
			if ((img != null) && img.UsedInMap && !img.IsDisposed && General.Map.Map.IsSafeToAccess)
			{
				// Go for all setors
				bool updated = false;
				long imgshorthash = General.Map.Data.GetShortLongFlatName(img.LongName); //mxd. Part of long name support shennanigans

				foreach(Sector s in General.Map.Map.Sectors)
				{
					// Update floor buffer if needed
					if(s.LongFloorTexture == img.LongName || s.LongFloorTexture == imgshorthash)
					{
						s.UpdateFloorSurface();
						updated = true;
					}
					
					// Update ceiling buffer if needed
					if(s.LongCeilTexture == img.LongName || s.LongCeilTexture == imgshorthash)
					{
						s.UpdateCeilingSurface();
						updated = true;
					}
				}
				
				// If we made updates, redraw the screen
				if(updated) DelayedRedraw();
			}
		}

		public void EnableProcessing()
		{
			processinggate.Enable();
		}

		public void DisableProcessing()
		{
			processinggate.Disable();
		}

		public IDisposable SuspendProcessing()
		{
			return processinggate.Suspend();
		}

		internal void StopProcessing()
		{
			processinggate.Reset();
		}

		private void ApplyProcessing(bool turnedon)
		{
			processor.Enabled = processinggate.Running;
			if(turnedon)
			{
				lastupdatetime = Clock.CurrentTime;
				lastupdatetimeprecise = Clock.CurrentTimePrecise;
			}
		}

		// The current processor tick's deltatime in fractional ms: whole-ms steps make 7 ms frames move 6 or 7 ms worth
		internal double ProcessDelta { get { return processdelta; } }

		//mxd
		internal void ResetClock()
		{
			// Let the autosaver know that the clock is about to be reset
			General.AutoSaver.BeforeClockReset();

			Clock.Reset();
			lastupdatetime = 0;
			lastupdatetimeprecise = 0;
			
			// Let the mode know...
			if(General.Editing.Mode != null)
				General.Editing.Mode.OnClockReset();
		}
		
		// Visual mode on Mono runs its ticks from the pump's idle pass; the timer stays as the fallback
		private void StartFrameChain()
		{
			if(Environment.OSVersion.Platform != PlatformID.Unix || !General.Settings.VisualFrameChain) return;
			if(Environment.GetEnvironmentVariable("UDB_FRAME_CHAIN") == "0") return;
			Func<int> paints = FrameChain.MonoPaintCounter(Handle);
			if(paints == null)
			{
				General.WriteLogLine("Visual mode frame chain unavailable: Mono's paint queue not found, using the processor timer");
				return;
			}
			framechain = new FrameChain(FrameChainWanted, paints, PostChainedFrame, () => Clock.CurrentTime, System.Threading.Thread.Sleep, RunChainedFrame);
			framechain.MinFrameMs = General.Settings.VisualMinFrameTime;
			Application.Idle += FrameChainIdle;
		}

		internal void SetMinFrameTime(int ms)
		{
			if(framechain != null) framechain.MinFrameMs = ms;
		}

		private void FrameChainIdle(object sender, EventArgs e)
		{
			FrameTiming.NoteChainIdle(framechain.OnIdle(), windowactive);
		}

		private bool FrameChainWanted()
		{
			return processor.Enabled && windowactive && General.Map != null && General.Editing.Mode is VisualMode;
		}

		private bool PostChainedFrame(System.Action frame)
		{
			if(IsDisposed || Disposing || !IsHandleCreated) return false;
			BeginInvoke(frame);
			return true;
		}

		private void RunChainedFrame()
		{
#if DEBUG
			// Mono drops an exception escaping a BeginInvoke callback without a trace
			try
			{
				ProcessorTick(true);
			}
			catch(Exception ex)
			{
				General.WriteLogLine("Exception in a chained frame: " + ex);
				if(Debugger.IsAttached) Debugger.Break();
			}
#else
			try
			{
				ProcessorTick(true);
			}
			catch(Exception ex)
			{
				Application.OnThreadException(ex);
			}
#endif
		}

		// Processor event
		private void processor_Tick(object sender, EventArgs e)
		{
			if(framechain != null && !framechain.TimerShouldTick(FrameChainWanted())) return;
			ProcessorTick(false);
		}

		private void ProcessorTick(bool chained)
		{
			double curtimeprecise = Clock.CurrentTimePrecise;
			long curtime = (long)curtimeprecise;
			long deltatime = curtime - lastupdatetime;
			lastupdatetime = curtime;
			processdelta = curtimeprecise - lastupdatetimeprecise;
			lastupdatetimeprecise = curtimeprecise;
			
			if((General.Map != null) && (General.Editing.Mode != null))
			{
				PointerStallPing();
				FrameTiming.TickBegin(General.Editing.Mode.GetType().Name);
				if(chained) FrameTiming.NoteChained();
				try
				{
					// In exclusive mouse mode?
					if(mouseinput != null)
					{
						Vector2D deltamouse = mouseinput.Process();
						General.Plugins.OnEditMouseInput(deltamouse);
						General.Editing.Mode.OnMouseInput(deltamouse);
					}
					FrameTiming.Lap(FrameBucket.Input);

					// Process signal
					General.Editing.Mode.OnProcess(deltatime);
				}
				finally { FrameTiming.TickEnd(); }
			}
		}

		#endregion

		#region ================== Dockers
		
		// This adds a docker
		public void AddDocker(Docker d)
		{
			if(dockerspanel.Contains(d)) return; //mxd
			
			// Make sure the full name is set with the plugin name as prefix
			Plugin plugin = General.Plugins.FindPluginByAssembly(Assembly.GetCallingAssembly());
			d.MakeFullName(plugin.Name.ToLowerInvariant());

			dockerspanel.Add(d, false);
		}

		//mxd. This also adds a docker
		public void AddDocker(Docker d, bool notify)
		{
			if(dockerspanel.Contains(d)) return; //mxd

			// Make sure the full name is set with the plugin name as prefix
			Plugin plugin = General.Plugins.FindPluginByAssembly(Assembly.GetCallingAssembly());
			d.MakeFullName(plugin.Name.ToLowerInvariant());
			
			dockerspanel.Add(d, notify);
		}
		
		// This removes a docker
		public bool RemoveDocker(Docker d)
		{
			if(!dockerspanel.Contains(d)) return true; //mxd. Already removed/never added
			
			// Make sure the full name is set with the plugin name as prefix
			//Plugin plugin = General.Plugins.FindPluginByAssembly(Assembly.GetCallingAssembly());
			//d.MakeFullName(plugin.Name.ToLowerInvariant());
			
			// We must release all keys because the focus may be stolen when
			// this was the selected docker (the previous docker is automatically selected)
			ReleaseAllKeys();
			
			return dockerspanel.Remove(d);
		}
		
		// This selects a docker
		public bool SelectDocker(Docker d)
		{
			if(!dockerspanel.Contains(d)) return false; //mxd
			
			// Make sure the full name is set with the plugin name as prefix
			Plugin plugin = General.Plugins.FindPluginByAssembly(Assembly.GetCallingAssembly());
			d.MakeFullName(plugin.Name.ToLowerInvariant());
			
			// We must release all keys because the focus will be stolen
			ReleaseAllKeys();
			
			return dockerspanel.SelectDocker(d);
		}
		
		// This selects the previous selected docker
		public void SelectPreviousDocker()
		{
			// We must release all keys because the focus will be stolen
			ReleaseAllKeys();
			
			dockerspanel.SelectPrevious();
		}
		
		// Mouse enters dockers window
		private void dockerspanel_MouseContainerEnter(object sender, EventArgs e)
		{
			if(General.Settings.CollapseDockers)
				dockerscollapser.Start();
			
			dockerspanel.Expand();
		}
		
		// Automatic collapsing
		private void dockerscollapser_Tick(object sender, EventArgs e)
		{
			if(General.Settings.CollapseDockers)
			{
				if(!dockerspanel.IsFocused)
				{
					Point p = this.PointToClient(Cursor.Position);
					Rectangle r = new Rectangle(dockerspanel.Location, dockerspanel.Size);
					if(!r.IntersectsWith(new Rectangle(p, Size.Empty)))
					{
						dockerspanel.Collapse();
						dockerscollapser.Stop();
					}
				}
			}
			else
			{
				dockerscollapser.Stop();
			}
		}
		
		// User resizes the docker
		private void dockerspanel_UserResize(object sender, EventArgs e)
		{
			General.Settings.DockersWidth = dockerspanel.Width;

			if(!General.Settings.CollapseDockers)
			{
				dockersspace.Width = dockerspanel.Width;
				dockerspanel.Left = dockersspace.Left;
			}
		}

#if MONO_WINFORMS
		// The collapsed strip got its real width after a pre-handle collapse, so widen the reserved space too
		private void dockerspanel_CollapsedWidthChanged(object sender, EventArgs e)
		{
			if(!General.Settings.CollapseDockers || General.Settings.DockersPosition == 2) return;
			int w = dockerspanel.GetCollapsedWidth();
			if(General.Settings.DockersWidth < w) General.Settings.DockersWidth = w;
			dockersspace.Width = w;
		}
#endif

		#endregion

		#region ================== Updater (mxd)

		private delegate void UpdateAvailableCallback(int remoterev, string changelog);
        internal void UpdateAvailable(int remoterev, string changelog)
        {
            RunOnUIThread(() => {
                // Show the window
                UpdateForm form = new UpdateForm(remoterev, changelog);
                form.FormClosing += delegate
                {
                    // Update ignored revision number
                    General.Settings.IgnoredRemoteRevision = (form.IgnoreThisUpdate ? remoterev : 0);
                };
                form.Show(this);
            });
		}

		internal void ForkUpdateAvailable(ForkRelease release, string notes)
		{
			RunOnUIThread(() => {
				UpdateForm form = new UpdateForm(release.Tag, release.PageUrl, notes);
				form.FormClosing += delegate
				{
					General.Settings.IgnoredForkRelease = (form.IgnoreThisUpdate ? release.Tag : "");
				};
				form.Show(this);
			});
		}

		#endregion

		#region ================== Graphics (mxd)

		public SizeF MeasureString(string text, Font font)
		{
			SizeF length;

			// Be thread safe
			lock(graphics)
			{
				length = graphics.MeasureString(text, font);
			}

			return length;
		}

		public SizeF MeasureString(string text, Font font, int width, StringFormat format)
		{
			SizeF length;

			// Be thread safe
			lock (graphics)
			{

				length = graphics.MeasureString(text, font, width, format);
			}

			return length;
		}

		#endregion
	}
}
