#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Linq;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.Data
{
	internal enum GeneratedEntryState { Current, Stale, SourceMissing, NotChecked }

	// What the manager knows about one entry right now
	internal sealed class GeneratedEntryStatus
	{
		internal GeneratedEntry Entry;
		internal GeneratedEntryState State;
		// Why it's stale, missing or not checked
		internal string Reason;
		// The entry's own check before MarkWaiting; WaitsOn names the in-pack entry it waits on, else null
		internal GeneratedEntryState OwnState;
		internal string WaitsOn;
		// The open map uses it, or its undo/redo history mentions it
		internal bool UsedByOpenMap;
		internal bool InHistory;
		internal bool UsedByRecipe;

		internal bool IsUnused { get { return Entry.Users.Count == 0 && !UsedByOpenMap && !InHistory && !UsedByRecipe; } }
	}

	// What one terrain refresh changed. Withheld: the candidates that had terrain to carry when Blocked stopped it.
	internal sealed class GeneratedTerrainRefresh
	{
		internal int Updated, Cleared;
		internal string Blocked;
		internal readonly HashSet<GeneratedEntry> Withheld = new HashSet<GeneratedEntry>();
	}

	// The TERRAIN floor mapping a generated flat carries from its base, decided the same way by every baker and by staleness
	internal static class GeneratedTerrain
	{
		// The flat whose mapping entry carries, or null when it carries none
		internal static string Base(GeneratedEntry entry)
		{
			if(entry.Light != null) return entry.Light.BaseKind == GeneratedEntryKind.Flat ? entry.Light.Base : null;
			bool aligned = entry.Kind == GeneratedEntryKind.Flat && entry.Recipe != null && entry.Recipe.SourceKind == GeneratedEntryKind.Flat;
			return aligned && entry.Recipe.Format == GeneratedOutputFormat.ZDoom ? entry.Recipe.SourceName : null;
		}

		// The terrain a copy of basename carries: the last TERRAIN floor mapping of a flat base, else empty
		internal static string For(Func<string, string> floorterrain, string basename, GeneratedEntryKind basekind)
		{
			if(basekind != GeneratedEntryKind.Flat || floorterrain == null) return string.Empty;
			string terrain = floorterrain(basename);
			if(string.IsNullOrEmpty(terrain)) return string.Empty;
			if(GeneratedManifest.IsValidTerrain(terrain)) return terrain;
			General.WriteLogLine("Generated textures: TERRAIN maps " + basename + " to a terrain name with a quote, backslash or line break; not carried.");
			return string.Empty;
		}

		// Whether an entry storing stored should take current. With no mod's floor mappings loaded (the mod left out),
		// a missing mapping proves nothing, so a stored terrain is kept.
		internal static bool Changes(string current, string stored, bool terrainloaded)
		{
			return !string.Equals(current, stored, StringComparison.Ordinal) && (current.Length > 0 || terrainloaded);
		}

		// Why no terrain can be carried, or null: the derived lump would collide with a texture or a lump of that name
		internal static string Block(GeneratedPack pack, GeneratedManifest manifest)
		{
			if(manifest.Find(GeneratedManifest.TERRAIN) != null) return "the pack has a texture named TERRAIN; rename it to carry terrain";
			if(pack != null && pack.HasUnownedLump(GeneratedManifest.TERRAIN)) return "the pack has a TERRAIN lump UDB doesn't own; move it to another resource to carry terrain";
			return null;
		}

		// The non-light entries a bake or regenerate on user's map may refresh: those user uses
		internal static List<GeneratedEntry> UsedBy(IEnumerable<GeneratedEntry> entries, GeneratedUser user)
		{
			return entries.Where(e => e != null && e.Light == null && e.Users.Contains(user)).ToList();
		}

		// Sets the terrain of each candidate whose base is loaded: a map opened without its mod mustn't clear terrain.
		// Callers pass only entries the open map's bake made or uses, so other maps' entries in a shared pack keep theirs.
		// made: names new in this bake, which don't count as updated or cleared.
		internal static GeneratedTerrainRefresh Refresh(GeneratedManifest manifest, GeneratedPack pack, IEnumerable<GeneratedEntry> candidates,
			ICollection<string> made, Func<string, string> floorterrain, Func<string, bool> baseloaded, bool terrainloaded)
		{
			GeneratedTerrainRefresh result = new GeneratedTerrainRefresh();
			string blocked = Block(pack, manifest);
			foreach(GeneratedEntry e in candidates)
			{
				string basename = Base(e);
				if(basename == null || !baseloaded(basename)) continue;
				string terrain = For(floorterrain, basename, GeneratedEntryKind.Flat);
				if(blocked != null)
				{
					if(terrain.Length > 0)
					{
						result.Blocked = blocked;
						result.Withheld.Add(e);
					}
					continue;
				}
				if(!Changes(terrain, e.Terrain, terrainloaded)) continue;
				if(made == null || !made.Contains(e.Name))
				{
					if(terrain.Length == 0) result.Cleared++;
					else result.Updated++;
				}
				e.Terrain = terrain;
			}
			return result;
		}
	}

	// Users, unused and stale entries of a generated pack's manifest
	internal static class GeneratedTexturesBookkeeping
	{
		#region ================== Users

		// Every texture and flat name the map shows, uppercase
		internal static HashSet<string> UsedNames(MapSet map)
		{
			HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			if(map == null) return names;
			foreach(Sector s in map.Sectors)
			{
				names.Add(s.FloorTexture);
				names.Add(s.CeilTexture);
			}
			foreach(Sidedef sd in map.Sidedefs)
			{
				names.Add(sd.HighTexture);
				names.Add(sd.MiddleTexture);
				names.Add(sd.LowTexture);
			}
			return names;
		}

		// Makes user a user of exactly the entries it uses; returns true when anything changed
		internal static bool SetUsers(GeneratedManifest manifest, GeneratedUser user, ICollection<string> used)
		{
			bool changed = false;
			foreach(GeneratedEntry entry in manifest.Entries)
			{
				if(used.Contains(entry.Name)) changed |= entry.AddUser(user);
				else changed |= entry.Users.Remove(user);
			}
			return changed;
		}

		// After a save into a file: user uses exactly the entries it shows, and its light records follow its surfaces.
		// history holds the entry names the undo history mentions. Returns true when anything changed.
		internal static bool UpdateAfterSave(GeneratedManifest manifest, GeneratedUser user, ICollection<string> used,
			IDictionary<string, List<LightBakeShown>> shown, ICollection<string> history)
		{
			bool changed = SetUsers(manifest, user, used);
			return UpdateLightRecords(manifest, user, shown, history) || changed;
		}

		// A shown surface with no record of user adopts a copy of another user's record of the same kind and geometry
		// (a Save As or a renamed file; the same map lump first). Then user's records whose surface no longer shows the
		// entry are dropped, unless undo can bring the name back. A record whose geometry matches no shown surface stays
		// while an unmatched surface of its kind does: it may be that surface, edited. Returns true on a change.
		internal static bool UpdateLightRecords(GeneratedManifest manifest, GeneratedUser user, IDictionary<string, List<LightBakeShown>> shown,
			ICollection<string> history)
		{
			bool changed = false;
			foreach(GeneratedEntry entry in manifest.Entries.Where(e => e.Light != null))
			{
				LightBakeRecords records = entry.Light.Records;
				List<LightBakeShown> surfaces;
				if(!shown.TryGetValue(entry.Name, out surfaces)) surfaces = new List<LightBakeShown>();

				// user's records pair with shown surfaces of the same kind and geometry, each record the first one left
				Dictionary<Tuple<LightBakeSurface, string>, int> supply = new Dictionary<Tuple<LightBakeSurface, string>, int>();
				foreach(LightBakeShown s in surfaces) Bump(supply, Key(s.Surface, s.Geometry));
				Dictionary<Tuple<LightBakeSurface, string>, int> paired = new Dictionary<Tuple<LightBakeSurface, string>, int>();
				List<LightBakeRecord> orphans = new List<LightBakeRecord>();
				foreach(LightBakeRecord record in records.Where(r => r.User.Equals(user)))
				{
					Tuple<LightBakeSurface, string> key = Key(record.Surface, record.Geometry);
					if(CountOf(paired, key) < CountOf(supply, key)) Bump(paired, key);
					else orphans.Add(record);
				}
				Dictionary<Tuple<LightBakeSurface, string>, int> seen = new Dictionary<Tuple<LightBakeSurface, string>, int>();
				List<LightBakeShown> unmatched = new List<LightBakeShown>();
				foreach(LightBakeShown s in surfaces)
				{
					Tuple<LightBakeSurface, string> key = Key(s.Surface, s.Geometry);
					if(Bump(seen, key) > CountOf(paired, key)) unmatched.Add(s);
				}

				// Each unmatched surface's donor: another user's record of its kind and geometry, the same map lump first
				Dictionary<Tuple<LightBakeSurface, string>, LightBakeRecord> donors = new Dictionary<Tuple<LightBakeSurface, string>, LightBakeRecord>();
				if(unmatched.Count > 0)
				{
					foreach(LightBakeRecord r in records.Where(r => !r.User.Equals(user)))
					{
						Tuple<LightBakeSurface, string> key = Key(r.Surface, r.Geometry);
						LightBakeRecord d;
						if(!donors.TryGetValue(key, out d) || (d.User.Map != user.Map && r.User.Map == user.Map)) donors[key] = r;
					}
				}
				HashSet<LightBakeSurface> left = new HashSet<LightBakeSurface>();
				for(int i = unmatched.Count - 1; i >= 0; i--)
				{
					LightBakeShown s = unmatched[i];
					LightBakeRecord other;
					if(!donors.TryGetValue(Key(s.Surface, s.Geometry), out other)) { left.Add(s.Surface); continue; }
					records.Add(other.CopyFor(user));
					changed = true;
				}
				if(history != null && history.Contains(entry.Name)) continue;
				changed |= records.RemoveAll(new HashSet<LightBakeRecord>(orphans.Where(r => !left.Contains(r.Surface)))) > 0;
			}
			return changed;
		}

		private static Tuple<LightBakeSurface, string> Key(LightBakeSurface surface, string geometry) { return Tuple.Create(surface, geometry); }

		private static int CountOf(Dictionary<Tuple<LightBakeSurface, string>, int> counts, Tuple<LightBakeSurface, string> key)
		{
			int n;
			return counts.TryGetValue(key, out n) ? n : 0;
		}

		// Adds one to key's count and returns the new count
		private static int Bump(Dictionary<Tuple<LightBakeSurface, string>, int> counts, Tuple<LightBakeSurface, string> key)
		{
			int n = CountOf(counts, key) + 1;
			counts[key] = n;
			return n;
		}

		#endregion

		#region ================== Remove Unused

		private static HashSet<string> Removable(IEnumerable<GeneratedEntry> entries, IEnumerable<string> requested)
		{
			var candidates = new HashSet<string>(requested, StringComparer.OrdinalIgnoreCase);
			var byname = entries.ToDictionary(e => e.Name, StringComparer.OrdinalIgnoreCase);
			var keep = new Stack<GeneratedEntry>(byname.Values.Where(e => !candidates.Contains(e.Name)));
			while(keep.Count > 0)
			{
				GeneratedEntry entry = keep.Pop();
				if(entry.Definition != null)
				{
					foreach(string layer in entry.LayerNames)
						if(byname.ContainsKey(layer) && candidates.Remove(layer)) keep.Push(byname[layer]);
				}
				else if(byname.ContainsKey(entry.Recipe.SourceName) && candidates.Remove(entry.Recipe.SourceName)) keep.Push(byname[entry.Recipe.SourceName]);
			}
			return candidates;
		}

		internal static void MarkDependencies(ICollection<GeneratedEntryStatus> statuses)
		{
			foreach(GeneratedEntryStatus status in statuses) status.UsedByRecipe = false;
			var free = Removable(statuses.Select(s => s.Entry), statuses.Where(s => s.IsUnused).Select(s => s.Entry.Name));
			foreach(GeneratedEntryStatus status in statuses) status.UsedByRecipe = status.IsUnused && !free.Contains(status.Entry.Name);
		}

		internal static List<GeneratedEntry> Unused(IEnumerable<GeneratedEntryStatus> statuses)
		{
			return statuses.Where(s => s.IsUnused).Select(s => s.Entry).ToList();
		}

		// Drops the entries and retires their names, so no later recipe gets them
		internal static void Remove(GeneratedManifest manifest, IEnumerable<string> names)
		{
			foreach(string name in Removable(manifest.Entries, names))
			{
				GeneratedEntry entry = manifest.Find(name);
				if(entry == null) continue;
				manifest.Entries.Remove(entry);
				manifest.Retired.Add(entry.Name);
			}
		}

		// Which of names appear in an undo snapshot's data. Its string table holds every name it records, so a
		// plain byte search over-reports at worst, which only keeps an entry.
		internal static void FindNames(byte[] data, IEnumerable<string> names, HashSet<string> found)
		{
			if(data == null) return;
			foreach(string name in names)
				if(!found.Contains(name) && Contains(data, name)) found.Add(name);
		}

		// Which of names an unfinished recording has written, from its serializer's string table
		internal static void FindNames(ICollection<string> strings, IEnumerable<string> names, HashSet<string> found)
		{
			if(strings == null) return;
			HashSet<string> upper = new HashSet<string>(strings, StringComparer.OrdinalIgnoreCase);
			foreach(string name in names)
				if(upper.Contains(name)) found.Add(name);
		}

		private static bool Contains(byte[] data, string name)
		{
			int n = name.Length;
			if(n == 0) return false;
			for(int i = 0; i + n <= data.Length; i++)
			{
				int k = 0;
				while(k < n && Upper(data[i + k]) == Upper((byte)name[k])) k++;
				if(k == n) return true;
			}
			return false;
		}

		private static byte Upper(byte b) { return b >= 'a' && b <= 'z' ? (byte)(b - 32) : b; }

		#endregion

		#region ================== Stale

		// sourcehash is the source's current hash, or null when it isn't loaded. rawsource: the source is a raw
		// Doom flat, whose indices are copied, so only a quantized bake depends on the palette. terrain: the
		// source's current TERRAIN mapping (GeneratedTerrain.For), or null when not checked.
		internal static GeneratedEntryState Staleness(GeneratedEntry entry, string sourcehash, bool rawsource, string palettehash, out string reason,
			string terrain = null, bool openmapuses = false, bool terrainblocked = false, bool terrainloaded = true)
		{
			reason = null;
			if(sourcehash == null)
			{
				reason = entry.Recipe.SourceName + " isn't loaded";
				return GeneratedEntryState.SourceMissing;
			}
			if(!string.Equals(sourcehash, entry.SourceHash, StringComparison.OrdinalIgnoreCase))
			{
				reason = entry.Recipe.SourceName + " changed";
				return GeneratedEntryState.Stale;
			}
			bool quantized = !rawsource && entry.Recipe.Format != GeneratedOutputFormat.ZDoom;
			if(quantized && !string.Equals(palettehash ?? string.Empty, entry.PaletteHash ?? string.Empty, StringComparison.OrdinalIgnoreCase))
			{
				reason = "the palette changed";
				return GeneratedEntryState.Stale;
			}
			// As for light entries, only the open map's own entries are refreshed, so only they go stale for terrain
			if(terrain != null && openmapuses && !terrainblocked && GeneratedTerrain.Base(entry) != null && GeneratedTerrain.Changes(terrain, entry.Terrain, terrainloaded))
			{
				reason = entry.Recipe.SourceName + " terrain changed";
				return GeneratedEntryState.Stale;
			}
			return GeneratedEntryState.Current;
		}

		// A flattened classic composite against its re-render: renderhash, or rendererror when it didn't render
		internal static GeneratedEntryState CompositeStaleness(GeneratedEntry entry, string renderhash, string rendererror, string palettehash, out string reason)
		{
			reason = null;
			if(rendererror != null)
			{
				reason = "layers don't render (" + rendererror + ")";
				return GeneratedEntryState.SourceMissing;
			}
			if(!string.Equals(palettehash ?? string.Empty, entry.PaletteHash ?? string.Empty, StringComparison.OrdinalIgnoreCase))
			{
				reason = "the palette changed";
				return GeneratedEntryState.Stale;
			}
			if(string.IsNullOrEmpty(entry.SourceHash) || !string.Equals(renderhash, entry.SourceHash, StringComparison.OrdinalIgnoreCase))
			{
				reason = "a layer image changed";
				return GeneratedEntryState.Stale;
			}
			return GeneratedEntryState.Current;
		}

		// A layer named like the composite resolves to its own previous lump
		internal static bool LayersItself(GeneratedEntry entry)
		{
			return entry.IsClassicComposite && entry.LayerNames.Contains(entry.Name, StringComparer.OrdinalIgnoreCase);
		}

		// In-pack entry name -> the entries built from it: classic composite layers and flat recipe sources
		internal static Dictionary<string, List<string>> Dependents(GeneratedManifest manifest)
		{
			var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			// Light entries never regenerate, so nothing waits on them
			foreach(GeneratedEntry entry in manifest.Entries.Where(e => e.Light == null && e.Kind != GeneratedEntryKind.LightPatch)) names[entry.Name] = entry.Name;
			var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
			foreach(GeneratedEntry entry in manifest.Entries)
			{
				IEnumerable<string> uses = entry.IsClassicComposite ? entry.LayerNames
					: entry.Kind == GeneratedEntryKind.Flat && entry.Light == null && entry.Definition == null ? new[] { entry.Recipe.SourceName } : new string[0];
				foreach(string layer in uses)
				{
					if(!names.TryGetValue(layer, out string used) || string.Equals(used, entry.Name, StringComparison.OrdinalIgnoreCase)) continue;
					if(!result.TryGetValue(used, out List<string> list)) result[used] = list = new List<string>();
					if(!list.Contains(entry.Name, StringComparer.OrdinalIgnoreCase)) list.Add(entry.Name);
				}
			}
			return result;
		}

		// names plus every entry built from them, transitively
		internal static HashSet<string> WithDependents(IEnumerable<string> names, Dictionary<string, List<string>> dependents)
		{
			var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var todo = new Queue<string>(names);
			while(todo.Count > 0)
			{
				string name = todo.Dequeue();
				if(!result.Add(name)) continue;
				if(dependents.TryGetValue(name, out List<string> list)) foreach(string d in list) todo.Enqueue(d);
			}
			return result;
		}

		// A Current entry built (transitively) from a missing entry becomes SourceMissing, else from a stale one Stale,
		// naming the nearest such entry. Sets OwnState from State first.
		internal static void MarkWaiting(ICollection<GeneratedEntryStatus> statuses, Dictionary<string, List<string>> dependents)
		{
			var byname = statuses.ToDictionary(s => s.Entry.Name, StringComparer.OrdinalIgnoreCase);
			var upstream = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
			foreach(var pair in dependents)
				foreach(string d in pair.Value)
				{
					if(!upstream.TryGetValue(d, out List<string> list)) upstream[d] = list = new List<string>();
					list.Add(pair.Key);
				}
			foreach(GeneratedEntryStatus status in statuses) { status.OwnState = status.State; status.WaitsOn = null; }
			foreach(GeneratedEntryStatus status in statuses)
			{
				if(status.OwnState != GeneratedEntryState.Current) continue;
				string missing = null, stale = null;
				var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { status.Entry.Name };
				var todo = new Queue<string>();
				if(upstream.TryGetValue(status.Entry.Name, out List<string> first)) foreach(string u in first) todo.Enqueue(u);
				while(todo.Count > 0 && missing == null)
				{
					string name = todo.Dequeue();
					if(!seen.Add(name) || !byname.TryGetValue(name, out GeneratedEntryStatus up)) continue;
					if(up.OwnState == GeneratedEntryState.SourceMissing) missing = name;
					else if(up.OwnState == GeneratedEntryState.Stale && stale == null) stale = name;
					if(upstream.TryGetValue(name, out List<string> next)) foreach(string u in next) todo.Enqueue(u);
				}
				string waits = missing ?? stale;
				if(waits == null) continue;
				status.State = missing != null ? GeneratedEntryState.SourceMissing : GeneratedEntryState.Stale;
				status.WaitsOn = byname[waits].Entry.Name;
				status.Reason = "waits on " + status.WaitsOn;
			}
		}

		// found: the base as it resolves now, or null with baserefusal. Only the open map's shown surfaces are checked:
		// stale with no record of user for their geometry, a record whose mapping differs, or one baked from other light sources.
		internal static GeneratedEntryState LightStaleness(GeneratedEntry entry, LightBakeBase found, string baserefusal,
			ICollection<LightBakeShown> shown, GeneratedUser user, string currentsources, out string reason, bool terrainblocked = false,
			bool terrainloaded = true)
		{
			reason = null;
			GeneratedLight light = entry.Light;
			if(found == null)
			{
				bool missing = baserefusal == null || baserefusal == LightBakeBases.Missing;
				reason = light.Base + (missing ? " isn't loaded" : " can't be a base now (" + baserefusal + ")");
				return missing ? GeneratedEntryState.SourceMissing : GeneratedEntryState.Stale;
			}
			if(!string.Equals(found.Hash, light.BaseHash, StringComparison.OrdinalIgnoreCase))
			{
				reason = light.Base + " changed";
				return GeneratedEntryState.Stale;
			}
			if(!string.Equals(found.Shader ?? string.Empty, light.Shader, StringComparison.OrdinalIgnoreCase)
				|| (found.Shader != null && (found.ShaderSpace != light.ShaderSpace || found.ShaderSpeed != light.ShaderSpeed)))
			{
				reason = light.Base + " shader changed";
				return GeneratedEntryState.Stale;
			}
			// Only a bake of a map using the entry refreshes its terrain, so other maps' entries never go stale for it
			if(!terrainblocked && entry.Users.Contains(user) && GeneratedTerrain.Changes(found.Terrain, entry.Terrain, terrainloaded))
			{
				reason = light.Base + " terrain changed";
				return GeneratedEntryState.Stale;
			}
			int moved = 0, realigned = 0, relit = 0;
			foreach(LightBakeShown s in shown ?? new LightBakeShown[0])
			{
				LightBakeRecord record = LightBakeRestore.Find(entry, user, s.Surface, s.Geometry);
				if(record == null) moved++;
				else
				{
					if(s.Mapping != null && record.Mapping != s.Mapping) realigned++;
					if(LightBakeSourceHash.Differs(record, currentsources)) relit++;
				}
			}
			List<string> parts = new List<string>();
			if(moved > 0) parts.Add(moved + " surface(s) moved or reshaped");
			if(realigned > 0) parts.Add(realigned + " surface(s) realigned");
			if(relit > 0) parts.Add(relit + " surface(s) lit by changed light sources");
			if(parts.Count == 0) return GeneratedEntryState.Current;
			reason = string.Join(", ", parts);
			return GeneratedEntryState.Stale;
		}

		// The recipe as text for the list: "rotated 90, mirrored, offset 13,0"
		internal static string DescribeRecipe(GeneratedRecipe recipe)
		{
			List<string> parts = new List<string>();
			if(recipe.Orientation.Rotation != 0) parts.Add("turned " + (recipe.Orientation.Rotation * 90));
			if(recipe.Orientation.Mirror) parts.Add("mirrored");
			if(recipe.OffsetX != 0 || recipe.OffsetY != 0) parts.Add("offset " + recipe.OffsetX + "," + recipe.OffsetY);
			if(parts.Count == 0) parts.Add("copy");
			return string.Join(", ", parts) + " (" + GeneratedFormats.Name(recipe.Format) + ")";
		}

		internal static string DescribeUsers(GeneratedEntry entry, GeneratedUser openmap)
		{
			return string.Join("; ", entry.Users.Select(u => System.IO.Path.GetFileName(u.File) + ":" + u.Map + (u.Equals(openmap) ? " (this map)" : "")));
		}

		#endregion
	}
}
