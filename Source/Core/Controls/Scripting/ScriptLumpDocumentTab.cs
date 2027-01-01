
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
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Compilers;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.Controls
{
	internal sealed class ScriptLumpDocumentTab : ScriptDocumentTab
	{
		#region ================== Constants
		
		private const int EDITOR_STRIP_GAP = 4;
		internal static readonly Color LockStripDarkBack = Color.FromArgb(64, 53, 26); // Under each dark palette's WarningText

		#endregion

		#region ================== Variables

		private readonly string lumpname;
		private readonly bool ismapheader;
		private Panel lockstrip; // Null unless the SCRIPTS tab is locked over an external BEHAVIOR
		private Button lockbutton;
		private Label locknotice;
		
		#endregion
		
		#region ================== Properties
		
		public override bool ExplicitSave { get { return false; } }
		public override bool IsSaveAsRequired { get { return false; } }
		public override bool IsClosable { get { return false; } }
		public override bool IsReconfigurable { get { return false; } }
		public override bool IsReadOnly { get { return lumpname == "SCRIPTS" && General.Map != null && General.Map.ExternalBehaviorLocked; } }
		public override string Filename { get { return lumpname; } } //mxd
		
		#endregion
		
		#region ================== Constructor / Disposer
		
		// Constructor
		public ScriptLumpDocumentTab(ScriptEditorPanel panel, string lumpname, ScriptConfiguration config) : base(panel, config)
		{
			// Initialize
			tabtype = ScriptDocumentTabType.LUMP; //mxd
			if(lumpname == MapManager.CONFIG_MAP_HEADER)
			{
				this.lumpname = MapManager.TEMP_MAP_HEADER;
				this.ismapheader = true;
			}
			else
			{
				this.lumpname = lumpname;
				this.ismapheader = false;
			}
			
			// Load the lump data
			MemoryStream stream = General.Map.GetLumpData(this.lumpname);
			if(stream != null)
			{
				editor.SetText(stream.ToArray()); //mxd
				editor.ClearUndoRedo();
				editor.SetSavePoint();
			}

			// Set title
			SetTitle(ismapheader ? General.Map.Options.CurrentName : this.lumpname.ToUpper());

			if(IsReadOnly)
			{
				editor.Scintilla.ReadOnly = true;
				AddLockStrip();
			}
		}
		
		#endregion

		#region ================== External BEHAVIOR lock

		private void AddLockStrip()
		{
			lockstrip = new Panel
			{
				BorderStyle = BorderStyle.FixedSingle,
				BackColor = UITheme.Pick(Color.FromArgb(255, 243, 205), LockStripDarkBack),
			};

			lockbutton = new Button
			{
				Text = "Write SCRIPTS here...",
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				BackColor = SystemColors.Control,
				UseVisualStyleBackColor = true,
			};
			lockbutton.Click += unlock_Click;

			locknotice = new Label
			{
				Text = "This map's BEHAVIOR (" + General.Map.ExternalBehaviorLength.ToString("N0") + " bytes) was compiled outside the editor and its SCRIPTS "
					+ "declares no scripts. A compile would replace it, so this tab is read-only.",
				AutoSize = false,
				TextAlign = ContentAlignment.MiddleLeft,
				ForeColor = UITheme.Warning(Color.FromArgb(64, 48, 0)),
				BackColor = Color.Transparent,
			};

			lockstrip.Controls.Add(lockbutton);
			lockstrip.Controls.Add(locknotice);
			lockstrip.Resize += lockstrip_Resize;
			this.Controls.Add(lockstrip);
			LayoutLockStrip();
		}

		// Laid out by hand: anchors set up while the tab is still at its small default size go wrong at high DPI
		private void LayoutLockStrip()
		{
			int width = Math.Max(0, this.ClientSize.Width - EDITOR_BORDER_LEFT - EDITOR_BORDER_RIGHT);
			int height = this.Font.Height * 2 + (int)Math.Round(12 * MainForm.DPIScaler.Height);
			lockstrip.SetBounds(EDITOR_BORDER_LEFT, EDITOR_BORDER_TOP, width, height);
			int top = EDITOR_BORDER_TOP + height + EDITOR_STRIP_GAP;
			editor.SetBounds(EDITOR_BORDER_LEFT, top, width, Math.Max(0, this.ClientSize.Height - top - EDITOR_BORDER_BOTTOM));
		}

		private void lockstrip_Resize(object sender, EventArgs e)
		{
			int margin = (int)Math.Round(6 * MainForm.DPIScaler.Width);
			Size inner = lockstrip.ClientSize;
			Size button = lockbutton.PreferredSize;
			lockbutton.SetBounds(Math.Max(0, inner.Width - button.Width - margin), Math.Max(0, (inner.Height - button.Height) / 2), button.Width, button.Height);
			locknotice.SetBounds(margin, 0, Math.Max(0, lockbutton.Left - margin * 2), inner.Height);
		}

		protected override void OnLayout(LayoutEventArgs e)
		{
			base.OnLayout(e);
			if(lockstrip != null) LayoutLockStrip();
		}

		// The SCRIPTS tab's half of the unlock; MapManager.UnlockExternalBehavior clears the lock itself
		internal void RemoveLock()
		{
			if(lockstrip == null || IsReadOnly) return;
			this.Controls.Remove(lockstrip);
			lockstrip.Dispose();
			lockstrip = null;
			lockbutton = null;
			locknotice = null;
			editor.Scintilla.ReadOnly = false;
			editor.SetBounds(EDITOR_BORDER_LEFT, EDITOR_BORDER_TOP, Math.Max(0, this.ClientSize.Width - EDITOR_BORDER_LEFT - EDITOR_BORDER_RIGHT),
				Math.Max(0, this.ClientSize.Height - EDITOR_BORDER_TOP - EDITOR_BORDER_BOTTOM));
			panel.RefreshInterface();
		}

		private void unlock_Click(object sender, EventArgs e)
		{
			string message = "Compiling SCRIPTS replaces this map's BEHAVIOR (" + General.Map.ExternalBehaviorLength.ToString("N0") + " bytes, compiled outside the "
				+ "editor) with the compiler's output. Its current scripts are gone from this map unless you rebuild them from their own source. "
				+ "Unlock the SCRIPTS tab?";
			if(General.ShowWarningMessage(message, MessageBoxButtons.YesNo, MessageBoxDefaultButton.Button2, false) != DialogResult.Yes) return;
			General.Map.UnlockExternalBehavior();
			RemoveLock();
			editor.Focus();
		}

		#endregion
		
		#region ================== Methods
		
		// Compile script
		public override void Compile()
		{
			//mxd. Boilerplate
			if(!General.Map.Config.MapLumps.ContainsKey(lumpname))
			{
				General.ShowErrorMessage("Unable to compile lump \"" + lumpname + "\". This lump is not defined in the current game configuration.", MessageBoxButtons.OK);
				return;
			}

			// Compile
			List<CompilerError> errors = new List<CompilerError>();
			if(General.Map.TemporaryMapFile.CompileLump((ismapheader ? MapManager.CONFIG_MAP_HEADER : lumpname), config, errors))
			{
				//mxd. Update script navigator
				errors.AddRange(UpdateNavigator());
			}

			// Feed errors to panel
			panel.ShowErrors(errors, false);
		}
		
		// Implicit save
		public override bool Save()
		{
			if (IsReadOnly || !editor.IsChanged) return false;

            // [ZZ] remove trailing whitespace
            RemoveTrailingWhitespace();

			// Store the lump data
			MemoryStream stream = new MemoryStream(editor.GetText());
			General.Map.SetLumpData(lumpname, stream);
			editor.SetSavePoint(); //mxd
			UpdateTitle(); //mxd
			return true;
		}

		// This checks if a script error applies to this script
		public override bool VerifyErrorForScript(CompilerError e)
		{
			return (string.Compare(e.filename, "?" + lumpname, true) == 0);
		}
		
		#endregion
		
		#region ================== Events

		#endregion
	}
}
