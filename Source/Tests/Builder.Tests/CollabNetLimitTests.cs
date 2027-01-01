using System.Diagnostics;
using System.Net.Sockets;
using CodeImp.DoomBuilder.Collab;
using CloseReason = CodeImp.DoomBuilder.Collab.CloseReason;

namespace Builder.Tests
{
	// Races, large and hostile messages, and peers that stall, flood or vanish
	public partial class CollabNetTests
	{
		private static void SpinMicroseconds(int us)
		{
			long until = Stopwatch.GetTimestamp() + us * Stopwatch.Frequency / 1000000;
			while(Stopwatch.GetTimestamp() < until) Thread.SpinWait(20);
		}

		[Fact]
		public void AJoinRacingTheUploadAlwaysEndsWithASnapshot()
		{
			Random r = new Random(440);
			for(int i = 0; i < 200; i++)
			{
				AuthorityHost host = NetKit.HostEmpty();
				ScriptPeer? uploader = null, joiner = null;
				try
				{
					uploader = ScriptPeer.Join(host, "uploader");
					joiner = ScriptPeer.Connect(host.Port, "joiner");
					SpinMicroseconds(r.Next(0, 4000));
					Assert.True(uploader.Client.Upload(TableKit.Start(), ImageLimits.Default, null));
					Assert.Equal(UploadOutcome.Accepted, uploader.WaitFor(LinkEventKind.UploadResult).Upload);
					joiner.WaitFor(LinkEventKind.Welcome);
					SessionSnapshot snap = joiner.WaitFor(LinkEventKind.Snapshot).Snapshot;
					Assert.Equal(0L, snap.LastSeq);
					Assert.Equal(TableKit.Start().Count, snap.Entries.Count);
				}
				finally
				{
					NetKit.Dispose(uploader, joiner);
					host.Stop();
				}
			}
		}

		private static TransportLimits DeflateOrNot(bool deflate)
		{
			TransportLimits tl = NetKit.Limits();
			if(!deflate) tl.DeflateOver = int.MaxValue;
			return tl;
		}

		// The first frame of a message is a chunk, deflated or not as asked
		private static void AssertChunked(NetMessage m, TransportLimits tl, bool deflate)
		{
			byte[] first = MessageChunker.Frames(WireCodec.Source(m), tl, 1, new FrameBuffers()).First();
			Assert.Equal((byte)MessageType.Chunk, first[0]);
			Assert.Equal(deflate, (first[MessageChunker.ChunkHeader - 1] & MessageChunker.FlagDeflated) != 0);
		}

		[Fact]
		public void ALargeDeltaArrivesWholeDeflatedOrNot()
		{
			foreach(bool deflate in new[] { true, false })
			{
				TransportLimits tl = DeflateOrNot(deflate);
				AuthorityHost host = NetKit.HostWithMap(tl);
				ScriptPeer? a = null, b = null;
				try
				{
					a = ScriptPeer.Join(host, "a", tl);
					b = ScriptPeer.Join(host, "b", tl);
					Change[] changes = NetKit.PaddedVertices(a.Peer, 1, 2000, 1600, new Random(3));
					Delta d = new Delta(a.Peer, 1);
					d.Changes.AddRange(changes);
					long size = WireCodec.Source(new DeltaMessage(d)).Length;
					Assert.True(size > 3 << 20, "the delta is only " + size + " bytes");
					AssertChunked(new DeltaMessage(d), tl, deflate);

					a.Send(changes);
					a.WaitAnswers(1, 30000);
					Assert.IsType<Ack>(a.Answers.All[0]);
					b.WaitAnswers(1, 30000);
					Delta got = b.Answers.Of<Broadcast>().Single().Delta;
					Assert.Equal(changes.Length, got.Changes.Count);
					for(int i = 0; i < changes.Length; i++)
					{
						Assert.Equal(changes[i].Id, got.Changes[i].Id);
						Assert.True(changes[i].Record.SequenceEqual(got.Changes[i].Record), "record " + i + " changed on the way");
					}
				}
				finally
				{
					NetKit.Dispose(a, b);
					host.Stop();
				}
			}
		}

