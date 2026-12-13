#region ================== Namespaces

using System;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.Controls
{
	// A " Comment " group placed right of an info panel's visible groups, hidden when there is no comment
	internal sealed class InfoPanelComment
	{
		public const int MAX_LENGTH = 40;

		private readonly UserControl owner;
		private readonly GroupBox group;
		private readonly Label label;

		public InfoPanelComment(UserControl owner)
		{
			this.owner = owner;
			group = new GroupBox();
			group.Text = " Comment ";
			group.Visible = false;
			group.TabStop = false;
			group.Width = (int)Math.Round(260 * MainForm.DPIScaler.Width);
			label = new Label();
			label.Dock = DockStyle.Fill;
			label.AutoEllipsis = true;
			label.Padding = new Padding(4, 2, 4, 2);
			group.Controls.Add(label);
			owner.Controls.Add(group);
		}

		public string Text { get { return group.Visible ? label.Text : string.Empty; } }

		// Call after the owner is shown, so the other groups' Visible is meaningful
		public void Show(MapElement element)
		{
			string comment = (element != null && element.Fields != null) ? element.Fields.GetValue("comment", string.Empty) : string.Empty;
			int type;
			string line = CommentType.FirstLine(CommentType.Split(comment, out type), MAX_LENGTH);
			if(line.Length == 0)
			{
				group.Visible = false;
				return;
			}

			int right = 0;
			foreach(Control c in owner.Controls)
				if(c != group && c.Visible) right = Math.Max(right, c.Right + c.Margin.Right);

			label.Text = line;
			group.SetBounds(right + group.Margin.Left, 0, group.Width, owner.Height);
			group.Visible = true;
		}
	}
}
