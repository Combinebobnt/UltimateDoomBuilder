#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// Draws and removes rulers. Rulers are view data: this mode never touches the map or its undo history.
	[EditMode(DisplayName = "Measure Mode",
			  SwitchAction = "measuremode",
			  ButtonImage = "MeasureMode.png",
			  ButtonOrder = int.MinValue + 303,
			  ButtonGroup = "000_editing",
			  UseByDefault = true,
			  AllowCopyPaste = false)]

	public class MeasureMode : BaseClassicMode
	{
		#region ================== Constants

		private const float SAME_SPOT_PIXELS = 4f;

		#endregion

		#region ================== Variables

		private readonly RulerSession session = new RulerSession();
		private LineLengthLabel label;
		private Vector2D snapped;
		private bool pressstarted; // The current left press started a ruler
		private Vector2D pressmousepos;

		#endregion

		#region ================== Events

		public override void OnHelp()
		{
			General.ShowHelp("e_measure.html");
		}

		public override void OnEngage()
		{
			base.OnEngage();
			renderer.SetPresentation(Presentation.Standard);
			label = new LineLengthLabel(true, true);
			if(!General.Settings.ShowRulers) General.Actions.InvokeAction("builder_togglerulers");
			General.Interface.SetCursor(Cursors.Cross);
		}

		public override void OnDisengage()
		{
			session.Clear();
			if(label != null) label.Dispose();
			label = null;
			General.Interface.SetCursor(Cursors.Default);
			base.OnDisengage();
		}

		// Esc cancels the pending ruler, else returns to the mode Measure was entered from
		public override void OnCancel()
		{
			if(session.State == RulerSessionState.Pending)
			{
				session.Clear();
				pressstarted = false;
				UpdateOverlay();
				return;
			}

			base.OnCancel();
			Type previous = General.Editing.PreviousStableMode;
			bool usable = previous != null && previous != GetType() && typeof(ClassicMode).IsAssignableFrom(previous);
			General.Editing.ChangeMode(usable ? previous.Name : typeof(LinedefsMode).Name);
		}

		public override void OnRedrawDisplay()
		{
			renderer.RedrawSurface();

			if(renderer.StartPlotter(true))
			{
				renderer.PlotLinedefSet(General.Map.Map.Linedefs);
				renderer.PlotVerticesSet(General.Map.Map.Vertices);
				renderer.Finish();
			}

			if(renderer.StartThings(true))
			{
				renderer.RenderThingSet(General.Map.ThingsFilter.HiddenThings, General.Settings.HiddenThingsAlpha);
				renderer.RenderThingSet(General.Map.ThingsFilter.VisibleThings, General.Settings.ActiveThingsAlpha);
				renderer.Finish();
			}

			UpdateOverlay();
		}

		// BaseClassicMode turns a double left-click into an edit click, which would remove the ruler just pinned
		public override void OnMouseDoubleClick(MouseEventArgs e) { }

		public override void OnMouseMove(MouseEventArgs e)
		{
			base.OnMouseMove(e);
			if(panning) return;
			snapped = SnappedPosition();
			session.Move(snapped);
			UpdateOverlay();
		}

		public override void OnMouseLeave(EventArgs e)
		{
			base.OnMouseLeave(e);
			UpdateOverlay();
		}

		// Shift and Ctrl flip the snapping, so the marker follows them
		public override void OnKeyDown(KeyEventArgs e)
		{
			base.OnKeyDown(e);
			if(e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.ControlKey) RefreshSnap();
		}

		public override void OnKeyUp(KeyEventArgs e)
		{
			base.OnKeyUp(e);
			if(e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.ControlKey) RefreshSnap();
		}

		protected override void OnSelectBegin()
		{
			base.OnSelectBegin();
			snapped = SnappedPosition();
			if(session.State != RulerSessionState.Pending && General.Map.Rulers.Count >= Rulers.MAX_RULERS)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "This map has the most rulers it can hold (" + Rulers.MAX_RULERS + "). Remove some first.");
				return;
			}

			pressstarted = (session.State != RulerSessionState.Pending);
			pressmousepos = mousepos;
			if(session.Press(snapped) == RulerSessionState.Done) FinishRuler();
			UpdateOverlay();
		}

		// A release away from the press finishes a drag; one on the same spot arms the second click
		protected override void OnSelectEnd()
		{
			base.OnSelectEnd();
			if(!pressstarted || session.State != RulerSessionState.Pending) return;
			pressstarted = false;
			snapped = SnappedPosition();
			session.Move(snapped);
			if(Vector2D.Distance(mousepos, pressmousepos) < SAME_SPOT_PIXELS || session.End == session.Start) return;
			if(session.Release() == RulerSessionState.Done) FinishRuler();
			UpdateOverlay();
		}

		// Right-click cancels the pending ruler, else removes the newest ruler under the cursor
		protected override void OnEditBegin()
		{
			base.OnEditBegin();
			if(session.State == RulerSessionState.Pending)
			{
				session.Clear();
				pressstarted = false;
				UpdateOverlay();
				return;
			}

			if(General.Map.Rulers.RemoveAt(mousemappos, BuilderPlug.Me.StitchRange / renderer.Scale))
				General.Interface.DisplayStatus(StatusType.Action, "Removed a ruler.");
			else
				General.Interface.DisplayStatus(StatusType.Info, "No ruler under the cursor.");
		}

		#endregion

		#region ================== Methods

		private void RefreshSnap()
		{
			if(!mouseinside) return;
			snapped = SnappedPosition();
			session.Move(snapped);
			UpdateOverlay();
		}

		// Snaps to ruler ends first (so rulers chain), then vertices, lines and the grid, as Draw Lines does
		private Vector2D SnappedPosition()
		{
			List<DrawnVertex> points = new List<DrawnVertex>();
			if(session.State == RulerSessionState.Pending) points.Add(new DrawnVertex { pos = session.Start });
			foreach(Ruler r in General.Map.Rulers.Items)
			{
				points.Add(new DrawnVertex { pos = r.Start });
				points.Add(new DrawnVertex { pos = r.End });
			}

			bool snaptogrid = General.Interface.ShiftState ^ General.Interface.SnapToGrid;
			bool snaptonearest = General.Interface.CtrlState ^ General.Interface.AutoMerge;
			return DrawGeometryMode.GetCurrentPosition(mousemappos, snaptonearest, snaptogrid, false, false, renderer, points).pos;
		}

		private void FinishRuler()
		{
			Vector2D start = session.Start, end = session.End;
			session.Clear();
			pressstarted = false;

			if(start == end)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "The ruler has no length, so nothing was pinned.");
				return;
			}
			if(!General.Map.Rulers.Add(start, end))
			{
				General.Interface.DisplayStatus(StatusType.Warning, "The ruler could not be added.");
				return;
			}

			Ruler added = General.Map.Rulers.Items[General.Map.Rulers.Count - 1];
			General.Interface.DisplayStatus(StatusType.Action, "Ruler: " + FormatStatus(added.Start, added.End, Rulers.FloorDelta(added.Start, added.End)));
		}

		// The status readout: the map label's text plus the signed axis runs
		internal static string FormatStatus(Vector2D start, Vector2D end, double? floordelta)
		{
			string plain = Rulers.FormatLabel(start, end, null);
			string floor = Rulers.FormatLabel(start, end, floordelta).Substring(plain.Length);
			return plain + "; dx " + (end.x - start.x).ToString("0.###", CultureInfo.InvariantCulture)
				+ ", dy " + (end.y - start.y).ToString("0.###", CultureInfo.InvariantCulture) + floor;
		}

		private void UpdateOverlay()
		{
			if(!renderer.StartOverlay(true)) return;

			float vsize = (renderer.VertexSize + 1.0f) / renderer.Scale;
			PixelColor c = General.Colors.MeasureLabels;
			if(session.State == RulerSessionState.Pending)
			{
				renderer.RenderLine(session.Start, session.End, 1f, c, true);
				renderer.RenderRectangleFilled(new RectangleF((float)(session.Start.x - vsize), (float)(session.Start.y - vsize), vsize * 2.0f, vsize * 2.0f), c, true);
				if(session.Start != session.End && label != null)
				{
					label.Move(session.Start, session.End);
					renderer.RenderText(label);
				}
			}
			if(mouseinside)
				renderer.RenderRectangleFilled(new RectangleF((float)(snapped.x - vsize), (float)(snapped.y - vsize), vsize * 2.0f, vsize * 2.0f), General.Colors.Highlight, true);

			renderer.Finish();
			renderer.Present();
		}

		#endregion
	}
}
