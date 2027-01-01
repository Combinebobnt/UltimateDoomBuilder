using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;

namespace CodeImp.DoomBuilder.Collab
{
	// Element to state and state to element: the editor side of the codec
	internal static partial class ImageCodec
	{
		#region ================== Capture

		public static ElementState Capture(MapElement e)
		{
			if(e is Vertex) return Capture((Vertex)e);
			if(e is Linedef) return Capture((Linedef)e);
			if(e is Sidedef) return Capture((Sidedef)e);
			if(e is Sector) return Capture((Sector)e);
			if(e is Thing) return Capture((Thing)e);
			throw new ArgumentException("Not a map element: " + e);
		}

		public static VertexState Capture(Vertex v)
		{
			VertexState s = new VertexState();
			s.X = Canonical(v.Position.x);
			s.Y = Canonical(v.Position.y);
			s.ZFloor = Canonical(v.ZFloor);
			s.ZCeiling = Canonical(v.ZCeiling);
			CaptureFields(v, s.Fields);
			return s;
		}

		public static LinedefState Capture(Linedef l)
		{
			LinedefState s = new LinedefState();
			s.RawFlags = l.RawFlags;
			CaptureFlags(l.Flags, s.Flags);
			s.Action = l.Action;
			s.Activate = l.Activate;
			s.Tags = new List<int>(l.Tags);
			s.Args = (int[])l.Args.Clone();
			CaptureFields(l, s.Fields);
			return s;
		}

		public static SidedefState Capture(Sidedef sd)
		{
			SidedefState s = new SidedefState();
			s.OffsetX = sd.OffsetX;
			s.OffsetY = sd.OffsetY;
			s.TexHigh = sd.HighTexture;
			s.TexMid = sd.MiddleTexture;
			s.TexLow = sd.LowTexture;
			CaptureFlags(sd.Flags, s.Flags);
			CaptureFields(sd, s.Fields);
			return s;
		}

		public static SectorState Capture(Sector sc)
		{
			SectorState s = new SectorState();
			s.FloorHeight = sc.FloorHeight;
			s.CeilHeight = sc.CeilHeight;
			s.FloorTex = sc.FloorTexture;
			s.CeilTex = sc.CeilTexture;
			s.Effect = sc.Effect;
			s.Brightness = sc.Brightness;
			s.Tags = new List<int>(sc.Tags);
			CaptureFlags(sc.Flags, s.Flags);
			s.FloorSlopeX = Canonical(sc.FloorSlope.x);
			s.FloorSlopeY = Canonical(sc.FloorSlope.y);
			s.FloorSlopeZ = Canonical(sc.FloorSlope.z);
			s.FloorOffset = Canonical(sc.FloorSlopeOffset);
			s.CeilSlopeX = Canonical(sc.CeilSlope.x);
			s.CeilSlopeY = Canonical(sc.CeilSlope.y);
			s.CeilSlopeZ = Canonical(sc.CeilSlope.z);
			s.CeilOffset = Canonical(sc.CeilSlopeOffset);
			CaptureFields(sc, s.Fields);
			return s;
		}

		public static ThingState Capture(Thing t)
		{
			ThingState s = new ThingState();
			s.ThingType = t.Type;
			s.X = Canonical(t.Position.x);
			s.Y = Canonical(t.Position.y);
			s.Z = Canonical(t.Position.z);
			s.AngleDoom = t.AngleDoom;
			s.Pitch = t.Pitch;
			s.Roll = t.Roll;
			s.ScaleX = Canonical(t.ScaleX);
			s.ScaleY = Canonical(t.ScaleY);
			s.RawFlags = t.RawFlags;
			CaptureFlags(t.Flags, s.Flags);
			s.Tag = t.Tag;
			s.Action = t.Action;
			s.Args = (int[])t.Args.Clone();
			CaptureFields(t, s.Fields);
			return s;
		}

		private static void CaptureFlags(Dictionary<string, bool> flags, List<KeyValuePair<string, bool>> into)
		{
			foreach(KeyValuePair<string, bool> f in flags) into.Add(f);
		}

