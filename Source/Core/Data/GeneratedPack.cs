#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CodeImp.DoomBuilder.IO;

#endregion

namespace CodeImp.DoomBuilder.Data
{
	internal enum GeneratedNamespace { Flats, Patches, Global }

	// The map's generated texture pack, kept in its .dbs under generatedtextures
	internal sealed class GeneratedTexturesMapSettings
	{
		private const string KEY = "generatedtextures";

		internal string PackPath;

		internal static GeneratedTexturesMapSettings Read(Configuration cfg)
		{
			string path = cfg.ReadSetting(KEY + ".pack", string.Empty);
			return new GeneratedTexturesMapSettings { PackPath = string.IsNullOrEmpty(path) ? null : path };
		}

		internal void Write(Configuration cfg)
		{
			cfg.DeleteSetting(KEY);
			if(!string.IsNullOrEmpty(PackPath)) cfg.WriteSetting(KEY + ".pack", PackPath);
		}

		// Puts the pack last in the map's resources, so its lumps win; returns false when it already was
		internal static bool AppendPackResource(DataLocationList resources, string pack)
		{
			string full = MaterialEditing.FullPath(pack);
			if(full == null) throw new ArgumentException("\"" + pack + "\" is not a valid file path.");
			int index = resources.FindIndex(r => r.type != DataLocation.RESOURCE_DIRECTORY && MaterialEditing.SamePath(MaterialEditing.FullPath(r.location), full));
			if(index >= 0 && index == resources.Count - 1) return false;

			// A pack the user already listed keeps its options, not-for-testing included
			DataLocation location = new DataLocation(DataLocation.RESOURCE_WAD, full, false, false, false, null);
			if(index >= 0)
			{
				location = resources[index];
				resources.RemoveAt(index);
			}
			resources.Add(location);
			return true;
		}

		internal static void MoveListedPackLast(DataLocationList resources, string pack, string mapPath = null)
		{
			string full = MaterialEditing.FullPath(pack);
			if(full == null) return;
			int index = resources.FindIndex(r => r.type == DataLocation.RESOURCE_WAD && MaterialEditing.SamePath(MaterialEditing.FullPath(r.location), full));
			if(index < 0) return;
			DataLocation resource = resources[index];
			resources.RemoveAt(index);
			string map = MaterialEditing.FullPath(mapPath);
			int last = resources.FindIndex(r => r.type == DataLocation.RESOURCE_WAD && MaterialEditing.SamePath(MaterialEditing.FullPath(r.location), map));
			resources.Insert(last < 0 ? resources.Count : last, resource);
		}
	}

	// A lump the pack writes: new, or replacing one the manifest already owns
	internal sealed class GeneratedLump
	{
		internal readonly string Name;
		internal readonly GeneratedNamespace Namespace;
		internal readonly byte[] Data;

		internal GeneratedLump(string name, GeneratedNamespace ns, byte[] data)
		{
			Name = name.ToUpperInvariant();
			Namespace = ns;
			Data = data;
		}
	}

	// The WAD UDB writes generated flats, patches and TEXTURES into. UDB only rewrites the lumps its
	// UDBGEN manifest lists; every other lump keeps its data byte for byte (its name as WAD normalizes it) and stays taken.
	internal sealed class GeneratedPack
	{
		#region ================== Constants

		internal const string DEFAULT_SUFFIX = "_udbgen.wad";
		internal const int MAX_COUNTER = 36 * 36 - 1;
		internal const string LIGHT_TEXTURE_PREFIX = "LB", LIGHT_PATCH_PREFIX = "LP";
		internal const int LIGHT_COUNTER_DIGITS = 6;
		internal const int MAX_LIGHT_COUNTER = int.MaxValue - 1; // below 36^6, so 6 digits always fit
		private const string DIGITS = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
		private const string NAME_CHARS = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-[]";
		private static readonly string[] FLAT_MARKERS = { "FF_START", "FF_END" };
		private static readonly string[] PATCH_MARKERS = { "PP_START", "PP_END" };

		#endregion

		#region ================== Properties

