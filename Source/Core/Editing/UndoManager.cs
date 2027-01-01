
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
using System.Threading;
using System.Windows.Forms;
using System.IO;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Plugins;
using CodeImp.DoomBuilder.Windows;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.Collab;

#endregion

namespace CodeImp.DoomBuilder.Editing
{
	public class UndoManager : IDisposable
	{
		#region ================== Constants

		// Maximum undo/redo levels
		private const int MAX_UNDO_LEVELS = 2000;

		// Moves on every recorded map change (even one an undo group already holds), undo and redo; never on a copy of the map
		internal long ChangeVersion { get { return changeversion; } }
		
		// Default stream capacity
		private const int STREAM_CAPACITY = 1000;
		
		// Stream codes
		// "Prp" stands for property changes (uses the ReadWrite functions)
		// "Ref" stands for reference changes
		private enum StreamCodes : byte
		{
			AddVertex,
			RemVertex,
			PrpVertex,
			AddLinedef,
			RemLinedef,
			PrpLinedef,
			RefLinedefStart,
			RefLinedefEnd,
			RefLinedefFront,
			RefLinedefBack,
			AddSidedef,
			RemSidedef,
			PrpSidedef,
			RefSidedefSector,
			AddSector,
			RemSector,
			PrpSector,
			AddThing,
			RemThing,
			PrpThing,
			IndexLinedef,
			IndexThing,
			IndexSector,
			IndexVertex,
		}
		
		#endregion

		#region ================== Variables

		// Undo and redo stacks
		private List<UndoSnapshot> undos;
		private List<UndoSnapshot> redos;

		// Redo levels an edit discarded, kept restorable. Locked like the stacks.
		private UndoBranchStash<UndoSnapshot> branch;

		// Grouping
		private Plugin lastgroupplugin;
		private int lastgroupid;
		private int lastgrouptag;
		
		// Unique tickets
		private int ticketid;
		
		// Writing stream
		private UndoSnapshot snapshot;
		private bool isundosnapshot;
		private MemoryStream stream;
		private SerializerStream ss;
		private int commandswritten;
		private long prevstreamlength;
		private bool ignorepropchanges;
		private bool isrecordingcommand;
		private MapElement propsrecorded;
		private long changeversion;
		private bool geometrychanged;
		private bool populationchanged;
		
		// A run gathering its undos into one level (macros). The level in flight when it began is
		// parked, so a run that records nothing resumes it exactly and the redos stay untouched.
		private UndoCompound compound;
		private bool compoundrollback;
		private bool compoundpreviouschanged;
		// In a shared session: an edit of the run left with no level to hold it
		private bool compoundunheld;
		private UndoSnapshot parkedsnapshot;
		private bool parkedisredo;
		private MemoryStream parkedstream;
		private SerializerStream parkedss;
		private int parkedcommands;
		private MapElement parkedprops;

		// Lets a withdraw of the newest level restore an unchanged map's flag
		private UndoChangedBaseline baseline;
		private readonly UndoWithdrawSelection withdrawselection = new UndoWithdrawSelection();

		// The editor around this manager, or a stand-in for it
		private readonly IUndoHost host;
		private readonly bool actionsbound;

		// A shared session: while set, records name elements by ID instead of index
		private UndoSessionGuard session;
		private int sessionwrites;
		private bool sessionrefused;

		// The undo, redo or branch restore that is playing in a session, and the history from before it
		private UndoPlayback openaction;
		private bool withdrawing;
		// Set while a branch restore redoes the branch's own levels
		private bool restoringbranch;

		// Moves whenever a level is made, played, removed or returned
		private long historyepoch;

		// Test hook: called with each level right before it plays back
		internal Action<UndoSnapshot> PlaybackProbe;

		// The stacks as they stood before an action, so a failed one leaves no trace
		private sealed class HistoryState
		{
			public UndoSnapshot[] Undos, Redos, Branch;
			public UndoSnapshot Flight;
			public bool FlightIsRedo;
			public int Commands;
			public int BranchDepth;
			public bool BranchForked;
		}

		// Background thread
		private volatile bool dobackgroundwork;
		private Thread backgroundthread;
		
		// Disposing
		private bool isdisposed;

		#endregion

		#region ================== Properties

		public UndoSnapshot NextUndo
		{
			get
			{
				if(!isundosnapshot && (snapshot != null))
					return snapshot;
				else if(undos.Count > 0)
					return undos[0];
				else
					return null;
			}
		}
		
		public UndoSnapshot NextRedo
		{
			get
			{
				if(isundosnapshot && (snapshot != null))
					return snapshot;
				else if((parkedsnapshot != null) && parkedisredo)
					return parkedsnapshot;
				else if(redos.Count > 0)
					return redos[0];
				else
					return null;
			}
		}
		
		public bool IsDisposed { get { return isdisposed; } }
		
		/// <summary>
		/// This can be used to ignore insignificant element property changes. Any property changes
		/// that are made while this is set to True will not be undoable. Use with great care!
		/// </summary>
		public bool IgnorePropChanges { get { return ignorepropchanges; } set { ignorepropchanges = value; } }
		
		/// <summary>
		/// After undo or redo, this returns if the geometry changed. This includes add/remove operations
		/// on sectors, linedefs, sidedefs and vertices, references changes and property changes on vertices.
		/// </summary>
		public bool GeometryChanged { get { return geometrychanged; } }
		public bool RestoringSelection { get; private set; }

		/// <summary>
		/// After undo or redo, this returns if things were added/removed. This does not include thing property changes.
		/// </summary>
		public bool PopulationChanged { get { return populationchanged; } }

		/// <summary>
		/// True while redo levels discarded by an edit can be brought back with RestoreDiscardedBranch.
		/// </summary>
		public bool HasDiscardedBranch { get { return branch.HasBranch; } }

		/// <summary>
		/// Number of levels RestoreDiscardedBranch would bring back.
		/// </summary>
		public int DiscardedBranchCount { get { return branch.Count; } }

		// True between BeginCompound and EndCompound or RollbackCompound
		internal bool CompoundActive { get { return compound.Active; } }

		// The run hit a cancel, an undo or redo, or a history clear; read before ending it
		internal bool CompoundAborted { get { return compound.Aborted; } }
		internal string CompoundAbortReason { get { return compound.AbortReason; } }

		// The history was cleared under the run (a map switch), which also ended it
		internal bool CompoundDropped { get { return compound.Dropped; } }

		#endregion

		#region ================== Events

		/// <summary>
		/// Raised after the discarded branch is stashed, swapped or dropped.
		/// </summary>
		public event EventHandler BranchChanged;

		// Raised for every CreateUndo outside a compound run, grouped or not
		internal event UndoCreatedHandler UndoRequested;

		#endregion

		#region ================== Constructor / Disposer

		// Constructor
		internal UndoManager() : this(new EditorUndoHost(), true)
		{
			// Bind any methods
			General.Actions.BindMethods(this);
			actionsbound = true;
		}

		// Without background, no thread moves older levels to disk
		internal UndoManager(IUndoHost host, bool background)
		{
			// Initialize
			this.host = host;
			ticketid = 1;
			undos = new List<UndoSnapshot>(MAX_UNDO_LEVELS + 1);
			redos = new List<UndoSnapshot>(MAX_UNDO_LEVELS + 1);
			branch = new UndoBranchStash<UndoSnapshot>();
			compound = new UndoCompound();
			baseline = new UndoChangedBaseline();

			// Start background thread
			if(background)
			{
				backgroundthread = new Thread(BackgroundThread);
				backgroundthread.Name = "Snapshot Compressor";
				backgroundthread.Priority = ThreadPriority.Lowest;
				backgroundthread.IsBackground = true;
				backgroundthread.Start();
			}

			// We have no destructor
			GC.SuppressFinalize(this);
		}

		// Disposer
		public void Dispose()
		{
			// Not already disposed?
			if(!isdisposed)
			{
				// Unbind any methods
				if(actionsbound) General.Actions.UnbindMethods(this);

				// Stop the thread and wait for it to end
				if(backgroundthread != null)
				{
					backgroundthread.Interrupt();
					backgroundthread.Join();
					backgroundthread = null;
				}
				
				// Clean up
				ClearUndos();
				ClearRedos();
				foreach(UndoSnapshot u in branch.Invalidate()) u.Dispose();
				General.WriteLogLine("All undo and redo levels cleared.");

				//mxd
				if(snapshot != null) { snapshot.Dispose(); snapshot = null; }
				if(parkedsnapshot != null) { parkedsnapshot.Dispose(); parkedsnapshot = null; parkedss = null; parkedstream = null; }
				if(ss != null) { ss.Dispose(); ss = null; }
				if(stream != null) { stream.Dispose(); stream = null; }
				
				// Done
				isdisposed = true;
			}
		}

		#endregion

		#region ================== Private Methods

		// This clears the redos
		private void ClearRedos()
		{
			lock(redos)
			{
				// Dispose all redos
				foreach(UndoSnapshot u in redos) u.Dispose();
				redos.Clear();
				
				// If the current snapshot is meant for redo, trash it also
				if(isundosnapshot && (snapshot != null))
				{
					FinishRecording();
					if(snapshot.Session != null) snapshot.Session.Forget();
					isundosnapshot = false;
					snapshot = null;
				}
			}
		}

		// This clears the undos
		private void ClearUndos()
		{
			lock(undos)
			{
				// Dispose all undos
				foreach(UndoSnapshot u in undos) u.Dispose();
				undos.Clear();
				
				// If the current snapshot is meant for undo, trash it also
				if(!isundosnapshot && (snapshot != null))
				{
					FinishRecording();
					if(snapshot.Session != null) snapshot.Session.Forget();
					isundosnapshot = false;
					snapshot = null;
				}
			}
		}

		// This checks and removes a level when the limit is reached
		private void LimitUndoRedoLevel(List<UndoSnapshot> list)
		{
			// A session's action may have to put its levels back; its end applies the limit
			if(openaction != null) return;

			// Too many?
			if(list.Count > MAX_UNDO_LEVELS)
			{
				// Remove one and dispose map
				UndoSnapshot u = list[list.Count - 1];
				u.Dispose();
				list.RemoveAt(list.Count - 1);
			}
		}

		private int UndoLevelCount { get { return undos.Count + ((!isundosnapshot && (snapshot != null)) ? 1 : 0) + (((parkedsnapshot != null) && !parkedisredo) ? 1 : 0); } }
		private int RedoLevelCount { get { return redos.Count + ((isundosnapshot && (snapshot != null)) ? 1 : 0) + (((parkedsnapshot != null) && parkedisredo) ? 1 : 0); } }

