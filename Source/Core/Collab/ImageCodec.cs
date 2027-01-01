using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;

namespace CodeImp.DoomBuilder.Collab
{
	// Growable little-endian byte buffer for images and records
	internal sealed class ImageWriter
	{
		public const long CanonicalNaNBits = 0x7FF8000000000000;

		private byte[] buffer;
		private int length;

		public ImageWriter() : this(128) { }
		public ImageWriter(int capacity) { buffer = new byte[Math.Max(capacity, 16)]; }

		public int Length { get { return length; } }

		public void Reset() { length = 0; }

		public byte[] ToArray()
		{
			byte[] result = new byte[length];
			Buffer.BlockCopy(buffer, 0, result, 0, length);
			return result;
		}

		// Compares the written bytes with a slice of another buffer
		public bool SameAs(byte[] other, int offset, int count)
		{
			if(count != length) return false;
			for(int i = 0; i < length; i++)
				if(buffer[i] != other[offset + i]) return false;
			return true;
		}

		private void Ensure(int more)
		{
			if(length + more <= buffer.Length) return;
			int size = buffer.Length;
			while(size < length + more) size *= 2;
			Array.Resize(ref buffer, size);
		}

		public void U8(byte v)
		{
			Ensure(1);
			buffer[length++] = v;
		}

		public void Bool(bool v) { U8(v ? (byte)1 : (byte)0); }

		public void U16(ushort v)
		{
			Ensure(2);
			buffer[length++] = (byte)v;
			buffer[length++] = (byte)(v >> 8);
		}

		public void I32(int v) { U32((uint)v); }

		public void U32(uint v)
		{
			Ensure(4);
			buffer[length++] = (byte)v;
			buffer[length++] = (byte)(v >> 8);
			buffer[length++] = (byte)(v >> 16);
			buffer[length++] = (byte)(v >> 24);
		}

		public void PatchU32(int position, uint v)
		{
			buffer[position] = (byte)v;
			buffer[position + 1] = (byte)(v >> 8);
			buffer[position + 2] = (byte)(v >> 16);
			buffer[position + 3] = (byte)(v >> 24);
		}

		public void I64(long v)
		{
			U32((uint)v);
			U32((uint)(v >> 32));
		}

		// Every NaN is written as one bit pattern and -0.0 as +0.0
		public void F64(double v)
		{
			if(double.IsNaN(v)) I64(CanonicalNaNBits);
			else if(v == 0.0) I64(0);
			else I64(BitConverter.DoubleToInt64Bits(v));
		}

		// UTF-16 code unit count, then the code units
		public void Str(string s)
		{
			U32((uint)s.Length);
			Ensure(s.Length * 2);
			for(int i = 0; i < s.Length; i++)
			{
				char c = s[i];
				buffer[length++] = (byte)c;
				buffer[length++] = (byte)(c >> 8);
			}
		}

		public void Bytes(byte[] data, int offset, int count)
		{
			Ensure(count);
			Buffer.BlockCopy(data, offset, buffer, length, count);
			length += count;
		}
	}

	// Element to state, state to bytes, state to element
	internal static class ImageCodec
	{
		public static readonly double CanonicalNaN = BitConverter.Int64BitsToDouble(ImageWriter.CanonicalNaNBits);

		public static double Canonical(double v)
		{
			if(double.IsNaN(v)) return CanonicalNaN;
			return v == 0.0 ? 0.0 : v;
		}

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

		#region ================== Encode

		public static byte[] Encode(ElementState s)
		{
			ImageWriter w = new ImageWriter();
			Encode(s, w);
			return w.ToArray();
		}

		// Appends the image of the state to the writer
		public static void Encode(ElementState s, ImageWriter w)
		{
			switch(s.Type)
			{
				case RecordType.Vertex:
				{
					VertexState v = (VertexState)s;
					w.F64(v.X);
					w.F64(v.Y);
					w.F64(v.ZFloor);
					w.F64(v.ZCeiling);
					break;
				}

				case RecordType.Linedef:
				{
					LinedefState l = (LinedefState)s;
					w.U16(l.RawFlags);
					WriteFlags(w, l.Flags);
					w.I32(l.Action);
					w.I32(l.Activate);
					WriteTags(w, l.Tags);
					WriteArgs(w, l.Args);
					break;
				}

				case RecordType.Sidedef:
				{
					SidedefState sd = (SidedefState)s;
					w.I32(sd.OffsetX);
					w.I32(sd.OffsetY);
					w.Str(sd.TexHigh);
					w.Str(sd.TexMid);
					w.Str(sd.TexLow);
					WriteFlags(w, sd.Flags);
					break;
				}

				case RecordType.Sector:
				{
					SectorState sc = (SectorState)s;
					w.I32(sc.FloorHeight);
					w.I32(sc.CeilHeight);
					w.Str(sc.FloorTex);
					w.Str(sc.CeilTex);
					w.I32(sc.Effect);
					w.I32(sc.Brightness);
					WriteTags(w, sc.Tags);
					WriteFlags(w, sc.Flags);
					w.F64(sc.FloorSlopeX);
					w.F64(sc.FloorSlopeY);
					w.F64(sc.FloorSlopeZ);
					w.F64(sc.FloorOffset);
					w.F64(sc.CeilSlopeX);
					w.F64(sc.CeilSlopeY);
					w.F64(sc.CeilSlopeZ);
					w.F64(sc.CeilOffset);
					break;
				}

				case RecordType.Thing:
				{
					ThingState t = (ThingState)s;
					w.I32(t.ThingType);
					w.F64(t.X);
					w.F64(t.Y);
					w.F64(t.Z);
					w.I32(t.AngleDoom);
					w.I32(t.Pitch);
					w.I32(t.Roll);
					w.F64(t.ScaleX);
					w.F64(t.ScaleY);
					w.U16(t.RawFlags);
					WriteFlags(w, t.Flags);
					w.I32(t.Tag);
					w.I32(t.Action);
					WriteArgs(w, t.Args);
					break;
				}

				default:
					throw new ArgumentException("Unknown record type " + s.Type);
			}
			WriteFields(w, s.Fields);
		}

		private static void WriteFlags(ImageWriter w, List<KeyValuePair<string, bool>> flags)
		{
			w.U32((uint)flags.Count);
			foreach(KeyValuePair<string, bool> f in flags)
			{
				w.Str(f.Key);
				w.Bool(f.Value);
			}
		}

		private static void WriteTags(ImageWriter w, List<int> tags)
		{
			w.U32((uint)tags.Count);
			foreach(int t in tags) w.I32(t);
		}

		private static void WriteArgs(ImageWriter w, int[] args)
		{
			if(args.Length != Linedef.NUM_ARGS) throw new ArgumentException("Args must hold exactly " + Linedef.NUM_ARGS + " values");
			foreach(int a in args) w.I32(a);
		}

		private static void WriteFields(ImageWriter w, List<FieldEntry> fields)
		{
			w.U32((uint)fields.Count);
			foreach(FieldEntry f in fields)
			{
				w.Str(f.Key);
				w.I32(f.Type);
				if(f.Value is int) { w.U8((byte)FieldKind.Int); w.I32((int)f.Value); }
				else if(f.Value is double) { w.U8((byte)FieldKind.Double); w.F64((double)f.Value); }
				else if(f.Value is string) { w.U8((byte)FieldKind.String); w.Str((string)f.Value); }
				else if(f.Value is bool) { w.U8((byte)FieldKind.Bool); w.Bool((bool)f.Value); }
				else throw new ArgumentException("Custom field \"" + f.Key + "\" holds no int, double, string or bool");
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