		internal string Path { get; private set; }
		internal bool Exists { get; private set; }
		internal GeneratedManifest Manifest { get; private set; }
		// Why UDB won't write this file, or null when it will
		internal string ReadOnlyReason { get; private set; }
		internal bool IsWritable { get { return ReadOnlyReason == null; } }

		private readonly HashSet<string> lumpnames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		// The manifest text as opened, so a write can tell when someone else changed the file since
		private string openedmanifest;

		#endregion

		#region ================== Constructor

		private GeneratedPack(string path)
		{
			Path = System.IO.Path.GetFullPath(path);
		}

		// Reads the pack if it exists. A file UDB doesn't own, or a manifest version it doesn't know, opens read-only.
		internal static GeneratedPack Open(string path)
		{
			GeneratedPack pack = new GeneratedPack(path);
			if(!File.Exists(pack.Path))
			{
				pack.Manifest = new GeneratedManifest();
				return pack;
			}

			pack.Exists = true;
			try
			{
				pack.ReadLumps();
			}
			catch(FormatException e)
			{
				pack.Manifest = new GeneratedManifest();
				pack.ReadOnlyReason = "\"" + pack.Path + "\" has a damaged " + GeneratedManifest.LUMP_NAME + " lump: " + e.Message;
			}
			catch(Exception e) when(e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is OverflowException)
			{
				pack.Manifest = new GeneratedManifest();
				pack.ReadOnlyReason = "\"" + pack.Path + "\" can't be read as a WAD (" + e.Message + ").";
			}
			return pack;
		}

		#endregion

		#region ================== Targets

		// <map file stem>_udbgen.wad beside the map file, or beside the archive a map is inside
		internal static string DefaultPath(string mapfile)
		{
			if(string.IsNullOrEmpty(mapfile)) return null;
			string directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(mapfile));
			return System.IO.Path.Combine(directory, System.IO.Path.GetFileNameWithoutExtension(mapfile) + DEFAULT_SUFFIX);
		}

		// Why a file can't be the map's pack, or null when it can. currentpack is the pack the map already uses.
		internal static string TargetRefusal(string file, string mapfile, string currentpack, IEnumerable<DataLocation> resources)
		{
			string full = MaterialEditing.FullPath(file);
			if(full == null) return "\"" + file + "\" is not a valid file path.";
			if(!string.Equals(System.IO.Path.GetExtension(full), ".wad", StringComparison.OrdinalIgnoreCase))
				return "The generated texture pack must be a .wad file.";
			if(MaterialEditing.SamePath(MaterialEditing.FullPath(mapfile), full))
				return "\"" + file + "\" is the map's own file. Choose a separate file for generated textures.";

			string current = MaterialEditing.FullPath(currentpack);
			foreach(DataLocation resource in resources)
			{
				if(resource.type == DataLocation.RESOURCE_DIRECTORY) continue;
				string location = MaterialEditing.FullPath(resource.location);
				if(MaterialEditing.SamePath(location, full) && !MaterialEditing.SamePath(location, current))
					return "\"" + file + "\" is a loaded resource. UDB only writes generated textures to a file it owns.";
			}

			string directory = MaterialEditing.DirectoryResourceHolding(full, resources);
			if(directory != null)
				return "\"" + file + "\" is inside the loaded directory resource \"" + directory + "\", which would load it a second time. Choose a file outside it.";

#if MONO_WINFORMS
			try
			{
				string target = PhysicalPath(full);
				if(target != PhysicalPath(file)) return "Use the unambiguous pack path \"" + target + "\".";
				if(target == PhysicalPath(mapfile))
					return "\"" + file + "\" is the map's own file. Choose a separate file for generated textures.";
				if(current != full && target == PhysicalPath(currentpack))
					return "Use the registered pack path \"" + currentpack + "\", not an alias of it.";
				foreach(DataLocation resource in resources)
				{
					string location = MaterialEditing.FullPath(resource.location);
					string real = PhysicalPath(resource.location);
					if(real == null) continue;
					if(resource.type == DataLocation.RESOURCE_DIRECTORY)
					{
						if(target == real || target.StartsWith(real.TrimEnd('/') + "/", StringComparison.Ordinal))
							return "\"" + file + "\" is inside the loaded directory resource \"" + resource.location + "\".";
					}
					else if(target == real && (full != location || full != current))
						return "\"" + file + "\" is a loaded resource at \"" + resource.location + "\". Choose another file.";
				}
				Mono.Unix.Native.Stat st;
				if(Mono.Unix.Native.Syscall.stat(target, out st) == 0 && st.st_nlink > 1)
					return "\"" + file + "\" has multiple hard links. Choose a separate file for generated textures.";
			}
			catch(Exception e) when(e is IOException || e is UnauthorizedAccessException || e is DllNotFoundException || e is EntryPointNotFoundException)
			{
				return "Cannot verify the generated pack path: " + e.Message;
			}
#endif
			return null;
		}

#if MONO_WINFORMS
		[System.Runtime.InteropServices.DllImport("libc", SetLastError = true)]
		private static extern IntPtr realpath(string path, IntPtr buffer);
		[System.Runtime.InteropServices.DllImport("libc")]
		private static extern void free(IntPtr buffer);

