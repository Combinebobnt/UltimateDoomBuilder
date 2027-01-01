using System;
using System.Collections.Generic;

namespace CodeImp.DoomBuilder.Collab
{
	// Names one element across the five types
	internal struct ElementKey : IEquatable<ElementKey>
	{
		public readonly RecordType Type;
		public readonly long Id;

		public ElementKey(RecordType type, long id)
		{
			Type = type;
			Id = id;
		}

		public bool Equals(ElementKey other) { return Type == other.Type && Id == other.Id; }
		public override bool Equals(object obj) { return obj is ElementKey && Equals((ElementKey)obj); }
		public override int GetHashCode() { return Id.GetHashCode() * 31 + (int)Type; }
		public override string ToString() { return Type + " " + ElementId.PeerOf(Id) + ":" + ElementId.CounterOf(Id); }
	}

	internal enum ChangeKind : byte
	{
		Create = 1,
		Change = 2,
		Remove = 3
	}

	// One element's part of a delta
	internal sealed class Change
	{
		public readonly ChangeKind Kind;
		public readonly RecordType Type;
		public readonly long Id;

		// The hash this change replaces (change, remove)
		public readonly Hash128 Previous;

		// The new record in wire form (create, change)
		public readonly byte[] Record;

		// Filled by the first table check
		private bool parsed;
		private RecordHeader header;
		private Hash128 newhash;
		private string headererror;

		public Change(ChangeKind kind, RecordType type, long id, Hash128 previous, byte[] record)
		{
			Kind = kind;
			Type = type;
			Id = id;
			Previous = previous;
			Record = record;
		}

		public static Change Create(RecordType type, long id, byte[] record) { return new Change(ChangeKind.Create, type, id, new Hash128(), record); }
		public static Change Modify(RecordType type, long id, Hash128 previous, byte[] record) { return new Change(ChangeKind.Change, type, id, previous, record); }
		public static Change Remove(RecordType type, long id, Hash128 previous) { return new Change(ChangeKind.Remove, type, id, previous, null); }

		public ElementKey Key { get { return new ElementKey(Type, Id); } }

		// Null when the record's header reads and names this change's element
		public string HeaderError(out RecordHeader h, out Hash128 hash)
		{
			if(!parsed)
			{
				parsed = true;
				if(Kind == ChangeKind.Remove)
				{
					if(Record != null) headererror = "a remove carries a record";
				}
				else if(Record == null)
				{
					headererror = "no record";
				}
				else if(ElementRecord.TryParseHeader(Record, out header, out headererror))
				{
					if(header.Type != Type || header.Id != Id) headererror = "record names " + new ElementKey(header.Type, header.Id);
					else newhash = Hash128.Of(Record);
				}
			}
			h = header;
			hash = newhash;
			return headererror;
		}

		// A copy that shares no array with this one
		public Change Copy()
		{
			return new Change(Kind, Type, Id, Previous, Record == null ? null : (byte[])Record.Clone());
		}
	}

	// An element the sender's edit depended on without changing it
	internal struct ReadEntry
	{
		public readonly RecordType Type;
		public readonly long Id;
		public readonly Hash128 Hash;

		public ReadEntry(RecordType type, long id, Hash128 hash)
		{
			Type = type;
			Id = id;
			Hash = hash;
		}
	}

	// One peer's edit: accepted or rejected whole
	internal sealed class Delta
	{
		public readonly int Peer;
		public readonly long Number;

		// Creates are listed in the sender's creation order
		public readonly List<Change> Changes = new List<Change>();
		public readonly List<ReadEntry> Reads = new List<ReadEntry>();

		// An undo or redo's result: it may change or remove only what its sender wrote last, and bring back only what its sender removed
		public bool OwnOnly;

		public Delta(int peer, long number)
		{
			Peer = peer;
			Number = number;
		}

		public bool IsEmpty { get { return Changes.Count == 0; } }

		public Delta Copy()
		{
			Delta d = new Delta(Peer, Number);
			foreach(Change c in Changes) d.Changes.Add(c.Copy());
			d.Reads.AddRange(Reads);
			d.OwnOnly = OwnOnly;
			return d;
		}
	}

	internal enum ClashRule
	{
		// The delta itself is unusable: a repeated element, a record that does not match its change
		Malformed,
		// A changed or removed element is gone or no longer has the hash the delta replaces
		PreviousHash,
		// An element the delta read is gone or has changed
		ReadSet,
		// A created ID is live
		IdInUse,
		// A reference of a created or changed element names nothing
		DanglingReference,
		// Something still names a removed element
		StillNamed,
		// A sidedef is not the front or back of exactly one linedef
		Owner,
		// A linedef names one sidedef as front and back
		SameSide,
		// An element count is over the format's limit
		Count,
		// The authority's record check refused a record
		Record,
		// An undo or redo's result reaches an element another mapper wrote or removed last
		LastWriter
	}

	// Why a delta was refused, with who last wrote the clashing element
	internal struct Clash
	{
		public readonly ClashRule Rule;
		public readonly RecordType Type;
		public readonly long Id;
		public readonly int WriterPeer;
		public readonly long WriterSeq;
		public readonly string Detail;

		public Clash(ClashRule rule, RecordType type, long id, int writerpeer, long writerseq, string detail)
		{
			Rule = rule;
			Type = type;
			Id = id;
			WriterPeer = writerpeer;
			WriterSeq = writerseq;
			Detail = detail;
		}

		public override string ToString()
		{
			return Rule + " at " + new ElementKey(Type, Id) + (WriterPeer >= 0 ? ", last written by peer " + WriterPeer + " in " + WriterSeq : "") + (Detail != null ? " (" + Detail + ")" : "");
		}
	}

	// What the authority sends: one ordered stream per peer
	internal abstract class Answer
	{
		public abstract Answer Copy();
	}

	// Another peer's accepted delta
	internal sealed class Broadcast : Answer
	{
		public readonly long Seq;
		public readonly Delta Delta;

		public Broadcast(long seq, Delta delta)
		{
			Seq = seq;
			Delta = delta;
		}

		public override Answer Copy() { return new Broadcast(Seq, Delta.Copy()); }
	}

	// The sender's delta was accepted as Seq
	internal sealed class Ack : Answer
	{
		public readonly long Number;
		public readonly long Seq;

		public Ack(long number, long seq)
		{
			Number = number;
			Seq = seq;
		}

		public override Answer Copy() { return new Ack(Number, Seq); }
	}

	// The sender's delta was refused
	internal sealed class Reject : Answer
	{
		public readonly long Number;
		public readonly Clash[] Clashes;

		public Reject(long number, Clash[] clashes)
		{
			Number = number;
			Clashes = clashes;
		}

		public override Answer Copy() { return new Reject(Number, (Clash[])Clashes.Clone()); }
	}
}
