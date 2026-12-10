#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	internal static class VertexHeights
	{
		// The height an unset vertex shows: the highest adjacent floor, or the lowest adjacent ceiling
		public static int DefaultHeight(Vertex v, bool ceiling)
		{
			bool found = false;
			int height = 0;
			foreach(Linedef ld in v.Linedefs)
			{
				foreach(Sidedef sd in new[] { ld.Front, ld.Back })
				{
					if(sd == null || sd.Sector == null) continue;
					int h = ceiling ? sd.Sector.CeilHeight : sd.Sector.FloorHeight;
					if(!found || (ceiling ? h < height : h > height)) height = h;
					found = true;
				}
			}
			return height;
		}
	}

	// Records each element once per stroke, so undo restores it without a record per tick
	internal sealed class SculptRecorder
	{
		private readonly HashSet<MapElement> recorded = new HashSet<MapElement>();
		private readonly HashSet<Thing> created = new HashSet<Thing>();

		public ICollection<Thing> Created { get { return created; } }

		// write must change the element; the first change is recorded, later ones and created things are not
		public void Write(MapElement e, Action write)
		{
			Thing t = e as Thing;
			bool ignore = (t != null && created.Contains(t)) || recorded.Contains(e);
			bool old = General.Map.UndoRedo.IgnorePropChanges;
			try
			{
				if(ignore) General.Map.UndoRedo.IgnorePropChanges = true;
				write();
			}
			finally
			{
				General.Map.UndoRedo.IgnorePropChanges = old;
			}
			if(!ignore) recorded.Add(e);
		}

		public void Unrecorded(Action write)
		{
			bool old = General.Map.UndoRedo.IgnorePropChanges;
			try
			{
				General.Map.UndoRedo.IgnorePropChanges = true;
				write();
			}
			finally
			{
				General.Map.UndoRedo.IgnorePropChanges = old;
			}
		}

		public void AddCreated(Thing t) { created.Add(t); }
	}

	// Where a map keeps terrain vertex heights: UDMF vertex fields, or vertex height things
	internal abstract class VertexHeightSource
	{
		public const string FLOOR_CLASS = "$vertexfloorz";   // 1504
		public const string CEILING_CLASS = "$vertexceilingz"; // 1505
		public const string UNAVAILABLE = "Terrain sculpting needs UDMF vertex heights or vertex height things";

		// Vertex height things standing exactly on each vertex, per plane
		protected readonly Dictionary<Vertex, List<Thing>> floorthings = new Dictionary<Vertex, List<Thing>>();
		protected readonly Dictionary<Vertex, List<Thing>> ceilingthings = new Dictionary<Vertex, List<Thing>>();

		public abstract string Name { get; }

		public static VertexHeightSource For(MapManager map)
		{
			if(map == null) return null;
			if(map.UDMF && map.Config.VertexHeightSupport) return new UdmfVertexHeightSource();
			if(!map.FormatInterface.HasThingHeight) return null;
			int floortype = FindType(map, FLOOR_CLASS), ceilingtype = FindType(map, CEILING_CLASS);
			if(floortype == 0 && ceilingtype == 0) return null;
			return new ThingVertexHeightSource(floortype, ceilingtype);
		}

		public static int FindType(MapManager map, string classname)
		{
			foreach(KeyValuePair<int, ThingTypeInfo> pair in map.Config.ThingTypes)
				if(string.Equals(pair.Value.ClassName, classname, StringComparison.OrdinalIgnoreCase)) return pair.Key;
			return 0;
		}

		// Finds the vertex height things on the given vertices; called once per stroke
		public void Begin(ICollection<Vertex> verts)
		{
			floorthings.Clear();
			ceilingthings.Clear();
			Dictionary<Vector2D, Vertex> bypos = new Dictionary<Vector2D, Vertex>(verts.Count);
			foreach(Vertex v in verts) bypos[Key(v.Position)] = v;

			foreach(Thing t in General.Map.Map.Things)
			{
				ThingTypeInfo info;
				if(!General.Map.Config.ThingTypes.TryGetValue(t.Type, out info) || info.ClassName == null) continue;
				string cls = info.ClassName.ToLowerInvariant();
				if(cls != FLOOR_CLASS && cls != CEILING_CLASS) continue;
				Vertex v;
				if(!bypos.TryGetValue(Key(t.Position), out v)) continue;
				Add(cls == CEILING_CLASS ? ceilingthings : floorthings, v, t);
			}
		}

		// Vector2D hashes its bits, so -0 and 0 would differ
		private static Vector2D Key(Vector2D p) { return new Vector2D(p.x + 0.0, p.y + 0.0); }

		protected static void Add(Dictionary<Vertex, List<Thing>> lookup, Vertex v, Thing t)
		{
			List<Thing> list;
			if(!lookup.TryGetValue(v, out list)) lookup[v] = list = new List<Thing>(1);
			list.Add(t);
		}

		protected List<Thing> ThingsAt(Vertex v, bool ceiling)
		{
			List<Thing> list;
			return (ceiling ? ceilingthings : floorthings).TryGetValue(v, out list) ? list : null;
		}

		// The vertex's own height for the plane, NaN when it has none
		public abstract double Get(Vertex v, bool ceiling);

		// Whether Set can write this vertex now (a new thing needs room under the map's thing limit)
		public virtual bool CanSet(Vertex v, bool ceiling) { return true; }

		// Writes a height; false when the source can't (the thing limit)
		public abstract bool Set(Vertex v, bool ceiling, int value, SculptRecorder rec);

		// Moves the vertex height things on a vertex to a value
		protected static void MoveThings(List<Thing> things, int value, SculptRecorder rec)
		{
			if(things == null) return;
			foreach(Thing t in things)
			{
				if(t.Position.z == value) continue;
				Thing th = t;
				rec.Write(th, () => th.Move(new Vector3D(th.Position.x, th.Position.y, value)));
			}
		}
	}

	internal sealed class UdmfVertexHeightSource : VertexHeightSource
	{
		public override string Name { get { return "UDMF vertex heights"; } }

		public override double Get(Vertex v, bool ceiling)
		{
			return ceiling ? v.ZCeiling : v.ZFloor;
		}

		public override bool Set(Vertex v, bool ceiling, int value, SculptRecorder rec)
		{
			if(Get(v, ceiling) != value)
			{
				if(ceiling) rec.Write(v, () => v.ZCeiling = value);
				else rec.Write(v, () => v.ZFloor = value);
			}

			// A thing on the vertex follows, so deleting either later doesn't bring back an old height
			MoveThings(ThingsAt(v, ceiling), value, rec);
			return true;
		}
	}

	internal sealed class ThingVertexHeightSource : VertexHeightSource
	{
		private readonly int floortype, ceilingtype;

		public override string Name { get { return "vertex height things"; } }

		// Things this source made in the current stroke, for the caller's effect hookup
		public readonly List<Thing> NewThings = new List<Thing>();

		public ThingVertexHeightSource(int floortype, int ceilingtype)
		{
			this.floortype = floortype;
			this.ceilingtype = ceilingtype;
		}

		public bool Supports(bool ceiling) { return (ceiling ? ceilingtype : floortype) != 0; }

		public override double Get(Vertex v, bool ceiling)
		{
			List<Thing> things = ThingsAt(v, ceiling);
			return (things != null && things.Count > 0) ? things[0].Position.z : double.NaN;
		}

		// Thing heights are 16-bit in Hexen-format maps
		public static int Clamp(int value) { return Math.Max(short.MinValue, Math.Min(short.MaxValue, value)); }

		public override bool CanSet(Vertex v, bool ceiling)
		{
			List<Thing> things = ThingsAt(v, ceiling);
			if(things != null && things.Count > 0) return true;
			return Supports(ceiling) && General.Map.Map.Things.Count < General.Map.FormatInterface.MaxThings;
		}

		public override bool Set(Vertex v, bool ceiling, int value, SculptRecorder rec)
		{
			value = Clamp(value);
			List<Thing> things = ThingsAt(v, ceiling);
			if(things != null && things.Count > 0)
			{
				MoveThings(things, value, rec);
				return true;
			}

			int type = ceiling ? ceilingtype : floortype;
			if(type == 0) return false;
			Thing t = General.Map.Map.CreateThing();
			if(t == null) return false;

			// Clean settings of the vertex type, exactly on the vertex: no default-thing args, no grid snap
			rec.AddCreated(t);
			rec.Unrecorded(() =>
			{
				General.Settings.ApplyCleanThingSettings(t, type);
				t.Move(new Vector3D(v.Position.x, v.Position.y, value));
				t.UpdateConfiguration();
			});
			Add(ceiling ? ceilingthings : floorthings, v, t);
			NewThings.Add(t);
			return true;
		}
	}
}
