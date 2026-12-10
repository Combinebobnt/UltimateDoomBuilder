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
		internal LightBakeBase(string name, int width, int height) { Name = name; Width = width; Height = height; }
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

		internal LightBakeGroup(Sector sector, bool ceiling) { Sector = sector; Ceiling = ceiling; }
		internal LightBakeGroup(Sidedef sidedef) { Sidedef = sidedef; Sector = sidedef.Sector; }

		internal long RasterBytes { get { return Parts.Sum(p => p.RasterBytes); } }
	}

	// Level -1: untouched. A null patch: the base suffices at Level.
	internal sealed class LightBakeOutcome
	{
		internal readonly int Level, Clipped;
		internal readonly int[][] Patches;
		internal LightBakeOutcome(int level, int[][] patches, int clipped) { Level = level; Patches = patches; Clipped = clipped; }
	}

	internal sealed class LightBakeMapRules
	{
		internal string SkyFlat = "F_SKY1";
		internal string LowerUnpeggedFlag = "dontpegbottom", UpperUnpeggedFlag = "dontpegtop";
		internal bool SmoothLighting;
		internal int HorizWallShade = -16, VertWallShade = 16;
		internal LightCurve Source = LightCurves.UZDoomGl;
		internal bool BakeLightSpecials, BakeGlowingPlanes;
		internal Func<int, int, bool> SectorTagArgument = (action, arg) => false;

		internal static LightBakeMapRules FromMap(MapManager map)
		{
			GZBuilder.Data.MapInfo info = map.Data.MapInfo;
			return new LightBakeMapRules
			{
				SkyFlat = map.Config.SkyFlatName,
				LowerUnpeggedFlag = map.Config.LowerUnpeggedFlag,
				UpperUnpeggedFlag = map.Config.UpperUnpeggedFlag,
				SmoothLighting = info.SmoothLighting,
				HorizWallShade = info.EvenLighting ? 0 : info.HorizWallShade,
				VertWallShade = info.EvenLighting ? 0 : info.VertWallShade,
				SectorTagArgument = (action, arg) =>
				{
					Config.LinedefActionInfo ai = map.Config.GetLinedefActionInfo(action);
					return ai != null && arg < ai.Args.Length && ai.Args[arg].Used && ai.Args[arg].Type == (int)Types.UniversalType.SectorTag;
				},
			};
		}
	}

	internal static class LightTexturePlanner
	{
		internal const int BytesPerTexel = 20; // light (12) and score (4) while rasterizing, then the patch (4)
		internal const long GroupBudget = (long)LightTextureBaker.MaxSize * LightTextureBaker.MaxSize * BytesPerTexel;

		internal const string Sky = "sky", MissingTexture = "missing texture", LightSpecial = "light special",
			LightTransfer = "light transfer target", Fog = "fog", Coloured = "coloured light", Desaturated = "desaturated",
			Glow = "glowing plane", SurfaceColour = "surface colour", Slope = "sloped", ThreeDFloor = "3D floor",
			HeightTransfer = "height transfer", Moved = "changed by a special", MaskedMiddle = "masked middle",
			ScaledPart = "scaled wall part", WallLightTransfer = "wall light transfer target", NoSize = "no destination size",
			TooLarge = "over 4096 texels", OverBudget = "over the memory budget";

		private static readonly HashSet<int> lightspecials = new HashSet<int> { 1, 2, 3, 4, 65, 66, 67, 68, 72, 76, 77, 81, 197, 198, 199 };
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
				if(Number(s.Fields, "fadecolor", 0) != 0) get(s).Sector = get(s).Sector ?? Fog;
				if(Number(s.Fields, "lightcolor", 0xffffff) != 0xffffff) get(s).Sector = get(s).Sector ?? Coloured;
				if(Number(s.Fields, "desaturation", 0) != 0) get(s).Sector = get(s).Sector ?? Desaturated;
				if(colourfields.Any(f => Number(s.Fields, f, 0xffffff) != 0xffffff)) get(s).Sector = get(s).Sector ?? SurfaceColour;
				if(!rules.BakeGlowingPlanes && (Glows(s, "floorglowcolor") || Glows(s, "ceilingglowcolor"))) get(s).Sector = get(s).Sector ?? Glow;
				bool sloped = s.FloorSlope.GetLengthSq() > 0 || s.CeilSlope.GetLengthSq() > 0
					|| s.Sidedefs.Any(sd => VertexHeight(sd.Line.Start) || VertexHeight(sd.Line.End));
				if(sloped) whole(s, Slope);
			}

			foreach(Linedef l in map.Linedefs)
			{
				Sector front = l.Front != null ? l.Front.Sector : null, back = l.Back != null ? l.Back.Sector : null;
				int[] args = l.Args;
				switch(l.Action)
				{
					case 160: tagged(args[0], ThreeDFloor); whole(front, ThreeDFloor); break;
					case 50: tagged(args[0], ThreeDFloor); whole(front, ThreeDFloor); break;
					case 209: tagged(args[0], HeightTransfer); whole(front, HeightTransfer); break;
					case 181: whole(front, Slope); whole(back, Slope); break;
					case 118: whole(front, Slope); whole(back, Slope); tagged(args[0], Slope); tagged(args[1], Slope); break;
					case 210: case 211:
						List<Sector> targets;
						if(args[0] != 0 && bytag.TryGetValue(args[0], out targets))
							foreach(Sector s in targets)
							{
								SectorRefusal r = get(s);
								if(l.Action == 210) r.Floor = r.Floor ?? LightTransfer;
								else r.Ceiling = r.Ceiling ?? LightTransfer;
							}
						break;
					default:
						ApplySpecial(l.Action, args, back, rules, tagged, whole);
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
			if(action == 0) return;
			for(int i = 0; i < args.Length; i++)
			{
				if(!rules.SectorTagArgument(action, i)) continue;
				if(args[i] != 0) tagged(args[i], Moved);
				else if(i == 0) whole(back, Moved); // tag 0: the line's back sector, as doors use it
			}
		}

		private static bool Glows(Sector s, string field)
		{
			int value = (int)Number(s.Fields, field, 0);
			return value != 0 && value != -1;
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

		// UZDoom's side_t::GetLightLevel for an unfogged sector, with r_fakecontrast 1.
		internal static int WallLevel(Sidedef sd, LightBakeSurface part, LightBakeMapRules rules)
		{
			string tier = part == LightBakeSurface.Upper ? "top" : part == LightBakeSurface.Lower ? "bottom" : "mid";
			int light = (int)Number(sd.Fields, "light", 0), tierlight = (int)Number(sd.Fields, "light_" + tier, 0);
			bool absolute = sd.Fields.GetValue("lightabsolute", false), tierabsolute = sd.Fields.GetValue("lightabsolute_" + tier, false);
			int level = tierabsolute ? tierlight : absolute ? light + tierlight : sd.Sector.Brightness;
			if(!sd.IsFlagSet("nofakecontrast"))
			{
				Vector2D delta = sd.Line.End.Position - sd.Line.Start.Position;
				if((rules.SmoothLighting || sd.IsFlagSet("smoothlighting")) && delta.x != 0)
					level += (int)Math.Floor(rules.HorizWallShade + Math.Abs(Math.Atan(delta.y / delta.x) / 1.57079) * (rules.VertWallShade - rules.HorizWallShade) + 0.5);
				else
					level += delta.x == 0 ? rules.VertWallShade : delta.y == 0 ? rules.HorizWallShade : 0;
			}
			if(!absolute && !tierabsolute) level += light + tierlight;
			return Clamp(level);
		}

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
			if(flat == null) return null;
			LightBakeGroup group = new LightBakeGroup(s, ceiling);
			string texture = ceiling ? s.CeilTexture : s.FloorTexture;
			SectorRefusal refusal;
			refusals.TryGetValue(s, out refusal);
			if(refusal != null) group.Refusal = refusal.Sector ?? (ceiling ? refusal.Ceiling : refusal.Floor);
			if(group.Refusal == null && texture == rules.SkyFlat) group.Refusal = Sky;
			if(group.Refusal == null && (string.IsNullOrEmpty(texture) || texture == "-")) group.Refusal = MissingTexture;
			if(group.Refusal != null) return group;
			string why;
			LightBakeBase basetex = resolve(texture, true, out why);
			if(basetex == null) { group.Refusal = why; return group; }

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
				LightTextureBaker.Dimension(minx, maxx, basetex.Width, true), LightTextureBaker.Dimension(miny, maxy, basetex.Height, true));
			return group;
		}

		internal static LightBakeGroup PlanSidedef(Sidedef sd, ILightBakeSource source, LightBakeBaseResolver resolve,
			LightBakeMapRules rules, Dictionary<Sector, SectorRefusal> refusals, ICollection<Sidedef> walltransfers)
		{
			LightBakeGroup group = new LightBakeGroup(sd);
			Linedef line = sd.Line;
			Sector front = sd.Sector, back = sd.Other != null ? sd.Other.Sector : null;
			SectorRefusal fr, br = null;
			refusals.TryGetValue(front, out fr);
			if(back != null) refusals.TryGetValue(back, out br);
			group.Refusal = (fr != null ? fr.Sector ?? fr.Neighbour : null) ?? (br != null ? br.Neighbour : null);
			if(group.Refusal == null && walltransfers.Contains(sd)) group.Refusal = WallLightTransfer;
			if(group.Refusal == null && back != null && sd.MiddleTexture != "-") group.Refusal = MaskedMiddle;
			if(group.Refusal != null) return group;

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

			Vector2D vl = sd.IsFront ? line.Start.Position : line.End.Position;
			Vector2D vr = sd.IsFront ? line.End.Position : line.Start.Position;
			double length = Math.Round(line.Length);
			foreach(WallSpan span in spans)
			{
				if(span.Z1 <= span.Z0 || span.Texture == "-" || string.IsNullOrEmpty(span.Texture)) continue;
				if(Number(sd.Fields, "scalex_" + span.Tier, 1) != 1 || Number(sd.Fields, "scaley_" + span.Tier, 1) != 1)
				{
					group.Refusal = ScaledPart;
					break;
				}
				string why;
				LightBakeBase basetex = resolve(span.Texture, false, out why);
				if(basetex == null) { group.Refusal = why; break; }

				LightmapWallPart part = span.Surface == LightBakeSurface.Upper ? LightmapWallPart.Upper
					: span.Surface == LightBakeSurface.Lower ? LightmapWallPart.Lower : LightmapWallPart.Middle;
				int layer;
				Vector2D[] corners = source.GetWallCorners(sd.Index, part, out layer);
				WallLightmap lightmap = new WallLightmap();
				bool lit = corners != null && WallLightmap.Fit(corners, span.Nominal0, span.Nominal1, span.Nominal1, span.Nominal0, layer, out lightmap);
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
				if(!AddPart(group, span.Surface, basetex, WallLevel(sd, span.Surface, rules), rules, triangles, width, height)) break;
			}
			if(group.Refusal != null) group.Parts.Clear();
			return group;
		}

		private static bool AddPart(LightBakeGroup group, LightBakeSurface surface, LightBakeBase basetex, int level,
			LightBakeMapRules rules, LightTextureTriangle[] triangles, int width, int height)
		{
			if(width == 0 || height == 0)
			{
				bool flat = surface == LightBakeSurface.Floor || surface == LightBakeSurface.Ceiling;
				bool fits = flat ? PowerOfTwo(basetex.Width) && PowerOfTwo(basetex.Height) : height != 0 || PowerOfTwo(basetex.Height);
				group.Refusal = fits ? TooLarge : NoSize;
				return false;
			}
			LightBakePart part = new LightBakePart(surface, basetex, width, height, level, rules.Source.At(level), triangles);
			if(group.RasterBytes + part.RasterBytes > GroupBudget) { group.Refusal = OverBudget; return false; }
			group.Parts.Add(part);
			return true;
		}

		private sealed class WallSpan
		{
			internal readonly LightBakeSurface Surface;
			internal readonly string Texture, Tier;
			internal readonly double Z0, Z1, Nominal0, Nominal1, Anchor;
			internal readonly bool HeightPegged;

			internal WallSpan(LightBakeSurface surface, string texture, string tier, double z0, double z1, double nominal0, double nominal1, double anchor, bool heightpegged)
			{
				Surface = surface; Texture = texture; Tier = tier; Z0 = z0; Z1 = z1;
				Nominal0 = nominal0; Nominal1 = nominal1; Anchor = anchor; HeightPegged = heightpegged;
			}
		}

		// Sidedefs whose light Transfer_WallLight rewrites every tic.
		internal static HashSet<Sidedef> WallLightTransfers(MapSet map)
		{
			HashSet<int> ids = new HashSet<int>(map.Linedefs.Where(l => l.Action == 16 && l.Args[0] != 0).Select(l => l.Args[0]));
			HashSet<Sidedef> result = new HashSet<Sidedef>();
			foreach(Linedef l in map.Linedefs)
			{
				if(!l.Tags.Any(ids.Contains)) continue;
				if(l.Front != null) result.Add(l.Front);
				if(l.Back != null) result.Add(l.Back);
			}
			return result;
		}

		// Plans the given planes and sidedefs. Planes and walls the bake has no surfaces for are left out.
		internal static List<LightBakeGroup> Plan(MapSet map, IEnumerable<Sector> floors, IEnumerable<Sector> ceilings, IEnumerable<Sidedef> walls,
			ILightBakeSource source, LightBakeBaseResolver resolve, LightBakeMapRules rules)
		{
			Dictionary<Sector, SectorRefusal> refusals = SectorRefusals(map, rules);
			HashSet<Sidedef> transfers = WallLightTransfers(map);
			List<LightBakeGroup> groups = new List<LightBakeGroup>();
			foreach(Sector s in floors) Add(groups, PlanPlane(s, false, source, resolve, rules, refusals));
			foreach(Sector s in ceilings) Add(groups, PlanPlane(s, true, source, resolve, rules, refusals));
			foreach(Sidedef sd in walls) Add(groups, PlanSidedef(sd, source, resolve, rules, refusals, transfers));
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
	}

	// A LightmapPreview as a planner source; keeps the last few atlas layers decoded.
	internal sealed class LightmapPreviewBakeSource : ILightBakeSource
	{
		private const int CACHED_LAYERS = 4;
		private readonly LightmapPreview preview;
		private readonly List<KeyValuePair<int, float[]>> layers = new List<KeyValuePair<int, float[]>>();

		internal LightmapPreviewBakeSource(LightmapPreview preview) { this.preview = preview; }

		public LightmapFlat GetFlat(int sector, bool ceiling) { return preview.GetFlat(sector, ceiling, -1); }

		public Vector2D[] GetWallCorners(int sidedef, LightmapWallPart part, out int layer)
		{
			return preview.GetWallCorners(sidedef, part, -1, out layer);
		}

		public Vector3f Sample(int layer, Vector2D uv)
		{
			int index = layers.FindIndex(p => p.Key == layer);
			KeyValuePair<int, float[]> entry;
			if(index >= 0) { entry = layers[index]; layers.RemoveAt(index); }
			else
			{
				entry = new KeyValuePair<int, float[]>(layer, preview.GetLayerRgba(layer));
				if(layers.Count == CACHED_LAYERS) layers.RemoveAt(layers.Count - 1);
			}
			layers.Insert(0, entry);
			return LightTextureBaker.SampleAtlas(entry.Value, preview.TextureSize, uv);
		}
	}
}
