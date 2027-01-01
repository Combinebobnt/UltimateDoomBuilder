using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Types;
using System.Diagnostics;
using System.Globalization;

namespace Builder.Tests
{
	// Remote images and records must never crash UDB: seeded mutants, hand-written hostile cases and the format tier
	[Collection("GeneralStatics")]
	public class CollabImageFuzzTests : IDisposable
	{
		private const string InternalError = "internal parser error";
		private const long PositiveInfinityBits = 0x7FF0000000000000;
		private readonly CollabFakeMap fake = new CollabFakeMap();

		public void Dispose() { fake.Dispose(); }

		#region ================== Shared

		private static Type ElementTypeOf(RecordType t)
		{
			switch(t)
			{
				case RecordType.Vertex: return typeof(Vertex);
				case RecordType.Linedef: return typeof(Linedef);
				case RecordType.Sidedef: return typeof(Sidedef);
				case RecordType.Sector: return typeof(Sector);
				default: return typeof(Thing);
			}
		}

		// Null when accepted, else the refusal; an exception escaping the parser fails the caller's try
		private static string? ImageError(RecordType type, byte[] b, ImageLimits? limits = null)
		{
			ElementState state;
			string error;
			return ImageParser.TryParse(type, b, limits ?? ImageLimits.Default, out state, out error) ? null : error;
		}

		private static string Refused(RecordType type, byte[] b, ImageLimits? limits = null)
		{
			string? error = ImageError(type, b, limits);
			Assert.True(error != null, type + " accepted " + CollabTest.Hex(b));
			Assert.False(error!.StartsWith(InternalError), error);
			return error;
		}

		private static void Accepted(RecordType type, byte[] b, ImageLimits? limits = null)
		{
			string? error = ImageError(type, b, limits);
			Assert.True(error == null, type + " refused: " + error);
		}

		private static string RecordRefused(byte[] b)
		{
			ElementRecord r;
			string error;
			Assert.False(ElementRecord.TryParse(b, ImageLimits.Default, out r, out error), "record accepted " + CollabTest.Hex(b));
			Assert.False(error.StartsWith(InternalError), error);
			return error;
		}

		private static void Put32(byte[] b, int at, uint v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); b[at + 2] = (byte)(v >> 16); b[at + 3] = (byte)(v >> 24); }
		private static uint Get32(byte[] b, int at) { return (uint)(b[at] | (b[at + 1] << 8) | (b[at + 2] << 16) | (b[at + 3] << 24)); }
		private static void Put64(byte[] b, int at, long v) { Put32(b, at, (uint)v); Put32(b, at + 4, (uint)(v >> 32)); }

		// Offsets where the parser reads a u32 count: all ones there is refused by the remaining-bytes rule at that offset.
		// The bytes before the overwrite are unchanged, so the parse reaches it on the same path as the original.
		private static List<int> CountSlots(RecordType type, byte[] image)
		{
			List<int> slots = new List<int>();
			for(int i = 0; i + 4 <= image.Length; i++)
			{
				byte[] m = (byte[])image.Clone();
				Put32(m, i, uint.MaxValue);
				string? error = ImageError(type, m);
				if(error != null && error.StartsWith("offset " + i + ": ") && error.Contains("count 4294967295 exceeds the remaining bytes")) slots.Add(i);
			}
			return slots;
		}

		// Offsets where the parser reads an f64: infinity there is refused as not finite at that offset
		private static List<int> DoubleSlots(RecordType type, byte[] image)
		{
			List<int> slots = new List<int>();
			for(int i = 0; i + 8 <= image.Length; i++)
			{
				byte[] m = (byte[])image.Clone();
				Put64(m, i, PositiveInfinityBits);
				string? error = ImageError(type, m);
				if(error != null && error.StartsWith("offset " + i + ": ") && (error.EndsWith(" is not finite") || error.EndsWith(" is infinite"))) slots.Add(i);
			}
			return slots;
		}

		private static List<KeyValuePair<string, bool>>? FlagsOf(ElementState s)
		{
			if(s is LinedefState l) return l.Flags;
			if(s is SidedefState sd) return sd.Flags;
			if(s is SectorState sc) return sc.Flags;
			if(s is ThingState t) return t.Flags;
			return null;
		}

		// From the layout, independent of the parser: every u32 count and string length the image holds
		private static int ExpectedCountSlots(ElementState s)
		{
			int n = 1 + s.Fields.Count + s.Fields.Count(f => f.Value is string);
			List<KeyValuePair<string, bool>>? flags = FlagsOf(s);
			if(flags != null) n += 1 + flags.Count;
			if(s is LinedefState) n += 1;
			if(s is SidedefState) n += 3;
			if(s is SectorState) n += 2 + 1;
			return n;
		}

		private static int ExpectedDoubleSlots(ElementState s)
		{
			int n = s.Fields.Count(f => f.Value is double);
			if(s is VertexState) n += 4;
			if(s is SectorState) n += 8;
			if(s is ThingState) n += 5;
			return n;
		}

		// Positions, in slot order, of the fields where NaN means unset
		private static int[] NaNSlotIndices(RecordType t)
		{
			if(t == RecordType.Vertex) return new[] { 2, 3 };
			if(t == RecordType.Sector) return new[] { 3, 7 };
			return new int[0];
		}

		private sealed class Sample
		{
			public RecordType Type;
			public byte[] Image = null!;
			public byte[] Record = null!;
			public int HeaderBytes;
			public List<int> CountSlots = null!, DoubleSlots = null!;
		}

