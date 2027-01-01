#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// A sector surface to give a baked flat
	internal sealed class BakeAlignedFlatTarget
	{
		internal Sector Sector;
		internal bool Floor;
		internal string Flat { get { return Floor ? Sector.FloorTexture : Sector.CeilTexture; } }
	}

	// Bake Aligned Flat: a shifted, quarter-turned or mirrored copy of each target's flat, written to the generated pack
	internal sealed class BakeAlignedFlatForm : Form
	{
		#region ================== Constants

		private const int TILE = 128;

		#endregion

		#region ================== Variables

		private readonly List<BakeAlignedFlatTarget> targets;
		private readonly RadioButton floorradio;
		private readonly RadioButton ceilingradio;
		private readonly NumericUpDown offsetx;
		private readonly NumericUpDown offsety;
		private readonly ComboBox rotation;
		private readonly CheckBox mirrorx;
		private readonly CheckBox mirrory;
		private readonly PictureBox preview;
		private readonly TextBox namebox;
		private readonly Label autoname;
		private readonly Label packlabel;
		private readonly Label messagelabel;
		private readonly Button okbutton;
		private Bitmap tile;
		private string packpath;
		private bool packchosen;

		#endregion

		#region ================== Properties

		// The baked flat name per target, once the form closed with OK
		internal Dictionary<BakeAlignedFlatTarget, string> Results { get; private set; }
		// The bake's TERRAIN status, leading space included; a warning when a mapping wasn't carried
		internal string TerrainNote { get; private set; }
		internal bool TerrainWarning { get; private set; }

		#endregion

		#region ================== Constructor

		// surfacechoice: the targets' Floor comes from the Floor/Ceiling buttons (Sectors mode), else each keeps its own
		internal BakeAlignedFlatForm(List<BakeAlignedFlatTarget> targets, bool surfacechoice)
		{
			this.targets = targets;
			packpath = AlignedFlatBaker.PackPath;
			packchosen = AlignedFlatBaker.HasPack;

			Text = "Bake Aligned Flat";
			HelpRequested += (s, e) => { General.ShowHelp("gzdb/features/general/generated_textures.html"); e.Handled = true; };
			FormBorderStyle = FormBorderStyle.FixedDialog;
			MaximizeBox = false;
			MinimizeBox = false;
			ShowInTaskbar = false;
			StartPosition = FormStartPosition.CenterParent;
			ClientSize = new Size(560, 400);

			int y = 12;
			// Fixed sizes: Mono's AutoSize radio is wider than its text and covered the Ceiling button
			floorradio = new RadioButton { Text = "Floor", Location = new Point(12, y), Size = new Size(100, 24), Checked = !surfacechoice || targets[0].Floor, Enabled = surfacechoice };
			ceilingradio = new RadioButton { Text = "Ceiling", Location = new Point(116, y), Size = new Size(130, 24), Checked = surfacechoice && !targets[0].Floor, Enabled = surfacechoice };
			if(!surfacechoice)
			{
				int floors = targets.Count(t => t.Floor);
				floorradio.Text = floors + " floor(s)";
				ceilingradio.Text = (targets.Count - floors) + " ceiling(s)";
			}
			y += 30;

			offsetx = Number(Controls, "X offset:", 12, y);
			offsety = Number(Controls, "Y offset:", 12, y + 30);
			y += 60;

			Controls.Add(new Label { Text = "Rotation:", Location = new Point(12, y + 3), AutoSize = true });
			rotation = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(100, y), Width = 160 };
			rotation.Items.AddRange(new object[] { "0", "90 clockwise", "180", "270 clockwise" });
			rotation.SelectedIndex = 0;
			y += 30;

			mirrorx = new CheckBox { Text = "Mirror X", Location = new Point(12, y), AutoSize = true };
			mirrory = new CheckBox { Text = "Mirror Y", Location = new Point(100, y), AutoSize = true };
			y += 34;

			Controls.Add(new Label { Text = "Name:", Location = new Point(12, y + 3), AutoSize = true });
			namebox = new CodeImp.DoomBuilder.Controls.MenuSafeTextBox { Location = new Point(100, y), Width = 100, CharacterCasing = CharacterCasing.Upper, MaxLength = 8 };
			autoname = new Label { Location = new Point(100, y + 24), AutoSize = true, ForeColor = SystemColors.GrayText };
			y += 50;

			Controls.Add(new Label { Text = "Pack:", Location = new Point(12, y + 3), AutoSize = true });
			Button browse = new Button { Text = "Browse...", Location = new Point(200, y - 2), Width = 80, Enabled = !AlignedFlatBaker.HasPack };
			packlabel = new Label { Location = new Point(12, y + 26), Size = new Size(268, 44), AutoEllipsis = true };
			y += 74;

			preview = new PictureBox { Location = new Point(292, 12), Size = new Size(TILE * 2, TILE * 2), BorderStyle = BorderStyle.FixedSingle };
			messagelabel = new Label { Location = new Point(12, y), Size = new Size(536, 400 - y - 44) };

			okbutton = new Button { Text = "Bake", Location = new Point(392, 364), Width = 75 };
			Button cancel = new Button { Text = "Cancel", Location = new Point(473, 364), Width = 75, DialogResult = DialogResult.Cancel };
			AcceptButton = okbutton;
			CancelButton = cancel;

			Controls.AddRange(new Control[] { floorradio, ceilingradio, rotation, mirrorx, mirrory, namebox, autoname, browse, packlabel, preview, messagelabel, okbutton, cancel });

			EventHandler changed = delegate { UpdatePreview(); };
			floorradio.CheckedChanged += changed;
			offsetx.ValueChanged += changed;
			offsety.ValueChanged += changed;
			rotation.SelectedIndexChanged += changed;
			mirrorx.CheckedChanged += changed;
			mirrory.CheckedChanged += changed;
			preview.Paint += preview_Paint;
			browse.Click += browse_Click;
			okbutton.Click += okbutton_Click;
			FormClosed += delegate { if(tile != null) tile.Dispose(); };

			UpdatePreview();
		}

		private static NumericUpDown Number(Control.ControlCollection controls, string label, int x, int y)
		{
			controls.Add(new Label { Text = label, Location = new Point(x, y + 3), AutoSize = true });
			NumericUpDown box = new NumericUpDown { Location = new Point(x + 88, y), Width = 80, Minimum = -32768, Maximum = 32767 };
			controls.Add(box);
			return box;
		}

		#endregion

		#region ================== Help key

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

		#endregion

		#region ================== Methods

		// Shows the dialog for the targets and, after a bake, gives them their new flats in one undo step.
		// Returns false when nothing changed.
		internal static bool Run(List<BakeAlignedFlatTarget> targets, bool surfacechoice)
		{
			string reason = AlignedFlatBaker.UnavailableReason;
			if(reason != null)
			{
				General.Interface.DisplayStatus(StatusType.Warning, reason);
				return false;
			}
			targets = targets.Where(t => t.Sector != null && !t.Sector.IsDisposed).ToList();
			if(targets.Count == 0)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "This action requires a selection!");
				return false;
			}

			Dictionary<BakeAlignedFlatTarget, string> results;
			string terrainnote;
			bool terrainwarning;
			using(BakeAlignedFlatForm form = new BakeAlignedFlatForm(targets, surfacechoice))
			{
				if(form.ShowDialog(General.Interface) != DialogResult.OK) return false;
				results = form.Results;
				terrainnote = form.TerrainNote;
				terrainwarning = form.TerrainWarning;
			}
			Apply(results, "Bake aligned flat");
			General.Interface.DisplayStatus(terrainwarning ? StatusType.Warning : StatusType.Info,
				"Baked " + results.Values.Distinct().Count() + " aligned flat(s) for " + results.Count + " surface(s)." + terrainnote);
			return true;
		}

		// The sector change is its own undo step, made after the pack write so a failed write leaves none
		internal static void Apply(Dictionary<BakeAlignedFlatTarget, string> results, string description)
		{
			General.Map.UndoRedo.CreateUndo(description);
			foreach(KeyValuePair<BakeAlignedFlatTarget, string> pair in results)
			{
				if(pair.Key.Floor) pair.Key.Sector.SetFloorTexture(pair.Value);
				else pair.Key.Sector.SetCeilTexture(pair.Value);
				pair.Key.Sector.UpdateNeeded = true;
			}
			General.Map.Data.UpdateUsedTextures();
			General.Map.Map.Update();
			General.Map.IsChanged = true;
			General.Interface.RedrawDisplay();
			General.Interface.RefreshInfo();
		}

		private AlignedFlatRequest Request(BakeAlignedFlatTarget target)
		{
			return new AlignedFlatRequest
			{
				Flat = target.Flat,
				QuarterTurns = rotation.SelectedIndex,
				MirrorX = mirrorx.Checked,
				MirrorY = mirrory.Checked,
				PanX = (int)offsetx.Value,
				PanY = (int)offsety.Value,
			};
		}

		private void ApplySurface()
		{
			if(floorradio.Enabled) foreach(BakeAlignedFlatTarget target in targets) target.Floor = floorradio.Checked;
		}

		private void UpdatePreview()
		{
			ApplySurface();
			if(tile != null) tile.Dispose();
			string error;
			tile = AlignedFlatBaker.Preview(Request(targets[0]), packpath, out error);
			string proposed = tile == null ? null : AlignedFlatBaker.ProposedName(Request(targets[0]), packpath);
			autoname.Text = proposed == null ? string.Empty : "Blank: " + proposed;
			// A map has one pack, so Browse is disabled once it has one and the label says why
			packlabel.Text = string.IsNullOrEmpty(packpath) ? "(asked on Bake)"
				: AlignedFlatBaker.HasPack ? "This map's pack: " + packpath : packpath;

			List<string> lines = new List<string>();
			if(error != null) lines.Add(error);
			int flats = targets.Select(t => t.Flat).Distinct(StringComparer.OrdinalIgnoreCase).Count();
			if(flats > 1) lines.Add(targets.Count + " surfaces with " + flats + " different flats: each gets its own copy. The preview shows " + targets[0].Flat + ".");
			string note = AlignedFlatBaker.FormatNote;
			if(note != null) lines.Add(note);
			messagelabel.Text = string.Join(Environment.NewLine, lines);
			okbutton.Enabled = tile != null;
			preview.Invalidate();
		}

		#endregion

		#region ================== Events

		private void preview_Paint(object sender, PaintEventArgs e)
		{
			if(tile == null) return;
			e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
			e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
			float scale = (float)TILE / Math.Max(tile.Width, tile.Height);
			int w = (int)(tile.Width * scale), h = (int)(tile.Height * scale);
			for(int ty = 0; ty < 2; ty++)
				for(int tx = 0; tx < 2; tx++)
					e.Graphics.DrawImage(tile, new Rectangle(tx * w, ty * h, w, h));
		}

		private void browse_Click(object sender, EventArgs e)
		{
			string path = AlignedFlatBaker.ChoosePack(this, packpath);
			if(path == null) return;
			string refusal = AlignedFlatBaker.PackRefusal(path);
			if(refusal != null)
			{
				General.ShowWarningMessage(refusal, MessageBoxButtons.OK);
				return;
			}
			packpath = path;
			packchosen = true;
			UpdatePreview();
		}

		private void okbutton_Click(object sender, EventArgs e)
		{
			ApplySurface();
			if(!packchosen)
			{
				string path = AlignedFlatBaker.ChoosePack(this, packpath);
				if(path == null) return;
				string refusal = AlignedFlatBaker.PackRefusal(path);
				if(refusal != null)
				{
					UpdatePreviewAfterFailure(refusal);
					return;
				}
				packpath = path;
				packchosen = true;
			}

			List<AlignedFlatRequest> requests = new List<AlignedFlatRequest>();
			string name = namebox.Text.Trim();
			foreach(BakeAlignedFlatTarget target in targets)
			{
				AlignedFlatRequest request = Request(target);
				// A typed name fits one flat only; other flats get their own names
				if(name.Length > 0 && string.Equals(target.Flat, targets[0].Flat, StringComparison.OrdinalIgnoreCase)) request.Name = name;
				requests.Add(request);
			}

			// Equal surfaces share one request, so a typed name isn't claimed twice
			Dictionary<string, AlignedFlatRequest> unique = new Dictionary<string, AlignedFlatRequest>(StringComparer.OrdinalIgnoreCase);
			foreach(AlignedFlatRequest request in requests)
				if(!unique.ContainsKey(request.Flat)) unique[request.Flat] = request;

			string error;
			if(!AlignedFlatBaker.Bake(unique.Values.ToList(), packpath, out error))
			{
				UpdatePreviewAfterFailure(error);
				return;
			}

			Results = new Dictionary<BakeAlignedFlatTarget, string>();
			foreach(BakeAlignedFlatTarget target in targets) Results[target] = unique[target.Flat].Result;
			bool warning;
			TerrainNote = AlignedFlatBaker.TerrainSummary(unique.Values, out warning);
			TerrainWarning = warning;
			DialogResult = DialogResult.OK;
			Close();
		}

		private void UpdatePreviewAfterFailure(string error)
		{
			UpdatePreview();
			messagelabel.Text = error + Environment.NewLine + messagelabel.Text;
		}

		#endregion
	}
}
