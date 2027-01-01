using System.Drawing;
using System.Reflection;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.VisualModes;
using CodeImp.DoomBuilder.Windows;
using System.Windows.Forms;

namespace Builder.Tests
{
	[Collection("GeneralStatics")]
	public class VisualGadgetTests
	{
		private const BindingFlags Methods = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

		private sealed class Stub : VisualGadget
		{
			internal readonly List<string> Log = new List<string>();
			internal Stub(Rectangle bounds) { Bounds = bounds; }
			internal override void Paint(Graphics g) { }
			internal override void OnMouseMove(Point p) { Log.Add("move"); }
			internal override void OnMouseLeave() { Log.Add("leave"); }
			internal override void OnMouseDown(MouseButtons button, Point p) { Log.Add("down " + button); }
			internal override void OnMouseUp(MouseButtons button, Point p) { Log.Add("up " + button); }
			internal override void OnHidden() { Log.Add("hidden"); }
		}

		private static VisualGadgetHost Host(List<VisualGadget> released = null)
		{
			return new VisualGadgetHost(g => { if(released != null) released.Add(g); });
		}

		private static readonly Point On = new Point(50, 50);
		private static readonly Point Off = new Point(500, 500);

		// The wrong gadget getting a click runs the wrong thing when two overlap
		[Fact]
		public void HitTestingGoesTopFirstAndShowRaises()
		{
			VisualGadgetHost host = Host();
			Stub a = new Stub(new Rectangle(0, 0, 100, 100)), b = new Stub(new Rectangle(40, 40, 100, 100));
			host.Show(a);
			host.Show(b);
			Assert.Same(b, host.At(On));
			Assert.Same(a, host.At(new Point(10, 10)));
			Assert.Null(host.At(Off));
			host.Show(a);
			Assert.Same(a, host.At(On));
			Assert.Same(a, host.Find<Stub>());
		}

		// A move over a gadget must not reach the mode, or the slice's target follows the pointer onto the ring
		[Fact]
		public void MovesOverAGadgetAreItsAndLeavingItTellsIt()
		{
			VisualGadgetHost host = Host();
			Stub a = new Stub(new Rectangle(0, 0, 100, 100));
			host.Show(a);
			Assert.False(host.MouseMove(new Point(200, 210), MouseButtons.None));
			Assert.Equal(new Point(200, 210), host.ModePoint);
			Assert.True(host.MouseMove(On, MouseButtons.None));
			Assert.Same(a, host.Hovered);
			Assert.Equal(new Point(200, 210), host.ModePoint);
			Assert.False(host.MouseMove(Off, MouseButtons.None));
			Assert.Equal(new[] { "move", "leave" }, a.Log.ToArray());
			Assert.Null(host.Hovered);
			Assert.Equal(Off, host.ModePoint);
		}

		// Every KeyPressed must keep its KeyReleased: a release goes to whoever got the press
		[Fact]
		public void APressBelongsToWhoeverGotItUntilItsRelease()
		{
			VisualGadgetHost host = Host();
			Stub a = new Stub(new Rectangle(0, 0, 100, 100));
			host.Show(a);

			// Pressed on the view, dragged over the gadget and released there: all the view's
			Assert.False(host.MouseDown(MouseButtons.Left, Off));
			Assert.False(host.MouseMove(On, MouseButtons.Left));
			Assert.Equal(On, host.ModePoint);
			Assert.False(host.MouseUp(MouseButtons.Left, On));
			Assert.False(host.SwallowClick(MouseButtons.Left));
			Assert.Empty(a.Log);

			// Pressed on the gadget, dragged off and released there: all the gadget's
			Assert.True(host.MouseDown(MouseButtons.Left, On));
			Assert.True(host.MouseMove(Off, MouseButtons.Left));
			Assert.True(host.MouseUp(MouseButtons.Left, Off));
			Assert.True(host.SwallowClick(MouseButtons.Left));
			Assert.Equal(new[] { "down Left", "move", "up Left" }, a.Log.ToArray());

			// A release whose press nobody saw goes to the view; a stale owner doesn't capture moves without its button held
			Assert.False(host.MouseUp(MouseButtons.Right, On));
			Assert.True(host.MouseDown(MouseButtons.Middle, On));
			Assert.False(host.MouseMove(Off, MouseButtons.None));
		}

