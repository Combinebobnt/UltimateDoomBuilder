using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;

namespace Builder.Tests
{
	// Which editing entry points run on the headless stand-in: one small test each, basic outcome only
	[Collection("GeneralStatics")]
	public class CollabToolSpikeTests
	{
		// Two rooms side by side sharing the wall at x = 128, three things
		private static SimStandIn TwoRooms(Type? io = null)
		{
			SimStandIn peer = new SimStandIn(io ?? typeof(UniversalMapSetIO));
			using(peer.Enter()) SimMaps.Grid(peer, 2, 1, 3);
			return peer;
		}

		internal static Vertex At(MapSet map, double x, double y)
		{
			return map.Vertices.Single(v => v.Position == new Vector2D(x, y));
		}

		internal static Linedef Between(MapSet map, double x0, double y0, double x1, double y1)
		{
			Vector2D a = new Vector2D(x0, y0), b = new Vector2D(x1, y1);
			return map.Linedefs.Single(l => (l.Start.Position == a && l.End.Position == b) || (l.Start.Position == b && l.End.Position == a));
		}

		internal static List<DrawnVertex> Points(params double[] xy)
		{
			List<DrawnVertex> points = new List<DrawnVertex>();
			for(int i = 0; i < xy.Length; i += 2)
				points.Add(new DrawnVertex { pos = new Vector2D(xy[i], xy[i + 1]), stitch = true, stitchline = true });
			return points;
		}

