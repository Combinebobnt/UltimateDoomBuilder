using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;

namespace Builder.Tests
{
	// FakeMap swaps General.map, so don't run beside other tests that do.
	[Collection("GeneralStatics")]
	public class UndoWithdrawSelectionTests
	{
		[Fact]
		public void OnlyTheLatestTicketCanBeTakenOnce()
		{
			using(var fake = new MapReferenceIndexTests.FakeMap())
			{
				var map = new MapSet();
				var record = new UndoWithdrawSelection();
				record.Record(1, map);
				record.Record(2, map);
				Assert.Null(record.Take(1));
				Assert.Equal(0, record.Take(2).Apply(map));
				Assert.Null(record.Take(2));
				record.Record(3, map);
				record.Invalidate();
				Assert.Null(record.Take(3));
			}
		}

		[Fact]
		public void RestoresOrderedIndicesIncludingRecreatedElements()
		{
			using(var fake = new MapReferenceIndexTests.FakeMap())
			{
				var map = new MapSet();
				var a = map.CreateVertex(new Vector2D(0, 0));
				var b = map.CreateVertex(new Vector2D(1, 0));
				var c = map.CreateVertex(new Vector2D(2, 0));
				var ab = map.CreateLinedef(a, b);
				var bc = map.CreateLinedef(b, c);
				var s = map.CreateSector();
				var t = map.CreateSector();
				var first = map.CreateThing();
				var last = map.CreateThing();
				foreach(var element in new SelectableElement[] { c, a, bc, ab, t, s, last, first }) element.Selected = true;
				var record = new UndoWithdrawSelection();
				record.Record(1, map);
				map.ClearAllSelected();
				last.Dispose();
				var replacement = map.CreateThing();
				Assert.Equal(0, record.Take(1).Apply(map));
				Assert.Equal(new[] { c, a }, map.SelectedVertices.ToArray());
				Assert.False(b.Selected);
				Assert.Equal(new[] { bc, ab }, map.SelectedLinedefs.ToArray());
				Assert.Equal(new[] { t, s }, map.SelectedSectors.ToArray());
				Assert.Equal(new[] { replacement, first }, map.SelectedThings.ToArray());
			}
		}

		[Fact]
		public void MissingAndDisposedElementsAreCountedAndSkipped()
		{
			using(var fake = new MapReferenceIndexTests.FakeMap())
			{
				var map = new MapSet();
				var stale = map.CreateThing();
				var missing = map.CreateThing();
				stale.Selected = missing.Selected = true;
				var record = new UndoWithdrawSelection();
				record.Record(1, map);
				map.ClearAllSelected();
				missing.Dispose();
				MapReferenceIndexTests.SetField(stale, "isdisposed", true);
				try { Assert.Equal(2, record.Take(1).Apply(map)); }
				finally { MapReferenceIndexTests.SetField(stale, "isdisposed", false); }
				Assert.Empty(map.SelectedThings);
			}
		}
	}
}
