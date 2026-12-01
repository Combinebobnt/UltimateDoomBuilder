#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Rendering;

#endregion

namespace CodeImp.DoomBuilder.Data
{
	// A flat copy's transform: out(u, v) = src[R^-1((u, v) - o) mod size], texel v down
	internal struct FlatTransform : IEquatable<FlatTransform>
	{
		internal readonly FlatOrientation Orientation;
		internal readonly int OffsetX;
		internal readonly int OffsetY;

		internal FlatTransform(FlatOrientation orientation, int offsetx, int offsety)
		{
			Orientation = orientation;
			OffsetX = offsetx;
			OffsetY = offsety;
		}

		internal static readonly FlatTransform Identity = new FlatTransform(FlatOrientation.Identity, 0, 0);

		// The bake that matches UDMF flat settings: quarterturns of rotationfloor (clockwise), mirrors as
		// xscalefloor/yscalefloor -1, panning as xpanningfloor/ypanningfloor. R = Q^k S, o = (R h - h) - Q^k p.
		internal static FlatTransform FromSettings(int quarterturns, bool mirrorx, bool mirrory, int panx, int pany)
		{
			int qxx, qxy, qyx, qyy;
			FlatOrientation.From(quarterturns, false, false).Matrix(out qxx, out qxy, out qyx, out qyy);
			int sx = mirrorx ? -1 : 1, sy = mirrory ? -1 : 1;
			int rxx = qxx * sx, rxy = qxy * sy, ryx = qyx * sx, ryy = qyy * sy;

			// R h - h with h = (1/2, 1/2) is (R (1, 1) - (1, 1)) / 2, always whole
			int ox = (rxx + rxy - 1) / 2 - (qxx * panx + qxy * pany);
			int oy = (ryx + ryy - 1) / 2 - (qyx * panx + qyy * pany);
			return new FlatTransform(FlatBaker.FromMatrix(rxx, rxy, ryx, ryy), ox, oy);
		}

		// This transform applied to the result of first: R = R2 R1, o = o2 + R2 o1
		internal FlatTransform After(FlatTransform first)
		{
			int xx, xy, yx, yy, fxx, fxy, fyx, fyy;
			Orientation.Matrix(out xx, out xy, out yx, out yy);
			first.Orientation.Matrix(out fxx, out fxy, out fyx, out fyy);
			FlatOrientation combined = FlatBaker.FromMatrix(xx * fxx + xy * fyx, xx * fxy + xy * fyy, yx * fxx + yy * fyx, yx * fxy + yy * fyy);
			return new FlatTransform(combined, OffsetX + xx * first.OffsetX + xy * first.OffsetY, OffsetY + yx * first.OffsetX + yy * first.OffsetY);
		}

		// Quarter and three-quarter turns swap the output's width and height
		internal bool SwapsAxes { get { return Orientation.Rotation % 2 == 1; } }

		internal FlatTransform Normalized(int width, int height)
		{
			int w = SwapsAxes ? height : width, h = SwapsAxes ? width : height;
			return new FlatTransform(Orientation, GeneratedRecipe.Mod(OffsetX, w), GeneratedRecipe.Mod(OffsetY, h));
		}

		public bool Equals(FlatTransform other) { return Orientation.Equals(other.Orientation) && OffsetX == other.OffsetX && OffsetY == other.OffsetY; }
		public override bool Equals(object obj) { return obj is FlatTransform && Equals((FlatTransform)obj); }
		public override int GetHashCode() { return Orientation.Index ^ (OffsetX << 3) ^ (OffsetY << 17); }
		public override string ToString() { return Orientation + " " + OffsetX + "," + OffsetY; }
	}

	// Pixel work for aligned flats: lossless index permutation for Doom flats, nearest-colour quantization otherwise
	internal static class FlatBaker
	{
		internal static FlatOrientation FromMatrix(int xx, int xy, int yx, int yy)
		{
			for(int i = 0; i < 8; i++)
			{
				FlatOrientation candidate = FlatOrientation.Parse(i % 4, i >= 4);
				int cxx, cxy, cyx, cyy;
				candidate.Matrix(out cxx, out cxy, out cyx, out cyy);
				if(cxx == xx && cxy == xy && cyx == yx && cyy == yy) return candidate;
			}
			throw new ArgumentException("[" + xx + " " + xy + "; " + yx + " " + yy + "] is not a quarter turn or mirror.");
		}

