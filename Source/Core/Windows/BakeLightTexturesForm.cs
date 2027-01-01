#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Compilers;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Tools > Bake Light into Textures: runs a ZDRay bake, turns it into light-baked composites in the generated
	// pack, shows a summary, and on Apply writes the pack and retextures the map in one undo step.
	internal sealed class BakeLightTexturesForm : Form
	{
		#region ================== Variables

		private readonly RadioButton wholemap, selection;
		private readonly CheckBox floors, ceilings, walls, lightspecials, glowingplanes, stretchedshaders, unlitsurfaces;
		private readonly ComboBox curve, qualitybox;

		// The quality list's entries; null is Quick. Bake Lightmaps can't run on the maps this form serves, so its settings can't be edited here
		private static readonly LightmapQualityPreset?[] QUALITY_PRESETS = { null, LightmapQualityPreset.Draft, LightmapQualityPreset.Normal, LightmapQualityPreset.Final };
		private const int PICKER_HEIGHT = 62; // the baker list and two lines of its notice, taken from the log box
		private readonly Label packlabel, status;
		private readonly Button packbutton, bake, apply, close;
		private readonly LightmapBakerPicker picker;
		private readonly ProgressBar progress;
		private readonly CodeImp.DoomBuilder.Controls.MenuSafeTextBox output;
		private readonly LightmapBakeRunner runner = new LightmapBakeRunner();
		private readonly ToolTip tips = new ToolTip();
		private readonly TabPage lightingpage;
		private readonly LightmapOptionRows lightingrows;
		private readonly LightmapLightingEdit lighting = new LightmapLightingEdit(LightmapBakePurpose.Textures);
		private readonly LightmapFeatureProbe probe;
		private readonly HashSet<int> selectedsectors, selectedlines;
		// Sectors the selection took in beside 3D floors
		private readonly int selectionextended;
		// A Doom- or Hexen-format map bakes for Zandronum's OpenGL renderer only: it raises sector levels, which software light dims with distance
		private readonly bool glonly = General.Map.LightBakeStore != null;

		private string packpath;
		private bool packchosen, busy, closerequested;
		private CancellationTokenSource cancel;
		private LightTextureBakeOptions options;
		private LightTextureBakePlan plan;
		private LightBakeWrite write;
		private GeneratedPack pack;
		private string bakeid;
		private string sourcehash;
		private int emissiveused = -1; // the EMITDEFS entries the map's textures use, counted once
		internal string Result { get; private set; }

		#endregion

		#region ================== Constructor

		internal BakeLightTexturesForm()
		{
			Text = "Bake Light into Textures";
			HelpRequested += (s, e) => { General.ShowHelp("gzdb/features/general/light_baked_textures.html"); e.Handled = true; };
			ShowInTaskbar = false;
			MinimizeBox = false;
			MaximizeBox = false;
			StartPosition = FormStartPosition.CenterParent;
			ClientSize = new Size(640, 688);
			MinimumSize = new Size(560, 608);
			AnchorStyles across = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
			// Sized as the tab page will be before its controls go in, so their anchors keep these margins
			Panel bakepanel = new Panel { Size = new Size(620, 344) };

			// The pack opens only for a selection on a map with a 3D floor control of another shape; unreadable, nothing counts as baked
			Lazy<GeneratedPack> mappack = new Lazy<GeneratedPack>(() =>
			{
				try { return AlignedFlatBaker.OpenMapPack(); }
				catch(Exception e) when(e is System.IO.IOException || e is UnauthorizedAccessException) { return null; }
			});
			selectionextended = LightTextureBakeSession.Selection(General.Map.Map, LightBakeMapRules.FromMap(General.Map),
				n => { GeneratedEntry e = mappack.Value != null ? mappack.Value.Manifest.Find(n) : null; return e != null && e.Light != null; },
				out selectedsectors, out selectedlines);
			bool hasselection = selectedsectors.Count + selectedlines.Count > 0;
			GroupBox scope = new GroupBox { Text = "Surfaces", Location = new Point(8, 4), Size = new Size(604, 74), Anchor = across };
			wholemap = new RadioButton { Text = "Whole map", Location = new Point(12, 20), AutoSize = true, Checked = !hasselection };
			selection = new RadioButton { Text = "Selection (" + selectedsectors.Count + " sector(s), " + selectedlines.Count + " line(s))",
				Location = new Point(130, 20), AutoSize = true, Enabled = hasselection, Checked = hasselection };
			floors = new CheckBox { Text = "Floors", Location = new Point(12, 46), AutoSize = true, Checked = true };
			ceilings = new CheckBox { Text = "Ceilings", Location = new Point(130, 46), AutoSize = true, Checked = true };
			walls = new CheckBox { Text = "Walls", Location = new Point(248, 46), AutoSize = true, Checked = true };
			scope.Controls.AddRange(new Control[] { wholemap, selection, floors, ceilings, walls });

			Label curvelabel = new Label { Text = "Light curve:", Location = new Point(8, 90), AutoSize = true };
			curve = new ComboBox { Location = new Point(126, 86), Width = 220, DropDownStyle = ComboBoxStyle.DropDownList };
			curve.Items.AddRange(new object[] { "Zandronum OpenGL", "Zandronum software" });
			curve.SelectedIndex = 0;
			curve.Enabled = !glonly;
			Label qualitylabel = new Label { Text = "Bake quality:", Location = new Point(8, 120), AutoSize = true };
			qualitybox = new ComboBox { Location = new Point(126, 116), Width = 220, DropDownStyle = ComboBoxStyle.DropDownList };
			qualitybox.Items.AddRange(new object[] { "Quick", "Draft", "Normal", "Final" });
			LightmapQualityPreset preset = EffectiveQuality().Preset;
			qualitybox.SelectedIndex = Array.IndexOf(QUALITY_PRESETS, (LightmapQualityPreset?)(preset == LightmapQualityPreset.Custom ? LightmapQualityPreset.Final : preset));
			lightspecials = new CheckBox { Text = "Bake sectors with light specials (their light stops changing)", Location = new Point(8, 146), AutoSize = true };
			glowingplanes = new CheckBox { Text = "Bake glowing planes (the glow stays on top)", Location = new Point(8, 170), AutoSize = true };
			stretchedshaders = new CheckBox { Text = "Also bake shader surfaces whose pattern would stretch (e.g. caustic water)", Location = new Point(8, 194), AutoSize = true };
			unlitsurfaces = new CheckBox { Text = "Bake unlit surfaces too (they stop brightening near the player)", Location = new Point(8, 218), AutoSize = true, Checked = true };

			Label packcaption = new Label { Text = "Pack:", Location = new Point(8, 250), AutoSize = true };
			packlabel = new Label { Location = new Point(126, 250), Size = new Size(388, 18), AutoEllipsis = true };
			packbutton = new Button { Text = "Change...", Location = new Point(522, 245), Width = 90, Anchor = AnchorStyles.Top | AnchorStyles.Right };
			// The path ends where the button begins: anchored on both sides it ran under the button on Mono
			packbutton.LocationChanged += (s, e) => packlabel.Width = Math.Max(0, packbutton.Left - 8 - packlabel.Left);

			Label note = new Label
			{
				Location = new Point(8, 276), Size = new Size(604, 62), Anchor = across,
				Text = "Light comes from the Light Bake Sources things. Baked surfaces get absolute light, so Light_* specials and scripts "
					+ "no longer change them. Movement, light changes and scrolling done by ACS can't be detected: leave such surfaces out "
					+ "of the selection. Restore Baked Textures puts the original textures and light back.",
			};

			// The same baker list Bake Lightmaps has, which Zandronum configurations don't show
			picker = new LightmapBakerPicker(tips) { AutoSize = false, Location = new Point(9, 386), Size = new Size(622, PICKER_HEIGHT), Anchor = across };
			int below = PICKER_HEIGHT;
			status = new Label { Location = new Point(12, 388 + below), Size = new Size(616, 18), AutoEllipsis = true, Anchor = across };
			progress = new ProgressBar { Location = new Point(12, 410 + below), Size = new Size(616, 16), Anchor = across };
			output = new CodeImp.DoomBuilder.Controls.MenuSafeTextBox
			{
				Location = new Point(12, 434 + below), Size = new Size(616, 206 - below), Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
				WordWrap = false, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
			};

			bake = new Button { Text = "Bake", Location = new Point(12, 650), Width = 90, Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
			apply = new Button { Text = "Apply", Location = new Point(108, 650), Width = 90, Enabled = false, Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
			close = new Button { Text = "Close", Location = new Point(538, 650), Width = 90, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
			CancelButton = close;

			bakepanel.Controls.AddRange(new Control[] { scope, curvelabel, curve, qualitylabel, qualitybox, lightspecials, glowingplanes, stretchedshaders, unlitsurfaces,
				packcaption, packlabel, packbutton, note });
			bakepanel.Dock = DockStyle.Fill;
			TabControl tabs = new TabControl { Location = new Point(6, 6), Size = new Size(628, 376), Anchor = across };
			TabPage bakepage = new TabPage("Bake");
			bakepage.Controls.Add(bakepanel);
			lightingpage = new TabPage("Lighting") { Padding = new Padding(6) };
			tabs.TabPages.Add(bakepage);
			tabs.TabPages.Add(lightingpage);

			// The bake lighting Bake Lightmaps edits: the ZDRayInfo thing, or a Doom- or Hexen-format map's settings file
			lightingrows = new LightmapOptionRows(this, tips, o => o.Kind == LightmapOptionKind.ReadOnly ? null : lighting.Edited[o.Id], LightingChanged);
			lightingrows.BuildLightingTab(lightingpage, lighting);
			lighting.ApplyButton.Click += (s, e) => ApplyLighting();
			probe = new LightmapFeatureProbe(this);
			probe.Done += UpdateLightingRows;
			lightingrows.Load();

			Controls.AddRange(new Control[] { tabs, picker, status, progress, output, bake, apply, close });

			packpath = AlignedFlatBaker.PackPath;
			packchosen = AlignedFlatBaker.HasPack;
			packbutton.Enabled = !packchosen;
			ShowPack();

			foreach(Control c in new Control[] { wholemap, selection, floors, ceilings, walls, lightspecials, glowingplanes, stretchedshaders, unlitsurfaces })
			{
				if(c is RadioButton) ((RadioButton)c).CheckedChanged += (s, e) => OptionsChanged();
				else ((CheckBox)c).CheckedChanged += (s, e) => OptionsChanged();
			}
			curve.SelectedIndexChanged += (s, e) => { UpdateUnlitOption(); OptionsChanged(); };
			qualitybox.SelectedIndexChanged += (s, e) => OptionsChanged();
			packbutton.Click += (s, e) => ChoosePack();
			bake.Click += (s, e) => StartBake();
			apply.Click += (s, e) => Apply();
			close.Click += (s, e) => Close();

			runner.Progress += (text, fraction) =>
			{
				status.Text = text;
				SetProgress(fraction);
			};
			runner.LogChanged += (lines, replace) =>
			{
				if(replace) output.Text = string.Join(Environment.NewLine, lines);
				else foreach(string line in lines) output.AppendText((output.TextLength > 0 ? Environment.NewLine : "") + line);
				output.ScrollToLastLine();
			};
			runner.Finished += BakerFinished;

			picker.ActiveChanged += () => { UpdateAvailability(); UpdateLightingRows(); };
			tips.SetToolTip(bake, "Runs the baker on the chosen surfaces and lists what would change. The map is untouched until Apply.");
			tips.SetToolTip(apply, "Writes the light patches to the pack and retextures the baked surfaces, as one undo step");
			string curvetip = glonly ? "A Doom- or Hexen-format map bakes for Zandronum's OpenGL renderer only: the bake raises sector light levels, "
				+ "and software light still dims those with distance"
				: "Which renderer's sector light the baked textures reproduce: Zandronum's OpenGL renderer or its software renderer";
			tips.SetToolTip(curvelabel, curvetip);
			tips.SetToolTip(curve, curvetip);
			string qualitytip = "Draft, Normal and Final are Bake Lightmaps' quality presets; Quick bakes at Draft quality with a capped texture size";
			tips.SetToolTip(qualitylabel, qualitytip);
			tips.SetToolTip(qualitybox, qualitytip);
			tips.SetToolTip(packbutton, "Choose the pack the light textures are written to");
			tips.SetToolTip(stretchedshaders, "Off (default): surfaces whose GLDEFS shader draws its pattern across the whole texture, like caustic water, are left "
				+ "unbaked and keep their shader as-is, unless the baked texture would be the original's size. On: they get baked light, "
				+ "but the pattern stretches because the baked texture is larger than the original.");
			tips.SetToolTip(unlitsurfaces, "A surface no light reached, in or beside a sector the bake lit, is given a copy of its texture darkened to its own "
				+ "sector light, at the level baked surfaces use, so it no longer brightens as the player gets close. Off, it keeps its texture "
				+ "and the engine's own lighting. OpenGL curve only.");
			UpdateUnlitOption();
			UpdateAvailability();
			UpdateLightingRows();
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

		protected override void OnShown(EventArgs e)
		{
			base.OnShown(e);
			probe.NotifyIfDone();
		}

		// Greys out the Lighting tab's values the configured baker can't bake, and its Apply while the bake purpose is unavailable
		private void UpdateLightingRows()
		{
			lightingrows.UpdateAvailability(probe.Get(General.Settings.LightmapBake.BakerPath, false), probe.Probing, lighting.Edited);
			lighting.ApplyButton.Enabled = !busy && lighting.CanApply;
			UpdateNotice();
		}

		// The line under the baker list: what the active baker leaves out of this map's bake
		private void UpdateNotice()
		{
			LightmapBakeSettings settings = General.Settings.LightmapBake;
			bool nobaker = (settings.BakerProblem() != null);
			LightmapBakerFeatures features = probe.Get(settings.BakerPath, false);
			string ignored = null;
			if(!nobaker && !probe.Probing)
			{
				if(emissiveused < 0) emissiveused = General.Map.EmissiveEntriesUsed().Count;
				ignored = LightmapBakeCompat.Line(LightmapBakeCompat.Ignored(features, lighting.Edited, General.Map.Map, emissiveused, settings.CpuOnly));
			}
			picker.SetNotice(ignored, nobaker || ignored != null);
		}

		private void LightingChanged(LightmapBakeOption o, object value)
		{
			lighting.Edited[o.Id] = value;
			if(o.Id == "sun") UpdateLightingRows();
			else UpdateNotice();
			OptionsChanged();
		}

		// Writes the Lighting tab's edits; true when anything was written
		private bool ApplyLighting()
		{
			lightingrows.CommitTypedNumbers();
			if(!lighting.Apply()) return false;
			lightingrows.Load();
			UpdateLightingRows();
			OptionsChanged();
			UpdateAvailability();
			return true;
		}

		private void UpdateAvailability()
		{
			string unavailable = General.Map.LightmapBakeUnavailable(LightmapBakePurpose.Textures) ?? General.Settings.LightmapBake.BakerProblem();
			string extended = selection.Checked && selectionextended > 0 ? LightTextureBakeSession.SelectionExtended(selectionextended) + " " : "";
			status.Text = unavailable ?? extended + "Choose the surfaces and press Bake. Nothing changes until Apply.";
			bake.Enabled = unavailable == null;
			// A pending write already carries the current sources
			if(unavailable != null || write != null) return;
			int predate = PredatingSurfaces();
			if(predate == 0) return;
			status.Text = extended + predate + " baked surface(s) predate a light change: bake again.";
			if(output.TextLength == 0) output.Text = "Light sources changed since " + predate + " baked surface(s) here were baked." + Environment.NewLine
				+ "Bake them again; Restore Baked Textures any the bake now refuses.";
		}

		// The open map's shown light-baked surfaces baked from other light sources than the map has now
		private static int PredatingSurfaces()
		{
			GeneratedPack mappack = AlignedFlatBaker.OpenMapPack();
			if(mappack == null) return 0;
			List<string> lit = mappack.Manifest.Entries.Where(e => e.Light != null).Select(e => e.Name).ToList();
			if(lit.Count == 0) return 0;
			Dictionary<string, List<LightBakeShown>> shown = LightBakeGeometry.Shown(General.Map.Map, lit, General.Map.Config.SkyFlatName);
			return LightBakeSourceHash.StaleCount(mappack.Manifest, shown, AlignedFlatBaker.OpenMapUser,
				LightBakeSourceHash.Compute(General.Map.Map, General.Map.EmissiveDigest, General.Map.LightBakeStore));
		}

		private void ShowPack()
		{
			packlabel.Text = string.IsNullOrEmpty(packpath) ? "(asked on Bake)" : packpath;
		}

		private void ChoosePack()
		{
			string path = AlignedFlatBaker.ChoosePack(this, packpath);
			if(path == null) return;
			string refusal = AlignedFlatBaker.PackRefusal(path);
			if(refusal != null) { status.Text = refusal; return; }
			packpath = path;
			packchosen = true;
			ShowPack();
			OptionsChanged();
		}

		// A finished summary no longer matches the options
		private void OptionsChanged()
		{
			if(busy || write == null) return;
			write = null;
			apply.Enabled = false;
			status.Text = "The options changed: bake again.";
		}

		private void SetProgress(double fraction)
		{
			if(fraction < 0) progress.Style = ProgressBarStyle.Marquee;
			else
			{
				progress.Style = ProgressBarStyle.Continuous;
				progress.Value = Math.Max(0, Math.Min(progress.Maximum, (int)Math.Round(fraction * progress.Maximum)));
			}
		}

		// The map's lightmap quality: its preset picks the default list entry and its texture size is baked
		private static LightmapBakeQuality EffectiveQuality()
		{
			return General.Map.Options.LightmapBake.Quality ?? General.Settings.LightmapBake.Quality;
		}

		private void SetBusy(bool value)
		{
			busy = value;
			bake.Enabled = !value;
			picker.Busy = value;
			packbutton.Enabled = !value && !AlignedFlatBaker.HasPack;
			close.Text = value ? "Cancel" : "Close";
			foreach(Control c in new Control[] { wholemap, floors, ceilings, walls, curve, qualitybox, lightspecials, glowingplanes, stretchedshaders })
				c.Enabled = !value;
			curve.Enabled = !value && !glonly;
			lightingpage.Enabled = !value;
			lightingrows.Busy = value;
			lighting.ApplyButton.Enabled = !value && lighting.CanApply;
			selection.Enabled = !value && selectedsectors.Count + selectedlines.Count > 0;
			UpdateUnlitOption();
		}

		// The fill matches the OpenGL curve's level floor; the software curve has none, so it can't be chosen there
		private void UpdateUnlitOption()
		{
			unlitsurfaces.Enabled = !busy && curve.SelectedIndex == 0;
		}

		private LightTextureBakeOptions ReadOptions()
		{
			return new LightTextureBakeOptions
			{
				SelectionOnly = selection.Checked,
				Floors = floors.Checked,
				Ceilings = ceilings.Checked,
				Walls = walls.Checked,
				Renderer = curve.SelectedIndex == 1 && !glonly ? LightBakeRenderer.ZandronumSoftware : LightBakeRenderer.ZandronumGl,
				BakeLightSpecials = lightspecials.Checked,
				BakeGlowingPlanes = glowingplanes.Checked,
				BakeStretchedShaders = stretchedshaders.Checked,
				FillUnlit = unlitsurfaces.Checked,
			};
		}

		// Exceptions after an await vanish on Mono, which would leave the dialog busy for good
		private async void StartBake()
		{
			try { await StartBakeCore(); }
			catch(Exception e) when(!(e is OutOfMemoryException)) { Failed(e); }
		}

		private async void BakerFinished(LightmapBakeJob job, int exitcode)
		{
			try { await FinishBake(job, exitcode); }
			catch(Exception e) when(!(e is OutOfMemoryException)) { Failed(e); }
		}

		private void Failed(Exception e)
		{
			General.WriteLogLine("Bake Light into Textures failed: " + e);
			if(!IsDisposed) Fail("The bake failed: " + e.Message);
		}

		private async Task StartBakeCore()
		{
			if(busy || runner.Running) return;
			options = ReadOptions();
			if(!options.Floors && !options.Ceilings && !options.Walls) { status.Text = "Choose floors, ceilings or walls."; return; }
			if(!packchosen)
			{
				string path = AlignedFlatBaker.ChoosePack(this, packpath);
				if(path == null) return;
				packpath = path;
				packchosen = true;
				ShowPack();
			}
			string refusal = AlignedFlatBaker.PackRefusal(packpath);
			if(refusal != null) { status.Text = refusal; return; }

			// Pending Lighting tab edits go to the map first, as Bake Lightmaps does, so the bake and its source hash carry them
			ApplyLighting();
			write = null;
			plan = null;
			sourcehash = LightBakeSourceHash.Compute(General.Map.Map, General.Map.EmissiveDigest, General.Map.LightBakeStore);
			closerequested = false;
			if(cancel != null) { cancel.Dispose(); cancel = null; }
			apply.Enabled = false;
			output.Text = string.Empty;
			SetBusy(true);
			status.Text = "Checking the baker...";
			SetProgress(-1);

			LightmapBakeSettings global = General.Settings.LightmapBake;
			int texturesize = EffectiveQuality().TextureSize;
			LightmapQualityPreset? choice = QUALITY_PRESETS[Math.Max(0, qualitybox.SelectedIndex)];
			LightmapBakeSettings settings = global.With(choice.HasValue ? LightmapBakeQuality.FromPreset(choice.Value, texturesize) : LightmapBakeQuality.Quick(texturesize));
			string bakerpath = settings.BakerPath;
			settings.Features = await Task.Run(() => LightmapBakerFeatures.Probe(bakerpath));
			if(IsDisposed) return;
			if(closerequested)
			{
				Fail("Cancelled.");
				return;
			}

			string error;
			LightmapBakeJob job = General.Map.StartLightmapBake(settings, LightmapBakePurpose.Textures, out error);
			if(job == null)
			{
				Fail("Bake failed: " + error);
				return;
			}
			status.Text = "Starting the baker...";
			runner.Start(job);
		}

		private void Fail(string message)
		{
			SetBusy(false);
			SetProgress(0);
			status.Text = message;
			// Close during a bake cancels it; the dialog closes once the bake has stopped
			if(closerequested)
			{
				closerequested = false;
				Close();
			}
		}

		private async Task FinishBake(LightmapBakeJob job, int exitcode)
		{
			LightmapPreview preview;
			string message;
			if(!General.Map.FinishLightTextureBake(job, exitcode, out preview, out bakeid, out message))
			{
				Fail(message);
				return;
			}
			if(IsDisposed || Disposing) return;
			output.AppendText(Environment.NewLine + message);
			output.ScrollToLastLine();

			status.Text = "Planning the surfaces...";
			Cursor.Current = Cursors.WaitCursor;
			GeneratedPack mappack = AlignedFlatBaker.OpenMapPack();
			GeneratedManifest manifest = GeneratedManifest.Parse((mappack != null ? mappack.Manifest : new GeneratedManifest()).ToText());
			LightBakeMapRules rules = LightBakeMapRules.FromMap(General.Map);
			rules.BakeLightSpecials = options.BakeLightSpecials;
			rules.BakeGlowingPlanes = options.BakeGlowingPlanes;
			rules.BakeStretchedShaders = options.BakeStretchedShaders;
			rules.FillUnlit = options.FillsUnlit;
			LightBakeScope scope = LightTextureBakeSession.Scope(options, selectedsectors, selectedlines);
			try
			{
				plan = LightTextureBakeSession.Plan(General.Map.Map, new LightmapPreviewBakeSource(preview), manifest, AlignedFlatBaker.OpenMapUser,
					scope, LightBakeBases.FromData(General.Map.Data, General.Map.Config.MixTexturesFlats), rules);
			}
			catch(ArgumentException e)
			{
				Fail("The map's copy didn't match it: " + e.Message);
				return;
			}

			int total = plan.Groups.Count;
			int done = 0;
			cancel = new CancellationTokenSource();
			CancellationToken token = cancel.Token;
			LightCurve target = options.Curve;
			LightTextureBakePlan running = plan;
			System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 200 };
			timer.Tick += (s, e) =>
			{
				status.Text = "Baking light into textures... (" + Volatile.Read(ref done) + " of " + total + ")";
				SetProgress(total > 0 ? Volatile.Read(ref done) / (double)total : 1);
			};
			timer.Start();
			try
			{
				await Task.Run(() => LightTextureBakeSession.Bake(running, target, token, n => Volatile.Write(ref done, n)));
			}
			catch(OperationCanceledException)
			{
				if(!IsDisposed) Fail("Cancelled.");
				return;
			}
			finally
			{
				timer.Dispose();
			}
			if(IsDisposed) return;

			Prepare(manifest, rules);
		}

		private void Prepare(GeneratedManifest manifest, LightBakeMapRules rules)
		{
			status.Text = "Writing the light patches...";
			Cursor.Current = Cursors.WaitCursor;
			pack = GeneratedPack.Open(packpath);
			if(!pack.IsWritable) { Fail(pack.ReadOnlyReason); return; }
			// A pack other than the map's own brings its own entries; the restore used the map's pack
			if(!AlignedFlatBaker.HasPack) manifest = GeneratedManifest.Parse(pack.Manifest.ToText());
			DataManager data = General.Map.Data;
			HashSet<string> taken = data.LoadedLumpNames(pack.Path);
			string refusal;
			var definitions = new ZDoom.CompositeTexture.CompositeDefinitionCache(); // Each TEXTURES lump parses once across the checks
			try
			{
				// Prepare edits its manifest, so each try parses this text again
				write = LightTextureBakeSession.PrepareChecked(manifest.ToText(), plan.Baked,
					m => LightBakeWriter.Prepare(pack, m, General.Map.Map, plan.Planned, plan.Baked, AlignedFlatBaker.OpenMapUser, bakeid,
						options.CurveName, rules, n => taken.Contains(n) || data.GetTextureExists(n) || data.GetFlatExists(n), sourcehash, plan.Levels),
					(m, name, patches) => ZDoom.CompositeTexture.DependencyRefusal(m, name, pack.Path, patches, definitions), out refusal, plan.Levels);
			}
			catch(InvalidOperationException e)
			{
				write = null;
				Fail(e.Message);
				return;
			}
			if(refusal == null) refusal = plan.Refusal;
			List<Thing> sources = LightTextureBakeSession.SpawningSources(General.Map.Map, General.Map.Config);
			string summary = LightTextureBakeSession.Summary(write, sources.Count, refusal, plan.HeldSides);
			if(options.SelectionOnly && selectionextended > 0) summary = LightTextureBakeSession.SelectionExtended(selectionextended) + Environment.NewLine + summary;
			if(glonly && General.Map.Map.Things.Any(t => t.Type == 9881))
				summary += Environment.NewLine + "Hexen-format spotlights carry a one-byte colour: only blue reaches the bake.";
			output.AppendText(Environment.NewLine + Environment.NewLine + summary);
			output.ScrollToLastLine();
			SetBusy(false);
			SetProgress(1);
			if(refusal != null)
			{
				write = null;
				status.Text = refusal;
			}
			else if(!write.HasChanges)
			{
				write = null;
				status.Text = "Nothing to bake: no surface in scope got baked light.";
			}
			else
			{
				apply.Enabled = true;
				status.Text = "Press Apply to write the pack and retexture the map (one undo step).";
			}
		}

		private void Apply()
		{
			// A number still being typed on the Lighting tab invalidates the summary before anything is written
			lightingrows.CommitTypedNumbers();
			if(write == null || busy) return;
			string error = AlignedFlatBaker.PackRefusal(pack.Path);
			if(error != null || !AlignedFlatBaker.WriteLightBake(pack, write, out error))
			{
				status.Text = error;
				return;
			}

			MapManager map = General.Map;
			map.UndoRedo.CreateUndo("Bake light into textures");
			LightBakeWriter.Apply(write, map.Map, write.Manifest, AlignedFlatBaker.OpenMapUser, map.Config.SkyFlatName, plan.Scope);
			List<Thing> sources = LightTextureBakeSession.SpawningSources(map.Map, map.Config);
			foreach(Thing t in sources) LightBakeSources.ClearSkillFlags(t, map.Config);
			map.Data.UpdateUsedTextures();
			map.Map.Update();
			map.ThingsFilter.Update();
			map.IsChanged = true;
			General.Interface.RedrawDisplay();
			General.Interface.RefreshInfo();

			int filled = write.FilledPlanes + write.FilledSidedefs;
			Result = "Baked light into " + (write.Edits.Count - filled - write.DarkenedSides) + " plane(s) and sidedef(s)"
				+ (write.DarkenedSides > 0 ? ", darkened " + write.DarkenedSides + " 3D floor side(s)" : "")
				+ (filled > 0 ? ", filled " + filled + " unlit one(s) at their " + (write.SectorLevels ? "sector's" : "own") + " level" : "") + ", " + write.NewTextures.Count + " new texture(s)"
				+ (write.ShaderRestored > 0 ? ", restored " + write.ShaderRestored + " to keep their shader" : "")
				+ (write.SwitchRestored > 0 ? ", restored " + write.SwitchRestored + " so their switch flips" : "")
				+ (write.RaisedSectors.Count > 0 ? ", raised the light level of " + write.RaisedSectors.Count + " sector(s)" : "")
				+ (write.TerrainCarried > 0 ? ", terrain carried on " + write.TerrainCarried : "")
				+ (write.TerrainCleared > 0 ? ", terrain removed from " + write.TerrainCleared : "")
				+ (sources.Count > 0 ? ", cleared the skill flags of " + sources.Count + " light bake source(s)" : "") + ".";
			General.WriteLogLine(Result);
			DialogResult = DialogResult.OK;
			Close();
		}

		protected override void OnFormClosing(FormClosingEventArgs e)
		{
			if(busy)
			{
				// Close cancels first; the dialog stays until the bake has stopped
				if(runner.Running) runner.Cancel();
				else if(cancel != null) cancel.Cancel();
				closerequested = true;
				e.Cancel = true;
				return;
			}
			lightingrows.CommitTypedNumbers();
			if(!lighting.ConfirmClose(this, Text, "Some Lighting tab values aren't applied yet. Apply them?"))
			{
				e.Cancel = true;
				return;
			}
			base.OnFormClosing(e);
		}

		protected override void Dispose(bool disposing)
		{
			if(disposing)
			{
				if(runner.Running) runner.CancelAndWait();
				runner.Dispose();
				if(cancel != null) { cancel.Cancel(); cancel.Dispose(); }
				tips.Dispose();
			}
			base.Dispose(disposing);
		}

		#endregion
	}
}
