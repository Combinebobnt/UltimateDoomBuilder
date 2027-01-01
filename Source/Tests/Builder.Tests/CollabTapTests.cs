using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;

namespace Builder.Tests
{
	// Each of the 20 hook sites puts its element on the session's touched list
	[Collection("GeneralStatics")]
	public class CollabTapTests
	{
		private sealed class Rig
		{
			public readonly SimStandIn Peer = new SimStandIn();
			public readonly ElementRegistry Registry;
			public readonly SessionTaps Taps;
			public MapSet Map { get { return Peer.Map; } }

			public Rig()
			{
				using(Peer.Enter()) SimMaps.Grid(Peer, 2, 1, 3);
				Registry = ElementRegistry.FromMap(Peer.Map, 5);
				Taps = new SessionTaps(Registry);
				Peer.Map.Observer = Taps;
			}

			// What the action alone put on the list
			public List<MapElement> Heard(Action action)
			{
				Taps.Take();
				using(Peer.Enter()) action();
				return Taps.Take();
			}
		}

		private static void AssertNew(Rig rig, List<MapElement> heard, MapElement e)
		{
			Assert.Contains(e, heard);
			long id;
			Assert.True(rig.Registry.TryGetId(e, out id));
			Assert.Equal(5, ElementId.PeerOf(id));
			Assert.True(rig.Registry.KeyOf(e).IsPending);
		}

		[Fact]
		public void VertexAddRemoveAndProperties()
		{
			Rig rig = new Rig();
			Vertex v = null!;
			AssertNew(rig, rig.Heard(() => v = rig.Map.CreateVertex(new Vector2D(500, 500))), v);
			Assert.Equal(new MapElement[] { v }, rig.Heard(() => v.Move(new Vector2D(508, 500))).ToArray());
			Assert.Equal(new MapElement[] { v }, rig.Heard(() => v.Dispose()).ToArray());
		}

		[Fact]
		public void LinedefAddRemovePropertiesAndItsFourReferences()
		{
			Rig rig = new Rig();
			MapSet map = rig.Map;
			Vertex a = map.Vertices.First(), b = map.Vertices.Last();
			Linedef l = null!;
			AssertNew(rig, rig.Heard(() => l = map.CreateLinedef(a, b)), l);
			Assert.Equal(new MapElement[] { l }, rig.Heard(() => l.Action = 80).ToArray());
			Assert.Equal(new MapElement[] { l }, rig.Heard(() => l.SetStartVertex(b)).ToArray());
			Assert.Equal(new MapElement[] { l }, rig.Heard(() => l.SetEndVertex(a)).ToArray());

			Linedef other = map.Linedefs.First(x => x.Back != null);
			Sidedef front = other.Front, back = other.Back;
			Assert.Equal(new MapElement[] { l }, rig.Heard(() => l.AttachFront(front)).ToArray());
			Assert.Equal(new MapElement[] { l }, rig.Heard(() => l.AttachBack(back)).ToArray());
			Assert.Contains(l, rig.Heard(() => l.Dispose()));
		}

		[Fact]
		public void SidedefAddRemovePropertiesAndSector()
		{
			Rig rig = new Rig();
			MapSet map = rig.Map;
			Linedef onesided = map.Linedefs.First(x => x.Back == null);
			Sector sector = map.Sectors.First(), othersector = map.Sectors.Last();
			Sidedef sd = null!;
			AssertNew(rig, rig.Heard(() => sd = map.CreateSidedef(onesided, false, sector)), sd);
			Assert.Equal(new MapElement[] { sd }, rig.Heard(() => sd.OffsetX = 12).ToArray());
			Assert.Equal(new MapElement[] { sd }, rig.Heard(() => sd.SetSector(othersector)).ToArray());
			Assert.Equal(new MapElement[] { sd }, rig.Heard(() => sd.Dispose()).ToArray());
		}

		[Fact]
		public void SectorAddRemoveAndProperties()
		{
			Rig rig = new Rig();
			Sector s = null!;
			AssertNew(rig, rig.Heard(() => s = rig.Map.CreateSector()), s);
			Assert.Equal(new MapElement[] { s }, rig.Heard(() => s.FloorHeight = 24).ToArray());
			Assert.Equal(new MapElement[] { s }, rig.Heard(() => s.Dispose()).ToArray());
		}

