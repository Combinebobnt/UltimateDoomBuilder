using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Types;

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

	// Waits with deadlines, hosts on loopback, and records built for network tests
	internal static class NetKit
	{
		public const string Code = "0123456789ABCDEFGHJK";
		public const string OtherCode = "ZYXWVTSRQPNMKJHGFEDC";

		// Fails the test after the deadline, so a deadlock fails the gate instead of hanging it
		public static void Wait(Func<bool> done, string what, int ms = 10000)
		{
			long until = NetClock.NowMs + ms;
			while(!done())
			{
				if(NetClock.NowMs > until) Assert.Fail("timed out after " + ms + " ms waiting for " + what);
				Thread.Sleep(2);
			}
		}

		public static TransportLimits Limits()
		{
			TransportLimits tl = TransportLimits.Default;
			tl.MaxPendingPerAddress = 16;
			return tl;
		}

		public static AuthorityHost HostWithMap(TransportLimits? tl = null, List<string>? log = null, IList<TableEntry>? start = null)
		{
			AuthorityHost h = new AuthorityHost(Code, tl ?? Limits());
			if(log != null) h.Log = line => { lock(log) log.Add(line); };
			h.StartWithMap(start ?? TableKit.Start(), ImageLimits.Default, new byte[] { 7 }, IPAddress.Loopback, 0);
			return h;
		}

		public static AuthorityHost HostEmpty(TransportLimits? tl = null, List<string>? log = null)
		{
			AuthorityHost h = new AuthorityHost(Code, tl ?? Limits());
			if(log != null) h.Log = line => { lock(log) log.Add(line); };
			h.StartEmpty(IPAddress.Loopback, 0);
			return h;
		}

		public static bool Logged(List<string> log, string part)
		{
			lock(log) return log.Any(l => l.Contains(part));
		}

		// A fresh vertex of a peer's own
		public static Change NewVertex(int peer, int n, double x = 0, double y = 0)
		{
			long id = ElementId.Make(peer, n);
			return Change.Create(RecordType.Vertex, id, TableKit.Vertex(id, x, y));
		}

		// A vertex record carrying a string field of random letters, for messages of a chosen size
		public static byte[] PaddedVertex(long id, int letters, Random r)
		{
			char[] pad = new char[letters];
			for(int i = 0; i < letters; i++) pad[i] = (char)('a' + r.Next(26));
			VertexState s = new VertexState { X = ElementId.CounterOf(id), Y = ElementId.PeerOf(id), ZFloor = double.NaN, ZCeiling = double.NaN };
			s.Fields.Add(new FieldEntry("user_pad", (int)UniversalType.String, new string(pad)));
			return new ElementRecord { Type = RecordType.Vertex, Id = id, State = s }.Encode();
		}

		public static Change[] PaddedVertices(int peer, int first, int count, int letters, Random r)
		{
			Change[] all = new Change[count];
			for(int i = 0; i < count; i++)
			{
				long id = ElementId.Make(peer, first + i);
				all[i] = Change.Create(RecordType.Vertex, id, PaddedVertex(id, letters, r));
			}
			return all;
		}

		public static long Wait(List<string> log, string part, int ms = 10000)
		{
			long started = NetClock.NowMs;
			Wait(() => Logged(log, part), "a host log line with \"" + part + "\"", ms);
			return NetClock.NowMs - started;
		}

		// The start table plus every broadcast, in order
		public static ImageTable Replay(IList<TableEntry> start, IEnumerable<Broadcast> broadcasts)
		{
			ImageTable t = new ImageTable(ImageLimits.Default, false);
			foreach(TableEntry e in start) t.AddStart(e);
			foreach(Broadcast b in broadcasts)
			{
				Clash[] clashes;
				Assert.True(t.TryApply(b.Delta, b.Seq, out clashes, null), "broadcast " + b.Seq + " does not apply");
			}
			return t;
		}

		public static void Dispose(params IDisposable?[] all)
		{
			foreach(IDisposable? d in all)
			{
				try { if(d != null) d.Dispose(); } catch(Exception) { }
			}
		}
	}

	// Records every answer with the time it was pumped. While held it acts as a session that drains nothing.
	internal sealed class AnswerLog : IAnswerInbox
	{
		public readonly List<Answer> All = new List<Answer>();
		public readonly List<long> At = new List<long>();
		public volatile bool Hold;

		public int InboxCount { get { return Hold ? Count : 0; } }

		public void Receive(Answer a)
		{
			lock(All)
			{
				All.Add(a);
				At.Add(NetClock.NowMs);
			}
		}

		public List<T> Of<T>() where T : Answer { lock(All) return All.OfType<T>().ToList(); }
		public int Count { get { lock(All) return All.Count; } }
	}

	// A mapper through CollabClient that sends hand-built deltas and records what comes back
	internal sealed class ScriptPeer : IDisposable
	{
		public readonly CollabClient Client;
		public readonly AnswerLog Answers = new AnswerLog();
		public readonly List<LinkEvent> Events = new List<LinkEvent>();
		public SessionSnapshot? Snapshot;
		public long NextNumber = 1;
		private Thread? pumper;
		private volatile bool pumping;

		private ScriptPeer(CollabClient c) { Client = c; }

		public int Peer { get { return Client.Peer; } }

		public static ScriptPeer Connect(int port, string name, TransportLimits? tl = null, string code = NetKit.Code)
		{
			return new ScriptPeer(CollabClient.Connect("127.0.0.1", port, code, name, tl ?? NetKit.Limits()));
		}

		// Connects and waits for the welcome
		public static ScriptPeer Join(AuthorityHost host, string name, TransportLimits? tl = null)
		{
			ScriptPeer p = Connect(host.Port, name, tl);
			p.WaitFor(LinkEventKind.Welcome);
			return p;
		}

		public void Pump()
		{
			lock(Events)
			{
				Client.Pump(Answers);
				LinkEvent e;
				while(Client.TakeEvent(out e))
				{
					Events.Add(e);
					if(e.Kind == LinkEventKind.Snapshot) Snapshot = e.Snapshot;
				}
			}
		}

		// Pumps from a thread of its own, as an editor's UI thread would
		public void StartPumping()
		{
			pumping = true;
			pumper = new Thread(() => { while(pumping) { Pump(); Thread.Sleep(1); } }) { IsBackground = true };
			pumper.Start();
		}

		public bool Has(LinkEventKind kind) { lock(Events) return Events.Any(e => e.Kind == kind); }
		public LinkEvent? First(LinkEventKind kind) { lock(Events) return Events.FirstOrDefault(e => e.Kind == kind); }

		public LinkEvent WaitFor(LinkEventKind kind, int ms = 10000)
		{
			NetKit.Wait(() => { if(!pumping) Pump(); return Has(kind) || (kind != LinkEventKind.Refused && Has(LinkEventKind.Refused)); }, kind + " at " + Name, ms);
			LinkEvent? e = First(kind);
			Assert.True(e != null, "expected " + kind + ", got " + string.Join("; ", Events));
			return e!;
		}

		public void WaitAnswers(int count, int ms = 10000)
		{
			NetKit.Wait(() => { if(!pumping) Pump(); return Answers.Count >= count; }, count + " answers at peer " + Peer + " (has " + Answers.Count + ")", ms);
		}

		private string Name { get { return "peer " + Peer; } }

		public long Send(params Change[] changes)
		{
			Delta d = new Delta(Peer, NextNumber++);
			d.Changes.AddRange(changes);
			Assert.True(Client.Send(d), "the client refused to send");
			return d.Number;
		}

		public void Dispose()
		{
			pumping = false;
			if(pumper != null) pumper.Join(1000);
			Client.Dispose();
		}
	}

	// A peer driven frame by frame, for what an honest client never sends
	internal sealed class RawPeer : IDisposable
	{
		public readonly Socket Socket;
		public readonly TransportLimits Limits;
		public readonly FrameBuffers Buffers = new FrameBuffers();
		public HandshakeResult? Hs;
		private MessageReader reader;

		private RawPeer(Socket s, TransportLimits tl)
		{
			Socket = s;
			Limits = tl;
			reader = new MessageReader(tl, Buffers);
		}

		public static RawPeer Open(int port, TransportLimits? tl = null)
		{
			Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
			s.NoDelay = true;
			s.Connect(new IPEndPoint(IPAddress.Loopback, port));
			return new RawPeer(s, tl ?? NetKit.Limits());
		}

		// Opens and runs the client handshake; fails the test unless it is welcomed
		public static RawPeer Join(int port, string name = "raw", TransportLimits? tl = null)
		{
			RawPeer p = Open(port, tl);
			p.Hs = Handshake.Client(p.Socket, NetKit.Code, name, p.Limits, p.Buffers);
			Assert.True(p.Hs.Outcome == HandshakeOutcome.Ok, "raw join: " + p.Hs.Outcome + " " + p.Hs.Detail);
			return p;
		}

		public int Peer { get { return Hs!.Welcome.Peer; } }

		// The whole frame, header included, as it would go on the wire
		public byte[] SealFrame(byte[] plain)
		{
			byte[] body = Hs!.Send.Seal(plain, 0, plain.Length, Buffers);
			byte[] frame = new byte[FrameIo.HeaderBytes + body.Length];
			uint n = (uint)(body.Length + 1);
			frame[0] = (byte)n; frame[1] = (byte)(n >> 8); frame[2] = (byte)(n >> 16); frame[3] = (byte)(n >> 24);
			frame[4] = (byte)FrameKind.Sealed;
			Buffer.BlockCopy(body, 0, frame, FrameIo.HeaderBytes, body.Length);
			return frame;
		}

		public void SendPlain(byte[] plain) { SendRaw(SealFrame(plain)); }

		// A frame header claiming a body it never sends
		public static byte[] FrameHead(FrameKind kind, long bodylength)
		{
			uint n = (uint)(bodylength + 1);
			return new byte[] { (byte)n, (byte)(n >> 8), (byte)(n >> 16), (byte)(n >> 24), (byte)kind };
		}

		// The first chunk's header alone, claiming a total of its own
		public static byte[] ChunkHead(MessageType inner, long total, TransportLimits tl)
		{
			ImageWriter w = new ImageWriter(MessageChunker.ChunkHeader);
			w.U8((byte)MessageType.Chunk);
			w.U32(1);
			w.U8((byte)inner);
			w.I64(total);
			w.U32((uint)MessageChunker.CountOf(total, tl.ChunkBytes));
			w.U32(0);
			w.U8(0);
			return w.ToArray();
		}

		public void SendRaw(byte[] bytes)
		{
			int at = 0;
			while(at < bytes.Length) at += Socket.Send(bytes, at, bytes.Length - at, SocketFlags.None);
		}

		public void Send(NetMessage m, uint messageid = 1)
		{
			foreach(byte[] plain in MessageChunker.Frames(WireCodec.Source(m), Limits, messageid, Buffers)) SendPlain(plain);
		}

		public List<byte[]> Plains(NetMessage m, uint messageid = 1) { return MessageChunker.Frames(WireCodec.Source(m), Limits, messageid, Buffers).ToList(); }

		public static byte[] Plain(MessageType type, params byte[] payload)
		{
			byte[] b = new byte[1 + payload.Length];
			b[0] = (byte)type;
			Buffer.BlockCopy(payload, 0, b, 1, payload.Length);
			return b;
		}

		// The next whole message, a clear one included; null on a close or the deadline. Pings are answered unless told not to.
		public NetMessage? Read(int ms = 10000, bool answerpings = true)
		{
			long until = NetClock.NowMs + ms;
			try
			{
				while(true)
				{
					long left = until - NetClock.NowMs;
					if(left <= 0 || !Socket.Poll((int)(left * 1000), SelectMode.SelectRead)) return null;
					FrameKind kind;
					byte[] body;
					int length;
					if(!FrameIo.Read(Socket, Limits, Buffers, null, out kind, out body, out length)) return null;
					if(kind == FrameKind.Clear) return FrameIo.DecodeWhole(body, length, MessageType.Refused, MessageType.ServerHello);
					LastWasSealed = true;
					byte[]? plain = Hs!.Receive.Open(body, 0, length);
					Assert.True(plain != null, "a frame from the host failed its tag");
					NetMessage m;
					if(reader.Read(plain!, 0, plain!.Length, out m) != ReceiveStatus.Message) continue;
					if(m.Type == MessageType.Ping && answerpings)
					{
						Send(new SimpleMessage(MessageType.Pong) { Counter = ((SimpleMessage)m).Counter }, 0);
						continue;
					}
					if(m.Type == MessageType.Ping || m.Type == MessageType.Pong) continue;
					return m;
				}
			}
			catch(Exception)
			{
				return null;
			}
		}

		public bool LastWasSealed;

		// Reads until the host closes; the messages seen on the way
		public List<NetMessage> ReadToClose(int ms = 10000)
		{
			List<NetMessage> seen = new List<NetMessage>();
			long until = NetClock.NowMs + ms;
			while(NetClock.NowMs < until)
			{
				NetMessage? m = Read((int)Math.Max(1, until - NetClock.NowMs));
				if(m == null) break;
				seen.Add(m);
			}
			return seen;
		}

		// True when the host closed the socket within the time
		public bool Closed(int ms = 10000)
		{
			long until = NetClock.NowMs + ms;
			byte[] sink = new byte[65536];
			try
			{
				while(true)
				{
					long left = until - NetClock.NowMs;
					if(left <= 0) return false;
					if(!Socket.Poll((int)(left * 1000), SelectMode.SelectRead)) return false;
					if(Socket.Receive(sink) <= 0) return true;
				}
			}
			catch(SocketException)
			{
				return true;
			}
		}

		public void Dispose() { try { Socket.Close(); } catch(Exception) { } }
	}

	// The standalone server as its own process, with its output lines collected as they come
	internal sealed class ServerProcess : IDisposable
	{
		public readonly Process Process;
		private readonly List<string> output = new List<string>();
		private readonly List<string> errors = new List<string>();
		public string Code = "";
		public int Port;

		// UDB_COLLAB_SERVER, else Build/ found by walking up from the test assembly; never a skip
		public static string ExePath()
		{
			string? env = Environment.GetEnvironmentVariable("UDB_COLLAB_SERVER");
			if(!string.IsNullOrEmpty(env))
			{
				Assert.True(File.Exists(env), "UDB_COLLAB_SERVER names " + env + ", which does not exist");
				return env!;
			}
			for(DirectoryInfo? d = new DirectoryInfo(Path.GetDirectoryName(typeof(ServerProcess).Assembly.Location)!); d != null; d = d.Parent)
			{
				string path = Path.Combine(d.FullName, "Build", "UDBCollabServer.exe");
				if(File.Exists(path)) return path;
			}
			Assert.Fail("UDBCollabServer.exe not found: set UDB_COLLAB_SERVER or build the server into Build/");
			return "";
		}

		private ServerProcess(params string[] args)
		{
			string exe = ExePath();
			string quoted = string.Join(" ", args.Select(a => "\"" + a + "\""));
			bool windows = Environment.OSVersion.Platform == PlatformID.Win32NT;
			ProcessStartInfo info = new ProcessStartInfo
			{
				FileName = windows ? exe : "mono",
				Arguments = windows ? quoted : "\"" + exe + "\" " + quoted,
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardInput = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true
			};
			Process = new Process { StartInfo = info };
			Process.OutputDataReceived += (sender, e) => { if(e.Data != null) lock(output) output.Add(e.Data); };
			Process.ErrorDataReceived += (sender, e) => { if(e.Data != null) lock(errors) errors.Add(e.Data); };
			Assert.True(Process.Start(), "the server process did not start");
			Process.BeginOutputReadLine();
			Process.BeginErrorReadLine();
		}

		public static ServerProcess Run(params string[] args) { return new ServerProcess(args); }

		// Listening on loopback at a port the OS picks, with the code and port read from its first lines
		public static ServerProcess Serve(params string[] extra)
		{
			ServerProcess s = new ServerProcess(new[] { "--port", "0", "--bind", "127.0.0.1" }.Concat(extra).ToArray());
			try
			{
				string code = s.WaitLine("Room code: ").Substring("Room code: ".Length);
				Assert.True(RoomCode.Normalize(code) != null, "the room code line names \"" + code + "\", which is not a room code");
				s.Code = code;
				string listening = s.WaitLine("Listening on 127.0.0.1:");
				Assert.True(int.TryParse(listening.Substring("Listening on 127.0.0.1:".Length), out s.Port) && s.Port > 0, "no port in \"" + listening + "\"");
			}
			catch
			{
				s.Dispose();
				throw;
			}
			return s;
		}

		public List<string> Output { get { lock(output) return output.ToList(); } }
		public List<string> Errors { get { lock(errors) return errors.ToList(); } }

		private string Seen { get { return "\nstdout:\n" + string.Join("\n", Output) + "\nstderr:\n" + string.Join("\n", Errors); } }

		public string WaitLine(string start, int ms = 10000)
		{
			string? found = null;
			long until = NetClock.NowMs + ms;
			while((found = Output.FirstOrDefault(l => l.StartsWith(start, StringComparison.Ordinal))) == null)
			{
				if(Process.HasExited)
				{
					// Lets the output reader reach the end before the last look
					Process.WaitForExit();
					found = Output.FirstOrDefault(l => l.StartsWith(start, StringComparison.Ordinal));
					if(found != null) break;
					Assert.Fail("the server exited with " + Process.ExitCode + " before a line starting \"" + start + "\"" + Seen);
				}
				if(NetClock.NowMs > until) Assert.Fail("no server line starting \"" + start + "\" after " + ms + " ms" + Seen);
				Thread.Sleep(5);
			}
			return found!;
		}

		// The exit code; a server still running at the deadline is killed and fails the test
		public int WaitExit(int ms = 10000)
		{
			if(!Process.WaitForExit(ms))
			{
				Kill();
				Assert.Fail("the server was still running after " + ms + " ms" + Seen);
			}
			// The parameterless wait also waits for the output readers to reach the end
			Process.WaitForExit();
			return Process.ExitCode;
		}

		public void Type(string line)
		{
			Process.StandardInput.WriteLine(line);
			Process.StandardInput.Flush();
		}

		private bool inputclosed;

		public void CloseInput()
		{
			inputclosed = true;
			Process.StandardInput.Close();
		}

		private void Kill()
		{
			try { if(!Process.HasExited) Process.Kill(); } catch(Exception) { }
			try { Process.WaitForExit(5000); } catch(Exception) { }
		}

		public void Dispose()
		{
			try
			{
				if(!Process.HasExited)
				{
					if(inputclosed) Kill();
					else
					{
						try { Type("quit"); } catch(Exception) { }
						if(!Process.WaitForExit(5000)) Kill();
					}
				}
			}
			catch(Exception) { }
			Process.Dispose();
		}
	}
}
