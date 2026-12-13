#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Controls;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	internal enum DarkControlKind
	{
		Other,
		// Not walked, children included: the map view and the script editor color themselves (Preferences)
		Skipped,
		Form,
		Button,
		CheckBox,
		RadioButton,
		Label,
		GroupBox,
		TextBox,
		RichTextBox,
		ListBox,
		TreeView,
		ListView,
		ScrollBar,
		ScrollableContainer,
		NumericUpDown,
		UpDownButtons,
		ComboBox,
		TabControl,
		TabPage,
		DataGridView,
		ToolStrip,
	}

	// What the rules need to know about a control
	internal struct DarkControlInfo
	{
		public DarkControlKind Kind;
		public Color BackColor;
		public Color ForeColor;
		public FlatStyle FlatStyle;
		public Appearance Appearance;
		public ComboBoxStyle DropDownStyle;
		public bool Multiline;
		public bool AutoScroll;
		public bool OwnerDraw;
	}

	internal sealed class DarkControlChanges
	{
		public Color? BackColor;
		public Color? ForeColor;
		public FlatStyle? FlatStyle;
		public bool NoVisualStyleBackColor;
		public Color? FlatBorder;
		// Applied on every handle creation
		public string WindowTheme;
		public bool Titlebar;
		public bool OwnerDrawTabs;
		// INativeTheming.SubclassForDark: the parts Windows draws itself (tab strip, list header, sunken borders)
		public bool Subclass;
		// A visual-style group box draws its caption in the theme's color unless ForeColor is set on it
		public bool PinForeColor;
		public bool DarkGrid;
		// The change only reaches a handle created after it
		public bool NeedsNewHandle;
	}

	// Pure decisions for the Windows dark walker, testable without creating controls
	internal static class DarkControlRules
	{
		public const string EXPLORER_THEME = "DarkMode_Explorer";
		public const string COMBOBOX_THEME = "DarkMode_CFD";
		public const string HEADER_THEME = "DarkMode_ItemsView";

		// A system color's palette value; null for named, transparent, ARGB and unpaletted system colors
		public static Color? Convert(Color c, UIPalette palette)
		{
			if(!c.IsSystemColor) return null;
			Color themed;
			return palette.Colors.TryGetValue(c.ToKnownColor(), out themed) ? themed : (Color?)null;
		}

		// The empty grid area defaults to AppWorkspace on .NET Framework and ControlDark on .NET 8, a light grey in the palette
		public static Color? ConvertGridBackground(Color c, UIPalette palette)
		{
			if(c.IsSystemColor && c.ToKnownColor() == KnownColor.ControlDark) return palette.Colors[KnownColor.AppWorkspace];
			return Convert(c, palette);
		}

		// palette: null leaves the control alone
		public static DarkControlChanges Decide(DarkControlInfo info, UIPalette palette)
		{
			DarkControlChanges ch = new DarkControlChanges();
			if(palette == null || info.Kind == DarkControlKind.Skipped) return ch;

			ch.BackColor = Convert(info.BackColor, palette);
			ch.ForeColor = Convert(info.ForeColor, palette);
			// Their sunken border is drawn by Windows in light system colors, owner drawn or not
			switch(info.Kind)
			{
				case DarkControlKind.TextBox:
				case DarkControlKind.RichTextBox:
				case DarkControlKind.ListBox:
				case DarkControlKind.NumericUpDown:
					ch.Subclass = true;
					break;
			}
			// Windows still draws an owner-drawn drop list's frame and button; only the item is the control's
			if(info.Kind == DarkControlKind.ComboBox && info.DropDownStyle == ComboBoxStyle.DropDownList) ch.WindowTheme = COMBOBOX_THEME;
			if(info.OwnerDraw) return ch;

			switch(info.Kind)
			{
				case DarkControlKind.Form:
					ch.Titlebar = true;
					break;

				case DarkControlKind.Button:
					FlatButton(info, ch, palette);
					break;

				case DarkControlKind.CheckBox:
				case DarkControlKind.RadioButton:
					if(info.Appearance == Appearance.Button) FlatButton(info, ch, palette);
					else LeaveSystemStyle(info, ch);
					break;

				// FlatStyle.System draws through Windows, which ignores ForeColor
				case DarkControlKind.Label:
					LeaveSystemStyle(info, ch);
					break;

				case DarkControlKind.GroupBox:
					LeaveSystemStyle(info, ch);
					ch.PinForeColor = true;
					break;

				case DarkControlKind.TextBox:
					if(info.Multiline) ch.WindowTheme = EXPLORER_THEME;
					break;

				case DarkControlKind.ListView:
					ch.WindowTheme = EXPLORER_THEME;
					ch.Subclass = true;
					break;

				case DarkControlKind.RichTextBox:
				case DarkControlKind.ListBox:
				case DarkControlKind.TreeView:
				case DarkControlKind.ScrollBar:
				case DarkControlKind.UpDownButtons:
					ch.WindowTheme = EXPLORER_THEME;
					break;

				case DarkControlKind.ScrollableContainer:
					if(info.AutoScroll) ch.WindowTheme = EXPLORER_THEME;
					break;

				case DarkControlKind.ComboBox:
					if(info.DropDownStyle != ComboBoxStyle.DropDownList && info.FlatStyle != FlatStyle.Flat)
					{
						ch.FlatStyle = FlatStyle.Flat;
						ch.NeedsNewHandle = info.FlatStyle == FlatStyle.System;
					}
					break;

				case DarkControlKind.TabControl:
					ch.OwnerDrawTabs = true;
					ch.Subclass = true;
					ch.NeedsNewHandle = true;
					break;

				case DarkControlKind.TabPage:
					ch.NoVisualStyleBackColor = true;
					break;

				case DarkControlKind.DataGridView:
					ch.DarkGrid = true;
					break;
			}
			return ch;
		}

		private static void FlatButton(DarkControlInfo info, DarkControlChanges ch, UIPalette palette)
		{
			if(info.FlatStyle != FlatStyle.Standard && info.FlatStyle != FlatStyle.System) return;
			ch.FlatStyle = FlatStyle.Flat;
			ch.NoVisualStyleBackColor = true;
			ch.FlatBorder = palette.Colors[KnownColor.ControlLight];
			ch.NeedsNewHandle = info.FlatStyle == FlatStyle.System;
		}

		private static void LeaveSystemStyle(DarkControlInfo info, DarkControlChanges ch)
		{
			if(info.FlatStyle != FlatStyle.System) return;
			ch.FlatStyle = FlatStyle.Standard;
			ch.NeedsNewHandle = true;
		}
	}

	// Gives a form's native controls concrete palette colors and dark themes, and keeps them so as code changes them
	internal sealed class DarkControlWalker
	{
		private sealed class Walked { }

		private static readonly MethodInfo recreatehandle = typeof(Control).GetMethod("RecreateHandle", BindingFlags.NonPublic | BindingFlags.Instance);
		// A UserPaint tab control (the script editor's) paints its own tabs
		private static readonly MethodInfo getstyle = typeof(Control).GetMethod("GetStyle", BindingFlags.NonPublic | BindingFlags.Instance);

		private readonly INativeTheming native;
		private readonly int titlebarattribute;
		private readonly UIPalette palette;
		private readonly DarkTabs tabs;
		private readonly ConditionalWeakTable<Control, Walked> walked = new ConditionalWeakTable<Control, Walked>();

		public DarkControlWalker(INativeTheming native, int titlebarattribute, UIPalette palette)
		{
			this.native = native;
			this.titlebarattribute = titlebarattribute;
			this.palette = palette;
			tabs = new DarkTabs(palette);
		}

		public bool IsWalked(Control c)
		{
			Walked w;
			return walked.TryGetValue(c, out w);
		}

		// creating: the window being created when this runs (the CBT hook's), which misses changes needing a new handle
		public void Theme(Control c, IntPtr creating)
		{
			if(c == null || IsWalked(c)) return;
			walked.Add(c, new Walked());

			DarkControlInfo info = Describe(c);
			DarkControlChanges ch = DarkControlRules.Decide(info, palette);
			if(info.Kind == DarkControlKind.Skipped) return;

			if(ch.BackColor.HasValue) c.BackColor = ch.BackColor.Value;
			if(ch.ForeColor.HasValue) c.ForeColor = ch.ForeColor.Value;
			// Setting the inherited value stores it on the control
			else if(ch.PinForeColor) c.ForeColor = c.ForeColor;
			c.BackColorChanged += OnBackColorChanged;
			c.ForeColorChanged += OnForeColorChanged;

			if(ch.FlatStyle.HasValue) SetFlatStyle(c, ch.FlatStyle.Value);
			if(ch.NoVisualStyleBackColor)
			{
				if(c is ButtonBase) ((ButtonBase)c).UseVisualStyleBackColor = false;
				else if(c is TabPage) ((TabPage)c).UseVisualStyleBackColor = false;
				// A visual-style TabPage read Transparent; now it reads its TabControl's system color, with no change event
				OnBackColorChanged(c, EventArgs.Empty);
			}
			if(c is TextBoxBase) ((TextBoxBase)c).ReadOnlyChanged += OnReadOnlyChanged;
			if(ch.FlatBorder.HasValue && c is ButtonBase) ((ButtonBase)c).FlatAppearance.BorderColor = ch.FlatBorder.Value;
			if(ch.OwnerDrawTabs)
			{
				TabControl tabcontrol = (TabControl)c;
				tabcontrol.DrawMode = TabDrawMode.OwnerDrawFixed;
				tabcontrol.DrawItem += OnDrawTab;
			}
			if(ch.DarkGrid) DarkenGrid((DataGridView)c);

			if(ch.WindowTheme != null || ch.Titlebar || ch.Subclass)
			{
				if(c.IsHandleCreated) OnHandle(c, ch);
				c.HandleCreated += (s, e) => OnHandle(c, ch);
			}
			if(ch.NeedsNewHandle && !c.IsHandleCreated && creating != IntPtr.Zero)
			{
				EventHandler check = null;
				check = (s, e) =>
				{
					c.HandleCreated -= check;
					if(c.Handle == creating) c.BeginInvoke(new Action(() => recreatehandle.Invoke(c, null)));
				};
				c.HandleCreated += check;
			}

			c.ControlAdded += OnControlAdded;
			if(c is ToolStrip)
			{
				ToolStrip strip = (ToolStrip)c;
				foreach(ToolStripItem item in strip.Items) ThemeHosted(item);
				strip.ItemAdded += OnToolStripItemAdded;
			}

			foreach(Control child in c.Controls) Theme(child, creating);
		}

		private void OnHandle(Control c, DarkControlChanges ch)
		{
			if(ch.WindowTheme != null) native.SetWindowTheme(c.Handle, ch.WindowTheme);
			if(ch.Titlebar)
			{
				native.AllowDarkForWindow(c.Handle);
				native.SetTitlebarDark(c.Handle, titlebarattribute);
			}
			if(ch.Subclass) native.SubclassForDark(c);
		}

		private static DarkControlInfo Describe(Control c)
		{
			DarkControlInfo info = new DarkControlInfo { Kind = Classify(c), BackColor = c.BackColor, ForeColor = c.ForeColor };
			if(c is ButtonBase)
			{
				info.FlatStyle = ((ButtonBase)c).FlatStyle;
				if(c is CheckBox) info.Appearance = ((CheckBox)c).Appearance;
				else if(c is RadioButton) info.Appearance = ((RadioButton)c).Appearance;
			}
			else if(c is Label) info.FlatStyle = ((Label)c).FlatStyle;
			else if(c is GroupBox) info.FlatStyle = ((GroupBox)c).FlatStyle;
			else if(c is ComboBox)
			{
				ComboBox combo = (ComboBox)c;
				info.FlatStyle = combo.FlatStyle;
				info.DropDownStyle = combo.DropDownStyle;
				info.OwnerDraw = combo.DrawMode != DrawMode.Normal;
			}
			if(c is TextBoxBase) info.Multiline = ((TextBoxBase)c).Multiline;
			if(c is ScrollableControl) info.AutoScroll = ((ScrollableControl)c).AutoScroll;
			if(c is ListView) info.OwnerDraw = ((ListView)c).OwnerDraw;
			else if(c is ListBox) info.OwnerDraw = ((ListBox)c).DrawMode != DrawMode.Normal;
			else if(c is TreeView) info.OwnerDraw = ((TreeView)c).DrawMode != TreeViewDrawMode.Normal;
			else if(c is TabControl) info.OwnerDraw = ((TabControl)c).DrawMode != TabDrawMode.Normal || (bool)getstyle.Invoke(c, new object[] { ControlStyles.UserPaint });
			return info;
		}

		private static DarkControlKind Classify(Control c)
		{
			// The script editor is ScintillaNET's, which the Mono build doesn't reference
			if(c is RenderTargetControl || c.GetType().Namespace == "ScintillaNET") return DarkControlKind.Skipped;
			if(c is Form) return DarkControlKind.Form;
			if(c is CheckBox) return DarkControlKind.CheckBox;
			if(c is RadioButton) return DarkControlKind.RadioButton;
			if(c is ButtonBase) return DarkControlKind.Button;
			if(c is Label) return DarkControlKind.Label;
			if(c is GroupBox) return DarkControlKind.GroupBox;
			if(c is RichTextBox) return DarkControlKind.RichTextBox;
			if(c is TextBoxBase) return DarkControlKind.TextBox;
			if(c is ListBox) return DarkControlKind.ListBox;
			if(c is TreeView) return DarkControlKind.TreeView;
			if(c is ListView) return DarkControlKind.ListView;
			if(c is ScrollBar) return DarkControlKind.ScrollBar;
			if(c is NumericUpDown) return DarkControlKind.NumericUpDown;
			if(c.GetType().Name == "UpDownButtons") return DarkControlKind.UpDownButtons;
			if(c is ComboBox) return DarkControlKind.ComboBox;
			if(c is TabControl) return DarkControlKind.TabControl;
			if(c is TabPage) return DarkControlKind.TabPage;
			if(c is DataGridView) return DarkControlKind.DataGridView;
			if(c is ToolStrip) return DarkControlKind.ToolStrip;
			if(c is ScrollableControl) return DarkControlKind.ScrollableContainer;
			return DarkControlKind.Other;
		}

		private static void SetFlatStyle(Control c, FlatStyle style)
		{
			if(c is ButtonBase) ((ButtonBase)c).FlatStyle = style;
			else if(c is Label) ((Label)c).FlatStyle = style;
			else if(c is GroupBox) ((GroupBox)c).FlatStyle = style;
			else if(c is ComboBox) ((ComboBox)c).FlatStyle = style;
		}

		private void DarkenGrid(DataGridView grid)
		{
			Color? c = DarkControlRules.ConvertGridBackground(grid.BackgroundColor, palette);
			if(c.HasValue) grid.BackgroundColor = c.Value;
			c = DarkControlRules.Convert(grid.GridColor, palette);
			if(c.HasValue) grid.GridColor = c.Value;
			grid.EnableHeadersVisualStyles = false;
			foreach(DataGridViewCellStyle style in new[] { grid.DefaultCellStyle, grid.ColumnHeadersDefaultCellStyle, grid.RowHeadersDefaultCellStyle })
			{
				c = DarkControlRules.Convert(style.BackColor, palette);
				if(c.HasValue) style.BackColor = c.Value;
				c = DarkControlRules.Convert(style.ForeColor, palette);
				if(c.HasValue) style.ForeColor = c.Value;
				c = DarkControlRules.Convert(style.SelectionBackColor, palette);
				if(c.HasValue) style.SelectionBackColor = c.Value;
				c = DarkControlRules.Convert(style.SelectionForeColor, palette);
				if(c.HasValue) style.SelectionForeColor = c.Value;
			}
		}

		// The converted value is no system color, so setting it doesn't come back here
		private void OnBackColorChanged(object sender, EventArgs e)
		{
			Control c = (Control)sender;
			Color? themed = DarkControlRules.Convert(c.BackColor, palette);
			if(themed.HasValue) c.BackColor = themed.Value;
		}

		private void OnForeColorChanged(object sender, EventArgs e)
		{
			Control c = (Control)sender;
			Color? themed = DarkControlRules.Convert(c.ForeColor, palette);
			if(themed.HasValue) c.ForeColor = themed.Value;
		}

		// A text box's default background follows ReadOnly (Control or Window), so the converted one must follow too
		private void OnReadOnlyChanged(object sender, EventArgs e)
		{
			TextBoxBase box = (TextBoxBase)sender;
			int back = box.BackColor.ToArgb();
			if(back == palette.Colors[KnownColor.Control].ToArgb() || back == palette.Colors[KnownColor.Window].ToArgb())
				box.ResetBackColor();
		}

		private void OnControlAdded(object sender, ControlEventArgs e)
		{
			Theme(e.Control, IntPtr.Zero);
		}

		private void OnToolStripItemAdded(object sender, ToolStripItemEventArgs e)
		{
			ThemeHosted(e.Item);
		}

		private void ThemeHosted(ToolStripItem item)
		{
			ToolStripControlHost host = item as ToolStripControlHost;
			if(host != null) Theme(host.Control, IntPtr.Zero);
		}

		// Only reached when the strip isn't subclassed (DarkTabStrip paints the whole control)
		private void OnDrawTab(object sender, DrawItemEventArgs e)
		{
			TabControl control = (TabControl)sender;
			if(e.Index < 0 || e.Index >= control.TabPages.Count) return;
			tabs.DrawTab(e.Graphics, control, e.Index, e.Bounds, e.Index == control.SelectedIndex, e.Font);
		}
	}

	// Tab painting in a palette's colors, shared by the owner-draw handler and the subclassed strip.
	// Kept for the process's life by its walker or Win32ThemeNative, as subclassed strips keep using it.
	internal sealed class DarkTabs
	{
		private readonly SolidBrush back;
		private readonly SolidBrush selectedback;
		private readonly Pen frame;
		private readonly Color text;

		public DarkTabs(UIPalette palette)
		{
			back = new SolidBrush(palette.Colors[KnownColor.Control]);
			selectedback = new SolidBrush(palette.Colors[KnownColor.ControlLight]);
			frame = new Pen(palette.Colors[KnownColor.ControlLight]);
			text = palette.Colors[KnownColor.ControlText];
		}

		public void DrawTab(Graphics g, TabControl tabs, int index, Rectangle bounds, bool selected, Font font)
		{
			g.FillRectangle(selected ? selectedback : back, bounds);
			TabPage page = tabs.TabPages[index];
			Rectangle textbounds = bounds;
			ImageList images = tabs.ImageList;
			int image = images == null ? -1 : page.ImageIndex >= 0 ? page.ImageIndex
				: string.IsNullOrEmpty(page.ImageKey) ? -1 : images.Images.IndexOfKey(page.ImageKey);
			if(image >= 0 && image < images.Images.Count)
			{
				Size size = images.ImageSize;
				int x = bounds.X + 4;
				images.Draw(g, x, bounds.Y + (bounds.Height - size.Height) / 2, image);
				textbounds = Rectangle.FromLTRB(x + size.Width + 2, bounds.Y, bounds.Right, bounds.Bottom);
			}
			TextRenderer.DrawText(g, page.Text, font, textbounds, text,
				TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
		}

		// The whole control: strip background, page frame and every tab
		public void DrawControl(Graphics g, TabControl tabs, bool focuscue)
		{
			g.FillRectangle(back, tabs.ClientRectangle);
			Rectangle page = tabs.DisplayRectangle;
			g.DrawRectangle(frame, page.X - 1, page.Y - 1, page.Width + 1, page.Height + 1);
			for(int i = 0; i < tabs.TabCount; i++)
			{
				Rectangle bounds = tabs.GetTabRect(i);
				bool selected = i == tabs.SelectedIndex;
				DrawTab(g, tabs, i, bounds, selected, tabs.Font);
				if(selected && focuscue)
				{
					bounds.Inflate(-3, -3);
					ControlPaint.DrawFocusRectangle(g, bounds, text, selectedback.Color);
				}
			}
		}
	}
}
