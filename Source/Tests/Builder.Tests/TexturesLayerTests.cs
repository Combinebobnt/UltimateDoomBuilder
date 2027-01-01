using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Threading;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.ZDoom;

namespace Builder.Tests
{
	// TEXTURES graphic definitions and Graphic/Sprite layers, on the loaded-resource fixture.
	// Expected pixels are worked out by hand from the engines' 16.16 formulas (zdoom-agent-docs textures/concepts/patch-blocks.md).
	public partial class ResourceImageRegistrationTests
	{
		private static readonly int[] BaseGrays = { 0, 60, 128, 250 };

		// V = BASE tinted to #c08040, plus H added; H = BASE minus BASE tinted to #5030a0
		private const string Helper = "Graphic \"H\", 4, 1 { Patch \"BASE\", 0, 0 Patch \"BASE\", 0, 0 { Blend \"#5030a0\", 1.0 Style Subtract } }\n";
		private const string Variant = "Texture \"V\", 4, 1 { Patch \"BASE\", 0, 0 { Blend \"#c08040\", 1.0 } Graphic \"H\", 0, 0 { Blend \"#ffffff\" Style Add } }\n";
		private static readonly int[][] HelperRgb = { new[] { 0, 0, 0 }, new[] { 0, 12, 0 }, new[] { 48, 80, 0 }, new[] { 170, 202, 90 } };
		private static readonly int[][] VariantRgb = { new[] { 191, 127, 63 }, new[] { 191, 139, 63 }, new[] { 239, 208, 64 }, new[] { 255, 255, 154 } };
		// N = H + H (Add), V2 = BASE tinted to #c08040 plus N
		private static readonly int[][] NestedRgb = { new[] { 191, 127, 63 }, new[] { 191, 151, 63 }, new[] { 255, 255, 64 }, new[] { 255, 255, 244 } };

		private static KeyValuePair<string, byte[]> Grays(string path)
		{
			using(var image = new Bitmap(BaseGrays.Length, 1, PixelFormat.Format32bppArgb))
			using(var stream = new MemoryStream())
			{
				for(int x = 0; x < BaseGrays.Length; x++) image.SetPixel(x, 0, Color.FromArgb(255, BaseGrays[x], BaseGrays[x], BaseGrays[x]));
				image.Save(stream, ImageFormat.Png);
				return new KeyValuePair<string, byte[]>(path, stream.ToArray());
			}
		}

		private void ConfigureLayers(bool zandronum, bool mix = false)
		{
			var config = new Configuration();
			Assert.True(config.InputConfiguration("basegame = \"doom\"; engine = \"" + (zandronum ? "zandronum" : "gzdoom") + "\"; longtexturenames = true; formatinterface = \"DoomMapSetIO\"; mixtexturesflats = " + (mix ? "true" : "false") + "; zandronumtextureblend = " + (zandronum ? "true" : "false") + ";"));
			Set(General.Map, "config", new GameConfiguration(config));
		}

		// A logged warning updates the status bar's counter; give the fixture's bare window the two controls it touches,
		// and on .NET the unattached native window InvokeRequired reads (null on an uninitialized object; Mono has none)
		private static void AllowLoggedWarnings()
		{
			object window = typeof(General).GetField("mainwindow", Static)!.GetValue(null);
			Set(window, "blinkTimer", new System.Timers.Timer());
			Set(window, "warnsLabel", new System.Windows.Forms.ToolStripStatusLabel());
			FieldInfo native = typeof(System.Windows.Forms.Control).GetField("_window", Instance);
			if(Type.GetType("Mono.Runtime") == null && native != null && native.GetValue(window) == null)
				native.SetValue(window, Activator.CreateInstance(native.FieldType, Instance, null, new[] { window }, null));
		}

		// The same warning path without the window, where nothing else needs it
		private static T WithoutWindow<T>(Func<T> work)
		{
			object window = typeof(General).GetField("mainwindow", Static)!.GetValue(null);
			typeof(General).GetField("mainwindow", Static)!.SetValue(null, null);
			try { return work(); }
			finally { typeof(General).GetField("mainwindow", Static)!.SetValue(null, window); }
		}

		private static Bitmap Build(ImageData image, out List<ImageData.LogMessage> messages)
		{
			Assert.NotNull(image);
			messages = new List<ImageData.LogMessage>();
			return image.LocalGetLayerBitmap(messages);
		}

		private static void AssertRgb(Bitmap bmp, int[][] expected)
		{
			Assert.NotNull(bmp);
			Assert.Equal(expected.Length, bmp.Width);
			for(int x = 0; x < expected.Length; x++)
			{
				Color c = bmp.GetPixel(x, 0);
				Assert.Equal(string.Join(",", expected[x]) + ",255", c.R + "," + c.G + "," + c.B + "," + c.A);
			}
		}

