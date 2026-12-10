using System.Drawing;
using System.Reflection;
using CodeImp.DoomBuilder.Controls;

namespace Builder.Tests
{
	public class ImageBrowserThemeTests
	{
		// A named color survives both dark theme paths, leaving the strip past the last column light.
		[Fact]
		public void ListBackgroundIsTheWindowSystemColor()
		{
			using(ImageBrowserControl browser = new ImageBrowserControl())
			{
				ImageSelectorPanel list = (ImageSelectorPanel)typeof(ImageBrowserControl)
					.GetField("list", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(browser);
				Assert.True(list.BackColor.IsSystemColor, "list BackColor is " + list.BackColor);
				Assert.Equal(KnownColor.Window, list.BackColor.ToKnownColor());
			}
		}
	}
}
