using CodeImp.DoomBuilder.Map;

namespace CodeImp.DoomBuilder.BuilderModes
{
	// Selects and plots results that came from the Query tab or Show usages; never listed in the Field tab
	[FindReplace("Query", BrowseButton = false)]
	internal class FindQueryFinder : BaseFindMapElement
	{
		public override bool DetermineVisiblity()
		{
			return false;
		}

		public override bool CanReplace()
		{
			return false;
		}

		// Row titles in the Field finders' style: "Thing 12 (Imp)", "Sidedef 3 (front of linedef 1)"
		internal static string TitleFor(MapElement e)
		{
			if(e is Thing)
			{
				Thing t = (Thing)e;
				return "Thing " + t.Index + " (" + General.Map.Data.GetThingInfo(t.Type).Title + ")";
			}
			if(e is Sidedef)
			{
				Sidedef sd = (Sidedef)e;
				return "Sidedef " + sd.Index + " (" + (sd.IsFront ? "front" : "back") + " of linedef " + sd.Line.Index + ")";
			}
			if(e is Linedef) return "Linedef " + e.Index;
			if(e is Sector) return "Sector " + e.Index;
			if(e is Vertex) return "Vertex " + e.Index;
			return e.ToString();
		}
	}
}
