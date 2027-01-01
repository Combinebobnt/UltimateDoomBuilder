using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Types;
using System.Reflection;

namespace Builder.Tests
{
	// What a run of simulated sessions exercised; a run of 50 seeds or more must leave none of them at zero
	internal sealed class SimCounters
	{
		private static readonly string[] Names =
		{
			"accepts", "rejects", "readset_rejects", "reference_rejects", "local_refusals", "suspended_accepted", "suspended_rejected",
			"audit_finds", "cancelled_drags",
			"create_vertex", "create_linedef", "create_sidedef", "create_sector", "create_thing",
			"remove_vertex", "remove_linedef", "remove_sidedef", "remove_sector", "remove_thing",
			"undos_played", "redos_played", "multi_undos", "refused_blocked", "refused_missing", "refused_unanswered",
			"undo_rejected_blocked", "undo_rejected_playable", "levels_void", "levels_kept", "levels_order", "skips", "revived",
			"withdraws_unsent", "withdraws_sent", "open_level_blocks", "u3_checked",
			"cascades", "branch_restores", "branch_drops", "reverted", "refused_standing"
		};

		// The counters from UndosPlayed on belong to a run with undo; those from Cascades on are judged in runs of 1,000 seeds or more
		public const int UndosPlayed = 19, RedosPlayed = 20, MultiUndos = 21, RefusedBlocked = 22, RefusedMissing = 23, RefusedUnanswered = 24,
			UndoRejectedBlocked = 25, UndoRejectedPlayable = 26, LevelsVoid = 27, LevelsKept = 28, LevelsOrder = 29, Skips = 30, Revived = 31,
			WithdrawsUnsent = 32, WithdrawsSent = 33, OpenLevelBlocks = 34, U3Checked = 35,
			Cascades = 36, BranchRestores = 37, BranchDrops = 38, Reverted = 39, RefusedStanding = 40;
		public bool Undo;
		public long RefusedKept, RefusedExact;

		public const int Accepts = 0, Rejects = 1, ReadSetRejects = 2, ReferenceRejects = 3, LocalRefusals = 4, SuspendedAccepted = 5, SuspendedRejected = 6,
			AuditFinds = 7, CancelledDrags = 8;

		// Bases for an index by RecordType, which starts at 1
		public const int Creates = 8, Removes = 13;

		public readonly long[] Values = new long[Names.Length];

		// Not judged: how much ran, tools that threw, and tools that left a side on a sector that is gone
		public long Events, Edits, ToolFaults, BrokenEdits;

		public void Add(SimCounters other)
		{
			for(int i = 0; i < Values.Length; i++) Values[i] += other.Values[i];
			Events += other.Events;
			Edits += other.Edits;
			ToolFaults += other.ToolFaults;
			BrokenEdits += other.BrokenEdits;
			RefusedKept += other.RefusedKept;
			RefusedExact += other.RefusedExact;
		}

		private int Judged(long seeds) { return !Undo ? UndosPlayed : seeds >= 1000 ? Values.Length : Cascades; }

		public List<string> Zero(long seeds)
		{
			List<string> zero = new List<string>();
			for(int i = 0; i < Judged(seeds); i++) if(Values[i] == 0) zero.Add(Names[i]);
			return zero;
		}

		public string Line()
		{
			List<string> parts = new List<string>();
			for(int i = 0; i < (Undo ? Values.Length : UndosPlayed); i++) parts.Add(Names[i] + "=" + Values[i]);
			if(Undo)
			{
				parts.Add("refused_kept=" + RefusedKept);
				parts.Add("refused_exact=" + RefusedExact);
			}
			parts.Add("events=" + Events);
			parts.Add("edits=" + Edits);
			parts.Add("tool_faults=" + ToolFaults);
			parts.Add("broken_tool_edits=" + BrokenEdits);
			return string.Join(" ", parts);
		}
	}

	internal sealed class SimFailure : Exception
	{
		public readonly string Oracle;
		public SimFailure(string oracle, string detail) : base(detail) { Oracle = oracle; }
	}

	// One simulated session: 3 to 8 mappers making random edits over links that delay and interleave, and the oracles that judge it
	internal sealed partial class CollabSim
	{
		// What one edit did to one element, as the test saw it in the element's own properties
		private sealed class Intent
		{
			public ulong Before, After;
			public string Edit = "";
		}

		private sealed class Timed<T>
		{
			public long Due;
			public T Item = default!;
		}

		private sealed class Drag
		{
			public List<Vertex> Vertices = new List<Vertex>();
			public List<Thing> Things = new List<Thing>();
			public List<Vector2D> Home = new List<Vector2D>();
			public Vector2D Offset;
			public int Frame, Frames;
			public bool Commit;
		}

		private sealed partial class Peer : ISessionSink
		{
			public int Number;
			public SimStandIn Stand = null!;
			public PeerSession Session = null!;
			public ElementRegistry Registry = null!;
			public readonly Queue<Timed<Delta>> Up = new Queue<Timed<Delta>>();
			public readonly Queue<Timed<Answer>> Down = new Queue<Timed<Answer>>();
			public long LastUp, LastDown, BusyUntil, UpDelay, DownDelay;
			public Drag? Drag;

			// The test's own view of this peer's map and of what its mapper did
			public Dictionary<ElementKey, ulong> Prints = new Dictionary<ElementKey, ulong>();
			public readonly Dictionary<ElementKey, Intent> Open = new Dictionary<ElementKey, Intent>();
			public readonly List<RefusedEdit> Reports = new List<RefusedEdit>();

			// What the links carried
			public readonly List<long> Sent = new List<long>();
			public readonly Dictionary<long, bool> Answered = new Dictionary<long, bool>();
			public readonly HashSet<long> ReportedRejected = new HashSet<long>();
			public readonly HashSet<long> WasSuspended = new HashSet<long>();
			public long LastSeq;
			public CollabSim Sim = null!;

			public MapSet Map { get { return Stand.Map; } }
			public void EditRefused(RefusedEdit refused) { Reports.Add(refused); }
			public void AuditFound(RecordType type, long id) { Sim.Counters.Values[SimCounters.AuditFinds]++; }
		}

		private static readonly FieldInfo HashCounter = typeof(MapElement).GetField("hashcounter", BindingFlags.Static | BindingFlags.NonPublic)!;
		private static readonly string[] Flats = { "FLOOR0_1", "FLOOR4_8", "CEIL3_5", "FLAT5_4" };
		private static readonly string[] Walls = { "STARTAN3", "STONE2", "BRICK1", "-" };

