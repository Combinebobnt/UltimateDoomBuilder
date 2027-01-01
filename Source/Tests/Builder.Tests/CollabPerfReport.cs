using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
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
		public static SimStandIn VertexGrid(int side, bool undo = false)
		{
			SimStandIn peer = new SimStandIn(typeof(UniversalMapSetIO), undo);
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

		// A session on the stand-in's map, answered at once by an authority of its own
		private sealed class Loopback : ISessionSink
		{
			public readonly PeerSession Session;
			public readonly Authority Authority;
			public readonly ElementRegistry Registry;
			public readonly int Elements;
			private readonly List<Delta> sent = new List<Delta>();
			public int Refused, Found;

			public Loopback(SimStandIn peer)
			{
				ImageLimits limits = ImageLimits.ForFormat(peer.IO);
				Registry = ElementRegistry.FromMap(peer.Map, 1);
				SessionStartResult start = SessionStart.Capture(peer.Map, Registry, limits);
				if(!start.Ok) throw new InvalidOperationException("the map does not start a session: " + string.Join("; ", start.Refusals.Take(5)));
				Elements = start.Entries.Count;
				Authority = new Authority(start.Entries, limits);
				Session = new PeerSession(peer.Map, Registry, 1, start.Entries, limits, this, d => sent.Add(d), null);
			}

			public void EditRefused(RefusedEdit refused) { Refused++; }
			public void AuditFound(RecordType type, long id) { Found++; }

			// Everything sent is accepted and taken in
			public void Answer()
			{
				foreach(Delta d in sent) Session.Receive(Authority.Submit(d).ToSender);
				sent.Clear();
				Session.Drain();
				if(Refused != 0 || Session.Pending.Count != 0) throw new InvalidOperationException("the loopback session did not settle");
			}
		}

		// Gate 6 with the flushes: the flush at the commit's edit boundary (compares only) and the one after the final move
		public static void MoveTapsAndFlushes(TextWriter o)
		{
			SimStandIn peer = VertexGrid(100);
			MapSet map = peer.Map;
			Vertex[] vertices = map.Vertices.ToArray();
			Vector2D[] home = vertices.Select(v => v.Position).ToArray();
			List<double> off = new List<double>(), on = new List<double>(), boundary = new List<double>(), final = new List<double>();
			using(peer.Enter())
			{
				Loopback loop = new Loopback(peer);
				SessionTaps taps = loop.Session.Taps;
				Stopwatch part = new Stopwatch();
				Action atboundary = delegate
				{
					part.Restart();
					loop.Session.EditBoundary();
					part.Stop();
				};
				Action reset = delegate
				{
					loop.Answer();
					Home(map, vertices, home);
					loop.Session.Flush();
					loop.Answer();
				};

				// Warm up both sides
				Drag(map, vertices, home, atboundary);
				loop.Session.Flush();
				reset();
				for(int pair = 0; pair < Pairs; pair++)
				{
					for(int side = 0; side < 2; side++)
					{
						bool tapped = (side == 0) == (pair % 2 == 0);
						map.Observer = tapped ? taps : null;
						GC.Collect();
						Stopwatch sw = Stopwatch.StartNew();
						if(tapped)
						{
							Drag(map, vertices, home, atboundary);
							double b = part.Elapsed.TotalMilliseconds;
							part.Restart();
							Delta sent = loop.Session.Flush();
							part.Stop();
							sw.Stop();
							if(sent == null || sent.Changes.Count != vertices.Length) throw new InvalidOperationException("the final flush did not carry every vertex");
							boundary.Add(b);
							final.Add(part.Elapsed.TotalMilliseconds);
							on.Add(sw.Elapsed.TotalMilliseconds);
							reset();
						}
						else
						{
							Drag(map, vertices, home, null);
							sw.Stop();
							off.Add(sw.Elapsed.TotalMilliseconds);
							Home(map, vertices, home);
						}
					}
				}
				map.Observer = null;
			}
			double moff = Median(off), mon = Median(on), mb = Median(boundary), mf = Median(final);
			o.WriteLine("collab perf move taps+flushes: " + vertices.Length + " vertices, " + Frames + " frames, " + Pairs + " pairs, load " + Load());
			o.WriteLine("collab perf move taps+flushes: observer null " + moff.ToString("F1") + " ms (x4 " + (moff * 4).ToString("F0") + "), session " + mon.ToString("F1") + " ms (x4 " + (mon * 4).ToString("F0")
				+ "), ratio " + (mon / moff).ToString("F3") + " (line 1.10); boundary flush " + mb.ToString("F1") + " ms (x4 " + (mb * 4).ToString("F0") + "), final flush " + mf.ToString("F1") + " ms (x4 " + (mf * 4).ToString("F0") + ")");
		}

		// Gate 7: one whole audit pass with nothing to find, and the slice that fits 1 ms
		public static void Audit(TextWriter o, string name, SimStandIn peer)
		{
			using(peer.Enter())
			{
				Loopback loop = new Loopback(peer);
				List<double> passes = new List<double>();
				loop.Session.AuditAll();
				for(int run = 0; run < 9; run++)
				{
					GC.Collect();
					Stopwatch sw = Stopwatch.StartNew();
					int found = loop.Session.AuditAll();
					sw.Stop();
					if(found != 0) throw new InvalidOperationException("the audit found " + found + " changes in an untouched map");
					passes.Add(sw.Elapsed.TotalMilliseconds);
				}
				double pass = Median(passes), per = pass * 1000 / loop.Elements, per100k = per * 100;

				// The session's own slice, one per timer tick, and how long a pass over 100,000 elements takes at 10 ticks a second
				int slice = loop.Session.AuditSlice;
				List<double> slices = new List<double>();
				for(int run = 0; run < 400; run++)
				{
					Stopwatch sw = Stopwatch.StartNew();
					loop.Session.AuditStep(slice);
					sw.Stop();
					slices.Add(sw.Elapsed.TotalMilliseconds);
				}
				slices.Sort();
				int perpass = 0;
				do perpass++; while(!loop.Session.AuditStep(slice));
				do perpass++; while(!loop.Session.AuditStep(slice));
				perpass = (perpass + 1) / 2;
				double interval = perpass * (100000.0 / loop.Elements) / 10;
				loop.Session.Close();
				o.WriteLine("collab perf audit " + name + ": " + loop.Elements + " elements, pass " + pass.ToString("F1") + " ms, " + per.ToString("F2") + " us per element (x4 " + (per * 4).ToString("F2")
					+ "), 100,000 elements " + per100k.ToString("F0") + " ms (x4 " + (per100k * 4).ToString("F0") + ", gate 100); slice " + slice + " units (" + perpass + " slices a pass): median " + Median(slices).ToString("F2")
					+ " ms, p95 " + slices[slices.Count * 95 / 100].ToString("F2") + " ms, max " + slices[slices.Count - 1].ToString("F2") + " ms (line 1 ms raw); a pass over 100,000 at 10 slices a second takes "
					+ interval.ToString("F1") + " s (line 60), load " + Load());
			}
		}

		// What a session's start map costs on the wire: the upload's payload, then its frames as the chunker deflates them
		public static void Upload(TextWriter o, string name, SimStandIn peer)
		{
			using(peer.Enter())
			{
				ImageLimits limits = ImageLimits.ForFormat(peer.IO);
				ElementRegistry registry = ElementRegistry.FromMap(peer.Map, 1);
				SessionStartResult start = SessionStart.Capture(peer.Map, registry, limits);
				if(!start.Ok) throw new InvalidOperationException("the map does not start a session: " + string.Join("; ", start.Refusals.Take(5)));
				MapPayload payload = new MapPayload(false, limits, new byte[0], 0, MapPayload.FromTable(start.Entries));
				TransportLimits tl = TransportLimits.Default;
				long wire = 0, frames = 0;
				Stopwatch sw = Stopwatch.StartNew();
				foreach(byte[] frame in MessageChunker.Frames(payload, tl, 1, new FrameBuffers())) { wire += frame.Length; frames++; }
				sw.Stop();
				o.WriteLine("collab perf upload " + name + ": " + start.Entries.Count + " elements, payload " + payload.Length + " bytes (" + (payload.Length >> 20) + " MiB), "
					+ frames + " frames " + wire + " bytes deflated in " + sw.Elapsed.TotalMilliseconds.ToString("F0") + " ms; MaxMap " + (tl.MaxMap >> 20) + " MiB is "
					+ ((double)tl.MaxMap / payload.Length).ToString("F1") + "x the payload, load " + Load());
			}
		}

		public static void AuditGate(TextWriter o)
		{
			// 105 by 105 rooms: about 100,000 short records
			SimStandIn grid = new SimStandIn();
			using(grid.Enter()) SimMaps.Grid(grid, 105, 105, 11000);
			Audit(o, "grid", grid);
			Upload(o, "grid", grid);

			string? textmap = Environment.GetEnvironmentVariable("UDB_COLLAB_TEXTMAP");
			if(string.IsNullOrEmpty(textmap))
			{
				o.WriteLine("collab perf audit textmap: UDB_COLLAB_TEXTMAP not set, skipped");
				return;
			}
			SimStandIn real = new SimStandIn();
			using(real.Enter()) SimMaps.FromTextmap(real, File.ReadAllBytes(textmap));
			Audit(o, Path.GetFileName(textmap), real);
			Upload(o, Path.GetFileName(textmap), real);
		}

		private static string Ms(double ms) { return ms.ToString("F2") + " ms (x4 " + (ms * 4).ToString("F2") + ")"; }

		// The drag as the editor records it: nothing during the preview, one level for the commit's final move
		private static double RecordedDrag(UndoRig rig, Vertex[] vertices, Vector2D[] home)
		{
			MapSet map = rig.Map;
			rig.Undo.IgnorePropChanges = true;
			for(int f = 1; f <= Frames; f++)
			{
				Vector2D offset = new Vector2D(f * 8, f * 8);
				for(int i = 0; i < vertices.Length; i++) vertices[i].Move(home[i] + offset);
				map.Update(true, false);
			}
			for(int i = 0; i < vertices.Length; i++) vertices[i].Move(home[i]);
			rig.Undo.IgnorePropChanges = false;
			rig.Undo.CreateUndo("Drag");
			Vector2D final = new Vector2D(Frames * 8, Frames * 8);
			Stopwatch moves = Stopwatch.StartNew();
			for(int i = 0; i < vertices.Length; i++) vertices[i].Move(home[i] + final);
			moves.Stop();
			map.Update(true, false);
			return moves.Elapsed.TotalMilliseconds;
		}

		private static void UnrecordedHome(UndoRig rig, Vertex[] vertices, Vector2D[] home)
		{
			rig.Undo.IgnorePropChanges = true;
			Home(rig.Map, vertices, home);
			rig.Undo.IgnorePropChanges = false;
		}

		// The recorded drag alone and in a session (taps, the boundary flush in CreateUndo, records by ID, the delta's flush),
		// then the check before playback of that level and of a level that made as many elements
		public static void UndoRecording(TextWriter o)
		{
			using(UndoRig rig = new UndoRig(VertexGrid(100, true)))
			{
				MapSet map = rig.Map;
				Vertex[] vertices = map.Vertices.ToArray();
				Vector2D[] home = vertices.Select(v => v.Position).ToArray();
				List<double> solo = new List<double>(), shared = new List<double>(), solomoves = new List<double>(), sharedmoves = new List<double>();

				// Warm up both sides
				RecordedDrag(rig, vertices, home);
				UnrecordedHome(rig, vertices, home);
				rig.Join();
				RecordedDrag(rig, vertices, home);
				rig.Leave();
				UnrecordedHome(rig, vertices, home);
				for(int pair = 0; pair < Pairs; pair++)
				{
					for(int side = 0; side < 2; side++)
					{
						bool session = (side == 0) == (pair % 2 == 0);
						if(session) rig.Join();
						GC.Collect();
						Stopwatch sw = Stopwatch.StartNew();
						double moves = RecordedDrag(rig, vertices, home);
						if(session)
						{
							Delta sent = rig.Guard!.Session.Flush();
							sw.Stop();
							if(sent == null || sent.Changes.Count != vertices.Length) throw new InvalidOperationException("the flush after the drag did not carry every vertex");
							rig.Leave();
						}
						sw.Stop();
						(session ? shared : solo).Add(sw.Elapsed.TotalMilliseconds);
						(session ? sharedmoves : solomoves).Add(moves);
						UnrecordedHome(rig, vertices, home);
					}
				}
				double msolo = Median(solo), mshared = Median(shared), msm = Median(solomoves), mshm = Median(sharedmoves);
				o.WriteLine("collab perf undo record: " + vertices.Length + " vertices, " + Frames + " preview frames, " + Pairs + " pairs, load " + Load());
				// The session's moves also mark each vertex for the taps; its flushes are only in the whole drag and have their own line above
				o.WriteLine("collab perf undo record: the recorded moves alone " + msm.ToString("F1") + " ms (x4 " + (msm * 4).ToString("F0") + "), in a session " + mshm.ToString("F1") + " ms (x4 "
					+ (mshm * 4).ToString("F0") + "), ratio " + (mshm / msm).ToString("F3") + " (line 1.15); the drag alone with that difference added " + ((msolo + mshm - msm) / msolo).ToString("F3")
					+ "; whole drag alone " + msolo.ToString("F1") + " ms (x4 " + (msolo * 4).ToString("F0") + "), in a session with its flushes " + mshared.ToString("F1") + " ms (x4 "
					+ (mshared * 4).ToString("F0") + "), ratio " + (mshared / msolo).ToString("F3"));

				// The check before playback: every element of the level looked up, nothing written
				rig.Join();
				RecordedDrag(rig, vertices, home);
				rig.Sync();
				rig.Seal();
				o.WriteLine("collab perf undo check: a level that moved " + vertices.Length + " vertices " + Ms(CheckTime(rig)) + " (line 5 ms raw)");

				// Undoing this one removes everything it made, so each vertex is looked at for lines left standing on it
				const int side2 = 58;
				rig.Undo.CreateUndo("Make");
				map.BeginAddRemove();
				Vertex[,] v = new Vertex[side2, side2];
				for(int y = 0; y < side2; y++)
					for(int x = 0; x < side2; x++)
						v[x, y] = map.CreateVertex(new Vector2D(x * 64 + 16, y * 64 - 8192));
				int made = side2 * side2;
				for(int y = 0; y < side2; y++)
					for(int x = 0; x < side2; x++)
					{
						if(x + 1 < side2) { map.CreateLinedef(v[x, y], v[x + 1, y]); made++; }
						if(y + 1 < side2) { map.CreateLinedef(v[x, y], v[x, y + 1]); made++; }
					}
				map.EndAddRemove();
				map.Update(true, false);
				rig.Sync();
				rig.Seal();
				o.WriteLine("collab perf undo check: a level that made " + made + " vertices and lines " + Ms(CheckTime(rig)) + " (line 5 ms raw), load " + Load());
				rig.Leave();
			}
		}

		// Median time of the check on the newest level, which must be playable
		private static double CheckTime(UndoRig rig)
		{
			List<UndoSnapshot> levels = new List<UndoSnapshot> { rig.Undo.NextUndo };
			List<double> times = new List<double>();
			for(int run = 0; run < 31; run++)
			{
				Stopwatch sw = Stopwatch.StartNew();
				UndoRefusal refusal = rig.Guard!.Check(levels, false, "Undo");
				sw.Stop();
				if(refusal != null) throw new InvalidOperationException("the level cannot be undone: " + refusal.Sentence);
				times.Add(sw.Elapsed.TotalMilliseconds);
			}
			return Median(times);
		}

		// What another mapper's delta costs a long history: 2,000 levels of 50 vertices each, a delta of 100 vertices
		public static void UndoGuard(TextWriter o)
		{
			const int Levels = 2000, PerLevel = 50, PerDelta = 100, Runs = 31;

			// The other mapper's deltas come from a twin of the map, whose start IDs are the same
			List<Delta> remote = new List<Delta>();
			SimStandIn other = VertexGrid(100);
			using(other.Enter())
			{
				Loopback loop = new Loopback(other);
				Vertex[] theirs = other.Map.Vertices.ToArray();
				for(int run = 0; run <= Runs; run++)
				{
					for(int k = 0; k < PerDelta; k++) theirs[run * PerDelta + k].Move(theirs[run * PerDelta + k].Position + new Vector2D(0, 4));
					Delta d = loop.Session.Flush();
					if(d == null || d.Changes.Count != PerDelta) throw new InvalidOperationException("the twin's delta does not carry " + PerDelta + " vertices");
					remote.Add(d);
					loop.Answer();
				}
			}

			using(UndoRig rig = new UndoRig(VertexGrid(100, true)))
			{
				Vertex[] vertices = rig.Map.Vertices.ToArray();
				rig.Join();
				for(int level = 0; level < Levels; level++)
				{
					rig.Undo.CreateUndo("Move " + level);
					for(int k = 0; k < PerLevel; k++)
					{
						Vertex vertex = vertices[(level * PerLevel + k) % vertices.Length];
						vertex.Move(vertex.Position + new Vector2D(4, 0));
					}
					if(level % 100 == 99) rig.Sync();
				}
				rig.Seal();
				int held = rig.Undo.GetUndoList().Count(u => u.Session != null && u.Session.Changed.Count == PerLevel);

				// The last delta warms up; each of the others meets levels no delta before it blocked
				rig.Guard!.RemoteApplied(remote[Runs]);
				int before = Blocked(rig);
				List<double> times = new List<double>();
				for(int run = 0; run < Runs; run++)
				{
					Stopwatch sw = Stopwatch.StartNew();
					rig.Guard.RemoteApplied(remote[run]);
					sw.Stop();
					times.Add(sw.Elapsed.TotalMilliseconds);
				}
				int each = (Blocked(rig) - before) / Runs;
				if(each == 0) throw new InvalidOperationException("the deltas blocked no level");
				times.Sort();
				o.WriteLine("collab perf undo guard: a delta of " + PerDelta + " vertices against " + held + " levels of " + PerLevel + ", " + each + " levels blocked by each: median "
					+ Ms(Median(times)) + ", max " + times[times.Count - 1].ToString("F2") + " ms (line 1 ms raw), load " + Load());
				rig.Leave();
			}
		}

		private static int Blocked(UndoRig rig)
		{
			return rig.Undo.GetUndoList().Count(u => u.Session != null && u.Session.Block != null);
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
			CollabPerfReport.MoveTapsAndFlushes(Console.Out);
			CollabPerfReport.AuditGate(Console.Out);
			CollabPerfReport.UndoRecording(Console.Out);
			CollabPerfReport.UndoGuard(Console.Out);
		}
	}
}
