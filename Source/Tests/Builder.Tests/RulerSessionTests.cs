using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Geometry;
using Xunit;

namespace Builder.Tests
{
	public class RulerSessionTests
	{
		private static readonly Vector2D A = new Vector2D(0, 0);
		private static readonly Vector2D B = new Vector2D(64, 32);
		private static readonly Vector2D C = new Vector2D(-16, 8);

		[Fact]
		public void ClickMoveClickFinishes()
		{
			RulerSession s = new RulerSession();
			Assert.Equal(RulerSessionState.Pending, s.Press(A));
			Assert.Equal(RulerSessionState.Pending, s.Release()); // released on the start point
			Assert.True(s.Move(B));
			Assert.False(s.Move(B));
			Assert.Equal(RulerSessionState.Done, s.Press(C));
			Assert.Equal(A, s.Start);
			Assert.Equal(C, s.End);
		}

		[Fact]
		public void PressDragReleaseFinishes()
		{
			RulerSession s = new RulerSession();
			s.Press(A);
			s.Move(B);
			Assert.Equal(RulerSessionState.Done, s.Release());
			Assert.Equal(B, s.End);
		}

		[Fact]
		public void SecondPressOnTheStartFinishesAtLengthZero()
		{
			RulerSession s = new RulerSession();
			s.Press(A);
			s.Release();
			Assert.Equal(RulerSessionState.Done, s.Press(A));
			Assert.Equal(s.Start, s.End);
		}

		[Fact]
		public void IdleAndDoneIgnoreMoveAndRelease()
		{
			RulerSession s = new RulerSession();
			Assert.False(s.Move(B));
			Assert.Equal(RulerSessionState.Idle, s.Release());

			s.Press(A);
			s.Move(B);
			s.Release();
			Assert.False(s.Move(C));
			Assert.Equal(RulerSessionState.Done, s.Release());
			Assert.Equal(B, s.End);

			// A press after Done starts over
			Assert.Equal(RulerSessionState.Pending, s.Press(C));
			Assert.Equal(C, s.Start);
		}

		[Fact]
		public void ClearReturnsToIdle()
		{
			RulerSession s = new RulerSession();
			s.Press(A);
			s.Move(B);
			s.Clear();
			Assert.Equal(RulerSessionState.Idle, s.State);
			Assert.False(s.Move(C));
		}
	}
}
