using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using CodeImp.DoomBuilder;

namespace Builder.Tests
{
	public class HangWatchdogTests
	{
		private static readonly long[] T = HangPolicy.ThresholdsMs;

		// A dump in Mono's format: the innermost frame shares the name's line, and each frame ends in its module id
		private const string DUMP =
			"\n\"Main Application\"  at <unknown> <0xffffffff>\n" +
			"  at (wrapper managed-to-native) Sample.Native.wait_for_it (intptr,int) [0x0000c] in <0123456789abcdef0123456789abcdef>:0\n" +
			"  at Sample.Editor.Redraw () [0x0002a] in <0123456789abcdef0123456789abcdef>:0\n" +
			"  at Sample.Editor.Main (string[]) [0x000b6] in /src/Editor.cs:42\n" +
			"\n\"Worker\"  at Sample.Worker.Loop () [0x00006] in <fedcba9876543210fedcba9876543210>:0\n" +
			"  at System.Threading.ThreadHelper.ThreadStart () [0x00008] in <fedcba9876543210fedcba9876543210>:0\n" +
			"\n\"Finalizer\"\n";

		[Fact]
		public void PolicySamplesOncePerThresholdAndNeverWhileDisarmed()
		{
			HangPolicy p = new HangPolicy();
			Assert.Equal(0, p.Check(T[2] * 10));

			p.Arm(1000);
			Assert.Equal(0, p.Check(1000 + T[0]));
			Assert.Equal(1, p.Check(1000 + T[0] + 1));
			Assert.Equal(0, p.Check(1000 + T[0] + 500));
			Assert.Equal(2, p.Check(1000 + T[1] + 1));
			Assert.Equal(3, p.Check(1000 + T[2] + 1));
			Assert.Equal(0, p.Check(1000 + T[2] * 10));

			// The ping ends the stall with its count and starts the next one fresh
			Assert.Equal(3, p.Ping(1000 + T[2] * 10));
			Assert.Equal(0, p.Ping(1000 + T[2] * 10 + 100));
			Assert.Equal(1, p.Check(1000 + T[2] * 10 + 100 + T[0] + 1));

			p.Disarm();
			Assert.Equal(0, p.Check(T[2] * 100));
			Assert.Equal(0, p.Ping(T[2] * 100));
		}

		[Fact]
		public void PolicyResyncDropsTimeTheProcessWasFrozen()
		{
			HangPolicy p = new HangPolicy();
			p.Arm(0);
			p.Resync(T[2] * 2);
			Assert.Equal(0, p.Check(T[2] * 2 + T[0]));
			Assert.Equal(1, p.Check(T[2] * 2 + T[0] + 1));
		}

		[Fact]
		public void DumpBlockCutAfterAFrameIsNotClosed()
		{
			Assert.True(MonoThreadDump.Find(MonoThreadDump.Parse(DUMP), "Main Application").Closed);
			Assert.True(MonoThreadDump.Find(MonoThreadDump.Parse(DUMP), "Worker").Closed);

			string cut = DUMP.Substring(0, DUMP.IndexOf("  at Sample.Editor.Main", StringComparison.Ordinal));
			DumpThread ui = MonoThreadDump.Find(MonoThreadDump.Parse(cut), "Main Application");
			Assert.Equal(3, ui.Frames.Count);
			Assert.False(ui.Closed);

			// Once the writer closed the file, the end of the text ends the block, with or without a final newline
			Assert.True(MonoThreadDump.Find(MonoThreadDump.Parse(cut, true), "Main Application").Closed);
			Assert.False(MonoThreadDump.Find(MonoThreadDump.Parse(DUMP.TrimEnd('\n')), "Finalizer").Closed);
			Assert.True(MonoThreadDump.Find(MonoThreadDump.Parse(DUMP.TrimEnd('\n'), true), "Finalizer").Closed);

			string dir = ScratchDir();
			try
			{
				File.WriteAllText(Path.Combine(dir, "c.tdump"), cut);
				DumpRead read = HangWatchdog.ReadDumps(dir, new[] { "c.tdump" }, "Main Application", p => new FileInfo(p).Length, p => true);
				Assert.Equal("unparsed", read.Status);
				Assert.Equal("c.tdump", read.File);
				Assert.True(File.Exists(Path.Combine(dir, "c.tdump")));

				DumpRead closed = HangWatchdog.ReadDumps(dir, new[] { "c.tdump" }, "Main Application", p => new FileInfo(p).Length, p => false);
				Assert.Equal("ok", closed.Status);
				Assert.Equal(3, closed.Frames.Count);
				Assert.False(File.Exists(Path.Combine(dir, "c.tdump")));
			}
			finally { Directory.Delete(dir, true); }
		}

