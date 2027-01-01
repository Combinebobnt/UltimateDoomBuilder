using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Controls;

namespace Builder.Tests
{
	// Mono/X11 only, real XTest input in a modal dialog: Escape or Enter in a field's stock edit menu stays in the menu.
	// Mono's menu loop reported both keys unhandled, so the dialog's CancelButton or AcceptButton fired too.
	[Collection("WindowsUI")]
	public class MonoTextMenuEscapeTests
	{
		[DllImport("libX11.so.6")] private static extern IntPtr XOpenDisplay(IntPtr name);
		[DllImport("libX11.so.6")] private static extern int XCloseDisplay(IntPtr display);
		[DllImport("libX11.so.6")] private static extern int XFlush(IntPtr display);
		[DllImport("libX11.so.6")] private static extern byte XKeysymToKeycode(IntPtr display, IntPtr keysym);
		[DllImport("libXtst.so.6")] private static extern int XTestFakeKeyEvent(IntPtr display, uint keycode, bool press, IntPtr delay);
		[DllImport("libXtst.so.6")] private static extern int XTestFakeButtonEvent(IntPtr display, uint button, bool press, IntPtr delay);
		[DllImport("libXtst.so.6")] private static extern int XTestFakeMotionEvent(IntPtr display, int screen, int x, int y, IntPtr delay);

		private const int XK_Escape = 0xff1b;
		private const int XK_Up = 0xff52;
		private const int XK_Down = 0xff54;
		private const int XK_Return = 0xff0d;

		private static readonly bool MONO = Type.GetType("Mono.Runtime") != null;

		private class Result
		{
			public bool Closed;
			public int Cancels;
			public int Accepts;
			public List<string> Checks = new List<string>();
		}

		private static void Key(IntPtr display, int keysym)
		{
			uint code = XKeysymToKeycode(display, new IntPtr(keysym));
			XTestFakeKeyEvent(display, code, true, IntPtr.Zero);
			XTestFakeKeyEvent(display, code, false, IntPtr.Zero);
			XFlush(display);
		}

		private static void Click(IntPtr display, Point screen, uint button)
		{
			XTestFakeMotionEvent(display, -1, screen.X, screen.Y, IntPtr.Zero);
			XTestFakeButtonEvent(display, button, true, IntPtr.Zero);
			XTestFakeButtonEvent(display, button, false, IntPtr.Zero);
			XFlush(display);
		}

		// The popup lives in the internal Menu.Wnd field until Mono's menu loop ends
		private static bool MenuShown(TextBox box)
		{
			FieldInfo stock = typeof(TextBox).GetField("menu", BindingFlags.Instance | BindingFlags.NonPublic);
			FieldInfo wndfield = typeof(Menu).GetField("Wnd", BindingFlags.Instance | BindingFlags.NonPublic);
			Menu menu = stock == null ? null : stock.GetValue(box) as Menu;
			Control wnd = (menu == null || wndfield == null) ? null : wndfield.GetValue(menu) as Control;
			return wnd != null && wnd.Visible;
		}

		private static object Private(object owner, Type type, string name)
		{
			return type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);
		}

