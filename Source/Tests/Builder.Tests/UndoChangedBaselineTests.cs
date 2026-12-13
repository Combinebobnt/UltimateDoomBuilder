using CodeImp.DoomBuilder.Editing;
using Xunit;

namespace Builder.Tests
{
	// A wrong clear reports a changed map as clean and loses work on close, so every doubt keeps the flag
	public class UndoChangedBaselineTests
	{
		[Fact]
		public void ClearsForTheRecordedLevelOnACleanMap()
		{
			UndoChangedBaseline b = new UndoChangedBaseline();
			b.Record(5, false);
			Assert.True(b.ShouldClear(5));
		}

		[Fact]
		public void KeepsTheFlagWhenTheMapWasAlreadyChanged()
		{
			UndoChangedBaseline b = new UndoChangedBaseline();
			b.Record(5, true);
			Assert.False(b.ShouldClear(5));
		}

		[Fact]
		public void KeepsTheFlagForAnotherLevel()
		{
			UndoChangedBaseline b = new UndoChangedBaseline();
			b.Record(5, false);
			Assert.False(b.ShouldClear(4));
			Assert.False(b.ShouldClear(6));
		}

		[Fact]
		public void KeepsTheFlagAfterInvalidate()
		{
			// Also the stale-ticket case: an undo and redo re-stamp an older level with the newest ticket
			UndoChangedBaseline b = new UndoChangedBaseline();
			b.Record(5, false);
			b.Invalidate();
			Assert.False(b.ShouldClear(5));
		}

		[Fact]
		public void KeepsTheFlagBeforeAnyRecord()
		{
			UndoChangedBaseline b = new UndoChangedBaseline();
			Assert.False(b.ShouldClear(0));
			Assert.False(b.ShouldClear(1));
		}

		[Fact]
		public void SecondRecordReplacesTheFirst()
		{
			UndoChangedBaseline b = new UndoChangedBaseline();
			b.Record(5, false);
			b.Record(6, true);
			Assert.False(b.ShouldClear(5));
			Assert.False(b.ShouldClear(6));

			b.Record(7, false);
			Assert.True(b.ShouldClear(7));

			b.Invalidate();
			b.Record(8, false);
			Assert.True(b.ShouldClear(8));
		}
	}
}
