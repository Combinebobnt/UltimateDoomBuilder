using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Types;

namespace CodeImp.DoomBuilder.Collab
{
	// A refusal raised inside the parser; never escapes TryParse
	internal sealed class ImageFormatException : Exception
	{
		public ImageFormatException(string message) : base(message) { }
	}

	// Bounded reader over a slice: every read and every count is checked against the bytes left
	internal sealed class ImageCursor
	{
		private readonly byte[] data;
		private readonly int start;
		private readonly int end;
		private int pos;

		public ImageCursor(byte[] data, int offset, int length)
		{
			this.data = data;
			start = offset;
			end = offset + length;
			pos = offset;
		}

		// Offset from the start of the slice
		public int Offset { get { return pos - start; } }
		public int Remaining { get { return end - pos; } }

		public static ImageFormatException Refuse(int offset, string rule) { return new ImageFormatException("offset " + offset + ": " + rule); }

		private void Need(int count, string what)
		{
			if(count > Remaining) throw Refuse(Offset, what + " needs " + count + " bytes, " + Remaining + " remain");
		}

		public byte U8(string what)
		{
			Need(1, what);
			return data[pos++];
		}

		public bool Bool(string what)
		{
			int at = Offset;
			byte b = U8(what);
			if(b > 1) throw Refuse(at, what + ": bool byte " + b + " is not 0 or 1");
			return b == 1;
		}

		public ushort U16(string what)
		{
			Need(2, what);
			ushort v = (ushort)(data[pos] | (data[pos + 1] << 8));
			pos += 2;
			return v;
		}

		public uint U32(string what)
		{
			Need(4, what);
			uint v = (uint)(data[pos] | (data[pos + 1] << 8) | (data[pos + 2] << 16) | (data[pos + 3] << 24));
			pos += 4;
			return v;
		}

		public int I32(string what) { return (int)U32(what); }

		public long I64(string what)
		{
			Need(8, what);
			uint lo = U32(what);
			uint hi = U32(what);
			return (long)(((ulong)hi << 32) | lo);
		}

		public double F64(string what) { return BitConverter.Int64BitsToDouble(I64(what)); }

		// A copy of the next count bytes, checked against what is left first
		public byte[] Take(int count, string what)
		{
			if(count < 0) throw Refuse(Offset, what + ": negative length");
			Need(count, what);
			byte[] b = new byte[count];
			Buffer.BlockCopy(data, pos, b, 0, count);
			pos += count;
			return b;
		}

		// A u32 count, refused before anything is allocated when the entries cannot fit in the bytes left
		public int Count(string what, int minentrybytes)
		{
			int at = Offset;
			uint n = U32(what);
			if((ulong)n * (ulong)minentrybytes > (ulong)Remaining)
				throw Refuse(at, what + ": count " + n + " exceeds the remaining bytes (" + Remaining + " left, at least " + minentrybytes + " per entry)");
			return (int)n;
		}

		public string Str(string what)
		{
			int n = Count(what + " length", 2);
			char[] chars = new char[n];
			for(int i = 0; i < n; i++)
			{
				chars[i] = (char)(data[pos] | (data[pos + 1] << 8));
				pos += 2;
			}
			return new string(chars);
		}
	}

	// Parse-then-check reader for images that arrive from outside
	internal static class ImageParser
	{
		// Keys the UDMF writer saves itself; a flag of the same name would write the key twice
		private static readonly Lazy<Dictionary<RecordType, HashSet<string>>> managedkeys = new Lazy<Dictionary<RecordType, HashSet<string>>>(LoadManagedKeys);

		internal static HashSet<string> ManagedKeys(RecordType type)
		{
			HashSet<string> keys;
			return managedkeys.Value.TryGetValue(type, out keys) ? keys : new HashSet<string>();
		}

