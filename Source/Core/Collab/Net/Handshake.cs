using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;

namespace CodeImp.DoomBuilder.Collab
{
	internal enum FrameKind : byte { Clear = 1, Sealed = 2 }

	// Milliseconds from a monotonic clock
	internal static class NetClock
	{
		private static readonly Stopwatch clock = Stopwatch.StartNew();

		public static long NowMs { get { return clock.ElapsedMilliseconds; } }
	}

	// A frame is a u32 length (the kind byte and the body), the kind byte, then the body
	internal static class FrameIo
	{
		public const int HeaderBytes = 5;

		// Header and body in one send, so a frame never waits on the delayed acknowledgement of half of it
		public static void Write(Socket s, FrameKind kind, byte[] body, int length)
		{
			byte[] frame = new byte[HeaderBytes + length];
			uint n = (uint)(length + 1);
			frame[0] = (byte)n;
			frame[1] = (byte)(n >> 8);
			frame[2] = (byte)(n >> 16);
			frame[3] = (byte)(n >> 24);
			frame[4] = (byte)kind;
			Buffer.BlockCopy(body, 0, frame, HeaderBytes, length);
			int at = 0;
			while(at < frame.Length)
			{
				int sent = s.Send(frame, at, frame.Length - at, SocketFlags.None);
				if(sent <= 0) throw new IOException("the connection closed while sending");
				at += sent;
			}
		}

		// False on a close at a frame boundary. The length is checked against its kind's cap before any buffer is taken.
		public static bool Read(Socket s, TransportLimits tl, FrameBuffers buffers, Action received, out FrameKind kind, out byte[] body, out int length)
		{
			return Read(s, tl, tl.MaxSealedBody, buffers, received, out kind, out body, out length);
		}

		public static bool Read(Socket s, TransportLimits tl, long sealedcap, FrameBuffers buffers, Action received, out FrameKind kind, out byte[] body, out int length)
		{
			body = null;
			length = 0;
			kind = FrameKind.Clear;
			byte[] head = new byte[HeaderBytes];
			if(!Fill(s, head, 0, HeaderBytes, received, true)) return false;
			uint n = (uint)(head[0] | head[1] << 8 | head[2] << 16 | head[3] << 24);
			byte k = head[4];
			if(k != (byte)FrameKind.Clear && k != (byte)FrameKind.Sealed) throw new ProtocolViolation("frame kind " + k + " is unknown");
			kind = (FrameKind)k;
			long cap = kind == FrameKind.Clear ? tl.MaxClearFrame : sealedcap;
			if(n < 2 || n - 1 > cap) throw new ProtocolViolation(kind + " frame of " + (n - 1L) + " bytes is over the cap of " + cap);
			length = (int)(n - 1);
			body = buffers.Take(length);
			Fill(s, body, 0, length, received, false);
			return true;
		}

		private static bool Fill(Socket s, byte[] buffer, int offset, int count, Action received, bool boundary)
		{
			int got = 0;
			while(got < count)
			{
				int n = s.Receive(buffer, offset + got, count - got, SocketFlags.None);
				if(n <= 0)
				{
					if(boundary && got == 0) return false;
					throw new IOException("the connection closed inside a frame");
				}
				got += n;
				if(received != null) received();
			}
			return true;
		}

		// A message alone in one clear frame
		public static void WriteClear(Socket s, NetMessage m)
		{
			byte[] body = Handshake.Plain(m);
			Write(s, FrameKind.Clear, body, body.Length);
		}

		public static NetMessage DecodeWhole(byte[] body, int length, MessageType expect, MessageType other)
		{
			if(length < 1) throw new ProtocolViolation("empty frame");
			byte type = body[0];
			if(type != (byte)expect && type != (byte)other) throw new ProtocolViolation("expected " + expect + ", got message type " + type);
			NetMessage m;
			string error;
			if(!WireCodec.TryDecode((MessageType)type, body, 1, length - 1, out m, out error)) throw new ProtocolViolation(error);
			return m;
		}

