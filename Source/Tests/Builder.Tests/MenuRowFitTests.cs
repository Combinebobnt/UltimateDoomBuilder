using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Windows;

namespace Builder.Tests
{
	// The main window's menu row: a mode controls strip that doesn't fit beside the menu wraps under it,
	// and one wider than the window overflows with Apply and Cancel kept on the strip
	[Collection("WindowsUI")]
	public class MenuRowFitTests
	{
		private const int WIDE = 2000;

		private static void Pump(int ms)
		{
			DateTime end = DateTime.Now.AddMilliseconds(ms);
			while(DateTime.Now < end) { Application.DoEvents(); Thread.Sleep(10); }
		}

		private sealed class Rig : IDisposable
		{
			public readonly Form Form;
			public readonly Panel Host;
			public readonly FlowLayoutPanel Row;
			public readonly MenuStrip Menu;
			public readonly ToolStrip Strip;
			public readonly MenuRowFit Fit;
			public readonly ToolStripButton Apply;
			public readonly ToolStripButton Cancel;

			public Rig(int pairs)
			{
				// Windows clamps a top-level window to the screen, so the row's width comes from a child panel
				Form = new Form { ClientSize = new Size(600, 400), StartPosition = FormStartPosition.Manual, Location = new Point(0, 0) };
				Host = new Panel { Location = new Point(0, 0), Size = new Size(WIDE, 300) };
				Row = new FlowLayoutPanel { Dock = DockStyle.Top, Size = new Size(WIDE, 24) };
				Menu = new MenuStrip { Dock = DockStyle.None };
				foreach(string s in new[] { "File", "Edit", "View", "Mode", "Prefabs", "Tools", "Help" }) Menu.Items.Add(s);
				Strip = new ToolStrip { Dock = DockStyle.None, Visible = false };
				Row.Controls.Add(Menu);
				Row.Controls.Add(Strip);
				Host.Controls.Add(Row);
				Form.Controls.Add(Host);
				Fit = new MenuRowFit(Row, Strip);
				Form.Show();
				Pump(100);

				// Items arrive once the window is up, as a mode's panel adds them
				for(int i = 0; i < pairs; i++)
				{
					Strip.Items.Add(new ToolStripLabel("Value " + i + ":"));
					Strip.Items.Add(new ToolStripTextBox { AutoSize = false, Width = 60, Text = i.ToString() });
				}
				Apply = new ToolStripButton("Apply") { Overflow = ToolStripItemOverflow.Never };
				Cancel = new ToolStripButton("Cancel") { Overflow = ToolStripItemOverflow.Never };
				Strip.Items.Add(Apply);
				Strip.Items.Add(Cancel);
				Strip.Visible = true;
				Pump(150);
			}

			public void SetWidth(int width)
			{
				Host.Width = width;
				Pump(150);
			}

			public int Overflowed()
			{
				int n = 0;
				foreach(ToolStripItem item in Strip.Items) if(item.Placement == ToolStripItemPlacement.Overflow) n++;
				return n;
			}

			public string State()
			{
				return "row " + Row.Bounds + " menu " + Menu.Bounds + " strip " + Strip.Bounds + " overflow " + Overflowed()
					+ " preferred " + Strip.PreferredSize + " max " + Strip.MaximumSize + " min " + Strip.MinimumSize;
			}

			public void Dispose() { Form.Dispose(); }
		}

		[Fact]
		public void StripThatFitsBesideTheMenuKeepsOneRow()
		{
			using(Rig rig = new Rig(8))
			{
				Assert.Equal(WIDE, rig.Row.ClientSize.Width);
				rig.SetWidth(rig.Menu.Width + rig.Strip.Width + 100);
				Assert.True(rig.Strip.Top == 0, rig.State());
				Assert.True(rig.Strip.Left >= rig.Menu.Right, rig.State());
				Assert.True(rig.Row.Height == rig.Fit.BaseHeight, rig.State());
				Assert.Equal(0, rig.Overflowed());
			}
		}

		[Fact]
		public void StripWiderThanTheRoomWrapsUnderTheMenu()
		{
			using(Rig rig = new Rig(8))
			{
				int stripwidth = rig.Strip.Width;
				Assert.True(rig.Menu.Width > 100, rig.State());
				rig.SetWidth(stripwidth + 60);
				Assert.True(rig.Strip.Top > 0, "strip did not wrap: " + rig.State());
				Assert.True(rig.Row.Height >= rig.Strip.Bottom, "row clips the wrapped strip: " + rig.State());
				Assert.True(rig.Row.Height > rig.Fit.BaseHeight, rig.State());
				Assert.True(rig.Strip.Width == stripwidth, rig.State());
				Assert.Equal(0, rig.Overflowed());
			}
		}

		[Fact]
		public void StripWiderThanTheRowOverflowsAndKeepsApplyAndCancel()
		{
			using(Rig rig = new Rig(20))
			{
				int stripwidth = rig.Strip.Width;
				rig.SetWidth(stripwidth / 2);
				Assert.True(rig.Strip.Width <= rig.Row.ClientSize.Width, "strip wider than the row: " + rig.State());
				Assert.True(rig.Overflowed() > 0, "nothing overflowed: " + rig.State());
				Assert.True(rig.Strip.OverflowButton.Visible, "no overflow chevron: " + rig.State());
				Assert.True(rig.Row.Height >= rig.Strip.Bottom, "row clips the strip: " + rig.State());
				Rectangle area = rig.Strip.DisplayRectangle;
				foreach(ToolStripButton b in new[] { rig.Apply, rig.Cancel })
				{
					Assert.True(b.Placement == ToolStripItemPlacement.Main, b.Text + " overflowed: " + rig.State());
					Assert.True(area.Contains(b.Bounds), b.Text + " at " + b.Bounds + " outside " + area);
				}
			}
		}

		[Fact]
		public void RowReturnsToBaseHeightWhenWidenedOrHidden()
		{
			using(Rig rig = new Rig(20))
			{
				// The strip may start capped to the row (Windows' fonts), so widen past its full width, not its capped one
				int full = 2 * WIDE;
				rig.SetWidth(rig.Strip.Width / 2);
				Assert.True(rig.Row.Height > rig.Fit.BaseHeight, rig.State());

				rig.SetWidth(full);
				Assert.True(rig.Strip.Top == 0, rig.State());
				Assert.True(rig.Row.Height == rig.Fit.BaseHeight, "widened: " + rig.State());
				Assert.True(rig.Overflowed() == 0, "widened: " + rig.State());

				rig.SetWidth(rig.Strip.Width / 2);
				Assert.True(rig.Row.Height > rig.Fit.BaseHeight, rig.State());
				rig.Strip.Visible = false;
				Pump(150);
				Assert.True(rig.Row.Height == rig.Fit.BaseHeight, "hidden: " + rig.State());
			}
		}
	}
}
