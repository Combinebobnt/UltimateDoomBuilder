#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Diagnostics;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;

#endregion

namespace CodeImp.DoomBuilder.VisualModes
{
	// What an occlusion self-check sweep found
	internal sealed class OcclusionCheckResult
	{
		public int Views, Off, OffInSlab, Above, Rays, Misses, MissedSurfaces, Dropped, NoHit, Unsealed;
		public int OffSetting, OffNoSector, OffCamUnsealed, OffSlab, OffClosed, OffTripped;
		public double Seconds;
		public readonly List<string> MissLines = new List<string>();

		public string Summary
		{
			get
			{
				return "Occlusion check: " + Views + " views, " + Off + " off, " + Rays + " rays, " + Misses + " misses ("
					+ MissedSurfaces + " surfaces; " + Above + " above the map, " + OffInSlab + " off in slab, " + Dropped
					+ " dropped, " + NoHit + " rays hit nothing, " + Unsealed + " unsealed sectors, " + Seconds.ToString("0.0") + " s; off in slab: "
					+ OffSetting + " setting off, " + OffNoSector + " no sector, " + OffCamUnsealed + " camera sector unsealed, " + OffSlab + " near a plane (" + OffClosed + " in closed sectors), "
					+ OffTripped + " breaker)";
			}
		}
	}

	// Occlusion self-check: casts rays at the triangles drawn with occlusion off and counts a miss wherever the nearest
	// one is a surface occlusion dropped
	public abstract partial class VisualMode
	{
		#region ================== Constants

		private const int CHECK_GRID_X = 64;
		private const int CHECK_GRID_Y = 40;
		private const int CHECK_MAX_MISS_LINES = 200;
		private const int CHECK_MAX_SAMPLED_TRIANGLES = 64;
		private const double CHECK_EYE_HEIGHT = 41.0;
		private const double CHECK_MAX_PITCH = 80.0 * Math.PI / 180.0;

		#endregion

		#region ================== Variables

		private static bool occlusioncheckpending = true;

		#endregion

		#region ================== Sweep

		// UDB_OCCLUSION_CHECK=<views>[,<seed>] runs the sweep once, on the first Visual mode frame
		private void RunRequestedOcclusionCheck()
		{
			if(!occlusioncheckpending) return;
			occlusioncheckpending = false;
			string spec = Environment.GetEnvironmentVariable("UDB_OCCLUSION_CHECK");
			if(string.IsNullOrEmpty(spec)) return;
			string[] parts = spec.Split(',');
			int views, seed = 1;
			if(!int.TryParse(parts[0], out views) || views <= 0) return;
			if(parts.Length > 1) int.TryParse(parts[1], out seed);
			RunOcclusionCheck(views, seed);
		}

