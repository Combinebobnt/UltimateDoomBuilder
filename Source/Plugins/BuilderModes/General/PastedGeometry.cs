#region ================== Namespaces

using System.Collections.Generic;
using System.Drawing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// The merge step after pasted geometry is in place, shared by Edit Selection's paste and Array Duplicate.
	// The pasted elements are the marked ones.
	internal static class PastedGeometry
	{
		// Sidedefs on a virtual sector join the sector they landed in, else are removed; then the virtual
		// sectors go. The outside heights are the virtual sector's, int.MinValue when nothing was joined.
		public static void JoinVirtualSides(out int outsidefloorheight, out int outsideceilingheight)
		{
			outsidefloorheight = int.MinValue;
			outsideceilingheight = int.MinValue;
			Sector parent = null;
			Sector vsector = null;
			General.Settings.FindDefaultDrawSettings();

			// Go for all sidedes in the new geometry
			List<Sidedef> newsides = General.Map.Map.GetMarkedSidedefs(true);
			List<Linedef> oldlines = General.Map.Map.GetMarkedLinedefs(false); //mxd

			//mxd. Let's use a blockmap...
			RectangleF area = MapSet.CreateArea(oldlines);
			BlockMap<BlockEntry> blockmap = new BlockMap<BlockEntry>(area);
			blockmap.AddLinedefsSet(oldlines);

			// Removed sidedefs resize the map's arrays once at the end, not once each
			General.Map.Map.BeginAddRemove();
			try
			{
				foreach(Sidedef s in newsides)
				{
					// Connected to a virtual sector?
					if(s.Marked && s.Sector.Fields.ContainsKey(MapSet.VirtualSectorField))
					{
						bool joined = false;

						// Keep reference to virtual sector
						vsector = s.Sector;

						// Not virtual on both sides?
						// Pascal 3-1-08: I can't remember why I have this check here, but it causes problems when
						// pasting a single linedef that refers to the same sector on both sides (the line then
						// loses both its sidedefs because it doesn't join any sector)
						//if((s.Other != null) && !s.Other.Sector.Fields.ContainsKey(MapSet.VirtualSectorField))
						{
							// Find out in which sector this was pasted
							Vector2D testpoint = s.Line.GetSidePoint(!s.IsFront);
							Linedef nl = MapSet.NearestLinedef(blockmap, testpoint); //mxd
							if(nl != null)
							{
								Sidedef joinsidedef = (nl.SideOfLine(testpoint) <= 0 ? nl.Front : nl.Back);

								// Join?
								if(joinsidedef != null)
								{
									// Join!
									s.SetSector(joinsidedef.Sector);
									s.Marked = false;
									joined = true;

									// If we have no parent sector yet, then this is it!
									if(parent == null) parent = joinsidedef.Sector;
								}
							}
						}

						// Not joined any sector?
						if(!joined)
						{
							Linedef l = s.Line;

							// Remove the sidedef
							s.Dispose();

							// Correct the linedef
							if((l.Front == null) && (l.Back != null))
							{
								l.FlipVertices();
								l.FlipSidedefs();
							}

							// Correct the sided flags
							l.ApplySidedFlags();
						}
					}
				}
			}
			finally { General.Map.Map.EndAddRemove(); }

			// Do we have a virtual and parent sector?
			if((vsector != null) && (parent != null))
			{
				//mxd. Store floor/ceiling height
				outsidefloorheight = vsector.FloorHeight;
				outsideceilingheight = vsector.CeilHeight;
			}

			// Remove any virtual sectors
			General.Map.Map.RemoveVirtualSectors();
		}

		// Snaps to the format's accuracy around StitchGeometry, which merges the marked geometry with the rest
		public static bool Stitch(bool precise)
		{
			//mxd. We'll need sidedefs marked by StitchGeometry, not all sidedefs from selection...
			General.Map.Map.ClearMarkedSidedefs(false);

			// Snap to map format accuracy. We need to do that before stitching geometry because vertices that are very very slightly off the grid (like 0.00001) can
			// cause problems with BlockMapGetBlockCoordinates in the 32bit version
			General.Map.Map.SnapAllToAccuracy(precise);

			// Stitch geometry
			bool result = General.Map.Map.StitchGeometry(General.Settings.MergeGeometryMode);

			// Snap to map format accuracy
			General.Map.Map.SnapAllToAccuracy(precise);
			return result;
		}
	}
}
