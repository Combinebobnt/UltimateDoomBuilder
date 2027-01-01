using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Map;

namespace CodeImp.DoomBuilder.Collab
{
	// The link between a shared session and one mapper's undo history: levels name elements by ID while it stands
	internal sealed partial class UndoSessionGuard : ISessionHistory
	{
		// Element to the levels holding it in one of their sets
		private sealed class LevelIndex
		{
			private static readonly List<UndoLevelInfo> None = new List<UndoLevelInfo>();
			private readonly Dictionary<ElementKey, List<UndoLevelInfo>> levels = new Dictionary<ElementKey, List<UndoLevelInfo>>();

			public void Add(ElementKey key, UndoLevelInfo level)
			{
				List<UndoLevelInfo> list;
				if(!levels.TryGetValue(key, out list)) levels.Add(key, list = new List<UndoLevelInfo>(1));
				list.Add(level);
			}

			public void Remove(KeySet keys, UndoLevelInfo level)
			{
				foreach(ElementKey key in keys.ToArray())
				{
					List<UndoLevelInfo> list;
					if(!levels.TryGetValue(key, out list)) continue;
					list.Remove(level);
					if(list.Count == 0) levels.Remove(key);
				}
			}

			public List<UndoLevelInfo> Get(ElementKey key)
			{
				List<UndoLevelInfo> list;
				return levels.TryGetValue(key, out list) ? list : None;
			}

			public void Clear() { levels.Clear(); }
		}

		private readonly UndoManager undo;
		private readonly ElementRegistry registry;
		private readonly IUndoSessionSink reports;
		private readonly LevelIndex changed = new LevelIndex(), removes = new LevelIndex(), needed = new LevelIndex();
		private long nextstamp = 1;
		private bool left;

		public PeerSession Session { get; private set; }
		public ElementRegistry Registry { get { return registry; } }

		private UndoSessionGuard(UndoManager undo, ElementRegistry registry, IUndoSessionSink reports)
		{
			this.undo = undo;
			this.registry = registry;
			this.reports = reports;
		}

		// Clears the history, which names elements by index, and joins the map to the session
		public static UndoSessionGuard Join(UndoManager undo, MapSet map, ElementRegistry registry, int peer, IList<TableEntry> start, ImageLimits limits,
			ISessionSink sink, Action<Delta> send, Action afterapply, IUndoSessionSink reports = null, long startseq = 0)
		{
			UndoSessionGuard guard = new UndoSessionGuard(undo, registry, reports);
			undo.BeginSession(guard);
			try
			{
				guard.Session = new PeerSession(map, registry, peer, start, limits, sink, send, afterapply, guard, startseq);
			}
			catch
			{
				undo.EndSession();
				throw;
			}
			return guard;
		}

		// Stops listening and clears the history again: its levels name IDs no one will hold
		public void Leave()
		{
			Session.Close();
			DropPlaybacks();
			undo.EndSession();
			left = true;
			changed.Clear();
			removes.Clear();
			needed.Clear();
		}

		// After leaving, the history is the mapper's alone again and a late write of the session must not silence it
		public void BeginWrite() { if(!left) undo.BeginSessionWrite(); }
		public void EndWrite() { if(!left) undo.EndSessionWrite(); }

		// An edit takes the next stamp; a level recorded during playback takes the stamp of the level played
		internal UndoLevelInfo NewLevel(UndoSnapshot level, UndoSnapshot origin)
		{
			if(origin != null && origin.Session != null) return new UndoLevelInfo(this, level, origin.Session.Stamp, origin);
			return new UndoLevelInfo(this, level, nextstamp++, null);
		}

		#region ================== The four sets

		private static UndoLevelInfo Info(UndoSnapshot level) { return level != null ? level.Session : null; }