		public readonly SimCounters Counters = new SimCounters();
		public readonly List<string> Log = new List<string>();

		// Tools that threw or left the map broken, for whoever reads the run
		public readonly List<string> ToolNotes = new List<string>();
		private readonly ulong seed;
		private readonly long maxevents;
		private readonly bool trace;
		private readonly byte[]? textmap;
		private readonly Xorshift64 rng;

		// Every link message goes through the wire codec with this seed's chunk size
		private readonly TransportLimits wire;
		private readonly List<Peer> peers = new List<Peer>();
		private readonly Queue<Delta> authorityinbox = new Queue<Delta>();
		private Authority authority = null!;
		private List<TableEntry> start = null!;
		private bool udmf;
		private long time, events;
		private int editsleft, editnumber, hot;
		private double minx, miny, maxx, maxy;

		public long EventNumber { get { return events; } }

		public CollabSim(ulong seed, long maxevents, bool trace, byte[]? textmap) : this(seed, maxevents, trace, textmap, false) { }

		// With undo every mapper keeps a real undo history, and undoes, redoes, withdraws and restores among the edits
		public CollabSim(ulong seed, long maxevents, bool trace, byte[]? textmap, bool undo)
		{
			undoing = undo;
			Counters.Undo = undo;
			this.seed = seed;
			this.maxevents = maxevents;
			this.trace = trace;
			this.textmap = textmap;
			rng = new Xorshift64(seed * 0x9E3779B97F4A7C15UL + 1);
			wire = WireKit.ForSeed(seed);
		}

		private void Note(string text)
		{
			if(trace) Log.Add("#" + events + " t=" + time + " " + text);
		}

		#region ================== Run

		public void Run()
		{
			// UDB's own hash-ordered containers then behave the same whether the seed runs alone or after others
			HashCounter.SetValue(null, 1000000);
			Build();

			while(editsleft > 0 || peers.Any(p => p.Drag != null))
			{
				if(maxevents > 0 && events >= maxevents) break;
				events++;
				time++;
				int roll = rng.Below(100);
				Peer p = peers[rng.Below(peers.Count)];
				if(roll < 30) Act(p);
				else if(roll < 62) Tick(p);
				else if(roll < 74) DeliverUp(p, false);
				else if(roll < 88) DeliverDown(p, false);
				else AuthorityStep();
			}
			Counters.Events = events;

			Quiesce();
			if(undoing && (maxevents == 0 || events < maxevents)) Sweep();
			Judge();
		}

		private void Build()
		{
			int count = 3 + rng.Below(6);
			udmf = textmap != null || seed % 4 != 0;
			editsleft = undoing ? 25 + rng.Below(51) : 20 + rng.Below(41);
			hot = rng.Below(3);
			Type io = udmf ? typeof(UniversalMapSetIO) : typeof(DoomMapSetIO);

			Peer host = new Peer { Number = 1, Stand = new SimStandIn(io, undoing), Sim = this };
			peers.Add(host);
			ImageLimits limits;
			using(host.Stand.Enter())
			{
				if(textmap != null) SimMaps.FromTextmap(host.Stand, textmap);
				else SimMaps.Grid(host.Stand, 4, 3, 10);
				limits = ImageLimits.ForFormat(host.Stand.IO);
				host.Registry = ElementRegistry.FromMap(host.Map, 1);
				SessionStartResult result = SessionStart.Capture(host.Map, host.Registry, limits);
				if(!result.Ok) throw new SimFailure("start", string.Join("; ", result.Refusals.Take(5)));
				start = result.Entries;

				minx = miny = double.MaxValue;
				maxx = maxy = double.MinValue;
				foreach(Vertex v in host.Map.Vertices)
				{
					minx = Math.Min(minx, v.Position.x); maxx = Math.Max(maxx, v.Position.x);
					miny = Math.Min(miny, v.Position.y); maxy = Math.Max(maxy, v.Position.y);
				}
			}
			authority = new Authority(start, limits);
			authority.RecordCheck = Authority.ParseCheck(limits);

			// Everyone but the host joins from the host's snapshot
			for(int n = 1; n <= count; n++)
			{
				Peer p = n == 1 ? host : new Peer { Number = n, Stand = new SimStandIn(io, undoing), Sim = this };
				if(n > 1)
				{
					peers.Add(p);
					p.Registry = new ElementRegistry(n);
				}

				// One mapper in three has a slow way up, so its deltas arrive after others' edits to the same elements,
				// and sometimes after those edits were undone again
				p.UpDelay = rng.Below(3) != 0 ? 12 : rng.Below(2) == 0 ? 80 : 250;
				p.DownDelay = 12;
				using(p.Stand.Enter())
				{
					Peer mine = p;
					if(undoing) JoinWithUndo(p, n, limits);
					else p.Session = new PeerSession(p.Map, p.Registry, n, start, limits, p, d => Sent(mine, d), p.Stand.Refresh);

					// Small slices, so a pass takes many ticks and edits land between them
					p.Session.AuditSlice = 3000;
					p.Prints = Read(p).Prints;
				}
			}
			Note("session of " + count + " peers, " + (udmf ? "UDMF" : "Doom format") + ", " + editsleft + " edits");
		}

		private PublicState Read(Peer p) { return Read(p, false); }

		// A map a tool broke is only ever met straight after that tool ran
		private PublicState Read(Peer p, bool allowbroken)
		{
			PublicState state = PublicState.Read(p.Map, p.Registry);
			if(state.Faults.Count > 0) throw new SimFailure("map", "peer " + p.Number + ": " + string.Join("; ", state.Faults.Take(5)));
			if(!allowbroken && state.Broken.Count > 0) throw new SimFailure("map", "peer " + p.Number + ": " + string.Join("; ", state.Broken.Take(5)));
			return state;
		}

		// Stops new edits, then runs until nothing is queued, nothing is pending and a whole audit pass at every peer finds nothing
		private void Quiesce()
		{
			foreach(Peer p in peers)
			{
				if(p.Drag == null) continue;
				using(p.Stand.Enter()) EndDrag(p, false);
			}

			for(int round = 0; round < 500; round++)
			{
				events++;
				time += 100;
				bool moved = false;
				foreach(Peer p in peers) while(DeliverUp(p, true)) moved = true;
				while(AuthorityStep()) moved = true;
				foreach(Peer p in peers) while(DeliverDown(p, true)) moved = true;
				foreach(Peer p in peers)
				{
					p.BusyUntil = 0;
					using(p.Stand.Enter())
					{
						int sent = p.Sent.Count;
						p.Session.Tick(PeerActivity.Idle);
						int found = p.Session.AuditAll();
						AfterDrain(p);
						if(found > 0 || p.Sent.Count != sent || p.Session.Pending.Count > 0 || p.Session.InboxCount > 0) moved = true;
					}
				}
				if(!moved) return;
			}
			throw new SimFailure("quiesce", "the session did not come to rest");
		}

