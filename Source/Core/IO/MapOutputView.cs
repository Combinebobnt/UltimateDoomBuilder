#region ================== Namespaces

using System.Collections.Generic;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.IO
{
	// What a writer emits beyond the set itself: the sidedef order and the things written with no flags
	internal sealed class MapOutputView
	{
		private static readonly ICollection<Thing> nothing = new Thing[0];

		internal IList<Sidedef> Sidedefs { get; private set; }
		internal ICollection<Thing> ClearedFlags { get; private set; }

		internal MapOutputView(IList<Sidedef> sidedefs, ICollection<Thing> clearedflags)
		{
			Sidedefs = sidedefs;
			ClearedFlags = clearedflags ?? nothing;
		}

		// The set written as it is: array order, nothing cleared
		internal static MapOutputView Plain(MapSet map)
		{
			return new MapOutputView(new List<Sidedef>(map.Sidedefs), nothing);
		}

		internal bool IsCleared(Thing t)
		{
			return ClearedFlags.Count > 0 && ClearedFlags.Contains(t);
		}
	}
}
