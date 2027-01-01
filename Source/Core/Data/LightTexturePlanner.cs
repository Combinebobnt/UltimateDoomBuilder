using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;

namespace CodeImp.DoomBuilder.Data
{
	internal enum LightBakeSurface { Floor, Ceiling, Upper, Middle, Lower }

	// What the planner reads from a bake: GL subsector flats, wall corners and atlas samples.
	internal interface ILightBakeSource
	{
		LightmapFlat GetFlat(int sector, bool ceiling);
		Vector2D[] GetWallCorners(int sidedef, LightmapWallPart part, out int layer);
		Vector3f Sample(int layer, Vector2D uv);
	}

	internal sealed class LightBakeBase
	{
		internal readonly string Name;
		internal readonly int Width, Height;
		// SHA-256 of the pixels the composite tiles; empty in planner tests
		internal readonly string Hash;
		internal readonly bool WorldPanning;
		// The GLDEFS HardwareShader the LB texture carries; null with space None when there is none
		internal readonly string Shader;
		internal readonly LightBakeShaderSpace ShaderSpace;
		internal readonly float ShaderSpeed;
		// The TERRAIN floor mapping the LB texture carries; empty when none
		internal readonly string Terrain;
		internal LightBakeBase(string name, int width, int height, string hash = "", bool worldpanning = false,
			string shader = null, LightBakeShaderSpace shaderspace = LightBakeShaderSpace.None, float shaderspeed = 1, string terrain = null)
		{
			Name = name; Width = width; Height = height; Hash = hash ?? string.Empty; WorldPanning = worldpanning;
			Terrain = terrain ?? string.Empty;
			Shader = string.IsNullOrEmpty(shader) ? null : shader;
			ShaderSpace = Shader == null ? LightBakeShaderSpace.None : shaderspace;
			ShaderSpeed = Shader == null ? 1 : shaderspeed;
		}
	}

	// Null with a refusal when the base can't be a composite's tiled patch (scaled, translucent, animated, ambiguous).
	internal delegate LightBakeBase LightBakeBaseResolver(string name, bool flat, out string refusal);

	internal sealed class LightBakePart
	{
		internal readonly LightBakeSurface Surface;
		internal readonly LightBakeBase Base;
		internal readonly int Width, Height, SourceLevel;
		internal readonly float Ambient;
		internal readonly LightTextureTriangle[] Triangles;

		internal LightBakePart(LightBakeSurface surface, LightBakeBase basetex, int width, int height, int sourcelevel, float ambient, LightTextureTriangle[] triangles)
		{
			Surface = surface; Base = basetex; Width = width; Height = height;
			SourceLevel = sourcelevel; Ambient = ambient; Triangles = triangles;
		}

		internal long RasterBytes { get { return (long)Width * Height * LightTexturePlanner.BytesPerTexel; } }
	}

	// One plane, or every visible part of one sidedef, which share one light level. Refusal is null when it can bake.
	internal sealed class LightBakeGroup
	{
		internal readonly Sector Sector;
		internal readonly Sidedef Sidedef;
		internal readonly bool Ceiling;
		internal readonly List<LightBakePart> Parts = new List<LightBakePart>();
		internal string Refusal { get; set; }
		// The bake has no lightmap for it: its parts are base-size, with no triangles, for a fill
		internal bool Unlit { get; set; }

		internal LightBakeGroup(Sector sector, bool ceiling) { Sector = sector; Ceiling = ceiling; }
		internal LightBakeGroup(Sidedef sidedef) { Sidedef = sidedef; Sector = sidedef.Sector; }

		internal long RasterBytes { get { return Parts.Sum(p => p.RasterBytes); } }
	}

	// Level -1: untouched. A null patch: the base suffices at Level. A fill's patches are base-size and uniform.
	internal sealed class LightBakeOutcome
	{
		internal readonly int Level, Clipped;
		internal readonly int[][] Patches;
		internal readonly bool Fill;
		// A fill on a 3D floor's control middle, darkened for the raised sectors its sides are seen from
		internal readonly bool ThreeDFloorSide;
		internal LightBakeOutcome(int level, int[][] patches, int clipped, bool fill = false, bool threedfloorside = false)
		{
			Level = level; Patches = patches; Clipped = clipped; Fill = fill || threedfloorside; ThreeDFloorSide = threedfloorside;
		}
	}

	// NoConstraint: the sides draw nothing a level changes (fog, thin, no texture, alpha 0). Darkenable: one darkened copy of
	// the control middle can follow its viewers. Fixed: every bordering sector keeps its level. Untouched: the control side
	// is out of scope, so the bake doesn't change it.
	internal enum ThreeDFloorKind { NoConstraint, Darkenable, Fixed, Untouched }

	internal sealed class ThreeDFloorSide
	{
		internal Linedef Control;
		internal ThreeDFloorKind Kind;
		internal bool InScope;
		// The control middle's base, Darkenable only
		internal LightBakeBase Base;
		internal readonly List<Sector> Targets = new List<Sector>();
		// Sidedefs of non-target sectors across a line from a target; darkenable-shaped ones (Darkenable, Untouched) only where the heights overlap the opening
		internal readonly List<Sidedef> Viewers = new List<Sidedef>();
		// Viewers whose wall light a Transfer_WallLight sets, with that level (-1: no fake contrast either), so a raise of their
		// sector changes their face only through the contrast it drops from 253
		internal readonly Dictionary<Sidedef, int> TransferredLight = new Dictionary<Sidedef, int>();
	}

	internal sealed class ThreeDFloorUnit
	{
		internal readonly List<Linedef> Controls = new List<Linedef>();
		internal readonly HashSet<Sector> Viewers = new HashSet<Sector>();
		internal readonly HashSet<Linedef> ViewerLines = new HashSet<Linedef>();
	}

	internal sealed class LightBakeMapRules
	{
		internal string SkyFlat = "F_SKY1";
		internal string LowerUnpeggedFlag = "dontpegbottom", UpperUnpeggedFlag = "dontpegtop";
		internal bool SmoothLighting, MapFog, OutsideFog;
		internal int HorizWallShade = -16, VertWallShade = 16;
		internal LightCurve Source = LightCurves.UZDoomGl;
		internal bool BakeLightSpecials, BakeGlowingPlanes, BakeStretchedShaders;
		// Plans drawn surfaces the bake didn't light as Unlit groups, which the session fills near lit ones
		internal bool FillUnlit;
		// A Doom- or Hexen-format map: a surface shows its sector's level (a wall plus fake contrast), so the bake raises
		// sector levels instead of setting surface fields, and plans every drawn surface
		internal bool SectorLevels;
		internal bool PlansUnlit { get { return FillUnlit || SectorLevels; } }
		// Things 3000-3002 are polyobject anchors and spawn spots, as Zandronum reads them in the Hexen game only
		internal bool HexenPolyobjectThings;
		internal Func<int, int, bool> SectorTagArgument = (action, arg) => false;
		// GLDEFS gives the sector's floor or ceiling flat a glow
		internal Func<Sector, bool, bool> GldefsGlow = (s, ceiling) => false;
		// The engine finds a switch by its texture name, so a light-baked copy never flips
		internal Func<string, bool> SwitchTexture = name => false;
		// The terrain a TERRAIN floor line maps a flat to, or null; and whether a flat is loaded now
		internal Func<string, string> FloorTerrain = name => null;
		internal Func<string, bool> BaseLoaded = name => true;
		// Whether a loaded mod maps flats apart from the engine table; without one, no terrain is cleared
		internal Func<bool> TerrainLoaded = () => true;
		// A Hexen-format map's lines as its UDMF twin reads them, by linedef index (IDs from Line_SetIdentification and ID
		// args, a 3D floor tag's high byte); null reads the lines as they are
		internal IList<Map.Conversion.LineRecord> ConvertedLines;

