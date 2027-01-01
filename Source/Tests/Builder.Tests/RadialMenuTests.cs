using System.Collections;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Macros;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Windows;
using System.Windows.Forms;

namespace Builder.Tests
{
	[Collection("GeneralStatics")]
	public class RadialMenuTests
	{
		private static Configuration Parse(string text)
		{
			Configuration cfg = new Configuration(true);
			Assert.True(cfg.InputConfiguration(text, true));
			return cfg;
		}

		private static string Saved(Configuration cfg)
		{
			string path = Path.Combine(Path.GetTempPath(), "radial-menu-" + Guid.NewGuid().ToString("N") + ".cfg");
			try
			{
				Assert.True(cfg.SaveConfiguration(path));
				return File.ReadAllText(path);
			}
			finally { File.Delete(path); }
		}

		private static Dictionary<RadialTargetKind, List<RadialSlice>> Rings(RadialTargetKind kind, List<RadialSlice> ring)
		{
			var rings = ProgramConfiguration.NewRadialRings();
			rings[kind] = ring;
			return rings;
		}

		private static string Title(string action) { return action == "builder_undo" ? "Undo" : null; }

		// A stored ring must come back exactly, through the real settings file text
		[Fact]
		public void RingsRoundTripThroughTheSettingsFile()
		{
			Configuration cfg = Parse("currentversion = 1;\n");
			var ring = new List<RadialSlice> { new RadialSlice("buildermodes_resettexture", "Reset UV"), new RadialSlice("builder_undo"), new RadialSlice("plugin_gone", "Gone") };
			RadialMenuSettings.WriteRings(cfg, Rings(RadialTargetKind.Thing, ring), Title);
			Configuration back = Parse(Saved(cfg));
			var read = ProgramConfiguration.ReadRadialRings(back);
			Assert.Null(read[RadialTargetKind.Wall]);
			Assert.Null(read[RadialTargetKind.Flat]);
			Assert.Null(read[RadialTargetKind.None]);
			Assert.Equal(new[] { "buildermodes_resettexture", "builder_undo", "plugin_gone" }, read[RadialTargetKind.Thing].Select(s => s.Action).ToArray());
			Assert.Equal(new[] { "Reset UV", null, "Gone" }, read[RadialTargetKind.Thing].Select(s => s.Label).ToArray());
		}

		[Fact]
		public void EmptyRingStaysEmptyAndMissingRingUsesDefaults()
		{
			Configuration cfg = Parse("currentversion = 1;\n");
			RadialMenuSettings.WriteRings(cfg, Rings(RadialTargetKind.Wall, new List<RadialSlice>()), null);
			Configuration back = Parse(Saved(cfg));
			Assert.Empty(RadialMenuSettings.ReadRing(back, RadialTargetKind.Wall));
			Assert.Null(RadialMenuSettings.ReadRing(back, RadialTargetKind.Flat));
			// A ring that isn't a block is malformed, not cleared: the defaults stay
			Assert.Null(RadialMenuSettings.ReadRing(Parse("radialmenu { wall = 0; }\n"), RadialTargetKind.Wall));
			ProgramConfiguration config = new ProgramConfiguration();
			Assert.NotEmpty(config.EffectiveRing(RadialTargetKind.Flat));
			config.RadialRings[RadialTargetKind.Flat] = new List<RadialSlice>();
			Assert.Empty(config.EffectiveRing(RadialTargetKind.Flat));
		}

		[Fact]
		public void DefaultedRingsWriteNoKeyAndResetDeletesTheRing()
		{
			Configuration cfg = Parse("radialmenu { wall { slice1 { action = \"builder_undo\"; } } flat { slice1 { action = \"builder_redo\"; } } }\n");
			var rings = ProgramConfiguration.ReadRadialRings(cfg);
			rings[RadialTargetKind.Wall] = null;
			RadialMenuSettings.WriteRings(cfg, rings, null);
			Assert.False(cfg.SettingExists("radialmenu.wall"));
			Assert.True(cfg.SettingExists("radialmenu.flat"));
			rings[RadialTargetKind.Flat] = null;
			RadialMenuSettings.WriteRings(cfg, rings, null);
			Assert.False(cfg.SettingExists("radialmenu"));
			Assert.DoesNotContain("radialmenu", Saved(cfg));
		}

		[Fact]
		public void LabelIsWrittenOnlyWhenItDiffersFromTheTitle()
		{
			Configuration cfg = Parse("currentversion = 1;\n");
			RadialMenuSettings.WriteRings(cfg, Rings(RadialTargetKind.None, new List<RadialSlice> { new RadialSlice("builder_undo", "Undo"), new RadialSlice("builder_undo", "Back") }), Title);
			Assert.False(cfg.SettingExists("radialmenu.none.slice1.label"));
			Assert.Equal("Back", cfg.ReadSetting("radialmenu.none.slice2.label", ""));
		}

