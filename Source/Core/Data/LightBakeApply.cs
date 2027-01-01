using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Types;
using CodeImp.DoomBuilder.ZDoom;

namespace CodeImp.DoomBuilder.Data
{
	// The UDMF fields and flag a light bake owns on a plane or sidedef, and the record that keeps their old values
	internal static class LightBakeFields
	{
		internal const string NoFakeContrast = "nofakecontrast";
		// Zandronum reads no tier light, so a baked sidedef drops them along with its own
		private static readonly string[] sidedef = { "light", "lightabsolute", "light_top", "light_mid", "light_bottom",
			"lightabsolute_top", "lightabsolute_mid", "lightabsolute_bottom" };

		internal static IList<string> Sidedef { get { return sidedef; } }
		internal static string[] Plane(bool ceiling) { return ceiling ? new[] { "lightceiling", "lightceilingabsolute" } : new[] { "lightfloor", "lightfloorabsolute" }; }

		internal static void Capture(LightBakeRecord record, UniFields fields, IEnumerable<string> keys)
		{
			foreach(string key in keys)
			{
				UniValue value;
				if(fields != null && fields.TryGetValue(key, out value) && value.Value != null)
					record.Fields[key] = value.Value is float ? (double)(float)value.Value : value.Value;
				else record.Absent.Add(key);
			}
		}

		internal static void CaptureSidedef(LightBakeRecord record, Sidedef sd)
		{
			Capture(record, sd.Fields, sidedef);
			record.Flags[NoFakeContrast] = sd.IsFlagSet(NoFakeContrast);
		}

		// Puts back exactly the fields and flags the record holds; the caller has made the undo step
		internal static void Restore(LightBakeRecord record, UniFields fields, Sidedef sd)
		{
			fields.BeforeFieldsChange();
			foreach(var f in record.Fields)
			{
				UniversalType type = f.Value is int ? UniversalType.Integer : f.Value is bool ? UniversalType.Boolean
					: f.Value is string ? UniversalType.String : UniversalType.Float;
				if(fields.ContainsKey(f.Key)) fields.Remove(f.Key);
				fields.Add(f.Key, new UniValue(type, f.Value));
			}
			UniFields.RemoveFields(fields, record.Absent);
			bool flag;
			if(sd != null && record.Flags.TryGetValue(NoFakeContrast, out flag)) sd.SetFlag(NoFakeContrast, flag);
		}

		// The plane or sidedef as baked: absolute level, and for a sidedef no tier light and no fake contrast
		internal static void SetBaked(UniFields fields, string[] keys, int level)
		{
			fields.BeforeFieldsChange();
			UniFields.RemoveFields(fields, keys);
			fields.Add(keys[0], new UniValue(UniversalType.Integer, level));
			fields.Add(keys[1], new UniValue(UniversalType.Boolean, true));
		}

		internal static void SetBaked(Sidedef sd, int level)
		{
			SetBaked(sd.Fields, sidedef, level);
			sd.SetFlag(NoFakeContrast, true);
		}

		private static string N(double v) { return v.ToString("R", CultureInfo.InvariantCulture); }

		// How the surface maps its texture, for staleness: a change means the light patch no longer lines up
		internal static string PlaneMapping(Sector s, bool ceiling)
		{
			string x = ceiling ? "ceiling" : "floor";
			Func<string, double, string> f = (key, fallback) => N(LightTexturePlanner.Number(s.Fields, key + x, fallback));
			return "pan " + f("xpanning", 0) + "," + f("ypanning", 0) + " scale " + f("xscale", 1) + "," + f("yscale", 1) + " rot " + f("rotation", 0);
		}

		internal static string WallMapping(Sidedef sd, LightBakeSurface part, LightBakeMapRules rules)
		{
			string tier = part == LightBakeSurface.Upper ? "top" : part == LightBakeSurface.Lower ? "bottom" : "mid";
			return "offset " + sd.OffsetX + "," + sd.OffsetY + " " + tier + " " + N(LightTexturePlanner.Number(sd.Fields, "offsetx_" + tier, 0)) + ","
				+ N(LightTexturePlanner.Number(sd.Fields, "offsety_" + tier, 0)) + " scale " + N(LightTexturePlanner.Number(sd.Fields, "scalex_" + tier, 1)) + ","
				+ N(LightTexturePlanner.Number(sd.Fields, "scaley_" + tier, 1)) + " peg " + (sd.Line.IsFlagSet(rules.UpperUnpeggedFlag) ? "u" : "")
				+ (sd.Line.IsFlagSet(rules.LowerUnpeggedFlag) ? "l" : "");
		}
	}

