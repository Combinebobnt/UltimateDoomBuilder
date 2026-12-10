using System.Reflection;
using CodeImp.DoomBuilder.BuilderModes;

namespace Builder.Tests
{
	public class TextureVariantsTests
	{
		private static readonly Type Variants = typeof(BuilderPlug).Assembly.GetType("CodeImp.DoomBuilder.BuilderModes.TextureVariants");
		private static readonly string[] Brkb = { "BRKBA", "BRKBB", "BRKBC", "BRKBD", "BRKBE", "BRKBF", "BRKBG", "BRKBH", "BRKBI", "BRKBJ", "BRKBK", "BRKBL", "BRKBA2", "BRKBA3", "STONE" };

		private static (string Name, int Index, int Count, bool Wrapped) Step(string current, string[] names, int direction)
		{
			object r = Variants.GetMethod("Step", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { current, names, direction });
			Type t = r.GetType();
			return ((string)t.GetField("Name").GetValue(r), (int)t.GetField("Index").GetValue(r),
				(int)t.GetField("Count").GetValue(r), (bool)t.GetField("Wrapped").GetValue(r));
		}

		[Fact]
		public void StepsAndWrapsWithinLastCharacterSet()
		{
			Assert.Equal(("BRKBB", 2, 12, false), Step("BRKBA", Brkb, 1));
			Assert.Equal(("BRKBA", 1, 12, true), Step("BRKBL", Brkb, 1));
			Assert.Equal(("BRKBL", 12, 12, true), Step("BRKBA", Brkb, -1));
		}

		[Fact]
		public void LongerNamesFormTheirOwnGroup()
		{
			Assert.Equal("BRKBA3", Step("BRKBA2", Brkb, 1).Name);
			Assert.Equal("BRKBA2", Step("BRKBA3", Brkb, -1).Name);
			var brick = Step("BRICK9", new[] { "BRICK1", "BRICK9", "BRICK10", "BRICK11" }, 1);
			Assert.Equal(("BRICK1", true), (brick.Name, brick.Wrapped));
			Assert.Equal("BRICK11", Step("BRICK10", new[] { "BRICK1", "BRICK9", "BRICK10", "BRICK11" }, 1).Name);
		}

		[Fact]
		public void DigitsSortBeforeLetters()
		{
			Assert.Equal("MARBFACE", Step("MARBFAC4", new[] { "MARBFACE", "MARBFAC3", "MARBFAC4", "MARBFAC2" }, 1).Name);
		}

		[Fact]
		public void MissingCurrentStepsIntoItsSet()
		{
			Assert.Equal(("BRKBA", 1, 13, true), Step("BRKBM", Brkb, 1));
			Assert.Equal(("BRKBL", 12, 13, false), Step("BRKBM", Brkb, -1));
		}

		[Fact]
		public void NoSiblingDashAndEmptyReturnNoName()
		{
			Assert.Null(Step("STONE", Brkb, 1).Name);
			Assert.Null(Step("-", Brkb, 1).Name);
			Assert.Null(Step("", Brkb, 1).Name);
			Assert.Null(Step(null, Brkb, 1).Name);
		}

		[Fact]
		public void CaseAndDuplicatesCollapseAndFormsStaySeparate()
		{
			var names = new[] { "brkba", "BRKBA", "BRKBB", "BRKBB", "textures/brick/BRKBC.png" };
			Assert.Equal(("BRKBB", 2, 2, false), Step("BRKBA", names, 1));
			Assert.Equal(("brkba", 1, 2, true), Step("BRKBB", names, 1));
			Assert.Null(Step("textures/brick/BRKBC.png", names, 1).Name);
		}

		[Fact]
		public void LongNamesStepWithinTheirDirectory()
		{
			var names = new[] { "textures/brick/BRKBA.png", "textures/brick/BRKBB.png", "textures/brick/BRKBB.jpg", "textures/other/BRKBC.png", "BRKBC" };
			Assert.Equal(("textures/brick/BRKBB.png", 2, 2, false), Step("textures/brick/BRKBA.png", names, 1));
			Assert.Equal("textures/brick/BRKBA.png", Step("textures/brick/BRKBB.jpg", names, 1).Name);
		}
	}
}
