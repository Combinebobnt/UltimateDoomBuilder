using System.Reflection;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Macros;

namespace Builder.Tests
{
	public class ThingTypePaletteTests
	{
		private const BindingFlags Methods = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
		private static readonly Type Palette = typeof(BuilderPlug).Assembly.GetType("CodeImp.DoomBuilder.BuilderModes.ThingTypePalette");
		private static readonly string[] Edits = { "Retype", "RetypeThings", "InsertThingOfType", "CreateUndo", "CreateThing", "InsertThing", "PreAction", "ClearSelection" };

		private static int Offset(List<KeyValuePair<int, MethodBase>> calls, string name)
		{
			return calls.First(call => call.Value.Name == name).Key;
		}

		// A macro must not open a ring
		[Fact]
		public void PaletteActionIsNotRecorded()
		{
			Assert.Contains("buildermodes_thingtypepalette", MacroRecording.NotRecordable);
			Assert.Contains("buildermodes_thingtypepalette", RadialMenuTests.ActionNames(typeof(BuilderPlug).Assembly));
		}

		// The pick can come after the action returned and the pointer moved: targets are read before the ring opens,
		// and the action itself edits nothing, so a cancelled ring leaves the map and selection alone
		[Theory]
		[InlineData("CodeImp.DoomBuilder.BuilderModes.ThingsMode", "GetSelectedThings")]
		[InlineData("CodeImp.DoomBuilder.BuilderModes.BaseVisualMode", "PickTargetUnlocked")]
		[InlineData("CodeImp.DoomBuilder.BuilderModes.BaseVisualMode", "GetHitPosition")]
		public void ActionCapturesItsTargetBeforeTheRingAndEditsOnlyInTheCallback(string typename, string capture)
		{
			Type mode = typeof(BuilderPlug).Assembly.GetType(typename);
			MethodInfo action = mode.GetMethod("ShowThingTypePalette", Methods);
			var calls = TexturePaletteTests.Calls(action);
			Assert.True(Offset(calls, capture) < Offset(calls, "Show"));
			Assert.DoesNotContain(calls, call => Edits.Contains(call.Value.Name));

			// The callback is a compiler-made lambda: it checks the mode is still this one before it edits
			IEnumerable<MethodInfo> lambdas = mode.GetNestedTypes(BindingFlags.NonPublic).SelectMany(t => t.GetMethods(Methods))
				.Where(m => m.Name.Contains("ShowThingTypePalette") && m.GetMethodBody() != null);
			MethodInfo callback = lambdas.Single(m => TexturePaletteTests.Calls(m).Any(call => call.Value.Name == "InsertThingOfType"));
			var callbackcalls = TexturePaletteTests.Calls(callback);
			Assert.True(Offset(callbackcalls, "get_Mode") < Offset(callbackcalls, "InsertThingOfType"));
			Assert.True(Offset(callbackcalls, "get_Mode") < callbackcalls.First(call => call.Value.Name.StartsWith("Retype")).Key);
		}

		// The ring's pick was the edit: an insert through the palette never opens the edit dialog
		[Theory]
		[InlineData("CodeImp.DoomBuilder.BuilderModes.ThingsMode")]
		[InlineData("CodeImp.DoomBuilder.BuilderModes.BaseVisualMode")]
		public void PaletteInsertOpensNoEditDialog(string typename)
		{
			MethodInfo insert = typeof(BuilderPlug).Assembly.GetType(typename).GetMethod("InsertThingOfType", Methods);
			var calls = TexturePaletteTests.Calls(insert);
			Assert.DoesNotContain(calls, call => call.Value.Name == "ShowEditThings");
			Assert.True(Offset(calls, "CreateUndo") < Offset(calls, "WithdrawUndo"));
		}

		// A retype keeps the selection, so without its own level the next grouped action would merge into its undo
		[Fact]
		public void VisualRetypeAndInsertNeverShareAnUndoLevelWithTheNextAction()
		{
			Type mode = typeof(BuilderPlug).Assembly.GetType("CodeImp.DoomBuilder.BuilderModes.BaseVisualMode");
			var retype = TexturePaletteTests.Calls(mode.GetMethod("RetypeThings", Methods));
			Assert.True(Offset(retype, "PreActionForTool") < Offset(retype, "Retype"));
			var insert = TexturePaletteTests.Calls(mode.GetMethod("InsertThingOfType", Methods));
			Assert.True(Offset(insert, "PreActionForTool") < Offset(insert, "CreateUndo"));
		}

		// A chosen type becomes the history's head and the default insert type before it is applied
		[Fact]
		public void ChosenTypeIsRecordedAndMadeTheDefaultBeforeItIsApplied()
		{
			var calls = TexturePaletteTests.Calls(Palette.GetMethod("Chosen", Methods));
			Assert.True(Offset(calls, "Record") < Offset(calls, "Invoke"));
			Assert.True(Offset(calls, "set_DefaultThingType") < Offset(calls, "Invoke"));
			// Cancel of the browser must not count as picking the type it started on
			var browse = TexturePaletteTests.Calls(Palette.GetMethod("Browse", Methods));
			Assert.Contains(browse, call => call.Value.Name == "TryBrowseThingType");
			Assert.DoesNotContain(browse, call => call.Value.Name == "BrowseThingType");
		}
	}
}
