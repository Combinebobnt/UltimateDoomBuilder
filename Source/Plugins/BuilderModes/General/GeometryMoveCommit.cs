#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Types;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// What move snapping reads from the map and grid, so the rules run without a map or a renderer
	public interface IMoveSnapSource
	{
		double LeftBoundary { get; }
		double RightBoundary { get; }
		double TopBoundary { get; }
		double BottomBoundary { get; }

		Vector2D SnappedToGrid(Vector2D pos);

		// The nearest vertex and line that stay where they are
		bool NearestVertex(Vector2D pos, double range, out Vector2D vertex);
		bool NearestLine(Vector2D pos, double range, out Line2D line);

		// Grid crossings of the line NearestLine returned last, with the grid shifted by gridoffset
		List<Vector2D> GridIntersections(Vector2D gridoffset);
	}

	// The open map as a snap source, over the vertices and lines a move leaves in place
	internal sealed class MapMoveSnapSource : IMoveSnapSource
	{
		private readonly ICollection<Vertex> fixedverts;
		private readonly ICollection<Linedef> fixedlines;
		private Linedef lastline;

		public MapMoveSnapSource(ICollection<Vertex> fixedverts, ICollection<Linedef> fixedlines)
		{
			this.fixedverts = fixedverts;
			this.fixedlines = fixedlines;
		}

		public double LeftBoundary { get { return General.Map.Config.LeftBoundary; } }
		public double RightBoundary { get { return General.Map.Config.RightBoundary; } }
		public double TopBoundary { get { return General.Map.Config.TopBoundary; } }
		public double BottomBoundary { get { return General.Map.Config.BottomBoundary; } }

		public Vector2D SnappedToGrid(Vector2D pos) { return General.Map.Grid.SnappedToGrid(pos); }

		public bool NearestVertex(Vector2D pos, double range, out Vector2D vertex)
		{
			Vertex nv = MapSet.NearestVertexSquareRange(fixedverts, pos, range);
			vertex = (nv != null) ? nv.Position : new Vector2D();
			return nv != null;
		}

		public bool NearestLine(Vector2D pos, double range, out Line2D line)
		{
			lastline = MapSet.NearestLinedefRange(fixedlines, pos, range);
			line = (lastline != null) ? new Line2D(lastline.Start.Position, lastline.End.Position) : new Line2D();
			return lastline != null;
		}

		public List<Vector2D> GridIntersections(Vector2D gridoffset)
		{
			if(lastline == null) return new List<Vector2D>();
			return lastline.GetGridIntersections(gridoffset, General.Map.Grid.GridRotate, General.Map.Grid.GridOriginX, General.Map.Grid.GridOriginY);
		}
	}

	public struct MoveSnapResult
	{
		public bool Valid;             // false for an offset that isn't finite
		public Vector2D Offset;        // what every moving vertex and thing moves by
		public bool OnGrid;            // the grid placed the snap item, at ItemPosition (before the boundary clamp)
		public Vector2D ItemPosition;
		public bool SnappedToVertex;
		public DrawSnapTarget Target;  // the vertex or line the snap item joined

		// With the grid placing the item, an item that stays where it is means nothing moves
		public bool Moves(Vector2D itemnow) { return !OnGrid || ItemPosition != itemnow; }
	}

	public static class GeometryMoveSnap
	{
		// The outmost coordinates of the positions, as the boundary clamp reads them
		public static void Bounds(IList<Vector2D> positions, out Vector2D tl, out Vector2D br)
		{
			tl = br = positions[0];
			for(int i = 0; i < positions.Count; i++)
			{
				if(positions[i].x < tl.x) tl.x = (int)positions[i].x;
				if(positions[i].x > br.x) br.x = (int)positions[i].x;
				if(positions[i].y > tl.y) tl.y = (int)positions[i].y;
				if(positions[i].y < br.y) br.y = (int)positions[i].y;
			}
		}

		// The offset a move really makes: the snap item (at itemstart, gridoffset off the grid) joins a fixed vertex or
		// line within range, else lands on the grid, and tl/br stay inside the map boundaries.
		public static MoveSnapResult Offset(Vector2D offset, Vector2D itemstart, Vector2D gridoffset, Vector2D tl, Vector2D br, double range,
			bool snapgrid, bool snapgridincrement, bool snapnearest, bool snapcardinal, IMoveSnapSource source)
		{
			MoveSnapResult result = new MoveSnapResult();

			//mxd. If snap to cardinal directions is enabled, modify the offset
			if(snapcardinal)
			{
				double angle = Angle2D.DegToRad((General.ClampAngle((int)Angle2D.RadToDeg(offset.GetAngle()) + 44)) / 90 * 90);
				offset = new Vector2D(0, -offset.GetLength()).GetRotated(angle);
				snapgridincrement = true; // We don't want to move the geometry away from the cardinal directions
			}

			Vector2D anchorpos = itemstart + offset;

			// don't move if the offset contains invalid data
			if(!offset.IsFinite()) return result;
			result.Valid = true;

			// Snap to nearest?
			if(snapnearest)
			{
				// Find nearest unselected vertex within range
				Vector2D nv;
				Line2D nl;
				if(source.NearestVertex(anchorpos, range, out nv))
				{
					// Adjust the offset
					offset = nv - itemstart;
					result.Target.Kind = DrawSnapKind.Vertex;
					result.Target.Position = nv;

					// Do not snap to grid! (the 2D drag only drops its grid increment option from the next move on)
					snapgrid = false;
					result.SnappedToVertex = true;
				}
				// Find the nearest unselected line within range
				else if(source.NearestLine(anchorpos, range, out nl))
				{
					// Snap to grid?
					if(snapgrid || snapgridincrement)
					{
						// Get grid intersection coordinates
						List<Vector2D> coords = source.GridIntersections(snapgridincrement ? gridoffset : new Vector2D());

						// mxd. Do the rest only if we actually have some coordinates
						if(coords.Count > 0)
						{
							// Find nearest grid intersection
							double found_distance = double.MaxValue;
							Vector2D found_coord = new Vector2D();

							foreach(Vector2D v in coords)
							{
								Vector2D delta = anchorpos - v;
								if(delta.GetLengthSq() < found_distance)
								{
									found_distance = delta.GetLengthSq();
									found_coord = v;
								}
							}

							// Align to line here
							offset = found_coord - itemstart;
							result.Target.Kind = DrawSnapKind.Line;
							result.Target.Line = nl;

							// Do not snap to grid anymore
							snapgrid = false;
							snapgridincrement = false; //mxd
						}
					}
					else
					{
						// Align to line here
						double u = Line2D.GetNearestOnLine(nl.v1, nl.v2, anchorpos);
						if(u < 0.0) u = 0.0; else if(u > 1.0) u = 1.0;
						offset = Line2D.GetCoordinatesAt(nl.v1, nl.v2, u) - itemstart;
						result.Target.Kind = DrawSnapKind.Line;
						result.Target.Line = nl;
					}
				}
			}

			// Snap to grid or grid increment?
			if(snapgrid || snapgridincrement)
			{
				// Snap item to grid increment, or to the grid itself
				Vector2D itempos = snapgridincrement ? source.SnappedToGrid(anchorpos) - gridoffset : source.SnappedToGrid(anchorpos);

				// Adjust the offset
				offset += itempos - anchorpos;
				result.OnGrid = true;
				result.ItemPosition = itempos;
			}

			// Make sure the offset is inside the map boundaries
			if(offset.x + tl.x < source.LeftBoundary) offset.x = source.LeftBoundary - tl.x;
			if(offset.x + br.x > source.RightBoundary) offset.x = source.RightBoundary - br.x;
			if(offset.y + tl.y > source.TopBoundary) offset.y = source.TopBoundary - tl.y;
			if(offset.y + br.y < source.BottomBoundary) offset.y = source.BottomBoundary - br.y;

			result.Offset = offset;
			return result;
		}
	}

	// What a move of the marked vertices works on: the 2D drag modes and Visual mode's move both start from this
	public sealed class GeometryMoveSet
	{
		public readonly List<Vertex> Moving;
		public readonly List<Vertex> Fixed;
		public readonly ICollection<Linedef> FixedLines;     // no moving end: what the move can snap to
		public readonly ICollection<Linedef> UnstableLines;  // one moving end
		public readonly List<Sector> EnclosedSectors;        // every line moves; null when not asked for
		public readonly List<Vector2D> OldPositions;         // of Moving, in its order
		public readonly Vector2D TopLeft, BottomRight;

		// The moving vertex nearest to where the move was grabbed: this one snaps
		public readonly Vertex Item;
		public readonly Vector2D ItemStart;
		public readonly Vector2D GridOffset;

		public GeometryMoveSet(Vector2D grabpos, bool findenclosedsectors)
		{
			// Non-selected vertices will be used for snapping to nearest items
			Moving = General.Map.Map.GetMarkedVertices(true);
			Fixed = General.Map.Map.GetMarkedVertices(false);

			// Get the nearest vertex for snapping
			Item = MapSet.NearestVertex(Moving, grabpos);

			//mxd. Get drag offset
			GridOffset = General.Map.Grid.SnappedToGrid(Item.Position) - Item.Position;

			// A polar grid doesn't repeat under a shift, so snap to grid increment snaps to the grid itself
			if(General.Map.Grid.PolarActive) GridOffset = new Vector2D();

			// Lines to snap to
			FixedLines = General.Map.Map.LinedefsFromMarkedVertices(true, false, false);

			// We will use this as reference to move the vertices, or to move them back on cancel
			OldPositions = new List<Vector2D>(Moving.Count);
			foreach(Vertex v in Moving) OldPositions.Add(v.Position);
			GeometryMoveSnap.Bounds(OldPositions, out TopLeft, out BottomRight);

			// Also keep old position of the dragged item
			ItemStart = Item.Position;

			UnstableLines = MapSet.UnstableLinedefsFromVertices(Moving);

			if(findenclosedsectors)
				EnclosedSectors = GeometryMoveCommit.EnclosedSectors(General.Map.Map.LinedefsFromMarkedVertices(false, true, false));
		}

		public MoveSnapResult Snap(Vector2D offset, double range, bool snapgrid, bool snapgridincrement, bool snapnearest, bool snapcardinal, IMoveSnapSource source)
		{
			return GeometryMoveSnap.Offset(offset, ItemStart, GridOffset, TopLeft, BottomRight, range, snapgrid, snapgridincrement, snapnearest, snapcardinal, source);
		}
	}

	// The end of a geometry move, shared by the 2D drag modes and Visual mode's move
	public static class GeometryMoveCommit
	{
		// The sectors that have all of their lines in lines
		public static List<Sector> EnclosedSectors(ICollection<Linedef> lines)
		{
			List<Sector> affectedSectors = new List<Sector>();
			foreach(Linedef l in lines)
			{
				if(l.Front != null && l.Front.Sector != null && !affectedSectors.Contains(l.Front.Sector))
					affectedSectors.Add(l.Front.Sector);
				if(l.Back != null && l.Back.Sector != null && !affectedSectors.Contains(l.Back.Sector))
					affectedSectors.Add(l.Back.Sector);
			}

			List<Sector> enclosed = new List<Sector>();
			foreach(Sector s in affectedSectors)
			{
				bool selected = true;
				foreach(Sidedef side in s.Sidedefs)
				{
					if(!lines.Contains(side.Line))
					{
						selected = false;
						break;
					}
				}

				if(selected) enclosed.Add(s);
			}

			return enclosed;
		}

		// Moves the set's vertices and the things by offset, then finishes the move. The caller makes the undo level.
		public static void Apply(GeometryMoveSet set, ICollection<Thing> things, Vector2D offset, bool stitch)
		{
			// Stitching takes the marked vertices as the ones that moved
			General.Map.Map.ClearAllMarks(false);
			foreach(Vertex v in set.Moving) v.Marked = true;

			int i = 0;
			foreach(Vertex v in set.Moving) v.Move(set.OldPositions[i++] + offset);
			foreach(Thing t in things) t.Move((Vector2D)t.Position + offset);

			Finish(set.Item, set.ItemStart, set.EnclosedSectors, stitch);
		}

		// After the marked vertices moved: stitch, format accuracy, UDMF flat offsets and slopes of the wholly moved
		// sectors, cached values. item was at itemstart; enclosedsectors is only read on a UDMF map.
		public static void Finish(Vertex item, Vector2D itemstart, ICollection<Sector> enclosedsectors, bool stitch)
		{
			// Stitch geometry
			if(stitch) General.Map.Map.StitchGeometry(General.Settings.MergeGeometryMode);

			// Snap to map format accuracy
			General.Map.Map.SnapAllToAccuracy();

			//mxd. Update floor/ceiling texture offsets and slopes?
			if(General.Map.UDMF)
			{
				Vector2D offset = item.Position - itemstart;

				// Sectors may've been created/removed when applying dragging...
				HashSet<Sector> draggedsectors = new HashSet<Sector>(General.Map.Map.GetMarkedSectors(true));
				foreach(Sector ss in enclosedsectors) if(!ss.IsDisposed) draggedsectors.Add(ss);

				// Sectors that have to be updated. They contain the dragged sectors, but also 3D floor control sectors
				HashSet<Sector> updatesectors = new HashSet<Sector>(draggedsectors);
				// Keep track of control sectors in general, and control sectors relevant to other dragged sectors
				HashSet<Sector> controlsectors = new HashSet<Sector>();
				HashSet<Sector> addcontrolsectors = new HashSet<Sector>();

				// Check if the dragged sectors are referenced as 3D floors, and add the control sectors to the list of
				// sectors that need updating
				foreach(Linedef ld in General.Map.Map.Linedefs)
				{
					if(ld.Action != 160) // Action 160 defines a 3D floor
						continue;

					if(ld.Args[0] == 0) // First argument of the action is the sector tag. 0 is not a valid value
						continue;

					if(ld.Front == null) // Must have a front side
						continue;

					controlsectors.Add(ld.Front.Sector);

					foreach(Sector s in draggedsectors)
					{
						if(!s.Tags.Contains(ld.Args[0]))
							continue;

						updatesectors.Add(ld.Front.Sector);
						addcontrolsectors.Add(ld.Front.Sector);
					}
				}

				// Update floor/ceiling texture offsets?
				foreach(Sector s in updatesectors)
				{
					bool updateoffsets = (draggedsectors.Contains(s) && BuilderPlug.Me.LockSectorTextureOffsetsWhileDragging) || (!draggedsectors.Contains(s) && BuilderPlug.Me.Lock3DFloorSectorTextureOffsetsWhileDragging);
					bool updateslopes = !((controlsectors.Contains(s) ^ addcontrolsectors.Contains(s)) && draggedsectors.Contains(s));

					ShiftSectorPlanes(s, offset, updateoffsets, updateslopes);
				}
			}

			// Update cached values
			General.Map.Map.Update();
		}

		// Shifts a moved sector's flat panning (when updateoffsets) and slope planes (when updateslopes) by offset
		internal static void ShiftSectorPlanes(Sector s, Vector2D offset, bool updateoffsets, bool updateslopes)
		{
			// Update texture offsets
			if (updateoffsets)
			{
				s.Fields.BeforeFieldsChange();

				// Update ceiling offset
				if (s.LongCeilTexture != MapSet.EmptyLongName)
				{
					ImageData texture = General.Map.Data.GetFlatImage(s.CeilTexture);

					if (texture != null)
					{
						double scalex = s.Fields.GetValue("xscaleceiling", 1.0);
						double scaley = s.Fields.GetValue("yscaleceiling", 1.0);

						if (scalex != 0 && scaley != 0)
						{
							Vector2D ceiloffset = new Vector2D(-offset.x, offset.y).GetRotated(-Angle2D.DegToRad((int)s.Fields.GetValue("rotationceiling", 0.0)));
							ceiloffset.x += s.Fields.GetValue("xpanningceiling", 0.0);
							ceiloffset.y += s.Fields.GetValue("ypanningceiling", 0.0);

							int texturewidth = (int)Math.Round(texture.Width / scalex);
							int textureheight = (int)Math.Round(texture.Height / scaley);

							if (!s.Fields.ContainsKey("xpanningceiling")) s.Fields.Add("xpanningceiling", new UniValue(UniversalType.Float, ceiloffset.x % texturewidth));
							else s.Fields["xpanningceiling"].Value = ceiloffset.x % texturewidth;

							if (!s.Fields.ContainsKey("ypanningceiling")) s.Fields.Add("ypanningceiling", new UniValue(UniversalType.Float, ceiloffset.y % textureheight));
							else s.Fields["ypanningceiling"].Value = ceiloffset.y % textureheight;
						}
					}
				}

				// Update floor offset
				if (s.LongFloorTexture != MapSet.EmptyLongName)
				{
					ImageData texture = General.Map.Data.GetFlatImage(s.FloorTexture);
					if (texture != null)
					{
						double scalex = s.Fields.GetValue("xscalefloor", 1.0);
						double scaley = s.Fields.GetValue("yscalefloor", 1.0);

						if (scalex != 0 && scaley != 0)
						{
							Vector2D flooroffset = new Vector2D(-offset.x, offset.y).GetRotated(-Angle2D.DegToRad((int)s.Fields.GetValue("rotationfloor", 0.0)));
							flooroffset.x += s.Fields.GetValue("xpanningfloor", 0.0);
							flooroffset.y += s.Fields.GetValue("ypanningfloor", 0.0);

							int texturewidth = (int)Math.Round(texture.Width / scalex);
							int textureheight = (int)Math.Round(texture.Height / scaley);

							if (!s.Fields.ContainsKey("xpanningfloor")) s.Fields.Add("xpanningfloor", new UniValue(UniversalType.Float, flooroffset.x % texturewidth));
							else s.Fields["xpanningfloor"].Value = flooroffset.x % texturewidth;

							if (!s.Fields.ContainsKey("ypanningfloor")) s.Fields.Add("ypanningfloor", new UniValue(UniversalType.Float, flooroffset.y % textureheight));
							else s.Fields["ypanningfloor"].Value = flooroffset.y % textureheight;
						}
					}
				}
			}

			if (updateslopes)
			{
				// Update floor slope?
				if (s.FloorSlope.GetLengthSq() > 0 && !double.IsNaN(s.FloorSlopeOffset / s.FloorSlope.z))
				{
					Plane floor = new Plane(s.FloorSlope, s.FloorSlopeOffset);
					Vector2D center = new Vector2D(s.BBox.X + s.BBox.Width / 2, s.BBox.Y + s.BBox.Height / 2);
					s.FloorSlopeOffset = -Vector3D.DotProduct(s.FloorSlope, new Vector3D(center + offset, floor.GetZ(center)));
				}

				// Update ceiling slope?
				if (s.CeilSlope.GetLengthSq() > 0 && !double.IsNaN(s.CeilSlopeOffset / s.CeilSlope.z))
				{
					Plane ceiling = new Plane(s.CeilSlope, s.CeilSlopeOffset);
					Vector2D center = new Vector2D(s.BBox.X + s.BBox.Width / 2, s.BBox.Y + s.BBox.Height / 2);
					s.CeilSlopeOffset = -Vector3D.DotProduct(s.CeilSlope, new Vector3D(center + offset, ceiling.GetZ(center)));
				}
			}
		}
	}
}
