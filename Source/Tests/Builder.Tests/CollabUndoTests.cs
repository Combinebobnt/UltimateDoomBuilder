using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Types;

namespace Builder.Tests
{
	// Scripted cases for undo and redo with other mappers in the session, no randomness
	[Collection("GeneralStatics")]
	public class CollabUndoTests
	{
		internal static UndoManager Undo(SyncRig rig, int peer) { return rig[peer].Stand.Undo!; }

		// A new undo level and the edit recorded into it
		internal static void Level(SyncRig rig, int peer, string description, Action<MapSet> change)
		{
			rig.Edit(peer, map =>
			{
				Undo(rig, peer).CreateUndo(description);
				change(map);
			});
		}

		internal static void Act(SyncRig rig, int peer, Action<UndoManager> action)
		{
			rig.Edit(peer, map => action(Undo(rig, peer)));
		}

		internal static Dictionary<ElementKey, ulong> Prints(SyncRig rig, int peer)
		{
			PublicState state = PublicState.Read(rig[peer].Map, rig[peer].Session.Registry);
			Assert.True(state.Faults.Count == 0, string.Join("\n", state.Faults));
			return state.Prints;
		}

		internal static string Stacks(SyncRig rig, int peer)
		{
			UndoManager undo = Undo(rig, peer);
			return string.Join(",", undo.GetUndoList().Select(u => u.Description)) + "|" + string.Join(",", undo.GetRedoList().Select(u => u.Description));
		}

		internal static long StreamLength(SyncRig rig, int peer)
		{
			return ((MemoryStream)CollabTest.Get(Undo(rig, peer), "stream")!).Length;
		}

		internal static ElementKey Key(RecordType type, long id) { return new ElementKey(type, id); }

		// An undo that must be refused: one report, and the map and both stacks as they were
		internal static UndoRefusal Refused(SyncRig rig, int peer, Action<UndoManager> action)
		{
			Dictionary<ElementKey, ulong> before = Prints(rig, peer);
			string stacks = Stacks(rig, peer);
			int reports = rig[peer].Refusals.Count;
			Act(rig, peer, action);
			Assert.Equal(reports + 1, rig[peer].Refusals.Count);
			Assert.Equal(stacks, Stacks(rig, peer));
			Dictionary<ElementKey, ulong> after = Prints(rig, peer);
			Assert.Equal(before.Count, after.Count);
			foreach(KeyValuePair<ElementKey, ulong> e in before) Assert.True(after.ContainsKey(e.Key) && after[e.Key] == e.Value, e.Key + " changed");
			Assert.Null(rig.Flush(peer));
			UndoRefusal refusal = rig[peer].Refusals.Last();
			Assert.Contains("Warning: " + refusal.Sentence, rig[peer].Stand.UndoHost!.Status);
			return refusal;
		}

		[Fact]
		public void ARemoteApplyAndALocalRollbackRecordNothingAndTheNextChangeRecords()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			Thing mine = rig[1].Map.Things.First();
			long id = rig[1].IdOf(mine);
			Level(rig, 1, "Move thing", map => mine.Move(new Vector3D(40, 48, 0)));
			rig.Settle();
			long length = StreamLength(rig, 1);

			// Another mapper's change is written into the map and into no level
			Level(rig, 2, "Move it elsewhere", map => rig[2].Find<Thing>(id).Move(new Vector3D(72, 80, 0)));
			rig.Settle();
			Assert.Equal(new Vector2D(72, 80), (Vector2D)rig[1].Find<Thing>(id).Position);
			Assert.Equal(length, StreamLength(rig, 1));

			// The thing was the element last recorded; after the session wrote it, its next change records again
			rig.Edit(1, map => rig[1].Find<Thing>(id).Move(new Vector3D(16, 16, 0)));
			Assert.True(StreamLength(rig, 1) > length);
			rig.Settle();

			// An edit the session refuses here is taken back without a record
			Sector room = rig[1].Map.Sectors.First();
			rig.Edit(1, map =>
			{
				room.Fields.BeforeFieldsChange();
				room.Fields["user_count"] = new UniValue(UniversalType.Integer, 1.5);
			});
			Assert.Null(rig.Flush(1));
			Assert.Equal(RefusalCause.LocalCheck, rig[1].Refused.Single().Cause);
			Assert.False(room.Fields.ContainsKey("user_count"));

