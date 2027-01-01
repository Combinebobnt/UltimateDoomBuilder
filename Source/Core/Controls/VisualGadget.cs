#region ================== Namespaces

using System;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Rendering;

#endregion

namespace CodeImp.DoomBuilder.Controls
{
	// Where the host places a gadget: centred on a point and kept inside the view's free area, laid out against an edge,
	// where the free area ends, or placed by itself inside the view without shrinking the free area
	internal enum GadgetSlot { Pointer, BottomEdge, Anchored }

	// Something drawn on the Visual mode view, which takes the mouse events over it while the cursor is unlocked.
	// Painted with GDI+ into a bitmap of its bounds; points are display client coordinates.
	internal abstract class VisualGadget
	{
		#region ================== Properties

		internal Rectangle Bounds { get; set; }

		// Repaint and upload before the next frame
		internal bool Dirty { get; set; } = true;

		// Owned by the host: made from the last paint, disposed when hidden
		internal Texture Texture { get; set; }

		// Higher layers draw and take the mouse above lower ones, whatever the show order
		internal virtual int Layer { get { return 0; } }

		// Stays up when the cursor is relocked
		internal virtual bool Persistent { get { return false; } }

		// The pointer on it counts as off the view: the mode gets a leave on entering and an enter on return
		internal virtual bool LeavesView { get { return false; } }

		// Takes the wheel over it instead of the mode's wheel bindings
		internal virtual bool TakesWheel { get { return false; } }

		internal virtual GadgetSlot Slot { get { return GadgetSlot.Pointer; } }

		#endregion

		#region ================== Methods

		internal virtual bool HitTest(Point p) { return Bounds.Contains(p); }

		// Origin at the top left of Bounds
		internal abstract void Paint(Graphics g);

		// Called before each frame is drawn
		internal virtual void OnFrame() { }

		internal virtual void OnMouseMove(Point p) { }
		internal virtual void OnMouseLeave() { }
		internal virtual void OnMouseDown(MouseButtons button, Point p) { }
		internal virtual void OnMouseUp(MouseButtons button, Point p) { }
		internal virtual void OnMouseWheel(Point p, int delta) { }

		// Preferences were applied
		internal virtual void OnSettingsChanged() { }

		internal virtual void OnHidden() { }

		// Edge gadgets: the view was resized
		internal virtual void OnDisplayResize(Size size) { Bounds = ClampInside(Bounds, size); }

		// Pointer gadgets: kept inside the free area (the view minus the edge gadgets)
		internal virtual void OnPlace(Rectangle free) { Bounds = ClampInside(Bounds, free); }

		// Moves the rectangle inside the view; a view smaller than it keeps its top left at the origin
		internal static Rectangle ClampInside(Rectangle r, Size view) { return ClampInside(r, new Rectangle(Point.Empty, view)); }

		// An area smaller than the rectangle keeps its top left at the area's
		internal static Rectangle ClampInside(Rectangle r, Rectangle area)
		{
			int x = Math.Max(area.Left, Math.Min(r.X, area.Right - r.Width));
			int y = Math.Max(area.Top, Math.Min(r.Y, area.Bottom - r.Height));
			return new Rectangle(x, y, r.Width, r.Height);
		}

		#endregion
	}
}
