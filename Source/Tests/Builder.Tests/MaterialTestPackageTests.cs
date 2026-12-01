using System.IO.Compression;
using CodeImp.DoomBuilder.Data;

namespace Builder.Tests
{
	public class MaterialTestPackageTests
	{
		private static MaterialOverlay Overlay(MaterialSourceId id, MaterialSourceKind kind, string text, bool good = true)
		{
			var overlay = new MaterialOverlay(id, kind);
			overlay.SetCurrent(text);
			if(good) overlay.PromoteCurrent();
			return overlay;
		}

		private static string[] Names(List<MaterialTestPackage.Entry> entries) => entries.Select(entry => entry.Name + "=" + entry.Text).ToArray();

		[Fact]
		public void ShadersAndIncludesKeepTheirPathAndRootGldefsBecomeNewRootLumpsInContainerOrder()
		{
			var early = new MaterialSourceId("/res/early.wad", "GLDEFS", 12);
			var earlier = new MaterialSourceId("/res/early.wad", "GLDEFS", 3);
			var overlays = new[]
			{
				Overlay(MaterialSourceId.Virtual("gldefs.new"), MaterialSourceKind.Gldefs, "virtual"),
				Overlay(new MaterialSourceId("/res/late.pk3", "gldefs.txt", -1), MaterialSourceKind.Gldefs, "late"),
				Overlay(new MaterialSourceId("/res/late.pk3", "a_lights.txt", -1), MaterialSourceKind.Gldefs, "include"),
				Overlay(new MaterialSourceId("/res/late.pk3", "DOOMDEFS.gld", -1), MaterialSourceKind.Gldefs, "doomdefs"),
				Overlay(new MaterialSourceId("/res/late.pk3", "shaders\\wall.fp", -1), MaterialSourceKind.Shader, "shader"),
				Overlay(early, MaterialSourceKind.Gldefs, "early"),
				Overlay(earlier, MaterialSourceKind.Gldefs, "earlier"),
				Overlay(new MaterialSourceId("/res/late.pk3", "shaders/broken.fp", -1), MaterialSourceKind.Shader, "never compiled", false),
			};

			List<MaterialTestPackage.Entry> entries = MaterialTestPackage.Entries(overlays, id => id.Location == "/res/early.wad" ? 0 : 1, overlay => true);

			Assert.Equal(new[] { "a_lights.txt=include", "shaders/wall.fp=shader", "gldefs.u001=earlier", "gldefs.u002=early", "gldefs.u003=doomdefs", "gldefs.u004=late", "gldefs.u005=virtual" }, Names(entries));
		}

		[Fact]
		public void ASharedPathTakesTheHighestRankAndExcludedOverlaysStayOut()
		{
			var overlays = new[]
			{
				Overlay(new MaterialSourceId("/res/late.pk3", "shaders/x.fp", -1), MaterialSourceKind.Shader, "late"),
				Overlay(new MaterialSourceId("/res/early.pk3", "shaders/x.fp", -1), MaterialSourceKind.Shader, "early"),
				Overlay(new MaterialSourceId("/res/editoronly.pk3", "shaders/y.fp", -1), MaterialSourceKind.Shader, "excluded"),
			};

			List<MaterialTestPackage.Entry> entries = MaterialTestPackage.Entries(overlays, id => id.Location == "/res/early.pk3" ? 0 : 1, overlay => overlay.Id.Location != "/res/editoronly.pk3");

			Assert.Equal(new[] { "shaders/x.fp=late" }, Names(entries));
		}

		[Fact]
		public void PathsNoArchiveCanHoldAreSkipped()
		{
			foreach(string path in new[] { "", "C:/mod/x.fp", "/mod/x.fp", "../x.fp", "shaders/../../x.fp", "shaders//x.fp" })
				Assert.Null(MaterialTestPackage.EntryPath(path));
			Assert.Equal("shaders/x.fp", MaterialTestPackage.EntryPath("shaders\\x.fp"));
		}

		[Fact]
		public void WrittenPackageHoldsEachEntryAsUtf8()
		{
			string file = Path.Combine(Path.GetTempPath(), "material-package-" + Guid.NewGuid().ToString("N") + ".pk3");
			try
			{
				MaterialTestPackage.Write(file, new[] { new MaterialTestPackage.Entry("shaders/x.fp", "vec4 Process(vec4 c) { return vec4(1.0); }\n"), new MaterialTestPackage.Entry("gldefs.u01", "HardwareShader Texture WALL { Shader \"shaders/x.fp\" }") });

				using(var zip = new ZipArchive(File.OpenRead(file), ZipArchiveMode.Read))
				{
					Assert.Equal(new[] { "shaders/x.fp", "gldefs.u01" }, zip.Entries.Select(entry => entry.FullName).ToArray());
					using(var reader = new StreamReader(zip.Entries[0].Open()))
						Assert.Equal("vec4 Process(vec4 c) { return vec4(1.0); }\n", reader.ReadToEnd());
				}
			}
			finally { if(File.Exists(file)) File.Delete(file); }
		}
	}
}