			// The level that recorded the refused edit is void: it leaves, what was accepted of it stays, and nothing records until the next level
			LevelNotice left = rig[1].Notices.Single();
			Assert.True(left.Void);
			Assert.Equal(new[] { "Move thing" }, left.Levels);
			Assert.Equal(new[] { Key(RecordType.Thing, id) }, left.Kept);
			Assert.Equal("|", Stacks(rig, 1));
			Assert.Null(Undo(rig, 1).RecordingLevel);
			rig.Edit(1, map => room.FloorHeight += 8);
			Assert.Null(Undo(rig, 1).RecordingLevel);
			Level(rig, 1, "Raise floor", map => room.FloorHeight += 8);
			Assert.True(StreamLength(rig, 1) > 0);
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void AnUndoTheAuthorityRejectsPutsItsLevelBackBlockedAndItsTwinLeaves()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			Thing a = rig[1].Map.Things.First();
			long aid = rig[1].IdOf(a);
			Level(rig, 1, "A", map => a.Move(new Vector3D(40, 48, 0)));
			rig.Settle();

			// Another mapper's change reaches the authority first; this mapper has not seen it when the undo plays
			Level(rig, 2, "Move A's thing", map => rig[2].Find<Thing>(aid).Move(new Vector3D(200, 100, 0)));
			rig.Flush(2);
			rig.Submit(2);
			Act(rig, 1, m => m.PerformUndo());
			Assert.Empty(rig[1].Refusals);
			Assert.Equal("|A", Stacks(rig, 1));
			rig.Submit(1);
			rig.Drain(1);

			UndoRefusal refusal = rig[1].Refusals.Single();
			Assert.Equal(UndoRefusalCause.Rejected, refusal.Cause);
			Assert.True(refusal.TakenBack && refusal.CanSkip);
			Assert.Equal(2, refusal.Peer);
			Assert.Equal("Undo of A refused: mapper 2 changed 1 of its things.", refusal.Sentence);
			Assert.Contains("Warning: " + refusal.Sentence, rig[1].Stand.UndoHost!.Status);
			Assert.Equal("A|", Stacks(rig, 1));
			Assert.True(undo.StateOf(undo.NextUndo).Blocked);
			Assert.Equal(new Vector2D(200, 100), (Vector2D)rig[1].Find<Thing>(aid).Position);
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void AThrowInsidePlaybackLeavesTheMapAndTheHistoryAsTheyWere()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			Thing a = rig[1].Map.Things.ElementAt(0), b = rig[1].Map.Things.ElementAt(1);
			long aid = rig[1].IdOf(a);
			Vector3D ahome = a.Position;
			Level(rig, 1, "A", map => a.Move(new Vector3D(40, 48, 0)));
			Level(rig, 1, "B", map => b.Move(new Vector3D(56, 48, 0)));
			rig.Settle();

			// The newer level has played when the older one fails
			undo.PlaybackProbe = level => { if(level.Description == "A") throw new InvalidOperationException("probe"); };
			UndoRefusal refusal = Refused(rig, 1, m => m.PerformUndo(2));
			Assert.Equal(UndoRefusalCause.Fault, refusal.Cause);
			Assert.True(refusal.TakenBack);
			Assert.Equal(new[] { "B", "A" }, refusal.Levels);
			Assert.Equal("Undo of 2 changes refused at A: it could not be played back.", refusal.Sentence);

			undo.PlaybackProbe = null;
			Act(rig, 1, m => m.PerformUndo(2));
			Assert.Single(rig[1].Refusals);
			Assert.Equal("|A,B", Stacks(rig, 1));
			Assert.Equal(ahome, rig[1].Find<Thing>(aid).Position);
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ALevelWhosePlaybackFailsCanBeSkippedAndItsChangesStay()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			Thing a = rig[1].Map.Things.ElementAt(0), b = rig[1].Map.Things.ElementAt(1);
			long aid = rig[1].IdOf(a), bid = rig[1].IdOf(b);
			Vector3D bhome = b.Position;
			Level(rig, 1, "B", map => b.Move(new Vector3D(56, 48, 0)));
			Level(rig, 1, "A", map => a.Move(new Vector3D(40, 48, 0)));
			rig.Settle();

			// Without the skip the level would sit on top of the stack for good
			undo.PlaybackProbe = level => { if(level.Description == "A") throw new InvalidOperationException("probe"); };
			UndoRefusal refusal = Refused(rig, 1, m => m.PerformUndo());
			Assert.Equal(UndoRefusalCause.Fault, refusal.Cause);
			Assert.True(refusal.TakenBack && refusal.CanSkip);
			Assert.True(undo.StateOf(undo.NextUndo).CanSkip);
			Act(rig, 1, m => Assert.True(m.SkipLevel(m.NextUndo)));
			LevelNotice notice = rig[1].Notices.Single();
			Assert.True(notice.Skipped);
			Assert.Equal(new[] { Key(RecordType.Thing, aid) }, notice.Kept);
			Assert.Equal("B|", Stacks(rig, 1));

