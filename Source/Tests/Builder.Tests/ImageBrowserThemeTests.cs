using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Controls;

namespace Builder.Tests
{
	[Collection("WindowsUI")]
	public class ImageBrowserThemeTests
	{
		private static ImageSelectorPanel BrowserList(ImageBrowserControl browser)
		{
			return (ImageSelectorPanel)typeof(ImageBrowserControl)
				.GetField("list", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(browser);
		}

		// A named color survives both dark theme paths, leaving the strip past the last column light.
		[Fact]
		public void ListBackgroundIsTheWindowSystemColor()
		{
			using(ImageBrowserControl browser = new ImageBrowserControl())
			{
				ImageSelectorPanel list = BrowserList(browser);
				Assert.True(list.BackColor.IsSystemColor, "list BackColor is " + list.BackColor);
				Assert.Equal(KnownColor.Window, list.BackColor.ToKnownColor());
			}
		}

		// The panel scrolls with its docked VScrollBar only; Mono drew a forced, rangeless frame bar beside it.
		[Fact]
		public void PanelHasNoFrameScrollbar()
		{
			using(Form form = new Form { ClientSize = new Size(400, 300) })
			{
				ImageSelectorPanel panel = new ImageSelectorPanel { Dock = DockStyle.Fill };
				form.Controls.Add(panel);
				form.Show();
				Application.DoEvents();

				if(Type.GetType("Mono.Runtime") != null)
				{
					FieldInfo field = typeof(ScrollableControl).GetField("vscrollbar", BindingFlags.NonPublic | BindingFlags.Instance);
					if(field == null) Assert.Fail("ScrollableControl.vscrollbar not found; Mono's frame scrollbar field changed");
					Control bar = field.GetValue(panel) as Control;
					Assert.False(bar != null && bar.Visible, "Mono frame scrollbar is visible");
				}
				else
				{
					Assert.False(panel.VerticalScroll.Visible, "frame scrollbar is visible");
				}
				Assert.False(panel.AutoScroll, "AutoScroll is on");
			}
		}

		[Fact]
		public void BrowserListHasNoAutoScroll()
		{
			using(ImageBrowserControl browser = new ImageBrowserControl())
				Assert.False(BrowserList(browser).AutoScroll, "browser list AutoScroll is on");
		}
	}
}
