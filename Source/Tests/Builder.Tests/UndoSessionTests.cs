using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;

namespace Builder.Tests
{
	// Undo and redo inside a shared session of one mapper: levels name elements by ID, and what an undo brings back keeps its ID
	[Collection("GeneralStatics")]
	public class UndoSessionTests
	{
		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void DeletedElementsComeBackUnderTheirIds(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf), true))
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
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf), true))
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

		// Every solo scenario but the index changes, which a session does not record: the scenario's own checks hold in a session,
		// and after every step the map reads as it does for a mapper editing alone
		[Theory]
		[InlineData("PropertyChanges", true)]
		[InlineData("PropertyChanges", false)]
		[InlineData("ThingCreatedAndDeleted", true)]
		[InlineData("ThingCreatedAndDeleted", false)]
		[InlineData("RoomsDrawn", true)]
		[InlineData("RoomsDrawn", false)]
		[InlineData("LinesDeletedWithTheirSides", true)]
		[InlineData("LinesDeletedWithTheirSides", false)]
		[InlineData("LinesSplit", true)]
		[InlineData("LinesSplit", false)]
		[InlineData("VerticesMerged", true)]
		[InlineData("VerticesMerged", false)]
		[InlineData("SectorsJoined", true)]
		[InlineData("SectorsJoined", false)]
		[InlineData("LinesFlipped", true)]
		[InlineData("LinesFlipped", false)]
		[InlineData("GroupedEditsShareALevel", true)]
		[InlineData("GroupedEditsShareALevel", false)]
		[InlineData("DiscardedBranchRestoredBothWays", true)]
		[InlineData("DiscardedBranchRestoredBothWays", false)]
		[InlineData("WithdrawLeavesNoLevelAndAnUnchangedMap", true)]
		[InlineData("WithdrawLeavesNoLevelAndAnUnchangedMap", false)]
		[InlineData("CompoundRunEndedRolledBackAndEmpty", true)]
		[InlineData("CompoundRunEndedRolledBackAndEmpty", false)]
		[InlineData("IgnoredPropertyChangesAreNotUndone", true)]
		[InlineData("IgnoredPropertyChangesAreNotUndone", false)]
		public void SoloScenariosReadTheSameInASession(string scenario, bool udmf)
		{
			List<string> alone, shared;
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf)))
			{
				UndoSoloBaselineTests.Scenarios[scenario](rig);
				alone = rig.Trace;
			}
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf), true))
			{
				UndoSoloBaselineTests.Scenarios[scenario](rig);
				// The rig checked after every step that the session saw what the step changed
				shared = rig.Trace;
				Assert.True(rig.Authority!.LastSeq > 0);
			}

			Assert.Equal(alone.Count, shared.Count);
			Assert.True(alone.Distinct().Count() > 1, scenario + " never changed the map");
			for(int i = 0; i < alone.Count; i++) UndoTest.SameMap(alone[i], shared[i], scenario + ", step " + i + " in a session");
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void IndexChangesRecordNothingInASession(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf), true))
			{
				Linedef wall = CollabToolSpikeTests.Between(rig.Map, 128, 0, 128, 128);
				Assert.True(rig.Undo.CreateUndo("Reorder") > 0);
				wall.ChangeIndex(0);
				rig.Map.Things.Last().ChangeIndex(0);
				rig.Map.Sectors.Last().ChangeIndex(1);
				CollabToolSpikeTests.At(rig.Map, 384, 256).ChangeIndex(2);
				Assert.Equal(0, wall.Index);

				// The session's own sort owns the order, so no record is written and no delta leaves
				Assert.Equal(0, (int)CollabTest.Get(rig.Undo, "commandswritten")!);
				rig.Sync();
				Assert.Equal(0L, rig.Authority!.LastSeq);

				// The level is open all the while: a property change records
				wall.Action = 80;
				Assert.Equal(1, (int)CollabTest.Get(rig.Undo, "commandswritten")!);
			}
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void ASessionBoundaryEndsTheUndoGroup(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf)))
			{
				Sector room = rig.Map.Sectors.First();
				int floor = room.FloorHeight;
				Assert.True(rig.EditGrouped("Raise floor", 7, 1, () => room.FloorHeight += 8) > 0);
				Assert.Equal(-1, rig.EditGrouped("Raise floor", 7, 1, () => room.FloorHeight += 8));

				// The level the group was recording into is gone, so the same group and tag start a level
				rig.Join();
				Assert.True(rig.EditGrouped("Raise floor", 7, 1, () => room.FloorHeight += 8) > 0);
				Assert.Equal(-1, rig.EditGrouped("Raise floor", 7, 1, () => room.FloorHeight += 8));
				rig.UndoLevels(1);
				Assert.Equal(floor + 16, room.FloorHeight);
				rig.RedoLevels(1);
				Assert.True(rig.EditGrouped("Raise floor", 7, 1, () => room.FloorHeight += 8) > 0);
				Assert.Equal(-1, rig.EditGrouped("Raise floor", 7, 1, () => room.FloorHeight += 8));

				rig.Leave();
				Assert.True(rig.EditGrouped("Raise floor", 7, 1, () => room.FloorHeight += 8) > 0);
				rig.UndoLevels(1);
				Assert.Equal(floor + 48, room.FloorHeight);
			}
		}

		// The session run's list is written out by hand; a scenario added to the solo set must be added there too
		[Fact]
		public void EverySoloScenarioButTheIndexChangesRunsInASession()
		{
			List<string> listed = new List<string>();
			foreach(System.Reflection.CustomAttributeData a in typeof(UndoSessionTests).GetMethod("SoloScenariosReadTheSameInASession")!.GetCustomAttributesData())
			{
				if(a.AttributeType.Name != "InlineDataAttribute") continue;
				var row = (IEnumerable<System.Reflection.CustomAttributeTypedArgument>)a.ConstructorArguments[0].Value!;
				listed.Add((string)row.First().Value!);
			}
			List<string> expected = UndoSoloBaselineTests.Scenarios.Keys.Where(k => k != "IndicesChanged").OrderBy(k => k, StringComparer.Ordinal).ToList();
			Assert.Equal(string.Join(", ", expected), string.Join(", ", listed.Distinct().OrderBy(k => k, StringComparer.Ordinal)));
			Assert.Equal(expected.Count * 2, listed.Count);
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void SessionBoundariesClearTheHistoryAndSoloRecordsHoldAfterwards(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf)))
			{
				// Twice: alone, then in a session. Every edit is taken back by hand, so the map ends as it began
				for(int round = 0; round < 2; round++)
				{
					Sector room = rig.Map.Sectors.First();
					rig.Edit("Up", () => room.FloorHeight += 8);
					rig.Edit("Down", () => room.FloorHeight -= 8);
					rig.Edit("B", () => rig.Map.Things.First().Move(new Vector3D(40, 48, 8)));
					rig.Edit("C", () => room.CeilHeight -= 8);
					rig.UndoLevels(2);
					rig.Edit("D", () => CollabToolSpikeTests.Between(rig.Map, 128, 0, 128, 128).Tag = 5);
					rig.UndoLevels(1);
					Assert.Equal("undo: Down, Up | redo: D | branch: B, C", rig.Shape());

					if(round == 0) rig.Join(); else rig.Leave();
					Assert.Equal("undo: - | redo: - | branch: -", rig.Shape());
					Assert.False(rig.Undo.HasDiscardedBranch);
				}

				// The same manager records a solo scenario byte for byte as a fresh one does
				rig.ForgetLevels();
				UndoSoloBaselineTests.Scenarios["ThingCreatedAndDeleted"](rig);
				UndoSoloBaselineTests.CheckLevels(rig, "ThingCreatedAndDeleted", udmf);
			}
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void AWithdrawSelectsByIdWhatTheLevelDeleted(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf), true))
			{
				Vertex corner = CollabToolSpikeTests.At(rig.Map, 0, 0);
				Thing thing = rig.Map.Things.ElementAt(1);
				long thingid = rig.IdOf(thing);
				int thingindex = thing.Index;
				corner.Selected = true;
				thing.Selected = true;

				rig.Edit("Delete", () => { thing.Dispose(); corner.Move(new Vector2D(-8, -8)); });
				rig.Withdraw();
				Assert.Equal("undo: - | redo: - | branch: -", rig.Shape());

				// The thing is a new object at the end of its array; the selection found it by its ID, not at its old index
				Thing back = rig.Find<Thing>(thingid);
				Assert.NotSame(thing, back);
				Assert.NotEqual(thingindex, back.Index);
				Assert.Equal(new[] { thingid }, rig.Map.Things.Where(t => t.Selected).Select(t => rig.IdOf(t)).ToArray());
				Assert.Equal(new[] { 0 }, rig.Map.Vertices.Where(v => v.Selected).Select(v => v.Index).ToArray());
				Assert.Equal(new Vector2D(0, 0), corner.Position);
			}
		}
	}
}