		[Fact]
		public void ALargeUploadArrivesWholeDeflatedOrNot()
		{
			foreach(bool deflate in new[] { true, false })
			{
				TransportLimits tl = DeflateOrNot(deflate);
				AuthorityHost host = NetKit.HostEmpty(tl);
				ScriptPeer? early = null, uploader = null;
				try
				{
					early = ScriptPeer.Join(host, "early", tl);
					uploader = ScriptPeer.Join(host, "uploader", tl);
					Random r = new Random(4);
					List<TableEntry> start = new List<TableEntry>();
					for(int i = 0; i < 350; i++)
					{
						long id = ElementId.Make(0, i + 1);
						start.Add(TableEntry.FromRecord(NetKit.PaddedVertex(id, 60000, r), OrderKey.SessionStart(i), 0, 0));
					}
					MapMessage upload = new MapMessage { Limits = ImageLimits.Default, Description = new byte[0], Entries = start.Select(e => new WireEntry { Record = e.Record, Key = e.Key }).ToList() };
					long size = WireCodec.Source(upload).Length;
					Assert.True(size > 20 << 20, "the upload is only " + size + " bytes");
					AssertChunked(upload, tl, deflate);

					Assert.True(uploader.Client.Upload(start, ImageLimits.Default, null));
					Assert.Equal(UploadOutcome.Accepted, uploader.WaitFor(LinkEventKind.UploadResult, 30000).Upload);
					SessionSnapshot snap = early.WaitFor(LinkEventKind.Snapshot, 30000).Snapshot;
					Assert.Equal(start.Count, snap.Entries.Count);
					Dictionary<long, byte[]> sent = start.ToDictionary(e => e.Id, e => e.Record);
					foreach(TableEntry e in snap.Entries) Assert.True(sent[e.Id].SequenceEqual(e.Record), e.ElementKey + " changed on the way");
				}
				finally
				{
					NetKit.Dispose(early, uploader);
					host.Stop();
				}
			}
		}

		[Fact]
		public void AnInterleavedOrOutOfOrderChunkClosesItsSender()
		{
			TransportLimits tl = NetKit.Limits();
			tl.ChunkBytes = 4096;
			foreach(bool interleave in new[] { true, false })
			{
				AuthorityHost host = NetKit.HostWithMap(tl);
				ScriptPeer? b = null;
				RawPeer? raw = null;
				try
				{
					b = ScriptPeer.Join(host, "b", tl);
					raw = RawPeer.Join(host.Port, "raw", tl);
					Delta d = new Delta(raw.Peer, 1);
					for(int i = 1; i <= 300; i++) d.Changes.Add(NetKit.NewVertex(raw.Peer, i, i, 0));
					List<byte[]> chunks = raw.Plains(new DeltaMessage(d), 1);
					Assert.True(chunks.Count >= 3, "only " + chunks.Count + " chunks");
					raw.SendPlain(chunks[0]);
					if(interleave) raw.SendPlain(raw.Plains(new DeltaMessage(d), 2)[0]);
					else raw.SendPlain(chunks[2]);
					List<NetMessage> seen = raw.ReadToClose();
					Assert.True(seen.Any(m => m.Type == MessageType.ProtocolError), "no ProtocolError before the close: " + string.Join(",", seen.Select(m => m.Type)));

					b.Send(NetKit.NewVertex(b.Peer, 1));
					b.WaitAnswers(1);
					Assert.IsType<Ack>(b.Answers.All[0]);
				}
				finally
				{
					NetKit.Dispose(b, raw);
					host.Stop();
				}
			}
		}

