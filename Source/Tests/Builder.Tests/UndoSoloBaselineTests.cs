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
			{ "PropertyChanges/udmf", "0c52294586b80831afe707a8862d5f6a45e1e458d7594d24f614c30e1723ffed" },
			{ "PropertyChanges/doom", "a59c89290c30a06cb9d6b963e3f5e841f517051bbc14fa2040c2bd3d3d2bce3c" },
			{ "ThingCreatedAndDeleted/udmf", "d8a92acf5a7d9563c5c930afb5880dd07a16b452b0cdc1ce0878435a4cc18413" },
			{ "ThingCreatedAndDeleted/doom", "8b2bf45c5b2b2ea4482abe76d9b3a527755efc37f11bfcbf6ff3288ce6b84263" },
			{ "RoomsDrawn/udmf", "408ef9c16b42ed82e242d9ac7e02e154b5ffb7d620220b3ec9e4693ef49d452c" },
			{ "RoomsDrawn/doom", "eb9434035ec1e0475160225f81710fa5e9dbbc918e083dd4f6cff8d79b07e35e" },
			{ "LinesDeletedWithTheirSides/udmf", "d7d3144a789460ef0690cac4774ae0b88eec7498d57b6ffe139c630795824213" },
			{ "LinesDeletedWithTheirSides/doom", "6b17d5765ae500a982fb01f2dd840c1767314d44caf6668e178b151ff6e96833" },
			{ "LinesSplit/udmf", "19d2622c5dd4af4f89ceb3615d6cab875653c9b72f66d9abc55984f82b532d46" },
			{ "LinesSplit/doom", "fd1bdff1a17498eaa1e13f7d3aacc4b054827f432b5e211c93f25d14c06c6f02" },
			{ "VerticesMerged/udmf", "fd096639a28ec2157d6b552e0075cc7f8b3971022f9222beae3bdf24a8ed53f8" },
			{ "VerticesMerged/doom", "c56317a7717732144bb7a8fd2aa718abd89615efd4e26e48751a4ec431401783" },
			{ "SectorsJoined/udmf", "034ece6d55be85f4be4f38ed02edd3909c3e3b8c637690926042e5a1979a1f4c" },
			{ "SectorsJoined/doom", "034ece6d55be85f4be4f38ed02edd3909c3e3b8c637690926042e5a1979a1f4c" },
			{ "LinesFlipped/udmf", "fa7693d40c5c6743e5990fc5757b8c1036537905ab4886705b25a20f5581cea8" },
			{ "LinesFlipped/doom", "fa7693d40c5c6743e5990fc5757b8c1036537905ab4886705b25a20f5581cea8" },
			{ "IndicesChanged/udmf", "db6e8f81f1fc81abbb34b1a300209f37558c5ed7686382b06962bf3f2ec0fdb4" },
			{ "IndicesChanged/doom", "db6e8f81f1fc81abbb34b1a300209f37558c5ed7686382b06962bf3f2ec0fdb4" },
			{ "GroupedEditsShareALevel/udmf", "e3540b4c2546a63a4cd8be0593c6311d7f4cf261da73b7c9f78140b2c1eb740d" },
			{ "GroupedEditsShareALevel/doom", "e3540b4c2546a63a4cd8be0593c6311d7f4cf261da73b7c9f78140b2c1eb740d" },
			{ "DiscardedBranchRestoredBothWays/udmf", "28611dc396b5f02442642553d0ea78e4f41000f972ac90187fae2593abe142c2" },
			{ "DiscardedBranchRestoredBothWays/doom", "d3f757f6440f596f81d3e1b2e025eb4066948b17cf21658a13c87a144e2f7b89" },
			{ "WithdrawLeavesNoLevelAndAnUnchangedMap/udmf", "3c3b6dc432ea1ff6f145048825c94535249227f989a34bb7a8b43d36d7a955f6" },
			{ "WithdrawLeavesNoLevelAndAnUnchangedMap/doom", "3c3b6dc432ea1ff6f145048825c94535249227f989a34bb7a8b43d36d7a955f6" },
			{ "CompoundRunEndedRolledBackAndEmpty/udmf", "b965756e7a80a6f0106984b1c598c38ac51f16165d5d04059b907a644aced749" },
			{ "CompoundRunEndedRolledBackAndEmpty/doom", "04176e7b4f3b117b376731dc7b4a036c21d62d342fa6e6b897c48c9b1ff16e51" },
			{ "IgnoredPropertyChangesAreNotUndone/udmf", "d64e4744fbb181027e629f1c77955f7e8ce45c5ca439122444089246628809d4" },
			{ "IgnoredPropertyChangesAreNotUndone/doom", "c1ea32c90e9b2d5a5b83f31ecfa7ec9ce739f7be59039fddbc2e8fac1718f6e6" },
		};

		private static void CheckLevels(UndoRig rig, string scenario, bool udmf)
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
		public void PropertyChanges(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf)))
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
				CheckLevels(rig, "PropertyChanges", udmf);
			}
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void ThingCreatedAndDeleted(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf)))
			{
				// Deleting the second thing moves the last one into its place, which undo has to put back
				RoundTrip(rig,
					("Insert thing", () => InsertThing(rig, 2035, 200, 200)),
					("Delete thing", () => rig.Map.Things.ElementAt(1).Dispose()),
					("Delete inserted thing", () => rig.Map.Things.Single(t => t.Type == 2035).Dispose()));
				CheckLevels(rig, "ThingCreatedAndDeleted", udmf);
			}
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void RoomsDrawn(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf)))
			{
				RoundTrip(rig,
					("Draw room in the void", () => Draw(512, 0, 640, 0, 640, 128, 512, 128, 512, 0)),
					("Draw room in a sector", () => Draw(32, 32, 96, 32, 96, 96, 32, 96, 32, 32)),
					("Draw across a wall", () => Draw(0, 192, 256, 192)));
				CheckLevels(rig, "RoomsDrawn", udmf);
			}
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void LinesDeletedWithTheirSides(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf)))
			{
				RoundTrip(rig,
					("Delete shared wall", () => Between(rig, 128, 0, 128, 128).Dispose()),
					("Delete outer wall", () => Between(rig, 0, 128, 0, 256).Dispose()));
				CheckLevels(rig, "LinesDeletedWithTheirSides", udmf);
			}
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void LinesSplit(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf)))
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
				CheckLevels(rig, "LinesSplit", udmf);
			}
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void VerticesMerged(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf)))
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
				CheckLevels(rig, "VerticesMerged", udmf);
			}
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void SectorsJoined(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf)))
			{
				RoundTrip(rig,
					("Join sectors", () => rig.Map.Sectors.First().Join(rig.Map.Sectors.ElementAt(1))),
					("Join more sectors", () => rig.Map.Sectors.Last().Join(rig.Map.Sectors.First())));
				CheckLevels(rig, "SectorsJoined", udmf);
			}
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void LinesFlipped(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf)))
			{
				RoundTrip(rig,
					("Flip line", () => { Linedef l = Between(rig, 128, 0, 128, 128); l.FlipVertices(); l.FlipSidedefs(); }),
					("Flip sector lines", () => Tools.FlipSectorLinedefs(new List<Sector> { rig.Map.Sectors.First() }, false)));
				CheckLevels(rig, "LinesFlipped", udmf);
			}
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void IndicesChanged(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf)))
			{
				RoundTrip(rig,
					("Reorder line", () => Between(rig, 128, 0, 128, 128).ChangeIndex(0)),
					("Reorder the rest", () =>
					{
						rig.Map.Things.Last().ChangeIndex(0);
						rig.Map.Sectors.Last().ChangeIndex(1);
						At(rig, 384, 256).ChangeIndex(2);
					}));
				CheckLevels(rig, "IndicesChanged", udmf);
			}
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void GroupedEditsShareALevel(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf)))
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
				CheckLevels(rig, "GroupedEditsShareALevel", udmf);
			}
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void DiscardedBranchRestoredBothWays(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf)))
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

				// An edit made on the restored branch keeps the other one restorable
				rig.UndoLevels(1);
				UndoTest.SameMap(a, rig.Dump(), "undo of D");
				CheckLevels(rig, "DiscardedBranchRestoredBothWays", udmf);
			}
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void WithdrawLeavesNoLevelAndAnUnchangedMap(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf)))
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
				CheckLevels(rig, "WithdrawLeavesNoLevelAndAnUnchangedMap", udmf);
			}
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void CompoundRunEndedRolledBackAndEmpty(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf)))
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
				CheckLevels(rig, "CompoundRunEndedRolledBackAndEmpty", udmf);
			}
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void IgnoredPropertyChangesAreNotUndone(bool udmf)
		{
			using(UndoRig rig = new UndoRig(UndoTest.Format(udmf)))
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
				CheckLevels(rig, "IgnoredPropertyChangesAreNotUndone", udmf);
			}
		}
	}
}
