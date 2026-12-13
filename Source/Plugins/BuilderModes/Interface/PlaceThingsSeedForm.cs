using System;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Windows;

namespace CodeImp.DoomBuilder.BuilderModes
{
	// Asks for the Fill tool's seed; the toolbar strip has no room for the field
	internal class PlaceThingsSeedForm : DelayedForm
	{
		private readonly NumericUpDown seed;

		public int Value { get { return (int)seed.Value; } }

		public PlaceThingsSeedForm(int value)
		{
			Text = "Fill Seed";
			FormBorderStyle = FormBorderStyle.FixedDialog;
			MaximizeBox = false;
			MinimizeBox = false;
			ShowInTaskbar = false;
			StartPosition = FormStartPosition.CenterParent;
			AutoScaleMode = AutoScaleMode.Dpi;
			AutoScaleDimensions = new SizeF(96F, 96F);
			ClientSize = new Size(260, 92);

			Label label = new Label { Text = "Seed (0 to 2147483647):", AutoSize = true, Location = new Point(12, 15) };
			seed = new NumericUpDown { Minimum = 0, Maximum = int.MaxValue, Location = new Point(12, 34), Size = new Size(236, 20) };
			seed.Value = Math.Max(0, value);
			Button ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(92, 62), Size = new Size(75, 23) };
			Button cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(173, 62), Size = new Size(75, 23) };
			Controls.AddRange(new Control[] { label, seed, ok, cancel });
			AcceptButton = ok;
			CancelButton = cancel;
			Shown += delegate { seed.Select(0, seed.Text.Length); seed.Focus(); };
		}
	}
}