		// Seeded views over the map, each culled with occlusion off and on; logs the summary and each missed surface
		internal OcclusionCheckResult RunOcclusionCheck(int views, int seed)
		{
			OcclusionCheckResult result = new OcclusionCheckResult();
			Stopwatch clock = Stopwatch.StartNew();
			VisualCamera camera = General.Map.VisualCamera;
			Vector3D savedpos = camera.Position;
			double savedxy = camera.AngleXY, savedz = camera.AngleZ;
			bool savedgeometry = processgeometry;
			processgeometry = true;
			HashSet<string> logged = new HashSet<string>();
			OcclusionCheckGrid grid = new OcclusionCheckGrid();

			try
			{
				List<Vector3D[]> list = OcclusionCheckViews(views, seed);
				for(int view = 0; view < list.Count; view++)
				{
					bool above = list[view][1].z > 0;
					camera.Position = list[view][0];
					camera.AngleXY = list[view][1].x;
					camera.AngleZ = list[view][1].y;
					camera.ProcessMovement(new Vector3D());
					renderer.PositionAndLookAt(camera.Position, camera.Target, GetLowestGeometryHeight());

					// The unculled list, then the culled one
					occlusionforcedoff = true;
					DoCulling();
					occlusionforcedoff = false;
					List<VisualGeometry> offgeometry = visiblegeometry;
					DoCulling();
					result.Views++;
					if(above) result.Above++;
					if(!occluding)
					{
						result.Off++;
						if(!above)
						{
							result.OffInSlab++;
							Sector cs = blockmap.GetSectorAt(camera.Position);
							if(!General.Settings.VisualOcclusionCulling) result.OffSetting++;
							else if(cs == null) result.OffNoSector++;
							else if(occlusion.Tripped) result.OffTripped++;
							else if(!occlusion.IsSealed(cs.Index)) result.OffCamUnsealed++;
							else
							{
								result.OffSlab++;
								if(cs.CeilHeight <= cs.FloorHeight) result.OffClosed++;
							}
						}
						continue;
					}

					HashSet<VisualGeometry> ongeometry = new HashSet<VisualGeometry>(visiblegeometry);
					CheckView(grid, view, offgeometry, ongeometry, result, logged);
				}
			}
			finally
			{
				occlusionforcedoff = false;
				processgeometry = savedgeometry;
				camera.Position = savedpos;
				camera.AngleXY = savedxy;
				camera.AngleZ = savedz;
				camera.ProcessMovement(new Vector3D());
				renderer.PositionAndLookAt(camera.Position, camera.Target, GetLowestGeometryHeight());
			}

			if(occlusiontopology != null)
			{
				occlusiontopology.Begin(General.Map.Map, blockmap);
				double f, c;
				for(int i = 0; i < General.Map.Map.Sectors.Count; i++)
					if(!occlusiontopology.GetSealedPlanes(i, out f, out c)) result.Unsealed++;
			}
			result.Seconds = clock.Elapsed.TotalSeconds;
			General.WriteLogLine(result.Summary);
			foreach(string line in result.MissLines) General.WriteLogLine(line);
			return result;
		}

		// Seeded views: { position, (anglexy, anglez, 1 when above the map or outside it) }. Positions are things and random
		// points in sectors, at eye height, anywhere in the slab, or above the map; yaw is any, pitch up to 80 degrees.
		internal List<Vector3D[]> OcclusionCheckViews(int views, int seed)
		{
			Random rng = new Random(seed);
			List<Vector2D> spots = new List<Vector2D>(General.Map.Map.Things.Count);
			foreach(Thing t in General.Map.Map.Things) spots.Add(new Vector2D(t.Position.x, t.Position.y));
			List<Sector> sectors = new List<Sector>(General.Map.Map.Sectors);
			double top = double.NegativeInfinity;
			foreach(Sector s in sectors) top = Math.Max(top, s.CeilHeight);
			List<Vector3D[]> result = new List<Vector3D[]>(views);

			for(int view = 0; view < views && sectors.Count > 0; view++)
			{
				Vector2D xy = new Vector2D();
				Sector sector = null;
				for(int attempt = 0; attempt < 10 && sector == null; attempt++)
				{
					if(view % 2 == 0 && attempt == 0 && spots.Count > 0) xy = spots[rng.Next(spots.Count)];
					else xy = RandomPointIn(sectors[rng.Next(sectors.Count)], rng);
					sector = blockmap.GetSectorAt(xy);
				}

				int kind = view % 10;
				bool above = kind == 9 || sector == null;
				double z;
				if(above) z = (double.IsInfinity(top) ? 0 : top) + 64 + rng.NextDouble() * 448;
				else if(kind < 6) z = sector.FloorHeight + Math.Min(CHECK_EYE_HEIGHT, (sector.CeilHeight - sector.FloorHeight) * 0.5);
				else z = sector.FloorHeight + (sector.CeilHeight - sector.FloorHeight) * (0.05 + 0.9 * rng.NextDouble());

				double anglexy = rng.NextDouble() * Angle2D.PI2;
				double anglez = Angle2D.PI + (rng.NextDouble() * 2.0 - 1.0) * CHECK_MAX_PITCH;
				result.Add(new[] { new Vector3D(xy.x, xy.y, z), new Vector3D(anglexy, anglez, above ? 1 : 0) });
			}
			return result;
		}

