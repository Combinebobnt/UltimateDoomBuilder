#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

#endregion

namespace CodeImp.DoomBuilder
{
	// When a UI thread stall gets sampled: once each at 3, 10 and 30 s without a ping. No threads, time is passed in
	internal sealed class HangPolicy
	{
		internal static readonly long[] ThresholdsMs = { 3000, 10000, 30000 };

		private bool armed;
		private long lastping;
		private int sampled;

		public void Arm(long now)
		{
			armed = true;
			lastping = now;
			sampled = 0;
		}

		// The sample number (1 to 3) when this stall crossed a threshold it wasn't sampled at yet, else 0
		public int Check(long now)
		{
			if(!armed || sampled >= ThresholdsMs.Length || now - lastping <= ThresholdsMs[sampled]) return 0;
			return ++sampled;
		}

		// How many samples the stall that just ended had
		public int Ping(long now)
		{
			if(!armed) return 0;
			int n = sampled;
			sampled = 0;
			lastping = now;
			return n;
		}

		// The whole process was frozen (SIGSTOP, a debugger, a VM pause): the time away is no UI thread stall
		public void Resync(long now)
		{
			if(armed) lastping = now;
		}

		public long StallMs(long now)
		{
			return now - lastping;
		}

		public void Disarm()
		{
			armed = false;
			sampled = 0;
		}
	}

	internal sealed class DumpThread
	{
		public string Name;
		public readonly List<string> Frames = new List<string>();
		public bool Closed; // a blank line, the next thread or the end of a closed file followed it, so no frame is missing
	}

	// Reads Mono's thread dump: a block per thread, starting with its quoted name, then "  at " frame lines
	internal static class MonoThreadDump
	{
		// complete: the writer closed the file, so a block running to its end is whole (Mono writes no trailer)
		public static List<DumpThread> Parse(string text, bool complete = false)
		{
			List<DumpThread> threads = new List<DumpThread>();
			DumpThread current = null;
			string[] lines = (text ?? "").Split('\n');
			for(int i = 0; i < lines.Length; i++)
			{
				string line = lines[i].TrimEnd('\r');
				if(line.StartsWith("\""))
				{
					if(current != null) current.Closed = true;
					int close = line.IndexOf('"', 1);
					if(close < 0) { current = null; continue; }
					current = new DumpThread { Name = line.Substring(1, close - 1) };
					threads.Add(current);

					// The innermost frame shares the name's line
					string rest = line.Substring(close + 1).Trim();
					if(rest.StartsWith("at ")) current.Frames.Add(Clean(rest));
				}
				else if(current != null && line.StartsWith("  at "))
				{
					current.Frames.Add(Clean(line));
				}
				else if(line.Trim().Length == 0)
				{
					// The split's last piece is no line, so a file cut just after a frame leaves its block open, unless the writer closed the file
					if(current != null && (i < lines.Length - 1 || complete)) current.Closed = true;
					current = null;
				}
			}
			if(complete && current != null) current.Closed = true;
			return threads;
		}

		// Drops "at " and the " in <module id>:0" suffix; offsets and any file:line stay
		public static string Clean(string frame)
		{
			string f = frame.Trim();
			if(f.StartsWith("at ")) f = f.Substring(3);
			int i = f.LastIndexOf(" in <", StringComparison.Ordinal);
			if(i >= 0 && f.EndsWith(">:0") && f.Length - i == " in <".Length + 32 + ">:0".Length) f = f.Substring(0, i);
			return f;
		}

		public static DumpThread Find(List<DumpThread> threads, string name)
		{
			foreach(DumpThread t in threads) if(t.Name == name) return t;
			return null;
		}
	}

	internal sealed class TaskState
	{
		public string State;
		public string Wchan;
		public string Syscall;
		public long CpuMs = -1;
	}

	// A thread's kernel state from /proc, readable while that thread is stuck
	internal static class ProcTask
	{
		private const int SC_CLK_TCK = 2;
		private static long ticks;