			// The older level shares nothing with it and undoes
			Act(rig, 1, m => m.PerformUndo());
			Assert.Single(rig[1].Refusals);
			Assert.Equal(bhome, rig[1].Find<Thing>(bid).Position);
			Assert.Equal(new Vector2D(40, 48), (Vector2D)rig[1].Find<Thing>(aid).Position);
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ALevelWithAnAcceptedAndARejectedDeltaLeavesAndWhatWasAcceptedBlocksAnOlderLevel()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			Thing u = rig[1].Map.Things.ElementAt(0), t = rig[1].Map.Things.ElementAt(1);
			Sector s = rig[1].Map.Sectors.First();
			long sid = rig[1].IdOf(s), tid = rig[1].IdOf(t), uid = rig[1].IdOf(u);
			Vector3D uhome = u.Position;
			int floor = s.FloorHeight;
			Level(rig, 1, "Old", map => u.Move(new Vector3D(40, 48, 0)));
			Level(rig, 1, "Older T", map => t.Move(new Vector3D(56, 48, 0)));
			Level(rig, 1, "P", map => t.Move(new Vector3D(56, 64, 0)));
			rig.Settle();

			// The same level goes on with an edit the authority refuses: another mapper changed the sector first
			Level(rig, 2, "Raise ceiling", map => rig[2].Find<Sector>(sid).CeilHeight += 8);
			rig.Flush(2);
			rig.Submit(2);
			rig.Edit(1, map => s.FloorHeight += 8);
			Assert.NotNull(rig.Flush(1));
			rig.Submit(1);
			rig.Drain(1);

			LevelNotice notice = rig[1].Notices.Single();
			Assert.True(notice.Void);
			Assert.Equal(new[] { "P" }, notice.Levels);
			Assert.Equal(new[] { Key(RecordType.Thing, tid) }, notice.Kept);
			Assert.Equal("Older T,Old|", Stacks(rig, 1));
			Assert.Equal(floor, rig[1].Find<Sector>(sid).FloorHeight);
			Assert.Equal(new Vector2D(56, 64), (Vector2D)rig[1].Find<Thing>(tid).Position);

			UndoRefusal refusal = Refused(rig, 1, m => m.PerformUndo());
			Assert.Equal(UndoRefusalCause.Kept, refusal.Cause);
			Assert.Equal(new[] { Key(RecordType.Thing, tid) }, refusal.Elements);
			Assert.Equal("Undo of Older T refused: the changes kept from P changed 1 of its things.", refusal.Sentence);
			Act(rig, 1, m => Assert.True(m.SkipLevel(m.NextUndo)));
			Act(rig, 1, m => m.PerformUndo());
			Assert.Single(rig[1].Refusals);
			Assert.Equal(uhome, rig[1].Find<Thing>(uid).Position);
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ARemoteChangeDuringAnOpenLevelBlocksItEndsItsGroupAndASkipKeepsItsChanges()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			Thing u = rig[1].Map.Things.ElementAt(0), t = rig[1].Map.Things.ElementAt(1), w = rig[1].Map.Things.ElementAt(2);
			Sector s = rig[1].Map.Sectors.First();
			long sid = rig[1].IdOf(s), tid = rig[1].IdOf(t), uid = rig[1].IdOf(u);
			Vector3D uhome = u.Position;

			Level(rig, 1, "U", map => u.Move(new Vector3D(40, 48, 0)));
			Level(rig, 1, "T", map => t.Move(new Vector3D(56, 48, 0)));
			rig.Edit(1, map =>
			{
				Assert.NotEqual(-1, undo.CreateUndo("G", this, 7, 1));
				s.FloorHeight += 8;
				t.Move(new Vector3D(56, 64, 0));
			});
			rig.Settle();
			UndoSnapshot g = undo.NextUndo;
			Assert.False(undo.StateOf(g).Blocked);

			Level(rig, 2, "Raise ceiling", map => rig[2].Find<Sector>(sid).CeilHeight += 8);
			rig.Settle();
			UndoLevelState state = undo.StateOf(g);
			Assert.True(state.Blocked && state.CanSkip);
			Assert.Equal(UndoRefusalCause.Blocked, state.Cause);
			Assert.Equal(2, state.Peer);
			Assert.Equal(new[] { Key(RecordType.Sector, sid) }, state.Elements);