		// A popup's leave keeps the mode's point only while the pointer is on a gadget and still over the view
		[Fact]
		public void ModePointSurvivesOnlyAPopupLeaveOverAGadget()
		{
			VisualGadgetHost host = Host();
			Stub a = new Stub(new Rectangle(0, 0, 100, 100));
			host.Show(a);
			host.MouseMove(Off, MouseButtons.None);
			host.MouseMove(On, MouseButtons.None);
			host.MouseLeave(On);
			Assert.Equal(Off, host.ModePoint);
			Assert.Null(host.Hovered);

			host.MouseMove(On, MouseButtons.None);
			host.MouseLeave(null);
			Assert.Null(host.ModePoint);

			host.MouseMove(Off, MouseButtons.None);
			host.MouseLeave(Off);
			Assert.Null(host.ModePoint);

			// A ring just opened under a still pointer was never hovered: the popup's leave still keeps the point
			host.NoteModePoint(Off);
			host.MouseLeave(On);
			Assert.Equal(Off, host.ModePoint);
		}

		// A point left from before the ring closed would aim a later slice at an old surface
		[Fact]
		public void ModePointFollowsTheModeWhileNoGadgetIsUp()
		{
			VisualGadgetHost host = Host();
			Stub a = new Stub(new Rectangle(0, 0, 100, 100));
			host.Show(a);
			host.MouseMove(Off, MouseButtons.None);
			host.MouseMove(On, MouseButtons.None);
			host.Hide(a);
			host.NoteModePoint(new Point(300, 320));
			host.Show(a);
			Assert.Equal(new Point(300, 320), host.ModePoint);
			host.ForgetModePoint();
			Assert.Null(host.ModePoint);

			// A minimised window's empty view moves nothing
			host.OnDisplayResize(new Size(640, 480));
			a.Bounds = new Rectangle(500, 300, 100, 100);
			host.OnDisplayResize(Size.Empty);
			Assert.Equal(new Rectangle(500, 300, 100, 100), a.Bounds);
		}

		// A texture left to the finalizer is deleted with no GL context; a forgotten owner swallows the view's next release
		[Fact]
		public void HideAllForgetsGadgetsButStillSwallowsAGadgetPressRelease()
		{
			List<VisualGadget> released = new List<VisualGadget>();
			VisualGadgetHost host = Host(released);
			Stub a = new Stub(new Rectangle(0, 0, 100, 100)), b = new Stub(new Rectangle(300, 300, 50, 50));
			host.Show(a);
			host.Show(b);
			host.MouseMove(Off, MouseButtons.None);
			Assert.True(host.MouseDown(MouseButtons.Left, On));
			Assert.False(host.MouseDown(MouseButtons.Right, Off));
			a.Dirty = false;
			host.HideAll();
			Assert.False(host.Any);
			Assert.Null(host.Hovered);
			Assert.Null(host.ModePoint);
			Assert.Equal(new VisualGadget[] { a, b }, released.ToArray());
			Assert.True(a.Dirty);
			Assert.Contains("hidden", a.Log);
			Assert.Contains("hidden", b.Log);

			Assert.True(host.Active);
			Assert.True(host.MouseUp(MouseButtons.Left, On));
			Assert.DoesNotContain("up Left", a.Log);
			Assert.False(host.Active);
			Assert.False(host.MouseUp(MouseButtons.Right, Off));

			host.Show(a);
			host.Hide(a);
			Assert.Equal(3, released.Count);
			host.Hide(a);
			Assert.Equal(3, released.Count);
		}

		[Fact]
		public void GadgetsStayInsideTheViewOnResizeAndShow()
		{
			VisualGadgetHost host = Host();
			Stub a = new Stub(new Rectangle(700, 500, 100, 100));
			host.Show(a);
			host.OnDisplayResize(new Size(640, 480));
			Assert.Equal(new Rectangle(540, 380, 100, 100), a.Bounds);
			Stub b = new Stub(new Rectangle(-30, 900, 100, 100));
			host.Show(b);
			Assert.Equal(new Rectangle(0, 380, 100, 100), b.Bounds);
			Assert.Equal(new Rectangle(0, 0, 100, 100), VisualGadget.ClampInside(new Rectangle(20, 20, 100, 100), new Size(50, 50)));
		}

