#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

#endregion

namespace CodeImp.DoomBuilder.Compilers
{
	// One ZDRay build on the baker list
	internal sealed class LightmapBakerEntry
	{
		public readonly string Name;
		public string Path;

		public LightmapBakerEntry(string name, string path)
		{
			Name = name;
			Path = path ?? string.Empty;
		}
	}

	// The baker shipped beside the editor, when this build has one
	internal static class LightmapBakerLocator
	{
		public const string OVERRIDE_VARIABLE = "UDB_BUNDLED_BAKER"; // a path, for tests
		public const string FOLDER = "Baker";

		// Null when this build ships no baker
		public static string Bundled()
		{
			string forced = Environment.GetEnvironmentVariable(OVERRIDE_VARIABLE);
			if(!string.IsNullOrEmpty(forced)) return (File.Exists(forced) ? forced : null);
			if(General.AppPath == null) return null;
			string name = (Environment.OSVersion.Platform == PlatformID.Win32NT ? "zdray.exe" : "zdray");
			string path = Path.Combine(General.AppPath, FOLDER, name);
			return (File.Exists(path) ? path : null);
		}
	}

	internal sealed class LightmapBakeSettings
	{
		public const int DEFAULT_TEXTURE_SIZE = 1024;
		public static readonly int[] TEXTURE_SIZES = { 128, 256, 512, 1024, 2048, 4096 };
		public const string BUNDLED = "bundled"; // Active's value for the bundled baker, never an entry's name
		private const string SETTING = "lightmapbaker.";

		// The user's ZDRay builds; one of them or the bundled baker is active
		public readonly List<LightmapBakerEntry> Bakers = new List<LightmapBakerEntry>();
		public string Active = BUNDLED;
		public Func<string> BundledBaker = LightmapBakerLocator.Bundled;
		private string pinnedpath, pinnedlabel; // a With() copy keeps the baker it was made with

		public LightmapBakeQuality Quality = new LightmapBakeQuality(); // requested; Effective() is what runs
		public int Threads; // 0 = automatic
		public bool CpuOnly;
		public LightmapBakerFeatures Features = LightmapBakerFeatures.None;

		// This machine's CPU bake cost in thread seconds per estimated texel, by LightmapBakeEstimate.CostKey;
		// absent until a bake measures it
		public readonly Dictionary<string, double> Cost = new Dictionary<string, double>(StringComparer.Ordinal);

		public int TextureSize { get { return Quality.TextureSize; } set { Quality.TextureSize = value; } }

		public double CostOf(LightmapBakeQuality quality)
		{
			double cost;
			return (Cost.TryGetValue(LightmapBakeEstimate.CostKey(quality), out cost) ? cost : 0);
		}

		// The quality this baker will actually bake at
		public LightmapBakeQuality EffectiveQuality() { return Quality.Effective(Features); }

		// A copy whose quality can be changed without touching these settings (Quick bake). It keeps
		// today's baker, so a job's features and executable stay one baker's if the list changes.
		public LightmapBakeSettings With(LightmapBakeQuality quality)
		{
			LightmapBakeSettings s = (LightmapBakeSettings)MemberwiseClone();
			s.Quality = quality.Clone();
			s.pinnedpath = BakerPath;
			s.pinnedlabel = ActiveLabel;
			return s;
		}

		#region ================== Baker list

		// The active list entry, null while the bundled baker is active
		public LightmapBakerEntry ActiveEntry
		{
			get { return (Active == BUNDLED ? null : Bakers.Find(b => b.Name == Active)); }
		}

		// The name of the baker a bake would run: an entry's, BUNDLED, or null when there is none.
		// With no bundled baker in this build, the first entry whose file exists stands in for it.
		public string ResolvedName
		{
			get
			{
				LightmapBakerEntry entry = ActiveEntry;
				if(entry != null) return entry.Name;
				if(BundledBaker() != null) return BUNDLED;
				entry = Bakers.Find(b => File.Exists(b.Path));
				return (entry != null ? entry.Name : null);
			}
		}

