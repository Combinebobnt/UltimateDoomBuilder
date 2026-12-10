#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.VisualModes;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// The terrain a stroke can shape, built from the map once per stroke
	internal sealed class TerrainMap
	{
		public TerrainGraph Graph;
		public Vertex[] Vertices;
		public Dictionary<Vertex, int> Index;
		public Sector[][] Incident;          // every sector on a linedef at the vertex
		public HashSet<Sector> Terrain;      // the 3-sided sectors
		public Dictionary<Sector, List<Thing>> SectorThings;

		public int Count { get { return Vertices.Length; } }

		public static TerrainMap Build(MapSet map)
		{
			TerrainMap tm = new TerrainMap();
			tm.Terrain = new HashSet<Sector>();
			tm.Index = new Dictionary<Vertex, int>();
			List<Vertex> verts = new List<Vertex>();
			foreach(Sector s in map.Sectors)
			{
				if(s.IsDisposed || s.Sidedefs.Count != 3) continue;
				tm.Terrain.Add(s);
				foreach(Sidedef sd in s.Sidedefs)
				{
					foreach(Vertex v in new[] { sd.Line.Start, sd.Line.End })
					{
						if(tm.Index.ContainsKey(v)) continue;
						tm.Index[v] = verts.Count;
						verts.Add(v);
					}
				}
			}

			tm.Vertices = verts.ToArray();
			int n = verts.Count;
			Vector2D[] positions = new Vector2D[n];
			int[][] neighbours = new int[n][];
			bool[] edge = new bool[n];
			tm.Incident = new Sector[n][];
			List<int> nb = new List<int>();
			HashSet<Sector> inc = new HashSet<Sector>();
			for(int i = 0; i < n; i++)
			{
				Vertex v = verts[i];
				positions[i] = v.Position;
				nb.Clear();
				inc.Clear();
				foreach(Linedef ld in v.Linedefs)
				{
					Vertex other = ld.Start == v ? ld.End : ld.Start;
					int j;
					if(tm.Index.TryGetValue(other, out j) && j != i && !nb.Contains(j)) nb.Add(j);
					if(ld.Front == null || ld.Back == null) edge[i] = true;
					foreach(Sidedef sd in new[] { ld.Front, ld.Back })
					{
						if(sd == null || sd.Sector == null) continue;
						inc.Add(sd.Sector);
						if(!tm.Terrain.Contains(sd.Sector)) edge[i] = true;
					}
				}
				neighbours[i] = nb.ToArray();
				tm.Incident[i] = new Sector[inc.Count];
				inc.CopyTo(tm.Incident[i]);
			}
			tm.Graph = new TerrainGraph(positions, neighbours, edge);

			// Things standing on terrain move with it
			tm.SectorThings = new Dictionary<Sector, List<Thing>>();
			foreach(Thing t in map.Things)
			{
				if(t.Sector == null || !tm.Terrain.Contains(t.Sector)) continue;
				List<Thing> list;
				if(!tm.SectorThings.TryGetValue(t.Sector, out list)) tm.SectorThings[t.Sector] = list = new List<Thing>();
				list.Add(t);
			}
			return tm;
		}
	}

	// The terrain sculpt tool: LMB strokes in the current mode, RMB in its inverse, one undo level per stroke
	internal sealed class VisualSculptSession : IVisualToolSession
	{
		#region ================== Constants

		private const int RING_SEGMENTS = 48;
		private const double CENTRE_TICK = 16.0;

		#endregion

		#region ================== Variables

		private readonly BaseVisualMode mode;
		private readonly VertexHeightSource source;

		// Stroke state
		private bool stroking;
		private bool secondary;
		private SculptSettings strokesettings;
		private TerrainMap terrain;
		private bool planelocked;
		private bool ceiling;
		private double flattentarget;
		private double[] acc;
		private double[] start;
		private double[] bound;
		private bool[] written;
		private SculptRecorder recorder;
		private bool haveundo;
		private int ticket;
		private string halted;
		private HashSet<int> touched;
		private HashSet<int> keptedges;
		private double minwritten, maxwritten;

		#endregion

		#region ================== Properties

		public bool Stroking { get { return stroking; } }
		public VertexHeightSource Source { get { return source; } }
		private static SculptSettings Settings { get { return BuilderPlug.Me.SculptSettings; } }

		#endregion

		#region ================== Constructor

		public VisualSculptSession(BaseVisualMode mode, VertexHeightSource source)
		{
			this.mode = mode;
			this.source = source;
		}

		#endregion

		#region ================== Tool session

		public void PrimaryBegin() { BeginStroke(false); }
		public void PrimaryEnd() { if(stroking && !secondary) EndStroke(); }
		public void SecondaryBegin() { BeginStroke(true); }
		public void SecondaryEnd() { if(stroking && secondary) EndStroke(); }

		public void Process(long deltatime)
		{
			if(stroking) ApplyTick(deltatime / 1000.0);
		}

		public void End(string reason)
		{
			EndStroke();
			if(!string.IsNullOrEmpty(reason)) General.Interface.DisplayStatus(StatusType.Action, reason);
		}

		public void AddOverlay(List<Line3D> lines)
		{
			Vector2D c;
			bool ceil;
			double z;
			if(!GetHit(out c, out ceil, out z)) return;
			if(stroking && planelocked && ceil != ceiling) return;

			PixelColor color = General.Colors.Highlight;
			double r = Settings.Radius;
			Vector3D first = RingPoint(c, r, 0, ceil, z), prev = first;
			for(int k = 1; k <= RING_SEGMENTS; k++)
			{
				Vector3D p = (k == RING_SEGMENTS) ? first : RingPoint(c, r, k, ceil, z);
				lines.Add(new Line3D(prev, p, color, false));
				prev = p;
			}
			lines.Add(new Line3D(new Vector3D(c.x, c.y, z), new Vector3D(c.x, c.y, z + (ceil ? -CENTRE_TICK : CENTRE_TICK)), color, false));
		}

		#endregion

		#region ================== Stroke

		private void BeginStroke(bool rmb)
		{
			if(stroking) return;
			SculptSettings s = Settings.Clone();
			if(rmb)
			{
				SculptMode inverse = TerrainSculpt.Inverse(s.Mode);
				if(inverse == s.Mode)
				{
					General.Interface.DisplayStatus(StatusType.Warning, s.Mode + " has no inverse: hold the select button to " + s.Mode.ToString().ToLowerInvariant() + ".");
					return;
				}
				s.Mode = inverse;
			}

			terrain = TerrainMap.Build(General.Map.Map);
			if(terrain.Count == 0)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "No triangular sectors to sculpt.");
				terrain = null;
				return;
			}

			source.Begin(terrain.Vertices);
			ThingVertexHeightSource ts = source as ThingVertexHeightSource;
			if(ts != null) ts.NewThings.Clear();

			stroking = true;
			secondary = rmb;
			strokesettings = s;
			planelocked = false;
			recorder = new SculptRecorder();
			haveundo = false;
			ticket = 0;
			halted = null;
			touched = new HashSet<int>();
			keptedges = new HashSet<int>();
			minwritten = double.PositiveInfinity;
			maxwritten = double.NegativeInfinity;
			General.Interface.DisplayStatus(StatusType.Action, "Sculpting: " + s.Mode + ", radius " + s.Radius + ".");
		}

		// One brush step of dtseconds; the host check calls it directly with a fixed dt
		internal void ApplyTick(double dtseconds)
		{
			if(!stroking || halted != null) return;

			// Another action made an undo level mid-stroke: writing on would land in it
			if(haveundo && ticket > 0)
			{
				UndoSnapshot next = General.Map.UndoRedo.NextUndo;
				if(next == null || next.TicketID != ticket)
				{
					Halt("Sculpt stroke stopped: another edit was made. Release and press again to go on.");
					return;
				}
			}

			// The mode is fixed per stroke; brush size and speed follow the menu mid-stroke
			SculptSettings live = Settings;
			strokesettings.Radius = live.Radius;
			strokesettings.Speed = live.Speed;
			strokesettings.Falloff = live.Falloff;
			strokesettings.KeepEdges = live.KeepEdges;

			Vector2D c;
			bool ceil;
			double z;
			if(!GetHit(out c, out ceil, out z)) return;
			if(!planelocked) LockPlane(ceil, z);
			else if(ceil != ceiling) return;

			ThingVertexHeightSource things = source as ThingVertexHeightSource;
			if(things != null && !things.Supports(ceiling)) return;

			List<int> changed = TerrainSculpt.Tick(terrain.Graph, acc, c, strokesettings, dtseconds, flattentarget, bound, ceiling);
			if(strokesettings.KeepEdges) CountKeptEdges(c);
			if(changed.Count == 0) return;

			List<int> wrote = new List<int>();
			double lowest = double.PositiveInfinity;
			foreach(int i in changed)
			{
				int value;
				if(written[i]) value = (int)Math.Round(acc[i], MidpointRounding.AwayFromZero);
				else if(!TerrainSculpt.WriteValue(start[i], acc[i], out value)) continue;

				Vertex v = terrain.Vertices[i];
				double current = source.Get(v, ceiling);
				if(!double.IsNaN(current) && current == value) continue;

				if(!haveundo)
				{
					mode.PreActionForTool();
					ticket = General.Map.UndoRedo.CreateUndo("Sculpt terrain");
					haveundo = true;
				}

				ThingVertexHeightSource ts = source as ThingVertexHeightSource;
				int made = ts != null ? ts.NewThings.Count : 0;
				if(!source.Set(v, ceiling, value, recorder))
				{
					Halt("Sculpt stroke stopped: the map can't hold more things.");
					break;
				}
				if(ts != null && ts.NewThings.Count > made) HookNewThing(ts.NewThings[ts.NewThings.Count - 1], i);

				written[i] = true;
				touched.Add(i);
				wrote.Add(i);
				lowest = Math.Min(lowest, value);
				minwritten = Math.Min(minwritten, value);
				maxwritten = Math.Max(maxwritten, value);
			}

			if(wrote.Count > 0) Refresh(wrote, lowest);
		}

		public void EndStroke()
		{
			if(!stroking) return;
			stroking = false;

			if(haveundo)
			{
				ThingVertexHeightSource ts = source as ThingVertexHeightSource;
				if(ts != null && ts.NewThings.Count > 0)
				{
					// Restores the normal effect order after the hookup of new things
					mode.RebuildElementData();
					General.Map.ThingsFilter.Update();
				}
				General.Map.IsChanged = true;
				mode.InvalidateLowestSurfaceForTool();
				mode.UpdateChangedObjectsForTool(true);

				string status = "Sculpted " + touched.Count + " " + (ceiling ? "ceiling" : "floor") + " vertices (" + strokesettings.Mode + ")";
				if(keptedges.Count > 0) status += ", kept " + keptedges.Count + " edge vertices fixed";
				if(!double.IsInfinity(minwritten)) status += ", heights " + minwritten + " to " + maxwritten;
				status += ".";
				if(halted != null) status = halted + " " + status;
				General.Interface.DisplayStatus(halted != null ? StatusType.Warning : StatusType.Action, status);
			}
			else if(halted != null)
			{
				General.Interface.DisplayStatus(StatusType.Warning, halted);
			}

			terrain = null;
			acc = start = bound = null;
			written = null;
			recorder = null;
			touched = keptedges = null;
		}

		private void Halt(string reason)
		{
			halted = reason;
			General.Interface.DisplayStatus(StatusType.Warning, reason);
		}

		private void LockPlane(bool ceil, double z)
		{
			planelocked = true;
			ceiling = ceil;
			flattentarget = Math.Round(z, MidpointRounding.AwayFromZero);
			int n = terrain.Count;
			acc = new double[n];
			start = new double[n];
			bound = new double[n];
			written = new bool[n];
			for(int i = 0; i < n; i++)
			{
				Vertex v = terrain.Vertices[i];
				double h = source.Get(v, ceil);
				start[i] = acc[i] = double.IsNaN(h) ? VertexHeights.DefaultHeight(v, ceil) : h;
				double other = source.Get(v, !ceil);
				bound[i] = double.IsNaN(other) ? VertexHeights.DefaultHeight(v, !ceil) : other;
			}
		}

		private void CountKeptEdges(Vector2D c)
		{
			double rsq = strokesettings.Radius * strokesettings.Radius;
			TerrainGraph g = terrain.Graph;
			for(int i = 0; i < g.Count; i++)
				if(g.Edge[i] && (g.Positions[i] - c).GetLengthSq() < rsq) keptedges.Add(i);
		}

		// A created vertex height thing shapes its triangles at once, without a full effect rebuild
		private void HookNewThing(Thing t, int vertexindex)
		{
			mode.AddThingToBlockmapForTool(t);
			foreach(Sector s in terrain.Incident[vertexindex])
			{
				if(!terrain.Terrain.Contains(s)) continue;
				mode.GetSectorData(s).AddThingToVertexSlope(t, !ceiling);
			}
		}

		// Marks what the written vertices change and rebuilds it
		private void Refresh(List<int> wrote, double lowest)
		{
			HashSet<Sector> sectors = new HashSet<Sector>();
			foreach(int i in wrote)
				foreach(Sector s in terrain.Incident[i]) sectors.Add(s);

			foreach(Sector s in sectors)
			{
				// Off-screen sectors too, so they show their new planes when they come into view
				SectorData sd = mode.GetSectorDataEx(s);
				if(sd != null) sd.Reset(true);
				if(mode.VisualSectorExists(s)) ((BaseVisualSector)mode.GetVisualSector(s)).Changed = true;

				List<Thing> things;
				if(terrain.SectorThings.TryGetValue(s, out things))
					foreach(Thing t in things)
						if(mode.VisualThingExists(t)) ((BaseVisualThing)mode.GetVisualThing(t)).Changed = true;
			}

			foreach(int i in wrote) mode.UpdateVertexHandle(terrain.Vertices[i]);
			mode.UpdateChangedObjectsForTool(false);
			mode.LowerLowestSurfaceForTool(lowest);
		}

		#endregion

		#region ================== Aim

		// The brush centre, plane and height from the current aim: a sector's own floor or ceiling, a vertex handle or a vertex height thing
		private bool GetHit(out Vector2D centre, out bool ceil, out double z)
		{
			centre = new Vector2D();
			ceil = false;
			z = 0;
			VisualPickResult target = mode.PickResult;
			object picked = target.picked;
			if(picked == null) return false;

			VisualFloor floor = picked as VisualFloor;
			if(floor != null)
			{
				if(floor.ExtraFloor != null) return false;
				centre = target.hitpos;
				z = target.hitpos.z;
				return centre.IsFinite();
			}

			VisualCeiling ceilgeo = picked as VisualCeiling;
			if(ceilgeo != null)
			{
				if(ceilgeo.ExtraFloor != null) return false;
				centre = target.hitpos;
				ceil = true;
				z = target.hitpos.z;
				return centre.IsFinite();
			}

			VisualVertex vv = picked as VisualVertex;
			if(vv != null)
			{
				centre = vv.Vertex.Position;
				ceil = vv.CeilingVertex;
				double h = source.Get(vv.Vertex, ceil);
				z = double.IsNaN(h) ? VertexHeights.DefaultHeight(vv.Vertex, ceil) : h;
				return true;
			}

			BaseVisualThing vt = picked as BaseVisualThing;
			if(vt != null && vt.Thing != null)
			{
				ThingTypeInfo info;
				if(!General.Map.Config.ThingTypes.TryGetValue(vt.Thing.Type, out info) || info.ClassName == null) return false;
				string cls = info.ClassName.ToLowerInvariant();
				if(cls != VertexHeightSource.FLOOR_CLASS && cls != VertexHeightSource.CEILING_CLASS) return false;
				centre = vt.Thing.Position;
				ceil = cls == VertexHeightSource.CEILING_CLASS;
				z = vt.Thing.Position.z;
				return true;
			}

			return false;
		}

		private Vector3D RingPoint(Vector2D c, double r, int k, bool ceil, double fallback)
		{
			double a = Angle2D.PI2 * k / RING_SEGMENTS;
			Vector2D p = new Vector2D(c.x + r * Math.Cos(a), c.y + r * Math.Sin(a));
			double z = fallback;
			Sector s = mode.SectorAtForTool(p);
			if(s != null)
			{
				SectorData sd = mode.GetSectorData(s);
				if(!sd.Updated) sd.Update();
				z = (ceil ? sd.Ceiling : sd.Floor).plane.GetZ(p);
			}
			return new Vector3D(p.x, p.y, z);
		}

		#endregion
	}
}
