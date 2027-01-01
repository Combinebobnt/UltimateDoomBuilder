using System;
using System.Collections.Generic;

namespace CodeImp.DoomBuilder.Collab
{
	// One element's accepted record, shared between tables and never changed
	internal sealed class TableEntry
	{
		public readonly RecordType Type;
		public readonly long Id;
		public readonly byte[] Record;
		public readonly Hash128 Hash;
		public readonly long Start, End, Front, Back, Sector;
		public readonly OrderKey Key;

		// Who last wrote it: peer 0 and sequence 0 for the session start
		public readonly int WriterPeer;
		public readonly long WriterSeq;

		public TableEntry(byte[] record, RecordHeader header, Hash128 hash, OrderKey key, int writerpeer, long writerseq)
		{
			Type = header.Type;
			Id = header.Id;
			Record = record;
			Hash = hash;
			Start = header.Start;
			End = header.End;
			Front = header.Front;
			Back = header.Back;
			Sector = header.Sector;
			Key = key;
			WriterPeer = writerpeer;
			WriterSeq = writerseq;
		}

		public ElementKey ElementKey { get { return new ElementKey(Type, Id); } }

		// Throws on a record whose header does not read
		public static TableEntry FromRecord(byte[] record, OrderKey key, int writerpeer, long writerseq)
		{
			RecordHeader h;
			string error;
			if(!ElementRecord.TryParseHeader(record, out h, out error)) throw new ArgumentException("Record header: " + error);
			return new TableEntry(record, h, Hash128.Of(record), key, writerpeer, writerseq);
		}
	}

	// One step of a table change: the entry an ID held before, or null when it held none
	internal struct TableUndo
	{
		public readonly RecordType Type;
		public readonly long Id;
		public readonly TableEntry Old;

		public TableUndo(RecordType type, long id, TableEntry old)
		{
			Type = type;
			Id = id;
			Old = old;
		}
	}

	// Entries by type and ID with reverse references: the authority's table, a peer's mirror and its expected table
	internal sealed class ImageTable
	{
		private const int TYPES = 5;
		private static readonly long[] NoIds = new long[0];

		private readonly Dictionary<long, TableEntry>[] entries = new Dictionary<long, TableEntry>[TYPES];
		private readonly Dictionary<long, HashSet<long>> linesofvertex = new Dictionary<long, HashSet<long>>();
		private readonly Dictionary<long, HashSet<long>> ownersofside = new Dictionary<long, HashSet<long>>();
		private readonly Dictionary<long, HashSet<long>> sidesofsector = new Dictionary<long, HashSet<long>>();
		private readonly int[] maxcount = new int[TYPES];

		// Who removed an ID, for clash messages; kept only when asked for
		private readonly Dictionary<ElementKey, KeyValuePair<int, long>> removers;

		public ImageTable(ImageLimits limits, bool trackremovals)
		{
			for(int i = 0; i < TYPES; i++) entries[i] = new Dictionary<long, TableEntry>();
			if(limits != null && limits.CheckFormat)
			{
				maxcount[Slot(RecordType.Vertex)] = limits.MaxVertices;
				maxcount[Slot(RecordType.Linedef)] = limits.MaxLinedefs;
				maxcount[Slot(RecordType.Sidedef)] = limits.MaxSidedefs;
				maxcount[Slot(RecordType.Sector)] = limits.MaxSectors;
				maxcount[Slot(RecordType.Thing)] = limits.MaxThings;
			}
			if(trackremovals) removers = new Dictionary<ElementKey, KeyValuePair<int, long>>();
		}

		private static int Slot(RecordType type) { return (int)type - 1; }

		#region ================== Reading

		public int Count(RecordType type) { return entries[Slot(type)].Count; }

		// 0 when the type has no limit
		public int MaxCount(RecordType type) { return maxcount[Slot(type)]; }

		public TableEntry Get(RecordType type, long id)
		{
			TableEntry e;
			return entries[Slot(type)].TryGetValue(id, out e) ? e : null;
		}