		// Stops sending, lets the other side read what was sent and see the end, then closes. Never throws.
		public static void CloseGracefully(Socket s, int lingerms)
		{
			try
			{
				s.Shutdown(SocketShutdown.Send);
				long until = NetClock.NowMs + lingerms;
				byte[] sink = new byte[4096];
				while(true)
				{
					long left = until - NetClock.NowMs;
					if(left <= 0 || !s.Poll((int)Math.Min(left * 1000, int.MaxValue), SelectMode.SelectRead)) break;
					if(s.Receive(sink) <= 0) break;
				}
			}
			catch(Exception) { }
			try { s.Close(); } catch(Exception) { }
		}

	}

	// Graceful closes off the calling thread: one thread for all of them, and past its cap a socket closes at once
	internal static class Lingerer
	{
		public const int MaxSockets = 64;

		private static readonly object gate = new object();
		private static readonly List<KeyValuePair<Socket, long>> lingering = new List<KeyValuePair<Socket, long>>();
		private static Thread thread;

		public static int Count { get { lock(gate) return lingering.Count; } }

		public static void Add(Socket s, int lingerms)
		{
			try { s.Shutdown(SocketShutdown.Send); } catch(Exception) { }
			bool now = false;
			lock(gate)
			{
				if(lingering.Count >= MaxSockets)
				{
					now = true;
				}
				else
				{
					lingering.Add(new KeyValuePair<Socket, long>(s, NetClock.NowMs + lingerms));
					if(thread == null)
					{
						thread = new Thread(Run) { IsBackground = true, Name = "collab linger" };
						thread.Start();
					}
					Monitor.PulseAll(gate);
				}
			}
			if(now) Close(s);
		}

		private static void Close(Socket s) { try { s.Close(); } catch(Exception) { } }

		private static void Run()
		{
			byte[] sink = new byte[4096];
			while(true)
			{
				List<Socket> check = new List<Socket>();
				lock(gate)
				{
					while(lingering.Count == 0) Monitor.Wait(gate);
					long now = NetClock.NowMs;
					for(int i = lingering.Count - 1; i >= 0; i--)
					{
						if(lingering[i].Value > now) continue;
						Close(lingering[i].Key);
						lingering.RemoveAt(i);
					}
					foreach(KeyValuePair<Socket, long> e in lingering) check.Add(e.Key);
				}
				if(check.Count == 0) continue;

				// Readable means data to discard or the other side's end; either way at most 100 ms passes between expiry checks
				try { Socket.Select(check, null, null, 100 * 1000); }
				catch(Exception)
				{
					check.Clear();
					Thread.Sleep(10);
				}
				foreach(Socket s in check)
				{
					int n;
					try { n = s.Receive(sink); }
					catch(Exception) { n = 0; }
					if(n > 0) continue;
					lock(gate) lingering.RemoveAll(e => e.Key == s);
					Close(s);
				}
			}
		}
	}

	internal enum HandshakeOutcome
	{
		Ok,
		WrongCode,
		VersionMismatch,
		Full,
		Busy,
		// Timed out, closed, or the other side spoke out of turn
		Failed
	}

	internal sealed class HandshakeResult
	{
		public HandshakeOutcome Outcome;
		public string Detail;
		public FrameCipher Send, Receive;

		// Server side: the client's name and the proof Welcome carries
		public string Name;
		public byte[] ServerProof;

		// Client side
		public WelcomeMessage Welcome;

		public static HandshakeResult Fail(HandshakeOutcome outcome, string detail) { return new HandshakeResult { Outcome = outcome, Detail = detail }; }
	}

	// Both sides of the clear hellos and the first sealed frames
	internal static class Handshake
	{
		public const int LingerMs = 1000;

		// A real Join seals to under 400 bytes; a stranger's claim is held to this until its proof is checked
		public const int MaxJoinFrame = 1024;

