#region ================== Namespaces

using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.VisualModes;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	partial class MainForm
	{
		#region ================== Visual mode gadgets

		private readonly VisualGadgetHost visualgadgets = new VisualGadgetHost();
		// The quick menu strip drawn over the view; made with the strip
		private QuickMenuOverlay quickoverlay;
		// Above zero while held actions end without their key's release (ReleaseAllKeys, a modifier change): those ends never pick
		private int ForcedEndDepth { get; set; }
		// The Radial Menu key press that opened or moved the pinned ring, for its release pick
		private bool pinnedmenupress;
		private readonly Stopwatch pinnedmenuheld = new Stopwatch();

		internal VisualGadgetHost VisualGadgets { get { return visualgadgets; } }

		// In mouse look only a gadget's held press still routes, for its release; a persistent gadget stays up there
		private bool GadgetRouting
		{
			get
			{
				return General.Map != null && General.Editing.Mode is VisualMode && visualgadgets.Active
					&& (VisualCursorFree || visualgadgets.HoldsPress(Control.MouseButtons));
			}
		}

		private bool RouteGadgetDown(MouseEventArgs e) { return GadgetRouting && visualgadgets.MouseDown(e.Button, e.Location); }

		private bool RouteGadgetUp(MouseEventArgs e) { return GadgetRouting && visualgadgets.MouseUp(e.Button, e.Location); }

		private bool InForcedEnd { get { return ForcedEndDepth > 0; } }

		private void UpdateModifiersForcedEnd(int mod)
		{
			ForcedEndDepth++;
			try { General.Actions.UpdateModifiers(mod); }
			finally { ForcedEndDepth--; }
		}

		private bool RouteGadgetMove(MouseEventArgs e)
		{
			if(GadgetRouting) return visualgadgets.MouseMove(e.Location, e.Button);
			// Every point the mode gets is remembered, so a ring opened later replays the point its target came from
			if(General.Map != null && General.Editing.Mode is VisualMode) visualgadgets.NoteModePoint(e.Location);
			return false;
		}

		private bool RouteGadgetClick(MouseEventArgs e) { return GadgetRouting && visualgadgets.SwallowClick(e.Button); }

		private void RouteGadgetLeave()
		{
			if(General.Map == null || !(General.Editing.Mode is VisualMode)) return;
			Point pointer = display.PointToClient(Cursor.Position);
			visualgadgets.MouseLeave(display.ClientRectangle.Contains(pointer) ? pointer : (Point?)null);
		}

		private bool PointerOnLeavingGadget(Point client)
		{
			if(!GadgetRouting) return false;
			VisualGadget over = visualgadgets.At(client);
			return over != null && over.LeavesView;
		}

		// The mode's point when the pointer is on a gadget and the mode had one before it got there
		private Point? GadgetModePoint(Point client)
		{
			if(!GadgetRouting || visualgadgets.At(client) == null) return null;
			return visualgadgets.ModePoint;
		}

		// Called by Visual mode after the cursor was unlocked or relocked
		internal void OnVisualCursorUnlockChanged(bool unlocked)
		{
			// An unlock aims at the crosshair until the pointer moves
			if(unlocked) visualgadgets.ForgetModePoint();
			else visualgadgets.HideTransient();
		}

		// Once, from the constructor after the strip is made: the mode's leave and return for gadgets that count as off the
		// view, and the strip's overlay
		private void SetupVisualGadgets()
		{
			visualgadgets.ModeLeft += GadgetModeLeft;
			visualgadgets.ModeReturned += GadgetModeReturned;
			quickoverlay = new QuickMenuOverlay(quickmenu, () => General.Editing != null ? General.Editing.Mode : null,
				() => PopupBackdrop.Alpha(General.Settings != null ? General.Settings.GadgetOpacity : 100),
				ShowQuickOverlayHint, ClearQuickOverlayHint);
			quickmenu.SectionsLayoutRequested += (sender, e) => { if(visualgadgets.IsShown(quickoverlay)) quickoverlay.Relayout(display.ClientSize); };
		}

		private void ShowQuickOverlayHint(string hint) { DisplayStatus(StatusType.Info, hint); }

		// Only while the status bar still shows that hint: a newer message stays
		private void ClearQuickOverlayHint(string hint)
		{
			if(ShouldClearHint(hint, status.message)) DisplayReady();
		}

		// shown: the status bar's message, without the selection info the label puts before it
		internal static bool ShouldClearHint(string hint, string shown)
		{
			return !string.IsNullOrEmpty(hint) && hint == shown;
		}

		private void GadgetModeLeft()
		{
			if(General.Map != null && mouseinput == null && General.Editing.Mode != null)
			{
				General.Plugins.OnEditMouseLeave(EventArgs.Empty);
				General.Editing.Mode.OnMouseLeave(EventArgs.Empty);
			}
			SetCursor(Cursors.Default);
		}

		private void GadgetModeReturned()
		{
			if(General.Map == null || mouseinput != null || General.Editing.Mode == null) return;
			General.Plugins.OnEditMouseEnter(EventArgs.Empty);
			General.Editing.Mode.OnMouseEnter(EventArgs.Empty);
		}

		// The wheel over a gadget that takes it; true when it did, so the mode's wheel bindings don't run
		private bool RouteGadgetWheel(MouseEventArgs e)
		{
			if(!GadgetRouting) return false;
			Point pointer = display.PointToClient(Cursor.Position);
			if(!display.ClientRectangle.Contains(pointer)) return false;
			return visualgadgets.MouseWheel(pointer, e.Delta);
		}

		// Called by Visual mode right after an unlock: with the setting on, the ring opens too
		internal void OpenRadialMenuOnUnlock()
		{
			// The pointer-stall resume unlocks with the pointer outside the view
			if(!General.Settings.RadialMenuOnUnlock || suppressstopwarp || !VisualCursorFree) return;
			if(!display.ClientRectangle.Contains(display.PointToClient(Cursor.Position))) return;
			if(General.Actions.CurrentHasTrigger())
			{
				OpenRadialMenu(false);
				return;
			}
			Editing.EditMode mode = General.Editing.Mode;
			OpenRingAfterDropdown(() => { if(General.Editing.Mode == mode && VisualCursorFree) OpenRadialMenu(true); });
		}

		// The Radial Menu key or command with the cursor unlocked and the ring kept open: show it, move it to the pointer,
		// or close it when the pointer is already on it
		private void TogglePinnedRing(bool fromcommand)
		{
			Point pointer = display.PointToClient(Cursor.Position);
			bool inview = display.ClientRectangle.Contains(pointer);
			PinnedRadialRing ring = visualgadgets.Find<PinnedRadialRing>();
			pinnedmenupress = false;
			if(ring != null && !fromcommand && inview && ring.HitTest(pointer))
			{
				visualgadgets.Hide(ring);
				return;
			}

			Point centre = (fromcommand || !inview) ? new Point(display.ClientSize.Width / 2, display.ClientSize.Height / 2) : pointer;
			ShowPinnedRing(centre);
			Actions.Action current = General.Actions.Current;
			if(!fromcommand && current != null && current.Name == RADIAL_MENU_ACTION)
			{
				pinnedmenupress = true;
				pinnedmenuheld.Restart();
			}
		}

		private void ShowPinnedRing(Point centre)
		{
			PinnedRadialRing ring = visualgadgets.Find<PinnedRadialRing>();
			if(ring == null)
			{
				ring = new PinnedRadialRing(centre, RadialMenuLayout.OuterRadius(), Control.DefaultFont,
					kind => ShownRadialSlices(General.Settings.EffectiveRing(kind)),
					() => (General.Editing.Mode != null) ? General.Editing.Mode.HighlightedObject : null,
					(action, target) => RunPinnedPick(action, target, false),
					() => { PinnedRadialRing shown = visualgadgets.Find<PinnedRadialRing>(); if(shown != null) visualgadgets.Hide(shown); },
					kind => DisplayStatus(StatusType.Warning, "Radial menu: nothing in the " + RadialMenuSettings.DisplayName(kind).ToLowerInvariant()
						+ " ring works in this mode (Preferences > Radial Menu)."));
			}
			visualgadgets.OnDisplayResize(display.ClientSize);
			visualgadgets.Show(ring);
			ring.MoveTo(centre, display.ClientSize);
			ring.Refresh(General.Editing.Mode.HighlightedObject);
		}

		// A pinned ring's slice runs as the popup ring's pick does: posted, between a mouse break and its resume
		private void RunPinnedPick(string action, object highlighted, bool relockafter)
		{
			BreakExclusiveMouseInput();
			try
			{
				BeginInvoke((MethodInvoker)(() =>
				{
					try { RunRadialPick(action, highlighted, false); }
					finally { if(relockafter && VisualCursorFree) General.Actions.InvokeAction("builder_unlockcursor"); }
				}));
			}
			catch
			{
				ResumeExclusiveMouseInput();
				throw;
			}
		}

		// A held key let go over a pinned slice: true when that slice was posted to run.
		// Only a real release picks: never a forced end (ReleaseAllKeys, a modifier change), nor during a radial pick
		internal bool PinnedReleasePick(bool relockafter)
		{
			if(InForcedEnd || InRadialPick || !General.Settings.RadialMenuReleasePick) return false;
			PinnedRadialRing ring = visualgadgets.Find<PinnedRadialRing>();
			if(ring == null || !VisualCursorFree) return false;
			string action = ring.TakeReleaseSlice();
			if(action == null) return false;
			RunPinnedPick(action, ring.Highlighted, relockafter);
			return true;
		}

		// The Radial Menu key held and let go over a slice of the ring it opened or moved; the ring stays
		[EndAction("radialmenu")]
		public void EndRadialMenu()
		{
			bool mine = pinnedmenupress;
			pinnedmenupress = false;
			if(!mine || pinnedmenuheld.ElapsedMilliseconds < RadialMenuForm.HOLD_MS) return;
			PinnedReleasePick(false);
		}

		#endregion
	}
}
