using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Map;

namespace CodeImp.DoomBuilder.Collab
{
	// The link between a shared session and one mapper's undo history: levels name elements by ID while it stands
	internal sealed class UndoSessionGuard : ISessionHistory
	{
		private readonly UndoManager undo;
		private readonly ElementRegistry registry;
		private long nextstamp = 1;

		public PeerSession Session { get; private set; }
		public ElementRegistry Registry { get { return registry; } }

		private UndoSessionGuard(UndoManager undo, ElementRegistry registry)
		{
			this.undo = undo;
			this.registry = registry;
		}

		// Clears the history, which names elements by index, and joins the map to the session
		public static UndoSessionGuard Join(UndoManager undo, MapSet map, ElementRegistry registry, int peer, IList<TableEntry> start, ImageLimits limits,
			ISessionSink sink, Action<Delta> send, Action afterapply)
		{
			UndoSessionGuard guard = new UndoSessionGuard(undo, registry);
			undo.BeginSession(guard);
			try
			{
				guard.Session = new PeerSession(map, registry, peer, start, limits, sink, send, afterapply, guard);
			}
			catch
			{
				undo.EndSession();
				throw;
			}
			return guard;
		}

		// Stops listening and clears the history again: its levels name IDs no one will hold
		public void Leave()
		{
			Session.Close();
			undo.EndSession();
		}

		public void BeginWrite() { undo.BeginSessionWrite(); }
		public void EndWrite() { undo.EndSessionWrite(); }

		// An edit takes the next stamp; a level recorded during playback takes the stamp of the level played
		internal UndoLevelInfo NewLevel(UndoSnapshot origin)
		{
			if(origin != null && origin.Session != null) return new UndoLevelInfo(origin.Session.Stamp, origin);
			return new UndoLevelInfo(nextstamp++, null);
		}

		// The element's ID for a record. One with none makes the level unplayable instead of throwing inside an edit.
		internal long IdFor(MapElement e, UndoSnapshot level)
		{
			long id;
			if(e != null && registry.TryGetId(e, out id)) return id;
			if(level != null && level.Session != null) level.Session.Faulted = true;
			return ElementId.None;
		}

		// The live element a record names
		internal T Need<T>(long id) where T : MapElement
		{
			T e = registry.Find<T>(id);
			if(e == null || e.IsDisposed) throw new InvalidOperationException("An undo record names " + typeof(T).Name + " " + ElementId.PeerOf(id) + ":" + ElementId.CounterOf(id) + ", which is not in the map");
			return e;
		}

		// The same for a reference that may be empty
		internal T NeedOrNone<T>(long id) where T : MapElement
		{
			return id == ElementId.None ? null : Need<T>(id);
		}

		// The next element of the type the map creates is this one coming back
		internal void Reviving(RecordType type, long id)
		{
			MapElement holder = registry.Find(type, id);
			if(!ElementId.IsWellFormed(id) || (holder != null && !holder.IsDisposed))
				throw new InvalidOperationException("An undo record brings back " + new ElementKey(type, id) + ", which " + (holder == null ? "is no ID" : "is in the map"));
			Session.Taps.ReviveNext(type, id);
		}

		internal T Revived<T>(T e, long id) where T : MapElement
		{
			long bound;
			bool taken = Session.Taps.EndRevive();
			if(e == null || !taken || !registry.TryGetId(e, out bound) || bound != id)
				throw new InvalidOperationException("An undo record could not bring back " + typeof(T).Name + " " + ElementId.PeerOf(id) + ":" + ElementId.CounterOf(id));
			return e;
		}
	}
}
