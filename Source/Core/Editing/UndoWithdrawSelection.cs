using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Map;

namespace CodeImp.DoomBuilder.Editing
{
	internal sealed class UndoWithdrawSelection
	{
		private Selection current;

		internal void Record(int ticket, MapSet map) { Record(ticket, map, null); }

		// With a registry the selection is kept by element ID: in a shared session indices move under the level
		internal void Record(int ticket, MapSet map, ElementRegistry ids) { current = new Selection(ticket, map, ids); }
		internal void Invalidate() { current = null; }

		internal Selection Take(int ticket)
		{
			if(current == null || current.Ticket != ticket) return null;
			Selection result = current;
			current = null;
			return result;
		}

		internal sealed class Selection
		{
			internal readonly int Ticket;
			private readonly ElementRegistry ids;
			private readonly long[] vertices, lines, sectors, things;

			internal Selection(int ticket, MapSet map, ElementRegistry ids)
			{
				Ticket = ticket;
				this.ids = ids;
				vertices = Capture(map.SelectedVertices);
				lines = Capture(map.SelectedLinedefs);
				sectors = Capture(map.SelectedSectors);
				things = Capture(map.SelectedThings);
			}

			// Playback can recreate an element at its old index. Keep selection order, not object references.
			private long[] Capture<T>(LinkedList<T> selected) where T : SelectableElement
			{
				if(selected.Count == 0) return Array.Empty<long>();
				long[] keys = new long[selected.Count];
				int i = 0;
				foreach(T element in selected)
				{
					long id = ElementId.None;
					if(ids != null) ids.TryGetId(element, out id);
					keys[i++] = ids != null ? id : element.Index;
				}
				return keys;
			}

			internal int Apply(MapSet map)
			{
				return Select<Vertex>(vertices, map.GetVertexByIndex) + Select<Linedef>(lines, map.GetLinedefByIndex)
					+ Select<Sector>(sectors, map.GetSectorByIndex) + Select<Thing>(things, map.GetThingByIndex);
			}

			private int Select<T>(long[] keys, Func<int, T> byindex) where T : SelectableElement
			{
				int skipped = 0;
				foreach(long key in keys)
				{
					T element;
					if(ids != null) element = ids.Find<T>(key);
					else element = key < 0 ? null : byindex((int)key);
					if(element == null || element.IsDisposed) skipped++;
					else element.Selected = true;
				}
				return skipped;
			}
		}
	}
}
