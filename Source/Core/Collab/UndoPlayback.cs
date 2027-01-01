using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Editing;

namespace CodeImp.DoomBuilder.Collab
{
	// Where a level sits in one mapper's history
	internal enum UndoLevelPlace
	{
		None,
		Undo,
		Redo,
		Branch
	}

	// One undo, redo, withdraw, rollback or branch restore that played. The levels it consumed are kept until
	// the authority has answered it and every edit they descend from, so a refused result can put them back.
	internal sealed class UndoPlayback
	{
		// The levels played, in play order; for each the level recorded from it (null once discarded) and where it came from
		public readonly List<UndoSnapshot> Origins = new List<UndoSnapshot>();
		public readonly List<UndoSnapshot> Twins = new List<UndoSnapshot>();
		public readonly List<UndoLevelPlace> From = new List<UndoLevelPlace>();

		public readonly bool Redo;
		public readonly string Verb;

		// The wire never saw the level it plays (a cancelled edit), so nothing is tagged, checked or kept
		public readonly bool Unsent;

		// The action's one delta; 0 when the playback changed nothing on the wire
		public long Number;
		public bool Answered;

		// Set while the action's delta is checked: it may not leave
		public bool Failed;
		public UndoRefusalCause FailCause;
		public ElementKey[] FailElements;

		// A branch restore keeps the history from before it; it goes back whole when nothing was made or played since
		public object Saved;
		public long Epoch;

		public UndoPlayback(bool redo, string verb, bool unsent)
		{
			Redo = redo;
			Verb = verb;
			Unsent = unsent;
		}
	}

	// Actions and the authority's answers
	internal sealed partial class UndoSessionGuard
	{
		// What a delta of this mapper belongs to: an edit level, or an action
		private sealed class DeltaTag
		{
			public readonly UndoLevelInfo Level;
			public readonly UndoPlayback Playback;
			public readonly ElementKey[] Elements;

			public DeltaTag(UndoLevelInfo level, UndoPlayback playback, Delta delta)
			{
				Level = level;
				Playback = playback;
				Elements = new ElementKey[delta.Changes.Count];
				for(int i = 0; i < Elements.Length; i++) Elements[i] = delta.Changes[i].Key;
			}
		}

		private readonly Dictionary<long, DeltaTag> tags = new Dictionary<long, DeltaTag>();
		private readonly List<UndoPlayback> playbacks = new List<UndoPlayback>();
		private UndoPlayback action;
		private string verb;

		#region ================== An action

		internal UndoPlayback BeginAction(bool redo, string verb, bool unsent)
		{
			action = new UndoPlayback(redo, verb, unsent);
			return action;
		}

		// One level of the action played, recording its twin
		internal void Played(UndoPlayback p, UndoSnapshot origin, UndoSnapshot twin, UndoLevelPlace from)
		{
			p.Origins.Add(origin);
			p.Twins.Add(twin);
			p.From.Add(from);
		}

		// The action's delta is its twins': each holds what its own records changed, and the last one anything else
		private void SentByAction(Delta delta)
		{
			if(action.Unsent) return;
			action.Number = delta.Number;
			List<UndoLevelInfo> twins = new List<UndoLevelInfo>();
			foreach(UndoSnapshot t in action.Twins)
			{
				UndoLevelInfo info = Info(t);
				if(info == null || info.Gone) continue;
				info.Deltas.Add(delta.Number);
				info.Flushed = true;
				twins.Add(info);
			}
			foreach(Change c in delta.Changes)
			{
				bool held = twins.Count == 0;
				foreach(UndoLevelInfo info in twins)
					if(info.Changed.Contains(c.Key)) held = true;
				if(held) continue;
				UndoLevelInfo last = twins[twins.Count - 1];
				if(last.Wire.Add(c.Key)) changed.Add(c.Key, last);
			}
			tags.Add(delta.Number, new DeltaTag(null, action, delta));
		}

