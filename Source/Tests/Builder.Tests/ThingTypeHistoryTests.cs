using CodeImp.DoomBuilder.Editing;

namespace Builder.Tests
{
	public class ThingTypeHistoryTests
	{
		private static ThingTypeHistory Recorded(params int[] types)
		{
			ThingTypeHistory history = new ThingTypeHistory();
			foreach(int type in types) history.Record(type);
			return history;
		}

		[Fact]
		public void RecordPutsTheNewestFirstAndMovesARepeatToTheFront()
		{
			ThingTypeHistory history = Recorded(3001, 9, 3004);
			Assert.Equal(new[] { 3004, 9, 3001 }, history.Entries.ToArray());
			history.Record(3001);
			Assert.Equal(new[] { 3001, 3004, 9 }, history.Entries.ToArray());
			history.Record(0);
			history.Record(-5);
			Assert.Equal(new[] { 3001, 3004, 9 }, history.Entries.ToArray());
		}

		[Fact]
		public void RecordDropsTheOldestPastTheCapacity()
		{
			ThingTypeHistory history = Recorded(Enumerable.Range(1, ThingTypeHistory.CAPACITY + 3).ToArray());
			Assert.Equal(ThingTypeHistory.CAPACITY, history.Entries.Count);
			Assert.Equal(ThingTypeHistory.CAPACITY + 3, history.Entries[0]);
			Assert.Equal(4, history.Entries[ThingTypeHistory.CAPACITY - 1]);
		}

		// A hand-edited or damaged .dbs must not throw on map load
		[Fact]
		public void ParseKeepsPositiveIntegersInOrderAndDropsTheRest()
		{
			Assert.Equal(new[] { 3001, 9, 3004 }, ThingTypeHistory.Parse("3001,9,3004").ToArray());
			Assert.Equal(new[] { 3001, 9 }, ThingTypeHistory.Parse(" 3001 , 9 ").ToArray());
			Assert.Empty(ThingTypeHistory.Parse(""));
			Assert.Empty(ThingTypeHistory.Parse(null));
			Assert.Empty(ThingTypeHistory.Parse("imp, 1.5, 0x10, ,"));
			Assert.Equal(new[] { 7 }, ThingTypeHistory.Parse("-3,0,7,99999999999999999999").ToArray());
			Assert.Equal(new[] { 5, 6 }, ThingTypeHistory.Parse("5,6,5,6,5").ToArray());
			List<int> many = ThingTypeHistory.Parse(string.Join(",", Enumerable.Range(1, 20)));
			Assert.Equal(Enumerable.Range(1, ThingTypeHistory.CAPACITY).ToArray(), many.ToArray());
		}

		[Fact]
		public void FormatAndParseRoundTrip()
		{
			ThingTypeHistory history = Recorded(3001, 9, 3004);
			Assert.Equal("3004,9,3001", history.Format());
			ThingTypeHistory back = new ThingTypeHistory();
			back.Load(ThingTypeHistory.Parse(history.Format()));
			Assert.Equal(history.Entries.ToArray(), back.Entries.ToArray());
			Assert.Equal("", new ThingTypeHistory().Format());
		}

		// A map switch inside one wad keeps the history object: the next map's list must replace, not pile up
		[Fact]
		public void LoadReplacesTheContents()
		{
			ThingTypeHistory history = Recorded(1, 2, 3);
			history.Load(new[] { 10, 11, 10, 0, -1 });
			Assert.Equal(new[] { 10, 11 }, history.Entries.ToArray());
			history.Load(Enumerable.Range(1, 20));
			Assert.Equal(ThingTypeHistory.CAPACITY, history.Entries.Count);
			history.Load(new int[0]);
			Assert.Empty(history.Entries);
			history.Record(4);
			history.Load(null);
			Assert.Empty(history.Entries);
		}

		[Fact]
		public void WithMostUsedAppendsTheMapsTypesByCountThenNumber()
		{
			int[] maptypes = { 3004, 3004, 3004, 9, 9, 3001, 3001, 2001, 0, -1 };
			Assert.Equal(new[] { 3004, 9, 3001, 2001 }, ThingTypeHistory.WithMostUsed(new int[0], maptypes, 9).ToArray());
			// The history leads, and its types aren't listed twice
			Assert.Equal(new[] { 2001, 9, 3004, 3001 }, ThingTypeHistory.WithMostUsed(new[] { 2001, 9 }, maptypes, 9).ToArray());
			Assert.Equal(new[] { 2001, 9, 3004 }, ThingTypeHistory.WithMostUsed(new[] { 2001, 9 }, maptypes, 3).ToArray());
			Assert.Equal(new[] { 2001 }, ThingTypeHistory.WithMostUsed(new[] { 2001, 9 }, maptypes, 1).ToArray());
			Assert.Equal(new[] { 5 }, ThingTypeHistory.WithMostUsed(new[] { 5 }, new int[0], 9).ToArray());
			Assert.Empty(ThingTypeHistory.WithMostUsed(new int[0], new int[0], 9));
		}

		// A map switch keeps the map manager, so each way of opening a map must load the history itself
		[Fact]
		public void EveryMapOpenLoadsTheHistoryAndTheMapSettingsSaveIt()
		{
			const System.Reflection.BindingFlags methods = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
			foreach(string name in new[] { "InitializeNewMapCore", "InitializeOpenMapCore", "InitializeSwitchMapCore" })
				Assert.Contains(TexturePaletteTests.Calls(typeof(CodeImp.DoomBuilder.MapManager).GetMethod(name, methods)), call => call.Value.Name == "ApplyThingTypeHistory");
			var apply = TexturePaletteTests.Calls(typeof(CodeImp.DoomBuilder.Map.MapOptions).GetMethod("ApplyThingTypeHistory", methods));
			Assert.Contains(apply, call => call.Value.Name == "Load" && call.Value.DeclaringType == typeof(ThingTypeHistory));
			Assert.False(apply.Any(call => call.Value.Name == "Record"));
			var write = TexturePaletteTests.Calls(typeof(CodeImp.DoomBuilder.Map.MapOptions).GetMethod("WriteConfiguration", methods));
			Assert.Contains(write, call => call.Value.Name == "Format" && call.Value.DeclaringType == typeof(ThingTypeHistory));
		}

		// Two wedges with the same text can't be told apart
		[Fact]
		public void LabelsNameUnknownTypesAndNumberRepeatedTitles()
		{
			Func<int, string> titleof = type => type == 1 || type == 2 ? "Imp" : type == 3 ? "Shotgun" : type == 4 ? "" : null;
			Assert.Equal(new[] { "Imp (1)", "Shotgun", "Imp (2)", "Type 4", "Type 77" },
				ThingTypeHistory.Labels(new[] { 1, 3, 2, 4, 77 }, titleof).ToArray());
			Assert.Equal(new[] { "Imp" }, ThingTypeHistory.Labels(new[] { 1 }, titleof).ToArray());
			Assert.Equal(new[] { "Type 8" }, ThingTypeHistory.Labels(new[] { 8 }, null).ToArray());
			Assert.Empty(ThingTypeHistory.Labels(new int[0], titleof));
		}
	}
}
