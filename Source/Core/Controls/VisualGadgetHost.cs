#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Rendering;

#endregion

namespace CodeImp.DoomBuilder.Controls
{
	// The gadgets on the Visual mode view: routes the display's mouse events to the top gadget under the pointer
	// and draws them. Every routing call returns true when a gadget took the event, false when it goes to the mode.
	internal sealed class VisualGadgetHost
	{
		#region ================== Variables

		// Last is on top
		private readonly List<VisualGadget> gadgets = new List<VisualGadget>();
		// Who got each held button's press: a gadget, or null for the view
		private readonly Dictionary<MouseButtons, VisualGadget> owners = new Dictionary<MouseButtons, VisualGadget>();
		// Buttons whose last press went to a gadget, so their click events are swallowed
		private MouseButtons gadgetclicks;
		private readonly Action<VisualGadget> releasetexture;
		private VisualGadget hovered;
		private Size displaysize;

		#endregion

		#region ================== Properties

		internal bool Any { get { return gadgets.Count > 0; } }

		// Routing is needed while a gadget is up or the release of a gadget's press is still to come
		internal bool Active
		{
			get
			{
				if(gadgets.Count > 0) return true;
				foreach(VisualGadget owner in owners.Values) if(owner != null) return true;
				return false;
			}
		}

		// The last point passed to the mode; kept while the pointer is on a gadget, so a popup's leave and return can put the mode back there
		internal Point? ModePoint { get; private set; }

		internal VisualGadget Hovered { get { return hovered; } }

		#endregion

		#region ================== Constructor

		// releasetexture: frees a hidden gadget's texture (tests pass a fake: a real one needs the GL context)
		internal VisualGadgetHost(Action<VisualGadget> releasetexture = null)
		{
			this.releasetexture = releasetexture ?? DisposeTexture;
		}

		private static void DisposeTexture(VisualGadget gadget)
		{
			if(gadget.Texture != null) gadget.Texture.Dispose();
			gadget.Texture = null;
		}

		#endregion

		#region ================== Gadgets

		// Shows the gadget on top; one already shown goes to the top
		internal void Show(VisualGadget gadget)
		{
			if(gadget == null) throw new ArgumentNullException("gadget");
			gadgets.Remove(gadget);
			gadgets.Add(gadget);
			gadget.Dirty = true;
			if(!displaysize.IsEmpty) gadget.OnDisplayResize(displaysize);
		}

		internal void Hide(VisualGadget gadget)
		{
			if(gadget == null || !gadgets.Remove(gadget)) return;
			Forget(gadget);
		}

		internal void HideAll()
		{
			List<VisualGadget> hidden = new List<VisualGadget>(gadgets);
			gadgets.Clear();
			foreach(VisualGadget gadget in hidden) Forget(gadget);
			hovered = null;
			ModePoint = null;
			// A gadget's press keeps its owner, so its release is still swallowed; the view's presses need no record
			List<MouseButtons> viewpresses = new List<MouseButtons>();
			foreach(KeyValuePair<MouseButtons, VisualGadget> pair in owners) if(pair.Value == null) viewpresses.Add(pair.Key);
			foreach(MouseButtons button in viewpresses) owners.Remove(button);
		}

		private void Forget(VisualGadget gadget)
		{
			if(hovered == gadget) hovered = null;
			releasetexture(gadget);
			gadget.Dirty = true;
			gadget.OnHidden();
		}

		internal T Find<T>() where T : VisualGadget
		{
			for(int i = gadgets.Count - 1; i >= 0; i--)
				if(gadgets[i] is T found) return found;
			return null;
		}

		// The top gadget at the point, or null
		internal VisualGadget At(Point p)
		{
			for(int i = gadgets.Count - 1; i >= 0; i--)
				if(gadgets[i].HitTest(p)) return gadgets[i];
			return null;
		}