		// The executable a bake would run, empty when there is none
		public string BakerPath
		{
			get
			{
				if(pinnedpath != null) return pinnedpath;
				string name = ResolvedName;
				if(name == null) return string.Empty;
				return (name == BUNDLED ? BundledBaker() : Bakers.Find(b => b.Name == name).Path) ?? string.Empty;
			}
			// Replaces the active entry, or adds one while the bundled baker is active. The entry is
			// renamed after the new file; an empty path removes it.
			set
			{
				string path = value ?? string.Empty;
				LightmapBakerEntry entry = ActiveEntry;
				int index = (entry != null ? Bakers.IndexOf(entry) : Bakers.Count);
				if(entry != null) RemoveBaker(entry.Name);
				if(path.Length == 0) return;
				entry = new LightmapBakerEntry(UniqueName(NameOf(path)), path);
				Bakers.Insert(index, entry);
				Active = entry.Name;
			}
		}

		// What the picker shows for the active baker
		public string ActiveLabel
		{
			get
			{
				if(pinnedlabel != null) return pinnedlabel;
				string name = ResolvedName;
				return (name == null ? "none" : DisplayName(name));
			}
		}

		public const string BUNDLED_LABEL = "Bundled ZDRay fork";

		public static string DisplayName(string name) { return (name == BUNDLED ? BUNDLED_LABEL : name); }

		// The picker's list: the bundled baker first (named BUNDLED) when this build has one, then the entries
		public List<LightmapBakerEntry> Choices()
		{
			List<LightmapBakerEntry> choices = new List<LightmapBakerEntry>();
			string bundled = BundledBaker();
			if(bundled != null) choices.Add(new LightmapBakerEntry(BUNDLED, bundled));
			choices.AddRange(Bakers);
			return choices;
		}

		// A list line: the name and which build it is. features is null until the baker has answered.
		public static string ChoiceLabel(string name, bool exists, LightmapBakerFeatures features)
		{
			if(!exists) return DisplayName(name) + " (not found)";
			return DisplayName(name) + (features != null ? " (" + features.Describe() + ")" : "");
		}

		// The entry for this executable, added under its file's name when the list doesn't hold it
		public LightmapBakerEntry AddBaker(string path)
		{
			LightmapBakerEntry entry = Bakers.Find(b => b.Path == path);
			if(entry != null) return entry;
			entry = new LightmapBakerEntry(UniqueName(NameOf(path)), path);
			Bakers.Add(entry);
			return entry;
		}

		// Removing the active entry leaves the bundled baker active
		public void RemoveBaker(string name)
		{
			Bakers.RemoveAll(b => b.Name == name);
			if(Active == name) Active = BUNDLED;
		}

		private static string NameOf(string path)
		{
			// Either separator: a Windows path in settings imported on Linux still names its file
			string file = path.Substring(path.LastIndexOfAny(new[] { '/', '\\' }) + 1);
			if(file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) file = file.Substring(0, file.Length - 4);
			return (file.Trim().Length > 0 ? file.Trim() : "zdray");
		}

		private string UniqueName(string wanted)
		{
			string name = wanted;
			for(int n = 2; name == BUNDLED || Bakers.Exists(b => b.Name == name); n++) name = wanted + " " + n;
			return name;
		}

