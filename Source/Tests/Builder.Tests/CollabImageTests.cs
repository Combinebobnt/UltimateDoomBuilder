using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Types;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;

namespace Builder.Tests
{
	// Swaps General.map, so it must not run beside other tests that do
	[Collection("GeneralStatics")]
	public class CollabImageTests : IDisposable
	{
		private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
		private readonly CollabFakeMap fake = new CollabFakeMap();

		public void Dispose() { fake.Dispose(); }

		private static ElementState Parse(RecordType type, byte[] bytes, ImageLimits? limits = null)
		{
			ElementState state;
			string error;
			Assert.True(ImageParser.TryParse(type, bytes, limits ?? ImageLimits.Default, out state, out error), type + " refused: " + error);
			return state;
		}

		#region ================== Sensitivity (test 2)

		private static object? NewValue(Type type, object? old, MapElement owner)
		{
			if(type == typeof(int)) return (int)old! + 7;
			if(type == typeof(ushort)) return (ushort)((ushort)old! ^ 0x8001);
			if(type == typeof(double)) return (double)old! == 3.25 ? 4.5 : 3.25;
			if(type == typeof(string)) return "PROBETEX";
			if(type == typeof(Vector2D)) return new Vector2D(17.5, -3.25);
			if(type == typeof(Vector3D)) return new Vector3D(1.5, 2.5, 3.5);
			if(type == typeof(List<int>)) return new List<int> { 3, 9 };
			if(type == typeof(int[])) return new[] { 1, 2, 3, 4, 5 };
			if(type == typeof(Dictionary<string, bool>)) return new Dictionary<string, bool>(StringComparer.Ordinal) { { "probeflag", true } };
			if(type == typeof(UniFields))
			{
				UniFields f = new UniFields(owner);
				f.Add("probefield", new UniValue(UniversalType.Integer, 5));
				return f;
			}
			return null;
		}

		private static bool SameValue(object? a, object? b)
		{
			if(a is double da && b is double db) return BitConverter.DoubleToInt64Bits(da) == BitConverter.DoubleToInt64Bits(db);
			if(a is Dictionary<string, bool> fa && b is Dictionary<string, bool> fb) return fa.SequenceEqual(fb);
			if(a is UniFields ua && b is UniFields ub)
				return ua.Count == ub.Count && ua.Zip(ub, (x, y) => x.Key == y.Key && x.Value.Type == y.Value.Type && Equals(x.Value.Value, y.Value.Value)).All(s => s);
			if(a is System.Collections.IEnumerable ea && b is System.Collections.IEnumerable eb && !(a is string))
				return ea.Cast<object>().SequenceEqual(eb.Cast<object>());
			return Equals(a, b);
		}

		[Fact]
		public void EveryCapturedFieldReachesTheImageAndApply()
		{
			List<string> failures = new List<string>();
			int checks = 0;
			foreach(KeyValuePair<string, ImageFieldPolicy.Entry> entry in ImageFieldPolicy.Fields.Where(e => e.Value.Captured))
			{
				string owner = entry.Key.Split('.')[0], name = entry.Key.Split('.')[1];
				Type[] types = owner == "MapElement" || owner == "UniValue" ? CollabTest.ElementTypes : CollabTest.ElementTypes.Where(t => t.Name == owner).ToArray();
				if(types.Length == 0) failures.Add(entry.Key + ": no element type declares it");
				foreach(Type t in types)
				{
					string? failure = entry.Value.Slot == "header" ? CheckHeader(t, name) : CheckField(t, owner, name);
					if(failure != null) failures.Add(t.Name + " " + entry.Key + ": " + failure);
					checks++;
				}
			}
			Assert.True(failures.Count == 0, string.Join("\n", failures));
			Assert.True(checks > 50, "only " + checks + " checks ran");
		}

