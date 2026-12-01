#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Types;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public enum PlaceThingsTool
	{
		Place,
		Brush,
		Line,
		Shape,
	}

	public enum PlaceThingsAngle
	{
		Preview,
		Random,
		Face2DCursor,
		Away2DCursor,
	}

	[EditMode(DisplayName = "Place Things Mode",
			  SwitchAction = "placethingsmode",
			  ButtonImage = "PlaceThingsMode.png",
			  ButtonOrder = int.MinValue + 301,
			  ButtonGroup = "000_editing",
			  UseByDefault = true)]

	public class PlaceThingsMode : BaseClassicMode
	{
		#region ================== Constants

		private const string SETTINGS = "placethingsmode.";
		private static readonly PixelColor REFUSED_COLOR = new PixelColor(255, 255, 48, 48);
		private const int BRUSH_OUTLINE_SEGMENTS = 64;
		private const int MAX_BRUSH_THINGS = 4096;

		#endregion

		#region ================== Variables

		// What gets placed, kept across visits to the mode while the map, its configuration and format stay
		private static Thing template;
		private static MapSet templatemap;
		private static string templateconfig;

		private PlaceThingsOptionsPanel panel;
		private Thing preview;
		private bool previewvisible;
		private PlacementRefusal previewrefusal;
		private StuckHit previewhit;
		private int previewangle;
		private int nextrandomangle;
		private Thing highlighted;
		private bool picking;
		private Vector2D previewpos;
		private bool statusheld;
		private BlockMap<BlockEntry> blockmap;
		private StuckRules rules;
		private readonly Random rng = new Random();

		// The brush drag in progress
		private bool brushing;
		private BrushCells brushcells;
		private Vector2D lastbrushpos;
		private List<Thing> brushplaced;
		private int brushrefused;
		private bool brushcapped;
		private bool rightselects;

		#endregion

		#region ================== Properties

		public override object HighlightedObject { get { return highlighted; } }

		#endregion

		#region ================== Tool entry

		// Switches to this mode's tool, from any mode
		public static void StartTool(PlaceThingsTool tool)
		{
			if(General.Map == null) return;

			PlaceThingsMode mode = General.Editing.Mode as PlaceThingsMode;
			if(mode != null)
			{
				mode.panel.Tool = tool;
				mode.ToolChanged(mode, EventArgs.Empty);
				return;
			}

			General.Settings.WritePluginSetting(SETTINGS + "tool", (int)tool);
			General.Editing.ChangeMode(new PlaceThingsMode());
		}

		#endregion

		#region ================== Template

		private static void EnsureTemplate()
		{
			string config = General.Map.Config.Name + "|" + General.Map.FormatInterface.GetType().Name;
			if(template != null && !template.IsDisposed && template.Map != null && !template.Map.IsDisposed &&
			   templatemap == General.Map.Map && templateconfig == config) return;

			template = General.Map.CreatePreviewThing();
			templatemap = General.Map.Map;
			templateconfig = config;
			General.Settings.ApplyDefaultThingSettings(template);
			template.UpdateConfiguration();
		}

		// Gives t a new type with that type's default arguments and user variables
		internal static void ApplyTypeDefaults(Thing t, int type)
		{
			t.Fields.BeforeFieldsChange();
			List<string> uservars = new List<string>();
			foreach(string key in t.Fields.Keys)
				if(key.StartsWith("user_", StringComparison.OrdinalIgnoreCase)) uservars.Add(key);
			foreach(string key in uservars) t.Fields.Remove(key);

			t.Type = type;
			ThingTypeInfo tti = General.Map.Data.GetThingInfoEx(type);
			for(int i = 0; i < Thing.NUM_ARGS; i++)
				t.Args[i] = (tti != null) ? (int)tti.Args[i].DefaultValue : 0;

			if(tti != null && tti.Actor != null)
			{
				Dictionary<string, UniversalType> vars = tti.Actor.GetAllUserVars();
				Dictionary<string, object> defaults = tti.Actor.GetAllUserVarDefaults();
				foreach(string name in vars.Keys)
					if(defaults.ContainsKey(name)) t.Fields[name] = new UniValue(vars[name], defaults[name]);
			}
		}

		private void TemplateChanged()
		{
			template.CopyPropertiesTo(preview);
			preview.UpdateConfiguration();
			ThingTypeInfo info = General.Map.Data.GetThingInfo(template.Type);
			panel.TypeText = info.Title + " (" + template.Type + ")";
			RefreshPreview();
		}

		private void PickFrom(Thing source)
		{
			picking = false;
			source.CopyPropertiesTo(template);
			template.UpdateConfiguration();
			previewangle = template.AngleDoom;
			TemplateChanged();
			Report(StatusType.Action, "Placing copies of thing " + source.Index + " (" + General.Map.Data.GetThingInfo(source.Type).Title + ").");
		}

		#endregion

		#region ================== Placement

		private void BuildBlockmap()
		{
			if(blockmap != null) blockmap.Dispose();
			System.Drawing.RectangleF area = MapSet.CreateArea(General.Map.Map.Vertices);
			area = MapSet.IncreaseArea(area, General.Map.Map.Things);
			blockmap = new BlockMap<BlockEntry>(area);
			blockmap.AddLinedefsSet(General.Map.Map.Linedefs);
			blockmap.AddSectorsSet(General.Map.Map.Sectors);
			blockmap.AddThingsSet(General.Map.Map.Things);

			// The search must reach things whose radius an argument raised past every type's
			rules = StuckRules.FromMap();
			foreach(Thing t in General.Map.Map.Things)
				if(t.Size > rules.MaxRadius) rules.MaxRadius = t.Size;
		}

		// Snaps to the grid when snapping is on (Shift inverts it), and always to the map format's accuracy
		private Vector2D SnapPosition(Vector2D pos)
		{
			if(SnapOn) pos = General.Map.Grid.SnappedToGrid(pos);
			return RoundToFormat(pos);
		}

		private static bool SnapOn { get { return General.Interface.ShiftState ^ General.Interface.SnapToGrid; } }

		private static Vector2D RoundToFormat(Vector2D pos)
		{
			int decimals = General.Map.FormatInterface.VertexDecimals;
			return new Vector2D(Math.Round(pos.x, decimals), Math.Round(pos.y, decimals));
		}

		private int AngleAt(Vector2D pos)
		{
			bool doomangles = General.Map.Config.DoomThingRotationAngles;
			switch(panel.AngleMode)
			{
				case PlaceThingsAngle.Random: return nextrandomangle;
				case PlaceThingsAngle.Face2DCursor:
				case PlaceThingsAngle.Away2DCursor:
					if(!General.Map.Cursor2D.IsSet) return previewangle;
					return PlacementAngles.Facing(pos, General.Map.Cursor2D.Position, panel.AngleMode == PlaceThingsAngle.Away2DCursor, doomangles);
				default: return previewangle;
			}
		}

		// As AngleAt, but each thing of a batch gets its own random angle
		private int BatchAngle(Vector2D pos)
		{
			if(panel.AngleMode == PlaceThingsAngle.Random) return PlacementAngles.Random(rng, General.Map.Config.DoomThingRotationAngles);
			return AngleAt(pos);
		}

		// Whether a refused spot may be placed anyway
		private bool Allowed(PlacementRefusal refusal)
		{
			return refusal == PlacementRefusal.None || (panel.FreePlacement && refusal != PlacementRefusal.OutsideBoundary);
		}

		private static string Describe(PlacementRefusal refusal, StuckHit hit)
		{
			switch(refusal)
			{
				case PlacementRefusal.OutsideBoundary: return "outside the map boundary";
				case PlacementRefusal.Void: return "outside every sector";
				case PlacementRefusal.Line: return "stuck in linedef " + hit.Line.Index;
				case PlacementRefusal.Thing: return "stuck in thing " + hit.Other.Index;
				default: return "free";
			}
		}

		private Thing CreateFromTemplate(Vector2D pos, int angle)
		{
			Thing t = General.Map.Map.CreateThing();
			if(t == null) return null;

			template.CopyPropertiesTo(t);
			t.Move(pos);
			t.Rotate(angle);
			t.UpdateConfiguration();
			t.SnapToAccuracy();
			blockmap.AddThing(t);
			return t;
		}

		// After a batch: one filter update, the placed things become the selection, and the status line counts
		private void FinishBatch(List<Thing> placed, int refused)
		{
			General.Map.ThingsFilter.Update();
			General.Map.Map.ClearSelectedThings();
			int hidden = 0;
			foreach(Thing t in placed)
			{
				t.Selected = true;
				if(!General.Map.ThingsFilter.IsThingVisible(t)) hidden++;
			}
			General.Map.IsChanged = true;

			string status = "Placed " + placed.Count + (placed.Count == 1 ? " thing" : " things");
			if(refused > 0) status += ", refused " + refused;
			if(hidden > 0) status += " (" + hidden + " hidden by the things filter)";
			Report(StatusType.Action, status + ".");
			General.Interface.RedrawDisplay();
		}

		private void PlaceAtCursor()
		{
			RefreshPreview();
			if(!previewvisible) return;

			if(!Allowed(previewrefusal))
			{
				Report(StatusType.Warning, "Can't place here: " + Describe(previewrefusal, previewhit) + ".");
				return;
			}

			General.Map.UndoRedo.CreateUndo("Place thing");
			Thing t = CreateFromTemplate(preview.Position, preview.AngleDoom);
			if(t == null)
			{
				General.Map.UndoRedo.WithdrawUndo();
				return;
			}

			nextrandomangle = PlacementAngles.Random(rng, General.Map.Config.DoomThingRotationAngles);
			FinishBatch(new List<Thing> { t }, 0);
			RefreshPreview();
		}

		#endregion

		#region ================== Brush

		// The brush's cells for the current options; snapped cells sit on grid points, free ones are jittered
		private BrushCells MakeBrushCells(bool snap)
		{
			double diameter = template.Size * 2;
			double spacing = (panel.Spacing > 0) ? Math.Max(BrushCells.MIN_SPACING, panel.Spacing) : BrushCells.AutoSpacing(diameter);
			double jitter = 0;
			if(snap) spacing = BrushCells.GridSpacing(spacing, General.Map.Grid.GridSizeF);
			else jitter = BrushCells.Jitter(spacing, diameter);

			Vector2D origin = new Vector2D(General.Map.Grid.GridOriginX, General.Map.Grid.GridOriginY);
			return new BrushCells(spacing, origin, General.Map.Grid.GridRotate, panel.Density / 100.0, jitter, rng);
		}

		private void StartBrush()
		{
			if(!mouseinside) return;

			General.Map.UndoRedo.CreateUndo("Brush things");
			brushcells = MakeBrushCells(SnapOn);
			brushplaced = new List<Thing>();
			brushrefused = 0;
			brushcapped = false;
			rightselects = (General.Interface.MouseButtons & MouseButtons.Right) != 0;
			brushing = true;
			lastbrushpos = mousemappos;
			BrushStroke(mousemappos);
		}

		// Places a thing in every cell the brush passed over since the last mouse sample
		private void BrushStroke(Vector2D to)
		{
			foreach(Vector2D p in brushcells.Stroke(lastbrushpos, to, panel.BrushRadius))
			{
				if(brushplaced.Count >= MAX_BRUSH_THINGS)
				{
					brushcapped = true;
					break;
				}

				Vector2D pos = RoundToFormat(p);
				int angle = BatchAngle(pos);
				preview.Move(pos);
				preview.Rotate(angle);
				StuckHit hit;
				if(!Allowed(ThingPlacementCheck.CheckPlacement(preview, blockmap, rules, out hit)))
				{
					brushrefused++;
					continue;
				}

				Thing t = CreateFromTemplate(pos, angle);
				if(t == null) break;
				brushplaced.Add(t);
			}
			lastbrushpos = to;

			General.Interface.DisplayStatus(StatusType.Info, "Brushing: " + brushplaced.Count + " placed, " + brushrefused + " refused" + (brushcapped ? "; stopped at " + MAX_BRUSH_THINGS + " things per drag." : "."));
			// The things layer shows them once the batch updates the filter; until then the overlay does
			RefreshPreview();
		}

		// Ends the drag: one undo step for it, withdrawn when cancelled or when nothing landed
		private void EndBrush(bool cancel)
		{
			if(!brushing) return;
			brushing = false;
			brushcells = null;

			if(cancel || brushplaced.Count == 0)
			{
				int count = brushplaced.Count;
				General.Map.UndoRedo.WithdrawUndo();
				if(cancel) Report(StatusType.Action, "Brush cancelled" + (count > 0 ? ": removed " + count + (count == 1 ? " thing." : " things.") : "."));
				else Report(StatusType.Warning, "Brush placed nothing" + (brushrefused > 0 ? ": refused " + brushrefused + "." : "."));
				General.Interface.RedrawDisplay();
			}
			else
			{
				FinishBatch(brushplaced, brushrefused);
				if(brushcapped) Report(StatusType.Warning, "Placed " + brushplaced.Count + " things (the most one drag places), refused " + brushrefused + ".");
			}
			brushplaced = null;
			RefreshPreview();
		}

		private void ResizeBrush(bool bigger)
		{
			int r = panel.BrushRadius;
			r = bigger ? Math.Max(r + 8, (int)Math.Round(r * 1.25)) : Math.Min(r - 8, (int)Math.Round(r / 1.25));
			panel.BrushRadius = Math.Max(panel.MinBrushRadius, Math.Min(panel.MaxBrushRadius, r));
			Report(StatusType.Info, "Brush radius " + panel.BrushRadius + ".");
			RefreshPreview();
		}

		#endregion

		#region ================== Preview and display

		private void RefreshPreview()
		{
			if(!mouseinside || preview == null)
			{
				previewvisible = false;
				UpdateOverlay();
				return;
			}

			Vector2D pos;
			if(brushing) pos = RoundToFormat(brushcells.NearestCentre(mousemappos));
			else if(panel.Tool == PlaceThingsTool.Brush) pos = RoundToFormat(MakeBrushCells(SnapOn).NearestCentre(mousemappos));
			else pos = SnapPosition(mousemappos);
			if(pos != previewpos) statusheld = false;
			previewpos = pos;
			preview.Move(pos);
			preview.Rotate(AngleAt(pos));
			// Mid-drag the cell under the cursor usually holds a thing just placed, so the check would only show red
			previewhit = new StuckHit();
			previewrefusal = brushing ? PlacementRefusal.None : ThingPlacementCheck.CheckPlacement(preview, blockmap, rules, out previewhit);
			previewvisible = true;

			if(brushing || statusheld) { UpdateOverlay(); return; }
			string hint = picking ? "Click a thing to place copies of it." : (previewrefusal == PlacementRefusal.None) ? null : "Refused: " + Describe(previewrefusal, previewhit) + (Allowed(previewrefusal) ? " (free placement places it anyway)." : ".");
			if(hint != null) General.Interface.DisplayStatus(StatusType.Info, hint);
			else General.Interface.DisplayReady();
			UpdateOverlay();
		}

		// A message that the preview's hint doesn't replace until the preview moves
		private void Report(StatusType type, string message)
		{
			General.Interface.DisplayStatus(type, message);
			statusheld = true;
		}

		private void UpdateHighlight()
		{
			Thing t = mouseinside ? MapSet.NearestThingSquareRange(General.Map.ThingsFilter.VisibleThings, mousemappos, BuilderPlug.Me.HighlightThingsRange / renderer.Scale) : null;
			if(t == highlighted) return;

			highlighted = t;
			if(highlighted != null) General.Interface.ShowThingInfo(highlighted);
			else General.Interface.HideInfo();
		}

		private void UpdateOverlay()
		{
			if(!renderer.StartOverlay(true)) return;

			float alpha = (General.Settings.FixedThingsScale ? Presentation.THINGS_ALPHA : General.Settings.ActiveThingsAlpha);
			if(highlighted != null && !highlighted.IsDisposed)
				renderer.RenderThing(highlighted, General.Colors.Highlight, alpha);

			if(mouseinside && !picking && panel != null && panel.Tool == PlaceThingsTool.Brush)
			{
				double r = panel.BrushRadius;
				Vector2D prev = mousemappos + new Vector2D(r, 0);
				for(int i = 1; i <= BRUSH_OUTLINE_SEGMENTS; i++)
				{
					double a = Angle2D.PI2 * i / BRUSH_OUTLINE_SEGMENTS;
					Vector2D next = mousemappos + new Vector2D(Math.Cos(a) * r, Math.Sin(a) * r);
					renderer.RenderLine(prev, next, 1f, General.Colors.Highlight, true);
					prev = next;
				}
			}

			if(brushing && brushplaced.Count > 0) renderer.RenderThingSet(brushplaced, alpha);

			if(previewvisible && !picking)
			{
				List<Thing> things = new List<Thing> { preview };
				if(previewrefusal == PlacementRefusal.None)
				{
					renderer.RenderThingSet(things, alpha * 0.5f);
				}
				else
				{
					renderer.RenderThingSet(things, REFUSED_COLOR, alpha * 0.5f, true);
					double s = preview.Size;
					Vector2D p = preview.Position;
					renderer.RenderLine(new Vector2D(p.x - s, p.y - s), new Vector2D(p.x + s, p.y + s), 2f, REFUSED_COLOR, true);
					renderer.RenderLine(new Vector2D(p.x - s, p.y + s), new Vector2D(p.x + s, p.y - s), 2f, REFUSED_COLOR, true);
				}
			}

			renderer.Finish();
			renderer.Present();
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
				float alpha = (General.Settings.FixedThingsScale ? Presentation.THINGS_ALPHA : General.Settings.ActiveThingsAlpha);
				renderer.RenderThingSet(General.Map.ThingsFilter.HiddenThings, General.Settings.HiddenThingsAlpha);
				renderer.RenderThingSet(General.Map.ThingsFilter.VisibleThings, alpha);
				renderer.Finish();
			}

			UpdateOverlay();
		}

		#endregion

		#region ================== Interface

		private void SetupInterface()
		{
			panel = new PlaceThingsOptionsPanel();
			panel.EnableTool(PlaceThingsTool.Line, false);
			panel.EnableTool(PlaceThingsTool.Shape, false);

			int tool = General.Settings.ReadPluginSetting(SETTINGS + "tool", 0);
			if(Enum.IsDefined(typeof(PlaceThingsTool), tool)) panel.Tool = (PlaceThingsTool)tool;
			int angle = General.Settings.ReadPluginSetting(SETTINGS + "anglemode", 0);
			if(Enum.IsDefined(typeof(PlaceThingsAngle), angle)) panel.AngleMode = (PlaceThingsAngle)angle;
			panel.FreePlacement = General.Settings.ReadPluginSetting(SETTINGS + "freeplacement", false);
			panel.BrushRadius = General.Settings.ReadPluginSetting(SETTINGS + "brushradius", 128);
			panel.Spacing = General.Settings.ReadPluginSetting(SETTINGS + "spacing", 0);
			panel.Density = General.Settings.ReadPluginSetting(SETTINGS + "density", 50);

			panel.OnToolChanged += ToolChanged;
			panel.OnValueChanged += ValueChanged;
			panel.OnTypeClicked += TypeClicked;
			panel.OnPickClicked += PickClicked;
			panel.OnBrushBigger += delegate { ResizeBrush(true); };
			panel.OnBrushSmaller += delegate { ResizeBrush(false); };
			panel.Register();
		}

		private void RemoveInterface()
		{
			General.Settings.WritePluginSetting(SETTINGS + "tool", (int)panel.Tool);
			General.Settings.WritePluginSetting(SETTINGS + "anglemode", (int)panel.AngleMode);
			General.Settings.WritePluginSetting(SETTINGS + "freeplacement", panel.FreePlacement);
			General.Settings.WritePluginSetting(SETTINGS + "brushradius", panel.BrushRadius);
			General.Settings.WritePluginSetting(SETTINGS + "spacing", panel.Spacing);
			General.Settings.WritePluginSetting(SETTINGS + "density", panel.Density);
			panel.Unregister();
			panel.Dispose();
			panel = null;
		}

		private void ToolChanged(object sender, EventArgs e)
		{
			EndBrush(false);
			RefreshPreview();
		}

		private void ValueChanged(object sender, EventArgs e)
		{
			if(panel.AngleMode == PlaceThingsAngle.Face2DCursor || panel.AngleMode == PlaceThingsAngle.Away2DCursor)
			{
				if(!General.Map.Cursor2D.IsSet)
					Report(StatusType.Warning, "The 2D cursor isn't set: things get the preview's angle until it is.");
			}
			RefreshPreview();
		}

		private void TypeClicked(object sender, EventArgs e)
		{
			int type = General.Interface.BrowseThingType(General.Interface, template.Type);
			if(type == template.Type) return;

			ApplyTypeDefaults(template, type);
			template.UpdateConfiguration();
			TemplateChanged();
		}

		// With one thing selected, picks it; otherwise the next click on a thing does
		private void PickClicked(object sender, EventArgs e)
		{
			ICollection<Thing> selected = General.Map.Map.GetSelectedThings(true);
			if(selected.Count == 1)
			{
				foreach(Thing t in selected) PickFrom(t);
				return;
			}

			picking = true;
			General.Interface.DisplayStatus(StatusType.Info, "Click a thing to place copies of it.");
		}

		#endregion

		#region ================== Events

		public override void OnHelp()
		{
			General.ShowHelp("e_placethings.html");
		}

		public override void OnEngage()
		{
			base.OnEngage();
			renderer.SetPresentation(Presentation.Things);

			EnsureTemplate();
			preview = General.Map.CreatePreviewThing();
			previewangle = template.AngleDoom;
			nextrandomangle = PlacementAngles.Random(rng, General.Map.Config.DoomThingRotationAngles);
			BuildBlockmap();

			SetupInterface();
			TemplateChanged();
			General.Interface.SetCursor(Cursors.Cross);
		}

		public override void OnDisengage()
		{
			EndBrush(false);
			RemoveInterface();
			if(preview != null) preview.Dispose();
			preview = null;
			if(blockmap != null) blockmap.Dispose();
			blockmap = null;
			highlighted = null;
			General.Interface.HideInfo();
			General.Interface.DisplayReady();
			base.OnDisengage();
		}

		// Esc cancels a brush drag or leaves a pick, else returns to Things mode
		public override void OnCancel()
		{
			if(brushing)
			{
				EndBrush(true);
				return;
			}

			if(picking)
			{
				picking = false;
				RefreshPreview();
				return;
			}

			base.OnCancel();
			General.Editing.ChangeMode(new ThingsMode());
		}

		// An undo mid-drag ends the drag first, so it undoes the drag as a whole. An empty drag is withdrawn
		// instead (nothing has run yet, so the nested undo is safe) and this undo is skipped. A redo can't
		// happen mid-drag: the drag's undo level cleared the redos.
		public override bool OnUndoBegin()
		{
			if(brushing && brushplaced.Count == 0)
			{
				EndBrush(false);
				return false;
			}
			EndBrush(false);
			return base.OnUndoBegin();
		}

		public override bool OnAutoSaveBegin()
		{
			return !brushing && base.OnAutoSaveBegin();
		}

		public override void OnUndoEnd()
		{
			base.OnUndoEnd();
			MapChanged();
		}

		public override void OnRedoEnd()
		{
			base.OnRedoEnd();
			MapChanged();
		}

		public override void OnMapSetChangeEnd()
		{
			base.OnMapSetChangeEnd();
			EnsureTemplate();
			MapChanged();
			TemplateChanged();
		}

		public override void OnReloadResources()
		{
			base.OnReloadResources();
			EnsureTemplate();
			template.UpdateConfiguration();
			MapChanged();
			TemplateChanged();
		}

		private void MapChanged()
		{
			highlighted = null;
			General.Interface.HideInfo();
			BuildBlockmap();
			RefreshPreview();
		}

		public override void OnMouseMove(MouseEventArgs e)
		{
			base.OnMouseMove(e);
			if(panning) return;
			UpdateHighlight();
			// Mono may report a right press during the drag only as button state on the next move
			if(brushing && !rightselects && (e.Button & MouseButtons.Right) != 0) EndBrush(true);
			else if(brushing) BrushStroke(mousemappos);
			else RefreshPreview();
		}

		public override void OnMouseLeave(EventArgs e)
		{
			base.OnMouseLeave(e);
			highlighted = null;
			General.Interface.HideInfo();
			RefreshPreview();
		}

		// Shift toggles grid snapping, so the preview moves with it
		public override void OnKeyDown(KeyEventArgs e)
		{
			base.OnKeyDown(e);
			if(e.KeyCode == Keys.ShiftKey) RefreshPreview();
		}

		public override void OnKeyUp(KeyEventArgs e)
		{
			base.OnKeyUp(e);
			if(e.KeyCode == Keys.ShiftKey) RefreshPreview();
		}

		protected override void OnSelectBegin()
		{
			base.OnSelectBegin();

			if(picking)
			{
				if(highlighted != null) PickFrom(highlighted);
				return;
			}

			if(panel.Tool == PlaceThingsTool.Place) PlaceAtCursor();
			else if(panel.Tool == PlaceThingsTool.Brush) StartBrush();
		}

		// With the left button held the edit action doesn't fire, so a right press cancels the drag here
		public override void OnMouseDown(MouseEventArgs e)
		{
			base.OnMouseDown(e);
			if(brushing && !rightselects && e.Button == MouseButtons.Right) EndBrush(true);
		}

		protected override void OnSelectEnd()
		{
			EndBrush(false);
			base.OnSelectEnd();
		}

		// Right-click cancels a brush drag, else on a thing picks it
		protected override void OnEditBegin()
		{
			base.OnEditBegin();
			if(brushing) EndBrush(true);
			else if(highlighted != null) PickFrom(highlighted);
		}

		#endregion

		#region ================== Actions

		[BeginAction("rotateclockwise")]
		public void RotateCW()
		{
			TurnPreview(-PlacementAngles.RotateStep(General.Map.Config.DoomThingRotationAngles));
		}

		[BeginAction("rotatecounterclockwise")]
		public void RotateCCW()
		{
			TurnPreview(PlacementAngles.RotateStep(General.Map.Config.DoomThingRotationAngles));
		}

		[BeginAction("placethingsbrushbigger")]
		public void BrushBigger()
		{
			ResizeBrush(true);
		}

		[BeginAction("placethingsbrushsmaller")]
		public void BrushSmaller()
		{
			ResizeBrush(false);
		}

		// Turning switches the angle back to the preview's
		private void TurnPreview(int increment)
		{
			previewangle = PlacementAngles.Turn(preview.AngleDoom, increment, General.Map.Config.DoomThingRotationAngles);
			panel.AngleMode = PlaceThingsAngle.Preview;
			RefreshPreview();
		}

		#endregion
	}
}
