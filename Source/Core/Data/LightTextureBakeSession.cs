using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;

namespace CodeImp.DoomBuilder.Data
{
	internal enum LightBakeRenderer { ZandronumGl, ZandronumSoftware }

	// What Bake Light into Textures covers and how it lights
	internal sealed class LightTextureBakeOptions
	{
		internal bool Floors = true, Ceilings = true, Walls = true;
		internal bool SelectionOnly;
		internal LightBakeRenderer Renderer = LightBakeRenderer.ZandronumGl;
		internal bool BakeLightSpecials, BakeGlowingPlanes, BakeStretchedShaders;
		internal bool FillUnlit = true;

		// The fill is for the OpenGL curve only
		internal bool FillsUnlit { get { return FillUnlit && Renderer == LightBakeRenderer.ZandronumGl; } }
		internal LightCurve Curve { get { return Renderer == LightBakeRenderer.ZandronumSoftware ? LightCurves.ZandronumSoftware : LightCurves.ZandronumGl; } }
		internal string CurveName { get { return Renderer == LightBakeRenderer.ZandronumSoftware ? "zandronum-software" : "zandronum-gl"; } }
	}

	// A planned and baked light texture run over a restored copy of the map, ready for LightBakeWriter
	internal sealed class LightTextureBakePlan
	{
		internal MapSet Planned;
		internal ILightBakeSource Source;
		internal LightBakeScope Scope;
		internal LightBakeMapRules Rules;
		internal List<LightBakeGroup> Groups;
		internal List<KeyValuePair<LightBakeGroup, LightBakeOutcome>> Baked;
		// Sector levels (SectorLevels rules): what each sector shows now by index, where an earlier bake still holds it raised
		// and Planned carries the level from before that bake; after Bake, each planned sector's level before and after
		internal Dictionary<int, int> Shown = new Dictionary<int, int>();
		internal Dictionary<int, LightBakeSectorLevel> Levels;
	}

	internal sealed class LightBakeSectorLevel
	{
		internal int Old, New;
		internal bool Raised { get { return New > Old; } }
	}

	// The steps of Bake Light into Textures that don't need the dialog: scope, plan, bake, summary
	internal static class LightTextureBakeSession
	{
		// Planes and sidedefs by index, so the scope holds on the map and on its MapSet.Clone copy alike
		internal static LightBakeScope Scope(LightTextureBakeOptions options, ICollection<int> sectors, ICollection<int> linedefs)
		{
			bool all = !options.SelectionOnly;
			return new LightBakeScope
			{
				Plane = (s, ceiling) => (ceiling ? options.Ceilings : options.Floors) && (all || sectors.Contains(s.Index)),
				Side = sd => options.Walls && (all || sectors.Contains(sd.Sector.Index) || linedefs.Contains(sd.Line.Index)),
			};
		}

		// The selection as sector and linedef indexes: selected sectors cover their planes and walls, selected lines their
		// sides. Sectors mode also selects a selected sector's boundary lines; those don't pull in the neighbour's sides.
		internal static void Selection(MapSet map, out HashSet<int> sectors, out HashSet<int> linedefs)
		{
			HashSet<int> s = new HashSet<int>(map.GetSelectedSectors(true).Select(x => x.Index));
			sectors = s;
			linedefs = new HashSet<int>(map.GetSelectedLinedefs(true)
				.Where(l => !(l.Front != null && s.Contains(l.Front.Sector.Index)) && !(l.Back != null && s.Contains(l.Back.Sector.Index)))
				.Select(l => l.Index));
		}

		// A surface the restore left on a light-baked name has no record for this map, so its base is unknown
		internal static LightBakeBaseResolver RefuseBakedNames(LightBakeBaseResolver resolve, ICollection<string> bakednames)
		{
			return (string name, bool flat, out string refusal) =>
			{
				if(name != null && bakednames.Contains(name)) { refusal = LightTexturePlanner.NoRecord; return null; }
				return resolve(name, flat, out refusal);
			};
		}