		#region ================== Pinned ring

		private sealed class RingProbe
		{
			internal object Highlighted;
			internal readonly List<KeyValuePair<string, object>> Picks = new List<KeyValuePair<string, object>>();
			internal readonly List<RadialTargetKind> Warnings = new List<RadialTargetKind>();
			internal int Closes, Reads;
			internal Dictionary<RadialTargetKind, List<RadialSlice>> Rings = new Dictionary<RadialTargetKind, List<RadialSlice>>();
			internal PinnedRadialRing Ring;

			internal RingProbe()
			{
				foreach(RadialTargetKind kind in RadialMenuSettings.Kinds)
					Rings[kind] = Enumerable.Range(0, 4).Select(i => new RadialSlice(kind + "_" + i, "L" + i)).ToList();
				Ring = new PinnedRadialRing(Centre, 150, SystemFonts.DefaultFont, kind => { Reads++; return Rings[kind]; }, () => Highlighted,
					(action, target) => Picks.Add(new KeyValuePair<string, object>(action, target)), () => Closes++, kind => Warnings.Add(kind), s => s.Label);
			}
		}

		private static readonly Point Centre = new Point(500, 400);

		private static Point SlicePoint(int index, double radius = 120) { return RadialMenuTests.At(Centre, radius, index * 90.0); }

		[Fact]
		public void RingHitsInsideItsCircleAndPicksByDirection()
		{
			RingProbe probe = new RingProbe();
			probe.Ring.OnFrame();
			Assert.Equal(Centre, probe.Ring.Centre);
			Assert.True(probe.Ring.HitTest(Centre));
			for(int i = 0; i < 4; i++) Assert.Equal(i, probe.Ring.SliceAt(SlicePoint(i)));
			Assert.Equal(-1, probe.Ring.SliceAt(Centre));
			Assert.False(probe.Ring.HitTest(SlicePoint(0, 160)));
			Assert.Equal(-1, probe.Ring.SliceAt(SlicePoint(0, 160)));
			// The bounding box's corner is off the ring: it goes to the view
			Assert.False(probe.Ring.HitTest(new Point(probe.Ring.Bounds.Left + 2, probe.Ring.Bounds.Top + 2)));
		}

		// A slice runs only for a left press and release on it, on the object aimed at when it was pressed
		[Fact]
		public void ClickOnASliceRunsItOnThePressTarget()
		{
			RingProbe probe = new RingProbe();
			Sector first = Uninitialized.Create<Sector>(), second = Uninitialized.Create<Sector>();
			probe.Highlighted = first;
			probe.Ring.OnFrame();
			Assert.Equal(RadialTargetKind.Flat, probe.Ring.Kind);
			probe.Ring.OnMouseDown(MouseButtons.Left, SlicePoint(1));
			probe.Highlighted = second;
			probe.Ring.OnFrame();
			probe.Ring.OnMouseUp(MouseButtons.Left, SlicePoint(1, 100));
			Assert.Single(probe.Picks);
			Assert.Equal("Flat_1", probe.Picks[0].Key);
			Assert.Same(first, probe.Picks[0].Value);

			// Released on another slice, off the ring, or another button: nothing
			probe.Ring.OnMouseDown(MouseButtons.Left, SlicePoint(1));
			probe.Ring.OnMouseUp(MouseButtons.Left, SlicePoint(2));
			probe.Ring.OnMouseDown(MouseButtons.Left, SlicePoint(1));
			probe.Ring.OnMouseUp(MouseButtons.Left, SlicePoint(1, 170));
			probe.Ring.OnMouseDown(MouseButtons.Right, SlicePoint(1));
			probe.Ring.OnMouseUp(MouseButtons.Right, SlicePoint(1));
			probe.Ring.OnMouseUp(MouseButtons.Left, SlicePoint(1));
			Assert.Single(probe.Picks);
			Assert.Equal(0, probe.Closes);
		}

