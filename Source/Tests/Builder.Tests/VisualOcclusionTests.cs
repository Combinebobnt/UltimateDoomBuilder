using System;
using System.Collections.Generic;
using System.Drawing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.VisualModes;
using Xunit;

namespace Builder.Tests
{
	public class VisualOcclusionTests
	{
		private const double R = 4.0;

		// Sectors as axis-aligned boxes (edges split at every other box's corners, matching edges joined into two-sided
		// lines) plus raw lines. Side index is line * 2, plus 1 for the back.
		private sealed class Fx : IOcclusionTopology
		{
			private readonly List<Vector2D> verts = new List<Vector2D>();
			private readonly Dictionary<string, int> vertindex = new Dictionary<string, int>();
			private readonly List<int[]> lines = new List<int[]>();
			private readonly List<double> floors = new List<double>();
			private readonly List<double> ceils = new List<double>();
			private readonly List<bool> sealedflags = new List<bool>();
			private readonly List<double[]> boxes = new List<double[]>();
			private readonly List<int> boxsectors = new List<int>();
			private readonly List<Vector2D> extrapoints = new List<Vector2D>();
			private double ox, oy;

			public Fx(double offsetx = 0, double offsety = 0) { ox = offsetx; oy = offsety; }

			public int Sector(double floor = 0, double ceil = 128, bool sealedsector = true)
			{
				floors.Add(floor); ceils.Add(ceil); sealedflags.Add(sealedsector);
				return floors.Count - 1;
			}

			public void SetHeights(int s, double floor, double ceil) { floors[s] = floor; ceils[s] = ceil; }

			public void Box(int s, double x0, double y0, double x1, double y1)
			{
				boxes.Add(new[] { x0 + ox, y0 + oy, x1 + ox, y1 + oy });
				boxsectors.Add(s);
			}

			// Splits box edges through this point
			public void Point(double x, double y) { extrapoints.Add(new Vector2D(x + ox, y + oy)); }

			public int Line(double x1, double y1, double x2, double y2, int front, int back)
			{
				lines.Add(new[] { Vert(new Vector2D(x1 + ox, y1 + oy)), Vert(new Vector2D(x2 + ox, y2 + oy)), front, back });
				return lines.Count - 1;
			}

			private int Vert(Vector2D p)
			{
				string key = p.x.ToString("R") + "," + p.y.ToString("R");
				int i;
				if(!vertindex.TryGetValue(key, out i)) { i = verts.Count; verts.Add(p); vertindex[key] = i; }
				return i;
			}

			public void Build()
			{
				List<Vector2D> points = new List<Vector2D>(extrapoints);
				foreach(double[] b in boxes)
				{
					points.Add(new Vector2D(b[0], b[1])); points.Add(new Vector2D(b[0], b[3]));
					points.Add(new Vector2D(b[2], b[3])); points.Add(new Vector2D(b[2], b[1]));
				}

				// Clockwise, so the sector is on each edge's right
				List<int[]> edges = new List<int[]>();
				for(int bi = 0; bi < boxes.Count; bi++)
				{
					double[] b = boxes[bi];
					Vector2D[] c = { new Vector2D(b[0], b[1]), new Vector2D(b[0], b[3]), new Vector2D(b[2], b[3]), new Vector2D(b[2], b[1]) };
					for(int i = 0; i < 4; i++)
					{
						Vector2D p = c[i], q = c[(i + 1) % 4];
						SortedList<double, Vector2D> split = new SortedList<double, Vector2D> { { 0, p }, { 1, q } };
						foreach(Vector2D m in points)
						{
							if(Line2D.GetSideOfLine(p, q, m) != 0) continue;
							double t = Vector2D.DotProduct(m - p, q - p) / Vector2D.DotProduct(q - p, q - p);
							if(t > 0 && t < 1 && !split.ContainsKey(t)) split.Add(t, m);
						}
						for(int k = 0; k + 1 < split.Count; k++)
							edges.Add(new[] { Vert(split.Values[k]), Vert(split.Values[k + 1]), boxsectors[bi] });
					}
				}

				bool[] used = new bool[edges.Count];
				for(int i = 0; i < edges.Count; i++)
				{
					if(used[i]) continue;
					used[i] = true;
					int back = -1;
					for(int j = i + 1; j < edges.Count; j++)
						if(!used[j] && edges[j][0] == edges[i][1] && edges[j][1] == edges[i][0]) { back = edges[j][2]; used[j] = true; break; }
					lines.Add(new[] { edges[i][0], edges[i][1], edges[i][2], back });
				}
			}

