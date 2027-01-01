#region ================== Namespaces

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using CodeImp.DoomBuilder.IO;

#endregion

namespace CodeImp.DoomBuilder.Config
{
	// What the user compiler form edits; read back from the two files on Edit
	internal sealed class UserCompilerSpec
	{
		public string Name = "";
		public string Program = "";
		public string Interface = "";
		public string BasedOn = "";
		public string IncludeDir = "";
	}

	// Script compilers added from the UI: a compiler cfg in UserCompilers and a script cfg in UserScripting
	// under the settings folder, both derived at load from bundled files (see Help/compilerconfigs.html)
	internal static class UserCompilers
	{
		#region ================== Constants

		internal const string COMPILER_PREFIX = "user-";
		internal const string SCRIPT_PREFIX = "user_";
		internal const string KEY_BASEDON = "basedon";
		internal const string KEY_BASECOMPILER = "basecompiler";
		internal const string KEY_INCLUDEDIR = "includedir";

		// Interface class names the form offers, with their labels
		internal static readonly string[] Interfaces = { "AccCompiler", "BccCompiler", "ZtBccCompiler", GDCC_INTERFACE };
		internal static readonly string[] InterfaceLabels = { "ACC-style (acc)", "BCC", "zt-bcc", "GDCC (gdcc-acc)" };
		internal const string GDCC_INTERFACE = "GdccAccCompiler";

		#endregion

		#region ================== Names

