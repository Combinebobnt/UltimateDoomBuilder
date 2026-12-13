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

				// Windows lays a wrapped strip out at zero height, overflowing every item: hold it at one row's height
				int height = RowHeight();
				if((height > 0) && (strip.MinimumSize.Height != height)) strip.MinimumSize = new Size(0, height);

				// A raised cap can leave Windows' strip at its old width or its items still overflowed: lay out again
				if(strip.Visible && (strip.Width < room) && Overflows())
				{
					row.PerformLayout();
					strip.PerformLayout();
				}
				int wanted = (strip.Visible && strip.Top > 0) ? strip.Top + Math.Max(strip.Height, height) + strip.Margin.Bottom : baseheight;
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

		private bool Overflows()
		{
			foreach(ToolStripItem item in strip.Items)
				if(item.Placement == ToolStripItemPlacement.Overflow) return true;
			return false;
		}

		// The strip's one-row height from its items, as ToolStrip measures it; PreferredSize would include the minimum set above
		private int RowHeight()
		{
			int height = 0;
			foreach(ToolStripItem item in strip.Items)
				if(item.Available && (item.Overflow != ToolStripItemOverflow.Always))
					height = Math.Max(height, (item.AutoSize ? item.GetPreferredSize(Size.Empty).Height : item.Height) + item.Margin.Vertical);
			return (height > 0) ? height + strip.Padding.Vertical : 0;
		}

		#endregion
	}
}
