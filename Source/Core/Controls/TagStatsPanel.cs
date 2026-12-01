#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.Controls
{
	// Used tags and their labels: the Map Statistics window's Tags tab
	public partial class TagStatsPanel : UserControl
	{
		#region ================== Constants

		private const int MIN_LABEL_WIDTH = 120;
		private const int CELL_PADDING = 12;
		private const int HEADER_PADDING = 24; // room for the sort glyph

		#endregion

		#region ================== Variables

		public event EventHandler MapEdited;

		#endregion

		#region ================== Constructor

		public TagStatsPanel()
		{
			InitializeComponent();
			General.ApplyDataGridViewFix(dataGridView);
			dataGridView.SizeChanged += (s, e) => FitColumns();
		}

		// Tag and Label fit their widest text, Label capped at the free width (Mono's Fill mode pushes later columns off the grid)
		private void FitColumns()
		{
			Font cellfont = dataGridView.DefaultCellStyle.Font ?? dataGridView.Font;
			Font headerfont = dataGridView.ColumnHeadersDefaultCellStyle.Font ?? dataGridView.Font;
			int tagwidth = TextRenderer.MeasureText(TagColumn.HeaderText, headerfont).Width + HEADER_PADDING;
			int labelwidth = Math.Max(MIN_LABEL_WIDTH, TextRenderer.MeasureText(LabelColumn.HeaderText, headerfont).Width + HEADER_PADDING);
			foreach(DataGridViewRow row in dataGridView.Rows)
			{
				tagwidth = Math.Max(tagwidth, TextRenderer.MeasureText(row.Cells[0].Value.ToString(), cellfont).Width + CELL_PADDING);
				string label = (string)row.Cells[1].Value;
				if(!string.IsNullOrEmpty(label)) labelwidth = Math.Max(labelwidth, TextRenderer.MeasureText(label, cellfont).Width + CELL_PADDING);
			}
			TagColumn.Width = tagwidth;

			int used = tagwidth;
			foreach(DataGridViewColumn c in new[] { Sectors, Linedefs, Things })
				if(c.Visible) used += c.Width;
			int room = dataGridView.ClientSize.Width - used - SystemInformation.VerticalScrollBarWidth - 2;
			LabelColumn.Width = Math.Max(MIN_LABEL_WIDTH, Math.Min(labelwidth, room));
		}

		#endregion

		#region ================== Methods

		// Keeps labels typed since the window opened across a rebuild after an edit
		public void Setup()
		{
			dataGridView.EndEdit();
			Dictionary<int, string> labels = new Dictionary<int, string>(General.Map.Options.TagLabels);
			foreach(DataGridViewRow row in dataGridView.Rows)
				labels[(int)row.Cells[0].Value] = (string)row.Cells[1].Value ?? string.Empty;

			HashSet<int> tags = new HashSet<int>();
			Dictionary<int, int> sectorsCountByTag = new Dictionary<int, int>();
			Dictionary<int, int> linedefsCountByTag = new Dictionary<int, int>();
			Dictionary<int, int> thingsCountByTag = new Dictionary<int, int>();

			foreach(Sector s in General.Map.Map.Sectors)
			{
				if(s.Tag == 0) continue;
				tags.UnionWith(s.Tags);
				foreach(int tag in s.Tags)
				{
					sectorsCountByTag.TryGetValue(tag, out int c);
					sectorsCountByTag[tag] = c + 1;
				}
			}

			if(General.Map.FormatInterface.HasLinedefTag)
			{
				foreach(Linedef l in General.Map.Map.Linedefs)
				{
					if(l.Tag == 0) continue;
					tags.UnionWith(l.Tags);
					foreach(int tag in l.Tags)
					{
						linedefsCountByTag.TryGetValue(tag, out int c);
						linedefsCountByTag[tag] = c + 1;
					}
				}
			}
			else
			{
				Linedefs.Visible = false;
			}

			if(General.Map.FormatInterface.HasThingTag)
			{
				foreach(Thing t in General.Map.Map.Things)
				{
					if(t.Tag == 0) continue;
					tags.Add(t.Tag);
					thingsCountByTag.TryGetValue(t.Tag, out int c);
					thingsCountByTag[t.Tag] = c + 1;
				}
			}
			else
			{
				Things.Visible = false;
			}

			dataGridView.Rows.Clear();
			foreach(int tag in tags)
			{
				DataGridViewRow row = new DataGridViewRow();
				row.Cells.Add(new DataGridViewTextBoxCell { Value = tag });
				row.Cells.Add(new DataGridViewTextBoxCell { Value = labels.TryGetValue(tag, out string label) ? label : string.Empty });
				row.Cells.Add(new DataGridViewTextBoxCell { Value = sectorsCountByTag.TryGetValue(tag, out int sc) ? sc : 0 });
				row.Cells.Add(new DataGridViewTextBoxCell { Value = linedefsCountByTag.TryGetValue(tag, out int lc) ? lc : 0 });
				row.Cells.Add(new DataGridViewTextBoxCell { Value = thingsCountByTag.TryGetValue(tag, out int tc) ? tc : 0 });
				dataGridView.Rows.Add(row);
			}

			dataGridView.Sort(TagColumn, ListSortDirection.Ascending);
			FitColumns();
		}

		// Writes the edited labels into the map options (the window's OK)
		public void ApplyLabels()
		{
			dataGridView.EndEdit();
			General.Map.Options.TagLabels.Clear();

			foreach(DataGridViewRow row in dataGridView.Rows)
			{
				string label = (string)row.Cells[1].Value;
				if(!string.IsNullOrEmpty(label))
					General.Map.Options.TagLabels[(int)row.Cells[0].Value] = label;
			}
		}

		private static List<T> WithTag<T>(IEnumerable<T> elements, Func<T, bool> hastag)
		{
			List<T> list = new List<T>();
			foreach(T e in elements)
				if(hastag(e)) list.Add(e);
			return list;
		}

		#endregion

		#region ================== Events

		private void dataGridView_CellMouseClick(object sender, DataGridViewCellMouseEventArgs e)
		{
			if(e.ColumnIndex < 2 || e.RowIndex == -1) return;
			int tag = (int)dataGridView.Rows[e.RowIndex].Cells[0].Value;

			List<Sector> sectors = null;
			List<Linedef> linedefs = null;
			List<Thing> things = null;
			if(e.ColumnIndex == 2) sectors = WithTag(General.Map.Map.Sectors, s => s.Tags.Contains(tag));
			else if(e.ColumnIndex == 3) linedefs = WithTag(General.Map.Map.Linedefs, l => l.Tags.Contains(tag));
			else if(e.ColumnIndex == 4) things = WithTag(General.Map.Map.Things, t => t.Tag == tag);

			if(e.Button == MouseButtons.Left)
			{
				if(sectors != null) MapStatisticsForm.SelectSectors(sectors);
				else if(linedefs != null) MapStatisticsForm.SelectLinedefs(linedefs);
				else if(things != null) MapStatisticsForm.SelectThings(things);
			}
			else if(e.Button == MouseButtons.Right)
			{
				dataGridView.Rows[e.RowIndex].Cells[e.ColumnIndex].Selected = true;

				if(sectors != null && sectors.Count > 0) General.MainWindow.ShowEditSectors(sectors);
				else if(linedefs != null && linedefs.Count > 0) General.MainWindow.ShowEditLinedefs(linedefs);
				else if(things != null && things.Count > 0) General.MainWindow.ShowEditThings(things);
				else return;

				General.Map.Map.Update();
				Setup();
				MapEdited?.Invoke(this, EventArgs.Empty);
			}
		}

		private void dataGridView_CellEndEdit(object sender, DataGridViewCellEventArgs e)
		{
			if(e.ColumnIndex == 1) FitColumns();
		}

		#endregion
	}
}