		// Moves the redo levels, in-flight one first, into the branch stash instead of disposing them.
		// The caller raises BranchChanged once its own state change is complete.
		private bool StashRedos()
		{
			bool changed = ValidateBranch();
			List<UndoSnapshot> discarded = new List<UndoSnapshot>();
			lock(redos)
			{
				if(isundosnapshot && (snapshot != null))
				{
					FinishRecording();
					discarded.Add(snapshot);
					snapshot = null;
					stream = null;
					isundosnapshot = false;
				}
				discarded.AddRange(redos);
				redos.Clear();
			}

			if(discarded.Count == 0) return changed;

			// An ordinary undo-then-edit must not replace a larger branch that is still reachable
			if(branch.KeepsOver(discarded.Count))
			{
				foreach(UndoSnapshot u in discarded) u.Dispose();
				General.WriteLogLine("Disposed " + discarded.Count + " discarded redo levels, keeping the larger restorable branch of " + branch.Count + ".");
				if(discarded.Count > 1)
				{
					string dropnotice = discarded.Count + " undone changes dropped; " + branch.Count + " older ones still restorable.";
					host.PostStatus(StatusType.Warning, dropnotice);
				}
				return changed;
			}

			foreach(UndoSnapshot u in discarded) u.StoreOnDisk = true;
			List<UndoSnapshot> replaced;
			lock(branch) replaced = branch.Stash(discarded);
			foreach(UndoSnapshot u in replaced) u.Dispose();
			dobackgroundwork = true;

			General.WriteLogLine("Stashed " + discarded.Count + " discarded redo levels as a restorable branch" + (replaced.Count > 0 ? ", dropping the previous " + replaced.Count : "") + ".");
			// Posted, so the edit's own "Created ..." status, set after CreateUndo returns, doesn't hide it.
			// Kept short: the status label clips early in a narrow (~1000 px) window.
			if(discarded.Count > 1)
			{
				string notice = discarded.Count + " undone changes kept: Edit > Restore Discarded Changes.";
				host.PostStatus(StatusType.Info, notice);
			}
			return true;
		}

		// Drops the stashed branch. Returns true when there was one.
		private bool DropBranch(string reason)
		{
			List<UndoSnapshot> dropped;
			lock(branch) dropped = branch.Invalidate();
			if(dropped.Count == 0) return false;
			foreach(UndoSnapshot u in dropped) u.Dispose();
			General.WriteLogLine("Dropped the discarded undo branch (" + dropped.Count + " levels): " + reason + ".");
			return true;
		}

		// Drops the branch once its branch point is no longer reachable (the level limit trimmed it)
		private bool ValidateBranch()
		{
			if(!branch.HasBranch || branch.IsValid(UndoLevelCount, RedoLevelCount)) return false;
			return DropBranch("branch point out of reach, depth " + branch.Depth);
		}

		private void RaiseBranchChanged()
		{
			if(BranchChanged != null) BranchChanged(this, EventArgs.Empty);
		}

		// Background thread
		private void BackgroundThread()
		{
			// Dispose's Interrupt can land on any lock or Sleep in here
			try
			{
				while(true)
				{
					if(dobackgroundwork)
					{
						// First set dobackgroundwork to false before performing the work so
						// that it can be set to true again when another pass is needed
						dobackgroundwork = false;

						try
						{
							int undolevel = 0;
							UndoSnapshot us;
							while(true)
							{
								// Get the next snapshot or leave
								lock(undos)
								{
									if(undolevel < undos.Count)
										us = undos[undolevel];
									else
										break;
								}

								// Write to file or load from file, if needed
								if(us.StoreOnDisk && !us.IsOnDisk)
									us.WriteToFile();
								else if(!us.StoreOnDisk && us.IsOnDisk)
									us.RestoreFromFile();

								// Next
								undolevel++;
							}

							int redolevel = 0;
							while(true)
							{
								// Get the next snapshot or leave
								lock(redos)
								{
									if(redolevel < redos.Count)
										us = redos[redolevel];
									else
										break;
								}

								// Write to file or load from file, if needed
								if(us.StoreOnDisk && !us.IsOnDisk)
									us.WriteToFile();
								else if(!us.StoreOnDisk && us.IsOnDisk)
									us.RestoreFromFile();

								// Next
								redolevel++;
							}

							int branchlevel = 0;
							while(true)
							{
								lock(branch)
								{
									if(branchlevel < branch.Count)
										us = branch[branchlevel];
									else
										break;
								}

								if(us.StoreOnDisk && !us.IsOnDisk)
									us.WriteToFile();
								else if(!us.StoreOnDisk && us.IsOnDisk)
									us.RestoreFromFile();

								branchlevel++;
							}
						}
						// Eating the interrupt here would leave Dispose's Join waiting forever
						catch(ThreadInterruptedException) { throw; }
						catch(Exception e)
						{
							// A snapshot that failed to move stays where it was, so carry on
							General.WriteLogLine("Undo snapshot compressor failed: " + e);
							General.ErrorLogger.Add(ErrorType.Error, "Undo snapshot compressor failed. " + e.GetType().Name + ": " + e.Message);
						}
					}

					Thread.Sleep(30);
				}
			}
			catch(ThreadInterruptedException) { }
		}
		
		// This starts a new recording
		private void StartRecording(string description) { StartRecording(description, null); }

		// origin is the level whose playback this one records
		private void StartRecording(string description, UndoSnapshot origin)
		{
			stream = new MemoryStream(STREAM_CAPACITY);
			ss = new SerializerStream(stream);
			ss.Begin();
			commandswritten = 0;
			propsrecorded = null;
			historyepoch++;
			snapshot = new UndoSnapshot(description, stream, ticketid);
			if(session != null) snapshot.Session = session.NewLevel(snapshot, origin);
		}

		// This finishes recording
		private void FinishRecording()
		{
			// End current recording
			if((stream != null) && (ss != null))
			{
				propsrecorded = null;
				ss.wInt(commandswritten);
				ss.End();
				ss = null;
				if((snapshot != null) && (snapshot.Session != null)) snapshot.Session.Freeze();
			}
		}
		
		// This begins writing to the record stream
		private bool BeginRecordData(StreamCodes code)
		{
			changeversion++;
			if((ss == null) || isdisposed || (sessionwrites > 0)) return false;
			isrecordingcommand = true;
			prevstreamlength = stream.Length;
			ss.wByte((byte)code);
			return true;
		}

		// This ends writing to the record stream
		private void EndRecordData()
		{
			// We write the difference in bytes to the stream so that
			// the stream can be read from the end backwards
			int delta = (int)(stream.Length - prevstreamlength);
			ss.wInt(delta);
			commandswritten++;
			isrecordingcommand = false;
		}

		// This outputs record info, if desired
		/*private void LogRecordInfo(string info)
		{
			#if DEBUG
				//General.WriteLogLine(info);
			#endif
		}*/

		// This plays back a stream in reverse
		private void PlaybackStream(MemoryStream pstream)
		{
			General.Map.Map.AutoRemove = false;
			
			pstream.Seek(0, SeekOrigin.Begin);
			DeserializerStream ds = new DeserializerStream(pstream);
			ds.Begin();
			
			if(pstream.Length > 4)
			{
				// Start at the end
				pstream.Seek(ds.EndPosition - 4, SeekOrigin.Begin);
				int numcmds; ds.rInt(out numcmds);
				pstream.Seek(-8, SeekOrigin.Current);
				while(numcmds > 0)
				{
					// Go back up the stream to the beginning of the prev command
					int len; ds.rInt(out len);
					pstream.Seek(-(len + 4), SeekOrigin.Current);

					// Play back the command
					long beginpos = pstream.Position;
					byte cmd; ds.rByte(out cmd);
					switch((StreamCodes)cmd)
					{
						case StreamCodes.AddVertex: PlayAddVertex(ds); break;
						case StreamCodes.RemVertex: PlayRemVertex(ds); break;
						case StreamCodes.PrpVertex: PlayPrpVertex(ds); break;
						case StreamCodes.AddLinedef: PlayAddLinedef(ds); break;
						case StreamCodes.RemLinedef: PlayRemLinedef(ds); break;
						case StreamCodes.PrpLinedef: PlayPrpLinedef(ds); break;
						case StreamCodes.RefLinedefStart: PlayRefLinedefStart(ds); break;
						case StreamCodes.RefLinedefEnd: PlayRefLinedefEnd(ds); break;
						case StreamCodes.RefLinedefFront: PlayRefLinedefFront(ds); break;
						case StreamCodes.RefLinedefBack: PlayRefLinedefBack(ds); break;
						case StreamCodes.AddSidedef: PlayAddSidedef(ds); break;
						case StreamCodes.RemSidedef: PlayRemSidedef(ds); break;
						case StreamCodes.PrpSidedef: PlayPrpSidedef(ds); break;
						case StreamCodes.RefSidedefSector: PlayRefSidedefSector(ds); break;
						case StreamCodes.AddSector: PlayAddSector(ds); break;
						case StreamCodes.RemSector: PlayRemSector(ds); break;
						case StreamCodes.PrpSector: PlayPrpSector(ds); break;
						case StreamCodes.AddThing: PlayAddThing(ds); break;
						case StreamCodes.RemThing: PlayRemThing(ds); break;
						case StreamCodes.PrpThing: PlayPrpThing(ds); break;
						case StreamCodes.IndexLinedef: PlayIndexLinedef(ds); break;
						case StreamCodes.IndexThing: PlayIndexThing(ds); break;
						case StreamCodes.IndexSector: PlayIndexSector(ds); break;
						case StreamCodes.IndexVertex: PlayIndexVertex(ds); break;
					}
					
					// Sanity check
					if((beginpos + len) != pstream.Position)
						throw new Exception("The last command did not read the same amount of data that was written for this command!");
					
					// Go back for next command
					pstream.Seek(-(len + 4), SeekOrigin.Current);

					numcmds--;
				}
			}

			//mxd
			ds.End();
			ds.Dispose();
			
			General.Map.Map.AutoRemove = true;
		}
		
		#endregion
		
		#region ================== Public Methods
		
		// This makes a list of the undo levels in order they will be undone
		public List<UndoSnapshot> GetUndoList()
		{
			List<UndoSnapshot> list = new List<UndoSnapshot>(undos.Count + 2);
			if(!isundosnapshot && (snapshot != null))
				list.Add(snapshot);
			if((parkedsnapshot != null) && !parkedisredo)
				list.Add(parkedsnapshot);
			list.AddRange(undos);
			return list;
		}
		
		// Which of names any undo, redo or stashed branch level records, so removing them couldn't break an undo
		internal HashSet<string> NamesInHistory(ICollection<string> names)
		{
			HashSet<string> found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			List<UndoSnapshot> levels = GetUndoList();
			levels.AddRange(GetRedoList());
			lock(branch)
			{
				for(int i = 0; i < branch.Count; i++) levels.Add(branch[i]);
			}
			// The level being recorded and a parked one keep their strings in the serializer until they finish
			if(snapshot != null && ss != null) Data.GeneratedTexturesBookkeeping.FindNames(ss.Strings, names, found);
			if(parkedsnapshot != null && parkedss != null) Data.GeneratedTexturesBookkeeping.FindNames(parkedss.Strings, names, found);
			foreach(UndoSnapshot level in levels)
			{
				if(found.Count == names.Count) break;
				byte[] data;
				try { data = level.CopyData(); }
				catch(Exception e) when(e is IOException || e is InvalidDataException || e is UnauthorizedAccessException)
				{
					// An unreadable level might hold any of them
					found.UnionWith(names);
					break;
				}
				Data.GeneratedTexturesBookkeeping.FindNames(data, names, found);
			}
			return found;
		}

		// This makes a list of the redo levels in order they will be undone
		public List<UndoSnapshot> GetRedoList()
		{
			List<UndoSnapshot> list = new List<UndoSnapshot>(redos.Count + 2);
			if(isundosnapshot && (snapshot != null))
				list.Add(snapshot);
			if((parkedsnapshot != null) && parkedisredo)
				list.Add(parkedsnapshot);
			list.AddRange(redos);
			return list;
		}
		