	// Which planes and sidedefs an action covers
	internal sealed class LightBakeScope
	{
		internal Func<Sector, bool, bool> Plane = (s, ceiling) => true;
		internal Func<Sidedef, bool> Side = sd => true;
	}

	internal sealed class LightBakeRestoreResult
	{
		internal int Planes, Sidedefs;
		// Sectors whose light level a Doom- or Hexen-format bake raised and the restore put back
		internal int Sectors;
		internal readonly List<string> Unmatched = new List<string>();
	}

	// Puts back the base texture and the old light fields of light-baked surfaces, found by name, then by the
	// open map's record of the same kind and geometry. Records stay: undo can bring the names back.
	internal static class LightBakeRestore
	{
		// Bake swaps are not texture edits, so the interaction log skips them
		internal static LightBakeRestoreResult Restore(MapSet map, GeneratedManifest manifest, GeneratedUser user, string skyflat, LightBakeScope scope)
		{
			InteractionLog.BeginSuppressTex();
			try { return RestoreCore(map, manifest, user, skyflat, scope); }
			finally { InteractionLog.EndSuppressTex(); }
		}

		private static LightBakeRestoreResult RestoreCore(MapSet map, GeneratedManifest manifest, GeneratedUser user, string skyflat, LightBakeScope scope)
		{
			LightBakeRestoreResult result = new LightBakeRestoreResult();
			// Per sector, the restored records that raised its level
			Dictionary<Sector, List<LightBakeRecord>> raised = new Dictionary<Sector, List<LightBakeRecord>>();
			Action<Sector, LightBakeRecord> note = (s, record) =>
			{
				List<LightBakeRecord> list;
				if(record.RaisedLevel < 0) return;
				if(!raised.TryGetValue(s, out list)) raised.Add(s, list = new List<LightBakeRecord>());
				list.Add(record);
			};
			foreach(Sector s in map.Sectors)
				foreach(bool ceiling in new[] { false, true })
				{
					GeneratedEntry entry = Light(manifest, ceiling ? s.CeilTexture : s.FloorTexture);
					if(entry == null || !scope.Plane(s, ceiling)) continue;
					LightBakeSurface kind = ceiling ? LightBakeSurface.Ceiling : LightBakeSurface.Floor;
					LightBakeRecord record = Find(entry, user, kind, LightBakeGeometry.Plane(s, ceiling));
					if(record == null) { result.Unmatched.Add("sector " + s.Index + " " + GeneratedFormats.Name(kind)); continue; }
					if(ceiling) s.SetCeilTexture(entry.Light.Base);
					else s.SetFloorTexture(entry.Light.Base);
					LightBakeFields.Restore(record, s.Fields, null);
					note(s, record);
					result.Planes++;
				}
			foreach(Sidedef sd in map.Sidedefs)
			{
				if(!scope.Side(sd)) continue;
				LightBakeRecord fields = null;
				bool any = false;
				foreach(LightBakeSurface part in new[] { LightBakeSurface.Upper, LightBakeSurface.Middle, LightBakeSurface.Lower })
				{
					GeneratedEntry entry = Light(manifest, Texture(sd, part));
					if(entry == null) continue;
					LightBakeRecord record = Find(entry, user, part, LightBakeGeometry.Wall(sd, part, skyflat));
					if(record == null) { result.Unmatched.Add("sidedef " + sd.Index + " " + GeneratedFormats.Name(part)); continue; }
					SetTexture(sd, part, entry.Light.Base);
					fields = fields ?? record;
					note(sd.Sector, record);
					any = true;
				}
				if(!any) continue;
				LightBakeFields.Restore(fields, sd.Fields, sd);
				result.Sidedefs++;
			}
			// A level the user changed since the bake stays; so does one while any surface the sector lights still shows a bake
			foreach(var kv in raised)
			{
				LightBakeRecord match = kv.Value.LastOrDefault(r => r.RaisedLevel == kv.Key.Brightness);
				if(match == null || ShowsLightBake(manifest, kv.Key)) continue;
				kv.Key.Brightness = match.SectorLevel;
				result.Sectors++;
			}
			return result;
		}

