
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
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.GZBuilder.Data;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Types;
using CodeImp.DoomBuilder.Windows;
using CodeImp.DoomBuilder.VisualModes;

#endregion

namespace CodeImp.DoomBuilder.Editing
{
	public class CopyPasteManager
	{
		#region ================== Constants
		
		private const string CLIPBOARD_DATA_FORMAT = "GZDOOM_BUILDER_GEOMETRY";
		private const string CLIPBOARD_DATA_FORMAT_DB2 = "DOOM_BUILDER_GEOMETRY";
		#if MONO_WINFORMS
		private const int CLIPBOARD_READ_TIMEOUT_MS = 2000;
		#endif

		#endregion
		
		#region ================== Variables
		
		// Disposing
		private bool isdisposed;
		
		#if MONO_WINFORMS
		private static bool justcopied;
		#endif

		#endregion
		
		#region ================== Properties
		
		public bool IsDisposed { get { return isdisposed; } }
		public bool IsPreviousPrefabAvailable { get { return (General.Settings.RecentPrefabs.First != null); } }

		#endregion
		
		#region ================== Constructor / Disposer
		
		// Constructor
		internal CopyPasteManager()
		{
			// Initialize
			
			// Bind any methods
			General.Actions.BindMethods(this);
			
			// We have no destructor
			GC.SuppressFinalize(this);
		}

		// Disposer
		internal void Dispose()
		{
			// Not already disposed?
			if(!isdisposed)
			{
				// Unbind any methods
				General.Actions.UnbindMethods(this);
				
				// Done
				isdisposed = true;
			}
		}
		
		#endregion
		
		#region ================== Methods
		
		// This makes a prefab of the selection. Returns null when cancelled.
		private static MemoryStream MakePrefab()
		{
			// Let the plugins know
			if(General.Plugins.OnCopyBegin())
			{
				// Ask the editing mode to prepare selection for copying.
				// The edit mode should mark all vertices, lines and sectors
				// that need to be copied.
				if(General.Editing.Mode.OnCopyBegin())
				{
					// Copy the marked geometry
					// This links sidedefs that are not linked to a marked sector to a virtual sector
					bool oldmapischanged = General.Map.IsChanged;
					MemoryStream memstream = new MemoryStream();
					try
					{
						MapSet copyset = General.Map.Map.CloneMarked();

						// Convert flags and activations to UDMF fields, if needed
						if(!(General.Map.FormatInterface is UniversalMapSetIO)) copyset.TranslateToUDMF(General.Map.FormatInterface.GetType());

						// Write data to stream
						UniversalStreamWriter writer = new UniversalStreamWriter();
						writer.RememberCustomTypes = false;
						writer.Write(copyset, memstream, null);
					}
					finally
					{
						// Cloning the selection must not dirty the source map.
						if(!oldmapischanged) General.Map.ForceMapIsChangedFalse();
					}

					// Compress the stream
					memstream.Seek(0, SeekOrigin.Begin);
					MemoryStream compressed = SharpCompressHelper.CompressStream(memstream);//mxd

					// Done
					memstream.Dispose();
					General.Editing.Mode.OnCopyEnd();
					General.Plugins.OnCopyEnd();
					return compressed;
				}
			}

			// Aborted
			return null;
		}

		// This pastes a prefab. Returns false when paste was cancelled.
		public void InsertPrefabStream(Stream stream, PasteOptions options)
		{
			// Cancel volatile mode
			General.Editing.DisengageVolatileMode();

			// Let the plugins know
			if(General.Plugins.OnPasteBegin(options))
			{
				// Ask the editing mode to prepare selection for pasting.
				if(General.Editing.Mode.OnPasteBegin(options))
				{
					Cursor oldcursor = Cursor.Current;
					Cursor.Current = Cursors.WaitCursor;
					
					if(stream != null)
						PastePrefab(stream, options);
					
					General.MainWindow.UpdateInterface();
					
					Cursor.Current = oldcursor;
				}
			}
		}
		
