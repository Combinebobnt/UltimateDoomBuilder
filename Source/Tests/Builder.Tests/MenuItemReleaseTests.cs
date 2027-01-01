#if MONO_WINFORMS
using System.Windows.Forms;
using CodeImp.DoomBuilder.Windows;

namespace Builder.Tests
{
	// A menu refilled on opening must not leave its discarded submenus' windows behind
	[Collection("WindowsUI")]
	public class MenuItemReleaseTests
	{
		private static ToolStripMenuItem MakeSubmenu()
		{
			ToolStripMenuItem sub = new ToolStripMenuItem("Sub");
			for(int i = 0; i < 3; i++) sub.DropDownItems.Add(new ToolStripMenuItem("leaf " + i));
			return sub;
		}

		// Opening the menu refills it, then its fresh submenu is opened, so each discarded one had a window
		private static void Cycle(ToolStripMenuItem menu)
		{
			menu.ShowDropDown();
			MenuOverflowLeakTests.Pump();
			ToolStripMenuItem sub = (ToolStripMenuItem)menu.DropDownItems[0];
			sub.ShowDropDown();
			MenuOverflowLeakTests.Pump();
			sub.HideDropDown();
			menu.HideDropDown();
			MenuOverflowLeakTests.Pump();
		}

		[Fact]
		public void RefillOnOpeningLeavesNoWindow()
		{
			MenuStrip bar;
			using(Form form = MenuOverflowLeakTests.MakeForm(out bar))
			{
				ToolStripMenuItem menu = new ToolStripMenuItem("&Panel");
				menu.DropDownItems.Add(new ToolStripSeparator());
				menu.DropDownOpening += delegate
				{
					MenuItemRelease.Clear(menu, form);
					menu.DropDownItems.Add(MakeSubmenu());
				};
				bar.Items.Add(menu);

				Cycle(menu);
				MenuOverflowLeakTests.Collect();
				int before = MenuOverflowLeakTests.LiveHwnds();
				for(int i = 0; i < 5; i++) Cycle(menu);
				MenuOverflowLeakTests.Collect();
				int growth = MenuOverflowLeakTests.LiveHwnds() - before;
				Assert.True(growth == 0, "live Hwnd records over 5 refills: " + growth);

				bar.Items.Remove(menu);
				MenuItemRelease.Dispose(menu);
			}
			MenuOverflowLeakTests.Pump();
		}

		// Like Mix > Remove > a type: the click refills the menu that holds the submenu it runs in
		[Fact]
		public void ClickInDiscardedSubmenuDisposesItAfterwards()
		{
			Exception reported = null;
			ThreadExceptionEventHandler handler = (s, e) => reported = e.Exception;
			Application.ThreadException += handler;
			MenuStrip bar;
			try
			{
				using(Form form = MenuOverflowLeakTests.MakeForm(out bar))
				{
					ToolStripMenuItem menu = new ToolStripMenuItem("&Panel");
					ToolStripMenuItem sub = MakeSubmenu();
					menu.DropDownItems.Add(sub);
					ToolStripItem leaf = sub.DropDownItems[1];
					int clicks = 0;
					leaf.Click += delegate
					{
						clicks++;
						MenuItemRelease.Clear(menu, form);
						menu.DropDownItems.Add(MakeSubmenu());
					};
					bar.Items.Add(menu);

					menu.ShowDropDown();
					MenuOverflowLeakTests.Pump();
					sub.ShowDropDown();
					MenuOverflowLeakTests.Pump();
					MenuOverflowLeakTests.Click(leaf);

					Assert.Equal(1, clicks);
					Assert.False(menu.DropDownItems.Contains(sub), "the click replaced the submenu");
					Assert.False(sub.IsDisposed, "the submenu is disposed while its click still runs");
					Assert.False(leaf.IsDisposed, "the clicked item is disposed while its click still runs");

					MenuOverflowLeakTests.Pump();
					Assert.Null(reported);
					Assert.True(sub.IsDisposed, "the discarded submenu is disposed");
					Assert.True(sub.DropDown.IsDisposed, "the discarded submenu's drop-down is disposed");
					Assert.True(leaf.IsDisposed, "the discarded submenu's items are disposed");

					menu.HideDropDown();
					bar.Items.Remove(menu);
					MenuItemRelease.Dispose(menu);
				}
				MenuOverflowLeakTests.Pump();
			}
			finally { Application.ThreadException -= handler; }
		}

		[Fact]
		public void ClearWithoutOwnerHandleDisposesAtOnce()
		{
			using(Control owner = new Control())
			{
				Assert.False(owner.IsHandleCreated);
				ToolStripMenuItem menu = new ToolStripMenuItem("&Panel");
				ToolStripMenuItem sub = MakeSubmenu();
				menu.DropDownItems.Add(sub);

				MenuItemRelease.Clear(menu, owner);
				Assert.Equal(0, menu.DropDownItems.Count);
				Assert.True(sub.IsDisposed, "the submenu is disposed at once");
				Assert.True(sub.DropDown.IsDisposed, "its drop-down is disposed at once");

				// An empty menu is left as it is
				MenuItemRelease.Clear(menu, owner);
				Assert.Equal(0, menu.DropDownItems.Count);
				MenuItemRelease.Dispose(menu);
			}
		}
	}
}
#endif