		private static MapMessage UploadOf(int descriptionbytes)
		{
			byte[] description = new byte[descriptionbytes];
			new Random(descriptionbytes).NextBytes(description);
			return new MapMessage { Limits = ImageLimits.Default, Description = description, Entries = TableKit.Start().Select(e => new WireEntry { Record = e.Record, Key = e.Key }).ToList() };
		}

		[Fact]
		public void ARacingOrLateUploadIsRefusedAtItsFirstChunkAndNeverBuffered()
		{
			TransportLimits tl = NetKit.Limits();
			tl.ChunkBytes = 1024;
			AuthorityHost host = NetKit.HostEmpty(tl);
			RawPeer? a = null, b = null;
			try
			{
				a = RawPeer.Join(host.Port, "a", tl);
				b = RawPeer.Join(host.Port, "b", tl);
				MapMessage small = UploadOf(2000);
				MapMessage big = UploadOf(60000);
				long bigsize = WireCodec.Source(big).Length;

				// a's first chunk claims the upload slot, the rest waits
				List<byte[]> held = a.Plains(small, 1);
				Assert.True(held.Count >= 2);
				a.SendPlain(held[0]);
				NetKit.Wait(() => host.UploadClaim == a.Peer, "a's upload claim");

				b.Send(big, 1);
				Assert.Equal(UploadOutcome.UploadInProgress, ((UploadResultMessage)b.Read()!).Outcome);

				foreach(byte[] plain in held.Skip(1)) a.SendPlain(plain);
				Assert.Equal(UploadOutcome.Accepted, ((UploadResultMessage)a.Read()!).Outcome);
				Assert.Equal(MessageType.Snapshot, b.Read()!.Type);

				b.Send(big, 2);
				Assert.Equal(UploadOutcome.AlreadyUploaded, ((UploadResultMessage)b.Read()!).Outcome);

				// b's discarded uploads left its reader in step
				Delta d = new Delta(b.Peer, 1);
				d.Changes.Add(NetKit.NewVertex(b.Peer, 1));
				b.Send(new DeltaMessage(d), 3);
				Assert.IsType<Ack>(((AnswerMessage)b.Read()!).Answer);
				Assert.True(host.Buffers.Largest < bigsize / 4, "the host allocated " + host.Buffers.Largest + " bytes for refused uploads of " + bigsize);
			}
			finally
			{
				NetKit.Dispose(a, b);
				host.Stop();
			}
		}

		[Fact]
		public void OversizedFramesAndChunksCloseTheSenderBeforeAllocating()
		{
			TransportLimits tl = NetKit.Limits();
			Misbehave(raw => raw.SendRaw(RawPeer.FrameHead(FrameKind.Sealed, tl.MaxSealedBody + 1)));
			Misbehave(raw => raw.SendRaw(RawPeer.FrameHead(FrameKind.Sealed, uint.MaxValue - 1)));
			Misbehave(raw => raw.SendRaw(RawPeer.FrameHead(FrameKind.Clear, tl.MaxClearFrame + 1)));
			Misbehave(raw => raw.SendPlain(RawPeer.ChunkHead(MessageType.Delta, tl.MaxDelta + 1, tl)));
			Misbehave(raw => raw.SendPlain(RawPeer.ChunkHead(MessageType.Ack, tl.MaxSmallMessage + 1, tl)));
		}

		[Fact]
		public void AFrameSealedForOneConnectionClosesAnother()
		{
			AuthorityHost host = NetKit.HostWithMap();
			RawPeer? a = null, b = null;
			try
			{
				a = RawPeer.Join(host.Port, "a");
				b = RawPeer.Join(host.Port, "b");
				Assert.Equal(MessageType.Snapshot, a.Read()!.Type);
				Delta d = new Delta(a.Peer, 1);
				d.Changes.Add(NetKit.NewVertex(a.Peer, 1));
				byte[] frame = a.SealFrame(Handshake.Plain(new DeltaMessage(d)));

				b.SendRaw(frame);
				List<NetMessage> seen = b.ReadToClose();
				Assert.True(seen.Any(m => m.Type == MessageType.ProtocolError), "no ProtocolError before the close: " + string.Join(",", seen.Select(m => m.Type)));

				// The same frame is a's next, so a's own connection takes it
				a.SendRaw(frame);
				Ack ack = (Ack)((AnswerMessage)a.Read()!).Answer;
				Assert.Equal(1L, ack.Number);
			}
			finally
			{
				NetKit.Dispose(a, b);
				host.Stop();
			}
		}

