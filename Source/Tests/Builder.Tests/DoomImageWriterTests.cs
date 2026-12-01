using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.IO;
using System.Drawing;
using System.Drawing.Imaging;

namespace Builder.Tests
{
	public class DoomImageWriterTests
	{
		// Index i has red i, so a decoded pixel names its index
		private static Playpal Palette()
		{
			byte[] rgb = new byte[768];
			for(int i = 0; i < 256; i++)
			{
				rgb[i * 3] = (byte)i;
				rgb[i * 3 + 1] = (byte)(255 - i);
				rgb[i * 3 + 2] = (byte)(i * 3);
			}
			return new Playpal(new MemoryStream(rgb));
		}

		private static void AssertPicture(byte[] lump, byte[] indices, bool[] opaque, int width, int height, int offsetx, int offsety)
		{
			int ox, oy;
			Bitmap bitmap = new DoomPictureReader(Palette()).ReadAsBitmap(new MemoryStream(lump), out ox, out oy);
			Assert.NotNull(bitmap);
			using(bitmap)
			{
				Assert.Equal(width, bitmap.Width);
				Assert.Equal(height, bitmap.Height);
				Assert.Equal(offsetx, ox);
				Assert.Equal(offsety, oy);
				List<string> wrong = new List<string>();
				for(int y = 0; y < height; y++)
					for(int x = 0; x < width; x++)
					{
						Color c = bitmap.GetPixel(x, y);
						int i = y * width + x;
						bool ok = opaque[i] ? (c.A == 255 && c.R == indices[i]) : c.A == 0;
						if(!ok && wrong.Count < 10) wrong.Add(x + "," + y + " got " + c.A + "/" + c.R + " want " + (opaque[i] ? "index " + indices[i] : "gap"));
					}
				Assert.Equal("", string.Join("; ", wrong));
			}
		}

		[Fact]
		public void FlatIsTheIndicesAndReadsBack()
		{
			byte[] indices = Enumerable.Range(0, 64 * 64).Select(i => (byte)(i * 7)).ToArray();
			byte[] lump = DoomFlatWriter.Write(indices, 64, 64);
			Assert.Equal(indices, lump);

			int ox, oy;
			using(Bitmap bitmap = new DoomFlatReader(Palette()).ReadAsBitmap(new MemoryStream(lump), out ox, out oy))
			{
				Assert.Equal(64, bitmap.Width);
				for(int i = 0; i < indices.Length; i += 97) Assert.Equal(indices[i], bitmap.GetPixel(i % 64, i / 64).R);
			}
			Assert.Throws<ArgumentException>(() => DoomFlatWriter.Write(new byte[64 * 32], 64, 32));
			Assert.Throws<ArgumentException>(() => DoomFlatWriter.Write(new byte[10], 64, 64));
		}

		[Fact]
		public void PictureMatchesAHandBuiltLump()
		{
			// Column 0 has a gap in its middle row; column 1 is solid
			byte[] indices = { 10, 20, 0, 21, 12, 22 };
			bool[] opaque = { true, true, false, true, true, true };
			byte[] expected =
			{
				2, 0, 3, 0, 5, 0, 0xFD, 0xFF,
				16, 0, 0, 0, 27, 0, 0, 0,
				0, 1, 10, 10, 10, 2, 1, 12, 12, 12, 0xFF,
				0, 3, 20, 20, 21, 22, 22, 0xFF,
			};

			byte[] lump = DoomPictureWriter.Write(indices, opaque, 2, 3, 5, -3);

			Assert.Equal(expected, lump);
			AssertPicture(lump, indices, opaque, 2, 3, 5, -3);
		}

		[Fact]
		public void TwoHundredPixelColumnIsOnePost()
		{
			byte[] indices = Enumerable.Range(0, 200).Select(i => (byte)i).ToArray();
			bool[] opaque = Enumerable.Repeat(true, 200).ToArray();

			byte[] lump = DoomPictureWriter.Write(indices, opaque, 1, 200, 0, 0);

			Assert.Equal(12 + 4 + 200 + 1, lump.Length);
			Assert.Equal(0, lump[12]);
			Assert.Equal(200, lump[13]);
			Assert.Equal(0xFF, lump[lump.Length - 1]);
			AssertPicture(lump, indices, opaque, 1, 200, 0, 0);
		}