		// This pastes a prefab. Returns false when paste was cancelled.
		private static void PastePrefab(Stream filedata, PasteOptions options)
		{
			// Create undo
			General.MainWindow.DisplayStatus(StatusType.Action, "Inserted prefab.");
			General.Map.UndoRedo.CreateUndo("Insert prefab");
			
			// Decompress stream
			MemoryStream memstream; //mxd
			
			try 
			{
				memstream = SharpCompressHelper.DecompressStream(filedata); //mxd
				memstream.Seek(0, SeekOrigin.Begin);
			}
			catch(Exception e)
			{
				General.ErrorLogger.Add(ErrorType.Error, e.GetType().Name + " while reading prefab from file: " + e.Message);
				General.WriteLogLine(e.StackTrace);
				General.ShowErrorMessage("Unable to load prefab. See log file for error details.", MessageBoxButtons.OK);
				return;
			}
			
			// Mark all current geometry
			General.Map.Map.ClearAllMarks(true);
			
			// Read data stream
			UniversalStreamReader reader = new UniversalStreamReader(General.Map.FormatInterface.UIFields); //mxd
			reader.StrictChecking = false;
			General.Map.Map.BeginAddRemove();

			//mxd. UniversalStreamReader can now throw errors
			try
			{
				reader.Read(General.Map.Map, memstream);
			}
			catch(Exception e)
			{
				General.ErrorLogger.Add(ErrorType.Error, "Unable to load prefab. " + e.GetType().Name + ": " + e.Message);
				General.ShowErrorMessage("Unable to load prefab." + Environment.NewLine + Environment.NewLine + e.Message, MessageBoxButtons.OK);
				return;
			}
			finally
			{
				General.Map.Map.EndAddRemove();
			}
			
			// The new geometry is not marked, so invert the marks to get it marked
			General.Map.Map.InvertAllMarks();
			
			// Convert UDMF fields back to flags and activations, if needed
			if(!(General.Map.FormatInterface is UniversalMapSetIO)) General.Map.Map.TranslateFromUDMF();

			// Modify tags and actions if preferred
			if(options.ChangeTags == PasteOptions.TAGS_REMOVE) Tools.RemoveMarkedTags();
			if(options.ChangeTags == PasteOptions.TAGS_RENUMBER) Tools.RenumberMarkedTags();
			if(options.RemoveActions) Tools.RemoveMarkedActions();
			
			// Done
			memstream.Dispose();
			General.Map.Map.UpdateConfiguration();
			General.Map.ThingsFilter.Update();
			General.Editing.Mode.OnPasteEnd(options);
			General.Plugins.OnPasteEnd(options);
		}
		
		// This performs the copy. Returns false when copy was cancelled.
		#if MONO_WINFORMS
		private static void ClearJustCopied(object sender, EventArgs e)
		{
			Application.Idle -= ClearJustCopied;
			justcopied = false;
		}
		#endif

		private static bool SetClipboardData(byte[] data)
		{
			try
			{
				#if !MONO_WINFORMS
				using(MemoryStream stream = new MemoryStream(data, false))
				{
					DataObject copydata = new DataObject();
					copydata.SetData(CLIPBOARD_DATA_FORMAT, stream);
					Clipboard.SetDataObject(copydata, true, 5, 200);
				}
				#else
				Clipboard.SetText(CLIPBOARD_DATA_FORMAT + Convert.ToBase64String(data));
				// A second X connection can still see the old owner until the next idle.
				if(!justcopied)
				{
					justcopied = true;
					Application.Idle += ClearJustCopied;
				}
				#endif
				return true;
			}
			catch(ExternalException)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Failed to perform a Clipboard operation...");
				return false;
			}
		}

		public static bool DoCopySelection(string desc)
		{
			return DoCopySelection(desc, false);
		}

