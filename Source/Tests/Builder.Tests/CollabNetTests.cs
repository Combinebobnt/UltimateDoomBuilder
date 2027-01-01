using CodeImp.DoomBuilder.Collab;
using CloseReason = CodeImp.DoomBuilder.Collab.CloseReason;

namespace Builder.Tests
{
	// One authority host and scripted peers through real loopback sockets and the full cipher
	public partial class CollabNetTests
	{
		private static List<long> Seqs(AnswerLog log)
		{
			List<long> seqs = new List<long>();
			lock(log.All)
			{
				foreach(Answer a in log.All)
				{
					if(a is Ack) seqs.Add(((Ack)a).Seq);
					else if(a is Broadcast) seqs.Add(((Broadcast)a).Seq);
				}
			}
			return seqs;
		}

		[Fact]
		public void EveryPeerReceivesEverySequenceOnceInOrder()
		{
			AuthorityHost host = NetKit.HostWithMap();
			List<ScriptPeer> peers = new List<ScriptPeer>();
			try
			{
				for(int i = 0; i < 3; i++) peers.Add(ScriptPeer.Join(host, "mapper " + i));
				foreach(ScriptPeer p in peers) p.StartPumping();
				const int each = 200;
				List<Thread> senders = new List<Thread>();
				foreach(ScriptPeer p in peers)
				{
					ScriptPeer me = p;
					Thread t = new Thread(() => { for(int n = 1; n <= each; n++) me.Send(NetKit.NewVertex(me.Peer, n, n, me.Peer)); });
					senders.Add(t);
					t.Start();
				}
				foreach(Thread t in senders) Assert.True(t.Join(10000));
				foreach(ScriptPeer p in peers) p.WaitAnswers(3 * each);

				List<long> expect = Enumerable.Range(1, 3 * each).Select(x => (long)x).ToList();
				foreach(ScriptPeer p in peers)
				{
					Assert.Equal(expect, Seqs(p.Answers));
					Assert.Equal(Enumerable.Range(1, each).Select(x => (long)x).ToList(), p.Answers.Of<Ack>().Select(a => a.Number).ToList());
					Assert.Empty(p.Answers.Of<Reject>());
				}
			}
			finally
			{
				foreach(ScriptPeer p in peers) p.Dispose();
				host.Stop();
			}
		}

		[Fact]
		public void TwoChangesFromOneHashGetOneAckAndOneReject()
		{
			AuthorityHost host = NetKit.HostWithMap();
			ScriptPeer? a = null, b = null, c = null;
			try
			{
				a = ScriptPeer.Join(host, "a");
				b = ScriptPeer.Join(host, "b");
				c = ScriptPeer.Join(host, "c");
				ImageTable t = TableKit.Table();
				a.Send(TableKit.Modify(t, TableKit.Vertex(TableKit.V1, 10, 10)));
				b.Send(TableKit.Modify(t, TableKit.Vertex(TableKit.V1, 20, 20)));
				// The loser may see the winner's broadcast before its own reject
				ScriptPeer pa = a, pb = b;
				NetKit.Wait(() =>
				{
					pa.Pump();
					pb.Pump();
					return pa.Answers.Of<Ack>().Count + pa.Answers.Of<Reject>().Count + pb.Answers.Of<Ack>().Count + pb.Answers.Of<Reject>().Count == 2;
				}, "both senders' answers");
				c.WaitAnswers(1);

				List<Ack> acks = a.Answers.Of<Ack>().Concat(b.Answers.Of<Ack>()).ToList();
				List<Reject> rejects = a.Answers.Of<Reject>().Concat(b.Answers.Of<Reject>()).ToList();
				Assert.Single(acks);
				Assert.Single(rejects);
				int winner = a.Answers.Of<Ack>().Count == 1 ? a.Peer : b.Peer;
				Clash clash = rejects[0].Clashes.Single();
				Assert.Equal(TableKit.V1, clash.Id);
				Assert.Equal(winner, clash.WriterPeer);

				Thread.Sleep(100);
				c.Pump();
				Broadcast only = c.Answers.Of<Broadcast>().Single();
				Assert.Equal(winner, only.Delta.Peer);
			}
			finally
			{
				NetKit.Dispose(a, b, c);
				host.Stop();
			}
		}

