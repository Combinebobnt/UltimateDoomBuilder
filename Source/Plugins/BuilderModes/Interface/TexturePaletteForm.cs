using System;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Windows;

namespace CodeImp.DoomBuilder.BuilderModes
{
	// Pointer: 2D modes. Crosshair: Visual mode in mouse look. FreePointer: Visual mode, cursor unlocked over the view
	internal enum PaletteAnchor { Pointer, Crosshair, FreePointer }

	internal partial class TexturePaletteForm : CursorPopupForm
	{
		private readonly PaletteAnchor anchor;
		private readonly Point cursororigin;
		internal TextureHistoryClickEventArgs Pick { get; private set; }

		internal TexturePaletteForm(bool showtextures, bool showflats, PaletteAnchor anchor)
		{
			InitializeComponent();
			HelpRequested += (s, e) => { General.ShowHelp("gzdb/features/all_modes/texture_palette.html"); e.Handled = true; };
			this.anchor = anchor;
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
				var empty = new BackdropLabel(this) { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
					Text = General.Map.TextureHistory.Capacity == 0 ? TexturePalette.RECENT_DISABLED_TEXT : "No recent textures.\nChoose or copy a texture first." };
				empty.MouseUp += (sender, e) => Cancel();
				view.Visible = false;
				Controls.Add(empty);
				empty.BringToFront();
			}
			Size preferred = view.EntryCount == 0 ? new Size(280, 100) : view.GetPaletteSize(6);
			bool crosshair = anchor == PaletteAnchor.Crosshair;
			Point origin = crosshair ? DisplayCentre() : cursororigin;
			Rectangle screen = Screen.FromPoint(origin).WorkingArea;
			ClientSize = new Size(Math.Min(screen.Width, preferred.Width + Padding.Horizontal), Math.Min(screen.Height, preferred.Height + Padding.Vertical));
			Location = crosshair ? VisualLocation(origin, Size, screen) : ClampToScreen(origin, Size, screen);
		}

		internal static TextureHistoryClickEventArgs Choose(bool showtextures, bool showflats, PaletteAnchor anchor)
		{
			using(TexturePaletteForm form = new TexturePaletteForm(showtextures, showflats, anchor))
				return form.ShowPopup() == DialogResult.OK ? form.Pick : null;
		}

		// Pointer anchors: OnShown may move the form by up to its size, so the capture covers everywhere it can land
		protected override Rectangle BackdropArea
		{
			get
			{
				if(anchor == PaletteAnchor.Crosshair) return Bounds;
				return Rectangle.Union(Bounds, new Rectangle(cursororigin.X - Width, cursororigin.Y - Height, 2 * Width, 2 * Height));
			}
		}

		private static int GadgetAlpha { get { return PopupBackdrop.Alpha(General.Settings.GadgetOpacity); } }

		// False when there is no backdrop and c paints its own background as usual
		private bool PaintBackdrop(Graphics g, Control c, Color fill)
		{
			if(Backdrop == null) return false;
			Backdrop.Paint(g, c, c.ClientRectangle, fill, GadgetAlpha);
			return true;
		}

		protected override void OnLoad(EventArgs e)
		{
			base.OnLoad(e);
			if(Backdrop != null) view.SetBackdrop(Backdrop, GadgetAlpha);
		}

		protected override void OnPaintBackground(PaintEventArgs e)
		{
			if(!PaintBackdrop(e.Graphics, this, view.EntryCount > 0 ? view.ListBackColor : BackColor)) base.OnPaintBackground(e);
		}

		protected override void OnShown(EventArgs e)
		{
			base.OnShown(e);
			if(view.EntryCount > 0)
			{
				if(anchor == PaletteAnchor.Crosshair) Cursor.Position = view.PointToScreen(view.FirstEntryLocation);
				else
				{
					Point offset = PointToClient(view.PointToScreen(view.FirstEntryLocation));
					Location = ClampToScreen(new Point(cursororigin.X - offset.X, cursororigin.Y - offset.Y), Size, Screen.FromPoint(cursororigin).WorkingArea);
				}
			}
			// A moved window keeps its old pixels, which showed the backdrop for the old place
			if(Backdrop != null) Invalidate(true);
		}

		protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Cancel(); }

		protected override bool ProcessPopupKey(Keys keyData)
		{
			return keyData >= Keys.D1 && keyData <= Keys.D9 && view.PickEntry((int)keyData - (int)Keys.D1, MouseButtons.Left);
		}

		protected override bool OwnsInput(IntPtr hwnd) { return view.OwnsContextMenuInput(hwnd); }

		protected override void OnPopupClosed()
		{
			view.CloseContextMenu();
			// Back onto the picked surface; never after a cancel, which may be a lost focus to another app
			if(anchor == PaletteAnchor.FreePointer && DialogResult == DialogResult.OK) Cursor.Position = cursororigin;
		}

		// The empty-state text, over the palette's backdrop when it has one
		private sealed class BackdropLabel : Label
		{
			private readonly TexturePaletteForm owner;

			internal BackdropLabel(TexturePaletteForm owner) { this.owner = owner; }

			protected override void OnPaintBackground(PaintEventArgs e)
			{
				if(!owner.PaintBackdrop(e.Graphics, this, BackColor)) base.OnPaintBackground(e);
			}

			protected override void OnPaint(PaintEventArgs e)
			{
				if(owner.Backdrop == null || !PopupBackdrop.NeedsHalo(GadgetAlpha)) { base.OnPaint(e); return; }
				using(StringFormat format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
				using(SolidBrush brush = new SolidBrush(ForeColor))
					PopupBackdrop.DrawHaloString(e.Graphics, Text, Font, brush, BackColor, ClientRectangle, format);
			}
		}
	}
}
