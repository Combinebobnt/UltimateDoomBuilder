using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;

namespace CodeImp.DoomBuilder.Collab
{
	// The session cannot go on from here; a resync is the only way back
	internal sealed class SessionFaultException : Exception
	{
		public SessionFaultException(string message) : base(message) { }
	}

	// A live element's record, written into a reused buffer
	internal static class LiveRecord
	{
		// Throws on an unbound reference or a field value the image cannot hold
		public static void Write(MapElement e, ElementRegistry registry, ImageWriter w)
		{
			w.Reset();
			ElementRecord.Capture(e, registry).Encode(w);
		}

		// Whether the live element's record equals the bytes; an element that cannot be captured equals nothing
		public static bool Same(MapElement e, ElementRegistry registry, ImageWriter w, byte[] record)
		{
			try
			{
				Write(e, registry, w);
			}
			catch(Exception)
			{
				return false;
			}
			return w.SameAs(record, 0, record.Length);
		}
	}

	// An ordered list of element keys that holds each key once
	internal sealed class KeyList
	{
		private readonly List<ElementKey> list = new List<ElementKey>();
		private readonly HashSet<ElementKey> set = new HashSet<ElementKey>();

		public int Count { get { return list.Count; } }
		public ElementKey this[int index] { get { return list[index]; } }
		public bool Contains(ElementKey key) { return set.Contains(key); }

		public bool Add(ElementKey key)
		{
			if(!set.Add(key)) return false;
			list.Add(key);
			return true;
		}

		public void Add(RecordType type, long id) { Add(new ElementKey(type, id)); }

		public void AddChanges(Delta d)
		{
			foreach(Change c in d.Changes) Add(c.Key);
		}

		public ElementKey[] ToArray() { return list.ToArray(); }
	}

	// Brings live elements to a table's state with the fewest map writes
	internal static class SessionApply
	{
		private static readonly RecordType[] RemoveOrder = { RecordType.Sidedef, RecordType.Linedef, RecordType.Sector, RecordType.Vertex, RecordType.Thing };

