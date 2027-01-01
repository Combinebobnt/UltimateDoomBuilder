using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Plugins;
using CodeImp.DoomBuilder.Types;
using CodeImp.DoomBuilder.Windows;
using static Builder.Tests.CollabUndoTests;

namespace Builder.Tests
{
	// Scripted cases for what the authority's answers, a branch restore and a compound run do to one mapper's history
	[Collection("GeneralStatics")]
	public class CollabUndoActionTests
	{
		private static long[] Things(SyncRig rig) { return rig[1].Map.Things.Select(t => rig[1].IdOf(t)).ToArray(); }

		private static Vector2D Pos(SyncRig rig, int peer, long thing) { return (Vector2D)rig[peer].Find<Thing>(thing).Position; }

		// A level of its own that moves one thing
		private static void Move(SyncRig rig, int peer, string description, long thing, double x, double y)
		{
			Level(rig, peer, description, map => rig[peer].Find<Thing>(thing).Move(new Vector3D(x, y, 0)));
		}

		// Mapper 2 moves a thing and the authority accepts it; mapper 1 has not seen it yet
		private static void RemoteFirst(SyncRig rig, long thing)
		{
			Move(rig, 2, "Remote move", thing, 200, 100);
			Assert.NotNull(rig.Flush(2));
			rig.Submit(2);
		}

		private static readonly Vector2D Remote = new Vector2D(200, 100);

		// Mapper 1 moves three things in levels A, B and C
		private static long[] Three(SyncRig rig)
		{
			long[] t = Things(rig);
			Move(rig, 1, "A", t[0], 40, 48);
			Move(rig, 1, "B", t[1], 56, 48);
			Move(rig, 1, "C", t[2], 72, 48);
			rig.Settle();
			return t;
		}

		#region ================== Branch restore

		// Levels A and C on the undo stack, with B undone and discarded by C
		private static long[] Branch(SyncRig rig)
		{
			long[] t = Things(rig);
			Move(rig, 1, "A", t[0], 40, 48);
			Move(rig, 1, "B", t[1], 56, 48);
			rig.Settle();
			Act(rig, 1, m => m.PerformUndo());
			rig.Settle();
			Move(rig, 1, "C", t[2], 72, 48);
			rig.Settle();
			Assert.Equal("C,A|", Stacks(rig, 1));
			Assert.Equal(1, Undo(rig, 1).DiscardedBranchCount);
			return t;
		}

		[Fact]
		public void ABranchRestoreIsOneActionAndRestoringAgainSwitchesBack()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			Vector2D homeb = Pos(rig, 1, Things(rig)[1]), homec = Pos(rig, 1, Things(rig)[2]);
			long[] t = Branch(rig);

			// The undo of C and the redo of B leave as one delta
			Act(rig, 1, m => m.RestoreDiscardedBranch());
			Assert.Empty(rig[1].Refusals);
			Assert.Single(rig[1].Outbox);
			Assert.Equal("B,A|", Stacks(rig, 1));
			Assert.Equal(1, undo.DiscardedBranchCount);
			Assert.Equal(new Vector2D(56, 48), Pos(rig, 1, t[1]));
			Assert.Equal(homec, Pos(rig, 1, t[2]));
			rig.Settle();

			Act(rig, 1, m => m.RestoreDiscardedBranch());
			Assert.Single(rig[1].Outbox);
			Assert.Equal("C,A|", Stacks(rig, 1));
			Assert.Equal(1, undo.DiscardedBranchCount);
			Assert.Equal(homeb, Pos(rig, 1, t[1]));
			Assert.Equal(new Vector2D(72, 48), Pos(rig, 1, t[2]));
			Assert.Empty(rig[1].Refusals);
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ABranchRestoreWithABlockedLevelPlaysNothingNotEvenTheWayToTheBranchPoint()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			long[] t = Branch(rig);
			Move(rig, 2, "Move B's thing", t[1], 200, 100);
			rig.Settle();

			UndoRefusal refusal = Refused(rig, 1, m => m.RestoreDiscardedBranch());
			Assert.Equal(UndoRefusalCause.Blocked, refusal.Cause);
			Assert.Equal(new[] { "C", "B" }, refusal.Levels);
			Assert.Equal("Restore of 2 changes refused at B: mapper 2 changed 1 of its things.", refusal.Sentence);
			Assert.Equal(1, undo.DiscardedBranchCount);

			// The line the mapper is on still undoes
			Act(rig, 1, m => m.PerformUndo(2));
			Assert.Single(rig[1].Refusals);
			Assert.Equal("|A,C", Stacks(rig, 1));
			rig.Settle();
			rig.AssertConverged();
		}

		// On the way to the branch point (C), and with C undone and the stacks swapped (B)
		[Theory]
		[InlineData("C")]
		[InlineData("B")]
		public void AThrowInsideABranchRestoreLeavesTheMapTheHistoryAndTheBranch(string failing)
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			long[] t = Branch(rig);

			HeadlessUndoHost host = rig[1].Stand.UndoHost!;
			int undos = host.UndoBegun - host.UndoEnds, redos = host.RedoBegun - host.RedoEnds;
			undo.PlaybackProbe = level => { if(level.Description == failing) throw new InvalidOperationException("probe"); };
			UndoRefusal refusal = Refused(rig, 1, m => m.RestoreDiscardedBranch());
			Assert.Equal(UndoRefusalCause.Fault, refusal.Cause);

			// The undo or redo that threw is ended with the host, and not the other one
			Assert.Equal(undos, host.UndoBegun - host.UndoEnds);
			Assert.Equal(redos, host.RedoBegun - host.RedoEnds);
			Assert.True(refusal.TakenBack);
			Assert.Equal(failing == "C" ? new[] { "C" } : new[] { "C", "B" }, refusal.Levels);
			Assert.Equal(failing == "C" ? "Restore of C refused: it could not be played back." : "Restore of 2 changes refused at B: it could not be played back.", refusal.Sentence);
			Assert.Equal(1, undo.DiscardedBranchCount);