		private static void CaptureFields(MapElement e, List<FieldEntry> into)
		{
			foreach(KeyValuePair<string, UniValue> f in e.Fields)
			{
				object value = f.Value.Value;
				if(value == null) throw new InvalidOperationException(e.ElementType + " " + e.Index + ": custom field \"" + f.Key + "\" has no value");
				if(value is double) value = Canonical((double)value);
				into.Add(new FieldEntry(f.Key, f.Value.Type, value));
			}
		}

		#endregion

		#region ================== Apply

		// Writes the state onto a live element: no references, no create or dispose, no map update
		public static void Apply(ElementState s, MapElement e)
		{
			switch(s.Type)
			{
				case RecordType.Vertex: Apply((VertexState)s, (Vertex)e); break;
				case RecordType.Linedef: Apply((LinedefState)s, (Linedef)e); break;
				case RecordType.Sidedef: Apply((SidedefState)s, (Sidedef)e); break;
				case RecordType.Sector: Apply((SectorState)s, (Sector)e); break;
				case RecordType.Thing: Apply((ThingState)s, (Thing)e); break;
				default: throw new ArgumentException("Unknown record type " + s.Type);
			}
		}

		public static void Apply(VertexState s, Vertex v)
		{
			v.BeforeFieldsChange();
			v.Move(new Vector2D(s.X, s.Y));
			v.ZFloor = s.ZFloor;
			v.ZCeiling = s.ZCeiling;
			ApplyFields(s.Fields, v);
		}

		public static void Apply(LinedefState s, Linedef l)
		{
			l.BeforeFieldsChange();
			l.Update(ToDictionary(s.Flags), s.RawFlags, s.Activate, new List<int>(s.Tags), s.Action, (int[])s.Args.Clone());
			l.UpdateColorPreset();
			ApplyFields(s.Fields, l);
		}

		public static void Apply(SidedefState s, Sidedef sd)
		{
			sd.BeforeFieldsChange();
			sd.Update(s.OffsetX, s.OffsetY, s.TexHigh, s.TexMid, s.TexLow, ToDictionary(s.Flags));
			ApplyFields(s.Fields, sd);
		}

		public static void Apply(SectorState s, Sector sc)
		{
			sc.BeforeFieldsChange();
			sc.Update(s.FloorHeight, s.CeilHeight, s.FloorTex, s.CeilTex, s.Effect, ToDictionary(s.Flags), new List<int>(s.Tags), s.Brightness,
				s.FloorOffset, new Vector3D(s.FloorSlopeX, s.FloorSlopeY, s.FloorSlopeZ), s.CeilOffset, new Vector3D(s.CeilSlopeX, s.CeilSlopeY, s.CeilSlopeZ));
			ApplyFields(s.Fields, sc);
		}

		public static void Apply(ThingState s, Thing t)
		{
			t.BeforeFieldsChange();
			t.Update(s.ThingType, s.X, s.Y, s.Z, s.AngleDoom, s.Pitch, s.Roll, s.ScaleX, s.ScaleY, ToDictionary(s.Flags), s.RawFlags, s.Tag, s.Action, (int[])s.Args.Clone());

			// Update turns a scale of 0 into 1; SetScale keeps it
			t.SetScale(s.ScaleX, s.ScaleY);
			ApplyFields(s.Fields, t);
		}

		private static Dictionary<string, bool> ToDictionary(List<KeyValuePair<string, bool>> flags)
		{
			Dictionary<string, bool> d = new Dictionary<string, bool>(flags.Count, StringComparer.Ordinal);
			foreach(KeyValuePair<string, bool> f in flags) d.Add(f.Key, f.Value);
			return d;
		}

		private static void ApplyFields(List<FieldEntry> fields, MapElement e)
		{
			e.Fields.Clear();
			foreach(FieldEntry f in fields) e.Fields.Add(f.Key, new UniValue(f.Type, f.Value));
		}

		#endregion
	}
}
