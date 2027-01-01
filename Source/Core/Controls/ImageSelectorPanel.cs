#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.Controls
{
	//mxd. Based on (but heavily reworked since) TextureListPanel from Sledge (https://github.com/LogicAndTrick/sledge)
	internal class ImageSelectorPanel : Panel
	{
		#region ================== Constants

		#endregion

		#region ================== Variables

		private VScrollBar scrollbar;
		private List<ImageBrowserItem> items;
		private List<ImageBrowserItem> selection;
		private List<Rectangle> rectangles;
		private ImageBrowserItem lastselecteditem;
		private ImageBrowserItem presseditem;
		private MouseButtons pressedbutton;
		// The content is taller than the list; scrollbar.Visible reads false while a parent is hidden (the quick menu overlay)
		private bool scrollneeded;
		private ImageBrowserItem jumpitem;
		private int jumpindex = -1;
		internal Func<ImageBrowserItem, bool> IsFavorite { get; set; }

		// Diagnostic-only: the width UpdateRectangles() actually flowed items against, captured
		// at the moment it ran - distinct from reading ClientRectangle.Width afterward, which
		// only shows the current size, not what was used for the (possibly stale) last layout.
		internal int GeomDebugLastFlowWidth { get; private set; }
		internal int GeomDebugLastFlowCallCount { get; private set; }
		internal int GeomDebugContentRight { get; private set; }
		internal int GeomDebugItemCount { get { return items.Count; } }
		internal int GeomDebugGroupCount { get { return itemgroups.Count; } }
		internal bool GeomDebugClassicView { get { return classicview; } }
		internal int GeomDebugPaintCount { get; private set; }
		internal string GeomDebugHistory { get { return (geomdebugdropped > 0 ? "(" + geomdebugdropped + " older dropped) " : "") + string.Join(" | ", geomdebughistory); } }
		private const int GEOMDEBUG_HISTORY = 40;
		private readonly List<string> geomdebughistory = new List<string>();
		private int geomdebugdropped;
		private int geomdebuglastpaintwidth = -1;
		private int geomdebuglastpaintflow = -1;
		private int imagesize = 128;
		private int maximumcolumns;
		private int minimumitemwidth;
        private bool classicview = false;
        private bool usedtexturesfirst = false;
        private string contenttype = "Textures";
		private string title;
		private int titleheight
        {
            get
            {
                return classicview ? 0 : SystemFonts.MessageBoxFont.Height + 6;
            }
        }

		//mxd. Tooltips
		private ToolTip tooltip;
		private Point lasttooltippos;
		private const int tooltipreshowdistance = 48;

		//mxd. Textures cache
		private static Dictionary<int, Dictionary<long, Image>> texturecache = new Dictionary<int, Dictionary<long, Image>>(); // <imagesize, < texture longname, preview image>>
        private static Dictionary<int, Dictionary<long, Image>> flatcache  = new Dictionary<int, Dictionary<long, Image>>(); // <imagesize, < texture longname, preview image>>

        // Selection
        private bool allowselection;
		private bool allowmultipleselection;
		private bool centeritem;

		private List<ImageBrowserItemGroup> itemgroups = new List<ImageBrowserItemGroup>();

		#endregion

		#region ================== Event handlers

		public delegate void ItemSelectedEventHandler(object sender, ImageBrowserItem item);
		public delegate void SelectionChangedEventHandler(object sender, List<ImageBrowserItem> selection);

		/*public event ItemSelectedEventHandler ItemSelected;
		private void OnItemSelected(ImageBrowserItem item)
		{
			if(ItemSelected != null) ItemSelected(this, item);
		}*/

		public event SelectionChangedEventHandler SelectionChanged;
		private void OnSelectionChanged(List<ImageBrowserItem> selection)
		{
			if(SelectionChanged != null) SelectionChanged(this, selection);
		}

		public event ItemSelectedEventHandler ItemDoubleClicked;
		private void OnItemDoubleClicked(ImageBrowserItem item)
		{
			if(ItemDoubleClicked != null) ItemDoubleClicked(this, item);
		}

		public delegate void ItemClickedEventHandler(ImageBrowserItem item, MouseEventArgs e);
		public event ItemClickedEventHandler ItemClicked;

		#endregion

		#region ================== Properties

		// Paints the background instead of the base Panel (a popup's backdrop); null is the default
		internal Action<Control, PaintEventArgs> BackgroundPainter { get; set; }

		// Cell fill alpha passed to each item; 255 is opaque
		internal int CellAlpha { get; set; } = 255;

		// Repaints what is under a faded cell and fades its fill (graphics, cell, fill colour); null fills over the background
		internal Action<Graphics, Rectangle, Color> CellBackdrop { get; set; }

		public bool HideSelection
		{
			get { return !allowselection; }
			set
			{
				allowselection = !value;
				if(!allowselection && selection.Count > 0)
				{
					selection.Clear();
					Refresh();
				}
			}
		}

		public bool TakeFocusOnClick { get; set; } = true;

		public bool MultiSelect
		{
			get { return allowmultipleselection; }
			set
			{
				allowmultipleselection = value;
				if(!allowmultipleselection && selection.Count > 0)
				{
					var first = selection[0];
					selection.Clear();
					selection.Add(first);
					Refresh();
				}
			}
		}

		public int ImageSize
		{
			get { return imagesize; }
			set
			{
				imagesize = value;
				UpdateRectangles();
				if(selection.Count > 0) ScrollToItem(selection[0]);
			}
		}

        public bool ClassicView
        {
            get { return classicview; }
            set
            {
                classicview = value;
                UpdateRectangles();
                if (selection.Count > 0) ScrollToItem(selection[0]);
            }
        }

        public bool UsedTexturesFirst
        {
            get { return usedtexturesfirst; }
            set
            {
                usedtexturesfirst = value;
                UpdateRectangles();
                if (selection.Count > 0) ScrollToItem(selection[0]);
            }
        }

		public bool CenterItem { get { return centeritem; } set { centeritem = value; } }

		public List<ImageBrowserItem> Items { get { return items; } }
		public List<ImageBrowserItem> SelectedItems { get { return selection; } }
		public string Title { get { return title; } set { title = value; } }
        public string ContentType { get { return contenttype; } set { contenttype = value; } } // why do encapsulation when it's not needed?

		#endregion

		#region ================== Constructor / Disposer

		// Scrolling is the docked bar only: a forced VScroll frame bar is drawn by Mono even with nothing to scroll
		public ImageSelectorPanel()
		{
			DoubleBuffered = true;

			scrollbar = new VScrollBar { Dock = DockStyle.Right };
			scrollbar.ValueChanged += (sender, e) => Invalidate();
			tooltip = new ToolTip(); //mxd
			items = new List<ImageBrowserItem>();
			selection = new List<ImageBrowserItem>();
			imagesize = 128;
			rectangles = new List<Rectangle>();
			title = "All images:";

			Controls.Add(scrollbar);
			DockFillGuard.Attach(this, entry => { if(DelayedForm.GeomDebugLogging) GeomDebugRecord(entry); });
		}

		protected override void Dispose(bool disposing)
		{
			if(disposing)
			{
				Clear();
				// Not in a container, so nothing else frees its window
				tooltip.Dispose();
			}
			base.Dispose(disposing);
		}

		#endregion

		#region ================== Add/Remove/Get Textures

		//mxd. Clears the list without redrawing it
		public void Clear()
		{
			jumpitem = null;
			presseditem = null;
			selection.Clear();
			items.Clear();
			itemgroups.Clear();
			lastselecteditem = null;
			rectangles.Clear();
		}

		//mxd
		public void ClearSelection()
		{
			selection.Clear();
			lastselecteditem = null;

			OnSelectionChanged(selection);
			Refresh();
		}

		public void SetItems(IEnumerable<ImageBrowserItemGroup> itemgroups)
		{
			SetItems(itemgroups, false);
		}

		internal void SetItems(IEnumerable<ImageBrowserItemGroup> itemgroups, bool preserveview)
		{
			jumpitem = null;
			List<ImageBrowserItem> oldselection = preserveview ? new List<ImageBrowserItem>(selection) : null;
			ScrollAnchor anchor = preserveview ? CaptureScrollAnchor() : default(ScrollAnchor);
			presseditem = null;
			this.items.Clear();
			lastselecteditem = null;
			selection.Clear();
			this.itemgroups.Clear();

			foreach (ImageBrowserItemGroup ibig in itemgroups)
			{
				this.items.AddRange(ibig.Items);
				this.itemgroups.Add(ibig);
			}

			if(preserveview)
			{
				selection.AddRange(oldselection.Where(item => this.items.Contains(item)));
				lastselecteditem = selection.FirstOrDefault();
			}
			else OnSelectionChanged(selection);
			UpdateRectangles();
			if(preserveview) RestoreScrollAnchor(anchor);

		}

		internal struct ScrollAnchor
		{
			internal ImageBrowserItem Item;
			internal string GroupTitle;
			internal int Occurrence;
			internal int Offset;
			internal int Scroll;
		}

		internal ScrollAnchor CaptureScrollAnchor()
		{
			ScrollAnchor anchor = new ScrollAnchor { Scroll = scrollbar.Value };
			for(int i = 0; i < rectangles.Count; i++)
			{
				if(rectangles[i].Bottom < scrollbar.Value + titleheight) continue;
				anchor.Item = items[i];
				anchor.Offset = rectangles[i].Top - scrollbar.Value;
				int start = 0;
				foreach(ImageBrowserItemGroup group in itemgroups)
				{
					if(i < start + group.Items.Count)
					{
						anchor.GroupTitle = group.Title;
						for(int j = start; j < i; j++) if(items[j] == anchor.Item) anchor.Occurrence++;
						break;
					}
					start += group.Items.Count;
				}
				break;
			}
			return anchor;
		}

		internal void RestoreScrollAnchor(ScrollAnchor anchor)
		{
			int target = anchor.Scroll;
			int start = 0;
			foreach(ImageBrowserItemGroup group in itemgroups)
			{
				if(string.Equals(group.Title, anchor.GroupTitle, StringComparison.Ordinal))
				{
					int occurrence = 0;
					for(int i = 0; i < group.Items.Count; i++)
					{
						if(group.Items[i] != anchor.Item || occurrence++ != anchor.Occurrence) continue;
						target = rectangles[start + i].Top - anchor.Offset;
						break;
					}
					break;
				}
				start += group.Items.Count;
			}
			scrollbar.Value = Math.Max(0, Math.Min(target, Math.Max(0, scrollbar.Maximum - ClientRectangle.Height)));
			Invalidate();
		}
		public void SetItems(IEnumerable<ImageBrowserItem> items)
		{
			presseditem = null;
			this.items.Clear();
			lastselecteditem = null;
			selection.Clear();
			this.items.AddRange(items);

            OnSelectionChanged(selection);
			UpdateRectangles();
		}

		public void SetSelectedItem(ImageBrowserItem item)
		{
			SetSelectedItems(new List<ImageBrowserItem> { item });
		}

		public void SetSelectedItems(List<ImageBrowserItem> items)
		{
			jumpitem = null;
			List<ImageBrowserItem> visible = items.Where(item => this.items.Contains(item)).ToList();
			selection.Clear();
			if(visible.Count > 0)
			{
				selection.AddRange(visible);
				ScrollToItem(visible[0]); //mxd
				Invalidate();
			}
			OnSelectionChanged(selection);
		}

		public void ScrollToItem(ImageBrowserItem item)
		{
			ScrollToItem(item, centeritem);
		}

		public void ScrollToItem(ImageBrowserItem item, bool centeritem)
		{
			int index = items.IndexOf(item);
			if(index < 0) return;

			Rectangle rec = rectangles[index];

			//mxd. Already visible?
			int ymin = scrollbar.Value - titleheight;
			int ymax = ymin + this.ClientRectangle.Height + titleheight;
			if(rec.Top - 3 >= ymin && rec.Bottom + 3 <= ymax) return;

			int yscroll;

			if (centeritem)
				yscroll = rec.Top + rec.Height / 2 - ClientRectangle.Height / 2;
			else
				yscroll = rec.Top - titleheight - 3;

			scrollbar.Value = Math.Max(0, Math.Min(yscroll, scrollbar.Maximum - ClientRectangle.Height)); ;
			Invalidate();
		}

		/// <summary>
		/// Cycles through every occurrence of the selected image across groups.
		/// </summary>
		/// <param name="item">The item to jump back and forth between</param>
		public void JumpBetweenItems(ImageBrowserItem item)
		{
			List<int> occurrences = Enumerable.Range(0, items.Count).Where(index => items[index] == item).ToList();
			if(occurrences.Count < 2) return;
			int current = jumpitem == item ? occurrences.IndexOf(jumpindex) : -1;
			if(current < 0)
			{
				int center = scrollbar.Value + ClientRectangle.Height / 2;
				current = Enumerable.Range(0, occurrences.Count).OrderBy(index => Math.Abs(rectangles[occurrences[index]].Top - center)).First();
			}
			jumpitem = item;
			jumpindex = occurrences[(current + 1) % occurrences.Count];
			Rectangle rect = rectangles[jumpindex];
			int target = centeritem ? rect.Top + rect.Height / 2 - ClientRectangle.Height / 2 : rect.Top;
			scrollbar.Value = Math.Max(0, Math.Min(target, Math.Max(0, scrollbar.Maximum - ClientRectangle.Height)));
			Invalidate();
		}

		public void SelectNextItem(SearchDirectionHint dir)
		{
			if(!allowselection) return;

			int targetindex = selection.Count == 0 ? -1 : items.IndexOf(selection[0]);
			if(targetindex < 0)
			{
				if(items.Count > 0) SetSelectedItem(items[0]);
				else if(selection.Count > 0) SetSelectedItems(new List<ImageBrowserItem>());
				return;
			}

			Rectangle rect = rectangles[targetindex];
			int index, newindex, tx, cx, cy;

			switch(dir)
			{
				case SearchDirectionHint.Right:
					// Just select the next item
					if(targetindex < items.Count - 1) SetSelectedItem(items[targetindex + 1]);
					break;

				case SearchDirectionHint.Left:
					// Just select the previous item
					if(targetindex > 0) SetSelectedItem(items[targetindex - 1]);
					break;

				case SearchDirectionHint.Up:
					// Skip current row...
					index = targetindex - 1;
					if(index < 0) break;
					while(index > 0)
					{
						if(rectangles[index].Y != rect.Y) break;
						index--;
					}

					// Check upper row for best match
					tx = rect.X + rect.Width / 2;
					cx = int.MaxValue;
					cy = rectangles[index].Y;
					newindex = int.MaxValue;

					while(index >= 0 && rectangles[index].Y == cy)
					{
						int ccx = Math.Abs(rectangles[index].X + rectangles[index].Width / 2 - tx);
						if(ccx < cx)
						{
							cx = ccx;
							newindex = index;
						}
						index--;
					}

					// Select item
					if(newindex != int.MaxValue) SetSelectedItem(items[newindex]);
					break;

				case SearchDirectionHint.Down:
					// Skip current row...
					index = targetindex + 1;
					if(index > rectangles.Count - 1) break;
					while(index < rectangles.Count - 1)
					{
						if(rectangles[index].Y != rect.Y) break;
						index++;
					}

					// Check upper row for best match
					tx = rect.X + rect.Width / 2;
					cx = int.MaxValue;
					cy = rectangles[index].Y;
					newindex = int.MaxValue;

					while(index < rectangles.Count && rectangles[index].Y == cy)
					{
						int ccx = Math.Abs(rectangles[index].X + rectangles[index].Width / 2 - tx);
						if(ccx < cx)
						{
							cx = ccx;
							newindex = index;
						}
						index++;
					}

					// Select item
					if(newindex != int.MaxValue) SetSelectedItem(items[newindex]);
					break;
			}
		}

		protected override void OnMouseDoubleClick(MouseEventArgs e)
		{
			base.OnMouseDoubleClick(e);
			if(e.Button != MouseButtons.Left) return;
			//TODO: testing this on Windows, it looks like General.Interface.CtrlState and 
			//  General.Interface.ShiftState are always false, because as the main window
			//  doesn't have focus and won't update these states
			if(General.Interface.CtrlState || General.Interface.ShiftState || selection.Count != 1)
				return;

			int index = GetIndexAt(e.X, scrollbar.Value + e.Y);
			if(index == -1) return;

			OnItemDoubleClicked(items[index]);
		}

		protected override void OnMouseDown(MouseEventArgs e)
		{
			base.OnMouseDown(e);
			if(TakeFocusOnClick) this.Focus();
			int index = GetIndexAt(e.X, scrollbar.Value + e.Y);
			presseditem = index >= 0 ? items[index] : null;
			pressedbutton = e.Button;

			if(!allowselection) return;
			if(!allowmultipleselection || !General.Interface.CtrlState)
				selection.Clear();

			int x = e.X;
			int y = scrollbar.Value + e.Y;

			int clickedIndex = GetIndexAt(x, y);
			var item = (clickedIndex >= 0 && clickedIndex < items.Count ? items[clickedIndex] : null);

			if(item == null)
			{
				selection.Clear();
			}
			else if(allowmultipleselection && General.Interface.CtrlState && selection.Contains(item))
			{
				selection.Remove(item);
				lastselecteditem = null;
			}
			else if(allowmultipleselection && General.Interface.ShiftState && lastselecteditem != null)
			{
				int bef = items.IndexOf(lastselecteditem);
				var start = Math.Min(bef, clickedIndex);
				var count = Math.Abs(clickedIndex - bef) + 1;
				selection.AddRange(items.GetRange(start, count).Where(i => !selection.Contains(i)));
			}
			else
			{
				selection.Add(item);
				lastselecteditem = item;
			}

			OnSelectionChanged(selection);
			Refresh();
		}

		public int MaximumColumns
		{
			get { return maximumcolumns; }
			set { maximumcolumns = Math.Max(0, value); UpdateRectangles(); }
		}

		// Lays every item out at least this wide, so a fixed grid keeps even columns
		public int MinimumItemWidth
		{
			get { return minimumitemwidth; }
			set { minimumitemwidth = Math.Max(0, value); UpdateRectangles(); }
		}

		protected override void OnMouseUp(MouseEventArgs e)
		{
			ReleasePress(e);
			base.OnMouseUp(e);
		}

		// A press and release on the same cell with the same button is a click
		private void ReleasePress(MouseEventArgs e)
		{
			ImageBrowserItem pressed = presseditem;
			presseditem = null;
			int index = GetIndexAt(e.X, scrollbar.Value + e.Y);
			if(index >= 0 && pressed == items[index] && pressedbutton == e.Button && ItemClicked != null)
				ItemClicked(items[index], e);
		}

		// Pointer events from the quick menu overlay, which draws this list over the 3D view: the click rule above,
		// with no focus or selection change. p is in client coordinates
		internal void OverlayDown(Point p, MouseButtons button)
		{
			int index = GetIndexAt(p);
			presseditem = index >= 0 ? items[index] : null;
			pressedbutton = button;
		}

		internal void OverlayUp(Point p, MouseButtons button)
		{
			ReleasePress(new MouseEventArgs(button, 1, p.X, p.Y, 0));
		}

		// The cell's tooltip under p, null off the cells
		internal string ToolTipAt(Point p)
		{
			int index = GetIndexAt(p);
			if(index < 0 || items[index].ItemType != ImageBrowserItemType.IMAGE || string.IsNullOrEmpty(items[index].ToolTip)) return null;
			return items[index].ToolTip;
		}

		// Null when the content fits; else the visible part's top (Y) and height as fractions of the content
		internal RectangleF? ScrollSpan
		{
			get
			{
				if(!scrollneeded || scrollbar.Maximum <= 0) return null;
				float max = scrollbar.Maximum;
				return new RectangleF(0, scrollbar.Value / max, 1, Math.Min(1f, ClientRectangle.Height / max));
			}
		}

		protected override void OnMouseCaptureChanged(EventArgs e)
		{
			if(!Capture) presseditem = null;
			base.OnMouseCaptureChanged(e);
		}

		internal int GetIndexAt(Point point) { return GetIndexAt(point.X, scrollbar.Value + point.Y); }

		internal Rectangle GetItemRectangle(int index)
		{
			Rectangle rect = rectangles[index];
			rect.Offset(0, -scrollbar.Value);
			return rect;
		}

		//mxd
		protected override void OnMouseMove(MouseEventArgs e)
		{
			base.OnMouseMove(e);

			int index = GetIndexAt(e.X, scrollbar.Value + e.Y);
			if(index == -1 || items[index].ItemType != ImageBrowserItemType.IMAGE || string.IsNullOrEmpty(items[index].ToolTip))
			{
				if(tooltip.Active) tooltip.Hide(this);
			}
			else if(!tooltip.Active || tooltip.GetToolTip(this) != items[index].ToolTip
				|| Math.Abs(lasttooltippos.X - e.Location.X) > tooltipreshowdistance
				|| Math.Abs(lasttooltippos.Y - e.Location.Y) > tooltipreshowdistance)
			{
				Point pos = new Point(e.Location.X, e.Location.Y + Cursor.Size.Height + 4);
				tooltip.Show(items[index].ToolTip, this, pos, 999999);
				lasttooltippos = e.Location;
			}
		}

		public int GetIndexAt(int x, int y)
		{
			int padhorz = classicview?13:2;
            int padvert = 2;
			int font = 4 + SystemFonts.MessageBoxFont.Height;

			for(var i = 0; i < rectangles.Count; i++)
			{
				var rec = rectangles[i];
				if(rec.Left - padhorz <= x
					&& rec.Right + padhorz >= x
					&& rec.Top - padvert <= y
					&& rec.Bottom + padvert + font >= y)
				{
					return i;
				}
			}

			return -1;
		}

		#endregion

		#region ================== Scrolling

		private void ScrollByAmount(int value)
		{
			jumpitem = null;
			// long sum: End/Home pass +-int.MaxValue, which overflows int once Value > 0
			long newvalue = Math.Max(0L, (long)scrollbar.Value + value);
			scrollbar.Value = (int)Math.Min(newvalue, Math.Max(0, scrollbar.Maximum - ClientRectangle.Height));
		}

		protected override void OnMouseWheel(MouseEventArgs e)
		{
			base.OnMouseWheel(e);
			ScrollWheel(e.Delta);
		}

		internal void ScrollWheel(int delta)
		{
			ScrollByAmount(scrollbar.SmallChange * (delta / -120));
		}

		//mxd. Otherwise arrow keys won't be handled by OnKeyDown
		protected override bool IsInputKey(Keys keyData)
		{
			switch(keyData)
			{
				case Keys.Right: case Keys.Left: 
				case Keys.Up: case Keys.Down: 
				case Keys.Return: return true;
			}

			return base.IsInputKey(keyData);
		}

		protected override void OnKeyDown(KeyEventArgs e)
		{
			switch(e.KeyCode)
			{
				//mxd. Cursor keys
				case Keys.Left: SelectNextItem(SearchDirectionHint.Left); break;
				case Keys.Right: SelectNextItem(SearchDirectionHint.Right); break;
				case Keys.Up: SelectNextItem(SearchDirectionHint.Up); break;
				case Keys.Down: SelectNextItem(SearchDirectionHint.Down); break;

				case Keys.PageDown: ScrollByAmount(scrollbar.LargeChange); break;
				case Keys.PageUp: ScrollByAmount(-scrollbar.LargeChange); break;
				case Keys.End: ScrollByAmount(int.MaxValue); break;
				case Keys.Home: ScrollByAmount(-int.MaxValue); break;

				case Keys.Enter: if(selection.Count > 0 && items.Contains(selection[0])) OnItemDoubleClicked(selection[0]); break;
			}
			
			base.OnKeyDown(e);
		}

		#endregion

		#region ================== Updating Rectangles & Dimensions

		protected override void OnResize(EventArgs e)
		{
			base.OnResize(e);
			UpdateRectangles();

			//mxd
			if(selection.Count > 0) ScrollToItem(selection[0]);
		}

		internal void UpdateRectangles()
		{
			int w = ClientRectangle.Width - scrollbar.Width;
			if(DelayedForm.GeomDebugLogging && w != GeomDebugLastFlowWidth)
				GeomDebugRecord("flow=" + w + " client=" + ClientRectangle.Width + " size=" + Width + "x" + Height
								+ " disp=" + DisplayRectangle.Width + " " + GeomDebugCaller());
			GeomDebugLastFlowWidth = w;
			GeomDebugLastFlowCallCount++;
			int padhorz = classicview?13:2;
            int padvert = 2;
			int font = 4 + SystemFonts.MessageBoxFont.Height;
			int cx = 0;
			int column = 0;
			int cy = titleheight;
			int my = 0;
			rectangles.Clear();

            var firstItem = (items.Count > 0) ? items[0] : null;

			foreach (ImageBrowserItemGroup ibig in itemgroups)
			{
				if (classicview)
				{
					// new row, also provide space for category name.
					cx = 0;
					column = 0;
					cy += SystemFonts.MessageBoxFont.Height + 6 + my + 16 /* ((ti != firstItem) ? 16 : 0) */;
					my = 0;
				}

				foreach (var ti in ibig.Items)
				{
					int rw = w - cx;
					int previewwidth = ti.Icon.Width > 0 ? Math.Min(256, ti.Icon.Width) : 128;
					int previewheight = ti.Icon.Height > 0 ? Math.Min(256, ti.Icon.Height) : 128;
					if(ti.Icon.Width > 0 && ti.Icon.Height > 0)
					{
						float scale = Math.Min(1.0f, 256.0f / Math.Max(ti.Icon.Width, ti.Icon.Height));
						previewwidth = Math.Max(1, (int)(ti.Icon.Width * scale));
						previewheight = Math.Max(1, (int)(ti.Icon.Height * scale));
					}
					int wid = Math.Max(Math.Max((imagesize > 0 ? imagesize : previewwidth), ti.TextureNameWidth), minimumitemwidth) + padhorz + padhorz;
					int hei = (imagesize > 0 ? imagesize : previewheight) + padvert + padvert + font;
					// if we draw height below, add another font
					if (General.Settings.ShowTextureSizes && General.Settings.TextureSizesBelow && ti.ItemType == ImageBrowserItemType.IMAGE)
						hei += font;

					if (rw < wid || (maximumcolumns > 0 && column >= maximumcolumns))
					{
						// New row
						cx = 0;
						column = 0;
						cy += my;
						my = 0;
					}

					my = Math.Max(my, hei);
					var rect = new Rectangle(cx + padhorz, cy + padvert, wid - padhorz - padhorz, hei - padvert - padvert - font);
					rectangles.Add(rect);
					cx += wid;
					column++;
				}
			}

			// Diagnostic-only: how far right items actually got laid out, vs the width they were
			// flowed against (GeomDebugLastFlowWidth) - distinguishes "items didn't fill the
			// available width" from "items filled it and the visual gap is something else"
			// (e.g. few enough items that a full-width row was never reached).
			GeomDebugContentRight = 0;
			foreach(Rectangle r in rectangles)
			{
				if(r.Right > GeomDebugContentRight) GeomDebugContentRight = r.Right;
			}

			if(rectangles.Count > 0)
			{
				scrollbar.Maximum = cy + my;
				scrollbar.SmallChange = (imagesize > 0 ? imagesize : 128) + padvert + padvert + font;
				scrollbar.LargeChange = ClientRectangle.Height;
				scrollneeded = (scrollbar.Maximum > ClientRectangle.Height);
				scrollbar.Visible = scrollneeded;

				if(scrollbar.Value > scrollbar.Maximum - ClientRectangle.Height)
				{
					scrollbar.Value = Math.Max(0, scrollbar.Maximum - ClientRectangle.Height);
				}
			}
			else
			{
				scrollneeded = false;
				scrollbar.Visible = false;
			}

			Invalidate();
		}

		#endregion

		#region ================== Rendering

		protected override void OnPaintBackground(PaintEventArgs e)
		{
			if(BackgroundPainter != null) BackgroundPainter(this, e);
			else base.OnPaintBackground(e);
		}

		protected override void OnPaint(PaintEventArgs e)
		{
			base.OnPaint(e);
			if(DelayedForm.GeomDebugLogging) GeomDebugPaint(e.ClipRectangle);
			DrawTextures(e.Graphics);
		}

		// Paints the background and cells into g at target, as OnPaintBackground and OnPaint would; works with no handle
		// and a hidden parent (the quick menu overlay)
		internal void PaintTo(Graphics g, Rectangle target)
		{
			GraphicsState state = g.Save();
			try
			{
				g.TranslateTransform(target.X, target.Y);
				g.IntersectClip(new Rectangle(0, 0, target.Width, target.Height));
				Rectangle client = new Rectangle(0, 0, target.Width, target.Height);
				if(BackgroundPainter != null)
				{
					using(PaintEventArgs e = new PaintEventArgs(g, client)) BackgroundPainter(this, e);
				}
				else
				{
					using(SolidBrush brush = new SolidBrush(BackColor)) g.FillRectangle(brush, client);
				}
				DrawTextures(g);
			}
			finally { g.Restore(state); }
		}

		// Diagnostic-only: timestamped flow and paint width changes, so a close-time dump shows when the list went narrow
		private void GeomDebugRecord(string entry)
		{
			if(geomdebughistory.Count >= GEOMDEBUG_HISTORY)
			{
				geomdebughistory.RemoveAt(0);
				geomdebugdropped++;
			}
			geomdebughistory.Add(DateTime.Now.ToString("HH:mm:ss.fff") + " " + entry);
		}

		private static string GeomDebugCaller()
		{
			try
			{
				// Skip this method and UpdateRectangles
				System.Diagnostics.StackFrame[] frames = new System.Diagnostics.StackTrace(2, false).GetFrames();
				if(frames == null) return "";
				List<string> names = new List<string>();
				foreach(System.Diagnostics.StackFrame f in frames)
				{
					System.Reflection.MethodBase m = f.GetMethod();
					if(m == null) continue;
					string name = (m.DeclaringType != null ? m.DeclaringType.Name + "." : "") + m.Name;
					if(names.Count > 0 && names[names.Count - 1] == name) continue;
					names.Add(name);
					if(names.Count == 12) break;
				}
				return "via " + string.Join("<", names);
			}
			catch(Exception) { return ""; }
		}

		private void GeomDebugPaint(Rectangle clip)
		{
			GeomDebugPaintCount++;
			if(ClientRectangle.Width == geomdebuglastpaintwidth && GeomDebugLastFlowWidth == geomdebuglastpaintflow) return;
			geomdebuglastpaintwidth = ClientRectangle.Width;
			geomdebuglastpaintflow = GeomDebugLastFlowWidth;
			GeomDebugRecord("paint#" + GeomDebugPaintCount + " client=" + ClientRectangle.Width + " flow=" + GeomDebugLastFlowWidth
							+ " contentRight=" + GeomDebugContentRight + " clip=" + clip.X + "," + clip.Y + "," + clip.Width + "x" + clip.Height);
		}

		// Managed layout next to what the X server holds, to tell a late relayout from a stale window
		internal string GeomDebugSnapshot()
		{
			try
			{
				return "list=" + Bounds + " client=" + ClientRectangle.Width + "x" + ClientRectangle.Height
					   + " disp=" + DisplayRectangle + " autoscroll=" + AutoScroll + " vscroll=" + VScroll + " hscroll=" + HScroll
					   + " scrollpos=" + AutoScrollPosition.X + "," + AutoScrollPosition.Y
					   + " bar=" + scrollbar.Bounds + (scrollbar.Visible ? "" : "(hidden)")
					   + " flow=" + GeomDebugLastFlowWidth + " flowCalls=" + GeomDebugLastFlowCallCount
					   + " contentRight=" + GeomDebugContentRight + " items=" + items.Count + " paints=" + GeomDebugPaintCount
					   + " x11list=" + DelayedForm.GeomDebugX11(this) + " x11bar=" + DelayedForm.GeomDebugX11(scrollbar);
			}
			catch(Exception ex) { return "snapshot failed: " + ex.GetType().Name; }
		}

        private void DrawTextureHeader(Graphics g, string text, Rectangle rec, bool background)
        {
            bool blackbrowsers = (General.Settings != null && General.Settings.BlackBrowsers);

            if (background)
            {
                // Draw group name bg
                Color bgcolor = (blackbrowsers ? Color.Gray : SystemColors.Control);
                using (Brush bg = new SolidBrush(Color.FromArgb(192, bgcolor)))
                {
                    g.FillRectangle(bg, rec.X, rec.Y, rec.Width, rec.Height);
                }
            }
            else
            {
                // Draw underline
                Color underlinecolor = blackbrowsers ? Color.FromArgb(0x7FFFFFFF) : Color.FromArgb((SystemColors.ControlText.ToArgb()&0xFFFFFF)|0x7F000000);
                g.DrawLine(new Pen(underlinecolor), rec.Left, rec.Bottom, rec.Right - 2, rec.Bottom);
            }

            // Draw group name
            Brush fgbrush = (blackbrowsers ? Brushes.White : SystemBrushes.ControlText);
            Font bf = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold);
            if(PopupBackdrop.NeedsHalo(CellAlpha)) PopupBackdrop.DrawHaloString(g, text, bf, fgbrush, BackColor, rec.X, rec.Y);
            else g.DrawString(text, bf, fgbrush, rec.X, rec.Y);
        }

		private void DrawTextures(Graphics g)
		{
            // Draw items
            int scrollwidth = (scrollneeded ? scrollbar.Width : 0);

            if (items.Count > 0)
			{
				int y = scrollbar.Value;
				int height = ClientRectangle.Height;
				int i = 0;

                ImageBrowserItemType currentType = ImageBrowserItemType.IMAGE; // initialized to random value
                bool currentUsedInMap = false;

                ImageBrowserItem.SetBrushes(classicview, rectangles[0].X, rectangles[0].Y - y, rectangles[0].Width, rectangles[0].Height);

				foreach (ImageBrowserItemGroup ibig in itemgroups)
				{
					if (classicview)
					{
						// draw corresponding title right above this item.
						string hdrname = ibig.Title + ":";
						DrawTextureHeader(g, hdrname, new Rectangle(2, rectangles[i].Y - (SystemFonts.MessageBoxFont.Height + 6) - y, ClientRectangle.Width - scrollwidth - 4, SystemFonts.MessageBoxFont.Height), false);
						currentType = items[i].ItemType;
						currentUsedInMap = items[i].Icon.UsedInMap;
					}

					for(int j=0; j < ibig.Items.Count; j++, i++)						
					{
						Rectangle rec = rectangles[i];
						if (rec.Bottom < y) continue;
						if (rec.Top > y + height) break;

						Image bmp = GetPreview(items[i], imagesize);
						items[i].Draw(g, bmp, rec.X, rec.Y - y, rec.Width, rec.Height, selection.Contains(items[i]), items[i].Icon.UsedInMap, classicview,
							IsFavorite != null && IsFavorite(items[i]), CellAlpha, CellBackdrop);
					}
				}
			}

			// Draw title on top of items
			if(!string.IsNullOrEmpty(title) && !classicview)
			{
                DrawTextureHeader(g, title, new Rectangle(2, 2, ClientRectangle.Width - scrollwidth - 4, SystemFonts.MessageBoxFont.Height), true);
			}
		}

		#endregion

		#region ================== Image Caching

        // [ZZ] used during resource reload.
        public static void ClearCachedPreviews()
        {
            foreach (Dictionary<long, Image> imgdict in texturecache.Values)
                foreach (Image img in imgdict.Values)
                    img.Dispose();
            foreach (Dictionary<long, Image> imgdict in flatcache.Values)
                foreach (Image img in imgdict.Values)
                    img.Dispose();
            texturecache.Clear();
            flatcache.Clear();
        }

		private static Image GetPreview(ImageBrowserItem item, int imagesize)
		{
			if(!item.IsPreviewLoaded) return item.Icon.GetPreview();
            Dictionary<int, Dictionary<long, Image>> cache = (item.Icon.TextureNamespace == TextureNamespace.FLAT) ? flatcache : texturecache;

			if(!cache.ContainsKey(imagesize)) cache.Add(imagesize, new Dictionary<long, Image>());

			// Generate preview?
            // [ZZ] how does this work when texture images change?
			if(!cache[imagesize].ContainsKey(item.Icon.LongName))
			{
				Image img = item.Icon.GetPreview();
				
				// Determine preview size
				float scalex, scaley;
				if(item.ItemType == ImageBrowserItemType.IMAGE)
				{
					scalex = (imagesize == 0 ? 1.0f : (imagesize / (float)img.Width));
					scaley = (imagesize == 0 ? 1.0f :(imagesize / (float)img.Height));
				}
				else
				{
					// Don't upscale folder icons
					scalex = (imagesize == 0 ? 1.0f : ((img.Width > imagesize) ? (imagesize / (float)img.Width) : 1.0f));
					scaley = (imagesize == 0 ? 1.0f : ((img.Height > imagesize) ? (imagesize / (float)img.Height) : 1.0f));
				}
				
				float scale = Math.Min(scalex, scaley);
				int previewwidth = (int)(img.Width * scale);
				int previewheight = (int)(img.Height * scale);
				if(previewwidth < 1) previewwidth = 1;
				if(previewheight < 1) previewheight = 1;

				// Make new image
				Bitmap preview = new Bitmap(previewwidth, previewheight, PixelFormat.Format32bppArgb);
				using(Graphics g = Graphics.FromImage(preview))
				{
					g.PageUnit = GraphicsUnit.Pixel;
					g.InterpolationMode = InterpolationMode.NearestNeighbor;
					g.PixelOffsetMode = PixelOffsetMode.Half;

					g.DrawImage(img, new Rectangle(0, 0, previewwidth, previewheight));
				}

                cache[imagesize][item.Icon.LongName] = preview;
			}

			// Get preview
			return cache[imagesize][item.Icon.LongName];
		}

		#endregion
	}
}
