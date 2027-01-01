using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using System.Net;

namespace Builder.Tests
{
	// A mapper on a session link: the stand-in and session are made once the welcome names the peer number
	internal sealed class NetMapper : IDisposable
	{
		public readonly string Name;
		public readonly SessionLink Link;
		public readonly List<LinkEvent> Events = new List<LinkEvent>();
		public SyncPeer Peer = null!;
		public bool Joined;
		public int SendFailures;

		public NetMapper(string name, SessionLink link)
		{
			Name = name;
			Link = link;
		}

		public PeerSession Session { get { return Peer.Session; } }

		public void Pump()
		{
			Link.Pump(Joined ? Peer.Session : null);
			LinkEvent e;
			while(Link.TakeEvent(out e)) Events.Add(e);
		}

		public bool Has(LinkEventKind kind) { return Events.Any(e => e.Kind == kind); }

		// Fails at once on a refusal or close, so a broken link never waits out the deadline
		public LinkEvent WaitFor(LinkEventKind kind)
		{
			NetKit.Wait(() =>
			{
				Pump();
				return Has(kind) || (kind != LinkEventKind.Refused && Has(LinkEventKind.Refused)) || (kind != LinkEventKind.Closed && Has(LinkEventKind.Closed));
			}, kind + " at " + Name);
			LinkEvent? found = Events.FirstOrDefault(e => e.Kind == kind);
			Assert.True(found != null, Name + " expected " + kind + ", got " + string.Join("; ", Events));
			return found!;
		}

		// The mapper's map from scratch, or one it already holds, joined with undo following the session
		public void Join(IList<TableEntry> start, ImageLimits limits, ElementRegistry registry, long startseq)
		{
			using(Peer.Stand.Enter())
			{
				Peer.Guard = UndoSessionGuard.Join(Peer.Stand.Undo!, Peer.Map, registry, Peer.Number, start, limits, Peer, Send, Peer.Stand.Refresh, Peer, startseq);
				Peer.Session = Peer.Guard.Session;
			}
			Joined = true;
		}

		private void Send(Delta d)
		{
			if(!Link.Send(d)) SendFailures++;
		}

		// What an editor does each frame with nothing in hand
		public void Tick()
		{
			Pump();
			using(Peer.Stand.Enter()) Peer.Session.Tick(PeerActivity.Idle);
		}

		public void Dispose() { Link.Dispose(); }
	}

	// Three mappers with real sessions over a host: in this process with the first on the local link, or the
	// standalone server process with the first uploading the map
	internal sealed class NetSessionRig : IDisposable
	{
		private static readonly Type Io = typeof(UniversalMapSetIO);
		private static readonly byte[] Description = { 7 };

		public readonly List<NetMapper> Mappers = new List<NetMapper>();
		public AuthorityHost? Host;
		public ServerProcess? Server;
		private string code = NetKit.Code;
		private int port;

		public NetMapper this[int role] { get { return Mappers[role - 1]; } }

		private static SyncPeer Stand(int number) { return new SyncPeer(number, Io, true); }

		private static SessionStartResult Capture(SyncPeer p, out ImageLimits limits, out ElementRegistry registry)
		{
			using(p.Stand.Enter())
			{
				SimMaps.Grid(p.Stand, 2, 1, 3);
				limits = ImageLimits.ForFormat(p.Stand.IO);
				registry = ElementRegistry.FromMap(p.Map, p.Number);
				SessionStartResult start = SessionStart.Capture(p.Map, registry, limits);
				Assert.True(start.Ok, "the start map did not capture");
				return start;
			}
		}