		#endregion

		#region ================== Links and the authority

		// Called inside a flush, with the delta's elements still as the delta carries them
		private void Sent(Peer p, Delta d)
		{
			p.Sent.Add(d.Number);
			bool playback = undoing && SentInHistory(p, d);
			foreach(Change c in d.Changes)
			{
				if(playback) break;

				// A delta may only carry what this peer's mapper did: anything else would replace an accepted state with a stray one
				Intent? intent;
				if(!p.Open.TryGetValue(c.Key, out intent))
					throw new SimFailure("action ledger", "peer " + p.Number + " delta " + d.Number + " carries " + c.Key + ", which no edit of this mapper changed");
				ulong live = PublicState.PrintOf(p.Registry.Find(c.Type, c.Id), p.Registry);
				if(live != intent.After)
					throw new SimFailure("action ledger", "peer " + p.Number + " delta " + d.Number + " carries " + c.Key + " in a state that is not what \"" + intent.Edit + "\" left");
				p.Open.Remove(c.Key);
			}

			// Each link keeps its order; every message waits a random time of its own
			long due = Math.Max(p.LastUp, time + rng.Next(p.UpDelay + 1));
			p.LastUp = due;
			p.Up.Enqueue(new Timed<Delta> { Due = due, Item = WireKit.RoundTrip(d, wire) });
			Note("peer " + p.Number + " sends delta " + d.Number + ": " + string.Join(", ", d.Changes.Select(c => c.Kind + " " + c.Key)) + (d.Reads.Count > 0 ? " reads " + d.Reads.Count : ""));
		}

		private bool DeliverUp(Peer p, bool now)
		{
			if(p.Up.Count == 0 || (!now && p.Up.Peek().Due > time)) return false;
			authorityinbox.Enqueue(p.Up.Dequeue().Item);
			return true;
		}

		private bool AuthorityStep()
		{
			if(authorityinbox.Count == 0) return false;
			Delta d = authorityinbox.Dequeue();
			Peer sender = peers[d.Peer - 1];
			SubmitResult r = authority.Submit(d);
			Queue(sender, r.ToSender);
			Reject? reject = r.ToSender as Reject;
			if(reject != null)
			{
				Counters.Values[SimCounters.Rejects]++;
				if(reject.Clashes.Any(c => c.Rule == ClashRule.ReadSet)) Counters.Values[SimCounters.ReadSetRejects]++;
				if(reject.Clashes.Any(c => c.Rule == ClashRule.DanglingReference || c.Rule == ClashRule.StillNamed)) Counters.Values[SimCounters.ReferenceRejects]++;
				Note("authority rejects peer " + d.Peer + " delta " + d.Number + ": " + string.Join("; ", reject.Clashes.Select(c => c.ToString())));
			}
			else
			{
				Note("authority accepts peer " + d.Peer + " delta " + d.Number + " as " + ((Ack)r.ToSender).Seq);
				if(undoing) Accepted(d, ((Ack)r.ToSender).Seq);
			}
			if(r.ToOthers != null)
				foreach(Peer other in peers)
					if(other != sender) Queue(other, r.ToOthers);
			return true;
		}

		private void Queue(Peer p, Answer a)
		{
			long due = Math.Max(p.LastDown, time + rng.Next(p.DownDelay + 1));
			p.LastDown = due;
			p.Down.Enqueue(new Timed<Answer> { Due = due, Item = WireKit.RoundTrip(a, wire) });
		}

		private bool DeliverDown(Peer p, bool now)
		{
			if(p.Down.Count == 0 || (!now && p.Down.Peek().Due > time)) return false;
			Answer a = p.Down.Dequeue().Item;

			// The delta ledger's view: one answer per delta, and accepted deltas in sequence with no gap
			Broadcast? b = a as Broadcast;
			Ack? ack = a as Ack;
			Reject? reject = a as Reject;
			long seq = b != null ? b.Seq : ack != null ? ack.Seq : 0;
			if(seq != 0)
			{
				if(seq != p.LastSeq + 1) throw new SimFailure("delta ledger", "peer " + p.Number + " was handed sequence " + seq + " after " + p.LastSeq);
				p.LastSeq = seq;
			}
			if(ack != null || reject != null)
			{
				long number = ack != null ? ack.Number : reject!.Number;
				if(p.Answered.ContainsKey(number)) throw new SimFailure("delta ledger", "peer " + p.Number + " delta " + number + " was answered twice");
				p.Answered.Add(number, ack != null);
				if(p.WasSuspended.Contains(number)) Counters.Values[ack != null ? SimCounters.SuspendedAccepted : SimCounters.SuspendedRejected]++;
			}
			p.Session.Receive(a);
			return true;
		}

		#endregion

		#region ================== The ledgers' hooks

		// After a mapper's edit: every element whose properties changed is an open intent. True when the tool left the map broken.
		private bool AfterEdit(Peer p, string name, bool allowbroken)
		{
			p.Stand.Refresh();
			PublicState state = Read(p, allowbroken);
			Dictionary<ElementKey, ulong> now = state.Prints;
			int changed = 0;

			// A drag's preview and a write past the hooks reach no undo level
			bool held = !name.StartsWith("drag preview") && !name.StartsWith("drag back") && !(udmf && name.StartsWith("write with no hook"));
			foreach(KeyValuePair<ElementKey, ulong> e in now)
			{
				ulong before;
				p.Prints.TryGetValue(e.Key, out before);
				if(before == e.Value) continue;
				Open(p, e.Key, before, e.Value, name);
				if(undoing) Recorded(p, e.Key, before, e.Value, held);
				changed++;
			}
			foreach(KeyValuePair<ElementKey, ulong> e in p.Prints)
			{
				if(now.ContainsKey(e.Key)) continue;
				Open(p, e.Key, e.Value, 0, name);
				if(undoing) Recorded(p, e.Key, e.Value, 0, held);
				changed++;
			}
			p.Prints = now;
			Note("peer " + p.Number + " " + name + " (" + changed + " elements)");
			return state.Broken.Count > 0;
		}