		// State and utime+stime from a stat line; the name field before them can hold spaces and parentheses
		public static bool ParseStat(string line, out string state, out long cputicks)
		{
			state = null;
			cputicks = 0;
			int close = line != null ? line.LastIndexOf(')') : -1;
			if(close < 0) return false;
			string[] f = line.Substring(close + 1).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
			long utime, stime;
			if(f.Length < 13 || !long.TryParse(f[11], NumberStyles.Integer, CultureInfo.InvariantCulture, out utime)
			   || !long.TryParse(f[12], NumberStyles.Integer, CultureInfo.InvariantCulture, out stime)) return false;
			state = f[0];
			cputicks = utime + stime;
			return true;
		}

		public static TaskState Read(int tid)
		{
			string dir = "/proc/self/task/" + tid.ToString(CultureInfo.InvariantCulture) + "/";
			TaskState s = new TaskState();
			string state;
			long cpu;
			if(ParseStat(ReadSmall(dir + "stat"), out state, out cpu))
			{
				s.State = state;
				s.CpuMs = cpu * 1000 / TicksPerSecond();
			}
			s.Wchan = ReadSmall(dir + "wchan");
			string sys = ReadSmall(dir + "syscall");
			if(sys != null)
			{
				int space = sys.IndexOf(' ');
				s.Syscall = space > 0 ? sys.Substring(0, space) : sys.Trim();
			}
			return s;
		}

		// Every OS thread as name:state:wchan, equal ones grouped as *N
		public static string Summary()
		{
			List<string> order = new List<string>();
			Dictionary<string, int> counts = new Dictionary<string, int>();
			foreach(string dir in Directory.GetDirectories("/proc/self/task"))
			{
				string comm = ReadSmall(Path.Combine(dir, "comm"));
				string state;
				long cpu;
				if(comm == null || !ParseStat(ReadSmall(Path.Combine(dir, "stat")), out state, out cpu)) continue;
				string key = Escape(comm.Trim()) + ":" + state + ":" + Escape((ReadSmall(Path.Combine(dir, "wchan")) ?? "?").Trim());
				int n;
				if(counts.TryGetValue(key, out n)) counts[key] = n + 1;
				else { counts[key] = 1; order.Add(key); }
			}
			List<string> parts = new List<string>(order.Count);
			foreach(string key in order) parts.Add(counts[key] > 1 ? key + "*" + counts[key].ToString(CultureInfo.InvariantCulture) : key);
			return string.Join(",", parts.ToArray());
		}

		private static string Escape(string s)
		{
			return s.Replace(':', '_').Replace(',', '_').Replace('*', '_');
		}

		private static string ReadSmall(string path)
		{
			try { return File.ReadAllText(path).TrimEnd('\n'); }
			catch(Exception) { return null; }
		}

		private static long TicksPerSecond()
		{
			if(ticks > 0) return ticks;
			long t = 0;
			try { t = (long)sysconf(SC_CLK_TCK); }
			catch(Exception) { }
			ticks = t > 0 ? t : 100;
			return ticks;
		}

		[DllImport("libc")]
		private static extern IntPtr sysconf(int name);
	}

	internal sealed class HangSample
	{
		public int N;
		public double GapMs;
		public TaskState Proc;
		public string Tasks;
		public string Stack; // the status word when there are no frames
		public List<string> Frames;
		public List<DumpThread> Threads;
		public string DumpFile;
		public double DumpMs = -1;
		public bool Late; // the stack came from an earlier sample's file, left late by a stuck finalizer
	}

	internal sealed class DumpRead
	{
		public string Status;
		public List<string> Frames;
		public List<DumpThread> Threads;
		public string File; // kept, for unparsed
		public string Name; // the file read and deleted, for ok
	}

	// Samples the UI thread while the interaction log's heartbeat stops pinging: its /proc state, then a Mono thread
	// dump written to a private directory. Its thread touches no UI state and writes only through TryWriteAt.
	internal static class HangWatchdog
	{
		internal const string UI_THREAD = "Main Application";
		internal const string THREAD_NAME = "UI hang watchdog";
		private const int POLL_MS = 250;
		private const int FROZEN_MS = 2000; // a poll's sleep this much over means the whole process was stopped
		private const int WRITE_WAIT_MS = 500;
		private const int DUMP_POLL_MS = 15;
		private const int DUMP_DEADLINE_MS = 2000;
		private const int KEEP_DUMPS = 20;
		private const int STACK_FRAMES = 60;
		private const int THREAD_FRAMES = 20;
		private const string DUMP_EXT = ".tdump";