		private static string? CheckField(Type t, string owner, string name)
		{
			MapSet set = new MapSet();
			MapElement e = CollabTest.Fresh(set, t);
			object target = e;
			FieldInfo field;
			if(owner == "UniValue")
			{
				e.Fields.Add("probe", new UniValue(UniversalType.Integer, 5));
				target = e.Fields["probe"];
				field = typeof(UniValue).GetField(name, CollabTest.AnyInstance)!;
			}
			else field = CollabTest.Field(t, name);

			object? value;
			if(owner == "UniValue") value = name == "type" ? (object)(int)UniversalType.LinedefTag : 6;
			else value = NewValue(field.FieldType, field.GetValue(target), e);
			if(value == null) return "no mutator for a " + field.FieldType.Name;

			string before = CollabTest.Hex(CollabTest.Image(e));
			field.SetValue(target, value);
			string after = CollabTest.Hex(CollabTest.Image(e));
			if(before == after) return "the image did not change";

			MapElement copy = CollabTest.Fresh(new MapSet(), t);
			ImageCodec.Apply(Parse(CollabTest.RecordTypeOf(t), CollabTest.FromHex(after)), copy);
			object? got = owner == "UniValue" ? field.GetValue(copy.Fields["probe"]) : field.GetValue(copy);
			if(!SameValue(value, got)) return "Apply set " + got + ", not " + value;
			return null;
		}

		private static string? CheckHeader(Type t, string name)
		{
			MapSet set = new MapSet();
			MapElement e = CollabTest.Fresh(set, t);
			if(e is Linedef l) set.CreateSidedef(l, true, set.CreateSector());
			ElementRegistry reg = ElementRegistry.FromMap(set, 1);
			byte[] before = ElementRecord.Capture(e, reg).Encode();

			// Point the reference at a new element of the same type
			MapElement other;
			if(name == "start" || name == "end") other = set.CreateVertex(new Vector2D(5, 5));
			else if(name == "sector") other = set.CreateSector();
			else other = set.CreateSidedef(set.CreateLinedef(set.CreateVertex(new Vector2D(9, 9)), set.CreateVertex(new Vector2D(9, 99))), true, set.CreateSector());
			reg.Bind(other, reg.NewId(other.ElementType), reg.NewPendingKey());
			CollabTest.Set(e, name, other);
			byte[] after = ElementRecord.Capture(e, reg).Encode();
			if(CollabTest.Hex(before) == CollabTest.Hex(after)) return "the record did not change";
			if(CollabTest.Hex(ElementRecord.Hash(before)) == CollabTest.Hex(ElementRecord.Hash(after))) return "the record hash did not change";
			return null;
		}

		#endregion

		#region ================== No aliasing (test 2a)

		[Fact]
		public void CaptureAndApplyShareNothingWithTheElement()
		{
			MapSet set = new MapSet();
			Linedef l = (Linedef)CollabTest.Rich(set, typeof(Linedef));
			LinedefState s = ImageCodec.Capture(l);
			string image = CollabTest.Hex(ImageCodec.Encode(s));
			l.Args[0] = 999;
			l.Tags[0] = 999;
			UniFields.SetFloat(l.Fields, "alpha", 0.75);
			l.Flags["blocking"] = false;
			Assert.Equal(image, CollabTest.Hex(ImageCodec.Encode(s)));

			Linedef target = (Linedef)CollabTest.Fresh(new MapSet(), typeof(Linedef));
			ImageCodec.Apply(s, target);
			string applied = CollabTest.Hex(CollabTest.Image(target));
			s.Args[1] = 999;
			s.Tags[1] = 999;
			s.Flags.Add(new KeyValuePair<string, bool>("probe", true));
			s.Fields.Add(new FieldEntry("probe", 0, 1));
			Assert.Equal(applied, CollabTest.Hex(CollabTest.Image(target)));
		}

		// Gives an element values the state will have to replace
		private static void Scribble(MapElement e)
		{
			e.Fields.Add("user_scribble", new UniValue(UniversalType.String, "x"));
			e.Fields.Add("alpha", new UniValue(UniversalType.Float, 0.1));
			Dictionary<string, bool>? flags = e is Vertex ? null : (Dictionary<string, bool>)CollabTest.Get(e, "flags")!;
			flags?.Add("zz_scribble", true);
			if(e is Linedef l) l.Tags = new List<int> { 4, 4, 4, 4 };
			if(e is Sector s) s.Tags = new List<int> { 8 };
			if(e is Vertex v) v.ZCeiling = 77;
		}

