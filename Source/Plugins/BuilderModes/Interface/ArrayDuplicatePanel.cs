#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Editing;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes.Interface
{
	// Array Duplicate's toolbar controls and their panel menu
	internal sealed class ArrayDuplicatePanel : IDisposable
	{
		#region ================== Variables

		public event EventHandler OnValueChanged;

		private readonly ToolStripButton linear;
		private readonly ToolStripButton radial;
		private readonly ToolStripSeparator separator1;
		private readonly ToolStripLabel copieslabel;
		private readonly ToolStripNumericUpDown copies;
		private readonly ToolStripLabel offsetlabel;
		private readonly ToolStripNumericUpDown offsetx;
		private readonly ToolStripNumericUpDown offsety;
		private readonly ToolStripLabel anglelabel;
		private readonly ToolStripNumericUpDown angle;
		private readonly ToolStripButton fillcircle;
		private readonly ToolStripButton rotate;
		private readonly ToolStripSeparator separator2;
		private readonly ToolStripLabel floorlabel;
		private readonly ToolStripNumericUpDown floorstep;
		private readonly ToolStripLabel ceillabel;
		private readonly ToolStripNumericUpDown ceilstep;
		private readonly ToolStripComboBox tags;
		private readonly ToolStripButton removeactions;
		private readonly ToolStripSeparator separator3;
		private readonly ToolStripButton apply;
		private readonly ToolStripButton cancel;
		private readonly ToolStripItem[] items;

		private ToolStripMenuItem menu;
		private bool blockevents;
		private bool chosenradial; // The layout the user picked, kept while no 2D cursor forces Along an Offset
		private double typedangle; // The user's angle, kept while Fill circle shows its own split

		#endregion

		#region ================== Properties

		public bool Radial { get { return radial.Checked; } }
		public int Copies { get { return (int)copies.Value; } }
		public int OffsetX { get { return (int)offsetx.Value; } }
		public int OffsetY { get { return (int)offsety.Value; } }
		public bool ChosenRadial { get { return chosenradial; } }
		public double AngleStep { get { return typedangle; } }
		public bool FillCircle { get { return fillcircle.Checked; } }
		public bool RotateCopies { get { return rotate.Checked; } }
		public int FloorStep { get { return (int)floorstep.Value; } }
		public int CeilingStep { get { return (int)ceilstep.Value; } }
		public int ChangeTags { get { return TagsFromIndex(tags.SelectedIndex); } }
		public bool RemoveActions { get { return removeactions.Checked; } }

		// The step Radial uses: Fill circle's even split, else the typed one
		public double EffectiveAngleStep { get { return FillCircle ? ArrayDuplicate.FillCircleStep(Copies) : AngleStep; } }

		#endregion

		#region ================== Constructor

		public ArrayDuplicatePanel()
		{
			linear = new ToolStripButton("Along an Offset") { DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = "Place the copies in a row, each one offset further than the last" };
			radial = new ToolStripButton("Around the 2D Cursor") { DisplayStyle = ToolStripItemDisplayStyle.Text };
			linear.Click += delegate { chosenradial = false; SetLayout(false); };
			radial.Click += delegate { chosenradial = true; SetLayout(true); };
			separator1 = new ToolStripSeparator();

			copieslabel = new ToolStripLabel("Copies:");
			copies = Number(1, ArrayDuplicate.MAX_COPIES, 1, 48, "How many new copies; the original stays where it is");
			offsetlabel = new ToolStripLabel("Offset:");
			offsetx = Number(-32768, 32768, 8, 64, "Horizontal distance from one copy to the next, in map units");
			offsety = Number(-32768, 32768, 8, 64, "Vertical distance from one copy to the next, in map units");
			anglelabel = new ToolStripLabel("Angle:");
			angle = Number(-360, 360, 15, 64, "Degrees from one copy to the next, counterclockwise");
			NumericUpDown anglebox = angle.Control as NumericUpDown;
			if(anglebox != null) anglebox.DecimalPlaces = 2;
			fillcircle = new ToolStripButton("Fill Circle") { DisplayStyle = ToolStripItemDisplayStyle.Text, CheckOnClick = true, ToolTipText = "Spread the copies evenly around the whole circle" };
			rotate = new ToolStripButton("Rotate Copies") { DisplayStyle = ToolStripItemDisplayStyle.Text, CheckOnClick = true, ToolTipText = "Turn each copy with its angle; off, copies keep their orientation" };
			separator2 = new ToolStripSeparator();

			floorlabel = new ToolStripLabel("Floor step:");
			floorstep = Number(-1024, 1024, 8, 56, "Each copy's floor is this much higher than the previous one's");
			ceillabel = new ToolStripLabel("Ceiling step:");
			ceilstep = Number(-1024, 1024, 8, 56, "Each copy's ceiling is this much higher than the previous one's");
			tags = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, ToolTipText = "Tags", AutoSize = false, Width = 140 };
			tags.Items.AddRange(new object[] { "Keep tags", "Renumber tags per copy", "Remove tags" });
			removeactions = new ToolStripButton("Remove Actions") { DisplayStyle = ToolStripItemDisplayStyle.Text, CheckOnClick = true, ToolTipText = "Clear line and thing actions on the copies" };
			separator3 = new ToolStripSeparator();

			apply = new ToolStripButton("Apply", Properties.Resources.Check) { DisplayStyle = ToolStripItemDisplayStyle.Image, ImageTransparentColor = Color.Magenta, ToolTipText = "Add the copies", Margin = new Padding(6, 1, 0, 2), Overflow = ToolStripItemOverflow.Never };
			cancel = new ToolStripButton("Cancel", Properties.Resources.Close) { DisplayStyle = ToolStripItemDisplayStyle.Image, ImageTransparentColor = Color.Magenta, ToolTipText = "Leave without adding copies", Overflow = ToolStripItemOverflow.Never };
			apply.Click += delegate { General.Editing.AcceptMode(); };
			cancel.Click += delegate { General.Editing.CancelMode(); };

			angle.ValueChanged += delegate { if(!blockevents && !fillcircle.Checked) typedangle = (double)angle.Value; };
			foreach(ToolStripNumericUpDown n in new[] { copies, offsetx, offsety, angle, floorstep, ceilstep }) n.ValueChanged += Changed;
			fillcircle.CheckedChanged += Changed;
			rotate.CheckedChanged += Changed;
			removeactions.CheckedChanged += Changed;
			tags.SelectedIndexChanged += Changed;

			items = new ToolStripItem[] { linear, radial, separator1, copieslabel, copies, offsetlabel, offsetx, offsety, anglelabel, angle, fillcircle, rotate,
				separator2, floorlabel, floorstep, ceillabel, ceilstep, tags, removeactions, separator3, apply, cancel };
		}

		private static ToolStripNumericUpDown Number(int min, int max, int increment, int width, string tooltip)
		{
			return new ToolStripNumericUpDown { Minimum = min, Maximum = max, Increment = increment, AutoSize = false, Size = new Size(width, 25), ToolTipText = tooltip, Margin = new Padding(3, 0, 3, 0) };
		}

		#endregion

		#region ================== Methods

		public void SetValues(bool radiallayout, int copies, int x, int y, double anglestep, bool fill, bool rotatecopies, int floor, int ceiling, int changetags, bool noactions)
		{
			blockevents = true;
			this.copies.Value = General.Clamp(copies, 1, ArrayDuplicate.MAX_COPIES);
			offsetx.Value = General.Clamp(x, -32768, 32768);
			offsety.Value = General.Clamp(y, -32768, 32768);
			typedangle = Math.Max(-360.0, Math.Min(360.0, Math.Round(anglestep, 2)));
			angle.Value = (decimal)typedangle;
			chosenradial = radiallayout;
			fillcircle.Checked = fill;
			rotate.Checked = rotatecopies;
			floorstep.Value = General.Clamp(floor, -1024, 1024);
			ceilstep.Value = General.Clamp(ceiling, -1024, 1024);
			tags.SelectedIndex = IndexFromTags(changetags);
			removeactions.Checked = noactions;
			blockevents = false;
			SetLayout(radiallayout);
		}

		public void SetOffset(int x, int y)
		{
			blockevents = true;
			offsetx.Value = General.Clamp(x, -32768, 32768);
			offsety.Value = General.Clamp(y, -32768, 32768);
			blockevents = false;
			Changed(this, EventArgs.Empty);
		}

		// A typed or dragged angle replaces Fill circle's even split
		public void SetAngle(double degrees)
		{
			blockevents = true;
			fillcircle.Checked = false;
			typedangle = Math.Max(-360.0, Math.Min(360.0, Math.Round(degrees, 2)));
			angle.Value = (decimal)typedangle;
			blockevents = false;
			Changed(this, EventArgs.Empty);
		}

		// Radial needs the 2D cursor; the tooltip says why it is greyed out
		public void UpdateCursorState()
		{
			bool set = General.Map.Cursor2D.IsSet;
			radial.Enabled = set;
			radial.ToolTipText = set ? "Turn the copies around the 2D cursor at equal angles"
									 : "Place the 2D cursor first (Edit > 2D Cursor > Place by Click) to turn copies around it";
			if(radial.Checked != (set && chosenradial)) SetLayout(set && chosenradial);
		}

		private void SetLayout(bool radiallayout)
		{
			if(radiallayout && !radial.Enabled) radiallayout = false;
			linear.Checked = !radiallayout;
			radial.Checked = radiallayout;
			offsetlabel.Visible = offsetx.Visible = offsety.Visible = !radiallayout;
			anglelabel.Visible = angle.Visible = fillcircle.Visible = rotate.Visible = radiallayout;
			ShowFillStep();
			Changed(this, EventArgs.Empty);
		}

		// With Fill circle on, the angle field shows the split it uses and can't be typed in
		private void ShowFillStep()
		{
			angle.Enabled = !fillcircle.Checked;
			decimal shown = (decimal)(fillcircle.Checked ? Math.Round(ArrayDuplicate.FillCircleStep(Copies), 2) : typedangle);
			if(angle.Value == shown) return;
			bool old = blockevents;
			blockevents = true;
			angle.Value = shown;
			blockevents = old;
		}

		private void Changed(object sender, EventArgs e)
		{
			if(blockevents) return;
			ShowFillStep();
			if(OnValueChanged != null) OnValueChanged(this, EventArgs.Empty);
		}

		private static int TagsFromIndex(int index)
		{
			return index == 1 ? PasteOptions.TAGS_RENUMBER : index == 2 ? PasteOptions.TAGS_REMOVE : PasteOptions.TAGS_KEEP;
		}

		private static int IndexFromTags(int changetags)
		{
			return changetags == PasteOptions.TAGS_RENUMBER ? 1 : changetags == PasteOptions.TAGS_REMOVE ? 2 : 0;
		}

		public void Dispose()
		{
			MenusForm.DisposePanelItems(menu, items);
		}

		public void Register()
		{
			General.Interface.BeginToolbarUpdate();
			foreach(ToolStripItem item in items) General.Interface.AddButton(item);
			General.Interface.EndToolbarUpdate();
			if(menu == null)
			{
				Dictionary<ToolStripItem, string> titles = new Dictionary<ToolStripItem, string> { { tags, "Tags" } };
				menu = MenusForm.CreatePanelMenu("&Array", new[] { linear, radial }, titles, linear, radial, separator1, fillcircle, rotate, separator2, tags, removeactions, separator3, apply, cancel);
			}
			MenusForm.ShowPanelMenu(menu);
		}

		public void Unregister()
		{
			if(menu != null) General.Interface.RemoveMenu(menu);
			General.Interface.BeginToolbarUpdate();
			for(int i = items.Length - 1; i >= 0; i--) General.Interface.RemoveButton(items[i]);
			General.Interface.EndToolbarUpdate();
		}

		#endregion
	}
}