		// Resolve the deepest existing ancestor for new files. A dangling link is not a free name.
		private static string PhysicalPath(string path)
		{
			if(string.IsNullOrEmpty(path)) return null;
			var missing = new Stack<string>();
			string existing = System.IO.Path.Combine(Environment.CurrentDirectory, path);
			IntPtr buffer;
			while((buffer = realpath(existing, IntPtr.Zero)) == IntPtr.Zero)
			{
				Mono.Unix.Native.Stat st;
				if(System.Runtime.InteropServices.Marshal.GetLastWin32Error() != (int)Mono.Unix.Native.Errno.ENOENT || Mono.Unix.Native.Syscall.lstat(existing, out st) == 0)
					throw new IOException("Cannot resolve \"" + existing + "\".");
				missing.Push(System.IO.Path.GetFileName(existing));
				existing = System.IO.Path.GetDirectoryName(existing);
			}
			string real;
			try { real = System.Runtime.InteropServices.Marshal.PtrToStringAnsi(buffer); }
			finally { free(buffer); }
			while(missing.Count > 0) real = System.IO.Path.Combine(real, missing.Pop());
			return real;
		}
#endif

		#endregion

		#region ================== Names

		internal static bool IsValidName(string name)
		{
			if(string.IsNullOrEmpty(name) || name.Length > 8 || GeneratedManifest.IsReservedName(name)) return false;
			foreach(char c in name) if(NAME_CHARS.IndexOf(c) < 0) return false;
			return true;
		}