		public TableEntry Get(ElementKey key) { return Get(key.Type, key.Id); }

		public ICollection<TableEntry> Entries(RecordType type) { return entries[Slot(type)].Values; }

		public ICollection<long> LinesOfVertex(long vertex) { return Ids(linesofvertex, vertex); }
		public ICollection<long> OwnersOfSide(long sidedef) { return Ids(ownersofside, sidedef); }
		public ICollection<long> SidesOfSector(long sector) { return Ids(sidesofsector, sector); }

		private static ICollection<long> Ids(Dictionary<long, HashSet<long>> index, long key)
		{
			HashSet<long> set;
			return index.TryGetValue(key, out set) ? (ICollection<long>)set : NoIds;
		}

		// The one linedef that names the sidedef, and on which side
		public bool TryGetOwner(long sidedef, out long linedef, out bool front)
		{
			linedef = ElementId.None;
			front = false;
			HashSet<long> set;
			if(!ownersofside.TryGetValue(sidedef, out set) || set.Count != 1) return false;
			foreach(long l in set) linedef = l;
			front = Get(RecordType.Linedef, linedef).Front == sidedef;
			return true;
		}

		#endregion

		#region ================== Writing

		// Sets or (entry null) removes one ID, keeping the reverse references in step
		private void Put(RecordType type, long id, TableEntry entry, List<TableUndo> undo)
		{
			Dictionary<long, TableEntry> d = entries[Slot(type)];
			TableEntry old;
			d.TryGetValue(id, out old);
			if(undo != null) undo.Add(new TableUndo(type, id, old));
			if(old != null) Index(old, false);
			if(entry != null)
			{
				d[id] = entry;
				Index(entry, true);
			}
			else if(old != null)
			{
				d.Remove(id);
			}
		}

		private void Index(TableEntry e, bool add)
		{
			if(e.Type == RecordType.Linedef)
			{
				Index(linesofvertex, e.Start, e.Id, add);
				if(e.End != e.Start) Index(linesofvertex, e.End, e.Id, add);
				if(e.Front != ElementId.None) Index(ownersofside, e.Front, e.Id, add);
				if(e.Back != ElementId.None && e.Back != e.Front) Index(ownersofside, e.Back, e.Id, add);
			}
			else if(e.Type == RecordType.Sidedef && e.Sector != ElementId.None)
			{
				Index(sidesofsector, e.Sector, e.Id, add);
			}
		}

		private static void Index(Dictionary<long, HashSet<long>> index, long key, long value, bool add)
		{
			HashSet<long> set;
			if(add)
			{
				if(!index.TryGetValue(key, out set)) index.Add(key, set = new HashSet<long>());
				set.Add(value);
			}
			else if(index.TryGetValue(key, out set))
			{
				set.Remove(value);
				if(set.Count == 0) index.Remove(key);
			}
		}

		// An entry the session starts with; CheckAll then checks the whole table
		public void AddStart(TableEntry entry)
		{
			if(Get(entry.Type, entry.Id) != null) throw new InvalidOperationException(entry.ElementKey + " is already in the table");
			Put(entry.Type, entry.Id, entry, null);
		}

		// Takes the steps from the end of the list back to position from out again
		public void Revert(List<TableUndo> undo, int from)
		{
			for(int i = undo.Count - 1; i >= from; i--)
			{
				TableUndo u = undo[i];
				Put(u.Type, u.Id, u.Old, null);
			}
			undo.RemoveRange(from, undo.Count - from);
		}

		// Takes another table's entries for the delta's elements; both tables held the same state before the delta
		public void Adopt(ImageTable from, Delta d)
		{
			foreach(Change c in d.Changes) Put(c.Type, c.Id, from.Get(c.Type, c.Id), null);
		}

		#endregion

		#region ================== Checks