		public static bool DoCopySelection(string desc, bool recordhistory)
		{
			// Check if possible to copy/paste
			if(General.Editing.Mode.Attributes.AllowCopyPaste)
			{
				// Let the plugins know
				if(General.Plugins.OnCopyBegin())
				{
					// Ask the editing mode to prepare selection for copying.
					// The edit mode should mark all vertices, lines and sectors
					// that need to be copied.
					if(General.Editing.Mode.OnCopyBegin())
					{
						bool oldmapischanged = General.Map.IsChanged;

						General.MainWindow.DisplayStatus(StatusType.Action, desc);

						// Copy the marked geometry
						// This links sidedefs that are not linked to a marked sector to a virtual sector
						MapSet copyset = null;
						try
						{
							copyset = General.Map.Map.CloneMarked();
							using(MemoryStream memstream = new MemoryStream())
							{
								if(!(General.Map.FormatInterface is UniversalMapSetIO)) copyset.TranslateToUDMF(General.Map.FormatInterface.GetType());
								new ClipboardStreamWriter().Write(copyset, memstream);
								byte[] payload = memstream.ToArray();
								if(!SetClipboardData(payload)) return false;
								if(recordhistory) RecordHistory(copyset, payload);
							}
						}
						finally
						{
							if(copyset != null) copyset.Dispose();
							// CloneMarked and disposing its clone must not dirty the source map.
							if(!oldmapischanged) General.Map.ForceMapIsChangedFalse();
						}

						// Done
						General.Editing.Mode.OnCopyEnd();
						General.Plugins.OnCopyEnd();
						return true;
					}
				}
			}
			else
			{
				// Copy not allowed
				General.MessageBeep(MessageBeepType.Warning);
			}
			
			// Aborted
			return false;
		}
		
		private static void RecordHistory(MapSet copyset, byte[] payload)
		{
			double minx = double.PositiveInfinity, miny = double.PositiveInfinity;
			double maxx = double.NegativeInfinity, maxy = double.NegativeInfinity;
			foreach(Vertex v in copyset.Vertices)
			{
				minx = Math.Min(minx, v.Position.x); miny = Math.Min(miny, v.Position.y);
				maxx = Math.Max(maxx, v.Position.x); maxy = Math.Max(maxy, v.Position.y);
			}
			foreach(Thing t in copyset.Things)
			{
				minx = Math.Min(minx, t.Position.x); miny = Math.Min(miny, t.Position.y);
				maxx = Math.Max(maxx, t.Position.x); maxy = Math.Max(maxy, t.Position.y);
			}
			double width = double.IsPositiveInfinity(minx) ? 0 : maxx - minx;
			double height = double.IsPositiveInfinity(miny) ? 0 : maxy - miny;
			string source = General.Map.Options.LevelName + " (" + General.Map.FileTitle + ")";
			ClipboardHistoryAddResult result = General.ClipboardHistory.Add(payload, source, width, height, DateTime.UtcNow);
			if(result == ClipboardHistoryAddResult.TooLarge)
				General.Interface.DisplayStatus(StatusType.Info, "Selection copied, but too large for clipboard history (16 MB limit).");
		}

