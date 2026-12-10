using System;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Windows;

namespace CodeImp.DoomBuilder.BuilderModes
{
	internal partial class TexturePaletteForm : Form, IMessageFilter
	{
		private bool ready;
		private readonly bool visual;
		private readonly Point cursororigin;
		internal TextureHistoryClickEventArgs Pick { get; private set; }

		internal TexturePaletteForm(bool showtextures, bool showflats, bool visual)
		{
			InitializeComponent();
			HelpRequested += (s, e) => { General.ShowHelp("gzdb/features/all_modes/texture_palette.html"); e.Handled = true; };
			this.visual = visual;
			cursororigin = Cursor.Position;
			view.SetEntries(General.Map.TextureHistory, showtextures, showflats);
			view.EntryClicked += (sender, e) =>
			{
				Pick = e;
				DialogResult = DialogResult.OK;
				Close();
			};
			view.MouseUp += (sender, e) => Cancel();
			if(view.EntryCount == 0)
			{
				var empty = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
					Text = General.Map.TextureHistory.Capacity == 0 ? TexturePalette.RECENT_DISABLED_TEXT : "No recent textures.\nChoose or copy a texture first." };
				empty.MouseUp += (sender, e) => Cancel();
				view.Visible = false;
				Controls.Add(empty);
				empty.BringToFront();
			}
			Size preferred = view.EntryCount == 0 ? new Size(280, 100) : view.GetPaletteSize(6);
			Rectangle display = General.Interface.Display.RectangleToScreen(General.Interface.Display.ClientRectangle);
			Point origin = visual ? new Point(display.Left + display.Width / 2, display.Top + display.Height / 2) : cursororigin;
			Rectangle screen = Screen.FromPoint(origin).WorkingArea;
			ClientSize = new Size(Math.Min(screen.Width, preferred.Width + Padding.Horizontal), Math.Min(screen.Height, preferred.Height + Padding.Vertical));
			Location = visual ? VisualLocation(origin, Size, screen)
				: new Point(Math.Max(screen.Left, Math.Min(origin.X, screen.Right - Width)), Math.Max(screen.Top, Math.Min(origin.Y, screen.Bottom - Height)));
		}

		// Half the 64px crosshair texture plus a small gap
		internal const int CrosshairClearance = 40;

		// Below the crosshair, else above it, else centered on it; always clamped to the screen
		internal static Point VisualLocation(Point center, Size size, Rectangle screen)
		{
			int y;
			if(center.Y + CrosshairClearance + size.Height <= screen.Bottom) y = center.Y + CrosshairClearance;
			else if(center.Y - CrosshairClearance - size.Height >= screen.Top) y = center.Y - CrosshairClearance - size.Height;
			else y = center.Y - size.Height / 2;
			int x = center.X - size.Width / 2;
			return new Point(Math.Max(screen.Left, Math.Min(x, screen.Right - size.Width)), Math.Max(screen.Top, Math.Min(y, screen.Bottom - size.Height)));
		}

		internal static TextureHistoryClickEventArgs Choose(bool showtextures, bool showflats, bool visual)
		{
			using(TexturePaletteForm form = new TexturePaletteForm(showtextures, showflats, visual))
				return General.Interface.ShowPopupDialog(form) == DialogResult.OK ? form.Pick : null;
		}

		protected override void OnShown(EventArgs e)
		{
			base.OnShown(e);
			ready = true;
			Application.AddMessageFilter(this);
			if(view.EntryCount > 0)
			{
				if(visual) Cursor.Position = view.PointToScreen(view.FirstEntryLocation);
				else
				{
					Point offset = PointToClient(view.PointToScreen(view.FirstEntryLocation));
					Rectangle screen = Screen.FromPoint(cursororigin).WorkingArea;
					Location = new Point(Math.Max(screen.Left, Math.Min(cursororigin.X - offset.X, screen.Right - Width)),
						Math.Max(screen.Top, Math.Min(cursororigin.Y - offset.Y, screen.Bottom - Height)));
				}
			}
		}

		private void Cancel()
		{
			if(!ready || IsDisposed || DialogResult == DialogResult.OK) return;
			DialogResult = DialogResult.Cancel;
			Close();
		}

		protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Cancel(); }
		protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Cancel(); }

		protected override void WndProc(ref Message m)
		{
			MonoHelpKey.NoteMessage(this, ref m);
			base.WndProc(ref m);
		}

		protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
		{
			if(MonoHelpKey.ShouldRaise(this, keyData)) OnHelpRequested(new HelpEventArgs(MousePosition));
			if(keyData == Keys.Escape) { Cancel(); return true; }
			if(keyData >= Keys.D1 && keyData <= Keys.D9 && view.PickEntry((int)keyData - (int)Keys.D1, MouseButtons.Left)) return true;
			return base.ProcessCmdKey(ref msg, keyData);
		}

		public bool PreFilterMessage(ref Message message)
		{
			if(!ready || !(message.Msg == 0x201 || message.Msg == 0x204 || message.Msg == 0x207 || message.Msg == 0xA1)
				|| !ShouldCancelOutsideClick(Bounds, Cursor.Position, view.OwnsContextMenuInput(message.HWnd))) return false;
			// Swallow the cancelling click so it doesn't also act on the map
			Cancel();
			return true;
		}

		internal static bool ShouldCancelOutsideClick(Rectangle palettebounds, Point cursor, bool ownedmenuinput)
		{
			return !ownedmenuinput && !palettebounds.Contains(cursor);
		}

		protected override void OnFormClosed(FormClosedEventArgs e)
		{
			ready = false;
			view.CloseContextMenu();
			Application.RemoveMessageFilter(this);
			base.OnFormClosed(e);
		}
	}
}
