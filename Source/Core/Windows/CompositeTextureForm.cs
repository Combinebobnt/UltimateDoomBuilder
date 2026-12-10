using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.ZDoom;

namespace CodeImp.DoomBuilder.Windows
{
	internal sealed class CompositeTextureForm : Form
	{
		private sealed class Canvas : Panel
		{
			internal Canvas() { DoubleBuffered = true; ResizeRedraw = true; }
		}

		private readonly CompositeTexture model;
		private readonly MapOptions mapoptions;
		private readonly string sourcepath, mapname;
		private readonly Canvas canvas = new Canvas { Dock = DockStyle.Fill, BackColor = SystemColors.AppWorkspace };
		private readonly ListBox layers = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
		private readonly PropertyGrid layergrid = Grid();
		private readonly Label packlabel = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
		private readonly Label status = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
		private readonly Button add, remove, up, down, hide, browse, save;
		private readonly ToolTip tips = new ToolTip();
		private readonly WeakReference previewresources = new WeakReference(null);
		private Bitmap preview;
		private string packpath, originalpack, previousDefinition, savedname, message, previewerror;
		private bool packchosen, saving, dirty;
		private CompositeLayer dragged;
		private Point dragstart, dragoffset;

		internal CompositeTextureForm(CompositeTexture model, string previousDefinition = null)
		{
			this.model = model ?? throw new ArgumentNullException(nameof(model));
			this.previousDefinition = previousDefinition;
			if(previousDefinition != null) savedname = model.Name;
			mapoptions = General.Map.Options;
			mapname = mapoptions.CurrentName;
			sourcepath = General.Map.SourcePathName;
			originalpack = mapoptions.GeneratedTextures.PackPath;
			packpath = AlignedFlatBaker.PackPath;
			packchosen = AlignedFlatBaker.HasPack;

			Text = "Composite Texture";
			HelpRequested += (s, e) => { General.ShowHelp("gzdb/features/general/generated_textures.html"); e.Handled = true; };
			ShowInTaskbar = false;
			StartPosition = FormStartPosition.CenterParent;
			ClientSize = new Size(840, 510);
			MinimumSize = new Size(680, 410);

			TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(6), ColumnCount = 2, RowCount = 4 };
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
			layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, Math.Max(38, status.Font.Height * 3 + 8))); // status: three lines of notes
			Controls.Add(layout);
			layout.Controls.Add(canvas, 0, 0);
			tips.SetToolTip(canvas, "Drag to move the selected layer. Edit its X and Y in the Layers tab for an exact position.");
			canvas.Paint += PaintCanvas;
			canvas.MouseDown += StartDrag;
			canvas.MouseMove += MoveDrag;
			canvas.MouseUp += delegate { canvas.Capture = false; };
			canvas.MouseCaptureChanged += delegate { if(!canvas.Capture) dragged = null; };

			TabControl tabs = new TabControl { Dock = DockStyle.Fill };
			layout.Controls.Add(tabs, 1, 0);
			TabPage layerpage = new TabPage("Layers");
			TabPage texturepage = new TabPage("Texture");
			tabs.TabPages.Add(layerpage);
			tabs.TabPages.Add(texturepage);
			PropertyGrid texturegrid = Grid();
			texturegrid.SelectedObject = model;
			texturepage.Controls.Add(texturegrid);
			texturegrid.PropertyValueChanged += delegate { Changed(); };

			TableLayoutPanel sidebar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
			sidebar.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
			sidebar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
			sidebar.RowStyles.Add(new RowStyle(SizeType.Percent, 70));
			layerpage.Controls.Add(sidebar);
			sidebar.Controls.Add(layers, 0, 0);
			FlowLayoutPanel tools = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
			sidebar.Controls.Add(tools, 0, 1);
			add = ActionButton(tools, "Add...", delegate { AddLayer(); });
			remove = ActionButton(tools, "Remove", delegate { ChangeOrder(0); });
			up = ActionButton(tools, "Up", delegate { ChangeOrder(-1); });
			down = ActionButton(tools, "Down", delegate { ChangeOrder(1); });
			hide = ActionButton(tools, "Hide", delegate {
				if(SelectedLayer == null) return;
				SelectedLayer.Hidden = !SelectedLayer.Hidden;
				RefreshLayers(layers.SelectedIndex);
				Changed();
			});
			tips.SetToolTip(layers, "Layers are drawn in list order. The last visible layer is on top.");
			tips.SetToolTip(hide, "Hidden layers are omitted from the saved texture.");
			sidebar.Controls.Add(layergrid, 0, 2);
			layergrid.PropertyValueChanged += delegate {
				CompositeLayer layer = SelectedLayer;
				if(layer != null)
				{
					layers.Items[layers.SelectedIndex] = LayerCaption(layer);
					hide.Text = layer.Hidden ? "Show" : "Hide";
				}
				Changed();
			};
			layers.SelectedIndexChanged += delegate { SelectLayer(); };

			if(model.SkippedKeywords.Count > 0)
			{
				Label warning = new Label { Dock = DockStyle.Fill, AutoSize = true, Text = "Dropped from the source definition: " + string.Join(", ", model.SkippedKeywords) };
				layout.Controls.Add(warning, 0, 1);
				layout.SetColumnSpan(warning, 2);
			}
			TableLayoutPanel packrow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, AutoSize = true };
			packrow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			packrow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
			packrow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
			layout.Controls.Add(packrow, 0, 2);
			layout.SetColumnSpan(packrow, 2);
			packrow.Controls.Add(packlabel, 0, 0);
			browse = ActionButton(packrow, "Choose Pack...", delegate { ChoosePack(); });
			save = ActionButton(packrow, "Save", delegate { SaveComposite(); });
			layout.Controls.Add(status, 0, 3);
			layout.SetColumnSpan(status, 2);

			RefreshLayers(model.Layers.Count - 1);
			RefreshPreview();
			Shown += delegate { Application.Idle += CheckResources; };
		}

		private static PropertyGrid Grid()
		{
			return new PropertyGrid { Dock = DockStyle.Fill, ToolbarVisible = false, PropertySort = PropertySort.Alphabetical };
		}

		private static Button ActionButton(Control parent, string caption, EventHandler action)
		{
			Button button = new Button { Text = caption, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
			button.Click += action;
			parent.Controls.Add(button);
			return button;
		}

		private bool SameMap
		{
			get
			{
				// A map switch within the same WAD reuses its MapManager, but replaces its options.
				MapManager map = General.Map;
				return map != null && !map.IsDisposed && map.Options == mapoptions && map.Options.CurrentName == mapname
					&& map.SourcePathName == sourcepath && map.Data != null && !map.Data.IsDisposed;
			}
		}

		private CompositeLayer SelectedLayer
		{
			get { int i = layers.SelectedIndex; return i < 0 || i >= model.Layers.Count ? null : model.Layers[i]; }
		}

		private static string LayerCaption(CompositeLayer layer) { return layer.Name + (layer.Hidden ? " (hidden)" : ""); }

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

		private void RefreshLayers(int index)
		{
			layers.BeginUpdate();
			layers.Items.Clear();
			foreach(CompositeLayer layer in model.Layers) layers.Items.Add(LayerCaption(layer));
			layers.SelectedIndex = Math.Min(index, layers.Items.Count - 1);
			layers.EndUpdate();
			SelectLayer();
		}

		private void SelectLayer()
		{
			CompositeLayer layer = SelectedLayer;
			layergrid.SelectedObject = layer;
			remove.Enabled = hide.Enabled = layer != null;
			up.Enabled = layers.SelectedIndex > 0;
			down.Enabled = layer != null && layers.SelectedIndex < model.Layers.Count - 1;
			hide.Text = layer != null && layer.Hidden ? "Show" : "Hide";
			canvas.Invalidate();
		}

		private void AddLayer()
		{
			if(!SameMap) return;
			string name = TextureBrowserForm.Browse(this, null, false);
			if(!SameMap || string.IsNullOrEmpty(name) || name == "-") return;
			model.Layers.Add(new CompositeLayer { Name = name, Source = CompositeLayerSource.Wall });
			RefreshLayers(model.Layers.Count - 1);
			Changed();
		}

		// A zero step removes the selection rather than moving it.
		private void ChangeOrder(int step)
		{
			int index = layers.SelectedIndex;
			int target = index + step;
			CompositeLayer layer = SelectedLayer;
			if(layer == null || target < 0 || target >= model.Layers.Count) return;
			model.Layers.RemoveAt(index);
			if(step != 0) model.Layers.Insert(target, layer);
			RefreshLayers(target);
			Changed();
		}

		private void Changed()
		{
			dirty = true;
			message = null;
			RefreshPreview();
		}

		private void CheckResources(object sender, EventArgs e)
		{
			if(saving || IsDisposed) return;
			DataManager resources = SameMap ? General.Map.Data : null;
			if(!ReferenceEquals(previewresources.Target, resources) || (resources == null && preview != null)) RefreshPreview();
			else if(tips.GetToolTip(save) != (SaveRefusal() ?? string.Empty)) UpdateStatus();
		}

		private void RefreshPreview()
		{
			if(preview != null) { preview.Dispose(); preview = null; }
			previewerror = null;
			previewresources.Target = SameMap ? General.Map.Data : null;
			if(SameMap)
			{
				try { preview = model.CreatePreview(General.Map.Config.GeneratedTextures != GeneratedOutputFormat.ZDoom); }
				catch(Exception ex) { previewerror = "Preview: " + ex.Message; }
			}
			canvas.Invalidate();
			UpdateStatus();
		}

		private RectangleF PreviewBounds()
		{
			if(preview == null || canvas.ClientSize.Width <= 12 || canvas.ClientSize.Height <= 12) return RectangleF.Empty;
			float zoom = Math.Min((canvas.ClientSize.Width - 12f) / preview.Width, (canvas.ClientSize.Height - 12f) / preview.Height);
			float w = preview.Width * zoom, h = preview.Height * zoom;
			return new RectangleF((canvas.ClientSize.Width - w) / 2, (canvas.ClientSize.Height - h) / 2, w, h);
		}

		private void PaintCanvas(object sender, PaintEventArgs e)
		{
			RectangleF bounds = PreviewBounds();
			if(bounds.IsEmpty) return;
			using(HatchBrush background = new HatchBrush(HatchStyle.LargeCheckerBoard, Color.LightGray, Color.White))
				e.Graphics.FillRectangle(background, bounds);
			e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
			e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
			e.Graphics.DrawImage(preview, bounds, new RectangleF(0, 0, preview.Width, preview.Height), GraphicsUnit.Pixel);
		}

		private void StartDrag(object sender, MouseEventArgs e)
		{
			CompositeLayer layer = SelectedLayer;
			if(e.Button != MouseButtons.Left || layer == null || layer.Hidden || !PreviewBounds().Contains(e.Location)) return;
			dragged = layer;
			dragstart = e.Location;
			dragoffset = new Point(layer.X, layer.Y);
			canvas.Capture = true;
		}

		private void MoveDrag(object sender, MouseEventArgs e)
		{
			RectangleF bounds = PreviewBounds();
			if(dragged == null || bounds.IsEmpty) return;
			double zoom = bounds.Width / preview.Width;
			int x = (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, dragoffset.X + Math.Round((e.X - dragstart.X) / zoom)));
			int y = (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, dragoffset.Y + Math.Round((e.Y - dragstart.Y) / zoom)));
			if(dragged.X == x && dragged.Y == y) return;
			dragged.X = x;
			dragged.Y = y;
			layergrid.Refresh();
			Changed();
		}

		private string SaveRefusal()
		{
			if(!SameMap) return "The original map is no longer open here. Reopen the editor for the current map.";
			string outputRefusal = ClassicComposite.OutputRefusal(model, General.Map.Config.GeneratedTextures, General.Map.Config.BaseGame);
			if(outputRefusal != null) return outputRefusal;
			if(mapoptions.GeneratedTextures.PackPath != originalpack) return "This map's generated pack changed. Reopen the editor before saving.";
			if(savedname != null && !string.Equals(model.Name, savedname, StringComparison.OrdinalIgnoreCase))
				return "A saved composite cannot be renamed. Restore its name: " + savedname;
			if(!model.NullTexture && !model.Layers.Exists(l => !l.Hidden)) return "Add a visible layer before saving.";
			return previewerror;
		}

		private void UpdateStatus()
		{
			string reason = SaveRefusal();
			save.Enabled = !saving && reason == null;
			browse.Enabled = !saving && SameMap && string.IsNullOrEmpty(originalpack) && previousDefinition == null;
			add.Enabled = !saving && SameMap;
			packlabel.Text = "Pack: " + (string.IsNullOrEmpty(packpath) ? "(choose on Save)" : packpath);
			bool approximate = model.Layers.Exists(l => !l.Hidden && (l.RenderStyle == TexturePathRenderStyle.COPY_ALPHA
				|| l.RenderStyle == TexturePathRenderStyle.COPY_NEW_ALPHA || l.RenderStyle == TexturePathRenderStyle.OVERLAY));
			bool classic = SameMap && General.Map.Config.GeneratedTextures != GeneratedOutputFormat.ZDoom;
			status.Text = reason ?? message ?? "Select a layer and drag on the preview to move it.";
			if(classic && reason == null)
			{
				bool vanilla = General.Map.Config.GeneratedTextures == GeneratedOutputFormat.Vanilla;
				if(vanilla && model.Height > 128) status.Text += Environment.NewLine + "Vanilla walls over 128 pixels can render incorrectly.";
				else status.Text += Environment.NewLine + (vanilla ? "Palette output: load with -merge (doom.exe needs a merge utility)." : "Palette output: load with -file.");
				if(model.Namespace != TextureNamespace.FLAT && (model.Width & (model.Width - 1)) != 0)
					status.Text += " Classic solid walls can clip non-power-of-two widths.";
				if(model.XScale != 0f && model.XScale != 1f || model.YScale != 0f && model.YScale != 1f
					|| model.WorldPanning || model.XOffset != 0 || model.YOffset != 0)
					status.Text += " Texture scale, offsets and WorldPanning are not exported.";
			}
			// On classic output the note joins the palette line, since the status row fits two lines
			if(approximate) status.Text += (classic && reason == null ? " " : Environment.NewLine) + (classic ? "Overlay and copy-alpha styles are flattened as UDB's preview approximates them."
				: "Overlay and copy-alpha styles are approximated in UDB's preview.");
			// A disabled button may not receive mouse events; the visible status line carries the same reason.
			tips.SetToolTip(save, reason ?? string.Empty);
			if(tips.GetToolTip(status) != status.Text) tips.SetToolTip(status, status.Text);
		}

		private bool ChoosePack()
		{
			if(!SameMap || !string.IsNullOrEmpty(originalpack) || previousDefinition != null) return false;
			string path = AlignedFlatBaker.ChoosePack(this, packpath);
			if(!SameMap || string.IsNullOrEmpty(path)) return false;
			string refusal = AlignedFlatBaker.PackRefusal(path);
			if(refusal != null)
			{
				General.ShowWarningMessage(refusal, MessageBoxButtons.OK);
				return false;
			}
			packpath = path;
			packchosen = true;
			message = null;
			UpdateStatus();
			return true;
		}

		private void SaveComposite()
		{
			if(saving || SaveRefusal() != null) { UpdateStatus(); return; }
			if(model.Layers.Exists(l => l.Hidden) && MessageBox.Show(this,
				"Hidden layers will not be in the saved definition. Save only the visible layers?", Text,
				MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
			if(!packchosen && !ChoosePack()) return;
			if(SaveRefusal() != null) { UpdateStatus(); return; }
			saving = true;
			Enabled = false;
			UseWaitCursor = true;
			try
			{
				string error, definition = model.Write(General.Map.Config.GeneratedTextures != GeneratedOutputFormat.ZDoom);
				if(AlignedFlatBaker.SaveComposite(packpath, model.Name, definition, previousDefinition, out error))
				{
					previousDefinition = definition;
					savedname = model.Name;
					originalpack = mapoptions.GeneratedTextures.PackPath;
					dirty = false;
					message = "Saved " + model.Name + " to " + packpath;
				}
				else message = error;
			}
			catch(Exception ex) { message = "Save failed: " + ex.Message; }
			finally
			{
				UseWaitCursor = false;
				saving = false;
				Enabled = true;
				RefreshPreview();
			}
		}

		protected override void OnFormClosing(FormClosingEventArgs e)
		{
			if(saving || (dirty && e.CloseReason == CloseReason.UserClosing && MessageBox.Show(this,
				"Discard unsaved composite changes?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)) e.Cancel = true;
			base.OnFormClosing(e);
		}

		protected override void Dispose(bool disposing)
		{
			if(disposing)
			{
				Application.Idle -= CheckResources;
				if(preview != null) { preview.Dispose(); preview = null; }
				tips.Dispose();
			}
			base.Dispose(disposing);
		}
	}
}