		[Fact]
		public void ApplyOverLiveValuesEqualsApplyOverAFreshElement()
		{
			foreach(Type t in CollabTest.ElementTypes)
			{
				ElementState s = ImageCodec.Capture(CollabTest.Rich(new MapSet(), t));
				string image = CollabTest.Hex(ImageCodec.Encode(s));
				MapSet set = new MapSet();
				MapElement fresh = CollabTest.Fresh(set, t), live = CollabTest.Fresh(set, t);
				Scribble(live);
				ImageCodec.Apply(s, fresh);
				ImageCodec.Apply(s, live);
				Assert.Equal(image, CollabTest.Hex(CollabTest.Image(fresh)));
				Assert.Equal(image, CollabTest.Hex(CollabTest.Image(live)));
			}
		}

		[Fact]
		public void ToolMadeThingScalesApplyExactly()
		{
			MapSet set = new MapSet();
			Thing t = set.CreateThing();
			t.SetScale(0, -2);
			byte[] image = CollabTest.Image(t);
			Thing copy = set.CreateThing();
			ImageCodec.Apply(Parse(RecordType.Thing, image), copy);
			Assert.Equal(0.0, copy.ScaleX);
			Assert.Equal(-2.0, copy.ScaleY);
			Assert.Equal(CollabTest.Hex(image), CollabTest.Hex(CollabTest.Image(copy)));
		}

		[Fact]
		public void CaptureCanonicalizesNaNAndNegativeZero()
		{
			MapSet set = new MapSet();
			Vertex v = set.CreateVertex(new Vector2D(-0.0, 1));
			Vertex w = set.CreateVertex(new Vector2D(0.0, 1));
			// The constructor's NaN is a negative quiet NaN from float.NaN
			w.ZFloor = BitConverter.Int64BitsToDouble(0x7FF0000000000001);
			Assert.Equal(BitConverter.DoubleToInt64Bits(-0.0), BitConverter.DoubleToInt64Bits(v.Position.x));
			Assert.Equal(CollabTest.Hex(CollabTest.Image(v)), CollabTest.Hex(CollabTest.Image(w)));
			Assert.Equal(ImageWriter.CanonicalNaNBits, BitConverter.DoubleToInt64Bits(ImageCodec.Capture(v).ZFloor));
		}

		#endregion

		#region ================== Round trip (test 3)

		[Fact]
		public void EveryTypeRoundTripsThroughBytes()
		{
			foreach(Type t in CollabTest.ElementTypes)
			{
				MapElement source = CollabTest.Rich(new MapSet(), t);
				byte[] image = CollabTest.Image(source);
				ElementState parsed = Parse(CollabTest.RecordTypeOf(t), image);
				Parse(CollabTest.RecordTypeOf(t), image, ImageLimits.ForFormat((MapSetIO)RuntimeHelpersNew(typeof(UniversalMapSetIO))));
				MapElement copy = CollabTest.Fresh(new MapSet(), t);
				ImageCodec.Apply(parsed, copy);
				Assert.Equal(CollabTest.Hex(image), CollabTest.Hex(CollabTest.Image(copy)));
				AssertSameByProperties(source, copy);
			}
		}

		internal static object RuntimeHelpersNew(Type t) { return System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t); }

