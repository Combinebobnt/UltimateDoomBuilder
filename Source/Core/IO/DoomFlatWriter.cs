#region ================== Namespaces

using System;

#endregion

namespace CodeImp.DoomBuilder.IO
{
	// Raw Doom flats: one palette index per pixel, rows top to bottom, the layout DoomFlatReader reads
	internal static class DoomFlatWriter
	{
		internal static byte[] Write(byte[] indices, int width, int height)
		{
			if(indices == null) throw new ArgumentNullException("indices");
			if(width < 1 || width != height) throw new ArgumentException("A Doom flat must be square, not " + width + "x" + height + ".");
			if(indices.Length != width * height) throw new ArgumentException("Expected " + (width * height) + " palette indices, got " + indices.Length + ".");
			return (byte[])indices.Clone();
		}
	}
}
