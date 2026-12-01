#if MONO_WINFORMS
using System.ComponentModel;
using System.Reflection;
using System.Windows.Forms;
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

		// Dropped by the same regeneration: double-clicking an error row did nothing
		[Fact]
		public void ErrorListRowActivationIsWired()
		{
			using(ScriptEditorPanel panel = new ScriptEditorPanel())
			{
				ListView errorlist = (ListView)typeof(ScriptEditorPanel).GetField("errorlist", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(panel);
				object key = typeof(ListView).GetField("ItemActivateEvent", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
				EventHandlerList events = (EventHandlerList)typeof(System.ComponentModel.Component).GetProperty("Events", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(errorlist);
				Delegate handler = events[key];
				Assert.NotNull(handler);
				Assert.Equal("errorlist_ItemActivate", handler.Method.Name);
			}
		}
	}
}
#endif