		// Independent of the codec: the public view of both elements
		private static void AssertSameByProperties(MapElement a, MapElement b)
		{
			Assert.Equal(a.Fields.Keys.ToList(), b.Fields.Keys.ToList());
			foreach(string k in a.Fields.Keys)
			{
				Assert.Equal(a.Fields[k].Type, b.Fields[k].Type);
				Assert.Equal(a.Fields[k].Value, b.Fields[k].Value);
			}
			if(a is Vertex va && b is Vertex vb)
			{
				Assert.Equal(va.Position, vb.Position);
				Assert.Equal(va.ZFloor.ToString("R"), vb.ZFloor.ToString("R"));
				Assert.True(double.IsNaN(vb.ZCeiling));
			}
			else if(a is Linedef la && b is Linedef lb)
			{
				Assert.Equal(la.RawFlags, lb.RawFlags);
				Assert.Equal(la.GetFlags().ToList(), lb.GetFlags().ToList());
				Assert.Equal(la.Action, lb.Action);
				Assert.Equal(la.Activate, lb.Activate);
				Assert.Equal(la.Tags, lb.Tags);
				Assert.Equal(la.Args, lb.Args);
			}
			else if(a is Sidedef sa && b is Sidedef sb)
			{
				Assert.Equal(sa.OffsetX, sb.OffsetX);
				Assert.Equal(sa.OffsetY, sb.OffsetY);
				Assert.Equal(sa.HighTexture, sb.HighTexture);
				Assert.Equal(sa.MiddleTexture, sb.MiddleTexture);
				Assert.Equal(sa.LowTexture, sb.LowTexture);
				Assert.Equal(sa.LongHighTexture, sb.LongHighTexture);
				Assert.Equal(sa.GetFlags().ToList(), sb.GetFlags().ToList());
			}
			else if(a is Sector ca && b is Sector cb)
			{
				Assert.Equal(ca.FloorHeight, cb.FloorHeight);
				Assert.Equal(ca.CeilHeight, cb.CeilHeight);
				Assert.Equal(ca.FloorTexture, cb.FloorTexture);
				Assert.Equal(ca.CeilTexture, cb.CeilTexture);
				Assert.Equal(ca.LongCeilTexture, cb.LongCeilTexture);
				Assert.Equal(ca.Effect, cb.Effect);
				Assert.Equal(ca.Brightness, cb.Brightness);
				Assert.Equal(ca.Tags, cb.Tags);
				Assert.Equal(ca.GetFlags().ToList(), cb.GetFlags().ToList());
				Assert.Equal(ca.FloorSlope, cb.FloorSlope);
				Assert.Equal(ca.CeilSlope, cb.CeilSlope);
				Assert.True(double.IsNaN(cb.FloorSlopeOffset));
				Assert.Equal(ca.CeilSlopeOffset, cb.CeilSlopeOffset);
			}
			else if(a is Thing ta && b is Thing tb)
			{
				Assert.Equal(ta.Type, tb.Type);
				Assert.Equal(ta.Position, tb.Position);
				Assert.Equal(ta.AngleDoom, tb.AngleDoom);
				Assert.Equal(ta.Angle, tb.Angle);
				Assert.Equal(ta.Pitch, tb.Pitch);
				Assert.Equal(ta.Roll, tb.Roll);
				Assert.Equal(ta.ScaleX, tb.ScaleX);
				Assert.Equal(ta.ScaleY, tb.ScaleY);
				Assert.Equal(ta.RawFlags, tb.RawFlags);
				Assert.Equal(ta.GetFlags().ToList(), tb.GetFlags().ToList());
				Assert.Equal(ta.Tag, tb.Tag);
				Assert.Equal(ta.Action, tb.Action);
				Assert.Equal(ta.Args, tb.Args);
			}
		}

		[Fact]
		public void RecordsRoundTripWithTheirReferences()
		{
			MapSet set = new MapSet();
			Sidedef sd = (Sidedef)CollabTest.Rich(set, typeof(Sidedef));
			ElementRegistry reg = ElementRegistry.FromMap(set, 4);
			foreach(MapElement e in new MapElement[] { sd.Line, sd, sd.Sector, sd.Line.Start })
			{
				ElementRecord r = ElementRecord.Capture(e, reg);
				byte[] bytes = r.Encode();
				ElementRecord parsed;
				string error;
				Assert.True(ElementRecord.TryParse(bytes, ImageLimits.Default, out parsed, out error), error);
				Assert.Equal(r.Type, parsed.Type);
				Assert.Equal(r.Id, parsed.Id);
				Assert.Equal((r.Start, r.End, r.Front, r.Back, r.Sector), (parsed.Start, parsed.End, parsed.Front, parsed.Back, parsed.Sector));
				Assert.Equal(CollabTest.Hex(bytes), CollabTest.Hex(parsed.Encode()));
			}
			ElementRecord line = ElementRecord.Capture(sd.Line, reg);
			long id;
			reg.TryGetId(sd, out id);
			Assert.Equal(id, line.Front);
			Assert.Equal(ElementId.None, line.Back);
		}

