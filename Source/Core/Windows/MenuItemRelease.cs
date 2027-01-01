#region ================== Namespaces

using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Mono's item Dispose leaves a shown drop-down (and its items) in its static window list, so these dispose it too
	public static class MenuItemRelease
	{
		#region ================== Methods

		// For an item off screen; DropDown is disposed even without sub-items, since it may still hold a handle
		public static void Dispose(ToolStripItem item)
		{
			ToolStripDropDownItem dropdownitem = item as ToolStripDropDownItem;
			if(dropdownitem != null)
			{
				ToolStripItem[] children = new ToolStripItem[dropdownitem.DropDownItems.Count];
				dropdownitem.DropDownItems.CopyTo(children, 0);
				foreach(ToolStripItem child in children) Dispose(child);
				dropdownitem.DropDown.Dispose();
			}
			item.Dispose();
		}

		// Empties a menu before a refill, deferring disposal: the click behind the refill may run in a discarded submenu
		public static void Clear(ToolStripDropDownItem menu, Control owner)
		{
			if(menu.DropDownItems.Count == 0) return;
			ToolStripItem[] items = new ToolStripItem[menu.DropDownItems.Count];
			menu.DropDownItems.CopyTo(items, 0);
			menu.DropDownItems.Clear();

			if(owner != null && owner.IsHandleCreated && !owner.IsDisposed)
				owner.BeginInvoke(new MethodInvoker(delegate { DisposeAll(items); }));
			else
				DisposeAll(items);
		}

		private static void DisposeAll(ToolStripItem[] items)
		{
			foreach(ToolStripItem item in items) Dispose(item);
		}

		#endregion
	}
}
