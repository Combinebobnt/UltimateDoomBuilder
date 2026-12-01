using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CodeImp.DoomBuilder.GZBuilder.Data;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Rendering;

namespace CodeImp.DoomBuilder.Data
{
	// The disk file each edited GLDEFS or shader file saves to, kept per map in the .dbs
	internal sealed class MaterialEditMapSettings
	{
		private const string KEY = "materialedits";
		private readonly Dictionary<MaterialSourceId, string> files = new Dictionary<MaterialSourceId, string>();

		internal int Count { get { return files.Count; } }

		// Virtual files are never mapped: every new buffer shares its id with older ones, whose file it would overwrite
		internal string GetFile(MaterialSourceId id)
		{
			string file;
			return !id.IsVirtual && files.TryGetValue(id, out file) ? file : null;
		}

		internal void SetFile(MaterialSourceId id, string file)
		{
			if(string.IsNullOrEmpty(file) || id.IsVirtual) files.Remove(id);
			else files[id] = file;
		}

		internal static MaterialEditMapSettings Read(Configuration cfg)
		{
			var settings = new MaterialEditMapSettings();
			var data = cfg.ReadSetting(KEY, new ListDictionary()) as IDictionary;
			if(data == null) return settings;
			foreach(DictionaryEntry edit in data)
			{
				var fields = edit.Value as IDictionary;
				if(fields == null) continue;
				string location = fields["location"] as string, path = fields["path"] as string, file = fields["file"] as string;
				int lump = fields["lump"] is int ? (int)fields["lump"] : -1;
				if(!string.IsNullOrEmpty(location) && !string.IsNullOrEmpty(path) && !string.IsNullOrEmpty(file))
					settings.SetFile(new MaterialSourceId(location, path, lump), file);
			}
			return settings;
		}

		internal void Write(Configuration cfg)
		{
			cfg.DeleteSetting(KEY);
			if(files.Count == 0) return;
			var data = new ListDictionary();
			int counter = 1;
			foreach(KeyValuePair<MaterialSourceId, string> pair in files.OrderBy(pair => pair.Key.ToString(), StringComparer.Ordinal))
			{
				var fields = new ListDictionary { { "location", pair.Key.Location }, { "path", pair.Key.Path }, { "lump", pair.Key.LumpIndex }, { "file", pair.Value } };
				data.Add("edit" + counter++, fields);
			}
			cfg.WriteSetting(KEY, data);
		}
	}

	// One open GLDEFS or shader file's edit: the editor text goes into the overlay store, which the preview reads
	internal sealed class MaterialEditState
	{
		private readonly MaterialOverlayStore store;

		internal MaterialSourceId Id { get; private set; }
		internal readonly MaterialSourceKind Kind;
		// The file as the loaded resources have it; null for a virtual file
		internal string LoadedText { get; private set; }
		// The disk file this edit was last saved to
		internal string SavedFile { get; private set; }

		internal MaterialEditState(MaterialOverlayStore store, MaterialSourceId id, MaterialSourceKind kind, string loadedtext, string text = null)
		{
			this.store = store;
			Id = id;
			Kind = kind;
			LoadedText = loadedtext;
			if(text != null) Edit(text);
		}

		private MaterialOverlay Overlay { get { return store.Get(Id); } }
		internal bool HasOverlay { get { return Overlay != null; } }
		internal bool HasPreview { get { return Overlay != null && Overlay.LastGood != null; } }
		// The text the editor starts with
		internal string Text { get { MaterialOverlay overlay = Overlay; return overlay != null && overlay.Current != null ? overlay.Current : (LoadedText ?? string.Empty); } }

		// Keeps the editor's text as the overlay's Current; text equal to the loaded file needs no overlay until one exists
		internal void Edit(string text)
		{
			if(Overlay == null && LoadedText != null && SameText(text, LoadedText)) return;
			store.GetOrAdd(Id, Kind).SetCurrent(text);
		}

		// The Linux text editor turns every line ending into CRLF, so the editor's copy of a file differs from it only there
		internal static bool SameText(string a, string b)
		{
			if(a == null || b == null) return a == b;
			return a == b || a.Replace("\r\n", "\n") == b.Replace("\r\n", "\n");
		}

		internal void MarkSaved(string file) { SavedFile = file; }

		// Where Save writes without asking: this tab's own last save for a virtual file, else the map's mapping
		internal string SaveTarget(MaterialEditMapSettings settings) { return Id.IsVirtual ? SavedFile : settings.GetFile(Id); }

		// After Reload Resources: picks up the file's new loaded text, or turns the edit virtual when the file is gone.
		// Returns true when it turned virtual.
		internal bool Rebind(Func<MaterialSourceId, string> loadtext)
		{
			if(Id.IsVirtual) return false;
			string text = loadtext(Id);
			if(text != null)
			{
				LoadedText = text;
				return false;
			}
			MaterialSourceId target = MaterialSourceId.Virtual(Id.Path);
			if(store.Get(target) != null) return false;
			MaterialOverlay overlay = Overlay;
			if(overlay != null)
			{
				MaterialOverlay moved = store.GetOrAdd(target, Kind);
				moved.SetCurrent(overlay.LastGood);
				moved.PromoteCurrent();
				moved.SetCurrent(overlay.Current);
				store.Remove(Id);
			}
			else
			{
				store.GetOrAdd(target, Kind).SetCurrent(LoadedText ?? string.Empty);
			}
			Id = target;
			LoadedText = null;
			return true;
		}

