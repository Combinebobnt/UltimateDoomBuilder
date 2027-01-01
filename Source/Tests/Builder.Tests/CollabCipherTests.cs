using System.Net;
using System.Net.Sockets;
using CodeImp.DoomBuilder.Collab;

namespace Builder.Tests
{
	// Key derivation, sealed frames, room codes and both sides of the handshake
	public class CollabCipherTests
	{
		private static byte[] Run(int from, int count)
		{
			byte[] b = new byte[count];
			for(int i = 0; i < count; i++) b[i] = (byte)(from + i);
			return b;
		}

		private static byte[] Repeat(byte v, int count)
		{
			byte[] b = new byte[count];
			for(int i = 0; i < count; i++) b[i] = v;
			return b;
		}

		private static void Hkdf(byte[] ikm, byte[] salt, byte[] info, int length, string prk, string okm)
		{
			byte[] gotprk = FrameCipher.HkdfExtract(salt, ikm);
			Assert.Equal(prk, CollabTest.Hex(gotprk));
			Assert.Equal(okm, CollabTest.Hex(FrameCipher.HkdfExpand(gotprk, info, length)));
		}

		[Fact]
		public void HkdfMatchesRfc5869Case1()
		{
			Hkdf(Repeat(0x0b, 22), Run(0x00, 13), Run(0xf0, 10), 42,
				"077709362c2e32df0ddc3f0dc47bba6390b6c73bb50f9c3122ec844ad7c2b3e5",
				"3cb25f25faacd57a90434f64d0362f2a2d2d0a90cf1a5a4c5db02d56ecc4c5bf34007208d5b887185865");
		}

		[Fact]
		public void HkdfMatchesRfc5869Case2()
		{
			Hkdf(Run(0x00, 80), Run(0x60, 80), Run(0xb0, 80), 82,
				"06a6b88c5853361a06104c9ceb35b45cef760014904671014a193f40c15fc244",
				"b11e398dc80327a1c8e7f78c596a49344f012eda2d4efad8a050cc4c19afa97c59045a99cac7827271cb41c65e590e09da3275600c2f09b8367793a9aca3db71cc30c58179ec3e87c14c01d5c1f3434f1d87");
		}

		[Fact]
		public void HkdfMatchesRfc5869Case3()
		{
			Hkdf(Repeat(0x0b, 22), new byte[0], new byte[0], 42,
				"19ef24a32c717b167f33a91d6f648bdf96596776afdb6377ac434c1c293ccb04",
				"8da4e775a563c18f715f802a063c5a31b8a11f5c5ee1879ec3454e5f3c738d2d9d201395faa4b61a96c8");
		}

		private const string Code = "0123456789ABCDEFGHJK";

		private static ConnectionKeys Keys(string code = Code, byte c = 1, byte s = 2)
		{
			return ConnectionKeys.Derive(code, Repeat(c, WireCodec.NonceBytes), Repeat(s, WireCodec.NonceBytes));
		}

		private static byte[] Seal(FrameCipher f, byte[] plain) { return f.Seal(plain, 0, plain.Length, new FrameBuffers()); }
		private static byte[] Open(FrameCipher f, byte[] body) { return f.Open(body, 0, body.Length); }

		[Fact]
		public void SealedFramesRoundTripInOrder()
		{
			ConnectionKeys k = Keys();
			using(FrameCipher send = k.ClientToServer())
			using(FrameCipher receive = Keys().ClientToServer())
			{
				foreach(int size in new[] { 0, 1, 15, 16, 17, 1000, 70000 })
				{
					byte[] plain = Run(size, size);
					byte[] body = Seal(send, plain);
					Assert.Equal(CollabTest.Hex(plain), CollabTest.Hex(Open(receive, body)!));
				}
				Assert.Equal(7UL, receive.Counter);
			}
		}

		[Fact]
		public void FlippedBitsAreRefused()
		{
			byte[] plain = Run(3, 100);
			using(FrameCipher probe = Keys().ClientToServer())
			{
				int length = Seal(probe, plain).Length;
				for(int at = 0; at < length; at += 7)
				{
					using(FrameCipher send = Keys().ClientToServer())
					using(FrameCipher receive = Keys().ClientToServer())
					{
						byte[] body = Seal(send, plain);
						body[at] ^= 0x10;
						Assert.Null(Open(receive, body));
						Assert.Equal(0UL, receive.Counter);
					}
				}
			}
		}