			public int SectorCount { get { return floors.Count; } }
			public int SideCount { get { return lines.Count * 2; } }

			public void GetSides(int sector, List<int> sides)
			{
				sides.Clear();
				for(int l = 0; l < lines.Count; l++)
				{
					if(lines[l][2] == sector) sides.Add(l * 2);
					if(lines[l][3] == sector) sides.Add(l * 2 + 1);
				}
			}

			public void GetSide(int side, out Vector2D start, out Vector2D end, out bool isfront, out int othersector)
			{
				int[] l = lines[side / 2];
				start = verts[l[0]]; end = verts[l[1]];
				isfront = side % 2 == 0;
				othersector = isfront ? l[3] : l[2];
			}

			public bool GetSealedPlanes(int sector, out double floor, out double ceiling)
			{
				floor = floors[sector]; ceiling = ceils[sector];
				return sealedflags[sector];
			}

			public Vector2D Off(double x, double y) { return new Vector2D(x + ox, y + oy); }

			// The camera-facing side of the line from a to b (as given, before the offset)
			public int FacingSide(Vector2D cam, double x1, double y1, double x2, double y2)
			{
				Vector2D a = Off(x1, y1), b = Off(x2, y2);
				for(int l = 0; l < lines.Count; l++)
				{
					Vector2D p = verts[lines[l][0]], q = verts[lines[l][1]];
					if((p == a && q == b) || (p == b && q == a))
					{
						int side = Line2D.GetSideOfLine(p, q, cam) < 0 ? l * 2 : l * 2 + 1;
						Assert.True(lines[l][side % 2 == 0 ? 2 : 3] >= 0, "facing side exists");
						return side;
					}
				}
				throw new InvalidOperationException("no line " + a + " " + b);
			}

			// Seal test input for one sector: its sidedefs and the midpoints of lines not naming it
			public bool Sealed(int s, double trianglearea)
			{
				List<SealSide> sides = new List<SealSide>();
				List<Vector2D> foreign = new List<Vector2D>();
				foreach(int[] l in lines)
				{
					Vector2D p = verts[l[0]], q = verts[l[1]];
					if(l[2] != s && l[3] != s) { foreign.Add(p); foreign.Add(q); continue; }
					SealSide side = new SealSide { V1 = l[0], V2 = l[1], P1 = p, P2 = q, SameSector = l[2] == s && l[3] == s };
					if(l[2] == s) { side.IsFront = true; sides.Add(side); }
					if(l[3] == s) { side.IsFront = false; sides.Add(side); }
				}
				return VisualOcclusion.IsTopologySealed(sides, trianglearea, foreign, new Dictionary<int, int>());
			}
		}

		private static VisualOcclusion Run(Fx fx, int camsector, Vector2D cam, double camz = 64, IList<Vector2D> hull = null)
		{
			VisualOcclusion occ = new VisualOcclusion();
			Assert.True(occ.Run(fx, camsector, cam, camz, hull, R), "flood active");
			return occ;
		}

		// A view hull looking along +x from the camera, 90 degrees wide
		private static IList<Vector2D> HullEast(Vector2D cam, double depth = 5000)
		{
			return new[] { cam + new Vector2D(1, -1), cam + new Vector2D(depth, -depth), cam + new Vector2D(depth, depth), cam + new Vector2D(1, 1) };
		}

		#region ================== Interval set

		[Fact]
		public void AngleSetWrapsAndSubtracts()
		{
			AngleSet a = new AngleSet();
			a.AddArc(3.5, 1.0);
			Assert.Equal(2, a.Count);
			Assert.Equal(0.0, a.Lo(0), 9); Assert.Equal(0.5, a.Hi(0), 9);
			Assert.Equal(3.5, a.Lo(1), 9); Assert.Equal(4.0, a.Hi(1), 9);
			Assert.True(a.TouchesArc(3.9, 0.2));
			Assert.False(a.TouchesArc(1.0, 1.0));

			AngleSet b = new AngleSet();
			b.Add(0.2, 0.3);
			a.Subtract(b);
			Assert.Equal(3, a.Count);

			AngleSet c = new AngleSet();
			c.SetIntersection(a, 3.8, 0.3);
			Assert.Equal(2, c.Count);
			Assert.Equal(0.0, c.Lo(0), 9); Assert.Equal(0.1, c.Hi(0), 9);
			Assert.Equal(3.8, c.Lo(1), 9);
		}

