using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Windows.Forms;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Windows;

namespace Builder.Tests
{
	// The quick menu strip drawn over the Visual mode view: the setting, the gadget host's layers and mode transitions,
	// the overlay's layout, pointer routing and hints, and its faded painting
	[Collection("GeneralStatics")]
	public class QuickMenuOverlayTests
	{
		private const BindingFlags Methods = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
		private static readonly Size View = new Size(800, 600);

		#region ================== Helpers

		private sealed class FakeSection : Control, IQuickMenuOverlay
		{
			internal Size Preferred;
			internal Action BeforePreferred;
			internal readonly List<string> Log = new List<string>();
			internal Func<Point, string> HintFor = p => "hint";
			internal Color Fill = Color.Red;
			public event EventHandler OverlayChanged;

			internal FakeSection(int width, int height) { Preferred = new Size(width, height); }
			public override Size GetPreferredSize(Size proposed)
			{
				if(BeforePreferred != null) BeforePreferred();
				return new Size(Math.Min(proposed.Width, Preferred.Width), Preferred.Height);
			}
			public void PaintOverlay(Graphics g, Rectangle bounds, int alpha) { PopupBackdrop.FillReplacing(g, Color.FromArgb(alpha, Fill), bounds); }
			public void OverlayMouseMove(Point p) { Log.Add("move " + p.X + "," + p.Y); }
			public void OverlayMouseLeave() { Log.Add("leave"); }
			public void OverlayMouseDown(MouseButtons button, Point p) { Log.Add("down " + button + " " + p.X + "," + p.Y); }
			public void OverlayMouseUp(MouseButtons button, Point p) { Log.Add("up " + button + " " + p.X + "," + p.Y); }
			public void OverlayMouseWheel(int delta) { Log.Add("wheel " + delta); }
			public RectangleF? OverlayScroll { get; set; }
			public string OverlayHint(Point p) { return HintFor(p); }
			internal void RaiseChanged() { if(OverlayChanged != null) OverlayChanged(this, EventArgs.Empty); }
		}

		private sealed class Stub : VisualGadget
		{
			private readonly int layer;
			private readonly bool persistent, leaves, wheel;
			internal readonly List<string> Log = new List<string>();
			internal Stub(Rectangle bounds, int layer = 0, bool persistent = false, bool leaves = false, bool wheel = false)
			{
				Bounds = bounds;
				this.layer = layer;
				this.persistent = persistent;
				this.leaves = leaves;
				this.wheel = wheel;
			}
			internal override int Layer { get { return layer; } }
			internal override bool Persistent { get { return persistent; } }
			internal override bool LeavesView { get { return leaves; } }
			internal override bool TakesWheel { get { return wheel; } }
			internal override void Paint(Graphics g) { }
			internal override void OnMouseMove(Point p) { Log.Add("move"); }
			internal override void OnMouseLeave() { Log.Add("leave"); }
			internal override void OnMouseDown(MouseButtons button, Point p) { Log.Add("down"); }
			internal override void OnMouseUp(MouseButtons button, Point p) { Log.Add("up"); }
			internal override void OnMouseWheel(Point p, int delta) { Log.Add("wheel " + delta); }
			internal override void OnHidden() { Log.Add("hidden"); }
			internal override void OnDisplayResize(Size size) { }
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

		private static EditMode AnyMode() { return Uninitialized.Create<LinedefsMode>(); }

		private static QuickMenuHost Host(params Control[] controls)
		{
			QuickMenuHost host = new QuickMenuHost(new Panel { Size = View });
			foreach(Control c in controls) host.AddSection(new QuickMenuSection("s" + host.Controls.Count, "Section", c) { AppliesTo = m => true });
			return host;
		}

		private static QuickMenuOverlay Overlay(QuickMenuHost host, int alpha = 255, List<string> hints = null)
		{
			EditMode mode = AnyMode();
			return new QuickMenuOverlay(host, () => mode, () => alpha,
				h => { if(hints != null) hints.Add("show " + h); }, h => { if(hints != null) hints.Add("clear " + h); });
		}

		// General.Settings with black browsers, as the strip's list draws them
		private static void WithSettings(Action body)
		{
			FieldInfo settings = typeof(General).GetField("settings", BindingFlags.NonPublic | BindingFlags.Static);
			object previous = settings.GetValue(null);
			ProgramConfiguration config = new ProgramConfiguration();
			typeof(ProgramConfiguration).GetField("blackbrowsers", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(config, true);
			settings.SetValue(null, config);
			try { body(); }
			finally { settings.SetValue(null, previous); }
		}

		private static T Field<T>(object o, string name)
		{
			return (T)o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o);
		}

		private static TextureHistoryPanel CompactPanel()
		{
			return (TextureHistoryPanel)Activator.CreateInstance(typeof(TextureHistoryPanel), BindingFlags.NonPublic | BindingFlags.Instance,
				null, new object[] { true }, null);
		}

		// One cell; the preview cache is static and keyed by size and name hash, so each test passes its own size
		private static ImageBrowserItem SetOneCell(ImageSelectorPanel list, Bitmap thumb, string name, int size)
		{
			ImageBrowserItem item = new ImageBrowserItem(new TestImage(name, thumb), "tip " + name, true);
			ImageBrowserItemGroup group = new ImageBrowserItemGroup("Recent");
			group.Items.Add(item);
			list.ClassicView = true;
			list.ImageSize = size;
			list.SetItems(new[] { group }, true);
			return item;
		}

		private static int Offset(List<KeyValuePair<int, MethodBase>> calls, string name)
		{
			return calls.First(call => call.Value.Name == name).Key;
		}

		private static List<KeyValuePair<int, MethodBase>> CallsOf(Type type, string method)
		{
			return TexturePaletteTests.Calls(type.GetMethod(method, Methods));
		}

		#endregion

		#region ================== Hidden host

