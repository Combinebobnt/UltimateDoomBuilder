using System;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Windows;

namespace Builder.Tests
{
	// Mono builds a file dialog's whole form when the dialog is constructed and never frees it, so a form or panel
	// that holds one leaks its windows on every open; these make theirs per use
	public class HeldFileDialogTests
	{
		[Theory]
		[InlineData(typeof(ConfigForm))]
		[InlineData(typeof(ScriptEditorPanel))]
		public void HoldsNoFileDialog(Type type)
		{
			FieldInfo[] held = type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
				.Where(f => typeof(CommonDialog).IsAssignableFrom(f.FieldType) && f.FieldType != typeof(FolderBrowserDialog)).ToArray();
			Assert.Empty(held.Select(f => f.Name));
		}
	}

	[Collection("WindowsUI")]
	public class ImageSelectorPanelLifetimeTests
	{
		// Its tooltip has no container; left undisposed, Mono kept its window for every closed browser
		[Fact]
		public void DisposeFreesTooltip()
		{
			ImageSelectorPanel panel = new ImageSelectorPanel();
			ToolTip tip = (ToolTip)typeof(ImageSelectorPanel).GetField("tooltip", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(panel);
			bool disposed = false;
			tip.Disposed += (s, e) => disposed = true;
			panel.Dispose();
			Assert.True(disposed);
		}
	}
}
