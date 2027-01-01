using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Threading;

namespace CodeImp.DoomBuilder.Collab
{
	internal enum CloseReason : byte
	{
		None,
		Left,
		Closed,
		Silent,
		SlowReader,
		ProtocolError,
		WrongCode,
		SessionEnd,
		HostStopped
	}

	// One end of a peer link: messages go out without blocking, messages come in through a queue bounded by bytes
	internal abstract class MessageChannel
	{
		private readonly object inlock = new object();
		private readonly Queue<KeyValuePair<NetMessage, long>> inbound = new Queue<KeyValuePair<NetMessage, long>>();
		private long inbytes;
		private volatile bool waiting;
		private int closed;
		private CloseReason reason;
		private string detail;

		// Whatever is queued, one more message passes only while the total stays under this; one larger passes an empty queue
		protected long InboundCap = long.MaxValue;

		// Called on the thread that queued a message, and once on the thread that closed the channel
		public Action<MessageChannel> Arrived;
		public Action<MessageChannel> Closed;

		public bool IsClosed { get { return Volatile.Read(ref closed) != 0; } }
		public CloseReason Reason { get { return reason; } }
		public string Detail { get { return detail; } }

		// True while the reader waits for room in the queue, which stops the silence clock
		public bool ReaderPaused { get { return waiting; } }

		public int InboundCount { get { lock(inlock) return inbound.Count; } }
		public long InboundBytes { get { lock(inlock) return inbytes; } }

		public bool Send(NetMessage m) { return SendPayload(WireCodec.Source(m), !(m is MapMessage)); }

		// A start message is sent lazily from shared entries and does not count against a send cap
		public abstract bool SendPayload(IPayloadSource p, bool counts);

		// The other side broke the protocol
		public virtual void Refuse(string text) { Close(CloseReason.ProtocolError, text); }

		public virtual void Close(CloseReason r, string d)
		{
			if(Interlocked.CompareExchange(ref closed, 1, 0) != 0) return;
			reason = r;
			detail = d;
			lock(inlock) Monitor.PulseAll(inlock);
			OnClose();
			Action<MessageChannel> c = Closed;
			if(c != null) c(this);
		}

		protected abstract void OnClose();

		// What is queued stays readable after the channel closes
		public bool TryPeek(out NetMessage m)
		{
			lock(inlock)
			{
				if(inbound.Count == 0)
				{
					m = null;
					return false;
				}
				m = inbound.Peek().Key;
				return true;
			}
		}

		public bool TryTake(out NetMessage m)
		{
			lock(inlock)
			{
				if(inbound.Count == 0)
				{
					m = null;
					return false;
				}
				KeyValuePair<NetMessage, long> e = inbound.Dequeue();
				inbytes -= e.Value;
				Monitor.PulseAll(inlock);
				m = e.Key;
				return true;
			}
		}

		// Waits for room; false when the channel closed first
		protected bool Deliver(NetMessage m, long size)
		{
			bool waited = false;
			lock(inlock)
			{
				while(!IsClosed && inbytes > 0 && inbytes + size > InboundCap)
				{
					waiting = waited = true;
					Monitor.Wait(inlock);
				}
				waiting = false;
				if(IsClosed) return false;
				inbound.Enqueue(new KeyValuePair<NetMessage, long>(m, size));
				inbytes += size;
			}
			if(waited) OnResumed();
			Action<MessageChannel> a = Arrived;
			if(a != null) a(this);
			return true;
		}

		protected virtual void OnResumed() { }
	}

	// The in-process link between the host's own mapper and the authority: no socket and no cipher, but every
	// message still goes through the encoder, the chunker and the validating reader
	internal sealed class LocalEnd : MessageChannel
	{
		private readonly TransportLimits tl;
		private readonly FrameBuffers buffers;
		private readonly object codeclock = new object();
		private LocalEnd other;

		private LocalEnd(TransportLimits tl, FrameBuffers buffers)
		{
			this.tl = tl;
			this.buffers = buffers;
		}

