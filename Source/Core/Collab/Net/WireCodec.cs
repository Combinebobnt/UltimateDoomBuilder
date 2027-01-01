using System;
using System.Collections.Generic;

namespace CodeImp.DoomBuilder.Collab
{
	// Type byte of every message; the two sides' versions match exactly, so anything else is a violation
	internal enum MessageType : byte
	{
		ClientHello = 1,
		ServerHello = 2,
		Refused = 3,
		Join = 4,
		Welcome = 5,
		Upload = 6,
		UploadResult = 7,
		Snapshot = 8,
		Delta = 9,
		Ack = 10,
		Reject = 11,
		Broadcast = 12,
		Ping = 13,
		Pong = 14,
		Leave = 15,
		SessionEnd = 16,
		ProtocolError = 17,
		Chunk = 18
	}

	internal enum HelloResult : byte { Ok = 0, VersionMismatch = 1, Full = 2 }
	internal enum RefuseReason : byte { WrongCode = 1, VersionMismatch = 2, Full = 3, Busy = 4 }
	internal enum RoomState : byte { Empty = 0, Ready = 1 }
	internal enum UploadOutcome : byte { Accepted = 0, AlreadyUploaded = 1, UploadInProgress = 2, Invalid = 3 }

	internal abstract class NetMessage
	{
		public abstract MessageType Type { get; }
	}

	internal sealed class ClientHelloMessage : NetMessage
	{
		public ushort Version;
		public byte[] Nonce;
		public override MessageType Type { get { return MessageType.ClientHello; } }
	}

	internal sealed class ServerHelloMessage : NetMessage
	{
		public ushort Version;
		public byte[] Nonce;
		public HelloResult Result;
		public override MessageType Type { get { return MessageType.ServerHello; } }
	}

	internal sealed class RefusedMessage : NetMessage
	{
		public RefuseReason Reason;
		public override MessageType Type { get { return MessageType.Refused; } }
	}

	internal sealed class JoinMessage : NetMessage
	{
		public byte[] Proof;
		public string Name;
		public override MessageType Type { get { return MessageType.Join; } }
	}

	internal sealed class WelcomeMessage : NetMessage
	{
		public byte[] Proof;
		public int Peer;
		public RoomState State;
		public override MessageType Type { get { return MessageType.Welcome; } }
	}

	// One element of a session's start: a record and its order key, and in a snapshot who last wrote it
	internal sealed class WireEntry
	{
		public byte[] Record;
		public OrderKey Key;
		public int WriterPeer;
		public long WriterSeq;
	}

	// Upload (no sequence, writers all 0) or Snapshot
	internal sealed class MapMessage : NetMessage
	{
		public bool IsSnapshot;
		public ImageLimits Limits;
		public byte[] Description;
		public long LastSeq;
		public List<WireEntry> Entries = new List<WireEntry>();
		public override MessageType Type { get { return IsSnapshot ? MessageType.Snapshot : MessageType.Upload; } }
	}

	internal sealed class UploadResultMessage : NetMessage
	{
		public UploadOutcome Outcome;
		public string Reason;
		public override MessageType Type { get { return MessageType.UploadResult; } }
	}

	internal sealed class DeltaMessage : NetMessage
	{
		public Delta Delta;
		public DeltaMessage(Delta d) { Delta = d; }
		public override MessageType Type { get { return MessageType.Delta; } }
	}

	internal sealed class AnswerMessage : NetMessage
	{
		public Answer Answer;
		public AnswerMessage(Answer a) { Answer = a; }

		public override MessageType Type
		{
			get
			{
				if(Answer is Ack) return MessageType.Ack;
				if(Answer is Reject) return MessageType.Reject;
				return MessageType.Broadcast;
			}
		}
	}

	// Ping, Pong, Leave, SessionEnd and ProtocolError
	internal sealed class SimpleMessage : NetMessage
	{
		private readonly MessageType type;
		public uint Counter;
		public string Text;

		public SimpleMessage(MessageType type) { this.type = type; }
		public override MessageType Type { get { return type; } }
	}

	// What one message's payload (the bytes after its type byte) is made of, produced lazily
	internal interface IPayloadSource
	{
		MessageType Type { get; }
		long Length { get; }
		IEnumerable<ArraySegment<byte>> Pieces();
	}

	internal sealed class EncodedPayload : IPayloadSource
	{
		private readonly MessageType type;
		private readonly byte[] payload;

		public EncodedPayload(MessageType type, byte[] payload)
		{
			this.type = type;
			this.payload = payload;
		}

