using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Map;
using System.Reflection;

namespace Builder.Tests
{
	// The undo side of a simulated session: every mapper's own history, the actions on it, the sweep and the oracles that judge them
	internal sealed partial class CollabSim
	{
		// What the next playback of a level does to one element, as the test saw it
		private sealed class Move
		{
			public ulong From, To;

			// A write no level holds came between the level's own edits of the element, so what its playback leaves is not modelled
			public bool Mixed;
		}

		// A level's moves from before an action played it, kept until the action's delta is answered
		private sealed class SavedMoves
		{
			public long Number, Stamp;
			public Dictionary<ElementKey, Move>? Old;
		}

		// One accepted change, for the questions "who wrote this" and "by when"
		private sealed class Write
		{
			public long Seq;
			public int Peer;
			public Change Change = null!;
		}

		private const int UndoSide = 1, RedoSide = 2, BranchSide = 3;
		private static readonly string[] SideNames = { "", "undo", "redo", "branch" };
		private static readonly FieldInfo BranchField = typeof(UndoManager).GetField("branch", BindingFlags.Instance | BindingFlags.NonPublic)!;

		private readonly bool undoing;
		private readonly Dictionary<ElementKey, List<Write>> writes = new Dictionary<ElementKey, List<Write>>();

		private sealed partial class Peer : IUndoSessionSink, ISessionHistory
		{
			public UndoSessionGuard Guard = null!;
			public readonly List<UndoRefusal> Refusals = new List<UndoRefusal>();
			public readonly List<LevelNotice> Notices = new List<LevelNotice>();

			// What each delta carried and what the test filed it under: an edit level's stamp, or the stamps an action played
			public readonly Dictionary<long, List<ElementKey>> DeltaKeys = new Dictionary<long, List<ElementKey>>();
			public readonly Dictionary<long, long> LevelOf = new Dictionary<long, long>();
			public readonly Dictionary<long, long[]> ActionOf = new Dictionary<long, long[]>();
			public readonly HashSet<long> Flushed = new HashSet<long>();
			public bool Ordinary;

			// Elements this mapper's own irregular events touched: edits no level holds, refused deltas, kept changes, suspended deltas
			public readonly HashSet<ElementKey> Touched = new HashSet<ElementKey>();
			public readonly HashSet<ElementKey> KeptNoticed = new HashSet<ElementKey>();

			// Stamps by where they sit, as of the last check
			public Dictionary<long, int> Live = new Dictionary<long, int>();
			public readonly HashSet<long> EverLive = new HashSet<long>(), Dead = new HashSet<long>(), MustDie = new HashSet<long>();

			// Dead by a skip alone: the level skipped was recorded by an undo or redo, and the level that one played returns if it is rejected
			public readonly HashSet<long> SkippedOnly = new HashSet<long>();
			public long MaxStamp;

			// What the mapper had heard when a level was first seen: no write before that can have blocked it
			public readonly Dictionary<long, long> SeenAt = new Dictionary<long, long>();

			// Levels made inside a call that may also end them there: a refused withdraw or rollback brings one back unseen
			public readonly HashSet<long> Born = new HashSet<long>();
			public readonly HashSet<UndoSnapshot> Walked = new HashSet<UndoSnapshot>();

			public readonly Dictionary<long, Dictionary<ElementKey, Move>> Moves = new Dictionary<long, Dictionary<ElementKey, Move>>();
			public readonly List<SavedMoves> Saved = new List<SavedMoves>();

			// The history action in hand
			public bool Playing, UnsentAction, LastRefused;
			public readonly List<long> Played = new List<long>();
			public Dictionary<ElementKey, ulong>? Carried;
			public long ActionNumber;
			public int DrainRejectedActions;

			public UndoManager Undo { get { return Stand.Undo!; } }
			public void UndoRefused(UndoRefusal refusal) { Refusals.Add(refusal); }
			public void LevelsLeft(LevelNotice notice) { Notices.Add(notice); }

			// The session's calls into the history pass through here untouched, so the test hears what the wire did without asking the guard
			public void BeginWrite() { Guard.BeginWrite(); }
			public void EndWrite() { Guard.EndWrite(); }
			public void RemoteApplied(Delta delta) { Guard.RemoteApplied(delta); }
			public string CheckOutgoing(Delta delta) { return Guard.CheckOutgoing(delta); }
			void ISessionHistory.Sent(Delta delta, bool ordinary) { Ordinary = ordinary; Guard.Sent(delta, ordinary); }
			public bool RefusedHere(ElementKey[] elements, bool ordinary) { Sim.RefusedHere(this, ordinary); return Guard.RefusedHere(elements, ordinary); }
			void ISessionHistory.Answered(long number, bool accepted) { Sim.HistoryAnswered(this, number, accepted); Guard.Answered(number, accepted); }
		}

		#region ================== Joining and the wire

		private void JoinWithUndo(Peer p, int n, ImageLimits limits)
		{
			Peer mine = p;
			p.Guard = UndoSessionGuard.Join(p.Undo, p.Map, p.Registry, n, start, limits, p, d => Sent(mine, d), p.Stand.Refresh, p);
			p.Session = p.Guard.Session;
			CollabTest.Set(p.Session, "history", p);
			p.Undo.PlaybackProbe = delegate(UndoSnapshot level)
			{
				mine.Playing = true;
				if(level.Session != null) mine.Played.Add(level.Session.Stamp);
			};
		}

		private static long StampOf(UndoSnapshot? level) { return (level != null && level.Session != null) ? level.Session.Stamp : 0; }

		// True when a playback sent the delta: it carries what the levels held, not what an edit of the mapper just did
		private bool SentInHistory(Peer p, Delta d)
		{
			List<ElementKey> keys = d.Changes.Select(c => c.Key).ToList();
			p.DeltaKeys[d.Number] = keys;
			if(!p.Playing)
			{
				long stamp = p.Ordinary ? StampOf(p.Undo.RecordingLevel) : 0;
				if(stamp != 0)
				{
					p.LevelOf[d.Number] = stamp;
					p.Flushed.Add(stamp);
				}
				else p.Touched.UnionWith(keys);
				return false;
			}

			// An unmarked write the flush before the playback had to take back is no open intent any more
			foreach(RefusedEdit r in p.Reports)
				foreach(ElementKey key in r.Elements) p.Open.Remove(key);

			if(p.Carried == null) p.Carried = new Dictionary<ElementKey, ulong>();
			foreach(Change c in d.Changes)
			{
				if(p.UnsentAction) p.Open.Remove(c.Key);
				else if(p.Open.ContainsKey(c.Key))
					throw new SimFailure("action ledger", "peer " + p.Number + " delta " + d.Number + ": an undo or redo carried " + c.Key + " over a write of this mapper that was never sent");
				p.Carried[c.Key] = PublicState.PrintOf(p.Registry.Find(c.Type, c.Id), p.Registry);
				if(!p.UnsentAction && c.Kind == ChangeKind.Create) Counters.Values[SimCounters.Revived]++;
			}
			if(p.UnsentAction) p.Touched.UnionWith(keys);
			else
			{
				p.ActionOf[d.Number] = p.Played.ToArray();
				p.ActionNumber = d.Number;
			}
			return true;
		}

