using System;
using System.Security.Cryptography;
using System.Text;

namespace CodeImp.DoomBuilder.Collab
{
	// A room's shared secret: 20 Crockford base32 characters (100 bits), shown as four groups of five
	internal static class RoomCode
	{
		public const int Length = 20;
		private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

		public static string Generate()
		{
			byte[] bytes = new byte[Length];
			using(RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
			char[] chars = new char[Length];
			for(int i = 0; i < Length; i++) chars[i] = Alphabet[bytes[i] & 31];
			return new string(chars);
		}

		public static string Format(string code)
		{
			string n = Normalize(code) ?? code;
			StringBuilder b = new StringBuilder(n.Length + 4);
			for(int i = 0; i < n.Length; i++)
			{
				if(i > 0 && i % 5 == 0) b.Append('-');
				b.Append(n[i]);
			}
			return b.ToString();
		}

		// Case, spaces and dashes dropped, O read as 0 and I or L as 1; null when what is left is not a code
		public static string Normalize(string input)
		{
			if(input == null) return null;
			StringBuilder b = new StringBuilder(Length);
			foreach(char raw in input)
			{
				if(raw == ' ' || raw == '-' || raw == '\t') continue;
				char c = char.ToUpperInvariant(raw);
				if(c == 'O') c = '0';
				else if(c == 'I' || c == 'L') c = '1';
				if(Alphabet.IndexOf(c) < 0) return null;
				b.Append(c);
			}
			return b.Length == Length ? b.ToString() : null;
		}

		// Compares every byte whatever the first difference
		public static bool SameBytes(byte[] a, byte[] b)
		{
			if(a == null || b == null || a.Length != b.Length) return false;
			int diff = 0;
			for(int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
			return diff == 0;
		}
	}
}