		// This clears all redos. Plugins call it before CreateUndo, so the levels are stashed, not disposed.
		public void ClearAllRedos()
		{
			// A run stashes the redos when it ends with changes, and must leave them alone when it ends without
			if(compound.Active) return;
			if(StashRedos()) RaiseBranchChanged();
			host.UpdateInterface();
		}

		// This clears all undos (mxd)
		internal void ClearAllUndos()
		{
			DropCompound();
			baseline.Invalidate();
			withdrawselection.Invalidate();
			ClearUndos();
			if(DropBranch("undo history cleared")) RaiseBranchChanged();
			host.UpdateInterface();
		}

		// Clears the redos without stashing them and drops the branch, which belongs to the previous map
		internal void ClearAllRedosAndBranch()
		{
			DropCompound();
			baseline.Invalidate();
			withdrawselection.Invalidate();
			ClearRedos();
			if(DropBranch("undo history cleared")) RaiseBranchChanged();
			host.UpdateInterface();
		}

		// Levels made so far name elements by index and levels made from here by ID, so the history starts empty
		internal void BeginSession(UndoSessionGuard guard)
		{
			if(guard == null) throw new ArgumentNullException("guard");
			if(session != null) throw new InvalidOperationException("The undo history is already in a session");
			ClearAllUndos();
			ClearAllRedosAndBranch();
			lastgroupplugin = null;
			session = guard;
		}

		// The IDs mean nothing once the session is over, so the history ends empty too
		internal void EndSession()
		{
			if(session == null) return;
			ClearAllUndos();
			ClearAllRedosAndBranch();
			lastgroupplugin = null;
			sessionwrites = 0;
			session = null;
		}

		// Between these the session itself writes the map: nothing is recorded, as nothing of it is the mapper's edit
		internal void BeginSessionWrite() { sessionwrites++; }

		internal void EndSessionWrite()
		{
			if(sessionwrites > 0) sessionwrites--;

			// The element last recorded may have been written, so its next change records again
			propsrecorded = null;
		}

		// The level edits record into now; null when nothing records
		internal UndoSnapshot RecordingLevel { get { return (ss != null) ? snapshot : null; } }

		// The session flushes here so that one delta never holds edits of two levels
		private void SessionBoundary()
		{
			if((session != null) && (sessionwrites == 0)) session.Session.EditBoundary();
		}

		// A level another mapper's edit blocked takes no more grouped edits; it stays open for ungrouped ones
		internal void SessionBlocked(UndoSnapshot level)
		{
			if((level == snapshot) && !isundosnapshot) lastgroupplugin = null;
		}

		// After a rollback: edits the run made once its level was refused were shared already and stay in the map
		internal bool CompoundLeftChanges { get { return compoundunheld; } }

		// An edit left as a delta while nothing recorded
		internal void SessionUnheld()
		{
			if(compound.Active) compoundunheld = true;
		}

		// For the undo list: whether a level may be played, and who stands in its way
		internal UndoLevelState StateOf(UndoSnapshot level)
		{
			return (session != null) ? session.StateOf(level) : new UndoLevelState();
		}

		// The next levels an undo or redo would play, in play order
		private List<UndoSnapshot> Planned(bool redo, int levels)
		{
			List<UndoSnapshot> list = redo ? GetRedoList() : GetUndoList();
			if(list.Count > levels) list.RemoveRange(levels, list.Count - levels);
			return list;
		}

		// The start of an action in a shared session: what is unsent leaves first, then every level is checked before
		// the first one plays. False refuses the action with nothing changed.
		private bool SessionBegin(List<UndoSnapshot> list, bool redo, string verb, out HistoryState saved)
		{
			saved = null;
			sessionrefused = false;

			// A cancelled edit the wire never saw sends nothing, before or after
			bool unsent = (withdrawing || compoundrollback) && !redo && (list.Count == 1) && (list[0] == snapshot)
				&& (list[0].Session != null) && !list[0].Session.Flushed;

			UndoRefusal refusal = null;
			if(!unsent)
			{
				// Edits made so far are their own level's delta. If that is refused here the level is void, and the action stops there.
				SessionBoundary();
				foreach(UndoSnapshot s in list)
				{
					if((s.Session == null) || !s.Session.Void) continue;
					refusal = session.RefuseVoid(list, s, redo, verb);
					break;
				}

				// A write nobody marked on an element the action can touch leaves as a delta no level holds
				if(refusal == null) session.Session.FlushSeeded(session.KeysOf(list));
			}
			if(refusal == null) refusal = session.Check(list, redo, verb);
			if(refusal != null)
			{
				sessionrefused = true;
				SessionStatus(refusal.Sentence);
				return false;
			}

			saved = SaveHistory();
			openaction = session.BeginAction(redo, verb, unsent);
			return true;
		}

		// The end of an action: what the playback changed leaves as one delta, or map and history go back to where
		// they were. False when it was taken back.
		private bool SessionFinish(HistoryState saved, Exception thrown, bool restore)
		{
			UndoPlayback play = openaction;
			openaction = null;
			try
			{
				FinishRecording();
				if(thrown == null) session.Session.Flush();
				else General.WriteLogLine("Playback failed in a shared session: " + thrown);

				UndoRefusal refusal = session.Failure(play, thrown);
				if(refusal == null)
				{
					// The pushes made while it played skipped the level limit
					lock(undos) { while(undos.Count > MAX_UNDO_LEVELS) LimitUndoRedoLevel(undos); }
					lock(redos) { while(redos.Count > MAX_UNDO_LEVELS) LimitUndoRedoLevel(redos); }
					session.EndAction(play, null, restore ? saved : null, historyepoch);
					return true;
				}

				List<ElementKey> keys = session.KeysOf(play.Origins);
				keys.AddRange(session.KeysOf(play.Twins));
				session.Session.RevertUnflushed(keys);
				RestoreHistory(saved, null);
				session.EndAction(play, refusal, null, 0);

				// The session's state never held a cancelled edit the wire did not see, so its level has nothing left to undo
				if(play.Unsent) session.Lost(play.Origins);
				sessionrefused = true;
				SessionStatus(refusal.Sentence);
				return false;
			}
			finally
			{
				// Whatever threw in here, the guard is not left inside an action
				session.ActionOver(play);
			}
		}

		internal void SessionStatus(string sentence)
		{
			General.WriteLogLine(sentence);
			host.DisplayStatus(StatusType.Warning, sentence);
		}

		private HistoryState SaveHistory()
		{
			HistoryState state = new HistoryState();
			lock(undos) state.Undos = undos.ToArray();
			lock(redos) state.Redos = redos.ToArray();
			lock(branch)
			{
				state.Branch = new UndoSnapshot[branch.Count];
				for(int i = 0; i < state.Branch.Length; i++) state.Branch[i] = branch[i];
				state.BranchDepth = branch.Depth;
				state.BranchForked = branch.ForkedBelow;
			}
			state.Flight = snapshot;
			state.FlightIsRedo = isundosnapshot;
			state.Commands = commandswritten;
			return state;
		}

		// Puts the stacks back and disposes every level made since. A level in flight comes back closed.
		private void RestoreHistory(HistoryState state, Predicate<UndoSnapshot> gone)
		{
			HashSet<UndoSnapshot> keep = new HashSet<UndoSnapshot>(state.Undos);
			keep.UnionWith(state.Redos);
			keep.UnionWith(state.Branch);
			if(state.Flight != null) keep.Add(state.Flight);

			// A level parked under a compound run is in the lists read below, and no action touches it
			if(parkedsnapshot != null) keep.Add(parkedsnapshot);

			FinishRecording();
			List<UndoSnapshot> made = GetUndoList();
			made.AddRange(GetRedoList());
			lock(branch)
			{
				for(int i = 0; i < branch.Count; i++) made.Add(branch[i]);
			}
			foreach(UndoSnapshot u in made)
				if(!keep.Contains(u)) u.Dispose();

			Predicate<UndoSnapshot> usable = u => !u.IsDisposed && ((gone == null) || !gone(u));
			lock(undos)
			{
				undos.Clear();
				undos.AddRange(Array.FindAll(state.Undos, usable));
				for(int i = 0; i < undos.Count; i++) undos[i].StoreOnDisk = (i > 0);
			}
			lock(redos)
			{
				redos.Clear();
				redos.AddRange(Array.FindAll(state.Redos, usable));
				for(int i = 0; i < redos.Count; i++) redos[i].StoreOnDisk = (i > 0);
			}
			lock(branch)
			{
				// A branch that lost a level is no branch
				UndoSnapshot[] held = Array.FindAll(state.Branch, usable);
				if(held.Length == state.Branch.Length) branch.Restore(held, state.BranchDepth, state.BranchForked);
				else
				{
					foreach(UndoSnapshot u in held) u.Dispose();
					branch.Invalidate();
				}
			}

			snapshot = ((state.Flight != null) && usable(state.Flight)) ? state.Flight : null;
			isundosnapshot = (snapshot != null) && state.FlightIsRedo;
			stream = null;
			commandswritten = state.Commands;
			lastgroupplugin = null;
			historyepoch++;
			dobackgroundwork = true;
			RaiseBranchChanged();
		}

		// For a rejected branch restore: the history from before it, when nothing was made or played since
		internal bool RestoreSaved(object saved, long epoch, Predicate<UndoSnapshot> gone)
		{
			if(epoch != historyepoch) return false;
			RestoreHistory((HistoryState)saved, gone);
			host.UpdateInterface();
			return true;
		}

		private static long StampOf(UndoSnapshot level) { return (level.Session != null) ? level.Session.Stamp : 0; }

		// The discarded branch counts levels from a point that a level leaving or returning moves, so it goes
		private void DropBranchIrregular(string reason)
		{
			List<UndoSnapshot> held = new List<UndoSnapshot>();
			lock(branch)
			{
				for(int i = 0; i < branch.Count; i++) held.Add(branch[i]);
			}
			if(held.Count == 0) return;
			if(session != null) session.StashDropped(held);
			DropBranch(reason);
			host.DisplayStatus(StatusType.Warning, "The discarded changes can no longer be restored.");
			RaiseBranchChanged();
		}

		// A level leaves wherever it sits, unplayed; the caller disposes it
		internal UndoLevelPlace RemoveLevel(UndoSnapshot level)
		{
			UndoLevelPlace place = UndoLevelPlace.None;
			if(level == snapshot)
			{
				place = isundosnapshot ? UndoLevelPlace.Redo : UndoLevelPlace.Undo;
				FinishRecording();
				snapshot = null;
				stream = null;
				isundosnapshot = false;
				lastgroupplugin = null;

				// A run whose level left records nothing more, so it stops
				if(compound.Active && !compoundrollback) compound.Abort("an edit was refused in the shared session");
			}
			else if(level == parkedsnapshot)
			{
				place = parkedisredo ? UndoLevelPlace.Redo : UndoLevelPlace.Undo;
				TakeParked();
			}
			else
			{
				lock(undos)
				{
					int index = undos.IndexOf(level);
					if(index >= 0)
					{
						undos.RemoveAt(index);
						if((index == 0) && (undos.Count > 0)) undos[0].StoreOnDisk = false;
						place = UndoLevelPlace.Undo;
					}
				}
				if(place == UndoLevelPlace.None)
				{
					lock(redos)
					{
						int index = redos.IndexOf(level);
						if(index >= 0)
						{
							redos.RemoveAt(index);
							if((index == 0) && (redos.Count > 0)) redos[0].StoreOnDisk = false;
							place = UndoLevelPlace.Redo;
						}
					}
				}
				if(place == UndoLevelPlace.None)
				{
					lock(branch)
					{
						for(int i = 0; i < branch.Count; i++)
							if(branch[i] == level) place = UndoLevelPlace.Branch;
					}
				}
			}
			if(place == UndoLevelPlace.None) return place;

			historyepoch++;
			baseline.Invalidate();
			withdrawselection.Invalidate();
			DropBranchIrregular("a level left the history");
			dobackgroundwork = true;
			host.UpdateInterface();
			return place;
		}