		// An edit refused where it was made takes the level that recorded it out of the history
		private void RefusedHere(Peer p, bool ordinary)
		{
			if(!ordinary || p.Playing) return;
			long stamp = StampOf(p.Undo.RecordingLevel);
			if(stamp == 0) return;
			p.MustDie.Add(stamp);
			Orphaned(p, stamp);
		}

		// What a level's deltas carried stays in the map, or waits for its answer, with no level to hold it once the level is void
		private static void Orphaned(Peer p, long stamp)
		{
			foreach(KeyValuePair<long, long> tag in p.LevelOf)
				if(tag.Value == stamp) p.Touched.UnionWith(p.DeltaKeys[tag.Key]);
		}

		private void HistoryAnswered(Peer p, long number, bool accepted)
		{
			long stamp;
			long[]? stamps;
			if(!accepted)
			{
				List<ElementKey>? keys;
				if(p.DeltaKeys.TryGetValue(number, out keys)) p.Touched.UnionWith(keys);
				if(p.LevelOf.TryGetValue(number, out stamp))
				{
					p.MustDie.Add(stamp);
					Orphaned(p, stamp);
				}
			}
			if(!p.ActionOf.TryGetValue(number, out stamps)) return;
			if(accepted)
			{
				p.Saved.RemoveAll(s => s.Number == number);
				return;
			}

			// The levels it played are back as they were; what later actions made of them is gone with it
			p.DrainRejectedActions++;
			foreach(long played in stamps)
				if(p.SkippedOnly.Remove(played)) p.Dead.Remove(played);
			foreach(SavedMoves s in p.Saved.Where(s => s.Number == number).ToList())
			{
				if(s.Old != null) p.Moves[s.Stamp] = s.Old; else p.Moves.Remove(s.Stamp);
				p.Saved.Remove(s);
			}
			if(p.Saved.RemoveAll(s => s.Number > number && Array.IndexOf(stamps, s.Stamp) >= 0) > 0) Counters.Values[SimCounters.Cascades]++;
		}

		private void Accepted(Delta d, long seq)
		{
			foreach(Change c in d.Changes)
			{
				List<Write>? list;
				if(!writes.TryGetValue(c.Key, out list)) writes.Add(c.Key, list = new List<Write>());
				list.Add(new Write { Seq = seq, Peer = d.Peer, Change = c });
			}
		}

		private Write? WroteBy(Peer p, ElementKey key, int by)
		{
			List<Write>? list;
			if(!writes.TryGetValue(key, out list)) return null;
			return list.LastOrDefault(w => w.Seq <= p.Session.LastSeq && (by != 0 ? w.Peer == by : w.Peer != p.Number));
		}

		private bool HasCause(Peer p, ElementKey key) { return p.Touched.Contains(key) || WroteBy(p, key, 0) != null; }

		#endregion

		#region ================== Edits and history actions

		private Dictionary<ElementKey, Move> MovesOf(Peer p, long stamp)
		{
			Dictionary<ElementKey, Move>? rec;
			if(!p.Moves.TryGetValue(stamp, out rec)) p.Moves.Add(stamp, rec = new Dictionary<ElementKey, Move>());
			return rec;
		}

		// One element an edit changed, filed under the level that recorded it
		private void Recorded(Peer p, ElementKey key, ulong before, ulong after, bool held)
		{
			long stamp = held ? StampOf(p.Undo.RecordingLevel) : 0;
			if(stamp == 0)
			{
				p.Touched.Add(key);
				Dictionary<ElementKey, Move>? open;
				Move? mixed;
				if(p.Moves.TryGetValue(StampOf(p.Undo.RecordingLevel), out open) && open.TryGetValue(key, out mixed)) mixed.Mixed = true;
				return;
			}
			Dictionary<ElementKey, Move> rec = MovesOf(p, stamp);
			Move? m;
			if(rec.TryGetValue(key, out m)) m.From = after;
			else rec.Add(key, new Move { From = after, To = before });
		}

		private void NewLevel(Peer p)
		{
			string description = "edit " + editnumber;
			if(rng.Below(5) == 0) p.Undo.CreateUndo(description, this, 1 + rng.Below(2), 0);
			else p.Undo.CreateUndo(description);
			AfterFlush(p, false);
		}

		private void ActUndoing(Peer p)
		{
			if(rng.Below(100) >= 30)
			{
				PlainEdit(p);
				return;
			}
			int roll = rng.Below(100);
			if(roll < 32) UndoRedo(p, false, 1, true);
			else if(roll < 42) UndoRedo(p, false, 2 + rng.Below(3), true);
			else if(roll < 62) UndoRedo(p, true, 1, true);
			else if(roll < 70) UndoRedo(p, true, 2 + rng.Below(3), true);
			else if(roll < 80) WithdrawAtOnce(p);
			else if(roll < 92) CompoundRun(p);
			else RestoreBranch(p);
		}

		private void PlainEdit(Peer p)
		{
			if(rng.Below(4) != 0) NewLevel(p);
			RandomEdit(p, false);
		}

		private static Dictionary<ElementKey, Intent> CopyIntents(Peer p)
		{
			Dictionary<ElementKey, Intent> copy = new Dictionary<ElementKey, Intent>();
			foreach(KeyValuePair<ElementKey, Intent> open in p.Open)
				copy.Add(open.Key, new Intent { Before = open.Value.Before, After = open.Value.After, Edit = open.Value.Edit });
			return copy;
		}

		private void ActionStart(Peer p, bool unsent)
		{
			if(p.Refusals.Count > 0) throw new SimFailure("U5", "peer " + p.Number + ": an undo was refused outside any action: " + p.Refusals[0].Sentence);
			p.Playing = false;
			p.UnsentAction = unsent;
			p.Played.Clear();
			p.Carried = null;
			p.ActionNumber = 0;
		}