		// What each element with an unsent write looked like before that write: the session's state for it
		private static Dictionary<ElementKey, ulong> Unsent(Peer p)
		{
			Dictionary<ElementKey, ulong> unsent = new Dictionary<ElementKey, ulong>();
			foreach(KeyValuePair<ElementKey, Intent> open in p.Open) unsent.Add(open.Key, open.Value.Before);
			return unsent;
		}

		// After an edit that was refused where it was made: every element is back where it was. One that held an unsent
		// write of its own may instead be back at the session's state, and the report then names it.
		private static void PutBack(Peer p, Dictionary<ElementKey, ulong> before, Dictionary<ElementKey, ulong> unsent)
		{
			HashSet<ElementKey> keys = new HashSet<ElementKey>(before.Keys);
			keys.UnionWith(p.Prints.Keys);
			foreach(ElementKey key in keys)
			{
				ulong now, was, session;
				p.Prints.TryGetValue(key, out now);
				before.TryGetValue(key, out was);
				if(now == was || (unsent.TryGetValue(key, out session) && now == session)) continue;
				throw new SimFailure("expected refusal", "peer " + p.Number + ": " + key + " was not put back");
			}
		}

		private static void Open(Peer p, ElementKey key, ulong before, ulong after, string name)
		{
			// A newer edit of the same element replaces the older intent and keeps where it started from
			Intent? intent;
			if(p.Open.TryGetValue(key, out intent))
			{
				intent.After = after;
				intent.Edit = name;

				// Back where it started: a cancelled drag leaves nothing to carry
				if(intent.After == intent.Before) p.Open.Remove(key);
			}
			else
			{
				p.Open.Add(key, new Intent { Before = before, After = after, Edit = name });
			}
		}

		// After a flush that was not part of a drain. A flush changes the map only to take a refused edit back.
		private void AfterFlush(Peer p, bool expectrefusal)
		{
			HashSet<ElementKey> refused = new HashSet<ElementKey>();
			int refusals = 0;
			foreach(RefusedEdit r in p.Reports)
			{
				if(r.Cause != RefusalCause.LocalCheck) throw new SimFailure("delta ledger", "peer " + p.Number + " heard of a rejection during a flush");
				refusals++;
				foreach(ElementKey key in r.Elements) refused.Add(key);
				Note("peer " + p.Number + " edit refused here: " + r.Reason + (r.Clashes.Length > 0 ? ": " + string.Join("; ", r.Clashes.Take(6).Select(c => c.ToString())) : ""));
			}
			p.Reports.Clear();
			if(refusals > 0 && !expectrefusal) throw new SimFailure("unexpected refusal", "peer " + p.Number + ": a sound edit was refused at the flush");
			if(expectrefusal && refusals != 1) throw new SimFailure("expected refusal", "peer " + p.Number + ": an edit that must be refused got " + refusals + " reports");
			Counters.Values[SimCounters.LocalRefusals] += refusals;

			Dictionary<ElementKey, ulong> now = Read(p).Prints;
			foreach(KeyValuePair<ElementKey, ulong> e in now)
			{
				ulong before;
				p.Prints.TryGetValue(e.Key, out before);
				if(before != e.Value && !refused.Contains(e.Key)) throw new SimFailure("action ledger", "peer " + p.Number + ": a flush changed " + e.Key);
			}
			foreach(KeyValuePair<ElementKey, ulong> e in p.Prints)
				if(!now.ContainsKey(e.Key) && !refused.Contains(e.Key)) throw new SimFailure("action ledger", "peer " + p.Number + ": a flush removed " + e.Key);
			p.Prints = now;

			// A refused edit was reported with its elements; an element back where it started was a cancelled drag
			foreach(ElementKey key in p.Open.Keys.ToList())
			{
				ulong print;
				now.TryGetValue(key, out print);
				if(refused.Contains(key) || print == p.Open[key].Before) p.Open.Remove(key);
			}
		}

		// After a drain or an idle tick: nothing the mapper did and nobody was told about may have been overwritten
		private void AfterDrain(Peer p)
		{
			foreach(RefusedEdit r in p.Reports)
			{
				if(r.Cause == RefusalCause.LocalCheck) throw new SimFailure("unexpected refusal", "peer " + p.Number + ": a sound edit was refused in a drain: " + r.Reason);
				p.ReportedRejected.Add(r.Number);
				Note("peer " + p.Number + " hears delta " + r.Number + " was rejected");
			}
			p.Reports.Clear();

			Dictionary<ElementKey, ulong> now = Read(p).Prints;
			foreach(ElementKey key in p.Open.Keys.ToList())
			{
				Intent intent = p.Open[key];
				ulong print;
				now.TryGetValue(key, out print);
				if(print != intent.After)
					throw new SimFailure("action ledger", "peer " + p.Number + ": a drain overwrote " + key + ", which \"" + intent.Edit + "\" had changed and no delta had carried");
				if(print == intent.Before) p.Open.Remove(key);
			}
			p.Prints = now;
			foreach(PendingDelta pending in p.Session.Pending)
				if(pending.Suspended) p.WasSuspended.Add(pending.Delta.Number);
			if(undoing) AfterDrainUndo(p);
		}

		#endregion

		#region ================== Ticks and edits

		private void Tick(Peer p)
		{
			using(p.Stand.Enter())
			{
				if(p.Drag != null)
				{
					p.Session.Tick(PeerActivity.Volatile);
					return;
				}
				if(time >= p.BusyUntil && rng.Below(8) == 0) p.BusyUntil = time + 5 + rng.Below(40);
				if(time < p.BusyUntil)
				{
					p.Session.Tick(PeerActivity.Busy);
					AfterFlush(p, false);
					if(undoing) CheckHistory(p, false, 0);
				}
				else
				{
					// A remote edit that blocks the level being recorded ends its grouping
					UndoSnapshot? open = undoing ? p.Undo.RecordingLevel : null;
					bool blocked = open != null && p.Undo.StateOf(open).Blocked;
					p.Session.Tick(PeerActivity.Idle);
					AfterDrain(p);
					if(open != null && !blocked && p.Undo.RecordingLevel == open && p.Undo.StateOf(open).Blocked) Counters.Values[SimCounters.OpenLevelBlocks]++;
				}
			}
		}

		// The edit boundary an undo level makes
		private void Boundary(Peer p, bool expectrefusal)
		{
			p.Session.EditBoundary();
			AfterFlush(p, expectrefusal);
		}

