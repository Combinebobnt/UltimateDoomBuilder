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
				DumpRead grew = HangWatchdog.ReadDumps(dir, new[] { "a.tdump" }, "Main Application", p => new FileInfo(p).Length + 1);
				Assert.Equal("unparsed", grew.Status);
				Assert.Equal("a.tdump", grew.File);
				Assert.Null(grew.Frames);
				Assert.True(File.Exists(Path.Combine(dir, "a.tdump")));

				// The newest file with the thread's block wins; one without it is kept
				File.WriteAllText(Path.Combine(dir, "b.tdump"), "\n\"Finalizer\"\n");
				DumpRead read = HangWatchdog.ReadDumps(dir, new[] { "a.tdump", "b.tdump" }, "Main Application", p => new FileInfo(p).Length);
				Assert.Equal("ok", read.Status);
				Assert.Equal(4, read.Frames.Count);
				Assert.False(File.Exists(Path.Combine(dir, "a.tdump")));
				Assert.True(File.Exists(Path.Combine(dir, "b.tdump")));

				DumpRead none = HangWatchdog.ReadDumps(dir, new[] { "b.tdump" }, "Main Application", p => new FileInfo(p).Length);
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
