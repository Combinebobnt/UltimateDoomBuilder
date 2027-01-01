using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Map;

namespace CodeImp.DoomBuilder.Collab
{
	// What the mapper is doing, as the host knows it
	internal enum PeerActivity
	{
		// Nothing in hand: flush, take in remote edits, audit a slice
		Idle,
		// A tool is at work: flush only
		Busy,
		// The map holds a preview that may be taken back: do nothing
		Volatile
	}

	internal enum RefusalCause
	{
		// The authority refused the delta
		Rejected,
		// The delta never left: a record or the table's rules refused it here
		LocalCheck
	}

	// An edit that did not stand; the map is back at the session's state for its elements
	internal sealed class RefusedEdit
	{
		public readonly RefusalCause Cause;

		// 0 for an edit that was never sent
		public readonly long Number;
		public readonly ElementKey[] Elements;
		public readonly Clash[] Clashes;
		public readonly string Reason;

		public RefusedEdit(RefusalCause cause, long number, ElementKey[] elements, Clash[] clashes, string reason)
		{
			Cause = cause;
			Number = number;
			Elements = elements;
			Clashes = clashes ?? new Clash[0];
			Reason = reason;
		}
	}

	internal interface ISessionSink
	{
		void EditRefused(RefusedEdit refused);

		// The audit met a change nobody marked; it leaves as an ordinary delta
		void AuditFound(RecordType type, long id);
	}

	// The mapper's undo history, as far as the session calls into it
	internal interface ISessionHistory
	{
		// Around every map write the session makes itself; none of it is the mapper's edit
		void BeginWrite();
		void EndWrite();

		// A delta is about to leave. Ordinary: it holds what the mapper's tools marked, not what a check found unmarked.
		void Sent(Delta delta, bool ordinary);

		// Another mapper's accepted delta reached the mirror; the map is written afterwards
		void RemoteApplied(Delta delta);

		// Before a delta leaves: a reason keeps it here, and its elements go back to the session's state.
		// An undo or redo's result that may leave is marked OwnOnly.
		string CheckOutgoing(Delta delta);

		// An edit was refused here and never left. Ordinary as for Sent. True when the history reports it itself.
		bool RefusedHere(ElementKey[] elements, bool ordinary);

		// The authority's answer to a delta of this mapper, in the order they were sent
		void Answered(long number, bool accepted);
	}

	// A delta sent and not yet answered
	internal sealed class PendingDelta
	{
		public readonly Delta Delta;
		public readonly List<TableUndo> Undo = new List<TableUndo>();

		// A remote change made it fail; it stands again if a later batch lets it pass
		public bool Suspended;

		public PendingDelta(Delta delta) { Delta = delta; }
	}

	// One peer's side of a session: turns local edits into deltas and brings the map to what the authority accepted
	internal sealed partial class PeerSession : IAnswerInbox
	{
		private readonly MapSet map;
		private readonly ElementRegistry registry;
		private readonly SessionTaps taps;
		private readonly ImageLimits limits;
		private readonly ISessionSink sink;
		private readonly Action<Delta> send;
		private readonly Action afterapply;
		private readonly ISessionHistory history;
		private readonly ImageWriter scratch = new ImageWriter(1024);

		// What the authority accepted, and that plus the pending deltas still standing
		private readonly ImageTable mirror;
		private readonly ImageTable expected;
		private readonly List<PendingDelta> pending = new List<PendingDelta>();
		private readonly Queue<Answer> inbox = new Queue<Answer>();
		private long nextnumber = 1;
		private long lastseq;
		private bool orderdirty;

		public readonly int Peer;

		public ImageTable Mirror { get { return mirror; } }
		public ImageTable Expected { get { return expected; } }
		public IList<PendingDelta> Pending { get { return pending; } }
		public int InboxCount { get { return inbox.Count; } }
		public long LastSeq { get { return lastseq; } }
		public ElementRegistry Registry { get { return registry; } }
		public SessionTaps Taps { get { return taps; } }

		// Audit work per idle tick, in record bytes compared; each element counts AuditElementCost more
		public int AuditSlice = 96 * 1024;
		public const int AuditElementCost = 64;