		// For the A/B check: which of these viewport pixels an occlusion miss explains. Each pixel gets a 3x3 of rays over its
		// area; a pixel none of them misses shows a surface the exact geometry hides (a crack between drawn walls).
		internal int CountOcclusionMissPixels(IList<System.Drawing.Point> pixels, int width, int height)
		{
			VisualCamera camera = General.Map.VisualCamera;
			camera.ProcessMovement(new Vector3D());
			renderer.PositionAndLookAt(camera.Position, camera.Target, GetLowestGeometryHeight());
			occlusionforcedoff = true;
			DoCulling();
			occlusionforcedoff = false;
			List<VisualGeometry> offgeometry = visiblegeometry;
			DoCulling();
			if(!occluding) return 0;

			Vector3D cam = camera.Position;
			Vector3D forward = Vector3D.FromAngleXYZ(camera.AngleXY, camera.AngleZ).GetNormal();
			Vector3D right = Vector3D.CrossProduct(forward, new Vector3D(0, 0, 1)).GetNormal();
			Vector3D up = Vector3D.CrossProduct(right, forward).GetNormal();
			ProjectedFrustum2D f = renderer.GeometryFrustum2D;
			double tanx = Math.Tan(f.Fov * 0.5), tany = Math.Tan(f.FovY * 0.5);
			double reach = (General.Settings.ViewDistance + 256.0) * Math.Sqrt(1.0 + tanx * tanx + tany * tany);
			OcclusionCheckGrid grid = new OcclusionCheckGrid();
			grid.Build(offgeometry, new HashSet<VisualGeometry>(visiblegeometry), cam, IsCheckOccluder);
			OcclusionCheckResult scratch = new OcclusionCheckResult();
			HashSet<int> missed = new HashSet<int>();

			int count = 0;
			foreach(System.Drawing.Point p in pixels)
			{
				int before = scratch.Misses;
				for(int k = 0; k < 9; k++)
				{
					double sx = ((p.X + 0.1 + 0.4 * (k % 3)) / width * 2.0 - 1.0) * tanx;
					double sy = (1.0 - (p.Y + 0.1 + 0.4 * (k / 3)) / height * 2.0) * tany;
					CastCheckRay(grid, cam, (forward + right * sx + up * sy).GetNormal(), reach, forward, f.Near, scratch, missed);
				}
				if(scratch.Misses > before) count++;
			}
			return count;
		}

		// A point of the sector's bounding box inside it, or its centre when none is found quickly
		private static Vector2D RandomPointIn(Sector s, Random rng)
		{
			System.Drawing.RectangleF b = s.BBox;
			for(int i = 0; i < 20; i++)
			{
				Vector2D p = new Vector2D(b.Left + rng.NextDouble() * b.Width, b.Top + rng.NextDouble() * b.Height);
				if(s.Intersect(p)) return p;
			}
			return new Vector2D(b.Left + b.Width * 0.5, b.Top + b.Height * 0.5);
		}