		internal int Action(Linedef l) { return ConvertedLines != null ? ConvertedLines[l.Index].Action : l.Action; }
		internal int[] Args(Linedef l) { return ConvertedLines != null ? ConvertedLines[l.Index].Args : l.Args; }
		internal IList<int> Ids(Linedef l) { return ConvertedLines != null ? ConvertedLines[l.Index].Tags : l.Tags; }

		internal static LightBakeMapRules FromMap(MapManager map)
		{
			GZBuilder.Data.MapInfo info = map.Data.MapInfo;
			return new LightBakeMapRules
			{
				SkyFlat = map.Config.SkyFlatName,
				LowerUnpeggedFlag = map.Config.LowerUnpeggedFlag,
				UpperUnpeggedFlag = map.Config.UpperUnpeggedFlag,
				SmoothLighting = info.SmoothLighting,
				MapFog = info.HasFadeColor,
				OutsideFog = info.HasOutsideFogColor,
				HorizWallShade = info.EvenLighting ? 0 : info.HorizWallShade,
				VertWallShade = info.EvenLighting ? 0 : info.VertWallShade,
				SectorTagArgument = (action, arg) =>
				{
					Config.LinedefActionInfo ai = map.Config.GetLinedefActionInfo(action);
					return ai != null && arg < ai.Args.Length && ai.Args[arg].Used && ai.Args[arg].Type == (int)Types.UniversalType.SectorTag;
				},
				GldefsGlow = (s, ceiling) => map.Data.GlowingFlats != null && map.Data.GlowingFlats.ContainsKey(ceiling ? s.LongCeilTexture : s.LongFloorTexture),
				SwitchTexture = map.Data.IsSwitchTexture,
				FloorTerrain = map.Data.FloorTerrain,
				BaseLoaded = map.Data.GetFlatExists,
				TerrainLoaded = () => map.Data.HasModFloorTerrain,
				ConvertedLines = ConvertedLinesOf(map),
				SectorLevels = !(map.FormatInterface is IO.UniversalMapSetIO),
				HexenPolyobjectThings = map.Config.BaseGame == Config.GameType.HEXEN,
			};
		}

		private static IList<Map.Conversion.LineRecord> ConvertedLinesOf(MapManager map)
		{
			string unavailable;
			Map.Conversion.BakeInputConversion conversion = map.LightBakeConversion(out unavailable);
			return conversion != null ? conversion.Plan(map.Map).Lines : null;
		}
	}

	internal static class LightTexturePlanner
	{
		internal const int BytesPerTexel = 20; // light (12) and score (4) while rasterizing, then the patch (4)
		internal const long GroupBudget = (long)LightTextureBaker.MaxSize * LightTextureBaker.MaxSize * BytesPerTexel;

		internal const string Sky = "sky", LightSpecial = "light special",
			LightTransfer = "light transfer target", Fog = "fog", Coloured = "coloured light", Desaturated = "desaturated",
			Glow = "glowing plane", SurfaceColour = "surface colour", Slope = "sloped", ThreeDFloor = "3D floor",
			HeightTransfer = "height transfer", Moved = "changed by a special", MaskedMiddle = "masked middle",
			ScaledPart = "scaled wall part", WallLightTransfer = "wall light transfer target", NoSize = "no destination size",
			TooLarge = "over 4096 texels", OverBudget = "over the memory budget", Scrolled = "scrolled", Polyobject = "polyobject",
			TooManyTiles = "over 4096 base tiles", NoRecord = "baked before, record missing", TextureSpaceShader = "texture-space shader",
			Switch = "switch texture";
		internal const int MaxTiles = 4096;

		private static readonly HashSet<int> lightspecials = new HashSet<int> { 1, 2, 3, 4, 65, 66, 67, 68, 72, 76, 77, 81, 197, 198, 199 };
		// Sector-tag specials that change neither geometry, light nor mapping: teleports, reflection, damage, gravity, wind, friction, current, pusher.
		private static readonly HashSet<int> harmlessspecials = new HashSet<int> { 39, 70, 71, 78, 154, 159, 214, 216, 218, 219, 220, 227 };
		private static readonly HashSet<int> harmlessinits = new HashSet<int> { 0, 2, 255 }; // Static_Init gravity, damage, sky transfer
		private static readonly HashSet<int> slopethings = new HashSet<int> { 1500, 1501, 1504, 1505, 9500, 9501, 9502, 9503, 9510, 9511, 9530, 9531 };
		private static readonly string[] colourfields = { "color_floor", "color_ceiling", "color_walltop", "color_wallbottom", "color_sprites" };

		// Sector-wide reasons refuse its planes and walls; Floor/Ceiling only that plane; Neighbour the walls beside it.
		internal sealed class SectorRefusal
		{
			internal string Sector, Floor, Ceiling, Neighbour;
		}

