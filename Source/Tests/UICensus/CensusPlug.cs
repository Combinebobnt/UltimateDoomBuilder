// UI census plugin: inert unless UDB_UI_CENSUS names an output directory.
// It opens a fixed list of editor states (UDB_UI_CENSUS_STATES, comma separated) once a map is open,
// screenshots each, writes one line per state to states.txt there, logs "census: done" and exits.
// run_census.py beside it starts the editor, collects the output and checks the start-up log.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Plugins;
using Timer = System.Windows.Forms.Timer;

namespace UICensus
{
	public class CensusPlug : Plug
	{
		private const BindingFlags ANY = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
		private const string DEFAULT_STATES = "main,docker,linedef,preferences,preferences-radial,find-replace,browse-textures,browse-flats,map-analysis,game-configs,textbox-menu";
		private const double STATE_TIMEOUT = 25;
		private const double RUN_TIMEOUT = 150;

		private sealed class Step
		{
			public Func<bool> Until;
			public DateTime Deadline;
			public bool TimedOut;
		}

		private string outdir;
		private readonly List<string> states = new List<string>();
		private readonly bool windows = Type.GetType("Mono.Runtime") == null;
		private Timer timer;
		private DateTime started;
		private DateTime mapopenat;
		private bool mapopen;
		private bool finished;
		private bool busy;
		private int stateindex = -1;
		private string statename;
		private IEnumerator<Step> current;
		private Step waiting;
		private Func<Form, bool> expected = f => false;
		private readonly HashSet<Form> ambient = new HashSet<Form>();
		private readonly HashSet<Form> known = new HashSet<Form>();
		private readonly HashSet<Form> handled = new HashSet<Form>();
		private readonly Dictionary<IntPtr, int> nativetries = new Dictionary<IntPtr, int>();
		private DateTime lastnewform = DateTime.MinValue;
		private int shotindex;
		private int unexpected;
		private bool interactive;

		public override string Name { get { return "UICensus"; } }

		private static void Log(string s) { General.WriteLogLine("census: " + s); }

		public override void OnInitialize()
		{
			base.OnInitialize();
			outdir = Environment.GetEnvironmentVariable("UDB_UI_CENSUS");
			if(string.IsNullOrEmpty(outdir)) return;
			Directory.CreateDirectory(outdir);
			string list = Environment.GetEnvironmentVariable("UDB_UI_CENSUS_STATES");
			foreach(string s in (string.IsNullOrEmpty(list) ? DEFAULT_STATES : list).Split(','))
				if(s.Trim().Length > 0) states.Add(s.Trim());
			Log("armed, states " + string.Join(",", states.ToArray()) + ", runtime " + (windows ? ".NET Framework " : "Mono ") + Environment.Version);
			started = DateTime.Now;
			timer = new Timer { Interval = 100 };
			timer.Tick += OnTick;
			timer.Start();
		}

		public override void OnMapOpenEnd()
		{
			base.OnMapOpenEnd();
			if(timer == null || mapopen) return;
			mapopen = true;
			mapopenat = DateTime.Now;
			foreach(Form f in Forms()) { ambient.Add(f); known.Add(f); }
			Log("map open");
		}

		#region ================== Driver

		private void OnTick(object sender, EventArgs e)
		{
			// SendKeys and modal loops pump messages, which would re-enter a running state's iterator
			if(finished || busy) return;
			busy = true;
			try { Tick(); }
			catch(Exception ex)
			{
				// A census fault is a state failure, never a crash of the editor under test
				Log("tick error in " + (statename ?? "none") + ": " + ex);
				if(statename != null) Record(statename, "failed", "error " + ex.GetType().Name + ": " + OneLine(ex.Message));
				current = null;
				waiting = null;
			}
			finally { busy = false; }
		}

