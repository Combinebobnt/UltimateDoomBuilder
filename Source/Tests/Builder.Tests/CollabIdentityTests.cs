using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;

namespace Builder.Tests
{
	// Swaps General.map, so it must not run beside other tests that do
	[Collection("GeneralStatics")]
	public class CollabIdentityTests : IDisposable
	{
		private readonly CollabFakeMap fake = new CollabFakeMap();

		public void Dispose() { fake.Dispose(); }

		[Fact]
		public void IdsPackPeerAndCounter()
		{
			long id = ElementId.Make(513, 0x123456789ABCL);
			Assert.Equal(513, ElementId.PeerOf(id));
			Assert.Equal(0x123456789ABCL, ElementId.CounterOf(id));
			long top = ElementId.Make(ElementId.MaxPeer, ElementId.MaxCounter);
			Assert.Equal(-1L, top);
			Assert.Equal(ElementId.MaxPeer, ElementId.PeerOf(top));
			Assert.Equal(ElementId.MaxCounter, ElementId.CounterOf(top));
			Assert.Equal(1L, ElementId.Make(0, 1));
			Assert.Throws<ArgumentOutOfRangeException>(() => ElementId.Make(-1, 1));
			Assert.Throws<ArgumentOutOfRangeException>(() => ElementId.Make(65536, 1));
			Assert.Throws<ArgumentOutOfRangeException>(() => ElementId.Make(1, 0));
			Assert.Throws<ArgumentOutOfRangeException>(() => ElementId.Make(1, 1L << 48));
			Assert.False(ElementId.IsWellFormed(ElementId.None));
			Assert.False(ElementId.IsWellFormed(1L << 48));
			Assert.True(ElementId.IsWellFormed(id));
		}

		[Fact]
		public void OrderKeysSortBySeqThenPlaceWithPendingLast()
		{
			var keys = new List<OrderKey> { OrderKey.Pending(1), new OrderKey(3, 0), OrderKey.SessionStart(5), OrderKey.Pending(0), new OrderKey(1, 2), new OrderKey(1, 1), OrderKey.SessionStart(0) };
			keys.Sort();
			Assert.Equal("(0, 0) (0, 5) (1, 1) (1, 2) (3, 0) (pending, 0) (pending, 1)", string.Join(" ", keys.Select(k => k.ToString())));
			Assert.True(OrderKey.Pending(0).IsPending);
			Assert.False(new OrderKey(long.MaxValue - 1, int.MaxValue).IsPending);
			Assert.True(new OrderKey(long.MaxValue - 1, int.MaxValue) < OrderKey.Pending(int.MinValue));
		}

		private static MapSet Room(int extra = 0)
		{
			MapSet set = new MapSet();
			Vertex a = set.CreateVertex(new Vector2D(0, 0)), b = set.CreateVertex(new Vector2D(64, 0)), c = set.CreateVertex(new Vector2D(64, 64)), d = set.CreateVertex(new Vector2D(0, 64));
			Sector s = set.CreateSector();
			Sector s2 = set.CreateSector();
			Vertex[] ring = { a, b, c, d };
			for(int i = 0; i < 4; i++)
			{
				Linedef l = set.CreateLinedef(ring[i], ring[(i + 1) % 4]);
				set.CreateSidedef(l, true, s);
				if(i % 2 == 0) set.CreateSidedef(l, false, s2);
			}
			for(int i = 0; i < 4 + extra; i++) set.CreateThing().Move(new Vector2D(i * 8, 8));
			for(int i = 0; i < extra; i++) set.CreateVertex(new Vector2D(100 + i, 100));
			return set;
		}

		[Fact]
		public void FromMapBindsSessionStartElements()
		{
			MapSet set = Room();
			ElementRegistry reg = ElementRegistry.FromMap(set, 3);
			foreach(MapElement e in AllElements(set))
			{
				long id;
				Assert.True(reg.TryGetId(e, out id));
				Assert.Equal(0, ElementId.PeerOf(id));
				Assert.Equal(e.Index + 1L, ElementId.CounterOf(id));
				Assert.Equal(OrderKey.SessionStart(e.Index), reg.KeyOf(e));
			}
			Assert.Same(set.Linedefs.ElementAt(2), reg.Find<Linedef>(ElementId.Make(0, 3)));
			Assert.Null(reg.Find<Linedef>(ElementId.Make(0, 99)));
			Assert.Null(reg.Find<Thing>(ElementId.Make(1, 1)));
			Assert.Equal(6, reg.Count(MapElementType.SIDEDEF));
			Assert.False(set.SortElements(reg.Order));
			Assert.Throws<ArgumentOutOfRangeException>(() => ElementRegistry.FromMap(set, 0));
		}

