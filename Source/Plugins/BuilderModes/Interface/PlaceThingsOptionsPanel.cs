using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Windows;

namespace CodeImp.DoomBuilder.BuilderModes
{
	internal partial class PlaceThingsOptionsPanel : UserControl
	{
		public event EventHandler OnToolChanged;
		public event EventHandler OnValueChanged;
		public event EventHandler OnTypeClicked;
		public event EventHandler OnPickClicked;
		public event EventHandler OnBrushBigger;
		public event EventHandler OnBrushSmaller;
		public event EventHandler OnMixAdd;
		public event EventHandler OnMixAddFromMap;
		public event Action<int> OnMixRemove;
		public event EventHandler OnMixClear;
		public event EventHandler OnReroll;

		private static readonly string[] ANGLE_MODES = { "Preview", "Random", "Face 2D cursor", "Away from 2D cursor", "Face centre", "Face outward" };
		private static readonly string[] SHAPES = { "Rectangle", "Ellipse", "Triangle", "Right triangle" };
		private const int TYPE_TEXT_MAX = 20; // The Brush strip only fits beside the menu bar with a short type label

		private readonly ToolStripButton[] toolbuttons;
		private readonly ToolStripMenuItem menu;
		private readonly ToolStripMenuItem setseed;
		private readonly ToolStripItem[] lentitems; // toolStrip1's items, which Register moves to the main toolbar
		private int seedvalue;
		private PlaceThingsTool tool;
		private bool blockevents;

		public PlaceThingsTool Tool { get { return tool; } set { SetTool(value, false); } }
		public PlaceThingsAngle AngleMode { get { return (PlaceThingsAngle)Math.Max(0, anglemode.SelectedIndex); } set { blockevents = true; anglemode.SelectedIndex = (int)value; blockevents = false; } }
		public bool FreePlacement { get { return freeplacement.Checked; } set { blockevents = true; freeplacement.Checked = value; blockevents = false; } }
		public string TypeText { set { typebutton.Text = PlacementMix.ShortLabel(value, TYPE_TEXT_MAX); typebutton.ToolTipText = "Choose the type of thing to place: " + value; } }
		public int BrushRadius { get { return (int)radius.Value; } set { blockevents = true; radius.Value = Clamp(value, radius); blockevents = false; } }
		public int Spacing { get { return (int)spacing.Value; } set { blockevents = true; spacing.Value = Clamp(value, spacing); blockevents = false; } }
		public int Density { get { return (int)density.Value; } set { blockevents = true; density.Value = Clamp(value, density); blockevents = false; } }
		public PlacementShape Shape { get { return (PlacementShape)Math.Max(0, shapekind.SelectedIndex); } set { blockevents = true; shapekind.SelectedIndex = (int)value; blockevents = false; } }
		public bool Filled { get { return filled.Checked; } set { blockevents = true; filled.Checked = value; blockevents = false; } }
		public int FillMargin { get { return (int)margin.Value; } set { blockevents = true; margin.Value = Clamp(value, margin); blockevents = false; } }
		public int Seed { get { return seedvalue; } set { seedvalue = Math.Max(0, value); } }
		public int MinBrushRadius { get { return (int)radius.Minimum; } }
		public int MaxBrushRadius { get { return (int)radius.Maximum; } }

		public PlaceThingsOptionsPanel()
		{
			InitializeComponent();
			lentitems = new ToolStripItem[toolStrip1.Items.Count];
			toolStrip1.Items.CopyTo(lentitems, 0);

			toolplace.Image = LoadIcon("PlaceThingsPlace.png");
			toolbrush.Image = LoadIcon("PlaceThingsBrush.png");
			toolline.Image = LoadIcon("PlaceThingsLine.png");
			toolshape.Image = LoadIcon("PlaceThingsShape.png");
			toolfill.Image = LoadIcon("PlaceThingsFill.png");
			brushsmaller.Image = BrushIcon(false);
			brushbigger.Image = BrushIcon(true);
			freeplacement.Image = FreePlacementIcon();
			toolbuttons = new[] { toolplace, toolbrush, toolline, toolshape, toolfill };
			anglemode.Items.AddRange(ANGLE_MODES);
			anglemode.SelectedIndex = 0;
			shapekind.Items.AddRange(SHAPES);
			shapekind.SelectedIndex = 0;

			// Built before the mode sets the type text, so the menu keeps "Type..."
			Dictionary<ToolStripItem, string> menutitles = new Dictionary<ToolStripItem, string> { { anglemode, "&Angle" }, { shapekind, "Shape &Kind" } };
			menu = MenusForm.CreatePanelMenu("&Place", toolbuttons, menutitles, toolplace, toolbrush, toolline, toolshape, toolfill, toolStripSeparator1,
											 typebutton, pickbutton, mixbutton, toolStripSeparator2, anglemode, freeplacement,
											 toolStripSeparator3, brushsmaller, brushbigger, toolStripSeparator4, shapekind, filled, reroll);
			setseed = new ToolStripMenuItem("Set &Seed...", null, delegate { AskSeed(); });
			menu.DropDownItems.Add(setseed);
			SetTool(PlaceThingsTool.Place, false);
			SetMix(null, new List<string>(), null);
		}

