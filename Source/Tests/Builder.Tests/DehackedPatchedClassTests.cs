using CodeImp.DoomBuilder.Dehacked;

namespace Builder.Tests
{
	public class DehackedPatchedClassTests
	{
		private static DehackedThing ConfigThing(int number, string name, string? ednum)
		{
			var props = new Dictionary<string, string> { { "bits", "1" } };
			if(ednum != null) props["id #"] = ednum;
			return new DehackedThing(number, name, props) { HasDoomEdNum = ednum != null };
		}

		private static readonly DehackedThing[] ConfigThings = { ConfigThing(54, "Stimpack", "2011"), ConfigThing(55, "Medikit", "2012"), ConfigThing(34, "Rocket", null) };

		private static readonly Dictionary<int, string> Classes = new Dictionary<int, string> { { 2011, "Stimpack" }, { 2012, "Medikit" }, { 2014, "HealthBonus" } };

		// A patch as DehackedParser leaves it: missing fields, ID # included, copied from its base thing
		private static DehackedThing Patch(int number, string? ednum)
		{
			var props = new Dictionary<string, string>();
			if(ednum != null) props["ID #"] = ednum;
			var patch = new DehackedThing(number, "Patched", props);
			patch.Process(new Dictionary<int, DehackedFrame>(), new Dictionary<long, string>(), ConfigThings.First(t => t.Number == number), new HashSet<string>());
			return patch;
		}

		private static Dictionary<int, PatchedThingClass> Run(params DehackedThing[] patches) => DehackedData.PatchedThingClasses(ConfigThings, patches, Classes);

		[Fact]
		public void MovedThingTakesItsBaseClass()
		{
			// Medikit onto the Stimpack's number spawns a Medikit there
			var r = Run(Patch(55, "2011"));
			Assert.Equal("Medikit", r[2011].ClassName);
			Assert.True(r[2011].Moved);
			Assert.Single(r);

			// A swap resolves both ways, from the numbers before any patch applied
			r = Run(Patch(54, "2012"), Patch(55, "2011"));
			Assert.Equal("Stimpack", r[2012].ClassName);
			Assert.Equal("Medikit", r[2011].ClassName);
			Assert.True(r[2011].Moved && r[2012].Moved);

			// A free number works the same
			Assert.Equal("Stimpack", Run(Patch(54, "20000"))[20000].ClassName);
		}

		[Fact]
		public void BaseWithoutConfigNumberGivesNoClass()
		{
			// The Rocket has no editor number, so UDB has no class for it and must not keep the bonus's
			var r = Run(Patch(34, "2014"));
			Assert.Equal("", r[2014].ClassName);
			Assert.True(r[2014].Moved);
		}

		[Fact]
		public void UnmovedPatchKeepsItsHomeClass()
		{
			// Same number written out, or no ID # line at all (Process copies the base's)
			foreach(var p in new[] { Patch(55, "2012"), Patch(55, null) })
			{
				var r = Run(p);
				Assert.Equal("Medikit", r[2012].ClassName);
				Assert.False(r[2012].Moved);
			}
		}

		[Fact]
		public void UnplaceableAndRepeatedPatches()
		{
			// ID # -1 leaves the thing unplaceable, so it has no destination
			Assert.Empty(Run(Patch(55, "-1")));

			// Two patches on one number: the later one wins
			var r = Run(Patch(54, "3000"), Patch(55, "3000"));
			Assert.Equal("Medikit", r[3000].ClassName);
		}
	}
}