			// The same group would have continued G; blocked, it starts a level of its own, which undoes
			rig.Edit(1, map =>
			{
				Assert.NotEqual(-1, undo.CreateUndo("G", this, 7, 1));
				w.Move(new Vector3D(200, 48, 0));
			});
			rig.Settle();
			Assert.Equal("G,G,T,U|", Stacks(rig, 1));
			Act(rig, 1, m => m.PerformUndo());
			Assert.Empty(rig[1].Refusals);
			Assert.Equal("G,T,U|G", Stacks(rig, 1));
			rig.Settle();

			UndoRefusal refusal = Refused(rig, 1, m => m.PerformUndo());
			Assert.Equal(UndoRefusalCause.Blocked, refusal.Cause);
			Assert.Equal(BlockRule.Changed, refusal.Rule);
			Assert.Equal(2, refusal.Peer);
			Assert.Equal(new[] { Key(RecordType.Sector, sid) }, refusal.Elements);
			Assert.True(refusal.CanSkip);
			Assert.Equal("Undo of G refused: mapper 2 changed 1 of its sectors.", refusal.Sentence);

			// Skipped, G's changes stay; the older level that moved the same thing can no longer be undone, an unrelated one can
			UndoSnapshot told = undo.GetUndoList()[1];
			Act(rig, 1, m => Assert.True(m.SkipLevel(g)));
			LevelNotice notice = rig[1].Notices.Single();
			Assert.True(notice.Skipped);
			Assert.Equal(new[] { "G" }, notice.Levels);
			Assert.Contains(Key(RecordType.Sector, sid), notice.Kept);
			Assert.Contains(Key(RecordType.Thing, tid), notice.Kept);
			Assert.Equal("T,U|G", Stacks(rig, 1));
			Assert.Equal(UndoRefusalCause.Kept, undo.StateOf(told).Cause);

			refusal = Refused(rig, 1, m => m.PerformUndo());
			Assert.Equal(UndoRefusalCause.Kept, refusal.Cause);
			Assert.Equal(new[] { Key(RecordType.Thing, tid) }, refusal.Elements);
			Assert.Equal("Undo of T refused: the changes kept from G changed 1 of its things.", refusal.Sentence);

			Act(rig, 1, m => Assert.True(m.SkipLevel(told)));
			Assert.False(undo.StateOf(undo.NextUndo).Blocked);
			Act(rig, 1, m => m.PerformUndo());
			Assert.Equal(2, rig[1].Refusals.Count);
			Assert.Equal(uhome, rig[1].Find<Thing>(uid).Position);
			Assert.Equal(new Vector2D(56, 64), (Vector2D)rig[1].Find<Thing>(tid).Position);
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ALineStoodOnAVertexBeingUndoneBlocksTheUndoNamingTheLine()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			Level(rig, 1, "Draw", map => Assert.True(Tools.DrawLines(CollabToolSpikeTests.Points(512, 512, 576, 512, 576, 576, 512, 576, 512, 512))));
			rig.Settle();
			UndoSnapshot draw = Undo(rig, 1).NextUndo;
			long corner = rig[1].IdOf(CollabToolSpikeTests.At(rig[1].Map, 576, 576));
			Assert.True(draw.Session.Removes.Contains(Key(RecordType.Vertex, corner)));

			Linedef stood = null!;
			Level(rig, 2, "Stand a line", map => stood = map.CreateLinedef(rig[2].Find<Vertex>(corner), map.CreateVertex(new Vector2D(704, 704))));
			rig.Settle();
			long line = rig[2].IdOf(stood);

			UndoRefusal refusal = Refused(rig, 1, m => m.PerformUndo());
			Assert.Equal(UndoRefusalCause.Blocked, refusal.Cause);
			Assert.Equal(BlockRule.Attached, refusal.Rule);
			Assert.Equal(2, refusal.Peer);
			Assert.Equal(new[] { Key(RecordType.Linedef, line) }, refusal.Elements);
			Assert.Equal("Undo of Draw refused: mapper 2 attached 1 line to it.", refusal.Sentence);
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ALineAnotherMapperStoodOnAVertexBlocksTheUndoEvenAfterTheOpenLevelMovedItAway()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			long corner = 0;
			Level(rig, 1, "Vertex", map => corner = rig[1].IdOf(map.CreateVertex(new Vector2D(704, 704))));
			rig.Settle();
			UndoSnapshot level = undo.NextUndo;

			Linedef stood = null!;
			Level(rig, 2, "Stand a line", map => stood = map.CreateLinedef(rig[2].Find<Vertex>(corner), map.CreateVertex(new Vector2D(768, 768))));
			rig.Settle();
			long line = rig[2].IdOf(stood);
			Assert.True(undo.StateOf(level).Blocked);