		[Fact]
		public void HullDropsTheLargestGapIncludingTheWrap()
		{
			AngleSet a = new AngleSet();
			a.Add(0.0, 0.1); a.Add(0.2, 0.3); a.Add(3.9, 4.0);
			a.HullCircular();
			Assert.Equal(2, a.Count);
			Assert.Equal(0.3, a.Hi(0), 9);
			Assert.Equal(3.9, a.Lo(1), 9);

			AngleSet b = new AngleSet();
			b.Add(1.0, 1.1); b.Add(1.5, 1.6); b.Add(2.0, 2.1);
			b.HullCircular();
			Assert.Equal(1, b.Count);
			Assert.Equal(1.0, b.Lo(0), 9); Assert.Equal(2.1, b.Hi(0), 9);
		}

		[Fact]
		public void PseudoAngleIsMonotonicAroundTheCircle()
		{
			double last = -1;
			for(int i = 0; i < 360; i++)
			{
				double rad = i * Math.PI / 180;
				double p = VisualOcclusion.PseudoAngle(Math.Cos(rad), Math.Sin(rad));
				Assert.True(p > last && p >= 0 && p < 4, "angle " + i + " gives " + p);
				last = p;
			}
		}

		#endregion

		#region ================== Flood

		[Fact]
		public void RoomBehindASolidWallIsHidden()
		{
			Fx fx = new Fx();
			int a = fx.Sector(), b = fx.Sector();
			fx.Box(a, 0, 0, 100, 100);
			fx.Box(b, 200, 0, 300, 100);
			fx.Build();
			Vector2D cam = new Vector2D(50, 50);
			VisualOcclusion occ = Run(fx, a, cam, hull: HullEast(cam));

			Assert.True(occ.IsSideVisible(fx.FacingSide(cam, 100, 0, 100, 100)));
			Assert.False(occ.IsSideVisible(fx.FacingSide(cam, 300, 0, 300, 100)), "b's far wall, which faces the camera");
			Assert.False(occ.IsSectorReached(b));
			Assert.True(occ.Unoccluded.IsEmpty);
		}

		// Room a [0,100]^2, room b [100,300]x[0,100] through a door at y 40-60, room c beyond b's east wall through y 90-100
		private static Fx Doorway(out int a, out int b, out int c, out int door, double ox = 0, double oy = 0, double doorceil = 128)
		{
			Fx fx = new Fx(ox, oy);
			a = fx.Sector(); b = fx.Sector(); c = fx.Sector(); door = fx.Sector(0, doorceil);
			fx.Box(a, 0, 0, 100, 100);
			fx.Box(door, 100, 40, 110, 60);
			fx.Box(b, 110, 0, 300, 100);
			fx.Box(c, 300, 90, 400, 100);
			fx.Build();
			return fx;
		}

		[Fact]
		public void OpenDoorwayShowsOnlyThePartOfTheRoomInItsWindow()
		{
			int a, b, c, door;
			Fx fx = Doorway(out a, out b, out c, out door);
			Vector2D cam = new Vector2D(10, 50);
			VisualOcclusion occ = Run(fx, a, cam, hull: HullEast(cam));

			Assert.True(occ.IsSectorReached(b));
			Assert.True(occ.IsSideVisible(fx.FacingSide(cam, 300, 0, 300, 90)));
			Assert.False(occ.IsSideVisible(fx.FacingSide(cam, 110, 100, 300, 100)), "b's north wall is outside the door's window");
			Assert.False(occ.IsSideVisible(fx.FacingSide(cam, 110, 0, 300, 0)), "b's south wall is outside the door's window");
			Assert.False(occ.IsSideVisible(fx.FacingSide(cam, 300, 90, 300, 100)));
			Assert.False(occ.IsSectorReached(c));
		}

