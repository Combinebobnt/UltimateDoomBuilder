using CodeImp.DoomBuilder.Collab;

namespace Builder.Tests
{
	// Hand-built records and a small start table: three vertices, one sector, one line with a front side, one thing
	internal static class TableKit
	{
		public static long Id(int n) { return ElementId.Make(0, n); }
		public static long Id(int peer, int n) { return ElementId.Make(peer, n); }

		public static readonly long V1 = Id(1), V2 = Id(2), V3 = Id(3), S1 = Id(1), L1 = Id(1), D1 = Id(1), T1 = Id(1);

		public static byte[] Vertex(long id, double x, double y)
		{
			return new ElementRecord { Type = RecordType.Vertex, Id = id, State = new VertexState { X = x, Y = y, ZFloor = double.NaN, ZCeiling = double.NaN } }.Encode();
		}

		public static byte[] Line(long id, long start, long end, long front, long back, int action = 0)
		{
			return new ElementRecord { Type = RecordType.Linedef, Id = id, Start = start, End = end, Front = front, Back = back, State = new LinedefState { Action = action } }.Encode();
		}

		public static byte[] Side(long id, long sector, int offsetx = 0)
		{
			return new ElementRecord { Type = RecordType.Sidedef, Id = id, Sector = sector, State = new SidedefState { OffsetX = offsetx } }.Encode();
		}

		public static byte[] Sector(long id, int floor)
		{
			return new ElementRecord { Type = RecordType.Sector, Id = id, State = new SectorState { FloorHeight = floor, CeilHeight = 128 } }.Encode();
		}

		public static byte[] Thing(long id, int type)
		{
			return new ElementRecord { Type = RecordType.Thing, Id = id, State = new ThingState { ThingType = type } }.Encode();
		}

		public static List<TableEntry> Start()
		{
			List<TableEntry> start = new List<TableEntry>();
			start.Add(TableEntry.FromRecord(Vertex(V1, 0, 0), OrderKey.SessionStart(0), 0, 0));
			start.Add(TableEntry.FromRecord(Vertex(V2, 64, 0), OrderKey.SessionStart(1), 0, 0));
			start.Add(TableEntry.FromRecord(Vertex(V3, 64, 64), OrderKey.SessionStart(2), 0, 0));
			start.Add(TableEntry.FromRecord(Sector(S1, 0), OrderKey.SessionStart(0), 0, 0));
			start.Add(TableEntry.FromRecord(Line(L1, V1, V2, D1, 0), OrderKey.SessionStart(0), 0, 0));
			start.Add(TableEntry.FromRecord(Side(D1, S1), OrderKey.SessionStart(0), 0, 0));
			start.Add(TableEntry.FromRecord(Thing(T1, 3001), OrderKey.SessionStart(0), 0, 0));
			return start;
		}

		public static ImageTable Table(ImageLimits? limits = null, bool removals = false)
		{
			ImageTable t = new ImageTable(limits, removals);
			foreach(TableEntry e in Start()) t.AddStart(e);
			return t;
		}

		public static Hash128 HashOf(ImageTable t, RecordType type, long id) { return t.Get(type, id).Hash; }

		public static Delta Delta(int peer, long number, params Change[] changes)
		{
			Delta d = new Delta(peer, number);
			d.Changes.AddRange(changes);
			return d;
		}

		public static Change Modify(ImageTable t, byte[] record)
		{
			TableEntry e = TableEntry.FromRecord(record, new OrderKey(), 0, 0);
			return Change.Modify(e.Type, e.Id, HashOf(t, e.Type, e.Id), record);
		}

		public static Change Create(byte[] record)
		{
			TableEntry e = TableEntry.FromRecord(record, new OrderKey(), 0, 0);
			return Change.Create(e.Type, e.Id, record);
		}

		public static Change Remove(ImageTable t, RecordType type, long id) { return Change.Remove(type, id, HashOf(t, type, id)); }

