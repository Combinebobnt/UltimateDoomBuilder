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

		// False when unavailable; true with top null when the window at p isn't ours
		internal delegate bool TopLevelLookup(Point p, out Control top);

		private readonly Func<Point> pointer;
		private readonly Func<bool> bypass;
		private readonly TopLevelLookup toplevelat;
		private readonly Func<Form, bool> ismodal;

		#endregion

		#region ================== Properties

		// Weak, so a closed dialog's control isn't kept alive until the next wheel
		private static readonly WeakReference<Control> target = new WeakReference<Control>(null);

		// The hit-tested control for the wheel being dispatched; null when it wasn't hit-tested
		internal static Control WheelTarget
		{
			get { Control c; return target.TryGetTarget(out c) ? c : null; }
			private set { target.SetTarget(value); }
		}

		#endregion

		#region ================== Constructor

		public MonoWheelRouter() : this(() => Cursor.Position, () => ShouldBypass(General.MainWindow), X11Stacking.TryTopLevelAt) { }

		internal MonoWheelRouter(Func<Point> pointer, Func<bool> bypass) : this(pointer, bypass, NoLookup) { }

		internal MonoWheelRouter(Func<Point> pointer, Func<bool> bypass, TopLevelLookup toplevelat, Func<Form, bool> ismodal = null)
		{
			this.pointer = pointer;
			this.bypass = bypass;
			this.toplevelat = toplevelat;
			this.ismodal = ismodal ?? (f => f.Modal);
		}

		#endregion

		#region ================== Methods

		// A held button is a drag or capture; locked Visual mode mouse look keeps the wheel on the display;
		// a file chooser's input blocker must drop the wheel itself
		internal static bool ShouldBypass(MainForm main)
		{
			return Control.MouseButtons != MouseButtons.None || InputBlocker.Active > 0 || (main != null && main.MouseLocked);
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
			Control root = form;
			Control top;
			bool known = toplevelat(p, out top);
			if(known && top == null)
			{
				// X only delivers an ungrabbed wheel over our windows, so this is most likely a wrong lookup
				X11Stacking.LogFallback("no window of ours at the pointer");
				known = false;
			}

			if(known && !(top is Form))
			{
				// Menus don't use the wheel (a control hosted in one keeps Mono's default)
				if(top is ToolStripDropDown) return top != focused && !top.Contains(focused);
				// Autocomplete and combo lists scroll through their focused owner
				if(!IsToolTip(top)) return false;
				// A tooltip lets the wheel through to what is under it
				known = false;
			}

			if(!known)
			{
				if(!form.RectangleToScreen(form.ClientRectangle).Contains(p) || OverOtherForm(form, p)) return false;
			}
			else
			{
				root = top;
				bool samewindow = (top == form || top.Contains(form));
				if(ModalBlocks((Form)top, ismodal)) return true;
				if(!root.RectangleToScreen(root.ClientRectangle).Contains(p)) return !samewindow;
			}

			Control hovered = root;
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
			try
			{
				hovered.WindowTarget.OnMessage(ref routed);
			}
			catch(Exception ex)
			{
				// Called from the message filter, outside NativeWindow's guard: report it like a window procedure would
				Application.OnThreadException(ex);
			}
			finally
			{
				WheelTarget = null;
			}
			return true;
		}

		// Windows disables every other window while a modal dialog runs, except the dialog's own owned windows
		internal static bool ModalBlocks(Form top, Func<Form, bool> ismodal)
		{
			foreach(Form other in Application.OpenForms)
			{
				if(other == top || !other.Visible || !ismodal(other)) continue;
				bool owner = false;
				Form o = top.Owner;
				for(int depth = 0; o != null && depth < 32; depth++, o = o.Owner)
				{
					if(o == other) { owner = true; break; }
				}
				if(!owner) return true;
			}
			return false;
		}

		// Mono's tooltip popup is an internal Control subclass
		internal static bool IsToolTip(Control c)
		{
			return c.GetType().Name == "ToolTipWindow" && c.GetType().DeclaringType == typeof(ToolTip);
		}

		private static bool NoLookup(Point p, out Control top)
		{
			top = null;
			return false;
		}

		// Fallback without the X lookup: owned and topmost forms over the pointer keep Mono's handling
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