		private void Tick()
		{
			if((DateTime.Now - started).TotalSeconds > RUN_TIMEOUT)
			{
				if(statename != null) Record(statename, "failed", "run timeout");
				Finish("timeout");
				return;
			}
			TrackForms();
			HandleUnexpected();
			if(!mapopen || (DateTime.Now - mapopenat).TotalSeconds < 2) return;

			if(waiting != null)
			{
				if(!waiting.Until() && DateTime.Now < waiting.Deadline) return;
				waiting.TimedOut = !waiting.Until();
				waiting = null;
			}

			if(current == null)
			{
				stateindex++;
				if(stateindex >= states.Count) { Finish("done"); return; }
				statename = states[stateindex];
				expected = f => false;
				Log("state " + statename);
				current = Run(statename).GetEnumerator();
			}

			if(current.MoveNext()) waiting = current.Current;
			else current = null;
		}

		private Step Sleep(double seconds) { return new Step { Until = () => false, Deadline = DateTime.Now.AddSeconds(seconds) }; }

		private Step WaitFor(Func<bool> until, double seconds) { return new Step { Until = until, Deadline = DateTime.Now.AddSeconds(seconds) }; }

		// A new form counts as settled once it is visible and no other form appeared for a second
		private Step Settle(Func<Form> target)
		{
			return WaitFor(() =>
			{
				Form f = target();
				return f != null && f.Visible && (DateTime.Now - lastnewform).TotalSeconds >= 1;
			}, STATE_TIMEOUT);
		}

		private void TrackForms()
		{
			foreach(Form f in Forms())
				if(known.Add(f)) { lastnewform = DateTime.Now; Log("form opened: " + f.GetType().Name + " '" + f.Text + "'"); }
		}

		private Form FindNew(Func<Form, bool> match)
		{
			foreach(Form f in Forms())
				if(f != General.Interface && !ambient.Contains(f) && !handled.Contains(f) && !f.IsDisposed && f.Visible && match(f)) return f;
			return null;
		}

		// Any form the current state didn't ask for (a message box, a first-run prompt) is captured and closed
		private void HandleUnexpected()
		{
			if(windows) HandleNativeDialogs();
			if(!mapopen) return;
			foreach(Form f in Forms())
			{
				if(f == General.Interface || ambient.Contains(f) || handled.Contains(f) || f.IsDisposed || !f.Visible || expected(f)) continue;
				if((DateTime.Now - lastnewform).TotalSeconds < 0.5) return;
				handled.Add(f);
				unexpected++;
				string name = "unexpected-" + unexpected;
				Capture(f.Handle, f.Bounds, name, true);
				Record(name, "ok", "closed " + f.GetType().Name + " '" + OneLine(f.Text) + "'" + MessageText(f) + " during " + (statename ?? "start-up"));
				CloseForm(f);
			}
		}