		private static string Texts(IEnumerable<ImageData.LogMessage> messages) => string.Join(" | ", messages.Select(m => m.Type + ": " + m.Text));

		private static TexturesParser ParseText(string text, bool zandronum, bool reportskipped = false)
		{
			var data = new TextResourceData(new MemoryStream(System.Text.Encoding.ASCII.GetBytes(text)), new DataLocation(DataLocation.RESOURCE_DIRECTORY, string.Empty, false, false, false, new List<string>()), "TEXTURES");
			var parser = new TexturesParser { ZandronumTextureBlend = zandronum, ReportSkippedKeywords = reportskipped };
			Assert.True(parser.Parse(data, true), parser.ErrorDescription);
			return parser;
		}

		[Fact]
		public void GraphicDefinitionsAndLayersParseWithPatchProperties()
		{
			var parser = ParseText("Graphic \"_H\", 8, 8 { Patch \"A\", 0, 0 }\n"
				+ "Texture \"T\", 8, 8 { Graphic \"_H\", 1, 2 { FlipX FlipY Rotate 90 Alpha 0.7 Style Add Blend \"#102030\", 0.5 } Sprite \"SPRTA0\", 0, 0 { Alpha 0.3 Style Subtract Blend \"#ff0000\" } }\n", false, true);
			Assert.Equal("_H", Assert.Single(parser.Graphics).Name);
			Assert.Equal(TextureNamespace.GRAPHIC, parser.Graphics.Single().TextureNamespace);
			TextureStructure t = Assert.Single(parser.Textures);
			Assert.DoesNotContain(parser.Textures.Concat(parser.WallTextures).Concat(parser.Flats), x => x.Name == "_H");

			PatchStructure g = t.Patches.First(), s = t.Patches.Last();
			Assert.Equal(TextureLayerKind.Graphic, g.Kind);
			Assert.Equal(1, g.OffsetX); Assert.Equal(2, g.OffsetY);
			Assert.True(g.FlipX && g.FlipY);
			Assert.Equal(90, g.Rotation);
			Assert.Equal(TexturePathRenderStyle.ADD, g.RenderStyle);
			Assert.Equal(TexturePathBlendStyle.TINT, g.BlendStyle);
			Assert.Equal(127, (int)g.BlendColor.a);
			Assert.Equal(45875, g.AlphaFixed); // 0.7 * 65536 = 45875.2, truncated
			Assert.Equal(TextureLayerKind.Sprite, s.Kind);
			Assert.Equal(TexturePathRenderStyle.SUBTRACT, s.RenderStyle);
			Assert.Equal(TexturePathBlendStyle.BLEND, s.BlendStyle);
			Assert.Equal(19660, s.AlphaFixed); // 19660.8 truncated
			Assert.False(s.ZandronumRefused);
			// The composite editor keeps Graphic layers and lists Sprite ones as dropped
			Assert.DoesNotContain("graphic", t.SkippedKeywords);
			Assert.Contains("sprite", t.SkippedKeywords);
		}

		[Fact]
		public void ZandronumRoundsAlphaAndRefusesSpriteLayersWithAWarning()
		{
			var parser = WithoutWindow(() => ParseText("Texture \"T\", 8, 8 { Patch \"A\", 0, 0 { Alpha 0.7 } Patch \"A\", 0, 0 { Alpha 0.3 } Sprite \"SPRTA0\", 0, 0 }\n", true));
			var patches = parser.Textures.Single().Patches.ToList();
			Assert.Equal(45875, patches[0].AlphaFixed);
			Assert.Equal(19661, patches[1].AlphaFixed); // rounded, where UZDoom truncates to 19660
			Assert.True(patches[2].ZandronumRefused);
			Assert.Contains(map.Logger.GetErrors(0), e => e.Description.Contains("Sprite layers are UZDoom-only") && e.Description.Contains("line 1"));
		}

		[Fact]
		public void GraphicLayerStackMatchesTheEngineFormulasIncludingClamps()
		{
			ConfigureLayers(false);
			var data = Load(Archive(Grays("patches/BASE.png"), Text("TEXTURES", Helper + Variant
				+ "Graphic \"N\", 4, 1 { Graphic \"H\", 0, 0 Graphic \"H\", 0, 0 { Style Add } }\n"
				+ "Texture \"V2\", 4, 1 { Patch \"BASE\", 0, 0 { Blend \"#c08040\", 1.0 } Graphic \"N\", 0, 0 { Style Add } }\n")));
			using(Bitmap h = Build(data.GetLayerDefinition("H", TextureNamespace.GRAPHIC), out var hm)) { AssertRgb(h, HelperRgb); Assert.Empty(hm); }
			using(Bitmap v = Build(data.GetTextureImage("V"), out var vm)) { AssertRgb(v, VariantRgb); Assert.Empty(vm); }
			using(Bitmap v2 = Build(data.GetTextureImage("V2"), out var v2m)) { AssertRgb(v2, NestedRgb); Assert.Empty(v2m); }
		}

