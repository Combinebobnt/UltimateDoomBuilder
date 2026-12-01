#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Compilers;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.GZBuilder.Data;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.Controls
{
	// GLDEFS and shader editing with preview in the 3D view
	public partial class ScriptEditorPanel
	{
		#region ================== Constants

		private const int AUTO_PREVIEW_DELAY = 750;
		private const int DRAFT_DELAY = 2000;
		private const string NEW_MATERIAL_GLDEFS = "GLDEFS";
		private const string PREVIEW_FAILED = "Preview failed: ";

		#endregion

		#region ================== Variables

		private ToolStripMenuItem materialsmenu;
		private ToolStripMenuItem menumaterialpreview;
		private ToolStripMenuItem menumaterialautopreview;
		private ToolStripMenuItem menumaterialcheckdialects;
		private ToolStripMenuItem menumaterialnew;
		private ToolStripMenuItem menumaterialrevert;
		private ToolStripMenuItem menumaterialsaveas;
		private Timer autopreviewtimer;
		private MaterialSourceDocumentTab autopreviewtab;
		// Mirrors unsaved material files to disk once typing stops, so a crash keeps them
		private Timer drafttimer;
		// Files inside a loaded directory resource the user agreed to write, by full path
		private readonly HashSet<string> directorywritesallowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		#endregion

		#region ================== Setup

		private void InitializeMaterialEditing()
		{
			menumaterialpreview = new ToolStripMenuItem("Preview", null, (s, e) => { var t = ActiveTab as MaterialSourceDocumentTab; if(t != null) PreviewMaterialTab(t); });
			menumaterialpreview.ToolTipText = "Applies this file's text to the 3D view without saving it";
			menumaterialautopreview = new ToolStripMenuItem("Auto-preview", null, menumaterialautopreview_Click) { CheckOnClick = true };
			menumaterialautopreview.ToolTipText = "Previews " + AUTO_PREVIEW_DELAY + " ms after typing stops";
			menumaterialcheckdialects = new ToolStripMenuItem("Check Both Dialects", null, (s, e) => { var t = ActiveTab as MaterialSourceDocumentTab; if(t != null) CheckMaterialDialects(t); });
			menumaterialcheckdialects.ToolTipText = "Compiles this shader as UZDoom and as Zandronum would, without previewing it";
			menumaterialnew = new ToolStripMenuItem("New Material for Target", null, (s, e) => NewMaterialForTarget());
			menumaterialnew.ToolTipText = "Starts a GLDEFS block and a shader for the surface or thing under the Visual mode crosshair";
			menumaterialrevert = new ToolStripMenuItem("Revert to Loaded", null, (s, e) => { var t = ActiveTab as MaterialSourceDocumentTab; if(t != null) RevertMaterialTab(t); });
			menumaterialrevert.ToolTipText = "Drops this file's edits and previews the loaded resources' version again";
			menumaterialsaveas = new ToolStripMenuItem("Save As File...", null, (s, e) => { var t = ActiveTab as MaterialSourceDocumentTab; if(t != null) { SaveMaterialTab(t, true); UpdateInterface(true); } });
			menumaterialsaveas.ToolTipText = "Writes this file's text to a disk file you pick. Loaded archives are never written";

			materialsmenu = new ToolStripMenuItem("Materials");
			materialsmenu.DropDownItems.AddRange(new ToolStripItem[] { menumaterialpreview, menumaterialautopreview, menumaterialcheckdialects,
				new ToolStripSeparator(), menumaterialnew, menumaterialrevert, menumaterialsaveas });
			materialsmenu.DropDownOpening += materialsmenu_DropDownOpening;
			menustrip.Items.Insert(menustrip.Items.IndexOf(toolsmenu) + 1, materialsmenu);

			autopreviewtimer = new Timer { Interval = AUTO_PREVIEW_DELAY };
			autopreviewtimer.Tick += autopreviewtimer_Tick;
			drafttimer = new Timer { Interval = DRAFT_DELAY };
			drafttimer.Tick += drafttimer_Tick;
		}

		private static ScriptConfiguration MaterialScriptConfiguration(MaterialSourceKind kind)
		{
			ScriptConfiguration config = null;
			if(kind == MaterialSourceKind.Gldefs) config = General.GetScriptConfiguration(ScriptType.GLDEFS);
			else General.ScriptConfigs.TryGetValue("glsl.cfg", out config);
			return config ?? new ScriptConfiguration();
		}

		// Material tabs are never restored on reopen: their save targets are kept in the map's settings instead
		internal static bool ShouldPersist(ScriptDocumentTab tab)
		{
			if(tab is MaterialSourceDocumentTab) return false;
			if(tab is ScriptFileDocumentTab) return tab.ExplicitSave && !tab.IsSaveAsRequired;
			if(tab is ScriptLumpDocumentTab || tab is ScriptResourceDocumentTab) return true;
			throw new NotImplementedException("Unknown ScriptDocumentTab type");
		}

		#endregion

		#region ================== Opening

		private IEnumerable<MaterialSourceDocumentTab> MaterialTabs { get { return tabs.TabPages.OfType<MaterialSourceDocumentTab>(); } }

		private MaterialSourceDocumentTab FindMaterialTab(MaterialSourceId id)
		{
			return MaterialTabs.FirstOrDefault(t => t.State.Id.Equals(id));
		}

		// Opens a file for editing, or selects its tab. A virtual file starts from text; null when it can't be read.
		private MaterialSourceDocumentTab OpenMaterialSource(MaterialSourceId id, MaterialSourceKind kind, string text = null)
		{
			MaterialSourceDocumentTab tab = FindMaterialTab(id);
			if(tab == null)
			{
				string loaded = id.IsVirtual ? null : General.Map.Data.LoadMaterialSourceText(id);
				if(loaded == null && text == null && General.Map.MaterialOverlays.Get(id) == null)
				{
					DisplayStatus(ScriptStatusType.Warning, "Unable to read \"" + id + "\".");
					return null;
				}
				var state = new MaterialEditState(General.Map.MaterialOverlays, id, kind, loaded, loaded == null ? text : null);
				tab = new MaterialSourceDocumentTab(this, state, MaterialScriptConfiguration(kind));
				tab.SetDefaultViewSettings();
				tab.WrapLongLines = wraplonglines;
				tab.ShowWhitespace = showwhitespace;
				tab.OnTextChanged += tabpage_OnTextChanged;
				tab.Editor.Scintilla.UpdateUI += scintilla_OnUpdateUI;
				tabs.TabPages.Add(tab);
			}
			tabs.SelectedTab = tab;
			return tab;
		}

		// Tools > Edit Material of Target: the GLDEFS block that sets the target's shader (else its last block) and that shader
		internal void EditMaterial(ImageData image, MaterialTarget kind)
		{
			GldefsMaterial definition = General.Map.Data.GetMaterialDefinition(image);
			MaterialSource source = definition == null ? null : (definition.Sources.LastOrDefault(s => s.SetsShader) ?? definition.Sources.LastOrDefault());
			if(source == null)
			{
				if(MessageBox.Show(ParentForm, "\"" + image.Name + "\" has no GLDEFS material. Create one?", "Edit Material", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
					NewMaterial(image, kind);
				return;
			}

			MaterialSourceDocumentTab gldefs = OpenMaterialSource(source.Id, MaterialSourceKind.Gldefs);
			if(gldefs != null) gldefs.MoveToLine(source.Line);
			if(!string.IsNullOrEmpty(definition.Shader)) OpenMaterialShader(definition.Shader, image.Name, kind);
			UpdateInterface(true);
		}

		// A shader path's file, or a virtual file from the dialect's template when no resource has it
		private MaterialSourceDocumentTab OpenMaterialShader(string path, string name, MaterialTarget kind)
		{
			MaterialSourceId id = General.Map.Data.MaterialShaderSourceId(path);
			string template = null;
			if(id.IsVirtual && General.Map.MaterialOverlays.Get(id) == null)
			{
				string gldefs, shaderpath;
				MaterialEditing.NewMaterial(name, kind, CurrentDialect, out gldefs, out shaderpath, out template);
			}
			return OpenMaterialSource(id, MaterialSourceKind.Shader, template);
		}

		private static UserShaderDialect CurrentDialect { get { return UserShaderBuilder.Dialect(General.Map.Config.MaterialEngineName); } }

		private void NewMaterialForTarget()
		{
			ImageData image;
			MaterialTarget kind;
			if(General.Map.GetMaterialTarget(out image, out kind)) NewMaterial(image, kind);
			else DisplayStatus(ScriptStatusType.Warning, "Target a surface or thing in Visual mode first.");
		}

		// A block in the virtual GLDEFS file binding a new shader to the target, then a preview of both
		private void NewMaterial(ImageData image, MaterialTarget kind)
		{
			if(CurrentDialect == UserShaderDialect.None)
			{
				DisplayStatus(ScriptStatusType.Warning, "This game configuration does not use hardware shaders.");
				return;
			}

			string gldefs, shaderpath, shader;
			MaterialEditing.NewMaterial(image.Name, kind, CurrentDialect, out gldefs, out shaderpath, out shader);
			MaterialSourceId gldefsid = MaterialSourceId.Virtual(NEW_MATERIAL_GLDEFS);
			MaterialSourceDocumentTab gldefstab = FindMaterialTab(gldefsid);
			int line = 0;
			if(gldefstab != null)
			{
				string text = gldefstab.Editor.Text;
				line = gldefstab.LineCount - (text.Length == 0 || text.EndsWith("\n") ? 1 : 0);
				gldefstab.AppendText(gldefs);
				tabs.SelectedTab = gldefstab;
			}
			else
			{
				gldefstab = OpenMaterialSource(gldefsid, MaterialSourceKind.Gldefs, gldefs);
				if(gldefstab == null) return;
			}
			gldefstab.MoveToLine(line);

			MaterialSourceDocumentTab shadertab = OpenMaterialShader(shaderpath, image.Name, kind);
			var changed = new List<MaterialSourceId> { gldefsid };
			if(shadertab != null) changed.Insert(0, shadertab.State.Id);
			autopreviewtimer.Stop();
			ShowPreviewResult(SafePreview(() => General.Map.Data.PreviewMaterials(changed)), shadertab ?? gldefstab);
			UpdateInterface(true);
		}

		#endregion

		#region ================== Preview

		internal void PreviewMaterialTab(MaterialSourceDocumentTab tab)
		{
			autopreviewtimer.Stop();
			if(!tab.State.HasOverlay)
			{
				DisplayStatus(ScriptStatusType.Info, "\"" + tab.Title + "\" has no changes to preview.");
				return;
			}
			ShowPreviewResult(SafePreview(() => General.Map.Data.PreviewMaterials(new[] { tab.State.Id })), tab);
		}

		// A preview, revert or dialect check; an exception becomes an error in the list instead of reaching a timer or FormClosing
		private static List<CompilerError> SafePreview(Func<List<CompilerError>> call)
		{
			Cursor.Current = Cursors.WaitCursor;
			try
			{
				return call();
			}
			catch(Exception e)
			{
				General.WriteLogLine("Material preview failed: " + e);
				return new List<CompilerError> { new CompilerError(PREVIEW_FAILED + e.GetType().Name + ": " + e.Message) };
			}
			finally
			{
				Cursor.Current = Cursors.Default;
			}
		}

		// Stops a pending auto-preview of a tab about to close
		private void StopAutoPreview(ScriptDocumentTab tab)
		{
			if(autopreviewtab == null || autopreviewtab != tab) return;
			autopreviewtimer.Stop();
			autopreviewtab = null;
		}

		// ClearErrors keeps the error list's data, which a tab switch shows again: a passed preview drops it too
		private void ClearMaterialErrors()
		{
			compilererrors = null;
			ClearErrors();
		}

		private void ShowPreviewResult(List<CompilerError> errors, MaterialSourceDocumentTab tab)
		{
			if(errors.Count > 0)
			{
				bool failed = errors.Count == 1 && errors[0].description.StartsWith(PREVIEW_FAILED, StringComparison.Ordinal);
				errors.Insert(0, new CompilerError(failed ? "Preview stopped by an internal error; the 3D view may show part of it" : "Preview not applied, showing last good", tab.State.Id.ToString()));
				ShowErrors(errors, false);
				DisplayStatus(ScriptStatusType.Warning, "Preview of \"" + tab.Title + "\" not applied: " + (errors.Count - 1) + " errors.");
			}
			else
			{
				ClearMaterialErrors();
				string notice = tab.State.Kind == MaterialSourceKind.Shader ? MaterialEditing.PassthroughNotice(tab.Editor.Text, CurrentDialect) : null;
				if(notice != null) DisplayStatus(ScriptStatusType.Warning, notice + ".");
				else DisplayStatus(ScriptStatusType.Info, "Previewed \"" + tab.Title + "\".");
			}
			SyncMaterialDrafts();
			General.Interface.RedrawDisplay();
		}

		internal void OnMaterialTextChanged(MaterialSourceDocumentTab tab)
		{
			drafttimer.Stop();
			drafttimer.Start();
			if(!menumaterialautopreview.Checked || !tab.State.HasOverlay) return;
			autopreviewtimer.Stop();
			autopreviewtab = tab;
			autopreviewtimer.Start();
		}

		private void CheckMaterialDialects(MaterialSourceDocumentTab tab)
		{
			if(tab.State.Kind != MaterialSourceKind.Shader) return;
			List<CompilerError> errors = SafePreview(() => General.Map.Data.CheckShaderDialects(tab.State.Id, tab.Editor.Text));
			if(errors.Count > 0)
			{
				ShowErrors(errors, false);
				DisplayStatus(ScriptStatusType.Warning, "\"" + tab.Title + "\" has " + errors.Count + " errors across the UZDoom and Zandronum dialects.");
			}
			else
			{
				ClearMaterialErrors();
				DisplayStatus(ScriptStatusType.Info, "\"" + tab.Title + "\" compiles under both the UZDoom and Zandronum dialects.");
			}
		}

		// Drops a tab's edits and previews what the loaded resources hold
		private void RevertMaterialTab(MaterialSourceDocumentTab tab)
		{
			if(tab.State.Id.IsVirtual) return;
			autopreviewtimer.Stop();
			List<CompilerError> errors = SafePreview(() => General.Map.Data.RevertMaterialOverlays(new[] { tab.State.Id }));
			tab.ShowLoadedText();
			if(errors.Count > 0) ShowErrors(errors, false);
			else ClearMaterialErrors();
			DisplayStatus(ScriptStatusType.Info, "Reverted \"" + tab.Title + "\" to the loaded version.");
			SyncMaterialDrafts();
			General.Interface.RedrawDisplay();
			UpdateInterface(true);
		}

		// Drops the overlays of closed material tabs and previews what remains
		private void RevertMaterialOverlays(IEnumerable<MaterialSourceId> ids)
		{
			List<MaterialSourceId> list = ids.ToList();
			if(list.Count == 0 || General.Map == null || General.Map.Data == null) return;
			List<CompilerError> errors = SafePreview(() => General.Map.Data.RevertMaterialOverlays(list));
			foreach(CompilerError error in errors) General.ErrorLogger.Add(ErrorType.Warning, error.description);
			SyncMaterialDrafts();
			General.Interface.RedrawDisplay();
		}

		// When the window closes: every material overlay goes; the preview reverts unless the map is closing too
		internal void DropMaterialOverlays(bool revert)
		{
			autopreviewtimer.Stop();
			drafttimer.Stop();
			List<MaterialSourceId> ids = MaterialTabs.Select(t => t.State.Id).ToList();
			if(revert) RevertMaterialOverlays(ids);
			else if(General.Map != null) foreach(MaterialSourceId id in ids) General.Map.MaterialOverlays.Remove(id);
			// The close prompt has run, so whatever was not saved was discarded
			if(General.Map != null) General.Map.SyncMaterialDrafts(new MaterialDraft[0], new MaterialSourceId[0]);
		}

		// Unsaved material files go to the map's drafts; saved, reverted and closed ones leave them
		internal void SyncMaterialDrafts()
		{
			drafttimer.Stop();
			if(General.Map == null) return;
			General.Map.SyncMaterialDrafts(MaterialTabs.Where(t => t.IsChanged && t.State.HasOverlay)
				.Select(t => new MaterialDraft(t.State.Id, t.State.Kind, t.Editor.Text)).ToList(), MaterialTabs.Select(t => t.State.Id).ToList());
		}

		// At map open: reopens drafts left by a session that ended without closing the map, then previews them.
		// Returns the drafts now held by a tab.
		internal List<MaterialDraft> RestoreMaterialDrafts(IEnumerable<MaterialDraft> drafts)
		{
			var restored = new List<MaterialDraft>();
			var ids = new List<MaterialSourceId>();
			MaterialSourceDocumentTab last = null;
			foreach(MaterialDraft draft in drafts)
			{
				// A file gone from the loaded resources comes back as an unsaved one, as after Reload Resources,
				// unless that unsaved name is taken: it then keeps its old id, with the draft as its only text
				MaterialSourceId id = draft.Id;
				if(!id.IsVirtual && General.Map.Data.LoadMaterialSourceText(id) == null)
				{
					MaterialSourceId target = MaterialSourceId.Virtual(id.Path);
					if(!ids.Contains(target) && !drafts.Any(d => d.Id.Equals(target))) id = target;
				}
				if(ids.Contains(id)) continue;
				MaterialSourceDocumentTab tab = OpenMaterialSource(id, draft.Kind, draft.Text);
				if(tab == null) continue;
				if(!MaterialEditState.SameText(tab.Editor.Text, draft.Text)) tab.ReplaceText(draft.Text);
				restored.Add(draft);
				if(!tab.State.HasOverlay) continue;
				ids.Add(id);
				last = tab;
			}
			if(last == null) return restored;
			autopreviewtimer.Stop();
			ShowPreviewResult(SafePreview(() => General.Map.Data.PreviewMaterials(ids)), last);
			DisplayStatus(ScriptStatusType.Info, "Restored " + ids.Count + " unsaved material files.");
			UpdateInterface(true);
			return restored;
		}

		#endregion

		#region ================== Saving

		// Writes a tab to its mapped disk file, or one the user picks. Never a loaded archive.
		internal bool SaveMaterialTab(MaterialSourceDocumentTab tab, bool forcepicker)
		{
			MaterialSourceId id = tab.State.Id;
			string file = forcepicker ? null : tab.State.SaveTarget(General.Map.Options.MaterialEdits);
			if(file == null)
			{
				savefile.Filter = (tab.State.Kind == MaterialSourceKind.Shader ? "Hardware shaders|*.fp;*.glsl;*.txt" : "GLDEFS|*.txt;*.gl;*.gld;*.lmp")
					+ "|All files|*.*";
				savefile.FileName = Path.GetFileName(id.Path);
				if(NativeFileDialogs.Show(savefile, ParentForm) != DialogResult.OK) return false;
				file = savefile.FileName;
			}

			var resources = General.Map.Data.Containers.Select(reader => reader.Location).ToList();
			if(!string.IsNullOrEmpty(General.Map.FilePathName))
				resources.Add(new DataLocation(DataLocation.RESOURCE_WAD, General.Map.FilePathName, false, false, false, null));
			string refusal = MaterialEditing.SaveRefusal(file, resources);
			if(refusal != null)
			{
				General.ShowWarningMessage(refusal, MessageBoxButtons.OK);
				return false;
			}
			string directory = MaterialEditing.DirectoryResourceHolding(file, resources);
			string fullpath = Path.GetFullPath(file);
			if(directory != null && !directorywritesallowed.Contains(fullpath))
			{
				if(General.ShowWarningMessage("\"" + file + "\" is inside the loaded resource \"" + directory + "\", which the editor otherwise treats as read-only. "
					+ "The editor reads the saved file from then on, like any edit made outside it. Save there anyway?", MessageBoxButtons.YesNo) != DialogResult.Yes)
					return false;
				directorywritesallowed.Add(fullpath);
			}

			try
			{
				MaterialEditing.WriteFile(file, MaterialEditing.WithLineEndings(tab.Editor.Text, tab.State.LoadedText));
			}
			catch(Exception e) when(e is IOException || e is UnauthorizedAccessException)
			{
				General.WriteLogLine(e.GetType().Name + ": " + e.Message);
				General.ShowErrorMessage("Unable to write \"" + file + "\": " + e.Message, MessageBoxButtons.OK);
				return false;
			}

			General.Map.Options.MaterialEdits.SetFile(id, file);
			tab.MarkSaved(file);
			SyncMaterialDrafts();
			DisplayStatus(ScriptStatusType.Info, "Saved \"" + Path.GetFileName(id.Path) + "\" to \"" + file + "\".");
			return true;
		}

		#endregion

		#region ================== Resources

		// After Reload Resources: each tab follows its file into the new readers, or keeps its text as a virtual file
		internal void OnResourcesReloaded()
		{
			var moved = new List<MaterialSourceId>();
			foreach(MaterialSourceDocumentTab tab in MaterialTabs.ToList())
			{
				if(tab.State.Rebind(General.Map.Data.LoadMaterialSourceText))
				{
					moved.Add(tab.State.Id);
					DisplayStatus(ScriptStatusType.Warning, "\"" + Path.GetFileName(tab.State.Id.Path) + "\" is no longer in the loaded resources; its text is kept as an unsaved file.");
				}
				else if(!tab.State.HasOverlay && !tab.ShowsLoadedText)
				{
					// Unedited: show the file as reloaded, so a later edit doesn't carry the old text
					tab.ShowLoadedText();
				}
				tab.UpdateLabels();
			}

			// The reload ran before the vanished files moved to their virtual ids, so neither version is on screen yet
			if(moved.Count > 0)
			{
				List<CompilerError> errors = SafePreview(() => General.Map.Data.PreviewMaterials(moved));
				foreach(CompilerError error in errors) General.ErrorLogger.Add(ErrorType.Warning, error.description);
				General.Interface.RedrawDisplay();
			}
			SyncMaterialDrafts();
		}

		// An Errors and Warnings item in an open material file
		private bool ShowMaterialError(TextResourceErrorItem item)
		{
			foreach(MaterialSourceDocumentTab tab in MaterialTabs)
			{
				if(!tab.State.Matches(item.ResourceLocation, item.LumpName, item.LumpIndex, General.Map.Data.FindMaterialSourceReader)) continue;
				tabs.SelectedTab = tab;
				if(item.LineNumber != CompilerError.NO_LINE_NUMBER) tab.MoveToLine(item.LineNumber);
				return true;
			}
			return false;
		}

		#endregion

		#region ================== Events

		private void materialsmenu_DropDownOpening(object sender, EventArgs e)
		{
			var t = ActiveTab as MaterialSourceDocumentTab;
			menumaterialpreview.Enabled = t != null;
			menumaterialcheckdialects.Enabled = t != null && t.State.Kind == MaterialSourceKind.Shader;
			menumaterialrevert.Enabled = t != null && !t.State.Id.IsVirtual && t.State.HasOverlay;
			menumaterialsaveas.Enabled = t != null;
			ImageData image;
			MaterialTarget kind;
			menumaterialnew.Enabled = General.Map.GetMaterialTarget(out image, out kind);
		}

		private void menumaterialautopreview_Click(object sender, EventArgs e)
		{
			if(!menumaterialautopreview.Checked) autopreviewtimer.Stop();
		}

		private void autopreviewtimer_Tick(object sender, EventArgs e)
		{
			autopreviewtimer.Stop();
			MaterialSourceDocumentTab tab = autopreviewtab;
			autopreviewtab = null;
			if(tab != null && !tab.IsDisposed && tabs.TabPages.Contains(tab)) PreviewMaterialTab(tab);
		}

		private void drafttimer_Tick(object sender, EventArgs e)
		{
			SyncMaterialDrafts();
		}

		#endregion
	}
}
