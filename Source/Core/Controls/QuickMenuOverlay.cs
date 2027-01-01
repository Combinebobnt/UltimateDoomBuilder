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
	// The quick menu strip drawn over the bottom of the Visual mode view instead of docked below it, so the view keeps
	// its size and the strip's fills fade with Gadget opacity. The section controls stay in the hidden QuickMenuHost;
	// this lays them out and has them paint themselves (IQuickMenuOverlay). Unlock Cursor can also show it unpinned,
	// always over the view, until the relock.
	internal sealed class QuickMenuOverlay : VisualGadget
	{
		#region ================== Constants

		private const int PAD = QuickMenuHost.PAD;
		private const int SCROLL_WIDTH = 4;

		#endregion

		#region ================== Variables

		private readonly QuickMenuHost host;
		private readonly Func<EditMode> mode;
		private readonly Func<int> alpha;
		private readonly Action<string> showhint;
		private readonly Action<string> clearhint;
		private readonly System.Action relaidout;

		private List<Control> sections = new List<Control>();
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
		internal override GadgetSlot Slot { get { return GadgetSlot.BottomEdge; } }

		internal Rectangle[] SectionRects { get { return (Rectangle[])rects.Clone(); } }

		#endregion

		#region ================== Constructor

		// mode: the current edit mode; alpha: the fills' alpha (0..255); showhint: puts a hint in the status bar;
		// clearhint: takes the hint shown before out again, if it is still what the status bar shows; relaidout: after
		// each layout, so the host keeps pointer gadgets clear of the strip
		internal QuickMenuOverlay(QuickMenuHost host, Func<EditMode> mode, Func<int> alpha, Action<string> showhint, Action<string> clearhint,
			System.Action relaidout = null)
		{
			if(host == null) throw new ArgumentNullException("host");
			this.host = host;
			this.mode = mode;
			this.alpha = alpha;
			this.showhint = showhint;
			this.clearhint = clearhint;
			this.relaidout = relaidout;
		}

		#endregion

		#region ================== Layout

		// One centred row as the docked strip lays out, inside the view's width, flush with its bottom edge
		internal void Relayout(Size view)
		{
			// GetPreferredSize can rebuild a section, whose layout request comes back here
			if(inlayout) return;
			inlayout = true;
			try
			{
				viewsize = view;
				// Shown by an unlock, only the sections that draw themselves: an unrelated plugin section can't hide the palette
				List<Control> applicable = host.ApplicableControls(mode != null ? mode() : null);
				SetSections(Pinned ? applicable : QuickMenuHost.OverlayCapable(applicable));
				int maxheight = Math.Max(0, (int)(view.Height * QuickMenuHost.MAX_HEIGHT_SHARE) - PAD * 2);
				Rectangle client = new Rectangle(0, 0, Math.Max(0, view.Width - PAD * 2), maxheight);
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
						rects[i] = new Rectangle(laid[i].X - left + PAD, PAD, laid[i].Width, laid[i].Height);
					}
					int boxheight = height + PAD * 2;
					Bounds = new Rectangle(left, view.Height - boxheight, right - left + PAD * 2, boxheight);
				}
				Dirty = true;
			}
			finally { inlayout = false; }
			if(relaidout != null) relaidout();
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
				currenthint = null;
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
			Point local = Local(p);
			if(pressedsection < 0)
			{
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

		#endregion
	}
}