		internal static Dictionary<Sector, SectorRefusal> SectorRefusals(MapSet map, LightBakeMapRules rules)
		{
			Dictionary<Sector, SectorRefusal> result = new Dictionary<Sector, SectorRefusal>();
			Dictionary<int, List<Sector>> bytag = new Dictionary<int, List<Sector>>();
			foreach(Sector s in map.Sectors)
				foreach(int tag in s.Tags)
				{
					if(tag == 0) continue;
					List<Sector> list;
					if(!bytag.TryGetValue(tag, out list)) bytag.Add(tag, list = new List<Sector>());
					list.Add(s);
				}
			Func<Sector, SectorRefusal> get = s =>
			{
				SectorRefusal r;
				if(!result.TryGetValue(s, out r)) result.Add(s, r = new SectorRefusal());
				return r;
			};
			Action<Sector, string> whole = (s, reason) => { if(s != null) { SectorRefusal r = get(s); r.Sector = r.Sector ?? reason; r.Neighbour = r.Neighbour ?? reason; } };
			Action<int, string> tagged = (tag, reason) =>
			{
				List<Sector> list;
				if(tag != 0 && bytag.TryGetValue(tag, out list)) foreach(Sector s in list) whole(s, reason);
			};

			foreach(Sector s in map.Sectors)
			{
				int special = s.Effect & 0xff;
				if(lightspecials.Contains(special) && !rules.BakeLightSpecials) get(s).Sector = get(s).Sector ?? LightSpecial;
				if(special == 74 || special == 78) whole(s, Moved);
				if(special == 84 || (special >= 201 && special <= 229)) get(s).Floor = get(s).Floor ?? Scrolled;
				if(Number(s.Fields, "fadecolor", 0) != 0 || rules.MapFog || (rules.OutsideFog && (s.CeilTexture == rules.SkyFlat || special == 87)))
					get(s).Sector = get(s).Sector ?? Fog;
				if(Number(s.Fields, "lightcolor", 0xffffff) != 0xffffff) get(s).Sector = get(s).Sector ?? Coloured;
				if(Number(s.Fields, "desaturation", 0) != 0) get(s).Sector = get(s).Sector ?? Desaturated;
				if(colourfields.Any(f => Number(s.Fields, f, 0xffffff) != 0xffffff)) get(s).Sector = get(s).Sector ?? SurfaceColour;
				if(!rules.BakeGlowingPlanes && (Glows(s, false, rules) || Glows(s, true, rules))) get(s).Sector = get(s).Sector ?? Glow;
				bool sloped = s.FloorSlope.GetLengthSq() > 0 || s.CeilSlope.GetLengthSq() > 0
					|| s.Sidedefs.Any(sd => VertexHeight(sd.Line.Start) || VertexHeight(sd.Line.End));
				if(sloped) whole(s, Slope);
			}

			foreach(Linedef l in map.Linedefs)
			{
				Sector front = l.Front != null ? l.Front.Sector : null, back = l.Back != null ? l.Back.Sector : null;
				int[] args = rules.Args(l);
				int action = rules.Action(l);
				switch(action)
				{
					case 160: tagged(args[0], ThreeDFloor); whole(front, ThreeDFloor); break;
					case 50: tagged(args[0], ThreeDFloor); whole(front, ThreeDFloor); break;
					case 209: tagged(args[0], HeightTransfer); whole(front, HeightTransfer); break;
					case 181: whole(front, Slope); whole(back, Slope); break;
					case 58: // Sector_CopyScroller: the tagged scroller also moves this line's front sector (1 ceiling, 2 floor)
						if(front != null && (args[1] & 1) != 0) get(front).Ceiling = get(front).Ceiling ?? Scrolled;
						if(front != null && (args[1] & 2) != 0) get(front).Floor = get(front).Floor ?? Scrolled;
						break;
					case 118: whole(front, Slope); whole(back, Slope); tagged(args[0], Slope); tagged(args[1], Slope); break;
					case 210: case 211:
						List<Sector> targets;
						if(args[0] != 0 && bytag.TryGetValue(args[0], out targets))
							foreach(Sector s in targets)
							{
								SectorRefusal r = get(s);
								if(action == 210) r.Floor = r.Floor ?? LightTransfer;
								else r.Ceiling = r.Ceiling ?? LightTransfer;
							}
						break;
					default:
						ApplySpecial(action, args, back, rules, tagged, whole);
						break;
				}
			}

			foreach(Thing t in map.Things)
			{
				ApplySpecial(t.Action, t.Args, null, rules, tagged, whole);
				if(!slopethings.Contains(t.Type)) continue;
				Vector2D pos = t.Position;
				whole(map.GetSectorByCoordinates(pos), Slope);
				foreach(Vertex v in map.Vertices)
					if(v.Position == pos)
						foreach(Linedef l in v.Linedefs)
						{
							if(l.Front != null) whole(l.Front.Sector, Slope);
							if(l.Back != null) whole(l.Back.Sector, Slope);
						}
			}
			return result;
		}

		private static void ApplySpecial(int action, int[] args, Sector back, LightBakeMapRules rules, Action<int, string> tagged, Action<Sector, string> whole)
		{
			if(action == 0 || harmlessspecials.Contains(action)) return;
			string reason = Moved;
			if(action == 190) // Static_Init: Init_Color sets the colour and fade; Init_SectorLink and others can move
			{
				if(harmlessinits.Contains(args[1])) return;
				if(args[1] == 1) reason = Coloured;
			}
			for(int i = 0; i < args.Length; i++)
			{
				if(!rules.SectorTagArgument(action, i)) continue;
				if(args[i] != 0) tagged(args[i], reason);
				else if(i == 0) whole(back, reason); // tag 0: the line's back sector, as doors use it
			}
		}

		// The plane's glow colour field, else (0, the default) its flat's GLDEFS glow; -1 turns both off.
		// A glowing plane also lights the sector's walls, so the whole sector is refused.
		private static bool Glows(Sector s, bool ceiling, LightBakeMapRules rules)
		{
			int value = (int)Number(s.Fields, ceiling ? "ceilingglowcolor" : "floorglowcolor", 0);
			return value != -1 && (value != 0 || rules.GldefsGlow(s, ceiling));
		}

		private static bool VertexHeight(Vertex v) { return !double.IsNaN(v.ZFloor) || !double.IsNaN(v.ZCeiling); }

		internal static double Number(UniFields fields, string key, double fallback)
		{
			UniValue value;
			if(fields == null || !fields.TryGetValue(key, out value) || !(value.Value is IConvertible)) return fallback;
			try { return Convert.ToDouble(value.Value, System.Globalization.CultureInfo.InvariantCulture); }
			catch(FormatException) { return fallback; }
		}

		internal static int PlaneLevel(Sector s, bool ceiling)
		{
			string field = ceiling ? "lightceiling" : "lightfloor";
			int light = (int)Number(s.Fields, field, 0);
			return Clamp(s.Fields.GetValue(field + "absolute", false) ? light : s.Brightness + light);
		}

		// UZDoom GL for an unfogged sector, r_fakecontrast 1, no extra light: side_t::GetLightLevel without the
		// contrast, clamped, then CalcRelLight's contrast and CalcLightLevel's 1 to 255 clamp (hw_walls.cpp, hw_lighting.cpp).
		internal static int WallLevel(Sidedef sd, LightBakeSurface part, LightBakeMapRules rules)
		{
			string tier = part == LightBakeSurface.Upper ? "top" : part == LightBakeSurface.Lower ? "bottom" : "mid";
			int light = (int)Number(sd.Fields, "light", 0), tierlight = (int)Number(sd.Fields, "light_" + tier, 0);
			bool absolute = sd.Fields.GetValue("lightabsolute", false), tierabsolute = sd.Fields.GetValue("lightabsolute_" + tier, false);
			int level = Clamp(tierabsolute ? tierlight : absolute ? light + tierlight : Clamp(sd.Sector.Brightness) + light + tierlight);
			if(level == 0) return 0;
			int rel = sd.IsFlagSet("nofakecontrast") ? 0 : FakeContrast(sd, rules);
			if(Clamp(sd.Sector.Brightness) >= 253) rel = 0;
			else if(level - rel > 256) rel = 256 - level + rel;
			return Math.Max(1, Math.Min(255, level + rel));
		}

