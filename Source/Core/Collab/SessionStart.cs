using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Map;

namespace CodeImp.DoomBuilder.Collab
{
	// One element that keeps a map from starting a session
	internal sealed class StartRefusal
	{
		public readonly RecordType Type;
		public readonly int Index;
		public readonly string Reason;

		public StartRefusal(RecordType type, int index, string reason)
		{
			Type = type;
			Index = index;
			Reason = reason;
		}

		public override string ToString() { return Type + " " + Index + ": " + Reason; }
	}

	// A whole map as the entries a session starts with, or the list of what refuses
	internal sealed class SessionStartResult
	{
		public readonly List<TableEntry> Entries = new List<TableEntry>();
		public readonly List<StartRefusal> Refusals = new List<StartRefusal>();

		// A map with refusals does not start a session; nothing is normalized
		public bool Ok { get { return Refusals.Count == 0; } }
	}

	internal static class SessionStart
	{
		// The records of every element in session order, each checked by the parser and all of them by the table's reference rules
		public static SessionStartResult Capture(MapSet map, ElementRegistry registry, ImageLimits limits)
		{
			SessionStartResult result = new SessionStartResult();
			ImageWriter w = new ImageWriter(1024);
			foreach(Vertex v in map.Vertices) Add(result, v, registry, limits, w);
			foreach(Linedef l in map.Linedefs) Add(result, l, registry, limits, w);
			foreach(Sidedef sd in map.Sidedefs) Add(result, sd, registry, limits, w);
			foreach(Sector s in map.Sectors) Add(result, s, registry, limits, w);
			foreach(Thing t in map.Things) Add(result, t, registry, limits, w);
			if(!result.Ok) return result;

			ImageTable table = new ImageTable(limits, false);
			foreach(TableEntry e in result.Entries) table.AddStart(e);
			foreach(Clash c in table.CheckAll())
			{
				MapElement e = c.Id == ElementId.None ? null : registry.Find(c.Type, c.Id);
				result.Refusals.Add(new StartRefusal(c.Type, e == null ? -1 : e.Index, c.Rule + (c.Detail == null ? "" : ": " + c.Detail)));
			}
			return result;
		}

		private static void Add(SessionStartResult result, MapElement e, ElementRegistry registry, ImageLimits limits, ImageWriter w)
		{
			RecordType type = ElementRegistry.RecordTypeOf(e.ElementType);
			byte[] record;
			try
			{
				LiveRecord.Write(e, registry, w);
				record = w.ToArray();
			}
			catch(Exception ex)
			{
				result.Refusals.Add(new StartRefusal(type, e.Index, ex.Message));
				return;
			}

			ElementRecord parsed;
			string error;
			if(!ElementRecord.TryParse(record, limits, out parsed, out error))
			{
				result.Refusals.Add(new StartRefusal(type, e.Index, error));
				return;
			}
			result.Entries.Add(TableEntry.FromRecord(record, registry.KeyOf(e), 0, 0));
		}
	}
}
