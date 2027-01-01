#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// What draw snapping reads from the map and grid, so the rules run without a map or a renderer
	public interface IDrawSnapSource
	{
		double LeftBoundary { get; }
		double RightBoundary { get; }
		double TopBoundary { get; }
		double BottomBoundary { get; }
		int VertexDecimals { get; }

		// False when a length along a constrained direction has to be snapped instead of the position
		bool GridIsUniform { get; }
		Vector2D SnappedToGrid(Vector2D pos);
		double ConstrainedGridStep(Vector2D dir);

		bool NearestVertex(Vector2D pos, double range, out Vector2D vertex);
		bool NearestLine(Vector2D pos, double range, out Line2D line);

		// Grid crossings of the line NearestLine returned last
		List<Vector2D> GridIntersections(Line2D line);
	}

	// The open map as a snap source, through a blockmap when one is given
	internal sealed class MapDrawSnapSource : IDrawSnapSource
	{
		private readonly BlockMap<BlockEntry> blockmap;
		private Linedef lastline;

		public MapDrawSnapSource(BlockMap<BlockEntry> blockmap) { this.blockmap = blockmap; }

		public double LeftBoundary { get { return General.Map.Config.LeftBoundary; } }
		public double RightBoundary { get { return General.Map.Config.RightBoundary; } }
		public double TopBoundary { get { return General.Map.Config.TopBoundary; } }
		public double BottomBoundary { get { return General.Map.Config.BottomBoundary; } }
		public int VertexDecimals { get { return General.Map.FormatInterface.VertexDecimals; } }
		public bool GridIsUniform { get { return General.Map.Grid.IsUniform; } }

		public Vector2D SnappedToGrid(Vector2D pos) { return General.Map.Grid.SnappedToGrid(pos); }

		public double ConstrainedGridStep(Vector2D dir)
		{
			GridSetup grid = General.Map.Grid;
			return grid.PolarActive ? grid.GridSizeF : GridSetup.ConstrainedLengthStep(dir, grid.GridSizeF, grid.GridSizeYF);
		}

		public bool NearestVertex(Vector2D pos, double range, out Vector2D vertex)
		{
			Vertex nv;
			if(blockmap != null)
			{
				// Only the vertices in range
				List<Vertex> vertices = new List<Vertex>();
				HashSet<BlockEntry> blocks = blockmap.GetSquareRange(pos.x - range, pos.y - range, range * 2, range * 2);
				foreach(BlockEntry be in blocks) vertices.AddRange(be.Vertices);
				nv = MapSet.NearestVertexSquareRange(vertices, pos, range);
			}
			else
			{
				nv = General.Map.Map.NearestVertexSquareRange(pos, range);
			}

			vertex = (nv != null) ? nv.Position : new Vector2D();
			return nv != null;
		}

		public bool NearestLine(Vector2D pos, double range, out Line2D line)
		{
			lastline = (blockmap != null) ? MapSet.NearestLinedefRange(blockmap, pos, range) : General.Map.Map.NearestLinedefRange(pos, range);
			line = (lastline != null) ? new Line2D(lastline.Start.Position, lastline.End.Position) : new Line2D();
			return lastline != null;
		}

		public List<Vector2D> GridIntersections(Line2D line)
		{
			if(lastline == null) return new List<Vector2D>();
			return lastline.GetGridIntersections(General.Map.Grid.GridRotate, General.Map.Grid.GridOriginX, General.Map.Grid.GridOriginY);
		}
	}

	// What a draw position stitched to: a drawn point, a map vertex or a map line
	public enum DrawSnapKind { None, Point, Vertex, Line }

	public struct DrawSnapTarget
	{
		public DrawSnapKind Kind;
		public Vector2D Position;  // Point and Vertex
		public Line2D Line;       // Line
	}

	public static class DrawSnap
	{
		// The aligned and snapped draw position for a pointer position in map space.
		// range is the stitch distance in map units.
		public static DrawnVertex Position(Vector2D mousemappos, double range, bool snaptonearest, bool snaptogrid, bool snaptocardinal,
			bool usefourcardinaldirections, List<DrawnVertex> points, IDrawSnapSource source)
		{
			DrawSnapTarget target;
			return Position(mousemappos, range, snaptonearest, snaptogrid, snaptocardinal, usefourcardinaldirections, points, source, out target);
		}

		public static DrawnVertex Position(Vector2D mousemappos, double range, bool snaptonearest, bool snaptogrid, bool snaptocardinal,
			bool usefourcardinaldirections, List<DrawnVertex> points, IDrawSnapSource source, out DrawSnapTarget target)
		{
			target = new DrawSnapTarget();
			DrawnVertex p = new DrawnVertex();
			p.stitch = true; //mxd. Setting these to false seems to be a good way to create invalid geometry...
			p.stitchline = true; //mxd
			snaptocardinal = (snaptocardinal && points.Count > 0); //mxd. Don't snap to cardinal when there are no points

			//mxd. If snap to cardinal directions is enabled and we have points, modify mouse position
			Vector2D vm, gridoffset;
			if(snaptocardinal)
			{
				Vector2D offset = mousemappos - points[points.Count - 1].pos;

				double angle;
				if(usefourcardinaldirections)
					angle = Angle2D.DegToRad((General.ClampAngle((int)Angle2D.RadToDeg(offset.GetAngle()))) / 90 * 90 + 45);
				else
					angle = Angle2D.DegToRad((General.ClampAngle((int)Angle2D.RadToDeg(offset.GetAngle()) + 22)) / 45 * 45);

				offset = new Vector2D(0, -offset.GetLength()).GetRotated(angle);
				vm = points[points.Count - 1].pos + offset;

				//mxd. We need to be snapped relative to initial position
				Vector2D prev = points[points.Count - 1].pos;
				gridoffset = prev - source.SnappedToGrid(prev);
			}
			else
			{
				vm = mousemappos;
				gridoffset = new Vector2D();
			}

			// Snap to nearest?
			if(snaptonearest)
			{
				// Go for all drawn points
				foreach(DrawnVertex v in points)
				{
					if(Vector2D.DistanceSq(vm, v.pos) < (range * range))
					{
						p.pos = v.pos;
						target.Kind = DrawSnapKind.Point;
						target.Position = v.pos;
						return p;
					}
				}

				// Try the nearest vertex
				Vector2D nv;
				if(source.NearestVertex(vm, range, out nv))
				{
					//mxd. Line angle must stay the same
					if(snaptocardinal)
					{
						Line2D ourline = new Line2D(points[points.Count - 1].pos, vm);
						if(Math.Round(ourline.GetSideOfLine(nv), 1) == 0)
						{
							p.pos = nv;
							target.Kind = DrawSnapKind.Vertex;
							target.Position = nv;
							return p;
						}
					}
					else
					{
						p.pos = nv;
						target.Kind = DrawSnapKind.Vertex;
						target.Position = nv;
						return p;
					}
				}

				// Try the nearest linedef
				Line2D nearestline;
				if(source.NearestLine(vm, range, out nearestline))
				{
					//mxd. Line angle must stay the same
					if(snaptocardinal)
					{
						Line2D ourline = new Line2D(points[points.Count - 1].pos, vm);
						Vector2D intersection = Line2D.GetIntersectionPoint(nearestline, ourline, false);
						if(!double.IsNaN(intersection.x))
						{
							// Intersection is on nearestline?
							double u = Line2D.GetNearestOnLine(nearestline.v1, nearestline.v2, intersection);
							if(!(u < 0.0 || u > 1.0))
							{
								p.pos = new Vector2D(Math.Round(intersection.x, source.VertexDecimals),
													 Math.Round(intersection.y, source.VertexDecimals));
								target.Kind = DrawSnapKind.Line;
								target.Line = nearestline;
								return p;
							}
						}
					}
					// Snap to grid?
					else if(snaptogrid)
					{
						// Find nearest grid intersection
						bool found = false;
						double found_distance = double.MaxValue;
						Vector2D found_coord = new Vector2D();
						foreach(Vector2D v in source.GridIntersections(nearestline))
						{
							Vector2D delta = vm - v;
							if(delta.GetLengthSq() < found_distance)
							{
								found_distance = delta.GetLengthSq();
								found_coord = v;
								found = true;
							}
						}

						if(found)
						{
							// Align to the closest grid intersection
							p.pos = found_coord;
							target.Kind = DrawSnapKind.Line;
							target.Line = nearestline;
							return p;
						}
					}
					else
					{
						// Aligned to line
						double u = Line2D.GetNearestOnLine(nearestline.v1, nearestline.v2, vm);
						if(u < 0.0) u = 0.0; else if(u > 1.0) u = 1.0;
						p.pos = Line2D.GetCoordinatesAt(nearestline.v1, nearestline.v2, u);
						target.Kind = DrawSnapKind.Line;
						target.Line = nearestline;
						return p;
					}
				}
			}
			else
			{
				// Always snap to the first drawn vertex so that the user can finish a complete sector without stitching
				if(points.Count > 0)
				{
					if(Vector2D.DistanceSq(vm, points[0].pos) < (range * range))
					{
						p.pos = points[0].pos;
						target.Kind = DrawSnapKind.Point;
						target.Position = points[0].pos;
						return p;
					}
				}
			}

			// if the mouse cursor is outside the map bondaries check if the line between the last set point and the
			// mouse cursor intersect any of the boundary lines. If it does, set the position to this intersection
			if(points.Count > 0 &&
				(mousemappos.x < source.LeftBoundary || mousemappos.x > source.RightBoundary ||
				mousemappos.y > source.TopBoundary || mousemappos.y < source.BottomBoundary))
			{
				Line2D dline = new Line2D(mousemappos, points[points.Count - 1].pos);
				bool foundintersection = false;
				double u = 0.0;
				List<Line2D> blines = new List<Line2D>();

				// lines for left, top, right and bottom boundaries
				blines.Add(new Line2D(source.LeftBoundary, source.BottomBoundary, source.LeftBoundary, source.TopBoundary));
				blines.Add(new Line2D(source.LeftBoundary, source.TopBoundary, source.RightBoundary, source.TopBoundary));
				blines.Add(new Line2D(source.RightBoundary, source.TopBoundary, source.RightBoundary, source.BottomBoundary));
				blines.Add(new Line2D(source.RightBoundary, source.BottomBoundary, source.LeftBoundary, source.BottomBoundary));

				// check for intersections with boundaries
				for(int i = 0; i < blines.Count; i++)
				{
					if(!foundintersection)
					{
						// only check for intersection if the last set point is not on the
						// line we are checking against
						if(blines[i].GetSideOfLine(points[points.Count - 1].pos) != 0.0)
						{
							foundintersection = blines[i].GetIntersection(dline, out u);
						}
					}
				}

				// if there was no intersection set the position to the last set point
				if(!foundintersection)
					vm = points[points.Count - 1].pos;
				else
					vm = dline.GetCoordinatesAt(u);
			}

			// Snap to grid?
			if(snaptogrid)
			{
				if(snaptocardinal && !source.GridIsUniform)
				{
					// The grid doesn't repeat along the constrained direction, so snap the length instead
					Vector2D prev = points[points.Count - 1].pos;
					Vector2D delta = vm - prev;
					double dist = delta.GetLength();
					if(dist > 0)
					{
						Vector2D dir = delta / dist;
						p.pos = GridSetup.StepAlong(prev, dir, dist, source.ConstrainedGridStep(dir), source.VertexDecimals);
					}
					else
					{
						p.pos = prev;
					}
				}
				else
				{
					// Aligned to grid
					p.pos = source.SnappedToGrid(vm - gridoffset) + gridoffset;
				}

				// special handling
				if(p.pos.x > source.RightBoundary) p.pos.x = source.RightBoundary;
				if(p.pos.y < source.BottomBoundary) p.pos.y = source.BottomBoundary;

				return p;
			}
			else
			{
				// Normal position
				p.pos.x = Math.Round(vm.x); //mxd
				p.pos.y = Math.Round(vm.y); //mxd

				return p;
			}
		}
	}
}
