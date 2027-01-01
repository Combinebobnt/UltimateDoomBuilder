using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Windows;

namespace Builder.Tests
{
	// Mono gave every leaf a drop-down window when the menu walkers read its DropDownItems; Reload Resources then
	// left one per Mode menu item behind on each reload
	[Collection("WindowsUI")]
	public class MenuWalkerTests
	{
		private const BindingFlags Statics = BindingFlags.Static | BindingFlags.NonPublic;

		// The item's drop-down if one was made (Mono's drop_down, .NET's dropDown), without making one
		private static ToolStripDropDown MadeDropDown(ToolStripDropDownItem item)
		{
			FieldInfo field = typeof(ToolStripDropDownItem).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
				.First(f => f.FieldType == typeof(ToolStripDropDown));
			return (ToolStripDropDown)field.GetValue(item);
		}

		[Theory]
		[InlineData("ApplyShortcutKeys")]
		[InlineData("RenameTagsToFullActions")]
		public void WalkerMakesNoLeafWindow(string walker)
		{
			ToolStripMenuItem leaf = new ToolStripMenuItem("leaf");
			ToolStripMenuItem sub = new ToolStripMenuItem("sub", null, leaf);
			ToolStripMenuItem top = new ToolStripMenuItem("top", null, sub);
			MethodInfo method = typeof(MainForm).GetMethod(walker, Statics);
			object[] args = method.GetParameters().Length == 1 ? new object[] { new[] { top } } : new object[] { new[] { top }, null };
			try
			{
				method.Invoke(null, args);
				ToolStripDropDown made = MadeDropDown(leaf);
				Assert.True(made == null || !made.IsHandleCreated, "leaf drop-down window made");
				Assert.Same(leaf, sub.DropDownItems[0]);

				// The walkers still go into a submenu: only the leaf is skipped
				MethodInfo hassub = typeof(MainForm).GetMethod("HasSubItems", Statics);
				Assert.True((bool)hassub.Invoke(null, new object[] { sub }), "submenu skipped");
				Assert.False((bool)hassub.Invoke(null, new object[] { leaf }), "leaf walked");
			}
			finally
			{
				top.Dispose();
				sub.Dispose();
				leaf.Dispose();
			}
		}
	}
}
