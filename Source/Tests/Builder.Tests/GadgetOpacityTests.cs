using System.Drawing;
using System.Reflection;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Windows;

namespace Builder.Tests
{
	// Translucent gadgets: the opacity settings, the backdrop mapping and the faded fills of the ring and the palette cells
	[Collection("GeneralStatics")]
	public class GadgetOpacityTests
	{
		private const BindingFlags Methods = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
		private static readonly Color Under = Color.FromArgb(255, 200, 40, 90);

		private static Configuration Parse(string text)
		{
			Configuration cfg = new Configuration(true);
			Assert.True(cfg.InputConfiguration(text, true));
			return cfg;
		}

		private static string Saved(Configuration cfg)
		{
			string path = Path.Combine(Path.GetTempPath(), "gadget-opacity-" + Guid.NewGuid().ToString("N") + ".cfg");
			try
			{
				Assert.True(cfg.SaveConfiguration(path));
				return File.ReadAllText(path);
			}
			finally { File.Delete(path); }
		}

		private static void AssertBlend(Color top, Color under, int alpha, Color actual)
		{
			Func<int, int, int> mix = (a, b) => (a * alpha + b * (255 - alpha)) / 255;
			Assert.True(Math.Abs(mix(top.R, under.R) - actual.R) <= 2, "R " + actual);
			Assert.True(Math.Abs(mix(top.G, under.G) - actual.G) <= 2, "G " + actual);
			Assert.True(Math.Abs(mix(top.B, under.B) - actual.B) <= 2, "B " + actual);
		}

		private static int Offset(List<KeyValuePair<int, MethodBase>> calls, string name)
		{
			return calls.First(call => call.Value.Name == name).Key;
		}

		[Fact]
		public void OpacitySettingsDefaultSolidClampAndSurviveASave()
		{
			Configuration empty = Parse("currentversion = 1;\n");
			Assert.Equal(100, ProgramConfiguration.ReadGadgetOpacity(empty));
			Assert.Equal(100, ProgramConfiguration.ReadRadialCentreOpacity(empty));
			Assert.Equal(100, new ProgramConfiguration().GadgetOpacity);
			Assert.Equal(100, new ProgramConfiguration().RadialCentreOpacity);

			Configuration cfg = Parse("currentversion = 1;\n");
			ProgramConfiguration.WriteGadgetOpacity(cfg, 45);
			ProgramConfiguration.WriteRadialCentreOpacity(cfg, 0);
			Configuration back = Parse(Saved(cfg));
			Assert.Equal(45, ProgramConfiguration.ReadGadgetOpacity(back));
			Assert.Equal(0, ProgramConfiguration.ReadRadialCentreOpacity(back));

			// Hand-edited values out of range
			Assert.Equal(ProgramConfiguration.GADGET_OPACITY_MIN, ProgramConfiguration.ReadGadgetOpacity(Parse("gadgetopacity = 5;\n")));
			Assert.Equal(100, ProgramConfiguration.ReadGadgetOpacity(Parse("gadgetopacity = 150;\n")));
			Assert.Equal(0, ProgramConfiguration.ReadRadialCentreOpacity(Parse("radialcentreopacity = -1;\n")));
			Assert.Equal(100, ProgramConfiguration.ReadRadialCentreOpacity(Parse("radialcentreopacity = 150;\n")));

			// The real load and save go through these helpers
			var load = TexturePaletteTests.Calls(typeof(ProgramConfiguration).GetMethod("Load", Methods));
			var save = TexturePaletteTests.Calls(typeof(ProgramConfiguration).GetMethod("Save", Methods));
			Assert.Contains(load, call => call.Value.Name == "ReadGadgetOpacity");
			Assert.Contains(load, call => call.Value.Name == "ReadRadialCentreOpacity");
			Assert.Contains(save, call => call.Value.Name == "WriteGadgetOpacity");
			Assert.Contains(save, call => call.Value.Name == "WriteRadialCentreOpacity");
		}

		[Fact]
		public void OpacitySettingsTransferWithPreferences()
		{
			List<SettingsUnit> units = SettingsTransfer.EnumerateUnits(Parse("gadgetopacity = 50;\nradialcentreopacity = 0;\n"));
			Assert.Contains(units, u => u.Path == "gadgetopacity" && u.Group == SettingsGroup.Preferences);
			Assert.Contains(units, u => u.Path == "radialcentreopacity" && u.Group == SettingsGroup.Preferences);
		}