		// The current selection as a clipboard payload, for tools that paste it again. Null when the plugins or
		// the mode decline. The system clipboard and the clipboard history are left alone.
		public static CapturedSelection CaptureSelection()
		{
			if(!General.Editing.Mode.Attributes.AllowCopyPaste || !General.Plugins.OnCopyBegin()) return null;

			// A mode that marks nothing must not hand over marks left by an earlier copy
			MapSet map = General.Map.Map;
			map.ClearAllMarks(false);
			if(!General.Editing.Mode.OnCopyBegin()) return null;

			CapturedSelection result = new CapturedSelection();
			foreach(Linedef ld in map.Linedefs)
				if(ld.Marked) result.Lines.Add(new Line2D(ld.Start.Position, ld.End.Position));
			foreach(Vertex v in map.Vertices)
				if(v.Marked) result.Points.Add(v.Position);
			foreach(Thing t in map.Things)
			{
				if(!t.Marked) continue;
				result.Things.Add(new CapturedThing { Position = (Vector2D)t.Position, Size = t.Size });
				result.Points.Add((Vector2D)t.Position);
			}

			bool oldmapischanged = General.Map.IsChanged;
			MapSet copyset = null;
			try
			{
				copyset = map.CloneMarked();
				result.VertexCount = copyset.Vertices.Count;
				result.LinedefCount = copyset.Linedefs.Count;
				result.SidedefCount = copyset.Sidedefs.Count;
				result.SectorCount = copyset.Sectors.Count;
				result.ThingCount = copyset.Things.Count;
				using(MemoryStream memstream = new MemoryStream())
				{
					if(!(General.Map.FormatInterface is UniversalMapSetIO)) copyset.TranslateToUDMF(General.Map.FormatInterface.GetType());
					new ClipboardStreamWriter().Write(copyset, memstream);
					result.Payload = memstream.ToArray();
				}
			}
			finally
			{
				if(copyset != null) copyset.Dispose();
				if(!oldmapischanged) General.Map.ForceMapIsChangedFalse();
			}

			General.Editing.Mode.OnCopyEnd();
			General.Plugins.OnCopyEnd();
			return result;
		}

		// Adds a captured payload to the map and leaves exactly the new elements marked.
		// No undo, mode or plugin callbacks and no tag changes: the caller does those.
		public static bool InsertCaptured(byte[] payload)
		{
			MapSet map = General.Map.Map;
			map.ClearAllMarks(true);
			map.BeginAddRemove();
			bool ok;
			try
			{
				using(Stream stream = new MemoryStream(payload, false))
					ok = new ClipboardStreamReader().Read(map, stream);
			}
			catch(Exception e)
			{
				ok = false;
				General.ErrorLogger.Add(ErrorType.Error, "Unable to insert geometry. " + e.GetType().Name + ": " + e.Message);
				General.WriteLogLine(e.StackTrace);
			}
			finally
			{
				map.EndAddRemove();
			}
			if(!ok) return false;

			map.InvertAllMarks();
			if(!(General.Map.FormatInterface is UniversalMapSetIO)) map.TranslateFromUDMF();
			foreach(Thing t in map.GetMarkedThings(true)) t.UpdateConfiguration();
			return true;
		}

		// Null when inserting the selection this many times stays inside the map format's limits, else which one it passes
		public static string CheckCapturedLimits(CapturedSelection source, int copies)
		{
			MapSet map = General.Map.Map;
			IMapSetIO io = General.Map.FormatInterface;
			long n = copies;
			if(map.Vertices.Count + n * source.VertexCount >= io.MaxVertices) return "too many vertices for the map format";
			if(map.Linedefs.Count + n * source.LinedefCount >= io.MaxLinedefs) return "too many linedefs for the map format";
			if(map.Sidedefs.Count + n * source.SidedefCount >= io.MaxSidedefs) return "too many sidedefs for the map format";
			if(map.Sectors.Count + n * source.SectorCount >= io.MaxSectors) return "too many sectors for the map format";
			if(map.Things.Count + n * source.ThingCount >= io.MaxThings) return "too many things for the map format";
			return null;
		}

		// The paste options Paste uses, for tools that paste on their own
		public static PasteOptions DefaultPasteOptions { get { return General.Settings.PasteOptions.Copy(); } }

		// Tells the plugins about geometry added through InsertCaptured, once for the whole operation
		public static void NotifyInserted(PasteOptions options)
		{
			General.Plugins.OnPasteEnd(options);
		}

		private static PasteOptions AskPasteOptions()
		{
			using(PasteOptionsForm form = new PasteOptionsForm())
				return form.ShowDialog(General.MainWindow) == DialogResult.OK ? form.Options : null;
		}