		[Fact]
		public void ABadRecordIsRejectedAndNeverBroadcast()
		{
			AuthorityHost host = NetKit.HostWithMap();
			ScriptPeer? a = null, b = null;
			try
			{
				a = ScriptPeer.Join(host, "a");
				b = ScriptPeer.Join(host, "b");
				ImageTable t = TableKit.Table();
				a.Send(TableKit.Modify(t, TableKit.Vertex(TableKit.V3, double.NaN, 0)));
				a.WaitAnswers(1);
				Assert.Equal(ClashRule.Record, a.Answers.Of<Reject>().Single().Clashes.Single().Rule);

				a.Send(NetKit.NewVertex(a.Peer, 1));
				b.WaitAnswers(1);
				Assert.Equal(1L, b.Answers.Of<Broadcast>().Single().Seq);
			}
			finally
			{
				NetKit.Dispose(a, b);
				host.Stop();
			}
		}

		[Fact]
		public void ALargeStaleDeltaGetsItsRejectAndStaysConnected()
		{
			AuthorityHost host = NetKit.HostWithMap();
			ScriptPeer? a = null;
			try
			{
				a = ScriptPeer.Join(host, "a");
				const int n = 10000;
				Change[] removes = new Change[n];
				for(int i = 0; i < n; i++) removes[i] = Change.Remove(RecordType.Vertex, ElementId.Make(0, 1000 + i), new Hash128(1, 2));
				a.Send(removes);
				a.WaitAnswers(1);
				Assert.Equal(n, a.Answers.Of<Reject>().Single().Clashes.Length);
				a.Send(NetKit.NewVertex(a.Peer, 1));
				a.WaitAnswers(2);
				Assert.Single(a.Answers.Of<Ack>());
			}
			finally
			{
				NetKit.Dispose(a);
				host.Stop();
			}
		}

		[Fact]
		public void ADeltaInAnotherPeersNameClosesOnlyItsSender()
		{
			AuthorityHost host = NetKit.HostWithMap();
			ScriptPeer? a = null, b = null, c = null;
			try
			{
				a = ScriptPeer.Join(host, "a");
				b = ScriptPeer.Join(host, "b");
				c = ScriptPeer.Join(host, "c");
				Delta spoof = new Delta(b.Peer, 1);
				spoof.Changes.Add(NetKit.NewVertex(b.Peer, 1));
				Assert.True(a.Client.Send(spoof));
				Assert.Equal(CloseReason.ProtocolError, a.WaitFor(LinkEventKind.Closed).Reason);

				b.Send(NetKit.NewVertex(b.Peer, 2));
				c.WaitAnswers(1);
				Assert.Equal(b.Peer, c.Answers.Of<Broadcast>().Single().Delta.Peer);
			}
			finally
			{
				NetKit.Dispose(a, b, c);
				host.Stop();
			}
		}

		[Fact]
		public void TheFirstUploadStartsTheRoomAndASecondIsRefused()
		{
			List<string> log = new List<string>();
			AuthorityHost host = NetKit.HostEmpty(null, log);
			ScriptPeer? early = null, uploader = null, late = null;
			try
			{
				early = ScriptPeer.Join(host, "early");
				Assert.Equal(RoomState.Empty, early.First(LinkEventKind.Welcome)!.State);
				uploader = ScriptPeer.Join(host, "uploader");
				Assert.True(uploader.Client.Upload(TableKit.Start(), ImageLimits.Default, new byte[] { 1, 2 }));
				LinkEvent result = uploader.WaitFor(LinkEventKind.UploadResult);
				Assert.Equal(UploadOutcome.Accepted, result.Upload);
				Assert.True(host.IsReady);

				SessionSnapshot snap = early.WaitFor(LinkEventKind.Snapshot).Snapshot;
				Assert.Equal(0L, snap.LastSeq);
				Assert.Equal(TableKit.Start().Count, snap.Entries.Count);
				Assert.Equal("1,2", string.Join(",", snap.Description));
				Assert.False(uploader.Has(LinkEventKind.Snapshot));

				late = ScriptPeer.Join(host, "late");
				Assert.Equal(RoomState.Ready, late.First(LinkEventKind.Welcome)!.State);
				late.WaitFor(LinkEventKind.Snapshot);
				Assert.True(late.Client.Upload(TableKit.Start(), ImageLimits.Default, null));
				Assert.Equal(UploadOutcome.AlreadyUploaded, late.WaitFor(LinkEventKind.UploadResult).Upload);
				Assert.True(NetKit.Logged(log, "Map uploaded by peer " + uploader.Peer + ": 3 vertices"));
			}
			finally
			{
				NetKit.Dispose(early, uploader, late);
				host.Stop();
			}
		}