		private bool KeyOf(MapElement e, out ElementKey key)
		{
			long id;
			if(e != null && registry.TryGetId(e, out id))
			{
				key = new ElementKey(ElementRegistry.RecordTypeOf(e.ElementType), id);
				return true;
			}
			key = new ElementKey();
			return false;
		}

		private void Change(UndoLevelInfo info, ElementKey key)
		{
			if(info.Changed.Add(key) && !info.Wire.Contains(key)) changed.Add(key, info);
		}

		private void Change(UndoLevelInfo info, MapElement e)
		{
			ElementKey key;
			if(KeyOf(e, out key)) Change(info, key);
		}

		private void Need(UndoLevelInfo info, MapElement e)
		{
			ElementKey key;
			if(KeyOf(e, out key) && info.Needed.Add(key)) needed.Add(key, info);
		}

		// Playing the level removes the element. A new sidedef also changes its line's record.
		internal void NoteAdded(UndoSnapshot level, MapElement e)
		{
			UndoLevelInfo info = Info(level);
			ElementKey key;
			if(info == null || !KeyOf(e, out key)) return;
			Change(info, key);
			if(info.Removes.Add(key)) removes.Add(key, info);
			if(key.Type != RecordType.Thing)
			{
				if(info.MadeAt == null) info.MadeAt = new Dictionary<ElementKey, int>();
				info.MadeAt[key] = ++info.Records;
			}
			Sidedef sd = e as Sidedef;
			if(sd != null) Change(info, sd.Line);
		}

		// Playing the level brings the element back, onto the elements its record names
		internal void NoteRemoved(UndoSnapshot level, MapElement e)
		{
			UndoLevelInfo info = Info(level);
			ElementKey key;
			if(info == null || !KeyOf(e, out key)) return;
			Change(info, key);
			info.Creates.Add(key);
			Linedef l = e as Linedef;
			Sidedef sd = e as Sidedef;
			if(l != null)
			{
				Need(info, l.Start);
				Need(info, l.End);
				Repoint(info, key, RefSlot.Start, l.Start);
				Repoint(info, key, RefSlot.End, l.End);
			}
			else if(sd != null)
			{
				Change(info, sd.Line);
				Need(info, sd.Sector);
				Repoint(info, key, RefSlot.Start, sd.Sector);
			}
		}

		// The first record of a reference in a level is the last one played, so its target is the one that stands
		private void Repoint(UndoLevelInfo info, ElementKey key, RefSlot slot, MapElement oldtarget)
		{
			if(info.Repoints == null) info.Repoints = new Dictionary<ElementKey, OldRefs>();
			OldRefs refs;
			info.Repoints.TryGetValue(key, out refs);
			if(slot == RefSlot.Start)
			{
				if(!refs.HasStart) refs.Start = IdOf(oldtarget);
				refs.HasStart = true;
				refs.StartAt = ++info.Records;
			}
			else
			{
				if(!refs.HasEnd) refs.End = IdOf(oldtarget);
				refs.HasEnd = true;
				refs.EndAt = ++info.Records;
			}
			info.Repoints[key] = refs;
		}

		private long IdOf(MapElement e)
		{
			long id;
			return (e != null && registry.TryGetId(e, out id)) ? id : ElementId.None;
		}

		internal void NoteProps(UndoSnapshot level, MapElement e)
		{
			UndoLevelInfo info = Info(level);
			if(info != null) Change(info, e);
		}

		// Playing the level points the element at its old target again; the slot is set when the target is what the element stands on
		internal void NoteRef(UndoSnapshot level, MapElement e, MapElement oldtarget, RefSlot slot)
		{
			UndoLevelInfo info = Info(level);
			if(info == null) return;
			Change(info, e);
			Need(info, oldtarget);
			ElementKey key;
			if(slot != RefSlot.None && KeyOf(e, out key)) Repoint(info, key, slot, oldtarget);
		}

