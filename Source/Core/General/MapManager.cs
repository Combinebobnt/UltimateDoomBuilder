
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
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.Compilers;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Data.Scripting;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.GZBuilder.Data; //mxd
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Map.Conversion;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.VisualModes;
using CodeImp.DoomBuilder.Windows;
using CodeImp.DoomBuilder.ZDoom.Scripting;


#endregion

namespace CodeImp.DoomBuilder 
{
	public sealed class MapManager : IDisposable
	{
		#region ================== Constants

		// Map header name in temporary file
		internal const string TEMP_MAP_HEADER = "TEMPMAP";
		internal const string BUILD_MAP_HEADER = "MAP01";
		public const string CONFIG_MAP_HEADER = "~MAP";
		public const string CONFIG_MAP_NAME_FORMAT_EPISODE = "ExMy";
		public const string CONFIG_MAP_NAME_FORMAT_NO_EPISODE = "MAPxy";
		private const int REPLACE_TARGET_MAP = -1; //mxd

		#endregion

		#region ================== Variables

		// Status
		private bool changed;
		private bool scriptschanged;
		private bool externalbehaviorlocked; // BEHAVIOR came from outside the editor; SCRIPTS isn't compiled over it
		private int externalbehaviorlength;
		private bool scriptsdeclarenone; // The last LoadACS parsed SCRIPTS cleanly and found no scripts
		private bool externalbehaviorunlocked; // The user confirmed "Write SCRIPTS here..." for this map
		private bool maploading; //mxd
		private volatile bool issaving;
		private bool lightmapdropped; // A rewrite removed the baked LIGHTMAP; the next real save reports it
		private LightmapBakeCache lightmapbake; // The last successful bake, re-applied while the map matches it
		private bool lightmapbakemissed; // A save found the map no longer matches the bake
		private bool savedwithlightmap; // The last save wrote a LIGHTMAP
		private bool lightmapstale; // The map had a bake that saves can no longer write; only a match, a bake or a map switch clears it
		private bool lightmapstaleasked; // Test already offered a rebake, or an auto-bake failed, for this stale episode
		private LightmapBakeCache autobakeheldfor; // The bake a Save auto-bake last ran on or produced; it isn't auto-baked again
		private bool autobakeaftersave; // The last save ended stale on an opted-in map; the save action rebakes
		private bool autobakeblocked; // Inside a save that can't start an auto-bake
		private long lightmapsourceversion; // Moves when the bake is replaced or discarded
		private LightmapPreviewState lightmappreview;
		private LightmapPreviewCheck lightmapcheck; // Null unless a fingerprint is being computed for the preview
		private string restoredbackup; // Deleted only once the load that restored it is done

		// Map information
		private string filetitle;
		private string filepathname;
		private string temppath;
		private string origmapconfigname; //mxd. Map configuration, which was used to open the map.
		private ArchiveMapSource archivesource; // Null unless the map was opened from a PK3/ZIP
		private ArchiveMapStore archivestore;
		private bool archivecommitpending; // The working WAD is newer than the map's entry in the archive

		// Main objects
		private MapSet map;
		private MapSet previewmap; // Scratch set for preview things, never saved or undone
		private MapSetIO io;
		private MapOptions options;
		private ConfigurationInfo configinfo;
		private BakeInputConversion bakeconversion; // LightBakeConversion's, for bakeconversionfor
		private string bakeconversionerror;
		private ConfigurationInfo bakeconversionfor;
		private GameConfiguration config;
		private DataManager data;
		private MaterialOverlayStore materialoverlays;
		// Unsaved material edits are mirrored to this map's drafts; drafts kept for a later open ride along in every write
		private List<MaterialDraft> materialdraftskept = new List<MaterialDraft>();
		private string materialdraftkey;
		private RenderDevice graphics;
		private Renderer2D renderer2d;
		private Renderer3D renderer3d;
		private WADReader tempwadreader;
		private GridSetup grid;
		private Cursor2D cursor2d;
		private Rulers rulers;
		private ViewBookmarks bookmarks;
		private int bookmarkswrittenversion;
		private ViewBookmark pendingbookmarkcamera;
		private UndoManager undoredo;
		private CopyPasteManager copypaste;
		private Launcher launcher;
		private ThingsFilter thingsfilter;
		private string lastthingsfiltername; // the toggle action's way back, by name since Apply replaces the filters
		private ScriptEditorForm scriptwindow;
		private List<CompilerError> errors;
		private VisualCamera visualcamera;
		private TextureHistory texturehistory;
		private ThingTypeHistory thingtypehistory;
		private TextureFavorites favorites;

		//mxd
		private Dictionary<string, ScriptItem> namedscripts;
		private Dictionary<int, ScriptItem> numberedscripts;
		private AcsObjectScripts loadacslibraries = new AcsObjectScripts(); // Libraries every LOADACS lump names
		private AcsObjectScripts importlibraries = new AcsObjectScripts(); // Libraries the map's compiled BEHAVIOR imports
		private readonly AcsLibraryCache acscache = new AcsLibraryCache(); // Parsed libraries and BEHAVIOR, reused across reloads

		// Disposing
		private bool isdisposed;

		#endregion

		#region ================== Properties

		// The WAD file the map lives in. For a map opened from a PK3/ZIP this is the extracted working copy in the temp folder.
		public string FilePathName { get { return filepathname; } }
		public string FileTitle { get { return filetitle; } internal set { filetitle = value; } } //mxd. Added setter
		// The file the user opened: the archive for a map opened from a PK3/ZIP, else FilePathName
		public string SourcePathName { get { return archivesource != null ? archivesource.ArchivePath : filepathname; } }
		public string SourceDirectory { get { return string.IsNullOrEmpty(SourcePathName) ? string.Empty : Path.GetDirectoryName(SourcePathName); } }
		public string DisplayTitle { get { return archivesource != null ? archivesource.DisplayName : filetitle; } }
		internal ArchiveMapSource ArchiveSource { get { return archivesource; } }
		public string TempPath { get { return temppath; } }
		public MapOptions Options { get { return options; } }
		public MapSet Map { get { return map; } }
		public DataManager Data { get { return data; } }
		// Unsaved material edits, kept across Reload Resources; created on first use (tests build uninitialized maps)
		internal MaterialOverlayStore MaterialOverlays { get { return materialoverlays ?? (materialoverlays = new MaterialOverlayStore()); } }
		public TextureHistory TextureHistory { get { return texturehistory; } }
		// Created on first use (tests build uninitialized maps)
		public ThingTypeHistory ThingTypeHistory { get { return thingtypehistory ?? (thingtypehistory = new ThingTypeHistory()); } }
		internal TextureFavorites Favorites { get { return favorites; } }
		public bool IsChanged { get { return changed | archivecommitpending | CheckScriptChanged(); } set { changed |= value; if(!maploading) General.MainWindow.UpdateMapChangedStatus(); } }
		// The map data alone, without the scripts and archive commit IsChanged also reports
		internal bool MapDataChanged { get { return changed; } }
		public bool IsDisposed { get { return isdisposed; } }
		// Set at load from HasExternalBehavior; only UnlockExternalBehavior clears it
		internal bool ExternalBehaviorLocked { get { return externalbehaviorlocked; } }
		internal int ExternalBehaviorLength { get { return externalbehaviorlength; } }

		internal long LightmapSourceVersion { get { return lightmapsourceversion; } }
		// The bake Visual mode draws, or null: no bake, the preview is off, or the map changed since the last check
		public LightmapPreview LightmapPreview { get { return undoredo == null ? null : lightmappreview.Shown(undoredo.ChangeVersion, lightmapsourceversion, General.Settings.LightmapPreview); } }
		// Why LightmapPreview is null: the last check's reason, or that the map changed since; null while it is shown
		public string LightmapPreviewReason { get { return undoredo == null ? null : lightmappreview.Explain(undoredo.ChangeVersion, lightmapsourceversion, General.Settings.LightmapPreview); } }
		// The status bar line for what the lightmap preview shows, null when there is no bake to show
		public string LightmapPreviewStatus
		{
			get
			{
				LightmapPreview shown = LightmapPreview;
				if(shown != null) return "Lightmap preview: on (" + shown.Source + ")";
				if(!General.Settings.LightmapPreview) return "Lightmap preview: off";
				if(lightmapbake == null) return null;
				return "Lightmap preview off: " + LightmapPreviewReason;
			}
		}
		// Raised after every check that shows a preview (geometry built while the check was pending has
		// none) and whenever the reason nothing is shown changes
		public event EventHandler LightmapPreviewChanged;
		// changed, not IsChanged: the backup holds no scripts, and an unchanged map must not raise a restore prompt
		internal bool ShouldBackupOnCrash { get { return changed && !maploading && !isdisposed; } }
		internal bool IsSaving { get { return issaving; } }
		internal RenderDevice Graphics { get { return graphics; } }
		public IRenderer2D Renderer2D { get { return renderer2d; } }
		public IRenderer3D Renderer3D { get { return renderer3d; } }
		internal Renderer2D CRenderer2D { get { return renderer2d; } }
		internal Renderer3D CRenderer3D { get { return renderer3d; } }
		public GameConfiguration Config { get { return config; } }
		public ConfigurationInfo ConfigSettings { get { return configinfo; } }
		public GridSetup Grid { get { return grid; } }
		public Cursor2D Cursor2D { get { return cursor2d; } }
		public Rulers Rulers { get { return rulers; } }
		public ViewBookmarks Bookmarks { get { return bookmarks; } }
		internal ViewBookmark PendingBookmarkCamera { get { return pendingbookmarkcamera; } }
		public UndoManager UndoRedo { get { return undoredo; } }
		internal CopyPasteManager CopyPaste { get { return copypaste; } }
		public IMapSetIO FormatInterface { get { return io; } }
		internal Launcher Launcher { get { return launcher; } }
		public ThingsFilter ThingsFilter { get { return thingsfilter; } }
		internal string LastThingsFilterName { get { return lastthingsfiltername; } set { lastthingsfiltername = value; } }
		internal List<CompilerError> Errors { get { return errors; } }
		internal ScriptEditorForm ScriptEditor { get { return scriptwindow; } }
		public VisualCamera VisualCamera { get { return visualcamera; } set { visualcamera = value; } }
		public bool IsScriptsWindowOpen { get { return (scriptwindow != null) && !scriptwindow.IsDisposed; } }
		internal WADReader TemporaryMapFile { get { return tempwadreader; } } //mxd
		internal bool SavedWithLightmap { get { return savedwithlightmap; } }
		internal bool LightmapStale { get { return lightmapstale; } }
		internal bool LightmapStaleAsked { get { return lightmapstaleasked; } }

		//mxd. Map format
		public bool UDMF { get { return config.UDMF; } }
		public bool HEXEN { get { return config.HEXEN; } }
		public bool DOOM { get { return config.DOOM; } }

		//mxd. Scripts
		internal Dictionary<string, ScriptItem> NamedScripts { get { return namedscripts; } }
		internal Dictionary<int, ScriptItem> NumberedScripts { get { return numberedscripts; } }

		public ViewMode ViewMode { get { return renderer2d.ViewMode; } }

		#endregion

		#region ================== Constructor / Disposer

		public void RecordTextureUse(string name, bool flat)
		{
			if(isdisposed || data == null || texturehistory == null || string.IsNullOrWhiteSpace(name) || name == "-") return;
			bool exists = texturehistory.Mixed
				? data.GetTextureExists(name) || data.GetFlatExists(name)
				: flat ? data.GetFlatExists(name) : data.GetTextureExists(name);
			if(exists) texturehistory.Record(name, flat ? TextureHistoryKind.Flat : TextureHistoryKind.Texture);
		}

		// Constructor
		internal MapManager() 
		{
			// We have no destructor
			GC.SuppressFinalize(this);

			// Create temporary path
			temppath = General.MakeTempDirname();
			Directory.CreateDirectory(temppath);
			General.WriteLogLine("Temporary directory:  " + temppath);

			// Basic objects
			grid = new GridSetup();
			cursor2d = new Cursor2D();
			cursor2d.Changed += OnCursor2DChanged;
			grid.SetCursor(cursor2d);
			rulers = new Rulers();
			rulers.Changed += OnRulersChanged;
			bookmarks = new ViewBookmarks();
			undoredo = new UndoManager();
			lightmappreview = new LightmapPreviewState();
			lightmappreview.Timer.Tick += OnLightmapPreviewTick;
			copypaste = new CopyPasteManager();
			launcher = new Launcher(this);
			thingsfilter = new NullThingsFilter();
			errors = new List<CompilerError>();

			//mxd
			numberedscripts = new Dictionary<int, ScriptItem>();
			namedscripts = new Dictionary<string, ScriptItem>(StringComparer.OrdinalIgnoreCase);
		}

		// Disposer
		public void Dispose()
		{
			// Not already disposed?
			if(!isdisposed) 
			{
				// Let the plugins know
				General.Plugins.OnMapCloseBegin();
				if(General.Macros != null) General.Macros.OnMapClosing();

				// Stop autosaving
				General.AutoSaver.StopTimer();

				// Stop processing
				General.MainWindow.StopProcessing();

				// Close script editor
				CloseScriptEditor(false);

				// Change to no mode
				General.Editing.ChangeMode((EditMode)null);

				// Unbind any methods
				General.Actions.UnbindMethods(this);

				// Dispose
				maploading = true; //mxd
				if(grid != null) grid.Dispose();
				if(cursor2d != null) cursor2d.Changed -= OnCursor2DChanged;
				if(rulers != null) rulers.Changed -= OnRulersChanged;
				if(launcher != null) launcher.Dispose();
				if(copypaste != null) copypaste.Dispose();
				if(undoredo != null) undoredo.Dispose();
				CancelLightmapPreviewCheck();
				if(lightmappreview != null) lightmappreview.Dispose();
				General.WriteLogLine("Unloading data resources...");
				if(data != null) data.Dispose();
				General.WriteLogLine("Closing temporary file...");
				if(tempwadreader != null) tempwadreader.Dispose(); //mxd
				General.WriteLogLine("Unloading map data...");
				if(map != null) map.Dispose();
				if(previewmap != null) previewmap.Dispose();
				General.WriteLogLine("Stopping graphics device...");
				if(renderer2d != null) renderer2d.Dispose();
				if(renderer3d != null) renderer3d.Dispose();
				if(graphics != null) graphics.Dispose();
				visualcamera = null;
				grid = null;
				launcher = null;
				copypaste = null;
				undoredo = null;
				data = null;
				tempwadreader = null; //mxd
				map = null;
				renderer2d = null;
				renderer3d = null;
				graphics = null;

				// We may spend some time to clean things up here
				GC.Collect();
				GC.WaitForPendingFinalizers(); //mxd
				GC.Collect(); //mxd

				// Remove temp file
				General.WriteLogLine("Removing temporary directory...");
				try
				{
					Directory.Delete(temppath, true);
				} 
				catch(Exception e) 
				{
					General.WriteLogLine(e.GetType().Name + ": " + e.Message);
					General.WriteLogLine("Failed to remove temporary directory!");
				}

				// Let the plugins know
				General.Plugins.OnMapCloseEnd();

				// Done
				isdisposed = true;
			}
		}

		#endregion

		#region ================== New / Open

		// Initializes for a new map
		internal bool InitializeNewMap(MapOptions options)
		{
			if(!InteractionLog.Enabled) return InitializeNewMapCore(options);
			return InteractionLog.TimeMap("mapnew", "new", this, null, () => InitializeNewMapCore(options));
		}

		private bool InitializeNewMapCore(MapOptions options) 
		{
#if DEBUG
			DebugConsole.Clear();
#endif
			
			// Apply settings
			this.filetitle = options.CurrentName + ".wad";
			this.filepathname = string.Empty;
			this.maploading = true; //mxd
			this.changed = false;
			this.options = options;

			General.WriteLogLine("Creating new map \"" + options.CurrentName + "\" with configuration \"" + options.ConfigFile + "\"");

			// Initiate graphics
			General.WriteLogLine("Initializing graphics device...");
			graphics = new RenderDevice(General.MainWindow.Display);

			// Create renderers
			renderer2d = new Renderer2D(graphics);
			renderer3d = new Renderer3D(graphics);

			// Load game configuration
			General.WriteLogLine("Loading game configuration...");
			configinfo = General.GetConfigurationInfo(options.ConfigFile);
			config = new GameConfiguration(configinfo.Configuration); //mxd
			texturehistory = new TextureHistory(General.Settings.TextureHistorySize, config.MixTexturesFlats);
			UpdateFavorites();
			origmapconfigname = configinfo.Filename;//mxd
			configinfo.ApplyDefaults(config);
			General.Editing.UpdateCurrentEditModes();

			//mxd. Check if default script compiler is required
			if(string.IsNullOrEmpty(configinfo.DefaultScriptCompiler))
			{
				foreach(MapLumpInfo info in config.MapLumps.Values)
				{
					if(info.ScriptBuild)
					{
						General.ErrorLogger.Add(ErrorType.Error, "\"DefaultScriptCompiler\" property is not set in \"" + configinfo + "\" game configuration. The editor may fail to compile ACC scripts.");
						break;
					}
				}
			}

			// Create map data
			map = new MapSet();

			// Create temp wadfile
			DataLocation templocation = new DataLocation(DataLocation.RESOURCE_WAD, General.MakeTempFilename(temppath), false, false, false, null); //mxd
			General.WriteLogLine("Creating temporary file: " + templocation.location);
#if DEBUG
			tempwadreader = new WADReader(templocation, General.Map.Config, false, true);
#else
			try { tempwadreader = new WADReader(templocation, General.Map.Config, false, true); }
			catch(Exception e)
			{
				General.ShowErrorMessage("Error while creating a temporary wad file:\n" + e.GetType().Name + ": " + e.Message, MessageBoxButtons.OK);
				return false;
			}
#endif

			// Read the map from temp file
			General.WriteLogLine("Initializing map format interface " + config.FormatInterface + "...");
			io = MapSetIO.Create(config.FormatInterface, tempwadreader.WadFile, this);

			// Create required lumps
			General.WriteLogLine("Creating map data structures...");
			tempwadreader.WadFile.Insert(TEMP_MAP_HEADER, 0, 0);
			io.Write(map, TEMP_MAP_HEADER, 1);
			CreateRequiredLumps(tempwadreader.WadFile, TEMP_MAP_HEADER);

			// Load data manager
			General.WriteLogLine("Loading data resources...");
			data = new DataManager { MaterialOverlays = MaterialOverlays };
			data.Load(configinfo.Resources, options.Resources);

			// Update structures
			options.ApplyGridSettings();
			options.ApplyCursor2DSettings();
			options.ApplyThingTypeHistory();
			options.ApplyRulerSettings();
			options.ApplyBookmarks();
			map.UpdateConfiguration();
			map.Update();
			thingsfilter.Update();

			// The engine loads LOADACS libraries for every map, so a new map lists their scripts
			LoadLibraryScripts();
			SetScriptNames(new List<ScriptItem>(), new List<ScriptItem>());

			// Bind any methods
			General.Actions.BindMethods(this);

			// Set defaults
			this.visualcamera = new VisualCamera();
			General.Editing.ChangeMode(configinfo.StartMode);
			ClassicMode cmode = (General.Editing.Mode as ClassicMode);
			if(cmode != null) cmode.SetZoom(0.5f);
			renderer2d.SetViewMode((ViewMode)General.Settings.DefaultViewMode);
			General.Settings.SetDefaultThingFlags(config.DefaultThingFlags);

			// Autosaver
			General.AutoSaver.InitializeTimer();

			// Success
			this.changed = false;
			this.maploading = false; //mxd
			General.WriteLogLine("Map creation done");
			General.MainWindow.UpdateMapChangedStatus(); //mxd
			return true;
		}

		// Opens a map from a WAD inside a PK3/ZIP: the WAD is copied to <temp>/source and edited there
		internal bool InitializeOpenArchiveMap(ArchiveMapCandidate candidate, MapOptions options)
		{
			string sourcedir = Path.Combine(temppath, "source");
			Directory.CreateDirectory(sourcedir);
			string workingpath = Path.Combine(sourcedir, candidate.Source.EntryFileName);
			try
			{
				File.Copy(candidate.ScanPath, workingpath, true);
				File.SetLastWriteTime(workingpath, candidate.Source.EntryTime);
			}
			catch(Exception e) when(e is IOException || e is UnauthorizedAccessException)
			{
				General.ShowErrorMessage("Unable to copy \"" + candidate.Source.DisplayName + "\" to a working file: " + e.Message, MessageBoxButtons.OK);
				return false;
			}

			archivesource = candidate.Source;
			archivestore = ArchiveMapStore.ForArchive(archivesource.ArchivePath);
			General.WriteLogLine("Opening \"" + archivesource.DisplayName + "\" through working copy \"" + workingpath + "\"");

			return InitializeOpenMap(workingpath, options);
		}

		// The .dbs for a WAD path; an archive map's own working WAD keeps its settings in the archive store
		internal string SettingsFilePath(string wadpathname)
		{
			if(archivesource != null && wadpathname == filepathname)
			{
				Directory.CreateDirectory(archivestore.Folder);
				return archivestore.SettingsFile(archivesource);
			}

			return wadpathname.Substring(0, wadpathname.Length - 4) + ".dbs";
		}

		// Crash-restore file for the current map, or null when the WAD has no usable name
		private string GetRestorePath(string wadpathname, MapOptions mapoptions)
		{
			if(archivesource != null && wadpathname == filepathname)
			{
				string entryname = Path.GetFileNameWithoutExtension(archivesource.EntryFileName);
				return Path.Combine(General.MapRestorePath, entryname + "." + ArchiveMapStore.RestoreKey(archivesource, mapoptions.LevelName) + ".restore");
			}

			string wadname = Path.GetFileNameWithoutExtension(wadpathname);
			if(string.IsNullOrEmpty(wadname)) return null;
			string hash = MurmurHash2.Hash(wadname + mapoptions.LevelName + File.GetLastWriteTime(wadpathname)).ToString();
			return Path.Combine(General.MapRestorePath, wadname + "." + hash + ".restore");
		}