			undo.PlaybackProbe = null;
			Act(rig, 1, m => m.RestoreDiscardedBranch());
			Assert.Single(rig[1].Refusals);
			Assert.Equal("B,A|", Stacks(rig, 1));
			Assert.Equal(new Vector2D(56, 48), Pos(rig, 1, t[1]));
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ABranchRestoreTheAuthorityRejectsPutsTheHistoryAndTheBranchBack()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			long[] t = Branch(rig);
			RemoteFirst(rig, t[1]);

			Act(rig, 1, m => m.RestoreDiscardedBranch());
			Assert.Empty(rig[1].Refusals);
			Assert.Equal("B,A|", Stacks(rig, 1));
			rig.Submit(1);
			rig.Drain(1);

			UndoRefusal refusal = rig[1].Refusals.Single();
			Assert.Equal(UndoRefusalCause.Rejected, refusal.Cause);
			Assert.Equal("Restore of 2 changes refused at B: mapper 2 changed 1 of its things.", refusal.Sentence);
			Assert.Equal("C,A|", Stacks(rig, 1));
			Assert.Equal(1, undo.DiscardedBranchCount);
			Assert.Empty(rig[1].Notices);
			Assert.Equal(new Vector2D(72, 48), Pos(rig, 1, t[2]));
			Assert.Equal(Remote, Pos(rig, 1, t[1]));

			// The branch is there, and blocked now
			refusal = Refused(rig, 1, m => m.RestoreDiscardedBranch());
			Assert.Equal(UndoRefusalCause.Blocked, refusal.Cause);
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ABranchRestoreRejectedAfterANewEditPutsItsLevelsBackOneByOneAndKeepsTheNewEdit()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			long[] t = Branch(rig);
			RemoteFirst(rig, t[1]);

			Act(rig, 1, m => m.RestoreDiscardedBranch());
			Assert.Equal("B,A|", Stacks(rig, 1));

			// The new edit moves the history on before the answer, so the history from before the restore cannot come back whole
			Move(rig, 1, "N", t[0], 24, 48);
			Assert.Equal("N,B,A|", Stacks(rig, 1));
			Assert.NotNull(rig.Flush(1));
			rig.Submit(1);
			rig.Drain(1);

