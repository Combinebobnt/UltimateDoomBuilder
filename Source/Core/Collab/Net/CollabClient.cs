using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace CodeImp.DoomBuilder.Collab
{
	// Where Pump puts answers: a mapper's session, or a scripted peer
	internal interface IAnswerInbox
	{
		int InboxCount { get; }
		void Receive(Answer answer);
	}

	// A snapshot whose records were checked: what a joining mapper builds its session from
	internal sealed class SessionSnapshot : NetMessage
	{
		public ImageLimits Limits;
		public byte[] Description;
		public long LastSeq;
		public List<TableEntry> Entries;
		public override MessageType Type { get { return MessageType.Snapshot; } }

		// Each record is parsed with the snapshot's limits clamped to the default caps, so a server cannot widen them
		public static SessionSnapshot Parse(MapMessage m)
		{
			ImageLimits l = m.Limits.Clamp();
			Func<byte[], string> check = Authority.ParseCheck(l);
			HashSet<ElementKey> seen = new HashSet<ElementKey>();
			List<TableEntry> entries = new List<TableEntry>(m.Entries.Count);
			for(int i = 0; i < m.Entries.Count; i++)
			{
				WireEntry w = m.Entries[i];
				TableEntry e;
				try
				{
					e = TableEntry.FromRecord(w.Record, w.Key, w.WriterPeer, w.WriterSeq);
				}
				catch(ArgumentException x)
				{
					throw new ProtocolViolation("snapshot entry " + i + ": " + x.Message);
				}
				string bad = check(w.Record);
				if(bad != null) throw new ProtocolViolation("snapshot entry " + i + " (" + e.ElementKey + "): " + bad);
				if(!seen.Add(e.ElementKey)) throw new ProtocolViolation("snapshot entry " + i + ": " + e.ElementKey + " repeats");
				entries.Add(e);
			}
			return new SessionSnapshot { Limits = l, Description = m.Description, LastSeq = m.LastSeq, Entries = entries };
		}
	}

	internal enum LinkEventKind
	{
		Welcome,
		// The handshake ended without a welcome: wrong code, version, full, busy, or a connect failure
		Refused,
		Snapshot,
		UploadResult,
		SessionEnd,
		Closed
	}

	internal sealed class LinkEvent
	{
		public LinkEventKind Kind;
		public int Peer;
		public RoomState State;
		public HandshakeOutcome Outcome;
		public string Detail;
		public SessionSnapshot Snapshot;
		public UploadOutcome Upload;
		public CloseReason Reason;

		public override string ToString() { return Kind + (Detail == null ? "" : ": " + Detail); }
	}

	// The mapper's side of a session link. The owner's UI thread calls Pump before each session tick and takes the
	// events it queued, so the owner never sees a callback on a network thread.
	internal abstract class SessionLink : IDisposable
	{
		private readonly object eventlock = new object();
		private readonly Queue<LinkEvent> events = new Queue<LinkEvent>();
		private volatile MessageChannel channel;
		private bool closereported;

		protected readonly TransportLimits tl;

		protected SessionLink(TransportLimits tl) { this.tl = tl ?? TransportLimits.Default; }

		public int Peer { get; protected set; }
		public bool IsConnected { get { MessageChannel c = channel; return c != null && !c.IsClosed; } }
		public MessageChannel Channel { get { return channel; } }

		protected void SetChannel(MessageChannel c) { channel = c; }

		protected void Post(LinkEvent e) { lock(eventlock) events.Enqueue(e); }

		public bool TakeEvent(out LinkEvent e)
		{
			lock(eventlock)
			{
				if(events.Count == 0)
				{
					e = null;
					return false;
				}
				e = events.Dequeue();
				return true;
			}
		}

		// The session's send callback
		public bool Send(Delta d)
		{
			MessageChannel c = channel;
			return c != null && c.Send(new DeltaMessage(d));
		}

		// The starting map of an empty room; the result arrives as an event
		public bool Upload(IList<TableEntry> entries, ImageLimits limits, byte[] description)
		{
			MessageChannel c = channel;
			if(c == null) return false;
			List<WireEntry> list = new List<WireEntry>(entries.Count);
			foreach(TableEntry e in entries) list.Add(new WireEntry { Record = e.Record, Key = e.Key });
			return c.Send(new MapMessage { IsSnapshot = false, Limits = limits, Description = description ?? new byte[0], Entries = list });
		}

		// Moves queued answers into the session in order while its inbox is under the cap, and everything else to the
		// events. A null session only moves events, up to the first answer. Returns how many answers moved.
		public int Pump(IAnswerInbox s)
		{
			MessageChannel c = channel;
			if(c == null) return 0;
			int moved = 0;
			NetMessage m;
			while(c.TryPeek(out m))
			{
				AnswerMessage a = m as AnswerMessage;
				if(a != null)
				{
					if(s == null || s.InboxCount >= tl.SessionInboxCap) break;
					c.TryTake(out m);
					s.Receive(a.Answer);
					moved++;
					continue;
				}
				c.TryTake(out m);
				ToEvent(m);
			}
			if(c.IsClosed && c.InboundCount == 0 && !closereported)
			{
				closereported = true;
				Post(new LinkEvent { Kind = LinkEventKind.Closed, Reason = c.Reason, Detail = c.Detail });
			}
			return moved;
		}

		private void ToEvent(NetMessage m)
		{
			switch(m.Type)
			{
				case MessageType.Welcome:
				{
					WelcomeMessage w = (WelcomeMessage)m;
					Peer = w.Peer;
					Post(new LinkEvent { Kind = LinkEventKind.Welcome, Peer = w.Peer, State = w.State });
					break;
				}
				case MessageType.Snapshot:
				{
					SessionSnapshot snap = m as SessionSnapshot ?? SessionSnapshot.Parse((MapMessage)m);
					Post(new LinkEvent { Kind = LinkEventKind.Snapshot, Snapshot = snap });
					break;
				}
				case MessageType.UploadResult:
				{
					UploadResultMessage r = (UploadResultMessage)m;
					Post(new LinkEvent { Kind = LinkEventKind.UploadResult, Upload = r.Outcome, Detail = r.Reason });
					break;
				}
				case MessageType.SessionEnd:
					Post(new LinkEvent { Kind = LinkEventKind.SessionEnd, Detail = ((SimpleMessage)m).Text });
					break;
			}
		}

		// Says goodbye; the link closes once the host has it
		public abstract void Leave();

		public virtual void Dispose()
		{
			MessageChannel c = channel;
			if(c != null) c.Close(CloseReason.Closed, "closed on this side");
		}
	}

	// The host's own mapper on the in-process link
	internal sealed class LocalLink : SessionLink
	{
		public LocalLink(LocalEnd end, TransportLimits tl) : base(tl) { SetChannel(end); }

		public override void Leave()
		{
			MessageChannel c = Channel;
			if(c != null) c.Send(new SimpleMessage(MessageType.Leave));
		}
	}

	// A mapper connecting to a host over TCP
	internal sealed class CollabClient : SessionLink
	{
		private readonly FrameBuffers buffers = new FrameBuffers();
		private readonly object socketlock = new object();
		private Socket socket;
		private bool disposed;

		private CollabClient(TransportLimits tl) : base(tl) { }

		public FrameBuffers Buffers { get { return buffers; } }

		// Connects and runs the handshake on a background thread; the outcome arrives as a Welcome or Refused event
		public static CollabClient Connect(string host, int port, string code, string name, TransportLimits tl)
		{
			CollabClient c = new CollabClient(tl);
			string normalized = RoomCode.Normalize(code);
			if(normalized == null)
			{
				c.Post(new LinkEvent { Kind = LinkEventKind.Refused, Outcome = HandshakeOutcome.WrongCode, Detail = "that is not a room code" });
				return c;
			}
			new Thread(() => c.Run(host, port, normalized, name)) { IsBackground = true, Name = "collab connect" }.Start();
			return c;
		}

		private static IPAddress Resolve(string host)
		{
			IPAddress a;
			if(IPAddress.TryParse(host, out a))
			{
				if(a.AddressFamily != AddressFamily.InterNetwork) throw new ArgumentException("Only IPv4 addresses are supported");
				return a;
			}
			foreach(IPAddress candidate in Dns.GetHostAddresses(host))
				if(candidate.AddressFamily == AddressFamily.InterNetwork) return candidate;
			throw new ArgumentException("No IPv4 address for " + host);
		}

		private void Run(string host, int port, string code, string name)
		{
			Socket s = null;
			try
			{
				IPAddress address = Resolve(host);
				s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
				s.NoDelay = true;
				lock(socketlock)
				{
					if(disposed)
					{
						s.Close();
						return;
					}
					socket = s;
				}
				IAsyncResult ar = s.BeginConnect(new IPEndPoint(address, port), null, null);
				if(!ar.AsyncWaitHandle.WaitOne(tl.ConnectTimeoutMs))
				{
					s.Close();
					Post(new LinkEvent { Kind = LinkEventKind.Refused, Outcome = HandshakeOutcome.Failed, Detail = "timed out connecting to " + host + ":" + port });
					return;
				}
				s.EndConnect(ar);

				HandshakeResult r = Handshake.Client(s, code, name, tl, buffers);
				if(r.Outcome != HandshakeOutcome.Ok)
				{
					s.Close();
					Post(new LinkEvent { Kind = LinkEventKind.Refused, Outcome = r.Outcome, Detail = r.Detail });
					return;
				}

				Connection c = new Connection(s, r, tl, buffers) { Peer = r.Welcome.Peer };
				c.Hook = Accept;
				lock(socketlock)
				{
					if(disposed)
					{
						c.Close(CloseReason.Closed, "closed on this side");
						return;
					}
					Peer = r.Welcome.Peer;
					SetChannel(c);
				}

				// The channel is set before Welcome is posted, so an owner acting on Welcome can send at once;
				// nothing is read before Start, so Welcome still comes before any message
				Post(new LinkEvent { Kind = LinkEventKind.Welcome, Peer = r.Welcome.Peer, State = r.Welcome.State });
				c.Start();
			}
			catch(Exception e)
			{
				if(s != null) s.Close();
				Post(new LinkEvent { Kind = LinkEventKind.Refused, Outcome = HandshakeOutcome.Failed, Detail = e.Message });
			}
		}

		// On the reader thread: only what a host sends, and a snapshot's records are checked here, off the UI thread
		private static NetMessage Accept(NetMessage m)
		{
			switch(m.Type)
			{
				case MessageType.Snapshot:
					return SessionSnapshot.Parse((MapMessage)m);
				case MessageType.UploadResult:
				case MessageType.Ack:
				case MessageType.Reject:
				case MessageType.Broadcast:
				case MessageType.SessionEnd:
					return m;
				default:
					throw new ProtocolViolation(m.Type + " is not a message a host sends");
			}
		}

		public override void Leave()
		{
			Connection c = Channel as Connection;
			if(c != null) c.SendFinal(new SimpleMessage(MessageType.Leave), CloseReason.Left, "left the session", false, Connection.LingerMs);
		}

		public override void Dispose()
		{
			lock(socketlock)
			{
				disposed = true;
				if(socket != null && Channel == null) socket.Close();
			}
			base.Dispose();
		}
	}
}
