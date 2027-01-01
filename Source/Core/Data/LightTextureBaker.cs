using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Rendering;

namespace CodeImp.DoomBuilder.Data
{
	internal struct LightTextureVertex
	{
		// Material is unwrapped destination texel space; Atlas is normalized UV in Triangle.Layer.
		internal readonly Vector2D Material, Atlas;
		internal LightTextureVertex(Vector2D material, Vector2D atlas) { Material = material; Atlas = atlas; }
	}

	internal struct LightTextureTriangle
	{
		internal readonly LightTextureVertex A, B, C;
		internal readonly int Layer;
		internal LightTextureTriangle(LightTextureVertex a, LightTextureVertex b, LightTextureVertex c, int layer)
		{
			A = a; B = b; C = c; Layer = layer;
		}
	}

	internal sealed class LightTextureRaster
	{
		internal readonly int Width, Height;
		internal readonly float Ambient;
		internal readonly Vector3f[] Light; // Negative X marks padding outside the visible surface.
		internal double Peak { get; set; }
		internal bool HasLight { get; set; }

		internal LightTextureRaster(int width, int height, float ambient, Vector3f[] light)
		{
			Width = width; Height = height; Ambient = ambient; Light = light;
		}
	}

	internal static class LightTextureBaker
	{
		internal const int MaxSize = 4096;
		private const float LightThreshold = 2f / 255;

		// Keep the base tile's repeat phase and cover every intersected texel, even at a fractional offset.
		internal static int Dimension(double min, double max, int basetile, bool poweroftwo)
		{
			if(basetile < 1 || basetile > MaxSize || !Finite(min) || !Finite(max) || max <= min) return 0;
			if(poweroftwo && (basetile & (basetile - 1)) != 0) return 0;
			double span = Math.Ceiling(max) - Math.Floor(min);
			if(span > MaxSize) return 0;
			if(!poweroftwo)
			{
				int size = ((int)span + basetile - 1) / basetile * basetile;
				return size <= MaxSize ? size : 0;
			}
			int dimension = basetile;
			while(dimension < span) dimension *= 2;
			return dimension;
		}

		internal static Vector2D FlatTexel(Vector2D world, Vector2D pan, Vector2D scale, double angle)
		{
			// GL applies its texture matrix to (world.x, -world.y). Angle is in radians.
			double sin = Math.Sin(angle), cos = Math.Cos(angle);
			return new Vector2D((world.x * cos - world.y * sin + pan.x) * scale.x,
				(-world.x * sin - world.y * cos + pan.y) * scale.y);
		}

		// Only valid for resolved unit intrinsic and sidedef scales. The caller rejects other mappings.
		internal static Vector2D WallTexel(double t, double z, double length, double anchor,
			Vector2D offset, bool heightpegged, int destinationheight)
		{
			return new Vector2D(t * length + offset.x, anchor + offset.y - z + (heightpegged ? destinationheight : 0));
		}

		internal static Vector3f SampleAtlas(float[] rgba, int size, Vector2D uv)
		{
			int a, b, c, d;
			float fx, fy;
			Bilinear(size, uv, out a, out b, out c, out d, out fx, out fy);
			a *= 4; b *= 4; c *= 4; d *= 4;
			return new Vector3f(Interpolate(rgba[a], rgba[b], rgba[c], rgba[d], fx, fy),
				Interpolate(rgba[a + 1], rgba[b + 1], rgba[c + 1], rgba[d + 1], fx, fy),
				Interpolate(rgba[a + 2], rgba[b + 2], rgba[c + 2], rgba[d + 2], fx, fy));
		}

		// The same filter on packed RGB half floats starting at offset, decoded through table.
		internal static Vector3f SampleAtlas(ushort[] rgb, long offset, float[] table, int size, Vector2D uv)
		{
			int a, b, c, d;
			float fx, fy;
			Bilinear(size, uv, out a, out b, out c, out d, out fx, out fy);
			long pa = offset + a * 3L, pb = offset + b * 3L, pc = offset + c * 3L, pd = offset + d * 3L;
			Vector3f result = new Vector3f();
			for(int k = 0; k < 3; k++)
			{
				float v = Interpolate(table[rgb[pa + k]], table[rgb[pb + k]], table[rgb[pc + k]], table[rgb[pd + k]], fx, fy);
				if(k == 0) result.X = v; else if(k == 1) result.Y = v; else result.Z = v;
			}
			return result;
		}