		// side_t::GetLightLevel's fake contrast by the line's direction, before any renderer clamps it
		internal static int FakeContrast(Sidedef sd, LightBakeMapRules rules)
		{
			Vector2D delta = sd.Line.End.Position - sd.Line.Start.Position;
			if((rules.SmoothLighting || sd.IsFlagSet("smoothlighting")) && delta.x != 0)
				return (int)Math.Floor(rules.HorizWallShade + Math.Abs(Math.Atan(delta.y / delta.x) / 1.57079) * (rules.VertWallShade - rules.HorizWallShade) + 0.5);
			return delta.x == 0 ? rules.VertWallShade : delta.y == 0 ? rules.HorizWallShade : 0;
		}

		// Each Sector_Set3DFloor with a tag: how its sides constrain the sectors they're seen from (gl_walls.cpp BuildFFBlock
		// draws them at the viewer's wall light). inscope: the control sidedef's scope; resolve: its middle texture's base.
		internal static List<ThreeDFloorSide> ThreeDFloorSides(MapSet map, LightBakeMapRules rules, Func<Sidedef, bool> inscope, LightBakeBaseResolver resolve)
		{
			List<ThreeDFloorSide> result = new List<ThreeDFloorSide>();
			Dictionary<Sidedef, int> transferred = WallLightTargets(map, rules);
			HashSet<Sector> sloped = SlopedSectors(map, rules);
			foreach(Linedef l in map.Linedefs)
			{
				int[] a = rules.Args(l);
				if(rules.Action(l) != 160 || a[0] == 0) continue;
				ThreeDFloorSide f = new ThreeDFloorSide { Control = l, InScope = l.Front != null && inscope(l.Front) };
				f.Targets.AddRange(map.Sectors.Where(s => s.Tags.Contains(a[0])));
				f.Kind = ThreeDFloorKindOf(l, a, f.InScope, resolve, sloped, out f.Base);
				foreach(Sector t in f.Targets)
					foreach(Sidedef sd in t.Sidedefs)
					{
						if(sd.Other == null || f.Targets.Contains(sd.Other.Sector)) continue;
						// Darkenable-shaped sides are seen only through an opening their heights overlap
						if((f.Kind == ThreeDFloorKind.Darkenable || f.Kind == ThreeDFloorKind.Untouched) && !OverlapsOpening(l.Front.Sector, sd)) continue;
						f.Viewers.Add(sd.Other);
						int level;
						if(transferred.TryGetValue(sd.Other, out level)) f.TransferredLight[sd.Other] = level;
					}
				result.Add(f);
			}
			return result;
		}

		// Sidedefs a Transfer_WallLight line lights (arg1 bit 1 the front, bit 2 the back; p_spec.cpp DWallLightTransfer, lines
		// only), with the source sector's level, or -1 when bit 4 also drops their fake contrast
		private static Dictionary<Sidedef, int> WallLightTargets(MapSet map, LightBakeMapRules rules)
		{
			Dictionary<Sidedef, int> result = new Dictionary<Sidedef, int>();
			foreach(Linedef l in map.Linedefs)
			{
				int[] a = rules.Args(l);
				if(rules.Action(l) != 16 || a[0] == 0 || l.Front == null) continue;
				int level = (a[1] & 4) != 0 ? -1 : Clamp(l.Front.Sector.Brightness);
				foreach(Linedef target in map.Linedefs)
				{
					if(!rules.Ids(target).Contains(a[0])) continue;
					if((a[1] & 1) != 0 && target.Front != null) result[target.Front] = level;
					if((a[1] & 2) != 0 && target.Back != null) result[target.Back] = level;
				}
			}
			return result;
		}

		// Sectors with a sloped plane: slope fields or vertex heights, Plane_Align (181), Plane_Copy (118) and slope things,
		// as SectorRefusals reads them
		private static HashSet<Sector> SlopedSectors(MapSet map, LightBakeMapRules rules)
		{
			HashSet<Sector> result = new HashSet<Sector>();
			foreach(Sector s in map.Sectors)
				if(s.FloorSlope.GetLengthSq() > 0 || s.CeilSlope.GetLengthSq() > 0 || s.Sidedefs.Any(sd => VertexHeight(sd.Line.Start) || VertexHeight(sd.Line.End)))
					result.Add(s);
			Action<Sector> add = s => { if(s != null) result.Add(s); };
			foreach(Linedef l in map.Linedefs)
			{
				int action = rules.Action(l);
				if(action != 181 && action != 118) continue;
				if(l.Front != null) add(l.Front.Sector);
				if(l.Back != null) add(l.Back.Sector);
				if(action != 118) continue;
				int[] a = rules.Args(l);
				foreach(Sector s in map.Sectors)
					if(s.Tags.Any(t => t != 0 && (t == a[0] || t == a[1]))) add(s);
			}
			foreach(Thing t in map.Things)
			{
				if(!slopethings.Contains(t.Type)) continue;
				Vector2D pos = t.Position;
				add(map.GetSectorByCoordinates(pos));
				foreach(Vertex v in map.Vertices)
					if(v.Position == pos)
						foreach(Linedef l in v.Linedefs)
						{
							if(l.Front != null) add(l.Front.Sector);
							if(l.Back != null) add(l.Back.Sector);
						}
			}
			return result;
		}

		private static ThreeDFloorKind ThreeDFloorKindOf(Linedef l, int[] a, bool inscope, LightBakeBaseResolver resolve, HashSet<Sector> sloped, out LightBakeBase basetex)
		{
			basetex = null;
			ThreeDFloorKind shape = ThreeDFloorShape(l, a, sloped);
			if(shape != ThreeDFloorKind.Darkenable) return shape;
			if(!inscope) return ThreeDFloorKind.Untouched;
			string why;
			basetex = resolve(l.Front.MiddleTexture, false, out why);
			return basetex != null ? ThreeDFloorKind.Darkenable : ThreeDFloorKind.Fixed;
		}

