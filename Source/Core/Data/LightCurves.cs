using System;

namespace CodeImp.DoomBuilder.Data
{
	internal sealed class LightCurve
	{
		internal const double BrightnessTolerance = 1e-7;
		private readonly byte[] values;

		internal LightCurve(byte[] values)
		{
			if(values == null || values.Length != 256) throw new ArgumentException("Expected 256 light levels.", "values");
			for(int i = 1; i < values.Length; i++)
				if(values[i] < values[i - 1]) throw new ArgumentException("The light curve must be nondecreasing.", "values");
			this.values = (byte[])values.Clone();
		}

		internal float At(int level) { return values[Math.Min(Math.Max(level, 0), 255)] / 255f; }

		internal int LevelFor(double brightness)
		{
			int lo = 0, hi = 255;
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
		// One byte per light level, in order. GL: mode 3, ambient 100, fog mode 1, distfog 70.
		internal static readonly LightCurve ZandronumGl = new LightCurve(Convert.FromBase64String(
			"AAAAKCkpKSkqKioqKysrLCwsLC0tLS0tLi4uLy8vMDAwMDExMTIyMjMzMzM0NDQ1NTU2NjY3Nzc4ODg4OTk6Ojo6Ozs8PDw9PT0+Pj4/P0BAQEFBQUJCQkNDREVFRUZGR0dHSEhJSUlKSktLTExMTU1OTk9PUFBRUVFSUlNTVFRhYWFhYWFhYWFhYWJiYmJiYmJkZmhqbnBydHZ4enx+gIKEhYeJi42PkZOVl5mbnZ+ho6WnqaqsrrCytLa4ury/v8HCw8TFxsfIycrLzM3Oz9DT1NXW19jZ2tvc3d7f4OHi4+Tl5ufo6err7O3u7/Dx8vP09fb3+Pn6+/z9/v///w=="));

		internal static readonly LightCurve ZandronumSoftware = Software();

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
