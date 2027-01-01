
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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Macros;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Plugins;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Types;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder
{
	public static class General
	{
		#region ================== API Declarations and Mono compatibility

#if MONO_WINFORMS
		public static void ApplyMonoListViewFix(System.Windows.Forms.ListView listview)
		{
			if (listview.View == System.Windows.Forms.View.List)
			{
				listview.View = System.Windows.Forms.View.SmallIcon;
			}
		}
		
		public static void ApplyDataGridViewFix(System.Windows.Forms.DataGridView gridview)
		{
			if (gridview.RowsDefaultCellStyle != null && gridview.RowsDefaultCellStyle.Padding != new System.Windows.Forms.Padding(0,0,0,0))
			{
				gridview.RowsDefaultCellStyle.Padding = new System.Windows.Forms.Padding(0,0,0,0);
			}
		}

		// Mono's "Microsoft Sans Serif" fallback can have taller line metrics than Font.Height,
		// which makes Mono's built-in MessageBox/FileDialog buttons render with no text. Remap it
		// to the bundled Arimo font before any Font is measured. Must run before EnableVisualStyles().
		public static void ApplyMonoFontConfigFix()
		{
			if (Environment.GetEnvironmentVariable("FONTCONFIG_FILE") != null) return;

			string exedir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
			string fontsconf = Path.Combine(exedir, "..", "Fonts", "fonts-native.conf");
			if (File.Exists(fontsconf)) Environment.SetEnvironmentVariable("FONTCONFIG_FILE", fontsconf);
		}
#else
		public static void ApplyMonoListViewFix(System.Windows.Forms.ListView listview) {}
		public static void ApplyDataGridViewFix(System.Windows.Forms.DataGridView gridview) {}
#endif

#if NO_WIN32

	internal static void InvokeUIActions(MainForm mainform)
    {
		// Never a blocking Invoke: callers can hold locks the UI thread waits on (ErrorLogger, PK3Reader).
		// Exceptions from BeginInvoke vanish with no ThreadException, so ProcessQueuedUIActions logs them.
		mainform.BeginInvoke(new System.Action(() => { mainform.ProcessQueuedUIActions(); }));
	}

	[DllImport("libasound")]
	private static extern int snd_pcm_open(out IntPtr pcm, string name, int stream, int mode);

	[DllImport("libasound")]
	private static extern int snd_pcm_close(IntPtr pcm);

	private static int beepbusy;

	// Same open Mono's AlsaDevice does; when it fails Mono falls back to a null device whose play loop spins forever
	private static bool AlsaDefaultOpens()
	{
		try
		{
			IntPtr pcm;
			if(snd_pcm_open(out pcm, "default", 0, 0) < 0) return false;
			snd_pcm_close(pcm);
			return true;
		}
		catch(DllNotFoundException) { return false; }
		catch(EntryPointNotFoundException) { return false; }
	}

	internal static bool MessageBeep(MessageBeepType type)
	{
		// A beep arriving while one is still probing is dropped
		if(Interlocked.CompareExchange(ref beepbusy, 1, 0) != 0) return true;
		ThreadPool.QueueUserWorkItem(delegate
		{
			try
			{
				if(AlsaDefaultOpens()) System.Media.SystemSounds.Beep.Play();
			}
			catch(Exception) { } // An unhandled exception on a pool thread would end the process
			finally { Interlocked.Exchange(ref beepbusy, 0); }
		});
		return true;
	}

	internal static bool LockWindowUpdate(IntPtr hwnd)
	{
		// This can be safely ignored. It is a performance/flicker optimization. It might not even be needed on Windows anymore.
		return true;
	}

	internal unsafe static void ZeroPixels(PixelColor* pixels, int size)
	{
		var transparent = new PixelColor(0,0,0,0);
		for (int i = 0; i < size; i++)
			pixels[i] = transparent;
	}

	internal static void SetComboBoxItemHeight(ComboBox combobox, int height)
	{
		// Only used by FieldsEditorControl. Not sure what its purpose is, might only be visual adjustment that isn't strictly needed?
	}

#else
		[DllImport("user32.dll")]
		internal static extern bool LockWindowUpdate(IntPtr hwnd);

		[DllImport("kernel32.dll", EntryPoint = "RtlZeroMemory", SetLastError = false)]
		static extern void ZeroMemory(IntPtr dest, int size);

		internal unsafe static void ZeroPixels(PixelColor* pixels, int size) { ZeroMemory(new IntPtr(pixels), size * sizeof(PixelColor)); }

		[DllImport("user32.dll", EntryPoint = "SendMessage", SetLastError = true, CallingConvention = CallingConvention.StdCall)]
		static extern int SendMessage(IntPtr hwnd, uint Msg, IntPtr wParam, IntPtr lParam);

		internal static void SetComboBoxItemHeight(ComboBox combobox, int height)
		{
			SendMessage(combobox.Handle, General.CB_SETITEMHEIGHT, new IntPtr(-1), new IntPtr(height));
		}

		[DllImport("user32.dll", EntryPoint = "PostMessage", SetLastError = true, CallingConvention = CallingConvention.StdCall)]
        static extern int PostMessage(IntPtr hwnd, uint Msg, IntPtr wParam, IntPtr lParam);

		internal static void InvokeUIActions(MainForm mainform)
        {
			PostMessage(mainform.Handle, General.WM_UIACTION, IntPtr.Zero, IntPtr.Zero);
		}

		[DllImport("user32.dll", SetLastError = true)]
		internal static extern bool MessageBeep(MessageBeepType type);

		[DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
		private static extern uint GetShortPathName([MarshalAs(UnmanagedType.LPTStr)] string longpath, [MarshalAs(UnmanagedType.LPTStr)]StringBuilder shortpath, uint buffersize);
#endif

		#endregion

		#region ================== Constants

		// SendMessage API
		internal const int WM_USER = 0x400;
        internal const int WM_UIACTION = WM_USER + 1;
		internal const int WM_SYSCOMMAND = 0x112;
        internal const int WM_MOUSEHWHEEL = 0x020E; // [ZZ]
		internal const int WM_MOUSEWHEEL = 0x20A;
        internal const int SC_KEYMENU = 0xF100;
		internal const int CB_SETITEMHEIGHT = 0x153;
		//internal const int CB_SHOWDROPDOWN = 0x14F;
		//internal const int EM_GETSCROLLPOS = WM_USER + 221;
		//internal const int EM_SETSCROLLPOS = WM_USER + 222;
		//internal const int SB_HORZ = 0;
		//internal const int SB_VERT = 1;
		//internal const int SB_CTL = 2;
		//internal const int SIF_RANGE = 0x1;
		//internal const int SIF_PAGE = 0x2;
		//internal const int SIF_POS = 0x4;
		//internal const int SIF_DISABLENOSCROLL = 0x8;
		//internal const int SIF_TRACKPOS = 0x16;
		//internal const int SIF_ALL = SIF_RANGE + SIF_PAGE + SIF_POS + SIF_TRACKPOS;
		
		// Files and Folders
		private const string LEGACY_SETTINGS_FILE = "GZBuilder.cfg"; // To make transision from GZDB* easier
		private const string SETTINGS_FILE = "UDBuilder.cfg";
		private const string DEFAULT_SETTINGS_FILE = "UDBuilder.default.cfg"; //mxd
		private const string SETTINGS_DIR = "Doom Builder";
		private const string LOG_FILE = "UDBuilder.log";
		private const string GAME_CONFIGS_DIR = "Configurations";
		private const string COMPILERS_DIR = "Compilers";
		private const string PLUGINS_DIR = "Plugins";
		private const string SCRIPTS_DIR = "Scripting";
		private const string USER_COMPILERS_DIR = "UserCompilers";
		private const string USER_SCRIPTS_DIR = "UserScripting";
		private const string SCREENSHOTS_DIR = "Screenshots"; //mxd
		private const string SNIPPETS_DIR = "Snippets"; //mxd
		private const string MAP_RESTORE_DIR = "Restore"; //mxd
		private const string SPRITES_DIR = "Sprites";
		private const string TEXTURES_DIR = "Textures"; //mxd
		private const string HELP_FILE = "Refmanual.chm";
		private const string HELP_DIR = "Help";

		#endregion

		#region ================== Variables

		// Files and Folders
		private static string apppath;
		private static string settingspath;
		private static string restorepath; //mxd
		private static string logfile;
		private static string temppath;
		private static string configspath;
		private static string compilerspath;
		private static string scriptspath;
		private static string usercompilerspath;
		private static string userscriptspath;
		private static string snippetspath; //mxd
		private static string screenshotspath; //mxd
		private static string pluginspath;
		private static string spritespath;
		private static string texturespath; //mxd
		
		// Main objects
		private static Assembly thisasm;
		private static MainForm mainwindow;
		private static ProgramConfiguration settings;
		private static ClipboardHistory clipboardhistory;
		private static MapManager map;
		private static EditingManager editing;
		private static ActionManager actions;
		private static HintsManager hints; //mxd
		private static MacroManager macros;
		private static PluginManager plugins;
		private static ColorCollection colors;
		private static TypesManager types;
		private static ErrorLogger errorlogger;
		private static string commithash; //mxd. Git commit hash
		//private static Mutex appmutex;
		
		// Configurations
		private static List<ConfigurationInfo> configs;
		private static List<CompilerInfo> compilers;
		private static List<NodebuilderInfo> nodebuilders;
		private static Dictionary<string, ScriptConfiguration> scriptconfigs;
		private static Dictionary<string, ScriptConfiguration> compiledscriptconfigs; //mxd
		
		// States
		private static bool debugbuild;
		
		// Command line arguments
		private static string[] cmdargs;
		private static string autoloadfile;
		private static string autoloadmap;
		private static string autoloadconfig;
		private static string autoloadscriptconfig;
		private static bool autoloadstrictpatches;
		private static DataLocationList autoloadresources;
		private static bool delaymainwindow;
		private static bool nosettings;
		private static bool portablemode; //mxd
		private static bool debugrenderdevice;

		//misc
		private static readonly Random random = new Random(); //mxd

		// Toasts
		private static ToastManager toastmanager;

		// Autosaving
		private static AutoSaver autosaver;

		#endregion

		#region ================== Properties

		public static Assembly ThisAssembly { get { return thisasm; } }
		public static string VersionLabel
		{
			get
			{
				Assembly assembly = typeof(General).Assembly;
				AssemblyInformationalVersionAttribute version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
				return version != null && !string.IsNullOrEmpty(version.InformationalVersion)
					? version.InformationalVersion : "R" + assembly.GetName().Version.Revision;
			}
		}
		public static string AppPath { get { return apppath; } }
		internal static string DefaultSettingsFile { get { return Path.Combine(apppath, DEFAULT_SETTINGS_FILE); } }
		public static string TempPath { get { return temppath; } }
		public static string ConfigsPath { get { return configspath; } }
		internal static string SettingsPath { get { return settingspath; } } //mxd
		internal static string MapRestorePath { get { return restorepath; } } //mxd
		internal static string LogFile { get { return logfile; } } //mxd
		public static string CompilersPath { get { return compilerspath; } }
		internal static string ScriptsPath { get { return scriptspath; } }
		internal static string UserCompilersPath { get { return usercompilerspath; } }
		internal static string UserScriptsPath { get { return userscriptspath; } }
		public static string PluginsPath { get { return pluginspath; } }
		public static string SpritesPath { get { return spritespath; } }
		internal static string TexturesPath { get { return texturespath; } } //mxd
		public static string SnippetsPath { get { return snippetspath; } } //mxd
		public static string DefaultScreenshotsPath { get { return screenshotspath; } } //mxd
		public static ICollection<string> CommandArgs { get { return Array.AsReadOnly(cmdargs); } }
		internal static MainForm MainWindow { get { return mainwindow; } }
		public static IMainForm Interface { get { return mainwindow; } }
		public static ProgramConfiguration Settings { get { return settings; } }
		public static ClipboardHistory ClipboardHistory { get { return clipboardhistory; } }
		public static ColorCollection Colors { get { return colors; } }
		internal static List<ConfigurationInfo> Configs { get { return configs; } }
		internal static List<NodebuilderInfo> Nodebuilders { get { return nodebuilders; } }
		internal static List<CompilerInfo> Compilers { get { return compilers; } }
		internal static Dictionary<string, ScriptConfiguration> ScriptConfigs { get { return scriptconfigs; } }
		internal static Dictionary<string, ScriptConfiguration> CompiledScriptConfigs { get { return compiledscriptconfigs; } } //mxd
		public static MapManager Map { get { return map; } }
		public static ActionManager Actions { get { return actions; } }
		public static HintsManager Hints { get { return hints; } } //mxd
		internal static MacroManager Macros { get { return macros; } }
		internal static PluginManager Plugins { get { return plugins; } }
		public static bool DebugBuild { get { return debugbuild; } }
		public static TypesManager Types { get { return types; } }
		public static string AutoLoadFile { get { return autoloadfile; } }
		public static string AutoLoadMap { get { return autoloadmap; } }
		public static string AutoLoadConfig { get { return autoloadconfig; } }
		public static string AutoLoadScriptConfig { get { return autoloadscriptconfig; } }
		public static bool AutoLoadStrictPatches { get { return autoloadstrictpatches; } }
		public static DataLocationList AutoLoadResources { get { return new DataLocationList(autoloadresources); } }
		public static bool DelayMainWindow { get { return delaymainwindow; } }
		public static bool NoSettings { get { return nosettings; } }
		public static bool DebugRenderDevice { get { return debugrenderdevice; } }
		public static EditingManager Editing { get { return editing; } }
		public static ErrorLogger ErrorLogger { get { return errorlogger; } }
		public static string CommitHash { get { return commithash; } } //mxd
		public static ToastManager ToastManager { get => toastmanager; }
		internal static AutoSaver AutoSaver { get => autosaver; }

		#endregion

		#region ================== Configurations

		/// <summary>
		/// Checks if a given game configuration file exists.
		/// </summary>
		/// <param name="filename">The file name of the game configuration file.</param>
		/// <returns>true if the game configuration exists, false if it doesn't</returns>
		internal static bool ConfigurationInfoExist(string filename) => configs.Any(ci => string.Compare(Path.GetFileNameWithoutExtension(ci.Filename), Path.GetFileNameWithoutExtension(filename), true) == 0);

		// This returns the game configuration info by filename
		internal static ConfigurationInfo GetConfigurationInfo(string filename)
		{
			// Go for all config infos
			foreach(ConfigurationInfo ci in configs)
			{
				// Check if filename matches
				if(string.Compare(Path.GetFileNameWithoutExtension(ci.Filename),
								  Path.GetFileNameWithoutExtension(filename), true) == 0)
				{
					// Return this info
					return ci;
				}
			}

			// None found
			return null;
		}

		// This loads and returns a game configuration
		private static Configuration LoadGameConfiguration(string filename)
		{
			// Make the full filepathname
			string filepathname = Path.Combine(configspath, filename);
			
			// Load configuration
			try
			{
				// Try loading the configuration
				Configuration cfg = new Configuration(filepathname, true);

				// Check for erors
				if(cfg.ErrorResult)
				{
					// Error in configuration
					errorlogger.Add(ErrorType.Error, "Unable to load the game configuration file \"" + filename + "\". " +
													 "Error in file \"" + cfg.ErrorFile + "\" near line " + cfg.ErrorLine + ": " + cfg.ErrorDescription);
					return null;
				}
				// Check if this is a Doom Builder 2 config
				if(cfg.ReadSetting("type", "") != "Doom Builder 2 Game Configuration")
				{
					// Old configuration
					errorlogger.Add(ErrorType.Error, "Unable to load the game configuration file \"" + filename + "\". " +
													 "This configuration is not a Doom Builder 2 game configuration.");
					return null;
				}

				// Return config
				return cfg;
			}
			catch(Exception e)
			{
				// Unable to load configuration
				errorlogger.Add(ErrorType.Error, "Unable to load the game configuration file \"" + filename + "\". " + e.GetType().Name + ": " + e.Message);
				General.WriteLog(e.StackTrace);
				return null;
			}
		}

		// This loads all game configurations
		private static void LoadAllGameConfigurations()
		{
			// Display status
			mainwindow.DisplayStatus(StatusType.Busy, "Loading game configurations...");

			// Make array
			configs = new List<ConfigurationInfo>();

			// Go for all cfg files in the configurations directory
			string[] filenames = Directory.GetFiles(configspath, "*.cfg", SearchOption.TopDirectoryOnly);

			foreach(string filepath in filenames)
			{
				// Check if it can be loaded
				Configuration cfg = LoadGameConfiguration(Path.GetFileName(filepath));
				if(cfg != null)
				{
					string fullfilename = Path.GetFileName(filepath);
					ConfigurationInfo cfginfo = new ConfigurationInfo(cfg, fullfilename);
					
					// Add to lists
					General.WriteLogLine("Registered game configuration \"" + cfginfo.Name + "\" from \"" + fullfilename + "\"");
					configs.Add(cfginfo);
				}
			}

			// Sort the configs
			configs.Sort();
		}

		// This loads all nodebuilder configurations
		private static void LoadAllNodebuilderConfigurations()
		{
			// Display status
			mainwindow.DisplayStatus(StatusType.Busy, "Loading nodebuilder configurations...");

			// Make array
			nodebuilders = new List<NodebuilderInfo>();

			// Go for all cfg files in the compilers directory
			string[] filenames = Directory.GetFiles(compilerspath, "*.cfg", SearchOption.AllDirectories);
			foreach(string filepath in filenames)
			{
				try
				{
					// Try loading the configuration
					Configuration cfg = new Configuration(filepath, true);

					// Check for erors
					if(cfg.ErrorResult)
					{
						// Error in configuration
						errorlogger.Add(ErrorType.Error, "Unable to load the compiler configuration file \"" + Path.GetFileName(filepath) + "\". " +
														 "Error in file \"" + cfg.ErrorFile + "\" near line " + cfg.ErrorLine + ": " + cfg.ErrorDescription);
					}
					else
					{
						// Get structures
						IDictionary builderslist = cfg.ReadSetting("nodebuilders", new Hashtable());
						foreach(DictionaryEntry de in builderslist)
						{
							// Check if this is a structure
							if(de.Value is IDictionary)
							{
								try
								{
									// Make nodebuilder info
									nodebuilders.Add(new NodebuilderInfo(Path.GetFileName(filepath), de.Key.ToString(), cfg));
								}
								catch(Exception e)
								{
									// Unable to load configuration
									errorlogger.Add(ErrorType.Error, "Unable to load the nodebuilder configuration \"" + de.Key + "\" from \"" + Path.GetFileName(filepath) + "\". Error: " + e.Message);
								}
							}
						}
					}
				}
				catch(Exception)
				{
					// Unable to load configuration
					errorlogger.Add(ErrorType.Error, "Unable to load the compiler configuration file \"" + Path.GetFileName(filepath) + "\".");
				}
			}

			// Sort the list
			nodebuilders.Sort();
		}

		// This loads all script configurations
		private static void LoadAllScriptConfigurations()
		{
			// Display status
			mainwindow.DisplayStatus(StatusType.Busy, "Loading script configurations...");
			
			// Make collection
			scriptconfigs = new Dictionary<string, ScriptConfiguration>(StringComparer.Ordinal);
			compiledscriptconfigs = new Dictionary<string, ScriptConfiguration>(StringComparer.Ordinal); //mxd
			
			// Go for all cfg files in the scripts directory, then the user-added ones
			foreach(string filepath in Directory.GetFiles(scriptspath, "*.cfg", SearchOption.TopDirectoryOnly))
				LoadScriptConfigFile(filepath, false);
			if(Directory.Exists(userscriptspath))
				foreach(string filepath in Directory.GetFiles(userscriptspath, "*.cfg", SearchOption.TopDirectoryOnly))
					LoadScriptConfigFile(filepath, true);
		}

		// This loads one script configuration file and registers it under its lowercased file name
		private static void LoadScriptConfigFile(string filepath, bool user)
		{
			string key = Path.GetFileName(filepath).ToLowerInvariant();
			try
			{
				if(user && scriptconfigs.ContainsKey(key))
				{
					errorlogger.Add(ErrorType.Error, "User script configuration \"" + Path.GetFileName(filepath) + "\" is skipped: a script configuration with that name is already loaded.");
					return;
				}

				ScriptConfiguration scfg = MakeScriptConfiguration(filepath, user);
				if(scfg != null) RegisterScriptConfig(key, scfg);
			}
			catch(Exception e)
			{
				// Unable to load configuration
				errorlogger.Add(ErrorType.Error, "Unable to load the script configuration file \"" + Path.GetFileName(filepath) + "\". Error: " + e.Message);
				General.WriteLogLine(e.StackTrace);
			}
		}

		// Parses a script configuration file; a user one is overlaid on its bundled base. Logs and returns null on failure.
		internal static ScriptConfiguration MakeScriptConfiguration(string filepath, bool user)
		{
			try
			{
				// Try loading the configuration
				Configuration cfg = new Configuration(filepath, true);

				// Check for erors
				if(cfg.ErrorResult)
				{
					// Error in configuration
					errorlogger.Add(ErrorType.Error, "Unable to load the script configuration file \"" + Path.GetFileName(filepath) + "\". " +
													"Error in file \"" + cfg.ErrorFile + "\" near line " + cfg.ErrorLine + ": " + cfg.ErrorDescription);
					return null;
				}

				if(user) cfg = UserCompilers.ResolveBasedOn(cfg, scriptspath);

				// Make script configuration
				return new ScriptConfiguration(cfg);
			}
			catch(Exception e)
			{
				// Unable to load configuration
				errorlogger.Add(ErrorType.Error, "Unable to load the script configuration \"" + Path.GetFileName(filepath) + "\". Error: " + e.Message);
				return null;
			}
		}

		internal static void RegisterScriptConfig(string key, ScriptConfiguration scfg)
		{
			scriptconfigs.Add(key, scfg);

			//mxd. Store acc compilers in a separate dictionary
			if(scfg.ScriptType == ScriptType.ACS)
				compiledscriptconfigs.Add(key, scfg);
		}

		internal static void UnregisterScriptConfig(string key)
		{
			scriptconfigs.Remove(key);
			compiledscriptconfigs.Remove(key);
		}

		// Swaps the entry in place under the same key; a replacement that isn't ACS leaves the compiled list
		internal static void ReplaceScriptConfig(string key, ScriptConfiguration scfg)
		{
			scriptconfigs[key] = scfg;
			if(scfg.ScriptType == ScriptType.ACS) compiledscriptconfigs[key] = scfg;
			else compiledscriptconfigs.Remove(key);
		}

		// This loads all compiler configurations
		private static void LoadAllCompilerConfigurations()
		{
			Dictionary<string, CompilerInfo> addedcompilers = new Dictionary<string, CompilerInfo>(StringComparer.Ordinal);

			// Display status
			mainwindow.DisplayStatus(StatusType.Busy, "Loading compiler configurations...");

			// Make array
			compilers = new List<CompilerInfo>();

			// Go for all cfg files in the compilers directory, then the user-added ones
			foreach(string filepath in Directory.GetFiles(compilerspath, "*.cfg", SearchOption.AllDirectories))
				LoadCompilerFile(filepath, addedcompilers, false);
			if(Directory.Exists(usercompilerspath))
				foreach(string filepath in Directory.GetFiles(usercompilerspath, "*.cfg", SearchOption.TopDirectoryOnly))
					LoadCompilerFile(filepath, addedcompilers, true);
		}

		// This loads every compiler in one file into compilers; the first definition of a name wins
		private static void LoadCompilerFile(string filepath, Dictionary<string, CompilerInfo> added, bool user)
		{
			foreach(CompilerInfo info in MakeCompilerInfos(filepath, user ? added : null))
			{
				if(!added.ContainsKey(info.Name))
				{
					compilers.Add(info);
					added.Add(info.Name, info);
				}
				else
				{
					errorlogger.Add(ErrorType.Error, "Compiler \"" + info.Name + "\" is defined more than once. The first definition in " + added[info.Name].FileName + " will be used.");
				}
			}
		}

		// Parses every compiler in a file; a non-null loaded lookup makes them user compilers. Logs and returns none on failure.
		internal static List<CompilerInfo> MakeCompilerInfos(string filepath, IDictionary<string, CompilerInfo> loaded)
		{
			List<CompilerInfo> result = new List<CompilerInfo>();
			try
			{
				// Try loading the configuration
				Configuration cfg = new Configuration(filepath, true);

				// Check for erors
				if(cfg.ErrorResult)
				{
					// Error in configuration
					errorlogger.Add(ErrorType.Error, "Unable to load the compiler configuration file \"" + Path.GetFileName(filepath) + "\". " +
													 "Error in file \"" + cfg.ErrorFile + "\" near line " + cfg.ErrorLine + ": " + cfg.ErrorDescription);
					return result;
				}

				// Get structures
				IDictionary compilerslist = cfg.ReadSetting("compilers", new Hashtable());
				foreach(DictionaryEntry de in compilerslist)
				{
					// Check if this is a structure
					if(de.Value is IDictionary)
						result.Add(new CompilerInfo(Path.GetFileName(filepath), de.Key.ToString(), Path.GetDirectoryName(filepath), cfg, loaded));
				}
			}
			catch(Exception e)
			{
				// Unable to load configuration
				errorlogger.Add(ErrorType.Error, "Unable to load the compiler configuration file \"" + Path.GetFileName(filepath) + "\". " + e.GetType().Name + ": " + e.Message);
				General.WriteLogLine(e.StackTrace);
			}
			return result;
		}

		internal static void RegisterCompiler(CompilerInfo info) { compilers.Add(info); }
		internal static void UnregisterCompiler(CompilerInfo info) { compilers.Remove(info); }

		// Swaps the entry at the same list index
		internal static void ReplaceCompiler(CompilerInfo old, CompilerInfo info)
		{
			int index = compilers.IndexOf(old);
			if(index < 0) compilers.Add(info);
			else compilers[index] = info;
		}
		
		// This returns a nodebuilder by name
		internal static NodebuilderInfo GetNodebuilderByName(string name)
		{
			// Go for all nodebuilders
			foreach(NodebuilderInfo n in nodebuilders)
			{
				// Name matches?
				if(n.Name == name) return n;
			}

			// Cannot find that nodebuilder
			return null;
		}

		// Writes every live setting into the tree and saves it
		internal static void FlushSettings()
		{
			if(colors != null) colors.SaveColors(settings.Config);
			actions.SaveSettings();
			SaveGameSettings();
			SaveSettings();
		}

		/// <summary>
		/// Saves the program's configuration
		/// </summary>
		internal static void SaveSettings()
		{
			// Save settings configuration
			if (!General.NoSettings)
				General.Settings.Save(Path.Combine(settingspath, SETTINGS_FILE));
		}

		/// <summary>
		/// Saves the game configuration settings, like engine, resources etc.
		/// </summary>
		internal static void SaveGameSettings()
		{
			// Save game configuration settings
			if (configs != null) foreach (ConfigurationInfo ci in configs) ci.SaveSettings();
		}
		
		#endregion

		#region ================== Startup

		// Main program entry
		[STAThread]
		internal static void Main(string[] args)
		{
			InteractionLog.MarkMainEntry();

			// Determine states
			#if DEBUG
				debugbuild = true;
			#else
				debugbuild = false;
				//mxd. Custom exception dialog.
				CrashHandler.Install();
			#endif

#if MONO_WINFORMS
			ApplyMonoFontConfigFix();
#endif

			// Enable OS visual styles
			Application.EnableVisualStyles();
			Application.SetCompatibleTextRenderingDefault(false); //mxd
#if MONO_WINFORMS
			Application.AddMessageFilter(new MonoWheelRouter());
			MonoHwndSweep.Install();
#endif
			//Application.DoEvents();		// This must be here to work around a .NET bug

			//mxd. Set CultureInfo
			Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;

			// biwa. If the default culture for threads is not set it'll screw with the culture
			// in the FileSystemWatcher thread, which can result in incorrect string outputs
			// See: https://github.com/jewalky/UltimateDoomBuilder/issues/858
			CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

			// Set current thread name
			Thread.CurrentThread.Name = "Main Application";

			// Application is running
			//appmutex = new Mutex(false, "gzdoombuilder"); //"doombuilder2"
			
			// Get a reference to this assembly
			thisasm = Assembly.GetExecutingAssembly();
			
			// Find application path
			apppath = Path.GetDirectoryName(Application.ExecutablePath); //mxd. What was the point of using Uri here (other than to prevent lauching from a shared folder)?

			// Parse command-line arguments
			ParseCommandLineArgs(args);

			// Setup directories
			temppath = Path.GetTempPath();
			settingspath = (portablemode ? apppath : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), SETTINGS_DIR)); //mxd
			restorepath = Path.Combine(settingspath, MAP_RESTORE_DIR);
			configspath = Path.Combine(apppath, GAME_CONFIGS_DIR);
			compilerspath = Path.Combine(apppath, COMPILERS_DIR);
			pluginspath = Path.Combine(apppath, PLUGINS_DIR);
			scriptspath = Path.Combine(apppath, SCRIPTS_DIR);
			usercompilerspath = Path.Combine(settingspath, USER_COMPILERS_DIR);
			userscriptspath = Path.Combine(settingspath, USER_SCRIPTS_DIR);
			snippetspath = Path.Combine(apppath, SNIPPETS_DIR); //mxd
			screenshotspath = Path.Combine(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("APPDIR")) ? apppath : settingspath,
				SCREENSHOTS_DIR).Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
			spritespath = Path.Combine(apppath, SPRITES_DIR);
			texturespath = Path.Combine(apppath, TEXTURES_DIR); //mxd
			logfile = Path.Combine(settingspath, LOG_FILE);
			
			// Make program settings directory if missing
			if(!portablemode && !Directory.Exists(settingspath)) Directory.CreateDirectory(settingspath);

			//mxd. Get git commit hash
			var hashes = (AssemblyHashAttribute[])thisasm.GetCustomAttributes(typeof(AssemblyHashAttribute), false);
			if(hashes.Length == 1)
			{
				commithash = hashes[0].CommitHash;
			}
			else
			{
				WriteLogLine("Unable to determine commit hash. Missing AssemblyHashAttribute?");
				commithash = "0000000";
			}
			
			// Keep the previous log as .1 and start logging
			RotateLogFile(logfile);
            string platform = Environment.Is64BitProcess ? "x64" : "x86";
			General.WriteLogLine("Ultimate Doom Builder " + VersionLabel + " (" + platform + ", " + commithash + ") startup"); //mxd
			General.WriteLogLine("Application path:        \"" + apppath + "\"");
			General.WriteLogLine("Temporary path:          \"" + temppath + "\"");
			General.WriteLogLine("Local settings path:     \"" + settingspath + "\"");
			General.WriteLogLine("Command-line arguments:  \"" + string.Join(" ", args) + "\""); //mxd

			// Load configuration
			General.WriteLogLine("Loading program configuration...");
			settings = new ProgramConfiguration();
			string defaultsettingsfile = Path.Combine(apppath, DEFAULT_SETTINGS_FILE);
			string usersettingsfile = nosettings ? defaultsettingsfile : Path.Combine(settingspath, SETTINGS_FILE);
			string legacysettingsfile = nosettings ? String.Empty : Path.Combine(settingspath, LEGACY_SETTINGS_FILE);

			if(settings.Load(usersettingsfile, defaultsettingsfile, legacysettingsfile, true))
			{
				clipboardhistory = new ClipboardHistory(settings.ClipboardHistorySize);
				InteractionLog.Start(settings.ReadSetting(InteractionLog.SETTING, false));

				// Create error logger
				errorlogger = new ErrorLogger();

				// Before any form exists, so every form and plugin form picks up the theme
				UITheme.Apply(settings.UITheme);
				
				// Create action manager
				actions = new ActionManager();
				
				// Bind static methods to actions
				General.Actions.BindMethods(typeof(General));

				//mxd. Create hints manager
				hints = new HintsManager();

				// Macros bind their actions and listen to every invocation
				macros = new MacroManager();

				// Initialize static classes
				MapSet.Initialize();

				// Create main window
				General.WriteLogLine("Loading main interface window...");
				mainwindow = new MainForm();
				mainwindow.SetupInterface();
				mainwindow.UpdateInterface();
				mainwindow.UpdateThingsFilters();

				if(!delaymainwindow)
				{
					// Show main window
					General.WriteLogLine("Showing main interface window...");
					mainwindow.Show();
					mainwindow.Update();
				}

				// Create the toast manager after the main windows, but before plugins are loaded,
				// since the plugins can register toasts. Also register toasts for the core
				toastmanager = new ToastManager(mainwindow.Display);
				RegisterToasts();
				
				// Load plugin manager
				General.WriteLogLine("Loading plugins...");
				plugins = new PluginManager();
				plugins.LoadAllPlugins();

				// Register toasts from actions. This has to be done after all plugins are loaded
				toastmanager.RegisterActions();
				toastmanager.LoadSettings(settings.Config);
				
				// Load game configurations
				General.WriteLogLine("Loading game configurations...");
				LoadAllGameConfigurations();

				// Create editing modes
				General.WriteLogLine("Creating editing modes manager...");
				editing = new EditingManager();
				
				// Now that all settings have been combined (core & plugins) apply the defaults
				General.WriteLogLine("Applying configuration settings...");
				actions.ApplyDefaultShortcutKeys();
				mainwindow.ApplyShortcutKeys();
				foreach(ConfigurationInfo info in configs) info.ApplyDefaults(null);
				
				// Load compiler configurations
				General.WriteLogLine("Loading compiler configurations...");
				LoadAllCompilerConfigurations();

				// Load nodebuilder configurations
				General.WriteLogLine("Loading nodebuilder configurations...");
				LoadAllNodebuilderConfigurations();
				
				// Load script configurations
				General.WriteLogLine("Loading script configurations...");
				LoadAllScriptConfigurations();
				
				// Load color settings
				General.WriteLogLine("Loading color settings...");
				colors = new ColorCollection(settings.Config);
				
				// Create types manager
				General.WriteLogLine("Creating types manager...");
				types = new TypesManager();
				
				// Prepare autosaving. Must come before the delayed auto map load below:
				// MapManager.InitializeOpenMap calls General.AutoSaver.InitializeTimer().
				autosaver = new AutoSaver();

				// Do auto map loading when window is delayed
				if(delaymainwindow) mainwindow.PerformAutoMapLoading();
				
				// All done
				General.WriteLogLine("Startup done");
				DisplayReadyAfterLoad();
				ShowSettingsImportResult(settings.ImportResult);
				
				// Show any errors if preferred
				if(errorlogger.IsErrorAdded)
				{
					mainwindow.DisplayStatus(StatusType.Warning, "There were errors during program startup!");
					if(!delaymainwindow && General.Settings.ShowErrorsWindow) mainwindow.ShowErrors();
				}

				//mxd. Check enabled game configuration
				bool noneenabled = true;
				for(int i = 0; i < configs.Count; i++) 
				{
					if(configs[i].Enabled) 
					{
						noneenabled = false;
						break;
					}
				}

				if(noneenabled) 
				{
					if(MessageBox.Show("No game configurations are currently enabled.\nPlease enable at least one game configuration", "Warning", MessageBoxButtons.OK) == DialogResult.OK) 
						mainwindow.ShowConfiguration();
				}

				//mxd. Check backup files
				if(Directory.Exists(restorepath))
				{
					foreach(string backup in Directory.GetFiles(restorepath, "*.restore*"))
					{
						// Remove if created more than a month ago
						if((DateTime.Now - File.GetLastWriteTime(backup)).TotalDays > 30)
						{
							File.Delete(backup);
							WriteLogLine("Removed \"" + backup + "\" map backup.");
						}
					}
				}

				//mxd. Check for updates?
#if !NO_UPDATER
				if(General.Settings.CheckForUpdates) UpdateChecker.PerformCheck(false);
#else
				if(General.Settings.CheckForUpdates && ForkUpdateChecker.IsForkBuild) ForkUpdateChecker.PerformCheck(false);
#endif

				if(InteractionLog.Enabled)
				{
					InteractionLog.Write("startup", "ms", InteractionLog.Ms(InteractionLog.Now));
					InteractionLog.StartHeartbeat();
				}

				// Run application from the main window
				Application.Run(mainwindow);
			}
			else
			{
				// Terminate
				Terminate(false);
			}
		}

		private static void RegisterToasts()
		{
			toastmanager.RegisterToast("resourcewarningsanderrors", "Resource warnings and errors", "When there are errors or warning while (re)loading the resources");
			toastmanager.RegisterToast("autosave", "Autosave", "Notifications related to autosaving");
			toastmanager.RegisterToast("settingsimport", "Settings import", "When imported settings were applied at startup");
		}

		private static void ShowSettingsImportResult(SettingsImportResult result)
		{
			if(result.State == SettingsImportState.Applied)
			{
				toastmanager.ShowToast("settingsimport", ToastType.INFO, "Settings imported",
					result.UnitCount + " entries applied, old settings backed up.",
					"Imported settings were applied.");
			}
			else if(result.State == SettingsImportState.Failed)
			{
				ShowWarningMessage(result.Message, MessageBoxButtons.OK);
			}
		}

		// This parses the command line arguments
		private static void ParseCommandLineArgs(string[] args)
		{
			autoloadresources = new DataLocationList();
			
			// Keep a copy
			cmdargs = args;
			
			// Make a queue so we can parse the values from left to right
			Queue<string> argslist = new Queue<string>(args);
			
			// Parse list
			while(argslist.Count > 0)
			{
				// Get next arg
				string curarg = argslist.Dequeue();
				
				// Delay window?
				if(string.Compare(curarg, "-DELAYWINDOW", true) == 0)
				{
					// Delay showing the main window
					delaymainwindow = true;
				}
				// No settings?
				else if(string.Compare(curarg, "-NOSETTINGS", true) == 0)
				{
					// Don't load or save program settings
					nosettings = true;
				}
				// Map name info?
				else if(string.Compare(curarg, "-MAP", true) == 0)
				{
					// Store next arg as map name information
					autoloadmap = argslist.Dequeue()?.ToUpperInvariant();
				}
				// Config name info?
				else if((string.Compare(curarg, "-CFG", true) == 0) ||
						(string.Compare(curarg, "-CONFIG", true) == 0))
				{
					// Store next arg as config filename information
					autoloadconfig = argslist.Dequeue();
				}
				// Script config? (picks the compiler configuration to use)
				else if (string.Compare(curarg, "-SCRIPTCONFIG", true) == 0)
				{
					// Store next arg as the script configuration name, being the configuration's file name.
					autoloadscriptconfig = argslist.Dequeue().ToLowerInvariant();
				}
				// Strict patches rules?
				else if(string.Compare(curarg, "-STRICTPATCHES", true) == 0)
				{
					autoloadstrictpatches = true;
				}
				//mxd. Portable mode?
				else if(string.Compare(curarg, "-PORTABLE", true) == 0)
				{
					// Can we write stuff to apppath?
					try
					{
						WindowsIdentity identity = WindowsIdentity.GetCurrent();
						if(identity != null)
						{
							WindowsPrincipal principal = new WindowsPrincipal(identity);
							DirectorySecurity security = Directory.GetAccessControl(apppath);
							AuthorizationRuleCollection authrules = security.GetAccessRules(true, true, typeof(SecurityIdentifier));

							foreach(FileSystemAccessRule accessrule in authrules)
							{
								SecurityIdentifier id = accessrule.IdentityReference as SecurityIdentifier;
								if(id == null || !principal.IsInRole(id)) continue;
								if((FileSystemRights.WriteData & accessrule.FileSystemRights) != FileSystemRights.WriteData) continue;
								
								if(accessrule.AccessControlType == AccessControlType.Allow) 
								{
									portablemode = true;
								} 
								else if(accessrule.AccessControlType == AccessControlType.Deny) 
								{
									//Deny usually overrides any Allow
									portablemode = false;
									break;
								}
							}
						}
					} 
					catch(Exception) { }

					// Warn the user?
					if(!portablemode) ShowWarningMessage("Failed to enable portable mode.\nMake sure you have write premission for \"" + apppath + "\" directory.", MessageBoxButtons.OK);
				}
				// Resource?
				else if(string.Compare(curarg, "-RESOURCE", true) == 0)
				{
					DataLocation dl = new DataLocation();

					// Parse resource type
					string resourcetype = argslist.Dequeue();
					if(string.Compare(resourcetype, "WAD", true) == 0)
						dl.type = DataLocation.RESOURCE_WAD;
					else if(string.Compare(resourcetype, "DIR", true) == 0)
						dl.type = DataLocation.RESOURCE_DIRECTORY;
					else if(string.Compare(resourcetype, "PK3", true) == 0)
						dl.type = DataLocation.RESOURCE_PK3;
					else
					{
						General.WriteLogLine("Unexpected resource type \"" + resourcetype + "\" in program parameters. Expected \"wad\", \"dir\" or \"pk3\".");
						break;
					}

					// We continue parsing args until an existing filename is found
					// all other arguments must be one of the optional keywords.
					while(string.IsNullOrEmpty(dl.location))
					{
						curarg = argslist.Dequeue();

						if((string.Compare(curarg, "ROOTTEXTURES", true) == 0) &&
						   (dl.type == DataLocation.RESOURCE_DIRECTORY))
						{
							// Load images in the root directory of the resource as textures
							dl.option1 = true;
						}
						else if((string.Compare(curarg, "ROOTFLATS", true) == 0) &&
								(dl.type == DataLocation.RESOURCE_DIRECTORY))
						{
							// Load images in the root directory of the resource as flats
							dl.option2 = true;
						}
						else if((string.Compare(curarg, "STRICTPATCHES", true) == 0) &&
								(dl.type == DataLocation.RESOURCE_WAD))
						{
							// Use strict rules for patches
							dl.option1 = true;
						}
						else if(string.Compare(curarg, "NOTEST", true) == 0)
						{
							// Exclude this resource from testing parameters
							dl.notfortesting = true;
						}
						else
						{
							// This must be an existing file, or it is an invalid argument
							if(dl.type == DataLocation.RESOURCE_DIRECTORY)
							{
								if(Directory.Exists(curarg))
									dl.location = curarg;
							}
							else
							{
								if(File.Exists(curarg))
									dl.location = curarg;
							}
							
							if(string.IsNullOrEmpty(dl.location))
							{
								General.WriteLogLine("Unexpected argument \"" + curarg + "\" in program parameters. Expected a valid resource option or a resource filename.");
								break;
							}
						}
					}

					// Add resource to list
					if(!string.IsNullOrEmpty(dl.location))
						autoloadresources.Add(dl);
				}
				else if (string.Compare(curarg, "-DEBUGRENDERDEVICE", true) == 0)
				{
					debugrenderdevice = true;
				}
				// Every other arg
				else
				{
					// No command to load file yet?
					if(autoloadfile == null)
					{
						// Check if this is a file we can load
						if(File.Exists(curarg))
						{
							// Load this file!
							autoloadfile = curarg.Trim();
						}
						else
						{
							// Note in the log that we cannot find this file
							General.WriteLogLine("Cannot find the specified file \"" + curarg + "\"");
						}
					}
				}
			}
		}
		
		// This cancels automatic map loading
		internal static void CancelAutoMapLoad()
		{
			autoloadfile = null;
		}
		