		// A surface the sector lights (its planes and the sidedefs facing it) shows a light-baked texture
		internal static bool ShowsLightBake(GeneratedManifest manifest, Sector s)
		{
			if(Light(manifest, s.FloorTexture) != null || Light(manifest, s.CeilTexture) != null) return true;
			foreach(Sidedef sd in s.Sidedefs)
				foreach(LightBakeSurface part in new[] { LightBakeSurface.Upper, LightBakeSurface.Middle, LightBakeSurface.Lower })
					if(Light(manifest, Texture(sd, part)) != null) return true;
			return false;
		}

		// The level a sector had before a bake raised it, while it still shows that bake; -1 when it isn't raised
		internal static int RaisedFrom(GeneratedManifest manifest, GeneratedUser user, Sector s, string skyflat)
		{
			LightBakeRecord found = null;
			Action<GeneratedEntry, LightBakeSurface, string> check = (entry, kind, geometry) =>
			{
				if(entry == null) return;
				LightBakeRecord r = Find(entry, user, kind, geometry);
				if(r != null && r.RaisedLevel == s.Brightness) found = r;
			};
			check(Light(manifest, s.FloorTexture), LightBakeSurface.Floor, LightBakeGeometry.Plane(s, false));
			check(Light(manifest, s.CeilTexture), LightBakeSurface.Ceiling, LightBakeGeometry.Plane(s, true));
			foreach(Sidedef sd in s.Sidedefs)
				foreach(LightBakeSurface part in new[] { LightBakeSurface.Upper, LightBakeSurface.Middle, LightBakeSurface.Lower })
					check(Light(manifest, Texture(sd, part)), part, LightBakeGeometry.Wall(sd, part, skyflat));
			return found != null ? found.SectorLevel : -1;
		}

		private static GeneratedEntry Light(GeneratedManifest manifest, string name)
		{
			GeneratedEntry entry = string.IsNullOrEmpty(name) ? null : manifest.Find(name);
			return entry != null && entry.Light != null ? entry : null;
		}

		internal static LightBakeRecord Find(GeneratedEntry entry, GeneratedUser user, LightBakeSurface surface, string geometry)
		{
			return entry.Light.Records.Find(user, surface, geometry);
		}

		internal static string Texture(Sidedef sd, LightBakeSurface part)
		{
			return part == LightBakeSurface.Upper ? sd.HighTexture : part == LightBakeSurface.Lower ? sd.LowTexture : sd.MiddleTexture;
		}

		internal static void SetTexture(Sidedef sd, LightBakeSurface part, string name)
		{
			if(part == LightBakeSurface.Upper) sd.SetTextureHigh(name);
			else if(part == LightBakeSurface.Lower) sd.SetTextureLow(name);
			else sd.SetTextureMid(name);
		}
	}

	// A copy made by MapSet.Clone keeps vertex, linedef and sector indexes but numbers sidedefs per linedef.
	// The bake's preview is indexed by the open map's sidedefs, so a plan over the copy reads it through this.
	internal sealed class ClonedMapBakeSource : ILightBakeSource
	{
		private readonly ILightBakeSource source;
		private readonly int[] sidedefs;

		internal ClonedMapBakeSource(ILightBakeSource source, MapSet clone, MapSet original)
		{
			this.source = source;
			sidedefs = SidedefMap(clone, original);
		}

