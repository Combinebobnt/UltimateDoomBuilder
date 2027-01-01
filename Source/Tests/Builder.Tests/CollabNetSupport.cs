using CodeImp.DoomBuilder.Collab;

namespace Builder.Tests
{
	// A message through the encoder, the chunker and the validating reader, as a link would carry it
	internal static class WireKit
	{
		public static NetMessage RoundTrip(NetMessage m, TransportLimits tl, FrameBuffers? buffers = null)
		{
			FrameBuffers fb = buffers ?? new FrameBuffers();
			MessageReader reader = new MessageReader(tl, fb);
			NetMessage? result = null;
			foreach(byte[] frame in MessageChunker.Frames(WireCodec.Source(m), tl, 7, fb))
			{
				Assert.True(frame.Length <= tl.MaxFrame, "frame of " + frame.Length + " bytes is over the frame cap");
				NetMessage got;
				ReceiveStatus s = reader.Read(frame, 0, frame.Length, out got);
				if(s == ReceiveStatus.Message) result = got;
			}
			Assert.NotNull(result);
			return result!;
		}

		public static Delta RoundTrip(Delta d, TransportLimits tl) { return ((DeltaMessage)RoundTrip(new DeltaMessage(d), tl)).Delta; }
		public static Answer RoundTrip(Answer a, TransportLimits tl) { return ((AnswerMessage)RoundTrip(new AnswerMessage(a), tl)).Answer; }

		// The chunk size a simulation seed's links use, from a generator of its own
		public static TransportLimits ForSeed(ulong seed)
		{
			Random r = new Random((int)(seed ^ (seed >> 32)) ^ 0x5bd1e995);
			int[] sizes = { 256, 4096, 256 * 1024 };
			TransportLimits tl = TransportLimits.Default;
			tl.ChunkBytes = sizes[r.Next(sizes.Length)];
			tl.DeflateOver = Math.Min(tl.DeflateOver, tl.ChunkBytes / 2);
			return tl;
		}
	}
}
