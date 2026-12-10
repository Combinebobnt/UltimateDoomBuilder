using System.Windows.Forms;
using CodeImp.DoomBuilder.Editing;
using Xunit;

namespace Builder.Tests
{
	public class Cursor2DPickTests
	{
		private static readonly object ModeA = new object();
		private static readonly object ModeB = new object();

		[Fact]
		public void UnarmedPassesEverythingThrough()
		{
			Cursor2DPick pick = new Cursor2DPick();
			foreach(MouseButtons b in new[] { MouseButtons.Left, MouseButtons.Right, MouseButtons.Middle })
			{
				Assert.Equal(Cursor2DPickInput.PassThrough, pick.MouseDown(b, ModeA));
				Assert.False(pick.MouseClick(b));
				Assert.False(pick.MouseUp(b));
			}
			Assert.False(pick.KeyDown(Keys.Escape));
			Assert.False(pick.IsArmed);
		}

		[Fact]
		public void LeftPlacesAndSwallowsClickThenUp()
		{
			Cursor2DPick pick = new Cursor2DPick();
			pick.Arm(ModeA);
			Assert.Equal(Cursor2DPickInput.Place, pick.MouseDown(MouseButtons.Left, ModeA));
			Assert.False(pick.IsArmed);
			Assert.True(pick.MouseClick(MouseButtons.Left));
			Assert.True(pick.MouseUp(MouseButtons.Left));
			Assert.False(pick.MouseUp(MouseButtons.Left));
			Assert.False(pick.MouseClick(MouseButtons.Left));
		}

		[Fact]
		public void LeftPlacesAndSwallowsUpThenClick()
		{
			Cursor2DPick pick = new Cursor2DPick();
			pick.Arm(ModeA);
			Assert.Equal(Cursor2DPickInput.Place, pick.MouseDown(MouseButtons.Left, ModeA));
			Assert.True(pick.MouseUp(MouseButtons.Left));
			Assert.True(pick.MouseClick(MouseButtons.Left));
			Assert.False(pick.MouseClick(MouseButtons.Left));
			Assert.False(pick.MouseUp(MouseButtons.Left));
		}

		[Fact]
		public void StaleReleasedEntryIsDroppedByNextDown()
		{
			Cursor2DPick pick = new Cursor2DPick();
			pick.Arm(ModeA);
			pick.MouseDown(MouseButtons.Left, ModeA);
			Assert.True(pick.MouseUp(MouseButtons.Left));
			Assert.Equal(Cursor2DPickInput.PassThrough, pick.MouseDown(MouseButtons.Left, ModeA));
			Assert.False(pick.MouseClick(MouseButtons.Left));
			Assert.False(pick.MouseUp(MouseButtons.Left));
		}

		[Fact]
		public void RightCancelsAndIsSwallowed()
		{
			Cursor2DPick pick = new Cursor2DPick();
			pick.Arm(ModeA);
			Assert.Equal(Cursor2DPickInput.Cancel, pick.MouseDown(MouseButtons.Right, ModeA));
			Assert.False(pick.IsArmed);
			Assert.True(pick.MouseUp(MouseButtons.Right));
			Assert.True(pick.MouseClick(MouseButtons.Right));
			Assert.False(pick.MouseClick(MouseButtons.Left));
		}

		[Fact]
		public void MiddlePassesThroughAndStaysArmed()
		{
			Cursor2DPick pick = new Cursor2DPick();
			pick.Arm(ModeA);
			Assert.Equal(Cursor2DPickInput.PassThrough, pick.MouseDown(MouseButtons.Middle, ModeA));
			Assert.False(pick.MouseUp(MouseButtons.Middle));
			Assert.True(pick.IsArmed);
		}

		[Fact]
		public void ClickInAnotherModeCancels()
		{
			Cursor2DPick pick = new Cursor2DPick();
			pick.Arm(ModeA);
			Assert.Equal(Cursor2DPickInput.Cancel, pick.MouseDown(MouseButtons.Left, ModeB));
			Assert.False(pick.IsArmed);
		}

		[Fact]
		public void EscapeCancelsOnlyWhenArmed()
		{
			Cursor2DPick pick = new Cursor2DPick();
			pick.Arm(ModeA);
			Assert.False(pick.KeyDown(Keys.G));
			Assert.True(pick.IsArmed);
			Assert.True(pick.KeyDown(Keys.Escape | Keys.Shift));
			Assert.False(pick.IsArmed);
			Assert.False(pick.KeyDown(Keys.Escape));
		}

		[Fact]
		public void DoubleClickAfterPlaceIsSwallowedOnce()
		{
			Cursor2DPick pick = new Cursor2DPick();
			pick.Arm(ModeA);
			pick.MouseDown(MouseButtons.Left, ModeA);
			Assert.Equal(MouseButtons.Left, pick.Held);
			pick.MouseClick(MouseButtons.Left);
			pick.MouseUp(MouseButtons.Left);
			Assert.Equal(MouseButtons.None, pick.Held);

			// Second press of the double click: acts normally, but its DoubleClick is dropped
			Assert.Equal(Cursor2DPickInput.PassThrough, pick.MouseDown(MouseButtons.Left, ModeA));
			Assert.True(pick.MouseDoubleClick(MouseButtons.Left));
			Assert.False(pick.MouseUp(MouseButtons.Left));

			// A later, real double click passes through
			Assert.Equal(Cursor2DPickInput.PassThrough, pick.MouseDown(MouseButtons.Left, ModeA));
			Assert.False(pick.MouseDoubleClick(MouseButtons.Left));
		}

		[Fact]
		public void UnarmedDoubleClickPassesThrough()
		{
			Cursor2DPick pick = new Cursor2DPick();
			pick.MouseDown(MouseButtons.Left, ModeA);
			pick.MouseDown(MouseButtons.Left, ModeA);
			Assert.False(pick.MouseDoubleClick(MouseButtons.Left));
			Assert.Equal(MouseButtons.None, pick.Held);
		}

		[Fact]
		public void ArmTwiceKeepsLatestMode()
		{
			Cursor2DPick pick = new Cursor2DPick();
			pick.Arm(ModeA);
			pick.Arm(ModeB);
			Assert.True(pick.IsArmed);
			Assert.Equal(Cursor2DPickInput.Place, pick.MouseDown(MouseButtons.Left, ModeB));
		}
	}
}
