#region ================== Namespaces

using System;
using System.Drawing;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Mono/X11 sends WM_MOUSEWHEEL to the focused control; this hands it to the control under the pointer instead.
	internal sealed class MonoWheelRouter : IMessageFilter
	{
		#region ================== Variables

		private readonly Func<Point> pointer;
		private readonly Func<bool> bypass;

		#endregion

		#region ================== Properties

		// The hit-tested control for the wheel being dispatched; null when it wasn't hit-tested
		internal static Control WheelTarget { get; private set; }

		#endregion

		#region ================== Constructor

		public MonoWheelRouter() : this(() => Cursor.Position, DefaultBypass) { }

		internal MonoWheelRouter(Func<Point> pointer, Func<bool> bypass)
		{
			this.pointer = pointer;
			this.bypass = bypass;
		}

		#endregion

		#region ================== Methods

		// A held button is a drag or capture; mouse-exclusive Visual mode keeps the wheel on the display
		private static bool DefaultBypass()
		{
			return Control.MouseButtons != MouseButtons.None || (General.Interface != null && General.Interface.MouseExclusive);
		}

		// MainForm fires its scroll actions only when the wheel was meant for the display (or wasn't hit-tested)
		internal static bool DisplayOwnsWheel(Control display)
		{
			Control target = WheelTarget;
			return target == null || (display != null && (target == display || display.Contains(target)));
		}

		public bool PreFilterMessage(ref Message m)
		{
			if(m.Msg != General.WM_MOUSEWHEEL) return false;
			WheelTarget = null;
			if(bypass()) return false;

			Control focused = Control.FromChildHandle(m.HWnd);
			if(focused == null) return false;
			if(focused is ComboBox combo && combo.DroppedDown) return false;

			Control form = (Control)focused.FindForm() ?? focused.TopLevelControl;
			if(form == null || !form.Visible) return false;

			Point p = pointer();
			if(!form.RectangleToScreen(form.ClientRectangle).Contains(p) || OverOtherForm(form, p)) return false;

			Control hovered = form;
			while(true)
			{
				Control child = hovered.GetChildAtPoint(hovered.PointToClient(p), GetChildAtPointSkip.Invisible | GetChildAtPointSkip.Disabled);
				if(child == null) break;
				hovered = child;
			}
			WheelTarget = hovered;

			// Focused control (or an implicit child the hit test can't see) is already the right target
			bool overfocused = focused.RectangleToScreen(focused.ClientRectangle).Contains(p);
			if(overfocused && (focused == hovered || hovered.Contains(focused))) return false;

			Point local = hovered.PointToClient(p);
			IntPtr lparam = (IntPtr)((local.Y << 16) | (local.X & 0xFFFF));
			Message routed = Message.Create(hovered.Handle, General.WM_MOUSEWHEEL, m.WParam, lparam);
			hovered.WindowTarget.OnMessage(ref routed);
			return true;
		}

		// Owned and topmost forms (floating dockers, popups) over the pointer keep Mono's handling
		private static bool OverOtherForm(Control form, Point p)
		{
			foreach(Form other in Application.OpenForms)
			{
				if(other == form || !other.Visible) continue;
				if((other.Owner == form || other.TopMost) && other.Bounds.Contains(p)) return true;
			}
			return false;
		}

		#endregion
	}
}
