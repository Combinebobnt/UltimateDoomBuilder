#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using CodeImp.DoomBuilder.Geometry;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// The point lists of the rectangle, ellipse and grid draw modes, shared with the Visual mode draw tools.
	// Shapes are built in the grid-rotated frame: callers rotate the clicked corners by -GridRotate and the result back.
	public static class DrawShapes
	{
		#region ================== Constants

		public const int RECTANGLE_MIN_SUBDIVISIONS = 0;
		public const int RECTANGLE_MAX_SUBDIVISIONS = 16;
		public const int ELLIPSE_MIN_SUBDIVISIONS = 3;
		public const int ELLIPSE_MAX_SUBDIVISIONS = 512;

		#endregion

		#region ================== Reference points

		// The top-left and bottom-right corners of the rectangle and ellipse box, width and height rounded.
		// From the centre, the first point is the box's centre. False (outputs unset) for a point that isn't finite.
		public static bool RectangleCorners(Vector2D first, Vector2D second, bool fromcentre, out Vector2D start, out Vector2D end, out int width, out int height)
		{
			start = new Vector2D();
			end = new Vector2D();
			width = height = 0;
			if(!first.IsFinite() || !second.IsFinite()) return false;

			if(fromcentre)
			{
				Vector2D delta = second - first;
				first -= delta;
			}

			// Make sure start always stays at left and up from the end
			if(first.x < second.x)
			{
				start.x = first.x;
				end.x = second.x;
			}
			else
			{
				start.x = second.x;
				end.x = first.x;
			}

			if(first.y < second.y)
			{
				start.y = first.y;
				end.y = second.y;
			}
			else
			{
				start.y = second.y;
				end.y = first.y;
			}

			width = (int)Math.Round(end.x - start.x);
			height = (int)Math.Round(end.y - start.y);
			return true;
		}

		// The grid's box. With relative interpolation the first point stays the start, so width and height can be
		// negative; both are truncated, as the grid mode always did.
		public static bool GridCorners(Vector2D first, Vector2D second, bool relative, out Vector2D start, out Vector2D end, out int width, out int height)
		{
			start = new Vector2D();
			end = new Vector2D();
			width = height = 0;
			if(!first.IsFinite() || !second.IsFinite()) return false;

			if(relative)
			{
				start.x = first.x;
				start.y = first.y;
				end.x = second.x;
				end.y = second.y;
			}
			else
			{
				if(first.x < second.x)
				{
					start.x = first.x;
					end.x = second.x;
				}
				else
				{
					start.x = second.x;
					end.x = first.x;
				}

				if(first.y < second.y)
				{
					start.y = first.y;
					end.y = second.y;
				}
				else
				{
					start.y = second.y;
					end.y = first.y;
				}
			}

			width = (int)(end.x - start.x);
			height = (int)(end.y - start.y);
			return true;
		}

		#endregion

		#region ================== Rectangle

		// The rectangle's closed outline with bevelled corners (a negative bevel cuts them inwards). currentbevel is the
		// bevel after the clamp to half the short side, signed as the bevel.
		public static Vector2D[] Rectangle(Vector2D start, Vector2D end, int width, int height, int bevel, int subdivisions, out int currentbevel)
		{
			// No shape
			if(start == end)
			{
				currentbevel = 0;
				return new Vector2D[0];
			}

			// Line
			if(end.x == start.x || end.y == start.y)
			{
				currentbevel = 0;
				return new[] { start, end };
			}

			// No corners
			if(bevel == 0)
			{
				currentbevel = 0;
				return new[] { start, new Vector2D(start.x, end.y), end, new Vector2D(end.x, start.y), start };
			}

			// Got corners
			bool reverse = false;
			currentbevel = Math.Min(Math.Abs(bevel), Math.Min(width, height) / 2);

			if(bevel < 0)
			{
				currentbevel *= -1;
				reverse = true;
			}

			List<Vector2D> shape = new List<Vector2D>();
			shape.AddRange(CornerPoints(start, currentbevel, currentbevel, !reverse, bevel, subdivisions));
			shape.AddRange(CornerPoints(new Vector2D(end.x, start.y), -currentbevel, currentbevel, reverse, bevel, subdivisions));
			shape.AddRange(CornerPoints(end, -currentbevel, -currentbevel, !reverse, bevel, subdivisions));
			shape.AddRange(CornerPoints(new Vector2D(start.x, end.y), currentbevel, -currentbevel, reverse, bevel, subdivisions));

			// Closing point
			shape.Add(shape[0]);
			return shape.ToArray();
		}

		private static Vector2D[] CornerPoints(Vector2D startpoint, int bevelwidth, int bevelheight, bool reverse, int bevel, int subdivisions)
		{
			Vector2D center = (bevel > 0 ? new Vector2D(startpoint.x + bevelwidth, startpoint.y + bevelheight) : startpoint);
			double curangle = Angle2D.PI;

			int steps = subdivisions + 2;
			Vector2D[] points = new Vector2D[steps];
			double stepangle = Angle2D.PIHALF / (subdivisions + 1);

			for(int i = 0; i < steps; i++)
			{
				points[i] = new Vector2D(center.x + Math.Sin(curangle) * bevelwidth, center.y + Math.Cos(curangle) * bevelheight);
				curangle += stepangle;
			}

			if(reverse) Array.Reverse(points);
			return points;
		}

		#endregion

		#region ================== Ellipse

		// An ellipse of subdivisions points, every other one pushed out by spikiness, starting at angle (radians), fitted
		// into the box. currentbevel is left alone for a point or a line, as the ellipse mode always did.
		public static Vector2D[] Ellipse(Vector2D start, Vector2D end, int width, int height, int subdivisions, int spikiness, double angle, ref int currentbevel)
		{
			// No shape
			if(end.x == start.x && end.y == start.y) return new Vector2D[0];

			// Line
			if(end.x == start.x || end.y == start.y) return new[] { start, end };

			// Got shape
			if(subdivisions < 6)
				currentbevel = 0; // Works strange otherwise
			else if(spikiness < 0)
				currentbevel = -Math.Min(Math.Abs(spikiness), Math.Min(width, height) / 2) + 1;
			else
				currentbevel = spikiness;

			Vector2D[] shape = new Vector2D[subdivisions + 1];

			bool dobevel = false;
			double hw = width / 2.0;
			double hh = height / 2.0;

			Vector2D center = new Vector2D(start.x + hw, start.y + hh);
			double curangle = angle;
			double anglestep = -Angle2D.PI / subdivisions * 2;

			for(int i = 0; i < subdivisions; i++)
			{
				double px, py;
				if(dobevel)
				{
					px = (center.x - Math.Sin(curangle) * (hw + currentbevel));
					py = (center.y - Math.Cos(curangle) * (hh + currentbevel));
				}
				else
				{
					px = (center.x - Math.Sin(curangle) * hw);
					py = (center.y - Math.Cos(curangle) * hh);
				}
				dobevel = !dobevel;
				shape[i] = new Vector2D(px, py);
				curangle += anglestep;
			}

			// Add final point
			shape[subdivisions] = shape[0];

			// Now fit it inside the bounding box
			double minx = double.MaxValue;
			double miny = double.MaxValue;
			double maxx = double.MinValue;
			double maxy = double.MinValue;

			foreach(Vector2D v in shape)
			{
				if(v.x < minx) minx = v.x;
				if(v.x > maxx) maxx = v.x;
				if(v.y < miny) miny = v.y;
				if(v.y > maxy) maxy = v.y;
			}

			double scalerx = 1.0;
			double scalery = 1.0;

			if(minx != start.x || maxx != end.x)
				scalerx = (end.x - start.x) / (maxx - minx);
			if(miny != start.y)
				scalery = (end.y - start.y) / (maxy - miny);

			if(scalerx != 1.0f || scalery != 1.0f)
			{
				for(int i = 0; i < shape.Length; i++)
				{
					shape[i].x = ((center.x - shape[i].x) * scalerx + center.x);
					shape[i].y = ((center.y - shape[i].y) * scalery + center.y);
				}
			}

			// Shape extents again, for the offset
			minx = double.MaxValue;
			miny = double.MaxValue;
			foreach(Vector2D v in shape)
			{
				if(v.x < minx) minx = v.x;
				if(v.y < miny) miny = v.y;
			}

			Vector2D offset = new Vector2D();
			if(minx != start.x) offset.x = start.x - minx;
			if(miny != start.y) offset.y = start.y - miny;

			if(offset.x != 0.0 || offset.y != 0.0)
				for(int i = 0; i < shape.Length; i++) shape[i] += offset;

			return shape;
		}

		#endregion

		#region ================== Grid

		// The grid's paths: the outline first, then the dividers, then the diagonals. slicesh and slicesv are the cell
		// counts used (the lock modes take them from the grid size).
		public static List<Vector2D[]> Grid(Vector2D s, Vector2D e, int width, int height, GridShapeOptions o, double gridsize, double gridsizey,
			double gridsizef, double gridsizeyf, bool issquare, out int slicesh, out int slicesv)
		{
			slicesh = o.HorizontalSlices;
			slicesv = o.VerticalSlices;

			// No shape
			if(s == e) return new List<Vector2D[]>();

			switch(o.LockMode)
			{
				case DrawGridMode.GridLockMode.HORIZONTAL:
					slicesh = Convert.ToInt32(Math.Ceiling(Math.Abs(width) / gridsize));
					break;

				case DrawGridMode.GridLockMode.VERTICAL:
					slicesv = Convert.ToInt32(Math.Ceiling(Math.Abs(height) / gridsizey));
					break;

				case DrawGridMode.GridLockMode.BOTH:
					slicesh = Convert.ToInt32(Math.Ceiling(Math.Abs(width) / gridsize));
					slicesv = Convert.ToInt32(Math.Ceiling(Math.Abs(height) / gridsizey));
					break;
			}

			// Create a segmented line
			List<Vector2D[]> shapes;
			if(width == 0 || height == 0)
			{
				if(slicesh > 0 && width > 0)
				{
					shapes = new List<Vector2D[]>();
					int step = width / slicesh;
					for(int w = 0; w < slicesh; w++)
						shapes.Add(new[] { new Vector2D(s.x + step * w, s.y), new Vector2D(s.x + step * w + step, s.y) });
					return shapes;
				}

				if(slicesv > 0 && height > 0)
				{
					shapes = new List<Vector2D[]>();
					int step = height / slicesv;
					for(int h = 0; h < slicesv; h++)
						shapes.Add(new[] { new Vector2D(s.x, s.y + step * h), new Vector2D(s.x, s.y + step * h + step) });
					return shapes;
				}

				// Create a line
				return new List<Vector2D[]> { new[] { s, e } };
			}

			// Create grid shape
			List<Vector2D> rect = new List<Vector2D> { s, new Vector2D(s.x, e.y), e, new Vector2D(e.x, s.y), s };
			if(slicesh == 1 && slicesv == 1)
			{
				if(o.Triangulate) rect.AddRange(new[] { s, e });
				return new List<Vector2D[]> { rect.ToArray() };
			}

			// Create blocks
			shapes = new List<Vector2D[]> { rect.ToArray() };
			RectangleF[,] blocks = new RectangleF[slicesh, slicesv];
			for(int w = 0; w < slicesh; w++)
			{
				for(int h = 0; h < slicesv; h++)
				{
					double left = (InterpolationTools.Interpolate(s.x, e.x, (double)w / slicesh, o.HorizontalInterpolation));
					double top = (InterpolationTools.Interpolate(s.y, e.y, (double)h / slicesv, o.VerticalInterpolation));
					double right = (InterpolationTools.Interpolate(s.x, e.x, (w + 1.0f) / slicesh, o.HorizontalInterpolation));
					double bottom = (InterpolationTools.Interpolate(s.y, e.y, (h + 1.0f) / slicesv, o.VerticalInterpolation));
					blocks[w, h] = RectangleF.FromLTRB((float)left, (float)top, (float)right, (float)bottom);
				}
			}

			// Add subdivisions
			if(slicesh > 1)
			{
				for(int w = 1; w < slicesh; w++)
				{
					float px = blocks[w, 0].X;
					shapes.Add(new[] { new Vector2D(px, s.y), new Vector2D(px, e.y) });
				}
			}
			if(slicesv > 1)
			{
				for(int h = 1; h < slicesv; h++)
				{
					float py = blocks[0, h].Y;
					shapes.Add(new[] { new Vector2D(s.x, py), new Vector2D(e.x, py) });
				}
			}

			// Triangulate?
			if(o.Triangulate)
			{
				double cells = (issquare ? (s.x + e.y) / gridsizef : s.x / gridsizef + e.y / gridsizeyf);
				bool startflip = ((int)Math.Round(cells % 2) == 0);
				bool flip = startflip;

				for(int w = 0; w < slicesh; w++)
				{
					for(int h = slicesv - 1; h > -1; h--)
					{
						if(flip)
							shapes.Add(new[] { new Vector2D(blocks[w, h].X, blocks[w, h].Y), new Vector2D(blocks[w, h].Right, blocks[w, h].Bottom) });
						else
							shapes.Add(new[] { new Vector2D(blocks[w, h].Right, blocks[w, h].Y), new Vector2D(blocks[w, h].X, blocks[w, h].Bottom) });

						flip = !flip;
					}

					startflip = !startflip;
					flip = startflip;
				}
			}

			return shapes;
		}

		#endregion
	}

	// The stored options of the grid draw mode that shape the grid
	public struct GridShapeOptions
	{
		public bool Triangulate;
		public DrawGridMode.GridLockMode LockMode;
		public int HorizontalSlices;
		public int VerticalSlices;
		public bool RelativeInterpolation;
		public InterpolationTools.Mode HorizontalInterpolation;
		public InterpolationTools.Mode VerticalInterpolation;
	}

	// The stored shape options of the rectangle, ellipse and grid draw modes, read with the modes' own defaults and clamps.
	// Each mode writes its options when it is left, so while another mode runs the stored values are current.
	public sealed class DrawShapeOptions
	{
		public int RectangleBevel;
		public int RectangleSubdivisions;
		public bool RectangleFromCentre;
		public int EllipseSubdivisions;
		public int EllipseSpikiness;
		public int EllipseAngle; // degrees
		public bool EllipseFromCentre;
		public GridShapeOptions Grid;

		public static DrawShapeOptions Load()
		{
			DrawShapeOptions o = new DrawShapeOptions();
			o.RectangleSubdivisions = General.Clamp(General.Settings.ReadPluginSetting("drawrectanglemode.subdivisions", 0), DrawShapes.RECTANGLE_MIN_SUBDIVISIONS, DrawShapes.RECTANGLE_MAX_SUBDIVISIONS);
			o.RectangleBevel = General.Settings.ReadPluginSetting("drawrectanglemode.bevelwidth", 0);
			o.RectangleFromCentre = General.Settings.ReadPluginSetting("drawrectanglemode.radialdrawing", false);
			o.EllipseSubdivisions = General.Clamp(General.Settings.ReadPluginSetting("drawellipsemode.subdivisions", 8), DrawShapes.ELLIPSE_MIN_SUBDIVISIONS, DrawShapes.ELLIPSE_MAX_SUBDIVISIONS);
			o.EllipseSpikiness = General.Settings.ReadPluginSetting("drawellipsemode.bevelwidth", 0);
			o.EllipseAngle = General.Settings.ReadPluginSetting("drawellipsemode.angle", 0);
			o.EllipseFromCentre = General.Settings.ReadPluginSetting("drawellipsemode.radialdrawing", false);
			o.Grid.Triangulate = General.Settings.ReadPluginSetting("drawgridmode.triangulate", false);
			o.Grid.LockMode = (DrawGridMode.GridLockMode)General.Settings.ReadPluginSetting("drawgridmode.gridlockmode", 0);
			o.Grid.HorizontalSlices = Math.Max(General.Settings.ReadPluginSetting("drawgridmode.horizontalslices", 3), 1);
			o.Grid.VerticalSlices = Math.Max(General.Settings.ReadPluginSetting("drawgridmode.verticalslices", 3), 1);
			o.Grid.RelativeInterpolation = General.Settings.ReadPluginSetting("drawgridmode.relativeinterpolation", true);
			o.Grid.HorizontalInterpolation = (InterpolationTools.Mode)General.Settings.ReadPluginSetting("drawgridmode.horizontalinterpolation", 0);
			o.Grid.VerticalInterpolation = (InterpolationTools.Mode)General.Settings.ReadPluginSetting("drawgridmode.verticalinterpolation", 0);
			return o;
		}
	}
}
