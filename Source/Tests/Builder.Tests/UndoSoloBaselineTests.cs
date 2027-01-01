using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Types;

namespace Builder.Tests
{
	// Undo and redo for one mapper editing alone: the bytes each level records, the map after every step and the stacks.
	// A hash that changes means the record format changed for everyone, not only inside a shared session.
	[Collection("GeneralStatics")]
	public class UndoSoloBaselineTests
	{
		// One hash per scenario and format over every level's recorded stream, in the order the levels finished
		private static readonly Dictionary<string, string> Recorded = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			{ "PropertyChanges/udmf", "88888a39673610b6676fa5f47a08b9fe95e84c48aca198f7f2076ce2585a3e9c" },
			{ "PropertyChanges/doom", "ec41dbfc134e41f5618d8a1fa3acaf8e58c2c023398ed171322fa611d1e6aa1d" },
			{ "ThingCreatedAndDeleted/udmf", "f1ecc407e9baa5120f1a18356d2072738beeb5255a69751b3fa200f55e916c88" },
			{ "ThingCreatedAndDeleted/doom", "a9befb1f2d7a0baef1ea014662875a8a7d88a0ce1e7e2f6d33851964bdfd26b4" },
			{ "RoomsDrawn/udmf", "e8cdab530660e697c386d1a8d8dd52c87ff1a79d7892aae3653d93fdc50150e2" },
			{ "RoomsDrawn/doom", "26b81952dd343a4c114b91840506253bbcaf96c645570b168170a41735caea22" },
			{ "LinesDeletedWithTheirSides/udmf", "905bfbb2b904bbf179afd553083cab80d286d21c52aeac41a13b4ac16389dfe0" },
			{ "LinesDeletedWithTheirSides/doom", "d79724542a6a311bac111bf5f3b07a4723a2825f9460802fb1acfae91629110c" },
			{ "LinesSplit/udmf", "e8e25725ac4db7280e87fd0e861863d40fbc36824e81679aada434d50cf8e1c2" },
			{ "LinesSplit/doom", "0bfda5c1ad9eedf77d511cdfcb247b3190507feeda5cf589b2248eaea6fbcd58" },
			{ "VerticesMerged/udmf", "1ed17ceb9316741ada3fdccc566e0a30064cb71fabe46dda4e361b25971db1be" },
			{ "VerticesMerged/doom", "8ed5fd098736e0953c90782e7f2a4ff800119b1ab86435350985319face38f33" },
			{ "SectorsJoined/udmf", "f8f11db3b4f656f85fa6447ad48f0e4d46f33e3dee4181342a341efd5540f522" },
			{ "SectorsJoined/doom", "f8f11db3b4f656f85fa6447ad48f0e4d46f33e3dee4181342a341efd5540f522" },
			{ "LinesFlipped/udmf", "c5291db164479645b9c5914ba452f04b3c61e16d16f7e75120099ac398b8864b" },
			{ "LinesFlipped/doom", "c5291db164479645b9c5914ba452f04b3c61e16d16f7e75120099ac398b8864b" },
			{ "IndicesChanged/udmf", "9e7b4493ba8b8818dcea4034e6ee0e63489511184a33573d7c4a3a6b1b9cb6fb" },
			{ "IndicesChanged/doom", "9e7b4493ba8b8818dcea4034e6ee0e63489511184a33573d7c4a3a6b1b9cb6fb" },
			{ "GroupedEditsShareALevel/udmf", "466cb8b6fa5fbe0b787e0d5711016e52bb37d842f122947d42ffb6521be450ff" },
			{ "GroupedEditsShareALevel/doom", "466cb8b6fa5fbe0b787e0d5711016e52bb37d842f122947d42ffb6521be450ff" },
			{ "DiscardedBranchRestoredBothWays/udmf", "1a9d71d4b469df1c9f6e332f8fcfda60d97d517414c3cdba8c6d3ef7c35169b7" },
			{ "DiscardedBranchRestoredBothWays/doom", "3d85eb8f5769ab780351cc7114998693cd5a44e489ea7ca43053b2866d7cb038" },
			{ "WithdrawLeavesNoLevelAndAnUnchangedMap/udmf", "959539fd747991be8764efd3db726258b5898fbe463f0f0d7ba51b531ca71dbc" },
			{ "WithdrawLeavesNoLevelAndAnUnchangedMap/doom", "6b1fbdffa8b1aca118fe856712a17fdbb1a9d8b48e1303d40cc59268c69d841a" },
			{ "CompoundRunEndedRolledBackAndEmpty/udmf", "e5e7fbeacfe49f22936b8d359a041e426ca2654bb42b17422ac583a581fbdae1" },
			{ "CompoundRunEndedRolledBackAndEmpty/doom", "2f792dd47365ad99b4c900ab5f09e08425b6c0bd2ad54acaa9874b5080f696b8" },
			{ "IgnoredPropertyChangesAreNotUndone/udmf", "ad58d42475fbf5547003d779682cdab4db5a179ec1bec76061f3de56feb11273" },
			{ "IgnoredPropertyChangesAreNotUndone/doom", "e76764ad2418eba2c7e994235fbe7cd1d448daf4adec8bce7288680378f7ce3a" },
		};

