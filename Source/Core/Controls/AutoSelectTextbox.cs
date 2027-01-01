
#region ================== Copyright (c) 2007 Pascal vd Heiden

/*
 * Copyright (c) 2007 Pascal vd Heiden, www.codeimp.com
 * This program is released under GNU General Public License
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 */

#endregion

#region ================== Namespaces

using System;
using System.Reflection;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Controls
{
	public class AutoSelectTextbox : TextBox
	{
		#region ================== Constants

		#endregion

		#region ================== Variables

		// Mono's stock edit menu is the private TextBox.menu; the public ContextMenu property hides it
		private static readonly FieldInfo monostockmenu = Type.GetType("Mono.Runtime") == null ? null :
			typeof(TextBox).GetField("menu", BindingFlags.Instance | BindingFlags.NonPublic);

		private int eventcount;
		private bool selectallonclick = true;
		private bool inmonomenuloop;

		#endregion

		#region ================== Properties

		// When false, the click that gives focus places the caret like a plain TextBox
		public bool SelectAllOnClick { get { return selectallonclick; } set { selectallonclick = value; } }

		#endregion

		#region ================== Constructor / Disposer

		public AutoSelectTextbox()
		{
			// Mono's ContextMenu.Show raises Popup, runs its menu loop until the menu closes, then raises Collapse
			ContextMenu stock = monostockmenu == null ? null : monostockmenu.GetValue(this) as ContextMenu;
			if(stock != null)
			{
				// The loop sends keys to the focused control, and a Mono right-click doesn't focus the field
				stock.Popup += delegate { if(!Focused) base.Focus(); inmonomenuloop = true; };
				stock.Collapse += delegate { inmonomenuloop = false; };
			}
		}

		#endregion

		#region ================== Methods

		// When gaining focus
		protected override void OnGotFocus(EventArgs e)
		{
			base.OnGotFocus(e);

			// Reset counter
			eventcount = 0;
		}
		
		// When losing focus
		protected override void OnLostFocus(EventArgs e)
		{
			base.OnLostFocus(e);

			// Reset counter
			eventcount = 0;

			// Collapse never comes if a menu item's click throws inside Mono's loop
			inmonomenuloop = false;
		}
		
		// When mouse pressed down
		protected override void OnMouseDown(MouseEventArgs e)
		{
			base.OnMouseDown(e);

			// Select all text when this mouseclick gives focus
			if(eventcount == 0 && selectallonclick) this.SelectAll();
			eventcount++;
		}

		// When key is pressed
		protected override void OnKeyDown(KeyEventArgs e)
		{
			base.OnKeyDown(e);
			eventcount++;
		}

		// Mono's menu loop closes the menu on Escape or Enter but reports the key unhandled, so Cancel or OK fired too
		protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
		{
			if(base.ProcessCmdKey(ref msg, keyData)) return true;
			return inmonomenuloop && (keyData == Keys.Escape || keyData == Keys.Return);
		}

		//mxd
		new public bool Focus()
		{
			bool result = base.Focus();
			this.Select(0, 0);
			return result;
		}
		
		#endregion
	}
}
