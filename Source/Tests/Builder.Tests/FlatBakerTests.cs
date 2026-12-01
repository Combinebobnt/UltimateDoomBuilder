using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using System.Drawing;

namespace Builder.Tests
{
	public class FlatBakerTests
	{
		private static readonly int[][] PANNINGS = { new[] { 0, 0 }, new[] { 13, 21 }, new[] { -37, -70 } };

		private static int[] Numbered(int width, int height)
		{
			int[] pixels = new int[width * height];
			for(int i = 0; i < pixels.Length; i++) pixels[i] = i;
			return pixels;
		}

		private static int Mod(int value, int n) { return ((value % n) + n) % n; }

		// The continuous form UDB and UZDoom render (VisualFloor and UZDoom's flat texture matrix): texel centre (u + 1/2, v + 1/2),
		// s = sx (cos r a + sin r b + px), t = sy (-sin r a + cos r b + py), out(u, v) = src[floor(s), floor(t)]
		private static int[] Reference(int[] source, int width, int height, int quarterturns, bool mirrorx, bool mirrory, int px, int py, out int outwidth, out int outheight)
		{
			int cos = new[] { 1, 0, -1, 0 }[quarterturns], sin = new[] { 0, 1, 0, -1 }[quarterturns];
			int sx = mirrorx ? -1 : 1, sy = mirrory ? -1 : 1;
			outwidth = quarterturns % 2 == 1 ? height : width;
			outheight = quarterturns % 2 == 1 ? width : height;
			int[] result = new int[source.Length];
			for(int v = 0; v < outheight; v++)
			{
				for(int u = 0; u < outwidth; u++)
				{
					double a = u + 0.5, b = v + 0.5;
					double s = sx * (cos * a + sin * b + px), t = sy * (-sin * a + cos * b + py);
					result[v * outwidth + u] = source[Mod((int)Math.Floor(t), height) * width + Mod((int)Math.Floor(s), width)];
				}
			}
			return result;
		}

		[Fact]
		public void EveryRotationMirrorAndPanningMatchesTheRenderedForm()
		{
			List<string> failures = new List<string>();
			foreach(int[] size in new[] { new[] { 64, 64 }, new[] { 64, 32 } })
			{
				int[] source = Numbered(size[0], size[1]);
				for(int turns = 0; turns < 4; turns++)
				foreach(bool mx in new[] { false, true })
				foreach(bool my in new[] { false, true })
				foreach(int[] pan in PANNINGS)
				{
					int rw, rh, bw, bh;
					int[] expected = Reference(source, size[0], size[1], turns, mx, my, pan[0], pan[1], out rw, out rh);
					FlatTransform transform = FlatTransform.FromSettings(turns, mx, my, pan[0], pan[1]).Normalized(size[0], size[1]);
					int[] baked = FlatBaker.Apply(source, size[0], size[1], transform, out bw, out bh);
					if(bw != rw || bh != rh || !baked.SequenceEqual(expected))
						failures.Add(size[0] + "x" + size[1] + " r" + turns * 90 + (mx ? " mx" : "") + (my ? " my" : "") + " p" + pan[0] + "," + pan[1] + " -> " + transform);
				}
			}
			Assert.True(failures.Count == 0, string.Join("\n", failures));
		}

		[Fact]
		public void MeasuredOffsetsArePinned()
		{
			// Measured against UZDoom: rotation 90 with panning (13, 21), and mirror X with xpanning 13
			Assert.Equal(new FlatTransform(FlatOrientation.From(1, false, false), 20, -13), FlatTransform.FromSettings(1, false, false, 13, 21));
			Assert.Equal(new FlatTransform(FlatOrientation.From(0, true, false), -14, 0), FlatTransform.FromSettings(0, true, false, 13, 0));
		}

		[Fact]
		public void SixteenSettingsReduceToEightBakes()
		{
			HashSet<FlatTransform> bakes = new HashSet<FlatTransform>();
			for(int turns = 0; turns < 4; turns++)
				foreach(bool mx in new[] { false, true })
					foreach(bool my in new[] { false, true })
						bakes.Add(FlatTransform.FromSettings(turns, mx, my, 0, 0).Normalized(64, 64));
			Assert.Equal(8, bakes.Count);

			// Different settings, one bake: rotation 180 with panning p is mirror X and Y with -p
			Assert.Equal(FlatTransform.FromSettings(2, false, false, 5, 9).Normalized(64, 64), FlatTransform.FromSettings(0, true, true, -5, -9).Normalized(64, 64));
		}

		[Fact]
		public void ComposedRebakeEqualsOneBakeOfTheCombinedTransform()
		{
			List<string> failures = new List<string>();
			foreach(int[] size in new[] { new[] { 64, 64 }, new[] { 64, 32 } })
			{
				int[] source = Numbered(size[0], size[1]);
				for(int first = 0; first < 8; first++)
				for(int second = 0; second < 8; second++)
				{
					FlatTransform t1 = FlatTransform.FromSettings(first % 4, first >= 4, false, 13, -5).Normalized(size[0], size[1]);
					int w1, h1, w, h;
					int[] middle = FlatBaker.Apply(source, size[0], size[1], t1, out w1, out h1);
					FlatTransform t2 = FlatTransform.FromSettings(second % 4, false, second >= 4, -40, 7).Normalized(w1, h1);
					int[] twice = FlatBaker.Apply(middle, w1, h1, t2, out w, out h);
					int[] once = FlatBaker.Apply(source, size[0], size[1], t2.After(t1).Normalized(size[0], size[1]), out w, out h);
					if(!twice.SequenceEqual(once)) failures.Add(size[0] + "x" + size[1] + " " + t1 + " then " + t2);
				}
			}
			Assert.True(failures.Count == 0, string.Join("\n", failures));
		}

