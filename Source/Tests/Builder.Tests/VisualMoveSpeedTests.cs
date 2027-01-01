using System;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.VisualModes;

namespace Builder.Tests
{
	public class VisualMoveSpeedTests
	{
		[Fact]
		public void NormalSpeedWithShiftAndMediumOff()
		{
			Assert.Equal(1.0, VisualMode.MoveSpeedFactor(false, false, 150));
		}

		[Fact]
		public void ShiftIsTwiceRegardlessOfMedium()
		{
			Assert.Equal(2.0, VisualMode.MoveSpeedFactor(true, false, 150));
			Assert.Equal(2.0, VisualMode.MoveSpeedFactor(true, true, 150));
			Assert.Equal(2.0, VisualMode.MoveSpeedFactor(true, true, 199));
		}

		[Fact]
		public void MediumUsesItsPercentage()
		{
			Assert.Equal(1.5, VisualMode.MoveSpeedFactor(false, true, 150), 6);
			Assert.Equal(1.6, VisualMode.MoveSpeedFactor(false, true, 160), 6);
		}

		[Fact]
		public void MediumStaysStrictlyBetweenNormalAndShift()
		{
			Assert.Equal(VisualMode.MEDIUM_MOVE_PERCENT_MIN / 100.0, VisualMode.MoveSpeedFactor(false, true, 0), 6);
			Assert.Equal(VisualMode.MEDIUM_MOVE_PERCENT_MAX / 100.0, VisualMode.MoveSpeedFactor(false, true, 500), 6);
			Assert.True(VisualMode.MoveSpeedFactor(false, true, int.MinValue) > 1.0);
			Assert.True(VisualMode.MoveSpeedFactor(false, true, int.MaxValue) < 2.0);
		}

		[Fact]
		public void MediumSettingsTransferAsPreferences()
		{
			foreach(string key in new[] { "visualmediummovespeed", "visualmediummovepercent" })
			{
				Assert.False(SettingsTransfer.IsExcluded(key));
				Assert.Equal(-1, Array.IndexOf(SettingsTransfer.PLATFORM_KEYS, key));
			}
		}
	}
}
