using System;
using System.Security.Cryptography;
using CodeImp.DoomBuilder.Map;

namespace CodeImp.DoomBuilder.Collab
{
	// What a record says before its image: 0 for a reference the type does not have
	internal struct RecordHeader
	{
		public RecordType Type;
		public long Id;
		public long Start, End, Front, Back;
		public long Sector;
		public int ImageLength;
	}

	// Record type, ID and references around an image
	internal sealed class ElementRecord
	{
		public const int HashBytes = 16;

		// Largest header: type, ID, four linedef references, image length
		public const int MaxHeaderBytes = 1 + 8 + 4 * 8 + 4;

		[ThreadStatic] private static SHA256 sha;

		public RecordType Type;
		public long Id;

		// Linedef references; 0 means no sidedef
		public long Start, End, Front, Back;

		// Sidedef reference
		public long Sector;

		public ElementState State;

		// The live element's record, with its references named by the registry
		public static ElementRecord Capture(MapElement e, ElementRegistry registry)
		{
			ElementRecord r = new ElementRecord();
			r.Id = IdOf(registry, e);
			r.State = ImageCodec.Capture(e);
			r.Type = r.State.Type;
			if(e is Linedef)
			{
				Linedef l = (Linedef)e;
				r.Start = IdOf(registry, l.Start);
				r.End = IdOf(registry, l.End);
				r.Front = l.Front == null ? ElementId.None : IdOf(registry, l.Front);
				r.Back = l.Back == null ? ElementId.None : IdOf(registry, l.Back);
			}
			else if(e is Sidedef)
			{
				Sidedef sd = (Sidedef)e;
				r.Sector = sd.Sector == null ? ElementId.None : IdOf(registry, sd.Sector);
			}
			return r;
		}

		private static long IdOf(ElementRegistry registry, MapElement e)
		{
			long id;
			if(!registry.TryGetId(e, out id)) throw new InvalidOperationException(e.ElementType + " " + e.Index + " has no ID");
			return id;
		}

		public byte[] Encode()
		{
			ImageWriter w = new ImageWriter();
			Encode(w);
			return w.ToArray();
		}

		public void Encode(ImageWriter w)
		{
			if(State == null || State.Type != Type) throw new InvalidOperationException("Record state does not match its type");
			w.U8((byte)Type);
			w.I64(Id);
			if(Type == RecordType.Linedef)
			{
				w.I64(Start);
				w.I64(End);
				w.I64(Front);
				w.I64(Back);
			}
			else if(Type == RecordType.Sidedef)
			{
				w.I64(Sector);
			}
			int lengthat = w.Length;
			w.U32(0);
			ImageCodec.Encode(State, w);
			w.PatchU32(lengthat, (uint)(w.Length - lengthat - 4));
		}

		// The first 16 bytes of SHA-256 over the whole record
		public static byte[] Hash(byte[] record) { return Hash(record, 0, record.Length); }

		public static byte[] Hash(byte[] record, int offset, int count)
		{
			if(sha == null) sha = SHA256.Create();
			byte[] full = sha.ComputeHash(record, offset, count);
			byte[] hash = new byte[HashBytes];
			Buffer.BlockCopy(full, 0, hash, 0, HashBytes);
			return hash;
		}

		public static bool TryParse(byte[] bytes, ImageLimits limits, out ElementRecord record, out string error)
		{
			return TryParse(bytes, 0, bytes == null ? 0 : bytes.Length, limits, out record, out error);
		}