		// Lists the template's type, then the mix's, with the commands to change them
		public void SetMix(string templatetitle, IList<string> titles, string note)
		{
			mixbutton.Text = (titles.Count > 0) ? "Mi&x (+" + titles.Count + ")" : "Mi&x";
			MenuItemRelease.Clear(mixbutton, (Control)General.Interface);
			if(templatetitle != null) mixbutton.DropDownItems.Add(new ToolStripMenuItem("Template: " + templatetitle) { Enabled = false });
			foreach(string title in titles) mixbutton.DropDownItems.Add(new ToolStripMenuItem(title) { Enabled = false });
			if(note != null) mixbutton.DropDownItems.Add(new ToolStripMenuItem(note) { Enabled = false });
			mixbutton.DropDownItems.Add(new ToolStripSeparator());

			bool full = (titles.Count >= PlacementMix.MAX_TYPES);
			mixbutton.DropDownItems.Add(new ToolStripMenuItem("&Add Type...", null, delegate { Raise(OnMixAdd); }) { Enabled = !full });
			mixbutton.DropDownItems.Add(new ToolStripMenuItem("Add from &Map", null, delegate { Raise(OnMixAddFromMap); }) { Enabled = !full });

			ToolStripMenuItem remove = new ToolStripMenuItem("&Remove") { Enabled = (titles.Count > 0) };
			for(int i = 0; i < titles.Count; i++)
			{
				int index = i;
				remove.DropDownItems.Add(new ToolStripMenuItem(titles[i], null, delegate { if(OnMixRemove != null) OnMixRemove(index); }));
			}
			mixbutton.DropDownItems.Add(remove);
			mixbutton.DropDownItems.Add(new ToolStripMenuItem("&Clear", null, delegate { Raise(OnMixClear); }) { Enabled = (titles.Count > 0) });
		}

		private void Raise(EventHandler handler)
		{
			if(handler != null) handler(this, EventArgs.Empty);
		}

		private static Image LoadIcon(string name)
		{
			return new Bitmap(BuilderPlug.Me.GetResourceStream(name));
		}

		// A brush circle with a plus or minus
		private static Image BrushIcon(bool bigger)
		{
			Bitmap b = new Bitmap(16, 16);
			using(Graphics g = Graphics.FromImage(b))
			using(Pen pen = new Pen(Color.FromArgb(255, 70, 110, 180), 1.5f))
			{
				g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
				int d = bigger ? 14 : 9;
				int o = (16 - d) / 2;
				g.DrawEllipse(pen, o, o, d - 1, d - 1);
				g.DrawLine(Pens.Black, 5, 8, 11, 8);
				if(bigger) g.DrawLine(Pens.Black, 8, 5, 8, 11);
			}
			return b;
		}

		// A thing's box overlapping a wall, icon only on the toolbar to keep the Brush strip beside the menu bar
		private static Image FreePlacementIcon()
		{
			Bitmap b = new Bitmap(16, 16);
			using(Graphics g = Graphics.FromImage(b))
			using(Pen wall = new Pen(Color.FromArgb(255, 60, 60, 60), 3f))
			using(Pen box = new Pen(Color.FromArgb(255, 200, 120, 30), 1.5f))
			{
				g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
				g.DrawLine(wall, 10, 0, 10, 16);
				g.DrawRectangle(box, 3, 4, 10, 8);
				g.DrawEllipse(box, 6, 6, 4, 4);
			}
			return b;
		}