		public static byte[] NewNonce()
		{
			byte[] n = new byte[WireCodec.NonceBytes];
			using(RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(n);
			return n;
		}

		// Closes the socket when a stage overruns; the blocked read then fails
		private sealed class Deadline : IDisposable
		{
			private readonly Socket socket;
			private readonly Timer timer;
			private readonly object gate = new object();
			private bool expired, done;

			public Deadline(Socket socket, int ms)
			{
				this.socket = socket;
				timer = new Timer(Expire, null, ms, Timeout.Infinite);
			}

			public bool Expired { get { lock(gate) return expired; } }
			public void Reset(int ms) { timer.Change(Math.Max(1, ms), Timeout.Infinite); }

			private void Expire(object state)
			{
				lock(gate)
				{
					if(done) return;
					expired = true;
				}
				try { socket.Close(); } catch(Exception) { }
			}

			// After this no expiry closes the socket
			public void Dispose()
			{
				lock(gate) done = true;
				timer.Dispose();
			}
		}

		// The server's side. On success the socket's next frame is Welcome, which the host sends sealed.
		public static HandshakeResult Server(Socket s, string normalizedcode, TransportLimits tl, FrameBuffers buffers, Func<bool> full)
		{
			long started = NetClock.NowMs;
			using(Deadline deadline = new Deadline(s, tl.HelloTimeoutMs))
			{
				try
				{
					FrameKind kind;
					byte[] body;
					int length;
					if(!FrameIo.Read(s, tl, buffers, null, out kind, out body, out length)) return HandshakeResult.Fail(HandshakeOutcome.Failed, "closed before its hello");
					if(kind != FrameKind.Clear) return HandshakeResult.Fail(HandshakeOutcome.Failed, "a sealed frame before the hello");
					ClientHelloMessage hello = (ClientHelloMessage)FrameIo.DecodeWhole(body, length, MessageType.ClientHello, MessageType.ClientHello);
					deadline.Reset((int)(tl.HandshakeTimeoutMs - (NetClock.NowMs - started)));

					byte[] servernonce = NewNonce();
					ServerHelloMessage reply = new ServerHelloMessage { Version = WireCodec.Version, Nonce = servernonce, Result = HelloResult.Ok };
					if(hello.Version != WireCodec.Version) reply.Result = HelloResult.VersionMismatch;
					else if(full != null && full()) reply.Result = HelloResult.Full;
					FrameIo.WriteClear(s, reply);
					if(reply.Result == HelloResult.VersionMismatch) return HandshakeResult.Fail(HandshakeOutcome.VersionMismatch, "client speaks version " + hello.Version);
					if(reply.Result == HelloResult.Full) return HandshakeResult.Fail(HandshakeOutcome.Full, "the room is full");

					ConnectionKeys keys = ConnectionKeys.Derive(normalizedcode, hello.Nonce, servernonce);
					FrameCipher receive = keys.ClientToServer();
					FrameCipher send = keys.ServerToClient();
					if(!FrameIo.Read(s, tl, Math.Min(MaxJoinFrame, tl.MaxSealedBody), buffers, null, out kind, out body, out length))
						return Dispose(HandshakeResult.Fail(HandshakeOutcome.Failed, "closed before joining"), send, receive);
					if(kind != FrameKind.Sealed) return Dispose(HandshakeResult.Fail(HandshakeOutcome.Failed, "a clear frame where Join was due"), send, receive);

					byte[] plain = receive.Open(body, 0, length);
					JoinMessage join = plain == null ? null : (JoinMessage)FrameIo.DecodeWhole(plain, plain.Length, MessageType.Join, MessageType.Join);
					if(join == null || !RoomCode.SameBytes(join.Proof, keys.ClientProof()))
					{
						FrameIo.WriteClear(s, new RefusedMessage { Reason = RefuseReason.WrongCode });
						return Dispose(HandshakeResult.Fail(HandshakeOutcome.WrongCode, "wrong room code"), send, receive);
					}
					return new HandshakeResult { Outcome = HandshakeOutcome.Ok, Send = send, Receive = receive, Name = join.Name, ServerProof = keys.ServerProof() };
				}
				catch(ProtocolViolation v)
				{
					return HandshakeResult.Fail(HandshakeOutcome.Failed, v.Message);
				}
				catch(Exception e)
				{
					return HandshakeResult.Fail(HandshakeOutcome.Failed, deadline.Expired ? "timed out" : e.Message);
				}
			}
		}

		// The client's side, through Welcome
		public static HandshakeResult Client(Socket s, string normalizedcode, string name, TransportLimits tl, FrameBuffers buffers)
		{
			using(Deadline deadline = new Deadline(s, tl.HandshakeTimeoutMs))
			{
				FrameCipher send = null, receive = null;
				try
				{
					byte[] clientnonce = NewNonce();
					FrameIo.WriteClear(s, new ClientHelloMessage { Version = WireCodec.Version, Nonce = clientnonce });

					FrameKind kind;
					byte[] body;
					int length;
					if(!FrameIo.Read(s, tl, buffers, null, out kind, out body, out length)) return HandshakeResult.Fail(HandshakeOutcome.Failed, "the server closed the connection");
					if(kind != FrameKind.Clear) return HandshakeResult.Fail(HandshakeOutcome.Failed, "a sealed frame before the server's hello");
					NetMessage first = FrameIo.DecodeWhole(body, length, MessageType.ServerHello, MessageType.Refused);
					if(first is RefusedMessage) return Refused((RefusedMessage)first);
					ServerHelloMessage hello = (ServerHelloMessage)first;
					if(hello.Version != WireCodec.Version || hello.Result == HelloResult.VersionMismatch)
						return HandshakeResult.Fail(HandshakeOutcome.VersionMismatch, "the server speaks version " + hello.Version + ", this is version " + WireCodec.Version);
					if(hello.Result == HelloResult.Full) return HandshakeResult.Fail(HandshakeOutcome.Full, "the room is full");

					ConnectionKeys keys = ConnectionKeys.Derive(normalizedcode, clientnonce, hello.Nonce);
					send = keys.ClientToServer();
					receive = keys.ServerToClient();
					byte[] join = Plain(new JoinMessage { Proof = keys.ClientProof(), Name = name ?? "" });
					byte[] sealedjoin = send.Seal(join, 0, join.Length, buffers);
					FrameIo.Write(s, FrameKind.Sealed, sealedjoin, sealedjoin.Length);

					if(!FrameIo.Read(s, tl, buffers, null, out kind, out body, out length))
						return Dispose(HandshakeResult.Fail(HandshakeOutcome.Failed, "the server closed the connection"), send, receive);
					if(kind == FrameKind.Clear)
					{
						NetMessage refusal = FrameIo.DecodeWhole(body, length, MessageType.Refused, MessageType.Refused);
						return Dispose(Refused((RefusedMessage)refusal), send, receive);
					}
					byte[] plain = receive.Open(body, 0, length);
					WelcomeMessage welcome = plain == null ? null : (WelcomeMessage)FrameIo.DecodeWhole(plain, plain.Length, MessageType.Welcome, MessageType.Welcome);
					if(welcome == null || !RoomCode.SameBytes(welcome.Proof, keys.ServerProof()))
						return Dispose(HandshakeResult.Fail(HandshakeOutcome.WrongCode, "the server does not hold this room code"), send, receive);
					return new HandshakeResult { Outcome = HandshakeOutcome.Ok, Send = send, Receive = receive, Welcome = welcome };
				}
				catch(ProtocolViolation v)
				{
					return Dispose(HandshakeResult.Fail(HandshakeOutcome.Failed, v.Message), send, receive);
				}
				catch(Exception e)
				{
					return Dispose(HandshakeResult.Fail(HandshakeOutcome.Failed, deadline.Expired ? "timed out" : e.Message), send, receive);
				}
			}
		}

		// A message's frame plaintext: type byte, then payload
		public static byte[] Plain(NetMessage m)
		{
			byte[] payload = WireCodec.Encode(m);
			byte[] plain = new byte[1 + payload.Length];
			plain[0] = (byte)m.Type;
			Buffer.BlockCopy(payload, 0, plain, 1, payload.Length);
			return plain;
		}

		private static HandshakeResult Refused(RefusedMessage r)
		{
			switch(r.Reason)
			{
				case RefuseReason.WrongCode: return HandshakeResult.Fail(HandshakeOutcome.WrongCode, "wrong room code");
				case RefuseReason.VersionMismatch: return HandshakeResult.Fail(HandshakeOutcome.VersionMismatch, "the server speaks another version");
				case RefuseReason.Full: return HandshakeResult.Fail(HandshakeOutcome.Full, "the room is full");
				default: return HandshakeResult.Fail(HandshakeOutcome.Busy, "the server is busy; try again");
			}
		}

		private static HandshakeResult Dispose(HandshakeResult r, FrameCipher a, FrameCipher b)
		{
			if(a != null) a.Dispose();
			if(b != null) b.Dispose();
			return r;
		}
	}
}