		private static Dictionary<RecordType, HashSet<string>> LoadManagedKeys()
		{
			Assembly asm = typeof(ImageParser).Assembly;
			string resource = null;
			foreach(string name in asm.GetManifestResourceNames())
				if(name.EndsWith("UDMF.cfg", StringComparison.OrdinalIgnoreCase)) resource = name;
			if(resource == null) throw new InvalidOperationException("UDMF.cfg resource not found");

			Configuration cfg = new Configuration();
			using(StreamReader reader = new StreamReader(asm.GetManifestResourceStream(resource), Encoding.ASCII))
				cfg.InputConfiguration(reader.ReadToEnd());

			Dictionary<RecordType, HashSet<string>> result = new Dictionary<RecordType, HashSet<string>>();
			string[] names = { "vertex", "linedef", "sidedef", "sector", "thing" };
			for(int i = 0; i < names.Length; i++)
			{
				HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
				foreach(DictionaryEntry e in cfg.ReadSetting("managedfields." + names[i], new Hashtable())) keys.Add(e.Key.ToString());
				if(keys.Count == 0) throw new InvalidOperationException("UDMF.cfg names no managed fields for " + names[i]);
				result[(RecordType)(i + 1)] = keys;
			}
			return result;
		}

		// The value kind UniValue.ReadWrite casts each type number to; other type numbers make it quit UDB
		internal static bool TryKindOf(int type, out FieldKind kind)
		{
			switch((UniversalType)type)
			{
				case UniversalType.AngleRadians:
				case UniversalType.AngleDegreesFloat:
				case UniversalType.Float:
					kind = FieldKind.Double;
					return true;

				case UniversalType.AngleDegrees:
				case UniversalType.AngleByte:
				case UniversalType.Color:
				case UniversalType.EnumBits:
				case UniversalType.EnumOption:
				case UniversalType.Integer:
				case UniversalType.LinedefTag:
				case UniversalType.LinedefType:
				case UniversalType.SectorEffect:
				case UniversalType.SectorTag:
				case UniversalType.ThingTag:
				case UniversalType.ThingType:
					kind = FieldKind.Int;
					return true;

				case UniversalType.Boolean:
					kind = FieldKind.Bool;
					return true;

				case UniversalType.Flat:
				case UniversalType.String:
				case UniversalType.Texture:
				case UniversalType.EnumStrings:
				case UniversalType.ThingClass:
					kind = FieldKind.String;
					return true;

				default:
					kind = FieldKind.Int;
					return false;
			}
		}

		public static bool TryParse(RecordType type, byte[] bytes, ImageLimits limits, out ElementState state, out string error)
		{
			return TryParse(type, bytes, 0, bytes == null ? 0 : bytes.Length, limits, out state, out error);
		}

		public static bool TryParse<T>(byte[] bytes, int offset, int length, ImageLimits limits, out T state, out string error) where T : ElementState
		{
			ElementState s;
			RecordType type;
			try { type = RecordTypeOf(typeof(T)); }
			catch(ArgumentException e)
			{
				state = null;
				error = "internal parser error: " + e.Message;
				return false;
			}
			bool ok = TryParse(type, bytes, offset, length, limits, out s, out error);
			state = ok ? (T)s : null;
			return ok;
		}

		// Never throws: every refusal returns false with the offset and the rule
		public static bool TryParse(RecordType type, byte[] bytes, int offset, int length, ImageLimits limits, out ElementState state, out string error)
		{
			state = null;
			try
			{
				string bad = CheckSlice(bytes, offset, length);
				if(bad != null) { error = bad; return false; }
				if(limits == null) limits = ImageLimits.Default;
				if(length > limits.MaxImageBytes) { error = "image is " + length + " bytes, over the " + limits.MaxImageBytes + " byte cap"; return false; }

				state = Parse(type, bytes, offset, length, limits);
				error = null;
				return true;
			}
			catch(ImageFormatException e)
			{
				state = null;
				error = e.Message;
				return false;
			}
			catch(Exception e)
			{
				// A bug, not a refusal; the fuzz tests look for this prefix
				state = null;
				error = "internal parser error: " + e.GetType().Name + ": " + e.Message;
				return false;
			}
		}