		// Decision 4 rests on it: the section controls keep their layout while the docked strip is hidden
		[Fact]
		public void SectionControlsUnderTheHiddenHostGetTheirSize()
		{
			WithSettings(() =>
			{
				using(TextureHistoryPanel panel = CompactPanel())
				using(Bitmap thumb = new Bitmap(16, 16))
				{
					QuickMenuHost host = Host(panel);
					Assert.False(host.Visible);
					QuickMenuOverlay overlay = Overlay(host);
					overlay.Relayout(View);

					Rectangle rect = overlay.SectionRects.Single();
					Assert.True(rect.Width > 0 && rect.Height > 0, rect.ToString());
					Assert.Equal(rect.Size, panel.Size);
					TextureHistoryView view = Field<TextureHistoryView>(panel, "view");
					ImageSelectorPanel list = Field<ImageSelectorPanel>(view, "list");
					Assert.Equal(panel.ClientSize, view.Size);
					Assert.Equal(view.ClientSize, list.Size);
					Assert.False(list.Visible);

					SetOneCell(list, thumb, "HIDDEN1", 37);
					Rectangle cell = list.GetItemRectangle(0);
					Assert.True(cell.Width > 0 && cell.Height > 0, cell.ToString());
				}
			});
		}

		#endregion

		#region ================== Setting

		[Fact]
		public void OverlaySettingDefaultsOnAndSurvivesASave()
		{
			Configuration empty = new Configuration(true);
			Assert.True(empty.InputConfiguration("currentversion = 1;\n", true));
			Assert.True(ProgramConfiguration.ReadQuickMenuOverlay(empty));
			Assert.True(new ProgramConfiguration().QuickMenuOverlay);

			Configuration cfg = new Configuration(true);
			ProgramConfiguration.WriteQuickMenuOverlay(cfg, false);
			string path = Path.Combine(Path.GetTempPath(), "quickmenu-overlay-" + Guid.NewGuid().ToString("N") + ".cfg");
			try
			{
				Assert.True(cfg.SaveConfiguration(path));
				Configuration back = new Configuration(true);
				Assert.True(back.InputConfiguration(File.ReadAllText(path), true));
				Assert.False(ProgramConfiguration.ReadQuickMenuOverlay(back));
			}
			finally { File.Delete(path); }

			Assert.Contains(CallsOf(typeof(ProgramConfiguration), "Load"), call => call.Value.Name == "ReadQuickMenuOverlay");
			Assert.Contains(CallsOf(typeof(ProgramConfiguration), "Save"), call => call.Value.Name == "WriteQuickMenuOverlay");

			Configuration exported = new Configuration(true);
			Assert.True(exported.InputConfiguration("quickmenuoverlay = false;\n", true));
			Assert.Contains(SettingsTransfer.EnumerateUnits(exported), u => u.Path == "quickmenuoverlay" && u.Group == SettingsGroup.Preferences);
		}

		[Fact]
		public void StripPositionDefaultsUnderTheRingAndSurvivesASave()
		{
			Configuration empty = new Configuration(true);
			Assert.True(empty.InputConfiguration("currentversion = 1;\n", true));
			Assert.Equal(QuickMenuPosition.UnderRing, ProgramConfiguration.ReadQuickMenuPosition(empty));
			Assert.Equal(new PointF(0.5f, 0.75f), ProgramConfiguration.ReadQuickMenuCustom(empty));
			Assert.Equal(QuickMenuPosition.UnderRing, new ProgramConfiguration().QuickMenuPosition);

			foreach(QuickMenuPosition position in new[] { QuickMenuPosition.BottomEdge, QuickMenuPosition.UnderRing, QuickMenuPosition.Custom })
			{
				Configuration cfg = new Configuration(true);
				ProgramConfiguration.WriteQuickMenuPosition(cfg, position);
				ProgramConfiguration.WriteQuickMenuCustom(cfg, new PointF(0.25f, 0.4f));
				string path = Path.Combine(Path.GetTempPath(), "quickmenu-position-" + Guid.NewGuid().ToString("N") + ".cfg");
				try
				{
					Assert.True(cfg.SaveConfiguration(path));
					Configuration back = new Configuration(true);
					Assert.True(back.InputConfiguration(File.ReadAllText(path), true));
					Assert.Equal(position, ProgramConfiguration.ReadQuickMenuPosition(back));
					PointF custom = ProgramConfiguration.ReadQuickMenuCustom(back);
					Assert.True(Math.Abs(custom.X - 0.25f) < 1e-5 && Math.Abs(custom.Y - 0.4f) < 1e-5, custom.ToString());
				}
				finally { File.Delete(path); }
			}

			// An unknown number reads as under the ring; fractions are clamped
			Configuration odd = new Configuration(true);
			Assert.True(odd.InputConfiguration("quickmenuposition = 7;\nquickmenux = -3.0;\nquickmenuy = 9.5;\n", true));
			Assert.Equal(QuickMenuPosition.UnderRing, ProgramConfiguration.ReadQuickMenuPosition(odd));
			Assert.Equal(new PointF(0f, 1f), ProgramConfiguration.ReadQuickMenuCustom(odd));

			Assert.Contains(CallsOf(typeof(ProgramConfiguration), "Load"), call => call.Value.Name == "ReadQuickMenuPosition");
			Assert.Contains(CallsOf(typeof(ProgramConfiguration), "Load"), call => call.Value.Name == "ReadQuickMenuCustom");
			Assert.Contains(CallsOf(typeof(ProgramConfiguration), "Save"), call => call.Value.Name == "WriteQuickMenuPosition");
			Assert.Contains(CallsOf(typeof(ProgramConfiguration), "Save"), call => call.Value.Name == "WriteQuickMenuCustom");
		}

		#endregion

		#region ================== Gadget host

		// A strip relayout (Show again) must never lift it over the pinned ring
		[Fact]
		public void LayersOrderHitTestsAndDrawingWhateverTheShowOrder()
		{
			VisualGadgetHost host = new VisualGadgetHost(g => { });
			Stub ring = new Stub(new Rectangle(0, 0, 100, 100), 1);
			Stub strip = new Stub(new Rectangle(0, 50, 300, 100), 0);
			host.Show(ring);
			host.Show(strip);
			Assert.Same(ring, host.At(new Point(50, 60)));
			host.Show(strip);
			Assert.Same(ring, host.At(new Point(50, 60)));
			Assert.Same(strip, host.At(new Point(200, 60)));
			Assert.True(host.IsShown(strip));

			// Two of a layer: the later shown is on top
			Stub other = new Stub(new Rectangle(0, 50, 300, 100), 0);
			host.Show(other);
			Assert.Same(other, host.At(new Point(200, 60)));
			Assert.Same(ring, host.At(new Point(50, 60)));
		}

