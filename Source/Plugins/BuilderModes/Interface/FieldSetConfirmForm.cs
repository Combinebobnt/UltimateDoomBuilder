#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// Confirms a field set on found rows and, for a tag or TID set, whether its references follow
	internal class FieldSetConfirmForm : Form
	{
		#region ================== Variables

		private readonly Label messagelabel;
		private readonly CheckBox retargetcheck;
		private readonly Label noteslabel;
		private readonly Button skippedbutton;
		private readonly TextBox skippedbox;
		private readonly Button okbutton;
		private readonly Button cancelbutton;

		// A child's Visible reads false while the form isn't showing, so layout and Retarget use these
		private readonly bool hasretarget;
		private readonly bool hasnotes;
		private bool showskipped;

		#endregion

		#region ================== Properties

		public bool Retarget { get { return hasretarget && retargetcheck.Checked; } }

		#endregion

		#region ================== Constructor

		private FieldSetConfirmForm(string message, string settext, RetargetPlan plan, bool multivalue, string noretarget)
		{
			Text = "Find and Replace";
			HelpRequested += (s, e) => { General.ShowHelp("e_findreplace.html"); e.Handled = true; };
			FormBorderStyle = FormBorderStyle.FixedDialog;
			StartPosition = FormStartPosition.CenterParent;
			MaximizeBox = false;
			MinimizeBox = false;
			ShowIcon = false;
			ShowInTaskbar = false;
			ClientSize = new Size(420, 160);

			messagelabel = new Label { AutoSize = true, MaximumSize = new Size(396, 0), Location = new Point(12, 12), Text = message };
			Controls.Add(messagelabel);

			int retargets = (plan != null ? plan.RetargetCount : 0);
			List<string> skipped = new List<string>();
			if(plan != null)
			{
				foreach(RetargetEntry e in plan.Entries)
					if(e.Tier != RetargetTier.Exclusive) skipped.Add(e.Reference.Describe() + " on " + FindQueryFinder.TitleFor(e.Reference.Referrer) + ": " + e.Reason);
			}

			retargetcheck = new CheckBox { AutoSize = true, Checked = true, Location = new Point(12, 0) };
			retargetcheck.Text = "Retarget " + retargets + (retargets == 1 ? " reference" : " references") + " to the new value";
			hasretarget = (plan != null && !multivalue && noretarget == null && retargets > 0);
			retargetcheck.Visible = hasretarget;
			Controls.Add(retargetcheck);

			List<string> notes = new List<string>();
			if(plan != null)
			{
				if(noretarget != null) notes.Add(noretarget);
				else if(multivalue && plan.Entries.Count > 0) notes.Add("Retargeting needs a single new value, so " + plan.Entries.Count + (plan.Entries.Count == 1 ? " reference keeps" : " references keep") + " the old one.");
				else if(skipped.Count > 0) notes.Add(skipped.Count + (skipped.Count == 1 ? " reference is" : " references are") + " skipped: the old value is still used outside this change.");
				notes.Add("References in scripts aren't checked.");
			}
			noteslabel = new Label { AutoSize = true, MaximumSize = new Size(396, 0), Location = new Point(12, 0), Text = string.Join("\n", notes.ToArray()) };
			hasnotes = (notes.Count > 0);
			noteslabel.Visible = hasnotes;
			Controls.Add(noteslabel);

			skippedbutton = new Button { Size = new Size(110, 25), Text = "Show skipped", UseVisualStyleBackColor = true };
			skippedbutton.Visible = (!multivalue && skipped.Count > 0);
			skippedbutton.Click += skippedbutton_Click;
			Controls.Add(skippedbutton);

			skippedbox = new CodeImp.DoomBuilder.Controls.MenuSafeTextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Size = new Size(396, 110), Visible = false };
			skippedbox.Text = string.Join(Environment.NewLine, skipped.ToArray());
			Controls.Add(skippedbox);

			okbutton = new Button { Size = new Size(80, 25), Text = settext, DialogResult = DialogResult.OK, UseVisualStyleBackColor = true };
			cancelbutton = new Button { Size = new Size(80, 25), Text = "Cancel", DialogResult = DialogResult.Cancel, UseVisualStyleBackColor = true };
			Controls.Add(okbutton);
			Controls.Add(cancelbutton);
			AcceptButton = okbutton;
			CancelButton = cancelbutton;

			Arrange();
		}

		#endregion

		#region ================== Methods

		protected override void WndProc(ref Message m)
		{
			MonoHelpKey.NoteMessage(this, ref m);
			base.WndProc(ref m);
		}

		protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
		{
			if(MonoHelpKey.ShouldRaise(this, keyData)) OnHelpRequested(new HelpEventArgs(MousePosition));
			return base.ProcessCmdKey(ref msg, keyData);
		}

		// True to go ahead; retarget says whether the references follow
		public static bool Confirm(IWin32Window owner, string message, string settext, RetargetPlan plan, bool multivalue, string noretarget, out bool retarget)
		{
			using(FieldSetConfirmForm form = new FieldSetConfirmForm(message, settext, plan, multivalue, noretarget))
			{
				bool ok = (form.ShowDialog(owner) == DialogResult.OK);
				retarget = ok && form.Retarget;
				return ok;
			}
		}

		// Stacks the visible rows top-down by their real heights
		private void Arrange()
		{
			const int gap = 8;
			int y = messagelabel.Top + HeightOf(messagelabel) + gap;
			if(hasretarget) { retargetcheck.Top = y; y += HeightOf(retargetcheck) + gap; }
			if(hasnotes) { noteslabel.Top = y; y += HeightOf(noteslabel) + gap; }
			skippedbox.Visible = showskipped;
			if(showskipped) { skippedbox.Location = new Point(12, y); y = skippedbox.Bottom + gap; }

			y += 4;
			skippedbutton.Location = new Point(12, y);
			cancelbutton.Location = new Point(ClientSize.Width - 12 - cancelbutton.Width, y);
			okbutton.Location = new Point(cancelbutton.Left - 6 - okbutton.Width, y);
			ClientSize = new Size(ClientSize.Width, y + okbutton.Height + 12);
		}

		// AutoSize sizes a control only once it has a handle, so ask for the wrapped size directly
		private static int HeightOf(Control c)
		{
			return Math.Max(c.Height, c.GetPreferredSize(new Size(c.MaximumSize.Width > 0 ? c.MaximumSize.Width : 396, 0)).Height);
		}

		protected override void OnLoad(EventArgs e)
		{
			base.OnLoad(e);
			Arrange();
		}

		private void skippedbutton_Click(object sender, EventArgs e)
		{
			showskipped = !showskipped;
			skippedbutton.Text = (showskipped ? "Hide skipped" : "Show skipped");
			Arrange();
		}

		#endregion
	}
}
