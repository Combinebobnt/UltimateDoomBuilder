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
		private GeneratedPack pack;
		private List<GeneratedEntryStatus> statuses = new List<GeneratedEntryStatus>();

		#endregion

		#region ================== Constructor

		internal GeneratedTexturesForm()
		{
			Text = "Generated Textures";
			ShowInTaskbar = false;
			MinimizeBox = false;
			StartPosition = FormStartPosition.CenterParent;
			ClientSize = new Size(760, 420);
			MinimumSize = new Size(560, 300);

			packlabel = new Label { Location = new Point(12, 10), Size = new Size(736, 34), AutoEllipsis = true, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
			list = new ListView
			{
				Location = new Point(12, 48), Size = new Size(736, 268), View = View.Details, FullRowSelect = true, HideSelection = false,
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
			Button close = new Button { Text = "Close", Location = new Point(673, 384), Width = 75, DialogResult = DialogResult.Cancel, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
			CancelButton = close;

			removebutton.Click += RemoveUnused;
			regeneratebutton.Click += RegenerateStale;
			folderbutton.Click += OpenFolder;

			Controls.AddRange(new Control[] { packlabel, list, messagelabel, removebutton, regeneratebutton, folderbutton, close });
			RefreshList();
		}

		#endregion

		#region ================== Methods

		private void RefreshList()
		{
			Cursor.Current = Cursors.WaitCursor;
			pack = AlignedFlatBaker.OpenMapPack();
			statuses = pack != null && pack.Exists ? AlignedFlatBaker.Statuses(pack) : new List<GeneratedEntryStatus>();

			if(pack == null || !pack.Exists)
				packlabel.Text = "This map has no generated texture pack yet. Bake Aligned Flat (Sectors menu) makes one.";
			else
				packlabel.Text = pack.Path + (pack.IsWritable ? "" : Environment.NewLine + pack.ReadOnlyReason);

			GeneratedUser openmap = AlignedFlatBaker.OpenMapUser;
			list.BeginUpdate();
			list.Items.Clear();
			foreach(GeneratedEntryStatus status in statuses)
			{
				GeneratedEntry entry = status.Entry;
				ListViewItem item = new ListViewItem(entry.Name);
				item.SubItems.Add(GeneratedFormats.Name(entry.Kind));
				item.SubItems.Add(entry.Recipe.SourceName);
				item.SubItems.Add(GeneratedTexturesBookkeeping.DescribeRecipe(entry.Recipe));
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
			List<string> names = statuses.Where(s => s.State == GeneratedEntryState.Stale).Select(s => s.Entry.Name).ToList();
			if(names.Count == 0) return;
			string error;
			if(!AlignedFlatBaker.Regenerate(pack, names, out error)) MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
			RefreshList();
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
