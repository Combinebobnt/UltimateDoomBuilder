namespace CodeImp.DoomBuilder.BuilderModes
{
	partial class FindReplaceForm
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

		#region Windows Form Designer generated code

		/// <summary>
		/// Required method for Designer support - do not modify
		/// the contents of this method with the code editor.
		/// </summary>
		private void InitializeComponent()
		{
			this.components = new System.ComponentModel.Container();
			System.Windows.Forms.Label label1;
			this.labelfind = new System.Windows.Forms.Label();
			this.searchtypes = new System.Windows.Forms.ComboBox();
			this.findinput = new CodeImp.DoomBuilder.Controls.AutoSelectTextbox();
			this.browsefind = new System.Windows.Forms.Button();
			this.withinselection = new System.Windows.Forms.CheckBox();
			this.browsereplace = new System.Windows.Forms.Button();
			this.replaceinput = new CodeImp.DoomBuilder.Controls.AutoSelectTextbox();
			this.findbutton = new System.Windows.Forms.Button();
			this.closebutton = new System.Windows.Forms.Button();
			this.resultslist = new System.Windows.Forms.ListView();
			this.colelement = new System.Windows.Forms.ColumnHeader();
			this.colindex = new System.Windows.Forms.ColumnHeader();
			this.colsummary = new System.Windows.Forms.ColumnHeader();
			this.colnote = new System.Windows.Forms.ColumnHeader();
			this.resultscount = new System.Windows.Forms.Label();
			this.resultspanel = new System.Windows.Forms.Panel();
			this.checkallbutton = new System.Windows.Forms.Button();
			this.checknonebutton = new System.Windows.Forms.Button();
			this.gotobutton = new System.Windows.Forms.Button();
			this.selectbutton = new System.Windows.Forms.Button();
			this.exportbutton = new System.Windows.Forms.Button();
			this.usagesbutton = new System.Windows.Forms.Button();
			this.backbutton = new System.Windows.Forms.Button();
			this.deletebutton = new System.Windows.Forms.Button();
			this.editbutton = new System.Windows.Forms.Button();
			this.setsubject = new System.Windows.Forms.ComboBox();
			this.setkey = new System.Windows.Forms.ComboBox();
			this.setvalue = new System.Windows.Forms.ComboBox();
			this.setbrowse = new System.Windows.Forms.Button();
			this.setbutton = new System.Windows.Forms.Button();
			this.doreplace = new System.Windows.Forms.CheckBox();
			this.tooltip = new System.Windows.Forms.ToolTip(this.components);
			this.tabs = new System.Windows.Forms.TabControl();
			this.tabfield = new System.Windows.Forms.TabPage();
			this.tabquery = new System.Windows.Forms.TabPage();
			this.queryeditor = new CodeImp.DoomBuilder.BuilderModes.MapQueryRulesEditor();
			label1 = new System.Windows.Forms.Label();
			this.resultspanel.SuspendLayout();
			this.tabs.SuspendLayout();
			this.tabfield.SuspendLayout();
			this.tabquery.SuspendLayout();
			this.SuspendLayout();
			// 
			// label1
			// 
			label1.AutoSize = true;
			label1.Location = new System.Drawing.Point(36, 15);
			label1.Name = "label1";
			label1.Size = new System.Drawing.Size(67, 13);
			label1.TabIndex = 0;
			label1.Text = "Search type:";
			// 
			// labelfind
			// 
			this.labelfind.AutoSize = true;
			this.labelfind.Location = new System.Drawing.Point(47, 51);
			this.labelfind.Name = "labelfind";
			this.labelfind.Size = new System.Drawing.Size(56, 13);
			this.labelfind.TabIndex = 2;
			this.labelfind.Text = "Find what:";
			// 
			// searchtypes
			// 
			this.searchtypes.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
			this.searchtypes.FormattingEnabled = true;
			this.searchtypes.Location = new System.Drawing.Point(109, 12);
			this.searchtypes.MaxDropDownItems = 40;
			this.searchtypes.Name = "searchtypes";
			this.searchtypes.Size = new System.Drawing.Size(230, 21);
			this.searchtypes.Sorted = true;
			this.searchtypes.TabIndex = 0;
			this.searchtypes.SelectedIndexChanged += new System.EventHandler(this.searchtypes_SelectedIndexChanged);
			// 
			// findinput
			// 
			this.findinput.Location = new System.Drawing.Point(109, 48);
			this.findinput.Name = "findinput";
			this.findinput.Size = new System.Drawing.Size(196, 20);
			this.findinput.TabIndex = 1;
			this.findinput.TextChanged += new System.EventHandler(this.findinput_TextChanged);
			// 
			// browsefind
			// 
			this.browsefind.Image = global::CodeImp.DoomBuilder.BuilderModes.Properties.Resources.treeview;
			this.browsefind.Location = new System.Drawing.Point(311, 45);
			this.browsefind.Name = "browsefind";
			this.browsefind.Size = new System.Drawing.Size(28, 25);
			this.browsefind.TabIndex = 2;
			this.browsefind.UseVisualStyleBackColor = true;
			this.browsefind.Click += new System.EventHandler(this.browsefind_Click);
			// 
			// withinselection
			// 
			this.withinselection.AutoSize = true;
			this.withinselection.Location = new System.Drawing.Point(109, 76);
			this.withinselection.Name = "withinselection";
			this.withinselection.Size = new System.Drawing.Size(137, 17);
			this.withinselection.TabIndex = 3;
			this.withinselection.Text = "Within current selection";
			this.withinselection.UseVisualStyleBackColor = true;
			// 
			// browsereplace
			// 
			this.browsereplace.Enabled = false;
			this.browsereplace.Image = global::CodeImp.DoomBuilder.BuilderModes.Properties.Resources.treeview;
			this.browsereplace.Location = new System.Drawing.Point(311, 97);
			this.browsereplace.Name = "browsereplace";
			this.browsereplace.Size = new System.Drawing.Size(28, 25);
			this.browsereplace.TabIndex = 6;
			this.browsereplace.UseVisualStyleBackColor = true;
			this.browsereplace.Click += new System.EventHandler(this.browsereplace_Click);
			// 
			// replaceinput
			// 
			this.replaceinput.Enabled = false;
			this.replaceinput.Location = new System.Drawing.Point(109, 100);
			this.replaceinput.Name = "replaceinput";
			this.replaceinput.Size = new System.Drawing.Size(196, 20);
			this.replaceinput.TabIndex = 5;
			// 
			// doreplace
			// 
			this.doreplace.AutoSize = true;
			this.doreplace.Location = new System.Drawing.Point(12, 102);
			this.doreplace.Name = "doreplace";
			this.doreplace.Size = new System.Drawing.Size(91, 17);
			this.doreplace.TabIndex = 4;
			this.doreplace.Text = "Replace with:";
			this.doreplace.UseVisualStyleBackColor = true;
			this.doreplace.CheckedChanged += new System.EventHandler(this.doreplace_CheckedChanged);
			// 
			// tabfield
			// 
			this.tabfield.Controls.Add(label1);
			this.tabfield.Controls.Add(this.searchtypes);
			this.tabfield.Controls.Add(this.labelfind);
			this.tabfield.Controls.Add(this.findinput);
			this.tabfield.Controls.Add(this.browsefind);
			this.tabfield.Controls.Add(this.withinselection);
			this.tabfield.Controls.Add(this.doreplace);
			this.tabfield.Controls.Add(this.replaceinput);
			this.tabfield.Controls.Add(this.browsereplace);
			this.tabfield.Location = new System.Drawing.Point(4, 22);
			this.tabfield.Name = "tabfield";
			this.tabfield.Padding = new System.Windows.Forms.Padding(3);
			this.tabfield.Size = new System.Drawing.Size(362, 130);
			this.tabfield.TabIndex = 0;
			this.tabfield.Text = "Field";
			this.tabfield.UseVisualStyleBackColor = true;
			//
			// queryeditor
			//
			this.queryeditor.Dock = System.Windows.Forms.DockStyle.Fill;
			this.queryeditor.Location = new System.Drawing.Point(3, 3);
			this.queryeditor.Name = "queryeditor";
			this.queryeditor.Size = new System.Drawing.Size(356, 256);
			this.queryeditor.TabIndex = 0;
			this.queryeditor.QueryChanged += new System.EventHandler(this.queryeditor_QueryChanged);
			//
			// tabquery
			//
			this.tabquery.Controls.Add(this.queryeditor);
			this.tabquery.Location = new System.Drawing.Point(4, 22);
			this.tabquery.Name = "tabquery";
			this.tabquery.Padding = new System.Windows.Forms.Padding(3);
			this.tabquery.Size = new System.Drawing.Size(362, 262);
			this.tabquery.TabIndex = 1;
			this.tabquery.Text = "Query";
			this.tabquery.UseVisualStyleBackColor = true;
			//
			// tabs
			//
			this.tabs.Controls.Add(this.tabfield);
			this.tabs.Controls.Add(this.tabquery);
			this.tabs.Location = new System.Drawing.Point(6, 6);
			this.tabs.Name = "tabs";
			this.tabs.SelectedIndex = 0;
			this.tabs.Size = new System.Drawing.Size(370, 156);
			this.tabs.TabIndex = 0;
			this.tabs.SelectedIndexChanged += new System.EventHandler(this.tabs_SelectedIndexChanged);
			// 
			// findbutton
			// 
			this.findbutton.Enabled = false;
			this.findbutton.Location = new System.Drawing.Point(386, 28);
			this.findbutton.Name = "findbutton";
			this.findbutton.Size = new System.Drawing.Size(74, 25);
			this.findbutton.TabIndex = 1;
			this.findbutton.Text = "Find";
			this.findbutton.UseVisualStyleBackColor = true;
			this.findbutton.Click += new System.EventHandler(this.findbutton_Click);
			// 
			// closebutton
			// 
			this.closebutton.DialogResult = System.Windows.Forms.DialogResult.Cancel;
			this.closebutton.Location = new System.Drawing.Point(386, 57);
			this.closebutton.Name = "closebutton";
			this.closebutton.Size = new System.Drawing.Size(74, 25);
			this.closebutton.TabIndex = 2;
			this.closebutton.Text = "Close";
			this.closebutton.UseVisualStyleBackColor = true;
			this.closebutton.Click += new System.EventHandler(this.closebutton_Click);
			// 
			// colelement
			// 
			this.colelement.Text = "Element";
			this.colelement.Width = 70;
			// 
			// colindex
			// 
			this.colindex.Text = "Index";
			this.colindex.Width = 55;
			// 
			// colsummary
			// 
			this.colsummary.Text = "Summary";
			this.colsummary.Width = 200;
			// 
			// colnote
			// 
			this.colnote.Text = "Note";
			this.colnote.Width = 100;
			// 
			// resultslist
			// 
			this.resultslist.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
						| System.Windows.Forms.AnchorStyles.Left)
						| System.Windows.Forms.AnchorStyles.Right)));
			this.resultslist.CheckBoxes = true;
			this.resultslist.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
			this.colelement,
			this.colindex,
			this.colsummary,
			this.colnote});
			this.resultslist.FullRowSelect = true;
			this.resultslist.HideSelection = false;
			this.resultslist.Location = new System.Drawing.Point(9, 24);
			this.resultslist.Margin = new System.Windows.Forms.Padding(1);
			this.resultslist.MultiSelect = false;
			this.resultslist.Name = "resultslist";
			this.resultslist.Size = new System.Drawing.Size(452, 214);
			this.resultslist.TabIndex = 0;
			this.resultslist.UseCompatibleStateImageBehavior = false;
			this.resultslist.View = System.Windows.Forms.View.Details;
			this.resultslist.ItemChecked += new System.Windows.Forms.ItemCheckedEventHandler(this.resultslist_ItemChecked);
			this.resultslist.SelectedIndexChanged += new System.EventHandler(this.resultslist_SelectedIndexChanged);
			this.resultslist.ItemCheck += new System.Windows.Forms.ItemCheckEventHandler(this.resultslist_ItemCheck);
			this.resultslist.KeyDown += new System.Windows.Forms.KeyEventHandler(this.resultslist_KeyDown);
			this.resultslist.MouseDown += new System.Windows.Forms.MouseEventHandler(this.resultslist_MouseDown);
			this.resultslist.MouseUp += new System.Windows.Forms.MouseEventHandler(this.resultslist_MouseUp);
			this.resultslist.MouseDoubleClick += new System.Windows.Forms.MouseEventHandler(this.resultslist_MouseDoubleClick);
			// 
			// resultscount
			// 
			this.resultscount.AutoSize = true;
			this.resultscount.Location = new System.Drawing.Point(8, 6);
			this.resultscount.Name = "resultscount";
			this.resultscount.Size = new System.Drawing.Size(156, 13);
			this.resultscount.TabIndex = 10;
			this.resultscount.Text = "1000 items have been replaced";
			// 
			// checkallbutton
			// 
			this.checkallbutton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
			this.checkallbutton.Location = new System.Drawing.Point(9, 244);
			this.checkallbutton.Name = "checkallbutton";
			this.checkallbutton.Size = new System.Drawing.Size(80, 25);
			this.checkallbutton.TabIndex = 1;
			this.checkallbutton.Text = "Check all";
			this.checkallbutton.UseVisualStyleBackColor = true;
			this.checkallbutton.Click += new System.EventHandler(this.checkallbutton_Click);
			// 
			// checknonebutton
			// 
			this.checknonebutton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
			this.checknonebutton.Location = new System.Drawing.Point(93, 244);
			this.checknonebutton.Name = "checknonebutton";
			this.checknonebutton.Size = new System.Drawing.Size(80, 25);
			this.checknonebutton.TabIndex = 2;
			this.checknonebutton.Text = "Check none";
			this.checknonebutton.UseVisualStyleBackColor = true;
			this.checknonebutton.Click += new System.EventHandler(this.checknonebutton_Click);
			// 
			// gotobutton
			// 
			this.gotobutton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
			this.gotobutton.Location = new System.Drawing.Point(177, 244);
			this.gotobutton.Name = "gotobutton";
			this.gotobutton.Size = new System.Drawing.Size(80, 25);
			this.gotobutton.TabIndex = 3;
			this.gotobutton.Text = "Go to";
			this.gotobutton.UseVisualStyleBackColor = true;
			this.gotobutton.Click += new System.EventHandler(this.gotobutton_Click);
			// 
			// editbutton
			// 
			this.editbutton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
			this.editbutton.Location = new System.Drawing.Point(261, 244);
			this.editbutton.Name = "editbutton";
			this.editbutton.Size = new System.Drawing.Size(80, 25);
			this.editbutton.TabIndex = 4;
			this.editbutton.Text = "Edit...";
			this.editbutton.UseVisualStyleBackColor = true;
			this.editbutton.Click += new System.EventHandler(this.editbutton_Click);
			// 
			// selectbutton
			// 
			this.selectbutton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
			this.selectbutton.Location = new System.Drawing.Point(9, 274);
			this.selectbutton.Name = "selectbutton";
			this.selectbutton.Size = new System.Drawing.Size(110, 25);
			this.selectbutton.TabIndex = 5;
			this.selectbutton.Text = "Select on map";
			this.selectbutton.UseVisualStyleBackColor = true;
			this.selectbutton.Click += new System.EventHandler(this.selectbutton_Click);
			// 
			// deletebutton
			// 
			this.deletebutton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
			this.deletebutton.Location = new System.Drawing.Point(123, 274);
			this.deletebutton.Name = "deletebutton";
			this.deletebutton.Size = new System.Drawing.Size(110, 25);
			this.deletebutton.TabIndex = 6;
			this.deletebutton.Text = "Delete things";
			this.deletebutton.UseVisualStyleBackColor = true;
			this.deletebutton.Click += new System.EventHandler(this.deletebutton_Click);
			// 
			// exportbutton
			// 
			this.exportbutton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
			this.exportbutton.Location = new System.Drawing.Point(237, 274);
			this.exportbutton.Name = "exportbutton";
			this.exportbutton.Size = new System.Drawing.Size(104, 25);
			this.exportbutton.TabIndex = 7;
			this.exportbutton.Text = "Export CSV...";
			this.exportbutton.UseVisualStyleBackColor = true;
			this.exportbutton.Click += new System.EventHandler(this.exportbutton_Click);
			// 
			// backbutton
			// 
			this.backbutton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
			this.backbutton.Location = new System.Drawing.Point(345, 244);
			this.backbutton.Name = "backbutton";
			this.backbutton.Size = new System.Drawing.Size(116, 25);
			this.backbutton.TabIndex = 8;
			this.backbutton.Text = "Back";
			this.backbutton.UseVisualStyleBackColor = true;
			this.backbutton.Click += new System.EventHandler(this.backbutton_Click);
			// 
			// usagesbutton
			// 
			this.usagesbutton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
			this.usagesbutton.Location = new System.Drawing.Point(345, 274);
			this.usagesbutton.Name = "usagesbutton";
			this.usagesbutton.Size = new System.Drawing.Size(116, 25);
			this.usagesbutton.TabIndex = 9;
			this.usagesbutton.Text = "Show usages";
			this.usagesbutton.UseVisualStyleBackColor = true;
			this.usagesbutton.Click += new System.EventHandler(this.usagesbutton_Click);
			//
			// setsubject
			//
			this.setsubject.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
			this.setsubject.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
			this.setsubject.Location = new System.Drawing.Point(9, 306);
			this.setsubject.MaxDropDownItems = 20;
			this.setsubject.Name = "setsubject";
			this.setsubject.Size = new System.Drawing.Size(118, 21);
			this.setsubject.TabIndex = 10;
			this.setsubject.SelectedIndexChanged += new System.EventHandler(this.setsubject_SelectedIndexChanged);
			//
			// setkey
			//
			this.setkey.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
			this.setkey.Location = new System.Drawing.Point(131, 306);
			this.setkey.MaxDropDownItems = 20;
			this.setkey.Name = "setkey";
			this.setkey.Size = new System.Drawing.Size(84, 21);
			this.setkey.TabIndex = 11;
			this.setkey.TextChanged += new System.EventHandler(this.setinput_TextChanged);
			//
			// setvalue
			//
			this.setvalue.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
			this.setvalue.Location = new System.Drawing.Point(219, 306);
			this.setvalue.Name = "setvalue";
			this.setvalue.Size = new System.Drawing.Size(150, 21);
			this.setvalue.TabIndex = 12;
			this.setvalue.TextChanged += new System.EventHandler(this.setinput_TextChanged);
			//
			// setbrowse
			//
			this.setbrowse.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
			this.setbrowse.Image = global::CodeImp.DoomBuilder.BuilderModes.Properties.Resources.treeview;
			this.setbrowse.Location = new System.Drawing.Point(373, 304);
			this.setbrowse.Name = "setbrowse";
			this.setbrowse.Size = new System.Drawing.Size(26, 25);
			this.setbrowse.TabIndex = 13;
			this.setbrowse.UseVisualStyleBackColor = true;
			this.setbrowse.Click += new System.EventHandler(this.setbrowse_Click);
			//
			// setbutton
			//
			this.setbutton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)));
			this.setbutton.Location = new System.Drawing.Point(403, 304);
			this.setbutton.Name = "setbutton";
			this.setbutton.Size = new System.Drawing.Size(58, 25);
			this.setbutton.TabIndex = 14;
			this.setbutton.Text = "Set...";
			this.setbutton.UseVisualStyleBackColor = true;
			this.setbutton.Click += new System.EventHandler(this.setbutton_Click);
			//
			// resultspanel
			// 
			this.resultspanel.Controls.Add(this.resultscount);
			this.resultspanel.Controls.Add(this.resultslist);
			this.resultspanel.Controls.Add(this.checkallbutton);
			this.resultspanel.Controls.Add(this.checknonebutton);
			this.resultspanel.Controls.Add(this.gotobutton);
			this.resultspanel.Controls.Add(this.editbutton);
			this.resultspanel.Controls.Add(this.selectbutton);
			this.resultspanel.Controls.Add(this.deletebutton);
			this.resultspanel.Controls.Add(this.exportbutton);
			this.resultspanel.Controls.Add(this.backbutton);
			this.resultspanel.Controls.Add(this.usagesbutton);
			this.resultspanel.Controls.Add(this.setsubject);
			this.resultspanel.Controls.Add(this.setkey);
			this.resultspanel.Controls.Add(this.setvalue);
			this.resultspanel.Controls.Add(this.setbrowse);
			this.resultspanel.Controls.Add(this.setbutton);
			this.resultspanel.Location = new System.Drawing.Point(0, 166);
			this.resultspanel.Name = "resultspanel";
			this.resultspanel.Size = new System.Drawing.Size(470, 336);
			this.resultspanel.TabIndex = 3;
			this.resultspanel.Visible = false;
			// 
			// tooltip
			// 
			this.tooltip.AutoPopDelay = 10000;
			this.tooltip.InitialDelay = 100;
			this.tooltip.ReshowDelay = 100;
			// 
			// FindReplaceForm
			// 
			this.AcceptButton = this.findbutton;
			this.AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
			this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi;
			this.CancelButton = this.closebutton;
			this.ClientSize = new System.Drawing.Size(470, 502);
			this.Controls.Add(this.tabs);
			this.Controls.Add(this.findbutton);
			this.Controls.Add(this.closebutton);
			this.Controls.Add(this.resultspanel);
			this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
			this.MaximizeBox = false;
			this.MinimizeBox = false;
			this.Name = "FindReplaceForm";
			this.Opacity = 0;
			this.ShowIcon = false;
			this.ShowInTaskbar = false;
			this.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
			this.Text = "Find and Replace";
			this.FormClosing += new System.Windows.Forms.FormClosingEventHandler(this.FindReplaceForm_FormClosing);
			this.HelpRequested += new System.Windows.Forms.HelpEventHandler(this.FindReplaceForm_HelpRequested);
			this.tabfield.ResumeLayout(false);
			this.tabfield.PerformLayout();
			this.tabquery.ResumeLayout(false);
			this.tabs.ResumeLayout(false);
			this.resultspanel.ResumeLayout(false);
			this.resultspanel.PerformLayout();
			this.ResumeLayout(false);

		}

		#endregion

		private System.Windows.Forms.ComboBox searchtypes;
		private CodeImp.DoomBuilder.Controls.AutoSelectTextbox findinput;
		private System.Windows.Forms.Button browsefind;
		private System.Windows.Forms.CheckBox withinselection;
		private System.Windows.Forms.Button browsereplace;
		private CodeImp.DoomBuilder.Controls.AutoSelectTextbox replaceinput;
		private System.Windows.Forms.Button findbutton;
		private System.Windows.Forms.Button closebutton;
		private System.Windows.Forms.ListView resultslist;
		private System.Windows.Forms.ColumnHeader colelement;
		private System.Windows.Forms.ColumnHeader colindex;
		private System.Windows.Forms.ColumnHeader colsummary;
		private System.Windows.Forms.ColumnHeader colnote;
		private System.Windows.Forms.Label resultscount;
		private System.Windows.Forms.Panel resultspanel;
		private System.Windows.Forms.CheckBox doreplace;
		private System.Windows.Forms.Button checkallbutton;
		private System.Windows.Forms.Button checknonebutton;
		private System.Windows.Forms.Button gotobutton;
		private System.Windows.Forms.Button editbutton;
		private System.Windows.Forms.Button selectbutton;
		private System.Windows.Forms.Button deletebutton;
		private System.Windows.Forms.Button exportbutton;
		private System.Windows.Forms.Button usagesbutton;
		private System.Windows.Forms.Button backbutton;
		private System.Windows.Forms.ComboBox setsubject;
		private System.Windows.Forms.ComboBox setkey;
		private System.Windows.Forms.ComboBox setvalue;
		private System.Windows.Forms.Button setbrowse;
		private System.Windows.Forms.Button setbutton;
		private System.Windows.Forms.ToolTip tooltip;
		private System.Windows.Forms.Label labelfind;
		private System.Windows.Forms.TabControl tabs;
		private System.Windows.Forms.TabPage tabfield;
		private System.Windows.Forms.TabPage tabquery;
		private CodeImp.DoomBuilder.BuilderModes.MapQueryRulesEditor queryeditor;
	}
}
