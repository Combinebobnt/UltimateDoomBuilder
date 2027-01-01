using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Map;

namespace CodeImp.DoomBuilder.Collab
{
	// In-memory side table: element to ID and order key, and ID to element, per element type
	internal sealed class ElementRegistry
	{
		private sealed class Entry
		{
			public long Id;
			public OrderKey Key;
		}

		private sealed class KeyComparer : IComparer<MapElement>
		{
			private readonly ElementRegistry owner;
			public KeyComparer(ElementRegistry owner) { this.owner = owner; }

			public int Compare(MapElement a, MapElement b)
			{
				if(ReferenceEquals(a, b)) return 0;
				if(a == null || b == null) throw new InvalidOperationException("Cannot order a null element");
				if(a.ElementType != b.ElementType) throw new InvalidOperationException("Cannot order a " + a.ElementType + " against a " + b.ElementType);
				return owner.KeyOf(a).CompareTo(owner.KeyOf(b));
			}
		}

		private const int TYPES = 5;

		private readonly Dictionary<MapElement, Entry>[] entries = new Dictionary<MapElement, Entry>[TYPES];
		private readonly Dictionary<long, MapElement>[] elements = new Dictionary<long, MapElement>[TYPES];
		private readonly long[] nextcounter = new long[TYPES];
		private readonly int localpeer;
		private readonly KeyComparer order;
		private int pendingcreations;

		// Orders two elements of one type by key; throws on an unbound element
		public IComparer<MapElement> Order { get { return order; } }

		public ElementRegistry(int localpeer)
		{
			// Peer 0 is the session start
			if(localpeer < 1 || localpeer > ElementId.MaxPeer) throw new ArgumentOutOfRangeException("localpeer", "Local peer number must be 1 to " + ElementId.MaxPeer);
			this.localpeer = localpeer;
			for(int i = 0; i < TYPES; i++)
			{
				entries[i] = new Dictionary<MapElement, Entry>();
				elements[i] = new Dictionary<long, MapElement>();
				nextcounter[i] = 1;
			}
			order = new KeyComparer(this);
		}

		// Binds every element the map holds at the start: peer 0, counter index + 1, key (0, index)
		public static ElementRegistry FromMap(MapSet map, int localpeer)
		{
			ElementRegistry r = new ElementRegistry(localpeer);
			foreach(Vertex v in map.Vertices) r.BindSessionStart(v);
			foreach(Linedef l in map.Linedefs) r.BindSessionStart(l);
			foreach(Sidedef s in map.Sidedefs) r.BindSessionStart(s);
			foreach(Sector s in map.Sectors) r.BindSessionStart(s);
			foreach(Thing t in map.Things) r.BindSessionStart(t);
			return r;
		}

		private void BindSessionStart(MapElement e)
		{
			Bind(e, ElementId.Make(0, e.Index + 1L), OrderKey.SessionStart(e.Index));
		}

		public long NewId(MapElementType type)
		{
			int slot = SlotOf(type);
			long id = ElementId.Make(localpeer, nextcounter[slot]);
			nextcounter[slot]++;
			return id;
		}

		// Where a type's counter resumes
		public void SetNextCounter(MapElementType type, long counter)
		{
			if(counter < 1 || counter > ElementId.MaxCounter) throw new ArgumentOutOfRangeException("counter", "Counter must be 1 to 2^48-1");
			nextcounter[SlotOf(type)] = counter;
		}

		public long NextCounter(MapElementType type) { return nextcounter[SlotOf(type)]; }

		// A key for a local creation not yet accepted
		public OrderKey NewPendingKey() { return OrderKey.Pending(pendingcreations++); }

		public void Bind(MapElement e, long id, OrderKey key)
		{
			if(e == null) throw new ArgumentNullException("e");
			if(!ElementId.IsWellFormed(id)) throw new ArgumentException("Element ID " + id + " has counter 0", "id");
			int slot = SlotOf(e.ElementType);
			if(entries[slot].ContainsKey(e)) throw new InvalidOperationException(e.ElementType + " " + e.Index + " is already bound");
			if(elements[slot].ContainsKey(id)) throw new InvalidOperationException(e.ElementType + " ID " + id + " is already bound");
			entries[slot].Add(e, new Entry { Id = id, Key = key });
			elements[slot].Add(id, e);
		}

