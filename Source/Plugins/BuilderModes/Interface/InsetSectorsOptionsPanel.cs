using System;
using System.Windows.Forms;

namespace CodeImp.DoomBuilder.BuilderModes.Interface
{
	public partial class InsetSectorsOptionsPanel : UserControl
	{
		#region ================== Event Handlers

		public event EventHandler OnValueChanged;

		// A key typed in the Distance field, before the value commits
		public event EventHandler OnDistanceTyped;

		#endregion

		#region ================== Variables

		private bool blockevents;
		private ToolStripMenuItem menu;
		private readonly ToolStripItem[] lentitems;

		#endregion

		#region ================== Properties

		public int Distance { get { return (int)distance.Value; } set { distance.Value = General.Clamp(value, (int)distance.Minimum, (int)distance.Maximum); } }
		public int Rings { get { return (int)rings.Value; } set { rings.Value = General.Clamp(value, (int)rings.Minimum, (int)rings.Maximum); } }
		public int FloorStep { get { return (int)floorstep.Value; } }
		public int CeilingStep { get { return (int)ceilstep.Value; } }
		public int BrightnessStep { get { return (int)brightstep.Value; } }

		#endregion

		#region ================== Constructor

		public InsetSectorsOptionsPanel()
		{
			InitializeComponent();
			lentitems = MenusForm.CapturePanelItems(toolstrip);
			distance.KeyDown += (sender, e) => { if(OnDistanceTyped != null) OnDistanceTyped(this, EventArgs.Empty); };
		}

		#endregion

		#region ================== Methods

		public void SetValues(int distance, int rings, int floorstep, int ceilstep, int brightstep)
		{
			blockevents = true;

			this.distance.Value = General.Clamp(distance, (int)this.distance.Minimum, (int)this.distance.Maximum);
			this.rings.Value = General.Clamp(rings, (int)this.rings.Minimum, (int)this.rings.Maximum);
			this.floorstep.Value = General.Clamp(floorstep, (int)this.floorstep.Minimum, (int)this.floorstep.Maximum);
			this.ceilstep.Value = General.Clamp(ceilstep, (int)this.ceilstep.Minimum, (int)this.ceilstep.Maximum);
			this.brightstep.Value = General.Clamp(brightstep, (int)this.brightstep.Minimum, (int)this.brightstep.Maximum);

			blockevents = false;
		}

		public void Register()
		{
			General.Interface.BeginToolbarUpdate();

#if MONO_WINFORMS
			// Mono fix
			toolstrip.Items.Clear();
#endif

			General.Interface.AddButton(distancelabel);
			General.Interface.AddButton(distance);
			General.Interface.AddButton(flip);
			General.Interface.AddButton(ringslabel);
			General.Interface.AddButton(rings);
			General.Interface.AddButton(separator1);
			General.Interface.AddButton(floorlabel);
			General.Interface.AddButton(floorstep);
			General.Interface.AddButton(ceillabel);
			General.Interface.AddButton(ceilstep);
			General.Interface.AddButton(brightlabel);
			General.Interface.AddButton(brightstep);
			General.Interface.AddButton(reset);
			General.Interface.AddButton(separator2);
			General.Interface.AddButton(apply);
			General.Interface.AddButton(cancel);
			General.Interface.EndToolbarUpdate();
			if(menu == null) menu = MenusForm.CreatePanelMenu("&Inset", flip, reset, separator2, apply, cancel);
			MenusForm.ShowPanelMenu(menu);
		}

		public void Unregister()
		{
			if(menu != null) General.Interface.RemoveMenu(menu);
			General.Interface.BeginToolbarUpdate();
			General.Interface.RemoveButton(cancel);
			General.Interface.RemoveButton(apply);
			General.Interface.RemoveButton(separator2);
			General.Interface.RemoveButton(reset);
			General.Interface.RemoveButton(brightstep);
			General.Interface.RemoveButton(brightlabel);
			General.Interface.RemoveButton(ceilstep);
			General.Interface.RemoveButton(ceillabel);
			General.Interface.RemoveButton(floorstep);
			General.Interface.RemoveButton(floorlabel);
			General.Interface.RemoveButton(separator1);
			General.Interface.RemoveButton(rings);
			General.Interface.RemoveButton(ringslabel);
			General.Interface.RemoveButton(flip);
			General.Interface.RemoveButton(distance);
			General.Interface.RemoveButton(distancelabel);
			General.Interface.EndToolbarUpdate();
		}

		#endregion

		#region ================== Events

		private void apply_Click(object sender, EventArgs e)
		{
			General.Editing.AcceptMode();
		}

		private void cancel_Click(object sender, EventArgs e)
		{
			General.Editing.CancelMode();
		}

		private void OnUIValuesChanged(object sender, EventArgs e)
		{
			if(!blockevents && OnValueChanged != null) OnValueChanged(this, EventArgs.Empty);
		}

		private void flip_Click(object sender, EventArgs e)
		{
			distance.Value = -distance.Value;
		}

		private void reset_Click(object sender, EventArgs e)
		{
			SetValues(InsetSectorsMode.DEFAULT_DISTANCE, 1, 0, 0, 0);
			if(OnValueChanged != null) OnValueChanged(this, EventArgs.Empty);
		}

		#endregion
	}
}