		private void Act(Peer p)
		{
			using(p.Stand.Enter())
			{
				if(p.Drag != null)
				{
					DragStep(p);
					if(undoing) CheckHistory(p, false, 0);
					return;
				}
				if(editsleft <= 0) return;
				editsleft--;
				editnumber++;
				Counters.Edits++;
				if(undoing)
				{
					ActUndoing(p);
					CheckHistory(p, false, 0);
					return;
				}

				// Most actions open an undo level first; the rest run into the previous one
				if(rng.Below(4) != 0) Boundary(p, false);
				RandomEdit(p, false);
			}
		}

		// One edit by weight. A simple one is over when the call returns and is never one that must be refused.
		private void RandomEdit(Peer p, bool simple)
		{
			MapSet map = p.Map;
			int roll = rng.Below(100);
			if(roll < 10) Edit(p, "draw room", () => DrawRoom());
			else if(roll < 16) Edit(p, "draw line", () => DrawLine(map));
			else if(roll < 26 && !simple) StartDrag(p);
			else if(roll < 31) Edit(p, "flip", () => Flip(map));
			else if(roll < 37) Edit(p, "split line", () => Split(map));
			else if(roll < 43) Edit(p, "merge", () => Merge(map));
			else if(roll < 50) Edit(p, "delete", () => Delete(map));
			else if(roll < 55) Edit(p, "create thing", () => CreateThing(map));
			else if(roll < 71) Edit(p, "change properties", () => Properties(map));
			else if(roll < 83) Edit(p, "toggle", () => Toggle(map));
			else if(roll < 93 || simple) Edit(p, "write with no hook", () => Hookless(map));
			else Refused(p);
		}

		private void Edit(Peer p, string name, Action edit)
		{
			Dictionary<ElementKey, ulong> before = p.Prints;
			Dictionary<ElementKey, ulong> unsent = Unsent(p);
			try
			{
				edit();
			}
			catch(SimFailure)
			{
				throw;
			}
			catch(Exception ex)
			{
				// A tool that throws half way has still edited the map; the session must cope with what is there
				Counters.ToolFaults++;
				ToolNotes.Add(name + " [" + editnumber + "] threw " + ex.GetType().Name + ": " + ex.Message);
				Note("peer " + p.Number + " " + name + " threw " + ex.GetType().Name + ": " + ex.Message);
			}
			if(!AfterEdit(p, name + " [" + editnumber + "]", true)) return;

			// The tool left a side on a sector that is gone. Such a map must not travel: the edit is refused here, reported and taken back.
			Counters.BrokenEdits++;
			ToolNotes.Add(name + " [" + editnumber + "] left a side on a sector that is gone; refused and taken back");
			Note("peer " + p.Number + " " + name + " left the map broken [" + editnumber + "]");
			p.Session.EditBoundary();
			AfterFlush(p, true);
			PutBack(p, before, unsent);
		}

		private double Snap(double v) { return Math.Round(v / 8) * 8; }
		private double RandomX() { return Snap(minx - 64 + rng.Next((long)(maxx - minx) + 128)); }
		private double RandomY() { return Snap(miny - 64 + rng.Next((long)(maxy - miny) + 128)); }

		private static List<DrawnVertex> Points(params double[] xy)
		{
			List<DrawnVertex> points = new List<DrawnVertex>();
			for(int i = 0; i < xy.Length; i += 2)
				points.Add(new DrawnVertex { pos = new Vector2D(xy[i], xy[i + 1]), stitch = true, stitchline = true });
			return points;
		}

		private void DrawRoom()
		{
			double x = RandomX(), y = RandomY(), w = 16 + 8 * rng.Below(10), h = 16 + 8 * rng.Below(10);
			Tools.DrawLines(Points(x, y, x + w, y, x + w, y + h, x, y + h, x, y));
		}

		private void DrawLine(MapSet map)
		{
			if(map.Vertices.Count < 2 || rng.Below(3) == 0)
			{
				Tools.DrawLines(Points(RandomX(), RandomY(), RandomX(), RandomY()));
				return;
			}
			Vertex a = map.GetVertexByIndex(rng.Below(map.Vertices.Count)), b = map.GetVertexByIndex(rng.Below(map.Vertices.Count));
			if(a.Position != b.Position) Tools.DrawLines(Points(a.Position.x, a.Position.y, b.Position.x, b.Position.y));
		}

		private void Flip(MapSet map)
		{
			if(map.Linedefs.Count == 0) return;
			Linedef l = map.GetLinedefByIndex(rng.Below(map.Linedefs.Count));
			if(rng.Below(2) == 0) l.FlipVertices(); else l.FlipSidedefs();
		}

		private void Split(MapSet map)
		{
			if(map.Linedefs.Count == 0) return;
			Linedef l = map.GetLinedefByIndex(rng.Below(map.Linedefs.Count));
			Vector2D middle = (l.Start.Position + l.End.Position) / 2;
			middle = new Vector2D(Math.Round(middle.x), Math.Round(middle.y));
			if(middle == l.Start.Position || middle == l.End.Position) return;
			l.Split(map.CreateVertex(middle));
		}

		private void Merge(MapSet map)
		{
			int kind = rng.Below(3);
			if(kind == 0 && map.Vertices.Count > 1)
			{
				// A vertex onto one of its neighbours, as a drag onto it would
				Vertex a = map.GetVertexByIndex(rng.Below(map.Vertices.Count));
				if(a.Linedefs.Count == 0) return;
				Linedef l = a.Linedefs.First();
				Vertex b = l.Start == a ? l.End : l.Start;
				if(a != b) a.Join(b);
			}
			else if(kind == 1 && map.Linedefs.Count > 0)
			{
				Linedef l = map.GetLinedefByIndex(rng.Below(map.Linedefs.Count));
				map.CreateLinedef(l.Start, l.End);
				map.Update(true, false);
				MapSet.JoinOverlappingLines(new List<Linedef>(map.Linedefs));
			}
			else if(map.Sectors.Count > 1)
			{
				Sector a = map.GetSectorByIndex(rng.Below(map.Sectors.Count)), b = map.GetSectorByIndex(rng.Below(map.Sectors.Count));
				if(a != b) a.Join(b);
			}
		}