		// The transformed copy of a width x height image stored row by row
		internal static T[] Apply<T>(T[] source, int width, int height, FlatTransform transform, out int outwidth, out int outheight)
		{
			if(source == null) throw new ArgumentNullException("source");
			if(width < 1 || height < 1 || source.Length != width * height) throw new ArgumentException("The source is not " + width + "x" + height + ".");
			int xx, xy, yx, yy;
			transform.Orientation.Matrix(out xx, out xy, out yx, out yy);
			outwidth = transform.SwapsAxes ? height : width;
			outheight = transform.SwapsAxes ? width : height;

			T[] result = new T[source.Length];
			for(int v = 0; v < outheight; v++)
			{
				int dy = v - transform.OffsetY;
				for(int u = 0; u < outwidth; u++)
				{
					int dx = u - transform.OffsetX;
					// R is orthogonal, so R^-1 is its transpose
					int sx = GeneratedRecipe.Mod(xx * dx + yx * dy, width);
					int sy = GeneratedRecipe.Mod(xy * dx + yy * dy, height);
					result[v * outwidth + u] = source[sy * width + sx];
				}
			}
			return result;
		}

		// Nearest palette index per pixel, alpha ignored (flats are opaque)
		internal static byte[] Quantize(int[] argb, Playpal palette)
		{
			if(palette == null) throw new ArgumentNullException("palette");
			Dictionary<int, byte> cache = new Dictionary<int, byte>();
			byte[] result = new byte[argb.Length];
			for(int i = 0; i < argb.Length; i++)
			{
				int rgb = argb[i] & 0xFFFFFF;
				byte index;
				if(!cache.TryGetValue(rgb, out index))
				{
					index = (byte)palette.FindClosestColor(PixelColor.FromInt(rgb | unchecked((int)0xFF000000)));
					cache[rgb] = index;
				}
				result[i] = index;
			}
			return result;
		}

		internal static int[] Expand(byte[] indices, Playpal palette)
		{
			int[] result = new int[indices.Length];
			for(int i = 0; i < indices.Length; i++) result[i] = new PixelColor(palette[indices[i]], 255).ToInt();
			return result;
		}

		// Why a flat can't be baked, or null. Animated flats would bake one still frame; the sky flat isn't drawn as a texture.
		internal static string SourceRefusal(string name, string skyflat, bool animated)
		{
			if(!string.IsNullOrEmpty(skyflat) && string.Equals(name, skyflat, StringComparison.OrdinalIgnoreCase))
				return name + " is the sky flat, which engines draw as the sky, not as a texture.";
			if(animated) return name + " is part of a flat animation, and a bake would keep only one still frame.";
			return null;
		}

		// Doom flats are 64x64 in every vanilla and Boom-family engine
		internal static string SizeRefusal(GeneratedOutputFormat format, string name, int width, int height)
		{
			if(format != GeneratedOutputFormat.ZDoom && (width != 64 || height != 64))
				return name + " is " + width + "x" + height + ", and " + GeneratedFormats.Name(format) + " output only holds 64x64 flats.";
			return null;
		}

		// What Align Floor/Ceiling to Front/Back Side bakes on a map without flat offsets: the rotation and
		// panning the UDMF version sets, or for a line not at a multiple of 90 degrees the panning alone,
		// taken from the unrotated vertex. Returns false in that second case.
		internal static bool AlignSettings(double lineangle, bool front, Vector2D start, Vector2D end, int width, int height, out int quarterturns, out int panx, out int pany)
		{
			double angle = Math.Round(General.ClampAngle(front ? -Angle2D.RadToDeg(lineangle) + 90 : -Angle2D.RadToDeg(lineangle) - 90), 1);
			if(!front) angle = General.ClampAngle(angle + 180);

			double turns = angle / 90.0;
			bool square = Math.Abs(turns - Math.Round(turns)) < 1e-9;
			quarterturns = square ? ((int)Math.Round(turns)) % 4 : 0;
			Vector2D offset = front ? start : end;
			if(square) offset = offset.GetRotated(Angle2D.DegToRad(quarterturns * 90.0));
			panx = (int)Math.Round(-offset.x) % Math.Max(width, 1);
			pany = (int)Math.Round(offset.y) % Math.Max(height, 1);
			return square;
		}
	}
}