		[Fact]
		public void ClosedDoorHidesAndADoorOpenByOneUnitShows()
		{
			int a, b, c, door;
			Vector2D cam = new Vector2D(10, 50);
			VisualOcclusion closed = Run(Doorway(out a, out b, out c, out door, doorceil: 0), a, cam);
			Assert.True(closed.IsSectorReached(a));
			Assert.False(closed.IsSectorReached(door));
			Assert.False(closed.IsSectorReached(b));

			VisualOcclusion open = Run(Doorway(out a, out b, out c, out door, doorceil: 1), a, cam);
			Assert.True(open.IsSectorReached(door));
			Assert.True(open.IsSectorReached(b));
		}

		[Fact]
		public void ConcaveSectorKeepsAllOfItself()
		{
			Fx fx = new Fx();
			int s = fx.Sector();
			fx.Box(s, 0, 0, 100, 100);
			fx.Box(s, 100, 0, 300, 50);
			fx.Box(s, 0, 100, 50, 300);
			fx.Build();
			Vector2D cam = new Vector2D(250, 25);
			VisualOcclusion occ = Run(fx, s, cam);

			List<int> sides = new List<int>();
			fx.GetSides(s, sides);
			int facing = 0;
			foreach(int side in sides)
			{
				Vector2D p, q; bool front; int other;
				fx.GetSide(side, out p, out q, out front, out other);
				if((Line2D.GetSideOfLine(p, q, cam) < 0) != front || other == s) continue;
				facing++;
				Assert.True(occ.IsSideVisible(side), "side " + p + " " + q);
			}
			Assert.True(facing >= 5);
		}

		[Fact]
		public void UnsealedSectorInViewKeepsWhatIsBehindIt()
		{
			Fx fx = new Fx();
			int a = fx.Sector(), b = fx.Sector(0, 128, false), c = fx.Sector(), d = fx.Sector();
			fx.Box(a, 0, 0, 100, 100);
			fx.Box(b, 100, 40, 200, 60);
			fx.Box(c, 300, 0, 400, 100);
			fx.Box(d, -100, 300, 0, 400);
			fx.Build();
			Vector2D cam = new Vector2D(50, 50);
			VisualOcclusion occ = Run(fx, a, cam);

			Assert.False(occ.IsSectorReached(c));
			Assert.True(occ.SegmentTouchesUnoccluded(fx.Off(300, 0), fx.Off(300, 100)), "the wall behind the unsealed sector");
			Assert.False(occ.SegmentTouchesUnoccluded(fx.Off(0, 300), fx.Off(0, 400)), "a wall off to the side");
		}

		[Fact]
		public void SideWithinNearRangeAddsToUnoccluded()
		{
			Fx fx = new Fx();
			int a = fx.Sector();
			fx.Box(a, 0, 0, 100, 100);
			fx.Build();
			Assert.True(Run(fx, a, new Vector2D(50, 50)).Unoccluded.IsEmpty);
			VisualOcclusion occ = Run(fx, a, new Vector2D(2, 50));
			Assert.False(occ.Unoccluded.IsEmpty);
			Assert.True(occ.SegmentTouchesUnoccluded(new Vector2D(-500, 0), new Vector2D(-500, 100)));
		}

		[Fact]
		public void WindowAcrossTheWrapPassesThrough()
		{
			// The door sits around angle 0 from the camera, so its window is split at the 0/4 wrap; the far wall's
			// pieces above and below y 50 are each seen through one half only
			Fx fx = new Fx();
			int a = fx.Sector(), b = fx.Sector(), door = fx.Sector();
			fx.Box(a, 0, 0, 100, 100);
			fx.Box(door, 100, 40, 110, 60);
			fx.Box(b, 110, 0, 300, 100);
			fx.Point(300, 30); fx.Point(300, 70);
			fx.Build();
			Vector2D cam = new Vector2D(10, 50);
			VisualOcclusion occ = Run(fx, a, cam);
			Assert.True(occ.IsSideVisible(fx.FacingSide(cam, 300, 70, 300, 100)), "above, through [0, hi]");
			Assert.True(occ.IsSideVisible(fx.FacingSide(cam, 300, 0, 300, 30)), "below, through [lo, 4]");
		}

		[Fact]
		public void CameraExactlyOnATwoSidedLineSeesBothSides()
		{
			int a, b, c, door;
			Fx fx = Doorway(out a, out b, out c, out door);
			Vector2D cam = new Vector2D(100, 50);
			VisualOcclusion occ = Run(fx, a, cam);
			Assert.True(occ.IsSectorReached(door));
			Assert.True(occ.IsSectorReached(b));
		}