		[Fact]
		public void TallPatchUsesRelativeDeltasPastRow254()
		{
			const int height = 300;
			byte[] indices = Enumerable.Range(0, 2 * height).Select(i => (byte)(i / 2)).ToArray();
			bool[] opaque = new bool[2 * height];
			for(int y = 0; y < height; y++)
			{
				opaque[y * 2] = true;
				opaque[y * 2 + 1] = y >= 260;
			}

			byte[] lump = DoomPictureWriter.Write(indices, opaque, 2, height, 0, 0);

			// Column 1: an empty post at absolute 254, then the post at 260 as a delta of 6 from it
			int column1 = BitConverter.ToInt32(lump, 12);
			Assert.Equal(new byte[] { 254, 0, 0, 0, 6, 40 }, lump.Skip(column1).Take(6).ToArray());
			AssertPicture(lump, indices, opaque, 2, height, 0, 0);
		}

		[Fact]
		public void RandomTallMasksRoundTrip()
		{
			// Long gaps need several stepping posts; long runs split at the post length cap
			Random random = new Random(1021);
			const int width = 8, height = 700;
			for(int round = 0; round < 6; round++)
			{
				byte[] indices = new byte[width * height];
				bool[] opaque = new bool[width * height];
				random.NextBytes(indices);
				for(int x = 0; x < width; x++)
				{
					bool on = random.Next(2) == 0;
					for(int y = 0; y < height; y++)
					{
						if(random.Next(round < 3 ? 300 : 8) == 0) on = !on;
						opaque[y * width + x] = on;
					}
				}
				byte[] lump = DoomPictureWriter.Write(indices, opaque, width, height, -7, 9);
				AssertPicture(lump, indices, opaque, width, height, -7, 9);
				Assert.Equal(opaque, EngineDecode(lump, width, height));
			}
		}

		// The engines' rule (ZDoom, Woof): a top delta no greater than the previous post's start is relative to it
		private static bool[] EngineDecode(byte[] lump, int width, int height)
		{
			bool[] opaque = new bool[width * height];
			for(int x = 0; x < width; x++)
			{
				int p = BitConverter.ToInt32(lump, 8 + 4 * x), top = -1;
				while(lump[p] != 0xFF)
				{
					int delta = lump[p], count = lump[p + 1];
					top = delta <= top ? top + delta : delta;
					for(int i = 0; i < count; i++) opaque[(top + i) * width + x] = true;
					p += count + 4;
				}
			}
			return opaque;
		}

		[Fact]
		public void FullyTransparentColumnIsJustTheEndMarker()
		{
			byte[] lump = DoomPictureWriter.Write(new byte[4], new bool[4], 1, 4, 0, 0);
			Assert.Equal(new byte[] { 1, 0, 4, 0, 0, 0, 0, 0, 12, 0, 0, 0, 0xFF }, lump);
		}

		private static uint Crc32(byte[] data, int offset, int count)
		{
			uint crc = 0xFFFFFFFF;
			for(int i = offset; i < offset + count; i++)
			{
				crc ^= data[i];
				for(int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
			}
			return ~crc;
		}

		private static uint BigEndian(byte[] data, int offset)
		{
			return (uint)((data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3]);
		}

		[Fact]
		public void PngGrabChunkFollowsIhdrWithAValidCrc()
		{
			byte[] png;
			using(Bitmap bitmap = new Bitmap(3, 2, PixelFormat.Format32bppArgb))
			{
				bitmap.SetPixel(1, 1, Color.FromArgb(255, 200, 100, 50));
				png = PngLumpWriter.Write(bitmap, 7, -4);
			}

			int grab = 8 + 12 + (int)BigEndian(png, 8);
			Assert.Equal("grAb", System.Text.Encoding.ASCII.GetString(png, grab + 4, 4));
			Assert.Equal(8u, BigEndian(png, grab));
			Assert.Equal(Crc32(png, grab + 4, 12), BigEndian(png, grab + 16));

			int ox, oy;
			using(Bitmap read = new FrameworkImageReader(true).ReadAsBitmap(new MemoryStream(png), out ox, out oy))
			{
				Assert.Equal(7, ox);
				Assert.Equal(-4, oy);
				Assert.Equal(Color.FromArgb(255, 200, 100, 50).ToArgb(), read.GetPixel(1, 1).ToArgb());
			}
		}

		[Fact]
		public void FindClosestColorReachesEntriesFartherThanTheOldStart()
		{
			// Every entry is more than 99999 (squared) from white, which once left the match at index 0
			byte[] rgb = new byte[768];
			rgb[7 * 3 + 2] = 40;
			Playpal palette = new Playpal(new MemoryStream(rgb));
			Assert.Equal(7, palette.FindClosestColor(new CodeImp.DoomBuilder.Rendering.PixelColor { r = 255, g = 255, b = 255, a = 255 }));
		}
	}
}
