#region ================== Namespaces

using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Mono's X11 backend keeps its display connection and its pointer grab internal; both are reached by reflection
	internal static class MonoPointerGrab
	{
		private static MethodInfo grabinfo;
		private static MethodInfo ungrab;
		private static bool failed;

		// The X display Mono's WinForms draws and grabs on; zero off Mono or before its backend starts
		public static IntPtr DisplayHandle()
		{
			try
			{
				Type xplatui = Type.GetType("System.Windows.Forms.XplatUIX11, System.Windows.Forms");
				if(xplatui == null) return IntPtr.Zero;
				FieldInfo handle = xplatui.GetField("DisplayHandle", BindingFlags.Static | BindingFlags.NonPublic);
				return (handle != null ? (IntPtr)handle.GetValue(null) : IntPtr.Zero);
			}
			catch(Exception)
			{
				return IntPtr.Zero;
			}
		}

		// Ends the pointer grab (XGrabPointer) Mono holds for a captured control; true when it held one. UI thread only
		public static bool ReleaseManaged()
		{
			if(failed) return false;
			try
			{
				if(grabinfo == null)
				{
					Type xplatui = typeof(Control).Assembly.GetType("System.Windows.Forms.XplatUI");
					BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
					grabinfo = (xplatui != null ? xplatui.GetMethod("GrabInfo", flags) : null);
					ungrab = (xplatui != null ? xplatui.GetMethod("UngrabWindow", flags) : null);
					if(grabinfo == null || ungrab == null) { failed = true; return false; }
				}
				object[] args = { IntPtr.Zero, false, Rectangle.Empty };
				grabinfo.Invoke(null, args);
				IntPtr grabbed = (IntPtr)args[0];
				if(grabbed == IntPtr.Zero) return false;
				ungrab.Invoke(null, new object[] { grabbed });
				return true;
			}
			catch(Exception)
			{
				failed = true;
				return false;
			}
		}
	}
}
