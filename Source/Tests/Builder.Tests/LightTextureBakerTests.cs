using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Rendering;
using System.Threading;

namespace Builder.Tests
{
	public class LightTextureBakerTests
	{
		private static readonly LightCurve Linear = new LightCurve(Enumerable.Range(0, 256).Select(i => (byte)i).ToArray());

		[Fact]
		public void MeasuredCurvesSelectFirstRepresentableLevel()
		{
			Assert.Equal(145, LightCurves.ZandronumGl.LevelFor(49f / 255));
			Assert.Equal(101, LightCurves.ZandronumSoftware.LevelFor(19f / 255));
			Assert.Equal(8f / 255, LightCurves.UZDoomGl.At(32));
			Assert.Equal(255, LightCurves.ZandronumGl.LevelFor(1.1f));
		}

		[Fact]
		public void ZandronumGlFloorIsFirstLevelUnclippedAtAmbient100()
		{
			// Light mode 3 remaps a level under 192, then clips it up to gl_light_ambient (100 at most here).
			int first = Enumerable.Range(0, 256).First(l => l >= 192 || (int)Math.Round(192 - (192 - l) * 1.95) >= 100);
			Assert.Equal(first, LightCurves.ZandronumGl.MinimumLevel);
			Assert.Equal(0, LightCurves.ZandronumSoftware.MinimumLevel);
		}

		[Fact]
		public void DimUniformGroupGetsFloorLevelAndUniformPatch()
		{
			LightCurve gl = LightCurves.ZandronumGl;
			float peak = gl.At(gl.MinimumLevel) / 2;
			var part = LightTextureBaker.Rasterize(2, 1, 0, Quad(0, 0, 2, 1, 0),
				(layer, uv) => new Vector3f(peak), CancellationToken.None);
			int level = LightTextureBaker.GroupLevel(new[] { part }, gl);
			Assert.Equal(gl.MinimumLevel, level);
			int c = (int)Math.Round(peak / gl.At(level) * 255, MidpointRounding.AwayFromZero);
			int texel = unchecked((int)0xff000000) | c * 0x010101;
			Assert.Equal(new[] { texel, texel }, LightTextureBaker.Modulation(part, gl, level, out int clipped));
			Assert.Equal(0, clipped);
		}

		[Fact]
		public void DestinationSizeCoversPhaseAndPreservesBasePeriod()
		{
			Assert.Equal(128, LightTextureBaker.Dimension(-10, 60, 64, true));
			Assert.Equal(128, LightTextureBaker.Dimension(0.25, 64.25, 64, true));
			Assert.Equal(64, LightTextureBaker.Dimension(-10, 60 * 0.5, 64, true));
			Assert.Equal(0, LightTextureBaker.Dimension(0, 140, 72, true));
			Assert.Equal(144, LightTextureBaker.Dimension(0, 140, 72, false));
			Assert.Equal(0, LightTextureBaker.Dimension(0, 4097, 64, true));
			Assert.Equal(0, LightTextureBaker.Dimension(0, 4090, 72, false));
		}

		[Fact]
		public void FlatUsesPanAfterRotationAndWallUsesDestinationPeg()
		{
			var flat = LightTextureBaker.FlatTexel(new Vector2D(2, 3), new Vector2D(1, -1), new Vector2D(0.5, 2), Math.PI / 2);
			Assert.True(Math.Abs(flat.x + 1) < 1e-9);
			Assert.True(Math.Abs(flat.y + 6) < 1e-9);
			var wall = LightTextureBaker.WallTexel(0.5, 80, 96, 0, new Vector2D(-4, 2), true, 128);
			Assert.Equal(44.0, wall.x);
			Assert.Equal(50.0, wall.y);
		}

		private static LightTextureTriangle[] Quad(double left, double top, double right, double bottom, int layer)
		{
			var a = new LightTextureVertex(new Vector2D(left, top), new Vector2D(0, 0));
			var b = new LightTextureVertex(new Vector2D(right, top), new Vector2D(1, 0));
			var c = new LightTextureVertex(new Vector2D(right, bottom), new Vector2D(1, 1));
			var d = new LightTextureVertex(new Vector2D(left, bottom), new Vector2D(0, 1));
			return new[] { new LightTextureTriangle(a, b, c, layer), new LightTextureTriangle(a, c, d, layer) };
		}