		// Each scenario by name, so it can run again on another rig (a mapper in a session)
		internal static readonly Dictionary<string, Action<UndoRig>> Scenarios = new Dictionary<string, Action<UndoRig>>(StringComparer.Ordinal)
		{
			{ "PropertyChanges", PropertyChangesIn },
			{ "ThingCreatedAndDeleted", ThingCreatedAndDeletedIn },
			{ "RoomsDrawn", RoomsDrawnIn },
			{ "LinesDeletedWithTheirSides", LinesDeletedWithTheirSidesIn },
			{ "LinesSplit", LinesSplitIn },
			{ "VerticesMerged", VerticesMergedIn },
			{ "SectorsJoined", SectorsJoinedIn },
			{ "LinesFlipped", LinesFlippedIn },
			{ "IndicesChanged", IndicesChangedIn },
			{ "GroupedEditsShareALevel", GroupedEditsShareALevelIn },
			{ "DiscardedBranchRestoredBothWays", DiscardedBranchRestoredBothWaysIn },
			{ "WithdrawLeavesNoLevelAndAnUnchangedMap", WithdrawLeavesNoLevelAndAnUnchangedMapIn },
			{ "CompoundRunEndedRolledBackAndEmpty", CompoundRunEndedRolledBackAndEmptyIn },
			{ "IgnoredPropertyChangesAreNotUndone", IgnoredPropertyChangesAreNotUndoneIn },
		};