		[Fact]
		public void SlicesReadInNumberOrderSkipBadEntriesAndCutAtTheLimit()
		{
			StringBuilder text = new StringBuilder("radialmenu { wall { ");
			for(int i = 20; i >= 1; i--) text.Append("slice" + i + " { action = \"a" + i + "\"; } ");
			text.Append("slice0x { action = \"bad\"; } other { action = \"bad\"; } slice21 { label = \"no action\"; } slice22 = \"flat\"; } }\n");
			var ring = RadialMenuSettings.ReadRing(Parse(text.ToString()), RadialTargetKind.Wall);
			Assert.Equal(Enumerable.Range(1, RadialMenuSettings.MAX_SLICES).Select(i => "a" + i).ToArray(), ring.Select(s => s.Action).ToArray());

			Configuration cfg = Parse("currentversion = 1;\n");
			var many = Enumerable.Range(1, 20).Select(i => new RadialSlice("a" + i)).ToList();
			RadialMenuSettings.WriteRings(cfg, Rings(RadialTargetKind.Wall, many), null);
			Assert.Equal(RadialMenuSettings.MAX_SLICES, RadialMenuSettings.ReadRing(cfg, RadialTargetKind.Wall).Count);
		}

		[Fact]
		public void KindFollowsTheHighlightedObject()
		{
			Assert.Equal(RadialTargetKind.Wall, RadialMenuSettings.KindOf(Uninitialized.Create<Linedef>()));
			Assert.Equal(RadialTargetKind.Wall, RadialMenuSettings.KindOf(Uninitialized.Create<Sidedef>()));
			Assert.Equal(RadialTargetKind.Flat, RadialMenuSettings.KindOf(Uninitialized.Create<Sector>()));
			Assert.Equal(RadialTargetKind.Flat, RadialMenuSettings.KindOf(Uninitialized.Create<CodeImp.DoomBuilder.VisualModes.VisualSector>()));
			Assert.Equal(RadialTargetKind.Thing, RadialMenuSettings.KindOf(Uninitialized.Create<Thing>()));
			Assert.Equal(RadialTargetKind.None, RadialMenuSettings.KindOf(Uninitialized.Create<Vertex>()));
			Assert.Equal(RadialTargetKind.None, RadialMenuSettings.KindOf(null));
		}

		// A renamed action would silently drop a shipped slice
		[Fact]
		public void EveryDefaultIsAnAssignableAction()
		{
			HashSet<string> actions = new HashSet<string>(ActionNames(typeof(General).Assembly).Concat(ActionNames(typeof(CodeImp.DoomBuilder.BuilderModes.BuilderPlug).Assembly)));
			foreach(RadialTargetKind kind in RadialMenuSettings.Kinds)
			{
				var ring = RadialMenuSettings.Defaults(kind);
				Assert.True(ring.Count >= 1 && ring.Count <= RadialMenuSettings.MAX_SLICES);
				foreach(RadialSlice slice in ring)
				{
					Assert.True(actions.Contains(slice.Action), slice.Action + " is not an action");
					Assert.False(MacroRecording.HeldInputActions.Contains(slice.Action), slice.Action + " is held input");
					Assert.False(string.IsNullOrEmpty(slice.Label));
				}
			}
			Assert.NotSame(RadialMenuSettings.Defaults(RadialTargetKind.Wall)[0], RadialMenuSettings.Defaults(RadialTargetKind.Wall)[0]);
		}

		[Fact]
		public void HeldInputActionsAreActionsAndNeverRecorded()
		{
			HashSet<string> actions = new HashSet<string>(ActionNames(typeof(General).Assembly).Concat(ActionNames(typeof(CodeImp.DoomBuilder.BuilderModes.BuilderPlug).Assembly)));
			foreach(string name in MacroRecording.HeldInputActions)
			{
				Assert.True(actions.Contains(name), name + " is not an action");
				Assert.Contains(name, MacroRecording.NotRecordable);
			}
		}

		internal static Point At(Point centre, double radius, double angle)
		{
			double rad = angle * Math.PI / 180.0;
			return new Point(centre.X + (int)Math.Round(Math.Sin(rad) * radius), centre.Y - (int)Math.Round(Math.Cos(rad) * radius));
		}

