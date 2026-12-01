using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Controls;

namespace Builder.Tests
{
	// The handle is the only route back to a collapsed panel, so a collapse must restore the panel's size
	[Collection("WindowsUI")]
	public class CollapsibleSplitterTests
	{
		private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;

		private static void Invoke(Control c, string name, object args)
		{
			typeof(Control).GetMethod(name, Instance, null, new[] { args.GetType() }, null).Invoke(c, new[] { args });
		}

		// Paint (which places the handle), hover its centre and click, as a user would
		private static void ClickHandle(CollapsibleSplitContainer splitter)
		{
			using(Bitmap bmp = new Bitmap(splitter.Width, splitter.Height))
			using(Graphics g = Graphics.FromImage(bmp))
			{
				Invoke(splitter, "OnPaint", new PaintEventArgs(g, splitter.ClientRectangle));
			}
			Rectangle r = splitter.SplitterRectangle;
			Point centre = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
			Invoke(splitter, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, centre.X, centre.Y, 0));
			Invoke(splitter, "OnClick", new MouseEventArgs(MouseButtons.Left, 1, centre.X, centre.Y, 0));
			Application.DoEvents();
		}

		private static void Check(Orientation orientation)
		{
			using(Form form = new Form { ClientSize = new Size(600, 400), StartPosition = FormStartPosition.Manual })
			{
				CollapsibleSplitContainer splitter = new CollapsibleSplitContainer { Dock = DockStyle.Fill, Orientation = orientation, FixedPanel = FixedPanel.Panel2 };
				splitter.Panel2MinSize = 100;
				splitter.SetSizes();
				form.Controls.Add(splitter);
				form.Show();

				splitter.SplitPosition = 200;
				ClickHandle(splitter);
				Assert.False(splitter.Panel2.Visible, orientation + ": first click did not collapse");
				Assert.Equal(200, splitter.SplitPosition);

				ClickHandle(splitter);
				Assert.True(splitter.Panel2.Visible, orientation + ": click did not restore");
				Assert.Equal(200, splitter.SplitPosition);
				int extent = (orientation == Orientation.Vertical ? splitter.Panel2.Width : splitter.Panel2.Height);
				Assert.Equal(200 - ((SplitContainer)splitter).SplitterWidth, extent);
			}
		}

		[Fact]
		public void VerticalCollapseRestoresSize() { Check(Orientation.Vertical); }

		[Fact]
		public void HorizontalCollapseRestoresSize() { Check(Orientation.Horizontal); }

		// Older builds saved just the splitter width while collapsed on Mono
		[Fact]
		public void TinySavedSizeRestoresAtMinimum()
		{
			using(Form form = new Form { ClientSize = new Size(600, 400), StartPosition = FormStartPosition.Manual })
			{
				CollapsibleSplitContainer splitter = new CollapsibleSplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2 };
				splitter.Panel2MinSize = 100;
				splitter.SetSizes();
				form.Controls.Add(splitter);
				form.Show();
				splitter.IsCollapsed = true;
				splitter.SplitPosition = 8;

				ClickHandle(splitter);
				string state = "distance=" + splitter.SplitterDistance + " panel2=" + splitter.Panel2.Bounds;
				Assert.True(splitter.Panel2.Visible, "click did not restore: " + state);
				Assert.True(splitter.SplitterDistance <= 600 - ((SplitContainer)splitter).SplitterWidth - 100, "panel2 squeezed: " + state);
				Assert.True(splitter.Panel2.Right <= 600, "panel2 off the control: " + state);
			}
		}
	}
}
