using System.Runtime.InteropServices;
using CodeImp.DoomBuilder;

namespace Builder.Tests
{
	public class PointerStallTests
	{
		private const long T = PointerStallPolicy.ThresholdMs;

		[Fact]
		public void NoReleaseBeforeTheThresholdOrWhileDisarmed()
		{
			PointerStallPolicy p = new PointerStallPolicy();
			Assert.False(p.Check(T * 10), "disarmed");

			p.Arm(1000);
			Assert.False(p.Check(1000 + T), "at the threshold");
			Assert.Null(p.Ping(1000 + T));
			Assert.False(p.Check(1000 + T * 2), "the ping moved the baseline");

			p.Disarm(1000 + T * 2);
			Assert.False(p.Check(1000 + T * 10), "disarmed again");
			Assert.Null(p.Ping(1000 + T * 10));
		}

		[Fact]
		public void OneReleasePerStall()
		{
			PointerStallPolicy p = new PointerStallPolicy();
			p.Arm(0);
			Assert.True(p.Check(T + 1));
			Assert.False(p.Check(T + 500), "still releasing");
			Assert.True(p.ReleaseDone(PointerStallWatchdog.CursorShown, PointerStallWatchdog.GrabNone));
			Assert.False(p.Check(T * 5), "already released");

			// The stall after the resume releases again
			Assert.NotNull(p.Ping(T * 5));
			Assert.False(p.Check(T * 5 + 10));
			Assert.True(p.Check(T * 6 + 1));
		}

		[Fact]
		public void TheResumeWaitsForTheReleaseToFinish()
		{
			PointerStallPolicy p = new PointerStallPolicy();
			p.Arm(100);
			Assert.True(p.Check(100 + T + 1));
			Assert.Null(p.Ping(100 + T + 2));
			Assert.True(p.ReleaseDone(PointerStallWatchdog.CursorBusy, PointerStallWatchdog.GrabTimedOut));

			PointerStallResume resume = p.Ping(100 + T + 50);
			Assert.NotNull(resume);
			Assert.Equal(T + 50, resume.GapMs);
			Assert.Equal(PointerStallWatchdog.CursorBusy, resume.Cursor);
			Assert.Equal(PointerStallWatchdog.GrabTimedOut, resume.Grab);
			Assert.Null(p.Ping(100 + T + 60));
		}

		[Fact]
		public void DisarmAfterAReleaseStillHandsOverTheResume()
		{
			PointerStallPolicy p = new PointerStallPolicy();
			p.Arm(0);
			Assert.True(p.Check(T + 1));
			Assert.True(p.ReleaseDone(PointerStallWatchdog.CursorShown, PointerStallWatchdog.GrabNone));

			PointerStallResume resume = p.Disarm(T + 700);
			Assert.NotNull(resume);
			Assert.Equal(T + 700, resume.GapMs);

			p.Arm(T + 800);
			Assert.Null(p.Ping(T + 900));
			Assert.Null(p.Disarm(T + 950));
		}

		[Fact]
		public void DisarmDuringAReleaseDropsItsLateResult()
		{
			PointerStallPolicy p = new PointerStallPolicy();
			p.Arm(0);
			Assert.True(p.Check(T + 1));
			Assert.Null(p.Disarm(T + 2));

			p.Arm(T + 3);
			Assert.False(p.ReleaseDone(PointerStallWatchdog.CursorShown, PointerStallWatchdog.GrabNone), "the caller must undo this release");
			Assert.Null(p.Ping(T + 4));
		}

		// The line says the cursor was shown only when the native call reported it
		[Fact]
		public void TheLogLineClaimsTheCursorOnlyWhenItWasShown()
		{
			string shown = new PointerStallResume(2600, PointerStallWatchdog.CursorShown, PointerStallWatchdog.GrabSent).Describe(false, false);
			Assert.Contains("showed the cursor", shown);
			Assert.Contains("2600 ms", shown);
			Assert.DoesNotContain("unlocked", shown);
			Assert.DoesNotContain("grab", shown);
			Assert.Contains("unlocked", new PointerStallResume(2600, PointerStallWatchdog.CursorShown, PointerStallWatchdog.GrabSent).Describe(true, false));

			foreach(int other in new[] { PointerStallWatchdog.CursorHidden, PointerStallWatchdog.CursorNothing,
				PointerStallWatchdog.CursorBusy, PointerStallWatchdog.CursorFailed })
			{
				PointerStallResume resume = new PointerStallResume(2600, other, PointerStallWatchdog.GrabNone);
				Assert.DoesNotContain("showed the cursor", resume.Describe(false, false));
				Assert.NotEqual("1", resume.CursorField);
			}
			Assert.Equal("1", new PointerStallResume(2600, PointerStallWatchdog.CursorShown, PointerStallWatchdog.GrabNone).CursorField);
		}

