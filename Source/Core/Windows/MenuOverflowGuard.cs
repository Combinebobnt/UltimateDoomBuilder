#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// While a menu taller than the screen is open, its tail sits in a More submenu.
	// Mono's dropdowns have no scroll arrows; .NET Framework's scroll, so the fold is Mono only.
	internal sealed class MenuOverflowGuard
	{
		#region ================== Constants

		// Also covers the dropdown's border, which the row sum leaves out
		private const int SCREEN_MARGIN = 16;

		// A separator this many rows or fewer above the cut becomes the cut
		private const int SEPARATOR_REACH = 3;

		#endregion

		#region ================== Variables

		private static readonly List<MenuOverflowGuard> guards = new List<MenuOverflowGuard>();

		private readonly ToolStripMenuItem menu;
		private readonly Control owner;
		private readonly ToolStripMenuItem more;
		private readonly List<ToolStripItem> moved = new List<ToolStripItem>();
		private int movedindex;

		#endregion

		#region ================== Constructor

		private MenuOverflowGuard(ToolStripMenuItem menu, Control owner)
		{
			this.menu = menu;
			this.owner = owner;
			more = new ToolStripMenuItem("More");
			menu.DropDownOpening += Spill;
			menu.DropDownClosed += Closed;
		}

		#endregion

		#region ================== Methods

		// Attach after the handlers that add or hide rows when the menu opens
		public static void Attach(ToolStripMenuItem menu, Control owner)
		{
#if MONO_WINFORMS
			MenuReopenGuard.Attach(menu, owner);
			foreach(MenuOverflowGuard g in guards) if(g.menu == menu) return;
			guards.Add(new MenuOverflowGuard(menu, owner));
#endif
		}

		// For a menu taken off the bar, so the list doesn't keep it and its mode alive
		public static void Detach(ToolStripMenuItem menu)
		{
			MenuReopenGuard.Detach(menu);
			for(int i = guards.Count - 1; i >= 0; i--)
			{
				MenuOverflowGuard g = guards[i];
				if(g.menu != menu) continue;
				g.Restore();
				menu.DropDownOpening -= g.Spill;
				menu.DropDownClosed -= g.Closed;
				guards.RemoveAt(i);
				g.Release();
			}
		}

		// Puts every folded tail back; call before looking up or changing a menu's entries
		public static void RestoreAll()
		{
			foreach(MenuOverflowGuard g in guards) g.Restore();
		}

		public static int ItemHeight(ToolStripItem item)
		{
			return item.GetPreferredSize(Size.Empty).Height + item.Margin.Vertical;
		}

		// The height the open dropdown takes
		public static int MenuHeight(ToolStripMenuItem menu)
		{
			int height = menu.DropDown.Padding.Vertical;
			foreach(ToolStripItem item in menu.DropDownItems)
				if(item.Available) height += ItemHeight(item);
			return height;
		}

		// Index of the first row to fold away so the rows before it plus the More row fit the limit;
		// the row count when everything fits
		public static int SplitIndex(int[] heights, bool[] isSeparator, int limit, int moreHeight)
		{
			int total = 0;
			foreach(int h in heights) total += h;
			if(total <= limit) return heights.Length;

			int cut = 0;
			int used = moreHeight;
			while(cut < heights.Length && used + heights[cut] <= limit) used += heights[cut++];

			// Cut below a nearby separator, which then divides the rows from More
			for(int i = cut - 1; i >= Math.Max(cut - SEPARATOR_REACH, 1); i--)
				if(isSeparator[i]) return i + 1;

			return cut;
		}

		private void Spill(object sender, EventArgs e)
		{
			Restore();

			ToolStripItemCollection items = menu.DropDownItems;
			List<int> rows = new List<int>();
			for(int i = 0; i < items.Count; i++) if(items[i].Available) rows.Add(i);

			int[] heights = new int[rows.Count];
			bool[] separators = new bool[rows.Count];
			for(int i = 0; i < rows.Count; i++)
			{
				heights[i] = ItemHeight(items[rows[i]]);
				separators[i] = items[rows[i]] is ToolStripSeparator;
			}

			int padding = menu.DropDown.Padding.Vertical;
			int limit = Limit();
			int cut = SplitIndex(heights, separators, limit - padding, ItemHeight(more));
			if(cut >= rows.Count) return;

			int height = MenuHeight(menu);
			movedindex = rows[cut];
			while(items.Count > movedindex)
			{
				moved.Add(items[movedindex]);
				items.RemoveAt(movedindex);
			}

			// Separators leading the tail are held back until the menu closes
			bool leading = true;
			foreach(ToolStripItem item in moved)
			{
				if(leading && item is ToolStripSeparator) continue;
				leading = false;
				more.DropDownItems.Add(item);
			}

			items.Add(more);
			General.WriteLogLine("Menu overflow: " + menu.Text.Replace("&", "") + " " + height + " > " + limit + ", moved " + moved.Count);
		}

		// The room under the menu bar, so the dropdown doesn't slide up over the bar and take the click
		// that opened it; a window low on the screen still gets two thirds of the screen
		private int Limit()
		{
			ToolStrip bar = menu.Owner;
			if(bar == null || !bar.IsHandleCreated) return Screen.FromControl(owner).WorkingArea.Height - SCREEN_MARGIN;

			// The screen the bar is on; the window can span two
			Point barbottom = bar.PointToScreen(new Point(menu.Bounds.Left, menu.Bounds.Bottom));
			Rectangle area = Screen.FromPoint(barbottom).WorkingArea;
			int below = Math.Max(0, Math.Min(area.Bottom - barbottom.Y, area.Height));
			return Math.Max(below, area.Height * 2 / 3) - SCREEN_MARGIN;
		}

		// Restoring right away pulls More out from under its own open dropdown, which then fails to paint
		private void Closed(object sender, EventArgs e)
		{
			if(moved.Count == 0) return;
			if(owner.IsHandleCreated) owner.BeginInvoke(new MethodInvoker(RestoreClosed));
			else Restore();
		}

		// A switch between menus on the bar reports the new menu closed while it opens
		private void RestoreClosed()
		{
			if(!menu.DropDown.Visible) Restore();
		}

		private void Restore()
		{
			if(moved.Count == 0) return;

			more.HideDropDown();
			menu.DropDownItems.Remove(more);
			for(int i = 0; i < moved.Count; i++)
			{
				more.DropDownItems.Remove(moved[i]);
				menu.DropDownItems.Insert(Math.Min(movedindex + i, menu.DropDownItems.Count), moved[i]);
			}

			moved.Clear();
		}

		// Once a menu folds, Mono keeps More's dropdown window until it is disposed. Deferred, since the click
		// that removes the menu may still be running in More's dropdown; the rows are back by then
		private void Release()
		{
			if(owner.IsHandleCreated && !owner.IsDisposed) owner.BeginInvoke(new MethodInvoker(DisposeMore));
			else DisposeMore();
		}

		private void DisposeMore()
		{
			more.DropDown.Dispose();
			more.Dispose();
		}

		#endregion
	}
}
