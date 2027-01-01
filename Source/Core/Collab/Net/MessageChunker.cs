using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace CodeImp.DoomBuilder.Collab
{
	// Something the other side sent that no honest peer sends: the connection closes
	internal sealed class ProtocolViolation : Exception
	{
		public ProtocolViolation(string message) : base(message) { }
	}

	internal enum ReceiveStatus
	{
		// A whole message was read
		Message,
		// A chunk of a message still arriving, or of one being discarded
		Pending,
		// The last chunk of a discarded message
		Discarded
	}

	// Splits messages into frame plaintexts and puts chunked ones back together
	internal static class MessageChunker
	{
		// type, message ID, inner type, total, count, index, flags
		public const int ChunkHeader = 1 + 4 + 1 + 8 + 4 + 4 + 1;
		public const byte FlagDeflated = 1;

		public static long CountOf(long total, int chunkbytes) { return (total + chunkbytes - 1) / chunkbytes; }

		// Frame plaintexts for one message, made one at a time
		public static IEnumerable<byte[]> Frames(IPayloadSource source, TransportLimits tl, uint messageid, FrameBuffers buffers)
		{
			long total = source.Length;
			if(1 + total <= tl.ChunkBytes)
			{
				byte[] frame = buffers.Take((int)(1 + total));
				frame[0] = (byte)source.Type;
				int at = 1;
				foreach(ArraySegment<byte> p in source.Pieces())
				{
					Buffer.BlockCopy(p.Array, p.Offset, frame, at, p.Count);
					at += p.Count;
				}
				if(at != frame.Length) throw new InvalidOperationException("Payload source wrote " + (at - 1) + " of " + total + " bytes");
				yield return frame;
				yield break;
			}

			long count = CountOf(total, tl.ChunkBytes);
			if(count > uint.MaxValue) throw new ArgumentException("Message too large to chunk");
			byte[] raw = buffers.Take(tl.ChunkBytes);
			int fill = 0;
			long index = 0;
			long written = 0;
			foreach(ArraySegment<byte> p in source.Pieces())
			{
				int from = 0;
				while(from < p.Count)
				{
					int share = (int)Math.Min(tl.ChunkBytes, total - index * tl.ChunkBytes);
					int n = Math.Min(share - fill, p.Count - from);
					Buffer.BlockCopy(p.Array, p.Offset + from, raw, fill, n);
					fill += n;
					from += n;
					written += n;
					if(fill == share)
					{
						yield return ChunkFrame(source.Type, messageid, total, (uint)count, (uint)index, raw, share, tl, buffers);
						index++;
						fill = 0;
					}
				}
			}
			if(written != total || index != count) throw new InvalidOperationException("Payload source wrote " + written + " of " + total + " bytes");
		}

		private static byte[] ChunkFrame(MessageType inner, uint messageid, long total, uint count, uint index, byte[] raw, int share, TransportLimits tl, FrameBuffers buffers)
		{
			byte[] data = raw;
			int length = share;
			byte flags = 0;
			if(share > tl.DeflateOver)
			{
				using(MemoryStream ms = new MemoryStream(share / 2 + 64))
				{
					using(DeflateStream z = new DeflateStream(ms, CompressionLevel.Fastest, true)) z.Write(raw, 0, share);
					if(ms.Length < share)
					{
						data = ms.GetBuffer();
						length = (int)ms.Length;
						flags = FlagDeflated;
					}
				}
			}

			byte[] frame = buffers.Take(ChunkHeader + length);
			ImageWriter w = new ImageWriter(ChunkHeader);
			w.U8((byte)MessageType.Chunk);
			w.U32(messageid);
			w.U8((byte)inner);
			w.I64(total);
			w.U32(count);
			w.U32(index);
			w.U8(flags);
			byte[] head = w.ToArray();
			Buffer.BlockCopy(head, 0, frame, 0, ChunkHeader);
			Buffer.BlockCopy(data, 0, frame, ChunkHeader, length);
			return frame;
		}

		// Any message type a frame may carry, chunked or whole
		public static void CheckType(byte type)
		{
			if(type >= WireCodec.ReservedFirst && type <= WireCodec.ReservedLast) throw new ProtocolViolation("message type " + type + " is reserved");
			if(!WireCodec.IsKnown(type)) throw new ProtocolViolation("unknown message type " + type);
		}
	}

	// One connection's receive side: whole messages and at most one chunked message in reassembly
	internal sealed class MessageReader
	{
		private readonly TransportLimits tl;
		private readonly FrameBuffers buffers;

		// Asked on a chunked message's first chunk; false discards the rest of it unread
		public Func<MessageType, long, bool> AdmitFirst;

		private bool assembling;
		private bool discarding;
		private uint messageid;
		private MessageType inner;
		private long total;
		private uint count;
		private uint next;
		private byte[] buffer;
		private long filled;

		public MessageReader(TransportLimits tl, FrameBuffers buffers)
		{
			this.tl = tl;
			this.buffers = buffers;
		}

		public bool Assembling { get { return assembling; } }
		public MessageType AssemblingType { get { return inner; } }

		// The payload length of the last whole message read
		public long LastLength { get; private set; }

		// One frame plaintext; throws ProtocolViolation
		public ReceiveStatus Read(byte[] frame, int offset, int length, out NetMessage message)
		{
			message = null;
			if(length < 1) throw new ProtocolViolation("empty frame");
			byte type = frame[offset];
			MessageChunker.CheckType(type);
			if(type != (byte)MessageType.Chunk)
			{
				if(assembling) throw new ProtocolViolation("a " + (MessageType)type + " message arrived inside a chunked " + inner + " message");
				if(length - 1 > tl.CapOf((MessageType)type)) throw new ProtocolViolation((MessageType)type + " message of " + (length - 1) + " bytes is over its cap");
				message = Decode((MessageType)type, frame, offset + 1, length - 1);
				LastLength = length - 1;
				return ReceiveStatus.Message;
			}

			if(length < MessageChunker.ChunkHeader) throw new ProtocolViolation("chunk shorter than its header");
			ImageCursor c = new ImageCursor(frame, offset + 1, MessageChunker.ChunkHeader - 1);
			uint id = c.U32("message ID");
			byte innertype = c.U8("inner type");
			long ctotal = c.I64("total");
			uint ccount = c.U32("count");
			uint cindex = c.U32("index");
			byte flags = c.U8("flags");
			if(flags > MessageChunker.FlagDeflated) throw new ProtocolViolation("chunk flags " + flags + " are unknown");

			if(!assembling)
			{
				MessageChunker.CheckType(innertype);
				if(innertype == (byte)MessageType.Chunk) throw new ProtocolViolation("a chunk inside a chunk");
				MessageType it = (MessageType)innertype;
				if(ctotal < 1 || ctotal > tl.CapOf(it)) throw new ProtocolViolation("chunked " + it + " of " + ctotal + " bytes is over its cap of " + tl.CapOf(it));
				if(1 + ctotal <= tl.ChunkBytes) throw new ProtocolViolation("chunked " + it + " of " + ctotal + " bytes fits one frame");
				if(ccount != MessageChunker.CountOf(ctotal, tl.ChunkBytes)) throw new ProtocolViolation("chunk count " + ccount + " does not match a total of " + ctotal);
				if(cindex != 0) throw new ProtocolViolation("first chunk has index " + cindex);
				assembling = true;
				messageid = id;
				inner = it;
				total = ctotal;
				count = ccount;
				next = 0;
				filled = 0;
				buffer = null;
				discarding = AdmitFirst != null && !AdmitFirst(it, ctotal);
			}
			else
			{
				if(id != messageid) throw new ProtocolViolation("chunk of message " + id + " arrived before message " + messageid + " completed");
				if(innertype != (byte)inner || ctotal != total || ccount != count) throw new ProtocolViolation("chunk header changed mid-message");
				if(cindex != next) throw new ProtocolViolation("chunk " + cindex + " arrived where " + next + " was due");
			}

			int share = (int)Math.Min(tl.ChunkBytes, total - (long)next * tl.ChunkBytes);
			int dataat = offset + MessageChunker.ChunkHeader;
			int datalength = length - MessageChunker.ChunkHeader;
			if(!discarding)
			{
				Grow(filled + share);
				if((flags & MessageChunker.FlagDeflated) != 0) Inflate(frame, dataat, datalength, share);
				else
				{
					if(datalength != share) throw new ProtocolViolation("chunk " + next + " carries " + datalength + " bytes, not its share of " + share);
					Buffer.BlockCopy(frame, dataat, buffer, (int)filled, share);
				}
				filled += share;
			}
			else if((flags & MessageChunker.FlagDeflated) == 0 && datalength != share)
			{
				throw new ProtocolViolation("chunk " + next + " carries " + datalength + " bytes, not its share of " + share);
			}

			next++;
			if(next < count) return ReceiveStatus.Pending;

			assembling = false;
			if(discarding)
			{
				discarding = false;
				return ReceiveStatus.Discarded;
			}
			byte[] whole = buffer;
			buffer = null;
			message = Decode(inner, whole, 0, (int)total);
			LastLength = total;
			return ReceiveStatus.Message;
		}

		private static NetMessage Decode(MessageType type, byte[] bytes, int offset, int length)
		{
			if(type == MessageType.Chunk) throw new ProtocolViolation("a chunk inside a chunk");
			NetMessage m;
			string error;
			if(!WireCodec.TryDecode(type, bytes, offset, length, out m, out error)) throw new ProtocolViolation(error);
			return m;
		}

		// Grows the reassembly buffer as chunks arrive, never to the claimed total up front
		private void Grow(long need)
		{
			if(buffer != null && buffer.Length >= need) return;
			long size = buffer == null ? Math.Min(total, (long)tl.ChunkBytes * 2) : Math.Min(total, Math.Max(need, (long)buffer.Length * 2));
			if(size < need) size = need;
			byte[] grown = buffers.Take((int)size);
			if(buffer != null) Buffer.BlockCopy(buffer, 0, grown, 0, (int)filled);
			buffer = grown;
		}

		private void Inflate(byte[] frame, int at, int length, int share)
		{
			try
			{
				using(MemoryStream ms = new MemoryStream(frame, at, length, false))
				using(DeflateStream z = new DeflateStream(ms, CompressionMode.Decompress))
				{
					int got = 0;
					while(got < share)
					{
						int n = z.Read(buffer, (int)filled + got, share - got);
						if(n <= 0) break;
						got += n;
					}
					if(got < share) throw new ProtocolViolation("deflated chunk " + next + " inflates to " + got + " bytes, under its share of " + share);
					byte[] one = new byte[1];
					if(z.Read(one, 0, 1) > 0) throw new ProtocolViolation("deflated chunk " + next + " inflates past its share of " + share);
				}
			}
			catch(Exception e) when(!(e is ProtocolViolation))
			{
				throw new ProtocolViolation("deflated chunk " + next + " does not inflate: " + e.Message);
			}
		}
	}
}
