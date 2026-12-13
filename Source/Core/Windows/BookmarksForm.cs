#region ================== Namespaces

using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Editing;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// View > Bookmarks > Manage: edits a copy of the map's bookmarks, committed on OK or Go To
	internal sealed class BookmarksForm : DelayedForm
	{
		#region ================== Variables

		private readonly ViewBookmarks bookmarks;
		private readonly List<ViewBookmark> working;
		private readonly ListView list;
		private readonly Button gotobutton;
		private readonly Button edit;
		private readonly Button update;
		private readonly Button moveup;
		private readonly Button movedown;
		private readonly Button delete;
		private ViewBookmark gototarget;
		private bool dirty;

		#endregion

		#region ================== Properties

		// Recalled after the dialog closes, so the map is in front
		public ViewBookmark GoToTarget { get { return gototarget; } }

		#endregion

		#region ================== Constructor

		public BookmarksForm(ViewBookmarks bookmarks)
		{
			this.bookmarks = bookmarks;
			this.working = bookmarks.CloneList();

			Text = "Bookmarks";
			HelpRequested += (s, e) => { General.ShowHelp("gzdb/features/general/view_bookmarks.html"); e.Handled = true; };
			FormBorderStyle = FormBorderStyle.Sizable;
			MaximizeBox = false;
			MinimizeBox = false;
			ShowInTaskbar = false;
			StartPosition = FormStartPosition.CenterParent;
			AutoScaleMode = AutoScaleMode.Font;
			ClientSize = new Size(660, 360);
			MinimumSize = new Size(500, 280);

			TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), ColumnCount = 2, RowCount = 2 };
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

			list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false };
			list.Columns.Add("Name", 200);
			list.Columns.Add("Type", 60);
			list.Columns.Add("Slot", 50);
			list.Columns.Add("Position", 200);
			list.SelectedIndexChanged += delegate { UpdateButtons(); };
			list.DoubleClick += delegate { GoToSelected(); };
			layout.Controls.Add(list, 0, 0);

			FlowLayoutPanel side = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
			gotobutton = new Button { Text = "Go To", Width = 150 };
			edit = new Button { Text = "Edit...", Width = 150 };
			update = new Button { Text = "Update to Current View", Width = 150 };
			moveup = new Button { Text = "Move Up", Width = 150 };
			movedown = new Button { Text = "Move Down", Width = 150 };
			delete = new Button { Text = "Delete", Width = 150 };
			gotobutton.Click += delegate { GoToSelected(); };
			edit.Click += delegate { EditSelected(); };
			update.Click += delegate { UpdateSelected(); };
			moveup.Click += delegate { MoveSelected(-1); };
			movedown.Click += delegate { MoveSelected(1); };
			delete.Click += delegate { DeleteSelected(); };
			side.Controls.AddRange(new Control[] { gotobutton, edit, update, moveup, movedown, delete });
			layout.Controls.Add(side, 1, 0);

			FlowLayoutPanel buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
			Button cancel = new Button { Text = "Cancel", Width = 90, DialogResult = DialogResult.Cancel };
			Button ok = new Button { Text = "OK", Width = 90 };
			ok.Click += delegate { Commit(); DialogResult = DialogResult.OK; Close(); };
			buttons.Controls.Add(cancel);
			buttons.Controls.Add(ok);
			layout.Controls.Add(buttons, 0, 1);
			layout.SetColumnSpan(buttons, 2);

			Controls.Add(layout);
			AcceptButton = ok;
			CancelButton = cancel;
			FillList(working.Count > 0 ? 0 : -1);
		}

		#endregion

		#region ================== Methods

		private int SelectedIndex { get { return (list.SelectedIndices.Count > 0) ? list.SelectedIndices[0] : -1; } }

		private static string PositionText(ViewBookmark b)
		{
			if(b.Kind == ViewBookmarkKind.View2D)
				return string.Format(CultureInfo.InvariantCulture, "{0:0.##}, {1:0.##} at {2:0.###}x", b.Position.x, b.Position.y, b.Scale);
			return string.Format(CultureInfo.InvariantCulture, "{0:0.##}, {1:0.##}, {2:0.##}", b.Position.x, b.Position.y, b.Position.z);
		}

		private void FillList(int select)
		{
			list.BeginUpdate();
			list.Items.Clear();
			foreach(ViewBookmark b in working)
			{
				ListViewItem item = new ListViewItem(b.Name);
				item.SubItems.Add(b.KindText);
				item.SubItems.Add(b.Slot > 0 ? b.Slot.ToString(CultureInfo.InvariantCulture) : "");
				item.SubItems.Add(PositionText(b));
				list.Items.Add(item);
			}
			list.EndUpdate();
			if(select >= list.Items.Count) select = list.Items.Count - 1;
			if(select >= 0)
			{
				list.Items[select].Selected = true;
				list.Items[select].Focused = true;
				list.EnsureVisible(select);
			}
			UpdateButtons();
		}

		private void UpdateButtons()
		{
			int i = SelectedIndex;
			gotobutton.Enabled = edit.Enabled = update.Enabled = delete.Enabled = (i >= 0);
			moveup.Enabled = (i > 0);
			movedown.Enabled = (i >= 0) && (i < working.Count - 1);
		}

		// Only an edited list counts as a change, so an unchanged map's .dbs isn't rewritten for nothing
		private void Commit()
		{
			if(dirty) bookmarks.ReplaceAll(working);
		}

		private void GoToSelected()
		{
			int i = SelectedIndex;
			if(i < 0) return;
			Commit();
			gototarget = (i < bookmarks.Count) ? bookmarks[i] : null;
			DialogResult = DialogResult.OK;
			Close();
		}

		private void EditSelected()
		{
			int i = SelectedIndex;
			if(i < 0) return;
			ViewBookmark b = working[i];
			using(BookmarkEditForm form = new BookmarkEditForm(working, b, b.Name, b.Slot))
			{
				if(form.ShowDialog(this) != DialogResult.OK) return;
				b.Name = form.BookmarkName;
				if(form.Slot != 0) foreach(ViewBookmark other in working) if(other.Slot == form.Slot) other.Slot = 0;
				b.Slot = form.Slot;
			}
			dirty = true;
			FillList(i);
		}

		private void UpdateSelected()
		{
			int i = SelectedIndex;
			if(i < 0 || General.Map == null) return;
			ViewBookmark view;
			if(!General.Map.CaptureView(out view)) return;
			ViewBookmark b = working[i];
			b.Kind = view.Kind;
			b.Position = view.Position;
			b.Scale = view.Scale;
			b.AngleXY = view.AngleXY;
			b.AngleZ = view.AngleZ;
			dirty = true;
			FillList(i);
		}

		private void MoveSelected(int delta)
		{
			int i = SelectedIndex;
			int j = i + delta;
			if(i < 0 || j < 0 || j >= working.Count) return;
			ViewBookmark b = working[i];
			working.RemoveAt(i);
			working.Insert(j, b);
			dirty = true;
			FillList(j);
		}

		private void DeleteSelected()
		{
			int i = SelectedIndex;
			if(i < 0) return;
			working.RemoveAt(i);
			dirty = true;
			FillList(i);
		}

		#endregion
	}
}