		public static void PasteHistoryEntry(ClipboardHistoryEntry entry, bool askoptions)
		{
			if(entry == null || General.Map == null || General.Map.IsDisposed || General.Editing.Mode == null) return;
			if(!General.Editing.Mode.Attributes.AllowCopyPaste)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Paste is not available in this mode.");
				return;
			}
			PasteOptions options = askoptions ? AskPasteOptions() : General.Settings.PasteOptions;
			if(options == null) return;
			PasteCore(options, "Paste from history", map =>
			{
				using(Stream stream = new MemoryStream(entry.Payload, false))
					return new ClipboardStreamReader().Read(map, stream);
			}, true);
		}

		public static bool PromoteHistoryEntry(ClipboardHistoryEntry entry)
		{
			if(entry == null || !SetClipboardData(entry.Payload)) return false;
			General.ClipboardHistory.MoveToTop(entry);
			return true;
		}

		// This performs the paste.
		public static void DoPasteSelection(PasteOptions options)
		{
			// Check if possible to copy/paste
			if(General.Editing.Mode.Attributes.AllowCopyPaste)
			{
				#if !MONO_WINFORMS
				bool havepastedata = Clipboard.ContainsData(CLIPBOARD_DATA_FORMAT); //mxd
				bool havedb2pastedata = Clipboard.ContainsData(CLIPBOARD_DATA_FORMAT_DB2); //mxd
				#else
				// Mono's Clipboard can hang forever on an external INCR owner, so read those on a private connection (upstream #1377)
				bool havedb2pastedata = false;
				string cliptext = null;
				ClipboardReadResult readresult = justcopied ? ClipboardReadResult.SelfOwned : X11ClipboardReader.Read(CLIPBOARD_DATA_FORMAT, CLIPBOARD_READ_TIMEOUT_MS, out cliptext);
				switch(readresult)
				{
					case ClipboardReadResult.Busy:
						General.Interface.DisplayStatus(StatusType.Warning, "Failed to perform a Clipboard operation...");
						return;

					case ClipboardReadResult.SelfOwned:
					case ClipboardReadResult.Unavailable:
						try
						{
							cliptext = Clipboard.GetText();
						}
						catch(Exception)
						{
							cliptext = null;
						}
						break;
				}
				bool havepastedata = cliptext != null && cliptext.Length > CLIPBOARD_DATA_FORMAT.Length && cliptext.StartsWith(CLIPBOARD_DATA_FORMAT, StringComparison.Ordinal);
				#endif
				
				// Anything to paste?
				if(havepastedata || havedb2pastedata)
				{
					#if !MONO_WINFORMS
					using(Stream stream = (Stream)Clipboard.GetData(havepastedata ? CLIPBOARD_DATA_FORMAT : CLIPBOARD_DATA_FORMAT_DB2))
					{
						if(stream == null) return;
						PasteCore(options, "Paste", map =>
						{
							if(havepastedata)
							{
								stream.Seek(0, SeekOrigin.Begin);
								return new ClipboardStreamReader().Read(map, stream);
							}
							UniversalStreamReader reader = new UniversalStreamReader(new Dictionary<MapElementType, Dictionary<string, UniversalType>>());
							reader.StrictChecking = false;
							reader.Read(map, stream);
							return true;
						}, false);
					}
					#else
					PasteCore(options, "Paste", map =>
					{
						using(Stream stream = new MemoryStream(Convert.FromBase64String(cliptext.Substring(CLIPBOARD_DATA_FORMAT.Length))))
							return new ClipboardStreamReader().Read(map, stream);
					}, false);
					#endif
				}
				else
				{
                    // Nothing useful on the clipboard
                    // [ZZ] don't beep if 3D mode is currently engaged. the 3D mode allows you to copy/paste non-geometry stuff.
                    //      note that this is a hack and probably needs to be fixed properly by making it beep elsewhere so that the current active mode can decide this.
                    if (!(General.Editing.Mode is VisualMode))
                    {
                        General.MessageBeep(MessageBeepType.Warning);
                    }
                }
			}
			else
			{
				// Paste not allowed
				General.MessageBeep(MessageBeepType.Warning);
			}
		}

		private static void PasteCore(PasteOptions options, string undodesc, Func<MapSet, bool> read, bool fromhistory)
		{
			General.Editing.DisengageVolatileMode();
			if(!General.Plugins.OnPasteBegin(options)) return;
			if(!General.Editing.Mode.OnPasteBegin(options.Copy()))
			{
				if(fromhistory) General.Interface.DisplayStatus(StatusType.Warning, "Paste is not available in this mode.");
				return;
			}

			General.MainWindow.DisplayStatus(StatusType.Action, "Pasted selected elements.");
			General.Map.UndoRedo.CreateUndo(undodesc);
			MapSet map = General.Map.Map;
			map.ClearAllMarks(true);
			map.BeginAddRemove();
			bool ok;
			try
			{
				ok = read(map);
			}
			catch(Exception e)
			{
				ok = false;
				General.ErrorLogger.Add(ErrorType.Error, "Unable to paste geometry. " + e.GetType().Name + ": " + e.Message);
				General.WriteLogLine(e.StackTrace);
				General.Interface.DisplayStatus(StatusType.Warning, "Unable to paste geometry. See log file for error details.");
			}
			finally
			{
				map.EndAddRemove();
			}
			if(!ok)
			{
				// WithdrawUndo performs a real undo, so finish the add/remove batch first.
				General.Map.UndoRedo.WithdrawUndo();
				General.Map.Map.ClearAllMarks(true);
				return;
			}

			map.InvertAllMarks();
			List<Thing> things = map.GetMarkedThings(true);
			int totalpasted = things.Count + map.GetMarkedVertices(true).Count + map.GetMarkedLinedefs(true).Count
				+ map.GetMarkedSidedefs(true).Count + map.GetMarkedSectors(true).Count;
			if(totalpasted > 0)
			{
				if(!(General.Map.FormatInterface is UniversalMapSetIO)) map.TranslateFromUDMF();
				if(options.ChangeTags == PasteOptions.TAGS_REMOVE) Tools.RemoveMarkedTags();
				if(options.ChangeTags == PasteOptions.TAGS_RENUMBER) Tools.RenumberMarkedTags();
				if(options.RemoveActions) Tools.RemoveMarkedActions();
				foreach(Thing t in things) t.UpdateConfiguration();
				General.Map.ThingsFilter.Update();
				General.Editing.Mode.OnPasteEnd(options.Copy());
				General.Plugins.OnPasteEnd(options);
			}
		}
		