		// Plans the scope over a copy of map with its earlier bakes restored, so the planner sees the base textures
		// and the light fields from before them. source is indexed by the open map's sidedefs.
		internal static LightTextureBakePlan Plan(MapSet map, ILightBakeSource source, GeneratedManifest manifest, GeneratedUser user,
			LightBakeScope scope, LightBakeBaseResolver resolve, LightBakeMapRules rules)
		{
			MapSet copy = map.Clone();
			LightBakeRestore.Restore(copy, manifest, user, rules.SkyFlat, scope);
			// A sector an out-of-scope bake still holds raised keeps showing that level; its surfaces' ambient is the old one
			Dictionary<int, int> shown = new Dictionary<int, int>();
			if(rules.SectorLevels)
				foreach(Sector s in copy.Sectors)
				{
					int from = LightBakeRestore.RaisedFrom(manifest, user, s, rules.SkyFlat);
					if(from < 0) continue;
					shown[s.Index] = s.Brightness;
					s.Brightness = from;
				}
			ILightBakeSource cloned = new ClonedMapBakeSource(source, copy, map);
			HashSet<string> baked = new HashSet<string>(LightBakeBases.BaseNames(manifest).Keys, StringComparer.OrdinalIgnoreCase);
			List<LightBakeGroup> groups = LightTexturePlanner.Plan(copy,
				copy.Sectors.Where(s => scope.Plane(s, false)).ToList(),
				copy.Sectors.Where(s => scope.Plane(s, true)).ToList(),
				copy.Sidedefs.Where(sd => scope.Side(sd)).ToList(),
				cloned, RefuseBakedNames(resolve, baked), rules);
			return new LightTextureBakePlan { Planned = copy, Source = cloned, Scope = scope, Rules = rules, Groups = groups, Shown = shown };
		}

		// Rasterizes every group that isn't refused; progress gets the groups done so far. Safe off the UI thread.
		// With FillUnlit, a second pass fills unlit groups whose sector holds baked light or shares a line with one that does.
		internal static void Bake(LightTextureBakePlan plan, LightCurve target, CancellationToken cancel, Action<int> progress)
		{
			if(plan.Rules != null && plan.Rules.SectorLevels) { BakeSectorLevels(plan, cancel, progress); return; }
			int count = plan.Groups.Count, done = 0;
			LightBakeOutcome[] outcomes = new LightBakeOutcome[count];
			for(int i = 0; i < count; i++)
			{
				cancel.ThrowIfCancellationRequested();
				LightBakeGroup g = plan.Groups[i];
				if(g.Unlit) continue;
				if(g.Refusal == null) outcomes[i] = LightTexturePlanner.Bake(g, plan.Source, target, cancel);
				if(progress != null) progress(++done);
			}
			if(plan.Rules != null && plan.Rules.FillUnlit)
			{
				HashSet<int> near = NearLight(plan.Planned, Enumerable.Range(0, count)
					.Where(i => outcomes[i] != null && outcomes[i].Level >= 0).Select(i => plan.Groups[i].Sector.Index));
				Dictionary<long, int[]> shared = new Dictionary<long, int[]>();
				for(int i = 0; i < count; i++)
				{
					cancel.ThrowIfCancellationRequested();
					LightBakeGroup g = plan.Groups[i];
					bool fill = g.Refusal == null && near.Contains(g.Sector.Index);
					if(g.Unlit)
					{
						if(g.Refusal == null) outcomes[i] = fill ? LightTexturePlanner.Fill(g, target, shared) : new LightBakeOutcome(-1, null, 0);
						if(progress != null) progress(++done);
					}
					else if(fill && outcomes[i].Level < 0) outcomes[i] = LightTexturePlanner.Fill(g, target, shared);
				}
			}
			plan.Baked = Enumerable.Range(0, count).Select(i => new KeyValuePair<LightBakeGroup, LightBakeOutcome>(plan.Groups[i], outcomes[i])).ToList();
		}