		public bool Unbind(MapElement e)
		{
			int slot = SlotOf(e.ElementType);
			Entry entry;
			if(!entries[slot].TryGetValue(e, out entry)) return false;
			entries[slot].Remove(e);
			elements[slot].Remove(entry.Id);
			return true;
		}

		// Binds a re-created element to an existing ID, replacing whatever element held it
		public void Rebind(MapElement replacement, long id, OrderKey key)
		{
			if(replacement == null) throw new ArgumentNullException("replacement");
			int slot = SlotOf(replacement.ElementType);
			if(entries[slot].ContainsKey(replacement)) throw new InvalidOperationException(replacement.ElementType + " " + replacement.Index + " is already bound");
			MapElement old;
			if(elements[slot].TryGetValue(id, out old)) Unbind(old);
			Bind(replacement, id, key);
		}

		public void SetKey(MapElement e, OrderKey key)
		{
			int slot = SlotOf(e.ElementType);
			Entry entry;
			if(!entries[slot].TryGetValue(e, out entry)) throw new InvalidOperationException(e.ElementType + " " + e.Index + " is not bound");
			entry.Key = key;
		}

		// Gives a live element the key its table entry holds, a pending entry any pending key; true when the key changed
		public bool AdoptKey(MapElement e, OrderKey key)
		{
			Entry entry;
			if(!entries[SlotOf(e.ElementType)].TryGetValue(e, out entry)) throw new InvalidOperationException(e.ElementType + " " + e.Index + " is not bound");
			if(key.IsPending ? entry.Key.IsPending : entry.Key == key) return false;
			entry.Key = key.IsPending ? NewPendingKey() : key;
			return true;
		}

		public bool IsBound(MapElement e) { return entries[SlotOf(e.ElementType)].ContainsKey(e); }

		// The element bound to the ID, or null; it may be disposed
		public MapElement Find(RecordType type, long id)
		{
			MapElement e;
			return elements[(int)type - 1].TryGetValue(id, out e) ? e : null;
		}

		public static RecordType RecordTypeOf(MapElementType type) { return (RecordType)(SlotOf(type) + 1); }

		public bool TryGetId(MapElement e, out long id)
		{
			Entry entry;
			if(entries[SlotOf(e.ElementType)].TryGetValue(e, out entry))
			{
				id = entry.Id;
				return true;
			}
			id = ElementId.None;
			return false;
		}

		// The element bound to the ID, or null
		public T Find<T>(long id) where T : MapElement
		{
			MapElement e;
			return elements[SlotOf(typeof(T))].TryGetValue(id, out e) ? (T)e : null;
		}

		public OrderKey KeyOf(MapElement e)
		{
			Entry entry;
			if(!entries[SlotOf(e.ElementType)].TryGetValue(e, out entry)) throw new InvalidOperationException(e.ElementType + " " + e.Index + " has no order key");
			return entry.Key;
		}

		public int Count(MapElementType type) { return entries[SlotOf(type)].Count; }

		private static int SlotOf(MapElementType type)
		{
			switch(type)
			{
				case MapElementType.VERTEX: return 0;
				case MapElementType.LINEDEF: return 1;
				case MapElementType.SIDEDEF: return 2;
				case MapElementType.SECTOR: return 3;
				case MapElementType.THING: return 4;
				default: throw new ArgumentException("Not a map element type: " + type);
			}
		}

		private static int SlotOf(Type type)
		{
			if(type == typeof(Vertex)) return 0;
			if(type == typeof(Linedef)) return 1;
			if(type == typeof(Sidedef)) return 2;
			if(type == typeof(Sector)) return 3;
			if(type == typeof(Thing)) return 4;
			throw new ArgumentException("Not a map element type: " + type.Name);
		}
	}
}