		[Fact]
		public void HelpersStayOutOfTheTextureListsAndAPatchLayerFallsBackToThem()
		{
			ConfigureLayers(false);
			var data = Load(Archive(Grays("patches/BASE.png"), Text("TEXTURES", Helper + "Texture \"PH\", 4, 1 { Patch \"H\", 0, 0 }\n")));
			Assert.DoesNotContain(Get<Dictionary<long, ImageData>>(data, "textures").Values, x => x.Name == "H");
			Assert.DoesNotContain(Get<Dictionary<long, ImageData>>(data, "flats").Values, x => x.Name == "H");
			using(Bitmap ph = Build(data.GetTextureImage("PH"), out var messages)) { AssertRgb(ph, HelperRgb); Assert.Empty(messages); }
		}

		[Fact]
		public void HelpersResolveBelowTheirUserAndAcrossLumps()
		{
			ConfigureLayers(false);
			// The user comes first in its own lump, the helper in a later lump
			var data = Load(Archive(Grays("patches/BASE.png"), Text("TEXTURES.a", Variant), Text("TEXTURES.z", Helper)));
			using(Bitmap v = Build(data.GetTextureImage("V"), out var messages)) { AssertRgb(v, VariantRgb); Assert.Empty(messages); }
		}

		[Fact]
		public void TheLaterInnerWadsHelperWins()
		{
			ConfigureLayers(false);
			byte[] early = File.ReadAllBytes(Wad("Graphic \"H\", 4, 1 { Patch \"BASE\", 0, 0 { Blend \"#000000\" } }\n"));
			byte[] late = File.ReadAllBytes(Wad(Helper));
			var data = Load(Archive(Grays("patches/BASE.png"), new KeyValuePair<string, byte[]>("a.wad", early), new KeyValuePair<string, byte[]>("b.wad", late), Text("TEXTURES", Variant)));
			using(Bitmap v = Build(data.GetTextureImage("V"), out var messages)) { AssertRgb(v, VariantRgb); Assert.Empty(messages); }
		}

		[Fact]
		public void AnInnerWadsHelperBeatsItsParentPk3s()
		{
			// The engines load an embedded wad after the pk3 holding it
			ConfigureLayers(false);
			byte[] inner = File.ReadAllBytes(Wad(Helper));
			var data = Load(Archive(Grays("patches/BASE.png"), new KeyValuePair<string, byte[]>("inner.wad", inner),
				Text("TEXTURES", "Graphic \"H\", 4, 1 { Patch \"BASE\", 0, 0 { Blend \"#000000\" } }\n" + Variant)));
			using(Bitmap v = Build(data.GetTextureImage("V"), out var messages)) { AssertRgb(v, VariantRgb); Assert.Empty(messages); }
		}

		[Fact]
		public void AnUnresolvableLayerIsDroppedWithAWarningAndTheRestDraw()
		{
			ConfigureLayers(false);
			var data = Load(Archive(Grays("patches/BASE.png"), Text("TEXTURES", Helper + "Texture \"V\", 4, 1 { Graphic \"NOSUCH\", 0, 0 Graphic \"H\", 0, 0 }\n")));
			ImageData image = data.GetTextureImage("V");
			using(Bitmap v = Build(image, out var messages))
			{
				AssertRgb(v, HelperRgb);
				var m = Assert.Single(messages);
				Assert.Equal(ErrorType.Warning, m.Type);
				Assert.True(m.DroppedLayer);
				Assert.Contains("NOSUCH", m.Text);
			}
			using(Bitmap partial = image.LocalGetBitmapOrNull(false)) Assert.NotNull(partial);
			Assert.Null(image.LocalGetBitmapOrNull(false, true));
		}

		[Fact]
		public void EveryLayerFailingIsAnErrorUnlessTheTextureIsOptional()
		{
			ConfigureLayers(false);
			var data = Load(Archive(Text("TEXTURES", "Texture \"V\", 4, 1 { Graphic \"NOSUCH\", 0, 0 }\nTexture Optional \"OPT\", 4, 1 { Graphic \"NOSUCH\", 0, 0 }\n")));
			Assert.Null(Build(data.GetTextureImage("V"), out var messages));
			Assert.Contains(messages, m => m.Type == ErrorType.Error && m.Text.Contains("No layer of texture"));
			using(Bitmap opt = Build(data.GetTextureImage("OPT"), out var optmessages))
			{
				Assert.NotNull(opt);
				Assert.Equal(0, opt.GetPixel(0, 0).A);
				Assert.DoesNotContain(optmessages, m => m.Type == ErrorType.Error);
			}
		}

