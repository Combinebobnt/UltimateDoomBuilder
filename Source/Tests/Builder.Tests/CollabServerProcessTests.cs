using CodeImp.DoomBuilder.Collab;

namespace Builder.Tests
{
	// The standalone server as users run it: its own process, its printed lines and its exit codes
	public class CollabServerProcessTests
	{
		[Fact]
		public void TheServerPrintsItsCodeAndAnEmptyRoomAndQuitStopsIt()
		{
			ServerProcess server = ServerProcess.Serve();
			ScriptPeer? peer = null;
			try
			{
				server.WaitLine("Room is empty: waiting for the first mapper to upload a map.");
				peer = ScriptPeer.Connect(server.Port, "mapper", null, server.Code);
				Assert.Equal(RoomState.Empty, peer.WaitFor(LinkEventKind.Welcome).State);
				server.WaitLine("Peer 1 joined: \"mapper\"");

				server.Type("quit");
				Assert.Equal(0, server.WaitExit());
				Assert.True(server.Output.Any(l => l.StartsWith("Stopped: ", StringComparison.Ordinal)), string.Join("\n", server.Output));
				peer.WaitFor(LinkEventKind.SessionEnd);
			}
			finally
			{
				NetKit.Dispose(peer, server);
			}
		}

		[Fact]
		public void ASecondServerOnTheSamePortExitsWithTwo()
		{
			ServerProcess first = ServerProcess.Serve();
			ServerProcess? second = null;
			try
			{
				second = ServerProcess.Run("--port", first.Port.ToString(), "--bind", "127.0.0.1");
				Assert.Equal(2, second.WaitExit());
				Assert.True(second.Errors.Any(l => l.StartsWith("Cannot listen on 127.0.0.1:" + first.Port, StringComparison.Ordinal)), string.Join("\n", second.Errors));
				Assert.False(first.Process.HasExited, "the first server stopped");
			}
			finally
			{
				NetKit.Dispose(second, first);
			}
		}

		[Fact]
		public void TheJournalOptionAndUnknownOptionsAreRefused()
		{
			using(ServerProcess journal = ServerProcess.Run("--journal", "room.journal"))
			{
				Assert.Equal(1, journal.WaitExit());
				Assert.Contains("--journal is not supported yet", string.Join("\n", journal.Errors));
				Assert.False(journal.Output.Any(l => l.StartsWith("Room code: ", StringComparison.Ordinal)), "a refused start printed a code");
			}
			using(ServerProcess unknown = ServerProcess.Run("--colour"))
			{
				Assert.Equal(1, unknown.WaitExit());
				Assert.Contains("Unknown option --colour", string.Join("\n", unknown.Errors));
			}
		}

		[Fact]
		public void EndOfInputStopsTheServerOnlyWithStopOnEof()
		{
			using(ServerProcess server = ServerProcess.Serve("--stop-on-eof"))
			{
				server.CloseInput();
				Assert.Equal(0, server.WaitExit());
			}
		}

		[Fact]
		public void WithoutStopOnEofTheServerKeepsServingAfterInputEnds()
		{
			ServerProcess server = ServerProcess.Serve();
			ScriptPeer? peer = null;
			try
			{
				server.CloseInput();
				Thread.Sleep(1000);
				Assert.False(server.Process.HasExited, "the server stopped when its input ended");
				peer = ScriptPeer.Connect(server.Port, "late", null, server.Code);
				Assert.Equal(RoomState.Empty, peer.WaitFor(LinkEventKind.Welcome).State);
				Assert.False(server.Process.HasExited, "the server stopped");
			}
			finally
			{
				NetKit.Dispose(peer, server);
			}
		}

		[Fact]
		public void AWrongCodeIsRefusedAndLogged()
		{
			ServerProcess server = ServerProcess.Serve();
			ScriptPeer? peer = null;
			try
			{
				string wrong = RoomCode.Normalize(server.Code) == NetKit.OtherCode ? NetKit.Code : NetKit.OtherCode;
				peer = ScriptPeer.Connect(server.Port, "stranger", null, wrong);
				Assert.Equal(HandshakeOutcome.WrongCode, peer.WaitFor(LinkEventKind.Refused).Outcome);
				server.WaitLine("Refused a connection from 127.0.0.1: wrong room code");
			}
			finally
			{
				NetKit.Dispose(peer, server);
			}
		}
	}
}
