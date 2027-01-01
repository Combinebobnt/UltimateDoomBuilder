#region ================== Namespaces

using System;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// The main window's toolbars. Mono queues a mouse move at the enter point after an enter; handled after the leave
	// (a dialog closing over a button), it would select the button and start its tooltip away from it, so it is dropped.
	internal sealed class MainToolStrip : ToolStrip
	{
#if MONO_WINFORMS
		#region ================== Variables

		private bool pointerleft; // A leave arrived with no enter since

		#endregion

		#region ================== Events

		protected override void OnMouseEnter(EventArgs e)
		{
			pointerleft = false;
			base.OnMouseEnter(e);
		}

		protected override void OnMouseLeave(EventArgs e)
		{
			pointerleft = true;
			base.OnMouseLeave(e);
		}

		protected override void OnMouseMove(MouseEventArgs e)
		{
			// A drag holds the capture and gets no leave, so its moves outside the strip still pass
			if(pointerleft && !Capture && !ClientRectangle.Contains(PointToClient(MousePosition))) return;
			pointerleft = false;
			base.OnMouseMove(e);
		}

		#endregion
#endif
	}
}
