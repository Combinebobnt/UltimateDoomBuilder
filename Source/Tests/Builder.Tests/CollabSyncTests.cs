using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Types;

namespace Builder.Tests
{
	// One simulated mapper: a stand-in map, its session and what the session reported
	internal sealed class SyncPeer : ISessionSink, IUndoSessionSink
	{
		public readonly int Number;
		public readonly SimStandIn Stand;
		public PeerSession Session = null!;
		public readonly List<RefusedEdit> Refused = new List<RefusedEdit>();
		public readonly List<ElementKey> AuditFinds = new List<ElementKey>();
		public readonly List<Delta> Outbox = new List<Delta>();

		// Set when the peer has a working undo manager
		public UndoSessionGuard? Guard;
		public readonly List<UndoRefusal> Refusals = new List<UndoRefusal>();
		public readonly List<LevelNotice> Notices = new List<LevelNotice>();

		public SyncPeer(int number, Type io, bool undo = false)
		{
			Number = number;
			Stand = new SimStandIn(io, undo);
		}

		public MapSet Map { get { return Stand.Map; } }
		public void EditRefused(RefusedEdit refused) { Refused.Add(refused); }
		public void AuditFound(RecordType type, long id) { AuditFinds.Add(new ElementKey(type, id)); }
		public void UndoRefused(UndoRefusal refusal) { Refusals.Add(refusal); }
		public void LevelsLeft(LevelNotice notice) { Notices.Add(notice); }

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

		// With undo every peer has a real undo manager whose history follows the session
		public SyncRig(int peers, Type? io = null, Action<SimStandIn>? build = null, bool undo = false)
		{
			io = io ?? typeof(UniversalMapSetIO);
			SyncPeer host = new SyncPeer(1, io, undo);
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
				SyncPeer p = new SyncPeer(n, io, undo);
				Peers.Add(p);
				Join(p, new ElementRegistry(n));
			}
		}

