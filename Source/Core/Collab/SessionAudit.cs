using System.Collections.Generic;
using CodeImp.DoomBuilder.Map;

namespace CodeImp.DoomBuilder.Collab
{
	// Finding changes nobody marked: before a batch is applied, and as a repeating pass over the whole map
	internal sealed partial class PeerSession
	{
		private static readonly RecordType[] AuditOrder = { RecordType.Vertex, RecordType.Linedef, RecordType.Sidedef, RecordType.Sector, RecordType.Thing };

		// Where the sliced pass stands: a type and an index into its array
		private int audittype;
		private int auditindex;

		// Compares every named element with the expected table; a difference leaves as a delta of its own, which is returned
		private Delta CheckBeforeApply(KeyList targets) { return Flush(targets); }

		// One whole pass in one call, so it is exact. Returns how many elements it found changed.
		public int AuditAll()
		{
			audittype = 0;
			auditindex = 0;
			int found;
			AuditStep(int.MaxValue, out found);
			return found;
		}

		// Compares live elements with the expected table until their cost passes the budget. True when this call ended a pass.
		public bool AuditStep(int budget)
		{
			int found;
			return AuditStep(budget, out found);
		}

		// A sort or a removal between slices can carry an element across the cursor: the next pass meets it
		private bool AuditStep(int budget, out int found)
		{
			Flush();
			found = 0;
			bool passended = false;
			KeyList missing = null;
			long done = 0;
			while(done < budget)
			{
				if(audittype >= AuditOrder.Length)
				{
					// An ID with no element shows as a count that differs
					missing = FindMissing();
					found += missing.Count;
					audittype = 0;
					auditindex = 0;
					passended = true;
					break;
				}

				RecordType type = AuditOrder[audittype];
				if(auditindex >= LiveCount(type))
				{
					audittype++;
					auditindex = 0;
					continue;
				}

				MapElement e = LiveAt(type, auditindex++);
				done += AuditElementCost;
				long id;
				if(!registry.TryGetId(e, out id))
				{
					// An element with no ID: it is sent as a creation
					id = registry.NewId(e.ElementType);
					registry.Bind(e, id, registry.NewPendingKey());
				}
				else
				{
					TableEntry entry = expected.Get(type, id);
					if(entry != null) done += entry.Record.Length;
					if(entry != null && LiveRecord.Same(e, registry, scratch, entry.Record)) continue;
				}
				taps.Mark(e);
				sink.AuditFound(type, id);
				found++;
			}

			// Never null: what the audit found is no tool's marked edit, so the history files it under no undo level
			if(taps.Count > 0 || (missing != null && missing.Count > 0)) Flush(missing ?? new KeyList());
			return passended;
		}

		private KeyList FindMissing()
		{
			KeyList missing = new KeyList();
			foreach(RecordType type in AuditOrder)
			{
				if(LiveCount(type) == expected.Count(type)) continue;
				List<long> ids = new List<long>();
				foreach(TableEntry entry in expected.Entries(type))
				{
					MapElement e = registry.Find(type, entry.Id);
					if(e == null || e.IsDisposed) ids.Add(entry.Id);
				}
				ids.Sort();
				foreach(long id in ids)
				{
					missing.Add(type, id);
					sink.AuditFound(type, id);
				}
			}
			return missing;
		}

		private int LiveCount(RecordType type)
		{
			switch(type)
			{
				case RecordType.Vertex: return map.Vertices.Count;
				case RecordType.Linedef: return map.Linedefs.Count;
				case RecordType.Sidedef: return map.Sidedefs.Count;
				case RecordType.Sector: return map.Sectors.Count;
				default: return map.Things.Count;
			}
		}

		private MapElement LiveAt(RecordType type, int index)
		{
			switch(type)
			{
				case RecordType.Vertex: return map.GetVertexByIndex(index);
				case RecordType.Linedef: return map.GetLinedefByIndex(index);
				case RecordType.Sidedef: return map.GetSidedefByIndex(index);
				case RecordType.Sector: return map.GetSectorByIndex(index);
				default: return map.GetThingByIndex(index);
			}
		}
	}
}