		[Fact]
		public void CameraOutsideItsSectorOrSlabSwitchesOff()
		{
			Fx fx = new Fx();
			int a = fx.Sector(0, 128), u = fx.Sector(0, 128, false);
			fx.Box(a, 0, 0, 100, 100);
			fx.Box(u, 200, 0, 300, 100);
			fx.Build();
			VisualOcclusion occ = new VisualOcclusion();
			Vector2D cam = new Vector2D(50, 50);
			Assert.False(occ.Run(fx, -1, cam, 64, null, R), "no camera sector");
			Assert.False(occ.Active);
			Assert.False(occ.Run(fx, a, cam, 200, null, R), "above the ceiling");
			Assert.False(occ.Run(fx, a, cam, 2, null, R), "within the near range of the floor");
			Assert.False(occ.Run(fx, u, new Vector2D(250, 50), 64, null, R), "unsealed camera sector");
			Assert.True(occ.Run(fx, a, cam, 64, null, R));
			Assert.True(occ.Active);
		}

		[Fact]
		public void PendingWindowOverTheCapIsHulledWithoutLoss()
		{
			// Ten narrow, shallow doors from a into b; b's far wall behind the solid stretches between doors is drawn too
			Fx fx = new Fx();
			int a = fx.Sector(), b = fx.Sector();
			fx.Box(a, 0, 0, 100, 200);
			fx.Box(b, 100.5, 0, 300, 200);
			List<int> doors = new List<int>();
			for(int i = 0; i < 10; i++)
			{
				int d = fx.Sector();
				doors.Add(d);
				fx.Box(d, 100, 10 + i * 18, 100.5, 12 + i * 18);
			}
			for(int i = 0; i <= 20; i++) fx.Point(300, i * 10);
			fx.Build();
			Vector2D cam = new Vector2D(50, 100);
			VisualOcclusion occ = Run(fx, a, cam);
			Assert.True(occ.IsSectorReached(b));
			for(int i = 3; i < 17; i++)
				Assert.True(occ.IsSideVisible(fx.FacingSide(cam, 300, i * 10, 300, i * 10 + 10)), "far wall piece " + i);
		}

		[Fact]
		public void BreakerTripsAndSwitchesOff()
		{
			// b is entered twice, once straight through a door and once through a longer corridor
			Fx fx = new Fx();
			int a = fx.Sector(), b = fx.Sector(), d1 = fx.Sector(), c1 = fx.Sector(), c2 = fx.Sector(), c3 = fx.Sector();
			fx.Box(a, 0, 0, 100, 100);
			fx.Box(d1, 100, 10, 110, 20);
			fx.Box(c1, 100, 80, 103, 90);
			fx.Box(c2, 103, 80, 106, 90);
			fx.Box(c3, 106, 80, 110, 90);
			fx.Box(b, 110, 0, 300, 100);
			fx.Build();
			VisualOcclusion occ = new VisualOcclusion();
			Vector2D cam = new Vector2D(50, 50);
			Assert.True(occ.Run(fx, a, cam, 64, null, R));
			Assert.True(occ.SectorVisits > occ.ReachedSectors);
			occ.VisitsPerSector = 1;
			occ.VisitsBase = 0;
			Assert.False(occ.Run(fx, a, cam, 64, null, R));
			Assert.True(occ.Tripped);
			Assert.False(occ.Active);

			// The side-visit budget trips the same way
			VisualOcclusion sides = new VisualOcclusion();
			sides.SideVisitsPerSide = 0;
			Assert.False(sides.Run(fx, a, cam, 64, null, R));
			Assert.True(sides.Tripped);
		}