		[Theory]
		[InlineData("A")]
		[InlineData("B")]
		public void ACycleFailsEveryMemberWhicheverLoadsFirstAndIsNeverCached(string first)
		{
			ConfigureLayers(false);
			var data = Load(Archive(Grays("patches/BASE.png"), Text("TEXTURES", "Graphic \"A\", 4, 1 { Graphic \"B\", 0, 0 }\nGraphic \"B\", 4, 1 { Graphic \"A\", 0, 0 }\n"
				+ "Texture \"OUT\", 4, 1 { Patch \"BASE\", 0, 0 Graphic \"A\", 0, 0 }\n")));
			string second = first == "A" ? "B" : "A";
			Assert.Null(Build(data.GetLayerDefinition(first, TextureNamespace.GRAPHIC), out var m1));
			Assert.Contains(m1, m => m.Type == ErrorType.Error && m.Text.Contains("circular"));
			Assert.Equal(0, data.LayerSources.Count);
			Assert.Null(Build(data.GetLayerDefinition(second, TextureNamespace.GRAPHIC), out var m2));
			Assert.Contains(m2, m => m.Type == ErrorType.Error && m.Text.Contains("circular"));
			// Outside the cycle a member is one dropped layer
			using(Bitmap outside = Build(data.GetTextureImage("OUT"), out var m3))
			{
				Assert.NotNull(outside);
				Assert.Equal(Color.FromArgb(255, 60, 60, 60).ToArgb(), outside.GetPixel(1, 0).ToArgb());
				Assert.DoesNotContain(m3, m => m.Type == ErrorType.Error);
				Assert.Contains(m3, m => m.DroppedLayer);
			}
			Assert.DoesNotContain(Get<Dictionary<object, LinkedListNode<KeyValuePair<object, LayerSource>>>>(data.LayerSources, "entries").Keys, k => k is TEXTURESImage);
		}

		// The layer cache hands every user of BASE the same pixels: a tinted use must not change what a plain use sees
		[Fact]
		public void TintedAndPlainUsesOfOneCachedLayerAgreeInEitherOrder()
		{
			ConfigureLayers(false);
			const string defs = "Texture \"T\", 4, 1 { Patch \"BASE\", 0, 0 { Blend \"#c08040\", 0.5 } }\nTexture \"P\", 4, 1 { Patch \"BASE\", 0, 0 }\n";
			var results = new List<Dictionary<string, int[]>>();
			foreach(string[] order in new[] { new[] { "T", "P", "T" }, new[] { "P", "T", "P" } })
			{
				var data = Load(Archive(Grays("patches/BASE.png"), Text("TEXTURES", defs)));
				var got = new Dictionary<string, int[]>();
				foreach(string name in order)
					using(Bitmap bmp = Build(data.GetTextureImage(name), out _))
					{
						int[] px = TEXTURESImage.BitmapToPixels(bmp);
						if(got.ContainsKey(name)) Assert.Equal(got[name], px);
						else got[name] = px;
					}
				Assert.True(data.LayerSources.Hits >= 2);
				results.Add(got);
			}
			for(int x = 0; x < BaseGrays.Length; x++)
				Assert.Equal(Color.FromArgb(255, BaseGrays[x], BaseGrays[x], BaseGrays[x]).ToArgb(), results[0]["P"][x]);
			Assert.Equal(results[0]["P"], results[1]["P"]);
			Assert.Equal(results[0]["T"], results[1]["T"]);
			Assert.NotEqual(results[0]["T"], results[0]["P"]);
		}

