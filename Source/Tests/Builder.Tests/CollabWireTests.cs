using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;

namespace Builder.Tests
{
	// The wire codec, the chunker and the editor-free copies the standalone server compiles
	public class CollabWireTests
	{
		private static byte[] Nonce(byte b) { byte[] n = new byte[WireCodec.NonceBytes]; for(int i = 0; i < n.Length; i++) n[i] = (byte)(b + i); return n; }

		private static Delta SampleDelta(bool ownonly)
		{
			ImageTable t = TableKit.Table();
			Delta d = TableKit.Delta(3, 17,
				TableKit.Create(TableKit.Vertex(TableKit.Id(3, 1), 8, 8)),
				TableKit.Modify(t, TableKit.Vertex(TableKit.V1, 4, 4)),
				TableKit.Remove(t, RecordType.Thing, TableKit.T1));
			d.Reads.Add(new ReadEntry(RecordType.Sector, TableKit.S1, TableKit.HashOf(t, RecordType.Sector, TableKit.S1)));
			d.OwnOnly = ownonly;
			return d;
		}

		private static List<WireEntry> SampleEntries(bool snapshot)
		{
			List<WireEntry> list = new List<WireEntry>();
			int i = 0;
			foreach(TableEntry e in TableKit.Start())
				list.Add(new WireEntry { Record = e.Record, Key = e.Key, WriterPeer = snapshot ? i % 3 : 0, WriterSeq = snapshot ? i++ * 2 : 0 });
			return list;
		}

		// One of every message kind
		internal static List<NetMessage> Samples()
		{
			List<NetMessage> all = new List<NetMessage>();
			all.Add(new ClientHelloMessage { Version = WireCodec.Version, Nonce = Nonce(1) });
			all.Add(new ServerHelloMessage { Version = WireCodec.Version, Nonce = Nonce(2), Result = HelloResult.Full });
			all.Add(new RefusedMessage { Reason = RefuseReason.Busy });
			all.Add(new JoinMessage { Proof = Nonce(3), Name = "mapper one" });
			all.Add(new WelcomeMessage { Proof = Nonce(4), Peer = 5, State = RoomState.Ready });
			all.Add(new MapMessage { IsSnapshot = false, Limits = ImageLimits.Default, Description = new byte[] { 1, 2, 3 }, Entries = SampleEntries(false) });
			all.Add(new MapMessage { IsSnapshot = true, Limits = ImageLimits.Default, Description = new byte[0], LastSeq = 42, Entries = SampleEntries(true) });
			all.Add(new UploadResultMessage { Outcome = UploadOutcome.Invalid, Reason = "dangling reference" });
			all.Add(new DeltaMessage(SampleDelta(true)));
			all.Add(new AnswerMessage(new Ack(17, 9)));
			all.Add(new AnswerMessage(new Reject(17, new[] { new Clash(ClashRule.PreviousHash, RecordType.Vertex, TableKit.V1, 2, 8, null), new Clash(ClashRule.Record, RecordType.Linedef, TableKit.L1, -1, 0, "bad record") })));
			all.Add(new AnswerMessage(new Broadcast(9, SampleDelta(false))));
			all.Add(new SimpleMessage(MessageType.Ping) { Counter = 7 });
			all.Add(new SimpleMessage(MessageType.Pong) { Counter = 7 });
			all.Add(new SimpleMessage(MessageType.Leave));
			all.Add(new SimpleMessage(MessageType.SessionEnd) { Text = "host stopped" });
			all.Add(new SimpleMessage(MessageType.ProtocolError) { Text = "unknown message type 99" });
			return all;
		}

		private static NetMessage Decode(MessageType type, byte[] payload)
		{
			NetMessage m;
			string error;
			Assert.True(WireCodec.TryDecode(type, payload, 0, payload.Length, out m, out error), type + " refused: " + error);
			return m;
		}

		[Fact]
		public void EveryMessageRoundTripsCanonically()
		{
			foreach(NetMessage m in Samples())
			{
				byte[] payload = WireCodec.Encode(m);
				NetMessage back = Decode(m.Type, payload);
				Assert.Equal(m.Type, back.Type);
				Assert.Equal(CollabTest.Hex(payload), CollabTest.Hex(WireCodec.Encode(back)));
			}
		}

