using System;
using System.Drawing;
using System.Reflection;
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

		[Fact]
		public void WheelOverListWithTextBoxFocusedScrollsTheList()
		{
			if(!IsMono) return;
			var list = LongList();
			var input = new TextBox { Dock = DockStyle.Top };
			using(Form form = ShowForm(list, input))
			{
				int listwheels = 0, inputwheels = 0;
				list.MouseWheel += (s, e) => listwheels++;
				input.MouseWheel += (s, e) => inputwheels++;
				int top = list.TopItem.Index;

				pointer = Center(list);
				Assert.True(Wheel(NewRouter(), input, -120));
				Application.DoEvents();
				Assert.Equal(1, listwheels);
				Assert.Equal(0, inputwheels);
				Assert.True(list.TopItem.Index > top, "list did not scroll from " + top);
				Assert.Same(list, MonoWheelRouter.WheelTarget);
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
				pointer = Center(list);
				MonoWheelRouter router = NewRouter();
				Assert.True(Wheel(router, input, -120));
				Assert.Same(list, MonoWheelRouter.WheelTarget);

				bypass = true;
				Assert.False(Wheel(router, input, -120));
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
				pointer = Center(disabled);
				Assert.True(Wheel(NewRouter(), input, -120));
				Assert.Same(panel, MonoWheelRouter.WheelTarget);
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

		[Fact]
		public void DisplayOwnsTheWheelOnlyWhenItIsTheTargetOrNoneWasHitTested()
		{
			if(!IsMono) return;
			var display = new Panel { Dock = DockStyle.Fill };
			var inner = new Label { Location = new Point(10, 10), Size = new Size(50, 50) };
			display.Controls.Add(inner);
			var docker = LongList();
			docker.Dock = DockStyle.Right;
			using(Form form = ShowForm(display, docker))
			{
				MonoWheelRouter router = NewRouter();
				bypass = true;
				Wheel(router, display, -120);
				Assert.True(MonoWheelRouter.DisplayOwnsWheel(display), "null target");

				bypass = false;
				pointer = Center(display);
				Wheel(router, docker, -120);
				Assert.True(MonoWheelRouter.DisplayOwnsWheel(display), "display target");

				pointer = Center(inner);
				Wheel(router, docker, -120);
				Assert.Same(inner, MonoWheelRouter.WheelTarget);
				Assert.True(MonoWheelRouter.DisplayOwnsWheel(display), "display child target");

				pointer = Center(docker);
				Wheel(router, display, -120);
				Assert.False(MonoWheelRouter.DisplayOwnsWheel(display), "docker target");
			}
		}
	}
}
