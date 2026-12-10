#region ================== Namespaces

using System;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Mono sends F1's WM_HELP to the focused control and never bubbles HelpRequested to the form,
	// so forms with a help handler raise it themselves from ProcessCmdKey.
	public static class MonoHelpKey
	{
		public static readonly bool Enabled = Type.GetType("Mono.Runtime") != null;

		private const int WM_HELP = 0x53;

		private sealed class State
		{
			public bool WmHelpSeen;
		}

		private static readonly ConditionalWeakTable<Form, State> states = new ConditionalWeakTable<Form, State>();

		// Call from the form's WndProc: a WM_HELP the form got itself already ran its handler
		public static void NoteMessage(Form form, ref Message m)
		{
			if(!Enabled || form == null || m.Msg != WM_HELP) return;
			states.GetOrCreateValue(form).WmHelpSeen = true;
		}

		// Call from the form's ProcessCmdKey; true means raise OnHelpRequested
		public static bool ShouldRaise(Form form, Keys keyData)
		{
			if(!Enabled || form == null) return false;
			State state = states.GetOrCreateValue(form);
			bool seen = state.WmHelpSeen;
			state.WmHelpSeen = false;
			return keyData == Keys.F1 && !seen;
		}
	}
}
