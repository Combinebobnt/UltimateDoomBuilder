#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Compilers;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Runs a ZDRay bake of the open map with progress and cancel, and edits the map's bake lighting,
	// its bake quality and the baker settings. The rows come from LightmapBakeOptions.
	internal sealed class LightmapBakeForm : DelayedForm
	{
		#region ================== Variables

		private readonly TabControl tabs = new TabControl();
		private readonly Dictionary<LightmapOptionTab, TabPage> pages = new Dictionary<LightmapOptionTab, TabPage>();
		private readonly LightmapOptionRows rows;
		private readonly LightmapLightingEdit lighting = new LightmapLightingEdit(LightmapBakePurpose.Lightmap);
		private readonly LightmapFeatureProbe probe;
		private readonly LightmapBakerPicker picker;
		private readonly TextBox output = new CodeImp.DoomBuilder.Controls.MenuSafeTextBox();
		private readonly Label stats = new Label();
		private readonly Button copylog = new Button();
		private readonly Button savelog = new Button();
		private readonly Button exportatlas = new Button();
		private readonly Label status = new Label();
		private readonly ProgressBar progress = new ProgressBar();
		private readonly Button quickbake = new Button();
		private readonly Button bake = new Button();
		private readonly Button close = new Button();
		private readonly ToolTip tips = new ToolTip();
		private readonly LightmapBakeRunner runner = new LightmapBakeRunner();

		private readonly LightmapBakeQuality quality;

		private bool showingresult;
		private string result; // the last bake's status line
		private bool closing; // a bake finishing as the form closes doesn't close it again
		private readonly bool autostart;
		private readonly bool closeonsuccess;
		private bool bakesucceeded;
		private string texelskey; // the quality and sample distance texels was estimated for
		private long texels;
		private bool longbakeconfirmed; // asked once per dialog session
		private int emissiveused = -1;  // the EMITDEFS entries the map's textures use, counted once

		#endregion

		#region ================== Properties

		// The last bake run in this form succeeded
		public bool BakeSucceeded { get { return bakesucceeded; } }

		private LightmapBakeSettings Settings { get { return General.Settings.LightmapBake; } }

		#endregion

		#region ================== Constructor

		public LightmapBakeForm() : this(false, false) { }

		// With autostart, Bake is pressed as the form shows, when nothing stops a bake. An auto-bake
		// also closes the form once its bake succeeds; a failure stays open to show why.
		public LightmapBakeForm(bool autostart, bool closeonsuccess)
		{
			this.autostart = autostart;
			this.closeonsuccess = closeonsuccess;
			Text = "Bake Lightmaps";
			HelpRequested += (s, e) => { General.ShowHelp("gzdb/features/general/lightmap_baking.html"); e.Handled = true; };
			FormBorderStyle = FormBorderStyle.Sizable;
			MaximizeBox = false;
			MinimizeBox = false;
			ShowInTaskbar = false;
			StartPosition = FormStartPosition.CenterParent;
			AutoScaleMode = AutoScaleMode.Font;
			ClientSize = new Size(640, 560);
			MinimumSize = new Size(600, 520);

			LightmapBakeQuality mapquality = General.Map.Options.LightmapBake.Quality;
			quality = (mapquality ?? Settings.Quality).Clone();
			rows = new LightmapOptionRows(this, tips, ValueOf, Changed);
			probe = new LightmapFeatureProbe(this);
			probe.Done += delegate { UpdateAvailability(); UpdateState(); };
			picker = new LightmapBakerPicker(tips);
			picker.ActiveChanged += delegate { UpdateAvailability(); UpdateState(); };

			TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), ColumnCount = 1, RowCount = 4 };
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
			layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

			tabs.Dock = DockStyle.Fill;
			foreach(LightmapOptionTab tab in Enum.GetValues(typeof(LightmapOptionTab)))
			{
				TabPage page = new TabPage(tab.ToString()) { Padding = new Padding(6) };
				pages[tab] = page;
				tabs.TabPages.Add(page);
			}
			rows.BuildLightingTab(pages[LightmapOptionTab.Lighting], lighting);
			lighting.ApplyButton.Click += delegate { ApplyLighting(); };
			rows.BuildOptionsTab(pages[LightmapOptionTab.Quality], LightmapOptionTab.Quality, null);
			rows.BuildOptionsTab(pages[LightmapOptionTab.Run], LightmapOptionTab.Run, picker);
			BuildOutputTab();
			layout.Controls.Add(tabs, 0, 0);

			status.AutoSize = false;
			status.Dock = DockStyle.Fill;
			layout.Controls.Add(status, 0, 1);

			progress.Dock = DockStyle.Fill;
			progress.Maximum = 1000;
			layout.Controls.Add(progress, 0, 2);

			FlowLayoutPanel buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true };
			close.Text = "Close";
			close.Width = 90;
			close.Click += CloseClick;
			bake.Text = "Bake";
			bake.Width = 90;
			bake.Click += delegate { StartBake(false); };
			quickbake.Text = "Quick bake";
			quickbake.Width = 100;
			quickbake.Click += delegate { StartBake(true); };
			tips.SetToolTip(quickbake, "Bakes at the Draft quality and at most " + LightmapBakeQuality.QUICK_BAKE_MAX_SIZE +
				" texels per page, without changing the map's quality setting");
			buttons.Controls.Add(close);
			buttons.Controls.Add(bake);
			buttons.Controls.Add(quickbake);
			layout.Controls.Add(buttons, 0, 3);

			Controls.Add(layout);
			CancelButton = close; // Escape cancels a running bake, else closes
			close.DialogResult = DialogResult.None; // The CancelButton setter makes it close the form, even mid-bake

			runner.Progress += ShowProgress;
			runner.LogChanged += AppendLog;
			runner.Finished += Finish;

			rows.Load();
			UpdateAvailability();
			UpdateState();
			UpdateOutput(true, false);
		}

		private void BuildOutputTab()
		{
			TableLayoutPanel table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
			table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
			table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
			table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			pages[LightmapOptionTab.Output].Controls.Add(table);

			stats.AutoSize = true;
			stats.MaximumSize = new Size(600, 0);
			stats.Margin = new Padding(3, 3, 3, 6);
			table.Controls.Add(stats, 0, 0);

			FlowLayoutPanel buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
			copylog.Text = "Copy log";
			copylog.AutoSize = true;
			copylog.Click += delegate { if(output.TextLength > 0) Clipboard.SetText(output.Text); };
			savelog.Text = "Save log...";
			savelog.AutoSize = true;
			savelog.Click += delegate { SaveLog(); };
			exportatlas.Text = "Export atlas...";
			exportatlas.AutoSize = true;
			exportatlas.Click += delegate { ExportAtlas(); };
			tips.SetToolTip(exportatlas, "Writes each lightmap texture page of the bake as a PNG, light clamped to full brightness");
			buttons.Controls.Add(copylog);
			buttons.Controls.Add(savelog);
			buttons.Controls.Add(exportatlas);
			table.Controls.Add(buttons, 0, 1);

			output.Multiline = true;
			output.ReadOnly = true;
			output.WordWrap = false;
			output.ScrollBars = ScrollBars.Both;
			output.Dock = DockStyle.Fill;
			output.Font = new Font(FontFamily.GenericMonospace, Font.Size);
			table.Controls.Add(output, 0, 2);
		}

		// The bake's stats, and its log unless a bake's log is already showing. After a failed attempt
		// the stats are still the map's earlier bake, and say so.
		private void UpdateOutput(bool showlog, bool failed)
		{
			LightmapBakeCache bake;
			string error;
			byte[] lump = General.Map.ReadLightmapBakeLump(out bake, out error);
			exportatlas.Enabled = (lump != null);
			if(bake == null)
			{
				stats.Text = "No bake yet. Bake or Quick bake fills this tab.";
				return;
			}
			if(showlog) ShowLog(bake.Log ?? new[] { "(The map's lightmap came with the opened file; it has no baker log.)" });

			List<string> lines = new List<string>();
			if(failed) lines.Add("This attempt failed. The map keeps its earlier bake:");
			lines.Add("Bake: " + (bake.Seconds >= 0 ? bake.Seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s" : "came with the opened map") +
				", quality " + (bake.Quality != null ? bake.Quality.Describe() : "unknown"));
			LightmapStats s = (lump != null ? LightmapStats.Read(lump, out error) : null);
			if(s == null) lines.Add("The LIGHTMAP can't be read: " + error + ".");
			else
			{
				lines.Add("Texture pages: " + s.TextureCount + " of " + s.TextureSize + "x" + s.TextureSize +
					", used texels " + s.UsedTexels.ToString("N0", CultureInfo.InvariantCulture) + " (" + s.Fill.ToString("0.0%", CultureInfo.InvariantCulture) + " of the pages)");
				lines.Add("Surfaces: " + s.SurfaceCount.ToString("N0", CultureInfo.InvariantCulture) + ", light probes: " + s.LightProbeCount.ToString("N0", CultureInfo.InvariantCulture) +
					", LIGHTMAP lump: " + FormatBytes(s.CompressedSize) + " compressed");
				if(s.PreviewRefusal != null) lines.Add("The Visual-mode lightmap preview is off for this bake: " + s.PreviewRefusal + ".");
			}
			stats.Text = string.Join(Environment.NewLine, lines);
		}

		internal static string FormatBytes(long bytes)
		{
			if(bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KiB";
			return (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MiB";
		}

		private void ShowLog(string[] lines)
		{
			string text = string.Join(Environment.NewLine, lines);
			if(output.Text == text) return;
			output.Text = text;
			output.SelectionStart = output.TextLength;
			output.ScrollToCaret();
		}

		#endregion

		#region ================== Values

		private object ValueOf(LightmapBakeOption o)
		{
			switch(o.Kind)
			{
				case LightmapOptionKind.MapKey:
				case LightmapOptionKind.ThingAngle:
				case LightmapOptionKind.ThingPitch:
					return lighting.Edited[o.Id];
				case LightmapOptionKind.CliFlag:
					return quality.Value(o.Id);
				case LightmapOptionKind.MapSetting:
					if(o.Id == "preset") return quality.Preset;
					if(o.Id == "autobake") return LightmapBakeMapSettings.AUTOBAKE_LABELS[(int)General.Map.Options.LightmapBake.AutoBake];
					return quality.TextureSize;
				case LightmapOptionKind.ProgramSetting:
					if(o.Id == "threads") return Settings.Threads;
					return Settings.CpuOnly;
				default:
					return null;
			}
		}

		// A value the user changed
		private void Changed(LightmapBakeOption o, object value)
		{
			switch(o.Kind)
			{
				case LightmapOptionKind.MapKey:
				case LightmapOptionKind.ThingAngle:
				case LightmapOptionKind.ThingPitch:
					lighting.Edited[o.Id] = value;
					break;

				case LightmapOptionKind.CliFlag:
					quality.SetValue(o.Id, Convert.ToDouble(value, CultureInfo.InvariantCulture));
					QualityChanged();
					break;

				case LightmapOptionKind.MapSetting:
					if(o.Id == "autobake")
					{
						// Saved with the map's .dbs on its next Save
						General.Map.Options.LightmapBake.AutoBake = (LightmapAutoBake)Array.IndexOf(LightmapBakeMapSettings.AUTOBAKE_LABELS, (string)value);
						break;
					}
					if(o.Id == "preset")
					{
						LightmapQualityPreset preset = (LightmapQualityPreset)value;
						if(preset == LightmapQualityPreset.Custom)
						{
							rows.Load(); // Custom is only ever the result of an edit
							return;
						}
						LightmapBakeQuality q = LightmapBakeQuality.FromPreset(preset, quality.TextureSize);
						quality.SampleScale = q.SampleScale;
						quality.Samples = q.Samples;
						quality.BounceSamples = q.BounceSamples;
					}
					else quality.TextureSize = (int)value;
					QualityChanged();
					break;

				case LightmapOptionKind.ProgramSetting:
					if(o.Id == "threads") Settings.Threads = (int)value;
					else Settings.CpuOnly = (bool)value;
					UpdateNotice();
					break;
			}
			if(o.Id == "sun") UpdateAvailability();
			else if(o.Kind == LightmapOptionKind.MapKey) UpdateNotice();
			UpdateState();
		}

		// The map keeps its own quality from its first change or bake on; the program keeps it as the last used
		private void QualityChanged()
		{
			General.Map.Options.LightmapBake.Quality = quality.Clone();
			Settings.Quality = quality.Clone();
			rows.Load();
		}

		private void ApplyLighting()
		{
			rows.CommitTypedNumbers();
			if(!lighting.Apply()) return;
			rows.Load();
			UpdateState();
		}

		#endregion

		#region ================== Availability and state

		// Greys out what the configured baker can't do; the map's own values stay visible
		private void UpdateAvailability()
		{
			rows.UpdateAvailability(Features(Settings.BakerPath, false), probe.Probing, lighting.Edited);
			UpdateNotice();
		}

		// The line under the baker list: what the active baker leaves out of this map's bake
		private void UpdateNotice()
		{
			bool nobaker = (Settings.BakerProblem() != null);
			LightmapBakerFeatures features = Features(Settings.BakerPath, false);
			string ignored = null;
			if(!nobaker && !probe.Probing)
			{
				if(emissiveused < 0) emissiveused = General.Map.EmissiveEntriesUsed().Count;
				ignored = LightmapBakeCompat.Line(LightmapBakeCompat.Ignored(features, lighting.Edited, General.Map.Map, emissiveused, Settings.CpuOnly));
			}
			picker.SetNotice(ignored, nobaker || ignored != null);
		}

		private void UpdateState()
		{
			bool running = runner.Running;
			foreach(KeyValuePair<LightmapOptionTab, TabPage> p in pages)
				if(p.Key != LightmapOptionTab.Output) p.Value.Enabled = !running;
			close.Text = (running ? "Cancel" : "Close");
			// Not tied to a pending edit: a number still being typed isn't one until Apply commits it
			lighting.ApplyButton.Enabled = !running && lighting.CanApply;
			if(running) return;

			string problem = General.Map.LightmapBakeUnavailable(LightmapBakePurpose.Lightmap) ?? Settings.BakerProblem();
			bake.Enabled = quickbake.Enabled = (problem == null);
			string estimated = UpdateEstimate();
			if(problem != null) status.Text = problem;
			else if(showingresult) status.Text = result; // back from a problem, e.g. a missing baker taken off the list
			else
			{
				string text = "Bakes the open map with ZDRay. Save and Test then write the bake for as long as the map's geometry and lights stay as baked.";
				LightmapBakerFeatures features = Features(Settings.BakerPath, false);
				if(!probe.Probing && quality.TextureSize > 1024 && !features.Has(LightmapBakeOptions.FEATURE_SIZE4096))
					text = "Baking at 1024: this ZDRay has no " + LightmapBakeOptions.FEATURE_SIZE4096 + ". " + text;
				if(estimated != null) text += " Estimated: " + estimated + ".";
				status.Text = text;
			}
		}

		// The bake's seconds on this machine, negative before a bake of its preset has measured the cost
		private double EstimateSeconds(LightmapBakeQuality requested, out long count, out string kind)
		{
			LightmapBakeQuality q = requested.Effective(Features(Settings.BakerPath, false));
			int distance = Convert.ToInt32(lighting.Edited["sampledistance"], CultureInfo.InvariantCulture);
			string key = q.SampleScale.ToString("R", CultureInfo.InvariantCulture) + "|" + q.TextureSize + "|" + distance;
			if(key != texelskey)
			{
				texels = General.Map.EstimateLightmapTexels(q, distance);
				texelskey = key;
			}
			count = texels;
			kind = (q.Preset == LightmapQualityPreset.Custom ? "Custom bake with these sample counts" : q.Preset + " bake");
			return LightmapBakeEstimate.Seconds(texels, Settings.CostOf(q), Settings.EffectiveThreads(Environment.ProcessorCount));
		}

		// The Run tab's estimate row; returns the estimate in words, null when there is none
		private string UpdateEstimate()
		{
			Label estimate = rows.Estimate;
			if(estimate == null) return null;
			long count;
			string kind;
			string described = LightmapBakeEstimate.Describe(EstimateSeconds(quality, out count, out kind));
			string texeltext = "about " + count.ToString("N0", CultureInfo.InvariantCulture) + " surface texels";
			if(described == null)
				estimate.Text = "No estimate until the first CPU-traced " + kind + " on this machine (" + texeltext + ").";
			else
				estimate.Text = described + " for " + texeltext + ", from this machine's earlier CPU-traced " + kind + ".";
			return described;
		}

		private LightmapBakerFeatures Features(string path, bool wait)
		{
			return probe.Get(path, wait);
		}

		// A bake estimated past a minute asks until one is agreed to in this dialog session
		private bool ConfirmLongBake(LightmapBakeQuality run)
		{
			if(longbakeconfirmed) return true;
			long count;
			string kind;
			double seconds = EstimateSeconds(run, out count, out kind);
			if(seconds <= LightmapBakeEstimate.CONFIRM_SECONDS) return true;
			string message = "This bake is estimated to take " + LightmapBakeEstimate.Describe(seconds) + " on the CPU tracer (about " +
				count.ToString("N0", CultureInfo.InvariantCulture) + " surface texels). Bake anyway?";
			if(MessageBox.Show(this, message, "Bake Lightmaps", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;
			longbakeconfirmed = true;
			return true;
		}

		private void SetResult(string text)
		{
			status.Text = result = text;
			showingresult = true;
		}

		#endregion

		#region ================== Events

		protected override void OnShown(EventArgs e)
		{
			base.OnShown(e);
			probe.NotifyIfDone();
			if(autostart && bake.Enabled) StartBake(false);
		}

		private void StartBake(bool quick)
		{
			if(runner.Running) return;
			LightmapBakeSettings settings = Settings;
			settings.Features = Features(settings.BakerPath, true);
			UpdateAvailability();

			// Asked before anything reaches the map. An auto-bake was already agreed to where it started.
			rows.CommitTypedNumbers();
			LightmapBakeQuality runquality = (quick ? LightmapBakeQuality.Quick(quality.TextureSize) : quality);
			if(!autostart && !ConfirmLongBake(runquality))
			{
				UpdateState();
				return;
			}

			ApplyLighting();
			showingresult = false;
			bakesucceeded = false;
			if(!quick)
			{
				General.Map.Options.LightmapBake.Quality = quality.Clone();
				settings.Quality = quality.Clone();
			}
			LightmapBakeSettings run = settings.With(runquality);

			string error;
			LightmapBakeJob job = General.Map.StartLightmapBake(run, LightmapBakePurpose.Lightmap, out error);
			if(job == null)
			{
				SetResult("Bake failed: " + error);
				UpdateState();
				return;
			}

			output.Text = string.Empty;
			tabs.SelectedTab = pages[LightmapOptionTab.Output];
			status.Text = "Starting the baker...";
			progress.Style = ProgressBarStyle.Marquee;
			bake.Enabled = quickbake.Enabled = false;
			runner.Start(job);
			UpdateState();
		}

		private void ShowProgress(string text, double fraction)
		{
			status.Text = text;
			if(fraction < 0) progress.Style = ProgressBarStyle.Marquee;
			else
			{
				progress.Style = ProgressBarStyle.Continuous;
				progress.Value = (int)Math.Round(fraction * progress.Maximum);
			}
		}

		private void AppendLog(string[] lines, bool replace)
		{
			if(replace) ShowLog(lines);
			else foreach(string line in lines) output.AppendText((output.TextLength > 0 ? Environment.NewLine : "") + line);
		}

		private void Finish(LightmapBakeJob job, int exitcode)
		{
			string message;
			string[] log = job.Baker.Lines;
			bool ok = General.Map.FinishLightmapBake(job, exitcode, out message);
			bakesucceeded = ok;
			progress.Style = ProgressBarStyle.Continuous;
			progress.Value = (ok ? progress.Maximum : 0);
			SetResult(message);
			UpdateState();
			ShowLog(log);
			UpdateOutput(false, !ok);
			if(ok && closeonsuccess && !closing) Close();
		}

		private void SaveLog()
		{
			string path = NativeFileDialogs.Save(dialog =>
			{
				dialog.Title = "Save the baker log";
				dialog.Filter = "Text files (*.txt)|*.txt|All files|*.*";
				dialog.FileName = General.Map.Options.LevelName + "_lightmap_log.txt";
			});
			if(path == null) return;
			try { File.WriteAllText(path, output.Text); }
			catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException)
			{
				General.ShowErrorMessage("The log could not be saved: " + ex.Message, MessageBoxButtons.OK);
			}
		}

		private void ExportAtlas()
		{
			LightmapBakeCache bake;
			string error;
			byte[] lump = General.Map.ReadLightmapBakeLump(out bake, out error);
			if(lump == null)
			{
				General.ShowErrorMessage("The atlas can't be exported: " + error + ".", MessageBoxButtons.OK);
				return;
			}
			string path = NativeFileDialogs.Save(dialog =>
			{
				dialog.Title = "Export the lightmap atlas";
				dialog.Filter = "PNG images (*.png)|*.png";
				dialog.FileName = General.Map.Options.LevelName + "_lightmap.png";
			});
			if(path == null) return;
			Cursor = Cursors.WaitCursor;
			List<string> files;
			try { files = LightmapAtlasExport.Export(lump, path, out error); }
			finally { Cursor = Cursors.Default; }
			string written = (files.Count == 1 ? Path.GetFileName(files[0]) : files.Count + " pages, " + string.Join(", ", files.ConvertAll(Path.GetFileName)));
			General.WriteLogLine("Lightmap atlas export: " + (files.Count > 0 ? written : "nothing") + (error != null ? ", failed: " + error : ""));
			if(error != null) General.ShowErrorMessage("The atlas export failed: " + error + "." + (files.Count > 0 ? " Written before it: " + written + "." : ""), MessageBoxButtons.OK);
			else SetResult("Exported the lightmap atlas: " + written + ".");
		}

		private void CloseClick(object sender, EventArgs e)
		{
			if(runner.Running) runner.Cancel();
			else Close();
		}

		protected override void OnFormClosing(FormClosingEventArgs e)
		{
			if(runner.Running)
			{
				closing = true;
				try { runner.CancelAndWait(); }
				finally { closing = false; }
			}
			else
			{
				rows.CommitTypedNumbers();
			}
			if(!runner.Running && !lighting.ConfirmClose(this, "Bake Lightmaps", "Some ZDRayInfo values (the Lighting tab and Sky samples) aren't on the map yet. Apply them?"))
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
				runner.Dispose();
				tips.Dispose();
			}
			base.Dispose(disposing);
		}

		#endregion
	}
}