		// Clone sidedef index to the original's
		internal static int[] SidedefMap(MapSet clone, MapSet original)
		{
			if(clone.Linedefs.Count != original.Linedefs.Count || clone.Sidedefs.Count != original.Sidedefs.Count)
				throw new ArgumentException("The copy doesn't match the map.");
			int[] map = new int[clone.Sidedefs.Count];
			for(int i = 0; i < clone.Linedefs.Count; i++)
			{
				Linedef c = clone.GetLinedefByIndex(i), o = original.GetLinedefByIndex(i);
				if(c.Front != null) map[c.Front.Index] = o.Front.Index;
				if(c.Back != null) map[c.Back.Index] = o.Back.Index;
			}
			return map;
		}

		public LightmapFlat GetFlat(int sector, bool ceiling) { return source.GetFlat(sector, ceiling); }
		public Vector2D[] GetWallCorners(int sidedef, LightmapWallPart part, out int layer) { return source.GetWallCorners(sidedefs[sidedef], part, out layer); }
		public Vector3f Sample(int layer, Vector2D uv) { return source.Sample(layer, uv); }
	}

	// One plane or sidedef the bake retextures: the new name per part, the level and the record of what it had
	internal sealed class LightBakeEdit
	{
		internal Sector Sector;
		internal bool Ceiling;
		internal Sidedef Sidedef;
		internal int Level;
		// An unlit surface filled at its own level
		internal bool Fill;
		internal readonly Dictionary<LightBakeSurface, string> Names = new Dictionary<LightBakeSurface, string>();
	}

	// What a finished bake writes: the new manifest, the lumps and the surface edits, plus the summary numbers
	internal sealed class LightBakeWrite
	{
		internal GeneratedManifest Manifest;
		internal readonly List<GeneratedLump> Lumps = new List<GeneratedLump>();
		internal readonly List<LightBakeEdit> Edits = new List<LightBakeEdit>();
		internal readonly List<string> NewTextures = new List<string>();
		internal readonly SortedDictionary<string, int> Refused = new SortedDictionary<string, int>(StringComparer.Ordinal);
		// Groups the bake didn't light and didn't fill, and groups whose light clipped at the brightest level
		internal int Unlit, Clipped;
		internal int FilledPlanes, FilledSidedefs;
		// 3D floor control middles darkened for the raised sectors their sides are seen from
		internal int DarkenedSides;
		internal long LumpBytes, TextureBytes;
		// Planes and sidedefs left as they are because their group was refused
		internal readonly HashSet<KeyValuePair<Sector, bool>> KeptPlanes = new HashSet<KeyValuePair<Sector, bool>>();
		internal readonly HashSet<Sidedef> KeptSidedefs = new HashSet<Sidedef>();
		// Light-baked textures this write gives a HardwareShader, those whose texture-space pattern stretches, and
		// refused planes and sidedefs restored to their base so they get its shader back
		internal readonly SortedSet<string> ShaderTextures = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
		internal readonly SortedSet<string> StretchedTextures = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
		internal int ShaderRestored;
		// Switch sidedefs that showed a light-baked texture and go back to their base so the engine finds the switch
		internal int SwitchRestored;
		// Flats carrying terrain after the write; earlier entries whose terrain changed, or was cleared; why none carried.
		// Terrain alone never makes a bake: an Apply would put unlit surfaces back to their base.
		internal int TerrainCarried, TerrainUpdated, TerrainCleared;
		internal string TerrainBlocked;
		// A Doom- or Hexen-format bake: surfaces get no light fields, and these sectors of the open map get a new level
		internal bool SectorLevels;
		internal readonly Dictionary<Sector, int> RaisedSectors = new Dictionary<Sector, int>();
		// A restore alone is worth an Apply: it gives a refused surface its base's shader back, or a switch its texture
		internal bool HasChanges { get { return Edits.Count > 0 || ShaderRestored > 0 || SwitchRestored > 0; } }
	}

