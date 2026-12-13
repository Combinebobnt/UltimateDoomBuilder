#region ================== Namespaces

using System;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// Simplify Geometry: options, the exact counts, then Apply or Select
	internal sealed class SimplifyGeometryForm : Form
	{
		#region ================== Variables

		private readonly MapSet map;
		private readonly SimplifyScope selectionscope;
		private readonly SimplifyOptions options;
		private readonly RadioButton selectionradio;
		private readonly CheckBox verticescheck;
		private readonly CheckBox sectorscheck;
		private readonly CheckBox alignedcheck;
		private readonly NumericUpDown maxlength;
		private readonly Label resultlabel;
		private readonly Button selectbutton;
		private readonly Button applybutton;
		private readonly Func<SimplifyPlan, bool> canselect;

		#endregion

		#region ================== Properties

		// The plan for the options as the form closed
		internal SimplifyPlan Plan { get; private set; }

		// Closed with Select rather than Apply
		internal bool SelectRequested { get; private set; }

		#endregion

		#region ================== Constructor

		// selectionscope: null when nothing is selected. canselect: whether Select has anything to show in the current mode. options is updated in place with the user's choices.
		internal SimplifyGeometryForm(MapSet map, SimplifyScope selectionscope, SimplifyOptions options, Func<SimplifyPlan, bool> canselect)
		{
			this.map = map;
			this.selectionscope = selectionscope;
			this.options = options;
			this.canselect = canselect;

			Text = "Simplify Geometry";
			HelpRequested += (s, e) => { General.ShowHelp("gzdb/features/general/simplify_geometry.html"); e.Handled = true; };
			FormBorderStyle = FormBorderStyle.FixedDialog;
			MaximizeBox = false;
			MinimizeBox = false;
			ShowInTaskbar = false;
			StartPosition = FormStartPosition.CenterParent;
			ClientSize = new Size(440, 260);

			int y = 12;
			Controls.Add(new Label { Text = "Work on:", Location = new Point(12, y + 3), AutoSize = true });
			// Fixed sizes: Mono's AutoSize radio is wider than its text
			selectionradio = new RadioButton { Text = "Selection", Location = new Point(100, y), Size = new Size(110, 24), Enabled = selectionscope != null, Checked = selectionscope != null };
			RadioButton wholeradio = new RadioButton { Text = "Whole map", Location = new Point(214, y), Size = new Size(130, 24), Checked = selectionscope == null };
			y += 34;

			verticescheck = new CheckBox { Text = "Dissolve vertices on straight lines", Location = new Point(12, y), Size = new Size(416, 24), Checked = options.Vertices };
			y += 28;
			sectorscheck = new CheckBox { Text = "Join identical adjacent sectors", Location = new Point(12, y), Size = new Size(416, 24), Checked = options.Sectors };
			y += 28;
			alignedcheck = new CheckBox { Text = "Keep vertices where texture offsets do not line up", Location = new Point(12, y), Size = new Size(416, 24), Checked = options.RequireAlignedOffsets };
			y += 34;

			Controls.Add(new Label { Text = "Longest line to make (0 = no limit):", Location = new Point(12, y + 3), AutoSize = true });
			maxlength = new NumericUpDown { Location = new Point(300, y), Width = 90, Minimum = 0, Maximum = 65536, Value = (decimal)Math.Max(0, Math.Min(65536, options.MaxLineLength)) };
			y += 40;

			resultlabel = new Label { Location = new Point(12, y), Size = new Size(416, 40) };

			selectbutton = new Button { Text = "Select", Location = new Point(12, 224), Width = 75 };
			applybutton = new Button { Text = "Apply", Location = new Point(272, 224), Width = 75 };
			Button cancel = new Button { Text = "Cancel", Location = new Point(353, 224), Width = 75, DialogResult = DialogResult.Cancel };
			AcceptButton = applybutton;
			CancelButton = cancel;

			Controls.AddRange(new Control[] { selectionradio, wholeradio, verticescheck, sectorscheck, alignedcheck, maxlength, resultlabel, selectbutton, applybutton, cancel });

			EventHandler changed = delegate { UpdatePlan(); };
			selectionradio.CheckedChanged += changed;
			verticescheck.CheckedChanged += changed;
			sectorscheck.CheckedChanged += changed;
			alignedcheck.CheckedChanged += changed;
			maxlength.ValueChanged += changed;
			selectbutton.Click += delegate { Finish(true); };
			applybutton.Click += delegate { Finish(false); };

			UpdatePlan();
		}

		#endregion

		#region ================== Methods

		private void UpdatePlan()
		{
			options.Vertices = verticescheck.Checked;
			options.Sectors = sectorscheck.Checked;
			options.RequireAlignedOffsets = alignedcheck.Checked;
			options.MaxLineLength = (double)maxlength.Value;
			alignedcheck.Enabled = verticescheck.Checked;
			maxlength.Enabled = verticescheck.Checked;

			SimplifyScope scope = selectionradio.Checked ? selectionscope : null;
			Plan = GeometrySimplifier.Analyze(map, scope, options);
			resultlabel.Text = "Removes " + Plan.RemovedVertices + " vertices, " + Plan.RemovedLinedefs + " linedefs, "
				+ Plan.RemovedSidedefs + " sidedefs, " + Plan.RemovedSectors + " sectors.";
			selectbutton.Enabled = canselect(Plan);
			applybutton.Enabled = !Plan.IsEmpty;
		}

		private void Finish(bool select)
		{
			SelectRequested = select;
			DialogResult = DialogResult.OK;
			Close();
		}

		#endregion
	}
}