		public MessageType Type { get { return type; } }
		public long Length { get { return payload.Length; } }
		public byte[] Payload { get { return payload; } }
		public IEnumerable<ArraySegment<byte>> Pieces() { yield return new ArraySegment<byte>(payload); }
	}

	// A start message written from shared, immutable records as it is sent, never encoded whole
	internal sealed class MapPayload : IPayloadSource
	{
		private readonly bool snapshot;
		private readonly byte[] head;
		private readonly IList<WireEntry> entries;
		private readonly long length;

		public MapPayload(bool snapshot, ImageLimits limits, byte[] description, long lastseq, IList<WireEntry> entries)
		{
			this.snapshot = snapshot;
			this.entries = entries;
			ImageWriter w = new ImageWriter(256 + description.Length);
			limits.Write(w);
			w.U32((uint)description.Length);
			w.Bytes(description, 0, description.Length);
			if(snapshot) w.I64(lastseq);
			w.U32((uint)entries.Count);
			head = w.ToArray();
			long n = head.Length;
			foreach(WireEntry e in entries) n += 4 + e.Record.Length + EntryTail;
			length = n;
		}

		private int EntryTail { get { return snapshot ? 8 + 4 + 2 + 8 : 8 + 4; } }

		public MessageType Type { get { return snapshot ? MessageType.Snapshot : MessageType.Upload; } }
		public long Length { get { return length; } }

		public IEnumerable<ArraySegment<byte>> Pieces()
		{
			yield return new ArraySegment<byte>(head);
			ImageWriter w = new ImageWriter(32);
			foreach(WireEntry e in entries)
			{
				w.Reset();
				w.U32((uint)e.Record.Length);
				yield return new ArraySegment<byte>(w.ToArray());
				yield return new ArraySegment<byte>(e.Record);
				w.Reset();
				w.I64(e.Key.Seq);
				w.I32(e.Key.Place);
				if(snapshot)
				{
					w.U16((ushort)e.WriterPeer);
					w.I64(e.WriterSeq);
				}
				yield return new ArraySegment<byte>(w.ToArray());
			}
		}

		public static List<WireEntry> FromTable(IEnumerable<TableEntry> table)
		{
			List<WireEntry> list = new List<WireEntry>();
			foreach(TableEntry t in table) list.Add(new WireEntry { Record = t.Record, Key = t.Key, WriterPeer = t.WriterPeer, WriterSeq = t.WriterSeq });
			return list;
		}
	}

	// Encoder and validating reader of every message payload: shape only, little-endian, canonical
	internal static class WireCodec
	{
		public const ushort Version = 1;
		public const int NonceBytes = 32;
		public const int ProofBytes = 32;
		public const int MaxName = 64;
		public const int MaxText = 1024;
		public const int MaxDescription = 64 * 1024;
		public static readonly byte[] Magic = { (byte)'U', (byte)'D', (byte)'B', (byte)'C' };

		// Type numbers kept for later message kinds; refused until then
		public const byte ReservedFirst = 64, ReservedLast = 79;

		public static bool IsKnown(byte type) { return type >= (byte)MessageType.ClientHello && type <= (byte)MessageType.Chunk; }

		public static long MaxRecord { get { return (long)ImageLimits.Default.MaxImageBytes + ElementRecord.MaxHeaderBytes; } }

		#region ================== Encode

