using System.Drawing;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.ZDoom;

namespace Builder.Tests
{
	public partial class ResourceImageRegistrationTests
	{
		private void ConfigureLongNames(bool longnames)
		{
			var config = new Configuration();
			Assert.True(config.InputConfiguration("basegame = \"doom\"; engine = \"gzdoom\"; longtexturenames = " + (longnames ? "true" : "false") + "; formatinterface = \"DoomMapSetIO\";"));
			Set(General.Map, "config", new GameConfiguration(config));
		}

		private static int Measured(string text) =>
			(int)Math.Ceiling(General.Interface.MeasureString(text, SystemFonts.MessageBoxFont, 10000, StringFormat.GenericTypographic).Width) + 6;

		private static int WidthField(ImageData image, string field) => (int)typeof(ImageData).GetField(field, Instance)!.GetValue(image);

		private static TEXTURESImage Textures(string name, bool measurenames = true) =>
			new TEXTURESImage(name, string.Empty, 8, 8, 0, 0, 1f, 1f, false, TextureNamespace.WALLTEXTURE, false, false, measurenames);

		[Theory]
		[InlineData(true, "recolor/brick_wall_long", "recolor/brick_wall_long", "RECOLOR/")]
		[InlineData(true, "STARTAN2", "STARTAN2", "STARTAN2")]
		[InlineData(true, "lower", "lower", "LOWER")]
		[InlineData(false, "toolongname9", "TOOLONGN", "TOOLONGN")]
		public void TexturesImageWidthsMatchADirectMeasure(bool longnames, string name, string expectedname, string expectedshort)
		{
			ConfigureLongNames(longnames);
			using(TEXTURESImage image = Textures(name))
			{
				Assert.Equal(expectedname, image.Name);
				Assert.Equal(expectedshort, image.ShortName);
				Assert.Equal(Measured(expectedname), image.NameWidth);
				Assert.Equal(Measured(expectedshort), image.ShortNameWidth);
			}
		}

		[Fact]
		public void DefinitionImagesMeasureTheirLabelsOnFirstRead()
		{
			ConfigureLongNames(true);
			var parser = ParseText("Graphic \"recolor/helper_long\", 8, 8 { Patch \"A\", 0, 0 }\nSprite \"TROOA1\", 8, 8 { Patch \"A\", 0, 0 }\n", false);
			var definitions = new List<ImageData>();
			WADReader.AddGraphicDefinitions(parser, definitions);
			Assert.Equal(2, definitions.Count);
			foreach(ImageData definition in definitions)
			{
				Assert.Equal(-1, WidthField(definition, "namewidth"));
				Assert.Equal(-1, WidthField(definition, "shortnamewidth"));
				using(TEXTURESImage measured = Textures(definition.Name))
				{
					Assert.Equal(measured.ShortNameWidth, definition.ShortNameWidth);
					Assert.Equal(measured.NameWidth, definition.NameWidth);
				}
				Assert.Equal(Measured(definition.Name), WidthField(definition, "namewidth"));
				definition.Dispose();
			}
		}
	}
}
