using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;

namespace Builder.Tests
{
	// One simulated mapper: a stand-in map, its session and what the session reported
	internal sealed class SyncPeer : ISessionSink
	{
		public readonly int Number;
		public readonly SimStandIn Stand;
		public PeerSession Session = null!;
		public readonly List<RefusedEdit> Refused = new List<RefusedEdit>();
		public readonly List<ElementKey> AuditFinds = new List<ElementKey>();
		public readonly List<Delta> Outbox = new List<Delta>();

		public SyncPeer(int number, Type io)
		{
			Number = number;
			Stand = new SimStandIn(io);
		}

		public MapSet Map { get { return Stand.Map; } }
		public void EditRefused(RefusedEdit refused) { Refused.Add(refused); }
		public void AuditFound(RecordType type, long id) { AuditFinds.Add(new ElementKey(type, id)); }

		public T Find<T>(long id) where T : MapElement { return Session.Registry.Find<T>(id); }

		public long IdOf(MapElement e)
		{
			long id;
			Assert.True(Session.Registry.TryGetId(e, out id), "element has no ID");
			return id;
		}
	}

	// Scripted sessions: the test decides when each peer flushes, when the authority sees a delta and when a peer drains
	internal sealed class SyncRig
	{
		public readonly List<SyncPeer> Peers = new List<SyncPeer>();
		public readonly Authority Authority;
		public readonly ImageLimits Limits;
		public readonly SessionStartResult Start;

		public SyncRig(int peers, Type? io = null, Action<SimStandIn>? build = null)
		{
			io = io ?? typeof(UniversalMapSetIO);
			SyncPeer host = new SyncPeer(1, io);
			Peers.Add(host);
			ElementRegistry hostregistry;
			using(host.Stand.Enter())
			{
				if(build != null) build(host.Stand); else SimMaps.Grid(host.Stand, 2, 1, 3);
				Limits = ImageLimits.ForFormat(host.Stand.IO);
				hostregistry = ElementRegistry.FromMap(host.Map, 1);
				Start = SessionStart.Capture(host.Map, hostregistry, Limits);
			}
			Authority = new Authority(Start.Entries, Limits);
			Authority.RecordCheck = Authority.ParseCheck(Limits);
			if(!Start.Ok) return;

			Join(host, hostregistry);
			for(int n = 2; n <= peers; n++)
			{
				SyncPeer p = new SyncPeer(n, io);
				Peers.Add(p);
				Join(p, new ElementRegistry(n));
			}
		}

		private void Join(SyncPeer p, ElementRegistry registry)
		{
			using(p.Stand.Enter())
				p.Session = new PeerSession(p.Map, registry, p.Number, Start.Entries, Limits, p, d => p.Outbox.Add(d), p.Stand.Refresh);
		}

		public SyncPeer this[int number] { get { return Peers[number - 1]; } }

		// One mapper action on the peer's map, with the refresh an editor runs after it
		public void Edit(int peer, Action<MapSet> edit)
		{
			SyncPeer p = this[peer];
			using(p.Stand.Enter())
			{
				edit(p.Map);
				p.Stand.Refresh();
			}
		}

		public Delta? Flush(int peer)
		{
			SyncPeer p = this[peer];
			using(p.Stand.Enter()) return p.Session.Flush();
		}

		// The authority handles everything the peer has sent; answers wait in each peer's inbox
		public void Submit(int peer)
		{
			SyncPeer sender = this[peer];
			foreach(Delta d in sender.Outbox)
			{
				SubmitResult r = Authority.Submit(d.Copy());
				sender.Session.Receive(r.ToSender.Copy());
				if(r.ToOthers == null) continue;
				foreach(SyncPeer other in Peers)
					if(other != sender) other.Session.Receive(r.ToOthers.Copy());
			}
			sender.Outbox.Clear();
		}

		public void Drain(int peer)
		{
			SyncPeer p = this[peer];
			using(p.Stand.Enter()) p.Session.Drain();
		}

		// Everyone flushes, the authority answers and everyone drains, until nothing moves
		public void Settle()
		{
			for(int round = 0; round < 20; round++)
			{
				bool moved = false;
				foreach(SyncPeer p in Peers)
				{
					using(p.Stand.Enter()) p.Session.Flush();
					moved |= p.Outbox.Count > 0;
					Submit(p.Number);
				}
				foreach(SyncPeer p in Peers)
				{
					moved |= p.Session.InboxCount > 0;
					Drain(p.Number);
				}
				if(!moved) return;
			}
			Assert.Fail("the session did not settle");
		}