#endregion
		
#region ================== Actions
		
		// This copies the current selection
		[BeginAction("copyselection")]
		public void CopySelection()
		{
			DoCopySelection("Copied selected elements.", true);
		}
		
		// This cuts the current selection
		[BeginAction("cutselection")]
		public void CutSelection()
		{
			// Copy selected geometry
			if(DoCopySelection("Cut selected elements.", true))
			{
				// Get the delete action and check if it's bound
				Actions.Action deleteitem = General.Actions["builder_deleteitem"];
				if(deleteitem.BeginBound)
				{
					// Perform delete action
					deleteitem.Begin();
					deleteitem.End();
				}
				else
				{
					// Action not bound
					General.Interface.DisplayStatus(StatusType.Warning, "Cannot remove that in this mode.");
				}
			}
		}
		
		// This pastes what is on the clipboard and marks the new geometry
		[BeginAction("pasteselectionspecial")]
		public void PasteSelectionSpecial()
		{
			// Check if possible to copy/paste
			if(General.Editing.Mode.Attributes.AllowCopyPaste)
			{
				PasteOptions options = AskPasteOptions();
				if(options != null) DoPasteSelection(options);
			}
			else
			{
				// Paste not allowed
				General.MessageBeep(MessageBeepType.Warning);
			}
		}
		
		// This pastes what is on the clipboard and marks the new geometry
		[BeginAction("pasteselection")]
		public void PasteSelection()
		{
			DoPasteSelection(General.Settings.PasteOptions);
		}

		// This creates a new prefab from selection
		[BeginAction("createprefab")]
		public void CreatePrefab()
		{
			// Check if possible to copy/paste
			if(General.Editing.Mode.Attributes.AllowCopyPaste)
			{
				Cursor oldcursor = Cursor.Current;
				Cursor.Current = Cursors.WaitCursor;
				
				MemoryStream data = MakePrefab();
				if(data != null)
				{
					Cursor.Current = oldcursor;
					
					SaveFileDialog savefile = new SaveFileDialog();
					savefile.Filter = "Doom Builder Prefabs (*.dbprefab)|*.dbprefab";
					savefile.Title = "Save Prefab As";
					savefile.AddExtension = true;
					savefile.CheckPathExists = true;
					savefile.OverwritePrompt = true;
					savefile.ValidateNames = true;
					if(NativeFileDialogs.Show(savefile, General.MainWindow) == DialogResult.OK)
					{
						try
						{
							Cursor.Current = Cursors.WaitCursor;
							if(File.Exists(savefile.FileName)) File.Delete(savefile.FileName);
							File.WriteAllBytes(savefile.FileName, data.ToArray());
							General.Settings.RecentPrefabs.Add(savefile.FileName);
						}
						catch(Exception e)
						{
							Cursor.Current = oldcursor;
							General.ErrorLogger.Add(ErrorType.Error, e.GetType().Name + " while writing prefab to file: " + e.Message);
							General.WriteLogLine(e.StackTrace);
							General.ShowErrorMessage("Error while writing prefab to file! See log file for error details.", MessageBoxButtons.OK);
						}
					}
					data.Dispose();
				}
				else
				{
					// Can't make a prefab right now
					General.MessageBeep(MessageBeepType.Warning);
				}
				
				// Done
				General.MainWindow.UpdateInterface();
				Cursor.Current = oldcursor;
			}
			else
			{
				// Create prefab not allowed
				General.MessageBeep(MessageBeepType.Warning);
			}
		}
		
		// This pastes a prefab from file
		[BeginAction("insertprefabfile")]
		public void InsertPrefabFile()
		{
			// Check if possible to copy/paste
			if(General.Editing.Mode.Attributes.AllowCopyPaste)
			{
				PasteOptions options = General.Settings.PasteOptions.Copy();

				// Cancel volatile mode
				General.Editing.DisengageVolatileMode();

				// Let the plugins know
				if(General.Plugins.OnPasteBegin(options))
				{
					// Ask the editing mode to prepare selection for pasting.
					if(General.Editing.Mode.OnPasteBegin(options))
					{
						Cursor oldcursor = Cursor.Current;

						OpenFileDialog openfile = new OpenFileDialog();
						openfile.Filter = "Doom Builder Prefabs (*.dbprefab)|*.dbprefab";
						openfile.Title = "Open Prefab";
						openfile.AddExtension = false;
						openfile.CheckFileExists = true;
						openfile.Multiselect = false;
						openfile.ValidateNames = true;
						if(NativeFileDialogs.Show(openfile, General.MainWindow) == DialogResult.OK)
						{
							FileStream stream = null;

							try
							{
								Cursor.Current = Cursors.WaitCursor;
								stream = File.OpenRead(openfile.FileName);
							}
							catch(Exception e)
							{
								Cursor.Current = oldcursor;
								General.ErrorLogger.Add(ErrorType.Error, e.GetType().Name + " while reading prefab from file: " + e.Message);
								General.WriteLogLine(e.StackTrace);
								General.ShowErrorMessage("Error while reading prefab from file! See log file for error details.", MessageBoxButtons.OK);
							}

							if(stream != null)
							{
								PastePrefab(stream, options);
								General.Settings.RecentPrefabs.Add(openfile.FileName);
								stream.Dispose();
							}
							General.MainWindow.UpdateInterface();
						}

						Cursor.Current = oldcursor;
					}
				}
			}
			else
			{
				// Insert not allowed
				General.MessageBeep(MessageBeepType.Warning);
			}
		}
		
		// This pastes the most recently inserted or saved prefab
		[BeginAction("insertpreviousprefab")]
		public void InsertPreviousPrefab()
		{
			string path = General.Settings.RecentPrefabs.First;
			if(!General.Editing.Mode.Attributes.AllowCopyPaste || path == null)
			{
				// Insert not allowed, or no prefab was used yet
				General.MessageBeep(MessageBeepType.Warning);
				return;
			}

			InsertPrefabFromFile(path);
		}

		// This picks one of the recently used prefab files from a ring and pastes it
		[BeginAction("insertrecentprefab")]
		public void InsertRecentPrefab()
		{
			if(!General.Editing.Mode.Attributes.AllowCopyPaste)
			{
				General.MessageBeep(MessageBeepType.Warning);
				return;
			}

			// Visual modes take no paste, so say so before a ring opens for nothing
			if(General.Editing.Mode is VisualMode)
			{
				General.MessageBeep(MessageBeepType.Warning);
				General.Interface.DisplayStatus(StatusType.Warning, "Prefabs can't be inserted in Visual mode.");
				return;
			}

			List<string> paths = new List<string>(General.Settings.RecentPrefabs.Entries);
			if(paths.Count == 0)
			{
				InsertPrefabFile();
				return;
			}

			// The ring opens before the mode prepares for a paste, so a cancelled ring changes nothing
			List<string> labels = RecentPrefabs.Labels(paths);
			labels.Add("Browse...");
			General.Interface.ShowChoiceRing("Prefab", labels, index =>
			{
				// The pick can come after the action returned
				if(General.Map == null || General.Map.CopyPaste != this || General.Editing.Mode == null || !General.Editing.Mode.Attributes.AllowCopyPaste) return;
				if(index == paths.Count) InsertPrefabFile();
				else InsertPrefabFromFile(paths[index]);
			});
		}

		// Pastes the prefab file and puts it first in the recent list; a file that is gone leaves the list
		private bool InsertPrefabFromFile(string path)
		{
			if(!File.Exists(path))
			{
				General.MessageBeep(MessageBeepType.Warning);
				General.Settings.RecentPrefabs.Remove(path);
				General.Interface.DisplayStatus(StatusType.Warning, "Prefab file no longer exists: " + RecentPrefabs.Labels(new[] { path })[0]);
				General.MainWindow.UpdateInterface();
				return false;
			}

			PasteOptions options = General.Settings.PasteOptions.Copy();

			// Cancel volatile mode
			General.Editing.DisengageVolatileMode();

			// Let the plugins know, then ask the editing mode to prepare selection for pasting
			if(!General.Plugins.OnPasteBegin(options) || !General.Editing.Mode.OnPasteBegin(options))
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Prefabs can't be inserted in this mode.");
				return false;
			}

			Cursor oldcursor = Cursor.Current;
			FileStream stream = null;

			try
			{
				Cursor.Current = Cursors.WaitCursor;
				stream = File.OpenRead(path);
			}
			catch(Exception e)
			{
				Cursor.Current = oldcursor;
				General.ErrorLogger.Add(ErrorType.Error, e.GetType().Name + " while reading prefab from file: " + e.Message);
				General.WriteLogLine(e.StackTrace);
				General.ShowErrorMessage("Error while reading prefab from file! See log file for error details.", MessageBoxButtons.OK);
			}

			if(stream != null)
			{
				PastePrefab(stream, options);
				stream.Dispose();
				General.Settings.RecentPrefabs.Add(path);
			}
			General.MainWindow.UpdateInterface();
			Cursor.Current = oldcursor;
			return (stream != null);
		}
		
#endregion
	}
}