		// The payload of any message but a chunk
		public static byte[] Encode(NetMessage m)
		{
			MapMessage map = m as MapMessage;
			if(map != null)
			{
				MapPayload p = new MapPayload(map.IsSnapshot, map.Limits, map.Description, map.LastSeq, map.Entries);
				ImageWriter all = new ImageWriter((int)Math.Min(p.Length, int.MaxValue));
				foreach(ArraySegment<byte> s in p.Pieces()) all.Bytes(s.Array, s.Offset, s.Count);
				return all.ToArray();
			}

			ImageWriter w = new ImageWriter(64);
			switch(m.Type)
			{
				case MessageType.ClientHello:
				{
					ClientHelloMessage h = (ClientHelloMessage)m;
					w.Bytes(Magic, 0, Magic.Length);
					w.U16(h.Version);
					Fixed(w, h.Nonce, NonceBytes);
					break;
				}
				case MessageType.ServerHello:
				{
					ServerHelloMessage h = (ServerHelloMessage)m;
					w.Bytes(Magic, 0, Magic.Length);
					w.U16(h.Version);
					Fixed(w, h.Nonce, NonceBytes);
					w.U8((byte)h.Result);
					break;
				}
				case MessageType.Refused:
					w.U8((byte)((RefusedMessage)m).Reason);
					break;
				case MessageType.Join:
				{
					JoinMessage j = (JoinMessage)m;
					Fixed(w, j.Proof, ProofBytes);
					Text(w, j.Name ?? "", MaxName);
					break;
				}
				case MessageType.Welcome:
				{
					WelcomeMessage wm = (WelcomeMessage)m;
					Fixed(w, wm.Proof, ProofBytes);
					w.U16((ushort)wm.Peer);
					w.U8((byte)wm.State);
					break;
				}
				case MessageType.UploadResult:
				{
					UploadResultMessage r = (UploadResultMessage)m;
					w.U8((byte)r.Outcome);
					Text(w, r.Reason ?? "", MaxText);
					break;
				}
				case MessageType.Delta:
					WriteDelta(w, ((DeltaMessage)m).Delta);
					break;
				case MessageType.Ack:
				{
					Ack a = (Ack)((AnswerMessage)m).Answer;
					w.I64(a.Number);
					w.I64(a.Seq);
					break;
				}
				case MessageType.Reject:
				{
					Reject r = (Reject)((AnswerMessage)m).Answer;
					w.I64(r.Number);
					w.U32((uint)r.Clashes.Length);
					foreach(Clash c in r.Clashes)
					{
						w.U8((byte)c.Rule);
						w.U8((byte)c.Type);
						w.I64(c.Id);
						w.I32(c.WriterPeer);
						w.I64(c.WriterSeq);
						w.Bool(c.Detail != null);
						if(c.Detail != null) Text(w, c.Detail, MaxText);
					}
					break;
				}
				case MessageType.Broadcast:
				{
					Broadcast b = (Broadcast)((AnswerMessage)m).Answer;
					w.I64(b.Seq);
					WriteDelta(w, b.Delta);
					break;
				}
				case MessageType.Ping:
				case MessageType.Pong:
					w.U32(((SimpleMessage)m).Counter);
					break;
				case MessageType.Leave:
					break;
				case MessageType.SessionEnd:
				case MessageType.ProtocolError:
					Text(w, ((SimpleMessage)m).Text ?? "", MaxText);
					break;
				default:
					throw new ArgumentException("Not an encodable message: " + m.Type);
			}
			return w.ToArray();
		}

		public static IPayloadSource Source(NetMessage m)
		{
			MapMessage map = m as MapMessage;
			if(map != null) return new MapPayload(map.IsSnapshot, map.Limits, map.Description, map.LastSeq, map.Entries);
			return new EncodedPayload(m.Type, Encode(m));
		}

		private static void Fixed(ImageWriter w, byte[] b, int length)
		{
			if(b == null || b.Length != length) throw new ArgumentException("Expected " + length + " bytes");
			w.Bytes(b, 0, length);
		}

		// An over-long text is cut to its cap, so an honest sender never writes a message the reader refuses
		private static void Text(ImageWriter w, string s, int cap)
		{
			w.Str(s.Length > cap ? s.Substring(0, cap) : s);
		}

		private static void WriteDelta(ImageWriter w, Delta d)
		{
			w.U16((ushort)d.Peer);
			w.I64(d.Number);
			w.Bool(d.OwnOnly);
			w.U32((uint)d.Changes.Count);
			foreach(Change c in d.Changes)
			{
				w.U8((byte)c.Kind);
				w.U8((byte)c.Type);
				w.I64(c.Id);
				if(c.Kind != ChangeKind.Create) Hash(w, c.Previous);
				if(c.Kind != ChangeKind.Remove)
				{
					w.U32((uint)c.Record.Length);
					w.Bytes(c.Record, 0, c.Record.Length);
				}
			}
			w.U32((uint)d.Reads.Count);
			foreach(ReadEntry r in d.Reads)
			{
				w.U8((byte)r.Type);
				w.I64(r.Id);
				Hash(w, r.Hash);
			}
		}

		private static void Hash(ImageWriter w, Hash128 h)
		{
			w.I64((long)h.A);
			w.I64((long)h.B);
		}

		#endregion

		#region ================== Decode

		// Never throws: a refusal names the offset and the rule
		public static bool TryDecode(MessageType type, byte[] bytes, int offset, int length, out NetMessage message, out string error)
		{
			message = null;
			try
			{
				string bad = ImageParser.CheckSlice(bytes, offset, length);
				if(bad != null) { error = bad; return false; }
				ImageCursor c = new ImageCursor(bytes, offset, length);
				NetMessage m = Read(type, c);
				if(c.Remaining != 0) throw ImageCursor.Refuse(c.Offset, c.Remaining + " trailing bytes");
				message = m;
				error = null;
				return true;
			}
			catch(ImageFormatException e)
			{
				error = type + ": " + e.Message;
				return false;
			}
			catch(Exception e)
			{
				error = "internal reader error: " + e.GetType().Name + ": " + e.Message;
				return false;
			}
		}