		// Every element's ID, index and record hash, one line each
		public static string Shape(SyncPeer p)
		{
			List<string> lines = new List<string>();
			ImageWriter w = new ImageWriter();
			Action<MapElement> add = delegate(MapElement e)
			{
				LiveRecord.Write(e, p.Session.Registry, w);
				byte[] record = w.ToArray();
				lines.Add(new ElementKey(ElementRegistry.RecordTypeOf(e.ElementType), p.IdOf(e)) + " #" + e.Index + " " + Hash128.Of(record));
			};
			foreach(Vertex v in p.Map.Vertices) add(v);
			foreach(Linedef l in p.Map.Linedefs) add(l);
			foreach(Sidedef sd in p.Map.Sidedefs) add(sd);
			foreach(Sector s in p.Map.Sectors) add(s);
			foreach(Thing t in p.Map.Things) add(t);
			return string.Join("\n", lines);
		}

		public void AssertConverged()
		{
			string first = Shape(Peers[0]);
			foreach(SyncPeer p in Peers)
			{
				Assert.Equal(first, Shape(p));
				Assert.Empty(p.Session.Pending);
				Assert.Equal(Authority.LastSeq, p.Session.LastSeq);
			}
		}
	}

	// Scripted cases for the peer session, no randomness
	[Collection("GeneralStatics")]
	public class CollabSyncTests
	{
		private static List<DrawnVertex> Points(params double[] xy)
		{
			List<DrawnVertex> points = new List<DrawnVertex>();
			for(int i = 0; i < xy.Length; i += 2)
				points.Add(new DrawnVertex { pos = new Vector2D(xy[i], xy[i + 1]), stitch = true, stitchline = true });
			return points;
		}

		[Fact]
		public void JoiningFromTheSnapshotGivesTheHostsMap()
		{
			SyncRig rig = new SyncRig(3);
			Assert.True(rig.Start.Ok);
			Assert.Equal(6, rig[3].Map.Vertices.Count);
			Assert.Equal(8, rig[3].Map.Sidedefs.Count);
			rig.AssertConverged();
			foreach(SyncPeer p in rig.Peers) Assert.Equal(0, p.Session.Taps.Count);
		}

		[Fact]
		public void APropertyChangeReachesEveryPeer()
		{
			SyncRig rig = new SyncRig(3);
			Sector s = rig[2].Map.Sectors.First();
			long id = rig[2].IdOf(s);
			rig.Edit(2, map => s.FloorHeight = 24);
			Delta? sent = rig.Flush(2);
			Assert.NotNull(sent);
			Assert.Equal(ChangeKind.Change, sent!.Changes.Single().Kind);
			rig.Settle();
			Assert.Equal(24, rig[1].Find<Sector>(id).FloorHeight);
			Assert.Equal(24, rig[3].Find<Sector>(id).FloorHeight);
			rig.AssertConverged();
			Assert.Equal(1L, rig.Authority.LastSeq);
		}

		[Fact]
		public void TwoPeersChangeOneSectorAndTheLaterIsRejectedAndReported()
		{
			SyncRig rig = new SyncRig(3);
			long id = rig[1].IdOf(rig[1].Map.Sectors.First());
			rig.Edit(2, map => rig[2].Find<Sector>(id).FloorHeight = 24);
			rig.Edit(3, map => rig[3].Find<Sector>(id).FloorHeight = 40);
			rig.Flush(2);
			rig.Flush(3);
			rig.Submit(2);
			rig.Submit(3);
			rig.Settle();

			Assert.Equal(24, rig[3].Find<Sector>(id).FloorHeight);
			RefusedEdit refused = rig[3].Refused.Single();
			Assert.Equal(RefusalCause.Rejected, refused.Cause);
			Assert.Equal(ClashRule.PreviousHash, refused.Clashes.Single().Rule);
			Assert.Equal(2, refused.Clashes.Single().WriterPeer);
			Assert.Empty(rig[2].Refused);
			rig.AssertConverged();
		}

		[Fact]
		public void ADrawnRoomReachesEveryPeerWithTheSameIndices()
		{
			SyncRig rig = new SyncRig(3);
			rig.Edit(2, map => Assert.True(Tools.DrawLines(Points(32, 32, 96, 32, 96, 96, 32, 96, 32, 32))));
			rig.Settle();
			Assert.Equal(3, rig[1].Map.Sectors.Count);
			Assert.Equal(16, rig[3].Map.Sidedefs.Count);
			rig.AssertConverged();
			foreach(SyncPeer p in rig.Peers) Assert.Empty(p.Refused);
		}

		[Fact]
		public void ADeletedLineLeavesEveryPeer()
		{
			SyncRig rig = new SyncRig(2);
			Linedef shared = rig[1].Map.Linedefs.First(l => l.Back != null);
			long id = rig[1].IdOf(shared);
			rig.Edit(1, map => shared.Dispose());
			rig.Settle();
			Assert.Null(rig[2].Find<Linedef>(id));
			Assert.Equal(6, rig[2].Map.Linedefs.Count);
			Assert.Equal(6, rig[2].Map.Sidedefs.Count);
			rig.AssertConverged();
		}
	}
}
