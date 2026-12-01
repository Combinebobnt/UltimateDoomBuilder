using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Types;
using World = Builder.Tests.MapReferenceIndexTests.World;
using FakeMap = Builder.Tests.MapReferenceIndexTests.FakeMap;

namespace Builder.Tests
{
	// Swaps General.map, so it must not run beside other tests that do
	[Collection("GeneralStatics")]
	public class RetargetPlanTests
	{
		private static string Tiers(RetargetPlan plan)
		{
			return string.Join(",", plan.Entries.Select(e => e.Tier + ":" + e.Reference.Describe()));
		}

		[Fact]
		public void Tiers_ExclusiveSharedAndMultiTag()
		{
			using(new FakeMap())
			{
				World w = new World();
				Sector a = w.Sector(5);
				w.Line(10, new[] { 5 });
				Assert.Equal("Exclusive:arg0 \u2192 sector tag 5", Tiers(RetargetPlan.Build(w.Build(), new MapElement[] { a })));

				Sector b = w.Sector(5);
				RetargetPlan shared = RetargetPlan.Build(w.Build(), new MapElement[] { a });
				Assert.Equal("Shared:arg0 \u2192 sector tag 5", Tiers(shared));
				Assert.Contains("Sector 1", shared.Entries[0].Reason);
				Assert.Equal(0, shared.Apply(7));

				b.Tags = new List<int> { 8, 5 };
				Assert.Equal("MultiTag:arg0 \u2192 sector tag 5", Tiers(RetargetPlan.Build(w.Build(), new MapElement[] { a, b })));
			}
		}

		[Fact]
		public void Tiers_SharedTidStaysHeadless()
		{
			using(new FakeMap())
			{
				World w = new World();
				Thing a = w.Thing(1, 7);
				Thing b = w.Thing(1, 7);
				w.Thing(2, 0, 11, 7);
				RetargetPlan plan = RetargetPlan.Build(w.Build(), new MapElement[] { a });
				Assert.Equal("Shared:arg0 \u2192 thing TID 7", Tiers(plan));
				Assert.Contains("Thing " + b.Index, plan.Entries[0].Reason);
			}
		}

		[Fact]
		public void Apply_WritesArgSlotsAndDoomLineTags()
		{
			using(new FakeMap())
			{
				World w = new World();
				Sector a = w.Sector(5);
				Linedef door = w.Line(10, new[] { 5, 5 });
				Thing target = w.Thing(1, 7);
				Thing caller = w.Thing(2, 0, 11, 7, 5, 5);
				RetargetPlan plan = RetargetPlan.Build(w.Build(), new MapElement[] { a, target });
				a.Tag = 9;
				target.Tag = 9;
				Assert.Equal(3, plan.Apply(9));
				Assert.Equal(new[] { 9, 5, 0, 0, 0 }, door.Args);  // arg1 isn't a tag slot
				Assert.Equal(new[] { 9, 5, 9, 0, 0 }, caller.Args);

				World doom = new World(doom: true);
				Sector s = doom.Sector(5);
				Linedef trigger = doom.Line(10, new[] { 5 }, 5);
				RetargetPlan dplan = RetargetPlan.Build(doom.Build(), new MapElement[] { s });
				Assert.Equal(1, dplan.Apply(6));
				Assert.Equal(6, trigger.Tag);
				Assert.Equal(5, trigger.Args[0]);
			}
		}

		[Fact]
		public void OwnTagSlot_IsLeftToTheSet()
		{
			using(new FakeMap())
			{
				World w = new World();
				Linedef source = w.Line(12, new int[0], 4);
				Linedef plain = w.Line(0, new int[0], 4);
				Assert.Empty(RetargetPlan.Build(w.Build(), new MapElement[] { source, plain }).Entries);
				Assert.Equal("Shared:tag \u2192 line tag 4", Tiers(RetargetPlan.Build(w.Build(), new MapElement[] { plain })));
			}
		}
	}