		// Threads whose stacks say nothing about a hang
		private static readonly string[] quietthreads = { UI_THREAD, THREAD_NAME, "Pointer stall watchdog", "Pointer stall ungrab", "Finalizer" };

		private static readonly object sync = new object();
		private static readonly HangPolicy policy = new HangPolicy();
		private static readonly Stopwatch clock = Stopwatch.StartNew();
		private static readonly HashSet<string> pending = new HashSet<string>();
		private static Thread thread;
		private static string uiname = UI_THREAD;
		private static int uitid;
		private static string dumpdir;
		private static string nodump = "unavailable";
		private static volatile bool armed;
		private static volatile int epoch;
		private static volatile bool warmdone;
		private static string readystatus;
		private static double readyms;
		private static int readyepoch = -1;
		private static List<string> lastframes;

		internal static bool IsCurrent(int lineepoch)
		{
			return armed && lineepoch == epoch;
		}

		internal static int Epoch { get { return epoch; } }

		// On the UI thread, at every heartbeat start
		public static void Arm()
		{
			if(thread == null)
			{
				try { Start(); }
				catch(Exception) { }
			}
			ArmEpoch();
		}

		// The arm state alone, with no thread: also the tests' entry point
		internal static void ArmEpoch()
		{
			lock(sync)
			{
				epoch++;
				policy.Arm(clock.ElapsedMilliseconds);
				armed = true;
			}
		}

		// The heartbeat's tick; returns how many samples the stall it ends had
		public static int Ping()
		{
			if(!armed) return 0;
			lock(sync) return policy.Ping(clock.ElapsedMilliseconds);
		}

		public static void Disarm()
		{
			lock(sync)
			{
				armed = false;
				epoch++;
				policy.Disarm();
			}
		}

		private static void Start()
		{
			if(Thread.CurrentThread.Name != null) uiname = Thread.CurrentThread.Name;
			if(IsUnix())
			{
				uitid = CurrentTid();
				dumpdir = SetupDump(out nodump);
			}
			thread = new Thread(Run) { IsBackground = true, Name = THREAD_NAME };
			thread.Start();
		}

		private static bool IsUnix()
		{
			return Environment.OSVersion.Platform == PlatformID.Unix;
		}

		// The calling thread's kernel id, or 0; glibc before 2.30 has no gettid wrapper, and /proc/thread-self needs no syscall
		internal static int CurrentTid()
		{
			int tid = 0;
			try { tid = gettid(); }
			catch(Exception)
			{
				try
				{
					string stat = File.ReadAllText("/proc/thread-self/stat");
					int space = stat.IndexOf(' ');
					if(space <= 0 || !int.TryParse(stat.Substring(0, space), NumberStyles.Integer, CultureInfo.InvariantCulture, out tid)) tid = 0;
				}
				catch(Exception) { }
			}
			return tid > 0 && Directory.Exists("/proc/self/task/" + tid.ToString(CultureInfo.InvariantCulture)) ? tid : 0;
		}

		private static string SetupDump(out string status)
		{
			status = "unavailable";
			if(Type.GetType("Mono.Runtime") == null) return null;
			if(Environment.GetEnvironmentVariable("UDB_HANG_DUMP") == "0") { status = "off"; return null; }
			try
			{
				string dir = Path.Combine(General.SettingsPath, "hangdumps");
				if(!SetDumpDir(dir)) return null;
				string[] kept = Directory.GetFiles(dir, "*" + DUMP_EXT);
				Array.Sort(kept, StringComparer.Ordinal);
				for(int i = 0; i < kept.Length - KEEP_DUMPS; i++) TryDelete(kept[i]);
				status = "ok";
				return dir;
			}
			catch(Exception) { return null; }
		}

