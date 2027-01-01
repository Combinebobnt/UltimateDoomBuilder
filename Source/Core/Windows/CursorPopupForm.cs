#region ================== Namespaces

using System;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Config;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Borderless popup opened at the cursor or crosshair through IMainForm.ShowPopupDialog.
	// Escape, losing focus or a click outside it cancels.
	public class CursorPopupForm : Form, IMessageFilter
	{
		#region ================== Constants

		// Half the 64px crosshair texture plus a small gap
		public const int CrosshairClearance = 40;

		private const int WM_LBUTTONDOWN = 0x201;
		private const int WM_RBUTTONDOWN = 0x204;
		private const int WM_MBUTTONDOWN = 0x207;
		private const int WM_NCLBUTTONDOWN = 0xA1;

		#endregion

		#region ================== Variables

		private bool ready;
		private MouseButtons pressed;

		#endregion

		#region ================== Properties

		protected bool Ready { get { return ready; } }

		// The screen under the popup, captured in ShowPopup when WantsBackdrop; null otherwise or when the copy failed
		protected PopupBackdrop Backdrop { get; private set; }

		protected virtual bool WantsBackdrop { get { return General.Settings != null && General.Settings.GadgetOpacity < ProgramConfiguration.MAX_OPACITY; } }

		// Screen area to capture: every place the popup can be while it is shown
		protected virtual Rectangle BackdropArea { get { return Bounds; } }

		#endregion

		#region ================== Constructor / Disposer

		public CursorPopupForm()
		{
			AutoScaleMode = AutoScaleMode.None;
			FormBorderStyle = FormBorderStyle.None;
			ShowInTaskbar = false;
			StartPosition = FormStartPosition.Manual;
			KeyPreview = true;
		}

		protected override void Dispose(bool disposing)
		{
			if(disposing)
			{
				Application.RemoveMessageFilter(this);
				if(Backdrop != null) Backdrop.Dispose();
				Backdrop = null;
			}
			base.Dispose(disposing);
		}

		#endregion

		#region ================== Placement

		// Below the crosshair, else above it, else centered on it; always clamped to the screen
		public static Point VisualLocation(Point center, Size size, Rectangle screen)
		{
			int y;
			if(center.Y + CrosshairClearance + size.Height <= screen.Bottom) y = center.Y + CrosshairClearance;
			else if(center.Y - CrosshairClearance - size.Height >= screen.Top) y = center.Y - CrosshairClearance - size.Height;
			else y = center.Y - size.Height / 2;
			return ClampToScreen(new Point(center.X - size.Width / 2, y), size, screen);
		}

		public static Point ClampToScreen(Point location, Size size, Rectangle screen)
		{
			return new Point(Math.Max(screen.Left, Math.Min(location.X, screen.Right - size.Width)),
				Math.Max(screen.Top, Math.Min(location.Y, screen.Bottom - size.Height)));
		}

		// The editor display's client centre in screen coordinates
		public static Point DisplayCentre()
		{
			Rectangle display = General.Interface.Display.RectangleToScreen(General.Interface.Display.ClientRectangle);
			return new Point(display.Left + display.Width / 2, display.Top + display.Height / 2);
		}

		#endregion

		#region ================== Methods

		public DialogResult ShowPopup()
		{
			if(WantsBackdrop)
			{
				if(General.MainWindow != null) General.MainWindow.PrepareBackdrop();
				Backdrop = PopupBackdrop.Capture(BackdropArea, Text);
			}
			return General.Interface.ShowPopupDialog(this);
		}

		protected void Cancel()
		{
			if(!ready || IsDisposed || DialogResult == DialogResult.OK) return;
			DialogResult = DialogResult.Cancel;
			Close();
		}

		// True when the click targets a window the popup owns (e.g. its own context menu)
		protected virtual bool OwnsInput(IntPtr hwnd) { return false; }

		// Runs on close once cancelling is off, before the message filter is removed
		protected virtual void OnPopupClosed() { }

		// Sees every message the thread's filter gets while ready, for any window; must not close the popup itself
		protected virtual void ObserveMessage(ref Message m) { }

		// Popup-specific keys, after F1 and Escape; true when handled
		protected virtual bool ProcessPopupKey(Keys keyData) { return false; }

		// Call from a subclass's OnMouseDown; a mouse-up acts only after a press inside the popup
		protected void NotePress(MouseButtons button) { pressed |= button; }

		protected bool TakeMatchedRelease(MouseButtons button)
		{
			bool matched = (pressed & button) != 0;
			pressed &= ~button;
			return matched;
		}

		public static bool ShouldCancelOutsideClick(Rectangle popupbounds, Point cursor, bool ownedinput)
		{
			return !ownedinput && !popupbounds.Contains(cursor);
		}

		#endregion

		#region ================== Events

		protected override void OnShown(EventArgs e)
		{
			base.OnShown(e);
			ready = true;
			Application.AddMessageFilter(this);
		}

		protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); LostFocusCancel = true; Cancel(); }

		// Closed because another window took focus: never warp the pointer then
		protected bool LostFocusCancel { get; private set; }

		protected override void WndProc(ref Message m)
		{
			MonoHelpKey.NoteMessage(this, ref m);
			base.WndProc(ref m);
		}

		protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
		{
			if(MonoHelpKey.ShouldRaise(this, keyData)) OnHelpRequested(new HelpEventArgs(MousePosition));
			if(keyData == Keys.Escape) { Cancel(); return true; }
			if(ProcessPopupKey(keyData)) return true;
			return base.ProcessCmdKey(ref msg, keyData);
		}

		public bool PreFilterMessage(ref Message message)
		{
			if(ready) ObserveMessage(ref message);
			if(!ready || !(message.Msg == WM_LBUTTONDOWN || message.Msg == WM_RBUTTONDOWN || message.Msg == WM_MBUTTONDOWN || message.Msg == WM_NCLBUTTONDOWN)
				|| !ShouldCancelOutsideClick(Bounds, Cursor.Position, OwnsInput(message.HWnd))) return false;
			// Swallow the cancelling click so it doesn't also act on the map
			Cancel();
			return true;
		}

		protected override void OnFormClosed(FormClosedEventArgs e)
		{
			ready = false;
			OnPopupClosed();
			Application.RemoveMessageFilter(this);
			base.OnFormClosed(e);
		}

		#endregion
	}
}