		[Fact]
		public void RelockKeepsPersistentGadgetsAndEndsThePointerStateOnThem()
		{
			List<VisualGadget> released = new List<VisualGadget>();
			VisualGadgetHost host = new VisualGadgetHost(g => released.Add(g));
			Stub strip = new Stub(new Rectangle(0, 500, 800, 100), 0, true, true);
			Stub ring = new Stub(new Rectangle(0, 0, 100, 100), 1);
			host.Show(strip);
			host.Show(ring);

			// Pointer on the kept strip with a press held
			host.MouseMove(new Point(400, 550), MouseButtons.None);
			Assert.True(host.MouseDown(MouseButtons.Left, new Point(400, 550)));
			Assert.True(host.OffView);
			host.HideTransient();
			Assert.True(host.IsShown(strip));
			Assert.False(host.IsShown(ring));
			Assert.Equal(new VisualGadget[] { ring }, released.ToArray());
			Assert.Equal("leave", strip.Log.Last());
			Assert.Null(host.Hovered);
			Assert.False(host.OffView);
			// The dropped press's release goes to the view
			Assert.False(host.MouseUp(MouseButtons.Left, new Point(400, 550)));

			// ModePoint goes only with a hovered gadget that was hidden
			host.Show(ring);
			host.MouseMove(new Point(300, 300), MouseButtons.None);
			host.HideTransient();
			Assert.Equal(new Point(300, 300), host.ModePoint);
			host.Show(ring);
			host.MouseMove(new Point(300, 300), MouseButtons.None);
			host.MouseMove(new Point(50, 50), MouseButtons.None);
			host.HideTransient();
			Assert.Null(host.ModePoint);
		}

		[Fact]
		public void TheModeLeavesOnTheStripAndReturnsOnTheView()
		{
			VisualGadgetHost host = new VisualGadgetHost(g => { });
			Stub strip = new Stub(new Rectangle(0, 500, 800, 100), 0, true, true);
			Stub ring = new Stub(new Rectangle(0, 0, 100, 100), 1);
			host.Show(strip);
			host.Show(ring);
			List<string> log = new List<string>();
			host.ModeLeft += () => log.Add("left");
			host.ModeReturned += () => log.Add("returned");

			host.MouseMove(new Point(300, 300), MouseButtons.None);
			host.MouseMove(new Point(300, 550), MouseButtons.None);
			Assert.Null(host.ModePoint);
			host.MouseMove(new Point(320, 560), MouseButtons.None);
			Assert.Equal(new[] { "left" }, log.ToArray());
			Assert.False(host.MouseMove(new Point(300, 300), MouseButtons.None));
			Assert.Equal(new[] { "left", "returned" }, log.ToArray());

			// From the ring (not leaving) onto the strip
			log.Clear();
			host.MouseMove(new Point(50, 50), MouseButtons.None);
			Assert.Empty(log);
			host.MouseMove(new Point(50, 550), MouseButtons.None);
			Assert.Equal(new[] { "left" }, log.ToArray());

			// After a hide the next view move is a plain one
			log.Clear();
			host.Hide(strip);
			host.MouseMove(new Point(300, 300), MouseButtons.None);
			Assert.Empty(log);
			host.Show(strip);

			// A view press dragged across the strip stays the view's
			host.MouseDown(MouseButtons.Left, new Point(300, 300));
			Assert.False(host.MouseMove(new Point(300, 550), MouseButtons.Left));
			host.MouseUp(MouseButtons.Left, new Point(300, 550));
			Assert.Empty(log);

			// A strip press released on the view: the return comes with the next free move
			log.Clear();
			host.MouseMove(new Point(300, 550), MouseButtons.None);
			host.MouseDown(MouseButtons.Left, new Point(300, 550));
			Assert.True(host.MouseMove(new Point(300, 300), MouseButtons.Left));
			Assert.True(host.MouseUp(MouseButtons.Left, new Point(300, 300)));
			Assert.False(host.MouseUp(MouseButtons.Left, new Point(300, 300)));
			Assert.Equal(new[] { "left" }, log.ToArray());
			host.MouseMove(new Point(301, 300), MouseButtons.None);
			Assert.Equal(new[] { "left", "returned" }, log.ToArray());

			// While the strip holds a press, a second button pressed on the view goes to the strip too
			log.Clear();
			host.MouseMove(new Point(300, 550), MouseButtons.None);
			host.MouseDown(MouseButtons.Left, new Point(300, 550), MouseButtons.Left);
			host.MouseMove(new Point(300, 300), MouseButtons.Left);
			strip.Log.Clear();
			Assert.True(host.MouseDown(MouseButtons.Right, new Point(300, 300), MouseButtons.Left | MouseButtons.Right));
			Assert.True(host.MouseUp(MouseButtons.Right, new Point(300, 300)));
			Assert.Equal(new[] { "down", "up" }, strip.Log.ToArray());
			Assert.True(host.MouseUp(MouseButtons.Left, new Point(300, 300)));
			// With no button held there is nothing to keep: the press is the view's
			Assert.False(host.MouseDown(MouseButtons.Right, new Point(300, 300), MouseButtons.Right));
			host.MouseUp(MouseButtons.Right, new Point(300, 300));
			host.MouseMove(new Point(301, 300), MouseButtons.None);
			Assert.Equal(new[] { "left", "returned" }, log.ToArray());

			// Leaving the display resets without raising: the mode gets its own leave
			log.Clear();
			host.MouseMove(new Point(300, 550), MouseButtons.None);
			host.MouseLeave(null);
			host.MouseMove(new Point(300, 300), MouseButtons.None);
			Assert.Equal(new[] { "left" }, log.ToArray());
		}

		[Fact]
		public void TheWheelGoesToTheTopGadgetOnlyWhenItTakesIt()
		{
			VisualGadgetHost host = new VisualGadgetHost(g => { });
			Stub strip = new Stub(new Rectangle(0, 500, 800, 100), 0, true, true, true);
			Stub ring = new Stub(new Rectangle(0, 450, 100, 100), 1);
			host.Show(strip);
			host.Show(ring);
			Assert.True(host.MouseWheel(new Point(400, 550), -120));
			Assert.Equal("wheel -120", strip.Log.Last());
			// The ring over the strip keeps its wheel bindings
			Assert.False(host.MouseWheel(new Point(50, 520), 120));
			Assert.DoesNotContain("wheel 120", strip.Log);
			Assert.False(host.MouseWheel(new Point(400, 100), 120));
		}

		#endregion

		#region ================== Overlay layout and pointer

