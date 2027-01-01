using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using CodeImp.DoomBuilder.ZDoom;

namespace CodeImp.DoomBuilder.Data
{
	// Per-part cost of the textures, flats, colormaps and sprites load stage, logged as Textures timing lines
	internal sealed class TexturesStageTiming
	{
		internal enum Part { Parse, WallImages, FlatImages, SpriteImages, GraphicDefinitions, SpriteDefinitions, Registration, Count }
		private enum WidthBucket { Elsewhere, Definitions, TexturesImages }

		private static TexturesStageTiming current;
		private readonly int thread = Thread.CurrentThread.ManagedThreadId;
		private readonly long[] ticks = new long[(int)Part.Count];
		private readonly int[] counts = new int[(int)Part.Count];
		private readonly long[] widthticks = new long[3];
		private readonly int[] widthcalls = new int[3];
		private int parsedtextures, parsedflats, parsedgraphics, parsedsprites;
		private WidthBucket bucket;

		// The stage's instance, only on the thread that started it
		internal static TexturesStageTiming Active
		{
			get
			{
				TexturesStageTiming t = current;
				return t != null && t.thread == Thread.CurrentThread.ManagedThreadId ? t : null;
			}
		}

		internal static TexturesStageTiming Begin() { return current = new TexturesStageTiming(); }
		internal static void End() { current = null; }

		internal long Enter(Part part)
		{
			if(part == Part.GraphicDefinitions || part == Part.SpriteDefinitions) bucket = WidthBucket.Definitions;
			else if(part == Part.WallImages || part == Part.FlatImages || part == Part.SpriteImages) bucket = WidthBucket.TexturesImages;
			return Stopwatch.GetTimestamp();
		}

		internal void Leave(Part part, long start, int count)
		{
			ticks[(int)part] += Stopwatch.GetTimestamp() - start;
			counts[(int)part] += count;
			bucket = WidthBucket.Elsewhere;
		}

		internal void AddParsed(TexturesParser parser)
		{
			parsedtextures += parser.Textures.Count() + parser.WallTextures.Count();
			parsedflats += parser.Flats.Count();
			parsedgraphics += parser.Graphics.Count();
			parsedsprites += parser.Sprites.Count();
		}

		internal void AddNameWidths(long start)
		{
			widthticks[(int)bucket] += Stopwatch.GetTimestamp() - start;
			widthcalls[(int)bucket]++;
		}

		internal void Log()
		{
			Write("TEXTURES parse (" + parsedtextures + " textures, " + parsedflats + " flats, " + parsedgraphics + " graphics, " + parsedsprites + " sprites)", ticks[(int)Part.Parse]);
			Write("TEXTURES wall images (" + counts[(int)Part.WallImages] + " images)", ticks[(int)Part.WallImages]);
			Write("TEXTURES flat images (" + counts[(int)Part.FlatImages] + " images)", ticks[(int)Part.FlatImages]);
			Write("TEXTURES sprite images (" + counts[(int)Part.SpriteImages] + " images)", ticks[(int)Part.SpriteImages]);
			Write("layer definitions graphic (" + counts[(int)Part.GraphicDefinitions] + " images)", ticks[(int)Part.GraphicDefinitions]);
			Write("layer definitions sprite (" + counts[(int)Part.SpriteDefinitions] + " images)", ticks[(int)Part.SpriteDefinitions]);
			Write("layer definition registration and clear", ticks[(int)Part.Registration]);
			Write("name widths in definitions (" + widthcalls[(int)WidthBucket.Definitions] + " calls)", widthticks[(int)WidthBucket.Definitions]);
			Write("name widths in TEXTURES images (" + widthcalls[(int)WidthBucket.TexturesImages] + " calls)", widthticks[(int)WidthBucket.TexturesImages]);
			Write("name widths elsewhere (" + widthcalls[(int)WidthBucket.Elsewhere] + " calls)", widthticks[(int)WidthBucket.Elsewhere]);
		}

		private static void Write(string part, long ticks)
		{
			General.WriteLogLine(StageTimer.FormatLine("Textures", part, ticks * 1000.0 / Stopwatch.Frequency));
		}
	}

	// Background decode cost per image class while a load's drain is pending, logged after the drain line
	internal sealed class BackgroundDrainTiming
	{
		private readonly object sync = new object();
		private readonly Dictionary<string, long[]> classes = new Dictionary<string, long[]>(StringComparer.Ordinal);

		internal void Add(Type type, long ticks)
		{
			lock(sync)
			{
				long[] entry;
				if(!classes.TryGetValue(type.Name, out entry)) classes[type.Name] = entry = new long[2];
				entry[0]++;
				entry[1] += ticks;
			}
		}

		internal void Log(long loaderstart, long lastenqueue, LayerSourceCache cache)
		{
			lock(sync)
			{
				List<string> names = new List<string>(classes.Keys);
				names.Sort(StringComparer.Ordinal);
				foreach(string name in names)
					General.WriteLogLine(StageTimer.FormatLine("Textures", "background " + name + " (" + classes[name][0] + " images)", classes[name][1] * 1000.0 / Stopwatch.Frequency));
			}
			General.WriteLogLine(StageTimer.FormatLine("Textures", "background last enqueue", (lastenqueue - loaderstart) * 1000.0 / Stopwatch.Frequency));
			if(cache != null)
				General.WriteLogLine(StageTimer.FormatLine("Textures", "layer cache (" + cache.Hits + " hits, " + cache.Misses + " misses, " + cache.PeakBytes + " bytes)", 0));
		}
	}
}
