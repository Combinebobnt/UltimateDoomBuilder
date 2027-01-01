using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Geometry;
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
		// Sector levels: each 3D floor's class and viewers, from Plan; after Bake, the 3D floors over the drift tolerance only
		// because an earlier bake holds a viewer raised, and why the write is refused (null when it isn't)
		internal List<ThreeDFloorSide> ThreeDFloors = new List<ThreeDFloorSide>();
		internal int HeldSides;
		internal string Refusal;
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
		// With sector levels (rules), a selection touching a 3D floor unit takes all of it: its viewer sectors and control
		// lines, so a bake or restore never splits a darkened side from its viewers' levels. Returns the sectors it added.
		// Only the sectors the user selected drop their boundary lines; a selected line beside an added sector keeps both sides.
		// lightbaked: whether a texture name is light-baked, so a baked control middle forms a unit whatever its shape.
		internal static int Selection(MapSet map, LightBakeMapRules rules, Func<string, bool> lightbaked, out HashSet<int> sectors, out HashSet<int> linedefs)
		{
			HashSet<int> selected = new HashSet<int>(map.GetSelectedSectors(true).Select(x => x.Index));
			HashSet<int> s = new HashSet<int>(selected);
			List<Linedef> lines = map.GetSelectedLinedefs(true).ToList();
			int added = 0;
			if(rules != null && rules.SectorLevels && s.Count + lines.Count > 0)
			{
				HashSet<Linedef> selectedlines = new HashSet<Linedef>(lines);
				foreach(ThreeDFloorUnit unit in LightTexturePlanner.ThreeDFloorUnits(map, rules, lightbaked))
				{
					if(!unit.Viewers.Any(v => selected.Contains(v.Index)) && !unit.Controls.Any(selectedlines.Contains) && !unit.ViewerLines.Any(selectedlines.Contains)) continue;
					foreach(Sector v in unit.Viewers) if(s.Add(v.Index)) added++;
					foreach(Linedef c in unit.Controls) if(selectedlines.Add(c)) lines.Add(c);
				}
			}
			sectors = s;
			linedefs = new HashSet<int>(lines
				.Where(l => !(l.Front != null && selected.Contains(l.Front.Sector.Index)) && !(l.Back != null && selected.Contains(l.Back.Sector.Index)))
				.Select(l => l.Index));
			return added;
		}

		internal static string SelectionExtended(int added)
		{
			return "Selection extended to " + added + " sector(s) beside 3D floors.";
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
			// The copy's sidedef and sector setters set the open map's changed flag; the copy is no edit
			bool waschanged = General.Map.MapDataChanged;
			MapSet copy;
			Dictionary<int, int> shown = new Dictionary<int, int>();
			try
			{
				copy = map.Clone();
				LightBakeRestore.Restore(copy, manifest, user, rules.SkyFlat, scope);
				// A sector an out-of-scope bake still holds raised keeps showing that level; its surfaces' ambient is the old one
				if(rules.SectorLevels)
					foreach(Sector s in copy.Sectors)
					{
						int from = LightBakeRestore.RaisedFrom(manifest, user, s, rules.SkyFlat);
						if(from < 0) continue;
						shown[s.Index] = s.Brightness;
						s.Brightness = from;
					}
			}
			finally
			{
				if(!waschanged && General.Map.MapDataChanged) General.Map.ForceMapIsChangedFalse();
			}
			ILightBakeSource cloned = new ClonedMapBakeSource(source, copy, map);
			HashSet<string> baked = new HashSet<string>(LightBakeBases.BaseNames(manifest).Keys, StringComparer.OrdinalIgnoreCase);
			LightBakeBaseResolver refusing = RefuseBakedNames(resolve, baked);
			List<LightBakeGroup> groups = LightTexturePlanner.Plan(copy,
				copy.Sectors.Where(s => scope.Plane(s, false)).ToList(),
				copy.Sectors.Where(s => scope.Plane(s, true)).ToList(),
				copy.Sidedefs.Where(sd => scope.Side(sd)).ToList(),
				cloned, refusing, rules);
			// The resolver may read the loaded resources, so 3D floors are classified here on the UI thread
			List<ThreeDFloorSide> ffloors = rules.SectorLevels ? LightTexturePlanner.ThreeDFloorSides(copy, rules, sd => scope.Side(sd), refusing) : new List<ThreeDFloorSide>();
			return new LightTextureBakePlan { Planned = copy, Source = cloned, Scope = scope, Rules = rules, Groups = groups, Shown = shown, ThreeDFloors = ffloors };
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
			Dictionary<Sector, int> start = levels.ToDictionary(kv => kv.Key, kv => kv.Value.New);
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
			CheckThreeDFloors(plan, levels, start);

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
			DarkenThreeDFloorSides(plan, levels);
		}

		// How far a 3D floor's side may drift from its look before the bake, relative, on any face it's seen on
		internal const double ThreeDFloorSideTolerance = 0.25;

		// The factor f for a darkenable 3D floor's side texture that minimises the worst |f * shown(new) / shown(old) - 1| over
		// its viewers (the harmonic mean of the extreme per-face factors), and that worst drift. level: a viewer sector's
		// levels, null when it shows its own.
		internal static double ThreeDFloorSideFactor(ThreeDFloorSide f, Func<Sector, LightBakeSectorLevel> level, LightBakeMapRules rules, out double drift)
		{
			double lo = double.MaxValue, hi = double.MinValue;
			foreach(Sidedef sd in f.Viewers)
			{
				LightBakeSectorLevel viewer = level(sd.Sector);
				int transferred;
				bool absolute = f.TransferredLight.TryGetValue(sd, out transferred);
				if(viewer == null || !viewer.Raised || (absolute && transferred < 0)) { lo = Math.Min(lo, 1); hi = Math.Max(hi, 1); continue; }
				int rel = LightTexturePlanner.FakeContrast(sd, rules);
				double before = absolute ? LightCurves.ZandronumGlShown(transferred, rel, viewer.Old) : LightCurves.ZandronumGlShown(viewer.Old, rel);
				double after = absolute ? LightCurves.ZandronumGlShown(transferred, rel, viewer.New) : LightCurves.ZandronumGlShown(viewer.New, rel);
				double r = before > 0 ? after / before : double.PositiveInfinity;
				lo = Math.Min(lo, r); hi = Math.Max(hi, r);
			}
			if(lo == double.MaxValue || double.IsInfinity(hi)) { drift = double.IsInfinity(hi) ? double.PositiveInfinity : 0; return 1; }
			double factor = Math.Min(1, 2 / (lo + hi));
			drift = Math.Max(Math.Abs(factor * lo - 1), Math.Abs(factor * hi - 1));
			return factor;
		}

		// After pass one: a darkenable 3D floor whose viewers' raises drift its side over the tolerance resets every viewer pass one
		// raised, until nothing changes (a reset only lowers, so this ends). A fixed one with a viewer held raised refuses the write.
		private static void CheckThreeDFloors(LightTextureBakePlan plan, Dictionary<Sector, LightBakeSectorLevel> levels, Dictionary<Sector, int> start)
		{
			LightBakeSectorLevel level;
			Func<Sector, LightBakeSectorLevel> of = ViewerLevel(plan, levels);
			foreach(ThreeDFloorSide f in plan.ThreeDFloors)
				if(f.Kind == ThreeDFloorKind.Fixed && f.InScope
					&& f.Targets.SelectMany(t => t.Sidedefs).Any(sd => sd.Other != null && of(sd.Other.Sector) != null && of(sd.Other.Sector).Raised))
					plan.Refusal = ThreeDFloorHeldRefusal;
			List<ThreeDFloorSide> dark = plan.ThreeDFloors.Where(f => f.Kind == ThreeDFloorKind.Darkenable).ToList();
			bool changed = true;
			while(changed)
			{
				changed = false;
				foreach(ThreeDFloorSide f in dark)
				{
					double drift;
					ThreeDFloorSideFactor(f, of, plan.Rules, out drift);
					if(drift <= ThreeDFloorSideTolerance) continue;
					foreach(Sidedef sd in f.Viewers)
						if(levels.TryGetValue(sd.Sector, out level) && level.New != start[sd.Sector]) { level.New = start[sd.Sector]; changed = true; }
				}
			}
			plan.HeldSides = dark.Count(f => { double drift; ThreeDFloorSideFactor(f, of, plan.Rules, out drift); return drift > ThreeDFloorSideTolerance; });
		}

		// A viewer's levels: the bake's, else the level an earlier bake holds it at though none of its surfaces is in scope
		private static Func<Sector, LightBakeSectorLevel> ViewerLevel(LightTextureBakePlan plan, Dictionary<Sector, LightBakeSectorLevel> levels)
		{
			return s =>
			{
				LightBakeSectorLevel level;
				int shown;
				if(levels.TryGetValue(s, out level)) return level;
				if(!plan.Shown.TryGetValue(s.Index, out shown)) return null;
				return new LightBakeSectorLevel { Old = Math.Max(0, Math.Min(255, s.Brightness)), New = shown };
			};
		}

		internal const string ThreeDFloorHeldRefusal = "A 3D floor's side texture can't be darkened for the sectors an earlier bake raised beside it: restore them first.";

		// After pass two: each darkenable 3D floor with a raised viewer gets its control middle as a uniform patch of its factor,
		// in place of the control sidedef's refused group. A factor that rounds to white writes nothing.
		private static void DarkenThreeDFloorSides(LightTextureBakePlan plan, Dictionary<Sector, LightBakeSectorLevel> levels)
		{
			Func<Sector, LightBakeSectorLevel> of = ViewerLevel(plan, levels);
			foreach(ThreeDFloorSide f in plan.ThreeDFloors)
			{
				if(f.Kind != ThreeDFloorKind.Darkenable || !f.Viewers.Any(sd => of(sd.Sector) != null && of(sd.Sector).Raised)) continue;
				double drift;
				float factor = (float)ThreeDFloorSideFactor(f, of, plan.Rules, out drift);
				int[] patch = LightTextureBaker.UniformPatch(f.Base.Width, f.Base.Height, factor, 1f);
				int i = plan.Baked.FindIndex(kv => kv.Key.Sidedef == f.Control.Front);
				if(patch == null || i < 0) continue;
				Sidedef control = f.Control.Front;
				int controllevel = Math.Max(0, Math.Min(255, control.Sector.Brightness));
				LightBakeGroup g = new LightBakeGroup(control);
				g.Parts.Add(new LightBakePart(LightBakeSurface.Middle, f.Base, f.Base.Width, f.Base.Height, controllevel, 0f, new LightTextureTriangle[0]));
				plan.Baked[i] = new KeyValuePair<LightBakeGroup, LightBakeOutcome>(g, new LightBakeOutcome(controllevel, new[] { patch }, 0, threedfloorside: true));
			}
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
		// a masked middle, a light special or a neighbour's that reads it, a surface out of scope, a fixed 3D floor target's
		// neighbour or a viewer of an untouched one, or that is a light transfer source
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
			result.UnionWith(PolyobjectSectors(plan.Planned, plan.Rules));
			// A 3D floor's sides show the level of the sector they're seen from (gl_walls.cpp BuildFFBlock); darkenable ones
			// are checked after pass one instead, and untouched ones hold only the sectors that see their sides
			foreach(ThreeDFloorSide f in plan.ThreeDFloors)
			{
				if(f.Kind == ThreeDFloorKind.Fixed)
				{
					foreach(Sector t in f.Targets)
						foreach(Sidedef sd in t.Sidedefs) if(sd.Other != null) result.Add(sd.Other.Sector);
				}
				else if(f.Kind == ThreeDFloorKind.Untouched)
					foreach(Sidedef viewer in f.Viewers) result.Add(viewer.Sector);
			}
			foreach(Sector s in plan.Planned.Sectors)
			{
				if(LightTexturePlanner.IsLightSpecial(s.Effect) || !Covered(s, false, plan) || !Covered(s, true, plan)) { result.Add(s); continue; }
				foreach(Sidedef sd in s.Sidedefs)
					if(!plan.Scope.Side(sd) || (sd.Other != null && !string.IsNullOrEmpty(sd.MiddleTexture) && sd.MiddleTexture != "-")) { result.Add(s); break; }
			}
			return result;
		}

		// Polyobject walls show the level of each sector they overlap (gl_bsp.cpp): those within its radius of its spawn spot
		// and of one move special's path, mirrors both ways. ACS and repeated moves aren't seen.
		internal static HashSet<Sector> PolyobjectSectors(MapSet map, LightBakeMapRules rules)
		{
			HashSet<Sector> result = new HashSet<Sector>();
			bool hexen = rules.HexenPolyobjectThings;
			Dictionary<int, Vector2D> anchors = new Dictionary<int, Vector2D>();
			Dictionary<int, List<Vector2D>> spots = new Dictionary<int, List<Vector2D>>();
			foreach(Thing t in map.Things)
			{
				Vector2D p = new Vector2D(t.Position.x, t.Position.y);
				if(t.Type == 9300 || (hexen && t.Type == 3000)) anchors[t.AngleDoom] = p;
				else if((t.Type >= 9301 && t.Type <= 9303) || (hexen && (t.Type == 3001 || t.Type == 3002)))
				{
					List<Vector2D> list;
					if(!spots.TryGetValue(t.AngleDoom, out list)) spots.Add(t.AngleDoom, list = new List<Vector2D>());
					list.Add(p);
				}
			}
			if(spots.Count == 0) return result;

			// Each polyobject's vertices and the polyobject its moves mirror to
			Dictionary<int, List<Vector2D>> vertices = new Dictionary<int, List<Vector2D>>();
			Dictionary<int, int> mirror = new Dictionary<int, int>(), explicitorder = new Dictionary<int, int>();
			// Zandronum reads no ExplicitLine of a polyobject that has a StartLine
			HashSet<int> started = new HashSet<int>(map.Linedefs.Where(l => rules.Action(l) == 1).Select(l => rules.Args(l)[0]));
			Action<int, Vertex> add = (po, v) =>
			{
				List<Vector2D> list;
				if(!vertices.TryGetValue(po, out list)) vertices.Add(po, list = new List<Vector2D>());
				list.Add(v.Position);
			};
			foreach(Linedef l in map.Linedefs)
			{
				int action = rules.Action(l);
				int[] a = rules.Args(l);
				if(action == 1)
				{
					foreach(Sidedef sd in LightTexturePlanner.PolyobjectSides(l)) { add(a[0], sd.Line.Start); add(a[0], sd.Line.End); }
					if(a[1] != 0) mirror[a[0]] = a[1];
				}
				else if(action == 5 && !started.Contains(a[0]))
				{
					add(a[0], l.Start); add(a[0], l.End);
					// Zandronum takes the mirror from the line first in order, none when that line has none (po_man.cpp)
					int order;
					if(!explicitorder.TryGetValue(a[0], out order) || a[1] < order)
					{
						explicitorder[a[0]] = a[1];
						if(a[2] != 0) mirror[a[0]] = a[2];
						else mirror.Remove(a[0]);
					}
				}
			}

			// Displacements by polyobject: one per move special, absolute targets taken from the first spawn spot
			Dictionary<int, List<Vector2D>> moves = new Dictionary<int, List<Vector2D>>();
			Action<int, int[]> special = (action, a) =>
			{
				List<Vector2D> delta = new List<Vector2D>();
				List<Vector2D> from;
				double angle = a[2] * Math.PI / 128.0;
				switch(action)
				{
					case 4: case 8: case 92: delta.Add(new Vector2D(Math.Cos(angle), Math.Sin(angle)) * a[3]); break; // Polyobj_Move, DoorSlide, OR_Move
					case 6: case 93: delta.Add(new Vector2D(Math.Cos(angle), Math.Sin(angle)) * (a[3] * 8.0)); break; // Polyobj_MoveTimes8, OR_
					case 88: case 89: // Polyobj_MoveTo, OR_
						if(spots.TryGetValue(a[0], out from)) delta.Add(new Vector2D(a[2], a[3]) - from[0]);
						break;
					case 86: case 59: // Polyobj_MoveToSpot, OR_
						if(a[2] != 0 && spots.TryGetValue(a[0], out from))
							foreach(Thing t in map.Things) if(t.Tag == a[2]) delta.Add(new Vector2D(t.Position.x, t.Position.y) - from[0]);
						break;
				}
				if(delta.Count == 0) return;
				// A mirror moves the opposite way, and its own mirror the same way again: both ways covers the chain
				HashSet<int> chain = new HashSet<int>();
				int next = a[0];
				while(chain.Add(next) && mirror.TryGetValue(next, out next)) { }
				foreach(int po in chain)
				{
					List<Vector2D> list;
					if(!moves.TryGetValue(po, out list)) moves.Add(po, list = new List<Vector2D>());
					foreach(Vector2D d in delta) { list.Add(d); if(po != a[0]) list.Add(-d); }
				}
			};
			foreach(Linedef l in map.Linedefs) special(rules.Action(l), rules.Args(l));
			foreach(Thing t in map.Things) special(t.Action, t.Args);

			foreach(var kv in spots)
			{
				Vector2D anchor;
				List<Vector2D> points;
				if(!anchors.TryGetValue(kv.Key, out anchor) || !vertices.TryGetValue(kv.Key, out points)) continue;
				double radius = points.Max(v => Vector2D.Distance(v, anchor));
				List<Vector2D> deltas;
				if(!moves.TryGetValue(kv.Key, out deltas)) deltas = new List<Vector2D>();
				foreach(Vector2D spot in kv.Value)
				{
					Overlapped(map, spot, spot, radius, result);
					foreach(Vector2D d in deltas) Overlapped(map, spot, spot + d, radius, result);
				}
			}
			return result;
		}

		// Adds every sector a disc of radius swept from a to b overlaps: one holding a, or with a boundary line within radius
		private static void Overlapped(MapSet map, Vector2D a, Vector2D b, double radius, HashSet<Sector> result)
		{
			Dictionary<Sector, int> crossings = new Dictionary<Sector, int>();
			foreach(Linedef l in map.Linedefs)
			{
				Vector2D v1 = l.Start.Position, v2 = l.End.Position;
				Sector front = l.Front != null ? l.Front.Sector : null, back = l.Back != null ? l.Back.Sector : null;
				if(front == back) continue;
				if(SegmentDistance(a, b, v1, v2) <= radius)
				{
					if(front != null) result.Add(front);
					if(back != null) result.Add(back);
				}
				// A ray from a towards +x crosses the boundary of each sector holding a an odd number of times
				if((v1.y > a.y) != (v2.y > a.y) && v1.x + (a.y - v1.y) * (v2.x - v1.x) / (v2.y - v1.y) > a.x)
				{
					if(front != null) crossings[front] = (crossings.TryGetValue(front, out int n) ? n : 0) + 1;
					if(back != null) crossings[back] = (crossings.TryGetValue(back, out int m) ? m : 0) + 1;
				}
			}
			foreach(var kv in crossings) if(kv.Value % 2 == 1) result.Add(kv.Key);
		}

		private static double SegmentDistance(Vector2D a0, Vector2D a1, Vector2D b0, Vector2D b1)
		{
			Func<Vector2D, Vector2D, Vector2D, double> point = (p, v1, v2) => v1 == v2 ? Vector2D.Distance(p, v1) : Line2D.GetDistanceToLine(v1, v2, p, true);
			if(a0 != a1 && b0 != b1 && Line2D.GetIntersection(a0, a1, b0.x, b0.y, b1.x, b1.y)) return 0;
			return Math.Min(Math.Min(point(a0, b0, b1), point(a1, b0, b1)), Math.Min(point(b0, a0, a1), point(b1, a0, a1)));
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

		// Prepares from manifesttext and checks dependencies. A failing base only fills use drops those fills and prepares again;
		// one a lit group, or a fill in a raised sector (its base would show the raised level), uses fails the write.
		internal static LightBakeWrite PrepareChecked(string manifesttext, IList<KeyValuePair<LightBakeGroup, LightBakeOutcome>> baked,
			Func<GeneratedManifest, LightBakeWrite> prepare, Func<GeneratedManifest, string, ICollection<string>, string> check, out string refusal,
			IDictionary<int, LightBakeSectorLevel> levels = null)
		{
			LightBakeSectorLevel level;
			Func<LightBakeGroup, bool> raised = g => levels != null && levels.TryGetValue(g.Sector.Index, out level) && level.Raised;
			while(true)
			{
				LightBakeWrite write = prepare(GeneratedManifest.Parse(manifesttext));
				string failed;
				refusal = DependencyRefusal(write, (name, patches) => check(write.Manifest, name, patches), out failed);
				if(refusal == null) return write;
				Func<KeyValuePair<LightBakeGroup, LightBakeOutcome>, bool> uses = kv => kv.Value != null && kv.Value.Level >= 0
					&& kv.Key.Parts.Any(p => string.Equals(p.Base.Name, failed, StringComparison.OrdinalIgnoreCase));
				// A darkened 3D floor side can't drop either: raised viewers would see it bright
				if(failed == null || baked.Any(kv => uses(kv) && (!kv.Value.Fill || raised(kv.Key) || kv.Value.ThreeDFloorSide)) || !baked.Any(uses)) return write;
				for(int i = 0; i < baked.Count; i++)
					if(uses(baked[i])) baked[i] = new KeyValuePair<LightBakeGroup, LightBakeOutcome>(baked[i].Key, new LightBakeOutcome(-1, null, 0));
			}
		}

		// The summary shown before anything is written; refusal: why the dialog won't write it, from PrepareChecked
		internal static string Summary(LightBakeWrite write, int sources, string refusal = null, int heldsides = 0)
		{
			List<LightBakeEdit> lit = write.Edits.Where(e => !e.Fill).ToList();
			int planes = lit.Count(e => e.Sidedef == null), sidedefs = lit.Count - planes;
			StringBuilder sb = new StringBuilder();
			sb.AppendLine("Baked: " + planes + " plane(s), " + sidedefs + " sidedef(s), " + lit.Sum(e => e.Names.Count) + " surface(s).");
			if(write.FilledPlanes + write.FilledSidedefs > 0)
				sb.AppendLine((write.SectorLevels ? "Unlit surfaces baked at their sector's level: " : "Unlit surfaces baked at their own level: ") + write.FilledPlanes + " plane(s), " + write.FilledSidedefs + " sidedef(s).");
			sb.AppendLine("New textures: " + write.NewTextures.Count + ", light patches " + Windows.LightmapBakeForm.FormatBytes(write.LumpBytes)
				+ ", estimated texture memory " + Windows.LightmapBakeForm.FormatBytes(write.TextureBytes) + ".");
			if(write.Unlit > 0) sb.AppendLine("Left as they are, no baked light: " + write.Unlit + ".");
			if(write.Clipped > 0) sb.AppendLine("Light brighter than the engine can show, clipped: " + write.Clipped + ".");
			if(write.RaisedSectors.Count > 0)
				sb.AppendLine("Sector light levels raised so the baked light shows: " + write.RaisedSectors.Count + " (things in them render brighter; Restore puts the levels back).");
			if(write.DarkenedSides > 0) sb.AppendLine("3D floor sides darkened to match raised neighbours: " + write.DarkenedSides + ".");
			if(heldsides > 0) sb.AppendLine("3D floor sides over tolerance, kept for a held level: " + heldsides + ".");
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