		private static IEnumerable<MapElement> AllElements(MapSet set)
		{
			return set.Vertices.Cast<MapElement>().Concat(set.Linedefs).Concat(set.Sidedefs).Concat(set.Sectors).Concat(set.Things);
		}

		[Fact]
		public void NewIdCountsPerTypeAndResumes()
		{
			ElementRegistry reg = new ElementRegistry(7);
			Assert.Equal(ElementId.Make(7, 1), reg.NewId(MapElementType.THING));
			Assert.Equal(ElementId.Make(7, 2), reg.NewId(MapElementType.THING));
			Assert.Equal(ElementId.Make(7, 1), reg.NewId(MapElementType.VERTEX));
			reg.SetNextCounter(MapElementType.THING, 500);
			Assert.Equal(ElementId.Make(7, 500), reg.NewId(MapElementType.THING));
			Assert.Equal(501L, reg.NextCounter(MapElementType.THING));
			Assert.Equal(ElementId.Make(7, 2), reg.NewId(MapElementType.VERTEX));
			Assert.Throws<ArgumentOutOfRangeException>(() => reg.SetNextCounter(MapElementType.THING, 0));
			Assert.Equal(OrderKey.Pending(0), reg.NewPendingKey());
			Assert.Equal(OrderKey.Pending(1), reg.NewPendingKey());
		}

		[Fact]
		public void BindRebindUnbind()
		{
			MapSet set = new MapSet();
			Thing a = set.CreateThing(), b = set.CreateThing(), c = set.CreateThing();
			ElementRegistry reg = new ElementRegistry(2);
			long ida = reg.NewId(MapElementType.THING);
			reg.Bind(a, ida, new OrderKey(4, 0));
			Assert.Throws<InvalidOperationException>(() => reg.Bind(a, reg.NewId(MapElementType.THING), new OrderKey(4, 1)));
			Assert.Throws<InvalidOperationException>(() => reg.Bind(b, ida, new OrderKey(4, 1)));
			Assert.Throws<ArgumentException>(() => reg.Bind(b, 1L << 48, new OrderKey(4, 1)));
			Assert.Throws<InvalidOperationException>(() => reg.KeyOf(b));

			// Undo re-creates a removed element as a new object under the same ID, keyed pending
			OrderKey pending = reg.NewPendingKey();
			reg.Rebind(b, ida, pending);
			long id;
			Assert.False(reg.TryGetId(a, out id));
			Assert.True(reg.TryGetId(b, out id));
			Assert.Equal(ida, id);
			Assert.Same(b, reg.Find<Thing>(ida));
			Assert.Equal(pending, reg.KeyOf(b));
			reg.SetKey(b, new OrderKey(9, 2));
			Assert.Equal(new OrderKey(9, 2), reg.KeyOf(b));
			Assert.Throws<InvalidOperationException>(() => reg.SetKey(c, new OrderKey(1, 1)));

			// Rebind of an unbound ID is a plain bind
			long idc = reg.NewId(MapElementType.THING);
			reg.Rebind(c, idc, reg.NewPendingKey());
			Assert.Same(c, reg.Find<Thing>(idc));
			Assert.Throws<InvalidOperationException>(() => reg.Rebind(c, ida, new OrderKey(1, 1)));

			Assert.True(reg.Unbind(b));
			Assert.False(reg.Unbind(b));
			Assert.Null(reg.Find<Thing>(ida));
			Assert.Equal(1, reg.Count(MapElementType.THING));
		}

		// Random unique keys per element, a seeded shuffle of the key order
		private static ElementRegistry Shuffled(MapSet set, ulong seed)
		{
			ElementRegistry reg = ElementRegistry.FromMap(set, 1);
			Xorshift64 rng = new Xorshift64(seed);
			foreach(MapElement e in AllElements(set)) reg.SetKey(e, new OrderKey(rng.Next(1000), (int)rng.Next(int.MaxValue)));
			return reg;
		}

		private static void AssertSorted(MapSet set, ElementRegistry reg)
		{
			foreach(IEnumerable<MapElement> list in new IEnumerable<MapElement>[] { set.Vertices, set.Linedefs, set.Sidedefs, set.Sectors, set.Things })
			{
				MapElement[] arr = list.ToArray();
				for(int i = 0; i < arr.Length; i++)
				{
					Assert.Equal(i, arr[i].Index);
					if(i > 0) Assert.True(reg.KeyOf(arr[i - 1]) < reg.KeyOf(arr[i]), arr[i].ElementType + " " + i + " out of order");
				}
			}
		}

