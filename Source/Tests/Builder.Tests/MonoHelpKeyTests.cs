using System.Reflection;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Windows;

namespace Builder.Tests
{
	// Mono only: MonoHelpKey is off on Windows, where HelpRequested bubbles to the form natively
	[Collection("WindowsUI")]
	public class MonoHelpKeyTests
	{
		private const int WM_HELP = 0x53;

		private static void NoteHelp(Form form)
		{
			Message m = Message.Create(IntPtr.Zero, WM_HELP, IntPtr.Zero, IntPtr.Zero);
			MonoHelpKey.NoteMessage(form, ref m);
		}

		[Fact]
		public void RaisesOnPlainF1UnlessTheFormGotWmHelp()
		{
			if(!MonoHelpKey.Enabled) return;
			using(Form form = new Form())
			{
				Assert.True(MonoHelpKey.ShouldRaise(form, Keys.F1), "plain F1");
				Assert.True(MonoHelpKey.ShouldRaise(form, Keys.F1), "second plain F1");
				Assert.False(MonoHelpKey.ShouldRaise(form, Keys.F1 | Keys.Shift), "Shift+F1");
				Assert.False(MonoHelpKey.ShouldRaise(form, Keys.F2), "F2");

				NoteHelp(form);
				Assert.False(MonoHelpKey.ShouldRaise(form, Keys.F1), "F1 after the form's own WM_HELP");
				Assert.True(MonoHelpKey.ShouldRaise(form, Keys.F1), "next F1 after the dedupe");

				// Any key consumes the flag, so it can't swallow a later F1
				NoteHelp(form);
				Assert.False(MonoHelpKey.ShouldRaise(form, Keys.A), "other key");
				Assert.True(MonoHelpKey.ShouldRaise(form, Keys.F1), "F1 after a stale flag was cleared");

				Message other = Message.Create(IntPtr.Zero, 0x100, IntPtr.Zero, IntPtr.Zero);
				MonoHelpKey.NoteMessage(form, ref other);
				Assert.True(MonoHelpKey.ShouldRaise(form, Keys.F1), "F1 after a non-help message");
			}
		}

		[Fact]
		public void WmHelpOnOneFormDoesNotSuppressAnother()
		{
			if(!MonoHelpKey.Enabled) return;
			using(Form a = new Form())
			using(Form b = new Form())
			{
				NoteHelp(a);
				Assert.True(MonoHelpKey.ShouldRaise(b, Keys.F1), "form B");
				Assert.False(MonoHelpKey.ShouldRaise(a, Keys.F1), "form A");
			}
		}

		private sealed class KeyForm : Form
		{
			public int F1Keys;

			protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
			{
				if(keyData == Keys.F1) F1Keys++;
				return base.ProcessCmdKey(ref msg, keyData);
			}
		}

		// The helper relies on both: a fix in Mono would make it double-fire, a change in the
		// climb would make it never fire
		[Fact]
		public void MonoKeepsHelpOnTheChildAndClimbsCmdKeysToTheForm()
		{
			if(!MonoHelpKey.Enabled) return;
			using(KeyForm form = new KeyForm())
			{
				TextBox child = new TextBox();
				form.Controls.Add(child);
				int formhelp = 0, childhelp = 0;
				form.HelpRequested += (s, e) => formhelp++;
				child.HelpRequested += (s, e) => childhelp++;

				MethodInfo onhelp = typeof(Control).GetMethod("OnHelpRequested", BindingFlags.Instance | BindingFlags.NonPublic);
				onhelp.Invoke(child, new object[] { new HelpEventArgs(System.Drawing.Point.Empty) });
				Assert.Equal(1, childhelp);
				Assert.Equal(0, formhelp);

				MethodInfo cmdkey = typeof(TextBox).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic);
				Message msg = Message.Create(IntPtr.Zero, 0x100, new IntPtr((int)Keys.F1), IntPtr.Zero);
				cmdkey.Invoke(child, new object[] { msg, Keys.F1 });
				Assert.Equal(1, form.F1Keys);
			}
		}
	}
}