		// Applies the delta whole or not at all. Creates get the key (seq, position in the delta).
		public bool TryApply(Delta d, long seq, out Clash[] clashes, List<TableUndo> undo)
		{
			List<Clash> found = new List<Clash>();
			if(undo == null) undo = new List<TableUndo>();
			int mark = undo.Count;

			// The delta on its own
			HashSet<ElementKey> named = new HashSet<ElementKey>();
			foreach(Change c in d.Changes)
			{
				RecordHeader h;
				Hash128 hash;
				string error = c.HeaderError(out h, out hash);
				if(error != null) found.Add(new Clash(ClashRule.Malformed, c.Type, c.Id, -1, 0, error));
				else if(!named.Add(c.Key)) found.Add(new Clash(ClashRule.Malformed, c.Type, c.Id, -1, 0, "named twice"));
			}
			if(found.Count > 0) { clashes = found.ToArray(); return false; }

			// Against the table as it stands
			foreach(Change c in d.Changes)
			{
				TableEntry e = Get(c.Type, c.Id);
				if(c.Kind == ChangeKind.Create)
				{
					KeyValuePair<int, long> by;
					if(e != null) found.Add(Named(ClashRule.IdInUse, e, null));
					else if(d.OwnOnly && removers != null && removers.TryGetValue(c.Key, out by) && by.Key != d.Peer) found.Add(Gone(ClashRule.LastWriter, c.Type, c.Id));
				}
				else if(e == null)
				{
					found.Add(Gone(ClashRule.PreviousHash, c.Type, c.Id));
				}
				else if(e.Hash != c.Previous)
				{
					found.Add(Named(ClashRule.PreviousHash, e, null));
				}
				else if(d.OwnOnly && e.WriterPeer != d.Peer)
				{
					// The same bytes as the sender expects, written by someone else since
					found.Add(Named(ClashRule.LastWriter, e, null));
				}
			}
			foreach(ReadEntry r in d.Reads)
			{
				TableEntry e = Get(r.Type, r.Id);
				if(e == null) found.Add(Gone(ClashRule.ReadSet, r.Type, r.Id));
				else if(e.Hash != r.Hash) found.Add(Named(ClashRule.ReadSet, e, null));
			}
			if(found.Count > 0) { clashes = found.ToArray(); return false; }

			// Apply, collecting the sidedefs whose owner may have changed
			List<long> sides = new List<long>();
			HashSet<long> sideseen = new HashSet<long>();
			for(int n = 0; n < d.Changes.Count; n++)
			{
				Change c = d.Changes[n];
				TableEntry old = Get(c.Type, c.Id);
				TableEntry entry = null;
				if(c.Kind != ChangeKind.Remove)
				{
					RecordHeader h;
					Hash128 hash;
					c.HeaderError(out h, out hash);
					entry = new TableEntry(c.Record, h, hash, old != null ? old.Key : new OrderKey(seq, n), d.Peer, seq);
				}
				Put(c.Type, c.Id, entry, undo);
				if(c.Type == RecordType.Linedef)
				{
					AddSides(sides, sideseen, old);
					AddSides(sides, sideseen, entry);
				}
				else if(c.Type == RecordType.Sidedef && c.Kind == ChangeKind.Create && sideseen.Add(c.Id))
				{
					sides.Add(c.Id);
				}
			}

			// The table with the delta applied
			foreach(Change c in d.Changes)
			{
				if(c.Kind == ChangeKind.Remove) CheckUnnamed(c.Type, c.Id, found);
				else CheckReferences(Get(c.Type, c.Id), found);
			}
			foreach(long s in sides) CheckOwner(s, found);
			CheckCounts(found);

			if(found.Count > 0)
			{
				Revert(undo, mark);
				clashes = found.ToArray();
				return false;
			}

			if(removers != null)
			{
				foreach(Change c in d.Changes)
				{
					if(c.Kind == ChangeKind.Remove) removers[c.Key] = new KeyValuePair<int, long>(d.Peer, seq);
					else if(c.Kind == ChangeKind.Create) removers.Remove(c.Key);
				}
			}
			clashes = null;
			return true;
		}