		// The kind by flags, texture names and the control sector alone, before scope and base: Darkenable means a darkenable shape
		private static ThreeDFloorKind ThreeDFloorShape(Linedef l, int[] a, HashSet<Sector> sloped)
		{
			// p_3dfloors.cpp: type 0 (Vavoom) ignores flags and alpha; type 4 exactly (FF_FIX) draws no sides
			if(l.Front == null || a[1] == 0) return ThreeDFloorKind.Fixed;
			if(a[1] == 4) return ThreeDFloorKind.NoConstraint;
			string mid = l.Front.MiddleTexture, upper = l.Front.HighTexture;
			// p_3dfloors.cpp: below 255, a control upper that isn't a texture sets the alpha ("#N" stores N, "-" none); 0 draws no sides
			int alpha = a[3];
			if(alpha < 255 && (string.IsNullOrEmpty(upper) || upper == "-")) alpha = 0;
			else if(alpha < 255 && upper.StartsWith("#")) alpha = LeadingNumber(upper.Substring(1));
			// A flat control with no height has sides of no height
			Sector c = l.Front.Sector;
			bool flat = !sloped.Contains(c);
			if((a[2] & (4 | 8)) != 0 || string.IsNullOrEmpty(mid) || mid == "-" || Math.Max(0, Math.Min(255, alpha)) == 0
				|| (flat && c.FloorHeight == c.CeilHeight)) return ThreeDFloorKind.NoConstraint;
			// A sloped or inverted control has sides its nominal heights don't describe
			if(!flat || c.FloorHeight > c.CeilHeight) return ThreeDFloorKind.Fixed;
			int type = a[1] & 3;
			bool shape = (type == 1 || type == 3) && (a[1] & 4) == 0 && (a[2] & (16 | 32 | 512)) == 0
				&& l.Front.Sector.Sidedefs.All(sd => sd.Other == null);
			return shape ? ThreeDFloorKind.Darkenable : ThreeDFloorKind.Fixed;
		}

		// 3D floors whose side a bake may darken, with the sectors that view them: a darkenable shape, or a control middle that
		// already shows a light-baked texture. Grouped into units that share a viewer sector, so a scoped bake or restore takes
		// a unit whole. lightbaked is asked only about controls of another shape.
		internal static List<ThreeDFloorUnit> ThreeDFloorUnits(MapSet map, LightBakeMapRules rules, Func<string, bool> lightbaked)
		{
			List<ThreeDFloorUnit> units = new List<ThreeDFloorUnit>();
			HashSet<Sector> sloped = SlopedSectors(map, rules);
			foreach(Linedef l in map.Linedefs)
			{
				int[] a = rules.Args(l);
				if(rules.Action(l) != 160 || a[0] == 0 || l.Front == null) continue;
				if(ThreeDFloorShape(l, a, sloped) != ThreeDFloorKind.Darkenable
					&& (lightbaked == null || string.IsNullOrEmpty(l.Front.MiddleTexture) || !lightbaked(l.Front.MiddleTexture))) continue;
				ThreeDFloorUnit unit = new ThreeDFloorUnit();
				unit.Controls.Add(l);
				List<Sector> targets = map.Sectors.Where(s => s.Tags.Contains(a[0])).ToList();
				foreach(Sector t in targets)
					foreach(Sidedef sd in t.Sidedefs)
					{
						if(sd.Other == null || targets.Contains(sd.Other.Sector) || !OverlapsOpening(l.Front.Sector, sd)) continue;
						unit.Viewers.Add(sd.Other.Sector);
						unit.ViewerLines.Add(sd.Line);
					}
				// Merge with every unit sharing a viewer sector
				foreach(ThreeDFloorUnit other in units.Where(u => u.Viewers.Overlaps(unit.Viewers)).ToList())
				{
					unit.Controls.AddRange(other.Controls);
					unit.Viewers.UnionWith(other.Viewers);
					unit.ViewerLines.UnionWith(other.ViewerLines);
					units.Remove(other);
				}
				units.Add(unit);
			}
			return units;
		}

		// strtol base 10: leading whitespace, a sign, then digits; 0 when there are none
		private static int LeadingNumber(string s)
		{
			int n = 0, i = 0, sign = 1;
			while(i < s.Length && char.IsWhiteSpace(s[i])) i++;
			if(i < s.Length && (s[i] == '+' || s[i] == '-')) sign = s[i++] == '-' ? -1 : 1;
			while(i < s.Length && char.IsDigit(s[i]) && n < 100000) n = n * 10 + (s[i++] - '0');
			return sign * n;
		}

		// The control sector's height range overlaps the opening of the line sd is on (highest floor to lowest ceiling)
		private static bool OverlapsOpening(Sector control, Sidedef sd)
		{
			double lo = Math.Max(sd.Sector.FloorHeight, sd.Other.Sector.FloorHeight), hi = Math.Min(sd.Sector.CeilHeight, sd.Other.Sector.CeilHeight);
			return control.FloorHeight < hi && control.CeilHeight > lo;
		}

		internal static bool IsLightSpecial(int effect) { return lightspecials.Contains(effect & 0xff); }

		private static int Clamp(int level) { return Math.Max(0, Math.Min(255, level)); }
		private static bool PowerOfTwo(int n) { return n > 0 && (n & (n - 1)) == 0; }

		// Smallest wall height that keeps the base period; power of two once the visible rows wrap.
		internal static int WallHeight(double min, double max, int basetile)
		{
			int plain = LightTextureBaker.Dimension(min, max, basetile, false);
			if(plain > 0 && FloorDiv((long)Math.Floor(min), plain) == FloorDiv((long)Math.Ceiling(max) - 1, plain)) return plain;
			return LightTextureBaker.Dimension(min, max, basetile, true);
		}

		private static long FloorDiv(long a, long b) { long q = a / b; return (a % b != 0 && (a < 0) != (b < 0)) ? q - 1 : q; }