		// A rich and a default element per type, as images and records, with their slots found and checked against the layout
		private static List<Sample> Samples(Type t)
		{
			List<Sample> samples = new List<Sample>();
			foreach(bool rich in new[] { true, false })
			{
				MapSet set = new MapSet();
				MapElement e = rich ? CollabTest.Rich(set, t) : CollabTest.Fresh(set, t);
				ElementRegistry reg = ElementRegistry.FromMap(set, 3);
				Sample s = new Sample();
				s.Type = CollabTest.RecordTypeOf(t);
				ElementState state = ImageCodec.Capture(e);
				s.Image = ImageCodec.Encode(state);
				s.Record = ElementRecord.Capture(e, reg).Encode();
				s.HeaderBytes = s.Record.Length - s.Image.Length;
				s.CountSlots = CountSlots(s.Type, s.Image);
				s.DoubleSlots = DoubleSlots(s.Type, s.Image);
				Assert.True(s.CountSlots.Count == ExpectedCountSlots(state), t.Name + (rich ? " rich" : " default") + ": count slots found at " + string.Join(",", s.CountSlots) + ", layout has " + ExpectedCountSlots(state));
				Assert.True(s.DoubleSlots.Count == ExpectedDoubleSlots(state), t.Name + (rich ? " rich" : " default") + ": f64 slots found at " + string.Join(",", s.DoubleSlots) + ", layout has " + ExpectedDoubleSlots(state));
				samples.Add(s);
			}
			return samples;
		}

		#endregion

		#region ================== Corrupt input (test 5)

		private static readonly long[] doublepoison =
		{
			0x7FF8000000000001, unchecked((long)0xFFF8000000000000), 0x7FF0000000000001, 0x7FFFFFFFFFFFFFFF, ImageWriter.CanonicalNaNBits,
			PositiveInfinityBits, unchecked((long)0xFFF0000000000000), unchecked((long)0x8000000000000000)
		};

		private static byte[] Mutate(Xorshift64 rng, byte[] b, List<int> countslots, List<int> doubleslots)
		{
			// A stacked mutation may have shortened the bytes below some slots
			countslots = countslots.Where(o => o + 4 <= b.Length).ToList();
			doubleslots = doubleslots.Where(o => o + 8 <= b.Length).ToList();
			int op = rng.Below(9);
			switch(op)
			{
				case 0: // bit flip
				{
					if(b.Length == 0) return b;
					byte[] m = (byte[])b.Clone();
					m[rng.Below(m.Length)] ^= (byte)(1 << rng.Below(8));
					return m;
				}
				case 1: // byte overwrite
				{
					if(b.Length == 0) return b;
					byte[] m = (byte[])b.Clone();
					m[rng.Below(m.Length)] = rng.Byte();
					return m;
				}
				case 2: // truncation
				{
					byte[] m = new byte[rng.Below(b.Length)];
					Buffer.BlockCopy(b, 0, m, 0, m.Length);
					return m;
				}
				case 3: // appended bytes
					return b.Concat(rng.Bytes(1 + rng.Below(16))).ToArray();
				case 4: // duplicated slice
				{
					if(b.Length == 0) return b;
					int from = rng.Below(b.Length), count = 1 + rng.Below(Math.Min(32, b.Length - from)), at = rng.Below(b.Length + 1);
					return b.Take(at).Concat(b.Skip(from).Take(count)).Concat(b.Skip(at)).ToArray();
				}
				case 5: // swapped slices
				{
					if(b.Length < 2) return b;
					int count = 1 + rng.Below(Math.Min(16, b.Length / 2));
					int x = rng.Below(b.Length - count + 1), y = rng.Below(b.Length - count + 1);
					byte[] m = (byte[])b.Clone();
					Buffer.BlockCopy(b, x, m, y, count);
					Buffer.BlockCopy(b, y, m, x, count);
					return m;
				}
				case 6: // a u32 count slot set to an edge value
				{
					if(countslots.Count == 0) return b;
					byte[] m = (byte[])b.Clone();
					int at = countslots[rng.Below(countslots.Count)];
					uint cur = Get32(m, at);
					uint[] values = { 0, 1, int.MaxValue, uint.MaxValue, cur + 1, cur - 1 };
					Put32(m, at, values[rng.Below(values.Length)]);
					return m;
				}
				case 7: // an f64 slot set to a NaN payload, an infinity or -0.0
				{
					if(doubleslots.Count == 0) return b;
					byte[] m = (byte[])b.Clone();
					Put64(m, doubleslots[rng.Below(doubleslots.Count)], doublepoison[rng.Below(doublepoison.Length)]);
					return m;
				}
				default: // noise
					return rng.Bytes(rng.Below(b.Length + 32));
			}
		}

		private static int Rounds()
		{
			int rounds;
			string? env = Environment.GetEnvironmentVariable("UDB_COLLAB_FUZZ_ROUNDS");
			return !string.IsNullOrEmpty(env) && int.TryParse(env, NumberStyles.Integer, CultureInfo.InvariantCulture, out rounds) && rounds > 0 ? rounds : 5000;
		}

