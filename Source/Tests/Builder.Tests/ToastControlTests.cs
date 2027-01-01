using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Controls;

namespace Builder.Tests
{
	// A wrapped toast message keeps every line inside the toast, which Mono's AutoSize label alone doesn't give
	[Collection("WindowsUI")]
	public class ToastControlTests
	{
		private const string LONGTEXT = "Visual mode minimap FOLLOWS the camera Press 'Ctrl+F7' to cycle";
		private const string SHORTTEXT = "Visual mode minimap FOLLOWS";

		private static void CheckShown(string text, out int labelheight, out int fontheight, out int toastheight)
		{
			using(Form form = new Form { ClientSize = new Size(500, 200), StartPosition = FormStartPosition.Manual })
			{
				ToastControl toast = new ToastControl(ToastType.INFO, "Changed Visual mode minimap", text);
				form.Controls.Add(toast);
				form.Show();
				Application.DoEvents();

				Label label = (Label)toast.Controls["lbText"];
				Size pref = label.GetPreferredSize(new Size(label.MaximumSize.Width, 0));
				Assert.True(label.Height >= pref.Height, "label " + label.Height + " px, text needs " + pref.Height);
				Assert.True(label.Bottom <= toast.ClientSize.Height, "label bottom " + label.Bottom + ", toast " + toast.ClientSize.Height);
				labelheight = label.Height;
				fontheight = label.Font.Height;
				toastheight = toast.Height;
			}
		}

		[Fact]
		public void WrappedTextFitsInsideToast()
		{
			CheckShown(LONGTEXT, out int labelheight, out int fontheight, out _);
			Assert.True(labelheight > fontheight * 1.5, "label " + labelheight + " px for a " + fontheight + " px font");
		}

		[Fact]
		public void OneLineTextStaysOneLine()
		{
			CheckShown(SHORTTEXT, out int labelheight, out int fontheight, out int shortheight);
			Assert.True(labelheight < fontheight * 1.5, "label " + labelheight + " px for a " + fontheight + " px font");
			CheckShown(LONGTEXT, out _, out _, out int longheight);
			Assert.True(shortheight < longheight, "one-line toast " + shortheight + " px, wrapped " + longheight);
		}
	}
}
