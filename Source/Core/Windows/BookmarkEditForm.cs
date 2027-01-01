#region ================== Namespaces

using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Editing;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Names a view bookmark and picks its key slot
	internal sealed class BookmarkEditForm : DelayedForm
	{
		#region ================== Variables

		private readonly TextBox name;
		private readonly ComboBox slot;

		#endregion

		#region ================== Properties

		public string BookmarkName { get { return ViewBookmarks.CleanName(name.Text, "Bookmark"); } }
		public int Slot { get { return slot.SelectedIndex; } }

		#endregion

		#region ================== Constructor

		// others: the bookmarks whose slots are shown as taken; self: the one being edited, or null for a new one
		public BookmarkEditForm(IList<ViewBookmark> others, ViewBookmark self, string initialname, int initialslot)
		{
			Text = (self == null) ? "Add Bookmark" : "Edit Bookmark";
			HelpRequested += (s, e) => { General.ShowHelp("gzdb/features/general/view_bookmarks.html"); e.Handled = true; };
			FormBorderStyle = FormBorderStyle.FixedDialog;
			MaximizeBox = false;
			MinimizeBox = false;
			ShowInTaskbar = false;
			StartPosition = FormStartPosition.CenterParent;
			AutoScaleMode = AutoScaleMode.Font;
			ClientSize = new Size(400, 120);

			TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), ColumnCount = 2, RowCount = 3 };
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

			layout.Controls.Add(new Label { Text = "Name:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
			name = new CodeImp.DoomBuilder.Controls.MenuSafeTextBox { Dock = DockStyle.Fill, Text = initialname, MaxLength = ViewBookmarks.MAX_NAME };
			layout.Controls.Add(name, 1, 0);

			layout.Controls.Add(new Label { Text = "Key slot:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
			slot = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
			slot.Items.Add("None");
			for(int i = 1; i <= ViewBookmarks.SLOTS; i++)
			{
				string holder = null;
				foreach(ViewBookmark b in others)
					if(b != self && b.Slot == i) { holder = b.Name; break; }
				slot.Items.Add(i + ((holder != null) ? " (now: " + holder + ")" : ""));
			}
			slot.SelectedIndex = (initialslot >= 0 && initialslot <= ViewBookmarks.SLOTS) ? initialslot : 0;
			layout.Controls.Add(slot, 1, 1);

			FlowLayoutPanel buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
			Button cancel = new Button { Text = "Cancel", Width = 90, DialogResult = DialogResult.Cancel };
			Button ok = new Button { Text = "OK", Width = 90, DialogResult = DialogResult.OK };
			buttons.Controls.Add(cancel);
			buttons.Controls.Add(ok);
			layout.Controls.Add(buttons, 0, 2);
			layout.SetColumnSpan(buttons, 2);

			layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
			layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			Controls.Add(layout);

			AcceptButton = ok;
			CancelButton = cancel;
			Shown += delegate { name.Focus(); name.SelectAll(); };
		}

		#endregion
	}
}
