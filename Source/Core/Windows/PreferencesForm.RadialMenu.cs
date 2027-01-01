#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Controls;
using Action = CodeImp.DoomBuilder.Actions.Action;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Radial Menu tab: pick a ring, fill its slices from the action pool, reorder and relabel them
	internal partial class PreferencesForm
	{
		#region ================== Radial Menu tab

		private sealed class RadialPreview : Panel
		{
			public RadialPreview() { DoubleBuffered = true; ResizeRedraw = true; }
		}

		private TabPage tabradialmenu;
		private RadialRingsModel radialmodel;
		private ComboBox radialring;
		private ListView radialslices;
		private Button radialup, radialdown, radialremove, radialreset, radialadd;
		private TextBox radiallabel;
		private RadialPreview radialpreview;
		private TextBox radialsearch;
		private ListView radialpool;
		private Label radialfull;
		private CheckBox radialreleasepick;
		private CheckBox radialpinned;
		// Unlock Cursor shows: gadget id to its checkbox
		private readonly Dictionary<string, CheckBox> unlockchecks = new Dictionary<string, CheckBox>();
		private NumericUpDown gadgetopacity, radialcentreopacity;
		private CheckBox quickmenuoverlay;
		private ComboBox quickmenuposition;
		private bool radialfilling;

		private RadialTargetKind SelectedRadialKind { get { return RadialMenuSettings.Kinds[Math.Max(0, radialring.SelectedIndex)]; } }

		private int SelectedRadialSlice { get { return radialslices.SelectedIndices.Count > 0 ? radialslices.SelectedIndices[0] : -1; } }

		private void BuildRadialMenuTab()
		{
			radialmodel = new RadialRingsModel(General.Settings.RadialRings);
			tabradialmenu = new TabPage("Radial Menu");
			tabradialmenu.UseVisualStyleBackColor = true;

			// Left: the ring, its slices and a preview
			Label ringlabel = MakeLabel("Ring:", 8, 12, false);
			radialring = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(48, 8), Size = new Size(290, 21) };
			foreach(RadialTargetKind kind in RadialMenuSettings.Kinds) radialring.Items.Add(RadialMenuSettings.DisplayName(kind));
			toolTip1.SetToolTip(radialring, "The menu opens the ring for what is highlighted");

			radialslices = new ListView { Location = new Point(8, 36), Size = new Size(330, 196), View = View.Details, FullRowSelect = true,
				HideSelection = false, MultiSelect = false, HeaderStyle = ColumnHeaderStyle.Nonclickable };
			radialslices.Columns.Add("#", 30);
			radialslices.Columns.Add("Label", 110);
			radialslices.Columns.Add("Action", 170);

			radialup = new Button { Text = "Up", Location = new Point(8, 238), Size = new Size(60, 24) };
			radialdown = new Button { Text = "Down", Location = new Point(72, 238), Size = new Size(60, 24) };
			radialremove = new Button { Text = "Remove", Location = new Point(136, 238), Size = new Size(70, 24) };
			radialreset = new Button { Text = "Reset ring", Location = new Point(248, 238), Size = new Size(90, 24) };
			toolTip1.SetToolTip(radialreset, "Go back to the slices the editor ships for this ring");

			Label labellabel = MakeLabel("Label:", 8, 274, false);
			radiallabel = new MenuSafeTextBox { Location = new Point(48, 270), Size = new Size(290, 20) };
			toolTip1.SetToolTip(radiallabel, "Short text shown on the slice; blank shows the action's title");

			radialpreview = new RadialPreview { Location = new Point(8, 298), Size = new Size(330, 140) };
			radialreleasepick = new CheckBox { AutoSize = true, Location = new Point(8, 444), UseVisualStyleBackColor = true,
				Text = "Releasing the held menu key or button picks a slice", Checked = General.Settings.RadialMenuReleasePick };
			toolTip1.SetToolTip(radialreleasepick, "Hold the menu's key or mouse button, move onto a slice and let go; a quick tap keeps the menu open");

			// Translucency of the ring, the texture palette and the quick menu strip, shown live in the preview
			Label gadgetopacitylabel = MakeLabel("Gadget opacity (ring, palette, strip):", 8, 474, false);
			gadgetopacity = MakeNumber(230, 470, ProgramConfiguration.GADGET_OPACITY_MIN, ProgramConfiguration.MAX_OPACITY, General.Settings.GadgetOpacity);
			gadgetopacity.Increment = 5;
			toolTip1.SetToolTip(gadgetopacity, "100 is solid. The map shows through lower values; labels and thumbnails stay solid.");
			Label centreopacitylabel = MakeLabel("Ring centre opacity:", 8, 500, false);
			radialcentreopacity = MakeNumber(230, 496, 0, ProgramConfiguration.MAX_OPACITY, General.Settings.RadialCentreOpacity);
			radialcentreopacity.Increment = 5;
			toolTip1.SetToolTip(radialcentreopacity, "0 makes the ring's middle see-through, so the surface under the pointer stays visible");
			gadgetopacity.ValueChanged += (s, e) => radialpreview.Invalidate();
			radialcentreopacity.ValueChanged += (s, e) => radialpreview.Invalidate();

			// Right: the action pool
			Label searchlabel = MakeLabel("Search:", 346, 12, false);
			radialsearch = new MenuSafeTextBox { Location = new Point(398, 8), Size = new Size(274, 20) };
			toolTip1.SetToolTip(radialsearch, "Enter adds the first match to the ring");
			radialpool = new ListView { Location = new Point(346, 36), Size = new Size(326, 290), View = View.Details, FullRowSelect = true,
				HideSelection = false, MultiSelect = false, HeaderStyle = ColumnHeaderStyle.None, ShowItemToolTips = true };
			radialpool.Columns.Add("Action", 300);
			radialadd = new Button { Text = "Add to ring", Location = new Point(346, 332), Size = new Size(100, 24) };
			// A tooltip on the disabled Add button never shows on .NET Framework, so the limit gets a label
			radialfull = MakeLabel("This ring is full (" + RadialMenuSettings.MAX_SLICES + " slices at most)", 452, 337, false);
			radialfull.Visible = false;

			// Bottom right: the ring with the cursor unlocked in Visual mode
			GroupBox unlockgroup = new GroupBox { Text = "Visual mode, cursor unlocked", Location = new Point(346, 364), Size = new Size(326, 100) };
			Label unlockshowslabel = MakeLabel("Unlock Cursor shows:", 10, 20, false);
			// One checkbox per gadget Unlock Cursor can show
			FlowLayoutPanel unlockshows = new FlowLayoutPanel { Location = new Point(10, 38), Size = new Size(306, 26), WrapContents = true, Margin = Padding.Empty,
				AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MaximumSize = new Size(306, 0) };
			unlockchecks.Clear();
			IList<MainForm.UnlockGadget> rows = General.MainWindow != null ? General.MainWindow.UnlockGadgets : new List<MainForm.UnlockGadget>();
			foreach(MainForm.UnlockGadget row in rows)
			{
				CheckBox check = new CheckBox { AutoSize = true, UseVisualStyleBackColor = true, Text = row.Title, Checked = General.Settings.UnlockShows(row.Id) };
				toolTip1.SetToolTip(check, row.Tooltip);
				unlockchecks[row.Id] = check;
				unlockshows.Controls.Add(check);
			}
			// A wrapped row of gadgets pushes the rest down and grows the group
			int pinnedtop = Math.Max(70, unlockshows.Top + unlockshows.GetPreferredSize(new Size(306, 0)).Height + 6);
			unlockgroup.Height += pinnedtop - 70;
			radialpinned = new CheckBox { AutoSize = true, Location = new Point(10, pinnedtop), UseVisualStyleBackColor = true,
				Text = "Keep the ring open while the cursor is unlocked", Checked = General.Settings.RadialMenuPinned };
			toolTip1.SetToolTip(radialpinned, "The ring stays on the view while you click; Z or Escape closes it");
			unlockgroup.Controls.AddRange(new Control[] { unlockshowslabel, unlockshows, radialpinned });
			quickmenuoverlay = new CheckBox { AutoSize = true, Location = new Point(346, unlockgroup.Bottom + 8), UseVisualStyleBackColor = true,
				Text = "Quick menu strip over the 3D view", Checked = General.Settings.QuickMenuOverlay };
			toolTip1.SetToolTip(quickmenuoverlay, "Draws the pinned strip over the view, at the strip position below, instead of a band below it; its background fades with Gadget opacity");
			// The strip over the view: on the bottom edge, under the radial ring, or where its grip dragged it
			int positiontop = quickmenuoverlay.Top + 24;
			Label quickmenupositionlabel = MakeLabel("Strip position:", 362, positiontop + 3, false);
			quickmenuposition = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(452, positiontop), Size = new Size(220, 21) };
			quickmenuposition.Items.AddRange(new object[] { "Bottom edge of the view", "Under the radial ring", "Where it was dragged" });
			quickmenuposition.SelectedIndex = (int)General.Settings.QuickMenuPosition;
			toolTip1.SetToolTip(quickmenuposition, "Drag the dotted grip on the strip's left end to move it; Visual > Textures > Reset Quick Menu Position puts it back under the ring");
			quickmenuposition.Enabled = quickmenuoverlay.Checked;
			quickmenuoverlay.CheckedChanged += (s, e) => quickmenuposition.Enabled = quickmenuoverlay.Checked;

			tabradialmenu.Controls.AddRange(new Control[] { ringlabel, radialring, radialslices, radialup, radialdown, radialremove, radialreset,
				labellabel, radiallabel, radialpreview, radialreleasepick, gadgetopacitylabel, gadgetopacity, MakeLabel("%", 294, 474, false),
				centreopacitylabel, radialcentreopacity, MakeLabel("%", 294, 500, false), searchlabel, radialsearch, radialpool, radialadd, radialfull, unlockgroup, quickmenuoverlay,
				quickmenupositionlabel, quickmenuposition });
			tabs.TabPages.Insert(tabs.TabPages.IndexOf(tabkeys) + 1, tabradialmenu);

			radialring.SelectedIndexChanged += (s, e) => FillRadialSlices(0);
			radialslices.SelectedIndexChanged += (s, e) => UpdateRadialSliceControls();
			radialup.Click += (s, e) => FillRadialSlices(radialmodel.Move(SelectedRadialKind, SelectedRadialSlice, -1));
			radialdown.Click += (s, e) => FillRadialSlices(radialmodel.Move(SelectedRadialKind, SelectedRadialSlice, 1));
			radialremove.Click += (s, e) =>
			{
				int index = SelectedRadialSlice;
				radialmodel.Remove(SelectedRadialKind, index);
				FillRadialSlices(Math.Min(index, radialmodel.Ring(SelectedRadialKind).Count - 1));
			};
			radialreset.Click += (s, e) => { radialmodel.Reset(SelectedRadialKind); FillRadialSlices(0); };
			radiallabel.TextChanged += (s, e) =>
			{
				if(radialfilling || SelectedRadialSlice < 0) return;
				radialmodel.SetLabel(SelectedRadialKind, SelectedRadialSlice, radiallabel.Text);
				UpdateRadialSliceRow(SelectedRadialSlice);
				radialpreview.Invalidate();
			};
			radialpreview.Paint += (s, e) =>
			{
				List<string> labels = radialmodel.Ring(SelectedRadialKind).Select(RadialMenuForm.SliceLabel).ToList();
				// A checkerboard stands in for the map, so the opacity settings show
				const int cell = 8;
				Rectangle area = radialpreview.ClientRectangle;
				for(int y = 0; y < area.Height; y += cell)
					for(int x = 0; x < area.Width; x += cell)
						e.Graphics.FillRectangle(((x + y) / cell) % 2 == 0 ? Brushes.LightGray : Brushes.DimGray, x, y, cell, cell);
				RadialMenuLayout.Draw(e.Graphics, area, labels, SelectedRadialSlice, RadialMenuSettings.DisplayName(SelectedRadialKind), radialpreview.Font, true,
					PopupBackdrop.Alpha((int)gadgetopacity.Value), PopupBackdrop.Alpha((int)radialcentreopacity.Value));
			};

			radialsearch.TextChanged += (s, e) => FillRadialPool();
			// A single-line box sends Enter to the form's AcceptButton (OK) first, so drop it while the box has focus
			radialsearch.Enter += (s, e) => AcceptButton = null;
			radialsearch.Leave += (s, e) => { if(tabs.SelectedTab != tabkeys) AcceptButton = apply; };
			radialsearch.KeyDown += (s, e) =>
			{
				if(e.KeyCode == Keys.Enter)
				{
					e.Handled = true;
					e.SuppressKeyPress = true;
					if(radialpool.Items.Count > 0) AddRadialAction((string)radialpool.Items[0].Tag);
				}
				else if(e.KeyCode == Keys.Down && radialpool.Items.Count > 0)
				{
					e.Handled = true;
					radialpool.Focus();
					radialpool.Items[0].Selected = true;
				}
			};
			radialpool.DoubleClick += (s, e) => AddSelectedRadialAction();
			radialpool.SelectedIndexChanged += (s, e) => UpdateRadialSliceControls();
			radialadd.Click += (s, e) => AddSelectedRadialAction();

			radialring.SelectedIndex = 0;
			FillRadialPool();
		}

		private void AddSelectedRadialAction()
		{
			if(radialpool.SelectedItems.Count > 0) AddRadialAction((string)radialpool.SelectedItems[0].Tag);
		}

		private void AddRadialAction(string action)
		{
			if(!radialmodel.Add(SelectedRadialKind, action)) return;
			FillRadialSlices(radialmodel.Ring(SelectedRadialKind).Count - 1);
		}

		private static string RadialActionText(string action)
		{
			string title = ProgramConfiguration.ActionTitle(action);
			return title ?? "(missing) " + action;
		}

		private void UpdateRadialSliceRow(int index)
		{
			RadialSlice slice = radialmodel.Ring(SelectedRadialKind)[index];
			ListViewItem item = radialslices.Items[index];
			item.SubItems[1].Text = RadialMenuForm.SliceLabel(slice);
			item.SubItems[2].Text = RadialActionText(slice.Action);
		}

		private void FillRadialSlices(int select)
		{
			IList<RadialSlice> ring = radialmodel.Ring(SelectedRadialKind);
			radialfilling = true;
			radialslices.BeginUpdate();
			try
			{
				radialslices.Items.Clear();
				for(int i = 0; i < ring.Count; i++)
				{
					ListViewItem item = new ListViewItem(i < 10 ? ((i + 1) % 10).ToString() : "");
					item.SubItems.Add("");
					item.SubItems.Add("");
					radialslices.Items.Add(item);
					UpdateRadialSliceRow(i);
				}
			}
			finally
			{
				radialslices.EndUpdate();
				radialfilling = false;
			}
			if(select >= 0 && select < ring.Count)
			{
				radialslices.Items[select].Selected = true;
				radialslices.EnsureVisible(select);
			}
			UpdateRadialSliceControls();
		}

		private void UpdateRadialSliceControls()
		{
			RadialTargetKind kind = SelectedRadialKind;
			int index = SelectedRadialSlice;
			int count = radialmodel.Ring(kind).Count;
			radialup.Enabled = index > 0;
			radialdown.Enabled = index >= 0 && index < count - 1;
			radialremove.Enabled = index >= 0;
			radialreset.Enabled = radialmodel.IsStored(kind);
			radiallabel.Enabled = index >= 0;
			radialfilling = true;
			try { radiallabel.Text = index >= 0 ? (radialmodel.Ring(kind)[index].Label ?? "") : ""; }
			finally { radialfilling = false; }
			bool canadd = radialmodel.CanAdd(kind);
			radialadd.Enabled = canadd && radialpool.SelectedItems.Count > 0;
			toolTip1.SetToolTip(radialadd, "Add the selected action to the ring (or double-click it)");
			radialfull.Visible = !canadd;
			radialpreview.Invalidate();
		}

		private void FillRadialPool()
		{
			string search = radialsearch.Text;
			List<Action> actions = General.Actions.GetAllActions()
				.Where(a => RadialRingsModel.IsPoolAction(a.Name) && ActionSearch.Match(a.Title, search)).ToList();
			Dictionary<string, int> order = new Dictionary<string, int>();
			foreach(KeyValuePair<string, string> c in General.Actions.Categories) order[c.Key] = order.Count;

			radialpool.BeginUpdate();
			try
			{
				radialpool.Items.Clear();
				radialpool.Groups.Clear();
				foreach(KeyValuePair<string, string> c in General.Actions.Categories) radialpool.Groups.Add(c.Key, c.Value);
				foreach(Action a in actions.OrderBy(a => order.ContainsKey(a.Category) ? order[a.Category] : int.MaxValue).ThenBy(a => a.Title))
				{
					ListViewItem item = new ListViewItem(a.Title) { Tag = a.Name, ToolTipText = a.Description };
					if(order.ContainsKey(a.Category)) item.Group = radialpool.Groups[a.Category];
					radialpool.Items.Add(item);
				}
			}
			finally { radialpool.EndUpdate(); }
			UpdateRadialSliceControls();
		}

		private void ApplyRadialMenuSettings()
		{
			foreach(KeyValuePair<RadialTargetKind, List<RadialSlice>> ring in radialmodel.Result())
				General.Settings.RadialRings[ring.Key] = ring.Value;
			General.Settings.RadialMenuReleasePick = radialreleasepick.Checked;
			foreach(KeyValuePair<string, CheckBox> check in unlockchecks) General.Settings.SetUnlockShows(check.Key, check.Value.Checked);
			General.Settings.RadialMenuPinned = radialpinned.Checked;
			General.Settings.GadgetOpacity = (int)gadgetopacity.Value;
			General.Settings.QuickMenuOverlay = quickmenuoverlay.Checked;
			General.Settings.QuickMenuPosition = (QuickMenuPosition)Math.Max(0, quickmenuposition.SelectedIndex);
			General.Settings.RadialCentreOpacity = (int)radialcentreopacity.Value;
		}

		#endregion
	}
}
