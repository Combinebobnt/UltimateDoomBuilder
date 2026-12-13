using System.Drawing;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Windows;

namespace Builder.Tests
{
	[Collection("GeneralStatics")]
	public class TexturePaletteTests
	{
		private const BindingFlags Methods = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
		private static readonly Type Palette = typeof(BuilderPlug).Assembly.GetType("CodeImp.DoomBuilder.BuilderModes.TexturePalette");

		[Fact]
		public void TwoSidedMiddleTexturesAreNotPaletteTargetsAndNoOpCreatesNoUndo()
		{
			using(var map = new SndInfoParserTests.FakeMap("doom"))
			{
				Linedef line = Empty<Linedef>();
				Sector sector = Empty<Sector>();
				SetField(sector, "floortexname", "FLOOR");
				SetField(sector, "ceiltexname", "CEILING");
				SetField(sector, "ceilheight", 128);
				Sidedef front = Empty<Sidedef>();
				Sidedef back = Empty<Sidedef>();
				SetField(line, "front", front);
				SetField(line, "back", back);
				foreach(Sidedef side in new[] { front, back })
				{
					SetField(side, "linedef", line);
					SetField(side, "sector", sector);
					SetField(side, "texnamehigh", "-");
					SetField(side, "texnamelow", "-");
					SetField(side, "texnamemid", "GRATE");
				}
				// No undo manager exists: attempting an edit instead of a no-op must fail.
				Assert.Equal(0, (int)Palette.GetMethod("ApplyToLinedefs", Methods).Invoke(null, new object[] { "NEW", new[] { line } }));
				Assert.Equal("GRATE", front.MiddleTexture);
				Assert.Equal("GRATE", back.MiddleTexture);
				Assert.Equal("-", front.HighTexture);
				Assert.Equal("-", back.LowTexture);
				Assert.Equal(0, (int)Palette.GetMethod("ApplyToSectors", Methods).Invoke(null, new object[] { "FLOOR", new[] { sector }, true, false }));
				Assert.Equal("CEILING", sector.CeilTexture);
			}
		}

		[Fact]
		public void DockerUsesSelectionOnlyAndReturnsDisplayFocus()
		{
			var calls = Calls(typeof(TextureHistoryPanel).GetMethod("EntryClicked", Methods));
			Assert.True(calls.Any(call => call.Value.Name == "GetSelectedLinedefs"));
			Assert.True(calls.Any(call => call.Value.Name == "GetSelectedSectors"));
			Assert.False(calls.Any(call => call.Value.Name == "get_HighlightedObject" || call.Value.Name == "GetSelectedObjects"));
			Assert.True(InFinally(typeof(TextureHistoryPanel).GetMethod("EntryClicked", Methods), Offset(calls, "FocusDisplay")));
		}

		[Fact]
		public void MouseCaptureRepairDoesNotReclipDuringAnExclusiveInputBreak()
		{
			MainForm form = Empty<MainForm>();
			SetField(form, "mouseexclusive", true);
			SetField(form, "windowactive", true);
			SetField(form, "mouseinside", true);
			SetField(form, "mouseexclusivebreaklevel", 1);
			// No display exists: an attempted reclip would access it and throw.
			typeof(MainForm).GetMethod("MainForm_MouseCaptureChanged", Methods).Invoke(form, new object[] { null, EventArgs.Empty });
		}

		private static T Empty<T>() { return Uninitialized.Create<T>(); }

		private static void SetField(object target, string name, object value)
		{
			target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
		}

