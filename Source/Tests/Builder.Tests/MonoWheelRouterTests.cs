using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Windows;

namespace Builder.Tests
{
	// Mono hands WM_MOUSEWHEEL to the focused control; the router must pass it to the one under the pointer.
	[Collection("WindowsUI")]
	public class MonoWheelRouterTests
	{
		private static bool IsMono { get { return Type.GetType("Mono.Runtime") != null; } }

		private Point pointer;
		private bool bypass;

		private MonoWheelRouter NewRouter()
		{
			return new MonoWheelRouter(() => pointer, () => bypass);
		}

		private static bool Wheel(IMessageFilter router, Control focused, int delta)
		{
			Message m = Message.Create(focused.Handle, General.WM_MOUSEWHEEL, (IntPtr)(delta << 16), IntPtr.Zero);
			return router.PreFilterMessage(ref m);
		}

		private static Point Center(Control c)
		{
			return c.PointToScreen(new Point(c.ClientSize.Width / 2, c.ClientSize.Height / 2));
		}

		private static ListView LongList()
		{
			var list = new ListView { View = View.Details, Dock = DockStyle.Fill, HeaderStyle = ColumnHeaderStyle.None };
			list.Columns.Add("name", 150);
			for(int i = 0; i < 200; i++) list.Items.Add("item " + i);
			return list;
		}

		private static Form ShowForm(params Control[] controls)
		{
			var form = new Form { ClientSize = new Size(400, 300), StartPosition = FormStartPosition.Manual, Location = new Point(40, 40) };
			foreach(Control c in controls) form.Controls.Add(c);
			form.Show();
			Application.DoEvents();
			return form;
		}

		private static void SetField(object o, string name, object value)
		{
			o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(o, value);
		}

		[Fact]
		public void WheelOverListWithTextBoxFocusedScrollsTheList()
		{
			if(!IsMono) return;
			var list = LongList();
			var input = new TextBox { Dock = DockStyle.Top };
			using(Form form = ShowForm(list, input))
			{
				int listwheels = 0, inputwheels = 0;
				Control seen = null;
				list.MouseWheel += (s, e) => { listwheels++; seen = MonoWheelRouter.WheelTarget; };
				input.MouseWheel += (s, e) => inputwheels++;
				int top = list.TopItem.Index;

				pointer = Center(list);
				Assert.True(Wheel(NewRouter(), input, -120));
				Application.DoEvents();
				Assert.Equal(1, listwheels);
				Assert.Equal(0, inputwheels);
				Assert.True(list.TopItem.Index > top, "list did not scroll from " + top);
				Assert.Same(list, seen);
				Assert.Null(MonoWheelRouter.WheelTarget);
			}
		}

		[Fact]
		public void WheelOverUnfocusedTrackBarStepsOnlyThatOne()
		{
			if(!IsMono) return;
			var a = new TrackBar { Location = new Point(10, 10), Width = 200, Maximum = 10, Value = 5 };
			var b = new TrackBar { Location = new Point(10, 100), Width = 200, Maximum = 10, Value = 5 };
			using(Form form = ShowForm(a, b))
			{
				pointer = Center(b);
				Assert.True(Wheel(NewRouter(), a, 120));
				Assert.Equal(5, a.Value);
				Assert.NotEqual(5, b.Value);
			}
		}

		[Fact]
		public void FocusedContainerPassesTheWheelDownToTheList()
		{
			if(!IsMono) return;
			var list = LongList();
			var tabs = new TabControl { Dock = DockStyle.Fill };
			var page = new TabPage("one");
			page.Controls.Add(list);
			tabs.TabPages.Add(page);
			using(Form form = ShowForm(tabs))
			{
				pointer = Center(list);
				foreach(Control focused in new Control[] { tabs, form })
				{
					int top = list.TopItem.Index;
					Assert.True(Wheel(NewRouter(), focused, -120), "not routed from " + focused.GetType().Name);
					Application.DoEvents();
					Assert.True(list.TopItem.Index > top, "list did not scroll with focus on " + focused.GetType().Name);
				}
			}
		}