		[Fact]
		public void ReplayedDroppedAndReorderedFramesAreRefused()
		{
			using(FrameCipher send = Keys().ClientToServer())
			using(FrameCipher receive = Keys().ClientToServer())
			{
				byte[] a = Seal(send, Run(1, 40));
				byte[] b = Seal(send, Run(2, 40));
				byte[] c = Seal(send, Run(3, 40));
				Assert.NotNull(Open(receive, a));

				// replayed
				Assert.Null(Open(receive, a));

				// b dropped: c is refused where b was due
				Assert.Null(Open(receive, c));
				Assert.NotNull(Open(receive, b));
				Assert.NotNull(Open(receive, c));
			}
		}

		[Fact]
		public void AFrameMovedToTheOtherDirectionOrConnectionIsRefused()
		{
			ConnectionKeys k = Keys();
			byte[] plain = Run(9, 64);
			using(FrameCipher c2s = k.ClientToServer())
			using(FrameCipher s2c = Keys().ServerToClient())
			{
				Assert.Null(Open(s2c, Seal(c2s, plain)));
			}

			// Same code, other nonces: another connection's keys
			using(FrameCipher a = Keys(Code, 1, 2).ClientToServer())
			using(FrameCipher b = Keys(Code, 1, 3).ClientToServer())
			{
				Assert.Null(Open(b, Seal(a, plain)));
			}

			// The same key on both directions still fails on the direction byte
			using(FrameCipher one = new FrameCipher(k.ClientEncrypt, k.ClientMac, 1))
			using(FrameCipher two = new FrameCipher(k.ClientEncrypt, k.ClientMac, 2))
			{
				Assert.Null(Open(two, Seal(one, plain)));
			}
		}

		[Fact]
		public void ProofsDependOnCodeAndNonces()
		{
			Assert.True(RoomCode.SameBytes(Keys().ClientProof(), Keys().ClientProof()));
			Assert.False(RoomCode.SameBytes(Keys().ClientProof(), Keys().ServerProof()));
			Assert.False(RoomCode.SameBytes(Keys().ClientProof(), Keys("0123456789ABCDEFGHJM").ClientProof()));
			Assert.False(RoomCode.SameBytes(Keys().ClientProof(), Keys(Code, 1, 3).ClientProof()));
		}

		[Fact]
		public void RoomCodesNormalizeAndAreDistinct()
		{
			string code = RoomCode.Generate();
			Assert.Equal(RoomCode.Length, code.Length);
			Assert.Equal(code, RoomCode.Normalize(RoomCode.Format(code)));
			Assert.Equal(code, RoomCode.Normalize(" " + RoomCode.Format(code).ToLowerInvariant() + " "));
			Assert.Equal("01101-ABCDE-FGHJK-MNPQR", RoomCode.Format("OIL01ABCDEFGHJKMNPQR"));
			Assert.Equal("0111ABCDEFGHJKMNPQRS", RoomCode.Normalize("oil1a-bcdef ghjkm-npqrs"));
			Assert.Null(RoomCode.Normalize("0123456789ABCDEFGHJ"));
			Assert.Null(RoomCode.Normalize("0123456789ABCDEFGHJKM"));
			Assert.Null(RoomCode.Normalize("0123456789ABCDEFGHJU"));
			Assert.Null(RoomCode.Normalize(null));

			HashSet<string> seen = new HashSet<string>();
			for(int i = 0; i < 1000; i++) Assert.True(seen.Add(RoomCode.Generate()), "repeated code");
		}

