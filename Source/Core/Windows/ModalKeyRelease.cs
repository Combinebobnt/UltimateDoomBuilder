using System;
using System.Windows.Forms;

namespace CodeImp.DoomBuilder.Windows
{
	// Mono disables and re-enables the owner around ShowDialog without deactivating it.
	// Release keys at both edges as Deactivate and Activated do on Windows.
	internal static class ModalKeyRelease
	{
		internal static readonly bool Enabled = Type.GetType("Mono.Runtime") != null;

		internal static void Attach(Form form, System.Action release)
		{
			if(!Enabled) return;
			form.EnabledChanged += (s, e) =>
			{
				// The external chooser releases keys itself after removing its input filter.
				if(InputBlocker.Active == 0) release();
			};
		}
	}
}
