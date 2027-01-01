using System.Collections.Generic;
using CodeImp.DoomBuilder.Map;

namespace CodeImp.DoomBuilder.Collab
{
	// The session's ear on a map: an ordered list of the elements touched since the last flush. Carries no content.
	internal sealed class SessionTaps : IMapSetObserver
	{
		private readonly ElementRegistry registry;
		private List<MapElement> touched = new List<MapElement>();
		private int suspended;

		public SessionTaps(ElementRegistry registry) { this.registry = registry; }

		public int Count { get { return touched.Count; } }
		public bool IsSuspended { get { return suspended > 0; } }

		// While the session itself writes to the map
		public void Suspend() { suspended++; }
		public void Resume() { suspended--; }

		// Binds an ID and a pending order key at once, so creation order is tap order
		public void Added(MapElement e)
		{
			if(suspended > 0) return;
			registry.Bind(e, registry.NewId(e.ElementType), registry.NewPendingKey());
			e.SessionTouched = true;
			touched.Add(e);
		}

		// An element with no ID is not the session's: the temporary test-start thing
		public void Touched(MapElement e)
		{
			if(e.SessionTouched || suspended > 0) return;
			Mark(e);
		}

		// The session's own mark, heard even while suspended
		public void Mark(MapElement e)
		{
			if(e.SessionTouched || !registry.IsBound(e)) return;
			e.SessionTouched = true;
			touched.Add(e);
		}

		// Hands over the list in tap order and starts a new one
		public List<MapElement> Take()
		{
			List<MapElement> taken = touched;
			touched = new List<MapElement>();
			foreach(MapElement e in taken) e.SessionTouched = false;
			return taken;
		}
	}
}
