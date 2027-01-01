using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace CodeImp.DoomBuilder.Collab
{
	// The self-hosted shared editing server: an empty room that the first mapper's upload starts
	internal static class Program
	{
		public const int DefaultPort = 10766;

		private const string Usage =
			"Usage: UDBCollabServer [--port N] [--bind ADDRESS] [--max-peers N] [--stop-on-eof]\n" +
			"       UDBCollabServer --self-test [--seeds A-B]\n" +
			"\n" +
			"  --port N         TCP port to listen on (default 10766, 0 picks a free one)\n" +
			"  --bind ADDRESS   IPv4 address to listen on (default all interfaces)\n" +
			"  --max-peers N    most mappers connected at once (default 16)\n" +
			"  --stop-on-eof    stop when standard input ends (otherwise only Ctrl+C or a typed quit stops it)\n" +
			"  --self-test      run a scripted session over loopback and exit 0 if it passes\n" +
			"  --seeds A-B      the self-test's seeds (default 1-5)\n";

		private static readonly object consolelock = new object();

		private static void Print(string line) { lock(consolelock) Console.WriteLine(line); }

		private static int Fail(string message)
		{
			lock(consolelock) Console.Error.WriteLine(message);
			return 1;
		}

		private static int Main(string[] args)
		{
			int port = DefaultPort;
			IPAddress bind = IPAddress.Any;
			int maxpeers = TransportLimits.Default.MaxPeers;
			bool stoponeof = false, selftest = false;
			int firstseed = 1, lastseed = 5;

			for(int i = 0; i < args.Length; i++)
			{
				string a = args[i];
				string next = i + 1 < args.Length ? args[i + 1] : null;
				switch(a)
				{
					case "--port":
						if(next == null || !int.TryParse(next, out port) || port < 0 || port > 65535) return Fail("--port needs a number from 0 to 65535\n\n" + Usage);
						i++;
						break;
					case "--bind":
						if(next == null || !IPAddress.TryParse(next, out bind) || bind.AddressFamily != AddressFamily.InterNetwork) return Fail("--bind needs an IPv4 address\n\n" + Usage);
						i++;
						break;
					case "--max-peers":
						if(next == null || !int.TryParse(next, out maxpeers) || maxpeers < 1 || maxpeers > 1000) return Fail("--max-peers needs a number from 1 to 1000\n\n" + Usage);
						i++;
						break;
					case "--stop-on-eof":
						stoponeof = true;
						break;
					case "--self-test":
						selftest = true;
						break;
					case "--seeds":
						if(next == null || !ParseRange(next, out firstseed, out lastseed)) return Fail("--seeds needs a range like 1-20\n\n" + Usage);
						i++;
						break;
					case "--journal":
						return Fail("--journal is not supported yet");
					case "--help":
					case "-h":
					case "/?":
						Print(Usage);
						return 0;
					default:
						return Fail("Unknown option " + a + "\n\n" + Usage);
				}
			}

			if(selftest) return NetSelfTest.RunRange(firstseed, lastseed, Print) ? 0 : 1;
			return Serve(port, bind, maxpeers, stoponeof);
		}

		private static bool ParseRange(string text, out int first, out int last)
		{
			first = last = 0;
			string[] parts = text.Split('-');
			if(parts.Length == 1 && int.TryParse(parts[0], out first) && first >= 0)
			{
				last = first;
				return true;
			}
			return parts.Length == 2 && int.TryParse(parts[0], out first) && int.TryParse(parts[1], out last) && first >= 0 && last >= first;
		}

		private static int Serve(int port, IPAddress bind, int maxpeers, bool stoponeof)
		{
			TransportLimits tl = TransportLimits.Default;
			tl.MaxPeers = maxpeers;
			string code = RoomCode.Generate();
			AuthorityHost host = new AuthorityHost(code, tl) { Log = Print };
			Print("Room code: " + RoomCode.Format(code));
			try
			{
				host.StartEmpty(bind, port);
			}
			catch(SocketException e)
			{
				lock(consolelock) Console.Error.WriteLine("Cannot listen on " + bind + ":" + port + ": " + e.Message);
				return 2;
			}

			ManualResetEvent stop = new ManualResetEvent(false);
			Console.CancelKeyPress += (sender, e) =>
			{
				e.Cancel = true;
				stop.Set();
			};

			// SIGTERM, where the runtime turns it into a process exit
			AppDomain.CurrentDomain.ProcessExit += delegate { host.Stop(); };

			Thread input = new Thread(() =>
			{
				while(true)
				{
					string line;
					try { line = Console.ReadLine(); }
					catch(Exception) { line = null; }
					if(line == null)
					{
						if(stoponeof) stop.Set();
						return;
					}
					string command = line.Trim().ToLowerInvariant();
					if(command == "quit" || command == "exit") stop.Set();
					else if(command.Length > 0) Print("Type quit to stop the server.");
				}
			}) { IsBackground = true, Name = "console input" };
			input.Start();

			// The host can also end by itself, after an internal error
			while(!stop.WaitOne(250))
			{
				if(!host.Running) break;
			}
			host.Stop();
			return host.Fault == null ? 0 : 3;
		}
	}
}