		[Fact]
		public void DeltaFieldsSurvive()
		{
			Delta d = SampleDelta(true);
			Delta back = ((DeltaMessage)Decode(MessageType.Delta, WireCodec.Encode(new DeltaMessage(d)))).Delta;
			Assert.Equal(d.Peer, back.Peer);
			Assert.Equal(d.Number, back.Number);
			Assert.True(back.OwnOnly);
			Assert.Equal(d.Changes.Count, back.Changes.Count);
			for(int i = 0; i < d.Changes.Count; i++)
			{
				Assert.Equal(d.Changes[i].Kind, back.Changes[i].Kind);
				Assert.Equal(d.Changes[i].Key, back.Changes[i].Key);
				Assert.Equal(d.Changes[i].Previous, back.Changes[i].Previous);
				Assert.Equal(d.Changes[i].Record == null ? "" : CollabTest.Hex(d.Changes[i].Record), back.Changes[i].Record == null ? "" : CollabTest.Hex(back.Changes[i].Record));
			}
			Assert.Equal(d.Reads[0].Hash, back.Reads[0].Hash);

			Reject r = (Reject)((AnswerMessage)Decode(MessageType.Reject, WireCodec.Encode(Samples().OfType<AnswerMessage>().First(a => a.Answer is Reject)))).Answer;
			Assert.Equal(-1, r.Clashes[1].WriterPeer);
			Assert.Null(r.Clashes[0].Detail);
			Assert.Equal("bad record", r.Clashes[1].Detail);
		}

		[Fact]
		public void MutatedMessagesNeverEscapeTheReader()
		{
			Random rng = new Random(440);
			TransportLimits tl = TransportLimits.Default;
			foreach(NetMessage m in Samples())
			{
				byte[] payload = WireCodec.Encode(m);
				for(int i = 0; i < 10000; i++)
				{
					byte[] bad = Mutate(payload, rng);
					byte[] frame = new byte[bad.Length + 1];
					frame[0] = (byte)m.Type;
					Buffer.BlockCopy(bad, 0, frame, 1, bad.Length);
					FrameBuffers fb = new FrameBuffers();
					NetMessage got;
					try
					{
						if(new MessageReader(tl, fb).Read(frame, 0, frame.Length, out got) == ReceiveStatus.Message)
							Assert.Equal(CollabTest.Hex(bad), CollabTest.Hex(WireCodec.Encode(got)));
					}
					catch(ProtocolViolation e)
					{
						Assert.DoesNotContain("internal reader error", e.Message);
					}
					Assert.Equal(0L, fb.Largest);
				}
			}
		}

		private static byte[] Mutate(byte[] payload, Random rng)
		{
			List<byte> b = new List<byte>(payload);
			switch(rng.Next(4))
			{
				case 0:
					if(b.Count > 0) { int at = rng.Next(b.Count); b[at] ^= (byte)(1 << rng.Next(8)); }
					break;
				case 1:
				{
					int keep = rng.Next(b.Count);
					b.RemoveRange(keep, b.Count - keep);
					break;
				}
				case 2:
					b.Insert(rng.Next(b.Count + 1), (byte)rng.Next(256));
					break;
				default:
					if(b.Count >= 4) { int at = rng.Next(b.Count - 3); for(int k = 0; k < 4; k++) b[at + k] = 0xFF; }
					break;
			}
			return b.ToArray();
		}

		[Fact]
		public void UnknownReservedAndTrailingAreRefused()
		{
			TransportLimits tl = TransportLimits.Default;
			NetMessage got;
			Assert.Throws<ProtocolViolation>(() => new MessageReader(tl, new FrameBuffers()).Read(new byte[] { 99 }, 0, 1, out got));
			Assert.Throws<ProtocolViolation>(() => new MessageReader(tl, new FrameBuffers()).Read(new byte[] { 64 }, 0, 1, out got));
			Assert.Throws<ProtocolViolation>(() => new MessageReader(tl, new FrameBuffers()).Read(new byte[] { 79, 0 }, 0, 2, out got));
			Assert.Throws<ProtocolViolation>(() => new MessageReader(tl, new FrameBuffers()).Read(new byte[] { 0 }, 0, 1, out got));
			Assert.Throws<ProtocolViolation>(() => new MessageReader(tl, new FrameBuffers()).Read(new byte[] { (byte)MessageType.Refused, 9 }, 0, 2, out got));
			Assert.Throws<ProtocolViolation>(() => new MessageReader(tl, new FrameBuffers()).Read(new byte[] { (byte)MessageType.Leave, 0 }, 0, 2, out got));
			Assert.Throws<ProtocolViolation>(() => new MessageReader(tl, new FrameBuffers()).Read(new byte[] { (byte)MessageType.Ping, 1, 2 }, 0, 3, out got));
		}

