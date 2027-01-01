#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// Line drawing in Visual mode: Select adds a point where the aim meets the drawing plane, Edit finishes.
	// The plane is the first point's surface; the points are map positions, committed as a 2D draw would.
	internal sealed class VisualDrawSession : IVisualToolSession
	{
		#region ================== Constants

		private const double CROSS_PIXELS = 6.0;
		internal const string HOW_TO = "Select adds a point, Edit or Enter finishes, Escape cancels.";

		#endregion

		#region ================== Variables

		private readonly BaseVisualMode mode;
		private readonly List<DrawnVertex> points = new List<DrawnVertex>();
		private SectorLevel level;        // locked by the first point; its plane is read live, since heights can change mid-draw
		private SectorLevel cursorlevel;  // the locked level, or the surface aimed at before the first point
		private DrawnVertex cursor;
		private bool hascursor;
		private string nocursor;    // why there is no cursor
		private double unitsperpixel;
		private bool finishonrelease;

		#endregion

		#region ================== Properties

		public string Name { get { return "Line drawing"; } }
		public bool EndsOnUndo { get { return true; } }
		public List<DrawnVertex> Points { get { return points; } }

		#endregion

		#region ================== Constructor

		public VisualDrawSession(BaseVisualMode mode)
		{
			this.mode = mode;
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

		public void Process(long deltatime) { UpdateCursor(); }

		public void EndStroke() { }

		public void End(string reason)
		{
			if(!string.IsNullOrEmpty(reason)) General.Interface.DisplayStatus(StatusType.Action, reason);
		}

		public void AddOverlay(List<Line3D> lines)
		{
			if(points.Count == 0 && !hascursor) return;
			Plane p = ((points.Count > 0) ? level : cursorlevel).plane;
			VisualDrawing.PreviewLines(points, hascursor, cursor.pos, p, General.Colors.Selection, General.Colors.Highlight, lines);
			if(hascursor) VisualDrawing.CursorCross(cursor.pos, p, CROSS_PIXELS * unitsperpixel, General.Colors.Highlight, lines);
		}

		#endregion

		#region ================== Drawing

		// Adds a point at the cursor; true when it closes the drawing, which the caller then finishes
		public bool AddPoint()
		{
			mode.PickTargetForTool();
			UpdateCursor();
			if(!hascursor)
			{
				General.Interface.DisplayStatus(StatusType.Warning, nocursor);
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
			if(rule == DrawPointResult.Close) return true;
			ShowPointStatus();
			return false;
		}

		public void RemoveLast()
		{
			if(points.Count == 0) return;
			points.RemoveAt(points.Count - 1);
			finishonrelease = false;
			if(points.Count == 0) General.Interface.DisplayStatus(StatusType.Action, "Line drawing: no points. " + HOW_TO);
			else ShowPointStatus();
		}

		private void ShowPointStatus()
		{
			Vector2D last = points[points.Count - 1].pos;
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

		// Where the next point would land: the aim on the drawing plane, snapped as 2D drawing snaps
		private void UpdateCursor()
		{
			hascursor = false;
			SectorLevel l = level;
			if(points.Count == 0 && !AimedLevel(out l)) return;
			Plane p = l.plane;

			Vector3D from = General.Map.VisualCamera.Position;
			Vector3D hit = VisualDrawing.RayPlanePoint(from, mode.PickingDir, p, mode.PickRangeForTool);
			if(!hit.IsFinite())
			{
				nocursor = "Can't draw there: aim at the drawing plane, within picking range.";
				return;
			}

			unitsperpixel = UnitsPerPixel((hit - from).GetLength());
			cursor = DrawSnap.Position(hit, BuilderPlug.Me.StitchRange * unitsperpixel, General.Interface.AutoMerge, General.Interface.SnapToGrid,
				false, false, points, new MapDrawSnapSource(null));
			cursorlevel = l;
			hascursor = true;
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

			nocursor = "Aim at a floor or ceiling to start drawing.";
			return false;
		}

		// The view's real vertical angle, from the rays through the top and bottom of the display
		private double UnitsPerPixel(double distance)
		{
			Size view = General.Interface.Display.ClientSize;
			if(view.Height <= 0) return 0.0;
			Vector3D top = mode.Renderer.DisplayToWorld(new Vector2D(view.Width / 2.0, 0.0));
			Vector3D bottom = mode.Renderer.DisplayToWorld(new Vector2D(view.Width / 2.0, view.Height));
			double cos = Math.Max(-1.0, Math.Min(1.0, Vector3D.DotProduct(top, bottom)));
			return VisualDrawing.WorldUnitsPerPixel(distance, Math.Acos(cos), view.Height);
		}

		#endregion
	}
}
