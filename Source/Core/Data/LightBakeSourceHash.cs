using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;

namespace CodeImp.DoomBuilder.Data
{
	// A hash of what ZDRay reads as light on a map, at its precision, so saving or unrelated edits leave it alone
	internal static class LightBakeSourceHash
	{
		private static readonly string[] POINT_FIELDS = { "alpha", "lm_falloff", "light_softshadowradius" };
		private static readonly string[] SPOT_FIELDS = { "alpha", "lm_falloff", "light_softshadowradius", "arg0str" };

		// One canonical line per source, sorted, so order, indexes and other things don't count. map must be updated.
		// stored: a Doom- or Hexen-format map's bake lighting from its .dbs, null for UDMF.
		internal static string Compute(MapSet map, string emissivedigest, IDictionary<string, string> stored = null)
		{
			List<string> lines = new List<string>();
			// A binary map hashes the lighting its bake input gets, not the raw store or its ZDRayInfo things
			if(stored != null)
			{
				int count;
				Thing info = Compilers.LightmapLighting.FindInfoThing(map.Things, t => t.Type, out count);
				Compilers.LightmapLighting lighting = Compilers.LightmapLighting.FromStore(stored, info != null ? info.AngleDoom : (int?)null);
				if(lighting.HasThing) lines.Add("lighting|" + string.Join(";", lighting.ToStore().Select(p => p.Key + "=" + p.Value)));
			}
			foreach(Thing t in map.Things)
			{
				if(!LightBakeSources.IsSourceType(t.Type)) continue;
				if(t.Type == 9890)
				{
					if(stored != null) continue;
					lines.Add("info|" + t.AngleDoom + "|" + t.Pitch + "|" + Fields(t.Fields, k => k.StartsWith("lm_", StringComparison.Ordinal)));
					continue;
				}
				int x = Whole(t.Position.x), y = Whole(t.Position.y);
				bool spot = t.Type == 9881;
				string[] keys = spot ? SPOT_FIELDS : POINT_FIELDS;
				string line = t.Type + "|" + x + "," + y + "|" + (int)t.Position.z + "|" + FloorZ(map, x, y)
					+ "|" + string.Join(",", t.Args.Take(4)) + "|" + Fields(t.Fields, k => keys.Contains(k));
				if(spot) line += "|" + t.AngleDoom + "," + t.Pitch;
				lines.Add(line);
			}
			foreach(Sidedef sd in map.Sidedefs)
			{
				string keys = Fields(sd.Fields, k => k.StartsWith("lm_light", StringComparison.Ordinal));
				if(keys.Length == 0) continue;
				lines.Add("side|" + Edge(sd) + "|" + sd.Sector.FloorHeight + "," + sd.Sector.CeilHeight + "|" + keys);
			}
			foreach(Sector s in map.Sectors)
			{
				foreach(bool ceiling in new[] { false, true })
				{
					string suffix = ceiling ? "ceiling" : "floor";
					string keys = Fields(s.Fields, k => k.StartsWith("lm_light", StringComparison.Ordinal) && k.EndsWith(suffix, StringComparison.Ordinal));
					if(keys.Length == 0) continue;
					string outline = string.Join(";", s.Sidedefs.Select(Edge).OrderBy(e => e, StringComparer.Ordinal));
					lines.Add("plane|" + suffix + "|" + (ceiling ? s.CeilHeight : s.FloorHeight) + "|" + outline + "|" + keys);
				}
			}
			if(emissivedigest != null) lines.Add("emissive " + emissivedigest);
			lines.Sort(StringComparer.Ordinal);
			return LightBakeGeometry.Hash(string.Join("\n", lines));
		}

		// A tracked record baked from other sources than current
		internal static bool Differs(LightBakeRecord record, string current)
		{
			return record != null && !string.IsNullOrEmpty(record.Sources) && current != null && record.Sources != current;
		}

		// The open map's shown light-baked surfaces whose record predates the current sources
		internal static int StaleCount(GeneratedManifest manifest, IDictionary<string, List<LightBakeShown>> shown, GeneratedUser user, string current)
		{
			int count = 0;
			if(manifest == null || shown == null) return 0;
			foreach(GeneratedEntry entry in manifest.Entries)
			{
				List<LightBakeShown> surfaces;
				if(entry.Light == null || !shown.TryGetValue(entry.Name, out surfaces)) continue;
				foreach(LightBakeShown s in surfaces)
					if(Differs(LightBakeRestore.Find(entry, user, s.Surface, s.Geometry), current)) count++;
			}
			return count;
		}

		// Every sector holding the point, their floor z sorted: a light on a shared line is inside several
		private static string FloorZ(MapSet map, int x, int y)
		{
			Vector2D p = new Vector2D(x, y);
			List<double> z = map.Sectors.Where(s => s.Intersect(p)).Select(s => Math.Round(FloorPlane(s).GetZ(p), 3)).ToList();
			if(z.Count == 0) return "none";
			z.Sort();
			return string.Join(",", z.Select(Number));
		}

		// ZDRay's floor: floorplane_a..d or floorheight; it parses vertex zfloor but never uses it
		private static Plane FloorPlane(Sector s)
		{
			if(s.FloorSlope.GetLengthSq() > 0 && !double.IsNaN(s.FloorSlopeOffset / s.FloorSlope.z)) return new Plane(s.FloorSlope, s.FloorSlopeOffset);
			return new Plane(new Vector3D(0, 0, 1), -s.FloorHeight);
		}

		// ZDRay rounds to 16.16 fixed point, then drops the fraction
		private static int Whole(double value) { return (int)Math.Floor(Math.Round(value * 65536) / 65536); }

		// The sidedef's edge in its own direction at the file's precision
		private static string Edge(Sidedef sd)
		{
			Vertex a = sd.IsFront ? sd.Line.Start : sd.Line.End, b = sd.IsFront ? sd.Line.End : sd.Line.Start;
			return Number(a.Position.x) + "," + Number(a.Position.y) + ">" + Number(b.Position.x) + "," + Number(b.Position.y);
		}

		private static string Fields(UniFields fields, Func<string, bool> wanted)
		{
			return string.Join(";", fields.Keys.Where(wanted).OrderBy(k => k, StringComparer.Ordinal).Select(k => k + "=" + Value(fields[k].Value)));
		}

		// 2, 2.0 and int:2 hash alike; numbers to 3 decimals
		private static string Value(object value)
		{
			if(value is int || value is double || value is float) return Number(Convert.ToDouble(value, CultureInfo.InvariantCulture));
			if(value is bool) return (bool)value ? "true" : "false";
			return "s:" + value;
		}

		private static string Number(double value)
		{
			double r = Math.Round(value, 3);
			if(r == 0) r = 0;
			return r.ToString("0.###", CultureInfo.InvariantCulture);
		}
	}
}