		public static void Pair(TransportLimits tl, FrameBuffers buffers, out LocalEnd host, out LocalEnd mapper)
		{
			host = new LocalEnd(tl, buffers);
			mapper = new LocalEnd(tl, buffers);
			host.other = mapper;
			mapper.other = host;
		}

		public override bool SendPayload(IPayloadSource p, bool counts)
		{
			if(IsClosed || other.IsClosed) return false;
			NetMessage m;
			lock(codeclock) m = RoundTrip(p, tl, buffers);
			return other.Deliver(m, p.Length);
		}

		public static NetMessage RoundTrip(IPayloadSource p, TransportLimits tl, FrameBuffers buffers)
		{
			MessageReader reader = new MessageReader(tl, buffers);
			NetMessage result = null;
			foreach(byte[] frame in MessageChunker.Frames(p, tl, 1, buffers))
			{
				NetMessage m;
				if(reader.Read(frame, 0, frame.Length, out m) == ReceiveStatus.Message) result = m;
			}
			if(result == null) throw new InvalidOperationException("The local link's reader gave no message");
			return result;
		}

		protected override void OnClose() { other.Close(Reason, Detail); }
	}

	// One socket after its handshake: a reader thread, a writer thread, bounded queues both ways and a heartbeat
	internal sealed class Connection : MessageChannel
	{
		private sealed class Outgoing
		{
			public IPayloadSource Source;
			public long Cost;
			public bool Final;
			public bool Ping;
		}

		public const int LingerMs = 1000;
		public const int RefusalMs = 1000;

		private readonly Socket socket;
		private readonly FrameCipher sendcipher, receivecipher;
		private readonly TransportLimits tl;
		private readonly FrameBuffers buffers;
		private readonly MessageReader reader;
		private readonly Action touch;

		private readonly object sendlock = new object();
		private readonly Queue<Outgoing> sendqueue = new Queue<Outgoing>();
		private long sendbytes;
		private bool writing;
		private bool finalqueued;
		private CloseReason intended;
		private string intendeddetail;
		private Timer finaltimer;

		private readonly ManualResetEvent closedevent = new ManualResetEvent(false);
		private Thread readthread, writethread;
		private Timer heartbeat;
		private long lastreceived, lastsent;
		private volatile bool pingqueued;
		private volatile bool readerexited;
		private uint pingcounter;
		private uint nextmessageid = 1;
		private bool started;

		public int Peer;
		public string Name;
		public readonly string Address;

		// Runs on the reader thread for every whole message the channel would queue; may replace it, or throw ProtocolViolation
		public Func<NetMessage, NetMessage> Hook;

		public Connection(Socket socket, HandshakeResult hs, TransportLimits tl, FrameBuffers buffers)
		{
			this.socket = socket;
			this.tl = tl;
			this.buffers = buffers;
			sendcipher = hs.Send;
			receivecipher = hs.Receive;
			InboundCap = tl.ReceiveQueueBytes;
			reader = new MessageReader(tl, buffers);
			touch = delegate { Volatile.Write(ref lastreceived, NetClock.NowMs); };
			try { Address = socket.RemoteEndPoint == null ? "?" : socket.RemoteEndPoint.ToString(); }
			catch(Exception) { Address = "?"; }
		}

		// Asked on a chunked message's first chunk; false discards the rest unread
		public Func<MessageType, long, bool> AdmitFirst { set { reader.AdmitFirst = value; } }

		public long SendQueueBytes { get { lock(sendlock) return sendbytes; } }

		public void Start()
		{
			long now = NetClock.NowMs;
			lastreceived = now;
			lastsent = now;
			started = true;
			readthread = new Thread(ReadLoop) { IsBackground = true, Name = "collab read " + Address };
			writethread = new Thread(WriteLoop) { IsBackground = true, Name = "collab write " + Address };
			readthread.Start();
			writethread.Start();
			int period = Math.Max(10, Math.Min(tl.PingIntervalMs, tl.DeadAfterMs) / 4);
			heartbeat = new Timer(Beat, null, period, period);
		}