		internal static LightBakeGroup PlanPlane(Sector s, bool ceiling, ILightBakeSource source, LightBakeBaseResolver resolve,
			LightBakeMapRules rules, Dictionary<Sector, SectorRefusal> refusals)
		{
			LightmapFlat flat = source.GetFlat(s.Index, ceiling);
			bool lit = false;
			for(int i = 2; flat != null && i < flat.Lightmap.Length && !lit; i += 9) lit = (int)flat.Lightmap[i] - 1 >= 0;
			string texture = ceiling ? s.CeilTexture : s.FloorTexture;
			if(string.IsNullOrEmpty(texture) || texture == "-") return null; // undrawn, as for walls
			if(!lit && !rules.PlansUnlit) return null;
			LightBakeGroup group = new LightBakeGroup(s, ceiling) { Unlit = !lit };
			SectorRefusal refusal;
			refusals.TryGetValue(s, out refusal);
			if(refusal != null) group.Refusal = refusal.Sector ?? (ceiling ? refusal.Ceiling : refusal.Floor);
			if(group.Refusal == null && texture == rules.SkyFlat) group.Refusal = Sky;
			if(group.Refusal != null) return group;
			string why;
			LightBakeBase basetex = resolve(texture, true, out why);
			if(basetex == null) { group.Refusal = why; return group; }
			if(group.Unlit)
			{
				AddFillPart(group, ceiling ? LightBakeSurface.Ceiling : LightBakeSurface.Floor, basetex, PlaneLevel(s, ceiling), rules);
				return group;
			}

			string suffix = ceiling ? "ceiling" : "floor";
			Vector2D pan = new Vector2D(Number(s.Fields, "xpanning" + suffix, 0), Number(s.Fields, "ypanning" + suffix, 0));
			Vector2D scale = new Vector2D(Number(s.Fields, "xscale" + suffix, 1), Number(s.Fields, "yscale" + suffix, 1));
			double angle = Angle2D.DegToRad(Number(s.Fields, "rotation" + suffix, 0));
			LightTextureTriangle[] triangles = new LightTextureTriangle[flat.Positions.Length / 3];
			for(int i = 0; i < triangles.Length; i++)
			{
				LightTextureVertex[] v = new LightTextureVertex[3];
				for(int k = 0; k < 3; k++)
				{
					int j = i * 3 + k;
					v[k] = new LightTextureVertex(LightTextureBaker.FlatTexel(flat.Positions[j], pan, scale, angle),
						new Vector2D(flat.Lightmap[j * 3], flat.Lightmap[j * 3 + 1]));
				}
				triangles[i] = new LightTextureTriangle(v[0], v[1], v[2], (int)flat.Lightmap[i * 9 + 2] - 1);
			}
			double minx = double.MaxValue, maxx = double.MinValue, miny = double.MaxValue, maxy = double.MinValue;
			foreach(LightTextureTriangle t in triangles)
				foreach(LightTextureVertex v in new[] { t.A, t.B, t.C })
				{
					minx = Math.Min(minx, v.Material.x); maxx = Math.Max(maxx, v.Material.x);
					miny = Math.Min(miny, v.Material.y); maxy = Math.Max(maxy, v.Material.y);
				}
			AddPart(group, ceiling ? LightBakeSurface.Ceiling : LightBakeSurface.Floor, basetex, PlaneLevel(s, ceiling), rules, triangles,
				LightTextureBaker.Dimension(minx, maxx, basetex.Width, true), LightTextureBaker.Dimension(miny, maxy, basetex.Height, true),
				Extent(minx, maxx, miny, maxy));
			return group;
		}

		// The engine flips the first switch texture in top, bottom, middle order; one in a part the wall doesn't draw flips unseen
		private static bool FlipsDrawnPart(Sidedef sd, List<WallSpan> spans, LightBakeMapRules rules)
		{
			LightBakeSurface first = rules.SwitchTexture(sd.HighTexture) ? LightBakeSurface.Upper
				: rules.SwitchTexture(sd.LowTexture) ? LightBakeSurface.Lower : LightBakeSurface.Middle;
			return spans.Any(s => s.Surface == first);
		}

		private static double Extent(double minx, double maxx, double miny, double maxy)
		{
			return Math.Max(Math.Ceiling(maxx) - Math.Floor(minx), Math.Ceiling(maxy) - Math.Floor(miny));
		}

		internal static LightBakeGroup PlanSidedef(Sidedef sd, ILightBakeSource source, LightBakeBaseResolver resolve,
			LightBakeMapRules rules, Dictionary<Sector, SectorRefusal> refusals, IDictionary<Sidedef, string> siderefusals)
		{
			LightBakeGroup group = new LightBakeGroup(sd);
			Linedef line = sd.Line;
			Sector front = sd.Sector, back = sd.Other != null ? sd.Other.Sector : null;
			double f = front.FloorHeight, c = front.CeilHeight;
			bool lowerunpegged = line.IsFlagSet(rules.LowerUnpeggedFlag);
			List<WallSpan> spans = new List<WallSpan>();
			if(back == null)
				spans.Add(new WallSpan(LightBakeSurface.Middle, sd.MiddleTexture, "mid", f, c, f, c, lowerunpegged ? f : c, lowerunpegged));
			else
			{
				double bf = back.FloorHeight, bc = back.CeilHeight;
				bool bothsky = front.CeilTexture == rules.SkyFlat && back.CeilTexture == rules.SkyFlat;
				if(bc < c && !bothsky)
				{
					bool pegged = !line.IsFlagSet(rules.UpperUnpeggedFlag);
					spans.Add(new WallSpan(LightBakeSurface.Upper, sd.HighTexture, "top", Math.Max(bc, f), c, bc, c, pegged ? bc : c, pegged));
				}
				if(bf > f)
					spans.Add(new WallSpan(LightBakeSurface.Lower, sd.LowTexture, "bottom", f, Math.Min(bf, c), f, bf,
						lowerunpegged ? (bothsky ? bc : c) : bf, false));
			}

			// Visible parts first: a sidedef with nothing drawn, or nothing the bake lit unless fills are on, is left out rather than refused.
			spans.RemoveAll(s => s.Z1 <= s.Z0 || s.Texture == "-" || string.IsNullOrEmpty(s.Texture));
			bool masked = back != null && sd.MiddleTexture != "-" && !string.IsNullOrEmpty(sd.MiddleTexture);
			bool anylit = false;
			foreach(WallSpan span in spans)
			{
				LightmapWallPart part = span.Surface == LightBakeSurface.Upper ? LightmapWallPart.Upper
					: span.Surface == LightBakeSurface.Lower ? LightmapWallPart.Lower : LightmapWallPart.Middle;
				Vector2D[] corners = source.GetWallCorners(sd.Index, part, out span.Layer);
				span.Lit = corners != null && span.Layer >= 0
					&& WallLightmap.Fit(corners, span.Nominal0, span.Nominal1, span.Nominal1, span.Nominal0, span.Layer, out span.Lightmap);
				anylit |= span.Lit;
			}
			if(masked && !anylit)
			{
				int layer;
				anylit = source.GetWallCorners(sd.Index, LightmapWallPart.Middle, out layer) != null && layer >= 0;
			}
			if(!anylit && (!rules.PlansUnlit || spans.Count == 0)) return null;
			group.Unlit = !anylit;

			SectorRefusal fr, br = null;
			string siderefusal;
			refusals.TryGetValue(front, out fr);
			if(back != null) refusals.TryGetValue(back, out br);
			siderefusals.TryGetValue(sd, out siderefusal);
			if(siderefusal == Switch && !FlipsDrawnPart(sd, spans, rules)) siderefusal = null;
			// A switch wins over sector reasons, so an earlier bake of it never stays
			group.Refusal = siderefusal == Switch ? Switch : (fr != null ? fr.Sector ?? fr.Neighbour : null) ?? (br != null ? br.Neighbour : null);
			if(group.Refusal == null) group.Refusal = siderefusal;
			if(group.Refusal == null && masked) group.Refusal = MaskedMiddle;
			if(group.Refusal != null) return group;

			// From the vertices: a MapSet.Clone copy has no cached Length
			double length = Math.Round(Vector2D.Distance(line.Start.Position, line.End.Position));
			foreach(WallSpan span in spans)
			{
				if(Number(sd.Fields, "scalex_" + span.Tier, 1) != 1 || Number(sd.Fields, "scaley_" + span.Tier, 1) != 1)
				{
					group.Refusal = ScaledPart;
					break;
				}
				string why;
				LightBakeBase basetex = resolve(span.Texture, false, out why);
				if(basetex == null) { group.Refusal = why; break; }
				if(group.Unlit)
				{
					AddFillPart(group, span.Surface, basetex, WallLevel(sd, span.Surface, rules), rules);
					continue;
				}

				bool lit = span.Lit;
				WallLightmap lightmap = span.Lightmap;
				int layer = span.Layer;
				Vector2D offset = new Vector2D(sd.OffsetX + Number(sd.Fields, "offsetx_" + span.Tier, 0), sd.OffsetY + Number(sd.Fields, "offsety_" + span.Tier, 0));

				// Corners bottom left, top left, top right, bottom right; t runs from vl to vr.
				double[] ts = { 0, 0, 1, 1 }, zs = { span.Z0, span.Z1, span.Z1, span.Z0 };
				double minx = double.MaxValue, maxx = double.MinValue, miny = double.MaxValue, maxy = double.MinValue;
				for(int k = 0; k < 4; k++)
				{
					Vector2D unpegged = LightTextureBaker.WallTexel(ts[k], zs[k], length, span.Anchor, offset, false, 0);
					minx = Math.Min(minx, unpegged.x); maxx = Math.Max(maxx, unpegged.x);
					miny = Math.Min(miny, unpegged.y); maxy = Math.Max(maxy, unpegged.y);
				}
				int width = LightTextureBaker.Dimension(minx, maxx, basetex.Width, false);
				int height = WallHeight(miny, maxy, basetex.Height);
				LightTextureVertex[] v = new LightTextureVertex[4];
				for(int k = 0; k < 4; k++)
				{
					Vector2D material = LightTextureBaker.WallTexel(ts[k], zs[k], length, span.Anchor, offset, span.HeightPegged, Math.Max(height, 0));
					Vector2D atlas = lit ? new Vector2D(lightmap.GetU(ts[k], zs[k]), lightmap.GetV(ts[k], zs[k])) : new Vector2D();
					v[k] = new LightTextureVertex(material, atlas);
				}
				int tri = lit ? layer : -1;
				LightTextureTriangle[] triangles = { new LightTextureTriangle(v[0], v[1], v[2], tri), new LightTextureTriangle(v[0], v[2], v[3], tri) };
				if(!AddPart(group, span.Surface, basetex, WallLevel(sd, span.Surface, rules), rules, triangles, width, height,
					Extent(minx, maxx, miny, maxy))) break;
			}
			if(group.Refusal != null) group.Parts.Clear();
			return group;
		}