		[Fact]
		public void BoundsHugTheSectionsCentredOnTheBottomEdge()
		{
			FakeSection a = new FakeSection(200, 80), b = new FakeSection(100, 60);
			QuickMenuOverlay overlay = Overlay(Host(a, b));
			overlay.Relayout(View);
			Rectangle bounds = overlay.Bounds;
			Assert.Equal(View.Height, bounds.Bottom);
			Assert.True(Math.Abs(bounds.Left - (View.Width - bounds.Right)) <= 2, bounds.ToString());
			Rectangle[] rects = overlay.SectionRects;
			Assert.Equal(80, rects[0].Height);
			Assert.Equal(80, rects[1].Height);
			Assert.True(rects[0].Right < rects[1].Left);
			foreach(Rectangle r in rects) Assert.True(new Rectangle(Point.Empty, bounds.Size).Contains(r), r.ToString());
			Assert.Equal(rects[0].Size, a.Size);
			Assert.True(bounds.Width < View.Width);
			Assert.True(overlay.Dirty);

			// Capped at the share of the view's height; a resize relays out
			a.Preferred = new Size(200, 900);
			overlay.OnDisplayResize(new Size(1000, 400));
			int cap = (int)(400 * QuickMenuHost.MAX_HEIGHT_SHARE) - 2 * QuickMenuHost.PAD;
			Assert.Equal(cap, overlay.SectionRects[0].Height);
			Assert.Equal(400, overlay.Bounds.Bottom);
			Assert.True(overlay.Bounds.Height <= 400 * QuickMenuHost.MAX_HEIGHT_SHARE);
		}

		[Fact]
		public void ALayoutRequestFromInsideAPreferredSizeDoesNotReenter()
		{
			FakeSection a = new FakeSection(200, 80);
			QuickMenuOverlay overlay = Overlay(Host(a));
			int calls = 0;
			a.BeforePreferred = () => { calls++; overlay.Relayout(View); };
			overlay.Relayout(View);
			Assert.Equal(1, calls);
		}

		[Fact]
		public void PointsGoToTheSectionUnderThemAndAPressStaysWithItsSection()
		{
			FakeSection a = new FakeSection(200, 80), b = new FakeSection(100, 80);
			QuickMenuOverlay overlay = Overlay(Host(a, b));
			overlay.Relayout(View);
			Rectangle[] rects = overlay.SectionRects;
			Point origin = overlay.Bounds.Location;
			Point ina = new Point(origin.X + rects[0].X + 10, origin.Y + rects[0].Y + 5);
			Point inb = new Point(origin.X + rects[1].X + 7, origin.Y + rects[1].Y + 3);

			overlay.OnMouseMove(ina);
			Assert.Equal("move 10,5", a.Log.Last());
			overlay.OnMouseMove(inb);
			Assert.Equal("leave", a.Log.Last());
			Assert.Equal("move 7,3", b.Log.Last());

			overlay.Dirty = false;
			overlay.OnMouseDown(MouseButtons.Left, ina);
			Assert.Equal("down Left 10,5", a.Log.Last());
			Assert.True(overlay.Dirty);
			// Moves and the release over the other section still go to the pressed one
			overlay.OnMouseMove(inb);
			overlay.OnMouseUp(MouseButtons.Left, inb);
			Assert.Equal("up Left " + (inb.X - origin.X - rects[0].X) + "," + (inb.Y - origin.Y - rects[0].Y), a.Log.Last());
			Assert.DoesNotContain(b.Log, e => e.StartsWith("down") || e.StartsWith("up"));

			overlay.OnMouseWheel(inb, -120);
			Assert.Equal("wheel -120", b.Log.Last());

			// A press whose release never came (a relock) is dropped with the leave
			overlay.OnMouseDown(MouseButtons.Left, ina);
			overlay.OnMouseLeave();
			overlay.OnMouseUp(MouseButtons.Left, ina);
			Assert.StartsWith("down", a.Log.Last());
		}

		[Fact]
		public void TheHintIsSentOnlyWhenItChangesAndClearedOnLeave()
		{
			FakeSection a = new FakeSection(200, 80);
			a.HintFor = p => p.X < 100 ? "cell one" : "cell two";
			List<string> hints = new List<string>();
			QuickMenuOverlay overlay = Overlay(Host(a), 255, hints);
			overlay.Relayout(View);
			Point origin = overlay.Bounds.Location;
			Rectangle r = overlay.SectionRects[0];
			Func<int, Point> at = x => new Point(origin.X + r.X + x, origin.Y + r.Y + 10);

			overlay.OnMouseMove(at(10));
			overlay.OnMouseMove(at(20));
			overlay.OnMouseMove(at(150));
			overlay.OnMouseMove(at(160));
			Assert.Equal(new[] { "show cell one", "show cell two" }, hints.ToArray());
			overlay.OnMouseLeave();
			Assert.Equal("clear cell two", hints.Last());
			overlay.OnMouseLeave();
			Assert.Equal(3, hints.Count);

			// The status bar's own message decides whether a clear resets it
			Assert.True(MainForm.ShouldClearHint("cell two", "cell two"));
			Assert.False(MainForm.ShouldClearHint("cell two", "Brush set to FLOOR"));
			Assert.False(MainForm.ShouldClearHint(null, null));
		}

		[Fact]
		public void ASectionChangeMarksTheOverlayDirty()
		{
			FakeSection a = new FakeSection(200, 80);
			QuickMenuOverlay overlay = Overlay(Host(a));
			overlay.Relayout(View);
			overlay.Dirty = false;
			a.RaiseChanged();
			Assert.True(overlay.Dirty);
		}

		[Fact]
		public void OnlySectionsThatDrawThemselvesGoOverTheView()
		{
			Assert.True(QuickMenuHost.CanOverlay(new Control[] { new FakeSection(10, 10), new FakeSection(10, 10) }));
			Assert.False(QuickMenuHost.CanOverlay(new Control[0]));
			Assert.False(QuickMenuHost.CanOverlay(new Control[] { new FakeSection(10, 10), new Panel() }));

			FakeSection a = new FakeSection(10, 10);
			Panel plain = new Panel();
			QuickMenuHost host = Host(a, plain);
			Assert.Equal(new Control[] { a, plain }, host.ApplicableControls(AnyMode()).ToArray());
			Assert.Empty(host.ApplicableControls(null));
			Assert.Single(host.NonOverlaySections(AnyMode()));
			Assert.True(typeof(IQuickMenuOverlay).IsAssignableFrom(typeof(TextureHistoryPanel)));
		}

