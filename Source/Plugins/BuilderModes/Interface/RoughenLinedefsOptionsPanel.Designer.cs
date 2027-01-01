namespace CodeImp.DoomBuilder.BuilderModes.Interface
{
	partial class RoughenLinedefsOptionsPanel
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
			this.segmentlabel = new System.Windows.Forms.ToolStripLabel();
			this.segment = new CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown();
			this.displacementlabel = new System.Windows.Forms.ToolStripLabel();
			this.displacement = new CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown();
			this.seedlabel = new System.Windows.Forms.ToolStripLabel();
			this.seed = new CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown();
			this.newseed = new System.Windows.Forms.ToolStripButton();
			this.reset = new System.Windows.Forms.ToolStripButton();
			this.separator1 = new System.Windows.Forms.ToolStripSeparator();
			this.direction = new System.Windows.Forms.ToolStripComboBox();
			this.keepcorners = new System.Windows.Forms.ToolStripButton();
			this.separator2 = new System.Windows.Forms.ToolStripSeparator();
			this.apply = new System.Windows.Forms.ToolStripButton();
			this.cancel = new System.Windows.Forms.ToolStripButton();
			this.toolstrip.SuspendLayout();
			this.SuspendLayout();
			//
			// toolstrip
			//
			this.toolstrip.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
            this.segmentlabel,
            this.segment,
            this.displacementlabel,
            this.displacement,
            this.seedlabel,
            this.seed,
            this.newseed,
            this.reset,
            this.separator1,
            this.direction,
            this.keepcorners,
            this.separator2,
            this.cancel,
            this.apply});
			this.toolstrip.Location = new System.Drawing.Point(0, 0);
			this.toolstrip.Name = "toolstrip";
			this.toolstrip.Size = new System.Drawing.Size(860, 25);
			this.toolstrip.TabIndex = 0;
			this.toolstrip.Text = "toolStrip1";
			//
			// segmentlabel
			//
			this.segmentlabel.Name = "segmentlabel";
			this.segmentlabel.Size = new System.Drawing.Size(55, 22);
			this.segmentlabel.Text = "Segment:";
			//
			// segment
			//
			this.segment.AutoSize = false;
			this.segment.Increment = new decimal(new int[] {
            8,
            0,
            0,
            0});
			this.segment.Margin = new System.Windows.Forms.Padding(3, 0, 6, 0);
			this.segment.Maximum = new decimal(new int[] {
            1024,
            0,
            0,
            0});
			this.segment.Minimum = new decimal(new int[] {
            8,
            0,
            0,
            0});
			this.segment.Name = "segment";
			this.segment.Size = new System.Drawing.Size(56, 22);
			this.segment.Text = "32";
			this.segment.ToolTipText = "Segment length: the new lines are about this long";
			this.segment.Value = new decimal(new int[] {
            32,
            0,
            0,
            0});
			this.segment.ValueChanged += new System.EventHandler(this.OnUIValuesChanged);
			//
			// displacementlabel
			//
			this.displacementlabel.Name = "displacementlabel";
			this.displacementlabel.Size = new System.Drawing.Size(80, 22);
			this.displacementlabel.Text = "Displacement:";
			//
			// displacement
			//
			this.displacement.AutoSize = false;
			this.displacement.Increment = new decimal(new int[] {
            1,
            0,
            0,
            0});
			this.displacement.Margin = new System.Windows.Forms.Padding(3, 0, 6, 0);
			this.displacement.Maximum = new decimal(new int[] {
            512,
            0,
            0,
            0});
			this.displacement.Minimum = new decimal(new int[] {
            0,
            0,
            0,
            0});
			this.displacement.Name = "displacement";
			this.displacement.Size = new System.Drawing.Size(56, 22);
			this.displacement.Text = "8";
			this.displacement.ToolTipText = "Displacement: the furthest a new vertex moves sideways, in map units";
			this.displacement.Value = new decimal(new int[] {
            8,
            0,
            0,
            0});
			this.displacement.ValueChanged += new System.EventHandler(this.OnUIValuesChanged);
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
			this.seed.Increment = new decimal(new int[] {
            1,
            0,
            0,
            0});
			this.seed.Margin = new System.Windows.Forms.Padding(3, 0, 3, 0);
			this.seed.Maximum = new decimal(new int[] {
            9999,
            0,
            0,
            0});
			this.seed.Minimum = new decimal(new int[] {
            0,
            0,
            0,
            0});
			this.seed.Name = "seed";
			this.seed.Size = new System.Drawing.Size(56, 22);
			this.seed.Text = "1";
			this.seed.Value = new decimal(new int[] {
            1,
            0,
            0,
            0});
			this.seed.ValueChanged += new System.EventHandler(this.OnUIValuesChanged);
			//
			// newseed
			//
			this.newseed.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text;
			this.newseed.Margin = new System.Windows.Forms.Padding(0, 1, 3, 2);
			this.newseed.Name = "newseed";
			this.newseed.Size = new System.Drawing.Size(62, 22);
			this.newseed.Text = "New Seed";
			this.newseed.ToolTipText = "Pick a random seed for a different shape";
			this.newseed.Click += new System.EventHandler(this.newseed_Click);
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
			this.reset.Click += new System.EventHandler(this.reset_Click);
			//
			// separator1
			//
			this.separator1.Name = "separator1";
			this.separator1.Size = new System.Drawing.Size(6, 25);
			//
			// direction
			//
			this.direction.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
			this.direction.Items.AddRange(new object[] {
            "Both sides",
            "Into the sector",
            "Away from the sector"});
			this.direction.Name = "direction";
			this.direction.Size = new System.Drawing.Size(140, 25);
			this.direction.ToolTipText = "Which side of each line the new vertices move to";
			this.direction.SelectedIndexChanged += new System.EventHandler(this.OnUIValuesChanged);
			//
			// keepcorners
			//
			this.keepcorners.Checked = true;
			this.keepcorners.CheckOnClick = true;
			this.keepcorners.CheckState = System.Windows.Forms.CheckState.Checked;
			this.keepcorners.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text;
			this.keepcorners.Margin = new System.Windows.Forms.Padding(3, 1, 3, 2);
			this.keepcorners.Name = "keepcorners";
			this.keepcorners.Size = new System.Drawing.Size(84, 22);
			this.keepcorners.Text = "Keep Corners";
			this.keepcorners.ToolTipText = "Keep the original vertices in place. Off: a vertex joining two selected lines moves too.";
			this.keepcorners.CheckedChanged += new System.EventHandler(this.OnUIValuesChanged);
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
			this.cancel.Click += new System.EventHandler(this.cancel_Click);
			//
			// RoughenLinedefsOptionsPanel
			//
			this.AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
			this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi;
			this.Controls.Add(this.toolstrip);
			this.Name = "RoughenLinedefsOptionsPanel";
			this.Size = new System.Drawing.Size(860, 60);
			this.toolstrip.ResumeLayout(false);
			this.toolstrip.PerformLayout();
			this.ResumeLayout(false);
			this.PerformLayout();

		}

		#endregion

		private System.Windows.Forms.ToolStrip toolstrip;
		private System.Windows.Forms.ToolStripLabel segmentlabel;
		private CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown segment;
		private System.Windows.Forms.ToolStripLabel displacementlabel;
		private CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown displacement;
		private System.Windows.Forms.ToolStripLabel seedlabel;
		private CodeImp.DoomBuilder.Controls.ToolStripNumericUpDown seed;
		private System.Windows.Forms.ToolStripButton newseed;
		private System.Windows.Forms.ToolStripButton reset;
		private System.Windows.Forms.ToolStripSeparator separator1;
		private System.Windows.Forms.ToolStripComboBox direction;
		private System.Windows.Forms.ToolStripButton keepcorners;
		private System.Windows.Forms.ToolStripSeparator separator2;
		private System.Windows.Forms.ToolStripButton apply;
		private System.Windows.Forms.ToolStripButton cancel;
	}
}
