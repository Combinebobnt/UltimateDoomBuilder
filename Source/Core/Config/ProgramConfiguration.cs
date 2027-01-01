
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
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Compilers;
using PointF = System.Drawing.PointF;
using QuickMenuOverlayGadget = CodeImp.DoomBuilder.Controls.QuickMenuOverlay;
using QuickMenuPosition = CodeImp.DoomBuilder.Controls.QuickMenuPosition;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Plugins;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Types;
using CodeImp.DoomBuilder.VisualModes;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.Config
{
	public class ProgramConfiguration
	{
		#region ================== Constants

		// Config key suffix per TextLabelKind, indexed by the enum value; General uses textlabelfontsize
		private static readonly string[] TEXT_LABEL_KIND_KEYS = { null, "sectorlabels", "selectionnumbers", "measurements", "eventlabels" };
		public const int MAX_LINEDEF_THICKNESS = 5;
		public const int MAX_TEXT_LABEL_KIND_SIZE = 72;
		public const int GADGET_OPACITY_MIN = 20;
		public const int MAX_OPACITY = 100;

		#endregion

		#region ================== Variables

		// Original configuration
		private Configuration cfg;
		private SettingsImportResult importresult = SettingsImportResult.None;
		
		// Cached variables
		private bool blackbrowsers;
		private UIThemeKind uitheme;
		private Dictionary<string, string> compilerprograms = new Dictionary<string, string>(StringComparer.Ordinal);
		private Dictionary<RadialTargetKind, List<RadialSlice>> radialrings = NewRadialRings();
		private readonly RecentPrefabs recentprefabs = new RecentPrefabs();
		private int visualfov;
		private float visualmousesensx;
		private float visualmousesensy;
		private int imagebrightness;
		private float doublesidedalpha;
		private float activethingsalpha; //mxd
		private float inactivethingsalpha; //mxd
		private float hiddenthingsalpha; //mxd
		private byte doublesidedalphabyte;
		private float backgroundalpha;
		private bool qualitydisplay;
		private bool testmonsters;
		private int defaultviewmode;
		private bool classicbilinear;
		private bool visualbilinear;
		private int mousespeed;
		private int movespeed;
		private float viewdistance;
		private bool invertyaxis;
		private string screenshotspath; //mxd
		private int autoscrollspeed;
		private int zoomfactor;
		private bool showerrorswindow;
		private bool animatevisualselection;
		private bool visualquickmenu;
		private bool quickmenuoverlay = true;
		private QuickMenuPosition quickmenuposition = QuickMenuPosition.UnderRing;
		private PointF quickmenucustom = QuickMenuOverlayGadget.DEFAULT_CUSTOM;
		private int previousversion;
		private PasteOptions pasteoptions;
		private int clipboardhistorysize = 20;
		private int texturehistorysize = TextureHistory.MAX_CAPACITY;
		private int dockersposition;
		private bool collapsedockers;
		private int dockerswidth;
		private bool toolbarscript;
		private bool toolbarundo;
		private bool toolbarcopy;
		private bool toolbarprefabs;
		private bool toolbarfilter;
		private bool toolbarviewmodes;
		private bool toolbargeometry;
		private bool toolbartesting;
		private bool toolbarmacros;
		private bool toolbarfile;
		private float filteranisotropy;
		private int antialiasingsamples; //mxd
		private bool showtexturesizes;
		private bool radialmenureleasepick = true;
		private List<string> unlockgadgets = new List<string>();
		private bool radialmenupinned;
		private int gadgetopacity = MAX_OPACITY;
		private int radialcentreopacity = MAX_OPACITY;
		private bool hintsmodifieroverlay;
        private bool texturesizesbelow; // [ZZ]
		private bool locatetexturegroup; //mxd
		private bool texturenameclickplacescaret;
		private SplitLineBehavior splitlinebehavior; //mxd
		private MergeGeometryMode mergegeomode; //mxd
		private bool splitjoinedsectors; //mxd
		private bool usehighlight; //mxd
		private bool switchviewmodes; //mxd
		private bool showfps;
		private int[] colordialogcustomcolors;
		private bool autolaunchontest;
		private bool parallelizedlinedefplotting;
		private bool parallelizedvertexplotting;

		//mxd. Script editor settings
		private string scriptfontname;
		private int scriptfontsize;
		private bool scriptfontbold;
		private bool scriptontop;
		private bool scriptautoindent;
		private bool scriptallmanstyle; //mxd
		private bool scriptusetabs; //mxd
		private int scripttabwidth;
		private bool scriptautoclosebrackets; //mxd
		private bool scriptshowlinenumbers; //mxd
		private bool scriptshowfolding; //mxd
		private bool scriptautoshowautocompletion; //mxd

		//mxd. Text labels settings
		private string textlabelfontname;
		private int textlabelfontsize;
		private bool textlabelfontbold;
		private int[] textlabelkindsizes = new int[TEXT_LABEL_KIND_KEYS.Length];
		private int textlabelbackalpha = 100;
		private int linedefthickness = 1;

		//mxd
		private ModelRenderMode gzDrawModelsMode;
		private LightRenderMode gzDrawLightsMode;
		private bool gzDrawFog;
		private bool lightmapPreview;
		private bool gzAnimateTextures = true;
		private bool gzDrawMaterials = true;
		private bool gzDrawSky;
		private bool visualOcclusionCulling = true;
		private bool visualMediumMoveSpeed;
		private int visualMediumMovePercent = VisualMode.MEDIUM_MOVE_PERCENT_DEFAULT;
		private VisualGridMode visualGridMode = VisualGridMode.NONE;
		private VisualMinimapMode visualMinimapMode = VisualMinimapMode.NONE;
		private int visualMinimapRange = VisualMinimap.DEFAULT_RANGE;
		private bool gzToolbarGZDoom;
		private bool gzSynchCameras;
		private EventLinesRenderMode gzShowEventLines; //Remove old Bool variable and replaced with a three-way int to track the three render lines states
		private bool gzOldHighlightMode;
		private int gzMaxDynamicLights;
		private bool gzStretchView;
		private float gzVertexScale2D;
		private bool gzShowVisualVertices;
		private float gzVertexScale3D;
		private string lastUsedConfigName;
		private string lastUsedMapFolder;
		private bool gzMarkExtraFloors;
		private bool enhancedrenderingeffects = true; //mxd
		private int maxRecentFiles;
		private bool autoClearSideTextures;
		private bool storeSelectedEditTab;
		private bool checkforupdates;
		private bool nativefiledialogs;
		private bool visualframechain;
		private int visualminframetime;
		private readonly LightmapBakeSettings lightmapbake = new LightmapBakeSettings();
		private CommentDisplay commentdisplay;
		private bool fixedthingsscale; //mxd
		private bool showrulers;
		private bool rendergrid;
		private bool dynamicgridsize;
		private int ignoredremoterevision;
		private string ignoredforkrelease;
		
		//volte
		private bool classicRendering;
		private bool flatShadeVertices;
		private bool alwaysShowVertices;

		// These are not stored in the configuration, only used at runtime
		private int defaultbrightness;
		private int defaultfloorheight;
		private int defaultceilheight;
		private int defaultthingtype = 1;
		private double defaultthingangle;
		private List<string> defaultthingflags;

		// Autosave
		private bool autosave;
		private int autosavecount;
		private int autosaveinterval;
		
		#endregion

		#region ================== Properties

		internal Configuration Config { get { return cfg; } }
		internal SettingsImportResult ImportResult { get { return importresult; } }
		public bool BlackBrowsers { get { return blackbrowsers; } internal set { blackbrowsers = value; } }
		public UIThemeKind UITheme { get { return uitheme; } internal set { uitheme = value; } }
		public int VisualFOV { get { return visualfov; } internal set { visualfov = value; } }
		public int ImageBrightness { get { return imagebrightness; } internal set { imagebrightness = value; } }
		public float DoubleSidedAlpha { get { return doublesidedalpha; } internal set { doublesidedalpha = value; doublesidedalphabyte = (byte)(doublesidedalpha * 255f); } }
		public byte DoubleSidedAlphaByte { get { return doublesidedalphabyte; } }
		public float ActiveThingsAlpha { get { return activethingsalpha; } internal set { activethingsalpha = value; } } //mxd
		public float InactiveThingsAlpha { get { return inactivethingsalpha; } internal set { inactivethingsalpha = value; } } //mxd
		public float HiddenThingsAlpha { get { return hiddenthingsalpha; } internal set { hiddenthingsalpha = value; } } //mxd
		public float BackgroundAlpha { get { return backgroundalpha; } internal set { backgroundalpha = value; } }
		public float VisualMouseSensX { get { return visualmousesensx; } internal set { visualmousesensx = value; } }
		public float VisualMouseSensY { get { return visualmousesensy; } internal set { visualmousesensy = value; } }
		public bool QualityDisplay { get { return qualitydisplay; } internal set { qualitydisplay = value; } }
		public bool TestMonsters { get { return testmonsters; } internal set { testmonsters = value; } }
		public int DefaultViewMode { get { return defaultviewmode; } internal set { defaultviewmode = value; } }
		public bool ClassicBilinear { get { return classicbilinear; } internal set { classicbilinear = value; } }
		public bool VisualBilinear { get { return visualbilinear; } internal set { visualbilinear = value; } }
		public int MouseSpeed { get { return mousespeed; } internal set { mousespeed = value; } }
		public int MoveSpeed { get { return movespeed; } internal set { movespeed = value; } }
		public float ViewDistance { get { return viewdistance; } internal set { viewdistance = value; } }
		public bool InvertYAxis { get { return invertyaxis; } internal set { invertyaxis = value; } }
		public int AutoScrollSpeed { get { return autoscrollspeed; } internal set { autoscrollspeed = value; } }
		public int ZoomFactor { get { return zoomfactor; } internal set { zoomfactor = value; } }
		public bool ShowErrorsWindow { get { return showerrorswindow; } internal set { showerrorswindow = value; } }
		public bool AnimateVisualSelection { get { return animatevisualselection; } internal set { animatevisualselection = value; } }
		public bool VisualQuickMenu { get { return visualquickmenu; } internal set { visualquickmenu = value; } }
		public bool QuickMenuOverlay { get { return quickmenuoverlay; } internal set { quickmenuoverlay = value; } }
		internal QuickMenuPosition QuickMenuPosition { get { return quickmenuposition; } set { quickmenuposition = value; } }
		// Where the strip was dragged: fractions of the view for the box's centre X and top Y
		internal PointF QuickMenuCustom { get { return quickmenucustom; } set { quickmenucustom = ClampQuickMenuCustom(value); } }
		internal string ScreenshotsPath { get { return screenshotspath; } set { screenshotspath = value; } } //mxd
		internal int PreviousVersion { get { return previousversion; } }
		internal PasteOptions PasteOptions { get { return pasteoptions; } set { pasteoptions = value; } }
		public int ClipboardHistorySize
		{
			get { return clipboardhistorysize; }
			set
			{
				clipboardhistorysize = Math.Max(0, Math.Min(100, value));
				if(General.ClipboardHistory != null) General.ClipboardHistory.Capacity = clipboardhistorysize;
			}
		}
		public int TextureHistorySize
		{
			get { return texturehistorysize; }
			set
			{
				texturehistorysize = Math.Max(0, Math.Min(TextureHistory.MAX_CAPACITY, value));
				if(General.Map != null && General.Map.TextureHistory != null) General.Map.TextureHistory.Capacity = texturehistorysize;
			}
		}
		public int DockersPosition { get { return dockersposition; } internal set { dockersposition = value; } }
		public bool CollapseDockers { get { return collapsedockers; } internal set { collapsedockers = value; } }
		public int DockersWidth { get { return dockerswidth; } internal set { dockerswidth = value; } }
		public bool ToolbarScript { get { return toolbarscript; } internal set { toolbarscript = value; } }
		public bool ToolbarUndo { get { return toolbarundo; } internal set { toolbarundo = value; } }
		public bool ToolbarCopy { get { return toolbarcopy; } internal set { toolbarcopy = value; } }
		public bool ToolbarPrefabs { get { return toolbarprefabs; } internal set { toolbarprefabs = value; } }
		public bool ToolbarFilter { get { return toolbarfilter; } internal set { toolbarfilter = value; } }
		public bool ToolbarViewModes { get { return toolbarviewmodes; } internal set { toolbarviewmodes = value; } }
		public bool ToolbarGeometry { get { return toolbargeometry; } internal set { toolbargeometry = value; } }
		public bool ToolbarTesting { get { return toolbartesting; } internal set { toolbartesting = value; } }
		public bool ToolbarMacros { get { return toolbarmacros; } internal set { toolbarmacros = value; } }
		public bool ToolbarFile { get { return toolbarfile; } internal set { toolbarfile = value; } }
		public float FilterAnisotropy { get { return filteranisotropy; } internal set { filteranisotropy = value; } }
		public int AntiAliasingSamples { get { return antialiasingsamples; } internal set { antialiasingsamples = value; } } //mxd
		public bool ShowTextureSizes { get { return showtexturesizes; } internal set { showtexturesizes = value; } }
		public bool RadialMenuReleasePick { get { return radialmenureleasepick; } internal set { radialmenureleasepick = value; } }
		public bool RadialMenuPinned { get { return radialmenupinned; } internal set { radialmenupinned = value; } }
		public int GadgetOpacity { get { return gadgetopacity; } internal set { gadgetopacity = ClampOpacity(value, GADGET_OPACITY_MIN); } }
		public int RadialCentreOpacity { get { return radialcentreopacity; } internal set { radialcentreopacity = ClampOpacity(value, 0); } }
		public bool HintsModifierOverlay { get { return hintsmodifieroverlay; } internal set { hintsmodifieroverlay = value; } }
        public bool TextureSizesBelow { get { return texturesizesbelow; } internal set { texturesizesbelow = value; } }
		public bool LocateTextureGroup { get { return locatetexturegroup; } internal set { locatetexturegroup = value; } } //mxd
		public bool TextureNameClickPlacesCaret { get { return texturenameclickplacescaret; } internal set { texturenameclickplacescaret = value; } }
		public SplitLineBehavior SplitLineBehavior { get { return splitlinebehavior; } set { splitlinebehavior = value; } } //mxd
		public MergeGeometryMode MergeGeometryMode { get { return mergegeomode; } internal set { mergegeomode = value; } } //mxd
		public bool SplitJoinedSectors { get { return splitjoinedsectors; } internal set { splitjoinedsectors = value; } } //mxd
		public bool ShowFPS { get { return showfps; } internal set { showfps = value; } }
		public int[] ColorDialogCustomColors { get { return colordialogcustomcolors; } internal set { colordialogcustomcolors = value; } }
		public bool AutoLaunchOnTest { get { return autolaunchontest; } internal set { autolaunchontest = value; } }
		public bool ParallelizedLinedefPlotting { get { return parallelizedlinedefplotting; } internal set { parallelizedlinedefplotting = value; } }
		public bool ParallelizedVertexPlotting { get { return parallelizedvertexplotting; } internal set { parallelizedvertexplotting = value; } }

		//mxd. Highlight mode
		public bool UseHighlight
		{ 
			get { return usehighlight; } 
			set
			{
				usehighlight = value;
				General.Map.Renderer3D.ShowSelection = General.Settings.UseHighlight;
				General.Map.Renderer3D.ShowHighlight = General.Settings.UseHighlight;
			} 
		}

		public bool SwitchViewModes { get { return switchviewmodes; } set { switchviewmodes = value; } } //mxd

		//mxd. Script editor settings
		public string ScriptFontName { get { return scriptfontname; } internal set { scriptfontname = value; } }
		public int ScriptFontSize { get { return scriptfontsize; } internal set { scriptfontsize = value; } }
		public bool ScriptFontBold { get { return scriptfontbold; } internal set { scriptfontbold = value; } }
		public bool ScriptOnTop { get { return scriptontop; } internal set { scriptontop = value; } }
		public bool ScriptAutoIndent { get { return scriptautoindent; } internal set { scriptautoindent = value; } }
		public bool ScriptAllmanStyle { get { return scriptallmanstyle; } internal set { scriptallmanstyle = value; } } //mxd
		public bool ScriptUseTabs { get { return scriptusetabs; } internal set { scriptusetabs = value; } } //mxd
		public int ScriptTabWidth { get { return scripttabwidth; } internal set { scripttabwidth = value; } }
		public bool ScriptAutoCloseBrackets { get { return scriptautoclosebrackets; } internal set { scriptautoclosebrackets = value; } } //mxd
		public bool ScriptShowLineNumbers { get { return scriptshowlinenumbers; } internal set { scriptshowlinenumbers = value; } } //mxd
		public bool ScriptShowFolding { get { return scriptshowfolding; } internal set { scriptshowfolding = value; } } //mxd
		public bool ScriptAutoShowAutocompletion { get { return scriptautoshowautocompletion; } internal set { scriptautoshowautocompletion = value; } } //mxd

		//mxd. Text labels settings
		public string TextLabelFontName { get { return textlabelfontname; } internal set { textlabelfontname = value; } }
		public int TextLabelFontSize { get { return textlabelfontsize; } internal set { textlabelfontsize = value; } }
		public bool TextLabelFontBold { get { return textlabelfontbold; } internal set { textlabelfontbold = value; } }
		public int TextLabelBackAlpha { get { return textlabelbackalpha; } internal set { textlabelbackalpha = General.Clamp(value, 0, 100); } }
		public int LinedefThickness { get { return linedefthickness; } internal set { linedefthickness = General.Clamp(value, 1, MAX_LINEDEF_THICKNESS); } }

		//mxd 
		public ModelRenderMode GZDrawModelsMode { get { return gzDrawModelsMode; } internal set { gzDrawModelsMode = value; } }
		public LightRenderMode GZDrawLightsMode { get { return gzDrawLightsMode; } internal set { gzDrawLightsMode = value; } }
		public bool GZDrawFog { get { return gzDrawFog; } internal set { gzDrawFog = value; } }
		public bool LightmapPreview { get { return lightmapPreview; } internal set { lightmapPreview = value; } }
		public bool GZAnimateTextures { get { return gzAnimateTextures; } internal set { gzAnimateTextures = value; } }
		public bool GZDrawMaterials { get { return gzDrawMaterials; } internal set { gzDrawMaterials = value; } }
		public bool GZDrawSky { get { return gzDrawSky; } internal set { gzDrawSky = value; } }
		public bool VisualOcclusionCulling { get { return visualOcclusionCulling; } internal set { visualOcclusionCulling = value; } }
		public bool VisualMediumMoveSpeed { get { return visualMediumMoveSpeed; } internal set { visualMediumMoveSpeed = value; } }
		public int VisualMediumMovePercent { get { return visualMediumMovePercent; } internal set { visualMediumMovePercent = value; } }
		public VisualGridMode VisualGridMode { get { return visualGridMode; } internal set { visualGridMode = value; } }
		public VisualMinimapMode VisualMinimapMode { get { return visualMinimapMode; } internal set { visualMinimapMode = value; } }
		public int VisualMinimapRange { get { return visualMinimapRange; } internal set { visualMinimapRange = VisualMinimap.ClampRange(value); } }
		public bool GZToolbarGZDoom { get { return gzToolbarGZDoom; } internal set { gzToolbarGZDoom = value; } }
		public bool GZSynchCameras { get { return gzSynchCameras; } internal set { gzSynchCameras = value; } }
		public EventLinesRenderMode GZShowEventLines { get { return gzShowEventLines; } internal set { gzShowEventLines = value; } } //Changing the property from Bool to capture the three-states of the new event lines render
		public bool GZOldHighlightMode { get { return gzOldHighlightMode; } internal set { gzOldHighlightMode = value; } }
		public int GZMaxDynamicLights { get { return gzMaxDynamicLights; } internal set { gzMaxDynamicLights = value; } }
		public bool GZStretchView { get { return gzStretchView; } internal set { gzStretchView = value; } }
		public float GZVertexScale2D { get { return gzVertexScale2D; } internal set { gzVertexScale2D = value; } }
		public bool GZShowVisualVertices { get { return gzShowVisualVertices; } internal set { gzShowVisualVertices = value; } }
		public float GZVertexScale3D { get { return gzVertexScale3D; } internal set { gzVertexScale3D = value; } }
		public string LastUsedConfigName { get { return lastUsedConfigName; } internal set { lastUsedConfigName = value; } }
		public string LastUsedMapFolder { get { return lastUsedMapFolder; } internal set { lastUsedMapFolder = value; } }
		public bool GZMarkExtraFloors { get { return gzMarkExtraFloors; } internal set { gzMarkExtraFloors = value; } }
		public bool EnhancedRenderingEffects { get { return enhancedrenderingeffects; } set { enhancedrenderingeffects = value; } } //mxd
		public int MaxRecentFiles { get { return maxRecentFiles; } internal set { maxRecentFiles = General.Clamp(value, 8, 25); } }
		public bool AutoClearSidedefTextures { get { return autoClearSideTextures; } internal set { autoClearSideTextures = value; } }
		public bool StoreSelectedEditTab { get { return storeSelectedEditTab; } internal set { storeSelectedEditTab = value; } }
		internal bool CheckForUpdates { get { return checkforupdates; } set { checkforupdates = value; } } //mxd
		internal bool NativeFileDialogs { get { return nativefiledialogs; } set { nativefiledialogs = value; } }
		internal bool VisualFrameChain { get { return visualframechain; } set { visualframechain = value; } }
		internal int VisualMinFrameTime { get { return visualminframetime; } set { visualminframetime = value; } }
		internal LightmapBakeSettings LightmapBake { get { return lightmapbake; } }
		internal Dictionary<string, string> CompilerPrograms { get { return compilerprograms; } }

		// Radial menu rings the user changed; a null entry uses the shipped defaults
		public Dictionary<RadialTargetKind, List<RadialSlice>> RadialRings { get { return radialrings; } }
		// Prefab files last inserted or saved, shared by all maps
		public RecentPrefabs RecentPrefabs { get { return recentprefabs; } }
		public bool RenderComments { get { return commentdisplay != CommentDisplay.Off; } } //mxd
		public CommentDisplay CommentDisplay { get { return commentdisplay; } internal set { commentdisplay = value; } }
		public bool FixedThingsScale { get { return fixedthingsscale; } internal set { fixedthingsscale = value; } } //mxd
		public bool ShowRulers { get { return showrulers; } internal set { showrulers = value; } }
		public bool RenderGrid { get { return rendergrid; } internal set { rendergrid = value; } } //mxd
		public bool DynamicGridSize { get { return dynamicgridsize; } internal set { dynamicgridsize = value; } } //mxd
		internal int IgnoredRemoteRevision { get { return ignoredremoterevision; } set { ignoredremoterevision = value; } } //mxd
		internal string IgnoredForkRelease { get { return ignoredforkrelease; } set { ignoredforkrelease = value; } }
		
		//volte
		public bool ClassicRendering { get { return classicRendering; } internal set { classicRendering = value; } }

		public bool FlatShadeVertices {  get { return flatShadeVertices; } internal set { flatShadeVertices = value;  } }

		public bool AlwaysShowVertices {  get { return alwaysShowVertices; } internal set { alwaysShowVertices = value; } }

		//mxd. Left here for compatibility reasons...
		public string DefaultTexture { get { return General.Map != null ? General.Map.Options.DefaultWallTexture : "-"; } set { if(General.Map != null) General.Map.Options.DefaultWallTexture = value; } }
		public string DefaultFloorTexture { get { return General.Map != null ? General.Map.Options.DefaultFloorTexture : "-"; } set { if(General.Map != null) General.Map.Options.DefaultFloorTexture = value; } }
		public string DefaultCeilingTexture { get { return General.Map != null ? General.Map.Options.DefaultCeilingTexture : "-"; } set { if(General.Map != null) General.Map.Options.DefaultCeilingTexture = value; } }
		public int DefaultBrightness { get { return defaultbrightness; } set { defaultbrightness = value; } }
		public int DefaultFloorHeight { get { return defaultfloorheight; } set { defaultfloorheight = value; } }
		public int DefaultCeilingHeight { get { return defaultceilheight; } set { defaultceilheight = value; } }

		public int DefaultThingType { get { return defaultthingtype; } set { defaultthingtype = value; } }
		public double DefaultThingAngle { get { return defaultthingangle; } set { defaultthingangle = value; } }

		// Autosave
		public bool Autosave { get { return autosave; } internal set { autosave = value; } }
		public int AutosaveCount { get { return autosavecount; } internal set { autosavecount = value; } }
		public int AutosaveInterval { get { return autosaveinterval; } internal set { autosaveinterval = value; } }

		#endregion

		#region ================== Constructor / Disposer

		// Constructor
		internal ProgramConfiguration()
		{
			// We have no destructor
			GC.SuppressFinalize(this);
			defaultthingflags = new List<string>();
			pasteoptions = new PasteOptions();
		}

		#endregion

		#region ================== Loading / Saving

		// This loads the program configuration
		internal bool Load(string cfgfilepathname, string defaultfilepathname, string legacyfilepathname, bool applyimport = false)
		{
			// First parse it
			if(Read(cfgfilepathname, defaultfilepathname, legacyfilepathname, applyimport))
			{
				// Read the cache variables
				blackbrowsers = cfg.ReadSetting("blackbrowsers", true);
				uitheme = ReadUITheme(cfg);
				compilerprograms = ReadCompilerOverrides(cfg);
				radialrings = ReadRadialRings(cfg);
				radialmenureleasepick = ReadRadialMenuReleasePick(cfg);
				unlockgadgets = ReadUnlockGadgets(cfg);
				radialmenupinned = ReadRadialMenuPinned(cfg);
				gadgetopacity = ReadGadgetOpacity(cfg);
				radialcentreopacity = ReadRadialCentreOpacity(cfg);
				recentprefabs.Read(cfg);
				visualfov = cfg.ReadSetting("visualfov", 80);
				visualmousesensx = cfg.ReadSetting("visualmousesensx", 40f);
				visualmousesensy = cfg.ReadSetting("visualmousesensy", 40f);
				imagebrightness = cfg.ReadSetting("imagebrightness", 3);
				doublesidedalpha = cfg.ReadSetting("doublesidedalpha", 0.4f);
				doublesidedalphabyte = (byte)(doublesidedalpha * 255f);
				activethingsalpha = cfg.ReadSetting("activethingsalpha", Presentation.THINGS_ALPHA); //mxd
				inactivethingsalpha = cfg.ReadSetting("inactivethingsalpha", Presentation.THINGS_BACK_ALPHA); //mxd
				hiddenthingsalpha = cfg.ReadSetting("hiddenthingsalpha", Presentation.THINGS_HIDDEN_ALPHA); //mxd
				backgroundalpha = cfg.ReadSetting("backgroundalpha", 1.0f);
				qualitydisplay = cfg.ReadSetting("qualitydisplay", true);
				testmonsters = cfg.ReadSetting("testmonsters", true);
				defaultviewmode = cfg.ReadSetting("defaultviewmode", (int)ViewMode.Normal);
				classicbilinear = cfg.ReadSetting("classicbilinear", false);
				visualbilinear = cfg.ReadSetting("visualbilinear", false);
				mousespeed = cfg.ReadSetting("mousespeed", 100);
				movespeed = cfg.ReadSetting("movespeed", 100);
				viewdistance = cfg.ReadSetting("viewdistance", 3000.0f);
				invertyaxis = cfg.ReadSetting("invertyaxis", false);
				screenshotspath = cfg.ReadSetting("screenshotspath", General.DefaultScreenshotsPath); //mxd
				autoscrollspeed = cfg.ReadSetting("autoscrollspeed", 0);
				zoomfactor = cfg.ReadSetting("zoomfactor", 3);
				showerrorswindow = cfg.ReadSetting("showerrorswindow", true);
				animatevisualselection = cfg.ReadSetting("animatevisualselection", true);
				visualquickmenu = cfg.ReadSetting("visualquickmenu", false);
				quickmenuoverlay = ReadQuickMenuOverlay(cfg);
				quickmenuposition = ReadQuickMenuPosition(cfg);
				quickmenucustom = ReadQuickMenuCustom(cfg);
				previousversion = cfg.ReadSetting("currentversion", 0);
				dockersposition = cfg.ReadSetting("dockersposition", 1);
				collapsedockers = cfg.ReadSetting("collapsedockers", false);
				dockerswidth = cfg.ReadSetting("dockerswidth", 300);
				pasteoptions.ReadConfiguration(cfg, "pasteoptions");
				ClipboardHistorySize = cfg.ReadSetting("clipboardhistorysize", 20);
				TextureHistorySize = cfg.ReadSetting("texturehistorysize", TextureHistory.MAX_CAPACITY);
				toolbarscript = cfg.ReadSetting("toolbarscript", true);
				toolbarundo = cfg.ReadSetting("toolbarundo", true);
				toolbarcopy = cfg.ReadSetting("toolbarcopy", true);
				toolbarprefabs = cfg.ReadSetting("toolbarprefabs", true);
				toolbarfilter = cfg.ReadSetting("toolbarfilter", true);
				toolbarviewmodes = cfg.ReadSetting("toolbarviewmodes", true);
				toolbargeometry = cfg.ReadSetting("toolbargeometry", true);
				toolbartesting = cfg.ReadSetting("toolbartesting", true);
				toolbarmacros = cfg.ReadSetting("toolbarmacros", true);
				toolbarfile = cfg.ReadSetting("toolbarfile", true);
				filteranisotropy = General.Clamp(cfg.ReadSetting("filteranisotropy", 16.0f), 1.0f, 16.0f);
				antialiasingsamples = General.Clamp(cfg.ReadSetting("antialiasingsamples", 4), 0, 8) / 2 * 2; //mxd
				showtexturesizes = cfg.ReadSetting("showtexturesizes", true);
				hintsmodifieroverlay = cfg.ReadSetting("hintsmodifieroverlay", true);
                texturesizesbelow = cfg.ReadSetting("texturesizesbelow", false); // [ZZ]
                locatetexturegroup = cfg.ReadSetting("locatetexturegroup", true); //mxd
				texturenameclickplacescaret = cfg.ReadSetting("texturenameclickplacescaret", false);
				splitlinebehavior = (SplitLineBehavior)General.Clamp(cfg.ReadSetting("splitlinebehavior", 0), 0, Enum.GetValues(typeof(SplitLineBehavior)).Length - 1); //mxd
				mergegeomode = (MergeGeometryMode)General.Clamp(cfg.ReadSetting("mergegeometrymode", (int)MergeGeometryMode.REPLACE), 0, Enum.GetValues(typeof(MergeGeometryMode)).Length - 1); //mxd
				splitjoinedsectors = cfg.ReadSetting("splitjoinedsectors", true); //mxd
				usehighlight = cfg.ReadSetting("usehighlight", true); //mxd
				switchviewmodes = cfg.ReadSetting("switchviewmodes", false); //mxd
				showfps = cfg.ReadSetting("showfps", false);
				autolaunchontest = cfg.ReadSetting("autolaunchontest", false);
				parallelizedlinedefplotting = cfg.ReadSetting("parallelizedlinedefplotting", true);
				parallelizedvertexplotting = cfg.ReadSetting("parallelizedvertexplotting", false);

				//mxd. Script editor
				scriptfontname = cfg.ReadSetting("scriptfontname", "Courier New");
				scriptfontsize = cfg.ReadSetting("scriptfontsize", 10);
				scriptfontbold = cfg.ReadSetting("scriptfontbold", false);
				scriptontop = cfg.ReadSetting("scriptontop", true);
				scriptautoindent = cfg.ReadSetting("scriptautoindent", true);
				scriptallmanstyle = cfg.ReadSetting("scriptallmanstyle", false);
				scriptusetabs = cfg.ReadSetting("scriptusetabs", true);
				scripttabwidth = cfg.ReadSetting("scripttabwidth", 4);
				scriptautoclosebrackets = cfg.ReadSetting("scriptautoclosebrackets", true);
				scriptshowlinenumbers = cfg.ReadSetting("scriptshowlinenumbers", true);
				scriptshowfolding = cfg.ReadSetting("scriptshowfolding", true);
				scriptautoshowautocompletion = cfg.ReadSetting("scriptautoshowautocompletion", true);

				//mxd. Text labels
				textlabelfontname = cfg.ReadSetting("textlabelfontname", "Microsoft Sans Serif");
				textlabelfontsize = cfg.ReadSetting("textlabelfontsize", 10);
				textlabelfontbold = cfg.ReadSetting("textlabelfontbold", false);
				for(int i = 1; i < TEXT_LABEL_KIND_KEYS.Length; i++)
					SetTextLabelKindSize((TextLabelKind)i, cfg.ReadSetting("textlabelsize." + TEXT_LABEL_KIND_KEYS[i], 0));
				TextLabelBackAlpha = cfg.ReadSetting("textlabelbackalpha", 100);
				LinedefThickness = cfg.ReadSetting("linedefthickness", 1);

				//mxd 
				gzDrawModelsMode = (ModelRenderMode)cfg.ReadSetting("gzdrawmodels", (int)ModelRenderMode.ALL);
				gzDrawLightsMode = (LightRenderMode)cfg.ReadSetting("gzdrawlights", (int)LightRenderMode.ALL);
				gzDrawFog = cfg.ReadSetting("gzdrawfog", true);
				lightmapPreview = cfg.ReadSetting("lightmappreview", true);
				gzAnimateTextures = cfg.ReadSetting("gzanimatetextures", true);
				gzDrawMaterials = cfg.ReadSetting("gzdrawmaterials", true);
				gzDrawSky = cfg.ReadSetting("gzdrawsky", true);
				visualOcclusionCulling = cfg.ReadSetting("visualocclusionculling", true);
				visualMediumMoveSpeed = cfg.ReadSetting("visualmediummovespeed", false);
				visualMediumMovePercent = General.Clamp(cfg.ReadSetting("visualmediummovepercent", VisualMode.MEDIUM_MOVE_PERCENT_DEFAULT),
					VisualMode.MEDIUM_MOVE_PERCENT_MIN, VisualMode.MEDIUM_MOVE_PERCENT_MAX);
				visualGridMode = (VisualGridMode)General.Clamp(cfg.ReadSetting("visualgridmode", (int)VisualGridMode.NONE), (int)VisualGridMode.NONE, (int)VisualGridMode.ALL);
				visualMinimapMode = (VisualMinimapMode)General.Clamp(cfg.ReadSetting("visualminimapmode", (int)VisualMinimapMode.NONE), (int)VisualMinimapMode.NONE, (int)VisualMinimapMode.FOLLOW);
				visualMinimapRange = VisualMinimap.ClampRange(cfg.ReadSetting("visualminimaprange", VisualMinimap.DEFAULT_RANGE));
				gzToolbarGZDoom = cfg.ReadSetting("gztoolbargzdoom", true);
				gzSynchCameras = cfg.ReadSetting("gzsynchcameras", true);
				gzShowEventLines = (EventLinesRenderMode)cfg.ReadSetting("gzshoweventlines", (int)EventLinesRenderMode.HIGHLIGHT); //Default to original Highlight render lines behaviour for fresh install, and also provide backwards compatibility for previous configs
				gzOldHighlightMode = cfg.ReadSetting("gzoldhighlightmode", false);
				gzMaxDynamicLights = cfg.ReadSetting("gzmaxdynamiclights", 16);
				gzStretchView = cfg.ReadSetting("gzstretchview", true);
				gzVertexScale2D = cfg.ReadSetting("gzvertexscale2d", 1.0f);
				gzShowVisualVertices = cfg.ReadSetting("gzshowvisualvertices", true);
				gzVertexScale3D = cfg.ReadSetting("gzvertexscale3d", 1.0f);
				lastUsedConfigName = cfg.ReadSetting("lastusedconfigname", "");
				lastUsedMapFolder = cfg.ReadSetting("lastusedmapfolder", "");
				gzMarkExtraFloors = cfg.ReadSetting("gzmarkextrafloors", true);
				maxRecentFiles = cfg.ReadSetting("maxrecentfiles", 8);
				autoClearSideTextures = cfg.ReadSetting("autoclearsidetextures", true);
				storeSelectedEditTab = cfg.ReadSetting("storeselectededittab", true);
				checkforupdates = cfg.ReadSetting("checkforupdates", true); //mxd
				nativefiledialogs = cfg.ReadSetting("nativefiledialogs", true);
				visualframechain = cfg.ReadSetting("visualframechain", true);
				visualminframetime = General.Clamp(cfg.ReadSetting("visualminframetime", FrameChain.DEFAULT_MIN_FRAME_MS), 1, FrameChain.MAX_MIN_FRAME_MS);
				lightmapbake.BakerPath = cfg.ReadSetting("lightmapbaker.path", "");
				lightmapbake.TextureSize = cfg.ReadSetting("lightmapbaker.texturesize", LightmapBakeSettings.DEFAULT_TEXTURE_SIZE);
				if(Array.IndexOf(LightmapBakeSettings.TEXTURE_SIZES, lightmapbake.TextureSize) < 0) lightmapbake.TextureSize = LightmapBakeSettings.DEFAULT_TEXTURE_SIZE;
				lightmapbake.Threads = Math.Max(0, cfg.ReadSetting("lightmapbaker.threads", 0));
				lightmapbake.CpuOnly = cfg.ReadSetting("lightmapbaker.cpuonly", false);
				lightmapbake.Quality.SampleScale = General.Clamp(cfg.ReadSetting("lightmapbaker.samplescale", 1.0f), 0.25f, 16f);
				lightmapbake.Quality.Samples = General.Clamp(cfg.ReadSetting("lightmapbaker.samples", 256), 1, 4096);
				lightmapbake.Quality.BounceSamples = General.Clamp(cfg.ReadSetting("lightmapbaker.bouncesamples", 2048), 1, 65536);
				foreach(DictionaryEntry entry in cfg.ReadSetting("lightmapbaker.cost", new Hashtable()))
				{
					// Stored in microseconds, which the configuration writes without an exponent
					float micro;
					try { micro = Convert.ToSingle(entry.Value, CultureInfo.InvariantCulture); }
					catch(Exception e) when(e is FormatException || e is InvalidCastException || e is OverflowException) { continue; }
					if(micro > 0 && !float.IsInfinity(micro)) lightmapbake.Cost[entry.Key.ToString()] = micro / 1e6;
				}
				commentdisplay = ReadCommentDisplay(cfg);
				fixedthingsscale = cfg.ReadSetting("fixedthingsscale", false); //mxd
				showrulers = cfg.ReadSetting("showrulers", true);
				rendergrid = cfg.ReadSetting("rendergrid", true); //mxd
				dynamicgridsize = cfg.ReadSetting("dynamicgridsize", true); //mxd
				ignoredremoterevision = cfg.ReadSetting("ignoredremoterevision", 0); //mxd
				ignoredforkrelease = cfg.ReadSetting("ignoredforkrelease", "");

				// volte
				classicRendering = cfg.ReadSetting("classicrendering", false);
				alwaysShowVertices = cfg.ReadSetting("alwaysshowvertices", true);
				flatShadeVertices = cfg.ReadSetting("flatshadevertices", false);

				//mxd. Sector defaults
				defaultceilheight = cfg.ReadSetting("defaultceilheight", 128);
				defaultfloorheight = cfg.ReadSetting("defaultfloorheight", 0);
				defaultbrightness = cfg.ReadSetting("defaultbrightness", 192);

				// Color dialog custom colors
				colordialogcustomcolors = new int[16] { 16777215, 16777215, 16777215, 16777215, 16777215, 16777215, 16777215, 16777215, 16777215, 16777215, 16777215, 16777215, 16777215, 16777215, 16777215, 16777215 }; // White
				IDictionary colordict = cfg.ReadSetting("colordialogcustomcolors", new Hashtable());
				foreach (DictionaryEntry de in colordict)
				{
					string colornum = Regex.Match(de.Key.ToString(), @"^color(\d+)$").Groups[1].Value;
					if (string.IsNullOrEmpty(colornum))
						continue;

					try
					{
						int colorid = Convert.ToInt32(colornum, CultureInfo.InvariantCulture);
						int colorval = Convert.ToInt32(de.Value.ToString(), CultureInfo.InvariantCulture);
						if (colorid >= 0 && colorid < 16)
							colordialogcustomcolors[colorid] = colorval;

					}
					catch (FormatException)
					{
						// Do nothing
					}
				}

				// Autosave
				autosave = cfg.ReadSetting("autosave", true);
				autosavecount = cfg.ReadSetting("autosavecount", 5);
				autosaveinterval = cfg.ReadSetting("autosaveinterval", 5);

				// Success
				return true;
			}
			// Failed
			return false;
		}

		// A missing or unknown value reads as "system", and is saved back as "system"
		internal static UIThemeKind ReadUITheme(Configuration config)
		{
			string value = config.ReadSetting("uitheme", "system");
			if(string.Equals(value, "light", StringComparison.OrdinalIgnoreCase)) return UIThemeKind.Light;
			UIPalette palette = UIPalette.ForId(value);
			return palette != null ? palette.Kind : UIThemeKind.System;
		}

		internal static void WriteUITheme(Configuration config, UIThemeKind kind)
		{
			UIPalette palette = UIPalette.For(kind);
			string value = palette != null ? palette.Id : kind == UIThemeKind.Light ? "light" : "system";
			config.WriteSetting("uitheme", value);
		}

		// compileroverrides { <compiler name> { program = "<path>"; } }; anything else is skipped
		internal static Dictionary<string, string> ReadCompilerOverrides(Configuration config)
		{
			Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.Ordinal);
			IDictionary entries = config.ReadSettingObject("compileroverrides", null) as IDictionary;
			if(entries == null) return result;
			foreach(DictionaryEntry de in entries)
			{
				IDictionary entry = de.Value as IDictionary;
				string program = (entry != null && entry.Contains("program")) ? entry["program"] as string : null;
				if(program == null)
				{
					General.WriteLogLine("Ignoring compiler override \"" + de.Key + "\": expected { program = \"...\"; }");
					continue;
				}
				if(program.Length > 0) result[de.Key.ToString()] = program;
			}
			return result;
		}

		internal static Dictionary<RadialTargetKind, List<RadialSlice>> NewRadialRings()
		{
			Dictionary<RadialTargetKind, List<RadialSlice>> result = new Dictionary<RadialTargetKind, List<RadialSlice>>();
			foreach(RadialTargetKind kind in RadialMenuSettings.Kinds) result[kind] = null;
			return result;
		}

		internal static Dictionary<RadialTargetKind, List<RadialSlice>> ReadRadialRings(Configuration config)
		{
			Dictionary<RadialTargetKind, List<RadialSlice>> result = NewRadialRings();
			foreach(RadialTargetKind kind in RadialMenuSettings.Kinds) result[kind] = RadialMenuSettings.ReadRing(config, kind);
			return result;
		}

		// Top level, outside the radialmenu block, which holds only changed rings
		internal static bool ReadRadialMenuReleasePick(Configuration config)
		{
			return config.ReadSetting("radialmenureleasepick", true);
		}

		internal static void WriteRadialMenuReleasePick(Configuration config, bool value)
		{
			config.WriteSetting("radialmenureleasepick", value);
		}

		// Visual mode: the gadget ids Unlock Cursor shows (MainForm's UnlockGadgets rows). The old bool radialmenuonunlock,
		// present only when an older build or an old export wrote it, adds "ring"
		internal static List<string> ReadUnlockGadgets(Configuration config)
		{
			List<string> ids = new List<string>();
			foreach(string part in config.ReadSetting("unlockgadgets", string.Empty).Split(','))
			{
				string id = part.Trim();
				if(id.Length > 0 && !ids.Contains(id)) ids.Add(id);
			}
			if(config.ReadSetting("radialmenuonunlock", false) && !ids.Contains("ring")) ids.Add("ring");
			return ids;
		}

		// Unknown ids are kept, so a gadget a later build adds keeps its tick
		internal static void WriteUnlockGadgets(Configuration config, IEnumerable<string> ids)
		{
			config.WriteSetting("unlockgadgets", string.Join(",", ids));
			config.DeleteSetting("radialmenuonunlock");
		}

		public bool UnlockShows(string id) { return unlockgadgets.Contains(id); }

		internal void SetUnlockShows(string id, bool on)
		{
			if(on && !unlockgadgets.Contains(id)) unlockgadgets.Add(id);
			else if(!on) unlockgadgets.Remove(id);
		}

		// Visual mode: with the cursor unlocked the ring stays on the view (a gadget) instead of a one-pick popup
		internal static bool ReadRadialMenuPinned(Configuration config) { return config.ReadSetting("radialmenupinned", false); }

		internal static void WriteRadialMenuPinned(Configuration config, bool value) { config.WriteSetting("radialmenupinned", value); }

		// Visual mode: the pinned quick menu strip is drawn over the view (at QuickMenuPosition) instead of docked below it
		internal static bool ReadQuickMenuOverlay(Configuration config) { return config.ReadSetting("quickmenuoverlay", true); }

		internal static void WriteQuickMenuOverlay(Configuration config, bool value) { config.WriteSetting("quickmenuoverlay", value); }

		// Where the strip over the view goes; an unknown number reads as under the ring
		internal static QuickMenuPosition ReadQuickMenuPosition(Configuration config)
		{
			int value = config.ReadSetting("quickmenuposition", (int)QuickMenuPosition.UnderRing);
			return Enum.IsDefined(typeof(QuickMenuPosition), value) ? (QuickMenuPosition)value : QuickMenuPosition.UnderRing;
		}

		internal static void WriteQuickMenuPosition(Configuration config, QuickMenuPosition value) { config.WriteSetting("quickmenuposition", (int)value); }

		internal static PointF ReadQuickMenuCustom(Configuration config)
		{
			return ClampQuickMenuCustom(new PointF(config.ReadSetting("quickmenux", QuickMenuOverlayGadget.DEFAULT_CUSTOM.X), config.ReadSetting("quickmenuy", QuickMenuOverlayGadget.DEFAULT_CUSTOM.Y)));
		}

		internal static void WriteQuickMenuCustom(Configuration config, PointF value)
		{
			PointF clamped = ClampQuickMenuCustom(value);
			config.WriteSetting("quickmenux", clamped.X);
			config.WriteSetting("quickmenuy", clamped.Y);
		}

		private static PointF ClampQuickMenuCustom(PointF value)
		{
			return new PointF(QuickMenuOverlayGadget.Clamp01(value.X, QuickMenuOverlayGadget.DEFAULT_CUSTOM.X), QuickMenuOverlayGadget.Clamp01(value.Y, QuickMenuOverlayGadget.DEFAULT_CUSTOM.Y));
		}

		// Percent opacity of gadgets floating over the map (the ring's wedges, the texture palette's background)
		internal static int ReadGadgetOpacity(Configuration config) { return ClampOpacity(config.ReadSetting("gadgetopacity", MAX_OPACITY), GADGET_OPACITY_MIN); }

		internal static void WriteGadgetOpacity(Configuration config, int value) { config.WriteSetting("gadgetopacity", ClampOpacity(value, GADGET_OPACITY_MIN)); }

		// Percent opacity of the ring's centre hole; 0 is see-through
		internal static int ReadRadialCentreOpacity(Configuration config) { return ClampOpacity(config.ReadSetting("radialcentreopacity", MAX_OPACITY), 0); }

		internal static void WriteRadialCentreOpacity(Configuration config, int value) { config.WriteSetting("radialcentreopacity", ClampOpacity(value, 0)); }

		private static int ClampOpacity(int value, int min) { return Math.Max(min, Math.Min(MAX_OPACITY, value)); }

		// The stored ring, else a copy of the shipped defaults
		public List<RadialSlice> EffectiveRing(RadialTargetKind kind)
		{
			List<RadialSlice> ring;
			if(radialrings.TryGetValue(kind, out ring) && ring != null) return ring;
			return RadialMenuSettings.Defaults(kind);
		}

		internal static string ActionTitle(string name)
		{
			return (General.Actions != null && General.Actions.Exists(name)) ? General.Actions.GetActionByName(name).Title : null;
		}

		internal static void WriteCompilerOverrides(Configuration config, IDictionary<string, string> overrides)
		{
			// Sorted, like the rest of the settings file, so saves don't reorder it
			List<string> names = new List<string>(overrides.Keys);
			names.Sort(StringComparer.Ordinal);
			System.Collections.Specialized.ListDictionary entries = new System.Collections.Specialized.ListDictionary();
			foreach(string name in names)
			{
				if(string.IsNullOrEmpty(overrides[name])) continue;
				System.Collections.Specialized.ListDictionary entry = new System.Collections.Specialized.ListDictionary();
				entry.Add("program", overrides[name]);
				entries.Add(name, entry);
			}
			config.DeleteSetting("compileroverrides");
			if(entries.Count > 0) config.WriteSetting("compileroverrides", entries);
		}

		// The three-state comment display; a config from before it has only the rendercomments bool
		internal static CommentDisplay ReadCommentDisplay(Configuration cfg)
		{
			int stored = cfg.ReadSetting("commentdisplay", -1);
			if(stored >= (int)CommentDisplay.Off && stored <= (int)CommentDisplay.IconsAndText) return (CommentDisplay)stored;
			return cfg.ReadSetting("rendercomments", true) ? CommentDisplay.IconsAndText : CommentDisplay.Off;
		}

		// This saves the program configuration
		internal void Save(string filepathname)
		{
			Version v = General.ThisAssembly.GetName().Version;
			
			// Write the cache variables
			cfg.WriteSetting("blackbrowsers", blackbrowsers);
			WriteUITheme(cfg, uitheme);
			WriteCompilerOverrides(cfg, compilerprograms);
			RadialMenuSettings.WriteRings(cfg, radialrings, ActionTitle);
			WriteRadialMenuReleasePick(cfg, radialmenureleasepick);
			WriteUnlockGadgets(cfg, unlockgadgets);
			WriteRadialMenuPinned(cfg, radialmenupinned);
			WriteGadgetOpacity(cfg, gadgetopacity);
			WriteRadialCentreOpacity(cfg, radialcentreopacity);
			recentprefabs.Write(cfg);
			cfg.WriteSetting("visualfov", visualfov);
			cfg.WriteSetting("visualmousesensx", visualmousesensx);
			cfg.WriteSetting("visualmousesensy", visualmousesensy);
			cfg.WriteSetting("imagebrightness", imagebrightness);
			cfg.WriteSetting("qualitydisplay", qualitydisplay);
			cfg.WriteSetting("testmonsters", testmonsters);
			cfg.WriteSetting("doublesidedalpha", doublesidedalpha);
			cfg.WriteSetting("activethingsalpha", activethingsalpha); //mxd
			cfg.WriteSetting("inactivethingsalpha", inactivethingsalpha); //mxd
			cfg.WriteSetting("hiddenthingsalpha", hiddenthingsalpha); //mxd
			cfg.WriteSetting("backgroundalpha", backgroundalpha);
			cfg.WriteSetting("defaultviewmode", defaultviewmode);
			cfg.WriteSetting("classicbilinear", classicbilinear);
			cfg.WriteSetting("visualbilinear", visualbilinear);
			cfg.WriteSetting("mousespeed", mousespeed);
			cfg.WriteSetting("movespeed", movespeed);
			cfg.WriteSetting("viewdistance", viewdistance);
			cfg.WriteSetting("invertyaxis", invertyaxis);
			cfg.WriteSetting("screenshotspath", screenshotspath); //mxd
			cfg.WriteSetting("autoscrollspeed", autoscrollspeed);
			cfg.WriteSetting("zoomfactor", zoomfactor);
			cfg.WriteSetting("showerrorswindow", showerrorswindow);
			cfg.WriteSetting("animatevisualselection", animatevisualselection);
			cfg.WriteSetting("visualquickmenu", visualquickmenu);
			WriteQuickMenuOverlay(cfg, quickmenuoverlay);
			WriteQuickMenuPosition(cfg, quickmenuposition);
			WriteQuickMenuCustom(cfg, quickmenucustom);
			cfg.WriteSetting("currentversion", v.Major * 1000000 + v.Revision);
			cfg.WriteSetting("dockersposition", dockersposition);
			cfg.WriteSetting("collapsedockers", collapsedockers);
			cfg.WriteSetting("dockerswidth", dockerswidth);
			pasteoptions.WriteConfiguration(cfg, "pasteoptions");
			cfg.WriteSetting("clipboardhistorysize", clipboardhistorysize);
			cfg.WriteSetting("texturehistorysize", texturehistorysize);
			cfg.WriteSetting("toolbarscript", toolbarscript);
			cfg.WriteSetting("toolbarundo", toolbarundo);
			cfg.WriteSetting("toolbarcopy", toolbarcopy);
			cfg.WriteSetting("toolbarprefabs", toolbarprefabs);
			cfg.WriteSetting("toolbarfilter", toolbarfilter);
			cfg.WriteSetting("toolbarviewmodes", toolbarviewmodes);
			cfg.WriteSetting("toolbargeometry", toolbargeometry);
			cfg.WriteSetting("toolbartesting", toolbartesting);
			cfg.WriteSetting("toolbarmacros", toolbarmacros);
			cfg.WriteSetting("toolbarfile", toolbarfile);
			cfg.WriteSetting("filteranisotropy", filteranisotropy);
			cfg.WriteSetting("antialiasingsamples", antialiasingsamples); //mxd
			cfg.WriteSetting("showtexturesizes", showtexturesizes);
			cfg.WriteSetting("hintsmodifieroverlay", hintsmodifieroverlay);
            cfg.WriteSetting("texturesizesbelow", texturesizesbelow); // [ZZ]
            cfg.WriteSetting("locatetexturegroup", locatetexturegroup); //mxd
			cfg.WriteSetting("texturenameclickplacescaret", texturenameclickplacescaret);
			cfg.WriteSetting("splitlinebehavior", (int)splitlinebehavior); //mxd
			cfg.WriteSetting("mergegeometrymode", (int)mergegeomode); //mxd
			cfg.WriteSetting("splitjoinedsectors", splitjoinedsectors); //mxd
			cfg.WriteSetting("usehighlight", usehighlight); //mxd
			cfg.WriteSetting("switchviewmodes", switchviewmodes); //mxd
			cfg.WriteSetting("showfps", showfps);
			cfg.WriteSetting("autolaunchontest", autolaunchontest);

			//mxd. Script editor
			cfg.WriteSetting("scriptfontname", scriptfontname);
			cfg.WriteSetting("scriptfontsize", scriptfontsize);
			cfg.WriteSetting("scriptfontbold", scriptfontbold);
			cfg.WriteSetting("scriptontop", scriptontop);
			cfg.WriteSetting("scriptusetabs", scriptusetabs);
			cfg.WriteSetting("scripttabwidth", scripttabwidth);
			cfg.WriteSetting("scriptautoindent", scriptautoindent);
			cfg.WriteSetting("scriptallmanstyle", scriptallmanstyle);
			cfg.WriteSetting("scriptautoclosebrackets", scriptautoclosebrackets);
			cfg.WriteSetting("scriptshowlinenumbers", scriptshowlinenumbers);
			cfg.WriteSetting("scriptshowfolding", scriptshowfolding);
			cfg.WriteSetting("scriptautoshowautocompletion", scriptautoshowautocompletion);

			//mxd. Text labels
			cfg.WriteSetting("textlabelfontname", textlabelfontname);
			cfg.WriteSetting("textlabelfontsize", textlabelfontsize);
			cfg.WriteSetting("textlabelfontbold", textlabelfontbold);
			for(int i = 1; i < TEXT_LABEL_KIND_KEYS.Length; i++)
				cfg.WriteSetting("textlabelsize." + TEXT_LABEL_KIND_KEYS[i], textlabelkindsizes[i]);
			cfg.WriteSetting("textlabelbackalpha", textlabelbackalpha);
			cfg.WriteSetting("linedefthickness", linedefthickness);

			//mxd
			cfg.WriteSetting("gzdrawmodels", (int)gzDrawModelsMode);
			cfg.WriteSetting("gzdrawlights", (int)gzDrawLightsMode);
			cfg.WriteSetting("gzdrawfog", gzDrawFog);
			cfg.WriteSetting("lightmappreview", lightmapPreview);
			cfg.WriteSetting("gzanimatetextures", gzAnimateTextures);
			cfg.WriteSetting("gzdrawmaterials", gzDrawMaterials);
			cfg.WriteSetting("gzdrawsky", gzDrawSky);
			cfg.WriteSetting("visualocclusionculling", visualOcclusionCulling);
			cfg.WriteSetting("visualmediummovespeed", visualMediumMoveSpeed);
			cfg.WriteSetting("visualmediummovepercent", visualMediumMovePercent);
			cfg.WriteSetting("visualgridmode", (int)visualGridMode);
			cfg.WriteSetting("visualminimapmode", (int)visualMinimapMode);
			cfg.WriteSetting("visualminimaprange", visualMinimapRange);
			cfg.WriteSetting("gzsynchcameras", gzSynchCameras);
			cfg.WriteSetting("gzshoweventlines", (int)gzShowEventLines); //Updated for new Event Lines config variable
			cfg.WriteSetting("gzoldhighlightmode", gzOldHighlightMode);
			cfg.WriteSetting("gztoolbargzdoom", gzToolbarGZDoom);
			cfg.WriteSetting("gzmaxdynamiclights", gzMaxDynamicLights);
			cfg.WriteSetting("gzstretchview", gzStretchView);
			cfg.WriteSetting("gzvertexscale2d", gzVertexScale2D);
			cfg.WriteSetting("gzshowvisualvertices", gzShowVisualVertices);
			cfg.WriteSetting("gzvertexscale3d", gzVertexScale3D);
			cfg.WriteSetting("gzmarkextrafloors", gzMarkExtraFloors);
			if(!string.IsNullOrEmpty(lastUsedConfigName))
				cfg.WriteSetting("lastusedconfigname", lastUsedConfigName);
			if(!string.IsNullOrEmpty(lastUsedMapFolder))
				cfg.WriteSetting("lastusedmapfolder", lastUsedMapFolder);
			cfg.WriteSetting("maxrecentfiles", maxRecentFiles);
			cfg.WriteSetting("autoclearsidetextures", autoClearSideTextures);
			cfg.WriteSetting("storeselectededittab", storeSelectedEditTab);
			cfg.WriteSetting("checkforupdates", checkforupdates); //mxd
			cfg.WriteSetting("nativefiledialogs", nativefiledialogs);
			cfg.WriteSetting("visualframechain", visualframechain);
			cfg.WriteSetting("visualminframetime", visualminframetime);
			cfg.WriteSetting("lightmapbaker.path", lightmapbake.BakerPath);
			cfg.WriteSetting("lightmapbaker.texturesize", lightmapbake.TextureSize);
			cfg.WriteSetting("lightmapbaker.threads", lightmapbake.Threads);
			cfg.WriteSetting("lightmapbaker.cpuonly", lightmapbake.CpuOnly);
			cfg.WriteSetting("lightmapbaker.samplescale", lightmapbake.Quality.SampleScale);
			cfg.WriteSetting("lightmapbaker.samples", lightmapbake.Quality.Samples);
			cfg.WriteSetting("lightmapbaker.bouncesamples", lightmapbake.Quality.BounceSamples);
			foreach(KeyValuePair<string, double> cost in lightmapbake.Cost)
				cfg.WriteSetting("lightmapbaker.cost." + cost.Key, (float)(cost.Value * 1e6));
			cfg.WriteSetting("commentdisplay", (int)commentdisplay);
			cfg.DeleteSetting("rendercomments");
			cfg.WriteSetting("fixedthingsscale", fixedthingsscale); //mxd
			cfg.WriteSetting("showrulers", showrulers);
			cfg.WriteSetting("rendergrid", rendergrid); //mxd
			cfg.WriteSetting("dynamicgridsize", dynamicgridsize); //mxd
			cfg.WriteSetting("ignoredremoterevision", ignoredremoterevision); //mxd
			cfg.WriteSetting("ignoredforkrelease", ignoredforkrelease ?? "");

			//volte
			cfg.WriteSetting("classicrendering", classicRendering);
			cfg.WriteSetting("alwaysshowvertices", alwaysShowVertices);
			cfg.WriteSetting("flatshadevertices", flatShadeVertices);

			// Toasts
			General.ToastManager.WriteSettings(cfg);
			
			//mxd. Sector defaults
			cfg.WriteSetting("defaultceilheight", defaultceilheight);
			cfg.WriteSetting("defaultfloorheight", defaultfloorheight);
			cfg.WriteSetting("defaultbrightness", defaultbrightness);

			// Color dialog custom colors
			for (int i = 0; i < 16; i++)
				cfg.WriteSetting("colordialogcustomcolors.color" + i, colordialogcustomcolors[i]);

			// Autosave
			cfg.WriteSetting("autosave", autosave);
			cfg.WriteSetting("autosavecount", autosavecount);
			cfg.WriteSetting("autosaveinterval", autosaveinterval);

			// Save settings configuration
			General.WriteLogLine("Saving program configuration to \"" + filepathname + "\"...");
			cfg.SaveConfiguration(filepathname);
		}
		
		// This reads the configuration
		private bool Read(string cfgfilepathname, string defaultfilepathname, string legacyfilepathname, bool applyimport)
		{
			// Check if no config for this user exists yet
			if(!File.Exists(cfgfilepathname))
			{
				// Does an legacy configuration exist?
				if (File.Exists(legacyfilepathname))
				{
					General.WriteLogLine("Local user program configuration is missing!");
					File.Copy(legacyfilepathname, cfgfilepathname);
					General.WriteLogLine("Copied legacy configuration \"" + legacyfilepathname + "\" for local user");
				}
				else
				{
					// Copy new configuration
					General.WriteLogLine("Local user program configuration is missing!");
					File.Copy(defaultfilepathname, cfgfilepathname);
					General.WriteLogLine("New program configuration copied for local user");
				}
			}

			// Load it
			cfg = new Configuration(cfgfilepathname, true);
			if(cfg.ErrorResult)
			{
				// Error in configuration
				// Ask user for a new copy
				DialogResult result = General.ShowErrorMessage("Error in program configuration near line " + cfg.ErrorLine + ": " + cfg.ErrorDescription + "\n\nWould you like to overwrite your settings with a new configuration to restore the default settings?", MessageBoxButtons.YesNoCancel);
				if(result == DialogResult.Yes)
				{
					// Remove old configuration and make a new copy
					General.WriteLogLine("User requested a new copy of the program configuration");
					File.Delete(cfgfilepathname);
					File.Copy(defaultfilepathname, cfgfilepathname);
					General.WriteLogLine("New program configuration copied for local user");

					// Load it
					cfg = new Configuration(cfgfilepathname, true);
					if(cfg.ErrorResult)
					{
						// Error in configuration
						General.WriteLogLine("Error in program configuration near line " + cfg.ErrorLine + ": " + cfg.ErrorDescription);
						General.ShowErrorMessage("Default program configuration is corrupted. Please re-install Doom Builder.", MessageBoxButtons.OK);
						return false;
					}
				}
				else if(result == DialogResult.Cancel)
				{
					// User requested to cancel startup
					General.WriteLogLine("User cancelled startup");
					return false;
				}
			}
			
			// Check if a version number is missing
			previousversion = cfg.ReadSetting("currentversion", -1);
			if(!General.NoSettings && (previousversion == -1))
			{
				// Remove old configuration and make a new copy
				General.WriteLogLine("Program configuration is outdated, new configuration will be copied for local user");
				File.Delete(cfgfilepathname);
				File.Copy(defaultfilepathname, cfgfilepathname);
				
				// Load it
				cfg = new Configuration(cfgfilepathname, true);
				if(cfg.ErrorResult)
				{
					// Error in configuration
					General.WriteLogLine("Error in program configuration near line " + cfg.ErrorLine + ": " + cfg.ErrorDescription);
					General.ShowErrorMessage("Default program configuration is corrupted. Please re-install Doom Builder.", MessageBoxButtons.OK);
					return false;
				}
			}

			// A settings import waits for a startup with a cleanly parsed settings file
			if(applyimport && !General.NoSettings && !cfg.ErrorResult &&
				string.Equals(Path.GetFileName(cfgfilepathname), SettingsTransfer.SETTINGS_FILE, StringComparison.Ordinal))
			{
				importresult = SettingsTransfer.ApplyPending(ref cfg, Path.GetDirectoryName(Path.GetFullPath(cfgfilepathname)));
			}
			
			// Success
			return true;
		}
		
		#endregion

		#region ================== Methods

		// The font size a label of this kind draws with
		public int GetTextLabelFontSize(TextLabelKind kind)
		{
			int size = GetTextLabelKindSize(kind);
			return (size > 0 ? size : textlabelfontsize);
		}

		// The kind's own size setting; 0 means the general text label size
		public int GetTextLabelKindSize(TextLabelKind kind)
		{
			int index = (int)kind;
			return (index > 0 && index < textlabelkindsizes.Length ? textlabelkindsizes[index] : 0);
		}

		internal void SetTextLabelKindSize(TextLabelKind kind, int size)
		{
			int index = (int)kind;
			if(index > 0 && index < textlabelkindsizes.Length)
				textlabelkindsizes[index] = General.Clamp(size, 0, MAX_TEXT_LABEL_KIND_SIZE);
		}

		// This makes the path prefix for the given assembly
		private static string GetPluginPathPrefix(Assembly asm)
		{
			Plugin p = General.Plugins.FindPluginByAssembly(asm);
			return GetPluginPathPrefix(p.Name);
		}

		// This makes the path prefix for the given assembly
		private static string GetPluginPathPrefix(string assemblyname)
		{
			return "plugins." + assemblyname.ToLowerInvariant() + ".";
		}

		// ReadPluginSetting
		public string ReadPluginSetting(string setting, string defaultsetting) { return cfg.ReadSetting(GetPluginPathPrefix(Assembly.GetCallingAssembly()) + setting, defaultsetting); }
		public int ReadPluginSetting(string setting, int defaultsetting) { return cfg.ReadSetting(GetPluginPathPrefix(Assembly.GetCallingAssembly()) + setting, defaultsetting); }
		public float ReadPluginSetting(string setting, float defaultsetting) { return cfg.ReadSetting(GetPluginPathPrefix(Assembly.GetCallingAssembly()) + setting, defaultsetting); }
		public short ReadPluginSetting(string setting, short defaultsetting) { return cfg.ReadSetting(GetPluginPathPrefix(Assembly.GetCallingAssembly()) + setting, defaultsetting); }
		public long ReadPluginSetting(string setting, long defaultsetting) { return cfg.ReadSetting(GetPluginPathPrefix(Assembly.GetCallingAssembly()) + setting, defaultsetting); }
		public bool ReadPluginSetting(string setting, bool defaultsetting) { return cfg.ReadSetting(GetPluginPathPrefix(Assembly.GetCallingAssembly()) + setting, defaultsetting); }
		public byte ReadPluginSetting(string setting, byte defaultsetting) { return cfg.ReadSetting(GetPluginPathPrefix(Assembly.GetCallingAssembly()) + setting, defaultsetting); }
		public IDictionary ReadPluginSetting(string setting, IDictionary defaultsetting) { return cfg.ReadSetting(GetPluginPathPrefix(Assembly.GetCallingAssembly()) + setting, defaultsetting); }

		// ReadPluginSetting with specific plugin
		public string ReadPluginSetting(string pluginname, string setting, string defaultsetting) { return cfg.ReadSetting(GetPluginPathPrefix(pluginname) + setting, defaultsetting); }
		public int ReadPluginSetting(string pluginname, string setting, int defaultsetting) { return cfg.ReadSetting(GetPluginPathPrefix(pluginname) + setting, defaultsetting); }
		public float ReadPluginSetting(string pluginname, string setting, float defaultsetting) { return cfg.ReadSetting(GetPluginPathPrefix(pluginname) + setting, defaultsetting); }
		public short ReadPluginSetting(string pluginname, string setting, short defaultsetting) { return cfg.ReadSetting(GetPluginPathPrefix(pluginname) + setting, defaultsetting); }
		public long ReadPluginSetting(string pluginname, string setting, long defaultsetting) { return cfg.ReadSetting(GetPluginPathPrefix(pluginname) + setting, defaultsetting); }
		public bool ReadPluginSetting(string pluginname, string setting, bool defaultsetting) { return cfg.ReadSetting(GetPluginPathPrefix(pluginname) + setting, defaultsetting); }
		public byte ReadPluginSetting(string pluginname, string setting, byte defaultsetting) { return cfg.ReadSetting(GetPluginPathPrefix(pluginname) + setting, defaultsetting); }
		public IDictionary ReadPluginSetting(string pluginname, string setting, IDictionary defaultsetting) { return cfg.ReadSetting(GetPluginPathPrefix(pluginname) + setting, defaultsetting); }
		
		// WritePluginSetting
		public bool WritePluginSetting(string setting, object settingvalue) { return cfg.WriteSetting(GetPluginPathPrefix(Assembly.GetCallingAssembly()) + setting, settingvalue); }
		
		// DeletePluginSetting
		public bool DeletePluginSetting(string setting) { return cfg.DeleteSetting(GetPluginPathPrefix(Assembly.GetCallingAssembly()) + setting); }

		// ReadSetting
		internal string ReadSetting(string setting, string defaultsetting) { return cfg.ReadSetting(setting, defaultsetting); }
		internal int ReadSetting(string setting, int defaultsetting) { return cfg.ReadSetting(setting, defaultsetting); }
		internal float ReadSetting(string setting, float defaultsetting) { return cfg.ReadSetting(setting, defaultsetting); }
		internal short ReadSetting(string setting, short defaultsetting) { return cfg.ReadSetting(setting, defaultsetting); }
		internal long ReadSetting(string setting, long defaultsetting) { return cfg.ReadSetting(setting, defaultsetting); }
		internal bool ReadSetting(string setting, bool defaultsetting) { return cfg.ReadSetting(setting, defaultsetting); }
		internal byte ReadSetting(string setting, byte defaultsetting) { return cfg.ReadSetting(setting, defaultsetting); }
		internal IDictionary ReadSetting(string setting, IDictionary defaultsetting) { return cfg.ReadSetting(setting, defaultsetting); }

		// WriteSetting
		internal bool WriteSetting(string setting, object settingvalue) { return cfg.WriteSetting(setting, settingvalue); }
		internal bool WriteSetting(string setting, object settingvalue, string pathseperator) { return cfg.WriteSetting(setting, settingvalue, pathseperator); }

		// DeleteSetting
		internal bool DeleteSetting(string setting) { return cfg.DeleteSetting(setting); }
		internal bool DeleteSetting(string setting, string pathseperator) { return cfg.DeleteSetting(setting, pathseperator); }

		#endregion

		#region ================== Default Settings

		// This sets the default thing flags
		public void SetDefaultThingFlags(ICollection<string> setflags)
		{
			defaultthingflags = new List<string>(setflags);
		}

		/// <summary>
		/// This applies the settings of the last edited thing to the given thing.
		/// </summary>
		/// <param name="t">Thing to apply the settings to</param>
		public void ApplyDefaultThingSettings(Thing t)
		{
			t.Type = defaultthingtype;
			t.Rotate(defaultthingangle);
			foreach(string f in defaultthingflags) t.SetFlag(f, true);

			//mxd. Set default arguments
			ThingTypeInfo tti = General.Map.Data.GetThingInfoEx(t.Type);
			if(tti != null) 
			{
				t.Args[0] = (int)tti.Args[0].DefaultValue;
				t.Args[1] = (int)tti.Args[1].DefaultValue;
				t.Args[2] = (int)tti.Args[2].DefaultValue;
				t.Args[3] = (int)tti.Args[3].DefaultValue;
				t.Args[4] = (int)tti.Args[4].DefaultValue;

				// Add user vars
				if (tti.Actor != null)
				{
					Dictionary<string, UniversalType> uservars = tti.Actor.GetAllUserVars();
					Dictionary<string, object> uservardefaults = tti.Actor.GetAllUserVarDefaults();

					t.BeforeFieldsChange();

					foreach (string fname in uservars.Keys)
					{
						if (uservardefaults.ContainsKey(fname))
							t.Fields[fname] = new UniValue(uservars[fname], uservardefaults[fname]);
					}
				}
			}
		}

		/// <summary>
		/// Applies clean thing settings to the given thing, with the flags and aruments set in the game's config.
		/// </summary>
		/// <param name="t">Thing to apply the settings to</param>
		/// <param name="type">Optional thing type. If not set the current thing type will be used, otherwise the type will be changed and used</param>
		public void ApplyCleanThingSettings(Thing t, int type = 0)
		{
			if (type > 0)
				t.Type = type;

			// Remove all current flags
			foreach (string flag in t.GetFlags().Keys)
				t.SetFlag(flag, false);

			// Add default flags
			foreach(string flag in General.Map.Config.DefaultThingFlags)
				t.SetFlag(flag, true);

			// Set default arguments
			ThingTypeInfo tti = General.Map.Data.GetThingInfoEx(t.Type);
			if (tti != null)
			{
				t.Args[0] = (int)tti.Args[0].DefaultValue;
				t.Args[1] = (int)tti.Args[1].DefaultValue;
				t.Args[2] = (int)tti.Args[2].DefaultValue;
				t.Args[3] = (int)tti.Args[3].DefaultValue;
				t.Args[4] = (int)tti.Args[4].DefaultValue;

				// Add user vars
				if (tti.Actor != null)
				{
					Dictionary<string, UniversalType> uservars = tti.Actor.GetAllUserVars();
					Dictionary<string, object> uservardefaults = tti.Actor.GetAllUserVarDefaults();

					t.BeforeFieldsChange();

					foreach (string fname in uservars.Keys)
					{
						if (uservardefaults.ContainsKey(fname))
							t.Fields[fname] = new UniValue(uservars[fname], uservardefaults[fname]);
					}
				}
			}
		}

		// This attempts to find the default drawing settings
		public void FindDefaultDrawSettings()
		{
			bool foundone;
			
			// Only possible when a map is loaded
			if(General.Map == null || General.Map.Options == null) return;
			
			// Default texture missing?
			if(!General.Map.Options.OverrideMiddleTexture || string.IsNullOrEmpty(General.Map.Options.DefaultWallTexture)) //mxd
			{
				// Find default texture from map
				foundone = false;
				foreach(Sidedef sd in General.Map.Map.Sidedefs)
				{
					if(sd.MiddleTexture != "-" && General.Map.Data.GetTextureExists(sd.MiddleTexture))
					{
						foundone = true;
						General.Map.Options.DefaultWallTexture = sd.MiddleTexture;
						break;
					}
				}
				
				// Not found yet?
				if(!foundone)
				{
					//mxd. Use the wall texture from the game configuration?
					if(!string.IsNullOrEmpty(General.Map.Config.DefaultWallTexture) && General.Map.Data.GetTextureExists(General.Map.Config.DefaultWallTexture))
					{
						General.Map.Options.DefaultWallTexture = General.Map.Config.DefaultWallTexture;
						foundone = true;
					}
					
					// Pick the first STARTAN from the list.
					// I love the STARTAN texture as default for some reason.
					if(!foundone)
					{
						foreach(string s in General.Map.Data.TextureNames)
						{
							if(s.StartsWith("STARTAN"))
							{
								foundone = true;
								General.Map.Options.DefaultWallTexture = s;
								break;
							}
						}
					}
					
					// Otherwise just pick the first
					if(!foundone)
					{
						if(General.Map.Data.TextureNames.Count > 1)
							General.Map.Options.DefaultWallTexture = General.Map.Data.TextureNames[1];
					}
				}
			}

			// Default floor missing?
			if(!General.Map.Options.OverrideFloorTexture || string.IsNullOrEmpty(General.Map.Options.DefaultFloorTexture))
			{
				// Find default texture from map
				foundone = false;
				if(General.Map.Map.Sectors.Count > 0)
				{
					// Find one that is known
					foreach(Sector s in General.Map.Map.Sectors)
					{
						if(General.Map.Data.GetFlatExists(s.FloorTexture))
						{
							foundone = true;
							General.Map.Options.DefaultFloorTexture = s.FloorTexture;
							break;
						}
					}
				}

				//mxd. Use the floor flat from the game configuration?
				if(!foundone && !string.IsNullOrEmpty(General.Map.Config.DefaultFloorTexture) && General.Map.Data.GetFlatExists(General.Map.Config.DefaultFloorTexture))
				{
					General.Map.Options.DefaultFloorTexture = General.Map.Config.DefaultFloorTexture;
					foundone = true;
				}
				
				// Pick the first FLOOR from the list.
				if(!foundone)
				{
					foreach(string s in General.Map.Data.FlatNames)
					{
						if(s.StartsWith("FLOOR"))
						{
							foundone = true;
							General.Map.Options.DefaultFloorTexture = s;
							break;
						}
					}
				}
				
				// Otherwise just pick the first
				if(!foundone)
				{
					if(General.Map.Data.FlatNames.Count > 1)
						General.Map.Options.DefaultFloorTexture = General.Map.Data.FlatNames[1];
				}
			}
			
			// Default ceiling missing?
			if(!General.Map.Options.OverrideCeilingTexture || string.IsNullOrEmpty(General.Map.Options.DefaultCeilingTexture))
			{
				// Find default texture from map
				foundone = false;
				if(General.Map.Map.Sectors.Count > 0)
				{
					// Find one that is known
					foreach(Sector s in General.Map.Map.Sectors)
					{
						if(General.Map.Data.GetFlatExists(s.CeilTexture))
						{
							foundone = true;
							General.Map.Options.DefaultCeilingTexture = s.CeilTexture;
							break;
						}
					}
				}

				//mxd. Use the floor flat from the game configuration?
				if(!foundone && !string.IsNullOrEmpty(General.Map.Config.DefaultCeilingTexture) && General.Map.Data.GetFlatExists(General.Map.Config.DefaultCeilingTexture))
				{
					General.Map.Options.DefaultCeilingTexture = General.Map.Config.DefaultCeilingTexture;
					foundone = true;
				}
				
				// Pick the first CEIL from the list.
				if(!foundone)
				{
					foreach(string s in General.Map.Data.FlatNames)
					{
						if(s.StartsWith("CEIL"))
						{
							foundone = true;
							General.Map.Options.DefaultCeilingTexture = s;
							break;
						}
					}
				}
				
				// Otherwise just pick the first
				if(!foundone)
				{
					if(General.Map.Data.FlatNames.Count > 1)
						General.Map.Options.DefaultCeilingTexture = General.Map.Data.FlatNames[1];
				}
			}

			// Texture names may not be null
			if(string.IsNullOrEmpty(General.Map.Options.DefaultWallTexture)) General.Map.Options.DefaultWallTexture = "-";
			if(string.IsNullOrEmpty(General.Map.Options.DefaultTopTexture) || !General.Map.Options.OverrideTopTexture) General.Map.Options.DefaultTopTexture = General.Map.Options.DefaultWallTexture; //mxd
			if(string.IsNullOrEmpty(General.Map.Options.DefaultBottomTexture) || !General.Map.Options.OverrideBottomTexture) General.Map.Options.DefaultBottomTexture = General.Map.Options.DefaultWallTexture; //mxd
			if(string.IsNullOrEmpty(General.Map.Options.DefaultFloorTexture)) General.Map.Options.DefaultFloorTexture = "-";
			if(string.IsNullOrEmpty(General.Map.Options.DefaultCeilingTexture)) General.Map.Options.DefaultCeilingTexture = "-";
		}
		
		#endregion
	}
}
