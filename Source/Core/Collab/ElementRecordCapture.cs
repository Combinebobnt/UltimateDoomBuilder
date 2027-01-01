using System;
using CodeImp.DoomBuilder.Map;

namespace CodeImp.DoomBuilder.Collab
{
	// The editor side of a record: reading it from a live element
	internal sealed partial class ElementRecord
	{
		// The live element's record, with its references named by the registry
		public static ElementRecord Capture(MapElement e, ElementRegistry registry)
		{
			ElementRecord r = new ElementRecord();
			r.Id = IdOf(registry, e);
			r.State = ImageCodec.Capture(e);
			r.Type = r.State.Type;
			if(e is Linedef)
			{
				Linedef l = (Linedef)e;
				r.Start = IdOf(registry, l.Start);
				r.End = IdOf(registry, l.End);
				r.Front = l.Front == null ? ElementId.None : IdOf(registry, l.Front);
				r.Back = l.Back == null ? ElementId.None : IdOf(registry, l.Back);
			}
			else if(e is Sidedef)
			{
				Sidedef sd = (Sidedef)e;
				r.Sector = sd.Sector == null ? ElementId.None : IdOf(registry, sd.Sector);
			}
			return r;
		}

		private static long IdOf(ElementRegistry registry, MapElement e)
		{
			long id;
			if(!registry.TryGetId(e, out id)) throw new InvalidOperationException(e.ElementType + " " + e.Index + " has no ID");
			return id;
		}
	}
}