		[Theory]
		[InlineData("VisualMiddleSingle", TextureHistoryKind.Texture, false, true)]
		[InlineData("VisualMiddleSingle", TextureHistoryKind.Flat, false, false)]
		[InlineData("VisualFloor", TextureHistoryKind.Texture, false, false)]
		[InlineData("VisualFloor", TextureHistoryKind.Flat, false, true)]
		[InlineData("VisualCeiling", TextureHistoryKind.Texture, false, false)]
		[InlineData("VisualMiddleSingle", TextureHistoryKind.Flat, true, true)]
		[InlineData("VisualFloor", TextureHistoryKind.Texture, true, true)]
		[InlineData("BaseVisualThing", TextureHistoryKind.Texture, true, false)]
		public void VisualPicksOnlyAcceptTheirOwnNamespaceUnlessMixed(string classname, TextureHistoryKind kind, bool mixed, bool expected)
		{
			Type type = typeof(BuilderPlug).Assembly.GetType("CodeImp.DoomBuilder.BuilderModes." + classname);
			object target = RuntimeHelpers.GetUninitializedObject(type);
			GC.SuppressFinalize(target);
			Assert.Equal(expected, (bool)Palette.GetMethod("Accepts", Methods).Invoke(null, new[] { target, (object)kind, mixed }));
		}

		[Fact]
		public void PopupCapturesVisualTargetsAfterPreActionAndAlwaysPostActions()
		{
			MethodInfo method = typeof(BaseVisualMode).GetMethod("ShowTexturePalette", Methods);
			var calls = Calls(method);
			Assert.True(Offset(calls, "PreAction") < Offset(calls, "GetSelectedObjects"));
			Assert.True(Offset(calls, "GetSelectedObjects") < Offset(calls, "Choose"));
			Assert.True(Offset(calls, "Choose") < Offset(calls, "ApplyPick"));
			Assert.True(InFinally(method, Offset(calls, "PostAction")));
			Assert.Equal(1, calls.Count(call => call.Value.Name == "GetSelectedObjects"));
			// The popup opens at the free pointer exactly when picking follows it
			Assert.True(Offset(calls, "get_PointerPicking") < Offset(calls, "Choose"));
		}

		// Without the restore, a free-pointer pick leaves the pointer on the closed popup; after a cancel it could warp under another app
		[Fact]
		public void PaletteChecksItsResultBeforeReturningThePointer()
		{
			Type popup = typeof(BuilderPlug).Assembly.GetType("CodeImp.DoomBuilder.BuilderModes.TexturePaletteForm");
			var closed = Calls(popup.GetMethod("OnPopupClosed", Methods));
			Assert.True(Offset(closed, "get_DialogResult") < Offset(closed, "set_Position"));
		}

		[Fact]
		public void VisualPickPastesAcceptedTargetsAndTouchesHistoryWithoutRecordingUse()
		{
			var calls = Calls(typeof(BaseVisualMode).GetMethod("ApplyPick", Methods));
			Assert.True(Offset(calls, "SetBrush") < Offset(calls, "Accepts"));
			Assert.True(Offset(calls, "Accepts") < Offset(calls, "OnPasteTexture"));
			Assert.True(Offset(calls, "OnPasteTexture") < Offset(calls, "Touch"));
			Assert.False(calls.Any(call => call.Value.Name == "RecordTextureUse"));
		}

		[Fact]
		public void DockerPickInVisualModeAlwaysPostActionsAndLeavesTheCursorUnlocked()
		{
			MethodInfo method = typeof(BaseVisualMode).GetMethod("ApplyFromPalette", Methods);
			var calls = Calls(method);
			Assert.True(Offset(calls, "PreAction") < Offset(calls, "GetSelectedObjects"));
			Assert.True(Offset(calls, "GetSelectedObjects") < Offset(calls, "ApplyPick"));
			Assert.True(InFinally(method, Offset(calls, "PostAction")));
			Assert.False(calls.Any(call => call.Value.Name == "InvokeAction"));
			Assert.True(Calls(typeof(TextureHistoryPanel).GetMethod("EntryClicked", Methods))
				.Any(call => call.Value.Name == "ApplyFromPalette" && call.Value.DeclaringType == typeof(BaseVisualMode)));
		}

		[Fact]
		public void PaletteKeyOpensThePopupWhetherOrNotTheQuickMenuIsPinned()
		{
			var calls = Calls(typeof(BaseVisualMode).GetMethod("ShowTexturePalette", Methods));
			Assert.False(calls.Any(call => call.Value.Name == "get_QuickMenuShown" || call.Value.Name == "InvokeAction"));
		}