		// Two slices may hold the same action: the release must still be on the pressed one
		[Fact]
		public void ReleaseOnAnotherSliceWithTheSameActionDoesNothing()
		{
			RingProbe probe = new RingProbe();
			probe.Rings[RadialTargetKind.None] = Enumerable.Range(0, 4).Select(i => new RadialSlice("same", "L" + i)).ToList();
			probe.Ring.OnFrame();
			probe.Ring.OnMouseDown(MouseButtons.Left, SlicePoint(0));
			probe.Ring.OnMouseUp(MouseButtons.Left, SlicePoint(1));
			Assert.Empty(probe.Picks);
		}

		[Fact]
		public void PressInTheHoleClosesTheRing()
		{
			RingProbe probe = new RingProbe();
			probe.Ring.OnFrame();
			probe.Ring.OnMouseDown(MouseButtons.Left, Centre);
			Assert.Equal(1, probe.Closes);
			probe.Ring.OnMouseUp(MouseButtons.Left, Centre);
			Assert.Empty(probe.Picks);
		}

		// The slice index of a press on the wall ring means another action on the floor ring
		[Fact]
		public void AKindChangeRereadsTheSlicesAndDropsAPress()
		{
			RingProbe probe = new RingProbe();
			probe.Ring.OnFrame();
			probe.Ring.OnFrame();
			Assert.Equal(1, probe.Reads);
			probe.Ring.OnMouseDown(MouseButtons.Left, SlicePoint(0));
			probe.Highlighted = Uninitialized.Create<Sector>();
			probe.Ring.OnFrame();
			Assert.Equal(2, probe.Reads);
			Assert.Equal("Flat_0", probe.Ring.Slices[0].Action);
			probe.Ring.OnMouseUp(MouseButtons.Left, SlicePoint(0));
			Assert.Empty(probe.Picks);

			// Ring edits in Preferences reach a ring that is up
			probe.Rings[RadialTargetKind.Flat] = new List<RadialSlice> { new RadialSlice("edited", "E") };
			probe.Ring.OnSettingsChanged();
			Assert.Equal(3, probe.Reads);
			Assert.Equal("edited", probe.Ring.Slices[0].Action);
		}

		// The status warning is raised per kind change, not per frame
		[Fact]
		public void AnEmptyRingWarnsOncePerKindChange()
		{
			RingProbe probe = new RingProbe();
			probe.Rings[RadialTargetKind.Thing] = new List<RadialSlice>();
			probe.Highlighted = Uninitialized.Create<Thing>();
			probe.Ring.OnFrame();
			probe.Ring.OnFrame();
			probe.Highlighted = Uninitialized.Create<Thing>();
			probe.Ring.OnFrame();
			Assert.Equal(new[] { RadialTargetKind.Thing }, probe.Warnings.ToArray());
			Assert.Equal(-1, probe.Ring.SliceAt(SlicePoint(0)));
			probe.Highlighted = null;
			probe.Ring.OnFrame();
			probe.Highlighted = Uninitialized.Create<Thing>();
			probe.Ring.OnFrame();
			Assert.Equal(2, probe.Warnings.Count);
		}

		[Fact]
		public void ReleasePickTakesTheHoveredSlice()
		{
			RingProbe probe = new RingProbe();
			probe.Ring.OnFrame();
			Assert.Null(probe.Ring.TakeReleaseSlice());
			probe.Ring.OnMouseMove(SlicePoint(2));
			Assert.Equal("None_2", probe.Ring.TakeReleaseSlice());
			Assert.True(probe.Ring.Dirty);
			probe.Ring.OnMouseMove(Centre);
			Assert.Null(probe.Ring.TakeReleaseSlice());
			probe.Ring.OnMouseMove(SlicePoint(3));
			probe.Ring.OnMouseLeave();
			Assert.Null(probe.Ring.TakeReleaseSlice());
		}

		[Fact]
		public void RingMovesToAPointInsideTheView()
		{
			RingProbe probe = new RingProbe();
			probe.Ring.MoveTo(new Point(10, 10), new Size(1000, 800));
			Assert.Equal(new Point(0, 0), probe.Ring.Bounds.Location);
			probe.Ring.MoveTo(new Point(400, 300), new Size(1000, 800));
			Assert.Equal(new Point(400, 300), probe.Ring.Centre);
		}

		// A bottom-edge gadget (the strip) with a fixed rectangle
		private sealed class EdgeStub : VisualGadget
		{
			internal Rectangle Laid;
			internal EdgeStub(Rectangle laid) { Laid = laid; Bounds = laid; }
			internal override GadgetSlot Slot { get { return GadgetSlot.BottomEdge; } }
			internal override void Paint(Graphics g) { }
			internal override void OnDisplayResize(Size size) { Bounds = Laid; }
		}