		#region ================== Chunks

		private static TransportLimits Small()
		{
			TransportLimits tl = TransportLimits.Default;
			tl.ChunkBytes = 256;
			tl.DeflateOver = 64;
			return tl;
		}

		// A delta of many vertex changes, big enough to need chunks
		private static DeltaMessage Big(int changes, bool random)
		{
			Random r = new Random(changes);
			Delta d = new Delta(2, 1);
			for(int i = 1; i <= changes; i++)
				d.Changes.Add(Change.Create(RecordType.Vertex, ElementId.Make(2, i), TableKit.Vertex(ElementId.Make(2, i), random ? r.NextDouble() * 1e6 : i, 0)));
			return new DeltaMessage(d);
		}

		private static List<byte[]> FramesOf(NetMessage m, TransportLimits tl, uint id = 7)
		{
			return MessageChunker.Frames(WireCodec.Source(m), tl, id, new FrameBuffers()).ToList();
		}

		[Fact]
		public void ChunkedMessagesArriveWholeDeflatedOrNot()
		{
			TransportLimits tl = Small();
			foreach(bool random in new[] { false, true })
			{
				DeltaMessage m = Big(200, random);
				List<byte[]> frames = FramesOf(m, tl);
				Assert.True(frames.Count > 10);
				Assert.True(frames.All(f => f.Length <= tl.ChunkBytes + MessageChunker.ChunkHeader));
				Assert.True(frames.Any(f => (f[MessageChunker.ChunkHeader - 1] & MessageChunker.FlagDeflated) != 0), "some chunk deflated");
				Assert.Equal(CollabTest.Hex(WireCodec.Encode(m)), CollabTest.Hex(WireCodec.Encode(WireKit.RoundTrip(m, tl))));
			}
		}

		private static void Refused(TransportLimits tl, IEnumerable<byte[]> frames, string expect)
		{
			MessageReader reader = new MessageReader(tl, new FrameBuffers());
			NetMessage got;
			try
			{
				foreach(byte[] f in frames) reader.Read(f, 0, f.Length, out got);
			}
			catch(ProtocolViolation e)
			{
				Assert.Contains(expect, e.Message);
				return;
			}
			Assert.Fail("no refusal, expected " + expect);
		}

		private static byte[] Patch(byte[] frame, int at, params byte[] bytes)
		{
			byte[] copy = (byte[])frame.Clone();
			Buffer.BlockCopy(bytes, 0, copy, at, bytes.Length);
			return copy;
		}

		[Fact]
		public void BrokenChunkSequencesAreRefused()
		{
			TransportLimits tl = Small();
			List<byte[]> a = FramesOf(Big(60, false), tl, 1);
			List<byte[]> b = FramesOf(Big(60, false), tl, 2);

			Refused(tl, new[] { a[0], b[0] }, "arrived before message");
			Refused(tl, new[] { a[0], a[2] }, "arrived where 1 was due");
			Refused(tl, new[] { a[1] }, "first chunk has index");
			Refused(tl, new[] { a[0], Patch(a[1], 5, (byte)MessageType.Reject) }, "header changed");
			Refused(tl, new[] { a[0], Patch(a[1], 6, 0xFF) }, "header changed");
			Refused(tl, new[] { a[0], Patch(a[1], 14, 0xFF) }, "header changed");
			Refused(tl, new[] { a[0], new byte[] { (byte)MessageType.Leave } }, "inside a chunked");
			Refused(tl, new[] { Patch(a[0], 5, (byte)MessageType.Chunk) }, "chunk inside a chunk");
			Refused(tl, new[] { Patch(a[0], 5, 70) }, "reserved");
			Refused(tl, new[] { Patch(a[0], 22, 2) }, "flags");
			Refused(tl, new[] { Patch(a[0], 14, 1, 0, 0, 0) }, "does not match");
		}