		[Fact]
		public void TrailingBlockOfAClosedDumpIsComplete()
		{
			// Mono writes no trailer: with the target's block last, the file ends on its last frame line
			string last =
				"\n\"Finalizer\"\n" +
				"\n\"Worker\"  at Sample.Worker.Loop () [0x00006] in <fedcba9876543210fedcba9876543210>:0\n" +
				"  at System.Threading.ThreadHelper.ThreadStart () [0x00008] in <fedcba9876543210fedcba9876543210>:0\n" +
				"\n\"Main Application\"  at <unknown> <0xffffffff>\n" +
				"  at (wrapper managed-to-native) Sample.Native.wait_for_it (intptr,int) [0x0000c] in <0123456789abcdef0123456789abcdef>:0\n" +
				"  at Sample.Editor.Redraw () [0x0002a] in <0123456789abcdef0123456789abcdef>:0\n" +
				"  at Sample.Editor.Main (string[]) [0x000b6] in /src/Editor.cs:42\n";
			string dir = ScratchDir();
			try
			{
				// No fd view means no proof the writer finished
				File.WriteAllText(Path.Combine(dir, "d.tdump"), last);
				DumpRead unknown = HangWatchdog.ReadDumps(dir, new[] { "d.tdump" }, "Main Application", p => new FileInfo(p).Length, p => null);
				Assert.Equal("unparsed", unknown.Status);
				Assert.True(File.Exists(Path.Combine(dir, "d.tdump")));

				DumpRead read = HangWatchdog.ReadDumps(dir, new[] { "d.tdump" }, "Main Application", p => new FileInfo(p).Length, p => false);
				Assert.Equal("ok", read.Status);
				Assert.Equal(4, read.Frames.Count);
				Assert.Equal("Sample.Editor.Main (string[]) [0x000b6] in /src/Editor.cs:42", read.Frames[3]);
				Assert.Equal(3, read.Threads.Count);
				Assert.False(File.Exists(Path.Combine(dir, "d.tdump")));
			}
			finally { Directory.Delete(dir, true); }
		}

