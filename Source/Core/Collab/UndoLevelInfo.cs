using CodeImp.DoomBuilder.Editing;

namespace CodeImp.DoomBuilder.Collab
{
	// What a shared session keeps beside one undo level
	internal sealed class UndoLevelInfo
	{
		// The level's place in this mapper's own edit order. A level recorded while another plays back takes that one's.
		public readonly long Stamp;

		// The level whose playback recorded this one; null for an edit
		public readonly UndoSnapshot Origin;

		// A record met an element with no ID, so the level cannot be played
		public bool Faulted;

		public UndoLevelInfo(long stamp, UndoSnapshot origin)
		{
			Stamp = stamp;
			Origin = origin;
		}
	}
}