		[Fact]
		public void ThingAddRemoveAndProperties()
		{
			Rig rig = new Rig();
			Thing t = null!;
			AssertNew(rig, rig.Heard(() => t = rig.Map.CreateThing()), t);
			Assert.Equal(new MapElement[] { t }, rig.Heard(() => t.Move(new Vector3D(8, 8, 0))).ToArray());
			Assert.Equal(new MapElement[] { t }, rig.Heard(() => t.Dispose()).ToArray());
		}

		[Fact]
		public void TheListKeepsTapOrderAndNamesAnElementOnce()
		{
			Rig rig = new Rig();
			MapSet map = rig.Map;
			Sector s = map.Sectors.Last();
			Thing t = map.Things.First();
			Vertex v = map.Vertices.Last();
			List<MapElement> heard = rig.Heard(delegate
			{
				s.FloorHeight = 8;
				t.Move(new Vector3D(8, 8, 0));
				s.CeilHeight = 200;
				v.Move(new Vector2D(260, 130));
				t.Move(new Vector3D(16, 8, 0));
			});
			Assert.Equal(new MapElement[] { s, t, v }, heard.ToArray());

			// Taken once, an element is heard again
			Assert.Equal(new MapElement[] { s }, rig.Heard(() => s.FloorHeight = 16).ToArray());
		}

		[Fact]
		public void ADisposedLineTakesItsSidesOntoTheListWithAutoRemoveOn()
		{
			Rig rig = new Rig();
			Linedef shared = rig.Map.Linedefs.First(x => x.Back != null);
			Sidedef front = shared.Front, back = shared.Back;
			List<MapElement> heard = rig.Heard(() => shared.Dispose());
			Assert.Contains(shared, heard);
			Assert.Contains(front, heard);
			Assert.Contains(back, heard);

			// Still bound, so the flush can name what went
			long id;
			Assert.True(rig.Registry.TryGetId(shared, out id));
		}

		[Fact]
		public void TheTemporaryThingIsNeverHeard()
		{
			Rig rig = new Rig();
			Thing temp = null!;
			Assert.Empty(rig.Heard(() => temp = rig.Map.CreateTempThing()));
			Assert.Empty(rig.Heard(() => temp.Move(new Vector3D(8, 8, 0))));
			long id;
			Assert.False(rig.Registry.TryGetId(temp, out id));
			Assert.Empty(rig.Heard(() => temp.Dispose()));
		}

		[Fact]
		public void NothingIsHeardWhileSuspended()
		{
			Rig rig = new Rig();
			rig.Taps.Suspend();
			Vertex made = null!;
			Assert.Empty(rig.Heard(delegate
			{
				rig.Map.Sectors.First().FloorHeight = 8;
				made = rig.Map.CreateVertex(new Vector2D(700, 700));
			}));
			long id;
			Assert.False(rig.Registry.TryGetId(made, out id));
			rig.Taps.Resume();
			Assert.False(rig.Taps.IsSuspended);
			Assert.Single(rig.Heard(() => rig.Map.Sectors.First().FloorHeight = 16));

			// The session's own mark is heard either way
			rig.Taps.Suspend();
			rig.Taps.Take();
			rig.Taps.Mark(rig.Map.Things.First());
			Assert.Equal(1, rig.Taps.Count);
		}

		[Fact]
		public void ASetterOnADisposedElementStillRuns()
		{
			Rig rig = new Rig();
			Sector s = rig.Map.Sectors.Last();
			Thing t = rig.Map.Things.First();
			Assert.Empty(rig.Heard(delegate
			{
				rig.Taps.Suspend();
				s.Dispose();
				t.Dispose();
				rig.Taps.Resume();
				s.FloorHeight = 40;
				t.Rotate(90);
			}));
		}

		[Fact]
		public void AMapWithNoObserverEditsAsBefore()
		{
			SimStandIn peer = new SimStandIn();
			using(peer.Enter())
			{
				SimMaps.Grid(peer, 2, 1, 3);
				Assert.Null(peer.Map.Observer);
				peer.Map.Vertices.First().Move(new Vector2D(-8, -8));
				peer.Map.Linedefs.First().Dispose();
				peer.Map.CreateSector().Dispose();
				Assert.Equal(6, peer.Map.Linedefs.Count);
			}
		}
	}
}