		// Where the strip goes: pinned as before; shown by an unlock, always over the view (docking would resize it) and
		// only while the cursor is free
		[Theory]
		//          visual pinned unlock free  setting canov appl capable expected
		[InlineData(true,  true,  false, false, true,  true,  1,   1,      "OverlayPinned")]
		[InlineData(true,  true,  false, false, false, true,  1,   1,      "Docked")]
		[InlineData(true,  true,  false, false, true,  false, 2,   1,      "Docked")]
		[InlineData(true,  true,  true,  true,  true,  true,  1,   1,      "OverlayPinned")]
		[InlineData(true,  true,  true,  true,  false, true,  1,   1,      "Docked")]
		[InlineData(true,  false, true,  true,  false, true,  1,   1,      "OverlayUnlock")]
		[InlineData(true,  false, true,  true,  true,  false, 2,   1,      "OverlayUnlock")]
		[InlineData(true,  false, true,  false, true,  true,  1,   1,      "None")]
		[InlineData(true,  false, true,  true,  true,  false, 1,   0,      "None")]
		[InlineData(true,  false, false, true,  true,  true,  1,   1,      "None")]
		[InlineData(false, true,  true,  true,  true,  true,  1,   1,      "None")]
		[InlineData(true,  true,  false, false, true,  false, 0,   0,      "None")]
		public void ThePlacementFollowsThePinAndTheUnlock(bool visual, bool pinned, bool unlock, bool free, bool setting, bool canoverlay,
			int applicable, int capable, string expected)
		{
			Assert.Equal(expected, "" + QuickMenuHost.OverlayWanted(visual, pinned, unlock, free, setting, canoverlay, applicable, capable));
		}

		// An unlock-shown strip lays out only the sections that draw themselves, so a plain section can't hide the palette
		[Fact]
		public void AnUnpinnedStripDropsSectionsThatCantDrawThemselves()
		{
			FakeSection a = new FakeSection(100, 40);
			Panel plain = new Panel();
			Assert.Equal(new Control[] { a }, QuickMenuHost.OverlayCapable(new Control[] { plain, a }).ToArray());
			int relaid = 0;
			EditMode mode = AnyMode();
			QuickMenuOverlay overlay = new QuickMenuOverlay(Host(a, plain), () => mode, () => 255, h => { }, h => { }, () => relaid++);
			Assert.True(overlay.Persistent);
			overlay.Relayout(View);
			Assert.Equal(2, overlay.SectionRects.Length);
			overlay.Pinned = false;
			Assert.False(overlay.Persistent);
			overlay.Relayout(View);
			Assert.Single(overlay.SectionRects);
			Assert.Equal(2, relaid);
			Assert.Equal(GadgetSlot.BottomEdge, overlay.Slot);
		}

		// A relock hides a strip shown only by the unlock and keeps a pinned one
		[Fact]
		public void RelockHidesAnUnpinnedStripAndKeepsAPinnedOne()
		{
			EditMode mode = AnyMode();
			QuickMenuOverlay overlay = new QuickMenuOverlay(Host(new FakeSection(100, 40)), () => mode, () => 255, h => { }, h => { });
			VisualGadgetHost host = new VisualGadgetHost(g => { });
			host.Show(overlay);
			host.HideTransient();
			Assert.True(host.IsShown(overlay));
			overlay.Pinned = false;
			host.HideTransient();
			Assert.False(host.IsShown(overlay));
		}

		// One short entry under a long group title: the strip was one cell wide and clipped the title
		[Fact]
		public void OneEntryStripIsWideEnoughForItsGroupTitle()
		{
			WithSettings(() =>
			{
				using(TextureHistoryView view = new TextureHistoryView { Compact = true, ImageSize = 16 })
				{
					TextureHistory history = new TextureHistory(8, true);
					history.Record("A", TextureHistoryKind.Texture);
					Field<ImageSelectorPanel>(view, "list").ClassicView = true;
					view.SetEntries(history, true, true);

					string title = TextureHistoryView.BuildCompactGroups(history, null, 8).Single().Title;
					int titlewidth = TextureHistoryView.TitleWidth(new[] { title });
					Assert.True(titlewidth > 16 + 26 + SystemInformation.VerticalScrollBarWidth, "title fits one cell anyway: " + titlewidth);
					Assert.True(view.GetStripSize(2000).Width >= titlewidth, view.GetStripSize(2000) + " < " + titlewidth);
					Assert.True(view.GetPaletteSize(6).Width >= titlewidth, view.GetPaletteSize(6) + " < " + titlewidth);
				}
			});
		}

		#endregion

		#region ================== Strip position and grip

		private static QuickMenuOverlay PlacedOverlay(QuickMenuHost host, Func<QuickMenuPlace> place, Action<PointF> moved = null)
		{
			EditMode mode = AnyMode();
			return new QuickMenuOverlay(host, () => mode, () => 255, h => { }, h => { }, null, place, moved);
		}

		private static QuickMenuPlace At(QuickMenuPosition position, Point? ring = null, float x = 0.5f, float y = 0.75f)
		{
			return new QuickMenuPlace(position, new PointF(x, y), ring);
		}

		[Fact]
		public void PlaceFollowsThePositionAndStaysInsideTheView()
		{
			Rectangle edge = new Rectangle(250, 520, 300, 80);
			const int radius = 100, gap = 8;

			Assert.Equal(edge.Location, QuickMenuOverlay.Place(View, edge, At(QuickMenuPosition.BottomEdge), radius, gap));

			// Under the ring with no ring shown: under the view centre, centred
			Point p = QuickMenuOverlay.Place(View, edge, At(QuickMenuPosition.UnderRing), radius, gap);
			Assert.Equal(new Point(400 - 150, 300 + radius + gap), p);

			// Under a shown ring's centre
			p = QuickMenuOverlay.Place(View, edge, At(QuickMenuPosition.UnderRing, new Point(500, 150)), radius, gap);
			Assert.Equal(new Point(500 - 150, 150 + radius + gap), p);

			// A ring near the bottom: above it
			p = QuickMenuOverlay.Place(View, edge, At(QuickMenuPosition.UnderRing, new Point(400, 500)), radius, gap);
			Assert.Equal(500 - radius - gap - edge.Height, p.Y);

			// A view too short for either: clamped into it
			Size small = new Size(800, 200);
			p = QuickMenuOverlay.Place(small, edge, At(QuickMenuPosition.UnderRing), radius, gap);
			Assert.True(new Rectangle(Point.Empty, small).Contains(new Rectangle(p, edge.Size)), p.ToString());

			// A ring at the side: the box is kept inside the view
			p = QuickMenuOverlay.Place(View, edge, At(QuickMenuPosition.UnderRing, new Point(20, 150)), radius, gap);
			Assert.Equal(0, p.X);

			// Custom: the fractions of the view, clamped
			p = QuickMenuOverlay.Place(View, edge, At(QuickMenuPosition.Custom, null, 0.5f, 0.25f), radius, gap);
			Assert.Equal(new Point(400 - 150, 150), p);
			p = QuickMenuOverlay.Place(View, edge, At(QuickMenuPosition.Custom, null, 1f, 1f), radius, gap);
			Assert.Equal(new Point(View.Width - edge.Width, View.Height - edge.Height), p);

			// Fractions map back to the same place
			Rectangle box = new Rectangle(123, 211, 300, 80);
			PointF f = QuickMenuOverlay.Fractions(box, View);
			Assert.Equal(box.Location, QuickMenuOverlay.Place(View, edge, At(QuickMenuPosition.Custom, null, f.X, f.Y), radius, gap));
		}

