#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.BuilderModes.Interface;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	[EditMode(DisplayName = "Array Duplicate",
			  AllowCopyPaste = false,
			  Volatile = true)]
	public sealed class ArrayDuplicateMode : BaseClassicMode
	{
		#region ================== Constants

		private const float LINE_THICKNESS = 0.6f;

		// Above this many preview segments each copy is drawn as its bounding box
		private const int MAX_PREVIEW_SEGMENTS = 20000;

		#endregion

		#region ================== Variables

		private readonly CapturedSelection source;
		private readonly Vector2D center;
		private readonly RectangleF bounds;
		private ArrayDuplicatePanel panel;
		private List<ArrayPlacement> placements = new List<ArrayPlacement>();
		private string problem;

		// A left drag moves (linear) or turns (radial) the first copy
		private bool dragging;
		private Vector2D dragstart;
		private int dragoffsetx, dragoffsety;
		private double dragangle;

		#endregion

		#region ================== Properties

		// Just keep the base mode button checked
		public override string EditModeButtonName { get { return General.Editing.PreviousStableMode.Name; } }

		// For the host check
		internal ArrayDuplicatePanel Panel { get { return panel; } }
		internal IList<ArrayPlacement> Placements { get { return placements; } }
		internal string Problem { get { return problem; } }

		#endregion

		#region ================== Constructor

		internal ArrayDuplicateMode(CapturedSelection source)
		{
			this.source = source;
			center = source.Center;
			double left = double.MaxValue, bottom = double.MaxValue, right = double.MinValue, top = double.MinValue;
			foreach(Vector2D p in source.Points)
			{
				left = Math.Min(left, p.x); bottom = Math.Min(bottom, p.y);
				right = Math.Max(right, p.x); top = Math.Max(top, p.y);
			}
			bounds = source.Points.Count == 0 ? RectangleF.Empty : RectangleF.FromLTRB((float)left, (float)bottom, (float)right, (float)top);
		}

		#endregion

		#region ================== Methods

		private void UpdatePlacements()
		{
			if(panel.Radial && General.Map.Cursor2D.IsSet)
				placements = ArrayDuplicate.Radial(panel.Copies, General.Map.Cursor2D.Position, panel.EffectiveAngleStep, panel.RotateCopies, center);
			else
				placements = ArrayDuplicate.Linear(panel.Copies, new Vector2D(panel.OffsetX, panel.OffsetY));
			problem = ArrayDuplicateApply.Check(source, placements);
		}

		internal ArrayDuplicateOptions Options()
		{
			return new ArrayDuplicateOptions
			{
				FloorStep = panel.FloorStep,
				CeilingStep = panel.CeilingStep,
				ChangeTags = panel.ChangeTags,
				RemoveActions = panel.RemoveActions,
				PrecisePosition = General.Settings.ReadPluginSetting("editselectionmode.usepreciseposition", true),
			};
		}

		private void OnValuesChanged(object sender, EventArgs e)
		{
			UpdatePlacements();
			General.Interface.RedrawDisplay();
		}

		private void OnCursorChanged(object sender, EventArgs e)
		{
			panel.UpdateCursorState();
			UpdatePlacements();
			General.Interface.RedrawDisplay();
		}

		#endregion

		#region ================== Events

		public override void Dispose()
		{
			if(!isdisposed)
			{
				if(panel != null) panel.Dispose();
				base.Dispose();
			}
		}

		public override void OnHelp()
		{
			General.ShowHelp("gzdb/features/general/array_duplicate.html");
		}

		public override void OnEngage()
		{
			base.OnEngage();
			renderer.SetPresentation(Presentation.Standard);

			panel = new ArrayDuplicatePanel();
			panel.UpdateCursorState();
			PasteOptions paste = CopyPasteManager.DefaultPasteOptions;
			int gridsize = General.Map.Grid.GridSize;
			int defaultx = (int)Math.Max(gridsize, Math.Ceiling(bounds.Width / gridsize) * gridsize);
			panel.SetValues(General.Settings.ReadPluginSetting("arrayduplicate.radial", false),
							General.Settings.ReadPluginSetting("arrayduplicate.copies", 3),
							General.Settings.ReadPluginSetting("arrayduplicate.offsetx", defaultx),
							General.Settings.ReadPluginSetting("arrayduplicate.offsety", 0),
							General.Settings.ReadPluginSetting("arrayduplicate.angle", 90.0f),
							General.Settings.ReadPluginSetting("arrayduplicate.fillcircle", true),
							General.Settings.ReadPluginSetting("arrayduplicate.rotate", true),
							General.Settings.ReadPluginSetting("arrayduplicate.floorstep", 0),
							General.Settings.ReadPluginSetting("arrayduplicate.ceilstep", 0),
							paste.ChangeTags, paste.RemoveActions);
			panel.Register();
			panel.OnValueChanged += OnValuesChanged;
			General.Map.Cursor2D.Changed += OnCursorChanged;
			UpdatePlacements();
		}

		public override void OnDisengage()
		{
			base.OnDisengage();
			General.Map.Cursor2D.Changed -= OnCursorChanged;
			panel.OnValueChanged -= OnValuesChanged;
			General.Settings.WritePluginSetting("arrayduplicate.radial", panel.ChosenRadial);
			General.Settings.WritePluginSetting("arrayduplicate.copies", panel.Copies);
			General.Settings.WritePluginSetting("arrayduplicate.offsetx", panel.OffsetX);
			General.Settings.WritePluginSetting("arrayduplicate.offsety", panel.OffsetY);
			General.Settings.WritePluginSetting("arrayduplicate.angle", (float)panel.AngleStep);
			General.Settings.WritePluginSetting("arrayduplicate.fillcircle", panel.FillCircle);
			General.Settings.WritePluginSetting("arrayduplicate.rotate", panel.RotateCopies);
			General.Settings.WritePluginSetting("arrayduplicate.floorstep", panel.FloorStep);
			General.Settings.WritePluginSetting("arrayduplicate.ceilstep", panel.CeilingStep);
			panel.Unregister();
		}

		public override void OnAccept()
		{
			UpdatePlacements();
			if(problem != null)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Can't duplicate: " + problem + ".");
				return;
			}

			if(!ArrayDuplicateApply.Run(source, placements, Options()))
			{
				// Withdrawing the undo also cancels this volatile mode
				if(General.Editing.Mode == this) General.Editing.CancelMode();
				return;
			}

			General.Editing.ChangeMode(General.Editing.PreviousStableMode.Name);
		}

		public override void OnCancel()
		{
			base.OnCancel();
			General.Editing.ChangeMode(General.Editing.PreviousStableMode.Name);
		}

		// Right-click cancels on release, so the release doesn't reach the mode returned to
		protected override void OnEditEnd()
		{
			bool pressed = editpressed;
			base.OnEditEnd();
			if(pressed) OnCancel();
		}

		// BaseClassicMode turns a double left-click into an edit click, which would cancel here
		public override void OnMouseDoubleClick(MouseEventArgs e) { }

		// The drag follows the Select binding, whichever button that is
		protected override void OnSelectBegin()
		{
			base.OnSelectBegin();
			if(!mouseinside) return;
			dragging = true;
			dragstart = mousemappos;
			dragoffsetx = panel.OffsetX;
			dragoffsety = panel.OffsetY;
			dragangle = panel.EffectiveAngleStep;
		}

		protected override void OnSelectEnd()
		{
			base.OnSelectEnd();
			dragging = false;
		}

		public override void OnMouseMove(MouseEventArgs e)
		{
			base.OnMouseMove(e);
			if(!dragging || panning) return;

			bool snap = General.Interface.ShiftState ^ General.Interface.SnapToGrid;
			if(panel.Radial && General.Map.Cursor2D.IsSet)
			{
				Vector2D pivot = General.Map.Cursor2D.Position;
				Vector2D a = dragstart - pivot, b = mousemappos - pivot;
				if(a.GetLengthSq() < 1.0 || b.GetLengthSq() < 1.0) return;
				double delta = Angle2D.RadToDeg(Math.Atan2(b.y, b.x) - Math.Atan2(a.y, a.x));
				double step = dragangle + delta;
				step = snap ? Math.Round(step / 15.0) * 15.0 : Math.Round(step);
				while(step > 360.0) step -= 360.0;
				while(step < -360.0) step += 360.0;
				panel.SetAngle(step);
			}
			else
			{
				Vector2D delta = mousemappos - dragstart;
				double grid = snap ? General.Map.Grid.GridSize : 1.0;
				panel.SetOffset(dragoffsetx + (int)(Math.Round(delta.x / grid) * grid), dragoffsety + (int)(Math.Round(delta.y / grid) * grid));
			}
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
				renderer.RenderThingSet(General.Map.Map.Things, General.Settings.ActiveThingsAlpha);
				renderer.Finish();
			}

			if(renderer.StartOverlay(true))
			{
				PixelColor color = (problem == null ? General.Colors.Selection : General.Colors.Indication).WithAlpha(128);
				bool boxes = (long)placements.Count * (source.Lines.Count + source.Things.Count) > MAX_PREVIEW_SEGMENTS;

				if(panel.Radial && General.Map.Cursor2D.IsSet && placements.Count > 0)
				{
					Vector2D pivot = General.Map.Cursor2D.Position;
					renderer.RenderLine(pivot, center, 1.0f, General.Colors.Guideline.WithAlpha(128), true);
					renderer.RenderLine(pivot, placements[0].Apply(center), 1.0f, General.Colors.Guideline, true);
				}

				foreach(ArrayPlacement p in placements)
				{
					if(boxes)
					{
						RenderBox(p, color);
						continue;
					}

					foreach(Line2D l in source.Lines)
						renderer.RenderLine(p.Apply(l.v1), p.Apply(l.v2), LINE_THICKNESS, color, true);
					foreach(CapturedThing t in source.Things)
					{
						Vector2D c = p.Apply(t.Position);
						float r = Math.Max(t.Size, 8.0f);
						renderer.RenderRectangle(new RectangleF((float)(c.x - r), (float)(c.y - r), r * 2.0f, r * 2.0f), 1.0f, color, true);
					}
				}

				renderer.Finish();
			}

			renderer.Present();
		}

		private void RenderBox(ArrayPlacement p, PixelColor color)
		{
			Vector2D a = p.Apply(new Vector2D(bounds.Left, bounds.Top));
			Vector2D b = p.Apply(new Vector2D(bounds.Right, bounds.Top));
			Vector2D c = p.Apply(new Vector2D(bounds.Right, bounds.Bottom));
			Vector2D d = p.Apply(new Vector2D(bounds.Left, bounds.Bottom));
			renderer.RenderLine(a, b, LINE_THICKNESS, color, true);
			renderer.RenderLine(b, c, LINE_THICKNESS, color, true);
			renderer.RenderLine(c, d, LINE_THICKNESS, color, true);
			renderer.RenderLine(d, a, LINE_THICKNESS, color, true);
		}

		#endregion
	}
}