		[Fact]
		public void AnInvalidUploadLeavesTheRoomEmpty()
		{
			AuthorityHost host = NetKit.HostEmpty();
			RawPeer? raw = null;
			try
			{
				raw = RawPeer.Join(host.Port);
				Assert.Equal(RoomState.Empty, raw.Hs!.Welcome.State);
				List<WireEntry> good = TableKit.Start().Select(e => new WireEntry { Record = e.Record, Key = e.Key }).ToList();

				List<List<WireEntry>> bad = new List<List<WireEntry>>();
				bad.Add(good.Where(e => TableEntry.FromRecord(e.Record, e.Key, 0, 0).ElementKey.Equals(new ElementKey(RecordType.Vertex, TableKit.V2)) == false).ToList());
				bad.Add(good.Concat(new[] { good[0] }).ToList());
				bad.Add(good.Concat(new[] { new WireEntry { Record = new byte[] { 1, 2, 3 } } }).ToList());
				long foreign = ElementId.Make(1, 5);
				bad.Add(good.Concat(new[] { new WireEntry { Record = TableKit.Vertex(foreign, 1, 1) } }).ToList());

				uint id = 1;
				foreach(List<WireEntry> entries in bad)
				{
					raw.Send(new MapMessage { Limits = ImageLimits.Default, Description = new byte[0], Entries = entries }, id++);
					UploadResultMessage r = (UploadResultMessage)raw.Read()!;
					Assert.Equal(UploadOutcome.Invalid, r.Outcome);
					Assert.False(host.IsReady);
				}
				raw.Send(new MapMessage { Limits = ImageLimits.Default, Description = new byte[0], Entries = good }, id++);
				Assert.Equal(UploadOutcome.Accepted, ((UploadResultMessage)raw.Read()!).Outcome);
			}
			finally
			{
				NetKit.Dispose(raw);
				host.Stop();
			}
		}

		[Fact]
		public void ALateJoinerStartsFromASnapshotAndConverges()
		{
			AuthorityHost host = NetKit.HostWithMap();
			ScriptPeer? a = null, late = null;
			try
			{
				a = ScriptPeer.Join(host, "a");
				for(int n = 1; n <= 50; n++) a.Send(NetKit.NewVertex(a.Peer, n, n, 0));
				a.WaitAnswers(50);
				late = ScriptPeer.Join(host, "late");
				SessionSnapshot snap = late.WaitFor(LinkEventKind.Snapshot).Snapshot;
				Assert.Equal(50L, snap.LastSeq);
				for(int n = 51; n <= 60; n++) a.Send(NetKit.NewVertex(a.Peer, n, n, 0));
				late.WaitAnswers(10);
				Assert.Equal(Enumerable.Range(51, 10).Select(x => (long)x).ToList(), Seqs(late.Answers));
				ImageTable mine = NetKit.Replay(snap.Entries, late.Answers.Of<Broadcast>());
				host.Stop();
				Assert.Equal(TableKit.Dump(host.Authority.Table), TableKit.Dump(mine));
			}
			finally
			{
				NetKit.Dispose(a, late);
				host.Stop();
			}
		}

		private static void Malformed(byte[] plain) { Misbehave(raw => raw.SendPlain(plain)); }