		[Fact]
		public void OnlyABottomEdgeStripShrinksTheFreeArea()
		{
			QuickMenuPosition position = QuickMenuPosition.UnderRing;
			QuickMenuOverlay overlay = PlacedOverlay(Host(new FakeSection(200, 80)), () => At(position));
			overlay.Relayout(View);
			Assert.Equal(GadgetSlot.Anchored, overlay.Slot);
			Assert.Equal(new Rectangle(Point.Empty, View), VisualGadgetHost.FreeArea(View, new VisualGadget[] { overlay }));
			Assert.True(overlay.Bounds.Bottom < View.Height, overlay.Bounds.ToString());

			position = QuickMenuPosition.BottomEdge;
			overlay.Relayout(View);
			Assert.Equal(GadgetSlot.BottomEdge, overlay.Slot);
			Assert.Equal(View.Height, overlay.Bounds.Bottom);
			Assert.Equal(overlay.Bounds.Top, VisualGadgetHost.FreeArea(View, new VisualGadget[] { overlay }).Bottom);
		}

		[Fact]
		public void UnderTheRingFollowsThePinnedRingEachFrame()
		{
			Point? ring = null;
			QuickMenuOverlay overlay = PlacedOverlay(Host(new FakeSection(200, 80)), () => At(QuickMenuPosition.UnderRing, ring));
			overlay.Relayout(View);
			Rectangle before = overlay.Bounds;
			overlay.Dirty = false;
			ring = new Point(600, 120);
			overlay.OnFrame();
			Assert.Equal(before.Size, overlay.Bounds.Size);
			Rectangle entries = overlay.SectionRects[0];
			Assert.True(Math.Abs(overlay.Bounds.X + (entries.Left + entries.Right) / 2 - 600) <= 1, overlay.Bounds.ToString());
			Assert.True(overlay.Bounds.Top > 120 + RadialMenuLayout.OuterRadius(), overlay.Bounds.ToString());
			Assert.False(overlay.Dirty);
			ring = null;
			overlay.OnFrame();
			Assert.Equal(before, overlay.Bounds);
		}

		[Fact]
		public void TheGripDragsTheStripAndCommitsWhereItWasDropped()
		{
			FakeSection a = new FakeSection(200, 80);
			List<PointF> commits = new List<PointF>();
			QuickMenuPlace place = At(QuickMenuPosition.UnderRing);
			QuickMenuOverlay overlay = PlacedOverlay(Host(a), () => place, f => commits.Add(f));
			overlay.Relayout(View);
			Rectangle start = overlay.Bounds;
			Rectangle grip = overlay.GripRect;
			Assert.True(grip.Width > 0 && grip.Height > 0);
			Assert.True(overlay.SectionRects[0].Left >= grip.Right, overlay.SectionRects[0] + " " + grip);

			Point press = new Point(start.X + grip.X + grip.Width / 2, start.Y + grip.Y + grip.Height / 2);
			overlay.Dirty = false;
			overlay.OnMouseDown(MouseButtons.Left, press);
			Assert.True(overlay.Dragging);
			overlay.OnMouseMove(new Point(press.X - 100, press.Y - 200));
			Assert.Equal(new Point(start.X - 100, start.Y - 200), overlay.Bounds.Location);
			Assert.False(overlay.Dirty);
			Assert.Empty(a.Log);

			// A relayout mid-drag keeps the dragged place
			overlay.Relayout(View);
			Assert.Equal(new Point(start.X - 100, start.Y - 200), overlay.Bounds.Location);

			// Dragged past the edge: clamped into the view
			overlay.OnMouseMove(new Point(-500, -500));
			Assert.Equal(Point.Empty, overlay.Bounds.Location);
			overlay.OnMouseMove(new Point(press.X - 100, press.Y - 200));
			Rectangle dropped = overlay.Bounds;
			overlay.OnMouseUp(MouseButtons.Left, new Point(press.X - 100, press.Y - 200));
			Assert.False(overlay.Dragging);
			Assert.Single(commits);
			Assert.Empty(a.Log);

			// The commit read back as Custom lands in the same place
			place = At(QuickMenuPosition.Custom, null, commits[0].X, commits[0].Y);
			overlay.Relayout(View);
			Assert.True(Math.Abs(overlay.Bounds.X - dropped.X) <= 1 && Math.Abs(overlay.Bounds.Y - dropped.Y) <= 1, overlay.Bounds + " vs " + dropped);
		}