		internal static string CheckSlice(byte[] bytes, int offset, int length)
		{
			if(bytes == null) return "no input";
			if(offset < 0 || length < 0 || (long)offset + length > bytes.Length)
				return "slice " + offset + "+" + length + " overruns a " + bytes.Length + " byte buffer";
			return null;
		}

		internal static RecordType RecordTypeOf(Type t)
		{
			if(t == typeof(VertexState)) return RecordType.Vertex;
			if(t == typeof(LinedefState)) return RecordType.Linedef;
			if(t == typeof(SidedefState)) return RecordType.Sidedef;
			if(t == typeof(SectorState)) return RecordType.Sector;
			if(t == typeof(ThingState)) return RecordType.Thing;
			throw new ArgumentException("Not a state type: " + t.Name);
		}

		// Throws ImageFormatException on any refusal
		internal static ElementState Parse(RecordType type, byte[] bytes, int offset, int length, ImageLimits limits)
		{
			ImageCursor c = new ImageCursor(bytes, offset, length);
			Reader r = new Reader(c, limits);
			ElementState s = r.Read(type);
			if(c.Remaining != 0) throw ImageCursor.Refuse(c.Offset, c.Remaining + " trailing bytes");

			// Canonical: one state, one encoding
			ImageWriter w = new ImageWriter(length);
			ImageCodec.Encode(s, w);
			if(!w.SameAs(bytes, offset, length))
			{
				byte[] again = w.ToArray();
				int i = 0;
				while(i < again.Length && i < length && again[i] == bytes[offset + i]) i++;
				throw ImageCursor.Refuse(i, "not in canonical form");
			}
			return s;
		}

		private sealed class Reader
		{
			private readonly ImageCursor c;
			private readonly ImageLimits limits;
			private RecordType type;
			private HashSet<string> flagkeys;

			public Reader(ImageCursor c, ImageLimits limits)
			{
				this.c = c;
				this.limits = limits;
			}

			private ImageFormatException Refuse(int at, string rule) { return ImageCursor.Refuse(at, rule); }

			public ElementState Read(RecordType type)
			{
				this.type = type;
				ElementState s;
				switch(type)
				{
					case RecordType.Vertex: s = ReadVertex(); break;
					case RecordType.Linedef: s = ReadLinedef(); break;
					case RecordType.Sidedef: s = ReadSidedef(); break;
					case RecordType.Sector: s = ReadSector(); break;
					case RecordType.Thing: s = ReadThing(); break;
					default: throw Refuse(0, "unknown record type " + (int)type);
				}
				s.Fields = ReadFields();
				return s;
			}

			private VertexState ReadVertex()
			{
				VertexState v = new VertexState();
				v.X = Coordinate("vertex x");
				v.Y = Coordinate("vertex y");
				v.ZFloor = FiniteOrNaN("vertex zfloor");
				v.ZCeiling = FiniteOrNaN("vertex zceiling");
				return v;
			}

			private LinedefState ReadLinedef()
			{
				LinedefState l = new LinedefState();
				l.RawFlags = c.U16("linedef rawflags");
				l.Flags = ReadFlags("linedef flags");
				l.Action = Action("linedef action");
				l.Activate = c.I32("linedef activate");
				l.Tags = ReadTags("linedef tags");
				l.Args = ReadArgs("linedef args");
				return l;
			}

			private SidedefState ReadSidedef()
			{
				SidedefState s = new SidedefState();
				s.OffsetX = TextureOffset("sidedef offsetx");
				s.OffsetY = TextureOffset("sidedef offsety");
				s.TexHigh = TextureName("sidedef upper texture");
				s.TexMid = TextureName("sidedef middle texture");
				s.TexLow = TextureName("sidedef lower texture");
				s.Flags = ReadFlags("sidedef flags");
				return s;
			}

