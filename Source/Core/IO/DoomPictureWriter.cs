#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.IO;

#endregion

namespace CodeImp.DoomBuilder.IO
{
	// Doom pictures (patches): columns of posts, the layout DoomPictureReader reads.
	// A post starting below row 254 uses the tall-patch form: a top delta no greater than the
	// previous post's start is relative to it, with empty posts as stepping stones.
	internal static class DoomPictureWriter
	{
		#region ================== Constants

		// The last row a top delta can name absolutely, and the longest post written
		internal const int MAX_ABSOLUTE_TOP = 254;
		internal const int MAX_POST_LENGTH = 254;
		private const byte COLUMN_END = 0xFF;

		#endregion

		#region ================== Methods

		// indices and opaque are row-major, width * height; transparent pixels become gaps
		internal static byte[] Write(byte[] indices, bool[] opaque, int width, int height, int offsetx, int offsety)
		{
			if(indices == null) throw new ArgumentNullException("indices");
			if(opaque == null) throw new ArgumentNullException("opaque");
			if(width < 1 || height < 1 || width > short.MaxValue || height > short.MaxValue)
				throw new ArgumentException("A Doom picture can't be " + width + "x" + height + ".");
			if(indices.Length != width * height || opaque.Length != width * height)
				throw new ArgumentException("Expected " + (width * height) + " pixels.");
			if(offsetx < short.MinValue || offsetx > short.MaxValue || offsety < short.MinValue || offsety > short.MaxValue)
				throw new ArgumentException("Picture offsets must fit in 16 bits.");

			List<byte>[] columns = new List<byte>[width];
			for(int x = 0; x < width; x++) columns[x] = EncodeColumn(indices, opaque, width, height, x);

			using(MemoryStream stream = new MemoryStream())
			using(BinaryWriter writer = new BinaryWriter(stream))
			{
				writer.Write((short)width);
				writer.Write((short)height);
				writer.Write((short)offsetx);
				writer.Write((short)offsety);

				int address = 8 + 4 * width;
				foreach(List<byte> column in columns)
				{
					writer.Write(address);
					address += column.Count;
				}
				foreach(List<byte> column in columns) writer.Write(column.ToArray());

				writer.Flush();
				return stream.ToArray();
			}
		}

		private static List<byte> EncodeColumn(byte[] indices, bool[] opaque, int width, int height, int x)
		{
			List<byte> column = new List<byte>();
			int last = -1;
			int y = 0;
			while(y < height)
			{
				if(!opaque[y * width + x]) { y++; continue; }
				int end = y;
				while(end < height && opaque[end * width + x]) end++;

				for(int start = y; start < end; start += MAX_POST_LENGTH)
					last = WritePost(column, indices, width, x, start, Math.Min(MAX_POST_LENGTH, end - start), last);
				y = end;
			}
			column.Add(COLUMN_END);
			return column;
		}

		// Returns the post's absolute start, which the next post's delta is taken from
		private static int WritePost(List<byte> column, byte[] indices, int width, int x, int start, int length, int last)
		{
			while(true)
			{
				if(start > last && start <= MAX_ABSOLUTE_TOP)
				{
					WritePostData(column, start, indices, width, x, start, length);
					return start;
				}
				if(last < MAX_ABSOLUTE_TOP)
				{
					WritePostData(column, MAX_ABSOLUTE_TOP, indices, width, x, start, 0);
					last = MAX_ABSOLUTE_TOP;
					continue;
				}

				// Strictly below the previous start, which both UDB's reader and ZDoom's take as relative
				int maxstep = Math.Min(MAX_ABSOLUTE_TOP, last - 1);
				int step = start - last;
				if(step <= maxstep)
				{
					WritePostData(column, step, indices, width, x, start, length);
					return start;
				}
				WritePostData(column, maxstep, indices, width, x, start, 0);
				last += maxstep;
			}
		}

		// The pad bytes repeat the post's end pixels, so a renderer reading one past the post sees no stray colour
		private static void WritePostData(List<byte> column, int topdelta, byte[] indices, int width, int x, int start, int length)
		{
			column.Add((byte)topdelta);
			column.Add((byte)length);
			column.Add(length > 0 ? indices[start * width + x] : (byte)0);
			for(int i = 0; i < length; i++) column.Add(indices[(start + i) * width + x]);
			column.Add(length > 0 ? indices[(start + length - 1) * width + x] : (byte)0);
		}

		#endregion
	}
}
