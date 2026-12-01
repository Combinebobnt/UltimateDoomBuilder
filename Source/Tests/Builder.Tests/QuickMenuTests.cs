using System.Drawing;
using System.Reflection;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Windows;

namespace Builder.Tests
{
	[Collection("GeneralStatics")]
	public class QuickMenuTests
	{
		[Fact]
		public void StripShowsOnlyPinnedInVisualModeWithSections()
		{
			foreach(bool visual in new[] { false, true })
				foreach(bool pinned in new[] { false, true })
					foreach(int count in new[] { 0, 1, 2 })
						Assert.Equal(visual && pinned && count > 0, QuickMenuHost.ShouldShow(visual, pinned, count));
		}

		[Fact]
		public void SectionsAreCenteredAsOneRowAndShareTheTallestHeight()
		{
			Rectangle client = new Rectangle(2, 2, 1000, 300);
			Rectangle[] one = QuickMenuHost.Layout(new[] { new Size(200, 80) }, client, 300);
			Assert.Equal(client.Left + (client.Width - 200) / 2, one[0].Left);
			Assert.Equal(80, one[0].Height);

			Rectangle[] two = QuickMenuHost.Layout(new[] { new Size(200, 80), new Size(300, 120) }, client, 300);
			Assert.True(two[0].Right < two[1].Left);
			Assert.True(System.Math.Abs((client.Right - two[1].Right) - (two[0].Left - client.Left)) <= 1);
			Assert.Equal(120, two[0].Height);
			Assert.Equal(120, two[1].Height);
			Assert.Equal(two[0].Top, two[1].Top);
		}

		[Fact]
		public void OverWideRowIsClampedToTheClientAndHeightIsCapped()
		{
			Rectangle client = new Rectangle(2, 2, 500, 300);
			Rectangle[] r = QuickMenuHost.Layout(new[] { new Size(400, 500), new Size(400, 90) }, client, 150);
			Assert.Equal(client.Left, r[0].Left);
			foreach(Rectangle b in r)
			{
				Assert.True(b.Right <= client.Right);
				Assert.Equal(150, b.Height);
			}
		}

		[Fact]
		public void ReclipDoesNothingDuringAnExclusiveInputBreak()
		{
			MainForm form = Uninitialized.Create<MainForm>();
			SetField(form, "mouseexclusive", true);
			SetField(form, "windowactive", true);
			SetField(form, "mouseexclusivebreaklevel", 1);
			// No display exists: an attempted reclip would access it and throw.
			typeof(MainForm).GetMethod("ReclipExclusiveMouse", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, null);
		}

		private static void SetField(object target, string name, object value)
		{
			target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
		}
	}
}