		[Fact]
		public void EscapeInVisualModeChecksTheFreeCursorBeforeTogglingIt()
		{
			var calls = Calls(typeof(BaseVisualMode).GetMethod("OnCancel", Methods));
			Assert.True(Offset(calls, "get_VisualCursorFree") < Offset(calls, "InvokeAction"));
		}

		[Theory]
		[InlineData(typeof(LinedefsMode), "GetSelectedLinedefs")]
		[InlineData(typeof(SectorsMode), "GetSelectedSectors")]
		public void ClassicPopupCapturesSelectionBeforeOpeningAndDoesNotReacquireIt(Type mode, string selection)
		{
			var calls = Calls(mode.GetMethod("ShowTexturePalette", Methods));
			Assert.True(Offset(calls, selection) < Offset(calls, "Choose"));
			Assert.Equal(1, calls.Count(call => call.Value.Name == selection));
			Assert.True(Offset(calls, "Choose") < Offset(calls, "ApplyFromPalette"));
		}

		[Fact]
		public void PopupSuspendsProcessingAndBalancesMouseBreakInFinally()
		{
			MethodInfo method = typeof(MainForm).GetMethod("ShowPopupDialog", Methods);
			var calls = Calls(method);
			Assert.True(Offset(calls, "SuspendProcessing") < Offset(calls, "BreakExclusiveMouseInput"));
			Assert.True(Offset(calls, "BreakExclusiveMouseInput") < Offset(calls, "ReleaseAllKeys"));
			Assert.True(Offset(calls, "ReleaseAllKeys") < Offset(calls, "ShowDialog"));
			Assert.True(InFinally(method, Offset(calls, "ResumeExclusiveMouseInput")));
			Assert.True(InFinally(method, Offset(calls, "Activate")));
			Assert.True(Offset(calls, "ResumeExclusiveMouseInput") < Offset(calls, "Activate"));
			Assert.True(Offset(calls, "Activate") < Offset(calls, "FocusDisplay"));
			// A cancelled popup's MouseLeave dropped the pointed surface; the next action must not fall back to the crosshair
			Assert.True(Offset(calls, "FocusDisplay") < Offset(calls, "RestoreDisplayPointer"));
			Assert.True(Offset(calls, "get_VisualCursorFree") < Offset(calls, "RestoreDisplayPointer"));
			// A popup opened from a menu targets the crosshair; re-highlighting the pointer would move its target
			Assert.True(Offset(calls, "get_PointerPicking") < Offset(calls, "ShowDialog"));
			Assert.True(Offset(calls, "add_Deactivate") < Offset(calls, "ShowDialog"));
			Assert.True(InFinally(method, Offset(calls, "remove_Deactivate")));
			// The opening key's release is watched during the popup, so a key still held at close doesn't reopen it
			Assert.True(Offset(calls, "CurrentTriggerKey") < Offset(calls, "ShowDialog"));
			Assert.True(Offset(calls, "add_KeyUp") < Offset(calls, "ShowDialog"));
			Assert.True(InFinally(method, Offset(calls, "remove_KeyUp")));
			Assert.True(InFinally(method, Offset(calls, "Dispose")));
			Assert.False(calls.Any(call => call.Value.Name == "EnableProcessing" || call.Value.Name == "DisableProcessing"));
		}

		[Theory]
		[InlineData(250, 150, true, false)]
		[InlineData(150, 250, true, false)]
		[InlineData(50, 150, true, false)]
		[InlineData(150, 50, true, false)]
		[InlineData(250, 150, false, true)]
		[InlineData(150, 250, false, true)]
		[InlineData(50, 150, false, true)]
		[InlineData(150, 50, false, true)]
		[InlineData(150, 150, true, false)]
		[InlineData(150, 150, false, false)]
		public void OutsideClickCancelsUnlessTheTargetIsThePalettesOwnMenu(int x, int y, bool ownedmenu, bool cancel)
		{
			Assert.Equal(cancel, CursorPopupForm.ShouldCancelOutsideClick(new Rectangle(100, 100, 100, 100), new Point(x, y), ownedmenu));
		}

