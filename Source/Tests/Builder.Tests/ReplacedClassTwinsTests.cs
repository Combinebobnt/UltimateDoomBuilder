using CodeImp.DoomBuilder.Data;

namespace Builder.Tests
{
	public class ReplacedClassTwinsTests
	{
		private static KeyValuePair<int, string> N(int number, string classname) => new KeyValuePair<int, string>(number, classname);

		private static Dictionary<string, int> Kept(params KeyValuePair<int, string>[] kept)
		{
			var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			foreach(var k in kept) result[k.Value] = k.Key;
			return result;
		}

		[Fact]
		public void ReplacingActorWithOwnNumberGivesTheOtherNumber()
		{
			// Candle replaces type 34 and has 15003: whichever number the class list kept, the other is its twin
			var numbers = new[] { N(34, "Candle"), N(15003, "candle"), N(2028, "Column") };
			var replaced = new HashSet<int> { 34 };

			var twins = DataManager.ReplacedClassTwins(numbers, replaced, Kept(N(15003, "Candle"), N(2028, "Column")));
			Assert.Equal(new List<int> { 34 }, twins["CANDLE"]);
			Assert.Single(twins);

			twins = DataManager.ReplacedClassTwins(numbers, replaced, Kept(N(34, "Candle"), N(2028, "Column")));
			Assert.Equal(new List<int> { 15003 }, twins["Candle"]);
			Assert.Single(twins);
		}

		[Fact]
		public void DuplicateNumbersWithoutReplacesStayUnbound()
		{
			// Two numbers on one class with no "replaces" keep the "only the last one" rule
			var numbers = new[] { N(100, "Lamp"), N(200, "Lamp"), N(300, ""), N(400, "Unlisted") };
			Assert.Empty(DataManager.ReplacedClassTwins(numbers, new HashSet<int> { 34 }, Kept(N(200, "Lamp"))));
		}
	}
}
