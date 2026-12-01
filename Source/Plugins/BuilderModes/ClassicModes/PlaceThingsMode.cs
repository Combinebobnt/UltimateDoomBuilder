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

		#endregion

		#region ================== Variables

		// What gets placed; lives in the preview map set, so it goes with the map
		private static Thing template;

		private PlaceThingsOptionsPanel panel;
		private Thing preview;
		private bool previewvisible;
		private PlacementRefusal previewrefusal;
		private StuckHit previewhit;
		private int previewangle;
		private int nextrandomangle;
		private Thing highlighted;
		private bool picking;
		private BlockMap<BlockEntry> blockmap;
		private StuckRules rules;
		private readonly Random rng = new Random();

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
			if(template != null && !template.IsDisposed && template.Map != null && !template.Map.IsDisposed) return;

			template = General.Map.CreatePreviewThing();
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
			General.Interface.DisplayStatus(StatusType.Action, "Placing copies of thing " + source.Index + " (" + General.Map.Data.GetThingInfo(source.Type).Title + ").");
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
		}

		// Snaps to the grid when snapping is on (Shift inverts it), and always to the map format's accuracy
		private Vector2D SnapPosition(Vector2D pos)
		{
			if(General.Interface.ShiftState ^ General.Interface.SnapToGrid) pos = General.Map.Grid.SnappedToGrid(pos);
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
				case PlacementRefusal.Batch: return "overlapping a thing placed in the same go";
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
			General.Interface.DisplayStatus(StatusType.Action, status + ".");
			General.Interface.RedrawDisplay();
		}

		private void PlaceAtCursor()
		{
			RefreshPreview();
			if(!previewvisible) return;

			if(!Allowed(previewrefusal))
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Can't place here: " + Describe(previewrefusal, previewhit) + ".");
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

		#region ================== Preview and display

		private void RefreshPreview()
		{
			if(!mouseinside || preview == null)
			{
				previewvisible = false;
				UpdateOverlay();
				return;
			}

			Vector2D pos = SnapPosition(mousemappos);
			preview.Move(pos);
			preview.Rotate(AngleAt(pos));
			previewrefusal = ThingPlacementCheck.CheckPlacement(preview, blockmap, rules, out previewhit);
			previewvisible = true;

			string hint = picking ? "Click a thing to place copies of it." : (previewrefusal == PlacementRefusal.None) ? null : "Refused: " + Describe(previewrefusal, previewhit) + (Allowed(previewrefusal) ? " (free placement places it anyway)." : ".");
			if(hint != null) General.Interface.DisplayStatus(StatusType.Info, hint);
			else General.Interface.DisplayReady();
			UpdateOverlay();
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
			panel.EnableTool(PlaceThingsTool.Brush, false);
			panel.EnableTool(PlaceThingsTool.Line, false);
			panel.EnableTool(PlaceThingsTool.Shape, false);

			int tool = General.Settings.ReadPluginSetting(SETTINGS + "tool", 0);
			if(Enum.IsDefined(typeof(PlaceThingsTool), tool)) panel.Tool = (PlaceThingsTool)tool;
			int angle = General.Settings.ReadPluginSetting(SETTINGS + "anglemode", 0);
			if(Enum.IsDefined(typeof(PlaceThingsAngle), angle)) panel.AngleMode = (PlaceThingsAngle)angle;
			panel.FreePlacement = General.Settings.ReadPluginSetting(SETTINGS + "freeplacement", false);

			panel.OnToolChanged += ToolChanged;
			panel.OnValueChanged += ValueChanged;
			panel.OnTypeClicked += TypeClicked;
			panel.OnPickClicked += PickClicked;
			panel.Register();
		}

		private void RemoveInterface()
		{
			General.Settings.WritePluginSetting(SETTINGS + "tool", (int)panel.Tool);
			General.Settings.WritePluginSetting(SETTINGS + "anglemode", (int)panel.AngleMode);
			General.Settings.WritePluginSetting(SETTINGS + "freeplacement", panel.FreePlacement);
			panel.Unregister();
			panel.Dispose();
			panel = null;
		}

		private void ToolChanged(object sender, EventArgs e)
		{
			RefreshPreview();
		}

		private void ValueChanged(object sender, EventArgs e)
		{
			if(panel.AngleMode == PlaceThingsAngle.Face2DCursor || panel.AngleMode == PlaceThingsAngle.Away2DCursor)
			{
				if(!General.Map.Cursor2D.IsSet)
					General.Interface.DisplayStatus(StatusType.Warning, "The 2D cursor isn't set: things get the preview's angle until it is.");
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
			rules = StuckRules.FromMap();
			BuildBlockmap();

			SetupInterface();
			TemplateChanged();
			General.Interface.SetCursor(Cursors.Cross);
		}

		public override void OnDisengage()
		{
			RemoveInterface();
			if(preview != null) preview.Dispose();
			preview = null;
			if(blockmap != null) blockmap.Dispose();
			blockmap = null;
			highlighted = null;
			General.Interface.HideInfo();
			base.OnDisengage();
		}

		// Esc leaves a pick, else returns to Things mode
		public override void OnCancel()
		{
			if(picking)
			{
				picking = false;
				RefreshPreview();
				return;
			}

			base.OnCancel();
			General.Editing.ChangeMode(new ThingsMode());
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
			MapChanged();
		}

		private void MapChanged()
		{
			highlighted = null;
			BuildBlockmap();
			RefreshPreview();
		}

		public override void OnMouseMove(MouseEventArgs e)
		{
			base.OnMouseMove(e);
			if(panning) return;
			UpdateHighlight();
			RefreshPreview();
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
		}

		// Right-click on a thing picks it
		protected override void OnEditBegin()
		{
			base.OnEditBegin();
			if(highlighted != null) PickFrom(highlighted);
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
