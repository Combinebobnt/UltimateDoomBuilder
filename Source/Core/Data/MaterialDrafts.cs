using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CodeImp.DoomBuilder.IO;

namespace CodeImp.DoomBuilder.Data
{
	// One unsaved material file's text, as mirrored to disk so a crash doesn't lose it
	internal sealed class MaterialDraft
	{
		internal readonly MaterialSourceId Id;
		internal readonly MaterialSourceKind Kind;
		internal readonly string Text;

		internal MaterialDraft(MaterialSourceId id, MaterialSourceKind kind, string text)
		{
			Id = id;
			Kind = kind;
			Text = text ?? string.Empty;
		}
	}

	// Per-map folders of unsaved material edits under <root>/<map key>/: an index file plus one text file per draft
	internal static class MaterialDrafts
	{
		internal const string FOLDER = "material-drafts";
		private const string INDEX = "drafts.cfg";
		private const string DRAFT_PREFIX = "draft";
		private const string DRAFT_EXT = ".txt";

		internal static string DefaultRoot { get { return Path.Combine(General.SettingsPath, FOLDER); } }

		// Readable and filesystem-safe; the hash keeps two maps of the same names in different files apart.
		// entry is the map's path inside an archive, or null.
		internal static string MapKey(string mappath, string entry, string levelname)
		{
			string full = Path.GetFullPath(mappath);
			string name = Path.GetFileNameWithoutExtension(string.IsNullOrEmpty(entry) ? full : entry.Replace('\\', '/').Split('/').Last());
			return Safe(name) + "_" + Safe(levelname) + "_" + Hash(full + "\n" + (entry ?? string.Empty) + "\n" + (levelname ?? string.Empty));
		}

		private static string Hash(string text)
		{
			using(SHA1 sha = SHA1.Create())
				return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(text)).Take(4).Select(b => b.ToString("x2")));
		}

		private static string Safe(string name)
		{
			string safe = Regex.Replace(name ?? string.Empty, "[^A-Za-z0-9_-]", "_");
			return safe.Length > 40 ? safe.Substring(0, 40) : safe;
		}

		// The map's drafts; an entry whose text file is missing is skipped
		internal static List<MaterialDraft> Read(string root, string key)
		{
			var drafts = new List<MaterialDraft>();
			string folder = Path.Combine(root, key);
			string index = Path.Combine(folder, INDEX);
			if(!File.Exists(index)) return drafts;

			var cfg = new Configuration();
			if(!cfg.LoadConfiguration(index)) return drafts;
			var entries = cfg.ReadSetting("drafts", new ListDictionary()) as IDictionary;
			if(entries == null) return drafts;
			// The parser doesn't keep the written order
			foreach(DictionaryEntry entry in entries.Cast<DictionaryEntry>().OrderBy(e => DraftNumber(e.Key as string)))
			{
				var fields = entry.Value as IDictionary;
				if(fields == null) continue;
				string location = fields["location"] as string, path = fields["path"] as string, file = fields["file"] as string, kind = fields["kind"] as string;
				int lump = fields["lump"] is int ? (int)fields["lump"] : -1;
				if(string.IsNullOrEmpty(location) || string.IsNullOrEmpty(path) || string.IsNullOrEmpty(file) || file != Path.GetFileName(file)) continue;
				string textfile = Path.Combine(folder, file);
				if(!File.Exists(textfile)) continue;
				MaterialSourceKind k = kind == "shader" ? MaterialSourceKind.Shader : MaterialSourceKind.Gldefs;
				drafts.Add(new MaterialDraft(new MaterialSourceId(location, path, lump), k, File.ReadAllText(textfile, Encoding.UTF8)));
			}
			return drafts;
		}

		private static int DraftNumber(string key)
		{
			int number;
			return key != null && key.StartsWith(DRAFT_PREFIX, StringComparison.Ordinal) && int.TryParse(key.Substring(DRAFT_PREFIX.Length), out number) ? number : int.MaxValue;
		}

		// Replaces the map's drafts with these; none deletes the folder
		internal static void Write(string root, string key, string mappath, string levelname, ICollection<MaterialDraft> drafts)
		{
			string folder = Path.Combine(root, key);
			if(drafts.Count == 0)
			{
				Delete(root, key);
				return;
			}

			Directory.CreateDirectory(folder);
			var cfg = new Configuration();
			cfg.WriteSetting("map", mappath ?? string.Empty);
			cfg.WriteSetting("level", levelname ?? string.Empty);
			var entries = new ListDictionary();
			var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			int counter = 1;
			foreach(MaterialDraft draft in drafts)
			{
				// Named by content, so an index left by a failed write never pairs a file with another file's text
				string file = DRAFT_PREFIX + counter + "-" + Hash(draft.Id + "\n" + draft.Text) + DRAFT_EXT;
				MaterialEditing.WriteFile(Path.Combine(folder, file), draft.Text);
				written.Add(file);
				entries.Add(DRAFT_PREFIX + counter++, new ListDictionary {
					{ "location", draft.Id.Location }, { "path", draft.Id.Path }, { "lump", draft.Id.LumpIndex },
					{ "kind", draft.Kind == MaterialSourceKind.Shader ? "shader" : "gldefs" }, { "file", file } });
			}
			cfg.WriteSetting("drafts", entries);
			MaterialEditing.WriteFile(Path.Combine(folder, INDEX), cfg.OutputConfiguration("\n"));

			// Text files from an earlier, longer set
			foreach(string stale in Directory.GetFiles(folder, DRAFT_PREFIX + "*" + DRAFT_EXT))
				if(!written.Contains(Path.GetFileName(stale))) File.Delete(stale);
		}

		// Removes the map's drafts and their folder; anything else found in it stays
		internal static void Delete(string root, string key)
		{
			string folder = Path.Combine(root, key);
			if(!Directory.Exists(folder)) return;
			string index = Path.Combine(folder, INDEX);
			if(File.Exists(index)) File.Delete(index);
			foreach(string file in Directory.GetFiles(folder, DRAFT_PREFIX + "*" + DRAFT_EXT)) File.Delete(file);
			if(!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
		}
	}
}
