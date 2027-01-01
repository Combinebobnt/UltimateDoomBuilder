using System;
using System.Collections.Generic;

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

	// State to bytes; the editor side adds element to state and back
	internal static partial class ImageCodec
	{
		public static readonly double CanonicalNaN = BitConverter.Int64BitsToDouble(ImageWriter.CanonicalNaNBits);

		public static double Canonical(double v)
		{
			if(double.IsNaN(v)) return CanonicalNaN;
			return v == 0.0 ? 0.0 : v;
		}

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
			if(args.Length != ElementState.ArgCount) throw new ArgumentException("Args must hold exactly " + ElementState.ArgCount + " values");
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
	}
}