		[Theory]
		[InlineData(500, 300, "below")]
		[InlineData(500, 800, "above")]
		[InlineData(500, 500, "centered")]
		[InlineData(10, 300, "below")]
		[InlineData(990, 800, "above")]
		public void VisualPopupClearsTheCrosshairBelowThenAboveElseCentersOnIt(int x, int y, string expected)
		{
			int clearance = CursorPopupForm.CrosshairClearance;
			Rectangle screen = new Rectangle(0, 0, 1000, 1000);
			Size size = new Size(300, 1000 / 2 - clearance + 1);
			Point center = new Point(x, y);
			Rectangle bounds = new Rectangle(CursorPopupForm.VisualLocation(center, size, screen), size);
			Assert.True(screen.Contains(bounds));
			string actual = bounds.Top >= center.Y + clearance ? "below" : bounds.Bottom <= center.Y - clearance ? "above" : "centered";
			Assert.Equal(expected, actual);
			if(actual == "below") Assert.Equal(center.Y + clearance, bounds.Top);
			if(actual == "above") Assert.Equal(center.Y - clearance, bounds.Bottom);
			if(bounds.Left > screen.Left && bounds.Right < screen.Right) Assert.Equal(center.X, bounds.Left + size.Width / 2);
		}

		private sealed class HeadlessMenu : ContextMenuStrip
		{
			internal int Disposals;
			protected override void SetVisibleCore(bool value) { }
			protected override void Dispose(bool disposing) { if(disposing) Disposals++; }
		}

		[Fact]
		public void OwnedMenuLookupDoesNotCreateHandlesOrExemptAnUnopenedMenu()
		{
			var view = Empty<TextureHistoryView>();
			Assert.False(view.OwnsContextMenuInput(new IntPtr(123)));
			var menu = Empty<HeadlessMenu>();
			SetField(view, "contextmenu", menu);
			Assert.False(menu.IsHandleCreated);
			Assert.False(view.OwnsContextMenuInput(new IntPtr(123)));
			Assert.False(view.OwnsContextMenuInput(IntPtr.Zero));
			Assert.False(menu.IsHandleCreated);
		}

		[Fact]
		public void ClosingOwnedMenuClearsItAndRepeatedCloseIsHarmless()
		{
			var view = Empty<TextureHistoryView>();
			var menu = Empty<HeadlessMenu>();
			SetField(view, "contextmenu", menu);
			view.CloseContextMenu();
			Assert.Null(typeof(TextureHistoryView).GetField("contextmenu", Methods).GetValue(view));
			Assert.Equal(1, menu.Disposals);
			view.CloseContextMenu();
			Assert.Equal(1, menu.Disposals);
		}

		[Fact]
		public void LateClosedNotificationCannotClearTheReplacementOwnedMenu()
		{
			var view = Empty<TextureHistoryView>();
			var old = Empty<HeadlessMenu>();
			var current = Empty<HeadlessMenu>();
			SetField(view, "contextmenu", current);
			typeof(TextureHistoryView).GetMethod("EntryMenuClosed", Methods).Invoke(view,
				new object[] { old, new ToolStripDropDownClosedEventArgs(ToolStripDropDownCloseReason.CloseCalled) });
			Assert.Same(current, typeof(TextureHistoryView).GetField("contextmenu", Methods).GetValue(view));
			Assert.Equal(1, old.Disposals);
			Assert.Equal(0, current.Disposals);
			view.CloseContextMenu();
			Assert.Equal(1, current.Disposals);
		}