		private void Call(Peer p, string what, Action action)
		{
			try
			{
				action();
			}
			catch(SimFailure)
			{
				throw;
			}
			catch(Exception ex)
			{
				throw new SimFailure("U2", "peer " + p.Number + ": an exception left " + what + ": " + Frames(ex));
			}
		}

		// An exception with the top of its stack, on one line
		private static string Frames(Exception ex)
		{
			IEnumerable<string> frames = (ex.StackTrace ?? "").Split('\n').Take(8).Select(f => f.Trim().Split(new[] { " [0x" }, StringSplitOptions.None)[0]);
			return ex.GetType().Name + ": " + ex.Message + " < " + string.Join(" < ", frames);
		}

		// Judges one history action against the map from before it. Returns the refusal, or null when it played or had nothing to play.
		private UndoRefusal? ActionEnd(Peer p, string what, Dictionary<ElementKey, ulong> before, Dictionary<ElementKey, Intent> intents, bool mustplay)
		{
			HashSet<ElementKey> putback = new HashSet<ElementKey>();
			foreach(RefusedEdit r in p.Reports)
			{
				if(r.Cause != RefusalCause.LocalCheck) throw new SimFailure("delta ledger", "peer " + p.Number + " heard of a rejection during " + what);
				Counters.Values[SimCounters.LocalRefusals]++;
				foreach(ElementKey key in r.Elements) { putback.Add(key); p.Touched.Add(key); }
			}
			p.Reports.Clear();

			if(p.Refusals.Count > 1) throw new SimFailure("U5", "peer " + p.Number + ": " + what + " was refused " + p.Refusals.Count + " times");
			UndoRefusal? refusal = p.Refusals.Count == 1 ? p.Refusals[0] : null;
			p.Refusals.Clear();
			bool unsent = p.UnsentAction, playing = p.Playing;
			p.Playing = false;
			p.UnsentAction = false;
			p.LastRefused = refusal != null;
			if(refusal != null && refusal.TakenBack != playing)
				throw new SimFailure("U5", "peer " + p.Number + ": " + what + " " + (playing ? "played and was refused as if it had not" : "never played and was reported as taken back") + ": " + refusal.Sentence);
			if(refusal == null && !playing && mustplay)
				throw new SimFailure("U5", "peer " + p.Number + ": " + what + " did nothing and reported nothing");

			p.Stand.Refresh();
			Dictionary<ElementKey, ulong> now = Read(p).Prints;
			HashSet<ElementKey> all = new HashSet<ElementKey>(before.Keys);
			all.UnionWith(now.Keys);
			foreach(ElementKey key in all)
			{
				ulong was, print, carried;
				before.TryGetValue(key, out was);
				now.TryGetValue(key, out print);
				if(was == print || putback.Contains(key)) continue;
				Intent? intent;
				p.Open.TryGetValue(key, out intent);
				if(refusal == null && playing)
				{
					if(p.Carried != null && p.Carried.TryGetValue(key, out carried))
					{
						if(carried != print) throw new SimFailure("action ledger", "peer " + p.Number + ": " + what + " sent " + key + " in a state that is not the one it left");
						continue;
					}

					// What a cancelled edit wrote past the hooks stays as that edit's open intent
					if(unsent && intent != null && intent.After == print) continue;

					// Or it wrote an older unsent write back to the session's state, which closed that intent
					Intent? old;
					if(unsent && intent == null && intents.TryGetValue(key, out old) && old.Before == print) continue;
					throw new SimFailure("action ledger", "peer " + p.Number + ": " + what + " changed " + key + " and no delta carried it (now "
						+ PublicState.TextOf(p.Registry.Find(key.Type, key.Id), p.Registry) + (intent == null ? ", no open write" : print == intent.Before ? ", as before its open write" : ", not as its open write left it")
						+ (unsent ? ", unsent" : "") + ")");
				}

				// Refused, or nothing to play: only an unsent write may have gone, back to the session's state, and a refusal names it
				bool named = refusal == null || unsent || refusal.Cause == UndoRefusalCause.Fault || refusal.Elements.Contains(key);
				if(intent != null && print == intent.Before && named) continue;
				if(refusal == null && intent != null && print == intent.After) continue;
				throw new SimFailure("U2", "peer " + p.Number + ": " + what + (refusal != null ? " was refused and" : " played nothing and") + " left " + key + " changed");
			}

			// A cancelled edit that played back whole leaves the intents as they stood before it
			if(refusal == null && playing && unsent)
			{
				foreach(ElementKey key in p.Open.Keys.ToList())
				{
					ulong was, print;
					before.TryGetValue(key, out was);
					now.TryGetValue(key, out print);
					if(was != print) continue;
					Intent? old;
					if(intents.TryGetValue(key, out old)) p.Open[key] = old; else p.Open.Remove(key);
				}
			}
			foreach(ElementKey key in p.Open.Keys.ToList())
			{
				ulong print;
				now.TryGetValue(key, out print);
				if(putback.Contains(key) || print == p.Open[key].Before) p.Open.Remove(key);
			}

			if(refusal == null && playing) JudgePlayback(p, what, before, now);
			p.Prints = now;
			if(refusal != null)
			{
				Note("peer " + p.Number + " " + what + " refused: " + refusal.Sentence + (refusal.Thrown != null ? " [" + Frames(refusal.Thrown) + "]" : ""));
				JudgeRefusal(p, refusal, false);
				if(refusal.TakenBack) Counters.Values[SimCounters.Reverted]++;
			}
			else Note("peer " + p.Number + " " + what + (playing ? " played " + p.Played.Count + " levels" : " had nothing to play"));
			return refusal;
		}