		// Every entry's ID and hash, to compare two table states
		public static string Dump(ImageTable t)
		{
			List<string> lines = new List<string>();
			foreach(RecordType type in new[] { RecordType.Vertex, RecordType.Linedef, RecordType.Sidedef, RecordType.Sector, RecordType.Thing })
			{
				foreach(TableEntry e in t.Entries(type)) lines.Add(e.ElementKey + " " + e.Hash + " " + e.Key);
			}
			lines.Sort(StringComparer.Ordinal);
			lines.Add("lines of V1: " + string.Join(",", t.LinesOfVertex(V1).OrderBy(x => x)));
			lines.Add("owners of D1: " + string.Join(",", t.OwnersOfSide(D1).OrderBy(x => x)));
			lines.Add("sides of S1: " + string.Join(",", t.SidesOfSector(S1).OrderBy(x => x)));
			return string.Join("\n", lines);
		}
	}

	public class CollabTableTests
	{
		private static readonly long V1 = TableKit.V1, V2 = TableKit.V2, V3 = TableKit.V3, S1 = TableKit.S1, L1 = TableKit.L1, D1 = TableKit.D1, T1 = TableKit.T1;

		private static Clash[] Refused(ImageTable t, Delta d, long seq = 1)
		{
			string before = TableKit.Dump(t);
			Clash[] clashes;
			Assert.False(t.TryApply(d, seq, out clashes, null));
			Assert.NotNull(clashes);
			Assert.True(clashes.Length > 0, "a refusal names at least one clash");
			Assert.Equal(before, TableKit.Dump(t));
			return clashes;
		}

		private static void Accepted(ImageTable t, Delta d, long seq = 1, List<TableUndo>? undo = null)
		{
			Clash[] clashes;
			bool ok = t.TryApply(d, seq, out clashes, undo);
			Assert.True(ok, clashes == null ? "" : string.Join("; ", clashes.Select(c => c.ToString())));
		}

		[Fact]
		public void StartTablePassesTheWholeTableCheck()
		{
			ImageTable t = TableKit.Table();
			Assert.Empty(t.CheckAll());
			long line; bool front;
			Assert.True(t.TryGetOwner(D1, out line, out front));
			Assert.Equal(L1, line);
			Assert.True(front);
			Assert.Equal(new[] { L1 }, t.LinesOfVertex(V2).ToArray());
			Assert.Equal(new[] { D1 }, t.SidesOfSector(S1).ToArray());
		}

		[Fact]
		public void AChangeReplacesTheEntryAndKeepsItsKey()
		{
			ImageTable t = TableKit.Table();
			OrderKey key = t.Get(RecordType.Vertex, V2).Key;
			Accepted(t, TableKit.Delta(4, 1, TableKit.Modify(t, TableKit.Vertex(V2, 72, 0))), 9);
			TableEntry e = t.Get(RecordType.Vertex, V2);
			Assert.Equal(key, e.Key);
			Assert.Equal(4, e.WriterPeer);
			Assert.Equal(9L, e.WriterSeq);
			Assert.Equal(Hash128.Of(TableKit.Vertex(V2, 72, 0)), e.Hash);
		}

		[Fact]
		public void CreatesTakeTheSequenceAndTheirPlaceAsKey()
		{
			ImageTable t = TableKit.Table();
			long v = TableKit.Id(2, 1), th = TableKit.Id(2, 1);
			Accepted(t, TableKit.Delta(2, 1, TableKit.Create(TableKit.Vertex(v, 8, 8)), TableKit.Create(TableKit.Thing(th, 1))), 5);
			Assert.Equal(new OrderKey(5, 0), t.Get(RecordType.Vertex, v).Key);
			Assert.Equal(new OrderKey(5, 1), t.Get(RecordType.Thing, th).Key);
		}

		[Fact]
		public void AStalePreviousHashIsRefusedNamingTheWriter()
		{
			ImageTable t = TableKit.Table();
			Change stale = TableKit.Modify(t, TableKit.Vertex(V2, 80, 0));
			Accepted(t, TableKit.Delta(2, 1, TableKit.Modify(t, TableKit.Vertex(V2, 72, 0))), 1);
			Clash c = Refused(t, TableKit.Delta(3, 1, stale), 2).Single();
			Assert.Equal(ClashRule.PreviousHash, c.Rule);
			Assert.Equal(V2, c.Id);
			Assert.Equal(2, c.WriterPeer);
			Assert.Equal(1L, c.WriterSeq);
		}