		// Joins the map to the session's start: a host's map already holds it, an empty map is filled from it
		public PeerSession(MapSet map, ElementRegistry registry, int peer, IList<TableEntry> start, ImageLimits limits, ISessionSink sink, Action<Delta> send, Action afterapply)
			: this(map, registry, peer, start, limits, sink, send, afterapply, null) { }

		// With a history, the mapper's undo levels follow the session
		public PeerSession(MapSet map, ElementRegistry registry, int peer, IList<TableEntry> start, ImageLimits limits, ISessionSink sink, Action<Delta> send, Action afterapply, ISessionHistory history)
			: this(map, registry, peer, start, limits, sink, send, afterapply, history, 0) { }

		// A mapper joining a running session starts from a snapshot taken at startseq and expects startseq + 1 next
		public PeerSession(MapSet map, ElementRegistry registry, int peer, IList<TableEntry> start, ImageLimits limits, ISessionSink sink, Action<Delta> send, Action afterapply, ISessionHistory history, long startseq)
		{
			if(startseq < 0) throw new ArgumentOutOfRangeException("startseq");
			lastseq = startseq;
			this.history = history;
			this.map = map;
			this.registry = registry;
			this.limits = limits;
			this.sink = sink;
			this.send = send;
			this.afterapply = afterapply;
			Peer = peer;
			taps = new SessionTaps(registry);
			mirror = new ImageTable(limits, false);
			expected = new ImageTable(limits, false);

			KeyList all = new KeyList();
			foreach(TableEntry e in start)
			{
				mirror.AddStart(e);
				expected.AddStart(e);
				all.Add(e.ElementKey);
			}
			Write(all);
			map.SortElements(registry.Order);
			map.Observer = taps;
			if(afterapply != null) afterapply();
		}

		// Stops listening; the map keeps its state
		public void Close()
		{
			if(map.Observer == taps) map.Observer = null;
		}

		// Brings the named elements to the expected table. The history records none of it.
		private void Write(KeyList keys)
		{
			if(history != null) history.BeginWrite();
			try
			{
				SessionApply.Run(map, registry, taps, expected, keys, limits, scratch);
			}
			finally
			{
				if(history != null) history.EndWrite();
			}
		}

		// An answer from the authority, in the order it sent them
		public void Receive(Answer answer) { inbox.Enqueue(answer); }

		public void Tick(PeerActivity activity)
		{
			if(activity == PeerActivity.Volatile) return;
			if(activity == PeerActivity.Busy)
			{
				Flush();
				return;
			}
			Drain();
			AuditStep(AuditSlice);
		}

		// The end of one mapper action
		public void EditBoundary() { Flush(); }

		#region ================== Flush

		// Sends what changed since the last flush as one delta; null when nothing did or the edit was refused here
		public Delta Flush() { return Flush(null); }

