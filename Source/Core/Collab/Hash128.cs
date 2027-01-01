using System;

namespace CodeImp.DoomBuilder.Collab
{
	// A record hash: the first 16 bytes of SHA-256 over the record, held as two words
	internal struct Hash128 : IEquatable<Hash128>
	{
		public readonly ulong A, B;

		public Hash128(ulong a, ulong b)
		{
			A = a;
			B = b;
		}

		public static Hash128 Of(byte[] record) { return Of(record, 0, record.Length); }

		public static Hash128 Of(byte[] record, int offset, int count)
		{
			byte[] h = ElementRecord.Hash(record, offset, count);
			return new Hash128(Word(h, 0), Word(h, 8));
		}

		private static ulong Word(byte[] b, int at)
		{
			ulong v = 0;
			for(int i = 7; i >= 0; i--) v = (v << 8) | b[at + i];
			return v;
		}

		public bool Equals(Hash128 other) { return A == other.A && B == other.B; }
		public override bool Equals(object obj) { return obj is Hash128 && Equals((Hash128)obj); }
		public override int GetHashCode() { return (int)A ^ (int)(A >> 32); }
		public static bool operator ==(Hash128 a, Hash128 b) { return a.Equals(b); }
		public static bool operator !=(Hash128 a, Hash128 b) { return !a.Equals(b); }
		public override string ToString() { return A.ToString("x16") + B.ToString("x16"); }
	}
}
