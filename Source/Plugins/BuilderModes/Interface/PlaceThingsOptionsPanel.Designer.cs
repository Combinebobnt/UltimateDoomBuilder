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
			this.toolplace = new System.Windows.Forms.ToolStripButton();
			this.toolbrush = new System.Windows.Forms.ToolStripButton();
			this.toolline = new System.Windows.Forms.ToolStripButton();
			this.toolshape = new System.Windows.Forms.ToolStripButton();
			this.toolStripSeparator1 = new System.Windows.Forms.ToolStripSeparator();
			this.typebutton = new System.Windows.Forms.ToolStripButton();
			this.pickbutton = new System.Windows.Forms.ToolStripButton();
			this.toolStripSeparator2 = new System.Windows.Forms.ToolStripSeparator();
			this.anglelabel = new System.Windows.Forms.ToolStripLabel();
			this.anglemode = new System.Windows.Forms.ToolStripComboBox();
			this.freeplacement = new System.Windows.Forms.ToolStripButton();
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
            this.toolStripSeparator1,
            this.typebutton,
            this.pickbutton,
            this.toolStripSeparator2,
            this.anglelabel,
            this.anglemode,
            this.freeplacement});
			this.toolStrip1.Location = new System.Drawing.Point(0, 0);
			this.toolStrip1.Name = "toolStrip1";
			this.toolStrip1.Size = new System.Drawing.Size(750, 25);
			this.toolStrip1.TabIndex = 0;
			this.toolStrip1.Text = "toolStrip1";
			//
			// toolplace
			//
			this.toolplace.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
			this.toolplace.Name = "toolplace";
			this.toolplace.Size = new System.Drawing.Size(23, 22);
			this.toolplace.Text = "&Place";
			this.toolplace.ToolTipText = "Place: one thing per click";
			this.toolplace.Click += new System.EventHandler(this.tool_Click);
			//
			// toolbrush
			//
			this.toolbrush.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
			this.toolbrush.Name = "toolbrush";
			this.toolbrush.Size = new System.Drawing.Size(23, 22);
			this.toolbrush.Text = "&Brush";
			this.toolbrush.ToolTipText = "Brush: scatter things over an area in one drag";
			this.toolbrush.Click += new System.EventHandler(this.tool_Click);
			//
			// toolline
			//
			this.toolline.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
			this.toolline.Name = "toolline";
			this.toolline.Size = new System.Drawing.Size(23, 22);
			this.toolline.Text = "&Line";
			this.toolline.ToolTipText = "Line: a row of things from where the drag starts to where it ends";
			this.toolline.Click += new System.EventHandler(this.tool_Click);
			//
			// toolshape
			//
			this.toolshape.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
			this.toolshape.Name = "toolshape";
			this.toolshape.Size = new System.Drawing.Size(23, 22);
			this.toolshape.Text = "&Shape";
			this.toolshape.ToolTipText = "Shape: things on the outline of a dragged shape, or filling it";
			this.toolshape.Click += new System.EventHandler(this.tool_Click);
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
			this.pickbutton.ToolTipText = "Place copies of the highlighted thing: its type, angle, flags, action, arguments and fields (or right-click a thing)";
			this.pickbutton.Click += new System.EventHandler(this.pickbutton_Click);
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
			this.anglemode.Size = new System.Drawing.Size(150, 25);
			this.anglemode.ToolTipText = "&Angle";
			this.anglemode.SelectedIndexChanged += new System.EventHandler(this.ValueChanged);
			//
			// freeplacement
			//
			this.freeplacement.CheckOnClick = true;
			this.freeplacement.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text;
			this.freeplacement.Name = "freeplacement";
			this.freeplacement.Size = new System.Drawing.Size(90, 22);
			this.freeplacement.Text = "&Free Placement";
			this.freeplacement.ToolTipText = "Also place things where they would be stuck in a wall, another thing or the void";
			this.freeplacement.CheckedChanged += new System.EventHandler(this.ValueChanged);
			//
			// PlaceThingsOptionsPanel
			//
			this.AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
			this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi;
			this.Controls.Add(this.toolStrip1);
			this.Name = "PlaceThingsOptionsPanel";
			this.Size = new System.Drawing.Size(750, 60);
			this.toolStrip1.ResumeLayout(false);
			this.toolStrip1.PerformLayout();
			this.ResumeLayout(false);
			this.PerformLayout();

		}

		#endregion

		private System.Windows.Forms.ToolStrip toolStrip1;
		private System.Windows.Forms.ToolStripButton toolplace;
		private System.Windows.Forms.ToolStripButton toolbrush;
		private System.Windows.Forms.ToolStripButton toolline;
		private System.Windows.Forms.ToolStripButton toolshape;
		private System.Windows.Forms.ToolStripSeparator toolStripSeparator1;
		private System.Windows.Forms.ToolStripButton typebutton;
		private System.Windows.Forms.ToolStripButton pickbutton;
		private System.Windows.Forms.ToolStripSeparator toolStripSeparator2;
		private System.Windows.Forms.ToolStripLabel anglelabel;
		private System.Windows.Forms.ToolStripComboBox anglemode;
		private System.Windows.Forms.ToolStripButton freeplacement;
	}
}
