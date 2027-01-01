
#region ================== Copyright (c) 2007 Pascal vd Heiden

/*
 * Copyright (c) 2007 Pascal vd Heiden, www.codeimp.com
 * This program is released under GNU General Public License
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 */

#endregion

#region ================== Namespaces

using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.GZBuilder.Data;
using CodeImp.DoomBuilder.IO;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	internal partial class ConfigForm : DelayedForm
	{
		// Variables
		private GameConfiguration gameconfig;
		private ConfigurationInfo configinfo;
		private List<DefinedTextureSet> copiedsets;
		private bool preventchanges;
		private ToolTip scriptcompilertooltip;
		private bool reloadresources;
		private readonly ResourceWarningResize warningresize;

		//mxd. "Copy/Paste" stuff
		private ConfigurationInfo configinfocopy;

		// Properties
		public bool ReloadResources { get { return reloadresources; } }

		// Constructor
		public ConfigForm()
		{
			ListViewItem lvi;
			
			// Initialize
			InitializeComponent();
			scriptcompilertooltip = new ToolTip(components);
			AddScriptCompilerButton();
			if(UITiming.Enabled) UITiming.Mark(this, "initialize-component");
			warningresize = new ResourceWarningResize(this, tabs, configdata, apply);
			General.ApplyMonoListViewFix(listtextures);

			// Make list column header full width
			columnname.Width = listconfigs.ClientRectangle.Width - SystemInformation.VerticalScrollBarWidth - 2;
			
			// Fill list of configurations
			if(UITiming.Enabled) UITiming.Mark(this, "listconfigs-start");
			listconfigs.BeginUpdate();
			foreach(ConfigurationInfo ci in General.Configs)
			{
				// Add a copy
				lvi = listconfigs.Items.Add(ci.Name);
				lvi.Tag = ci.Clone();
				lvi.Checked = ci.Enabled; //mxd
				lvi.ForeColor = (ci.Enabled ? SystemColors.WindowText : SystemColors.InactiveCaptionText); //mxd

				// This is the current configuration?
				if((General.Map != null) && (General.Map.ConfigSettings.Filename == ci.Filename))
					lvi.Selected = true;
			}
			listconfigs.EndUpdate();
			if(UITiming.Enabled) UITiming.Mark(this, "listconfigs");
			
			// No skill
			skill.Value = 0;
			
			// Nodebuilders are allowed to be empty
			nodebuildersave.Items.Add(new NodebuilderInfo());
			nodebuildertest.Items.Add(new NodebuilderInfo());
			
			// Fill comboboxes with nodebuilders
			if(UITiming.Enabled) UITiming.Mark(this, "nodebuilders-start");
			nodebuildersave.Items.AddRange(General.Nodebuilders.ToArray());
			nodebuildertest.Items.AddRange(General.Nodebuilders.ToArray());
			if(UITiming.Enabled) UITiming.Mark(this, "nodebuilders");
			
			// Fill list of editing modes
			if(UITiming.Enabled) UITiming.Mark(this, "listmodes-start");
			listmodes.BeginUpdate();
			foreach(EditModeInfo emi in General.Editing.ModesInfo)
			{
				// Is this mode selectable by the user?
				if(emi.IsOptional)
				{
					lvi = listmodes.Items.Add(emi.Attributes.DisplayName + (emi.Attributes.IsDeprecated ? " (deprecated)" : ""));
					lvi.Tag = emi;
					lvi.SubItems.Add(emi.Plugin.Plug.Name);
					lvi.UseItemStyleForSubItems = true; //mxd
				}
			}

			listmodes.EndUpdate();
			if(UITiming.Enabled) UITiming.Mark(this, "listmodes");

			//mxd
			listconfigs.ItemChecked += listconfigs_ItemChecked;
			listconfigs.SelectedIndexChanged += listconfigs_SelectedIndexChanged;

			//mxd. Trigger change to update the right panel...
			if(UITiming.Enabled) UITiming.Mark(this, "initial-panel-start");
			listconfigs_MouseUp(this, new MouseEventArgs(MouseButtons.None, 0, 0, 0, 0));
			if(UITiming.Enabled) UITiming.Mark(this, "initial-panel");
			if(UITiming.Enabled) UITiming.Mark(this, "ctor-complete");
		}
		
		// This shows a specific page
		public void ShowTab(int index)
		{
			tabs.SelectedIndex = index;
		}

		// Configuration item selected
		private void listconfigs_SelectedIndexChanged(object sender, EventArgs e)
		{
			// Item selected?
			if(listconfigs.SelectedItems.Count > 0)
			{
				if(UITiming.Enabled) UITiming.Mark(this, "config-panel-start");
				// Enable panels
				tabs.Enabled = true;

				preventchanges = true;

				//mxd. Store current engine name
				if(configinfo != null && !String.IsNullOrEmpty(cbEngineSelector.Text))
					configinfo.TestProgramName = cbEngineSelector.Text;
				
				// Get config info of selected item
				configinfo = listconfigs.SelectedItems[0].Tag as ConfigurationInfo;
				
				//mxd. Load the game configuration
				gameconfig = new GameConfiguration(configinfo.Configuration);

				// Set defaults
				configinfo.ApplyDefaults(gameconfig);

				// Fill resources list
				configdata.GameConfiguration = gameconfig;
				configdata.EditResourceLocationList(configinfo.Resources);
				
				// Go for all nodebuilder save items
				nodebuildersave.SelectedIndex = -1;
				for(int i = 0; i < nodebuildersave.Items.Count; i++)
				{
					// Get item
					NodebuilderInfo ni = nodebuildersave.Items[i] as NodebuilderInfo;
					
					// Item matches configuration setting?
					if(String.CompareOrdinal(ni.Name, configinfo.NodebuilderSave) == 0)
					{
						// Select this item
						nodebuildersave.SelectedIndex = i;
						break;
					}
				}
				
				// Go for all nodebuilder test items
				nodebuildertest.SelectedIndex = -1;
				for(int i = 0; i < nodebuildertest.Items.Count; i++)
				{
					// Get item
					NodebuilderInfo ni = nodebuildertest.Items[i] as NodebuilderInfo;
					
					// Item matches configuration setting?
					if(String.CompareOrdinal(ni.Name, configinfo.NodebuilderTest) == 0)
					{
						// Select this item
						nodebuildertest.SelectedIndex = i;
						break;
					}
				}
				
				FillDefaultScriptCompiler();

				// Fill skills list
				skill.ClearInfo();
				skill.AddInfo(gameconfig.Skills.ToArray());

				//mxd. Fill engines list
				cbEngineSelector.Items.Clear();
				foreach(EngineInfo info in configinfo.TestEngines)
					cbEngineSelector.Items.Add(info.TestProgramName);

				cbEngineSelector.SelectedIndex = configinfo.CurrentEngineIndex;
				btnRemoveEngine.Enabled = configinfo.TestEngines.Count > 1;
				
				// Fill texture sets list
				listtextures.Items.Clear();
				foreach(DefinedTextureSet ts in configinfo.TextureSets)
				{
					ListViewItem item = listtextures.Items.Add(ts.Name);
					item.Tag = ts;
					item.ImageIndex = 0;
				}
				listtextures.Sort();
				
				// Go for all the editing modes in the list
				foreach(ListViewItem lvi in listmodes.Items)
				{
					EditModeInfo emi = (lvi.Tag as EditModeInfo);

					//mxd. Disable item if the mode does not support current map format
					if (emi.Attributes.SupportedMapFormats != null &&
						Array.IndexOf(emi.Attributes.SupportedMapFormats, gameconfig.FormatInterface) == -1)
					{
						lvi.Text = emi.Attributes.DisplayName + " (map format not supported" + (emi.Attributes.IsDeprecated ? ", deprecated" : "") + ")";
						lvi.ForeColor = SystemColors.GrayText;
						lvi.BackColor = SystemColors.InactiveBorder;
						lvi.Checked = false;

						continue;
					}
					else if (emi.Attributes.RequiredMapFeatures != null && !gameconfig.SupportsMapFeatures(emi.Attributes.RequiredMapFeatures))
					{
						lvi.Text = emi.Attributes.DisplayName + " (map feature not supported)";
						lvi.ForeColor = SystemColors.GrayText;
						lvi.BackColor = SystemColors.InactiveBorder;
						lvi.Checked = false;
					}
					else
					{
						lvi.Text = emi.Attributes.DisplayName + (emi.Attributes.IsDeprecated ? " (deprecated)" : "");
						lvi.ForeColor = SystemColors.WindowText;
						lvi.BackColor = SystemColors.Window;
						lvi.Checked = (configinfo.EditModes.ContainsKey(emi.Type.FullName) && configinfo.EditModes[emi.Type.FullName]);
					}
				}

				// Update listmodes columns width (mxd)
				listmodes.AutoResizeColumns(ColumnHeaderAutoResizeStyle.ColumnContent);
				
				// Fill start modes
				RefillStartModes();

				// Done
				preventchanges = false;
				if(UITiming.Enabled) UITiming.Mark(this, "config-panel");
			}
		}
		
		// Key released
		private void listconfigs_KeyUp(object sender, KeyEventArgs e)
		{
			// Nothing selected?
			if(listconfigs.SelectedItems.Count == 0)
			{
				// Disable panels
				gameconfig = null;
				configinfo = null;
				configdata.FixedResourceLocationList(new DataLocationList());
				configdata.EditResourceLocationList(new DataLocationList());
				nodebuildersave.SelectedIndex = -1;
				nodebuildertest.SelectedIndex = -1;
				defaultscriptcompiler.Items.Clear();
				testapplication.Text = "";
				testparameters.Text = "";
				shortpaths.Checked = false;
				linuxpaths.Checked = false;
				skill.Value = 0;
				skill.ClearInfo();
				customparameters.Checked = false;
				tabs.Enabled = false;
				listtextures.Items.Clear();
			}
		}
		
		// Mouse released
		private void listconfigs_MouseUp(object sender, MouseEventArgs e)
		{
			listconfigs_KeyUp(sender, new KeyEventArgs(Keys.None));
		}

		//mxd
		private void listconfigs_ItemChecked(object sender, ItemCheckedEventArgs e) 
		{
			e.Item.ForeColor = (e.Item.Checked ? SystemColors.WindowText : SystemColors.InactiveCaptionText);
		}
		
		// Resource locations changed
		private void resourcelocations_OnContentChanged()
		{
			// Leave when no configuration selected
			if(configinfo == null) return;
			
			// Apply to selected configuration
			configinfo.Resources.Clear();
			configinfo.Resources.AddRange(configdata.GetResources());
			if(!preventchanges) reloadresources = true;
		}

		// Nodebuilder selection changed
		private void nodebuildersave_SelectedIndexChanged(object sender, EventArgs e)
		{
			// Leave during setup or when no configuration selected
			if(preventchanges || configinfo == null || nodebuildersave.SelectedItem == null) return;
			
			// Apply to selected configuration
			configinfo.NodebuilderSave = (nodebuildersave.SelectedItem as NodebuilderInfo).Name;
			configinfo.Changed = true; //mxd
		}

		// Nodebuilder selection changed
		private void nodebuildertest_SelectedIndexChanged(object sender, EventArgs e)
		{
			// Leave during setup or when no configuration selected
			if(preventchanges || configinfo == null || nodebuildertest.SelectedItem == null) return;

			// Apply to selected configuration
			configinfo.NodebuilderTest = (nodebuildertest.SelectedItem as NodebuilderInfo).Name;
			configinfo.Changed = true; //mxd
		}
		
		private sealed class ScriptCompilerItem
		{
			public readonly string Key;
			private readonly string text;
			public ScriptCompilerItem(string key, string text) { Key = key; this.text = text; }
			public override string ToString() { return text; }
		}

		private static string ScriptCompilerTitle(string key)
		{
			if(string.IsNullOrEmpty(key)) return "none";
			ScriptConfiguration sc;
			return General.CompiledScriptConfigs.TryGetValue(key, out sc) ? sc.ToString() : key;
		}

		// Called with preventchanges set
		private void FillDefaultScriptCompiler()
		{
			defaultscriptcompiler.BeginUpdate();
			defaultscriptcompiler.Items.Clear();
			defaultscriptcompiler.Items.Add(new ScriptCompilerItem("", "(game configuration default: " + ScriptCompilerTitle(configinfo.GameDefaultScriptCompiler) + ")"));
			int selected = 0;
			foreach(KeyValuePair<string, ScriptConfiguration> group in General.CompiledScriptConfigs)
			{
				int index = defaultscriptcompiler.Items.Add(new ScriptCompilerItem(group.Key, group.Value.ToString()));
				if(group.Key == configinfo.ScriptCompilerOverride) selected = index;
			}
			defaultscriptcompiler.SelectedIndex = selected;
			defaultscriptcompiler.EndUpdate();

			bool scriptbuild = false;
			foreach(MapLumpInfo info in gameconfig.MapLumps.Values) if(info.ScriptBuild) { scriptbuild = true; break; }
			defaultscriptcompiler.Enabled = scriptbuild;
			string compilertip = scriptbuild
				? "Script compiler preselected in Map Options for new maps of this game.\nMaps whose Map Options were already confirmed keep the compiler stored in them."
				: "This game configuration has no compiled script lump.";
			scriptcompilertooltip.SetToolTip(defaultscriptcompiler, compilertip);
			// The label stays enabled so it can show the reason, which a disabled combo can't on Windows
			scriptcompilertooltip.SetToolTip(defaultscriptcompilerlabel, compilertip);
		}

		// "Add..." right of the default script compiler combo; enabled with the combo
		private void AddScriptCompilerButton()
		{
			defaultscriptcompiler.Width -= 62;
			Button add = new Button
			{
				Text = "Add...",
				Location = new Point(defaultscriptcompiler.Right + 4, defaultscriptcompiler.Top - 1),
				Size = new Size(58, defaultscriptcompiler.Height + 2),
				UseVisualStyleBackColor = true,
				TabIndex = defaultscriptcompiler.TabIndex,
				Enabled = defaultscriptcompiler.Enabled
			};
			defaultscriptcompiler.Parent.Controls.Add(add);
			defaultscriptcompiler.EnabledChanged += delegate { add.Enabled = defaultscriptcompiler.Enabled; };
			add.Click += delegate
			{
				if(configinfo == null) return;
				using(UserCompilerForm form = new UserCompilerForm())
				{
					if(form.ShowDialog(this) != DialogResult.OK || form.ResultKey == null) return;
					configinfo.ScriptCompilerOverride = form.ResultKey;
					configinfo.Changed = true;
					preventchanges = true;
					FillDefaultScriptCompiler();
					preventchanges = false;
				}
			};
		}

		private void defaultscriptcompiler_SelectedIndexChanged(object sender, EventArgs e)
		{
			if(preventchanges || configinfo == null || defaultscriptcompiler.SelectedItem == null) return;
			configinfo.ScriptCompilerOverride = ((ScriptCompilerItem)defaultscriptcompiler.SelectedItem).Key;
			configinfo.Changed = true;
		}

		// Test application changed
		private void testapplication_TextChanged(object sender, EventArgs e)
		{
			// Leave during setup or when no configuration is selected
			if(preventchanges || configinfo == null) return;

			// Apply to selected configuration
			configinfo.TestProgram = testapplication.Text;
			
			//mxd. User entered engine name before picking the engine?
			if(cbEngineSelector.SelectedIndex == -1 || string.IsNullOrEmpty(configinfo.TestProgram))
			{
				ApplyTestEngineNameChange();
			}
			// Update engine name
			else
			{
				string enginename = EngineNameFromPath(configinfo.TestProgram, Environment.OSVersion.Platform == PlatformID.Unix);
				configinfo.TestProgramName = enginename;
				cbEngineSelector.Items[cbEngineSelector.SelectedIndex] = enginename;
			}

			configinfo.Changed = true; //mxd
		}

		// Test parameters changed
		private void testparameters_TextChanged(object sender, EventArgs e)
		{
			// Leave when no configuration selected
			if(preventchanges || configinfo == null) return;

			// Apply to selected configuration
			configinfo = listconfigs.SelectedItems[0].Tag as ConfigurationInfo;
			configinfo.TestParameters = testparameters.Text;
			configinfo.Changed = true; //mxd

			// Show example result
			CreateParametersExample();
		}
		
		// This creates a new parameters example
		private void CreateParametersExample()
		{
			// Map loaded?
			if(General.Map != null)
			{
				// Make converted parameters
				testresult.Text = General.Map.Launcher.ConvertParameters(testparameters.Text, skill.Value, shortpaths.Checked, linuxpaths.Checked);
			}
		}

		// Windows engines live in their own folder; Unix binaries share /usr/bin, /usr/games and the like
		internal static string EngineNameFromPath(string program, bool unix)
		{
			string dir = unix ? null : Path.GetDirectoryName(program);
			if(string.IsNullOrEmpty(dir)) return Path.GetFileNameWithoutExtension(program);
			int pos = dir.LastIndexOf(Path.DirectorySeparatorChar);
			return pos != -1 ? dir.Substring(pos + 1) : dir;
		}

		//mxd
		private void ApplyTestEngineNameChange() 
		{
			int index = (int)cbEngineSelector.Tag;
			if(index != -1 && cbEngineSelector.Text != cbEngineSelector.Items[index].ToString()) 
			{
				cbEngineSelector.Items[index] = cbEngineSelector.Text;
				configinfo.TestProgramName = cbEngineSelector.Text;
				configinfo.Changed = true; //mxd
			}
		}
		
		// OK clicked
		private void apply_Click(object sender, EventArgs e)
		{
			ConfigurationInfo ci;

			//mxd. Check resources
			for(int i = 0; i < listconfigs.Items.Count; i++)
			{
				// Get configuration item
				ci = listconfigs.Items[i].Tag as ConfigurationInfo;
				if(listconfigs.Items[i].Checked && !ci.Resources.IsValid())
				{
					MessageBox.Show(this, "At least one resource doesn't exist in \"" + ci.Name + "\" game configuration!", Application.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
					tabs.SelectedTab = tabresources;
					listconfigs.Focus();
					listconfigs.Items[i].Selected = true;
					return;
				}
			}

			//mxd. Apply changes of current test engine name, if there are any
			//TODO: move engine selector stuff into separate component!
			if(configinfo != null) ApplyTestEngineNameChange();

			//mxd. Apply configuration items. They should be in the same order, riiiight?
			for(int i = 0; i < listconfigs.Items.Count; i++) 
			{
				// Get configuration item
				ci = listconfigs.Items[i].Tag as ConfigurationInfo;
				ci.Enabled = listconfigs.Items[i].Checked;

				// Apply settings
				General.Configs[i].Enabled = ci.Enabled;
				if(ci.Changed) General.Configs[i].Apply(ci);
			}

			General.SaveGameSettings();
			
			// Close
			this.DialogResult = DialogResult.OK;
			this.Close();
		}

		// Cancel clicked
		private void cancel_Click(object sender, EventArgs e)
		{
			// Close
			this.DialogResult = DialogResult.Cancel;
			this.Close();
		}

		// Browse test program
		private void browsetestprogram_Click(object sender, EventArgs e)
		{
			string file = BrowseTestProgram();
			if(file != null) testapplication.Text = file;
		}

		// The chosen test program, or null. The form holds no file dialog: Mono's builds its windows when
		// constructed and never frees them, so NativeFileDialogs shares one per kind.
		private string BrowseTestProgram()
		{
			return NativeFileDialogs.Open(dialog =>
			{
				dialog.Title = "Browse Test Program";
				#if NO_WIN32
				// Linux doesn't require .exe or .bat file extensions
				dialog.Filter = "All files|*";
				#else
				dialog.Filter = "Executable Files (*.exe)|*.exe|Batch Files (*.bat)|*.bat";
				#endif

				if(testapplication.Text.Length > 0)
				{
					try { dialog.InitialDirectory = Path.GetDirectoryName(testapplication.Text); }
					catch(Exception) { }
				}
			});
		}

		// Folders of this form's last accepted texture set import and export
		private string lasttexturesetimportdir;
		private string lasttexturesetexportdir;

		private static void SetupTextureSetDialog(FileDialog dialog, string initialdir)
		{
			dialog.Filter = "Texture Set Configuration File|*.cfg|All files|*.*";
			dialog.RestoreDirectory = true;
			if(!string.IsNullOrEmpty(initialdir)) dialog.InitialDirectory = initialdir;
		}

		private static string FolderOf(string file)
		{
			try { return Path.GetDirectoryName(file); }
			catch(Exception) { return null; }
		}

		// Customize parameters (un)checked
		private void customparameters_CheckedChanged(object sender, EventArgs e)
		{
			// Leave when no configuration selected
			if(configinfo == null) return;

			// Apply to selected configuration
			configinfo.CustomParameters = customparameters.Checked;
			configinfo.Changed = true; //mxd

			// Update interface
			labelparameters.Visible = customparameters.Checked;
			testparameters.Visible = customparameters.Checked;
			shortpaths.Visible = customparameters.Checked;
			linuxpaths.Visible = customparameters.Checked;

			// Check if a map is loaded
			if(General.Map != null)
			{
				// Show parameters example result
				labelresult.Visible = customparameters.Checked;
				testresult.Visible = customparameters.Checked;
				noresultlabel.Visible = false;
			}
			else
			{
				// Cannot show parameters example result
				labelresult.Visible = false;
				testresult.Visible = false;
				noresultlabel.Visible = customparameters.Checked;
			}
		}
		
		// Use short paths changed
		private void shortpaths_CheckedChanged(object sender, EventArgs e)
		{
			// Leave when no configuration selected
			if(configinfo == null) return;
			if (linuxpaths.Checked && shortpaths.Checked)
			{
				linuxpaths.Checked = false;
			}
			// Apply to selected configuration
			configinfo.TestShortPaths = shortpaths.Checked;
			configinfo.Changed = true; //mxd
			
			CreateParametersExample();
		}
        private void Linuxpaths_CheckedChanged(object sender, EventArgs e)
        {
            // Leave when no configuration selected
            if (configinfo == null) return;
			if (linuxpaths.Checked && shortpaths.Checked)
			{
				shortpaths.Checked = false;
			}
            // Apply to selected configuration
            configinfo.TestLinuxPaths = linuxpaths.Checked;
            configinfo.Changed = true; //mxd

            CreateParametersExample();

        }
		// Skill changes
		private void skill_ValueChanges(object sender, EventArgs e)
		{
			// Leave when no configuration selected
			if(configinfo == null) return;
			
			// Apply to selected configuration
			configinfo.TestSkill = skill.Value;
			configinfo.Changed = true; //mxd
			
			CreateParametersExample();
		}

		// Make new texture set
		private void addtextureset_Click(object sender, EventArgs e)
		{
			DefinedTextureSet s = new DefinedTextureSet("New Texture Set");
			using(TextureSetForm form = new TextureSetForm())
			{
				form.Setup(s);
				if(form.ShowDialog(this) == DialogResult.OK)
				{
					// Add to texture sets
					configinfo.TextureSets.Add(s);
					configinfo.Changed = true; //mxd
					ListViewItem item = listtextures.Items.Add(s.Name);
					item.Tag = s;
					item.ImageIndex = 0;
					listtextures.Sort();
					reloadresources = true;
				}
			}
		}

		// Edit texture set
		private void edittextureset_Click(object sender, EventArgs e)
		{
			// Texture Set selected?
			if(listtextures.SelectedItems.Count > 0)
			{
				DefinedTextureSet s = (listtextures.SelectedItems[0].Tag as DefinedTextureSet);
				using(TextureSetForm form = new TextureSetForm())
				{
					form.Setup(s);
					form.ShowDialog(this);
					listtextures.SelectedItems[0].Text = s.Name;
					listtextures.Sort();
					reloadresources = true;
				}
			}
		}
		
		// Remove texture set
		private void removetextureset_Click(object sender, EventArgs e)
		{
			// Texture Set selected?
			while(listtextures.SelectedItems.Count > 0)
			{
				// Remove from config info and list
				DefinedTextureSet s = (listtextures.SelectedItems[0].Tag as DefinedTextureSet);
				configinfo.TextureSets.Remove(s);
				configinfo.Changed = true; //mxd
				listtextures.SelectedItems[0].Remove();
				reloadresources = true;
			}
		}
		
		// Texture Set selected/deselected
		private void listtextures_SelectedIndexChanged(object sender, EventArgs e)
		{
			edittextureset.Enabled = listtextures.SelectedItems.Count > 0;
			removetextureset.Enabled = listtextures.SelectedItems.Count > 0;
			copytexturesets.Enabled = listtextures.SelectedItems.Count > 0;
			exporttexturesets.Enabled = listtextures.SelectedItems.Count > 0;
		}
		
		// Doubleclicking a texture set
		private void listtextures_DoubleClick(object sender, EventArgs e)
		{
			edittextureset_Click(sender, e);
		}
		
		// Copy selected texture sets
		private void copytexturesets_Click(object sender, EventArgs e)
		{
			// Make copies
			copiedsets = new List<DefinedTextureSet>();
			foreach(ListViewItem item in listtextures.SelectedItems)
			{
				DefinedTextureSet s = (item.Tag as DefinedTextureSet);
				copiedsets.Add(s.Copy());
			}
			
			// Enable button
			pastetexturesets.Enabled = true;
		}
		
		// Paste copied texture sets
		private void pastetexturesets_Click(object sender, EventArgs e)
		{
			if(copiedsets != null)
			{
				// Add copies
				foreach(DefinedTextureSet ts in copiedsets)
				{
					DefinedTextureSet s = ts.Copy();
					ListViewItem item = listtextures.Items.Add(s.Name);
					item.Tag = s;
					item.ImageIndex = 0;
					configinfo.TextureSets.Add(s);
				}
				listtextures.Sort();
				reloadresources = true;
				configinfo.Changed = true; //mxd
			}
		}
		
		// This will add the default sets from game configuration
		private void restoretexturesets_Click(object sender, EventArgs e)
		{
			// Ask nicely first
			if(MessageBox.Show(this, "This will add the default Texture Sets from the Game Configuration. Do you want to continue?",
				"Add Default Sets", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
			{
				// Add copies
				foreach(DefinedTextureSet ts in gameconfig.TextureSets)
				{
					DefinedTextureSet s = ts.Copy();
					ListViewItem item = listtextures.Items.Add(s.Name);
					item.Tag = s;
					item.ImageIndex = 0;
					configinfo.TextureSets.Add(s);
				}
				listtextures.Sort();
				reloadresources = true;
				configinfo.Changed = true; //mxd
			}
		}
		
		// This is called when an editing mode item is checked or unchecked
		private void listmodes_ItemChecked(object sender, ItemCheckedEventArgs e)
		{
			if(preventchanges) return; //mxd

			// Leave when no configuration selected
			if(configinfo == null) return;

			// mxd. Not the best way to detect a disabled item, but we will go with that...
			if(UITheme.IsSystemColor(e.Item.ForeColor, KnownColor.GrayText)) e.Item.Checked = false;
			
			// Apply changes
			EditModeInfo emi = (e.Item.Tag as EditModeInfo);
			bool currentstate = (configinfo.EditModes.ContainsKey(emi.Type.FullName) && configinfo.EditModes[emi.Type.FullName]);
			if(e.Item.Checked && !currentstate)
			{
				// Add
				configinfo.EditModes[emi.Type.FullName] = true;
				configinfo.Changed = true; //mxd
			}
			else if(!e.Item.Checked && currentstate)
			{
				// Remove
				configinfo.EditModes[emi.Type.FullName] = false;
				configinfo.Changed = true; //mxd
			}
			
			preventchanges = true;
			RefillStartModes();
			preventchanges = false;
		}

		// Help requested
		private void ConfigForm_HelpRequested(object sender, HelpEventArgs hlpevent)
		{
			General.ShowHelp("w_gameconfigurations.html");
			hlpevent.Handled = true;
		}
		
		// This refills the start mode cobobox
		private void RefillStartModes()
		{
			// Refill the startmode combobox
			startmode.Items.Clear();
			foreach(ListViewItem item in listmodes.Items)
			{
				if(item.Checked)
				{
					EditModeInfo emi = (item.Tag as EditModeInfo);
					if(emi.Attributes.SafeStartMode)
					{
						int newindex = startmode.Items.Add(emi);
						if(emi.Type.Name == configinfo.StartMode) startmode.SelectedIndex = newindex;
					}
				}
			}
			
			// Select the first in the combobox if none are selected
			if((startmode.SelectedItem == null) && (startmode.Items.Count > 0))
			{
				startmode.SelectedIndex = 0;
				EditModeInfo emi = (startmode.SelectedItem as EditModeInfo);
				configinfo.StartMode = emi.Type.Name;
				configinfo.Changed = true; //mxd
			}
		}
		
		// Start mode combobox changed
		private void startmode_SelectedIndexChanged(object sender, EventArgs e)
		{
			if(preventchanges || (configinfo == null)) return;
			
			// Apply start mode
			if(startmode.SelectedItem != null)
			{
				EditModeInfo emi = (startmode.SelectedItem as EditModeInfo);
				configinfo.StartMode = emi.Type.Name;
				configinfo.Changed = true; //mxd
			}
		}

		//mxd
		private void btnNewEngine_Click(object sender, EventArgs e)
		{
			// Browse for test program
			string file = BrowseTestProgram();
			if(file != null)
			{
				// Keep a name typed into the engine box before the list is rebuilt
				ApplyTestEngineNameChange();
				preventchanges = true;

				// Remove EngineInfos without program path
				configinfo.TestEngines.RemoveAll(info => string.IsNullOrEmpty(info.TestProgram));

				// Add new EngineInfo
				EngineInfo newInfo = new EngineInfo();
				newInfo.TestSkill = (int)Math.Ceiling(gameconfig.Skills.Count / 2f); // Set Medium skill level
				configinfo.TestEngines.Add(newInfo);
				configinfo.Changed = true;

				// Refresh engines list
				cbEngineSelector.Items.Clear();
				foreach(EngineInfo info in configinfo.TestEngines)
					cbEngineSelector.Items.Add(info.TestProgramName);

				cbEngineSelector.SelectedIndex = configinfo.TestEngines.Count - 1;
				btnRemoveEngine.Enabled = (configinfo.TestEngines.Count > 1);

				preventchanges = false;

				// Set engine path (will also update current engine name)
				testapplication.Text = file;
			}
		}

		//mxd
		private void btnRemoveEngine_Click(object sender, EventArgs e) 
		{
			preventchanges = true;
			
			//remove params
			int index = cbEngineSelector.SelectedIndex;
			cbEngineSelector.SelectedIndex = -1;
			configinfo.TestEngines.RemoveAt(index);
			configinfo.Changed = true; //mxd
			
			//refresh engines list
			cbEngineSelector.Items.Clear();
			foreach(EngineInfo info in configinfo.TestEngines)
				cbEngineSelector.Items.Add(info.TestProgramName);

			if(index >= configinfo.TestEngines.Count)
				index = configinfo.TestEngines.Count - 1;

			cbEngineSelector.SelectedIndex = index;

			if(configinfo.TestEngines.Count < 2)
				btnRemoveEngine.Enabled = false;

			preventchanges = false;
		}

		//mxd
		private void cbEngineSelector_SelectedIndexChanged(object sender, EventArgs e) 
		{
			if(cbEngineSelector.SelectedIndex == -1) return;
			
			//set new values
			configinfo.CurrentEngineIndex = cbEngineSelector.SelectedIndex;
			configinfo.Changed = true; //mxd
			cbEngineSelector.Tag = cbEngineSelector.SelectedIndex; //store for later use

			// Set test application and parameters
			if(!configinfo.CustomParameters)
			{
				configinfo.TestParameters = gameconfig.TestParameters;
				configinfo.TestShortPaths = gameconfig.TestShortPaths;
				configinfo.TestLinuxPaths = gameconfig.TestLinuxPaths;
			}

			configinfo.TestProgramName = cbEngineSelector.Text;

			// Showing the stored path must not rename the engine after its folder
			bool prevpreventchanges = preventchanges;
			preventchanges = true;
			testapplication.Text = configinfo.TestProgram;
			preventchanges = prevpreventchanges;
			testparameters.Text = configinfo.TestParameters;
			shortpaths.Checked = configinfo.TestShortPaths;
			linuxpaths.Checked = configinfo.TestLinuxPaths;

			int skilllevel = configinfo.TestSkill;
			skill.Value = skilllevel - 1; //mxd. WHY???
			skill.Value = skilllevel;
			customparameters.Checked = configinfo.CustomParameters;
		}

		//mxd
		private void cbEngineSelector_DropDown(object sender, EventArgs e) 
		{
			ApplyTestEngineNameChange();
		}

		//mxd
		private void ConfigForm_Shown(object sender, EventArgs e) 
		{
			if(listconfigs.SelectedItems.Count > 0) listconfigs.SelectedItems[0].EnsureVisible();
		}

		/// <summary>
		/// Imports texture sets from a configuration file.
		/// </summary>
		/// <param name="sender">The sender</param>
		/// <param name="e">The event arguments</param>
		private void importtexturesets_Click(object sender, EventArgs e)
		{
			string file = NativeFileDialogs.Open(dialog => SetupTextureSetDialog(dialog, lasttexturesetimportdir));
			if (file == null)
				return;
			lasttexturesetimportdir = FolderOf(file);

			int numnewsets = 0;
			int numupdatedsets = 0;
			int numnewfilters = 0;
			bool foundsets = false;
			Configuration cfg;

			try
			{
				cfg = new Configuration(file, true);
			}
			catch (FileNotFoundException ex)
			{
				MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
				return;
			}

			if (cfg.ErrorResult)
			{
				string errordesc = "Error configuration file on line " + cfg.ErrorLine + ": " + cfg.ErrorDescription;
				MessageBox.Show(errordesc, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
				return;
			}

				// Create a map for texture set names, so that we can easily add new filters to them
				Dictionary<string, DefinedTextureSet> texturesetmap = new Dictionary<string, DefinedTextureSet>();
			foreach (DefinedTextureSet dts in configinfo.TextureSets)
			{
				// In theory there could be multiple texture sets with the same name, just take the first one
				if (!texturesetmap.ContainsKey(dts.Name))
					texturesetmap[dts.Name] = dts;
			}

			// We're crawling through the configuration ourself instead of using the constructor of the
			// DefinedTextureSet since we can't know if the configuration contains anything valid. Also
			// we want to make sure that we don't add the same texture sets (and filters) multiple times
			// when importing the same config file over and over again
			foreach (DictionaryEntry rootde in cfg.Root)
			{
				string rootkey = rootde.Key.ToString();

				if (!rootkey.ToLowerInvariant().StartsWith("set"))
					continue;

				if (!(rootde.Value is ICollection))
					continue;

				string setname = string.Empty;
				List<string> setfilters = new List<string>();

				foreach (DictionaryEntry de in cfg.ReadSetting(rootkey, new Hashtable()))
				{
					string key = de.Key.ToString();

					if (key.ToLowerInvariant() == "name")
						setname = cfg.ReadSetting($"{rootkey}.name", string.Empty);
					else
					{
						if (Regex.IsMatch(key, @"^(filter\d+)$", RegexOptions.IgnoreCase))
						{
							string filter = cfg.ReadSetting($"{rootkey}.{key}", string.Empty);

							if (string.IsNullOrWhiteSpace(filter))
								continue;

							setfilters.Add(filter);
						}
					}
				}

				if (setfilters.Count == 0)
					continue;

				foundsets = true;

				// Either update an existing texture set...
				if (texturesetmap.ContainsKey(setname))
				{
					bool updatedfilters = false;
					foreach (string filter in setfilters)
					{
						// Only add the new filter if it does not yet exist in the texture set
						if (!texturesetmap[setname].Filters.Contains(filter))
						{
							texturesetmap[setname].Filters.Add(filter);
							numnewfilters++;
							updatedfilters = true;
						}
					}

					if (updatedfilters)
						numupdatedsets++;
				}
				else // ... or create a new one
				{
					DefinedTextureSet s = new DefinedTextureSet(setname);
					s.Filters.AddRange(setfilters);
					configinfo.TextureSets.Add(s);
					ListViewItem item = listtextures.Items.Add(s.Name);
					item.Tag = s;
					item.ImageIndex = 0;

					numnewsets++;
					numnewfilters += setfilters.Count;
				}

				configinfo.Changed = true;
			}

			if (numnewsets > 0 || numupdatedsets > 0)
			{
				listtextures.Sort();
				reloadresources = true;

				List<string> messages = new List<string>();

				if (numnewsets > 0) messages.Add($"Imported {numnewsets} new texture sets.");
				if (numupdatedsets > 0) messages.Add($"Updated {numupdatedsets} texture sets.");
				messages.Add($"Added {numnewfilters} filters to new or existing texture sets.");

				MessageBox.Show(string.Join(Environment.NewLine, messages), "Import successful", MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
			else if (foundsets) // Nothing was added, but the config file did contain texture sets
			{
				MessageBox.Show("No new set, or sets to update found in the configuration file.", "Nothing to import", MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
			else // Nothing that could potentially be imported found in the config file
			{
				MessageBox.Show($"No texture sets to import found in the configuration file.", "Import unsuccessful", MessageBoxButtons.OK, MessageBoxIcon.Warning);
			}
		}

		/// <summary>
		/// Exports the selected texture sets into a configuration file.
		/// </summary>
		/// <param name="sender">The sender</param>
		/// <param name="e">The event arguments</param>
		private void exporttexturesets_Click(object sender, EventArgs e)
		{
			if (listtextures.SelectedItems.Count == 0)
			{
				MessageBox.Show("Please select texture sets to export.", "Nothing selected", MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}

			string file = NativeFileDialogs.Save(dialog =>
			{
				dialog.DefaultExt = "cfg";
				dialog.FileName = "ExportedTextureSets.cfg";
				SetupTextureSetDialog(dialog, lasttexturesetexportdir);
			});
			if (file == null)
				return;
			lasttexturesetexportdir = FolderOf(file);

			Configuration cfg = new Configuration(true);
			int count = 1;
			int numexportedsets = 0;
			int numexportedfilters = 0;

			foreach (ListViewItem item in listtextures.SelectedItems)
			{
				if (item.Tag is DefinedTextureSet dts)
				{
					dts.WriteToConfig(cfg, $"set{count}");
					count++;
					numexportedsets++;
					numexportedfilters += dts.Filters.Count;
				}
			}

			if (cfg.SaveConfiguration(file))
			{
				MessageBox.Show($"Exported {numexportedsets} texture set{(numexportedsets != 0 ? "s" : "")} with {numexportedfilters} filter{(numexportedfilters != 0 ? "s" : "")}", "Export successful", MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
			else
			{
				MessageBox.Show("Failed to write configuration file.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
		}


		#region ============= Copy/Paste context menu (mxd)

		private void copypastemenu_Opening(object sender, System.ComponentModel.CancelEventArgs e) 
		{
			if(listconfigs.SelectedIndices.Count < 1) 
			{
				e.Cancel = true;
				return;
			}

			ConfigurationInfo current = listconfigs.SelectedItems[0].Tag as ConfigurationInfo;
			bool havecopiedconfig = configinfocopy != null;
			bool formatinterfacesmatch = havecopiedconfig && current.FormatInterface == configinfocopy.FormatInterface;

			pasteall.Enabled = formatinterfacesmatch;
			pasteengines.Enabled = (havecopiedconfig && configinfocopy.TestEngines.Count > 0);
			pasteresources.Enabled = (havecopiedconfig && configinfocopy.Resources.Count > 0);
			pastecolorpresets.Enabled = (formatinterfacesmatch && configinfocopy.LinedefColorPresets.Length > 0);
		}

		private void copyall_Click(object sender, EventArgs e) 
		{
			if(listconfigs.SelectedIndices.Count < 1) return;
			ConfigurationInfo current = listconfigs.SelectedItems[0].Tag as ConfigurationInfo;
			configinfocopy = current.Clone();

			//display info
			General.Interface.DisplayStatus(StatusType.Info, "Copied \"" + configinfocopy.Name + "\" game configuration");
		}

		private void pasteall_Click(object sender, EventArgs e) 
		{
			if(listconfigs.SelectedIndices.Count < 1) return;

			// Get current configinfo
			ConfigurationInfo current = listconfigs.SelectedItems[0].Tag as ConfigurationInfo;
			current.PasteFrom(configinfocopy);

			// Update display
			cbEngineSelector.Text = string.Empty; // Otherwise current text from cbEngineSelector will override the pasted one
			listconfigs_SelectedIndexChanged(listconfigs, EventArgs.Empty);
			
			// Resources need reloading?
			if(General.Map != null && General.Map.ConfigSettings.Name == current.Name)
				reloadresources = true;
			
			General.Interface.DisplayStatus(StatusType.Info, "Pasted game configuration from \"" + configinfocopy.Name + "\"");
		}

		private void pasteresources_Click(object sender, EventArgs e) 
		{
			if(listconfigs.SelectedIndices.Count < 1) return;

			// Get current configinfo
			ConfigurationInfo current = listconfigs.SelectedItems[0].Tag as ConfigurationInfo;
			current.PasteResourcesFrom(configinfocopy);

			// Update display
			listconfigs_SelectedIndexChanged(listconfigs, EventArgs.Empty);

			// Resources need reloading?
			if(General.Map != null && General.Map.ConfigSettings.Name == current.Name)
				reloadresources = true;
			
			General.Interface.DisplayStatus(StatusType.Info, "Pasted resources from \"" + configinfocopy.Name + "\"");
		}

		private void pasteengines_Click(object sender, EventArgs e) 
		{
			if(listconfigs.SelectedIndices.Count < 1) return;

			// Get current configinfo
			ConfigurationInfo current = listconfigs.SelectedItems[0].Tag as ConfigurationInfo;
			current.PasteTestEnginesFrom(configinfocopy);

			// Update display
			cbEngineSelector.Text = string.Empty; // Otherwise current text from cbEngineSelector will override the pasted one
			listconfigs_SelectedIndexChanged(listconfigs, EventArgs.Empty);
			General.Interface.DisplayStatus(StatusType.Info, "Pasted engines list from \"" + configinfocopy.Name + "\"");
		}

		private void pastecolorpresets_Click(object sender, EventArgs e) 
		{
			if(listconfigs.SelectedIndices.Count < 1) return;

			// Get current configinfo
			ConfigurationInfo current = listconfigs.SelectedItems[0].Tag as ConfigurationInfo;
			current.PasteColorPresetsFrom(configinfocopy);

			// Update display
			listconfigs_SelectedIndexChanged(listconfigs, EventArgs.Empty);
			General.Interface.DisplayStatus(StatusType.Info, "Pasted color presets from \"" + configinfocopy.Name + "\"");
		}

        #endregion

        private void configdata_OnWarningsChanged(int size)
        {
			warningresize.Apply(size);
        }
    }
}