		// The level in flight goes onto its stack, finished
		private void LandFlight()
		{
			FinishRecording();
			List<UndoSnapshot> list = isundosnapshot ? redos : undos;
			lock(list)
			{
				if(list.Count > 0) list[0].StoreOnDisk = true;
				list.Insert(0, snapshot);
				LimitUndoRedoLevel(list);
			}
			snapshot = null;
			stream = null;
			isundosnapshot = false;
			lastgroupplugin = null;
		}

		// A level an undo or redo consumed comes back because the authority refused the result. It takes its place by
		// stamp, and levels that can no longer follow it leave: they are added to left for the caller to dispose.
		// False when the level itself can no longer be redone and must leave.
		internal bool ReturnLevel(UndoSnapshot level, bool redo, List<UndoSnapshot> left)
		{
			long stamp = StampOf(level);
			historyepoch++;
			baseline.Invalidate();
			withdrawselection.Invalidate();
			DropBranchIrregular("a level came back");

			if(!redo)
			{
				// An older level still in flight or parked goes onto the stack first
				if((snapshot != null) && !isundosnapshot && (StampOf(snapshot) < stamp)) LandFlight();
				if((parkedsnapshot != null) && !parkedisredo && (StampOf(parkedsnapshot) < stamp)) CommitParked();
				lock(undos)
				{
					int at = 0;
					while((at < undos.Count) && (StampOf(undos[at]) > stamp)) at++;
					undos.Insert(at, level);
					for(int i = 0; i < undos.Count; i++) undos[i].StoreOnDisk = (i > 0);
					LimitUndoRedoLevel(undos);
				}

				// What was undone before this level cannot be redone on top of it
				if((snapshot != null) && isundosnapshot && (StampOf(snapshot) < stamp))
				{
					left.Add(snapshot);
					FinishRecording();
					snapshot = null;
					stream = null;
					isundosnapshot = false;
				}
				if((parkedsnapshot != null) && parkedisredo && (StampOf(parkedsnapshot) < stamp)) left.Add(TakeParked());
				lock(redos)
				{
					for(int i = redos.Count - 1; i >= 0; i--)
					{
						if(StampOf(redos[i]) >= stamp) continue;
						left.Add(redos[i]);
						redos.RemoveAt(i);
					}
					if(redos.Count > 0) redos[0].StoreOnDisk = false;
				}
			}
			else
			{
				// A newer edit stands on the undo side: the level cannot be redone above it
				long newest = 0;
				foreach(UndoSnapshot u in GetUndoList()) newest = Math.Max(newest, StampOf(u));
				if(newest > stamp) return false;

				if((snapshot != null) && isundosnapshot && (StampOf(snapshot) > stamp)) LandFlight();
				if((parkedsnapshot != null) && parkedisredo && (StampOf(parkedsnapshot) > stamp)) CommitParked();
				lock(redos)
				{
					int at = 0;
					while((at < redos.Count) && (StampOf(redos[at]) < stamp)) at++;
					redos.Insert(at, level);
					for(int i = 0; i < redos.Count; i++) redos[i].StoreOnDisk = (i > 0);
					LimitUndoRedoLevel(redos);
				}
			}

			dobackgroundwork = true;
			host.UpdateInterface();
			return true;
		}

		// A level that cannot be played leaves its stack unplayed. Its changes stay in the map, and block the levels
		// that would be played after it where those touch the same elements.
		internal bool SkipLevel(UndoSnapshot level)
		{
			if((session == null) || compound.Active || (level == null) || (level.Session == null) || !level.Session.CanSkip) return false;
			SessionBoundary();

			bool redo = false;
			List<UndoSnapshot> later = GetUndoList();
			int at = later.IndexOf(level);
			if(at < 0)
			{
				redo = true;
				later = GetRedoList();
				at = later.IndexOf(level);
				if(at < 0) return false;
			}
			later.RemoveRange(0, at + 1);

			baseline.Invalidate();
			withdrawselection.Invalidate();
			General.WriteLogLine("Skipping " + (redo ? "redo" : "undo") + " level \"" + level.Description + "\"; its changes stay.");
			if(level == snapshot)
			{
				FinishRecording();
				snapshot = null;
				stream = null;
				isundosnapshot = false;
				lastgroupplugin = null;
			}
			else
			{
				List<UndoSnapshot> stack = redo ? redos : undos;
				lock(stack)
				{
					int index = stack.IndexOf(level);
					stack.RemoveAt(index);
					if((index == 0) && (stack.Count > 0)) stack[0].StoreOnDisk = false;
				}
			}

			session.Skipped(level.Session, later, redo);
			level.Dispose();

			// The stash counts levels from a branch point this one sat above or below
			historyepoch++;
			DropBranchIrregular("a level was skipped");
			dobackgroundwork = true;
			host.UpdateInterface();
			return true;
		}

		// After a save, or a change no undo level holds, a withdraw no longer leaves the map unchanged
		internal void InvalidateChangedBaseline()
		{
			baseline.Invalidate();
		}

		/// <summary>
		/// This makes an undo and returns the unique ticket id. Also automatically indicates that the map is changed.
		/// </summary>
		/// <param name="description">Any description you want the undo to be named. Should be something related to the changes you are about to make.</param>
		/// <returns>Ticket ID that identifies the created undo level.</returns>
		public int CreateUndo(string description)
		{
			return CreateUndo(description, null, 0, 0);
		}
		
		/// <summary>
		/// This makes an undo and returns the unique ticket id. Also automatically indicates that the map is changed.
		/// </summary>
		/// <param name="description">Any description you want the undo to be named. Should be something related to the changes you are about to make.</param>
		/// <param name="groupsource">The object creating the undo. All objects from within the same plugin are equal, so it is safe to just use 'this' everywhere. This is only used for undo grouping and you can use 'null' if you don't want undo grouping.</param>
		/// <param name="groupid">The undo group id you want this undo level to group with (undos only group together if the previous undo has the same source, id and tag). Group 0 indicates no grouping.</param>
		/// <param name="grouptag">The undo group tag you want this undo level to group with (undos only group together if the previous undo has the same source, id and tag). Use at your own discretion.</param>
		/// <returns>Ticket ID that identifies the created undo level. Returns -1 when no undo level was created.</returns>
		public int CreateUndo(string description, object groupsource, int groupid, int grouptag)
		{
			// Inside a run everything records into the run's level
			if(compound.Active)
			{
				General.WriteLogLine("Recording \"" + description + "\" into the compound undo level, Ticket ID " + compound.Ticket + ".");
				compound.MarkCreate(commandswritten);
				General.Map.IsChanged = true;
				if(InteractionLog.Enabled) InteractionLog.UndoCreated(description, true);
				return -1;
			}

			if(UndoRequested != null) UndoRequested(description);

			Plugin p = null;
			string groupsourcename = "Null";
			
			// Figure out the source plugin
			if(groupsource != null)
			{
				p = host.FindGroupPlugin(groupsource);
				if(p != null) groupsourcename = p.Name;
			}

			// Not the same as previous group, or no grouping desired...
			if((p == null) || (lastgroupplugin == null) || (p != lastgroupplugin) ||
			   (groupid == 0) || (lastgroupid == 0) || (groupid != lastgroupid) ||
			   (grouptag != lastgrouptag))
			{
				// What was edited so far leaves as the old level's delta
				SessionBoundary();

				FinishRecording();
				
				// Next ticket id
				if(++ticketid == int.MaxValue) ticketid = 1;
				
				General.WriteLogLine("Creating undo snapshot \"" + description + "\", Source " + groupsourcename + ", Group " + groupid + ", Tag " + grouptag + ", Ticket ID " + ticketid + "...");
				
				if((snapshot != null) && !isundosnapshot)
				{
					lock(undos)
					{
						// The current top of the stack can now be written to disk
						// because it is no longer the next immediate undo level
						if(undos.Count > 0) undos[0].StoreOnDisk = true;
						
						// Put it on the stack
						undos.Insert(0, snapshot);
						LimitUndoRedoLevel(undos);
					}
				}

				// Keep the redo levels this edit discards as a restorable branch. This also takes
				// the in-flight redo snapshot, which StartRecording used to replace without a trace.
				bool branchchanged = StashRedos();

				StartRecording(description);
				isundosnapshot = false;
				lock(branch) branch.LevelCreated();
				if(ValidateBranch()) branchchanged = true;

				// Keep grouping info
				lastgroupplugin = p;
				lastgroupid = groupid;
				lastgrouptag = grouptag;
				
				// Map changes!
				baseline.Record(ticketid, General.Map.MapDataChanged);
				withdrawselection.Record(ticketid, General.Map.Map, (session != null) ? session.Registry : null);
				General.Map.IsChanged = true;

				// Update
				dobackgroundwork = true;
				if(branchchanged) RaiseBranchChanged();
				host.UndoCreated();
				host.UpdateInterface();

				if(InteractionLog.Enabled) InteractionLog.UndoCreated(description, false);

				// Done
				return ticketid;
			}
			else
			{
				if(InteractionLog.Enabled) InteractionLog.UndoCreated(description, true);
				return -1;
			}
		}

		// This removes a previously made undo
		public void WithdrawUndo()
		{
			if(compound.Active)
			{
				// Nothing recorded since the step's CreateUndo: a failed precondition, so the run goes on.
				// Otherwise a cancel: the runner rolls the whole run back once the step returns.
				if(compound.OnWithdraw(commandswritten, "the step was cancelled") == UndoCompoundWithdraw.NoOp)
					General.WriteLogLine("Withdrawn undo inside a compound run recorded nothing; ignored.");
				else
					General.WriteLogLine("Withdrawn undo inside a compound run; the run will be rolled back.");
				return;
			}

			// Previously, withdrawing an undo level was possible, because each undo level contained
			// an entire snapshot of the map. With the new progressive undo system, you cannot ignore
			// any changes, so we have to actually perform the undo and trash the redo it creates.

			// Decided before PerformUndo, which invalidates the baseline
			UndoSnapshot top = NextUndo;
			int levelsbefore = UndoLevelCount;
			bool clearchanged = (top != null) && baseline.ShouldClear(top.TicketID);
			UndoWithdrawSelection.Selection keep = top != null ? withdrawselection.Take(top.TicketID) : null;

			if(InteractionLog.Enabled) InteractionLog.BeginWithdraw();
			sessionrefused = false;
			// A volatile mode cancelled inside the undo can run a withdraw of its own
			bool waswithdrawing = withdrawing;
			withdrawing = true;
			try { PerformUndo(1, false, keep); }
			finally { withdrawing = waswithdrawing; InteractionLog.EndWithdraw(); }

			// A shared session refused the undo: nothing was played, so there is no redo to discard
			if((session != null) && sessionrefused)
			{
				host.UpdateInterface();
				return;
			}

			// The withdrawn level's redo is not user work, so it is disposed rather than stashed
			ClearRedos();

			// The map is back to the unchanged state the withdrawn level was created on
			if(clearchanged && (UndoLevelCount == levelsbefore - 1)) General.Map.ForceMapIsChangedFalse();

			// Back at the branch point with no redos (a cancelled edit dialog), the branch is exactly
			// the next redo levels again. Below it, the common levels just disposed invalidate it.
			if(branch.HasBranch && (branch.Depth == 0))
			{
				lock(redos)
				{
					lock(branch) redos.AddRange(branch.Invalidate());
					for(int i = 0; i < redos.Count; i++) redos[i].StoreOnDisk = (i > 0);
				}
				dobackgroundwork = true;
				General.WriteLogLine("Withdrawn undo returned to the branch point: " + redos.Count + " discarded levels are redo levels again.");
				RaiseBranchChanged();
			}
			else if(ValidateBranch())
			{
				RaiseBranchChanged();
			}
			host.UpdateInterface();

			host.UndoWithdrawn();
		}
		
