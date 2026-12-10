#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Geometry;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public enum SculptMode { Raise, Lower, Smooth, Flatten }

	public enum SculptFalloff { Smooth, Linear, Constant }

	public class SculptSettings
	{
		public const double MIN_RADIUS = 8.0, MAX_RADIUS = 4096.0, DEFAULT_RADIUS = 128.0;
		public const double MIN_SPEED = 1.0, MAX_SPEED = 1024.0, DEFAULT_SPEED = 64.0;

		public SculptMode Mode = SculptMode.Raise;
		public double Radius = DEFAULT_RADIUS;
		public double Speed = DEFAULT_SPEED;
		public SculptFalloff Falloff = SculptFalloff.Smooth;
		public bool KeepEdges = true;

		public SculptSettings Clone() { return (SculptSettings)MemberwiseClone(); }

		public static double ClampRadius(double r) { return double.IsNaN(r) ? DEFAULT_RADIUS : Math.Max(MIN_RADIUS, Math.Min(MAX_RADIUS, r)); }
		public static double ClampSpeed(double s) { return double.IsNaN(s) ? DEFAULT_SPEED : Math.Max(MIN_SPEED, Math.Min(MAX_SPEED, s)); }
	}

	// The vertices a brush can move, their terrain neighbours, and which of them border non-terrain
	public class TerrainGraph
	{
		public readonly Vector2D[] Positions;
		public readonly int[][] Neighbours;
		public readonly bool[] Edge;

		public int Count { get { return Positions.Length; } }

		public TerrainGraph(Vector2D[] positions, int[][] neighbours, bool[] edge)
		{
			if(neighbours.Length != positions.Length || edge.Length != positions.Length)
				throw new ArgumentException("Terrain graph arrays differ in length");
			Positions = positions;
			Neighbours = neighbours;
			Edge = edge;
		}

		public static TerrainGraph FromTriangles(Vector2D[] points, int[][] triangles, bool[] edge)
		{
			List<HashSet<int>> sets = new List<HashSet<int>>(points.Length);
			for(int i = 0; i < points.Length; i++) sets.Add(new HashSet<int>());
			foreach(int[] t in triangles)
			{
				for(int k = 0; k < 3; k++)
				{
					int a = t[k], b = t[(k + 1) % 3];
					sets[a].Add(b);
					sets[b].Add(a);
				}
			}

			int[][] neighbours = new int[points.Length][];
			for(int i = 0; i < points.Length; i++)
			{
				neighbours[i] = new int[sets[i].Count];
				sets[i].CopyTo(neighbours[i]);
				Array.Sort(neighbours[i]);
			}
			return new TerrainGraph(points, neighbours, edge);
		}
	}

	// Brush math for terrain sculpting, independent of the map
	public static class TerrainSculpt
	{
		// One slow tick (a GC pause, a rebuild) never applies more than this much time
		public const double MAX_TICK_SECONDS = 0.1;

		public static SculptMode Inverse(SculptMode mode)
		{
			switch(mode)
			{
				case SculptMode.Raise: return SculptMode.Lower;
				case SculptMode.Lower: return SculptMode.Raise;
				default: return mode;
			}
		}

		public static double Weight(double distance, double radius, SculptFalloff falloff)
		{
			if(radius <= 0 || distance >= radius || double.IsNaN(distance)) return 0.0;
			double t = Math.Max(0.0, distance) / radius;
			switch(falloff)
			{
				case SculptFalloff.Linear: return 1.0 - t;
				case SculptFalloff.Constant: return 1.0;
				default: return 0.5 * (1.0 + Math.Cos(Math.PI * t));
			}
		}

		// Moves acc in place for every vertex inside the brush and returns the ones that changed.
		// clampbound is the other plane's height per vertex (null: none); a floor never rises past it, a ceiling never drops below.
		public static List<int> Tick(TerrainGraph g, double[] acc, Vector2D centre, SculptSettings s, double dtseconds,
			double flattentarget, double[] clampbound, bool ceiling)
		{
			List<int> changed = new List<int>();
			double dt = Math.Max(0.0, Math.Min(MAX_TICK_SECONDS, dtseconds));
			if(dt <= 0.0 || double.IsNaN(dtseconds)) return changed;

			double rsq = s.Radius * s.Radius;
			List<int> inside = new List<int>();
			List<double> targets = new List<double>();
			for(int i = 0; i < g.Count; i++)
			{
				if(s.KeepEdges && g.Edge[i]) continue;
				double dsq = (g.Positions[i] - centre).GetLengthSq();
				if(dsq >= rsq) continue;
				double w = Weight(Math.Sqrt(dsq), s.Radius, s.Falloff);
				if(w <= 0.0) continue;

				double step = s.Speed * dt * w;
				double old = acc[i], next;
				switch(s.Mode)
				{
					case SculptMode.Raise: next = old + step; break;
					case SculptMode.Lower: next = old - step; break;
					case SculptMode.Smooth:
						int[] n = g.Neighbours[i];
						if(n.Length == 0) continue;
						double sum = 0.0;
						foreach(int j in n) sum += acc[j]; // acc is still the start-of-tick state here
						next = Toward(old, sum / n.Length, step);
						break;
					default: next = Toward(old, flattentarget, step); break;
				}

				if(clampbound != null && !double.IsNaN(clampbound[i]))
				{
					// Only stops further movement past the bound, so a vertex already beyond it never jumps
					if(ceiling) next = Math.Max(next, Math.Min(old, clampbound[i]));
					else next = Math.Min(next, Math.Max(old, clampbound[i]));
				}

				if(next != old)
				{
					inside.Add(i);
					targets.Add(next);
				}
			}

			// Applied after every target is known, so Smooth doesn't depend on vertex order
			for(int k = 0; k < inside.Count; k++)
			{
				acc[inside[k]] = targets[k];
				changed.Add(inside[k]);
			}
			return changed;
		}

		// Whether an accumulated height has moved far enough from the stroke start to write, and the integer to write.
		// Half a unit away can still round back to the start (64 -> 63.5 gives 64), which isn't a write.
		public static bool WriteValue(double start, double acc, out int value)
		{
			value = (int)Math.Round(acc, MidpointRounding.AwayFromZero);
			return !double.IsNaN(acc) && Math.Abs(acc - start) >= 0.5 && value != start;
		}

		private static double Toward(double from, double to, double step)
		{
			double d = to - from;
			if(Math.Abs(d) <= step) return to;
			return from + Math.Sign(d) * step;
		}
	}
}