		// Rasters pass one keeps for pass two, so most groups rasterize once
		private const long KeptRasterBudget = 256L << 20;

		// Sector levels under Zandronum GL: a surface shows its sector's level (a wall plus fake contrast). A sector that can be
		// raised goes to the level its brightest group needs and every surface it lights is refit to that, unlit ones filled
		// whatever FillUnlit says; one that can't bakes at the level it shows, clipped. Pass one finds the levels, pass two bakes.
		private static void BakeSectorLevels(LightTextureBakePlan plan, CancellationToken cancel, Action<int> progress)
		{
			int count = plan.Groups.Count;
			HashSet<Sector> fixedlevel = Unraisable(plan);
			Dictionary<Sector, LightBakeSectorLevel> levels = new Dictionary<Sector, LightBakeSectorLevel>();
			int[] rel = new int[count];
			bool[] first = new bool[count];
			for(int i = 0; i < count; i++)
			{
				LightBakeGroup g = plan.Groups[i];
				rel[i] = g.Sidedef != null ? LightTexturePlanner.FakeContrast(g.Sidedef, plan.Rules) : 0;
				first[i] = g.Refusal == null && !g.Unlit && !fixedlevel.Contains(g.Sector);
				if(levels.ContainsKey(g.Sector)) continue;
				// A sector an earlier bake holds raised stays raised: its surfaces refit to that level and their records keep it
				int now = Math.Max(0, Math.Min(255, g.Sector.Brightness)), shown;
				if(!plan.Shown.TryGetValue(g.Sector.Index, out shown)) shown = now;
				levels.Add(g.Sector, new LightBakeSectorLevel { Old = now, New = shown });
			}
			long units = 0, total = count + first.Count(f => f);
			Action step = () => { if(progress != null) progress((int)(++units * count / Math.Max(1, total))); };

			LightTextureRaster[][] kept = new LightTextureRaster[count][];
			long keptbytes = 0;
			for(int i = 0; i < count; i++)
			{
				if(!first[i]) continue;
				LightBakeGroup g = plan.Groups[i];
				LightTextureRaster[] rasters = Rasterize(g, plan.Source, cancel);
				if(rasters.Any(r => r.HasLight))
				{
					LightBakeSectorLevel level = levels[g.Sector];
					level.New = Math.Max(level.New, NeededLevel(rasters.Max(r => r.Peak), rel[i]));
				}
				if(keptbytes + g.RasterBytes <= KeptRasterBudget) { kept[i] = rasters; keptbytes += g.RasterBytes; }
				step();
			}

			Dictionary<long, int[]> shared = new Dictionary<long, int[]>();
			LightBakeOutcome[] outcomes = new LightBakeOutcome[count];
			for(int i = 0; i < count; i++)
			{
				cancel.ThrowIfCancellationRequested();
				LightBakeGroup g = plan.Groups[i];
				LightBakeSectorLevel level = levels[g.Sector];
				float denominator = LightCurves.ZandronumGlShown(level.New, rel[i]);
				if(g.Refusal == null && g.Unlit)
				{
					if(level.Raised) outcomes[i] = FillAt(g, level.New, denominator, shared);
				}
				else if(g.Refusal == null)
				{
					LightTextureRaster[] rasters = kept[i] ?? Rasterize(g, plan.Source, cancel);
					kept[i] = null;
					outcomes[i] = level.Raised || rasters.Any(r => r.HasLight) ? Modulate(rasters, level.New, denominator) : new LightBakeOutcome(-1, null, 0);
				}
				step();
			}

			// Sectors left at their level fill as UDMF bakes do, at that level
			if(plan.Rules.FillUnlit)
			{
				HashSet<int> near = NearLight(plan.Planned, Enumerable.Range(0, count)
					.Where(i => outcomes[i] != null && outcomes[i].Level >= 0).Select(i => plan.Groups[i].Sector.Index));
				for(int i = 0; i < count; i++)
				{
					LightBakeGroup g = plan.Groups[i];
					LightBakeSectorLevel level = levels[g.Sector];
					if(g.Refusal != null || level.Raised || !near.Contains(g.Sector.Index) || (outcomes[i] != null && outcomes[i].Level >= 0)) continue;
					outcomes[i] = FillAt(g, level.New, LightCurves.ZandronumGlShown(level.New, rel[i]), shared);
				}
			}
			for(int i = 0; i < count; i++)
				if(outcomes[i] == null && plan.Groups[i].Refusal == null) outcomes[i] = new LightBakeOutcome(-1, null, 0);
			plan.Levels = levels.ToDictionary(kv => kv.Key.Index, kv => kv.Value);
			plan.Baked = Enumerable.Range(0, count).Select(i => new KeyValuePair<LightBakeGroup, LightBakeOutcome>(plan.Groups[i], outcomes[i])).ToList();
		}