		// Never throws: checks one record on its own; references resolving is the caller's table check
		public static bool TryParse(byte[] bytes, int offset, int length, ImageLimits limits, out ElementRecord record, out string error)
		{
			record = null;
			try
			{
				string bad = ImageParser.CheckSlice(bytes, offset, length);
				if(bad != null) { error = bad; return false; }
				if(limits == null) limits = ImageLimits.Default;
				if(length > (long)limits.MaxImageBytes + MaxHeaderBytes) { error = "record is " + length + " bytes, over the cap"; return false; }

				ImageCursor c = new ImageCursor(bytes, offset, length);
				ElementRecord r = new ElementRecord();
				byte type = c.U8("record type");
				if(type < (byte)RecordType.Vertex || type > (byte)RecordType.Thing) throw ImageCursor.Refuse(0, "unknown record type " + type);
				r.Type = (RecordType)type;
				r.Id = ReadId(c, "record ID", false);
				if(r.Type == RecordType.Linedef)
				{
					r.Start = ReadId(c, "linedef start", false);
					r.End = ReadId(c, "linedef end", false);
					r.Front = ReadId(c, "linedef front", true);
					r.Back = ReadId(c, "linedef back", true);
				}
				else if(r.Type == RecordType.Sidedef)
				{
					r.Sector = ReadId(c, "sidedef sector", true);
				}

				int imageat = c.Offset;
				int imagelength = c.Count("image length", 1);
				if(imagelength != c.Remaining) throw ImageCursor.Refuse(imageat, "image length " + imagelength + " leaves " + (c.Remaining - imagelength) + " trailing bytes");
				if(imagelength > limits.MaxImageBytes) throw ImageCursor.Refuse(imageat, "image is " + imagelength + " bytes, over the " + limits.MaxImageBytes + " byte cap");
				int imagestart = c.Offset;
				try
				{
					r.State = ImageParser.Parse(r.Type, bytes, offset + imagestart, imagelength, limits);
				}
				catch(ImageFormatException e)
				{
					throw new ImageFormatException("image at offset " + imagestart + ": " + e.Message);
				}
				record = r;
				error = null;
				return true;
			}
			catch(ImageFormatException e)
			{
				error = e.Message;
				return false;
			}
			catch(Exception e)
			{
				error = "internal parser error: " + e.GetType().Name + ": " + e.Message;
				return false;
			}
		}

		// Never throws: type, ID, references and image length, without parsing the image
		public static bool TryParseHeader(byte[] bytes, out RecordHeader header, out string error)
		{
			header = new RecordHeader();
			try
			{
				string bad = ImageParser.CheckSlice(bytes, 0, bytes == null ? 0 : bytes.Length);
				if(bad != null) { error = bad; return false; }

				ImageCursor c = new ImageCursor(bytes, 0, bytes.Length);
				byte type = c.U8("record type");
				if(type < (byte)RecordType.Vertex || type > (byte)RecordType.Thing) throw ImageCursor.Refuse(0, "unknown record type " + type);
				header.Type = (RecordType)type;
				header.Id = ReadId(c, "record ID", false);
				if(header.Type == RecordType.Linedef)
				{
					header.Start = ReadId(c, "linedef start", false);
					header.End = ReadId(c, "linedef end", false);
					header.Front = ReadId(c, "linedef front", true);
					header.Back = ReadId(c, "linedef back", true);
				}
				else if(header.Type == RecordType.Sidedef)
				{
					header.Sector = ReadId(c, "sidedef sector", true);
				}

				int imageat = c.Offset;
				header.ImageLength = c.Count("image length", 1);
				if(header.ImageLength != c.Remaining) throw ImageCursor.Refuse(imageat, "image length " + header.ImageLength + " leaves " + (c.Remaining - header.ImageLength) + " trailing bytes");
				error = null;
				return true;
			}
			catch(ImageFormatException e)
			{
				error = e.Message;
				return false;
			}
			catch(Exception e)
			{
				error = "internal parser error: " + e.GetType().Name + ": " + e.Message;
				return false;
			}
		}

		private static long ReadId(ImageCursor c, string what, bool zeroallowed)
		{
			int at = c.Offset;
			long id = c.I64(what);
			if(id == ElementId.None)
			{
				if(!zeroallowed) throw ImageCursor.Refuse(at, what + " is 0");
				return id;
			}
			if(!ElementId.IsWellFormed(id)) throw ImageCursor.Refuse(at, what + " has counter 0");
			return id;
		}
	}
}
