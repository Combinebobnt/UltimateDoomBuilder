namespace CodeImp.DoomBuilder.Map
{
	// Hears of every element a map adds, removes or is about to change
	internal interface IMapSetObserver
	{
		// A new element, from its constructor: it is not in the map's array yet
		void Added(MapElement e);

		// An element about to change or being removed
		void Touched(MapElement e);
	}
}
