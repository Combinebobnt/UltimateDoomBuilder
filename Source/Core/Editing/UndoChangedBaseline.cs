namespace CodeImp.DoomBuilder.Editing
{
	// Whether the map was unchanged when the newest undo level was created, so withdrawing exactly
	// that level can make it unchanged again. Never touches the map.
	internal sealed class UndoChangedBaseline
	{
		#region ================== Variables

		private int ticket;
		private bool waschanged;
		private bool valid;

		#endregion

		#region ================== Methods

		public void Record(int levelticket, bool mapwaschanged)
		{
			ticket = levelticket;
			waschanged = mapwaschanged;
			valid = true;
		}

		// A save, an undo or redo, a history clear or a change no undo level holds
		public void Invalidate()
		{
			valid = false;
		}

		public bool ShouldClear(int withdrawnticket)
		{
			return valid && !waschanged && (ticket == withdrawnticket);
		}

		#endregion
	}
}
