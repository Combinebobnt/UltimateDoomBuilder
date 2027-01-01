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

		// Steps, one per 250 ms tick: "menu" right-clicks the digits and waits for the popup, "esc"/"down"/"enter"
		// press keys, "away" clicks the dialog's empty area, "focusok" focuses OK, "check" records the field state.
		// A key or click sent with the menu open waits for the popup to go before the next step.
		private static Result Run(bool numeric, params string[] steps)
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
					if(numeric)
					{
						ButtonsNumericTextbox b = new ButtonsNumericTextbox();
						box = (TextBox)typeof(ButtonsNumericTextbox).GetField("textbox", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(b);
						field = b;
					}
					else
					{
						box = new AutoSelectTextbox();
						field = box;
					}
					field.Location = new Point(10, 10);
					field.Width = 120;
					Button ok = new Button { Text = "OK", Location = new Point(10, 150), DialogResult = DialogResult.OK };
					Button cancel = new Button { Text = "Cancel", Location = new Point(100, 150), DialogResult = DialogResult.Cancel };
					ok.Click += delegate { result.Accepts++; };
					cancel.Click += delegate { result.Cancels++; };
					form.Controls.Add(field);
					form.Controls.Add(ok);
					form.Controls.Add(cancel);
					form.AcceptButton = ok;
					form.CancelButton = cancel;

					int next = -1, ticks = 0;
					bool waitmenu = false, waitclosed = false;
					timer.Tick += delegate
					{
						if(++ticks > 40) { result.Checks.Add("timeout"); form.Close(); return; }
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
							case "enter": Key(display, XK_Return); break;
							case "away": Click(display, form.PointToScreen(new Point(250, 100)), 1); break;
							case "focusok": ok.Focus(); break;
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

		[Fact]
		public void MenuEscapeClosesOnlyTheMenuThenNextEscapeCancels()
		{
			if(!MONO) return;
			Result r = Run(false, "menu", "esc", "check", "esc");
			Assert.Equal(new[] { "menu shown", OPEN_DRAFT }, r.Checks);
			Assert.True(r.Closed);
			Assert.Equal(1, r.Cancels);
			Assert.Equal(0, r.Accepts);
		}

		[Fact]
		public void ElementDialogNumericFieldKeepsItsDraft()
		{
			if(!MONO) return;
			Result r = Run(true, "menu", "esc", "check", "esc");
			Assert.Equal(new[] { "menu shown", OPEN_DRAFT }, r.Checks);
			Assert.True(r.Closed);
			Assert.Equal(1, r.Cancels);
			Assert.Equal(0, r.Accepts);
		}

		// Mono's right-click leaves focus where it was, and keys go to the focused control
		[Fact]
		public void MenuEscapeWithFocusElsewhereKeepsTheDialog()
		{
			if(!MONO) return;
			Result r = Run(false, "focusok", "menu", "esc", "check", "esc");
			Assert.Equal(new[] { "menu shown", OPEN_DRAFT }, r.Checks);
			Assert.True(r.Closed);
			Assert.Equal(1, r.Cancels);
			Assert.Equal(0, r.Accepts);
		}

		// The chosen item may change the text, so only the dialog's state is compared
		[Fact]
		public void EnterOnAMenuItemDoesNotAcceptTheDialog()
		{
			if(!MONO) return;
			Result r = Run(false, "menu", "down", "down", "down", "enter", "check", "esc");
			Assert.Equal(2, r.Checks.Count);
			Assert.StartsWith("menu closed, text ", r.Checks[1]);
			Assert.EndsWith(", focused True, cancels 0, accepts 0", r.Checks[1]);
			Assert.Equal(1, r.Cancels);
			Assert.Equal(0, r.Accepts);
		}

		[Fact]
		public void PlainEscapeStillCancelsOnce()
		{
			if(!MONO) return;
			Result r = Run(false, "esc");
			Assert.Empty(r.Checks);
			Assert.True(r.Closed);
			Assert.Equal(1, r.Cancels);
		}

		[Fact]
		public void PlainEnterStillAcceptsOnce()
		{
			if(!MONO) return;
			Result r = Run(false, "enter");
			Assert.True(r.Closed);
			Assert.Equal(1, r.Accepts);
			Assert.Equal(0, r.Cancels);
		}

		// Menu closed some other way: no suppression left behind
		[Fact]
		public void EscapeAfterClickAwayCancels()
		{
			if(!MONO) return;
			Result r = Run(false, "menu", "away", "check", "esc");
			Assert.Equal(new[] { "menu shown", OPEN_DRAFT }, r.Checks);
			Assert.Equal(1, r.Cancels);
		}

		[Fact]
		public void ReopenedMenuEscapesThenOneCancel()
		{
			if(!MONO) return;
			Result r = Run(false, "menu", "esc", "menu", "esc", "check", "esc");
			Assert.Equal(new[] { "menu shown", "menu shown", OPEN_DRAFT }, r.Checks);
			Assert.Equal(1, r.Cancels);
		}
	}
}
