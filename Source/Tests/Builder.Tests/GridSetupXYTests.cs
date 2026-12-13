using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;

namespace Builder.Tests
{
	public class GridSetupXYTests
	{
		private static bool IsMultiple(double v, double step) { return Math.Abs(v / step - Math.Round(v / step)) < 1e-9; }

		[Fact]
		public void SnappedToGridXYLandsOnMultiplesOfEachSize()
		{
			Random rnd = new Random(64);
			for(int i = 0; i < 200; i++)
			{
				Vector2D v = new Vector2D((rnd.NextDouble() * 2 - 1) * 4000, (rnd.NextDouble() * 2 - 1) * 4000);
				Vector2D sv = GridSetup.SnappedToGridXY(v, 64, 32);
				Assert.True(IsMultiple(sv.x, 64) && IsMultiple(sv.y, 32), "64 x 32 snap of " + v + " gave " + sv);
				Assert.True(Math.Abs(sv.x - v.x) <= 32 && Math.Abs(sv.y - v.y) <= 16, "nearest point for " + v + " gave " + sv);
			}
		}

		[Fact]
		public void SnappedToGridXYFollowsRotationAndOrigin()
		{
			Random rnd = new Random(30);
			double rot = Angle2D.DegToRad(30);
			Vector2D origin = new Vector2D(13.5, -7);
			for(int i = 0; i < 200; i++)
			{
				Vector2D v = new Vector2D((rnd.NextDouble() * 2 - 1) * 4000, (rnd.NextDouble() * 2 - 1) * 4000);
				Vector2D sv = GridSetup.SnappedToGridXY(v, 64, 32, rot, origin.x, origin.y);
				Vector2D local = (sv - origin).GetRotated(-rot);
				Assert.True(IsMultiple(Math.Round(local.x, 6), 64) && IsMultiple(Math.Round(local.y, 6), 32), "rotated snap of " + v + " gave local " + local);
			}
		}

		[Fact]
		public void SnappedToGridXYEqualsSquareSnapWhenSizesMatch()
		{
			Random rnd = new Random(7);
			double[] sizes = { 0.125, 1, 48, 64 };
			double[] rots = { 0, 0.3 };
			foreach(double size in sizes)
			foreach(double rot in rots)
			for(int i = 0; i < 50; i++)
			{
				Vector2D v = new Vector2D((rnd.NextDouble() * 2 - 1) * 2000, (rnd.NextDouble() * 2 - 1) * 2000);
				Vector2D a = GridSetup.SnappedToGridXY(v, size, size, rot, 5, 3);
				Vector2D b = GridSetup.SnappedToGridUnbounded(v, size, 1.0 / size, rot, 5, 3);
				Assert.True(Math.Abs(a.x - b.x) < 1e-9 && Math.Abs(a.y - b.y) < 1e-9, "size " + size + " rot " + rot + ": " + a + " vs " + b);
			}
		}

		[Fact]
		public void CanScaleGridKeepsBothSizesInRange()
		{
			// Decrease: both halved must stay at or above the format minimum
			Assert.True(GridSetup.CanScaleGrid(64, 32, 0.5, 1, 1024));
			Assert.True(GridSetup.CanScaleGrid(2, 2, 0.5, 1, 1024));
			Assert.False(GridSetup.CanScaleGrid(2, 1, 0.5, 1, 1024));
			Assert.True(GridSetup.CanScaleGrid(0.5, 0.25, 0.5, 0.125, 1024));
			Assert.False(GridSetup.CanScaleGrid(0.25, 0.125, 0.5, 0.125, 1024));

			// Increase: the larger doubled must stay at or below 1024
			Assert.True(GridSetup.CanScaleGrid(512, 256, 2, 0, 1024));
			Assert.False(GridSetup.CanScaleGrid(256, 1024, 2, 0, 1024));
			Assert.False(GridSetup.CanScaleGrid(1024, 1024, 2, 0, 1024));
		}

		[Fact]
		public void SizeYIsWrittenOnlyWhenNotSquare()
		{
			Configuration cfg = new Configuration(true);
			cfg.WriteSetting("grid.gridsize", 64.0);
			GridSetup.WriteSizeY(cfg, "grid", 64, 0.5);
			Assert.True(cfg.SettingExists("grid.gridsizey"));
			Assert.Equal(32.0, cfg.ReadSetting("grid.gridsizey", 0.0));
			Assert.Equal(0.5, GridSetup.ReadSizeRatio(cfg, "grid"));

			GridSetup.WriteSizeY(cfg, "grid", 64, 1.0);
			Assert.False(cfg.SettingExists("grid.gridsizey"));
			Assert.Equal(1.0, GridSetup.ReadSizeRatio(cfg, "grid"));
		}