		[Fact]
		public void WheelOverTheFocusedControlKeepsMonoDefault()
		{
			if(!IsMono) return;
			var list = LongList();
			var input = new TextBox { Dock = DockStyle.Top };
			var number = new NumericUpDown { Dock = DockStyle.Bottom };
			using(Form form = ShowForm(list, input, number))
			{
				pointer = Center(input);
				Assert.False(Wheel(NewRouter(), input, -120));
				Assert.Same(input, MonoWheelRouter.WheelTarget);

				// The edit box is an implicit child the hit test never returns
				FieldInfo field = typeof(UpDownBase).GetField("txtView", BindingFlags.NonPublic | BindingFlags.Instance);
				if(field == null) Assert.Fail("UpDownBase.txtView not found; Mono's NumericUpDown layout changed");
				Control edit = (Control)field.GetValue(number);
				pointer = Center(edit);
				Assert.False(Wheel(NewRouter(), edit, -120));
			}
		}

		[Fact]
		public void OpenComboDropdownKeepsTheWheel()
		{
			if(!IsMono) return;
			var list = LongList();
			var combo = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
			for(int i = 0; i < 20; i++) combo.Items.Add("entry " + i);
			using(Form form = ShowForm(list, combo))
			{
				pointer = Center(list);
				combo.DroppedDown = true;
				Application.DoEvents();
				try
				{
					Assert.True(combo.DroppedDown, "dropdown did not open");
					Assert.False(Wheel(NewRouter(), combo, -120));
				}
				finally { combo.DroppedDown = false; }
				Assert.True(Wheel(NewRouter(), combo, -120));
			}
		}

		[Fact]
		public void PointerOutsideTheFormOrOverAnOwnedFormKeepsMonoDefault()
		{
			if(!IsMono) return;
			var list = LongList();
			var input = new TextBox { Dock = DockStyle.Top };
			using(Form form = ShowForm(list, input))
			{
				pointer = form.PointToScreen(new Point(form.ClientSize.Width + 50, 10));
				Assert.False(Wheel(NewRouter(), input, -120));
				Assert.Null(MonoWheelRouter.WheelTarget);

				using(var owned = new Form { Owner = form, StartPosition = FormStartPosition.Manual, Size = new Size(120, 120), ShowInTaskbar = false })
				{
					owned.Location = Center(list);
					owned.Show();
					Application.DoEvents();
					pointer = Center(owned);
					Assert.False(Wheel(NewRouter(), input, -120));
					Assert.Null(MonoWheelRouter.WheelTarget);
				}
			}
		}

		[Fact]
		public void BypassKeepsMonoDefaultAndClearsTheTarget()
		{
			if(!IsMono) return;
			var list = LongList();
			var input = new TextBox { Dock = DockStyle.Top };
			using(Form form = ShowForm(list, input))
			{
				MonoWheelRouter router = NewRouter();
				pointer = Center(input);
				Assert.False(Wheel(router, input, -120));
				Assert.Same(input, MonoWheelRouter.WheelTarget);

				bypass = true;
				pointer = Center(list);
				Assert.False(Wheel(router, input, -120));
				Assert.Null(MonoWheelRouter.WheelTarget);
			}
		}

		[Fact]
		public void BypassOnlyWhileVisualMouseLookHoldsTheMouse()
		{
			MainForm main = Uninitialized.Create<MainForm>();
			Assert.False(MonoWheelRouter.ShouldBypass(null));
			Assert.False(MonoWheelRouter.ShouldBypass(main));
			SetField(main, "mouseexclusive", true);
			Assert.True(MonoWheelRouter.ShouldBypass(main));
			// A dialog opened from Visual mode breaks the lock; its wheels must be routed
			SetField(main, "mouseexclusivebreaklevel", 1);
			Assert.False(MonoWheelRouter.ShouldBypass(main));
		}

		[Fact]
		public void FileChooserInputBlockerGetsTheWheel()
		{
			if(!IsMono) return;
			var list = LongList();
			var input = new TextBox { Dock = DockStyle.Top };
			using(Form form = ShowForm(list, input))
			{
				Point saved = Cursor.Position;
				IMessageFilter router = new MonoWheelRouter();
				try
				{
					Cursor.Position = Center(list);
					Assert.True(Wheel(router, input, -120), "default router did not route");
					InputBlocker.Active++;
					Assert.False(Wheel(router, input, -120));
				}
				finally
				{
					InputBlocker.Active = 0;
					Cursor.Position = saved;
				}
			}
		}