		private static readonly Size PlaceView = new Size(1000, 800);

		[Fact]
		public void FreeAreaEndsAtTheTopOfTheHighestBottomEdgeGadget()
		{
			Assert.Equal(new Rectangle(0, 0, 1000, 800), VisualGadgetHost.FreeArea(PlaceView, new VisualGadget[0]));
			EdgeStub strip = new EdgeStub(new Rectangle(300, 700, 400, 100));
			EdgeStub taller = new EdgeStub(new Rectangle(0, 650, 50, 150));
			Assert.Equal(new Rectangle(0, 0, 1000, 700), VisualGadgetHost.FreeArea(PlaceView, new VisualGadget[] { strip }));
			Assert.Equal(new Rectangle(0, 0, 1000, 650), VisualGadgetHost.FreeArea(PlaceView, new VisualGadget[] { strip, taller }));
			// An empty strip (no sections) and pointer gadgets cut nothing
			Assert.Equal(new Rectangle(0, 0, 1000, 800), VisualGadgetHost.FreeArea(PlaceView,
				new VisualGadget[] { new EdgeStub(Rectangle.Empty), new Stub(new Rectangle(0, 700, 100, 100)) }));
		}

		// The ring must never sit on the strip: it would block the cells under it
		[Fact]
		public void PointerGadgetsKeepClearOfTheStrip()
		{
			VisualGadgetHost host = Host();
			host.OnDisplayResize(PlaceView);
			EdgeStub strip = new EdgeStub(new Rectangle(300, 700, 400, 100));
			host.Show(strip);

			// Shown near the bottom: lands above the strip, off the pointer, so it waits for a move
			RingProbe probe = new RingProbe();
			host.Show(probe.Ring);
			probe.Ring.MoveTo(new Point(500, 750), host.FreeArea(PlaceView));
			Assert.True(probe.Ring.Bounds.Bottom <= 700);
			Assert.True(probe.Ring.AwaitingMove);
			host.Hide(strip);

			// The strip shown under an open ring moves it up; hiding the strip leaves it there
			probe.Ring.MoveTo(new Point(500, 620), host.FreeArea(PlaceView));
			Assert.False(probe.Ring.AwaitingMove);
			Assert.True(probe.Ring.Bounds.Bottom > 700);
			host.Show(strip);
			Assert.True(probe.Ring.Bounds.Bottom <= 700);
			Rectangle above = probe.Ring.Bounds;
			host.Hide(strip);
			Assert.Equal(above, probe.Ring.Bounds);

			// A strip relaid taller, then a resize: the host re-places the ring each time
			host.Show(strip);
			strip.Laid = new Rectangle(300, 600, 400, 200);
			strip.Bounds = strip.Laid;
			host.EdgeChanged();
			Assert.True(probe.Ring.Bounds.Bottom <= 600);
			strip.Laid = new Rectangle(300, 400, 400, 100);
			host.OnDisplayResize(new Size(1000, 500));
			Assert.True(probe.Ring.Bounds.Bottom <= 400);

			// A view too short for both: the ring keeps its top at 0 and overlaps
			strip.Laid = new Rectangle(300, 200, 400, 100);
			host.OnDisplayResize(new Size(1000, 300));
			Assert.Equal(0, probe.Ring.Bounds.Top);
		}

		// Clamped off a still pointer, the ring has some slice under it: a key release there must not pick it
		[Fact]
		public void ARingClampedOffThePointerTakesNoReleasePickUntilAMove()
		{
			RingProbe probe = new RingProbe();
			probe.Ring.Refresh(null);
			probe.Ring.OnMouseMove(SlicePoint(1));
			Assert.NotNull(probe.Ring.TakeReleaseSlice());
			probe.Ring.MoveTo(new Point(500, 750), new Rectangle(0, 0, 1000, 700));
			Assert.True(probe.Ring.AwaitingMove);
			Assert.Null(probe.Ring.TakeReleaseSlice());
			// The unlock's warp and the resize refresh send a move to the point the pointer already is on
			probe.Ring.OnMouseMove(new Point(500, 750));
			Assert.True(probe.Ring.AwaitingMove);
			Assert.Null(probe.Ring.TakeReleaseSlice());
			probe.Ring.OnMouseMove(RadialMenuTests.At(probe.Ring.Centre, 120, 90.0));
			Assert.False(probe.Ring.AwaitingMove);
			Assert.Equal("None_1", probe.Ring.TakeReleaseSlice());
		}