		private void HandleNativeDialogs()
		{
			List<IntPtr> found = new List<IntPtr>();
			EnumThreadWindows(GetCurrentThreadId(), (h, l) =>
			{
				StringBuilder cls = new StringBuilder(64);
				GetClassName(h, cls, cls.Capacity);
				if(cls.ToString() == "#32770" && IsWindowVisible(h)) found.Add(h);
				return true;
			}, IntPtr.Zero);
			foreach(IntPtr h in found)
			{
				int tries;
				if(!nativetries.TryGetValue(h, out tries))
				{
					unexpected++;
					string name = "unexpected-" + unexpected;
					StringBuilder title = new StringBuilder(256);
					GetWindowText(h, title, title.Capacity);
					Capture(h, WindowRect(h), name, true);
					Record(name, "ok", "closed native dialog '" + OneLine(title.ToString()) + "' during " + (statename ?? "start-up"));
				}
				nativetries[h] = tries + 1;
				// Yes/No boxes ignore WM_CLOSE: Cancel first, then No, then Close, one per tick
				if(tries % 3 == 0) PostMessage(h, WM_COMMAND, (IntPtr)IDCANCEL, IntPtr.Zero);
				else if(tries % 3 == 1) PostMessage(h, WM_COMMAND, (IntPtr)IDNO, IntPtr.Zero);
				else PostMessage(h, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
			}
		}

		private void Finish(string how)
		{
			finished = true;
			timer.Stop();
			Log(how == "done" ? "done" : "stopped: " + how);
			System.Diagnostics.Process.GetCurrentProcess().Kill();
		}

		#endregion

		#region ================== States

		private IEnumerable<Step> Run(string name)
		{
			switch(name)
			{
				case "main": return MainState();
				case "docker": return DockerState();
				case "linedef": return DialogState("linedef", f => f.GetType().Name.Contains("LinedefEdit"), () => General.Interface.ShowEditLinedefs(new List<Linedef> { FirstLinedef() }), null);
				case "preferences": return DialogState("preferences", f => f.GetType().Name == "PreferencesForm", () => General.Actions.InvokeAction("builder_preferences"), f => SelectTab(f, "tabs", "tabinterface"));
				case "preferences-radial": return DialogState("preferences-radial", f => f.GetType().Name == "PreferencesForm", () => General.Actions.InvokeAction("builder_preferences"), f => SelectTab(f, "tabs", "tabradialmenu"));
				case "game-configs": return DialogState("game-configs", f => f.GetType().Name == "ConfigForm", () => General.Actions.InvokeAction("builder_configuration"), f => SelectTab(f, "tabs", "tabnodebuilder"));
				case "find-replace": return FindReplaceState();
				case "browse-textures": return BrowserState("browse-textures", false);
				case "browse-flats": return BrowserState("browse-flats", true);
				case "map-analysis": return ModeFormState("map-analysis", "ErrorCheckMode", "ErrorCheckForm");
				case "textbox-menu": return TextboxMenuState();
				default: return Fail(name, "unknown state");
			}
		}

		private IEnumerable<Step> Fail(string name, string why)
		{
			Record(name, "failed", why);
			yield break;
		}

		private IEnumerable<Step> MainState()
		{
			Form main = (Form)General.Interface;
			yield return Front(main);
			Bitmap[] shots = Capture(main.Handle, main.Bounds, "main", true);
			if(windows) interactive = Interactive(shots, main);
			Log("desktop: " + (interactive ? "interactive" : "none") + (windows ? "" : " (Mono: no PrintWindow)"));
			Record("main", Ok(shots), "mode " + (General.Editing.Mode != null ? General.Editing.Mode.GetType().Name : "none"));
			Dispose(shots);
		}

		private IEnumerable<Step> DockerState()
		{
			Form main = (Form)General.Interface;
			object panel = Field(main, "dockerspanel");
			TabControl tabs = panel != null ? Field(panel, "tabs") as TabControl : null;
			if(tabs == null || tabs.TabCount == 0) { Record("docker", "failed", "no docker tabs"); yield break; }
			bool collapsed = (bool)panel.GetType().GetProperty("IsCollpased", ANY).GetValue(panel, null);
			panel.GetType().GetMethod("Expand", ANY).Invoke(panel, null);
			tabs.SelectedIndex = 0;
			yield return Sleep(1);
			yield return Front(main);
			Bitmap[] shots = Capture(main.Handle, main.Bounds, "docker", true);
			Record("docker", Ok(shots), "tab '" + tabs.SelectedTab.Text + "' of " + tabs.TabCount + (collapsed ? ", expanded from collapsed" : ""));
			Dispose(shots);
			if(collapsed) panel.GetType().GetMethod("Collapse", ANY).Invoke(panel, null);
		}

		// A modal dialog opened from a posted call, so this tick returns and later ticks drive it
		private IEnumerable<Step> DialogState(string name, Func<Form, bool> match, Action open, Action<Form> prepare)
		{
			expected = match;
			Post(open);
			Form f = null;
			yield return Settle(() => f = FindNew(match));
			if(f == null) { Record(name, "failed", "no dialog within " + STATE_TIMEOUT + " s"); yield break; }
			string detail = prepare != null ? Safe(() => prepare(f)) : "";
			yield return Sleep(1);
			yield return Front(f);
			Bitmap[] shots = Capture(f.Handle, f.Bounds, name, true);
			Record(name, Ok(shots), f.GetType().Name + " " + f.Size.Width + "x" + f.Size.Height + detail);
			Dispose(shots);
			foreach(Step s in Close(f)) yield return s;
		}

		private IEnumerable<Step> FindReplaceState()
		{
			Func<Form, bool> match = w => w.GetType().Name == "FindReplaceForm";
			expected = match;
			Post(() => General.Editing.ChangeMode("FindReplaceMode"));
			Form f = null;
			yield return Settle(() => f = FindNew(match));
			if(f == null) { Record("find-replace", "failed", "no Find and Replace window within " + STATE_TIMEOUT + " s"); yield break; }
			Control find = Field(f, "findinput") as Control;
			if(find != null) find.Text = "abc";
			TabControl tabs = Field(f, "tabs") as TabControl;
			string[] pages = { "tabfield", "tabquery" };
			foreach(string page in pages)
			{
				SelectTab(f, "tabs", page);
				yield return Sleep(1);
				yield return Front(f);
				string name = page == "tabfield" ? "find-replace" : "find-replace-query";
				Bitmap[] shots = Capture(f.Handle, f.Bounds, name, true);
				Record(name, Ok(shots), "tab '" + (tabs != null && tabs.SelectedTab != null ? tabs.SelectedTab.Text : "?") + "', find '" + (find != null ? find.Text : "?") + "'");
				Dispose(shots);
			}
			// The Set row lives in the results panel, shown after a search
			SelectTab(f, "tabs", "tabfield");
			Control results = Field(f, "resultspanel") as Control;
			if(results == null) Record("find-replace-set", "failed", "no results panel");
			else
			{
				results.Visible = true;
				Invoke(f, "LayoutForTab");
				Invoke(f, "UpdateButtons");
				yield return Sleep(1);
				yield return Front(f);
				Bitmap[] shots = Capture(f.Handle, f.Bounds, "find-replace-set", true);
				Record("find-replace-set", Ok(shots), "results panel shown, " + f.Size.Width + "x" + f.Size.Height);
				Dispose(shots);
			}
			foreach(Step s in LeaveMode(f)) yield return s;
		}

		private IEnumerable<Step> ModeFormState(string name, string mode, string formtype)
		{
			Func<Form, bool> match = w => w.GetType().Name == formtype;
			expected = match;
			Post(() => General.Editing.ChangeMode(mode));
			Form f = null;
			yield return Settle(() => f = FindNew(match));
			if(f == null) { Record(name, "failed", "no " + formtype + " within " + STATE_TIMEOUT + " s"); yield break; }
			yield return Sleep(1);
			yield return Front(f);
			Bitmap[] shots = Capture(f.Handle, f.Bounds, name, true);
			Record(name, Ok(shots), formtype + " " + f.Size.Width + "x" + f.Size.Height);
			Dispose(shots);
			foreach(Step s in LeaveMode(f)) yield return s;
		}

		private IEnumerable<Step> BrowserState(string name, bool flats)
		{
			Func<Form, bool> match = w => w.GetType().Name.Contains("BrowserForm");
			expected = match;
			Form main = (Form)General.Interface;
			Post(() => { if(flats) General.Interface.BrowseFlat(main, "-"); else General.Interface.BrowseTexture(main, "-"); });
			Form f = null;
			yield return Settle(() => f = FindNew(match));
			if(f == null) { Record(name, "failed", "no browser within " + STATE_TIMEOUT + " s"); yield break; }
			// Thumbnails load in the background
			yield return Sleep(3);
			yield return Front(f);
			ScrollBar bar = LargestScrollBar(f);
			Bitmap[] shots = Capture(f.Handle, f.Bounds, name, true);
			Record(name, Ok(shots), f.GetType().Name + " " + f.Size.Width + "x" + f.Size.Height + ", scrollbars " + CountScrollBars(f) + (bar != null ? ", list bar " + bar.Bounds : ""));
			Dispose(shots);

			if(!interactive) Record(name + "-wheel", "skipped", "desktop not interactive");
			else if(bar == null) Record(name + "-wheel", "failed", "no scroll bar");
			else
			{
				int before = bar.Value;
				Control grid = bar.Parent ?? f;
				Point centre = grid.PointToScreen(new Point(grid.ClientSize.Width / 2 - bar.Width, grid.ClientSize.Height / 2));
				SetCursorPos(centre.X, centre.Y);
				yield return Sleep(0.3);
				for(int i = 0; i < 3; i++) mouse_event(MOUSEEVENTF_WHEEL, 0, 0, unchecked((uint)-120), UIntPtr.Zero);
				yield return Sleep(1);
				Bitmap[] wheel = Capture(f.Handle, f.Bounds, name + "-wheel", true);
				Record(name + "-wheel", bar.Value != before ? Ok(wheel) : "failed", "scroll before=" + before + " after=" + bar.Value + " at " + centre.X + "," + centre.Y);
				Dispose(wheel);
			}
			foreach(Step s in Close(f)) yield return s;
		}

		private IEnumerable<Step> TextboxMenuState()
		{
			if(!interactive) { Record("textbox-menu", "skipped", "desktop not interactive"); yield break; }
			Func<Form, bool> match = w => w.GetType().Name.Contains("LinedefEdit");
			expected = match;
			Post(() => General.Interface.ShowEditLinedefs(new List<Linedef> { FirstLinedef() }));
			Form f = null;
			yield return Settle(() => f = FindNew(match));
			if(f == null) { Record("textbox-menu", "failed", "no dialog within " + STATE_TIMEOUT + " s"); yield break; }
			yield return Front(f);
			TextBox box = FirstVisible<TextBox>(f);
			if(box == null) Record("textbox-menu", "failed", "no visible text box");
			else
			{
				Point p = box.PointToScreen(new Point(box.Width / 2, box.Height / 2));
				SetCursorPos(p.X, p.Y);
				yield return Sleep(0.3);
				mouse_event(MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, UIntPtr.Zero);
				mouse_event(MOUSEEVENTF_RIGHTUP, 0, 0, 0, UIntPtr.Zero);
				yield return Sleep(1);
				Rectangle area = Rectangle.Union(f.Bounds, new Rectangle(p.X, p.Y, 300, 300));
				Bitmap[] shots = Capture(IntPtr.Zero, area, "textbox-menu", false);
				Record("textbox-menu", Ok(shots), "right-click on " + box.Name + " at " + p.X + "," + p.Y);
				Dispose(shots);
				SendKeys.SendWait("{ESC}");
				yield return Sleep(0.5);
			}
			foreach(Step s in Close(f)) yield return s;
		}

		private IEnumerable<Step> Close(Form f)
		{
			handled.Add(f);
			CloseForm(f);
			Step gone = WaitFor(() => f.IsDisposed || !f.Visible, 5);
			yield return gone;
			if(gone.TimedOut) Log("form still open after close: " + f.GetType().Name);
		}

		private IEnumerable<Step> LeaveMode(Form f)
		{
			handled.Add(f);
			Post(() => General.Editing.CancelVolatileMode());
			Step gone = WaitFor(() => f.IsDisposed || !f.Visible, 5);
			yield return gone;
			if(gone.TimedOut) { Log("mode window still open, closing it"); CloseForm(f); }
		}

		#endregion

		#region ================== Capture

		private Step Front(Form f)
		{
			f.TopMost = true;
			f.TopMost = false;
			f.Activate();
			f.Refresh();
			return Sleep(0.5);
		}

		// Windows: PrintWindow of the whole window (frame included, no interactive desktop needed) plus the
		// screen copy of its rectangle. Mono: the screen copy only.
		private Bitmap[] Capture(IntPtr hwnd, Rectangle bounds, string name, bool printwindow)
		{
			shotindex++;
			string prefix = Path.Combine(outdir, shotindex.ToString("00") + "-" + name);
			Bitmap printed = null, screen = null;
			if(windows && printwindow && hwnd != IntPtr.Zero)
			{
				try
				{
					Rectangle wr = WindowRect(hwnd);
					printed = new Bitmap(Math.Max(1, wr.Width), Math.Max(1, wr.Height), PixelFormat.Format32bppArgb);
					using(Graphics g = Graphics.FromImage(printed))
					{
						IntPtr hdc = g.GetHdc();
						bool ok = PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT);
						g.ReleaseHdc(hdc);
						if(!ok) Log("PrintWindow failed for " + name);
					}
					printed.Save(prefix + ".png", ImageFormat.Png);
					bounds = FrameRect(hwnd, wr);
				}
				catch(Exception e) { Log("print capture failed for " + name + ": " + OneLine(e.Message)); printed = null; }
			}
			try
			{
				screen = new Bitmap(Math.Max(1, bounds.Width), Math.Max(1, bounds.Height), PixelFormat.Format32bppArgb);
				using(Graphics g = Graphics.FromImage(screen)) g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
				screen.Save(prefix + "-screen.png", ImageFormat.Png);
			}
			catch(Exception e) { Log("screen capture failed for " + name + ": " + OneLine(e.Message)); screen = null; }
			return new[] { printed, screen };
		}

