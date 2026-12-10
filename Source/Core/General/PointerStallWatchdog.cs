#region ================== Namespaces

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

#endregion

namespace CodeImp.DoomBuilder
{
	// What a stall release did, handed to the UI thread once it runs again
	internal sealed class PointerStallResume
	{
		public readonly long GapMs;
		public readonly int Cursor;

		public PointerStallResume(long gapms, int cursor)
		{
			GapMs = gapms;
			Cursor = cursor;
		}

		// The log line; "showed the cursor" only when the native call reported it shown
		public string Describe(bool unlocked)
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
			return "Visual mode: the UI thread stalled " + GapMs.ToString(CultureInfo.InvariantCulture) + " ms; " + cursor
				+ (unlocked ? "; left the cursor unlocked" : "") + ".";
		}

		// The interaction log's cursor field: 1 shown, 0 still hidden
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
		public bool ReleaseDone(int cursor)
		{
			if(state != State.Releasing) return false;
			state = State.Released;
			this.cursor = cursor;
			return true;
		}

		// The resume is returned only once the release has finished
		public PointerStallResume Ping(long now)
		{
			if(state == State.Disarmed) return null;
			PointerStallResume resume = null;
			if(state == State.Released)
			{
				resume = new PointerStallResume(now - stallstart, cursor);
				state = State.Armed;
			}
			lastping = now;
			return resume;
		}

		public PointerStallResume Disarm(long now)
		{
			PointerStallResume resume = (state == State.Released ? new PointerStallResume(now - stallstart, cursor) : null);
			state = State.Disarmed;
			return resume;
		}
	}

	// Shows the hidden cursor again when the UI thread stops pinging while Visual mode holds the pointer.
	// The watchdog thread logs nothing and touches no UI state, so it works while the UI thread is stuck.
	internal static class PointerStallWatchdog
	{
		// Native results of MouseInput_StallRelease, plus Failed for a call that threw
		public const int CursorShown = 0;
		public const int CursorHidden = 1;
		public const int CursorNothing = 2;
		public const int CursorBusy = -1;
		public const int CursorFailed = -2;

		private const int POLL_MS = 250;

		private static readonly object sync = new object();
		private static readonly PointerStallPolicy policy = new PointerStallPolicy();
		private static readonly Stopwatch clock = Stopwatch.StartNew();
		private static Thread thread;
		private static bool unavailable;
		private static volatile bool armed;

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

		// Hides the cursor again after a release, when the pointer stays captured
		public static void Rehide()
		{
			try { MouseInput_StallRelease(false); }
			catch(Exception) { }
		}

		// Binds and compiles the release path now: a hang may leave the runtime unable to do either
		private static bool Start()
		{
			try
			{
				BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
				Marshal.Prelink(typeof(PointerStallWatchdog).GetMethod("MouseInput_StallRelease", flags));
				foreach(string name in new[] { "Run", "Release" })
					RuntimeHelpers.PrepareMethod(typeof(PointerStallWatchdog).GetMethod(name, flags).MethodHandle);
			}
			catch(Exception e)
			{
				unavailable = true;
				General.WriteLogLine("Visual mode: no stall watchdog for the pointer (" + e.GetType().Name + ": " + e.Message + ").");
				return false;
			}

			thread = new Thread(Run) { IsBackground = true, Name = "Pointer stall watchdog" };
			thread.Start();
			return true;
		}

		private static void Run()
		{
			while(true)
			{
				Thread.Sleep(POLL_MS);
				bool release;
				lock(sync) release = policy.Check(clock.ElapsedMilliseconds);
				if(!release) continue;

				int cursor = Release();
				bool kept;
				lock(sync) kept = policy.ReleaseDone(cursor);
				if(!kept) Rehide();
			}
		}

		private static int Release()
		{
			try { return MouseInput_StallRelease(true); }
			catch(Exception) { return CursorFailed; }
		}

		[DllImport("BuilderNative.dll", CallingConvention = CallingConvention.Cdecl)]
		private static extern int MouseInput_StallRelease(bool release);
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