		// The two exact checks on what a playback changed: only elements a played level holds, and none another mapper wrote last
		public string CheckOutgoing(Delta delta)
		{
			if(left || action == null || action.Unsent) return null;
			HashSet<ElementKey> played = new HashSet<ElementKey>();
			foreach(UndoSnapshot o in action.Origins)
			{
				UndoLevelInfo info = Info(o);
				if(info == null) continue;
				foreach(ElementKey key in info.Changed.ToArray()) played.Add(key);
				foreach(ElementKey key in info.Wire.ToArray()) played.Add(key);
			}

			List<ElementKey> outside = new List<ElementKey>(), notmine = new List<ElementKey>();
			foreach(Change c in delta.Changes)
			{
				if(!played.Contains(c.Key))
				{
					outside.Add(c.Key);
				}
				else if(c.Kind != ChangeKind.Create)
				{
					TableEntry entry = Session.Expected.Get(c.Key);
					if(entry == null || entry.WriterPeer != Session.Peer) notmine.Add(c.Key);
				}
			}
			if(outside.Count == 0 && notmine.Count == 0)
			{
				// The authority holds the result to the same rule, against what it has accepted by then
				delta.OwnOnly = true;
				return null;
			}

			action.Failed = true;
			action.FailCause = outside.Count > 0 ? UndoRefusalCause.OutsideLevel : UndoRefusalCause.NotLastWriter;
			action.FailElements = (outside.Count > 0 ? outside : notmine).ToArray();
			return outside.Count > 0
				? "an undo or redo changed " + UndoReportText.Count(outside, false) + " no level it played holds"
				: "an undo or redo changed " + UndoReportText.Count(notmine, false) + " another mapper wrote last";
		}

		// An edit that never left counts as a refused delta of the level that recorded it. True when it was an undo or
		// redo's result, which the action reports once as its own refusal.
		public bool RefusedHere(ElementKey[] elements, bool ordinary)
		{
			if(left) return false;
			if(action != null)
			{
				if(action.Unsent) return false;
				if(!action.Failed)
				{
					action.Failed = true;
					action.FailCause = UndoRefusalCause.LocalCheck;
					action.FailElements = elements;
				}
				return true;
			}
			UndoLevelInfo info = ordinary ? Info(undo.RecordingLevel) : null;
			if(info != null && !info.Gone && !info.Void) VoidLevel(info);
			return false;
		}

		// The manager is done with the action, however it ended
		internal void ActionOver(UndoPlayback p)
		{
			if(action == p) action = null;
		}

		// Null when the action's result left, or changed nothing; otherwise why it must be taken back. Not reported yet.
		internal UndoRefusal Failure(UndoPlayback p, Exception thrown)
		{
			if(thrown == null && !p.Failed) return null;
			UndoRefusal r = new UndoRefusal();
			r.Cause = thrown != null ? UndoRefusalCause.Fault : p.FailCause;
			r.Thrown = thrown;
			r.Redo = p.Redo;
			r.Verb = p.Verb;
			r.TakenBack = true;
			r.Levels = new string[p.Origins.Count];
			for(int i = 0; i < r.Levels.Length; i++) r.Levels[i] = p.Origins[i].Description;
			// A throw stopped at the level played last; a refused result belongs to all of them
			r.Level = p.Origins.Count > 0 ? Info(p.Origins[thrown != null ? p.Origins.Count - 1 : 0]) : null;
			r.Elements = (thrown == null && p.FailElements != null) ? p.FailElements : new ElementKey[0];

			// The level that threw does not fit the map as it is, so it may be skipped; the next check judges it afresh
			if(thrown != null && r.Level != null && !p.Unsent)
			{
				r.Level.Missing = true;
				r.CanSkip = r.Level.CanSkip;
			}
			r.Sentence = r.Level != null ? UndoReportText.Refusal(r, null) : (p.Verb ?? (p.Redo ? "Redo" : "Undo")) + " refused: it could not be played back.";
			return r;
		}

		// With a refusal the manager has put the map and the history back, and the action is reported. Without one its
		// record waits for the answers.
		internal void EndAction(UndoPlayback p, UndoRefusal refusal, object saved, long epoch)
		{
			action = null;
			if(refusal != null)
			{
				if(reports != null) reports.UndoRefused(refusal);
				return;
			}
			if(p.Origins.Count == 0) return;
			if(p.Unsent)
			{
				Release(p);
				return;
			}
			p.Saved = saved;
			p.Epoch = epoch;
			playbacks.Add(p);
			TryFinish(p);
		}

		// A cancelled edit whose playback failed: the map is back at the session's state, which never held the edit
		internal void Lost(IList<UndoSnapshot> levels)
		{
			foreach(UndoSnapshot s in levels)
			{
				UndoLevelInfo info = Info(s);
				if(info != null && !info.Void) VoidLevel(info);
			}
		}

