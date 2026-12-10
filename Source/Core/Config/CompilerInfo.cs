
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
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Compilers;

#endregion

namespace CodeImp.DoomBuilder.Config
{
	public sealed class CompilerInfo
	{
		#region ================== Constants
		
		#endregion
		
		#region ================== Variables
		
		private readonly string filename;
		private readonly string name;
		private readonly string programfile;
		private readonly string programinterface;
		private readonly string path;
		private readonly HashSet<string> files;
		private readonly bool isuser;
		private readonly string basecompiler;
		private readonly string includedir;

		#endregion
		
		#region ================== Properties

		public string FileName { get { return filename; } }
		public string Name { get { return name; } }
		public string Path { get { return path; } }
		public string ProgramFile { get { return ResolveProgram(name, programfile, General.Settings != null ? General.Settings.CompilerPrograms : null); } }
		public string DefaultProgramFile { get { return programfile; } }
		public string ProgramInterface { get { return programinterface; } }
		public HashSet<string> Files { get { return files; } }
		internal bool IsUser { get { return isuser; } }
		internal string BaseCompiler { get { return basecompiler; } }
		internal string IncludeDir { get { return includedir; } }

		#endregion
		
		#region ================== Constructor / Disposer
		
		// Constructor
		internal CompilerInfo(string filename, string name, string path, Configuration cfg) : this(filename, name, path, cfg, null) { }

		// A non-null loaded lookup marks a user compiler, whose header skip set is built from its base and include dir
		internal CompilerInfo(string filename, string name, string path, Configuration cfg, IDictionary<string, CompilerInfo> loaded)
		{
			General.WriteLogLine("Registered compiler configuration \"" + name + "\" from \"" + filename + "\"");
			
			// Initialize
			this.filename = filename;
			this.path = path;
			this.name = name;
			this.files = new HashSet<string>(StringComparer.OrdinalIgnoreCase); //mxd. List -> HashSet
			
			// Read program file and interface
			this.programfile = cfg.ReadSetting("compilers." + name + ".program", "");
			this.programinterface = cfg.ReadSetting("compilers." + name + ".interface", "");
			this.isuser = (loaded != null);
			if(isuser)
			{
				this.basecompiler = cfg.ReadSetting("compilers." + name + "." + UserCompilers.KEY_BASECOMPILER, "");
				this.includedir = cfg.ReadSetting("compilers." + name + "." + UserCompilers.KEY_INCLUDEDIR, "");
			}

			// Make list of files required
			IDictionary cfgfiles = cfg.ReadSetting("compilers." + name, new Hashtable());
			foreach(DictionaryEntry de in cfgfiles)
			{
				string key = de.Key.ToString();
				if(isuser && (key == UserCompilers.KEY_BASECOMPILER || key == UserCompilers.KEY_INCLUDEDIR)) continue;
				if(key != "interface" && key != "program")
				{
                    //mxd
                    string include = de.Value.ToString().Replace('\\', '/');
                    if (files.Contains(include))
						General.ErrorLogger.Add(ErrorType.Warning, "Include file \"" + de.Value + "\" is double defined in \"" + name + "\" compiler configuration");
					else
						files.Add(include);
				}
			}

			if(isuser)
			{
				CompilerInfo baseinfo = null;
				if(!string.IsNullOrEmpty(basecompiler) && !loaded.TryGetValue(basecompiler, out baseinfo))
					General.ErrorLogger.Add(ErrorType.Warning, "Base compiler \"" + basecompiler + "\" of user compiler \"" + name + "\" is not loaded; its header files are not skipped");
				if(!string.IsNullOrEmpty(includedir) && !System.IO.Directory.Exists(includedir))
					General.ErrorLogger.Add(ErrorType.Warning, "Include directory \"" + includedir + "\" of user compiler \"" + name + "\" does not exist");
				files.UnionWith(UserCompilers.BuildHeaderSet(baseinfo != null ? baseinfo.Files : null, includedir));
			}
		}
		
		#endregion
		
		#region ================== Methods
		
		// This creates the actual compiler interface
		internal Compiler Create()
		{
			return Compiler.Create(this);
		}

		// A usable override wins; an invalid path would make Path.Combine throw before the compiler's try
		internal static string ResolveProgram(string name, string shipped, IDictionary<string, string> overrides)
		{
			string program;
			if(overrides == null || name == null || !overrides.TryGetValue(name, out program) || string.IsNullOrEmpty(program)) return shipped;
			if(program.IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0) return shipped;
			return program;
		}
		
		#endregion
	}
}