		// U3: every element a played level held in the state it left came out in the state it had found
		private void JudgePlayback(Peer p, string what, Dictionary<ElementKey, ulong> before, Dictionary<ElementKey, ulong> now)
		{
			List<long> played = p.Played.Distinct().ToList();
			Dictionary<long, Dictionary<ElementKey, Move>> next = new Dictionary<long, Dictionary<ElementKey, Move>>();
			HashSet<ElementKey> keys = new HashSet<ElementKey>();
			foreach(long stamp in played)
			{
				next[stamp] = new Dictionary<ElementKey, Move>();
				Dictionary<ElementKey, Move>? rec;
				if(p.Moves.TryGetValue(stamp, out rec)) keys.UnionWith(rec.Keys);
			}

			foreach(ElementKey key in keys)
			{
				ulong cur, print;
				before.TryGetValue(key, out cur);
				now.TryGetValue(key, out print);
				bool known = true;
				List<KeyValuePair<long, Move>> matched = new List<KeyValuePair<long, Move>>();
				foreach(long stamp in played)
				{
					Dictionary<ElementKey, Move>? rec;
					Move? m;
					if(!p.Moves.TryGetValue(stamp, out rec) || !rec.TryGetValue(key, out m)) continue;
					if(known && !m.Mixed && cur == m.From)
					{
						cur = m.To;
						matched.Add(new KeyValuePair<long, Move>(stamp, m));
					}
					else known = false;
				}
				if(!known || matched.Count == 0) continue;
				if(print != cur)
					throw new SimFailure("U3", "peer " + p.Number + ": " + what + " left " + key + " as " + PublicState.TextOf(p.Registry.Find(key.Type, key.Id), p.Registry) + ", not as its level had found it");
				Counters.Values[SimCounters.U3Checked]++;
				foreach(KeyValuePair<long, Move> m in matched) next[m.Key][key] = new Move { From = m.Value.To, To = m.Value.From };
			}

			// The level recorded from a single playback puts back exactly what that playback found
			if(played.Count == 1)
			{
				Dictionary<ElementKey, Move> rec = next[played[0]];
				rec.Clear();
				HashSet<ElementKey> all = new HashSet<ElementKey>(before.Keys);
				all.UnionWith(now.Keys);
				foreach(ElementKey key in all)
				{
					ulong was, print;
					before.TryGetValue(key, out was);
					now.TryGetValue(key, out print);
					if(was != print) rec[key] = new Move { From = print, To = was };
				}
			}

			foreach(long stamp in played)
			{
				Dictionary<ElementKey, Move>? old;
				p.Moves.TryGetValue(stamp, out old);
				if(p.ActionNumber != 0) p.Saved.Add(new SavedMoves { Number = p.ActionNumber, Stamp = stamp, Old = old });
				p.Moves[stamp] = next[stamp];
			}
		}

		private UndoRefusal? UndoRedo(Peer p, bool redo, int levels, bool mayskip)
		{
			if((redo ? p.Undo.NextRedo : p.Undo.NextUndo) == null)
			{
				if(mayskip) PlainEdit(p);
				return null;
			}

			// The undo list never offers more levels than it holds; asked for more, the manager leaves the last twin on its stack twice
			levels = Math.Min(levels, (redo ? p.Undo.GetRedoList() : p.Undo.GetUndoList()).Count);
			Boundary(p, false);
			Dictionary<ElementKey, ulong> before = p.Prints;
			string what = (redo ? "redo of " : "undo of ") + levels + " [" + editnumber + "]";
			ActionStart(p, false);
			Call(p, what, delegate { if(redo) p.Undo.PerformRedo(levels); else p.Undo.PerformUndo(levels); });
			int played = p.Played.Count;
			UndoRefusal? refusal = ActionEnd(p, what, before, new Dictionary<ElementKey, Intent>(), true);
			if(refusal == null)
			{
				Counters.Values[redo ? SimCounters.RedosPlayed : SimCounters.UndosPlayed]++;
				if(!redo && played > 1) Counters.Values[SimCounters.MultiUndos]++;
			}
			else if(mayskip && refusal.CanSkip && rng.Below(2) == 0) Skip(p, refusal);
			return refusal;
		}

		private bool Skip(Peer p, UndoRefusal refusal)
		{
			if(refusal.Level == null || !p.Undo.SkipLevel(refusal.Level.Level)) return false;
			AfterFlush(p, false);
			Counters.Values[SimCounters.Skips]++;
			Note("peer " + p.Number + " skips " + refusal.Level.Description);
			return true;
		}

		// An edit cancelled straight away, as a dialog's Cancel does; half the time the wire saw it first
		private void WithdrawAtOnce(Peer p)
		{
			Boundary(p, false);
			Dictionary<ElementKey, ulong> before = p.Prints;
			Dictionary<ElementKey, Intent> intents = CopyIntents(p);
			p.Undo.CreateUndo("cancelled " + editnumber);
			AfterFlush(p, false);
			UndoSnapshot? level = p.Undo.RecordingLevel;
			long stamp = StampOf(level);
			if(stamp != 0) p.Born.Add(stamp);
			RandomEdit(p, true);

			// Refused where it was made: its level left with it
			if(stamp == 0 || p.Undo.RecordingLevel != level) return;
			if(rng.Below(2) == 0)
			{
				Boundary(p, false);
				before = p.Prints;
				intents = CopyIntents(p);
			}
			bool unsent = !p.Flushed.Contains(stamp);
			string what = "withdraw [" + editnumber + "]";
			ActionStart(p, unsent);
			Call(p, what, delegate { p.Undo.WithdrawUndo(); });
			if(ActionEnd(p, what, before, intents, true) == null) Counters.Values[unsent ? SimCounters.WithdrawsUnsent : SimCounters.WithdrawsSent]++;
		}

		// A macro's run: several edits in one level, kept or rolled back
		private void CompoundRun(Peer p)
		{
			Boundary(p, false);
			Dictionary<ElementKey, ulong> before = p.Prints;
			Dictionary<ElementKey, Intent> intents = CopyIntents(p);
			p.Undo.BeginCompound("run " + editnumber);
			AfterFlush(p, false);
			UndoSnapshot? level = p.Undo.RecordingLevel;
			long stamp = StampOf(level);
			if(stamp != 0) p.Born.Add(stamp);
			int steps = 2 + rng.Below(2);
			for(int i = 0; i < steps; i++)
			{
				p.Undo.CreateUndo("step " + i);
				RandomEdit(p, true);
			}

			if(rng.Below(2) == 0)
			{
				p.Undo.EndCompound();
				AfterFlush(p, false);
				return;
			}

			if(p.Undo.RecordingLevel == level && stamp != 0 && rng.Below(2) == 0)
			{
				Boundary(p, false);
				before = p.Prints;
				intents = CopyIntents(p);
			}
			string what = "rollback [" + editnumber + "]";
			ActionStart(p, !p.Flushed.Contains(stamp));
			Call(p, what, delegate { p.Undo.RollbackCompound(); });
			ActionEnd(p, what, before, intents, false);
		}

