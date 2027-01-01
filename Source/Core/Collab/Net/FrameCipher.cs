using System;
using System.Security.Cryptography;
using System.Text;

namespace CodeImp.DoomBuilder.Collab
{
	// The four keys of one connection, derived from the room code and both hello nonces
	internal sealed class ConnectionKeys
	{
		public byte[] ClientEncrypt, ClientMac, ServerEncrypt, ServerMac;
		public byte[] ClientNonce, ServerNonce;

		public static ConnectionKeys Derive(string normalizedcode, byte[] clientnonce, byte[] servernonce)
		{
			byte[] ikm = Encoding.ASCII.GetBytes(normalizedcode);
			byte[] prk = FrameCipher.HkdfExtract(Encoding.ASCII.GetBytes("UDB collab v1"), ikm);
			ConnectionKeys k = new ConnectionKeys();
			k.ClientNonce = clientnonce;
			k.ServerNonce = servernonce;
			k.ClientEncrypt = FrameCipher.HkdfExpand(prk, Info(clientnonce, servernonce, "c2s enc"), FrameCipher.KeyBytes);
			k.ClientMac = FrameCipher.HkdfExpand(prk, Info(clientnonce, servernonce, "c2s mac"), FrameCipher.KeyBytes);
			k.ServerEncrypt = FrameCipher.HkdfExpand(prk, Info(clientnonce, servernonce, "s2c enc"), FrameCipher.KeyBytes);
			k.ServerMac = FrameCipher.HkdfExpand(prk, Info(clientnonce, servernonce, "s2c mac"), FrameCipher.KeyBytes);
			return k;
		}

		private static byte[] Info(byte[] a, byte[] b, string label)
		{
			byte[] l = Encoding.ASCII.GetBytes(label);
			byte[] info = new byte[a.Length + b.Length + l.Length];
			Buffer.BlockCopy(a, 0, info, 0, a.Length);
			Buffer.BlockCopy(b, 0, info, a.Length, b.Length);
			Buffer.BlockCopy(l, 0, info, a.Length + b.Length, l.Length);
			return info;
		}

		// What each side shows the other to prove it holds the code
		public byte[] ClientProof() { return Proof(ClientMac, "client"); }
		public byte[] ServerProof() { return Proof(ServerMac, "server"); }

		private byte[] Proof(byte[] mackey, string label)
		{
			using(HMACSHA256 h = new HMACSHA256(mackey))
			{
				byte[] l = Encoding.ASCII.GetBytes(label);
				h.TransformBlock(l, 0, l.Length, null, 0);
				h.TransformBlock(ClientNonce, 0, ClientNonce.Length, null, 0);
				h.TransformFinalBlock(ServerNonce, 0, ServerNonce.Length);
				return h.Hash;
			}
		}

		public FrameCipher ClientToServer() { return new FrameCipher(ClientEncrypt, ClientMac, 1); }
		public FrameCipher ServerToClient() { return new FrameCipher(ServerEncrypt, ServerMac, 2); }
	}

	// AES-256-CBC with a fresh IV per frame and an HMAC-SHA256 tag over direction, frame counter, IV and ciphertext.
	// The counter is never sent: a replayed, dropped, reordered or moved frame fails its tag. One instance per direction.
	internal sealed class FrameCipher : IDisposable
	{
		public const int KeyBytes = 32;
		public const int IvBytes = 16;
		public const int TagBytes = 32;
		public const int Overhead = IvBytes + 16 + TagBytes;

		private readonly Aes aes;
		private readonly HMACSHA256 mac;
		private readonly byte direction;
		private readonly RandomNumberGenerator rng = RandomNumberGenerator.Create();
		private ulong counter;

		public FrameCipher(byte[] enckey, byte[] mackey, byte direction)
		{
			aes = Aes.Create();
			aes.KeySize = 256;
			aes.Key = enckey;
			aes.Mode = CipherMode.CBC;
			aes.Padding = PaddingMode.PKCS7;
			mac = new HMACSHA256(mackey);
			this.direction = direction;
		}

		public ulong Counter { get { return counter; } }

		public void Dispose()
		{
			aes.Dispose();
			mac.Dispose();
			rng.Dispose();
		}

		// IV, ciphertext and tag
		public byte[] Seal(byte[] plain, int offset, int length, FrameBuffers buffers)
		{
			byte[] iv = new byte[IvBytes];
			rng.GetBytes(iv);
			byte[] cipher;
			using(ICryptoTransform t = aes.CreateEncryptor(aes.Key, iv)) cipher = t.TransformFinalBlock(plain, offset, length);
			byte[] body = buffers.Take(IvBytes + cipher.Length + TagBytes);
			Buffer.BlockCopy(iv, 0, body, 0, IvBytes);
			Buffer.BlockCopy(cipher, 0, body, IvBytes, cipher.Length);
			byte[] tag = Tag(body, 0, IvBytes + cipher.Length, counter);
			Buffer.BlockCopy(tag, 0, body, IvBytes + cipher.Length, TagBytes);
			counter++;
			return body;
		}

		// Null when the tag fails or the padding is wrong; the tag is checked before anything is decrypted
		public byte[] Open(byte[] body, int offset, int length)
		{
			if(length < IvBytes + 16 + TagBytes || (length - IvBytes - TagBytes) % 16 != 0) return null;
			int covered = length - TagBytes;
			byte[] want = Tag(body, offset, covered, counter);
			int diff = 0;
			for(int i = 0; i < TagBytes; i++) diff |= want[i] ^ body[offset + covered + i];
			if(diff != 0) return null;

			byte[] iv = new byte[IvBytes];
			Buffer.BlockCopy(body, offset, iv, 0, IvBytes);
			byte[] plain;
			try
			{
				using(ICryptoTransform t = aes.CreateDecryptor(aes.Key, iv)) plain = t.TransformFinalBlock(body, offset + IvBytes, covered - IvBytes);
			}
			catch(CryptographicException)
			{
				return null;
			}
			counter++;
			return plain;
		}

		private byte[] Tag(byte[] data, int offset, int count, ulong frame)
		{
			byte[] head = new byte[9];
			head[0] = direction;
			for(int i = 0; i < 8; i++) head[1 + i] = (byte)(frame >> (8 * i));
			mac.Initialize();
			mac.TransformBlock(head, 0, head.Length, null, 0);
			mac.TransformFinalBlock(data, offset, count);
			return mac.Hash;
		}

		#region ================== HKDF (RFC 5869) on HMAC-SHA256

		public static byte[] HkdfExtract(byte[] salt, byte[] ikm)
		{
			using(HMACSHA256 h = new HMACSHA256(salt == null || salt.Length == 0 ? new byte[32] : salt)) return h.ComputeHash(ikm);
		}

		public static byte[] HkdfExpand(byte[] prk, byte[] info, int length)
		{
			if(length > 255 * 32) throw new ArgumentOutOfRangeException("length");
			byte[] okm = new byte[length];
			byte[] t = new byte[0];
			using(HMACSHA256 h = new HMACSHA256(prk))
			{
				int done = 0;
				for(byte i = 1; done < length; i++)
				{
					h.Initialize();
					h.TransformBlock(t, 0, t.Length, null, 0);
					h.TransformBlock(info, 0, info.Length, null, 0);
					h.TransformFinalBlock(new[] { i }, 0, 1);
					t = h.Hash;
					int n = Math.Min(t.Length, length - done);
					Buffer.BlockCopy(t, 0, okm, done, n);
					done += n;
				}
			}
			return okm;
		}

		#endregion
	}
}
