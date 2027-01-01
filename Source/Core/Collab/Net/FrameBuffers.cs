using System.Threading;

namespace CodeImp.DoomBuilder.Collab
{
	// The one allocator for frame, chunk and reassembly buffers, so a test can read what a claimed length made a side allocate
	internal sealed class FrameBuffers
	{
		private long largest;
		private long total;

		public long Largest { get { return Interlocked.Read(ref largest); } }
		public long Total { get { return Interlocked.Read(ref total); } }

		public byte[] Take(int size)
		{
			long seen = Interlocked.Read(ref largest);
			while(size > seen)
			{
				long was = Interlocked.CompareExchange(ref largest, size, seen);
				if(was == seen) break;
				seen = was;
			}
			Interlocked.Add(ref total, size);
			return new byte[size];
		}
	}
}