		[Fact]
		public void OwnedMenuGuardRunsBeforeCancelAndCleanupPrecedesPopupCloseOrRebind()
		{
			var filter = Calls(typeof(CursorPopupForm).GetMethod("PreFilterMessage", Methods));
			Assert.True(Offset(filter, "OwnsInput") < Offset(filter, "ShouldCancelOutsideClick"));
			Assert.True(Offset(filter, "ShouldCancelOutsideClick") < Offset(filter, "Cancel"));
			var closed = Calls(typeof(CursorPopupForm).GetMethod("OnFormClosed", Methods));
			Assert.True(Offset(closed, "OnPopupClosed") < Offset(closed, "RemoveMessageFilter"));
			Assert.True(Offset(closed, "RemoveMessageFilter") < Offset(closed, "OnFormClosed"));
			Type popup = typeof(BuilderPlug).Assembly.GetType("CodeImp.DoomBuilder.BuilderModes.TexturePaletteForm");
			Assert.Equal(popup.BaseType, typeof(CursorPopupForm));
			Assert.True(Calls(popup.GetMethod("OwnsInput", Methods)).Any(call => call.Value.Name == "OwnsContextMenuInput"));
			Assert.True(Calls(popup.GetMethod("OnPopupClosed", Methods)).Any(call => call.Value.Name == "CloseContextMenu"));
			var entries = Calls(typeof(TextureHistoryView).GetMethod("SetEntries", Methods));
			Assert.True(Offset(entries, "CloseContextMenu") < Offset(entries, "remove_Changed"));
			var dispose = Calls(typeof(TextureHistoryView).GetMethod("Dispose", Methods, null, new[] { typeof(bool) }, null));
			Assert.True(Offset(dispose, "CloseContextMenu") < Offset(dispose, "Dispose"));
			var lookup = Calls(typeof(TextureHistoryView).GetMethod("OwnsContextMenuInput", Methods));
			Assert.True(Offset(lookup, "get_IsHandleCreated") < Offset(lookup, "FromHandle"));
			Assert.True(Offset(lookup, "get_IsHandleCreated") < Offset(lookup, "FromChildHandle"));
			Assert.False(lookup.Any(call => call.Value.Name == "get_Handle"));
		}

		[Fact]
		public void MenuCommandsCaptureTheirOwnerNamesAndKindsInsteadOfTheRebindableView()
		{
			var calls = Calls(typeof(TextureHistoryView).GetMethod("ShowEntryMenu", Methods));
			Type closure = calls.Single(call => call.Value is ConstructorInfo && call.Value.DeclaringType.DeclaringType == typeof(TextureHistoryView)).Value.DeclaringType;
			var fields = closure.GetFields(Methods);
			Assert.True(fields.Any(field => field.FieldType == typeof(TextureHistory)));
			Assert.True(fields.Any(field => field.FieldType == typeof(TextureFavorites)));
			Assert.True(fields.Any(field => field.FieldType == typeof(TextureHistoryKind)));
			Assert.True(fields.Any(field => field.FieldType == typeof(string)));
			Assert.False(fields.Any(field => field.FieldType == typeof(TextureHistoryView)));
			Assert.True(Offset(calls, "CloseContextMenu") < calls.First(call => call.Value is ConstructorInfo && call.Value.DeclaringType == typeof(ContextMenuStrip)).Key);
		}

		[Theory]
		[InlineData(typeof(LinedefEditForm))]
		[InlineData(typeof(LinedefEditFormUDMF))]
		[InlineData(typeof(SectorEditForm))]
		[InlineData(typeof(SectorEditFormUDMF))]
		public void OnlySuccessfulEditFormApplyRecordsTextureUse(Type form)
		{
			Assert.True(Calls(form.GetMethod("apply_Click", Methods)).Any(call => call.Value.Name == "RecordTextureUse"));
			Assert.False(Calls(form.GetMethod("cancel_Click", Methods)).Any(call => call.Value.Name == "RecordTextureUse"));
			Assert.False(Calls(form.GetMethod("Setup", Methods)).Any(call => call.Value.Name == "RecordTextureUse"));
		}

		private sealed class ClickPanel : ImageSelectorPanel
		{
			internal void Down(MouseButtons button, int x) { OnMouseDown(new MouseEventArgs(button, 1, x, 5, 0)); }
			internal void Up(MouseButtons button, int x) { OnMouseUp(new MouseEventArgs(button, 1, x, 5, 0)); }
		}

