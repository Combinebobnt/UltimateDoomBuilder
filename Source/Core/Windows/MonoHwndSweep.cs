#region ================== Namespaces

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Mono's X11 driver drops DestroyNotify for windows it marked zombie, so Hwnd.windows never shrinks.
	// Never pump messages from a HandleDestroyed handler: a sweep there frees a parent before its XDestroyWindow.
	internal static class MonoHwndSweep
	{
		#region ================== Constants

		private const BindingFlags ANY = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
		private const int INTERVAL_MS = 1000;

		#endregion

		#region ================== Variables

		// Replaced by tests so the throttle needs no sleep
		internal static Func<int> Clock = () => Environment.TickCount;

		private static bool resolved;
		private static bool off;
		private static bool installed;
		private static bool swept;
		private static int lastsweep;
		private static int swepttotal;

		private static FieldInfo windowsF;
		private static FieldInfo zombieF;
		private static FieldInfo exposeF;
		private static FieldInfo ncexposeF;
		private static FieldInfo clientF;
		private static FieldInfo wholeF;
		private static PropertyInfo queueP;
		private static FieldInfo threadF;
		private static PropertyInfo countP;
		private static PropertyInfo paintP;
		private static MethodInfo removeM;
		private static MethodInfo cleanupM;
		private static object driver;

		#endregion

		#region ================== Properties

		internal static bool Enabled { get { Resolve(); return !off; } }
		internal static int SweptTotal { get { return swepttotal; } }

		#endregion

		#region ================== Setup

		// Members resolve at the first Idle, once the log file is set up for the off line
		internal static void Install()
		{
			if(installed || Type.GetType("Mono.Runtime") == null) return;
			installed = true;
			Application.Idle += OnIdle;
		}

		private static void Resolve()
		{
			if(resolved) return;
			resolved = true;
			if(Type.GetType("Mono.Runtime") == null) { off = true; return; }

			string reason = null;
			try { reason = ResolveMembers(); }
			catch(Exception e) { reason = e.GetType().Name + ": " + e.Message; }

			if(reason != null)
			{
				off = true;
				General.WriteLogLine("Mono Hwnd sweep off: " + reason);
			}
		}

		// Returns why the sweep can't run on this Mono, or null when every member is there
		private static string ResolveMembers()
		{
			Assembly swf = typeof(Control).Assembly;
			Type hwndT = swf.GetType("System.Windows.Forms.Hwnd");
			Type xplatT = swf.GetType("System.Windows.Forms.XplatUI");
			if(hwndT == null) return "no Hwnd type";
			if(xplatT == null) return "no XplatUI type";

			FieldInfo driverF = xplatT.GetField("driver", ANY);
			if(driverF == null) return "no XplatUI.driver";
			driver = driverF.GetValue(null);
			if(driver == null || driver.GetType().FullName != "System.Windows.Forms.XplatUIX11")
				return "driver is " + (driver == null ? "null" : driver.GetType().Name);

			windowsF = hwndT.GetField("windows", ANY);
			zombieF = hwndT.GetField("zombie", ANY);
			exposeF = hwndT.GetField("expose_pending", ANY);
			ncexposeF = hwndT.GetField("nc_expose_pending", ANY);
			queueP = hwndT.GetProperty("Queue", ANY);
			clientF = hwndT.GetField("client_window", ANY);
			wholeF = hwndT.GetField("whole_window", ANY);
			if(clientF == null || clientF.FieldType != typeof(IntPtr)) return "no Hwnd.client_window";
			if(wholeF == null || wholeF.FieldType != typeof(IntPtr)) return "no Hwnd.whole_window";
			if(windowsF == null || !windowsF.IsStatic || !typeof(Hashtable).IsAssignableFrom(windowsF.FieldType)) return "no Hwnd.windows";
			if(zombieF == null || zombieF.FieldType != typeof(bool)) return "no Hwnd.zombie";
			if(exposeF == null || exposeF.FieldType != typeof(bool)) return "no Hwnd.expose_pending";
			if(ncexposeF == null || ncexposeF.FieldType != typeof(bool)) return "no Hwnd.nc_expose_pending";
			if(queueP == null) return "no Hwnd.Queue";

			Type queueT = queueP.PropertyType;
			threadF = queueT.GetField("thread", ANY);
			countP = queueT.GetProperty("Count", ANY);
			paintP = queueT.GetProperty("Paint", ANY);
			if(threadF == null || threadF.FieldType != typeof(Thread)) return "no XEventQueue.thread";
			if(countP == null || countP.PropertyType != typeof(int)) return "no XEventQueue.Count";
			if(paintP == null) return "no XEventQueue.Paint";

			removeM = paintP.PropertyType.GetMethod("Remove", ANY, null, new[] { hwndT }, null);
			if(removeM == null) return "no PaintQueue.Remove";
			cleanupM = driver.GetType().GetMethod("CleanupCachedWindows", ANY, null, new[] { hwndT }, null);
			if(cleanupM == null) return "no XplatUIX11.CleanupCachedWindows";
			if(!typeof(IDisposable).IsAssignableFrom(hwndT)) return "Hwnd is not IDisposable";
			return null;
		}

		#endregion

		#region ================== Sweep

		// Mono raises Idle inside modal loops too, so a long-open dialog's own churn is covered
		private static void OnIdle(object sender, EventArgs e)
		{
			if(Enabled) IdleTick();
			else Application.Idle -= OnIdle;
		}

		// True when a sweep ran; a sweep skipped for a busy queue retries at the next Idle
		internal static bool IdleTick()
		{
			if(!Enabled) return false;
			int now = Clock();
			if(swept && unchecked(now - lastsweep) < INTERVAL_MS) return false;
			bool busy;
			SweepCore(out busy);
			if(busy) return false;
			swept = true;
			lastsweep = now;
			return true;
		}

		// Returns the number of Hwnd records freed
		internal static int Sweep()
		{
			bool busy;
			return SweepCore(out busy);
		}

		private static int SweepCore(out bool busy)
		{
			busy = false;
			if(!Enabled) return 0;
			try
			{
				// A queued ClientMessage (BeginInvoke) still reaches a zombie; freeing it would drop the call
				if(QueuePending())
				{
					busy = true;
					return 0;
				}

				Hashtable windows = (Hashtable)windowsF.GetValue(null);
				Thread self = Thread.CurrentThread;
				List<object> dead = new List<object>();
				HashSet<object> seen = new HashSet<object>();
				lock(windows)
				{
					// One Hwnd sits under both its client and whole window ids
					foreach(object hwnd in windows.Values)
					{
						if(!seen.Add(hwnd) || !(bool)zombieF.GetValue(hwnd)) continue;
						// Dispose removes both ids by key: skip one whose recycled id now belongs to a live window
						if(windows[clientF.GetValue(hwnd)] != hwnd || windows[wholeF.GetValue(hwnd)] != hwnd) continue;
						object queue = queueP.GetValue(hwnd, null);
						if(queue != null && threadF.GetValue(queue) == self) dead.Add(hwnd);
					}
				}

				// Mono's DestroyNotify order; PaintQueue.Remove is a no-op while an expose flag is set
				foreach(object hwnd in dead)
				{
					exposeF.SetValue(hwnd, false);
					ncexposeF.SetValue(hwnd, false);
					object paint = paintP.GetValue(queueP.GetValue(hwnd, null), null);
					removeM.Invoke(paint, new[] { hwnd });
					cleanupM.Invoke(driver, new[] { hwnd });
					((IDisposable)hwnd).Dispose();
				}

				swepttotal += dead.Count;
				return dead.Count;
			}
			catch(Exception e)
			{
				off = true;
				if(e is TargetInvocationException && e.InnerException != null) e = e.InnerException;
				General.WriteLogLine("Mono Hwnd sweep off: " + e.GetType().Name + ": " + e.Message);
				return 0;
			}
		}

		// Any queue owned by this thread with events waiting
		private static bool QueuePending()
		{
			Hashtable windows = (Hashtable)windowsF.GetValue(null);
			Thread self = Thread.CurrentThread;
			lock(windows)
			{
				foreach(object hwnd in windows.Values)
				{
					object queue = queueP.GetValue(hwnd, null);
					if(queue != null && threadF.GetValue(queue) == self) return (int)countP.GetValue(queue, null) > 0;
				}
			}
			return false;
		}

		// Distinct Hwnd records in Mono's table, and how many of them are zombies
		internal static void Census(out int records, out int zombies)
		{
			records = 0;
			zombies = 0;
			if(!Enabled) return;
			Hashtable windows = (Hashtable)windowsF.GetValue(null);
			HashSet<object> seen = new HashSet<object>();
			lock(windows)
			{
				foreach(object hwnd in windows.Values)
				{
					if(!seen.Add(hwnd)) continue;
					records++;
					if((bool)zombieF.GetValue(hwnd)) zombies++;
				}
			}
		}

		#endregion
	}
}
