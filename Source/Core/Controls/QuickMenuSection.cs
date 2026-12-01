using System;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.VisualModes;

namespace CodeImp.DoomBuilder.Controls
{
	// One block of the Visual mode quick menu strip; its control's GetPreferredSize sizes it
	public sealed class QuickMenuSection
	{
		public string Name { get; private set; }
		public string Title { get; private set; }
		public Control Control { get; private set; }
		public Func<EditMode, bool> AppliesTo { get; set; }
		internal event EventHandler LayoutRequested;

		public QuickMenuSection(string name, string title, Control control)
		{
			if(control == null) throw new ArgumentNullException("control");
			Name = name;
			Title = title;
			Control = control;
			AppliesTo = mode => mode is VisualMode;
		}

		// The section's preferred size changed
		public void RequestLayout()
		{
			if(LayoutRequested != null) LayoutRequested(this, EventArgs.Empty);
		}
	}
}