		// Reads lightmapbaker.bakers, .active and .path (the one baker of builds from before the list)
		public void ReadBakers(IO.Configuration cfg)
		{
			Bakers.Clear();
			System.Collections.IDictionary stored = cfg.ReadSetting(SETTING + "bakers", new System.Collections.Hashtable());
			SortedDictionary<int, System.Collections.IDictionary> ordered = new SortedDictionary<int, System.Collections.IDictionary>();
			foreach(System.Collections.DictionaryEntry e in stored)
			{
				int index;
				string key = e.Key.ToString();
				if(key.StartsWith("baker", StringComparison.Ordinal) && e.Value is System.Collections.IDictionary
					&& int.TryParse(key.Substring(5), NumberStyles.None, CultureInfo.InvariantCulture, out index))
					ordered[index] = (System.Collections.IDictionary)e.Value;
			}
			foreach(System.Collections.IDictionary b in ordered.Values)
			{
				string name = Convert.ToString(b["name"], CultureInfo.InvariantCulture) ?? string.Empty;
				string path = Convert.ToString(b["path"], CultureInfo.InvariantCulture) ?? string.Empty;
				if(name.Length == 0 || path.Length == 0 || name == BUNDLED || Bakers.Exists(x => x.Name == name)) continue;
				Bakers.Add(new LightmapBakerEntry(name, path));
			}

			string active = cfg.ReadSetting(SETTING + "active", "");
			Active = (Bakers.Exists(b => b.Name == active) ? active : BUNDLED);

			// This build writes path only as the active entry's. Anything else in it was set by a build
			// from before the list or came in with an older settings export, and is the baker asked for.
			string oldpath = cfg.ReadSetting(SETTING + "path", "");
			if(oldpath.Length > 0) Active = AddBaker(oldpath).Name;
		}

		public void WriteBakers(IO.Configuration cfg)
		{
			// The configuration is the one loaded at startup, so removed entries would come back
			cfg.DeleteSetting(SETTING + "bakers");
			for(int i = 0; i < Bakers.Count; i++)
			{
				string prefix = SETTING + "bakers.baker" + i.ToString(CultureInfo.InvariantCulture);
				cfg.WriteSetting(prefix + ".name", Bakers[i].Name);
				cfg.WriteSetting(prefix + ".path", Bakers[i].Path);
			}
			LightmapBakerEntry entry = ActiveEntry;
			cfg.WriteSetting(SETTING + "active", entry != null ? entry.Name : BUNDLED);

			// path keeps builds from before the list baking with the same executable. The bundled
			// baker is not written to it: it would come back as an entry tied to this install's folder.
			if(entry != null && entry.Path.Length > 0) cfg.WriteSetting(SETTING + "path", entry.Path);
			else cfg.DeleteSetting(SETTING + "path");
		}

		#endregion

		// The baker's own default is 64 threads, too many for most machines
		public int EffectiveThreads(int processorcount)
		{
			return (Threads > 0 ? Threads : Math.Max(1, Math.Min(processorcount, 4)));
		}

		// Null when the baker can run, else why not
		public string BakerProblem()
		{
			if(string.IsNullOrEmpty(BakerPath)) return "No ZDRay executable is set.";
			if(!File.Exists(BakerPath)) return "The ZDRay executable was not found: " + BakerPath;
			return null;
		}
	}

	// A successful bake's output WAD and the fingerprint of the map it was baked from
	internal sealed class LightmapBakeCache
	{
		public readonly string WadPath;
		public readonly string Fingerprint;
		public readonly string Summary;
		public readonly LightmapBakeQuality Quality; // null when unknown (a lump not saved by this editor)
		public readonly string LumpSha;              // SHA-256 of the stored LIGHTMAP lump, null when unread
		public readonly double Seconds;              // the bake's wall time, negative for a lump the map came with
		public readonly string[] Log;                // the baker's output, null for a lump the map came with

		public LightmapBakeCache(string wadpath, string fingerprint, string summary, LightmapBakeQuality quality = null, string lumpsha = null, double seconds = -1, string[] log = null)
		{
			WadPath = wadpath;
			Fingerprint = fingerprint;
			Summary = summary;
			Quality = quality;
			LumpSha = lumpsha;
			Seconds = seconds;
			Log = log;
		}
	}

	// What a bake is for: the map's LIGHTMAP lump, or light baked into generated textures (consumed, never kept)
	internal enum LightmapBakePurpose
	{
		Lightmap,
		Textures
	}

