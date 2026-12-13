#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Text;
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
		Fill,
	}

	public enum PlaceThingsAngle
	{
		Preview,
		Random,
		Face2DCursor,
		Away2DCursor,
		FaceCentre,
		FaceOutward,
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
		private const int MAX_SHAPE_THINGS = 2048;
		private const int MAX_FILL_THINGS = 4096;
		private const int MAX_REFUSED_CROSSES = 256;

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
		private bool pickingmix;

		// The mix's extra types, and one scratch thing per placed type: the template first, then each mix
		// type with the template's properties and that type's default arguments
		private List<int> mix = new List<int>();
		private List<int> unknownmix = new List<int>(); // Saved types this game configuration doesn't know, kept in the setting
		private readonly List<Thing> typetemplates = new List<Thing>();
		private double maxsize;
		private int placeindex;
		private int nexttype;
		private int previewtype = -1;
		private List<Thing> lastbatch = new List<Thing>(); // Selected by placing, so not a choice for Pick from map
		private Vector2D previewpos;
		private bool statusheld;
		private BlockMap<BlockEntry> blockmap;
		private int blockmapversion;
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

		// The Line or Shape drag in progress, with the options read at its start
		private bool shaping;
		private PlaceThingsTool shapetool;
		private PlacementShape shapekind;
		private bool shapefilled;
		private PlaceThingsAngle shapeangle;
		private double shapespacing;
		private Vector2D shapestart;
		private Vector2D shapeend;
		private readonly List<Thing> shapepool = new List<Thing>();
		private readonly List<int> shapepooltypes = new List<int>();
		private readonly List<int> shapetypes = new List<int>();
		private readonly List<PlacementRefusal> shaperefusals = new List<PlacementRefusal>();
		private readonly List<int> shaperandoms = new List<int>();
		private int shapecount;
		private bool shapecapped;
		private string shapestatus;
		private string shapekey;
		private PlacementBatch brushbatch;

		// The Fill preview, in the Line and Shape pool: its area, things and the options it was laid out with
		private List<Sector> fillarea = new List<Sector>();
		private HashSet<Sector> fillset = new HashSet<Sector>();
		private FlatVertex[] fillgeometry;
		private string fillareakey;
		private int fillcount;
		private bool fillcapped;
		private string fillstatus;
		private string fillkey;
		private bool fillhold; // After a fill, no new preview over it until something changes
		private string fillholdkey;
		private string filllayoutkey;
		private bool filloutsidewarned;
		private int typesversion;
		private List<int> fillundosectors; // The selected area of the last fill, selected again when it is undone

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
			// A drag holds copies of the old types, so it ends first
			EndBrush(false);
			EndShape(true);
			RebuildTypes();
			for(int i = 0; i < shapepooltypes.Count; i++) shapepooltypes[i] = -1;
			fillkey = null;
			typesversion++;
			panel.TypeText = TypeTitle(template.Type);
			RefreshPreview();
		}

		private static string TypeTitle(int type)
		{
			return General.Map.Data.GetThingInfo(type).Title + " (" + type + ")";
		}

		private void RebuildTypes()
		{
			foreach(Thing t in typetemplates) if(t != template && !t.IsDisposed) t.Dispose();
			typetemplates.Clear();
			typetemplates.Add(template);

			// A mix type the template has since become is placed once, as the template
			List<string> titles = new List<string>();
			foreach(int type in mix)
			{
				if(type == template.Type)
				{
					titles.Add(TypeTitle(type) + ", as the template");
					continue;
				}

				Thing t = General.Map.CreatePreviewThing();
				template.CopyPropertiesTo(t);
				ApplyTypeDefaults(t, type);
				t.UpdateConfiguration();
				typetemplates.Add(t);
				titles.Add(TypeTitle(type));
			}

			maxsize = 0;
			foreach(Thing t in typetemplates) maxsize = Math.Max(maxsize, t.Size);
			placeindex %= typetemplates.Count;
			nexttype = RandomType();
			previewtype = -1;
			string unknown = (unknownmix.Count > 0) ? "Kept for other configurations: " + PlacementMix.Format(unknownmix).Replace(" ", ", ") : null;
			panel.SetMix(TypeTitle(template.Type), titles, unknown);
		}

		// The scratch thing to copy for a pick, falling back to the template if the mix shrank since
		private Thing TypeTemplate(int index)
		{
			return typetemplates[(index < typetemplates.Count) ? index : 0];
		}

		private int RandomType()
		{
			return rng.Next(typetemplates.Count);
		}

		private void SetPreviewType(int index)
		{
			if(index == previewtype) return;
			TypeTemplate(index).CopyPropertiesTo(preview);
			preview.UpdateConfiguration();
			previewtype = index;
		}

		// Loads the saved mix, dropping types this game configuration doesn't know
		private void LoadMix()
		{
			mix = PlacementMix.Parse(General.Settings.ReadPluginSetting(SETTINGS + "mix", ""));
			unknownmix = PlacementMix.DropUnknown(mix, type => General.Map.Data.GetThingInfoEx(type) != null);
		}

		private void MixChanged(string message)
		{
			List<int> saved = new List<int>(mix);
			foreach(int type in unknownmix) if(!saved.Contains(type)) saved.Add(type);
			General.Settings.WritePluginSetting(SETTINGS + "mix", PlacementMix.Format(saved));
			TemplateChanged();
			Report(StatusType.Action, message);
		}

		// Adds each new type to the mix; the template's type is placed already
		private void AddToMix(IEnumerable<int> types)
		{
			picking = pickingmix = false;
			List<string> added = new List<string>();
			bool full = false;
			foreach(int type in types)
			{
				if(type == template.Type || mix.Contains(type)) continue;
				if(mix.Count >= PlacementMix.MAX_TYPES) { full = true; break; }
				mix.Add(type);
				added.Add(TypeTitle(type));
			}

			string message = (added.Count > 0) ? "Mix: added " + string.Join(", ", added.ToArray()) : "Mix: nothing new to add";
			if(full) message += "; the mix holds at most " + PlacementMix.MAX_TYPES + " types";
			MixChanged(message + ".");
		}

		private void MixAddClicked(object sender, EventArgs e)
		{
			int type = General.Interface.BrowseThingType(General.Interface, template.Type);
			if(type == template.Type) return;
			General.Map.ThingTypeHistory.Record(type);
			if(mix.Contains(type))
			{
				Report(StatusType.Warning, "Mix: " + TypeTitle(type) + " is in it already.");
				return;
			}

			AddToMix(new[] { type });
		}

		// Adds the selected things' types when that adds any (placing selects what was placed, which adds
		// nothing new); otherwise the next click on a thing does
		private void MixAddFromMapClicked(object sender, EventArgs e)
		{
			List<int> types = new List<int>();
			foreach(Thing t in General.Map.Map.GetSelectedThings(true))
				if(t.Type != template.Type && !mix.Contains(t.Type) && !types.Contains(t.Type)) types.Add(t.Type);
			if(types.Count > 0)
			{
				AddToMix(types);
				return;
			}

			picking = pickingmix = true;
			General.Interface.DisplayStatus(StatusType.Info, "Click a thing to add its type to the mix.");
		}

		private void MixRemoveClicked(int index)
		{
			if(index < 0 || index >= mix.Count) return;
			string title = TypeTitle(mix[index]);
			mix.RemoveAt(index);
			MixChanged("Mix: removed " + title + ".");
		}

		private void MixClearClicked(object sender, EventArgs e)
		{
			mix.Clear();
			unknownmix.Clear();
			MixChanged("Mix cleared: only the template's type is placed.");
		}

		private void PickFrom(Thing source)
		{
			picking = pickingmix = false;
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
			blockmapversion++;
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

		// The angle a thing at pos gets. Face centre turns it toward centre, and with no centre (or at it)
		// it keeps the preview's angle, as the 2D cursor modes do while the cursor isn't set.
		private int AngleFor(PlaceThingsAngle mode, Vector2D pos, Vector2D? centre, int random)
		{
			bool doomangles = General.Map.Config.DoomThingRotationAngles;
			switch(mode)
			{
				case PlaceThingsAngle.Random: return random;
				case PlaceThingsAngle.Face2DCursor:
				case PlaceThingsAngle.Away2DCursor:
					if(!General.Map.Cursor2D.IsSet) return previewangle;
					return PlacementAngles.Facing(pos, General.Map.Cursor2D.Position, mode == PlaceThingsAngle.Away2DCursor, doomangles);
				case PlaceThingsAngle.FaceCentre:
				case PlaceThingsAngle.FaceOutward:
					if(!centre.HasValue || Vector2D.DistanceSq(pos, centre.Value) < 1e-6) return previewangle;
					return PlacementAngles.Facing(pos, centre.Value, mode == PlaceThingsAngle.FaceOutward, doomangles);
				default: return previewangle;
			}
		}

		private int AngleAt(Vector2D pos)
		{
			return AngleFor(panel.AngleMode, pos, null, nextrandomangle);
		}

		// As AngleAt, but each thing of a batch gets its own random angle
		private int BatchAngle(Vector2D pos, Vector2D centre)
		{
			return AngleFor(panel.AngleMode, pos, centre, PlacementAngles.Random(rng, General.Map.Config.DoomThingRotationAngles));
		}

		// Spacing: the typed one (at least the floor), or Auto, the largest placed type's diameter
		private double ToolSpacing()
		{
			return (panel.Spacing > 0) ? Math.Max(BrushCells.MIN_SPACING, panel.Spacing) : BrushCells.AutoSpacing(maxsize * 2);
		}

		// Whether a refused spot may be placed anyway; a drag never overlaps itself, even with free placement
		private bool Allowed(PlacementRefusal refusal)
		{
			return refusal == PlacementRefusal.None || (panel.FreePlacement && refusal != PlacementRefusal.OutsideBoundary && refusal != PlacementRefusal.Batch);
		}

		private static string Describe(PlacementRefusal refusal, StuckHit hit)
		{
			switch(refusal)
			{
				case PlacementRefusal.OutsideBoundary: return "outside the map boundary";
				case PlacementRefusal.Void: return "outside every sector";
				case PlacementRefusal.Line: return "stuck in linedef " + hit.Line.Index;
				case PlacementRefusal.Thing: return "stuck in thing " + hit.Other.Index;
				case PlacementRefusal.Batch: return "stuck in another thing of this drag";
				default: return "free";
			}
		}

		private Thing CreateFromTemplate(Vector2D pos, int angle, int typeindex)
		{
			Thing t = General.Map.Map.CreateThing();
			if(t == null) return null;

			TypeTemplate(typeindex).CopyPropertiesTo(t);
			t.Move(pos);
			t.Rotate(angle);
			t.UpdateConfiguration();
			t.SnapToAccuracy();
			blockmap.AddThing(t);
			return t;
		}

		// After a batch: one filter update, the placed things become the selection, and the status line counts
		private void FinishBatch(List<Thing> placed, int refused, string extra = null)
		{
			fillundosectors = null;
			lastbatch = placed;
			General.Map.ThingsFilter.Update();
			General.Map.Map.ClearSelectedThings();
			int hidden = 0;
			foreach(Thing t in placed)
			{
				t.Selected = true;
				if(!General.Map.ThingsFilter.IsThingVisible(t)) hidden++;
			}
			General.Map.IsChanged = true;
			UpdateSelectionInfo();

			string status = "Placed " + placed.Count + (placed.Count == 1 ? " thing" : " things");
			if(refused > 0) status += ", refused " + refused;
			if(extra != null) status += extra;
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
			Thing t = CreateFromTemplate(preview.Position, preview.AngleDoom, placeindex);
			if(t == null)
			{
				General.Map.UndoRedo.WithdrawUndo();
				return;
			}

			// Each click takes the next type of the mix
			placeindex = (placeindex + 1) % typetemplates.Count;
			nextrandomangle = PlacementAngles.Random(rng, General.Map.Config.DoomThingRotationAngles);
			FinishBatch(new List<Thing> { t }, 0);
			RefreshPreview();
		}

		#endregion

		#region ================== Brush

		// The brush's cells for the current options; snapped cells sit on grid points, free ones are jittered
		private BrushCells MakeBrushCells(bool snap)
		{
			double jitter;
			double spacing = LatticeSpacing(snap, out jitter);
			return new BrushCells(spacing, GridOrigin, General.Map.Grid.GridRotate, panel.Density / 100.0, jitter, rng);
		}

		// The brush and fill lattice's spacing, and how far a thing may move off its cell centre
		private double LatticeSpacing(bool snap, out double jitter)
		{
			double spacing = ToolSpacing();
			jitter = 0;
			if(snap) spacing = BrushCells.GridSpacing(spacing, General.Map.Grid.GridSizeF);
			else jitter = BrushCells.Jitter(spacing, maxsize * 2);
			return spacing;
		}

		private static Vector2D GridOrigin { get { return new Vector2D(General.Map.Grid.GridOriginX, General.Map.Grid.GridOriginY); } }

		private void StartBrush()
		{
			if(!mouseinside) return;

			General.Map.UndoRedo.CreateUndo("Brush things");
			brushcells = MakeBrushCells(SnapOn);
			brushplaced = new List<Thing>();
			brushbatch = new PlacementBatch(maxsize);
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

				// Each cell gets a random type of the mix, the one the hover preview showed first
				Vector2D pos = RoundToFormat(p);
				int angle = BatchAngle(pos, to);
				int typeindex = nexttype;
				nexttype = RandomType();
				SetPreviewType(typeindex);
				preview.Move(pos);
				preview.Rotate(angle);
				StuckHit hit;
				PlacementRefusal refusal = (brushbatch.FindOverlap(preview, rules) != null) ? PlacementRefusal.Batch : ThingPlacementCheck.CheckPlacement(preview, blockmap, rules, out hit);
				if(!Allowed(refusal))
				{
					brushrefused++;
					continue;
				}

				Thing t = CreateFromTemplate(pos, angle, typeindex);
				if(t == null) break;
				brushplaced.Add(t);
				brushbatch.Add(t);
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
			brushbatch = null;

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

		#region ================== Line and Shape

		private void StartShape()
		{
			if(!mouseinside) return;

			shapetool = panel.Tool;
			shapekind = panel.Shape;
			shapefilled = panel.Filled;
			shapeangle = panel.AngleMode;
			shapespacing = ToolSpacing();
			shaperandoms.Clear();
			shapetypes.Clear();
			// The template or mix may have changed since the last drag, so every pooled thing is copied again
			for(int i = 0; i < shapepooltypes.Count; i++) shapepooltypes[i] = -1;

			shapestart = ShapeEnd(mousemappos);
			shapekey = null;
			rightselects = (General.Interface.MouseButtons & MouseButtons.Right) != 0;
			shaping = true;
			UpdateShape();
		}

		// Ends snap to the grid only, never to nearby geometry, where they would be refused
		private Vector2D ShapeEnd(Vector2D pos)
		{
			bool constrain = General.Interface.ShiftState && General.Interface.AltState;
			if(constrain || SnapOn) pos = General.Map.Grid.SnappedToGrid(pos);
			return RoundToFormat(pos);
		}

		// The drag's index-th thing, as a copy of the type it was given
		private Thing PoolThing(int index, int typeindex)
		{
			while(shapepool.Count <= index)
			{
				shapepool.Add(null);
				shapepooltypes.Add(-1);
			}

			Thing t = shapepool[index];
			if(t == null || t.IsDisposed)
			{
				t = General.Map.CreatePreviewThing();
				shapepool[index] = t;
				shapepooltypes[index] = -1;
			}

			if(shapepooltypes[index] != typeindex)
			{
				TypeTemplate(typeindex).CopyPropertiesTo(t);
				t.UpdateConfiguration();
				shapepooltypes[index] = typeindex;
			}
			return t;
		}

		// Lays the drag's things out from its start to the cursor and checks every one
		private void UpdateShape()
		{
			Vector2D end = ShapeEnd(mousemappos);
			if(General.Interface.ShiftState && General.Interface.AltState)
			{
				end = (shapetool == PlaceThingsTool.Line) ? PlacementShapes.ConstrainLine(shapestart, end) : PlacementShapes.ConstrainShape(shapekind, shapestart, end);
				end = RoundToFormat(end);
			}
			shapeend = end;

			// Most mouse moves leave the snapped end where it was; then nothing needs laying out or checking again
			string cursor = General.Map.Cursor2D.IsSet ? General.Map.Cursor2D.Position.ToString() : "-";
			string key = end.x + "," + end.y + "|" + panel.FreePlacement + "|" + shapeangle + "|" + previewangle + "|" + cursor + "|" + blockmapversion;
			if(key == shapekey)
			{
				General.Interface.DisplayStatus(shapecapped ? StatusType.Warning : StatusType.Info, shapestatus);
				return;
			}
			shapekey = key;

			double gap = maxsize * 2;
			List<Vector2D> positions = (shapetool == PlaceThingsTool.Line)
				? PlacementShapes.Line(shapestart, end, shapespacing, gap, MAX_SHAPE_THINGS)
				: PlacementShapes.Shape(shapekind, shapestart, end, shapefilled, shapespacing, gap, MAX_SHAPE_THINGS);
			shapecapped = positions.Count > MAX_SHAPE_THINGS;
			shapecount = Math.Min(positions.Count, MAX_SHAPE_THINGS);

			Vector2D centre = (shapestart + end) / 2;
			Vector2D normal = PlacementShapes.LeftNormal(shapestart, end);
			bool doomangles = General.Map.Config.DoomThingRotationAngles;
			PlacementBatch batch = new PlacementBatch(maxsize);
			shaperefusals.Clear();
			for(int i = 0; i < shapecount; i++)
			{
				Vector2D pos = RoundToFormat(positions[i]);
				while(shaperandoms.Count <= i) shaperandoms.Add(PlacementAngles.Random(rng, doomangles));
				// Each spot keeps its type while the drag reshapes; the first is the one the hover preview showed
				while(shapetypes.Count <= i) shapetypes.Add((shapetypes.Count == 0) ? nexttype : RandomType());

				// A line's things face along its left normal; a shape's toward the box centre
				Vector2D facing = (shapetool == PlaceThingsTool.Line) ? pos + normal : centre;
				Thing t = PoolThing(i, shapetypes[i]);
				t.Move(pos);
				t.Rotate(AngleFor(shapeangle, pos, facing, shaperandoms[i]));

				StuckHit hit;
				PlacementRefusal refusal = ThingPlacementCheck.CheckPlacement(t, blockmap, rules, out hit);
				if(refusal == PlacementRefusal.None && batch.FindOverlap(t, rules) != null) refusal = PlacementRefusal.Batch;
				if(Allowed(refusal)) batch.Add(t);
				shaperefusals.Add(refusal);
			}

			int refused = 0;
			foreach(PlacementRefusal r in shaperefusals) if(!Allowed(r)) refused++;
			string what = (shapetool == PlaceThingsTool.Line) ? "Line" : "Shape";
			string status = what + ": " + (shapecount - refused) + " to place, " + refused + " refused";
			if(shapecapped) status = what + ": over " + MAX_SHAPE_THINGS + " things, so releasing places nothing (shrink it or raise the spacing)";
			shapestatus = status + ".";
			General.Interface.DisplayStatus(shapecapped ? StatusType.Warning : StatusType.Info, shapestatus);
		}

		// Ends the drag, placing its things as one undo step unless cancelled
		private void EndShape(bool cancel)
		{
			if(!shaping) return;
			if(!cancel) UpdateShape();
			shaping = false;
			// The hover preview didn't follow the drag; catch it up so the result below isn't replaced at once
			previewpos = SnapPosition(mousemappos);
			string what = (shapetool == PlaceThingsTool.Line) ? "Line" : "Shape";

			if(cancel)
			{
				Report(StatusType.Action, what + " cancelled.");
			}
			else if(shapecapped)
			{
				Report(StatusType.Warning, what + " placed nothing: it has over " + MAX_SHAPE_THINGS + " things.");
			}
			else
			{
				int refused = 0;
				for(int i = 0; i < shapecount; i++) if(!Allowed(shaperefusals[i])) refused++;

				if(refused == shapecount)
				{
					Report(StatusType.Warning, what + " placed nothing: refused " + refused + ".");
				}
				else
				{
					General.Map.UndoRedo.CreateUndo((shapetool == PlaceThingsTool.Line) ? "Place line of things" : "Place shape of things");
					List<Thing> placed = new List<Thing>();
					for(int i = 0; i < shapecount; i++)
					{
						if(!Allowed(shaperefusals[i])) continue;
						Thing t = CreateFromTemplate(shapepool[i].Position, shapepool[i].AngleDoom, shapetypes[i]);
						if(t == null) break;
						placed.Add(t);
					}

					if(placed.Count == 0) General.Map.UndoRedo.WithdrawUndo();
					else FinishBatch(placed, refused);
				}
			}

			shapecount = 0;
			shaperefusals.Clear();
			nexttype = RandomType();
			General.Interface.RedrawDisplay();
			RefreshPreview();
		}

		private void RenderShapeGuide()
		{
			if(shapetool == PlaceThingsTool.Line)
			{
				renderer.RenderLine(shapestart, shapeend, 1f, General.Colors.Highlight, true);
				return;
			}

			Vector2D d = shapeend - shapestart;
			if(Math.Abs(d.x) < 1e-6 || Math.Abs(d.y) < 1e-6)
			{
				renderer.RenderLine(shapestart, shapeend, 1f, General.Colors.Highlight, true);
				return;
			}

			List<Vector2D> guide = PlacementShapes.Guide(shapekind, shapestart, shapeend, BRUSH_OUTLINE_SEGMENTS);
			for(int i = 1; i < guide.Count; i++) renderer.RenderLine(guide[i - 1], guide[i], 1f, General.Colors.Highlight, true);
		}

		#endregion

		#region ================== Fill

		// The selected sectors, else the one under the cursor
		private List<Sector> FillArea()
		{
			List<Sector> area = new List<Sector>(General.Map.Map.GetSelectedSectors(true));
			if(area.Count > 0 || !mouseinside || blockmap == null) return area;

			BlockEntry be = blockmap.GetBlockAt(mousemappos);
			if(be != null)
				foreach(Sector s in be.Sectors)
					if(s.Intersect(mousemappos)) { area.Add(s); break; }
			return area;
		}

		private static string AreaKey(List<Sector> area)
		{
			StringBuilder sb = new StringBuilder();
			foreach(Sector s in area) sb.Append(s.Index).Append(',');
			return sb.ToString();
		}

		private bool InFillArea(Vector2D p)
		{
			BlockEntry be = blockmap.GetBlockAt(p);
			if(be == null) return false;
			foreach(Sector s in be.Sectors)
				if(fillset.Contains(s) && s.Intersect(p)) return true;
			return false;
		}

		private void SetFillArea(List<Sector> area, string key)
		{
			if(key == fillareakey) return;
			fillareakey = key;
			fillarea = area;
			fillset = new HashSet<Sector>(area);
			int count = 0;
			foreach(Sector s in area) count += s.FlatVertices.Length;
			fillgeometry = new FlatVertex[count];
			count = 0;
			foreach(Sector s in area)
			{
				s.FlatVertices.CopyTo(fillgeometry, count);
				count += s.FlatVertices.Length;
			}
		}

		private void ShowFillStatus()
		{
			if(!statusheld) General.Interface.DisplayStatus(fillcapped ? StatusType.Warning : StatusType.Info, fillstatus);
		}

		// Lays the fill out over its area and checks every thing, unless nothing it depends on changed
		private void UpdateFill()
		{
			List<Sector> area = FillArea();
			string areakey = AreaKey(area);
			SetFillArea(area, areakey);

			bool snap = SnapOn;
			double jitter;
			double spacing = LatticeSpacing(snap, out jitter);
			string cursor = General.Map.Cursor2D.IsSet ? General.Map.Cursor2D.Position.ToString() : "-";
			filllayoutkey = areakey + "|" + spacing + "|" + jitter + "|" + panel.Density + "|" + panel.FillMargin + "|" +
				GridOrigin + "|" + General.Map.Grid.GridRotate + "|" + panel.AngleMode + "|" + previewangle + "|" + cursor + "|" +
				panel.FreePlacement + "|" + typesversion;

			// Right after a fill a new layout would only show red over the things just placed
			if(fillhold && filllayoutkey == fillholdkey)
			{
				fillcount = 0;
				return;
			}
			fillhold = false;

			string key = filllayoutkey + "|" + panel.Seed + "|" + blockmapversion;
			if(key == fillkey)
			{
				// A "click inside" warning gives way once the cursor is back inside
				if(filloutsidewarned && InFillArea(mousemappos))
				{
					filloutsidewarned = false;
					statusheld = false;
				}
				ShowFillStatus();
				return;
			}
			fillkey = key;
			statusheld = false;
			fillcount = 0;
			fillcapped = false;
			shaperefusals.Clear();

			if(area.Count == 0)
			{
				fillstatus = "Fill: select sectors, or point at one.";
				ShowFillStatus();
				return;
			}

			System.Drawing.RectangleF bounds = area[0].BBox;
			foreach(Sector s in area) bounds = System.Drawing.RectangleF.Union(bounds, s.BBox);
			Vector2D centre = new Vector2D(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);

			// The outline: lines with the area on one side only
			List<Line2D> outline = new List<Line2D>();
			if(panel.FillMargin > 0)
			{
				foreach(Sector s in area)
					foreach(Sidedef sd in s.Sidedefs)
						if(sd.Other == null || !fillset.Contains(sd.Other.Sector)) outline.Add(sd.Line.Line);
			}

			bool toomany;
			List<FillCell> cells = PlacementFill.Layout(bounds, InFillArea, outline, spacing, GridOrigin, General.Map.Grid.GridRotate,
				panel.Density / 100.0, jitter, panel.FillMargin, panel.Seed, MAX_FILL_THINGS, out toomany);
			if(toomany || cells.Count > MAX_FILL_THINGS)
			{
				fillcapped = true;
				fillstatus = toomany
					? "Fill: the selection spans too large an area at this spacing, so clicking places nothing (raise the spacing or select sectors closer together)."
					: "Fill: over " + MAX_FILL_THINGS + " things, so clicking places nothing (raise the spacing, lower the density or select less).";
				ShowFillStatus();
				return;
			}

			bool doomangles = General.Map.Config.DoomThingRotationAngles;
			PlacementBatch batch = new PlacementBatch(maxsize);
			int refused = 0;
			for(int i = 0; i < cells.Count; i++)
			{
				Vector2D pos = RoundToFormat(cells[i].Position);
				Thing t = PoolThing(i, PlacementFill.TypeIndex(cells[i].TypeRoll, typetemplates.Count));
				t.Move(pos);
				t.Rotate(AngleFor(panel.AngleMode, pos, centre, PlacementAngles.Random(new Random(cells[i].AngleSeed), doomangles)));

				StuckHit hit;
				PlacementRefusal refusal = ThingPlacementCheck.CheckPlacement(t, blockmap, rules, out hit);
				if(refusal == PlacementRefusal.None && batch.FindOverlap(t, rules) != null) refusal = PlacementRefusal.Batch;
				if(Allowed(refusal)) batch.Add(t);
				else refused++;
				shaperefusals.Add(refusal);
			}
			fillcount = cells.Count;
			fillstatus = "Fill: " + (fillcount - refused) + " to place, " + refused + " refused, seed " + panel.Seed + ".";
			ShowFillStatus();
		}

		// Places the previewed fill as one undo step, then rolls a new seed
		private void CommitFill()
		{
			statusheld = false;
			filloutsidewarned = false;
			UpdateFill();

			// Never places a layout the user hasn't seen
			if(fillhold) { Report(StatusType.Info, "Fill: change an option, Reroll or Undo to preview the next fill."); return; }
			if(fillarea.Count == 0) { Report(StatusType.Warning, "Fill: select sectors, or point at one."); return; }
			if(fillcapped) { Report(StatusType.Warning, fillstatus); return; }
			if(!InFillArea(mousemappos))
			{
				Report(StatusType.Warning, "Fill: click inside the fill area to fill it.");
				filloutsidewarned = true;
				return;
			}

			int refused = 0;
			for(int i = 0; i < fillcount; i++) if(!Allowed(shaperefusals[i])) refused++;
			if(refused == fillcount)
			{
				Report(StatusType.Warning, "Fill placed nothing" + (refused > 0 ? ": refused " + refused + "." : ": no cell fell inside the area."));
				return;
			}

			General.Map.UndoRedo.CreateUndo("Fill sectors with things");
			List<Thing> placed = new List<Thing>();
			for(int i = 0; i < fillcount; i++)
			{
				if(!Allowed(shaperefusals[i])) continue;
				Thing t = CreateFromTemplate(shapepool[i].Position, shapepool[i].AngleDoom, shapepooltypes[i]);
				if(t == null) break;
				placed.Add(t);
			}

			int seed = panel.Seed;
			NewSeed();
			List<int> selected = new List<int>();
			foreach(Sector s in General.Map.Map.GetSelectedSectors(true)) selected.Add(s.Index);
			fillcount = 0;
			fillkey = null;
			fillhold = true;
			fillholdkey = filllayoutkey;
			if(placed.Count == 0) General.Map.UndoRedo.WithdrawUndo();
			else FinishBatch(placed, refused, ", seed " + seed);
			fillundosectors = (placed.Count > 0 && selected.Count > 0) ? selected : null;
			General.Interface.RedrawDisplay();
		}

		private void NewSeed()
		{
			panel.Seed = rng.Next(int.MaxValue);
		}

		private void Reroll()
		{
			NewSeed();
			fillhold = false;
			statusheld = false;
			RefreshPreview();
		}

		#endregion

		#region ================== Drags

		private bool Dragging { get { return brushing || shaping; } }

		private void CancelDrag()
		{
			EndBrush(true);
			EndShape(true);
		}

		#endregion

		#region ================== Preview and display

		private void RefreshPreview()
		{
			// A Line or Shape drag, and Fill, show all their things instead of the one under the cursor
			if(shaping)
			{
				UpdateShape();
				previewvisible = false;
				UpdateOverlay();
				return;
			}

			if(panel != null && panel.Tool == PlaceThingsTool.Fill && !picking)
			{
				UpdateFill();
				previewvisible = false;
				UpdateOverlay();
				return;
			}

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
			// The preview shows the type the next thing gets: Place takes the mix in turn, the drags at random
			SetPreviewType((panel.Tool == PlaceThingsTool.Place) ? placeindex : nexttype);
			preview.Move(pos);
			preview.Rotate(AngleAt(pos));
			// Mid-drag the cell under the cursor usually holds a thing just placed, so the check would only show red
			previewhit = new StuckHit();
			previewrefusal = brushing ? PlacementRefusal.None : ThingPlacementCheck.CheckPlacement(preview, blockmap, rules, out previewhit);
			previewvisible = true;

			if(brushing || statusheld) { UpdateOverlay(); return; }
			string hint = picking ? (pickingmix ? "Click a thing to add its type to the mix." : "Click a thing to place copies of it.")  : (previewrefusal == PlacementRefusal.None) ? null : "Refused: " + Describe(previewrefusal, previewhit) + (Allowed(previewrefusal) ? " (free placement places it anyway)." : ".");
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
			if(FillActive && fillgeometry != null && fillgeometry.Length > 0)
				renderer.RenderHighlight(fillgeometry, General.Colors.Selection.WithAlpha(64).ToInt());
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

			if(shaping)
			{
				RenderShapeGuide();
				RenderPool(shapecount, alpha);
			}

			if(FillActive) RenderPool(fillcount, alpha);

			if(previewvisible && !picking)
			{
				List<Thing> things = new List<Thing> { preview };
				if(previewrefusal == PlacementRefusal.None) renderer.RenderThingSet(things, alpha * 0.5f);
				else RenderRefused(things, alpha);
			}

			renderer.Finish();
			renderer.Present();
		}

		private bool FillActive { get { return panel != null && panel.Tool == PlaceThingsTool.Fill && !picking; } }

		// The pool's first count things, as ghosts, the refused ones red
		private void RenderPool(int count, float alpha)
		{
			List<Thing> accepted = new List<Thing>();
			List<Thing> refused = new List<Thing>();
			for(int i = 0; i < count; i++)
			{
				if(shaperefusals[i] == PlacementRefusal.None) accepted.Add(shapepool[i]);
				else refused.Add(shapepool[i]);
			}
			if(accepted.Count > 0) renderer.RenderThingSet(accepted, alpha * 0.5f);
			if(refused.Count > 0) RenderRefused(refused, alpha);
		}

		// Refused things draw their box and circle in red, with a red cross over the sprite (which draws white).
		// Each cross is two draw calls, so only the first few hundred get one.
		private void RenderRefused(List<Thing> things, float alpha)
		{
			renderer.RenderThingSet(things, REFUSED_COLOR, alpha * 0.5f, true);
			for(int i = 0; i < things.Count && i < MAX_REFUSED_CROSSES; i++)
			{
				Thing t = things[i];
				double s = t.Size;
				Vector2D p = t.Position;
				renderer.RenderLine(new Vector2D(p.x - s, p.y - s), new Vector2D(p.x + s, p.y + s), 2f, REFUSED_COLOR, true);
				renderer.RenderLine(new Vector2D(p.x - s, p.y + s), new Vector2D(p.x + s, p.y - s), 2f, REFUSED_COLOR, true);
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

			int tool = General.Settings.ReadPluginSetting(SETTINGS + "tool", 0);
			if(Enum.IsDefined(typeof(PlaceThingsTool), tool)) panel.Tool = (PlaceThingsTool)tool;
			int angle = General.Settings.ReadPluginSetting(SETTINGS + "anglemode", 0);
			if(Enum.IsDefined(typeof(PlaceThingsAngle), angle)) panel.AngleMode = (PlaceThingsAngle)angle;
			panel.FreePlacement = General.Settings.ReadPluginSetting(SETTINGS + "freeplacement", false);
			panel.BrushRadius = General.Settings.ReadPluginSetting(SETTINGS + "brushradius", 128);
			panel.Spacing = General.Settings.ReadPluginSetting(SETTINGS + "spacing", 0);
			panel.Density = General.Settings.ReadPluginSetting(SETTINGS + "density", 50);
			int shape = General.Settings.ReadPluginSetting(SETTINGS + "shape", 0);
			if(Enum.IsDefined(typeof(PlacementShape), shape)) panel.Shape = (PlacementShape)shape;
			panel.Filled = General.Settings.ReadPluginSetting(SETTINGS + "filled", false);
			panel.FillMargin = General.Settings.ReadPluginSetting(SETTINGS + "fillmargin", 0);
			int seed = General.Settings.ReadPluginSetting(SETTINGS + "fillseed", -1);
			if(seed >= 0) panel.Seed = seed;
			else NewSeed();

			panel.OnToolChanged += ToolChanged;
			panel.OnValueChanged += ValueChanged;
			panel.OnTypeClicked += TypeClicked;
			panel.OnPickClicked += PickClicked;
			panel.OnBrushBigger += delegate { ResizeBrush(true); };
			panel.OnBrushSmaller += delegate { ResizeBrush(false); };
			panel.OnMixAdd += MixAddClicked;
			panel.OnMixAddFromMap += MixAddFromMapClicked;
			panel.OnMixRemove += MixRemoveClicked;
			panel.OnMixClear += MixClearClicked;
			panel.OnReroll += delegate { Reroll(); };
			panel.Register();
			LoadMix();
		}

		private void RemoveInterface()
		{
			General.Settings.WritePluginSetting(SETTINGS + "tool", (int)panel.Tool);
			General.Settings.WritePluginSetting(SETTINGS + "anglemode", (int)panel.AngleMode);
			General.Settings.WritePluginSetting(SETTINGS + "freeplacement", panel.FreePlacement);
			General.Settings.WritePluginSetting(SETTINGS + "brushradius", panel.BrushRadius);
			General.Settings.WritePluginSetting(SETTINGS + "spacing", panel.Spacing);
			General.Settings.WritePluginSetting(SETTINGS + "density", panel.Density);
			General.Settings.WritePluginSetting(SETTINGS + "shape", (int)panel.Shape);
			General.Settings.WritePluginSetting(SETTINGS + "filled", panel.Filled);
			General.Settings.WritePluginSetting(SETTINGS + "fillmargin", panel.FillMargin);
			General.Settings.WritePluginSetting(SETTINGS + "fillseed", panel.Seed);
			panel.Unregister();
			panel.Dispose();
			panel = null;
		}

		private void ToolChanged(object sender, EventArgs e)
		{
			EndBrush(false);
			EndShape(true);
			fillhold = false;
			fillkey = null;
			RefreshPreview();
		}

		private void ValueChanged(object sender, EventArgs e)
		{
			fillhold = false;
			RefreshPreview();
			if(panel.AngleMode == PlaceThingsAngle.Face2DCursor || panel.AngleMode == PlaceThingsAngle.Away2DCursor)
			{
				if(!General.Map.Cursor2D.IsSet)
					Report(StatusType.Warning, "The 2D cursor isn't set: things get the preview's angle until it is.");
			}
		}

		private void TypeClicked(object sender, EventArgs e)
		{
			int type = General.Interface.BrowseThingType(General.Interface, template.Type);
			if(type == template.Type) return;

			General.Map.ThingTypeHistory.Record(type);
			ApplyTypeDefaults(template, type);
			template.UpdateConfiguration();
			TemplateChanged();
		}

		// With one thing selected, picks it, unless placing selected it; otherwise the next click on a thing does
		private void PickClicked(object sender, EventArgs e)
		{
			ICollection<Thing> selected = General.Map.Map.GetSelectedThings(true);
			if(selected.Count == 1)
			{
				foreach(Thing t in selected)
				{
					if(lastbatch.Contains(t)) break;
					PickFrom(t);
					return;
				}
			}

			picking = true;
			pickingmix = false;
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
			EndShape(true);
			RemoveInterface();
			if(preview != null) preview.Dispose();
			preview = null;
			foreach(Thing t in shapepool) if(t != null && !t.IsDisposed) t.Dispose();
			shapepool.Clear();
			shapepooltypes.Clear();
			fillcount = 0;
			fillkey = fillareakey = null;
			fillgeometry = null;
			fillundosectors = null;
			foreach(Thing t in typetemplates) if(t != template && !t.IsDisposed) t.Dispose();
			typetemplates.Clear();
			if(blockmap != null) blockmap.Dispose();
			blockmap = null;
			highlighted = null;
			General.Interface.HideInfo();
			General.Interface.DisplayReady();
			base.OnDisengage();
		}

		// Esc cancels a drag or leaves a pick, else returns to Things mode
		public override void OnCancel()
		{
			if(Dragging)
			{
				CancelDrag();
				return;
			}

			if(picking)
			{
				picking = pickingmix = false;
				RefreshPreview();
				return;
			}

			base.OnCancel();
			General.Editing.ChangeMode(new ThingsMode());
		}

		// An undo mid-brush ends the drag first, so it undoes the drag as a whole. An empty drag is withdrawn
		// instead (nothing has run yet, so the nested undo is safe) and this undo is skipped. A brush drag
		// has no redo to meet: its undo level cleared them. A Line or Shape drag holds no undo level, so an
		// undo or redo cancels it, as the brush's ends, rather than placing under the user's feet.
		public override bool OnUndoBegin()
		{
			EndShape(true);
			if(brushing && brushplaced.Count == 0)
			{
				EndBrush(false);
				return false;
			}
			EndBrush(false);
			return base.OnUndoBegin();
		}

		public override bool OnRedoBegin()
		{
			EndShape(true);
			fillundosectors = null;
			return base.OnRedoBegin();
		}

		public override bool OnAutoSaveBegin()
		{
			return !Dragging && base.OnAutoSaveBegin();
		}

		// Undo drops the selection, which for a fill was its area
		public override void OnUndoEnd()
		{
			base.OnUndoEnd();
			if(fillundosectors != null)
			{
				foreach(int index in fillundosectors)
				{
					if(index < 0 || index >= General.Map.Map.Sectors.Count) continue;
					Sector s = General.Map.Map.GetSectorByIndex(index);
					s.Selected = true;
					foreach(Sidedef sd in s.Sidedefs) sd.Line.Selected = true;
				}
				fillundosectors = null;
			}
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
			fillhold = false;
			fillareakey = null; // Sector geometry may have changed under the same indices
			highlighted = null;
			General.Interface.HideInfo();
			BuildBlockmap();
			UpdateSelectionInfo();
			RefreshPreview();
		}

		public override void OnMouseMove(MouseEventArgs e)
		{
			base.OnMouseMove(e);
			if(panning) return;
			UpdateHighlight();
			// Mono may report a right press during the drag only as button state on the next move
			if(Dragging && !rightselects && (e.Button & MouseButtons.Right) != 0) CancelDrag();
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

		// Shift toggles grid snapping and Shift+Alt constrains a Line or Shape, so the preview follows them
		public override void OnKeyDown(KeyEventArgs e)
		{
			base.OnKeyDown(e);
			if(e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.Menu) RefreshPreview();
		}

		public override void OnKeyUp(KeyEventArgs e)
		{
			base.OnKeyUp(e);
			if(e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.Menu) RefreshPreview();
		}

		protected override void OnSelectBegin()
		{
			base.OnSelectBegin();

			if(picking)
			{
				if(highlighted == null) return;
				if(pickingmix) AddToMix(new[] { highlighted.Type });
				else PickFrom(highlighted);
				return;
			}

			if(panel.Tool == PlaceThingsTool.Place) PlaceAtCursor();
			else if(panel.Tool == PlaceThingsTool.Brush) StartBrush();
			else if(panel.Tool == PlaceThingsTool.Fill) CommitFill();
			else StartShape();
		}

		// With the left button held the edit action doesn't fire, so a right press cancels the drag here
		public override void OnMouseDown(MouseEventArgs e)
		{
			base.OnMouseDown(e);
			if(Dragging && !rightselects && e.Button == MouseButtons.Right) CancelDrag();
		}

		protected override void OnSelectEnd()
		{
			EndBrush(false);
			EndShape(false);
			base.OnSelectEnd();
		}

		// Right-click cancels a drag, else on a thing picks it
		protected override void OnEditBegin()
		{
			base.OnEditBegin();
			if(Dragging) CancelDrag();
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

		[BeginAction("placethingsfillreroll")]
		public void FillReroll()
		{
			Reroll();
		}

		// Turning switches the angle back to the preview's
		private void TurnPreview(int increment)
		{
			previewangle = PlacementAngles.Turn(preview.AngleDoom, increment, General.Map.Config.DoomThingRotationAngles);
			panel.AngleMode = PlaceThingsAngle.Preview;
			shapeangle = PlaceThingsAngle.Preview;
			RefreshPreview();
		}

		#endregion
	}
}