		// The elements named are looked at whether or not anything marked them
		private Delta Flush(KeyList seeds)
		{
			List<MapElement> touched = taps.Take();
			if(touched.Count == 0 && (seeds == null || seeds.Count == 0)) return null;

			KeyList keys = new KeyList();
			foreach(MapElement e in touched)
			{
				long id;
				if(registry.TryGetId(e, out id)) keys.Add(ElementRegistry.RecordTypeOf(e.ElementType), id);
			}
			if(seeds != null)
				for(int i = 0; i < seeds.Count; i++) keys.Add(seeds[i]);

			// Classify each element, growing the list by what a change to it can have changed passively
			List<KeyValuePair<OrderKey, Change>> creates = new List<KeyValuePair<OrderKey, Change>>();
			List<Change> others = new List<Change>();
			HashSet<ElementKey> changed = new HashSet<ElementKey>();
			List<Linedef> readers = new List<Linedef>();
			string failure = null;
			for(int i = 0; i < keys.Count; i++)
			{
				ElementKey key = keys[i];
				MapElement live = Live(key);
				TableEntry entry = expected.Get(key);
				Grow(keys, key, live, entry);

				if(live == null)
				{
					if(entry != null)
					{
						others.Add(Change.Remove(key.Type, key.Id, entry.Hash));
						changed.Add(key);
					}
					continue;
				}

				try
				{
					LiveRecord.Write(live, registry, scratch);
				}
				catch(Exception ex)
				{
					if(failure == null) failure = key + ": " + ex.Message;
					continue;
				}

				if(entry == null)
				{
					creates.Add(new KeyValuePair<OrderKey, Change>(registry.KeyOf(live), Change.Create(key.Type, key.Id, scratch.ToArray())));
					changed.Add(key);
				}
				else
				{
					// Removed and brought back between two flushes, the element is the session's old one and keeps its place
					if(registry.AdoptKey(live, entry.Key)) orderdirty = true;
					if(!scratch.SameAs(entry.Record, 0, entry.Record.Length))
					{
						others.Add(Change.Modify(key.Type, key.Id, entry.Hash, scratch.ToArray()));
						changed.Add(key);
					}
				}

				// A line that is new or runs between other vertices depends on where those vertices are
				if(key.Type == RecordType.Linedef)
				{
					Linedef l = (Linedef)live;
					long start = IdOf(l.Start), end = IdOf(l.End);
					if(entry == null || entry.Start != start || entry.End != end)
					{
						readers.Add(l);
						if(start != ElementId.None) keys.Add(RecordType.Vertex, start);
						if(end != ElementId.None) keys.Add(RecordType.Vertex, end);
					}
				}
			}

			ElementKey[] elements = keys.ToArray();
			bool ordinary = seeds == null;
			if(failure != null) return Refuse(keys, elements, null, failure, ordinary);
			if(creates.Count == 0 && others.Count == 0) return null;

			Delta delta = new Delta(Peer, nextnumber);
			creates.Sort(delegate(KeyValuePair<OrderKey, Change> a, KeyValuePair<OrderKey, Change> b) { return a.Key.CompareTo(b.Key); });
			foreach(KeyValuePair<OrderKey, Change> c in creates) delta.Changes.Add(c.Value);
			delta.Changes.AddRange(others);

			// The vertices those lines stand on, at the state this peer saw
			HashSet<long> read = new HashSet<long>();
			foreach(Linedef l in readers)
			{
				AddRead(delta, read, changed, IdOf(l.Start));
				AddRead(delta, read, changed, IdOf(l.End));
			}

			// The same checks everyone else will run
			foreach(Change c in delta.Changes)
			{
				if(c.Kind == ChangeKind.Remove) continue;
				ElementRecord parsed;
				string error;
				if(!ElementRecord.TryParse(c.Record, limits, out parsed, out error)) return Refuse(keys, elements, null, c.Key + ": " + error, ordinary);
			}
			string held = history != null ? history.CheckOutgoing(delta) : null;
			if(held != null) return Refuse(keys, elements, null, held, ordinary);
			PendingDelta p = new PendingDelta(delta);
			Clash[] clashes;
			if(!expected.TryApply(delta, OrderKey.PendingSeq, out clashes, p.Undo)) return Refuse(keys, elements, clashes, "the edit breaks the map's rules", ordinary);

			nextnumber++;
			pending.Add(p);
			foreach(Change c in delta.Changes)
				if(c.Kind != ChangeKind.Change) orderdirty = true;
			if(history != null) history.Sent(delta, ordinary);
			send(delta);
			return delta;
		}

		// Looks at the named elements whether or not anything marked them; a difference leaves as a delta no undo level holds
		public Delta FlushSeeded(IEnumerable<ElementKey> seeds)
		{
			KeyList keys = new KeyList();
			foreach(ElementKey key in seeds) keys.Add(key);
			return Flush(keys);
		}

		// Whether the delta waits because a remote change made it fail; its edits are not in the map meanwhile
		public bool IsSuspended(long number)
		{
			foreach(PendingDelta p in pending)
				if(p.Delta.Number == number) return p.Suspended;
			return false;
		}