	[Collection("GeneralStatics")]
	public class FieldSetterTests
	{
		[Fact]
		public void Preflight_RefusesBeforeAnyWrite()
		{
			using(new FakeMap())
			{
				World w = new World();
				w.Env.MaxTag = 100;
				w.Env.MaxArgument = 255;
				Sector s = w.Sector(1);
				Linedef onesided = w.Line(0, new int[0]);
				onesided.Map.CreateSidedef(onesided, true, s);
				Thing t = w.Thing(1, 0);

				var table = new (FieldSetter setter, MapElement e, bool refused)[]
				{
					(new FieldSetter(FieldSetSubject.Tag, "", "100"), s, false),
					(new FieldSetter(FieldSetSubject.Tag, "", "99-101"), s, true),
					(new FieldSetter(FieldSetSubject.Arg, "0", "300"), onesided, true),
					(new FieldSetter(FieldSetSubject.Effect, "", "1"), t, true),
					(new FieldSetter(FieldSetSubject.Texture, "back upper", "STARTAN2"), onesided, true),
					(new FieldSetter(FieldSetSubject.Texture, "front upper", "STARTAN2"), onesided, false),
				};
				List<string> failures = new List<string>();
				foreach(var c in table)
				{
					string r = c.setter.Refusal(c.e, w.Env);
					if((r != null) != c.refused) failures.Add(c.setter.Subject + " " + c.setter.Value + ": " + (r ?? "accepted"));
				}

				w.Env.MaxAction = 255;
				if(new FieldSetter(FieldSetSubject.Action, "", "300").Refusal(onesided, w.Env) == null) failures.Add("action over the format's range");
				w.Env.HasLinedefTag = false;
				if(new FieldSetter(FieldSetSubject.Tag, "", "3").Refusal(onesided, w.Env) == null) failures.Add("linedef tag without linedef tags");
				w.Env.HasThingTag = false;
				if(new FieldSetter(FieldSetSubject.Tag, "", "3").Refusal(t, w.Env) == null) failures.Add("thing tag without thing tags");
				w.Env.FlagExists = (k, f) => false;
				if(new FieldSetter(FieldSetSubject.Flag, "blocking", "on").Refusal(onesided, w.Env) == null) failures.Add("missing flag");
				Assert.True(failures.Count == 0, string.Join("; ", failures));

				Assert.NotNull(new FieldSetter(FieldSetSubject.Flag, "blocking", "maybe").Error);
				Assert.NotNull(new FieldSetter(FieldSetSubject.Arg, "7", "1").Error);
				Assert.NotNull(new FieldSetter(FieldSetSubject.Tag, "", "").Error);
			}
		}

		[Fact]
		public void Apply_WritesTheRightSlot()
		{
			using(new FakeMap())
			{
				World w = new World();
				Sector multi = w.Sector(5, 8);
				Linedef l = w.Line(10, new[] { 1, 2, 3 });
				Random random = new Random(1);

				new FieldSetter(FieldSetSubject.Arg, "2", "9").Apply(l, random, w.Env);
				Assert.Equal(new[] { 1, 2, 9, 0, 0 }, l.Args);
				new FieldSetter(FieldSetSubject.Tag, "", "6").Apply(multi, random, w.Env);
				Assert.Equal(new List<int> { 6, 8 }, multi.Tags);

				w.Env.FieldType = (k, name) => (name == "user_f" ? (int)UniversalType.Float : -1);
				new FieldSetter(FieldSetSubject.Field, "user_i", "3").Apply(l, random, w.Env);
				new FieldSetter(FieldSetSubject.Field, "user_f", "3").Apply(l, random, w.Env);
				new FieldSetter(FieldSetSubject.Field, "user_s", "abc").Apply(l, random, w.Env);
				Assert.Equal(3, l.Fields.GetValue("user_i", 0));
				Assert.Equal(3.0, l.Fields.GetValue("user_f", 0.0), 6);
				Assert.Equal("abc", l.Fields.GetValue("user_s", ""));

				// Loaded field names are lowercase, so a typed name must not add a second key
				new FieldSetter(FieldSetSubject.Field, "User_I", "4").Apply(l, random, w.Env);
				Assert.Equal(4, l.Fields.GetValue("user_i", 0));
				Assert.False(l.Fields.ContainsKey("User_I"));
			}
		}

		[Fact]
		public void MultiValue_PicksFromTheListAndCantRetarget()
		{
			using(new FakeMap())
			{
				World w = new World();
				FieldSetter one = new FieldSetter(FieldSetSubject.FloorHeight, "", "64");
				FieldSetter many = new FieldSetter(FieldSetSubject.FloorHeight, "", "8-10, 32");
				Assert.False(one.IsMultiValue);
				Assert.True(many.IsMultiValue);

				Random random = new Random(3);
				HashSet<int> seen = new HashSet<int>();
				for(int i = 0; i < 40; i++)
				{
					Sector s = w.Sector(0);
					many.Apply(s, random, w.Env);
					seen.Add(s.FloorHeight);
				}
				Assert.True(seen.IsSubsetOf(new[] { 8, 9, 10, 32 }) && seen.Count > 1, string.Join(",", seen));
			}
		}
	}
}
