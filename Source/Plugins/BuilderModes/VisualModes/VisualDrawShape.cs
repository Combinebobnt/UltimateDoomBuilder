#region ================== Namespaces

using System.Collections.Generic;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	internal enum VisualDrawShapeKind { Lines, Rectangle, Ellipse, Grid }

	// What the Visual mode draw tool makes from its points: free lines, or a shape from two corners built by the
	// matching 2D mode's code with that mode's stored options, read when the tool starts.
	internal sealed class VisualDrawShape
	{
		#region ================== Variables

		private readonly VisualDrawShapeKind kind;
		private readonly DrawShapeOptions options;

		#endregion

		#region ================== Properties

		public VisualDrawShapeKind Kind { get { return kind; } }
		public bool TwoCorners { get { return kind != VisualDrawShapeKind.Lines; } }

		// A grid lock snaps the corners to the grid and never merges, as 2D Draw Grid does
		public bool LocksToGrid { get { return kind == VisualDrawShapeKind.Grid && options.Grid.LockMode != DrawGridMode.GridLockMode.NONE; } }

		public string Name
		{
			get
			{
				switch(kind)
				{
					case VisualDrawShapeKind.Rectangle: return "Rectangle drawing";
					case VisualDrawShapeKind.Ellipse: return "Ellipse drawing";
					case VisualDrawShapeKind.Grid: return "Grid drawing";
					default: return "Line drawing";
				}
			}
		}

		public string Noun { get { return kind.ToString().ToLowerInvariant(); } }
		public string WithArticle { get { return (kind == VisualDrawShapeKind.Ellipse ? "an " : "a ") + Noun; } }

		public string UndoName
		{
			get { return (kind == VisualDrawShapeKind.Lines ? "Line" : kind.ToString()) + " draw (visual mode)"; }
		}

		#endregion

		#region ================== Constructor

		public VisualDrawShape(VisualDrawShapeKind kind)
		{
			this.kind = kind;
			options = (kind == VisualDrawShapeKind.Lines) ? null : DrawShapeOptions.Load();
		}

		#endregion

		#region ================== Shape

		// The options in force, for the start status line
		public string OptionsText()
		{
			switch(kind)
			{
				case VisualDrawShapeKind.Rectangle:
					return "bevel " + options.RectangleBevel + ", " + Count(options.RectangleSubdivisions, "subdivision")
						+ (options.RectangleFromCentre ? ", from the centre" : "") + "; change them in 2D Draw Rectangle";
				case VisualDrawShapeKind.Ellipse:
					return Count(options.EllipseSubdivisions, "point") + ", spikiness " + options.EllipseSpikiness + ", angle " + options.EllipseAngle
						+ (options.EllipseFromCentre ? ", from the centre" : "") + "; change them in 2D Draw Ellipse";
				case VisualDrawShapeKind.Grid:
					string slices = options.Grid.LockMode == DrawGridMode.GridLockMode.BOTH ? "locked to the grid"
						: options.Grid.HorizontalSlices + " by " + options.Grid.VerticalSlices + (options.Grid.LockMode != DrawGridMode.GridLockMode.NONE ? ", one side locked to the grid" : "");
					return slices + (options.Grid.Triangulate ? ", triangulated" : "") + "; change them in 2D Draw Grid";
				default:
					return "";
			}
		}

		// The 2D mode's hint for a shape between two corners
		public string HintText(DrawnVertex first, DrawnVertex second)
		{
			switch(kind)
			{
				case VisualDrawShapeKind.Rectangle:
					return Hint("BVL", options.RectangleBevel, "SUB", options.RectangleSubdivisions);
				case VisualDrawShapeKind.Ellipse:
					string hint = Hint("BVL", options.EllipseSpikiness, "VERTS", options.EllipseSubdivisions);
					if(options.EllipseAngle != 0) hint += (hint.Length > 0 ? "; " : "") + "ANGLE: " + options.EllipseAngle;
					return hint;
				case VisualDrawShapeKind.Grid:
					int sh, sv;
					Build(first, second, out sh, out sv);
					return (sh > 1 || sv > 1) ? "H: " + (sh - 1) + "; V: " + (sv - 1) : "";
				default:
					return "";
			}
		}

		// The width and height of the shape's box in the grid-rotated frame, as the 2D mode measures them
		public void Size(DrawnVertex first, DrawnVertex second, out int width, out int height)
		{
			Vector2D s, e;
			double rot = General.Map.Grid.GridRotate;
			Vector2D a = first.pos.GetRotated(-rot), b = second.pos.GetRotated(-rot);
			bool ok = (kind == VisualDrawShapeKind.Grid)
				? DrawShapes.GridCorners(a, b, options.Grid.RelativeInterpolation, out s, out e, out width, out height)
				: DrawShapes.RectangleCorners(a, b, FromCentre, out s, out e, out width, out height);
			if(!ok) width = height = 0;
		}

		// The paths the shape draws between two corners, filtered as the 2D mode feeds them; empty when it draws nothing
		public List<List<DrawnVertex>> Paths(DrawnVertex first, DrawnVertex second)
		{
			int sh, sv;
			return Build(first, second, out sh, out sv);
		}

		private bool FromCentre
		{
			get { return kind == VisualDrawShapeKind.Rectangle ? options.RectangleFromCentre : options.EllipseFromCentre; }
		}

		private List<List<DrawnVertex>> Build(DrawnVertex first, DrawnVertex second, out int slicesh, out int slicesv)
		{
			List<List<DrawnVertex>> result = new List<List<DrawnVertex>>();
			slicesh = slicesv = 0;
			GridSetup grid = General.Map.Grid;
			double rot = grid.GridRotate;
			Vector2D a = first.pos.GetRotated(-rot), b = second.pos.GetRotated(-rot);
			if(a == b) return result;

			Vector2D s, e;
			int w, h;
			if(kind == VisualDrawShapeKind.Grid)
			{
				if(!DrawShapes.GridCorners(a, b, options.Grid.RelativeInterpolation, out s, out e, out w, out h)) return result;
				foreach(Vector2D[] shape in DrawShapes.Grid(s, e, w, h, options.Grid, grid.GridSize, grid.GridSizeY, grid.GridSizeF, grid.GridSizeYF,
					grid.IsSquare, out slicesh, out slicesv))
				{
					List<DrawnVertex> path = new List<DrawnVertex>(shape.Length);
					foreach(Vector2D v in shape) path.Add(Point(v.GetRotated(rot), second.stitchline));
					result.Add(path);
				}
				return result;
			}

			if(!DrawShapes.RectangleCorners(a, b, FromCentre, out s, out e, out w, out h)) return result;
			Vector2D[] outline;
			int bevel = 0;
			int minpoints;
			if(kind == VisualDrawShapeKind.Rectangle)
			{
				outline = DrawShapes.Rectangle(s, e, w, h, options.RectangleBevel, options.RectangleSubdivisions, out bevel);
				minpoints = 4;
			}
			else
			{
				outline = DrawShapes.Ellipse(s, e, w, h, options.EllipseSubdivisions, options.EllipseSpikiness, Angle2D.DegToRad(options.EllipseAngle), ref bevel);
				minpoints = 3;
			}

			// The 2D mode feeds each point through the draw rules: repeats drop, outside points are refused, a close ends it
			List<DrawnVertex> points = new List<DrawnVertex>(outline.Length);
			foreach(Vector2D v in outline)
			{
				Vector2D pos = v.GetRotated(rot);
				DrawPointResult rule = DrawPointRules.Check(points, pos, true, General.Map.Config.LeftBoundary, General.Map.Config.RightBoundary,
					General.Map.Config.TopBoundary, General.Map.Config.BottomBoundary);
				if(rule == DrawPointResult.Reject || rule == DrawPointResult.Skip) continue;
				points.Add(Point(pos, true));
				if(rule == DrawPointResult.Close) break;
			}

			if(points.Count > minpoints || points.Count == 2) result.Add(points);
			return result;
		}

		private static DrawnVertex Point(Vector2D pos, bool stitchline)
		{
			DrawnVertex v = new DrawnVertex();
			v.pos = pos;
			v.stitch = true;
			v.stitchline = stitchline;
			return v;
		}

		private static string Hint(string a, int va, string b, int vb)
		{
			List<string> parts = new List<string>();
			if(va != 0) parts.Add(a + ": " + va);
			if(vb != 0) parts.Add(b + ": " + vb);
			return string.Join("; ", parts.ToArray());
		}

		private static string Count(int n, string noun)
		{
			return n + " " + noun + (n == 1 ? "" : "s");
		}

		#endregion
	}
}
