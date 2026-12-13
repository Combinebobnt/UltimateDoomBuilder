namespace CodeImp.DoomBuilder.BuilderModes
{
	partial class PlaceThingsOptionsPanel
	{
		/// <summary>
		/// Required designer variable.
		/// </summary>
		private System.ComponentModel.IContainer components = null;

		/// <summary>
		/// Clean up any resources being used.
		/// </summary>
		/// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
		protected override void Dispose(bool disposing)
		{
			if(disposing && (components != null))
			{
				components.Dispose();
			}
			base.Dispose(disposing);
		}

		#region Component Designer generated code

		/// <summary>
		/// Required method for Designer support - do not modify
		/// the contents of this method with the code editor.
		/// </summary>
		private void InitializeComponent()
		{
			this.toolStrip1 = new System.Windows.Forms.ToolStrip();
			this.toolplace = new CodeImp.DoomBuilder.Controls.ToolStripActionButton();
			this.toolbrush = new CodeImp.DoomBuilder.Controls.ToolStripActionButton();
			this.toolline = new CodeImp.DoomBuilder.Controls.ToolStripActionButton();
			this.toolshape = new CodeImp.DoomBuilder.Controls.ToolStripActionButton();
			this.toolfill = new CodeImp.DoomBuilder.Controls.ToolStripActionButton();
			this.toolStripSeparator1 = new System.Windows.Forms.ToolStripSeparator();
			this.typebutton = new System.Windows.Forms.ToolStripButton();
			this.pickbutton = new System.Windows.Forms.ToolStripButton();
			this.mixbutton = new System.Windows.Forms.ToolStripDropDownButton();
			this.toolStripSeparator2 = new System.Windows.Forms.ToolStripSeparator();
			this.anglelabel = new System.Windows.Forms.ToolStripLabel();
			this.anglemode = new System.Windows.Forms.ToolStripComboBox();
			this.freeplacement = new System.Windows.Forms.ToolStripButton();
			this.toolStripSeparator3 = new System.Windows.Forms.ToolStripSeparator();
			this.radiuslabel = new System.Windows.Forms.ToolStripLabel();
			this.radius = new CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown();
			this.brushsmaller = new CodeImp.DoomBuilder.Controls.ToolStripActionButton();
			this.brushbigger = new CodeImp.DoomBuilder.Controls.ToolStripActionButton();
			this.spacinglabel = new System.Windows.Forms.ToolStripLabel();
			this.spacing = new CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown();
			this.densitylabel = new System.Windows.Forms.ToolStripLabel();
			this.density = new CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown();
			this.toolStripSeparator4 = new System.Windows.Forms.ToolStripSeparator();
			this.shapelabel = new System.Windows.Forms.ToolStripLabel();
			this.shapekind = new System.Windows.Forms.ToolStripComboBox();
			this.filled = new System.Windows.Forms.ToolStripButton();
			this.marginlabel = new System.Windows.Forms.ToolStripLabel();
			this.margin = new CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown();
			this.seedlabel = new System.Windows.Forms.ToolStripLabel();
			this.seed = new CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown();
			this.reroll = new CodeImp.DoomBuilder.Controls.ToolStripActionButton();
			this.toolStrip1.SuspendLayout();
			this.SuspendLayout();
			//
			// toolStrip1
			//
			this.toolStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
            this.toolplace,
            this.toolbrush,
            this.toolline,
            this.toolshape,
            this.toolfill,
            this.toolStripSeparator1,
            this.typebutton,
            this.pickbutton,
            this.mixbutton,
            this.toolStripSeparator2,
            this.anglelabel,
            this.anglemode,
            this.freeplacement,
            this.toolStripSeparator3,
            this.radiuslabel,
            this.radius,
            this.brushsmaller,
            this.brushbigger,
            this.spacinglabel,
            this.spacing,
            this.densitylabel,
            this.density,
            this.toolStripSeparator4,
            this.shapelabel,
            this.shapekind,
            this.filled,
            this.marginlabel,
            this.margin,
            this.seedlabel,
            this.seed,
            this.reroll});
			this.toolStrip1.Location = new System.Drawing.Point(0, 0);
			this.toolStrip1.Name = "toolStrip1";
			this.toolStrip1.Size = new System.Drawing.Size(1100, 25);
			this.toolStrip1.TabIndex = 0;
			this.toolStrip1.Text = "toolStrip1";
			//
			// toolplace
			//
			this.toolplace.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
			this.toolplace.Name = "toolplace";
			this.toolplace.Size = new System.Drawing.Size(23, 22);
			this.toolplace.Tag = "placethingstool_place";
			this.toolplace.Text = "&Place";
			this.toolplace.ToolTipText = "Place: one thing per click";
			this.toolplace.Click += new System.EventHandler(this.tool_Click);
			//
			// toolbrush
			//
			this.toolbrush.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
			this.toolbrush.Name = "toolbrush";
			this.toolbrush.Size = new System.Drawing.Size(23, 22);
			this.toolbrush.Tag = "placethingstool_brush";
			this.toolbrush.Text = "&Brush";
			this.toolbrush.ToolTipText = "Brush: scatter things over an area in one drag";
			this.toolbrush.Click += new System.EventHandler(this.tool_Click);
			//
			// toolline
			//
			this.toolline.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
			this.toolline.Name = "toolline";
			this.toolline.Size = new System.Drawing.Size(23, 22);
			this.toolline.Tag = "placethingstool_line";
			this.toolline.Text = "&Line";
			this.toolline.ToolTipText = "Line: a row of things from where the drag starts to where it ends";
			this.toolline.Click += new System.EventHandler(this.tool_Click);
			//
			// toolshape
			//
			this.toolshape.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
			this.toolshape.Name = "toolshape";
			this.toolshape.Size = new System.Drawing.Size(23, 22);
			this.toolshape.Tag = "placethingstool_shape";
			this.toolshape.Text = "&Shape";
			this.toolshape.ToolTipText = "Shape: things on the outline of a dragged shape, or filling it";
			this.toolshape.Click += new System.EventHandler(this.tool_Click);
			//
			// toolfill
			//
			this.toolfill.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
			this.toolfill.Name = "toolfill";
			this.toolfill.Size = new System.Drawing.Size(23, 22);
			this.toolfill.Tag = "placethingstool_fill";
			this.toolfill.Text = "&Fill";
			this.toolfill.ToolTipText = "Fill: scatter things over the selected sectors (or the one under the cursor) in one click";
			this.toolfill.Click += new System.EventHandler(this.tool_Click);
			//
			// toolStripSeparator1
			//
			this.toolStripSeparator1.Name = "toolStripSeparator1";
			this.toolStripSeparator1.Size = new System.Drawing.Size(6, 25);
			//
			// typebutton
			//
			this.typebutton.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text;
			this.typebutton.Name = "typebutton";
			this.typebutton.Size = new System.Drawing.Size(60, 22);
			this.typebutton.Text = "&Type...";
			this.typebutton.ToolTipText = "Choose the type of thing to place";
			this.typebutton.Click += new System.EventHandler(this.typebutton_Click);
			//
			// pickbutton
			//
			this.pickbutton.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text;
			this.pickbutton.Name = "pickbutton";
			this.pickbutton.Size = new System.Drawing.Size(90, 22);
			this.pickbutton.Text = "Pick from &Map";
			this.pickbutton.ToolTipText = "Place copies of the selected thing, or of the next thing you click: its type, angle, flags, action, arguments and fields (or right-click a thing)";
			this.pickbutton.Click += new System.EventHandler(this.pickbutton_Click);
			//
			// mixbutton
			//
			this.mixbutton.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text;
			this.mixbutton.Name = "mixbutton";
			this.mixbutton.Size = new System.Drawing.Size(45, 22);
			this.mixbutton.Text = "Mi&x";
			this.mixbutton.ToolTipText = "More types to mix in: Brush, Line and Shape pick one at random for each thing, Place takes them in turn";
			//
			// toolStripSeparator2
			//
			this.toolStripSeparator2.Name = "toolStripSeparator2";
			this.toolStripSeparator2.Size = new System.Drawing.Size(6, 25);
			//
			// anglelabel
			//
			this.anglelabel.Name = "anglelabel";
			this.anglelabel.Size = new System.Drawing.Size(41, 22);
			this.anglelabel.Text = "Angle:";
			//
			// anglemode
			//
			this.anglemode.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
			this.anglemode.Name = "anglemode";
			this.anglemode.Size = new System.Drawing.Size(164, 25);
			this.anglemode.ToolTipText = "Which way each placed thing faces: the preview's angle, random, toward or away from the 2D cursor, or toward or away from the centre (Brush and Shape) or across the line (Line)";
			this.anglemode.SelectedIndexChanged += new System.EventHandler(this.ValueChanged);
			//
			// freeplacement
			//
			this.freeplacement.CheckOnClick = true;
			this.freeplacement.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
			this.freeplacement.Name = "freeplacement";
			this.freeplacement.Size = new System.Drawing.Size(23, 22);
			this.freeplacement.Text = "&Free Placement";
			this.freeplacement.ToolTipText = "Free Placement: also place things where they would be stuck in a wall, another thing or the void";
			this.freeplacement.CheckedChanged += new System.EventHandler(this.ValueChanged);
			//
			// toolStripSeparator3
			//
			this.toolStripSeparator3.Name = "toolStripSeparator3";
			this.toolStripSeparator3.Size = new System.Drawing.Size(6, 25);
			//
			// radiuslabel
			//
			this.radiuslabel.Name = "radiuslabel";
			this.radiuslabel.Size = new System.Drawing.Size(45, 22);
			this.radiuslabel.Text = "Radius:";
			//
			// radius
			//
			this.radius.AutoSize = false;
			this.radius.Margin = new System.Windows.Forms.Padding(3, 0, 6, 0);
			this.radius.Maximum = new decimal(new int[] {
            1024,
            0,
            0,
            0});
			this.radius.Minimum = new decimal(new int[] {
            8,
            0,
            0,
            0});
			this.radius.Name = "radius";
			this.radius.Size = new System.Drawing.Size(55, 20);
			this.radius.Text = "128";
			this.radius.ToolTipText = "Brush radius in map units";
			this.radius.Value = new decimal(new int[] {
            128,
            0,
            0,
            0});
			this.radius.ValueChanged += new System.EventHandler(this.ValueChanged);
			//
			// brushsmaller
			//
			this.brushsmaller.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
			this.brushsmaller.Name = "brushsmaller";
			this.brushsmaller.Size = new System.Drawing.Size(23, 22);
			this.brushsmaller.Tag = "placethingsbrushsmaller";
			this.brushsmaller.Text = "Brush &Smaller";
			this.brushsmaller.ToolTipText = "Brush smaller";
			this.brushsmaller.Click += new System.EventHandler(this.brushsmaller_Click);
			//
			// brushbigger
			//
			this.brushbigger.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
			this.brushbigger.Name = "brushbigger";
			this.brushbigger.Size = new System.Drawing.Size(23, 22);
			this.brushbigger.Tag = "placethingsbrushbigger";
			this.brushbigger.Text = "Brush B&igger";
			this.brushbigger.ToolTipText = "Brush bigger";
			this.brushbigger.Click += new System.EventHandler(this.brushbigger_Click);
			//
			// spacinglabel
			//
			this.spacinglabel.Name = "spacinglabel";
			this.spacinglabel.Size = new System.Drawing.Size(52, 22);
			this.spacinglabel.Text = "Spacing:";
			//
			// spacing
			//
			this.spacing.AutoSize = false;
			this.spacing.Margin = new System.Windows.Forms.Padding(3, 0, 6, 0);
			this.spacing.Maximum = new decimal(new int[] {
            4096,
            0,
            0,
            0});
			this.spacing.Minimum = new decimal(new int[] {
            0,
            0,
            0,
            0});
			this.spacing.Name = "spacing";
			this.spacing.Size = new System.Drawing.Size(55, 20);
			this.spacing.Text = "0";
			this.spacing.ToolTipText = "Distance between things in map units; at least 16; 0 is Auto (the largest placed type's diameter)";
			this.spacing.Value = new decimal(new int[] {
            0,
            0,
            0,
            0});
			this.spacing.ValueChanged += new System.EventHandler(this.ValueChanged);
			//
			// densitylabel
			//
			this.densitylabel.Name = "densitylabel";
			this.densitylabel.Size = new System.Drawing.Size(50, 22);
			this.densitylabel.Text = "Density:";
			//
			// density
			//
			this.density.AutoSize = false;
			this.density.Margin = new System.Windows.Forms.Padding(3, 0, 6, 0);
			this.density.Maximum = new decimal(new int[] {
            100,
            0,
            0,
            0});
			this.density.Minimum = new decimal(new int[] {
            1,
            0,
            0,
            0});
			this.density.Name = "density";
			this.density.Size = new System.Drawing.Size(46, 20);
			this.density.Text = "50";
			this.density.ToolTipText = "Percentage of the brush's cells that get a thing";
			this.density.Value = new decimal(new int[] {
            50,
            0,
            0,
            0});
			this.density.ValueChanged += new System.EventHandler(this.ValueChanged);
			//
			// toolStripSeparator4
			//
			this.toolStripSeparator4.Name = "toolStripSeparator4";
			this.toolStripSeparator4.Size = new System.Drawing.Size(6, 25);
			//
			// shapelabel
			//
			this.shapelabel.Name = "shapelabel";
			this.shapelabel.Size = new System.Drawing.Size(42, 22);
			this.shapelabel.Text = "Shape:";
			//
			// shapekind
			//
			this.shapekind.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
			this.shapekind.Name = "shapekind";
			this.shapekind.Size = new System.Drawing.Size(110, 25);
			this.shapekind.ToolTipText = "The outline the Shape tool places things on, or fills";
			this.shapekind.SelectedIndexChanged += new System.EventHandler(this.ValueChanged);
			//
			// filled
			//
			this.filled.CheckOnClick = true;
			this.filled.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text;
			this.filled.Name = "filled";
			this.filled.Size = new System.Drawing.Size(40, 22);
			this.filled.Text = "Fille&d";
			this.filled.ToolTipText = "Also fill the shape with things, not only its outline";
			this.filled.CheckedChanged += new System.EventHandler(this.ValueChanged);
			//
			// marginlabel
			//
			this.marginlabel.Name = "marginlabel";
			this.marginlabel.Size = new System.Drawing.Size(48, 22);
			this.marginlabel.Text = "Margin:";
			//
			// margin
			//
			this.margin.AutoSize = false;
			this.margin.Margin = new System.Windows.Forms.Padding(3, 0, 6, 0);
			this.margin.Maximum = new decimal(new int[] {
            1024,
            0,
            0,
            0});
			this.margin.Minimum = new decimal(new int[] {
            0,
            0,
            0,
            0});
			this.margin.Name = "margin";
			this.margin.Size = new System.Drawing.Size(55, 20);
			this.margin.Text = "0";
			this.margin.ToolTipText = "Least distance in map units from a thing's centre to the fill area's outline; 0 is off";
			this.margin.Value = new decimal(new int[] {
            0,
            0,
            0,
            0});
			this.margin.ValueChanged += new System.EventHandler(this.ValueChanged);
			//
			// seedlabel
			//
			this.seedlabel.Name = "seedlabel";
			this.seedlabel.Size = new System.Drawing.Size(35, 22);
			this.seedlabel.Text = "Seed:";
			//
			// seed
			//
			this.seed.AutoSize = false;
			this.seed.Margin = new System.Windows.Forms.Padding(3, 0, 6, 0);
			this.seed.Maximum = new decimal(new int[] {
            2147483647,
            0,
            0,
            0});
			this.seed.Minimum = new decimal(new int[] {
            0,
            0,
            0,
            0});
			this.seed.Name = "seed";
			this.seed.Size = new System.Drawing.Size(85, 20);
			this.seed.Text = "0";
			this.seed.ToolTipText = "The fill layout's seed: type the one a fill reported to get its layout back";
			this.seed.Value = new decimal(new int[] {
            0,
            0,
            0,
            0});
			this.seed.ValueChanged += new System.EventHandler(this.ValueChanged);
			//
			// reroll
			//
			this.reroll.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text;
			this.reroll.Name = "reroll";
			this.reroll.Size = new System.Drawing.Size(45, 22);
			this.reroll.Tag = "placethingsfillreroll";
			this.reroll.Text = "&Reroll";
			this.reroll.ToolTipText = "Roll a new seed: another fill layout";
			this.reroll.Click += new System.EventHandler(this.reroll_Click);
			//
			// PlaceThingsOptionsPanel
			//
			this.AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
			this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi;
			this.Controls.Add(this.toolStrip1);
			this.Name = "PlaceThingsOptionsPanel";
			this.Size = new System.Drawing.Size(1100, 60);
			this.toolStrip1.ResumeLayout(false);
			this.toolStrip1.PerformLayout();
			this.ResumeLayout(false);
			this.PerformLayout();

		}

		#endregion

		private System.Windows.Forms.ToolStrip toolStrip1;
		private CodeImp.DoomBuilder.Controls.ToolStripActionButton toolplace;
		private CodeImp.DoomBuilder.Controls.ToolStripActionButton toolbrush;
		private CodeImp.DoomBuilder.Controls.ToolStripActionButton toolline;
		private CodeImp.DoomBuilder.Controls.ToolStripActionButton toolshape;
		private System.Windows.Forms.ToolStripSeparator toolStripSeparator1;
		private System.Windows.Forms.ToolStripButton typebutton;
		private System.Windows.Forms.ToolStripButton pickbutton;
		private System.Windows.Forms.ToolStripDropDownButton mixbutton;
		private System.Windows.Forms.ToolStripSeparator toolStripSeparator2;
		private System.Windows.Forms.ToolStripLabel anglelabel;
		private System.Windows.Forms.ToolStripComboBox anglemode;
		private System.Windows.Forms.ToolStripButton freeplacement;
		private System.Windows.Forms.ToolStripSeparator toolStripSeparator3;
		private System.Windows.Forms.ToolStripLabel radiuslabel;
		private CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown radius;
		private CodeImp.DoomBuilder.Controls.ToolStripActionButton brushsmaller;
		private CodeImp.DoomBuilder.Controls.ToolStripActionButton brushbigger;
		private System.Windows.Forms.ToolStripLabel spacinglabel;
		private CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown spacing;
		private System.Windows.Forms.ToolStripLabel densitylabel;
		private CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown density;
		private System.Windows.Forms.ToolStripSeparator toolStripSeparator4;
		private System.Windows.Forms.ToolStripLabel shapelabel;
		private System.Windows.Forms.ToolStripComboBox shapekind;
		private System.Windows.Forms.ToolStripButton filled;
		private CodeImp.DoomBuilder.Controls.ToolStripActionButton toolfill;
		private System.Windows.Forms.ToolStripLabel marginlabel;
		private CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown margin;
		private System.Windows.Forms.ToolStripLabel seedlabel;
		private CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown seed;
		private CodeImp.DoomBuilder.Controls.ToolStripActionButton reroll;
	}
}
