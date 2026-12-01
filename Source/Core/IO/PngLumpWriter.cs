#region ================== Namespaces

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;

#endregion

namespace CodeImp.DoomBuilder.IO
{
	// PNG lumps for ZDoom-family packs; a grAb chunk carries a patch's offsets, as FileImageReader reads them
	internal static class PngLumpWriter
	{
		private static readonly byte[] SIGNATURE = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

		internal static byte[] Write(Bitmap bitmap)
		{
			if(bitmap == null) throw new ArgumentNullException("bitmap");
			using(MemoryStream stream = new MemoryStream())
			{
				bitmap.Save(stream, ImageFormat.Png);
				return stream.ToArray();
			}
		}

		internal static byte[] Write(Bitmap bitmap, int offsetx, int offsety)
		{
			return AddGrab(Write(bitmap), offsetx, offsety);
		}

		// Inserts grAb right after IHDR, where ZDoom engines look for it
		internal static byte[] AddGrab(byte[] png, int offsetx, int offsety)
		{
			if(png == null || png.Length < 33) throw new ArgumentException("Not a PNG.");
			for(int i = 0; i < SIGNATURE.Length; i++)
				if(png[i] != SIGNATURE[i]) throw new ArgumentException("Not a PNG.");
			if(Encoding.ASCII.GetString(png, 12, 4) != "IHDR") throw new ArgumentException("The PNG doesn't start with IHDR.");
			int ihdrend = 8 + 12 + BigEndian(png, 8);

			byte[] chunk = new byte[20];
			PutBigEndian(chunk, 0, 8);
			Encoding.ASCII.GetBytes("grAb").CopyTo(chunk, 4);
			PutBigEndian(chunk, 8, offsetx);
			PutBigEndian(chunk, 12, offsety);
			CodeImp.DoomBuilder.CRC crc = new CodeImp.DoomBuilder.CRC();
			crc.Add(chunk, 4, 12);
			PutBigEndian(chunk, 16, unchecked((int)(uint)crc.Value));

			byte[] result = new byte[png.Length + chunk.Length];
			Array.Copy(png, 0, result, 0, ihdrend);
			chunk.CopyTo(result, ihdrend);
			Array.Copy(png, ihdrend, result, ihdrend + chunk.Length, png.Length - ihdrend);
			return result;
		}

		private static int BigEndian(byte[] data, int offset)
		{
			return (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
		}

		private static void PutBigEndian(byte[] data, int offset, int value)
		{
			data[offset] = (byte)(value >> 24);
			data[offset + 1] = (byte)(value >> 16);
			data[offset + 2] = (byte)(value >> 8);
			data[offset + 3] = (byte)value;
		}
	}
}