		// Takes back everything changed since the last flush, and the named elements, to the session's state. Nothing is sent or reported.
		public void RevertUnflushed(IEnumerable<ElementKey> more)
		{
			KeyList keys = new KeyList();
			foreach(MapElement e in taps.Take())
			{
				long id;
				if(registry.TryGetId(e, out id)) keys.Add(ElementRegistry.RecordTypeOf(e.ElementType), id);
			}
			foreach(ElementKey key in more) keys.Add(key);
			for(int i = 0; i < keys.Count; i++) Grow(keys, keys[i], Live(keys[i]), expected.Get(keys[i]));
			Write(keys);
			orderdirty = true;
			Settle();
		}

		// The element bound to the key if it is still in the map; a disposed one is unbound, so its ID can be bound again
		private MapElement Live(ElementKey key)
		{
			MapElement e = registry.Find(key.Type, key.Id);
			if(e == null) return null;
			if(!e.IsDisposed) return e;
			registry.Unbind(e);
			return null;
		}

		private long IdOf(MapElement e)
		{
			long id;
			return e != null && registry.TryGetId(e, out id) ? id : ElementId.None;
		}

		// What a change to this element changes without any tap: both sides of every reference it has or had
		private void Grow(KeyList keys, ElementKey key, MapElement live, TableEntry entry)
		{
			switch(key.Type)
			{
				case RecordType.Vertex:
					if(live == null && entry != null) AddAll(keys, RecordType.Linedef, expected.LinesOfVertex(key.Id));
					break;

				case RecordType.Sector:
					if(live == null && entry != null) AddAll(keys, RecordType.Sidedef, expected.SidesOfSector(key.Id));
					break;

				case RecordType.Sidedef:
					if(entry != null) AddAll(keys, RecordType.Linedef, expected.OwnersOfSide(key.Id));
					if(live != null) AddLive(keys, RecordType.Linedef, ((Sidedef)live).Line);
					break;

				case RecordType.Linedef:
					if(entry != null)
					{
						if(entry.Front != ElementId.None) keys.Add(RecordType.Sidedef, entry.Front);
						if(entry.Back != ElementId.None) keys.Add(RecordType.Sidedef, entry.Back);
					}
					if(live != null)
					{
						AddLive(keys, RecordType.Sidedef, ((Linedef)live).Front);
						AddLive(keys, RecordType.Sidedef, ((Linedef)live).Back);
					}
					break;
			}
		}

		private static void AddAll(KeyList keys, RecordType type, ICollection<long> ids)
		{
			if(ids.Count == 0) return;

			// Sorted, so the order of a delta never follows a hash set's
			long[] sorted = new long[ids.Count];
			ids.CopyTo(sorted, 0);
			Array.Sort(sorted);
			foreach(long id in sorted) keys.Add(type, id);
		}

		private void AddLive(KeyList keys, RecordType type, MapElement e)
		{
			long id = IdOf(e);
			if(id != ElementId.None) keys.Add(type, id);
		}

		private void AddRead(Delta delta, HashSet<long> read, HashSet<ElementKey> changed, long vertex)
		{
			if(vertex == ElementId.None || changed.Contains(new ElementKey(RecordType.Vertex, vertex)) || !read.Add(vertex)) return;
			TableEntry entry = expected.Get(RecordType.Vertex, vertex);
			if(entry != null) delta.Reads.Add(new ReadEntry(RecordType.Vertex, vertex, entry.Hash));
		}

		// Puts the edit's elements back to the session's state and reports it
		private Delta Refuse(KeyList keys, ElementKey[] elements, Clash[] clashes, string reason, bool ordinary)
		{
			Write(keys);
			orderdirty = true;
			if(afterapply != null) afterapply();
			bool reported = (history != null) && history.RefusedHere(elements, ordinary);
			if(!reported) sink.EditRefused(new RefusedEdit(RefusalCause.LocalCheck, 0, elements, clashes, reason));
			return null;
		}

		#endregion

		#region ================== Drain