		[Fact]
		public void AnUndosDeltaIsRefusedWhenAnotherMapperWroteTheSameBytesLast()
		{
			ImageTable t = TableKit.Table();
			Accepted(t, TableKit.Delta(2, 1, TableKit.Modify(t, TableKit.Thing(T1, 5))), 1);

			// What mapper 2's undo sends: back to the start, from the bytes mapper 2 wrote
			Delta undo = TableKit.Delta(2, 2, TableKit.Modify(t, TableKit.Thing(T1, 3001)));
			undo.OwnOnly = true;
			Accepted(t, TableKit.Delta(3, 1, TableKit.Modify(t, TableKit.Thing(T1, 7))), 2);
			Accepted(t, TableKit.Delta(3, 2, TableKit.Modify(t, TableKit.Thing(T1, 5))), 3);

			Clash c = Refused(t, undo, 4).Single();
			Assert.Equal(ClashRule.LastWriter, c.Rule);
			Assert.Equal(T1, c.Id);
			Assert.Equal(3, c.WriterPeer);
			Assert.Equal(3L, c.WriterSeq);

			// The hashes fit: as an ordinary edit the same delta is accepted, and then its sender's own undo is too
			undo.OwnOnly = false;
			Accepted(t, undo, 4);
			Delta own = TableKit.Delta(2, 3, TableKit.Modify(t, TableKit.Thing(T1, 5)));
			own.OwnOnly = true;
			Accepted(t, own, 5);
		}

		[Fact]
		public void AnUndoThatBringsBackWhatAnotherMapperRemovedIsRefusedWhereRemovalsAreTracked()
		{
			ImageTable t = TableKit.Table(null, true), untracked = TableKit.Table();
			Accepted(t, TableKit.Delta(2, 1, TableKit.Remove(t, RecordType.Thing, T1)), 1);
			Accepted(untracked, TableKit.Delta(2, 1, TableKit.Remove(untracked, RecordType.Thing, T1)), 1);

			Delta revive = TableKit.Delta(3, 1, TableKit.Create(TableKit.Thing(T1, 3001)));
			revive.OwnOnly = true;
			Clash c = Refused(t, revive, 2).Single();
			Assert.Equal(ClashRule.LastWriter, c.Rule);
			Assert.Equal(T1, c.Id);
			Assert.Equal(2, c.WriterPeer);

			// A mapper's own table does not know who removed it; the remover's own undo brings it back
			Accepted(untracked, revive, 2);
			Delta own = TableKit.Delta(2, 2, TableKit.Create(TableKit.Thing(T1, 3001)));
			own.OwnOnly = true;
			Accepted(t, own, 2);
		}

		[Fact]
		public void AStaleRemoveIsRefused()
		{
			ImageTable t = TableKit.Table();
			Change stale = TableKit.Remove(t, RecordType.Thing, T1);
			Accepted(t, TableKit.Delta(2, 1, TableKit.Modify(t, TableKit.Thing(T1, 9))), 1);
			Assert.Equal(ClashRule.PreviousHash, Refused(t, TableKit.Delta(3, 1, stale), 2).Single().Rule);
		}

		[Fact]
		public void AReadSetMissIsRefused()
		{
			ImageTable t = TableKit.Table();
			Delta d = TableKit.Delta(3, 1, TableKit.Modify(t, TableKit.Thing(T1, 9)));
			d.Reads.Add(new ReadEntry(RecordType.Vertex, V2, TableKit.HashOf(t, RecordType.Vertex, V2)));
			Accepted(t, TableKit.Delta(2, 1, TableKit.Modify(t, TableKit.Vertex(V2, 72, 0))), 1);
			Clash c = Refused(t, d, 2).Single();
			Assert.Equal(ClashRule.ReadSet, c.Rule);
			Assert.Equal(V2, c.Id);
			Assert.Equal(2, c.WriterPeer);

			// A read of an element that is gone
			Delta gone = TableKit.Delta(3, 2, TableKit.Modify(t, TableKit.Thing(T1, 9)));
			gone.Reads.Add(new ReadEntry(RecordType.Vertex, TableKit.Id(77), new Hash128()));
			Assert.Equal(ClashRule.ReadSet, Refused(t, gone, 2).Single().Rule);
		}

		[Fact]
		public void AReadSetHitIsAccepted()
		{
			ImageTable t = TableKit.Table();
			Delta d = TableKit.Delta(3, 1, TableKit.Modify(t, TableKit.Thing(T1, 9)));
			d.Reads.Add(new ReadEntry(RecordType.Vertex, V2, TableKit.HashOf(t, RecordType.Vertex, V2)));
			Accepted(t, d);
		}