		// The manager dropped the discarded branch for a reason the mapper did not ask for
		internal void StashDropped(IList<UndoSnapshot> levels)
		{
			List<UndoLevelInfo> infos = new List<UndoLevelInfo>();
			foreach(UndoSnapshot s in levels)
				if(s.Session != null) infos.Add(s.Session);
			if(infos.Count > 0) Notice(infos, new ElementKey[0], n => n.Stash = true, "The discarded changes can no longer be restored.");
		}

		private bool Held(UndoSnapshot level)
		{
			if(action != null && action.Origins.Contains(level)) return true;
			foreach(UndoPlayback p in playbacks)
				if(p.Origins.Contains(level)) return true;
			return false;
		}

		// The record ends: nothing can bring its levels back any more
		private void Release(UndoPlayback p)
		{
			playbacks.Remove(p);
			foreach(UndoSnapshot o in p.Origins) o.Dispose();
			p.Saved = null;
		}

		// A record lives until its own delta and every delta of the levels it played are answered, and those of the
		// levels they were recorded from: a refused edit voids every level that descends from it through the records
		private void TryFinish(UndoPlayback p)
		{
			if(p.Number != 0 && !p.Answered) return;
			foreach(UndoSnapshot o in p.Origins)
			{
				for(UndoLevelInfo info = Info(o); info != null; info = Info(info.Origin))
					if(!info.Void && info.Deltas.Count > 0) return;
			}
			Release(p);
		}

		private void DropPlaybacks()
		{
			foreach(UndoPlayback p in playbacks.ToArray()) Release(p);
			tags.Clear();
			action = null;
		}

		#endregion

		#region ================== Answers

		public void Answered(long number, bool accepted)
		{
			DeltaTag tag;
			if(left || !tags.TryGetValue(number, out tag)) return;
			tags.Remove(number);
			if(tag.Level != null) AnsweredLevel(tag.Level, number, tag.Elements, accepted);
			else AnsweredAction(tag.Playback, number, accepted);
			foreach(UndoPlayback p in playbacks.ToArray()) TryFinish(p);
		}

		private void AnsweredLevel(UndoLevelInfo info, long number, ElementKey[] elements, bool accepted)
		{
			info.Deltas.Remove(number);
			if(!accepted)
			{
				if(!info.Void) VoidLevel(info);
			}
			else if(!info.Void)
			{
				foreach(ElementKey key in elements)
					if(!info.Accepted.Contains(key)) info.Accepted.Add(key);
			}
			else
			{
				// A later delta of a level that is void already stood after all, and nothing is left to undo it
				Kept(info, elements, Older(info), false);
				Notice(new[] { info }, elements, n => n.Void = true, "Changes of " + info.Description + " stay in the map and can no longer be undone.");
			}
		}

		// The undo levels older than this one
		private List<UndoSnapshot> Older(UndoLevelInfo info)
		{
			List<UndoSnapshot> older = new List<UndoSnapshot>();
			foreach(UndoSnapshot s in undo.GetUndoList())
				if(s.Session != null && s.Session.Stamp < info.Stamp) older.Add(s);
			return older;
		}

		// A delta of an edit level was refused. The level leaves; what was accepted of it earlier stays in the map as kept changes.
		private void VoidLevel(UndoLevelInfo info)
		{
			List<UndoLevelInfo> gone = new List<UndoLevelInfo>();
			List<UndoSnapshot> older = Older(info);
			MakeVoid(info, gone);
			ElementKey[] kept = info.Accepted.ToArray();
			if(kept.Length > 0) Kept(info, kept, older, false);

			// A level that had left already, with nothing kept of it, is no news
			if(gone.Count == 0 && kept.Length == 0) return;
			Notice(gone, kept, n => n.Void = true, kept.Length > 0
				? info.Description + " was refused in part: what was accepted of it stays in the map and can no longer be undone."
				: info.Description + " was refused and left the undo history.");
		}

		// The level's edits are not in the map, so it leaves wherever it is, and so does every level recorded from it
		private void MakeVoid(UndoLevelInfo info, List<UndoLevelInfo> gone)
		{
			if(info.Void) return;
			info.Void = true;

			// A level a withdraw discarded already is no news
			if(!info.Gone) gone.Add(info);
			bool held = Held(info.Level);
			if(!held && !info.Gone) undo.RemoveLevel(info.Level);

			foreach(UndoPlayback p in playbacks.ToArray())
			{
				for(int i = 0; i < p.Origins.Count; i++)
				{
					UndoLevelInfo twin = (p.Origins[i] == info.Level) ? Info(p.Twins[i]) : null;
					if(twin != null) MakeVoid(twin, gone);
				}
			}

			// A level a record holds stays with it until the record ends
			if(!held) info.Level.Dispose();
		}

