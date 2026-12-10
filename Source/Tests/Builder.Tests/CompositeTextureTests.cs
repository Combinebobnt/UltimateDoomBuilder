using System.Drawing;
using System.Globalization;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Windows;
using CodeImp.DoomBuilder.ZDoom;

namespace Builder.Tests
{
	[Collection("GeneralStatics")]
	public class CompositeTextureTests
	{
		[Fact]
		public void WriterHasStableTextAndOmitsHiddenLayers()
		{
			var model = new CompositeTexture { Namespace = TextureNamespace.WALLTEXTURE, Name = "COMP", Width = 48, Height = 37, XScale = 0.5f, YScale = 2, XOffset = -7, YOffset = 4, WorldPanning = true, Optional = true };
			model.Layers.Add(new CompositeLayer { Name = "BASE" });
			model.Layers.Add(new CompositeLayer { Name = "HIDDEN", Hidden = true });
			model.Layers.Add(new CompositeLayer { Name = "patches/Green Panel.png", X = -3, Y = 11, FlipX = true, FlipY = true, Rotation = 270, Alpha = 0.75f, RenderStyle = TexturePathRenderStyle.BLEND, BlendStyle = TexturePathBlendStyle.BLEND, BlendColor = Color.FromArgb(1, 15, 255) });
			const string golden = "WallTexture Optional \"COMP\", 48, 37\n{\n\tXScale 0.5\n\tYScale 2\n\tOffset -7, 4\n\tWorldPanning\n\tPatch \"BASE\", 0, 0\n\tPatch \"patches/Green Panel.png\", -3, 11\n\t{\n\t\tFlipX\n\t\tFlipY\n\t\tRotate 270\n\t\tAlpha 0.75\n\t\tStyle translucent\n\t\tBlend \"#010FFF\"\n\t}\n}\n";
			var previous = CultureInfo.CurrentCulture;
			try
			{
				CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
				Assert.Equal(golden, model.Write());
				Assert.Equal(golden, CompositeTexture.Parse(golden).Write());
			}
			finally { CultureInfo.CurrentCulture = previous; }
		}

		[Theory]
		[InlineData(TextureNamespace.TEXTURE)]
		[InlineData(TextureNamespace.WALLTEXTURE)]
		[InlineData(TextureNamespace.FLAT)]
		public void SupportedPropertiesSurviveParsingWithoutRendererSimplifications(TextureNamespace ns)
		{
			var model = new CompositeTexture { Name = "DEMO", Namespace = ns, NullTexture = true, Optional = true, XScale = 3.5f, YScale = 1.25f, XOffset = 4, YOffset = -17, WorldPanning = true };
			foreach(TexturePathRenderStyle style in Enum.GetValues(typeof(TexturePathRenderStyle)))
				model.Layers.Add(new CompositeLayer { Name = "FRONT", RenderStyle = style, BlendStyle = TexturePathBlendStyle.TINT, TintAmount = (byte)(1 + 30 * (int)style), BlendColor = Color.FromArgb(93, 17, 134), Rotation = 180 });
			var parsed = CompositeTexture.Parse(model.Write());
			Assert.Equal(ns, parsed.Namespace);
			Assert.True(parsed.WorldPanning && parsed.Optional && parsed.NullTexture);
			Assert.Equal(model.XScale, parsed.XScale); Assert.Equal(model.YScale, parsed.YScale);
			Assert.Equal(model.XOffset, parsed.XOffset); Assert.Equal(model.YOffset, parsed.YOffset);
			Assert.Equal(model.Layers.Count, parsed.Layers.Count);
			for(int i = 0; i < model.Layers.Count; i++)
			{
				Assert.Equal(model.Layers[i].RenderStyle, parsed.Layers[i].RenderStyle);
				Assert.Equal(TexturePathBlendStyle.TINT, parsed.Layers[i].BlendStyle);
				Assert.Equal(model.Layers[i].TintAmount, parsed.Layers[i].TintAmount);
				Assert.Equal(model.Layers[i].BlendColor.ToArgb(), parsed.Layers[i].BlendColor.ToArgb());
			}
			Assert.Equal(model.Write(), parsed.Write());
		}

		[Fact]
		public void FixedPointOutputRejectsScalesThatWouldDisappearOrOverflow()
		{
			var model = new CompositeTexture { XScale = 0.000001f };
			Assert.Throws<InvalidOperationException>(() => model.Write());
			var entry = new GeneratedEntry { Name = "TEST" };
			Assert.Throws<FormatException>(() => entry.Definition = "Texture TEST, 32, 32 { XScale 0.000001 }");
			model.XScale = -1f / 65536;
			Assert.Contains("XScale", model.Write());
			model.YScale = 32768;
			Assert.Throws<InvalidOperationException>(() => model.Write());
		}

