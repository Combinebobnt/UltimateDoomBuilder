#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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

		// Gadgets take the mouse only with the cursor free; a persistent gadget stays drawn in mouse look (relock drops held presses)
		private bool GadgetRouting
		{
			get { return General.Map != null && General.Editing.Mode is VisualMode && visualgadgets.Active && VisualCursorFree; }
		}

		private bool RouteGadgetDown(MouseEventArgs e) { return GadgetRouting && visualgadgets.MouseDown(e.Button, e.Location, Control.MouseButtons); }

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
			if(unlocked)
			{
				visualgadgets.ForgetModePoint();
				return;
			}
			bool stripwasshown = stripunlockshown;
			stripunlockshown = false;
			visualgadgets.HideTransient();
			if(stripwasshown) UpdateQuickMenu();
		}

		// Once, from the constructor after the strip is made: the mode's leave and return for gadgets that count as off the
		// view, and the strip's overlay
		private void SetupVisualGadgets()
		{
			visualgadgets.ModeLeft += GadgetModeLeft;
			visualgadgets.ModeReturned += GadgetModeReturned;
			quickoverlay = new QuickMenuOverlay(quickmenu, () => General.Editing != null ? General.Editing.Mode : null,
				() => PopupBackdrop.Alpha(General.Settings != null ? General.Settings.GadgetOpacity : 100),
				ShowQuickOverlayHint, ClearQuickOverlayHint, visualgadgets.EdgeChanged, QuickOverlayPlace, QuickOverlayMoved);
			unlockgadgets = new List<UnlockGadget>
			{
				new UnlockGadget("ring", "Radial ring", "Z unlocks the cursor and shows the radial ring in one press", GadgetSlot.Pointer, ShowUnlockRing),
				new UnlockGadget("strip", "Quick menu strip",
					"Z unlocks the cursor and draws the quick menu strip over the view, at the place set in Preferences, until Z or Escape",
					// Its slot only orders the show: the strip places itself (QuickMenuOverlay.Slot)
					GadgetSlot.BottomEdge, ShowUnlockStrip),
			};
			quickmenu.SectionsLayoutRequested += (sender, e) => { if(visualgadgets.IsShown(quickoverlay)) quickoverlay.Relayout(display.ClientSize); };
		}

		private QuickMenuPlace QuickOverlayPlace()
		{
			PinnedRadialRing ring = visualgadgets.Find<PinnedRadialRing>();
			if(General.Settings == null) return new QuickMenuPlace(QuickMenuPosition.UnderRing, QuickMenuOverlay.DEFAULT_CUSTOM, null);
			return new QuickMenuPlace(General.Settings.QuickMenuPosition, General.Settings.QuickMenuCustom, ring != null ? ring.Centre : (Point?)null);
		}

		// A grip drag ended: the strip stays where it was dropped. During a hide the strip is already off the host
		private void QuickOverlayMoved(PointF fractions)
		{
			if(General.Settings == null) return;
			General.Settings.QuickMenuCustom = fractions;
			General.Settings.QuickMenuPosition = QuickMenuPosition.Custom;
			if(visualgadgets.IsShown(quickoverlay)) quickoverlay.Relayout(display.ClientSize);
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

		// A gadget Unlock Cursor can show (Preferences > Radial Menu, "Unlock Cursor shows"): a new one is one row here
		internal sealed class UnlockGadget
		{
			internal string Id { get; private set; }
			internal string Title { get; private set; }
			internal string Tooltip { get; private set; }
			internal GadgetSlot Slot { get; private set; }
			internal System.Action Show { get; private set; }

			internal UnlockGadget(string id, string title, string tooltip, GadgetSlot slot, System.Action show)
			{
				Id = id;
				Title = title;
				Tooltip = tooltip;
				Slot = slot;
				Show = show;
			}
		}

		// In display order
		private List<UnlockGadget> unlockgadgets = new List<UnlockGadget>();
		internal IList<UnlockGadget> UnlockGadgets { get { return unlockgadgets.AsReadOnly(); } }

		// Called by Visual mode right after an unlock: shows the ticked gadgets, edge ones first so pointer ones are
		// placed clear of a bottom-edge strip
		internal void ShowUnlockGadgets()
		{
			if(stripunlockshown)
			{
				stripunlockshown = false;
				UpdateQuickMenu();
			}
			// The pointer-stall resume unlocks with the pointer outside the view
			if(suppressstopwarp || !VisualCursorFree) return;
			if(!display.ClientRectangle.Contains(display.PointToClient(Cursor.Position))) return;
			foreach(UnlockGadget gadget in unlockgadgets.OrderBy(g => g.Slot == GadgetSlot.Pointer ? 1 : 0))
				if(General.Settings.UnlockShows(gadget.Id)) gadget.Show();
		}

		// Up until the relock, even when already pinned, so unpinning while unlocked keeps it
		private void ShowUnlockStrip()
		{
			stripunlockshown = true;
			UpdateQuickMenu();
		}

		private void ShowUnlockRing()
		{
			// A popup ring's backdrop is a snapshot of the last frame, which must already have the strip
			if(stripunlockshown && visualgadgets.IsShown(quickoverlay)) General.Interface.RedrawDisplay();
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
			ring.MoveTo(centre, visualgadgets.FreeArea(display.ClientSize));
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
