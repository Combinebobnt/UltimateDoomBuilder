#region ================== Namespaces

using System.Drawing;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Flat colors for menus, toolbars and status bars under any applied palette (named for the first, Dark)
	internal sealed class DarkColorTable : ProfessionalColorTable
	{
		internal readonly Color Bar;
		internal readonly Color DropDown;
		internal readonly Color Border;
		internal readonly Color Selected;
		internal readonly Color Pressed;
		internal readonly Color Checked;
		internal readonly Color CheckedBorder;

		public DarkColorTable(UIPalette palette)
		{
			UseSystemColors = false;
			Bar = palette.Colors[KnownColor.Control];
			DropDown = palette.DropDown;
			Border = palette.Border;
			Selected = palette.Selected;
			Pressed = palette.Colors[KnownColor.Highlight];
			Checked = palette.Checked;
			CheckedBorder = palette.CheckedBorder;
		}

		public override Color ButtonCheckedGradientBegin { get { return Checked; } }
		public override Color ButtonCheckedGradientMiddle { get { return Checked; } }
		public override Color ButtonCheckedGradientEnd { get { return Checked; } }
		public override Color ButtonCheckedHighlight { get { return Checked; } }
		public override Color ButtonCheckedHighlightBorder { get { return CheckedBorder; } }
		public override Color ButtonPressedBorder { get { return CheckedBorder; } }
		public override Color ButtonPressedGradientBegin { get { return Pressed; } }
		public override Color ButtonPressedGradientMiddle { get { return Pressed; } }
		public override Color ButtonPressedGradientEnd { get { return Pressed; } }
		public override Color ButtonPressedHighlight { get { return Pressed; } }
		public override Color ButtonPressedHighlightBorder { get { return CheckedBorder; } }
		public override Color ButtonSelectedBorder { get { return Border; } }
		public override Color ButtonSelectedGradientBegin { get { return Selected; } }
		public override Color ButtonSelectedGradientMiddle { get { return Selected; } }
		public override Color ButtonSelectedGradientEnd { get { return Selected; } }
		public override Color ButtonSelectedHighlight { get { return Selected; } }
		public override Color ButtonSelectedHighlightBorder { get { return Border; } }
		public override Color CheckBackground { get { return Checked; } }
		public override Color CheckPressedBackground { get { return Pressed; } }
		public override Color CheckSelectedBackground { get { return Pressed; } }
		public override Color GripDark { get { return DropDown; } }
		public override Color GripLight { get { return Border; } }
		public override Color ImageMarginGradientBegin { get { return DropDown; } }
		public override Color ImageMarginGradientMiddle { get { return DropDown; } }
		public override Color ImageMarginGradientEnd { get { return DropDown; } }
		public override Color ImageMarginRevealedGradientBegin { get { return DropDown; } }
		public override Color ImageMarginRevealedGradientMiddle { get { return DropDown; } }
		public override Color ImageMarginRevealedGradientEnd { get { return DropDown; } }
		public override Color MenuBorder { get { return Border; } }
		public override Color MenuItemBorder { get { return Selected; } }
		public override Color MenuItemPressedGradientBegin { get { return DropDown; } }
		public override Color MenuItemPressedGradientMiddle { get { return DropDown; } }
		public override Color MenuItemPressedGradientEnd { get { return DropDown; } }
		public override Color MenuItemSelected { get { return Selected; } }
		public override Color MenuItemSelectedGradientBegin { get { return Selected; } }
		public override Color MenuItemSelectedGradientEnd { get { return Selected; } }
		public override Color MenuStripGradientBegin { get { return Bar; } }
		public override Color MenuStripGradientEnd { get { return Bar; } }
		public override Color OverflowButtonGradientBegin { get { return Bar; } }
		public override Color OverflowButtonGradientMiddle { get { return Bar; } }
		public override Color OverflowButtonGradientEnd { get { return Bar; } }
		public override Color RaftingContainerGradientBegin { get { return Bar; } }
		public override Color RaftingContainerGradientEnd { get { return Bar; } }
		public override Color SeparatorDark { get { return Border; } }
		public override Color SeparatorLight { get { return Border; } }
		public override Color StatusStripGradientBegin { get { return Bar; } }
		public override Color StatusStripGradientEnd { get { return Bar; } }
		public override Color ToolStripBorder { get { return Bar; } }
		public override Color ToolStripContentPanelGradientBegin { get { return Bar; } }
		public override Color ToolStripContentPanelGradientEnd { get { return Bar; } }
		public override Color ToolStripDropDownBackground { get { return DropDown; } }
		public override Color ToolStripGradientBegin { get { return Bar; } }
		public override Color ToolStripGradientMiddle { get { return Bar; } }
		public override Color ToolStripGradientEnd { get { return Bar; } }
		public override Color ToolStripPanelGradientBegin { get { return Bar; } }
		public override Color ToolStripPanelGradientEnd { get { return Bar; } }
	}
}
