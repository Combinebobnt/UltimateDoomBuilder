using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace CodeImp.DoomBuilder.BuilderModes.Interface
{
	public enum RoughenDirection
	{
		Both = 0,
		Into = 1,
		Away = 2,
	}

	public partial class RoughenLinedefsOptionsPanel : UserControl
	{
		#region ================== Event Handlers

		public event EventHandler OnValueChanged;

		#endregion

		#region ================== Variables

		private bool blockevents;
		private ToolStripMenuItem menu;
		private readonly ToolStripItem[] lentitems;
		private readonly Random seedsource = new Random();

		#endregion

		#region ================== Properties

		public int Segment { get { return (int)segment.Value; } set { segment.Value = General.Clamp(value, (int)segment.Minimum, (int)segment.Maximum); } }
		public int SegmentIncrement { get { return (int)segment.Increment; } }
		public int Displacement { get { return (int)displacement.Value; } set { displacement.Value = General.Clamp(value, (int)displacement.Minimum, (int)displacement.Maximum); } }
		public int DisplacementIncrement { get { return (int)displacement.Increment; } }
		public int Seed { get { return (int)seed.Value; } }
		public RoughenDirection Direction { get { return (RoughenDirection)Math.Max(0, direction.SelectedIndex); } }
		public bool KeepCorners { get { return keepcorners.Checked; } }

		#endregion

		#region ================== Constructor

		public RoughenLinedefsOptionsPanel()
		{
			InitializeComponent();
			lentitems = MenusForm.CapturePanelItems(toolstrip);
			direction.SelectedIndex = 0;
		}

		#endregion

		#region ================== Methods

		public void SetValues(int segment, int displacement, int seed, RoughenDirection direction, bool keepcorners)
		{
			blockevents = true;

			this.segment.Value = General.Clamp(segment, (int)this.segment.Minimum, (int)this.segment.Maximum);
			this.displacement.Value = General.Clamp(displacement, (int)this.displacement.Minimum, (int)this.displacement.Maximum);
			this.seed.Value = General.Clamp(seed, (int)this.seed.Minimum, (int)this.seed.Maximum);
			this.direction.SelectedIndex = General.Clamp((int)direction, 0, this.direction.Items.Count - 1);
			this.keepcorners.Checked = keepcorners;

			blockevents = false;
		}

		public void Register()
		{
			General.Interface.BeginToolbarUpdate();

#if MONO_WINFORMS
			// Mono fix
			toolstrip.Items.Clear();
#endif

			General.Interface.AddButton(segmentlabel);
			General.Interface.AddButton(segment);
			General.Interface.AddButton(displacementlabel);
			General.Interface.AddButton(displacement);
			General.Interface.AddButton(seedlabel);
			General.Interface.AddButton(seed);
			General.Interface.AddButton(newseed);
			General.Interface.AddButton(reset);
			General.Interface.AddButton(separator1);
			General.Interface.AddButton(direction);
			General.Interface.AddButton(keepcorners);
			General.Interface.AddButton(separator2);
			General.Interface.AddButton(apply);
			General.Interface.AddButton(cancel);
			General.Interface.EndToolbarUpdate();
			if(menu == null)
			{
				Dictionary<ToolStripItem, string> titles = new Dictionary<ToolStripItem, string> { { direction, "&Direction" } };
				menu = MenusForm.CreatePanelMenu("&Roughen", new ToolStripButton[0], titles, newseed, reset, separator1, direction, keepcorners, separator2, apply, cancel);
			}
			MenusForm.ShowPanelMenu(menu);
		}

		public void Unregister()
		{
			if(menu != null) General.Interface.RemoveMenu(menu);
			General.Interface.BeginToolbarUpdate();
			General.Interface.RemoveButton(cancel);
			General.Interface.RemoveButton(apply);
			General.Interface.RemoveButton(separator2);
			General.Interface.RemoveButton(keepcorners);
			General.Interface.RemoveButton(direction);
			General.Interface.RemoveButton(separator1);
			General.Interface.RemoveButton(reset);
			General.Interface.RemoveButton(newseed);
			General.Interface.RemoveButton(seed);
			General.Interface.RemoveButton(seedlabel);
			General.Interface.RemoveButton(displacement);
			General.Interface.RemoveButton(displacementlabel);
			General.Interface.RemoveButton(segment);
			General.Interface.RemoveButton(segmentlabel);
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

		private void newseed_Click(object sender, EventArgs e)
		{
			int next = seedsource.Next((int)seed.Minimum, (int)seed.Maximum);
			seed.Value = (next >= Seed ? next + 1 : next);
		}

		private void reset_Click(object sender, EventArgs e)
		{
			SetValues(RoughenLinedefsMode.DEFAULT_SEGMENT, RoughenLinedefsMode.DEFAULT_DISPLACEMENT, RoughenLinedefsMode.DEFAULT_SEED, RoughenDirection.Both, true);
			if(OnValueChanged != null) OnValueChanged(this, EventArgs.Empty);
		}

		#endregion
	}
}