		[Fact]
		public void ADragCutShortCommitsAndASectionPressMovesNothing()
		{
			FakeSection a = new FakeSection(200, 80);
			List<PointF> commits = new List<PointF>();
			QuickMenuOverlay overlay = PlacedOverlay(Host(a), () => At(QuickMenuPosition.BottomEdge), f => commits.Add(f));
			overlay.Relayout(View);
			Rectangle start = overlay.Bounds;
			Rectangle grip = overlay.GripRect;
			Point press = new Point(start.X + grip.X + 2, start.Y + grip.Y + 2);
			overlay.OnMouseDown(MouseButtons.Left, press);
			overlay.OnMouseMove(new Point(press.X, press.Y - 50));
			overlay.OnMouseLeave();
			Assert.False(overlay.Dragging);
			Assert.Single(commits);
			Assert.Equal(QuickMenuOverlay.Fractions(new Rectangle(start.X, start.Y - 50, start.Width, start.Height), View), commits[0]);

			// Hidden mid-drag commits too
			Point again = new Point(overlay.Bounds.X + grip.X + 2, overlay.Bounds.Y + grip.Y + 2);
			overlay.OnMouseDown(MouseButtons.Left, again);
			overlay.OnMouseMove(new Point(again.X + 30, again.Y));
			overlay.OnHidden();
			Assert.Equal(2, commits.Count);

			// A click on the grip that moves nothing keeps the position
			overlay.Relayout(View);
			Point click = new Point(overlay.Bounds.X + grip.X + 2, overlay.Bounds.Y + grip.Y + 2);
			overlay.OnMouseDown(MouseButtons.Left, click);
			Assert.Equal(GadgetSlot.Anchored, overlay.Slot);
			overlay.OnMouseUp(MouseButtons.Left, click);
			Assert.Equal(2, commits.Count);
			Assert.Equal(GadgetSlot.BottomEdge, overlay.Slot);

			// A press on a section goes to the section
			overlay.Relayout(View);
			Rectangle section = overlay.SectionRects[0];
			Rectangle bounds = overlay.Bounds;
			Point onsection = new Point(bounds.X + section.X + 5, bounds.Y + section.Y + 5);
			overlay.OnMouseDown(MouseButtons.Left, onsection);
			overlay.OnMouseMove(new Point(onsection.X + 40, onsection.Y - 40));
			overlay.OnMouseUp(MouseButtons.Left, new Point(onsection.X + 40, onsection.Y - 40));
			Assert.Equal(bounds, overlay.Bounds);
			Assert.Equal(2, commits.Count);
			Assert.Contains("down Left 5,5", a.Log);
		}

		// The real commit relays the strip out; a relock mid-drag goes through the host's leave and keeps the strip shown
		[Fact]
		public void ARelockMidDragThroughTheHostCommitsOnce()
		{
			QuickMenuPosition position = QuickMenuPosition.BottomEdge;
			PointF custom = QuickMenuOverlay.DEFAULT_CUSTOM;
			int commits = 0;
			VisualGadgetHost host = new VisualGadgetHost(g => { });
			QuickMenuOverlay overlay = null;
			overlay = PlacedOverlay(Host(new FakeSection(200, 80)), () => At(position, null, custom.X, custom.Y), f =>
			{
				commits++;
				custom = f;
				position = QuickMenuPosition.Custom;
				if(host.IsShown(overlay)) overlay.Relayout(View);
			});
			Stub ring = new Stub(new Rectangle(350, 250, 100, 100), 1);
			host.OnDisplayResize(View);
			host.Show(overlay);
			host.Show(ring);
			overlay.Relayout(View);
			Rectangle grip = overlay.GripRect;
			Point press = new Point(overlay.Bounds.X + grip.X + 2, overlay.Bounds.Y + grip.Y + 2);
			Assert.True(host.MouseDown(MouseButtons.Left, press, MouseButtons.None));
			Assert.True(host.MouseMove(new Point(press.X - 40, press.Y - 300), MouseButtons.Left));
			Rectangle dropped = overlay.Bounds;
			host.HideTransient();
			Assert.Equal(1, commits);
			Assert.True(host.IsShown(overlay));
			Assert.False(host.IsShown(ring));
			Assert.Equal(GadgetSlot.Anchored, overlay.Slot);
			Assert.Equal(dropped, overlay.Bounds);
		}

		[Fact]
		public void UnderTheRingCentresTheEntriesNotTheGrip()
		{
			QuickMenuOverlay overlay = PlacedOverlay(Host(new FakeSection(200, 80)), () => At(QuickMenuPosition.UnderRing, new Point(400, 200)));
			overlay.Relayout(View);
			Rectangle section = overlay.SectionRects[0];
			int centre = overlay.Bounds.X + (section.Left + section.Right) / 2;
			Assert.True(Math.Abs(centre - 400) <= 1, centre.ToString());
		}

		[Fact]
		public void AnOverlayWithoutAPlaceReaderHasNoGrip()
		{
			QuickMenuOverlay overlay = Overlay(Host(new FakeSection(200, 80)));
			overlay.Relayout(View);
			Assert.Equal(Rectangle.Empty, overlay.GripRect);
			Assert.Equal(QuickMenuHost.PAD, overlay.SectionRects[0].Left);
		}

		#endregion

		#region ================== Painting

		[Fact]
		public void FillReplacingWritesTheAlphaAndRestoresTheCompositingMode()
		{
			using(Bitmap bmp = new Bitmap(20, 20, PixelFormat.Format32bppArgb))
			using(Graphics g = Graphics.FromImage(bmp))
			{
				g.Clear(Color.Transparent);
				PopupBackdrop.FillReplacing(g, Color.FromArgb(128, Color.Blue), new Rectangle(0, 0, 20, 20));
				PopupBackdrop.FillReplacing(g, Color.FromArgb(128, Color.Red), new Rectangle(5, 5, 10, 10));
				Assert.Equal(CompositingMode.SourceOver, g.CompositingMode);
				Color outer = bmp.GetPixel(1, 1), inner = bmp.GetPixel(10, 10);
				Assert.True(Math.Abs(outer.A - 128) <= 2 && outer.B > 200, outer.ToString());
				// Replaced, not stacked
				Assert.True(Math.Abs(inner.A - 128) <= 2 && inner.R > 200 && inner.B < 50, inner.ToString());
			}
		}

