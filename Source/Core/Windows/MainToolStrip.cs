#region ================== Namespaces

using System;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// The main window's toolbars. Mono queues a mouse move at the enter point after an enter; handled after the leave
	// (a dialog closing over a button), it would select the button and start its tooltip away from it, so it is dropped.
	internal sealed class MainToolStrip : ToolStrip
	{
#if MONO_WINFORMS
		#region ================== Variables

		private bool pointerleft; // A leave arrived with no enter since
		private readonly DropDownRelease ddrelease;

		#endregion

		#region ================== Constructor

		public MainToolStrip()
		{
			ddrelease = new DropDownRelease(this, ProcessDialogKey);
		}

		#endregion

		#region ================== Events

		protected override void OnItemAdded(ToolStripItemEventArgs e)
		{
			base.OnItemAdded(e);
			ddrelease.ItemAdded(e.Item);
		}

		protected override void OnItemRemoved(ToolStripItemEventArgs e)
		{
			base.OnItemRemoved(e);
			ddrelease.ItemRemoved(e.Item);
		}

		protected override void OnMouseEnter(EventArgs e)
		{
			pointerleft = false;
			base.OnMouseEnter(e);
		}

		protected override void OnMouseLeave(EventArgs e)
		{
			pointerleft = true;
			base.OnMouseLeave(e);
		}

		protected override void OnMouseMove(MouseEventArgs e)
		{
			// A drag holds the capture and gets no leave, so its moves outside the strip still pass
			if(pointerleft && !Capture && !ClientRectangle.Contains(PointToClient(MousePosition))) return;
			pointerleft = false;
			base.OnMouseMove(e);
		}

		#endregion
#endif
	}

	// The main window's status bar
	internal sealed class MainStatusStrip : StatusStrip
	{
#if MONO_WINFORMS
		private readonly DropDownRelease ddrelease;

		public MainStatusStrip()
		{
			ddrelease = new DropDownRelease(this, ProcessDialogKey);
		}

		protected override void OnItemAdded(ToolStripItemEventArgs e)
		{
			base.OnItemAdded(e);
			ddrelease.ItemAdded(e.Item);
		}

		protected override void OnItemRemoved(ToolStripItemEventArgs e)
		{
			base.OnItemRemoved(e);
			ddrelease.ItemRemoved(e.Item);
		}
#endif
	}

#if MONO_WINFORMS
	// Mono gives a strip the keyboard capture when Esc closes one of its drop-downs. The strip then takes every key until
	// a click, so its keyboard mode is ended right after, through the strip's own Esc handling. An overflowed item's
	// drop-down hands the capture to the overflow drop-down instead, and Esc there hands it on to the strip.
	// An item pick, outside click or focus change dismisses only the strip's Items, which leave out the overflow button,
	// so the overflow is closed here too.
	internal sealed class DropDownRelease
	{
		private readonly ToolStrip strip;
		private readonly Func<Keys, bool> processdialogkey; // The strip's protected ProcessDialogKey
		private bool pending; // A keyboard release is posted
		private bool overflowclosepending; // An overflow close is posted
		private ToolStripDropDown overflow; // The overflow button's drop-down, once opened

		public DropDownRelease(ToolStrip strip, Func<Keys, bool> processdialogkey)
		{
			this.strip = strip;
			this.processdialogkey = processdialogkey;

			// Mono creates the overflow drop-down on first use and raises this just after
			strip.OverflowButton.DropDownOpening += OverflowButton_DropDownOpening;
		}

		private void OverflowButton_DropDownOpening(object sender, EventArgs e)
		{
			if(overflow != null) overflow.Closed -= DropDown_Closed;
			overflow = strip.OverflowButton.DropDown;
			overflow.Closed += DropDown_Closed;
		}

		public void ItemAdded(ToolStripItem item)
		{
			ToolStripDropDownItem ddi = item as ToolStripDropDownItem;
			if(ddi == null) return;
			ddi.DropDown.Closed -= DropDown_Closed;
			ddi.DropDown.Closed += DropDown_Closed;
		}

		public void ItemRemoved(ToolStripItem item)
		{
			ToolStripDropDownItem ddi = item as ToolStripDropDownItem;
			if(ddi != null) ddi.DropDown.Closed -= DropDown_Closed;
		}

		private void DropDown_Closed(object sender, ToolStripDropDownClosedEventArgs e)
		{
			if(!strip.IsHandleCreated || strip.IsDisposed) return;

			bool clicked = e.CloseReason == ToolStripDropDownCloseReason.AppClicked;
			if(clicked || e.CloseReason == ToolStripDropDownCloseReason.ItemClicked || e.CloseReason == ToolStripDropDownCloseReason.AppFocusChange)
			{
				// A click inside the overflow only closes the drop-down opened from it
				if(clicked && overflow != null && overflow.Visible && overflow.Bounds.Contains(Control.MousePosition)) return;

				// Posted, so the picked item's Click handlers run before its chain closes
				if(sender != overflow && overflow != null && overflow.Visible && !overflowclosepending)
				{
					overflowclosepending = true;
					strip.BeginInvoke(new MethodInvoker(CloseOverflow));
				}
				return;
			}

			if(e.CloseReason != ToolStripDropDownCloseReason.Keyboard || pending) return;

			// Posted, so it runs after Mono's Esc handling has made the strip the capture
			pending = true;
			strip.BeginInvoke(new MethodInvoker(Release));
		}

		private void CloseOverflow()
		{
			overflowclosepending = false;
			if(strip.IsDisposed || overflow == null || !overflow.Visible) return;
			overflow.Close(ToolStripDropDownCloseReason.ItemClicked);
		}

		private void Release()
		{
			pending = false;
			if(strip.IsDisposed) return;

			// A keyboard move into the next drop-down keeps the strip's keyboard mode, and an open overflow drop-down keeps its own
			foreach(ToolStripItem item in strip.Items)
			{
				ToolStripDropDownItem ddi = item as ToolStripDropDownItem;
				if(ddi != null && ddi.DropDown.Visible) return;
			}
			if(overflow != null && overflow.Visible) return;

			// Esc on a strip in keyboard mode ends it and releases the capture; otherwise a no-op
			processdialogkey(Keys.Escape);
		}
	}
#endif
}
