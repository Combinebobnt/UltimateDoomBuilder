#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Compilers;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.ZDoom;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// The LightmapBakeOptions rows of Bake Lightmaps and Bake Light into Textures: builds a tab's rows, puts values into
	// them and greys out what the baker can't do. Values are read and written through the owner's two callbacks.
	internal sealed class LightmapOptionRows
	{
		#region ================== Row

		private sealed class Row
		{
			public LightmapBakeOption Option;
			public Control Control;
			public Label Label;
			public Label Note;
			public Button Extra;
			public string Tip; // The control's own tooltip, shown when no availability reason replaces it
			public bool Available = true; // What UpdateAvailability last decided, restored when Busy clears
		}

		#endregion

		#region ================== Variables

		private readonly IWin32Window owner;
		private readonly ToolTip tips;
		private readonly Func<LightmapBakeOption, object> valueof;
		private readonly Action<LightmapBakeOption, object> changed;
		private readonly List<Row> rows = new List<Row>();
		private bool loading;
		private bool busy;

		#endregion

		#region ================== Properties

		// The Run tab's estimate label, once that tab is built
		public Label Estimate { get; private set; }

		// Locks the rows while a bake runs. Each control is disabled itself: on Mono a check box or a combo's drop arrow
		// kept painting as enabled when only its tab page was disabled.
		public bool Busy
		{
			get { return busy; }
			set
			{
				if(busy == value) return;
				busy = value;
				foreach(Row r in rows) ApplyEnabled(r);
			}
		}

		#endregion

		#region ================== Constructor

		public LightmapOptionRows(IWin32Window owner, ToolTip tips, Func<LightmapBakeOption, object> valueof, Action<LightmapBakeOption, object> changed)
		{
			this.owner = owner;
			this.tips = tips;
			this.valueof = valueof;
			this.changed = changed;
		}

		#endregion

		#region ================== Building

		// The Lighting tab: the edit's notice, its rows, then its Apply button
		public TableLayoutPanel BuildLightingTab(TabPage page, LightmapLightingEdit lighting)
		{
			TableLayoutPanel table = BuildOptionsTab(page, LightmapOptionTab.Lighting, lighting.NoticeLabel);
			lighting.NoticeLabel.AutoSize = true;
			lighting.NoticeLabel.MaximumSize = new Size(560, 0);
			lighting.NoticeLabel.Margin = new Padding(3, 3, 3, 9);
			lighting.ApplyButton.Text = "Apply";
			lighting.ApplyButton.Width = 90;
			tips.SetToolTip(lighting.ApplyButton, lighting.ApplyTip);
			int row = table.RowCount++;
			table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
			table.Controls.Add(lighting.ApplyButton, 1, row);
			return table;
		}

		// One row per registry entry on the tab, under an optional heading
		public TableLayoutPanel BuildOptionsTab(TabPage page, LightmapOptionTab tab, Control heading)
		{
			// Docked on top of a scrolling panel, the table is always the panel's width and only scrolls down: an
			// auto-scrolling table itself grew wider than the tab on Mono and hid the "needs ZDRay fork" notes
			Panel scroller = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
			TableLayoutPanel table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 4, RowCount = 0 };
			table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
			table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
			table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
			scroller.Controls.Add(table);
			page.Controls.Add(scroller);

			if(heading != null)
			{
				table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
				table.Controls.Add(heading, 0, table.RowCount++);
				table.SetColumnSpan(heading, 4);
			}

			foreach(LightmapBakeOption o in LightmapBakeOptions.OnTab(tab))
			{
				Row r = new Row { Option = o };
				r.Note = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText, Visible = false };
				int row = table.RowCount++;
				table.RowStyles.Add(new RowStyle(SizeType.AutoSize));

				if(o.Id == "emissive")
				{
					r.Label = RowLabel(o.Label);
					table.Controls.Add(r.Label, 0, row);
					table.Controls.Add(r.Note, 3, row);
					r.Control = BuildEmissiveList();
					row = table.RowCount++;
					table.RowStyles.Add(new RowStyle(SizeType.Absolute, 150));
					table.Controls.Add(r.Control, 0, row);
					table.SetColumnSpan(r.Control, 4);
					rows.Add(r);
					continue;
				}

				r.Control = CreateControl(r);
				r.Tip = tips.GetToolTip(r.Control);
				if(string.IsNullOrEmpty(r.Tip)) r.Tip = null;
				if(o.Type != LightmapOptionType.Bool)
				{
					r.Label = RowLabel(o.Label);
					table.Controls.Add(r.Label, 0, row);
				}
				table.Controls.Add(r.Control, 1, row);
				if(r.Extra != null) table.Controls.Add(r.Extra, 2, row);
				table.Controls.Add(r.Note, 3, row);
				rows.Add(r);
			}
			return table;
		}

		private static Label RowLabel(string text)
		{
			return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) };
		}

		private Control CreateControl(Row r)
		{
			LightmapBakeOption o = r.Option;
			if(o.Id == "estimate")
			{
				Estimate = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3), MaximumSize = new Size(420, 0) };
				return Estimate;
			}
			switch(o.Type)
			{
				case LightmapOptionType.Bool:
				{
					CheckBox box = new CheckBox { Text = o.Label, AutoSize = true, Anchor = AnchorStyles.Left };
					box.CheckedChanged += delegate { Changed(o, box.Checked); };
					return box;
				}

				case LightmapOptionType.Int:
				case LightmapOptionType.Float:
				{
					NumericUpDown number = new NumericUpDown { Minimum = (decimal)o.Min, Maximum = (decimal)o.Max, Width = 100, Anchor = AnchorStyles.Left };
					if(o.Type == LightmapOptionType.Float)
					{
						number.DecimalPlaces = 2;
						number.Increment = (o.Max - o.Min > 100 ? 1m : 0.25m);
					}
					number.ValueChanged += delegate
					{
						if(o.Type == LightmapOptionType.Int) Changed(o, (int)number.Value);
						else Changed(o, (double)number.Value);
					};
					return number;
				}

				case LightmapOptionType.Colour:
				{
					TextBox text = new CodeImp.DoomBuilder.Controls.MenuSafeTextBox { Width = 100, Anchor = AnchorStyles.Left, MaxLength = 7 };
					text.TextChanged += delegate
					{
						string colour = LightmapLighting.NormalizeColour(text.Text);
						if(colour != null) Changed(o, colour);
					};
					r.Extra = new Button { Text = "...", Width = 32, Anchor = AnchorStyles.Left };
					r.Extra.Click += delegate { PickColour(text); };
					return text;
				}

				case LightmapOptionType.Choice:
				{
					ComboBox combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160, Anchor = AnchorStyles.Left };
					if(o.Id == "preset") foreach(LightmapQualityPreset p in Enum.GetValues(typeof(LightmapQualityPreset))) combo.Items.Add(p);
					else if(o.Id == "texturesize") foreach(int size in LightmapBakeSettings.TEXTURE_SIZES) combo.Items.Add(size);
					else if(o.Id == "autobake")
					{
						combo.Items.AddRange(LightmapBakeMapSettings.AUTOBAKE_LABELS);
						tips.SetToolTip(combo, "Rebakes a map that has a bake when a save can no longer write it, or (On Save) when the saved bake is below the map's quality, " +
							"then saves or tests. A failed or cancelled auto-bake isn't retried until the next bake.");
					}
					combo.SelectedIndexChanged += delegate { if(combo.SelectedItem != null) Changed(o, combo.SelectedItem); };
					return combo;
				}

				default:
					throw new ArgumentException("No control for option " + o.Id);
			}
		}

		private static ListView BuildEmissiveList()
		{
			ListView list = new ListView { View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, HeaderStyle = ColumnHeaderStyle.Nonclickable };
			foreach(string column in new[] { "Texture", "Surfaces", "Colour", "Intensity", "Distance", "Defined in", "Used by map" }) list.Columns.Add(column);

			EmissiveTable table = General.Map.Data.EmissiveTable;
			HashSet<EmitdefsEntry> used = General.Map.EmissiveEntriesUsed();
			foreach(EmissiveItem item in table.Items)
			{
				if(item.FromAnimation) continue;
				string colour = item.Color.ToString("x6", CultureInfo.InvariantCulture);
				if(item.Entry.Color == EmitdefsEntry.AUTO_COLOR) colour = "auto (" + colour + ")";
				list.Items.Add(new ListViewItem(new[]
				{
					table.ImageName(item),
					(item.Kind == EmissiveSurface.Walls ? "walls" : "flats"),
					colour,
					item.Intensity.ToString("0.##", CultureInfo.InvariantCulture),
					item.Distance.ToString("0.##", CultureInfo.InvariantCulture),
					Path.GetFileName(item.Entry.Source) + ":" + item.Entry.Line,
					(used.Contains(item.Entry) ? "yes" : ""),
				}));
			}
			if(list.Items.Count == 0) list.Items.Add(new ListViewItem(new[] { "(no EMITDEFS entries are loaded)" }));
			list.AutoResizeColumns(ColumnHeaderAutoResizeStyle.HeaderSize);
			return list;
		}

		#endregion

		#region ================== Values

		// Puts the owner's current values into the controls without treating them as edits
		public void Load()
		{
			loading = true;
			try
			{
				foreach(Row r in rows) SetControl(r, valueof(r.Option));
			}
			finally { loading = false; }
		}

		private static void SetControl(Row r, object value)
		{
			if(r.Control is CheckBox) ((CheckBox)r.Control).Checked = (bool)value;
			else if(r.Control is NumericUpDown)
			{
				NumericUpDown number = (NumericUpDown)r.Control;
				decimal v = (decimal)Convert.ToDouble(value, CultureInfo.InvariantCulture);
				number.Value = Math.Max(number.Minimum, Math.Min(number.Maximum, v));
			}
			else if(r.Control is ComboBox) ((ComboBox)r.Control).SelectedItem = value;
			else if(r.Control is TextBox) ((TextBox)r.Control).Text = (value as string) ?? string.Empty;
		}

		private void Changed(LightmapBakeOption o, object value)
		{
			if(!loading) changed(o, value);
		}

		// A number typed into a spin box only reaches ValueChanged when it loses focus, which Mono
		// doesn't do before a button's Click
		public void CommitTypedNumbers()
		{
			foreach(Row r in rows)
			{
				NumericUpDown number = r.Control as NumericUpDown;
				decimal typed;
				if(number == null || !number.Enabled || !decimal.TryParse(number.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out typed)) continue;
				typed = Math.Max(number.Minimum, Math.Min(number.Maximum, Math.Round(typed, number.DecimalPlaces)));
				if(typed != number.Value) number.Value = typed;
			}
		}

		#endregion

		#region ================== Availability

		// Greys out what the baker can't do; the map's own values stay visible. lighting is the edited bake lighting.
		public void UpdateAvailability(LightmapBakerFeatures features, bool probing, LightmapLighting lighting)
		{
			foreach(Row r in rows)
			{
				LightmapBakeOption o = r.Option;
				string feature = o.Feature;
				string tip = null, note = null;
				bool available = o.Available(features);

				if(o.Id == "sun")
				{
					feature = LightmapBakeOptions.FEATURE_SUNINTENSITY;
					available = features.Has(feature);
					if(!available && (bool)lighting[o.Id]) tip = NeedsFork(feature, "Stock ZDRay always bakes a sun. Turning it off needs");
				}
				else if(o.Id == "sunintensity" && available && !(bool)lighting["sun"])
				{
					r.Available = false;
					ApplyEnabled(r);
					r.Note.Visible = false;
					tips.SetToolTip(r.Control, null);
					if(r.Label != null) tips.SetToolTip(r.Label, null);
					continue;
				}
				else if(o.Id == "bouncesamples" && available && !features.Has("bounce") && !features.Has("surfacelights"))
				{
					note = "no effect yet";
					tip = "Bounce samples only matter once the baker bounces light (a ZDRay build with bounce or surfacelights).";
				}

				if(!available)
				{
					note = (probing ? "checking baker..." : "needs ZDRay fork");
					if(tip == null) tip = NeedsFork(feature);
				}

				r.Available = available;
				ApplyEnabled(r);
				r.Note.Text = note ?? string.Empty;
				r.Note.Visible = (note != null);
				tips.SetToolTip(r.Note, tip);
				tips.SetToolTip(r.Control, tip ?? r.Tip);
				if(r.Label != null) tips.SetToolTip(r.Label, tip ?? r.Tip);
			}
		}

		private void ApplyEnabled(Row r)
		{
			r.Control.Enabled = r.Available && !busy;
			if(r.Extra != null) r.Extra.Enabled = r.Available && !busy;
		}

		private static string NeedsFork(string feature, string lead = "Needs")
		{
			return lead + " the ZDRay fork (a build with " + feature + "): pick one in the Baker list, or get it with the link there.";
		}

		#endregion

		#region ================== Pickers

		private void PickColour(TextBox text)
		{
			using(ColorDialog dialog = new ColorDialog { FullOpen = true })
			{
				string colour = LightmapLighting.NormalizeColour(text.Text);
				if(colour != null) dialog.Color = Color.FromArgb(int.Parse(colour, NumberStyles.HexNumber, CultureInfo.InvariantCulture) | unchecked((int)0xFF000000));
				if(dialog.ShowDialog(owner) == DialogResult.OK)
					text.Text = (dialog.Color.ToArgb() & 0xFFFFFF).ToString("x6", CultureInfo.InvariantCulture);
			}
		}

		#endregion
	}
}
