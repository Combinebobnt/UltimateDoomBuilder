using System.Drawing;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.ZDoom;

namespace Builder.Tests
{
	// The composite editor's model, writer, flatten and dependency walk with TEXTURES Graphic layers.
	public partial class ResourceImageRegistrationTests
	{
		private static GeneratedManifest Proposed(params string[] definitions)
		{
			var manifest = new GeneratedManifest();
			foreach(string definition in definitions)
			{
				string name = definition.Split(' ')[1].TrimEnd(',').Trim('"');
				manifest.Entries.Add(new GeneratedEntry { Name = name, Kind = GeneratedEntryKind.Composite, Definition = definition });
			}
			return manifest;
		}

		private string Refusal(GeneratedManifest manifest, CompositeTexture.CompositeDefinitionCache cache = null)
		{
			return CompositeTexture.DependencyRefusal(manifest, manifest.Entries[0].Name, Path.Combine(directory, "generated.wad"), null, cache);
		}

		// A later WAD loaded as the map, holding a TEXTURES lump and raw lumps
		private WADReader MapWad(string textures, params string[] rawlumps)
		{
			string path = Wad(textures);
			using(var wad = new WAD(path))
				foreach(string lump in rawlumps)
				{
					byte[] png = Image(lump).Value;
					wad.Insert(lump, 0, png.Length).Stream.Write(png, 0, png.Length);
				}
			var reader = new WADReader(new DataLocation(DataLocation.RESOURCE_WAD, path, false, false, false, null), General.Map.Config, true);
			readers.Add(reader);
			Set(General.Map, "filepathname", path);
			return reader;
		}

		private static int[] Pixels(Bitmap bitmap)
		{
			var result = new int[bitmap.Width * bitmap.Height];
			for(int y = 0; y < bitmap.Height; y++)
				for(int x = 0; x < bitmap.Width; x++) result[y * bitmap.Width + x] = bitmap.GetPixel(x, y).ToArgb();
			return result;
		}

		[Fact]
		public void GraphicLayersRoundTripWithTheirPropertiesAndSpriteLayersStayDropped()
		{
			const string text = "Texture \"T\", 8, 8\n{\n\tPatch \"BASE\", 0, 0\n\tGraphic \"_0EH00\", 1, 2\n\t{\n\t\tFlipX\n\t\tAlpha 0.5\n\t\tStyle add\n\t\tBlend \"#102030\"\n\t}\n}\n";
			var model = CompositeTexture.Parse(text);
			Assert.Empty(model.SkippedKeywords);
			Assert.Equal(TextureLayerKind.Graphic, model.Layers[1].Kind);
			Assert.Equal(text, model.Write());

			var dropped = CompositeTexture.Parse("Texture \"T\", 8, 8 { Graphic \"G\", 0, 0 Sprite \"SPRTA0\", 0, 0 }");
			Assert.Equal("G", Assert.Single(dropped.Layers).Name);
			Assert.Equal("sprite", Assert.Single(dropped.SkippedKeywords));
		}

		[Fact]
		public void AGraphicLayerHasNoLayerSourceInEitherOutput()
		{
			var model = new CompositeTexture { Name = "T", Width = 4, Height = 1 };
			var layer = new CompositeLayer { Name = "BASE", Source = CompositeLayerSource.Wall };
			model.Layers.Add(layer);
			layer.Kind = TextureLayerKind.Graphic;
			Assert.Equal(CompositeLayerSource.Automatic, layer.Source);
			layer.Source = CompositeLayerSource.Wall;
			Assert.Contains("no layer source", Assert.Throws<InvalidOperationException>(() => model.Write()).Message);
			Assert.Contains("no layer source", Assert.Throws<InvalidOperationException>(() => model.Write(true)).Message);
			Assert.Contains("no layer source", Assert.Throws<InvalidOperationException>(() => model.CreatePreview(true)).Message);
		}

