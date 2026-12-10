using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Geometry;
using Xunit;

namespace Builder.Tests
{
	public class TerrainSculptTests
	{
		private const int CELLS = 4;
		private const double CELL = 64.0;
		private const int SIDE = CELLS + 1;

		// A 4x4-cell grid, each cell split into two triangles; border points are edges
		private static TerrainGraph Grid(bool reversed = false)
		{
			List<Vector2D> points = new List<Vector2D>();
			List<bool> edge = new List<bool>();
			for(int y = 0; y < SIDE; y++)
				for(int x = 0; x < SIDE; x++)
				{
					points.Add(new Vector2D(x * CELL, y * CELL));
					edge.Add(x == 0 || y == 0 || x == CELLS || y == CELLS);
				}

			List<int[]> tris = new List<int[]>();
			for(int y = 0; y < CELLS; y++)
				for(int x = 0; x < CELLS; x++)
				{
					int a = y * SIDE + x, b = a + 1, c = a + SIDE, d = c + 1;
					tris.Add(new[] { a, b, d });
					tris.Add(new[] { a, d, c });
				}

			if(!reversed) return TerrainGraph.FromTriangles(points.ToArray(), tris.ToArray(), edge.ToArray());

			// Same terrain with the vertex order reversed
			int n = points.Count;
			points.Reverse();
			edge.Reverse();
			foreach(int[] t in tris) for(int k = 0; k < 3; k++) t[k] = n - 1 - t[k];
			return TerrainGraph.FromTriangles(points.ToArray(), tris.ToArray(), edge.ToArray());
		}

		private static int At(int x, int y) { return y * SIDE + x; }
		private static readonly Vector2D Centre = new Vector2D(2 * CELL, 2 * CELL);

		private static SculptSettings Settings(SculptMode mode, bool keepedges = true)
		{
			return new SculptSettings { Mode = mode, Radius = 128.0, Speed = 64.0, Falloff = SculptFalloff.Smooth, KeepEdges = keepedges };
		}

		private static void Run(TerrainGraph g, double[] acc, SculptSettings s, int ticks, double dt, double target = 0.0, double[] bound = null, bool ceiling = false)
		{
			for(int i = 0; i < ticks; i++) TerrainSculpt.Tick(g, acc, Centre, s, dt, target, bound, ceiling);
		}

		[Fact]
		public void WeightFollowsEachFalloff()
		{
			const double r = 100.0;
			double[] ds = { 0.0, r / 2, r, 2 * r };
			double[] smooth = { 1.0, 0.5, 0.0, 0.0 }, linear = { 1.0, 0.5, 0.0, 0.0 }, constant = { 1.0, 1.0, 0.0, 0.0 };
			for(int i = 0; i < ds.Length; i++)
			{
				Assert.Equal(smooth[i], TerrainSculpt.Weight(ds[i], r, SculptFalloff.Smooth), 9);
				Assert.Equal(linear[i], TerrainSculpt.Weight(ds[i], r, SculptFalloff.Linear), 9);
				Assert.Equal(constant[i], TerrainSculpt.Weight(ds[i], r, SculptFalloff.Constant), 9);
			}
		}

		[Fact]
		public void RaiseAndLowerMoveBySpeedTimesWeight()
		{
			TerrainGraph g = Grid();
			double[] up = new double[g.Count], down = new double[g.Count];
			Run(g, up, Settings(SculptMode.Raise), 30, 1.0 / 30);
			Run(g, down, Settings(SculptMode.Lower), 30, 1.0 / 30);

			Assert.True(Math.Abs(up[At(2, 2)] - 64.0) < 1e-9, "centre " + up[At(2, 2)]);
			Assert.True(Math.Abs(up[At(3, 2)] - 32.0) < 1e-9, "r/2 " + up[At(3, 2)]);
			for(int i = 0; i < g.Count; i++) Assert.True(Math.Abs(up[i] + down[i]) < 1e-9, "lower mirrors raise at " + i);

			// (3,3) is 90.5 from the centre, inside; the corners at 181 are outside and also edges
			Assert.True(up[At(3, 3)] > 0.0);
			Assert.Equal(0.0, up[At(0, 0)]);
		}

		[Fact]
		public void VertexOutsideTheRadiusIsUntouched()
		{
			TerrainGraph g = Grid();
			double[] acc = new double[g.Count];
			SculptSettings s = Settings(SculptMode.Raise, false);
			s.Radius = 70.0;
			Run(g, acc, s, 10, 0.05);
			Assert.True(acc[At(2, 2)] > 0.0);
			Assert.Equal(0.0, acc[At(3, 3)]); // 90.5 away
			Assert.Equal(0.0, acc[At(4, 2)]); // 128 away
		}

		[Fact]
		public void KeepEdgesHoldsBorderVertices()
		{
			TerrainGraph g = Grid();
			double[] kept = new double[g.Count], free = new double[g.Count];
			SculptSettings s = Settings(SculptMode.Raise);
			s.Radius = 300.0;
			Run(g, kept, s, 10, 0.05);
			s.KeepEdges = false;
			Run(g, free, s, 10, 0.05);

			for(int i = 0; i < g.Count; i++)
			{
				if(g.Edge[i])
				{
					Assert.Equal(0.0, kept[i]);
					Assert.True(free[i] > 0.0, "edge " + i + " moves with keep edges off");
				}
				else Assert.True(kept[i] > 0.0);
			}
		}