		// Opens one undo level that every CreateUndo records into until the run ends. The redos are
		// stashed only when the run ends with changes, and grouping can't merge it with anything.
		internal int BeginCompound(string description)
		{
			if(compound.Active) throw new InvalidOperationException("An undo compound is already active");
			SessionBoundary();

			if(snapshot != null)
			{
				parkedsnapshot = snapshot;
				parkedisredo = isundosnapshot;
				parkedstream = stream;
				parkedss = ss;
				parkedcommands = commandswritten;
				parkedprops = propsrecorded;
				snapshot = null;
				stream = null;
				ss = null;
			}

			compoundpreviouschanged = General.Map.IsChanged;
			compoundunheld = false;
			baseline.Invalidate();
			withdrawselection.Invalidate();
			lastgroupplugin = null;
			if(++ticketid == int.MaxValue) ticketid = 1;
			General.WriteLogLine("Creating compound undo snapshot \"" + description + "\", Ticket ID " + ticketid + "...");
			StartRecording(description);
			isundosnapshot = false;
			compound.Begin(ticketid);
			if(InteractionLog.Enabled) InteractionLog.UndoCreated(description, false);
			return ticketid;
		}

		// Keeps the run's level, or discards it without playback when it recorded nothing
		internal void EndCompound()
		{
			if(!compound.Active) return;
			lastgroupplugin = null;
			SessionBoundary();

			// A shared session refused the run's edits here: its level is gone and the map is back
			if((session != null) && (snapshot == null))
			{
				ResumeParked();
				compound.End();
				host.UpdateInterface();
				return;
			}

			if(commandswritten == 0)
			{
				DiscardCompoundLevel();
				ResumeParked();
				General.Map.IsChanged = compoundpreviouschanged;
				compound.End();
				General.WriteLogLine("Compound undo level recorded nothing; discarded.");
				host.UpdateInterface();
				return;
			}

			CommitParked();
			bool branchchanged = StashRedos();
			lock(branch) branch.LevelCreated();
			if(ValidateBranch()) branchchanged = true;
			General.Map.IsChanged = true;
			compound.End();

			dobackgroundwork = true;
			if(branchchanged) RaiseBranchChanged();
			host.UndoCreated();
			host.UpdateInterface();
		}

		// Plays the run's level back and forgets it, leaving the history as it was before the run.
		// Returns false when the playback was refused; the level then stays as an ordinary one.
		internal bool RollbackCompound()
		{
			if(!compound.Active) return true;
			ignorepropchanges = false;
			// A shared session refused the run's edits and its level left: what the run changed since goes back unsent
			if((session != null) && (snapshot == null))
			{
				session.Session.RevertUnflushed(new ElementKey[0]);
				if(compoundunheld) SessionStatus("Changes made after the refused edit were shared already and stay in the map.");
				EndCompound();
				return true;
			}
			if(commandswritten == 0) { EndCompound(); return true; }

			compoundrollback = true;
			try { PerformUndo(1, false); }
			finally { compoundrollback = false; }

			// PerformUndo leaves the run's redo in flight when it ran
			if(!isundosnapshot || (snapshot == null))
			{
				General.WriteLogLine("Rolling back the compound undo level was refused; it stays as an undo level.");
				EndCompound();
				return false;
			}

			DiscardCompoundLevel();
			isundosnapshot = false;
			ResumeParked();
			General.Map.IsChanged = compoundpreviouschanged;
			compound.End();
			General.WriteLogLine("Compound undo level rolled back.");

			// PerformUndo's OnUndoEnd listed the run's redo; refresh lists now that it is gone
			host.UndoWithdrawn();
			host.UpdateInterface();
			return true;
		}

		// After an exception escaped a rollback: keep whatever is in flight as an ordinary level
		internal void AbandonCompound()
		{
			if(!compound.Active) return;
			if(!isundosnapshot) { EndCompound(); return; }
			CommitParked();
			compound.End();
			host.UpdateInterface();
		}

		// A history clear under a run ends it with nothing to keep or roll back
		private void DropCompound()
		{
			if(!compound.Active) return;
			baseline.Invalidate();
			withdrawselection.Invalidate();
			General.WriteLogLine("Undo history cleared during a compound run; the run stops.");
			compound.Drop();
			CommitParked();
			compound.End();
		}

		private void DiscardCompoundLevel()
		{
			FinishRecording();
			if(snapshot != null) snapshot.Dispose();
			snapshot = null;
			stream = null;
		}

		// The parked level becomes the in-flight one again, its stream still open
		private void ResumeParked()
		{
			if(parkedsnapshot == null) return;
			snapshot = parkedsnapshot;
			isundosnapshot = parkedisredo;
			stream = parkedstream;
			ss = parkedss;
			commandswritten = parkedcommands;
			propsrecorded = parkedprops;
			ClearParked();
		}

		// The parked level is finished and goes on top of its stack, under the run's level
		private void CommitParked()
		{
			if(parkedsnapshot == null) return;
			if((parkedstream != null) && (parkedss != null))
			{
				parkedss.wInt(parkedcommands);
				parkedss.End();
				if(parkedsnapshot.Session != null) parkedsnapshot.Session.Freeze();
			}

			List<UndoSnapshot> list = parkedisredo ? redos : undos;
			lock(list)
			{
				if(list.Count > 0) list[0].StoreOnDisk = true;
				list.Insert(0, parkedsnapshot);
				LimitUndoRedoLevel(list);
			}
			ClearParked();
			dobackgroundwork = true;
		}

		// The parked level leaves the run, finished; the caller owns it
		private UndoSnapshot TakeParked()
		{
			UndoSnapshot level = parkedsnapshot;
			if((parkedstream != null) && (parkedss != null))
			{
				parkedss.wInt(parkedcommands);
				parkedss.End();
				if(level.Session != null) level.Session.Freeze();
			}
			ClearParked();
			return level;
		}

		private void ClearParked()
		{
			parkedsnapshot = null;
			parkedstream = null;
			parkedss = null;
			parkedcommands = 0;
			parkedprops = null;
		}

		// A playback threw: the map's own switches go back before the session takes the action back
		private void SessionPlaybackFailed()
		{
			General.Map.Map.AutoRemove = true;
			isrecordingcommand = false;
		}

		// This performs an undo
		[BeginAction("undo")]
		public void PerformUndo()
		{
			PerformUndo(1);
		}
		
		// This performs one or more undo levels
		public void PerformUndo(int levels) { PerformUndo(levels, true); }
		private void PerformUndo(int levels, bool showmessage)
		{
			PerformUndo(levels, showmessage, null);
		}

		private void PerformUndo(int levels, bool showmessage, UndoWithdrawSelection.Selection keep)
		{
			baseline.Invalidate();
			withdrawselection.Invalidate();
			if(compound.Active && !compoundrollback)
			{
				compound.Abort("an undo was requested");
				return;
			}

			changeversion++;
			UndoSnapshot u = null;
			object oldcursor = host.BeginWait();
			int levelsundone = 0;
			int undoneticket = 0;
			double ilogstart = InteractionLog.Enabled ? InteractionLog.Now : 0;
			
			// Anything to undo?
			if((undos.Count > 0) || ((snapshot != null) && !isundosnapshot))
			{
				// Plugins or the mode may refuse; a volatile mode is cancelled
				if(host.BeginUndo())
				{
					geometrychanged = false;
					populationchanged = false;

					// In a shared session nothing plays unless every level can. Inside a branch restore the restore checked.
					HistoryState saved = null;
					bool ownaction = (session != null) && (openaction == null);
					if(ownaction && !SessionBegin(Planned(false, levels), false, null, out saved))
					{
						host.UndoEnded();
						host.RefreshAfterUndo();
						host.UpdateInterface();
						if(InteractionLog.Enabled) InteractionLog.UndoPerformed(false, levels, 0, !showmessage, ilogstart);
						host.EndWait(oldcursor);
						return;
					}

					General.Map.Map.ClearAllMarks(false);
					General.Map.Map.BeginAddRemove();
					Exception thrown = null;
					try
					{
						
					// Go for all levels to undo
					for(int lvl = 0; lvl < levels; lvl++)
					{
						FinishRecording();
							
						if(isundosnapshot)
						{
							if(snapshot != null)
							{
								// This snapshot was made by a previous call to this
								// function and should go on the redo list
								lock(redos)
								{
									// The current top of the stack can now be written to disk
									// because it is no longer the next immediate redo level
									if(redos.Count > 0) redos[0].StoreOnDisk = true;
										
									// Put it on the stack
									redos.Insert(0, snapshot);
									LimitUndoRedoLevel(redos);
								}
							}
						}
						else
						{
							// The snapshot can be undone immediately and it will
							// be recorded for the redo list
							if(snapshot != null)
								u = snapshot;
						}
							
						// No immediate snapshot to undo? Then get the next one from the stack
						if(u == null)
						{
							lock(undos)
							{
								if(undos.Count > 0)
								{
									// Get undo snapshot
									u = undos[0];
									undos.RemoveAt(0);
										
									// Make the current top of the stack load into memory
									// because it just became the next immediate undo level
									if(undos.Count > 0) undos[0].StoreOnDisk = false;
								}
								else
								{
									// Nothing more to undo
									u = null;
									break;
								}
							}
						}
							
						General.WriteLogLine("Performing undo \"" + u.Description + "\", Ticket ID " + u.TicketID + "...");
							
						if((levels == 1) && showmessage)
							host.DisplayStatus(StatusType.Action, u.Description + " undone.");
							
						// Make a snapshot for redo
						StartRecording(u.Description, u);
						isundosnapshot = true;
						if(openaction != null) session.Played(openaction, u, snapshot, UndoLevelPlace.Undo);
							
						// Reset grouping
						lastgroupplugin = null;

						// Play back the stream in reverse. A session plays a copy: the level stays readable until the result is answered.
						if(PlaybackProbe != null) PlaybackProbe(u);
						MemoryStream data = (session == null) ? u.GetStream() : new MemoryStream(u.GetStream().ToArray());
						PlaybackStream(data);
						data.Dispose();
							
						// Done with this snapshot
						undoneticket = u.TicketID;
						u = null;
						levelsundone++;
						if(!compoundrollback) lock(branch) branch.LevelUndone();
					}

					}
					catch(Exception e) when(session != null)
					{
						thrown = e;
						SessionPlaybackFailed();

						// Inside a branch restore, the restore takes the whole action back
						if(!ownaction)
						{
							General.Map.Map.EndAddRemove();
							host.EndWait(oldcursor);
							throw;
						}
					}
						
					General.Map.Map.EndAddRemove();

					// The result leaves as one delta, or the map and the history go back
					bool played = !ownaction || SessionFinish(saved, thrown, false);
					if(!played) { levelsundone = 0; keep = null; }
						
					if(played && (levels > 1) && showmessage)
						host.DisplayStatus(StatusType.Action, "Undone " + levelsundone + " changes.");
						
					// Remove selection
					General.Map.Map.ClearAllSelected();
					// Cancelling a volatile mode can withdraw a level itself, changing which ticket we played.
					bool restored = false;
					if(keep != null)
					{
						if(levelsundone != 1 || undoneticket != keep.Ticket)
							General.WriteLogLine("Withdrawn undo selection skipped: playback did not match the recorded level.");
						else if(!host.IsClassicMode)
							General.WriteLogLine("Withdrawn undo selection skipped outside classic mode.");
						else
						{
							MapSet map = General.Map.Map;
							int skipped = keep.Apply(map);
							restored = true;
							General.WriteLogLine("Withdrawn undo kept the selection: v" + map.SelectedVertices.Count
								+ ",l" + map.SelectedLinedefs.Count + ",s" + map.SelectedSectors.Count + ",t" + map.SelectedThings.Count
								+ (skipped == 0 ? "" : ", skipped " + skipped));
						}
					}
						
					// Update map
					host.UpdateMapAfterPlayback();
						
					// Map changed!
					General.Map.IsChanged = true;
						
					// Done
					RestoringSelection = restored;
					try
					{
						host.UndoEnded();
					}
					finally { RestoringSelection = false; }

					// Update interface
					host.RefreshAfterUndo();
					dobackgroundwork = true;
					if(ValidateBranch()) RaiseBranchChanged();
					host.UpdateInterface();
				}
			}
			
			if(InteractionLog.Enabled) InteractionLog.UndoPerformed(false, levels, levelsundone, !showmessage, ilogstart);
			host.EndWait(oldcursor);
		}
		
