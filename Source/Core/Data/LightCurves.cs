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

		// Zandronum GL mode 3, ambient 20: gl_CalcLightLevel's remap in float, xs_CRoundToInt's half to even, and ambient clip
		internal static int ZandronumGlRemap(int level)
		{
			level = Math.Max(0, Math.Min(255, level));
			if(level == 0) return 0;
			int light = level < 192 ? (int)Math.Round(192f - (192 - level) * 1.95f, MidpointRounding.ToEven) : level;
			return Math.Max(light, 20);
		}

		// A wall at level with fake contrast rel under Zandronum GL: gl_CalcLightLevel adds it after the remap, a negative one halved below the ambient floor.
		// Fog follows the sector level, so At(level) carries it; light before fog is linear in the light value.
		internal static float ZandronumGlShown(int level, int rel) { return ZandronumGlShown(level, rel, level); }

		// sectorlevel: the front sector's own level, which drops the contrast from 253 even when the wall's light is absolute
		// (gl_walls.cpp GLWall::Process, a Transfer_WallLight target)
		internal static float ZandronumGlShown(int level, int rel, int sectorlevel)
		{
			level = Math.Max(0, Math.Min(255, level));
			if(level == 0) return 0f;
			int rellight = Math.Max(0, Math.Min(255, sectorlevel)) >= 253 ? 0 : level - rel > 256 ? 256 - level + rel : rel;
			int raw = level < 192 ? (int)Math.Round(192f - (192 - level) * 1.95f, MidpointRounding.ToEven) : level;
			if(raw < 20 && rellight < 0) rellight >>= 1;
			raw = Math.Max(raw, 20);
			int final = Math.Max(0, Math.Min(255, raw + rellight));
			return ZandronumGl.At(level) * ((float)final / raw);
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