		[Fact]
		public void HelperWarningsReachTheParentOnACacheHitAsWellAsAMiss()
		{
			ConfigureLayers(false);
			var data = Load(Archive(Grays("patches/BASE.png"), Text("TEXTURES", "Graphic \"W\", 4, 1 { Patch \"BASE\", 0, 0 Patch \"GONE\", 0, 0 }\n"
				+ "Texture \"P1\", 4, 1 { Graphic \"W\", 0, 0 }\nTexture \"P2\", 4, 1 { Graphic \"W\", 0, 0 }\n")));
			List<ImageData.LogMessage> miss, hit;
			using(Bitmap p1 = Build(data.GetTextureImage("P1"), out miss)) Assert.NotNull(p1);
			long hits = data.LayerSources.Hits;
			using(Bitmap p2 = Build(data.GetTextureImage("P2"), out hit)) Assert.NotNull(p2);
			Assert.True(data.LayerSources.Hits > hits);
			Build(data.GetTextureImage("P1"), out var again)?.Dispose();
			foreach(var messages in new[] { miss, hit, again })
			{
				var m = Assert.Single(messages);
				Assert.Contains("GONE", m.Text);
				Assert.Equal(ErrorType.Warning, m.Type);
				Assert.True(m.DroppedLayer);
			}
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void SpriteLayersDrawOnUZDoomAndAreLeftOutUnderZandronum(bool zandronum)
		{
			ConfigureLayers(zandronum);
			AllowLoggedWarnings();
			var data = Load(Archive(Grays("patches/BASE.png"), Grays("sprites/SPRTA0.png"),
				Text("TEXTURES", "Texture \"S\", 4, 1 { Patch \"BASE\", 0, 0 { Blend \"#000000\" } Sprite \"SPRTA0\", 0, 0 }\n")));
			using(Bitmap s = Build(data.GetTextureImage("S"), out var messages))
			{
				int expected = zandronum ? 0 : 60;
				Assert.Equal(Color.FromArgb(255, expected, expected, expected).ToArgb(), s.GetPixel(1, 0).ToArgb());
				Assert.Empty(messages); // Zandronum's warning came at parse time
			}
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void AGraphicLayerFallsBackToMapTexturesAndFlatsOnlyWhenTheyMix(bool mix)
		{
			ConfigureLayers(false, mix);
			var data = Load(Archive(Grays("patches/BASE.png"), Grays("flats/FL.png"), Text("TEXTURES", "Texture \"WT\", 4, 1 { Patch \"BASE\", 0, 0 }\n"
				+ "Texture \"GV\", 4, 1 { Patch \"BASE\", 0, 0 { Blend \"#000000\" } Graphic \"WT\", 0, 0 { Style Add } }\n"
				+ "Texture \"GF\", 4, 1 { Patch \"BASE\", 0, 0 { Blend \"#000000\" } Graphic \"FL\", 0, 0 { Style Add } }\n")));
			foreach(var (name, layer) in new[] { ("GV", "WT"), ("GF", "FL") })
			{
				using(Bitmap v = Build(data.GetTextureImage(name), out var messages))
				{
					AssertRgb(v, BaseGrays.Select(g => mix ? new[] { g, g, g } : new[] { 0, 0, 0 }).ToArray());
					if(mix) Assert.Empty(messages);
					else Assert.True(Assert.Single(messages).DroppedLayer && messages[0].Text.Contains("\"" + layer + "\""), Texts(messages));
				}
			}
		}

		[Fact]
		public void TransformLayerMatchesTheBitmapFlipThenRotate()
		{
			using(var source = new Bitmap(3, 2, PixelFormat.Format32bppArgb))
			{
				for(int y = 0; y < 2; y++) for(int x = 0; x < 3; x++) source.SetPixel(x, y, Color.FromArgb(255, 40 * x, 100 * y, 7));
				int[] pixels = TEXTURESImage.BitmapToPixels(source);
				foreach(bool fx in new[] { false, true }) foreach(bool fy in new[] { false, true }) foreach(int rotate in new[] { 0, 90, 180, 270 })
				{
					using(var expected = (Bitmap)source.Clone())
					{
						// The pre-int[] renderer: RotateFlip for the flip, then RotateFlip for the rotation
						if(fx || fy) expected.RotateFlip(fx && fy ? RotateFlipType.RotateNoneFlipXY : fx ? RotateFlipType.RotateNoneFlipX : RotateFlipType.RotateNoneFlipY);
						if(rotate != 0) expected.RotateFlip(rotate == 90 ? RotateFlipType.Rotate90FlipNone : rotate == 180 ? RotateFlipType.Rotate180FlipNone : RotateFlipType.Rotate270FlipNone);
						int w = 3, h = 2;
						int[] got = TEXTURESImage.TransformLayer(pixels, ref w, ref h, fx, fy, rotate);
						Assert.Equal(expected.Width + "x" + expected.Height, w + "x" + h);
						Assert.Equal(TEXTURESImage.BitmapToPixels(expected), got);
					}
				}
			}
		}
	}

	// CompositeLayer and ApplyBlend against values worked out by hand from the zdoom-agent-docs
	// textures/concepts/patch-blocks.md tables (Blend, Compositing arithmetic)
	public class LayerArithmeticTests
	{
		private static int Argb(int a, int r, int g, int b) => (a << 24) | (r << 16) | (g << 8) | b;

		// Canvas (200; 100, 240, 30) everywhere. Layer at x = -1: its first pixel is clipped, then alpha 0, 128, 255
		// of (220, 50, 130). Alpha 0.5. Expected: canvas pixels 1 and 2 (pixel 0 and 3 stay the canvas).
		[Theory]
		[InlineData(TexturePathRenderStyle.COPY, 128, 220, 50, 130, 255, 220, 50, 130)]
		[InlineData(TexturePathRenderStyle.BLEND, 128, 160, 145, 80, 255, 160, 145, 80)]
		[InlineData(TexturePathRenderStyle.ADD, 128, 210, 255, 95, 255, 210, 255, 95)]
		[InlineData(TexturePathRenderStyle.SUBTRACT, 128, 0, 215, 0, 255, 0, 215, 0)]
		[InlineData(TexturePathRenderStyle.REVERSE_SUBTRACT, 128, 10, 0, 35, 255, 10, 0, 35)]
		[InlineData(TexturePathRenderStyle.MODULATE, 128, 86, 47, 15, 255, 86, 47, 15)]
		[InlineData(TexturePathRenderStyle.COPY_ALPHA, 128, 160, 144, 80, 255, 220, 50, 130)]
		[InlineData(TexturePathRenderStyle.COPY_NEW_ALPHA, 64, 220, 50, 130, 127, 220, 50, 130)]
		[InlineData(TexturePathRenderStyle.OVERLAY, 200, 160, 144, 80, 255, 220, 50, 130)]
		public void EveryStyleMatchesTheEngineOperators(TexturePathRenderStyle style, int a1, int r1, int g1, int b1, int a2, int r2, int g2, int b2)
		{
			int d = Argb(200, 100, 240, 30);
			int[] canvas = { d, d, d, d };
			int[] layer = { Argb(255, 1, 2, 3), Argb(0, 220, 50, 130), Argb(128, 220, 50, 130), Argb(255, 220, 50, 130) };
			TEXTURESImage.CompositeLayer(canvas, 4, 1, layer, 4, 1, -1, 0, style, 32768);
			Assert.Equal(new[] { d, Argb(a1, r1, g1, b1), Argb(a2, r2, g2, b2), d }, canvas);
		}

		[Fact]
		public void BlendMultipliesAndMixesInSixteenSixteenKeepingAlpha()
		{
			// Multiply by (200, 100, 51): 130 * 51 / 255 is exactly 26, the 16.16 factor gives 25
			int[] pixels = { Argb(128, 220, 50, 130) };
			TEXTURESImage.ApplyBlend(pixels, TexturePathBlendStyle.BLEND, new PixelColor(255, 200, 100, 51));
			Assert.Equal(Argb(128, 172, 19, 25), pixels[0]);
			// Mix toward (200, 100, 51) with stored amount 128: F = 32896
			pixels[0] = Argb(128, 220, 50, 130);
			TEXTURESImage.ApplyBlend(pixels, TexturePathBlendStyle.TINT, new PixelColor(128, 200, 100, 51));
			Assert.Equal(Argb(128, 209, 75, 90), pixels[0]);
		}

		// The engines' blend written out independently of LayerBlend (patch-blocks.md, Blend)
		private static int ReferenceBlend(int c, TexturePathBlendStyle style, PixelColor color)
		{
			int r = (c >> 16) & 255, g = (c >> 8) & 255, b = c & 255;
			if(style == TexturePathBlendStyle.BLEND)
			{
				r = r * (color.r * 65536 / 255) >> 16; g = g * (color.g * 65536 / 255) >> 16; b = b * (color.b * 65536 / 255) >> 16;
			}
			else if(style == TexturePathBlendStyle.TINT)
			{
				int f = color.a * 65536 / 255, inv = 65536 - f;
				r = (r * inv + color.r * f) >> 16; g = (g * inv + color.g * f) >> 16; b = (b * inv + color.b * f) >> 16;
			}
			else return c;
			return (c & unchecked((int)0xFF000000)) | (r << 16) | (g << 8) | b;
		}

		// The compositor blends each layer pixel as it reads it, because the layer may be the cache's shared array:
		// the result must equal blending a copy first, and the layer must be left as it was
		[Theory]
		[InlineData(TexturePathBlendStyle.NONE)]
		[InlineData(TexturePathBlendStyle.BLEND)]
		[InlineData(TexturePathBlendStyle.TINT)]
		public void BlendingWhileCompositingMatchesBlendingACopyAndLeavesTheLayer(TexturePathBlendStyle blend)
		{
			var color = new PixelColor(128, 200, 100, 51);
			int d = Argb(200, 100, 240, 30);
			int[] layer = { Argb(255, 1, 2, 3), Argb(0, 220, 50, 130), Argb(128, 220, 50, 130), Argb(255, 220, 50, 130) };
			int[] original = (int[])layer.Clone();
			foreach(TexturePathRenderStyle style in Enum.GetValues(typeof(TexturePathRenderStyle)))
			{
				int[] blended = layer.Select(c => ReferenceBlend(c, blend, color)).ToArray();
				int[] expected = { d, d, d, d };
				TEXTURESImage.CompositeLayer(expected, 4, 1, blended, 4, 1, -1, 0, style, 32768);
				int[] canvas = { d, d, d, d };
				TEXTURESImage.CompositeLayer(canvas, 4, 1, layer, 4, 1, -1, 0, style, 32768, new TEXTURESImage.LayerBlend(blend, color));
				Assert.Equal(expected, canvas);
				Assert.Equal(original, layer);
			}
		}

		// Composites draw into a locked bitmap, whose rows may be longer than the texture: the pitched canvas must match
		// the array canvas and never write past a row's width
		[Fact]
		public unsafe void APitchedCanvasMatchesTheArrayCanvasAndLeavesRowPaddingAlone()
		{
			const int w = 3, h = 2, pitch = 5, pad = 0x7E7E7E7E;
			int d = Argb(200, 100, 240, 30);
			int[] layer = { Argb(255, 10, 20, 30), Argb(128, 220, 50, 130), Argb(255, 1, 2, 3), Argb(64, 90, 80, 70), Argb(0, 5, 5, 5), Argb(255, 250, 0, 9) };
			var blend = new TEXTURESImage.LayerBlend(TexturePathBlendStyle.TINT, new PixelColor(128, 200, 100, 51));
			foreach(int px in new[] { -1, 0, 1, 2 })
			{
				int[] expected = Enumerable.Repeat(d, w * h).ToArray();
				TEXTURESImage.CompositeLayer(expected, w, h, layer, 3, 2, px, 1, TexturePathRenderStyle.BLEND, 32768, blend);
				int[] pitched = Enumerable.Repeat(pad, pitch * (h + 1)).ToArray();
				for(int y = 0; y < h; y++) for(int x = 0; x < w; x++) pitched[y * pitch + x] = d;
				fixed(int* c = pitched) TEXTURESImage.CompositeLayer(c, pitch, w, h, layer, 3, 2, px, 1, TexturePathRenderStyle.BLEND, 32768, blend);
				for(int y = 0; y < h + 1; y++)
					for(int x = 0; x < pitch; x++)
						Assert.Equal(y < h && x < w ? expected[y * w + x] : pad, pitched[y * pitch + x]);
			}
		}
	}

	public class LayerSourceCacheTests
	{
		private static LayerSource Pixels(params int[] values) => new LayerSource(values.Length, 1, values, new List<ImageData.LogMessage>(), null, true);

		private static LayerSource Get(LayerSourceCache cache, object key, Func<LayerSource> make, ref int builds)
		{
			int count = 0;
			LayerSource result = cache.GetOrBuild(key, (out bool cacheable) => { cacheable = true; count++; return make(); });
			builds += count;
			return result;
		}

		// Hand-outs are shared, never copied: a copy per hit was most of a large session's large-object allocations
		[Fact]
		public void AHitHandsOutTheStoredEntry()
		{
			var cache = new LayerSourceCache();
			int builds = 0;
			LayerSource first = Get(cache, "k", () => Pixels(1, 2, 3), ref builds);
			LayerSource second = Get(cache, "k", () => Pixels(7, 7, 7), ref builds);
			Assert.Equal(1, builds);
			Assert.Same(first, second);
			Assert.Equal(new[] { 1, 2, 3 }, second.Pixels);
			Assert.Equal(1, cache.Hits); Assert.Equal(1, cache.Misses);
		}

		[Fact]
		public void TheLeastRecentlyUsedEntryIsEvictedUnderTheCap()
		{
			var cache = new LayerSourceCache(32); // two 4-pixel entries
			int builds = 0;
			Get(cache, "a", () => Pixels(1, 1, 1, 1), ref builds);
			Get(cache, "b", () => Pixels(2, 2, 2, 2), ref builds);
			Get(cache, "a", () => Pixels(0, 0, 0, 0), ref builds); // a is now the newest
			Get(cache, "c", () => Pixels(3, 3, 3, 3), ref builds);
			Assert.Equal(3, builds);
			Assert.Equal(2, cache.Count);
			Assert.Equal(32, cache.Bytes);
			Assert.Equal(new[] { 1, 1, 1, 1 }, Get(cache, "a", () => Pixels(0, 0, 0, 0), ref builds).Pixels);
			Get(cache, "b", () => Pixels(2, 2, 2, 2), ref builds);
			Assert.Equal(4, builds); // b was evicted, a was not
			// An entry bigger than the whole cache is never stored
			Get(cache, "big", () => Pixels(new int[9]), ref builds);
			Assert.Equal(32, cache.Bytes);
		}

		[Fact]
		public void ReplacingAnEntryKeepsTheByteCountRight()
		{
			var cache = new LayerSourceCache();
			MethodInfo store = typeof(LayerSourceCache).GetMethod("Store", BindingFlags.Instance | BindingFlags.NonPublic)!;
			store.Invoke(cache, new object[] { "k", Pixels(1, 2, 3, 4) });
			store.Invoke(cache, new object[] { "k", Pixels(1, 2) });
			Assert.Equal(1, cache.Count);
			Assert.Equal(8, cache.Bytes);
		}

		[Fact]
		public void ConcurrentMissesOnOneKeyBuildOnce()
		{
			var cache = new LayerSourceCache();
			var waiting = (Dictionary<Thread, object>)typeof(LayerSourceCache).GetField("waiting", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cache)!;
			object sync = typeof(LayerSourceCache).GetField("sync", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cache)!;
			int builds = 0;
			var building = new ManualResetEventSlim();
			var release = new ManualResetEventSlim();
			LayerSource a = null, b = null;
			LayerSourceBuilder build = (out bool cacheable) =>
			{
				cacheable = true;
				Interlocked.Increment(ref builds);
				building.Set();
				release.Wait(10000);
				return Pixels(5, 6);
			};
			var first = new Thread(() => a = cache.GetOrBuild("k", build));
			var second = new Thread(() => b = cache.GetOrBuild("k", build));
			first.Start();
			Assert.True(building.Wait(10000));
			second.Start();
			// Release the build only once the second thread waits on it
			var deadline = DateTime.UtcNow.AddSeconds(10);
			while(true)
			{
				lock(sync) if(waiting.Count == 1) break;
				Assert.True(DateTime.UtcNow < deadline, "second thread never waited");
				Thread.Sleep(5);
			}
			release.Set();
			Assert.True(first.Join(10000) && second.Join(10000));
			Assert.Equal(1, builds);
			Assert.Equal(new[] { 5, 6 }, a.Pixels);
			Assert.Equal(new[] { 5, 6 }, b.Pixels);
			Assert.Same(a, b);
		}

		// Thread 1 builds "a" and needs "b" while thread 2 builds "b" and needs "a": whichever asks second must build
		// its key itself instead of waiting, and an uncacheable build is never stored
		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void BuildersNeedingEachOthersKeysBothFinish(bool cacheable)
		{
			var cache = new LayerSourceCache();
			int builds = 0;
			var started = new CountdownEvent(2);
			LayerSourceBuilder Leaf(int value) => (out bool c) => { c = cacheable; Interlocked.Increment(ref builds); return Pixels(value); };
			LayerSourceBuilder Outer(int value, string other, int othervalue, Action<LayerSource> inner) => (out bool c) =>
			{
				c = cacheable;
				Interlocked.Increment(ref builds);
				started.Signal();
				started.Wait(10000); // an Assert here would throw on a worker thread
				inner(cache.GetOrBuild(other, Leaf(othervalue)));
				return Pixels(value);
			};
			LayerSource a = null, b = null, aInner = null, bInner = null;
			var t1 = new Thread(() => a = cache.GetOrBuild("a", Outer(1, "b", 2, s => aInner = s))) { IsBackground = true };
			var t2 = new Thread(() => b = cache.GetOrBuild("b", Outer(2, "a", 1, s => bInner = s))) { IsBackground = true };
			t1.Start();
			t2.Start();
			Assert.True(t1.Join(10000) && t2.Join(10000), "the builders deadlocked");
			Assert.Equal(new[] { 1 }, a.Pixels);
			Assert.Equal(new[] { 2 }, b.Pixels);
			Assert.Equal(new[] { 2 }, aInner.Pixels);
			Assert.Equal(new[] { 1 }, bInner.Pixels);
			// Two outer builds, plus the second asker's own build; uncached, the waiter also builds after its wait
			Assert.Equal(cacheable ? 3 : 4, builds);
			Assert.Equal(cacheable ? 2 : 0, cache.Count);
		}

		[Fact]
		public void ClearAndDisableEmptyIt()
		{
			var cache = new LayerSourceCache();
			int builds = 0;
			Get(cache, "a", () => Pixels(1), ref builds);
			Get(cache, "b", () => Pixels(2), ref builds);
			cache.Clear();
			Assert.Equal(0, cache.Count); Assert.Equal(0, cache.Bytes);
			cache.Enabled = false;
			Get(cache, "a", () => Pixels(1), ref builds);
			Get(cache, "a", () => Pixels(1), ref builds);
			Assert.Equal(4, builds);
			Assert.Equal(0, cache.Count);
		}
	}
}