		// This performs a redo
		[BeginAction("redo")]
		public void PerformRedo()
		{
			PerformRedo(1);
		}
		
		public void PerformRedo(int levels) { PerformRedo(levels, true); }
		private void PerformRedo(int levels, bool showmessage)
		{
			baseline.Invalidate();
			withdrawselection.Invalidate();
			if(compound.Active)
			{
				compound.Abort("a redo was requested");
				return;
			}

			changeversion++;
			UndoSnapshot r = null;
			object oldcursor = host.BeginWait();
			int levelsundone = 0;
			double ilogstart = InteractionLog.Enabled ? InteractionLog.Now : 0;
			
			// Anything to redo?
			if((redos.Count > 0) || ((snapshot != null) && isundosnapshot))
			{
				// Plugins or the mode may refuse, and so does a volatile mode that was cancelled
				if(host.BeginRedo())
				{
					geometrychanged = false;
					populationchanged = false;

					// In a shared session nothing plays unless every level can. Inside a branch restore the restore checked.
					HistoryState saved = null;
					bool ownaction = (session != null) && (openaction == null);
					if(ownaction && !SessionBegin(Planned(true, levels), true, null, out saved))
					{
						host.RedoEnded();
						host.RefreshAfterRedo();
						host.UpdateInterface();
						if(InteractionLog.Enabled) InteractionLog.UndoPerformed(true, levels, 0, !showmessage, ilogstart);
						host.EndWait(oldcursor);
						return;
					}

					General.Map.Map.ClearAllMarks(false);
					General.Map.Map.BeginAddRemove();
					Exception thrown = null;
					try
					{
					
					// Go for all levels to redo
					for(int lvl = 0; lvl < levels; lvl++)
					{
						FinishRecording();
						
						if(isundosnapshot)
						{
							// This snapshot was started by PerformUndo, which means
							// it can directly be used to redo to previous undo
							if(snapshot != null)
								r = snapshot;
						}
						else
						{
							if(snapshot != null)
							{
								// This snapshot was made by a previous call to this
								// function and should go on the undo list
								lock(undos)
								{
									// The current top of the stack can now be written to disk
									// because it is no longer the next immediate undo level
									if(undos.Count > 0) undos[0].StoreOnDisk = true;

									// Put it on the stack
									undos.Insert(0, snapshot);
									LimitUndoRedoLevel(undos);
								}
							}
						}
						
						// No immediate snapshot to redo? Then get the next one from the stack
						if(r == null)
						{
							lock(redos)
							{
								if(redos.Count > 0)
								{
									// Get redo snapshot
									r = redos[0];
									redos.RemoveAt(0);
									
									// Make the current top of the stack load into memory
									// because it just became the next immediate undo level
									if(redos.Count > 0) redos[0].StoreOnDisk = false;
								}
								else
								{
									// Nothing more to redo
									r = null;
									break;
								}
							}
						}

						General.WriteLogLine("Performing redo \"" + r.Description + "\", Ticket ID " + r.TicketID + "...");

						if((levels == 1) && showmessage)
							host.DisplayStatus(StatusType.Action, r.Description + " redone.");

						StartRecording(r.Description, r);
						isundosnapshot = false;
						if(openaction != null) session.Played(openaction, r, snapshot, restoringbranch ? UndoLevelPlace.Branch : UndoLevelPlace.Redo);
						
						// Reset grouping
						lastgroupplugin = null;

						// Play back the stream in reverse. A session plays a copy: the level stays readable until the result is answered.
						if(PlaybackProbe != null) PlaybackProbe(r);
						MemoryStream data = (session == null) ? r.GetStream() : new MemoryStream(r.GetStream().ToArray());
						PlaybackStream(data);
						data.Dispose();
						
						// Done with this snapshot
						r = null;
						levelsundone++;
						lock(branch) branch.LevelRedone();
					}

					}
					catch(Exception e) when(session != null)
					{
						thrown = e;
						SessionPlaybackFailed();

						// Inside a branch restore, the restore takes the whole action back
						if(!ownaction)
						{
							General.Map.Map.EndAddRemove();
							host.EndWait(oldcursor);
							throw;
						}
					}

					General.Map.Map.EndAddRemove();

					// The result leaves as one delta, or the map and the history go back
					bool played = !ownaction || SessionFinish(saved, thrown, false);
					if(!played) levelsundone = 0;

					if(played && (levels > 1) && showmessage)
						host.DisplayStatus(StatusType.Action, "Redone " + levelsundone + " changes.");
					
					// Remove selection
					General.Map.Map.ClearAllSelected();

					// Update map
					host.UpdateMapAfterPlayback();
					
					// Map changed!
					General.Map.IsChanged = true;
					
					// Done
					host.RedoEnded();

					// Update interface
					host.RefreshAfterRedo();
					dobackgroundwork = true;
					if(ValidateBranch()) RaiseBranchChanged();
					host.UpdateInterface();
				}
			}

			if(InteractionLog.Enabled) InteractionLog.UndoPerformed(true, levels, levelsundone, !showmessage, ilogstart);
			host.EndWait(oldcursor);
		}

		/// <summary>
		/// Brings back the redo levels the last edit after undoing discarded, keeping the newer levels
		/// as the branch instead, so running it again switches back.
		/// </summary>
		[BeginAction("undobranchrestore")]
		public void RestoreDiscardedBranch()
		{
			if(ValidateBranch()) RaiseBranchChanged();
			if(!branch.HasBranch)
			{
				host.DisplayStatus(StatusType.Warning, "There are no discarded changes to restore.");
				return;
			}

			// Undo would cancel it anyway, and redo refuses to run at all while one is active
			host.CancelVolatileMode();

			int depth = branch.Depth;

			// Inside a run the undo or redo below would stop it anyway; in a session that must come before the action opens
			if((session != null) && compound.Active)
			{
				compound.Abort("a branch restore was requested");
				return;
			}

			// In a shared session the walk to the branch point and the branch's own levels are one action: every level is
			// checked before the first plays, and the result leaves as one delta or is taken back whole
			HistoryState saved = null;
			bool ownaction = (session != null) && (openaction == null);
			if(ownaction)
			{
				List<UndoSnapshot> plan = (depth > 0) ? Planned(false, depth) : Planned(true, -depth);
				lock(branch)
				{
					for(int i = 0; i < branch.Count; i++) plan.Add(branch[i]);
				}
				if(!SessionBegin(plan, true, "Restore", out saved))
				{
					host.UpdateInterface();
					return;
				}
			}

			List<UndoSnapshot> newer = null;
			List<UndoSnapshot> older = null;
			Exception thrown = null;
			bool reached = false, undothrew = false;
			try
			{
				reached = RestoreBranchLevels(depth, out newer, out older);
			}
			catch(Exception e) when(ownaction)
			{
				thrown = e;

				// The nested call that threw began its undo or redo with the host and never ended it
				undothrew = (depth > 0) && !restoringbranch;
			}
			finally
			{
				restoringbranch = false;
			}

			if(ownaction && !SessionFinish(saved, thrown, true))
			{
				// The map went back after the last refresh
				General.Map.Map.ClearAllSelected();
				host.UpdateMapAfterPlayback();
				if(undothrew)
				{
					host.UndoEnded();
					host.RefreshAfterUndo();
				}
				else
				{
					host.RedoEnded();
					host.RefreshAfterRedo();
				}
				RaiseBranchChanged();
				host.UpdateInterface();
				return;
			}
			if(!reached) return;

			int redone = older.Count - RedoLevelCount;
			RaiseBranchChanged();

			if(redone < older.Count)
			{
				host.DisplayStatus(StatusType.Warning, "Restored " + older.Count + " changes as redo levels only.");
			}
			else if(newer.Count > 0)
			{
				// Short: the status label clips early in a narrow (~1000 px) window
				string back = host.BranchRestoreShortcut ?? "Restore again";
				host.DisplayStatus(StatusType.Action, "Restored " + older.Count + " changes. " + back + " to switch back.");
			}
			else
			{
				host.DisplayStatus(StatusType.Action, "Restored " + older.Count + " changes.");
			}

			host.UpdateInterface();
		}

		// Walks to the branch point, swaps the branch with the redo levels and redoes the branch. False when the
		// branch point could not be reached.
		private bool RestoreBranchLevels(int depth, out List<UndoSnapshot> newer, out List<UndoSnapshot> older)
		{
			newer = null;
			older = null;

			// Return to the branch point
			if(depth > 0) PerformUndo(depth, false);
			else if(depth < 0) PerformRedo(-depth, false);

			if(!branch.HasBranch || (branch.Depth != 0))
			{
				General.WriteLogLine("Restoring the discarded undo branch stopped: depth " + depth + " became " + branch.Depth + ".");
				host.DisplayStatus(StatusType.Warning, "Could not reach the branch point. Nothing restored.");
				return false;
			}

			lock(redos)
			{
				// The in-flight redo snapshot becomes a plain redo level, so the swap moves every level above here
				if(isundosnapshot && (snapshot != null))
				{
					FinishRecording();
					redos.Insert(0, snapshot);
					LimitUndoRedoLevel(redos);
					snapshot = null;
					stream = null;
				}

				lock(branch)
				{
					newer = new List<UndoSnapshot>(redos);
					older = branch.Swap(newer);
					redos.Clear();
					redos.AddRange(older);
				}

				foreach(UndoSnapshot u in newer) u.StoreOnDisk = true;
				for(int i = 0; i < redos.Count; i++) redos[i].StoreOnDisk = (i > 0);
			}

			dobackgroundwork = true;
			General.WriteLogLine("Restoring the discarded undo branch: " + older.Count + " levels back in, " + newer.Count + " newer levels stashed (depth was " + depth + ").");

			// Land where the user was before the levels were discarded
			restoringbranch = true;
			PerformRedo(older.Count, false);
			return true;
		}