		[Fact]
		public void ItemClickRequiresMatchingDownAndUpOnTheSameItemAndButton()
		{
			// Exercise the real input handlers without constructing a window or opening a display.
			ClickPanel panel = (ClickPanel)RuntimeHelpers.GetUninitializedObject(typeof(ClickPanel));
			GC.SuppressFinalize(panel);
			var scroll = (VScrollBar)RuntimeHelpers.GetUninitializedObject(typeof(VScrollBar));
			GC.SuppressFinalize(scroll);
			ImageBrowserItem first = (ImageBrowserItem)RuntimeHelpers.GetUninitializedObject(typeof(ImageBrowserItem));
			ImageBrowserItem second = (ImageBrowserItem)RuntimeHelpers.GetUninitializedObject(typeof(ImageBrowserItem));
			SetPanel(panel, "scrollbar", scroll);
			SetPanel(panel, "items", new List<ImageBrowserItem> { first, second });
			SetPanel(panel, "rectangles", new List<Rectangle> { new Rectangle(2, 2, 40, 40), new Rectangle(52, 2, 40, 40) });
			int clicks = 0;
			panel.ItemClicked += (item, e) => clicks++;
			panel.Up(MouseButtons.Left, 5);
			Assert.Equal(0, clicks);
			panel.Down(MouseButtons.Left, 5);
			panel.Up(MouseButtons.Left, 55);
			Assert.Equal(0, clicks);
			panel.Down(MouseButtons.Right, 5);
			panel.Up(MouseButtons.Left, 5);
			Assert.Equal(0, clicks);
			panel.Down(MouseButtons.Left, 5);
			panel.Up(MouseButtons.Left, 5);
			Assert.Equal(1, clicks);
			panel.Up(MouseButtons.Left, 5);
			Assert.Equal(1, clicks);
			panel.Down(MouseButtons.Right, 55);
			panel.Up(MouseButtons.Right, 55);
			Assert.Equal(2, clicks);
		}

		private static void SetPanel(object panel, string field, object value)
		{
			typeof(ImageSelectorPanel).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(panel, value);
		}

		private static int Offset(List<KeyValuePair<int, MethodBase>> calls, string name)
		{
			return calls.First(call => call.Value.Name == name).Key;
		}

		private static bool InFinally(MethodInfo method, int offset)
		{
			return method.GetMethodBody().ExceptionHandlingClauses.Any(clause => clause.Flags == ExceptionHandlingClauseOptions.Finally
				&& offset >= clause.HandlerOffset && offset < clause.HandlerOffset + clause.HandlerLength);
		}

		internal static List<KeyValuePair<int, MethodBase>> Calls(MethodBase method)
		{
			var opcodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
				.Where(field => field.FieldType == typeof(OpCode)).Select(field => (OpCode)field.GetValue(null)).ToDictionary(op => op.Value);
			var result = new List<KeyValuePair<int, MethodBase>>();
			byte[] code = method.GetMethodBody().GetILAsByteArray();
			// .NET needs the generic context to resolve a token inside a generic method; Mono doesn't
			Type[] typeargs = (method.DeclaringType != null && method.DeclaringType.IsGenericType) ? method.DeclaringType.GetGenericArguments() : null;
			Type[] methodargs = method.IsGenericMethod ? method.GetGenericArguments() : null;
			for(int i = 0; i < code.Length;)
			{
				int offset = i;
				short value = code[i++];
				if(value == 0xFE) value = (short)(0xFE00 | code[i++]);
				OpCode opcode = opcodes[value];
				if(opcode.OperandType == OperandType.InlineMethod)
					result.Add(new KeyValuePair<int, MethodBase>(offset, method.Module.ResolveMethod(BitConverter.ToInt32(code, i), typeargs, methodargs)));
				switch(opcode.OperandType)
				{
					case OperandType.InlineNone: break;
					case OperandType.ShortInlineBrTarget: case OperandType.ShortInlineI: case OperandType.ShortInlineVar: i++; break;
					case OperandType.InlineVar: i += 2; break;
					case OperandType.InlineI8: case OperandType.InlineR: i += 8; break;
					case OperandType.InlineSwitch: i += 4 + 4 * BitConverter.ToInt32(code, i); break;
					default: i += 4; break;
				}
			}
			return result;
		}
	}
}
