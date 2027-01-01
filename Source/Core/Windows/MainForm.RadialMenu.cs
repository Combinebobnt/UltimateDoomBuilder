#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.Config;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	partial class MainForm
	{
		#region ================== Radial menu

		internal const string RADIAL_MENU_ACTION = "builder_radialmenu";

		// The ring's slices whose action exists and that the current mode binds
		internal static List<RadialSlice> ShownRadialSlices(IEnumerable<RadialSlice> ring)
		{
			List<RadialSlice> shown = new List<RadialSlice>();
			foreach(RadialSlice slice in ring)
			{
				if(slice == null || string.IsNullOrEmpty(slice.Action) || slice.Action == RADIAL_MENU_ACTION || !General.Actions.Exists(slice.Action)) continue;
				Actions.Action action = General.Actions[slice.Action];
				if(action.BeginBound || action.EndBound) shown.Add(slice);
			}
			return shown;
		}

		[BeginAction("radialmenu")]
		public void ShowRadialMenu()
		{
			if(General.Map == null || General.Editing.Mode == null) return;
			if(General.Actions.CurrentHasTrigger())
			{
				OpenRadialMenu(false);
				return;
			}
			OpenRingAfterDropdown(() => OpenRadialMenu(true));
		}

		// From a menu or the command palette: let the dropdown close and the display repaint so the backdrop snapshot is clean
		private void OpenRingAfterDropdown(System.Action open)
		{
			System.Windows.Forms.Timer delay = new System.Windows.Forms.Timer { Interval = 150 };
			delay.Tick += (s, e) =>
			{
				delay.Stop();
				delay.Dispose();
				if(General.Map == null || General.Editing.Mode == null) return;
				RedrawDisplay();
				Update();
				open();
			};
			delay.Start();
		}

		// fromcommand: opened without an input key, so the ring goes to the display centre
		private void OpenRadialMenu(bool fromcommand)
		{
			// Kept open on the view instead of a one-pick popup
			if(General.Settings.RadialMenuPinned && VisualCursorFree)
			{
				TogglePinnedRing(fromcommand);
				return;
			}

			object highlighted = General.Editing.Mode.HighlightedObject;
			RadialTargetKind kind = RadialMenuSettings.KindOf(highlighted);
			List<RadialSlice> shown = ShownRadialSlices(General.Settings.EffectiveRing(kind));
			if(shown.Count == 0)
			{
				DisplayStatus(StatusType.Warning, "Radial menu: nothing in the " + RadialMenuSettings.DisplayName(kind).ToLowerInvariant()
					+ " ring works in this mode (Preferences > Radial Menu).");
				return;
			}

			Point pointer = Cursor.Position;
			bool mouselook = (mouseinput != null);
			Rectangle displayrect = display.RectangleToScreen(display.ClientRectangle);
			Point centre = (mouselook || fromcommand || !displayrect.Contains(pointer)) ? CursorPopupForm.DisplayCentre() : pointer;
			// Read before the popup's ReleaseAllKeys forgets it; a release of it over a slice picks
			int trigger = fromcommand ? 0 : General.Actions.CurrentTrigger();

			// Holds the camera still until the posted pick has run; every path that posts nothing resumes here
			BreakExclusiveMouseInput();
			bool posted = false;
			try
			{
				// The pointer goes back as the ring closes, before ShowPopupDialog re-highlights the surface under it
				string pick = RadialMenuForm.Choose(kind, shown, centre, trigger, General.Settings.RadialMenuReleasePick, mouselook ? (Point?)null : pointer);
				if(pick != null)
				{
					// Posted, so the pick runs as its own user action rather than nested in this one
					BeginInvoke((MethodInvoker)(() => RunRadialPick(pick, highlighted, mouselook)));
					posted = true;
				}
			}
			finally
			{
				if(!posted) ResumeExclusiveMouseInput();
			}
		}

		private void RunRadialPick(string pick, object highlighted, bool mouselook)
		{
			try
			{
				if(General.Map == null || General.Editing.Mode == null) return;

				if(!mouselook)
				{
					RestoreDisplayPointer();
					if(!ReferenceEquals(General.Editing.Mode.HighlightedObject, highlighted))
					{
						DisplayStatus(StatusType.Warning, "Radial menu: the target changed, nothing was run.");
						return;
					}
				}

				string ilogprevious = InteractionLog.BeginAmbient("radial");
				InRadialPick = true;
				RadialPickMouseLook = mouselook;
				try { General.Actions.InvokeUserAction(pick); }
				finally
				{
					InRadialPick = false;
					InteractionLog.EndAmbient(ilogprevious);
				}
			}
			finally
			{
				ResumeExclusiveMouseInput();
			}
		}

		// A popup's MouseLeave cleared the mode's highlight and pointer; restore them where the pointer is
		private void RestoreDisplayPointer()
		{
			Point client = display.PointToClient(Cursor.Position);
			if(!display.ClientRectangle.Contains(client)) return;
			// On the quick menu strip the pointer counts as off the view, as outside it
			if(PointerOnLeavingGadget(client)) { mouseinside = true; return; }
			display_MouseEnter(display, EventArgs.Empty);
			display_MouseMove(display, new MouseEventArgs(MouseButtons.None, 0, client.X, client.Y, 0));

			// On a gadget that move went to it: the mode goes back to the last point it had
			Point? modepoint = GadgetModePoint(client);
			if(modepoint.HasValue && General.Map != null && General.Editing.Mode != null)
			{
				MouseEventArgs replay = new MouseEventArgs(MouseButtons.None, 0, modepoint.Value.X, modepoint.Value.Y, 0);
				General.Plugins.OnEditMouseMove(replay);
				General.Editing.Mode.OnMouseMove(replay);
			}
		}

		#endregion

		#region ================== Choice ring

		// Set while a radial pick's action runs: a choice ring it opens shows at once, with the menu's mouse look state
		private bool InRadialPick { get; set; }
		private bool RadialPickMouseLook { get; set; }

		// Before a popup's screen snapshot: a posted pick runs before the window repainted where the ring was
		internal void PrepareBackdrop()
		{
			if(!InRadialPick) return;
			RedrawDisplay();
			Update();
		}

		public void ShowChoiceRing(string centretext, IList<string> labels, Action<int> picked)
		{
			if(labels != null && labels.Count > RadialMenuSettings.MAX_SLICES)
				throw new ArgumentException("A choice ring takes at most " + RadialMenuSettings.MAX_SLICES + " labels.", "labels");
			if(General.Map == null || General.Editing.Mode == null || labels == null || labels.Count == 0 || picked == null) return;
			List<string> shown = new List<string>(labels);
			if(General.Actions.CurrentHasTrigger() || InRadialPick)
			{
				OpenChoiceRing(centretext, shown, picked, false);
				return;
			}
			Editing.EditMode mode = General.Editing.Mode;
			OpenRingAfterDropdown(() => { if(General.Editing.Mode == mode) OpenChoiceRing(centretext, shown, picked, true); });
		}

		// fromcommand: opened without an input key, so the ring goes to the display centre
		private void OpenChoiceRing(string centretext, List<string> labels, Action<int> picked, bool fromcommand)
		{
			bool inpick = InRadialPick;
			// The radial menu's break already dropped the mouse input object, so the field can't tell mouse look here
			bool mouselook = inpick ? RadialPickMouseLook : (mouseinput != null);

			Point pointer = Cursor.Position;
			Rectangle displayrect = display.RectangleToScreen(display.ClientRectangle);
			Point centre = (mouselook || fromcommand || !displayrect.Contains(pointer)) ? CursorPopupForm.DisplayCentre() : pointer;
			int trigger = (fromcommand || inpick) ? 0 : General.Actions.CurrentTrigger();
			int index = RadialMenuForm.ChooseIndex(centretext, labels, centre, trigger, General.Settings.RadialMenuReleasePick, mouselook ? (Point?)null : pointer);
			if(index < 0) return;
			if(!mouselook) RestoreDisplayPointer();
			picked(index);
		}

		#endregion
	}
}