		// What the wire saw of the edits a level recorded is the level's too
		public void Sent(Delta delta, bool ordinary)
		{
			if(left) return;
			if(action != null)
			{
				SentByAction(delta);
				return;
			}
			UndoLevelInfo info = ordinary ? Info(undo.RecordingLevel) : null;
			if(info == null || info.Gone)
			{
				if(ordinary) undo.SessionUnheld();
				return;
			}
			info.Deltas.Add(delta.Number);
			info.Flushed = true;
			foreach(Change c in delta.Changes)
				if(!info.Changed.Contains(c.Key) && info.Wire.Add(c.Key)) changed.Add(c.Key, info);
			tags.Add(delta.Number, new DeltaTag(info, null, delta));
		}

		// The level is on no stack any more
		internal void Forget(UndoLevelInfo info)
		{
			if(info.Gone) return;
			info.Gone = true;
			if(left) return;
			// A level a record holds may come back, so it stays guarded until the record ends
			changed.Remove(info.Changed, info);
			changed.Remove(info.Wire, info);
			removes.Remove(info.Removes, info);
			needed.Remove(info.Needed, info);
		}

		#endregion

		#region ================== Blocks

		private static void AddRefs(List<ElementKey> refs, RecordType type, long start, long end, long front, long back, long sector)
		{
			if(type == RecordType.Linedef)
			{
				if(start != ElementId.None) refs.Add(new ElementKey(RecordType.Vertex, start));
				if(end != ElementId.None) refs.Add(new ElementKey(RecordType.Vertex, end));
				if(front != ElementId.None) refs.Add(new ElementKey(RecordType.Sidedef, front));
				if(back != ElementId.None) refs.Add(new ElementKey(RecordType.Sidedef, back));
			}
			else if(type == RecordType.Sidedef && sector != ElementId.None)
			{
				refs.Add(new ElementKey(RecordType.Sector, sector));
			}
		}

		// Blocks every level in the list that is not blocked yet, or adds the element when this same pass blocked it by this rule
		private static void Hit(HashSet<UndoLevelInfo> fresh, List<UndoLevelInfo> levels, HashSet<UndoLevelInfo> only, UndoRefusalCause cause, BlockRule rule,
			int peer, string source, ElementKey element, bool removed)
		{
			foreach(UndoLevelInfo level in levels)
			{
				if(only != null && !only.Contains(level)) continue;
				if(level.Block == null)
				{
					level.Block = new LevelBlock(cause, rule, peer, source);
					fresh.Add(level);
				}
				else if(!fresh.Contains(level) || level.Block.Rule != rule)
				{
					continue;
				}
				if(!level.Block.Elements.Contains(element)) level.Block.Elements.Add(element);
				if(!removed) level.Block.AllRemoved = false;
			}
		}

		// Another mapper's accepted delta: a level may no longer be played when the delta wrote an element the level changed,
		// attached something to an element playing it would remove, or removed an element its records name
		public void RemoteApplied(Delta delta)
		{
			if(left) return;
			HashSet<UndoLevelInfo> fresh = new HashSet<UndoLevelInfo>();
			List<ElementKey> refs = new List<ElementKey>(4);
			foreach(Change c in delta.Changes)
			{
				bool removed = c.Kind == ChangeKind.Remove;
				Hit(fresh, changed.Get(c.Key), null, UndoRefusalCause.Blocked, BlockRule.Changed, delta.Peer, null, c.Key, removed);
				if(removed)
				{
					Hit(fresh, needed.Get(c.Key), null, UndoRefusalCause.Blocked, BlockRule.NeededRemoved, delta.Peer, null, c.Key, true);
					continue;
				}

				RecordHeader h;
				Hash128 hash;
				if(c.HeaderError(out h, out hash) != null) continue;
				refs.Clear();
				AddRefs(refs, h.Type, h.Start, h.End, h.Front, h.Back, h.Sector);
				foreach(ElementKey r in refs)
					Hit(fresh, removes.Get(r), null, UndoRefusalCause.Blocked, BlockRule.Attached, delta.Peer, null, c.Key, false);
			}

			// A blocked level that is still being recorded takes no more grouped edits
			foreach(UndoLevelInfo level in fresh) undo.SessionBlocked(level.Level);
		}