		// Sends every later Mono thread dump (this watchdog's and a manual SIGQUIT's) to its own file in dir
		internal static bool SetDumpDir(string dir)
		{
			try
			{
				Directory.CreateDirectory(dir);
				return mini_parse_debug_option("thread-dump-dir=" + dir) == 1;
			}
			catch(Exception) { return false; }
		}

		private static void Run()
		{
			Warm();
			long lastloop = clock.ElapsedMilliseconds;
			while(true)
			{
				Thread.Sleep(POLL_MS);
				try
				{
					int n, ep;
					double gap;
					bool ready;
					lock(sync)
					{
						long now = clock.ElapsedMilliseconds;
						if(now - lastloop > POLL_MS + FROZEN_MS) policy.Resync(now);
						n = policy.Check(now);
						gap = policy.StallMs(now);
						ep = epoch;
						ready = armed && readyepoch != ep;
						if(ready) readyepoch = ep;
					}
					int generation = InteractionLog.Generation;
					if(ready) InteractionLog.HangReady(InteractionLog.Now, generation, ep, readystatus, readyms);
					if(n > 0) Sample(n, gap, generation, ep);
					InteractionLog.FlushHang(WRITE_WAIT_MS);
				}
				catch(Exception) { }
				lastloop = clock.ElapsedMilliseconds; // after a sample's own work, so only the sleep is timed
			}
		}

		private static HangSample Sample(int n, double gap, int generation, int ep)
		{
			double t = InteractionLog.Now;
			HangSample s = Capture(n, uiname, uitid, dumpdir, nodump, n == 1, FileLength);
			s.GapMs = gap;
			if(n == 1) lastframes = null;
			Emit(s, t, generation, ep, lastframes);
			if(s.Frames != null) lastframes = s.Frames;
			return s;
		}

		// Mono compiles a method and a native call's wrapper at the first call, which a hang may block: one full sample
		// of the running UI thread runs here, written nowhere. Its outcome is what every hang-ready line reports
		private static void Warm()
		{
			Stopwatch sw = Stopwatch.StartNew();
			string status;
			try
			{
				InteractionLog.BeginHangDryRun();
				try
				{
					HangSample s = Sample(1, 0, 0, 0);
					status = s.Frames != null ? "ok" : s.Stack;
					s.N = 2;
					Emit(s, 0, 0, 0, s.Frames);
					InteractionLog.HangReady(0, 0, 0, status, 0);
				}
				finally
				{
					InteractionLog.EndHangDryRun();
					lastframes = null;
				}
				HangPolicy scratch = new HangPolicy();
				scratch.Arm(0);
				scratch.Check(HangPolicy.ThresholdsMs[0] + 1);
				scratch.Ping(HangPolicy.ThresholdsMs[0] + 2);
			}
			catch(Exception) { status = "error"; }
			readyms = sw.Elapsed.TotalMilliseconds;
			readystatus = status;
			warmdone = true;
		}

		internal static bool WarmedUp { get { return warmdone; } }

		// One sample of the named thread: /proc first (the dump interrupts its blocked syscall), then the dump
		internal static HangSample Capture(int n, string target, int tid, string dir, string nodumpstatus, bool tasks, Func<string, long> restat)
		{
			HangSample s = new HangSample { N = n };
			try
			{
				if(tid > 0) s.Proc = ProcTask.Read(tid);
				if(tasks && tid > 0) s.Tasks = ProcTask.Summary();
			}
			catch(Exception) { }
			if(dir == null)
			{
				s.Stack = nodumpstatus;
				return s;
			}
			try
			{
				HashSet<string> before = new HashSet<string>(DumpNames(dir));
				before.ExceptWith(pending);
				Stopwatch sw = Stopwatch.StartNew();
				DumpEnd end;
				List<string> fresh = RequestDump(dir, before, out end);
				s.DumpMs = sw.Elapsed.TotalMilliseconds;
				DumpRead read = null;
				if(end == DumpEnd.Stalled)
				{
					// The open file is never parsed as complete; a UI block followed by another header is still whole
					read = ReadDumps(dir, fresh, target, restat, p => true);
					if(read.Status != "ok") end = DumpEnd.None;
				}
				if(end == DumpEnd.None)
				{
					pending.UnionWith(fresh);
					s.Stack = "timeout";
					return s;
				}
				HashSet<string> late = new HashSet<string>(pending);
				pending.Clear();
				if(read == null) read = ReadDumps(dir, fresh, target, restat, DumpOpen);
				s.Stack = read.Status;
				s.Frames = read.Frames;
				s.Threads = read.Threads;
				s.DumpFile = read.File;
				if(read.Name != null && late.Contains(read.Name))
				{
					s.Late = true;
					s.DumpFile = read.Name;
				}
			}
			catch(Exception) { s.Stack = "error"; }
			return s;
		}

