using System;

namespace CodeImp.DoomBuilder.Collab
{
	internal static class Program
	{
		private static int Main(string[] args)
		{
			Console.WriteLine("Room code: " + RoomCode.Format(RoomCode.Generate()));
			return 0;
		}
	}
}