		// Changes of a level that stay in the map with no level left to undo them block the given levels as another
		// mapper's would, and the levels of that stack an unanswered undo or redo holds
		private void Kept(UndoLevelInfo level, IList<ElementKey> kept, IList<UndoSnapshot> later, bool redo)
		{
			HashSet<UndoLevelInfo> only = new HashSet<UndoLevelInfo>();
			foreach(UndoSnapshot s in later)
				if(s.Session != null && s.Session != level) only.Add(s.Session);

			// A level an unanswered undo or redo took from that stack comes back to it if the answer is a refusal
			foreach(UndoPlayback p in playbacks)
			{
				if(p.Number == 0 || p.Answered) continue;
				for(int i = 0; i < p.Origins.Count; i++)
				{
					UndoLevelInfo held = Info(p.Origins[i]);
					if(held == null || held == level || held.Void) continue;
					if(redo ? (p.From[i] == UndoLevelPlace.Redo && held.Stamp > level.Stamp) : (p.From[i] == UndoLevelPlace.Undo && held.Stamp < level.Stamp))
						only.Add(held);
				}
			}

			HashSet<UndoLevelInfo> fresh = new HashSet<UndoLevelInfo>();
			List<ElementKey> refs = new List<ElementKey>(4);
			foreach(ElementKey key in kept)
			{
				TableEntry entry = Session.Expected.Get(key);
				Hit(fresh, changed.Get(key), only, UndoRefusalCause.Kept, BlockRule.Changed, Session.Peer, level.Description, key, entry == null);
				if(entry == null)
				{
					// What the level's edit removed; an element it made and removed again was never anyone's to need
					if(!level.Removes.Contains(key))
						Hit(fresh, needed.Get(key), only, UndoRefusalCause.Kept, BlockRule.NeededRemoved, Session.Peer, level.Description, key, true);
					continue;
				}
				refs.Clear();
				AddRefs(refs, entry.Type, entry.Start, entry.End, entry.Front, entry.Back, entry.Sector);
				foreach(ElementKey r in refs)
					Hit(fresh, removes.Get(r), only, UndoRefusalCause.Kept, BlockRule.Attached, Session.Peer, level.Description, key, false);
			}
			foreach(UndoLevelInfo blocked in fresh) undo.SessionBlocked(blocked.Level);
		}

		// A level leaves unplayed and its changes stay
		internal void Skipped(UndoLevelInfo level, IList<UndoSnapshot> later, bool redo)
		{
			ElementKey[] kept = level.AllChanged();
			Kept(level, kept, later, redo);
			Forget(level);
			Notice(new[] { level }, kept, n => n.Skipped = true, "Skipped " + level.Description + ": its changes stay in the map.");
		}

		private void Notice(IList<UndoLevelInfo> levels, IList<ElementKey> kept, Action<LevelNotice> why, string sentence)
		{
			General.WriteLogLine(sentence);
			if(reports == null) return;
			LevelNotice notice = new LevelNotice();
			notice.Levels = new string[levels.Count];
			notice.Stamps = new long[levels.Count];
			for(int i = 0; i < levels.Count; i++)
			{
				notice.Levels[i] = levels[i].Description;
				notice.Stamps[i] = levels[i].Stamp;
			}
			notice.Kept = new ElementKey[kept.Count];
			kept.CopyTo(notice.Kept, 0);
			why(notice);
			notice.Sentence = sentence;
			reports.LevelsLeft(notice);
		}