		// Picking by direction: a wrong wedge runs the wrong action
		[Theory]
		[InlineData(1)]
		[InlineData(2)]
		[InlineData(3)]
		[InlineData(8)]
		[InlineData(12)]
		public void SliceAtPicksTheWedgeInThePointsDirection(int count)
		{
			Point centre = new Point(500, 400);
			const int inner = 45;
			double sweep = 360.0 / count;
			for(int i = 0; i < count; i++)
			{
				double mid = i * sweep;
				foreach(double radius in new[] { 60.0, 140.0, 400.0 })
				{
					Assert.Equal(i, RadialMenuLayout.SliceAt(centre, At(centre, radius, mid), count, inner));
					Assert.Equal(i, RadialMenuLayout.SliceAt(centre, At(centre, radius, mid - sweep / 2 + 2), count, inner));
					Assert.Equal(i, RadialMenuLayout.SliceAt(centre, At(centre, radius, mid + sweep / 2 - 2), count, inner));
				}
				if(count > 1) Assert.Equal((i + 1) % count, RadialMenuLayout.SliceAt(centre, At(centre, 140, mid + sweep / 2 + 2), count, inner));
			}
			Assert.Equal(-1, RadialMenuLayout.SliceAt(centre, centre, count, inner));
			Assert.Equal(-1, RadialMenuLayout.SliceAt(centre, At(centre, inner - 2, 45), count, inner));
			Assert.Equal(-1, RadialMenuLayout.SliceAt(centre, At(centre, 100, 0), 0, inner));
			// Window corners (outside the ring) still pick by direction
			Size size = RadialMenuLayout.WindowSize(150);
			Point topleft = new Point(centre.X - size.Width / 2, centre.Y - size.Height / 2);
			Assert.Equal(RadialMenuLayout.SliceAt(centre, At(centre, 100, 315), count, inner), RadialMenuLayout.SliceAt(centre, topleft, count, inner));
			Point bottomright = new Point(centre.X + size.Width / 2 - 1, centre.Y + size.Height / 2 - 1);
			Assert.Equal(RadialMenuLayout.SliceAt(centre, At(centre, 100, 135), count, inner), RadialMenuLayout.SliceAt(centre, bottomright, count, inner));
		}

		// The drawn hover wedge must be the one SliceAt picks, or the menu shows one action and runs another
		[Theory]
		[InlineData(1)]
		[InlineData(3)]
		[InlineData(8)]
		[InlineData(12)]
		public void DrawnHoverWedgeMatchesThePickedWedge(int count)
		{
			Size size = RadialMenuLayout.WindowSize(150);
			string[] labels = Enumerable.Range(1, count).Select(i => i == 2 ? "Auto-align Textures to Selection (X and Y)" : "Slice " + i).ToArray();
			Point centre = new Point(size.Width / 2, size.Height / 2);
			int inner = RadialMenuLayout.InnerRadius(150);
			for(int hover = 0; hover < count; hover++)
			{
				using(Bitmap bmp = new Bitmap(size.Width, size.Height))
				using(Graphics g = Graphics.FromImage(bmp))
				using(Font font = new Font(FontFamily.GenericSansSerif, 9f))
				{
					RadialMenuLayout.Draw(g, new Rectangle(Point.Empty, size), labels, hover, "Wall", font);
					for(int i = 0; i < count; i++)
					{
						// Near the outer edge on the wedge's mid-angle: clear of labels and borders
						Point p = At(centre, 140, RadialMenuLayout.SliceCentreAngle(i, count) + 360.0 / count / 4);
						Assert.Equal(i, RadialMenuLayout.SliceAt(centre, p, count, inner));
						Color expected = i == hover ? SystemColors.Highlight : SystemColors.Control;
						Assert.Equal(expected.ToArgb(), bmp.GetPixel(p.X, p.Y).ToArgb());
					}
				}
			}
		}

		private const BindingFlags Methods = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

		private static int Offset(List<KeyValuePair<int, MethodBase>> calls, string name)
		{
			return calls.First(call => call.Value.Name == name).Key;
		}

		private static bool InFinally(MethodInfo method, int offset)
		{
			return method.GetMethodBody().ExceptionHandlingClauses.Any(clause => clause.Flags == ExceptionHandlingClauseOptions.Finally
				&& offset >= clause.HandlerOffset && offset < clause.HandlerOffset + clause.HandlerLength);
		}

