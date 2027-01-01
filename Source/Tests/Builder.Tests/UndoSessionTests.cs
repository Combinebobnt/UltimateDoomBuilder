using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;

namespace Builder.Tests
{
	// One mapper with a real undo manager in a session of one, where the authority accepts every delta
	internal sealed class UndoSessionRig : ISessionSink, IDisposable
	{
		public readonly SimStandIn Peer;
		public readonly UndoManager Undo;
		public readonly UndoSessionGuard Guard;
		public readonly Authority Authority;
		public readonly List<RefusedEdit> Refused = new List<RefusedEdit>();

		private readonly List<Delta> outbox = new List<Delta>();
		private readonly SimStandIn.Scope scope;

		public UndoSessionRig(Type io)
		{
			Peer = new SimStandIn(io, true);
			Undo = Peer.Undo!;
			scope = Peer.Enter();
			SimMaps.Grid(Peer, 3, 2, 5);
			ImageLimits limits = ImageLimits.ForFormat(Peer.IO);
			ElementRegistry registry = ElementRegistry.FromMap(Peer.Map, 1);
			SessionStartResult start = SessionStart.Capture(Peer.Map, registry, limits);
			Assert.True(start.Ok);
			Authority = new Authority(start.Entries, limits);
			Authority.RecordCheck = Authority.ParseCheck(limits);
			Guard = UndoSessionGuard.Join(Undo, Peer.Map, registry, 1, start.Entries, limits, this, d => outbox.Add(d), Peer.Refresh);
		}

		public void Dispose() { scope.Dispose(); }

		public MapSet Map { get { return Peer.Map; } }
		public void EditRefused(RefusedEdit refused) { Refused.Add(refused); }
		public void AuditFound(RecordType type, long id) { }

		public T Find<T>(long id) where T : MapElement { return Guard.Registry.Find<T>(id); }

		public long IdOf(MapElement e)
		{
			long id;
			Assert.True(Guard.Registry.TryGetId(e, out id), "element has no ID");
			return id;
		}

		// The mapper's flush, the authority's answers and the drain that takes them in
		public void Sync()
		{
			Guard.Session.Flush();
			foreach(Delta d in outbox) Guard.Session.Receive(Authority.Submit(d.Copy()).ToSender.Copy());
			outbox.Clear();
			Guard.Session.Drain();
			Assert.True(Refused.Count == 0, Refused.Count == 0 ? "" : Refused[0].Reason);
			Assert.Empty(Guard.Session.Pending);
		}

		public void Edit(string description, Action change)
		{
			Undo.CreateUndo(description);
			change();
			Peer.Refresh();
			Sync();
		}

		public void UndoLevels(int levels)
		{
			Undo.PerformUndo(levels);
			Sync();
		}

		public void RedoLevels(int levels)
		{
			Undo.PerformRedo(levels);
			Sync();
		}

		// Every element's fingerprint by ID, other elements named by ID: equal dictionaries are equal maps whatever the array order
		public Dictionary<ElementKey, ulong> Prints()
		{
			PublicState state = PublicState.Read(Map, Guard.Registry);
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
				if(print != e.Value) Assert.Fail(what + ": " + e.Key + " differs: " + PublicState.TextOf(Guard.Registry.Find(e.Key.Type, e.Key.Id), Guard.Registry));
			}
			foreach(ElementKey key in actual.Keys)
				if(!expected.ContainsKey(key)) Assert.Fail(what + ": " + key + " should not be in the map");
		}
	}

	// Undo and redo inside a shared session: levels name elements by ID, and what an undo brings back keeps its ID
	[Collection("GeneralStatics")]
	public class UndoSessionTests
	{
		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void DeletedElementsComeBackUnderTheirIds(bool udmf)
		{
			using(UndoSessionRig rig = new UndoSessionRig(UndoTest.Format(udmf)))
			{
				Linedef wall = CollabToolSpikeTests.Between(rig.Map, 128, 0, 128, 128);
				Thing thing = rig.Map.Things.ElementAt(1);
				long wallid = rig.IdOf(wall), frontid = rig.IdOf(wall.Front), thingid = rig.IdOf(thing);
				int wallindex = wall.Index, thingindex = thing.Index;
				Dictionary<ElementKey, ulong> start = rig.Prints();

				rig.Edit("Delete", () => { wall.Dispose(); thing.Dispose(); });
				Dictionary<ElementKey, ulong> deleted = rig.Prints();
				Assert.False(deleted.ContainsKey(new ElementKey(RecordType.Linedef, wallid)));
				Assert.False(deleted.ContainsKey(new ElementKey(RecordType.Sidedef, frontid)));
				Assert.False(deleted.ContainsKey(new ElementKey(RecordType.Thing, thingid)));
				UndoSnapshot level = rig.Undo.NextUndo;
				long stamp = level.Session.Stamp;

				rig.UndoLevels(1);
				rig.Same(start, "undo of the delete");
				Assert.NotSame(wall, rig.Find<Linedef>(wallid));

				// Both came back at the end of their arrays, so a record that named them by index would miss them now
				Assert.NotEqual(wallindex, rig.Find<Linedef>(wallid).Index);
				Assert.NotEqual(thingindex, rig.Find<Thing>(thingid).Index);

				// The redo level takes the stamp of the level it came from
				Assert.Equal(stamp, rig.Undo.NextRedo.Session.Stamp);
				Assert.Same(level, rig.Undo.NextRedo.Session.Origin);

				rig.RedoLevels(1);
				rig.Same(deleted, "redo of the delete");
				rig.UndoLevels(1);
				rig.Same(start, "second undo of the delete");

				// A new edit takes the next stamp
				rig.Edit("Raise", () => rig.Map.Sectors.First().FloorHeight += 8);
				Assert.Equal(stamp + 1, rig.Undo.NextUndo.Session.Stamp);
			}
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void DrawnRoomsAndMovedVerticesUndoAndRedoById(bool udmf)
		{
			using(UndoSessionRig rig = new UndoSessionRig(UndoTest.Format(udmf)))
			{
				Dictionary<ElementKey, ulong> start = rig.Prints();
				rig.Edit("Draw room in a sector", () => Assert.True(Tools.DrawLines(CollabToolSpikeTests.Points(32, 32, 96, 32, 96, 96, 32, 96, 32, 32))));
				Dictionary<ElementKey, ulong> drawn = rig.Prints();
				rig.Edit("Delete thing", () => rig.Map.Things.First().Dispose());
				rig.Edit("Draw across a wall", () => Assert.True(Tools.DrawLines(CollabToolSpikeTests.Points(0, 192, 256, 192))));
				rig.Edit("Move vertex", () => CollabToolSpikeTests.At(rig.Map, 384, 256).Move(new Vector2D(400, 272)));
				Dictionary<ElementKey, ulong> all = rig.Prints();

				rig.UndoLevels(3);
				rig.Same(drawn, "undo of three levels");
				rig.UndoLevels(1);
				rig.Same(start, "undo of the first room");
				rig.RedoLevels(4);
				rig.Same(all, "redo of all four");
				rig.UndoLevels(4);
				rig.Same(start, "undo of all four");
				rig.RedoLevels(1);
				rig.Same(drawn, "redo of the first room");
			}
		}
	}
}
