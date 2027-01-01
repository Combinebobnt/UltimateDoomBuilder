#region ================== Namespaces

using System;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.VisualModes;

#endregion

namespace CodeImp.DoomBuilder
{
	/// <summary>
	/// Lets plugins add events to the interaction timing log (Tools > Perf Trace). Every call does
	/// nothing while the log is off. Never pass texture, sector or thing names to Write.
	/// </summary>
	public static class InteractionTrace
	{
		public static bool Enabled { get { return InteractionLog.Enabled; } }

		/// <summary>
		/// Notes the surface a texture was copied from and the name the copy took, so the next texture change can
		/// say how it relates to it. The name is logged only as a number. extrafloor: the surface belongs to a 3D floor.
		/// </summary>
		public static void NoteTextureCopy(VisualGeometry g, string name, bool extrafloor)
		{
			if(!InteractionLog.Enabled || g == null) return;
			try
			{
				MapElement owner;
				int part;
				switch(g.GeometryType)
				{
					case VisualGeometryType.WALL_UPPER: owner = g.Sidedef; part = InteractionTexBatch.UPPER; break;
					case VisualGeometryType.WALL_MIDDLE:
					case VisualGeometryType.WALL_MIDDLE_3D: owner = g.Sidedef; part = InteractionTexBatch.MID; break;
					case VisualGeometryType.WALL_LOWER: owner = g.Sidedef; part = InteractionTexBatch.LOWER; break;
					case VisualGeometryType.FLOOR: owner = g.Sector != null ? g.Sector.Sector : null; part = InteractionTexBatch.FLOOR; break;
					case VisualGeometryType.CEILING: owner = g.Sector != null ? g.Sector.Sector : null; part = InteractionTexBatch.CEIL; break;
					default: return;
				}
				InteractionLog.TextureCopied(owner, part, name, extrafloor || g.GeometryType == VisualGeometryType.WALL_MIDDLE_3D);
			}
			catch(Exception) { }
		}

		/// <summary>
		/// Notes that a Visual mode texture paste starts with this many objects selected (0 for a paste on the aim).
		/// </summary>
		public static void NoteTexturePaste(int selected)
		{
			if(InteractionLog.Enabled) InteractionLog.TexturePasting(selected);
		}

		/// <summary>
		/// Writes one event line; fields alternate key and value.
		/// </summary>
		public static void Write(string ev, params string[] fields)
		{
			if(InteractionLog.Enabled) InteractionLog.Write(ev, fields);
		}
	}
}