		[Fact]
		public void SizeYIsWrittenUnclamped()
		{
			// A ratio that puts Y under the format minimum is still saved as is
			Configuration cfg = new Configuration(true);
			cfg.WriteSetting("grid.gridsize", 1.0);
			GridSetup.WriteSizeY(cfg, "grid", 1, 0.25);
			Assert.Equal(0.25, cfg.ReadSetting("grid.gridsizey", 0.0));
			Assert.Equal(0.25, GridSetup.ReadSizeRatio(cfg, "grid"));
		}

		[Fact]
		public void BadSizeYReadsAsSquare()
		{
			Configuration cfg = new Configuration(true);
			cfg.WriteSetting("grid.gridsize", 64.0);
			cfg.WriteSetting("grid.gridsizey", "wide");
			Assert.Equal(1.0, GridSetup.ReadSizeRatio(cfg, "grid"));

			cfg.WriteSetting("grid.gridsizey", -32.0);
			Assert.Equal(1.0, GridSetup.ReadSizeRatio(cfg, "grid"));

			cfg.WriteSetting("grid.gridsizey", double.NaN);
			Assert.Equal(1.0, GridSetup.ReadSizeRatio(cfg, "grid"));
		}

		[Fact]
		public void DerivedSizeYKeepsRatioAndMinimum()
		{
			Assert.Equal(32.0, GridSetup.DerivedSizeY(48, 32.0 / 48.0, 1));
			Assert.Equal(16.0, GridSetup.DerivedSizeY(24, 32.0 / 48.0, 1));
			Assert.Equal(1.0, GridSetup.DerivedSizeY(1, 0.25, 1));
			Assert.Equal(0.25, GridSetup.DerivedSizeY(1, 0.25, 0.125));
			Assert.Equal(64.0, GridSetup.DerivedSizeY(64, 1.0, 1));
		}

		[Fact]
		public void LabelTextForms()
		{
			Assert.Equal("32 mp", GridSetup.LabelText(32, 32, 0));
			Assert.Equal("64 x 32 mp", GridSetup.LabelText(64, 32, 0));
			Assert.Equal("32 mp, 16 spokes", GridSetup.LabelText(32, 16, 16));
		}

		[Fact]
		public void PolarKeysReadWithDefaults()
		{
			Configuration cfg = new Configuration(true);
			Assert.False(GridSetup.ReadPolar(cfg, "grid"));
			Assert.Equal(16, GridSetup.ReadPolarSpokes(cfg, "grid"));

			cfg.WriteSetting("grid.polar", true);
			cfg.WriteSetting("grid.polarspokes", 24);
			Assert.True(GridSetup.ReadPolar(cfg, "grid"));
			Assert.Equal(24, GridSetup.ReadPolarSpokes(cfg, "grid"));

			cfg.WriteSetting("grid.polarspokes", 1);
			Assert.Equal(2, GridSetup.ReadPolarSpokes(cfg, "grid"));
			cfg.WriteSetting("grid.polarspokes", 5000);
			Assert.Equal(360, GridSetup.ReadPolarSpokes(cfg, "grid"));

			cfg.WriteSetting("grid.polar", "sideways");
			cfg.WriteSetting("grid.polarspokes", "many");
			Assert.False(GridSetup.ReadPolar(cfg, "grid"));
			Assert.Equal(16, GridSetup.ReadPolarSpokes(cfg, "grid"));
		}

		[Fact]
		public void ConstrainedLengthStepPerDirection()
		{
			Assert.Equal(64.0, GridSetup.ConstrainedLengthStep(new Vector2D(1, 0), 64, 32));
			Assert.Equal(64.0, GridSetup.ConstrainedLengthStep(new Vector2D(-1, 0), 64, 32));
			Assert.Equal(32.0, GridSetup.ConstrainedLengthStep(new Vector2D(0, -1), 64, 32));
			Vector2D diag = new Vector2D(1, 1).GetNormal();
			Assert.True(Math.Abs(GridSetup.ConstrainedLengthStep(diag, 64, 32) - 64 * Math.Sqrt(2)) < 1e-9);
			Assert.True(Math.Abs(GridSetup.ConstrainedLengthStep(diag, 8, 128) - 128 * Math.Sqrt(2)) < 1e-9);
		}

		[Fact]
		public void StepAlongDiagonalMovesEqualWholeCells()
		{
			Vector2D start = new Vector2D(64, 32);
			Vector2D dir = new Vector2D(1, -1).GetNormal();
			double step = GridSetup.ConstrainedLengthStep(dir, 64, 32);
			Vector2D p = GridSetup.StepAlong(start, dir, 200, step, 0);
			Assert.Equal(p.x - start.x, start.y - p.y);
			Assert.True(IsMultiple(p.x - start.x, 64), "diagonal step " + p);
			Assert.NotEqual(start.x, p.x);
		}
	}
}