		[Fact]
		public void ViewWindowIsTheFullCircleWhenTheCameraIsInsideTheRenderedFrustum()
		{
			Vector3D pos = new Vector3D(100, 200, 64);
			foreach(double pitch in new[] { 0.0, 0.6, 1.4, -1.4 })
			{
				double zangle = Vector3D.FromAngleXYZ(0.3, Math.PI + pitch).GetAngleZ();
				ProjectedFrustum2D f = new ProjectedFrustum2D(pos, 0.3f, (float)zangle, 2f, 3000f, 2.2f, 1.6f, double.NegativeInfinity);
				Vector2D[] hull = new Vector2D[f.Lines.Length];
				for(int i = 0; i < hull.Length; i++) hull[i] = f.Lines[i].v1;
				double lo, len;
				bool narrow = VisualOcclusion.WindowOfHull(new Vector2D(pos.x, pos.y), hull, R, out lo, out len);
				if(Math.Abs(pitch) > 1.0) Assert.False(narrow, "steep pitch " + pitch + " looks down past the camera");
				else Assert.True(narrow && len < 2.0, "pitch " + pitch + " gives a window under 180 degrees, len " + len);
			}
		}

		[Fact]
		public void SectorReachedThroughTwoDoorsGetsBothWindows()
		{
			Fx fx = new Fx();
			int a = fx.Sector(), b = fx.Sector(), d1 = fx.Sector(), d2 = fx.Sector();
			fx.Box(a, 0, 0, 100, 100);
			fx.Box(d1, 100, 10, 110, 20);
			fx.Box(d2, 100, 80, 110, 90);
			fx.Box(b, 110, -300, 300, 400);
			for(int i = -30; i <= 40; i++) fx.Point(300, i * 10);
			fx.Build();
			Vector2D cam = new Vector2D(10, 50);
			VisualOcclusion occ = Run(fx, a, cam);

			// Through d1 the far wall shows about y -66..-47, through d2 about y 147..166
			Assert.True(occ.IsSideVisible(fx.FacingSide(cam, 300, -60, 300, -50)));
			Assert.True(occ.IsSideVisible(fx.FacingSide(cam, 300, 150, 300, 160)));
			Assert.False(occ.IsSideVisible(fx.FacingSide(cam, 300, 40, 300, 50)), "between the two windows");
		}

		[Fact]
		public void MapFarFromTheOriginSeesWhatTheSameMapAtTheOriginSees()
		{
			int a, b, c, door;
			Vector2D cam0 = new Vector2D(10, 50);
			VisualOcclusion near = Run(Doorway(out a, out b, out c, out door), a, cam0);
			Fx far = Doorway(out a, out b, out c, out door, 29700, -29900);
			Vector2D cam = far.Off(10, 50);
			VisualOcclusion occ = Run(far, a, cam);
			for(int side = 0; side < far.SideCount; side++)
				if(near.IsSideVisible(side)) Assert.True(occ.IsSideVisible(side), "side " + side);
			Assert.True(occ.IsSideVisible(far.FacingSide(cam, 300, 0, 300, 90)));
		}

		[Fact]
		public void BoxContainingTheCameraTouchesAnyUnoccluded()
		{
			Fx fx = new Fx();
			int a = fx.Sector();
			fx.Box(a, 0, 0, 100, 100);
			fx.Build();
			VisualOcclusion clean = Run(fx, a, new Vector2D(50, 50));
			Assert.False(clean.BoxTouchesUnoccluded(new RectangleF(0, 0, 100, 100)));
			VisualOcclusion occ = Run(fx, a, new Vector2D(2, 50));
			Assert.True(occ.BoxTouchesUnoccluded(new RectangleF(0, 0, 100, 100)));
			Assert.False(occ.BoxTouchesUnoccluded(new RectangleF(1000, -20, 10, 10)), "a box behind the near wall's window");
		}

		#endregion

		#region ================== Seal test