		private static void Bilinear(int size, Vector2D uv, out int a, out int b, out int c, out int d, out float fx, out float fy)
		{
			double x = Math.Max(0, Math.Min(uv.x * size - 0.5, size - 1));
			double y = Math.Max(0, Math.Min(uv.y * size - 0.5, size - 1));
			int left = (int)x, right = Math.Min(left + 1, size - 1);
			int top = (int)y, bottom = Math.Min(top + 1, size - 1);
			fx = (float)(x - left); fy = (float)(y - top);
			a = top * size + left; b = top * size + right;
			c = bottom * size + left; d = bottom * size + right;
		}

		private static float Interpolate(float a, float b, float c, float d, float fx, float fy)
		{
			return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy;
		}

		// A group contains one plane or every visible part of a sidedef. Caller refuses unsupported parts first.
		internal static int GroupLevel(IReadOnlyList<LightTextureRaster> parts, LightCurve curve)
		{
			return parts.Any(p => p.HasLight) ? curve.LevelFor(parts.Max(p => p.Peak)) : -1;
		}

		// Returns null only when unchanged material pixels suffice at the chosen absolute light level.
		internal static int[] Modulation(LightTextureRaster part, LightCurve curve, int level, out int clipped)
		{
			if(level < 0 || level > 255) throw new ArgumentOutOfRangeException("level");
			return Modulation(part, curve.At(level), out clipped);
		}

		// denominator: the brightness the surface shows with a white texture
		internal static int[] Modulation(LightTextureRaster part, float denominator, out int clipped)
		{
			clipped = 0;
			int[] pixels = null;
			int padding = Channel(part.Ambient, denominator) * 0x010101;
			for(int i = 0; i < part.Light.Length; i++)
			{
				Vector3f value = part.Light[i];
				bool covered = value.X >= 0;
				if(!covered) value = new Vector3f();
				double ambient = part.Ambient;
				double r = ambient + value.X, g = ambient + value.Y, b = ambient + value.Z;
				if(covered && Math.Max(r, Math.Max(g, b)) > denominator + LightCurve.BrightnessTolerance) clipped++;
				int rgb = Channel(r, denominator) << 16 | Channel(g, denominator) << 8 | Channel(b, denominator);
				if(pixels == null && covered && rgb != 0xffffff)
				{
					pixels = new int[part.Light.Length];
					for(int j = 0; j < i; j++) pixels[j] = part.Light[j].X >= 0 ? -1 : unchecked((int)0xff000000) | padding;
				}
				if(pixels != null) pixels[i] = unchecked((int)0xff000000) | rgb;
			}
			return pixels;
		}

		// The ambient alone at level over width x height, as Modulation writes a zero-light texel; null when white.
		// With shared, equal patches are one read-only array.
		internal static int[] UniformPatch(int width, int height, float ambient, LightCurve curve, int level, IDictionary<long, int[]> shared = null)
		{
			if(level < 0 || level > 255) throw new ArgumentOutOfRangeException("level");
			return UniformPatch(width, height, ambient, curve.At(level), shared);
		}

		internal static int[] UniformPatch(int width, int height, float ambient, float denominator, IDictionary<long, int[]> shared = null)
		{
			int channel = Channel(ambient, denominator);
			if(channel == 255) return null;
			long key = ((long)channel << 48) | ((long)width << 24) | (uint)height;
			int[] pixels;
			if(shared != null && shared.TryGetValue(key, out pixels)) return pixels;
			pixels = new int[width * height];
			if(shared != null) shared.Add(key, pixels);
			int argb = unchecked((int)0xff000000) | channel * 0x010101;
			for(int i = 0; i < pixels.Length; i++) pixels[i] = argb;
			return pixels;
		}