		[Fact]
		public void SampledGradientWrapsAndGetsOneLevelForBothWallParts()
		{
			float[] atlas = { 0, 0, 0, 1, 128f / 255, 64f / 255, 0, 1,
				0, 0, 0, 1, 128f / 255, 64f / 255, 0, 1 };
			var grad = LightTextureBaker.Rasterize(2, 1, 64f / 255, Quad(-1, 0, 1, 1, 0),
				(layer, uv) => LightTextureBaker.SampleAtlas(atlas, 2, uv), CancellationToken.None);
			var dark = LightTextureBaker.Rasterize(2, 1, 64f / 255, Quad(0, 0, 2, 1, -1),
				(layer, uv) => throw new InvalidOperationException(), CancellationToken.None);
			Assert.Equal(-1, LightTextureBaker.GroupLevel(new[] { dark }, Linear));
			int level = LightTextureBaker.GroupLevel(new[] { grad, dark }, Linear);
			Assert.Equal(192, level);
			Assert.Equal(new[] { unchecked((int)0xffffaa55), unchecked((int)0xff555555) },
				LightTextureBaker.Modulation(grad, Linear, level, out int clipped));
			Assert.Equal(0, clipped);
			Assert.Equal(new[] { unchecked((int)0xff555555), unchecked((int)0xff555555) },
				LightTextureBaker.Modulation(dark, Linear, level, out clipped));
		}

		[Fact]
		public void FractionalEdgeTexelReceivesLightAndUniformPlaneNeedsNoPatch()
		{
			var part = LightTextureBaker.Rasterize(2, 2, 0, Quad(0.75, 0.75, 1.2, 1.2, 0),
				(layer, uv) => new Vector3f(64f / 255), CancellationToken.None);
			Assert.Equal(64f / 255, part.Light[0].X);
			int level = LightTextureBaker.GroupLevel(new[] { part }, Linear);
			Assert.Equal(64, level);
			Assert.Null(LightTextureBaker.Modulation(part, Linear, level, out int clipped));
			Assert.Equal(0, clipped);
		}

		[Fact]
		public void DisjointPolygonsThatAliasTheSameTileAreRefused()
		{
			var polys = Quad(0, 0, 1, 1, -1).Concat(Quad(2, 0, 3, 1, -1)).ToArray();
			Assert.Throws<ArgumentException>(() => LightTextureBaker.Rasterize(2, 1, 0, polys, null, CancellationToken.None));
		}

		[Fact]
		public void PartialTexelSamplesInsideItsOwnCell()
		{
			var a = new Vector2D(1.75, 4.75);
			var b = new Vector2D(0.75, 0.75);
			var c = new Vector2D(0.75, 1.75);
			var tri = new LightTextureTriangle(new LightTextureVertex(a, a), new LightTextureVertex(b, b), new LightTextureVertex(c, c), 0);
			var part = LightTextureBaker.Rasterize(2, 5, 0, new[] { tri }, (layer, uv) => new Vector3f((float)uv.y), CancellationToken.None);
			Assert.True(part.Light[0].X >= 0.75f && part.Light[0].X <= 1f);
		}

		[Fact]
		public void ASubpixelSliverStillCoversItsWrappedCell()
		{
			double x = -Math.Pow(2, -55);
			var a = new LightTextureVertex(new Vector2D(x, 0), new Vector2D());
			var b = new LightTextureVertex(new Vector2D(1, 0), new Vector2D());
			var c = new LightTextureVertex(new Vector2D(x, 1), new Vector2D());
			var part = LightTextureBaker.Rasterize(2, 1, 0, new[] { new LightTextureTriangle(a, b, c, 0) },
				(layer, uv) => new Vector3f(0.25f), CancellationToken.None);
			Assert.Equal(0.25f, part.Light[1].X);
		}

		[Fact]
		public void MeasuredGlJumpPreservesRgbAtReferenceDistance()
		{
			var part = LightTextureBaker.Rasterize(2, 1, LightCurves.UZDoomGl.At(32), Quad(0, 0, 2, 1, 0),
				(layer, uv) => new Vector3f(uv.x < 0.5 ? 16f / 255 : 0f, 0, 0), CancellationToken.None);
			int level = LightTextureBaker.GroupLevel(new[] { part }, LightCurves.ZandronumGl);
			Assert.Equal(145, level);
			float g = LightCurves.ZandronumGl.At(level);
			Func<int, int> c = n => (int)Math.Round(n / 255.0 / g * 255, MidpointRounding.AwayFromZero);
			Assert.Equal(new[] { unchecked((int)0xff000000) | c(24) << 16 | c(8) * 0x0101, unchecked((int)0xff000000) | c(8) * 0x010101 },
				LightTextureBaker.Modulation(part, LightCurves.ZandronumGl, level, out int clipped));
			Assert.Equal(0, clipped);
		}
	}
}
