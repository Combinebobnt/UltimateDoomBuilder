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
		public void NextCyclesAllModes()
		{
			Assert.Equal(VisualGridMode.AIMED, VisualGrid.Next(VisualGridMode.NONE));
			Assert.Equal(VisualGridMode.ALL, VisualGrid.Next(VisualGridMode.AIMED));
			Assert.Equal(VisualGridMode.NONE, VisualGrid.Next(VisualGridMode.ALL));
		}
	}
}