		// Rays through a grid over the rendered frustum and at points of every dropped surface
		private void CheckView(OcclusionCheckGrid grid, int view, List<VisualGeometry> offgeometry, HashSet<VisualGeometry> ongeometry,
			OcclusionCheckResult result, HashSet<string> logged)
		{
			VisualCamera camera = General.Map.VisualCamera;
			Vector3D cam = camera.Position;
			Vector3D forward = Vector3D.FromAngleXYZ(camera.AngleXY, camera.AngleZ).GetNormal();
			Vector3D right = Vector3D.CrossProduct(forward, new Vector3D(0, 0, 1)).GetNormal();
			Vector3D up = Vector3D.CrossProduct(right, forward).GetNormal();
			ProjectedFrustum2D f = renderer.GeometryFrustum2D;
			double tanx = Math.Tan(f.Fov * 0.5), tany = Math.Tan(f.FovY * 0.5);
			double near = f.Near;
			double reach = (General.Settings.ViewDistance + 256.0) * Math.Sqrt(1.0 + tanx * tanx + tany * tany);

			grid.Build(offgeometry, ongeometry, cam, IsCheckOccluder);
			result.Dropped += grid.DroppedCount;
			HashSet<int> missed = new HashSet<int>();

			for(int gy = 0; gy < CHECK_GRID_Y; gy++)
			{
				double sy = ((gy + 0.5) / CHECK_GRID_Y * 2.0 - 1.0) * tany;
				for(int gx = 0; gx < CHECK_GRID_X; gx++)
				{
					double sx = ((gx + 0.5) / CHECK_GRID_X * 2.0 - 1.0) * tanx;
					Vector3D dir = (forward + right * sx + up * sy).GetNormal();
					CastCheckRay(grid, cam, dir, reach, forward, near, result, missed);
				}
			}

			// Points just inside each corner, edge middle and the centre of a dropped surface's triangles
			for(int item = 0; item < grid.ItemCount; item++)
			{
				if(!grid.IsDropped(item)) continue;
				int first = grid.FirstTriangle(item), count = grid.TriangleCount(item);
				int step = Math.Max(1, count / CHECK_MAX_SAMPLED_TRIANGLES);
				for(int t = first; t < first + count; t += step)
				{
					Vector3D a, b, c;
					grid.GetTriangle(t, out a, out b, out c);
					Vector3D centre = (a + b + c) / 3.0;
					foreach(Vector3D p in new[] { a, b, c, (a + b) * 0.5, (b + c) * 0.5, (c + a) * 0.5, centre })
					{
						Vector3D target = centre + (p - centre) * 0.98;
						Vector3D v = target - cam;
						double depth = Vector3D.DotProduct(v, forward);
						if(depth <= near) continue;
						if(Math.Abs(Vector3D.DotProduct(v, right)) > depth * tanx || Math.Abs(Vector3D.DotProduct(v, up)) > depth * tany) continue;
						double dist = v.GetLength();
						CastCheckRay(grid, cam, v / dist, dist * (1.0 + 1e-6) + 0.01, forward, near, result, missed);
					}
				}
			}

			result.MissedSurfaces += missed.Count;
			foreach(int item in missed)
			{
				VisualGeometry g = grid.Item(item);
				string what = g.Sidedef != null ? "sidedef " + g.Sidedef.Index + " " + g.GeometryType
					: "sector " + (g.Sector != null ? g.Sector.Sector.Index.ToString() : "?") + " " + g.GeometryType;
				if(result.MissLines.Count >= CHECK_MAX_MISS_LINES || !logged.Add(what)) continue;
				result.MissLines.Add("Occlusion miss: " + what + " view " + view + " camera " + cam.x.ToString("0.#") + "," + cam.y.ToString("0.#")
					+ "," + cam.z.ToString("0.#") + " anglexy " + camera.AngleXY.ToString("0.####") + " anglez " + camera.AngleZ.ToString("0.####"));
			}
		}

		private static void CastCheckRay(OcclusionCheckGrid grid, Vector3D from, Vector3D dir, double reach, Vector3D forward, double near,
			OcclusionCheckResult result, HashSet<int> missed)
		{
			result.Rays++;
			int item;
			bool hit;
			if(grid.Cast(from, dir, reach, Vector3D.DotProduct(dir, forward), near, out item, out hit))
			{
				result.Misses++;
				missed.Add(item);
			}
			if(!hit) result.NoHit++;
		}

		// Opaque in every texel and drawn with depth write: a sealed sector's base flats, uppers, lowers and one-sided middles.
		// Anything else is seen through, so the sweep looks past it.
		private bool IsCheckOccluder(VisualGeometry g)
		{
			if(g.RenderPass != RenderPass.Solid || g.Sector == null || !occlusion.IsSealed(g.Sector.Sector.Index)) return false;
			switch(g.GeometryType)
			{
				case VisualGeometryType.FLOOR:
				case VisualGeometryType.CEILING:
					return g.Sidedef == null;
				case VisualGeometryType.WALL_UPPER:
				case VisualGeometryType.WALL_LOWER:
					return true;
				case VisualGeometryType.WALL_MIDDLE:
					return g.Sidedef != null && g.Sidedef.Other == null;
				default:
					return false;
			}
		}