		// The lowest sector level, from the curve's floor, at which a surface with this fake contrast shows peak
		internal static int NeededLevel(double peak, int rel)
		{
			for(int level = LightCurves.ZandronumGl.MinimumLevel; level < 255; level++)
				if(LightCurves.ZandronumGlShown(level, rel) + LightCurve.BrightnessTolerance >= peak) return level;
			return 255;
		}

		private static LightTextureRaster[] Rasterize(LightBakeGroup g, ILightBakeSource source, CancellationToken cancel)
		{
			cancel.ThrowIfCancellationRequested();
			return g.Parts.Select(p => LightTextureBaker.Rasterize(p.Width, p.Height, p.Ambient, p.Triangles, source.Sample, cancel)).ToArray();
		}

		private static LightBakeOutcome Modulate(LightTextureRaster[] rasters, int level, float denominator)
		{
			int[][] patches = new int[rasters.Length][];
			int clipped = 0;
			for(int k = 0; k < rasters.Length; k++)
			{
				int c;
				patches[k] = LightTextureBaker.Modulation(rasters[k], denominator, out c);
				clipped += c;
				rasters[k] = null;
			}
			return new LightBakeOutcome(level, patches, clipped);
		}

		private static LightBakeOutcome FillAt(LightBakeGroup g, int level, float denominator, IDictionary<long, int[]> shared)
		{
			if(g.Parts.Count == 0) return new LightBakeOutcome(-1, null, 0);
			return new LightBakeOutcome(level, g.Parts.Select(p => LightTextureBaker.UniformPatch(p.Base.Width, p.Base.Height, p.Ambient, denominator, shared)).ToArray(), 0, true);
		}

		// Flicker, strobe, glow and fire specials take their low level from the darkest neighbour when the map loads
		private static readonly HashSet<int> neighbourlightspecials = new HashSet<int> { 65, 66, 67, 68, 72, 76, 77, 81 };

		// Sectors a bake keeps at their level: one with a surface that can't take a patch (a sky plane shows no sector light),
		// a masked middle, a light special or a neighbour's that reads it, a surface out of scope, or that is a light transfer source
		internal static HashSet<Sector> Unraisable(LightTextureBakePlan plan)
		{
			HashSet<Sector> result = new HashSet<Sector>();
			foreach(LightBakeGroup g in plan.Groups)
				if(g.Refusal != null && g.Refusal != LightTexturePlanner.Sky) result.Add(g.Sector);
			// Transfer_FloorLight and Transfer_CeilingLight take the control sector's level, Transfer_WallLight the front sector's
			foreach(Linedef l in plan.Planned.Linedefs)
			{
				int action = plan.Rules.Action(l);
				if((action == 210 || action == 211 || action == 16) && l.Front != null) result.Add(l.Front.Sector);
				if(l.Front == null || l.Back == null) continue;
				if(neighbourlightspecials.Contains(l.Front.Sector.Effect & 0xff)) result.Add(l.Back.Sector);
				if(neighbourlightspecials.Contains(l.Back.Sector.Effect & 0xff)) result.Add(l.Front.Sector);
			}
			foreach(Sector s in plan.Planned.Sectors)
			{
				if(LightTexturePlanner.IsLightSpecial(s.Effect) || !Covered(s, false, plan) || !Covered(s, true, plan)) { result.Add(s); continue; }
				foreach(Sidedef sd in s.Sidedefs)
					if(!plan.Scope.Side(sd) || (sd.Other != null && !string.IsNullOrEmpty(sd.MiddleTexture) && sd.MiddleTexture != "-")) { result.Add(s); break; }
			}
			return result;
		}

