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

		[Fact]
		public void ShadersKeepTheirPathAndGldefsFilesBecomeRootLumpsInContainerOrder()
		{
			var late = new MaterialSourceId("/res/late.pk3", "gldefs.txt", -1);
			var early = new MaterialSourceId("/res/early.wad", "GLDEFS", 3);
			var overlays = new[]
			{
				Overlay(MaterialSourceId.Virtual("gldefs.new"), MaterialSourceKind.Gldefs, "virtual"),
				Overlay(late, MaterialSourceKind.Gldefs, "late"),
				Overlay(new MaterialSourceId("/res/late.pk3", "shaders\\wall.fp", -1), MaterialSourceKind.Shader, "shader"),
				Overlay(early, MaterialSourceKind.Gldefs, "early"),
				Overlay(new MaterialSourceId("/res/late.pk3", "shaders/broken.fp", -1), MaterialSourceKind.Shader, "never compiled", false),
			};

			List<MaterialTestPackage.Entry> entries = MaterialTestPackage.Entries(overlays, id => id.Equals(early) ? 0 : 1);

			Assert.Equal(new[] { "shaders/wall.fp", "gldefs.u01", "gldefs.u02", "gldefs.u03" }, entries.Select(entry => entry.Name).ToArray());
			Assert.Equal(new[] { "shader", "early", "late", "virtual" }, entries.Select(entry => entry.Text).ToArray());
		}

		[Fact]
		public void PathsNoArchiveCanHoldAreSkipped()
		{
			foreach(string path in new[] { "", "C:/mod/x.fp", "../x.fp", "shaders/../../x.fp" })
				Assert.Null(MaterialTestPackage.EntryPath(path));
			Assert.Equal("shaders/x.fp", MaterialTestPackage.EntryPath("/shaders/x.fp"));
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