		public static NetSessionRig InProcess()
		{
			NetSessionRig rig = new NetSessionRig();
			try
			{
				SyncPeer first = Stand(1);
				ImageLimits limits;
				ElementRegistry registry;
				SessionStartResult start = Capture(first, out limits, out registry);
				rig.Host = new AuthorityHost(NetKit.Code, NetKit.Limits());
				rig.Host.StartWithMap(start.Entries, limits, Description, IPAddress.Loopback, 0);
				rig.port = rig.Host.Port;

				NetMapper local = new NetMapper("the host's mapper", rig.Host.AttachLocal("host"));
				rig.Mappers.Add(local);
				Assert.Equal(RoomState.Ready, local.WaitFor(LinkEventKind.Welcome).State);
				Assert.Equal(1, local.Link.Peer);
				local.Peer = first;
				Assert.Equal(0L, local.WaitFor(LinkEventKind.Snapshot).Snapshot.LastSeq);
				local.Join(start.Entries, limits, registry, 0);

				rig.Connect("mapper two");
				rig.JoinFromSnapshot(rig[2]);
			}
			catch
			{
				rig.Dispose();
				throw;
			}
			return rig;
		}

		// The second mapper is in the room before the map is
		public static NetSessionRig AgainstServer()
		{
			NetSessionRig rig = new NetSessionRig();
			try
			{
				rig.Server = ServerProcess.Serve();
				rig.code = rig.Server.Code;
				rig.port = rig.Server.Port;
				NetMapper uploader = rig.Connect("uploader");
				NetMapper early = rig.Connect("mapper two");
				Assert.Equal(RoomState.Empty, uploader.Events.First(e => e.Kind == LinkEventKind.Welcome).State);
				Assert.Equal(RoomState.Empty, early.Events.First(e => e.Kind == LinkEventKind.Welcome).State);

				ImageLimits limits;
				ElementRegistry registry;
				SessionStartResult start = Capture(uploader.Peer, out limits, out registry);
				Assert.True(uploader.Link.Upload(start.Entries, limits, Description), "the upload was not sent");
				Assert.Equal(UploadOutcome.Accepted, uploader.WaitFor(LinkEventKind.UploadResult).Upload);
				uploader.Join(start.Entries, limits, registry, 0);
				rig.Server.WaitLine("Map uploaded by peer " + uploader.Link.Peer + ": ");

				LinkEvent snap = rig.JoinFromSnapshot(early);
				Assert.Equal(0L, snap.Snapshot.LastSeq);
			}
			catch
			{
				rig.Dispose();
				throw;
			}
			return rig;
		}

		// Connects over TCP and waits for the welcome; the stand-in takes the peer number it names
		public NetMapper Connect(string name)
		{
			NetMapper m = new NetMapper(name, CollabClient.Connect("127.0.0.1", port, code, name, NetKit.Limits()));
			Mappers.Add(m);
			LinkEvent welcome = m.WaitFor(LinkEventKind.Welcome);
			m.Peer = Stand(welcome.Peer);
			return m;
		}

		public LinkEvent JoinFromSnapshot(NetMapper m)
		{
			LinkEvent snap = m.WaitFor(LinkEventKind.Snapshot);
			SessionSnapshot s = snap.Snapshot;
			m.Join(s.Entries, s.Limits, new ElementRegistry(m.Peer.Number), s.LastSeq);
			return snap;
		}

		public IEnumerable<NetMapper> Joined { get { return Mappers.Where(m => m.Joined); } }

		// One mapper action and the edit boundary after it, which must have sent a delta (an undo sends its own)
		public void Edit(int role, string what, Action<SyncPeer> edit)
		{
			SyncPeer p = this[role].Peer;
			using(p.Stand.Enter())
			{
				int pending = p.Session.Pending.Count;
				edit(p);
				p.Stand.Refresh();
				p.Session.Flush();
				Assert.True(p.Session.Pending.Count > pending, what + " at " + this[role].Name + " sent no delta (" + p.Refused.Count + " refused here)");
			}
		}

		// Only this mapper ticks until its own deltas are answered; the others take in nothing meanwhile
		public void Answered(int role)
		{
			NetMapper m = this[role];
			NetKit.Wait(() =>
			{
				m.Tick();
				return m.Session.Pending.Count == 0;
			}, "answers at " + m.Name);
		}

