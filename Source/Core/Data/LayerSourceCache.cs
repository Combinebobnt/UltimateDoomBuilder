using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;

namespace CodeImp.DoomBuilder.Data
{
	// One decoded composite layer source: uncorrected ARGB pixels, or none when it failed, plus its own load messages
	internal sealed class LayerSource
	{
		public readonly int Width;
		public readonly int Height;
		public readonly int[] Pixels;
		public readonly IList<ImageData.LogMessage> Messages;
		public readonly string Location; // the resource a lump came from, for messages
		public readonly bool Exists; // false: no such lump, so the next lookup runs

		public LayerSource(int width, int height, int[] pixels, IList<ImageData.LogMessage> messages, string location, bool exists)
		{
			Width = width;
			Height = height;
			Pixels = pixels;
			Messages = messages ?? new ImageData.LogMessage[0];
			Location = location ?? string.Empty;
			Exists = exists;
		}

		public long Bytes { get { return Pixels == null ? 0 : Pixels.LongLength * 4; } }

		// Callers flip and blend their pixels in place, so every hand-out is a copy
		public LayerSource Copy() { return new LayerSource(Width, Height, Pixels == null ? null : (int[])Pixels.Clone(), Messages, Location, Exists); }
	}

	internal delegate LayerSource LayerSourceBuilder(out bool cacheable);

	// Layer sources shared by the composite builds of one resource load. Threads that miss one key together wait for
	// a single build, unless waiting would close a cycle of builders waiting on each other.
	internal sealed class LayerSourceCache
	{
		public const long DEFAULT_CAPACITY = 64L * 1024 * 1024;

		private sealed class InFlight
		{
			public readonly Thread Owner;
			public bool Done;
			public InFlight(Thread owner) { Owner = owner; }
		}

		private sealed class KeyComparer : IEqualityComparer<object>
		{
			// Strings by value (lump keys), everything else by reference (ImageData overrides equality by name)
			public new bool Equals(object a, object b) { return a is string sa && b is string sb ? string.Equals(sa, sb, StringComparison.Ordinal) : ReferenceEquals(a, b); }
			public int GetHashCode(object o) { return o is string s ? StringComparer.Ordinal.GetHashCode(s) : RuntimeHelpers.GetHashCode(o); }
		}

		private readonly object sync = new object();
		private readonly Dictionary<object, LinkedListNode<KeyValuePair<object, LayerSource>>> entries;
		private readonly LinkedList<KeyValuePair<object, LayerSource>> lru = new LinkedList<KeyValuePair<object, LayerSource>>();
		private readonly Dictionary<object, InFlight> inflight;
		private readonly Dictionary<Thread, object> waiting = new Dictionary<Thread, object>();
		private long capacity;
		private bool enabled = true;
		private long hits, misses, bytes, peakbytes;

		public LayerSourceCache() : this(DEFAULT_CAPACITY) { }

		public LayerSourceCache(long capacity)
		{
			this.capacity = capacity;
			entries = new Dictionary<object, LinkedListNode<KeyValuePair<object, LayerSource>>>(new KeyComparer());
			inflight = new Dictionary<object, InFlight>(new KeyComparer());
		}

		public bool Enabled { get { lock(sync) return enabled; } set { lock(sync) { enabled = value; if(!value) ClearEntries(); } } }
		public long Capacity { get { lock(sync) return capacity; } set { lock(sync) { capacity = value; Trim(); } } }
		public long Hits { get { lock(sync) return hits; } }
		public long Misses { get { lock(sync) return misses; } }
		public long Bytes { get { lock(sync) return bytes; } }
		public long PeakBytes { get { lock(sync) return peakbytes; } }
		public int Count { get { lock(sync) return entries.Count; } }

		// Returns a copy the caller owns
		public LayerSource GetOrBuild(object key, LayerSourceBuilder build)
		{
			if(key == null) throw new ArgumentNullException(nameof(key));
			InFlight mine = null;
			LayerSource found = null;
			lock(sync)
			{
				while(enabled)
				{
					LinkedListNode<KeyValuePair<object, LayerSource>> node;
					if(entries.TryGetValue(key, out node))
					{
						lru.Remove(node);
						lru.AddFirst(node);
						hits++;
						found = node.Value.Value;
						break;
					}

					InFlight other;
					if(inflight.TryGetValue(key, out other))
					{
						if(WouldDeadlock(other)) break;
						waiting[Thread.CurrentThread] = key;
						try { while(!other.Done) Monitor.Wait(sync); }
						finally { waiting.Remove(Thread.CurrentThread); }
						continue;
					}

					mine = new InFlight(Thread.CurrentThread);
					inflight[key] = mine;
					break;
				}
				if(found == null) misses++;
			}

			// Entries are never written after they are stored, so the copy needs no lock
			if(found != null) return found.Copy();

			LayerSource built = null;
			bool cacheable = false;
			bool stored = false;
			try
			{
				built = build(out cacheable);
			}
			finally
			{
				if(mine != null)
				{
					lock(sync)
					{
						inflight.Remove(key);
						mine.Done = true;
						if(built != null && cacheable && enabled) stored = Store(key, built);
						Monitor.PulseAll(sync);
					}
				}
			}
			return stored ? built.Copy() : built;
		}

		public void Clear()
		{
			lock(sync) ClearEntries();
		}

		public void ResetCounters()
		{
			lock(sync) { hits = 0; misses = 0; peakbytes = bytes; }
		}

		private void ClearEntries()
		{
			entries.Clear();
			lru.Clear();
			bytes = 0;
		}

		// Following the owners' waits from this key must not lead back to this thread
		private bool WouldDeadlock(InFlight other)
		{
			Thread current = Thread.CurrentThread;
			Thread owner = other.Owner;
			for(int i = 0; i <= waiting.Count; i++)
			{
				if(owner == current) return true;
				object key;
				InFlight next;
				if(!waiting.TryGetValue(owner, out key) || !inflight.TryGetValue(key, out next)) return false;
				owner = next.Owner;
			}
			return true;
		}

		private bool Store(object key, LayerSource source)
		{
			if(source.Bytes > capacity) return false;
			LinkedListNode<KeyValuePair<object, LayerSource>> old;
			if(entries.TryGetValue(key, out old))
			{
				bytes -= old.Value.Value.Bytes;
				lru.Remove(old);
			}
			var node = lru.AddFirst(new KeyValuePair<object, LayerSource>(key, source));
			entries[key] = node;
			bytes += source.Bytes;
			Trim();
			if(bytes > peakbytes) peakbytes = bytes;
			return entries.ContainsKey(key);
		}

		private void Trim()
		{
			while(bytes > capacity && lru.Last != null)
			{
				var last = lru.Last;
				lru.RemoveLast();
				entries.Remove(last.Value.Key);
				bytes -= last.Value.Value.Bytes;
			}
		}
	}
}