		// Checks before saving an archive map, run before resources are suspended so their dialogs are safe
		internal ArchiveCommitCheck PrepareArchiveCommit()
		{
			if(archivesource == null) return ArchiveCommitCheck.Proceed;
			string archive = archivesource.ArchivePath;
			string name = Path.GetFileName(archive);

			if(!File.Exists(archive)) return AskSaveAsInstead("\"" + archive + "\" no longer exists.");

			FileInfo info = new FileInfo(archive);
			if(info.IsReadOnly)
			{
				if(General.ShowWarningMessage("Unable to save the map: \"" + name + "\" is read-only.\nRemove read-only flag and save the map anyway?", MessageBoxButtons.YesNo) != DialogResult.Yes)
					return ArchiveCommitCheck.Cancel;

				try
				{
					info.IsReadOnly = false;
				}
				catch(Exception e)
				{
					General.ShowErrorMessage("Failed to remove read-only flag from \"" + archive + "\":" + Environment.NewLine + Environment.NewLine + e.Message, MessageBoxButtons.OK);
					return ArchiveCommitCheck.Cancel;
				}
			}

			// The archive's own PK3 resource holds it open until suspended; the dialog waits for the resume
			FileLockChecker.FileLockCheckResult lockresult;
			data.Suspend();
			try { lockresult = FileLockChecker.CheckFile(archive); }
			finally { data.Resume(); }
			if(!string.IsNullOrEmpty(lockresult.Error))
			{
				General.ShowErrorMessage(lockresult.Error, MessageBoxButtons.OK);
				return ArchiveCommitCheck.Cancel;
			}

			string reason;
			ZipEntryRecord target = null;
			try
			{
				using(FileStream s = File.Open(archive, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
					reason = ZipEntryReplacer.CheckWritable(s, ZipDirectory.Read(s), archivesource, out target);
			}
			catch(Exception e) when(e is IOException || e is InvalidDataException || e is UnauthorizedAccessException)
			{
				reason = e.Message;
			}
			if(reason != null) return AskSaveAsInstead("The map can't be written back into \"" + name + "\": " + reason);

			if(archivesource.ContentDiffers(target))
			{
				DialogResult answer = General.ShowWarningMessage("\"" + archivesource.EntryName + "\" in \"" + name + "\" was changed by another program since it was opened or last saved.\n\n"
					+ "Yes: overwrite it with this map.\nNo: save this map as a WAD file instead.\nCancel: don't save.", MessageBoxButtons.YesNoCancel, MessageBoxDefaultButton.Button3);
				if(answer == DialogResult.No) return ArchiveCommitCheck.SaveAsInstead;
				if(answer != DialogResult.Yes) return ArchiveCommitCheck.Cancel;
				General.WriteLogLine("Overwriting \"" + archivesource.DisplayName + "\", which changed outside the editor");
			}

			// Repacked or overwritten elsewhere: write over the entry as it is now
			archivesource.Update(target);
			return ArchiveCommitCheck.Proceed;
		}

		private static ArchiveCommitCheck AskSaveAsInstead(string message)
		{
			General.WriteLogLine("Archive save check: " + message);
			return General.ShowWarningMessage(message + "\n\nSave the map as a WAD file instead?", MessageBoxButtons.YesNo) == DialogResult.Yes
				? ArchiveCommitCheck.SaveAsInstead : ArchiveCommitCheck.Cancel;
		}

		// Writes the saved working WAD back into the archive. Called with resources suspended; resumes them on failure.
		private bool CommitToArchive()
		{
			archivecommitpending = true;
			try
			{
				ZipEntryRecord written = ZipEntryReplacer.Replace(archivesource, filepathname, ArchiveMapSource.DateTimeToDos(DateTime.Now), BackupArchiveEntry);
				archivesource.Update(written);
				archivecommitpending = false;
			}
			catch(Exception e) when(e is IOException || e is InvalidDataException || e is ZipNotWritableException || e is UnauthorizedAccessException || e is NotSupportedException)
			{
				data.Resume();
				General.WriteLogLine("Writing the map back into \"" + archivesource.ArchivePath + "\" failed: " + e.Message);
				string state = File.Exists(archivesource.ArchivePath) ? "The archive is unchanged and the map is still unsaved." : "The archive is missing; the message above says where its new contents are.";
				General.ShowErrorMessage("Unable to write the map back into \"" + archivesource.ArchivePath + "\":\n" + e.Message + "\n\n" + state, MessageBoxButtons.OK);
				General.MainWindow.UpdateMapChangedStatus();
				return false;
			}

			// The archive is written; a working copy time stamp that won't stick only affects crash restore
			try { File.SetLastWriteTime(filepathname, archivesource.EntryTime); }
			catch(Exception e) when(e is IOException || e is UnauthorizedAccessException) { General.WriteLogLine("Warning: " + e.Message); }
			General.WriteLogLine("Map written back into \"" + archivesource.DisplayName + "\"");
			return true;
		}

		// Puts the archive's entry back into the working WAD, dropping saved changes that never reached the archive
		private void RestoreWorkingFromArchive()
		{
			string restored = filepathname + ".restore";
			data.Suspend();
			try
			{
				ZipDirectory zip;
				using(FileStream s = File.Open(archivesource.ArchivePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
				{
					zip = ZipDirectory.Read(s);
					int matches;
					ZipEntryRecord entry = archivesource.FindByName(zip, out matches);
					if(entry == null) throw new InvalidDataException("the archive no longer holds exactly one \"" + archivesource.EntryName + "\"");
					using(FileStream output = File.Create(restored))
						zip.Extract(s, entry, output);
					archivesource.Update(entry);
				}

				File.Copy(restored, filepathname, true);
				File.SetLastWriteTime(filepathname, archivesource.EntryTime);
				archivecommitpending = false;
				General.WriteLogLine("Working copy of \"" + archivesource.DisplayName + "\" restored from the archive");
			}
			catch(Exception e) when(e is IOException || e is InvalidDataException || e is UnauthorizedAccessException || e is NotSupportedException)
			{
				General.ErrorLogger.Add(ErrorType.Warning, "Could not restore \"" + archivesource.DisplayName + "\" from the archive, so its unsaved changes stay in the working copy: " + e.Message);
			}
			finally
			{
				try { if(File.Exists(restored)) File.Delete(restored); }
				catch(IOException) { }
				data.Resume();
			}
		}

		// The entry's previous contents go to <store>/<entry>/<file>.backup1..3 before the archive is replaced
		private void BackupArchiveEntry(Stream archive, ZipDirectory zip, ZipEntryRecord entry)
		{
			archivestore.EnsureEntryFolder(archivesource);
			string basepath = archivestore.EntryFileBase(archivesource);
			string newbackup = basepath + ".backup.new";
			try
			{
				using(FileStream output = File.Create(newbackup))
					zip.Extract(archive, entry, output);
				if(File.Exists(basepath + ".backup3")) File.Delete(basepath + ".backup3");
				if(File.Exists(basepath + ".backup2")) File.Move(basepath + ".backup2", basepath + ".backup3");
				if(File.Exists(basepath + ".backup1")) File.Move(basepath + ".backup1", basepath + ".backup2");
				File.Move(newbackup, basepath + ".backup1");
			}
			catch
			{
				try { if(File.Exists(newbackup)) File.Delete(newbackup); }
				catch(IOException) { }
				catch(UnauthorizedAccessException) { }
				throw;
			}
		}

		// Initializes for an existing map
		internal bool InitializeOpenMap(string filepathname, MapOptions options)
		{
			if(!InteractionLog.Enabled) return InitializeOpenMapCore(filepathname, options);
			return InteractionLog.TimeMap("mapload", "load", this, null, () => InitializeOpenMapCore(filepathname, options));
		}

		private bool InitializeOpenMapCore(string filepathname, MapOptions options) 
		{
			WAD mapwad;

#if DEBUG
			DebugConsole.Clear();
#endif

			// Apply settings
			this.filetitle = Path.GetFileName(filepathname);
			this.filepathname = filepathname;
			this.changed = false;
			this.maploading = true; //mxd
			this.options = options;

			General.WriteLogLine("Opening map \"" + options.CurrentName + "\" with configuration \"" + options.ConfigFile + "\"");

			// Initiate graphics
			General.WriteLogLine("Initializing graphics device...");
			graphics = new RenderDevice(General.MainWindow.Display);

			// Create renderers
			renderer2d = new Renderer2D(graphics);
			renderer3d = new Renderer3D(graphics);

			// Load game configuration
			General.WriteLogLine("Loading game configuration...");
			configinfo = General.GetConfigurationInfo(options.ConfigFile);
			config = new GameConfiguration(configinfo.Configuration);
			texturehistory = new TextureHistory(General.Settings.TextureHistorySize, config.MixTexturesFlats);
			UpdateFavorites();
			origmapconfigname = configinfo.Filename;//mxd
			configinfo.ApplyDefaults(config);
			General.Editing.UpdateCurrentEditModes();

			// Create map data
			map = new MapSet();

			// Create temp wadfile
			DataLocation templocation = new DataLocation(DataLocation.RESOURCE_WAD, General.MakeTempFilename(temppath), false, false, false, null); //mxd
			General.WriteLogLine("Creating temporary file: " + templocation.location);
#if DEBUG
			tempwadreader = new WADReader(templocation, General.Map.Config, false, true);
#else
			try { tempwadreader = new WADReader(templocation, General.Map.Config, false, true); } catch(Exception e) 
			{
				General.ShowErrorMessage("Error while creating a temporary wad file:\n" + e.GetType().Name + ": " + e.Message, MessageBoxButtons.OK);
				return false;
			}
#endif

			// Now open the map file
			General.WriteLogLine("Opening source file: " + filepathname);
#if DEBUG
			mapwad = new WAD(filepathname, true);
#else
			try { mapwad = new WAD(filepathname, true); } catch(Exception e) 
			{
				General.ShowErrorMessage("Error while opening source wad file:\n" + e.GetType().Name + ": " + e.Message, MessageBoxButtons.OK);
				return false;
			}
#endif

			// Copy the map lumps to the temp file
			General.WriteLogLine("Copying map lumps to temporary file...");
			if (!CopyLumpsByType(mapwad, options.CurrentName, tempwadreader.WadFile, TEMP_MAP_HEADER, true, true, true, true))
			{
				// Ooops, the map doesn't exit. This should only happend when run from the command line using the "-map" parameter
				General.ErrorLogger.Add(ErrorType.Error, $"Map \"{options.CurrentName}\" does not exist in file \"{filepathname}\".");

				// Close the map file
				mapwad.Dispose();

				return false;
			}

			// Close the map file
			mapwad.Dispose();
			DetectExternalBehavior(false);

			//mxd. Create MapSet
			bool maprestored;
			if(!CreateMapSet(map, filepathname, options, out maprestored)) return false;

			// Load data manager
			General.WriteLogLine("Loading data resources...");
			data = new DataManager { MaterialOverlays = MaterialOverlays };
			DataLocation maplocation = new DataLocation(DataLocation.RESOURCE_WAD, filepathname, options.StrictPatches, false, false, null);
			data.Load(configinfo.Resources, options.Resources, maplocation);

			// Remove unused sectors
			map.RemoveUnusedSectors(true);

			//mxd. Flip linedefs with only back side
			int flipsdone = MapSet.FlipBackwardLinedefs(map.Linedefs);
			if(flipsdone > 0) General.WriteLogLine(flipsdone + " single-sided linedefs were flipped.");

			// Update structures
			options.ApplyGridSettings();
			options.ApplyCursor2DSettings();
			options.ApplyThingTypeHistory();
			options.ApplyRulerSettings();
			options.ApplyBookmarks();
			map.UpdateConfiguration();
			map.SnapAllToAccuracy();
			map.Update();
			thingsfilter.Update();

			//mxd. Update script names
			LoadACS();
			DetectExternalBehavior(true);

			//mxd. Restore selection groups
			options.ReadSelectionGroups();

			options.ReadGroups3D();
			int detachedcomments = options.ReadComments(maprestored);

			// Bind any methods
			General.Actions.BindMethods(this);

			// Set defaults
			this.visualcamera = new VisualCamera();
			General.Editing.ChangeMode(configinfo.StartMode);
			renderer2d.SetViewMode((ViewMode)General.Settings.DefaultViewMode);
			General.Settings.SetDefaultThingFlags(config.DefaultThingFlags);

			// Center map in screen
			//if(General.Editing.Mode is ClassicMode) (General.Editing.Mode as ClassicMode).CenterInScreen();

			// Autosaver
			General.AutoSaver.InitializeTimer();

			ReportDetachedComments(detachedcomments);
			SeedLightmapBake(maprestored);

			// Success
			this.changed = maprestored; //mxd
			this.maploading = false; //mxd
			DeleteRestoredBackup();
			General.WriteLogLine("Map loading done");
			OfferMaterialDrafts();
			General.MainWindow.UpdateMapChangedStatus(); //mxd
			return true;
		}

		//mxd. This switches to another map in the same wad 
		internal bool InitializeSwitchMap(MapOptions options)
		{
			if(!InteractionLog.Enabled) return InitializeSwitchMapCore(options);
			return InteractionLog.TimeMap("mapswitch", null, this, null, () => InitializeSwitchMapCore(options));
		}

		private bool InitializeSwitchMapCore(MapOptions options)
		{
#if DEBUG
			DebugConsole.Clear();
#endif

			// A declined map's failed write-back must not ride along with the next map's save
			if(archivecommitpending) RestoreWorkingFromArchive();

			this.changed = false;
			this.lightmapdropped = false;
			ClearLightmapStale();
			ResetLightmapCache("another map was opened");
			this.maploading = true;
			this.options = options;

			// Create map data
			MapSet newmap = new MapSet();
			WAD mapwad;

			// Create temp wadfile
			DataLocation templocation = new DataLocation(DataLocation.RESOURCE_WAD, General.MakeTempFilename(temppath), false, false, false, null); //mxd
			General.WriteLogLine("Creating temporary file: " + templocation.location);
			if(tempwadreader != null) tempwadreader.Dispose();

#if DEBUG
			tempwadreader = new WADReader(templocation, General.Map.Config, false, true);
#else
			try { tempwadreader = new WADReader(templocation, General.Map.Config, false, true); } catch(Exception e) 
			{
				General.ShowErrorMessage("Error while creating a temporary wad file:\n" + e.GetType().Name + ": " + e.Message, MessageBoxButtons.OK);
				return false;
			}
#endif

			// Now open the map file
			General.WriteLogLine("Opening source file: " + filepathname);
			
#if DEBUG
			mapwad = new WAD(filepathname, true);
#else
			try { mapwad = new WAD(filepathname, true); } catch(Exception e) 
			{
				General.ShowErrorMessage("Error while opening source wad file:\n" + e.GetType().Name + ": " + e.Message, MessageBoxButtons.OK);
				return false;
			}
#endif

			// Copy the map lumps to the temp file
			General.WriteLogLine("Copying map lumps to temporary file...");
			CopyLumpsByType(mapwad, options.CurrentName, tempwadreader.WadFile, TEMP_MAP_HEADER, true, true, true, true);

			// Close the map file
			mapwad.Dispose();
			DetectExternalBehavior(false);

			// Create MapSet
			bool maprestored;
			if(!CreateMapSet(newmap, filepathname, options, out maprestored)) return false;

			// And switch to it
			ChangeMapSet(newmap);
			options.ApplyCursor2DSettings();
			options.ApplyThingTypeHistory();
			options.ApplyRulerSettings();
			options.ApplyBookmarks();

			// Sector textures may've been changed 
			data.UpdateUsedTextures();

			// This will update DataManager.mapinfo only
			data.ReloadMapInfoPartial();

			// Skybox may've been changed
			data.SetupSkybox();

			// Update script names
			LoadACS();
			DetectExternalBehavior(true);

			// Restore selection groups
			options.ReadSelectionGroups();

			options.ReadGroups3D();
			int detachedcomments = options.ReadComments(maprestored);

			if(General.Editing.Mode != null)
			{
				if (General.Editing.Mode is ClassicMode)
				{
					ClassicMode mode = (ClassicMode)General.Editing.Mode;

					// biwa. Cancel current mode. This will re-engage non-volatile modes to make sure it's
					// properly initialized for the new map. Fixes issues mentioned in #196
					General.Editing.CancelMode();

					// Center map in screen or on stored coordinates
					if (options.ViewPosition.IsFinite() && !float.IsNaN(options.ViewScale))
						mode.CenterOnCoordinates(options.ViewPosition, options.ViewScale);
					else
						mode.CenterInScreen();
				}
				else if(General.Editing.Mode is VisualMode)
				{
					VisualMode mode = (VisualMode)General.Editing.Mode;

					// biwa. Cancel current mode. This will re-engage non-volatile modes to make sure it's
					// properly initialized for the new map. Fixes issues mentioned in #196
					General.Editing.CancelMode();

					// This will rebuild blockmap, among the other things
					General.Editing.Mode.OnReloadResources();

					// Update camera position
					if (options.ViewPosition.IsFinite()) mode.CenterOnCoordinates(options.ViewPosition);
				}
			}

			// Autosaver
			General.AutoSaver.InitializeTimer();

			ReportDetachedComments(detachedcomments);
			SeedLightmapBake(maprestored);

			// Success
			this.changed = maprestored;
			this.maploading = false;
			DeleteRestoredBackup();
			General.WriteLogLine("Map switching done");
			OfferMaterialDrafts();
			General.MainWindow.UpdateMapChangedStatus();
			return true;
		}

		//mxd
		private void ReportDetachedComments(int count)
		{
			LoadWarning = null;
			if(count == 0) return;
			General.WriteLogLine(count + " stored comments found no map element.");
			LoadWarning = count + (count == 1 ? " comment" : " comments") + " lost their map element. See the Comments panel.";
		}

		// A warning from the last open or map switch, shown once loading is done (an earlier status line would be overwritten)
		internal string LoadWarning { get; private set; }

		private bool CreateMapSet(MapSet newmap, string filepathname, MapOptions options, out bool maprestored)
		{
			maprestored = false;
			restoredbackup = null;
			string backuppath = GetRestorePath(filepathname, options);
			if(backuppath != null)
			{
				// Backup exists and it's newer than the map itself?
				if(File.Exists(backuppath) && File.GetLastWriteTime(backuppath) > File.GetLastWriteTime(filepathname))
				{
					if(General.ShowWarningMessage("Looks like your previous editing session has gone terribly wrong." + Environment.NewLine
						   + "Would you like to restore the map from the backup?", MessageBoxButtons.YesNo) == DialogResult.Yes)
					{
						General.WriteLogLine("Initializing map format interface " + config.FormatInterface + "...");
						io = MapSetIO.Create(config.FormatInterface, tempwadreader.WadFile, this);
						General.WriteLogLine("Restoring map from \"" + backuppath + "\"...");
						
#if DEBUG
						// Restore map
						newmap.Deserialize(SharpCompressHelper.DecompressStream(new MemoryStream(File.ReadAllBytes(backuppath))));
#else
						try
						{
							// Restore map
							newmap.Deserialize(SharpCompressHelper.DecompressStream(new MemoryStream(File.ReadAllBytes(backuppath))));

							// Deleted after the load, so a crash during it keeps the backup
							restoredbackup = backuppath;
						}
						catch(Exception e) 
						{
							General.ErrorLogger.Add(ErrorType.Error, "Unable to restore the map data structures from the backup. " + e.GetType().Name + ": " + e.Message);
							General.ShowErrorMessage("Unable to restore the map data structures from the backup.", MessageBoxButtons.OK);
							return false;
						}	
#endif
						maprestored = true;
					}
				}
			}

			// Read the map from temp file
			if(!maprestored)
			{
				newmap.BeginAddRemove();
				General.WriteLogLine("Initializing map format interface " + config.FormatInterface + "...");
				io = MapSetIO.Create(config.FormatInterface, tempwadreader.WadFile, this);
				General.WriteLogLine("Reading map data from file...");
#if DEBUG
				newmap = io.Read(newmap, TEMP_MAP_HEADER);
#else
				try { newmap = io.Read(newmap, TEMP_MAP_HEADER); } catch(Exception e) 
				{
					General.ErrorLogger.Add(ErrorType.Error, "Unable to read the map data with the specified configuration. " + e.GetType().Name + ": " + e.Message);
					General.ShowErrorMessage("Unable to read the map data with the specified configuration." + Environment.NewLine + Environment.NewLine + e.Message, MessageBoxButtons.OK);
					return false;
				}
#endif
				newmap.EndAddRemove();
			}

			return true;
		}

		#endregion

		#region ================== Save

		/// <summary>
		/// This exports the structures from memory into a WAD file with the current map format.
		/// </summary>
		public bool ExportToFile(string filepathname) 
		{
			General.Plugins.OnMapSaveBegin(SavePurpose.Testing);
			bool result = SaveMap(filepathname, SavePurpose.Testing);
			General.Plugins.OnMapSaveEnd(SavePurpose.Testing);
			return result;
		}

		/// <summary>
		/// Autosaves the map.
		/// </summary>
		/// <returns>The result of the autosave</returns>
		internal AutosaveResult AutoSave()
		{
			// If the map doesn't exist on a medium we can't make autosaves
			if (string.IsNullOrWhiteSpace(filepathname))
				return AutosaveResult.NoFileName;

			// Generat the file name. This is the current file name, a dot, and the map slot, for example
			// cacowardwinner.wad.MAP01
			// the SaveMap method will add an ".autosaveX" due to the save purpose being Autosave
			string autosavefilename = filepathname + "." + options.CurrentName;
			if(archivesource != null)
			{
				// The working WAD is in temp; an archive map's autosaves live in the archive store
				archivestore.EnsureEntryFolder(archivesource);
				autosavefilename = archivestore.EntryFileBase(archivesource) + "." + options.CurrentName;
			}
			General.Plugins.OnMapSaveBegin(SavePurpose.Autosave);
			bool result = SaveMap(autosavefilename, SavePurpose.Autosave);
			General.Plugins.OnMapSaveEnd(SavePurpose.Autosave);
			return result ? AutosaveResult.Success : AutosaveResult.Error;
		}

		/// <summary>
		/// This writes the map structures to the temporary file.
		/// </summary>
		private bool WriteMapToTempFile(StageTimer timing = null)
		{
			StatusInfo oldstatus = General.MainWindow.Status;

			// The live map is written as a copy would be; only sidedef compression needs a real copy
			bool compress = map.Sidedefs.Count > io.MaxSidedefs;
			MapSet outputset = compress ? CloneForOutput() : map;
			List<Sidedef> sides = compress ? null : map.SidedefsInWriteOrder();

			// Creating a copy's sidedefs marked the map changed, which decides whether the next save rebuilds nodes
			if(!compress && sides.Count > 0) General.Map.IsChanged = true;
			StageTimer.Mark(timing, "", "clone");

			// Do we need sidedefs compression?
			if(compress)
			{
				// Compress sidedefs
				int initialsidescount = outputset.Sidedefs.Count; //mxd
				General.MainWindow.DisplayStatus(StatusType.Busy, "Compressing sidedefs...");
				outputset.CompressSidedefs();

				// Check if it still doesnt
				if(outputset.Sidedefs.Count > io.MaxSidedefs)
				{
					// Problem! Can't save the map like this!
					General.ShowErrorMessage("Unable to save the map: there are too many unique sidedefs!" + Environment.NewLine + Environment.NewLine
						+ "Sidedefs before compression: " + initialsidescount + Environment.NewLine
						+ "Sidedefs after compression: " + outputset.Sidedefs.Count
						+ " (" + (outputset.Sidedefs.Count - io.MaxSidedefs) + " sidedefs above the limit)", MessageBoxButtons.OK);
					General.MainWindow.DisplayStatus(oldstatus);
					return false;
				}
			}

			// Check things
			if(map.Things.Count > io.MaxThings)
			{
				General.ShowErrorMessage("Unable to save the map: There are too many things!", MessageBoxButtons.OK);
				General.MainWindow.DisplayStatus(oldstatus);
				return false;
			}

			// Check sectors
			if(map.Sectors.Count > io.MaxSectors)
			{
				General.ShowErrorMessage("Unable to save the map: There are too many sectors!", MessageBoxButtons.OK);
				General.MainWindow.DisplayStatus(oldstatus);
				return false;
			}

			// Check linedefs
			if(map.Linedefs.Count > io.MaxLinedefs)
			{
				General.ShowErrorMessage("Unable to save the map: There are too many linedefs!", MessageBoxButtons.OK);
				General.MainWindow.DisplayStatus(oldstatus);
				return false;
			}

			// Check vertices
			if(map.Vertices.Count > io.MaxVertices)
			{
				General.ShowErrorMessage("Unable to save the map: There are too many vertices!", MessageBoxButtons.OK);
				General.MainWindow.DisplayStatus(oldstatus);
				return false;
			}

			// TODO: Check for more limitations

			// Write to temporary file
			General.WriteLogLine("Writing map data structures to file...");
			int index = Math.Max(0, tempwadreader.WadFile.FindLumpIndex(TEMP_MAP_HEADER));
			if(compress)
			{
				// The compressed copy is written in its own array order, its 3D start flags already cleared
				io.Write(outputset, TEMP_MAP_HEADER, index, new MapOutputView(new List<Sidedef>(outputset.Sidedefs), null));
				outputset.Dispose();
			}
			else
			{
				HashSet<Thing> startthings = new HashSet<Thing>();
				foreach(Thing t in map.Things)
					if(t.Type == config.Start3DModeThingType) startthings.Add(t);
				io.Write(map, TEMP_MAP_HEADER, index, new MapOutputView(sides, startthings));
			}

			// A baked lightmap indexes the nodes of the TEXTMAP it was baked from
			string droppedlightmap = RemoveStaleLightmap(tempwadreader.WadFile, TEMP_MAP_HEADER);
			if(droppedlightmap != null)
			{
				General.WriteLogLine("Removed the baked LIGHTMAP (" + droppedlightmap + ") because the map data was rewritten.");
				lightmapdropped = true;
				lightmapstale = true;
			}

			General.MainWindow.DisplayStatus(oldstatus);
			return true;
		}

		// The map data as it is written out; the lightmap bake writes its input from the same copy
		private MapSet CloneForOutput()
		{
			// Make a copy of the map data
			MapSet outputset = map.Clone();

			// Remove all flags from all 3D Start things
			foreach(Thing t in outputset.Things)
			{
				if(t.Type == config.Start3DModeThingType)
				{
					// We're not using SetFlag here, this doesn't have to be undone.
					// Please note that this is totally exceptional!
					List<string> flagkeys = new List<string>(t.Flags.Keys);
					foreach(string k in flagkeys) t.Flags[k] = false;
				}
			}

			return outputset;
		}

		// IsSaving holds the crash handler's kill off while the target file is being rewritten
		internal bool SaveMap(string newfilepathname, SavePurpose purpose)
		{
			if(!InteractionLog.Enabled) return SaveMapCore(newfilepathname, purpose);
			return InteractionLog.TimeMap("mapsave", null, this, purpose.ToString(), () => SaveMapCore(newfilepathname, purpose));
		}

		private bool SaveMapCore(string newfilepathname, SavePurpose purpose)
		{
			issaving = true;
			try { return SaveMapBody(newfilepathname, purpose); }
			finally { issaving = false; }
		}

		// Initializes for an existing map
		private bool SaveMapBody(string newfilepathname, SavePurpose purpose)
		{
			// Add the autosave suffix. As all existing autosave will be shifted up this is static
			if (purpose == SavePurpose.Autosave)
				newfilepathname += ".autosave1";

			string settingsfile;
			bool includenodes;
			bool fileexists = File.Exists(newfilepathname); //mxd

			General.WriteLogLine("Saving map to file: " + newfilepathname);
			StageTimer timing = new StageTimer("Save");

			//mxd. Official IWAD check...
			if(fileexists)
			{
				WAD hashtest = new WAD(newfilepathname, true);
				if(hashtest.IsOfficialIWAD)
				{
					General.WriteLogLine("Map saving aborted: attempt to modify an official IWAD");
					General.ShowErrorMessage("Official IWADs should not be modified.\nConsider making a PWAD instead", MessageBoxButtons.OK);
					return false;
				}

				hashtest.Dispose();
			}
			timing.Mark("checks");

			// Do script stuff if not autosaving
			if (purpose != SavePurpose.Autosave)
			{
				// Scripts changed?
				bool localscriptschanged = CheckScriptChanged();

				// If the scripts window is open, save the scripts first
				if (IsScriptsWindowOpen) scriptwindow.Editor.ImplicitSave();

				// Only recompile scripts when the scripts have changed or there are compiler errors (mxd)
				// (not when only the map changed)
				if ((localscriptschanged || errors.Count > 0) && !CompileScriptLumps())
				{
					// Compiler failure
					if (errors.Count > 0)
						General.ShowErrorMessage("Error while compiling scripts: " + errors[0].description, MessageBoxButtons.OK);
					else
						General.ShowErrorMessage("Unknown compiler error while compiling scripts!", MessageBoxButtons.OK);
				}
				else if (errors.Count > 0 && purpose != SavePurpose.Testing)
				{
					// The compile ran but failed, so BEHAVIOR keeps its last good build
					ReportScriptCompileErrors();
				}

				// Show script window if there are any errors and we are going to test the map
				// and always update the errors on the scripts window.
				if ((errors.Count > 0) && (scriptwindow == null) && (purpose == SavePurpose.Testing)) ShowScriptEditor();
				if (scriptwindow != null) scriptwindow.Editor.ShowErrors(errors, false);
			}
			timing.Mark("scripts");

			// Only write the map and rebuild nodes when the actual map has changed
			// (not when only scripts have changed)
			if(changed || RerouteToLightmapBake(purpose))
			{
				// Write the current map structures to the temp file
				if(!WriteMapToTempFile(timing)) return false;
				timing.Mark("write temp");

				// Only build nodes when not autosaving
				if (purpose != SavePurpose.Autosave && ApplyLightmapBake())
				{
					// The bake's nodes, lightmap and TEXTMAP stand in for a nodebuilder run
					includenodes = true;
					timing.Mark("nodes setup");
				}
				else if (purpose != SavePurpose.Autosave)
				{
					// Get the corresponding nodebuilder
					string nodebuildername = (purpose == SavePurpose.Testing) ? configinfo.NodebuilderTest : configinfo.NodebuilderSave;

					// Build the nodes
					StatusInfo oldstatus = General.MainWindow.Status;
					General.MainWindow.DisplayStatus(StatusType.Busy, "Building map nodes...");
					timing.Mark("nodes setup");
					includenodes = (!string.IsNullOrEmpty(nodebuildername) && BuildNodes(nodebuildername, true, timing));
					General.MainWindow.DisplayStatus(oldstatus);
				}
				else
				{
					includenodes = false;
					timing.Mark("nodes setup");
				}
				timing.Mark("nodes");

				//mxd. Compress temp file...
				tempwadreader.WadFile.Compress();
				timing.Mark("compress");
			}
			else 
			{
				// Check if we have nodebuilder lumps
				includenodes = VerifyNodebuilderLumps(tempwadreader.WadFile, TEMP_MAP_HEADER);
				timing.Mark("nodes setup");
			}

			// Nodebuild lumps, LIGHTMAP among them, are only copied out with includenodes
			savedwithlightmap = includenodes && FindLightmapIndex(tempwadreader.WadFile, TEMP_MAP_HEADER) > -1;

			//mxd. Target file is read-only?
			if(fileexists)
			{
				FileInfo info = new FileInfo(newfilepathname);
				if(info.IsReadOnly)
				{
					if(General.ShowWarningMessage("Unable to save the map: target file is read-only.\nRemove read-only flag and save the map anyway?", MessageBoxButtons.YesNo) == DialogResult.Yes)
					{
						General.WriteLogLine("Removing read-only flag from the map file...");
						try
						{
							info.IsReadOnly = false;
						}
						catch(Exception e)
						{
							General.ShowErrorMessage("Failed to remove read-only flag from \"" + filepathname + "\":" + Environment.NewLine + Environment.NewLine + e.Message, MessageBoxButtons.OK);
							General.WriteLogLine("Failed to remove read-only flag from \"" + filepathname + "\":" + e.Message);
							return false;
						}
					}
					else
					{
						General.WriteLogLine("Map saving cancelled...");
						return false;
					}
				}
			}

			// Suspend data resources
			data.Suspend();
			timing.Mark("suspend");

			//mxd. Check if the target file is locked
			if(fileexists)
			{
				FileLockChecker.FileLockCheckResult checkresult = FileLockChecker.CheckFile(newfilepathname);
				if(!string.IsNullOrEmpty(checkresult.Error))
				{
					if(checkresult.Processes.Count > 0)
					{
						string rest = Environment.NewLine + "Press 'Retry' to close " + (checkresult.Processes.Count > 1 ? "all processes" : "the process")
							+ " and retry." + Environment.NewLine + "Press 'Cancel' to cancel saving.";

						if(General.ShowErrorMessage(checkresult.Error + rest, MessageBoxButtons.RetryCancel) == DialogResult.Retry)
						{
							// Close all processes
							foreach(Process process in checkresult.Processes)
							{
								try
								{
									if(!process.HasExited) process.Kill();
								}
								catch(Exception e)
								{
									General.ShowErrorMessage("Failed to close " + Path.GetFileName(process.MainModule.FileName) + ":" + Environment.NewLine + Environment.NewLine + e.Message, MessageBoxButtons.OK);
									data.Resume();
									General.WriteLogLine("Map saving failed: failed to close " + Path.GetFileName(process.MainModule.FileName));
									return false;
								}
							}

							// Retry
							data.Resume();
							General.WriteLogLine("Map saving restarted...");
							return SaveMap(newfilepathname, purpose);
						}
						else
						{
							data.Resume();
							General.WriteLogLine("Map saving cancelled...");
							return false;
						}
					}
					else
					{
						General.ShowErrorMessage(checkresult.Error, MessageBoxButtons.OK);
						data.Resume();
						General.WriteLogLine("Map saving failed: " + checkresult.Error);
						return false;
					}
				}
			}

			timing.Mark("lock check");

			// Determine original map name
			string origmapname = (!string.IsNullOrEmpty(options.PreviousName) && purpose != SavePurpose.IntoFile) ? options.PreviousName : options.CurrentName;

			// The map is built in a sibling file and swapped in at the end, so a failure leaves the target intact
			WadSaveTransaction transaction = null;
			bool renamefailed = false;
			bool replacing = (purpose != SavePurpose.IntoFile) && (newfilepathname != filepathname);

			// [ZZ] We really want to tell apart saving into current archive from saving into a new one.
			//      Treat "save as" into the current archive as normal save.
			bool isSaveAs = (purpose == SavePurpose.AsNewFile) && (newfilepathname != filepathname);

			// Save As rebuilds from the current file, other saves into a different file start empty
			string basefile = null;
			if(isSaveAs) { if(File.Exists(filepathname)) basefile = filepathname; }
			else if(!replacing && File.Exists(newfilepathname)) basefile = newfilepathname;

			try 
			{
				if(fileexists) 
				{
					// mxd. Check if target wad already has a map with the same name
					if(purpose == SavePurpose.IntoFile) 
					{
						WAD wad = new WAD(newfilepathname, true);
                        int mapindex = FindAndRemoveMap(wad, origmapname, false);
						wad.Dispose();

						if(mapindex != -1 && MessageBox.Show(General.MainWindow, "Target file already contains map \"" + origmapname + "\"\nDo you want to replace it?", "Map already exists!", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.No) 
						{
							data.Resume();
							General.WriteLogLine("Map saving cancelled...");
							return false;
						}
					}
				}

				transaction = new WadSaveTransaction(newfilepathname, basefile);
				timing.Mark("transaction open");

				// Copy map lumps to target file
				if(!CopyLumpsByType(tempwadreader.WadFile, TEMP_MAP_HEADER, transaction.Wad, origmapname, true, true, includenodes, true, true, timing))
					throw new IOException("the map was not found in the temporary file");

				// mxd. Was the map renamed?
				if(options.LevelNameChanged && purpose != SavePurpose.IntoFile)
				{
					General.WriteLogLine("Changing map name from \"" + options.PreviousName + "\" to \"" + options.CurrentName + "\"");

					// Find the map header in target
					int index = transaction.Wad.FindLumpIndex(options.PreviousName);
					if(index > -1)
					{
						// Rename the map lump name
						transaction.Wad.Lumps[index].Rename(options.CurrentName);
					}
					else
					{
						// Houston, we've got a problem!
						General.ShowErrorMessage("Error renaming map lump name: the original map lump could not be found!", MessageBoxButtons.OK);
						renamefailed = true;
					}
				}

				timing.Mark("copy lumps");
				transaction.Seal();
				timing.Mark("seal");

				// Rotate backups and autosaves only once the new file is complete
				if(fileexists)
				{
					if (purpose == SavePurpose.Autosave)
					{
						string autosavefilepathname = Path.Combine(Path.GetDirectoryName(newfilepathname), Path.GetFileNameWithoutExtension(newfilepathname));

						// Delete the last autosave if it exists
						if (File.Exists($"{autosavefilepathname}.autosave{General.Settings.AutosaveCount}"))
							File.Delete($"{autosavefilepathname}.autosave{General.Settings.AutosaveCount}");

						// Move all other autosaves up by one
						for (int i = General.Settings.AutosaveCount-1; i > 0; i--)
						{
							if (File.Exists($"{autosavefilepathname}.autosave{i}"))
								File.Move($"{autosavefilepathname}.autosave{i}", $"{autosavefilepathname}.autosave{i + 1}");
						}
					}
					else if(archivesource == null || newfilepathname != filepathname)
					{
						// Backup existing file, if any. Copy first, so a failed copy ages no backup.
						// Not for an archive map's working WAD, which lives in temp; the archive commit backs up the entry.
						string newbackup = newfilepathname + ".backup.new";
						try
						{
							File.Copy(newfilepathname, newbackup, true);
							if (File.Exists(newfilepathname + ".backup3")) File.Delete(newfilepathname + ".backup3");
							if (File.Exists(newfilepathname + ".backup2")) File.Move(newfilepathname + ".backup2", newfilepathname + ".backup3");
							if (File.Exists(newfilepathname + ".backup1")) File.Move(newfilepathname + ".backup1", newfilepathname + ".backup2");
							File.Move(newbackup, newfilepathname + ".backup1");
						}
						catch
						{
							try { if(File.Exists(newbackup)) File.Delete(newbackup); }
							catch(IOException) { }
							catch(UnauthorizedAccessException) { }
							throw;
						}
					}
				}
				timing.Mark("backup");

				transaction.Swap();
			}
			catch(Exception e)
			{
				// Resume before the dialog, so an autosave during it finds the resources open
				try
				{
					if(transaction != null) transaction.Dispose();
				}
				finally
				{
					data.Resume();
				}

				General.WriteLogLine("Map saving failed: " + e.Message);
				General.ShowErrorMessage("Unable to write the map to target file \"" + newfilepathname + "\":\n" + e.Message, MessageBoxButtons.OK);
				return false;
			}

			// The save has succeeded, so nothing from here on may report a failure
			transaction.Dispose();
			if(!string.IsNullOrEmpty(transaction.MetadataWarning)) General.WriteLogLine("Warning: " + transaction.MetadataWarning);

			// Kill the replaced target's .dbs settings file
			if(replacing)
			{
				settingsfile = newfilepathname.Substring(0, newfilepathname.Length - 4) + ".dbs";
				try
				{
					if(File.Exists(settingsfile)) File.Delete(settingsfile);
				}
				catch(Exception e)
				{
					General.WriteLogLine("Warning: could not delete \"" + settingsfile + "\": " + e.Message);
				}
			}

			// Rename state changes only now, so a failed save keeps the rename for the next one.
			// A test or autosave copy isn't the map's file, so the rename stays pending for the next real save
			if(options.LevelNameChanged && purpose != SavePurpose.Testing && purpose != SavePurpose.Autosave)
			{
				if(renamefailed) options.CurrentName = options.PreviousName;
				options.PreviousName = string.Empty;
			}

			// The working WAD is complete and current, so a failed commit can be retried by the next save
			if(archivesource != null && newfilepathname == filepathname && purpose != SavePurpose.Testing && purpose != SavePurpose.Autosave)
			{
				if(!CommitToArchive()) return false;
			}

			timing.Mark("swap");

			// Resume data resources
			data.Resume();
			timing.Mark("resume");

			// Not saved for testing or autosave purpose?
			if(purpose != SavePurpose.Testing && purpose != SavePurpose.Autosave) 
			{
				// Saved in a different file?
				if(newfilepathname != filepathname)
				{
					// A map opened from an archive now lives in the new file
					if(archivesource != null)
					{
						General.WriteLogLine("Map detached from \"" + archivesource.DisplayName + "\"");
						archivesource = null;
						archivestore = null;
						archivecommitpending = false;
					}

					// Keep new filename
					filepathname = newfilepathname;
					filetitle = Path.GetFileName(filepathname);

					// Reload resources
					ReloadResources(true, false);
					timing.Mark("reload resources");
				}

				// The saved map now uses exactly the generated textures it shows
				try { AlignedFlatBaker.UpdateUsersAfterSave(); }
				catch(Exception e) { General.ErrorLogger.Add(ErrorType.Warning, "Generated texture users weren't updated. " + e.GetType().Name + ": " + e.Message); }

				try 
				{
					// Open or create the map settings
					settingsfile = SettingsFilePath(newfilepathname);
					options.WriteConfiguration(settingsfile);
				} 
				catch(Exception e) 
				{
					// Warning only
					General.ErrorLogger.Add(ErrorType.Warning, "Could not write the map settings configuration file. " + e.GetType().Name + ": " + e.Message);
				}

				// Autosaver
				General.AutoSaver.InitializeTimer();

				// Changes saved
				changed = false;
				scriptschanged = false;
				if(undoredo != null) undoredo.InvalidateChangedBaseline();
			}

			// Once, on the next save into a file; autosave and Test leave it pending, and so does an
			// auto-bake, whose resave writes the lightmap or whose failure reports the drop
			autobakeaftersave = AutoBakeDueAfterSave(purpose);
			if(lightmapdropped && ReportsLightmapDrop(purpose) && !autobakeaftersave) ReportLightmapDrop();
			timing.Mark("after save");

			// Success!
			General.WriteLogLine("Map saving done");
			General.MainWindow.UpdateMapChangedStatus(); //mxd
			timing.Done();
			return true;
		}

		//mxd. Don't save the map if it was not changed
		internal bool MapSaveRequired(string newfilepathname, SavePurpose purpose)
		{
			return (changed || scriptschanged || archivecommitpending || CheckScriptChanged() || options.LevelNameChanged || newfilepathname != filepathname || purpose != SavePurpose.Normal);
		}

		// Logs the last compile's errors as one save error, also when an up-to-date map skips the save
		internal void ReportScriptCompileErrors()
		{
			if(errors.Count == 0) return;
			ScriptConfiguration acscfg = General.GetScriptConfiguration(ScriptType.ACS);
			General.ErrorLogger.Add(ErrorType.Error, DescribeScriptCompileErrors(errors, acscfg != null ? acscfg.Description : null));
			General.ErrorLogger.IsErrorAdded = true;
		}

		//mxd. Saves .dbs file
		internal bool SaveSettingsFile(string newfilepathname)
		{
			try 
			{
				string settingsfile = SettingsFilePath(newfilepathname);
				options.WriteConfiguration(settingsfile);
			}
			catch(Exception e)
			{
				// Warning only
				General.ErrorLogger.Add(ErrorType.Warning, "Could not write the map settings configuration file. " + e.GetType().Name + ": " + e.Message);
				return false;
			}

			return true;
		}

		//mxd
		internal void SaveMapBackup()
		{
			if(isdisposed || map == null || map.IsDisposed || string.IsNullOrEmpty(filepathname) || options == null)
			{
				General.WriteLogLine("Map backup saving failed: required structures already disposed...");
				return;
			}

#if !DEBUG
			try
			{
#endif
				string backuppath = GetRestorePath(filepathname, options);
				if(backuppath != null)
				{
					// Make backup file path
					if(!Directory.Exists(General.MapRestorePath)) Directory.CreateDirectory(General.MapRestorePath);

					// Export map
					MemoryStream ms = map.Serialize();
					ms.Seek(0, SeekOrigin.Begin);
					WriteBackupFile(backuppath, SharpCompressHelper.CompressStream(ms).ToArray());

					// Log it
					General.WriteLogLine("Map backup saved to \"" + backuppath + "\"");
				}
				else
				{
					// Log it
					General.WriteLogLine("Map backup saving failed: invalid map WAD name");
				}
#if !DEBUG
			}
			catch(Exception e)
			{
				// Log it
				General.WriteLogLine("Map backup saving failed: " + e.Source + ": " + e.Message);
			}
#endif
		}

		// Writes beside the target and swaps it in, so a failed write never leaves a truncated backup
		internal static void WriteBackupFile(string path, byte[] data)
		{
			string temp = path + ".tmp";
			File.WriteAllBytes(temp, data);
			if(File.Exists(path)) File.Replace(temp, path, null);
			else File.Move(temp, path);
		}

		private void DeleteRestoredBackup()
		{
			if(restoredbackup == null) return;
			string path = restoredbackup;
			restoredbackup = null;
			try { File.Delete(path); }
			catch(Exception e) { General.WriteLogLine("Unable to delete the restored map backup \"" + path + "\": " + e.GetType().Name + ": " + e.Message); }
		}

		#endregion

		#region ================== Nodebuild

		/// <summary>
		/// This stores the current structures in memory to the temporary file and rebuilds the nodes.
		/// The 'nodebuildername' must be a valid nodebuilder configuration profile.
		/// Returns True on success, False when failed.
		/// </summary>
		public bool RebuildNodes(string nodebuildername, bool failaswarning)
		{
			bool result;

			// Write the current map structures to the temp file
			if(!WriteMapToTempFile()) return false;

			// Build the nodes
			StatusInfo oldstatus = General.MainWindow.Status;
			General.MainWindow.DisplayStatus(StatusType.Busy, "Building map nodes...");
			if(!string.IsNullOrEmpty(nodebuildername))
				result = BuildNodes(nodebuildername, failaswarning);
			else
				result = false;
			General.MainWindow.DisplayStatus(oldstatus);

			//mxd. Compress temp file...
			tempwadreader.WadFile.Compress();

			return result;
		}

		// This builds the nodes in the temproary file with the given configuration name
		private bool BuildNodes(string nodebuildername, bool failaswarning, StageTimer timing = null)
		{
			bool lumpscomplete = false;
			WAD buildwad;

			// Find the nodebuilder
			NodebuilderInfo nodebuilder = General.GetNodebuilderByName(nodebuildername);
			if(nodebuilder == null) 
			{
				// Problem! Can't find that nodebuilder!
				General.ShowWarningMessage("Unable to build the nodes: The configured nodebuilder cannot be found.\nPlease check your game configuration settings!", MessageBoxButtons.OK);
				return false;
			}
			else 
			{
				// Create the compiler interface that will run the nodebuilder
				// This automatically creates a temporary directory for us
				Compiler compiler = nodebuilder.CreateCompiler();

				// Make temporary filename
				string tempfile1 = General.MakeTempFilename(compiler.Location);

				// Make the temporary WAD file
				General.WriteLogLine("Creating temporary build file: " + tempfile1);
#if DEBUG
				buildwad = new WAD(tempfile1);
#else
				try { buildwad = new WAD(tempfile1); }
				catch(Exception e)
				{
					General.ShowErrorMessage("Error while creating a temporary wad file:\n" + e.GetType().Name + ": " + e.Message, MessageBoxButtons.OK);
					return false;
				}
#endif

				// Determine source file
				string sourcefile = (filepathname.Length > 0 ? filepathname : tempwadreader.WadFile.Filename);

				//mxd.
				RemoveUnneededLumps(tempwadreader.WadFile, TEMP_MAP_HEADER, true);

				// Copy lumps to buildwad
				General.WriteLogLine("Copying map lumps to temporary build file...");
				StageTimer.Mark(timing, "", "nodes input");
				CopyLumpsByType(tempwadreader.WadFile, TEMP_MAP_HEADER, buildwad, BUILD_MAP_HEADER, true, false, false, true, false, timing, "nodes in ");

				// Close buildwad
				buildwad.Dispose();

				// Does the nodebuilder require an output file?
				string tempfile2;
				if(nodebuilder.HasSpecialOutputFile) 
				{
					// Make a temporary output file for the nodebuilder
					tempfile2 = General.MakeTempFilename(compiler.Location);
					General.WriteLogLine("Temporary output file: " + tempfile2);
				}
				else 
				{
					// Output file is same as input file
					tempfile2 = tempfile1;
				}

				// Run the nodebuilder
				compiler.Parameters = nodebuilder.Parameters;
				compiler.InputFile = Path.GetFileName(tempfile1);
				compiler.OutputFile = Path.GetFileName(tempfile2);
				compiler.SourceFile = sourcefile;
				compiler.WorkingDirectory = Path.GetDirectoryName(tempfile1);
				bool compiled = compiler.Run();
				StageTimer.Mark(timing, "", "nodes run");
				if(compiled)
				{
					// Open the output file
					try { buildwad = new WAD(tempfile2); } 
					catch(Exception e) 
					{
						General.WriteLogLine(e.GetType().Name + " while reading build wad file: " + e.Message);
						buildwad = null;
					}

					if(buildwad != null) 
					{
						// Output lumps complete?
						lumpscomplete = VerifyNodebuilderLumps(buildwad, BUILD_MAP_HEADER);
					}

					if(lumpscomplete) 
					{
						// Copy nodebuilder lumps to temp file
						General.WriteLogLine("Copying nodebuilder lumps to temporary file...");
						CopyLumpsByType(buildwad, BUILD_MAP_HEADER, tempwadreader.WadFile, TEMP_MAP_HEADER, false, false, true, false, false, timing, "nodes out ");

						// zdbsp's TEXTMAP replaces ours without the UDMF blocks it doesn't know, so put those back
						if(io is UniversalMapSetIO) RestoreUnknownUDMFData(tempwadreader.WadFile, TEMP_MAP_HEADER);
					}
					else 
					{
						//mxd. collect errors
						string compilererrors = string.Empty;
						foreach(CompilerError e in compiler.Errors)
							compilererrors += Environment.NewLine + e.description;

						// Nodebuilder did not build the lumps!
						if(failaswarning)
							General.ShowWarningMessage("Unable to build the nodes: The nodebuilder failed to build the expected data structures.\nThe map will be saved without the nodes." + (compiler.Errors.Length > 0 ? Environment.NewLine + compilererrors : string.Empty), MessageBoxButtons.OK);
						else
							General.ShowErrorMessage("Unable to build the nodes: The nodebuilder failed to build the expected data structures." + (compiler.Errors.Length > 0 ? Environment.NewLine + compilererrors : string.Empty), MessageBoxButtons.OK);
					}

					// Done with the build wad
					if(buildwad != null) buildwad.Dispose();
				}
				else //mxd
				{
					//collect errors
					string compilererrors = string.Empty;
					foreach(CompilerError e in compiler.Errors)
						compilererrors += Environment.NewLine + e.description;

					// Nodebuilder did not build the lumps!
					General.ShowErrorMessage("Unable to build the nodes: The nodebuilder failed to build the expected data structures" + (compiler.Errors.Length > 0 ? ":" + Environment.NewLine + compilererrors : "."), MessageBoxButtons.OK);
				}

				// Clean up
				compiler.Dispose();
				StageTimer.Mark(timing, "", "nodes output");

				// Let the plugins know
				if(lumpscomplete) General.Plugins.OnMapNodesRebuilt();

				// Return result
				return lumpscomplete;
			}
		}

		private void RestoreUnknownUDMFData(WAD wad, string mapheader)
		{
			if(map.UnknownUDMFData.Count == 0) return;

			int headerindex = wad.FindLumpIndex(mapheader);
			int lumpindex = (headerindex > -1) ? FindSpecificLump(wad, "TEXTMAP", headerindex, mapheader, config.MapLumps) : -1;
			if(lumpindex < 0) return;

			Lump lump = wad.Lumps[lumpindex];
			lump.Stream.Seek(0, SeekOrigin.Begin);
			string missing = UniversalStreamWriter.MissingUnknownData(UniversalStreamReader.ReadLines(lump.Stream), map.UnknownUDMFData);
			if(missing == null) return;

			General.WriteLogLine("Restoring UDMF data the nodebuilder dropped from TEXTMAP...");
			byte[] olddata = lump.Stream.ReadAllBytes();
			byte[] extra = UniversalStreamReader.ENCODING.GetBytes("\r\n" + missing);
			wad.RemoveAt(lumpindex);
			Lump newlump = wad.Insert("TEXTMAP", lumpindex, olddata.Length + extra.Length);
			newlump.Stream.Seek(0, SeekOrigin.Begin);
			newlump.Stream.Write(olddata, 0, olddata.Length);
			newlump.Stream.Write(extra, 0, extra.Length);
		}

		// This verifies if the nodebuilder lumps exist in a WAD file
		private bool VerifyNodebuilderLumps(WAD wad, string mapheader) 
		{
			bool lumpscomplete = false;

			// Find the map header in source
			int srcindex = wad.FindLumpIndex(mapheader);
			
			if(srcindex > -1) 
			{
				// Go for all the map lump names
				lumpscomplete = true;
				
				foreach(KeyValuePair<string, MapLumpInfo> group in config.MapLumps) 
				{
					// Check if this lump should exist
					if(group.Value.NodeBuild && !group.Value.AllowEmpty && group.Value.Required) 
					{
						//mxd
						string lumpname = group.Key;
						if(lumpname.Contains(CONFIG_MAP_HEADER)) lumpname = lumpname.Replace(CONFIG_MAP_HEADER, mapheader);
						
						// Find the lump in the source
						if(wad.FindLump(lumpname, srcindex, srcindex + config.MapLumps.Count + 2) == null) 
						{
							// Missing a lump!
							lumpscomplete = false;
							break;
						}
					}
				}
			}

			return lumpscomplete;
		}

		#endregion

		#region ================== Lumps

		// This returns a copy of the requested lump stream data
		// This is copied from the temp wad file and returns null when the lump is not found
		public MemoryStream GetLumpData(string lumpname) 
		{
			Lump l = tempwadreader.WadFile.FindLump(lumpname);
			if(l != null) 
			{
				l.Stream.Seek(0, SeekOrigin.Begin);
				return new MemoryStream(l.Stream.ReadAllBytes());
			}
			return null;
		}

		// This writes a copy of the data to a lump in the temp file
		public void SetLumpData(string lumpname, MemoryStream lumpdata) 
		{
			int insertindex = tempwadreader.WadFile.Lumps.Count;

			// Remove the lump if it already exists
			int li = tempwadreader.WadFile.FindLumpIndex(lumpname);
			if(li > -1)
			{
				insertindex = li;
				tempwadreader.WadFile.RemoveAt(li);
			}

			// Insert new lump
			Lump l = tempwadreader.WadFile.Insert(lumpname, insertindex, (int)lumpdata.Length);
			l.Stream.Seek(0, SeekOrigin.Begin);
			lumpdata.WriteTo(l.Stream);

			//mxd. Mark the map as changed (will also update the title)
			IsChanged = true;
			undoredo.InvalidateChangedBaseline();

			// The caller clears the editor's dirty flag, so SaveMap must still know to recompile
			scriptschanged = true;
		}

		// This checks if the specified lump exists in the temp file
		public bool LumpExists(string lumpname) 
		{
			return (tempwadreader.WadFile.FindLumpIndex(lumpname) > -1);
		}

		// This creates empty lumps for those required
		private void CreateRequiredLumps(WAD target, string mapname) 
		{
			// Find the map header in target
			int headerindex = target.FindLumpIndex(mapname);
			if(headerindex == -1) 
			{
				// If this header doesnt exists in the target
				// then insert at the end of the target
				headerindex = target.Lumps.Count;
			}

			// Begin inserting at target header index
			int insertindex = headerindex;

			// Go for all the map lump names
			foreach(KeyValuePair<string, MapLumpInfo> group in config.MapLumps)
			{
				// Check if this lump is required
				if(group.Value.Required) 
				{
					// Get the lump name
					string lumpname = (group.Key.Contains(CONFIG_MAP_HEADER) ? group.Key.Replace(CONFIG_MAP_HEADER, mapname) : group.Key); //mxd

					// Check if the lump is missing at the target
					int targetindex = FindSpecificLump(target, lumpname, headerindex, mapname, config.MapLumps);
					if(targetindex == -1) 
					{
						// Determine target index
						insertindex++;
						if(insertindex > target.Lumps.Count) insertindex = target.Lumps.Count;

						// Create new, emtpy lump
						General.WriteLogLine(lumpname + " is required! Created empty lump.");
						target.Insert(lumpname, insertindex, 0, false);
					}
					else
					{
						// Move insert index
						insertindex = targetindex;
					}
				}
			}

			target.WriteHeaders(); //mxd
		}

		//mxd. This is called on tempwad, which should only have the current map inside it.
		private void RemoveUnneededLumps(WAD target, string mapname, bool glnodesonly) 
		{
			//Get the list of lumps required by current map format
			List<string> requiredLumps = new List<string>();
			foreach(KeyValuePair<string, MapLumpInfo> group in config.MapLumps) 
			{
				//this lump well be recreated by a nodebuilder when saving the map 
				//(or it won't be if the new map format or nodebuilder doesn't require / build this lump, 
				//so it will just stay there, possibly messing things up)
				if(group.Value.NodeBuild && (!glnodesonly || group.Key.ToUpperInvariant().StartsWith("GL_"))) continue; 

				string lumpname = group.Key;
				if(lumpname == CONFIG_MAP_HEADER) lumpname = mapname;
				requiredLumps.Add(lumpname);
			}

			//Remove lumps, which are not required
			List<Lump> toRemove = new List<Lump>();
			foreach(Lump lump in target.Lumps)
				if(!requiredLumps.Contains(lump.Name)) toRemove.Add(lump);

			foreach(Lump lump in toRemove) target.Remove(lump);
		}

        // [ZZ] this is the more specific case of MatchConfiguration from OpenMapOptionsForm.
        //      that code is not possible to reuse for this purpose though.
        internal static int FindAndRemoveMap(WAD target, string targetmapname, bool reallyremove)
        {
            // Cached: the lists only change when the game configurations do
            return FindAndRemoveMap(target, targetmapname, reallyremove, MapLumpLists.For(General.Configs));
        }

        internal static int FindAndRemoveMap(WAD target, string targetmapname, bool reallyremove, MapLumpLists lists)
        {
            IReadOnlyList<MapLumpLists.Entry[]> trylists = lists.Lists;
            int tgtheaderindex = -1;
            int lastindex = -1;
            
            bool writeheaders = false;
            // [ZZ] Detect and delete target map from the target archive. Note that it can be in different format compared to current one, and there can be multiple maps with the same name as well.
            //
            while (true)
            {
                int nextindex = target.FindLumpIndex(targetmapname, lastindex+1);
                // note that the original algorithm would break if you have a patch or a texture named MAP01 for example...
                // this is the case for multiple megawads that have level selection screen (Duel40-style), but luckily most of them are using the PK3 format.
                // we are trying to detect if this is a valid map and shouldn't try to open or save over something that uses the map name as well.
                if (nextindex < 0) break; // next lump not found
                lastindex = nextindex;

                // try to detect the format used for this map.
                // if more than one format matches, do... idk what actually.
                // todo: move this code out and call it something like DetectMapConfiguration

                // find the most probable lump list.
                int maxmatches = 0;
                MapLumpLists.Entry[] trylist = null;
                foreach (MapLumpLists.Entry[] lst in trylists)
                {
                    int matches = 0;
                    int checkindex = nextindex+1;
                    for (int i = 0; i < lst.Length; i++)
                    {
                        if (checkindex >= target.Lumps.Count)
                            break;
                        string lumpname = target.Lumps[checkindex].Name;
                        int mliIdx = Array.FindIndex(lst, e => e.Name == lumpname);
                        if (mliIdx < 0) break; // stop matching on first non-matching lump
                        if (lst[mliIdx].Forbidden)
                        {
                            matches = 0;
                            break; // completely stop matching on first forbidden lump - definitely not this configuration
                        }

                        matches++;
                        checkindex++;
                    }

                    if (matches > maxmatches)
                    {
                        trylist = lst;
                        maxmatches = matches;
                    }
                }

                // if we didn't find anything it's weird...
                if (trylist != null)
                {
                    if (reallyremove)
                    {
                        int checkindex = nextindex + 1;
                        for (int i = 0; i < trylist.Length; i++)
                        {
                            if (checkindex >= target.Lumps.Count)
                                break;
                            string lumpname = target.Lumps[checkindex].Name;
                            bool match = (Array.FindIndex(trylist, e => e.Name == lumpname) >= 0);
                            if (match) target.RemoveAt(checkindex);
                            else break; // stop deleting on first non-matching lump
                        }

                        // now if trylist was not null, we need to remove the header as well.
                        target.RemoveAt(nextindex, false);
                        writeheaders = true;
                        lastindex--;
                    }

                    tgtheaderindex = nextindex;
                }
            }

            if (writeheaders) target.WriteHeaders();
            return tgtheaderindex;
        }

		// This copies specific map lumps from one WAD to another
		private bool CopyLumpsByType(WAD source, string sourcemapname,
									 WAD target, string targetmapname,
									 bool copyrequired, bool copyblindcopy,
									 bool copynodebuild, bool copyscript,
                                     bool deleteold = false, // [ZZ] deleteold=true means we need to delete the old map in-place. we only call this in SaveMap()
                                     StageTimer timing = null, string stageprefix = "")
		{
            int tgtheaderindex = FindAndRemoveMap(target, targetmapname, deleteold); // this is unobvious, but this function also performs search, not just deletion :)
            bool replacetargetmap = !(deleteold && (tgtheaderindex > -1)); // this is unobvious, but we set replacetargetmap to false when we are completely overwriting it
            StageTimer.Mark(timing, stageprefix, "copy find map target");

            if (tgtheaderindex == -1)
            {
                // If this header doesnt exists in the target
                // then insert at the end of the target
                tgtheaderindex = target.Lumps.Count;
            }

            // Begin inserting at target header index
            int targetindex = tgtheaderindex;

            // Find the map header in source
            int srcheaderindex = FindAndRemoveMap(source, sourcemapname, false);
            StageTimer.Mark(timing, stageprefix, "copy find map source");
			if(srcheaderindex > -1) 
			{
				// Go for all the map lump names
				foreach(KeyValuePair<string, MapLumpInfo> group in config.MapLumps) 
				{
					// Check if this lump should be copied
					if((group.Value.Required && copyrequired) || (group.Value.BlindCopy && copyblindcopy) ||
					   (group.Value.NodeBuild && copynodebuild) || ((group.Value.Script != null || group.Value.ScriptBuild) && copyscript)) 
					{
						// Get the lump name
						string srclumpname = (group.Key.Contains(CONFIG_MAP_HEADER) ? group.Key.Replace(CONFIG_MAP_HEADER, sourcemapname) : group.Key); //mxd
						string tgtlumpname = (group.Key.Contains(CONFIG_MAP_HEADER) ? group.Key.Replace(CONFIG_MAP_HEADER, targetmapname) : group.Key); //mxd

						// Find the lump in the source
						int sourceindex = FindSpecificLump(source, srclumpname, srcheaderindex, sourcemapname, config.MapLumps);
						if(sourceindex > -1) 
						{
                            //mxd. Don't do this when inserting a map (SaveMap() removes the old version of the map before calling CopyLumpsByType())
                            if (replacetargetmap)
                            {
                                // Remove lump at target
                                int lumpindex = RemoveSpecificLump(target, tgtlumpname, tgtheaderindex, targetmapname, config.MapLumps);

                                // Determine target index
                                // When original lump was found and removed then insert at that position
                                // otherwise insert after last insertion position
                                if (lumpindex > -1) targetindex = lumpindex; else targetindex++;
                            }
                            if (targetindex > target.Lumps.Count) targetindex = target.Lumps.Count;

                            // Copy the lump to the target
                            //General.WriteLogLine(srclumpname + " copying as " + tgtlumpname);
                            Lump lump = source.Lumps[sourceindex];
                            Lump newlump = target.Insert(tgtlumpname, targetindex, lump.Length, false);
                            lump.CopyTo(newlump);

                            //mxd. We still need to increment targetindex...
                            if (!replacetargetmap) targetindex++;
                        }
						else 
						{
							// We don't want to bother the user with this. There are a lot of lumps in
							// the game configs that are trivial and don't need to be found.
							if(group.Value.Required) 
							{
								General.ErrorLogger.Add(ErrorType.Warning, group.Key + " (required lump) should be read but was not found in the WAD file.");
							}
						}
					}
				}

				target.WriteHeaders(); //mxd
                StageTimer.Mark(timing, stageprefix, "copy insert");
                target.Compress(); // [ZZ]
                StageTimer.Mark(timing, stageprefix, "copy compress");

				return true;
			}

			return false;
		}

		// This finds a lump within the range of known lump names
		// Returns -1 when the lump cannot be found
		private static int FindSpecificLump(WAD source, string lumpname, int mapheaderindex, string mapheadername, Dictionary<string, MapLumpInfo> maplumps) 
		{
			// Use the configured map lump names to find the specific lump within range,
			// because when an unknown lump is met, this search must stop.

			// Go for all lumps in order to find the specified lump
			for(int i = 0; i < maplumps.Count + 1; i++) 
			{
				// Still within bounds?
				if((mapheaderindex + i) < source.Lumps.Count) 
				{
					// Check if this is a known lump name
					string srclumpname = source.Lumps[mapheaderindex + i].Name; //mxd
					if(srclumpname.Contains(mapheadername)) srclumpname = srclumpname.Replace(mapheadername, CONFIG_MAP_HEADER);

					if(maplumps.ContainsKey(srclumpname)) //mxd
					{
						// Is this the lump we are looking for?
						if(source.Lumps[mapheaderindex + i].Name == lumpname) 
						{
							// Return this index
							return mapheaderindex + i;
						}
					}
					else
					{
						// Unknown lump hit, abort search
						break;
					}
				}
			}

			// Nothing found
			return -1;
		}

		// This removes a specific lump and returns the position where the lump was removed
		// Returns -1 when the lump could not be found
		internal static int RemoveSpecificLump(WAD source, string lumpname, int mapheaderindex, string mapheadername, Dictionary<string, MapLumpInfo> maplumps) 
		{
			// Find the specific lump index
			int lumpindex = FindSpecificLump(source, lumpname, mapheaderindex, mapheadername, maplumps);
			if(lumpindex > -1) 
			{
				// Remove this lump
				//General.WriteLogLine(lumpname + " removed");
				source.RemoveAt(lumpindex);
			}
			/*else 
			{
				// Lump not found
				General.ErrorLogger.Add(ErrorType.Warning, lumpname + " should be removed but was not found!");
			}*/

			// Return result
			return lumpindex;
		}

		internal const string LIGHTMAP_DROPPED_WARNING = "Lightmap dropped: the map changed since it was baked.";

		// Removes the UDMF map's LIGHTMAP lump, found by name up to ENDMAP so no game configuration
		// can hide it. Returns its header summary, or null when the map had none.
		internal static string RemoveStaleLightmap(WAD wad, string mapheader)
		{
			int lumpindex = FindLightmapIndex(wad, mapheader);
			if(lumpindex < 0) return null;

			string error = null;
			LightmapLump header = null;
			try
			{
				Lump lump = wad.Lumps[lumpindex];
				lump.Stream.Seek(0, SeekOrigin.Begin);
				header = LightmapLump.Read(lump.Stream, false, out error);
			}
			finally
			{
				wad.RemoveAt(lumpindex);
			}
			return (header != null ? header.ToString() : "unreadable: " + error);
		}

		// A Test launch never shows the error log, so only a save into a file reports the drop
		internal static bool ReportsLightmapDrop(SavePurpose purpose)
		{
			return purpose == SavePurpose.Normal || purpose == SavePurpose.AsNewFile || purpose == SavePurpose.IntoFile;
		}

		// The UDMF map's LIGHTMAP index, searched by name up to ENDMAP, or -1
		internal static int FindLightmapIndex(WAD wad, string mapheader)
		{
			int headerindex = wad.FindLumpIndex(mapheader);
			if(headerindex < 0) return -1;
			int endindex = wad.FindLumpIndex("ENDMAP", headerindex + 1);
			if(endindex < 0) return -1;
			return wad.FindLumpIndex(LightmapLump.LUMP_NAME, headerindex + 1, endindex);
		}

		// SHA-256 (hex) of the map's stored LIGHTMAP lump, null when it has none or can't be read
		internal static string LightmapLumpSha(WAD wad, string mapheader)
		{
			try
			{
				byte[] data = ReadLightmapLump(wad, mapheader);
				if(data == null) return null;
				using(System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
					return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
			}
			catch(Exception e)
			{
				General.WriteLogLine(e.GetType().Name + " while hashing the LIGHTMAP lump: " + e.Message);
				return null;
			}
		}

		// UZDoom reads UDMF ZNODES as GL nodes only
		private static readonly string[] GL_NODE_MAGICS = { "XGLN", "ZGLN", "XGL2", "ZGL2", "XGL3", "ZGL3" };

		// Why a bake that exited with an error or wrote no output failed. ZDRay prints its reason as the
		// last line: the page limit exits 20, an unknown option ("Try `zdray --help'") exits 0 with no output.
		internal static string BakeFailure(int exitcode, string lastline)
		{
			string error = (exitcode != 0 ? "the baker exited with code " + exitcode : "the baker wrote no output file");
			if(!string.IsNullOrEmpty(lastline)) error += ": " + lastline.TrimEnd('.');
			return error;
		}

		// The stored LIGHTMAP lump's exact bytes, null when the map has none or it is short.
		// Reads to the lump's length: a lump stream can return a byte past its end.
		internal static byte[] ReadLightmapLump(WAD wad, string mapheader)
		{
			int index = FindLightmapIndex(wad, mapheader);
			if(index < 0) return null;
			Lump lump = wad.Lumps[index];
			byte[] data = new byte[lump.Length];
			lump.Stream.Seek(0, SeekOrigin.Begin);
			for(int read = 0, n; read < data.Length; read += n)
				if((n = lump.Stream.Read(data, read, data.Length - read)) <= 0) return null;
			return data;
		}

		// The current bake's LIGHTMAP lump, null with a reason when there is no bake or it can't be read
		internal byte[] ReadLightmapBakeLump(out LightmapBakeCache bake, out string error)
		{
			bake = lightmapbake;
			error = null;
			if(bake == null)
			{
				error = "there is no lightmap bake";
				return null;
			}
			try
			{
				using(WAD wad = new WAD(bake.WadPath, true))
				{
					byte[] data = ReadLightmapLump(wad, BUILD_MAP_HEADER);
					if(data == null) error = "the bake has no readable LIGHTMAP";
					return data;
				}
			}
			catch(Exception e)
			{
				error = e.GetType().Name + " while reading the bake: " + e.Message;
				return null;
			}
		}

		// Checks a baker output WAD: TEXTMAP, GL ZNODES and a loadable, non-empty LIGHTMAP before
		// ENDMAP. The baker exits 0 even when it baked nothing. Returns null when valid, else why not.
		internal static string ValidateBakeOutput(WAD wad, string mapheader, out LightmapLump lightmap)
		{
			lightmap = null;
			int headerindex = wad.FindLumpIndex(mapheader);
			if(headerindex < 0) return "the output has no map " + mapheader;
			int endindex = wad.FindLumpIndex("ENDMAP", headerindex + 1);
			if(endindex < 0) return "the output map has no ENDMAP";
			if(wad.FindLumpIndex("TEXTMAP", headerindex + 1, endindex) < 0) return "the output map has no TEXTMAP";

			int nodesindex = wad.FindLumpIndex("ZNODES", headerindex + 1, endindex);
			if(nodesindex < 0) return "the output map has no ZNODES";
			Lump nodes = wad.Lumps[nodesindex];
			byte[] magic = new byte[4];
			nodes.Stream.Seek(0, SeekOrigin.Begin);
			if(nodes.Length < 4 || nodes.Stream.Read(magic, 0, 4) < 4 || Array.IndexOf(GL_NODE_MAGICS, Encoding.ASCII.GetString(magic)) < 0)
				return "the output ZNODES are not GL nodes";

			int lightmapindex = wad.FindLumpIndex(LightmapLump.LUMP_NAME, headerindex + 1, endindex);
			if(lightmapindex < 0) return "the output map has no LIGHTMAP";
			string error;
			Lump lump = wad.Lumps[lightmapindex];
			lump.Stream.Seek(0, SeekOrigin.Begin);
			lightmap = LightmapLump.Read(lump.Stream, true, out error);
			if(lightmap == null) return "the output LIGHTMAP is unreadable: " + error;
			if(lightmap.IsEmpty) return "the bake lit no surfaces (does the map have static light things or surface lights?)";
			return null;
		}

		// An unchanged map whose temp WAD lost its LIGHTMAP (a nodes rebuild) is rewritten so a
		// matching bake can come back; a bake's nodes are never paired with a TEXTMAP left lying there
		private bool RerouteToLightmapBake(SavePurpose purpose)
		{
			if(!ShouldRerouteToBake(purpose, lightmapbake != null, lightmapbakemissed, FindLightmapIndex(tempwadreader.WadFile, TEMP_MAP_HEADER) > -1)) return false;
			General.WriteLogLine("Rewriting the map data to check it against the lightmap bake...");
			return true;
		}

		// Once a save found the map no longer matches, an unchanged map can't match again: stop rewriting
		internal static bool ShouldRerouteToBake(SavePurpose purpose, bool hasbake, bool bakemissed, bool templightmap)
		{
			return purpose != SavePurpose.Autosave && hasbake && !bakemissed && !templightmap;
		}

		// Replaces the map's nodebuild lumps in the temp WAD with the bake's, in configuration order
		// right after the header, the given TEXTMAP standing in for the bake's. Changes nothing and
		// returns false when either map or the bake's TEXTMAP is missing.
		internal static bool CopyBakeLumps(WAD temp, string tempheader, WAD baked, string bakedheader, Dictionary<string, MapLumpInfo> maplumps, byte[] textmap)
		{
			int tempindex = temp.FindLumpIndex(tempheader);
			int bakedindex = baked.FindLumpIndex(bakedheader);
			if(tempindex < 0 || bakedindex < 0 || FindSpecificLump(baked, "TEXTMAP", bakedindex, bakedheader, maplumps) < 0) return false;

			List<KeyValuePair<string, MapLumpInfo>> nodebuild = maplumps.Where(g => g.Value.NodeBuild).ToList();
			foreach(KeyValuePair<string, MapLumpInfo> group in nodebuild)
				RemoveSpecificLump(temp, group.Key.Replace(CONFIG_MAP_HEADER, tempheader), tempindex, tempheader, maplumps);

			int insertindex = tempindex + 1;
			foreach(KeyValuePair<string, MapLumpInfo> group in nodebuild)
			{
				int source = FindSpecificLump(baked, group.Key.Replace(CONFIG_MAP_HEADER, bakedheader), bakedindex, bakedheader, maplumps);
				if(source < 0) continue;
				Lump sourcelump = baked.Lumps[source];
				if(group.Key == "TEXTMAP")
				{
					Lump lump = temp.Insert("TEXTMAP", insertindex++, textmap.Length, false);
					lump.Stream.Seek(0, SeekOrigin.Begin);
					lump.Stream.Write(textmap, 0, textmap.Length);
				}
				else sourcelump.CopyTo(temp.Insert(group.Key.Replace(CONFIG_MAP_HEADER, tempheader), insertindex++, sourcelump.Length, false));
			}
			temp.WriteHeaders();
			return true;
		}

		// Puts the bake's TEXTMAP (with the current things), ZNODES and LIGHTMAP into the temp WAD when
		// the map just written there still matches it. Returns false, changing nothing, otherwise.
		private bool ApplyLightmapBake()
		{
			if(lightmapbake == null) return false;

			WAD temp = tempwadreader.WadFile;
			int headerindex = temp.FindLumpIndex(TEMP_MAP_HEADER);
			int textmapindex = (headerindex > -1) ? FindSpecificLump(temp, "TEXTMAP", headerindex, TEMP_MAP_HEADER, config.MapLumps) : -1;
			if(textmapindex < 0) return false;

			string[] current = BakedTextmap.ReadLines(temp.Lumps[textmapindex]);
			string fingerprint = BakeFingerprint.Combine(BakeFingerprint.Compute(current), EmissiveDigest);
			if(fingerprint != lightmapbake.Fingerprint)
			{
				General.WriteLogLine("The lightmap bake does not match the map: it changed since the bake (map " +
					ShortFingerprint(fingerprint) + ", bake " + ShortFingerprint(lightmapbake.Fingerprint) + ").");
				// A bake that was never saved is dropped here, not by WriteMapToTempFile; report the first miss
				if(!lightmapbakemissed) lightmapdropped = true;
				lightmapbakemissed = true;
				lightmapstale = true;
				return false;
			}

			string swapped;
			WAD baked;
			try { baked = new WAD(lightmapbake.WadPath, true); }
			catch(Exception e)
			{
				General.WriteLogLine(e.GetType().Name + " while reading the lightmap bake: " + e.Message);
				lightmapstale = true;
				return false;
			}

			using(baked)
			{
				int bakedheader = baked.FindLumpIndex(BUILD_MAP_HEADER);
				int bakedtextmap = (bakedheader > -1) ? FindSpecificLump(baked, "TEXTMAP", bakedheader, BUILD_MAP_HEADER, config.MapLumps) : -1;
				swapped = (bakedtextmap > -1) ? BakedTextmap.ReplaceThings(BakedTextmap.ReadLines(baked.Lumps[bakedtextmap]), current) : null;
				if(swapped == null)
				{
					General.WriteLogLine("The lightmap bake's TEXTMAP is missing or unreadable.");
					lightmapstale = true;
					return false;
				}

				// As BuildNodes' copy-back, with the bake as the build WAD; no earlier BLOCKMAP or REJECT survives
				General.WriteLogLine("Applying the lightmap bake (" + lightmapbake.Summary + ")...");
				if(!CopyBakeLumps(temp, TEMP_MAP_HEADER, baked, BUILD_MAP_HEADER, config.MapLumps, UniversalStreamReader.ENCODING.GetBytes(swapped)))
				{
					lightmapstale = true;
					return false;
				}
			}

			RestoreUnknownUDMFData(temp, TEMP_MAP_HEADER);
			// The .dbs written by this save records how the lump was made
			options.LightmapBake.LastQuality = (lightmapbake.Quality != null ? lightmapbake.Quality.Serialize() : null);
			options.LightmapBake.LastSha = lightmapbake.LumpSha;
			lightmapbakemissed = false;
			lightmapdropped = false;
			ClearLightmapStale();
			General.Plugins.OnMapNodesRebuilt();
			return true;
		}

		// The first 12 hex digits, enough to tell two fingerprints apart in the log
		internal static string ShortFingerprint(string fingerprint)
		{
			if(fingerprint == null) return "unparsed";
			return fingerprint.Substring(0, Math.Min(12, fingerprint.Length));
		}

		private void ClearLightmapStale()
		{
			lightmapstale = false;
			lightmapstaleasked = false;
		}

		// Test offered a rebake once for this stale episode; later stale Tests only warn
		internal void MarkLightmapStaleAsked()
		{
			lightmapstaleasked = true;
		}

		private void ReportLightmapDrop()
		{
			General.ErrorLogger.Add(ErrorType.Warning, LIGHTMAP_DROPPED_WARNING);
			lightmapdropped = false;
		}

		// The map's baker can run without asking anything first
		private bool CanAutoBake()
		{
			return LightmapBakeUnavailable(LightmapBakePurpose.Lightmap) == null && General.Settings.LightmapBake.BakerProblem() == null;
		}

		internal bool AutoBakesOnTest()
		{
			return options.LightmapBake.AutoBake != LightmapAutoBake.Off && CanAutoBake();
		}

		// The saved lightmap is a coarser bake than the map's stored quality, e.g. a Quick bake
		internal static bool LightmapBelowTarget(bool savedwithlightmap, LightmapBakeQuality bake, LightmapBakeQuality target)
		{
			return savedwithlightmap && bake != null && target != null && bake.IsBelow(target);
		}

		// Test already asked, or an auto-bake already ran, for this stale episode or (not stale) this bake
		internal static bool AutoBakeDeclined(bool stale, bool staleasked, bool bakealreadyautobaked)
		{
			return (stale ? staleasked : bakealreadyautobaked);
		}

		private bool AutoBakeDueAfterSave(SavePurpose purpose)
		{
			if(autobakeblocked) return false;
			bool below = LightmapBelowTarget(savedwithlightmap, lightmapbake != null ? lightmapbake.Quality : null, options.LightmapBake.Quality);
			bool declined = AutoBakeDeclined(lightmapstale, lightmapstaleasked, lightmapbake != null && ReferenceEquals(lightmapbake, autobakeheldfor));
			return AutoBakeAfterSave(purpose, options.LightmapBake.AutoBake, lightmapstale, below, declined, CanAutoBake());
		}

		// Save's half of the auto-bake: only a save into a file, only a map that had a bake, once per stale episode or bake
		internal static bool AutoBakeAfterSave(SavePurpose purpose, LightmapAutoBake optin, bool stale, bool qualitybelow, bool declined, bool canbake)
		{
			if(optin != LightmapAutoBake.OnSaveAndTest || !ReportsLightmapDrop(purpose)) return false;
			return (stale || qualitybelow) && !declined && canbake;
		}

		// Runs after the save action has finished, never inside it. Returns false when the map is
		// left as the first save wrote it.
		internal bool RunAutoBakeAfterSave()
		{
			if(!autobakeaftersave) return false;
			autobakeaftersave = false;
			General.WriteLogLine("Stale lightmap on Save: auto-bake" + (lightmapstale ? "" : " (the saved lightmap is below the map's quality)"));
			General.MainWindow.DisplayStatus(StatusType.Busy, "Baking lightmaps for the saved map...");
			Cursor.Current = Cursors.Default;
			bool ok = ShowLightmapBakeForm(true, true);
			// One auto-bake per bake: a new bake still below the target (a baker that can't reach it) isn't rebaked again
			autobakeheldfor = lightmapbake;
			if(ok) return true;

			General.WriteLogLine("The auto-bake failed or was cancelled; the map stays saved as it was.");
			if(lightmapstale) lightmapstaleasked = true;
			if(lightmapdropped) ReportLightmapDrop();
			General.MainWindow.DisplayStatus(StatusType.Warning, "The lightmap auto-bake failed or was cancelled, so the map was saved without its lightmap.");
			return false;
		}

		// A save that can't start an auto-bake: the one writing an auto-bake, and the save on close
		internal bool SaveWithoutAutoBake(Func<bool> save)
		{
			autobakeblocked = true;
			try { return save(); }
			finally { autobakeblocked = false; }
		}

		private void ResetLightmapCache(string reason)
		{
			lightmapsourceversion++;
			if(lightmapbake == null) return;
			General.WriteLogLine("Discarded the lightmap bake: " + reason + ".");
			try { File.Delete(lightmapbake.WadPath); }
			catch(IOException) { }
			catch(UnauthorizedAccessException) { }
			lightmapbake = null;
			lightmapbakemissed = false;
		}

		// The map's TEXTMAP as the output set writes it, and its bake fingerprint (null when it doesn't parse back).
		// basenames, when given, puts each light-baked surface's base texture back in the copy. conversion, when
		// given, makes the copy of a Hexen-format map its UDMF twin.
		private byte[] OutputTextmap(out string fingerprint, IDictionary<string, string> basenames, BakeInputConversion conversion = null)
		{
			// Creating and disposing the copy's sidedefs sets the changed flag (Sidedef.SetSectorP); the copy is no edit
			bool waschanged = changed;
			MapSet outputset = null;
			byte[] data;
			try
			{
				outputset = CloneForOutput();
				int count;
				data = BakeInputTextmap(outputset, basenames, config.EngineName, conversion, conversion != null ? ReadLightmapLighting(out count) : null);
			}
			finally
			{
				if(outputset != null) outputset.Dispose();
				if(!waschanged) ForceMapIsChangedFalse();
			}

			fingerprint = BakeFingerprint.Combine(TextmapFingerprint(data), EmissiveDigest);
			return data;
		}

		// The loaded emissive table's digest, part of every bake fingerprint; null without a table
		internal string EmissiveDigest { get { return data != null ? data.EmissiveTable.Digest : null; } }

		// Every wall and flat texture string the map uses, for the baker's emissive file; basenames as in OutputTextmap
		private IEnumerable<KeyValuePair<string, ZDoom.EmissiveSurface>> EmissiveMapNames(IDictionary<string, string> basenames)
		{
			foreach(Sidedef sd in map.Sidedefs)
			{
				yield return new KeyValuePair<string, ZDoom.EmissiveSurface>(LightBakeBases.BaseName(basenames, sd.HighTexture), ZDoom.EmissiveSurface.Walls);
				yield return new KeyValuePair<string, ZDoom.EmissiveSurface>(LightBakeBases.BaseName(basenames, sd.MiddleTexture), ZDoom.EmissiveSurface.Walls);
				yield return new KeyValuePair<string, ZDoom.EmissiveSurface>(LightBakeBases.BaseName(basenames, sd.LowTexture), ZDoom.EmissiveSurface.Walls);
			}
			foreach(Sector s in map.Sectors)
			{
				yield return new KeyValuePair<string, ZDoom.EmissiveSurface>(LightBakeBases.BaseName(basenames, s.FloorTexture), ZDoom.EmissiveSurface.Flats);
				yield return new KeyValuePair<string, ZDoom.EmissiveSurface>(LightBakeBases.BaseName(basenames, s.CeilTexture), ZDoom.EmissiveSurface.Flats);
			}
		}

		// The TEXTMAP of an output copy with each light-baked surface's base put back (basenames may be null); a Hexen-format
		// copy is converted to its UDMF twin with conversion and written in the twin's namespace
		internal static byte[] BakeInputTextmap(MapSet outputset, IDictionary<string, string> basenames, string engine, BakeInputConversion conversion = null,
			LightmapLighting lighting = null)
		{
			LightBakeBases.SubstituteBaseNames(outputset, basenames);
			if(conversion != null)
			{
				MapSetConversion converted = conversion.Convert(outputset);
				General.WriteLogLine("Light bake input converted to \"" + conversion.TwinName + "\": " + converted.Report.Summary());
				engine = conversion.Namespace;
				if(lighting != null) WriteBakeLighting(outputset, lighting);
			}
			return WriteTextmap(new UniversalStreamWriter(), outputset, engine);
		}

		// On a binary/UDMF format change the bake lighting moves (store onto the ZDRayInfo thing, with its elevation, or the
		// thing's values into the store) and the old copy is cleared, so it never revives; created sets up a new thing
		internal static void MoveBakeLighting(MapSet map, LightmapBakeMapSettings settings, LightmapLighting lighting, bool fromudmf, bool toudmf,
			Action<Thing> created = null)
		{
			if(fromudmf == toudmf) return;
			settings.Info = (!toudmf && lighting.HasThing ? lighting.ToStore() : new SortedDictionary<string, string>(StringComparer.Ordinal));
			if(toudmf) WriteBakeLighting(map, lighting, created);
		}

		// Stored lighting goes on the map's last ZDRayInfo thing, or on a new one at its centre (a bake's converted copy, or a
		// map converted to UDMF)
		internal static void WriteBakeLighting(MapSet outputset, LightmapLighting lighting, Action<Thing> created = null)
		{
			if(!lighting.HasThing) return;
			int count;
			Thing info = LightmapLighting.FindInfoThing(outputset.Things, t => t.Type, out count);
			if(info == null)
			{
				info = outputset.CreateThing();
				if(info == null) return;
				info.Type = LightmapLighting.INFO_THING_TYPE;
				if(created != null) created(info);
				RectangleF area = MapSet.CreateArea(outputset.Vertices);
				info.Move(outputset.Vertices.Count > 0 ? new Vector2D(Math.Round(area.X + area.Width / 2), Math.Round(area.Y + area.Height / 2)) : new Vector2D());
			}
			lighting.WriteThing(info);
		}

		// The output TEXTMAP of a copy made by CloneForOutput; touches nothing but the copy and the writer
		private static byte[] WriteTextmap(UniversalStreamWriter writer, MapSet outputset, string engine)
		{
			MemoryStream textmap = new MemoryStream();
			writer.Write(outputset, textmap, engine);
			return textmap.ToArray();
		}

		// The bake fingerprint of an output TEXTMAP, null when it doesn't parse back
		private static string TextmapFingerprint(byte[] textmap)
		{
			return BakeFingerprint.Compute(BakedTextmap.Lines(UniversalStreamReader.ENCODING.GetString(textmap)));
		}

		// A backup's model is not the file's, so the file's lightmap can't stand for it
		internal static bool ShouldSeedLightmapBake(bool udmf, bool maprestored, bool haslightmap)
		{
			return udmf && haslightmap && !maprestored;
		}

		// Copies the temp map's nodebuild lumps, in configuration order, into a new WAD at path as a bake
		// output, and validates it. Returns null when valid, else why not, leaving no file behind.
		internal static string WriteSeedWad(WAD temp, string tempheader, string path, Dictionary<string, MapLumpInfo> maplumps, out LightmapLump lightmap)
		{
			lightmap = null;
			int tempindex = temp.FindLumpIndex(tempheader);
			if(tempindex < 0) return "the map has no " + tempheader;

			string error = null;
			try
			{
				using(WAD seed = new WAD(path))
				{
					int insertindex = 0;
					seed.Insert(BUILD_MAP_HEADER, insertindex++, 0, false);
					foreach(KeyValuePair<string, MapLumpInfo> group in maplumps)
					{
						if(!group.Value.NodeBuild || group.Key == "ENDMAP") continue;
						int source = FindSpecificLump(temp, group.Key.Replace(CONFIG_MAP_HEADER, tempheader), tempindex, tempheader, maplumps);
						if(source < 0) continue;
						Lump sourcelump = temp.Lumps[source];
						sourcelump.CopyTo(seed.Insert(group.Key.Replace(CONFIG_MAP_HEADER, BUILD_MAP_HEADER), insertindex++, sourcelump.Length, false));
					}
					seed.Insert("ENDMAP", insertindex, 0, false);
					seed.WriteHeaders();
					error = ValidateBakeOutput(seed, BUILD_MAP_HEADER, out lightmap);
				}
			}
			catch(Exception e)
			{
				error = e.GetType().Name + " while writing the seed: " + e.Message;
			}

			if(error != null)
			{
				lightmap = null;
				try { File.Delete(path); }
				catch(IOException) { }
				catch(UnauthorizedAccessException) { }
			}
			return error;
		}

		// Makes the opened map's own TEXTMAP, ZNODES and LIGHTMAP its bake, so a save of the model as
		// loaded (an edit undone, a nodes rebuild) brings the lightmap back. Never marks the map changed.
		private void SeedLightmapBake(bool maprestored)
		{
			bool udmf = io is UniversalMapSetIO;
			bool haslightmap = udmf && FindLightmapIndex(tempwadreader.WadFile, TEMP_MAP_HEADER) > -1;
			if(!ShouldSeedLightmapBake(udmf, maprestored, haslightmap))
			{
				if(haslightmap) General.WriteLogLine("Lightmap bake not seeded: the map was restored from a backup.");
				return;
			}

			Stopwatch timer = Stopwatch.StartNew();
			string path = General.MakeTempFilename(temppath);
			string error;
			string fingerprint = null;
			LightmapLump lightmap;
			try
			{
				error = WriteSeedWad(tempwadreader.WadFile, TEMP_MAP_HEADER, path, config.MapLumps, out lightmap);
				if(error != null) error = "the opened map's lumps don't validate (" + error + ")";
				else
				{
					OutputTextmap(out fingerprint, null);
					if(fingerprint == null) error = "the map's TEXTMAP could not be parsed back";
				}
			}
			catch(Exception e)
			{
				lightmap = null;
				error = e.GetType().Name + " while seeding: " + e.Message;
			}

			if(error != null)
			{
				try { File.Delete(path); }
				catch(IOException) { }
				catch(UnauthorizedAccessException) { }
				General.WriteLogLine("Lightmap bake not seeded: " + error + ".");
				return;
			}

			string lumpsha = LightmapLumpSha(tempwadreader.WadFile, TEMP_MAP_HEADER);
			LightmapBakeQuality quality = options.LightmapBake.QualityOfLoadedLump(lumpsha);
			lightmapbake = new LightmapBakeCache(path, fingerprint, lightmap.ToString() + ", as opened", quality, lumpsha);
			lightmapsourceversion++;
			lightmapbakemissed = false;
			General.WriteLogLine("Lightmap bake seeded from the opened map (" + lightmapbake.Summary + ", quality " +
				(quality != null ? quality.Describe() : "unknown") + ") in " + timer.ElapsedMilliseconds + " ms.");
		}

		// For a Hexen-format map, its bake input's conversion to the map's UDMF twin (disabled configs count: the twin only
		// supplies a profile); null for any other map, or with why not. Kept until the configuration changes.
		internal BakeInputConversion LightBakeConversion(out string unavailable)
		{
			unavailable = null;
			if(!(io is HexenMapSetIO)) return null;
			if(!ReferenceEquals(bakeconversionfor, configinfo))
			{
				ConfigurationInfo twin = ConvertMapFormatForm.Twin(General.Configs, configinfo, MapFormat.Udmf, true);
				bakeconversion = BakeInputConversion.Create(configinfo, twin, config.LinedefActivationsFilter, out bakeconversionerror);
				bakeconversionfor = configinfo;
			}
			unavailable = bakeconversionerror;
			return bakeconversion;
		}

		// Null when this map can be baked for the purpose, else why not
		internal string LightmapBakeUnavailable(LightmapBakePurpose purpose)
		{
			MapFormat format = io is UniversalMapSetIO ? MapFormat.Udmf : io is HexenMapSetIO ? MapFormat.Hexen : MapFormat.Doom;
			string conversion = null;
			if(purpose == LightmapBakePurpose.Textures && format == MapFormat.Hexen && config.LightTextureBaking) LightBakeConversion(out conversion);
			return BakeUnavailable(purpose, config.LightmapBaking, config.LightTextureBaking, format, conversion);
		}

		// conversion is why a Hexen-format map's bake input can't be converted to UDMF (null when it can)
		internal static string BakeUnavailable(LightmapBakePurpose purpose, bool lightmapbaking, bool lighttexturebaking, MapFormat format, string conversion)
		{
			if(purpose == LightmapBakePurpose.Lightmap)
			{
				if(!lightmapbaking) return "The game configuration does not support lightmap baking (UZDoom UDMF configurations do).";
				return format == MapFormat.Udmf ? null : "UZDoom doesn't apply a Doom- or Hexen-format map's LIGHTMAP: convert the map to UDMF (Edit > Convert Map Format).";
			}
			if(lightmapbaking) return "This engine reads baked lightmaps: use Tools > Bake Lightmaps instead.";
			if(!lighttexturebaking) return "The game configuration does not support baking light into textures (Zandronum UDMF and Hexen-format configurations do).";
			if(format == MapFormat.Doom) return "Doom-format light things have no colour or radius: convert the map to Hexen or UDMF format (Edit > Convert Map Format).";
			if(format == MapFormat.Hexen && conversion != null) return "The map can't be baked as UDMF: " + conversion.TrimEnd('.') + ".";
			return null;
		}

		// Each light-baked texture's base by its LB name, from the map's generated pack; null with an error when it can't be read
		private Dictionary<string, string> LightBakedBaseNames(out string error)
		{
			error = null;
			GeneratedPack pack;
			try { pack = AlignedFlatBaker.OpenMapPack(); }
			catch(Exception e) when(e is IOException || e is UnauthorizedAccessException)
			{
				error = "The generated texture pack could not be read: " + e.Message;
				return null;
			}
			if(pack != null && pack.ReadOnlyReason != null)
			{
				error = "The generated texture pack can't be used: " + pack.ReadOnlyReason;
				return null;
			}
			Dictionary<string, string> names = LightBakeBases.BaseNames(pack != null ? pack.Manifest : null);
			string unknown = LightBakeBases.UnknownLightName(map, names);
			if(unknown != null)
			{
				error = "The map uses the light-baked texture " + unknown + ", which the generated texture pack doesn't list, so its base is unknown.";
				return null;
			}
			return names;
		}

		// Writes the map into a new WAD for the baker, never into the map's temp WAD, and starts it. A Textures
		// bake sees each light-baked surface's base texture, and its result is never the map's lightmap.
		internal LightmapBakeJob StartLightmapBake(LightmapBakeSettings settings, LightmapBakePurpose purpose, out string error)
		{
			error = LightmapBakeUnavailable(purpose) ?? settings.BakerProblem();
			if(error != null) return null;

			Dictionary<string, string> basenames = null;
			if(purpose == LightmapBakePurpose.Textures)
			{
				basenames = LightBakedBaseNames(out error);
				if(basenames == null) return null;
			}
			BakeInputConversion conversion = LightBakeConversion(out error);
			if(error != null)
			{
				error = "The map can't be baked as UDMF: " + error + ".";
				return null;
			}

			string fingerprint;
			byte[] data = OutputTextmap(out fingerprint, basenames, conversion);
			if(fingerprint == null)
			{
				error = "The map's TEXTMAP could not be parsed back.";
				return null;
			}

			string input = General.MakeTempFilename(temppath);
			string output = General.MakeTempFilename(temppath);
			using(WAD wad = new WAD(input))
			{
				wad.Insert(BUILD_MAP_HEADER, 0, 0, false);
				Lump lump = wad.Insert("TEXTMAP", 1, data.Length, false);
				lump.Stream.Seek(0, SeekOrigin.Begin);
				lump.Stream.Write(data, 0, data.Length);
				wad.Insert("ENDMAP", 2, 0, false);
				wad.WriteHeaders();
			}

			// The emissive file goes to the baker only when some map texture emits and the baker reads one
			string emissivepath = null, emissivesummary = null;
			EmissiveTable table = this.data.EmissiveTable;
			int used = 0;
			if(table.EntryCount > 0)
			{
				string text = table.BuildBakeFile(EmissiveMapNames(basenames), w => General.ErrorLogger.Add(ErrorType.Warning, w), out used);
				bool passed = LightmapBakeCompat.PassesEmissive(settings.Features, text);
				emissivesummary = "Emissive textures: " + table.EntryCount + (table.EntryCount == 1 ? " entry, " : " entries, ") + used + " used by this map" +
					(text != null && !passed ? ", which this baker ignores" : "");
				General.WriteLogLine(emissivesummary + ".");
				if(passed)
				{
					emissivepath = General.MakeTempFilename(temppath, "txt");
					try { File.WriteAllText(emissivepath, text, UniversalStreamReader.ENCODING); }
					catch(Exception e)
					{
						try { File.Delete(input); File.Delete(emissivepath); }
						catch(IOException) { }
						catch(UnauthorizedAccessException) { }
						error = "The emissive texture file could not be written: " + e.Message;
						return null;
					}
				}
			}

			LightmapBakeJob job = new LightmapBakeJob(purpose, input, output, fingerprint, emissivepath, emissivesummary, settings.EffectiveQuality());
			job.Features = settings.Features;
			job.BakerLabel = LightmapBakeSettings.ChoiceLabel(settings.ActiveLabel, true, settings.Features);
			job.Threads = settings.EffectiveThreads(Environment.ProcessorCount);
			job.EstimatedTexels = EstimateLightmapTexels(job.Quality);
			int infocount;
			string ignored = LightmapBakeCompat.Line(LightmapBakeCompat.Ignored(settings.Features, ReadLightmapLighting(out infocount), map, used, settings.CpuOnly));
			General.WriteLogLine("Lightmap baker: " + job.BakerLabel + (ignored != null ? ". " + ignored : ""));
			if(ignored != null) job.Baker.Note(ignored);
			job.IgnoredSources = LightmapBakeCompat.Line(LightmapBakeCompat.Ignored(settings.Features, ReadLightmapLighting(out infocount), map, used, settings.CpuOnly, true));
			try { job.Baker.Start(settings, input, output, emissivepath); }
			catch(Exception e)
			{
				job.Dispose();
				error = "The baker could not be started: " + e.Message;
				return null;
			}
			return job;
		}

		// Why a finished bake's output can't be used, null when it validates
		private static string FinishedBakeError(LightmapBakeJob job, int exitcode, out LightmapLump lightmap, out string lumpsha)
		{
			lightmap = null;
			lumpsha = null;
			if(job.Baker.Cancelled) return "cancelled";
			if(exitcode != 0 || !File.Exists(job.OutputPath))
				return BakeFailure(exitcode, job.Baker.LastLine);
			try
			{
				using(WAD wad = new WAD(job.OutputPath, true))
				{
					string error = ValidateBakeOutput(wad, BUILD_MAP_HEADER, out lightmap);
					if(error == null) lumpsha = LightmapLumpSha(wad, BUILD_MAP_HEADER);
					// Nothing lit may be the baker's doing: the map's only light can be something it ignores
					else if(lightmap != null && lightmap.IsEmpty && job.IgnoredSources != null) error += ". " + job.IgnoredSources.TrimEnd('.');
					return error;
				}
			}
			catch(Exception e) { return "the output could not be read: " + e.Message; }
		}

		// The quality a finished bake ran at; calibrates this machine's cost estimate from its wall time
		private static LightmapBakeQuality RecordBakeTiming(LightmapBakeJob job)
		{
			LightmapBakeQuality quality = job.Quality;
			if(quality != null && job.Baker.GpuIgnoredSamples)
			{
				quality = quality.Clone();
				quality.Samples = 256;
				quality.BounceSamples = 2048;
			}
			double seconds = job.Baker.Elapsed.TotalSeconds;
			long traced = job.Baker.TracedTexels;
			bool cpu = job.Baker.CpuTraced;
			if(quality != null && cpu && job.EstimatedTexels > 0)
			{
				// The whole bake's wall time: the baker's buffered output can't time its trace alone
				LightmapBakeSettings settings = General.Settings.LightmapBake;
				settings.Cost[LightmapBakeEstimate.CostKey(quality)] = LightmapBakeEstimate.Calibrate(settings.CostOf(quality), job.EstimatedTexels, seconds, job.Threads);
			}
			General.WriteLogLine("Lightmap bake estimate: " + job.EstimatedTexels + " texels estimated, " + traced + " traced" +
				(cpu ? " by the CPU tracer" : "") + " in " + seconds.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " s on " + job.Threads + " threads");
			return quality;
		}

		// Validates a finished bake and makes it the map's bake. A failed or cancelled bake changes nothing.
		internal bool FinishLightmapBake(LightmapBakeJob job, int exitcode, out string message)
		{
			if(job.Purpose != LightmapBakePurpose.Lightmap) throw new InvalidOperationException("A " + job.Purpose + " bake is never the map's lightmap.");
			LightmapLump lightmap;
			string lumpsha;
			string error = FinishedBakeError(job, exitcode, out lightmap, out lumpsha);
			if(error != null)
			{
				message = "Bake failed: " + error + ".";
				General.WriteLogLine("Lightmap bake failed: " + error);
				job.Dispose();
				return false;
			}

			ResetLightmapCache("a new bake replaces it");
			LightmapBakeQuality quality = RecordBakeTiming(job);
			double seconds = job.Baker.Elapsed.TotalSeconds;
			lightmapbake = new LightmapBakeCache(job.TakeOutput(), job.Fingerprint, lightmap.ToString(), quality, lumpsha, seconds, job.Baker.Lines);
			lightmapsourceversion++;
			ClearLightmapStale();
			job.Dispose();

			// The next save writes the bake; a matching map makes it a cache hit
			IsChanged = true;
			undoredo.InvalidateChangedBaseline();
			message = "Baked in " + seconds.ToString("0.0") + " s with " + job.BakerLabel + ": " + lightmapbake.Summary + (quality != null ? ", quality " + quality.Describe() : "") + "." +
				(job.EmissiveSummary != null ? " " + job.EmissiveSummary + "." : "") + " Save or Test to use it.";
			General.WriteLogLine("Lightmap bake done: " + lightmapbake.Summary + (quality != null ? ", quality " + quality.Describe() : ""));
			return true;
		}

		// Reads a finished Textures bake into a preview of the map as it is now, then deletes the bake: it is
		// consumed, never the map's lightmap. bakeid is the inflated LIGHTMAP's SHA-256.
		internal bool FinishLightTextureBake(LightmapBakeJob job, int exitcode, out LightmapPreview preview, out string bakeid, out string message)
		{
			if(job.Purpose != LightmapBakePurpose.Textures) throw new InvalidOperationException("A " + job.Purpose + " bake is not a light texture bake.");
			preview = null;
			bakeid = null;
			LightmapLump lightmap;
			string lumpsha;
			string error = FinishedBakeError(job, exitcode, out lightmap, out lumpsha);
			if(error == null) error = ReadLightTextureBake(job.OutputPath, MapTopology.FromMapSet(map), out preview, out bakeid);

			if(error != null)
			{
				preview = null;
				bakeid = null;
				message = "Bake failed: " + error + ".";
				General.WriteLogLine("Light texture bake failed: " + error);
				job.Dispose();
				return false;
			}

			LightmapBakeQuality quality = RecordBakeTiming(job);
			double seconds = job.Baker.Elapsed.TotalSeconds;
			job.Dispose();
			message = "Baked in " + seconds.ToString("0.0") + " s with " + job.BakerLabel + ": " + lightmap + (quality != null ? ", quality " + quality.Describe() : "") + "." +
				(job.EmissiveSummary != null ? " " + job.EmissiveSummary + "." : "");
			General.WriteLogLine("Light texture bake done: " + lightmap + (quality != null ? ", quality " + quality.Describe() : ""));
			return true;
		}

		// The bake at path as a preview of the current map, and its bake id; null when it can be used, else why not
		internal static string ReadLightTextureBake(string path, MapTopology current, out LightmapPreview preview, out string bakeid)
		{
			preview = null;
			bakeid = null;
			LightmapData data;
			GlSubsectors gl;
			MapTopology baker;
			string error = LightmapPreviewState.ReadInputs(path, out data, out gl, out baker);
			if(error != null) return error;
			preview = LightmapPreview.Build(data, gl, baker, current, out error);
			if(preview == null) return "the bake does not fit the map: " + error;
			try
			{
				using(WAD wad = new WAD(path, true))
					bakeid = InflatedLightmapSha(ReadLightmapLump(wad, BUILD_MAP_HEADER));
			}
			catch(Exception e) when(e is IOException || e is InvalidDataException) { bakeid = null; }
			if(bakeid == null)
			{
				preview = null;
				return "the bake's LIGHTMAP could not be inflated";
			}
			return null;
		}

		// SHA-256 (hex) of a stored LIGHTMAP lump's inflated bytes, null for no lump
		internal static string InflatedLightmapSha(byte[] stored)
		{
			if(stored == null || stored.Length < 2) return null;
			using(BinaryReader reader = LightmapData.Inflate(stored))
			using(System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
				return BitConverter.ToString(sha.ComputeHash(reader.BaseStream)).Replace("-", "").ToLowerInvariant();
		}

		// The EMITDEFS entries some texture of the map uses
		internal HashSet<ZDoom.EmitdefsEntry> EmissiveEntriesUsed()
		{
			HashSet<ZDoom.EmitdefsEntry> used;
			data.EmissiveTable.BuildBakeFile(EmissiveMapNames(null), null, out used);
			return used;
		}

		// The texels a bake at this quality would trace; mapdistance is the ZDRayInfo sample distance, the map's own when null
		internal long EstimateLightmapTexels(LightmapBakeQuality quality, int? mapdistance = null)
		{
			int count;
			int distance = mapdistance ?? Convert.ToInt32(ReadLightmapLighting(out count)["sampledistance"], System.Globalization.CultureInfo.InvariantCulture);
			List<LightmapEstimateSide> sides;
			List<LightmapEstimateSector> sectors;
			LightmapBakeEstimate.Read(map, out sides, out sectors);
			return LightmapBakeEstimate.Texels(sides, sectors, LightmapBakeEstimate.MapDistance(distance), quality.SampleScale, quality.TextureSize);
		}

		// The bake lighting the map has now; count is the number of ZDRayInfo things. A Doom- or Hexen-format map keeps it
		// in its .dbs, a ZDRayInfo thing giving only the sun angle the store lacks.
		internal LightmapLighting ReadLightmapLighting(out int count)
		{
			Thing info = LightmapLighting.FindInfoThing(map.Things, t => t.Type, out count);
			if(LightBakeStore != null) return LightmapLighting.FromStore(LightBakeStore, info != null ? info.AngleDoom : (int?)null);
			return (info == null ? LightmapLighting.Read(null, 0, 0) : LightmapLighting.Read(info.Fields, info.AngleDoom, info.Pitch));
		}

		// A Doom- or Hexen-format map's stored bake lighting (LightmapBakeMapSettings.Info), null for UDMF
		internal IDictionary<string, string> LightBakeStore { get { return io is UniversalMapSetIO || options == null ? null : options.LightmapBake.Info; } }

		// Writes the dialog's lighting edits as one undo step, creating the ZDRayInfo thing at the map's centre when there is none
		internal bool ApplyLightmapLighting(LightmapLighting original, LightmapLighting edited)
		{
			if(!edited.DiffersFrom(original)) return false;
			HashSet<string> changed = new HashSet<string>(edited.ChangedFrom(original), StringComparer.Ordinal);
			if(LightBakeStore != null)
			{
				// No undo step: the store only feeds the next bake, and saves with the .dbs
				options.LightmapBake.Info = edited.ToStore();
				IsChanged = true;
				return true;
			}

			// The same bracket a script run uses, so classic and Visual mode both rebuild
			EditMode mode = General.Editing.Mode;
			if(mode != null) mode.OnScriptRunBegin();
			undoredo.CreateUndo("Edit lightmap lighting");

			int count;
			Thing info = LightmapLighting.FindInfoThing(map.Things, t => t.Type, out count);
			bool created = (info == null);
			if(created)
			{
				info = map.CreateThing();
				if(info == null)
				{
					undoredo.WithdrawUndo();
					if(mode != null) mode.OnScriptRunEnd();
					return false;
				}
				General.Settings.ApplyCleanThingSettings(info, LightmapLighting.INFO_THING_TYPE);
				RectangleF area = MapSet.CreateArea(map.Vertices);
				Vector2D centre = (map.Vertices.Count > 0 ? new Vector2D(area.X + area.Width / 2, area.Y + area.Height / 2) : new Vector2D());
				info.Move(grid.SnappedToGrid(centre));
				info.UpdateConfiguration();
			}

			info.Fields.BeforeFieldsChange();
			edited.WriteFields(info.Fields, original);
			if(created || changed.Contains("sunangle")) info.Rotate(edited.Angle);
			if(created || changed.Contains("sunelevation")) info.SetPitch(edited.Elevation);

			map.Update();
			thingsfilter.Update();
			IsChanged = true;
			if(mode != null) mode.OnScriptRunEnd();
			General.MainWindow.RedrawDisplay();
			return true;
		}

		[BeginAction("bakelightmaps")]
		internal void ShowLightmapBakeForm()
		{
			ShowLightmapBakeForm(false);
		}

		// Returns true when the form's last bake succeeded
		internal bool ShowLightmapBakeForm(bool autostart, bool closeonsuccess = false)
		{
			using(LightmapBakeForm form = new LightmapBakeForm(autostart, closeonsuccess))
			{
				form.ShowDialog(General.MainWindow);
				return form.BakeSucceeded;
			}
		}

		#endregion

		#region ================== Lightmap preview

		// Null when the bake can be drawn on the map as it is now, else why not
		internal static string LightmapPreviewUnavailable(bool hasbake, string bakefingerprint, string mapfingerprint)
		{
			if(!hasbake) return "there is no lightmap bake";
			if(mapfingerprint == null) return "the map's TEXTMAP could not be parsed back";
			if(mapfingerprint != bakefingerprint) return "the map changed since the bake";
			return null;
		}

		// A fingerprint being computed for the preview: the map's copy is made and disposed on this
		// thread, only its UDMF write and hash run on the worker
		private sealed class LightmapPreviewCheck
		{
			public LightmapBakeCache Bake;
			public MapSet Copy;
			public Task<string> Fingerprint;
			public long ChangeVersion, SourceVersion;
			public long UITime, WorkerTime;
		}

		// Checks the bake against the map now if either changed since the last check. One already
		// running is finished first, and checked again if the map moved on while it ran.
		public void RefreshLightmapPreview()
		{
			for(int i = 0; i < 2 && BeginLightmapPreviewCheck(); i++) FinishLightmapPreviewCheck();
		}

		// Re-checks once the map has held still for the debounce, only in Visual mode with the preview on.
		// The timer runs in every mode; outside Visual mode a tick only collects a finished check.
		private void OnLightmapPreviewTick(object sender, EventArgs e)
		{
			if(lightmapcheck != null)
			{
				if(lightmapcheck.Fingerprint.IsCompleted) FinishLightmapPreviewCheck();
				return;
			}
			if(isdisposed || maploading || undoredo == null || !General.Settings.LightmapPreview || !(General.Editing.Mode is VisualMode)) return;
			if(lightmappreview.Settled(undoredo.ChangeVersion, lightmapsourceversion)) BeginLightmapPreviewCheck();
		}

		// Returns true while a fingerprint is being computed; otherwise the check is done or can't run yet
		private bool BeginLightmapPreviewCheck()
		{
			if(lightmapcheck != null) return true;
			// A script editing the map on its own thread, or a save, leaves the check for later (as the autosaver does)
			if(isdisposed || maploading || issaving || map == null || !map.IsSafeToAccess || undoredo == null || !General.Settings.LightmapPreview) return false;
			if(!lightmappreview.Stale(undoredo.ChangeVersion, lightmapsourceversion)) return false;
			lightmappreview.MarkChecked(undoredo.ChangeVersion, lightmapsourceversion);
			if(lightmapbake == null)
			{
				ApplyLightmapPreviewCheck(null, null, null, null);
				return false;
			}

			Stopwatch timer = Stopwatch.StartNew();
			LightmapPreviewCheck check = new LightmapPreviewCheck { Bake = lightmapbake, ChangeVersion = undoredo.ChangeVersion, SourceVersion = lightmapsourceversion };
			bool waschanged = changed;
			try { check.Copy = CloneForOutput(); }
			catch(Exception e)
			{
				ApplyLightmapPreviewCheck(lightmapbake, null, "copying the map failed: " + e.GetType().Name + ": " + e.Message, null);
				return false;
			}
			finally { if(!waschanged) ForceMapIsChangedFalse(); }

			MapSet copy = check.Copy;
			UniversalStreamWriter writer = new UniversalStreamWriter();
			string engine = config.EngineName;
			string emissive = EmissiveDigest;
			check.Fingerprint = Task.Run(() =>
			{
				Stopwatch worker = Stopwatch.StartNew();
				string fingerprint = BakeFingerprint.Combine(TextmapFingerprint(WriteTextmap(writer, copy, engine)), emissive);
				check.WorkerTime = worker.ElapsedMilliseconds;
				return fingerprint;
			});
			check.UITime = timer.ElapsedMilliseconds;
			lightmapcheck = check;
			return true;
		}

		private void FinishLightmapPreviewCheck()
		{
			Stopwatch timer = Stopwatch.StartNew();
			LightmapPreviewCheck check = lightmapcheck;
			lightmapcheck = null;
			string fingerprint = null;
			string failure = null;
			try { fingerprint = check.Fingerprint.Result; }
			catch(AggregateException e) { failure = "the fingerprint failed: " + e.InnerException.GetType().Name + ": " + e.InnerException.Message; }

			// Disposing the copy's sidedefs sets the changed flag (Sidedef.SetSectorP); the copy is no edit
			bool waschanged = changed;
			check.Copy.Dispose();
			if(!waschanged) ForceMapIsChangedFalse();

			// The map or the bake moved on while the worker ran: its answer is for neither, check again
			if(isdisposed || undoredo == null || check.ChangeVersion != undoredo.ChangeVersion || check.SourceVersion != lightmapsourceversion) return;
			check.UITime += timer.ElapsedMilliseconds;
			ApplyLightmapPreviewCheck(check.Bake, fingerprint, failure, check);
		}

		// failure, when set, is the reason; else the fingerprints decide. Logs every check that had a bake.
		private void ApplyLightmapPreviewCheck(LightmapBakeCache bake, string fingerprint, string failure, LightmapPreviewCheck check)
		{
			Stopwatch timer = Stopwatch.StartNew();
			string reason = failure ?? LightmapPreviewUnavailable(bake != null, bake != null ? bake.Fingerprint : null, fingerprint);
			if(reason == null) reason = lightmappreview.Build(bake, map);
			bool changedreason = lightmappreview.SetResult(reason);
			if(bake != null)
			{
				long uitime = timer.ElapsedMilliseconds + (check != null ? check.UITime : 0);
				General.WriteLogLine("Lightmap preview check: " + (reason == null ? "on (" + bake.Summary + ")" : "off, " + reason) +
					" (" + uitime + " ms on the UI thread" + (check != null ? ", " + check.WorkerTime + " ms on the worker" : "") + ").");
			}
			if((reason == null || changedreason) && LightmapPreviewChanged != null) LightmapPreviewChanged(this, EventArgs.Empty);
		}

		// A check still running when the map closes: its copy is disposed here, not left to the worker
		private void CancelLightmapPreviewCheck()
		{
			if(lightmapcheck == null) return;
			try { lightmapcheck.Fingerprint.Wait(); }
			catch(AggregateException) { }
			lightmapcheck.Copy.Dispose();
			lightmapcheck = null;
		}

		#endregion

		#region ================== 2D Cursor

		private void OnCursor2DChanged(object sender, EventArgs e)
		{
			// Placing or clearing the cursor turns a polar grid on or off
			General.MainWindow.UpdateGrid(grid);
			General.Interface.RedrawDisplay();
		}

		private static string FormatCursor2D(Vector2D pos)
		{
			return pos.x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ", "
				+ pos.y.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
		}

		private void PlaceCursor2DWithStatus(Vector2D pos)
		{
			cursor2d.Place(pos);
			General.Interface.DisplayStatus(StatusType.Action, "Placed the 2D cursor at " + FormatCursor2D(cursor2d.Position));
		}

		[BeginAction("place2dcursor")]
		internal void PlaceCursor2DAtMouse()
		{
			ClassicMode mode = General.Editing.Mode as ClassicMode;
			if(mode == null)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "The 2D cursor can only be placed in a classic mode.");
				return;
			}

			if(!mode.IsMouseInside)
			{
				General.Interface.DisplayStatus(StatusType.Warning, CURSOR2D_POINT_AT_MAP);
				return;
			}

			PlaceCursor2DAtPoint(mode.MouseMapPos);
		}

		private const string CURSOR2D_POINT_AT_MAP = "Point at the map to place the 2D cursor, or use Edit > 2D Cursor > Place by Click.";

		// Snaps like Draw Lines without its modifier keys: a nearby vertex with auto-merge on, else the grid with snap on
		internal Vector2D SnapCursor2DPosition(Vector2D pos)
		{
			Vertex nearest = null;
			if(General.Interface.AutoMerge && renderer2d != null)
				nearest = map.NearestVertexSquareRange(pos, 10.0 / renderer2d.Scale);

			if(nearest != null) return nearest.Position;
			// The normal grid even while the polar grid is active, so the polar centre can move to any grid point
			if(General.Interface.SnapToGrid) return grid.SnappedToRectGrid(pos);
			return pos;
		}

		internal void PlaceCursor2DAtPoint(Vector2D pos)
		{
			if(!pos.IsFinite())
			{
				General.Interface.DisplayStatus(StatusType.Warning, CURSOR2D_POINT_AT_MAP);
				return;
			}

			PlaceCursor2DWithStatus(SnapCursor2DPosition(pos));
		}

		[BeginAction("place2dcursorbyclick")]
		internal void PlaceCursor2DByClick()
		{
			if(!(General.Editing.Mode is ClassicMode))
			{
				General.Interface.DisplayStatus(StatusType.Warning, "The 2D cursor can only be placed in a classic mode.");
				return;
			}

			General.MainWindow.ArmCursor2DPick();
		}

		[BeginAction("place2dcursoratselection")]
		internal void PlaceCursor2DAtSelection()
		{
			HashSet<Vertex> verts = new HashSet<Vertex>(map.GetSelectedVertices(true));
			foreach(Linedef ld in map.GetSelectedLinedefs(true))
			{
				verts.Add(ld.Start);
				verts.Add(ld.End);
			}
			foreach(Sector s in map.GetSelectedSectors(true))
			{
				foreach(Sidedef sd in s.Sidedefs)
				{
					verts.Add(sd.Line.Start);
					verts.Add(sd.Line.End);
				}
			}

			List<Vector2D> points = new List<Vector2D>(verts.Count);
			foreach(Vertex v in verts) points.Add(v.Position);
			List<KeyValuePair<Vector2D, double>> things = new List<KeyValuePair<Vector2D, double>>();
			foreach(Thing t in map.GetSelectedThings(true))
				things.Add(new KeyValuePair<Vector2D, double>(t.Position, t.Size));

			Vector2D center;
			if(!Cursor2D.TryGetSelectionCenter(points, things, out center))
			{
				object highlighted = (General.Editing.Mode != null) ? General.Editing.Mode.HighlightedObject : null;
				if(highlighted is Vertex) center = ((Vertex)highlighted).Position;
				else if(highlighted is Thing) center = ((Thing)highlighted).Position;
				else if(highlighted is Linedef) center = ((Linedef)highlighted).GetCenterPoint();
				else if(highlighted is Sector)
				{
					RectangleF box = ((Sector)highlighted).BBox;
					center = new Vector2D(box.Left + box.Width * 0.5, box.Top + box.Height * 0.5);
				}
				else
				{
					General.Interface.DisplayStatus(StatusType.Warning, "Select or highlight something to place the 2D cursor at.");
					return;
				}
			}

			PlaceCursor2DWithStatus(center);
		}

		[BeginAction("clear2dcursor")]
		internal void ClearCursor2D()
		{
			cursor2d.Clear();
			General.Interface.DisplayStatus(StatusType.Action, "Cleared the 2D cursor.");
		}

		#endregion

		#region ================== Rulers

		private void OnRulersChanged(object sender, EventArgs e)
		{
			General.Interface.RedrawDisplay();
		}

		[BeginAction("clearrulers")]
		internal void ClearRulers()
		{
			int count = rulers.Count;
			if(count == 0)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "There are no rulers to remove.");
				return;
			}
			rulers.Clear();
			General.Interface.DisplayStatus(StatusType.Action, "Removed " + count + (count == 1 ? " ruler." : " rulers."));
		}

		#endregion

		#region ================== View Bookmarks

		// Called after the .dbs is read or written, so close can tell whether bookmarks changed since
		internal void MarkBookmarksWritten()
		{
			bookmarkswrittenversion = bookmarks.Version;
		}

		// Writes the .dbs of an unchanged map whose bookmarks changed, as Save does on an unchanged map
		internal void SaveBookmarksIfChanged()
		{
			if(bookmarks.Version == bookmarkswrittenversion || string.IsNullOrEmpty(filepathname)) return;

			// Save's own rule: the .dbs goes alone only when the map itself needs no save (a pending rename does)
			if(MapSaveRequired(filepathname, SavePurpose.Normal)) return;
			if(SaveSettingsFile(filepathname)) General.WriteLogLine("Wrote the map settings file for changed view bookmarks.");
		}

		// The current 2D view or Visual camera; false (with a status warning) in any other mode
		internal bool CaptureView(out ViewBookmark view)
		{
			view = null;
			EditMode mode = General.Editing.Mode;
			if(mode is ClassicMode)
			{
				view = new ViewBookmark
				{
					Kind = ViewBookmarkKind.View2D,
					Position = new Vector3D(renderer2d.OffsetX, renderer2d.OffsetY, 0),
					Scale = renderer2d.Scale,
				};
			}
			else if(mode is VisualMode)
			{
				view = new ViewBookmark
				{
					Kind = ViewBookmarkKind.VisualCamera,
					Position = visualcamera.Position,
					AngleXY = visualcamera.AngleXY,
					AngleZ = visualcamera.AngleZ,
				};
			}
			else
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Bookmarks need a classic or Visual mode.");
				return false;
			}

			if(!view.IsFinite())
			{
				General.Interface.DisplayStatus(StatusType.Warning, "The current view can't be saved as a bookmark.");
				view = null;
				return false;
			}
			return true;
		}

		internal void GoToBookmark(ViewBookmark b)
		{
			if(b == null) return;
			EditMode mode = General.Editing.Mode;
			ViewBookmarkRoute route = ViewBookmarks.RecallRoute(b.Kind, mode is ClassicMode, mode is VisualMode);

			if(route == ViewBookmarkRoute.Unavailable)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Bookmarks need a classic or Visual mode.");
				return;
			}

			// A mode switch would drop the drawing or edit in progress
			if(route != ViewBookmarkRoute.InPlace && mode.Attributes.Volatile)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Finish or cancel the current mode first.");
				return;
			}

			if(route == ViewBookmarkRoute.SwitchToVisual)
			{
				EditModeInfo target = null;
				foreach(EditModeInfo emi in General.Editing.ModesInfo)
				{
					if(typeof(VisualMode).IsAssignableFrom(emi.Type) && General.Editing.GetEditModeInfo(emi.Type) != null)
					{
						target = emi;
						break;
					}
				}
				if(target == null)
				{
					General.Interface.DisplayStatus(StatusType.Warning, "No Visual mode is available for this map.");
					return;
				}

				pendingbookmarkcamera = b;
				try { target.SwitchToMode(); }
				finally { pendingbookmarkcamera = null; }
				if(!(General.Editing.Mode is VisualMode)) return;
			}
			else if(route == ViewBookmarkRoute.SwitchToClassic)
			{
				if(General.Editing.PreviousClassicMode != null)
					General.Editing.ChangeMode(General.Editing.PreviousClassicMode.Name);
				else
					General.Editing.ChangeMode(configinfo.StartMode);
				if(!(General.Editing.Mode is ClassicMode))
				{
					General.Interface.DisplayStatus(StatusType.Warning, "Couldn't switch to a classic mode for bookmark '" + b.Name + "'.");
					return;
				}
				((ClassicMode)General.Editing.Mode).CenterOnCoordinates(new Vector2D(b.Position.x, b.Position.y), (float)b.Scale);
			}
			else if(b.Kind == ViewBookmarkKind.View2D)
			{
				((ClassicMode)mode).CenterOnCoordinates(new Vector2D(b.Position.x, b.Position.y), (float)b.Scale);
			}
			else
			{
				((VisualMode)mode).MoveCameraTo(b.Position, b.AngleXY, b.AngleZ);
			}

			if(b.Kind == ViewBookmarkKind.View2D)
				General.WriteLogLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
					"View bookmark '{0}': 2D view x {1} y {2} scale {3}", b.Name, renderer2d.OffsetX, renderer2d.OffsetY, renderer2d.Scale));
			else
				General.WriteLogLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
					"View bookmark '{0}': camera x {1} y {2} z {3} anglexy {4} anglez {5}", b.Name,
					visualcamera.Position.x, visualcamera.Position.y, visualcamera.Position.z, visualcamera.AngleXY, visualcamera.AngleZ));
			General.Interface.DisplayStatus(StatusType.Action, "Went to bookmark '" + b.Name + "'.");
			General.Interface.RedrawDisplay();
		}

		internal void GoToBookmarkSlot(int slot)
		{
			ViewBookmark b = bookmarks.FindSlot(slot);
			if(b == null)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Bookmark slot " + slot + " is empty.");
				return;
			}
			GoToBookmark(b);
		}

		internal void SaveViewToSlot(int slot)
		{
			ViewBookmark view;
			if(!CaptureView(out view)) return;
			ViewBookmark stored = bookmarks.StoreSlot(slot, view);
			if(stored == null)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "A map holds at most " + ViewBookmarks.MAX_COUNT + " bookmarks.");
				return;
			}
			General.Interface.DisplayStatus(StatusType.Action, "Saved the view as '" + stored.Name + "' (slot " + slot + ").");
		}

		[BeginAction("addbookmark")]
		internal void AddBookmark()
		{
			ViewBookmark view;
			if(!CaptureView(out view)) return;
			if(bookmarks.Count >= ViewBookmarks.MAX_COUNT)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "A map holds at most " + ViewBookmarks.MAX_COUNT + " bookmarks.");
				return;
			}

			List<ViewBookmark> current = bookmarks.CloneList();
			using(BookmarkEditForm form = new BookmarkEditForm(current, null, "Bookmark " + (bookmarks.Count + 1), 0))
			{
				if(form.ShowDialog(General.MainWindow) != DialogResult.OK) return;
				view.Name = form.BookmarkName;
				view.Slot = form.Slot;
			}
			bookmarks.Add(view);
			General.Interface.DisplayStatus(StatusType.Action, "Added bookmark '" + view.Name + "'" + (view.Slot != 0 ? " (slot " + view.Slot + ")." : "."));
		}

		[BeginAction("managebookmarks")]
		internal void ManageBookmarks()
		{
			ViewBookmark target;
			using(BookmarksForm form = new BookmarksForm(bookmarks))
			{
				form.ShowDialog(General.MainWindow);
				target = form.GoToTarget;
			}
			if(target != null) GoToBookmark(target);
		}

		[BeginAction("gotobookmark1")] internal void GoToBookmark1() { GoToBookmarkSlot(1); }
		[BeginAction("gotobookmark2")] internal void GoToBookmark2() { GoToBookmarkSlot(2); }
		[BeginAction("gotobookmark3")] internal void GoToBookmark3() { GoToBookmarkSlot(3); }
		[BeginAction("gotobookmark4")] internal void GoToBookmark4() { GoToBookmarkSlot(4); }
		[BeginAction("gotobookmark5")] internal void GoToBookmark5() { GoToBookmarkSlot(5); }
		[BeginAction("gotobookmark6")] internal void GoToBookmark6() { GoToBookmarkSlot(6); }
		[BeginAction("gotobookmark7")] internal void GoToBookmark7() { GoToBookmarkSlot(7); }
		[BeginAction("gotobookmark8")] internal void GoToBookmark8() { GoToBookmarkSlot(8); }
		[BeginAction("gotobookmark9")] internal void GoToBookmark9() { GoToBookmarkSlot(9); }
		[BeginAction("gotobookmark10")] internal void GoToBookmark10() { GoToBookmarkSlot(10); }

		[BeginAction("setbookmark1")] internal void SetBookmark1() { SaveViewToSlot(1); }
		[BeginAction("setbookmark2")] internal void SetBookmark2() { SaveViewToSlot(2); }
		[BeginAction("setbookmark3")] internal void SetBookmark3() { SaveViewToSlot(3); }
		[BeginAction("setbookmark4")] internal void SetBookmark4() { SaveViewToSlot(4); }
		[BeginAction("setbookmark5")] internal void SetBookmark5() { SaveViewToSlot(5); }
		[BeginAction("setbookmark6")] internal void SetBookmark6() { SaveViewToSlot(6); }
		[BeginAction("setbookmark7")] internal void SetBookmark7() { SaveViewToSlot(7); }
		[BeginAction("setbookmark8")] internal void SetBookmark8() { SaveViewToSlot(8); }
		[BeginAction("setbookmark9")] internal void SetBookmark9() { SaveViewToSlot(9); }
		[BeginAction("setbookmark10")] internal void SetBookmark10() { SaveViewToSlot(10); }

		#endregion

		#region ================== Selection Groups

		// This adds selection to a group
		private void AddSelectionToGroup(int groupindex) 
		{
			General.Interface.SetCursor(Cursors.WaitCursor);

			// Make selection
			map.AddSelectionToGroup(groupindex); //mxd. switched groupmask to groupindex

			General.Interface.DisplayStatus(StatusType.Action, "Assigned selection to group " + (groupindex + 1));
			General.Interface.SetCursor(Cursors.Default);
		}

		// This selects a group
		private void SelectGroup(int groupindex)
		{
			// Select
			int groupmask = 0x01 << groupindex;
			map.SelectVerticesByGroup(groupmask);
			map.SelectLinedefsByGroup(groupmask);
			map.SelectSectorsByGroup(groupmask);
			map.SelectThingsByGroup(groupmask);

			// Redraw to show selection
			General.Interface.DisplayStatus(StatusType.Action, "Selected group " + (groupindex + 1));
			General.Interface.RedrawDisplay();
		}

		//mxd. This clears a group
		private void ClearGroup(int groupindex)
		{
			General.Interface.SetCursor(Cursors.WaitCursor);

			// Clear group
			map.ClearGroup(0x01 << groupindex);

			General.Interface.DisplayStatus(StatusType.Action, "Cleared group " + (groupindex + 1));
			General.Interface.SetCursor(Cursors.Default);
		}

		// Select actions
		[BeginAction("selectgroup1")]
		internal void SelectGroup1() { SelectGroup(0); }
		[BeginAction("selectgroup2")]
		internal void SelectGroup2() { SelectGroup(1); }
		[BeginAction("selectgroup3")]
		internal void SelectGroup3() { SelectGroup(2); }
		[BeginAction("selectgroup4")]
		internal void SelectGroup4() { SelectGroup(3); }
		[BeginAction("selectgroup5")]
		internal void SelectGroup5() { SelectGroup(4); }
		[BeginAction("selectgroup6")]
		internal void SelectGroup6() { SelectGroup(5); }
		[BeginAction("selectgroup7")]
		internal void SelectGroup7() { SelectGroup(6); }
		[BeginAction("selectgroup8")]
		internal void SelectGroup8() { SelectGroup(7); }
		[BeginAction("selectgroup9")]
		internal void SelectGroup9() { SelectGroup(8); }
		[BeginAction("selectgroup10")]
		internal void SelectGroup10() { SelectGroup(9); }

		// Assign actions
		[BeginAction("assigngroup1")]
		internal void AssignGroup1() { AddSelectionToGroup(0); }
		[BeginAction("assigngroup2")]
		internal void AssignGroup2() { AddSelectionToGroup(1); }
		[BeginAction("assigngroup3")]
		internal void AssignGroup3() { AddSelectionToGroup(2); }
		[BeginAction("assigngroup4")]
		internal void AssignGroup4() { AddSelectionToGroup(3); }
		[BeginAction("assigngroup5")]
		internal void AssignGroup5() { AddSelectionToGroup(4); }
		[BeginAction("assigngroup6")]
		internal void AssignGroup6() { AddSelectionToGroup(5); }
		[BeginAction("assigngroup7")]
		internal void AssignGroup7() { AddSelectionToGroup(6); }
		[BeginAction("assigngroup8")]
		internal void AssignGroup8() { AddSelectionToGroup(7); }
		[BeginAction("assigngroup9")]
		internal void AssignGroup9() { AddSelectionToGroup(8); }
		[BeginAction("assigngroup10")]
		internal void AssignGroup10() { AddSelectionToGroup(9); }

		//mxd. Clear actions
		[BeginAction("cleargroup1")]
		internal void ClearGroup1() { ClearGroup(0); }
		[BeginAction("cleargroup2")]
		internal void ClearGroup2() { ClearGroup(1); }
		[BeginAction("cleargroup3")]
		internal void ClearGroup3() { ClearGroup(2); }
		[BeginAction("cleargroup4")]
		internal void ClearGroup4() { ClearGroup(3); }
		[BeginAction("cleargroup5")]
		internal void ClearGroup5() { ClearGroup(4); }
		[BeginAction("cleargroup6")]
		internal void ClearGroup6() { ClearGroup(5); }
		[BeginAction("cleargroup7")]
		internal void ClearGroup7() { ClearGroup(6); }
		[BeginAction("cleargroup8")]
		internal void ClearGroup8() { ClearGroup(7); }
		[BeginAction("cleargroup9")]
		internal void ClearGroup9() { ClearGroup(8); }
		[BeginAction("cleargroup10")]
		internal void ClearGroup10() { ClearGroup(9); }

		#endregion

		#region ================== [mxd] GZDB actions

		[BeginAction("gztogglemodels")]
		internal void ToggleModelsRenderingMode()
		{
			switch(General.Settings.GZDrawModelsMode)
			{
				case ModelRenderMode.NONE:
					General.Settings.GZDrawModelsMode = ModelRenderMode.SELECTION;
					General.MainWindow.DisplayStatus(StatusType.Action, "Models rendering mode: SELECTION ONLY");
					break;

				case ModelRenderMode.SELECTION:
					General.Settings.GZDrawModelsMode = ModelRenderMode.ACTIVE_THINGS_FILTER;
					General.MainWindow.DisplayStatus(StatusType.Action, "Models rendering mode: ACTIVE THINGS FILTER ONLY");
					break;

				case ModelRenderMode.ACTIVE_THINGS_FILTER:
					General.Settings.GZDrawModelsMode = ModelRenderMode.ALL;
					General.MainWindow.DisplayStatus(StatusType.Action, "Models rendering mode: ALL");
					break;

				case ModelRenderMode.ALL:
					General.Settings.GZDrawModelsMode = ModelRenderMode.NONE;
					General.MainWindow.DisplayStatus(StatusType.Action, "Models rendering mode: NONE");
					break;
			}

			General.MainWindow.RedrawDisplay();
			General.MainWindow.UpdateGZDoomPanel();
		}

		[BeginAction("gztogglelights")]
		internal void ToggleLightsRenderingMode()
		{
			if(General.Editing.Mode is ClassicMode)
			{
				switch(General.Settings.GZDrawLightsMode)
				{
					case LightRenderMode.NONE:
						General.Settings.GZDrawLightsMode = LightRenderMode.ALL;
						General.MainWindow.DisplayStatus(StatusType.Action, "Dynamic lights rendering mode: ALL");
						break;

					default:
						General.Settings.GZDrawLightsMode = LightRenderMode.NONE;
						General.MainWindow.DisplayStatus(StatusType.Action, "Dynamic lights rendering mode: NONE");
						break;
				}
			}
			else
			{
				switch(General.Settings.GZDrawLightsMode)
				{
					case LightRenderMode.NONE:
						General.Settings.GZDrawLightsMode = LightRenderMode.ALL;
						General.MainWindow.DisplayStatus(StatusType.Action, "Dynamic lights rendering mode: ALL");
						break;

					case LightRenderMode.ALL:
						General.Settings.GZDrawLightsMode = LightRenderMode.ALL_ANIMATED;
						General.MainWindow.DisplayStatus(StatusType.Action, "Dynamic lights rendering mode: ANIMATED");
						break;

					case LightRenderMode.ALL_ANIMATED:
						General.Settings.GZDrawLightsMode = LightRenderMode.NONE;
						General.MainWindow.DisplayStatus(StatusType.Action, "Dynamic lights rendering mode: NONE");
						break;
				}
			}

			General.MainWindow.RedrawDisplay();
			General.MainWindow.UpdateGZDoomPanel();
		}

		[BeginAction("gzreloadmodeldef")]
		internal void ReloadModeldef()
		{
			data.ReloadModeldef();
		}

		[BeginAction("gzreloadgldefs")]
		internal void ReloadGldefs()
		{
			data.ReloadGldefs();
		}

		#endregion

		#region ================== Script Editing

		// Show the script editor
		[BeginAction("openscripteditor")]
		internal void ShowScriptEditor() 
		{
			// Only show the script editor if there a script lumps defined
			if (!General.Map.Config.HasScriptLumps())
				return;

			OpenScriptEditorWindow();
		}

		// Shows the script editor window, also for a game configuration without script lumps (material editing)
		internal ScriptEditorForm OpenScriptEditorWindow()
		{
			Cursor.Current = Cursors.WaitCursor;

			// Load the window?
			if(scriptwindow == null) scriptwindow = new ScriptEditorForm();

			scriptwindow.ApplyStayOnTop();
			if(!scriptwindow.Visible) scriptwindow.Show();

			if(scriptwindow.WindowState == FormWindowState.Minimized)
				scriptwindow.WindowState = FormWindowState.Normal; //mxd

			scriptwindow.Activate();
			scriptwindow.Focus();

			Cursor.Current = Cursors.Default;
			return scriptwindow;
		}

		// The bound image (animation frame included, as the 3D view draws it) under the Visual mode crosshair
		internal bool GetMaterialTarget(out ImageData image, out MaterialTarget kind)
		{
			image = null;
			kind = MaterialTarget.Texture;
			VisualMode mode = General.Editing.Mode as VisualMode;
			if(mode == null || string.IsNullOrEmpty(config.DecorateGames)) return false;
			image = mode.GetTargetImage(out kind);
			if(image == null || image is UnknownImage) return false;
			if(General.Settings.GZAnimateTextures) image = data.ResolveAnimatedImage(image, false);
			return image != null;
		}

		// Opens the GLDEFS block and the shader behind the targeted surface or thing in the script editor
		[BeginAction("editmaterialoftarget")]
		internal void EditMaterialOfTarget()
		{
			ImageData image;
			MaterialTarget kind;
			if(!GetMaterialTarget(out image, out kind))
			{
				General.Interface.DisplayStatus(StatusType.Warning, string.IsNullOrEmpty(config.DecorateGames)
					? "This game configuration does not read GLDEFS." : "Target a surface or thing in Visual mode to edit its material.");
				return;
			}
			OpenScriptEditorWindow().Editor.EditMaterial(image, kind);
		}

		// An archive map's working copy is in a new temp folder every session, so it is keyed by the archive and entry
		private string MaterialDraftKey
		{
			get
			{
				if(string.IsNullOrEmpty(filepathname) || options == null) return null;
				return archivesource != null ? MaterialDrafts.MapKey(archivesource.ArchivePath, archivesource.EntryName, options.LevelName)
					: MaterialDrafts.MapKey(filepathname, null, options.LevelName);
			}
		}

		// Writes the script editor's unsaved material files, plus drafts kept for later, as this map's drafts.
		// A kept draft is superseded once its file is open in a tab.
		internal void SyncMaterialDrafts(ICollection<MaterialDraft> drafts, ICollection<MaterialSourceId> open)
		{
			try
			{
				materialdraftskept.RemoveAll(kept => open.Contains(kept.Id) || drafts.Any(d => d.Id.Equals(kept.Id)));

				// Save As moves the drafts to the new file's key
				string key = MaterialDraftKey;
				if(materialdraftkey != null && materialdraftkey != key) MaterialDrafts.Delete(MaterialDrafts.DefaultRoot, materialdraftkey);
				materialdraftkey = key;
				if(key == null) return;
				MaterialDrafts.Write(MaterialDrafts.DefaultRoot, key, SourcePathName, options.LevelName, drafts.Concat(materialdraftskept).ToList());
			}
			catch(Exception e)
			{
				General.WriteLogLine("Unable to write material drafts: " + e.GetType().Name + ": " + e.Message);
			}
		}

		// At map open: unsaved material edits left by a session that ended without closing this map
		private void OfferMaterialDrafts()
		{
			materialdraftskept = new List<MaterialDraft>();
			materialdraftkey = MaterialDraftKey;
			if(materialdraftkey == null) return;
			List<MaterialDraft> drafts;
			try
			{
				drafts = MaterialDrafts.Read(MaterialDrafts.DefaultRoot, materialdraftkey);
			}
			catch(Exception e)
			{
				General.WriteLogLine("Unable to read material drafts: " + e.GetType().Name + ": " + e.Message);
				return;
			}
			if(drafts.Count == 0) return;

			string files = string.Join("\n", drafts.Select(d => "    " + d.Id.Path + (d.Id.IsVirtual ? " (unsaved)" : string.Empty)));
			DialogResult result = General.ShowWarningMessage("Unsaved material edits from an earlier session were found for this map:\n" + files
				+ "\n\nYes restores them in the script editor and previews them. No deletes them. Cancel keeps them for the next time this map opens.", MessageBoxButtons.YesNoCancel);
			if(result == DialogResult.Yes)
			{
				// A failed restore keeps the drafts on disk for the next open
				materialdraftskept = drafts;
				try
				{
					var editor = OpenScriptEditorWindow().Editor;
					materialdraftskept.RemoveAll(editor.RestoreMaterialDrafts(drafts).Contains);
					editor.SyncMaterialDrafts();
				}
				catch(Exception e)
				{
					General.WriteLogLine("Unable to restore material drafts: " + e);
					General.ShowErrorMessage("Unable to restore the unsaved material edits: " + e.Message + "\nThey are kept for the next time this map opens.", MessageBoxButtons.OK);
				}
			}
			else if(result == DialogResult.No) SyncMaterialDrafts(new MaterialDraft[0], new MaterialSourceId[0]);
			else materialdraftskept = drafts;
		}

		// This asks the user to save changes in script files
		// Returns false when cancelled by the user
		internal bool AskSaveScriptChanges() 
		{
			// Window open?
			if(scriptwindow != null) 
			{
				// Ask to save changes
				// This also saves implicitly
				return scriptwindow.AskSaveAll();
			}

			// No problems
			return true;
		}

		// This applies the changed status for internal scripts
		internal void ApplyScriptChanged() 
		{
			// Remember if lumps are changed
			if(scriptwindow != null)
			{
				scriptschanged |= scriptwindow.Editor.CheckImplicitChanges();
			}
		}

		// Close the script editor
		// Specify true for the closing parameter when
		// the window is already in the closing process
		internal void CloseScriptEditor(bool closing, bool revertmaterials = false) 
		{
			if(scriptwindow != null) 
			{
				if(!scriptwindow.IsDisposed) 
				{
					// Remember what files were open
					scriptwindow.Editor.WriteOpenFilesToConfiguration();

					// Close now
					if(!closing) scriptwindow.Close(revertmaterials);
				}

				// Done
				scriptwindow = null;
			}
		}

		// This checks if the scripts are changed
		private bool CheckScriptChanged() 
		{
			if(scriptwindow != null) 
			{
				// Check if scripts are changed			
				return scriptschanged || scriptwindow.Editor.CheckImplicitChanges();
			}
	
			return scriptschanged;
		}

		// This compiles all lumps that require compiling and stores the results
		// Returns true when our code worked properly (even when the compiler returned errors)
		private bool CompileScriptLumps() 
		{
			bool success = true;
			errors.Clear();

			// Go for all the map lumps
			foreach(MapLumpInfo lumpinfo in config.MapLumps.Values)
			{
				if((lumpinfo.Script != null || lumpinfo.ScriptBuild) && SkipLockedScripts(externalbehaviorlocked, lumpinfo.Name))
				{
					General.WriteLogLine("SCRIPTS not compiled: BEHAVIOR was compiled outside the editor");
					continue;
				}

				// Is this a script lump?
				if(lumpinfo.Script != null)
				{
					// Compile it now (but only if it's required or exists)
					if(lumpinfo.Required || tempwadreader.WadFile.FindLumpIndex(lumpinfo.Name) != -1)
						success &= tempwadreader.CompileLump(lumpinfo.Name, lumpinfo.Script, errors);
				}
				//mxd. Is this ACS script?
				else if(lumpinfo.ScriptBuild)
				{
					// Compile it using selected script compiler
					ScriptConfiguration cfg = General.GetScriptConfiguration(ScriptType.ACS);
					if(cfg != null)
					{
						success &= tempwadreader.CompileLump(lumpinfo.Name, cfg, errors);
					}
					else
					{
						General.ErrorLogger.Add(ErrorType.Error, "Unable to compile \"" + lumpinfo.Name + "\" script lump: unable to find suitable Script Configuration!");
						success = false;
					}
				}
			}

			return success;
		}

		internal static string DescribeScriptCompileErrors(List<CompilerError> errors, string compilerdescription)
		{
			CompilerError first = errors[0];
			string location = string.Empty;
			if(!string.IsNullOrEmpty(first.filename))
				location = (first.filename.StartsWith("?") ? first.filename.Substring(1) : Path.GetFileName(first.filename));
			if(first.linenumber != CompilerError.NO_LINE_NUMBER)
				location = (location.Length > 0 ? location + " " : string.Empty) + "line " + (first.linenumber + 1);

			string description = (first.description ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
			string result = "Scripts failed to compile (" + errors.Count + (errors.Count == 1 ? " error" : " errors") + "; first: "
				+ (location.Length > 0 ? location + ": " : string.Empty) + description.Trim() + "). "
				+ "Saving keeps the edited script text, but BEHAVIOR still holds the previous compiled scripts.";
			if(!string.IsNullOrEmpty(compilerdescription)) result += " Script compiler (Map Options): " + compilerdescription + ".";
			return result;
		}

		//mxd. Update script numbers and names, collect loose ACS files.
		private void LoadACS()
		{
			StageTimer timing = new StageTimer("Acs");
			LoadLibraryScripts();
			timing.Mark("LOADACS libraries");

			///////////////////////////////////////////
			// Step 1: Update script numbers and names
			///////////////////////////////////////////
			
			General.Map.Data.ScriptResources[ScriptType.ACS] = new HashSet<ScriptResource>();
			scriptsdeclarenone = false;
			bool scriptsfailed = false;
			bool includemissing = false;
			int scriptscount = 0; // Stays 0 when the SCRIPTS parse doesn't run

			// Find SCRIPTS lump and parse it
			foreach(MapLumpInfo maplumpinfo in config.MapLumps.Values) 
			{
				// Is this a script lump?
				if((maplumpinfo.ScriptBuild || maplumpinfo.Script != null) && maplumpinfo.Name == "SCRIPTS") 
				{
					ScriptConfiguration scriptconfig;
					if(maplumpinfo.ScriptBuild)
					{
						//mxd. More boilderplate
						// No compiler in the map options: the compile falls back to the game's default, so parse with it too
						string compilername = !string.IsNullOrEmpty(General.Map.Options.ScriptCompiler) ? General.Map.Options.ScriptCompiler : General.Map.ConfigSettings.DefaultScriptCompiler;
						if(compilername == null || !General.CompiledScriptConfigs.ContainsKey(compilername))
						{
							string error = "Unable to compile lump \"" + maplumpinfo.Name +
							               "\". Unable to find required script compiler configuration (\"" +
							               compilername + "\").";

							General.ErrorLogger.Add(ErrorType.Error, error);
							SetScriptNames(new List<ScriptItem>(), new List<ScriptItem>());
							return;
						}

						scriptconfig = General.CompiledScriptConfigs[compilername];
					}
					else
					{
						scriptconfig = maplumpinfo.Script;
					}
					
					// Load the lump data
					MemoryStream stream = GetLumpData(maplumpinfo.Name);
					if(stream != null && stream.Length > 0 && scriptconfig != null && scriptconfig.Compiler != null && scriptconfig.ScriptType == ScriptType.ACS)
					{
						// Get script names
						AcsParserSE parser = new AcsParserSE
						{
							IsMapScriptsLump = true,
							IgnoreErrors = true,
							OnInclude = delegate(AcsParserSE se, string includefile, AcsParserSE.IncludeType includetype)
							{
								TextResourceData includedata = General.Map.Data.GetTextResourceData(includefile);
								if (includedata == null)
								{
									General.ErrorLogger.Add(ErrorType.Error, "Could not find file to include while loading " + maplumpinfo.Name + ": " + includefile);
									includemissing = true;
									return false; // Fail
								}
								return se.Parse(includedata, true, includetype, false);
							}
						};

						//INFO: CompileLump() prepends lumpname with "?" to distinguish between temporary files and files compiled in place
						DataLocation location = new DataLocation { location = tempwadreader.WadFile.Filename, type = DataLocation.RESOURCE_WAD };
						TextResourceData trd = new TextResourceData(stream, location, "?SCRIPTS");
						if(parser.Parse(trd, scriptconfig.Compiler.Files, true, AcsParserSE.IncludeType.NONE, false))
						{
							// Add to text resource list
							General.Map.Data.ScriptResources[parser.ScriptType].UnionWith(parser.ScriptResources.Values);

							// Counted before the //$Skip filter, so all-skipped scripts don't fall back to BEHAVIOR
							scriptscount = parser.NamedScripts.Count + parser.NumberedScripts.Count;
							scriptsfailed = parser.HasError;

							// Only a clean parse can lock: a missing include or a parse error already stops the compile
							scriptsdeclarenone = !parser.HasError && !includemissing && parser.ScriptKeywordCount == 0;

							// Update the names
							UpdateScriptNames(parser);
						}
						else
						{
							// No own scripts; LOADACS libraries stay listed
							SetScriptNames(new List<ScriptItem>(), new List<ScriptItem>());
							scriptsfailed = true;
						}

						// Log errors, if any
						if(parser.HasError) parser.LogError();

						// Done here
						break;
					}
				}
			}

			timing.Mark("SCRIPTS parse");

			// No scripts in SCRIPTS: a BEHAVIOR compiled elsewhere still names them. A failed parse keeps its empty lists.
			if(UseBehaviorScriptNames(scriptsfailed, scriptscount)) LoadScriptNamesFromBehavior(timing);

			///////////////////////////////////////////
			// Step 2: Try to load unused ACS files
			///////////////////////////////////////////

			Dictionary<string, HashSet<string>> existingacsfiles = new Dictionary<string, HashSet<string>>();

			// Gather already parsed files...
			foreach(ScriptResource sr in General.Map.Data.ScriptResources[ScriptType.ACS])
			{
				if(!existingacsfiles.ContainsKey(sr.Resource.Location.location))
					existingacsfiles.Add(sr.Resource.Location.location, new HashSet<string>());

				existingacsfiles[sr.Resource.Location.location].Add(sr.Filename);
			}

			HashSet<ScriptResource> looseacsfiles = new HashSet<ScriptResource>();
			foreach(DataReader dr in General.Map.Data.Containers)
			{
				//TODO: implement for WADs
				if(dr is PK3StructuredReader)
				{
					PK3StructuredReader pkr = (PK3StructuredReader)dr;
					string[] acsfiles = acscache.AcsFiles(pkr.Serial, data.LumpFilterKey, () => pkr.GetFilesWithExt("", "acs", true));
					foreach(string acsfile in acsfiles)
					{
						if(!existingacsfiles.ContainsKey(pkr.Location.location) || !existingacsfiles[pkr.Location.location].Contains(acsfile))
						{
							// Listed only: ScriptResource reads the file itself when opened
							TextResourceData trd = new TextResourceData(dr, null, acsfile, true);
							looseacsfiles.Add(new ScriptResource(trd, ScriptType.ACS));
						}
					}
				}
			}

			// Add to the main collection
			General.Map.Data.ScriptResources[ScriptType.ACS].UnionWith(looseacsfiles);
			timing.Mark("loose ACS files");
		}

		internal static bool UseBehaviorScriptNames(bool parsefailed, int parsedcount)
		{
			return !parsefailed && parsedcount == 0;
		}

		// Script names and numbers from the map's compiled BEHAVIOR, or none when it has no readable one
		private void LoadScriptNamesFromBehavior(StageTimer timing)
		{
			MemoryStream stream = GetLumpData("BEHAVIOR");
			AcsObjectScripts result = (stream != null && stream.Length > 0) ? acscache.Behavior(stream.ToArray()) : null;
			timing.Mark("BEHAVIOR names");
			if(result == null)
			{
				SetScriptNames(new List<ScriptItem>(), new List<ScriptItem>());
				return;
			}

			// Its compiled #imports, read only here: with a SCRIPTS source, its parsed #import lines are the truth
			if(result.Libraries.Count > 0)
				importlibraries = CollectLibraries("BEHAVIOR imports", result.Libraries, new List<string>());
			timing.Mark("BEHAVIOR imports");

			SetScriptNames(result.Named, result.Numbered);
			General.WriteLogLine("Script names from compiled BEHAVIOR (" + result.Format + "): " + result.Named.Count + " named, " + result.Numbered.Count + " numbered");
			timing.Mark("script lists");
		}

		// Refreshes the LOADACS libraries' scripts; the BEHAVIOR imports are cleared until the fallback reads them
		private void LoadLibraryScripts()
		{
			// Only readers that can't change keep their answers; the rest are read again on every load
			acscache.Prune(data.ReusableContainerSerials());
			importlibraries = new AcsObjectScripts();
			loadacslibraries = CollectLibraries("LOADACS", new List<string>(), data.GetLoadAcsNames(acscache));
		}

		private AcsObjectScripts CollectLibraries(string route, List<string> imports, List<string> loadacs)
		{
			if(imports.Count == 0 && loadacs.Count == 0) return new AcsObjectScripts();
			Stopwatch timer = Stopwatch.StartNew();
			List<string> missing = new List<string>();
			List<string> loaded = new List<string>();
			AcsObjectScripts result = AcsLibraries.CollectParsed(imports, loadacs, lump => data.ResolveAcsLibrary(acscache, lump), missing, loaded);
			General.WriteLogLine("ACS libraries (" + route + ", " + timer.ElapsedMilliseconds + " ms): " + string.Join(", ", loaded)
				+ (missing.Count > 0 ? (loaded.Count > 0 ? "; " : "") + "not found: " + string.Join(", ", missing) : ""));
			return result;
		}

		//mxd
		internal void UpdateScriptNames(AcsParserSE parser)
		{
			importlibraries = new AcsObjectScripts();
			if(parser.HasError)
			{
				// No own scripts; LOADACS libraries stay listed
				SetScriptNames(new List<ScriptItem>(), new List<ScriptItem>());
			}
			else
			{
				SetScriptNames(parser.NamedScripts, parser.NumberedScripts);
			}
		}

		private void SetScriptNames(List<ScriptItem> named, List<ScriptItem> numbered)
		{
			// Library scripts after the map's own, in engine precedence: imports, then LOADACS
			named = new List<ScriptItem>(named);
			numbered = new List<ScriptItem>(numbered);
			AcsLibraries.Merge(named, numbered, importlibraries);
			AcsLibraries.Merge(named, numbered, loadacslibraries);

			// Add to collections
			namedscripts = new Dictionary<string, ScriptItem>(named.Count, StringComparer.OrdinalIgnoreCase);
			numberedscripts = new Dictionary<int, ScriptItem>(numbered.Count);

			// Sort script names
			named.Sort(ScriptItem.SortByName);
			numbered.Sort(ScriptItem.SortByIndex);

			// Add scripts, but only those the user didn't want to skip (using the //$Skip editor key)
			foreach(ScriptItem item in named)
			{
				if(!item.Skip && !namedscripts.ContainsKey(item.Name.ToLowerInvariant()))
					namedscripts.Add(item.Name.ToLowerInvariant(), item);
			}

			// Add scripts, but only those the user didn't want to skip (using the //$Skip editor key)
			foreach (ScriptItem item in numbered)
			{
				if(!item.Skip && !numberedscripts.ContainsKey(item.Index))
					numberedscripts.Add(item.Index, item);
			}
		}

		//mxd
		public bool ScriptNumberExists(int scriptnumber)
		{
			return numberedscripts.ContainsKey(scriptnumber);
		}

		//mxd
		public bool ScriptNameExists(string scriptname)
		{
			return namedscripts.ContainsKey(scriptname);
		}

		#endregion

		#region ================== Methods

		/// <summary>Creates a thing outside the edited map, for drawing previews: changing it records no undo
		/// and never marks the map unsaved. Dispose it when done.</summary>
		public Thing CreatePreviewThing()
		{
			if(previewmap == null || previewmap.IsDisposed) previewmap = new MapSet();
			return previewmap.CreateThing();
		}

		// This updates everything after the configuration or settings have been changed
		internal void UpdateConfiguration()
		{
			UpdateFavorites();
			// Update map
			map.UpdateConfiguration();

			// Update settings
			renderer3d.CreateProjection();
			renderer3d.UpdateVertexHandle(); //mxd
			renderer3d.UpdateVisualSlopeHandle();

			// Things filters
			General.MainWindow.UpdateThingsFilters();
		}

		internal void UpdateFavorites()
		{
			if(favorites == null) favorites = new TextureFavorites(General.Settings.Config, configinfo.SettingsKey, General.WriteLogLine);
			else favorites.Rekey(configinfo.SettingsKey);
		}

		// This changes thing filter
		public void ChangeThingFilter(ThingsFilter newfilter) 
		{
			// We have a special filter for null
			if(newfilter == null) newfilter = new NullThingsFilter();

			// Deactivate old filter
			if(thingsfilter != null) thingsfilter.Deactivate();

			// Change
			thingsfilter = newfilter;
			if(!(newfilter is NullThingsFilter)) lastthingsfiltername = newfilter.Name;

			// Activate filter
			thingsfilter.Activate();

			// Update interface
			General.MainWindow.ReflectThingsFilter();

			// Redraw
			General.MainWindow.RedrawDisplay();
		}

		// This sets a new mapset for editing
		private void ChangeMapSet(MapSet newmap) 
		{
			// Let the plugin and editing mode know
			General.Plugins.OnMapSetChangeBegin();
			if(General.Editing.Mode != null) General.Editing.Mode.OnMapSetChangeBegin();
			this.visualcamera.Sector = null;

			// Can't have a selection in an old map set
			map.ClearAllSelected();

			// Reset surfaces
			renderer2d.Surfaces.Reset();

			// Apply
			map.Dispose();
			map = newmap;
			map.UpdateConfiguration();
			map.SnapAllToAccuracy();
			map.Update();
			thingsfilter.Update();

			// Let the plugin and editing mode know
			General.Plugins.OnMapSetChangeEnd();
			if(General.Editing.Mode != null) General.Editing.Mode.OnMapSetChangeEnd();
		}

		// This reloads resources
		[BeginAction("reloadresources")]
		internal void DoReloadResource() 
		{
			//mxd. Get rid of old errors
			General.ErrorLogger.Clear();
			
			// Set this to false so we can see if errors are added
			General.ErrorLogger.IsErrorAdded = false;

#if DEBUG 
			DebugConsole.Clear();
#endif

			ReloadResources(true, true, true);

			if(General.ErrorLogger.IsErrorAdded)
			{
				// Show any errors if preferred
				General.MainWindow.DisplayStatus(StatusType.Warning, "There were errors during resources loading!");
				if(General.Settings.ShowErrorsWindow) General.MainWindow.ShowErrors();
			}
			else
			{
				General.MainWindow.DisplayReady();
			}

		}

		internal void ReloadResources(bool clearerrors, bool runprepostcommands) //mxd. clearerrors flag
		{
			ReloadResources(clearerrors, runprepostcommands, false);
		}

		// After UDB rewrote one of its own resources (a generated texture pack): only readers whose file
		// changed are rebuilt, and the user's reload commands don't run, since the write was UDB's
		internal void ReloadChangedResources()
		{
			ReloadResources(false, false, true);
		}

		private void ReloadResources(bool clearerrors, bool runprepostcommands, bool incremental)
		{
			StageTimer timing = new StageTimer("Reload");

			// Keep old display info
			StatusInfo oldstatus = General.MainWindow.Status;
			Cursor oldcursor = Cursor.Current;

			// Check if there's a pre command to run, and try to execute it
			if (runprepostcommands && !string.IsNullOrWhiteSpace(options.ReloadResourcePreCommand.Commands))
			{
				if(!ExecuteExternalCommand(options.ReloadResourcePreCommand))
				{
					General.WriteLogLine("Reloading resources was canceled when executing the reload resource pre command.");

					// Reset status
					General.MainWindow.DisplayStatus(StatusType.Warning, "Reloading resourcess was canceled.");
					Cursor.Current = oldcursor;

					return;
				}
			}

			// Show status
			if(InteractionLog.Enabled) InteractionLog.ResourcesStarting("reload");
			General.MainWindow.DisplayStatus(StatusType.Busy, "Reloading data resources...");
			Cursor.Current = Cursors.WaitCursor;
			timing.Mark("pre-command");

			// An EMITDEFS change makes the bake stale, so the preview checks again
			string olddigest = EmissiveDigest;

			// Clean up
			using(ResourceReaderPool readers = incremental ? data.DetachReadersForReload() : null)
			{
				data.Dispose();
				data = null;
				config = null;
				configinfo = null;
				timing.Mark("dispose");
				GC.Collect();
				GC.WaitForPendingFinalizers();
				GC.Collect(); //mxd
				timing.Mark("GC");

				// Clear errors?
				if(clearerrors) General.ErrorLogger.Clear();

				// Reload game configuration
				General.WriteLogLine("Reloading game configuration...");
				configinfo = General.GetConfigurationInfo(options.ConfigFile);
				config = new GameConfiguration(configinfo.Configuration); //mxd
				General.Editing.UpdateCurrentEditModes();
				timing.Mark("config rebuild");

				// Reload data resources
				General.WriteLogLine("Reloading data resources...");
				data = new DataManager { MaterialOverlays = MaterialOverlays };
				if(!string.IsNullOrEmpty(filepathname))
				{
					DataLocation maplocation = new DataLocation(DataLocation.RESOURCE_WAD, filepathname, options.StrictPatches, false, false, null);
					data.Load(configinfo.Resources, options.Resources, maplocation, readers);
				}
				else
				{
					data.Load(configinfo.Resources, options.Resources, readers);
				}
			}
			timing.Mark("data load");
			if(EmissiveDigest != olddigest) lightmapsourceversion++;
			UpdateFavorites();

			// Apply new settings to map elements
			map.UpdateConfiguration();
			timing.Mark("map configuration");

			// Re-link the background image
			grid.LinkBackground();

			// Inform all plugins that the resources are reloaded
			General.Plugins.ReloadResources();

			// Material editor tabs follow their files into the new readers
			if(IsScriptsWindowOpen) scriptwindow.Editor.OnResourcesReloaded();

			// Inform editing mode that the resources are reloaded
			if(General.Editing.Mode != null)
			{
				General.Editing.Mode.OnReloadResources();

				//mxd. Also Check appropriate button on interface
				General.MainWindow.CheckEditModeButton(General.Editing.Mode.EditModeButtonName);
			}
			timing.Mark("plugins and edit mode");

			//mxd. Update script names
			LoadACS();
			RedetectExternalBehaviorAfterReload();
			timing.Mark("ACS");

			// Check if there's a post command to run, and try to execute it
			if (runprepostcommands && !string.IsNullOrWhiteSpace(options.ReloadResourcePostCommand.Commands))
			{
				if (!ExecuteExternalCommand(options.ReloadResourcePostCommand))
				{
					General.WriteLogLine("Failed to execute the reload resource post command successfully.");
				}
			}

			// Reset status
			General.MainWindow.DisplayStatus(oldstatus);
			Cursor.Current = oldcursor;
			timing.Mark("post-command and status");
			timing.Done();
		}

		public bool ExecuteExternalCommand(ExternalCommandSettings cmdsettings, string arguments = "")
		{
			string filename;

			do
			{
				filename = Path.ChangeExtension(Path.GetTempFileName(), ".cmd");
			}
			while (File.Exists(filename));

			File.WriteAllText(filename, cmdsettings.Commands);
			
			ProcessStartInfo startinfo = new ProcessStartInfo();
			startinfo.FileName = "cmd.exe";
			startinfo.Arguments = "/C " + filename + " " + arguments;
			if(!string.IsNullOrWhiteSpace(cmdsettings.WorkingDirectory))
				startinfo.WorkingDirectory = cmdsettings.WorkingDirectory;

			using(RunExternalCommandForm f = new RunExternalCommandForm(startinfo, cmdsettings))
			{
				f.ShowDialog();

				File.Delete(filename);

				return f.DialogResult == DialogResult.OK;
			}
		}

		// A map with no script lump to build has nothing for a new compiler to rebuild
		internal static bool ScriptCompilerChangeNeedsRebuild(string oldcompiler, string newcompiler, IEnumerable<MapLumpInfo> maplumps, WAD wad)
		{
			if(string.Equals(oldcompiler, newcompiler, StringComparison.Ordinal)) return false;
			foreach(MapLumpInfo info in maplumps)
				if(info.ScriptBuild && wad.FindLumpIndex(info.Name) != -1) return true;
			return false;
		}

		// A compiled BEHAVIOR holding scripts beside a SCRIPTS declaring none came from outside the editor
		// (an #import-only SCRIPTS counts as declaring its library's scripts, so it stays unlocked)
		internal static bool HasExternalBehavior(IEnumerable<MapLumpInfo> maplumps, WAD wad, bool scriptsdeclarenone)
		{
			bool buildsscripts = false;
			foreach(MapLumpInfo info in maplumps)
				if(info.Name == "SCRIPTS" && (info.ScriptBuild || (info.Script != null && info.Script.ScriptType == ScriptType.ACS))) { buildsscripts = true; break; }
			if(!buildsscripts) return false;

			Lump behavior = wad.FindLump("BEHAVIOR");
			if(behavior == null || behavior.Length == 0) return false;

			// An unreadable or damaged object may hold scripts; an intact one with none (an emptied SCRIPTS' build) has nothing to lose
			AcsObjectScripts compiled = ReadBehavior(behavior);
			if(compiled != null && compiled.Complete && compiled.Named.Count + compiled.Numbered.Count == 0) return false;
			if(scriptsdeclarenone) return true;

			Lump scripts = wad.FindLump("SCRIPTS");
			if(scripts == null) return true;
			scripts.Stream.Seek(0, SeekOrigin.Begin);
			foreach(byte b in scripts.Stream.ReadAllBytes())
				if(b != 0x09 && b != 0x0A && b != 0x0D && b != 0x20) return false;
			return true;
		}

		// Save Map's compile skips the locked SCRIPTS lump
		internal static bool SkipLockedScripts(bool locked, string lumpname)
		{
			return locked && lumpname == "SCRIPTS";
		}

		private static AcsObjectScripts ReadBehavior(Lump behavior)
		{
			behavior.Stream.Seek(0, SeekOrigin.Begin);
			return AcsObjectReader.Read(behavior.Stream.ReadAllBytes());
		}

		// At open and switch, once on the new lumps alone (so a failed load never keeps the last map's state), then after LoadACS
		private void DetectExternalBehavior(bool parsed)
		{
			if(!parsed) externalbehaviorunlocked = false;
			WAD wad = tempwadreader.WadFile;
			externalbehaviorlocked = HasExternalBehavior(config.MapLumps.Values, wad, parsed && scriptsdeclarenone);
			externalbehaviorlength = 0;
			if(!externalbehaviorlocked) return;

			Lump behavior = wad.FindLump("BEHAVIOR");
			externalbehaviorlength = behavior.Length;
			if(!parsed) return;
			AcsObjectScripts compiled = ReadBehavior(behavior);
			string count = compiled == null ? "unreadable" : (compiled.Named.Count + compiled.Numbered.Count) + " scripts";
			General.WriteLogLine("SCRIPTS locked: BEHAVIOR (" + externalbehaviorlength + " bytes, " + count + ") was compiled outside the editor and SCRIPTS declares none");
		}

		// After a resource reload: an include that was missing at open may resolve now. Only ever adds the lock, and never
		// while the Script Editor is open (its SCRIPTS tab was built unlocked) or after the user unlocked or edited SCRIPTS.
		private void RedetectExternalBehaviorAfterReload()
		{
			if(externalbehaviorlocked || externalbehaviorunlocked || scriptschanged || IsScriptsWindowOpen) return;
			DetectExternalBehavior(true);
		}

		internal void UnlockExternalBehavior()
		{
			if(!externalbehaviorlocked) return;
			externalbehaviorlocked = false;
			externalbehaviorunlocked = true;

			// A recompile flagged while locked (e.g. a compiler change) would build the empty SCRIPTS over BEHAVIOR; keep only the unsaved state
			if(scriptschanged)
			{
				scriptschanged = false;
				IsChanged = true;
			}
			General.WriteLogLine("Unlocked SCRIPTS: the next compile replaces the external BEHAVIOR (" + externalbehaviorlength + " bytes)");
		}

		// Game Configuration action
		[BeginAction("mapoptions")]
		internal void ShowMapOptions() 
		{
			// Cancel volatile mode, if any
			General.Editing.DisengageVolatileMode();

			// Show map options dialog
			// The form edits options in place, so read the old values before it opens
			string oldconfigfile = options.ConfigFile;
			string oldscriptcompiler = options.ScriptCompiler;
			MapOptionsForm optionsform = new MapOptionsForm(options, false);
			if(optionsform.ShowDialog(General.MainWindow) == DialogResult.OK)
			{
				// Apply new options
				this.options = optionsform.Options;
				ApplyConfiguration(oldconfigfile, oldscriptcompiler, optionsform.Conversion);
			}

			// Done
			optionsform.Dispose();
		}

		internal MapSetConversion PlanFormatConversion(ConfigurationInfo target, out string unavailable)
		{
			// Null when the converter doesn't cover either config; unavailable then names a config whose profile failed to load
			WAD wad = tempwadreader.WadFile;
			bool hasscripts = wad.FindLumpIndex("SCRIPTS") != -1 || wad.FindLumpIndex("BEHAVIOR") != -1;
			return MapSetConversion.Plan(map, config, configinfo, target, hasscripts, out unavailable);
		}

		[BeginAction("convertmapformat")]
		internal void ShowConvertMapFormat()
		{
			General.Editing.DisengageVolatileMode();
			using(ConvertMapFormatForm form = new ConvertMapFormatForm())
			{
				if(form.ShowDialog(General.MainWindow) != DialogResult.OK || form.Conversion == null || form.Target == null) return;
				ConvertMapFormat(form.Target, form.Conversion);
			}
		}

		internal void ConvertMapFormat(ConfigurationInfo target, MapSetConversion conversion)
		{
			// The Convert Map Format dialog's config switch: Map Options' apply with only the configuration changed
			if(!conversion.Fits(map)) throw new InvalidOperationException("The map changed after its format conversion was planned");
			string oldconfigfile = options.ConfigFile;
			string oldscriptcompiler = options.ScriptCompiler;
			options.ConfigFile = target.Filename;

			// As Map Options does for a new config, a map with no usable script compiler takes the target's default
			string compiler = target.DefaultScriptCompiler;
			if((string.IsNullOrEmpty(options.ScriptCompiler) || !General.CompiledScriptConfigs.ContainsKey(options.ScriptCompiler))
			   && !string.IsNullOrEmpty(compiler) && General.CompiledScriptConfigs.ContainsKey(compiler))
				options.ScriptCompiler = compiler;

			IsChanged = true;
			undoredo.InvalidateChangedBaseline();
			ApplyConfiguration(oldconfigfile, oldscriptcompiler, conversion);
		}

		internal void ApplyConfiguration(string oldconfigfile, string oldscriptcompiler, MapSetConversion conversion)
		{
			// Switches to options.ConfigFile after the options changed: the conversion (if any) is applied after the new format interface is in place
			if(conversion != null && !conversion.Fits(map))
			{
				// Nothing is switched yet, so the options go back to the old config with the map
				options.ConfigFile = oldconfigfile;
				throw new InvalidOperationException("The map changed after its format conversion was planned");
			}

			// Stop data manager
			data.Dispose();

			//mxd. Clear errors
			General.ErrorLogger.Clear();

			if(!string.Equals(options.ConfigFile, oldconfigfile, StringComparison.OrdinalIgnoreCase))
			{
				// The bake (this session's or the opened file's) is discarded: Test warns unless the saved map kept its LIGHTMAP
				if(lightmapbake != null) lightmapstale = true;
				ResetLightmapCache("the game configuration changed");
			}

			// Load new game configuration
			General.WriteLogLine("Loading game configuration \"" + options.ConfigFile + "\"...");
			configinfo = General.GetConfigurationInfo(options.ConfigFile);
			Type oldiotype = io.GetType(); //mxd
			int infocount;
			LightmapLighting oldlighting = ReadLightmapLighting(out infocount);

			if(conversion == null) LegacyTranslateBeforeSwitch(oldiotype);

			config = new GameConfiguration(configinfo.Configuration); //mxd
			configinfo.ApplyDefaults(config);
			General.Editing.UpdateCurrentEditModes();

			// Setup new map format IO
			General.WriteLogLine("Initializing map format interface " + config.FormatInterface + "...");
			io = MapSetIO.Create(config.FormatInterface, tempwadreader.WadFile, this);

			//mxd. Some lumps may've become unneeded during map format conversion.
			if(oldiotype != io.GetType())
				RemoveUnneededLumps(tempwadreader.WadFile, TEMP_MAP_HEADER, false);

			// Create required lumps if they don't exist yet
			CreateRequiredLumps(tempwadreader.WadFile, TEMP_MAP_HEADER);

			// A different script compiler must rebuild BEHAVIOR on the next Save Map, when the map has a script lump to rebuild
			if(ScriptCompilerChangeNeedsRebuild(oldscriptcompiler, options.ScriptCompiler, config.MapLumps.Values, tempwadreader.WadFile)) scriptschanged = true;

			// Let the plugins know
			General.Plugins.MapReconfigure();

			InteractionLog.BeginSuppressTex();
			try
			{
				if(conversion != null)
				{
					General.WriteLogLine("Converting map from " + conversion.Source.Format + " to " + conversion.Target.Format + ": " + conversion.Report.Summary());
					conversion.Apply(map, config);
					conversion.LogReport(map);
				}
				else
				{
					LegacyTranslateAfterSwitch(oldiotype);
				}
			}
			finally { InteractionLog.EndSuppressTex(); }

			// A binary format stores whole coordinates; snap now so the .dbs comment fingerprints match the saved map
			bool snapped = oldiotype != io.GetType() && !(io is UniversalMapSetIO);
			if(snapped) map.SnapAllToAccuracy();
			MoveBakeLighting(map, options.LightmapBake, oldlighting, oldiotype == typeof(UniversalMapSetIO), io is UniversalMapSetIO,
				t => General.Settings.ApplyCleanThingSettings(t, LightmapLighting.INFO_THING_TYPE));

			map.UpdateCustomLinedefColors();

			// Reload resources
			ReloadResources(false, false);

			// Sector surfaces read the data manager's light mode, so the snapped geometry updates only after the reload
			if(snapped) map.Update();

			// Undo levels hold the old format's data, so history ends here (after the reload: clearing refreshes the window, which reads the data manager)
			if(oldiotype != io.GetType())
			{
				undoredo.ClearAllUndos();
				undoredo.ClearAllRedosAndBranch();
			}

			// Update interface
			General.MainWindow.SetupInterface();
			General.MainWindow.UpdateThingsFilters();
			General.MainWindow.UpdateLinedefColorPresets(); //mxd
			General.MainWindow.UpdateInterface();

			// Done
			General.MainWindow.DisplayReady();
			General.MainWindow.RedrawDisplay(); //mxd
		}

		private void LegacyTranslateBeforeSwitch(Type oldiotype)
		{
			// The partial translation for config changes the converter doesn't cover (same format, or a config with no conversion profile)
			//mxd. Step 1 of hackish way to translate SP/MP thing flags to Hexen / UDMF formats...
			//TODO: add proper Doom -> Hexen thing flags translation to the configs?
			if(oldiotype == typeof(DoomMapSetIO) && configinfo.FormatInterface != "doommapsetio")
			{
				// Translate to UDMF using Doom things flags translation table
				foreach(Thing t in General.Map.Map.Things) t.TranslateToUDMF();
			}

			// Make sure the raw flags are up to date
			if (oldiotype == typeof(DoomMapSetIO) || oldiotype == typeof(HexenMapSetIO))
			{
				foreach (Thing t in General.Map.map.Things)
					t.UpdateRawFlagsFromFlags();

				foreach (Linedef ld in General.Map.Map.Linedefs)
					ld.UpdateRawFlagsFromFlags();
			}
		}

		private void LegacyTranslateAfterSwitch(Type oldiotype)
		{
			//mxd. Update linedef color presets and flags if required
			if(oldiotype == typeof(UniversalMapSetIO) && !(io is UniversalMapSetIO))
			{
				foreach(Linedef l in General.Map.Map.Linedefs) l.TranslateFromUDMF();
				foreach(Sidedef sd in General.Map.Map.Sidedefs) sd.TranslateFromUDMF(null); // after the linedefs, so a sidedef comment can move onto its line; no offset fold, as before
				foreach(Sector s in General.Map.Map.Sectors) s.TranslateFromUDMF();
				foreach(Thing t in General.Map.Map.Things) t.TranslateFromUDMF();
			}
			else if(oldiotype == typeof(DoomMapSetIO))
			{
				if(io is UniversalMapSetIO)
				{
					//Thing flags were already translated in Setp 1...
					//TODO: linedef actions will require the same handling...
					foreach(Linedef l in General.Map.Map.Linedefs) l.TranslateToUDMF(oldiotype);
				}
				else if(io is HexenMapSetIO)
				{
					// Step 2 of hackish way to translate SP/MP thing flags to Hexen map format...
					foreach(Thing t in General.Map.Map.Things) t.TranslateFromUDMF();
				}
			}
			else if(oldiotype != typeof(UniversalMapSetIO) && io is UniversalMapSetIO)
			{
				foreach(Linedef l in General.Map.Map.Linedefs) l.TranslateToUDMF(oldiotype);
				foreach(Thing t in General.Map.Map.Things) t.TranslateToUDMF();
			}

			// Drop all arguments
			if(oldiotype != typeof(DoomMapSetIO) && io is DoomMapSetIO)
			{

				foreach(Linedef l in General.Map.Map.Linedefs)
					for(int i = 0; i < l.Args.Length; i++) l.Args[i] = 0;
				foreach(Thing t in General.Map.Map.Things)
					for(int i = 0; i < t.Args.Length; i++) t.Args[i] = 0;
			}

			// Make sure the flags dictionary is up to date with flags that did not exist in the old game configuration
			if ((oldiotype == typeof(DoomMapSetIO) || oldiotype == typeof(HexenMapSetIO)) && (io is DoomMapSetIO || io is HexenMapSetIO))
			{
				foreach (Thing t in General.Map.Map.Things)
					t.UpdateFlagsFromRawFlags();

				foreach (Linedef ld in General.Map.Map.Linedefs)
					ld.UpdateFlagsFromRawFlags();
			}
		}

		// This shows the things filters setup
		[BeginAction("thingsfilterssetup")]
		internal void ShowThingsFiltersSetup() 
		{
			using(ThingsFiltersForm form = new ThingsFiltersForm())
				form.ShowDialog(General.MainWindow);
		}

		// Active filter -> show all -> the filter used last
		[BeginAction("thingsfiltertoggle")]
		internal void ToggleThingsFilter()
		{
			List<ThingsFilter> filters = new List<ThingsFilter>(configinfo.ThingsFilters);
			List<string> names = filters.ConvertAll(f => f.Name);
			SwitchThingsFilter(filters, ThingsFilter.ToggleIndex(names, filters.IndexOf(thingsfilter), lastthingsfiltername));
		}

		[BeginAction("thingsfilternext")]
		internal void NextThingsFilter()
		{
			List<ThingsFilter> filters = new List<ThingsFilter>(configinfo.ThingsFilters);
			SwitchThingsFilter(filters, ThingsFilter.CycleIndex(filters.Count, filters.IndexOf(thingsfilter), 1));
		}

		[BeginAction("thingsfilterprevious")]
		internal void PreviousThingsFilter()
		{
			List<ThingsFilter> filters = new List<ThingsFilter>(configinfo.ThingsFilters);
			SwitchThingsFilter(filters, ThingsFilter.CycleIndex(filters.Count, filters.IndexOf(thingsfilter), -1));
		}

		// Index -1 shows all things
		private void SwitchThingsFilter(List<ThingsFilter> filters, int index)
		{
			if(index < 0 && filters.Count == 0 && thingsfilter is NullThingsFilter)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "There are no things filters. Use View > Configure Things Filters to make one.");
				return;
			}
			ChangeThingFilter(index >= 0 ? filters[index] : null);
			General.Interface.DisplayStatus(StatusType.Action, "Things filter: " + thingsfilter.Name);
		}

		// A new filter with one "Type is one of" rule listing the selected things' types
		[BeginAction("thingsfilterfromselection")]
		internal void NewThingsFilterFromSelection()
		{
			List<Thing> things = new List<Thing>();
			VisualMode vm = General.Editing.Mode as VisualMode;
			if(vm != null)
			{
				foreach(VisualThing vt in vm.GetSelectedVisualThings(true)) things.Add(vt.Thing);
			}
			else
			{
				things.AddRange(map.GetSelectedThings(true));
			}

			if(things.Count == 0)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "This action requires a selection!");
				return;
			}

			SortedSet<int> types = new SortedSet<int>();
			foreach(Thing t in things) types.Add(t.Type);
			List<string> titles = new List<string>();
			foreach(int type in types) titles.Add(data.GetThingInfo(type).Title);
			HashSet<string> taken = new HashSet<string>();
			foreach(ThingsFilter other in configinfo.ThingsFilters) taken.Add(other.Name);

			ThingsFilter f = new ThingsFilter();
			f.Name = ThingsFilter.UniqueName(ThingsFilter.NameForTypes(titles), taken);
			f.Rules.Add(new ThingsFilterRule(ThingsFilterRuleSubject.Type, ThingsFilterRuleOperator.IsOneOf, "", ThingsFilterRule.FormatNumberList(types)));
			configinfo.ThingsFilters.Add(f);

			ChangeThingFilter(f);
			General.MainWindow.UpdateThingsFilters();
			configinfo.Changed = true;
			General.Interface.DisplayStatus(StatusType.Action, "Made things filter \"" + f.Name + "\"");
		}

		//mxd. This shows the linedef color presets window
		[BeginAction("linedefcolorssetup")]
		internal void ShowLinedefColorsSetup()
		{
			// Show things filter dialog
			using(LinedefColorPresetsForm form = new LinedefColorPresetsForm())
				form.ShowDialog(General.MainWindow);
		}

		// This returns true is the given type matches
		public bool IsType(Type t) 
		{
			return io.GetType() == t;
		}

		//mxd
		[BeginAction("snapvertstogrid")]
		private void SnapSelectedMapElementsToGrid() 
		{
			// Get selected elements
			ICollection<Vertex> verts = map.GetSelectedVertices(true);
			ICollection<Linedef> lines = map.GetSelectedLinedefs(true); // Sector lines are auto-selected when a sector is selected
			ICollection<Thing> things = map.GetSelectedThings(true);

			// Get vertices from selection
			Dictionary<int, Vertex> vertstosnap = new Dictionary<int, Vertex>(verts.Count);
			foreach(Vertex v in verts) vertstosnap.Add(v.Index, v);
			foreach(Linedef l in lines)
			{
				if(!vertstosnap.ContainsKey(l.Start.Index)) vertstosnap.Add(l.Start.Index, l.Start);
				if(!vertstosnap.ContainsKey(l.End.Index)) vertstosnap.Add(l.End.Index, l.End);
			}

			// Anything to snap?
			if(vertstosnap.Count == 0 && things.Count == 0) 
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Select any map element first!");
				return;
			}

			// Make undo
			undoredo.CreateUndo("Snap map elements to grid");

			// Do the snapping
			Cursor.Current = Cursors.AppStarting;

			// Snap vertices?
			int snappedverts = (vertstosnap.Count > 0 ? SnapVertices(vertstosnap.Values) : 0);

			// Snap things?..
			int snappedthings = (things.Count > 0 ? SnapThings(things) : 0);

			// Assemble status message
			List<string> message = new List<string>();
			if(snappedverts > 0) message.Add(snappedverts + " vertices");
			if(snappedthings > 0) message.Add(snappedthings + " things");

			// Map changed?
			if(message.Count > 0) 
			{
				// Display status
				General.Interface.DisplayStatus(StatusType.Info, "Snapped " + string.Join(" and ", message.ToArray()));

				// Warn the user
				/*if(snappedverts > 0) 
				{
					MessageBox.Show("Snapped " + snappedverts + " vertices to grid." + Environment.NewLine +
					                "It's a good idea to run Map Analysis Mode now.");
				}*/

				// Invoke clear selection to update sector highlight overlay
				General.Actions.InvokeAction("builder_clearselection");

				// Update cached values
				General.Map.Map.Update();

				// Map is changed
				General.Map.IsChanged = true;
			}
			else 
			{
				// Display status
				General.Interface.DisplayStatus(StatusType.Info, "Selected map elements were already on the grid.");

				// Withdraw undo
				undoredo.WithdrawUndo();
			}

			// Let the current editing mode know that we changed something
			General.Editing.Mode.OnMapElementsChanged();

			// Done
			General.Interface.RedrawDisplay();
			Cursor.Current = Cursors.Default;
		}

		//mxd
		private int SnapVertices(IEnumerable<Vertex> verts)
		{
			int snappedCount = 0;
			List<Vertex> movedVerts = new List<Vertex>();
			List<Linedef> movedLines = new List<Linedef>();

			//snap them all!
			foreach(Vertex v in verts) 
			{
				Vector2D pos = v.Position;
				v.SnapToGrid();

				if(v.Position.x != pos.x || v.Position.y != pos.y) 
				{
					snappedCount++;
					movedVerts.Add(v);
					foreach(Linedef l in v.Linedefs) 
					{
						if(!movedLines.Contains(l)) movedLines.Add(l);
					}
				}
			}

			//Create blockmap
			RectangleF area = MapSet.CreateArea(General.Map.Map.Vertices);
			BlockMap<BlockEntry> blockmap = new BlockMap<BlockEntry>(area);
			blockmap.AddVerticesSet(General.Map.Map.Vertices);

			//merge overlapping vertices using teh power of BLOCKMAP!!!11
			foreach(Vertex v in movedVerts) 
			{
				BlockEntry block = blockmap.GetBlockAt(v.Position);
				if(block == null) continue;

				foreach(Vertex blockVert in block.Vertices) 
				{
					if(blockVert.IsDisposed || blockVert.Index == v.Index || blockVert.Position != v.Position)
						continue;

					foreach(Linedef l in blockVert.Linedefs) 
					{
						if(!movedLines.Contains(l)) movedLines.Add(l);
					}
					v.Join(blockVert);
					break;
				}
			}

			// Update cached values of lines because we may need their length/angle
			General.Map.Map.Update(true, false);

			General.Map.Map.BeginAddRemove();
			MapSet.RemoveLoopedLinedefs(movedLines);
			MapSet.JoinOverlappingLines(movedLines);
			General.Map.Map.EndAddRemove();

			//get changed sectors
			List<Sector> changedSectors = new List<Sector>();
			foreach(Linedef l in movedLines) 
			{
				if(l == null || l.IsDisposed) continue;
				if(l.Front != null && l.Front.Sector != null && !changedSectors.Contains(l.Front.Sector))
					changedSectors.Add(l.Front.Sector);
				if(l.Back != null && l.Back.Sector != null && !changedSectors.Contains(l.Back.Sector))
					changedSectors.Add(l.Back.Sector);
			}

			// Now update area of sectors
			General.Map.Map.Update(false, true);

			//fix invalid sectors
			foreach(Sector s in changedSectors) 
			{
				if(s.BBox.IsEmpty) 
				{
					s.Dispose();
				} 
				else if(s.Sidedefs.Count < 3) 
				{
					bool merged = false;
					foreach(Sidedef side in s.Sidedefs) 
					{
						if(side.Other != null && side.Other.Sector != null) 
						{
							s.Join(side.Other.Sector);
							merged = true;
							break;
						}
					}

					//oh well, I don't know what else I can do here...
					if(!merged) s.Dispose();
				}
			}

			return snappedCount;
		}

		//mxd
		private static int SnapThings(IEnumerable<Thing> things)
		{
			int snappedCount = 0;

			//snap them all!
			foreach(Thing t in things) 
			{
				Vector2D pos = t.Position;
				t.SnapToGrid();
				if(t.Position.x != pos.x || t.Position.y != pos.y) snappedCount++;
			}

			return snappedCount;
		}

		public void GridVisibilityChanged()
		{
			renderer2d.GridVisibilityChanged();
		}

		/// <summary>
		/// This forces the "changed" variable to "false", which is normally not possible when setting the "IsChanged" property.
		/// USE WITH CARE! This should only be used in very specific circumstances, where the "IsChanged" property is set to true
		/// because of internal behavior
		/// </summary>
		internal void ForceMapIsChangedFalse()
		{
			changed = false;
			if(General.MainWindow != null) General.MainWindow.UpdateMapChangedStatus();
		}

		#endregion
	}
}