		internal UndoLevelState StateOf(UndoSnapshot level)
		{
			UndoLevelState state = new UndoLevelState();
			UndoLevelInfo info = Info(level);
			if(info == null) return state;
			state.CanSkip = info.CanSkip;
			if(info.Block != null)
			{
				state.Blocked = true;
				state.Cause = info.Block.Cause;
				state.Peer = info.Block.Peer;
				state.Elements = info.Block.Elements.ToArray();
			}
			else if(info.Faulted)
			{
				state.Blocked = true;
				state.Cause = UndoRefusalCause.Fault;
			}
			return state;
		}

		#endregion

		#region ================== The check before playback

		// Null when every level can be played now, in this order; nothing is written either way
		internal UndoRefusal Check(IList<UndoSnapshot> levels, bool redo, string verb)
		{
			this.verb = verb;
			// What the levels checked so far will have removed (false) and brought back (true)
			Dictionary<ElementKey, bool> played = new Dictionary<ElementKey, bool>();
			// Where they will have left the references of lines and sides, and the lines and sides they may have put on an element
			Dictionary<ElementKey, OldRefs> refs = new Dictionary<ElementKey, OldRefs>();
			Dictionary<ElementKey, List<ElementKey>> users = new Dictionary<ElementKey, List<ElementKey>>();
			foreach(UndoSnapshot s in levels)
			{
				UndoLevelInfo info = s.Session;
				if(info == null || info.Faulted) return Refuse(levels, s, redo, UndoRefusalCause.Fault, null, new ElementKey[0]);
				if(info.Void) return Refuse(levels, s, redo, UndoRefusalCause.LocalCheck, null, new ElementKey[0]);
				if(info.Block != null) return Refuse(levels, s, redo, info.Block.Cause, info.Block, info.Block.Elements.ToArray());

				// Its edits are out of the map for now and come back if the delta is accepted late
				foreach(long number in info.Deltas)
					if(Session.IsSuspended(number)) return Refuse(levels, s, redo, UndoRefusalCause.Unanswered, null, new ElementKey[0]);

				List<ElementKey> missing = new List<ElementKey>();
				ElementKey[] creates = info.Creates.ToArray(), gone = info.Removes.ToArray();
				foreach(ElementKey key in info.Changed.ToArray())
					if(!info.Creates.Contains(key) && !Live(played, key)) missing.Add(key);
				foreach(ElementKey key in info.Needed.ToArray())
					if(!info.Creates.Contains(key) && !info.Changed.Contains(key) && !Live(played, key)) missing.Add(key);
				foreach(ElementKey key in creates)
					if(!info.Removes.Contains(key) && Live(played, key)) missing.Add(key);

				info.Missing = missing.Count > 0;
				if(missing.Count > 0) return Refuse(levels, s, redo, UndoRefusalCause.Missing, null, missing.ToArray());

				// A vertex or sector the level removes must have no line or side on it when its record plays
				List<ElementKey> stood = new List<ElementKey>();
				foreach(ElementKey key in gone)
					if(StoodOn(info, key, played, refs, users)) stood.Add(key);
				info.Missing = stood.Count > 0;
				if(stood.Count > 0) return Refuse(levels, s, redo, UndoRefusalCause.Standing, null, stood.ToArray());

				foreach(ElementKey key in gone) played[key] = false;
				foreach(ElementKey key in creates)
					if(!info.Removes.Contains(key)) played[key] = true;
				if(info.Repoints != null)
					foreach(KeyValuePair<ElementKey, OldRefs> set in info.Repoints) Repointed(refs, users, set.Key, set.Value);
			}
			return null;
		}

		// One level's references of a line or side laid over those of the levels played before it
		private static void Repointed(Dictionary<ElementKey, OldRefs> refs, Dictionary<ElementKey, List<ElementKey>> users, ElementKey on, OldRefs set)
		{
			RecordType target = on.Type == RecordType.Linedef ? RecordType.Vertex : RecordType.Sector;
			OldRefs all;
			refs.TryGetValue(on, out all);
			if(set.HasStart)
			{
				all.Start = set.Start;
				all.HasStart = true;
				PutOn(users, new ElementKey(target, set.Start), on);
			}
			if(set.HasEnd)
			{
				all.End = set.End;
				all.HasEnd = true;
				PutOn(users, new ElementKey(target, set.End), on);
			}
			refs[on] = all;
		}

