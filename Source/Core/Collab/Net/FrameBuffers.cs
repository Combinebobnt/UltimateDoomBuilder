using System.Threading;

namespace CodeImp.DoomBuilder.Collab
{
	// The one allocator for buffers sized from the wire (frames, chunks, reassembly), so a test can read what a claimed
	// length made a side allocate. Copies sized by a buffer already taken here (an opened frame's plaintext) are not.
	internal sealed class FrameBuffers
	{
		private long largest;

		public long Largest { get { return Interlocked.Read(ref largest); } }

		public byte[] Take(int size)
		{
			long seen = Interlocked.Read(ref largest);
			while(size > seen)
			{
				long was = Interlocked.CompareExchange(ref largest, size, seen);
				if(was == seen) break;
				seen = was;
			}
			return new byte[size];
		}
	}
}