		// Every joined mapper ticks until none has a delta out and all stand at one sequence. Each sender holds
		// the answer to all it sent, so the highest sequence is the authority's and the others reached it.
		public void Settle()
		{
			List<NetMapper> all = Joined.ToList();
			NetKit.Wait(() =>
			{
				foreach(NetMapper m in all) m.Tick();
				return all.All(m => m.Session.Pending.Count == 0 && m.Session.InboxCount == 0)
					&& all.Select(m => m.Session.LastSeq).Distinct().Count() == 1;
			}, "the session to settle (" + string.Join(", ", all.Select(m => m.Name + " at " + m.Session.LastSeq + " with " + m.Session.Pending.Count + " out")) + ")");
		}

		// Every mapper's map reads the same through its elements' properties, index for index
		public void AssertConverged()
		{
			List<NetMapper> all = Joined.ToList();
			NetMapper first = all[0];
			PublicState a = PublicState.Read(first.Peer.Map, first.Session.Registry);
			Assert.True(a.Faults.Count == 0, string.Join("\n", a.Faults));
			foreach(NetMapper m in all)
			{
				PublicState b = PublicState.Read(m.Peer.Map, m.Session.Registry);
				Assert.True(b.Faults.Count == 0, string.Join("\n", b.Faults));
				List<string> differences = PublicState.Compare(a, first.Name, b, m.Name,
					key => PublicState.TextOf(first.Session.Registry.Find(key.Type, key.Id), first.Session.Registry),
					key => PublicState.TextOf(m.Session.Registry.Find(key.Type, key.Id), m.Session.Registry));
				Assert.True(differences.Count == 0, string.Join("\n", differences));
				Assert.Empty(m.Session.Pending);
				Assert.Equal(first.Session.LastSeq, m.Session.LastSeq);
				Assert.Equal(0, m.SendFailures);
				Assert.True(m.Link.IsConnected, m.Name + " lost its link: " + string.Join("; ", m.Events));
			}
			if(Host != null) Assert.Equal(Host.LastSeq, first.Session.LastSeq);
		}

		// The host stops: every mapper is told the session ended
		public void Stop()
		{
			if(Host != null) Host.Stop();
			if(Server != null)
			{
				Server.Type("quit");
				Assert.Equal(0, Server.WaitExit());
			}
			foreach(NetMapper m in Mappers) m.WaitFor(LinkEventKind.SessionEnd);
		}

		public void Dispose()
		{
			foreach(NetMapper m in Mappers) NetKit.Dispose(m);
			NetKit.Dispose(Host, Server);
		}
	}

	// Convergence over real sockets: a fixed script of edits, clashes and an undo, run against both hosts
	[Collection("GeneralStatics")]
	public class CollabNetSessionTests
	{
		private static List<DrawnVertex> Points(params double[] xy)
		{
			List<DrawnVertex> points = new List<DrawnVertex>();
			for(int i = 0; i < xy.Length; i += 2)
				points.Add(new DrawnVertex { pos = new Vector2D(xy[i], xy[i + 1]), stitch = true, stitchline = true });
			return points;
		}

		private static Vertex VertexAt(SyncPeer p, double x, double y)
		{
			return p.Map.Vertices.Single(v => v.Position == new Vector2D(x, y));
		}

		[Fact]
		public void ThreeMappersConvergeWithTheHostInProcess()
		{
			using(NetSessionRig rig = NetSessionRig.InProcess()) Script(rig);
		}

		[Fact]
		public void ThreeMappersConvergeThroughTheServerProcess()
		{
			using(NetSessionRig rig = NetSessionRig.AgainstServer()) Script(rig);
		}

