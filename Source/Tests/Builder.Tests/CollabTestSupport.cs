using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.GZBuilder.Data;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Types;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace Builder.Tests
{
	// A General.Map stand-in for building elements headless: format limits, no data, no undo
	internal sealed class CollabFakeMap : IDisposable
	{
		private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
		private readonly object previousmap;
		public readonly MapManager Map;

		public CollabFakeMap() : this(typeof(UniversalMapSetIO)) { }

		public CollabFakeMap(Type io)
		{
			FieldInfo field = typeof(General).GetField("map", BindingFlags.NonPublic | BindingFlags.Static)!;
			previousmap = field.GetValue(null);
			Map = (MapManager)RuntimeHelpers.GetUninitializedObject(typeof(MapManager));
			GC.SuppressFinalize(Map);
			SetFormat(io);
			typeof(MapManager).GetField("maploading", Instance)!.SetValue(Map, true);
			var info = (ConfigurationInfo)RuntimeHelpers.GetUninitializedObject(typeof(ConfigurationInfo));
			GC.SuppressFinalize(info);
			typeof(ConfigurationInfo).GetField("linedefColorPresets", Instance)!.SetValue(info, new LinedefColorPreset[0]);
			typeof(MapManager).GetField("configinfo", Instance)!.SetValue(Map, info);
			field.SetValue(null, Map);
		}

		public void SetFormat(Type io)
		{
			typeof(MapManager).GetField("io", Instance)!.SetValue(Map, RuntimeHelpers.GetUninitializedObject(io));
		}

		public void Dispose()
		{
			typeof(General).GetField("map", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, previousmap);
		}
	}

	// Seeded xorshift64 whose sequence is the same on every runtime, unlike System.Random
	internal sealed class Xorshift64
	{
		private ulong state;

		public Xorshift64(ulong seed) { state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed; }

		public ulong NextU64()
		{
			state ^= state << 13;
			state ^= state >> 7;
			state ^= state << 17;
			return state;
		}

		// 0 to bound - 1; 0 when bound is 0 or less
		public long Next(long bound) { return bound <= 0 ? 0 : (long)(NextU64() % (ulong)bound); }
		public int Below(int bound) { return (int)Next(bound); }
		public byte Byte() { return (byte)NextU64(); }

		public byte[] Bytes(int count)
		{
			byte[] b = new byte[count];
			for(int i = 0; i < count; i++) b[i] = Byte();
			return b;
		}
	}

	internal static class CollabTest
	{
		public const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

		public static readonly Type[] ElementTypes = { typeof(Vertex), typeof(Linedef), typeof(Sidedef), typeof(Sector), typeof(Thing) };

		public static FieldInfo Field(Type t, string name)
		{
			for(Type? b = t; b != null; b = b.BaseType)
			{
				FieldInfo? f = b.GetField(name, AnyInstance | BindingFlags.DeclaredOnly);
				if(f != null) return f;
			}
			throw new MissingFieldException(t.Name, name);
		}

		public static object? Get(object o, string name) { return Field(o.GetType(), name).GetValue(o); }
		public static void Set(object o, string name, object? value) { Field(o.GetType(), name).SetValue(o, value); }

		public static string Hex(byte[] b)
		{
			StringBuilder sb = new StringBuilder(b.Length * 2);
			foreach(byte x in b) sb.Append(x.ToString("x2"));
			return sb.ToString();
		}

		public static byte[] FromHex(string hex)
		{
			byte[] b = new byte[hex.Length / 2];
			for(int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
			return b;
		}

		public static byte[] Image(MapElement e) { return ImageCodec.Encode(ImageCodec.Capture(e)); }

		// A fresh element of the type in the set; linedefs get two new vertices, sidedefs a new line and sector
		public static MapElement Fresh(MapSet set, Type t)
		{
			if(t == typeof(Vertex)) return set.CreateVertex(new Vector2D(0, 0));
			if(t == typeof(Linedef)) return set.CreateLinedef(set.CreateVertex(new Vector2D(0, 0)), set.CreateVertex(new Vector2D(64, 0)));
			if(t == typeof(Sidedef))
			{
				Linedef l = (Linedef)Fresh(set, typeof(Linedef));
				return set.CreateSidedef(l, true, set.CreateSector());
			}
			if(t == typeof(Sector)) return set.CreateSector();
			if(t == typeof(Thing)) return set.CreateThing();
			throw new ArgumentException(t.Name);
		}

		public static RecordType RecordTypeOf(Type t)
		{
			if(t == typeof(Vertex)) return RecordType.Vertex;
			if(t == typeof(Linedef)) return RecordType.Linedef;
			if(t == typeof(Sidedef)) return RecordType.Sidedef;
			if(t == typeof(Sector)) return RecordType.Sector;
			return RecordType.Thing;
		}

		// One element per type with every slot non-default, custom fields of all four kinds and odd but live values
		public static MapElement Rich(MapSet set, Type t)
		{
			MapElement e = Fresh(set, t);
			if(e is Vertex v)
			{
				v.Move(new Vector2D(-1234.5, 678.25));
				v.ZFloor = 16.5;
				v.ZCeiling = double.NaN;
			}
			else if(e is Linedef l)
			{
				var flags = new Dictionary<string, bool>(StringComparer.Ordinal) { { "blocking", true }, { "dontpegtop", false }, { "1024", true } };
				l.Update(flags, 0xF00D, 0x1C00, new List<int> { 12, -3, 70000 }, 226, new[] { 1, -2, 300, 4, 65536 });
			}
			else if(e is Sidedef sd)
			{
				var flags = new Dictionary<string, bool>(StringComparer.Ordinal) { { "clipmidtex", true }, { "wrapmidtex", false } };
				sd.Update(-17, 40000, "A_VERY_LONG_TEXTURE_NAME/WITH/PATH.png", "STARTAN3", "Ünïcødé\uD800", flags);
			}
			else if(e is Sector sc)
			{
				var flags = new Dictionary<string, bool>(StringComparer.Ordinal) { { "silent", true }, { "nofallingdamage", false } };
				sc.Update(-64, 192, "FLOOR4_8", "F_SKY1", 9, flags, new List<int> { 5, 6, 7 }, 144,
					double.NaN, new Vector3D(0.25, -0.5, 0.75), 12.5, new Vector3D(0, 0.125, -1));
			}
			else if(e is Thing th)
			{
				var flags = new Dictionary<string, bool>(StringComparer.Ordinal) { { "skill1", true }, { "ambush", false }, { "single", true } };
				th.Update(9890, 100.5, -200.25, 32.75, 135, 20, -30, 0.5, 2.0, flags, 0xBEEF, 77, 80, new[] { 5, 4, 3, 2, 1 });
			}
			e.Fields.Add("user_int", new UniValue(UniversalType.Integer, -42));
			e.Fields.Add("alpha", new UniValue(UniversalType.Float, 1.0 / 3));
			e.Fields.Add("comment", new UniValue(UniversalType.String, "a \"quoted\" comment"));
			e.Fields.Add("user_flag", new UniValue(UniversalType.Boolean, false));
			e.Fields.Add("lm_color", new UniValue(UniversalType.Color, 0xff8000));
			return e;
		}
	}
}