		[Theory]
		[InlineData(128)]
		[InlineData(255)]
		public void TheStripFadesItsFillsButNotItsContent(int alpha)
		{
			WithSettings(() =>
			{
				// The strip's own background around a section, which fills over it without stacking
				FakeSection a = new FakeSection(200, 80);
				QuickMenuOverlay overlay = Overlay(Host(a), alpha);
				overlay.Relayout(View);
				using(Bitmap bmp = new Bitmap(overlay.Bounds.Width, overlay.Bounds.Height, PixelFormat.Format32bppArgb))
				using(Graphics g = Graphics.FromImage(bmp))
				{
					g.Clear(Color.Transparent);
					overlay.Paint(g);
					Color pad = bmp.GetPixel(0, 0);
					Rectangle r = overlay.SectionRects[0];
					Color section = bmp.GetPixel(r.X + 5, r.Y + 5);
					Assert.True(Math.Abs(pad.A - alpha) <= 2, pad.ToString());
					Assert.True(Math.Abs(SystemColors.Control.R - pad.R) <= 3, pad.ToString());
					Assert.True(Math.Abs(section.A - alpha) <= 2, section.ToString());
					Assert.True(section.R >= 252 && section.G <= 3, section.ToString());
				}

				// The texture list: background, cell fill, thumbnail and name
				using(TextureHistoryView view = new TextureHistoryView { Size = new Size(300, 200) })
				using(Bitmap thumb = new Bitmap(16, 16))
				using(Bitmap bmp = new Bitmap(300, 200, PixelFormat.Format32bppArgb))
				using(Graphics g = Graphics.FromImage(bmp))
				{
					using(Graphics t = Graphics.FromImage(thumb)) t.Clear(Color.Lime);
					ImageSelectorPanel list = Field<ImageSelectorPanel>(view, "list");
					SetOneCell(list, thumb, "PAINT" + alpha, 41);
					Rectangle cell = list.GetItemRectangle(0);
					g.Clear(Color.Transparent);
					view.PaintOverlay(g, new Rectangle(0, 0, 300, 200), alpha);

					Color background = bmp.GetPixel(290, 190);
					Assert.True(Math.Abs(background.A - alpha) <= 2, "background " + background);
					Assert.True(background.R < 5 && background.G < 5 && background.B < 5, "background " + background);
					Color fill = bmp.GetPixel(cell.X - 1, cell.Y - 1);
					Assert.True(Math.Abs(fill.A - alpha) <= 2, "cell fill " + fill);
					Color image = bmp.GetPixel(cell.X + cell.Width / 2, cell.Y + cell.Height / 2);
					Assert.Equal(Color.Lime.ToArgb(), image.ToArgb());

					// The name under the cell is drawn solid (with its halo below 60 %)
					int solid = 0;
					for(int y = cell.Bottom; y < Math.Min(200, cell.Bottom + 16); y++)
						for(int x = Math.Max(0, cell.X - 10); x < Math.Min(300, cell.Right + 10); x++)
							if(bmp.GetPixel(x, y).A == 255) solid++;
					Assert.True(solid > 0, "no solid name pixels");

					// The painters never stay on the live list
					Assert.Null(list.BackgroundPainter);
					Assert.Null(list.CellBackdrop);
					Assert.Equal(255, list.CellAlpha);
				}
			});
		}

		[Fact]
		public void TheScrollIndicatorShowsOnlyWhenTheContentOverflows()
		{
			FakeSection a = new FakeSection(200, 80);
			QuickMenuOverlay overlay = Overlay(Host(a), 128);
			overlay.Relayout(View);
			Rectangle r = overlay.SectionRects[0];
			Func<Color> edge = () =>
			{
				using(Bitmap bmp = new Bitmap(overlay.Bounds.Width, overlay.Bounds.Height, PixelFormat.Format32bppArgb))
				using(Graphics g = Graphics.FromImage(bmp))
				{
					g.Clear(Color.Transparent);
					overlay.Paint(g);
					return bmp.GetPixel(r.Right - 2, r.Y + 2);
				}
			};
			Assert.True(Math.Abs(edge().A - 128) <= 2);
			a.OverlayScroll = new RectangleF(0, 0, 1, 0.5f);
			Assert.Equal(SystemColors.ControlDark.ToArgb(), edge().ToArgb());
		}

		#endregion

		#region ================== List clicks

		[Fact]
		public void OverlayClicksFollowTheListsPressAndReleaseRule()
		{
			WithSettings(() =>
			{
				using(ImageSelectorPanel list = new ImageSelectorPanel { Size = new Size(300, 200), HideSelection = true, TakeFocusOnClick = false })
				using(Bitmap thumb = new Bitmap(16, 16))
				{
					SetOneCell(list, thumb, "CLICK1", 39);
					Rectangle cell = list.GetItemRectangle(0);
					Point on = new Point(cell.X + cell.Width / 2, cell.Y + cell.Height / 2);
					Point off = new Point(290, 190);
					List<MouseButtons> clicks = new List<MouseButtons>();
					list.ItemClicked += (item, e) => clicks.Add(e.Button);

					list.OverlayDown(on, MouseButtons.Left);
					list.OverlayUp(on, MouseButtons.Left);
					Assert.Equal(new[] { MouseButtons.Left }, clicks.ToArray());
					list.OverlayDown(on, MouseButtons.Left);
					list.OverlayUp(off, MouseButtons.Left);
					list.OverlayDown(off, MouseButtons.Left);
					list.OverlayUp(on, MouseButtons.Left);
					list.OverlayDown(on, MouseButtons.Right);
					list.OverlayUp(on, MouseButtons.Left);
					Assert.Single(clicks);
					Assert.Empty(list.SelectedItems);

					Assert.Equal("tip CLICK1", list.ToolTipAt(on));
					Assert.Null(list.ToolTipAt(off));
				}
			});
		}

		#endregion

		#region ================== Wiring

		[Fact]
		public void TheEditorRoutesTheWheelRelockAndPopupReturnThroughTheOverlayRules()
		{
			var wheel = CallsOf(typeof(MainForm), "OnMouseWheel");
			Assert.True(Offset(wheel, "RouteGadgetWheel") < Offset(wheel, "KeyPressed"));
			var relock = CallsOf(typeof(MainForm), "OnVisualCursorUnlockChanged");
			Assert.Contains(relock, call => call.Value.Name == "HideTransient");
			Assert.DoesNotContain(relock, call => call.Value.Name == "HideAll");
			var restore = CallsOf(typeof(MainForm), "RestoreDisplayPointer");
			Assert.True(Offset(restore, "PointerOnLeavingGadget") < Offset(restore, "display_MouseEnter"));
			Assert.DoesNotContain(CallsOf(typeof(TextureHistoryView), "ShowEntryMenu"), call => call.Value.Name == "PointToClient");
			var prefs = CallsOf(typeof(MainForm), "ShowPreferences");
			Assert.True(Offset(prefs, "UpdateQuickMenu") < Offset(prefs, "OnSettingsChanged"));
			Assert.Contains(CallsOf(typeof(MainForm), "get_GadgetRouting"), call => call.Value.Name == "get_VisualCursorFree");
			Assert.Contains(CallsOf(typeof(MainForm), "UpdateQuickMenu"), call => call.Value.Name == "CanOverlay");
		}

		#endregion
	}
}