		private static void PutOn(Dictionary<ElementKey, List<ElementKey>> users, ElementKey target, ElementKey on)
		{
			if(target.Id == ElementId.None) return;
			List<ElementKey> list;
			if(!users.TryGetValue(target, out list)) users.Add(target, list = new List<ElementKey>(1));
			list.Add(on);
		}

		private bool Live(Dictionary<ElementKey, bool> played, ElementKey key)
		{
			bool live;
			if(played.TryGetValue(key, out live)) return live;
			MapElement e = registry.Find(key.Type, key.Id);
			return e != null && !e.IsDisposed;
		}

		// True when a line will be on the vertex, or a side on the sector, as the level's playback comes to remove it.
		// Asked of the lines and sides on it now and of those the levels checked before put there.
		private bool StoodOn(UndoLevelInfo info, ElementKey key, Dictionary<ElementKey, bool> played, Dictionary<ElementKey, OldRefs> refs, Dictionary<ElementKey, List<ElementKey>> users)
		{
			int made;
			if(info.MadeAt == null || !info.MadeAt.TryGetValue(key, out made)) return false;
			MapElement e = registry.Find(key.Type, key.Id);
			if(e != null && !e.IsDisposed)
			{
				ElementKey on;
				Vertex v = e as Vertex;
				Sector sc = e as Sector;
				if(v != null)
				{
					foreach(Linedef l in v.Linedefs)
						if(!KeyOf(l, out on) || Uses(info, made, on, l, key, played, refs)) return true;
				}
				else if(sc != null)
				{
					foreach(Sidedef sd in sc.Sidedefs)
						if(!KeyOf(sd, out on) || Uses(info, made, on, sd, key, played, refs)) return true;
				}
			}

			List<ElementKey> put;
			if(users.TryGetValue(key, out put))
				foreach(ElementKey on in put)
					if(Uses(info, made, on, registry.Find(on.Type, on.Id), key, played, refs)) return true;
			return false;
		}

		// True when the levels checked before leave the line or side in the map with a reference on the element, and
		// the level does not take it off in time. Records play newest first, so a line or side the level made after the
		// element, or a reference it set after that, is off the element before it goes; one set only earlier, or never, stays.
		private bool Uses(UndoLevelInfo info, int made, ElementKey on, MapElement user, ElementKey target, Dictionary<ElementKey, bool> played, Dictionary<ElementKey, OldRefs> refs)
		{
			if(user != null && user.IsDisposed) user = null;
			bool live;
			if(played.TryGetValue(on, out live) ? !live : user == null) return false;
			int usermade;
			if(info.MadeAt.TryGetValue(on, out usermade) && usermade > made) return false;
			OldRefs before, own = new OldRefs();
			refs.TryGetValue(on, out before);
			if(info.Repoints != null) info.Repoints.TryGetValue(on, out own);
			Linedef l = user as Linedef;
			Sidedef sd = user as Sidedef;
			long start = before.HasStart ? before.Start : IdOf(l != null ? (MapElement)l.Start : (sd != null ? sd.Sector : null));
			long end = before.HasEnd ? before.End : IdOf(l != null ? l.End : null);
			return (start == target.Id && !(own.HasStart && own.StartAt > made)) || (end == target.Id && !(own.HasEnd && own.EndAt > made));
		}