		private static void Solo(string scenario, bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf)))
			{
				Scenarios[scenario](rig);
				CheckLevels(rig, scenario, udmf);
			}
		}

		internal static void CheckLevels(UndoRig rig, string scenario, bool udmf)
		{
			string key = scenario + (udmf ? "/udmf" : "/doom");
			string actual = rig.Finish();
			string? expected;
			Recorded.TryGetValue(key, out expected);
			if(expected != actual)
				Assert.Fail(key + ": the level streams changed. Hash " + actual + ", levels:\n" + string.Join("\n", rig.Levels));
		}

		private static string Stacks(string[] names, int applied, int undone)
		{
			List<string> undo = new List<string>(), redo = new List<string>();
			for(int i = applied - 1; i >= 0; i--) undo.Add(names[i]);
			for(int i = applied; i < applied + undone; i++) redo.Add(names[i]);
			return "undo: " + (undo.Count == 0 ? "-" : string.Join(", ", undo)) + " | redo: " + (redo.Count == 0 ? "-" : string.Join(", ", redo)) + " | branch: -";
		}

		// Makes the edits, then undoes and redoes them one at a time and all at once
		private static void RoundTrip(UndoRig rig, params (string name, Action change)[] edits)
		{
			int n = edits.Length;
			string[] names = edits.Select(e => e.name).ToArray();
			List<string> maps = new List<string> { rig.Dump() };
			for(int i = 0; i < n; i++)
			{
				rig.Edit(names[i], edits[i].change);
				maps.Add(rig.Dump());
				Assert.True(maps[i] != maps[i + 1], names[i] + " changed nothing");
				Assert.Equal(Stacks(names, i + 1, 0), rig.Shape());
			}

			for(int k = n - 1; k >= 0; k--)
			{
				rig.UndoLevels(1);
				UndoTest.SameMap(maps[k], rig.Dump(), "undo of " + names[k]);
				Assert.Equal(Stacks(names, k, n - k), rig.Shape());
				Assert.Equal("Action: " + names[k] + " undone.", rig.Host.Status.Last());
			}

			for(int k = 1; k <= n; k++)
			{
				rig.RedoLevels(1);
				UndoTest.SameMap(maps[k], rig.Dump(), "redo of " + names[k - 1]);
				Assert.Equal(Stacks(names, k, n - k), rig.Shape());
				Assert.Equal("Action: " + names[k - 1] + " redone.", rig.Host.Status.Last());
			}

			if(n < 2) return;
			rig.UndoLevels(n);
			UndoTest.SameMap(maps[0], rig.Dump(), "undo of all " + n);
			Assert.Equal(Stacks(names, 0, n), rig.Shape());
			Assert.Equal("Action: Undone " + n + " changes.", rig.Host.Status.Last());

			rig.RedoLevels(n);
			UndoTest.SameMap(maps[n], rig.Dump(), "redo of all " + n);
			Assert.Equal(Stacks(names, n, 0), rig.Shape());
			Assert.Equal("Action: Redone " + n + " changes.", rig.Host.Status.Last());
		}

		private static Vertex At(UndoRig rig, double x, double y) { return CollabToolSpikeTests.At(rig.Map, x, y); }

		private static Linedef Between(UndoRig rig, double x0, double y0, double x1, double y1)
		{
			return CollabToolSpikeTests.Between(rig.Map, x0, y0, x1, y1);
		}

		private static void Draw(params double[] xy) { Assert.True(Tools.DrawLines(CollabToolSpikeTests.Points(xy))); }

		private static void InsertThing(UndoRig rig, int type, double x, double y)
		{
			Thing t = rig.Map.CreateThing();
			t.Update(type, x, y, 0, 90, 0, 0, 1.0, 1.0, new Dictionary<string, bool>(StringComparer.Ordinal) { { rig.Peer.Udmf ? "skill2" : "2", true } },
				0, 0, 0, new int[Thing.NUM_ARGS]);
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void PropertyChanges(bool udmf) { Solo("PropertyChanges", udmf); }

		private static void PropertyChangesIn(UndoRig rig)
		{
			RoundTrip(rig,
				("Raise floor", () => { Sector s = rig.Map.Sectors.First(); s.FloorHeight += 16; s.Brightness = 200; }),
				("Move thing", () => rig.Map.Things.First().Move(new Vector3D(40, 48, 8))),
				("Edit line", () => { Linedef l = Between(rig, 128, 0, 128, 128); l.Action = 80; l.Tag = 5; l.Front.SetTextureHigh("BRICK1"); }),
				("Move vertex", () => At(rig, 0, 0).Move(new Vector2D(-8, -8))),
				("Custom field", () =>
				{
					Sector s = rig.Map.Sectors.Last();
					s.Fields.BeforeFieldsChange();
					s.Fields["comment"] = new UniValue(UniversalType.String, "hello");
				}));
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void ThingCreatedAndDeleted(bool udmf) { Solo("ThingCreatedAndDeleted", udmf); }

		private static void ThingCreatedAndDeletedIn(UndoRig rig)
		{
			// Deleting the second thing moves the last one into its place, which undo has to put back
			RoundTrip(rig,
				("Insert thing", () => InsertThing(rig, 2035, 200, 200)),
				("Delete thing", () => rig.Map.Things.ElementAt(1).Dispose()),
				("Delete inserted thing", () => rig.Map.Things.Single(t => t.Type == 2035).Dispose()));
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void RoomsDrawn(bool udmf) { Solo("RoomsDrawn", udmf); }

		private static void RoomsDrawnIn(UndoRig rig)
		{
			RoundTrip(rig,
				("Draw room in the void", () => Draw(512, 0, 640, 0, 640, 128, 512, 128, 512, 0)),
				("Draw room in a sector", () => Draw(32, 32, 96, 32, 96, 96, 32, 96, 32, 32)),
				("Draw across a wall", () => Draw(0, 192, 256, 192)));
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void LinesDeletedWithTheirSides(bool udmf) { Solo("LinesDeletedWithTheirSides", udmf); }

		private static void LinesDeletedWithTheirSidesIn(UndoRig rig)
		{
			RoundTrip(rig,
				("Delete shared wall", () => Between(rig, 128, 0, 128, 128).Dispose()),
				("Delete outer wall", () => Between(rig, 0, 128, 0, 256).Dispose()));
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void LinesSplit(bool udmf) { Solo("LinesSplit", udmf); }

		private static void LinesSplitIn(UndoRig rig)
		{
			RoundTrip(rig,
				("Split wall", () =>
				{
					Vertex middle = rig.Map.CreateVertex(new Vector2D(128, 64));
					Assert.NotNull(Between(rig, 128, 0, 128, 128).Split(middle));
				}),
				("Split under a vertex", () =>
				{
					Vertex middle = rig.Map.CreateVertex(new Vector2D(256, 192));
					Assert.True(MapSet.SplitLinesByVertices(new List<Linedef>(rig.Map.Linedefs), new List<Vertex> { middle }, 0.01f, null));
				}));
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void VerticesMerged(bool udmf) { Solo("VerticesMerged", udmf); }

		private static void VerticesMergedIn(UndoRig rig)
		{
			RoundTrip(rig,
				("Join vertices", () => At(rig, 384, 256).Join(At(rig, 384, 128))),
				("Move and stitch", () =>
				{
					Vertex moved = At(rig, 0, 256);
					rig.Map.ClearAllMarks(false);
					moved.Marked = true;
					moved.Move(new Vector2D(0, 128));
					rig.Map.Update(true, false);
					Assert.True(rig.Map.StitchGeometry(MergeGeometryMode.CLASSIC));
				}));
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void SectorsJoined(bool udmf) { Solo("SectorsJoined", udmf); }

		private static void SectorsJoinedIn(UndoRig rig)
		{
			// Picked before the edits: the first join moves the last sector into the first one's place, and only outside a session
			Sector first = rig.Map.Sectors.First(), second = rig.Map.Sectors.ElementAt(1);
			Sector last = rig.Map.Sectors.Last(), beforelast = rig.Map.Sectors.ElementAt(rig.Map.Sectors.Count - 2);
			RoundTrip(rig,
				("Join sectors", () => first.Join(second)),
				("Join more sectors", () => beforelast.Join(last)));
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void LinesFlipped(bool udmf) { Solo("LinesFlipped", udmf); }

		private static void LinesFlippedIn(UndoRig rig)
		{
			RoundTrip(rig,
				("Flip line", () => { Linedef l = Between(rig, 128, 0, 128, 128); l.FlipVertices(); l.FlipSidedefs(); }),
				("Flip sector lines", () => Tools.FlipSectorLinedefs(new List<Sector> { rig.Map.Sectors.First() }, false)));
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void IndicesChanged(bool udmf) { Solo("IndicesChanged", udmf); }

		private static void IndicesChangedIn(UndoRig rig)
		{
			RoundTrip(rig,
				("Reorder line", () => Between(rig, 128, 0, 128, 128).ChangeIndex(0)),
				("Reorder the rest", () =>
				{
					rig.Map.Things.Last().ChangeIndex(0);
					rig.Map.Sectors.Last().ChangeIndex(1);
					At(rig, 384, 256).ChangeIndex(2);
				}));
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void GroupedEditsShareALevel(bool udmf) { Solo("GroupedEditsShareALevel", udmf); }

		private static void GroupedEditsShareALevelIn(UndoRig rig)
		{
			Sector s = rig.Map.Sectors.First();
			string start = rig.Dump();
			Assert.True(rig.EditGrouped("Raise floor", 7, 1, () => s.FloorHeight += 8) > 0);
			Assert.Equal(-1, rig.EditGrouped("Raise floor", 7, 1, () => s.FloorHeight += 8));
			string raised = rig.Dump();
			Assert.Equal("undo: Raise floor | redo: - | branch: -", rig.Shape());

			// Another tag, then another group, each start a level
			Assert.True(rig.EditGrouped("Raise floor", 7, 2, () => s.FloorHeight += 8) > 0);
			string raisedagain = rig.Dump();
			Assert.True(rig.EditGrouped("Lower ceiling", 8, 2, () => s.CeilHeight -= 8) > 0);
			string lowered = rig.Dump();
			Assert.Equal("undo: Lower ceiling, Raise floor, Raise floor | redo: - | branch: -", rig.Shape());

			rig.UndoLevels(1);
			UndoTest.SameMap(raisedagain, rig.Dump(), "undo of the ceiling");
			rig.UndoLevels(1);
			UndoTest.SameMap(raised, rig.Dump(), "undo of the third raise");
			rig.UndoLevels(1);
			UndoTest.SameMap(start, rig.Dump(), "undo of the grouped raises");
			Assert.Equal("undo: - | redo: Raise floor, Raise floor, Lower ceiling | branch: -", rig.Shape());
			rig.RedoLevels(3);
			UndoTest.SameMap(lowered, rig.Dump(), "redo of all three");

			// An undo ends the group, so the same group and tag start a level again
			Assert.True(rig.EditGrouped("Lower ceiling", 8, 2, () => s.CeilHeight -= 8) > 0);
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void DiscardedBranchRestoredBothWays(bool udmf) { Solo("DiscardedBranchRestoredBothWays", udmf); }

		private static void DiscardedBranchRestoredBothWaysIn(UndoRig rig)
		{
			Sector s = rig.Map.Sectors.First();
			rig.Edit("A", () => s.FloorHeight += 8);
			string a = rig.Dump();
			rig.Edit("B", () => InsertThing(rig, 2035, 200, 200));
			rig.Edit("C", () => Between(rig, 128, 0, 128, 128).Dispose());
			string abc = rig.Dump();

			rig.UndoLevels(2);
			UndoTest.SameMap(a, rig.Dump(), "undo of C and B");
			Assert.Equal("undo: A | redo: B, C | branch: -", rig.Shape());

			rig.Edit("D", () => At(rig, 0, 0).Move(new Vector2D(-16, 0)));
			string ad = rig.Dump();
			Assert.Equal("undo: D, A | redo: - | branch: B, C", rig.Shape());
			Assert.Contains("Info: 2 undone changes kept: Edit > Restore Discarded Changes.", rig.Host.Status);

			rig.RestoreBranch();
			UndoTest.SameMap(abc, rig.Dump(), "first restore");
			Assert.Equal("undo: C, B, A | redo: - | branch: D", rig.Shape());
			Assert.Equal("Action: Restored 2 changes. Restore again to switch back.", rig.Host.Status.Last());

			rig.RestoreBranch();
			UndoTest.SameMap(ad, rig.Dump(), "second restore");
			Assert.Equal("undo: D, A | redo: - | branch: B, C", rig.Shape());
			Assert.Equal("Action: Restored 1 changes. Restore again to switch back.", rig.Host.Status.Last());

			// An undo below the swap keeps the other branch restorable
			rig.UndoLevels(1);
			UndoTest.SameMap(a, rig.Dump(), "undo of D");
			Assert.Equal("undo: A | redo: D | branch: B, C", rig.Shape());
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void WithdrawLeavesNoLevelAndAnUnchangedMap(bool udmf) { Solo("WithdrawLeavesNoLevelAndAnUnchangedMap", udmf); }

		private static void WithdrawLeavesNoLevelAndAnUnchangedMapIn(UndoRig rig)
		{
			string start = rig.Dump();
			Vertex corner = At(rig, 0, 0);
			Thing first = rig.Map.Things.First();
			corner.Selected = true;
			first.Selected = true;

			// Building the start map marked it changed; a map as loaded is not
			CollabTest.Set(rig.Peer.Manager, "changed", false);

			rig.Edit("Insert thing", () => { InsertThing(rig, 2035, 200, 200); corner.Move(new Vector2D(-8, -8)); });
			Assert.True(rig.Peer.Manager.MapDataChanged);
			rig.Withdraw();
			UndoTest.SameMap(start, rig.Dump(), "withdraw of the first level");
			Assert.Equal("undo: - | redo: - | branch: -", rig.Shape());
			Assert.Equal(1, rig.Host.Withdrawn);

			// The map was unchanged when the level was made, so it is unchanged again
			Assert.False(rig.Peer.Manager.MapDataChanged);

			// The selection the level was made on is back, on the elements at the same indices
			Assert.Equal(new[] { 0 }, rig.Map.Vertices.Where(v => v.Selected).Select(v => v.Index).ToArray());
			Assert.Equal(new[] { 0 }, rig.Map.Things.Where(t => t.Selected).Select(t => t.Index).ToArray());

			rig.Edit("Kept", () => rig.Map.Sectors.First().FloorHeight += 8);
			string kept = rig.Dump();
			rig.Edit("Cancelled", () => Between(rig, 128, 0, 128, 128).Dispose());
			rig.Withdraw();
			UndoTest.SameMap(kept, rig.Dump(), "withdraw above a kept level");
			Assert.Equal("undo: Kept | redo: - | branch: -", rig.Shape());
			Assert.True(rig.Peer.Manager.MapDataChanged);
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void CompoundRunEndedRolledBackAndEmpty(bool udmf) { Solo("CompoundRunEndedRolledBackAndEmpty", udmf); }

		private static void CompoundRunEndedRolledBackAndEmptyIn(UndoRig rig)
		{
			Sector s = rig.Map.Sectors.First();
			rig.Edit("A", () => s.FloorHeight += 8);
			string a = rig.Dump();

			rig.Do(() =>
			{
				Assert.True(rig.Undo.BeginCompound("Macro") > 0);
				Assert.Equal(-1, rig.Undo.CreateUndo("Step 1"));
				InsertThing(rig, 2035, 200, 200);
				Assert.Equal(-1, rig.Undo.CreateUndo("Step 2"));
				Between(rig, 128, 0, 128, 128).Dispose();
				rig.Undo.EndCompound();
			});
			string macro = rig.Dump();
			Assert.Equal("undo: Macro, A | redo: - | branch: -", rig.Shape());

			rig.UndoLevels(1);
			UndoTest.SameMap(a, rig.Dump(), "undo of the run");
			Assert.Equal("undo: A | redo: Macro | branch: -", rig.Shape());

			// A run that records nothing leaves the redo level alone
			rig.Do(() =>
			{
				rig.Undo.BeginCompound("Empty");
				rig.Undo.EndCompound();
			});
			Assert.Equal("undo: A | redo: Macro | branch: -", rig.Shape());
			rig.RedoLevels(1);
			UndoTest.SameMap(macro, rig.Dump(), "redo of the run");

			rig.Do(() =>
			{
				rig.Undo.BeginCompound("Rolled back");
				rig.Undo.CreateUndo("Step 1");
				At(rig, 0, 0).Move(new Vector2D(-16, 0));
				rig.Undo.CreateUndo("Step 2");
				s.CeilHeight -= 8;
				Assert.True(rig.Undo.RollbackCompound());
			});
			UndoTest.SameMap(macro, rig.Dump(), "rollback of a run");
			Assert.Equal("undo: Macro, A | redo: - | branch: -", rig.Shape());

			rig.UndoLevels(2);
			Assert.Equal("undo: - | redo: A, Macro | branch: -", rig.Shape());
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void IgnoredPropertyChangesAreNotUndone(bool udmf) { Solo("IgnoredPropertyChangesAreNotUndone", udmf); }

		private static void IgnoredPropertyChangesAreNotUndoneIn(UndoRig rig)
		{
			Sector first = rig.Map.Sectors.First(), last = rig.Map.Sectors.Last();
			int firstlight = first.Brightness;
			rig.Edit("Light", () =>
			{
				first.Brightness = 96;
				rig.Undo.IgnorePropChanges = true;
				last.Brightness = 64;
				rig.Undo.IgnorePropChanges = false;
				rig.Map.Things.First().Move(new Vector3D(40, 48, 8));
			});
			string edited = rig.Dump();

			rig.UndoLevels(1);
			Assert.Equal(firstlight, first.Brightness);
			Assert.Equal(64, last.Brightness);
			Assert.NotEqual(new Vector3D(40, 48, 8), rig.Map.Things.First().Position);
			rig.RedoLevels(1);
			UndoTest.SameMap(edited, rig.Dump(), "redo");
		}
	}
}