#endregion
		
#region ================== Terminate

		// This is for plugins to use
		public static void Exit(bool properexit)
		{
			// Plugin wants to exit nicely?
			if(properexit)
			{
				// Close dialog forms first
				while((Form.ActiveForm != mainwindow) && (Form.ActiveForm != null))
					Form.ActiveForm.Close();

				// Close main window
				mainwindow.Close();
			}
			else
			{
				// Terminate, no questions asked
				Terminate(true);
			}
		}
		
		// This terminates the program
		internal static void Terminate(bool properexit)
		{
			// Terminate properly?
			if(properexit)
			{
				General.WriteLogLine("Termination requested");
				
				// Unbind static methods from actions
				General.Actions.UnbindMethods(typeof(General));
				
				// Save colors, action controls, game settings and program configuration
				FlushSettings();
				
				// Clean up
				if(map != null) { map.Dispose(); map = null; }
				if(macros != null) { macros.Dispose(); macros = null; }
				if(editing != null) { editing.Dispose(); editing = null; }
				if(plugins != null) { plugins.Dispose(); plugins = null; }
				if(clipboardhistory != null) { clipboardhistory.Clear(); clipboardhistory = null; }
				if(mainwindow != null) { mainwindow.Dispose(); mainwindow = null; }
				if(actions != null) { actions.Dispose(); actions = null; }
				if(types != null) { types.Dispose(); types = null; }

				// Application ends here and now
				General.WriteLogLine("Termination done");
				InteractionLog.Stop();
				Application.Exit();
			}
			else
			{
				// Just end now
				General.WriteLogLine("Immediate program termination");
				InteractionLog.Stop();
				Application.Exit();
			}

			HelpServer.Stop();

			// Die.
			Process.GetCurrentProcess().Kill();
		}
		