		private void Delete(MapSet map)
		{
			int kind = rng.Below(8);
			if(kind == 0 && map.Vertices.Count > 0) map.GetVertexByIndex(rng.Below(map.Vertices.Count)).Dispose();
			else if(kind <= 2 && map.Linedefs.Count > 0) map.GetLinedefByIndex(rng.Below(map.Linedefs.Count)).Dispose();
			else if(kind == 3 && map.Sectors.Count > 0) map.GetSectorByIndex(rng.Below(map.Sectors.Count)).Dispose();
			else if(kind == 4 && map.Sidedefs.Count > 0) map.GetSidedefByIndex(rng.Below(map.Sidedefs.Count)).Dispose();
			else if(map.Things.Count > 0) map.GetThingByIndex(rng.Below(map.Things.Count)).Dispose();

			// What a delete action clears up afterwards
			map.RemoveUnusedSectors(false);
			map.BeginAddRemove();
			map.RemoveUnusedVertices();
			map.EndAddRemove();
		}

		private void CreateThing(MapSet map)
		{
			Thing t = map.CreateThing();
			if(t == null) return;
			t.Update(3001 + rng.Below(4), RandomX(), RandomY(), 0, 45 * rng.Below(8), 0, 0, 1.0, 1.0,
				new Dictionary<string, bool>(StringComparer.Ordinal) { { udmf ? "skill1" : "1", true } }, 0, 0, 0, new int[Thing.NUM_ARGS]);
		}

		private void Properties(MapSet map)
		{
			int kind = rng.Below(udmf ? 12 : 9);
			if(kind <= 2 && map.Sectors.Count > 0)
			{
				Sector s = map.GetSectorByIndex(rng.Below(map.Sectors.Count));
				if(kind == 0) { s.FloorHeight = 8 * rng.Below(8); s.CeilHeight = 128 + 8 * rng.Below(8); }
				else if(kind == 1) { s.SetFloorTexture(Flats[rng.Below(Flats.Length)]); s.SetCeilTexture(Flats[rng.Below(Flats.Length)]); }
				else { s.Brightness = 16 * (4 + rng.Below(12)); s.Tag = rng.Below(6); }
			}
			else if(kind <= 4 && map.Sidedefs.Count > 0)
			{
				Sidedef sd = map.GetSidedefByIndex(rng.Below(map.Sidedefs.Count));
				if(kind == 3) { sd.OffsetX = rng.Below(64); sd.OffsetY = rng.Below(64); }
				else sd.SetTextureMid(Walls[rng.Below(Walls.Length)]);
			}
			else if(kind <= 6 && map.Linedefs.Count > 0)
			{
				Linedef l = map.GetLinedefByIndex(rng.Below(map.Linedefs.Count));
				if(kind == 5) { l.Action = rng.Below(4); l.Tag = rng.Below(6); }
				else l.SetFlag(udmf ? "blocking" : "1", rng.Below(2) == 0);
			}
			else if(kind <= 8 && map.Things.Count > 0)
			{
				Thing t = map.GetThingByIndex(rng.Below(map.Things.Count));
				if(kind == 7) { t.Type = 3001 + rng.Below(4); t.Rotate(45 * rng.Below(8)); }
				else t.Move(new Vector3D(RandomX(), RandomY(), 0));
			}
			else if(udmf)
			{
				// Custom fields, through the hook
				MapElement? e = AnyElement(map);
				if(e == null) return;
				e.Fields.BeforeFieldsChange();
				if(kind == 9) e.Fields["user_count"] = new UniValue(UniversalType.Integer, rng.Below(100));
				else if(kind == 10) e.Fields["comment"] = new UniValue(UniversalType.String, "note " + rng.Below(10));
				else if(e.Fields.ContainsKey("user_count")) e.Fields.Remove("user_count");
				else e.Fields["user_scale"] = new UniValue(UniversalType.Float, 0.25 * (1 + rng.Below(8)));
			}
		}

		private MapElement? AnyElement(MapSet map)
		{
			int kind = rng.Below(5);
			if(kind == 0 && map.Vertices.Count > 0) return map.GetVertexByIndex(rng.Below(map.Vertices.Count));
			if(kind == 1 && map.Linedefs.Count > 0) return map.GetLinedefByIndex(rng.Below(map.Linedefs.Count));
			if(kind == 2 && map.Sidedefs.Count > 0) return map.GetSidedefByIndex(rng.Below(map.Sidedefs.Count));
			if(kind == 3 && map.Sectors.Count > 0) return map.GetSectorByIndex(rng.Below(map.Sectors.Count));
			if(map.Things.Count > 0) return map.GetThingByIndex(rng.Below(map.Things.Count));
			return null;
		}

		// One property of a much-edited element between two fixed values, so an earlier state comes back byte for byte
		private void Toggle(MapSet map)
		{
			// Mostly the seed's own element, so several mappers meet on it
			int kind = rng.Below(4) == 0 ? rng.Below(3) : hot;
			if(kind == 0 && map.Sectors.Count > 0)
			{
				Sector s = map.GetSectorByIndex(0);
				s.FloorHeight = s.FloorHeight == 0 ? 8 : 0;
			}
			else if(kind == 1 && map.Things.Count > 0)
			{
				Thing t = map.GetThingByIndex(0);
				t.Rotate(t.AngleDoom == 0 ? 90 : 0);
			}
			else if(map.Linedefs.Count > 0)
			{
				Linedef l = map.GetLinedefByIndex(0);
				l.Tag = l.Tag == 0 ? 7 : 0;
			}
		}

		// Writes no hook sees; Doom format has no args and no fields, so there it is a plain property
		private void Hookless(MapSet map)
		{
			if(!udmf)
			{
				Toggle(map);
				return;
			}
			int kind = rng.Below(4);
			if(kind == 0 && map.Linedefs.Count > 0) map.GetLinedefByIndex(rng.Below(map.Linedefs.Count)).Args[rng.Below(Linedef.NUM_ARGS)] = rng.Below(4);
			else if(kind == 1 && map.Things.Count > 0) map.GetThingByIndex(rng.Below(map.Things.Count)).Args[rng.Below(Thing.NUM_ARGS)] = rng.Below(4);
			else if(kind == 2 && map.Sectors.Count > 0) UniFields.SetFloat(map.GetSectorByIndex(rng.Below(map.Sectors.Count)).Fields, "user_alpha", 0.25 * rng.Below(4));
			else
			{
				MapElement? e = AnyElement(map);
				if(e != null && e.Fields.ContainsKey("user_count")) e.Fields["user_count"].Value = rng.Below(100);
			}
		}