		// A clear refusal on a connection never started, then a close that lets the other side read it
		public void RefuseBeforeStart(RefuseReason r)
		{
			if(started) throw new InvalidOperationException("The connection already started");
			try { FrameIo.WriteClear(socket, new RefusedMessage { Reason = r }); } catch(Exception) { }
			FrameIo.CloseGracefullyLater(socket, LingerMs);
			Close(CloseReason.Closed, "refused: " + r);
		}

		public override bool SendPayload(IPayloadSource p, bool counts)
		{
			bool slow = false;
			lock(sendlock)
			{
				if(IsClosed || finalqueued) return false;
				long cost = counts ? p.Length : 0;
				if(cost > 0 && sendbytes > 0 && sendbytes + cost > tl.SendQueueBytes)
				{
					slow = true;
				}
				else
				{
					sendqueue.Enqueue(new Outgoing { Source = p, Cost = cost });
					sendbytes += cost;
					Monitor.PulseAll(sendlock);
				}
			}
			if(slow) Close(CloseReason.SlowReader, "it stopped reading: its send queue passed " + tl.SendQueueBytes + " bytes");
			return !slow;
		}

		private void SendControl(NetMessage m, bool ping)
		{
			lock(sendlock)
			{
				if(IsClosed || finalqueued) return;
				sendqueue.Enqueue(new Outgoing { Source = WireCodec.Source(m), Ping = ping });
				Monitor.PulseAll(sendlock);
			}
		}

		// Sends this last, then closes with the reason; what is queued before it still goes first unless dropped.
		// A writer that has not finished within the time closes anyway.
		public void SendFinal(NetMessage m, CloseReason reason, string detail, bool dropqueued, int withinms)
		{
			lock(sendlock)
			{
				if(IsClosed || finalqueued) return;
				finalqueued = true;
				intended = reason;
				intendeddetail = detail;
				if(dropqueued)
				{
					foreach(Outgoing o in sendqueue) sendbytes -= o.Cost;
					sendqueue.Clear();
				}
				sendqueue.Enqueue(new Outgoing { Source = WireCodec.Source(m), Final = true });
				Monitor.PulseAll(sendlock);
				finaltimer = new Timer(delegate { Close(reason, detail); }, null, withinms + LingerMs, Timeout.Infinite);
			}
		}

		public override void Refuse(string text)
		{
			SendFinal(new SimpleMessage(MessageType.ProtocolError) { Text = text }, CloseReason.ProtocolError, text, true, RefusalMs);
		}

		// Once a final message is queued, its reason is the one reported however the socket then ends
		public override void Close(CloseReason r, string d)
		{
			lock(sendlock)
			{
				if(finalqueued)
				{
					r = intended;
					d = intendeddetail;
				}
			}
			base.Close(r, d);
		}

		protected override void OnClose()
		{
			try { socket.Shutdown(SocketShutdown.Both); } catch(Exception) { }
			try { socket.Close(); } catch(Exception) { }
			lock(sendlock)
			{
				Monitor.PulseAll(sendlock);
				if(finaltimer != null) finaltimer.Dispose();
			}
			if(heartbeat != null) heartbeat.Dispose();
			closedevent.Set();
		}

		// True once everything queued has been written, or the connection closed
		public bool WaitSent(int ms)
		{
			long until = NetClock.NowMs + ms;
			lock(sendlock)
			{
				while(!IsClosed && (sendqueue.Count > 0 || writing))
				{
					long left = until - NetClock.NowMs;
					if(left <= 0) return false;
					Monitor.Wait(sendlock, (int)left);
				}
				return true;
			}
		}

		public bool WaitClosed(int ms) { return closedevent.WaitOne(Math.Max(0, ms)); }

		protected override void OnResumed() { touch(); }

