#region ================== Namespaces

using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Mono's message loop dismisses an open menu-bar dropdown on a mouse-down outside it before the
	// click reaches the bar, so a click on the open menu's own name reopened it. This cancels that reopen.
	internal sealed class MenuReopenGuard
	{
		#region ================== Variables

		private static readonly List<MenuReopenGuard> guards = new List<MenuReopenGuard>();

		// Mono's internal menu-mode flag; null on other runtimes, which then keep their own behaviour
		private static readonly FieldInfo menuselected = typeof(ToolStrip).GetField("menu_selected", BindingFlags.Instance | BindingFlags.NonPublic);

		private readonly ToolStripMenuItem menu;
		private readonly Control owner;
		private bool closedbyclick;

		#endregion

		#region ================== Constructor

		private MenuReopenGuard(ToolStripMenuItem menu, Control owner)
		{
			this.menu = menu;
			this.owner = owner;
			menu.DropDown.Closed += DropDownClosed;
			menu.DropDown.Opening += DropDownOpening;
		}

		#endregion

		#region ================== Methods

		public static void Attach(ToolStripMenuItem menu, Control owner)
		{
#if MONO_WINFORMS
			foreach(MenuReopenGuard g in guards) if(g.menu == menu) return;
			guards.Add(new MenuReopenGuard(menu, owner));
#endif
		}

		public static void Detach(ToolStripMenuItem menu)
		{
			for(int i = guards.Count - 1; i >= 0; i--)
			{
				MenuReopenGuard g = guards[i];
				if(g.menu != menu) continue;
				menu.DropDown.Closed -= g.DropDownClosed;
				menu.DropDown.Opening -= g.DropDownOpening;
				guards.RemoveAt(i);
			}
		}

		private void DropDownClosed(object sender, ToolStripDropDownClosedEventArgs e)
		{
			if(e.CloseReason != ToolStripDropDownCloseReason.AppClicked) return;
			closedbyclick = LeftDownOnMenu();

			// Posted, so it runs after the mouse-down that closed the menu has been dispatched
			if(owner.IsHandleCreated) owner.BeginInvoke(new MethodInvoker(AfterClick));
		}

		// A click puts the bar in menu mode, where hovering a name opens its menu; Mono leaves it on after this close
		private void AfterClick()
		{
			closedbyclick = false;
			ToolStrip bar = menu.Owner;
			if(menuselected == null || !(bar is MenuStrip)) return;
			foreach(ToolStripItem item in bar.Items)
				if(item is ToolStripMenuItem other && other.DropDown.Visible) return;
			menuselected.SetValue(bar, false);
		}

		private void DropDownOpening(object sender, CancelEventArgs e)
		{
			if(!closedbyclick) return;
			closedbyclick = false;
			e.Cancel = true;
		}

		private bool LeftDownOnMenu()
		{
			ToolStrip bar = menu.Owner;
			if(bar == null || !bar.IsHandleCreated || (Control.MouseButtons & MouseButtons.Left) == 0) return false;
			return menu.Bounds.Contains(bar.PointToClient(Cursor.Position));
		}

		#endregion
	}
}