			UndoRefusal refusal = rig[1].Refusals.Single();
			Assert.Equal(UndoRefusalCause.Rejected, refusal.Cause);
			Assert.Equal("N,C,A|", Stacks(rig, 1));
			Assert.Equal(new Vector2D(24, 48), Pos(rig, 1, t[0]));
			Assert.Equal(Remote, Pos(rig, 1, t[1]));
			Assert.Equal(new Vector2D(72, 48), Pos(rig, 1, t[2]));
			rig.Settle();
			rig.AssertConverged();
		}

		// The editor side with a mode that refuses every undo
		private sealed class UndoRefusingHost : IUndoHost
		{
			private readonly IUndoHost inner;

			public UndoRefusingHost(IUndoHost inner) { this.inner = inner; }

			public Plugin FindGroupPlugin(object groupsource) { return inner.FindGroupPlugin(groupsource); }
			public void UndoCreated() { inner.UndoCreated(); }
			public void UndoWithdrawn() { inner.UndoWithdrawn(); }
			public bool BeginUndo() { return false; }
			public bool BeginRedo() { return inner.BeginRedo(); }
			public void UpdateMapAfterPlayback() { inner.UpdateMapAfterPlayback(); }
			public void UndoEnded() { inner.UndoEnded(); }
			public void RedoEnded() { inner.RedoEnded(); }
			public void RefreshAfterUndo() { inner.RefreshAfterUndo(); }
			public void RefreshAfterRedo() { inner.RefreshAfterRedo(); }
			public bool CancelVolatileMode() { return inner.CancelVolatileMode(); }
			public bool IsClassicMode { get { return inner.IsClassicMode; } }
			public void UpdateInterface() { inner.UpdateInterface(); }
			public void DisplayStatus(StatusType type, string message) { inner.DisplayStatus(type, message); }
			public void PostStatus(StatusType type, string message) { inner.PostStatus(type, message); }
			public object BeginWait() { return inner.BeginWait(); }
			public void EndWait(object previous) { inner.EndWait(previous); }
			public string BranchRestoreShortcut { get { return inner.BranchRestoreShortcut; } }
		}

		[Fact]
		public void ABranchRestoreWhoseWalkToTheBranchPointIsRefusedRestoresAndSendsNothing()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			long[] t = Branch(rig);
			IUndoHost host = (IUndoHost)CollabTest.Get(undo, "host")!;
			CollabTest.Set(undo, "host", new UndoRefusingHost(host));

			Act(rig, 1, m => m.RestoreDiscardedBranch());
			CollabTest.Set(undo, "host", host);
			Assert.Contains("Warning: Could not reach the branch point. Nothing restored.", rig[1].Stand.UndoHost!.Status);
			Assert.Empty(rig[1].Refusals);
			Assert.Null(rig.Flush(1));
			Assert.Empty(rig[1].Outbox);
			Assert.Equal("C,A|", Stacks(rig, 1));
			Assert.Equal(1, undo.DiscardedBranchCount);
			Assert.Equal(new Vector2D(72, 48), Pos(rig, 1, t[2]));

			// Once the mode lets the undo through, the restore works
			Act(rig, 1, m => m.RestoreDiscardedBranch());
			Assert.Equal("B,A|", Stacks(rig, 1));
			Assert.Equal(new Vector2D(56, 48), Pos(rig, 1, t[1]));
			rig.Settle();
			rig.AssertConverged();
		}

		#endregion

		#region ================== The checks on what a playback changed

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void AnUndoThatChangesWhatNoLevelHoldsOrWhatAnotherMapperWroteLastIsTakenBackAndReportedOnce(bool outside)
		{
			SyncRig rig = new SyncRig(2, undo: true);
			long[] t = Things(rig);
			Move(rig, 1, "A", t[0], 40, 48);
			rig.Settle();
			UndoLevelInfo info = Undo(rig, 1).NextUndo.Session;
			if(outside)
			{
				// The level forgets the thing it moved, as a missed record would
				foreach(KeySet set in new[] { info.Changed, info.Wire })
				{
					CollabTest.Set(set, "open", null);
					CollabTest.Set(set, "frozen", new ElementKey[0]);
				}
			}
			else
			{
				// The table names another mapper as the thing's last writer, with no block on the level: a missed event
				CollabTest.Set(rig[1].Session.Expected.Get(Key(RecordType.Thing, t[0])), "WriterPeer", 2);
			}

			UndoRefusal refusal = Refused(rig, 1, m => m.PerformUndo());
			Assert.Equal(outside ? UndoRefusalCause.OutsideLevel : UndoRefusalCause.NotLastWriter, refusal.Cause);
			Assert.True(refusal.TakenBack);
			Assert.Equal(new[] { Key(RecordType.Thing, t[0]) }, refusal.Elements);
			Assert.Equal(outside ? "Undo of A refused: it would have changed 1 thing outside it." : "Undo of A refused: another mapper wrote 1 of its things last.", refusal.Sentence);

			// The session's own report of a refused edit is not raised beside it
			Assert.Empty(rig[1].Refused);
			rig.Settle();
			rig.AssertConverged();
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void AWriteNobodyMarkedLeavesBeforeAnUndoAndSurvivesOneThatIsTakenBack(bool thrown)
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			long[] t = Things(rig);
			Move(rig, 1, "A", t[0], 40, 48);
			rig.Settle();

			// No tap hears an argument written in place
			rig.Edit(1, map => rig[1].Find<Thing>(t[0]).Args[0] = 7);
			if(thrown)
			{
				undo.PlaybackProbe = level => { throw new InvalidOperationException("probe"); };
				Refused(rig, 1, m => m.PerformUndo());
				undo.PlaybackProbe = null;
				Assert.Equal(7, rig[1].Find<Thing>(t[0]).Args[0]);
			}
			else
			{
				Act(rig, 1, m => m.PerformUndo());
				Assert.Equal(2, rig[1].Outbox.Count);
			}

			// It left as a delta of its own, ahead of the undo
			Delta first = rig[1].Outbox[0];
			Assert.Equal(Key(RecordType.Thing, t[0]), first.Changes.Single().Key);
			rig.Submit(1);
			rig.Drain(2);
			if(thrown) Assert.Equal(7, rig[2].Find<Thing>(t[0]).Args[0]);
			Assert.Empty(rig[1].Refused);
			rig.Settle();
			rig.AssertConverged();
		}

		#endregion

		#region ================== Answers

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void WhenAnUndoIsRejectedTheRedoLevelOfAnOlderLevelUndoneAfterItLeaves(bool parked)
		{
			SyncRig rig = new SyncRig(2, undo: true);
			long[] t = Things(rig);
			Vector2D homea = Pos(rig, 1, t[0]);
			Move(rig, 1, "A", t[0], 40, 48);
			Move(rig, 1, "B", t[1], 56, 48);
			rig.Settle();
			RemoteFirst(rig, t[1]);

			Act(rig, 1, m => m.PerformUndo());
			Act(rig, 1, m => m.PerformUndo());
			Assert.Equal("|A,B", Stacks(rig, 1));

			// The same with A's redo level parked under a compound run
			if(parked) Act(rig, 1, m => m.BeginCompound("Run"));
			rig.Submit(1);
			rig.Drain(1);

			UndoRefusal refusal = rig[1].Refusals.Single();
			Assert.Equal("Undo of B refused: mapper 2 changed 1 of its things.", refusal.Sentence);
			LevelNotice notice = rig[1].Notices.Single();
			Assert.True(notice.Order);
			Assert.Equal(new[] { "A" }, notice.Levels);
			Assert.Equal("A can no longer be redone after the refusal.", notice.Sentence);
			if(parked)
			{
				Assert.Equal("Run,B|", Stacks(rig, 1));
				Act(rig, 1, m => m.EndCompound());
			}
			Assert.Equal("B|", Stacks(rig, 1));
			Assert.Equal(homea, Pos(rig, 1, t[0]));
			Assert.Equal(Remote, Pos(rig, 1, t[1]));
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ARedoRejectedAfterANewEditLeavesForGood()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			long[] t = Things(rig);
			Move(rig, 1, "A", t[0], 40, 48);
			rig.Settle();
			Act(rig, 1, m => m.PerformUndo());
			rig.Settle();
			RemoteFirst(rig, t[0]);

			Act(rig, 1, m => m.PerformRedo());
			Move(rig, 1, "N", t[2], 72, 48);
			Assert.Equal("N,A|", Stacks(rig, 1));
			rig.Flush(1);
			rig.Submit(1);
			rig.Drain(1);

			// Nothing comes back to a stack, so the notice is the whole report
			Assert.Empty(rig[1].Refusals);
			LevelNotice notice = rig[1].Notices.Single();
			Assert.True(notice.Order);
			Assert.Equal(new[] { "A" }, notice.Levels);
			Assert.Equal("N|", Stacks(rig, 1));
			Assert.Equal(Remote, Pos(rig, 1, t[0]));
			Assert.Equal(new Vector2D(72, 48), Pos(rig, 1, t[2]));
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ARejectedRedoComesBackUnderANewerRedoLevelParkedUnderARunWhoseLevelLeft()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			long[] t = Three(rig);
			for(int i = 0; i < 3; i++) Act(rig, 1, m => m.PerformUndo());
			rig.Settle();
			RemoteFirst(rig, t[0]);

			// The redo of A waits for its answer while B is redone and undone again; B's redo level is parked under a run
			Act(rig, 1, m => m.PerformRedo());
			Act(rig, 1, m => m.PerformRedo());
			Act(rig, 1, m => m.PerformUndo());
			Act(rig, 1, m => m.BeginCompound("Run"));
			Assert.Equal("Run,A|B,C", Stacks(rig, 1));

			// The parser refuses the run's edit, so the run's level leaves and nothing newer stands on the undo side
			Sector room = rig[1].Map.Sectors.First();
			rig.Edit(1, map =>
			{
				undo.CreateUndo("Step");
				room.Fields.BeforeFieldsChange();
				room.Fields["user_count"] = new UniValue(UniversalType.Integer, 1.5);
			});
			Assert.Null(rig.Flush(1));
			Assert.Equal("A|B,C", Stacks(rig, 1));
			rig.Submit(1);
			rig.Drain(1);

			UndoRefusal refusal = rig[1].Refusals.Single();
			Assert.Equal("Redo of A refused: mapper 2 changed 1 of its things.", refusal.Sentence);
			Assert.Equal("|A,B,C", Stacks(rig, 1));
			Act(rig, 1, m => m.EndCompound());
			Assert.Equal("|A,B,C", Stacks(rig, 1));
			Assert.Equal(Remote, Pos(rig, 1, t[0]));
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void AThrowWhileAnUndoSendsItsResultStillEndsTheActionForTheNextEdit()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			long[] t = Things(rig);
			Move(rig, 1, "A", t[0], 40, 48);
			rig.Settle();

			// The undo's delta is out when the send throws, inside the end of the action
			object send = CollabTest.Get(rig[1].Session, "send")!;
			CollabTest.Set(rig[1].Session, "send", (Action<Delta>)(d => { rig[1].Outbox.Add(d); throw new InvalidOperationException("probe"); }));
			Assert.Throws<InvalidOperationException>(() => Act(rig, 1, m => m.PerformUndo()));
			CollabTest.Set(rig[1].Session, "send", send);
			Assert.Single(rig[1].Outbox);

			// The next edit's delta is its own level's, not the undo's
			Move(rig, 1, "N", t[1], 56, 48);
			Assert.NotNull(rig.Flush(1));
			Assert.Single(undo.NextUndo.Session.Deltas);
			rig.Settle();
			Assert.Empty(rig[1].Refusals);
			Assert.Equal(new Vector2D(56, 48), Pos(rig, 2, t[1]));
			rig.AssertConverged();
		}

		[Fact]
		public void AnUndoAndItsRedoSentBeforeTheFirstIsRejectedUnwindToTheLevel()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			long[] t = Things(rig);
			Move(rig, 1, "A", t[0], 40, 48);
			rig.Settle();
			RemoteFirst(rig, t[0]);

			Act(rig, 1, m => m.PerformUndo());
			Act(rig, 1, m => m.PerformRedo());
			Assert.Equal("A|", Stacks(rig, 1));
			Assert.Equal(2, rig[1].Outbox.Count);
			rig.Submit(1);
			rig.Drain(1);

			UndoRefusal refusal = rig[1].Refusals.Single();
			Assert.Equal(UndoRefusalCause.Rejected, refusal.Cause);
			Assert.False(refusal.Redo);
			Assert.Equal("Undo of A refused: mapper 2 changed 1 of its things.", refusal.Sentence);
			Assert.Empty(rig[1].Notices);
			Assert.Equal("A|", Stacks(rig, 1));
			Assert.True(undo.StateOf(undo.NextUndo).Blocked);
			Assert.Equal(Remote, Pos(rig, 1, t[0]));
			rig.Settle();
			Assert.Single(rig[1].Refusals);
			rig.AssertConverged();
		}

		[Fact]
		public void ALevelUndoneAndRedoneWithNothingToSendStillLeavesWhenItsEditIsRefused()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			long[] t = Things(rig);
			Vector3D home = rig[1].Find<Thing>(t[0]).Position;
			RemoteFirst(rig, t[0]);

			// The level moves the thing away and back, each sent on its own, so playing it either way changes nothing
			Move(rig, 1, "A", t[0], 40, 48);
			Assert.NotNull(rig.Flush(1));
			rig.Edit(1, map => rig[1].Find<Thing>(t[0]).Move(home));
			Act(rig, 1, m => m.PerformUndo());
			Act(rig, 1, m => m.PerformRedo());
			Assert.Equal("A|", Stacks(rig, 1));
			Assert.Equal(2, rig[1].Outbox.Count);
			rig.Submit(1);
			rig.Drain(1);

			// Neither action has an answer to wait for; the level on the stack is still the refused edit's and leaves with it
			Assert.Empty(rig[1].Refusals);
			Assert.Equal("|", Stacks(rig, 1));
			LevelNotice notice = rig[1].Notices.Single();
			Assert.True(notice.Void);
			Assert.Contains("A", notice.Levels);
			Assert.Equal(Remote, Pos(rig, 1, t[0]));
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void AnUndoRejectedAfterANewEditComesBackUnderItAndTheDiscardedBranchGoes()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			long[] t = Things(rig);
			Vector2D homec = Pos(rig, 1, t[2]);
			Move(rig, 1, "A", t[0], 40, 48);
			rig.Settle();
			RemoteFirst(rig, t[0]);

			Act(rig, 1, m => m.PerformUndo());
			Move(rig, 1, "N", t[2], 72, 48);
			Assert.Equal("N|", Stacks(rig, 1));
			Assert.Equal(1, undo.DiscardedBranchCount);
			rig.Flush(1);
			rig.Submit(1);
			rig.Drain(1);

			UndoRefusal refusal = rig[1].Refusals.Single();
			Assert.Equal(UndoRefusalCause.Rejected, refusal.Cause);
			Assert.Equal("Undo of A refused: mapper 2 changed 1 of its things.", refusal.Sentence);
			LevelNotice notice = rig[1].Notices.Single();
			Assert.True(notice.Stash);
			Assert.Equal("N,A|", Stacks(rig, 1));
			Assert.False(undo.HasDiscardedBranch);

			Act(rig, 1, m => m.PerformUndo());
			Assert.Single(rig[1].Refusals);
			Assert.Equal("A|N", Stacks(rig, 1));
			Assert.Equal(homec, Pos(rig, 1, t[2]));
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ARefusedEditOfALevelSkippedMeanwhileIsNotReportedAgain()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			long[] t = Things(rig);
			RemoteFirst(rig, t[0]);
			Move(rig, 1, "A", t[0], 40, 48);
			Assert.NotNull(rig.Flush(1));

			// The other mapper's move arrives and blocks the level while its own edit still waits; the mapper skips it
			rig.Drain(1);
			Act(rig, 1, m => Assert.True(m.SkipLevel(m.NextUndo)));
			rig.Submit(1);
			rig.Drain(1);
			Assert.True(rig[1].Notices.Single().Skipped);
			Assert.Equal("|", Stacks(rig, 1));
			Assert.Equal(Remote, Pos(rig, 1, t[0]));
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void AMultiLevelUndoTheAuthorityRejectsPutsEveryLevelBackInOrder()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			long[] t = Three(rig);
			RemoteFirst(rig, t[1]);

			Act(rig, 1, m => m.PerformUndo(3));
			Assert.Equal("|A,B,C", Stacks(rig, 1));
			Assert.Single(rig[1].Outbox);
			rig.Submit(1);
			rig.Drain(1);

			UndoRefusal refusal = rig[1].Refusals.Single();
			Assert.Equal(UndoRefusalCause.Rejected, refusal.Cause);
			Assert.Equal(new[] { "C", "B", "A" }, refusal.Levels);
			Assert.Equal("Undo of 3 changes refused at B: mapper 2 changed 1 of its things.", refusal.Sentence);
			Assert.Equal("C,B,A|", Stacks(rig, 1));
			Assert.Empty(rig[1].Notices);
			Assert.Equal(new Vector2D(40, 48), Pos(rig, 1, t[0]));
			Assert.Equal(Remote, Pos(rig, 1, t[1]));
			Assert.Equal(new Vector2D(72, 48), Pos(rig, 1, t[2]));

			// The blocked one skipped, the other two undo
			Act(rig, 1, m => Assert.True(m.SkipLevel(m.GetUndoList()[1])));
			Act(rig, 1, m => m.PerformUndo(2));
			Assert.Single(rig[1].Refusals);
			Assert.Equal("|A,C", Stacks(rig, 1));
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void AfterAMultiLevelUndoEachRedoLevelIsBlockedOnlyByWhatItsOwnLevelChanged()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			long[] t = Three(rig);
			Act(rig, 1, m => m.PerformUndo(3));
			rig.Settle();

			// The three levels left as one delta; only the newest holds the thing changed here
			Move(rig, 2, "Move C's thing", t[2], 200, 100);
			rig.Settle();
			Act(rig, 1, m => m.PerformRedo());
			Act(rig, 1, m => m.PerformRedo());
			Assert.Empty(rig[1].Refusals);
			Assert.Equal("B,A|C", Stacks(rig, 1));
			UndoRefusal refusal = Refused(rig, 1, m => m.PerformRedo());
			Assert.Equal("Redo of C refused: mapper 2 changed 1 of its things.", refusal.Sentence);
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ALevelWhoseEditWaitsSuspendedCannotBeUndoneUntilTheEditIsAnswered()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			long corner = rig[1].IdOf(CollabToolSpikeTests.At(rig[1].Map, 0, 0));
			Linedef stood = null!;
			Level(rig, 1, "Stand", map => stood = map.CreateLinedef(rig[1].Find<Vertex>(corner), map.CreateVertex(new Vector2D(-64, -64))));
			Assert.NotNull(rig.Flush(1));
			long line = rig[1].IdOf(stood);

			// The vertex the new line reads moves before the line reaches the authority: the line waits, out of the map
			rig.Edit(2, map => rig[2].Find<Vertex>(corner).Move(new Vector2D(8, 8)));
			rig.Flush(2);
			rig.Submit(2);
			rig.Drain(1);
			Assert.True(rig[1].Session.Pending.Single().Suspended);
			Assert.False(undo.StateOf(undo.NextUndo).Blocked);

			UndoRefusal refusal = Refused(rig, 1, m => m.PerformUndo());
			Assert.Equal(UndoRefusalCause.Unanswered, refusal.Cause);
			Assert.False(refusal.CanSkip);
			Assert.Equal("Undo of Stand refused: an edit of its own still waits for its answer. Try again.", refusal.Sentence);

			// The vertex goes back, the line stands again and is accepted late; now the level undoes
			rig.Edit(2, map => rig[2].Find<Vertex>(corner).Move(new Vector2D(0, 0)));
			rig.Flush(2);
			rig.Submit(2);
			rig.Drain(1);
			Assert.False(rig[1].Session.Pending.Single().Suspended);
			rig.Settle();
			Assert.NotNull(rig[2].Find<Linedef>(line));
			Act(rig, 1, m => m.PerformUndo());
			Assert.Single(rig[1].Refusals);
			Assert.Equal("|Stand", Stacks(rig, 1));
			rig.Settle();
			Assert.Null(rig[2].Find<Linedef>(line));
			rig.AssertConverged();
		}

		[Fact]
		public void AnUndoneDeleteComesBackUnderItsIdAtTheSameIndexForEveryone()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			long[] t = Things(rig);
			Level(rig, 1, "Delete", map => rig[1].Find<Thing>(t[1]).Dispose());
			rig.Settle();
			Assert.Null(rig[2].Find<Thing>(t[1]));

			Act(rig, 1, m => m.PerformUndo());
			rig.Settle();
			Thing mine = rig[1].Find<Thing>(t[1]), theirs = rig[2].Find<Thing>(t[1]);
			Assert.NotNull(theirs);
			Assert.Equal(2, mine.Index);
			Assert.Equal(mine.Index, theirs.Index);
			Assert.Equal(mine.Position, theirs.Position);

			// And leaves again by redo, as the same element
			Act(rig, 1, m => m.PerformRedo());
			rig.Settle();
			Assert.Null(rig[2].Find<Thing>(t[1]));
			Assert.Empty(rig[1].Refusals);
			rig.AssertConverged();
		}

		#endregion

		#region ================== Withdraw

		[Fact]
		public void AWithdrawOfAnEditTheWireNeverSawSendsNothing()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			long[] t = Things(rig);
			Vector2D home = Pos(rig, 1, t[0]);
			int withdrawn = rig[1].Stand.UndoHost!.Withdrawn;
			Move(rig, 1, "W", t[0], 40, 48);
			Act(rig, 1, m => m.WithdrawUndo());

			Assert.Empty(rig[1].Outbox);
			Assert.Null(rig.Flush(1));
			Assert.Equal("|", Stacks(rig, 1));
			Assert.Equal(home, Pos(rig, 1, t[0]));
			Assert.Equal(withdrawn + 1, rig[1].Stand.UndoHost!.Withdrawn);
			Assert.Empty(rig[1].Refusals);
			rig.Settle();
			rig.AssertConverged();
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void AWithdrawOfAnEditAlreadySentSendsItsUndoAndARefusedEditTakesBothAway(bool rejected)
		{
			SyncRig rig = new SyncRig(2, undo: true);
			long[] t = Things(rig);
			Vector2D home = Pos(rig, 1, t[0]);
			if(rejected) RemoteFirst(rig, t[0]);
			Move(rig, 1, "W", t[0], 40, 48);
			Assert.NotNull(rig.Flush(1));
			Act(rig, 1, m => m.WithdrawUndo());
			Assert.Equal(2, rig[1].Outbox.Count);
			Assert.Equal("|", Stacks(rig, 1));
			Assert.Equal(home, Pos(rig, 1, t[0]));
			rig.Submit(1);
			rig.Drain(1);

			Assert.Empty(rig[1].Refusals);
			Assert.Equal("|", Stacks(rig, 1));
			if(rejected)
			{
				// The edit never stood, so there was nothing to withdraw: one notice, for the level
				LevelNotice notice = rig[1].Notices.Single();
				Assert.True(notice.Void);
				Assert.Equal(new[] { "W" }, notice.Levels);
				Assert.Equal(Remote, Pos(rig, 1, t[0]));
			}
			else
			{
				Assert.Empty(rig[1].Notices);
				Assert.Equal(home, Pos(rig, 1, t[0]));
			}
			rig.Settle();
			rig.AssertConverged();
		}

		#endregion

		#region ================== Races on geometry

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void AnUndoRacingALineStoodOnItsVertexLeavesWhicheverCameFirst(bool undofirst)
		{
			SyncRig rig = new SyncRig(2, undo: true);
			Level(rig, 1, "Draw", map => Assert.True(Tools.DrawLines(CollabToolSpikeTests.Points(512, 512, 576, 512, 576, 576, 512, 576, 512, 512))));
			rig.Settle();
			long corner = rig[1].IdOf(CollabToolSpikeTests.At(rig[1].Map, 576, 576));

			Level(rig, 2, "Stand a line", map => map.CreateLinedef(rig[2].Find<Vertex>(corner), map.CreateVertex(new Vector2D(704, 704))));
			Assert.NotNull(rig.Flush(2));
			Act(rig, 1, m => m.PerformUndo());
			Assert.Single(rig[1].Outbox);
			if(undofirst)
			{
				rig.Submit(1);
				rig.Submit(2);
			}
			else
			{
				rig.Submit(2);
				rig.Submit(1);
			}
			rig.Drain(1);
			rig.Drain(2);

			if(undofirst)
			{
				// The room is gone; the line had nothing to stand on and its level leaves
				Assert.Empty(rig[1].Refusals);
				Assert.Equal("|Draw", Stacks(rig, 1));
				LevelNotice notice = rig[2].Notices.Single();
				Assert.True(notice.Void);
				Assert.Equal(new[] { "Stand a line" }, notice.Levels);
				Assert.Equal("|", Stacks(rig, 2));
			}
			else
			{
				UndoRefusal refusal = rig[1].Refusals.Single();
				Assert.Equal(UndoRefusalCause.Rejected, refusal.Cause);
				Assert.Equal(BlockRule.Attached, refusal.Rule);
				Assert.Equal("Undo of Draw refused: mapper 2 attached 1 line to it.", refusal.Sentence);
				Assert.Equal("Draw|", Stacks(rig, 1));
				Assert.Empty(rig[2].Notices);
				Assert.Equal("Stand a line|", Stacks(rig, 2));
			}
			rig.Settle();
			rig.AssertConverged();
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void AnUndoOfADeleteRacingAChangeToAVertexItNeedsComesBackBlockedOrPlayable(bool removed)
		{
			SyncRig rig = new SyncRig(2, build: Loose, undo: true);
			UndoManager undo = Undo(rig, 1);
			Linedef doomed = CollabToolSpikeTests.Between(rig[1].Map, 600, 600, 700, 600);
			long lineid = rig[1].IdOf(doomed), bid = rig[1].IdOf(doomed.End);
			Level(rig, 1, "Delete line", map => doomed.Dispose());
			rig.Settle();

			// Removed, the vertex blocks the level for good; moved, it only makes this undo stale
			Level(rig, 2, "Change the vertex", map =>
			{
				if(removed) CollabToolSpikeTests.Between(map, 700, 600, 700, 700).Dispose();
				else rig[2].Find<Vertex>(bid).Move(new Vector2D(708, 600));
			});
			Assert.NotNull(rig.Flush(2));
			rig.Submit(2);
			Act(rig, 1, m => m.PerformUndo());
			Assert.Empty(rig[1].Refusals);
			rig.Submit(1);
			rig.Drain(1);

			UndoRefusal refusal = rig[1].Refusals.Single();
			Assert.Equal(UndoRefusalCause.Rejected, refusal.Cause);
			Assert.Equal("Delete line|", Stacks(rig, 1));
			if(removed)
			{
				Assert.Equal(BlockRule.NeededRemoved, refusal.Rule);
				Assert.Equal("Undo of Delete line refused: mapper 2 removed 1 vertex it needs.", refusal.Sentence);
				Assert.True(undo.StateOf(undo.NextUndo).Blocked);
			}
			else
			{
				Assert.False(refusal.CanSkip);
				Assert.Equal("Undo of Delete line refused: another mapper's edit came first. Try again.", refusal.Sentence);
				Assert.False(undo.StateOf(undo.NextUndo).Blocked);
				Act(rig, 1, m => m.PerformUndo());
				Assert.Single(rig[1].Refusals);
				Assert.Equal("|Delete line", Stacks(rig, 1));
				rig.Settle();
				Assert.NotNull(rig[2].Find<Linedef>(lineid));
			}
			rig.Settle();
			rig.AssertConverged();
		}

		#endregion

		#region ================== Kept changes

		[Fact]
		public void ASkippedLevelThatStoodALineOnAnOlderLevelsVertexBlocksThatLevel()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			Level(rig, 1, "Draw", map => Assert.True(Tools.DrawLines(CollabToolSpikeTests.Points(512, 512, 576, 512, 576, 576, 512, 576, 512, 512))));
			Linedef stood = null!;
			Level(rig, 1, "Stand", map => stood = map.CreateLinedef(CollabToolSpikeTests.At(map, 576, 576), map.CreateVertex(new Vector2D(704, 704))));
			rig.Settle();
			long line = rig[1].IdOf(stood), far = rig[1].IdOf(stood.End);

			// Moving the line's far end blocks the newer level only; a change to the line itself would block both
			Level(rig, 2, "Move the far end", map => rig[2].Find<Vertex>(far).Move(new Vector2D(712, 704)));
			rig.Settle();

			UndoRefusal refusal = Refused(rig, 1, m => m.PerformUndo());
			Assert.Equal(UndoRefusalCause.Blocked, refusal.Cause);
			Act(rig, 1, m => Assert.True(m.SkipLevel(m.NextUndo)));

			// The line stays, on a vertex the older level's undo would remove
			refusal = Refused(rig, 1, m => m.PerformUndo());
			Assert.Equal(UndoRefusalCause.Kept, refusal.Cause);
			Assert.Equal(BlockRule.Attached, refusal.Rule);
			Assert.Equal(new[] { Key(RecordType.Linedef, line) }, refusal.Elements);
			Assert.Equal("Undo of Draw refused: the changes kept from Stand attached 1 line to it.", refusal.Sentence);
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ASkippedLevelThatRemovedWhatAnOlderLevelNeedsBlocksThatLevel()
		{
			SyncRig rig = new SyncRig(2, build: Loose, undo: true);
			Linedef doomed = CollabToolSpikeTests.Between(rig[1].Map, 600, 600, 700, 600);
			long bid = rig[1].IdOf(doomed.End), thing = Things(rig)[0];
			Level(rig, 1, "Old", map => doomed.Dispose());
			Level(rig, 1, "New", map =>
			{
				// The bare line goes, and with it the vertex the older level's line stood on
				CollabToolSpikeTests.Between(map, 700, 600, 700, 700).Dispose();
				rig[1].Find<Thing>(thing).Move(new Vector3D(40, 48, 0));
			});
			rig.Settle();
			Move(rig, 2, "Move the thing", thing, 200, 100);
			rig.Settle();

			UndoRefusal refusal = Refused(rig, 1, m => m.PerformUndo());
			Assert.Equal(UndoRefusalCause.Blocked, refusal.Cause);
			Act(rig, 1, m => Assert.True(m.SkipLevel(m.NextUndo)));

			refusal = Refused(rig, 1, m => m.PerformUndo());
			Assert.Equal(UndoRefusalCause.Kept, refusal.Cause);
			Assert.Equal(BlockRule.NeededRemoved, refusal.Rule);
			Assert.Equal(new[] { Key(RecordType.Vertex, bid) }, refusal.Elements);
			Assert.Equal("Undo of Old refused: the changes kept from New removed 1 vertex it needs.", refusal.Sentence);
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ChangesKeptFromASkippedLevelBlockALevelAnUnansweredUndoHolds()
		{
			SyncRig rig = new SyncRig(2, build: Loose, undo: true);
			UndoManager undo = Undo(rig, 1);
			Linedef doomed = CollabToolSpikeTests.Between(rig[1].Map, 600, 600, 700, 600);
			long bid = rig[1].IdOf(doomed.End), thing = Things(rig)[0];
			Vector3D home = rig[1].Find<Thing>(thing).Position;

			// The level records the thing though it ends where it began, so nothing the level or its undo sends names it
			Level(rig, 1, "Old", map =>
			{
				doomed.Dispose();
				rig[1].Find<Thing>(thing).Move(new Vector3D(40, 48, 0));
				rig[1].Find<Thing>(thing).Move(home);
			});
			rig.Settle();

			// Another mapper moves a vertex the level needs, which makes the undo stale without blocking the level
			Level(rig, 2, "Move the vertex", map => rig[2].Find<Vertex>(bid).Move(new Vector2D(708, 600)));
			Assert.NotNull(rig.Flush(2));
			rig.Submit(2);
			Act(rig, 1, m => m.PerformUndo());
			Assert.Empty(rig[1].Refusals);

			// While the undo waits for its answer a newer level moves the thing, fails to play back and is skipped
			Move(rig, 1, "New", thing, 72, 80);
			undo.PlaybackProbe = level => { throw new InvalidOperationException("probe"); };
			UndoRefusal refusal = Refused(rig, 1, m => m.PerformUndo());
			Assert.Equal(UndoRefusalCause.Fault, refusal.Cause);
			undo.PlaybackProbe = null;
			Act(rig, 1, m => Assert.True(m.SkipLevel(m.NextUndo)));
			Assert.Equal("|", Stacks(rig, 1));
			rig.Submit(1);
			rig.Drain(1);

			// The undo is refused and its level comes back. Playing it would put the thing where the level found it, over
			// the skipped level's move, so it comes back blocked.
			refusal = rig[1].Refusals.Last();
			Assert.Equal(UndoRefusalCause.Rejected, refusal.Cause);
			Assert.Equal("Old|", Stacks(rig, 1));
			UndoLevelState state = undo.StateOf(undo.NextUndo);
			Assert.True(state.Blocked && state.CanSkip);
			Assert.Equal(UndoRefusalCause.Kept, state.Cause);
			Assert.Equal(new[] { Key(RecordType.Thing, thing) }, state.Elements);
			rig.Settle();
			Assert.Equal(new Vector2D(72, 80), Pos(rig, 1, thing));
			Assert.Equal(new Vector2D(72, 80), Pos(rig, 2, thing));
			rig.AssertConverged();
		}

		#endregion

		#region ================== Compound runs

		[Fact]
		public void ARollbackOfARunAnotherMapperBlockedIsRefusedAndTheRunStaysALevelAboveTheParkedOne()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			long[] t = Things(rig);
			Vector2D homea = Pos(rig, 1, t[0]);

			// P is still being recorded when the run begins, so it is parked under it
			Move(rig, 1, "P", t[0], 40, 48);
			Act(rig, 1, m => m.BeginCompound("Run"));
			rig.Edit(1, map =>
			{
				undo.CreateUndo("Step");
				rig[1].Find<Thing>(t[1]).Move(new Vector3D(56, 48, 0));
			});
			Assert.NotNull(rig.Flush(1));
			rig.Settle();
			Move(rig, 2, "Move the run's thing", t[1], 200, 100);
			rig.Settle();

			Act(rig, 1, m => Assert.False(m.RollbackCompound()));
			UndoRefusal refusal = rig[1].Refusals.Single();
			Assert.Equal(UndoRefusalCause.Blocked, refusal.Cause);
			Assert.Equal("Undo of Run refused: mapper 2 changed 1 of its things.", refusal.Sentence);
			Assert.False(undo.CompoundActive);
			Assert.Equal("Run,P|", Stacks(rig, 1));

			Act(rig, 1, m => Assert.True(m.SkipLevel(m.NextUndo)));
			Act(rig, 1, m => m.PerformUndo());
			Assert.Single(rig[1].Refusals);
			Assert.Equal(homea, Pos(rig, 1, t[0]));
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ARunWhoseEditIsRefusedStopsAndItsRollbackSaysWhatStays()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			long[] t = Things(rig);
			Sector room = rig[1].Map.Sectors.First();
			Act(rig, 1, m => m.BeginCompound("Run"));
			rig.Edit(1, map =>
			{
				undo.CreateUndo("Step 1");
				rig[1].Find<Thing>(t[0]).Move(new Vector3D(40, 48, 0));
			});
			Assert.NotNull(rig.Flush(1));

			// The parser refuses the field, so the edit never leaves and the run's level is void
			rig.Edit(1, map =>
			{
				room.Fields.BeforeFieldsChange();
				room.Fields["user_count"] = new UniValue(UniversalType.Integer, 1.5);
			});
			Assert.Null(rig.Flush(1));
			Assert.True(undo.CompoundAborted);
			Assert.Equal("an edit was refused in the shared session", undo.CompoundAbortReason);
			Assert.Null(undo.RecordingLevel);

			// A step that still runs is in no level; once sent, a rollback cannot take it back
			rig.Edit(1, map => rig[1].Find<Thing>(t[2]).Move(new Vector3D(72, 48, 0)));
			Assert.NotNull(rig.Flush(1));
			Act(rig, 1, m => Assert.True(m.RollbackCompound()));
			Assert.Contains("Warning: Changes made after the refused edit were shared already and stay in the map.", rig[1].Stand.UndoHost!.Status);
			Assert.False(undo.CompoundActive);
			Assert.Equal("|", Stacks(rig, 1));
			rig.Settle();
			Assert.Equal(new Vector2D(40, 48), Pos(rig, 2, t[0]));
			Assert.Equal(new Vector2D(72, 48), Pos(rig, 2, t[2]));
			Assert.Empty(rig[1].Refusals);
			rig.AssertConverged();
		}

		#endregion
	}
}