		// The raw peer's misbehaviour closes it alone, and the host never allocates past one sealed frame
		private static void Misbehave(Action<RawPeer> act)
		{
			AuthorityHost host = NetKit.HostWithMap();
			ScriptPeer? b = null, c = null;
			RawPeer? raw = null;
			try
			{
				b = ScriptPeer.Join(host, "b");
				c = ScriptPeer.Join(host, "c");
				raw = RawPeer.Join(host.Port);
				act(raw);
				List<NetMessage> seen = raw.ReadToClose();
				Assert.True(seen.Any(m => m.Type == MessageType.ProtocolError), "no ProtocolError before the close: " + string.Join(",", seen.Select(m => m.Type)));
				b.Send(NetKit.NewVertex(b.Peer, 1));
				c.WaitAnswers(1);
				b.WaitAnswers(1);
				Assert.True(host.Buffers.Largest <= host.Limits.MaxSealedBody, "the host allocated " + host.Buffers.Largest + " bytes");
			}
			finally
			{
				NetKit.Dispose(b, c, raw);
				host.Stop();
			}
		}

		private static byte[] DeltaPlain(int peer)
		{
			Delta d = new Delta(peer, 1);
			d.Changes.Add(NetKit.NewVertex(peer, 1));
			return Handshake.Plain(new DeltaMessage(d));
		}

		[Fact]
		public void MalformedMessagesCloseOnlyTheirSender()
		{
			// Raw peers join after b and c, so the raw one is peer 3
			byte[] whole = DeltaPlain(3);
			Malformed(whole.Take(whole.Length - 1).ToArray());
			Malformed(RawPeer.Plain((MessageType)50));
			Malformed(RawPeer.Plain((MessageType)64));
			byte[] badkind = DeltaPlain(3);
			badkind[16] = 9;
			Malformed(badkind);
			Malformed(whole.Concat(new byte[] { 0 }).ToArray());
		}

		[Fact]
		public void AWrongCodeIsRefusedInTheClearAndTheRightOneStillJoins()
		{
			AuthorityHost host = NetKit.HostWithMap();
			ScriptPeer? wrong = null, right = null;
			RawPeer? raw = null;
			try
			{
				wrong = ScriptPeer.Connect(host.Port, "wrong", null, NetKit.OtherCode);
				LinkEvent e = wrong.WaitFor(LinkEventKind.Refused);
				Assert.Equal(HandshakeOutcome.WrongCode, e.Outcome);

				raw = RawPeer.Open(host.Port);
				HandshakeResult r = Handshake.Client(raw.Socket, NetKit.OtherCode, "raw", raw.Limits, raw.Buffers);
				Assert.Equal(HandshakeOutcome.WrongCode, r.Outcome);

				right = ScriptPeer.Join(host, "right");
				Assert.True(right.Peer >= 1);
			}
			finally
			{
				NetKit.Dispose(wrong, right, raw);
				host.Stop();
			}
		}

		[Fact]
		public void TheLocalLinkGoesThroughTheSameAuthority()
		{
			AuthorityHost host = NetKit.HostWithMap();
			LocalLink? local = null;
			ScriptPeer? remote = null;
			try
			{
				local = host.AttachLocal("host mapper");
				AnswerLog mine = new AnswerLog();
				NetKit.Wait(() => { local.Pump(mine); LinkEvent ev; while(local.TakeEvent(out ev)) if(ev.Kind == LinkEventKind.Snapshot) return true; return false; }, "the local snapshot");
				remote = ScriptPeer.Join(host, "remote");

				Delta d = new Delta(local.Peer, 1);
				d.Changes.Add(NetKit.NewVertex(local.Peer, 1));
				Assert.True(local.Send(d));
				NetKit.Wait(() => { local.Pump(mine); return mine.Count == 1; }, "the local ack");
				Assert.IsType<Ack>(mine.All[0]);
				remote.WaitAnswers(1);
				Assert.Equal(local.Peer, remote.Answers.Of<Broadcast>().Single().Delta.Peer);

				long started = NetClock.NowMs;
				host.Stop();
				Assert.True(NetClock.NowMs - started < 4000, "Stop waited on the local link");
			}
			finally
			{
				NetKit.Dispose(local, remote);
				host.Stop();
			}
		}
	}
}
