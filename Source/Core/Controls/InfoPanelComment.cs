#region ================== Namespaces

using System;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.Controls
{
	// A " Comment " group after an info panel's other groups, hidden when there is no comment
	internal sealed class InfoPanelComment
	{
		private readonly UserControl owner;
		private readonly Control container;
		private readonly GroupBox group;
		private readonly Label label;

		// A FlowLayoutPanel container places the group itself; otherwise it goes right of the visible groups
		public InfoPanelComment(UserControl owner, Control container)
		{
			this.owner = owner;
			this.container = container;
			group = new GroupBox();
			group.Text = " Comment ";
			group.Visible = false;
			group.TabStop = false;
			group.Width = (int)Math.Round(260 * MainForm.DPIScaler.Width);
			group.Height = owner.Height;
			label = new Label();
			label.Dock = DockStyle.Fill;
			label.AutoEllipsis = true;
			label.Padding = new Padding(4, 2, 4, 2);
			group.Controls.Add(label);
			if(container is FlowLayoutPanel && container.Controls.Count > 0) group.Margin = container.Controls[0].Margin;
			container.Controls.Add(group);
		}

		// Call after the owner is shown, so the other groups' Visible is meaningful
		public void Show(MapElement element)
		{
			string comment = (element != null && element.Fields != null) ? element.Fields.GetValue("comment", string.Empty) : string.Empty;
			string line = CommentType.LabelText(comment);
			if(line.Length == 0)
			{
				group.Visible = false;
				return;
			}

			label.Text = line;
			if(container is FlowLayoutPanel)
			{
				group.Height = container.ClientSize.Height - group.Margin.Vertical;
			}
			else
			{
				int right = 0;
				foreach(Control c in container.Controls)
					if(c != group && c.Visible) right = Math.Max(right, c.Right + c.Margin.Right);
				group.SetBounds(right + group.Margin.Left, 0, group.Width, container.ClientSize.Height);
				if(group.Right > owner.Width) owner.Width = group.Right;
			}
			group.Visible = true;
		}
	}
}
