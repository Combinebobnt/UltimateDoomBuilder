using System.Collections.Generic;
using CodeImp.DoomBuilder.Map;

namespace CodeImp.DoomBuilder.Collab
{
	// Wire values of the record type byte, independent of MapElementType
	internal enum RecordType : byte
	{
		Vertex = 1,
		Linedef = 2,
		Sidedef = 3,
		Sector = 4,
		Thing = 5
	}

	// Value kind byte of a custom field
	internal enum FieldKind : byte
	{
		Int = 0,
		Double = 1,
		String = 2,
		Bool = 3
	}

	// One custom field: key, UniValue type number and a boxed int, double, string or bool
	internal sealed class FieldEntry
	{
		public readonly string Key;
		public readonly int Type;
		public readonly object Value;

		public FieldEntry(string key, int type, object value)
		{
			Key = key;
			Type = type;
			Value = value;
		}

		public FieldKind Kind
		{
			get
			{
				if(Value is int) return FieldKind.Int;
				if(Value is double) return FieldKind.Double;
				if(Value is string) return FieldKind.String;
				return FieldKind.Bool;
			}
		}
	}

	// One element's complete state, in a plain form that shares nothing with the live element
	internal abstract class ElementState
	{
		public List<FieldEntry> Fields = new List<FieldEntry>();
		public abstract RecordType Type { get; }
	}

	internal sealed class VertexState : ElementState
	{
		public double X, Y, ZFloor, ZCeiling;
		public override RecordType Type { get { return RecordType.Vertex; } }
	}

	internal sealed class LinedefState : ElementState
	{
		public ushort RawFlags;
		public List<KeyValuePair<string, bool>> Flags = new List<KeyValuePair<string, bool>>();
		public int Action, Activate;
		public List<int> Tags = new List<int> { 0 };
		public int[] Args = new int[Linedef.NUM_ARGS];
		public override RecordType Type { get { return RecordType.Linedef; } }
	}

	internal sealed class SidedefState : ElementState
	{
		public int OffsetX, OffsetY;
		public string TexHigh = "-", TexMid = "-", TexLow = "-";
		public List<KeyValuePair<string, bool>> Flags = new List<KeyValuePair<string, bool>>();
		public override RecordType Type { get { return RecordType.Sidedef; } }
	}

	internal sealed class SectorState : ElementState
	{
		public int FloorHeight, CeilHeight;
		public string FloorTex = "-", CeilTex = "-";
		public int Effect, Brightness;
		public List<int> Tags = new List<int> { 0 };
		public List<KeyValuePair<string, bool>> Flags = new List<KeyValuePair<string, bool>>();
		public double FloorSlopeX, FloorSlopeY, FloorSlopeZ, FloorOffset;
		public double CeilSlopeX, CeilSlopeY, CeilSlopeZ, CeilOffset;
		public override RecordType Type { get { return RecordType.Sector; } }
	}

	internal sealed class ThingState : ElementState
	{
		public int ThingType;
		public double X, Y, Z;
		public int AngleDoom, Pitch, Roll;
		public double ScaleX = 1.0, ScaleY = 1.0;
		public ushort RawFlags;
		public List<KeyValuePair<string, bool>> Flags = new List<KeyValuePair<string, bool>>();
		public int Tag, Action;
		public int[] Args = new int[Thing.NUM_ARGS];
		public override RecordType Type { get { return RecordType.Thing; } }
	}
}
