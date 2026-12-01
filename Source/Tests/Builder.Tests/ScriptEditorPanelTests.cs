#if MONO_WINFORMS
using System.Reflection;
using CodeImp.DoomBuilder.Controls;

namespace Builder.Tests
{
	// Mono only: on Windows the panel builds the native Scintilla control
	[Collection("WindowsUI")]
	public class ScriptEditorPanelTests
	{
		// A designer regeneration once dropped this subscription, leaving every tab's close button dead
		[Fact]
		public void TabCloseButtonIsWired()
		{
			using(ScriptEditorPanel panel = new ScriptEditorPanel())
			{
				VSTabControl tabs = (VSTabControl)typeof(ScriptEditorPanel).GetField("tabs", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(panel);
				Delegate handler = (Delegate)typeof(VSTabControl).GetField("OnCloseTabClicked", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(tabs);
				Assert.NotNull(handler);
				Assert.Equal("tabs_OnCloseTabClicked", handler.Method.Name);
			}
		}
	}
}
#endif
