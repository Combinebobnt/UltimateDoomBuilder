using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SharpCompress.Common;
using SharpCompress.Writers;

namespace CodeImp.DoomBuilder.Data
{
	// The last good material edits as a pk3 loaded after every resource, so Test Map runs them unsaved
	internal static class MaterialTestPackage
	{
		internal sealed class Entry
		{
			internal readonly string Name;
			internal readonly string Text;
			internal Entry(string name, string text) { Name = name; Text = text; }
		}

		// Shaders keep their path so they replace the loaded file; each GLDEFS file becomes its own root GLDEFS lump,
		// parsed after the originals, ordered by rank (container order, virtual files last)
		internal static List<Entry> Entries(IEnumerable<MaterialOverlay> overlays, Func<MaterialSourceId, int> rank)
		{
			var entries = new List<Entry>();
			var good = overlays.Where(overlay => overlay.LastGood != null).ToList();
			var shaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach(MaterialOverlay overlay in good.Where(overlay => overlay.Kind == MaterialSourceKind.Shader).OrderBy(overlay => overlay.Id.IsVirtual ? 1 : 0))
			{
				string name = EntryPath(overlay.Id.Path);
				if(name != null && shaders.Add(name)) entries.Add(new Entry(name, overlay.LastGood));
			}

			int count = 0;
			foreach(MaterialOverlay overlay in good.Where(overlay => overlay.Kind == MaterialSourceKind.Gldefs)
				.OrderBy(overlay => overlay.Id.IsVirtual ? int.MaxValue : rank(overlay.Id)).ThenBy(overlay => overlay.Id.ToString(), StringComparer.OrdinalIgnoreCase))
				entries.Add(new Entry("gldefs.u" + (++count).ToString("00"), overlay.LastGood));
			return entries;
		}

		// A relative archive path with forward slashes; null for a path no archive can hold
		internal static string EntryPath(string path)
		{
			if(string.IsNullOrEmpty(path)) return null;
			string name = path.Replace('\\', '/').TrimStart('/');
			if(name.Length == 0 || name.Contains(":") || name.Split('/').Any(part => part == "..")) return null;
			return name;
		}

		internal static void Write(string filename, IEnumerable<Entry> entries)
		{
			using(FileStream file = File.Create(filename))
			using(IWriter writer = WriterFactory.Open(file, ArchiveType.Zip, new WriterOptions(CompressionType.Deflate)))
			{
				foreach(Entry entry in entries)
					using(var data = new MemoryStream(new UTF8Encoding(false).GetBytes(entry.Text)))
						writer.Write(entry.Name, data, DateTime.Now);
			}
		}

		// Writes the package and returns its path, or null when there is nothing to test
		internal static string Create(MaterialOverlayStore store, DataManager data, string temppath)
		{
			if(store == null || store.Count == 0) return null;
			List<DataReader> containers = data != null ? data.Containers.ToList() : new List<DataReader>();
			List<Entry> entries = Entries(store.Overlays, id =>
			{
				DataReader reader = data != null ? data.FindMaterialSourceReader(id) : null;
				int index = reader == null ? -1 : containers.IndexOf(reader);
				if(index == -1 && reader is WADReader && ((WADReader)reader).ParentResource != null) index = containers.IndexOf(((WADReader)reader).ParentResource);
				return index == -1 ? int.MaxValue - 1 : index;
			});
			if(entries.Count == 0) return null;
			string filename = General.MakeTempFilename(temppath, "pk3");
			Write(filename, entries);
			return filename;
		}
	}
}