		private static int Channel(double target, float ceiling)
		{
			if(ceiling == 0) return 255;
			return (int)Math.Round(Math.Min(target / ceiling, 1) * 255, MidpointRounding.AwayFromZero);
		}

		// Samples the atlas at texel centers, or at a point on the polygon for a partially covered edge texel.
		internal static LightTextureRaster Rasterize(int width, int height, float ambient,
			IReadOnlyList<LightTextureTriangle> triangles, Func<int, Vector2D, Vector3f> sample, CancellationToken cancel)
		{
			if(width < 1 || width > MaxSize || height < 1 || height > MaxSize) throw new ArgumentOutOfRangeException("width/height");
			if(float.IsNaN(ambient) || ambient < 0 || ambient > 1) throw new ArgumentOutOfRangeException("ambient");
			cancel.ThrowIfCancellationRequested();
			ValidateFootprint(triangles, width, height);
			Vector3f[] pixels = new Vector3f[width * height];
			float[] scores = new float[pixels.Length];
			for(int i = 0; i < pixels.Length; i++) pixels[i].X = -1;
			Vector2D[] tri = new Vector2D[3], rowa = new Vector2D[8], rowb = new Vector2D[8];
			Vector2D[] cella = new Vector2D[8], cellb = new Vector2D[8];
			foreach(LightTextureTriangle triangle in triangles)
			{
				Vector2D a = triangle.A.Material, b = triangle.B.Material, c = triangle.C.Material;
				Vector2D e1 = b - a, e2 = c - a;
				double det = e1.x * e2.y - e1.y * e2.x;
				if(det == 0) continue;
				tri[0] = a; tri[1] = b; tri[2] = c;
				double miny = Math.Floor(Math.Min(a.y, Math.Min(b.y, c.y))), maxy = Math.Ceiling(Math.Max(a.y, Math.Max(b.y, c.y)));
				Vector2D gradB = new Vector2D(e2.y / det, -e2.x / det), gradC = new Vector2D(-e1.y / det, e1.x / det);
				double margA = Margin(gradB + gradC), margB = Margin(gradB), margC = Margin(gradC);
				for(int y = (int)miny; y < (int)maxy; y++)
				{
					cancel.ThrowIfCancellationRequested();
					int count = Clip(tri, 3, rowa, false, y, true);
					count = Clip(rowa, count, rowb, false, y + 1.0, false);
					if(count < 3) continue;
					double left = rowb[0].x, right = left;
					for(int i = 1; i < count; i++) { left = Math.Min(left, rowb[i].x); right = Math.Max(right, rowb[i].x); }
					int row = Wrap(y, height) * width;
					for(int x = (int)Math.Floor(left); x < (int)Math.Ceiling(right); x++)
					{
						Vector2D point = new Vector2D(x + 0.5, y + 0.5) - a;
						double wb = point.x * gradB.x + point.y * gradB.y, wc = point.x * gradC.x + point.y * gradC.y, wa = 1 - wb - wc;
						// Rank competing triangles by center coverage. Only clipping decides edge coverage.
						float score = (float)(1 + Math.Min(wa / margA, Math.Min(wb / margB, wc / margC)));
						int index = row + Wrap(x, width);
						if(pixels[index].X >= 0 && score <= scores[index]) continue;
						if(wa < 0 || wb < 0 || wc < 0)
						{
							int n = Clip(rowb, count, cella, true, x, true);
							n = Clip(cella, n, cellb, true, x + 1.0, false);
							Vector2D inside;
							if(!Interior(cellb, n, out inside)) continue;
							point = inside - a;
							wb = point.x * gradB.x + point.y * gradB.y;
							wc = point.x * gradC.x + point.y * gradC.y;
							wa = 1 - wb - wc;
						}
						scores[index] = score;
						if(triangle.Layer < 0) { pixels[index] = new Vector3f(); continue; }
						Vector2D uv = (triangle.A.Atlas * wa + triangle.B.Atlas * wb + triangle.C.Atlas * wc) / (wa + wb + wc);
						Vector3f rgb = sample(triangle.Layer, uv);
						if(!Finite(rgb.X) || !Finite(rgb.Y) || !Finite(rgb.Z)) throw new InvalidOperationException("Non-finite lightmap texel.");
						pixels[index] = new Vector3f(Math.Max(0, rgb.X), Math.Max(0, rgb.Y), Math.Max(0, rgb.Z));
					}
				}
			}
			double peak = 0;
			for(int i = 0; i < pixels.Length; i++)
			{
				if((i & 16383) == 0) cancel.ThrowIfCancellationRequested();
				Vector3f rgb = pixels[i];
				if(rgb.X < 0) continue;
				peak = Math.Max(peak, Math.Max(rgb.X, Math.Max(rgb.Y, rgb.Z)));
			}
			return new LightTextureRaster(width, height, ambient, pixels) { Peak = ambient + peak, HasLight = peak > LightThreshold };
		}

