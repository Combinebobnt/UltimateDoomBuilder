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

		private MonoWheelRouter RealLookupRouter()
		{
			return new MonoWheelRouter(() => pointer, () => bypass, X11Stacking.TryTopLevelAt);
		}

		private MonoWheelRouter InjectedRouter(bool known, Control top, Func<Form, bool> ismodal = null)
		{
			return new MonoWheelRouter(() => pointer, () => bypass, (Point p, out Control t) => { t = top; return known; }, ismodal);
		}

		private static Form ShowExtra(Point location, Size size, Form owner, params Control[] controls)
		{
			var form = new Form { StartPosition = FormStartPosition.Manual, Location = location, ClientSize = size, ShowInTaskbar = false, Owner = owner };
			foreach(Control c in controls) form.Controls.Add(c);
			form.Show();
			Application.DoEvents();
			return form;
		}

		// X11 stacking, not Application.OpenForms, decides which window is under the pointer
		[Fact]
		public void RealLookupRoutesIntoTheUnownedWindowOnTopAndFollowsARaise()
		{
			if(!IsMono) return;
			var lista = LongList();
			var input = new TextBox { Dock = DockStyle.Top };
			using(Form a = ShowForm(lista, input))
			{
				var listb = LongList();
				Point overlap = Center(lista);
				using(Form b = ShowExtra(new Point(overlap.X - 60, overlap.Y - 60), new Size(160, 160), null, listb))
				{
					int awheels = 0, bwheels = 0;
					lista.MouseWheel += (s, e) => awheels++;
					listb.MouseWheel += (s, e) => bwheels++;
					int topb = listb.TopItem.Index;

					pointer = overlap;
					Assert.True(Wheel(RealLookupRouter(), input, -120), "wheel over the window on top not routed");
					Application.DoEvents();
					Assert.Equal(0, awheels);
					Assert.Equal(1, bwheels);
					Assert.True(listb.TopItem.Index > topb, "top window's list did not scroll from " + topb);

					a.BringToFront();
					Application.DoEvents();
					Assert.True(Wheel(RealLookupRouter(), input, -120), "wheel after the raise not routed");
					Assert.Equal(1, awheels);
					Assert.Equal(1, bwheels);
				}
			}
		}

		[Fact]
		public void RealLookupFindsTheFormAndNothingOutsideItQuickly()
		{
			if(!IsMono) return;
			using(Form a = ShowForm(LongList()))
			{
				Control top;
				Assert.True(X11Stacking.TryTopLevelAt(Center(a), out top), "lookup unavailable");
				Assert.Same(a, top);

				Rectangle screen = Screen.PrimaryScreen.Bounds;
				Point corner = new Point(screen.Right - 2, screen.Bottom - 2);
				Assert.False(a.Bounds.Contains(corner), "test form covers the screen corner");
				Assert.True(X11Stacking.TryTopLevelAt(corner, out top), "lookup unavailable at the corner");
				Assert.Null(top);

				var timer = System.Diagnostics.Stopwatch.StartNew();
				for(int i = 0; i < 200; i++) X11Stacking.TryTopLevelAt(Center(a), out top);
				Assert.True(timer.ElapsedMilliseconds < 1000, "200 lookups took " + timer.ElapsedMilliseconds + " ms");
			}
		}

		[Fact]
		public void RealLookupRoutesIntoAnOwnedFormOverTheList()
		{
			if(!IsMono) return;
			var lista = LongList();
			var input = new TextBox { Dock = DockStyle.Top };
			using(Form a = ShowForm(lista, input))
			{
				var listb = LongList();
				using(Form owned = ShowExtra(Center(lista), new Size(120, 120), a, listb))
				{
					int awheels = 0, bwheels = 0;
					lista.MouseWheel += (s, e) => awheels++;
					listb.MouseWheel += (s, e) => bwheels++;
					pointer = Center(listb);
					Assert.True(Wheel(RealLookupRouter(), input, -120), "wheel over the owned form not routed");
					Assert.Equal(0, awheels);
					Assert.Equal(1, bwheels);
				}
			}
		}

		[Fact]
		public void RealLookupDropsAWheelOverAnOpenContextMenu()
		{
			if(!IsMono) return;
			var list = LongList();
			var input = new TextBox { Dock = DockStyle.Top };
			using(Form form = ShowForm(list, input))
			using(var menu = new ContextMenuStrip())
			{
				for(int i = 0; i < 6; i++) menu.Items.Add("entry " + i);
				int listwheels = 0, inputwheels = 0;
				list.MouseWheel += (s, e) => listwheels++;
				input.MouseWheel += (s, e) => inputwheels++;
				int toprow = list.TopItem.Index;
				menu.Show(Center(list));
				Application.DoEvents();
				try
				{
					Assert.True(menu.Visible, "menu did not open");
					Rectangle bounds = menu.Bounds;
					pointer = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
					Control top;
					Assert.True(X11Stacking.TryTopLevelAt(pointer, out top), "lookup unavailable over the menu");
					Assert.Same(menu, top);

					Assert.True(Wheel(RealLookupRouter(), input, -120), "wheel over the menu not dropped");
					Application.DoEvents();
					Assert.Equal(0, listwheels);
					Assert.Equal(0, inputwheels);
					Assert.Equal(toprow, list.TopItem.Index);
					Assert.Null(MonoWheelRouter.WheelTarget);
				}
				finally { menu.Close(); }
			}
		}

		[Fact]
		public void UnavailableOrForeignLookupKeepsTheWindowListRule()
		{
			if(!IsMono) return;
			var list = LongList();
			var input = new TextBox { Dock = DockStyle.Top };
			using(Form form = ShowForm(list, input))
			{
				foreach(bool known in new[] { false, true })
				{
					pointer = Center(list);
					Assert.True(Wheel(InjectedRouter(known, null), input, -120), "not routed over the list, known " + known);
					using(Form owned = ShowExtra(Center(list), new Size(120, 120), form))
					{
						pointer = Center(owned);
						Assert.False(Wheel(InjectedRouter(known, null), input, -120), "owned form not left to Mono, known " + known);
						Assert.Null(MonoWheelRouter.WheelTarget);
					}
				}
			}
		}

		// Menus drop the wheel, tooltips pass it through, other popups (autocomplete lists) keep Mono's default
		[Fact]
		public void PopupKindDecidesWhereTheWheelGoes()
		{
			if(!IsMono) return;
			var list = LongList();
			var input = new TextBox { Dock = DockStyle.Top };
			using(Form form = ShowForm(list, input))
			using(var menu = new ContextMenuStrip())
			using(var autocomplete = new ListBox())
			{
				int listwheels = 0;
				list.MouseWheel += (s, e) => listwheels++;
				pointer = Center(list);

				Assert.True(Wheel(InjectedRouter(true, menu), input, -120), "wheel over a menu not dropped");
				Assert.Equal(0, listwheels);
				Assert.Null(MonoWheelRouter.WheelTarget);

				Assert.False(Wheel(InjectedRouter(true, autocomplete), input, -120), "autocomplete popup lost Mono's default");
				Assert.Equal(0, listwheels);
				Assert.Null(MonoWheelRouter.WheelTarget);

				System.Type tiptype = typeof(ToolTip).GetNestedType("ToolTipWindow", BindingFlags.NonPublic);
				if(tiptype == null) Assert.Fail("ToolTip.ToolTipWindow not found; Mono's tooltip layout changed");
				using(var tip = (Control)Activator.CreateInstance(tiptype, true))
				{
					Assert.True(MonoWheelRouter.IsToolTip(tip));
					Assert.False(MonoWheelRouter.IsToolTip(autocomplete));
					Assert.True(Wheel(InjectedRouter(true, tip), input, -120), "wheel over a tooltip not passed through");
					Assert.Equal(1, listwheels);
				}
			}
		}

		[Fact]
		public void FocusedControlHostedInTheMenuKeepsMonoDefault()
		{
			if(!IsMono) return;
			var hosted = new TextBox();
			using(var menu = new ContextMenuStrip())
			{
				menu.Items.Add(new ToolStripControlHost(hosted));
				menu.Show(new Point(60, 60));
				Application.DoEvents();
				try
				{
					Assert.True(menu.Visible, "menu did not open");
					pointer = Center(hosted);
					Assert.False(Wheel(InjectedRouter(true, menu), hosted, -120));
				}
				finally { menu.Close(); }
			}
		}

		[Fact]
		public void PointerOnAnotherWindowsBorderDropsTheWheel()
		{
			if(!IsMono) return;
			var list = LongList();
			var input = new TextBox { Dock = DockStyle.Top };
			using(Form form = ShowForm(list, input))
			using(Form other = ShowExtra(new Point(500, 40), new Size(150, 150), null, LongList()))
			{
				int listwheels = 0;
				list.MouseWheel += (s, e) => listwheels++;
				pointer = other.PointToScreen(new Point(-3, 20));
				Assert.True(Wheel(InjectedRouter(true, other), input, -120), "wheel on another window's border not dropped");
				Assert.Null(MonoWheelRouter.WheelTarget);

				pointer = form.PointToScreen(new Point(-3, 20));
				Assert.False(Wheel(InjectedRouter(true, form), input, -120), "own border lost Mono's default");
				Assert.Equal(0, listwheels);
			}
		}

		[Fact]
		public void ModalDialogBlocksItsOwnerButNotItsOwnedWindow()
		{
			if(!IsMono) return;
			var mainlist = LongList();
			using(Form main = ShowForm(mainlist))
			{
				var dialoginput = new TextBox { Dock = DockStyle.Top };
				using(Form dialog = ShowExtra(new Point(500, 40), new Size(200, 150), main, dialoginput))
				{
					var childlist = LongList();
					using(Form child = ShowExtra(new Point(500, 250), new Size(150, 150), dialog, childlist))
					{
						Func<Form, bool> ismodal = f => f == dialog;
						int mainwheels = 0, childwheels = 0;
						mainlist.MouseWheel += (s, e) => mainwheels++;
						childlist.MouseWheel += (s, e) => childwheels++;

						Assert.True(MonoWheelRouter.ModalBlocks(main, ismodal));
						Assert.False(MonoWheelRouter.ModalBlocks(dialog, ismodal));
						Assert.False(MonoWheelRouter.ModalBlocks(child, ismodal));
						Assert.False(MonoWheelRouter.ModalBlocks(main, f => false));

						pointer = Center(mainlist);
						Assert.True(Wheel(InjectedRouter(true, main, ismodal), dialoginput, -120), "wheel over the blocked owner not dropped");
						Assert.Equal(0, mainwheels);
						// Focus left behind in the blocked window doesn't unblock it
						Assert.True(Wheel(InjectedRouter(true, main, ismodal), mainlist, -120), "wheel with focus in the blocked window not dropped");
						Assert.Equal(0, mainwheels);

						pointer = Center(childlist);
						Assert.True(Wheel(InjectedRouter(true, child, ismodal), dialoginput, -120), "wheel over the dialog's owned window not routed");
						Assert.Equal(1, childwheels);
					}
				}
			}
		}
	}
}