	// One bake run: its input and output files, deleted on Dispose unless the output was taken
	internal sealed class LightmapBakeJob : IDisposable
	{
		public readonly LightmapBakePurpose Purpose;
		public readonly string InputPath;
		public readonly string OutputPath;
		public readonly string Fingerprint;
		public readonly string EmissivePath;    // the baker's --emissive file, null when none is passed
		public readonly string EmissiveSummary; // null when no EMITDEFS is loaded
		public readonly LightmapBakeQuality Quality; // what the baker was asked to run at, after its features
		public LightmapBakerFeatures Features = LightmapBakerFeatures.None; // the baker's, as probed when it started
		public string BakerLabel;          // the baker's list line, for the result message
		public string IgnoredSources;      // the map's light sources the baker ignores, as one sentence; null for none
		public int Threads = 1;            // the -j the baker ran with
		public long EstimatedTexels = -1;  // the estimate's texel count for this bake
		public readonly LightmapBaker Baker = new LightmapBaker();
		private bool outputtaken;

		public LightmapBakeJob(LightmapBakePurpose purpose, string inputpath, string outputpath, string fingerprint, string emissivepath = null, string emissivesummary = null, LightmapBakeQuality quality = null)
		{
			Purpose = purpose;
			InputPath = inputpath;
			OutputPath = outputpath;
			Fingerprint = fingerprint;
			EmissivePath = emissivepath;
			EmissiveSummary = emissivesummary;
			Quality = quality;
		}

		public string TakeOutput()
		{
			outputtaken = true;
			return OutputPath;
		}

		public void Dispose()
		{
			Baker.Dispose();
			Delete(InputPath);
			if(EmissivePath != null) Delete(EmissivePath);
			if(!outputtaken) Delete(OutputPath);
		}

		private static void Delete(string path)
		{
			try { if(File.Exists(path)) File.Delete(path); }
			catch(IOException) { }
			catch(UnauthorizedAccessException) { }
		}
	}

	// Parses the baker's console output. Progress segments end in '\r', other lines in '\n'.
	internal sealed class LightmapBakeProgress
	{
		public const int MAX_LINES = 5000;

		private static readonly Regex SIDES = new Regex(@"^Sides:\s*(\d+)\s*/\s*(\d+)$");
		private static readonly Regex SUBSECTORS = new Regex(@"^Subsectors:\s*(\d+)\s*/\s*(\d+)$");
		private static readonly Regex TRACING = new Regex(@"^(\d+(?:\.\d+)?)%\s+(\d+)\s*/\s*(\d+)$");
		private static readonly Regex BSP = new Regex(@"^BSP:\s*(\d+(?:\.\d+)?)%$");

		private readonly Queue<string> lines = new Queue<string>();
		private readonly Dictionary<bool, string> partial = new Dictionary<bool, string> { { false, "" }, { true, "" } };

		public string Stage { get; private set; }
		public bool GpuIgnoredSamples { get; private set; } // the GPU tracer ran at its own sample counts
		public double Fraction { get; private set; } // -1 when unknown
		public long TracedTexels { get; private set; } // the tracer's work items (texels and light probes), 0 when unknown
		public bool CpuTraced { get; private set; } // the CPU tracer finished; its stage can't be timed, as a pipe buffers the baker's output

		public LightmapBakeProgress()
		{
			Stage = "Starting";
			Fraction = -1;
		}

		public int DroppedLines { get; private set; } // the oldest lines past MAX_LINES
		private int bakerlines; // lines the baker printed, the editor's notes not counted
		public int LineCount { get { return DroppedLines + lines.Count; } } // every line seen, so a change shows

		// The log the baker printed, progress segments excluded, newest MAX_LINES kept
		public string[] Lines
		{
			get
			{
				if(DroppedLines == 0) return lines.ToArray();
				List<string> result = new List<string> { "(" + DroppedLines + " earlier lines not kept)" };
				result.AddRange(lines);
				return result.ToArray();
			}
		}

		// The lines from the index'th line seen on, and in end the count seen; null when some of them
		// were already dropped
		public string[] LinesFrom(int index, out int end)
		{
			end = LineCount;
			if(index < DroppedLines) return null;
			return lines.Skip(index - DroppedLines).ToArray();
		}

		// The last line, which holds the reason when the baker stops on an error
		public string LastLine { get { return bakerlines > 0 && lines.Count > 0 ? lines.Last() : null; } }