		private static int Clip(Vector2D[] source, int count, Vector2D[] target, bool xaxis, double edge, bool lower)
		{
			int n = 0;
			for(int i = 0; i < count; i++)
			{
				Vector2D a = source[i], b = source[(i + 1) % count];
				double da = (xaxis ? a.x : a.y) - edge, db = (xaxis ? b.x : b.y) - edge;
				if(!lower) { da = -da; db = -db; }
				if(da >= 0) target[n++] = a;
				if((da > 0 && db < 0) || (da < 0 && db > 0)) target[n++] = a + (b - a) * (da / (da - db));
			}
			return n;
		}

		private static bool Interior(Vector2D[] polygon, int count, out Vector2D inside)
		{
			inside = new Vector2D();
			if(count < 3) return false;
			double area = 0;
			for(int i = 1; i + 1 < count; i++)
			{
				Vector2D a = polygon[i] - polygon[0], b = polygon[i + 1] - polygon[0];
				double weight = a.x * b.y - a.y * b.x;
				inside += (a + b) * weight;
				area += weight;
			}
			if(area == 0) return false;
			inside = polygon[0] + inside / (3 * area);
			return true;
		}

		private static void ValidateFootprint(IReadOnlyList<LightTextureTriangle> triangles, int width, int height)
		{
			double minx = int.MaxValue, miny = int.MaxValue, maxx = int.MinValue, maxy = int.MinValue;
			foreach(LightTextureTriangle t in triangles)
			{
				if(!t.A.Material.IsFinite() || !t.B.Material.IsFinite() || !t.C.Material.IsFinite() ||
				   (t.Layer >= 0 && (!t.A.Atlas.IsFinite() || !t.B.Atlas.IsFinite() || !t.C.Atlas.IsFinite())))
					throw new ArgumentException("A triangle has non-finite coordinates.", "triangles");
				minx = Math.Min(minx, Math.Min(t.A.Material.x, Math.Min(t.B.Material.x, t.C.Material.x)));
				miny = Math.Min(miny, Math.Min(t.A.Material.y, Math.Min(t.B.Material.y, t.C.Material.y)));
				maxx = Math.Max(maxx, Math.Max(t.A.Material.x, Math.Max(t.B.Material.x, t.C.Material.x)));
				maxy = Math.Max(maxy, Math.Max(t.A.Material.y, Math.Max(t.B.Material.y, t.C.Material.y)));
			}
			if(Math.Ceiling(maxx) - Math.Floor(minx) > width || Math.Ceiling(maxy) - Math.Floor(miny) > height ||
			   minx < int.MinValue || maxx > int.MaxValue || miny < int.MinValue || maxy > int.MaxValue)
				throw new ArgumentException("The triangles do not fit one destination tile.", "triangles");
		}

		private static double Margin(Vector2D v) { return (Math.Abs(v.x) + Math.Abs(v.y)) * 0.5; }
		private static int Wrap(int pos, int period) { int r = pos % period; return r < 0 ? r + period : r; }
		private static bool Finite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }
	}
}