		private static bool Covered(Sector s, bool ceiling, LightTextureBakePlan plan)
		{
			string texture = ceiling ? s.CeilTexture : s.FloorTexture;
			return string.IsNullOrEmpty(texture) || texture == "-" || texture == plan.Rules.SkyFlat || plan.Scope.Plane(s, ceiling);
		}

		// The lit sectors and every sector sharing a linedef with one, by index
		internal static HashSet<int> NearLight(MapSet map, IEnumerable<int> lit)
		{
			HashSet<int> litset = new HashSet<int>(lit), near = new HashSet<int>(litset);
			foreach(Linedef l in map.Linedefs)
			{
				if(l.Front == null || l.Back == null) continue;
				int a = l.Front.Sector.Index, b = l.Back.Sector.Index;
				if(litset.Contains(a)) near.Add(b);
				if(litset.Contains(b)) near.Add(a);
			}
			return near;
		}

		// Bake sources the bake clears the skill flags of, so they never spawn in game
		internal static List<Thing> SpawningSources(MapSet map, GameConfiguration config)
		{
			ICollection<string> skills = LightBakeSources.SkillFlags(config);
			return map.Things.Where(t => LightBakeSources.IsSource(config, t.Type) && LightBakeSources.SkillFlagsSet(t.GetFlags(), skills).Count > 0).ToList();
		}

		// Each new light-baked texture's base must resolve where Zandronum loads it; one check per base.
		// patches: the light patches this write adds, which the pack supplies itself.
		internal static string DependencyRefusal(LightBakeWrite write, Func<string, ICollection<string>, string> check)
		{
			string failed;
			return DependencyRefusal(write, check, out failed);
		}

		// failedbase: the base whose texture failed the check, null when none did
		internal static string DependencyRefusal(LightBakeWrite write, Func<string, ICollection<string>, string> check, out string failedbase)
		{
			failedbase = null;
			HashSet<string> patches = new HashSet<string>(write.Lumps.Select(l => l.Name), StringComparer.OrdinalIgnoreCase);
			HashSet<string> bases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach(string name in write.NewTextures)
			{
				GeneratedEntry entry = write.Manifest.Find(name);
				if(entry == null || entry.Light == null || !bases.Add(entry.Light.Base)) continue;
				string refusal = check(name, patches);
				if(refusal != null) { failedbase = entry.Light.Base; return refusal; }
			}
			return null;
		}

		// Prepares from a fresh parse of manifesttext and checks dependencies (check gets the write's manifest). A failing
		// base only fills use sets those groups to level -1 in baked and prepares again; one a lit group uses fails the write.
		internal static LightBakeWrite PrepareChecked(string manifesttext, IList<KeyValuePair<LightBakeGroup, LightBakeOutcome>> baked,
			Func<GeneratedManifest, LightBakeWrite> prepare, Func<GeneratedManifest, string, ICollection<string>, string> check, out string refusal)
		{
			while(true)
			{
				LightBakeWrite write = prepare(GeneratedManifest.Parse(manifesttext));
				string failed;
				refusal = DependencyRefusal(write, (name, patches) => check(write.Manifest, name, patches), out failed);
				if(refusal == null) return write;
				Func<KeyValuePair<LightBakeGroup, LightBakeOutcome>, bool> uses = kv => kv.Value != null && kv.Value.Level >= 0
					&& kv.Key.Parts.Any(p => string.Equals(p.Base.Name, failed, StringComparison.OrdinalIgnoreCase));
				if(failed == null || baked.Any(kv => uses(kv) && !kv.Value.Fill) || !baked.Any(uses)) return write;
				for(int i = 0; i < baked.Count; i++)
					if(uses(baked[i])) baked[i] = new KeyValuePair<LightBakeGroup, LightBakeOutcome>(baked[i].Key, new LightBakeOutcome(-1, null, 0));
			}
		}