#endregion
		
#region ================== Management
		
		[BeginAction("interactionlogmark")]
		internal static void InteractionLogMark() { InteractionLog.Mark(); }

		[BeginAction("interactionlogtoggle")]
		internal static void InteractionLogToggle()
		{
			bool want = !InteractionLog.Enabled;
			InteractionLog.SetEnabled(want, true);
			if(InteractionLog.Enabled) Interface.DisplayStatus(StatusType.Info, "Perf trace on: " + Path.Combine(SettingsPath, InteractionLog.FILE_NAME));
			else if(want) Interface.DisplayStatus(StatusType.Warning, "Perf trace could not start (log file in use by another instance, or not writable)");
			else Interface.DisplayStatus(StatusType.Info, "Perf trace off");
		}

		// This creates a new map
		[BeginAction("newmap")]
		internal static void NewMap()
		{
			MapOptions newoptions = new MapOptions();

			// Cancel volatile mode, if any
			editing.DisengageVolatileMode();
			
			// Ask the user to save changes (if any)
			if(AskSaveMap())
			{
				// Open map options dialog
				using(MapOptionsForm optionswindow = new MapOptionsForm(newoptions, true))
				{
					if(optionswindow.ShowDialog(mainwindow) == DialogResult.OK)
					{
						// Display status
						mainwindow.DisplayStatus(StatusType.Busy, "Creating new map...");
						Cursor.Current = Cursors.WaitCursor;
					
						// Clear the display
						mainwindow.ClearDisplay();
						mainwindow.RemoveHintsDocker(); //mxd

						// Trash the current map, if any
						if(map != null) map.Dispose();
					
						// Let the plugins know
						plugins.OnMapNewBegin();

						// Clear old errors (mxd)
						errorlogger.Clear();
					
						// Create map manager with given options
						map = new MapManager();
						if(map.InitializeNewMap(newoptions))
						{
							settings.FindDefaultDrawSettings(); //mxd

							// Let the plugins know
							plugins.OnMapNewEnd();

							// All done
							mainwindow.SetupInterface();
							mainwindow.RedrawDisplay();
							mainwindow.UpdateThingsFilters();
							mainwindow.UpdateLinedefColorPresets(); //mxd
							mainwindow.UpdateInterface();
							mainwindow.AddHintsDocker(); //mxd
							mainwindow.UpdateGZDoomPanel(); //mxd
							mainwindow.HideInfo(); //mxd
						}
						else
						{
							// Unable to create map manager
							map.Dispose();
							map = null;

							// Show splash logo on display
							mainwindow.ShowSplashDisplay();
						}

						if(errorlogger.IsErrorAdded)
						{
							// Show any errors if preferred
							mainwindow.DisplayStatus(StatusType.Warning, "There were errors during loading!");
							if(!delaymainwindow && settings.ShowErrorsWindow) mainwindow.ShowErrors();
						}
						else
							mainwindow.DisplayReady();

						//mxd. Also reset the clock...
						MainWindow.ResetClock();

						Cursor.Current = Cursors.Default;
					}
				}
			}
		}

		// This closes the current map
		[BeginAction("closemap")]
		internal static void ActionCloseMap() { CloseMap(); }
		internal static bool CloseMap()
		{
			// Cancel volatile mode, if any
			editing.DisengageVolatileMode();

			// Ask the user to save changes (if any)
			if(AskSaveMap())
			{
				// Display status
				mainwindow.DisplayStatus(StatusType.Busy, "Closing map...");
				WriteLogLine("Unloading map...");
				Cursor.Current = Cursors.WaitCursor;
				
				// Gadget textures go while their GL context is still there
				mainwindow.VisualGadgets.HideAll();

				// Trash the current map
				if(map != null) map.Dispose();
				map = null;
				
				// Clear errors
				errorlogger.Clear();

				//mxd. Clear Console
#if DEBUG
				DebugConsole.Clear();
#endif
				
				// Show splash logo on display
				mainwindow.ShowSplashDisplay();
				
				// Done
				Cursor.Current = Cursors.Default;
				editing.UpdateCurrentEditModes();
				mainwindow.SetupInterface();
				mainwindow.RedrawDisplay();
				mainwindow.HideInfo();
				mainwindow.UpdateThingsFilters();
				//mxd
				mainwindow.UpdateLinedefColorPresets();
				mainwindow.RemoveHintsDocker();
				mainwindow.UpdateGZDoomPanel();
				mainwindow.UpdateInterface();
				mainwindow.DisplayReady();
				WriteLogLine("Map unload done");
				return true;
			}
			else
			{
				// User cancelled
				return false;
			}
		}

		// File dialog patterns for an extension; non-Windows matching is case-sensitive, so every letter case is listed
		internal static string FilterPatterns(string extension)
		{
#if NO_WIN32
			List<string> patterns = new List<string> { "*." };
			foreach(char c in extension.ToLowerInvariant())
			{
				List<string> next = new List<string>();
				foreach(string p in patterns)
				{
					next.Add(p + c);
					if(char.ToUpperInvariant(c) != c) next.Add(p + char.ToUpperInvariant(c));
				}
				patterns = next;
			}
			return string.Join(";", patterns);
#else
			return "*." + extension;
#endif
		}

		// A PK3/ZIP to pick a map from. A .pk3/.zip that is not a zip still routes here, so the user gets the archive error.
		internal static bool IsArchiveFile(string path)
		{
			string ext = Path.GetExtension(path).ToLowerInvariant();
			return ext == ".pk3" || ext == ".zip" || ZipDirectory.IsZip(path);
		}

		// This loads a map from file
		[BeginAction("openmap")]
		internal static void OpenMap()
		{
			// Cancel volatile mode, if any
			editing.DisengageVolatileMode();

			// Open map file dialog
			OpenFileDialog openfile = new OpenFileDialog();
			openfile.Title = "Open Map";
			string wads = FilterPatterns("wad"), archives = FilterPatterns("pk3") + ";" + FilterPatterns("zip");
			openfile.Filter = "All supported (*.wad;*.pk3;*.zip)|" + wads + ";" + archives + "|Doom WAD Files (*.wad)|" + wads + "|PK3/ZIP Archives (*.pk3;*.zip)|" + archives;

			if (!string.IsNullOrEmpty(settings.LastUsedMapFolder) && Directory.Exists(settings.LastUsedMapFolder)) //mxd
			{
				openfile.RestoreDirectory = true;
				openfile.InitialDirectory = settings.LastUsedMapFolder;
			} 
			openfile.AddExtension = false;
			openfile.CheckFileExists = true;
			openfile.Multiselect = false;
			openfile.ValidateNames = true;
			if(NativeFileDialogs.Show(openfile, mainwindow) == DialogResult.OK)
			{
				// Update main window
				mainwindow.Update();

				// Open map file
				OpenMapFile(openfile.FileName, null);
			}

			openfile.Dispose();
		}

		//mxd. This loads a different map from same wad file without reloading resources
		[BeginAction("openmapincurrentwad")]
		internal static void OpenMapInCurrentWad() 
		{
			if(map == null || string.IsNullOrEmpty(map.FilePathName) || !File.Exists(map.FilePathName))
			{
				Interface.DisplayStatus(StatusType.Warning, "Unable to open map from current WAD!");
				return;
			}

			// Cancel volatile mode, if any
			Editing.DisengageVolatileMode();

			// Ask the user to save changes (if any)
			if(!AskSaveMap()) return;

			// Open map options dialog
			using(ChangeMapForm changemapwindow = new ChangeMapForm(map.FilePathName, map.Options))
			{
				if(changemapwindow.ShowDialog(mainwindow) != DialogResult.OK) return;

				// Display status
				mainwindow.DisplayStatus(StatusType.Busy, "Switching to map \"" + changemapwindow.Options.CurrentName + "\"...");
				WriteLogLine("Switching to map \"" + changemapwindow.Options.CurrentName + "\"...");
			
				Cursor.Current = Cursors.WaitCursor;

				// Let the plugins know
				plugins.OnMapCloseBegin();
				macros.OnMapClosing();

				// Clear the display
				mainwindow.ClearDisplay();
				mainwindow.RemoveHintsDocker(); //mxd

				//mxd. Close the script editor; the map data stays, so material previews revert
				map.CloseScriptEditor(false, true);

				// Let the plugins know
				plugins.OnMapCloseEnd();
				plugins.OnMapOpenBegin();

				// Clear old errors
				ErrorLogger.Clear();

				if(!map.InitializeSwitchMap(changemapwindow.Options)) return;

				// Clear undo history
				map.UndoRedo.ClearAllUndos();
				map.UndoRedo.ClearAllRedosAndBranch();

				settings.FindDefaultDrawSettings(); //mxd

				// Let the plugins know
				plugins.OnMapOpenEnd();

				// All done
				mainwindow.SetupInterface();
				mainwindow.RedrawDisplay();
				mainwindow.UpdateThingsFilters();
				mainwindow.UpdateLinedefColorPresets(); //mxd
				mainwindow.UpdateInterface();
				mainwindow.HideInfo();
				mainwindow.AddHintsDocker(); //mxd
				mainwindow.UpdateGZDoomPanel(); //mxd

				if(errorlogger.IsErrorAdded)
				{
					// Show any errors if preferred
					mainwindow.DisplayStatus(StatusType.Warning, "There were errors during loading!");
					if(!delaymainwindow && Settings.ShowErrorsWindow)
						mainwindow.ShowErrors();
				} 
				else 
				{
					DisplayReadyAfterLoad();
				}

				Cursor.Current = Cursors.Default;
			}
		}

		// This opens the specified file
		internal static void OpenMapFile(string filename, MapOptions options)
		{
			// Cancel volatile mode, if any
			editing.DisengageVolatileMode();
			
			// Ask the user to save changes (if any)
			if(AskSaveMap())
			{
				if(IsArchiveFile(filename))
				{
					OpenArchiveMapFile(filename, options);
					return;
				}

				// Open map options dialog
				using(OpenMapOptionsForm openmapwindow = (options != null ? new OpenMapOptionsForm(filename, options) : new OpenMapOptionsForm(filename)))
				{

					if(openmapwindow.ShowDialog(mainwindow) == DialogResult.OK)
						OpenMapFileWithOptions(filename, openmapwindow.Options);
				}
			}
		}

		// Lists the maps of every WAD in a PK3/ZIP and opens the chosen one. options, when given, preselects a map.
		private static void OpenArchiveMapFile(string filename, MapOptions options)
		{
			ArchiveMapScan scan;
			Cursor.Current = Cursors.WaitCursor;
			try
			{
				scan = ArchiveMapScan.Open(filename, temppath);
			}
			catch(Exception e) when(e is InvalidDataException || e is IOException || e is UnauthorizedAccessException)
			{
				Cursor.Current = Cursors.Default;
				ShowErrorMessage("Could not open \"" + filename + "\": " + e.Message, MessageBoxButtons.OK);
				return;
			}

			// The scan folder goes away on every path out of here
			using(scan)
			{
				Cursor.Current = Cursors.Default;
				ArchiveMapCandidate candidate;
				MapOptions chosen;
				using(OpenMapOptionsForm openmapwindow = new OpenMapOptionsForm(scan, options))
				{
					if(openmapwindow.ShowDialog(mainwindow) != DialogResult.OK || openmapwindow.SelectedCandidate == null) return;
					candidate = openmapwindow.SelectedCandidate;
					chosen = openmapwindow.Options;
				}

				OpenMapFileWithOptions(scan.ArchivePath, chosen, candidate, scan.Warnings);
				if(map == null || map.ArchiveSource == null) return;

				try
				{
					ArchiveMapStore.ForArchive(scan.ArchivePath).WriteIndex(candidate.Source, chosen.CurrentName);
				}
				catch(Exception e) when(e is IOException || e is UnauthorizedAccessException)
				{
					WriteLogLine("WARNING: could not record the last map opened from \"" + scan.ArchivePath + "\": " + e.Message);
				}
			}
		}

		// This opens the specified file without dialog. With a candidate, filename is its archive.
		internal static void OpenMapFileWithOptions(string filename, MapOptions options, ArchiveMapCandidate candidate = null, List<string> archivewarnings = null)
		{
			// Display status
			mainwindow.DisplayStatus(StatusType.Busy, "Opening map file...");
			Cursor.Current = Cursors.WaitCursor;

			// Clear the display
			mainwindow.ClearDisplay();
			mainwindow.RemoveHintsDocker(); //mxd

			// Trash the current map, if any
			if(map != null) map.Dispose();

			// Let the plugins know
			plugins.OnMapOpenBegin();

			// mxd. Clear old errors
			errorlogger.Clear();
			if(archivewarnings != null)
				foreach(string w in archivewarnings) errorlogger.Add(ErrorType.Warning, Path.GetFileName(filename) + ": " + w);

			// Create map manager with given options
			map = new MapManager();
			if(candidate != null ? map.InitializeOpenArchiveMap(candidate, options) : map.InitializeOpenMap(filename, options))
			{
				// Add recent file
				mainwindow.AddRecentFile(map.SourcePathName);

				//mxd
				mainwindow.UpdateGZDoomPanel();
				settings.LastUsedMapFolder = map.SourceDirectory;
				settings.FindDefaultDrawSettings();

				// Let the plugins know
				plugins.OnMapOpenEnd();

				// All done
				mainwindow.SetupInterface();
				mainwindow.UpdateThingsFilters();
				mainwindow.UpdateLinedefColorPresets(); //mxd
				mainwindow.UpdateInterface();
				mainwindow.HideInfo();
				mainwindow.AddHintsDocker(); //mxd

				//mxd. Center map in screen or on stored coordinates. Done here to avoid the view jerking around when updating the interface.
				ClassicMode mode = Editing.Mode as ClassicMode;
				if(mode != null)
				{
					if(options != null && options.ViewPosition.IsFinite() && !float.IsNaN(options.ViewScale))
						mode.CenterOnCoordinates(options.ViewPosition, options.ViewScale);
					else
						mode.CenterInScreen();
				}

				mainwindow.RedrawDisplay();
			}
			else
			{
				// Unable to create map manager
				map.Dispose();
				map = null;

				// Show splash logo on display
				mainwindow.ShowSplashDisplay();
			}

			if(errorlogger.IsErrorAdded)
			{
				// Show any errors if preferred
				mainwindow.DisplayStatus(StatusType.Warning, "There were errors during loading!");
				if(!delaymainwindow && settings.ShowErrorsWindow) mainwindow.ShowErrors();
			}
			else
				DisplayReadyAfterLoad();
			
			Cursor.Current = Cursors.Default;
		}
		
		// Ready, or the warning the map load left for the status bar
		private static void DisplayReadyAfterLoad()
		{
			if(map != null && map.LoadWarning != null) mainwindow.DisplayStatus(StatusType.Warning, map.LoadWarning);
			else mainwindow.DisplayReady();
		}

		// This saves the current map
		// Returns tre when saved, false when cancelled or failed
		[BeginAction("savemap")]
		internal static void ActionSaveMap() { SaveMap(); AutoBakeAfterSave(); }
		internal static bool SaveMap()
		{
			if(map == null) return false;
			bool result = false;
			Stopwatch savewatch = Stopwatch.StartNew();
			double beforesave = -1, savecall = 0;

			// Cancel volatile mode, if any
			editing.DisengageVolatileMode();
			
			// Check if a wad file is known
			if(string.IsNullOrEmpty(map.FilePathName))
			{
				// Call to SaveMapAs
				result = SaveMapAs();
			}
			else
			{
				//mxd. Do we need to save the map?
				if(!map.MapSaveRequired(map.FilePathName, SavePurpose.Normal))
				{
					// Still save settings file
					result = map.SaveSettingsFile(map.FilePathName);
					
					// Display status, and repeat script compile errors left by the last save
					errorlogger.IsErrorAdded = false;
					map.ReportScriptCompileErrors();
					if(errorlogger.IsErrorAdded)
					{
						mainwindow.DisplayStatus(StatusType.Warning, "Map is up to date, but its scripts failed to compile!");
						if(!delaymainwindow && settings.ShowErrorsWindow) mainwindow.ShowErrors();
					}
					else
					{
						mainwindow.DisplayStatus(StatusType.Info, "Map is up to date. Updated map settings file.");
					}

					// All done
					mainwindow.UpdateInterface();
					return result;
				}

				// A map from an archive is written back into it; these checks may ask questions, so they run first
				ArchiveCommitCheck archivecheck = map.PrepareArchiveCommit();
				if(archivecheck == ArchiveCommitCheck.Cancel)
				{
					mainwindow.DisplayStatus(StatusType.Info, "Map saving cancelled.");
					return false;
				}
				if(archivecheck == ArchiveCommitCheck.SaveAsInstead) return SaveMapAs();

				// Display status
				mainwindow.DisplayStatus(StatusType.Busy, "Saving map file...");
				Cursor.Current = Cursors.WaitCursor;

				// Set this to false so we can see if errors are added
				errorlogger.IsErrorAdded = false;
				
				// Save the map
				plugins.OnMapSaveBegin(SavePurpose.Normal);
				beforesave = savewatch.Elapsed.TotalMilliseconds;
				bool saved = map.SaveMap(map.FilePathName, SavePurpose.Normal);
				savecall = savewatch.Elapsed.TotalMilliseconds - beforesave;
				if(saved)
				{
					// Add recent file
					mainwindow.AddRecentFile(map.SourcePathName);
					result = true;
				}
				plugins.OnMapSaveEnd(SavePurpose.Normal);

				// All done
				mainwindow.UpdateInterface();

				if(errorlogger.IsErrorAdded)
				{
					// Show any errors if preferred
					mainwindow.DisplayStatus(StatusType.Warning, "There were errors during saving!");
					if(!delaymainwindow && settings.ShowErrorsWindow) mainwindow.ShowErrors();
				}
				else if(result)
				{
					mainwindow.DisplayStatus(StatusType.Info, "Map saved in " + map.DisplayTitle + ".");
				}
				else
				{
					mainwindow.DisplayStatus(StatusType.Info, "Map saving cancelled."); //mxd
				}

				Cursor.Current = Cursors.Default;
			}

			//mxd. Also reset the clock...
			MainWindow.ResetClock();

			// Logged last, so a save's stage lines start with the map save's own
			if(beforesave >= 0)
			{
				double aftersave = savewatch.Elapsed.TotalMilliseconds - beforesave - savecall;
				WriteLogLine(StageTimer.FormatLine("Save", "before map save", beforesave));
				WriteLogLine(StageTimer.FormatLine("Save", "map save call", savecall));
				WriteLogLine(StageTimer.FormatLine("Save", "after map save", aftersave));
			}

			return result;
		}


		// This saves the current map as a different file
		// Returns tre when saved, false when cancelled or failed
		[BeginAction("savemapas")]
		internal static void ActionSaveMapAs() { SaveMapAs(); AutoBakeAfterSave(); }
		internal static bool SaveMapAs()
		{
			if(map == null) return false;
			bool result = false;

			// Cancel volatile mode, if any
			editing.DisengageVolatileMode();

			// Show save as dialog
			SaveFileDialog savefile = new SaveFileDialog();
#if NO_WIN32
			// No easy way to have case-insesitivity for non-Windows platforms
			savefile.Filter = "Doom WAD Files (*.wad)|*.wad;*.Wad;*.wAd;*.WAd;*.waD;*.WaD;*.wAD;*.WAD";
#else
			savefile.Filter = "Doom WAD Files (*.wad)|*.wad";
#endif
			savefile.Title = "Save Map As";
			savefile.AddExtension = true;
			savefile.CheckPathExists = true;
			savefile.OverwritePrompt = true;
			savefile.ValidateNames = true;
			savefile.FileName = map.FileTitle; //mxd
			if(map.FilePathName.Length > 0) //mxd
			{
				savefile.RestoreDirectory = true;
				savefile.InitialDirectory = map.SourceDirectory;
			}

			if(NativeFileDialogs.Show(savefile, mainwindow) == DialogResult.OK && !IsSourceArchive(savefile.FileName))
			{
				// Check if we're saving to the same file as the original.
				// Because some muppets use Save As even when saving to the same file.
				string currentfilename = (map.FilePathName.Length > 0) ? Path.GetFullPath(map.FilePathName).ToLowerInvariant() : "";
				string savefilename = Path.GetFullPath(savefile.FileName).ToLowerInvariant();
				if(currentfilename == savefilename)
				{
					SaveMap();
				}
				else
				{
					// Display status
					mainwindow.DisplayStatus(StatusType.Busy, "Saving map file...");
					Cursor.Current = Cursors.WaitCursor;
					
					// Set this to false so we can see if errors are added
					errorlogger.IsErrorAdded = false;
					
					// Save the map
					plugins.OnMapSaveBegin(SavePurpose.AsNewFile);
					if(map.SaveMap(savefile.FileName, SavePurpose.AsNewFile))
					{
						// Add recent file
						mainwindow.AddRecentFile(map.SourcePathName);
						settings.LastUsedMapFolder = Path.GetDirectoryName(map.FilePathName); //mxd
						result = true;
					}
					plugins.OnMapSaveEnd(SavePurpose.AsNewFile);
					
					// All done
					mainwindow.UpdateInterface();
					
					if(errorlogger.IsErrorAdded)
					{
						// Show any errors if preferred
						mainwindow.DisplayStatus(StatusType.Warning, "There were errors during saving!");
						if(!delaymainwindow && settings.ShowErrorsWindow) mainwindow.ShowErrors();
					}
					else if(result)
					{
						mainwindow.DisplayStatus(StatusType.Info, "Map saved in " + map.DisplayTitle + ".");
					}
					else
					{
						mainwindow.DisplayStatus(StatusType.Info, "Map saving cancelled."); //mxd
					}
					
					Cursor.Current = Cursors.Default;
				}
			}
			
			savefile.Dispose();

			//mxd. Also reset the clock...
			MainWindow.ResetClock();

			// Make sure to give focus to the display, otherwise it will become unresponsive to keyboard input
			// when executed from visual mode
			Interface.FocusDisplay();

			return result;
		}


		// This saves the current map as a different file
		// Returns tre when saved, false when cancelled or failed
		[BeginAction("savemapinto")]
		internal static void ActionSaveMapInto() { SaveMapInto(); AutoBakeAfterSave(); }
		internal static bool SaveMapInto()
		{
			if(map == null) return false;
			bool result = false;

			// Cancel volatile mode, if any
			editing.DisengageVolatileMode();

			// Show save as dialog
			SaveFileDialog savefile = new SaveFileDialog();
#if NO_WIN32
			// No easy way to have case-insesitivity for non-Windows platforms
			savefile.Filter = "Doom WAD Files (*.wad)|*.wad;*.Wad;*.wAd;*.WAd;*.waD;*.WaD;*.wAD;*.WAD";
#else
			savefile.Filter = "Doom WAD Files (*.wad)|*.wad";
#endif
			savefile.Title = "Save Map Into";
			savefile.AddExtension = true;
			savefile.CheckPathExists = true;
			savefile.OverwritePrompt = false;
			savefile.ValidateNames = true;
			if(map.ArchiveSource != null)
			{
				// Not the working copy's temp folder
				savefile.RestoreDirectory = true;
				savefile.InitialDirectory = map.SourceDirectory;
			}

			bool picked = NativeFileDialogs.Show(savefile, mainwindow) == DialogResult.OK;
			if(picked && map.ArchiveSource != null && ArchiveMapStore.NormalizePath(savefile.FileName) == ArchiveMapStore.NormalizePath(map.FilePathName))
			{
				// The working copy itself: a plain Save, which runs the archive checks
				result = SaveMap();
			}
			else if(picked && !IsSourceArchive(savefile.FileName))
			{
				// Display status
				mainwindow.DisplayStatus(StatusType.Busy, "Saving map file...");
				Cursor.Current = Cursors.WaitCursor;

				// Set this to false so we can see if errors are added
				errorlogger.IsErrorAdded = false;

				// Save the map
				plugins.OnMapSaveBegin(SavePurpose.IntoFile);
				if(map.SaveMap(savefile.FileName, SavePurpose.IntoFile))
				{
					// Add recent file
					mainwindow.AddRecentFile(map.SourcePathName);
					result = true;
				}
				plugins.OnMapSaveEnd(SavePurpose.IntoFile);

				// All done
				mainwindow.UpdateInterface();

				if(errorlogger.IsErrorAdded)
				{
					// Show any errors if preferred
					mainwindow.DisplayStatus(StatusType.Warning, "There were errors during saving!");
					if(!delaymainwindow && settings.ShowErrorsWindow) mainwindow.ShowErrors();
				}
				else if(result)
				{
					mainwindow.DisplayStatus(StatusType.Info, "Map saved in " + map.DisplayTitle + ".");
				}
				else
				{
					mainwindow.DisplayStatus(StatusType.Info, "Map saving cancelled."); //mxd
				}

				Cursor.Current = Cursors.Default;
			}

			savefile.Dispose();

			//mxd. Also reset the clock...
			MainWindow.ResetClock();

			return result;
		}
		
		// After a save action has finished and reported: an opted-in map whose bake the save couldn't
		// write rebakes, then saves again into the file it now lives in. A failed bake leaves the save as it is.
		private static void AutoBakeAfterSave()
		{
			if(map != null && map.RunAutoBakeAfterSave()) map.SaveWithoutAutoBake(SaveMap);
		}

		// Save As/Into naming the archive the map came from would overwrite the whole archive with a WAD
		private static bool IsSourceArchive(string savefilename)
		{
			if(map.ArchiveSource == null || ArchiveMapStore.NormalizePath(savefilename) != ArchiveMapStore.NormalizePath(map.SourcePathName)) return false;
			ShowWarningMessage("\"" + Path.GetFileName(savefilename) + "\" is the archive this map was opened from. Use Save to write the map back into it, or pick a WAD file.", MessageBoxButtons.OK);
			return true;
		}

		// This asks to save the map if needed
		// Returns false when action was cancelled
		internal static bool AskSaveMap()
		{
			if (map == null)
				return true;

			bool returnvalue;

			// Map open and not saved?
			if (map.IsChanged)
			{
				// Ask to save changes
				DialogResult result = MessageBox.Show(mainwindow, "Do you want to save changes to " + map.DisplayTitle + " (" + map.Options.CurrentName + ")?", Application.ProductName, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
				if (result == DialogResult.Yes)
				{
					// Save map; closing never auto-bakes
					if (map.SaveWithoutAutoBake(SaveMap))
					{
						// Ask to save changes to scripts
						returnvalue = map.AskSaveScriptChanges();
					}
					else
					{
						// Failed to save map
						returnvalue = false;
					}
				}
				else if (result == DialogResult.Cancel)
				{
					// Abort
					returnvalue = false;
				}
				else
				{
					// Ask to save changes to scripts
					returnvalue = map.AskSaveScriptChanges();
				}
			}
			else
			{
				// Bookmarks don't mark the map changed, so an unchanged map still writes its .dbs for them
				map.SaveBookmarksIfChanged();

				// Ask to save changes to scripts
				returnvalue = map.AskSaveScriptChanges();
			}

			// Make sure to give focus to the display, otherwise it will become unresponsive to keyboard input
			// when executed from visual mode
			Interface.FocusDisplay();

			return returnvalue;
		}
		
#endregion

#region ================== Debug
		
		// This shows a major failure
		public static void Fail(string message)
		{
			WriteLogLine("FAIL: " + message);
#if DEBUG
			Debug.Fail(message);
#else
			//mxd. Lets notify the user about our Epic Failure before crashing...
			ShowErrorMessage(message, MessageBoxButtons.OK);
#endif
			Terminate(false);
		}
		
		// Moves path to path.1, one generation. Never throws: a read-only settings dir must not stop startup
		internal static void RotateLogFile(string path)
		{
			try
			{
				if(!File.Exists(path)) return;
				string previous = path + ".1";
				if(File.Exists(previous)) File.Delete(previous);
				File.Move(path, previous);
			}
			catch(Exception)
			{
				try { if(File.Exists(path)) File.Delete(path); }
				catch(Exception) { }
			}
		}

		// This outputs log information
		public static void WriteLogLine(string line)
		{
			lock (random)
			{
#if DEBUG
				// Output to consoles
				Console.WriteLine(line);
				DebugConsole.WriteLine(DebugMessageType.LOG, line); //mxd
#endif
				// Write to log file
				try { File.AppendAllText(logfile, line + Environment.NewLine); }
				catch (Exception) { }
			}
		}

		// This outputs log information
		public static void WriteLog(string text)
		{
			lock (random)
			{
#if DEBUG
				// Output to consoles
				Console.Write(text);
				DebugConsole.Write(DebugMessageType.LOG, text);
#endif

				// Write to log file
				try { File.AppendAllText(logfile, text); }
				catch (Exception) { }
			}
		}
		
#endregion

#region ================== Tools
		
		// This swaps two pointers
		public static void Swap<T>(ref T a, ref T b)
		{
			T t = a;
			a = b;
			b = t;
		}

		// This calculates the bits needed for a number
		public static int BitsForInt(int v)
		{
			int[] LOGTABLE = new[] {
			  0, 0, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3,
			  4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4,
			  5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5,
			  5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5,
			  6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6,
			  6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6,
			  6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6,
			  6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 6,
			  7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
			  7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
			  7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
			  7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
			  7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
			  7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
			  7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7,
			  7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7 };
			
			int r;	// r will be lg(v)
			int t, tt;

			if(Int2Bool(tt = v >> 16))
			{
				r = Int2Bool(t = tt >> 8) ? 24 + LOGTABLE[t] : 16 + LOGTABLE[tt];
			}
			else
			{
				r = Int2Bool(t = v >> 8) ? 8 + LOGTABLE[t] : LOGTABLE[v];
			}
			
			return r;
		}
		
		// This clamps a value
		public static float Clamp(float value, float min, float max)
		{
			return Math.Min(Math.Max(min, value), max);
		}

		// This clamps a value
		public static double Clamp(double value, double min, double max)
		{
			return Math.Min(Math.Max(min, value), max);
		}

		// This clamps a value
		public static int Clamp(int value, int min, int max)
		{
			return Math.Min(Math.Max(min, value), max);
		}

		// This clamps a value
		public static byte Clamp(byte value, byte min, byte max)
		{
			return Math.Min(Math.Max(min, value), max);
		}

		//mxd. This clamps angle between 0 and 359
		public static int ClampAngle(int angle) 
		{
			angle %= 360;
			if(angle < 0) angle += 360;
			return angle;
		}

		//mxd. This clamps angle between 0 and 359
		public static float ClampAngle(float angle) 
		{
			angle %= 360;
			if(angle < 0) angle += 360;
			return angle;
		}

		// This clamps angle between 0 and 359
		public static double ClampAngle(double angle)
		{
			angle %= 360;
			if (angle < 0) angle += 360;
			return angle;
		}

		//mxd
		public static int Random(int min, int max) 
		{
			return random.Next(min, max + 1); //because max is never rolled
		}

		//mxd
		public static float Random(float min, float max) 
		{
			return (float)Math.Round(min + (max - min) * random.NextDouble(), 2);
		}

		public static double Random(double min, double max)
		{
			return Math.Round(min + (max - min) * random.NextDouble(), 2);
		}

		// This returns an element from a collection by index
		public static T GetByIndex<T>(ICollection<T> collection, int index)
		{
			IEnumerator<T> e = collection.GetEnumerator();
			for(int i = -1; i < index; i++) e.MoveNext();
			return e.Current;
		}

		// This returns the next power of 2
		/*public static int NextPowerOf2(int v)
		{
			int p = 0;

			// Continue increasing until higher than v
			while(Math.Pow(2, p) < v) p++;

			// Return power
			return (int)Math.Pow(2, p);
		}*/

		//mxd. This returns the next power of 2. Taken from http://bits.stephan-brumme.com/roundUpToNextPowerOfTwo.html
		public static int NextPowerOf2(int x)
		{
			x--;
			x |= x >> 1;  // handle  2 bit numbers
			x |= x >> 2;  // handle  4 bit numbers
			x |= x >> 4;  // handle  8 bit numbers
			x |= x >> 8;  // handle 16 bit numbers
			x |= x >> 16; // handle 32 bit numbers
			x++;

			return x;
		}
		
		// Convert bool to integer
		internal static int Bool2Int(bool v)
		{
			return v ? 1 : 0;
		}

		// Convert integer to bool
		internal static bool Int2Bool(int v)
		{
			return (v != 0);
		}

		// This shows a message and logs the message
		public static DialogResult ShowErrorMessage(string message, MessageBoxButtons buttons)
		{
			return ShowErrorMessage(message, buttons, true);
		}

		// This shows a message and logs the message
		public static DialogResult ShowErrorMessage(string message, MessageBoxButtons buttons, bool log)
		{
			//mxd. Log the message?
			if(log) WriteLogLine(message);
			
			// Use normal cursor
			Cursor oldcursor = Cursor.Current;
			Cursor.Current = Cursors.Default;
			
			// Show message
			IWin32Window window = null;
			if((Form.ActiveForm != null) && Form.ActiveForm.Visible) window = Form.ActiveForm;
			DialogResult result = MessageBox.Show(window, message, Application.ProductName, buttons, MessageBoxIcon.Error);

			// Restore old cursor
			Cursor.Current = oldcursor;
			
			// Return result
			return result;
		}

		// This shows a message and logs the message
		public static DialogResult ShowWarningMessage(string message, MessageBoxButtons buttons)
		{
			return ShowWarningMessage(message, buttons, MessageBoxDefaultButton.Button1, true);
		}

		// This shows a message and logs the message
		public static DialogResult ShowWarningMessage(string message, MessageBoxButtons buttons, MessageBoxDefaultButton defaultbutton)
		{
			return ShowWarningMessage(message, buttons, defaultbutton, true);
		}

		// This shows a message and logs the message
		public static DialogResult ShowWarningMessage(string message, MessageBoxButtons buttons, MessageBoxDefaultButton defaultbutton, bool log)
		{
			//mxd. Log the message?
			if(log) WriteLogLine(message);

			// Use normal cursor
			Cursor oldcursor = Cursor.Current;
			Cursor.Current = Cursors.Default;

			// Show message
			IWin32Window window = null;
			if((Form.ActiveForm != null) && Form.ActiveForm.Visible) window = Form.ActiveForm;
			DialogResult result = MessageBox.Show(window, message, Application.ProductName, buttons, MessageBoxIcon.Warning, defaultbutton);

			// Restore old cursor
			Cursor.Current = oldcursor;

			// Return result
			return result;
		}

		// This shows the reference manual
		public static void ShowHelp(string pagefile)
		{
			ShowHelp(pagefile, HELP_FILE);
		}

		// This shows the reference manual
		public static void ShowHelp(string pagefile, string chmfile)
		{
			if(string.Equals(chmfile, HELP_FILE, StringComparison.OrdinalIgnoreCase) && OpenHtmlHelp(pagefile)) return;

			// Check if the file can be found in the root
			string filepathname = Path.Combine(apppath, chmfile);
			if(!File.Exists(filepathname))
			{
				// Check if the file exists in the plugins directory
				filepathname = Path.Combine(pluginspath, chmfile);
				if(!File.Exists(filepathname))
				{
					// Fail
					WriteLogLine("ERROR: Can't find the help file \"" + chmfile + "\"");
					return;
				}
			}
			
			// Show help file
			Help.ShowHelp(mainwindow, filepathname, HelpNavigator.Topic, pagefile);
		}

		// Mono has no CHM viewer unless MONO_HELP_VIEWER names one, so open the HTML manual in a browser
		private static bool OpenHtmlHelp(string pagefile)
		{
			if(Environment.OSVersion.Platform != PlatformID.Unix) return false;
			if(!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MONO_HELP_VIEWER"))) return false;
			string helpdir = Path.Combine(apppath, HELP_DIR);
			if(!Directory.Exists(helpdir)) return false;

			bool missing;
			string path = HelpPaths.Resolve(helpdir, pagefile, out missing);
			if(missing) WriteLogLine("WARNING: Help page \"" + pagefile + "\" not found in \"" + helpdir + "\"");
			if(path == null) return false;

			string url = HelpPageUrl(helpdir, path);
			WriteLogLine("Opening help: " + path + " as " + url);
			try
			{
				ForkUpdateChecker.StartXdgOpen(url);
			}
			catch(Exception ex)
			{
				ShowWarningMessage("Could not open the help page in a browser: " + ex.Message + "\n\n" + url, MessageBoxButtons.OK);
			}
			return true;
		}

		// Snap and flatpak browsers can't read the AppImage's mount, so serve the manual over loopback HTTP there
		private static string HelpPageUrl(string helpdir, string path)
		{
			if(HelpServer.Wanted(Environment.GetEnvironmentVariable("APPDIR"), Environment.GetEnvironmentVariable(HelpServer.ENABLE_VARIABLE)))
			{
				try
				{
					string url = HelpPaths.ToHttpUri(HelpServer.Start(helpdir), helpdir, path);
					if(url != null) return url;
				}
				catch(Exception ex)
				{
					WriteLogLine("WARNING: Help server failed to start, opening help as a file: " + ex.Message);
				}
			}
			return HelpPaths.ToUri(path);
		}

		// This returns a unique temp filename
		internal static string MakeTempFilename(string tempdir)
		{
			return MakeTempFilename(tempdir, "tmp");
		}

		// This returns a unique temp filename
		internal static string MakeTempFilename(string tempdir, string extension)
		{
			string filename;
			const string chars = "abcdefghijklmnopqrstuvwxyz1234567890";

			do
			{
				// Generate a filename
				filename = "";
				for(int i = 0; i < 8; i++) filename += chars[Random(0, chars.Length - 1)];
				filename = Path.Combine(tempdir, filename + "." + extension);
			}
			// Continue while file is not unique
			while(File.Exists(filename) || Directory.Exists(filename));

			// Return the filename
			return filename;
		}

		// This returns a unique temp directory name
		internal static string MakeTempDirname()
		{
			string dirname;
			const string chars = "abcdefghijklmnopqrstuvwxyz1234567890";

			do
			{
				// Generate a filename
				dirname = "";
				for(int i = 0; i < 8; i++) dirname += chars[Random(0, chars.Length - 1)];
				dirname = Path.Combine(temppath, dirname);
			}
			// Continue while file is not unique
			while(File.Exists(dirname) || Directory.Exists(dirname));

			// Return the filename
			return dirname;
		}

		// This shows an image in a panel either zoomed or centered depending on size
		public static void DisplayZoomedImage(Panel panel, Image image)
		{
			// Image not null?
			if(image != null)
			{
				// Set the image
				panel.BackgroundImage = image;

				// Display zoomed
				panel.BackgroundImageLayout = ImageLayout.Zoom;
			}
		}

		// This calculates the new rectangle when one is scaled into another keeping aspect ratio
		public static RectangleF MakeZoomedRect(Size source, RectangleF target)
		{
			return MakeZoomedRect(new SizeF(source.Width, source.Height), target);
		}

		// This calculates the new rectangle when one is scaled into another keeping aspect ratio
		public static RectangleF MakeZoomedRect(Size source, Rectangle target)
		{
			return MakeZoomedRect(new SizeF(source.Width, source.Height),
								  new RectangleF(target.Left, target.Top, target.Width, target.Height));
		}
		
		// This calculates the new rectangle when one is scaled into another keeping aspect ratio
		public static RectangleF MakeZoomedRect(SizeF source, RectangleF target)
		{
			float scale;
			
			// Image fits?
			if((source.Width <= target.Width) && (source.Height <= target.Height))
			{
				// Just center
				scale = 1.0f;
			}
			// Image is wider than tall?
			else if((source.Width - target.Width) > (source.Height - target.Height))
			{
				// Scale down by width
				scale = target.Width / source.Width;
			}
			else
			{
				// Scale down by height
				scale = target.Height / source.Height;
			}
			
			// Return centered and scaled
			return new RectangleF(target.Left + (target.Width - source.Width * scale) * 0.5f,
								  target.Top + (target.Height - source.Height * scale) * 0.5f,
								  source.Width * scale, source.Height * scale);
		}

		// This opens a URL in the default browser
		public static void OpenWebsite(string url)
		{
            // [ZZ] note: it may break. no idea why it was done like it was done.
            string url2 = url.ToLowerInvariant();
            if (!url2.StartsWith("http://") && !url2.StartsWith("https://") && !url2.StartsWith("ftp://") && !url2.StartsWith("mailto:"))
                return;
            System.Diagnostics.Process.Start(url);
            /*

			RegistryKey key = null;
			Process p = null;
			string browser;

			try
			{
				// Get the registry key where default browser is stored
				key = Registry.ClassesRoot.OpenSubKey(@"HTTP\shell\open\command", false);

				// Trim off quotes
				browser = key.GetValue(null).ToString().ToLower().Replace("\"", "");

				// String doesnt end in EXE?
				if(!browser.EndsWith("exe"))
				{
					// Get rid of everything after the ".exe"
					browser = browser.Substring(0, browser.LastIndexOf(".exe") + 4);
				}
			}
			finally
			{
				// Clean up
				if(key != null) key.Close();
			}

			try
			{
				// Fork a process
				p = new Process();
				p.StartInfo.FileName = browser;
				p.StartInfo.Arguments = url;
				p.Start();
			}
			catch(Exception) { }

			// Clean up
			if(p != null) p.Dispose();*/
        }
		
		// This returns the short path name for a file
		public static string GetShortFilePath(string longpath)
		{
#if NO_WIN32
			return longpath;
#else
			const int maxlen = 256;
			StringBuilder shortname = new StringBuilder(maxlen);
			GetShortPathName(longpath, shortname, maxlen);
			return shortname.ToString();
#endif
		}

		public static string GetLinuxFilePath(string longpath)
		{
			string linuxpath;
			linuxpath = longpath.Replace('\\', '/');
			string wineprefix = Environment.GetEnvironmentVariable("WINEPREFIX");

			if (linuxpath.Substring(0, 2) == "C:")
			{
				linuxpath = wineprefix + "/drive_c" + linuxpath.Substring(2);
			}
			else if (linuxpath.Substring(0,2) == "Z:")
			{
				linuxpath = linuxpath.Substring(2);
			}
			return linuxpath;
        }
		
		//mxd
		internal static ScriptConfiguration GetScriptConfiguration(ScriptType type)
		{
			if(type == ScriptType.ACS)
			{
				// Return map-defined compiler
				string compiler = (!string.IsNullOrEmpty(Map.Options.ScriptCompiler) ? Map.Options.ScriptCompiler : Map.ConfigSettings.DefaultScriptCompiler);
				foreach(KeyValuePair<string, ScriptConfiguration> group in scriptconfigs)
				{
					if(group.Key == compiler) return group.Value;
				}
			}
			else
			{
				// Just pick the first one from the list
				foreach(ScriptConfiguration cfg in scriptconfigs.Values)
				{
					if(cfg.ScriptType == type) return cfg;
				}
			}

			return null;
		}

		//mxd
		public static bool CheckWritePremissions(string path)
		{
            try
            {
                string testFile = path + "/GZDBWriteTest.tmp";
                if (File.Exists(testFile))
                    File.Delete(testFile);
                FileStream fs = File.OpenWrite(testFile);
                fs.Close();
                File.Delete(testFile);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

		public static List<Assembly> GetPluginAssemblies()
		{
			return plugins.GetPluginAssemblies();
		}
		
#endregion

	}
}