		[Fact]
		public void AReaderThatStopsIsDroppedAndTheOthersKeepUp()
		{
			TransportLimits tl = NetKit.Limits();
			tl.SendQueueBytes = 256 * 1024;
			List<string> log = new List<string>();
			AuthorityHost host = NetKit.HostWithMap(tl, log);
			ScriptPeer? a = null, b = null;
			RawPeer? stuck = null;
			try
			{
				a = ScriptPeer.Join(host, "a");
				b = ScriptPeer.Join(host, "b");
				stuck = RawPeer.Join(host.Port, "stuck");
				a.StartPumping();
				b.StartPumping();
				string dropped = "Peer " + stuck.Peer + " left (SlowReader";
				Random r = new Random(6);
				int n = 0;
				long until = NetClock.NowMs + 30000;
				while(!NetKit.Logged(log, dropped))
				{
					Assert.True(NetClock.NowMs < until, "the peer that stopped reading was never dropped");
					a.Send(NetKit.PaddedVertices(a.Peer, n * 20 + 1, 20, 2000, r));
					n++;
					a.WaitAnswers(n);
				}
				for(int i = 0; i < 5; i++)
				{
					a.Send(NetKit.PaddedVertices(a.Peer, n * 20 + 1, 20, 2000, r));
					n++;
				}
				a.WaitAnswers(n);
				b.WaitAnswers(n);

				Assert.Equal(Enumerable.Range(1, n).Select(x => (long)x).ToList(), Seqs(b.Answers));
				lock(a.Answers.All)
				lock(b.Answers.All)
				{
					for(int i = 0; i < n; i++)
					{
						long late = b.Answers.At[i] - a.Answers.At[i];
						Assert.True(late < 1000, "broadcast " + (i + 1) + " reached b " + late + " ms after a's ack");
					}
				}
			}
			finally
			{
				NetKit.Dispose(a, b, stuck);
				host.Stop();
			}
		}

		[Fact]
		public void AFloodingPeerDoesNotDelayAnother()
		{
			// A slow record check makes the authority the bottleneck, so the flood queues at the host
			AuthorityHost host = new AuthorityHost(NetKit.Code, NetKit.Limits());
			host.RecordCheckFor = limits => record => { SpinMicroseconds(200); return null; };
			host.StartWithMap(TableKit.Start(), ImageLimits.Default, new byte[0], System.Net.IPAddress.Loopback, 0);
			ScriptPeer? f = null, g = null;
			Thread? flood = null;
			bool flooding = true;
			int sent = 0;
			try
			{
				f = ScriptPeer.Join(host, "flood");
				g = ScriptPeer.Join(host, "g");
				f.StartPumping();
				g.StartPumping();
				ScriptPeer me = f;
				flood = new Thread(() =>
				{
					int k = 1;
					while(Volatile.Read(ref flooding) && me.Client.IsConnected)
					{
						if(k - me.Answers.Count > 20000)
						{
							Thread.Sleep(1);
							continue;
						}
						Delta d = new Delta(me.Peer, k);
						d.Changes.Add(NetKit.NewVertex(me.Peer, k));
						if(!me.Client.Send(d)) break;
						Interlocked.Increment(ref sent);
						k++;
					}
				}) { IsBackground = true };
				flood.Start();
				NetKit.Wait(() => Volatile.Read(ref sent) - f.Answers.Count > 5000, "the flood to build up");

				for(int i = 1; i <= 5; i++)
				{
					long at = NetClock.NowMs;
					int before = g.Answers.Of<Ack>().Count;
					g.Send(NetKit.NewVertex(g.Peer, i));
					NetKit.Wait(() => g.Answers.Of<Ack>().Count > before, "g's delta " + i);
					long took = NetClock.NowMs - at;
					Assert.True(took < 1000, "g's delta " + i + " took " + took + " ms behind the flood");
				}
				Assert.True(f.Client.IsConnected, "the flooding peer was dropped");
			}
			finally
			{
				Volatile.Write(ref flooding, false);
				if(flood != null) flood.Join(5000);
				NetKit.Dispose(f, g);
				host.Stop();
			}
		}

