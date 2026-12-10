#region ================== Namespaces

using System.Collections.Generic;
using System.Drawing;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// One interface theme's colors. Built from literals only: UITheme reads this class, never the reverse.
	public sealed class UIPalette
	{
		#region ================== Palettes

		public static readonly UIPalette Dark = new UIPalette(UIThemeKind.Dark, "dark", "Dark", true,
			new Dictionary<KnownColor, Color>
			{
				{ KnownColor.Control, Color.FromArgb(0x2D, 0x2D, 0x30) },
				{ KnownColor.ButtonFace, Color.FromArgb(0x2D, 0x2D, 0x30) },
				{ KnownColor.Menu, Color.FromArgb(0x2D, 0x2D, 0x30) },
				{ KnownColor.MenuBar, Color.FromArgb(0x2D, 0x2D, 0x30) },
				{ KnownColor.ControlText, Color.FromArgb(0xF1, 0xF1, 0xF1) },
				{ KnownColor.MenuText, Color.FromArgb(0xF1, 0xF1, 0xF1) },
				{ KnownColor.Window, Color.FromArgb(0x1E, 0x1E, 0x1E) },
				{ KnownColor.WindowText, Color.FromArgb(0xDC, 0xDC, 0xDC) },
				{ KnownColor.AppWorkspace, Color.FromArgb(0x25, 0x25, 0x26) },
				{ KnownColor.GrayText, Color.FromArgb(0x8C, 0x8C, 0x8C) },
				{ KnownColor.ControlLight, Color.FromArgb(0x3F, 0x3F, 0x46) },
				{ KnownColor.ControlLightLight, Color.FromArgb(0x50, 0x50, 0x58) },
				{ KnownColor.ButtonHighlight, Color.FromArgb(0x50, 0x50, 0x58) },
				{ KnownColor.ControlDark, Color.FromArgb(0x82, 0x82, 0x82) },
				{ KnownColor.ButtonShadow, Color.FromArgb(0x82, 0x82, 0x82) },
				{ KnownColor.ControlDarkDark, Color.FromArgb(0x6E, 0x6E, 0x6E) },
				{ KnownColor.Highlight, Color.FromArgb(0x26, 0x4F, 0x78) },
				{ KnownColor.MenuHighlight, Color.FromArgb(0x26, 0x4F, 0x78) },
				{ KnownColor.HighlightText, Color.FromArgb(0xFF, 0xFF, 0xFF) },
				{ KnownColor.HotTrack, Color.FromArgb(0x4E, 0xA6, 0xEA) },
				{ KnownColor.Info, Color.FromArgb(0x3C, 0x3C, 0x3C) },
				{ KnownColor.InfoText, Color.FromArgb(0xF1, 0xF1, 0xF1) },
				{ KnownColor.ScrollBar, Color.FromArgb(0x25, 0x25, 0x26) },
				{ KnownColor.ActiveBorder, Color.FromArgb(0x3F, 0x3F, 0x46) },
				{ KnownColor.InactiveBorder, Color.FromArgb(0x3F, 0x3F, 0x46) },
				{ KnownColor.WindowFrame, Color.FromArgb(0x3F, 0x3F, 0x46) },
				{ KnownColor.ActiveCaption, Color.FromArgb(0x2D, 0x2D, 0x30) },
				{ KnownColor.InactiveCaption, Color.FromArgb(0x2D, 0x2D, 0x30) },
				{ KnownColor.ActiveCaptionText, Color.FromArgb(0xF1, 0xF1, 0xF1) },
				{ KnownColor.InactiveCaptionText, Color.FromArgb(0xF1, 0xF1, 0xF1) },
			})
		{
			DropDown = Color.FromArgb(0x1B, 0x1B, 0x1C),
			Border = Color.FromArgb(0x3F, 0x3F, 0x46),
			Selected = Color.FromArgb(0x3E, 0x3E, 0x40),
			Checked = Color.FromArgb(0x1F, 0x3D, 0x5C),
			CheckedBorder = Color.FromArgb(0x3F, 0x6E, 0x9A),
			WarningText = Color.FromArgb(0xF4, 0x87, 0x71),
			Accent = Color.FromArgb(0x00, 0x7A, 0xCC),
			SuccessText = Color.FromArgb(0x7E, 0xC8, 0x7E),
			CautionText = Color.FromArgb(0xE5, 0xA0, 0x4B),
			SpecialText = Color.FromArgb(0xD6, 0x9A, 0xD6),
			NamedArgBack = Color.FromArgb(0x1E, 0x3A, 0x24),
			IntArgBack = Color.FromArgb(0x3D, 0x35, 0x19),
			PositiveButton = Color.FromArgb(0x2E, 0x5A, 0x2E),
			NegativeButton = Color.FromArgb(0x22, 0x44, 0x6A),
		};

		public static readonly UIPalette Graphite = new UIPalette(UIThemeKind.Graphite, "graphite", "Graphite", true,
			new Dictionary<KnownColor, Color>
			{
				{ KnownColor.Control, Color.FromArgb(0x3A, 0x3D, 0x40) },
				{ KnownColor.ButtonFace, Color.FromArgb(0x3A, 0x3D, 0x40) },
				{ KnownColor.Menu, Color.FromArgb(0x3A, 0x3D, 0x40) },
				{ KnownColor.MenuBar, Color.FromArgb(0x3A, 0x3D, 0x40) },
				{ KnownColor.ControlText, Color.FromArgb(0xE0, 0xE0, 0xE0) },
				{ KnownColor.MenuText, Color.FromArgb(0xE0, 0xE0, 0xE0) },
				{ KnownColor.Window, Color.FromArgb(0x2C, 0x2E, 0x30) },
				{ KnownColor.WindowText, Color.FromArgb(0xD4, 0xD4, 0xD4) },
				{ KnownColor.AppWorkspace, Color.FromArgb(0x32, 0x34, 0x37) },
				{ KnownColor.GrayText, Color.FromArgb(0x95, 0x95, 0x95) },
				{ KnownColor.ControlLight, Color.FromArgb(0x50, 0x54, 0x5A) },
				{ KnownColor.ControlLightLight, Color.FromArgb(0x5E, 0x62, 0x68) },
				{ KnownColor.ButtonHighlight, Color.FromArgb(0x5E, 0x62, 0x68) },
				{ KnownColor.ControlDark, Color.FromArgb(0x9E, 0x9E, 0x9E) },
				{ KnownColor.ButtonShadow, Color.FromArgb(0x9E, 0x9E, 0x9E) },
				{ KnownColor.ControlDarkDark, Color.FromArgb(0x8E, 0x8E, 0x8E) },
				{ KnownColor.Highlight, Color.FromArgb(0x2F, 0x5D, 0x8A) },
				{ KnownColor.MenuHighlight, Color.FromArgb(0x2F, 0x5D, 0x8A) },
				{ KnownColor.HighlightText, Color.FromArgb(0xFF, 0xFF, 0xFF) },
				{ KnownColor.HotTrack, Color.FromArgb(0x4E, 0xA6, 0xEA) },
				{ KnownColor.Info, Color.FromArgb(0x45, 0x48, 0x4B) },
				{ KnownColor.InfoText, Color.FromArgb(0xE0, 0xE0, 0xE0) },
				{ KnownColor.ScrollBar, Color.FromArgb(0x32, 0x34, 0x37) },
				{ KnownColor.ActiveBorder, Color.FromArgb(0x50, 0x54, 0x5A) },
				{ KnownColor.InactiveBorder, Color.FromArgb(0x50, 0x54, 0x5A) },
				{ KnownColor.WindowFrame, Color.FromArgb(0x50, 0x54, 0x5A) },
				{ KnownColor.ActiveCaption, Color.FromArgb(0x3A, 0x3D, 0x40) },
				{ KnownColor.InactiveCaption, Color.FromArgb(0x3A, 0x3D, 0x40) },
				{ KnownColor.ActiveCaptionText, Color.FromArgb(0xE0, 0xE0, 0xE0) },
				{ KnownColor.InactiveCaptionText, Color.FromArgb(0xE0, 0xE0, 0xE0) },
			})
		{
			DropDown = Color.FromArgb(0x2C, 0x2E, 0x30),
			Border = Color.FromArgb(0x50, 0x54, 0x5A),
			Selected = Color.FromArgb(0x4A, 0x4E, 0x52),
			Checked = Color.FromArgb(0x2A, 0x48, 0x66),
			CheckedBorder = Color.FromArgb(0x4A, 0x7B, 0xAA),
			WarningText = Color.FromArgb(0xF8, 0x9A, 0x88),
			Accent = Color.FromArgb(0x00, 0x7A, 0xCC),
			SuccessText = Color.FromArgb(0x7E, 0xC8, 0x7E),
			CautionText = Color.FromArgb(0xE5, 0xA0, 0x4B),
			SpecialText = Color.FromArgb(0xD6, 0x9A, 0xD6),
			NamedArgBack = Color.FromArgb(0x1E, 0x3A, 0x24),
			IntArgBack = Color.FromArgb(0x3D, 0x35, 0x19),
			PositiveButton = Color.FromArgb(0x2E, 0x5A, 0x2E),
			NegativeButton = Color.FromArgb(0x22, 0x44, 0x6A),
		};

		public static readonly UIPalette Slate = new UIPalette(UIThemeKind.Slate, "slate", "Slate", true,
			new Dictionary<KnownColor, Color>
			{
				{ KnownColor.Control, Color.FromArgb(0x50, 0x53, 0x57) },
				{ KnownColor.ButtonFace, Color.FromArgb(0x50, 0x53, 0x57) },
				{ KnownColor.Menu, Color.FromArgb(0x50, 0x53, 0x57) },
				{ KnownColor.MenuBar, Color.FromArgb(0x50, 0x53, 0x57) },
				{ KnownColor.ControlText, Color.FromArgb(0xF2, 0xF2, 0xF2) },
				{ KnownColor.MenuText, Color.FromArgb(0xF2, 0xF2, 0xF2) },
				{ KnownColor.Window, Color.FromArgb(0x43, 0x46, 0x4A) },
				{ KnownColor.WindowText, Color.FromArgb(0xED, 0xED, 0xED) },
				{ KnownColor.AppWorkspace, Color.FromArgb(0x48, 0x4B, 0x4F) },
				{ KnownColor.GrayText, Color.FromArgb(0xB0, 0xB0, 0xB0) },
				{ KnownColor.ControlLight, Color.FromArgb(0x6A, 0x6E, 0x73) },
				{ KnownColor.ControlLightLight, Color.FromArgb(0x7A, 0x7E, 0x83) },
				{ KnownColor.ButtonHighlight, Color.FromArgb(0x7A, 0x7E, 0x83) },
				{ KnownColor.ControlDark, Color.FromArgb(0xC2, 0xC2, 0xC2) },
				{ KnownColor.ButtonShadow, Color.FromArgb(0xC2, 0xC2, 0xC2) },
				{ KnownColor.ControlDarkDark, Color.FromArgb(0xB4, 0xB4, 0xB4) },
				{ KnownColor.Highlight, Color.FromArgb(0x3A, 0x6E, 0xA5) },
				{ KnownColor.MenuHighlight, Color.FromArgb(0x3A, 0x6E, 0xA5) },
				{ KnownColor.HighlightText, Color.FromArgb(0xFF, 0xFF, 0xFF) },
				{ KnownColor.HotTrack, Color.FromArgb(0x8C, 0xC4, 0xF0) },
				{ KnownColor.Info, Color.FromArgb(0x5C, 0x60, 0x64) },
				{ KnownColor.InfoText, Color.FromArgb(0xF2, 0xF2, 0xF2) },
				{ KnownColor.ScrollBar, Color.FromArgb(0x48, 0x4B, 0x4F) },
				{ KnownColor.ActiveBorder, Color.FromArgb(0x6A, 0x6E, 0x73) },
				{ KnownColor.InactiveBorder, Color.FromArgb(0x6A, 0x6E, 0x73) },
				{ KnownColor.WindowFrame, Color.FromArgb(0x6A, 0x6E, 0x73) },
				{ KnownColor.ActiveCaption, Color.FromArgb(0x50, 0x53, 0x57) },
				{ KnownColor.InactiveCaption, Color.FromArgb(0x50, 0x53, 0x57) },
				{ KnownColor.ActiveCaptionText, Color.FromArgb(0xF2, 0xF2, 0xF2) },
				{ KnownColor.InactiveCaptionText, Color.FromArgb(0xF2, 0xF2, 0xF2) },
			})
		{
			DropDown = Color.FromArgb(0x43, 0x46, 0x4A),
			Border = Color.FromArgb(0x6A, 0x6E, 0x73),
			Selected = Color.FromArgb(0x5F, 0x63, 0x68),
			Checked = Color.FromArgb(0x3A, 0x58, 0x78),
			CheckedBorder = Color.FromArgb(0x5A, 0x8A, 0xBA),
			WarningText = Color.FromArgb(0xFF, 0xB4, 0xA3),
			Accent = Color.FromArgb(0x00, 0x7A, 0xCC),
			SuccessText = Color.FromArgb(0x7E, 0xC8, 0x7E),
			CautionText = Color.FromArgb(0xF0, 0xBA, 0x70),
			SpecialText = Color.FromArgb(0xE8, 0xB4, 0xE8),
			NamedArgBack = Color.FromArgb(0x1E, 0x3A, 0x24),
			IntArgBack = Color.FromArgb(0x3D, 0x35, 0x19),
			PositiveButton = Color.FromArgb(0x2E, 0x5A, 0x2E),
			NegativeButton = Color.FromArgb(0x22, 0x44, 0x6A),
		};

		private static readonly UIPalette[] all = { Dark, Graphite, Slate };

		#endregion

		#region ================== Properties

		public UIThemeKind Kind { get; private set; }
		// The uitheme setting value
		public string Id { get; private set; }
		public string DisplayName { get; private set; }
		// Light text on dark surfaces
		public bool DarkBase { get; private set; }
		// The system color remap. ControlDark and ControlDarkDark sit lighter than Control: Mono draws disabled text
		// in their midpoint. The caption colors reach only Mono's own MDI and tool-window captions.
		public IReadOnlyDictionary<KnownColor, Color> Colors { get; private set; }

		// Menus, toolbars and status bars (the bar itself is Control, pressed items Highlight)
		public Color DropDown { get; private set; }
		public Color Border { get; private set; }
		public Color Selected { get; private set; }
		public Color Checked { get; private set; }
		public Color CheckedBorder { get; private set; }

		// Warning and error text (DarkRed or Red in the light theme)
		public Color WarningText { get; private set; }
		// Fill under HighlightText where HotTrack is too light for it
		public Color Accent { get; private set; }
		public Color SuccessText { get; private set; }
		public Color CautionText { get; private set; }
		public Color SpecialText { get; private set; }
		// Action argument field tints
		public Color NamedArgBack { get; private set; }
		public Color IntArgBack { get; private set; }
		public Color PositiveButton { get; private set; }
		public Color NegativeButton { get; private set; }

		public static IEnumerable<UIPalette> All { get { return all; } }

		#endregion

		#region ================== Constructor / Methods

		private UIPalette(UIThemeKind kind, string id, string displayname, bool darkbase, Dictionary<KnownColor, Color> colors)
		{
			Kind = kind;
			Id = id;
			DisplayName = displayname;
			DarkBase = darkbase;
			Colors = colors;
		}

		// Null for Light and System
		public static UIPalette For(UIThemeKind kind)
		{
			foreach(UIPalette p in all) if(p.Kind == kind) return p;
			return null;
		}

		// Null for an unknown id
		public static UIPalette ForId(string id)
		{
			foreach(UIPalette p in all) if(string.Equals(p.Id, id, System.StringComparison.OrdinalIgnoreCase)) return p;
			return null;
		}

		#endregion
	}
}