		[Fact]
		public void DoomFlatIndicesArePermutedWithoutAPaletteLookup()
		{
			byte[] source = new byte[64 * 64];
			for(int i = 0; i < source.Length; i++) source[i] = (byte)(i * 7 + i / 64);
			int w, h;
			byte[] baked = DoomFlatWriter.Write(FlatBaker.Apply(source, 64, 64, FlatTransform.FromSettings(1, false, false, 0, 0).Normalized(64, 64), out w, out h), w, h);

			// Rotation 90: out(u, v) = src(v, 63 - u)
			for(int v = 0; v < 64; v++)
				for(int u = 0; u < 64; u++)
					Assert.Equal(source[(63 - u) * 64 + v], baked[v * 64 + u]);
		}

		[Fact]
		public void TruecolorSourcesQuantizeToTheNearestIndex()
		{
			byte[] rgb = new byte[768];
			int[][] entries = { new[] { 0, 0, 0 }, new[] { 200, 10, 10 }, new[] { 10, 200, 10 }, new[] { 250, 250, 250 } };
			for(int i = 0; i < 256; i++)
			{
				int[] c = entries[Math.Min(i, 3)];
				// Entries past 3 repeat black so they never win a tie over the first
				if(i > 3) c = entries[0];
				rgb[i * 3] = (byte)c[0]; rgb[i * 3 + 1] = (byte)c[1]; rgb[i * 3 + 2] = (byte)c[2];
			}
			Playpal palette = new Playpal(new MemoryStream(rgb));
			int[] pixels = { Color.FromArgb(190, 30, 20).ToArgb(), Color.FromArgb(0, 180, 0).ToArgb(), Color.FromArgb(255, 255, 255).ToArgb(), Color.FromArgb(5, 5, 5).ToArgb() };
			Assert.Equal(new byte[] { 1, 2, 3, 0 }, FlatBaker.Quantize(pixels, palette));
		}

		[Fact]
		public void RefusedSources()
		{
			Assert.NotNull(FlatBaker.SourceRefusal("F_SKY1", "F_SKY1", false));
			Assert.NotNull(FlatBaker.SourceRefusal("NUKAGE1", "F_SKY1", true));
			Assert.Null(FlatBaker.SourceRefusal("FLOOR0_1", "F_SKY1", false));
			Assert.NotNull(FlatBaker.SizeRefusal(GeneratedOutputFormat.Boom, "BIG", 128, 128));
			Assert.NotNull(FlatBaker.SizeRefusal(GeneratedOutputFormat.Vanilla, "TALL", 64, 65));
			Assert.Null(FlatBaker.SizeRefusal(GeneratedOutputFormat.Boom, "FLOOR0_1", 64, 64));
			Assert.Null(FlatBaker.SizeRefusal(GeneratedOutputFormat.ZDoom, "BIG", 128, 64));
		}

		private sealed class BrokenImage : ImageData
		{
			internal BrokenImage() { name = shortname = "BROKEN"; }
			protected override LocalLoadResult LocalLoadImage() { return new LocalLoadResult(null, "unreadable"); }
		}

		[Fact]
		public void AnImageThatFailsToLoadGivesNoBitmapToBake()
		{
			// LocalGetBitmap hands out the Failed placeholder, which a bake would copy as if it were the flat
			Assert.Null(new BrokenImage().LocalGetBitmapOrNull(false));
		}

		[Fact]
		public void RawFlatDetection()
		{
			int size;
			Assert.True(ImageDataFormat.IsRawSquareFlat(new byte[4096], out size));
			Assert.Equal(64, size);
			Assert.False(ImageDataFormat.IsRawSquareFlat(new byte[4160], out size));
			using(Bitmap bitmap = new Bitmap(8, 8))
			{
				// A PNG padded to a square length still loads as a PNG, so it isn't raw
				byte[] png = PngLumpWriter.Write(bitmap);
				Array.Resize(ref png, 4096);
				Assert.False(ImageDataFormat.IsRawSquareFlat(png, out size));
			}
		}

		[Fact]
		public void AlignToLineMapsAnglesToTheUdmfRotation()
		{
			Vector2D start = new Vector2D(10, 20), end = new Vector2D(-30, 50);
			int turns, px, py;

			// Line angle 90 degrees, front: rotation 0, panning (-x, y) of the start vertex
			Assert.True(FlatBaker.AlignSettings(Math.PI / 2, true, start, end, 64, 64, out turns, out px, out py));
			Assert.Equal(new[] { 0, -10, 20 }, new[] { turns, px, py });

			// Line angle 0, front: rotation 90, the start vertex turned 90 degrees counter-clockwise first: (-20, 10)
			Assert.True(FlatBaker.AlignSettings(0, true, start, end, 64, 64, out turns, out px, out py));
			Assert.Equal(new[] { 1, 20, 10 }, new[] { turns, px, py });

			// Line angle 45: not a quarter turn, so no rotation and the unrotated start vertex
			Assert.False(FlatBaker.AlignSettings(Math.PI / 4, true, start, end, 64, 64, out turns, out px, out py));
			Assert.Equal(new[] { 0, -10, 20 }, new[] { turns, px, py });

			// Back side of the 90 degree line: the UDMF formula gives rotation 0 from the end vertex
			Assert.True(FlatBaker.AlignSettings(Math.PI / 2, false, start, end, 64, 64, out turns, out px, out py));
			Assert.Equal(new[] { 0, 30, 50 }, new[] { turns, px, py });
		}
	}
}
