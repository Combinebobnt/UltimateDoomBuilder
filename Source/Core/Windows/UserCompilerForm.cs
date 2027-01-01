#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Config;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Adds a user script compiler, or edits one added earlier; files are written on OK
	internal sealed class UserCompilerForm : DelayedForm
	{
		#region ================== Variables

		private readonly string editslug;
		private readonly List<string> basekeys;
		private readonly TextBox name;
		private readonly TextBox program;
		private readonly ComboBox basedon;
		private readonly ComboBox iface;
		private readonly TextBox includedir;
		private readonly Label targets;
		private readonly TableLayoutPanel layout;
		private string resultkey;

		#endregion

		#region ================== Properties

		// The script configuration key of the added or edited compiler
		public string ResultKey { get { return resultkey; } }

		#endregion

		#region ================== Constructor

		// editing: a user compiler with a slug (UserCompilers.SlugOf), or null to add one
		public UserCompilerForm(CompilerInfo editing = null)
		{
			editslug = UserCompilers.SlugOf(editing);
			UserCompilerSpec spec = null;
			if(editslug != null)
			{
				ScriptConfiguration scfg;
				General.ScriptConfigs.TryGetValue(UserCompilers.ScriptKey(editslug), out scfg);
				spec = UserCompilers.ReadSpec(editing, scfg, UserCompilers.ScriptFile(General.UserScriptsPath, editslug));
			}

			Text = editslug != null ? "Edit Script Compiler" : "Add Script Compiler";
			FormBorderStyle = FormBorderStyle.Sizable;
			MaximizeBox = false;
			MinimizeBox = false;
			ShowInTaskbar = false;
			StartPosition = FormStartPosition.CenterParent;
			AutoScaleMode = AutoScaleMode.Font;
			ClientSize = new Size(560, 250);
			MinimumSize = new Size(480, 280);

			layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(8), ColumnCount = 3, RowCount = 8 };
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

			name = new CodeImp.DoomBuilder.Controls.MenuSafeTextBox { Dock = DockStyle.Fill };
			name.TextChanged += delegate { UpdateTargets(); };
			AddRow(layout, 0, "Name:", name, null);

			program = new CodeImp.DoomBuilder.Controls.MenuSafeTextBox { Dock = DockStyle.Fill };
			Button programbrowse = new Button { Text = "Browse...", Width = 80 };
			programbrowse.Click += programbrowse_Click;
			AddRow(layout, 1, "Program:", program, programbrowse);

			basekeys = UserCompilers.BundledBaseKeys();
			basekeys.Sort(StringComparer.Ordinal);
			basedon = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
			foreach(string key in basekeys) basedon.Items.Add(General.CompiledScriptConfigs[key].Description);
			basedon.SelectedIndexChanged += basedon_SelectedIndexChanged;
			AddRow(layout, 2, "Based on:", basedon, null);

			iface = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, Anchor = AnchorStyles.Left };
			iface.Items.AddRange(UserCompilers.InterfaceLabels);
			AddRow(layout, 3, "Interface:", iface, null);

			includedir = new CodeImp.DoomBuilder.Controls.MenuSafeTextBox { Dock = DockStyle.Fill };
			Button includebrowse = new Button { Text = "Browse...", Width = 80 };
			includebrowse.Click += includebrowse_Click;
			AddRow(layout, 4, "Include folder:", includedir, includebrowse);

			Label hint = new Label
			{
				Text = "Based on: the script configuration whose highlighting, keywords and compiler arguments this compiler uses.\n"
					+ "Include folder (optional): passed to the compiler with -I; its files are not looked up in the map's resources.",
				ForeColor = SystemColors.GrayText, AutoSize = true, MaximumSize = new Size(540, 0), Margin = new Padding(3, 6, 3, 3)
			};
			layout.Controls.Add(hint, 0, 5);
			layout.SetColumnSpan(hint, 3);

			// Fixed four-line height: two long paths wrap, and a label that grew while typing pushed OK and Cancel out of view
			targets = new Label { ForeColor = SystemColors.GrayText, AutoSize = false, Dock = DockStyle.Fill, Margin = new Padding(3, 6, 3, 3) };
			targets.Height = targets.Font.Height * 4 + 4;
			layout.Controls.Add(targets, 0, 6);
			layout.SetColumnSpan(targets, 3);

			FlowLayoutPanel buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
			Button cancel = new Button { Text = "Cancel", Width = 90, DialogResult = DialogResult.Cancel };
			Button ok = new Button { Text = "OK", Width = 90 };
			ok.Click += ok_Click;
			buttons.Controls.Add(cancel);
			buttons.Controls.Add(ok);
			layout.Controls.Add(buttons, 0, 7);
			layout.SetColumnSpan(buttons, 3);

			for(int i = 0; i < 7; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			Controls.Add(layout);
			AcceptButton = ok;
			CancelButton = cancel;

			if(spec != null)
			{
				name.Text = spec.Name;
				program.Text = spec.Program;
				basedon.SelectedIndex = basekeys.IndexOf(spec.BasedOn);
				basedon.Enabled = false;
				iface.SelectedIndex = Array.IndexOf(UserCompilers.Interfaces, spec.Interface);
				includedir.Text = spec.IncludeDir;
			}
			else if(basekeys.Count > 0)
			{
				int index = basekeys.IndexOf(UserCompilers.MapScriptKey() ?? "");
				basedon.SelectedIndex = index >= 0 ? index : 0;
			}
			UpdateTargets();
		}

		private static void AddRow(TableLayoutPanel layout, int row, string label, Control control, Control extra)
		{
			layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
			layout.Controls.Add(control, 1, row);
			if(extra != null) layout.Controls.Add(extra, 2, row);
			else layout.SetColumnSpan(control, 2);
		}

		#endregion

		#region ================== Methods

		private void UpdateTargets()
		{
			string slug = editslug ?? UserCompilers.MakeSlug(name.Text);
			targets.Text = slug == null ? "Files: (enter a name)"
				: "Files: " + UserCompilers.CompilerFile(General.UserCompilersPath, slug) + "\n       " + UserCompilers.ScriptFile(General.UserScriptsPath, slug);
		}

		// Grow the window to the layout's height once shown, so OK and Cancel stay visible with large fonts
		private void FitHeight()
		{
			if(layout == null) return;
			int need = layout.GetPreferredSize(new Size(layout.ClientSize.Width, 0)).Height;
			if(need > ClientSize.Height) ClientSize = new Size(ClientSize.Width, need);
		}

		protected override void OnShown(EventArgs e)
		{
			base.OnShown(e);
			FitHeight();
		}

		private UserCompilerSpec MakeSpec()
		{
			return new UserCompilerSpec
			{
				Name = name.Text.Trim(),
				Program = program.Text.Trim(),
				Interface = iface.SelectedIndex >= 0 ? UserCompilers.Interfaces[iface.SelectedIndex] : "",
				BasedOn = basedon.SelectedIndex >= 0 ? basekeys[basedon.SelectedIndex] : "",
				IncludeDir = includedir.Text.Trim()
			};
		}

		#endregion

		#region ================== Events

		private void basedon_SelectedIndexChanged(object sender, EventArgs e)
		{
			if(editslug != null || basedon.SelectedIndex < 0) return;
			CompilerInfo basecompiler = General.CompiledScriptConfigs[basekeys[basedon.SelectedIndex]].Compiler;
			int index = basecompiler != null ? Array.IndexOf(UserCompilers.Interfaces, basecompiler.ProgramInterface) : -1;
			// No bundled base uses GDCC, so keep that choice while the base stays ACS
			bool keepgdcc = iface.SelectedIndex >= 0 && UserCompilers.Interfaces[iface.SelectedIndex] == UserCompilers.GDCC_INTERFACE
				&& basecompiler != null && basecompiler.ProgramInterface == "AccCompiler";
			if(keepgdcc) return;
			iface.SelectedIndex = index >= 0 ? index : 0;
		}

		private void programbrowse_Click(object sender, EventArgs e)
		{
			string path = NativeFileDialogs.Open(dialog =>
			{
				dialog.Title = "Compiler program";
				dialog.Filter = "All files|*.*";
				try
				{
					string dir = Path.GetDirectoryName(program.Text.Trim());
					if(!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dialog.InitialDirectory = dir;
				}
				catch(Exception) { } // a typed path .NET can't parse just opens the default folder
			}, this);
			if(path != null) program.Text = path;
		}

		private void includebrowse_Click(object sender, EventArgs e)
		{
			using(FolderBrowserDialog dialog = new FolderBrowserDialog())
			{
				dialog.Description = "Include folder";
				if(Directory.Exists(includedir.Text.Trim())) dialog.SelectedPath = includedir.Text.Trim();
				if(NativeFileDialogs.Show(dialog, this) == DialogResult.OK) includedir.Text = dialog.SelectedPath;
			}
		}

		private void ok_Click(object sender, EventArgs e)
		{
			UserCompilerSpec spec = MakeSpec();
			string error;
			if(editslug != null)
			{
				error = UserCompilers.Update(editslug, spec);
				if(error == null) resultkey = UserCompilers.ScriptKey(editslug);
			}
			else
			{
				error = UserCompilers.Add(spec, out resultkey);
			}

			if(error != null)
			{
				General.ShowErrorMessage(error, MessageBoxButtons.OK);
				return;
			}
			DialogResult = DialogResult.OK;
			Close();
		}

		#endregion
	}
}