		[Fact]
		public void ChunkTotalOverTheCapIsRefusedAtTheFirstChunk()
		{
			TransportLimits tl = Small();
			List<byte[]> a = FramesOf(Big(60, false), tl, 1);
			long over = tl.MaxDelta + 1;
			byte[] first = (byte[])a[0].Clone();
			for(int i = 0; i < 8; i++) first[6 + i] = (byte)(over >> (8 * i));
			FrameBuffers fb = new FrameBuffers();
			NetMessage got;
			ProtocolViolation e = Assert.Throws<ProtocolViolation>(() => new MessageReader(tl, fb).Read(first, 0, first.Length, out got));
			Assert.Contains("over its cap", e.Message);
			Assert.Equal(0L, fb.Largest);

			// A small message type may not claim more than its own cap either
			byte[] small = Patch(a[0], 5, (byte)MessageType.SessionEnd);
			long total = tl.MaxSmallMessage + 1;
			for(int i = 0; i < 8; i++) small[6 + i] = (byte)(total >> (8 * i));
			Refused(tl, new[] { small }, "over its cap");
		}

		[Fact]
		public void DeflatedChunkStopsAtItsShare()
		{
			TransportLimits tl = Small();
			List<byte[]> frames = FramesOf(Big(60, false), tl, 1);
			byte[] first = frames[0];
			Assert.True((first[MessageChunker.ChunkHeader - 1] & MessageChunker.FlagDeflated) != 0);

			// Deflate twice the share's worth of zeros into chunk 0
			byte[] zeros = new byte[tl.ChunkBytes * 2];
			byte[] packed;
			using(MemoryStream ms = new MemoryStream())
			{
				using(System.IO.Compression.DeflateStream z = new System.IO.Compression.DeflateStream(ms, System.IO.Compression.CompressionMode.Compress, true)) z.Write(zeros, 0, zeros.Length);
				packed = ms.ToArray();
			}
			byte[] bomb = new byte[MessageChunker.ChunkHeader + packed.Length];
			Buffer.BlockCopy(first, 0, bomb, 0, MessageChunker.ChunkHeader);
			Buffer.BlockCopy(packed, 0, bomb, MessageChunker.ChunkHeader, packed.Length);
			Refused(tl, new[] { bomb }, "inflates past its share");

			byte[] shortz;
			using(MemoryStream ms = new MemoryStream())
			{
				using(System.IO.Compression.DeflateStream z = new System.IO.Compression.DeflateStream(ms, System.IO.Compression.CompressionMode.Compress, true)) z.Write(zeros, 0, 10);
				shortz = ms.ToArray();
			}
			byte[] stub = new byte[MessageChunker.ChunkHeader + shortz.Length];
			Buffer.BlockCopy(first, 0, stub, 0, MessageChunker.ChunkHeader);
			Buffer.BlockCopy(shortz, 0, stub, MessageChunker.ChunkHeader, shortz.Length);
			Refused(tl, new[] { stub }, "under its share");
		}

		[Fact]
		public void DiscardedMessageIsNeverBuffered()
		{
			TransportLimits tl = Small();
			List<byte[]> frames = FramesOf(Big(60, false), tl, 1);
			FrameBuffers fb = new FrameBuffers();
			MessageReader reader = new MessageReader(tl, fb);
			reader.AdmitFirst = (type, total) => false;
			NetMessage got;
			ReceiveStatus last = ReceiveStatus.Pending;
			foreach(byte[] f in frames) last = reader.Read(f, 0, f.Length, out got);
			Assert.Equal(ReceiveStatus.Discarded, last);
			Assert.Equal(0L, fb.Largest);
		}

		[Fact]
		public void SnapshotStreamedMatchesSnapshotEncodedWhole()
		{
			TransportLimits tl = Small();
			MapMessage m = new MapMessage { IsSnapshot = true, Limits = ImageLimits.Default, Description = new byte[300], LastSeq = 5, Entries = SampleEntries(true) };
			for(int i = 0; i < 40; i++) m.Entries.Add(new WireEntry { Record = TableKit.Vertex(ElementId.Make(1, i + 1), i, i), Key = new OrderKey(3, i), WriterPeer = 1, WriterSeq = 3 });
			List<byte[]> streamed = MessageChunker.Frames(WireCodec.Source(m), tl, 3, new FrameBuffers()).ToList();
			List<byte[]> whole = MessageChunker.Frames(new EncodedPayload(MessageType.Snapshot, WireCodec.Encode(m)), tl, 3, new FrameBuffers()).ToList();
			Assert.True(streamed.Count > 3);
			Assert.Equal(string.Join(",", whole.Select(CollabTest.Hex)), string.Join(",", streamed.Select(CollabTest.Hex)));
			MapMessage back = (MapMessage)WireKit.RoundTrip(m, tl);
			Assert.Equal(m.Entries.Count, back.Entries.Count);
			Assert.Equal(5L, back.LastSeq);
		}