		#endregion

		#region ================== Golden bytes (test 4)

		// Any layout change fails this on purpose; the Windows CI run checks the same bytes under .NET 8
		[Fact]
		public void ImagesAndRecordsMatchTheirGoldenBytes()
		{
			MapSet set = new MapSet();
			Vertex v = set.CreateVertex(new Vector2D(1.5, -2));
			v.ZCeiling = 8;
			v.Fields.Add("user_a", new UniValue(UniversalType.Integer, 7));
			// Written out by hand from the layout: x 1.5, y -2, zfloor NaN, zceiling 8, one field
			const string vertex = "000000000000f83f" + "00000000000000c0" + "000000000000f87f" + "0000000000002040"
				+ "01000000" + "06000000" + "7500730065007200" + "5f006100" + "00000000" + "00" + "07000000";
			Assert.Equal(vertex, CollabTest.Hex(CollabTest.Image(v)));

			// Also by hand: type 3004, x 1.5, y -2, z 0, angle 90, pitch 0, roll 0, scale 1 and 1, rawflags 0, flag ambush, tag 0, action 0, args 0, no fields
			Thing th = set.CreateThing();
			th.Update(3004, 1.5, -2, 0, 90, 0, 0, 1, 1, new Dictionary<string, bool>(StringComparer.Ordinal) { { "ambush", true } }, 0, 0, 0, new int[5]);
			const string thing = "bc0b0000" + "000000000000f83f" + "00000000000000c0" + "0000000000000000" + "5a000000" + "00000000" + "00000000"
				+ "000000000000f03f" + "000000000000f03f" + "0000" + "01000000" + "06000000" + "61006d006200750073006800" + "01" + "00000000" + "00000000"
				+ "0000000000000000000000000000000000000000" + "00000000";
			Assert.Equal(thing, CollabTest.Hex(CollabTest.Image(th)));

			var golden = new (Type type, string image, string hash)[]
			{
				(typeof(Vertex), GOLDEN_VERTEX, GOLDEN_VERTEX_HASH),
				(typeof(Linedef), GOLDEN_LINEDEF, GOLDEN_LINEDEF_HASH),
				(typeof(Sidedef), GOLDEN_SIDEDEF, GOLDEN_SIDEDEF_HASH),
				(typeof(Sector), GOLDEN_SECTOR, GOLDEN_SECTOR_HASH),
				(typeof(Thing), GOLDEN_THING, GOLDEN_THING_HASH),
			};
			string actual = "";
			bool same = true;
			foreach(var g in golden)
			{
				MapSet s = new MapSet();
				MapElement e = CollabTest.Rich(s, g.type);
				ElementRegistry reg = ElementRegistry.FromMap(s, 1);
				byte[] record = ElementRecord.Capture(e, reg).Encode();
				string image = CollabTest.Hex(CollabTest.Image(e)), hash = CollabTest.Hex(ElementRecord.Hash(record));
				actual += "\n" + g.type.Name + " image " + image + "\n" + g.type.Name + " hash " + hash;
				same &= image == g.image && hash == g.hash;
			}
			Assert.True(same, "golden bytes differ; actual:" + actual);
		}