		// A line of the editor's own, written before the baker starts; never the baker's failure reason
		public void Note(string line) { Add(line); }

		// Feeds a chunk of one stream; text may split anywhere
		public void Feed(string text, bool stderr)
		{
			string pending = partial[stderr] + text;
			int start = 0;
			for(int i = 0; i < pending.Length; i++)
			{
				if(pending[i] != '\r' && pending[i] != '\n') continue;
				Segment(pending.Substring(start, i - start));
				start = i + 1;
			}
			partial[stderr] = pending.Substring(start);
		}

		// Flushes an unterminated last segment when the process has ended
		public void End()
		{
			foreach(bool stream in new[] { false, true })
			{
				if(partial[stream].Length > 0) Segment(partial[stream]);
				partial[stream] = "";
			}
		}

		private void Segment(string raw)
		{
			string s = raw.Trim();
			if(s.Length == 0) return;

			Match m;
			if((m = SIDES.Match(s)).Success) SetFraction("Building side surfaces", m.Groups[1].Value, m.Groups[2].Value);
			else if((m = SUBSECTORS.Match(s)).Success) SetFraction("Building subsector surfaces", m.Groups[1].Value, m.Groups[2].Value);
			else if((m = TRACING.Match(s)).Success)
			{
				SetFraction("Ray tracing", m.Groups[2].Value, m.Groups[3].Value);
				TracedTexels = long.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
			}
			else if((m = BSP.Match(s)).Success)
			{
				Stage = "Building nodes";
				Fraction = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 100.0;
			}
			else
			{
				if(s == "Ray tracing in progress...") { Stage = "Ray tracing"; Fraction = 0; }
				else if(s.StartsWith("GPU ray tracing ignores --samples", StringComparison.Ordinal)) GpuIgnoredSamples = true;
				else if(s == "Ray tracing complete" || s == "Ray trace complete")
				{
					// "Ray trace complete" is the GPU tracer's, whose cost says nothing about the CPU's
					Stage = "Writing output";
					Fraction = -1;
					if(s == "Ray tracing complete") CpuTraced = true;
				}
				bakerlines++;
				Add(s);
			}
		}

		private void Add(string line)
		{
			lines.Enqueue(line);
			while(lines.Count > MAX_LINES)
			{
				lines.Dequeue();
				DroppedLines++;
			}
		}

		private void SetFraction(string stage, string done, string total)
		{
			Stage = stage;
			long d = long.Parse(done, CultureInfo.InvariantCulture);
			long t = long.Parse(total, CultureInfo.InvariantCulture);
			Fraction = (t > 0 ? Math.Min(1.0, (double)d / t) : -1);
		}
	}

	// Runs the ZDRay baker on a prepared WAD, off the UI thread, and can be cancelled
	internal sealed class LightmapBaker : IDisposable
	{
		private readonly object sync = new object();
		private readonly LightmapBakeProgress progress = new LightmapBakeProgress();
		private readonly Stopwatch timer = new Stopwatch();
		private Process process;
		private Thread[] readers;
		private volatile bool cancelled;
		private int exitcode = -1;
		private bool finished;
		private bool readersabandoned;
		private readonly Stopwatch exitwatch = new Stopwatch(); // Since the process was seen to exit
		private const int READER_GRACE_MS = 2000;

		public bool Cancelled { get { return cancelled; } }
		public TimeSpan Elapsed { get { return timer.Elapsed; } }
		public bool GpuIgnoredSamples { get { lock(sync) return progress.GpuIgnoredSamples; } }
		public long TracedTexels { get { lock(sync) return progress.TracedTexels; } }
		public bool CpuTraced { get { lock(sync) return progress.CpuTraced; } }