		private static string Ok(Bitmap[] shots) { return shots != null && (shots[0] != null || shots[1] != null) ? "ok" : "failed"; }

		private static void Dispose(Bitmap[] shots)
		{
			if(shots == null) return;
			foreach(Bitmap b in shots) if(b != null) b.Dispose();
		}

		// The two shots of the main window agree outside the GL view only when the desktop is really drawn
		private bool Interactive(Bitmap[] shots, Form main)
		{
			if(shots == null || shots[0] == null || shots[1] == null) return false;
			Rectangle wr = WindowRect(main.Handle);
			Rectangle frame = FrameRect(main.Handle, wr);
			Control display = General.Interface.Display;
			Rectangle gl = display.RectangleToScreen(display.ClientRectangle);
			// Off-screen or taskbar-covered parts of the window can't match the screen copy
			Screen screen = Screen.FromHandle(main.Handle);
			Rectangle work = screen.WorkingArea;
			int compared = 0, differ = 0, lit = 0;
			for(int y = 0; y < shots[1].Height; y += 4)
			{
				for(int x = 0; x < shots[1].Width; x += 4)
				{
					if(gl.Contains(frame.X + x, frame.Y + y) || !work.Contains(frame.X + x, frame.Y + y)) continue;
					int px = frame.X - wr.X + x, py = frame.Y - wr.Y + y;
					if(px >= shots[0].Width || py >= shots[0].Height) continue;
					Color a = shots[0].GetPixel(px, py), b = shots[1].GetPixel(x, y);
					compared++;
					if(b.R + b.G + b.B > 30) lit++;
					if(Math.Abs(a.R - b.R) > 24 || Math.Abs(a.G - b.G) > 24 || Math.Abs(a.B - b.B) > 24) differ++;
				}
			}
			Log("desktop check: screen " + screen.Bounds.Size + ", working area " + work + ", window " + frame
				+ ", compared " + compared + ", differ " + differ + ", lit " + lit);
			return compared > 0 && differ * 20 < compared && lit * 10 > compared;
		}