		// Whether an error item's file (reader location, path, lump) is this edit's file
		internal bool Matches(string location, string path, int lumpindex, Func<MaterialSourceId, DataReader> findreader)
		{
			if(lumpindex != Id.LumpIndex || !string.Equals(path, Id.Path, StringComparison.OrdinalIgnoreCase)) return false;
			if(location == Id.Location) return true;
			if(Id.IsVirtual) return false;
			DataReader reader = findreader(Id);
			return reader != null && reader.Location.location == location;
		}
	}

	internal static class MaterialEditing
	{
		private static readonly Regex lightfactortest = new Regex(@"#\s*(ifdef|ifndef|if|elif)\b[^\r\n]*\bDOOMLIGHTFACTOR\b", RegexOptions.Compiled);

		// Shaders that wrap their effect in a DOOMLIGHTFACTOR test take their other branch outside the Zandronum dialect
		internal static string PassthroughNotice(string text, UserShaderDialect dialect)
		{
			if(dialect != UserShaderDialect.UZDoom || text == null || !lightfactortest.IsMatch(text)) return null;
			return "Passthrough branch active under UZDoom: this shader tests DOOMLIGHTFACTOR, which only the Zandronum dialect defines";
		}

		// Why a disk file can't take a save, or null when it can
		internal static string SaveRefusal(string file, IEnumerable<DataLocation> resources)
		{
			string full = FullPath(file);
			if(full == null) return "\"" + file + "\" is not a valid file path.";
			foreach(DataLocation resource in resources)
				if(resource.type != DataLocation.RESOURCE_DIRECTORY && SamePath(FullPath(resource.location), full))
					return "\"" + file + "\" is a loaded resource archive. Save the edited file somewhere else and copy it into the archive yourself.";
			return null;
		}

		// The loaded directory resource a disk file is inside, or null
		internal static string DirectoryResourceHolding(string file, IEnumerable<DataLocation> resources)
		{
			string full = FullPath(file);
			if(full == null) return null;
			foreach(DataLocation resource in resources)
			{
				if(resource.type != DataLocation.RESOURCE_DIRECTORY) continue;
				string directory = FullPath(resource.location);
				if(directory == null) continue;
				directory = directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
				if(full.StartsWith(directory, Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) return resource.location;
			}
			return null;
		}

		// Writes text beside the file and swaps it in, so a failed write never truncates the old file
		// The editor's text with the loaded file's line endings (Environment.NewLine for a new file), since the Linux editor makes every one CRLF
		internal static string WithLineEndings(string text, string loadedtext)
		{
			string newline = loadedtext == null || !loadedtext.Contains("\n") ? Environment.NewLine : (loadedtext.Contains("\r\n") ? "\r\n" : "\n");
			string lf = text.Replace("\r\n", "\n");
			return newline == "\n" ? lf : lf.Replace("\n", newline);
		}

		internal static void WriteFile(string file, string text)
		{
			using(var swap = new SiblingFileSwap(file))
			{
				File.WriteAllBytes(swap.SiblingPath, new UTF8Encoding(false).GetBytes(text));
				swap.CopyMetadataFromTarget();
				swap.Swap();
			}
		}

		// A GLDEFS block binding a new shader to a target, and that shader's starting text
		internal static void NewMaterial(string name, MaterialTarget target, UserShaderDialect dialect, out string gldefs, out string shaderpath, out string shader)
		{
			string keyword = target == MaterialTarget.Flat ? "flat" : (target == MaterialTarget.Sprite ? "sprite" : "texture");
			string file = Regex.Replace(name.Contains("/") ? Path.GetFileNameWithoutExtension(name) : name, "[^A-Za-z0-9_-]", "_");
			shaderpath = "shaders/" + (file.Length > 0 ? file : "material") + ".fp";
			gldefs = "HardwareShader " + keyword + " \"" + name.Replace("\"", "") + "\"\n{\n\tShader \"" + shaderpath + "\"\n}\n";
			if(dialect == UserShaderDialect.Zandronum)
				shader = "vec4 Process(vec4 color)\n{\n\treturn getTexel(gl_TexCoord[0].st) * color;\n}\n";
			else
				shader = "void SetupMaterial(inout Material material)\n{\n\tmaterial.Base = getTexel(vTexCoord.st);\n\tmaterial.Normal = ApplyNormalMap(vTexCoord.st);\n}\n";
		}

		internal static string FullPath(string path)
		{
			if(string.IsNullOrEmpty(path)) return null;
			try { return Path.GetFullPath(path); }
			catch(Exception e) when(e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { return null; }
		}

		internal static bool SamePath(string a, string b)
		{
			return a != null && string.Equals(a, b, Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
		}
	}
}
