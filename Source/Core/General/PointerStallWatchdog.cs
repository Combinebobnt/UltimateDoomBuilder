#region ================== Namespaces

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder
{
	// What a stall release did, handed to the UI thread once it runs again
	internal sealed class PointerStallResume
	{
		public readonly long GapMs;
		public readonly int Cursor;
		public readonly int Grab;

		public PointerStallResume(long gapms, int cursor, int grab)
		{
			GapMs = gapms;
			Cursor = cursor;
			Grab = grab;
		}

		// The log line; "showed the cursor" only when the native call reported it shown.
		// grabreleased: Mono's own state still held a grab when it was synced on resume
		public string Describe(bool unlocked, bool grabreleased)
		{
			string cursor;
			switch(Cursor)
			{
				case PointerStallWatchdog.CursorShown: cursor = "showed the cursor"; break;
				case PointerStallWatchdog.CursorHidden: cursor = "the cursor stayed hidden"; break;
				case PointerStallWatchdog.CursorNothing: cursor = "no cursor to show"; break;
				case PointerStallWatchdog.CursorBusy: cursor = "cursor release busy"; break;
				default: cursor = "cursor release failed"; break;
			}
			bool timedout = (Grab == PointerStallWatchdog.GrabTimedOut);
			string grab = "";
			if(grabreleased) grab = "; released Mono's pointer grab" + (timedout ? " late" : "");
			else if(timedout) grab = "; pointer grab release timed out";
			return "Visual mode: the UI thread stalled " + GapMs.ToString(CultureInfo.InvariantCulture) + " ms; " + cursor
				+ grab + (unlocked ? "; left the cursor unlocked" : "") + ".";
		}

		// The interaction log's cursor field: 1 shown, 0 still hidden, else why nothing was shown
		public string CursorField
		{
			get
			{
				switch(Cursor)
				{
					case PointerStallWatchdog.CursorShown: return "1";
					case PointerStallWatchdog.CursorHidden: return "0";
					case PointerStallWatchdog.CursorNothing: return "none";
					case PointerStallWatchdog.CursorBusy: return "busy";
					default: return "failed";
				}
			}
		}

		// The interaction log's grab field: 1 a grab was released, 0 none was held, late or timeout when the ungrab was slow
		public string GrabField(bool grabreleased)
		{
			if(Grab == PointerStallWatchdog.GrabTimedOut) return grabreleased ? "late" : "timeout";
			return grabreleased ? "1" : "0";
		}
	}

	// Decides when a stall releases the pointer, and when the resume runs. No threads, time is passed in
	internal sealed class PointerStallPolicy
	{
		public const long ThresholdMs = 2000;

		private enum State { Disarmed, Armed, Releasing, Released }

		private State state;
		private long lastping;
		private long stallstart;
		private int cursor;
		private int grab;

		public void Arm(long now)
		{
			state = State.Armed;
			lastping = now;
		}

		// True once per stall, when the last ping is older than the threshold
		public bool Check(long now)
		{
			if(state != State.Armed || now - lastping <= ThresholdMs) return false;
			state = State.Releasing;
			stallstart = lastping;
			return true;
		}

		// False when the capture ended or restarted meanwhile, so the release must be undone
		public bool ReleaseDone(int cursor, int grab)
		{
			if(state != State.Releasing) return false;
			state = State.Released;
			this.cursor = cursor;
			this.grab = grab;
			return true;
		}

		// The resume is returned only once the release has finished
		public PointerStallResume Ping(long now)
		{
			if(state == State.Disarmed) return null;
			PointerStallResume resume = null;
			if(state == State.Released)
			{
				resume = new PointerStallResume(now - stallstart, cursor, grab);
				state = State.Armed;
			}
			lastping = now;
			return resume;
		}

		public PointerStallResume Disarm(long now)
		{
			PointerStallResume resume = (state == State.Released ? new PointerStallResume(now - stallstart, cursor, grab) : null);
			state = State.Disarmed;
			return resume;
		}
	}

	// Shows the hidden cursor again and drops Mono's pointer grab when the UI thread stops pinging while Visual
	// mode holds the pointer. Its threads log nothing and touch no UI state, so they work while the UI thread is stuck.
	internal static class PointerStallWatchdog
	{
		// Native results of MouseInput_StallRelease, plus Failed for a call that threw
		public const int CursorShown = 0;
		public const int CursorHidden = 1;
		public const int CursorNothing = 2;
		public const int CursorBusy = -1;
		public const int CursorFailed = -2;

		// What became of the ungrab on Mono's display: not tried, sent, or its thread did not get through in time
		public const int GrabNone = 0;
		public const int GrabSent = 1;
		public const int GrabTimedOut = 2;

		private const int POLL_MS = 250;
		private const int UNGRAB_WAIT_MS = 500;
		private const string LIBX11 = "libX11";

		private static readonly object sync = new object();
		private static readonly PointerStallPolicy policy = new PointerStallPolicy();
		private static readonly Stopwatch clock = Stopwatch.StartNew();
		private static Thread thread;
		private static bool unavailable;

		// Only the grabbing client can ungrab, so this goes over Mono's own display connection
		private static IntPtr monodisplay;
		private static readonly AutoResetEvent ungrabwanted = new AutoResetEvent(false);
		private static readonly ManualResetEvent ungrabdone = new ManualResetEvent(false);
		private static volatile bool ungrabbusy;
		private static volatile bool ungrabsend;
		private static volatile bool armed;

		public static bool Running { get { return thread != null; } }

		// False while an ungrab that timed out is still on its way
		public static bool UngrabIdle { get { return !ungrabbusy; } }

		public static void Arm()
		{
			if(unavailable) return;
			if(thread == null && !Start()) return;
			lock(sync) policy.Arm(clock.ElapsedMilliseconds);
			armed = true;
		}

		public static PointerStallResume Ping()
		{
			if(!armed) return null;
			lock(sync) return policy.Ping(clock.ElapsedMilliseconds);
		}

		public static PointerStallResume Disarm()
		{
			if(!armed) return null;
			armed = false;
			lock(sync) return policy.Disarm(clock.ElapsedMilliseconds);
		}

		public static void Rehide()
		{
			StallRelease(false);
		}

		// Binds the release path's native calls now: a hang may leave the runtime unable to
		private static bool Start()
		{
			try
			{
				BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
				Marshal.Prelink(typeof(PointerStallWatchdog).GetMethod("MouseInput_StallRelease", flags));
			}
			catch(Exception e)
			{
				unavailable = true;
				General.WriteLogLine("Visual mode: no stall watchdog for the pointer (" + e.GetType().Name + ": " + e.Message + ").");
				return false;
			}

			// Without the display or libX11 the cursor is still shown; only the ungrab is skipped
			try
			{
				BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
				foreach(string name in new[] { "XUngrabPointer", "XFlush" })
					Marshal.Prelink(typeof(PointerStallWatchdog).GetMethod(name, flags));
				monodisplay = Windows.MonoPointerGrab.DisplayHandle();
			}
			catch(Exception)
			{
				monodisplay = IntPtr.Zero;
			}
			if(monodisplay != IntPtr.Zero)
				new Thread(RunUngrab) { IsBackground = true, Name = "Pointer stall ungrab" }.Start();
			Warm();

			thread = new Thread(Run) { IsBackground = true, Name = "Pointer stall watchdog" };
			thread.Start();
			return true;
		}

		// Mono compiles a method and a native call's wrapper at the first call, which a hang may block: the release
		// path runs once here, with nothing released. The ungrab is sent only while no button can hold a grab
		private static void Warm()
		{
			Rehide();
			Ungrab(Control.MouseButtons == MouseButtons.None);
			PointerStallPolicy scratch = new PointerStallPolicy();
			scratch.Arm(0);
			scratch.Check(PointerStallPolicy.ThresholdMs + 1);
			scratch.ReleaseDone(CursorNothing, GrabNone);
		}

		private static void Run()
		{
			while(true)
			{
				Thread.Sleep(POLL_MS);
				bool release;
				lock(sync) release = policy.Check(clock.ElapsedMilliseconds);
				if(!release) continue;

				int cursor = StallRelease(true);
				int grab = Ungrab(true);
				bool kept;
				lock(sync) kept = policy.ReleaseDone(cursor, grab);
				if(!kept) Rehide();
			}
		}

		private static int StallRelease(bool release)
		{
			try { return MouseInput_StallRelease(release); }
			catch(Exception) { return CursorFailed; }
		}

		// Hands the ungrab to its own thread: when the stuck UI thread holds the display's lock, that thread
		// blocks and this one moves on. Without send, that thread only flushes
		private static int Ungrab(bool send)
		{
			if(monodisplay == IntPtr.Zero) return GrabNone;
			if(ungrabbusy) return GrabTimedOut;
			ungrabbusy = true;
			ungrabsend = send;
			ungrabdone.Reset();
			ungrabwanted.Set();
			return ungrabdone.WaitOne(UNGRAB_WAIT_MS) ? GrabSent : GrabTimedOut;
		}

		// Raw Xlib, not Mono's UngrabWindow: that takes a managed lock the stuck thread may hold
		private static void RunUngrab()
		{
			while(true)
			{
				ungrabwanted.WaitOne();
				try
				{
					if(ungrabsend) XUngrabPointer(monodisplay, IntPtr.Zero);
					XFlush(monodisplay);
				}
				catch(Exception) { }
				ungrabbusy = false;
				ungrabdone.Set();
			}
		}

		[DllImport("BuilderNative.dll", CallingConvention = CallingConvention.Cdecl)]
		private static extern int MouseInput_StallRelease(bool release);

		[DllImport(LIBX11)]
		private static extern int XUngrabPointer(IntPtr display, IntPtr time);

		[DllImport(LIBX11)]
		private static extern int XFlush(IntPtr display);
	}

	// Test hook: with UDB_DEBUG_STALL_FILE set, a file there holding a number of ms freezes the UI thread that long
	internal static class DebugStall
	{
		private const int MAX_MS = 60000;

		private static readonly string path = Environment.GetEnvironmentVariable("UDB_DEBUG_STALL_FILE");
		private static DateTime handled;

		public static void Poll()
		{
			if(string.IsNullOrEmpty(path)) return;
			int ms;
			try
			{
				if(!File.Exists(path)) return;
				DateTime written = File.GetLastWriteTimeUtc(path);
				if(written == handled) return;

				// A file caught mid-write is left for the next poll
				if(!int.TryParse(File.ReadAllText(path).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out ms)) return;

				handled = written;
			}
			catch(IOException) { return; }
			catch(UnauthorizedAccessException) { return; }

			// A file that can't be deleted is acted on once per write
			try
			{
				File.Delete(path);
				handled = new DateTime();
			}
			catch(IOException) { }
			catch(UnauthorizedAccessException) { }

			ms = Math.Max(1, Math.Min(MAX_MS, ms));
			General.WriteLogLine("Debug stall: " + ms.ToString(CultureInfo.InvariantCulture) + " ms");
			Thread.Sleep(ms);
		}
	}
}
