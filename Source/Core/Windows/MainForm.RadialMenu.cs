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

			// From a menu or the command palette: let the dropdown close and the display repaint so the backdrop snapshot is clean
			System.Windows.Forms.Timer delay = new System.Windows.Forms.Timer { Interval = 150 };
			delay.Tick += (s, e) =>
			{
				delay.Stop();
				delay.Dispose();
				if(General.Map == null || General.Editing.Mode == null) return;
				RedrawDisplay();
				Update();
				OpenRadialMenu(true);
			};
			delay.Start();
		}

		// fromcommand: opened without an input key, so the ring goes to the display centre
		private void OpenRadialMenu(bool fromcommand)
		{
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
				string pick = RadialMenuForm.Choose(kind, shown, centre, trigger, General.Settings.RadialMenuReleasePick);
				if(!mouselook) Cursor.Position = pointer;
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

				// The popup's MouseLeave cleared the mode's highlight and pointer; restore them where the pointer is
				if(!mouselook)
				{
					Point client = display.PointToClient(Cursor.Position);
					if(display.ClientRectangle.Contains(client))
					{
						display_MouseEnter(display, EventArgs.Empty);
						display_MouseMove(display, new MouseEventArgs(MouseButtons.None, 0, client.X, client.Y, 0));
					}
					if(!ReferenceEquals(General.Editing.Mode.HighlightedObject, highlighted))
					{
						DisplayStatus(StatusType.Warning, "Radial menu: the target changed, nothing was run.");
						return;
					}
				}

				string ilogprevious = InteractionLog.BeginAmbient("radial");
				try { General.Actions.InvokeUserAction(pick); }
				finally { InteractionLog.EndAmbient(ilogprevious); }
			}
			finally
			{
				ResumeExclusiveMouseInput();
			}
		}

		#endregion
	}
}