		[Fact]
		public void AKilledSocketIsRemovedWithinASecond()
		{
			List<string> log = new List<string>();
			AuthorityHost host = NetKit.HostWithMap(null, log);
			RawPeer? raw = null;
			try
			{
				raw = RawPeer.Join(host.Port);
				Assert.Equal(1, host.PeerCount);
				raw.Socket.LingerState = new LingerOption(true, 0);
				raw.Socket.Close();
				NetKit.Wait(() => host.PeerCount == 0, "the killed peer's removal", 1000);
				NetKit.Wait(log, "Peer " + raw.Peer + " left (Closed", 1000);
			}
			finally
			{
				NetKit.Dispose(raw);
				host.Stop();
			}
		}

		[Fact]
		public void APeerThatGoesQuietIsRemovedAsSilent()
		{
			TransportLimits tl = NetKit.Limits();
			tl.DeadAfterMs = 1000;
			tl.PingIntervalMs = 250;
			List<string> log = new List<string>();
			AuthorityHost host = NetKit.HostWithMap(tl, log);
			RawPeer? raw = null;
			try
			{
				raw = RawPeer.Join(host.Port, "quiet", tl);
				long took = NetKit.Wait(log, "Peer " + raw.Peer + " left (Silent", 5000);
				Assert.True(took >= 800, "removed as silent after " + took + " ms");
				Assert.Equal(0, host.PeerCount);
			}
			finally
			{
				NetKit.Dispose(raw);
				host.Stop();
			}
		}

		private static HandshakeOutcome TryJoin(AuthorityHost host, TransportLimits tl)
		{
			using(RawPeer p = RawPeer.Open(host.Port, tl)) return Handshake.Client(p.Socket, NetKit.Code, "try", tl, p.Buffers).Outcome;
		}

		[Fact]
		public void HandshakesPastThePendingCapsAreBusy()
		{
			foreach(bool peraddress in new[] { true, false })
			{
				TransportLimits tl = NetKit.Limits();
				tl.HelloTimeoutMs = 8000;
				tl.MaxPendingPerAddress = peraddress ? 2 : 16;
				tl.MaxPendingHandshakes = peraddress ? 16 : 3;
				int cap = peraddress ? 2 : 3;
				AuthorityHost host = NetKit.HostWithMap(tl);
				List<RawPeer> silent = new List<RawPeer>();
				try
				{
					for(int i = 0; i < cap; i++) silent.Add(RawPeer.Open(host.Port, tl));
					Assert.Equal(HandshakeOutcome.Busy, TryJoin(host, tl));

					// Closing the pending ones frees their places
					foreach(RawPeer s in silent) s.Dispose();
					NetKit.Wait(() => TryJoin(host, tl) == HandshakeOutcome.Ok, "a join once the pending sockets closed");
				}
				finally
				{
					foreach(RawPeer s in silent) s.Dispose();
					host.Stop();
				}
			}
		}

		[Fact]
		public void ASocketThatNeverSaysHelloIsClosed()
		{
			TransportLimits tl = NetKit.Limits();
			tl.HelloTimeoutMs = 500;
			AuthorityHost host = NetKit.HostWithMap(tl);
			RawPeer? raw = null;
			try
			{
				long at = NetClock.NowMs;
				raw = RawPeer.Open(host.Port, tl);
				Assert.True(raw.Closed(3000), "the host kept a socket that never sent its hello");
				long took = NetClock.NowMs - at;
				Assert.True(took >= 400, "closed after " + took + " ms");
			}
			finally
			{
				NetKit.Dispose(raw);
				host.Stop();
			}
		}