			private SectorState ReadSector()
			{
				SectorState s = new SectorState();
				s.FloorHeight = c.I32("sector floor height");
				s.CeilHeight = c.I32("sector ceiling height");
				s.FloorTex = TextureName("sector floor texture");
				s.CeilTex = TextureName("sector ceiling texture");
				s.Effect = Ranged("sector effect", limits.MinEffect, limits.MaxEffect);
				s.Brightness = Ranged("sector brightness", limits.MinBrightness, limits.MaxBrightness);
				s.Tags = ReadTags("sector tags");
				s.Flags = ReadFlags("sector flags");
				s.FloorSlopeX = Finite("sector floor slope x");
				s.FloorSlopeY = Finite("sector floor slope y");
				s.FloorSlopeZ = Finite("sector floor slope z");
				s.FloorOffset = FiniteOrNaN("sector floor plane offset");
				s.CeilSlopeX = Finite("sector ceiling slope x");
				s.CeilSlopeY = Finite("sector ceiling slope y");
				s.CeilSlopeZ = Finite("sector ceiling slope z");
				s.CeilOffset = FiniteOrNaN("sector ceiling plane offset");
				return s;
			}

			private ThingState ReadThing()
			{
				ThingState t = new ThingState();
				t.ThingType = Ranged("thing type", limits.MinThingType, limits.MaxThingType);
				t.X = Coordinate("thing x");
				t.Y = Coordinate("thing y");
				t.Z = Finite("thing z");
				t.AngleDoom = Ranged("thing angle", limits.MinThingAngle, limits.MaxThingAngle);
				t.Pitch = c.I32("thing pitch");
				t.Roll = c.I32("thing roll");
				t.ScaleX = Finite("thing scalex");
				t.ScaleY = Finite("thing scaley");
				t.RawFlags = c.U16("thing rawflags");
				t.Flags = ReadFlags("thing flags");
				t.Tag = Ranged("thing tag", limits.MinTag, limits.MaxTag);
				t.Action = Action("thing action");
				t.Args = ReadArgs("thing args");
				return t;
			}

			private double Finite(string what)
			{
				int at = c.Offset;
				double v = c.F64(what);
				if(double.IsNaN(v) || double.IsInfinity(v)) throw Refuse(at, what + " is not finite");
				return v;
			}

			// The fields where NaN means unset
			private double FiniteOrNaN(string what)
			{
				int at = c.Offset;
				double v = c.F64(what);
				if(double.IsInfinity(v)) throw Refuse(at, what + " is infinite");
				return v;
			}

			private double Coordinate(string what)
			{
				int at = c.Offset;
				double v = Finite(what);
				if(limits.CheckFormat && (v < limits.MinCoordinate || v > limits.MaxCoordinate))
					throw Refuse(at, what + " " + v + " is outside the format's " + limits.MinCoordinate + " to " + limits.MaxCoordinate);
				return v;
			}

			private int Ranged(string what, int min, int max)
			{
				int at = c.Offset;
				int v = c.I32(what);
				if(limits.CheckFormat && (v < min || v > max)) throw Refuse(at, what + " " + v + " is outside the format's " + min + " to " + max);
				return v;
			}

			private int Action(string what) { return Ranged(what, limits.MinAction, limits.MaxAction); }
			private int TextureOffset(string what) { return Ranged(what, limits.MinTextureOffset, limits.MaxTextureOffset); }

			private string TextureName(string what)
			{
				int at = c.Offset;
				string s = c.Str(what);
				if(s.Length == 0) throw Refuse(at, what + " is empty");
				if(s.Length > limits.MaxTextureName) throw Refuse(at, what + " is " + s.Length + " code units, over the " + limits.MaxTextureName + " cap");
				return s;
			}

			private List<int> ReadTags(string what)
			{
				int at = c.Offset;
				int n = c.Count(what, 4);
				if(n == 0) throw Refuse(at, what + ": count 0, at least one tag is required");
				if(n > limits.MaxTags) throw Refuse(at, what + ": count " + n + " is over the " + limits.MaxTags + " cap");
				List<int> tags = new List<int>(n);
				for(int i = 0; i < n; i++) tags.Add(Ranged(what, limits.MinTag, limits.MaxTag));
				return tags;
			}

