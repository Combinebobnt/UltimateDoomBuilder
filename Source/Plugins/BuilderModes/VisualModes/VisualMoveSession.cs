#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.VisualModes;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// Moving geometry in the map plane in Visual mode: Select grabs what is aimed at (or the selection), the aim on a level
	// plane through the grab point carries its preview, and the next Select or Edit drops it as a 2D drag would.
	internal sealed class VisualMoveSession : IVisualToolSession
	{
		#region ================== Constants

		internal const string HOW_TO = "Select, Edit or Enter drops it, Escape cancels.";
		private const string AIM_HINT = "Aim at a wall, floor or ceiling and press Select to grab it.";

		#endregion

		#region ================== Variables

		private readonly BaseVisualMode mode;
		private GeometryMoveSet set;            // null until something is grabbed
		private HashSet<Vertex> moving;
		private List<Linedef> previewlines;     // every line with a moving end
		private List<Thing> things;
		private MapMoveSnapSource snapsource;
		private Vector2D grabpos;
		private Plane plane;                    // level, through the grab point
		private Vector2D offset;                // what a drop now would move by
		private DrawSnapTarget target;          // what the snap item would join
		private bool hasoffset;
		private double unitsperpixel;
		private object undoatgrab;              // the undo level on top at the grab: another one means the map was edited

		#endregion

		#region ================== Properties

		public string Name { get { return "Move geometry"; } }
		public bool EndsOnUndo { get { return true; } }
		public bool Grabbed { get { return set != null; } }
		public GeometryMoveSet Set { get { return set; } }
		public List<Thing> Things { get { return things; } }

		#endregion

		#region ================== Constructor

		public VisualMoveSession(BaseVisualMode mode)
		{
			this.mode = mode;
		}

		#endregion

		#region ================== Tool session

		public void PrimaryBegin() { GrabOrDrop(); }
		public void PrimaryEnd() { }
		public void SecondaryBegin() { }
		public void SecondaryEnd() { mode.FinishVisualMove(); }

		public void Process(long deltatime) { UpdateOffset(); }

		public void EndStroke() { }

		public void End(string reason)
		{
			if(!string.IsNullOrEmpty(reason)) General.Interface.DisplayStatus(StatusType.Action, reason);
		}

		// The lines with a moving end where a drop now would put them, at their sector's floor and ceiling
		public void AddOverlay(List<Line3D> lines)
		{
			if(set == null || !hasoffset) return;

			foreach(Linedef l in previewlines)
			{
				if(l.IsDisposed) continue;
				bool startmoves = moving.Contains(l.Start), endmoves = moving.Contains(l.End);
				Vector2D a = startmoves ? l.Start.Position + offset : l.Start.Position;
				Vector2D b = endmoves ? l.End.Position + offset : l.End.Position;
				PixelColor color = (startmoves && endmoves) ? General.Colors.Selection : General.Colors.Highlight;

				Sidedef side = l.Front ?? l.Back;
				if(side == null || side.Sector == null || side.Sector.IsDisposed)
				{
					lines.Add(new Line3D(VisualDrawing.OnPlane(a, plane), VisualDrawing.OnPlane(b, plane), color, false));
					continue;
				}

				// Heights are read where the ends are now: a moved sector takes its shape along
				SectorData sd = mode.GetSectorData(side.Sector);
				if(!sd.Updated) sd.Update();
				foreach(SectorLevel level in new[] { sd.Floor, sd.Ceiling })
				{
					lines.Add(new Line3D(new Vector3D(a.x, a.y, level.plane.GetZ(l.Start.Position)),
						new Vector3D(b.x, b.y, level.plane.GetZ(l.End.Position)), color, false));
				}
			}

			VisualDrawing.CursorCross(set.ItemStart + offset, plane, VisualDrawSession.CROSS_PIXELS * unitsperpixel, General.Colors.Highlight, lines);
			switch(target.Kind)
			{
				case DrawSnapKind.Vertex:
					VisualDrawing.TargetDiamond(target.Position, plane, VisualDrawSession.TARGET_PIXELS * unitsperpixel, General.Colors.Indication, lines);
					break;
				case DrawSnapKind.Line:
					VisualDrawing.TargetLine(target.Line, plane, General.Colors.Indication, lines);
					break;
			}
		}

		// A patch of grid cells around the snapping vertex while snapping to the grid
		public bool GridPatch(out Plane patchplane, out Vector2D centre, out double radius)
		{
			patchplane = plane;
			centre = new Vector2D();
			radius = 0.0;
			if(set == null || !hasoffset || !General.Interface.SnapToGrid) return false;
			centre = set.ItemStart + offset;
			radius = VisualDrawSession.GRID_PATCH_CELLS / 2.0 * Math.Max(General.Map.Grid.GridSizeF, General.Map.Grid.GridSizeYF);
			return true;
		}

		#endregion

		#region ================== Grab

		// The first press grabs, the next one drops
		public void GrabOrDrop()
		{
			if(set == null) Grab(true);
			else mode.FinishVisualMove();
		}

		// Grabs the selected walls and sectors, else what the aim is on: a wall's end vertex near the aim, else its linedef;
		// a floor or ceiling's sector; the sector a thing stands in. False (warning when asked) with nothing to grab.
		public bool Grab(bool warn)
		{
			mode.PickTargetForTool();
			VisualGeometry picked = mode.PickResult.picked as VisualGeometry;
			BaseVisualGeometrySidedef wall = picked as BaseVisualGeometrySidedef;
			if(wall != null && wall.Sidedef == null) wall = null;
			BaseVisualThing thing = mode.PickResult.picked as BaseVisualThing;
			Sector aimed = (picked is BaseVisualGeometrySector) ? SectorOf(picked)
				: (thing != null && thing.Thing != null) ? mode.SectorAtForTool(thing.Thing.Position) : null;
			Vector3D hit = mode.PickHit;
			if((wall == null && aimed == null) || !hit.IsFinite())
			{
				if(warn) General.Interface.DisplayStatus(StatusType.Warning, "Nothing to grab there. " + AIM_HINT);
				return false;
			}

			unitsperpixel = mode.UnitsPerPixelForTool((hit - General.Map.VisualCamera.Position).GetLength());
			HashSet<Vertex> verts = new HashSet<Vertex>();
			string what;

			// A 3D floor's surfaces and sides belong to the sector they show in, not to the control sector
			int walls = 0, sectors = 0;
			foreach(IVisualEventReceiver o in mode.SelectedObjectsForTool)
			{
				VisualGeometry g = o as VisualGeometry;
				if(g is BaseVisualGeometrySidedef && g.Sidedef != null && AddLine(verts, g.Sidedef.Line)) walls++;
				else if(g is BaseVisualGeometrySector && AddSector(verts, SectorOf(g))) sectors++;
			}

			if(walls + sectors > 0)
			{
				what = "the selection (" + verts.Count + (verts.Count == 1 ? " vertex)" : " vertices)");
			}
			else if(wall != null)
			{
				Linedef l = wall.Sidedef.Line;
				switch(VisualDrawing.WallGrab(l.Start.Position, l.End.Position, hit, BuilderPlug.Me.StitchRange * unitsperpixel))
				{
					case WallGrabKind.Start: verts.Add(l.Start); what = "a vertex"; break;
					case WallGrabKind.End: verts.Add(l.End); what = "a vertex"; break;
					default: AddLine(verts, l); what = "a linedef"; break;
				}
			}
			else
			{
				AddSector(verts, aimed);
				what = "a sector";
			}

			if(verts.Count == 0)
			{
				if(warn) General.Interface.DisplayStatus(StatusType.Warning, "Nothing to grab there. " + AIM_HINT);
				return false;
			}

			// The marks say what moves, and only while the set is made
			General.Map.Map.ClearAllMarks(false);
			foreach(Vertex v in verts) v.Marked = true;
			set = new GeometryMoveSet(hit, true);
			General.Map.Map.ClearAllMarks(false);
			undoatgrab = General.Map.UndoRedo.NextUndo;

			moving = verts;
			HashSet<Linedef> lines = new HashSet<Linedef>();
			foreach(Vertex v in verts)
				foreach(Linedef l in v.Linedefs) lines.Add(l);
			previewlines = new List<Linedef>(lines);
			snapsource = new MapMoveSnapSource(set.Fixed, set.FixedLines);
			grabpos = hit;
			plane = new Plane(new Vector3D(0.0, 0.0, 1.0), -hit.z);

			// Things ride along with the sectors that move as a whole
			things = new List<Thing>();
			if(BuilderPlug.Me.SyncronizeThingEdit && set.EnclosedSectors.Count > 0)
			{
				HashSet<Sector> enclosed = new HashSet<Sector>(set.EnclosedSectors);
				foreach(Thing t in General.Map.Map.Things)
				{
					Sector s = mode.SectorAtForTool(t.Position);
					if(s != null && enclosed.Contains(s)) things.Add(t);
				}
			}

			UpdateOffset();
			General.Interface.DisplayStatus(StatusType.Action, "Move geometry: grabbed " + what + ". " + HOW_TO);
			return true;
		}

		private static bool AddLine(HashSet<Vertex> verts, Linedef l)
		{
			if(l == null || l.IsDisposed) return false;
			verts.Add(l.Start);
			verts.Add(l.End);
			return true;
		}

		private static Sector SectorOf(VisualGeometry surface)
		{
			return (surface.Sector != null) ? surface.Sector.Sector : null;
		}

		private static bool AddSector(HashSet<Vertex> verts, Sector s)
		{
			if(s == null || s.IsDisposed) return false;
			foreach(Sidedef sd in s.Sidedefs) AddLine(verts, sd.Line);
			return true;
		}

		#endregion

		#region ================== Aim

		// False when the map changed under the grab: an edit made an undo level (a split, say), or a moving vertex is gone
		public bool StillValid()
		{
			if(set == null) return true;
			if(!ReferenceEquals(General.Map.UndoRedo.NextUndo, undoatgrab)) return false;
			foreach(Vertex v in set.Moving) if(v.IsDisposed) return false;
			return true;
		}

		// What a drop now would move by, snapped as a 2D drag snaps; false when the aim misses the grab's plane
		public bool CurrentOffset(out Vector2D result)
		{
			UpdateOffset();
			result = offset;
			return hasoffset;
		}

		private void UpdateOffset()
		{
			hasoffset = false;
			target = new DrawSnapTarget();
			if(set == null || !StillValid()) return;

			Vector3D from = General.Map.VisualCamera.Position;
			Vector3D hit = VisualDrawing.RayPlanePoint(from, mode.PickingDir, plane, mode.PickRangeForTool);
			if(!hit.IsFinite()) return;

			unitsperpixel = mode.UnitsPerPixelForTool((hit - from).GetLength());
			MoveSnapResult snap = set.Snap((Vector2D)hit - grabpos, BuilderPlug.Me.StitchRange * unitsperpixel,
				General.Interface.SnapToGrid, false, General.Interface.AutoMerge, false, snapsource);
			if(!snap.Valid) return;

			// As in the 2D drag, a snap item the grid leaves where it started means nothing moves
			offset = snap.Moves(set.ItemStart) ? snap.Offset : new Vector2D();
			target = snap.Target;
			hasoffset = true;
		}

		#endregion
	}
}
