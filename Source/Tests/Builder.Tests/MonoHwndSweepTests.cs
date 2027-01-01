using System;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Windows;
using Xunit;

namespace Builder.Tests
{
	// Mono only: the sweep is off on Windows, where destroyed windows free their own records
	[Collection("WindowsUI")]
	public class MonoHwndSweepTests
	{
		// Mono's record counts after a clean sweep; zombies left by other tests' finished threads stay
		private sealed class Baseline
		{
			public int Records;
			public int Zombies;
		}

		private static void Pump()
		{
			for(int i = 0; i < 20; i++)
			{
				Application.DoEvents();
				Thread.Sleep(10);
			}
		}

		private static int Sweep()
		{
			int freed = MonoHwndSweep.Sweep();
			Assert.True(MonoHwndSweep.Enabled, "the sweep hit an exception and turned itself off");
			return freed;
		}

		private static Baseline Census()
		{
			Baseline now = new Baseline();
			MonoHwndSweep.Census(out now.Records, out now.Zombies);
			return now;
		}

		private static Baseline CleanBaseline()
		{
			Pump();
			Sweep();
			Pump();
			Sweep();
			return Census();
		}

		private static void AssertAtBaseline(Baseline baseline)
		{
			Baseline now = Census();
			Assert.Equal(baseline.Zombies, now.Zombies);
			Assert.Equal(baseline.Records, now.Records);
		}

		private static void AssertSweptToBaseline(Baseline baseline)
		{
			Sweep();
			AssertAtBaseline(baseline);
		}

		private static Form MakeForm(out TextBox text)
		{
			Form form = new Form { Text = "sweep", ClientSize = new Size(400, 300), StartPosition = FormStartPosition.Manual, ShowInTaskbar = false };
			form.Controls.Add(new Button { Text = "ok", Left = 10, Top = 10 });
			text = new TextBox { Multiline = true, ScrollBars = ScrollBars.Both, Left = 10, Top = 40, Width = 200, Height = 80 };
			form.Controls.Add(text);
			ListView list = new ListView { Left = 220, Top = 40, Width = 150, Height = 100, View = View.Details };
			list.Columns.Add("a", 100);
			for(int i = 0; i < 30; i++) list.Items.Add("item " + i);
			form.Controls.Add(list);
			return form;
		}

		private static Form MakeForm()
		{
			TextBox text;
			return MakeForm(out text);
		}

		private static object HwndFor(IntPtr handle)
		{
			Type hwnd = typeof(Control).Assembly.GetType("System.Windows.Forms.Hwnd");
			MethodInfo find = hwnd.GetMethod("ObjectFromHandle", BindingFlags.Public | BindingFlags.Static);
			return find.Invoke(null, new object[] { handle });
		}

		private static void AssertLive(Control control)
		{
			Assert.True(control.IsHandleCreated, control.GetType().Name + " has a handle");
			Assert.NotNull(HwndFor(control.Handle));
			foreach(Control child in control.Controls) AssertLive(child);
		}

		[Fact]
		public void SweepFreesTheZombiesAClosedFormLeaves()
		{
			if(!MonoHwndSweep.Enabled) return;
			Baseline baseline = CleanBaseline();

			Form form = MakeForm();
			form.Show();
			Pump();
			form.Close();
			form.Dispose();
			Pump();

			// Mono's bug: the closed form's records stay, every one a zombie
			int leaked = Census().Zombies - baseline.Zombies;
			Assert.True(leaked >= 0, "zombies before the sweep: " + leaked);
			AssertSweptToBaseline(baseline);
		}

		[Fact]
		public void SweepLeavesLiveWindowsAlone()
		{
			if(!MonoHwndSweep.Enabled) return;
			Baseline baseline = CleanBaseline();

			Form keep = MakeForm();
			keep.Show();
			Pump();
			Form gone = MakeForm();
			gone.Show();
			Pump();
			gone.Close();
			gone.Dispose();
			Pump();
			Sweep();
			Assert.Equal(baseline.Zombies, Census().Zombies);

			try
			{
				AssertLive(keep);
				keep.Text = "renamed";
				keep.Invalidate(true);
				Pump();
				Assert.Equal("renamed", keep.Text);
				AssertLive(keep);
			}
			finally
			{
				keep.Close();
				keep.Dispose();
			}
			Pump();
			AssertSweptToBaseline(baseline);
		}

