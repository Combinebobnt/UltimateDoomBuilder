using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Plugins;
using CodeImp.DoomBuilder.Windows;
using System.Globalization;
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
		public int Created, Withdrawn, UndoBegun, UndoEnds, RedoBegun, RedoEnds;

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
		public bool BeginUndo() { UndoBegun++; return true; }
		public bool BeginRedo() { RedoBegun++; return true; }
		public void UpdateMapAfterPlayback() { peer.Refresh(); }
		public void UndoEnded() { UndoEnds++; }
		public void RedoEnded() { RedoEnds++; }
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

	// One mapper with a real undo manager, editing alone or in a session of one whose authority accepts every delta.
	// Lives inside the stand-in's scope until disposed.
	internal sealed class UndoRig : ISessionSink, IDisposable
	{
		public readonly SimStandIn Peer;
		public readonly UndoManager Undo;
		public readonly HeadlessUndoHost Host;

		// One line per finished level in the order the rig first saw it: description, length, SHA-256
		public readonly List<string> Levels = new List<string>();

		// The map after every step, as text that reads the same alone and in a session
		public readonly List<string> Trace = new List<string>();

		// Set while the rig is in a session
		public UndoSessionGuard? Guard;
		public Authority? Authority;
		public readonly List<RefusedEdit> Refused = new List<RefusedEdit>();

		private static readonly MethodInfo FinishRecording = typeof(UndoManager).GetMethod("FinishRecording", BindingFlags.Instance | BindingFlags.NonPublic)!;
		private readonly HashSet<UndoSnapshot> seen = new HashSet<UndoSnapshot>();
		private readonly List<Delta> outbox = new List<Delta>();
		private readonly SimStandIn.Scope scope;
		private string lastcanon = "";
		private long lastseq;

		public UndoRig(Type io) : this(io, false) { }

		public UndoRig(Type io, bool session) : this(io, 3, 2, 5)
		{
			if(session) Join();
		}

		public UndoRig(Type io, int columns, int rows, int things)
		{
			Peer = new SimStandIn(io, true);
			Undo = Peer.Undo!;
			Host = Peer.UndoHost!;
			scope = Peer.Enter();
			SimMaps.Grid(Peer, columns, rows, things);
		}

		// On a stand-in made with an undo manager, its map already built
		public UndoRig(SimStandIn peer)
		{
			Peer = peer;
			Undo = peer.Undo!;
			Host = peer.UndoHost!;
			scope = Peer.Enter();
		}

		public void Dispose() { scope.Dispose(); }

		public MapSet Map { get { return Peer.Map; } }

		// In a session indices move under the mapper, so there the map reads by content
		public string Dump() { return Guard != null ? UndoTest.Canon(Peer.Map) : UndoTest.Dump(Peer.Map); }

		#region ================== Session

		// The map as it stands starts a session in which this mapper is the host
		public void Join()
		{
			ImageLimits limits = ImageLimits.ForFormat(Peer.IO);
			ElementRegistry registry = ElementRegistry.FromMap(Peer.Map, 1);
			SessionStartResult start = SessionStart.Capture(Peer.Map, registry, limits);
			Assert.True(start.Ok);
			Authority = new Authority(start.Entries, limits);
			Authority.RecordCheck = Authority.ParseCheck(limits);
			Guard = UndoSessionGuard.Join(Undo, Peer.Map, registry, 1, start.Entries, limits, this, d => outbox.Add(d), Peer.Refresh);
			lastcanon = UndoTest.Canon(Peer.Map);
			lastseq = 0;
		}

		public void Leave()
		{
			Sync();
			Guard!.Leave();
			Guard = null;
			Authority = null;
		}

		public void EditRefused(RefusedEdit refused) { Refused.Add(refused); }
		public void AuditFound(RecordType type, long id) { }

		public T Find<T>(long id) where T : MapElement { return Guard!.Registry.Find<T>(id); }

		public long IdOf(MapElement e)
		{
			long id;
			Assert.True(Guard!.Registry.TryGetId(e, out id), "element has no ID");
			return id;
		}

		// The mapper's flush, the authority's answers and the drain that takes them in
		public void Sync()
		{
			Guard!.Session.Flush();
			foreach(Delta d in outbox) Guard.Session.Receive(Authority!.Submit(d.Copy()).ToSender.Copy());
			outbox.Clear();
			Guard.Session.Drain();
			Assert.True(Refused.Count == 0, Refused.Count == 0 ? "" : Refused[0].Reason);
			Assert.Empty(Guard.Session.Pending);
		}

		// Every element's fingerprint by ID, other elements named by ID: equal dictionaries are equal maps whatever the array order
		public Dictionary<ElementKey, ulong> Prints()
		{
			PublicState state = PublicState.Read(Map, Guard!.Registry);
			Assert.True(state.Faults.Count == 0, string.Join("\n", state.Faults));
			return state.Prints;
		}

		public void Same(Dictionary<ElementKey, ulong> expected, string what)
		{
			Dictionary<ElementKey, ulong> actual = Prints();
			foreach(KeyValuePair<ElementKey, ulong> e in expected)
			{
				ulong print;
				if(!actual.TryGetValue(e.Key, out print)) Assert.Fail(what + ": " + e.Key + " is missing");
				if(print != e.Value) Assert.Fail(what + ": " + e.Key + " differs: " + PublicState.TextOf(Guard!.Registry.Find(e.Key.Type, e.Key.Id), Guard.Registry));
			}
			foreach(ElementKey key in actual.Keys)
				if(!expected.ContainsKey(key)) Assert.Fail(what + ": " + key + " should not be in the map");
		}

		#endregion

		#region ================== Steps

		public void Edit(string description, Action change)
		{
			Undo.CreateUndo(description);
			change();
			Peer.Refresh();
			Step();
		}

		// Continues the level in flight when its group id and tag are the same
		public int EditGrouped(string description, int group, int tag, Action change)
		{
			int ticket = Undo.CreateUndo(description, this, group, tag);
			change();
			Peer.Refresh();
			Step();
			return ticket;
		}

		// Anything else done to the manager or the map
		public void Do(Action action)
		{
			action();
			Peer.Refresh();
			Step();
		}

		public void UndoLevels(int levels)
		{
			if(Undo.NextUndo != null) Seal();
			Undo.PerformUndo(levels);
			Step();
		}

		public void RedoLevels(int levels)
		{
			if(Undo.NextRedo != null) Seal();
			Undo.PerformRedo(levels);
			Step();
		}

		public void Withdraw()
		{
			if(Undo.NextUndo != null) Seal();
			Undo.WithdrawUndo();
			Peer.Refresh();
			Step();
		}

		public void RestoreBranch()
		{
			if(Undo.HasDiscardedBranch) Seal();
			Undo.RestoreDiscardedBranch();
			Step();
		}

		private void Step()
		{
			string canon;
			if(Guard != null)
			{
				Sync();

				// Nothing the step changed went past the session: an exact pass finds the map as the session expects it,
				// and a step that changed the map had a delta accepted
				Assert.Equal(0, Guard.Session.AuditAll());
				canon = UndoTest.Canon(Peer.Map);
				if(canon != lastcanon) Assert.True(Authority!.LastSeq > lastseq, "the map changed and the session accepted no delta");
				lastseq = Authority!.LastSeq;
			}
			else
			{
				canon = UndoTest.Canon(Peer.Map);
			}
			lastcanon = canon;
			Collect();
			Trace.Add(canon);
		}

		#endregion

		#region ================== Levels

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
		public void Seal()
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

		// Forgets the levels hashed so far, so the next scenario's hash is its own
		public void ForgetLevels()
		{
			Levels.Clear();
			seen.Clear();
			Trace.Clear();
			Host.Status.Clear();
			Host.Created = Host.Withdrawn = 0;
		}

		#endregion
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

		// Every element with the elements it names written out by what they hold, and a sector also by the walls around it;
		// lines sorted. The same text for the same map whatever its IDs, indices and array order.
		public static string Canon(MapSet map)
		{
			Dictionary<MapElement, string> texts = new Dictionary<MapElement, string>();
			Func<MapElement, string> namer = null!;
			namer = e =>
			{
				string? text;
				if(texts.TryGetValue(e, out text)) return text;
				text = PublicState.TextBy(e, namer);
				if(e is Sector s && !s.IsDisposed)
				{
					List<string> walls = new List<string>();
					foreach(Sidedef sd in s.Sidedefs) walls.Add(Wall(sd));
					walls.Sort(StringComparer.Ordinal);
					text += " walls{" + string.Join(";", walls) + "}";
				}
				texts[e] = text;
				return text;
			};

			List<string> lines = new List<string>();
			foreach(Vertex v in map.Vertices) lines.Add(namer(v));
			foreach(Linedef l in map.Linedefs) lines.Add(namer(l));
			foreach(Sidedef sd in map.Sidedefs) lines.Add(namer(sd) + " on " + Wall(sd));
			foreach(Sector s in map.Sectors) lines.Add(namer(s));
			foreach(Thing t in map.Things) lines.Add(namer(t));
			lines.Sort(StringComparer.Ordinal);
			return string.Join("\n", lines) + "\n";
		}

		// The line a sidedef is on, by its ends, and which side of it
		private static string Wall(Sidedef sd)
		{
			Linedef l = sd.Line;
			if(l == null || l.IsDisposed || l.Start == null || l.End == null) return "(no line)";
			return Point(l.Start) + ">" + Point(l.End) + (l.Front == sd ? " F" : " B");
		}

		private static string Point(Vertex v)
		{
			return v.Position.x.ToString("R", CultureInfo.InvariantCulture) + "," + v.Position.y.ToString("R", CultureInfo.InvariantCulture);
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