		// Extent is the larger axis span in texels; over 4096 is too large whatever the base.
		private static bool AddPart(LightBakeGroup group, LightBakeSurface surface, LightBakeBase basetex, int level,
			LightBakeMapRules rules, LightTextureTriangle[] triangles, int width, int height, double extent)
		{
			if(width == 0 || height == 0)
			{
				bool flat = surface == LightBakeSurface.Floor || surface == LightBakeSurface.Ceiling;
				bool shapefits = flat ? PowerOfTwo(basetex.Width) && PowerOfTwo(basetex.Height) : height != 0 || PowerOfTwo(basetex.Height);
				group.Refusal = shapefits || (!flat && extent > LightTextureBaker.MaxSize) ? TooLarge : NoSize;
				return false;
			}
			// The shader's pattern scales with the texture, so it is kept only at the base's own size
			if(Stretches(basetex, width, height) && !rules.BakeStretchedShaders) { group.Refusal = TextureSpaceShader; return false; }
			// Each tile is one Patch line in TEXTURES: an 8x8 base over 4096 squared would write 262,144
			if((long)(width / basetex.Width) * (height / basetex.Height) > MaxTiles) { group.Refusal = TooManyTiles; return false; }
			LightBakePart part = new LightBakePart(surface, basetex, width, height, level, rules.Source.At(level), triangles);
			if(group.RasterBytes + part.RasterBytes > GroupBudget) { group.Refusal = OverBudget; return false; }
			group.Parts.Add(part);
			return true;
		}

		// A fill is one base tile, so AddPart's size, tile, budget and stretch checks can't fail it
		private static void AddFillPart(LightBakeGroup group, LightBakeSurface surface, LightBakeBase basetex, int level, LightBakeMapRules rules)
		{
			group.Parts.Add(new LightBakePart(surface, basetex, basetex.Width, basetex.Height, level, rules.Source.At(level), new LightTextureTriangle[0]));
		}

		internal static bool Stretches(LightBakeBase basetex, int width, int height)
		{
			return basetex.ShaderSpace == LightBakeShaderSpace.Texture && (width != basetex.Width || height != basetex.Height);
		}

		private sealed class WallSpan
		{
			internal readonly LightBakeSurface Surface;
			internal readonly string Texture, Tier;
			internal readonly double Z0, Z1, Nominal0, Nominal1, Anchor;
			internal readonly bool HeightPegged;
			internal bool Lit;
			internal int Layer;
			internal WallLightmap Lightmap;

			internal WallSpan(LightBakeSurface surface, string texture, string tier, double z0, double z1, double nominal0, double nominal1, double anchor, bool heightpegged)
			{
				Surface = surface; Texture = texture; Tier = tier; Z0 = z0; Z1 = z1;
				Nominal0 = nominal0; Nominal1 = nominal1; Anchor = anchor; HeightPegged = heightpegged;
			}
		}

		// A Polyobj_StartLine's polyobject: every sidedef reachable from its first vertex, as IterFindPolySides searches
		internal static List<Sidedef> PolyobjectSides(Linedef start)
		{
			List<Sidedef> result = new List<Sidedef>();
			Queue<Vertex> queue = new Queue<Vertex>();
			HashSet<Vertex> seen = new HashSet<Vertex> { start.Start };
			queue.Enqueue(start.Start);
			while(queue.Count > 0)
			{
				Vertex v = queue.Dequeue();
				foreach(Linedef x in v.Linedefs)
				{
					Sidedef sd = x.Start == v ? x.Front : x.End == v ? x.Back : null; // sides whose first vertex is v
					if(sd == null) continue;
					result.Add(sd);
					Vertex next = sd.IsFront ? x.End : x.Start;
					if(seen.Add(next)) queue.Enqueue(next);
				}
			}
			return result;
		}