		private UndoRefusal Refuse(IList<UndoSnapshot> levels, UndoSnapshot at, bool redo, UndoRefusalCause cause, LevelBlock block, ElementKey[] elements)
		{
			UndoRefusal r = new UndoRefusal();
			r.Cause = cause;
			r.Redo = redo;
			r.Verb = verb;
			r.Levels = new string[levels.Count];
			for(int i = 0; i < levels.Count; i++) r.Levels[i] = levels[i].Description;
			r.Level = at.Session;
			r.Elements = elements;
			if(block != null)
			{
				r.Rule = block.Rule;
				r.Peer = block.Peer;
			}
			r.CanSkip = at.Session != null && at.Session.CanSkip;
			r.Sentence = at.Session != null ? UndoReportText.Refusal(r, block) : (redo ? "Redo" : "Undo") + " refused: " + at.Description + " was not recorded in this session.";
			if(reports != null) reports.UndoRefused(r);
			return r;
		}

		// The flush before an action took the edits of a level it would play out of the map
		internal UndoRefusal RefuseVoid(IList<UndoSnapshot> levels, UndoSnapshot at, bool redo, string verb)
		{
			this.verb = verb;
			return Refuse(levels, at, redo, UndoRefusalCause.LocalCheck, null, new ElementKey[0]);
		}

		// Every element the levels' sets name: what an action on them can touch
		internal List<ElementKey> KeysOf(IList<UndoSnapshot> levels)
		{
			List<ElementKey> keys = new List<ElementKey>();
			foreach(UndoSnapshot s in levels)
			{
				UndoLevelInfo info = s.Session;
				if(info == null) continue;
				keys.AddRange(info.Changed.ToArray());
				keys.AddRange(info.Wire.ToArray());
				keys.AddRange(info.Removes.ToArray());
				keys.AddRange(info.Creates.ToArray());
				keys.AddRange(info.Needed.ToArray());
			}
			return keys;
		}

		#endregion

		// "Vertex 2:14", for a message
		internal string NameOf(MapElement e)
		{
			ElementKey key;
			return KeyOf(e, out key) ? key.ToString() : "an element with no ID";
		}

		internal string NamesOf<T>(IEnumerable<T> elements) where T : MapElement
		{
			List<string> names = new List<string>();
			foreach(T e in elements) names.Add(NameOf(e));
			return string.Join(", ", names);
		}

		// The element's ID for a record. One with none makes the level unplayable instead of throwing inside an edit.
		internal long IdFor(MapElement e, UndoSnapshot level)
		{
			long id;
			if(e != null && registry.TryGetId(e, out id)) return id;
			if(level != null && level.Session != null) level.Session.Faulted = true;
			return ElementId.None;
		}

		// The live element a record names
		internal T Need<T>(long id) where T : MapElement
		{
			T e = registry.Find<T>(id);
			if(e == null || e.IsDisposed) throw new InvalidOperationException("An undo record names " + typeof(T).Name + " " + ElementId.PeerOf(id) + ":" + ElementId.CounterOf(id) + ", which is not in the map");
			return e;
		}

		// The same for a reference that may be empty
		internal T NeedOrNone<T>(long id) where T : MapElement
		{
			return id == ElementId.None ? null : Need<T>(id);
		}

		// Creates an element an undo brings back: the one element the call makes takes the old ID instead of a new one
		internal T Revive<T>(RecordType type, long id, Func<T> create) where T : MapElement
		{
			MapElement holder = registry.Find(type, id);
			if(!ElementId.IsWellFormed(id) || (holder != null && !holder.IsDisposed))
				throw new InvalidOperationException("An undo record brings back " + new ElementKey(type, id) + ", which " + (holder == null ? "is no ID" : "is in the map"));

			T e;
			bool taken;
			Session.Taps.ReviveNext(type, id);
			try
			{
				e = create();
			}
			finally
			{
				// Never left waiting for an element a later edit makes
				taken = Session.Taps.EndRevive();
			}

			long bound;
			if(e == null || !taken || !registry.TryGetId(e, out bound) || bound != id)
				throw new InvalidOperationException("An undo record could not bring back " + new ElementKey(type, id));
			return e;
		}
	}
}
