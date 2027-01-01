using System.Windows.Forms;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Plugins;
using CodeImp.DoomBuilder.Windows;

namespace CodeImp.DoomBuilder.Editing
{
	// What the undo manager asks of the editor around its own work, so it can run without one
	internal interface IUndoHost
	{
		// The plugin an undo group's source object belongs to, or null
		Plugin FindGroupPlugin(object groupsource);

		void UndoCreated();
		void UndoWithdrawn();

		// False refuses the undo or redo. Either may cancel a volatile mode, which can withdraw a level.
		bool BeginUndo();
		bool BeginRedo();

		// After playback: caches, things, the texture use list and the info panel
		void UpdateMapAfterPlayback();

		void UndoEnded();
		void RedoEnded();
		void RefreshAfterUndo();
		void RefreshAfterRedo();

		bool CancelVolatileMode();
		bool IsClassicMode { get; }

		void UpdateInterface();
		void DisplayStatus(StatusType type, string message);

		// Shown once the caller's own status line is out
		void PostStatus(StatusType type, string message);

		// Returns what EndWait needs to put the cursor back
		object BeginWait();
		void EndWait(object previous);

		// Key description of the restore action, or null when it has no key
		string BranchRestoreShortcut { get; }
	}

	internal sealed class EditorUndoHost : IUndoHost
	{
		public Plugin FindGroupPlugin(object groupsource)
		{
			return General.Plugins.FindPluginByAssembly(groupsource.GetType().Assembly);
		}

		public void UndoCreated() { General.Plugins.OnUndoCreated(); }
		public void UndoWithdrawn() { General.Plugins.OnUndoWithdrawn(); }

		public bool BeginUndo()
		{
			// Let the plugins know
			if(!General.Plugins.OnUndoBegin()) return false;

			// Call UndoBegin event
			if(!General.Editing.Mode.OnUndoBegin()) return false;

			// biwa. Previously being in a volatile mode simply switch back the the previous
			// stable mode without actually performing the undo. This causes problems when the
			// volatile mode create undo snapshots. EditSelectionMode does this, and removing
			// it's undo snapshot only works because the mode's OnCancel is called twice.
			// Maybe the logic of CancelVolatileMode is just wrong.
			General.Editing.CancelVolatileMode();
			return true;
		}

		public bool BeginRedo()
		{
			// Let the plugins know
			if(!General.Plugins.OnRedoBegin()) return false;

			// Call RedoBegin event
			if(!General.Editing.Mode.OnRedoBegin()) return false;

			// Cancel volatile mode, if any
			// This returns false when mode was not volatile, or stayed engaged after the cancel
			return !General.Editing.CancelVolatileMode();
		}

		public void UpdateMapAfterPlayback()
		{
			General.Map.Map.Update();
			foreach(Thing t in General.Map.Map.Things) if(t.Marked) t.UpdateConfiguration();
			General.Map.ThingsFilter.Update();
			General.Map.Data.UpdateUsedTextures();
			General.MainWindow.RefreshInfo();
		}

		public void UndoEnded()
		{
			General.Editing.Mode.OnUndoEnd();
			General.Plugins.OnUndoEnd();
		}

		public void RedoEnded()
		{
			General.Editing.Mode.OnRedoEnd();
			General.Plugins.OnRedoEnd();
		}

		public void RefreshAfterUndo()
		{
			General.Editing.Mode.UpdateSelectionInfo(); //mxd
			General.MainWindow.RedrawDisplay(); //mxd
		}

		public void RefreshAfterRedo()
		{
			General.MainWindow.RedrawDisplay(); //mxd
			General.Editing.Mode.UpdateSelectionInfo(); //mxd
		}

		public bool CancelVolatileMode() { return General.Editing.CancelVolatileMode(); }
		public bool IsClassicMode { get { return General.Editing.Mode is ClassicMode; } }

		public void UpdateInterface() { General.MainWindow.UpdateInterface(); }
		public void DisplayStatus(StatusType type, string message) { General.Interface.DisplayStatus(type, message); }

		public void PostStatus(StatusType type, string message)
		{
			General.MainWindow.BeginInvoke(new MethodInvoker(() => General.Interface.DisplayStatus(type, message)));
		}

		public object BeginWait()
		{
			Cursor oldcursor = Cursor.Current;
			Cursor.Current = Cursors.WaitCursor;
			return oldcursor;
		}

		public void EndWait(object previous) { Cursor.Current = (Cursor)previous; }

		public string BranchRestoreShortcut
		{
			get
			{
				if(General.Actions.Exists("builder_undobranchrestore") && (General.Actions.GetActionByName("builder_undobranchrestore").ShortcutKey != 0))
					return CodeImp.DoomBuilder.Actions.Action.GetShortcutKeyDesc("builder_undobranchrestore");
				return null;
			}
		}
	}
}
