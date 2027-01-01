#region ================== Namespaces

using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Controls
{
	// A TextBox whose Mono stock edit menu keeps Escape and Enter from reaching the dialog's Cancel or OK button
	public class MenuSafeTextBox : TextBox
	{
		#region ================== Variables

		// Mono's stock edit menu is the private TextBox.menu; the public ContextMenu property hides it
		private static readonly FieldInfo monostockmenu = Type.GetType("Mono.Runtime") == null ? null :
			typeof(TextBox).GetField("menu", BindingFlags.Instance | BindingFlags.NonPublic);

		private bool inmonomenuloop;

		#endregion

		#region ================== Constructor

		public MenuSafeTextBox()
		{
			if(monostockmenu != null) HookMonoStockMenu();
		}

		// Kept out of the constructor: .NET 8's WinForms has no ContextMenu, so compiling this there throws
		[MethodImpl(MethodImplOptions.NoInlining)]
		private void HookMonoStockMenu()
		{
			// Mono's ContextMenu.Show raises Popup, runs its menu loop until the menu closes, then raises Collapse
			ContextMenu stock = monostockmenu.GetValue(this) as ContextMenu;
			if(stock != null)
			{
				// The loop sends keys to the focused control, and a Mono right-click doesn't focus the field
				stock.Popup += delegate { if(!Focused) base.Focus(); inmonomenuloop = true; };
				stock.Collapse += delegate { inmonomenuloop = false; };
			}
		}

		#endregion

		#region ================== Methods

		// Shows the last line from its first column: with WordWrap off, a caret left at the end of a long line scrolls sideways
		public void ScrollToLastLine()
		{
			SelectionLength = 0;
			SelectionStart = Text.LastIndexOf('\n') + 1;
			ScrollToCaret();
		}

		protected override void OnLostFocus(EventArgs e)
		{
			base.OnLostFocus(e);

			// Collapse never comes if a menu item's click throws inside Mono's loop
			inmonomenuloop = false;
		}

		// Mono's menu loop closes the menu on Escape or Enter but reports the key unhandled, so Cancel or OK fired too
		protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
		{
			if(base.ProcessCmdKey(ref msg, keyData)) return true;
			return inmonomenuloop && (keyData == Keys.Escape || keyData == Keys.Return);
		}

		#endregion
	}
}