		// An edit that must be refused where it was made, reported, and taken back
		private void Refused(Peer p)
		{
			MapSet map = p.Map;
			if(map.Linedefs.Count == 0 || map.Sectors.Count == 0) return;
			Boundary(p, false);
			if(!udmf)
			{
				Linedef l = map.GetLinedefByIndex(rng.Below(map.Linedefs.Count));
				l.Action = 1 + rng.Below(3);
				l.Args[0] = 5;
			}
			else
			{
				Sector s = map.GetSectorByIndex(rng.Below(map.Sectors.Count));
				s.Fields.BeforeFieldsChange();
				if(rng.Below(2) == 0) s.Fields["user_bad"] = new UniValue(UniversalType.Integer, 1.5);
				else
				{
					UniValue v = new UniValue(UniversalType.String, "x");
					CollabTest.Set(v, "value", null);
					s.Fields["user_bad"] = v;
				}
			}

			// Its intents are not recorded: nothing of it may be left after the flush. An element with an unsent write
			// of its own goes back to the session's state with it, and the report names it.
			Dictionary<ElementKey, ulong> before = p.Prints;
			Dictionary<ElementKey, ulong> unsent = Unsent(p);
			Note("peer " + p.Number + " makes an edit that must be refused [" + editnumber + "]");
			p.Session.EditBoundary();
			AfterFlush(p, true);
			PutBack(p, before, unsent);
		}

		private void StartDrag(Peer p)
		{
			MapSet map = p.Map;
			Drag d = new Drag { Frames = 2 + rng.Below(3), Commit = rng.Below(10) < 7 };
			d.Offset = new Vector2D(8 * (rng.Below(13) - 6), 8 * (rng.Below(13) - 6));
			if(d.Offset.x == 0 && d.Offset.y == 0) d.Offset = new Vector2D(8, 0);
			if(rng.Below(3) != 0 && map.Vertices.Count > 0)
			{
				int count = 1 + rng.Below(3);
				for(int i = 0; i < count; i++)
				{
					Vertex v = map.GetVertexByIndex(rng.Below(map.Vertices.Count));
					if(!d.Vertices.Contains(v)) { d.Vertices.Add(v); d.Home.Add(v.Position); }
				}
			}
			else if(map.Things.Count > 0)
			{
				int count = 1 + rng.Below(2);
				for(int i = 0; i < count; i++)
				{
					Thing t = map.GetThingByIndex(rng.Below(map.Things.Count));
					if(!d.Things.Contains(t)) { d.Things.Add(t); d.Home.Add(t.Position); }
				}
			}
			else return;

			// As the 2D drag does while it previews
			if(undoing) p.Undo.IgnorePropChanges = true;
			p.Drag = d;
			Note("peer " + p.Number + " starts a drag [" + editnumber + "]");
		}

		private static void Place(Drag d, Vector2D offset)
		{
			for(int i = 0; i < d.Vertices.Count; i++) d.Vertices[i].Move(d.Home[i] + offset);
			for(int i = 0; i < d.Things.Count; i++) d.Things[i].Move(d.Home[i] + offset);
		}

		// The 2D drag's own sequence: preview frames while volatile, then back home, an undo level, and the final move
		private void DragStep(Peer p)
		{
			Drag d = p.Drag!;
			if(d.Frame < d.Frames)
			{
				d.Frame++;
				Place(d, d.Offset * ((double)d.Frame / d.Frames));
				AfterEdit(p, "drag preview", false);
				return;
			}
			EndDrag(p, d.Commit);
		}

		private void EndDrag(Peer p, bool commit)
		{
			Drag d = p.Drag!;
			p.Drag = null;
			Place(d, new Vector2D());
			if(undoing) p.Undo.IgnorePropChanges = false;
			AfterEdit(p, "drag back home", false);
			if(!commit)
			{
				Counters.Values[SimCounters.CancelledDrags]++;
				return;
			}

			if(undoing) NewLevel(p); else Boundary(p, false);
			Edit(p, "drag commit", delegate
			{
				Place(d, d.Offset);
				if(d.Vertices.Count == 0) return;
				p.Map.ClearAllMarks(false);
				foreach(Vertex v in d.Vertices) v.Marked = true;
				p.Map.Update(true, false);
				p.Map.StitchGeometry((MergeGeometryMode)rng.Below(3));
			});
		}

		#endregion

		#region ================== Oracles