		// A leaked break level leaves Visual mode's mouse look off; a nested pick isn't recorded by macros
		[Fact]
		public void MenuBalancesItsMouseBreakAndRunsThePickOutsideItsOwnAction()
		{
			MethodInfo action = typeof(MainForm).GetMethod("ShowRadialMenu", Methods);
			Assert.False(TexturePaletteTests.Calls(action).Any(call => call.Value.Name == "InvokeUserAction" || call.Value.Name == "InvokeAction" || call.Value.Name == "BreakExclusiveMouseInput"));
			MethodInfo handler = typeof(MainForm).GetMethod("OpenRadialMenu", Methods);
			var calls = TexturePaletteTests.Calls(handler);
			Assert.True(Offset(calls, "BreakExclusiveMouseInput") < Offset(calls, "Choose"));
			Assert.True(InFinally(handler, Offset(calls, "ResumeExclusiveMouseInput")));
			Assert.True(Offset(calls, "Choose") < Offset(calls, "BeginInvoke"));
			// Warped after ShowDialog returns, the pointer lost its re-highlight to the ring's late MouseLeave
			Assert.DoesNotContain(calls, call => call.Value.Name == "set_Position");
			var closed = TexturePaletteTests.Calls(typeof(RadialMenuForm).GetMethod("OnPopupClosed", Methods));
			Assert.True(Offset(closed, "get_LostFocusCancel") < Offset(closed, "set_Position"));
			// Passing no return point would leave the pointer on the closed ring
			Assert.True(calls.First(call => call.Value.DeclaringType == typeof(Point?)).Key < Offset(calls, "Choose"));
			Assert.False(calls.Any(call => call.Value.Name == "InvokeUserAction" || call.Value.Name == "InvokeAction"));

			MethodInfo run = typeof(MainForm).GetMethod("RunRadialPick", Methods);
			var runcalls = TexturePaletteTests.Calls(run);
			Assert.True(InFinally(run, Offset(runcalls, "ResumeExclusiveMouseInput")));
			Assert.True(Offset(runcalls, "RestoreDisplayPointer") < Offset(runcalls, "get_HighlightedObject"));
			var restore = TexturePaletteTests.Calls(typeof(MainForm).GetMethod("RestoreDisplayPointer", Methods));
			Assert.True(Offset(restore, "display_MouseEnter") < Offset(restore, "display_MouseMove"));
			Assert.True(Offset(runcalls, "get_HighlightedObject") < Offset(runcalls, "InvokeUserAction"));
			Assert.True(Offset(runcalls, "BeginAmbient") < Offset(runcalls, "InvokeUserAction"));
			Assert.True(InFinally(run, Offset(runcalls, "EndAmbient")));
			Assert.False(runcalls.Any(call => call.Value.Name == "BreakExclusiveMouseInput"));

			// The posted delegate is a compiler-made lambda: it must call RunRadialPick
			Type[] nested = typeof(MainForm).GetNestedTypes(BindingFlags.NonPublic);
			IEnumerable<MethodInfo> lambdas = typeof(MainForm).GetMethods(Methods).Concat(nested.SelectMany(t => t.GetMethods(Methods)))
				.Where(m => m.Name.Contains("OpenRadialMenu") && m != handler && m.GetMethodBody() != null);
			Assert.Contains(lambdas, m => TexturePaletteTests.Calls(m).Any(call => call.Value.Name == "RunRadialPick"));
		}

		// A ring opened by a radial pick waiting 150 ms, or reading the disposed mouse input, would show late or at a stale pointer;
		// a callback run before the pointer is restored pastes at the view centre
		[Fact]
		public void ChoiceRingOpensAtOnceInsideARadialPickAndRestoresThePointerBeforeItsCallback()
		{
			MethodInfo run = typeof(MainForm).GetMethod("RunRadialPick", Methods);
			var runcalls = TexturePaletteTests.Calls(run);
			Assert.True(Offset(runcalls, "set_InRadialPick") < Offset(runcalls, "InvokeUserAction"));
			Assert.True(Offset(runcalls, "set_RadialPickMouseLook") < Offset(runcalls, "InvokeUserAction"));
			Assert.Contains(runcalls, call => call.Value.Name == "set_InRadialPick" && InFinally(run, call.Key));

			MethodInfo show = typeof(MainForm).GetMethod("ShowChoiceRing", Methods);
			var showcalls = TexturePaletteTests.Calls(show);
			Assert.True(Offset(showcalls, "CurrentHasTrigger") < Offset(showcalls, "OpenChoiceRing"));
			Assert.True(Offset(showcalls, "get_InRadialPick") < Offset(showcalls, "OpenChoiceRing"));
			Assert.True(Offset(showcalls, "OpenChoiceRing") < Offset(showcalls, "OpenRingAfterDropdown"));
			Assert.DoesNotContain(showcalls, call => call.Value.Name == "ChooseIndex" || call.Value.Name == "Invoke");

			var open = TexturePaletteTests.Calls(typeof(MainForm).GetMethod("OpenChoiceRing", Methods));
			Assert.True(Offset(open, "get_InRadialPick") < Offset(open, "ChooseIndex"));
			Assert.True(Offset(open, "get_RadialPickMouseLook") < Offset(open, "ChooseIndex"));
			Assert.True(Offset(open, "ChooseIndex") < Offset(open, "RestoreDisplayPointer"));
			Assert.True(open.First(call => call.Value.DeclaringType == typeof(Point?)).Key < Offset(open, "ChooseIndex"));
			Assert.DoesNotContain(open, call => call.Value.Name == "set_Position");
			Assert.True(Offset(open, "RestoreDisplayPointer") < Offset(open, "Invoke"));
			Assert.DoesNotContain(open, call => call.Value.Name == "BreakExclusiveMouseInput" || call.Value.Name == "ResumeExclusiveMouseInput");
		}

		[Fact]
		public void ChoiceRingRefusesMoreLabelsThanARingHolds()
		{
			MainForm form = Uninitialized.Create<MainForm>();
			string[] labels = Enumerable.Range(0, RadialMenuSettings.MAX_SLICES + 1).Select(i => "L" + i).ToArray();
			Assert.Throws<ArgumentException>(() => form.ShowChoiceRing("Too many", labels, i => { }));
		}

