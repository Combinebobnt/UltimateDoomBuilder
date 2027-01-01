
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
using System.Globalization;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.BuilderModes.Interface;
using CodeImp.DoomBuilder.BuilderModes.IO;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Plugins;
using CodeImp.DoomBuilder.Portals;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	internal class ToastMessages
	{
		public static readonly string VISUALSLOPING = "visualsloping";
		public static readonly string CHANGEMAPELEMENTINDEX = "changemapelementindex";
		public static readonly string TERRAINSCULPT = "terrainsculpt";
	}

	public class BuilderPlug : Plug
	{
		internal static Dictionary<string, double> ModeSwitchPhaseMs = null;

		internal static long SwitchStart()
		{
			return ModeSwitchPhaseMs == null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
		}

		internal static void SwitchPhase(string key, ref long start)
		{
			if(ModeSwitchPhaseMs == null) return;
			long now = SwitchStart();
			double previous;
			ModeSwitchPhaseMs.TryGetValue(key, out previous);
			ModeSwitchPhaseMs[key] = previous + (now - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
			start = now;
		}

		#region ================== API Declarations

		[DllImport("user32.dll")]
		private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

		// Width a details-view ListView can give its columns without a horizontal scrollbar.
		// Mono has no user32 and its ListView keeps the vertical scrollbar inside ClientRectangle.
		internal static int ListViewColumnSpace(ListView list)
		{
			bool excluded = Environment.OSVersion.Platform != PlatformID.Unix && (GetWindowLong(list.Handle, GWL_STYLE) & WS_VSCROLL) != 0;
			return list.ClientRectangle.Width - (excluded ? 0 : SystemInformation.VerticalScrollBarWidth);
		}

		#endregion
		
		#region ================== Constants

		internal const int WS_HSCROLL = 0x100000;
		internal const int WS_VSCROLL = 0x200000;
		internal const int GWL_STYLE = -16;
		
		#endregion

		#region ================== Structs (mxd)

		public struct MakeDoorSettings
		{
			public readonly string DoorTexture;
			public readonly string TrackTexture;
			public readonly string CeilingTexture;
			public readonly bool ResetOffsets;
			public readonly bool ApplyActionSpecials;
			public readonly bool ApplyTag;

			public MakeDoorSettings(string doortexture, string tracktexture, string ceilingtexture, bool resetoffsets, bool applyactionspecials, bool applytag)
			{
				DoorTexture = doortexture;
				TrackTexture = tracktexture;
				CeilingTexture = ceilingtexture;
				ResetOffsets = resetoffsets;
				ApplyActionSpecials = applyactionspecials;
				ApplyTag = applytag;
			}
		}

		#endregion

		#region ================== Variables

		// Static instance
		private static BuilderPlug me;
		
		// Main objects
		private MenusForm menusform;
		private FindReplaceForm findreplaceform;
		private ErrorCheckForm errorcheckform;
		private PreferencesForm preferencesform;
		
		// Dockers
		private UndoRedoPanel undoredopanel;
		private Docker undoredodocker;
		private ClipboardHistoryPanel clipboardhistorypanel;
		private Docker clipboardhistorydocker;
		private TextureHistoryPanel texturehistorypanel;
		private Docker texturehistorydocker;
		private TextureHistoryPanel texturestrippanel;
		private QuickMenuSection texturestripsection;
		private PortalsPanel portalspanel;
		private Docker portalsdocker;
		private SectorDrawingOptionsPanel drawingOverridesPanel; //mxd
		private Docker drawingOverridesDocker; //mxd
		
		// Settings
		private int showvisualthings;			// 0 = none, 1 = sprite only, 2 = sprite caged
		private bool usegravity;
		private int changeheightbysidedef;		// 0 = nothing, 1 = change ceiling, 2 = change floor
		private bool editnewthing;
		private bool editnewsector;
		private bool additiveselect;
		private bool additivepaintselect;
		private bool autoclearselection;
		private bool visualmodeclearselection;
		private string copiedtexture;
		private string copiedflat;
		private Point copiedoffsets;
		private VertexProperties copiedvertexprops;
		private SectorProperties copiedsectorprops;
		private SidedefProperties copiedsidedefprops;
		private LinedefProperties copiedlinedefprops;
		private ThingProperties copiedthingprops;
		private bool viewselectionnumbers;
		private bool viewselectioneffects; //mxd
		private float stitchrange;
		private float highlightrange;
		private float highlightthingsrange;
		private float splitlinedefsrange;
		private float mouseselectionthreshold;
		private bool autodragonpaste;
		private bool autoAlignTextureOffsetsOnCreate;//mxd
		private bool dontMoveGeometryOutsideMapBoundary;//mxd
		private bool autoDrawOnEdit; //mxd
		private bool marqueSelectTouching; //mxd. Select elements partially/fully inside of marque selection?
		private bool syncSelection; //mxd. Sync selection between Visual and Classic modes.
		private bool lockSectorTextureOffsetsWhileDragging; //mxd
		private bool lock3DFloorSectorTextureOffsetsWhileDragging;
		private bool syncthingedit; //mxd
		private bool alphabasedtexturehighlighting; //mxd
		private bool showlightradii; //mxd
		private bool showsoundradii; //mxd
		private SculptSettings sculptsettings = new SculptSettings();
		private int scaletexturesonslopes; // 0 = base scale of 1, 1 = use current scale as base, 2 = don't scale
		private int eventlinelabelvisibility; // 0 = never show, 1 = forward only, 2 = reverse only, 3 = forward + reverse
		private int eventlinelabelstyle; // 0 = Action only, 1 = Action + short arguments, 2 = action + full arguments
		private int maxeventlines; // Controls maximum number of event lines rendered in the Selection mode
		private bool eventlinedistinctcolors;
		private bool useoppositesmartpivothandle;
		private bool selectchangedafterundoredo;
		private bool selectadjacentvisualvertexslopehandles;
		private bool usebuggyfloodselect;

		#endregion

		#region ================== Properties

		public override string Name { get { return "Ultimate Doom Builder"; } } //mxd
		public static BuilderPlug Me { get { return me; } }
		internal CommentOverlay Comments { get { if(comments == null) comments = new CommentOverlay(); return comments; } }
		private CommentOverlay comments;

		//mxd. BuilderModes.dll revision should always match the main module revision
		public override bool StrictRevisionMatching { get { return true; } }
		public override int MinimumRevision { get { return Assembly.GetExecutingAssembly().GetName().Version.Revision; } }
		
		public MenusForm MenusForm { get { return menusform; } }
		public FindReplaceForm FindReplaceForm { get { return findreplaceform ?? (findreplaceform = new FindReplaceForm()); } }
		public ErrorCheckForm ErrorCheckForm { get { return errorcheckform ?? (errorcheckform = new ErrorCheckForm()); } }
		public PreferencesForm PreferencesForm { get { return preferencesform; } }

		// Settings
		public int ShowVisualThings { get { return showvisualthings; } set { showvisualthings = value; } }
		public bool UseGravity { get { return usegravity; } set { usegravity = value; } }
		public int ChangeHeightBySidedef { get { return changeheightbysidedef; } }
		public bool EditNewThing { get { return editnewthing; } }
		public bool EditNewSector { get { return editnewsector; } }
		public bool AdditiveSelect { get { return additiveselect; } }
		public bool AdditivePaintSelect { get { return additivepaintselect; } }
		public bool AutoClearSelection { get { return autoclearselection; } }
		public bool VisualModeClearSelection { get { return visualmodeclearselection; } }
		public string CopiedTexture { get { return copiedtexture; } set { copiedtexture = value; } }
		public string CopiedFlat { get { return copiedflat; } set { copiedflat = value; } }
		public Point CopiedOffsets { get { return copiedoffsets; } set { copiedoffsets = value; } }
		public VertexProperties CopiedVertexProps { get { return copiedvertexprops; } set { copiedvertexprops = value; } }
		public SectorProperties CopiedSectorProps { get { return copiedsectorprops; } set { copiedsectorprops = value; } }
		public SidedefProperties CopiedSidedefProps { get { return copiedsidedefprops; } set { copiedsidedefprops = value; } }
		public LinedefProperties CopiedLinedefProps { get { return copiedlinedefprops; } set { copiedlinedefprops = value; } }
		public ThingProperties CopiedThingProps { get { return copiedthingprops; } set { copiedthingprops = value; } }
		public bool ViewSelectionNumbers { get { return viewselectionnumbers; } set { viewselectionnumbers = value; } }
		public bool ViewSelectionEffects { get { return viewselectioneffects; } set { viewselectioneffects = value; } } //mxd
		public float StitchRange { get { return stitchrange; } internal set { stitchrange = value; } }
		public float HighlightRange { get { return highlightrange; } }
		public float HighlightThingsRange { get { return highlightthingsrange; } }
		public float SplitLinedefsRange { get { return splitlinedefsrange; } }
		public float MouseSelectionThreshold { get { return mouseselectionthreshold; } }
		public bool AutoDragOnPaste { get { return autodragonpaste; } set { autodragonpaste = value; } }
		public bool AutoDrawOnEdit { get { return autoDrawOnEdit; } set { autoDrawOnEdit = value; } } //mxd
		public bool AutoAlignTextureOffsetsOnCreate { get { return autoAlignTextureOffsetsOnCreate; } set { autoAlignTextureOffsetsOnCreate = value; } } //mxd
		public bool DontMoveGeometryOutsideMapBoundary { get { return dontMoveGeometryOutsideMapBoundary; } set { DontMoveGeometryOutsideMapBoundary = value; } } //mxd
		public bool MarqueSelectTouching { get { return marqueSelectTouching; } set { marqueSelectTouching = value; } } //mxd
		public bool SyncSelection { get { return syncSelection; } set { syncSelection = value; } } //mxd
		public bool LockSectorTextureOffsetsWhileDragging { get { return lockSectorTextureOffsetsWhileDragging; } internal set { lockSectorTextureOffsetsWhileDragging = value; } } //mxd
		public bool Lock3DFloorSectorTextureOffsetsWhileDragging { get { return lock3DFloorSectorTextureOffsetsWhileDragging; } internal set { lock3DFloorSectorTextureOffsetsWhileDragging = value; } } //mxd
		public bool SyncronizeThingEdit { get { return syncthingedit; } internal set { syncthingedit = value; } } //mxd
		public bool AlphaBasedTextureHighlighting { get { return alphabasedtexturehighlighting; } internal set { alphabasedtexturehighlighting = value; } } //mxd
		public bool ShowLightRadii { get { return showlightradii; } internal set { showlightradii = value; } } //mxd
		public bool ShowSoundRadii { get { return showsoundradii; } internal set { showsoundradii = value; } } //mxd
		public SculptSettings SculptSettings { get { return sculptsettings; } internal set { sculptsettings = value; } }
		public int ScaleTexturesOnSlopes { get { return scaletexturesonslopes; } internal set { scaletexturesonslopes = value; } }
		public int EventLineLabelVisibility { get { return eventlinelabelvisibility; } internal set { eventlinelabelvisibility = value; } }
		public int EventLineLabelStyle { get { return eventlinelabelstyle; } internal set { eventlinelabelstyle = value; } }
		public int MaxEventLines { get { return maxeventlines; } internal set { maxeventlines = value; } } // Controls maxinum number of event lines
		public bool EventLineDistinctColors { get { return eventlinedistinctcolors; } internal set { eventlinedistinctcolors = value; } }
		public bool UseOppositeSmartPivotHandle { get { return useoppositesmartpivothandle; } internal set { useoppositesmartpivothandle = value; } }
		public bool SelectChangedafterUndoRedo { get { return selectchangedafterundoredo && !General.Map.UndoRedo.RestoringSelection; } internal set { selectchangedafterundoredo = value; } }
		public bool SelectAdjacentVisualVertexSlopeHandles { get { return selectadjacentvisualvertexslopehandles; } internal set { selectadjacentvisualvertexslopehandles = value; } }
		public bool UseBuggyFloodSelect { get { return usebuggyfloodselect; } internal set { usebuggyfloodselect = value; } }

		//mxd. "Make Door" action persistent settings
		internal MakeDoorSettings MakeDoor;

		#endregion

		#region ================== Initialize / Dispose

		// When plugin is initialized
		public override void OnInitialize()
		{
			// Setup
			me = this;

			// Settings
			showvisualthings = 2;
			usegravity = false;
			LoadSettings();
			LoadUISettings(); //mxd
			
			// Load menus form and register it
			menusform = new MenusForm();
			menusform.Register();
			menusform.TextureOffsetLock.Checked = lockSectorTextureOffsetsWhileDragging; //mxd
			menusform.TextureOffset3DFloorLock.Checked = lock3DFloorSectorTextureOffsetsWhileDragging;
			menusform.SyncronizeThingEditButton.Checked = syncthingedit; //mxd
			menusform.SyncronizeThingEditSectorsItem.Checked = syncthingedit; //mxd
			menusform.SyncronizeThingEditLinedefsItem.Checked = syncthingedit; //mxd
			menusform.ItemLightRadii.Checked = showlightradii;
			menusform.ButtonLightRadii.Checked = showlightradii;
			menusform.ItemSoundRadii.Checked = showsoundradii;
			menusform.ButtonSoundRadii.Checked = showsoundradii;
			
			// Load Undo\Redo docker
			undoredopanel = new UndoRedoPanel();
			undoredodocker = new Docker("undoredo", "Undo / Redo", undoredopanel);
			General.Interface.AddDocker(undoredodocker);

			clipboardhistorypanel = new ClipboardHistoryPanel();
			clipboardhistorydocker = new Docker("clipboardhistory", "Clipboard", clipboardhistorypanel);
			General.Interface.AddDocker(clipboardhistorydocker);

			texturehistorypanel = new TextureHistoryPanel();
			texturehistorydocker = new Docker("texturehistory", "Textures", texturehistorypanel);
			General.Interface.AddDocker(texturehistorydocker);
			texturestrippanel = new TextureHistoryPanel(true);
			texturestripsection = new QuickMenuSection("texturepalette", "Textures", texturestrippanel);
			texturestrippanel.Section = texturestripsection;
			General.Interface.AddQuickMenuSection(texturestripsection);

			//mxd. Create Overrides docker
			drawingOverridesPanel = new SectorDrawingOptionsPanel();
			drawingOverridesDocker = new Docker("drawingoverrides", "Draw Settings", drawingOverridesPanel);

			//mxd
			General.Actions.BindMethods(this);

			// Register toasts
			General.ToastManager.RegisterToast(ToastMessages.VISUALSLOPING, "Visual sloping", "Toasts related to visual sloping");
			General.ToastManager.RegisterToast(ToastMessages.CHANGEMAPELEMENTINDEX, "Change map element index", "Toasts related to changing the index of map elements");
			General.ToastManager.RegisterToast(ToastMessages.TERRAINSCULPT, "Terrain sculpting", "Toasts related to terrain sculpting in Visual mode");
		}

		// Disposer
		public override void Dispose()
		{
			// Not already disposed?
			if(!IsDisposed)
			{
				// Clean up
				General.Interface.RemoveDocker(undoredodocker);
				General.Interface.RemoveDocker(clipboardhistorydocker);
				clipboardhistorypanel.Dispose();
				General.Interface.RemoveDocker(texturehistorydocker);
				texturehistorypanel.Dispose();
				General.Interface.RemoveQuickMenuSection(texturestripsection);
				texturestrippanel.Dispose();

				undoredopanel.Dispose();
				drawingOverridesPanel.Dispose(); //mxd
				menusform.Unregister();
				menusform.Dispose();
				menusform = null;

				//mxd. These are created on demand, so they may be nulls.
				if(findreplaceform != null)
				{
					findreplaceform.Dispose();
					findreplaceform = null;
				}
				ReleaseErrorCheckForm();

				// Done
				me = null;
				base.Dispose();
			}
		}

		#endregion

		#region ================== Methods

		// Checkers submit through the lazy getter, so stop them before the field is cleared
		private void ReleaseErrorCheckForm()
		{
			if(errorcheckform == null) return;
			errorcheckform.StopAndWait();
			errorcheckform.Dispose();
			errorcheckform = null;
		}

		// This loads the plugin settings
		private void LoadSettings()
		{
			changeheightbysidedef = General.Settings.ReadPluginSetting("changeheightbysidedef", 0);
			editnewthing = General.Settings.ReadPluginSetting("editnewthing", true);
			editnewsector = General.Settings.ReadPluginSetting("editnewsector", false);
			additiveselect = General.Settings.ReadPluginSetting("additiveselect", false);
			additivepaintselect = General.Settings.ReadPluginSetting("additivepaintselect", additiveselect); // use the same value as additiveselect by default
			autoclearselection = General.Settings.ReadPluginSetting("autoclearselection", false);
			visualmodeclearselection = General.Settings.ReadPluginSetting("visualmodeclearselection", false);
			stitchrange = General.Settings.ReadPluginSetting("stitchrange", 20);
			highlightrange = General.Settings.ReadPluginSetting("highlightrange", 20);
			highlightthingsrange = General.Settings.ReadPluginSetting("highlightthingsrange", 10);
			splitlinedefsrange = General.Settings.ReadPluginSetting("splitlinedefsrange", 10);
			mouseselectionthreshold = General.Settings.ReadPluginSetting("mouseselectionthreshold", 2);
			autodragonpaste = General.Settings.ReadPluginSetting("autodragonpaste", false);
			autoDrawOnEdit = General.Settings.ReadPluginSetting("autodrawonedit", true); //mxd
			autoAlignTextureOffsetsOnCreate = General.Settings.ReadPluginSetting("autoaligntextureoffsetsoncreate", false); //mxd
			dontMoveGeometryOutsideMapBoundary = General.Settings.ReadPluginSetting("dontmovegeometryoutsidemapboundary", false); //mxd
			syncSelection = General.Settings.ReadPluginSetting("syncselection", false); //mxd
			scaletexturesonslopes = General.Settings.ReadPluginSetting("scaletexturesonslopes", 0);
			eventlinelabelvisibility = General.Settings.ReadPluginSetting("eventlinelabelvisibility", 3);
			eventlinelabelstyle = General.Settings.ReadPluginSetting("eventlinelabelstyle", 2);
			maxeventlines = General.Settings.ReadPluginSetting("maxeventlines", 5000); // Default max number of event lines rendered in the Selection mode
			eventlinedistinctcolors = General.Settings.ReadPluginSetting("eventlinedistinctcolors", true);
			useoppositesmartpivothandle = General.Settings.ReadPluginSetting("useoppositesmartpivothandle", true);
			selectchangedafterundoredo = General.Settings.ReadPluginSetting("selectchangedafterundoredo", false);
			usebuggyfloodselect = General.Settings.ReadPluginSetting("usebuggyfloodselect", false);
		}

		//mxd. Load settings, which can be changed via UI
		private void LoadUISettings()
		{
			lockSectorTextureOffsetsWhileDragging = General.Settings.ReadPluginSetting("locktextureoffsets", false);
			lock3DFloorSectorTextureOffsetsWhileDragging = General.Settings.ReadPluginSetting("lock3dfloortextureoffsets", false);
			viewselectionnumbers = General.Settings.ReadPluginSetting("viewselectionnumbers", true);
			viewselectioneffects = General.Settings.ReadPluginSetting("viewselectioneffects", true);
			syncthingedit = General.Settings.ReadPluginSetting("syncthingedit", true);
			alphabasedtexturehighlighting = General.Settings.ReadPluginSetting("alphabasedtexturehighlighting", true);
			showlightradii = General.Settings.ReadPluginSetting("showlightradii", true);
			showsoundradii = General.Settings.ReadPluginSetting("showsoundradii", true);
			sculptsettings = new SculptSettings();
			sculptsettings.Mode = (SculptMode)Math.Max(0, Math.Min(3, General.Settings.ReadPluginSetting("sculptmode", 0)));
			sculptsettings.Radius = SculptSettings.ClampRadius(General.Settings.ReadPluginSetting("sculptradius", (int)SculptSettings.DEFAULT_RADIUS));
			sculptsettings.Speed = SculptSettings.ClampSpeed(General.Settings.ReadPluginSetting("sculptspeed", (int)SculptSettings.DEFAULT_SPEED));
			sculptsettings.Falloff = (SculptFalloff)Math.Max(0, Math.Min(2, General.Settings.ReadPluginSetting("sculptfalloff", 0)));
			sculptsettings.KeepEdges = General.Settings.ReadPluginSetting("sculptkeepedges", true);
		}

		//mxd. Save settings, which can be changed via UI
		private void SaveUISettings() 
		{
			General.Settings.WritePluginSetting("locktextureoffsets", lockSectorTextureOffsetsWhileDragging);
			General.Settings.WritePluginSetting("lock3dfloortextureoffsets", lock3DFloorSectorTextureOffsetsWhileDragging);
			General.Settings.WritePluginSetting("viewselectionnumbers", viewselectionnumbers);
			General.Settings.WritePluginSetting("viewselectioneffects", viewselectioneffects);
			General.Settings.WritePluginSetting("syncthingedit", syncthingedit);
			General.Settings.WritePluginSetting("alphabasedtexturehighlighting", alphabasedtexturehighlighting);
			General.Settings.WritePluginSetting("showlightradii", showlightradii);
			General.Settings.WritePluginSetting("showsoundradii", showsoundradii);
			General.Settings.WritePluginSetting("sculptmode", (int)sculptsettings.Mode);
			General.Settings.WritePluginSetting("sculptradius", (int)Math.Round(sculptsettings.Radius));
			General.Settings.WritePluginSetting("sculptspeed", (int)Math.Round(sculptsettings.Speed));
			General.Settings.WritePluginSetting("sculptfalloff", (int)sculptsettings.Falloff);
			General.Settings.WritePluginSetting("sculptkeepedges", sculptsettings.KeepEdges);
		}

		//mxd. These should be reset when changing maps
		private void ResetCopyProperties()
		{
			copiedvertexprops = null;
			copiedthingprops = null;
			copiedlinedefprops = null;
			copiedsidedefprops = null;
			copiedsectorprops = null;
		}

		#endregion

		#region ================== Events

		// When floor surface geometry is created for classic modes
		public override void OnSectorFloorSurfaceUpdate(Sector s, ref FlatVertex[] vertices)
		{
			ImageData img = General.Map.Data.GetFlatImage(s.LongFloorTexture);
			if((img != null) && img.IsImageLoaded)
			{
				//mxd. Merged from GZDoomEditing plugin
				if(General.Map.UDMF) 
				{
					// Fetch ZDoom fields
					Vector2D offset = new Vector2D(s.Fields.GetValue("xpanningfloor", 0.0),
												   s.Fields.GetValue("ypanningfloor", 0.0));
					Vector2D scale = new Vector2D(s.Fields.GetValue("xscalefloor", 1.0),
												  s.Fields.GetValue("yscalefloor", 1.0));
					double rotate = s.Fields.GetValue("rotationfloor", 0.0);
					int color, light;
					bool absolute;

					//mxd. Apply GLDEFS override?
					if(General.Map.Data.GlowingFlats.ContainsKey(s.LongFloorTexture) 
						&& General.Map.Data.GlowingFlats[s.LongFloorTexture].Fullbright)
					{
						color = -1;
						light = 255;
						absolute = true;
					}
					else
					{
                        color = PixelColor.Modulate(PixelColor.FromInt(s.Fields.GetValue("lightcolor", -1)), PixelColor.FromInt(s.Fields.GetValue("color_floor", -1))).ToInt();
						light = s.Fields.GetValue("lightfloor", 0);
						absolute = s.Fields.GetValue("lightfloorabsolute", false);
					}

					// Setup the vertices with the given settings
					SetupSurfaceVertices(vertices, s, img, offset, scale, rotate, color, light, absolute);
				} 
				else 
				{
					// Make scalars
					float sw = 1.0f / img.ScaledWidth;
					float sh = 1.0f / img.ScaledHeight;

					// Make proper texture coordinates
					for(int i = 0; i < vertices.Length; i++) 
					{
						vertices[i].u = vertices[i].u * sw;
						vertices[i].v = -vertices[i].v * sh;
					}
				}
			}
            else // [ZZ] proper fallback please.
            {
                for (int i = 0; i < vertices.Length; i++)
                {
                    vertices[i].u = vertices[i].u / 64;
                    vertices[i].v = -vertices[i].v / 64;
                }
            }
		}

		// When ceiling surface geometry is created for classic modes
		public override void OnSectorCeilingSurfaceUpdate(Sector s, ref FlatVertex[] vertices)
		{
			ImageData img = General.Map.Data.GetFlatImage(s.LongCeilTexture);
			if((img != null) && img.IsImageLoaded)
			{
				//mxd. Merged from GZDoomEditing plugin
				if(General.Map.UDMF) 
				{
					// Fetch ZDoom fields
					Vector2D offset = new Vector2D(s.Fields.GetValue("xpanningceiling", 0.0),
												   s.Fields.GetValue("ypanningceiling", 0.0));
					Vector2D scale = new Vector2D(s.Fields.GetValue("xscaleceiling", 1.0),
												  s.Fields.GetValue("yscaleceiling", 1.0));
					double rotate = s.Fields.GetValue("rotationceiling", 0.0);
					int color, light;
					bool absolute;

					//mxd. Apply GLDEFS override?
					if(General.Map.Data.GlowingFlats.ContainsKey(s.LongCeilTexture)
						&& General.Map.Data.GlowingFlats[s.LongCeilTexture].Fullbright)
					{
						color = -1;
						light = 255;
						absolute = true;
					} 
					else 
					{
                        color = PixelColor.Modulate(PixelColor.FromInt(s.Fields.GetValue("lightcolor", -1)), PixelColor.FromInt(s.Fields.GetValue("color_ceiling", -1))).ToInt();
                        light = s.Fields.GetValue("lightceiling", 0);
						absolute = s.Fields.GetValue("lightceilingabsolute", false);
					}

					// Setup the vertices with the given settings
					SetupSurfaceVertices(vertices, s, img, offset, scale, rotate, color, light, absolute);
				} 
				else 
				{
					// Make scalars
					float sw = 1.0f / img.ScaledWidth;
					float sh = 1.0f / img.ScaledHeight;

					// Make proper texture coordinates
					for(int i = 0; i < vertices.Length; i++) 
					{
						vertices[i].u = vertices[i].u * sw;
						vertices[i].v = -vertices[i].v * sh;
					}
				}
			}
            else // [ZZ] proper fallback please.
            {
                for (int i = 0; i < vertices.Length; i++)
                {
                    vertices[i].u = vertices[i].u / 64;
                    vertices[i].v = -vertices[i].v / 64;
                }
            }
        }

		// When the editing mode changes
		public override bool OnModeChange(EditMode oldmode, EditMode newmode)
		{
			// Show the correct menu for the new mode
			menusform.ShowEditingModeMenu(newmode);
			
			return base.OnModeChange(oldmode, newmode);
		}

		// When the Preferences dialog is shown
		public override void OnShowPreferences(PreferencesController controller)
		{
			base.OnShowPreferences(controller);

			// Load preferences
			preferencesform = new PreferencesForm();
			preferencesform.Setup(controller);
		}

		// When the Preferences dialog is closed
		public override void OnClosePreferences(PreferencesController controller)
		{
			base.OnClosePreferences(controller);

			// Apply settings that could have been changed
			LoadSettings();
			
			// Unload preferences
			preferencesform.Dispose();
			preferencesform = null;
		}
		
		public override void OnReloadResources()
		{
			base.OnReloadResources();
			texturehistorypanel.Rebuild();
			texturestrippanel.Rebuild();
		}

		// New map created
		public override void OnMapNewEnd()
		{
			base.OnMapNewEnd();
			texturehistorypanel.WatchHistory(General.Map.TextureHistory);
			texturestrippanel.WatchHistory(General.Map.TextureHistory);
			undoredopanel.SetBeginDescription("New Map");
			UpdatePortalsDocker();
			undoredopanel.WatchUndoManager(General.Map.UndoRedo);
			undoredopanel.UpdateList();

			//mxd
			General.Interface.AddDocker(drawingOverridesDocker);
			drawingOverridesPanel.Setup();
			MakeDoor = new MakeDoorSettings(General.Map.Config.MakeDoorDoor, General.Map.Config.MakeDoorTrack, General.Map.Config.MakeDoorCeiling, MakeDoor.ResetOffsets, MakeDoor.ApplyActionSpecials, MakeDoor.ApplyTag);
			ResetCopyProperties();
		}
		
		// Map opened
		public override void OnMapOpenEnd()
		{
			base.OnMapOpenEnd();
#if MONO_WINFORMS
			clipboardhistorypanel.RestoreHeader();
#endif
			texturehistorypanel.WatchHistory(General.Map.TextureHistory);
			texturestrippanel.WatchHistory(General.Map.TextureHistory);
			undoredopanel.SetBeginDescription("Opened Map");
			UpdatePortalsDocker();
			undoredopanel.WatchUndoManager(General.Map.UndoRedo);
			undoredopanel.UpdateList();

			//mxd
			General.Interface.AddDocker(drawingOverridesDocker);
			drawingOverridesPanel.Setup();
			General.Map.Renderer2D.UpdateExtraFloorFlag();
			MakeDoor = new MakeDoorSettings(General.Map.Config.MakeDoorDoor, General.Map.Config.MakeDoorTrack, General.Map.Config.MakeDoorCeiling, MakeDoor.ResetOffsets, MakeDoor.ApplyActionSpecials, MakeDoor.ApplyTag);
			ResetCopyProperties();
		}

		//mxd
		public override void OnMapCloseBegin()
		{
			texturehistorypanel.WatchHistory(null);
			texturestrippanel.WatchHistory(null);
			undoredopanel.WatchUndoManager(null);
			drawingOverridesPanel.Terminate();
			RemovePortalsDocker();
			General.Interface.RemoveDocker(drawingOverridesDocker);
			if(comments != null) { comments.Dispose(); comments = null; }

			// No analysis may still read the map once its teardown starts
			if(errorcheckform != null) errorcheckform.StopAndWait();
		}

        // Map closed
        public override void OnMapCloseEnd()
		{
			base.OnMapCloseEnd();
			undoredopanel.UpdateList();
			ReleaseErrorCheckForm(); //mxd. Error checks may need to be reinitialized

			//mxd. Save settings
			SaveUISettings();
		}

		// Label fonts, colours and backgrounds are fixed when labels are built, so rebuild them
		public override void OnProgramReconfigure()
		{
			if(General.Map == null || General.Editing.Mode == null) return;
			if(General.Editing.Mode is SectorsMode) ((SectorsMode)General.Editing.Mode).RefreshLabels();
			else if(General.Editing.Mode is LinedefsMode) ((LinedefsMode)General.Editing.Mode).RefreshLabels();
			else if(General.Editing.Mode is ThingsMode) ((ThingsMode)General.Editing.Mode).RefreshLabels();
		}

		//mxd. Error checks may need to be reinitialized
		public override void OnMapReconfigure()
		{
			ReleaseErrorCheckForm();

			// The map's args are translated after this call, so the portal capability check waits a UI turn
			Control window = General.Interface as Control;
			if(window != null && window.IsHandleCreated) window.BeginInvoke(new MethodInvoker(UpdatePortalsDocker));
			else UpdatePortalsDocker();
		}
		
		// Redo performed
		public override void OnRedoEnd()
		{
			base.OnRedoEnd();
			undoredopanel.UpdateList();
			RefreshPortalsSoon();
		}
		
		// Undo performed
		public override void OnUndoEnd()
		{
			base.OnUndoEnd();
			undoredopanel.UpdateList();
			RefreshPortalsSoon();
		}
		
		// Undo created
		public override void OnUndoCreated()
		{
			base.OnUndoCreated();
			undoredopanel.UpdateList();
		}
		
		// Undo withdrawn
		public override void OnUndoWithdrawn()
		{
			base.OnUndoWithdrawn();
			undoredopanel.UpdateList();
		}

		public override void OnPasteEnd(CodeImp.DoomBuilder.Config.PasteOptions options)
		{
			base.OnPasteEnd(options);
			RefreshPortalsSoon();
		}

		public override void OnEditAccept()
		{
			base.OnEditAccept();
			RefreshPortalsSoon();
		}

		public override void OnActionEnd(Actions.Action action)
		{
			base.OnActionEnd(action);
			if(action.Name == "builder_deleteitem") RefreshPortalsSoon();
		}

		// The Portals docker exists only while a map with a ZDoom-family configuration is open
		private void UpdatePortalsDocker()
		{
			PortalCapabilities caps = General.Map != null ? PortalMapSource.Capabilities(General.Map.Config, General.Map.FormatInterface) : PortalCapabilities.None;
			if(!caps.Any)
			{
				RemovePortalsDocker();
				return;
			}
			if(portalspanel == null)
			{
				portalspanel = new PortalsPanel();
				portalsdocker = new Docker("portals", "Portals", portalspanel);
				portalspanel.Capabilities = caps;
				General.Interface.AddDocker(portalsdocker);
				portalspanel.Setup(portalsdocker);
			}
			else
			{
				portalspanel.Capabilities = caps;
				portalspanel.UpdateSoon();
			}
		}

		private void RemovePortalsDocker()
		{
			if(portalspanel == null) return;
			portalspanel.Terminate();
			General.Interface.RemoveDocker(portalsdocker);
			portalspanel.Dispose();
			portalspanel = null;
			portalsdocker = null;
		}

		private void RefreshPortalsSoon()
		{
			if(portalspanel != null) portalspanel.UpdateSoon();
		}

		// Shows the Portals docker with a link's row selected, such as one just aligned
		public void ShowPortalLink(string key)
		{
			if(portalspanel == null) return;
			General.Interface.SelectDocker(portalsdocker);
			portalspanel.ShowLink(key);
		}

		// Place Things mode's tools, from any mode
		[BeginAction("placethingstool_place")]
		private void PlaceThingsToolPlace() { PlaceThingsMode.StartTool(PlaceThingsTool.Place); }

		[BeginAction("placethingstool_brush")]
		private void PlaceThingsToolBrush() { PlaceThingsMode.StartTool(PlaceThingsTool.Brush); }

		[BeginAction("placethingstool_line")]
		private void PlaceThingsToolLine() { PlaceThingsMode.StartTool(PlaceThingsTool.Line); }

		[BeginAction("placethingstool_shape")]
		private void PlaceThingsToolShape() { PlaceThingsMode.StartTool(PlaceThingsTool.Shape); }

		[BeginAction("placethingstool_fill")]
		private void PlaceThingsToolFill() { PlaceThingsMode.StartTool(PlaceThingsTool.Fill); }

		// Same contexts as the pin buttons: UDMF maps in Vertices, Linedefs and Sectors modes
		public static bool PinOffsetsAvailable(bool udmf, Type mode)
		{
			return udmf && mode != null && (typeof(VerticesMode).IsAssignableFrom(mode)
				|| typeof(LinedefsMode).IsAssignableFrom(mode) || typeof(SectorsMode).IsAssignableFrom(mode));
		}

		private static bool PinOffsetsAvailableNow()
		{
			return General.Map != null && General.Editing.Mode != null
				&& PinOffsetsAvailable(General.Map.UDMF, General.Editing.Mode.GetType());
		}

		[BeginAction("toggletextureoffsetlock")]
		private void ToggleTextureOffsetLock()
		{
			if(PinOffsetsAvailableNow()) menusform.ToggleTextureOffsetLock();
		}

		[BeginAction("toggletextureoffset3dfloorlock")]
		private void ToggleTextureOffset3DFloorLock()
		{
			if(PinOffsetsAvailableNow()) menusform.ToggleTextureOffset3DFloorLock();
		}

		// Same contexts as the Select touching button: Linedefs and Sectors modes
		public static bool MarqueSelectTouchingAvailable(Type mode)
		{
			return mode != null && (typeof(LinedefsMode).IsAssignableFrom(mode) || typeof(SectorsMode).IsAssignableFrom(mode));
		}

		[BeginAction("togglemarqueselecttouching")]
		private void ToggleMarqueSelectTouching()
		{
			if(General.Map != null && General.Editing.Mode != null && MarqueSelectTouchingAvailable(General.Editing.Mode.GetType()))
				menusform.ToggleMarqueSelectTouching();
		}

		// The portal of the selected linedef or thing, else the Portals docker's selected row
		[BeginAction("alignportal")]
		private void AlignPortalAction()
		{
			AlignPortal(portalspanel != null ? portalspanel.SelectedLinkKey : null, true);
		}

		public void AlignPortal(string key)
		{
			AlignPortal(key, false);
		}

		private void AlignPortal(string key, bool fromselection)
		{
			if(General.Map == null) return;
			if(!(General.Editing.Mode is ClassicMode) || General.Editing.Mode.Attributes.Volatile)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Portal alignment starts from a classic editing mode.");
				return;
			}
			PortalCapabilities caps = PortalMapSource.Capabilities(General.Map.Config, General.Map.FormatInterface);
			if(!caps.Any)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Aligning portals needs a ZDoom-family game configuration.");
				return;
			}

			PortalMapData data = PortalMapSource.FromMap(General.Map.Map, caps);
			PortalReport report = PortalAnalyzer.Analyze(data, caps);
			HashSet<PortalElement> selected = new HashSet<PortalElement>();
			if(fromselection)
			{
				foreach(Linedef l in General.Map.Map.GetSelectedLinedefs(true)) selected.Add(new PortalElement(PortalElementType.Linedef, l.Index));
				foreach(Thing t in General.Map.Map.GetSelectedThings(true)) selected.Add(new PortalElement(PortalElementType.Thing, t.Index));
			}
			int ambiguous;
			PortalLink link = PortalAlign.Pick(report.Links, selected, key, out ambiguous);
			if(ambiguous > 1)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "The selection belongs to " + ambiguous + " portals. Click one in the Portals panel and use its Align button.");
				return;
			}
			if(link == null)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Select a portal line or stack thing, or click a row in the Portals panel.");
				return;
			}

			PortalAlignTarget target = PortalAlign.Target(data, caps, report, link);
			if(!target.CanAlign)
			{
				General.Interface.DisplayStatus(StatusType.Warning, target.Refusal);
				return;
			}
			General.Editing.ChangeMode(new PortalAlignMode(data, caps, report, target));
		}

		// Builds a two-ended portal from two selected lines or sectors; the form plans and checks it, this applies it
		[BeginAction("createportal")]
		private void CreatePortal()
		{
			if(General.Map == null) return;
			General.Editing.CancelVolatileMode();
			PortalCapabilities caps = PortalMapSource.Capabilities(General.Map.Config, General.Map.FormatInterface);
			if(!caps.Any)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Creating portals needs a ZDoom-family game configuration.");
				return;
			}

			// Sectors mode also selects the sectors' lines, so it always means sectors
			List<Linedef> lines = new List<Linedef>(General.Map.Map.GetSelectedLinedefs(true));
			List<Sector> sectors = new List<Sector>(General.Map.Map.GetSelectedSectors(true));
			bool uselines = !(General.Editing.Mode is SectorsMode) && (lines.Count == 2 || sectors.Count != 2);
			if((uselines ? lines.Count : sectors.Count) != 2)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Select two linedefs for a line or anchored sector portal, or two sectors for stacked sectors.");
				return;
			}

			PortalMapData data = PortalMapSource.FromMap(General.Map.Map, caps);
			PortalCreateContext ctx = PortalMapSource.CreateContext(General.Map.Map, General.Map.Config, General.Map.FormatInterface, General.Map.UDMF);
			int a = uselines ? lines[0].Index : sectors[0].Index;
			int b = uselines ? lines[1].Index : sectors[1].Index;
			Vector2D posa = new Vector2D(), posb = new Vector2D();
			string problema = null, problemb = null;
			if(!uselines)
			{
				problema = StackThingPosition(sectors[0], out posa);
				problemb = StackThingPosition(sectors[1], out posb);
			}

			PortalCreatePlan plan;
			using(PortalCreateForm form = new PortalCreateForm(data, caps, ctx, uselines, a, b, posa, posb, problema, problemb, StackOpacity(caps)))
			{
				if(form.ShowDialog(General.Interface) != DialogResult.OK || form.Plan == null || !form.Plan.CanApply) return;
				plan = form.Plan;
			}
			if(General.Map.Map.Things.Count + plan.ThingAdds.Count > General.Map.FormatInterface.MaxThings)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Could not create the portal: the map has no room for more things.");
				return;
			}

			General.Map.UndoRedo.CreateUndo("Create portal");
			ApplyPortalPlan(plan);
			General.Map.Map.Update();
			General.Map.ThingsFilter.Update();
			General.Map.IsChanged = true;
			General.Interface.DisplayStatus(StatusType.Action, "Created a portal.");
			General.Interface.RedrawDisplay();
			if(portalspanel != null) portalspanel.ShowLink(plan.Link != null ? plan.Link.Key : null);
		}

		// The engine uses the sector a stack thing stands in, so the label position must lie inside that very sector
		private static string StackThingPosition(Sector s, out Vector2D pos)
		{
			pos = new Vector2D();
			List<LabelPositionInfo> labels = Tools.FindLabelPositions(s);
			if(labels.Count == 0) return "Sector " + s.Index + " has no room for a thing.";
			pos = new Vector2D(Math.Round(labels[0].position.x), Math.Round(labels[0].position.y));
			if(General.Map.Map.GetSectorByCoordinates(pos) != s)
				return "Sector " + s.Index + "'s label position lies outside it, so its stack thing would stand in another sector. Place the things by hand.";
			return null;
		}

		private static int StackOpacity(PortalCapabilities caps)
		{
			ThingTypeInfo info = General.Map.Data.GetThingInfoEx(caps.UpperStack);
			int value;
			if(info != null && info.Args[0].DefaultValue != null
				&& int.TryParse(Convert.ToString(info.Args[0].DefaultValue, CultureInfo.InvariantCulture), out value)) return value;
			return 128;
		}

		private static void ApplyPortalPlan(PortalCreatePlan plan)
		{
			MapSet map = General.Map.Map;
			foreach(PortalSectorEdit e in plan.SectorEdits)
				map.GetSectorByIndex(e.Index).Tags = new List<int>(e.Tags);
			foreach(PortalLineEdit e in plan.LineEdits)
			{
				Linedef l = map.GetLinedefByIndex(e.Index);
				l.Action = e.Action;
				for(int i = 0; i < Linedef.NUM_ARGS; i++) l.Args[i] = e.Args[i];
				if(e.Ids != null) l.Tags = e.Ids.Length > 0 ? new List<int>(e.Ids) : new List<int> { 0 };
			}
			foreach(PortalThingAdd add in plan.ThingAdds)
			{
				Thing t = map.CreateThing();
				General.Settings.ApplyDefaultThingSettings(t);
				t.Type = add.Type;
				t.Move(add.Position);
				t.Tag = add.Tid;
				for(int i = 0; i < Thing.NUM_ARGS; i++) t.Args[i] = add.Args[i];
				t.UpdateConfiguration();
			}
		}
		
		#endregion
		
		#region ================== Tools

		//mxd. merged from GZDoomEditing plugin
		// This applies the given values on the vertices
		private static void SetupSurfaceVertices(FlatVertex[] vertices, Sector s, ImageData img, Vector2D offset,
										  Vector2D scale, double rotate, int color, int light, bool absolute) 
		{
			// Prepare for math!
			rotate = Angle2D.DegToRad(rotate);
			Vector2D texscale = new Vector2D(1.0f / img.ScaledWidth, 1.0f / img.ScaledHeight);
			if(!absolute) light = s.Brightness + light;
			PixelColor lightcolor = PixelColor.FromInt(color);
			PixelColor brightness = PixelColor.FromInt(General.Map.Renderer2D.CalculateBrightness(light));
			PixelColor finalcolor = PixelColor.Modulate(lightcolor, brightness);
            color = finalcolor.WithAlpha(255).ToInt();

			// Do the math for all vertices
			for(int i = 0; i < vertices.Length; i++) 
			{
				Vector2D pos = new Vector2D(vertices[i].x, vertices[i].y);
				pos = pos.GetRotated(rotate);
				pos.y = -pos.y;
				pos = (pos + offset) * scale * texscale;
				vertices[i].u = (float)pos.x;
				vertices[i].v = (float)pos.y;
				vertices[i].c = color;
			}
		}
		
		// This finds all class types that inherits from the given type
		public Type[] FindClasses(Type t)
		{
			List<Type> found = new List<Type>();

			// Get all exported types
			Type[] types = Assembly.GetExecutingAssembly().GetTypes();
			foreach(Type it in types)
			{
				// Compare types
				if(t.IsAssignableFrom(it)) found.Add(it);
			}

			// Return list
			return found.ToArray();
		}

		#endregion

		#region ================== Actions (mxd)

		[BeginAction("arrayduplicate")]
		private void StartArrayDuplicate()
		{
			EditMode mode = General.Editing.Mode;
			if(!(mode is ClassicMode) || mode.Attributes.Volatile || !mode.Attributes.AllowCopyPaste)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Array Duplicate works in the classic editing modes.");
				return;
			}

			CapturedSelection source = CopyPasteManager.CaptureSelection();
			if(source == null || source.IsEmpty)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Select something to duplicate first.");
				return;
			}

			General.Editing.ChangeMode(new ArrayDuplicateMode(source));
		}

		[BeginAction("simplifygeometry")]
		private void SimplifyGeometry()
		{
			EditMode mode = General.Editing.Mode;
			if(!(mode is VerticesMode || mode is LinedefsMode || mode is SectorsMode || mode is ThingsMode))
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Simplify Geometry works in Vertices, Linedefs, Sectors and Things mode.");
				return;
			}

			MapSet map = General.Map.Map;
			SimplifyOptions options = SimplifyGameOptions();
			options.Vertices = General.Settings.ReadPluginSetting("simplify.vertices", true);
			options.Sectors = General.Settings.ReadPluginSetting("simplify.sectors", true);
			options.RequireAlignedOffsets = General.Settings.ReadPluginSetting("simplify.alignedoffsets", true);
			options.MaxLineLength = General.Settings.ReadPluginSetting("simplify.maxlinelength", 0);

			SimplifyPlan plan;
			bool select;
			Func<SimplifyPlan, bool> canselect = p => mode is VerticesMode ? p.HasVertices : mode is LinedefsMode ? p.HasLines : mode is SectorsMode && p.HasSectors;
			using(SimplifyGeometryForm form = new SimplifyGeometryForm(map, SimplifySelectionScope(map), options, canselect))
			{
				if(form.ShowDialog(General.Interface) != DialogResult.OK || form.Plan.IsEmpty) return;
				General.Settings.WritePluginSetting("simplify.vertices", options.Vertices);
				General.Settings.WritePluginSetting("simplify.sectors", options.Sectors);
				General.Settings.WritePluginSetting("simplify.alignedoffsets", options.RequireAlignedOffsets);
				General.Settings.WritePluginSetting("simplify.maxlinelength", (int)options.MaxLineLength);
				plan = form.Plan;
				select = form.SelectRequested;
			}

			// The bracket a script run uses, so every mode rebuilds its blockmap, labels and overlay
			mode.OnScriptRunBegin();
			if(select)
			{
				SelectSimplifyCandidates(mode, map, plan);
				mode.OnScriptRunEnd();
				mode.UpdateSelectionInfo();
				return;
			}

			General.Map.UndoRedo.CreateUndo("Simplify geometry");
			HashSet<Sector> joined = new HashSet<Sector>();
			foreach(List<Sector> g in plan.SectorGroups) joined.UnionWith(g);
			List<Thing> things = new List<Thing>();
			foreach(Thing t in map.Things)
				if(t.Sector != null && joined.Contains(t.Sector)) things.Add(t);

			GeometrySimplifier.Apply(plan);
			map.Update();
			foreach(Thing t in things) t.DetermineSector();
			General.Map.IsChanged = true;
			General.Map.Renderer2D.UpdateExtraFloorFlag();
			mode.OnScriptRunEnd();
			mode.UpdateSelectionInfo();
			General.Interface.DisplayStatus(StatusType.Action, "Removed " + plan.RemovedVertices + " vertices, "
				+ plan.RemovedLinedefs + " linedefs, " + plan.RemovedSectors + " sectors.");
		}

		// The game-dependent part of Simplify Geometry's options
		private static SimplifyOptions SimplifyGameOptions()
		{
			SimplifyOptions options = new SimplifyOptions();
			options.DoubleSidedFlag = General.Map.Config.DoubleSidedFlag;
			options.NeutralLineFlags = new HashSet<string> { General.Map.Config.DoubleSidedFlag,
				General.Map.Config.UpperUnpeggedFlag, General.Map.Config.LowerUnpeggedFlag, General.Map.UDMF ? "dontdraw" : "128" };
			if(!General.Map.UDMF)
			{
				int known = 0;
				foreach(string flag in General.Map.Config.LinedefFlags.Keys)
				{
					int bit;
					if(int.TryParse(flag, out bit)) known |= bit;
				}
				foreach(LinedefActivateInfo activate in General.Map.Config.LinedefActivates) known |= activate.Index;
				options.KnownRawFlags = known;
			}
			options.TextureWidth = delegate(string name)
			{
				ImageData image = General.Map.Data.GetTextureImage(name);
				if(image == null || !image.IsImageLoaded || image.Scale.x != 1) return 0;
				return image.Width;
			};
			return options;
		}

		// Selected lines (when no sector is, as a selected sector selects its whole boundary) and lines between two selected sectors;
		// selected vertices and every vertex of those. Null when nothing is selected.
		private static SimplifyScope SimplifySelectionScope(MapSet map)
		{
			ICollection<Vertex> vertices = map.GetSelectedVertices(true);
			ICollection<Linedef> lines = map.GetSelectedLinedefs(true);
			ICollection<Sector> sectors = map.GetSelectedSectors(true);
			if(vertices.Count + lines.Count + sectors.Count == 0) return null;

			SimplifyScope scope = new SimplifyScope { Vertices = new HashSet<Vertex>(vertices), Lines = new HashSet<Linedef>() };
			if(sectors.Count == 0) scope.Lines.UnionWith(lines);
			HashSet<Sector> selectedsectors = new HashSet<Sector>(sectors);
			foreach(Sector s in sectors)
			{
				foreach(Sidedef sd in s.Sidedefs)
				{
					Linedef l = sd.Line;
					if(l.Front != null && l.Back != null && selectedsectors.Contains(l.Front.Sector) && selectedsectors.Contains(l.Back.Sector))
						scope.Lines.Add(l);
					scope.Vertices.Add(l.Start);
					scope.Vertices.Add(l.End);
				}
			}
			foreach(Linedef l in lines)
			{
				scope.Vertices.Add(l.Start);
				scope.Vertices.Add(l.End);
			}
			return scope;
		}

		// Selects what Simplify Geometry would remove or join, as the mode's element type
		private static void SelectSimplifyCandidates(EditMode mode, MapSet map, SimplifyPlan plan)
		{
			map.ClearAllSelected();
			if(mode is VerticesMode)
			{
				foreach(Vertex v in plan.VerticesToDissolve) v.Selected = true;
			}
			else if(mode is LinedefsMode)
			{
				foreach(Linedef l in plan.LinesToRemove) l.Selected = true;
				foreach(Linedef l in plan.LinesRemovedByDissolve) l.Selected = true;
			}
			else if(mode is SectorsMode)
			{
				foreach(List<Sector> g in plan.SectorGroups)
					foreach(Sector s in g) s.Selected = true;
				map.ConvertSelection(SelectionType.Sectors, SelectionType.Sectors);
			}
		}

		[BeginAction("exporttoidstudio")]
		private void ExportToidStudio()
		{
			using(idStudioExporterForm form = new idStudioExporterForm())
			{
				if(form.ShowDialog() == DialogResult.OK)
				{
					idStudioExporter exporter = new idStudioExporter();
					exporter.Export(form);
					MessageBox.Show("Map exported successfully", "idStudio Exporter", MessageBoxButtons.OK, MessageBoxIcon.Information,
						MessageBoxDefaultButton.Button1);
				}
			}
		}

		[BeginAction("exporttoobj")]
		private void ExportToObj() 
		{
			// Convert geometry selection to sectors
			General.Map.Map.ConvertSelection(SelectionType.Sectors);
			
			//get sectors
			ICollection<Sector> sectors = General.Map.Map.SelectedSectorsCount == 0 ? General.Map.Map.Sectors : General.Map.Map.GetSelectedSectors(true);
			if(sectors.Count == 0) 
			{
				General.Interface.DisplayStatus(StatusType.Warning, "OBJ export failed. Map has no sectors!");
				return;
			}

			//show settings form
			using(WavefrontSettingsForm form = new WavefrontSettingsForm(General.Map.Map.SelectedSectorsCount == 0 ? -1 : sectors.Count))
			{
				if(form.ShowDialog() == DialogResult.OK) 
				{
					WavefrontExportSettings data = new WavefrontExportSettings(form);
					WavefrontExporter e = new WavefrontExporter();
					e.Export(sectors, data);
				}
			}
		}

		[BeginAction("exporttoimage")]
		private void ExportToImage()
		{
			// Get sectors
			ICollection<Sector> sectors = General.Map.Map.SelectedSectorsCount == 0 ? General.Map.Map.Sectors : General.Map.Map.GetSelectedSectors(true);
			if (sectors.Count == 0)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Image export failed. Map has no sectors!");
				return;
			}

			using(ImageExportSettingsForm form = new ImageExportSettingsForm())
				form.ShowDialog(General.Interface);
		}

		#endregion
	}
}
