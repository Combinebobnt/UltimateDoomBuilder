#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder
{
	// Where a changed surface sits from a texture copy's source, as a token fine enough to find it again,
	// and how many surfaces the same token fits. Reads live geometry: callers guard against exceptions.
	internal static class InteractionTexRelation
	{
		#region ================== Constants

		internal const string SELF = "self";
		internal const string FAR = "far";
		private const int CONTROL_ACTION = 160; // Sector_Set3DFloor, used when no game configuration can say
		private static readonly double STRAIGHT_COS = Math.Cos(15.0 * Math.PI / 180.0);
		private static readonly double PARALLEL_SIN = Math.Sin(15.0 * Math.PI / 180.0);

		#endregion

		#region ================== Methods

		// First match wins: self, then the wall, flat and mixed families, then far
		internal static string Fine(MapElement s, int spart, MapElement t, int tpart)
		{
			if(s == null || t == null || s.IsDisposed || t.IsDisposed) return FAR;
			if(ReferenceEquals(s, t) && spart == tpart) return SELF;
			Sidedef ss = s as Sidedef, ts = t as Sidedef;
			Sector sc = s as Sector, tc = t as Sector;
			bool swall = spart <= InteractionTexBatch.LOWER, twall = tpart <= InteractionTexBatch.LOWER;
			if(swall != (ss != null) || twall != (ts != null) || (!swall && sc == null) || (!twall && tc == null)) return FAR;

			if(swall && twall)
			{
				if(ss == ts) return "same-side";
				Linedef sl = ss.Line, tl = ts.Line;
				if(sl == null || tl == null) return FAR;
				if(sl == tl) return "other-side";
				// Seen from the side's own sector, a front side has its line's start on the left
				Vertex left = sl.Front == ss ? sl.Start : sl.End;
				Vertex right = sl.Front == ss ? sl.End : sl.Start;
				Vertex shared = Touches(tl, left) ? left : (Touches(tl, right) ? right : null);
				bool inside = ss.Sector != null && ts.Sector == ss.Sector;
				if(shared != null)
					return (shared == left ? "left" : "right") + (inside ? "-in" : "-out") + (Straight(sl, tl, shared) ? "-straight" : "-turn");
				if(inside) return Parallel(sl, tl) ? "sector-par" : "sector";
				return FAR;
			}
			if(swall || twall)
			{
				Sidedef side = ss ?? ts;
				Sector sector = sc ?? tc;
				if(side.Sector == sector) return "own-sector";
				Sidedef other = Other(side);
				return other != null && other.Sector == sector ? "opp-sector" : FAR;
			}
			if(sc == tc) return "same-sector";
			foreach(Sidedef sd in sc.Sidedefs)
			{
				Sidedef other = Other(sd);
				if(other != null && other.Sector == tc) return "neighbour";
			}
			return FAR;
		}

		// How many surfaces get this token from the source for a part. One that cannot show the part or already
		// holds the brush is left out, except the batch's own target, which held another name before the edit.
		internal static int Count(MapElement s, int spart, string token, int part, string brush, MapElement target, int targetpart)
		{
			return Candidates(s, spart, token, part, brush, target, targetpart).Count;
		}

		internal static List<MapElement> Candidates(MapElement s, int spart, string token, int part, string brush, MapElement target, int targetpart)
		{
			List<MapElement> found = new List<MapElement>();
			foreach(MapElement x in Around(s, part <= InteractionTexBatch.LOWER))
			{
				if(x == null || x.IsDisposed || Fine(s, spart, x, part) != token) continue;
				if((ReferenceEquals(x, target) && part == targetpart) || Eligible(x, part, brush)) found.Add(x);
			}
			return found;
		}

		// Degrees from the view direction to the nearest of a few points on a surface part, slopes ignored: a wall's
		// ends and middle at the part's mid height, a flat's line middles and the spot above or below the camera
		internal static double? ViewAngle(MapElement x, int part, InteractionTexBatch.View cam)
		{
			if(x == null || x.IsDisposed) return null;
			List<Vector3D> points = new List<Vector3D>();
			Sidedef sd = x as Sidedef;
			Sector sector = x as Sector;
			if(sd != null && part <= InteractionTexBatch.LOWER && sd.Line != null && sd.Sector != null)
			{
				Sidedef other = Other(sd);
				Sector near = sd.Sector, across = other != null && other.Sector != null ? other.Sector : sd.Sector;
				double z;
				if(part == InteractionTexBatch.UPPER) z = (near.CeilHeight + across.CeilHeight) / 2.0;
				else if(part == InteractionTexBatch.LOWER) z = (near.FloorHeight + across.FloorHeight) / 2.0;
				else z = (Math.Max(near.FloorHeight, across.FloorHeight) + Math.Min(near.CeilHeight, across.CeilHeight)) / 2.0;
				Vector2D a = sd.Line.Start.Position, b = sd.Line.End.Position;
				points.Add(new Vector3D(a, z));
				points.Add(new Vector3D((a + b) / 2.0, z));
				points.Add(new Vector3D(b, z));
			}
			else if(sector != null && part > InteractionTexBatch.LOWER)
			{
				double z = part == InteractionTexBatch.FLOOR ? sector.FloorHeight : sector.CeilHeight;
				foreach(Sidedef side in sector.Sidedefs)
					if(side.Line != null) points.Add(new Vector3D((side.Line.Start.Position + side.Line.End.Position) / 2.0, z));
				if(sector.Intersect(new Vector2D(cam.X, cam.Y))) points.Add(new Vector3D(cam.X, cam.Y, z));
			}
			if(points.Count == 0) return null;
			double best = -1.0;
			foreach(Vector3D p in points)
			{
				double dx = p.x - cam.X, dy = p.y - cam.Y, dz = p.z - cam.Z;
				double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
				best = Math.Max(best, len > 0 ? (dx * cam.DX + dy * cam.DY + dz * cam.DZ) / len : 1.0);
			}
			return Math.Acos(Math.Max(-1.0, Math.Min(1.0, best))) * 180.0 / Math.PI;
		}

		// A 3D floor's control surface: a paste on it changes the floor in view somewhere else
		internal static bool IsControl(MapElement owner)
		{
			Sidedef sd = owner as Sidedef;
			if(sd != null && sd.Line != null && IsControlAction(sd.Line.Action)) return true;
			Sector sector = sd != null ? sd.Sector : owner as Sector;
			if(sector == null || sector.IsDisposed) return false;
			foreach(Sidedef s in sector.Sidedefs)
				if(s.Line != null && IsControlAction(s.Line.Action)) return true;
			return false;
		}

		private static bool IsControlAction(int action)
		{
			if(action == 0) return false;
			try { return General.Map.Config.GetLinedefActionInfo(action).IsExtraFloor; }
			catch(Exception) { return action == CONTROL_ACTION; }
		}

		// Every surface owner a token other than far can reach from the source
		private static HashSet<MapElement> Around(MapElement s, bool walls)
		{
			HashSet<MapElement> found = new HashSet<MapElement>();
			Sidedef ss = s as Sidedef;
			Sector sc = s as Sector;
			if(ss != null && walls)
			{
				found.Add(ss);
				if(ss.Line != null)
				{
					foreach(Vertex v in new[] { ss.Line.Start, ss.Line.End })
					{
						foreach(Linedef l in v.Linedefs)
						{
							if(l.Front != null) found.Add(l.Front);
							if(l.Back != null) found.Add(l.Back);
						}
					}
				}
				if(ss.Sector != null)
					foreach(Sidedef sd in ss.Sector.Sidedefs) found.Add(sd);
			}
			else if(ss != null)
			{
				if(ss.Sector != null) found.Add(ss.Sector);
				Sidedef other = Other(ss);
				if(other != null && other.Sector != null) found.Add(other.Sector);
			}
			else if(sc != null)
			{
				if(!walls) found.Add(sc);
				foreach(Sidedef sd in sc.Sidedefs)
				{
					Sidedef other = Other(sd);
					if(walls)
					{
						found.Add(sd);
						if(other != null) found.Add(other);
					}
					else if(other != null && other.Sector != null) found.Add(other.Sector);
				}
			}
			return found;
		}

		private static bool Eligible(MapElement x, int part, string brush)
		{
			Sidedef sd = x as Sidedef;
			Sector sector = x as Sector;
			string name;
			switch(part)
			{
				case InteractionTexBatch.UPPER: if(sd == null || !sd.HighRequired()) return false; name = sd.HighTexture; break;
				case InteractionTexBatch.MID: if(sd == null) return false; name = sd.MiddleTexture; break;
				case InteractionTexBatch.LOWER: if(sd == null || !sd.LowRequired()) return false; name = sd.LowTexture; break;
				case InteractionTexBatch.FLOOR: if(sector == null) return false; name = sector.FloorTexture; break;
				default: if(sector == null) return false; name = sector.CeilTexture; break;
			}
			return brush == null || InteractionTexBatch.Norm(name) != brush;
		}

		private static Sidedef Other(Sidedef sd)
		{
			Linedef l = sd.Line;
			if(l == null) return null;
			return l.Front == sd ? l.Back : l.Front;
		}

		private static bool Touches(Linedef l, Vertex v)
		{
			return l.Start == v || l.End == v;
		}

		// The two lines leave their shared vertex in near-opposite directions
		private static bool Straight(Linedef a, Linedef b, Vertex shared)
		{
			Vertex ea = a.Start == shared ? a.End : a.Start, eb = b.Start == shared ? b.End : b.Start;
			double ax = ea.Position.x - shared.Position.x, ay = ea.Position.y - shared.Position.y;
			double bx = eb.Position.x - shared.Position.x, by = eb.Position.y - shared.Position.y;
			double len = Math.Sqrt(ax * ax + ay * ay) * Math.Sqrt(bx * bx + by * by);
			return len > 0 && (ax * bx + ay * by) / len <= -STRAIGHT_COS;
		}

		private static bool Parallel(Linedef a, Linedef b)
		{
			double ax = a.End.Position.x - a.Start.Position.x, ay = a.End.Position.y - a.Start.Position.y;
			double bx = b.End.Position.x - b.Start.Position.x, by = b.End.Position.y - b.Start.Position.y;
			double len = Math.Sqrt(ax * ax + ay * ay) * Math.Sqrt(bx * bx + by * by);
			return len > 0 && Math.Abs(ax * by - ay * bx) / len <= PARALLEL_SIN;
		}

		#endregion
	}
}
