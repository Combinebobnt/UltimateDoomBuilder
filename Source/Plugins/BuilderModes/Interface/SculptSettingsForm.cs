#region ================== Namespaces

using System;
using System.Drawing;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// Visual > Sculpt Terrain > Brush Settings...
	internal sealed class SculptSettingsForm : Form
	{
		private readonly ComboBox mode;
		private readonly NumericUpDown radius;
		private readonly NumericUpDown speed;
		private readonly ComboBox falloff;
		private readonly CheckBox keepedges;

		// The settings chosen, once the form closed with OK
		internal SculptSettings Result { get; private set; }

		internal SculptSettingsForm(SculptSettings current)
		{
			Text = "Terrain Brush Settings";
			HelpRequested += (s, e) => { General.ShowHelp("e_visual.html"); e.Handled = true; };
			FormBorderStyle = FormBorderStyle.FixedDialog;
			MaximizeBox = false;
			MinimizeBox = false;
			ShowInTaskbar = false;
			StartPosition = FormStartPosition.CenterParent;
			ClientSize = new Size(300, 200);

			int y = 12;
			mode = Combo("Mode:", y, Enum.GetNames(typeof(SculptMode)), (int)current.Mode);
			y += 30;
			radius = Number("Radius:", y, SculptSettings.MIN_RADIUS, SculptSettings.MAX_RADIUS, current.Radius, "map units");
			y += 30;
			speed = Number("Speed:", y, SculptSettings.MIN_SPEED, SculptSettings.MAX_SPEED, current.Speed, "units per second");
			y += 30;
			falloff = Combo("Falloff:", y, Enum.GetNames(typeof(SculptFalloff)), (int)current.Falloff);
			y += 30;
			keepedges = new CheckBox { Text = "Keep edges fixed", Location = new Point(12, y), Size = new Size(270, 24), Checked = current.KeepEdges };
			Controls.Add(keepedges);

			Button ok = new Button { Text = "OK", Location = new Point(132, 164), Width = 75, DialogResult = DialogResult.OK };
			Button cancel = new Button { Text = "Cancel", Location = new Point(213, 164), Width = 75, DialogResult = DialogResult.Cancel };
			AcceptButton = ok;
			CancelButton = cancel;
			Controls.Add(ok);
			Controls.Add(cancel);

			ok.Click += delegate
			{
				Result = new SculptSettings
				{
					Mode = (SculptMode)mode.SelectedIndex,
					Radius = SculptSettings.ClampRadius((double)radius.Value),
					Speed = SculptSettings.ClampSpeed((double)speed.Value),
					Falloff = (SculptFalloff)falloff.SelectedIndex,
					KeepEdges = keepedges.Checked,
				};
			};
		}

		private ComboBox Combo(string label, int y, string[] items, int selected)
		{
			Controls.Add(new Label { Text = label, Location = new Point(12, y + 3), AutoSize = true });
			ComboBox box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(90, y), Width = 120 };
			box.Items.AddRange(items);
			box.SelectedIndex = Math.Max(0, Math.Min(items.Length - 1, selected));
			Controls.Add(box);
			return box;
		}

		private NumericUpDown Number(string label, int y, double min, double max, double value, string unit)
		{
			Controls.Add(new Label { Text = label, Location = new Point(12, y + 3), AutoSize = true });
			NumericUpDown box = new NumericUpDown { Location = new Point(90, y), Width = 80, Minimum = (decimal)min, Maximum = (decimal)max };
			box.Value = (decimal)Math.Max(min, Math.Min(max, Math.Round(value)));
			Controls.Add(box);
			Controls.Add(new Label { Text = unit, Location = new Point(176, y + 3), AutoSize = true });
			return box;
		}
	}
}