		// Up to 5 letters and digits of the source's name
		internal static string NamePrefix(string sourcename)
		{
			string name = sourcename ?? string.Empty;
			int slash = name.LastIndexOfAny(new[] { '/', '\\' });
			if(slash >= 0) name = name.Substring(slash + 1);
			int dot = name.IndexOf('.');
			if(dot > 0) name = name.Substring(0, dot);
			StringBuilder prefix = new StringBuilder(5);
			foreach(char c in name.ToUpperInvariant())
			{
				if((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) prefix.Append(c);
				if(prefix.Length == 5) break;
			}
			return prefix.Length > 0 ? prefix.ToString() : "GEN";
		}

		internal static string Counter(int value)
		{
			if(value < 0 || value > MAX_COUNTER) throw new ArgumentOutOfRangeException("value");
			return DIGITS[value / 36].ToString() + DIGITS[value % 36];
		}

		// Free for this recipe: no loaded resource has it (vanilla looks flats up across all lumps), no other pack
		// lump has it, and the manifest holds it under no other recipe and hasn't retired it.
		internal bool IsNameFree(string name, GeneratedRecipe recipe, Func<string, bool> takenelsewhere)
		{
			if(!IsValidName(name)) return false;
			if(Manifest.Retired.Contains(name)) return false;
			GeneratedEntry entry = Manifest.Find(name);
			if(entry != null) return recipe != null && recipe.Equals(entry.Recipe);
			if(GeneratedManifest.IsDerivedLumpName(name) || ClassicComposite.TableNames.Contains(name)) return false;
			if(lumpnames.Contains(name)) return false;
			return takenelsewhere == null || !takenelsewhere(name);
		}

		// A lump the pack holds that its manifest doesn't own, which a write taking that name over refuses
		internal bool HasUnownedLump(string name)
		{
			return lumpnames.Contains(name) && !Manifest.OwnedLumps.Contains(name, StringComparer.OrdinalIgnoreCase);
		}

		// PREFIX_NN with a base-36 counter from 01; null when every counter is taken
		internal string AllocateName(string sourcename, GeneratedRecipe recipe, Func<string, bool> takenelsewhere)
		{
			string prefix = NamePrefix(sourcename) + "_";
			for(int i = 1; i <= MAX_COUNTER; i++)
			{
				string name = prefix + Counter(i);
				if(Manifest.Find(name) == null && IsNameFree(name, recipe, takenelsewhere)) return name;
			}
			return null;
		}

		// LBxxxxxx and LPxxxxxx with the same base-36 counter, both free; the counter to continue from, or -1 when none is left.
		// Callers allocating several pairs pass the returned counter back so each search starts where the last ended.
		internal int AllocateLightNames(int start, Func<string, bool> takenelsewhere, out string texture, out string patch)
		{
			for(int i = Math.Max(1, start); i <= MAX_LIGHT_COUNTER; i++)
			{
				texture = LIGHT_TEXTURE_PREFIX + LightCounter(i);
				patch = LIGHT_PATCH_PREFIX + LightCounter(i);
				if(IsNameFree(texture, null, takenelsewhere) && IsNameFree(patch, null, takenelsewhere)) return i + 1;
			}
			texture = patch = null;
			return -1;
		}

		internal static string LightCounter(int value)
		{
			if(value < 0 || value > MAX_LIGHT_COUNTER) throw new ArgumentOutOfRangeException("value");
			char[] digits = new char[LIGHT_COUNTER_DIGITS];
			for(int i = digits.Length - 1; i >= 0; i--, value /= 36) digits[i] = DIGITS[value % 36];
			return new string(digits);
		}

		// Why a typed name can't hold this recipe, or null when it can
		internal string NameRefusal(string name, GeneratedRecipe recipe, Func<string, bool> takenelsewhere)
		{
			string upper = (name ?? string.Empty).ToUpperInvariant();
			if(!IsValidName(upper)) return "A lump name is 1 to 8 letters, digits or _ - [ ].";
			if(Manifest.Retired.Contains(upper)) return upper + " belonged to a removed generated texture and isn't reused.";
			GeneratedEntry entry = Manifest.Find(upper);
			if(entry != null && !entry.Recipe.Equals(recipe)) return upper + " is already a different generated texture.";
			if(entry == null && !IsNameFree(upper, recipe, takenelsewhere)) return upper + " is already used by a loaded resource or the pack.";
			return null;
		}

		#endregion

		#region ================== Writing

		internal string PrepareComposite(string name, string definition, string previousDefinition, Func<string, bool> taken, out GeneratedManifest manifest,
			GeneratedOutputFormat format = GeneratedOutputFormat.ZDoom)
		{
			manifest = null;
			if(!IsWritable) return ReadOnlyReason;
			name = (name ?? string.Empty).ToUpperInvariant();
			if(!IsValidName(name) || GeneratedManifest.IsDerivedLumpName(name) || name == "-") return "Choose a valid, non-reserved texture name (1 to 8 characters).";
			if(previousDefinition == null)
			{
				string refusal = NameRefusal(name, null, taken);
				if(refusal != null) return refusal;
			}
			else
			{
				GeneratedEntry old = Manifest.Find(name);
				if(old == null || old.Kind != GeneratedEntryKind.Composite || old.Definition != previousDefinition)
					return name + " was removed or changed since it was opened. Reopen the composite before editing it.";
				if(old.Light != null) return name + " is a light-baked texture. Bake or restore it instead of editing it.";
				if(old.Recipe.Format != format) return "Open the composite in its original output format before editing it.";
			}
			if(format != GeneratedOutputFormat.ZDoom && lumpnames.Contains(GeneratedManifest.TEXTURES))
				return "Choose a pack without a TEXTURES lump for classic composites.";
			if(format == GeneratedOutputFormat.ZDoom && Manifest.Entries.Any(e => e.IsClassicComposite))
				return "Choose a separate pack for ZDoom composites; this pack contains classic composites.";
			if(lumpnames.Contains(GeneratedManifest.TEXTURES) && !Manifest.SharedLumps.Contains(GeneratedManifest.TEXTURES))
				return "The pack already contains a TEXTURES lump not owned by the composite editor.";

			manifest = GeneratedManifest.Parse(Manifest.ToText());
			GeneratedEntry entry = manifest.Find(name);
			if(entry == null)
			{
				entry = new GeneratedEntry { Name = name, Kind = GeneratedEntryKind.Composite,
					Recipe = GeneratedRecipe.Stored(name, GeneratedEntryKind.Composite, FlatOrientation.Identity, 0, 0, format) };
				manifest.Entries.Add(entry);
			}
			try { entry.Definition = definition; }
			catch(FormatException e) { manifest = null; return e.Message; }
			if(entry.IsClassicWall)
			{
				string foreign = ClassicComposite.TableNames.FirstOrDefault(n => lumpnames.Contains(n) && !Manifest.ClassicTables.ContainsKey(n));
				if(foreign != null) return "The pack already contains " + foreign + " and UDB does not own it. Choose a different pack.";
			}
			if(previousDefinition != null && entry.IsClassicComposite && Manifest.Find(name).IsClassicWall != entry.IsClassicWall)
				return "A saved classic composite cannot switch between wall and flat. Save a new composite instead.";
			return null;
		}

		// Writes the manifest plus the changed lumps beside the pack and swaps it in. Owned lumps keep their place,
		// new ones go at the end of their namespace, and entries the new manifest dropped lose their lump.
		internal void Write(GeneratedManifest manifest, IEnumerable<GeneratedLump> changed)
		{
			if(!IsWritable) throw new InvalidOperationException(ReadOnlyReason);
			if(manifest == null || !manifest.IsKnownVersion) throw new ArgumentException("Only a current manifest can be written.");
			GeneratedPack current = Open(Path);
			if(current.Exists != Exists || !current.IsWritable || current.openedmanifest != openedmanifest || !current.lumpnames.SetEquals(lumpnames))
				throw new IOException("\"" + Path + "\" changed on disk since it was opened. Try again.");
			var oldowned = new HashSet<string>(current.Manifest.OwnedLumps, StringComparer.OrdinalIgnoreCase);
			var newowned = new HashSet<string>(manifest.OwnedLumps, StringComparer.OrdinalIgnoreCase);
			Dictionary<string, GeneratedLump> lumps = new Dictionary<string, GeneratedLump>(StringComparer.OrdinalIgnoreCase);
			foreach(GeneratedLump lump in changed ?? new GeneratedLump[0])
			{
				if(!newowned.Contains(lump.Name) || (GeneratedManifest.IsDerivedLumpName(lump.Name) && manifest.SharedLumps.Contains(lump.Name)))
					throw new ArgumentException(lump.Name + " is not a physical entry in the manifest.");
				if(manifest.ClassicTables.TryGetValue(lump.Name, out var table)
					&& (lump.Namespace != GeneratedNamespace.Global || GeneratedManifest.Sha256(lump.Data) != table.CopyHash))
					throw new ArgumentException(lump.Name + " does not match its recorded copy.");
				lumps[lump.Name] = lump;
			}

			foreach(KeyValuePair<string, byte[]> derived in manifest.DerivedLumps)
				lumps.Add(derived.Key, new GeneratedLump(derived.Key, GeneratedNamespace.Global, derived.Value));
			foreach(string name in newowned)
			{
				if(lumpnames.Contains(name) && !oldowned.Contains(name) && GeneratedManifest.IsDerivedLumpName(name))
					throw new ArgumentException("The pack already contains a " + name + " lump not owned by UDB.");
				if(lumpnames.Contains(name) && !oldowned.Contains(name)) throw new ArgumentException(name + " is a lump UDB doesn't own.");
				if(!lumps.ContainsKey(name) && !oldowned.Contains(name)) throw new ArgumentException(name + " has no lump to write.");
				if(!lumps.ContainsKey(name) && manifest.ClassicTables.TryGetValue(name, out var table)
					&& (!current.Manifest.ClassicTables.TryGetValue(name, out var oldTable) || table.CopyHash != oldTable.CopyHash))
					throw new ArgumentException(name + " has no updated table to write.");
			}
			if(manifest.ClassicTables.Count > 0)
				foreach(string name in ClassicComposite.TableNames)
					if(lumpnames.Contains(name) && !current.Manifest.ClassicTables.ContainsKey(name))
						throw new ArgumentException(name + " is a lump UDB doesn't own.");
			if(manifest.Entries.Any(e => e.Definition != null && !e.IsClassicComposite && lumpnames.Contains(e.Name))) throw new ArgumentException("A composite name is already a lump in the pack.");

			string manifesttext = manifest.ToText();
			GeneratedManifest snapshot = GeneratedManifest.Parse(manifesttext);
			byte[] manifestdata = Encoding.UTF8.GetBytes(manifesttext);
			HashSet<string> newnames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			using(WadSaveTransaction transaction = new WadSaveTransaction(Path, null))
			{
				WAD target = transaction.Wad;
				Insert(target, GeneratedManifest.LUMP_NAME, manifestdata);

				HashSet<string> written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				if(Exists)
				{
					using(WAD source = new WAD(Path, true))
					{
						int flatend = LastRangeEnd(source, FLAT_MARKERS), patchend = LastRangeEnd(source, PATCH_MARKERS);
						for(int i = 0; i < source.Lumps.Count; i++)
						{
							if(i == flatend) InsertNew(target, lumps, written, GeneratedNamespace.Flats);
							if(i == patchend) InsertNew(target, lumps, written, GeneratedNamespace.Patches);

							Lump lump = source.Lumps[i];
							if(lump.Name == GeneratedManifest.LUMP_NAME) continue;
							bool owned = oldowned.Contains(lump.Name);
							GeneratedLump replacement;
							if(owned && lumps.TryGetValue(lump.Name, out replacement) && written.Add(lump.Name))
							{
								Insert(target, lump.Name, replacement.Data);
							}
							else if(!owned || (newowned.Contains(lump.Name) && written.Add(lump.Name)))
							{
								Lump copy = target.Insert(lump.Name, target.Lumps.Count, lump.Length, false);
								lump.CopyTo(copy);
							}
						}
						if(flatend < 0) InsertRange(target, lumps, written, GeneratedNamespace.Flats, FLAT_MARKERS);
						if(patchend < 0) InsertRange(target, lumps, written, GeneratedNamespace.Patches, PATCH_MARKERS);
					}
				}
				else
				{
					InsertRange(target, lumps, written, GeneratedNamespace.Flats, FLAT_MARKERS);
					InsertRange(target, lumps, written, GeneratedNamespace.Patches, PATCH_MARKERS);
				}
				InsertNew(target, lumps, written, GeneratedNamespace.Global);

				target.WriteHeaders();
				foreach(Lump lump in target.Lumps)
					if(lump.Name != GeneratedManifest.LUMP_NAME) newnames.Add(lump.Name);
				transaction.Seal();
				if(Exists) transaction.Swap();
				else File.Move(transaction.SiblingPath, Path); // Create only: never replace a file that appeared during the write.
			}

			// The new file is what this pack now is. Nothing reads it back after the swap.
			Exists = true;
			Manifest = snapshot;
			lumpnames.Clear();
			lumpnames.UnionWith(newnames);
			openedmanifest = manifesttext;
		}

		private static void InsertNew(WAD target, Dictionary<string, GeneratedLump> lumps, HashSet<string> written, GeneratedNamespace ns)
		{
			foreach(GeneratedLump lump in lumps.Values.Where(l => l.Namespace == ns).OrderBy(l => l.Name, StringComparer.Ordinal))
				if(written.Add(lump.Name)) Insert(target, lump.Name, lump.Data);
		}

		private static void InsertRange(WAD target, Dictionary<string, GeneratedLump> lumps, HashSet<string> written, GeneratedNamespace ns, string[] markers)
		{
			if(!lumps.Values.Any(l => l.Namespace == ns && !written.Contains(l.Name))) return;
			Insert(target, markers[0], new byte[0]);
			InsertNew(target, lumps, written, ns);
			Insert(target, markers[1], new byte[0]);
		}

		private static void Insert(WAD target, string name, byte[] data)
		{
			Lump lump = target.Insert(name, target.Lumps.Count, data.Length, false);
			lump.Stream.Write(data, 0, data.Length);
		}

		// The index of the end marker of the last start..end range, or -1
		private static int LastRangeEnd(WAD wad, string[] markers)
		{
			int start = wad.FindLastLumpIndex(markers[0]);
			if(start < 0) return -1;
			return wad.FindLumpIndex(markers[1], start + 1);
		}

		// WAD trusts the header, so a foreign file could ask it for a huge directory
		private static void CheckHeader(string path)
		{
			using(FileStream file = File.OpenRead(path))
			{
				byte[] header = new byte[12];
				if(file.Length < 12 || file.Read(header, 0, 12) != 12) throw new IOException("the file is too short");
				string magic = Encoding.ASCII.GetString(header, 0, 4);
				if(magic != "PWAD" && magic != "IWAD") throw new IOException("no WAD header");
				long count = BitConverter.ToInt32(header, 4), directory = BitConverter.ToInt32(header, 8);
				if(count < 0 || directory < 0 || directory + count * 16 > file.Length) throw new IOException("the lump directory is outside the file");

				// Each lump too, or reading one would allocate whatever length it claims
				byte[] entries = new byte[count * 16];
				file.Seek(directory, SeekOrigin.Begin);
				if(file.Read(entries, 0, entries.Length) != entries.Length) throw new IOException("the lump directory is cut short");
				for(int i = 0; i < count; i++)
				{
					long offset = BitConverter.ToInt32(entries, i * 16), length = BitConverter.ToInt32(entries, i * 16 + 4);
					if(length < 0 || (length > 0 && (offset < 12 || offset + length > file.Length))) throw new IOException("lump " + i + " is outside the file");
				}
			}
		}

		private void ReadLumps()
		{
			CheckHeader(Path);
			using(WAD wad = new WAD(Path, true))
			{
				var duplicates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				foreach(Lump lump in wad.Lumps)
				{
					if(lump.Name == GeneratedManifest.LUMP_NAME)
					{
						if(openedmanifest != null) throw new IOException("More than one " + GeneratedManifest.LUMP_NAME + " lump.");
						using(BinaryReader reader = new BinaryReader(lump.GetSafeStream())) openedmanifest = Encoding.UTF8.GetString(reader.ReadBytes(lump.Length));
					}
					else
					{
						if(!lumpnames.Add(lump.Name)) duplicates.Add(lump.Name);
					}
				}
				Manifest = openedmanifest == null ? new GeneratedManifest() : GeneratedManifest.Parse(openedmanifest);
				if(openedmanifest == null) ReadOnlyReason = "\"" + Path + "\" has no UDBGEN lump, so UDB didn't make it. Choose another file.";
				else if(!Manifest.IsKnownVersion) ReadOnlyReason = "\"" + Path + "\" has an unsupported UDBGEN version " + Manifest.Version + ".";
				else
				{
					foreach(string name in Manifest.OwnedLumps)
					{
						if(!lumpnames.Contains(name)) { ReadOnlyReason = name + " was removed outside UDB."; return; }
						if(duplicates.Contains(name)) { ReadOnlyReason = name + " appears more than once; ownership is ambiguous."; return; }
					}
					foreach(KeyValuePair<string, byte[]> derived in Manifest.DerivedLumps)
					{
						Lump lump = wad.Lumps[wad.FindLumpIndex(derived.Key)];
						using(BinaryReader reader = new BinaryReader(lump.GetSafeStream()))
							if(derived.Value.Length != lump.Length || !reader.ReadBytes(lump.Length).SequenceEqual(derived.Value))
							{
								ReadOnlyReason = "The owned " + derived.Key + " lump was changed outside UDB.";
								return;
							}
					}
					foreach(var table in Manifest.ClassicTables)
					{
						Lump lump = wad.FindLump(table.Key);
						using(var reader = new BinaryReader(lump.GetSafeStream()))
							if(GeneratedManifest.Sha256(reader.ReadBytes(lump.Length)) != table.Value.CopyHash)
							{
								ReadOnlyReason = "The owned " + table.Key + " lump was changed outside UDB.";
								return;
							}
					}
				}
			}
		}

		#endregion
	}
}
