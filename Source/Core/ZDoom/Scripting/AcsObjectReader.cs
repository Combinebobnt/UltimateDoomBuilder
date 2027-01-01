#region ================== Namespaces

using System.Collections.Generic;
using System.Text;
using CodeImp.DoomBuilder.GZBuilder.Data;

#endregion

namespace CodeImp.DoomBuilder.ZDoom.Scripting
{
	// Script numbers and names read from a compiled ACS object (BEHAVIOR)
	internal sealed class AcsObjectScripts
	{
		internal string Format; // "ACS0", "ACSe", "ACSE", "bare ACSe" or "bare ACSE"
		internal List<ScriptItem> Named = new List<ScriptItem>();
		internal List<ScriptItem> Numbered = new List<ScriptItem>();
		internal bool Complete = true; // False when a chunk, directory entry or name had to be skipped
		internal List<string> Libraries = new List<string>(); // The LOAD chunk's names (the compiled #imports)
	}

	// Reads the script directory (SPTR) and script names (SNAM) of an ACS object, as the engines' loaders do.
	// Bad input never throws: an unreadable entry is skipped, a chunk running past the end stops the walk.
	internal static class AcsObjectReader
	{
		// Null when the data isn't an ACS object or its script directory can't be found
		internal static AcsObjectScripts Read(byte[] data) { return Read(data, false); }

		// A library's scripts are marked as included, so lists show them after the map's own
		internal static AcsObjectScripts Read(byte[] data, bool islibrary)
		{
			if(data == null || data.Length < 8 || data[0] != 'A' || data[1] != 'C' || data[2] != 'S') return null;

			long dirofs = Int32(data, 4);
			AcsObjectScripts result = new AcsObjectScripts();
			long chunkstart, chunkend;
			int entrysize;

			if(data[3] == 0)
			{
				if(dirofs >= 24 && dirofs <= data.Length && (Tag(data, dirofs - 4) == "ACSe" || Tag(data, dirofs - 4) == "ACSE"))
				{
					// Enhanced object behind an old-format header: chunks run from the pointer before the tag up to it
					result.Format = Tag(data, dirofs - 4);
					chunkstart = Int32(data, dirofs - 8);
					chunkend = dirofs - 8;
					entrysize = 8;
				}
				else
				{
					if(dirofs < 8 || dirofs + 4 > data.Length) return null;
					result.Format = "ACS0";
					ReadOldDirectory(data, dirofs, result, islibrary);
					return result;
				}
			}
			else if(data[3] == 'E' || data[3] == 'e')
			{
				result.Format = "bare ACS" + (char)data[3];
				chunkstart = dirofs;
				chunkend = data.Length;
				entrysize = 12;
			}
			else
			{
				return null;
			}

			if(chunkstart < 8 || chunkstart > chunkend) return null;

			// Find the first SPTR, SNAM and LOAD chunks
			long sptr = -1, sptrsize = 0, snam = -1, snamsize = 0, load = -1, loadsize = 0;
			long pos = chunkstart;
			while(pos + 8 <= chunkend)
			{
				string tag = Tag(data, pos);
				long size = Int32(data, pos + 4);
				if(size < 0 || pos + 8 + size > chunkend) { result.Complete = false; break; }
				if(tag == "SPTR" && sptr == -1) { sptr = pos + 8; sptrsize = size; }
				else if(tag == "SNAM" && snam == -1) { snam = pos + 8; snamsize = size; }
				else if(tag == "LOAD" && load == -1) { load = pos + 8; loadsize = size; }
				pos += 8 + size;
			}

			if(load != -1) ReadLibraries(data, load, loadsize, result.Libraries);
			if(sptr == -1) return result; // A valid object with no scripts
			string[] names = (snam == -1 ? new string[0] : ReadNames(data, snam, snamsize));

			long count = sptrsize / entrysize;
			for(long i = 0; i < count; i++)
			{
				int number = (short)(data[sptr + i * entrysize] | (data[sptr + i * entrysize + 1] << 8));
				if(number < 0)
				{
					// A named script: its number is -1 - its index in SNAM
					int index = -number - 1;
					if(index < names.Length && names[index] != null)
						result.Named.Add(new ScriptItem(names[index], new List<string>(), -1, islibrary, false));
					else
						result.Complete = false;
				}
				else
				{
					result.Numbered.Add(NumberedItem(number, islibrary));
				}
			}

			return result;
		}

		// Old Hexen directory: count, then (number, address, argc) per script; type is number / 1000
		private static void ReadOldDirectory(byte[] data, long dirofs, AcsObjectScripts result, bool islibrary)
		{
			long count = Int32(data, dirofs);
			if(count < 0) { result.Complete = false; return; }
			long fit = (data.Length - dirofs - 4) / 12;
			if(count > fit) { result.Complete = false; count = fit; }
			for(long i = 0; i < count; i++)
				result.Numbered.Add(NumberedItem((int)(Int32(data, dirofs + 4 + i * 12) % 1000), islibrary));
		}

		// LOAD body: NUL-separated library names; a last name with no NUL runs to the chunk end
		private static void ReadLibraries(byte[] data, long body, long size, List<string> libraries)
		{
			StringBuilder name = new StringBuilder();
			for(long c = body; c <= body + size; c++)
			{
				if(c == body + size || data[c] == 0)
				{
					if(name.Length > 0) libraries.Add(name.ToString());
					name.Clear();
				}
				else
				{
					name.Append((char)data[c]);
				}
			}
		}

		// SNAM body: count, count offsets from the body start, NUL-terminated names. Null for an unreadable name.
		private static string[] ReadNames(byte[] data, long body, long size)
		{
			if(size < 4) return new string[0];
			long count = Int32(data, body);
			if(count < 0) return new string[0];
			if(count > (size - 4) / 4) count = (size - 4) / 4;

			string[] names = new string[count];
			for(long i = 0; i < count; i++)
			{
				long offset = Int32(data, body + 4 + i * 4);
				if(offset < 0 || offset >= size) continue;
				long end = body + offset;
				while(end < body + size && data[end] != 0) end++;
				if(end == body + size) continue; // No terminating NUL

				// Latin-1: each byte is its own character, as the engines take the name's bytes
				StringBuilder name = new StringBuilder((int)(end - body - offset));
				for(long c = body + offset; c < end; c++) name.Append((char)data[c]);
				names[i] = name.ToString();
			}
			return names;
		}

		private static ScriptItem NumberedItem(int number, bool islibrary)
		{
			return new ScriptItem(number, "Script " + number, new List<string>(), -1, islibrary, false, false);
		}

		// Callers check that the 4 bytes are inside the data
		private static long Int32(byte[] data, long pos)
		{
			return data[pos] | (data[pos + 1] << 8) | (data[pos + 2] << 16) | (data[pos + 3] << 24);
		}

		private static string Tag(byte[] data, long pos)
		{
			return new string(new[] { (char)data[pos], (char)data[pos + 1], (char)data[pos + 2], (char)data[pos + 3] });
		}
	}
}
