using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Editing;

namespace CodeImp.DoomBuilder.Collab
{
	// A set of element keys that is a sorted array once its level is finished and a hash set while it grows
	internal sealed class KeySet
	{
		private sealed class KeyOrder : IComparer<ElementKey>
		{
			public int Compare(ElementKey a, ElementKey b)
			{
				int c = ((byte)a.Type).CompareTo((byte)b.Type);
				return c != 0 ? c : a.Id.CompareTo(b.Id);
			}
		}

		private static readonly KeyOrder Order = new KeyOrder();
		private static readonly ElementKey[] None = new ElementKey[0];

		private HashSet<ElementKey> open;
		private ElementKey[] frozen = None;

		public int Count { get { return open != null ? open.Count : frozen.Length; } }

		public bool Contains(ElementKey key)
		{
			if(open != null) return open.Contains(key);
			return Array.BinarySearch(frozen, key, Order) >= 0;
		}

		// False when the set held the key already
		public bool Add(ElementKey key)
		{
			if(open == null)
			{
				if(Contains(key)) return false;
				open = new HashSet<ElementKey>(frozen);
			}
			return open.Add(key);
		}

		public void Freeze()
		{
			if(open == null) return;
			frozen = new ElementKey[open.Count];
			open.CopyTo(frozen);
			Array.Sort(frozen, Order);
			open = null;
		}

		// In key order
		public ElementKey[] ToArray()
		{
			if(open == null) return frozen;
			ElementKey[] keys = new ElementKey[open.Count];
			open.CopyTo(keys);
			Array.Sort(keys, Order);
			return keys;
		}
	}

	// Why a level may not be played. A block stays for good.
	internal sealed class LevelBlock
	{
		public readonly UndoRefusalCause Cause;
		public readonly BlockRule Rule;

		// The mapper whose edit blocked it; this mapper's own number for kept changes
		public readonly int Peer;

		// For kept changes, the level they were kept from
		public readonly string Source;
		public readonly List<ElementKey> Elements = new List<ElementKey>();

		// Every element named so far was removed
		public bool AllRemoved = true;

		public LevelBlock(UndoRefusalCause cause, BlockRule rule, int peer, string source)
		{
			Cause = cause;
			Rule = rule;
			Peer = peer;
			Source = source;
		}
	}

	// Which reference of a line or side a record sets; a side's sector is its start
	internal enum RefSlot { None, Start, End }

	// Where playing a level leaves a line's start and end, or a side's sector; a reference it does not set is not held
	internal struct OldRefs
	{
		public long Start, End;
		public bool HasStart, HasEnd;

		// The place among the level's records of the last one that set the reference
		public int StartAt, EndAt;
	}

	// What a shared session keeps beside one undo level
	internal sealed class UndoLevelInfo
	{
		// The level's place in this mapper's own edit order. A level recorded while another plays back takes that one's.
		public readonly long Stamp;

		// The level whose playback recorded this one; null for an edit
		public readonly UndoSnapshot Origin;

		public readonly UndoSnapshot Level;
		private readonly UndoSessionGuard guard;

		// A record met an element with no ID, so the level cannot be played
		public bool Faulted;

		// Elements whose wire record the level changed; what playing it removes and brings back; other elements its records name
		public readonly KeySet Changed = new KeySet();
		public readonly KeySet Removes = new KeySet();
		public readonly KeySet Creates = new KeySet();
		public readonly KeySet Needed = new KeySet();

		// Lines whose start or end, and sides whose sector, playing the level sets, with the targets they get; null until the first
		public Dictionary<ElementKey, OldRefs> Repoints;

		// The vertices, lines, sides and sectors the level made, by the place of that record among those counted in Records
		public Dictionary<ElementKey, int> MadeAt;
		public int Records;

		// Elements the level's deltas changed that none of its records names. Changed like the others, but playback
		// does not look them up: after several levels played, the last one holds the delta of all of them.
		public readonly KeySet Wire = new KeySet();

		// The level's deltas that wait for their answer, and whether one ever left
		public readonly List<long> Deltas = new List<long>();
		public bool Flushed;

		// The elements of its deltas the authority accepted
		public readonly List<ElementKey> Accepted = new List<ElementKey>();

		// The edits it recorded are not in the map (a delta of it was refused), so it must never be played
		public bool Void;

		public LevelBlock Block;

		// The last check before playback found that the map does not fit the level
		public bool Missing;

		// No stack holds the level any more
		public bool Gone;

		public UndoLevelInfo(UndoSessionGuard guard, UndoSnapshot level, long stamp, UndoSnapshot origin)
		{
			this.guard = guard;
			Level = level;
			Stamp = stamp;
			Origin = origin;
		}

		public string Description { get { return Level.Description; } }

		// May be skipped: it cannot be played as things stand
		public bool CanSkip { get { return !Gone && !Void && (Block != null || Missing || Faulted); } }

		public void Freeze()
		{
			Changed.Freeze();
			Removes.Freeze();
			Creates.Freeze();
			Needed.Freeze();
			Wire.Freeze();
		}

		// Every element the level changed, by its records or its deltas
		public ElementKey[] AllChanged()
		{
			ElementKey[] a = Changed.ToArray(), b = Wire.ToArray();
			if(b.Length == 0) return a;
			List<ElementKey> all = new List<ElementKey>(a);
			foreach(ElementKey key in b)
				if(!Changed.Contains(key)) all.Add(key);
			return all.ToArray();
		}

		// The level left its stack for good
		public void Forget() { guard.Forget(this); }
	}
}