		private void Beat(object state)
		{
			if(IsClosed) return;
			long now = NetClock.NowMs;
			long quiet = now - Volatile.Read(ref lastreceived);
			if(!ReaderPaused && quiet > tl.DeadAfterMs)
			{
				Close(CloseReason.Silent, "nothing arrived for " + quiet + " ms");
				return;
			}
			if(!pingqueued && now - Volatile.Read(ref lastsent) >= tl.PingIntervalMs)
			{
				pingqueued = true;
				SendControl(new SimpleMessage(MessageType.Ping) { Counter = ++pingcounter }, true);
			}
		}

		private void ReadLoop()
		{
			try
			{
				while(!IsClosed)
				{
					FrameKind kind;
					byte[] body;
					int length;
					if(!FrameIo.Read(socket, tl, buffers, touch, out kind, out body, out length))
					{
						Close(CloseReason.Closed, "the other side closed the connection");
						return;
					}
					if(kind != FrameKind.Sealed) throw new ProtocolViolation("a clear frame after the handshake");
					byte[] plain = receivecipher.Open(body, 0, length);
					if(plain == null) throw new ProtocolViolation("a frame failed its check");

					NetMessage m;
					if(reader.Read(plain, 0, plain.Length, out m) != ReceiveStatus.Message) continue;
					long size = reader.LastLength;
					switch(m.Type)
					{
						case MessageType.Ping:
							SendControl(new SimpleMessage(MessageType.Pong) { Counter = ((SimpleMessage)m).Counter }, false);
							continue;
						case MessageType.Pong:
							continue;
						case MessageType.ProtocolError:
							Close(CloseReason.ProtocolError, "the other side refused what this side sent: " + ((SimpleMessage)m).Text);
							return;
					}
					if(Hook != null) m = Hook(m);
					if(m == null) continue;
					if(!Deliver(m, size)) return;
					if(m.Type == MessageType.SessionEnd)
					{
						Close(CloseReason.SessionEnd, ((SimpleMessage)m).Text);
						return;
					}
				}
			}
			catch(ProtocolViolation v)
			{
				readerexited = true;
				Refuse(v.Message);
			}
			catch(Exception e)
			{
				Close(CloseReason.Closed, "receive failed: " + e.Message);
			}
			finally
			{
				readerexited = true;
			}
		}

		private void WriteLoop()
		{
			try
			{
				while(true)
				{
					Outgoing item;
					lock(sendlock)
					{
						while(sendqueue.Count == 0 && !IsClosed) Monitor.Wait(sendlock);
						if(IsClosed) return;
						item = sendqueue.Dequeue();
						writing = true;
					}

					foreach(byte[] plain in MessageChunker.Frames(item.Source, tl, nextmessageid, buffers))
					{
						byte[] body = sendcipher.Seal(plain, 0, plain.Length, buffers);
						FrameIo.Write(socket, FrameKind.Sealed, body, body.Length);
						Volatile.Write(ref lastsent, NetClock.NowMs);
					}
					nextmessageid++;
					if(item.Ping) pingqueued = false;

					lock(sendlock)
					{
						sendbytes -= item.Cost;
						writing = false;
						Monitor.PulseAll(sendlock);
					}
					if(item.Final)
					{
						Linger();
						return;
					}
				}
			}
			catch(Exception e)
			{
				Close(CloseReason.Closed, "send failed: " + e.Message);
			}
		}

		// After the last message: stop sending and give the other side time to read it and close first
		private void Linger()
		{
			try { socket.Shutdown(SocketShutdown.Send); } catch(Exception) { }
			if(readerexited)
			{
				long until = NetClock.NowMs + LingerMs;
				byte[] sink = new byte[4096];
				try
				{
					while(true)
					{
						long left = until - NetClock.NowMs;
						if(left <= 0 || !socket.Poll((int)(left * 1000), SelectMode.SelectRead)) break;
						if(socket.Receive(sink) <= 0) break;
					}
				}
				catch(Exception) { }
			}
			else
			{
				closedevent.WaitOne(LingerMs);
			}
			Close(intended, intendeddetail);
		}
	}
}