		private void RestoreBranch(Peer p)
		{
			if(!p.Undo.HasDiscardedBranch)
			{
				PlainEdit(p);
				return;
			}
			Boundary(p, false);
			Dictionary<ElementKey, ulong> before = p.Prints;
			string what = "branch restore [" + editnumber + "]";
			ActionStart(p, false);
			Call(p, what, delegate { p.Undo.RestoreDiscardedBranch(); });
			bool played = p.Played.Count > 0;
			if(ActionEnd(p, what, before, new Dictionary<ElementKey, Intent>(), false) == null && played) Counters.Values[SimCounters.BranchRestores]++;
		}

		// After the session came to rest: every mapper in turn undoes all it can, then redoes all it can
		private void Sweep()
		{
			foreach(Peer p in peers)
			{
				for(int side = 0; side < 2; side++)
				{
					using(p.Stand.Enter())
					{
						for(int i = 0; i < 5000; i++)
						{
							if((side == 1 ? p.Undo.NextRedo : p.Undo.NextUndo) == null) break;
							events++;
							UndoRefusal? refusal = UndoRedo(p, side == 1, 1, false);
							bool stuck = refusal != null && (!refusal.CanSkip || !Skip(p, refusal));
							CheckHistory(p, false, 0);
							if(stuck) break;
						}
					}
					Quiesce();
				}
			}
		}

		#endregion

		#region ================== Oracles

		// U5 and U6: a refusal names the mapper and the elements that caused it, and they did
		private void JudgeRefusal(Peer p, UndoRefusal r, bool drain)
		{
			string who = "peer " + p.Number + ": \"" + r.Sentence + "\" ";
			HashSet<ElementKey> own = r.Level != null ? LevelKeys(p, r.Level) : new HashSet<ElementKey>();
			switch(r.Cause)
			{
				case UndoRefusalCause.Rejected:
					if(!drain) throw new SimFailure("U5", who + "was reported with no answer in hand");
					if(r.Peer == 0) { Counters.Values[SimCounters.UndoRejectedPlayable]++; break; }
					Counters.Values[SimCounters.UndoRejectedBlocked]++;

					// A level that was out with its action when a newer one left its changes behind comes back blocked by them
					if(r.Peer == p.Number) goto case UndoRefusalCause.Kept;
					goto case UndoRefusalCause.Blocked;

				case UndoRefusalCause.Blocked:
					if(r.Cause == UndoRefusalCause.Blocked) Counters.Values[SimCounters.RefusedBlocked]++;
					if(r.Peer == p.Number || r.Peer < 1 || r.Peer > peers.Count || r.Elements.Length == 0) throw new SimFailure("U5", who + "names no other mapper's elements");
					foreach(ElementKey key in r.Elements)
					{
						Write? w = WroteBy(p, key, r.Peer);
						if(w == null) throw new SimFailure("U5", who + "names " + key + ", which mapper " + r.Peer + " never wrote");
						if(r.Rule != BlockRule.Attached)
						{
							if(!own.Contains(key)) throw new SimFailure("U6", who + "names " + key + ", which is none of the level's elements");
							continue;
						}

						// The block is from the write that attached it; that mapper may have moved or removed the element since
						bool attached = false;
						long first;
						p.SeenAt.TryGetValue(r.Level.Stamp, out first);
						foreach(Write write in writes[key])
						{
							RecordHeader h;
							Hash128 hash;
							if(write.Seq <= first || write.Seq > p.Session.LastSeq || write.Peer != r.Peer || write.Change.Kind == ChangeKind.Remove || write.Change.HeaderError(out h, out hash) != null) continue;
							attached |= own.Contains(new ElementKey(RecordType.Vertex, h.Start)) || own.Contains(new ElementKey(RecordType.Vertex, h.End))
								|| own.Contains(new ElementKey(RecordType.Sidedef, h.Front)) || own.Contains(new ElementKey(RecordType.Sidedef, h.Back))
								|| own.Contains(new ElementKey(RecordType.Sector, h.Sector));
						}
						if(!attached) throw new SimFailure("U6", who + "names " + key + ", which mapper " + r.Peer + " attached to none of the level's elements after the level was made");
					}
					break;

				case UndoRefusalCause.Kept:
					if(r.Cause == UndoRefusalCause.Kept) Counters.RefusedKept++;
					if(r.Peer != p.Number || r.Elements.Length == 0) throw new SimFailure("U5", who + "names no kept change of this mapper");
					foreach(ElementKey key in r.Elements)
						if(!p.KeptNoticed.Contains(key) && !p.Notices.Any(n => n.Kept.Contains(key))) throw new SimFailure("U5", who + "names " + key + ", which no notice reported as kept");
					break;

				case UndoRefusalCause.Unanswered:
					Counters.Values[SimCounters.RefusedUnanswered]++;
					bool waits = false;
					foreach(PendingDelta pending in p.Session.Pending)
					{
						long stamp;
						long[]? stamps;
						long number = pending.Delta.Number;
						if(!pending.Suspended) continue;
						if(p.LevelOf.TryGetValue(number, out stamp) && stamp == r.Level.Stamp) waits = true;
						if(p.ActionOf.TryGetValue(number, out stamps) && Array.IndexOf(stamps, r.Level.Stamp) >= 0) waits = true;
					}
					if(!waits) throw new SimFailure("U6", who + "and no delta of the level waits suspended");
					break;

				case UndoRefusalCause.Missing:
					Counters.Values[SimCounters.RefusedMissing]++;
					if(r.Elements.Length == 0) throw new SimFailure("U5", who + "names nothing");
					foreach(ElementKey key in r.Elements)
					{
						if(!own.Contains(key)) throw new SimFailure("U6", who + "names " + key + ", which is none of the level's elements");
						if(!HasCause(p, key)) throw new SimFailure("U6", who + "names " + key + ", which nothing but the level touched");
					}
					break;

				case UndoRefusalCause.Standing:
					Counters.Values[SimCounters.RefusedStanding]++;
					if(r.Elements.Length == 0) throw new SimFailure("U5", who + "names nothing");
					Dictionary<ElementKey, List<ElementKey>> met = MetStanding(p, r);
					foreach(ElementKey key in r.Elements)
					{
						List<ElementKey>? users;
						if(!own.Contains(key)) throw new SimFailure("U6", who + "names " + key + ", which is none of the level's elements");
						if(!met.TryGetValue(key, out users) || !users.Any(on => HasCause(p, on)))
							throw new SimFailure("U6", who + "names " + key + ", and played record by record it goes with no line or side on it that anything else touched (on it now: "
								+ string.Join(", ", StoodOn(p, key).Select(on => on + (own.Contains(on) ? " of the level" : ""))) + ")");
					}
					break;

				case UndoRefusalCause.OutsideLevel:
				case UndoRefusalCause.NotLastWriter:
				case UndoRefusalCause.LocalCheck:
					Counters.RefusedExact++;
					if(!r.Elements.Any(key => HasCause(p, key))) throw new SimFailure("U6", who + "and nothing but its levels touched the elements it names");
					break;

				case UndoRefusalCause.Fault:
					// The check before playback models every line and side the levels leave, so no playback may stop halfway
					throw new SimFailure("U6", who + "is a playback that failed" + (r.Thrown != null ? ": " + Frames(r.Thrown) : ""));

				default:
					throw new SimFailure("U6", who + "has no cause the simulation made");
			}
		}