		private const string GOLDEN_VERTEX = "00000000004a93c000000000003285400000000000803040000000000000f87f050000000800000075007300650072005f0069006e0074000000000000d6ffffff0500000061006c007000680061000100000001555555555555d53f0700000063006f006d006d0065006e007400020000000212000000610020002200710075006f007400650064002200200063006f006d006d0065006e0074000900000075007300650072005f0066006c0061006700030000000300080000006c006d005f0063006f006c006f0072000a000000000080ff00";
		private const string GOLDEN_VERTEX_HASH = "c8f0891b0a82410f7af3806aee64c6ba";
		private const string GOLDEN_LINEDEF = "0df0030000000800000062006c006f0063006b0069006e006700010a00000064006f006e00740070006500670074006f0070000004000000310030003200340001e2000000001c0000030000000c000000fdffffff7011010001000000feffffff2c0100000400000000000100050000000800000075007300650072005f0069006e0074000000000000d6ffffff0500000061006c007000680061000100000001555555555555d53f0700000063006f006d006d0065006e007400020000000212000000610020002200710075006f007400650064002200200063006f006d006d0065006e0074000900000075007300650072005f0066006c0061006700030000000300080000006c006d005f0063006f006c006f0072000a000000000080ff00";
		private const string GOLDEN_LINEDEF_HASH = "e5db818ba7e623cfaec86366b67351bc";
		private const string GOLDEN_SIDEDEF = "efffffff409c00002600000041005f0056004500520059005f004c004f004e0047005f0054004500580054005500520045005f004e0041004d0045002f0057004900540048002f0050004100540048002e0070006e006700080000005300540041005200540041004e00330008000000dc006e00ef006300f8006400e90000d8020000000a00000063006c00690070006d0069006400740065007800010a00000077007200610070006d006900640074006500780000050000000800000075007300650072005f0069006e0074000000000000d6ffffff0500000061006c007000680061000100000001555555555555d53f0700000063006f006d006d0065006e007400020000000212000000610020002200710075006f007400650064002200200063006f006d006d0065006e0074000900000075007300650072005f0066006c0061006700030000000300080000006c006d005f0063006f006c006f0072000a000000000080ff00";
		private const string GOLDEN_SIDEDEF_HASH = "099e3f9cbb85976764dfa7c22135ba4a";
		private const string GOLDEN_SECTOR = "c0ffffffc00000000800000046004c004f004f00520034005f0038000600000046005f0053004b00590031000900000090000000030000000500000006000000070000000200000006000000730069006c0065006e007400010f0000006e006f00660061006c006c0069006e006700640061006d0061006700650000000000000000d03f000000000000e0bf000000000000e83f000000000000f87f0000000000000000000000000000c03f000000000000f0bf0000000000002940050000000800000075007300650072005f0069006e0074000000000000d6ffffff0500000061006c007000680061000100000001555555555555d53f0700000063006f006d006d0065006e007400020000000212000000610020002200710075006f007400650064002200200063006f006d006d0065006e0074000900000075007300650072005f0066006c0061006700030000000300080000006c006d005f0063006f006c006f0072000a000000000080ff00";
		private const string GOLDEN_SECTOR_HASH = "989ca10c573d23801508ce01cca07ae1";
		private const string GOLDEN_THING = "a2260000000000000020594000000000000869c000000000006040408700000014000000e2ffffff000000000000e03f0000000000000040efbe030000000600000073006b0069006c006c003100010600000061006d0062007500730068000006000000730069006e0067006c006500014d000000500000000500000004000000030000000200000001000000050000000800000075007300650072005f0069006e0074000000000000d6ffffff0500000061006c007000680061000100000001555555555555d53f0700000063006f006d006d0065006e007400020000000212000000610020002200710075006f007400650064002200200063006f006d006d0065006e0074000900000075007300650072005f0066006c0061006700030000000300080000006c006d005f0063006f006c006f0072000a000000000080ff00";
		private const string GOLDEN_THING_HASH = "62faffbee2af60316c631a53468f3e76";

		#endregion

		#region ================== Negative zero in a saved file (test 9)

		// Report only: how the UDMF writer's number format prints -0.0 on this runtime
		[Fact]
		public void ReportsHowTheUdmfNumberFormatPrintsNegativeZero()
		{
			const string format = "0.0##############";
			string neg = (-0.0).ToString(format, CultureInfo.InvariantCulture), pos = (0.0).ToString(format, CultureInfo.InvariantCulture);
			Console.WriteLine("udmf number format: -0.0 prints \"" + neg + "\", +0.0 prints \"" + pos + "\" (" + (neg == pos ? "same" : "different") + ") on "
				+ (Type.GetType("Mono.Runtime") != null ? "Mono " + Environment.Version : System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription));
		}

		#endregion

		#region ================== Real map (test 8)