		private void Join(SyncPeer p, ElementRegistry registry)
		{
			using(p.Stand.Enter())
			{
				if(p.Stand.Undo != null)
				{
					p.Guard = UndoSessionGuard.Join(p.Stand.Undo, p.Map, registry, p.Number, Start.Entries, Limits, p, d => p.Outbox.Add(d), p.Stand.Refresh, p);
					p.Session = p.Guard.Session;
				}
				else
				{
					p.Session = new PeerSession(p.Map, registry, p.Number, Start.Entries, Limits, p, d => p.Outbox.Add(d), p.Stand.Refresh);
				}
			}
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

		// Every peer's map reads the same through its elements' properties, index for index, and nothing is unanswered
		public void AssertConverged()
		{
			SyncPeer first = Peers[0];
			PublicState a = PublicState.Read(first.Map, first.Session.Registry);
			Assert.True(a.Faults.Count == 0, string.Join("\n", a.Faults));
			foreach(SyncPeer p in Peers)
			{
				PublicState b = PublicState.Read(p.Map, p.Session.Registry);
				Assert.True(b.Faults.Count == 0, string.Join("\n", b.Faults));
				List<string> differences = PublicState.Compare(a, "peer 1", b, "peer " + p.Number,
					key => PublicState.TextOf(first.Session.Registry.Find(key.Type, key.Id), first.Session.Registry),
					key => PublicState.TextOf(p.Session.Registry.Find(key.Type, key.Id), p.Session.Registry));
				Assert.True(differences.Count == 0, string.Join("\n", differences));
				Assert.Empty(p.Session.Pending);
				Assert.Equal(Authority.LastSeq, p.Session.LastSeq);
			}
		}

		public T At<T>(int peer, T other) where T : MapElement
		{
			// The same element at another peer
			foreach(SyncPeer p in Peers)
			{
				long id;
				if(p.Session.Registry.TryGetId(other, out id)) return this[peer].Find<T>(id);
			}
			throw new InvalidOperationException("element has no ID at any peer");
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

		private static Vertex VertexAt(SyncPeer p, double x, double y)
		{
			return p.Map.Vertices.Single(v => v.Position == new Vector2D(x, y));
		}

		private static Linedef SharedWall(SyncPeer p)
		{
			return p.Map.Linedefs.Single(l => l.Back != null);
		}

		// The draw tool replaces the vertices it starts from with its own, so its delta removes the moved vertex;
		// a line made by hand stands on the vertex as it is and names it in the read set
		[Theory]
		[InlineData(true, true)]
		[InlineData(true, false)]
		[InlineData(false, true)]
		[InlineData(false, false)]
		public void ALineDrawnFromAVertexAnotherPeerMovedIsRejected(bool tool, bool movefirst)
		{
			SyncRig rig = new SyncRig(3);
			long corner = rig[1].IdOf(VertexAt(rig[1], 0, 0));
			rig.Edit(1, map => rig[1].Find<Vertex>(corner).Move(new Vector2D(-16, -16)));
			if(tool) rig.Edit(2, map => Assert.True(Tools.DrawLines(Points(0, 0, 128, 128))));
			else rig.Edit(2, map => map.CreateLinedef(VertexAt(rig[2], 0, 0), VertexAt(rig[2], 128, 128)));
			Delta? drawn = rig.Flush(2);
			if(tool) Assert.Contains(drawn!.Changes, c => c.Kind == ChangeKind.Remove && c.Key.Equals(new ElementKey(RecordType.Vertex, corner)));
			else Assert.Contains(drawn!.Reads, r => r.Type == RecordType.Vertex && r.Id == corner);
			rig.Flush(1);
			if(movefirst) { rig.Submit(1); rig.Submit(2); }
			else { rig.Submit(2); rig.Submit(1); }
			rig.Settle();

			if(movefirst)
			{
				// The line is refused, naming the vertex and who moved it, and is gone from the drawer's map
				RefusedEdit refused = rig[2].Refused.Single();
				Assert.Equal(RefusalCause.Rejected, refused.Cause);
				Clash clash = refused.Clashes.Single(c => c.Type == RecordType.Vertex && c.Id == corner);
				Assert.Equal(tool ? ClashRule.PreviousHash : ClashRule.ReadSet, clash.Rule);
				Assert.Equal(1, clash.WriterPeer);
				Assert.Empty(rig[1].Refused);
				Assert.Equal(7, rig[2].Map.Linedefs.Count);
				Assert.Equal(2, rig[2].Map.Sectors.Count);
				foreach(SyncPeer p in rig.Peers) Assert.Equal(new Vector2D(-16, -16), p.Find<Vertex>(corner).Position);
			}
			else if(tool)
			{
				// The line stands; the move was of a vertex the draw replaced, so it is the one refused
				Assert.Empty(rig[2].Refused);
				Assert.Equal(RefusalCause.Rejected, rig[1].Refused.Single().Cause);
				Assert.Equal(8, rig[3].Map.Linedefs.Count);
				Assert.Equal(3, rig[3].Map.Sectors.Count);
				foreach(SyncPeer p in rig.Peers) Assert.Null(p.Find<Vertex>(corner));
			}
			else
			{
				foreach(SyncPeer p in rig.Peers)
				{
					Assert.Empty(p.Refused);
					Assert.Equal(8, p.Map.Linedefs.Count);
					Assert.Equal(new Vector2D(-16, -16), p.Find<Vertex>(corner).Position);
				}
			}
			rig.AssertConverged();
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void ASuspendedDeltaStandsAgainOrIsRejected(bool putback)
		{
			SyncRig rig = new SyncRig(3);
			long id = rig[1].IdOf(rig[1].Map.Sectors.First());

			// Peer 2's edit is on its way while peer 1's lands first
			rig.Edit(2, map => rig[2].Find<Sector>(id).FloorHeight = 24);
			rig.Flush(2);
			rig.Edit(1, map => rig[1].Find<Sector>(id).FloorHeight = 8);
			rig.Flush(1);
			rig.Submit(1);
			rig.Drain(2);
			Assert.True(rig[2].Session.Pending.Single().Suspended);
			Assert.Equal(8, rig[2].Find<Sector>(id).FloorHeight);
			Assert.Empty(rig[2].Refused);

			if(putback)
			{
				// The state peer 2's edit replaced comes back, byte for byte
				rig.Edit(1, map => rig[1].Find<Sector>(id).FloorHeight = 0);
				rig.Flush(1);
				rig.Submit(1);
				rig.Drain(2);
				Assert.False(rig[2].Session.Pending.Single().Suspended);
				Assert.Equal(24, rig[2].Find<Sector>(id).FloorHeight);
			}
			rig.Submit(2);
			rig.Settle();

			if(putback) Assert.Empty(rig[2].Refused);
			else Assert.Equal(RefusalCause.Rejected, rig[2].Refused.Single().Cause);
			foreach(SyncPeer p in rig.Peers) Assert.Equal(putback ? 24 : 8, p.Find<Sector>(id).FloorHeight);
			rig.AssertConverged();
		}

		[Fact]
		public void ACancelledDragSendsNothing()
		{
			SyncRig rig = new SyncRig(2);
			Vertex v = VertexAt(rig[2], 256, 128);
			for(int frame = 1; frame <= 3; frame++)
			{
				rig.Edit(2, map => v.Move(new Vector2D(256 + frame * 8, 128)));
				using(rig[2].Stand.Enter()) rig[2].Session.Tick(PeerActivity.Volatile);
				Assert.Empty(rig[2].Outbox);
			}
			rig.Edit(2, map => v.Move(new Vector2D(256, 128)));
			Assert.Null(rig.Flush(2));
			Assert.Empty(rig[2].Outbox);
			Assert.Equal(0, rig[2].Session.Taps.Count);
			rig.AssertConverged();
		}

		[Fact]
		public void SelectionAndObjectsSurviveARemoteApply()
		{
			SyncRig rig = new SyncRig(3);
			SyncPeer me = rig[3];
			Vertex corner = VertexAt(me, 0, 0);
			Linedef wall = SharedWall(me);
			Sector room = me.Map.Sectors.First();
			Thing thing = me.Map.Things.First();
			corner.Selected = true;
			wall.Selected = true;
			room.Selected = true;

			// My own room is still unanswered when the others' edits arrive
			rig.Edit(3, map => Assert.True(Tools.DrawLines(Points(512, 0, 640, 0, 640, 128, 512, 128, 512, 0))));
			rig.Flush(3);
			Linedef[] mine = me.Map.Linedefs.Where(l => l.Start.Position.x >= 512).ToArray();
			Assert.Equal(4, mine.Length);
			mine[0].Selected = true;

			rig.Edit(2, map =>
			{
				rig.At(2, corner).Move(new Vector2D(-8, -8));
				rig.At(2, room).FloorHeight = 32;
				rig.At(2, thing).Rotate(90);
			});
			rig.Flush(2);
			rig.Submit(2);
			rig.Drain(3);

			Assert.Same(corner, me.Find<Vertex>(me.IdOf(corner)));
			Assert.Equal(new Vector2D(-8, -8), corner.Position);
			Assert.Equal(32, room.FloorHeight);
			Assert.Equal(90, thing.AngleDoom);
			Assert.True(corner.Selected && wall.Selected && room.Selected);
			Assert.False(wall.IsDisposed);
			foreach(Linedef l in mine) Assert.False(l.IsDisposed);
			Assert.True(mine[0].Selected);

			rig.Submit(3);
			rig.Settle();
			foreach(Linedef l in mine) Assert.Same(l, me.Find<Linedef>(me.IdOf(l)));
			Assert.True(mine[0].Selected && corner.Selected);
			rig.AssertConverged();
		}

		[Fact]
		public void AnArgsWriteWithNoHookIsFoundByTheAuditAndSent()
		{
			SyncRig rig = new SyncRig(3);
			Linedef wall = SharedWall(rig[2]);
			long id = rig[2].IdOf(wall);
			rig.Edit(2, map => wall.Args[0] = 5);
			Assert.Null(rig.Flush(2));
			using(rig[2].Stand.Enter()) Assert.Equal(1, rig[2].Session.AuditAll());
			Assert.Equal(new ElementKey(RecordType.Linedef, id), rig[2].AuditFinds.Single());
			rig.Settle();
			foreach(SyncPeer p in rig.Peers) Assert.Equal(5, p.Find<Linedef>(id).Args[0]);
			Assert.Empty(rig[2].Refused);
			rig.AssertConverged();
		}

		[Fact]
		public void AnArgsWriteWithNoHookLeavesBeforeARemoteChangeOverwritesIt()
		{
			SyncRig rig = new SyncRig(3);
			Linedef wall = SharedWall(rig[2]);
			long id = rig[2].IdOf(wall);
			rig.Edit(2, map => wall.Args[0] = 5);
			rig.Edit(1, map => rig[1].Find<Linedef>(id).Action = 80);
			rig.Flush(1);
			rig.Submit(1);
			rig.Drain(2);

			// The write went out as a delta before the line was brought to the remote state
			Delta sent = rig[2].Outbox.Single();
			Assert.Equal(new ElementKey(RecordType.Linedef, id), sent.Changes.Single().Key);
			Assert.Equal(80, wall.Action);
			Assert.Equal(0, wall.Args[0]);
			rig.Submit(2);
			rig.Settle();

			RefusedEdit refused = rig[2].Refused.Single();
			Assert.Equal(RefusalCause.Rejected, refused.Cause);
			Assert.Equal(sent.Number, refused.Number);
			Assert.Contains(new ElementKey(RecordType.Linedef, id), refused.Elements);
			rig.AssertConverged();
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void AnUnmarkedWriteOnAPendingDeltasElementLeavesBeforeTheBatchWritesItBack(bool broadcast)
		{
			SyncRig rig = new SyncRig(3);
			Linedef wall = SharedWall(rig[1]);
			Sector room = wall.Front.Sector;
			long line = rig[1].IdOf(wall), sector = rig[1].IdOf(room);
			rig.Edit(1, map =>
			{
				wall.Action = 80;
				room.FloorHeight = 16;
			});
			Assert.Equal(2, rig.Flush(1)!.Changes.Count);
			rig.Edit(1, map => wall.Args[0] = 7);

			if(broadcast)
			{
				// Another peer's change to the sector alone suspends the pending delta, which would put the line back
				rig.Edit(2, map => rig[2].Find<Sector>(sector).CeilHeight = 200);
				rig.Flush(2);
				rig.Submit(2);
			}
			else
			{
				rig.Submit(1);
			}
			rig.Drain(1);

			Delta own = broadcast ? rig[1].Outbox[1] : rig[1].Outbox.Single();
			Assert.Equal(new ElementKey(RecordType.Linedef, line), own.Changes.Single().Key);
			rig.Submit(1);
			rig.Settle();

			if(broadcast)
			{
				// Both of peer 1's edits were refused and both were reported
				Assert.Equal(2, rig[1].Refused.Count);
				Assert.Contains(rig[1].Refused, r => r.Number == own.Number);
				Assert.Equal(0, wall.Args[0]);
				Assert.Equal(0, wall.Action);
			}
			else
			{
				Assert.Empty(rig[1].Refused);
				foreach(SyncPeer p in rig.Peers)
				{
					Assert.Equal(7, p.Find<Linedef>(line).Args[0]);
					Assert.Equal(80, p.Find<Linedef>(line).Action);
				}
			}
			rig.AssertConverged();
		}

		[Fact]
		public void ARejectedRemovalComesBackUnderItsIdAndKeyAsANewObject()
		{
			SyncRig rig = new SyncRig(3);
			Thing gone = rig[2].Map.Things.First();
			long id = rig[2].IdOf(gone);
			OrderKey key = rig[2].Session.Registry.KeyOf(gone);
			rig.Edit(2, map => gone.Dispose());
			rig.Edit(1, map => rig[1].Find<Thing>(id).Move(new Vector3D(40, 48, 0)));
			rig.Flush(1);
			rig.Flush(2);
			rig.Submit(1);
			rig.Submit(2);
			rig.Settle();

			Thing back = rig[2].Find<Thing>(id);
			Assert.NotNull(back);
			Assert.NotSame(gone, back);
			Assert.Equal(key, rig[2].Session.Registry.KeyOf(back));
			Assert.Equal(new Vector2D(40, 48), (Vector2D)back.Position);
			Assert.Equal(RefusalCause.Rejected, rig[2].Refused.Single().Cause);
			rig.AssertConverged();
		}

		// A new object under the ID of an element that was removed, as an undo of the removal makes it
		private static Thing BringBack(SyncRig rig, int peer, MapSet map, long id, ThingState state)
		{
			rig[peer].Session.Taps.ReviveNext(RecordType.Thing, id);
			Thing t = map.CreateThing();
			Assert.True(rig[peer].Session.Taps.EndRevive());
			ImageCodec.Apply(state, t);
			return t;
		}

		[Fact]
		public void AnElementRemovedAndBroughtBackBetweenTwoFlushesKeepsItsPlace()
		{
			SyncRig rig = new SyncRig(2);
			Thing first = rig[1].Map.Things.First();
			long id = rig[1].IdOf(first);
			ThingState state = ImageCodec.Capture(first);
			int index = first.Index;
			Assert.True(index < rig[1].Map.Things.Count - 1);

			// The wire never sees the removal and the new object reads the same, so nothing is sent and no answer comes.
			// The session still holds the element: the object takes its place in the order when the map is next sorted.
			rig.Edit(1, map =>
			{
				first.Dispose();
				BringBack(rig, 1, map, id, state);
			});
			Assert.NotEqual(index, rig[1].Find<Thing>(id).Index);
			Assert.Null(rig.Flush(1));
			Sector room = rig[2].Map.Sectors.First();
			rig.Edit(2, map => room.FloorHeight += 8);
			rig.Settle();
			Assert.Equal(index, rig[1].Find<Thing>(id).Index);
			Assert.Equal(index, rig[2].Find<Thing>(id).Index);
			rig.AssertConverged();
		}

		[Fact]
		public void AnElementRemovedAndBroughtBackInOneBatchStandsAtItsNewPlaceForEveryone()
		{
			SyncRig rig = new SyncRig(2);
			Thing first = rig[1].Map.Things.First();
			long id = rig[1].IdOf(first);
			ThingState state = ImageCodec.Capture(first);
			Thing seen = rig[2].Find<Thing>(id);
			int last = rig[1].Map.Things.Count - 1;
			Assert.True(first.Index < last);

			// Two deltas this time: the element comes back as a new one, last in the order
			rig.Edit(1, map => first.Dispose());
			Assert.NotNull(rig.Flush(1));
			rig.Edit(1, map => BringBack(rig, 1, map, id, state));
			Assert.NotNull(rig.Flush(1));
			rig.Submit(1);

			// The other mapper reads both at once and keeps its object, which moves to the new place
			rig.Settle();
			Assert.Same(seen, rig[2].Find<Thing>(id));
			Assert.Equal(last, rig[1].Find<Thing>(id).Index);
			Assert.Equal(last, rig[2].Find<Thing>(id).Index);
			rig.AssertConverged();
		}

		[Fact]
		public void AFieldTheParserRefusesIsRolledBackAndReportedAndNothingIsSent()
		{
			SyncRig rig = new SyncRig(2);
			Sector room = rig[2].Map.Sectors.First();
			rig.Edit(2, map =>
			{
				room.Fields.BeforeFieldsChange();
				room.Fields["user_count"] = new UniValue(UniversalType.Integer, 1.5);
			});
			Assert.Null(rig.Flush(2));
			RefusedEdit refused = rig[2].Refused.Single();
			Assert.Equal(RefusalCause.LocalCheck, refused.Cause);
			Assert.Contains(new ElementKey(RecordType.Sector, rig[2].IdOf(room)), refused.Elements);
			Assert.Empty(rig[2].Outbox);
			Assert.False(room.Fields.ContainsKey("user_count"));
			rig.Settle();
			Assert.Equal(0L, rig.Authority.LastSeq);
			rig.AssertConverged();
		}

		[Fact]
		public void AnUnmarkedWriteTheParserRefusesIsTakenBackAndReportedBeforeARemoteChangeLands()
		{
			SyncRig rig = new SyncRig(2);
			Sector room = rig[2].Map.Sectors.First();
			long id = rig[2].IdOf(room);
			rig.Edit(2, map => room.Fields["user_count"] = new UniValue(UniversalType.Integer, 1.5));
			rig.Edit(1, map => rig[1].Find<Sector>(id).FloorHeight = 24);
			rig.Flush(1);
			rig.Submit(1);
			rig.Drain(2);

			// The check before the batch met the write, could not send it, and said so
			RefusedEdit refused = rig[2].Refused.Single();
			Assert.Equal(RefusalCause.LocalCheck, refused.Cause);
			Assert.Contains(new ElementKey(RecordType.Sector, id), refused.Elements);
			Assert.Empty(rig[2].Outbox);
			Assert.False(room.Fields.ContainsKey("user_count"));
			Assert.Equal(24, room.FloorHeight);
			rig.Settle();
			rig.AssertConverged();
		}

		[Fact]
		public void ARoomDrawnInsideASectorAnotherPeerDeletedIsRejectedOnTheReference()
		{
			SyncRig rig = new SyncRig(3);
			Sector west = VertexAt(rig[1], 0, 0).Linedefs.First().Front.Sector;
			long id = rig[1].IdOf(west);
			rig.Edit(1, map => west.Dispose());
			rig.Edit(2, map => Assert.True(Tools.DrawLines(Points(32, 32, 96, 32, 96, 96, 32, 96, 32, 32))));
			rig.Flush(1);
			rig.Flush(2);
			rig.Submit(1);
			rig.Submit(2);
			rig.Settle();

			RefusedEdit refused = rig[2].Refused.Single();
			Assert.Equal(RefusalCause.Rejected, refused.Cause);
			Assert.Contains(refused.Clashes, c => c.Rule == ClashRule.DanglingReference && c.Type == RecordType.Sector && c.Id == id);
			Assert.Null(rig[2].Find<Sector>(id));
			Assert.Single(rig[2].Map.Sectors);
			Assert.Equal(7, rig[2].Map.Linedefs.Count);
			rig.AssertConverged();
		}

		[Fact]
		public void TwoPeersCreateAtOnceAndIndicesAgree()
		{
			SyncRig rig = new SyncRig(3);
			Thing second = null!, third = null!;
			rig.Edit(2, map =>
			{
				second = map.CreateThing();
				second.Move(new Vector3D(16, 16, 0));
			});
			rig.Edit(3, map =>
			{
				third = map.CreateThing();
				third.Move(new Vector3D(48, 16, 0));
			});
			rig.Flush(2);
			rig.Flush(3);
			rig.Submit(2);
			rig.Drain(3);

			// Peer 2's thing has its place; my own unanswered one sorts after it
			Assert.Equal(5, rig[3].Map.Things.Count);
			Assert.Equal(4, third.Index);
			Assert.Equal(3, rig.At(3, second).Index);
			rig.Submit(3);
			rig.Settle();
			Assert.Equal(3, second.Index);
			Assert.Equal(4, rig.At(2, third).Index);
			Assert.Equal(4, rig.At(1, third).Index);
			rig.AssertConverged();
		}

		[Fact]
		public void AStartMapWithARefusedFieldIsReportedAndDoesNotStart()
		{
			SyncRig rig = new SyncRig(2, null, stand =>
			{
				SimMaps.Grid(stand, 2, 1, 3);
				stand.Map.Sectors.Last().Fields["user_count"] = new UniValue(UniversalType.Integer, 1.5);
			});
			Assert.False(rig.Start.Ok);
			StartRefusal refusal = rig.Start.Refusals.Single();
			Assert.Equal(RecordType.Sector, refusal.Type);
			Assert.Equal(1, refusal.Index);
			Assert.Single(rig.Peers);
			Assert.Null(rig.Peers[0].Session);
		}
	}
}
