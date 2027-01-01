using System.Collections.Generic;
using System.Text;

namespace CodeImp.DoomBuilder.Collab
{
	internal enum UndoRefusalCause
	{
		// Another mapper's edit touched what the level would change
		Blocked,
		// This mapper's own changes, kept when a newer level left unplayed, stand in the way
		Kept,
		// A delta of the level waits for its answer
		Unanswered,
		// The map lacks something the level names, or holds something it would bring back
		Missing,
		// A line or side that no level played takes away is on a vertex or sector the level would remove
		Standing,
		// Playback changed an element no played level holds
		OutsideLevel,
		// Playback changed an element another mapper wrote last
		NotLastWriter,
		// The result was refused here
		LocalCheck,
		// The authority refused the result
		Rejected,
		// A record of the level names an element the session never knew
		Fault
	}

	// Which of the guard's rules a block came from
	internal enum BlockRule
	{
		// An element the level changed was created, changed or removed
		Changed,
		// Something was attached to an element playing the level would remove
		Attached,
		// An element the level's records name was removed
		NeededRemoved,
		None
	}

	// An undo or redo that did not run; the map and the history are as they were
	internal sealed class UndoRefusal
	{
		public UndoRefusalCause Cause;
		public BlockRule Rule = BlockRule.None;
		public bool Redo;

		// "Restore" for a branch restore; null for a plain undo or redo
		public string Verb;

		// The levels the action would have played, in play order, and the one that stopped it
		public string[] Levels;
		public UndoLevelInfo Level;

		// The action had played and was taken back: at once (the map never left this mapper) or by the authority's answer
		public bool TakenBack;

		// The mapper named: another one for Blocked, this one for Kept, 0 otherwise
		public int Peer;
		public ElementKey[] Elements;

		// The level that stopped it may leave unplayed, its changes staying
		public bool CanSkip;
		public string Sentence;

		// What the playback threw, for the log; null unless the cause is Fault
		public System.Exception Thrown;
	}

	// Levels that left their stack unplayed
	internal sealed class LevelNotice
	{
		public string[] Levels;

		// Their places in the mapper's edit order
		public long[] Stamps;

		// Their changes that stay in the map with no level left to undo them
		public ElementKey[] Kept;

		// Why they left: the mapper skipped it; its edits were refused; an older level came back under it; the discarded branch was dropped
		public bool Skipped;
		public bool Void;
		public bool Order;
		public bool Stash;
		public string Sentence;
	}

	internal interface IUndoSessionSink
	{
		void UndoRefused(UndoRefusal refusal);
		void LevelsLeft(LevelNotice notice);
	}

	// One level as the undo list shows it
	internal struct UndoLevelState
	{
		public bool Blocked;
		public UndoRefusalCause Cause;
		public int Peer;
		public ElementKey[] Elements;
		public bool CanSkip;
	}

	internal static class UndoReportText
	{
		private static readonly string[] One = { "vertex", "line", "side", "sector", "thing" };
		private static readonly string[] Many = { "vertices", "lines", "sides", "sectors", "things" };

		// "2 lines", "1 vertex and 2 lines"; with ofits "2 of its lines"
		public static string Count(IList<ElementKey> elements, bool ofits)
		{
			int[] counts = new int[One.Length];
			foreach(ElementKey key in elements) counts[(int)key.Type - 1]++;
			List<string> parts = new List<string>();
			for(int i = 0; i < counts.Length; i++)
			{
				if(counts[i] == 0) continue;
				parts.Add(counts[i] + (ofits ? " of its " + Many[i] : " " + (counts[i] == 1 ? One[i] : Many[i])));
			}
			if(parts.Count == 0) return ofits ? "none of its elements" : "no elements";
			StringBuilder sb = new StringBuilder();
			for(int i = 0; i < parts.Count; i++)
			{
				if(i > 0) sb.Append(i == parts.Count - 1 ? " and " : ", ");
				sb.Append(parts[i]);
			}
			return sb.ToString();
		}

		// "Undo of Draw Sector refused: mapper 3 changed 2 of its lines."
		public static string Refusal(UndoRefusal r, LevelBlock block)
		{
			string action = r.Verb ?? (r.Redo ? "Redo" : "Undo");
			string head = r.Levels.Length == 1
				? action + " of " + r.Level.Description + " refused: "
				: action + " of " + r.Levels.Length + " changes refused at " + r.Level.Description + ": ";

			switch(r.Cause)
			{
				case UndoRefusalCause.Rejected:
					// Taken back by the authority's answer: blocked meanwhile, or free to be tried again
					if(block == null) return head + "another mapper's edit came first. Try again.";
					goto case UndoRefusalCause.Blocked;

				case UndoRefusalCause.Blocked:
				case UndoRefusalCause.Kept:
					string who = block.Cause == UndoRefusalCause.Kept ? "the changes kept from " + block.Source : "mapper " + block.Peer;
					switch(block.Rule)
					{
						case BlockRule.Attached: return head + who + " attached " + Count(r.Elements, false) + " to it.";
						case BlockRule.NeededRemoved: return head + who + " removed " + Count(r.Elements, false) + " it needs.";
						default: return head + who + (block.AllRemoved ? " removed " : " changed ") + Count(r.Elements, true) + ".";
					}

				case UndoRefusalCause.Missing:
					return head + "the map no longer fits " + Count(r.Elements, true) + ".";

				case UndoRefusalCause.Standing:
					return head + "lines or sides that are not part of it are on " + Count(r.Elements, true) + ".";

				case UndoRefusalCause.Fault:
					return head + (r.TakenBack ? "it could not be played back." : "it holds an element the session does not know.");

				case UndoRefusalCause.Unanswered:
					return head + "an edit of its own still waits for its answer. Try again.";

				case UndoRefusalCause.OutsideLevel:
					return head + "it would have changed " + Count(r.Elements, false) + " outside it.";

				case UndoRefusalCause.NotLastWriter:
					return head + "another mapper wrote " + Count(r.Elements, true) + " last.";

				case UndoRefusalCause.LocalCheck:
					return head + "the result does not fit the map.";


				default:
					return head + r.Cause + ".";
			}
		}
	}
}
