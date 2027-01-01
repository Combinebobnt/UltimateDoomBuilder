using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using System.Diagnostics;

namespace Builder.Tests
{
	// Timings for the performance gates, printed and never asserted: UDB_COLLAB_PERF=1 turns the report on
	internal static class CollabPerfReport
	{
		public const int Pairs = 15;
		public const int Frames = 30;

		public static bool Enabled { get { return Environment.GetEnvironmentVariable("UDB_COLLAB_PERF") == "1"; } }

		public static string Load()
		{
			try { return File.ReadAllText("/proc/loadavg").Trim(); }
			catch(Exception) { return "n/a"; }
		}

		public static double Median(List<double> values)
		{
			List<double> sorted = new List<double>(values);
			sorted.Sort();
			return sorted[sorted.Count / 2];
		}

		// A square grid of vertices joined by lines, no sides: what a large drag moves
		public static SimStandIn VertexGrid(int side)
		{
			SimStandIn peer = new SimStandIn();
			using(peer.Enter())
			{
				MapSet map = peer.Map;
				map.BeginAddRemove();
				Vertex[,] v = new Vertex[side, side];
				for(int y = 0; y < side; y++)
					for(int x = 0; x < side; x++)
						v[x, y] = map.CreateVertex(new Vector2D(x * 64, y * 64));
				for(int y = 0; y < side; y++)
					for(int x = 0; x < side; x++)
					{
						if(x + 1 < side) map.CreateLinedef(v[x, y], v[x + 1, y]);
						if(y + 1 < side) map.CreateLinedef(v[x, y], v[x, y + 1]);
					}
				map.EndAddRemove();
				map.Update(true, false);
			}
			return peer;
		}

		// The 2D drag's own sequence, headless: preview frames, then the commit's move back and move to the final place
		public static void Drag(MapSet map, Vertex[] vertices, Vector2D[] home, Action boundary)
		{
			for(int f = 1; f <= Frames; f++)
			{
				Vector2D offset = new Vector2D(f * 8, f * 8);
				for(int i = 0; i < vertices.Length; i++) vertices[i].Move(home[i] + offset);
				map.Update(true, false);
			}
			for(int i = 0; i < vertices.Length; i++) vertices[i].Move(home[i]);
			if(boundary != null) boundary();
			Vector2D final = new Vector2D(Frames * 8, Frames * 8);
			for(int i = 0; i < vertices.Length; i++) vertices[i].Move(home[i] + final);
			map.Update(true, false);
		}

		public static void Home(MapSet map, Vertex[] vertices, Vector2D[] home)
		{
			for(int i = 0; i < vertices.Length; i++) vertices[i].Move(home[i]);
			map.Update(true, false);
		}

		// Gate 6, taps only: the same drag with the observer null and set, interleaved
		public static void MoveTapsOnly(TextWriter o)
		{
			SimStandIn peer = VertexGrid(100);
			MapSet map = peer.Map;
			Vertex[] vertices = map.Vertices.ToArray();
			Vector2D[] home = vertices.Select(v => v.Position).ToArray();
			ElementRegistry registry = ElementRegistry.FromMap(map, 1);
			SessionTaps taps = new SessionTaps(registry);
			List<double> off = new List<double>(), on = new List<double>();
			using(peer.Enter())
			{
				// Warm up both sides
				Drag(map, vertices, home, null);
				Home(map, vertices, home);
				for(int pair = 0; pair < Pairs; pair++)
				{
					for(int side = 0; side < 2; side++)
					{
						// Alternate which side goes first
						bool tapped = (side == 0) == (pair % 2 == 0);
						map.Observer = tapped ? taps : null;
						GC.Collect();
						Stopwatch sw = Stopwatch.StartNew();
						Drag(map, vertices, home, null);
						sw.Stop();
						(tapped ? on : off).Add(sw.Elapsed.TotalMilliseconds);
						map.Observer = null;
						taps.Take();
						Home(map, vertices, home);
					}
				}
			}
			double moff = Median(off), mon = Median(on);
			o.WriteLine("collab perf move taps-only: " + vertices.Length + " vertices, " + Frames + " frames, " + Pairs + " pairs, load " + Load());
			o.WriteLine("collab perf move taps-only: observer null " + moff.ToString("F1") + " ms (x4 " + (moff * 4).ToString("F0") + "), set " + mon.ToString("F1") + " ms (x4 " + (mon * 4).ToString("F0") + "), ratio " + (mon / moff).ToString("F3") + " (gate 1.10)");
		}
	}

	[Collection("GeneralStatics")]
	public class CollabPerfTests
	{
		[Fact]
		public void PerfReport()
		{
			if(!CollabPerfReport.Enabled) return;
			CollabPerfReport.MoveTapsOnly(Console.Out);
		}
	}
}