		// The refused level and those before it in its action played record by record on a copy of the references alone:
		// each vertex and sector whose removal met lines or sides still on it, with those lines and sides
		private Dictionary<ElementKey, List<ElementKey>> MetStanding(Peer p, UndoRefusal r)
		{
			List<UndoSnapshot> stack = r.Redo ? p.Undo.GetRedoList() : p.Undo.GetUndoList(), action = new List<UndoSnapshot>();
			if(r.Verb == "Restore")
			{
				// A refused restore played nothing: the way to the branch point, then the branch
				object stash = BranchField.GetValue(p.Undo)!;
				int depth = (int)stash.GetType().GetProperty("Depth")!.GetValue(stash)!;
				stack = (depth > 0 ? p.Undo.GetUndoList().Take(depth) : p.Undo.GetRedoList().Take(-depth)).ToList();
				stack.AddRange(BranchOf(p.Undo));
			}
			int at = stack.IndexOf(r.Level.Level);
			if(at >= 0) action.AddRange(stack.Take(at + 1)); else action.Add(r.Level.Level);

			Dictionary<ElementKey, long[]> leaves = new Dictionary<ElementKey, long[]>();
			Dictionary<ElementKey, List<ElementKey>> met = new Dictionary<ElementKey, List<ElementKey>>();
			HashSet<ElementKey> removed = new HashSet<ElementKey>();
			foreach(Linedef l in p.Map.Linedefs) leaves[KeyIn(p, l)] = new[] { IdIn(p, l.Start), IdIn(p, l.End) };
			foreach(Sidedef sd in p.Map.Sidedefs) leaves[KeyIn(p, sd)] = new[] { IdIn(p, sd.Sector), ElementId.None };
			foreach(UndoSnapshot level in action)
			{
				foreach(RefRecord rec in WalkRefs(level))
				{
					long[]? ends;
					if(rec.Goes)
					{
						RecordType user = rec.On.Type == RecordType.Vertex ? RecordType.Linedef : RecordType.Sidedef;
						List<ElementKey> users = leaves.Where(l => l.Key.Type == user && !removed.Contains(l.Key) && Array.IndexOf(l.Value, rec.On.Id) >= 0).Select(l => l.Key).ToList();
						if(users.Count > 0) met[rec.On] = users;
						continue;
					}
					if(rec.Removes) { removed.Add(rec.On); continue; }
					if(!leaves.TryGetValue(rec.On, out ends)) leaves.Add(rec.On, ends = new long[2]);
					if(rec.Start.HasValue) ends[0] = rec.Start.Value;
					if(rec.End.HasValue) ends[1] = rec.End.Value;
					if(rec.Returns) removed.Remove(rec.On);
				}
			}
			return met;
		}

		private static ElementKey KeyIn(Peer p, MapElement e) { return new ElementKey(ElementRegistry.RecordTypeOf(e.ElementType), IdIn(p, e)); }

		private static long IdIn(Peer p, MapElement? e)
		{
			long id;
			return (e != null && p.Registry.TryGetId(e, out id)) ? id : ElementId.None;
		}

		// The lines on a vertex, or the sides of a sector, in this mapper's map
		private static List<ElementKey> StoodOn(Peer p, ElementKey key)
		{
			List<ElementKey> on = new List<ElementKey>();
			MapElement? e = p.Registry.Find(key.Type, key.Id);
			IEnumerable<MapElement> users = e is Vertex v ? v.Linedefs.Cast<MapElement>() : e is Sector s ? s.Sidedefs.Cast<MapElement>() : new MapElement[0];
			foreach(MapElement user in users)
			{
				long id;
				if(p.Registry.TryGetId(user, out id)) on.Add(new ElementKey(ElementRegistry.RecordTypeOf(user.ElementType), id));
			}
			return on;
		}

		// Every element a level is known to hold: what its records name and what its deltas carried
		private HashSet<ElementKey> LevelKeys(Peer p, UndoLevelInfo info)
		{
			HashSet<ElementKey> keys = new HashSet<ElementKey>(Walk(info.Level));
			foreach(KeyValuePair<long, long> tag in p.LevelOf)
				if(tag.Value == info.Stamp) keys.UnionWith(p.DeltaKeys[tag.Key]);
			foreach(KeyValuePair<long, long[]> tag in p.ActionOf)
				if(Array.IndexOf(tag.Value, info.Stamp) >= 0) keys.UnionWith(p.DeltaKeys[tag.Key]);
			return keys;
		}

		private static void Id(byte[] data, ref int at, RecordType type, List<ElementKey> ids)
		{
			long id = BitConverter.ToInt64(data, at);
			at += 8;
			if(id != ElementId.None) ids.Add(new ElementKey(type, id));
		}