		// The summary shown before anything is written; refusal: why the dialog won't write it, from PrepareChecked
		internal static string Summary(LightBakeWrite write, int sources, string refusal = null)
		{
			List<LightBakeEdit> lit = write.Edits.Where(e => !e.Fill).ToList();
			int planes = lit.Count(e => e.Sidedef == null), sidedefs = lit.Count - planes;
			StringBuilder sb = new StringBuilder();
			sb.AppendLine("Baked: " + planes + " plane(s), " + sidedefs + " sidedef(s), " + lit.Sum(e => e.Names.Count) + " surface(s).");
			if(write.FilledPlanes + write.FilledSidedefs > 0)
				sb.AppendLine("Unlit surfaces baked at their own level: " + write.FilledPlanes + " plane(s), " + write.FilledSidedefs + " sidedef(s).");
			sb.AppendLine("New textures: " + write.NewTextures.Count + ", light patches " + Windows.LightmapBakeForm.FormatBytes(write.LumpBytes)
				+ ", estimated texture memory " + Windows.LightmapBakeForm.FormatBytes(write.TextureBytes) + ".");
			if(write.Unlit > 0) sb.AppendLine("Left as they are, no baked light: " + write.Unlit + ".");
			if(write.Clipped > 0) sb.AppendLine("Light brighter than the engine can show, clipped: " + write.Clipped + ".");
			if(write.RaisedSectors.Count > 0)
				sb.AppendLine("Sector light levels raised so the baked light shows: " + write.RaisedSectors.Count + " (things in them render brighter; Restore puts the levels back).");
			if(write.Refused.Count > 0)
			{
				sb.AppendLine("Refused, left as they are:");
				foreach(var r in write.Refused) sb.AppendLine("  " + r.Key + ": " + r.Value);
			}
			if(write.ShaderRestored > 0) sb.AppendLine("Restored to keep their shader: " + write.ShaderRestored + " plane(s) and sidedef(s).");
			if(write.SwitchRestored > 0) sb.AppendLine("Restored so their switch flips: " + write.SwitchRestored + " sidedef(s).");
			if(write.ShaderTextures.Count > 0)
			{
				sb.AppendLine("Kept the hardware shader on " + write.ShaderTextures.Count + " texture(s)"
					+ (write.StretchedTextures.Count > 0 ? " (" + write.StretchedTextures.Count + " stretched)" : "") + ".");
				sb.AppendLine("The pack's GLDEFS names the mod's shader files: load the mod with the pack, or Zandronum stops at startup.");
			}
			if(refusal != null || !write.HasChanges)
			{
				int changed = write.TerrainUpdated + write.TerrainCleared;
				if(changed > 0) sb.AppendLine("TERRAIN changes to " + changed + " light-baked texture(s) not written"
					+ (refusal == null ? ": terrain alone is nothing to bake." : "."));
			}
			else
			{
				if(write.TerrainCarried > 0)
					sb.AppendLine("TERRAIN (splashes, footclip, damage) carried to " + write.TerrainCarried + " light-baked texture(s)"
						+ (write.TerrainUpdated > 0 ? ", " + write.TerrainUpdated + " updated" : "") + ".");
				if(write.TerrainCleared > 0) sb.AppendLine("TERRAIN removed from " + write.TerrainCleared + " light-baked texture(s).");
			}
			if(write.TerrainBlocked != null) sb.AppendLine("Not carried: " + write.TerrainBlocked + ".");
			if(sources > 0) sb.AppendLine("Light bake sources that spawn in game, skill flags cleared: " + sources + ".");
			return sb.ToString().TrimEnd();
		}
	}
}
