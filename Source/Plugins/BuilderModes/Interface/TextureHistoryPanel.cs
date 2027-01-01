using System;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Windows;

namespace CodeImp.DoomBuilder.BuilderModes
{
	public partial class TextureHistoryPanel : UserControl, IQuickMenuOverlay
	{
		private TextureHistory history;
		private readonly bool compact;
		private readonly Label emptytext;

		// The quick menu strip's section, for compact panels
		internal QuickMenuSection Section { get; set; }

		public event EventHandler OverlayChanged;

		public TextureHistoryPanel() : this(false) { }

		// Compact: no header row, one merged row per kind, sized for the Visual mode quick menu strip
		internal TextureHistoryPanel(bool compact)
		{
			this.compact = compact;
			InitializeComponent();
			if(compact)
			{
				header.Visible = false;
				view.Source = "strip";
				view.Compact = true;
				view.ImageSize = Math.Max(1, (int)Math.Round(48 * CodeImp.DoomBuilder.Windows.MainForm.DPIScaler.Width));
				emptytext = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Visible = false };
				Controls.Add(emptytext);
				emptytext.BringToFront();
			}
			view.EntryClicked += EntryClicked;
			view.EntriesChanged += HistoryChanged;
			view.Changed += (sender, e) => RaiseOverlayChanged();
			WatchHistory(null);
		}

		internal void WatchHistory(TextureHistory value)
		{
			if(history != null) history.Changed -= HistoryChanged;
			history = value;
			view.SetEntries(value, true, true);
			if(history != null) history.Changed += HistoryChanged;
			UpdateHeader();
		}

		internal void Rebuild() { view.Rebuild(); }
		private void HistoryChanged(object sender, EventArgs e)
		{
			UpdateHeader();
			if(Section != null) Section.RequestLayout();
			RaiseOverlayChanged();
		}

		private void RaiseOverlayChanged() { if(OverlayChanged != null) OverlayChanged(this, EventArgs.Empty); }

		public override Size GetPreferredSize(Size proposedSize)
		{
			if(!compact) return base.GetPreferredSize(proposedSize);
			int columns = view.FitColumns(proposedSize.Width);
			if(columns != view.CompactColumns)
			{
				view.CompactColumns = columns;
				view.Rebuild();
			}
			if(view.EntryCount == 0)
				return new Size(Math.Min(proposedSize.Width, (int)(280 * CodeImp.DoomBuilder.Windows.MainForm.DPIScaler.Width)), (int)(48 * CodeImp.DoomBuilder.Windows.MainForm.DPIScaler.Height));
			return view.GetStripSize(proposedSize.Width);
		}

		// The empty-state text shows instead of the list; read from the state, Visible is false while the strip is hidden
		private bool ShowsEmptyText { get { return emptytext != null && history != null && view.EntryCount == 0; } }

		private void UpdateHeader()
		{
			state.Text = history == null ? "No map open" : history.Capacity == 0
				? (view.PinnedCount > 0 ? "Pinned textures (recent disabled)" : TexturePalette.RECENT_DISABLED_TEXT) : "Pinned and recent textures";
			clear.Enabled = history != null && (history.Get(TextureHistoryKind.Texture).Count > 0 || history.Get(TextureHistoryKind.Flat).Count > 0);
			if(emptytext != null)
			{
				emptytext.Visible = ShowsEmptyText;
				emptytext.Text = history != null && history.Capacity == 0 ? TexturePalette.RECENT_DISABLED_TEXT : "No recent textures. Choose or copy a texture first.";
			}
		}

		#region ================== Quick menu overlay

		// The compact panel drawn over the Visual mode view: its background and the list's fills at alpha, the rest solid
		public void PaintOverlay(Graphics g, Rectangle bounds, int alpha)
		{
			PopupBackdrop.FillReplacing(g, Color.FromArgb(alpha, BackColor), bounds);
			if(ShowsEmptyText)
			{
				using(StringFormat format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
				using(SolidBrush brush = new SolidBrush(ForeColor))
				{
					if(PopupBackdrop.NeedsHalo(alpha)) PopupBackdrop.DrawHaloString(g, emptytext.Text, Font, brush, BackColor, bounds, format);
					else g.DrawString(emptytext.Text, Font, brush, bounds, format);
				}
				return;
			}
			Rectangle list = view.Bounds;
			view.PaintOverlay(g, new Rectangle(bounds.X + list.X, bounds.Y + list.Y, list.Width, list.Height), alpha);
		}

		private Point InView(Point p) { return new Point(p.X - view.Left, p.Y - view.Top); }

		public void OverlayMouseMove(Point p) { }
		public void OverlayMouseLeave() { }
		public void OverlayMouseDown(MouseButtons button, Point p) { if(!ShowsEmptyText) view.OverlayMouseDown(button, InView(p)); }
		public void OverlayMouseUp(MouseButtons button, Point p) { if(!ShowsEmptyText) view.OverlayMouseUp(button, InView(p)); }
		public void OverlayMouseWheel(int delta) { if(!ShowsEmptyText) view.OverlayMouseWheel(delta); }
		public RectangleF? OverlayScroll { get { return ShowsEmptyText ? null : view.OverlayScroll; } }
		public string OverlayHint(Point p) { return ShowsEmptyText ? null : view.HintAt(InView(p)); }

		#endregion

		private void EntryClicked(object sender, TextureHistoryClickEventArgs e)
		{
			if(history == null || General.Map == null || General.Map.IsDisposed) return;
			try
			{
				BaseVisualMode visual = General.Editing.Mode as BaseVisualMode;
				if(visual != null)
				{
					if(e.Button == MouseButtons.Left || e.Button == MouseButtons.Right) visual.ApplyFromPalette(e);
					return;
				}
				TexturePalette.SetBrush(e.Name, e.Kind);
				LinedefsMode lines = General.Editing.Mode as LinedefsMode;
				SectorsMode sectors = General.Editing.Mode as SectorsMode;
				if(lines != null && e.Button == MouseButtons.Left && (history.Mixed || e.Kind == TextureHistoryKind.Texture))
					lines.ApplyFromPalette(e.Name, General.Map.Map.GetSelectedLinedefs(true));
				else if(sectors != null)
				{
					if(history.Mixed || e.Kind == TextureHistoryKind.Flat)
						sectors.ApplyFromPalette(e.Name, General.Map.Map.GetSelectedSectors(true), false, e.Button == MouseButtons.Right);
					else if(e.Button == MouseButtons.Left)
						sectors.ApplyFromPalette(e.Name, General.Map.Map.GetSelectedSectors(true), true, false);
				}
			}
			finally { General.Interface.FocusDisplay(); }
		}

		private void ClearClicked(object sender, EventArgs e)
		{
			if(history != null) history.Clear();
			General.Interface.FocusDisplay();
		}
	}
}