		// Writes only the named elements that differ from the table, and returns how many it wrote.
		// An element that already equals its entry is never touched, so it stays selected and stays the same object.
		public static int Run(MapSet map, ElementRegistry registry, SessionTaps taps, ImageTable table, KeyList dirty, ImageLimits limits, ImageWriter scratch)
		{
			List<TableEntry> create = new List<TableEntry>();
			List<TableEntry> change = new List<TableEntry>();
			List<MapElement> remove = new List<MapElement>();
			for(int i = 0; i < dirty.Count; i++)
			{
				ElementKey key = dirty[i];
				TableEntry entry = table.Get(key);
				MapElement live = registry.Find(key.Type, key.Id);
				if(live != null && live.IsDisposed)
				{
					registry.Unbind(live);
					live = null;
				}

				if(entry == null) { if(live != null) remove.Add(live); }
				else if(live == null) create.Add(entry);
				else
				{
					// Removed and brought back within one batch, the same object stands at a new place in the order
					registry.AdoptKey(live, entry.Key);
					if(!LiveRecord.Same(live, registry, scratch, entry.Record)) change.Add(entry);
				}
			}
			if(create.Count + change.Count + remove.Count == 0) return 0;

			// Nothing is written unless every record reads
			Dictionary<TableEntry, ElementRecord> records = new Dictionary<TableEntry, ElementRecord>();
			foreach(TableEntry entry in create) records.Add(entry, Parse(entry, limits));
			foreach(TableEntry entry in change) records.Add(entry, Parse(entry, limits));

			// Creation comes before removal, so the batch must fit beside what is live
			CheckRoom(map.Vertices.Count, create, RecordType.Vertex, limits == null ? 0 : limits.MaxVertices, limits);
			CheckRoom(map.Linedefs.Count, create, RecordType.Linedef, limits == null ? 0 : limits.MaxLinedefs, limits);
			CheckRoom(map.Sidedefs.Count, create, RecordType.Sidedef, limits == null ? 0 : limits.MaxSidedefs, limits);
			CheckRoom(map.Sectors.Count, create, RecordType.Sector, limits == null ? 0 : limits.MaxSectors, limits);
			CheckRoom(map.Things.Count, create, RecordType.Thing, limits == null ? 0 : limits.MaxThings, limits);

			List<KeyValuePair<TableEntry, MapElement>> written = new List<KeyValuePair<TableEntry, MapElement>>();
			bool autoremove = map.AutoRemove;
			taps.Suspend();
			map.AutoRemove = false;
			map.BeginAddRemove();
			try
			{
				// Elements that name nothing first, then linedefs on their vertices, then sidedefs on their linedef and sector
				foreach(TableEntry entry in create)
				{
					MapElement e;
					if(entry.Type == RecordType.Vertex)
					{
						VertexState s = (VertexState)records[entry].State;
						e = map.CreateVertex(new Vector2D(s.X, s.Y));
					}
					else if(entry.Type == RecordType.Sector) e = map.CreateSector();
					else if(entry.Type == RecordType.Thing) e = map.CreateThing();
					else continue;
					Bind(registry, e, entry, written);
				}
				foreach(TableEntry entry in create)
				{
					if(entry.Type != RecordType.Linedef) continue;
					Linedef l = map.CreateLinedef(Need<Vertex>(registry, RecordType.Vertex, entry.Start, entry), Need<Vertex>(registry, RecordType.Vertex, entry.End, entry));
					Bind(registry, l, entry, written);
				}
				foreach(TableEntry entry in create)
				{
					if(entry.Type != RecordType.Sidedef) continue;
					long owner;
					bool front;
					if(!table.TryGetOwner(entry.Id, out owner, out front)) throw new SessionFaultException(entry.ElementKey + " has no one owner in the table");
					Sector sector = entry.Sector == ElementId.None ? null : Need<Sector>(registry, RecordType.Sector, entry.Sector, entry);
					Sidedef sd = map.CreateSidedef(Need<Linedef>(registry, RecordType.Linedef, owner, entry), front, sector);
					Bind(registry, sd, entry, written);
				}
				foreach(TableEntry entry in change) written.Add(new KeyValuePair<TableEntry, MapElement>(entry, registry.Find(entry.Type, entry.Id)));

				foreach(KeyValuePair<TableEntry, MapElement> w in written) ImageCodec.Apply(records[w.Key].State, w.Value);

				// A new or changed linedef can take over a sidedef that exists
				foreach(KeyValuePair<TableEntry, MapElement> w in written)
				{
					TableEntry entry = w.Key;
					if(entry.Type == RecordType.Linedef)
					{
						Linedef l = (Linedef)w.Value;
						Vertex start = Need<Vertex>(registry, RecordType.Vertex, entry.Start, entry);
						Vertex end = Need<Vertex>(registry, RecordType.Vertex, entry.End, entry);
						if(l.Start != start) l.SetStartVertex(start);
						if(l.End != end) l.SetEndVertex(end);
						l.AttachFrontP(entry.Front == ElementId.None ? null : Need<Sidedef>(registry, RecordType.Sidedef, entry.Front, entry));
						l.AttachBackP(entry.Back == ElementId.None ? null : Need<Sidedef>(registry, RecordType.Sidedef, entry.Back, entry));
					}
					else if(entry.Type == RecordType.Sidedef)
					{
						Sidedef sd = (Sidedef)w.Value;
						Sector sector = entry.Sector == ElementId.None ? null : Need<Sector>(registry, RecordType.Sector, entry.Sector, entry);
						if(sd.Sector != sector) sd.SetSectorP(sector);
					}
				}

				foreach(RecordType type in RemoveOrder)
				{
					foreach(MapElement e in remove)
					{
						if(ElementRegistry.RecordTypeOf(e.ElementType) != type) continue;
						registry.Unbind(e);
						e.Dispose();
					}
				}
			}
			finally
			{
				map.EndAddRemove();
				map.AutoRemove = autoremove;
				taps.Resume();
			}

			// What was written must read back as the table's bytes
			foreach(KeyValuePair<TableEntry, MapElement> w in written)
				if(!LiveRecord.Same(w.Value, registry, scratch, w.Key.Record)) throw new SessionFaultException(w.Key.ElementKey + " does not read back as it was written");

			return written.Count + remove.Count;
		}

		private static ElementRecord Parse(TableEntry entry, ImageLimits limits)
		{
			ElementRecord record;
			string error;
			if(!ElementRecord.TryParse(entry.Record, limits, out record, out error)) throw new SessionFaultException(entry.ElementKey + " cannot be applied: " + error);
			return record;
		}

		private static void CheckRoom(int live, List<TableEntry> create, RecordType type, int max, ImageLimits limits)
		{
			if(limits == null || !limits.CheckFormat || max <= 0) return;
			int creates = 0;
			foreach(TableEntry entry in create) if(entry.Type == type) creates++;
			if(creates > 0 && (long)live + creates > max) throw new SessionFaultException("The batch passes the format's " + max + " " + type + " elements on the way");
		}

		private static void Bind(ElementRegistry registry, MapElement e, TableEntry entry, List<KeyValuePair<TableEntry, MapElement>> written)
		{
			if(e == null) throw new SessionFaultException(entry.ElementKey + " could not be created");

			// A pending creation's table key orders nothing
			registry.Bind(e, entry.Id, entry.Key.IsPending ? registry.NewPendingKey() : entry.Key);
			written.Add(new KeyValuePair<TableEntry, MapElement>(entry, e));
		}

		private static T Need<T>(ElementRegistry registry, RecordType type, long id, TableEntry by) where T : MapElement
		{
			MapElement e = registry.Find(type, id);
			if(e == null || e.IsDisposed) throw new SessionFaultException(by.ElementKey + " names " + new ElementKey(type, id) + ", which is not in the map");
			return (T)e;
		}
	}
}
