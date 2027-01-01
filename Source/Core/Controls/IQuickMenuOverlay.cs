using System;
using System.Drawing;
using System.Windows.Forms;

namespace CodeImp.DoomBuilder.Controls
{
	// A quick menu section's control that can draw itself over the Visual mode view, where no WinForms control can be
	// translucent. A strip with an applicable section lacking it stays docked below the view.
	// Points are in the section's coordinates, origin at its top left.
	public interface IQuickMenuOverlay
	{
		// Paints into g inside bounds: fills at alpha (0..255) written over what is there (PopupBackdrop.FillReplacing),
		// content (images, text) solid
		void PaintOverlay(Graphics g, Rectangle bounds, int alpha);

		void OverlayMouseMove(Point p);
		void OverlayMouseLeave();
		void OverlayMouseDown(MouseButtons button, Point p);
		void OverlayMouseUp(MouseButtons button, Point p);
		void OverlayMouseWheel(int delta);

		// Null when the content fits; else the visible part's top (Y) and height as fractions (0..1) of the content
		RectangleF? OverlayScroll { get; }

		// Status bar text for the pointer at p, null for none
		string OverlayHint(Point p);

		// Needs a repaint
		event EventHandler OverlayChanged;
	}
}
