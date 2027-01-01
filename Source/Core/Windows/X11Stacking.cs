#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Finds which top-level window of ours the X server shows at a screen point (Mono/X11 only)
	internal static class X11Stacking
	{
		#region ================== Constants

		private const string LIBX11 = "libX11";
		private const int MAX_DEPTH = 16;

		#endregion

		#region ================== Variables

		private static IntPtr display;
		private static IntPtr root;
		private static MethodInfo objectfromhandle;
		private static MethodInfo handlefromobject;
		private static bool opened;
		private static bool disabled;
		private static readonly HashSet<string> logged = new HashSet<string>();

		#endregion

		#region ================== Native

		[DllImport(LIBX11)] private static extern IntPtr XOpenDisplay(IntPtr name);
		[DllImport(LIBX11)] private static extern IntPtr XDefaultRootWindow(IntPtr display);
		[DllImport(LIBX11)] private static extern int XTranslateCoordinates(IntPtr display, IntPtr src, IntPtr dest, int srcx, int srcy, out int destx, out int desty, out IntPtr child);

		#endregion

		#region ================== Methods

		// False when the lookup is unavailable; true with top null when the window at p isn't ours
		internal static bool TryTopLevelAt(Point p, out Control top)
		{
			top = null;
			if(disabled || !Open()) return false;
			try
			{
				IntPtr w = root;
				for(int depth = 0; depth < MAX_DEPTH; depth++)
				{
					int x, y;
					IntPtr child;
					if(XTranslateCoordinates(display, root, w, p.X, p.Y, out x, out y, out child) == 0) return false;
					if(child == IntPtr.Zero) return true;

					Control c = FromXWindow(child);
					if(c != null)
					{
						top = c.TopLevelControl ?? c;
						return true;
					}

					// Window manager frames sit between the root and our windows
					w = child;
				}
				return false;
			}
			catch(Exception ex)
			{
				// An X error thrown through Xlib (MONO_XEXCEPTIONS) leaves the connection unsafe to reuse
				disabled = true;
				LogFallback("X error, " + ex.GetType().Name);
				return false;
			}
		}

		// Logs each fallback reason once per process
		internal static void LogFallback(string why)
		{
			if(!logged.Add(why)) return;
			General.WriteLogLine("Wheel routing: X stacking lookup fell back to the window list (" + why + ").");
		}

		// Mono registers both its whole and client X windows in Hwnd's table; the client window is Control.Handle
		private static Control FromXWindow(IntPtr xwindow)
		{
			object hwnd = objectfromhandle.Invoke(null, new object[] { xwindow });
			if(hwnd == null) return null;
			return Control.FromHandle((IntPtr)handlefromobject.Invoke(null, new object[] { hwnd }));
		}

		// Our own long-lived connection: Mono's belongs to its event loop
		private static bool Open()
		{
			if(opened) return true;
			string why = null;
			try
			{
				Type hwndtype = typeof(Control).Assembly.GetType("System.Windows.Forms.Hwnd");
				BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
				if(hwndtype != null)
				{
					objectfromhandle = hwndtype.GetMethod("ObjectFromHandle", flags);
					handlefromobject = hwndtype.GetMethod("HandleFromObject", flags);
				}
				if(objectfromhandle == null || handlefromobject == null) why = "no Mono Hwnd lookup";
				else
				{
					display = XOpenDisplay(IntPtr.Zero);
					if(display == IntPtr.Zero) why = "no X display";
					else root = XDefaultRootWindow(display);
				}
			}
			catch(Exception ex)
			{
				why = ex.GetType().Name;
			}

			if(why != null)
			{
				disabled = true;
				LogFallback(why);
				return false;
			}
			opened = true;
			return true;
		}

		#endregion
	}
}