		#endregion
		
		#region ================== Record and Playback

		// How a record names an element: by index, or by ID in a shared session, where indices move under the level
		private void WriteRef(MapElement e)
		{
			if(session == null) ss.wInt(e.Index);
			else ss.wLong(session.IdFor(e, snapshot));
		}

		// The same for a reference that may be empty
		private void WriteRefOrNone(MapElement e)
		{
			if(session == null) ss.wInt((e != null) ? e.Index : -1);
			else ss.wLong((e != null) ? session.IdFor(e, snapshot) : ElementId.None);
		}

		private Vertex ReadVertex(DeserializerStream ds)
		{
			if(session != null) { long id; ds.rLong(out id); return session.Need<Vertex>(id); }
			int index; ds.rInt(out index);
			return General.Map.Map.GetVertexByIndex(index);
		}

		private Vertex ReadVertexOrNone(DeserializerStream ds)
		{
			if(session != null) { long id; ds.rLong(out id); return session.NeedOrNone<Vertex>(id); }
			int index; ds.rInt(out index);
			return (index >= 0) ? General.Map.Map.GetVertexByIndex(index) : null;
		}

		private Linedef ReadLinedef(DeserializerStream ds)
		{
			if(session != null) { long id; ds.rLong(out id); return session.Need<Linedef>(id); }
			int index; ds.rInt(out index);
			return General.Map.Map.GetLinedefByIndex(index);
		}

		private Sidedef ReadSidedef(DeserializerStream ds)
		{
			if(session != null) { long id; ds.rLong(out id); return session.Need<Sidedef>(id); }
			int index; ds.rInt(out index);
			return General.Map.Map.GetSidedefByIndex(index);
		}

		private Sidedef ReadSidedefOrNone(DeserializerStream ds)
		{
			if(session != null) { long id; ds.rLong(out id); return session.NeedOrNone<Sidedef>(id); }
			int index; ds.rInt(out index);
			return (index >= 0) ? General.Map.Map.GetSidedefByIndex(index) : null;
		}

		private Sector ReadSector(DeserializerStream ds)
		{
			if(session != null) { long id; ds.rLong(out id); return session.Need<Sector>(id); }
			int index; ds.rInt(out index);
			return General.Map.Map.GetSectorByIndex(index);
		}

		private Sector ReadSectorOrNone(DeserializerStream ds)
		{
			if(session != null) { long id; ds.rLong(out id); return session.NeedOrNone<Sector>(id); }
			int index; ds.rInt(out index);
			return (index >= 0) ? General.Map.Map.GetSectorByIndex(index) : null;
		}

		private Thing ReadThing(DeserializerStream ds)
		{
			if(session != null) { long id; ds.rLong(out id); return session.Need<Thing>(id); }
			int index; ds.rInt(out index);
			return General.Map.Map.GetThingByIndex(index);
		}

		// Where a removed element comes back: its old index, or in a session its old ID
		private void ReadPlace(DeserializerStream ds, out int index, out long id)
		{
			index = 0;
			id = ElementId.None;
			if(session == null) ds.rInt(out index); else ds.rLong(out id);
		}

		internal void RecAddVertex(Vertex v)
		{
			if(!BeginRecordData(StreamCodes.AddVertex)) return;
			if(session != null) session.NoteAdded(snapshot, v);
			WriteRef(v);
			EndRecordData();

			//LogRecordInfo("REC: Adding vertex " + v.Index + " at " + v.Position);
			propsrecorded = null;
		}

		private void PlayAddVertex(DeserializerStream ds)
		{
			Vertex v = ReadVertex(ds);
			// In a session a line may be here that no record took away: stop before anything is half removed
			if((session != null) && (v.Linedefs.Count > 0)) throw new InvalidOperationException("An undo record removes " + session.NameOf(v) + ", which " + session.NamesOf(v.Linedefs) + " still use");
			foreach(Linedef l in v.Linedefs) l.Marked = true;
			v.Dispose();
			geometrychanged = true;
		}

		internal void RecRemVertex(Vertex v)
		{
			if(!BeginRecordData(StreamCodes.RemVertex)) return;
			if(session != null) session.NoteRemoved(snapshot, v);
			WriteRef(v);
			ss.wVector2D(v.Position);
			v.ReadWrite(ss);
			EndRecordData();

			//LogRecordInfo("REC: Removing vertex " + v.Index + " (at " + v.Position + ")");
			propsrecorded = null;
		}

		private void PlayRemVertex(DeserializerStream ds)
		{
			int index; long id; ReadPlace(ds, out index, out id);
			Vector2D pos; ds.rVector2D(out pos);
			Vertex v;
			if(session == null) v = General.Map.Map.CreateVertex(index, pos);
			else v = session.Revive(RecordType.Vertex, id, () => General.Map.Map.CreateVertex(pos));
			v.ReadWrite(ds);
			v.Marked = true;
			geometrychanged = true;
		}
		
		internal void RecPrpVertex(Vertex v)
		{
			changeversion++;
			if(!ignorepropchanges && !isrecordingcommand && !object.ReferenceEquals(v, propsrecorded))
			{
				if(!BeginRecordData(StreamCodes.PrpVertex)) return;
				if(session != null) session.NoteProps(snapshot, v);
				WriteRef(v);
				v.ReadWrite(ss);
				EndRecordData();
				propsrecorded = v;
			}
		}

		private void PlayPrpVertex(DeserializerStream ds)
		{
			Vertex v = ReadVertex(ds);
			v.ReadWrite(ds);
			v.Marked = true;
			geometrychanged = true;
		}

		internal void RecAddLinedef(Linedef l)
		{
			if(!BeginRecordData(StreamCodes.AddLinedef)) return;
			if(session != null) session.NoteAdded(snapshot, l);
			WriteRef(l);
			EndRecordData();

			//LogRecordInfo("REC: Adding linedef " + l.Index + " from " + ((l.Start != null) ? l.Start.Index : -1) + " to " + ((l.End != null) ? l.End.Index : -1));
			propsrecorded = null;
		}

		private void PlayAddLinedef(DeserializerStream ds)
		{
			Linedef l = ReadLinedef(ds);
			if(l.Front != null) l.Front.Marked = true;
			if(l.Back != null) l.Back.Marked = true;
			l.Dispose();
			geometrychanged = true;
		}

		internal void RecRemLinedef(Linedef l)
		{
			if(!BeginRecordData(StreamCodes.RemLinedef)) return;
			if(session != null) session.NoteRemoved(snapshot, l);
			WriteRef(l);
			WriteRef(l.Start);
			WriteRef(l.End);
			l.ReadWrite(ss);
			EndRecordData();

			//LogRecordInfo("REC: Removing linedef " + l.Index + " (from " + ((l.Start != null) ? l.Start.Index : -1) + " to " + ((l.End != null) ? l.End.Index : -1) + ")");
			propsrecorded = null;
		}

		private void PlayRemLinedef(DeserializerStream ds)
		{
			int index; long id; ReadPlace(ds, out index, out id);
			Vertex vs = ReadVertex(ds);
			Vertex ve = ReadVertex(ds);
			Linedef l;
			if(session == null) l = General.Map.Map.CreateLinedef(index, vs, ve);
			else l = session.Revive(RecordType.Linedef, id, () => General.Map.Map.CreateLinedef(vs, ve));
			l.ReadWrite(ds);
			l.Marked = true;
			geometrychanged = true;
		}

		internal void RecPrpLinedef(Linedef l)
		{
			changeversion++;
			if(!ignorepropchanges && !isrecordingcommand && !object.ReferenceEquals(l, propsrecorded))
			{
				if(!BeginRecordData(StreamCodes.PrpLinedef)) return;
				if(session != null) session.NoteProps(snapshot, l);
				WriteRef(l);
				l.ReadWrite(ss);
				EndRecordData();
				propsrecorded = l;
			}
		}

		private void PlayPrpLinedef(DeserializerStream ds)
		{
			Linedef l = ReadLinedef(ds);
			l.ReadWrite(ds);
			l.Marked = true;
		}

		internal void RecRefLinedefStart(Linedef l)
		{
			if(!BeginRecordData(StreamCodes.RefLinedefStart)) return;
			if(session != null) session.NoteRef(snapshot, l, l.Start, RefSlot.Start);
			WriteRef(l);
			WriteRefOrNone(l.Start);
			EndRecordData();

			//LogRecordInfo("REC: Setting linedef " + l.Index + " start vertex " + ((l.Start != null) ? l.Start.Index : -1));
			propsrecorded = null;
		}

		private void PlayRefLinedefStart(DeserializerStream ds)
		{
			Linedef l = ReadLinedef(ds);
			Vertex v = ReadVertexOrNone(ds);
			l.SetStartVertex(v);
			l.Marked = true;
			if(v != null) v.Marked = true;
			geometrychanged = true;
		}

		internal void RecRefLinedefEnd(Linedef l)
		{
			if(!BeginRecordData(StreamCodes.RefLinedefEnd)) return;
			if(session != null) session.NoteRef(snapshot, l, l.End, RefSlot.End);
			WriteRef(l);
			WriteRefOrNone(l.End);
			EndRecordData();

			//LogRecordInfo("REC: Setting linedef " + l.Index + " end vertex " + ((l.End != null) ? l.End.Index : -1));
			propsrecorded = null;
		}

		private void PlayRefLinedefEnd(DeserializerStream ds)
		{
			Linedef l = ReadLinedef(ds);
			Vertex v = ReadVertexOrNone(ds);
			l.SetEndVertex(v);
			l.Marked = true;
			if(v != null) v.Marked = true;
			geometrychanged = true;
		}

		internal void RecRefLinedefFront(Linedef l)
		{
			if(!BeginRecordData(StreamCodes.RefLinedefFront)) return;
			if(session != null) session.NoteRef(snapshot, l, l.Front, RefSlot.None);
			WriteRef(l);
			WriteRefOrNone(l.Front);
			EndRecordData();

			//LogRecordInfo("REC: Setting linedef " + l.Index + " front sidedef " + ((l.Front != null) ? l.Front.Index : -1));
			propsrecorded = null;
		}

		private void PlayRefLinedefFront(DeserializerStream ds)
		{
			Linedef l = ReadLinedef(ds);
			Sidedef sd = ReadSidedefOrNone(ds);
			l.AttachFront(sd);
			l.Marked = true;
			if(sd != null)
			{
				sd.Marked = true;
				if(sd.Sector != null) sd.Sector.UpdateNeeded = true; //mxd. Sector needs to be updated as well...
			}
			geometrychanged = true;
		}