	internal static class LightBakeWriter
	{
		// Turns planned and baked groups (planned over a restored copy of map) into pack entries and edits of map.
		// takenelsewhere: names the loaded resources or the undo history hold. Throws InvalidOperationException
		// when the light names run out.
		internal static LightBakeWrite Prepare(GeneratedPack pack, GeneratedManifest manifest, MapSet map, MapSet planned,
			IList<KeyValuePair<LightBakeGroup, LightBakeOutcome>> baked, GeneratedUser user, string bakeid, string curve,
			LightBakeMapRules rules, Func<string, bool> takenelsewhere, string sources, IDictionary<int, LightBakeSectorLevel> levels = null)
		{
			LightBakeWrite write = new LightBakeWrite { Manifest = manifest, SectorLevels = rules.SectorLevels };
			if(levels != null)
				foreach(var kv in levels) if(kv.Value.Raised) write.RaisedSectors[map.GetSectorByIndex(kv.Key)] = kv.Value.New;
			int[] sides = ClonedMapBakeSource.SidedefMap(planned, map);
			int counter = 1;
			// Records go in per entry after the loop: one fill entry can hold thousands, and replacing one at a time scans them all per record
			Dictionary<GeneratedEntry, List<LightBakeRecord>> records = new Dictionary<GeneratedEntry, List<LightBakeRecord>>();
			// Fill and white patches are shared arrays, so each is hashed once
			Dictionary<int[], string> hashes = new Dictionary<int[], string>();
			Dictionary<long, int[]> white = new Dictionary<long, int[]>();
			foreach(var item in baked)
			{
				LightBakeGroup group = item.Key;
				Sector realsector = map.GetSectorByIndex(group.Sector.Index);
				Sidedef realside = group.Sidedef != null ? map.GetSidedefByIndex(sides[group.Sidedef.Index]) : null;
				// A switch never keeps an earlier bake, lit or not, so it flips again
				bool isswitch = group.Refusal == LightTexturePlanner.Switch;
				if(isswitch && ShowsLightBake(manifest, realsector, group.Ceiling, realside, light => true)) write.SwitchRestored++;
				// A refused unlit surface stays native, as one the planner left out: counted, never kept on an earlier bake
				if(group.Refusal != null && group.Unlit) { write.Unlit++; continue; }
				if(group.Refusal != null)
				{
					write.Refused[group.Refusal] = (write.Refused.TryGetValue(group.Refusal, out int n) ? n : 0) + 1;
					// An earlier bake of a refused surface would hold its sector at a level the plan didn't assume, so it goes back to base
					if(isswitch || rules.SectorLevels) continue;
					if(ShaderRefusal(group.Refusal) && ShowsLightBake(manifest, realsector, group.Ceiling, realside, light => light.Shader.Length == 0)) write.ShaderRestored++;
					else if(realside != null) write.KeptSidedefs.Add(realside);
					else write.KeptPlanes.Add(new KeyValuePair<Sector, bool>(realsector, group.Ceiling));
					continue;
				}
				LightBakeOutcome outcome = item.Value;
				if(outcome == null || outcome.Level < 0) { write.Unlit++; continue; }
				if(outcome.Clipped > 0) write.Clipped++;
				if(outcome.ThreeDFloorSide) write.DarkenedSides++;
				else if(outcome.Fill && realside != null) write.FilledSidedefs++;
				else if(outcome.Fill) write.FilledPlanes++;

				LightBakeEdit edit = new LightBakeEdit { Sector = realsector, Ceiling = group.Ceiling, Sidedef = realside, Level = outcome.Level, Fill = outcome.Fill };
				for(int i = 0; i < group.Parts.Count; i++)
				{
					LightBakePart part = group.Parts[i];
					bool flat = realside == null;
					// A fill is one base tile whatever the part's size, so the surface keeps its mapping
					int width = outcome.Fill ? part.Base.Width : part.Width, height = outcome.Fill ? part.Base.Height : part.Height;
					int[] pixels = outcome.Patches[i] ?? White(white, width, height);
					bool shared = outcome.Fill || outcome.Patches[i] == null;
					string hash;
					if(!shared || !hashes.TryGetValue(pixels, out hash))
					{
						hash = LightBakeComposite.PixelHash(pixels, width, height);
						if(shared) hashes[pixels] = hash;
					}
					GeneratedEntryKind basekind = flat ? GeneratedEntryKind.Flat : GeneratedEntryKind.Texture;
					GeneratedEntry entry = manifest.FindLight(part.Base.Name, basekind, hash);
					if(entry == null)
					{
						string texture, patch;
						counter = pack.AllocateLightNames(counter, takenelsewhere, out texture, out patch);
						if(counter < 0) throw new InvalidOperationException("Every light-baked texture name is taken.");
						byte[] png = LightBakeComposite.PatchPng(pixels, width, height);
						manifest.Entries.Add(new GeneratedEntry { Name = patch, Kind = GeneratedEntryKind.LightPatch,
							Recipe = GeneratedRecipe.Stored(part.Base.Name, basekind, FlatOrientation.Identity, 0, 0, GeneratedOutputFormat.ZDoom) });
						entry = new GeneratedEntry { Name = texture, Kind = GeneratedEntryKind.Composite,
							Recipe = GeneratedRecipe.Stored(texture, GeneratedEntryKind.Composite, FlatOrientation.Identity, 0, 0, GeneratedOutputFormat.ZDoom) };
						entry.Definition = LightBakeComposite.Definition(texture, part.Base, flat, width, height, patch);
						entry.Light = new GeneratedLight { Base = part.Base.Name, BaseKind = basekind, Patch = patch, PatchHash = hash };
						manifest.Entries.Add(entry);
						write.Lumps.Add(new GeneratedLump(patch, GeneratedNamespace.Patches, png));
						write.NewTextures.Add(texture);
						write.LumpBytes += png.Length;
						write.TextureBytes += (long)width * height * 4;
					}
					// A reused entry takes this bake's base and bake id, or base staleness would never clear
					entry.Light.BaseHash = part.Base.Hash;
					entry.Light.Bake = bakeid ?? string.Empty;
					entry.Light.Curve = curve ?? string.Empty;
					entry.Light.Shader = part.Base.Shader ?? string.Empty;
					entry.Light.ShaderSpace = part.Base.ShaderSpace;
					entry.Light.ShaderSpeed = part.Base.ShaderSpeed;
					if(part.Base.Shader != null) write.ShaderTextures.Add(entry.Name);
					if(LightTexturePlanner.Stretches(part.Base, width, height)) write.StretchedTextures.Add(entry.Name);
					entry.AddUser(user);

					LightBakeRecord record = new LightBakeRecord { User = user, Surface = part.Surface, Sources = sources ?? string.Empty };
					LightBakeSectorLevel level;
					if(levels != null && levels.TryGetValue(group.Sector.Index, out level) && level.Raised)
					{
						record.SectorLevel = level.Old;
						record.RaisedLevel = level.New;
					}
					if(flat)
					{
						record.Geometry = LightBakeGeometry.Plane(realsector, group.Ceiling);
						record.Mapping = LightBakeFields.PlaneMapping(group.Sector, group.Ceiling);
						if(!rules.SectorLevels) LightBakeFields.Capture(record, group.Sector.Fields, LightBakeFields.Plane(group.Ceiling));
					}
					else
					{
						record.Geometry = LightBakeGeometry.Wall(realside, part.Surface, rules.SkyFlat);
						record.Mapping = LightBakeFields.WallMapping(group.Sidedef, part.Surface, rules);
						if(!rules.SectorLevels) LightBakeFields.CaptureSidedef(record, group.Sidedef);
					}
					List<LightBakeRecord> pending;
					if(!records.TryGetValue(entry, out pending)) records.Add(entry, pending = new List<LightBakeRecord>());
					pending.Add(record);
					edit.Names[part.Surface] = entry.Name;
				}
				write.Edits.Add(edit);
			}
			foreach(var kv in records) kv.Key.Light.Records.ReplaceAll(kv.Value);
			RefreshTerrain(write, pack, manifest, records, user, rules);
			return write;
		}

