#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// Split points and the split itself, shared by the classic and visual split actions
	public static class LinedefSplit
	{
		// Nearest grid crossing to the cursor when there are any, else the cursor projected on the segment
		public static Vector2D CursorPoint(Vector2D start, Vector2D end, Vector2D cursor, IList<Vector2D> gridpoints)
		{
			if(gridpoints != null && gridpoints.Count > 0)
			{
				Vector2D best = gridpoints[0];
				double bestdist = double.MaxValue;
				foreach(Vector2D p in gridpoints)
				{
					double d = Vector2D.DistanceSq(p, cursor);
					if(d < bestdist)
					{
						best = p;
						bestdist = d;
					}
				}
				return best;
			}

			Vector2D delta = end - start;
			double lensq = delta.GetLengthSq();
			if(lensq <= 0.0) return start;
			double u = ((cursor.x - start.x) * delta.x + (cursor.y - start.y) * delta.y) / lensq;
			u = Math.Max(0.0, Math.Min(1.0, u));
			return new Vector2D(start.x + u * delta.x, start.y + u * delta.y);
		}

		public static Vector2D Midpoint(Vector2D start, Vector2D end)
		{
			return new Vector2D((start.x + end.x) * 0.5, (start.y + end.y) * 0.5);
		}

		// Whether p, rounded to the map format's vertex decimals, coincides with either end
		public static bool LandsOnEnd(Vector2D p, Vector2D start, Vector2D end, int decimals)
		{
			Vector2D r = new Vector2D(Math.Round(p.x, decimals), Math.Round(p.y, decimals));
			return r == start || r == end;
		}

		// Splits each line at its point, skipping points on a line end. Returns the number split, or -1
		// when a vertex or split fails (the caller withdraws its undo). Undo, blockmap and redraw are the caller's.
		public static int Split(IEnumerable<KeyValuePair<Linedef, Vector2D>> splits, out int skipped)
		{
			skipped = 0;
			int count = 0;
			int decimals = General.Map.FormatInterface.VertexDecimals;
			foreach(KeyValuePair<Linedef, Vector2D> s in splits)
			{
				Linedef ld = s.Key;
				if(ld == null || ld.IsDisposed) continue;
				if(LandsOnEnd(s.Value, ld.Start.Position, ld.End.Position, decimals))
				{
					skipped++;
					continue;
				}

				Vertex v = General.Map.Map.CreateVertex(s.Value);
				if(v == null) return -1;
				v.SnapToAccuracy();
				if(ld.Split(v) == null) return -1;
				count++;
			}
			return count;
		}
	}
}