		// A connected socket pair on loopback
		internal static void Pair(out Socket client, out Socket server)
		{
			using(Socket listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
			{
				listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
				listener.Listen(1);
				client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
				client.NoDelay = true;
				client.Connect(listener.LocalEndPoint!);
				server = listener.Accept();
				server.NoDelay = true;
			}
		}

		private static void Handshakes(string servercode, string clientcode, out HandshakeResult server, out HandshakeResult client, out Socket clientsocket, out Socket serversocket)
		{
			Pair(out clientsocket, out serversocket);
			TransportLimits tl = TransportLimits.Default;
			HandshakeResult? s = null;
			Socket ss = serversocket;
			Thread t = new Thread(() => { s = Handshake.Server(ss, servercode, tl, new FrameBuffers(), null); });
			t.IsBackground = true;
			t.Start();
			client = Handshake.Client(clientsocket, clientcode, "tester", tl, new FrameBuffers());
			Assert.True(t.Join(10000), "server handshake did not finish");
			server = s!;
		}

		[Fact]
		public void TheRightCodeJoinsAndBothSidesShareKeys()
		{
			HandshakeResult server, client;
			Socket cs, ss;
			Pair(out cs, out ss);
			try
			{
				TransportLimits tl = TransportLimits.Default;
				HandshakeResult? s = null;
				Thread t = new Thread(() =>
				{
					s = Handshake.Server(ss, Code, tl, new FrameBuffers(), null);
					if(s.Outcome != HandshakeOutcome.Ok) return;
					byte[] welcome = Handshake.Plain(new WelcomeMessage { Proof = s.ServerProof, Peer = 3, State = RoomState.Empty });
					byte[] body = s.Send.Seal(welcome, 0, welcome.Length, new FrameBuffers());
					FrameIo.Write(ss, FrameKind.Sealed, body, body.Length);
				});
				t.IsBackground = true;
				t.Start();
				client = Handshake.Client(cs, Code, "tester", tl, new FrameBuffers());
				Assert.True(t.Join(10000), "server handshake did not finish");
				server = s!;
				Assert.Equal(HandshakeOutcome.Ok, server.Outcome);
				Assert.Equal("tester", server.Name);
				Assert.Equal(HandshakeOutcome.Ok, client.Outcome);
				Assert.Equal(3, client.Welcome.Peer);
				Assert.Equal(RoomState.Empty, client.Welcome.State);

				// The next frame each way opens on the other side
				byte[] ping = Handshake.Plain(new SimpleMessage(MessageType.Ping) { Counter = 5 });
				byte[] sealedping = client.Send.Seal(ping, 0, ping.Length, new FrameBuffers());
				Assert.Equal(CollabTest.Hex(ping), CollabTest.Hex(server.Receive.Open(sealedping, 0, sealedping.Length)!));
			}
			finally
			{
				cs.Close();
				ss.Close();
			}
		}

		[Fact]
		public void AWrongCodeFailsTheFirstSealedFrameOnBothSides()
		{
			HandshakeResult server, client;
			Socket cs, ss;
			Handshakes(Code, "0123456789ABCDEFGHJM", out server, out client, out cs, out ss);
			try
			{
				Assert.Equal(HandshakeOutcome.WrongCode, server.Outcome);
				Assert.Equal(HandshakeOutcome.WrongCode, client.Outcome);
				Assert.Contains("wrong room code", client.Detail);
			}
			finally
			{
				cs.Close();
				ss.Close();
			}
		}

		[Fact]
		public void AServerThatIsFullSaysSoInItsHello()
		{
			Socket cs, ss;
			Pair(out cs, out ss);
			try
			{
				TransportLimits tl = TransportLimits.Default;
				HandshakeResult? s = null;
				Thread t = new Thread(() => { s = Handshake.Server(ss, Code, tl, new FrameBuffers(), () => true); });
				t.IsBackground = true;
				t.Start();
				HandshakeResult client = Handshake.Client(cs, Code, "tester", tl, new FrameBuffers());
				Assert.True(t.Join(10000));
				Assert.Equal(HandshakeOutcome.Full, s!.Outcome);
				Assert.Equal(HandshakeOutcome.Full, client.Outcome);
			}
			finally
			{
				cs.Close();
				ss.Close();
			}
		}

		[Fact]
		public void AnOtherVersionIsRefusedInTheHello()
		{
			Socket cs, ss;
			Pair(out cs, out ss);
			try
			{
				TransportLimits tl = TransportLimits.Default;
				HandshakeResult? s = null;
				Thread t = new Thread(() => { s = Handshake.Server(ss, Code, tl, new FrameBuffers(), null); });
				t.IsBackground = true;
				t.Start();
				FrameIo.WriteClear(cs, new ClientHelloMessage { Version = WireCodec.Version + 1, Nonce = Repeat(1, WireCodec.NonceBytes) });
				FrameKind kind;
				byte[] body;
				int length;
				Assert.True(FrameIo.Read(cs, tl, new FrameBuffers(), null, out kind, out body, out length));
				ServerHelloMessage hello = (ServerHelloMessage)FrameIo.DecodeWhole(body, length, MessageType.ServerHello, MessageType.ServerHello);
				Assert.Equal(HelloResult.VersionMismatch, hello.Result);
				Assert.True(t.Join(10000));
				Assert.Equal(HandshakeOutcome.VersionMismatch, s!.Outcome);
			}
			finally
			{
				cs.Close();
				ss.Close();
			}
		}

		// Before its proof is checked a stranger's Join claim is held to a small cap, not the sealed frame cap
		[Fact]
		public void AnOversizedJoinIsRefusedBeforeAllocating()
		{
			Socket cs, ss;
			Pair(out cs, out ss);
			try
			{
				TransportLimits tl = TransportLimits.Default;
				FrameBuffers fb = new FrameBuffers();
				HandshakeResult? s = null;
				Thread t = new Thread(() => { s = Handshake.Server(ss, Code, tl, fb, null); });
				t.IsBackground = true;
				t.Start();
				FrameIo.WriteClear(cs, new ClientHelloMessage { Version = WireCodec.Version, Nonce = Repeat(1, WireCodec.NonceBytes) });
				FrameKind kind;
				byte[] body;
				int length;
				Assert.True(FrameIo.Read(cs, tl, new FrameBuffers(), null, out kind, out body, out length));

				// Well under the sealed frame cap, over the Join cap
				int claim = Handshake.MaxJoinFrame * 64;
				Assert.True(claim < tl.MaxSealedBody);
				uint n = (uint)(claim + 1);
				cs.Send(new byte[] { (byte)n, (byte)(n >> 8), (byte)(n >> 16), (byte)(n >> 24), (byte)FrameKind.Sealed });
				Assert.True(t.Join(10000));
				Assert.Equal(HandshakeOutcome.Failed, s!.Outcome);
				Assert.Contains("over the cap", s.Detail);
				Assert.InRange(fb.Largest, 1L, (long)tl.MaxClearFrame);
			}
			finally
			{
				cs.Close();
				ss.Close();
			}
		}

		[Fact]
		public void ASilentStrangerTimesOut()
		{
			Socket cs, ss;
			Pair(out cs, out ss);
			try
			{
				TransportLimits tl = TransportLimits.Default;
				tl.HelloTimeoutMs = 200;
				long started = NetClock.NowMs;
				HandshakeResult s = Handshake.Server(ss, Code, tl, new FrameBuffers(), null);
				Assert.Equal(HandshakeOutcome.Failed, s.Outcome);
				Assert.InRange(NetClock.NowMs - started, 150L, 5000L);
			}
			finally
			{
				cs.Close();
				ss.Close();
			}
		}

		[Fact]
		public void OversizedAndSealedHellosAreRefusedBeforeAllocating()
		{
			foreach(FrameKind kind in new[] { FrameKind.Clear, FrameKind.Sealed })
			{
				Socket cs, ss;
				Pair(out cs, out ss);
				try
				{
					TransportLimits tl = TransportLimits.Default;
					FrameBuffers fb = new FrameBuffers();
					byte[] head = { 0xff, 0xff, 0xff, 0x7f, (byte)kind };
					cs.Send(head);
					HandshakeResult s = Handshake.Server(ss, Code, tl, fb, null);
					Assert.Equal(HandshakeOutcome.Failed, s.Outcome);
					Assert.Contains("over the cap", s.Detail);
					Assert.Equal(0L, fb.Largest);
				}
				finally
				{
					cs.Close();
					ss.Close();
				}
			}
		}
	}
}