		// Refreshes the terrain of every light entry this bake made or reused, or the open map uses
		private static void RefreshTerrain(LightBakeWrite write, GeneratedPack pack, GeneratedManifest manifest,
			Dictionary<GeneratedEntry, List<LightBakeRecord>> records, GeneratedUser user, LightBakeMapRules rules)
		{
			HashSet<string> made = new HashSet<string>(write.NewTextures, StringComparer.OrdinalIgnoreCase);
			GeneratedTerrainRefresh refresh = GeneratedTerrain.Refresh(manifest, pack,
				manifest.Entries.Where(e => e.Light != null && (records.ContainsKey(e) || e.Users.Contains(user))).ToList(),
				made, rules.FloorTerrain, rules.BaseLoaded, rules.TerrainLoaded());
			write.TerrainUpdated += refresh.Updated;
			write.TerrainCleared += refresh.Cleared;
			if(refresh.Blocked != null) write.TerrainBlocked = refresh.Blocked;
			// Aligned flats carry terrain too, but the light summary counts light entries only
			write.TerrainCarried = manifest.TerrainEntries.Count(e => e.Light != null);
		}

		internal static bool ShaderRefusal(string refusal)
		{
			return refusal == LightTexturePlanner.TextureSpaceShader || refusal == LightBakeBases.ShaderNotFound;
		}