		[Fact]
		public void ACreateOfALiveIdIsRefused()
		{
			ImageTable t = TableKit.Table();
			Assert.Equal(ClashRule.IdInUse, Refused(t, TableKit.Delta(2, 1, TableKit.Create(TableKit.Thing(T1, 5)))).Single().Rule);
		}

		[Fact]
		public void ADanglingReferenceIsRefused()
		{
			ImageTable t = TableKit.Table();
			long missing = TableKit.Id(2, 40);
			Clash c = Refused(t, TableKit.Delta(2, 1, TableKit.Create(TableKit.Line(TableKit.Id(2, 1), V2, missing, 0, 0)))).Single();
			Assert.Equal(ClashRule.DanglingReference, c.Rule);
			Assert.Equal(RecordType.Vertex, c.Type);
			Assert.Equal(missing, c.Id);

			// A sidedef naming a missing sector, on a line that owns it
			long side = TableKit.Id(2, 1);
			Delta d = TableKit.Delta(2, 2, TableKit.Create(TableKit.Side(side, TableKit.Id(2, 9))), TableKit.Modify(t, TableKit.Line(L1, V1, V2, D1, side)));
			Assert.Equal(ClashRule.DanglingReference, Refused(t, d).Single().Rule);
		}

		[Fact]
		public void RemovingAnElementSomethingStillNamesIsRefused()
		{
			ImageTable t = TableKit.Table();
			Clash vertex = Refused(t, TableKit.Delta(2, 1, TableKit.Remove(t, RecordType.Vertex, V1))).Single();
			Assert.Equal(ClashRule.StillNamed, vertex.Rule);
			Assert.Equal(L1, vertex.Id);
			Assert.Equal(ClashRule.StillNamed, Refused(t, TableKit.Delta(2, 2, TableKit.Remove(t, RecordType.Sector, S1))).Single().Rule);
			Assert.Equal(ClashRule.StillNamed, Refused(t, TableKit.Delta(2, 3, TableKit.Remove(t, RecordType.Sidedef, D1))).Single().Rule);

			// An unnamed vertex goes
			Accepted(t, TableKit.Delta(2, 4, TableKit.Remove(t, RecordType.Vertex, V3)));
			Assert.Null(t.Get(RecordType.Vertex, V3));
		}

		[Fact]
		public void ASidedefNeedsExactlyOneOwner()
		{
			ImageTable t = TableKit.Table();

			// Created with no linedef naming it
			Clash none = Refused(t, TableKit.Delta(2, 1, TableKit.Create(TableKit.Side(TableKit.Id(2, 1), S1)))).Single();
			Assert.Equal(ClashRule.Owner, none.Rule);

			// Its linedef removed from under it
			Clash orphan = Refused(t, TableKit.Delta(2, 2, TableKit.Remove(t, RecordType.Linedef, L1))).Single();
			Assert.Equal(ClashRule.Owner, orphan.Rule);
			Assert.Equal(D1, orphan.Id);

			// Dropped by its linedef without being removed
			Assert.Equal(ClashRule.Owner, Refused(t, TableKit.Delta(2, 3, TableKit.Modify(t, TableKit.Line(L1, V1, V2, 0, 0)))).Single().Rule);

			// Named by a second linedef
			Delta second = TableKit.Delta(2, 4, TableKit.Create(TableKit.Line(TableKit.Id(2, 1), V2, V3, D1, 0)));
			Assert.Equal(ClashRule.Owner, Refused(t, second).Single().Rule);

			// Handed from one linedef to another in one delta
			Delta handover = TableKit.Delta(2, 5, TableKit.Modify(t, TableKit.Line(L1, V1, V2, 0, 0)), TableKit.Create(TableKit.Line(TableKit.Id(2, 1), V2, V3, 0, D1)));
			Accepted(t, handover);
			long line; bool front;
			Assert.True(t.TryGetOwner(D1, out line, out front));
			Assert.Equal(TableKit.Id(2, 1), line);
			Assert.False(front);
		}

