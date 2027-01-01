#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Geometry;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public enum DrawPointResult
	{
		Reject, // outside the map boundaries
		Skip,   // same place as the last point
		Add,
		Close   // add, then finish: the point stitches onto the first one
	}

	// What a new point does to a line drawing, shared by 2D and Visual mode drawing
	public static class DrawPointRules
	{
		private const double SAME_POINT = 0.001f;

		public static DrawPointResult Check(IList<DrawnVertex> points, Vector2D pos, bool stitch,
			double left, double right, double top, double bottom)
		{
			if(pos.x < left || pos.x > right || pos.y > top || pos.y < bottom) return DrawPointResult.Reject;
			if(points.Count == 0) return DrawPointResult.Add;

			//mxd. Avoid zero-length lines...
			if(SamePoint(points[points.Count - 1].pos, pos)) return DrawPointResult.Skip;

			// Check if point stitches with the first
			if(stitch && SamePoint(points[0].pos, pos)) return DrawPointResult.Close;
			return DrawPointResult.Add;
		}

		internal static bool SamePoint(Vector2D a, Vector2D b)
		{
			Vector2D delta = a - b;
			return (Math.Abs(delta.x) <= SAME_POINT) && (Math.Abs(delta.y) <= SAME_POINT);
		}
	}
}