		#endregion
	}

	// The camera-facing triangles of one view's drawn surfaces, binned in a 2D grid for ray marching
	internal sealed class OcclusionCheckGrid
	{
		private const int MAX_CELLS = 1 << 20;

		private readonly List<VisualGeometry> items = new List<VisualGeometry>();
		private readonly List<bool> occluder = new List<bool>();
		private readonly List<bool> dropped = new List<bool>();
		private readonly List<int> itemfirst = new List<int>();
		private readonly List<int> itemcount = new List<int>();
		private readonly List<double> tri = new List<double>(); // 9 per triangle: a, b - a, c - a
		private readonly List<int> triitem = new List<int>();
		private int[] cellstart = new int[0];
		private int[] celltris = new int[0];
		private int[] mailbox = new int[0];
		private int raystamp;
		private double minx, miny, cell;
		private int nx, ny;

		public int ItemCount { get { return items.Count; } }
		public int DroppedCount { get; private set; }
		public VisualGeometry Item(int i) { return items[i]; }
		public bool IsDropped(int i) { return dropped[i]; }
		public int FirstTriangle(int i) { return itemfirst[i]; }
		public int TriangleCount(int i) { return itemcount[i]; }

		public void GetTriangle(int t, out Vector3D a, out Vector3D b, out Vector3D c)
		{
			int o = t * 9;
			a = new Vector3D(tri[o], tri[o + 1], tri[o + 2]);
			b = a + new Vector3D(tri[o + 3], tri[o + 4], tri[o + 5]);
			c = a + new Vector3D(tri[o + 6], tri[o + 7], tri[o + 8]);
		}