		private static NetMessage Read(MessageType type, ImageCursor c)
		{
			switch(type)
			{
				case MessageType.ClientHello:
				{
					ReadMagic(c);
					ClientHelloMessage h = new ClientHelloMessage();
					h.Version = c.U16("version");
					h.Nonce = c.Take(NonceBytes, "nonce");
					return h;
				}
				case MessageType.ServerHello:
				{
					ReadMagic(c);
					ServerHelloMessage h = new ServerHelloMessage();
					h.Version = c.U16("version");
					h.Nonce = c.Take(NonceBytes, "nonce");
					h.Result = (HelloResult)Enum(c, "hello result", 0, 2);
					return h;
				}
				case MessageType.Refused:
					return new RefusedMessage { Reason = (RefuseReason)Enum(c, "refuse reason", 1, 4) };
				case MessageType.Join:
					return new JoinMessage { Proof = c.Take(ProofBytes, "proof"), Name = Text(c, "name", MaxName) };
				case MessageType.Welcome:
				{
					WelcomeMessage w = new WelcomeMessage();
					w.Proof = c.Take(ProofBytes, "proof");
					int at = c.Offset;
					w.Peer = c.U16("peer");
					if(w.Peer == 0) throw ImageCursor.Refuse(at, "peer number 0");
					w.State = (RoomState)Enum(c, "room state", 0, 1);
					return w;
				}
				case MessageType.Upload:
				case MessageType.Snapshot:
					return ReadMap(c, type == MessageType.Snapshot);
				case MessageType.UploadResult:
					return new UploadResultMessage { Outcome = (UploadOutcome)Enum(c, "upload outcome", 0, 3), Reason = Text(c, "reason", MaxText) };
				case MessageType.Delta:
					return new DeltaMessage(ReadDelta(c));
				case MessageType.Ack:
					return new AnswerMessage(new Ack(c.I64("number"), Seq(c)));
				case MessageType.Reject:
				{
					long number = c.I64("number");
					// rule, type, ID, writer, writer sequence, detail flag
					int n = c.Count("clashes", 1 + 1 + 8 + 4 + 8 + 1);
					Clash[] clashes = new Clash[n];
					for(int i = 0; i < n; i++)
					{
						ClashRule rule = (ClashRule)Enum(c, "clash rule", 0, (int)ClashRule.LastWriter);
						RecordType rt = (RecordType)Enum(c, "clash type", 0, (int)RecordType.Thing);
						long id = c.I64("clash ID");
						int at = c.Offset;
						int writer = c.I32("clash writer");
						if(writer < -1 || writer > ElementId.MaxPeer) throw ImageCursor.Refuse(at, "clash writer " + writer + " is out of range");
						long wseq = c.I64("clash writer sequence");
						string detail = c.Bool("clash detail flag") ? Text(c, "clash detail", MaxText) : null;
						clashes[i] = new Clash(rule, rt, id, writer, wseq, detail);
					}
					return new AnswerMessage(new Reject(number, clashes));
				}
				case MessageType.Broadcast:
				{
					long seq = Seq(c);
					return new AnswerMessage(new Broadcast(seq, ReadDelta(c)));
				}
				case MessageType.Ping:
				case MessageType.Pong:
					return new SimpleMessage(type) { Counter = c.U32("counter") };
				case MessageType.Leave:
					return new SimpleMessage(type);
				case MessageType.SessionEnd:
				case MessageType.ProtocolError:
					return new SimpleMessage(type) { Text = Text(c, "text", MaxText) };
				default:
					throw ImageCursor.Refuse(0, "message type " + (byte)type + " has no payload reader here");
			}
		}

		private static void ReadMagic(ImageCursor c)
		{
			byte[] m = c.Take(Magic.Length, "magic");
			for(int i = 0; i < m.Length; i++)
				if(m[i] != Magic[i]) throw ImageCursor.Refuse(0, "not a shared editing connection");
		}

		private static int Enum(ImageCursor c, string what, int min, int max)
		{
			int at = c.Offset;
			byte b = c.U8(what);
			if(b < min || b > max) throw ImageCursor.Refuse(at, what + " " + b + " is out of range");
			return b;
		}