		[Fact]
		public void FromImageKeepsAVariantsGraphicLayersAndFindsARegistryHelper()
		{
			ConfigureLayers(false);
			var data = Load(Archive(Grays("patches/BASE.png"), Text("TEXTURES", Helper + Variant)));
			var variant = CompositeTexture.FromImage(data.GetTextureImage("V"));
			Assert.Empty(variant.SkippedKeywords);
			Assert.Equal(new[] { TextureLayerKind.Patch, TextureLayerKind.Graphic }, variant.Layers.Select(l => l.Kind).ToArray());
			Assert.Equal("H", variant.Layers[1].Name);
			var helper = CompositeTexture.FromImage(data.GetLayerDefinition("H", TextureNamespace.GRAPHIC));
			Assert.Equal("H", helper.Name);
			Assert.Equal(2, helper.Layers.Count);
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void ClassicFlattenDrawsGraphicLayersAsTheZDoomPreviewDoes(bool mix)
		{
			ConfigureLayers(false, mix);
			// Classic flatten used to look H up as a patch, wall or flat only, and dropped it
			var data = Load(Archive(Grays("patches/BASE.png"), Text("TEXTURES", Helper + Variant)));
			var model = CompositeTexture.FromImage(data.GetTextureImage("V"));
			model.Name = "COPY";
			using(var zdoom = model.CreatePreview())
			using(var classic = model.CreatePreview(true, true))
			{
				Assert.Equal(Pixels(zdoom), Pixels(classic));
				AssertRgb(classic, VariantRgb);
			}
		}

		[Theory]
		[InlineData("zandronum")]
		[InlineData("gzdoom")]
		public void AVariantWithAnEarlierHelperPassesTheDependencyCheck(string engine)
		{
			ConfigureLayers(engine == "zandronum", true);
			Load(Archive(Grays("patches/BASE.png"), Text("TEXTURES", Helper + Variant)));
			Assert.Null(Refusal(Proposed("Texture NEW, 4, 1 { Patch V, 0, 0 }")));
			Assert.Null(Refusal(Proposed("Texture NEW, 4, 1 { Graphic H, 0, 0 }")));
		}

		[Theory]
		[InlineData("zandronum", true)]
		[InlineData("gzdoom", false)]
		public void AHelperOnlyInTheMapWadIsRefusedUnderZandronum(string engine, bool refuse)
		{
			ConfigureLayers(engine == "zandronum", true);
			var earlier = Archive(Grays("patches/BASE.png"), Text("TEXTURES", Variant));
			Load(earlier, MapWad(Helper));
			string error = Refusal(Proposed("Texture NEW, 4, 1 { Patch V, 0, 0 }"));
			if(refuse) Assert.Contains("map WAD", error);
			else Assert.Null(error);
		}

		[Fact]
		public void TheWalkRefusesWhatItCannotFollowThroughHelpers()
		{
			ConfigureLayers(false, true);
			Load(Archive(Grays("patches/BASE.png"), Grays("sprites/SPRTA0.png"), Text("TEXTURES", Helper
				+ "Graphic \"HR\", 4, 1 { Patch \"NEW\", 0, 0 }\n"
				+ "Graphic \"HS\", 4, 1 { Sprite \"SPRTA0\", 0, 0 }\n"
				+ "Graphic \"A\", 4, 1 { Graphic \"B\", 0, 0 }\nGraphic \"B\", 4, 1 { Graphic \"A\", 0, 0 }\n")));
			Assert.Contains("Cannot verify the resource supplying layer NOSUCH", Refusal(Proposed("Texture NEW, 4, 1 { Graphic NOSUCH, 0, 0 }")));
			Assert.Contains("both a generated definition and a graphic definition",
				Refusal(Proposed("Texture NEW, 4, 1 { Graphic H, 0, 0 }", "Texture H, 4, 1 { Patch BASE, 0, 0 }")));
			Assert.Contains("circular", Refusal(Proposed("Texture NEW, 4, 1 { Graphic HR, 0, 0 }")));
			Assert.Contains("unsupported: sprite", Refusal(Proposed("Texture NEW, 4, 1 { Graphic HS, 0, 0 }")));
			Assert.Contains("circular", Refusal(Proposed("Texture NEW, 4, 1 { Graphic A, 0, 0 }")));
		}

		[Fact]
		public void ALayerNamingItsOwnDefinitionMovesOnInsteadOfClosingACycle()
		{
			ConfigureLayers(false, true);
			// SELF's own layer is the same-named texture underneath; GS's Graphic GS skips itself and finds the GS lump
			Load(Archive(Grays("patches/BASE.png"), Grays("patches/GS.png"), Text("TEXTURES",
				"Texture \"SELF\", 4, 1 { Patch \"SELF\", 0, 0 }\nGraphic \"GS\", 4, 1 { Graphic \"GS\", 0, 0 }\n")));
			Assert.Null(Refusal(Proposed("Texture NEW, 4, 1 { Patch SELF, 0, 0 }")));
			Assert.Null(Refusal(Proposed("Texture NEW, 4, 1 { Graphic GS, 0, 0 }")));
		}

		[Fact]
		public void UnderZandronumAWadInsideAPk3LoadsWithItsParent()
		{
			ConfigureLayers(true, true);
			byte[] inner = File.ReadAllBytes(Wad(Helper + Variant));
			Load(Archive(Grays("patches/BASE.png"), new KeyValuePair<string, byte[]>("inner.wad", inner)));
			Assert.Null(Refusal(Proposed("Texture NEW, 4, 1 { Patch V, 0, 0 }")));
		}

		[Fact]
		public void AStoredLayerSourceOnAGraphicLayerIsRefusedWhenRead()
		{
			Assert.Throws<FormatException>(() => CompositeTexture.Parse("// UDB layer sources: Wall\nTexture \"T\", 4, 1 { Graphic \"H\", 0, 0 }"));
			Assert.Equal(CompositeLayerSource.Wall, CompositeTexture.Parse("// UDB layer sources: Wall\nTexture \"T\", 4, 1 { Patch \"H\", 0, 0 }").Layers[0].Source);
		}

		[Fact]
		public void UnderZandronumAHelperMayNotNeedAGeneratedLayer()
		{
			ConfigureLayers(true, true);
			Load(Archive(Grays("patches/BASE.png"), Text("TEXTURES", "Graphic \"HG\", 4, 1 { Patch \"GEN\", 0, 0 }\n")));
			Assert.Contains("separate resource needs generated layer GEN",
				Refusal(Proposed("Texture NEW, 4, 1 { Graphic HG, 0, 0 }", "Texture GEN, 4, 1 { Patch BASE, 0, 0 }")));
		}

		// H is a helper in an earlier archive and a raw lump in the map WAD: the kind picks which one each walk loop reaches
		[Theory]
		[InlineData("Texture NEW, 4, 1 { Graphic H, 0, 0 }", null, false)]
		[InlineData("Texture NEW, 4, 1 { Patch H, 0, 0 }", null, true)]
		[InlineData("Texture NEW, 4, 1 { Patch MID, 0, 0 }", "Texture MID, 4, 1 { Graphic H, 0, 0 }", false)]
		[InlineData("Texture NEW, 4, 1 { Patch MID, 0, 0 }", "Texture MID, 4, 1 { Patch H, 0, 0 }", true)]
		[InlineData("Texture NEW, 4, 1 { Patch VG, 0, 0 }", null, false)]
		[InlineData("Texture NEW, 4, 1 { Patch VP, 0, 0 }", null, true)]
		public void TheWalkCarriesEachLayersKind(string root, string second, bool refuse)
		{
			ConfigureLayers(true, true);
			var earlier = Archive(Grays("patches/BASE.png"), Text("TEXTURES", Helper
				+ "Texture \"VG\", 4, 1 { Graphic \"H\", 0, 0 }\nTexture \"VP\", 4, 1 { Patch \"H\", 0, 0 }\n"));
			Load(earlier, MapWad("Texture \"MW\", 4, 1 { Patch \"BASE\", 0, 0 }\n", "H"));
			string error = Refusal(second == null ? Proposed(root) : Proposed(root, second));
			if(refuse) Assert.Contains("map WAD", error);
			else Assert.Null(error);
		}

		[Theory]
		[InlineData("zandronum", true)]
		[InlineData("gzdoom", false)]
		public void UnderZandronumAHelperMustLoadBeforeItsUser(string engine, bool refuse)
		{
			ConfigureLayers(engine == "zandronum", true);
			Load(Archive(Grays("patches/BASE.png"), Text("TEXTURES", Variant)), Archive(Text("TEXTURES", Helper)));
			string error = Refusal(Proposed("Texture NEW, 4, 1 { Patch V, 0, 0 }"));
			if(refuse) Assert.Contains("later resource", error);
			else Assert.Null(error);
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void WithoutMixingAGraphicLayerNeverReachesAGeneratedEntry(bool mix)
		{
			ConfigureLayers(false, mix);
			Load(Archive(Grays("patches/BASE.png")));
			string error = Refusal(Proposed("Texture NEW, 4, 1 { Graphic GEN, 0, 0 }", "Texture GEN, 4, 1 { Patch BASE, 0, 0 }"));
			if(mix) Assert.Null(error);
			else Assert.Contains("Cannot verify the resource supplying layer GEN", error);
		}

		[Fact]
		public void ASharedCacheParsesEachLumpOnce()
		{
			ConfigureLayers(false, true);
			Load(Archive(Grays("patches/BASE.png"), Text("TEXTURES", Helper + Variant + "Texture \"V3\", 4, 1 { Graphic \"H\", 0, 0 }\n")));
			var cache = new CompositeTexture.CompositeDefinitionCache();
			Assert.Null(Refusal(Proposed("Texture NEW, 4, 1 { Patch V, 0, 0 }"), cache));
			Assert.Null(Refusal(Proposed("Texture NEW, 4, 1 { Patch V3, 0, 0 }"), cache));
			Assert.Equal(1, cache.Parses);
			Assert.Equal(1, cache.ParsesOf("TEXTURES"));
		}

		[Fact]
		public void OnlyAGraphicLayerRaisesTheManifestVersion()
		{
			GeneratedEntry Composite(string definition) => new GeneratedEntry { Name = "COMP", Kind = GeneratedEntryKind.Composite,
				Recipe = GeneratedRecipe.Stored("COMP", GeneratedEntryKind.Composite, FlatOrientation.Identity, 0, 0, GeneratedOutputFormat.ZDoom), Definition = definition };
			var graphic = new GeneratedManifest();
			graphic.Entries.Add(Composite("Texture COMP, 4, 4 { Graphic H, 0, 0 }"));
			string text = graphic.ToText();
			var parsed = GeneratedManifest.Parse(text);
			Assert.Equal(GeneratedManifest.GRAPHIC_VERSION, parsed.Version);
			Assert.Equal(TextureLayerKind.Graphic, Assert.Single(parsed.Find("COMP").LayerUses).Item2);
			string older = text.Replace("version = " + GeneratedManifest.GRAPHIC_VERSION + ";", "version = " + (GeneratedManifest.GRAPHIC_VERSION - 1) + ";");
			Assert.NotEqual(text, older);
			Assert.Contains("needs version " + GeneratedManifest.GRAPHIC_VERSION, Assert.Throws<FormatException>(() => GeneratedManifest.Parse(older)).Message);

			var patch = new GeneratedManifest();
			patch.Entries.Add(Composite("Texture COMP, 4, 4 { Patch H, 0, 0 }"));
			Assert.True(GeneratedManifest.Parse(patch.ToText()).Version < GeneratedManifest.GRAPHIC_VERSION);
		}
	}
}