		private void Judge()
		{
			// 1. Convergence: every peer's map reads the same through its elements' properties, index for index
			Peer first = peers[0];
			PublicState a = Read(first);
			foreach(Peer p in peers)
			{
				if(p == first) continue;
				PublicState b = Read(p);
				List<string> differences = PublicState.Compare(a, "peer 1", b, "peer " + p.Number,
					key => PublicState.TextOf(first.Registry.Find(key.Type, key.Id), first.Registry),
					key => PublicState.TextOf(p.Registry.Find(key.Type, key.Id), p.Registry));
				if(differences.Count > 0) throw new SimFailure("convergence", differences.Count + " differences, first: " + string.Join(" || ", differences.Take(4)));
			}

			// 2. Delta ledger: from what the links carried and the authority's log
			foreach(Peer p in peers)
			{
				if(p.LastSeq != authority.LastSeq) throw new SimFailure("delta ledger", "peer " + p.Number + " was handed " + p.LastSeq + " of " + authority.LastSeq + " accepted deltas");
				foreach(long number in p.Sent)
				{
					bool accepted;
					if(!p.Answered.TryGetValue(number, out accepted)) throw new SimFailure("delta ledger", "peer " + p.Number + " delta " + number + " was never answered");
					if(!accepted && !p.ReportedRejected.Contains(number)) throw new SimFailure("delta ledger", "peer " + p.Number + " delta " + number + " was rejected and never reported");
					if(accepted && p.ReportedRejected.Contains(number)) throw new SimFailure("delta ledger", "peer " + p.Number + " delta " + number + " was accepted and reported as refused");
				}
				if(p.Answered.Count != p.Sent.Count) throw new SimFailure("delta ledger", "peer " + p.Number + " got " + p.Answered.Count + " answers to " + p.Sent.Count + " deltas");
			}
			Dictionary<ElementKey, Hash128> last = new Dictionary<ElementKey, Hash128>();
			foreach(TableEntry e in start) last.Add(e.ElementKey, Hash128.Of(e.Record));
			long seq = 0;
			foreach(AcceptedDelta accepted in authority.Log)
			{
				if(accepted.Seq != ++seq) throw new SimFailure("delta ledger", "the accept log jumps to " + accepted.Seq);
				Counters.Values[SimCounters.Accepts]++;
				foreach(Change c in accepted.Delta.Changes)
				{
					Hash128 had;
					bool live = last.TryGetValue(c.Key, out had);
					if(c.Kind == ChangeKind.Create)
					{
						if(live) throw new SimFailure("delta ledger", "sequence " + seq + " creates " + c.Key + ", which exists");
						Counters.Values[SimCounters.Creates + (int)c.Type]++;
					}
					else if(!live || had != c.Previous)
					{
						throw new SimFailure("delta ledger", "sequence " + seq + " replaces " + c.Key + " without naming the state the last accepted delta left");
					}
					if(c.Kind == ChangeKind.Remove)
					{
						last.Remove(c.Key);
						Counters.Values[SimCounters.Removes + (int)c.Type]++;
					}
					else last[c.Key] = Hash128.Of(c.Record);
				}
			}

			if(undoing) JudgeLastWriter();

			// 3. Action ledger: nothing a mapper did is still waiting to be carried
			foreach(Peer p in peers)
				foreach(KeyValuePair<ElementKey, Intent> open in p.Open)
					throw new SimFailure("action ledger", "peer " + p.Number + ": what \"" + open.Value.Edit + "\" did to " + open.Key + " was never sent, refused or taken back");

			// 4. Tables: every mirror is the authority's table and nothing is pending
			RecordType[] types = { RecordType.Vertex, RecordType.Linedef, RecordType.Sidedef, RecordType.Sector, RecordType.Thing };
			foreach(Peer p in peers)
			{
				if(p.Session.Pending.Count > 0) throw new SimFailure("tables", "peer " + p.Number + " still has pending deltas");
				foreach(RecordType type in types)
				{
					if(p.Session.Mirror.Count(type) != authority.Table.Count(type) || last.Keys.Count(k => k.Type == type) != authority.Table.Count(type))
						throw new SimFailure("tables", "peer " + p.Number + " mirrors " + p.Session.Mirror.Count(type) + " " + type + " elements, the authority has " + authority.Table.Count(type));
					foreach(TableEntry e in authority.Table.Entries(type))
					{
						TableEntry m = p.Session.Mirror.Get(type, e.Id);
						if(m == null || m.Hash != e.Hash || m.Key != e.Key) throw new SimFailure("tables", "peer " + p.Number + " mirror differs at " + e.ElementKey);
					}
				}
			}
		}

		#endregion
	}

	[Collection("GeneralStatics")]
	public class CollabSimTests
	{
		private static long Env(string name, long fallback)
		{
			string? text = Environment.GetEnvironmentVariable(name);
			long value;
			return !string.IsNullOrEmpty(text) && long.TryParse(text, out value) ? value : fallback;
		}

		// Seeds 1 to 50 in the suite, without undo here and with it in the test below; UDB_COLLAB_SIM_FIRST and _COUNT pick another range, _SEED replays one seed with its event log,
		// _EVENTS caps a seed's events, _TEXTMAP starts every seed from a real map, _JUDGE=0 prints the counters without judging them,
		// _UNDO=1 gives every mapper an undo history and mixes undo, redo, withdraw and branch restore into the edits
		[Fact]
		public void RandomSessionsConvergeWithNoLostEdit()
		{
			RunSeeds(Env("UDB_COLLAB_SIM_UNDO", 0) != 0);
		}

		// The same seeds with undo in the mix; a run that picks its own seeds or mode goes through the test above alone
		[Fact]
		public void RandomSessionsWithUndoConvergeAndNoHistoryActionIsLeftHalfDone()
		{
			foreach(string name in new[] { "SEED", "FIRST", "COUNT", "EVENTS", "TEXTMAP", "UNDO", "JUDGE" })
				if(!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("UDB_COLLAB_SIM_" + name))) return;
			RunSeeds(true);
		}

		private static void RunSeeds(bool undo)
		{
			long single = Env("UDB_COLLAB_SIM_SEED", 0);
			long first = single > 0 ? single : Env("UDB_COLLAB_SIM_FIRST", 1);
			long count = single > 0 ? 1 : Env("UDB_COLLAB_SIM_COUNT", 50);
			long maxevents = Env("UDB_COLLAB_SIM_EVENTS", 0);
			string? textmappath = Environment.GetEnvironmentVariable("UDB_COLLAB_SIM_TEXTMAP");
			byte[]? textmap = string.IsNullOrEmpty(textmappath) ? null : File.ReadAllBytes(textmappath);

			SimCounters total = new SimCounters { Undo = undo };
			List<string> failures = new List<string>();
			for(long seed = first; seed < first + count; seed++)
			{
				CollabSim sim = new CollabSim((ulong)seed, maxevents, single > 0, textmap, undo);
				string? failure = null;
				try
				{
					sim.Run();
				}
				catch(SimFailure f)
				{
					failure = "seed " + seed + " event " + sim.EventNumber + " oracle " + f.Oracle + ": " + f.Message;
				}
				catch(Exception ex)
				{
					failure = "seed " + seed + " event " + sim.EventNumber + " oracle exception: " + ex.GetType().Name + ": " + ex.Message + " at " + (ex.StackTrace ?? "").Split('\n').FirstOrDefault();
				}
				if(single > 0) foreach(string line in sim.Log) Console.WriteLine("collab sim log: " + line);
				foreach(string line in sim.ToolNotes) Console.WriteLine("collab sim tool note: seed " + seed + ": " + line);
				if(failure != null)
				{
					failures.Add(failure);
					Console.WriteLine("collab sim fail: " + failure);
				}
				else total.Add(sim.Counters);
			}

			Console.WriteLine("collab sim: seeds " + first + " to " + (first + count - 1) + ": " + (count - failures.Count) + " passed, " + failures.Count + " failed");
			Console.WriteLine("collab sim counters: " + total.Line());
			Assert.True(failures.Count == 0, failures.Count + " seeds failed:\n" + string.Join("\n", failures.Take(20)));

			// A run that never clashed proves nothing
			if(count >= 50 && maxevents == 0 && Env("UDB_COLLAB_SIM_JUDGE", 1) != 0)
			{
				List<string> zero = total.Zero(count);
				Assert.True(zero.Count == 0, "the run never exercised: " + string.Join(", ", zero));

				// U3 looked at no fewer elements than undos and redos played
				if(undo) Assert.True(total.Values[SimCounters.U3Checked] >= total.Values[SimCounters.UndosPlayed] + total.Values[SimCounters.RedosPlayed], "U3 judged too few elements");
			}
		}
	}
}
