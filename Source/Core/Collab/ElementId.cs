using System;

namespace CodeImp.DoomBuilder.Collab
{
	// A shared-editing element ID: high 16 bits the peer number, low 48 bits that peer's counter for the type
	internal static class ElementId
	{
		public const long None = 0;
		public const int MaxPeer = 65535;
		public const long MaxCounter = (1L << 48) - 1;

		public static long Make(int peer, long counter)
		{
			if(peer < 0 || peer > MaxPeer) throw new ArgumentOutOfRangeException("peer", "Peer number must be 0 to " + MaxPeer);
			if(counter < 1 || counter > MaxCounter) throw new ArgumentOutOfRangeException("counter", "Counter must be 1 to 2^48-1");
			return ((long)peer << 48) | counter;
		}

		public static int PeerOf(long id) { return (int)((ulong)id >> 48); }
		public static long CounterOf(long id) { return id & MaxCounter; }

		// Any 64-bit value with a non-zero counter names an element
		public static bool IsWellFormed(long id) { return CounterOf(id) != 0; }
	}

	// Array position of an element on every peer: compared by Seq, then Place
	internal struct OrderKey : IComparable<OrderKey>, IEquatable<OrderKey>
	{
		// Local creations not yet accepted sort after everything else, in creation order
		public const long PendingSeq = long.MaxValue;

		public readonly long Seq;
		public readonly int Place;

		public OrderKey(long seq, int place)
		{
			Seq = seq;
			Place = place;
		}

		public bool IsPending { get { return Seq == PendingSeq; } }

		public static OrderKey SessionStart(int index) { return new OrderKey(0, index); }
		public static OrderKey Pending(int creation) { return new OrderKey(PendingSeq, creation); }

		public int CompareTo(OrderKey other)
		{
			int c = Seq.CompareTo(other.Seq);
			return c != 0 ? c : Place.CompareTo(other.Place);
		}

		public bool Equals(OrderKey other) { return Seq == other.Seq && Place == other.Place; }
		public override bool Equals(object obj) { return obj is OrderKey && Equals((OrderKey)obj); }
		public override int GetHashCode() { return Seq.GetHashCode() * 31 + Place; }
		public static bool operator ==(OrderKey a, OrderKey b) { return a.Equals(b); }
		public static bool operator !=(OrderKey a, OrderKey b) { return !a.Equals(b); }
		public static bool operator <(OrderKey a, OrderKey b) { return a.CompareTo(b) < 0; }
		public static bool operator >(OrderKey a, OrderKey b) { return a.CompareTo(b) > 0; }

		public override string ToString() { return IsPending ? "(pending, " + Place + ")" : "(" + Seq + ", " + Place + ")"; }
	}
}
