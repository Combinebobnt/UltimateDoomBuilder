using System;
using System.Windows.Forms;

namespace CodeImp.DoomBuilder.Windows
{
	// Mono can route a key's release to an owned form that never took activation, leaving the
	// main window's action begun. Forward only releases of keys the main window saw pressed.
	internal static class OwnedFormKeyRelease
	{
		internal static bool Forward(KeyEventArgs e, Func<int, bool> isheld, System.Action<KeyEventArgs> release)
		{
			if(!isheld((int)e.KeyCode)) return false;
			release(new KeyEventArgs(e.KeyData));
			return true;
		}
	}
}