		private static Rectangle WindowRect(IntPtr hwnd)
		{
			RECT r;
			GetWindowRect(hwnd, out r);
			return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
		}

		// The visible frame, without Windows 10's invisible resize borders
		private static Rectangle FrameRect(IntPtr hwnd, Rectangle fallback)
		{
			try
			{
				RECT r;
				if(DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out r, Marshal.SizeOf(typeof(RECT))) == 0)
					return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
			}
			catch(Exception) { }
			return fallback;
		}

		#endregion

		#region ================== Helpers

		private void Record(string name, string result, string detail)
		{
			string line = name + " " + result + " " + detail;
			Log("state " + line);
			File.AppendAllText(Path.Combine(outdir, "states.txt"), line + Environment.NewLine);
		}

		private static string OneLine(string s) { return (s ?? "").Replace("\r", " ").Replace("\n", " "); }

		private static string Safe(Action a)
		{
			try { a(); return ""; }
			catch(Exception e) { return " (prepare failed: " + OneLine(e.Message) + ")"; }
		}

		private static string MessageText(Form f)
		{
			string text = Field(f, "msgbox_text") as string;
			return text != null ? " / " + OneLine(text) : "";
		}

		private static void Post(Action a) { ((Control)General.Interface).BeginInvoke(a); }

