using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Builder.Tests
{
	// Swaps General.map, so it must not run beside other tests that do
	[Collection("GeneralStatics")]
	public class MoverTravelTests
	{
		private sealed class FakeMap : IDisposable
		{
			private readonly object previousmap;

			public FakeMap()
			{
				FieldInfo field = typeof(General).GetField("map", BindingFlags.NonPublic | BindingFlags.Static)!;
				previousmap = field.GetValue(null);
				var map = (MapManager)RuntimeHelpers.GetUninitializedObject(typeof(MapManager));
				GC.SuppressFinalize(map);
				var io = RuntimeHelpers.GetUninitializedObject(typeof(UniversalMapSetIO));
				typeof(MapManager).GetField("io", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(map, io);
				typeof(MapManager).GetField("maploading", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(map, true);
				field.SetValue(null, map);
			}

			public void Dispose()
			{
				typeof(General).GetField("map", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, previousmap);
			}
		}

		private static void SetField(object o, string name, object value)
		{
			o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(o, value);
		}

		// Sectors side by side along x, each 64 wide; Shared[i] is the two-sided line between S[i] (back) and S[i+1] (front)
		private sealed class Row
		{
			public readonly MapSet Map = new MapSet();
			public readonly List<Sector> S = new List<Sector>();
			public readonly List<Linedef> Shared = new List<Linedef>();
			public readonly List<Linedef> Walls = new List<Linedef>();

			public Row(params (int floor, int ceil)[] heights)
			{
				int n = heights.Length;
				foreach((int f, int c) in heights)
				{
					Sector s = Map.CreateSector();
					SetField(s, "floorheight", f);
					SetField(s, "ceilheight", c);
					S.Add(s);
				}
				Vertex[] bottom = new Vertex[n + 1], top = new Vertex[n + 1];
				for(int i = 0; i <= n; i++)
				{
					bottom[i] = Map.CreateVertex(new Vector2D(64 * i, 0));
					top[i] = Map.CreateVertex(new Vector2D(64 * i, 64));
				}
				for(int i = 0; i < n; i++)
				{
					Walls.Add(Line(bottom[i], bottom[i + 1], S[i], null));
					Walls.Add(Line(top[i + 1], top[i], S[i], null));
				}
				Walls.Add(Line(top[0], bottom[0], S[0], null));
				Walls.Add(Line(bottom[n], top[n], S[n - 1], null));
				for(int i = 0; i < n - 1; i++) Shared.Add(Line(bottom[i + 1], top[i + 1], S[i + 1], S[i]));
			}

			private Linedef Line(Vertex a, Vertex b, Sector front, Sector? back)
			{
				Linedef l = Map.CreateLinedef(a, b);
				Map.CreateSidedef(l, true, front);
				if(back != null) Map.CreateSidedef(l, false, back);
				return l;
			}

			// The side of S[i] that faces S[j] across their shared line
			public Sidedef Side(int i, int j)
			{
				Linedef l = Shared[Math.Min(i, j)];
				return l.Front.Sector == S[i] ? l.Front : l.Back;
			}

			public void Act(Linedef l, int action, params int[] args)
			{
				SetField(l, "action", action);
				for(int i = 0; i < args.Length; i++) l.Args[i] = args[i];
			}
		}

		private static readonly MoverEnvironment plain = new MoverEnvironment();

		// Args-format classify over a fixed id table, as the check does with the game configuration
		private static Func<int, int[], MoverAction?> ById(Dictionary<int, string> ids)
		{
			return (action, args) => ids.TryGetValue(action, out string? id)
				? MoverClassifier.Classify(new MoverActionInfo { Id = id }, action, args, true) : null;
		}

		private static readonly Func<int, int[], MoverAction?> hexen = ById(new Dictionary<int, string>
		{
			{ 12, "Door_Raise" }, { 11, "Door_Open" }, { 10, "Door_Close" }, { 62, "Plat_DownWaitUpStay" },
			{ 206, "Plat_DownWaitUpStayLip" }, { 65, "Plat_UpByValue" }, { 64, "Plat_DownByValue" },
			{ 60, "Plat_PerpetualRaise" }, { 61, "Plat_Stop" }, { 203, "Generic_Lift" }, { 202, "Generic_Door" },
		});

		private static RevealedPart Parts(Row r, Dictionary<Sector, SectorTravel> t, int i, int j, MoverEnvironment? env = null)
		{
			return MoverTravel.Revealed(r.Side(i, j), t, env ?? plain).Parts;
		}

		[Fact]
		public void DoorDrawnClosedOnlyNeedsWhatIsRequiredAtRest()
		{
			using(new FakeMap())
			{
				Row r = new Row((0, 128), (0, 0), (0, 128));
				r.S[1].Tags[0] = 5;
				r.Act(r.Walls[0], 12, 5);
				var t = MoverTravel.Collect(r.Map, hexen, true);

				Assert.Equal(0, t[r.S[1]].CeilMin);
				Assert.Equal(124, t[r.S[1]].CeilMax);
				// The rooms' uppers show at rest already, so the check leaves them to Check missing textures
				Assert.Equal(RevealedPart.Upper, Parts(r, t, 0, 1));
				Assert.True(r.S[1].CeilHeight < r.S[0].CeilHeight);
				Assert.False(MoverTravel.ShouldReportRevealed(true, true, false, false));
				Assert.Equal(RevealedPart.None, Parts(r, t, 1, 0));
			}
		}

		[Fact]
		public void DoorDrawnOpenRevealsUpperOnBothNeighbours()
		{
			using(new FakeMap())
			{
				Row r = new Row((0, 128), (0, 128), (0, 128));
				r.S[1].Tags[0] = 5;
				r.Act(r.Walls[0], 12, 5);
				var t = MoverTravel.Collect(r.Map, hexen, true);

				Assert.True(t[r.S[1]].IsDoor);
				RevealedResult left = MoverTravel.Revealed(r.Side(0, 1), t, plain);
				Assert.Equal(RevealedPart.Upper, left.Parts);
				Assert.Same(r.S[1], left.UpperCause);
				Assert.Equal(RevealedPart.Upper, Parts(r, t, 2, 1));
				Assert.Equal(RevealedPart.None, Parts(r, t, 1, 0));
			}
		}

		[Fact]
		public void DoorOpenStayDrawnClosedNeverCloses()
		{
			using(new FakeMap())
			{
				Row r = new Row((0, 128), (0, 16), (0, 128));
				r.S[1].Tags[0] = 5;
				r.Act(r.Walls[0], 11, 5);
				var t = MoverTravel.Collect(r.Map, hexen, true);
				Assert.Equal(16, t[r.S[1]].CeilMin);
				Assert.Equal(124, t[r.S[1]].CeilMax);
			}
		}

		[Fact]
		public void ManualDoomDoorMovesTheBackSector()
		{
			using(new FakeMap())
			{
				Row r = new Row((0, 128), (0, 128), (0, 128));
				r.Act(r.Shared[0], 1);
				Func<int, int[], MoverAction?> doom = (action, args) => MoverClassifier.Classify(
					new MoverActionInfo { Category = "door", Prefix = "DR", Title = "Door Open Wait Close (also monsters)" }, action, args, false);
				var t = MoverTravel.Collect(r.Map, doom, false);

				// Shared[0]'s back is S[0]
				Assert.Single(t);
				Assert.True(t.ContainsKey(r.S[0]));
			}
		}

		[Fact]
		public void DoomFormatTagZeroIsSkipped()
		{
			using(new FakeMap())
			{
				Row r = new Row((0, 128), (0, 128));
				r.Act(r.Shared[0], 88);
				Func<int, int[], MoverAction?> doom = (action, args) => MoverClassifier.Classify(
					new MoverActionInfo { Category = "lift", Prefix = "WR", Title = "Lift Lower Wait Raise" }, action, args, false);
				Assert.Empty(MoverTravel.Collect(r.Map, doom, false));
			}
		}

		[Fact]
		public void ArgsFormatTagZeroUsesBackSectorButThingsAreSkipped()
		{
			using(new FakeMap())
			{
				Row r = new Row((0, 128), (0, 128), (0, 128));
				r.Act(r.Shared[1], 12, 0);
				Thing th = r.Map.CreateThing();
				SetField(th, "action", 62);
				var t = MoverTravel.Collect(r.Map, hexen, true);
				Assert.Single(t);
				Assert.True(t.ContainsKey(r.S[1]));
			}
		}

		[Fact]
		public void ThingActionsMoveTaggedSectorsInArgsFormat()
		{
			using(new FakeMap())
			{
				Row r = new Row((0, 128), (64, 128));
				r.S[1].Tags[0] = 3;
				Thing th = r.Map.CreateThing();
				SetField(th, "action", 62);
				th.Args[0] = 3;
				var t = MoverTravel.Collect(r.Map, hexen, true);
				Assert.Equal(8, t[r.S[1]].FloorMin); // Plat_DownWaitUpStay stops 8 above the lowest floor
				Assert.Empty(MoverTravel.Collect(r.Map, hexen, false));
			}
		}

		[Fact]
		public void LiftToLowestNeighbourRevealsItsOwnLowerOnHigherNeighbours()
		{
			using(new FakeMap())
			{
				Row r = new Row((0, 128), (64, 128), (32, 128));
				r.S[1].Tags[0] = 7;
				r.Act(r.Walls[0], 203, 7, 16, 8, 1); // Generic_Lift down-wait-up, lip 0
				var t = MoverTravel.Collect(r.Map, hexen, true);

				Assert.Equal(0, t[r.S[1]].FloorMin);
				Assert.Equal(64, t[r.S[1]].FloorMax);
				RevealedResult toward = MoverTravel.Revealed(r.Side(1, 2), t, plain);
				Assert.Equal(RevealedPart.Lower, toward.Parts);
				Assert.Same(r.S[1], toward.LowerCause);
				Assert.Equal(RevealedPart.None, Parts(r, t, 1, 0));
			}
		}

		[Fact]
		public void LipKeepsTheLiftAboveTheLowestFloor()
		{
			using(new FakeMap())
			{
				Row r = new Row((0, 128), (64, 192));
				r.S[1].Tags[0] = 7;
				r.Act(r.Walls[0], 206, 7, 16, 8, 24);
				Assert.Equal(24, MoverTravel.Collect(r.Map, hexen, true)[r.S[1]].FloorMin);
			}
		}

		[Fact]
		public void ByValuePlatformRevealsTheNeighbourLower()
		{
			using(new FakeMap())
			{
				Row r = new Row((0, 128), (0, 128));
				r.S[1].Tags[0] = 2;
				r.Act(r.Walls[0], 65, 2, 16, 8, 3);
				var t = MoverTravel.Collect(r.Map, hexen, true);

				Assert.Equal(24, t[r.S[1]].FloorMax);
				RevealedResult room = MoverTravel.Revealed(r.Side(0, 1), t, plain);
				Assert.Equal(RevealedPart.Lower, room.Parts);
				Assert.Same(r.S[1], room.LowerCause);
			}
		}

		[Fact]
		public void PerpetualPlatformSpansLowestToHighestNeighbour()
		{
			using(new FakeMap())
			{
				Row r = new Row((0, 128), (32, 128), (64, 128));
				r.S[1].Tags[0] = 4;
				r.Act(r.Walls[0], 60, 4);
				var t = MoverTravel.Collect(r.Map, hexen, true);
				Assert.Equal(8, t[r.S[1]].FloorMin);
				Assert.Equal(64, t[r.S[1]].FloorMax);
			}
		}

		[Fact]
		public void TwoActionsGiveTheUnion()
		{
			using(new FakeMap())
			{
				Row r = new Row((0, 128), (32, 128));
				r.S[1].Tags[0] = 4;
				r.Act(r.Walls[0], 64, 4, 8, 8, 2);
				r.Act(r.Walls[1], 65, 4, 8, 8, 3);
				var t = MoverTravel.Collect(r.Map, hexen, true);
				Assert.Equal(16, t[r.S[1]].FloorMin);
				Assert.Equal(56, t[r.S[1]].FloorMax);
			}
		}

		[Fact]
		public void SectorsOnOneTagMoveTogether()
		{
			using(new FakeMap())
			{
				Row r = new Row((0, 128), (0, 128), (0, 128));
				r.S[0].Tags[0] = 5;
				r.S[1].Tags[0] = 5;
				r.Act(r.Walls[4], 65, 5, 8, 8, 4);
				var t = MoverTravel.Collect(r.Map, hexen, true);
				Assert.Equal(2, t.Count);
				Assert.Equal(RevealedPart.None, Parts(r, t, 0, 1));
				Assert.Equal(RevealedPart.None, Parts(r, t, 1, 0));
				Assert.Equal(RevealedPart.Lower, Parts(r, t, 2, 1));
			}
		}

		[Fact]
		public void OneSharedTagDoesNotHideAnotherTagsLift()
		{
			using(new FakeMap())
			{
				// S0 {5, 6} and S1 {6}: the lift on tag 5 moves S0 alone, the platform on tag 6 moves both
				Row r = new Row((0, 128), (0, 128), (0, 128));
				r.S[0].Tags[0] = 5;
				r.S[0].Tags.Add(6);
				r.S[1].Tags[0] = 6;
				r.Act(r.Walls[4], 65, 5, 8, 8, 4);
				r.Act(r.Walls[5], 65, 6, 8, 8, 2);
				var t = MoverTravel.Collect(r.Map, hexen, true);
				Assert.False(t[r.S[0]].MovesTogether(t[r.S[1]]));
				Assert.Equal(RevealedPart.Lower, Parts(r, t, 1, 0));
			}
		}

		[Fact]
		public void NonMoversAndUnknownActionsAddNoTravel()
		{
			using(new FakeMap())
			{
				Row r = new Row((0, 128), (0, 128));
				r.S[1].Tags[0] = 5;
				r.Act(r.Walls[0], 61, 5);
				r.Act(r.Walls[1], 999, 5);
				Assert.Empty(MoverTravel.Collect(r.Map, hexen, true));
			}
		}

		[Fact]
		public void SkyAndExcludedSectorsAreSkipped()
		{
			using(new FakeMap())
			{
				Row r = new Row((0, 128), (0, 128), (0, 128));
				r.S[1].Tags[0] = 5;
				r.Act(r.Walls[0], 12, 5);
				var t = MoverTravel.Collect(r.Map, hexen, true);

				MoverEnvironment sky = new MoverEnvironment { SkyCeiling = s => s == r.S[1] };
				Assert.Equal(RevealedPart.None, Parts(r, t, 0, 1, sky));
				MoverEnvironment sloped = new MoverEnvironment { Excluded = s => s == r.S[1] };
				Assert.Equal(RevealedPart.None, Parts(r, t, 0, 1, sloped));
				Assert.Empty(MoverTravel.DoorTracks(t, sloped, l => false));
			}
		}

		[Fact]
		public void GeneralizedDoorsAndLiftsDecodeTheirBits()
		{
			MoverAction? Gen(string title, int action) => MoverClassifier.Classify(new MoverActionInfo { GeneralizedTitle = title }, action, new int[5], false);

			MoverAction? openstaymanual = Gen("Door", 0x3C00 | 0x20 | 6);
			Assert.Equal(MoverMode.DoorOpen, openstaymanual!.Value.Mode);
			Assert.True(openstaymanual.Value.Manual);
			Assert.Equal(MoverMode.DoorCloseWaitOpen, Gen("Door", 0x3C00 | 0x40 | 1)!.Value.Mode);
			Assert.False(Gen("Door", 0x3C00 | 0x40 | 1)!.Value.Manual);
			Assert.Equal(MoverMode.DoorRaise, Gen("Locked Door", 0x3800)!.Value.Mode);
			Assert.Equal(MoverMode.LiftPerpetual, Gen("Lift", 0x3400 | 0x300)!.Value.Mode);
			Assert.Equal(MoverMode.LiftDownToNearest, Gen("Lift", 0x3400 | 0x100)!.Value.Mode);
			Assert.Null(Gen("Lift", 0x3400 | 0x200));
			Assert.Null(Gen("Floor", 0x6000));
		}

		[Fact]
		public void DoomFormatClassificationFollowsCategoryTitleAndNumber()
		{
			MoverAction? Doom(string cat, string prefix, string title, int action) => MoverClassifier.Classify(
				new MoverActionInfo { Category = cat, Prefix = prefix, Title = title }, action, new int[5], false);

			Assert.Equal(MoverMode.DoorClose, Doom("door", "W1", "Door Close Stay", 3)!.Value.Mode);
			Assert.Equal(MoverMode.DoorCloseWaitOpen, Doom("door", "W1", "Door Close Wait Open", 16)!.Value.Mode);
			Assert.Equal(MoverMode.DoorOpen, Doom("door", "D1", "Door Open Stay", 31)!.Value.Mode);
			Assert.True(Doom("door", "D1", "Door Open Stay", 31)!.Value.Manual);
			Assert.Equal(MoverMode.DoorRaise, Doom("door", "WR", "Door Open Wait Close", 90)!.Value.Mode);
			Assert.Null(Doom("door", "SR", "Door Open Split, floor down, ceiling up", 202));
			Assert.Equal(MoverMode.LiftDownWaitUp, Doom("lift", "WR", "Lift Lower Wait Raise", 88)!.Value.Mode);
			Assert.Equal(MoverMode.LiftUpNearest, Doom("lift", "SR", "Lift Raise, Wait, Lower", 155)!.Value.Mode);
			Assert.Equal(24, Doom("lift", "W1", "Lift Raise by 24 (changes texture)", 143)!.Value.Amount);
			Assert.Equal(MoverMode.NonMover, Doom("lift", "S1", "Lift Stop", 163)!.Value.Mode);
			Assert.Null(Doom("lift", "W1", "Lift Raise to Next Highest Floor (fast)", 227));
			Assert.Null(Doom("floor", "W1", "Floor Lower to Lowest Floor", 38));
		}

		[Fact]
		public void ArgsClassificationReadsModeArguments()
		{
			MoverAction? Id(string id, params int[] args) => MoverClassifier.Classify(new MoverActionInfo { Id = id }, 1, args, true);

			Assert.Equal(MoverMode.DoorOpen, Id("Door_LockedRaise", 5, 16, 0, 1)!.Value.Mode);
			Assert.Equal(MoverMode.DoorRaise, Id("Door_LockedRaise", 5, 16, 150, 1)!.Value.Mode);
			Assert.True(Id("Generic_Door", 5, 16, 128 | 1)!.Value.Manual);
			Assert.Null(Id("Generic_Door", 5, 16, 4));
			Assert.Equal(40, Id("Generic_Lift", 5, 16, 8, 0, 5)!.Value.Amount);
			Assert.Null(Id("Generic_Lift", 5, 16, 8, 3));
			Assert.Null(Id("Door_Animated", 5, 16, 150));
			Assert.Null(Id("Plat_ToggleCeiling", 5));
		}

		[Fact]
		public void DoorTrackAndFacePegging()
		{
			using(new FakeMap())
			{
				Row r = new Row((0, 128), (0, 0), (0, 128));
				r.S[1].Tags[0] = 5;
				r.Act(r.Walls[0], 12, 5);
				Linedef tracka = r.Walls[2], trackb = r.Walls[3];
				SetField(tracka.Front, "texnamemid", "DOORTRAK");
				SetField(trackb.Front, "texnamemid", "DOORTRAK");
				Sidedef face = r.Side(0, 1), plainface = r.Side(2, 1);
				SetField(face, "texnamehigh", "BIGDOOR1");
				SetField(plainface, "texnamehigh", "BIGDOOR1");
				var t = MoverTravel.Collect(r.Map, hexen, true);

				HashSet<Linedef> lowerunpegged = new HashSet<Linedef> { trackb };
				Assert.Equal(new[] { tracka }, MoverTravel.DoorTracks(t, plain, l => lowerunpegged.Contains(l)).ToArray());
				Assert.Equal(new[] { face }, MoverTravel.DoorFaces(t, plain, l => l == face.Line).ToArray());

				// A face textured like the wall beside it is a disguised door, unpegged on purpose
				SetField(r.Walls[0].Front, "texnamemid", "BIGDOOR1");
				Assert.Empty(MoverTravel.DoorFaces(t, plain, l => l == face.Line));
			}
		}

		[Fact]
		public void MonsterClosetWallsAreNotTracks()
		{
			using(new FakeMap())
			{
				Row r = new Row((0, 128), (0, 0));
				r.S[1].Tags[0] = 5;
				r.Act(r.Walls[0], 12, 5);
				SetField(r.Walls[2].Front, "texnamemid", "STARTAN1");
				var t = MoverTravel.Collect(r.Map, hexen, true);
				Assert.True(t[r.S[1]].IsDoor);
				Assert.Empty(MoverTravel.DoorTracks(t, plain, l => false));
			}
		}

		[Fact]
		public void NeighbourTextureTakesTheMostUsedThenTheOtherPart()
		{
			using(new FakeMap())
			{
				Row r = new Row((0, 128), (64, 128), (0, 128), (0, 128));
				Sidedef target = r.Side(1, 2);
				SetField(r.Side(1, 0), "texnamelow", "PLAT1");
				SetField(r.Side(0, 1), "texnamelow", "PLAT1");
				SetField(r.Side(2, 1), "texnamelow", "STEP1");
				Assert.Equal("PLAT1", MoverTravel.NeighbourTexture(target, SidedefPart.Lower, r.S[1]));

				Sidedef lone = r.Side(3, 2);
				SetField(lone, "texnamehigh", "BROWN1");
				Assert.Equal("BROWN1", MoverTravel.NeighbourTexture(lone, SidedefPart.Lower, r.S[3]));
				SetField(lone, "texnamehigh", "-");
				Assert.Null(MoverTravel.NeighbourTexture(lone, SidedefPart.Lower, r.S[3]));
			}
		}

		[Fact]
		public void ReportRuleSkipsEveryCaseAlreadyCovered()
		{
			Assert.True(MoverTravel.ShouldReportRevealed(true, false, false, false));
			Assert.False(MoverTravel.ShouldReportRevealed(false, false, false, false));
			Assert.False(MoverTravel.ShouldReportRevealed(true, true, false, false));
			Assert.False(MoverTravel.ShouldReportRevealed(true, false, true, false));
			Assert.False(MoverTravel.ShouldReportRevealed(true, false, false, true));
		}
	}
}