		private static long Seq(ImageCursor c)
		{
			int at = c.Offset;
			long s = c.I64("sequence");
			if(s < 1) throw ImageCursor.Refuse(at, "sequence " + s + " is under 1");
			return s;
		}

		private static string Text(ImageCursor c, string what, int cap)
		{
			int at = c.Offset;
			string s = c.Str(what);
			if(s.Length > cap) throw ImageCursor.Refuse(at, what + " is " + s.Length + " code units, over the " + cap + " cap");
			return s;
		}

		private static Hash128 ReadHash(ImageCursor c, string what)
		{
			ulong a = (ulong)c.I64(what);
			ulong b = (ulong)c.I64(what);
			return new Hash128(a, b);
		}

		private static byte[] Record(ImageCursor c, string what)
		{
			int at = c.Offset;
			int n = c.Count(what + " length", 1);
			if(n < 1) throw ImageCursor.Refuse(at, what + " is empty");
			if(n > MaxRecord) throw ImageCursor.Refuse(at, what + " is " + n + " bytes, over the " + MaxRecord + " byte cap");
			return c.Take(n, what);
		}

		private static Delta ReadDelta(ImageCursor c)
		{
			int at = c.Offset;
			int peer = c.U16("delta peer");
			if(peer == 0) throw ImageCursor.Refuse(at, "delta peer 0");
			at = c.Offset;
			long number = c.I64("delta number");
			if(number < 1) throw ImageCursor.Refuse(at, "delta number " + number + " is under 1");
			Delta d = new Delta(peer, number);
			d.OwnOnly = c.Bool("own-only flag");

			// kind, type, ID: the smallest change is a create of a one-byte record, plus its length
			int n = c.Count("changes", 1 + 1 + 8 + 4 + 1);
			d.Changes.Capacity = n;
			for(int i = 0; i < n; i++)
			{
				ChangeKind kind = (ChangeKind)Enum(c, "change kind", 1, 3);
				RecordType type = (RecordType)Enum(c, "change type", 1, 5);
				long id = c.I64("change ID");
				Hash128 previous = kind == ChangeKind.Create ? new Hash128() : ReadHash(c, "previous hash");
				byte[] record = kind == ChangeKind.Remove ? null : Record(c, "record");
				d.Changes.Add(new Change(kind, type, id, previous, record));
			}

			int reads = c.Count("reads", 1 + 8 + 16);
			d.Reads.Capacity = reads;
			for(int i = 0; i < reads; i++)
			{
				RecordType type = (RecordType)Enum(c, "read type", 1, 5);
				long id = c.I64("read ID");
				d.Reads.Add(new ReadEntry(type, id, ReadHash(c, "read hash")));
			}
			return d;
		}

		private static MapMessage ReadMap(ImageCursor c, bool snapshot)
		{
			MapMessage m = new MapMessage();
			m.IsSnapshot = snapshot;
			m.Limits = ImageLimits.Read(c);
			int at = c.Offset;
			int dn = c.Count("description length", 1);
			if(dn > MaxDescription) throw ImageCursor.Refuse(at, "description is " + dn + " bytes, over the " + MaxDescription + " cap");
			m.Description = c.Take(dn, "description");
			if(snapshot)
			{
				at = c.Offset;
				m.LastSeq = c.I64("last sequence");
				if(m.LastSeq < 0) throw ImageCursor.Refuse(at, "last sequence " + m.LastSeq + " is negative");
			}
			int tail = snapshot ? 8 + 4 + 2 + 8 : 8 + 4;
			int n = c.Count("entries", 4 + 1 + tail);
			m.Entries.Capacity = n;
			for(int i = 0; i < n; i++)
			{
				WireEntry e = new WireEntry();
				e.Record = Record(c, "entry record");
				at = c.Offset;
				long seq = c.I64("entry order sequence");
				int place = c.I32("entry order place");
				if(seq < 0 || seq == OrderKey.PendingSeq || (!snapshot && seq != 0)) throw ImageCursor.Refuse(at, "entry order key (" + seq + ", " + place + ") is not one an accepted element has");
				e.Key = new OrderKey(seq, place);
				if(snapshot)
				{
					e.WriterPeer = c.U16("entry writer");
					at = c.Offset;
					e.WriterSeq = c.I64("entry writer sequence");
					if(e.WriterSeq < 0) throw ImageCursor.Refuse(at, "entry writer sequence is negative");
				}
				m.Entries.Add(e);
			}
			return m;
		}

		#endregion
	}
}