		private static void CloseForm(Form f)
		{
			if(f.IsDisposed) return;
			if(f.Modal) f.DialogResult = DialogResult.Cancel;
			f.Close();
		}

		private static void SelectTab(Form f, string tabsfield, string pagefield)
		{
			TabControl tabs = Field(f, tabsfield) as TabControl;
			TabPage page = Field(f, pagefield) as TabPage;
			if(tabs == null || page == null) throw new InvalidOperationException("no " + tabsfield + "." + pagefield + " on " + f.GetType().Name);
			tabs.SelectedTab = page;
		}

		private static void Invoke(object o, string method)
		{
			MethodInfo m = o.GetType().GetMethod(method, ANY, null, Type.EmptyTypes, null);
			if(m != null) m.Invoke(o, null);
		}

		private static Linedef FirstLinedef()
		{
			foreach(Linedef l in General.Map.Map.Linedefs) return l;
			throw new InvalidOperationException("map has no linedefs");
		}

		private static ScrollBar LargestScrollBar(Control root)
		{
			ScrollBar best = null;
			foreach(Control c in Descendants(root))
				if(c is VScrollBar && c.Visible && (best == null || c.Height > best.Height)) best = (ScrollBar)c;
			return best;
		}

		private static int CountScrollBars(Control root)
		{
			int n = 0;
			foreach(Control c in Descendants(root))
				if(c is ScrollBar && c.Visible) n++;
			return n;
		}