			// No new level: the open one records the line leaving the vertex, which goes with its last line. Its playback
			// would put the line back before it takes the vertex away. The check before playback passes that; the block refuses.
			long length = StreamLength(rig, 1);
			rig.Edit(1, map => rig[1].Find<Linedef>(line).SetStartVertex(map.CreateVertex(new Vector2D(640, 768))));
			Assert.True(StreamLength(rig, 1) > length);
			rig.Settle();
			Assert.Null(rig[1].Find<Vertex>(corner));
			Assert.NotNull(rig[2].Find<Linedef>(line));

			UndoRefusal refusal = Refused(rig, 1, m => m.PerformUndo());
			Assert.Equal(UndoRefusalCause.Blocked, refusal.Cause);
			Assert.Equal(BlockRule.Attached, refusal.Rule);
			Assert.Equal(2, refusal.Peer);
			Assert.Equal(new[] { Key(RecordType.Linedef, line) }, refusal.Elements);
			Assert.False(refusal.TakenBack);
			Assert.Equal("Undo of Vertex refused: mapper 2 attached 1 line to it.", refusal.Sentence);
			rig.Settle();
			rig.AssertConverged();
		}

		// Two vertices' worth of loose geometry beside the grid: a sided line, a bare line that keeps its end vertex, a second sided line that keeps the sector
		internal static void Loose(SimStandIn stand)
		{
			SimMaps.Grid(stand, 2, 1, 3);
			MapSet map = stand.Map;
			map.BeginAddRemove();
			Vertex a = map.CreateVertex(new Vector2D(600, 600)), b = map.CreateVertex(new Vector2D(700, 600));
			Vertex c = map.CreateVertex(new Vector2D(700, 700)), d = map.CreateVertex(new Vector2D(600, 700));
			Sector sector = map.CreateSector();
			sector.Update(0, 128, "FLOOR4_8", "CEIL3_5", 0, new Dictionary<string, bool>(StringComparer.Ordinal), new List<int> { 0 }, 160,
				double.NaN, new Vector3D(), double.NaN, new Vector3D());
			map.CreateSidedef(map.CreateLinedef(a, b), true, sector).SetTextureMid("STARTAN3");
			map.CreateLinedef(b, c);
			map.CreateSidedef(map.CreateLinedef(c, d), true, sector).SetTextureMid("STARTAN3");
			map.EndAddRemove();
			stand.Refresh();
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void ADeletedLineThatLosesAVertexOrASectorRemotelyCannotComeBack(bool vertex)
		{
			SyncRig rig = new SyncRig(2, build: Loose, undo: true);
			Assert.True(rig.Start.Ok);
			Linedef doomed = CollabToolSpikeTests.Between(rig[1].Map, 600, 600, 700, 600);
			long lineid = rig[1].IdOf(doomed), sideid = rig[1].IdOf(doomed.Front), sectorid = rig[1].IdOf(doomed.Front.Sector);
			long aid = rig[1].IdOf(doomed.Start), bid = rig[1].IdOf(doomed.End);
			Level(rig, 1, "Delete line", map => doomed.Dispose());
			rig.Settle();

			// The level brings back the line, its side and the vertex that went with it, onto the other vertex and the sector
			UndoLevelInfo info = Undo(rig, 1).NextUndo.Session;
			Assert.Equal(new[] { Key(RecordType.Vertex, aid), Key(RecordType.Linedef, lineid), Key(RecordType.Sidedef, sideid) }, info.Creates.ToArray());
			Assert.Equal(info.Creates.ToArray(), info.Changed.ToArray());
			Assert.True(info.Needed.Contains(Key(RecordType.Vertex, bid)) && info.Needed.Contains(Key(RecordType.Sector, sectorid)));
			Assert.Equal(0, info.Removes.Count);

			// Deleting the bare line takes its lone vertex with it; deleting the other sided line takes the sector
			Level(rig, 2, "Delete more", map =>
			{
				if(vertex) CollabToolSpikeTests.Between(map, 700, 600, 700, 700).Dispose();
				else CollabToolSpikeTests.Between(map, 700, 700, 600, 700).Dispose();
			});
			rig.Settle();
			Assert.Null(vertex ? (MapElement)rig[1].Find<Vertex>(bid) : rig[1].Find<Sector>(sectorid));

			UndoRefusal refusal = Refused(rig, 1, m => m.PerformUndo());
			Assert.Equal(UndoRefusalCause.Blocked, refusal.Cause);
			Assert.Equal(BlockRule.NeededRemoved, refusal.Rule);
			Assert.Equal(2, refusal.Peer);
			Assert.Equal(new[] { vertex ? Key(RecordType.Vertex, bid) : Key(RecordType.Sector, sectorid) }, refusal.Elements);
			Assert.Equal("Undo of Delete line refused: mapper 2 removed 1 " + (vertex ? "vertex" : "sector") + " it needs.", refusal.Sentence);
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void AMultiLevelUndoWithABlockedLevelInTheMiddlePlaysNothingAndTheLevelCanBeSkippedFromThere()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			Thing a = rig[1].Map.Things.ElementAt(0), b = rig[1].Map.Things.ElementAt(1), c = rig[1].Map.Things.ElementAt(2);
			long aid = rig[1].IdOf(a), bid = rig[1].IdOf(b), cid = rig[1].IdOf(c);
			Vector3D ahome = a.Position, chome = c.Position;
			Level(rig, 1, "A", map => a.Move(new Vector3D(40, 48, 0)));
			Level(rig, 1, "B", map => b.Move(new Vector3D(56, 48, 0)));
			Level(rig, 1, "C", map => c.Move(new Vector3D(72, 48, 0)));
			rig.Settle();
			Level(rig, 2, "Move B's thing", map => rig[2].Find<Thing>(bid).Move(new Vector3D(200, 100, 0)));
			rig.Settle();

			UndoRefusal refusal = Refused(rig, 1, m => m.PerformUndo(3));
			Assert.Equal(new[] { "C", "B", "A" }, refusal.Levels);
			Assert.Equal("B", refusal.Level.Description);
			Assert.Equal("Undo of 3 changes refused at B: mapper 2 changed 1 of its things.", refusal.Sentence);

			// A level that can be played cannot be skipped; the blocked one leaves from under the newest
			Act(rig, 1, m => Assert.False(m.SkipLevel(m.NextUndo)));
			Act(rig, 1, m => Assert.True(m.SkipLevel(m.GetUndoList()[1])));
			Assert.Equal("C,A|", Stacks(rig, 1));
			Act(rig, 1, m => m.PerformUndo(2));
			Assert.Single(rig[1].Refusals);
			Assert.Equal("|A,C", Stacks(rig, 1));
			Assert.Equal(ahome, rig[1].Find<Thing>(aid).Position);
			Assert.Equal(chome, rig[1].Find<Thing>(cid).Position);
			Assert.Equal(new Vector2D(200, 100), (Vector2D)rig[1].Find<Thing>(bid).Position);
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ARedoAndAWithdrawAreRefusedLikeAnUndoAndTheLevelInFlightCanBeSkipped()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			UndoManager undo = Undo(rig, 1);
			Thing a = rig[1].Map.Things.First();
			long aid = rig[1].IdOf(a);
			Level(rig, 1, "A", map => a.Move(new Vector3D(40, 48, 0)));
			rig.Settle();
			Act(rig, 1, m => m.PerformUndo());
			rig.Settle();
			Level(rig, 2, "Move A's thing", map => rig[2].Find<Thing>(aid).Move(new Vector3D(200, 100, 0)));
			rig.Settle();

			UndoRefusal refusal = Refused(rig, 1, m => m.PerformRedo());
			Assert.True(refusal.Redo);
			Assert.Equal("Redo of A refused: mapper 2 changed 1 of its things.", refusal.Sentence);
			Act(rig, 1, m => Assert.True(m.SkipLevel(m.NextRedo)));
			Assert.Equal("|", Stacks(rig, 1));

			// A withdraw is an undo: refused, its level stays and no redo level is discarded
			Level(rig, 1, "W", map => rig[1].Find<Thing>(aid).Move(new Vector3D(64, 64, 0)));
			rig.Settle();
			Level(rig, 2, "Move it again", map => rig[2].Find<Thing>(aid).Move(new Vector3D(210, 100, 0)));
			rig.Settle();
			int withdrawn = rig[1].Stand.UndoHost!.Withdrawn;
			refusal = Refused(rig, 1, m => m.WithdrawUndo());
			Assert.False(refusal.Redo);
			Assert.Equal("W|", Stacks(rig, 1));
			Assert.Equal(withdrawn, rig[1].Stand.UndoHost!.Withdrawn);
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void AWriteTheAuditFindsBelongsToNoLevel()
		{
			SyncRig rig = new SyncRig(2, undo: true);
			Thing moved = rig[1].Map.Things.ElementAt(0), other = rig[1].Map.Things.ElementAt(1);
			long otherid = rig[1].IdOf(other);
			Level(rig, 1, "Move", map => moved.Move(new Vector3D(40, 48, 0)));
			rig.Settle();
			UndoSnapshot level = Undo(rig, 1).NextUndo;

			// No tap hears an argument written in place; the audit finds it while the level is still open
			rig.Edit(1, map => other.Args[0] = 7);
			using(rig[1].Stand.Enter()) Assert.True(rig[1].Session.AuditAll() > 0);
			rig.Settle();
			Assert.Equal(7, rig[2].Find<Thing>(otherid).Args[0]);
			Assert.False(level.Session.Wire.Contains(Key(RecordType.Thing, otherid)));

			// So another mapper's change to that thing does not stand in the level's way
			Level(rig, 2, "Change it", map => rig[2].Find<Thing>(otherid).Move(new Vector3D(200, 100, 0)));
			rig.Settle();
			Assert.False(Undo(rig, 1).StateOf(level).Blocked);
			Act(rig, 1, m => m.PerformUndo());
			Assert.Empty(rig[1].Refusals);
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ALevelWhoseElementIsGoneWithNoBlockIsRefusedAsMissingAndCanBeSkipped()
		{
			SyncRig rig = new SyncRig(1, undo: true);
			UndoManager undo = Undo(rig, 1);
			Thing a = rig[1].Map.Things.First();
			long aid = rig[1].IdOf(a);
			Level(rig, 1, "A", map => a.Move(new Vector3D(40, 48, 0)));
			rig.Settle();
			Act(rig, 1, m => m.PerformUndo());
			rig.Settle();

			// The undo closed the level it recorded, so this delete is in no level
			rig.Edit(1, map => rig[1].Find<Thing>(aid).Dispose());
			rig.Settle();
			UndoRefusal refusal = Refused(rig, 1, m => m.PerformRedo());
			Assert.Equal(UndoRefusalCause.Missing, refusal.Cause);
			Assert.Equal(new[] { Key(RecordType.Thing, aid) }, refusal.Elements);
			Assert.True(refusal.CanSkip);
			Assert.Equal("Redo of A refused: the map no longer fits 1 of its things.", refusal.Sentence);
			Assert.Equal("|A", Stacks(rig, 1));
			Act(rig, 1, m => Assert.True(m.SkipLevel(m.NextRedo)));
			Assert.Equal("|", Stacks(rig, 1));
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ALineNoLevelHoldsOnAVertexTheLevelMadeRefusesItsUndoBeforeAnythingPlays()
		{
			SyncRig rig = new SyncRig(1, undo: true);
			Thing a = rig[1].Map.Things.First();
			Level(rig, 1, "Draw", map => Assert.True(Tools.DrawLines(CollabToolSpikeTests.Points(512, 512, 576, 512, 576, 576, 512, 576, 512, 512))));
			Level(rig, 1, "Move", map => a.Move(new Vector3D(40, 48, 0)));
			rig.Settle();
			long corner = rig[1].IdOf(CollabToolSpikeTests.At(rig[1].Map, 576, 576));
			Act(rig, 1, m => m.PerformUndo());
			rig.Settle();

			// The undo closed the level it recorded, so this line is in no level
			rig.Edit(1, map => map.CreateLinedef(rig[1].Find<Vertex>(corner), map.CreateVertex(new Vector2D(704, 704))));
			rig.Settle();
			UndoRefusal refusal = Refused(rig, 1, m => m.PerformUndo());
			Assert.Equal(UndoRefusalCause.Standing, refusal.Cause);
			Assert.Equal(new[] { Key(RecordType.Vertex, corner) }, refusal.Elements);
			Assert.False(refusal.TakenBack);
			Assert.True(refusal.CanSkip);
			Assert.Equal("Undo of Draw refused: lines or sides that are not part of it are on 1 of its vertices.", refusal.Sentence);
			Act(rig, 1, m => Assert.True(m.SkipLevel(m.NextUndo)));
			Assert.Empty(Undo(rig, 1).GetUndoList());
			rig.Settle();
			rig.AssertConverged();
		}

		// With the start moved first, the level sets both ends back, but the start only after the new vertex has gone
		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void ALineTurnedRoundOutsideAnyLevelRefusesTheUndoThatPointsItsOtherEndAway(bool startmovedfirst)
		{
			SyncRig rig = new SyncRig(1, undo: true);
			Thing a = rig[1].Map.Things.First();
			long line = rig[1].IdOf(rig[1].Map.Linedefs.First());
			long middle = 0;
			Level(rig, 1, "Split", map =>
			{
				Linedef l = rig[1].Find<Linedef>(line);
				if(startmovedfirst) l.SetStartVertex(map.CreateVertex(new Vector2D(704, 704)));
				Vertex v = map.CreateVertex(l.GetCenterPoint());
				Assert.NotNull(l.Split(v));
				middle = rig[1].IdOf(v);
			});
			Level(rig, 1, "Move", map => a.Move(new Vector3D(40, 48, 0)));
			rig.Settle();
			Act(rig, 1, m => m.PerformUndo());
			rig.Settle();

			// In no level: the split line now starts on the new vertex, and the level only knows to take its end off it
			rig.Edit(1, map => rig[1].Find<Linedef>(line).FlipVertices());
			rig.Settle();
			UndoRefusal refusal = Refused(rig, 1, m => m.PerformUndo());
			Assert.Equal(UndoRefusalCause.Standing, refusal.Cause);
			Assert.Equal(new[] { Key(RecordType.Vertex, middle) }, refusal.Elements);
			Assert.False(refusal.TakenBack);
			Assert.True(refusal.CanSkip);
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ALineAnEarlierLevelOfTheActionBringsBackOntoAVertexRefusesTheWholeUndo()
		{
			SyncRig rig = new SyncRig(1, undo: true);
			Thing a = rig[1].Map.Things.First();
			long corner = 0, line = 0;
			Level(rig, 1, "Vertex", map => corner = rig[1].IdOf(map.CreateVertex(new Vector2D(704, 704))));
			Level(rig, 1, "Move", map => a.Move(new Vector3D(40, 48, 0)));
			rig.Settle();
			Act(rig, 1, m => m.PerformUndo());
			rig.Settle();

			// The line is made in no level and removed in one, so only the removal can be undone
			rig.Edit(1, map => line = rig[1].IdOf(map.CreateLinedef(rig[1].Find<Vertex>(corner), map.CreateVertex(new Vector2D(768, 768)))));
			rig.Settle();
			Level(rig, 1, "Delete", map => rig[1].Find<Linedef>(line).Dispose());
			rig.Settle();
			UndoRefusal refusal = Refused(rig, 1, m => m.PerformUndo(2));
			Assert.Equal(UndoRefusalCause.Standing, refusal.Cause);
			Assert.Equal(new[] { Key(RecordType.Vertex, corner) }, refusal.Elements);
			Assert.False(refusal.TakenBack);
			Assert.Equal("Vertex", refusal.Level.Description);
			rig.Settle();
			rig.AssertConverged();
		}

		// The sector twin: its last side leaving takes the sector along, so the later level brings both back
		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void ASideAnEarlierLevelOfTheActionBringsBackOntoASectorRefusesTheWholeUndo(bool repointed)
		{
			SyncRig rig = new SyncRig(1, undo: true);
			Thing a = rig[1].Map.Things.First();
			long other = rig[1].IdOf(rig[1].Map.Sectors.First());
			long sector = 0, side = 0;
			Level(rig, 1, "Sector", map =>
			{
				Sector s = map.CreateSector();
				s.Update(0, 128, "FLOOR4_8", "CEIL3_5", 0, new Dictionary<string, bool>(StringComparer.Ordinal), new List<int> { 0 }, 160,
					double.NaN, new Vector3D(), double.NaN, new Vector3D());
				sector = rig[1].IdOf(s);
			});
			Level(rig, 1, "Move", map => a.Move(new Vector3D(40, 48, 0)));
			rig.Settle();
			Act(rig, 1, m => m.PerformUndo());
			rig.Settle();

			// The side is made in no level; a later level deletes it or turns it to another sector, so only that can be undone
			rig.Edit(1, map =>
			{
				Linedef l = map.CreateLinedef(map.CreateVertex(new Vector2D(704, 704)), map.CreateVertex(new Vector2D(768, 768)));
				Sidedef sd = map.CreateSidedef(l, true, rig[1].Find<Sector>(sector));
				sd.SetTextureMid("STARTAN3");
				side = rig[1].IdOf(sd);
			});
			rig.Settle();
			Level(rig, 1, "Leave", map =>
			{
				if(repointed) rig[1].Find<Sidedef>(side).SetSector(rig[1].Find<Sector>(other));
				else rig[1].Find<Sidedef>(side).Dispose();
			});
			rig.Settle();
			Assert.Null(rig[1].Find<Sector>(sector));

			UndoRefusal refusal = Refused(rig, 1, m => m.PerformUndo(2));
			Assert.Equal(UndoRefusalCause.Standing, refusal.Cause);
			Assert.Equal(new[] { Key(RecordType.Sector, sector) }, refusal.Elements);
			Assert.False(refusal.TakenBack);
			Assert.Equal("Sector", refusal.Level.Description);
			rig.Settle();
			rig.AssertConverged();
		}
	}
}
