using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace CodeImp.DoomBuilder.Collab
{
	// A scripted session through real loopback sockets and the full cipher: three mappers send seeded random edits,
	// two throwaway peers misbehave, and every mapper's table must end equal to the authority's
	internal static class NetSelfTest
	{
		private const int Rounds = 30;
		private const int WaitMs = 15000;

		private static readonly RecordType[] Types = { RecordType.Vertex, RecordType.Linedef, RecordType.Sidedef, RecordType.Sector, RecordType.Thing };

		// One mapper: its client, a table kept from the answers, and the deltas still waiting for one
		private sealed class Mapper : IAnswerInbox
		{
			public readonly string Name;
			public readonly CollabClient Client;
			public ImageTable Replica;
			public long LastSeq;
			public readonly Dictionary<long, Delta> Pending = new Dictionary<long, Delta>();
			public long NextNumber = 1;
			public long NextElement = 1;
			public int Sent, Answered, Rejected;
			public string Failure;
			public SessionSnapshot Snapshot;
			public UploadOutcome? Upload;
			public bool Welcomed;
			public string Ended;

			public Mapper(string name, int port, string code, TransportLimits tl)
			{
				Name = name;
				Client = CollabClient.Connect("127.0.0.1", port, code, name, tl);
			}

			public int InboxCount { get { return 0; } }

			public void Receive(Answer a)
			{
				if(Failure != null) return;
				if(Replica == null)
				{
					Failure = Name + " got an answer before its starting table";
					return;
				}
				Ack ack = a as Ack;
				Reject reject = a as Reject;
				Broadcast b = a as Broadcast;
				if(ack != null || reject != null)
				{
					long number = ack != null ? ack.Number : reject.Number;
					Delta mine;
					if(!Pending.TryGetValue(number, out mine))
					{
						Failure = Name + " got a second or unknown answer for delta " + number;
						return;
					}
					Pending.Remove(number);
					Answered++;
					if(reject != null)
					{
						Rejected++;
						return;
					}
					Apply(mine, ack.Seq);
				}
				else if(b != null)
				{
					if(b.Delta.Peer == Client.Peer) Failure = Name + " was sent its own delta " + b.Delta.Number + " as a broadcast";
					else Apply(b.Delta, b.Seq);
				}
			}

			private void Apply(Delta d, long seq)
			{
				if(seq != LastSeq + 1)
				{
					Failure = Name + " got sequence " + seq + " after " + LastSeq;
					return;
				}
				Clash[] clashes;
				if(!Replica.TryApply(d, seq, out clashes, null))
				{
					Failure = Name + " cannot apply sequence " + seq + ": " + clashes[0];
					return;
				}
				LastSeq = seq;
			}

			// Events up to the first answer come first, so a snapshot starts the table before any answer reaches it
			public void Pump()
			{
				Client.Pump(null);
				TakeEvents();
				Client.Pump(this);
				TakeEvents();
			}

			private void TakeEvents()
			{
				LinkEvent e;
				while(Client.TakeEvent(out e))
				{
					switch(e.Kind)
					{
						case LinkEventKind.Welcome: Welcomed = true; break;
						case LinkEventKind.Snapshot:
							Snapshot = e.Snapshot;
							if(Replica == null) StartFrom(Snapshot.Entries, Snapshot.LastSeq);
							break;
						case LinkEventKind.UploadResult: Upload = e.Upload; break;
						case LinkEventKind.Refused: Failure = Name + " was refused: " + e.Outcome + " " + e.Detail; break;
						case LinkEventKind.SessionEnd: Ended = e.Detail ?? ""; break;
						case LinkEventKind.Closed: if(Ended == null && Failure == null) Failure = Name + " was closed: " + e.Reason + " " + e.Detail; break;
					}
				}
			}

			public void StartFrom(IList<TableEntry> entries, long seq)
			{
				Replica = new ImageTable(ImageLimits.Default, false);
				foreach(TableEntry e in entries) Replica.AddStart(e);
				LastSeq = seq;
			}

			public bool Send(Delta d)
			{
				Pending[d.Number] = d;
				Sent++;
				return Client.Send(d);
			}
		}

		// Runs the seeds in order, printing a line per failure and a total; true when every seed passed
		public static bool RunRange(int first, int last, Action<string> print)
		{
			int passed = 0, failed = 0;
			for(int seed = first; seed <= last; seed++)
			{
				string failure;
				try
				{
					failure = Run(seed);
				}
				catch(Exception e)
				{
					failure = e.ToString();
				}
				if(failure == null) passed++;
				else
				{
					failed++;
					print("self-test seed " + seed + " failed: " + failure);
				}
			}
			print("self-test: " + passed + " passed, " + failed + " failed");
			return failed == 0;
		}

		// One seed's session; null when it passed, else what went wrong
		public static string Run(int seed)
		{
			Random r = new Random(seed);
			string code = RoomCode.Generate();
			TransportLimits tl = TransportLimits.Default;
			tl.MaxPendingPerAddress = tl.MaxPendingHandshakes;
			AuthorityHost host = new AuthorityHost(code, tl);
			List<Mapper> mappers = new List<Mapper>();
			try
			{
				host.StartEmpty(IPAddress.Loopback, 0);

				// The first mapper uploads while the second waits in the empty room
				Mapper m1 = new Mapper("mapper 1", host.Port, code, tl);
				Mapper m2 = new Mapper("mapper 2", host.Port, code, tl);
				mappers.Add(m1);
				mappers.Add(m2);
				string f = Until(mappers, () => m1.Welcomed && m2.Welcomed, "the first two welcomes");
				if(f != null) return f;
				List<TableEntry> start = Start(r);
				if(!m1.Client.Upload(start, ImageLimits.Default, new byte[] { 1 })) return "the upload was not sent";
				f = Until(mappers, () => m1.Upload != null && m2.Snapshot != null, "the upload result and the waiting mapper's snapshot");
				if(f != null) return f;
				if(m1.Upload != UploadOutcome.Accepted) return "the upload was " + m1.Upload;
				if(m1.Snapshot != null) return "the uploader was sent a snapshot";
				m1.StartFrom(start, 0);

				for(int round = 0; round < Rounds; round++)
				{
					// The third mapper joins halfway, from a snapshot of what is accepted so far
					if(round == Rounds / 2)
					{
						Mapper m3 = new Mapper("mapper 3", host.Port, code, tl);
						mappers.Add(m3);
						f = Until(mappers, () => m3.Snapshot != null, "the late mapper's snapshot");
						if(f != null) return f;
						if(m3.Snapshot.LastSeq != host.LastSeq) return "the late snapshot is at " + m3.Snapshot.LastSeq + ", not " + host.LastSeq;
					}
					if(round == Rounds / 3 || round == 2 * Rounds / 3)
					{
						f = Misbehave(host.Port, code, tl, round == Rounds / 3);
						if(f != null) return f;
					}

					foreach(Mapper m in mappers)
					{
						int count = r.Next(1, 4);
						for(int i = 0; i < count; i++)
						{
							if(!m.Send(Edit(m, r))) return m.Name + " could not send";
						}
					}
					f = Until(mappers, () => Settled(mappers, host), "round " + round + " to settle");
					if(f != null) return f;
				}

				host.Stop();
				string want = Digest(host.Authority.Table);
				foreach(Mapper m in mappers)
				{
					if(m.Answered != m.Sent) return m.Name + " sent " + m.Sent + " deltas and got " + m.Answered + " answers";
					if(Digest(m.Replica) != want) return m.Name + "'s table differs from the authority's";
				}
				f = Until(mappers, () => mappers.All(m => m.Ended != null), "every mapper's session end");
				if(f != null) return f;
				if(host.Fault != null) return "the host faulted: " + host.Fault;
				if(mappers.Sum(m => m.Rejected) == 0) return "no delta was rejected, so the clashes were never tried";
				return null;
			}
			finally
			{
				foreach(Mapper m in mappers)
				{
					try { m.Client.Dispose(); } catch(Exception) { }
				}
				host.Stop();
			}
		}

		private static bool Settled(List<Mapper> mappers, AuthorityHost host)
		{
			long last = host.LastSeq;
			foreach(Mapper m in mappers)
			{
				if(m.Pending.Count > 0 || m.LastSeq != last) return false;
			}
			return true;
		}

		// Pumps every mapper until the condition holds; null, or the first failure
		private static string Until(List<Mapper> mappers, Func<bool> done, string what)
		{
			long until = NetClock.NowMs + WaitMs;
			while(true)
			{
				foreach(Mapper m in mappers)
				{
					m.Pump();
					if(m.Failure != null) return m.Failure;
				}
				if(done()) return null;
				if(NetClock.NowMs > until) return "timed out waiting for " + what;
				Thread.Sleep(1);
			}
		}

		private static byte[] Vertex(long id, Random r)
		{
			return new ElementRecord { Type = RecordType.Vertex, Id = id, State = new VertexState { X = r.Next(-4096, 4096), Y = r.Next(-4096, 4096), ZFloor = double.NaN, ZCeiling = double.NaN } }.Encode();
		}

		private static byte[] Thing(long id, Random r)
		{
			return new ElementRecord { Type = RecordType.Thing, Id = id, State = new ThingState { ThingType = r.Next(1, 4000), X = r.Next(-4096, 4096), Y = r.Next(-4096, 4096) } }.Encode();
		}

		private static byte[] Record(RecordType type, long id, Random r) { return type == RecordType.Vertex ? Vertex(id, r) : Thing(id, r); }

		private static List<TableEntry> Start(Random r)
		{
			List<TableEntry> start = new List<TableEntry>();
			for(int i = 1; i <= 12; i++) start.Add(TableEntry.FromRecord(Vertex(ElementId.Make(0, i), r), OrderKey.SessionStart(i - 1), 0, 0));
			for(int i = 1; i <= 6; i++) start.Add(TableEntry.FromRecord(Thing(ElementId.Make(0, i), r), OrderKey.SessionStart(i - 1), 0, 0));
			return start;
		}

		// One to four changes to distinct elements, made from what the mapper has seen, so some are stale
		private static Delta Edit(Mapper m, Random r)
		{
			Delta d = new Delta(m.Client.Peer, m.NextNumber++);
			HashSet<ElementKey> used = new HashSet<ElementKey>();
			int count = r.Next(1, 5);
			for(int i = 0; i < count; i++)
			{
				RecordType type = r.Next(3) == 0 ? RecordType.Thing : RecordType.Vertex;
				double roll = r.NextDouble();
				if(roll < 0.35 || m.Replica.Count(type) == 0)
				{
					long id = ElementId.Make(m.Client.Peer, m.NextElement++);
					used.Add(new ElementKey(type, id));
					d.Changes.Add(Change.Create(type, id, Record(type, id, r)));
					continue;
				}

				// Mostly the start elements, which every mapper edits, so mappers clash with each other too
				List<TableEntry> pool = m.Replica.Entries(type).Where(e => r.Next(4) == 0 || ElementId.PeerOf(e.Id) == 0).ToList();
				if(pool.Count == 0) pool = m.Replica.Entries(type).ToList();
				TableEntry target = pool[r.Next(pool.Count)];
				if(!used.Add(target.ElementKey)) continue;
				if(roll < 0.75) d.Changes.Add(Change.Modify(type, target.Id, target.Hash, Record(type, target.Id, r)));
				else if(roll < 0.9) d.Changes.Add(Change.Remove(type, target.Id, target.Hash));
				else d.Changes.Add(Change.Modify(type, target.Id, new Hash128(0x5eed, (ulong)r.Next()), Record(type, target.Id, r)));
			}
			return d;
		}

		// Joins, sends what an honest client never does, and checks the host answers ProtocolError and closes
		private static string Misbehave(int port, string code, TransportLimits tl, bool oversized)
		{
			using(Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
			{
				s.NoDelay = true;
				s.Connect(new IPEndPoint(IPAddress.Loopback, port));
				FrameBuffers buffers = new FrameBuffers();
				HandshakeResult hs = Handshake.Client(s, code, "throwaway", tl, buffers);
				if(hs.Outcome != HandshakeOutcome.Ok) return "the throwaway peer could not join: " + hs.Outcome + " " + hs.Detail;
				if(oversized)
				{
					uint n = (uint)(tl.MaxSealedBody + 2);
					s.Send(new byte[] { (byte)n, (byte)(n >> 8), (byte)(n >> 16), (byte)(n >> 24), (byte)FrameKind.Sealed });
				}
				else
				{
					byte[] plain = { 50 };
					byte[] body = hs.Send.Seal(plain, 0, plain.Length, buffers);
					FrameIo.Write(s, FrameKind.Sealed, body, body.Length);
				}

				s.ReceiveTimeout = WaitMs;
				MessageReader reader = new MessageReader(tl, buffers);
				bool refused = false;
				while(true)
				{
					FrameKind kind;
					byte[] frame;
					int length;
					try
					{
						if(!FrameIo.Read(s, tl, buffers, null, out kind, out frame, out length)) break;
					}
					catch(Exception)
					{
						break;
					}
					if(kind != FrameKind.Sealed) return "the host sent a clear frame after the handshake";
					byte[] p = hs.Receive.Open(frame, 0, length);
					if(p == null) return "a frame from the host failed its check";
					NetMessage m;
					if(reader.Read(p, 0, p.Length, out m) == ReceiveStatus.Message && m.Type == MessageType.ProtocolError) refused = true;
				}
				return refused ? null : "the host closed the " + (oversized ? "oversized" : "malformed") + " peer without a ProtocolError";
			}
		}

		// Every entry's key, hash and order key, sorted
		public static string Digest(ImageTable t)
		{
			List<string> lines = new List<string>();
			foreach(RecordType type in Types)
			{
				foreach(TableEntry e in t.Entries(type)) lines.Add(e.ElementKey + " " + e.Hash + " " + e.Key);
			}
			lines.Sort(StringComparer.Ordinal);
			return string.Join("\n", lines.ToArray());
		}
	}
}
