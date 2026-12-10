#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Data;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Tools > Generated Textures: the map's generated pack entries, Remove Unused and Regenerate Stale
	internal sealed class GeneratedTexturesForm : Form
	{
		#region ================== Variables

		private readonly Label packlabel;
		private readonly ListView list;
		private readonly Label messagelabel;
		private readonly Button removebutton;
		private readonly Button regeneratebutton;
		private readonly Button folderbutton;
		private readonly Button editbutton;
		private readonly ToolTip tips = new ToolTip();
		internal string EditDefinition { get; private set; }
		private GeneratedPack pack;
		private List<GeneratedEntryStatus> statuses = new List<GeneratedEntryStatus>();

		#endregion

		#region ================== Constructor

		internal GeneratedTexturesForm()
		{
			Text = "Generated Textures";
			HelpRequested += (s, e) => { General.ShowHelp("gzdb/features/general/generated_textures.html"); e.Handled = true; };
			ShowInTaskbar = false;
			MinimizeBox = false;
			StartPosition = FormStartPosition.CenterParent;
			ClientSize = new Size(760, 420);
			MinimumSize = new Size(690, 300);

			packlabel = new Label { Location = new Point(12, 10), Size = new Size(736, 34), AutoEllipsis = true, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
			list = new ListView
			{
				Location = new Point(12, 48), Size = new Size(736, 268), View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false,
				Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
			};
			list.Columns.Add("Name", 80);
			list.Columns.Add("Kind", 50);
			list.Columns.Add("Source", 80);
			list.Columns.Add("Recipe", 190);
			list.Columns.Add("State", 150);
			list.Columns.Add("Users", 180);

			messagelabel = new Label
			{
				Location = new Point(12, 322), Size = new Size(736, 52), Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
				Text = "Users are updated by each bake and when a map is saved. Remove Unused keeps anything the open map shows or its undo history mentions; removed names are never reused. Only sector and sidedef textures count: a name used only in scripts or MAPINFO, or by a map that loads this pack as a plain resource, looks unused.",
			};

			removebutton = new Button { Text = "Remove Unused...", Location = new Point(12, 384), Width = 130, Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
			regeneratebutton = new Button { Text = "Regenerate Stale", Location = new Point(148, 384), Width = 130, Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
			folderbutton = new Button { Text = "Open Containing Folder", Location = new Point(284, 384), Width = 170, Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
			editbutton = new Button { Text = "Edit...", Location = new Point(460, 384), Width = 75, Enabled = false, Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
			Button close = new Button { Text = "Close", Location = new Point(673, 384), Width = 75, DialogResult = DialogResult.Cancel, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
			CancelButton = close;

			removebutton.Click += RemoveUnused;
			regeneratebutton.Click += RegenerateStale;
			folderbutton.Click += OpenFolder;
			list.SelectedIndexChanged += (sender, args) => editbutton.Enabled = SelectedComposite != null;
			editbutton.Click += (sender, args) =>
			{
				GeneratedEntry entry = SelectedComposite;
				if(entry == null) return;
				EditDefinition = entry.Definition;
				DialogResult = DialogResult.OK;
			};

			Controls.AddRange(new Control[] { packlabel, list, messagelabel, removebutton, regeneratebutton, folderbutton, editbutton, close });
			tips.SetToolTip(removebutton, "Remove the textures nothing uses from the pack, after a confirmation. Their names are never reused.");
			tips.SetToolTip(regeneratebutton, "Rebuild the stale textures from their sources. Light-baked ones need Bake Light into Textures instead.");
			tips.SetToolTip(folderbutton, "Show the generated pack in the file manager");
			tips.SetToolTip(editbutton, "Open the selected layered texture in the composite texture editor");
			RefreshList();
		}

		#endregion

		#region ================== Methods

		protected override void Dispose(bool disposing)
		{
			if(disposing) tips.Dispose();
			base.Dispose(disposing);
		}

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

		private GeneratedEntry SelectedComposite
		{
			get
			{
				if(pack == null || !pack.IsWritable || list.SelectedItems.Count == 0) return null;
				GeneratedEntry entry = (GeneratedEntry)list.SelectedItems[0].Tag;
				return entry.Definition != null && entry.Light == null ? entry : null;
			}
		}

		private void RefreshList()
		{
			Cursor.Current = Cursors.WaitCursor;
			pack = AlignedFlatBaker.OpenMapPack();
			statuses = pack != null && pack.Exists ? AlignedFlatBaker.Statuses(pack) : new List<GeneratedEntryStatus>();

			if(pack == null || !pack.Exists)
				packlabel.Text = "No generated pack yet. Use Bake Aligned Flat or New Composite Texture to create one.";
			else
				packlabel.Text = pack.Path + (pack.IsWritable ? "" : Environment.NewLine + pack.ReadOnlyReason);

			GeneratedUser openmap = AlignedFlatBaker.OpenMapUser;
			list.BeginUpdate();
			list.Items.Clear();
			foreach(GeneratedEntryStatus status in statuses)
			{
				GeneratedEntry entry = status.Entry;
				ListViewItem item = new ListViewItem(entry.Name) { Tag = entry };
				item.SubItems.Add(GeneratedFormats.Name(entry.Kind));
				item.SubItems.Add(entry.Light != null ? entry.Light.Base : entry.Recipe.SourceName);
				item.SubItems.Add(entry.IsClassicComposite ? "Flattened " + (entry.IsClassicWall ? "wall" : "flat") + " (" + GeneratedFormats.Name(entry.Recipe.Format) + ")"
					: entry.Light != null ? "Light baked (" + entry.Light.Records.Count + " surfaces)"
					: entry.Kind == GeneratedEntryKind.LightPatch ? "Light patch"
					: entry.Kind == GeneratedEntryKind.Composite ? "Layered TEXTURES definition" : GeneratedTexturesBookkeeping.DescribeRecipe(entry.Recipe));
				item.SubItems.Add(DescribeState(status));
				item.SubItems.Add(DescribeUse(status, openmap));
				if(status.State == GeneratedEntryState.Stale || status.State == GeneratedEntryState.SourceMissing) item.ForeColor = Color.DarkRed;
				else if(status.IsUnused) item.ForeColor = SystemColors.GrayText;
				list.Items.Add(item);
			}
			list.EndUpdate();

			bool writable = pack != null && pack.Exists && pack.IsWritable;
			removebutton.Enabled = writable && statuses.Any(s => s.IsUnused);
			regeneratebutton.Enabled = writable && statuses.Any(s => s.State == GeneratedEntryState.Stale);
			folderbutton.Enabled = pack != null && pack.Exists;
			Cursor.Current = Cursors.Default;
		}

		private static string DescribeState(GeneratedEntryStatus status)
		{
			switch(status.State)
			{
				case GeneratedEntryState.Current: return "current";
				case GeneratedEntryState.Stale: return "stale: " + status.Reason;
				case GeneratedEntryState.SourceMissing: return "missing: " + status.Reason;
				default: return status.Reason;
			}
		}

		private static string DescribeUse(GeneratedEntryStatus status, GeneratedUser openmap)
		{
			List<string> parts = new List<string>();
			string users = GeneratedTexturesBookkeeping.DescribeUsers(status.Entry, openmap);
			if(users.Length > 0) parts.Add(users);
			if(status.UsedByOpenMap && !status.Entry.Users.Contains(openmap)) parts.Add("open map (unsaved)");
			if(status.InHistory) parts.Add("undo history");
			if(status.UsedByRecipe) parts.Add("generated texture layer");
			return parts.Count > 0 ? string.Join("; ", parts) : "unused";
		}

		#endregion

		#region ================== Events

		private void RemoveUnused(object sender, EventArgs e)
		{
			List<string> names = GeneratedTexturesBookkeeping.Unused(statuses).Select(entry => entry.Name).ToList();
			if(names.Count == 0) return;
			string question = "Remove " + names.Count + " unused generated texture(s) from the pack?" + Environment.NewLine + Environment.NewLine
				+ string.Join(", ", names) + Environment.NewLine + Environment.NewLine + "Their names won't be given to another texture.";
			if(MessageBox.Show(this, question, Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;

			string error;
			if(!AlignedFlatBaker.RemoveEntries(pack, names, out error)) MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
			RefreshList();
		}

		private void RegenerateStale(object sender, EventArgs e)
		{
			List<GeneratedEntryStatus> stale = statuses.Where(s => s.State == GeneratedEntryState.Stale).ToList();
			List<string> lit = stale.Where(s => s.Entry.Light != null).Select(s => s.Entry.Name).ToList();
			List<string> names = stale.Where(s => s.Entry.Light == null).Select(s => s.Entry.Name).ToList();
			if(lit.Count > 0)
				MessageBox.Show(this, LightStaleMessage(lit), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
			if(names.Count == 0) return;
			string error;
			if(!AlignedFlatBaker.Regenerate(pack, names, out error)) MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
			RefreshList();
		}

		internal static string LightStaleMessage(ICollection<string> names)
		{
			return "Regenerate Stale skips " + names.Count + " light-baked texture(s): " + string.Join(", ", names) + "." + Environment.NewLine + Environment.NewLine
				+ "Run Tools > Bake Light into Textures again on their surfaces. A reshaped surface has no matching record, so the bake skips it "
				+ "and Restore Baked Textures lists it instead: give it its base texture (the Source column) by hand first.";
		}

		private void OpenFolder(object sender, EventArgs e)
		{
			try
			{
				if(Environment.OSVersion.Platform == PlatformID.Unix)
					Process.Start(new ProcessStartInfo("xdg-open", "\"" + Path.GetDirectoryName(pack.Path).Replace("\"", "\\\"") + "\"") { UseShellExecute = false });
				else
					Process.Start("explorer.exe", "/select,\"" + pack.Path + "\"");
			}
			catch(Exception ex) when(ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException || ex is FileNotFoundException)
			{
				MessageBox.Show(this, "The folder couldn't be opened: " + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
			}
		}

		#endregion
	}
}