		[Fact]
		public void SmoothLowersASpikeWithoutUndershootingAndIgnoresVertexOrder()
		{
			TerrainGraph g = Grid(), r = Grid(true);
			double[] acc = new double[g.Count], racc = new double[g.Count];
			acc[At(2, 2)] = 100.0;
			racc[g.Count - 1 - At(2, 2)] = 100.0;
			SculptSettings s = Settings(SculptMode.Smooth, false);
			s.Speed = 1000.0;

			double prev = acc[At(2, 2)];
			for(int t = 0; t < 20; t++)
			{
				double mean = 0.0;
				foreach(int j in g.Neighbours[At(2, 2)]) mean += acc[j];
				mean /= g.Neighbours[At(2, 2)].Length;

				TerrainSculpt.Tick(g, acc, Centre, s, 0.05, 0.0, null, false);
				TerrainSculpt.Tick(r, racc, Centre, s, 0.05, 0.0, null, false);
				Assert.True(acc[At(2, 2)] <= prev, "spike never rises");
				Assert.True(acc[At(2, 2)] >= mean - 1e-9, "no undershoot below the start-of-tick neighbour mean");
				prev = acc[At(2, 2)];
			}
			Assert.True(acc[At(2, 2)] < 100.0);
			for(int i = 0; i < g.Count; i++)
				Assert.True(Math.Abs(acc[i] - racc[g.Count - 1 - i]) < 1e-9, "order independent at " + i);
		}

		[Fact]
		public void FlattenApproachesTheTargetWithoutOvershoot()
		{
			TerrainGraph g = Grid();
			double[] acc = new double[g.Count];
			for(int i = 0; i < g.Count; i++) acc[i] = (i % 2 == 0) ? 50.0 : -50.0;
			SculptSettings s = Settings(SculptMode.Flatten, false);
			s.Speed = 500.0;

			for(int t = 0; t < 40; t++)
			{
				double[] before = (double[])acc.Clone();
				TerrainSculpt.Tick(g, acc, Centre, s, 0.05, 10.0, null, false);
				for(int i = 0; i < g.Count; i++)
				{
					if(before[i] >= 10.0) Assert.True(acc[i] >= 10.0 && acc[i] <= before[i], "from above " + i);
					else Assert.True(acc[i] <= 10.0 && acc[i] >= before[i], "from below " + i);
				}
			}
			Assert.Equal(10.0, acc[At(2, 2)]);
		}

		[Fact]
		public void FloorRaiseStopsAtTheCeilingBound()
		{
			TerrainGraph g = Grid();
			double[] acc = new double[g.Count], bound = new double[g.Count];
			for(int i = 0; i < g.Count; i++) bound[i] = 20.0;
			Run(g, acc, Settings(SculptMode.Raise), 30, 1.0 / 30, 0.0, bound, false);
			Assert.Equal(20.0, acc[At(2, 2)]);

			// A ceiling lowered toward a floor bound stops there too
			double[] ceil = new double[g.Count];
			for(int i = 0; i < g.Count; i++) { ceil[i] = 40.0; bound[i] = 20.0; }
			Run(g, ceil, Settings(SculptMode.Lower), 30, 1.0 / 30, 0.0, bound, true);
			Assert.Equal(20.0, ceil[At(2, 2)]);
		}

		[Fact]
		public void LongTickIsClampedToTheMaximum()
		{
			TerrainGraph g = Grid();
			double[] acc = new double[g.Count];
			TerrainSculpt.Tick(g, acc, Centre, Settings(SculptMode.Raise), 2.0, 0.0, null, false);
			Assert.Equal(64.0 * TerrainSculpt.MAX_TICK_SECONDS, acc[At(2, 2)], 9);
		}

		[Fact]
		public void WriteValueNeedsHalfAUnitAndRoundsAwayFromZero()
		{
			int v;
			Assert.False(TerrainSculpt.WriteValue(12.5, 12.7, out v));
			Assert.True(TerrainSculpt.WriteValue(12.5, 13.0, out v));
			Assert.Equal(13, v);
			Assert.True(TerrainSculpt.WriteValue(0.0, -0.5, out v));
			Assert.Equal(-1, v);
		}

		[Fact]
		public void WriteValueSkipsHalfUnitsThatRoundBackToTheStart()
		{
			int v;
			Assert.False(TerrainSculpt.WriteValue(64.0, 63.5, out v));
			Assert.False(TerrainSculpt.WriteValue(-10.0, -9.5, out v));
			Assert.True(TerrainSculpt.WriteValue(64.0, 63.4, out v));
			Assert.Equal(63, v);
			Assert.True(TerrainSculpt.WriteValue(-10.0, -10.5, out v));
			Assert.Equal(-11, v);
		}

		[Fact]
		public void InverseSwapsRaiseAndLowerOnly()
		{
			Assert.Equal(SculptMode.Lower, TerrainSculpt.Inverse(SculptMode.Raise));
			Assert.Equal(SculptMode.Raise, TerrainSculpt.Inverse(SculptMode.Lower));
			Assert.Equal(SculptMode.Smooth, TerrainSculpt.Inverse(SculptMode.Smooth));
			Assert.Equal(SculptMode.Flatten, TerrainSculpt.Inverse(SculptMode.Flatten));
		}
	}
}
