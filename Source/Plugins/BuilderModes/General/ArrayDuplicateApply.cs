#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	internal sealed class ArrayDuplicateOptions
	{
		public int FloorStep;
		public int CeilingStep;
		public int ChangeTags = PasteOptions.TAGS_KEEP;
		public bool RemoveActions;
		public bool PrecisePosition = true;
	}

	// Inserts a captured selection once per placement under one undo, each copy merged as a paste would be
	internal static class ArrayDuplicateApply
	{
		// Null when the copies fit, else why not
		public static string Check(CapturedSelection source, IList<ArrayPlacement> placements)
		{
			if(source == null || source.IsEmpty) return "nothing selected";
			if(placements.Count == 0) return "no copies";

			GameConfiguration cfg = General.Map.Config;
			foreach(ArrayPlacement p in placements)
			{
				foreach(Vector2D v in source.Points)
				{
					Vector2D q = p.Apply(v);
					if(q.x < cfg.LeftBoundary || q.x > cfg.RightBoundary || q.y > cfg.TopBoundary || q.y < cfg.BottomBoundary)
						return "copy " + p.Index + " would leave the map boundaries";
				}
			}

			return CopyPasteManager.CheckCapturedLimits(source, placements.Count);
		}

		public static bool Run(CapturedSelection source, IList<ArrayPlacement> placements, ArrayDuplicateOptions options)
		{
			string problem = Check(source, placements);
			if(problem != null)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Can't duplicate: " + problem + ".");
				return false;
			}

			MapSet map = General.Map.Map;
			int decimals = General.Map.FormatInterface.VertexDecimals;
			bool doomangles = General.Map.Config.DoomThingRotationAngles;
			General.Map.UndoRedo.CreateUndo("Array duplicate (" + placements.Count + (placements.Count == 1 ? " copy)" : " copies)"));

			// Remembered so the copies' selection flags can be cleared without touching the original's
			HashSet<Vertex> oldvertices = new HashSet<Vertex>(map.Vertices);
			HashSet<Linedef> oldlines = new HashSet<Linedef>(map.Linedefs);
			HashSet<Sector> oldsectors = new HashSet<Sector>(map.Sectors);
			HashSet<Thing> oldthings = new HashSet<Thing>(map.Things);

			foreach(ArrayPlacement p in placements)
			{
				if(!CopyPasteManager.InsertCaptured(source.Payload))
				{
					Fail();
					return false;
				}

				foreach(Vertex v in map.GetMarkedVertices(true))
					v.Move(Rounded(p.Apply(v.Position), decimals));

				double degrees = Angle2D.RadToDeg(p.Rotation);
				foreach(Thing t in map.GetMarkedThings(true))
				{
					t.Move(Rounded(p.Apply(t.Position), decimals));
					if(p.Rotation == 0.0) continue;
					ThingTypeInfo info = General.Map.Data.GetThingInfo(t.Type);
					if(info != null && info.FixedRotation) continue;
					int angle = (int)Math.Round(t.AngleDoom + degrees);
					if(doomangles) angle = (int)Math.Round(angle / 45.0) * 45;
					t.Rotate(((angle % 360) + 360) % 360);
				}

				if(options.FloorStep != 0 || options.CeilingStep != 0)
				{
					foreach(Sector s in map.GetMarkedSectors(true))
					{
						if(s.Fields.ContainsKey(MapSet.VirtualSectorField)) continue;
						s.FloorHeight += p.Index * options.FloorStep;
						s.CeilHeight += p.Index * options.CeilingStep;
					}
				}

				if(options.ChangeTags == PasteOptions.TAGS_REMOVE) Tools.RemoveMarkedTags();
				if(options.ChangeTags == PasteOptions.TAGS_RENUMBER) Tools.RenumberMarkedTags();
				if(options.RemoveActions) Tools.RemoveMarkedActions();

				map.Update(true, true);
				int floor, ceiling;
				PastedGeometry.JoinVirtualSides(out floor, out ceiling);
				if(!PastedGeometry.Stitch(General.Map.UDMF && options.PrecisePosition))
				{
					Fail();
					return false;
				}
			}

			// Only the original stays selected
			foreach(Vertex v in map.Vertices) if(!oldvertices.Contains(v)) v.Selected = false;
			foreach(Linedef l in map.Linedefs) if(!oldlines.Contains(l)) l.Selected = false;
			foreach(Sector s in map.Sectors) if(!oldsectors.Contains(s)) s.Selected = false;
			foreach(Thing t in map.Things) if(!oldthings.Contains(t)) t.Selected = false;

			map.ClearAllMarks(false);
			map.Update();
			foreach(Thing t in map.Things) if(!oldthings.Contains(t)) t.DetermineSector();
			General.Map.ThingsFilter.Update();
			General.Map.Data.UpdateUsedTextures();
			General.Map.Renderer2D.UpdateExtraFloorFlag();
			PasteOptions notify = new PasteOptions { ChangeTags = options.ChangeTags, RemoveActions = options.RemoveActions };
			CopyPasteManager.NotifyInserted(notify);
			General.Map.IsChanged = true;
			General.Interface.DisplayStatus(StatusType.Action, "Added " + placements.Count + (placements.Count == 1 ? " copy." : " copies."));
			return true;
		}

		private static void Fail()
		{
			// WithdrawUndo performs a real undo, restoring the map as it was
			General.Map.UndoRedo.WithdrawUndo();
			General.Map.Map.ClearAllMarks(false);
			General.Interface.DisplayStatus(StatusType.Warning, "Array duplicate failed.");
		}

		private static Vector2D Rounded(Vector2D p, int decimals)
		{
			return new Vector2D(Math.Round(p.x, decimals), Math.Round(p.y, decimals));
		}
	}
}