		private void AnsweredAction(UndoPlayback p, long number, bool accepted)
		{
			p.Answered = true;
			foreach(UndoSnapshot t in p.Twins)
			{
				UndoLevelInfo info = Info(t);
				if(info != null) info.Deltas.Remove(number);
			}
			if(!accepted) RejectAction(p);
		}

		// The authority refused what an action changed; the map is back already. Its twins are void, and each level it
		// played that is not void itself returns to its stack.
		private void RejectAction(UndoPlayback p)
		{
			playbacks.Remove(p);
			List<UndoLevelInfo> gone = new List<UndoLevelInfo>(), back = new List<UndoLevelInfo>(), order = new List<UndoLevelInfo>();
			HashSet<UndoLevelInfo> own = new HashSet<UndoLevelInfo>();
			foreach(UndoSnapshot t in p.Twins)
				if(Info(t) != null) own.Add(Info(t));

			if(p.Saved != null && undo.RestoreSaved(p.Saved, p.Epoch, s => s.Session == null || s.Session.Void))
			{
				// Nothing was made or played since the restore, so the history is whole again and the twins went with it
				foreach(UndoLevelInfo twin in own) twin.Void = true;
				List<UndoLevelInfo> dropped = new List<UndoLevelInfo>();
				foreach(UndoSnapshot o in p.Origins)
				{
					// A branch that lost a level to a refusal went as a whole
					if(o.Session.Void) o.Dispose();
					else if(o.IsDisposed) dropped.Add(o.Session);
					else back.Add(o.Session);
				}
				if(dropped.Count > 0) Notice(dropped, new ElementKey[0], n => n.Stash = true, "The discarded changes can no longer be restored.");
			}
			else
			{
				foreach(UndoLevelInfo twin in own) MakeVoid(twin, gone);
				List<UndoSnapshot> left = new List<UndoSnapshot>();
				for(int i = 0; i < p.Origins.Count; i++)
				{
					UndoSnapshot o = p.Origins[i];
					if(o.Session.Void)
					{
						o.Dispose();
					}
					else if(p.From[i] == UndoLevelPlace.Branch || !undo.ReturnLevel(o, p.From[i] == UndoLevelPlace.Redo, left))
					{
						// A branch level has no branch to go back to; a redo level cannot follow a newer edit
						left.Add(o);
					}
					else
					{
						back.Add(o.Session);
					}
				}
				foreach(UndoSnapshot s in left)
				{
					order.Add(s.Session);
					s.Dispose();
				}
			}
			p.Saved = null;

			// Levels recorded from the twins by later actions went with them. One whose change is back on a stack through
			// the level it came from is not reported as gone.
			gone.RemoveAll(g => own.Contains(g) || back.Exists(b => b.Stamp == g.Stamp));
			if(gone.Count > 0)
				Notice(gone, new ElementKey[0], n => n.Void = true, gone.Count == 1 ? gone[0].Description + " left the undo history: it followed a change that was refused." : gone.Count + " changes left the undo history: they followed a change that was refused.");
			if(order.Count > 0)
				Notice(order, new ElementKey[0], n => n.Order = true, order.Count == 1 ? order[0].Description + " can no longer be redone after the refusal." : order.Count + " undone changes can no longer be redone after the refusal.");
			if(back.Count == 0) return;

			UndoLevelInfo at = back[0];
			foreach(UndoLevelInfo info in back)
				if(info.Block != null) { at = info; break; }
			UndoRefusal r = new UndoRefusal();
			r.Cause = UndoRefusalCause.Rejected;
			r.Redo = p.Redo;
			r.Verb = p.Verb;
			r.TakenBack = true;
			r.Levels = new string[back.Count];
			for(int i = 0; i < r.Levels.Length; i++) r.Levels[i] = back[i].Description;
			r.Level = at;
			r.Elements = at.Block != null ? at.Block.Elements.ToArray() : new ElementKey[0];
			if(at.Block != null)
			{
				r.Rule = at.Block.Rule;
				r.Peer = at.Block.Peer;
			}
			r.CanSkip = at.CanSkip;
			r.Sentence = UndoReportText.Refusal(r, at.Block);
			undo.SessionStatus(r.Sentence);
			if(reports != null) reports.UndoRefused(r);
		}

		#endregion
	}
}