		// The reference rules over every entry, for a session start
		public Clash[] CheckAll()
		{
			List<Clash> found = new List<Clash>();
			for(int i = 0; i < TYPES; i++)
				foreach(TableEntry e in entries[i].Values) CheckReferences(e, found);
			foreach(TableEntry e in entries[Slot(RecordType.Sidedef)].Values) CheckOwner(e.Id, found);
			CheckCounts(found);
			return found.ToArray();
		}

		private static void AddSides(List<long> sides, HashSet<long> seen, TableEntry linedef)
		{
			if(linedef == null) return;
			if(linedef.Front != ElementId.None && seen.Add(linedef.Front)) sides.Add(linedef.Front);
			if(linedef.Back != ElementId.None && seen.Add(linedef.Back)) sides.Add(linedef.Back);
		}

		private void CheckReferences(TableEntry e, List<Clash> found)
		{
			if(e.Type == RecordType.Linedef)
			{
				CheckReference(e, RecordType.Vertex, e.Start, found);
				CheckReference(e, RecordType.Vertex, e.End, found);
				if(e.Front != ElementId.None) CheckReference(e, RecordType.Sidedef, e.Front, found);
				if(e.Back != ElementId.None) CheckReference(e, RecordType.Sidedef, e.Back, found);
				if(e.Front != ElementId.None && e.Front == e.Back) found.Add(Named(ClashRule.SameSide, e, null));
			}
			else if(e.Type == RecordType.Sidedef && e.Sector != ElementId.None)
			{
				CheckReference(e, RecordType.Sector, e.Sector, found);
			}
		}

		private void CheckReference(TableEntry from, RecordType type, long id, List<Clash> found)
		{
			if(Get(type, id) == null) found.Add(Gone(ClashRule.DanglingReference, type, id, "named by " + from.ElementKey));
		}

		// Nothing may still name a removed element
		private void CheckUnnamed(RecordType type, long id, List<Clash> found)
		{
			Dictionary<long, HashSet<long>> index;
			RecordType by;
			if(type == RecordType.Vertex) { index = linesofvertex; by = RecordType.Linedef; }
			else if(type == RecordType.Sidedef) { index = ownersofside; by = RecordType.Linedef; }
			else if(type == RecordType.Sector) { index = sidesofsector; by = RecordType.Sidedef; }
			else return;

			HashSet<long> set;
			if(!index.TryGetValue(id, out set)) return;
			foreach(long namer in set)
			{
				found.Add(Named(ClashRule.StillNamed, Get(by, namer), "names removed " + new ElementKey(type, id)));
				break;
			}
		}

		// A live sidedef is the front or back of exactly one linedef
		private void CheckOwner(long sidedef, List<Clash> found)
		{
			TableEntry e = Get(RecordType.Sidedef, sidedef);
			if(e == null) return;
			int owners = OwnersOfSide(sidedef).Count;
			if(owners != 1) found.Add(Named(ClashRule.Owner, e, owners + " linedefs name it"));
		}

		private void CheckCounts(List<Clash> found)
		{
			for(int i = 0; i < TYPES; i++)
				if(maxcount[i] > 0 && entries[i].Count > maxcount[i])
					found.Add(new Clash(ClashRule.Count, (RecordType)(i + 1), ElementId.None, -1, 0, entries[i].Count + " is over the format's " + maxcount[i]));
		}

		private static Clash Named(ClashRule rule, TableEntry e, string detail)
		{
			return new Clash(rule, e.Type, e.Id, e.WriterPeer, e.WriterSeq, detail);
		}

		private Clash Gone(ClashRule rule, RecordType type, long id, string detail = null)
		{
			KeyValuePair<int, long> by;
			if(removers != null && removers.TryGetValue(new ElementKey(type, id), out by))
				return new Clash(rule, type, id, by.Key, by.Value, detail == null ? "removed" : detail + ", removed");
			return new Clash(rule, type, id, -1, 0, detail == null ? "not in the table" : detail);
		}

		#endregion
	}
}