		// Lowercase, runs outside [a-z0-9] become one '_', trimmed; null when nothing usable is left
		internal static string MakeSlug(string name)
		{
			if(name == null) return null;
			StringBuilder sb = new StringBuilder();
			bool pending = false;
			foreach(char c in name.ToLowerInvariant())
			{
				if((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
				{
					if(pending && sb.Length > 0) sb.Append('_');
					pending = false;
					sb.Append(c);
				}
				else
				{
					pending = true;
				}
			}
			return sb.Length > 0 ? sb.ToString() : null;
		}

		internal static string CompilerName(string slug) { return COMPILER_PREFIX + slug; }
		internal static string ScriptKey(string slug) { return SCRIPT_PREFIX + slug + ".cfg"; }
		internal static string CompilerFile(string compilersdir, string slug) { return Path.Combine(compilersdir, slug + ".cfg"); }
		internal static string ScriptFile(string scriptsdir, string slug) { return Path.Combine(scriptsdir, ScriptKey(slug)); }

		// The slug of a compiler the form can edit, or null for bundled and hand-named ones
		internal static string SlugOf(CompilerInfo info)
		{
			if(info == null || !info.IsUser || !info.Name.StartsWith(COMPILER_PREFIX, StringComparison.Ordinal)) return null;
			string slug = info.Name.Substring(COMPILER_PREFIX.Length);
			if(MakeSlug(slug) != slug || !string.Equals(info.FileName, slug + ".cfg", StringComparison.Ordinal)) return null;
			return slug;
		}

		#endregion

		#region ================== Validation

		// Returns an error message, or null when the spec can be written
		internal static string Validate(UserCompilerSpec spec, string slug, ICollection<string> compilernames, ICollection<string> scriptkeys,
			ICollection<string> compiledkeys, string compilersdir, string scriptsdir, bool editing, ICollection<string> nonacckeys = null)
		{
			if(spec == null || string.IsNullOrEmpty(spec.Name) || spec.Name.Trim().Length == 0) return "Enter a name for the compiler.";
			if(slug == null) return "The name must contain at least one letter or digit.";
			if(string.IsNullOrEmpty(spec.Program)) return "Choose the compiler program.";
			if(spec.Program.IndexOf('"') >= 0 || spec.Program.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return "The program path contains a character that can't be used: " + spec.Program;
			if(!Path.IsPathRooted(spec.Program) || !File.Exists(spec.Program)) return "The program must be the absolute path of an existing file: " + spec.Program;
			if(Array.IndexOf(Interfaces, spec.Interface) < 0) return "Choose the compiler's interface type.";
			if(string.IsNullOrEmpty(spec.BasedOn) || !compiledkeys.Contains(spec.BasedOn)) return "Choose a script configuration to base this compiler on.";
			if(spec.Interface == GDCC_INTERFACE && nonacckeys != null && nonacckeys.Contains(spec.BasedOn))
				return "GDCC compiles ACS, not BCS: base it on an ACS script configuration.";
			if(!string.IsNullOrEmpty(spec.IncludeDir))
			{
				if(spec.IncludeDir.IndexOf('"') >= 0 || spec.IncludeDir.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return "The include directory contains a character that can't be used: " + spec.IncludeDir;
				if(!Path.IsPathRooted(spec.IncludeDir) || !Directory.Exists(spec.IncludeDir)) return "The include directory must be the absolute path of an existing folder: " + spec.IncludeDir;
			}
			if(!editing)
			{
				if(compilernames.Contains(CompilerName(slug)) || scriptkeys.Contains(ScriptKey(slug)))
					return "A compiler named \"" + spec.Name + "\" is already loaded. Choose another name.";
				if(File.Exists(CompilerFile(compilersdir, slug)) || File.Exists(ScriptFile(scriptsdir, slug)))
					return "A file for \"" + spec.Name + "\" is already in the user compiler folders but didn't load. Remove it or choose another name:\n"
						+ CompilerFile(compilersdir, slug) + "\n" + ScriptFile(scriptsdir, slug);
			}
			return null;
		}

		#endregion

		#region ================== Building and loading

		// The bundled file for a lowercased script key; the files on disk are mixed case
		internal static string FindBaseFile(string scriptsdir, string key)
		{
			if(string.IsNullOrEmpty(key) || !Directory.Exists(scriptsdir)) return null;
			foreach(string file in Directory.GetFiles(scriptsdir, "*.cfg", SearchOption.TopDirectoryOnly))
				if(string.Equals(Path.GetFileName(file), key, StringComparison.OrdinalIgnoreCase)) return file;
			return null;
		}

		internal static Configuration BuildCompilerConfig(UserCompilerSpec spec, string slug, string basecompilername)
		{
			Configuration cfg = new Configuration(true);
			ListDictionary entry = new ListDictionary();
			entry["interface"] = spec.Interface;
			entry["program"] = spec.Program;
			entry[KEY_BASECOMPILER] = basecompilername ?? "";
			entry[KEY_INCLUDEDIR] = spec.IncludeDir ?? "";
			ListDictionary list = new ListDictionary();
			list[CompilerName(slug)] = entry;
			cfg.Root["compilers"] = list;
			return cfg;
		}

		internal static Configuration BuildScriptConfig(UserCompilerSpec spec, string slug, string baseparameters)
		{
			Configuration cfg = new Configuration(true);
			cfg.Root[KEY_BASEDON] = spec.BasedOn;
			cfg.Root["compiler"] = CompilerName(slug);
			cfg.Root["description"] = spec.Name.Trim();
			if(spec.Interface == GDCC_INTERFACE)
				cfg.Root["parameters"] = GdccParameters(spec.BasedOn, baseparameters, spec.IncludeDir);
			else if(!string.IsNullOrEmpty(spec.IncludeDir))
				cfg.Root["parameters"] = "-I \"" + spec.IncludeDir + "\" " + (baseparameters ?? "");
			return cfg;
		}

		// gdcc-acc has no -H: the target engine comes from the base script configuration instead
		internal static string GdccParameters(string basekey, string baseparameters, string includedir)
		{
			string engine = "ZDoom";
			if(string.Equals(basekey, "hexen_acs.cfg", StringComparison.OrdinalIgnoreCase)) engine = "Hexen";
			else if(string.Equals(basekey, "zandronum_acs.cfg", StringComparison.OrdinalIgnoreCase)) engine = "Zandronum";

			// Whitespace-separated tokens, a quoted run kept whole, so a quoted path is never cut
			List<string> tokens = new List<string>();
			foreach(Match m in Regex.Matches(baseparameters ?? "", @"(?:""[^""]*""|[^\s""])+|""[^""]*$"))
				if(m.Value != "-H") tokens.Add(m.Value);
			string rest = string.Join(" ", tokens);

			StringBuilder sb = new StringBuilder("--target-engine " + engine);
			if(!string.IsNullOrEmpty(includedir)) sb.Append(" -I \"" + includedir + "\"");
			if(rest.Length > 0) sb.Append(" " + rest);
			return sb.ToString();
		}

		// Overlays a user script cfg's keys on a fresh parse of its bundled base
		internal static Configuration ResolveBasedOn(Configuration user, string scriptsdir)
		{
			string basekey = user.ReadSetting(KEY_BASEDON, "");
			if(basekey.Length == 0) throw new Exception("It has no \"" + KEY_BASEDON + "\" key naming a bundled script configuration.");
			string basefile = FindBaseFile(scriptsdir, basekey);
			if(basefile == null) throw new Exception("Its base script configuration \"" + basekey + "\" was not found.");
			Configuration merged = new Configuration(basefile, true);
			if(merged.ErrorResult) throw new Exception("Its base script configuration \"" + basekey + "\" could not be loaded: " + merged.ErrorDescription);
			foreach(DictionaryEntry de in user.Root)
			{
				if(de.Key.ToString() == KEY_BASEDON) continue;
				merged.Root[de.Key.ToString()] = de.Value;
			}
			return merged;
		}

		// The base compiler's headers plus every file under includedir as a relative path, in both '/' and the
		// platform separator form (the include pre-parse looks paths up with the platform separator)
		internal static HashSet<string> BuildHeaderSet(IEnumerable<string> basefiles, string includedir)
		{
			HashSet<string> result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			if(basefiles != null)
				foreach(string f in basefiles) AddHeader(result, f);
			if(!string.IsNullOrEmpty(includedir) && Directory.Exists(includedir))
			{
				string root = Path.GetFullPath(includedir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
				Stack<string> dirs = new Stack<string>();
				dirs.Push(root);
				while(dirs.Count > 0)
				{
					string dir = dirs.Pop();
					try
					{
						foreach(string file in Directory.GetFiles(dir)) AddHeader(result, Path.GetFullPath(file).Substring(root.Length + 1));
						foreach(string sub in Directory.GetDirectories(dir)) dirs.Push(sub);
					}
					catch(Exception e) when(e is UnauthorizedAccessException || e is IOException)
					{
						// An unreadable subfolder only loses its own headers
					}
				}
			}
			return result;
		}

		private static void AddHeader(HashSet<string> set, string path)
		{
			set.Add(path.Replace('\\', '/'));
			set.Add(path.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar));
		}

		// Writes through a temp file in the same folder, so the live file is never truncated in place
		internal static void Save(Configuration cfg, string path)
		{
			string tmp = path + ".tmp";
			File.WriteAllText(tmp, cfg.OutputConfiguration("\n"));
			if(File.Exists(path)) File.Replace(tmp, path, null);
			else File.Move(tmp, path);
		}

		internal static UserCompilerSpec ReadSpec(CompilerInfo info, ScriptConfiguration scfg, string scriptfile)
		{
			UserCompilerSpec spec = new UserCompilerSpec();
			spec.Name = scfg != null ? scfg.Description : info.Name;
			spec.Program = info.DefaultProgramFile;
			spec.Interface = info.ProgramInterface;
			spec.IncludeDir = info.IncludeDir ?? "";
			Configuration cfg = new Configuration(scriptfile, true);
			spec.BasedOn = cfg.ErrorResult ? "" : cfg.ReadSetting(KEY_BASEDON, "");
			return spec;
		}

		#endregion

		#region ================== Add, update, remove

		private static Dictionary<string, CompilerInfo> LoadedCompilers()
		{
			Dictionary<string, CompilerInfo> result = new Dictionary<string, CompilerInfo>(StringComparer.Ordinal);
			foreach(CompilerInfo c in General.Compilers)
				if(!result.ContainsKey(c.Name)) result.Add(c.Name, c);
			return result;
		}

		// Loaded compiled script configs that come from a bundled file, the only valid bases
		internal static List<string> BundledBaseKeys()
		{
			List<string> result = new List<string>();
			foreach(KeyValuePair<string, ScriptConfiguration> pair in General.CompiledScriptConfigs)
				if(FindBaseFile(General.ScriptsPath, pair.Key) != null) result.Add(pair.Key);
			return result;
		}

		private static string ValidateLoaded(UserCompilerSpec spec, string slug, bool editing)
		{
			List<string> nonacc = new List<string>();
			foreach(KeyValuePair<string, ScriptConfiguration> pair in General.CompiledScriptConfigs)
				if(pair.Value.Compiler != null && pair.Value.Compiler.ProgramInterface != "AccCompiler") nonacc.Add(pair.Key);
			return Validate(spec, slug, LoadedCompilers().Keys, General.ScriptConfigs.Keys, BundledBaseKeys(),
				General.UserCompilersPath, General.UserScriptsPath, editing, nonacc);
		}

		// Writes both files; returns the previous contents (null = absent) for a rollback
		private static string[] WriteFiles(UserCompilerSpec spec, string slug)
		{
			string compilerfile = CompilerFile(General.UserCompilersPath, slug);
			string scriptfile = ScriptFile(General.UserScriptsPath, slug);
			string[] previous = { File.Exists(compilerfile) ? File.ReadAllText(compilerfile) : null,
				File.Exists(scriptfile) ? File.ReadAllText(scriptfile) : null };

			ScriptConfiguration basecfg = General.CompiledScriptConfigs[spec.BasedOn];
			string basecompiler = basecfg.Compiler != null ? basecfg.Compiler.Name : "";
			Directory.CreateDirectory(General.UserCompilersPath);
			Directory.CreateDirectory(General.UserScriptsPath);
			try
			{
				Save(BuildCompilerConfig(spec, slug, basecompiler), compilerfile);
				Save(BuildScriptConfig(spec, slug, basecfg.Parameters), scriptfile);
			}
			catch(Exception)
			{
				RestoreFiles(slug, previous);
				throw;
			}
			return previous;
		}

		private static void RestoreFiles(string slug, string[] previous)
		{
			string[] files = { CompilerFile(General.UserCompilersPath, slug), ScriptFile(General.UserScriptsPath, slug) };
			for(int i = 0; i < files.Length; i++)
			{
				try
				{
					if(previous[i] == null) { if(File.Exists(files[i])) File.Delete(files[i]); }
					else File.WriteAllText(files[i], previous[i]);
				}
				catch(Exception e)
				{
					General.ErrorLogger.Add(ErrorType.Error, "Unable to restore user compiler file \"" + files[i] + "\": " + e.Message);
				}
			}
		}

		private static CompilerInfo LoadCompiler(string slug, Dictionary<string, CompilerInfo> loaded)
		{
			foreach(CompilerInfo info in General.MakeCompilerInfos(CompilerFile(General.UserCompilersPath, slug), loaded))
				if(info.Name == CompilerName(slug)) return info;
			return null;
		}

		private const string LOAD_FAILED = "The compiler files were written but didn't load; the error log has the reason.";

		// Returns an error message, or null with the new script key in key
		internal static string Add(UserCompilerSpec spec, out string key)
		{
			key = null;
			string slug = MakeSlug(spec.Name);
			string error = ValidateLoaded(spec, slug, false);
			if(error != null) return error;

			string[] previous;
			try { previous = WriteFiles(spec, slug); }
			catch(Exception e) { return "Unable to write the compiler files: " + e.Message; }

			CompilerInfo info = LoadCompiler(slug, LoadedCompilers());
			if(info == null) { RestoreFiles(slug, previous); return LOAD_FAILED; }
			General.RegisterCompiler(info);
			ScriptConfiguration scfg = General.MakeScriptConfiguration(ScriptFile(General.UserScriptsPath, slug), true);
			if(scfg == null)
			{
				General.UnregisterCompiler(info);
				RestoreFiles(slug, previous);
				return LOAD_FAILED;
			}
			key = ScriptKey(slug);
			General.RegisterScriptConfig(key, scfg);
			General.Settings.CompilerPrograms.Remove(info.Name);
			General.WriteLogLine("Added user compiler \"" + info.Name + "\" (" + spec.Program + ")");
			return null;
		}

		// Rewrites both files of an existing user compiler and swaps its entries in place
		internal static string Update(string slug, UserCompilerSpec spec)
		{
			string key = ScriptKey(slug);
			CompilerInfo oldinfo = General.Compilers.Find(c => c.Name == CompilerName(slug));
			ScriptConfiguration oldscfg;
			if(oldinfo == null || !General.ScriptConfigs.TryGetValue(key, out oldscfg))
				return "The compiler \"" + spec.Name + "\" is no longer loaded (its base script configuration may be gone). Remove it and add it again.";
			string error = ValidateLoaded(spec, slug, true);
			if(error != null) return error;

			string[] previous;
			try { previous = WriteFiles(spec, slug); }
			catch(Exception e) { return "Unable to write the compiler files: " + e.Message; }

			Dictionary<string, CompilerInfo> loaded = LoadedCompilers();
			loaded.Remove(oldinfo.Name);
			CompilerInfo info = LoadCompiler(slug, loaded);
			if(info == null) { RestoreFiles(slug, previous); return LOAD_FAILED; }
			General.ReplaceCompiler(oldinfo, info);
			ScriptConfiguration scfg = General.MakeScriptConfiguration(ScriptFile(General.UserScriptsPath, slug), true);
			if(scfg == null)
			{
				General.ReplaceCompiler(info, oldinfo);
				RestoreFiles(slug, previous);
				return LOAD_FAILED;
			}
			General.ReplaceScriptConfig(key, scfg);
			SwapEditorConfig(oldscfg, scfg);
			General.Settings.CompilerPrograms.Remove(info.Name);
			General.WriteLogLine("Updated user compiler \"" + info.Name + "\" (" + spec.Program + ")");
			return null;
		}

		// The script key the open map compiles with, or null without a map
		internal static string MapScriptKey()
		{
			if(General.Map == null || General.Map.Options == null) return null;
			if(!string.IsNullOrEmpty(General.Map.Options.ScriptCompiler)) return General.Map.Options.ScriptCompiler;
			return General.Map.ConfigSettings != null ? General.Map.ConfigSettings.DefaultScriptCompiler : null;
		}

		// Deletes both files and every reference the session holds; refused while the open map uses it
		internal static string Remove(string slug)
		{
			string key = ScriptKey(slug);
			if(key == MapScriptKey()) return "The open map compiles its scripts with this compiler. Choose another script compiler in Map Options first.";
			CompilerInfo info = General.Compilers.Find(c => c.Name == CompilerName(slug));
			ScriptConfiguration scfg;
			General.ScriptConfigs.TryGetValue(key, out scfg);

			string scriptfile = ScriptFile(General.UserScriptsPath, slug);
			string basekey = "";
			if(File.Exists(scriptfile))
			{
				Configuration cfg = new Configuration(scriptfile, true);
				if(!cfg.ErrorResult) basekey = cfg.ReadSetting(KEY_BASEDON, "");
			}

			// The script cfg goes first: without it a leftover compiler cfg is harmless
			try
			{
				if(File.Exists(scriptfile)) File.Delete(scriptfile);
			}
			catch(Exception e)
			{
				return "Unable to delete the compiler files: " + e.Message;
			}
			string compilerfile = CompilerFile(General.UserCompilersPath, slug);
			try
			{
				if(File.Exists(compilerfile)) File.Delete(compilerfile);
			}
			catch(Exception e)
			{
				General.ErrorLogger.Add(ErrorType.Warning, "Unable to delete user compiler file \"" + compilerfile + "\": " + e.Message);
			}

			if(scfg != null)
			{
				ScriptConfiguration basecfg;
				if(!General.ScriptConfigs.TryGetValue(basekey, out basecfg)) basecfg = new ScriptConfiguration();
				SwapEditorConfig(scfg, basecfg);
				General.UnregisterScriptConfig(key);
			}
			if(info != null)
			{
				General.Settings.CompilerPrograms.Remove(info.Name);
				General.UnregisterCompiler(info);
			}
			foreach(ConfigurationInfo ci in General.Configs)
			{
				if(ci.ScriptCompilerOverride != key) continue;
				ci.ScriptCompilerOverride = "";
				ci.Changed = true;
			}
			General.WriteLogLine("Removed user compiler \"" + CompilerName(slug) + "\"");
			return null;
		}

		private static void SwapEditorConfig(ScriptConfiguration oldconfig, ScriptConfiguration newconfig)
		{
			if(General.Map != null && General.Map.IsScriptsWindowOpen)
				General.Map.ScriptEditor.Editor.ReplaceScriptConfig(oldconfig, newconfig);
		}

		#endregion
	}
}
