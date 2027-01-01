
namespace CodeImp.DoomBuilder.Controls
{
	partial class CommandPaletteControl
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
			if(disposing)
			{
				ReleaseOnDispose();
				if(components != null) components.Dispose();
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
			this.commandsearch = new System.Windows.Forms.TextBox();
			this.message = new System.Windows.Forms.Label();
			this.commandlist = new System.Windows.Forms.ListBox();
			this.SuspendLayout();
			//
			// commandsearch
			//
			this.commandsearch.Location = new System.Drawing.Point(3, 3);
			this.commandsearch.Name = "commandsearch";
			this.commandsearch.Size = new System.Drawing.Size(594, 20);
			this.commandsearch.TabIndex = 0;
			this.commandsearch.AccessibleName = "Find a command";
			this.commandsearch.TextChanged += new System.EventHandler(this.commandsearch_TextChanged);
			this.commandsearch.KeyDown += new System.Windows.Forms.KeyEventHandler(this.commandsearch_KeyDown);
			//
			// commandlist
			//
			this.commandlist.DrawMode = System.Windows.Forms.DrawMode.OwnerDrawFixed;
			this.commandlist.IntegralHeight = false;
			this.commandlist.Location = new System.Drawing.Point(3, 27);
			this.commandlist.Name = "commandlist";
			this.commandlist.Size = new System.Drawing.Size(594, 160);
			this.commandlist.TabIndex = 1;
			this.commandlist.TabStop = false;
			this.commandlist.AccessibleName = "Commands";
			this.commandlist.DrawItem += new System.Windows.Forms.DrawItemEventHandler(this.commandlist_DrawItem);
			this.commandlist.MouseClick += new System.Windows.Forms.MouseEventHandler(this.commandlist_MouseClick);
			//
			// message
			//
			this.message.AutoEllipsis = true;
			this.message.Location = new System.Drawing.Point(6, 190);
			this.message.Name = "message";
			this.message.Size = new System.Drawing.Size(588, 16);
			this.message.TabIndex = 2;
			this.message.Visible = false;
			//
			// CommandPaletteControl
			//
			this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
			this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
			this.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
			this.Controls.Add(this.message);
			this.Controls.Add(this.commandlist);
			this.Controls.Add(this.commandsearch);
			this.DoubleBuffered = true;
			this.Name = "CommandPaletteControl";
			this.Size = new System.Drawing.Size(600, 210);
			this.ResumeLayout(false);
			this.PerformLayout();

		}

		#endregion

		private System.Windows.Forms.ListBox commandlist;
		private System.Windows.Forms.TextBox commandsearch;
		private System.Windows.Forms.Label message;
	}
}