		#endregion

		#region ================== Limits and the editor-free copies

		private static byte[] LimitsBytes(ImageLimits l)
		{
			ImageWriter w = new ImageWriter();
			l.Write(w);
			return w.ToArray();
		}

		private static void LimitsRefused(ImageLimits l, string expect)
		{
			ImageLimits back;
			string error;
			Assert.False(ImageLimits.TryRead(LimitsBytes(l), out back, out error), "accepted, expected " + expect);
			Assert.Contains(expect, error);
		}

		[Fact]
		public void LimitsRoundTripEveryFormat()
		{
			foreach(Type io in new[] { typeof(DoomMapSetIO), typeof(HexenMapSetIO), typeof(UniversalMapSetIO) })
			{
				ImageLimits l = ImageLimits.ForFormat((MapSetIO)CollabImageTests.RuntimeHelpersNew(io));
				byte[] bytes = LimitsBytes(l);
				ImageLimits back;
				string error;
				Assert.True(ImageLimits.TryRead(bytes, out back, out error), io.Name + ": " + error);
				Assert.Equal(CollabTest.Hex(bytes), CollabTest.Hex(LimitsBytes(back)));
			}
			ImageLimits d;
			string e2;
			Assert.True(ImageLimits.TryRead(LimitsBytes(ImageLimits.Default), out d, out e2), e2);
		}

		[Fact]
		public void BadLimitsAreRefused()
		{
			ImageLimits f = ImageLimits.ForFormat((MapSetIO)CollabImageTests.RuntimeHelpersNew(typeof(DoomMapSetIO)));
			ImageLimits l = ImageLimits.Default; l.MaxImageBytes++; LimitsRefused(l, "limits cap");
			l = ImageLimits.Default; l.MaxFieldString = 0; LimitsRefused(l, "limits cap");
			l = ImageLimits.Default; l.MaxTag = 5; LimitsRefused(l, "without the format check");
			l = f.Clamp(); l.MinAction = l.MaxAction + 1; LimitsRefused(l, "upside down");
			l = f.Clamp(); l.MinCoordinate = double.NegativeInfinity; LimitsRefused(l, "not finite");
			l = f.Clamp(); l.MaxCoordinate = double.NaN; LimitsRefused(l, "not finite");
			l = f.Clamp(); l.MaxSectors = 0; LimitsRefused(l, "under 1");

			ImageLimits wide = ImageLimits.Default;
			wide.MaxImageBytes = int.MaxValue;
			wide.MaxTags = int.MaxValue;
			ImageLimits c = wide.Clamp();
			Assert.Equal(ImageLimits.Default.MaxImageBytes, c.MaxImageBytes);
			Assert.Equal(ImageLimits.Default.MaxTags, c.MaxTags);
		}

		[Fact]
		public void ArgCountMatchesBothElements()
		{
			Assert.Equal(Linedef.NUM_ARGS, ElementState.ArgCount);
			Assert.Equal(Thing.NUM_ARGS, ElementState.ArgCount);
		}

		[Fact]
		public void UdmfNameMatchesUniValue()
		{
			for(int c = 0; c <= char.MaxValue; c++)
			{
				string alone = ((char)c).ToString();
				string after = "a" + (char)c;
				Assert.Equal(UniValue.ValidateName(alone), UdmfName.Validate(alone));
				Assert.Equal(UniValue.ValidateName(after), UdmfName.Validate(after));
			}

			Random rng = new Random(4404);
			string pool = "abcXYZ_09 -.\tİıßéİK";
			for(int i = 0; i < 10000; i++)
			{
				char[] chars = new char[rng.Next(0, 12)];
				for(int k = 0; k < chars.Length; k++) chars[k] = rng.Next(4) == 0 ? (char)rng.Next(0, 0x3000) : pool[rng.Next(pool.Length)];
				string s = new string(chars);
				Assert.Equal(UniValue.ValidateName(s), UdmfName.Validate(s));
			}
		}

		#endregion
	}
}
