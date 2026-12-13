using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using CodeImp.DoomBuilder.IO;

namespace CodeImp.DoomBuilder.Editing
{
	// The prefab files last inserted or saved, most recent first. Program-wide, in the program configuration:
	// recentprefabs { file0 = "..."; file1 = "..."; }
	public sealed class RecentPrefabs
	{
		public const int CAPACITY = 9;
		public const string SETTING = "recentprefabs";
		private const string KEY_PREFIX = "file";

		private readonly List<string> entries = new List<string>();
		private readonly ReadOnlyCollection<string> view;

		public IList<string> Entries { get { return view; } }
		public string First { get { return entries.Count > 0 ? entries[0] : null; } }

		public RecentPrefabs()
		{
			view = entries.AsReadOnly();
		}

		private int IndexOf(string path)
		{
			return entries.FindIndex(e => string.Equals(e, path, StringComparison.OrdinalIgnoreCase));
		}

		public void Add(string path)
		{
			if(string.IsNullOrEmpty(path)) return;
			Remove(path);
			entries.Insert(0, path);
			if(entries.Count > CAPACITY) entries.RemoveRange(CAPACITY, entries.Count - CAPACITY);
		}

		public void Remove(string path)
		{
			int index = (path != null) ? IndexOf(path) : -1;
			if(index >= 0) entries.RemoveAt(index);
		}

		// Reads file0, file1, ... up to the first missing key; replaces the contents
		public void Read(Configuration config)
		{
			entries.Clear();
			IDictionary block = config.ReadSettingObject(SETTING, null) as IDictionary;
			if(block == null) return;
			for(int i = 0; block.Contains(KEY_PREFIX + i.ToString(CultureInfo.InvariantCulture)); i++)
			{
				string path = block[KEY_PREFIX + i.ToString(CultureInfo.InvariantCulture)] as string;
				if(string.IsNullOrEmpty(path) || IndexOf(path) >= 0) continue;
				if(entries.Count == CAPACITY) break;
				entries.Add(path);
			}
		}

		public void Write(Configuration config)
		{
			config.DeleteSetting(SETTING);
			if(entries.Count == 0) return;
			ListDictionary block = new ListDictionary();
			for(int i = 0; i < entries.Count; i++) block.Add(KEY_PREFIX + i.ToString(CultureInfo.InvariantCulture), entries[i]);
			config.WriteSetting(SETTING, block);
		}

		// File names without extension; names that repeat get their folder: "door (castle)"
		public static List<string> Labels(IList<string> paths)
		{
			List<string> names = new List<string>();
			foreach(string path in paths) names.Add(NamePart(path, false));
			List<string> result = new List<string>();
			for(int i = 0; i < names.Count; i++)
			{
				string folder = NamePart(paths[i], true);
				bool repeats = names.FindAll(n => string.Equals(n, names[i], StringComparison.OrdinalIgnoreCase)).Count > 1;
				result.Add(repeats && !string.IsNullOrEmpty(folder) ? names[i] + " (" + folder + ")" : names[i]);
			}
			return result;
		}

		// A hand-edited path can hold characters the Path methods refuse
		private static string NamePart(string path, bool folder)
		{
			try
			{
				if(folder) return Path.GetFileName(Path.GetDirectoryName(path) ?? "");
				string name = Path.GetFileNameWithoutExtension(path);
				return string.IsNullOrEmpty(name) ? path : name;
			}
			catch(ArgumentException)
			{
				return folder ? "" : path;
			}
		}
	}
}
