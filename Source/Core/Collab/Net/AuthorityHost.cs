using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace CodeImp.DoomBuilder.Collab
{
	// The listener, the peers and the one thread that owns the authority. Every room decision (peer numbers, welcomes,
	// the upload, snapshots) is that thread's, so a join and an upload are always ordered one before the other.
	internal sealed class AuthorityHost : IDisposable
	{
		private sealed class HostPeer
		{
			public int Number;
			public string Name;
			public string Address;
			public MessageChannel Channel;
			public bool Ready;
		}

		private enum EventKind { Joined, Closed, AttachLocal, Stop }

		private sealed class HostEvent
		{
			public EventKind Kind;
			public Connection Connection;
			public byte[] Proof;
			public string Address;
			public HostPeer Peer;
			public string Name;
			public LocalLink Link;
			public ManualResetEvent Done;
		}

		private readonly TransportLimits tl;
		private readonly string code;
		private readonly FrameBuffers buffers = new FrameBuffers();
		private Socket listener;
		private Thread acceptthread, authoritythread;

		private readonly object eventlock = new object();
		private readonly Queue<HostEvent> events = new Queue<HostEvent>();
		private bool eventsclosed;
		private readonly AutoResetEvent wake = new AutoResetEvent(false);
		private readonly ManualResetEvent finished = new ManualResetEvent(false);

		private readonly object pendinglock = new object();
		private readonly Dictionary<string, int> pendingby = new Dictionary<string, int>();
		private int pending;

		// The authority thread's alone
		private readonly List<HostPeer> peers = new List<HostPeer>();
		private Authority authority;
		private ImageLimits limits;
		private byte[] description;
		private int nextpeer = 1;
		private long received;
		private long accepted, rejected;

		// Read by other threads
		private volatile bool ready;
		private volatile bool stopping;
		private int uploadclaim;
		private int peercount;
		private long lastseq;

		// One line per event: listening, joins, leaves, the upload, totals on stop
		public Action<string> Log;

		// Unset: every created or changed record is parsed with the session's limits
		public Func<ImageLimits, Func<byte[], string>> RecordCheckFor;

		public AuthorityHost(string code, TransportLimits limits)
		{
			string n = RoomCode.Normalize(code);
			if(n == null) throw new ArgumentException("Not a room code: " + code);
			this.code = n;
			tl = limits ?? TransportLimits.Default;
		}

		public string Code { get { return RoomCode.Format(code); } }
		public int Port { get; private set; }
		public FrameBuffers Buffers { get { return buffers; } }
		public TransportLimits Limits { get { return tl; } }
		public bool IsReady { get { return ready; } }
		public int PeerCount { get { return Volatile.Read(ref peercount); } }
		public long LastSeq { get { return Interlocked.Read(ref lastseq); } }

		// The peer whose upload holds the slot, 0 for none
		public int UploadClaim { get { return Volatile.Read(ref uploadclaim); } }

		// Messages the peers' sockets have queued at the host, answered or not
		public long Received { get { return Interlocked.Read(ref received); } }
		public bool Running { get { return !finished.WaitOne(0); } }

		// Set when the authority thread stopped on an exception
		public string Fault { get; private set; }

		// Exposed for tests and the stop line; only read once the authority thread has finished
		public Authority Authority { get { return authority; } }

		#region ================== Start and stop

		// The editor's path: the open map is the table and the room is ready
		public void StartWithMap(IList<TableEntry> entries, ImageLimits limits, byte[] description, IPAddress bind, int port)
		{
			this.limits = limits;
			this.description = description ?? new byte[0];
			authority = new Authority(entries, limits);
			authority.RecordCheck = CheckFor(limits);
			ready = true;
			Listen(bind, port);
		}

		// The standalone path: no map until the first mapper uploads one
		public void StartEmpty(IPAddress bind, int port)
		{
			Listen(bind, port);
		}

		private Func<byte[], string> CheckFor(ImageLimits l) { return RecordCheckFor != null ? RecordCheckFor(l) : Authority.ParseCheck(l); }

		private void Listen(IPAddress bind, int port)
		{
			if(listener != null) throw new InvalidOperationException("The host already started");
			Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
			try
			{
				if(Environment.OSVersion.Platform == PlatformID.Win32NT) s.ExclusiveAddressUse = true;
				s.Bind(new IPEndPoint(bind ?? IPAddress.Any, port));
				s.Listen(64);
			}
			catch
			{
				s.Close();
				throw;
			}
			listener = s;
			Port = ((IPEndPoint)s.LocalEndPoint).Port;
			Write("Listening on " + (bind ?? IPAddress.Any) + ":" + Port);
			if(!ready) Write("Room is empty: waiting for the first mapper to upload a map.");
			authoritythread = new Thread(Run) { IsBackground = true, Name = "collab authority" };
			acceptthread = new Thread(AcceptLoop) { IsBackground = true, Name = "collab accept" };
			authoritythread.Start();
			acceptthread.Start();
		}

		// Stops accepting connections and deltas, answers what is queued, sends every peer SessionEnd, waits a while for
		// the sockets to drain, then closes
		public void Stop()
		{
			if(listener == null) return;
			if(!stopping)
			{
				stopping = true;
				try { listener.Close(); } catch(Exception) { }
				Post(new HostEvent { Kind = EventKind.Stop });
			}
			finished.WaitOne();
			if(acceptthread != null) acceptthread.Join(1000);
		}

		public void Dispose() { Stop(); }

		#endregion

		#region ================== Accepting

		private void AcceptLoop()
		{
			while(true)
			{
				Socket s;
				try
				{
					s = listener.Accept();
				}
				catch(Exception)
				{
					if(stopping) return;
					Thread.Sleep(50);
					continue;
				}
				if(stopping)
				{
					s.Close();
					continue;
				}

				string address;
				try
				{
					s.NoDelay = true;
					address = ((IPEndPoint)s.RemoteEndPoint).Address.ToString();
				}
				catch(Exception)
				{
					s.Close();
					continue;
				}

				bool busy;
				lock(pendinglock)
				{
					int mine;
					pendingby.TryGetValue(address, out mine);
					busy = pending >= tl.MaxPendingHandshakes || mine >= tl.MaxPendingPerAddress;
					if(!busy)
					{
						pending++;
						pendingby[address] = mine + 1;
					}
				}
				if(busy)
				{
					// A few bytes on a fresh socket never wait on the other side
					try { FrameIo.WriteClear(s, new RefusedMessage { Reason = RefuseReason.Busy }); } catch(Exception) { }
					Lingerer.Add(s, Connection.LingerMs);
					continue;
				}

				Socket accepted = s;
				new Thread(() => Handshaking(accepted, address)) { IsBackground = true, Name = "collab handshake" }.Start();
			}
		}

		private void Released(string address)
		{
			lock(pendinglock)
			{
				pending--;
				int mine;
				if(pendingby.TryGetValue(address, out mine))
				{
					if(mine <= 1) pendingby.Remove(address);
					else pendingby[address] = mine - 1;
				}
			}
		}

		private void Handshaking(Socket s, string address)
		{
			HandshakeResult r = Handshake.Server(s, code, tl, buffers, () => PeerCount >= tl.MaxPeers);
			if(r.Outcome != HandshakeOutcome.Ok)
			{
				if(r.Outcome == HandshakeOutcome.WrongCode) Write("Refused a connection from " + address + ": wrong room code");

				// The slot is held through the linger, so the pending caps bound these threads and sockets too
				FrameIo.CloseGracefully(s, Connection.LingerMs);
				Released(address);
				return;
			}
			Connection c = new Connection(s, r, tl, buffers) { Name = r.Name };
			if(!Post(new HostEvent { Kind = EventKind.Joined, Connection = c, Proof = r.ServerProof, Address = address }))
			{
				Released(address);
				c.RefuseBeforeStart(RefuseReason.Busy);
			}
		}

		#endregion

		#region ================== Local link

		// The host's own mapper, with no socket; its messages still go through the encoder and the reader
		public LocalLink AttachLocal(string name)
		{
			if(listener == null || stopping) throw new InvalidOperationException("The host is not running");
			HostEvent e = new HostEvent { Kind = EventKind.AttachLocal, Name = name, Done = new ManualResetEvent(false) };
			Post(e);
			if(WaitHandle.WaitAny(new WaitHandle[] { e.Done, finished }, 10000) != 0 || e.Link == null) throw new InvalidOperationException("The host did not attach the local link");
			return e.Link;
		}

		#endregion

		#region ================== The authority thread

		// False once the authority thread has ended
		private bool Post(HostEvent e)
		{
			lock(eventlock)
			{
				if(eventsclosed) return false;
				events.Enqueue(e);
			}
			wake.Set();
			return true;
		}

		// After the authority thread: a handshake that finished in the meantime is refused, not left open
		private void CloseEvents()
		{
			List<HostEvent> left;
			lock(eventlock)
			{
				eventsclosed = true;
				left = new List<HostEvent>(events);
				events.Clear();
			}
			foreach(HostEvent e in left)
			{
				if(e.Kind != EventKind.Joined) continue;
				Released(e.Address);
				e.Connection.RefuseBeforeStart(RefuseReason.Busy);
			}
		}

		private HostEvent NextEvent()
		{
			lock(eventlock) return events.Count == 0 ? null : events.Dequeue();
		}

		private void Run()
		{
			try
			{
				while(true)
				{
					HostEvent e;
					while((e = NextEvent()) != null)
					{
						if(e.Kind == EventKind.Stop)
						{
							Drain();
							EndAll("the host stopped the session", CloseReason.HostStopped);
							return;
						}
						Handle(e);
					}
					if(!Pass()) wake.WaitOne(250);
				}
			}
			catch(Exception ex)
			{
				Fault = ex.ToString();
				Write("Internal error, the session ends: " + ex);
				try { EndAll("internal error", CloseReason.HostStopped); } catch(Exception) { }
			}
			finally
			{
				stopping = true;
				try { listener.Close(); } catch(Exception) { }
				CloseEvents();
				finished.Set();
			}
		}

		// One message from each peer in turn, so a peer that floods cannot delay another
		private bool Pass()
		{
			bool any = false;
			for(int i = 0; i < peers.Count; i++)
			{
				HostPeer p = peers[i];
				NetMessage m;
				if(!p.Channel.TryTake(out m)) continue;
				any = true;
				Handle(p, m);
			}
			return any;
		}

		// On stop: answers what each peer had queued then, and nothing that arrives after
		private void Drain()
		{
			Dictionary<HostPeer, int> left = new Dictionary<HostPeer, int>();
			foreach(HostPeer p in peers) left[p] = p.Channel.InboundCount;
			bool any = true;
			while(any)
			{
				any = false;
				foreach(HostPeer p in peers)
				{
					NetMessage m;
					if(left[p] == 0 || !p.Channel.TryTake(out m)) continue;
					left[p]--;
					any = true;
					Handle(p, m);
				}
			}
		}

		private void EndAll(string text, CloseReason reason)
		{
			List<Connection> sockets = new List<Connection>();
			foreach(HostPeer p in peers)
			{
				SimpleMessage end = new SimpleMessage(MessageType.SessionEnd) { Text = text };
				Connection c = p.Channel as Connection;
				if(c != null)
				{
					c.SendFinal(end, reason, text, false, tl.StopDrainMs);
					sockets.Add(c);
				}
				else
				{
					p.Channel.Send(end);
					p.Channel.Close(reason, text);
				}
			}

			// Only the sockets are waited for: the local link drains when its own thread pumps it
			long until = NetClock.NowMs + tl.StopDrainMs + Connection.LingerMs;
			foreach(Connection c in sockets) c.WaitClosed((int)(until - NetClock.NowMs));
			foreach(HostPeer p in peers)
			{
				p.Channel.Close(reason, text);
				Write(LeftLine(p));
			}
			Write("Stopped: " + accepted + " deltas accepted, " + rejected + " rejected, " + (authority == null ? 0 : authority.Log.Count) + " in the log");
		}

		private void Handle(HostEvent e)
		{
			switch(e.Kind)
			{
				case EventKind.Joined: Joined(e); break;
				case EventKind.Closed: Left(e.Peer); break;
				case EventKind.AttachLocal: Attach(e); break;
			}
		}

		private void Joined(HostEvent e)
		{
			Released(e.Address);
			Connection c = e.Connection;
			if(stopping)
			{
				c.RefuseBeforeStart(RefuseReason.Busy);
				return;
			}
			if(peers.Count >= tl.MaxPeers || nextpeer > ElementId.MaxPeer)
			{
				c.RefuseBeforeStart(RefuseReason.Full);
				return;
			}

			HostPeer p = new HostPeer { Number = nextpeer++, Name = c.Name, Address = e.Address, Channel = c };
			c.Peer = p.Number;
			c.Arrived = delegate
			{
				Interlocked.Increment(ref received);
				wake.Set();
			};
			c.Closed = delegate { Post(new HostEvent { Kind = EventKind.Closed, Peer = p }); };
			c.AdmitFirst = (type, total) => AdmitChunked(p, type, total);

			// Welcome is the first sealed frame the client reads, so it is queued before the writer starts
			c.Send(new WelcomeMessage { Proof = e.Proof, Peer = p.Number, State = ready ? RoomState.Ready : RoomState.Empty });
			Add(p);
			c.Start();
			if(ready) SendSnapshot(p);
			Write("Peer " + p.Number + " joined: " + Quote(p.Name) + " from " + e.Address);
		}

		private void Attach(HostEvent e)
		{
			if(nextpeer > ElementId.MaxPeer)
			{
				e.Done.Set();
				return;
			}
			LocalEnd hostend, mapperend;
			LocalEnd.Pair(tl, buffers, out hostend, out mapperend);
			HostPeer p = new HostPeer { Number = nextpeer++, Name = e.Name, Address = "local", Channel = hostend };
			hostend.Arrived = delegate { wake.Set(); };
			hostend.Closed = delegate { Post(new HostEvent { Kind = EventKind.Closed, Peer = p }); };
			hostend.Send(new WelcomeMessage { Proof = new byte[WireCodec.ProofBytes], Peer = p.Number, State = ready ? RoomState.Ready : RoomState.Empty });
			Add(p);
			if(ready) SendSnapshot(p);
			e.Link = new LocalLink(mapperend, tl);
			e.Done.Set();
			Write("Peer " + p.Number + " joined: " + Quote(p.Name) + " on this machine");
		}

		private void Add(HostPeer p)
		{
			peers.Add(p);
			Volatile.Write(ref peercount, peers.Count);
			if(ready) p.Ready = true;
		}

		private void Left(HostPeer p)
		{
			if(!peers.Contains(p)) return;

			// What it sent before the close still counts
			NetMessage m;
			while(p.Channel.TryTake(out m))
			{
				if(m.Type == MessageType.Delta && ready) Handle(p, m);
			}
			peers.Remove(p);
			Volatile.Write(ref peercount, peers.Count);
			Interlocked.CompareExchange(ref uploadclaim, 0, p.Number);
			Write(LeftLine(p));
		}

		private static string LeftLine(HostPeer p)
		{
			string why = p.Channel.Reason.ToString();
			if(!string.IsNullOrEmpty(p.Channel.Detail)) why += ": " + p.Channel.Detail;
			return "Peer " + p.Number + " left (" + why + ")";
		}

		// A name is the peer's own text: control characters could forge log lines
		private static string Quote(string name)
		{
			StringBuilder b = new StringBuilder("\"");
			foreach(char ch in name ?? "") b.Append(char.IsControl(ch) ? '?' : ch);
			return b.Append('"').ToString();
		}

		private void Handle(HostPeer p, NetMessage m)
		{
			switch(m.Type)
			{
				case MessageType.Delta:
				{
					if(!ready)
					{
						p.Channel.Refuse("a delta before the room has a map");
						return;
					}
					Delta d = ((DeltaMessage)m).Delta;
					if(d.Peer != p.Number)
					{
						p.Channel.Refuse("a delta in the name of peer " + d.Peer + " from peer " + p.Number);
						return;
					}
					SubmitResult r = authority.Submit(d);
					p.Channel.Send(new AnswerMessage(r.ToSender));
					if(r.ToOthers == null)
					{
						if(r.ToSender is Reject) rejected++;
						return;
					}
					accepted++;
					Interlocked.Exchange(ref lastseq, authority.LastSeq);
					IPayloadSource broadcast = WireCodec.Source(new AnswerMessage(r.ToOthers));
					foreach(HostPeer other in peers)
					{
						if(other != p && other.Ready && !other.Channel.IsClosed) other.Channel.SendPayload(broadcast, true);
					}
					return;
				}
				case MessageType.Upload:
					Upload(p, (MapMessage)m);
					return;
				case MessageType.Leave:
					p.Channel.Close(CloseReason.Left, "left the session");
					return;
				default:
					p.Channel.Refuse(m.Type + " is not a message a mapper sends");
					return;
			}
		}

		#endregion

		#region ================== Upload and snapshots

		// On the reader thread, at a chunked message's first chunk: a refused upload is never buffered
		private bool AdmitChunked(HostPeer p, MessageType type, long total)
		{
			if(type != MessageType.Upload) return true;
			if(ready)
			{
				p.Channel.Send(new UploadResultMessage { Outcome = UploadOutcome.AlreadyUploaded, Reason = "the room already has a map" });
				return false;
			}
			int prior = Interlocked.CompareExchange(ref uploadclaim, p.Number, 0);
			if(prior != 0 && prior != p.Number)
			{
				p.Channel.Send(new UploadResultMessage { Outcome = UploadOutcome.UploadInProgress, Reason = "another mapper is uploading a map" });
				return false;
			}
			return true;
		}

		private void Upload(HostPeer p, MapMessage m)
		{
			if(ready)
			{
				p.Channel.Send(new UploadResultMessage { Outcome = UploadOutcome.AlreadyUploaded, Reason = "the room already has a map" });
				return;
			}
			int prior = Interlocked.CompareExchange(ref uploadclaim, p.Number, 0);
			if(prior != 0 && prior != p.Number)
			{
				p.Channel.Send(new UploadResultMessage { Outcome = UploadOutcome.UploadInProgress, Reason = "another mapper is uploading a map" });
				return;
			}

			List<TableEntry> entries;
			string reason = CheckUpload(m, out entries);
			if(reason != null)
			{
				Interlocked.Exchange(ref uploadclaim, 0);
				p.Channel.Send(new UploadResultMessage { Outcome = UploadOutcome.Invalid, Reason = reason });
				Write("Refused the map uploaded by peer " + p.Number + ": " + reason);
				return;
			}

			limits = m.Limits;
			description = m.Description;
			authority = new Authority(entries, limits);
			authority.RecordCheck = CheckFor(limits);
			ready = true;
			p.Channel.Send(new UploadResultMessage { Outcome = UploadOutcome.Accepted, Reason = "" });
			p.Ready = true;
			Write("Map uploaded by peer " + p.Number + ": " + Counts(authority.Table));
			foreach(HostPeer q in peers)
			{
				if(q.Ready || q.Channel.IsClosed) continue;
				q.Ready = true;
				SendSnapshot(q);
			}
		}

		// Every record's header and parse, start IDs only, no repeats, then the table's reference and count rules
		private string CheckUpload(MapMessage m, out List<TableEntry> entries)
		{
			entries = new List<TableEntry>(m.Entries.Count);
			Func<byte[], string> check = CheckFor(m.Limits);
			ImageTable table = new ImageTable(m.Limits, false);
			for(int i = 0; i < m.Entries.Count; i++)
			{
				WireEntry w = m.Entries[i];
				TableEntry e;
				try
				{
					e = TableEntry.FromRecord(w.Record, w.Key, 0, 0);
				}
				catch(ArgumentException x)
				{
					return "entry " + i + ": " + x.Message;
				}
				if(ElementId.PeerOf(e.Id) != 0 || !ElementId.IsWellFormed(e.Id)) return "entry " + i + ": " + e.ElementKey + " is not a session start ID";
				string bad = check(w.Record);
				if(bad != null) return "entry " + i + " (" + e.ElementKey + "): " + bad;
				try
				{
					table.AddStart(e);
				}
				catch(InvalidOperationException x)
				{
					return "entry " + i + ": " + x.Message;
				}
				entries.Add(e);
			}
			Clash[] clashes = table.CheckAll();
			if(clashes.Length > 0) return clashes.Length + " problem" + (clashes.Length == 1 ? "" : "s") + ", the first: " + clashes[0];
			return null;
		}

		private static readonly RecordType[] Types = { RecordType.Vertex, RecordType.Linedef, RecordType.Sidedef, RecordType.Sector, RecordType.Thing };

		private static string Counts(ImageTable t)
		{
			List<string> parts = new List<string>();
			string[] names = { "vertices", "linedefs", "sidedefs", "sectors", "things" };
			for(int i = 0; i < Types.Length; i++) parts.Add(t.Count(Types[i]) + " " + names[i]);
			return string.Join(", ", parts.ToArray());
		}

		// The table as it is now: the entries are immutable and shared, so the snapshot costs references, not a copy
		private void SendSnapshot(HostPeer p)
		{
			List<WireEntry> list = new List<WireEntry>();
			foreach(RecordType type in Types) list.AddRange(MapPayload.FromTable(authority.Table.Entries(type)));
			p.Channel.SendPayload(new MapPayload(true, limits, description, authority.LastSeq, list), false);
		}

		#endregion

		private void Write(string line)
		{
			Action<string> log = Log;
			if(log != null) log(line);
		}
	}
}