		// Keeps the triangles the GPU draws from this camera (back faces are culled clockwise), skipping translucent passes
		public void Build(List<VisualGeometry> drawn, HashSet<VisualGeometry> kept, Vector3D cam, Func<VisualGeometry, bool> isoccluder)
		{
			items.Clear(); occluder.Clear(); dropped.Clear(); itemfirst.Clear(); itemcount.Clear(); tri.Clear(); triitem.Clear();
			DroppedCount = 0;
			HashSet<VisualGeometry> seen = new HashSet<VisualGeometry>();
			minx = miny = double.PositiveInfinity;
			double maxx = double.NegativeInfinity, maxy = double.NegativeInfinity;

			foreach(VisualGeometry g in drawn)
			{
				if(g.Triangles <= 0 || g.Vertices == null || !seen.Add(g)) continue;
				if(g.RenderPass == RenderPass.Alpha || g.RenderPass == RenderPass.Additive) continue;
				int first = triitem.Count;
				WorldVertex[] v = g.Vertices;
				for(int t = 0; t < g.Triangles && t * 3 + 2 < v.Length; t++)
				{
					WorldVertex p1 = v[t * 3], p2 = v[t * 3 + 1], p3 = v[t * 3 + 2];
					double ux = p2.x - p1.x, uy = p2.y - p1.y, uz = p2.z - p1.z;
					double wx = p3.x - p1.x, wy = p3.y - p1.y, wz = p3.z - p1.z;

					// The face normal VisualGeometry lights with points to the drawn side
					double nx_ = -(uy * wz - uz * wy), ny_ = -(uz * wx - ux * wz), nz_ = -(ux * wy - uy * wx);
					if(nx_ * (cam.x - p1.x) + ny_ * (cam.y - p1.y) + nz_ * (cam.z - p1.z) <= 0) continue;

					tri.Add(p1.x); tri.Add(p1.y); tri.Add(p1.z);
					tri.Add(ux); tri.Add(uy); tri.Add(uz);
					tri.Add(wx); tri.Add(wy); tri.Add(wz);
					triitem.Add(items.Count);
					minx = Math.Min(minx, Math.Min(p1.x, Math.Min(p2.x, p3.x)));
					miny = Math.Min(miny, Math.Min(p1.y, Math.Min(p2.y, p3.y)));
					maxx = Math.Max(maxx, Math.Max(p1.x, Math.Max(p2.x, p3.x)));
					maxy = Math.Max(maxy, Math.Max(p1.y, Math.Max(p2.y, p3.y)));
				}
				if(triitem.Count == first) continue;
				bool isdropped = !kept.Contains(g);
				if(isdropped) DroppedCount++;
				items.Add(g);
				occluder.Add(isoccluder(g));
				dropped.Add(isdropped);
				itemfirst.Add(first);
				itemcount.Add(triitem.Count - first);
			}

			int tris = triitem.Count;
			if(tris == 0) { nx = ny = 0; return; }
			cell = 64.0;
			while(Math.Ceiling((maxx - minx) / cell + 1) * Math.Ceiling((maxy - miny) / cell + 1) > MAX_CELLS) cell *= 2.0;
			nx = (int)Math.Floor((maxx - minx) / cell) + 1;
			ny = (int)Math.Floor((maxy - miny) / cell) + 1;
			if(cellstart.Length < nx * ny + 1) cellstart = new int[nx * ny + 1];
			Array.Clear(cellstart, 0, nx * ny + 1);
			if(mailbox.Length < tris) mailbox = new int[tris];
			Array.Clear(mailbox, 0, tris);
			raystamp = 0;

			// Counting sort of triangles into the cells their bounding boxes cover
			for(int pass = 0; pass < 2; pass++)
			{
				int total = 0;
				if(pass == 1)
				{
					for(int i = 0; i < nx * ny; i++) { int c = cellstart[i]; cellstart[i] = total; total += c; }
					cellstart[nx * ny] = total;
					if(celltris.Length < total) celltris = new int[total];
				}
				int[] fill = pass == 1 ? (int[])cellstart.Clone() : null;
				for(int t = 0; t < tris; t++)
				{
					int o = t * 9;
					double ax = tri[o], ay = tri[o + 1];
					double bx = ax + tri[o + 3], by = ay + tri[o + 4], cx = ax + tri[o + 6], cy = ay + tri[o + 7];
					int x0 = CellX(Math.Min(ax, Math.Min(bx, cx))), x1 = CellX(Math.Max(ax, Math.Max(bx, cx)));
					int y0 = CellY(Math.Min(ay, Math.Min(by, cy))), y1 = CellY(Math.Max(ay, Math.Max(by, cy)));
					for(int y = y0; y <= y1; y++)
						for(int x = x0; x <= x1; x++)
						{
							if(pass == 0) cellstart[y * nx + x]++;
							else celltris[fill[y * nx + x]++] = t;
						}
				}
			}
		}

		private int CellX(double x) { return Math.Max(0, Math.Min(nx - 1, (int)Math.Floor((x - minx) / cell))); }
		private int CellY(double y) { return Math.Max(0, Math.Min(ny - 1, (int)Math.Floor((y - miny) / cell))); }