		#endregion

		#region ================== Wiring

		private static int Offset(List<KeyValuePair<int, MethodBase>> calls, string name)
		{
			return calls.First(call => call.Value.Name == name).Key;
		}

		private static bool InFinally(MethodInfo method, int offset)
		{
			return method.GetMethodBody().ExceptionHandlingClauses.Any(clause => clause.Flags == ExceptionHandlingClauseOptions.Finally
				&& offset >= clause.HandlerOffset && offset < clause.HandlerOffset + clause.HandlerLength);
		}

		private static List<KeyValuePair<int, MethodBase>> CallsOf(Type type, string method)
		{
			return TexturePaletteTests.Calls(type.GetMethod(method, Methods));
		}

		// Field operands of ldfld/ldsfld/stfld/stsfld, with their IL offsets
		private static List<KeyValuePair<int, FieldInfo>> FieldOps(MethodBase method, bool stores)
		{
			var opcodes = typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
				.Where(field => field.FieldType == typeof(System.Reflection.Emit.OpCode))
				.Select(field => (System.Reflection.Emit.OpCode)field.GetValue(null)).ToDictionary(op => op.Value);
			var result = new List<KeyValuePair<int, FieldInfo>>();
			byte[] code = method.GetMethodBody().GetILAsByteArray();
			for(int i = 0; i < code.Length;)
			{
				int offset = i;
				short value = code[i++];
				if(value == 0xFE) value = (short)(0xFE00 | code[i++]);
				System.Reflection.Emit.OpCode opcode = opcodes[value];
				bool store = opcode == System.Reflection.Emit.OpCodes.Stfld || opcode == System.Reflection.Emit.OpCodes.Stsfld;
				bool load = opcode == System.Reflection.Emit.OpCodes.Ldfld || opcode == System.Reflection.Emit.OpCodes.Ldsfld;
				if(opcode.OperandType == System.Reflection.Emit.OperandType.InlineField && (stores ? store : load))
					result.Add(new KeyValuePair<int, FieldInfo>(offset, method.Module.ResolveField(BitConverter.ToInt32(code, i))));
				switch(opcode.OperandType)
				{
					case System.Reflection.Emit.OperandType.InlineNone: break;
					case System.Reflection.Emit.OperandType.ShortInlineBrTarget: case System.Reflection.Emit.OperandType.ShortInlineI:
					case System.Reflection.Emit.OperandType.ShortInlineVar: i++; break;
					case System.Reflection.Emit.OperandType.InlineVar: i += 2; break;
					case System.Reflection.Emit.OperandType.InlineI8: case System.Reflection.Emit.OperandType.InlineR: i += 8; break;
					case System.Reflection.Emit.OperandType.InlineSwitch: i += 4 + 4 * BitConverter.ToInt32(code, i); break;
					default: i += 4; break;
				}
			}
			return result;
		}

		private static IEnumerable<FieldInfo> FieldRefs(MethodBase method) { return FieldOps(method, false).Select(f => f.Value); }

		private static List<KeyValuePair<int, FieldInfo>> FieldStores(MethodBase method) { return FieldOps(method, true); }