		[Fact]
		public void DumpOpenSeesThisProcessesWriter()
		{
			if(Environment.OSVersion.Platform != PlatformID.Unix) return;
			string dir = ScratchDir();
			string link = dir + "-link";
			bool linked = false;
			try
			{
				string path = Path.Combine(dir, "e.tdump");
				using(FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
				{
					fs.WriteByte(1);
					Assert.Equal(true, HangWatchdog.DumpOpen(path));
				}
				Assert.Equal(false, HangWatchdog.DumpOpen(path));
				Assert.Equal(false, HangWatchdog.DumpOpen(Path.Combine(dir, "missing.tdump")));

				// Opened through a symlinked dir, the fd's link shows the resolved path, not the name it was opened by
				try { linked = symlink(dir, link) == 0; }
				catch(Exception) { }
				if(linked)
				{
					string viapath = Path.Combine(link, "f.tdump");
					using(FileStream fs = new FileStream(viapath, FileMode.Create, FileAccess.Write))
					{
						fs.WriteByte(1);
						Assert.Equal(true, HangWatchdog.DumpOpen(viapath));
					}
					Assert.Equal(false, HangWatchdog.DumpOpen(viapath));
				}
			}
			finally
			{
				if(linked) unlink(link);
				Directory.Delete(dir, true);
			}
		}

		[System.Runtime.InteropServices.DllImport("libc")]
		private static extern int symlink(string target, string linkpath);

		[System.Runtime.InteropServices.DllImport("libc")]
		private static extern int unlink(string path);

		[Fact]
		public void OtherThreadsWithEqualStacksShareALineAndEmptyOnesAreSkipped()
		{
			string pool = "\n\"Pool\"  at Sample.Pool.Wait () [0x00001] in <0123456789abcdef0123456789abcdef>:0\n";
			List<DumpThread> threads = MonoThreadDump.Parse(DUMP + pool + pool + "\n\"Idle\"\n" + pool.Replace("Wait", "Run"));
			List<HangWatchdog.ThreadGroup> groups = HangWatchdog.GroupThreads(threads);
			Assert.Equal(3, groups.Count);
			Assert.Equal("Worker", groups[0].Name);
			Assert.Equal("Pool", groups[1].Name);
			Assert.Equal(2, groups[1].Count);
			Assert.Equal("Sample.Pool.Wait () [0x00001]", groups[1].Stack);
			Assert.Equal(1, groups[2].Count);
			Assert.Equal("Sample.Pool.Run () [0x00001]", groups[2].Stack);
		}

		[Fact]
		public void QueuedLinesWaitForTheLockOnceAndStaleDropsLeaveNoCount()
		{
			HangWatchdog.Disarm();
			string dir = ScratchDir();
			string path = Path.Combine(dir, InteractionLog.FILE_NAME);
			object writelock = typeof(InteractionLog).GetField("writelock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null);
			ManualResetEvent held = new ManualResetEvent(false), release = new ManualResetEvent(false);
			Thread holder = new Thread(() => { lock(writelock) { held.Set(); release.WaitOne(); } }) { IsBackground = true };
			try
			{
				Assert.True(InteractionLog.Open(path));
				HangWatchdog.ArmEpoch();
				int gen = InteractionLog.Generation, ep = HangWatchdog.Epoch;
				holder.Start();
				Assert.True(held.WaitOne(5000));

				// The editor's thread holds the lock: one wait, then the rest queue without one, past the queue's size
				var sw = System.Diagnostics.Stopwatch.StartNew();
				for(int i = 0; i < 20; i++) Assert.False(InteractionLog.TryWriteAt(i, "hang-thread", 300, gen, ep, "n", "2"));
				Assert.True(sw.ElapsedMilliseconds < 1500, sw.ElapsedMilliseconds + " ms");

				// A toggle makes them stale; they and their dropped count go, and the next line carries no count
				HangWatchdog.ArmEpoch();
				release.Set();
				holder.Join(5000);
				Assert.True(InteractionLog.FlushHang(1000));
				Assert.True(InteractionLog.TryWriteAt(50, "hang-ready", 1000, gen, HangWatchdog.Epoch, "stack", "ok"));
				InteractionLog.Stop();

				string[] lines = File.ReadAllLines(path);
				Assert.Equal(2, lines.Length);
				Assert.Equal("t=50.0\tev=hang-ready\tstack=ok", lines[0]);
			}
			finally
			{
				release.Set();
				InteractionLog.Stop();
				HangWatchdog.Disarm();
				Directory.Delete(dir, true);
			}
		}

		[Fact]
		public void DumpParsesEachThreadAndCleansFrames()
		{
			List<DumpThread> threads = MonoThreadDump.Parse(DUMP);
			Assert.Equal(3, threads.Count);

			DumpThread ui = MonoThreadDump.Find(threads, "Main Application");
			Assert.NotNull(ui);
			Assert.Equal(4, ui.Frames.Count);
			Assert.Equal("<unknown> <0xffffffff>", ui.Frames[0]);
			Assert.Equal("(wrapper managed-to-native) Sample.Native.wait_for_it (intptr,int) [0x0000c]", ui.Frames[1]);
			Assert.Equal("Sample.Editor.Redraw () [0x0002a]", ui.Frames[2]);
			Assert.Equal("Sample.Editor.Main (string[]) [0x000b6] in /src/Editor.cs:42", ui.Frames[3]);

			Assert.Equal("Sample.Worker.Loop () [0x00006]", MonoThreadDump.Find(threads, "Worker").Frames[0]);
			Assert.Empty(MonoThreadDump.Find(threads, "Finalizer").Frames);
			Assert.Null(MonoThreadDump.Find(threads, "Somebody else"));
		}

		[Fact]
		public void DumpFileIsDeletedOnlyWhenItStayedTheSizeItWasRead()
		{
			string dir = ScratchDir();
			try
			{
				File.WriteAllText(Path.Combine(dir, "a.tdump"), DUMP);
				DumpRead grew = HangWatchdog.ReadDumps(dir, new[] { "a.tdump" }, "Main Application", p => new FileInfo(p).Length + 1, p => false);
				Assert.Equal("unparsed", grew.Status);
				Assert.Equal("a.tdump", grew.File);
				Assert.Null(grew.Frames);
				Assert.True(File.Exists(Path.Combine(dir, "a.tdump")));

				// The newest file with the thread's block wins; one without it is kept
				File.WriteAllText(Path.Combine(dir, "b.tdump"), "\n\"Finalizer\"\n");
				DumpRead read = HangWatchdog.ReadDumps(dir, new[] { "a.tdump", "b.tdump" }, "Main Application", p => new FileInfo(p).Length, p => false);
				Assert.Equal("ok", read.Status);
				Assert.Equal(4, read.Frames.Count);
				Assert.False(File.Exists(Path.Combine(dir, "a.tdump")));
				Assert.True(File.Exists(Path.Combine(dir, "b.tdump")));

				DumpRead none = HangWatchdog.ReadDumps(dir, new[] { "b.tdump" }, "Main Application", p => new FileInfo(p).Length, p => false);
				Assert.Equal("unparsed", none.Status);
				Assert.Equal("b.tdump", none.File);
			}
			finally { Directory.Delete(dir, true); }
		}

		[Fact]
		public void StatParsesPastANameWithSpacesAndParentheses()
		{
			string state;
			long ticks;
			Assert.True(ProcTask.ParseStat("4242 (a b) c)) S 1 4242 4242 0 -1 4194560 100 0 0 0 7 5 0 0 20 0 1 0", out state, out ticks));
			Assert.Equal("S", state);
			Assert.Equal(12, ticks);
			Assert.False(ProcTask.ParseStat("garbage", out state, out ticks));
			Assert.False(ProcTask.ParseStat(null, out state, out ticks));
		}

		[Fact]
		public void WatchdogLinesFromAnEarlierSessionOrArmAreDropped()
		{
			HangWatchdog.Disarm(); // safe with no Arm
			string dir = ScratchDir();
			string path = Path.Combine(dir, InteractionLog.FILE_NAME);
			try
			{
				Assert.True(InteractionLog.Open(path));
				HangWatchdog.ArmEpoch();
				int gen = InteractionLog.Generation, ep = HangWatchdog.Epoch;
				Assert.True(InteractionLog.TryWriteAt(1, "hang", 100, gen, ep, "n", "1"));
				InteractionLog.TryWriteAt(2, "hang", 100, gen - 1, ep, "n", "2");
				InteractionLog.TryWriteAt(3, "hang", 100, gen, ep - 1, "n", "3");
				HangWatchdog.ArmEpoch();
				InteractionLog.TryWriteAt(4, "hang", 100, gen, ep, "n", "4");
				InteractionLog.TryWriteAt(5, "hang", 100, gen, HangWatchdog.Epoch, "n", "5");
				InteractionLog.Stop();
				InteractionLog.TryWriteAt(6, "hang", 100, gen, HangWatchdog.Epoch, "n", "6");

				string[] lines = File.ReadAllLines(path);
				Assert.Equal(3, lines.Length);
				Assert.Equal("t=1.0\tev=hang\tn=1", lines[0]);
				Assert.Equal("t=5.0\tev=hang\tn=5", lines[1]);
				Assert.Contains("\tev=end", lines[2]);
			}
			finally
			{
				InteractionLog.Stop();
				HangWatchdog.Disarm();
				Directory.Delete(dir, true);
			}
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static void SleepUntilInterrupted()
		{
			try { Thread.Sleep(Timeout.Infinite); }
			catch(ThreadInterruptedException) { }
		}

		[Fact]
		public void LiveCaptureReadsASleepingThread()
		{
			if(Type.GetType("Mono.Runtime") == null || Environment.OSVersion.Platform != PlatformID.Unix) return;
			string dir = ScratchDir();
			int tid = 0;
			ManualResetEvent started = new ManualResetEvent(false);
			Thread target = new Thread(() => { tid = HangWatchdog.CurrentTid(); started.Set(); SleepUntilInterrupted(); })
				{ IsBackground = true, Name = "hang test target" };
			try
			{
				Assert.True(HangWatchdog.SetDumpDir(dir));
				target.Start();
				Assert.True(started.WaitOne(5000));
				Assert.NotEqual(0, tid);
				Thread.Sleep(200);

				HangSample s = HangWatchdog.Capture(1, "hang test target", tid, dir, "unavailable", true, p => new FileInfo(p).Length);
				Assert.Equal("ok", s.Stack);
				Assert.Contains(s.Frames, f => f.Contains("SleepUntilInterrupted"));
				Assert.Equal("S", s.Proc.State);
				Assert.False(string.IsNullOrEmpty(s.Proc.Wchan));
				Assert.Contains(",", s.Tasks); // more than one task group
				Assert.Empty(Directory.GetFiles(dir));
			}
			finally
			{
				target.Interrupt();
				target.Join(5000);
				Directory.Delete(dir, true);
			}
		}

		private static string ScratchDir()
		{
			string dir = Path.Combine(Path.GetTempPath(), "hangtest-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(dir);
			return dir;
		}
	}
}