		private enum DumpEnd { Closed, Steady, Stalled, None }

		// The dump is done when the runtime closes its newest new file (no fd of this process links to it; checked before the length).
		// Without /proc/self/fd, the old guess: a non-zero size kept across two polls. A file still open at the deadline is Stalled.
		private static List<string> RequestDump(string dir, HashSet<string> before, out DumpEnd end)
		{
			mono_threads_request_thread_dump();
			Stopwatch sw = Stopwatch.StartNew();
			string newest = null;
			long last = -1;
			bool open = false;
			while(sw.ElapsedMilliseconds < DUMP_DEADLINE_MS)
			{
				Thread.Sleep(DUMP_POLL_MS);
				List<string> fresh = NewDumps(dir, before);
				if(fresh.Count == 0) continue;
				string name = fresh[fresh.Count - 1];
				string path = Path.Combine(dir, name);
				bool? writing = DumpOpen(path);
				long len = FileLength(path);
				if(writing == false && len > 0)
				{
					end = DumpEnd.Closed;
					return fresh;
				}
				if(writing == null && name == newest && len > 0 && len == last)
				{
					end = DumpEnd.Steady;
					return fresh;
				}
				open = writing == true;
				newest = name;
				last = len;
			}
			end = open ? DumpEnd.Stalled : DumpEnd.None;
			return NewDumps(dir, before);
		}

		// Whether an fd of this process links to the file; null when /proc/self/fd can't be read. Matched by name: links show resolved paths
		internal static bool? DumpOpen(string path)
		{
			try
			{
				string suffix = "/" + Path.GetFileName(path);
				byte[] buf = new byte[4096];
				foreach(string fd in Directory.GetFiles("/proc/self/fd"))
				{
					long n = (long)readlink(fd, buf, (IntPtr)buf.Length);
					if(n <= 0) continue;
					if(Encoding.UTF8.GetString(buf, 0, (int)n).EndsWith(suffix, StringComparison.Ordinal)) return true;
				}
				return false;
			}
			catch(Exception) { return null; }
		}

		// The newest file holding the target's block wins; it is deleted unless the block was cut off or the file grew
		internal static DumpRead ReadDumps(string dir, IList<string> names, string target, Func<string, long> restat, Func<string, bool?> writeropen)
		{
			for(int i = names.Count - 1; i >= 0; i--)
			{
				string path = Path.Combine(dir, names[i]);
				bool? open = writeropen(path);
				byte[] data = File.ReadAllBytes(path);
				List<DumpThread> threads = MonoThreadDump.Parse(Encoding.UTF8.GetString(data), open == false);
				DumpThread ui = MonoThreadDump.Find(threads, target);
				if(ui == null) continue;
				if(!ui.Closed || restat(path) != data.Length) return new DumpRead { Status = "unparsed", File = names[i] };
				TryDelete(path);
				return new DumpRead { Status = "ok", Frames = ui.Frames, Threads = threads, Name = names[i] };
			}
			return new DumpRead { Status = "unparsed", File = names.Count > 0 ? names[names.Count - 1] : null };
		}

