namespace CodeImp.DoomBuilder.Collab
{
	// Every cap and timeout of the transport; tests shrink them
	internal sealed class TransportLimits
	{
		// Hellos and Refused only
		public int MaxClearFrame = 128;

		// Plaintext of one sealed frame
		public int MaxFrame = 1 << 20;

		// A message longer than this goes as chunks; every chunk but the last carries exactly this many bytes
		public int ChunkBytes = 256 * 1024;

		// A chunk bigger than this is deflated when that makes it smaller
		public int DeflateOver = 4 * 1024;

		public long MaxSmallMessage = 64 * 1024;
		public long MaxDelta = 64L << 20;
		public long MaxMap = 512L << 20;

		public long SendQueueBytes = 64L << 20;
		public long ReceiveQueueBytes = 64L << 20;
		public int SessionInboxCap = 4096;

		public int PingIntervalMs = 2000;
		public int DeadAfterMs = 15000;
		public int HelloTimeoutMs = 3000;
		public int HandshakeTimeoutMs = 10000;
		public int StopDrainMs = 5000;
		public int ConnectTimeoutMs = 10000;

		public int MaxPendingHandshakes = 16;
		public int MaxPendingPerAddress = 2;
		public int MaxPeers = 16;

		public static TransportLimits Default { get { return new TransportLimits(); } }

		public TransportLimits Copy() { return (TransportLimits)MemberwiseClone(); }

		// IV, PKCS7 padding of up to one block and the tag around the plaintext
		public int MaxSealedBody { get { return MaxFrame + FrameCipher.Overhead; } }

		// The largest a whole message of this type may be, chunked or not
		public long CapOf(MessageType type)
		{
			switch(type)
			{
				case MessageType.Delta:
				case MessageType.Broadcast:
				case MessageType.Reject:
					return MaxDelta;
				case MessageType.Upload:
				case MessageType.Snapshot:
					return MaxMap;
				default:
					return MaxSmallMessage;
			}
		}
	}
}