			private int[] ReadArgs(string what)
			{
				int[] args = new int[ElementState.ArgCount];
				for(int i = 0; i < args.Length; i++) args[i] = Ranged(what, limits.MinArgument, limits.MaxArgument);
				return args;
			}

			private List<KeyValuePair<string, bool>> ReadFlags(string what)
			{
				int at = c.Offset;
				int n = c.Count(what, 5);
				if(n > limits.MaxFlags) throw Refuse(at, what + ": count " + n + " is over the " + limits.MaxFlags + " cap");
				List<KeyValuePair<string, bool>> flags = new List<KeyValuePair<string, bool>>(n);
				HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
				for(int i = 0; i < n; i++)
				{
					int keyat = c.Offset;
					string key = c.Str(what + " key");
					if(key.Length == 0) throw Refuse(keyat, what + ": empty key");
					if(key.Length > ImageLimits.MaxFlagKey) throw Refuse(keyat, what + ": key is " + key.Length + " code units, over the " + ImageLimits.MaxFlagKey + " cap");
					foreach(char ch in key)
						if(!((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_')) throw Refuse(keyat, what + ": key has a character outside a-z, 0-9 and _");
					if(ManagedKeys(type).Contains(key)) throw Refuse(keyat, what + ": key \"" + key + "\" is one the map writer saves itself");
					if(!seen.Add(key)) throw Refuse(keyat, what + ": duplicate key");
					flags.Add(new KeyValuePair<string, bool>(key, c.Bool(what + " value")));
				}
				flagkeys = seen;
				return flags;
			}

			private List<FieldEntry> ReadFields()
			{
				int at = c.Offset;
				// key length 4, type 4, kind 1, smallest value 1
				int n = c.Count("fields", 10);
				if(n > limits.MaxFields) throw Refuse(at, "fields: count " + n + " is over the " + limits.MaxFields + " cap");
				List<FieldEntry> fields = new List<FieldEntry>(n);
				HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
				for(int i = 0; i < n; i++)
				{
					int keyat = c.Offset;
					string key = c.Str("field key");
					if(key.Length == 0) throw Refuse(keyat, "field key is empty");
					if(key.Length > limits.MaxFieldKey) throw Refuse(keyat, "field key is " + key.Length + " code units, over the " + limits.MaxFieldKey + " cap");
					if(UdmfName.Validate(key) != key) throw Refuse(keyat, "field key is not a valid UDMF name");
					if(!seen.Add(key)) throw Refuse(keyat, "duplicate field key");
					if(flagkeys != null && flagkeys.Contains(key)) throw Refuse(keyat, "field key is also a flag key");

					int typeat = c.Offset;
					int type = c.I32("field type");
					int kindat = c.Offset;
					byte kind = c.U8("field kind");
					object value;
					switch((FieldKind)kind)
					{
						case FieldKind.Int:
							value = c.I32("field int value");
							break;
						case FieldKind.Double:
							value = Finite("field double value");
							break;
						case FieldKind.String:
						{
							int valueat = c.Offset;
							string s = c.Str("field string value");
							if(s.Length > limits.MaxFieldString) throw Refuse(valueat, "field string value is " + s.Length + " code units, over the " + limits.MaxFieldString + " cap");
							value = s;
							break;
						}
						case FieldKind.Bool:
							value = c.Bool("field bool value");
							break;
						default:
							throw Refuse(kindat, "unknown field value kind " + kind);
					}

					FieldKind want;
					if(!TryKindOf(type, out want)) throw Refuse(typeat, "field type " + type + " is not one UDB can store");
					if(want != (FieldKind)kind) throw Refuse(kindat, "field type " + type + " holds a " + want + ", not a " + (FieldKind)kind);
					fields.Add(new FieldEntry(key, type, value));
				}
				return fields;
			}
		}
	}
}
