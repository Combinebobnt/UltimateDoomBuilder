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

		// Lump names the engines parse as GLDEFS on their own; any other GLDEFS file is reached only by #include
		private static readonly string[] rootlumps = { "GLDEFS", "DOOMDEFS", "HTICDEFS", "HEXNDEFS", "STRFDEFS", "CHEXDEFS" };

		// Shaders and included GLDEFS files keep their path, so the engine reads them in place of the loaded file (the
		// highest rank wins a shared path). Each root GLDEFS file becomes its own root lump, parsed after the originals in
		// rank order (container order, virtual files last). include drops overlays the test must not see.
		internal static List<Entry> Entries(IEnumerable<MaterialOverlay> overlays, Func<MaterialSourceId, int> rank, Func<MaterialOverlay, bool> include)
		{
			List<MaterialOverlay> good = overlays.Where(overlay => overlay.LastGood != null && include(overlay))
				.OrderBy(overlay => overlay.Id.IsVirtual ? int.MaxValue : rank(overlay.Id)).ThenBy(overlay => overlay.Id.LumpIndex)
				.ThenBy(overlay => overlay.Id.Path, StringComparer.OrdinalIgnoreCase).ToList();

			var bypath = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
			var roots = new List<Entry>();
			foreach(MaterialOverlay overlay in good)
			{
				if(overlay.Kind == MaterialSourceKind.Gldefs && IsRootLump(overlay.Id))
				{
					roots.Add(new Entry("gldefs.u" + (roots.Count + 1).ToString("000"), overlay.LastGood));
					continue;
				}
				string name = EntryPath(overlay.Id.Path);
				if(name != null) bypath[name] = new Entry(name, overlay.LastGood);
			}
			return bypath.Values.Concat(roots).ToList();
		}

		internal static bool IsRootLump(MaterialSourceId id)
		{
			if(id.IsVirtual) return true;
			if(id.Path.IndexOfAny(new[] { '/', '\\' }) != -1) return false;
			int dot = id.Path.IndexOf('.');
			string lump = (dot == -1 ? id.Path : id.Path.Substring(0, dot));
			return rootlumps.Contains(lump, StringComparer.OrdinalIgnoreCase);
		}

		// A relative archive path with forward slashes; null for a path no archive can hold
		internal static string EntryPath(string path)
		{
			if(string.IsNullOrEmpty(path)) return null;
			string name = path.Replace('\\', '/');
			if(name.StartsWith("/") || name.Contains(":") || name.Split('/').Any(part => part == ".." || part.Length == 0)) return null;
			return name;
		}

		internal static void Write(string filename, IEnumerable<Entry> entries)
		{
			try
			{
				using(FileStream file = File.Create(filename))
				using(IWriter writer = WriterFactory.Open(file, ArchiveType.Zip, new WriterOptions(CompressionType.Deflate)))
				{
					foreach(Entry entry in entries)
						using(var data = new MemoryStream(new UTF8Encoding(false).GetBytes(entry.Text)))
							writer.Write(entry.Name, data, DateTime.Now);
				}
			}
			catch
			{
				try { File.Delete(filename); } catch { }
				throw;
			}
		}

		// Writes the package and returns its path, or null when there is nothing to test
		internal static string Create(MaterialOverlayStore store, DataManager data, string temppath)
		{
			if(store == null || store.Count == 0 || data == null) return null;
			List<DataReader> containers = data.Containers.ToList();
			Func<MaterialSourceId, DataReader> container = id =>
			{
				DataReader reader = data.FindMaterialSourceReader(id);
				WADReader wad = reader as WADReader;
				return (wad != null && wad.ParentResource != null ? wad.ParentResource : reader);
			};
			List<Entry> entries = Entries(store.Overlays, id =>
			{
				DataReader parent = container(id);
				int index = containers.IndexOf(parent);
				// An embedded WAD loads after its parent's own files
				return (index == -1 ? int.MaxValue - 1 : index * 2 + (parent != data.FindMaterialSourceReader(id) ? 1 : 0));
			}, overlay =>
			{
				if(overlay.Id.IsVirtual) return true;
				DataReader reader = container(overlay.Id);
				if(reader != null && reader.Location.notfortesting) return false;
				// A shader the editor doesn't compile (a later resource or a virtual file has the path) stays out
				return overlay.Kind != MaterialSourceKind.Shader || data.MaterialShaderSourceId(overlay.Id.Path).Equals(overlay.Id);
			});
			if(entries.Count == 0) return null;
			string filename = General.MakeTempFilename(temppath, "pk3");
			Write(filename, entries);
			return filename;
		}
	}
}
