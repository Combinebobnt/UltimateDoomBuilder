using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Plugins;
using CodeImp.DoomBuilder.Windows;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace Builder.Tests
{
	// The undo manager's editor side with no editor: always accepts, refreshes the stand-in's map, keeps the status lines
	internal sealed class HeadlessUndoHost : IUndoHost
	{
		private readonly SimStandIn peer;
		private readonly Plugin groupplugin;

		public readonly List<string> Status = new List<string>();
		public bool Classic = true;
		public int Created, Withdrawn;

		public HeadlessUndoHost(SimStandIn peer)
		{
			this.peer = peer;
			groupplugin = (Plugin)RuntimeHelpers.GetUninitializedObject(typeof(Plugin));
			GC.SuppressFinalize(groupplugin);
		}

		// Every group source belongs to the one plugin, so grouping depends on the group id and tag alone
		public Plugin FindGroupPlugin(object groupsource) { return groupplugin; }

		public void UndoCreated() { Created++; }
		public void UndoWithdrawn() { Withdrawn++; }
		public bool BeginUndo() { return true; }
		public bool BeginRedo() { return true; }
		public void UpdateMapAfterPlayback() { peer.Refresh(); }
		public void UndoEnded() { }
		public void RedoEnded() { }
		public void RefreshAfterUndo() { }
		public void RefreshAfterRedo() { }
		public bool CancelVolatileMode() { return false; }
		public bool IsClassicMode { get { return Classic; } }
		public void UpdateInterface() { }
		public void DisplayStatus(StatusType type, string message) { Status.Add(type + ": " + message); }
		public void PostStatus(StatusType type, string message) { Status.Add(type + ": " + message); }
		public object BeginWait() { return null!; }
		public void EndWait(object previous) { }
		public string BranchRestoreShortcut { get { return null!; } }
	}

	// One mapper editing alone with a real undo manager; lives inside the stand-in's scope until disposed
	internal sealed class UndoRig : IDisposable
	{
		public readonly SimStandIn Peer;
		public readonly UndoManager Undo;
		public readonly HeadlessUndoHost Host;

		// One line per finished level in the order the rig first saw it: description, length, SHA-256
		public readonly List<string> Levels = new List<string>();

		private static readonly MethodInfo FinishRecording = typeof(UndoManager).GetMethod("FinishRecording", BindingFlags.Instance | BindingFlags.NonPublic)!;
		private readonly HashSet<UndoSnapshot> seen = new HashSet<UndoSnapshot>();
		private readonly SimStandIn.Scope scope;

		public UndoRig(Type io) : this(io, 3, 2, 5) { }

		public UndoRig(Type io, int columns, int rows, int things)
		{
			Peer = new SimStandIn(io, true);
			Undo = Peer.Undo!;
			Host = Peer.UndoHost!;
			scope = Peer.Enter();
			SimMaps.Grid(Peer, columns, rows, things);
		}

		public void Dispose() { scope.Dispose(); }

		public MapSet Map { get { return Peer.Map; } }
		public string Dump() { return UndoTest.Dump(Peer.Map); }

		public void Edit(string description, Action change)
		{
			Undo.CreateUndo(description);
			change();
			Peer.Refresh();
			Collect();
		}

		// Continues the level in flight when its group id and tag are the same
		public int EditGrouped(string description, int group, int tag, Action change)
		{
			int ticket = Undo.CreateUndo(description, this, group, tag);
			change();
			Peer.Refresh();
			Collect();
			return ticket;
		}

		// Anything else done to the manager or the map
		public void Do(Action action)
		{
			action();
			Peer.Refresh();
			Collect();
		}

		public void UndoLevels(int levels)
		{
			if(Undo.NextUndo != null) Seal();
			Undo.PerformUndo(levels);
			Collect();
		}

		public void RedoLevels(int levels)
		{
			if(Undo.NextRedo != null) Seal();
			Undo.PerformRedo(levels);
			Collect();
		}

		public void Withdraw()
		{
			if(Undo.NextUndo != null) Seal();
			Undo.WithdrawUndo();
			Peer.Refresh();
			Collect();
		}

		public void RestoreBranch()
		{
			if(Undo.HasDiscardedBranch) Seal();
			Undo.RestoreDiscardedBranch();
			Collect();
		}

		// "undo: newest, older | redo: next, later | branch: first, second"
		public string Shape()
		{
			List<string> branch = new List<string>();
			object stash = CollabTest.Get(Undo, "branch")!;
			int count = (int)stash.GetType().GetProperty("Count")!.GetValue(stash)!;
			for(int i = 0; i < count; i++)
				branch.Add(((UndoSnapshot)stash.GetType().GetProperty("Item")!.GetValue(stash, new object[] { i })!).Description);
			return "undo: " + Names(Undo.GetUndoList().Select(u => u.Description)) + " | redo: " + Names(Undo.GetRedoList().Select(u => u.Description))
				+ " | branch: " + Names(branch);
		}

		private static string Names(IEnumerable<string> names)
		{
			string joined = string.Join(", ", names);
			return joined.Length == 0 ? "-" : joined;
		}

		// Closes the stream of the level in flight, as the undo or redo that follows would do first
		private void Seal()
		{
			if(Undo.CompoundActive) return;
			if(CollabTest.Get(Undo, "snapshot") == null || CollabTest.Get(Undo, "ss") == null) return;
			FinishRecording.Invoke(Undo, null);

			// Playback consumes this level, so it is hashed now or never
			Collect();
		}

		// Hashes every finished level not seen before: in flight, undo, redo, then branch
		private void Collect()
		{
			UndoSnapshot? inflight = (UndoSnapshot?)CollabTest.Get(Undo, "snapshot");
			if(inflight != null && CollabTest.Get(Undo, "ss") == null) See(inflight);
			foreach(UndoSnapshot u in (List<UndoSnapshot>)CollabTest.Get(Undo, "undos")!) See(u);
			foreach(UndoSnapshot u in (List<UndoSnapshot>)CollabTest.Get(Undo, "redos")!) See(u);
			object stash = CollabTest.Get(Undo, "branch")!;
			int count = (int)stash.GetType().GetProperty("Count")!.GetValue(stash)!;
			for(int i = 0; i < count; i++) See((UndoSnapshot)stash.GetType().GetProperty("Item")!.GetValue(stash, new object[] { i })!);
		}

		private void See(UndoSnapshot level)
		{
			if(!seen.Add(level)) return;
			byte[] data = level.CopyData();
			using(SHA256 sha = SHA256.Create())
				Levels.Add(level.Description + " " + data.Length + " " + CollabTest.Hex(sha.ComputeHash(data)));
		}

		// Seals what is in flight and returns one hash over every level's line
		public string Finish()
		{
			Seal();
			Collect();
			using(SHA256 sha = SHA256.Create())
				return CollabTest.Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", Levels))));
		}
	}

	internal static class UndoTest
	{
		public static readonly Type[] Formats = { typeof(UniversalMapSetIO), typeof(DoomMapSetIO) };

		public static Type Format(bool udmf) { return udmf ? typeof(UniversalMapSetIO) : typeof(DoomMapSetIO); }

		// Every element in array order with its index, other elements named by index
		public static string Dump(MapSet map)
		{
			StringBuilder sb = new StringBuilder(4096);
			foreach(Vertex v in map.Vertices) Line(sb, v);
			foreach(Linedef l in map.Linedefs) Line(sb, l);
			foreach(Sidedef sd in map.Sidedefs) Line(sb, sd);
			foreach(Sector s in map.Sectors) Line(sb, s);
			foreach(Thing t in map.Things) Line(sb, t);
			return sb.ToString();
		}

		private static void Line(StringBuilder sb, MapElement e)
		{
			sb.Append(e.Index).Append(": ").Append(PublicState.TextOf(e, null!)).Append('\n');
		}

		// Fails with the first line that differs instead of two whole maps
		public static void SameMap(string expected, string actual, string what)
		{
			if(expected == actual) return;
			string[] e = expected.Split('\n'), a = actual.Split('\n');
			for(int i = 0; i < Math.Max(e.Length, a.Length); i++)
			{
				string el = i < e.Length ? e[i] : "(no line)", al = i < a.Length ? a[i] : "(no line)";
				if(el != al) Assert.Fail(what + ": line " + i + " expected <" + el + "> but was <" + al + "> (" + e.Length + " and " + a.Length + " lines)");
			}
		}
	}
}
