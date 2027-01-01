#if MONO_WINFORMS
using System.Collections;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Windows;

namespace Builder.Tests
{
	// A menu taller than the screen folds into More; removing it must leave no More window behind
	[Collection("WindowsUI")]
	public class MenuOverflowLeakTests
	{
		private const BindingFlags ANY = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

		// Far taller than any test display, so the menu always folds
		private const int TALL = 200;

		private static void Pump()
		{
			for(int i = 0; i < 20; i++)
			{
				Application.DoEvents();
				Thread.Sleep(10);
			}
		}

		private static int LiveHwnds()
		{
			Type t = typeof(Control).Assembly.GetType("System.Windows.Forms.Hwnd");
			Hashtable ht = (Hashtable)t.GetField("windows", ANY).GetValue(null);
			FieldInfo zombie = t.GetField("zombie", ANY);
			int n = 0;
			lock(ht) foreach(DictionaryEntry e in ht) if(!(bool)zombie.GetValue(e.Value)) n++;
			return n;
		}

		private static void Collect()
		{
			for(int i = 0; i < 3; i++)
			{
				GC.Collect();
				GC.WaitForPendingFinalizers();
				Pump();
			}
		}

		private static Form MakeForm(out MenuStrip bar)
		{
			Form form = new Form { ClientSize = new Size(600, 300), StartPosition = FormStartPosition.Manual, Location = new Point(0, 0), ShowInTaskbar = false };
			bar = new MenuStrip();
			form.Controls.Add(bar);
			form.MainMenuStrip = bar;
			form.Show();
			Pump();
			return form;
		}

		private static ToolStripMenuItem MakeMenu(int rows)
		{
			ToolStripMenuItem menu = new ToolStripMenuItem("&Panel");
			for(int i = 0; i < rows; i++) menu.DropDownItems.Add(new ToolStripMenuItem("row " + i));
			return menu;
		}

		private static ToolStripMenuItem FindMore(ToolStripMenuItem menu)
		{
			foreach(ToolStripItem item in menu.DropDownItems) if(item.Text == "More") return (ToolStripMenuItem)item;
			return null;
		}

		// What MainForm.RemoveMenu does for a top-level menu
		private static void Remove(MenuStrip bar, ToolStripMenuItem menu)
		{
			MenuOverflowGuard.RestoreAll();
			MenuOverflowGuard.Detach(menu);
			bar.Items.Remove(menu);
		}

		// A plugin menu's life: added, opened with More opened when it folds, closed, removed, disposed
		private static bool Cycle(Form form, MenuStrip bar, int rows)
		{
			ToolStripMenuItem menu = MakeMenu(rows);
			bar.Items.Add(menu);
			MenuOverflowGuard.Attach(menu, form);
			menu.ShowDropDown();
			Pump();
			ToolStripMenuItem more = FindMore(menu);
			if(more != null)
			{
				more.ShowDropDown();
				Pump();
			}
			menu.HideDropDown();
			Pump();
			Remove(bar, menu);
			menu.Dispose();
			Pump();
			return more != null;
		}

		// Mono leaks a removed menu's own dropdown either way; folding may add nothing to that
		private static int Growth(Form form, MenuStrip bar, int rows, bool folds)
		{
			Assert.Equal(folds, Cycle(form, bar, rows));
			Collect();
			int before = LiveHwnds();
			for(int i = 0; i < 5; i++) Cycle(form, bar, rows);
			Collect();
			return LiveHwnds() - before;
		}

		[Fact]
		public void FoldedMenuRemovedLeavesNoMoreWindowThanAPlainOne()
		{
			MenuStrip bar;
			using(Form form = MakeForm(out bar))
			{
				int plain = Growth(form, bar, 5, false);
				int folded = Growth(form, bar, TALL, true);
				Assert.True(folded <= plain, "live Hwnd records over 5 removals: folded " + folded + ", plain " + plain);
			}
			Pump();
		}

		private static void MouseEvent(ToolStrip strip, string name, MouseButtons button, Point at)
		{
			MethodInfo method = typeof(ToolStrip).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance);
			method.Invoke(strip, new object[] { new MouseEventArgs(button, 1, at.X, at.Y, 0) });
		}

		// The pointer path a real click takes through the open dropdown, not PerformClick
		private static void Click(ToolStripItem item)
		{
			ToolStrip strip = item.Owner;
			Point at = new Point(item.Bounds.Left + item.Bounds.Width / 2, item.Bounds.Top + item.Bounds.Height / 2);
			MouseEvent(strip, "OnMouseMove", MouseButtons.None, at);
			MouseEvent(strip, "OnMouseDown", MouseButtons.Left, at);
			MouseEvent(strip, "OnMouseUp", MouseButtons.Left, at);
		}

		[Fact]
		public void ClickInMoreCanRemoveTheMenuAndItsRowsStayUsable()
		{
			Exception reported = null;
			ThreadExceptionEventHandler handler = (s, e) => reported = e.Exception;
			Application.ThreadException += handler;
			MenuStrip bar;
			try
			{
				using(Form form = MakeForm(out bar))
				{
					ToolStripMenuItem menu = MakeMenu(TALL);
					ToolStripItem last = menu.DropDownItems[TALL - 1];
					int removals = 0;
					last.Click += (s, e) => { removals++; Remove(bar, menu); };

					bar.Items.Add(menu);
					MenuOverflowGuard.Attach(menu, form);
					menu.ShowDropDown();
					Pump();
					ToolStripMenuItem more = FindMore(menu);
					Assert.NotNull(more);
					more.ShowDropDown();
					Pump();
					Assert.True(more.DropDownItems.Contains(last), "the last row is folded into More");

					Click(last);
					Pump();
					Assert.Null(reported);
					Assert.Equal(1, removals);
					Assert.False(bar.Items.Contains(menu), "the click removed the menu");
					Assert.True(more.IsDisposed, "More is disposed once its menu is removed");
					Assert.True(more.DropDown.IsDisposed, "More's dropdown is disposed once its menu is removed");

					// A cached plugin menu comes back on the next engage with every row its own
					Assert.Equal(TALL, menu.DropDownItems.Count);
					for(int i = 0; i < TALL; i++)
					{
						ToolStripItem row = menu.DropDownItems[i];
						Assert.Equal("row " + i, row.Text);
						Assert.False(row.IsDisposed, "row " + i + " is disposed");
					}
					bar.Items.Add(menu);
					MenuOverflowGuard.Attach(menu, form);
					menu.ShowDropDown();
					Pump();
					ToolStripMenuItem again = FindMore(menu);
					Assert.NotNull(again);
					Assert.NotSame(more, again);
					again.ShowDropDown();
					Pump();
					Click(last);
					Pump();
					Assert.Null(reported);
					Assert.Equal(2, removals);
					Assert.True(again.IsDisposed, "the second More is disposed too");
					menu.Dispose();
				}
				Pump();
			}
			finally { Application.ThreadException -= handler; }
		}
	}
}
#endif
