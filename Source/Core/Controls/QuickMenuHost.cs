using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Editing;

namespace CodeImp.DoomBuilder.Controls
{
	// The Visual mode strip, docked under the 3D view or hidden while QuickMenuOverlay draws it over the view; plugins add sections, laid out left to right and centered.
	// Drawn over the view instead (QuickMenuOverlay), it stays hidden and keeps owning the section controls
	internal sealed class QuickMenuHost : Panel
	{
		internal const float MAX_HEIGHT_SHARE = 0.35f;
		private const int GAP = 8;
		internal const int PAD = 2;

		private readonly List<QuickMenuSection> sections = new List<QuickMenuSection>();
		private readonly Control display;
		private bool inlayout;
		private int lastwidth = -1;

		public QuickMenuHost(Control display)
		{
			this.display = display;
			Name = "quickmenu";
			Dock = DockStyle.Bottom;
			Visible = false;
			Height = 0;
			Margin = Padding.Empty;
			display.Resize += delegate { if(Visible) Relayout(); };
		}

		internal void AddSection(QuickMenuSection section)
		{
			if(section == null || sections.Contains(section)) return;
			sections.Add(section);
			Controls.Add(section.Control);
			section.LayoutRequested += SectionLayoutRequested;
		}

		internal void RemoveSection(QuickMenuSection section)
		{
			if(section == null || !sections.Remove(section)) return;
			Controls.Remove(section.Control);
			section.LayoutRequested -= SectionLayoutRequested;
		}

		// A section's preferred size changed, whether the strip is docked or drawn over the view
		internal event EventHandler SectionsLayoutRequested;

		private void SectionLayoutRequested(object sender, EventArgs e)
		{
			if(Visible) Relayout();
			if(SectionsLayoutRequested != null) SectionsLayoutRequested(this, EventArgs.Empty);
		}

		internal int ApplicableCount(EditMode mode)
		{
			return sections.Count(s => Applies(s, mode));
		}

		// In order; Control.Visible can't tell, it reads false for every child while the strip is hidden
		internal List<Control> ApplicableControls(EditMode mode)
		{
			return sections.Where(s => Applies(s, mode)).Select(s => s.Control).ToList();
		}

		// Titles of the applicable sections that can't draw over the view
		internal List<string> NonOverlaySections(EditMode mode)
		{
			return sections.Where(s => Applies(s, mode) && !(s.Control is IQuickMenuOverlay)).Select(s => s.Title ?? s.Name).ToList();
		}

		// The strip can be drawn over the view only when every applicable section draws itself
		internal static bool CanOverlay(IEnumerable<Control> applicable)
		{
			bool any = false;
			foreach(Control c in applicable)
			{
				if(!(c is IQuickMenuOverlay)) return false;
				any = true;
			}
			return any;
		}

		// The sections that draw themselves, in order: what a strip shown by an unlock lays out
		internal static List<Control> OverlayCapable(IEnumerable<Control> applicable)
		{
			return applicable.Where(c => c is IQuickMenuOverlay).ToList();
		}

		internal enum Placement { None, Docked, OverlayPinned, OverlayUnlock }

		// pinned: the strip is pinned; unlockshown: Unlock Cursor showed it; canoverlay: every applicable section draws
		// itself; capable: how many do. An unlock-shown strip is always drawn over the view: docking resizes the view
		internal static Placement OverlayWanted(bool visualmode, bool pinned, bool unlockshown, bool cursorfree, bool overlaysetting,
			bool canoverlay, int applicable, int capable)
		{
			if(!visualmode) return Placement.None;
			if(pinned && applicable > 0) return (overlaysetting && canoverlay) ? Placement.OverlayPinned : Placement.Docked;
			if(unlockshown && cursorfree && capable > 0) return Placement.OverlayUnlock;
			return Placement.None;
		}

		internal void UpdateSections(EditMode mode)
		{
			foreach(QuickMenuSection s in sections) s.Control.Visible = Applies(s, mode);
		}

		private static bool Applies(QuickMenuSection s, EditMode mode)
		{
			return mode != null && s.AppliesTo != null && s.AppliesTo(mode);
		}

		internal static bool ShouldShow(bool visualmode, bool pinned, int applicablesections)
		{
			return visualmode && pinned && applicablesections > 0;
		}

		// Centered row inside client, clamped to its width; every section gets the tallest height, capped
		internal static Rectangle[] Layout(Size[] preferred, Rectangle client, int maxheight)
		{
			Rectangle[] result = new Rectangle[preferred.Length];
			if(preferred.Length == 0) return result;
			int height = Math.Max(0, Math.Min(preferred.Max(p => p.Height), maxheight));
			int total = preferred.Sum(p => p.Width) + GAP * (preferred.Length - 1);
			int x = client.Left + Math.Max(0, (client.Width - total) / 2);
			for(int i = 0; i < preferred.Length; i++)
			{
				int width = Math.Max(0, Math.Min(preferred[i].Width, client.Right - x));
				result[i] = new Rectangle(x, client.Top, width, height);
				x += width + GAP;
			}
			return result;
		}

		internal int MaxSectionHeight { get { return Math.Max(0, (int)((display.Height + Height) * MAX_HEIGHT_SHARE) - PAD * 2); } }

		internal void Relayout()
		{
			if(inlayout) return;
			inlayout = true;
			try
			{
				List<Control> shown = sections.Select(s => s.Control).Where(c => c.Visible).ToList();
				int maxheight = MaxSectionHeight;
				Rectangle client = new Rectangle(PAD, PAD, Math.Max(0, ClientSize.Width - PAD * 2), maxheight);
				Size[] preferred = shown.Select(c => c.GetPreferredSize(new Size(client.Width, maxheight))).ToArray();
				Rectangle[] bounds = Layout(preferred, client, maxheight);
				for(int i = 0; i < shown.Count; i++) shown[i].Bounds = bounds[i];
				int height = bounds.Length == 0 ? 0 : bounds[0].Height + PAD * 2;
				if(Height != height) Height = height;
				lastwidth = Width;
			}
			finally { inlayout = false; }
		}

		protected override void OnResize(EventArgs eventargs)
		{
			base.OnResize(eventargs);
			if(Visible && Width != lastwidth) Relayout();
		}
	}
}