		[Fact]
		public void SortElementsPutsEveryArrayInKeyOrder()
		{
			for(ulong seed = 1; seed <= 20; seed++)
			{
				MapSet set = Room(seed % 3 == 0 ? 0 : (int)seed);
				var lines = set.Linedefs.ToDictionary(l => l, l => (l.Start, l.End, l.Front, l.Back));
				HashSet<MapElement> before = new HashSet<MapElement>(AllElements(set));
				ElementRegistry reg = Shuffled(set, seed);

				Assert.True(set.SortElements(reg.Order));
				AssertSorted(set, reg);
				Assert.True(before.SetEquals(AllElements(set)));
				Assert.Equal(before.Count, AllElements(set).Count());
				foreach(Linedef l in set.Linedefs) Assert.Equal(lines[l], (l.Start, l.End, l.Front, l.Back));
				Assert.False(set.SortElements(reg.Order));
			}
		}

		[Fact]
		public void SortElementsWorksInsideBeginAddRemove()
		{
			// A frozen set can't be enumerated, so elements made inside are bound as they are created
			MapSet set = new MapSet();
			for(int i = 0; i < 10; i++) set.CreateThing();
			ElementRegistry reg = Shuffled(set, 77);
			Xorshift64 rng = new Xorshift64(78);
			set.BeginAddRemove();
			for(int i = 0; i < 25; i++)
			{
				MapElement e = i % 2 == 0 ? (MapElement)set.CreateThing() : set.CreateVertex(new Vector2D(i, 0));
				reg.Bind(e, reg.NewId(e.ElementType), new OrderKey(rng.Next(1000), (int)rng.Next(int.MaxValue)));
			}
			Assert.True(set.SortElements(reg.Order));
			set.EndAddRemove();
			AssertSorted(set, reg);
			Assert.Equal(23, set.Things.Count);
			Assert.Equal(12, set.Vertices.Count);
		}

		[Fact]
		public void SortElementsRefusesDuplicateKeysAndKeepsIndexConsistent()
		{
			// Already in order, two neighbours sharing a key
			MapSet set = Room();
			ElementRegistry reg = ElementRegistry.FromMap(set, 1);
			reg.SetKey(set.Things.ElementAt(2), OrderKey.SessionStart(1));
			Assert.Throws<InvalidOperationException>(() => set.SortElements(reg.Order));
			AssertIndexMatchesPosition(set);

			// Shuffled, with two far-apart elements sharing a key
			set = Room(30);
			reg = Shuffled(set, 5);
			Thing[] things = set.Things.ToArray();
			reg.SetKey(things[3], reg.KeyOf(things[29]));
			reg.SetKey(things[0], new OrderKey(5000, 0));
			Assert.ThrowsAny<InvalidOperationException>(() => set.SortElements(reg.Order));
			AssertIndexMatchesPosition(set);
		}

		[Fact]
		public void SortElementsThrowsOnAnUnboundElementBeforeMovingAnything()
		{
			MapSet set = Room(10);
			ElementRegistry reg = Shuffled(set, 9);
			Thing late = set.Things.Last();
			reg.Unbind(late);
			Thing[] before = set.Things.ToArray();
			Vertex[] vbefore = set.Vertices.ToArray();
			Assert.Throws<InvalidOperationException>(() => set.SortElements(reg.Order));

			// Vertices sort first, so only they may have moved; things never did
			Assert.Equal(before, set.Things.ToArray());
			AssertIndexMatchesPosition(set);
			Assert.True(new HashSet<Vertex>(vbefore).SetEquals(set.Vertices));
		}

		private static void AssertIndexMatchesPosition(MapSet set)
		{
			foreach(IEnumerable<MapElement> list in new IEnumerable<MapElement>[] { set.Vertices, set.Linedefs, set.Sidedefs, set.Sectors, set.Things })
			{
				int i = 0;
				foreach(MapElement e in list) Assert.Equal(i++, e.Index);
			}
		}
	}

	// Seeded generator whose sequence is the same on every runtime, unlike System.Random
	internal sealed class Xorshift64
	{
		private ulong state;

		public Xorshift64(ulong seed) { state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed; }

		public ulong NextU64()
		{
			state ^= state << 13;
			state ^= state >> 7;
			state ^= state << 17;
			return state;
		}

		// 0 to bound - 1
		public long Next(long bound) { return (long)(NextU64() % (ulong)bound); }
		public int NextInt(int bound) { return (int)(NextU64() % (ulong)bound); }
		public byte NextByte() { return (byte)NextU64(); }
	}
}
