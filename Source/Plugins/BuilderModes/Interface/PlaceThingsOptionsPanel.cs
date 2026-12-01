using System;
using System.Drawing;
using System.Windows.Forms;

namespace CodeImp.DoomBuilder.BuilderModes
{
	internal partial class PlaceThingsOptionsPanel : UserControl
	{
		public event EventHandler OnToolChanged;
		public event EventHandler OnValueChanged;
		public event EventHandler OnTypeClicked;
		public event EventHandler OnPickClicked;

		private static readonly string[] ANGLE_MODES = { "Preview", "Random", "Face 2D cursor", "Away from 2D cursor" };

		private readonly ToolStripButton[] toolbuttons;
		private readonly ToolStripMenuItem menu;
		private PlaceThingsTool tool;
		private bool blockevents;

		public PlaceThingsTool Tool { get { return tool; } set { SetTool(value, false); } }
		public PlaceThingsAngle AngleMode { get { return (PlaceThingsAngle)Math.Max(0, anglemode.SelectedIndex); } set { blockevents = true; anglemode.SelectedIndex = (int)value; blockevents = false; } }
		public bool FreePlacement { get { return freeplacement.Checked; } set { blockevents = true; freeplacement.Checked = value; blockevents = false; } }
		public string TypeText { set { typebutton.Text = value; } }

		public PlaceThingsOptionsPanel()
		{
			InitializeComponent();

			toolplace.Image = LoadIcon("PlaceThingsPlace.png");
			toolbrush.Image = LoadIcon("PlaceThingsBrush.png");
			toolline.Image = LoadIcon("PlaceThingsLine.png");
			toolshape.Image = LoadIcon("PlaceThingsShape.png");
			toolbuttons = new[] { toolplace, toolbrush, toolline, toolshape };
			anglemode.Items.AddRange(ANGLE_MODES);
			anglemode.SelectedIndex = 0;

			// Built before the mode sets the type text, so the menu keeps "Type..."
			menu = MenusForm.CreatePanelMenu("&Place", toolbuttons, toolplace, toolbrush, toolline, toolshape, toolStripSeparator1,
											 typebutton, pickbutton, toolStripSeparator2, anglemode, freeplacement);
			SetTool(PlaceThingsTool.Place, false);
		}

		private static Image LoadIcon(string name)
		{
			return new Bitmap(BuilderPlug.Me.GetResourceStream(name));
		}

		public void EnableTool(PlaceThingsTool t, bool enabled)
		{
			toolbuttons[(int)t].Enabled = enabled;
		}

		public void Register()
		{
			General.Interface.BeginToolbarUpdate();

#if MONO_WINFORMS
			// Mono fix
			toolStrip1.Items.Clear();
#endif

			General.Interface.AddButton(toolplace);
			General.Interface.AddButton(toolbrush);
			General.Interface.AddButton(toolline);
			General.Interface.AddButton(toolshape);
			General.Interface.AddButton(toolStripSeparator1);
			General.Interface.AddButton(typebutton);
			General.Interface.AddButton(pickbutton);
			General.Interface.AddButton(toolStripSeparator2);
			General.Interface.AddButton(anglelabel);
			General.Interface.AddButton(anglemode);
			General.Interface.AddButton(freeplacement);
			General.Interface.EndToolbarUpdate();
			MenusForm.ShowPanelMenu(menu);
		}

		public void Unregister()
		{
			General.Interface.RemoveMenu(menu);
			General.Interface.BeginToolbarUpdate();
			General.Interface.RemoveButton(freeplacement);
			General.Interface.RemoveButton(anglemode);
			General.Interface.RemoveButton(anglelabel);
			General.Interface.RemoveButton(toolStripSeparator2);
			General.Interface.RemoveButton(pickbutton);
			General.Interface.RemoveButton(typebutton);
			General.Interface.RemoveButton(toolStripSeparator1);
			General.Interface.RemoveButton(toolshape);
			General.Interface.RemoveButton(toolline);
			General.Interface.RemoveButton(toolbrush);
			General.Interface.RemoveButton(toolplace);
			General.Interface.EndToolbarUpdate();
		}

		// The tool buttons act as radio buttons: clicking the active one keeps it checked
		private void SetTool(PlaceThingsTool t, bool notify)
		{
			if(!toolbuttons[(int)t].Enabled) return;
			tool = t;
			for(int i = 0; i < toolbuttons.Length; i++) toolbuttons[i].Checked = (i == (int)t);
			if(notify && OnToolChanged != null) OnToolChanged(this, EventArgs.Empty);
		}

		private void tool_Click(object sender, EventArgs e)
		{
			SetTool((PlaceThingsTool)Array.IndexOf(toolbuttons, sender), true);
		}

		private void typebutton_Click(object sender, EventArgs e)
		{
			if(OnTypeClicked != null) OnTypeClicked(this, EventArgs.Empty);
		}

		private void pickbutton_Click(object sender, EventArgs e)
		{
			if(OnPickClicked != null) OnPickClicked(this, EventArgs.Empty);
		}

		private void ValueChanged(object sender, EventArgs e)
		{
			if(!blockevents && OnValueChanged != null) OnValueChanged(this, EventArgs.Empty);
		}
	}
}