		[Fact]
		public void RefusesNamesThatCannotBeWrittenAsSingleTokens()
		{
			var model = new CompositeTexture();
			model.Layers.Add(new CompositeLayer { Name = "A\"B" });
			Assert.Throws<InvalidOperationException>(() => model.Write());
		}
	}

	// Reuse the loaded-resource fixture to exercise the same image identities the browser returns.
	public partial class ResourceImageRegistrationTests
	{
		private static GeneratedManifest ProposedComposite(string name, string layer)
		{
			var manifest = new GeneratedManifest();
			manifest.Entries.Add(new GeneratedEntry { Name = name, Kind = GeneratedEntryKind.Composite, Definition = "Texture " + name + ", 4, 4 { Patch " + layer + ", 0, 0 }" });
			return manifest;
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void SaveChecksTheProposedTextureAcrossResourceBoundaries(bool physicalPatch)
		{
			Configure("gzdoom", true);
			var link = Text("TEXTURES", "Texture LINK, 4, 4 { Patch OLD, 0, 0 }");
			var earlier = physicalPatch ? Archive(link, Image("patches/OLD.png"), Image("patches/BASE.png")) : Archive(link, Image("patches/BASE.png"));
			var pack = Archive(Text("TEXTURES", "Texture OLD, 4, 4 { Patch BASE, 0, 0 }"));
			Load(earlier, pack);
			var proposed = ProposedComposite("OLD", "LINK");
			// The old OLD still ends at BASE, so the edited pixels alone cannot detect the cycle.
			using(var preview = CompositeTexture.Parse(proposed.Find("OLD").Definition).CreatePreview())
				Assert.Equal(Color.White.ToArgb(), preview.GetPixel(0, 0).ToArgb());
			string error = CompositeTexture.DependencyRefusal(proposed, "OLD", pack.Location.location);
			if(physicalPatch) Assert.Null(error); // An actual patch beats the texture of the same name.
			else Assert.Contains("circular", error);
		}

		[Theory]
		[InlineData("zandronum", "MAPDEF", true)]
		[InlineData("zandronum", "MAPRAW", true)]
		[InlineData("zandronum", "EARLY", false)]
		[InlineData("gzdoom", "MAPDEF", false)]
		public void SaveChecksWhichResourceSuppliesALayer(string engine, string layer, bool refuse)
		{
			Configure(engine, true);
			var earlier = Archive(Image("patches/EARLY.png"));
			string path = Wad("Texture MAPDEF, 4, 4 { Patch EARLY, 0, 0 }");
			using(var wad = new CodeImp.DoomBuilder.IO.WAD(path))
			{
				byte[] png = Image("MAPRAW").Value;
				wad.Insert("MAPRAW", 0, png.Length).Stream.Write(png, 0, png.Length);
			}
			var later = new WADReader(new DataLocation(DataLocation.RESOURCE_WAD, path, false, false, false, null), General.Map.Config, true);
			readers.Add(later);
			Load(earlier, later);
			Set(General.Map, "filepathname", path);
			string error = CompositeTexture.DependencyRefusal(ProposedComposite("NEW", layer), "NEW", Path.Combine(directory, "generated.wad"));
			if(refuse) { Assert.Contains("map WAD", error); Assert.Contains("separate resource", error); }
			else Assert.Null(error);
		}

		[Fact]
		public void SaveAcceptsAPatchOnlyTheSamePackWriteAdds()
		{
			Configure("zandronum", true);
			Load(Archive(Image("patches/BASE.png")));
			var manifest = new GeneratedManifest();
			manifest.Entries.Add(new GeneratedEntry { Name = "LB000001", Kind = GeneratedEntryKind.Composite,
				Definition = "Texture LB000001, 4, 4 { Patch BASE, 0, 0 Patch LP000001, 0, 0 { Style Modulate } }" });
			string pack = Path.Combine(directory, "generated.wad");
			Assert.Contains("Cannot verify the resource supplying layer LP000001", CompositeTexture.DependencyRefusal(manifest, "LB000001", pack));
			Assert.Null(CompositeTexture.DependencyRefusal(manifest, "LB000001", pack, new HashSet<string> { "LP000001" }));
		}

		[Fact]
		public void DraftSaveIsBoundToItsOriginalMapAndFormat()
		{
			Load(Archive(Image("patches/BASE.png")));
			Set(General.Map, "options", new MapOptions { CurrentName = "MAP01" });
			var model = new CompositeTexture();
			model.Layers.Add(new CompositeLayer { Name = "BASE" });
			using(var form = new CompositeTextureForm(model))
			{
				var refusal = typeof(CompositeTextureForm).GetMethod("SaveRefusal", Instance);
				Assert.Null(refusal.Invoke(form, null)); // Classic configs can now save the flattened draft.
				Set(General.Map.Config, "generatedtextures", GeneratedOutputFormat.ZDoom);
				Assert.Null(refusal.Invoke(form, null));
				Set(General.Map, "options", new MapOptions { CurrentName = "MAP02" });
				Assert.Contains("original map", (string)refusal.Invoke(form, null));
			}
		}

		[Fact]
		public void CompositePreviewRefusesRecursiveLayers()
		{
			Configure("gzdoom", true);
			Load(Archive(Text("TEXTURES", "Texture FIRST, 4, 4 { Patch NEXT, 0, 0 }\nTexture NEXT, 4, 4 { Patch FIRST, 0, 0 }")));
			var model = new CompositeTexture();
			model.Layers.Add(new CompositeLayer { Name = "FIRST" });
			Assert.Throws<InvalidOperationException>(() => model.CreatePreview());
		}

		[Fact]
		public void CompositeCopyReopensItsDefiningResourceAndReportsOnlyDroppedKeywords()
		{
			var first = Archive(Text("TEXTURES", "Texture COMP, 2, 2 { Patch WRONG, 0, 0 }"));
			var last = Archive(Image("patches/Base.png", 2, 2), Text("TEXTURES", "Texture OTHER, 4, 4 { NoTrim }\nTexture COMP, 4, 4 { NoDecals Patch \"patches/Base.png\", 1, 0 { Translation desaturate, 8 FlipX Style Overlay UseOffsets } }"));
			var data = Load(first, last);
			var original = data.GetTextureImage("COMP");
			var copy = CompositeTexture.FromImage(original);
			Assert.Equal("nodecals,translation,useoffsets", string.Join(",", copy.SkippedKeywords));
			Assert.Equal(4, copy.Width);
			var layer = Assert.Single(copy.Layers);
			Assert.Equal("patches/Base.png", layer.Name);
			Assert.True(layer.FlipX);
			Assert.Equal(TexturePathRenderStyle.OVERLAY, layer.RenderStyle);
			layer.X = 2;
			Assert.Equal(1, CompositeTexture.FromImage(original).Layers[0].X);
			using(var preview = copy.CreatePreview())
			{
				Assert.Equal(0, preview.GetPixel(1, 0).A);
				Assert.Equal(Color.White.ToArgb(), preview.GetPixel(2, 0).ToArgb());
			}
			layer.Hidden = true;
			using(var preview = copy.CreatePreview()) Assert.Equal(0, preview.GetPixel(2, 0).A);
		}

		[Fact]
		public void CompositeCopyKeepsClassicPatchOrderAndOffsets()
		{
			using(var image = new TextureImage("TEXTURE1", "WALL", 64, 24, 0.5f, 2f, true))
			{
				image.AddPatch(new TexturePatch("A", 3, -4));
				image.AddPatch(new TexturePatch("B", -12, 5));
				image.AddPatch(new TexturePatch("A", 6, 0));
				var copy = CompositeTexture.FromImage(image);
				Assert.Equal("WallTexture \"WALL\", 64, 24\n{\n\tXScale 2\n\tYScale 0.5\n\tWorldPanning\n\tPatch \"A\", 3, -4\n\tPatch \"B\", -12, 5\n\tPatch \"A\", 6, 0\n}\n", copy.Write());
			}
		}

		[Fact]
		public void CompositeCopyOfOrdinaryImageStartsWithOneLayer()
		{
			var data = Load(Archive(Image("textures/Single.png", 3, 7)));
			var image = data.GetTextureImage("textures/Single.png");
			var copy = CompositeTexture.FromImage(image);
			Assert.Equal(image.Name, Assert.Single(copy.Layers).Name);
			Assert.Equal(3, copy.Width); Assert.Equal(7, copy.Height);
			Assert.Equal(0, copy.Layers[0].X); Assert.Equal(0, copy.Layers[0].Y);
		}
	}
}
