using System;
using System.Windows.Forms;
using CodeImp.DoomBuilder.IO;

namespace CodeImp.DoomBuilder.TagRange
{
	public partial class ToolsForm : Form
	{
		bool buttonontoolbar;
		ToolStripMenuItem tagrangeitem;
		
		// Constructor
		public ToolsForm()
		{
			InitializeComponent();
			buttonontoolbar = false;
			tagrangeitem = new ToolStripMenuItem(tagrangebutton.Text, tagrangebutton.Image) { Tag = tagrangebutton.Tag };
			tagrangeitem.Click += InvokeTaggedAction;

			// Mono fix
#if MONO_WINFORMS
			toolstrip.Items.Clear();
#endif
		}
		
		// This invokes an action from control event
		private void InvokeTaggedAction(object sender, EventArgs e)
		{
			General.Interface.InvokeTaggedAction(sender, e);
		}
		
		// This adds or removes the button from the DB toolbar
		public void UpdateButton()
		{
			if(!buttonontoolbar && General.Editing.Mode == null) return;
			General.Interface.BeginToolbarUpdate();
			try { UpdateButtonCore(); }
			finally { General.Interface.EndToolbarUpdate(); }
		}

		private void UpdateButtonCore()
		{
			if(buttonontoolbar)
			{
				General.Interface.RemoveButton(seperator1);
				General.Interface.RemoveButton(tagrangebutton);
				General.Interface.RemoveButton(seperator2);
				General.Interface.RemoveMenu(tagrangeitem);
				buttonontoolbar = false;
			}
			
			if(General.Editing.Mode == null)
				return;
			
			string modename = General.Editing.Mode.GetType().Name;
			IMapSetIO mapset = General.Map.FormatInterface;
			if((modename == "SectorsMode") ||
			   ((modename == "LinedefsMode") && (mapset.HasLinedefTag || mapset.HasActionArgs)) ||
			   ((modename == "ThingsMode") && (mapset.HasThingTag || mapset.HasActionArgs)))
			{
				General.Interface.AddButton(seperator1);
				General.Interface.AddButton(tagrangebutton);
				General.Interface.AddButton(seperator2);
				General.Interface.AddMenu(tagrangeitem, CodeImp.DoomBuilder.Windows.MenuSection.EditGeometry);
				buttonontoolbar = true;
			}
		}
	}
}
