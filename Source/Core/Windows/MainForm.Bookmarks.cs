#region ================== Namespaces

using System;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Editing;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// View > Bookmarks
	partial class MainForm
	{
		#region ================== Constants

		private const int BOOKMARK_MENU_LIST = 20;

		#endregion

		#region ================== Variables

		private ToolStripMenuItem menubookmarks;
		private ToolStripMenuItem itembookmarkgoto;
		private ToolStripMenuItem itembookmarksave;
		private ToolStripMenuItem[] bookmarkgotoitems;
		private ToolStripSeparator separatorbookmarklist;

		#endregion

		#region ================== Setup

		private void SetupBookmarkMenu()
		{
			bookmarkgotoitems = new ToolStripMenuItem[]
			{
				ActionItem("Slot 1", "builder_gotobookmark1"),
				ActionItem("Slot 2", "builder_gotobookmark2"),
				ActionItem("Slot 3", "builder_gotobookmark3"),
				ActionItem("Slot 4", "builder_gotobookmark4"),
				ActionItem("Slot 5", "builder_gotobookmark5"),
				ActionItem("Slot 6", "builder_gotobookmark6"),
				ActionItem("Slot 7", "builder_gotobookmark7"),
				ActionItem("Slot 8", "builder_gotobookmark8"),
				ActionItem("Slot 9", "builder_gotobookmark9"),
				ActionItem("Slot 10", "builder_gotobookmark10"),
			};
			itembookmarkgoto = new ToolStripMenuItem("&Go to Slot");
			itembookmarkgoto.DropDownItems.AddRange(bookmarkgotoitems);

			itembookmarksave = new ToolStripMenuItem("&Save View to Slot");
			itembookmarksave.DropDownItems.AddRange(new ToolStripItem[]
			{
				ActionItem("Slot 1", "builder_setbookmark1"),
				ActionItem("Slot 2", "builder_setbookmark2"),
				ActionItem("Slot 3", "builder_setbookmark3"),
				ActionItem("Slot 4", "builder_setbookmark4"),
				ActionItem("Slot 5", "builder_setbookmark5"),
				ActionItem("Slot 6", "builder_setbookmark6"),
				ActionItem("Slot 7", "builder_setbookmark7"),
				ActionItem("Slot 8", "builder_setbookmark8"),
				ActionItem("Slot 9", "builder_setbookmark9"),
				ActionItem("Slot 10", "builder_setbookmark10"),
			});

			separatorbookmarklist = new ToolStripSeparator();

			menubookmarks = new ToolStripMenuItem("&Bookmarks");
			menubookmarks.Name = "menubookmarks";
			menubookmarks.DropDownItems.AddRange(new ToolStripItem[]
			{
				ActionItem("&Add Bookmark Here...", "builder_addbookmark"),
				ActionItem("&Manage Bookmarks...", "builder_managebookmarks"),
				new ToolStripSeparator(),
				itembookmarkgoto,
				itembookmarksave,
				separatorbookmarklist,
			});

			ToolStripItemCollection view = menuview.DropDownItems;
			view.Insert(view.IndexOf(itemfittoscreen) + 1, menubookmarks);
		}

		#endregion

		#region ================== Methods

		// Refreshes the slot texts and the bookmark list when the View menu opens
		private void UpdateBookmarkMenu()
		{
			ViewBookmarks marks = (General.Map != null) ? General.Map.Bookmarks : null;

			for(int i = 0; i < bookmarkgotoitems.Length; i++)
			{
				ViewBookmark b = (marks != null) ? marks.FindSlot(i + 1) : null;
				bookmarkgotoitems[i].Text = (i + 1) + ": " + ((b != null) ? (b.Name.Replace("&", "&&") + " (" + b.KindText + ")") : "(empty)");
				bookmarkgotoitems[i].Enabled = (b != null);
			}

			// Drop the old list items, everything after the list separator
			ToolStripItemCollection items = menubookmarks.DropDownItems;
			int first = items.IndexOf(separatorbookmarklist) + 1;
			while(items.Count > first)
			{
				ToolStripItem old = items[items.Count - 1];
				items.RemoveAt(items.Count - 1);
				old.Dispose();
			}

			int count = (marks != null) ? marks.Count : 0;
			separatorbookmarklist.Visible = (count > 0);
			for(int i = 0; i < count && i < BOOKMARK_MENU_LIST; i++)
			{
				ToolStripMenuItem item = new ToolStripMenuItem(marks[i].Name.Replace("&", "&&")) { Tag = marks[i] };
				item.Click += bookmarkitem_Click;
				items.Add(item);
			}
			if(count > BOOKMARK_MENU_LIST)
			{
				ToolStripMenuItem more = new ToolStripMenuItem("More...") { Tag = "builder_managebookmarks" };
				more.Click += InvokeTaggedAction;
				items.Add(more);
			}
		}

		private void bookmarkitem_Click(object sender, EventArgs e)
		{
			ViewBookmark b = ((ToolStripItem)sender).Tag as ViewBookmark;
			if(b != null && General.Map != null) General.Map.GoToBookmark(b);
		}

		#endregion
	}
}
