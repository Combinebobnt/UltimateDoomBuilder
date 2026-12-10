using System;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Editing;

namespace CodeImp.DoomBuilder.BuilderModes
{
	public partial class TextureHistoryPanel : UserControl
	{
		private TextureHistory history;
		private readonly bool compact;
		private readonly Label emptytext;

		// The quick menu strip's section, for compact panels
		internal QuickMenuSection Section { get; set; }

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
		}

		internal Point? FirstEntryScreenLocation
		{
			get
			{
				if(view.EntryCount == 0 || !view.Visible || !view.IsHandleCreated) return null;
				return view.PointToScreen(view.FirstEntryLocation);
			}
		}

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

		private void UpdateHeader()
		{
			state.Text = history == null ? "No map open" : history.Capacity == 0
				? (view.PinnedCount > 0 ? "Pinned textures (recent disabled)" : TexturePalette.RECENT_DISABLED_TEXT) : "Pinned and recent textures";
			clear.Enabled = history != null && (history.Get(TextureHistoryKind.Texture).Count > 0 || history.Get(TextureHistoryKind.Flat).Count > 0);
			if(emptytext != null)
			{
				emptytext.Visible = history != null && view.EntryCount == 0;
				emptytext.Text = history != null && history.Capacity == 0 ? TexturePalette.RECENT_DISABLED_TEXT : "No recent textures. Choose or copy a texture first.";
			}
		}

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