		private static decimal Clamp(int value, CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown field)
		{
			return Math.Max(field.Minimum, Math.Min(field.Maximum, value));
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
			General.Interface.AddButton(toolfill);
			General.Interface.AddButton(toolStripSeparator1);
			General.Interface.AddButton(typebutton);
			General.Interface.AddButton(pickbutton);
			General.Interface.AddButton(mixbutton);
			General.Interface.AddButton(toolStripSeparator2);
			General.Interface.AddButton(anglelabel);
			General.Interface.AddButton(anglemode);
			General.Interface.AddButton(freeplacement);
			General.Interface.AddButton(toolStripSeparator3);
			General.Interface.AddButton(radiuslabel);
			General.Interface.AddButton(radius);
			General.Interface.AddButton(brushsmaller);
			General.Interface.AddButton(brushbigger);
			General.Interface.AddButton(spacinglabel);
			General.Interface.AddButton(spacing);
			General.Interface.AddButton(densitylabel);
			General.Interface.AddButton(density);
			General.Interface.AddButton(shapelabel);
			General.Interface.AddButton(shapekind);
			General.Interface.AddButton(filled);
			General.Interface.AddButton(marginlabel);
			General.Interface.AddButton(margin);
			General.Interface.AddButton(reroll);
			General.Interface.EndToolbarUpdate();
			MenusForm.ShowPanelMenu(menu);
			HideTrailingSeparator();
		}

		public void Unregister()
		{
			// Mono's dropdown paint throws once its menu item is removed, so close it first
			menu.HideDropDown();
			General.Interface.RemoveMenu(menu);
			General.Interface.BeginToolbarUpdate();
			General.Interface.RemoveButton(reroll);
			General.Interface.RemoveButton(margin);
			General.Interface.RemoveButton(marginlabel);
			General.Interface.RemoveButton(filled);
			General.Interface.RemoveButton(shapekind);
			General.Interface.RemoveButton(shapelabel);
			General.Interface.RemoveButton(density);
			General.Interface.RemoveButton(densitylabel);
			General.Interface.RemoveButton(spacing);
			General.Interface.RemoveButton(spacinglabel);
			General.Interface.RemoveButton(brushbigger);
			General.Interface.RemoveButton(brushsmaller);
			General.Interface.RemoveButton(radius);
			General.Interface.RemoveButton(radiuslabel);
			General.Interface.RemoveButton(toolStripSeparator3);
			General.Interface.RemoveButton(freeplacement);
			General.Interface.RemoveButton(anglemode);
			General.Interface.RemoveButton(anglelabel);
			General.Interface.RemoveButton(toolStripSeparator2);
			General.Interface.RemoveButton(mixbutton);
			General.Interface.RemoveButton(pickbutton);
			General.Interface.RemoveButton(typebutton);
			General.Interface.RemoveButton(toolStripSeparator1);
			General.Interface.RemoveButton(toolfill);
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
			// Options other tools use are hidden, not only disabled: the strip shares the menu bar's row,
			// which shows no second row, so a strip wider than the window would vanish whole
			bool brush = (t == PlaceThingsTool.Brush);
			Show(brush, radiuslabel, radius, brushsmaller, brushbigger);
			Show(brush || t == PlaceThingsTool.Fill, densitylabel, density);
			Show(t != PlaceThingsTool.Place, spacinglabel, spacing);
			Show(t == PlaceThingsTool.Shape, shapelabel, shapekind, filled);
			Show(t == PlaceThingsTool.Fill, marginlabel, margin, reroll);
			if(setseed != null) setseed.Enabled = (t == PlaceThingsTool.Fill);
			HideTrailingSeparator();
			if(notify && OnToolChanged != null) OnToolChanged(this, EventArgs.Empty);
		}

		// The core separator pass counts hidden items, so with the Place tool it leaves this one last.
		// Its next run (a toolbar update) brings it back; cosmetic only.
		private void HideTrailingSeparator()
		{
			toolStripSeparator3.Visible = (tool != PlaceThingsTool.Place);
		}

		// Enabled too, so their &Place menu twins grey out
		private static void Show(bool show, params ToolStripItem[] items)
		{
			foreach(ToolStripItem item in items) item.Visible = item.Enabled = show;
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

		private void brushsmaller_Click(object sender, EventArgs e)
		{
			if(OnBrushSmaller != null) OnBrushSmaller(this, EventArgs.Empty);
		}

		private void brushbigger_Click(object sender, EventArgs e)
		{
			if(OnBrushBigger != null) OnBrushBigger(this, EventArgs.Empty);
		}

		private void AskSeed()
		{
			using(PlaceThingsSeedForm form = new PlaceThingsSeedForm(seedvalue))
			{
				if(form.ShowDialog(General.Interface) != DialogResult.OK) return;
				seedvalue = form.Value;
			}
			ValueChanged(this, EventArgs.Empty);
		}

		private void reroll_Click(object sender, EventArgs e)
		{
			Raise(OnReroll);
		}

		private void ValueChanged(object sender, EventArgs e)
		{
			if(!blockevents && OnValueChanged != null) OnValueChanged(this, EventArgs.Empty);
		}
	}
}
