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

		// Last is on top: by layer, then show order
		private readonly List<VisualGadget> gadgets = new List<VisualGadget>();
		// The pointer went onto a LeavesView gadget and the mode got a leave; cleared by its return to the view
		private bool offview;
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

		// The pointer is on a LeavesView gadget (or went from one onto another gadget), so the mode counts it as off the view
		internal bool OffView { get { return offview; } }

		#endregion

		#region ================== Events

		// The pointer went onto a LeavesView gadget: the mode gets a leave
		internal event Action ModeLeft;

		// The pointer came back onto the view from one: the mode gets an enter, then the move
		internal event Action ModeReturned;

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

		// Shows the gadget on top of its layer; one already shown goes to the top of it
		internal void Show(VisualGadget gadget)
		{
			if(gadget == null) throw new ArgumentNullException("gadget");
			gadgets.Remove(gadget);
			int index = gadgets.Count;
			while(index > 0 && gadgets[index - 1].Layer > gadget.Layer) index--;
			gadgets.Insert(index, gadget);
			gadget.Dirty = true;
			if(displaysize.IsEmpty) return;
			if(gadget.Slot == GadgetSlot.Pointer)
			{
				gadget.OnPlace(FreeArea(displaysize));
				return;
			}
			gadget.OnDisplayResize(displaysize);
			Replace();
		}

		// The view minus a full-width band from the top of the highest bottom-edge gadget down
		internal static Rectangle FreeArea(Size view, IEnumerable<VisualGadget> shown)
		{
			int bottom = view.Height;
			foreach(VisualGadget gadget in shown)
			{
				Rectangle b = gadget.Bounds;
				if(gadget.Slot == GadgetSlot.BottomEdge && b.Width > 0 && b.Height > 0) bottom = Math.Min(bottom, b.Top);
			}
			return new Rectangle(0, 0, view.Width, Math.Max(0, bottom));
		}

		internal Rectangle FreeArea(Size view) { return FreeArea(view, gadgets); }

		// Keeps every pointer gadget inside the free area
		private void Replace()
		{
			if(displaysize.IsEmpty) return;
			Rectangle free = FreeArea(displaysize);
			foreach(VisualGadget gadget in gadgets)
				if(gadget.Slot == GadgetSlot.Pointer) gadget.OnPlace(free);
		}

		// An edge gadget laid itself out again
		internal void EdgeChanged() { Replace(); }

		internal bool IsShown(VisualGadget gadget) { return gadget != null && gadgets.Contains(gadget); }

		internal void Hide(VisualGadget gadget)
		{
			if(gadget == null || !gadgets.Remove(gadget)) return;
			Forget(gadget);
			if(gadget.Slot != GadgetSlot.Pointer) Replace();
		}

		internal void HideAll()
		{
			List<VisualGadget> hidden = new List<VisualGadget>(gadgets);
			gadgets.Clear();
			foreach(VisualGadget gadget in hidden) Forget(gadget);
			hovered = null;
			offview = false;
			ModePoint = null;
			// A gadget's press keeps its owner, so its release is still swallowed; the view's presses need no record
			List<MouseButtons> viewpresses = new List<MouseButtons>();
			foreach(KeyValuePair<MouseButtons, VisualGadget> pair in owners) if(pair.Value == null) viewpresses.Add(pair.Key);
			foreach(MouseButtons button in viewpresses) owners.Remove(button);
		}

		// A relock: hides every gadget but the persistent ones and ends the pointer's state on those, since in mouse
		// look no move or release reaches them
		internal void HideTransient()
		{
			bool hoveredgone = hovered != null && !hovered.Persistent;
			if(hovered != null && hovered.Persistent) hovered.OnMouseLeave();
			List<VisualGadget> hidden = gadgets.FindAll(g => !g.Persistent);
			foreach(VisualGadget gadget in hidden)
			{
				gadgets.Remove(gadget);
				Forget(gadget);
			}
			hovered = null;
			offview = false;
			if(hoveredgone) ModePoint = null;
			owners.Clear();
		}

		private void Forget(VisualGadget gadget)
		{
			if(hovered == gadget)
			{
				hovered = null;
				offview = false;
			}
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
			foreach(VisualGadget gadget in gadgets)
				if(gadget.Slot != GadgetSlot.Pointer) gadget.OnDisplayResize(size);
			Replace();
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
				NoteGadgetEntered(over);
				over.OnMouseMove(p);
				return true;
			}
			// A view press dragged across a gadget stays a plain view move
			if(offview && !viewheld)
			{
				offview = false;
				if(ModeReturned != null) ModeReturned();
			}
			ModePoint = p;
			return false;
		}

		private void NoteGadgetEntered(VisualGadget over)
		{
			if(!over.LeavesView || offview) return;
			offview = true;
			ModePoint = null;
			if(ModeLeft != null) ModeLeft();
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
			// The mode gets its own leave from the display
			offview = false;
			if(!pointer.HasValue || At(pointer.Value) == null) ModePoint = null;
		}

		// True when the top gadget at the point takes the wheel (scrolled or not), so the mode's bindings don't get it
		internal bool MouseWheel(Point p, int delta)
		{
			VisualGadget over = At(p);
			if(over == null || !over.TakesWheel) return false;
			over.OnMouseWheel(p, delta);
			return true;
		}

		internal bool MouseDown(MouseButtons button, Point p, MouseButtons held = MouseButtons.None)
		{
			VisualGadget over = At(p);
			VisualGadget holder = over == null ? PressHolder(button, held) : null;
			if(holder != null)
			{
				// A gadget holding another button's press keeps this one too, as a control's mouse capture would
				owners[button] = holder;
				gadgetclicks |= button;
				holder.OnMouseDown(button, p);
				return true;
			}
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
			// A press with no move before it (right after an unlock) still takes the pointer off the view
			NoteGadgetEntered(over);
			over.OnMouseDown(button, p);
			return true;
		}

		private VisualGadget PressHolder(MouseButtons button, MouseButtons held)
		{
			foreach(KeyValuePair<MouseButtons, VisualGadget> pair in owners)
				if(pair.Key != button && (held & pair.Key) != 0 && pair.Value != null && gadgets.Contains(pair.Value)) return pair.Value;
			return null;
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