		private static void Emit(HangSample s, double t, int generation, int ep, List<string> previous)
		{
			List<string> f = new List<string> { "n", s.N.ToString(CultureInfo.InvariantCulture), "gap_ms", InteractionLog.Ms(s.GapMs) };
			if(s.Proc != null)
			{
				Add(f, "state", s.Proc.State);
				Add(f, "wchan", s.Proc.Wchan);
				Add(f, "sys", s.Proc.Syscall);
				if(s.Proc.CpuMs >= 0) Add(f, "cpu_ms", s.Proc.CpuMs.ToString(CultureInfo.InvariantCulture));
			}
			if(s.Frames != null)
			{
				Add(f, "stack", JoinFrames(s.Frames, STACK_FRAMES));
				Add(f, "frames", s.Frames.Count.ToString(CultureInfo.InvariantCulture));
				if(previous != null && SameFrames(previous, s.Frames)) Add(f, "same", "1");
			}
			else
			{
				Add(f, "stack", s.Stack);
			}
			if(s.Late) Add(f, "late", "1");
			Add(f, "dump", s.DumpFile);
			if(s.DumpMs >= 0) Add(f, "dump_ms", InteractionLog.Ms(s.DumpMs));
			InteractionLog.Hang(t, generation, ep, f.ToArray());

			if(s.N == 1 && s.Tasks != null) InteractionLog.HangTasks(t, generation, ep, s.Tasks);
			if(s.N == 2 && s.Threads != null)
			{
				foreach(ThreadGroup g in GroupThreads(s.Threads))
				{
					string name = g.Count > 1 ? g.Name + "*" + g.Count.ToString(CultureInfo.InvariantCulture) : g.Name;
					InteractionLog.HangThread(t, generation, ep, name, g.Frames, g.Stack);
				}
			}
		}

		internal sealed class ThreadGroup
		{
			public string Name;
			public int Frames;
			public string Stack;
			public int Count;
		}

		// The other threads worth a line: none with no managed frames, and equal name and stack once (a pool's idle workers)
		internal static List<ThreadGroup> GroupThreads(List<DumpThread> threads)
		{
			List<ThreadGroup> groups = new List<ThreadGroup>();
			Dictionary<string, ThreadGroup> bykey = new Dictionary<string, ThreadGroup>();
			foreach(DumpThread other in threads)
			{
				if(other.Frames.Count == 0 || Array.IndexOf(quietthreads, other.Name) >= 0 || other.Name == uiname) continue;
				string stack = JoinFrames(other.Frames, THREAD_FRAMES);
				string key = other.Name + "\n" + stack;
				ThreadGroup g;
				if(bykey.TryGetValue(key, out g)) { g.Count++; continue; }
				g = new ThreadGroup { Name = other.Name, Frames = other.Frames.Count, Stack = stack, Count = 1 };
				bykey[key] = g;
				groups.Add(g);
			}
			return groups;
		}

		private static void Add(List<string> f, string key, string value)
		{
			if(string.IsNullOrEmpty(value)) return;
			f.Add(key);
			f.Add(value);
		}

		private static string JoinFrames(List<string> frames, int max)
		{
			return string.Join(" | ", frames.GetRange(0, Math.Min(max, frames.Count)).ToArray());
		}

		private static bool SameFrames(List<string> a, List<string> b)
		{
			if(a.Count != b.Count) return false;
			for(int i = 0; i < a.Count; i++) if(a[i] != b[i]) return false;
			return true;
		}

		private static List<string> DumpNames(string dir)
		{
			List<string> names = new List<string>();
			foreach(string path in Directory.GetFiles(dir, "*" + DUMP_EXT)) names.Add(Path.GetFileName(path));
			names.Sort(StringComparer.Ordinal); // names are timestamps
			return names;
		}

		private static List<string> NewDumps(string dir, HashSet<string> before)
		{
			List<string> names = DumpNames(dir);
			names.RemoveAll(before.Contains);
			return names;
		}

		private static long FileLength(string path)
		{
			try { return new FileInfo(path).Length; }
			catch(Exception) { return -1; }
		}

		private static void TryDelete(string path)
		{
			try { File.Delete(path); }
			catch(Exception) { }
		}

		[DllImport("__Internal")]
		private static extern void mono_threads_request_thread_dump();

		[DllImport("__Internal")]
		private static extern int mini_parse_debug_option([MarshalAs(UnmanagedType.LPStr)] string option);

		[DllImport("libc")]
		private static extern int gettid();

		[DllImport("libc", SetLastError = true)]
		private static extern IntPtr readlink(string path, byte[] buf, IntPtr size);
	}
}
