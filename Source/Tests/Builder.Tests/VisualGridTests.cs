using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.VisualModes;

namespace Builder.Tests
{
	public class VisualGridTests
	{
		private static readonly double[] Sizes = { 0.125, 1, 48, 64, 1024 };
		private static readonly double[] Rotations = { 0, 0.00005, 0.3, -1.2 };
		private static readonly Vector2D[] Origins = { new Vector2D(0, 0), new Vector2D(13.5, -7) };

		// Distance of a grid coordinate from the nearest integer, in cells
		private static double OffLine(double c) { return Math.Abs(c - Math.Round(c)); }

		[Fact]
		public void GridCoordOfSnappedPointIsIntegral()
		{
			Random rnd = new Random(4096);
			foreach(double size in Sizes)
			foreach(double rot in Rotations)
			foreach(Vector2D origin in Origins)
			{
				VisualGrid.Uniforms(size, rot, origin.x, origin.y, out Vector4f transform, out Vector4f gridparams);
				for(int i = 0; i < 50; i++)
				{
					// Keep the coordinate within float range of the shader: about 4096 cells at most
					double span = Math.Min(4096 * size, 16384);
					Vector2D v = new Vector2D((rnd.NextDouble() * 2 - 1) * span, (rnd.NextDouble() * 2 - 1) * span);
					Vector2D sv = GridSetup.SnappedToGridUnbounded(v, size, 1.0 / size, rot, origin.x, origin.y);
					Vector2D g = VisualGrid.GridCoord(sv, transform, gridparams);
					string at = " size " + size + " rot " + rot + " origin " + origin + " v " + v;
					Assert.True(OffLine(g.x) < 2e-3 && OffLine(g.y) < 2e-3, "snapped point on a grid line:" + at + " g " + g);

					// Half a cell off along the grid's own x axis is between lines
					Vector2D half = sv + new Vector2D(size * 0.5, 0).GetRotated(VisualGrid.Transformed(rot, origin.x, origin.y) ? rot : 0);
					Vector2D gh = VisualGrid.GridCoord(half, transform, gridparams);
					Assert.True(OffLine(gh.x) > 0.49, "half-cell point between lines:" + at + " g " + gh);
				}
			}
		}

		[Fact]
		public void ShowsTable()
		{
			VisualGeometryType[] types = { VisualGeometryType.FLOOR, VisualGeometryType.CEILING, VisualGeometryType.WALL_MIDDLE };
			foreach(VisualGeometryType type in types)
			foreach(bool aimed in new[] { false, true })
			foreach(bool selected in new[] { false, true })
			{
				bool plane = type != VisualGeometryType.WALL_MIDDLE;
				string at = " " + type + " aimed " + aimed + " selected " + selected;
				Assert.False(VisualGrid.Shows(VisualGridMode.NONE, type, aimed, selected), "NONE" + at);
				Assert.Equal(plane && (aimed || selected), VisualGrid.Shows(VisualGridMode.AIMED, type, aimed, selected));
				Assert.Equal(plane, VisualGrid.Shows(VisualGridMode.ALL, type, aimed, selected));
			}
		}

		[Fact]
		public void MajorRatioMarks64UnitCells()
		{
			Assert.Equal(8.0, VisualGrid.MajorRatio(8));
			Assert.Equal(2.0, VisualGrid.MajorRatio(32));
			Assert.Equal(0.0, VisualGrid.MajorRatio(64));
			Assert.Equal(0.0, VisualGrid.MajorRatio(128));
			Assert.Equal(512.0, VisualGrid.MajorRatio(0.125));
		}

		[Fact]
		public void GridCoordOfXYSnappedPointIsIntegral()
		{
			double[,] pairs = { { 64, 32 }, { 8, 128 }, { 0.125, 1 } };
			Random rnd = new Random(6432);
			for(int p = 0; p < pairs.GetLength(0); p++)
			foreach(double rot in Rotations)
			foreach(Vector2D origin in Origins)
			{
				double sx = pairs[p, 0], sy = pairs[p, 1];
				VisualGrid.Uniforms(sx, sy, rot, origin.x, origin.y, out Vector4f transform, out Vector4f gridparams);
				double span = Math.Min(4096 * Math.Min(sx, sy), 16384);
				for(int i = 0; i < 50; i++)
				{
					Vector2D v = new Vector2D((rnd.NextDouble() * 2 - 1) * span, (rnd.NextDouble() * 2 - 1) * span);
					Vector2D sv = GridSetup.SnappedToGridXY(v, sx, sy, rot, origin.x, origin.y);
					Vector2D g = VisualGrid.GridCoord(sv, transform, gridparams);
					string at = " size " + sx + " x " + sy + " rot " + rot + " origin " + origin + " v " + v;
					Assert.True(OffLine(g.x) < 2e-3 && OffLine(g.y) < 2e-3, "snapped point on a grid line:" + at + " g " + g);

					// Half a vertical cell off along the grid's own y axis is between lines
					Vector2D half = sv + new Vector2D(0, sy * 0.5).GetRotated(VisualGrid.Transformed(rot, origin.x, origin.y) ? rot : 0);
					Vector2D gh = VisualGrid.GridCoord(half, transform, gridparams);
					Assert.True(OffLine(gh.y) > 0.49, "half-cell point between lines:" + at + " g " + gh);
				}
			}
		}