		[Fact]
		public void ALinedefAndItsSidesGoTogether()
		{
			ImageTable t = TableKit.Table();
			Accepted(t, TableKit.Delta(2, 1, TableKit.Remove(t, RecordType.Linedef, L1), TableKit.Remove(t, RecordType.Sidedef, D1)));
			Assert.Equal(0, t.Count(RecordType.Linedef));
			Assert.Empty(t.LinesOfVertex(V1));
			Assert.Empty(t.SidesOfSector(S1));
		}

		[Fact]
		public void OneSidedefOnBothSidesIsRefused()
		{
			ImageTable t = TableKit.Table();
			Clash[] clashes = Refused(t, TableKit.Delta(2, 1, TableKit.Modify(t, TableKit.Line(L1, V1, V2, D1, D1))));
			Assert.Contains(clashes, c => c.Rule == ClashRule.SameSide);
		}

		[Fact]
		public void ACountOverTheFormatLimitIsRefused()
		{
			ImageLimits limits = ImageLimits.Default;
			limits.CheckFormat = true;
			limits.MaxVertices = limits.MaxLinedefs = limits.MaxSidedefs = limits.MaxSectors = 100;
			limits.MaxThings = 2;
			ImageTable t = TableKit.Table(limits);
			Accepted(t, TableKit.Delta(2, 1, TableKit.Create(TableKit.Thing(TableKit.Id(2, 1), 5))));
			Clash c = Refused(t, TableKit.Delta(2, 2, TableKit.Create(TableKit.Thing(TableKit.Id(2, 2), 5))), 2).Single();
			Assert.Equal(ClashRule.Count, c.Rule);
			Assert.Equal(RecordType.Thing, c.Type);

			// A delta that removes one and creates one stays inside the limit
			Accepted(t, TableKit.Delta(2, 3, TableKit.Remove(t, RecordType.Thing, T1), TableKit.Create(TableKit.Thing(TableKit.Id(2, 2), 5))), 2);
		}

		[Fact]
		public void AMalformedDeltaIsRefused()
		{
			ImageTable t = TableKit.Table();
			Change once = TableKit.Modify(t, TableKit.Thing(T1, 9));
			Assert.Equal(ClashRule.Malformed, Refused(t, TableKit.Delta(2, 1, once, TableKit.Modify(t, TableKit.Thing(T1, 10)))).Single().Rule);

			// A record that names another element than its change
			Change wrongid = Change.Modify(RecordType.Thing, T1, TableKit.HashOf(t, RecordType.Thing, T1), TableKit.Thing(TableKit.Id(9), 9));
			Assert.Equal(ClashRule.Malformed, Refused(t, TableKit.Delta(2, 2, wrongid)).Single().Rule);
			Change wrongtype = Change.Modify(RecordType.Thing, T1, TableKit.HashOf(t, RecordType.Thing, T1), TableKit.Vertex(T1, 1, 1));
			Assert.Equal(ClashRule.Malformed, Refused(t, TableKit.Delta(2, 3, wrongtype)).Single().Rule);

			// A cut record, no record, and a remove that carries one
			byte[] cut = TableKit.Thing(T1, 9);
			Array.Resize(ref cut, cut.Length - 3);
			Assert.Equal(ClashRule.Malformed, Refused(t, TableKit.Delta(2, 4, Change.Modify(RecordType.Thing, T1, TableKit.HashOf(t, RecordType.Thing, T1), cut))).Single().Rule);
			Assert.Equal(ClashRule.Malformed, Refused(t, TableKit.Delta(2, 5, Change.Create(RecordType.Thing, TableKit.Id(2, 1), null))).Single().Rule);
			Change loaded = new Change(ChangeKind.Remove, RecordType.Thing, T1, TableKit.HashOf(t, RecordType.Thing, T1), TableKit.Thing(T1, 9));
			Assert.Equal(ClashRule.Malformed, Refused(t, TableKit.Delta(2, 6, loaded)).Single().Rule);
		}