		// Flushes, then takes in every queued answer as one batch and brings the map to the result
		public void Drain()
		{
			Flush();
			if(inbox.Count == 0)
			{
				Settle();
				return;
			}

			// Everything the batch may write back is compared first, so a change nobody marked leaves as a delta before it can be overwritten
			KeyList check = new KeyList();
			foreach(Answer a in inbox)
			{
				Broadcast b = a as Broadcast;
				if(b != null) check.AddChanges(b.Delta);
			}
			foreach(PendingDelta p in pending) check.AddChanges(p.Delta);
			Delta found = CheckBeforeApply(check);
			if(found != null) check.AddChanges(found);

			// The pending deltas come out, newest first, so the expected table is the mirror again
			for(int i = pending.Count - 1; i >= 0; i--)
			{
				if(!pending[i].Suspended) expected.Revert(pending[i].Undo, 0);
				pending[i].Undo.Clear();
			}

			KeyList dirty = new KeyList();
			while(inbox.Count > 0)
			{
				Answer answer = inbox.Dequeue();
				Broadcast b = answer as Broadcast;
				Ack ack = answer as Ack;
				Reject reject = answer as Reject;
				if(b != null)
				{
					Accept(b.Delta, b.Seq);
					dirty.AddChanges(b.Delta);
					if(history != null) history.RemoteApplied(b.Delta);
				}
				else if(ack != null)
				{
					PendingDelta p = Oldest(ack.Number);
					Accept(p.Delta, ack.Seq);

					// The created elements take their place in everyone's order
					for(int n = 0; n < p.Delta.Changes.Count; n++)
					{
						Change c = p.Delta.Changes[n];
						if(c.Kind != ChangeKind.Create) continue;
						MapElement e = registry.Find(c.Type, c.Id);
						if(e != null && !e.IsDisposed) registry.SetKey(e, new OrderKey(ack.Seq, n));
					}
					pending.RemoveAt(0);
					dirty.AddChanges(p.Delta);
					if(history != null) history.Answered(ack.Number, true);
				}
				else if(reject != null)
				{
					PendingDelta p = Oldest(reject.Number);
					pending.RemoveAt(0);
					dirty.AddChanges(p.Delta);
					ElementKey[] elements = new ElementKey[p.Delta.Changes.Count];
					for(int i = 0; i < elements.Length; i++) elements[i] = p.Delta.Changes[i].Key;
					sink.EditRefused(new RefusedEdit(RefusalCause.Rejected, reject.Number, elements, reject.Clashes, "another mapper's edit came first"));
					if(history != null) history.Answered(reject.Number, false);
				}
				else
				{
					throw new SessionFaultException("Unknown answer " + answer);
				}
			}

			// What is still unanswered goes back on top, in order; one that no longer fits waits for its answer
			foreach(PendingDelta p in pending)
			{
				Clash[] clashes;
				p.Suspended = !expected.TryApply(p.Delta, OrderKey.PendingSeq, out clashes, p.Undo);
				dirty.AddChanges(p.Delta);
			}

			for(int i = 0; i < dirty.Count; i++)
				if(!check.Contains(dirty[i])) throw new SessionFaultException(dirty[i] + " would be written without having been checked");

			Write(dirty);
			orderdirty = true;
			Settle();
		}

		// A delta the authority accepted, in sequence
		private void Accept(Delta d, long seq)
		{
			if(seq != lastseq + 1) throw new SessionFaultException("Sequence " + seq + " follows " + lastseq);
			Clash[] clashes;
			if(!mirror.TryApply(d, seq, out clashes, null)) throw new SessionFaultException("Accepted delta " + seq + " does not fit the mirror: " + clashes[0]);
			expected.Adopt(mirror, d);
			lastseq = seq;
		}

		// Answers come in the order the deltas were sent
		private PendingDelta Oldest(long number)
		{
			if(pending.Count == 0 || pending[0].Delta.Number != number) throw new SessionFaultException("Answer to delta " + number + ", which is not the oldest unanswered");
			return pending[0];
		}

		// Element order, then the host's refresh
		private void Settle()
		{
			if(!orderdirty) return;
			orderdirty = false;
			map.SortElements(registry.Order);
			if(afterapply != null) afterapply();
		}

		#endregion
	}
}