		// The IDs a level's records name, read from the stream's bytes from the end backwards as playback does
		private static List<ElementKey> Walk(UndoSnapshot level)
		{
			List<ElementKey> ids = new List<ElementKey>();
			byte[]? data = level.CopyData();
			if(data == null || data.Length <= 4) return ids;

			// A finished stream names its end in the first four bytes and closes with the record count
			int end = BitConverter.ToInt32(data, 0);
			int pos = end == 0 ? data.Length : end - 4;
			while(pos > 4)
			{
				int len = BitConverter.ToInt32(data, pos - 4);
				int first = pos - 4 - len;
				if(len < 1 || first < 4) throw new SimFailure("U7", "the stream of \"" + level.Description + "\" does not walk back to its start");
				int at = first + 1;
				switch(data[first])
				{
					case 0: case 1: case 2: Id(data, ref at, RecordType.Vertex, ids); break;
					case 3: case 5: Id(data, ref at, RecordType.Linedef, ids); break;
					case 4: Id(data, ref at, RecordType.Linedef, ids); Id(data, ref at, RecordType.Vertex, ids); Id(data, ref at, RecordType.Vertex, ids); break;
					case 6: case 7: Id(data, ref at, RecordType.Linedef, ids); Id(data, ref at, RecordType.Vertex, ids); break;
					case 8: case 9: Id(data, ref at, RecordType.Linedef, ids); Id(data, ref at, RecordType.Sidedef, ids); break;
					case 10: case 12: Id(data, ref at, RecordType.Sidedef, ids); break;
					case 11: Id(data, ref at, RecordType.Sidedef, ids); Id(data, ref at, RecordType.Linedef, ids); at++; Id(data, ref at, RecordType.Sector, ids); break;
					case 13: Id(data, ref at, RecordType.Sidedef, ids); Id(data, ref at, RecordType.Sector, ids); break;
					case 14: case 15: case 16: Id(data, ref at, RecordType.Sector, ids); break;
					case 17: case 18: case 19: Id(data, ref at, RecordType.Thing, ids); break;
					default: throw new SimFailure("U7", "\"" + level.Description + "\" holds record " + data[first] + ", which a session does not write");
				}
				pos = first;
			}
			return ids;
		}

		// What playing one record does to where a line or side stands
		private sealed class RefRecord
		{
			public ElementKey On;

			// Goes: a vertex or sector is removed. Removes and Returns: a line or side is removed or brought back.
			public bool Goes, Removes, Returns;
			public long? Start, End;
		}

		// The records of a level that remove a vertex or sector, or remove, bring back or re-point a line or side, in the order playback meets them
		private static List<RefRecord> WalkRefs(UndoSnapshot level)
		{
			List<RefRecord> recs = new List<RefRecord>();
			byte[]? data = level.CopyData();
			if(data == null || data.Length <= 4) return recs;
			int end = BitConverter.ToInt32(data, 0);
			int pos = end == 0 ? data.Length : end - 4;
			while(pos > 4)
			{
				int len = BitConverter.ToInt32(data, pos - 4);
				int first = pos - 4 - len;
				if(len < 1 || first < 4) throw new SimFailure("U7", "the stream of \"" + level.Description + "\" does not walk back to its start");
				byte code = data[first];
				long a = len >= 9 ? BitConverter.ToInt64(data, first + 1) : 0, b = len >= 17 ? BitConverter.ToInt64(data, first + 9) : 0;
				long c = len >= 25 ? BitConverter.ToInt64(data, first + 17) : 0;
				ElementKey line = new ElementKey(RecordType.Linedef, a), side = new ElementKey(RecordType.Sidedef, a);
				switch(code)
				{
					case 0: recs.Add(new RefRecord { On = new ElementKey(RecordType.Vertex, a), Goes = true }); break;
					case 14: recs.Add(new RefRecord { On = new ElementKey(RecordType.Sector, a), Goes = true }); break;
					case 3: recs.Add(new RefRecord { On = line, Removes = true }); break;
					case 4: recs.Add(new RefRecord { On = line, Returns = true, Start = b, End = c }); break;
					case 6: recs.Add(new RefRecord { On = line, Start = b }); break;
					case 7: recs.Add(new RefRecord { On = line, End = b }); break;
					case 10: recs.Add(new RefRecord { On = side, Removes = true }); break;
					case 11: recs.Add(new RefRecord { On = side, Returns = true, Start = BitConverter.ToInt64(data, first + 18) }); break;
					case 13: recs.Add(new RefRecord { On = side, Start = b }); break;
				}
				pos = first;
			}
			return recs;
		}

		private static List<UndoSnapshot> BranchOf(UndoManager undo)
		{
			List<UndoSnapshot> levels = new List<UndoSnapshot>();
			object stash = BranchField.GetValue(undo)!;
			int count = (int)stash.GetType().GetProperty("Count")!.GetValue(stash)!;
			for(int i = 0; i < count; i++) levels.Add((UndoSnapshot)stash.GetType().GetProperty("Item")!.GetValue(stash, new object[] { i })!);
			return levels;
		}

		private void Place(Peer p, Dictionary<long, int> now, List<UndoSnapshot> levels, int side)
		{
			long last = 0;
			foreach(UndoSnapshot level in levels)
			{
				long stamp = StampOf(level);
				if(stamp == 0) throw new SimFailure("U4", "peer " + p.Number + ": \"" + level.Description + "\" on the " + SideNames[side] + " side was not recorded in the session");
				if(now.ContainsKey(stamp)) throw new SimFailure("U4", "peer " + p.Number + ": level " + stamp + " is on the " + SideNames[now[stamp]] + " side and the " + SideNames[side] + " side");
				now.Add(stamp, side);

				// U8: newest first on the undo side, oldest first on the redo side
				if(last != 0 && side != BranchSide && ((side == UndoSide) ? stamp > last : stamp < last))
					throw new SimFailure("U8", "peer " + p.Number + ": the " + SideNames[side] + " side holds level " + stamp + " after " + last);
				last = stamp;

				// U7: the level's sets hold every ID its records name
				if(level == p.Undo.RecordingLevel || !p.Walked.Add(level)) continue;
				UndoLevelInfo info = level.Session!;
				foreach(ElementKey key in Walk(level))
					if(!info.Changed.Contains(key) && !info.Removes.Contains(key) && !info.Creates.Contains(key) && !info.Needed.Contains(key))
						throw new SimFailure("U7", "peer " + p.Number + ": a record of \"" + level.Description + "\" names " + key + ", which none of its sets holds");
			}
		}

