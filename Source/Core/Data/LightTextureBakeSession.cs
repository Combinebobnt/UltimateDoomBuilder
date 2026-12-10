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
			MapSet copy = map.Clone();			LightBakeRestore.Restore(copy, manifest, user, rules.SkyFlat, scope);
			ILightBakeSource cloned = new ClonedMapBakeSource(source, copy, map);
			HashSet<string> baked = new HashSet<string>(LightBakeBases.BaseNames(manifest).Keys, StringComparer.OrdinalIgnoreCase);
			List<LightBakeGroup> groups = LightTexturePlanner.Plan(copy,
				copy.Sectors.Where(s => scope.Plane(s, false)).ToList(),
				copy.Sectors.Where(s => scope.Plane(s, true)).ToList(),
				copy.Sidedefs.Where(sd => scope.Side(sd)).ToList(),
				cloned, RefuseBakedNames(resolve, baked), rules);
			return new LightTextureBakePlan { Planned = copy, Source = cloned, Scope = scope, Rules = rules, Groups = groups };
		}

		// Rasterizes every group that isn't refused; progress gets the groups done so far. Safe off the UI thread.
		internal static void Bake(LightTextureBakePlan plan, LightCurve target, CancellationToken cancel, Action<int> progress)
		{
			List<KeyValuePair<LightBakeGroup, LightBakeOutcome>> baked = new List<KeyValuePair<LightBakeGroup, LightBakeOutcome>>(plan.Groups.Count);
			for(int i = 0; i < plan.Groups.Count; i++)
			{
				cancel.ThrowIfCancellationRequested();
				LightBakeGroup g = plan.Groups[i];
				baked.Add(new KeyValuePair<LightBakeGroup, LightBakeOutcome>(g, g.Refusal == null ? LightTexturePlanner.Bake(g, plan.Source, target, cancel) : null));
				if(progress != null) progress(i + 1);
			}
			plan.Baked = baked;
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
			HashSet<string> patches = new HashSet<string>(write.Lumps.Select(l => l.Name), StringComparer.OrdinalIgnoreCase);
			HashSet<string> bases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach(string name in write.NewTextures)
			{
				GeneratedEntry entry = write.Manifest.Find(name);
				if(entry == null || entry.Light == null || !bases.Add(entry.Light.Base)) continue;
				string refusal = check(name, patches);
				if(refusal != null) return refusal;
			}
			return null;
		}

		// The summary shown before anything is written
		internal static string Summary(LightBakeWrite write, int sources)
		{
			int planes = write.Edits.Count(e => e.Sidedef == null), sidedefs = write.Edits.Count - planes;
			StringBuilder sb = new StringBuilder();
			sb.AppendLine("Baked: " + planes + " plane(s), " + sidedefs + " sidedef(s), " + write.Edits.Sum(e => e.Names.Count) + " surface(s).");
			sb.AppendLine("New textures: " + write.NewTextures.Count + ", light patches " + Windows.LightmapBakeForm.FormatBytes(write.LumpBytes)
				+ ", estimated texture memory " + Windows.LightmapBakeForm.FormatBytes(write.TextureBytes) + ".");
			if(write.Unlit > 0) sb.AppendLine("Left as they are, no baked light: " + write.Unlit + ".");
			if(write.Clipped > 0) sb.AppendLine("Light brighter than the engine can show, clipped: " + write.Clipped + ".");
			if(write.Refused.Count > 0)
			{
				sb.AppendLine("Refused, left as they are:");
				foreach(var r in write.Refused) sb.AppendLine("  " + r.Key + ": " + r.Value);
			}
			if(write.ShaderRestored > 0) sb.AppendLine("Restored to keep their shader: " + write.ShaderRestored + " plane(s) and sidedef(s).");
			if(write.ShaderTextures.Count > 0)
			{
				sb.AppendLine("Kept the hardware shader on " + write.ShaderTextures.Count + " texture(s)"
					+ (write.StretchedTextures.Count > 0 ? " (" + write.StretchedTextures.Count + " stretched)" : "") + ".");
				sb.AppendLine("The pack's GLDEFS names the mod's shader files: load the mod with the pack, or Zandronum stops at startup.");
			}
			if(sources > 0) sb.AppendLine("Light bake sources that spawn in game, skill flags cleared: " + sources + ".");
			return sb.ToString().TrimEnd();
		}
	}
}
