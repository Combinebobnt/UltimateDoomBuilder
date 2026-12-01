
#region ================== Copyright (c) 2007 Pascal vd Heiden

/*
 * Copyright (c) 2007 Pascal vd Heiden, www.codeimp.com
 * This program is released under GNU General Public License
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 */

#endregion

#region ================== Namespaces

using System.Collections.Generic;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Editing;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	[EditMode(DisplayName = "Find and Replace Mode",
			  SwitchAction = "findmode",
			  ButtonImage = "FindMode.png",
			  ButtonOrder = 100,
			  ButtonGroup = "002_tools",
			  AllowCopyPaste = false,
			  Volatile = true,
			  UseByDefault = true)]

	public sealed class FindReplaceMode : BaseClassicMode
	{
		#region ================== Constants
		
		#endregion

		#region ================== Variables

		private HashSet<MapElement> engageselection = new HashSet<MapElement>();

		#endregion

		#region ================== Properties

		internal bool Volatile { get { return attributes.Volatile; } set { attributes.Volatile = value; } } //mxd

		// The user's selection when the mode engaged, before any search replaced it
		internal ICollection<MapElement> EngageSelection { get { return engageselection; } }

		#endregion

		#region ================== Constructor / Disposer

		#endregion

		#region ================== Events

		public override void OnHelp()
		{
			General.ShowHelp("e_findreplace.html");
		}

		// Cancelled
		public override void OnCancel()
		{
			// Cancel base class
			base.OnCancel();

			// Return to base mode
			General.Editing.ChangeMode(General.Editing.PreviousStableMode.Name);
		}

		// Mode engages
		public override void OnEngage()
		{
			base.OnEngage();
			renderer.SetPresentation(Presentation.Standard);
			General.Map.Map.SelectionType = SelectionType.All;

			// Snapshot before the linedefs below are derived from sectors
			engageselection = new HashSet<MapElement>();
			foreach(Thing t in General.Map.Map.GetSelectedThings(true)) engageselection.Add(t);
			foreach(Linedef ld in General.Map.Map.GetSelectedLinedefs(true)) engageselection.Add(ld);
			foreach(Sector s in General.Map.Map.GetSelectedSectors(true)) engageselection.Add(s);
			foreach(Vertex v in General.Map.Map.GetSelectedVertices(true)) engageselection.Add(v);

			// Select linedefs by sectors
			foreach(Linedef ld in General.Map.Map.Linedefs)
			{
				if(ld.Selected == false)
				{
					bool front, back;
					if(ld.Front != null) front = ld.Front.Sector.Selected; else front = false;
					if(ld.Back != null) back = ld.Back.Sector.Selected; else back = false;
					ld.Selected = front | back;
				}
			}
			
			// Show toolbox window
			BuilderPlug.Me.FindReplaceForm.Show((Form)General.Interface, this);
		}

		// Disenagaging
		public override void OnDisengage()
		{
			base.OnDisengage();

			// Hide object info
			General.Interface.HideInfo();
			
			// Hide toolbox window
			BuilderPlug.Me.FindReplaceForm.Hide();
		}

		// This applies the curves and returns to the base mode
		public override void OnAccept()
		{
			// Snap to map format accuracy
			General.Map.Map.SnapAllToAccuracy();

			// Update caches
			General.Map.Map.Update();
			General.Map.IsChanged = true;

			// Return to base mode
			General.Editing.ChangeMode(General.Editing.PreviousStableMode.Name);
		}

		// Deletes things found by the dialog as one undo step
		internal void DeleteFoundThings(List<Thing> things)
		{
			if(things.Count == 0) return;
			General.Map.UndoRedo.CreateUndo("Find: delete " + things.Count + (things.Count == 1 ? " thing" : " things"));
			DeleteThings(things);
			General.Map.IsChanged = true;
			General.Map.ThingsFilter.Update();
		}

		// Redrawing display
		public override void OnRedrawDisplay()
		{
			// Get the selection
			FindReplaceObject[] selection = BuilderPlug.Me.FindReplaceForm.GetChecked();

			renderer.RedrawSurface();

			// Render lines
			if(renderer.StartPlotter(true))
			{
				renderer.PlotLinedefSet(General.Map.Map.Linedefs);
				if(BuilderPlug.Me.FindReplaceForm.Finder != null)
					BuilderPlug.Me.FindReplaceForm.Finder.PlotSelection(renderer, selection);
				renderer.PlotVerticesSet(General.Map.Map.Vertices);
				renderer.Finish();
			}

			// Render things
			if(renderer.StartThings(true))
			{
				renderer.RenderThingSet(General.Map.Map.Things, General.Settings.ActiveThingsAlpha);
				if(BuilderPlug.Me.FindReplaceForm.Finder != null)
					BuilderPlug.Me.FindReplaceForm.Finder.RenderThingsSelection(renderer, selection);
				renderer.Finish();
			}
			
			// Render overlay
			if(renderer.StartOverlay(true))
			{
				if(BuilderPlug.Me.FindReplaceForm.Finder != null)
					BuilderPlug.Me.FindReplaceForm.Finder.RenderOverlaySelection(renderer, selection);
				renderer.Finish();
			}

			renderer.Present();
		}

		#endregion
	}
}