		[Fact]
		public void SealTestUnsealsBrokenTopology()
		{
			// A flipped one-sided line
			Fx flipped = new Fx();
			int s = flipped.Sector();
			flipped.Line(0, 0, 0, 100, s, -1); flipped.Line(0, 100, 100, 100, s, -1);
			flipped.Line(100, 0, 100, 100, s, -1); flipped.Line(100, 0, 0, 0, s, -1);
			Assert.False(flipped.Sealed(s, 10000), "flipped one-sided line");

			// A sidedef naming the room from somewhere else
			Fx stray = new Fx();
			s = stray.Sector();
			stray.Box(s, 0, 0, 100, 100);
			stray.Build();
			stray.Line(500, 0, 500, 100, s, -1);
			Assert.False(stray.Sealed(s, 10000), "misattributed sidedef");

			// A loop that doesn't close
			Fx open = new Fx();
			s = open.Sector();
			open.Line(0, 0, 0, 100, s, -1); open.Line(0, 100, 100, 100, s, -1); open.Line(100, 100, 100, 0, s, -1);
			Assert.False(open.Sealed(s, 10000), "unclosed loop");

			// A self-referencing sector inside another
			Fx selfref = new Fx();
			int outer = selfref.Sector(), inner = selfref.Sector();
			selfref.Box(outer, 0, 0, 100, 100);
			selfref.Build();
			selfref.Line(40, 40, 40, 60, inner, inner); selfref.Line(40, 60, 60, 60, inner, inner);
			selfref.Line(60, 60, 60, 40, inner, inner); selfref.Line(60, 40, 40, 40, inner, inner);
			Assert.False(selfref.Sealed(inner, 400), "self-referencing sector");
			Assert.False(selfref.Sealed(outer, 10000), "sector around a self-referencing one");

			// A closed sector inside another with no shared lines
			Fx nested = new Fx();
			outer = nested.Sector(); inner = nested.Sector();
			nested.Box(outer, 0, 0, 100, 100);
			nested.Box(inner, 40, 40, 60, 60);
			nested.Build();
			Assert.True(nested.Sealed(inner, 400));
			Assert.False(nested.Sealed(outer, 10000), "outer sector of a nested one with no shared lines");

			// Two closed sectors overlapping with crossing lines, no line's midpoint inside the other
			Fx overlap = new Fx();
			int o = overlap.Sector(), z = overlap.Sector();
			overlap.Line(0, 0, 0, 100, o, -1); overlap.Line(0, 100, 100, 100, o, -1);
			overlap.Line(100, 100, 100, 0, o, -1); overlap.Line(100, 0, 0, 0, o, -1);
			overlap.Line(80, 80, 80, 180, z, -1); overlap.Line(80, 180, 180, 180, z, -1);
			overlap.Line(180, 180, 180, 80, z, -1); overlap.Line(180, 80, 80, 80, z, -1);
			Assert.False(overlap.Sealed(o, 10000), "sector crossed by another's lines");
			Assert.False(overlap.Sealed(z, 10000), "sector crossing another's lines");
		}

		[Fact]
		public void SealTestKeepsOrdinaryRoomsSealed()
		{
			Fx trigger = new Fx();
			int s = trigger.Sector();
			trigger.Box(s, 0, 0, 100, 100);
			trigger.Build();
			trigger.Line(20, 20, 40, 40, s, s);
			Assert.True(trigger.Sealed(s, 10000), "same-sector trigger line");

			Fx split = new Fx();
			s = split.Sector();
			split.Box(s, 0, 0, 100, 100);
			split.Point(0, 30); split.Point(0, 60);
			split.Build();
			Assert.True(split.Sealed(s, 10000), "collinear wall split");

			Fx pillar = new Fx();
			s = pillar.Sector();
			pillar.Box(s, 0, 0, 100, 100);
			pillar.Build();
			pillar.Line(40, 40, 60, 40, s, -1); pillar.Line(60, 40, 60, 60, s, -1);
			pillar.Line(60, 60, 40, 60, s, -1); pillar.Line(40, 60, 40, 40, s, -1);
			Assert.True(pillar.Sealed(s, 9600), "pillar hole");
			Assert.False(pillar.Sealed(s, 10000), "triangulation area that doesn't match");
		}

		// The containment half against every side, unindexed: a proper crossing or the midpoint inside (even-odd) unseals
		private static bool ContainmentOracle(List<SealSide> sides, Vector2D p, Vector2D q)
		{
			Vector2D m = (p + q) * 0.5;
			bool inside = false;
			foreach(SealSide s in sides)
			{
				if(s.SameSector) continue;
				Vector2D a = s.P1, b = s.P2;
				if((a.y > m.y) != (b.y > m.y) && m.x < a.x + (m.y - a.y) * (b.x - a.x) / (b.y - a.y)) inside = !inside;
				double o1 = Line2D.GetSideOfLine(a, b, p), o2 = Line2D.GetSideOfLine(a, b, q);
				double o3 = Line2D.GetSideOfLine(p, q, a), o4 = Line2D.GetSideOfLine(p, q, b);
				if(((o1 < 0 && o2 > 0) || (o1 > 0 && o2 < 0)) && ((o3 < 0 && o4 > 0) || (o3 > 0 && o4 < 0))) return false;
			}
			return !inside;
		}