		// The menu ring is a choice ring of its slice labels: the picked index must map back to that slice's action
		[Fact]
		public void PickedIndexMapsBackToTheSliceAction()
		{
			var slices = new List<RadialSlice> { new RadialSlice("builder_undo"), new RadialSlice("builder_redo", "Again"), new RadialSlice("builder_zoomin") };
			Assert.Equal("builder_undo", RadialMenuForm.ActionAt(slices, 0));
			Assert.Equal("builder_zoomin", RadialMenuForm.ActionAt(slices, 2));
			Assert.Null(RadialMenuForm.ActionAt(slices, -1));
			Assert.Null(RadialMenuForm.ActionAt(slices, 3));
			var choose = TexturePaletteTests.Calls(typeof(RadialMenuForm).GetMethod("Choose", Methods));
			Assert.True(Offset(choose, "SliceLabel") < Offset(choose, "ChooseIndex"));
			Assert.True(Offset(choose, "ChooseIndex") < Offset(choose, "ActionAt"));
		}

		[Fact]
		public void RadialMenuActionIsNotRecordedButItsPickIs()
		{
			Assert.Contains("builder_radialmenu", MacroRecording.NotRecordable);
			Assert.False(MacroRecording.Classify("buildermodes_resettexture", 0, 0, false, false, true).Reason != null);
			Assert.True(MacroRecording.Classify("builder_radialmenu", 0, 0, false, false, true).Reason != null);
		}

		private sealed class PressProbe : CursorPopupForm
		{
			internal void Press(MouseButtons b) { NotePress(b); }
			internal bool Release(MouseButtons b) { return TakeMatchedRelease(b); }
		}

		// The release of the mouse button that opened the menu must not pick or cancel
		[Fact]
		public void ReleaseActsOnlyAfterAMatchingPressInside()
		{
			PressProbe probe = Uninitialized.Create<PressProbe>();
			Assert.False(probe.Release(MouseButtons.XButton1));
			probe.Press(MouseButtons.Left);
			Assert.False(probe.Release(MouseButtons.Right));
			Assert.True(probe.Release(MouseButtons.Left));
			Assert.False(probe.Release(MouseButtons.Left));
		}

		private const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYUP = 0x105;
		private const int WM_LBUTTONUP = 0x202, WM_RBUTTONUP = 0x205, WM_MBUTTONUP = 0x208, WM_XBUTTONUP = 0x20C, WM_MOUSEWHEEL = 0x20A;

		// A wrong match picks on an unrelated key-up, a missed one never picks
		[Fact]
		public void TriggerReleaseMatchesOnlyTheOpeningKeyOrButton()
		{
			int r = (int)Keys.R;
			Assert.True(RadialMenuForm.IsTriggerRelease(r, WM_KEYUP, new IntPtr(r)));
			Assert.True(RadialMenuForm.IsTriggerRelease(r, WM_SYSKEYUP, new IntPtr(r)));
			Assert.False(RadialMenuForm.IsTriggerRelease((int)Keys.T, WM_KEYUP, new IntPtr(r)));
			Assert.False(RadialMenuForm.IsTriggerRelease(r, WM_KEYDOWN, new IntPtr(r)));
			Assert.False(RadialMenuForm.IsTriggerRelease(0, WM_KEYUP, IntPtr.Zero));
			Assert.False(RadialMenuForm.IsTriggerRelease(0, WM_LBUTTONUP, IntPtr.Zero));

			Assert.True(RadialMenuForm.IsTriggerRelease((int)Keys.LButton, WM_LBUTTONUP, IntPtr.Zero));
			Assert.True(RadialMenuForm.IsTriggerRelease((int)Keys.RButton, WM_RBUTTONUP, IntPtr.Zero));
			Assert.True(RadialMenuForm.IsTriggerRelease((int)Keys.MButton, WM_MBUTTONUP, IntPtr.Zero));
			Assert.False(RadialMenuForm.IsTriggerRelease((int)Keys.MButton, WM_LBUTTONUP, IntPtr.Zero));
			Assert.True(RadialMenuForm.IsTriggerRelease((int)Keys.XButton1, WM_XBUTTONUP, new IntPtr(1 << 16)));
			Assert.True(RadialMenuForm.IsTriggerRelease((int)Keys.XButton2, WM_XBUTTONUP, new IntPtr(2 << 16)));
			Assert.False(RadialMenuForm.IsTriggerRelease((int)Keys.XButton1, WM_XBUTTONUP, new IntPtr(2 << 16)));
			Assert.False(RadialMenuForm.IsTriggerRelease((int)Keys.MButton, WM_MOUSEWHEEL, IntPtr.Zero));
			// A key-up whose virtual key equals a mouse-button code is not a button release
			Assert.False(RadialMenuForm.IsTriggerRelease((int)Keys.MButton, WM_KEYUP, new IntPtr((int)Keys.MButton)));

			Assert.True(RadialMenuForm.IsTriggerDown(r, WM_KEYDOWN, new IntPtr(r)));
			Assert.False(RadialMenuForm.IsTriggerDown(r, WM_KEYUP, new IntPtr(r)));
			Assert.False(RadialMenuForm.IsTriggerDown((int)Keys.MButton, WM_KEYDOWN, new IntPtr((int)Keys.MButton)));
		}