		// Marches the ray front to back. True (a miss) when the nearest occluder hit is a dropped surface, or a dropped
		// surface the ray sees through lies in front of it. Hits nearer than the near plane are clipped away.
		public bool Cast(Vector3D o, Vector3D d, double reach, double depthperunit, double near, out int misseditem, out bool anyhit)
		{
			misseditem = -1;
			anyhit = false;
			if(nx == 0) return false;
			raystamp++;
			double besttocc = reach, besttdrop = double.PositiveInfinity;
			int bestocc = -1, bestdrop = -1;

			// Clip the 2D ray to the grid
			double maxx = minx + nx * cell, maxy = miny + ny * cell;
			double t0 = 0, t1 = reach;
			if(!ClipSlab(o.x, d.x, minx, maxx, ref t0, ref t1) || !ClipSlab(o.y, d.y, miny, maxy, ref t0, ref t1)) return false;

			double px = o.x + d.x * t0, py = o.y + d.y * t0;
			int cx = CellX(px), cy = CellY(py);
			int stepx = d.x > 0 ? 1 : -1, stepy = d.y > 0 ? 1 : -1;
			const double TINY = 1e-12;
			double tdx = Math.Abs(d.x) > TINY ? cell / Math.Abs(d.x) : double.PositiveInfinity;
			double tdy = Math.Abs(d.y) > TINY ? cell / Math.Abs(d.y) : double.PositiveInfinity;
			double tnextx = Math.Abs(d.x) > TINY ? t0 + ((d.x > 0 ? minx + (cx + 1) * cell : minx + cx * cell) - px) / d.x : double.PositiveInfinity;
			double tnexty = Math.Abs(d.y) > TINY ? t0 + ((d.y > 0 ? miny + (cy + 1) * cell : miny + cy * cell) - py) / d.y : double.PositiveInfinity;

			while(true)
			{
				double texit = Math.Min(Math.Min(tnextx, tnexty), t1);
				int c = cy * nx + cx;
				for(int i = cellstart[c]; i < cellstart[c + 1]; i++)
				{
					int t = celltris[i];
					if(mailbox[t] == raystamp) continue;
					mailbox[t] = raystamp;
					double u;
					if(!Intersect(t, o, d, out u) || u > reach || u * depthperunit < near) continue;
					anyhit = true;
					int item = triitem[t];
					if(occluder[item]) { if(u < besttocc) { besttocc = u; bestocc = item; } }
					else if(dropped[item] && u < besttdrop) { besttdrop = u; bestdrop = item; }
				}

				// Nothing beyond this cell can be nearer than an occluder hit inside it
				if(bestocc >= 0 && besttocc <= texit) break;
				if(texit >= t1) break;
				if(tnextx < tnexty) { cx += stepx; tnextx += tdx; if(cx < 0 || cx >= nx) break; }
				else { cy += stepy; tnexty += tdy; if(cy < 0 || cy >= ny) break; }
			}

			if(bestdrop >= 0 && besttdrop < besttocc) { misseditem = bestdrop; return true; }
			if(bestocc >= 0 && dropped[bestocc]) { misseditem = bestocc; return true; }
			return false;
		}

		private static bool ClipSlab(double o, double d, double lo, double hi, ref double t0, ref double t1)
		{
			if(Math.Abs(d) < 1e-12) return o >= lo && o <= hi;
			double a = (lo - o) / d, b = (hi - o) / d;
			if(a > b) { double s = a; a = b; b = s; }
			t0 = Math.Max(t0, a);
			t1 = Math.Min(t1, b);
			return t0 <= t1;
		}

		// Moller-Trumbore, both windings (back faces were dropped in Build), with a hair of slack on the edges
		private bool Intersect(int t, Vector3D o, Vector3D d, out double u)
		{
			const double EDGE = 1e-7;
			u = 0;
			int k = t * 9;
			double e1x = tri[k + 3], e1y = tri[k + 4], e1z = tri[k + 5];
			double e2x = tri[k + 6], e2y = tri[k + 7], e2z = tri[k + 8];
			double px = d.y * e2z - d.z * e2y, py = d.z * e2x - d.x * e2z, pz = d.x * e2y - d.y * e2x;
			double det = e1x * px + e1y * py + e1z * pz;
			if(Math.Abs(det) < 1e-12) return false;
			double inv = 1.0 / det;
			double sx = o.x - tri[k], sy = o.y - tri[k + 1], sz = o.z - tri[k + 2];
			double b1 = (sx * px + sy * py + sz * pz) * inv;
			if(b1 < -EDGE || b1 > 1.0 + EDGE) return false;
			double qx = sy * e1z - sz * e1y, qy = sz * e1x - sx * e1z, qz = sx * e1y - sy * e1x;
			double b2 = (d.x * qx + d.y * qy + d.z * qz) * inv;
			if(b2 < -EDGE || b1 + b2 > 1.0 + EDGE) return false;
			u = (e2x * qx + e2y * qy + e2z * qz) * inv;
			return u > 1e-9;
		}
	}
}
