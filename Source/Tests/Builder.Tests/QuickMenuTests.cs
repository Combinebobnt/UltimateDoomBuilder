using System.Drawing;
using System.Reflection;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.IO;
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
						Assert.Equal(visual && pinned && count > 0, QuickMenuHost.OverlayWanted(visual, pinned, false, true, true, true, count, count)
							!= QuickMenuHost.Placement.None);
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

		[Fact]
		public void CompactRowsPutPinsFirstDropDuplicatesAndTruncate()
		{
			var history = new TextureHistory(TextureHistory.MAX_CAPACITY, false);
			foreach(string name in new[] { "C", "B", "A" }) history.Touch(name, TextureHistoryKind.Texture);
			history.Touch("F1", TextureHistoryKind.Flat);
			var favorites = new TextureFavorites(new Configuration(), "doom");
			favorites.Add(TextureHistoryKind.Texture, "PIN");
			favorites.Add(TextureHistoryKind.Texture, "b");

			var groups = TextureHistoryView.BuildCompactGroups(history, favorites, 6);
			Assert.Equal(2, groups.Count);
			Assert.Equal(new[] { "PIN", "b", "A", "C" }, groups[0].Entries.Select(e => e.Name).ToArray());
			Assert.Equal(new[] { true, true, false, false }, groups[0].Entries.Select(e => e.Pinned).ToArray());
			Assert.Equal(new[] { "F1" }, groups[1].Entries.Select(e => e.Name).ToArray());
			Assert.Equal(TextureHistoryKind.Flat, groups[1].Entries[0].Kind);

			var narrow = TextureHistoryView.BuildCompactGroups(history, favorites, 3);
			Assert.Equal(new[] { "PIN", "b", "A" }, narrow[0].Entries.Select(e => e.Name).ToArray());
			Assert.Empty(TextureHistoryView.BuildCompactGroups(null, favorites, 6));
		}

		[Fact]
		public void MixedHistoryGivesOneCompactRow()
		{
			var history = new TextureHistory(TextureHistory.MAX_CAPACITY, true);
			history.Touch("A", TextureHistoryKind.Texture);
			history.Touch("F1", TextureHistoryKind.Flat);
			var favorites = new TextureFavorites(new Configuration(), "doom");
			favorites.Add(TextureHistoryKind.Flat, "PINF");
			var groups = TextureHistoryView.BuildCompactGroups(history, favorites, 6);
			Assert.Equal(new[] { "PINF", "F1", "A" }, Assert.Single(groups).Entries.Select(e => e.Name).ToArray());
		}

		[Fact]
		public void CompactColumnFitCountsNamesPastTheKeptEntries()
		{
			// A long name the truncated row drops must still size the cells, or each rebuild refits differently
			int Fit(bool longname)
			{
				var history = new TextureHistory(TextureHistory.MAX_CAPACITY, false);
				history.Touch(longname ? "AVERYLONGTEXTURENAMEFORUDMF" : "SHORT", TextureHistoryKind.Texture);
				for(int i = 0; i < 7; i++) history.Touch("T" + i, TextureHistoryKind.Texture);
				using(var view = new TextureHistoryView { Compact = true, CompactColumns = 2 })
				{
					view.ImageSize = 16;
					view.SetEntries(history, true, true);
					int before = view.FitColumns(2000);
					view.CompactColumns = 8;
					view.Rebuild();
					Assert.Equal(before, view.FitColumns(2000));
					return before;
				}
			}
			Assert.True(Fit(true) < Fit(false));
		}

		[Fact]
		public void StripFitsMoreThanThePopupsSixColumns()
		{
			using(var view = new TextureHistoryView())
			{
				view.ImageSize = 48;
				Assert.True(view.FitColumns(48 * 20) > 6);
				Assert.Equal(1, view.FitColumns(0));
			}
		}

		private static void SetField(object target, string name, object value)
		{
			target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
		}
	}
}