		[Fact]
		public void ReleasePicksOnlyWhenHeldLongEnoughAndOverASlice()
		{
			int hold = RadialMenuForm.HOLD_MS;
			Assert.True(RadialMenuForm.ReleasePicks(true, hold, 0));
			Assert.True(RadialMenuForm.ReleasePicks(true, hold * 5, 3));
			Assert.False(RadialMenuForm.ReleasePicks(false, hold * 5, 3));
			Assert.False(RadialMenuForm.ReleasePicks(true, hold - 1, 3));
			Assert.False(RadialMenuForm.ReleasePicks(true, hold * 5, -1));
		}

		// Only the first release counts until the key goes down again; a leaked auto-repeat key-up must not pick, nor an old posted pick run late
		[Fact]
		public void ReleaseStatePicksOnceAndAKeyDownDropsAPendingPick()
		{
			var state = new RadialMenuForm.ReleaseState();
			int token = state.OnRelease(true);
			Assert.NotEqual(0, token);
			Assert.False(state.Watching);
			Assert.True(state.TakePending(token));
			Assert.False(state.TakePending(token));
			Assert.Equal(0, state.OnRelease(true));

			// A key-down while a pick is pending is an auto-repeat: the pick is dropped and the hold goes on
			state = new RadialMenuForm.ReleaseState();
			int first = state.OnRelease(true);
			Assert.False(state.OnTriggerDown());
			Assert.True(state.Watching);
			int second = state.OnRelease(true);
			Assert.False(state.TakePending(first));
			Assert.True(state.TakePending(second));

			// A tap seen after the ring showed stops watching; pressing the key again is a new hold
			state = new RadialMenuForm.ReleaseState();
			Assert.Equal(0, state.OnRelease(false));
			Assert.False(state.Watching);
			Assert.True(state.OnTriggerDown());
			Assert.True(state.Watching);
			Assert.NotEqual(0, state.OnRelease(true));

			// Key-downs while watching (the held key's own repeats) change nothing
			state = new RadialMenuForm.ReleaseState();
			Assert.False(state.OnTriggerDown());
			Assert.True(state.Watching);
			Assert.False(state.TakePending(0));
		}

		// Closing inside the filter would skip ShowPopupDialog's release watch and swallow the key's next press
		[Fact]
		public void ReleasePickIsPostedFromTheFilterAndTheButtonPoll()
		{
			foreach(string name in new[] { "ObserveMessage", "PollTriggerButton" })
			{
				var calls = TexturePaletteTests.Calls(typeof(RadialMenuForm).GetMethod(name, Methods));
				Assert.Contains(calls, call => call.Value.Name == "HandleTriggerRelease");
				Assert.DoesNotContain(calls, call => call.Value.Name == "Close" || call.Value.Name == "PickSlice" || call.Value.Name == "Cancel");
			}
			var handle = TexturePaletteTests.Calls(typeof(RadialMenuForm).GetMethod("HandleTriggerRelease", Methods));
			Assert.Contains(handle, call => call.Value.Name == "BeginInvoke");
			Assert.DoesNotContain(handle, call => call.Value.Name == "Close" || call.Value.Name == "PickSlice" || call.Value.Name == "Cancel");
			var filter = TexturePaletteTests.Calls(typeof(CursorPopupForm).GetMethod("PreFilterMessage", Methods));
			Assert.True(Offset(filter, "ObserveMessage") < Offset(filter, "ShouldCancelOutsideClick"));
			var open = TexturePaletteTests.Calls(typeof(MainForm).GetMethod("OpenRadialMenu", Methods));
			Assert.True(Offset(open, "CurrentTrigger") < Offset(open, "Choose"));
		}

		[Fact]
		public void ReleasePickSettingDefaultsOnAndSurvivesASave()
		{
			Assert.True(ProgramConfiguration.ReadRadialMenuReleasePick(Parse("currentversion = 1;\n")));
			Configuration cfg = Parse("currentversion = 1;\n");
			cfg.WriteSetting("radialmenureleasepick", false);
			Assert.False(ProgramConfiguration.ReadRadialMenuReleasePick(Parse(Saved(cfg))));
			Assert.True(new ProgramConfiguration().RadialMenuReleasePick);

			cfg = Parse("currentversion = 1;\n");
			ProgramConfiguration.WriteRadialMenuReleasePick(cfg, false);
			Assert.False(ProgramConfiguration.ReadRadialMenuReleasePick(Parse(Saved(cfg))));
			// The real load and save go through these helpers
			Assert.Contains(TexturePaletteTests.Calls(typeof(ProgramConfiguration).GetMethod("Load", Methods)), call => call.Value.Name == "ReadRadialMenuReleasePick");
			Assert.Contains(TexturePaletteTests.Calls(typeof(ProgramConfiguration).GetMethod("Save", Methods)), call => call.Value.Name == "WriteRadialMenuReleasePick");
		}

