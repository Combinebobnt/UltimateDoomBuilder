using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using Xunit;

namespace Builder.Tests
{
	public class ArrayDuplicateTests
	{
		private const double Eps = 1e-9;

		private static void Near(Vector2D expected, Vector2D actual, string what)
		{
			Assert.True(Math.Abs(expected.x - actual.x) < Eps && Math.Abs(expected.y - actual.y) < Eps,
				what + ": expected " + expected + ", got " + actual);
		}

		[Fact]
		public void LinearCopyKIsKTimesTheOffset()
		{
			List<ArrayPlacement> list = ArrayDuplicate.Linear(3, new Vector2D(64, -16));
			Assert.Equal(3, list.Count);
			for(int k = 1; k <= 3; k++)
			{
				Assert.Equal(k, list[k - 1].Index);
				Near(new Vector2D(10 + 64 * k, 5 - 16 * k), list[k - 1].Apply(new Vector2D(10, 5)), "copy " + k);
			}
		}

		[Fact]
		public void RadialTurnsEachCopyByKSteps()
		{
			Vector2D pivot = new Vector2D(100, 100);
			List<ArrayPlacement> list = ArrayDuplicate.Radial(3, pivot, 90.0, true, new Vector2D(150, 100));
			Near(new Vector2D(100, 150), list[0].Apply(new Vector2D(150, 100)), "90");
			Near(new Vector2D(50, 100), list[1].Apply(new Vector2D(150, 100)), "180");
			Near(new Vector2D(100, 50), list[2].Apply(new Vector2D(150, 100)), "270");
			Assert.True(Math.Abs(list[1].Rotation - Math.PI) < Eps);
		}

		[Fact]
		public void FillCircleSplitsTheTurnAmongOriginalAndCopies()
		{
			Assert.Equal(90.0, ArrayDuplicate.FillCircleStep(3), 9);
			Assert.Equal(180.0, ArrayDuplicate.FillCircleStep(1), 9);
			Assert.Equal(360.0 / 8, ArrayDuplicate.FillCircleStep(7), 9);
		}

		[Fact]
		public void WithoutRotateACopyKeepsItsOrientationAndItsCenterSwings()
		{
			Vector2D pivot = new Vector2D(0, 0);
			Vector2D center = new Vector2D(100, 0);
			List<ArrayPlacement> list = ArrayDuplicate.Radial(1, pivot, 90.0, false, center);
			Assert.Equal(0.0, list[0].Rotation);
			Near(new Vector2D(0, 100), list[0].Apply(center), "center");

			// A point beside the center keeps its place relative to it
			Near(new Vector2D(10, 100), list[0].Apply(new Vector2D(110, 0)), "neighbour");
		}

		[Fact]
		public void OneCopyAndNoCopies()
		{
			Assert.Equal(1, ArrayDuplicate.Linear(1, new Vector2D(8, 0)).Count);
			Assert.Empty(ArrayDuplicate.Linear(0, new Vector2D(8, 0)));
			Assert.Empty(ArrayDuplicate.Radial(0, new Vector2D(), 90, true, new Vector2D()));
		}
	}
}