		[Fact]
		public void APausedClientStopsReadingAndIsDroppedByTheHostNotByItself()
		{
			TransportLimits hostlimits = NetKit.Limits();
			hostlimits.SendQueueBytes = 1 << 20;
			TransportLimits clientlimits = NetKit.Limits();
			clientlimits.SessionInboxCap = 50;
			clientlimits.ReceiveQueueBytes = 64 * 1024;
			clientlimits.DeadAfterMs = 1000;
			clientlimits.PingIntervalMs = 250;
			List<string> log = new List<string>();
			AuthorityHost host = NetKit.HostWithMap(hostlimits, log);
			ScriptPeer? a = null, p = null;
			try
			{
				a = ScriptPeer.Join(host, "a");
				p = ScriptPeer.Join(host, "paused", clientlimits);
				p.WaitFor(LinkEventKind.Snapshot);
				p.Answers.Hold = true;
				p.StartPumping();
				Random r = new Random(7);
				int n = 0;

				// The session stops taking answers at its cap, then the client's queue fills and its reader waits
				// A slow pump (Windows' 15.6 ms sleeps) also pauses the reader briefly before the cap
				long until = NetClock.NowMs + 30000;
				while(!p.Client.Channel.ReaderPaused || p.Answers.Count < clientlimits.SessionInboxCap)
				{
					Assert.True(NetClock.NowMs < until, "the paused client's reader never waited");
					a.Send(NetKit.PaddedVertices(a.Peer, n * 20 + 1, 20, 2000, r));
					n++;
					a.WaitAnswers(n);
				}
				Thread.Sleep(2 * clientlimits.DeadAfterMs + 500);
				Assert.Equal(clientlimits.SessionInboxCap, p.Answers.Count);
				Assert.True(p.Client.IsConnected, "the paused client closed itself: " + p.Client.Channel.Reason);
				Assert.False(NetKit.Logged(log, "Peer " + p.Peer + " left"), "the host dropped the client before its queue filled");

				// More traffic fills the host's queue for it
				string dropped = "Peer " + p.Peer + " left (SlowReader";
				until = NetClock.NowMs + 30000;
				while(!NetKit.Logged(log, dropped))
				{
					Assert.True(NetClock.NowMs < until, "the host never dropped the paused client");
					a.Send(NetKit.PaddedVertices(a.Peer, n * 20 + 1, 20, 2000, r));
					n++;
					a.WaitAnswers(n);
				}
				Assert.Equal(clientlimits.SessionInboxCap, p.Answers.Count);

				p.Answers.Hold = false;
				LinkEvent closed = p.WaitFor(LinkEventKind.Closed);
				Assert.NotEqual(CloseReason.Silent, closed.Reason);
				Assert.Equal(Enumerable.Range(1, p.Answers.Count).Select(x => (long)x).ToList(), Seqs(p.Answers));
			}
			finally
			{
				NetKit.Dispose(a, p);
				host.Stop();
			}
		}

		[Fact]
		public void TheServersSelfTestPasses()
		{
			List<string> lines = new List<string>();
			bool passed = NetSelfTest.RunRange(1, 3, lines.Add);
			Assert.True(passed, string.Join("\n", lines));
			Assert.Equal("self-test: 3 passed, 0 failed", lines.Last());
		}

