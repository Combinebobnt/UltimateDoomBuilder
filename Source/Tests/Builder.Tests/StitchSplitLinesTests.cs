using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Builder.Tests
{
	// Swaps General.map and General.settings, so it must not run beside other tests that do
	[Collection("GeneralStatics")]
	public class StitchSplitLinesTests
	{
		private const BindingFlags PRIVATE = BindingFlags.NonPublic | BindingFlags.Instance;
		private const BindingFlags STATIC = BindingFlags.NonPublic | BindingFlags.Static;

		// A map manager shell around one MapSet: UDMF precision, no undo stream, default settings
		private sealed class FakeMap : IDisposable
		{
			public readonly MapSet Map = new MapSet();
			private readonly object previousmap, previoussettings;

			public FakeMap()
			{
				FieldInfo mapfield = typeof(General).GetField("map", STATIC)!;
				FieldInfo settingsfield = typeof(General).GetField("settings", STATIC)!;
				previousmap = mapfield.GetValue(null);
				previoussettings = settingsfield.GetValue(null);
				var manager = (MapManager)RuntimeHelpers.GetUninitializedObject(typeof(MapManager));
				GC.SuppressFinalize(manager);
				typeof(MapManager).GetField("io", PRIVATE)!.SetValue(manager, RuntimeHelpers.GetUninitializedObject(typeof(UniversalMapSetIO)));
				typeof(MapManager).GetField("map", PRIVATE)!.SetValue(manager, Map);
				// Keeps IsChanged from reaching for the main window
				typeof(MapManager).GetField("maploading", PRIVATE)!.SetValue(manager, true);
				var undo = RuntimeHelpers.GetUninitializedObject(typeof(UndoManager));
				GC.SuppressFinalize(undo);
				typeof(MapManager).GetField("undoredo", PRIVATE)!.SetValue(manager, undo);
				// Linedef.Split copies properties, which reads the linedef colour presets
				var info = (ConfigurationInfo)RuntimeHelpers.GetUninitializedObject(typeof(ConfigurationInfo));
				GC.SuppressFinalize(info);
				info.LinedefColorPresets = new CodeImp.DoomBuilder.GZBuilder.Data.LinedefColorPreset[0];
				typeof(MapManager).GetField("configinfo", PRIVATE)!.SetValue(manager, info);
				// StitchGeometry refreshes each line's cached impassable flag.
				var config = RuntimeHelpers.GetUninitializedObject(typeof(GameConfiguration));
				GC.SuppressFinalize(config);
				typeof(GameConfiguration).GetField("impassableflag", PRIVATE)!.SetValue(config, "blocking");
				typeof(MapManager).GetField("config", PRIVATE)!.SetValue(manager, config);
				mapfield.SetValue(null, manager);
				settingsfield.SetValue(null, new ProgramConfiguration());
			}

			public Linedef Line(double x0, double y0, double x1, double y1)
			{
				return Map.CreateLinedef(Map.CreateVertex(new Vector2D(x0, y0)), Map.CreateVertex(new Vector2D(x1, y1)));
			}

			public bool HasVertexAt(double x, double y)
			{
				return Map.Vertices.Any(v => v.Position == new Vector2D(x, y));
			}

			public int DegreeAt(int x)
			{
				return Map.Vertices.Single(v => v.Position == new Vector2D(x, 32)).Linedefs.Count;
			}

			public void Dispose()
			{
				typeof(General).GetField("map", STATIC)!.SetValue(null, previousmap);
				typeof(General).GetField("settings", STATIC)!.SetValue(null, previoussettings);
			}
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void SplittingFixedLineDoesNotActivateItsFarCrossing(bool reverse)
		{
			using(var f = new FakeMap())
			{
				Linedef a = reverse ? f.Line(352, 32, 0, 32) : f.Line(0, 32, 352, 32);
				Linedef b = f.Line(288, 0, 288, 64);
				Linedef mover = f.Line(32, 0, 32, 64);
				var changed = new HashSet<Linedef> { mover };

				Assert.True(MapSet.SplitLinesByLines(new[] { a, b }, changed, MergeGeometryMode.MERGE));
				Assert.Equal(4, f.DegreeAt(32));
				Assert.False(f.HasVertexAt(288, 32));
				Assert.Equal(new Vector2D(288, 64), b.End.Position);
				Assert.Equal(5, f.Map.Linedefs.Count);
				Assert.True(changed.SetEquals(f.Map.Linedefs.Where(l => l != a && l != b)));
			}
		}

		[Theory]
		[InlineData(false, MergeGeometryMode.MERGE)]
		[InlineData(true, MergeGeometryMode.MERGE)]
		[InlineData(false, MergeGeometryMode.REPLACE)]
		[InlineData(true, MergeGeometryMode.REPLACE)]
		public void MovingEndpointJoinsFixedLineWithoutSplittingFarCrossing(bool reverse, MergeGeometryMode mode)
		{
			using(var f = new FakeMap())
			{
				f.Line(reverse ? 352 : 0, 32, reverse ? 0 : 352, 32);
				f.Line(288, 0, 288, 64);
				Linedef mover = f.Line(32, 0, 32, 32);
				mover.Start.Marked = mover.End.Marked = true;

				Assert.True(f.Map.StitchGeometry(mode));
				Assert.Equal(3, f.DegreeAt(32));
				Assert.False(f.HasVertexAt(288, 32));
				Assert.Equal(4, f.Map.Linedefs.Count);
			}
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void NewMovingHalfStillSplitsAtFarCrossing(bool vertexFirst)
		{
			using(var f = new FakeMap())
			{
				Linedef mover = f.Line(0, 32, 352, 32);
				mover.Start.Marked = mover.End.Marked = true;
				f.Line(32, 0, 32, vertexFirst ? 32 : 64);
				f.Line(288, 0, 288, 64);

				Assert.True(f.Map.StitchGeometry(MergeGeometryMode.MERGE));
				Assert.Equal(vertexFirst ? 3 : 4, f.DegreeAt(32));
				Assert.Equal(4, f.DegreeAt(288));
				Assert.Equal(vertexFirst ? 6 : 7, f.Map.Linedefs.Count);
			}
		}

		[Fact]
		public void MovingLineSplitsButFixedLinesCrossingInTheSameBlockStayWhole()
		{
			using(var f = new FakeMap())
			{
				Linedef moving = f.Line(10, 0, 10, 40);
				Linedef crossed = f.Line(0, 20, 40, 20);
				// Two fixed lines crossing at (80, 20), within the same 128-unit block as the moving crossing
				Linedef a = f.Line(60, 0, 100, 40), b = f.Line(60, 40, 100, 0);

				var changed = new HashSet<Linedef> { moving };
				Assert.True(MapSet.SplitLinesByLines(new List<Linedef> { crossed, a, b }, changed, MergeGeometryMode.MERGE));

				Assert.True(f.HasVertexAt(10, 20));
				Assert.Equal(6, f.Map.Linedefs.Count);
				Assert.False(f.HasVertexAt(80, 20));
				Assert.Equal(new Vector2D(100, 40), a.End.Position);
				Assert.Equal(new Vector2D(100, 0), b.End.Position);
			}
		}
	}
}