		[Fact]
		public void PolarGridCoordOfSnappedPointIsIntegral()
		{
			Random rnd = new Random(360);
			foreach(int spokes in new[] { 16, 7, 360 })
			foreach(double rot in Rotations)
			{
				PolarGrid pg = new PolarGrid(new Vector2D(100.5, -37.25), 32, spokes, rot, 3);
				VisualGrid.PolarUniforms(pg, out Vector4f transform, out Vector4f gridparams);
				Assert.True(gridparams.Z < 0, "polar flag");
				for(int i = 0; i < 100; i++)
				{
					Vector2D v = pg.Center + new Vector2D((rnd.NextDouble() * 2 - 1) * 3000, (rnd.NextDouble() * 2 - 1) * 3000);
					Vector2D sv = pg.Snap(v);
					double r = (sv - pg.Center).GetLength();
					if(r < 1) continue;
					Vector2D g = VisualGrid.GridCoord(sv, transform, gridparams);
					string at = " spokes " + spokes + " rot " + rot + " v " + v + " g " + g;
					Assert.True(OffLine(g.x) < 2e-3, "on a ring:" + at);

					// Spoke coordinate error in map units along the ring, within the 0.001 rounding and float precision
					double arc = OffLine(g.y) * pg.SpokeAngle * r;
					Assert.True(arc < 0.01, "on a spoke:" + at + " arc " + arc);
				}
			}
		}

		[Fact]
		public void PolarMajors()
		{
			VisualGrid.PolarUniforms(new PolarGrid(new Vector2D(0, 0), 16, 16, 0, 3), out Vector4f t, out Vector4f p);
			Assert.Equal(4.0f, p.Y);
			Assert.Equal(-16f, p.Z);
			Assert.Equal(4.0f, p.W);
			VisualGrid.PolarUniforms(new PolarGrid(new Vector2D(0, 0), 64, 7, 0, 3), out t, out p);
			Assert.Equal(0f, p.Y);
			Assert.Equal(0f, p.W);
		}

		[Fact]
		public void MajorRatiosPerAxis()
		{
			double mx, my;
			VisualGrid.MajorRatios(32, 32, out mx, out my);
			Assert.Equal(2.0, mx); Assert.Equal(2.0, my);
			VisualGrid.MajorRatios(64, 32, out mx, out my);
			Assert.Equal(1.0, mx); Assert.Equal(2.0, my);
			VisualGrid.MajorRatios(8, 128, out mx, out my);
			Assert.Equal(8.0, mx); Assert.Equal(1.0, my);
			VisualGrid.MajorRatios(64, 128, out mx, out my);
			Assert.Equal(0.0, mx); Assert.Equal(0.0, my);
		}

		[Fact]
		public void SquareUniformsMatchBothAxes()
		{
			VisualGrid.Uniforms(16, 0.3, 5, 3, out Vector4f t1, out Vector4f p1);
			VisualGrid.Uniforms(16, 16, 0.3, 5, 3, out Vector4f t2, out Vector4f p2);
			Assert.Equal(p1.X, p1.Z);
			Assert.Equal(p1.Y, p1.W);
			Assert.Equal(p1.X, p2.X); Assert.Equal(p1.Y, p2.Y); Assert.Equal(p1.Z, p2.Z); Assert.Equal(p1.W, p2.W);
			Assert.Equal(t1.Z, t2.Z); Assert.Equal(t1.W, t2.W);
		}

		[Fact]
		public void NextCyclesAllModes()
		{
			Assert.Equal(VisualGridMode.AIMED, VisualGrid.Next(VisualGridMode.NONE));
			Assert.Equal(VisualGridMode.ALL, VisualGrid.Next(VisualGridMode.AIMED));
			Assert.Equal(VisualGridMode.NONE, VisualGrid.Next(VisualGridMode.ALL));
		}
	}
}