		// Arguments in zdbsp style: GL nodes in XGLN form, as UDB's zdbsp profiles write them
		public static string BuildArguments(LightmapBakeSettings settings, int processorcount, string mapname, string inputfile, string outputfile, string emissivefile = null)
		{
			List<string> args = new List<string> { "-c", "-X", "-m", mapname };
			if(settings.CpuOnly) args.Add("-C");
			args.Add("-j");
			args.Add(settings.EffectiveThreads(processorcount).ToString(CultureInfo.InvariantCulture));
			LightmapBakeQuality quality = settings.EffectiveQuality();
			args.Add("-S");
			args.Add(quality.TextureSize.ToString(CultureInfo.InvariantCulture));
			args.AddRange(LightmapBakeOptions.Flags(quality, settings.Features));
			if(emissivefile != null)
			{
				args.Add("--emissive");
				args.Add(Quote(emissivefile));
			}
			args.Add("-o");
			args.Add(Quote(outputfile));
			args.Add(Quote(inputfile));
			return string.Join(" ", args);
		}

		private static string Quote(string path) { return "\"" + path + "\""; }

		public void Start(LightmapBakeSettings settings, string inputfile, string outputfile, string emissivefile = null)
		{
			ProcessStartInfo info = new ProcessStartInfo
			{
				FileName = settings.BakerPath,
				Arguments = BuildArguments(settings, Environment.ProcessorCount, MapManager.BUILD_MAP_HEADER, inputfile, outputfile, emissivefile),
				WorkingDirectory = Path.GetDirectoryName(inputfile),
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
			};

			General.WriteLogLine("Running lightmap baker: " + info.FileName + " " + info.Arguments);
			timer.Start();
			process = Process.Start(info);
			readers = new[] { Reader(process.StandardOutput, false), Reader(process.StandardError, true) };
			foreach(Thread t in readers) t.Start();
		}

		private Thread Reader(StreamReader stream, bool stderr)
		{
			Thread t = new Thread(() =>
			{
				char[] buffer = new char[4096];
				int count;
				try
				{
					while((count = stream.Read(buffer, 0, buffer.Length)) > 0)
						lock(sync) progress.Feed(new string(buffer, 0, count), stderr);
				}
				catch(IOException) { }
				catch(ObjectDisposedException) { }
			});
			t.IsBackground = true;
			t.Name = "Lightmap baker " + (stderr ? "stderr" : "stdout");
			return t;
		}

		// True once the process has exited and its output is drained
		public bool Poll(out int code)
		{
			lock(sync)
			{
				bool exited = (!finished && process != null && process.HasExited);
				if(exited && !exitwatch.IsRunning) exitwatch.Start();
				if(exited && (readersabandoned || Array.TrueForAll(readers, t => !t.IsAlive) || exitwatch.ElapsedMilliseconds > READER_GRACE_MS))
				{
					finished = true;
					exitcode = process.ExitCode;
					progress.End();
					timer.Stop();
				}
				code = exitcode;
				return finished;
			}
		}

		// linecount moves whenever Lines gains a line
		public void Snapshot(out string stage, out double fraction, out int linecount)
		{
			lock(sync)
			{
				stage = progress.Stage;
				fraction = progress.Fraction;
				linecount = progress.LineCount;
			}
		}

		public string[] Lines { get { lock(sync) return progress.Lines; } }
		public string[] LinesFrom(int index, out int end) { lock(sync) return progress.LinesFrom(index, out end); }
		public string LastLine { get { lock(sync) return progress.LastLine; } }
		public void Note(string line) { lock(sync) progress.Note(line); }

		// A bake that already exited keeps its result
		public void Cancel()
		{
			try
			{
				if(process == null || process.HasExited) return;
				cancelled = true;
				process.Kill();
			}
			catch(InvalidOperationException) { }
			catch(System.ComponentModel.Win32Exception) { }
		}

		// Blocks until the process is gone. A grandchild holding the pipes (a wrapper script that
		// doesn't exec) only gets a short grace period, so the UI never waits on it.
		public void WaitForExit()
		{
			if(process == null) return;
			process.WaitForExit();
			foreach(Thread t in readers) t.Join(READER_GRACE_MS);
			lock(sync) readersabandoned = true;
			int code;
			Poll(out code);
		}

		public void Dispose()
		{
			if(process == null) return;
			if(!process.HasExited) Cancel();
			WaitForExit();
			process.Dispose();
			process = null;
		}
	}
}