		// Sidedefs whose light, mapping, position or texture a special changes: Transfer_WallLight, wall scrollers, offset or scale
		// setters by line ID, polyobject lines (UZDoom's maploader/specials.cpp, polyobj.cpp) and switches that can flip.
		internal static Dictionary<Sidedef, string> SidedefRefusals(MapSet map, LightBakeMapRules rules)
		{
			Dictionary<Sidedef, string> result = new Dictionary<Sidedef, string>();
			Dictionary<int, List<Linedef>> byid = new Dictionary<int, List<Linedef>>();
			foreach(Linedef l in map.Linedefs)
				foreach(int tag in rules.Ids(l))
				{
					if(tag == 0) continue;
					List<Linedef> list;
					if(!byid.TryGetValue(tag, out list)) byid.Add(tag, list = new List<Linedef>());
					list.Add(l);
				}
			Action<Linedef, bool, string> sides = (l, both, reason) =>
			{
				if(l.Front != null && !result.ContainsKey(l.Front)) result.Add(l.Front, reason);
				if(both && l.Back != null && !result.ContainsKey(l.Back)) result.Add(l.Back, reason);
			};
			Action<int, Linedef, bool, string> ids = (id, except, both, reason) =>
			{
				List<Linedef> list;
				if(id != 0 && byid.TryGetValue(id, out list)) foreach(Linedef l in list) if(l != except) sides(l, both, reason);
			};
			Action<int, int[]> runtime = (action, args) =>
			{
				if(action == 16) ids(args[0], null, true, WallLightTransfer);
				else if(action == 52) ids(args[0], null, true, Scrolled); // Scroll_Wall
				else if(action == 221) ids(Math.Abs(args[0]), null, true, Scrolled); // Scroll_Texture_Both run by ID; negative is the back side
				else if(action == 53 || action == 56) ids(args[0], null, true, Moved); // Line_SetTextureOffset, Line_SetTextureScale
			};

			foreach(Linedef l in map.Linedefs)
			{
				int[] a = rules.Args(l);
				int action = rules.Action(l);
				switch(action)
				{
					case 100: case 101: case 102: case 103: sides(l, false, Scrolled); break; // Scroll_Texture_Left/Right/Up/Down
					case 221: if(a[0] == 0) sides(l, false, Scrolled); break; // Scroll_Texture_Both
					case 222: if(a[0] == 0) sides(l, false, Scrolled); else ids(a[0], l, false, Scrolled); break; // Scroll_Texture_Model
					case 225: sides(l, false, Scrolled); ids(a[1], null, false, Scrolled); break; // Scroll_Texture_Offsets: Zandronum ignores arg1
					case 5: sides(l, true, Polyobject); break; // Polyobj_ExplicitLine
					case 1: // Polyobj_StartLine
						foreach(Sidedef sd in PolyobjectSides(l)) if(!result.ContainsKey(sd)) result.Add(sd, Polyobject);
						break;
					default: runtime(action, a); break;
				}
			}
			foreach(Thing t in map.Things) runtime(t.Action, t.Args);

			// Switches that can flip: the front of a line with an action or ID (ACS can add a special), and GlassBreak's back
			Func<Sidedef, bool> showsswitch = sd => sd != null && (rules.SwitchTexture(sd.HighTexture) || rules.SwitchTexture(sd.MiddleTexture) || rules.SwitchTexture(sd.LowTexture));
			foreach(Linedef l in map.Linedefs)
			{
				int action = rules.Action(l);
				if(action == 0 && !rules.Ids(l).Any(tag => tag != 0)) continue;
				if(showsswitch(l.Front) && !result.ContainsKey(l.Front)) result.Add(l.Front, Switch);
				if(action == 49 && showsswitch(l.Back) && !result.ContainsKey(l.Back)) result.Add(l.Back, Switch); // GlassBreak
			}
			return result;
		}

		// Plans the given planes and sidedefs. Planes and walls the bake has no surfaces for are left out.
		internal static List<LightBakeGroup> Plan(MapSet map, IEnumerable<Sector> floors, IEnumerable<Sector> ceilings, IEnumerable<Sidedef> walls,
			ILightBakeSource source, LightBakeBaseResolver resolve, LightBakeMapRules rules)
		{
			Dictionary<Sector, SectorRefusal> refusals = SectorRefusals(map, rules);
			Dictionary<Sidedef, string> siderefusals = SidedefRefusals(map, rules);
			List<LightBakeGroup> groups = new List<LightBakeGroup>();
			foreach(Sector s in floors) Add(groups, PlanPlane(s, false, source, resolve, rules, refusals));
			foreach(Sector s in ceilings) Add(groups, PlanPlane(s, true, source, resolve, rules, refusals));
			foreach(Sidedef sd in walls) Add(groups, PlanSidedef(sd, source, resolve, rules, refusals, siderefusals));
			return groups;
		}

		private static void Add(List<LightBakeGroup> groups, LightBakeGroup g)
		{
			if(g != null && (g.Refusal != null || g.Parts.Count > 0)) groups.Add(g);
		}

		// Rasterizes one group within its budget and drops the rasters before returning.
		internal static LightBakeOutcome Bake(LightBakeGroup group, ILightBakeSource source, LightCurve target, CancellationToken cancel)
		{
			if(group.Refusal != null) throw new InvalidOperationException("A refused group can't bake.");
			List<LightTextureRaster> rasters = group.Parts.Select(p =>
				LightTextureBaker.Rasterize(p.Width, p.Height, p.Ambient, p.Triangles, source.Sample, cancel)).ToList();
			int level = LightTextureBaker.GroupLevel(rasters, target);
			if(level < 0) return new LightBakeOutcome(-1, null, 0);
			int[][] patches = new int[rasters.Count][];
			int clipped = 0;
			for(int i = 0; i < rasters.Count; i++)
			{
				int c;
				patches[i] = LightTextureBaker.Modulation(rasters[i], target, level, out c);
				clipped += c;
				rasters[i] = null;
			}
			return new LightBakeOutcome(level, patches, clipped);
		}

		// An unlit group at its ambient alone, as a baked neighbour's zero-light texels: one uniform base-size patch per part
		internal static LightBakeOutcome Fill(LightBakeGroup group, LightCurve target, IDictionary<long, int[]> shared = null)
		{
			if(group.Refusal != null) throw new InvalidOperationException("A refused group can't bake.");
			if(group.Parts.Count == 0) return new LightBakeOutcome(-1, null, 0);
			int level = target.LevelFor(group.Parts.Max(p => (double)p.Ambient));
			int[][] patches = group.Parts.Select(p => LightTextureBaker.UniformPatch(p.Base.Width, p.Base.Height, p.Ambient, target, level, shared)).ToArray();
			return new LightBakeOutcome(level, patches, 0, true);
		}
	}

	// A LightmapPreview as a planner source; samples the resident half-float atlas, so nothing is decoded or cached.
	internal sealed class LightmapPreviewBakeSource : ILightBakeSource
	{
		private readonly LightmapPreview preview;

		internal LightmapPreviewBakeSource(LightmapPreview preview) { this.preview = preview; }

		public LightmapFlat GetFlat(int sector, bool ceiling) { return preview.GetFlat(sector, ceiling, -1); }

		public Vector2D[] GetWallCorners(int sidedef, LightmapWallPart part, out int layer)
		{
			return preview.GetWallCorners(sidedef, part, -1, out layer);
		}

		public Vector3f Sample(int layer, Vector2D uv) { return preview.SampleLayer(layer, uv); }
	}
}
