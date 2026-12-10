using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Controls;

namespace Builder.Tests
{
	// The focusing click selects the whole name unless SelectAllOnClick is off, which texture name boxes use
	[Collection("WindowsUI")]
	public class AutoSelectTextboxTests
	{
		private static void FocusingClick(AutoSelectTextbox box, bool selectallonclick)
		{
			box.SelectAllOnClick = selectallonclick;
			box.Text = "BRICK01";
			box.Select(3, 0);
			MethodInfo down = typeof(Control).GetMethod("OnMouseDown", BindingFlags.Instance | BindingFlags.NonPublic);
			down.Invoke(box, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 10, 5, 0) });
		}

		private static void Check(bool selectallonclick)
		{
			using(Form form = new Form { ClientSize = new Size(200, 60), StartPosition = FormStartPosition.Manual })
			{
				AutoSelectTextbox box = new AutoSelectTextbox { Location = new Point(10, 10), Width = 100 };
				form.Controls.Add(box);
				form.Show();
				FocusingClick(box, selectallonclick);
				if(selectallonclick)
				{
					Assert.Equal(0, box.SelectionStart);
					Assert.Equal(box.Text.Length, box.SelectionLength);
				}
				else
				{
					// Mono moves the caret to the click inside OnMouseDown, Windows does it in WndProc
					Assert.Equal(0, box.SelectionLength);
				}
			}
		}

		[Fact]
		public void DefaultSelectsAllOnFocusingClick()
		{
			Assert.True(new AutoSelectTextbox().SelectAllOnClick);
			Check(true);
		}

		[Fact]
		public void OffLeavesCaretOnFocusingClick() { Check(false); }
	}
}