		// The surface shows a light-baked texture that match accepts (for a shader refusal: one from before shaders were carried)
		private static bool ShowsLightBake(GeneratedManifest manifest, Sector sector, bool ceiling, Sidedef side, Func<GeneratedLight, bool> match)
		{
			IEnumerable<string> names = side != null
				? new[] { LightBakeSurface.Upper, LightBakeSurface.Middle, LightBakeSurface.Lower }.Select(p => LightBakeRestore.Texture(side, p))
				: new[] { ceiling ? sector.CeilTexture : sector.FloorTexture };
			return names.Any(name =>
			{
				GeneratedEntry entry = string.IsNullOrEmpty(name) ? null : manifest.Find(name);
				return entry != null && entry.Light != null && match(entry.Light);
			});
		}

		private static int[] White(Dictionary<long, int[]> white, int width, int height)
		{
			int[] pixels;
			long key = ((long)width << 32) | (uint)height;
			if(!white.TryGetValue(key, out pixels)) white.Add(key, pixels = Uniform(width * height, -1));
			return pixels;
		}

		private static int[] Uniform(int count, int argb)
		{
			int[] pixels = new int[count];
			for(int i = 0; i < count; i++) pixels[i] = argb;
			return pixels;
		}

		// Applies a prepared write to map inside the caller's undo step: in-scope light-baked surfaces go back to
		// their base first (those whose group was refused keep their old bake), then the edits take effect.
		internal static LightBakeRestoreResult Apply(LightBakeWrite write, MapSet map, GeneratedManifest manifest, GeneratedUser user,
			string skyflat, LightBakeScope scope)
		{
			InteractionLog.BeginSuppressTex();
			try { return ApplyCore(write, map, manifest, user, skyflat, scope); }
			finally { InteractionLog.EndSuppressTex(); }
		}

		private static LightBakeRestoreResult ApplyCore(LightBakeWrite write, MapSet map, GeneratedManifest manifest, GeneratedUser user,
			string skyflat, LightBakeScope scope)
		{
			LightBakeScope restore = new LightBakeScope
			{
				Plane = (s, ceiling) => scope.Plane(s, ceiling) && !write.KeptPlanes.Contains(new KeyValuePair<Sector, bool>(s, ceiling)),
				Side = sd => scope.Side(sd) && !write.KeptSidedefs.Contains(sd),
			};
			LightBakeRestoreResult restored = LightBakeRestore.Restore(map, manifest, user, skyflat, restore);
			foreach(LightBakeEdit edit in write.Edits)
			{
				if(edit.Sidedef == null)
				{
					string name = edit.Names[edit.Ceiling ? LightBakeSurface.Ceiling : LightBakeSurface.Floor];
					if(edit.Ceiling) edit.Sector.SetCeilTexture(name);
					else edit.Sector.SetFloorTexture(name);
					if(!write.SectorLevels) LightBakeFields.SetBaked(edit.Sector.Fields, LightBakeFields.Plane(edit.Ceiling), edit.Level);
				}
				else
				{
					foreach(var part in edit.Names) LightBakeRestore.SetTexture(edit.Sidedef, part.Key, part.Value);
					if(!write.SectorLevels) LightBakeFields.SetBaked(edit.Sidedef, edit.Level);
				}
			}
			foreach(var kv in write.RaisedSectors) kv.Key.Brightness = kv.Value;
			return restored;
		}
	}
}