		[Fact]
		public void StartMapHasTheExpectedShape()
		{
			SimStandIn peer = TwoRooms();
			Assert.Equal(6, peer.Map.Vertices.Count);
			Assert.Equal(7, peer.Map.Linedefs.Count);
			Assert.Equal(8, peer.Map.Sidedefs.Count);
			Assert.Equal(2, peer.Map.Sectors.Count);
			Assert.Equal(3, peer.Map.Things.Count);
			Linedef shared = Between(peer.Map, 128, 0, 128, 128);
			Assert.NotNull(shared.Front);
			Assert.NotNull(shared.Back);
			Assert.NotSame(shared.Front.Sector, shared.Back.Sector);
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void DrawLinesMakesARoomInTheVoid(bool udmf)
		{
			SimStandIn peer = TwoRooms(udmf ? typeof(UniversalMapSetIO) : typeof(DoomMapSetIO));
			using(peer.Enter())
			{
				Assert.True(Tools.DrawLines(Points(512, 0, 640, 0, 640, 128, 512, 128, 512, 0)));
				Assert.Equal(3, peer.Map.Sectors.Count);
				Assert.Equal(10, peer.Map.Vertices.Count);
				Assert.Equal(11, peer.Map.Linedefs.Count);
				Assert.Equal(12, peer.Map.Sidedefs.Count);
			}
		}

		[Fact]
		public void DrawLinesMakesARoomInsideASector()
		{
			SimStandIn peer = TwoRooms();
			using(peer.Enter())
			{
				Assert.True(Tools.DrawLines(Points(32, 32, 96, 32, 96, 96, 32, 96, 32, 32)));
				Assert.Equal(3, peer.Map.Sectors.Count);
				Assert.Equal(11, peer.Map.Linedefs.Count);

				// Four new two-sided lines
				Assert.Equal(16, peer.Map.Sidedefs.Count);
			}
		}

		[Fact]
		public void DrawLinesSplitsASectorBetweenTwoExistingVertices()
		{
			SimStandIn peer = TwoRooms();
			using(peer.Enter())
			{
				Assert.True(Tools.DrawLines(Points(0, 0, 128, 128)));
				Assert.Equal(6, peer.Map.Vertices.Count);
				Assert.Equal(8, peer.Map.Linedefs.Count);
				Assert.Equal(3, peer.Map.Sectors.Count);
				Linedef diagonal = Between(peer.Map, 0, 0, 128, 128);
				Assert.NotSame(diagonal.Front.Sector, diagonal.Back.Sector);
			}
		}

		[Fact]
		public void DrawLinesAcrossAWallSplitsIt()
		{
			SimStandIn peer = TwoRooms();
			using(peer.Enter())
			{
				// From the west wall's middle to the east wall's middle, through the shared wall
				Assert.True(Tools.DrawLines(Points(0, 64, 256, 64)));
				Assert.Equal(4, peer.Map.Sectors.Count);
				Assert.Equal(9, peer.Map.Vertices.Count);
			}
		}

		[Theory]
		[InlineData(MergeGeometryMode.CLASSIC)]
		[InlineData(MergeGeometryMode.MERGE)]
		[InlineData(MergeGeometryMode.REPLACE)]
		public void MoveThenStitchMergesAVertexOntoAnother(MergeGeometryMode mode)
		{
			SimStandIn peer = TwoRooms();
			using(peer.Enter())
			{
				MapSet map = peer.Map;
				Vertex moved = At(map, 256, 128);
				map.ClearAllMarks(false);
				moved.Marked = true;
				moved.Move(new Vector2D(256, 0));
				map.Update(true, false);
				Assert.True(map.StitchGeometry(mode));
				map.Update(true, false);
				Assert.Equal(5, map.Vertices.Count);
			}
		}

		[Fact]
		public void MoveThenStitchOntoALineSplitsIt()
		{
			SimStandIn peer = TwoRooms();
			using(peer.Enter())
			{
				MapSet map = peer.Map;
				Assert.True(Tools.DrawLines(Points(512, 0, 640, 0, 640, 128, 512, 128, 512, 0)));
				Vertex moved = At(map, 512, 0);
				map.ClearAllMarks(false);
				moved.Marked = true;
				moved.Move(new Vector2D(256, 64));
				map.Update(true, false);
				Assert.True(map.StitchGeometry(MergeGeometryMode.CLASSIC));
				Assert.Equal(2, map.Linedefs.Count(l => l.Start.Position.x == 256 && l.End.Position.x == 256));
			}
		}

		[Fact]
		public void ThingMoveAndVertexMoveRun()
		{
			SimStandIn peer = TwoRooms();
			using(peer.Enter())
			{
				peer.Map.Things.First().Move(new Vector3D(40, 48, 8));
				At(peer.Map, 0, 0).Move(new Vector2D(-8, -8));
				peer.Map.Update(true, false);
				Assert.Equal(new Vector2D(40, 48), (Vector2D)peer.Map.Things.First().Position);
			}
		}

		[Fact]
		public void LinedefSplitCopiesBothSides()
		{
			SimStandIn peer = TwoRooms();
			using(peer.Enter())
			{
				Linedef shared = Between(peer.Map, 128, 0, 128, 128);
				Vertex middle = peer.Map.CreateVertex(new Vector2D(128, 64));
				Linedef half = shared.Split(middle);
				Assert.NotNull(half);
				Assert.Equal(8, peer.Map.Linedefs.Count);
				Assert.Equal(10, peer.Map.Sidedefs.Count);
				Assert.Same(shared.Front.Sector, half.Front.Sector);
			}
		}

		[Fact]
		public void SplitLinesByVerticesSplitsTheLineUnderAVertex()
		{
			SimStandIn peer = TwoRooms();
			using(peer.Enter())
			{
				Vertex middle = peer.Map.CreateVertex(new Vector2D(128, 64));
				Assert.True(MapSet.SplitLinesByVertices(new List<Linedef>(peer.Map.Linedefs), new List<Vertex> { middle }, 0.01f, null));
				Assert.Equal(8, peer.Map.Linedefs.Count);
				Assert.Equal(2, middle.Linedefs.Count);
			}
		}

		[Fact]
		public void VertexJoinMovesItsLinesAndDisposesIt()
		{
			SimStandIn peer = TwoRooms();
			using(peer.Enter())
			{
				Vertex a = At(peer.Map, 256, 128), b = At(peer.Map, 256, 0);
				a.Join(b);
				Assert.True(a.IsDisposed);
				Assert.Equal(5, peer.Map.Vertices.Count);
			}
		}

		[Fact]
		public void JoinVerticesMergesCloseVertices()
		{
			SimStandIn peer = TwoRooms();
			using(peer.Enter())
			{
				Vertex extra = peer.Map.CreateVertex(new Vector2D(0.25, 0));
				int joined = MapSet.JoinVertices(new List<Vertex> { extra }, new List<Vertex>(peer.Map.Vertices.Where(v => v != extra)), true, 1.0f);
				Assert.Equal(1, joined);
				Assert.Equal(6, peer.Map.Vertices.Count);
			}
		}

		[Fact]
		public void LinedefJoinAndJoinOverlappingLinesRun()
		{
			SimStandIn peer = TwoRooms();
			using(peer.Enter())
			{
				MapSet map = peer.Map;

				// A second line over the shared wall, with no sides
				Linedef shared = Between(map, 128, 0, 128, 128);
				Linedef twin = map.CreateLinedef(shared.Start, shared.End);
				map.Update(true, false);
				Assert.True(MapSet.JoinOverlappingLines(new List<Linedef>(map.Linedefs)));
				Assert.Equal(7, map.Linedefs.Count);

				Linedef again = map.CreateLinedef(shared.IsDisposed ? twin.Start : shared.Start, shared.IsDisposed ? twin.End : shared.End);
				Assert.True(again.Join(shared.IsDisposed ? twin : shared));
				Assert.True(again.IsDisposed);
				Assert.Equal(7, map.Linedefs.Count);
			}
		}

		[Fact]
		public void SectorJoinMovesTheSidesAndDisposesTheSector()
		{
			SimStandIn peer = TwoRooms();
			using(peer.Enter())
			{
				Sector a = peer.Map.Sectors.First(), b = peer.Map.Sectors.Last();
				a.Join(b);
				Assert.True(a.IsDisposed);
				Assert.Single(peer.Map.Sectors);
				Assert.Equal(8, b.Sidedefs.Count);
			}
		}

		[Fact]
		public void EveryElementTypeDisposesWithAutoRemoveOn()
		{
			SimStandIn peer = TwoRooms();
			using(peer.Enter())
			{
				MapSet map = peer.Map;
				map.Things.First().Dispose();
				Assert.Equal(2, map.Things.Count);

				// A wall's only side takes nothing else with it
				Between(map, 0, 0, 0, 128).Front.Dispose();
				Assert.Equal(7, map.Sidedefs.Count);

				// The shared wall takes its two sides
				Between(map, 128, 0, 128, 128).Dispose();
				Assert.Equal(6, map.Linedefs.Count);
				Assert.Equal(5, map.Sidedefs.Count);

				// A sector takes its sides
				Sector east = map.Sectors.Last();
				int eastsides = east.Sidedefs.Count;
				east.Dispose();
				Assert.Single(map.Sectors);
				Assert.Equal(5 - eastsides, map.Sidedefs.Count);

				// A vertex takes its lines
				At(map, 0, 0).Dispose();
				Assert.Equal(5, map.Vertices.Count);
				Assert.Equal(4, map.Linedefs.Count);
			}
		}

		[Fact]
		public void RemoveUnusedSectorsAndVerticesRun()
		{
			SimStandIn peer = TwoRooms();
			using(peer.Enter())
			{
				MapSet map = peer.Map;
				map.CreateSector();
				map.CreateVertex(new Vector2D(900, 900));
				Assert.Equal(1, map.RemoveUnusedSectors(false));

				// Its loop reads past the array once the last vertex goes, unless the arrays are frozen
				map.BeginAddRemove();
				map.RemoveUnusedVertices();
				map.EndAddRemove();
				Assert.Equal(2, map.Sectors.Count);
				Assert.Equal(6, map.Vertices.Count);
			}
		}

		[Fact]
		public void FlipsRun()
		{
			SimStandIn peer = TwoRooms();
			using(peer.Enter())
			{
				MapSet map = peer.Map;
				Linedef shared = Between(map, 128, 0, 128, 128);
				Vertex start = shared.Start;
				Sidedef front = shared.Front;
				shared.FlipVertices();
				Assert.Same(start, shared.End);
				shared.FlipSidedefs();
				Assert.Same(front, shared.Back);
				Assert.Equal(6, map.Vertices.Count);

				map.Update(true, false);
				Tools.FlipSectorLinedefs(new List<Sector> { map.Sectors.First() }, false);
				Assert.Equal(7, map.Linedefs.Count);
			}
		}
	}
}
