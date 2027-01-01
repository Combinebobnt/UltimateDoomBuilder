using System;

namespace CodeImp.DoomBuilder.Data
{
	internal sealed class LightCurve
	{
		internal const double BrightnessTolerance = 1e-7;
		private readonly byte[] values;

		internal LightCurve(byte[] values, int minimumLevel = 0)
		{
			if(values == null || values.Length != 256) throw new ArgumentException("Expected 256 light levels.", "values");
			if(minimumLevel < 0 || minimumLevel > 255) throw new ArgumentOutOfRangeException("minimumLevel");
			for(int i = 1; i < values.Length; i++)
				if(values[i] < values[i - 1]) throw new ArgumentException("The light curve must be nondecreasing.", "values");
			this.values = (byte[])values.Clone();
			MinimumLevel = minimumLevel;
		}

		// LevelFor never picks a lower level; the darkness then goes into the modulate patch.
		internal int MinimumLevel { get; }

		internal float At(int level) { return values[Math.Min(Math.Max(level, 0), 255)] / 255f; }

		internal int LevelFor(double brightness)
		{
			int lo = MinimumLevel, hi = 255;
			while(lo < hi)
			{
				int mid = (lo + hi) / 2;
				if(At(mid) + BrightnessTolerance < brightness) lo = mid + 1;
				else hi = mid;
			}
			return lo;
		}
	}

	internal static class LightCurves
	{
		// White wall at 256 map units, horizontal FOV 90, neutral post-processing and no fake contrast.
		// One byte per light level, in order. GL: mode 3, ambient 20, fog mode 1, distfog 70 (the defaults).
		// Levels from 145 remap above gl_light_ambient 100, so they render the same for any ambient up to 100.
		internal static readonly LightCurve ZandronumGl = new LightCurve(Convert.FromBase64String(
			"AAgICAgICAgICAkJCQkJCQkJCQkJCQkJCQkJCQoKCgoKCgoKCgoKCgoKCgoKCgsLCwsLCwsLCwsLCwsLCwwMDAwMDAwMDAwMDAwMDA0NDQ0NDQ0NDQ0NDQ0ODg4ODg4ODg4ODg4PDw8PEBIUFRcYGhweHyEjJScoKiwuLzEzNTdBQ0VHSUtNT1FTVVdZW1xeYGJkZmhqbG5wcnR2eHp8foCChIWHiYuNj5GTlZeZm52foaOlp6mqrK6wsrS2uLq8v7/BwsPExcbHyMnKy8zNzs/Q0tPU1dbX2Nna29zd3t/g4eLj5OXm5+jp6uvs7e7v8PHy8/T19vf4+fr7/P3+/w=="), 145);

		internal static readonly LightCurve ZandronumSoftware = Software();

		// ZandronumGl by final light value (after the mode 3 remap and ambient clip), so fake contrast can be added after the remap
		private static readonly float[] zandronumglfinal = FinalLight();

		// Zandronum GL mode 3, ambient 20: gl_CalcLightLevel's remap in float, xs_CRoundToInt's half to even, and ambient clip.
		// Distance fog follows the sector level, not the contrast-shifted one: under 1% at the curve's 256 units.
		internal static int ZandronumGlRemap(int level)
		{
			level = Math.Max(0, Math.Min(255, level));
			if(level == 0) return 0;
			int light = level < 192 ? (int)Math.Round(192f - (192 - level) * 1.95f, MidpointRounding.ToEven) : level;
			return Math.Max(light, 20);
		}

		// A wall of a sector at level with fake contrast rel under Zandronum GL: GLWall::Process's rellight, then
		// gl_CalcLightLevel, which adds it after the remap and halves a negative one at the ambient floor
		internal static float ZandronumGlShown(int level, int rel)
		{
			level = Math.Max(0, Math.Min(255, level));
			if(level == 0) return zandronumglfinal[0];
			int rellight = level >= 253 ? 0 : level - rel > 256 ? 256 - level + rel : rel;
			int raw = level < 192 ? (int)Math.Round(192f - (192 - level) * 1.95f, MidpointRounding.ToEven) : level;
			if(raw < 20 && rellight < 0) rellight >>= 1;
			return zandronumglfinal[Math.Max(0, Math.Min(255, Math.Max(raw, 20) + rellight))];
		}

		// Each level's brightness at its remapped light value; values no level reaches are interpolated
		private static float[] FinalLight()
		{
			float[] result = new float[256];
			bool[] known = new bool[256];
			for(int level = 0; level < 256; level++)
			{
				int v = ZandronumGlRemap(level);
				result[v] = Math.Max(result[v], ZandronumGl.At(level));
				known[v] = true;
			}
			int last = 0;
			for(int v = 1; v < 256; v++)
			{
				if(!known[v]) continue;
				for(int k = last + 1; k < v; k++) result[k] = result[last] + (result[v] - result[last]) * (k - last) / (v - last);
				last = v;
			}
			for(int k = last + 1; k < 256; k++) result[k] = result[last];
			return result;
		}

		// UZDoom GL mode 1, gamma 2.2, unit whitepoint/contrast/saturation, no tonemap, bloom or SSAO.
		internal static readonly LightCurve UZDoomGl = new LightCurve(Convert.FromBase64String(
			"CAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAkLDQ8RExUXGRsdHyEjJScoKiwuMDI0Njg6PD5AQkRGSElLTU9RU1VXWVtdX2BiZGZoamxucHFzdXd5e31+gIKEhoiKi42PkZOVl5ianJ6goqOlp6mrra6wsrS2uLm7vb/BwsTGyMrLzc/R09XX2Nrc3uDh4+Xn6ers7vDy9PX3+fv9/v///////////////////////////////////w=="));

		private static LightCurve Software()
		{
			byte[] values = new byte[256];
			for(int i = 0; i < 101; i++) values[i] = 7;
			Convert.FromBase64String("ExMTExsbGxsjIyMjJycnJy8vLy83Nzc3Q0NDQ0dHR0dPT09PV1dXV2NjY2Nra2trb29vb3d3d3d/f39/i4uLi5OTk5OXl5eXn5+fn6enp6ezs7Ozt7e3t7+/v7/Hx8fH09PT09vb29vf39/f5+fn5+/v7+////////////////////////////////////////////////////8=").CopyTo(values, 101);
			return new LightCurve(values);
		}
	}
}