		[Fact]
		public void BackdropMapsTheTargetIntoTheCapture()
		{
			Rectangle captured = new Rectangle(100, 200, 300, 150);
			Assert.Equal(new Rectangle(10, 20, 50, 40), PopupBackdrop.SourceRect(captured, new Rectangle(110, 220, 50, 40)));
			// Partly outside: only the overlap
			Assert.Equal(new Rectangle(0, 130, 30, 20), PopupBackdrop.SourceRect(captured, new Rectangle(70, 330, 60, 60)));
			Assert.Null(PopupBackdrop.SourceRect(captured, new Rectangle(500, 500, 10, 10)));
			Assert.Null(PopupBackdrop.SourceRect(captured, new Rectangle(400, 200, 10, 10)));

			Assert.Equal(0, PopupBackdrop.Alpha(0));
			Assert.Equal(128, PopupBackdrop.Alpha(50));
			Assert.Equal(255, PopupBackdrop.Alpha(100));
			Assert.True(PopupBackdrop.NeedsHalo(152));
			Assert.False(PopupBackdrop.NeedsHalo(153));
		}

		private static Bitmap DrawRing(int hover, int? fillalpha, int? centrealpha)
		{
			Size size = RadialMenuLayout.WindowSize(150);
			Bitmap bmp = new Bitmap(size.Width, size.Height);
			using(Graphics g = Graphics.FromImage(bmp))
			using(Font font = new Font(FontFamily.GenericSansSerif, 9f))
			{
				g.Clear(Under);
				string[] labels = { "One", "Two", "Three", "Four", "Five", "Six" };
				Rectangle bounds = new Rectangle(Point.Empty, size);
				if(fillalpha.HasValue) RadialMenuLayout.Draw(g, bounds, labels, hover, "Wall", font, true, fillalpha.Value, centrealpha.Value);
				else RadialMenuLayout.Draw(g, bounds, labels, hover, "Wall", font);
			}
			return bmp;
		}

		// Above the centre text, inside the hole
		private static Point HolePoint()
		{
			Size size = RadialMenuLayout.WindowSize(150);
			return new Point(size.Width / 2, size.Height / 2 - (int)(RadialMenuLayout.InnerRadius(150) * 0.85));
		}

		// Near the outer edge on the wedge's mid-angle: clear of labels and borders
		private static Point WedgePoint(int index)
		{
			Size size = RadialMenuLayout.WindowSize(150);
			double angle = (RadialMenuLayout.SliceCentreAngle(index, 6) + 360.0 / 6 / 4) * Math.PI / 180.0;
			return new Point(size.Width / 2 + (int)Math.Round(Math.Sin(angle) * 140), size.Height / 2 - (int)Math.Round(Math.Cos(angle) * 140));
		}

		[Fact]
		public void RingCentreFadesToSeeThrough()
		{
			Point hole = HolePoint();
			using(Bitmap clear = DrawRing(0, 255, 0)) Assert.Equal(Under.ToArgb(), clear.GetPixel(hole.X, hole.Y).ToArgb());
			using(Bitmap solid = DrawRing(0, 255, 255)) Assert.Equal(SystemColors.Control.ToArgb(), solid.GetPixel(hole.X, hole.Y).ToArgb());
			using(Bitmap half = DrawRing(0, 255, 128)) AssertBlend(SystemColors.Control, Under, 128, half.GetPixel(hole.X, hole.Y));
		}

		[Fact]
		public void WedgesFadeButTheHoveredOneStaysSolid()
		{
			using(Bitmap bmp = DrawRing(2, 128, 255))
			{
				Point hovered = WedgePoint(2);
				Assert.Equal(SystemColors.Highlight.ToArgb(), bmp.GetPixel(hovered.X, hovered.Y).ToArgb());
				Point other = WedgePoint(4);
				AssertBlend(SystemColors.Control, Under, 128, bmp.GetPixel(other.X, other.Y));
			}
		}

		[Fact]
		public void DefaultRingArgumentsDrawTheSolidRing()
		{
			using(Bitmap defaults = DrawRing(1, null, null))
			using(Bitmap explicitsolid = DrawRing(1, 255, 255))
			{
				for(int y = 0; y < defaults.Height; y++)
					for(int x = 0; x < defaults.Width; x++)
						Assert.Equal(explicitsolid.GetPixel(x, y).ToArgb(), defaults.GetPixel(x, y).ToArgb());
			}
		}

