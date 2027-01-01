#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// Drawing in Visual mode: Select adds a point where the aim meets the drawing plane, or on a wall's linedef, Edit finishes.
	// The plane is the first point's surface; the points are map positions, committed as a 2D draw would. A shape takes
	// two corners instead and commits on the second.
	internal sealed class VisualDrawSession : IVisualToolSession
	{
		#region ================== Constants

		internal const double CROSS_PIXELS = 6.0;
		internal const double TARGET_PIXELS = 9.0;
		internal const int GRID_PATCH_CELLS = 8;
		internal const double AXIS_REACH = 1024.0;  // map units each way from the 2D cursor
		internal const int COPY_ALPHA = 96;
		internal const string HOW_TO = "Select adds a point, Edit or Enter finishes, Escape cancels.";
		internal const string SHAPE_HOW_TO = "Select places a corner, then the opposite corner (Edit or Enter places it too), Backspace removes the corner, Escape cancels.";

		#endregion

		#region ================== Variables

		private readonly BaseVisualMode mode;
		private readonly VisualDrawShape shape;
		private readonly List<DrawnVertex> points = new List<DrawnVertex>();
		private string sizestatus;  // the last corner status shown, so it is only redisplayed when it changes
		private SectorLevel level;        // locked by the first point; its plane is read live, since heights can change mid-draw
		private SectorLevel cursorlevel;  // the locked level, or the surface aimed at before the first point
		private DrawnVertex cursor;
		private DrawSnapTarget target;  // what the cursor stitched to
		private bool hascursor;
		private string nocursor;    // why there is no cursor
		private double unitsperpixel;
		private bool finishonrelease;

		#endregion

		#region ================== Properties

		public string Name { get { return shape.Name; } }
		public bool EndsOnUndo { get { return true; } }
		public List<DrawnVertex> Points { get { return points; } }
		public VisualDrawShape Shape { get { return shape; } }
		public string HowTo { get { return shape.TwoCorners ? SHAPE_HOW_TO : HOW_TO; } }

		// Whether the drawing has all it needs to commit
		public bool Complete { get { return shape.TwoCorners ? points.Count == 2 : points.Count >= 2; } }

		#endregion

		#region ================== Constructor

		public VisualDrawSession(BaseVisualMode mode, VisualDrawShape shape)
		{
			this.mode = mode;
			this.shape = shape;
		}

		#endregion

		#region ================== Tool session

		public void PrimaryBegin() { finishonrelease = AddPoint(); }

		// A closing point finishes on release, so the release never reaches the new geometry or a dialog
		public void PrimaryEnd()
		{
			if(!finishonrelease) return;
			finishonrelease = false;
			mode.FinishVisualDraw();
		}

		public void SecondaryBegin() { }
		public void SecondaryEnd() { mode.FinishVisualDraw(); }

		public void Process(long deltatime)
		{
			UpdateCursor();
			if(shape.TwoCorners && points.Count == 1 && hascursor) ShowSizeStatus();
		}

		public void EndStroke() { }

		public void End(string reason)
		{
			if(!string.IsNullOrEmpty(reason)) General.Interface.DisplayStatus(StatusType.Action, reason);
		}

		public void AddOverlay(List<Line3D> lines)
		{
			if(points.Count == 0 && !hascursor) return;
			Plane p = ((points.Count > 0) ? level : cursorlevel).plane;
			if(!shape.TwoCorners)
			{
				VisualDrawing.PreviewLines(points, hascursor, cursor.pos, p, General.Colors.Selection, General.Colors.Highlight, lines);
			}
			else if(points.Count > 0)
			{
				// The shape the cursor would make, and the first corner
				if(hascursor)
					foreach(List<DrawnVertex> path in shape.Paths(points[0], cursor))
						VisualDrawing.PreviewLines(path, false, cursor.pos, p, General.Colors.Selection, General.Colors.Highlight, lines);
				VisualDrawing.TargetDiamond(points[0].pos, p, TARGET_PIXELS * unitsperpixel, General.Colors.Selection, lines);
			}
			if(!hascursor) return;

			VisualDrawing.CursorCross(cursor.pos, p, CROSS_PIXELS * unitsperpixel, General.Colors.Highlight, lines);
			switch(target.Kind)
			{
				case DrawSnapKind.Point:
				case DrawSnapKind.Vertex:
					VisualDrawing.TargetDiamond(target.Position, p, TARGET_PIXELS * unitsperpixel, General.Colors.Indication, lines);
					break;
				case DrawSnapKind.Line:
					VisualDrawing.TargetLine(target.Line, p, General.Colors.Indication, lines);
					break;
			}
			AddSymmetryOverlay(p, lines);
		}

		// The mirror axes, a cross at the 2D cursor, and the drawing as the commit would make it with its copies, or the
		// cursor's copies before there is a line. No copies when one would leave the map, since the commit draws none then.
		private void AddSymmetryOverlay(Plane p, List<Line3D> lines)
		{
			if(!SymmetryOn) return;
			SymmetryOptions o = mode.Symmetry;
			Vector2D pivot = General.Map.Cursor2D.Position;
			GameConfiguration cfg = General.Map.Config;
			if(o.MirrorX)
				VisualDrawing.TargetLine(new Line2D(pivot.x, Math.Max(pivot.y - AXIS_REACH, cfg.BottomBoundary), pivot.x, Math.Min(pivot.y + AXIS_REACH, cfg.TopBoundary)),
					p, General.Colors.Indication, lines);
			if(o.MirrorY)
				VisualDrawing.TargetLine(new Line2D(Math.Max(pivot.x - AXIS_REACH, cfg.LeftBoundary), pivot.y, Math.Min(pivot.x + AXIS_REACH, cfg.RightBoundary), pivot.y),
					p, General.Colors.Indication, lines);
			VisualDrawing.CursorCross(pivot, p, TARGET_PIXELS * unitsperpixel, General.Colors.Indication, lines);

			PixelColor copy = General.Colors.Selection.WithAlpha(COPY_ALPHA);
			List<List<DrawnVertex>> draft = DraftPaths();
			if(draft.Count == 0)
			{
				foreach(Vector2D c in CursorCopies(o, pivot))
					if(c.x >= cfg.LeftBoundary && c.x <= cfg.RightBoundary && c.y >= cfg.BottomBoundary && c.y <= cfg.TopBoundary)
						VisualDrawing.CursorCross(c, p, CROSS_PIXELS * unitsperpixel, copy, lines);
				return;
			}

			string warning, suffix;
			List<List<DrawnVertex>> all = DrawingSymmetry.Apply(draft, o, true, pivot, cfg.LeftBoundary, cfg.RightBoundary, cfg.TopBoundary,
				cfg.BottomBoundary, General.Map.FormatInterface.VertexDecimals, out warning, out suffix);
			if(warning != null) return;
			foreach(List<DrawnVertex> path in all) VisualDrawing.PreviewLines(path, false, cursor.pos, p, copy, copy, lines);
		}

		// The drawing so far with the cursor as its next point: the line with its rubber band, or the shape to the cursor
		private List<List<DrawnVertex>> DraftPaths()
		{
			List<List<DrawnVertex>> result = new List<List<DrawnVertex>>();
			if(points.Count == 0) return result;
			if(shape.TwoCorners) return shape.Paths(points[0], cursor);
			List<DrawnVertex> path = new List<DrawnVertex>(points);
			if(cursor.pos != points[points.Count - 1].pos) path.Add(cursor);
			if(path.Count > 1) result.Add(path);
			return result;
		}

		// Where the cursor's copies are: radial copies when radial symmetry is on (it replaces the mirror), else reflections
		private IEnumerable<Vector2D> CursorCopies(SymmetryOptions o, Vector2D pivot)
		{
			if(o.Radial)
			{
				for(int k = 1; k < o.Copies; k++) yield return DrawingSymmetry.RadialCopy(cursor.pos, pivot, k, o.Copies);
				yield break;
			}
			for(int r = 1; r < 4; r++)
			{
				bool rx = (r & 1) != 0, ry = (r & 2) != 0;
				if((rx && !o.MirrorX) || (ry && !o.MirrorY)) continue;
				Vector2D c = cursor.pos;
				if(rx) c = PivotMath.MirroredAcross(c, pivot, true);
				if(ry) c = PivotMath.MirroredAcross(c, pivot, false);
				yield return c;
			}
		}

		// A patch of grid cells around the cursor while snapping to the grid
		public bool GridPatch(out Plane plane, out Vector2D centre, out double radius)
		{
			plane = new Plane();
			centre = cursor.pos;
			radius = 0.0;
			if(!hascursor || !SnapToGrid) return false;
			plane = ((points.Count > 0) ? level : cursorlevel).plane;
			radius = GRID_PATCH_CELLS / 2.0 * Math.Max(General.Map.Grid.GridSizeF, General.Map.Grid.GridSizeYF);
			return true;
		}

		#endregion

		#region ================== Drawing

		// Adds a point at the cursor; true when it closes the drawing or places a shape's second corner, which the caller then finishes
		public bool AddPoint()
		{
			mode.PickTargetForTool();
			UpdateCursor();
			if(!hascursor)
			{
				General.Interface.DisplayStatus(StatusType.Warning, nocursor);
				return false;
			}

			// 2D finishes with nothing here; in Visual mode a lost click is worse than a warning
			if(shape.TwoCorners && points.Count == 1 && DrawPointRules.SamePoint(cursor.pos, points[0].pos))
			{
				General.Interface.DisplayStatus(StatusType.Warning, "The corners are the same point.");
				return false;
			}

			DrawPointResult rule = DrawPointRules.Check(points, cursor.pos, cursor.stitch, General.Map.Config.LeftBoundary,
				General.Map.Config.RightBoundary, General.Map.Config.TopBoundary, General.Map.Config.BottomBoundary);
			if(rule == DrawPointResult.Reject)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Failed to draw point: outside of map boundaries.");
				return false;
			}
			if(rule == DrawPointResult.Skip) return false;

			if(points.Count == 0) level = cursorlevel;
			points.Add(cursor);
			if(rule == DrawPointResult.Close || Complete && shape.TwoCorners) return true;
			ShowPointStatus();
			return false;
		}

		public void RemoveLast()
		{
			if(points.Count == 0) return;
			points.RemoveAt(points.Count - 1);
			finishonrelease = false;
			if(points.Count == 0) General.Interface.DisplayStatus(StatusType.Action, Name + (shape.TwoCorners ? ": no corner. " : ": no points. ") + HowTo);
			else ShowPointStatus();
		}

		// The paths to commit: the drawn line, or the shape between the two corners (none when it draws nothing)
		public List<List<DrawnVertex>> CommitPaths()
		{
			if(!shape.TwoCorners) return new List<List<DrawnVertex>> { new List<DrawnVertex>(points) };
			return shape.Paths(points[0], points[1]);
		}

		// Keeps the second corner off the draft, so a refused commit leaves the first corner to aim again
		public void DropSecondCorner()
		{
			if(shape.TwoCorners && points.Count == 2) points.RemoveAt(1);
			finishonrelease = false;
		}

		// Width, height and the shape's hint, while the second corner is aimed
		private void ShowSizeStatus()
		{
			int w, h;
			shape.Size(points[0], cursor, out w, out h);
			string hint = shape.HintText(points[0], cursor);
			string status = Name + ": " + Math.Abs(w) + " by " + Math.Abs(h) + (hint.Length > 0 ? " (" + hint + ")" : "") + ". " + HowTo;
			if(status == sizestatus) return;
			sizestatus = status;
			General.Interface.DisplayStatus(StatusType.Action, status);
		}

		private void ShowPointStatus()
		{
			Vector2D last = points[points.Count - 1].pos;
			if(shape.TwoCorners)
			{
				sizestatus = null;
				General.Interface.DisplayStatus(StatusType.Action, Name + ": first corner at " + Coordinate(last.x) + ", " + Coordinate(last.y) + ". " + HowTo);
				return;
			}

			if(points.Count == 1)
			{
				General.Interface.DisplayStatus(StatusType.Action, "Line drawing: first point at " + Coordinate(last.x) + ", " + Coordinate(last.y) + ". " + HOW_TO);
				return;
			}

			Vector2D delta = last - points[points.Count - 2].pos;
			int angle = (int)Math.Round(Angle2D.RadToDeg(delta.GetAngle()));
			General.Interface.DisplayStatus(StatusType.Action, "Line drawing: " + points.Count + " points, last line length " + Coordinate(delta.GetLength()) + ", angle " + angle + ".");
		}

		private static string Coordinate(double value)
		{
			return Math.Round(value, General.Map.FormatInterface.VertexDecimals).ToString(System.Globalization.CultureInfo.InvariantCulture);
		}

		#endregion

		#region ================== Aim

		private bool SnapToGrid { get { return shape.LocksToGrid || General.Interface.SnapToGrid; } }
		private bool AutoMerge { get { return !shape.LocksToGrid && General.Interface.AutoMerge; } }

		// Where the next point would land: the aim on the drawing plane, snapped as 2D drawing snaps, or on a wall's linedef
		private void UpdateCursor()
		{
			hascursor = false;
			target = new DrawSnapTarget();
			Vector3D from = General.Map.VisualCamera.Position;
			BaseVisualGeometrySidedef wall = mode.PickResult.picked as BaseVisualGeometrySidedef;
			Linedef wallline = (wall != null && wall.Sidedef != null) ? wall.Sidedef.Line : null;

			// The first point aimed at a wall starts on the floor below the hit; later points always come from the locked plane
			SectorLevel l = level;
			Vector3D hit;
			if(points.Count == 0 && wallline != null)
			{
				l = FloorBelow(wall.Sidedef.Sector, mode.PickHit);
				hit = mode.PickHit;
			}
			else
			{
				if(points.Count == 0 && !AimedLevel(out l)) return;
				hit = VisualDrawing.RayPlanePoint(from, mode.PickingDir, l.plane, mode.PickRangeForTool);
			}
			if(!hit.IsFinite())
			{
				nocursor = "Can't draw there: aim at the drawing plane, within picking range.";
				return;
			}

			unitsperpixel = mode.UnitsPerPixelForTool((hit - from).GetLength());
			double range = BuilderPlug.Me.StitchRange * unitsperpixel;
			cursor = DrawSnap.Position(hit, range, AutoMerge, SnapToGrid, false, false, points, new MapDrawSnapSource(null), out target);

			// A wall takes the point onto its line, split there on commit, unless a drawn point or vertex already did
			if(wallline != null && target.Kind != DrawSnapKind.Point && target.Kind != DrawSnapKind.Vertex
				&& (points.Count == 0 || VisualDrawing.WallSnaps(hit, wallline.Start.Position, wallline.End.Position, range)))
			{
				GridSetup grid = General.Map.Grid;
				List<Vector2D> crossings = SnapToGrid ? wallline.GetGridIntersections(grid.GridRotate, grid.GridOriginX, grid.GridOriginY) : null;
				cursor.pos = VisualDrawing.WallPoint(wallline.Start.Position, wallline.End.Position, mode.PickHit, range, crossings);
				cursor.stitch = true;
				cursor.stitchline = true;
				if(cursor.pos == wallline.Start.Position || cursor.pos == wallline.End.Position)
				{
					target.Kind = DrawSnapKind.Vertex;
					target.Position = cursor.pos;
				}
				else
				{
					target.Kind = DrawSnapKind.Line;
					target.Line = wallline.Line;
				}
			}

			if(AutoMerge && SymmetryOn) SnapToSymmetry(new Vector2D(hit.x, hit.y), range);
			cursorlevel = l;
			hascursor = true;
		}

		private bool SymmetryOn { get { return mode.Symmetry.Any && General.Map.Cursor2D.IsSet; } }

		// Onto a mirror axis or a radial copy of a drawn point within range, as 2D Draw Lines snaps; raw is the unsnapped aim
		private void SnapToSymmetry(Vector2D raw, double range)
		{
			SymmetryOptions o = mode.Symmetry;
			Vector2D pivot = General.Map.Cursor2D.Position;
			Vector2D pos = cursor.pos;
			if(o.MirrorX || o.MirrorY)
				pos = DrawingSymmetry.SnapToMirrorAxis(pos, pivot, o.MirrorX, o.MirrorY, range,
					q => DrawGeometryMode.OnDrawnPointOrVertex(points, q) || General.Map.Map.NearestLinedefRange(q, 0.01) != null);
			if(o.Radial)
				pos = DrawingSymmetry.SnapToRadialCopy(pos, raw, pivot, o.Copies, points, range, q => DrawGeometryMode.OnDrawnPointOrVertex(points, q));
			if(pos == cursor.pos) return;
			cursor.pos = pos;
			target = new DrawSnapTarget();
		}

		// Where a point would land now, for placing the 2D cursor
		public bool CursorPoint(out Vector2D pos)
		{
			mode.PickTargetForTool();
			UpdateCursor();
			pos = cursor.pos;
			return hascursor;
		}

		// The floor of a sector directly below a point, a 3D floor top included
		private SectorLevel FloorBelow(Sector s, Vector3D pos)
		{
			SectorData sd = mode.GetSectorData(s);
			if(!sd.Updated) sd.Update();
			return sd.GetFloorBelow(new Vector3D(pos.x, pos.y, pos.z + 0.01)) ?? sd.Floor;
		}

		// The level of the surface aimed at; a thing stands in for the floor under it
		private bool AimedLevel(out SectorLevel l)
		{
			l = null;
			object picked = mode.PickResult.picked;

			BaseVisualGeometrySector surface = picked as BaseVisualGeometrySector;
			if(surface != null && surface.Level != null)
			{
				l = surface.Level;
				return true;
			}

			if(picked is BaseVisualThing)
			{
				Sector s = mode.SectorAtForTool(mode.PickHit);
				if(s != null)
				{
					SectorData sd = mode.GetSectorData(s);
					if(!sd.Updated) sd.Update();
					l = sd.Floor;
					return true;
				}
			}

			nocursor = "Aim at a floor, ceiling or wall to start drawing.";
			return false;
		}

		#endregion
	}
}
