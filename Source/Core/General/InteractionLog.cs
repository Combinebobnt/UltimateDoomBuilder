#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder
{
	// Opt-in log of user interactions with their timings (UDB_INTERACTION_LOG=1, the
	// "interactionlog" setting or Tools > Perf Trace), one tab-separated line per event. It never
	// records map content beyond counts, classes and numbers standing in for names and surfaces, and
	// a logging failure only disables the log.
	internal static class InteractionLog
	{
		#region ================== Constants

		internal const int FORMAT = 1;
		internal const string FILE_NAME = "UDBuilder.interaction.log";
		internal const string SETTING = "interactionlog";
		private const int ROTATE_CHECK_LINES = 2000;
		private const int HEARTBEAT_MS = 100;
		private const double STALL_MS = 250.0;
		private const double SUSPECT_STALL_MS = 30000.0;
		private const double MODE_STAMP_MAX_MS = 60000.0;
		private const long LOCK_OFFSET = 1L << 40; // far past any real size, so readers are never blocked
		private const int HANG_QUEUE_MAX = 16;
		private const int HANG_WAIT_MS = 500;

		#endregion

		#region ================== Variables

		internal static long MaxBytes = 20L * 1024 * 1024;

		private static readonly object writelock = new object();
		private static bool enabled;
		private static StreamWriter writer;
		private static string logpath;
		private static int linessincecheck;
		private static long mainentry = Stopwatch.GetTimestamp();
		private static InteractionActionTracker tracker;

		private static Timer heartbeat;
		private static double lasttick = -1;
		private static bool focusstate;
		private static int focuspending;
		private static double resourcesstart = -1;
		private static string resourceswhy;
		private static double modestamp = -1;
		private static Type modestamptype;
		private static int dialogcounter;
		private static int markcounter;
		private static bool withdrawing;
		private static int generation;
		private static int modegen;
		private static int visibledialogs;
		private static string glinfo;
		private static readonly InteractionTexBatch texbatch = new InteractionTexBatch();
		private static readonly object hanglock = new object();
		private static readonly List<HangLine> hangqueue = new List<HangLine>();
		private static int hangdropped;
		[ThreadStatic] private static bool hangdryrun;
		[ThreadStatic] private static int suppresstex; // per thread: a script's MakeSector mustn't hide the UI thread's edits

		// The map whose texture changes count; tests point it at their own MapSet
		internal static Func<MapSet> LiveMap = () => General.Map != null ? General.Map.Map : null;

		// The Visual mode camera, or null outside Visual mode; tests supply their own
		internal static Func<InteractionTexBatch.View?> LiveCamera = VisualCameraView;

		#endregion

		#region ================== Properties

		internal static bool Enabled { get { return enabled; } }
		internal static int Generation { get { return generation; } }
		internal static InteractionActionTracker Tracker { get { return tracker; } }
		internal static double Now { get { return (Stopwatch.GetTimestamp() - mainentry) * 1000.0 / Stopwatch.Frequency; } }

		#endregion

		#region ================== Lifecycle

		// Called first thing in Main, so startup and every t= are measured from process start
		internal static void MarkMainEntry()
		{
			mainentry = Stopwatch.GetTimestamp();
		}

		internal static bool IsRequested(bool setting)
		{
			try { return setting || Environment.GetEnvironmentVariable("UDB_INTERACTION_LOG") == "1"; }
			catch(Exception) { return false; }
		}

		internal static void Start(bool setting)
		{
			if(!IsRequested(setting)) return;
			StartAt(Path.Combine(General.SettingsPath, FILE_NAME), false);
		}

		// Separate from Start so tests can point the log at a scratch file; late is a start after startup
		internal static bool StartAt(string path, bool late)
		{
			try
			{
				if(!Open(path)) return false;
				Rectangle screen = Screen.PrimaryScreen != null ? Screen.PrimaryScreen.Bounds : Rectangle.Empty;
				List<string> f = new List<string> { "fmt", FORMAT.ToString(CultureInfo.InvariantCulture),
					"wall", DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture),
					"udb", General.VersionLabel + " " + General.CommitHash,
					"mono", MonoVersion(), "screen", screen.Width + "x" + screen.Height,
					"pid", Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture) };
				if(late) { f.Add("late"); f.Add("1"); }
				Write("session", f.ToArray());
				return enabled;
			}
			catch(Exception)
			{
				Disable();
				return false;
			}
		}

		// The Perf Trace menu toggle; persist keeps the choice for the next launch
		internal static void SetEnabled(bool on, bool persist)
		{
			if(on && !enabled)
			{
				if(StartAt(Path.Combine(General.SettingsPath, FILE_NAME), true))
				{
					StartHeartbeat();
					if(glinfo != null) Write("gl", GLFields(glinfo));
				}
			}
			else if(!on)
			{
				Stop();
			}
			if(!persist || enabled != on) return; // a failed start keeps the saved choice
			try
			{
				General.Settings.WriteSetting(SETTING, enabled);
				General.FlushSettings();
			}
			catch(Exception) { }
		}

		// The render device's info, kept so a late start can still write its gl line
		internal static void NoteGLInfo(string info)
		{
			glinfo = info;
			if(enabled) Write("gl", GLFields(info));
		}

		// Also the test entry point: everything a stop leaves behind is reset here
		internal static bool Open(string path)
		{
			lock(writelock)
			{
				try
				{
					CloseWriter();
					logpath = path;
					// Lock before rotating, so a second editor instance can't move the first one's file
					OpenWriter(path);
					if(writer.BaseStream.Length >= MaxBytes) RotateLocked();
					linessincecheck = 0;
					tracker = new InteractionActionTracker(() => Now, Write, () => modegen);
					resourcesstart = -1;
					withdrawing = false;
					visibledialogs = 0;
					texbatch.Reset();
					generation++;
					enabled = true;
					return true;
				}
				catch(Exception)
				{
					DisableLocked();
					return false;
				}
			}
		}

		internal static void Stop()
		{
			if(!enabled) return;
			StopHeartbeat();
			Write("end");
			lock(writelock) DisableLocked();
		}

		private static void Disable()
		{
			lock(writelock) DisableLocked();
		}

		private static void DisableLocked()
		{
			enabled = false;
			CloseWriter();
		}

		private static void CloseWriter()
		{
			try { if(writer != null) writer.Dispose(); }
			catch(Exception) { }
			writer = null;
		}

		// One writer per file: a second instance's lines would interleave and reuse seq numbers
		private static void OpenWriter(string path)
		{
			FileStream fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
			try { fs.Lock(LOCK_OFFSET, 1); }
			catch(IOException)
			{
				fs.Dispose();
				try { General.WriteLogLine("Interaction log is in use by another instance; not logging this one."); }
				catch(Exception) { }
				throw;
			}
			writer = new StreamWriter(fs, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
		}

		private static void RotateLocked()
		{
			CloseWriter();
			string previous = logpath + ".1";
			if(File.Exists(previous)) File.Delete(previous);
			File.Move(logpath, previous);
			OpenWriter(logpath);
		}

		private static string MonoVersion()
		{
			try
			{
				Type mono = Type.GetType("Mono.Runtime");
				if(mono == null) return Environment.Version.ToString();
				object name = mono.GetMethod("GetDisplayName", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).Invoke(null, null);
				return name != null ? name.ToString() : "?";
			}
			catch(Exception) { return "?"; }
		}

		#endregion

		#region ================== Writing

		internal static void Write(string ev, params string[] fields)
		{
			WriteAt(Now, ev, fields);
		}

		internal static void WriteAt(double t, string ev, params string[] fields)
		{
			if(!enabled) return;
			lock(writelock)
			{
				if(writer == null) return;
				try
				{
					if(!texbatch.IsEmpty && FlushesTex(ev))
					{
						double at = texbatch.FirstAt;
						string[] tex = texbatch.Take(ev == "withdraw");
						if(tex != null) WriteLineLocked(FormatLine(at, "tex", tex));
					}
					if(ev == "mapnew" || ev == "mapload" || ev == "mapswitch") texbatch.DropHeld();
					WriteLineLocked(FormatLine(t, ev, fields));
				}
				catch(Exception) { DisableLocked(); }
			}
		}

		private static void WriteLineLocked(string line)
		{
			writer.WriteLine(line);
			if(++linessincecheck >= ROTATE_CHECK_LINES)
			{
				linessincecheck = 0;
				if(writer.BaseStream.Length >= MaxBytes) RotateLocked();
			}
		}

		// The edit boundaries a pending tex batch is written before; nested dialogs and actions keep it open
		private static bool FlushesTex(string ev)
		{
			switch(ev)
			{
				case "undo-create": case "undo": case "redo": case "withdraw": case "mode":
				case "mapnew": case "mapload": case "mapswitch": case "mapsave": case "end":
					return true;
				case "dialog-close":
					return visibledialogs == 0;
				case "action-end":
					return visibledialogs == 0 && (tracker == null || tracker.Depth == 0);
				default:
					return false;
			}
		}

		// fields alternate key and value
		internal static string FormatLine(double t, string ev, string[] fields)
		{
			StringBuilder sb = new StringBuilder(64);
			sb.Append("t=").Append(t.ToString("0.0", CultureInfo.InvariantCulture));
			sb.Append("\tev=").Append(Sanitize(ev));
			if(fields != null)
			{
				for(int i = 0; i + 1 < fields.Length; i += 2)
					sb.Append('\t').Append(Sanitize(fields[i])).Append('=').Append(Sanitize(fields[i + 1]));
			}
			return sb.ToString();
		}

		internal static string Sanitize(string value)
		{
			if(string.IsNullOrEmpty(value)) return "";
			return value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
		}

		// Built on first use, so a run with the log off never compiles them
		private static class Patterns
		{
			internal static readonly Regex DigitRuns = new Regex("[0-9]+");
			internal static readonly Regex FirstWord = new Regex("^(N|[A-Za-z][a-z]*(-[a-z]+)*)$");
			internal static readonly Regex LaterWord = new Regex("^(N|[a-z]+(-[a-z]+)*)$");
		}

		// Undo descriptions embed texture and other names: keep only the leading plain words
		internal static string ReduceDescription(string desc)
		{
			if(string.IsNullOrEmpty(desc)) return "";
			string[] words = Patterns.DigitRuns.Replace(desc, "N").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
			List<string> kept = new List<string>(4);
			foreach(string w in words)
			{
				if(kept.Count == 4 || !(kept.Count == 0 ? Patterns.FirstWord : Patterns.LaterWord).IsMatch(w)) break;
				kept.Add(w);
			}
			return string.Join(" ", kept.ToArray());
		}

		internal static string Ms(double ms)
		{
			return InteractionActionTracker.Ms(ms);
		}

		// The native device's tab-separated vendor, renderer, version and swap interval, as "gl" fields
		internal static string[] GLFields(string info)
		{
			string[] parts = (info ?? "").Split('\t');
			string[] keys = { "vendor", "renderer", "version", "swap_interval" };
			string[] f = new string[keys.Length * 2];
			for(int i = 0; i < keys.Length; i++)
			{
				f[i * 2] = keys[i];
				f[i * 2 + 1] = i < parts.Length && parts[i].Length > 0 ? parts[i] : "?";
			}
			return f;
		}

		private static string Num(int n)
		{
			return n.ToString(CultureInfo.InvariantCulture);
		}

		#endregion

		#region ================== Actions

		internal static void KeyTrigger(object action, int key)
		{
			if(!enabled) return;
			int code = key & (int)Keys.KeyCode;
			string kind;
			if(code == (int)Keys.LButton || code == (int)Keys.RButton || code == (int)Keys.MButton
			   || code == (int)Keys.XButton1 || code == (int)Keys.XButton2) kind = "mouse";
			else if(code >= (int)Actions.SpecialKeys.MScrollUp && code <= (int)Actions.SpecialKeys.MScrollRight) kind = "wheel";
			else kind = "key";
			string desc;
			try { desc = Actions.Action.GetShortcutKeyDesc(key); }
			catch(Exception) { desc = ""; }
			tracker.SetTrigger(action, kind, desc);
		}

		// menu, toolbar, status or context, from where a clicked ToolStripItem lives
		internal static string TriggerFor(object sender)
		{
			ToolStripItem item = sender as ToolStripItem;
			if(item == null) return sender is Control ? "control" : "code";
			ToolStripItem root = item;
			while(root.OwnerItem != null) root = root.OwnerItem;
			ToolStrip owner = root.Owner;
			if(owner is MenuStrip) return "menu";
			if(owner is ContextMenuStrip) return "context";
			if(owner is StatusStrip) return "status";
			if(owner is ToolStrip) return "toolbar";
			return "code";
		}

		internal static string BeginAmbient(string kind)
		{
			return enabled ? tracker.SetAmbient(kind) : null;
		}

		internal static void EndAmbient(string previous)
		{
			if(enabled) tracker.RestoreAmbient(previous);
		}

		// Why the action Ends that follow run: up (key is the released key), mods, all (by is the caller) or invoke
		internal static object BeginEndCause(string why, int key, string by)
		{
			if(!enabled) return null;
			string upkey = null;
			if(key != 0)
			{
				try { upkey = Actions.Action.GetShortcutKeyDesc(key); }
				catch(Exception) { upkey = ""; }
			}
			return tracker.PushEndCause(why, upkey, by);
		}

		internal static void EndEndCause(object previous)
		{
			if(enabled) tracker.PopEndCause(previous);
		}

		#endregion

		#region ================== Modes, undo, maps

		internal static void ModeConstructing(Type type)
		{
			modestamp = Now;
			modestamptype = type;
		}

		// A stamp counts only for the type it was taken for, so a failed construction can't leak into another switch
		internal static double TakeModeStart(object nextmode)
		{
			double now = Now;
			bool match = modestamp >= 0 && nextmode != null && nextmode.GetType() == modestamptype && now - modestamp < MODE_STAMP_MAX_MS;
			double start = match ? modestamp : now;
			modestamp = -1;
			modestamptype = null;
			return start;
		}

		internal static void ModeChanged(object from, object to, double start, bool ok)
		{
			if(!enabled) return;
			if(ok) modegen++;
			Write("mode", "from", from != null ? from.GetType().Name : "none", "to", to != null ? to.GetType().Name : "none",
				"ms", Ms(Now - start), "ok", ok ? "1" : "0");
		}

		internal static void UndoCreated(string description, bool grouped)
		{
			if(!enabled) return;
			Actions.Action current = General.Actions != null ? General.Actions.Current : null;
			List<string> f = new List<string> { "desc", ReduceDescription(description), "action", current != null ? current.Name : "-",
				"group", grouped ? "1" : "0" };
			string sel = ClassicSelection();
			if(sel != null) { f.Add("sel"); f.Add(sel); }
			Write("undo-create", f.ToArray());
		}

		// Visual mode keeps the stale classic selection in these counts, so only classic modes report it
		private static string ClassicSelection()
		{
			try
			{
				if(General.Editing == null || !(General.Editing.Mode is ClassicMode) || General.Map == null || General.Map.Map == null) return null;
				MapSet m = General.Map.Map;
				return SelectionField(m.SelectedVerticessCount, m.SelectedLinedefsCount, m.SelectedSectorsCount, m.SelectedThingsCount);
			}
			catch(Exception) { return null; }
		}

		internal static string SelectionField(int v, int l, int s, int t)
		{
			if(v == 0 && l == 0 && s == 0 && t == 0) return null;
			return "v" + Num(v) + ",l" + Num(l) + ",s" + Num(s) + ",t" + Num(t);
		}

		internal static void BeginWithdraw() { withdrawing = true; }
		internal static void EndWithdraw() { withdrawing = false; }

		internal static void UndoPerformed(bool redo, int levels, int done, bool quiet, double start)
		{
			if(!enabled) return;
			string ev = redo ? "redo" : (withdrawing ? "withdraw" : "undo");
			List<string> f = new List<string> { "levels", Num(levels), "done", Num(done), "ms", Ms(Now - start) };
			if(quiet && !withdrawing) { f.Add("quiet"); f.Add("1"); }
			Write(ev, f.ToArray());
		}

		internal static void MapEvent(string ev, MapManager manager, double start, bool ok, string purpose)
		{
			if(!enabled) return;
			try
			{
				List<string> f = new List<string> { "ms", Ms(Now - start), "ok", ok ? "1" : "0" };
				if(purpose != null) { f.Add("purpose"); f.Add(purpose); }
				if(manager != null && manager.Config != null) { f.Add("format"); f.Add(manager.Config.FormatInterface); }
				if(manager != null && manager.Map != null)
				{
					f.AddRange(new[] { "v", Num(manager.Map.Vertices.Count), "l", Num(manager.Map.Linedefs.Count),
						"s", Num(manager.Map.Sectors.Count), "t", Num(manager.Map.Things.Count) });
				}
				Write(ev, f.ToArray());
			}
			catch(Exception) { }
		}

		// The end is the heartbeat's first tick with background loading finished
		internal static void ResourcesStarting(string why)
		{
			resourcesstart = Now;
			resourceswhy = why;
		}

		internal static void ResourcesCancelled()
		{
			resourcesstart = -1;
		}

		// why is null for operations that load no resources
		internal static bool TimeMap(string ev, string why, MapManager manager, string purpose, Func<bool> op)
		{
			double start = Now;
			if(why != null) ResourcesStarting(why);
			bool ok = false;
			try { ok = op(); }
			finally
			{
				if(!ok && why != null) ResourcesCancelled();
				MapEvent(ev, manager, start, ok, purpose);
			}
			return ok;
		}

		#endregion

		#region ================== Textures

		// Called by the map's texture setters before the change; only accumulates (any thread)
		internal static void TextureChanged(MapElement owner, MapSet map, int part, string oldname, string newname)
		{
			if(!enabled) return;
			try
			{
				if(map == null || map != LiveMap()) return;
				string action = CurrentActionName();
				lock(writelock)
				{
					if(!enabled || suppresstex > 0) return;
					texbatch.Add(owner, part, oldname, newname, Now, action, CameraView);
				}
			}
			catch(Exception) { }
		}

		// Texture changes the editor makes on its own (conversion, bake, drawing defaults) are not edits
		internal static void BeginSuppressTex()
		{
			suppresstex++;
		}

		internal static void EndSuppressTex()
		{
			if(suppresstex > 0) suppresstex--;
		}

		internal static void TextureCopied(MapElement owner, int part)
		{
			TextureCopied(owner, part, null, false);
		}

		// brush is the name the copy put on the clipboard; extra marks a 3D floor's side or flat
		internal static void TextureCopied(MapElement owner, int part, string brush, bool extra)
		{
			if(!enabled || owner == null) return;
			InteractionTexBatch.View? cam = CameraView();
			List<string> f = new List<string> { "kind", owner is Sector ? "flat" : "wall", "part", InteractionTexBatch.PartNames[part] };
			lock(writelock)
			{
				try { f.AddRange(texbatch.NoteCopy(owner, part, brush, cam)); }
				catch(Exception) { }
			}
			if(extra) { f.Add("ext"); f.Add("1"); }
			Write("texcopy", f.ToArray());
		}

		// The Visual mode selection count as a paste starts, for the tex batch that paste writes
		internal static void TexturePasting(int selected)
		{
			if(!enabled) return;
			string action = CurrentActionName();
			lock(writelock) texbatch.NotePaste(selected, action);
		}

		private static InteractionTexBatch.View? CameraView()
		{
			try { return LiveCamera(); }
			catch(Exception) { return null; }
		}

		private static InteractionTexBatch.View? VisualCameraView()
		{
			if(General.Editing == null || !(General.Editing.Mode is VisualModes.VisualMode) || General.Map == null) return null;
			VisualModes.VisualCamera c = General.Map.VisualCamera;
			if(c == null) return null;
			Geometry.Vector3D dir = Geometry.Vector3D.FromAngleXYZ(c.AngleXY, c.AngleZ);
			return new InteractionTexBatch.View { X = c.Position.x, Y = c.Position.y, Z = c.Position.z, DX = dir.x, DY = dir.y, DZ = dir.z };
		}

		private static string CurrentActionName()
		{
			try
			{
				Actions.Action current = General.Actions != null ? General.Actions.Current : null;
				return current != null ? current.Name : "-";
			}
			catch(Exception) { return "-"; }
		}

		#endregion

		#region ================== Heartbeat

		internal static void StartHeartbeat()
		{
			if(!enabled || heartbeat != null) return;
			try
			{
				focusstate = Form.ActiveForm != null;
				Write("focus", "state", focusstate ? "on" : "off");
				lasttick = Now;
				heartbeat = new GuardedTimer { Interval = HEARTBEAT_MS };
				heartbeat.Tick += OnHeartbeat;
				heartbeat.Start();
				HangWatchdog.Arm();
			}
			catch(Exception) { }
		}

		private static void StopHeartbeat()
		{
			try
			{
				if(heartbeat != null)
				{
					heartbeat.Stop();
					heartbeat.Dispose();
				}
			}
			catch(Exception) { }
			heartbeat = null;
			HangWatchdog.Disarm();
		}

		private static void OnHeartbeat(object sender, EventArgs e)
		{
			int hangs = HangWatchdog.Ping();
			if(!enabled) { StopHeartbeat(); return; }
			try
			{
				double now = Now;
				double gap = now - lasttick;
				if(gap > STALL_MS)
				{
					List<string> f = new List<string> { "gap_ms", Ms(gap) };
					if(gap > SUSPECT_STALL_MS) { f.Add("suspect"); f.Add("1"); }
					if(hangs > 0) { f.Add("hangs"); f.Add(Num(hangs)); }
					WriteAt(lasttick, "stall", f.ToArray());
				}
				lasttick = now;

				// A UDB dialog taking activation from the main window can leave one tick with no active form
				bool active = Form.ActiveForm != null;
				if(active == focusstate) focuspending = 0;
				else if(++focuspending >= 2)
				{
					focusstate = active;
					focuspending = 0;
					WriteAt(now - HEARTBEAT_MS, "focus", "state", active ? "on" : "off");
				}

				if(resourcesstart >= 0 && General.Map != null && General.Map.Data != null && !General.Map.Data.IsLoading)
				{
					Write("resources", "ms", Ms(now - resourcesstart), "why", resourceswhy);
					resourcesstart = -1;
				}
			}
			catch(Exception) { }
		}

		#endregion

		#region ================== Dialogs

		internal sealed class DialogState
		{
			internal int Id;
			internal string Form;
			internal double Created;
			internal double ShownAt = -1;
			internal bool Visible;
			internal bool EverShown;
			internal int Generation;
			internal bool Late; // made after its form was built, so no open_ms
			internal DialogSnapshot Snapshot;
			internal double SnapMs;
		}

		internal static DialogState DialogCreated(Form form)
		{
			if(!enabled) return null;
			return NewDialogState(form, false);
		}

		private static DialogState NewDialogState(Form form, bool late)
		{
			return new DialogState { Id = ++dialogcounter, Form = form.GetType().Name, Created = Now, Generation = generation, Late = late, EverShown = late };
		}

		// Returns the state the form keeps: a new one when it had none or one from an earlier log session
		internal static DialogState DialogShown(DialogState s, Form form, bool reshow)
		{
			if(!enabled || form is MainForm) return s;
			if(s == null || s.Generation != generation) s = NewDialogState(form, true);
			if(s.Visible) return s;
			if(reshow && !s.EverShown) return s;
			double now = Now;
			s.Visible = true;
			s.ShownAt = now;
			List<string> f = new List<string> { "form", s.Form, "id", Num(s.Id), "modal", form.Modal ? "1" : "0" };
			if(s.Late) { f.Add("late"); f.Add("1"); s.Late = false; }
			else if(reshow) { f.Add("reshow"); f.Add("1"); }
			else { f.Add("open_ms"); f.Add(Ms(now - s.Created)); }
			s.EverShown = true;
			s.Snapshot = null;
			double snapstart = Now;
			try { s.Snapshot = DialogSnapshot.Take(form); }
			catch(Exception) { }
			s.SnapMs = Now - snapstart;
			lock(writelock) visibledialogs++;
			Write("dialog-open", f.ToArray());
			return s;
		}

		internal static void DialogHidden(DialogState s, Form form)
		{
			if(!enabled || s == null || !s.Visible || s.Generation != generation) return;
			s.Visible = false;
			string extra = null;
			try { if(form is DelayedForm) extra = ((DelayedForm)form).InteractionLogExtra; }
			catch(Exception) { }
			List<string> f = new List<string> { "form", s.Form, "id", Num(s.Id), "dwell_ms", Ms(Now - s.ShownAt),
				"result", form.DialogResult.ToString() };
			if(!string.IsNullOrEmpty(extra)) { f.Add("extra"); f.Add(extra); }
			if(s.Snapshot != null)
			{
				try
				{
					double start = Now;
					List<string> changed = s.Snapshot.Changed();
					f.Add("nchanged"); f.Add(Num(changed.Count));
					if(changed.Count > 0) { f.Add("changed"); f.Add(DialogSnapshot.Join(changed)); }
					if(s.Snapshot.Clicked.Count > 0) { f.Add("clicked"); f.Add(DialogSnapshot.Join(s.Snapshot.Clicked)); }
					if(s.Snapshot.Truncated) { f.Add("snap_capped"); f.Add("1"); }
					f.Add("snap_ms"); f.Add(Ms(s.SnapMs + Now - start));
				}
				catch(Exception) { }
				s.Snapshot = null;
			}
			lock(writelock) if(visibledialogs > 0) visibledialogs--;
			Write("dialog-close", f.ToArray());
		}

		#endregion

		#region ================== Hang watchdog

		private sealed class HangLine
		{
			internal double T;
			internal string Ev;
			internal int Generation;
			internal int Epoch;
			internal string[] Fields;
		}

		// The warm-up formats and checks its lines like real ones, writing nothing
		internal static void BeginHangDryRun() { hangdryrun = true; }
		internal static void EndHangDryRun() { hangdryrun = false; }

		internal static void HangReady(double t, int generation, int epoch, string stack, double ms)
		{
			TryWriteAt(t, "hang-ready", HANG_WAIT_MS, generation, epoch, "stack", stack, "ms", Ms(ms));
		}

		internal static void Hang(double t, int generation, int epoch, string[] fields)
		{
			TryWriteAt(t, "hang", HANG_WAIT_MS, generation, epoch, fields);
		}

		internal static void HangThread(double t, int generation, int epoch, string name, int frames, string stack)
		{
			TryWriteAt(t, "hang-thread", HANG_WAIT_MS, generation, epoch, "n", "2", "name", name, "frames", Num(frames), "stack", stack);
		}

		internal static void HangTasks(double t, int generation, int epoch, string tasks)
		{
			TryWriteAt(t, "hang-tasks", HANG_WAIT_MS, generation, epoch, "n", "1", "tasks", tasks);
		}

		// The watchdog thread's way in: the hung UI thread may hold writelock, so this waits at most waitms and keeps
		// the line queued. A line from an earlier log session or watchdog arm is dropped
		internal static bool TryWriteAt(double t, string ev, int waitms, int generation, int epoch, params string[] fields)
		{
			HangLine line = new HangLine { T = t, Ev = ev, Generation = generation, Epoch = epoch, Fields = fields };
			if(hangdryrun) return FlushHang(waitms, line);
			bool backlog;
			lock(hanglock)
			{
				backlog = hangqueue.Count > 0; // an earlier line already waited for the lock: don't wait again per line
				if(hangqueue.Count >= HANG_QUEUE_MAX) hangdropped++;
				else hangqueue.Add(line);
			}
			return FlushHang(backlog ? 0 : waitms, null);
		}

		// False while writelock stayed busy and lines remain queued
		internal static bool FlushHang(int waitms)
		{
			return FlushHang(waitms, null);
		}

		private static bool FlushHang(int waitms, HangLine dry)
		{
			if(dry == null) lock(hanglock) if(hangqueue.Count == 0) return true;
			if(!System.Threading.Monitor.TryEnter(writelock, waitms)) return false;
			try
			{
				while(true)
				{
					HangLine l = dry;
					int dropped = 0;
					if(l == null)
					{
						lock(hanglock)
						{
							if(hangqueue.Count == 0) return true;
							l = hangqueue[0];
							hangqueue.RemoveAt(0);
							dropped = hangdropped;
						}
					}
					bool live = enabled && writer != null && l.Generation == generation && HangWatchdog.IsCurrent(l.Epoch);
					string[] f = l.Fields ?? new string[0];
					if(dropped > 0)
					{
						Array.Resize(ref f, f.Length + 2);
						f[f.Length - 2] = "dropped";
						f[f.Length - 1] = Num(dropped);
					}
					string text = FormatLine(l.T, l.Ev, f); // also in a dry run, which writes nothing
					if(dry != null) return true;
					if(live) WriteLineLocked(text);
					// A dropped stale line takes its count along, so it never lands in the next session
					if(dropped > 0) lock(hanglock) hangdropped -= dropped;
				}
			}
			catch(Exception)
			{
				DisableLocked();
				return true;
			}
			finally { System.Threading.Monitor.Exit(writelock); }
		}

		#endregion

		#region ================== Pointer release

		// A stall in exclusive mouse mode that the watchdog acted on, whatever came of it
		internal static void PointerRelease(PointerStallResume resume, bool unlocked, bool grabreleased)
		{
			if(!enabled) return;
			Write("pointer-release", "gap_ms", resume.GapMs.ToString(CultureInfo.InvariantCulture), "grab", resume.GrabField(grabreleased),
				"cursor", resume.CursorField, "unlocked", unlocked ? "1" : "0");
		}

		#endregion

		#region ================== Marks

		internal static void Mark()
		{
			if(!enabled) return;
			int id = ++markcounter;
			Write("mark", "id", Num(id));
			string note = "";
			try { note = AskNote(); }
			catch(Exception) { }
			Write("mark-note", "id", Num(id), "note", note);
		}

		private static string AskNote()
		{
			using(Form form = new Form())
			{
				form.Text = "Interaction log mark";
				form.FormBorderStyle = FormBorderStyle.FixedDialog;
				form.StartPosition = FormStartPosition.CenterParent;
				form.ShowInTaskbar = false;
				form.MinimizeBox = false;
				form.MaximizeBox = false;
				form.ClientSize = new Size(420, 64);

				Label label = new Label { Text = "What felt slow or tedious? (Enter saves, Esc skips)", AutoSize = true, Location = new Point(8, 8) };
				TextBox box = new CodeImp.DoomBuilder.Controls.MenuSafeTextBox { Location = new Point(8, 30), Width = 404 };
				Button ok = new Button { DialogResult = DialogResult.OK, Location = new Point(-100, -100) };
				Button cancel = new Button { DialogResult = DialogResult.Cancel, Location = new Point(-100, -100) };
				form.Controls.AddRange(new Control[] { label, box, ok, cancel });
				form.AcceptButton = ok;
				form.CancelButton = cancel;

				IWin32Window owner = General.MainWindow;
				DialogResult result = owner != null ? form.ShowDialog(owner) : form.ShowDialog();
				return result == DialogResult.OK ? box.Text : "";
			}
		}

		#endregion
	}
}