		private static Bitmap PaintPinned(PinnedRadialRing ring)
		{
			Bitmap bmp = new Bitmap(ring.Bounds.Width, ring.Bounds.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
			using(Graphics g = Graphics.FromImage(bmp))
			{
				g.Clear(Color.Transparent);
				ring.Paint(g);
			}
			return bmp;
		}

		// The gadget's bitmap is transparent under the ring, so each fill's alpha is what the 3D view shows through
		[Fact]
		public void PinnedRingPaintsWithBothOpacitySettingsAndRepaintsOnAChange()
		{
			FieldInfo settings = typeof(General).GetField("settings", BindingFlags.NonPublic | BindingFlags.Static);
			object previous = settings.GetValue(null);
			ProgramConfiguration config = new ProgramConfiguration();
			config.GadgetOpacity = 50;
			config.RadialCentreOpacity = 0;
			settings.SetValue(null, config);
			try
			{
				List<RadialSlice> slices = Enumerable.Range(0, 6).Select(i => new RadialSlice("a" + i, "L" + i)).ToList();
				Size size = RadialMenuLayout.WindowSize(150);
				PinnedRadialRing ring = new PinnedRadialRing(new Point(500, 400), 150, SystemFonts.DefaultFont, kind => slices, () => null,
					(action, target) => { }, () => { }, kind => { }, s => s.Label);
				ring.OnFrame();
				Assert.Equal(size, ring.Bounds.Size);
				Point hole = HolePoint(), wedge = WedgePoint(4);
				using(Bitmap bmp = PaintPinned(ring))
				{
					Assert.Equal(0, bmp.GetPixel(hole.X, hole.Y).A);
					Assert.True(Math.Abs(PopupBackdrop.Alpha(50) - bmp.GetPixel(wedge.X, wedge.Y).A) <= 1, "wedge " + bmp.GetPixel(wedge.X, wedge.Y));
				}

				ring.Dirty = false;
				config.GadgetOpacity = 100;
				config.RadialCentreOpacity = 50;
				ring.OnSettingsChanged();
				Assert.True(ring.Dirty);
				using(Bitmap bmp = PaintPinned(ring))
				{
					Assert.True(Math.Abs(PopupBackdrop.Alpha(50) - bmp.GetPixel(hole.X, hole.Y).A) <= 1, "hole " + bmp.GetPixel(hole.X, hole.Y));
					Assert.Equal(255, bmp.GetPixel(wedge.X, wedge.Y).A);
				}
			}
			finally { settings.SetValue(null, previous); }
		}

		private sealed class TestImage : ImageData
		{
			internal TestImage(string text, Bitmap preview)
			{
				name = shortname = text;
				width = preview.Width;
				height = preview.Height;
				typeof(ImageData).GetField("previewbitmap", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(this, preview);
				PreviewState = ImageLoadState.Ready;
			}
			protected override LocalLoadResult LocalLoadImage() { throw new InvalidOperationException("Unexpected synchronous decode"); }
		}

		[Theory]
		[InlineData(128)]
		[InlineData(255)]
		public void PaletteCellFillFadesButNotTheThumbnail(int alpha)
		{
			FieldInfo settings = typeof(General).GetField("settings", BindingFlags.NonPublic | BindingFlags.Static);
			object previous = settings.GetValue(null);
			ProgramConfiguration config = new ProgramConfiguration();
			typeof(ProgramConfiguration).GetField("blackbrowsers", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(config, true);
			settings.SetValue(null, config);
			try
			{
				using(Bitmap thumb = new Bitmap(16, 16))
				using(Bitmap bmp = new Bitmap(120, 140))
				using(Graphics g = Graphics.FromImage(bmp))
				{
					using(Graphics t = Graphics.FromImage(thumb)) t.Clear(Color.Lime);
					g.Clear(Under);
					ImageBrowserItem item = new ImageBrowserItem(new TestImage("CELL", thumb), "", true);
					ImageBrowserItem.SetBrushes(true, 20, 20, 64, 64);
					if(alpha == 255) item.Draw(g, thumb, 20, 20, 64, 64, false, false, true, false);
					else item.Draw(g, thumb, 20, 20, 64, 64, false, false, true, false, alpha);

					// Inside the cell fill, off the thumbnail and the name
					Color fill = bmp.GetPixel(21, 21);
					if(alpha == 255) Assert.Equal(Color.Black.ToArgb(), fill.ToArgb());
					else AssertBlend(Color.Black, Under, alpha, fill);
					Assert.Equal(Color.Lime.ToArgb(), bmp.GetPixel(52, 52).ToArgb());
				}
			}
			finally { settings.SetValue(null, previous); }
		}

		// Over the palette's already faded background a cell must blend once with the screen, not twice
		[Fact]
		public void PaletteCellOverAFadedBackgroundBlendsOnce()
		{
			FieldInfo settings = typeof(General).GetField("settings", BindingFlags.NonPublic | BindingFlags.Static);
			object previous = settings.GetValue(null);
			ProgramConfiguration config = new ProgramConfiguration();
			typeof(ProgramConfiguration).GetField("blackbrowsers", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(config, true);
			settings.SetValue(null, config);
			try
			{
				const int alpha = 128;
				using(Bitmap thumb = new Bitmap(16, 16))
				using(Bitmap bmp = new Bitmap(120, 140))
				using(Graphics g = Graphics.FromImage(bmp))
				{
					using(Graphics t = Graphics.FromImage(thumb)) t.Clear(Color.Lime);
					// The panel's background pass: screen, then the faded fill over all of it
					g.Clear(Under);
					using(SolidBrush faded = new SolidBrush(Color.FromArgb(alpha, Color.Black))) g.FillRectangle(faded, 0, 0, 120, 140);
					Action<Graphics, Rectangle, Color> backdrop = (cg, cell, fill) =>
					{
						using(SolidBrush screen = new SolidBrush(Under)) cg.FillRectangle(screen, cell);
						using(SolidBrush f = new SolidBrush(Color.FromArgb(alpha, fill))) cg.FillRectangle(f, cell);
					};
					ImageBrowserItem item = new ImageBrowserItem(new TestImage("CELL", thumb), "", true);
					ImageBrowserItem.SetBrushes(true, 20, 20, 64, 64);
					item.Draw(g, thumb, 20, 20, 64, 64, false, false, true, false, alpha, backdrop);

					Color gap = bmp.GetPixel(5, 5);
					Color cellpixel = bmp.GetPixel(21, 21);
					AssertBlend(Color.Black, Under, alpha, gap);
					AssertBlend(Color.Black, Under, alpha, cellpixel);
				}
			}
			finally { settings.SetValue(null, previous); }

			// The palette's list passes its cell backdrop to every item
			Assert.Contains(TexturePaletteTests.Calls(typeof(ImageSelectorPanel).GetMethod("DrawTextures", Methods)), call => call.Value.Name == "get_CellBackdrop");
			Assert.Contains(TexturePaletteTests.Calls(typeof(TextureHistoryView).GetMethod("SetBackdrop", Methods)), call => call.Value.Name == "set_CellBackdrop");
		}

		// At the default 100 % a popup takes no snapshot, so the palette paints as before; the ring always does
		[Fact]
		public void OnlyAFadedPopupTakesASnapshot()
		{
			FieldInfo settings = typeof(General).GetField("settings", BindingFlags.NonPublic | BindingFlags.Static);
			object previous = settings.GetValue(null);
			PropertyInfo wants = typeof(CursorPopupForm).GetProperty("WantsBackdrop", Methods);
			try
			{
				ProgramConfiguration config = new ProgramConfiguration();
				settings.SetValue(null, config);
				using(CursorPopupForm popup = new CursorPopupForm())
				{
					Assert.False((bool)wants.GetValue(popup));
					config.GadgetOpacity = 95;
					Assert.True((bool)wants.GetValue(popup));
				}
				Assert.True(typeof(RadialMenuForm).GetProperty("WantsBackdrop", Methods).DeclaringType == typeof(RadialMenuForm));
			}
			finally { settings.SetValue(null, previous); }
		}

		[Fact]
		public void PopupsSnapshotARepaintedScreen()
		{
			var show = TexturePaletteTests.Calls(typeof(CursorPopupForm).GetMethod("ShowPopup", Methods));
			Assert.True(Offset(show, "PrepareBackdrop") < Offset(show, "Capture"));
			Assert.True(Offset(show, "Capture") < Offset(show, "ShowPopupDialog"));
			Assert.Contains(TexturePaletteTests.Calls(typeof(MainForm).GetMethod("PrepareBackdrop", Methods)), call => call.Value.Name == "RedrawDisplay");
			// The choice ring gets the repaint through ShowPopup now
			Assert.DoesNotContain(TexturePaletteTests.Calls(typeof(MainForm).GetMethod("OpenChoiceRing", Methods)), call => call.Value.Name == "RedrawDisplay");
		}
	}
}