		[Fact]
		public void UnlockSettingsDefaultOffAndSurviveASave()
		{
			Configuration empty = Parse("currentversion = 1;\n");
			Assert.Empty(ProgramConfiguration.ReadUnlockGadgets(empty));
			Assert.False(ProgramConfiguration.ReadRadialMenuPinned(empty));
			Assert.False(new ProgramConfiguration().UnlockShows("ring"));
			Assert.False(new ProgramConfiguration().UnlockShows("strip"));
			Assert.False(new ProgramConfiguration().RadialMenuPinned);

			Configuration cfg = Parse("currentversion = 1;\n");
			ProgramConfiguration.WriteUnlockGadgets(cfg, new[] { "strip", "ring" });
			ProgramConfiguration.WriteRadialMenuPinned(cfg, true);
			Configuration back = Parse(Saved(cfg));
			Assert.Equal(new[] { "strip", "ring" }, ProgramConfiguration.ReadUnlockGadgets(back).ToArray());
			Assert.True(ProgramConfiguration.ReadRadialMenuPinned(back));
			// The real load and save go through these helpers
			var load = TexturePaletteTests.Calls(typeof(ProgramConfiguration).GetMethod("Load", Methods));
			var save = TexturePaletteTests.Calls(typeof(ProgramConfiguration).GetMethod("Save", Methods));
			foreach(string name in new[] { "ReadUnlockGadgets", "ReadRadialMenuPinned" }) Assert.Contains(load, call => call.Value.Name == name);
			foreach(string name in new[] { "WriteUnlockGadgets", "WriteRadialMenuPinned" }) Assert.Contains(save, call => call.Value.Name == name);
			// Preferences applies the gadget list and the pinned checkbox
			var apply = TexturePaletteTests.Calls(typeof(PreferencesForm).GetMethod("ApplyRadialMenuSettings", Methods));
			Assert.Contains(apply, call => call.Value.Name == "SetUnlockShows");
			Assert.Contains(apply, call => call.Value.Name == "set_RadialMenuPinned");
		}

		// The old bool "Unlock Cursor opens the ring" comes across as the ring ticked, and goes on the next save
		[Theory]
		[InlineData("radialmenuonunlock = true;\n", "ring")]
		[InlineData("radialmenuonunlock = false;\n", "")]
		[InlineData("unlockgadgets = \"strip\";\nradialmenuonunlock = true;\n", "strip,ring")]
		[InlineData("unlockgadgets = \"ring\";\nradialmenuonunlock = true;\n", "ring")]
		[InlineData("unlockgadgets = \" strip, ,strip,later \";\n", "strip,later")]
		public void UnlockGadgetsReadTheOldRingSetting(string keys, string expected)
		{
			Configuration cfg = Parse("currentversion = 1;\n" + keys);
			List<string> ids = ProgramConfiguration.ReadUnlockGadgets(cfg);
			Assert.Equal(expected, string.Join(",", ids));
			ProgramConfiguration.WriteUnlockGadgets(cfg, ids);
			Configuration back = Parse(Saved(cfg));
			Assert.False(back.SettingExists("radialmenuonunlock"));
			// Unknown ids survive the round trip
			Assert.Equal(expected, string.Join(",", ProgramConfiguration.ReadUnlockGadgets(back)));
		}

