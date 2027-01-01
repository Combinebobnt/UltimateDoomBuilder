#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.Controls
{
	// The radial menu kept on the Visual mode view while the cursor is unlocked: a left click on a slice runs it on
	// the highlighted object, a press in the hole closes it. It shows the ring for the highlighted object's kind.
	internal sealed class PinnedRadialRing : VisualGadget
	{
		#region ================== Variables

		private readonly Func<RadialTargetKind, IList<RadialSlice>> slicesfor;
		private readonly Func<object> highlightedobject;
		private readonly Action<string, object> pick;
		private readonly System.Action close;
		private readonly Action<RadialTargetKind> warnempty;
		private readonly Func<RadialSlice, string> labelof;
		// Byte alphas of the wedges and the hole, read at each paint
		private readonly Func<int> fillalpha;
		private readonly Func<int> centrealpha;
		private readonly Font font;
		private readonly int outerradius;
		private readonly int innerradius;

		private bool known;
		private RadialTargetKind kind;
		private IList<RadialSlice> slices = new List<RadialSlice>();
		private List<string> labels = new List<string>();
		private object highlighted;
		private int hover = -1;
		private bool awaitmove;
		private Point? awaitpoint;
		// The pointer's last point on the ring, while it is there
		private Point? lastpoint;

		// The left press in progress: its slice's action and the object it was aimed at
		private bool pressed;
		private int pressindex;
		private string pressaction;
		private object presstarget;

		#endregion

		#region ================== Properties

		// Above the quick menu strip
		internal override int Layer { get { return 1; } }
		internal RadialTargetKind Kind { get { return kind; } }
		internal IList<RadialSlice> Slices { get { return slices; } }
		internal Point Centre { get { return new Point(Bounds.X + Bounds.Width / 2, Bounds.Y + Bounds.Height / 2); } }

		#endregion

		#region ================== Constructor

		// slicesfor: the shown slices of a kind's ring; highlightedobject: the mode's highlight, read each frame;
		// pick: runs an action on the object recorded at the press; warnempty: once per change to an empty ring;
		// fillalpha, centrealpha: default to the Gadget opacity and Radial centre opacity settings
		internal PinnedRadialRing(Point centre, int outerradius, Font font, Func<RadialTargetKind, IList<RadialSlice>> slicesfor,
			Func<object> highlightedobject, Action<string, object> pick, System.Action close, Action<RadialTargetKind> warnempty,
			Func<RadialSlice, string> labelof = null, Func<int> fillalpha = null, Func<int> centrealpha = null)
		{
			this.fillalpha = fillalpha ?? (() => PopupBackdrop.Alpha(General.Settings != null ? General.Settings.GadgetOpacity : ProgramConfiguration.MAX_OPACITY));
			this.centrealpha = centrealpha ?? (() => PopupBackdrop.Alpha(General.Settings != null ? General.Settings.RadialCentreOpacity : ProgramConfiguration.MAX_OPACITY));
			this.slicesfor = slicesfor;
			this.highlightedobject = highlightedobject;
			this.pick = pick;
			this.close = close;
			this.warnempty = warnempty;
			this.labelof = labelof ?? RadialMenuForm.SliceLabel;
			this.font = font;
			this.outerradius = outerradius;
			innerradius = RadialMenuLayout.InnerRadius(outerradius);
			Size size = RadialMenuLayout.WindowSize(outerradius);
			Bounds = new Rectangle(centre.X - size.Width / 2, centre.Y - size.Height / 2, size.Width, size.Height);
		}

		#endregion

		#region ================== Methods

		// Centres the ring on the point, kept inside the whole view
		internal void MoveTo(Point centre, Size view) { MoveTo(centre, new Rectangle(Point.Empty, view)); }

		// Centres the ring on the point, kept inside the free area; clamped off the point, it waits for a move (AwaitingMove)
		internal void MoveTo(Point centre, Rectangle free)
		{
			Size size = Bounds.Size;
			Bounds = ClampInside(new Rectangle(centre.X - size.Width / 2, centre.Y - size.Height / 2, size.Width, size.Height), free);
			awaitmove = false;
			if(Centre != centre) AwaitMove(centre);
		}

		internal override void OnPlace(Rectangle free)
		{
			Rectangle before = Bounds;
			base.OnPlace(free);
			if(Bounds != before) AwaitMove(lastpoint);
		}

		// The ring moved under a still pointer, which now sits on some slice: no hover or release pick until it moves.
		// pointer: where it is, if known; a move event to that same point (an unlock's warp, a resize's refresh) isn't a move
		private void AwaitMove(Point? pointer)
		{
			awaitmove = true;
			awaitpoint = pointer;
			SetHover(-1);
		}

		internal bool AwaitingMove { get { return awaitmove; } }

		// Follows the highlighted object: a kind change re-reads the slices and drops a press made on the old ring
		internal void Refresh(object highlightedobj)
		{
			highlighted = highlightedobj;
			RadialTargetKind newkind = RadialMenuSettings.KindOf(highlightedobj);
			if(known && newkind == kind) return;
			kind = newkind;
			known = true;
			Reload();
		}

		// Re-reads the slices of the current kind (ring edits in Preferences)
		internal void Invalidate()
		{
			if(!known) return;
			Reload();
		}

		private void Reload()
		{
			slices = slicesfor(kind) ?? new List<RadialSlice>();
			labels = new List<string>();
			foreach(RadialSlice slice in slices) labels.Add(labelof(slice));
			pressed = false;
			hover = -1;
			Dirty = true;
			if(slices.Count == 0 && warnempty != null) warnempty(kind);
		}

		internal override bool HitTest(Point p)
		{
			Point c = Centre;
			double dx = p.X - c.X, dy = p.Y - c.Y;
			return dx * dx + dy * dy <= (double)outerradius * outerradius;
		}

		// The slice under the point, -1 off the ring or in the hole
		internal int SliceAt(Point p)
		{
			if(!HitTest(p)) return -1;
			return RadialMenuLayout.SliceAt(Centre, p, slices.Count, innerradius);
		}

		private bool InHole(Point p)
		{
			Point c = Centre;
			double dx = p.X - c.X, dy = p.Y - c.Y;
			return dx * dx + dy * dy < (double)innerradius * innerradius;
		}

		// The hovered slice's action for a release pick, or null
		internal string TakeReleaseSlice()
		{
			return (!awaitmove && hover >= 0 && hover < slices.Count) ? slices[hover].Action : null;
		}

		// The object a release pick acts on
		internal object Highlighted { get { return highlighted; } }

		private void SetHover(int index)
		{
			if(index == hover) return;
			hover = index;
			Dirty = true;
		}

		#endregion

		#region ================== Gadget

		internal override void OnFrame()
		{
			if(highlightedobject != null) Refresh(highlightedobject());
		}

		internal override void Paint(Graphics g)
		{
			RadialMenuLayout.Draw(g, new Rectangle(Point.Empty, Bounds.Size), labels, hover, RadialMenuSettings.DisplayName(kind), font, false,
				Clamp(fillalpha()), Clamp(centrealpha()));
		}

		internal override void OnMouseMove(Point p)
		{
			lastpoint = p;
			if(awaitmove && awaitpoint == p) return;
			awaitmove = false;
			SetHover(SliceAt(p));
		}

		internal override void OnMouseLeave()
		{
			lastpoint = null;
			SetHover(-1);
		}

		internal override void OnMouseDown(MouseButtons button, Point p)
		{
			if(button != MouseButtons.Left) return;
			if(InHole(p))
			{
				pressed = false;
				if(close != null) close();
				return;
			}
			int index = SliceAt(p);
			if(index < 0) return;
			pressed = true;
			pressindex = index;
			pressaction = slices[index].Action;
			presstarget = highlighted;
		}

		internal override void OnMouseUp(MouseButtons button, Point p)
		{
			if(button != MouseButtons.Left || !pressed) return;
			pressed = false;
			int index = SliceAt(p);
			if(index != pressindex || slices[index].Action != pressaction) return;
			pick(pressaction, presstarget);
		}

		private static int Clamp(int alpha) { return Math.Max(0, Math.Min(255, alpha)); }

		// Ring edits re-read the slices; an opacity change only needs the repaint
		internal override void OnSettingsChanged()
		{
			Invalidate();
			Dirty = true;
		}

		internal override void OnHidden()
		{
			pressed = false;
			hover = -1;
			awaitmove = false;
			lastpoint = null;
		}

		#endregion
	}
}
