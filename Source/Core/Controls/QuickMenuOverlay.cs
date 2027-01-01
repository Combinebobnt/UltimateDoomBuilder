#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.Controls
{
	// Where the strip drawn over the view goes (Preferences > Radial Menu, "Strip position"); stored as its number
	internal enum QuickMenuPosition { BottomEdge = 0, UnderRing = 1, Custom = 2 }

	// What the overlay reads to place itself: the position, the dragged place as fractions of the view (box centre X,
	// box top Y), and the shown pinned ring's centre, if any
	internal struct QuickMenuPlace
	{
		internal QuickMenuPosition Position;
		internal PointF Custom;
		internal Point? RingCentre;

		internal QuickMenuPlace(QuickMenuPosition position, PointF custom, Point? ringcentre)
		{
			Position = position;
			Custom = custom;
			RingCentre = ringcentre;
		}
	}

	// The quick menu strip drawn over the Visual mode view instead of docked below it, so the view keeps its size and
	// the strip's fills fade with Gadget opacity. It sits on the bottom edge, under the radial ring or where it was
	// dragged by its grip. The section controls stay in the hidden QuickMenuHost; this lays them out and has them paint
	// themselves (IQuickMenuOverlay). Unlock Cursor can also show it unpinned, always over the view, until the relock.
	internal sealed class QuickMenuOverlay : VisualGadget
	{
		#region ================== Constants

		private const int PAD = QuickMenuHost.PAD;
		private const int SCROLL_WIDTH = 4;
		private const int GRIP_WIDTH = 10;
		private const int RING_GAP = 8;
		internal const string GRIP_HINT = "Drag to move the quick menu strip";
		// Custom's place before any drag: centred, three quarters down
		internal static readonly PointF DEFAULT_CUSTOM = new PointF(0.5f, 0.75f);

		#endregion

		#region ================== Variables

		private readonly QuickMenuHost host;
		private readonly Func<EditMode> mode;
		private readonly Func<int> alpha;
		private readonly Action<string> showhint;
		private readonly Action<string> clearhint;
		private readonly System.Action relaidout;
		private readonly Func<QuickMenuPlace> place;
		private readonly Action<PointF> moved;

		private List<Control> sections = new List<Control>();
		// Where the strip goes on the bottom edge, the place the other positions start from
		private Rectangle edgebox;
		// The grip's width (0 without a place reader) and the grip drag in progress
		private int grip;
		private bool dragging;
		private Point dragoffset;
		private Point dragstart;
		// Section rectangles, relative to Bounds
		private Rectangle[] rects = new Rectangle[0];
		private Size viewsize;
		private bool inlayout;

		private int hoveredsection = -1;
		private int pressedsection = -1;
		private MouseButtons pressedbuttons;
		// The hint last sent to the status bar, and the one for where the pointer is now
		private string shownhint;
		private string currenthint;

		#endregion

		#region ================== Properties

		// True while the strip is pinned; false while it is up only because the cursor is unlocked, so a relock hides it
		internal bool Pinned { get; set; } = true;

		internal override bool Persistent { get { return Pinned; } }
		internal override bool LeavesView { get { return true; } }
		internal override bool TakesWheel { get { return true; } }
		// Only a strip on the bottom edge keeps the pinned ring above it
		internal override GadgetSlot Slot { get { return !dragging && CurrentPlace().Position == QuickMenuPosition.BottomEdge ? GadgetSlot.BottomEdge : GadgetSlot.Anchored; } }

		internal Rectangle[] SectionRects { get { return (Rectangle[])rects.Clone(); } }

		// Relative to Bounds; empty without a place reader
		internal Rectangle GripRect { get { return grip > 0 ? new Rectangle(PAD, PAD, grip, Math.Max(0, Bounds.Height - PAD * 2)) : Rectangle.Empty; } }

		internal bool Dragging { get { return dragging; } }

		#endregion

		#region ================== Constructor

		// mode: the current edit mode; alpha: the fills' alpha (0..255); showhint: puts a hint in the status bar;
		// clearhint: takes the hint shown before out again, if it is still what the status bar shows; relaidout: after
		// each layout, so the host keeps pointer gadgets clear of the strip; place: where it goes (none: the bottom edge, no
		// grip); moved: a grip drag ended, with the place reached as fractions of the view
		internal QuickMenuOverlay(QuickMenuHost host, Func<EditMode> mode, Func<int> alpha, Action<string> showhint, Action<string> clearhint,
			System.Action relaidout = null, Func<QuickMenuPlace> place = null, Action<PointF> moved = null)
		{
			if(host == null) throw new ArgumentNullException("host");
			this.host = host;
			this.mode = mode;
			this.alpha = alpha;
			this.showhint = showhint;
			this.clearhint = clearhint;
			this.relaidout = relaidout;
			this.place = place;
			this.moved = moved;
		}

		#endregion

		#region ================== Layout

		// One centred row as the docked strip lays out, inside the view's width, then placed by Place (a grip drag in
		// progress keeps its place)
		internal void Relayout(Size view)
		{
			// GetPreferredSize can rebuild a section, whose layout request comes back here
			if(inlayout) return;
			inlayout = true;
			try
			{
				viewsize = view;
				grip = place != null ? Scaled(GRIP_WIDTH) : 0;
				// Shown by an unlock, only the sections that draw themselves: an unrelated plugin section can't hide the palette
				List<Control> applicable = host.ApplicableControls(mode != null ? mode() : null);
				SetSections(Pinned ? applicable : QuickMenuHost.OverlayCapable(applicable));
				int maxheight = Math.Max(0, (int)(view.Height * QuickMenuHost.MAX_HEIGHT_SHARE) - PAD * 2);
				Rectangle client = new Rectangle(0, 0, Math.Max(0, view.Width - PAD * 2 - grip), maxheight);
				Size[] preferred = sections.Select(c => c.GetPreferredSize(new Size(client.Width, maxheight))).ToArray();
				Rectangle[] laid = QuickMenuHost.Layout(preferred, client, maxheight);
				rects = new Rectangle[laid.Length];
				if(laid.Length == 0)
				{
					Bounds = Rectangle.Empty;
				}
				else
				{
					int left = laid.Min(r => r.Left);
					int right = laid.Max(r => r.Right);
					int height = laid[0].Height;
					for(int i = 0; i < laid.Length; i++)
					{
						sections[i].Size = laid[i].Size;
						rects[i] = new Rectangle(laid[i].X - left + PAD + grip, PAD, laid[i].Width, laid[i].Height);
					}
					int boxheight = height + PAD * 2;
					edgebox = new Rectangle(left, view.Height - boxheight, right - left + PAD * 2 + grip, boxheight);
					// The grip widens the box by its width: half of it on each side keeps the row centred
					if(grip > 0) edgebox = ClampInside(new Rectangle(edgebox.X - grip / 2, edgebox.Y, edgebox.Width, edgebox.Height), view);
					Bounds = dragging ? ClampInside(new Rectangle(Bounds.Location, edgebox.Size), view) : new Rectangle(Locate(view), edgebox.Size);
				}
				Dirty = true;
			}
			finally { inlayout = false; }
			if(relaidout != null) relaidout();
		}

		private QuickMenuPlace CurrentPlace()
		{
			return place != null ? place() : new QuickMenuPlace(QuickMenuPosition.BottomEdge, PointF.Empty, null);
		}

		private Point Locate(Size view)
		{
			return Place(view, edgebox, CurrentPlace(), RadialMenuLayout.OuterRadius(), Scaled(RING_GAP), grip);
		}

		private static int Scaled(int pixels) { return Math.Max(pixels, (int)Math.Round(pixels * MainForm.DPIScaler.Width)); }

		// Where the box goes: edgebox is its bottom-edge place. Under the ring: below the ring (the shown one, else the
		// one at the view centre) with the entries right of the grip centred on it, above it when it doesn't fit below,
		// clamped into the view when neither fits. Custom: centre X and top Y at the fractions of the view, clamped into it
		internal static Point Place(Size view, Rectangle edgebox, QuickMenuPlace place, int ringradius, int gap, int grip = 0)
		{
			Size box = edgebox.Size;
			Rectangle r;
			switch(place.Position)
			{
				case QuickMenuPosition.UnderRing:
					Point anchor = place.RingCentre ?? new Point(view.Width / 2, view.Height / 2);
					int below = anchor.Y + ringradius + gap;
					int above = anchor.Y - ringradius - gap - box.Height;
					int y = (below + box.Height <= view.Height || above < 0) ? below : above;
					r = new Rectangle(anchor.X - (box.Width + grip) / 2, y, box.Width, box.Height);
					break;
				case QuickMenuPosition.Custom:
					r = new Rectangle((int)Math.Round(Clamp01(place.Custom.X, DEFAULT_CUSTOM.X) * view.Width - box.Width / 2f),
						(int)Math.Round(Clamp01(place.Custom.Y, DEFAULT_CUSTOM.Y) * view.Height), box.Width, box.Height);
					break;
				default:
					return edgebox.Location;
			}
			return ClampInside(r, view).Location;
		}

		// The box's place as Custom's fractions, which Place maps back to the same location
		internal static PointF Fractions(Rectangle box, Size view)
		{
			if(view.Width <= 0 || view.Height <= 0) return DEFAULT_CUSTOM;
			return new PointF(Clamp01((box.X + box.Width / 2f) / view.Width, DEFAULT_CUSTOM.X), Clamp01(box.Y / (float)view.Height, DEFAULT_CUSTOM.Y));
		}

		// Into 0..1; not a number reads as the fallback
		internal static float Clamp01(float value, float fallback)
		{
			if(float.IsNaN(value)) return fallback;
			return Math.Max(0f, Math.Min(1f, value));
		}

		// Under the ring follows the pinned ring as it is shown, moved or hidden; the box only moves, so no repaint
		internal override void OnFrame()
		{
			if(dragging || place == null || viewsize.IsEmpty || Bounds.Width <= 0) return;
			QuickMenuPlace current = place();
			if(current.Position != QuickMenuPosition.UnderRing) return;
			Point at = Place(viewsize, edgebox, current, RadialMenuLayout.OuterRadius(), Scaled(RING_GAP), grip);
			if(at != Bounds.Location) Bounds = new Rectangle(at, Bounds.Size);
		}

		private void SetSections(List<Control> controls)
		{
			foreach(Control c in sections)
				if(c is IQuickMenuOverlay old) old.OverlayChanged -= SectionChanged;
			sections = controls;
			foreach(Control c in sections)
				if(c is IQuickMenuOverlay ov) ov.OverlayChanged += SectionChanged;
			if(hoveredsection >= sections.Count) hoveredsection = -1;
			if(pressedsection >= sections.Count) pressedsection = -1;
		}

		private void SectionChanged(object sender, EventArgs e) { Dirty = true; }

		internal override void OnDisplayResize(Size size) { Relayout(size); }

		internal override void OnSettingsChanged()
		{
			if(!viewsize.IsEmpty) Relayout(viewsize);
			Dirty = true;
		}

		#endregion

		#region ================== Painting

		internal override void Paint(Graphics g)
		{
			int a = alpha != null ? Math.Max(0, Math.Min(255, alpha())) : 255;
			PopupBackdrop.FillReplacing(g, Color.FromArgb(a, SystemColors.Control), new Rectangle(0, 0, Bounds.Width, Bounds.Height));
			PaintGrip(g, a);
			for(int i = 0; i < sections.Count && i < rects.Length; i++)
			{
				IQuickMenuOverlay section = sections[i] as IQuickMenuOverlay;
				if(section == null || rects[i].Width <= 0 || rects[i].Height <= 0) continue;
				System.Drawing.Drawing2D.GraphicsState state = g.Save();
				try { section.PaintOverlay(g, rects[i], a); }
				finally { g.Restore(state); }

				RectangleF? scroll = section.OverlayScroll;
				if(scroll.HasValue)
				{
					Rectangle r = rects[i];
					int top = r.Top + (int)(scroll.Value.Y * r.Height);
					int height = Math.Max(SCROLL_WIDTH, (int)Math.Ceiling(scroll.Value.Height * r.Height));
					g.FillRectangle(SystemBrushes.ControlDark, r.Right - SCROLL_WIDTH, Math.Min(top, r.Bottom - height), SCROLL_WIDTH, height);
				}
			}
		}

		// Two columns of dots down the grip
		private void PaintGrip(Graphics g, int a)
		{
			Rectangle r = GripRect;
			if(r.Width <= 0 || r.Height <= 0) return;
			int dot = Math.Max(2, r.Width / 5);
			int step = dot * 2;
			int x0 = r.Left + (r.Width - dot * 3) / 2;
			Color colour = Color.FromArgb(a, SystemColors.ControlDark);
			for(int y = r.Top + dot; y + dot * 2 <= r.Bottom; y += step)
			{
				PopupBackdrop.FillReplacing(g, colour, new Rectangle(x0, y, dot, dot));
				PopupBackdrop.FillReplacing(g, colour, new Rectangle(x0 + dot * 2, y, dot, dot));
			}
		}

		#endregion

		#region ================== Mouse

		// The section under a point relative to Bounds, or -1
		private int SectionAt(Point local)
		{
			for(int i = 0; i < sections.Count && i < rects.Length; i++)
				if(rects[i].Contains(local)) return i;
			return -1;
		}

		private Point Local(Point p) { return new Point(p.X - Bounds.X, p.Y - Bounds.Y); }

		private Point InSection(Point local, int index) { return new Point(local.X - rects[index].X, local.Y - rects[index].Y); }

		private IQuickMenuOverlay Section(int index)
		{
			return index >= 0 && index < sections.Count ? sections[index] as IQuickMenuOverlay : null;
		}

		internal override void OnMouseMove(Point p)
		{
			// The cached texture is drawn at the new bounds, so a drag needs no repaint
			if(dragging)
			{
				Bounds = ClampInside(new Rectangle(p.X - dragoffset.X, p.Y - dragoffset.Y, Bounds.Width, Bounds.Height), viewsize);
				return;
			}
			Point local = Local(p);
			IQuickMenuOverlay pressed = Section(pressedsection);
			if(pressed != null)
			{
				pressed.OverlayMouseMove(InSection(local, pressedsection));
				return;
			}

			int index = SectionAt(local);
			if(index != hoveredsection)
			{
				IQuickMenuOverlay left = Section(hoveredsection);
				if(left != null) left.OverlayMouseLeave();
				hoveredsection = index;
			}
			IQuickMenuOverlay over = Section(index);
			if(over == null)
			{
				if(GripRect.Contains(local)) UpdateHint(GRIP_HINT);
				else currenthint = null;
				return;
			}
			Point inside = InSection(local, index);
			over.OverlayMouseMove(inside);
			UpdateHint(over.OverlayHint(inside));
		}

		// Sent only when the text changes, so a pick's own status message stays until the pointer reaches another cell
		private void UpdateHint(string hint)
		{
			if(hint == currenthint) return;
			currenthint = hint;
			if(hint == null) return;
			shownhint = hint;
			if(showhint != null) showhint(hint);
		}

		// Also ends a press: the host calls this when the pointer leaves the display or the cursor is relocked, after which
		// the press's release may never arrive
		internal override void OnMouseLeave()
		{
			// A drag cut short (a relock, the pointer off the display) keeps the place it reached
			if(dragging) EndDrag();
			IQuickMenuOverlay left = Section(hoveredsection);
			if(left != null) left.OverlayMouseLeave();
			hoveredsection = -1;
			pressedsection = -1;
			pressedbuttons = MouseButtons.None;
			currenthint = null;
			if(shownhint != null && clearhint != null) clearhint(shownhint);
			shownhint = null;
		}

		internal override void OnMouseDown(MouseButtons button, Point p)
		{
			if(dragging) return;
			Point local = Local(p);
			if(pressedsection < 0)
			{
				if(button == MouseButtons.Left && GripRect.Contains(local))
				{
					dragging = true;
					dragstart = Bounds.Location;
					dragoffset = local;
					return;
				}
				int index = SectionAt(local);
				if(Section(index) == null) return;
				pressedsection = index;
			}
			pressedbuttons |= button;
			Section(pressedsection).OverlayMouseDown(button, InSection(local, pressedsection));
			Dirty = true;
		}

		internal override void OnMouseUp(MouseButtons button, Point p)
		{
			if(dragging)
			{
				if(button == MouseButtons.Left) EndDrag();
				return;
			}
			IQuickMenuOverlay pressed = Section(pressedsection);
			if(pressed == null || (pressedbuttons & button) == 0) return;
			Point inside = InSection(Local(p), pressedsection);
			pressedbuttons &= ~button;
			if(pressedbuttons == MouseButtons.None) pressedsection = -1;
			pressed.OverlayMouseUp(button, inside);
			Dirty = true;
		}

		internal override void OnMouseWheel(Point p, int delta)
		{
			IQuickMenuOverlay over = Section(SectionAt(Local(p)));
			if(over == null) return;
			over.OverlayMouseWheel(delta);
			Dirty = true;
		}

		internal override void OnHidden() { OnMouseLeave(); }

		private void EndDrag()
		{
			dragging = false;
			// A click on the grip that moved nothing keeps the position as it was
			if(Bounds.Location == dragstart) return;
			if(moved != null && !viewsize.IsEmpty) moved(Fractions(Bounds, viewsize));
		}

		#endregion
	}
}