		private const string TEXTMAP = @"namespace = ""zandronum"";
vertex { x = 0.0; y = 0.0; }
vertex { x = 128.0; y = 0.0; zfloor = 8.0; }
vertex { x = 128.0; y = 128.0; }
vertex { x = 0.0; y = 128.0; zceiling = 120.5; }
vertex { x = 64.0; y = 64.0; }
vertex { x = 96.0; y = 64.0; }
linedef { v1 = 0; v2 = 1; sidefront = 0; blocking = true; special = 80; arg0 = 5; arg1 = 255; id = 3; moreids = ""4 9""; playeruse = true; repeatspecial = true; comment = ""door line""; }
linedef { v1 = 1; v2 = 2; sidefront = 1; blocking = true; dontpegtop = true; user_weight = 2.5; }
linedef { v1 = 2; v2 = 3; sidefront = 2; blocking = true; alpha = 0.5; renderstyle = ""translucent""; }
linedef { v1 = 3; v2 = 0; sidefront = 3; blocking = true; locknumber = 2; }
linedef { v1 = 4; v2 = 5; sidefront = 4; sideback = 5; twosided = true; }
sidedef { sector = 0; texturemiddle = ""STARTAN3""; offsetx = 16; }
sidedef { sector = 0; texturemiddle = ""STARTAN3""; light = 16; lightabsolute = true; scalex_mid = 2.0; }
sidedef { sector = 0; texturemiddle = ""textures/long/name.png""; offsety = -8; clipmidtex = true; }
sidedef { sector = 0; texturemiddle = ""-""; texturetop = ""BIGDOOR2""; }
sidedef { sector = 1; texturemiddle = ""MIDGRATE""; }
sidedef { sector = 1; }
sector { heightfloor = 0; heightceiling = 128; texturefloor = ""FLOOR4_8""; textureceiling = ""CEIL3_5""; lightlevel = 160; special = 9; id = 7; moreids = ""8""; lightcolor = 16744448; gravity = 0.5; silent = true; }
sector { heightfloor = 16; heightceiling = 112; texturefloor = ""FLAT1""; textureceiling = ""F_SKY1""; lightlevel = 255; floorplane_a = 0.0; floorplane_b = 0.1; floorplane_c = 1.0; floorplane_d = -8.0; user_note = ""slope""; }
thing { x = 32.0; y = 32.0; type = 1; angle = 90; skill1 = true; skill2 = true; skill3 = true; single = true; }
thing { x = 96.5; y = 32.25; height = 24.0; type = 9890; angle = 45; pitch = 10; roll = -5; scalex = 0.5; scaley = 2.0; ambush = true; special = 80; arg0 = 1; arg2 = 3; id = 12; alpha = 0.25; user_count = 3; }
thing { x = 64.0; y = 100.0; type = 3004; angle = 0; dormant = true; }
";

		private static readonly string[] statics = { "thisasm", "scriptconfigs", "settings", "errorlogger" };

