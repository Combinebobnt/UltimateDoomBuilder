#region ================== Namespaces

using System;
using System.Collections;
using System.Reflection;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Controls
{
	// Mono's RemoveFromValidationChain finds a removed control in the form's postponed validation chain
	// but removes it from the nested container's own chain, which is null, and throws. This purges first.
	internal static class ValidationChainGuard
	{
		internal static readonly bool Enabled = Type.GetType("Mono.Runtime") != null;

		// Null when disabled or when this Mono build has no such field, which makes Forget a no-op
		private static readonly FieldInfo chainfield = (Enabled ? typeof(ContainerControl).GetField("pending_validation_chain", BindingFlags.NonPublic | BindingFlags.Instance) : null);

		// Drops the control and its subtree from its form's chain; call while it is still parented
		internal static void Forget(Control removed)
		{
			if(chainfield == null || removed == null) return;
			Form form = removed.FindForm();
			if(form == null) return;
			ArrayList chain = chainfield.GetValue(form) as ArrayList;
			if(chain == null) return;

			for(int i = chain.Count - 1; i >= 0; i--)
			{
				Control c = chain[i] as Control;
				if(c == removed || (c != null && removed.Contains(c))) chain.RemoveAt(i);
			}

			// Mono's own removal clears an emptied chain the same way
			if(chain.Count == 0) chainfield.SetValue(form, null);
		}
	}
}