		internal void OnDisplayResize(Size size)
		{
			// A minimised window's empty view would push every gadget to the corner
			if(size.Width <= 0 || size.Height <= 0) return;
			displaysize = size;
			foreach(VisualGadget gadget in gadgets) gadget.OnDisplayResize(size);
		}

		internal void OnSettingsChanged()
		{
			foreach(VisualGadget gadget in gadgets) gadget.OnSettingsChanged();
		}

		#endregion

		#region ================== Mouse routing

		// held: the buttons down during the move
		internal bool MouseMove(Point p, MouseButtons held)
		{
			// A held press keeps the moves with whoever got it, so a drag doesn't stall crossing a gadget
			bool viewheld = false;
			foreach(KeyValuePair<MouseButtons, VisualGadget> pair in owners)
			{
				if((held & pair.Key) == 0) continue;
				if(pair.Value == null) { viewheld = true; continue; }
				if(gadgets.Contains(pair.Value))
				{
					pair.Value.OnMouseMove(p);
					return true;
				}
			}

			VisualGadget over = viewheld ? null : At(p);
			if(over != hovered)
			{
				if(hovered != null) hovered.OnMouseLeave();
				hovered = over;
			}
			if(over != null)
			{
				over.OnMouseMove(p);
				return true;
			}
			ModePoint = p;
			return false;
		}

		// A move the mode got while no gadget routes the mouse
		internal void NoteModePoint(Point p) { ModePoint = p; }

		// The mode aims at the crosshair again (an unlock)
		internal void ForgetModePoint() { ModePoint = null; }

		// pointer: where the pointer is, null once it is off the view. A popup over a gadget covers the view without the
		// pointer leaving it, and the mode's point is kept for the return
		internal void MouseLeave(Point? pointer)
		{
			if(hovered != null) hovered.OnMouseLeave();
			hovered = null;
			if(!pointer.HasValue || At(pointer.Value) == null) ModePoint = null;
		}

		internal bool MouseDown(MouseButtons button, Point p)
		{
			VisualGadget over = At(p);
			owners[button] = over;
			if(over == null)
			{
				gadgetclicks &= ~button;
				return false;
			}
			gadgetclicks |= button;
			if(over != hovered)
			{
				if(hovered != null) hovered.OnMouseLeave();
				hovered = over;
			}
			over.OnMouseDown(button, p);
			return true;
		}

		// Goes to whoever got the press; a release with no recorded press goes to the view
		internal bool MouseUp(MouseButtons button, Point p)
		{
			if(!owners.TryGetValue(button, out VisualGadget owner)) return false;
			owners.Remove(button);
			if(owner == null) return false;
			if(gadgets.Contains(owner)) owner.OnMouseUp(button, p);
			return true;
		}

		// MouseClick and MouseDoubleClick of a button whose last press went to a gadget
		internal bool SwallowClick(MouseButtons button)
		{
			return (gadgetclicks & button) != 0;
		}

		#endregion

		#region ================== Rendering

		// Repaints and uploads changed gadgets, then hands each texture and its bounds to draw, bottom first
		internal void Render(RenderDevice device, Action<Texture, Rectangle> draw)
		{
			foreach(VisualGadget gadget in new List<VisualGadget>(gadgets))
			{
				gadget.OnFrame();
				Rectangle bounds = gadget.Bounds;
				if(bounds.Width <= 0 || bounds.Height <= 0) continue;
				if(gadget.Dirty || gadget.Texture == null || gadget.Texture.Disposed)
				{
					using(Bitmap bmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb))
					{
						using(Graphics g = Graphics.FromImage(bmp))
						{
							g.Clear(Color.Transparent);
							// ClearType fringes show on a transparent bitmap
							g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
							gadget.Paint(g);
						}
						if(gadget.Texture != null) gadget.Texture.Dispose();
						gadget.Texture = new Texture(device, bmp);
					}
					gadget.Dirty = false;
				}
				draw(gadget.Texture, bounds);
			}
		}

		#endregion
	}
}