		[Fact]
		public void SetUnlockShowsAddsAndRemovesKeepingOthers()
		{
			ProgramConfiguration settings = new ProgramConfiguration();
			typeof(ProgramConfiguration).GetField("unlockgadgets", BindingFlags.NonPublic | BindingFlags.Instance)
				.SetValue(settings, new List<string> { "later", "ring" });
			settings.SetUnlockShows("strip", true);
			settings.SetUnlockShows("strip", true);
			settings.SetUnlockShows("ring", false);
			Assert.True(settings.UnlockShows("strip"));
			Assert.False(settings.UnlockShows("ring"));
			Assert.True(settings.UnlockShows("later"));
			var list = (List<string>)typeof(ProgramConfiguration).GetField("unlockgadgets", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(settings);
			Assert.Equal(new[] { "later", "strip" }, list.ToArray());
		}

		// The command palette's documented examples; both it and the Preferences pool search use this
		[Theory]
		[InlineData("le cl", "Toggle classic rendering", true)]
		[InlineData("tore", "Toggle classic rendering", true)]
		[InlineData("tcl", "Toggle classic rendering", true)]
		[InlineData("tof", "Toggle Full Brightness", true)]
		[InlineData("tof", "Align Floor Textures to Front Side", true)]
		[InlineData("tof", "Reset Texture Offsets", true)]
		[InlineData("op ma", "Open Map", true)]
		[InlineData("op ma", "Open Command Palette", false)]
		[InlineData("", "Anything", true)]
		[InlineData("xyz", "Toggle classic rendering", false)]
		public void ActionSearchMatchesWordPrefixes(string search, string title, bool expected)
		{
			Assert.Equal(expected, CodeImp.DoomBuilder.Actions.ActionSearch.Match(title, search));
		}

		// Editing must store only the touched ring, so untouched rings keep following the shipped defaults
		[Fact]
		public void RingsModelStoresOnlyEditedRingsAndResetGoesBackToDefaults()
		{
			var current = ProgramConfiguration.NewRadialRings();
			current[RadialTargetKind.Thing] = new List<RadialSlice> { new RadialSlice("builder_undo", "U") };
			var model = new RadialRingsModel(current);
			Assert.Equal(RadialMenuSettings.Defaults(RadialTargetKind.Wall).Count, model.Ring(RadialTargetKind.Wall).Count);
			Assert.False(model.IsStored(RadialTargetKind.Wall));
			Assert.True(model.IsStored(RadialTargetKind.Thing));

			// The model copies: editing doesn't touch the settings until applied
			model.SetLabel(RadialTargetKind.Thing, 0, "Changed");
			Assert.Equal("U", current[RadialTargetKind.Thing][0].Label);

			Assert.True(model.Add(RadialTargetKind.None, "builder_redo"));
			Assert.False(model.Add(RadialTargetKind.None, "builder_classicselect"));
			Assert.False(model.Add(RadialTargetKind.None, "builder_radialmenu"));
			int count = model.Ring(RadialTargetKind.None).Count;
			Assert.Equal("builder_redo", model.Ring(RadialTargetKind.None)[count - 1].Action);
			Assert.Equal(count - 2, model.Move(RadialTargetKind.None, count - 1, -1));
			Assert.Equal("builder_redo", model.Ring(RadialTargetKind.None)[count - 2].Action);
			Assert.Equal(0, model.Move(RadialTargetKind.None, 0, -1));
			model.SetLabel(RadialTargetKind.None, 0, "   ");
			Assert.Null(model.Ring(RadialTargetKind.None)[0].Label);
			model.Remove(RadialTargetKind.None, 0);
			Assert.Equal(count - 1, model.Ring(RadialTargetKind.None).Count);

			var result = model.Result();
			Assert.Null(result[RadialTargetKind.Wall]);
			Assert.Null(result[RadialTargetKind.Flat]);
			Assert.Equal("Changed", result[RadialTargetKind.Thing][0].Label);
			Assert.Equal(count - 1, result[RadialTargetKind.None].Count);

			model.Reset(RadialTargetKind.None);
			Assert.Null(model.Result()[RadialTargetKind.None]);
			Assert.Equal(RadialMenuSettings.Defaults(RadialTargetKind.None).Count, model.Ring(RadialTargetKind.None).Count);
		}

		[Fact]
		public void RingsModelStopsAtTheSliceLimit()
		{
			var current = ProgramConfiguration.NewRadialRings();
			current[RadialTargetKind.Wall] = new List<RadialSlice>();
			var model = new RadialRingsModel(current);
			for(int i = 0; i < RadialMenuSettings.MAX_SLICES; i++) Assert.True(model.Add(RadialTargetKind.Wall, "builder_undo"));
			Assert.False(model.CanAdd(RadialTargetKind.Wall));
			Assert.False(model.Add(RadialTargetKind.Wall, "builder_undo"));
			Assert.Equal(RadialMenuSettings.MAX_SLICES, model.Ring(RadialTargetKind.Wall).Count);
		}

		[Fact]
		public void PoolExcludesHeldInputAndTheMenuItself()
		{
			foreach(string held in MacroRecording.HeldInputActions) Assert.False(RadialRingsModel.IsPoolAction(held), held);
			Assert.False(RadialRingsModel.IsPoolAction("builder_radialmenu"));
			Assert.True(RadialRingsModel.IsPoolAction("builder_zoomin"));
			Assert.True(RadialRingsModel.IsPoolAction("buildermodes_lookthroughthing"));
		}

		internal static IEnumerable<string> ActionNames(Assembly asm)
		{
			string res = asm.GetManifestResourceNames().Single(n => n.EndsWith(".Actions.cfg", StringComparison.OrdinalIgnoreCase));
			Configuration cfg = new Configuration();
			using(StreamReader reader = new StreamReader(asm.GetManifestResourceStream(res)))
				cfg.InputConfiguration(reader.ReadToEnd());
			Assert.False(cfg.ErrorResult);
			string prefix = asm.GetName().Name.ToLowerInvariant() + "_";
			List<string> names = new List<string>();
			foreach(DictionaryEntry e in cfg.Root) names.Add(prefix + e.Key);
			return names;
		}
	}
}
