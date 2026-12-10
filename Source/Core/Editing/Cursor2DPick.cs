#region ================== Namespaces

using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Editing
{
	internal enum Cursor2DPickInput
	{
		PassThrough,
		Place,
		Cancel
	}

	// One-shot "place the 2D cursor with the next left click" state. The buttons that placed or
	// cancelled are swallowed until both their MouseUp and MouseClick arrive, in either order.
	internal sealed class Cursor2DPick
	{
		#region ================== Variables

		private bool armed;
		private object armedmode;
		private MouseButtons held;
		private MouseButtons released;
		private MouseButtons clicked;
		private MouseButtons swallowed;
		private MouseButtons doublepending;

		#endregion

		#region ================== Properties

		public bool IsArmed { get { return armed; } }

		// Buttons pressed by a swallowed MouseDown and not yet released
		public MouseButtons Held { get { return held; } }

		#endregion

		#region ================== Methods

		public void Arm(object mode)
		{
			armed = true;
			armedmode = mode;
		}

		public void Cancel()
		{
			armed = false;
			armedmode = null;
		}

		public Cursor2DPickInput MouseDown(MouseButtons button, object currentmode)
		{
			// The press right after a swallowed one may complete a double click the mode never saw the start of
			if((swallowed & button) != 0) doublepending |= button;
			else doublepending &= ~button;
			swallowed &= ~button;
			held &= ~button;
			released &= ~button;
			clicked &= ~button;
			if(!armed) return Cursor2DPickInput.PassThrough;

			Cursor2DPickInput result;
			if(!ReferenceEquals(currentmode, armedmode)) result = Cursor2DPickInput.Cancel;
			else if(button == MouseButtons.Left) result = Cursor2DPickInput.Place;
			else if(button == MouseButtons.Right) result = Cursor2DPickInput.Cancel;
			else return Cursor2DPickInput.PassThrough;

			Cancel();
			held |= button;
			swallowed |= button;
			doublepending &= ~button;
			return result;
		}

		public bool MouseDoubleClick(MouseButtons button)
		{
			if(button == MouseButtons.None) return false;
			if((held & button) != 0) return true;
			if((doublepending & button) == 0) return false;
			doublepending &= ~button;
			return true;
		}

		public bool MouseUp(MouseButtons button)
		{
			if((held & button) == 0 || button == MouseButtons.None) return false;
			held &= ~button;
			if((clicked & button) != 0) clicked &= ~button;
			else released |= button;
			return true;
		}

		public bool MouseClick(MouseButtons button)
		{
			if(button == MouseButtons.None) return false;
			if((held & button) != 0)
			{
				clicked |= button;
				return true;
			}
			if((released & button) == 0) return false;
			released &= ~button;
			return true;
		}

		public bool KeyDown(Keys keydata)
		{
			if(!armed || (keydata & Keys.KeyCode) != Keys.Escape) return false;
			Cancel();
			return true;
		}

		#endregion
	}
}
