using System;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Controls;
using Xunit;

namespace Builder.Tests
{
	// Mono sends no MouseLeave when a dialog closes under the pointer, so a pending tip would show over the map
	[Collection("WindowsUI")]
	public class AngleControlTooltipTests
	{
		private const BindingFlags PRIVATE = BindingFlags.Instance | BindingFlags.NonPublic;

		// Enters the control, closes the dialog closeafterms later, and returns the tooltip still owned by the kept form
		private static void EnterThenClose(int closeafterms, out Form form, out ToolTip tip)
		{
			Form f = new Form { ClientSize = new Size(200, 200), StartPosition = FormStartPosition.Manual, ShowInTaskbar = false };
			AngleControlEx angle = new AngleControlEx { Location = new Point(20, 20), Size = new Size(80, 80) };
			f.Controls.Add(angle);
			ToolTip t = (ToolTip)typeof(AngleControlEx).GetField("toolTip", PRIVATE).GetValue(angle);
			// The runner's Xvfb has no window manager, so no form is active; ShowAlways skips that check
			t.ShowAlways = true;

			bool closedbytimer = false;
			using(System.Windows.Forms.Timer close = new System.Windows.Forms.Timer { Interval = closeafterms })
			using(System.Windows.Forms.Timer failsafe = new System.Windows.Forms.Timer { Interval = 5000 })
			{
				close.Tick += (s, e) => { close.Stop(); closedbytimer = true; f.DialogResult = DialogResult.Cancel; };
				failsafe.Tick += (s, e) => { failsafe.Stop(); f.DialogResult = DialogResult.Abort; };
				f.Shown += (s, e) =>
				{
					typeof(Control).GetMethod("OnMouseEnter", PRIVATE).Invoke(angle, new object[] { EventArgs.Empty });
					close.Start();
					failsafe.Start();
				};
				f.ShowDialog();
			}
			Assert.True(closedbytimer, "the dialog was closed by the failsafe");

			// Past the 500 ms initial delay, with the form kept undisposed as the effect callers keep it
			Stopwatch sw = Stopwatch.StartNew();
			while(sw.ElapsedMilliseconds < 900) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }

			form = f;
			tip = t;
		}

		private static void AssertNoPendingTip(int closeafterms)
		{
			if(Type.GetType("Mono.Runtime") == null) return;

			EnterThenClose(closeafterms, out Form form, out ToolTip tip);
			try
			{
				Control window = (Control)typeof(ToolTip).GetField("tooltip_window", PRIVATE).GetValue(tip);
				System.Windows.Forms.Timer timer = (System.Windows.Forms.Timer)typeof(ToolTip).GetField("timer", PRIVATE).GetValue(tip);
				Assert.False(window.Visible, "the tooltip is shown after its dialog closed");
				Assert.False(timer.Enabled, "the tooltip timer still runs after its dialog closed");
			}
			finally { form.Dispose(); }
		}

		[Fact]
		public void CloseBeforeTheDelayShowsNoTip() { AssertNoPendingTip(100); }

		[Fact]
		public void CloseWithTheTipShownHidesIt() { AssertNoPendingTip(700); }
	}
}