		// A slow record check leaves a backlog queued at the host when Stop comes: every queued delta is still answered
		[Fact]
		public void StopAnswersEveryDeltaAlreadyQueued()
		{
			const int PerPeer = 300;
			AuthorityHost host = new AuthorityHost(NetKit.Code, NetKit.Limits());
			host.RecordCheckFor = limits => record => { SpinMicroseconds(1000); return null; };
			host.StartWithMap(TableKit.Start(), ImageLimits.Default, new byte[0], System.Net.IPAddress.Loopback, 0);
			List<ScriptPeer> peers = new List<ScriptPeer>();
			try
			{
				for(int i = 0; i < 3; i++) peers.Add(ScriptPeer.Join(host, "mapper " + i));
				foreach(ScriptPeer p in peers)
				{
					p.StartPumping();
					for(int k = 1; k <= PerPeer; k++)
					{
						Delta d = new Delta(p.Peer, k);
						d.Changes.Add(NetKit.NewVertex(p.Peer, k));
						Assert.True(p.Client.Send(d));
					}
				}
				NetKit.Wait(() => host.Received >= 3 * PerPeer, "every delta queued at the host");
				int answered = peers.Sum(p => p.Answers.Of<Ack>().Count);
				host.Stop();
				Assert.True(answered < 3 * PerPeer - 100, "no backlog at the stop: " + answered + " already answered");

				foreach(ScriptPeer p in peers)
				{
					LinkEvent closed = p.WaitFor(LinkEventKind.Closed);
					Assert.Equal(CloseReason.SessionEnd, closed.Reason);
					List<Ack> acks = p.Answers.Of<Ack>();
					Assert.Equal(Enumerable.Range(1, PerPeer).Select(x => (long)x).ToList(), acks.Select(x => x.Number).ToList());
					Assert.Equal(2 * PerPeer, p.Answers.Of<Broadcast>().Count);
				}
			}
			finally
			{
				foreach(ScriptPeer p in peers) p.Dispose();
				host.Stop();
			}
		}

		[Fact]
		public void StopAnswersWhatWasQueuedThenEndsEverySession()
		{
			AuthorityHost host = NetKit.HostWithMap();
			List<ScriptPeer> peers = new List<ScriptPeer>();
			List<Thread> senders = new List<Thread>();
			try
			{
				for(int i = 0; i < 3; i++) peers.Add(ScriptPeer.Join(host, "mapper " + i));
				foreach(ScriptPeer p in peers)
				{
					p.StartPumping();
					ScriptPeer me = p;
					Thread t = new Thread(() =>
					{
						for(int k = 1; k <= 2000; k++)
						{
							Delta d = new Delta(me.Peer, k);
							d.Changes.Add(NetKit.NewVertex(me.Peer, k));
							if(!me.Client.Send(d)) return;
						}
					}) { IsBackground = true };
					senders.Add(t);
					t.Start();
				}
				NetKit.Wait(() => peers.All(p => p.Answers.Count > 50), "the first answers");
				host.Stop();
				foreach(Thread t in senders) Assert.True(t.Join(10000));

				foreach(ScriptPeer p in peers)
				{
					LinkEvent closed = p.WaitFor(LinkEventKind.Closed);
					Assert.Equal(CloseReason.SessionEnd, closed.Reason);
					List<LinkEventKind> kinds;
					lock(p.Events) kinds = p.Events.Select(e => e.Kind).ToList();
					Assert.Equal(new[] { LinkEventKind.SessionEnd, LinkEventKind.Closed }, kinds.Skip(kinds.Count - 2).ToArray());

					int logged = host.Authority.Log.Count(e => e.Delta.Peer == p.Peer);
					List<Ack> acks = p.Answers.Of<Ack>();
					Assert.Equal(logged, acks.Count);
					Assert.Equal(Enumerable.Range(1, logged).Select(x => (long)x).ToList(), acks.Select(x => x.Number).ToList());
					Assert.Empty(p.Answers.Of<Reject>());
					Assert.Equal(host.Authority.Log.Count - logged, p.Answers.Of<Broadcast>().Count);
				}
			}
			finally
			{
				foreach(ScriptPeer p in peers) p.Dispose();
				host.Stop();
			}
		}
	}
}
