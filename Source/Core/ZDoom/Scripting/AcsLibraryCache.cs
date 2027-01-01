#region ================== Namespaces

using System;
using System.Collections.Generic;

#endregion

namespace CodeImp.DoomBuilder.ZDoom.Scripting
{
	// One reader's answer for a library lump: not found, or found with its parsed module (null when unreadable)
	internal sealed class AcsLibraryLookup
	{
		internal static readonly AcsLibraryLookup NotFound = new AcsLibraryLookup(false, null);

		internal readonly bool Found;
		internal readonly AcsObjectScripts Module;

		internal AcsLibraryLookup(bool found, AcsObjectScripts module)
		{
			Found = found;
			Module = module;
		}

		internal static AcsLibraryLookup FromData(byte[] data)
		{
			return (data == null ? NotFound : new AcsLibraryLookup(true, AcsObjectReader.Read(data, true)));
		}
	}

	// Parsed ACS libraries, LOADACS names and .acs file lists per resource reader, and the map's last BEHAVIOR, kept across reloads.
	// A reader is keyed by its serial, so a rebuilt reader asks again; an entry also stores the lump filter key it
	// was read under. Parsed modules are shared, never modified. No editor state, so tests drive it directly.
	internal sealed class AcsLibraryCache
	{
		private sealed class Entry<T>
		{
			internal string FilterKey;
			internal T Value;
		}

		private readonly Dictionary<long, Dictionary<string, Entry<AcsLibraryLookup>>> libraries = new Dictionary<long, Dictionary<string, Entry<AcsLibraryLookup>>>();
		private readonly Dictionary<long, Entry<List<string>>> loadacs = new Dictionary<long, Entry<List<string>>>();
		private readonly Dictionary<long, Entry<string[]>> acsfiles = new Dictionary<long, Entry<string[]>>();
		private byte[] behaviorbytes;
		private AcsObjectScripts behavior;

		// An exception from read propagates and caches nothing
		internal AcsLibraryLookup Resolve(long serial, string filterkey, string lump, Func<byte[]> read)
		{
			Dictionary<string, Entry<AcsLibraryLookup>> lumps;
			if(!libraries.TryGetValue(serial, out lumps))
			{
				lumps = new Dictionary<string, Entry<AcsLibraryLookup>>(StringComparer.Ordinal);
				libraries.Add(serial, lumps);
			}

			Entry<AcsLibraryLookup> entry;
			if(lumps.TryGetValue(lump, out entry) && entry.FilterKey == filterkey) return entry.Value;

			AcsLibraryLookup result = AcsLibraryLookup.FromData(read());
			lumps[lump] = new Entry<AcsLibraryLookup> { FilterKey = filterkey, Value = result };
			return result;
		}

		// A reader's LOADACS names; callers must not modify the returned list
		internal List<string> LoadAcsNames(long serial, string filterkey, Func<List<string>> read)
		{
			Entry<List<string>> entry;
			if(loadacs.TryGetValue(serial, out entry) && entry.FilterKey == filterkey) return entry.Value;

			List<string> names = read();
			loadacs[serial] = new Entry<List<string>> { FilterKey = filterkey, Value = names };
			return names;
		}

		// A reader's .acs source file list; callers must not modify the returned array
		internal string[] AcsFiles(long serial, string filterkey, Func<string[]> read)
		{
			Entry<string[]> entry;
			if(acsfiles.TryGetValue(serial, out entry) && entry.FilterKey == filterkey) return entry.Value;

			string[] files = read();
			acsfiles[serial] = new Entry<string[]> { FilterKey = filterkey, Value = files };
			return files;
		}

		// The map's BEHAVIOR parsed (null when unreadable), reused while its bytes stay the same
		internal AcsObjectScripts Behavior(byte[] bytes)
		{
			if(behaviorbytes != null && SameBytes(behaviorbytes, bytes)) return behavior;
			behavior = AcsObjectReader.Read(bytes);
			behaviorbytes = bytes;
			return behavior;
		}

		// Drops the entries of readers no longer loaded
		internal void Prune(IEnumerable<long> live)
		{
			HashSet<long> keep = new HashSet<long>(live);
			foreach(long serial in new List<long>(libraries.Keys))
				if(!keep.Contains(serial)) libraries.Remove(serial);
			foreach(long serial in new List<long>(loadacs.Keys))
				if(!keep.Contains(serial)) loadacs.Remove(serial);
			foreach(long serial in new List<long>(acsfiles.Keys))
				if(!keep.Contains(serial)) acsfiles.Remove(serial);
		}

		private static bool SameBytes(byte[] a, byte[] b)
		{
			if(a.Length != b.Length) return false;
			for(int i = 0; i < a.Length; i++)
				if(a[i] != b[i]) return false;
			return true;
		}
	}
}
