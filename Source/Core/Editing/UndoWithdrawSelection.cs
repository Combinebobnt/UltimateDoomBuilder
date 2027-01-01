using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Map;

namespace CodeImp.DoomBuilder.Editing
{
	internal sealed class UndoWithdrawSelection
	{
		private Selection current;

		internal void Record(int ticket, MapSet map) { current = new Selection(ticket, map); }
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
			private readonly int[] vertices, lines, sectors, things;

			internal Selection(int ticket, MapSet map)
			{
				Ticket = ticket;
				vertices = Capture(map.SelectedVertices);
				lines = Capture(map.SelectedLinedefs);
				sectors = Capture(map.SelectedSectors);
				things = Capture(map.SelectedThings);
			}

			// Playback can recreate an element at its old index. Keep selection order, not object references.
			private static int[] Capture<T>(LinkedList<T> selected) where T : SelectableElement
			{
				if(selected.Count == 0) return Array.Empty<int>();
				int[] indices = new int[selected.Count];
				int i = 0;
				foreach(T element in selected) indices[i++] = element.Index;
				return indices;
			}

			internal int Apply(MapSet map)
			{
				return Select(vertices, map.GetVertexByIndex) + Select(lines, map.GetLinedefByIndex)
					+ Select(sectors, map.GetSectorByIndex) + Select(things, map.GetThingByIndex);
			}

			private static int Select(int[] indices, Func<int, SelectableElement> lookup)
			{
				int skipped = 0;
				foreach(int index in indices)
				{
					SelectableElement element = index < 0 ? null : lookup(index);
					if(element == null || element.IsDisposed) skipped++;
					else element.Selected = true;
				}
				return skipped;
			}
		}
	}
}