		[Fact]
		public void TheUndoListTakesADeltaBackOut()
		{
			ImageTable t = TableKit.Table();
			string before = TableKit.Dump(t);
			List<TableUndo> undo = new List<TableUndo>();
			long v = TableKit.Id(2, 1), l = TableKit.Id(2, 1), d = TableKit.Id(2, 1);
			Accepted(t, TableKit.Delta(2, 1,
				TableKit.Create(TableKit.Vertex(v, 0, 64)),
				TableKit.Create(TableKit.Line(l, V1, v, d, 0)),
				TableKit.Create(TableKit.Side(d, S1)),
				TableKit.Modify(t, TableKit.Sector(S1, 16)),
				TableKit.Remove(t, RecordType.Thing, T1)), OrderKey.PendingSeq, undo);
			Assert.Equal(5, undo.Count);
			Assert.NotEqual(before, TableKit.Dump(t));
			Assert.Equal(2, t.LinesOfVertex(V1).Count);

			// A second delta on top, then both out again, newest first
			int mark = undo.Count;
			Accepted(t, TableKit.Delta(2, 2, TableKit.Modify(t, TableKit.Vertex(v, 0, 72))), OrderKey.PendingSeq, undo);
			t.Revert(undo, mark);
			Assert.Equal(Hash128.Of(TableKit.Vertex(v, 0, 64)), t.Get(RecordType.Vertex, v).Hash);
			t.Revert(undo, 0);
			Assert.Empty(undo);
			Assert.Equal(before, TableKit.Dump(t));
		}

		[Fact]
		public void ARefusalAfterTheDeltaWasAppliedLeavesTheTableAsItWas()
		{
			// The first change passes every rule; the second leaves an orphan sidedef
			ImageTable t = TableKit.Table();
			List<TableUndo> undo = new List<TableUndo>();
			string before = TableKit.Dump(t);
			Clash[] clashes;
			Delta d = TableKit.Delta(2, 1, TableKit.Modify(t, TableKit.Sector(S1, 16)), TableKit.Remove(t, RecordType.Linedef, L1));
			Assert.False(t.TryApply(d, 1, out clashes, undo));
			Assert.Empty(undo);
			Assert.Equal(before, TableKit.Dump(t));
		}

		[Fact]
		public void AdoptSharesTheOtherTablesEntries()
		{
			ImageTable mirror = TableKit.Table(), expected = TableKit.Table();
			Delta d = TableKit.Delta(2, 1, TableKit.Modify(mirror, TableKit.Sector(S1, 16)), TableKit.Remove(mirror, RecordType.Thing, T1), TableKit.Create(TableKit.Vertex(TableKit.Id(2, 1), 5, 5)));
			Accepted(mirror, d, 3);
			expected.Adopt(mirror, d);
			Assert.Same(mirror.Get(RecordType.Sector, S1), expected.Get(RecordType.Sector, S1));
			Assert.Null(expected.Get(RecordType.Thing, T1));
			Assert.Equal(TableKit.Dump(mirror), TableKit.Dump(expected));
		}

		[Fact]
		public void AStartTableWithAnOrphanSidedefFailsTheWholeTableCheck()
		{
			ImageTable t = TableKit.Table();
			t.AddStart(TableEntry.FromRecord(TableKit.Side(TableKit.Id(2), S1), OrderKey.SessionStart(1), 0, 0));
			Clash c = t.CheckAll().Single();
			Assert.Equal(ClashRule.Owner, c.Rule);
			Assert.Equal(TableKit.Id(2), c.Id);
		}

		[Fact]
		public void ACopiedDeltaSharesNoArray()
		{
			ImageTable t = TableKit.Table();
			Delta d = TableKit.Delta(2, 1, TableKit.Modify(t, TableKit.Thing(T1, 9)));
			d.Reads.Add(new ReadEntry(RecordType.Vertex, V1, TableKit.HashOf(t, RecordType.Vertex, V1)));
			Delta copy = d.Copy();
			Assert.NotSame(d.Changes[0], copy.Changes[0]);
			Assert.NotSame(d.Changes[0].Record, copy.Changes[0].Record);
			Assert.Equal(d.Changes[0].Record, copy.Changes[0].Record);
			Assert.Single(copy.Reads);
			Accepted(t, copy);
		}

		#region ================== Authority