		// Integer star polygons from 3 to 300 sides with same-sector chords, foreign lines one at a time and all together,
		// including horizontals at vertex heights and at the index's inner band edges
		[Fact]
		public void SealTestContainmentMatchesUnindexedOracle()
		{
			Random rng = new Random(7);
			List<string> failures = new List<string>();
			foreach(int n in new[] { 3, 4, 7, 16, 50, 120, 300 })
			{
				for(int poly = 0; poly < 4; poly++)
				{
					List<SealSide> sides = new List<SealSide>();
					Vector2D[] v = new Vector2D[n];
					for(int k = 0; k < n; k++)
					{
						double angle = -Math.PI * 2 * k / n, radius = 200 + rng.Next(800);
						v[k] = new Vector2D(Math.Round(Math.Cos(angle) * radius), Math.Round(Math.Sin(angle) * radius));
					}
					double area2 = 0;
					for(int k = 0; k < n; k++)
					{
						Vector2D a = v[k], b = v[(k + 1) % n];
						area2 += a.x * b.y - b.x * a.y;
						sides.Add(new SealSide { V1 = k, V2 = (k + 1) % n, P1 = a, P2 = b, IsFront = true });
					}
					if(area2 >= 0) continue; // rounding folded the star
					for(int k = 0; k + n / 2 < n && k < 3; k++)
						sides.Add(new SealSide { V1 = k, V2 = k + n / 2, P1 = v[k], P2 = v[k + n / 2], IsFront = true, SameSector = true });
					double ymin = double.MaxValue, ymax = double.MinValue;
					foreach(Vector2D p0 in v) { ymin = Math.Min(ymin, p0.y); ymax = Math.Max(ymax, p0.y); }
					int bands = Math.Max(1, (int)Math.Sqrt(n));
					List<Vector2D> outside = new List<Vector2D>();
					Vector2D[] crosser = null;
					Assert.True(VisualOcclusion.IsTopologySealed(sides, -area2 * 0.5, new List<Vector2D>(), new Dictionary<int, int>()), "star " + n);

					for(int t = 0; t < 300; t++)
					{
						Vector2D p = new Vector2D(rng.Next(-1100, 1100), rng.Next(-1100, 1100)), q;
						switch(t % 4)
						{
							case 3:
								double edge = ymin + (ymax - ymin) * rng.Next(bands + 1) / bands;
								p = new Vector2D(p.x, edge); q = new Vector2D(rng.Next(-1100, 1100), edge);
								break;
							case 0: q = new Vector2D(rng.Next(-1100, 1100), rng.Next(-1100, 1100)); break;
							case 1: q = p + new Vector2D(rng.Next(-40, 41), rng.Next(-40, 41)); break;
							default: p = new Vector2D(p.x, v[rng.Next(n)].y); q = new Vector2D(rng.Next(-1100, 1100), p.y); break;
						}
						if(p == q) continue;
						bool expect = ContainmentOracle(sides, p, q);
						bool got = VisualOcclusion.IsTopologySealed(sides, -area2 * 0.5, new List<Vector2D> { p, q }, new Dictionary<int, int>());
						if(got != expect) failures.Add("n " + n + " poly " + poly + " line " + p + " " + q + " expected " + expect);
						if(expect) { outside.Add(p); outside.Add(q); }
						else if(crosser == null && ContainmentOracle(sides, (p + q) * 0.5, (p + q) * 0.5)) crosser = new[] { p, q };
					}

					// Many lines in one call: all outside stays sealed, and a crossing line after them still unseals
					if(!VisualOcclusion.IsTopologySealed(sides, -area2 * 0.5, outside, new Dictionary<int, int>()))
						failures.Add("n " + n + " poly " + poly + " outside lines together unsealed");
					if(crosser != null)
					{
						outside.AddRange(crosser);
						if(VisualOcclusion.IsTopologySealed(sides, -area2 * 0.5, outside, new Dictionary<int, int>()))
							failures.Add("n " + n + " poly " + poly + " crossing line after " + (outside.Count / 2 - 1) + " outside lines missed");
					}
				}
			}
			Assert.True(failures.Count == 0, string.Join("\n", failures));
		}

		#endregion
	}
}
