#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Compilers;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// The baker list of Bake Lightmaps and Bake Light into Textures: picks the active ZDRay build, adds and
	// removes builds, and says what the active one ignores on the open map
	internal sealed class LightmapBakerPicker : TableLayoutPanel
	{
		#region ================== Constants

		public const string RELEASES_URL = "https://github.com/Combinebobnt/ZDRay/releases";
		private const int NOTICE_WIDTH = 560;

		#endregion

		#region ================== Item

		private sealed class Item
		{
			public string Key; // an entry's name, or LightmapBakeSettings.BUNDLED
			public string Path;
			public bool Exists;
			public string Label;
			public override string ToString() { return Label; }
		}

		#endregion

		#region ================== Variables

		private readonly ComboBox combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 250, Margin = new Padding(3, 4, 3, 3) };
		private readonly Button add = new Button { Text = "Add...", AutoSize = true };
		private readonly Button remove = new Button { Text = "Remove", AutoSize = true };
		private readonly Label notice = new Label { AutoSize = true, MaximumSize = new Size(NOTICE_WIDTH, 0), Margin = new Padding(3, 3, 3, 0), Visible = false };
		private readonly LinkLabel link = new LinkLabel { Text = "Get the fork build...", AutoSize = true, Margin = new Padding(6, 8, 3, 3), Visible = false };
		private readonly ToolTip tips;
		// Each build's answer by path, so a reload relabels at once and only new builds are asked
		private readonly Dictionary<string, LightmapBakerFeatures> probed = new Dictionary<string, LightmapBakerFeatures>(StringComparer.Ordinal);
		private Task<Dictionary<string, LightmapBakerFeatures>> probe;
		private bool loading;
		private bool busy;

		#endregion

		#region ================== Events

		// The active baker changed: another entry was picked, or one was added or removed
		public event Action ActiveChanged;

		#endregion

		#region ================== Constructor

		public LightmapBakerPicker(ToolTip tips)
		{
			this.tips = tips;
			ColumnCount = 1;
			RowCount = 2;
			AutoSize = true;
			AutoSizeMode = AutoSizeMode.GrowAndShrink;
			Margin = new Padding(0, 0, 0, 6);
			RowStyles.Add(new RowStyle(SizeType.AutoSize));
			RowStyles.Add(new RowStyle(SizeType.AutoSize));

			FlowLayoutPanel list = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
			list.Controls.Add(new Label { Text = "Baker:", AutoSize = true, Margin = new Padding(3, 8, 3, 3) });
			list.Controls.Add(combo);
			list.Controls.Add(add);
			list.Controls.Add(remove);
			list.Controls.Add(link); // beside the buttons: under the notice it would be cut off where the height is fixed
			Controls.Add(list, 0, 0);
			Controls.Add(notice, 0, 1);

			combo.SelectedIndexChanged += delegate { Picked(); };
			add.Click += delegate { Add(); };
			remove.Click += delegate { Remove(); };
			link.LinkClicked += delegate { General.OpenWebsite(RELEASES_URL); };
			tips.SetToolTip(add, "Adds a ZDRay executable to the list and makes it the active baker");
			tips.SetToolTip(remove, "Takes the selected ZDRay build off the list. The file itself stays.");
			tips.SetToolTip(link, "Opens the ZDRay fork's releases page (" + RELEASES_URL + "). Add the downloaded executable to this list.");

			Reload();
		}

		#endregion

		#region ================== Methods

		private static LightmapBakeSettings Settings { get { return General.Settings.LightmapBake; } }

		// Locks the list while a bake runs. Each control is disabled itself, since on Mono a Remove that was already
		// disabled kept painting as enabled once only its parent was disabled.
		public bool Busy
		{
			get { return busy; }
			set
			{
				if(busy == value) return;
				busy = value;
				combo.Enabled = !value;
				add.Enabled = !value;
				link.Enabled = !value;
				UpdateSelection();
				remove.Invalidate();
			}
		}

		// Fills the list from the settings and asks the builds not asked yet which kind they are
		public void Reload()
		{
			Fill();
			List<string> unknown = combo.Items.Cast<Item>().Where(i => i.Exists && !probed.ContainsKey(i.Path)).Select(i => i.Path).Distinct().ToList();
			if(unknown.Count == 0) return;
			Task<Dictionary<string, LightmapBakerFeatures>> started = Task.Run(() => unknown.ToDictionary(p => p, p => LightmapBakerFeatures.Probe(p)));
			probe = started;
			started.ContinueWith(t => Probed(started));
		}

		private void Fill()
		{
			loading = true;
			try
			{
				combo.Items.Clear();
				string active = Settings.ResolvedName;
				foreach(LightmapBakerEntry choice in Settings.Choices())
				{
					Item item = new Item { Key = choice.Name, Path = choice.Path, Exists = File.Exists(choice.Path) };
					LightmapBakerFeatures features;
					probed.TryGetValue(item.Path, out features);
					item.Label = LightmapBakeSettings.ChoiceLabel(item.Key, item.Exists, features);
					combo.Items.Add(item);
					if(item.Key == active) combo.SelectedItem = item;
				}
			}
			finally { loading = false; }
			UpdateSelection();
		}

		// A probe that ends before this control has a handle is picked up in OnHandleCreated
		private void Probed(Task<Dictionary<string, LightmapBakerFeatures>> finished)
		{
			try
			{
				if(IsDisposed || !IsHandleCreated || finished.IsFaulted) return;
				BeginInvoke((Action)delegate
				{
					if(IsDisposed) return;
					foreach(KeyValuePair<string, LightmapBakerFeatures> p in finished.Result) probed[p.Key] = p.Value;
					Fill();
				});
			}
			catch(InvalidOperationException) { } // the dialog closed meanwhile
		}

		protected override void OnHandleCreated(EventArgs e)
		{
			base.OnHandleCreated(e);
			if(probe != null && probe.IsCompleted) Probed(probe);
		}

		private void UpdateSelection()
		{
			Item item = combo.SelectedItem as Item;
			remove.Enabled = (!busy && item != null && item.Key != LightmapBakeSettings.BUNDLED);
			tips.SetToolTip(combo, item != null ? item.Path : "No ZDRay build is on the list. Add one, or get the fork build.");
		}

		private void Picked()
		{
			Item item = combo.SelectedItem as Item;
			if(loading || item == null) return;
			Settings.Active = item.Key;
			UpdateSelection();
			if(ActiveChanged != null) ActiveChanged();
		}

		private void Add()
		{
			string chosen = NativeFileDialogs.Open(dialog =>
			{
				string current = Settings.BakerPath;
				dialog.Title = "Select a ZDRay executable";
				dialog.Filter = (Environment.OSVersion.Platform == PlatformID.Win32NT ? "Programs (*.exe)|*.exe|All files|*.*" : "All files|*");
				if(File.Exists(current)) dialog.InitialDirectory = Path.GetDirectoryName(current);
			});
			if(chosen == null) return;
			Settings.Active = Settings.AddBaker(chosen).Name;
			Reload();
			if(ActiveChanged != null) ActiveChanged();
		}

		private void Remove()
		{
			Item item = combo.SelectedItem as Item;
			if(busy || item == null || item.Key == LightmapBakeSettings.BUNDLED) return;
			Settings.RemoveBaker(item.Key);
			Reload();
			if(ActiveChanged != null) ActiveChanged();
		}

		// The line under the list: what the active baker ignores on this map (null for nothing), and
		// whether to offer the fork's download beside it
		public void SetNotice(string ignored, bool offerfork)
		{
			notice.Text = ignored ?? string.Empty;
			notice.Visible = (ignored != null);
			tips.SetToolTip(notice, ignored);
			link.Visible = offerfork;
		}

		#endregion
	}
}