		private static T FirstVisible<T>(Control root) where T : Control
		{
			foreach(Control c in Descendants(root))
				if(c is T && c.Visible && c.Width > 0) return (T)c;
			return null;
		}

		private static IEnumerable<Control> Descendants(Control root)
		{
			foreach(Control c in root.Controls)
			{
				yield return c;
				foreach(Control d in Descendants(c)) yield return d;
			}
		}

		private static object Field(object o, string field)
		{
			for(Type t = o.GetType(); t != null; t = t.BaseType)
			{
				FieldInfo fi = t.GetField(field, ANY);
				if(fi != null) return fi.GetValue(o);
			}
			return null;
		}

		// Copied before enumerating: a form closing mid-enumeration throws
		private static Form[] Forms()
		{
			try
			{
				Form[] forms = new Form[Application.OpenForms.Count];
				((System.Collections.ICollection)Application.OpenForms).CopyTo(forms, 0);
				return forms;
			}
			catch(Exception) { return new Form[0]; }
		}

		#endregion

		#region ================== Win32

		private const uint PW_RENDERFULLCONTENT = 2;
		private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
		private const uint WM_CLOSE = 0x0010;
		private const uint WM_COMMAND = 0x0111;
		private const int IDCANCEL = 2;
		private const int IDNO = 7;
		private const uint MOUSEEVENTF_WHEEL = 0x0800;
		private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
		private const uint MOUSEEVENTF_RIGHTUP = 0x0010;

		[StructLayout(LayoutKind.Sequential)]
		private struct RECT { public int Left, Top, Right, Bottom; }

		private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lparam);

		[DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
		[DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
		[DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT value, int size);
		[DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
		[DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
		[DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint thread, EnumWindowsProc proc, IntPtr lparam);
		[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
		[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
		[DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
		[DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wparam, IntPtr lparam);
		[DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

		#endregion
	}
}
