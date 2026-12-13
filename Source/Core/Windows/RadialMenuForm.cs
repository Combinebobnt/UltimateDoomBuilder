#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Controls;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// One ring of labelled wedges (the radial menu, or a choice ring of data): click a wedge, press its number or release the held opening input over it to pick; Escape or the centre cancels
	internal sealed class RadialMenuForm : CursorPopupForm
	{
		#region ================== Constants

		internal const string HELP_PAGE = "gzdb/features/all_modes/radial_menu.html";

		// A release of the opening input picks only after it was held this long with the ring shown
		internal const int HOLD_MS = 200;

		private const int WM_KEYDOWN = 0x100;
		private const int WM_KEYUP = 0x101;
		private const int WM_SYSKEYDOWN = 0x104;
		private const int WM_SYSKEYUP = 0x105;
		private const int WM_LBUTTONUP = 0x202;
		private const int WM_RBUTTONUP = 0x205;
		private const int WM_MBUTTONUP = 0x208;
		private const int WM_XBUTTONUP = 0x20C;

		#endregion

		#region ================== Release state

		// Watches for the first release of the opening input; a posted pick runs only if its token is still pending
		internal sealed class ReleaseState
		{
			private bool watching = true;
			private int pending;
			private int lasttoken;

			internal bool Watching { get { return watching; } }

			// The first release stops watching; returns the token to post, or 0 for no pick
			internal int OnRelease(bool picks)
			{
				if(!watching) return 0;
				watching = false;
				pending = picks ? ++lasttoken : 0;
				return pending;
			}

			// A trigger key-down after a release watches again; one while a pick is pending was an auto-repeat and drops it.
			// True when it is a new press, whose hold time starts now
			internal bool OnTriggerDown()
			{
				if(watching) return false;
				watching = true;
				if(pending == 0) return true;
				pending = 0;
				return false;
			}

			internal bool TakePending(int token)
			{
				if(token == 0 || token != pending) return false;
				pending = 0;
				return true;
			}
		}

		#endregion

		#region ================== Variables

		private readonly string centretext;
		private readonly List<string> labels;
		private readonly int innerradius;
		private readonly int trigger;
		private readonly bool releasepick;
		private readonly Point? returnto;
		private readonly ReleaseState release = new ReleaseState();
		private readonly Stopwatch shown = new Stopwatch();
		private Timer buttonpoll;
		private Bitmap backdrop;
		private int hover = -1;

		#endregion

		#region ================== Properties

		// The picked wedge, -1 when cancelled
		internal int PickIndex { get; private set; }

		#endregion

		#region ================== Constructor / Disposer

		// trigger: the key or mouse button that opened the menu (ActionManager.CurrentTrigger), 0 for none
		// returnto: where the pointer goes when the ring closes, set here so the display's re-highlight sees it
		internal RadialMenuForm(string centretext, IList<string> labels, Point centre, int trigger, bool releasepick, Point? returnto = null)
		{
			this.returnto = returnto;
			this.centretext = centretext;
			this.trigger = trigger;
			this.releasepick = releasepick;
			this.labels = new List<string>(labels);
			PickIndex = -1;
			Name = "RadialMenuForm";
			Text = "Radial menu";
			DoubleBuffered = true;
			HelpRequested += (s, e) => { General.ShowHelp(HELP_PAGE); e.Handled = true; };

			int outerradius = RadialMenuLayout.OuterRadius();
			innerradius = RadialMenuLayout.InnerRadius(outerradius);
			ClientSize = RadialMenuLayout.WindowSize(outerradius);
			Location = ClampToScreen(new Point(centre.X - Width / 2, centre.Y - Height / 2), Size, Screen.FromPoint(centre).WorkingArea);

			// Stands in for a round window: the display is frozen while the popup is up, so the snapshot stays true
			try
			{
				backdrop = new Bitmap(Width, Height);
				using(Graphics g = Graphics.FromImage(backdrop)) g.CopyFromScreen(Location, Point.Empty, Size);
			}
			catch(Exception e)
			{
				General.WriteLogLine("Radial menu: no screen snapshot for the backdrop (" + e.GetType().Name + ": " + e.Message + ")");
				if(backdrop != null) backdrop.Dispose();
				backdrop = null;
			}
		}

		protected override void Dispose(bool disposing)
		{
			if(disposing && buttonpoll != null)
			{
				buttonpoll.Dispose();
				buttonpoll = null;
			}
			if(disposing && backdrop != null)
			{
				backdrop.Dispose();
				backdrop = null;
			}
			base.Dispose(disposing);
		}

		#endregion

		#region ================== Methods

		// The slice's label, else its action's title, else the action name
		internal static string SliceLabel(RadialSlice slice)
		{
			if(!string.IsNullOrEmpty(slice.Label)) return slice.Label;
			string title = ProgramConfiguration.ActionTitle(slice.Action);
			return string.IsNullOrEmpty(title) ? slice.Action : title;
		}

		// The picked action's full name, or null when cancelled
		internal static string Choose(RadialTargetKind kind, IList<RadialSlice> slices, Point centre, int trigger, bool releasepick, Point? returnto = null)
		{
			List<string> labels = new List<string>();
			foreach(RadialSlice s in slices) labels.Add(SliceLabel(s));
			return ActionAt(slices, ChooseIndex(RadialMenuSettings.DisplayName(kind), labels, centre, trigger, releasepick, returnto));
		}

		// The picked label's index, or -1 when cancelled
		internal static int ChooseIndex(string centretext, IList<string> labels, Point centre, int trigger, bool releasepick, Point? returnto = null)
		{
			using(RadialMenuForm form = new RadialMenuForm(centretext, labels, centre, trigger, releasepick, returnto))
				return form.ShowPopup() == DialogResult.OK ? form.PickIndex : -1;
		}

		internal static string ActionAt(IList<RadialSlice> slices, int index)
		{
			return (index >= 0 && index < slices.Count) ? slices[index].Action : null;
		}

		// True when the message is the release of the trigger key or mouse button
		internal static bool IsTriggerRelease(int trigger, int msg, IntPtr wparam)
		{
			if(trigger == 0) return false;
			switch(msg)
			{
				case WM_KEYUP: case WM_SYSKEYUP: return (int)(wparam.ToInt64() & 0xFFFF) == trigger && !IsMouseTrigger(trigger);
				case WM_LBUTTONUP: return trigger == (int)Keys.LButton;
				case WM_RBUTTONUP: return trigger == (int)Keys.RButton;
				case WM_MBUTTONUP: return trigger == (int)Keys.MButton;
				case WM_XBUTTONUP:
					int x = (int)((wparam.ToInt64() >> 16) & 0xFFFF);
					return (x == 1 && trigger == (int)Keys.XButton1) || (x == 2 && trigger == (int)Keys.XButton2);
			}
			return false;
		}

		internal static bool IsTriggerDown(int trigger, int msg, IntPtr wparam)
		{
			return trigger != 0 && !IsMouseTrigger(trigger) && (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN) && (int)(wparam.ToInt64() & 0xFFFF) == trigger;
		}

		internal static bool ReleasePicks(bool enabled, long heldms, int slice)
		{
			return enabled && heldms >= HOLD_MS && slice >= 0;
		}

		private static bool IsMouseTrigger(int trigger)
		{
			return trigger == (int)Keys.LButton || trigger == (int)Keys.RButton || trigger == (int)Keys.MButton
				|| trigger == (int)Keys.XButton1 || trigger == (int)Keys.XButton2;
		}

		private static MouseButtons TriggerButton(int trigger)
		{
			switch(trigger)
			{
				case (int)Keys.LButton: return MouseButtons.Left;
				case (int)Keys.RButton: return MouseButtons.Right;
				case (int)Keys.MButton: return MouseButtons.Middle;
				case (int)Keys.XButton1: return MouseButtons.XButton1;
				case (int)Keys.XButton2: return MouseButtons.XButton2;
			}
			return MouseButtons.None;
		}

		private Point RingCentre { get { return new Point(ClientSize.Width / 2, ClientSize.Height / 2); } }

		private int SliceAtCursor() { return RadialMenuLayout.SliceAt(RingCentre, PointToClient(Cursor.Position), labels.Count, innerradius); }

		private void PickSlice(int index)
		{
			if(!Ready || index < 0 || index >= labels.Count || DialogResult == DialogResult.OK) return;
			PickIndex = index;
			DialogResult = DialogResult.OK;
			Close();
		}

		private void SetHover(int index)
		{
			if(index == hover) return;
			hover = index;
			Invalidate();
		}

		#endregion

		#region ================== Events

		protected override void OnShown(EventArgs e)
		{
			base.OnShown(e);
			Cursor.Position = PointToScreen(RingCentre);
			shown.Start();
			if(TriggerButton(trigger) != MouseButtons.None)
			{
				// A button-up outside the popup may go to no window that the filter sees, so the button state is polled too
				buttonpoll = new Timer { Interval = 30 };
				buttonpoll.Tick += (s, a) => PollTriggerButton();
				buttonpoll.Start();
			}
		}

		protected override void OnPopupClosed()
		{
			if(buttonpoll != null) buttonpoll.Stop();
			if(returnto.HasValue && !LostFocusCancel) Cursor.Position = returnto.Value;
			base.OnPopupClosed();
		}

		private void PollTriggerButton()
		{
			if(!Ready || !release.Watching) { buttonpoll.Stop(); return; }
			if((Control.MouseButtons & TriggerButton(trigger)) != 0) SetHover(SliceAtCursor());
			else HandleTriggerRelease();
		}

		protected override void ObserveMessage(ref Message m)
		{
			if(trigger == 0) return;
			if(IsTriggerDown(trigger, m.Msg, m.WParam)) { if(release.OnTriggerDown()) shown.Restart(); return; }
			if(release.Watching && IsTriggerRelease(trigger, m.Msg, m.WParam)) HandleTriggerRelease();
		}

		private void HandleTriggerRelease()
		{
			int index = SliceAtCursor();
			int token = release.OnRelease(ReleasePicks(releasepick, shown.ElapsedMilliseconds, index));
			// Posted, so the key-up still reaches ShowPopupDialog's release watch before the popup closes
			if(token != 0) BeginInvoke((MethodInvoker)(() => { if(release.TakePending(token)) PickSlice(index); }));
		}

		protected override void OnPaintBackground(PaintEventArgs e)
		{
			if(backdrop != null) e.Graphics.DrawImageUnscaled(backdrop, 0, 0);
			else
			{
				using(SolidBrush brush = new SolidBrush(UITheme.Semantic(SystemColors.Control, p => p.Colors[KnownColor.Control])))
					e.Graphics.FillRectangle(brush, ClientRectangle);
			}
		}

		protected override void OnPaint(PaintEventArgs e)
		{
			base.OnPaint(e);
			RadialMenuLayout.Draw(e.Graphics, ClientRectangle, labels, hover, centretext, Font);
		}

		protected override void OnMouseMove(MouseEventArgs e)
		{
			base.OnMouseMove(e);
			SetHover(RadialMenuLayout.SliceAt(RingCentre, e.Location, labels.Count, innerradius));
		}

		protected override void OnMouseLeave(EventArgs e)
		{
			base.OnMouseLeave(e);
			SetHover(-1);
		}

		protected override void OnMouseDown(MouseEventArgs e)
		{
			base.OnMouseDown(e);
			NotePress(e.Button);
		}

		protected override void OnMouseUp(MouseEventArgs e)
		{
			base.OnMouseUp(e);
			// The release of a mouse button that opened the menu was pressed elsewhere: ignore it
			if(!TakeMatchedRelease(e.Button)) return;
			int index = RadialMenuLayout.SliceAt(RingCentre, e.Location, labels.Count, innerradius);
			if(index < 0) Cancel();
			else PickSlice(index);
		}

		protected override bool ProcessPopupKey(Keys keyData)
		{
			// The opening key's auto-repeat while it is held for a release pick must not pick by number or Enter
			if(trigger != 0 && (int)(keyData & Keys.KeyCode) == trigger) return true;
			if(keyData >= Keys.D1 && keyData <= Keys.D9) { PickSlice(keyData - Keys.D1); return true; }
			if(keyData >= Keys.NumPad1 && keyData <= Keys.NumPad9) { PickSlice(keyData - Keys.NumPad1); return true; }
			if(keyData == Keys.D0 || keyData == Keys.NumPad0) { PickSlice(9); return true; }
			if(keyData == Keys.Enter) { PickSlice(hover); return true; }
			return false;
		}

		#endregion
	}
}
