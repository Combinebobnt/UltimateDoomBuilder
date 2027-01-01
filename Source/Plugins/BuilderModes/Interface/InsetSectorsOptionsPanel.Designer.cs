namespace CodeImp.DoomBuilder.BuilderModes.Interface
{
	partial class InsetSectorsOptionsPanel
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
			if(disposing) MenusForm.DisposePanelItems(menu, lentitems);
			base.Dispose(disposing);
		}

		#region Component Designer generated code

		/// <summary>
		/// Required method for Designer support - do not modify
		/// the contents of this method with the code editor.
		/// </summary>
		private void InitializeComponent()
		{
			this.toolstrip = new System.Windows.Forms.ToolStrip();
			this.distancelabel = new System.Windows.Forms.ToolStripLabel();
			this.distance = new CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown();
			this.flip = new System.Windows.Forms.ToolStripButton();
			this.ringslabel = new System.Windows.Forms.ToolStripLabel();
			this.rings = new CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown();
			this.separator1 = new System.Windows.Forms.ToolStripSeparator();
			this.floorlabel = new System.Windows.Forms.ToolStripLabel();
			this.floorstep = new CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown();
			this.ceillabel = new System.Windows.Forms.ToolStripLabel();
			this.ceilstep = new CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown();
			this.brightlabel = new System.Windows.Forms.ToolStripLabel();
			this.brightstep = new CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown();
			this.reset = new System.Windows.Forms.ToolStripButton();
			this.separator2 = new System.Windows.Forms.ToolStripSeparator();
			this.apply = new System.Windows.Forms.ToolStripButton();
			this.cancel = new System.Windows.Forms.ToolStripButton();
			this.toolstrip.SuspendLayout();
			this.SuspendLayout();
			//
			// toolstrip
			//
			this.toolstrip.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
            this.distancelabel,
            this.distance,
            this.flip,
            this.ringslabel,
            this.rings,
            this.separator1,
            this.floorlabel,
            this.floorstep,
            this.ceillabel,
            this.ceilstep,
            this.brightlabel,
            this.brightstep,
            this.reset,
            this.separator2,
            this.cancel,
            this.apply});
			this.toolstrip.Location = new System.Drawing.Point(0, 0);
			this.toolstrip.Name = "toolstrip";
			this.toolstrip.Size = new System.Drawing.Size(900, 25);
			this.toolstrip.TabIndex = 0;
			this.toolstrip.Text = "toolStrip1";
			//
			// distancelabel
			//
			this.distancelabel.Name = "distancelabel";
			this.distancelabel.Size = new System.Drawing.Size(55, 22);
			this.distancelabel.Text = "Distance:";
			//
			// distance
			//
			this.distance.AutoSize = false;
			this.distance.Increment = new decimal(new int[] {
            8,
            0,
            0,
            0});
			this.distance.Margin = new System.Windows.Forms.Padding(3, 0, 6, 0);
			this.distance.Maximum = new decimal(new int[] {
            10000,
            0,
            0,
            0});
			this.distance.Minimum = new decimal(new int[] {
            10000,
            0,
            0,
            -2147483648});
			this.distance.Name = "distance";
			this.distance.Size = new System.Drawing.Size(56, 25);
			this.distance.Text = "16";
			this.distance.ToolTipText = "How far apart the rings are, in map units; positive insets towards the selection's inside, negative outsets";
			this.distance.Value = new decimal(new int[] {
            16,
            0,
            0,
            0});
			this.distance.ValueChanged += new System.EventHandler(this.OnUIValuesChanged);
			//
			// flip
			//
			this.flip.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
			this.flip.Image = global::CodeImp.DoomBuilder.BuilderModes.Properties.Resources.Flip;
			this.flip.ImageTransparentColor = System.Drawing.Color.Magenta;
			this.flip.Name = "flip";
			this.flip.Size = new System.Drawing.Size(23, 22);
			this.flip.Text = "Flip Direction";
			this.flip.ToolTipText = "Switch between inset and outset";
			this.flip.Click += new System.EventHandler(this.flip_Click);
			//
			// ringslabel
			//
			this.ringslabel.Name = "ringslabel";
			this.ringslabel.Size = new System.Drawing.Size(40, 22);
			this.ringslabel.Text = "Rings:";
			//
			// rings
			//
			this.rings.AutoSize = false;
			this.rings.Margin = new System.Windows.Forms.Padding(3, 0, 6, 0);
			this.rings.Maximum = new decimal(new int[] {
            32,
            0,
            0,
            0});
			this.rings.Minimum = new decimal(new int[] {
            1,
            0,
            0,
            0});
			this.rings.Name = "rings";
			this.rings.Size = new System.Drawing.Size(44, 25);
			this.rings.Text = "1";
			this.rings.ToolTipText = "How many nested rings to draw, one distance apart";
			this.rings.Value = new decimal(new int[] {
            1,
            0,
            0,
            0});
			this.rings.ValueChanged += new System.EventHandler(this.OnUIValuesChanged);
			//
			// separator1
			//
			this.separator1.Name = "separator1";
			this.separator1.Size = new System.Drawing.Size(6, 25);
			//
			// floorlabel
			//
			this.floorlabel.Name = "floorlabel";
			this.floorlabel.Size = new System.Drawing.Size(65, 22);
			this.floorlabel.Text = "Floor step:";
			//
			// floorstep
			//
			this.floorstep.AutoSize = false;
			this.floorstep.Increment = new decimal(new int[] {
            8,
            0,
            0,
            0});
			this.floorstep.Margin = new System.Windows.Forms.Padding(3, 0, 6, 0);
			this.floorstep.Maximum = new decimal(new int[] {
            32767,
            0,
            0,
            0});
			this.floorstep.Minimum = new decimal(new int[] {
            32768,
            0,
            0,
            -2147483648});
			this.floorstep.Name = "floorstep";
			this.floorstep.Size = new System.Drawing.Size(56, 25);
			this.floorstep.Text = "0";
			this.floorstep.ToolTipText = "Added to the floor height once per ring away from the original outline";
			this.floorstep.ValueChanged += new System.EventHandler(this.OnUIValuesChanged);
			//
			// ceillabel
			//
			this.ceillabel.Name = "ceillabel";
			this.ceillabel.Size = new System.Drawing.Size(75, 22);
			this.ceillabel.Text = "Ceiling step:";
			//
			// ceilstep
			//
			this.ceilstep.AutoSize = false;
			this.ceilstep.Increment = new decimal(new int[] {
            8,
            0,
            0,
            0});
			this.ceilstep.Margin = new System.Windows.Forms.Padding(3, 0, 6, 0);
			this.ceilstep.Maximum = new decimal(new int[] {
            32767,
            0,
            0,
            0});
			this.ceilstep.Minimum = new decimal(new int[] {
            32768,
            0,
            0,
            -2147483648});
			this.ceilstep.Name = "ceilstep";
			this.ceilstep.Size = new System.Drawing.Size(56, 25);
			this.ceilstep.Text = "0";
			this.ceilstep.ToolTipText = "Added to the ceiling height once per ring away from the original outline";
			this.ceilstep.ValueChanged += new System.EventHandler(this.OnUIValuesChanged);
			//
			// brightlabel
			//
			this.brightlabel.Name = "brightlabel";
			this.brightlabel.Size = new System.Drawing.Size(70, 22);
			this.brightlabel.Text = "Light step:";
			//
			// brightstep
			//
			this.brightstep.AutoSize = false;
			this.brightstep.Increment = new decimal(new int[] {
            8,
            0,
            0,
            0});
			this.brightstep.Margin = new System.Windows.Forms.Padding(3, 0, 6, 0);
			this.brightstep.Maximum = new decimal(new int[] {
            255,
            0,
            0,
            0});
			this.brightstep.Minimum = new decimal(new int[] {
            255,
            0,
            0,
            -2147483648});
			this.brightstep.Name = "brightstep";
			this.brightstep.Size = new System.Drawing.Size(50, 25);
			this.brightstep.Text = "0";
			this.brightstep.ToolTipText = "Added to the brightness once per ring away from the original outline (kept within 0 to 255)";
			this.brightstep.ValueChanged += new System.EventHandler(this.OnUIValuesChanged);
			//
			// reset
			//
			this.reset.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
			this.reset.Image = global::CodeImp.DoomBuilder.BuilderModes.Properties.Resources.Reset;
			this.reset.ImageTransparentColor = System.Drawing.Color.Magenta;
			this.reset.Margin = new System.Windows.Forms.Padding(0, 1, 3, 2);
			this.reset.Name = "reset";
			this.reset.Size = new System.Drawing.Size(23, 22);
			this.reset.Text = "Reset";
			this.reset.ToolTipText = "Reset the distance to 16, the rings to 1 and every step to 0";
			this.reset.Click += new System.EventHandler(this.reset_Click);
			//
			// separator2
			//
			this.separator2.Name = "separator2";
			this.separator2.Size = new System.Drawing.Size(6, 25);
			//
			// apply
			//
			this.apply.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
			this.apply.Image = global::CodeImp.DoomBuilder.BuilderModes.Properties.Resources.Check;
			this.apply.ImageTransparentColor = System.Drawing.Color.Magenta;
			this.apply.Margin = new System.Windows.Forms.Padding(6, 1, 0, 2);
			this.apply.Name = "apply";
			this.apply.Overflow = System.Windows.Forms.ToolStripItemOverflow.Never;
			this.apply.Size = new System.Drawing.Size(23, 22);
			this.apply.Text = "Apply";
			this.apply.ToolTipText = "Draw the rings";
			this.apply.Click += new System.EventHandler(this.apply_Click);
			//
			// cancel
			//
			this.cancel.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Image;
			this.cancel.Image = global::CodeImp.DoomBuilder.BuilderModes.Properties.Resources.Close;
			this.cancel.ImageTransparentColor = System.Drawing.Color.Magenta;
			this.cancel.Name = "cancel";
			this.cancel.Overflow = System.Windows.Forms.ToolStripItemOverflow.Never;
			this.cancel.Size = new System.Drawing.Size(23, 22);
			this.cancel.Text = "Cancel";
			this.cancel.ToolTipText = "Leave without drawing";
			this.cancel.Click += new System.EventHandler(this.cancel_Click);
			//
			// InsetSectorsOptionsPanel
			//
			this.AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
			this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi;
			this.Controls.Add(this.toolstrip);
			this.Name = "InsetSectorsOptionsPanel";
			this.Size = new System.Drawing.Size(900, 60);
			this.toolstrip.ResumeLayout(false);
			this.toolstrip.PerformLayout();
			this.ResumeLayout(false);
			this.PerformLayout();

		}

		#endregion

		private System.Windows.Forms.ToolStrip toolstrip;
		private System.Windows.Forms.ToolStripLabel distancelabel;
		private CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown distance;
		private System.Windows.Forms.ToolStripButton flip;
		private System.Windows.Forms.ToolStripLabel ringslabel;
		private CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown rings;
		private System.Windows.Forms.ToolStripSeparator separator1;
		private System.Windows.Forms.ToolStripLabel floorlabel;
		private CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown floorstep;
		private System.Windows.Forms.ToolStripLabel ceillabel;
		private CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown ceilstep;
		private System.Windows.Forms.ToolStripLabel brightlabel;
		private CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown brightstep;
		private System.Windows.Forms.ToolStripButton reset;
		private System.Windows.Forms.ToolStripSeparator separator2;
		private System.Windows.Forms.ToolStripButton apply;
		private System.Windows.Forms.ToolStripButton cancel;
	}
}
