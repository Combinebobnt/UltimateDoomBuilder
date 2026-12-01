#region ================== Namespaces

using System;
using System.IO;
using CodeImp.DoomBuilder.Compilers;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Data;

#endregion

namespace CodeImp.DoomBuilder.Controls
{
	// A GLDEFS or shader file edited for preview. It never writes into a loaded resource: Save goes to a disk file the user picks.
	internal sealed class MaterialSourceDocumentTab : ScriptDocumentTab
	{
		#region ================== Variables

		private readonly MaterialEditState state;
		private bool showingloaded;

		#endregion

		#region ================== Properties

		public override bool IsReconfigurable { get { return false; } }
		public override bool IsSaveAsRequired { get { return false; } }
		public override string Filename { get { return state.Id.ToString(); } }
		// A file in no loaded resource and never saved is unsaved even before its first edit
		public override bool IsChanged { get { return base.IsChanged || (state.Id.IsVirtual && state.SavedFile == null); } }
		internal MaterialEditState State { get { return state; } }

		#endregion

		#region ================== Constructor

		internal MaterialSourceDocumentTab(ScriptEditorPanel panel, MaterialEditState state, ScriptConfiguration config) : base(panel, config)
		{
			this.state = state;
			tabtype = ScriptDocumentTabType.FILE;
			editor.Text = state.Text;
			editor.ClearUndoRedo();
			OnTextChanged += text_Changed;
			UpdateLabels();
		}

		protected override void Dispose(bool disposing)
		{
			OnTextChanged -= text_Changed;
			base.Dispose(disposing);
		}

		#endregion

		#region ================== Methods

		public override void Compile()
		{
			panel.PreviewMaterialTab(this);
		}

		// Marks a line; link errors and the "showing last good" note have none, and an error from older, longer text is skipped
		public override bool VerifyErrorForScript(CompilerError e)
		{
			return e.linenumber != CompilerError.NO_LINE_NUMBER && e.linenumber < LineCount && e.filename == state.Id.ToString();
		}

		public override bool Save()
		{
			return panel.SaveMaterialTab(this, false);
		}

		// The editor's text, after a save to the given disk file
		internal void MarkSaved(string file)
		{
			state.MarkSaved(file);
			editor.SetSavePoint();
			UpdateLabels();
		}

		// Shows the loaded file's text again, as unchanged. Setting the text raises change events, which must not become an edit.
		internal void ShowLoadedText()
		{
			showingloaded = true;
			try
			{
				editor.Text = state.LoadedText ?? string.Empty;
			}
			finally
			{
				showingloaded = false;
			}
			editor.SetSavePoint();
			UpdateLabels();
		}

		// Whether the editor holds the loaded text, line endings aside
		internal bool ShowsLoadedText { get { return MaterialEditState.SameText(editor.Text, state.LoadedText); } }

		// Adds text at the end, as an edit
		internal void AppendText(string text)
		{
			string current = editor.Text;
			if(current.Length > 0 && !current.EndsWith("\n")) text = "\n" + text;
			editor.Scintilla.InsertText(editor.Scintilla.TextLength, text);
		}

		// Replaces the whole text, as an edit
		internal void ReplaceText(string text)
		{
			editor.Text = text;
		}

		internal int LineCount { get { return editor.Scintilla.Lines.Count; } }

		internal void UpdateLabels()
		{
			string title = Path.GetFileName(state.Id.Path);
			if(state.Id.LumpIndex != -1) title += ":" + state.Id.LumpIndex;
			if(state.Id.IsVirtual && state.SavedFile == null) title += " (unsaved)";
			if(state.SavedFile != null) title += " (saved to " + Path.GetFileName(state.SavedFile) + ", not in loaded resources)";
			SetTitle(title);
			ToolTipText = (state.Id.IsVirtual ? "Not in any loaded resource" : state.Id.ToString())
				+ (state.SavedFile != null ? "\nSaved to " + state.SavedFile : string.Empty);
		}

		#endregion

		#region ================== Events

		private void text_Changed(object sender, EventArgs e)
		{
			if(showingloaded) return;
			state.Edit(editor.Text);
			panel.OnMaterialTextChanged(this);
		}

		#endregion
	}
}