		[Fact]
		public void TheAuthorityNumbersAcceptedDeltasAndLogsThem()
		{
			Authority a = new Authority(TableKit.Start(), null);
			SubmitResult first = a.Submit(TableKit.Delta(2, 1, TableKit.Modify(a.Table, TableKit.Thing(T1, 9))));
			Ack ack = (Ack)first.ToSender;
			Assert.Equal(1L, ack.Number);
			Assert.Equal(1L, ack.Seq);
			Assert.Equal(1L, first.ToOthers.Seq);

			SubmitResult second = a.Submit(TableKit.Delta(3, 7, TableKit.Modify(a.Table, TableKit.Sector(S1, 8))));
			Assert.Equal(2L, ((Ack)second.ToSender).Seq);
			Assert.Equal(7L, ((Ack)second.ToSender).Number);
			Assert.Equal(new long[] { 1, 2 }, a.Log.Select(x => x.Seq).ToArray());
			Assert.Equal(2L, a.LastSeq);
		}

		[Fact]
		public void TheAuthorityRejectsWithoutTakingANumber()
		{
			Authority a = new Authority(TableKit.Start(), null);
			Change stale = TableKit.Modify(a.Table, TableKit.Thing(T1, 5));
			a.Submit(TableKit.Delta(2, 1, TableKit.Modify(a.Table, TableKit.Thing(T1, 9))));
			SubmitResult r = a.Submit(TableKit.Delta(3, 1, stale));
			Reject reject = (Reject)r.ToSender;
			Assert.Null(r.ToOthers);
			Assert.Equal(1L, reject.Number);
			Assert.Equal(ClashRule.PreviousHash, reject.Clashes.Single().Rule);
			Assert.Equal(2, reject.Clashes.Single().WriterPeer);
			Assert.Equal(1L, a.LastSeq);
			Assert.Single(a.Log);
		}

		[Fact]
		public void ADeltaSeenBeforeGetsItsFirstAnswerAgain()
		{
			Authority a = new Authority(TableKit.Start(), null);
			Delta d = TableKit.Delta(2, 1, TableKit.Modify(a.Table, TableKit.Thing(T1, 9)));
			SubmitResult first = a.Submit(d);
			SubmitResult again = a.Submit(d.Copy());
			Assert.Same(first.ToSender, again.ToSender);
			Assert.Null(again.ToOthers);
			Assert.Equal(1L, a.LastSeq);

			// A rejected one too, even though it would pass now
			Change stale = Change.Modify(RecordType.Thing, T1, new Hash128(1, 2), TableKit.Thing(T1, 4));
			SubmitResult refused = a.Submit(TableKit.Delta(3, 1, stale));
			Assert.Same(refused.ToSender, a.Submit(TableKit.Delta(3, 1, TableKit.Modify(a.Table, TableKit.Thing(T1, 4)))).ToSender);
			Assert.Equal(1L, a.LastSeq);
		}

		[Fact]
		public void TheRecordCheckRejectsARecordNoPeerCouldApply()
		{
			Authority a = new Authority(TableKit.Start(), null);
			a.RecordCheck = Authority.ParseCheck(ImageLimits.Default);
			SubmitResult bad = a.Submit(TableKit.Delta(2, 1, TableKit.Modify(a.Table, TableKit.Vertex(V3, double.NaN, 0))));
			Clash c = ((Reject)bad.ToSender).Clashes.Single();
			Assert.Equal(ClashRule.Record, c.Rule);
			Assert.Equal(V3, c.Id);
			Assert.Null(bad.ToOthers);
			Assert.IsType<Ack>(a.Submit(TableKit.Delta(2, 2, TableKit.Modify(a.Table, TableKit.Vertex(V3, 8, 0)))).ToSender);

			// Without the check the same record is accepted
			Authority open = new Authority(TableKit.Start(), null);
			Assert.IsType<Ack>(open.Submit(TableKit.Delta(2, 1, TableKit.Modify(open.Table, TableKit.Vertex(V3, double.NaN, 0)))).ToSender);
		}

		[Fact]
		public void AClashOnARemovedElementNamesItsRemover()
		{
			Authority a = new Authority(TableKit.Start(), null);
			Change stale = TableKit.Modify(a.Table, TableKit.Thing(T1, 5));
			a.Submit(TableKit.Delta(2, 1, TableKit.Remove(a.Table, RecordType.Thing, T1)));
			Clash c = ((Reject)a.Submit(TableKit.Delta(3, 1, stale)).ToSender).Clashes.Single();
			Assert.Equal(ClashRule.PreviousHash, c.Rule);
			Assert.Equal(2, c.WriterPeer);
			Assert.Equal(1L, c.WriterSeq);
		}

		#endregion
	}
}