		[Fact]
		public void SweepCopesWithAFocusedChild()
		{
			if(!MonoHwndSweep.Enabled) return;
			Baseline baseline = CleanBaseline();

			using(Form host = new Form { ClientSize = new Size(200, 100), StartPosition = FormStartPosition.Manual, ShowInTaskbar = false })
			{
				TextBox hostbox = new TextBox();
				host.Controls.Add(hostbox);
				host.Show();
				Pump();

				TextBox text;
				Form form = MakeForm(out text);
				form.Show();
				Pump();
				form.Activate();
				text.Focus();
				Pump();
				Assert.True(text.Focused, "the dialog's text box has focus");
				form.Close();
				form.Dispose();
				Pump();
				Sweep();
				Assert.Equal(baseline.Zombies, Census().Zombies);

				host.Activate();
				hostbox.Focus();
				Pump();
				Assert.True(hostbox.Focused, "the host form takes focus after the sweep");
				AssertLive(host);
			}
			Pump();
			AssertSweptToBaseline(baseline);
		}

		[Fact]
		public void SweepFreesAModalDialogClosedFromATimer()
		{
			if(!MonoHwndSweep.Enabled) return;
			Baseline baseline = CleanBaseline();

			Form dialog = MakeForm();
			using(System.Windows.Forms.Timer close = new System.Windows.Forms.Timer { Interval = 50 })
			using(System.Windows.Forms.Timer failsafe = new System.Windows.Forms.Timer { Interval = 5000 })
			{
				close.Tick += (s, e) => { close.Stop(); dialog.Close(); };
				failsafe.Tick += (s, e) => { failsafe.Stop(); dialog.Close(); };
				dialog.Shown += (s, e) => close.Start();
				failsafe.Start();
				dialog.ShowDialog();
				Assert.True(failsafe.Enabled, "the dialog was closed by the failsafe, not its timer");
			}
			dialog.Dispose();
			Pump();
			AssertSweptToBaseline(baseline);
		}

		[Fact]
		public void IdleSweepsAtMostOncePerSecond()
		{
			if(!MonoHwndSweep.Enabled) return;
			Baseline baseline = CleanBaseline();
			Pump();
			Func<int> clock = MonoHwndSweep.Clock;
			int now = 100000;
			MonoHwndSweep.Clock = () => now;
			try
			{
				MonoHwndSweep.IdleTick();
				now += 5000;
				Assert.True(MonoHwndSweep.IdleTick(), "first idle after the interval");
				now += 500;
				Assert.False(MonoHwndSweep.IdleTick(), "second idle 500 ms later");
				now += 499;
				Assert.False(MonoHwndSweep.IdleTick(), "third idle 999 ms after the sweep");
				now += 1;
				Assert.True(MonoHwndSweep.IdleTick(), "idle 1000 ms after the sweep");

				// TickCount wraps after about 25 days
				now = int.MaxValue - 100;
				Assert.True(MonoHwndSweep.IdleTick(), "idle just before the wrap");
				now = unchecked(now + 600);
				Assert.False(MonoHwndSweep.IdleTick(), "idle 600 ms later, past the wrap");
				now += 400;
				Assert.True(MonoHwndSweep.IdleTick(), "idle 1000 ms later, past the wrap");

				// The idle path frees records like a direct sweep
				Form form = MakeForm();
				form.Show();
				Pump();
				form.Close();
				form.Dispose();
				Pump();
				now += 5000;
				Assert.True(MonoHwndSweep.IdleTick(), "idle after the form closed");
				Assert.True(MonoHwndSweep.Enabled, "the idle sweep turned itself off");
				AssertAtBaseline(baseline);
			}
			finally { MonoHwndSweep.Clock = clock; }
		}

		[Fact]
		public void SweepWaitsForAQueuedBeginInvoke()
		{
			if(!MonoHwndSweep.Enabled) return;
			Baseline baseline = CleanBaseline();

			Form form = MakeForm();
			form.Show();
			Pump();
			bool ran = false;
			form.Controls[0].BeginInvoke(new System.Windows.Forms.MethodInvoker(() => ran = true));
			form.Close();
			form.Dispose();
			Assert.Equal(0, Sweep());

			Pump();
			Assert.True(ran, "the queued call ran after its form was destroyed");
			AssertSweptToBaseline(baseline);
		}
	}
}