		// U4 and U8 after every mapper call and every drain: each level is in one place, in order, and none left or came back unreported
		private void CheckHistory(Peer p, bool drain, int refusals)
		{
			HashSet<long> named = new HashSet<long>();
			foreach(LevelNotice n in p.Notices)
			{
				Note("peer " + p.Number + " notice: " + n.Sentence);
				named.UnionWith(n.Stamps);
				foreach(long stamp in n.Stamps)
				{
					if(n.Skipped && !p.Dead.Contains(stamp)) p.SkippedOnly.Add(stamp);
					if(n.Void) p.SkippedOnly.Remove(stamp);
				}
				if(n.Void || n.Skipped) p.Dead.UnionWith(n.Stamps);
				if(n.Void) foreach(long stamp in n.Stamps) Orphaned(p, stamp);
				p.KeptNoticed.UnionWith(n.Kept);
				p.Touched.UnionWith(n.Kept);
				if(n.Void) Counters.Values[SimCounters.LevelsVoid] += n.Stamps.Length;
				if(n.Void && n.Kept.Length > 0) Counters.Values[SimCounters.LevelsKept]++;
				if(n.Order) Counters.Values[SimCounters.LevelsOrder] += n.Stamps.Length;
				if(n.Stash) Counters.Values[SimCounters.BranchDrops]++;
			}
			bool noticed = p.Notices.Count > 0;
			p.Notices.Clear();
			if(!drain && p.Refusals.Count > 0) throw new SimFailure("U5", "peer " + p.Number + ": an undo was refused outside any action: " + p.Refusals[0].Sentence);

			Dictionary<long, int> now = new Dictionary<long, int>();
			List<UndoSnapshot> undos = p.Undo.GetUndoList(), redos = p.Undo.GetRedoList();
			Place(p, now, undos, UndoSide);
			Place(p, now, redos, RedoSide);
			Place(p, now, BranchOf(p.Undo), BranchSide);
			if(undos.Count > 0 && redos.Count > 0 && StampOf(undos[0]) > StampOf(redos[0]))
				throw new SimFailure("U8", "peer " + p.Number + ": undo level " + StampOf(undos[0]) + " is newer than redo level " + StampOf(redos[0]));

			bool moved = false;
			List<long> fresh = new List<long>();
			foreach(KeyValuePair<long, int> level in now)
			{
				int was;
				if(p.Dead.Contains(level.Key)) throw new SimFailure("U4", "peer " + p.Number + ": level " + level.Key + " is on the " + SideNames[level.Value] + " side after it was reported gone for good");
				if(p.MustDie.Contains(level.Key)) throw new SimFailure("U4", "peer " + p.Number + ": level " + level.Key + " is still on the " + SideNames[level.Value] + " side after its edit was refused");
				if(p.Live.TryGetValue(level.Key, out was))
				{
					if(was != level.Value) moved = true;
				}
				else if(p.EverLive.Add(level.Key))
				{
					fresh.Add(level.Key);
					if(!drain) p.SeenAt[level.Key] = p.Session.LastSeq;
				}
				else if(!drain) throw new SimFailure("U4", "peer " + p.Number + ": level " + level.Key + " came back in a call of the mapper's own");
				else moved = true;
				if(p.LastRefused && !drain && (!p.Live.TryGetValue(level.Key, out was) || was != level.Value))
					throw new SimFailure("U2", "peer " + p.Number + ": a refused action moved level " + level.Key);
			}
			fresh.Sort();
			long newest = fresh.Count > 0 ? fresh[fresh.Count - 1] : 0;
			fresh.RemoveAll(stamp => p.Born.Contains(stamp));
			if(fresh.Count > 0 && fresh[0] <= p.MaxStamp) throw new SimFailure("U4", "peer " + p.Number + ": new level " + fresh[0] + " is older than level " + p.MaxStamp);
			p.MaxStamp = Math.Max(p.MaxStamp, newest);

			foreach(KeyValuePair<long, int> level in p.Live)
			{
				if(now.ContainsKey(level.Key) || named.Contains(level.Key)) continue;

				// An edit discards what was undone, and the stash keeps one branch
				if(!drain && level.Value != UndoSide && !p.LastRefused) continue;
				throw new SimFailure(p.LastRefused && !drain ? "U2" : "U4", "peer " + p.Number + ": level " + level.Key + " left the " + SideNames[level.Value] + " side " + (drain ? "in a drain " : "") + "and no notice named it");
			}
			if(drain && moved && refusals == 0 && !noticed) throw new SimFailure("U5", "peer " + p.Number + ": a level moved in a drain and nothing was reported");

			p.Dead.UnionWith(p.MustDie);
			p.MustDie.Clear();
			p.Live = now;
			p.LastRefused = false;
		}

		// After a drain: an undo is only ever taken back by a rejected answer, once
		private void AfterDrainUndo(Peer p)
		{
			foreach(UndoRefusal r in p.Refusals)
			{
				if(r.Cause != UndoRefusalCause.Rejected || !r.TakenBack) throw new SimFailure("U5", "peer " + p.Number + ": a drain refused an undo no answer rejected: " + r.Sentence);
				Note("peer " + p.Number + " undo taken back: " + r.Sentence);
				JudgeRefusal(p, r, true);
			}
			if(p.Refusals.Count > p.DrainRejectedActions)
				throw new SimFailure("U5", "peer " + p.Number + ": " + p.Refusals.Count + " undos were taken back for " + p.DrainRejectedActions + " rejected answers");
			int refusals = p.Refusals.Count;
			p.Refusals.Clear();
			p.DrainRejectedActions = 0;
			foreach(PendingDelta pending in p.Session.Pending)
				if(pending.Suspended) p.Touched.UnionWith(p.DeltaKeys[pending.Delta.Number]);
			CheckHistory(p, true, refusals);
		}

		// U1: no undo or redo changed or removed an element another mapper wrote last
		private void JudgeLastWriter()
		{
			Dictionary<ElementKey, int> writer = new Dictionary<ElementKey, int>(), remover = new Dictionary<ElementKey, int>();
			foreach(AcceptedDelta accepted in authority.Log)
			{
				Delta d = accepted.Delta;
				bool action = peers[d.Peer - 1].ActionOf.ContainsKey(d.Number);
				foreach(Change c in d.Changes)
				{
					int last;
					if(action && c.Kind == ChangeKind.Create && remover.TryGetValue(c.Key, out last) && last != d.Peer)
						throw new SimFailure("U1", "sequence " + accepted.Seq + ": an undo or redo of peer " + d.Peer + " brought back " + c.Key + ", which peer " + last + " removed");
					if(action && c.Kind != ChangeKind.Create && (!writer.TryGetValue(c.Key, out last) || last != d.Peer))
						throw new SimFailure("U1", "sequence " + accepted.Seq + ": an undo or redo of peer " + d.Peer + " " + (c.Kind == ChangeKind.Remove ? "removed " : "changed ") + c.Key + ", which "
							+ (writer.TryGetValue(c.Key, out last) ? "peer " + last : "nobody in the session") + " wrote last");
					if(c.Kind == ChangeKind.Remove)
					{
						remover[c.Key] = d.Peer;
						writer.Remove(c.Key);
					}
					else writer[c.Key] = d.Peer;
				}
			}
		}

		#endregion
	}
}