		[Fact]
		public void MutatedImagesAndRecordsNeverThrowAndAcceptedOnesAreStable()
		{
			int rounds = Rounds();
			Stopwatch sw = Stopwatch.StartNew();
			foreach(Type t in CollabTest.ElementTypes)
			{
				List<Sample> samples = Samples(t);
				ulong seed = 0xC011AB00UL + (ulong)CollabTest.RecordTypeOf(t);
				Xorshift64 rng = new Xorshift64(seed);
				MapSet set = null!;
				int imagesaccepted = 0, recordsaccepted = 0;
				for(int round = 0; round < rounds; round++)
				{
					// A new set per batch, filled inside BeginAddRemove so its arrays grow by doubling
					if(round % 1000 == 0)
					{
						set = new MapSet();
						set.BeginAddRemove();
					}
					Sample s = samples[round % samples.Count];
					byte[] mutant = Mutate(rng, s.Image, s.CountSlots, s.DoubleSlots);
					if(rng.Below(4) == 0) mutant = Mutate(rng, mutant, s.CountSlots, s.DoubleSlots);
					string where = t.Name + " image, seed 0x" + seed.ToString("x") + ", round " + round + ", mutant " + CollabTest.Hex(mutant);
					try
					{
						if(CheckImage(s.Type, mutant, rng, set, where)) imagesaccepted++;
					}
					catch(Exception e)
					{
						// Assertion messages already carry the seed and mutant; this adds them to any other exception
						throw new InvalidOperationException(where + ": " + e.Message, e);
					}

					List<int> recordcounts = s.CountSlots.Select(o => o + s.HeaderBytes).Concat(new[] { s.HeaderBytes - 4 }).ToList();
					List<int> recorddoubles = s.DoubleSlots.Select(o => o + s.HeaderBytes).ToList();
					byte[] record = Mutate(rng, s.Record, recordcounts, recorddoubles);
					where = t.Name + " record, seed 0x" + seed.ToString("x") + ", round " + round + ", mutant " + CollabTest.Hex(record);
					try
					{
						if(CheckRecord(record, set, where)) recordsaccepted++;
					}
					catch(Exception e)
					{
						throw new InvalidOperationException(where + ": " + e.Message, e);
					}
				}
				Console.WriteLine("collab fuzz " + t.Name + ": " + rounds + " rounds, " + imagesaccepted + " images and " + recordsaccepted + " records accepted");
			}
			Console.WriteLine("collab fuzz: " + rounds + " rounds per type in " + sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s");
		}

		// True when the mutant was accepted; every check on an accepted mutant runs here
		private static bool CheckImage(RecordType type, byte[] mutant, Xorshift64 rng, MapSet set, string where)
		{
			ElementState state;
			string error;
			bool ok = ImageParser.TryParse(type, mutant, ImageLimits.Default, out state, out error);
			Assert.True(ok || !error.StartsWith(InternalError), where + ": " + error);

			// The same bytes inside a larger buffer give the same answer
			int before = rng.Below(24), after = rng.Below(24);
			byte[] buffer = rng.Bytes(before).Concat(mutant).Concat(rng.Bytes(after)).ToArray();
			ElementState inner;
			string innererror;
			bool innerok = ImageParser.TryParse(type, buffer, before, mutant.Length, ImageLimits.Default, out inner, out innererror);
			Assert.True(innerok == ok && innererror == error, where + ": at offset " + before + " gives " + (innerok ? "accepted" : innererror) + ", alone " + (ok ? "accepted" : error));

			// Slices that overrun the buffer are refused, never thrown
			foreach(var (offset, length) in new[] { (before, mutant.Length + after + 1), (-1, mutant.Length), (before, -1), (buffer.Length + 1, 0), (int.MaxValue, int.MaxValue) })
			{
				Assert.False(ImageParser.TryParse(type, buffer, offset, length, ImageLimits.Default, out inner, out innererror), where + ": slice " + offset + "+" + length + " accepted");
				Assert.True(innererror.Contains("overruns"), where + ": slice " + offset + "+" + length + ": " + innererror);
			}

			if(!ok) return false;
			Assert.Equal(CollabTest.Hex(mutant), CollabTest.Hex(ImageCodec.Encode(state)));
			MapElement fresh = CollabTest.Fresh(set, ElementTypeOf(type));
			ImageCodec.Apply(state, fresh);
			Assert.True(CollabTest.Hex(CollabTest.Image(fresh)) == CollabTest.Hex(mutant), where + ": recapture after Apply gives " + CollabTest.Hex(CollabTest.Image(fresh)));
			return true;
		}

		private static bool CheckRecord(byte[] mutant, MapSet set, string where)
		{
			ElementRecord record;
			string error;
			bool ok = ElementRecord.TryParse(mutant, ImageLimits.Default, out record, out error);
			Assert.True(ok || !error.StartsWith(InternalError), where + ": " + error);
			byte[] buffer = new byte[mutant.Length + 7];
			Buffer.BlockCopy(mutant, 0, buffer, 3, mutant.Length);
			ElementRecord inner;
			string innererror;
			bool innerok = ElementRecord.TryParse(buffer, 3, mutant.Length, ImageLimits.Default, out inner, out innererror);
			Assert.True(innerok == ok && innererror == error, where + ": at offset 3 gives " + (innerok ? "accepted" : innererror) + ", alone " + (ok ? "accepted" : error));
			Assert.False(ElementRecord.TryParse(buffer, 3, mutant.Length + 5, ImageLimits.Default, out inner, out innererror), where + ": overrunning slice accepted");

			if(!ok) return false;
			Assert.Equal(CollabTest.Hex(mutant), CollabTest.Hex(record.Encode()));
			MapElement fresh = CollabTest.Fresh(set, ElementTypeOf(record.Type));
			ImageCodec.Apply(record.State, fresh);
			Assert.True(CollabTest.Hex(CollabTest.Image(fresh)) == CollabTest.Hex(ImageCodec.Encode(record.State)), where + ": recapture after Apply differs");
			return true;
		}

		#endregion

		#region ================== Hostile cases (test 6)

		private static ElementState Minimal(RecordType t)
		{
			switch(t)
			{
				case RecordType.Vertex: return new VertexState();
				case RecordType.Linedef: return new LinedefState();
				case RecordType.Sidedef: return new SidedefState();
				case RecordType.Sector: return new SectorState();
				default: return new ThingState();
			}
		}

		private static readonly RecordType[] types = { RecordType.Vertex, RecordType.Linedef, RecordType.Sidedef, RecordType.Sector, RecordType.Thing };

		[Fact]
		public void EmptyAndMissingInputIsRefused()
		{
			foreach(RecordType t in types)
			{
				Accepted(t, ImageCodec.Encode(Minimal(t)));
				Assert.Contains("needs", Refused(t, new byte[0]));
				ElementState s;
				string error;
				Assert.False(ImageParser.TryParse(t, null!, ImageLimits.Default, out s, out error));
				Assert.Equal("no input", error);
			}
			RecordRefused(new byte[0]);
			Assert.Contains("unknown record type", Refused((RecordType)0, ImageCodec.Encode(new VertexState())));
			Assert.Contains("unknown record type", Refused((RecordType)6, ImageCodec.Encode(new VertexState())));
		}

		[Fact]
		public void EveryCountAtFourBillionIsRefusedBeforeAllocating()
		{
			foreach(Type t in CollabTest.ElementTypes)
			{
				Stopwatch sw = Stopwatch.StartNew();
				// Samples() asserts that the refusals land on exactly the layout's count slots
				List<Sample> samples = Samples(t);
				sw.Stop();
				Assert.True(sw.Elapsed.TotalSeconds < 2, t.Name + ": slot scan took " + sw.Elapsed.TotalSeconds + " s");
				foreach(Sample s in samples)
				{
					foreach(int slot in s.CountSlots)
					{
						byte[] m = (byte[])s.Image.Clone();
						Put32(m, slot, uint.MaxValue);
						Assert.Contains("exceeds the remaining bytes", Refused(s.Type, m));
					}
					byte[] r = (byte[])s.Record.Clone();
					Put32(r, s.HeaderBytes - 4, uint.MaxValue);
					Assert.StartsWith("offset " + (s.HeaderBytes - 4) + ": image length: count 4294967295 exceeds the remaining bytes", RecordRefused(r));
				}
			}
		}

		[Fact]
		public void NaNInfinityAndNegativeZeroFollowTheirRules()
		{
			foreach(Type t in CollabTest.ElementTypes)
			{
				Sample s = Samples(t)[0];
				int[] nanslots = NaNSlotIndices(s.Type);
				for(int i = 0; i < s.DoubleSlots.Count; i++)
				{
					int at = s.DoubleSlots[i];
					string what = t.Name + " f64 slot " + i + " at " + at;
					byte[] m = (byte[])s.Image.Clone();

					Put64(m, at, ImageWriter.CanonicalNaNBits);
					string? error = ImageError(s.Type, m);
					if(nanslots.Contains(i)) Assert.True(error == null, what + ": canonical NaN refused: " + error);
					else Assert.True(error != null && error.EndsWith(" is not finite"), what + ": canonical NaN gives " + error);

					foreach(long payload in new[] { 0x7FF8000000000001, unchecked((long)0xFFF8000000000000), 0x7FF0000000000001 })
					{
						Put64(m, at, payload);
						error = Refused(s.Type, m);
						Assert.True(error.Contains(nanslots.Contains(i) ? "not in canonical form" : " is not finite"), what + ": NaN payload " + payload.ToString("x") + " gives " + error);
					}
					foreach(long inf in new[] { PositiveInfinityBits, unchecked((long)0xFFF0000000000000) })
					{
						Put64(m, at, inf);
						error = Refused(s.Type, m);
						Assert.True(error.EndsWith(" is not finite") || error.EndsWith(" is infinite"), what + ": infinity gives " + error);
					}
					Put64(m, at, unchecked((long)0x8000000000000000));
					Assert.Contains("not in canonical form", Refused(s.Type, m));
				}
			}
		}

		private static object ValueOf(FieldKind k)
		{
			switch(k)
			{
				case FieldKind.Int: return 7;
				case FieldKind.Double: return 2.5;
				case FieldKind.String: return "abc";
				default: return true;
			}
		}

		private static readonly FieldKind[] kinds = { FieldKind.Int, FieldKind.Double, FieldKind.String, FieldKind.Bool };

		[Fact]
		public void FieldTypeAndKindMustBeAPairUdbCanStore()
		{
			List<int> numbers = Enumerable.Range(-1, 30).Concat(new[] { 1000, int.MinValue, int.MaxValue }).ToList();
			foreach(int type in numbers)
			{
				FieldKind want;
				bool known = ImageParser.TryKindOf(type, out want);
				foreach(FieldKind k in kinds)
				{
					VertexState s = new VertexState();
					s.Fields.Add(new FieldEntry("user_x", type, ValueOf(k)));
					byte[] b = ImageCodec.Encode(s);
					if(known && want == k) Accepted(RecordType.Vertex, b);
					else Assert.Contains("field type " + type, Refused(RecordType.Vertex, b));
				}
			}

			// Kind byte outside the four kinds; the int value is the image's last four bytes
			VertexState v = new VertexState();
			v.Fields.Add(new FieldEntry("user_x", (int)UniversalType.Integer, 5));
			byte[] img = ImageCodec.Encode(v);
			foreach(byte kind in new byte[] { 4, 255 })
			{
				img[img.Length - 5] = kind;
				Assert.Contains("unknown field value kind " + kind, Refused(RecordType.Vertex, img));
			}
		}

		// The parser's type-to-kind table against the casts UniValue.ReadWrite makes; unsupported members are pinned
		[Fact]
		public void FieldKindTableMatchesUniValueReadWrite()
		{
			// ReadWrite reaches General.Fail for these, which quits UDB, so they are pinned rather than called
			var unsupported = new HashSet<UniversalType>
			{
				UniversalType.RandomInteger, UniversalType.RandomFloat, UniversalType.ThingRadius, UniversalType.ThingHeight,
				UniversalType.PolyobjectNumber, UniversalType.EnumOptionAndBits
			};
			foreach(UniversalType t in Enum.GetValues(typeof(UniversalType)))
			{
				FieldKind want;
				bool known = ImageParser.TryKindOf((int)t, out want);
				if(unsupported.Contains(t))
				{
					Assert.False(known, t + " is pinned as unsupported but the parser's table takes it");
					continue;
				}
				Assert.True(known, t + " is neither in the parser's table nor pinned as unsupported");
				int casts = 0;
				foreach(FieldKind k in kinds)
				{
					byte[] bytes;
					using(MemoryStream ms = new MemoryStream())
					{
						try
						{
							using(SerializerStream w = new SerializerStream(ms))
							{
								w.Begin();
								new UniValue((int)t, ValueOf(k)).ReadWrite(w);
								w.End();
							}
						}
						catch(InvalidCastException)
						{
							continue;
						}
						bytes = ms.ToArray();
					}
					casts++;
					Assert.True(want == k, t + ": ReadWrite takes a " + k + ", the parser's table says " + want);
					UniValue back = new UniValue();
					using(DeserializerStream r = new DeserializerStream(new MemoryStream(bytes)))
					{
						r.Begin();
						back.ReadWrite(r);
					}
					Assert.Equal((int)t, back.Type);
					Assert.Equal(ValueOf(k), back.Value);
				}
				Assert.True(casts == 1, t + ": ReadWrite takes " + casts + " of the four kinds");
			}
			foreach(int outside in new[] { -1, 27, int.MaxValue, int.MinValue })
			{
				FieldKind k;
				Assert.False(ImageParser.TryKindOf(outside, out k), outside + " is no UniversalType but the table takes it");
			}
		}

		[Fact]
		public void BadBoolsKeysNamesAndTrailingBytesAreRefused()
		{
			// Bool byte 2 in a flag value and in a field value
			LinedefState l = new LinedefState();
			l.Flags.Add(new KeyValuePair<string, bool>("ab", true));
			byte[] b = ImageCodec.Encode(l);
			// rawflags 2, count 4, key length 4, two code units
			Assert.Equal(1, b[14]);
			b[14] = 2;
			Assert.Contains("bool byte 2", Refused(RecordType.Linedef, b));
			VertexState vb = new VertexState();
			vb.Fields.Add(new FieldEntry("user_b", (int)UniversalType.Boolean, true));
			b = ImageCodec.Encode(vb);
			b[b.Length - 1] = 2;
			Assert.Contains("bool byte 2", Refused(RecordType.Vertex, b));

			// Empty texture names
			foreach(Action<SidedefState> set in new Action<SidedefState>[] { s => s.TexHigh = "", s => s.TexMid = "", s => s.TexLow = "" })
			{
				SidedefState sd = new SidedefState();
				set(sd);
				Assert.Contains("texture is empty", Refused(RecordType.Sidedef, ImageCodec.Encode(sd)));
			}
			Assert.Contains("texture is empty", Refused(RecordType.Sector, ImageCodec.Encode(new SectorState { FloorTex = "" })));
			Assert.Contains("texture is empty", Refused(RecordType.Sector, ImageCodec.Encode(new SectorState { CeilTex = "" })));

			// Field keys
			foreach(var (key, rule) in new[] { ("", "field key is empty"), ("User_X", "not a valid UDMF name"), ("user x", "not a valid UDMF name"), (" user", "not a valid UDMF name"),
				("1user", "not a valid UDMF name"), ("user=x", "not a valid UDMF name"), ("useré", "not a valid UDMF name") })
			{
				VertexState v = new VertexState();
				v.Fields.Add(new FieldEntry(key, (int)UniversalType.Integer, 1));
				Assert.True(Refused(RecordType.Vertex, ImageCodec.Encode(v)).Contains(rule), "field key \"" + key + "\"");
			}

			// Flag keys, numeric ones allowed
			foreach(var (key, rule) in new[] { ("", "empty key"), ("a=b", "outside a-z"), ("a b", "outside a-z"), ("Blocking", "outside a-z"), ("a\"b", "outside a-z"),
				(new string('a', ImageLimits.MaxFlagKey + 1), "over the 64 cap") })
			{
				ThingState t = new ThingState();
				t.Flags.Add(new KeyValuePair<string, bool>(key, true));
				Assert.True(Refused(RecordType.Thing, ImageCodec.Encode(t)).Contains(rule), "flag key \"" + key + "\"");
			}
			ThingState numeric = new ThingState();
			numeric.Flags.Add(new KeyValuePair<string, bool>("1024", true));
			numeric.Flags.Add(new KeyValuePair<string, bool>(new string('z', ImageLimits.MaxFlagKey), false));
			Accepted(RecordType.Thing, ImageCodec.Encode(numeric));

			// Duplicate keys
			SectorState dupflags = new SectorState();
			dupflags.Flags.Add(new KeyValuePair<string, bool>("silent", true));
			dupflags.Flags.Add(new KeyValuePair<string, bool>("silent", false));
			Assert.Contains("duplicate key", Refused(RecordType.Sector, ImageCodec.Encode(dupflags)));
			VertexState dupfields = new VertexState();
			dupfields.Fields.Add(new FieldEntry("user_a", (int)UniversalType.Integer, 1));
			dupfields.Fields.Add(new FieldEntry("user_a", (int)UniversalType.Float, 1.5));
			Assert.Contains("duplicate field key", Refused(RecordType.Vertex, ImageCodec.Encode(dupfields)));

			// Tags need at least one entry
			LinedefState notags = new LinedefState { Tags = new List<int>() };
			Assert.Contains("at least one tag", Refused(RecordType.Linedef, ImageCodec.Encode(notags)));

			// Trailing bytes
			foreach(RecordType t in types)
				Assert.Contains("1 trailing bytes", Refused(t, ImageCodec.Encode(Minimal(t)).Concat(new byte[] { 0 }).ToArray()));
		}

		// The keys UniversalStreamWriter writes itself per block, copied from its Write* methods
		private static readonly (RecordType type, string[] keys)[] writerkeys =
		{
			(RecordType.Linedef, new[] { "v1", "v2", "sidefront", "sideback", "special", "arg0", "arg1", "arg2", "arg3", "arg4", "id", "moreids" }),
			(RecordType.Sidedef, new[] { "offsetx", "offsety", "texturetop", "texturebottom", "texturemiddle", "sector" }),
			(RecordType.Sector, new[] { "heightfloor", "heightceiling", "texturefloor", "textureceiling", "lightlevel", "special", "id", "moreids",
				"floorplane_a", "floorplane_b", "floorplane_c", "floorplane_d", "ceilingplane_a", "ceilingplane_b", "ceilingplane_c", "ceilingplane_d" }),
			(RecordType.Thing, new[] { "x", "y", "height", "angle", "pitch", "roll", "scalex", "scaley", "type", "special", "arg0", "arg1", "arg2", "arg3", "arg4", "id" }),
		};

		private static ElementState WithFlag(RecordType t, string key)
		{
			ElementState s = Minimal(t);
			FlagsOf(s)!.Add(new KeyValuePair<string, bool>(key, true));
			return s;
		}

		[Fact]
		public void FlagKeysTheWriterSavesItselfAreRefused()
		{
			foreach(var (type, keys) in writerkeys)
			{
				HashSet<string> managed = ImageParser.ManagedKeys(type);
				foreach(string key in keys)
				{
					Assert.True(managed.Contains(key), type + ": the writer saves \"" + key + "\" but UDMF.cfg does not list it as managed");
					Assert.Contains("saves itself", Refused(type, ImageCodec.Encode(WithFlag(type, key))));
				}
				foreach(string key in managed) Assert.Contains("saves itself", Refused(type, ImageCodec.Encode(WithFlag(type, key))));
			}

			// A key is only refused on the element type that writes it
			Accepted(RecordType.Sidedef, ImageCodec.Encode(WithFlag(RecordType.Sidedef, "v1")));

			// A field may not repeat a flag key on the same element
			ElementState both = WithFlag(RecordType.Linedef, "user_a");
			both.Fields.Add(new FieldEntry("user_a", (int)UniversalType.Boolean, true));
			Assert.Contains("also a flag key", Refused(RecordType.Linedef, ImageCodec.Encode(both)));
		}

		[Fact]
		public void CapsRefuseOneOverAndAcceptTheCap()
		{
			ImageLimits small = ImageLimits.Default;
			small.MaxTextureName = 4; small.MaxFieldKey = 6; small.MaxFieldString = 3; small.MaxFlags = 2; small.MaxFields = 2; small.MaxTags = 2;

			Accepted(RecordType.Sidedef, ImageCodec.Encode(new SidedefState { TexMid = "ABCD" }), small);
			Assert.Contains("over the 4 cap", Refused(RecordType.Sidedef, ImageCodec.Encode(new SidedefState { TexMid = "ABCDE" }), small));
			Assert.Contains("over the 4 cap", Refused(RecordType.Sector, ImageCodec.Encode(new SectorState { CeilTex = "ABCDE" }), small));

			Accepted(RecordType.Linedef, ImageCodec.Encode(new LinedefState { Tags = new List<int> { 1, 2 } }), small);
			Assert.Contains("over the 2 cap", Refused(RecordType.Linedef, ImageCodec.Encode(new LinedefState { Tags = new List<int> { 1, 2, 3 } }), small));

			LinedefState flags = new LinedefState();
			flags.Flags.Add(new KeyValuePair<string, bool>("a", true));
			flags.Flags.Add(new KeyValuePair<string, bool>("b", true));
			Accepted(RecordType.Linedef, ImageCodec.Encode(flags), small);
			flags.Flags.Add(new KeyValuePair<string, bool>("c", true));
			Assert.Contains("over the 2 cap", Refused(RecordType.Linedef, ImageCodec.Encode(flags), small));

			VertexState fields = new VertexState();
			fields.Fields.Add(new FieldEntry("user_a", (int)UniversalType.String, "abc"));
			fields.Fields.Add(new FieldEntry("user_b", (int)UniversalType.Integer, 1));
			Accepted(RecordType.Vertex, ImageCodec.Encode(fields), small);
			fields.Fields.Add(new FieldEntry("user_c", (int)UniversalType.Integer, 1));
			Assert.Contains("over the 2 cap", Refused(RecordType.Vertex, ImageCodec.Encode(fields), small));

			VertexState longkey = new VertexState();
			longkey.Fields.Add(new FieldEntry("user_ab", (int)UniversalType.Integer, 1));
			Assert.Contains("over the 6 cap", Refused(RecordType.Vertex, ImageCodec.Encode(longkey), small));
			VertexState longvalue = new VertexState();
			longvalue.Fields.Add(new FieldEntry("user_a", (int)UniversalType.String, "abcd"));
			Assert.Contains("over the 3 cap", Refused(RecordType.Vertex, ImageCodec.Encode(longvalue), small));

			// Whole image, and the default caps at their edge
			byte[] img = ImageCodec.Encode(new VertexState());
			small.MaxImageBytes = img.Length;
			Accepted(RecordType.Vertex, img, small);
			small.MaxImageBytes = img.Length - 1;
			Assert.Contains("byte cap", Refused(RecordType.Vertex, img, small));
			ImageLimits def = ImageLimits.Default;
			Accepted(RecordType.Sidedef, ImageCodec.Encode(new SidedefState { TexMid = new string('A', def.MaxTextureName) }));
			Assert.Contains("over the 1024 cap", Refused(RecordType.Sidedef, ImageCodec.Encode(new SidedefState { TexMid = new string('A', def.MaxTextureName + 1) })));
			Accepted(RecordType.Linedef, ImageCodec.Encode(new LinedefState { Tags = Enumerable.Range(0, def.MaxTags).ToList() }));
			Assert.Contains("over the 4096 cap", Refused(RecordType.Linedef, ImageCodec.Encode(new LinedefState { Tags = Enumerable.Range(0, def.MaxTags + 1).ToList() })));
		}

		[Fact]
		public void RecordHeadersAreChecked()
		{
			MapSet set = new MapSet();
			Linedef line = (Linedef)CollabTest.Fresh(set, typeof(Linedef));
			ElementRegistry reg = ElementRegistry.FromMap(set, 2);
			byte[] good = ElementRecord.Capture(line, reg).Encode();
			ElementRecord parsed;
			string error;
			Assert.True(ElementRecord.TryParse(good, ImageLimits.Default, out parsed, out error), error);

			// type 1, ID 9, start 9, end 17, front 25, back 33, image length 41
			foreach(var (at, value, rule) in new[] {
				(1, 0L, "record ID is 0"), (1, 1L << 48, "record ID has counter 0"),
				(9, 0L, "linedef start is 0"), (17, 0L, "linedef end is 0"), (9, 5L << 48, "linedef start has counter 0"),
				(25, 7L << 48, "linedef front has counter 0"), (33, 7L << 48, "linedef back has counter 0") })
			{
				byte[] m = (byte[])good.Clone();
				Put64(m, at, value);
				Assert.True(RecordRefused(m).Contains(rule), "offset " + at + " = " + value + ": expected " + rule);
			}

			// Front and back may be 0; any well-formed ID passes, peer 0 included
			byte[] none = (byte[])good.Clone();
			Put64(none, 25, 0);
			Put64(none, 33, ElementId.Make(0, 1));
			Assert.True(ElementRecord.TryParse(none, ImageLimits.Default, out parsed, out error), error);

			foreach(byte type in new byte[] { 0, 6, 255 })
			{
				byte[] m = (byte[])good.Clone();
				m[0] = type;
				Assert.Contains("unknown record type " + type, RecordRefused(m));
			}

			byte[] sidedef = ElementRecord.Capture(set.CreateSidedef(line, true, set.CreateSector()), ElementRegistry.FromMap(set, 2)).Encode();
			Assert.True(ElementRecord.TryParse(sidedef, ImageLimits.Default, out parsed, out error), error);
			Put64(sidedef, 9, 3L << 48);
			Assert.Contains("sidedef sector has counter 0", RecordRefused(sidedef));

			// Image length disagreeing with the bytes left, either way, and a trailing byte
			byte[] longer = (byte[])good.Clone();
			Put32(longer, 41, Get32(good, 41) + 1);
			Assert.Contains("image length", RecordRefused(longer));
			byte[] shorter = (byte[])good.Clone();
			Put32(shorter, 41, Get32(good, 41) - 1);
			Assert.Contains("trailing bytes", RecordRefused(shorter));
			Assert.Contains("trailing bytes", RecordRefused(good.Concat(new byte[] { 0 }).ToArray()));
		}

		#endregion

		#region ================== Format tier

		private static ImageLimits LimitsOf(Type io) { return ImageLimits.ForFormat((MapSetIO)CollabImageTests.RuntimeHelpersNew(io)); }

		private sealed class RangedSlot
		{
			public string Name = null!;
			public RecordType Type;
			public Action<ElementState, int> Set = null!;
			public Func<ImageLimits, int> Min = null!, Max = null!;
		}

		private static readonly RangedSlot[] rangedslots =
		{
			new RangedSlot { Name = "linedef action", Type = RecordType.Linedef, Set = (s, v) => ((LinedefState)s).Action = v, Min = l => l.MinAction, Max = l => l.MaxAction },
			new RangedSlot { Name = "linedef tags", Type = RecordType.Linedef, Set = (s, v) => ((LinedefState)s).Tags = new List<int> { 0, v }, Min = l => l.MinTag, Max = l => l.MaxTag },
			new RangedSlot { Name = "linedef args", Type = RecordType.Linedef, Set = (s, v) => ((LinedefState)s).Args[4] = v, Min = l => l.MinArgument, Max = l => l.MaxArgument },
			new RangedSlot { Name = "sidedef offsetx", Type = RecordType.Sidedef, Set = (s, v) => ((SidedefState)s).OffsetX = v, Min = l => l.MinTextureOffset, Max = l => l.MaxTextureOffset },
			new RangedSlot { Name = "sidedef offsety", Type = RecordType.Sidedef, Set = (s, v) => ((SidedefState)s).OffsetY = v, Min = l => l.MinTextureOffset, Max = l => l.MaxTextureOffset },
			new RangedSlot { Name = "sector effect", Type = RecordType.Sector, Set = (s, v) => ((SectorState)s).Effect = v, Min = l => l.MinEffect, Max = l => l.MaxEffect },
			new RangedSlot { Name = "sector brightness", Type = RecordType.Sector, Set = (s, v) => ((SectorState)s).Brightness = v, Min = l => l.MinBrightness, Max = l => l.MaxBrightness },
			new RangedSlot { Name = "sector tags", Type = RecordType.Sector, Set = (s, v) => ((SectorState)s).Tags = new List<int> { v }, Min = l => l.MinTag, Max = l => l.MaxTag },
			new RangedSlot { Name = "thing type", Type = RecordType.Thing, Set = (s, v) => ((ThingState)s).ThingType = v, Min = l => l.MinThingType, Max = l => l.MaxThingType },
			new RangedSlot { Name = "thing angle", Type = RecordType.Thing, Set = (s, v) => ((ThingState)s).AngleDoom = v, Min = l => l.MinThingAngle, Max = l => l.MaxThingAngle },
			new RangedSlot { Name = "thing tag", Type = RecordType.Thing, Set = (s, v) => ((ThingState)s).Tag = v, Min = l => l.MinTag, Max = l => l.MaxTag },
			new RangedSlot { Name = "thing action", Type = RecordType.Thing, Set = (s, v) => ((ThingState)s).Action = v, Min = l => l.MinAction, Max = l => l.MaxAction },
			new RangedSlot { Name = "thing args", Type = RecordType.Thing, Set = (s, v) => ((ThingState)s).Args[0] = v, Min = l => l.MinArgument, Max = l => l.MaxArgument },
		};

		[Fact]
		public void FormatTierChecksEachFormatsRanges()
		{
			foreach(Type io in new[] { typeof(DoomMapSetIO), typeof(HexenMapSetIO), typeof(UniversalMapSetIO) })
			{
				ImageLimits limits = LimitsOf(io);
				Assert.True(limits.CheckFormat);
				foreach(RecordType t in types) Accepted(t, ImageCodec.Encode(Minimal(t)), limits);
				foreach(RangedSlot slot in rangedslots)
				{
					int min = slot.Min(limits), max = slot.Max(limits);
					foreach(int ok in new[] { min, max })
					{
						ElementState s = Minimal(slot.Type);
						slot.Set(s, ok);
						Accepted(slot.Type, ImageCodec.Encode(s), limits);
					}
					foreach(long bad in new[] { (long)min - 1, (long)max + 1 })
					{
						if(bad < int.MinValue || bad > int.MaxValue) continue;
						ElementState s = Minimal(slot.Type);
						slot.Set(s, (int)bad);
						byte[] b = ImageCodec.Encode(s);
						string error = Refused(slot.Type, b, limits);
						Assert.True(error.Contains(slot.Name + " " + bad + " is outside the format's"), io.Name + " " + slot.Name + " " + bad + ": " + error);
						Accepted(slot.Type, b);
					}
				}

				// Coordinates are doubles, bounded by the format's float limits
				foreach(RecordType t in new[] { RecordType.Vertex, RecordType.Thing })
				{
					foreach(bool isx in new[] { true, false })
					{
						foreach(var (value, ok) in new[] { (limits.MaxCoordinate, true), (limits.MinCoordinate, true), (limits.MaxCoordinate + 0.5, false), (limits.MinCoordinate - 0.5, false) })
						{
							ElementState s = Minimal(t);
							if(s is VertexState v) { if(isx) v.X = value; else v.Y = value; }
							else { ThingState th = (ThingState)s; if(isx) th.X = value; else th.Y = value; }
							byte[] b = ImageCodec.Encode(s);
							if(ok) Accepted(t, b, limits);
							else
							{
								Assert.Contains("is outside the format's", Refused(t, b, limits));
								Accepted(t, b);
							}
						}
					}
				}
			}

			// Doom format takes no args at all
			LinedefState args = new LinedefState();
			args.Args[0] = 1;
			Assert.Contains("linedef args 1 is outside the format's 0 to 0", Refused(RecordType.Linedef, ImageCodec.Encode(args), LimitsOf(typeof(DoomMapSetIO))));
			Assert.False(ImageLimits.Default.CheckFormat);
		}

		#endregion
	}
}
