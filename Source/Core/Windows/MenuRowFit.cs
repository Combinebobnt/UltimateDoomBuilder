#region ================== Namespaces

using System;
using System.Drawing;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Grows the menu row when the mode controls strip wraps under the menu, and caps the strip to the row so a
	// strip wider than the window overflows instead of being clipped
	internal sealed class MenuRowFit
	{
		#region ================== Variables

		private readonly FlowLayoutPanel row;
		private readonly ToolStrip strip;
		private readonly int baseheight;
		private bool busy;

		#endregion

		#region ================== Properties

		public int BaseHeight { get { return baseheight; } }

		#endregion

		#region ================== Constructor

		public MenuRowFit(FlowLayoutPanel row, ToolStrip strip)
		{
			this.row = row;
			this.strip = strip;
			baseheight = row.Height;

			// These fire after the flow layout has placed the strip, whatever order a platform raises Layout in
			row.SizeChanged += delegate { Fit(); };
			strip.LocationChanged += delegate { Fit(); };
			strip.SizeChanged += delegate { Fit(); };
			strip.VisibleChanged += delegate { Fit(); };
		}

		#endregion

		#region ================== Methods

		public void Fit()
		{
			// Setting the height raises another layout
			if(busy) return;
			busy = true;
			try
			{
				// A zero width would mean no limit, so a collapsed row keeps the last cap
				int room = row.ClientSize.Width - strip.Margin.Horizontal;
				Size max = new Size(room, 0);
				if((room > 0) && (strip.MaximumSize != max)) strip.MaximumSize = max;

				// Windows' flow layout squeezes a wrapped strip to the room left in the row, so grow from its preferred height
				int height = Math.Max(strip.Height, strip.PreferredSize.Height);
				int wanted = (strip.Visible && strip.Top > 0) ? strip.Top + height + strip.Margin.Bottom : baseheight;
				if(row.Height != wanted) row.Height = wanted;
#if MONO_WINFORMS
				ToolbarDock.RepairOverflowBounds(strip);
#endif
			}
			finally
			{
				busy = false;
			}
		}

		#endregion
	}
}
