#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Rendering;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public enum WallGrabKind { Start, End, Line }

	// Maths for drawing lines and moving geometry in Visual mode: the aim on the tool's plane and the preview on it
	public static class VisualDrawing
	{
		private const double PARALLEL = 1e-9;

		// Where a ray meets a plane; NaN when it runs parallel, the plane is at or behind the start, or the hit is beyond maxrange.
		// The test is on the distance along the ray, so either side of the plane can be drawn on.
		public static Vector3D RayPlanePoint(Vector3D from, Vector3D dir, Plane plane, double maxrange)
		{
			Vector3D none = new Vector3D(double.NaN, double.NaN, double.NaN);
			double length = dir.GetLength();
			if(!(length > 0.0)) return none;
			dir = dir / length;

			double facing = Vector3D.DotProduct(plane.Normal, dir);
			if(Math.Abs(facing) < PARALLEL) return none;

			double t = -plane.Distance(from) / facing;
			if(!(t > 0.0) || t > maxrange) return none;
			return from + dir * t;
		}

		// The size in map units of one screen pixel at a distance in front of the camera
		public static double WorldUnitsPerPixel(double distance, double fovy, double viewportheight)
		{
			if(!(viewportheight > 0.0)) return 0.0;
			return 2.0 * distance * Math.Tan(fovy / 2.0) / viewportheight;
		}

		// The drawn segments, then the rubber band from the last point to the cursor, all lying on the plane
		public static void PreviewLines(IList<DrawnVertex> points, bool hascursor, Vector2D cursor, Plane plane,
			PixelColor drawn, PixelColor rubberband, List<Line3D> lines)
		{
			for(int i = 1; i < points.Count; i++)
				lines.Add(new Line3D(OnPlane(points[i - 1].pos, plane), OnPlane(points[i].pos, plane), drawn, false));

			if(hascursor && points.Count > 0 && points[points.Count - 1].pos != cursor)
				lines.Add(new Line3D(OnPlane(points[points.Count - 1].pos, plane), OnPlane(cursor, plane), rubberband, false));
		}

		// The stitch target line along the plane
		public static void TargetLine(Line2D line, Plane plane, PixelColor color, List<Line3D> lines)
		{
			lines.Add(new Line3D(OnPlane(line.v1, plane), OnPlane(line.v2, plane), color, false));
		}

		// A cross on the plane where the next point lands
		public static void CursorCross(Vector2D cursor, Plane plane, double size, PixelColor color, List<Line3D> lines)
		{
			lines.Add(new Line3D(OnPlane(new Vector2D(cursor.x - size, cursor.y), plane), OnPlane(new Vector2D(cursor.x + size, cursor.y), plane), color, false));
			lines.Add(new Line3D(OnPlane(new Vector2D(cursor.x, cursor.y - size), plane), OnPlane(new Vector2D(cursor.x, cursor.y + size), plane), color, false));
		}

		// A diamond on the plane around a stitch target vertex or drawn point
		public static void TargetDiamond(Vector2D pos, Plane plane, double size, PixelColor color, List<Line3D> lines)
		{
			Vector3D[] c = { OnPlane(new Vector2D(pos.x + size, pos.y), plane), OnPlane(new Vector2D(pos.x, pos.y + size), plane),
				OnPlane(new Vector2D(pos.x - size, pos.y), plane), OnPlane(new Vector2D(pos.x, pos.y - size), plane) };
			for(int i = 0; i < 4; i++) lines.Add(new Line3D(c[i], c[(i + 1) % 4], color, false));
		}

		// Whether a wall's line takes a point: the aim on the drawing plane lies within range of it.
		// Farther off, the plane point wins, so points through a doorway or past a wall stay reachable.
		public static bool WallSnaps(Vector2D planepoint, Vector2D start, Vector2D end, double range)
		{
			return Line2D.GetDistanceToLineSq(start, end, planepoint, true) <= range * range;
		}

		// Where a point aimed at a wall lands on its line: a line end within range, else the split point
		// LinedefSplit.CursorPoint gives (the nearest grid crossing when gridpoints is given, else the projection)
		public static Vector2D WallPoint(Vector2D start, Vector2D end, Vector2D aim, double range, IList<Vector2D> gridpoints)
		{
			double r2 = range * range;
			double ds = Vector2D.DistanceSq(aim, start), de = Vector2D.DistanceSq(aim, end);
			if(ds <= r2 || de <= r2) return (ds <= de) ? start : end;
			return LinedefSplit.CursorPoint(start, end, aim, gridpoints);
		}

		// What a grab aimed at a wall takes: the line's end within range of the aim (the nearer one), else the whole line
		public static WallGrabKind WallGrab(Vector2D start, Vector2D end, Vector2D aim, double range)
		{
			double r2 = range * range;
			double ds = Vector2D.DistanceSq(aim, start), de = Vector2D.DistanceSq(aim, end);
			if(ds <= r2 || de <= r2) return (ds <= de) ? WallGrabKind.Start : WallGrabKind.End;
			return WallGrabKind.Line;
		}

		public static Vector3D OnPlane(Vector2D pos, Plane plane)
		{
			return new Vector3D(pos.x, pos.y, plane.GetZ(pos));
		}
	}
}