		internal void RecRefLinedefBack(Linedef l)
		{
			if(!BeginRecordData(StreamCodes.RefLinedefBack)) return;
			if(session != null) session.NoteRef(snapshot, l, l.Back, RefSlot.None);
			WriteRef(l);
			WriteRefOrNone(l.Back);
			EndRecordData();

			//LogRecordInfo("REC: Setting linedef " + l.Index + " back sidedef " + ((l.Back != null) ? l.Back.Index : -1));
			propsrecorded = null;
		}

		private void PlayRefLinedefBack(DeserializerStream ds)
		{
			Linedef l = ReadLinedef(ds);
			Sidedef sd = ReadSidedefOrNone(ds);
			l.AttachBack(sd);
			l.Marked = true;
			if(sd != null)
			{
				sd.Marked = true;
				if(sd.Sector != null) sd.Sector.UpdateNeeded = true; //mxd. Sector needs to be updated as well...
			}
			geometrychanged = true;
		}

		internal void RecAddSidedef(Sidedef s)
		{
			if(!BeginRecordData(StreamCodes.AddSidedef)) return;
			if(session != null) session.NoteAdded(snapshot, s);
			WriteRef(s);
			EndRecordData();

			//LogRecordInfo("REC: Adding sidedef " + s.Index + " to linedef " + s.Line.Index + (s.IsFront ? " front" : " back") + " and sector " + s.Sector.Index);
			propsrecorded = null;
		}

		private void PlayAddSidedef(DeserializerStream ds)
		{
			Sidedef s = ReadSidedef(ds);
			if(s.Sector != null) s.Sector.Marked = true;
			s.Dispose();
			geometrychanged = true;
		}

		internal void RecRemSidedef(Sidedef s)
		{
			if(!BeginRecordData(StreamCodes.RemSidedef)) return;
			if(session != null) session.NoteRemoved(snapshot, s);
			WriteRef(s);
			WriteRef(s.Line);
			ss.wBool(s.IsFront);
			WriteRef(s.Sector);
			s.ReadWrite(ss);
			EndRecordData();

			//LogRecordInfo("REC: Removing sidedef " + s.Index + " (from linedef " + s.Line.Index + (s.IsFront ? " front" : " back") + " and sector " + s.Sector.Index + ")");
			propsrecorded = null;
		}

		private void PlayRemSidedef(DeserializerStream ds)
		{
			int index; long id; ReadPlace(ds, out index, out id);
			Linedef l = ReadLinedef(ds);
			bool front; ds.rBool(out front);
			Sector s = ReadSector(ds);
			Sidedef sd;
			if(session == null) sd = General.Map.Map.CreateSidedef(index, l, front, s);
			else sd = session.Revive(RecordType.Sidedef, id, () => General.Map.Map.CreateSidedef(l, front, s));
			sd.ReadWrite(ds);
			sd.Marked = true;
			geometrychanged = true;
		}

		internal void RecPrpSidedef(Sidedef s)
		{
			changeversion++;
			if(!ignorepropchanges && !isrecordingcommand && !object.ReferenceEquals(s, propsrecorded))
			{
				if(!BeginRecordData(StreamCodes.PrpSidedef)) return;
				if(session != null) session.NoteProps(snapshot, s);
				WriteRef(s);
				s.ReadWrite(ss);
				EndRecordData();
				propsrecorded = s;
			}
		}

		private void PlayPrpSidedef(DeserializerStream ds)
		{
			Sidedef s = ReadSidedef(ds);
			s.ReadWrite(ds);
			s.Marked = true;
		}

		internal void RecRefSidedefSector(Sidedef s)
		{
			if(!BeginRecordData(StreamCodes.RefSidedefSector)) return;
			if(session != null) session.NoteRef(snapshot, s, s.Sector, RefSlot.Start);
			WriteRef(s);
			WriteRefOrNone(s.Sector);
			EndRecordData();

			//LogRecordInfo("REC: Setting sidedef " + s.Index + " sector " + ((s.Sector != null) ? s.Sector.Index : -1));
			propsrecorded = null;
		}

		private void PlayRefSidedefSector(DeserializerStream ds)
		{
			Sidedef sd = ReadSidedef(ds);
			Sector sc = ReadSectorOrNone(ds);
			sd.SetSector(sc);
			sd.Marked = true;
			if(sc != null) sc.Marked = true;
			geometrychanged = true;
		}

		internal void RecAddSector(Sector s)
		{
			if(!BeginRecordData(StreamCodes.AddSector)) return;
			if(session != null) session.NoteAdded(snapshot, s);
			WriteRef(s);
			EndRecordData();

			//LogRecordInfo("REC: Adding sector " + s.Index);
			propsrecorded = null;
		}

		private void PlayAddSector(DeserializerStream ds)
		{
			Sector s = ReadSector(ds);
			if((session != null) && (s.Sidedefs.Count > 0)) throw new InvalidOperationException("An undo record removes " + session.NameOf(s) + ", which " + session.NamesOf(s.Sidedefs) + " still use");
			s.Dispose();
			geometrychanged = true;
		}

		internal void RecRemSector(Sector s)
		{
			if(!BeginRecordData(StreamCodes.RemSector)) return;
			if(session != null) session.NoteRemoved(snapshot, s);
			WriteRef(s);
			s.ReadWrite(ss);
			EndRecordData();

			//LogRecordInfo("REC: Removing sector " + s.Index);
			propsrecorded = null;
		}

		private void PlayRemSector(DeserializerStream ds)
		{
			int index; long id; ReadPlace(ds, out index, out id);
			Sector s;
			if(session == null) s = General.Map.Map.CreateSector(index);
			else s = session.Revive(RecordType.Sector, id, () => General.Map.Map.CreateSector());
			s.ReadWrite(ds);
			s.Marked = true;
			geometrychanged = true;
		}

		internal void RecPrpSector(Sector s)
		{
			changeversion++;
			if(!ignorepropchanges && !isrecordingcommand && !object.ReferenceEquals(s, propsrecorded))
			{
				if(!BeginRecordData(StreamCodes.PrpSector)) return;
				if(session != null) session.NoteProps(snapshot, s);
				WriteRef(s);
				s.ReadWrite(ss);
				EndRecordData();
				propsrecorded = s;
			}
		}

		private void PlayPrpSector(DeserializerStream ds)
		{
			Sector s = ReadSector(ds);
			s.ReadWrite(ds);
			s.Marked = true;
		}

		internal void RecAddThing(Thing t)
		{
			if(!BeginRecordData(StreamCodes.AddThing)) return;
			if(session != null) session.NoteAdded(snapshot, t);
			WriteRef(t);
			EndRecordData();

			//LogRecordInfo("REC: Adding thing " + t.Index);
			propsrecorded = null;
		}

		private void PlayAddThing(DeserializerStream ds)
		{
			Thing t = ReadThing(ds);
			t.Dispose();
			populationchanged = true;
		}

		internal void RecRemThing(Thing t)
		{
			if(!BeginRecordData(StreamCodes.RemThing)) return;
			if(session != null) session.NoteRemoved(snapshot, t);
			WriteRef(t);
			t.ReadWrite(ss);
			EndRecordData();

			//LogRecordInfo("REC: Removing thing " + t.Index);
			propsrecorded = null;
		}

		private void PlayRemThing(DeserializerStream ds)
		{
			int index; long id; ReadPlace(ds, out index, out id);
			Thing t;
			if(session == null) t = General.Map.Map.CreateThing(index);
			else t = session.Revive(RecordType.Thing, id, () => General.Map.Map.CreateThing());
			t.ReadWrite(ds);
			t.Marked = true;
			populationchanged = true;
		}

		internal void RecPrpThing(Thing t)
		{
			changeversion++;
			if(!ignorepropchanges && !isrecordingcommand && !object.ReferenceEquals(t, propsrecorded))
			{
				if(!BeginRecordData(StreamCodes.PrpThing)) return;
				if(session != null) session.NoteProps(snapshot, t);
				WriteRef(t);
				t.ReadWrite(ss);
				EndRecordData();
				propsrecorded = t;
			}
		}

		private void PlayPrpThing(DeserializerStream ds)
		{
			Thing t = ReadThing(ds);
			t.ReadWrite(ds);
			t.Marked = true;
		}

		// In a shared session the session's own sort decides element order, so an index change is not recorded
		private bool SkipIndexRecord()
		{
			if(session == null) return false;
			changeversion++;
			return true;
		}

		internal void RecIndexLinedef(int oldindex, int newindex)
		{
			if (SkipIndexRecord() || !BeginRecordData(StreamCodes.IndexLinedef)) return;
			ss.wInt(oldindex);
			ss.wInt(newindex);
			EndRecordData();
		}

		private static void PlayIndexLinedef(DeserializerStream ds)
		{
			ds.rInt(out int oldindex);
			ds.rInt(out int newindex);

			// Record again because redo will not work otherwise (for map elements this regularly happens in BeforePropsChange
			// oldindex and newindex are flipped here because we have to change them back
			General.Map.UndoRedo.RecIndexLinedef(newindex, oldindex);
			General.Map.Map.ChangeLindefIndex(newindex, oldindex);
		}

		internal void RecIndexThing(int oldindex, int newindex)
		{
			if (SkipIndexRecord() || !BeginRecordData(StreamCodes.IndexThing)) return;
			ss.wInt(oldindex);
			ss.wInt(newindex);
			EndRecordData();
		}

		private static void PlayIndexThing(DeserializerStream ds)
		{
			ds.rInt(out int oldindex);
			ds.rInt(out int newindex);

			// Record again because redo will not work otherwise (for map elements this regularly happens in BeforePropsChange
			// oldindex and newindex are flipped here because we have to change them back
			General.Map.UndoRedo.RecIndexThing(newindex, oldindex);
			General.Map.Map.ChangeThingIndex(newindex, oldindex);
		}

		internal void RecIndexSector(int oldindex, int newindex)
		{
			if (SkipIndexRecord() || !BeginRecordData(StreamCodes.IndexSector)) return;
			ss.wInt(oldindex);
			ss.wInt(newindex);
			EndRecordData();
		}

		private static void PlayIndexSector(DeserializerStream ds)
		{
			ds.rInt(out int oldindex);
			ds.rInt(out int newindex);

			// Record again because redo will not work otherwise (for map elements this regularly happens in BeforePropsChange
			// oldindex and newindex are flipped here because we have to change them back
			General.Map.UndoRedo.RecIndexSector(newindex, oldindex);
			General.Map.Map.ChangeSectorIndex(newindex, oldindex);
		}

		internal void RecIndexVertex(int oldindex, int newindex)
		{
			if (SkipIndexRecord() || !BeginRecordData(StreamCodes.IndexVertex)) return;
			ss.wInt(oldindex);
			ss.wInt(newindex);
			EndRecordData();
		}

		private static void PlayIndexVertex(DeserializerStream ds)
		{
			ds.rInt(out int oldindex);
			ds.rInt(out int newindex);

			// Record again because redo will not work otherwise (for map elements this regularly happens in BeforePropsChange
			// oldindex and newindex are flipped here because we have to change them back
			General.Map.UndoRedo.RecIndexVertex(newindex, oldindex);
			General.Map.Map.ChangeVertexIndex(newindex, oldindex);
		}

		#endregion
	}
}