		// A gadget route after KeyPressed would run the view's click action under the ring
		[Fact]
		public void DisplayEventsReachTheGadgetsBeforeTheActionsAndTheMode()
		{
			var down = CallsOf(typeof(MainForm), "display_MouseDown");
			Assert.True(Offset(down, "MouseDown") < Offset(down, "RouteGadgetDown"));
			Assert.True(Offset(down, "RouteGadgetDown") < Offset(down, "KeyPressed"));
			var up = CallsOf(typeof(MainForm), "display_MouseUp");
			Assert.True(Offset(up, "RouteGadgetUp") < Offset(up, "KeyReleased"));
			var move = CallsOf(typeof(MainForm), "display_MouseMove");
			Assert.True(Offset(move, "RouteGadgetMove") < Offset(move, "OnMouseMove"));
			foreach(string name in new[] { "display_MouseClick", "display_MouseDoubleClick" })
			{
				var click = CallsOf(typeof(MainForm), name);
				Assert.True(Offset(click, "RouteGadgetClick") < Offset(click, name == "display_MouseClick" ? "OnMouseClick" : "OnMouseDoubleClick"));
			}
			var leave = CallsOf(typeof(MainForm), "display_MouseLeave");
			Assert.True(Offset(leave, "RouteGadgetLeave") < Offset(leave, "OnMouseLeave"));
			Assert.Contains(CallsOf(typeof(MainForm), "display_Resize"), call => call.Value.Name == "OnDisplayResize");

			// A popup's return over the ring puts the mode back on its last point, after the gadget got the move
			var restore = CallsOf(typeof(MainForm), "RestoreDisplayPointer");
			Assert.True(Offset(restore, "display_MouseMove") < Offset(restore, "GadgetModePoint"));
			Assert.True(Offset(restore, "GadgetModePoint") < Offset(restore, "OnMouseMove"));
		}

		// A forced end of a held key (a popup, focus loss) must never pick a slice
		[Fact]
		public void OnlyARealReleasePicks()
		{
			foreach(string name in new[] { "ReleaseAllKeys", "UpdateModifiersForcedEnd" })
			{
				MethodInfo forced = typeof(MainForm).GetMethod(name, Methods);
				var calls = TexturePaletteTests.Calls(forced);
				string inner = name == "ReleaseAllKeys" ? "ReleaseAllKeys" : "UpdateModifiers";
				Assert.True(Offset(calls, "set_ForcedEndDepth") < calls.First(call => call.Value.Name == inner).Key, name);
				Assert.Contains(calls, call => call.Value.Name == "set_ForcedEndDepth" && InFinally(forced, call.Key));
			}
			// A modifier change ends a held key's action without its release: every such call goes through the wrapper
			foreach(MethodInfo m in typeof(MainForm).GetMethods(Methods).Where(m => m.Name != "UpdateModifiersForcedEnd" && m.GetMethodBody() != null && m.DeclaringType == typeof(MainForm)))
				Assert.DoesNotContain(TexturePaletteTests.Calls(m), call => call.Value.Name == "UpdateModifiers" && call.Value.DeclaringType == typeof(CodeImp.DoomBuilder.Actions.ActionManager));

			var pick = CallsOf(typeof(MainForm), "PinnedReleasePick");
			Assert.True(Offset(pick, "get_InForcedEnd") < Offset(pick, "TakeReleaseSlice"));
			Assert.True(Offset(pick, "get_InRadialPick") < Offset(pick, "TakeReleaseSlice"));
			Assert.True(Offset(pick, "get_RadialMenuReleasePick") < Offset(pick, "TakeReleaseSlice"));
			Assert.Contains(CallsOf(typeof(MainForm), "EndRadialMenu"), call => call.Value.Name == "PinnedReleasePick");
			Assert.NotNull(typeof(MainForm).GetMethod("EndRadialMenu", Methods).GetCustomAttribute<CodeImp.DoomBuilder.Actions.EndActionAttribute>());

			var end = CallsOf(typeof(VisualMode), "EndUnlockCursor");
			Assert.True(Offset(end, "PinnedReleasePick") < Offset(end, "StartExclusiveMouseInput"));
			Assert.True(Offset(end, "StartExclusiveMouseInput") < Offset(end, "OnVisualCursorUnlockChanged"));
		}

