using CodeImp.DoomBuilder.Windows;
using Xunit;

namespace Builder.Tests
{
	public class MenuOverflowGuardTests
	{
		private const int ROW = 22;
		private const int SEP = 7;

		private static int[] Rows(string layout, out bool[] separators)
		{
			int[] heights = new int[layout.Length];
			separators = new bool[layout.Length];
			for(int i = 0; i < layout.Length; i++)
			{
				separators[i] = (layout[i] == '-');
				heights[i] = separators[i] ? SEP : ROW;
			}
			return heights;
		}

		private static int Split(string layout, int limit)
		{
			bool[] separators;
			int[] heights = Rows(layout, out separators);
			return MenuOverflowGuard.SplitIndex(heights, separators, limit, ROW);
		}

		private static int Height(string layout, int count)
		{
			int h = 0;
			for(int i = 0; i < count; i++) h += (layout[i] == '-') ? SEP : ROW;
			return h;
		}

		[Fact]
		public void MenuThatFitsKeepsEveryRow()
		{
			Assert.Equal(5, Split("xx-xx", 4 * ROW + SEP));
			Assert.Equal(0, Split("", 100));
		}

		[Fact]
		public void KeptRowsPlusMoreFitTheLimit()
		{
			string layout = "xxxxxxxxxxxxxxxxxxxx";
			for(int limit = ROW; limit < 20 * ROW; limit += 5)
			{
				int cut = Split(layout, limit);
				Assert.True(cut < layout.Length);
				Assert.True(Height(layout, cut) + ROW <= limit);
				// One more row would not fit
				Assert.True(Height(layout, cut + 1) + ROW > limit);
			}
		}

		[Fact]
		public void CutsBelowASeparatorWithinReach()
		{
			// Seven rows and More fit; the separator two rows up becomes the divider
			string layout = "xxxx-xxxxxx";
			int cut = Split(layout, 6 * ROW + SEP + ROW + 1);
			Assert.Equal(5, cut);
		}

		[Fact]
		public void FarSeparatorIsIgnored()
		{
			string layout = "x-xxxxxxxxx";
			int limit = 6 * ROW + SEP + ROW + 1;
			int cut = Split(layout, limit);
			Assert.Equal(7, cut);
		}

		[Fact]
		public void OneRowOverStillFoldsATail()
		{
			string layout = "xxxxx";
			int cut = Split(layout, 5 * ROW - 1);
			Assert.Equal(3, cut);
		}

		[Fact]
		public void TinyLimitFoldsEverything()
		{
			Assert.Equal(0, Split("xxx", 10));
		}
	}
}