		// Kinds: "safe" MenuSafeTextBox, "auto" AutoSelectTextbox, "numeric" the field inside ButtonsNumericTextbox,
		// "comment" the multiline field of the element dialogs' CommentEditor, "plain" a raw TextBox (harness control),
		// "safemulti"/"plainmulti" multiline MenuSafeTextBox/TextBox with stock settings.
		// Steps, one per 250 ms tick: "menu" right-clicks the digits and waits for the popup, "esc"/"down"/"up"/"enter"
		// press keys, "away" clicks the dialog's empty area, "click" left-clicks the field, "focusok" focuses OK,
		// "partial" selects the middle digit, "sel" records the selection, "check" records the field state.
		// A key or click sent with the menu open waits for the popup to go before the next step.
		private static Result Run(string kind, params string[] steps)
		{
			IntPtr display = XOpenDisplay(IntPtr.Zero);
			Assert.True(display != IntPtr.Zero, "no X display");
			Result result = new Result();
			try
			{
				using(Form form = new Form { ClientSize = new Size(300, 200), StartPosition = FormStartPosition.Manual, Location = new Point(0, 0), ShowInTaskbar = false })
				using(System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 250 })
				{
					TextBox box;
					Control field;
					switch(kind)
					{
						case "numeric":
							ButtonsNumericTextbox b = new ButtonsNumericTextbox();
							box = (TextBox)Private(b, typeof(ButtonsNumericTextbox), "textbox");
							field = b;
							break;
						case "comment":
							CommentEditor c = new CommentEditor();
							box = (TextBox)Private(c, typeof(CommentEditor), "textbox");
							field = c;
							break;
						case "auto": box = new AutoSelectTextbox(); field = box; break;
						case "safe": box = new MenuSafeTextBox(); field = box; break;
						case "plain": box = new TextBox(); field = box; break;
						case "safemulti": box = new MenuSafeTextBox { Multiline = true, Height = 60 }; field = box; break;
						case "plainmulti": box = new TextBox { Multiline = true, Height = 60 }; field = box; break;
						default: throw new ArgumentException(kind);
					}
					field.Location = new Point(10, 10);
					field.Width = kind == "comment" ? 280 : 120;
					if(kind == "comment") field.Height = 130;
					Button ok = new Button { Text = "OK", Location = new Point(10, 150), DialogResult = DialogResult.OK };
					Button cancel = new Button { Text = "Cancel", Location = new Point(100, 150), DialogResult = DialogResult.Cancel };
					form.Controls.Add(field);
					form.Controls.Add(ok);
					form.Controls.Add(cancel);
					form.AcceptButton = ok;
					form.CancelButton = cancel;
					ok.Click += delegate { result.Accepts++; };
					cancel.Click += delegate { result.Cancels++; };

					int next = -1, ticks = 0;
					bool waitmenu = false, waitclosed = false;
					timer.Tick += delegate
					{
						if(++ticks > 40)
						{
							// Close can't end Mono's menu loop, so a menu left open would hang the run
							if(ticks == 41) result.Checks.Add("timeout");
							if(MenuShown(box) && ticks < 60) { Key(display, XK_Escape); return; }
							form.Close();
							return;
						}
						if(next < 0)
						{
							box.Text = "129";
							box.Focus();
							next = 0;
							return;
						}
						if(waitmenu)
						{
							if(!MenuShown(box)) return;
							waitmenu = false;
							result.Checks.Add("menu shown");
						}
						if(waitclosed)
						{
							if(MenuShown(box)) return;
							waitclosed = false;
						}
						if(next >= steps.Length) return;
						string step = steps[next++];
						if((step == "esc" || step == "enter" || step == "away") && MenuShown(box)) waitclosed = true;
						switch(step)
						{
							case "menu": Click(display, box.PointToScreen(new Point(5, 5)), 3); waitmenu = true; break;
							case "esc": Key(display, XK_Escape); break;
							case "down": Key(display, XK_Down); break;
							case "up": Key(display, XK_Up); break;
							case "enter": Key(display, XK_Return); break;
							case "away": Click(display, form.PointToScreen(new Point(250, 100)), 1); break;
							case "click": Click(display, box.PointToScreen(new Point(5, 5)), 1); break;
							case "focusok": ok.Focus(); break;
							case "partial": box.Select(1, 1); break;
							case "sel": result.Checks.Add(string.Format("sel {0} {1}", box.SelectionStart, box.SelectionLength)); break;
							case "check":
								result.Checks.Add(string.Format("menu {0}, text {1}, focused {2}, cancels {3}, accepts {4}",
									MenuShown(box) ? "open" : "closed", box.Text, box.Focused, result.Cancels, result.Accepts));
								break;
						}
					};
					form.Shown += delegate { timer.Start(); };
					form.FormClosed += delegate { timer.Stop(); result.Closed = true; };
					form.ShowDialog();
				}
			}
			finally { XCloseDisplay(display); }
			return result;
		}

		private const string OPEN_DRAFT = "menu closed, text 129, focused True, cancels 0, accepts 0";

		private static void AssertDraftKeptThenOneCancel(Result r, params string[] checks)
		{
			Assert.Equal(checks, r.Checks);
			Assert.True(r.Closed);
			Assert.Equal(1, r.Cancels);
			Assert.Equal(0, r.Accepts);
		}

		[Theory]
		[InlineData("safe")]
		[InlineData("auto")]
		[InlineData("numeric")]
		[InlineData("comment")]
		public void MenuEscapeClosesOnlyTheMenuThenNextEscapeCancels(string kind)
		{
			if(!MONO) return;
			AssertDraftKeptThenOneCancel(Run(kind, "menu", "esc", "check", "esc"), "menu shown", OPEN_DRAFT);
		}

		// Mono's right-click leaves focus where it was, and keys go to the focused control
		[Theory]
		[InlineData("safe")]
		[InlineData("auto")]
		[InlineData("comment")]
		public void MenuEscapeWithFocusElsewhereKeepsTheDialog(string kind)
		{
			if(!MONO) return;
			AssertDraftKeptThenOneCancel(Run(kind, "focusok", "menu", "esc", "check", "esc"), "menu shown", OPEN_DRAFT);
		}

		// Up from no highlighted item lands on Select All, the menu's last item. The first click uses up
		// AutoSelectTextbox's select-all, which would otherwise disable Select All on the right-click.
		[Theory]
		[InlineData("safe")]
		[InlineData("auto")]
		public void EnterOnSelectAllRunsItWithoutAcceptingThenNextEnterAccepts(string kind)
		{
			if(!MONO) return;
			Result r = Run(kind, "click", "partial", "sel", "menu", "up", "enter", "sel", "check", "enter");
			Assert.Equal(new[] { "sel 1 1", "menu shown", "sel 0 3", OPEN_DRAFT }, r.Checks);
			Assert.True(r.Closed);
			Assert.Equal(1, r.Accepts);
			Assert.Equal(0, r.Cancels);
		}

		[Theory]
		[InlineData("safe")]
		[InlineData("auto")]
		[InlineData("comment")]
		public void PlainEscapeStillCancelsOnce(string kind)
		{
			if(!MONO) return;
			Result r = Run(kind, "esc");
			Assert.Empty(r.Checks);
			Assert.True(r.Closed);
			Assert.Equal(1, r.Cancels);
			Assert.Equal(0, r.Accepts);
		}

		[Theory]
		[InlineData("safe")]
		[InlineData("auto")]
		public void PlainEnterStillAcceptsOnce(string kind)
		{
			if(!MONO) return;
			Result r = Run(kind, "enter");
			Assert.True(r.Closed);
			Assert.Equal(1, r.Accepts);
			Assert.Equal(0, r.Cancels);
		}

		// Without a menu the base leaves Enter to stock multiline handling
		[Fact]
		public void MultilineEnterWithoutMenuMatchesAPlainTextBox()
		{
			if(!MONO) return;
			Result plain = Run("plainmulti", "enter", "check", "esc");
			Result safe = Run("safemulti", "enter", "check", "esc");
			Assert.Equal(plain.Checks, safe.Checks);
			Assert.Equal(plain.Closed, safe.Closed);
			Assert.DoesNotContain("timeout", safe.Checks);
			Assert.Equal(1, safe.Accepts + safe.Cancels);
			Assert.Equal(plain.Accepts, safe.Accepts);
			Assert.Equal(plain.Cancels, safe.Cancels);
		}

		// CommentEditor makes Enter an input key, so the element dialog stays open
		[Fact]
		public void CommentEnterWithoutMenuDoesNotAccept()
		{
			if(!MONO) return;
			Result r = Run("comment", "enter", "check", "esc");
			Assert.Equal(1, r.Checks.Count);
			Assert.EndsWith(", focused True, cancels 0, accepts 0", r.Checks[0]);
			Assert.Equal(1, r.Cancels);
			Assert.Equal(0, r.Accepts);
		}

		// Menu closed some other way: no suppression left behind
		[Theory]
		[InlineData("safe")]
		[InlineData("auto")]
		public void EscapeAfterClickAwayCancels(string kind)
		{
			if(!MONO) return;
			AssertDraftKeptThenOneCancel(Run(kind, "menu", "away", "check", "esc"), "menu shown", OPEN_DRAFT);
		}

		[Theory]
		[InlineData("safe")]
		[InlineData("auto")]
		[InlineData("comment")]
		public void ReopenedMenuEscapesThenOneCancel(string kind)
		{
			if(!MONO) return;
			AssertDraftKeptThenOneCancel(Run(kind, "menu", "esc", "menu", "esc", "check", "esc"), "menu shown", "menu shown", OPEN_DRAFT);
		}

		// The base places the caret on the focusing click like a plain TextBox
		[Fact]
		public void FocusingClickPlacesTheCaretLikeAPlainTextBox()
		{
			if(!MONO) return;
			Result plain = Run("plain", "focusok", "click", "sel", "esc");
			Result safe = Run("safe", "focusok", "click", "sel", "esc");
			Assert.Equal(plain.Checks, safe.Checks);
			Assert.EndsWith(" 0", safe.Checks[0]);
			Assert.Equal(1, safe.Cancels);
		}

		// Select-all on the focusing click stays AutoSelectTextbox's
		[Fact]
		public void AutoSelectStillSelectsAllOnTheFocusingClick()
		{
			if(!MONO) return;
			Result r = Run("auto", "focusok", "click", "sel", "esc");
			Assert.Equal(new[] { "sel 0 3" }, r.Checks);
			Assert.Equal(1, r.Cancels);
		}
	}
}