		[Fact]
		public void EveryElementOfARealMapPassesAndRoundTrips()
		{
			object?[] previous = statics.Select(name => typeof(General).GetField(name, Static)!.GetValue(null)).ToArray();
			try
			{
				typeof(General).GetField("thisasm", Static)!.SetValue(null, typeof(General).Assembly);
				typeof(General).GetField("scriptconfigs", Static)!.SetValue(null, new Dictionary<string, ScriptConfiguration>());
				typeof(General).GetField("settings", Static)!.SetValue(null, new ProgramConfiguration());
				typeof(General).GetField("errorlogger", Static)!.SetValue(null, new ErrorLogger());
				string dir = Path.Combine(Path.GetDirectoryName(typeof(Configuration).Assembly.Location)!, "Configurations");
				var cfg = new Configuration(Path.Combine(dir, "Zandronum_DoomUDMF.cfg"), true);
				Assert.False(cfg.ErrorResult, cfg.ErrorDescription);
				GameConfiguration config = new GameConfiguration(cfg);
				typeof(MapManager).GetField("config", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(fake.Map, config);

				CheckMap("inline TEXTMAP", System.Text.Encoding.ASCII.GetBytes(TEXTMAP), config, true);
				string? extra = Environment.GetEnvironmentVariable("UDB_COLLAB_TEXTMAP");
				if(!string.IsNullOrEmpty(extra)) CheckMap(extra, File.ReadAllBytes(extra), config, false);
			}
			finally
			{
				for(int i = 0; i < statics.Length; i++) typeof(General).GetField(statics[i], Static)!.SetValue(null, previous[i]);
			}
		}

		private static void CheckMap(string name, byte[] textmap, GameConfiguration config, bool inline)
		{
			// The managed field types, as UniversalMapSetIO builds them for a real load
			var uifields = new Dictionary<MapElementType, Dictionary<string, UniversalType>>();
			foreach(var (type, data) in new[] { (MapElementType.LINEDEF, config.LinedefFields), (MapElementType.SECTOR, config.SectorFields),
				(MapElementType.SIDEDEF, config.SidedefFields), (MapElementType.THING, config.ThingFields), (MapElementType.VERTEX, config.VertexFields) })
			{
				uifields[type] = new Dictionary<string, UniversalType>(StringComparer.Ordinal);
				foreach(UniversalFieldInfo ufi in data.Where(o => o.Managed)) uifields[type][ufi.Name] = (UniversalType)ufi.Type;
			}

			MapSet map = new MapSet();
			map.BeginAddRemove();
			new UniversalStreamReader(uifields).Read(map, new MemoryStream(textmap));
			map.EndAddRemove();
			if(inline)
			{
				Assert.Equal(6, map.Vertices.Count);
				Assert.Equal(3, map.Things.Count);
				Assert.Equal(new List<int> { 3, 4, 9 }, map.Linedefs.First().Tags);
				Assert.True(double.IsNaN(map.Sectors.First().FloorSlopeOffset));
			}

			ImageLimits limits = ImageLimits.ForFormat((MapSetIO)RuntimeHelpersNew(typeof(UniversalMapSetIO)));
			ElementRegistry reg = ElementRegistry.FromMap(map, 1);
			List<MapElement> all = map.Vertices.Cast<MapElement>().Concat(map.Linedefs).Concat(map.Sidedefs).Concat(map.Sectors).Concat(map.Things).ToList();
			List<string> refusals = new List<string>();
			MapSet target = new MapSet();
			target.BeginAddRemove();
			foreach(MapElement e in all)
			{
				byte[] record = ElementRecord.Capture(e, reg).Encode();
				ElementRecord parsed;
				string error;
				if(!ElementRecord.TryParse(record, limits, out parsed, out error))
				{
					refusals.Add(e.ElementType + " " + e.Index + ": " + error);
					continue;
				}
				MapElement copy = e is Sidedef ? CollabTest.Fresh(target, typeof(Sidedef)) : CollabTest.Fresh(target, e.GetType());
				ImageCodec.Apply(parsed.State, copy);
				if(CollabTest.Hex(CollabTest.Image(copy)) != CollabTest.Hex(CollabTest.Image(e))) refusals.Add(e.ElementType + " " + e.Index + ": does not round-trip");
			}
			Assert.True(refusals.Count == 0, name + ":\n" + string.Join("\n", refusals.Take(40)));

			// Capture, encode and hash of every record: the cost a whole-map audit pays
			Stopwatch sw = Stopwatch.StartNew(), hashing = new Stopwatch();
			int bytes = 0;
			ImageWriter w = new ImageWriter(4096);
			foreach(MapElement e in all)
			{
				w.Reset();
				ElementRecord.Capture(e, reg).Encode(w);
				byte[] record = w.ToArray();
				bytes += record.Length;
				hashing.Start();
				ElementRecord.Hash(record);
				hashing.Stop();
			}
			sw.Stop();
			Console.WriteLine("collab real map " + name + ": " + map.Vertices.Count + " vertices, " + map.Linedefs.Count + " linedefs, " + map.Sidedefs.Count + " sidedefs, "
				+ map.Sectors.Count + " sectors, " + map.Things.Count + " things; " + all.Count + " records, " + bytes + " bytes; capture+encode+hash "
				+ sw.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture) + " ms ("
				+ (sw.Elapsed.TotalMilliseconds * 100000 / all.Count).ToString("0", CultureInfo.InvariantCulture) + " ms per 100,000), of which hash "
				+ hashing.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture) + " ms");
		}

		#endregion
	}
}