		private static void Script(NetSessionRig rig)
		{
			SyncPeer one = rig[1].Peer, two = rig[2].Peer;
			long[] rooms = one.Map.Sectors.Select(s => one.IdOf(s)).ToArray();
			long thing = one.IdOf(one.Map.Things.First());
			long corner = one.IdOf(VertexAt(one, 0, 0));
			Assert.Equal(2, rooms.Length);

			// Two mappers edit before the third joins: a room drawn inside the east cell, and a turned thing
			rig.Edit(2, "the drawn room", p => Assert.True(Tools.DrawLines(Points(160, 32, 224, 32, 224, 96, 160, 96, 160, 32))));
			rig.Edit(1, "the turned thing", p => p.Find<Thing>(thing).Rotate(90));
			rig.Settle();
			long before = rig[1].Session.LastSeq;
			Assert.Equal(2L, before);

			// The late joiner's snapshot stands at the sequence so far, and the next edits follow it
			rig.Connect("late mapper");
			LinkEvent snap = rig.JoinFromSnapshot(rig[3]);
			Assert.Equal(before, snap.Snapshot.LastSeq);
			SyncPeer three = rig[3].Peer;
			rig.Settle();
			rig.AssertConverged();
			Assert.Equal(3, three.Map.Sectors.Count);
			Assert.Equal(90, three.Find<Thing>(thing).AngleDoom);

			// Same element: the second mapper's floor is accepted before the third, who has not taken it in, writes its own
			rig.Edit(2, "the winning floor", p => p.Find<Sector>(rooms[0]).FloorHeight = 24);
			rig.Answered(2);
			rig.Edit(3, "the stale floor", p => p.Find<Sector>(rooms[0]).FloorHeight = 40);
			rig.Settle();
			RefusedEdit floor = Assert.Single(three.Refused);
			Assert.Equal(RefusalCause.Rejected, floor.Cause);
			Clash same = Assert.Single(floor.Clashes);
			Assert.Equal(ClashRule.PreviousHash, same.Rule);
			Assert.Equal(two.Number, same.WriterPeer);
			foreach(NetMapper m in rig.Mappers) Assert.Equal(24, m.Peer.Find<Sector>(rooms[0]).FloorHeight);

			// Read set: a line made by hand on a corner the first mapper moved, before the second took the move in
			rig.Edit(1, "the corner move", p => p.Find<Vertex>(corner).Move(new Vector2D(-16, -16)));
			rig.Answered(1);
			int lines = two.Map.Linedefs.Count;
			rig.Edit(2, "the line on the corner", p => p.Map.CreateLinedef(VertexAt(p, 0, 0), VertexAt(p, 128, 128)));
			rig.Settle();
			RefusedEdit line = Assert.Single(two.Refused);
			Assert.Equal(RefusalCause.Rejected, line.Cause);
			Clash read = line.Clashes.Single(c => c.Type == RecordType.Vertex && c.Id == corner);
			Assert.Equal(ClashRule.ReadSet, read.Rule);
			Assert.Equal(one.Number, read.WriterPeer);
			foreach(NetMapper m in rig.Mappers)
			{
				Assert.Equal(new Vector2D(-16, -16), m.Peer.Find<Vertex>(corner).Position);
				Assert.Equal(lines, m.Peer.Map.Linedefs.Count);
			}

			// The late joiner raises a ceiling in an undo level, then undoes it; both reach everyone
			int ceiling = three.Find<Sector>(rooms[1]).CeilHeight;
			rig.Edit(3, "the raised ceiling", p =>
			{
				p.Stand.Undo!.CreateUndo("Raise ceiling");
				p.Find<Sector>(rooms[1]).CeilHeight = ceiling + 64;
			});
			rig.Settle();
			foreach(NetMapper m in rig.Mappers) Assert.Equal(ceiling + 64, m.Peer.Find<Sector>(rooms[1]).CeilHeight);
			rig.Edit(3, "the undo", p => p.Stand.Undo!.PerformUndo());
			rig.Settle();
			Assert.Empty(three.Refusals);
			foreach(NetMapper m in rig.Mappers) Assert.Equal(ceiling, m.Peer.Find<Sector>(rooms[1]).CeilHeight);

			rig.AssertConverged();
			Assert.Empty(one.Refused);
			Assert.Single(two.Refused);
			Assert.Single(three.Refused);
			Assert.Equal(before + 4, rig[1].Session.LastSeq);
			rig.Stop();
		}
	}
}
