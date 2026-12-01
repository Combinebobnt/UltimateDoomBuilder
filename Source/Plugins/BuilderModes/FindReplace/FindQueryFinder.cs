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
	}
}