		[Fact]
		public void ExceptionInTheTargetsHandlerIsReportedNotThrown()
		{
			if(!IsMono) return;
			var list = LongList();
			var input = new TextBox { Dock = DockStyle.Top };
			using(Form form = ShowForm(list, input))
			{
				list.MouseWheel += (s, e) => { throw new InvalidOperationException("wheel handler"); };
				Exception reported = null;
				ThreadExceptionEventHandler handler = (s, e) => reported = e.Exception;
				Application.ThreadException += handler;
				try
				{
					pointer = Center(list);
					Assert.True(Wheel(NewRouter(), input, -120));
				}
				finally { Application.ThreadException -= handler; }
				Assert.NotNull(reported);
				Assert.Equal("wheel handler", reported.Message);
				Assert.Null(MonoWheelRouter.WheelTarget);
			}
		}

		[Fact]
		public void DisabledControlUnderThePointerGivesTheWheelToItsParent()
		{
			if(!IsMono) return;
			var panel = new Panel { Dock = DockStyle.Fill };
			var disabled = new ListBox { Location = new Point(10, 10), Size = new Size(150, 150), Enabled = false };
			panel.Controls.Add(disabled);
			var input = new TextBox { Dock = DockStyle.Top };
			using(Form form = ShowForm(panel, input))
			{
				int panelwheels = 0;
				panel.MouseWheel += (s, e) => panelwheels++;
				pointer = Center(disabled);
				Assert.True(Wheel(NewRouter(), input, -120));
				Assert.Equal(1, panelwheels);
			}
		}

		[Fact]
		public void WheelOverANumericBoxsArrowsStepsIt()
		{
			if(!IsMono) return;
			var box = new CodeImp.DoomBuilder.Controls.ButtonsNumericTextbox { Location = new Point(10, 10), Width = 120 };
			using(Form form = ShowForm(box))
			{
				box.Text = "10";
				FieldInfo buttonsfield = box.GetType().GetField("buttons", BindingFlags.Instance | BindingFlags.NonPublic);
				FieldInfo textfield = box.GetType().GetField("textbox", BindingFlags.Instance | BindingFlags.NonPublic);
				Control arrows = (Control)buttonsfield.GetValue(box);
				Control text = (Control)textfield.GetValue(box);
				pointer = Center(arrows);
				Assert.True(Wheel(NewRouter(), text, -120));
				Assert.NotEqual("10", box.Text);
			}
		}

		[Fact]
		public void OtherMessagesAreIgnored()
		{
			var input = new TextBox();
			using(Form form = ShowForm(input))
			{
				pointer = Center(input);
				Message m = Message.Create(input.Handle, 0x0200, IntPtr.Zero, IntPtr.Zero);
				Assert.False(NewRouter().PreFilterMessage(ref m));
			}
		}

		// Mono bubbles a routed wheel to the form, which must tell a display wheel from a docker's
		[Fact]
		public void DisplayOwnsTheBubbledWheelOnlyWhenItIsTheTargetOrNoneWasHitTested()
		{
			if(!IsMono) return;
			var display = new Panel { Dock = DockStyle.Fill };
			var inner = new Label { Location = new Point(10, 10), Size = new Size(50, 50) };
			display.Controls.Add(inner);
			var docker = LongList();
			docker.Dock = DockStyle.Right;
			using(Form form = ShowForm(display, docker))
			{
				bool? owns = null;
				form.MouseWheel += (s, e) => owns = MonoWheelRouter.DisplayOwnsWheel(display);
				MonoWheelRouter router = NewRouter();

				Assert.True(MonoWheelRouter.DisplayOwnsWheel(display), "null target");

				pointer = Center(display);
				Assert.True(Wheel(router, docker, -120));
				Assert.True(owns == true, "display target: " + owns);

				owns = null;
				pointer = Center(inner);
				Assert.True(Wheel(router, docker, -120));
				Assert.True(owns == true, "display child target: " + owns);

				owns = null;
				pointer = Center(docker);
				Assert.True(Wheel(router, display, -120));
				Assert.True(owns == false, "docker target: " + owns);
			}
		}
	}
}