		// A leaked break leaves mouse look off; a pick run inside the click handler isn't its own user action
		[Fact]
		public void PinnedPicksRunThroughThePopupRingsPick()
		{
			MethodInfo run = typeof(MainForm).GetMethod("RunPinnedPick", Methods);
			var calls = TexturePaletteTests.Calls(run);
			Assert.True(Offset(calls, "BreakExclusiveMouseInput") < Offset(calls, "BeginInvoke"));
			Assert.DoesNotContain(calls, call => call.Value.Name == "RunRadialPick" || call.Value.Name == "InvokeUserAction");
			Type[] nested = typeof(MainForm).GetNestedTypes(BindingFlags.NonPublic);
			IEnumerable<MethodInfo> lambdas = typeof(MainForm).GetMethods(Methods).Concat(nested.SelectMany(t => t.GetMethods(Methods)))
				.Where(m => m.Name.Contains("RunPinnedPick") && m != run && m.GetMethodBody() != null);
			MethodInfo posted = lambdas.First(m => TexturePaletteTests.Calls(m).Any(call => call.Value.Name == "RunRadialPick"));
			// A throwing pick must still give mouse look back after a held Z
			Assert.True(InFinally(posted, Offset(TexturePaletteTests.Calls(posted), "InvokeAction")));

			var open = CallsOf(typeof(MainForm), "OpenRadialMenu");
			Assert.True(Offset(open, "get_RadialMenuPinned") < Offset(open, "TogglePinnedRing"));
			Assert.True(Offset(open, "TogglePinnedRing") < Offset(open, "BreakExclusiveMouseInput"));
		}

		// Gadgets must go when the cursor relocks, the mode ends or the map closes (textures with the GL context)
		[Fact]
		public void UnlockAndRelockShowAndHideTheGadgets()
		{
			var begin = CallsOf(typeof(VisualMode), "BeginUnlockCursor");
			Assert.True(Offset(begin, "StopExclusiveMouseInput") < Offset(begin, "OnVisualCursorUnlockChanged"));
			Assert.True(Offset(begin, "OnVisualCursorUnlockChanged") < Offset(begin, "ShowUnlockGadgets"));
			var onunlock = CallsOf(typeof(MainForm), "ShowUnlockGadgets");
			Assert.Contains(onunlock, call => call.Value.Name == "UnlockShows");
			// The pointer-stall resume shows nothing
			Assert.Contains(FieldRefs(typeof(MainForm).GetMethod("ShowUnlockGadgets", Methods)), f => f.Name == "suppressstopwarp");
			var ring = CallsOf(typeof(MainForm), "ShowUnlockRing");
			Assert.True(Offset(ring, "CurrentHasTrigger") < Offset(ring, "OpenRadialMenu"));
			Assert.Contains(ring, call => call.Value.Name == "OpenRingAfterDropdown");
			Assert.Contains(CallsOf(typeof(MainForm), "ShowUnlockStrip"), call => call.Value.Name == "UpdateQuickMenu");
			MethodInfo relock = typeof(MainForm).GetMethod("OnVisualCursorUnlockChanged", Methods);
			Assert.Contains(CallsOf(typeof(MainForm), "OnVisualCursorUnlockChanged"), call => call.Value.Name == "HideTransient");
			// The unlock strip's flag is cleared before the relock hides the gadgets, so no update can show it again
			int store = FieldStores(relock).First(f => f.Value.Name == "stripunlockshown").Key;
			Assert.True(store < Offset(CallsOf(typeof(MainForm), "OnVisualCursorUnlockChanged"), "HideTransient"));
			Assert.Contains(FieldStores(typeof(MainForm).GetMethod("EditModeChanged", Methods)), f => f.Value.Name == "stripunlockshown");
			Assert.Contains(CallsOf(typeof(MainForm), "UpdateQuickMenu"), call => call.Value.Name == "OverlayWanted");
			Assert.Contains(CallsOf(typeof(MainForm), "OnVisualCursorUnlockChanged"), call => call.Value.Name == "ForgetModePoint");
			Assert.Contains(CallsOf(typeof(MainForm), "RouteGadgetMove"), call => call.Value.Name == "NoteModePoint");
			Assert.Contains(CallsOf(typeof(VisualMode), "OnDisengage"), call => call.Value.Name == "HideAll");
			var close = CallsOf(typeof(General), "CloseMap");
			Assert.True(Offset(close, "HideAll") < close.First(call => call.Value.Name == "Dispose" && call.Value.DeclaringType == typeof(MapManager)).Key);
			var redraw = CallsOf(typeof(CodeImp.DoomBuilder.BuilderModes.BaseVisualMode), "OnRedrawDisplay");
			Assert.True(Offset(redraw, "RenderMinimap") < Offset(redraw, "RenderVisualGadgets"));
			Assert.True(Offset(redraw, "RenderVisualGadgets") < Offset(redraw, "Finish"));
		}

		#endregion
	}
}