		// A grab counts as released only when Mono's own state held one at the resume
		[Fact]
		public void TheLogLineClaimsTheGrabOnlyWhenOneWasHeld()
		{
			PointerStallResume sent = new PointerStallResume(2600, PointerStallWatchdog.CursorShown, PointerStallWatchdog.GrabSent);
			Assert.Contains("released Mono's pointer grab", sent.Describe(false, true));
			Assert.Equal("1", sent.GrabField(true));
			Assert.DoesNotContain("released", sent.Describe(false, false));
			Assert.Equal("0", sent.GrabField(false));

			PointerStallResume late = new PointerStallResume(2600, PointerStallWatchdog.CursorShown, PointerStallWatchdog.GrabTimedOut);
			Assert.Contains("timed out", late.Describe(false, false));
			Assert.DoesNotContain("released", late.Describe(false, false));
			Assert.Equal("timeout", late.GrabField(false));

			// An ungrab that got through after its wait still counts, marked late
			Assert.Contains("released Mono's pointer grab late", late.Describe(false, true));
			Assert.DoesNotContain("timed out", late.Describe(false, true));
			Assert.Equal("late", late.GrabField(true));
		}

		[Fact]
		public void ReleasingMonosGrabWithNoneHeldDoesNothing()
		{
			Assert.False(CodeImp.DoomBuilder.Windows.MonoPointerGrab.ReleaseManaged());
			Assert.False(CodeImp.DoomBuilder.Windows.MonoPointerGrab.ReleaseManaged());

			// Not because Mono's grab methods are gone
			if(Type.GetType("Mono.Runtime") != null) Assert.False(CodeImp.DoomBuilder.Windows.MonoPointerGrab.Failed, "the reflection lookup failed");
		}

		// Arming runs the release path once with nothing to release; it must leave no stall behind
		[Fact]
		public void ArmingWarmsTheReleasePathWithoutAStall()
		{
			if(Type.GetType("Mono.Runtime") == null) return;

			PointerStallWatchdog.Arm();
			Assert.True(PointerStallWatchdog.Running, "the watchdog started");
			Assert.True(PointerStallWatchdog.UngrabIdle, "the warm-up's ungrab thread got through");
			Assert.Null(PointerStallWatchdog.Ping());
			Assert.Null(PointerStallWatchdog.Disarm());
		}

		// The native calls' results through a capture; what the screen shows needs a framebuffer, not this test
		[Fact]
		public void NativeReleaseFollowsTheCapture()
		{
			if(Type.GetType("Mono.Runtime") == null) return;

			try
			{
				MouseInput_ShowCursor(false);
				Assert.Equal(0, MouseInput_StallRelease(true));
				Assert.Equal(0, MouseInput_StallRelease(true));
				Assert.Equal(1, MouseInput_StallRelease(false));

				// Nothing to release once the capture has ended
				MouseInput_ShowCursor(true);
				Assert.Equal(2, MouseInput_StallRelease(true));

				// A new capture over a release that was never undone
				MouseInput_ShowCursor(false);
				Assert.Equal(0, MouseInput_StallRelease(true));
				MouseInput_ShowCursor(false);
				Assert.Equal(1, MouseInput_StallRelease(false));
			}
			finally
			{
				MouseInput_ShowCursor(true);
			}
		}

		[DllImport("BuilderNative.dll", CallingConvention = CallingConvention.Cdecl)]
		private static extern void MouseInput_ShowCursor(bool show);

		[DllImport("BuilderNative.dll", CallingConvention = CallingConvention.Cdecl)]
		private static extern int MouseInput_StallRelease(bool release);
	}
}
