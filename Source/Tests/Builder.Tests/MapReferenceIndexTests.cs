using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Types;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Builder.Tests
{
	// Swaps General.map, so it must not run beside other tests that do
	[Collection("GeneralStatics")]
	public class MapReferenceIndexTests
	{
		internal sealed class FakeMap : IDisposable
		{
			private readonly object previousmap;

			public FakeMap()
			{
				FieldInfo field = typeof(General).GetField("map", BindingFlags.NonPublic | BindingFlags.Static)!;
				previousmap = field.GetValue(null);
				var map = (MapManager)RuntimeHelpers.GetUninitializedObject(typeof(MapManager));
				GC.SuppressFinalize(map);
				var io = RuntimeHelpers.GetUninitializedObject(typeof(UniversalMapSetIO));
				typeof(MapManager).GetField("io", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(map, io);
				typeof(MapManager).GetField("maploading", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(map, true);
				field.SetValue(null, map);
			}

			public void Dispose()
			{
				typeof(General).GetField("map", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, previousmap);
			}
		}

		internal static void SetField(object o, string name, object value)
		{
			Type? t = o.GetType();
			while(t != null)
			{
				FieldInfo? f = t.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
				if(f != null) { f.SetValue(o, value); return; }
				t = t.BaseType;
			}
			throw new MissingFieldException(o.GetType().Name, name);
		}

		private static ArgumentInfo Arg(UniversalType type, bool used = true)
		{
			var a = (ArgumentInfo)RuntimeHelpers.GetUninitializedObject(typeof(ArgumentInfo));
			SetField(a, "type", (int)type);
			SetField(a, "used", used);
			return a;
		}

		private static ArgumentInfo[] Args(params UniversalType[] types)
		{
			ArgumentInfo[] args = new ArgumentInfo[Linedef.NUM_ARGS];
			for(int i = 0; i < args.Length; i++) args[i] = Arg(i < types.Length ? types[i] : UniversalType.Integer, i < types.Length);
			return args;
		}

		private static LinedefActionInfo Action(ArgumentInfo[] args, bool linetoline = false, bool sameaction = false)
		{
			var a = (LinedefActionInfo)RuntimeHelpers.GetUninitializedObject(typeof(LinedefActionInfo));
			SetField(a, "args", args);
			SetField(a, "linetolinetag", linetoline);
			SetField(a, "linetolinesameaction", sameaction);
			return a;
		}

		private static ThingTypeInfo Info(int type, int thinglink = 0, ArgumentInfo[]? args = null)
		{
			ThingTypeInfo ti = new ThingTypeInfo(new ThingCategory(null, "c", "c", null), type, "T" + type);
			SetField(ti, "thinglink", thinglink);
			if(args != null) SetField(ti, "args", args);
			return ti;
		}

		// Actions: 10 sector tag in arg0, 11 TID in arg0 and sector tag in arg2, 12 line-to-line,
		// 13 line-to-line same action only, 80 ACS_Execute (script in arg0)
		internal sealed class World
		{
			public readonly MapSet Map = new MapSet();
			public readonly MapQueryEnvironment Env = new MapQueryEnvironment();
			public readonly Dictionary<int, LinedefActionInfo> Actions = new Dictionary<int, LinedefActionInfo>
			{
				{ 10, Action(Args(UniversalType.SectorTag, UniversalType.Integer)) },
				{ 11, Action(Args(UniversalType.ThingTag, UniversalType.Integer, UniversalType.SectorTag)) },
				{ 12, Action(Args(UniversalType.Integer), linetoline: true) },
				{ 13, Action(Args(UniversalType.Integer), linetoline: true, sameaction: true) },
				{ 80, Action(Args(UniversalType.Integer, UniversalType.Integer)) },
			};
			public readonly Dictionary<int, ThingTypeInfo> Infos = new Dictionary<int, ThingTypeInfo>();

			public World(bool doom = false)
			{
				Env.ActionInfo = a => Actions.TryGetValue(a, out LinedefActionInfo? i) ? i : null!;
				Env.ThingInfo = t => Infos.TryGetValue(t, out ThingTypeInfo? i) ? i : Info(t);
				Env.LineTagIndicatesSectors = doom;
			}

			public Sector Sector(params int[] tags)
			{
				Sector s = Map.CreateSector();
				s.Tags = new List<int>(tags.Length > 0 ? tags : new[] { 0 });
				return s;
			}

			public Linedef Line(int action, int[] args, params int[] tags)
			{
				Vertex a = Map.CreateVertex(new Vector2D(Map.Linedefs.Count * 64, 0));
				Vertex b = Map.CreateVertex(new Vector2D(Map.Linedefs.Count * 64 + 32, 0));
				Linedef l = Map.CreateLinedef(a, b);
				SetField(l, "action", action);
				for(int i = 0; i < args.Length; i++) l.Args[i] = args[i];
				l.Tags = new List<int>(tags.Length > 0 ? tags : new[] { 0 });
				return l;
			}

			public Thing Thing(int type, int tid, int action = 0, params int[] args)
			{
				Thing t = Map.CreateThing();
				SetField(t, "type", type);
				SetField(t, "tag", tid);
				SetField(t, "action", action);
				for(int i = 0; i < args.Length; i++) t.Args[i] = args[i];
				return t;
			}

			public MapReferenceIndex Build() { return MapReferenceIndex.Build(Map, Env); }
		}

		private static string Notes(IEnumerable<MapReference> refs)
		{
			return string.Join(",", refs.Select(r => r.Referrer.GetType().Name + r.Referrer.Index + ":" + r.Describe()));
		}

		[Fact]
		public void ActionArgs_PointAtSectorsAndThings()
		{
			using(new FakeMap())
			{
				World w = new World();
				Sector a = w.Sector(5), orphan = w.Sector(6);
				Thing target = w.Thing(1, 7);
				Linedef door = w.Line(10, new[] { 5 });
				Thing caller = w.Thing(2, 0, 11, 7, 0, 5);
				MapReferenceIndex index = w.Build();

				Assert.Equal("Linedef0:arg0 \u2192 sector tag 5,Thing1:arg2 \u2192 sector tag 5", Notes(index.ReferencesTo(a)));
				Assert.Equal("Thing1:arg0 \u2192 thing TID 7", Notes(index.ReferencesTo(target)));
				Assert.False(index.IsReferenced(orphan));
				Assert.Equal(new[] { 0, 2 }, index.ReferencesFrom(caller).Select(r => r.ArgIndex));
				Assert.Empty(index.ReferencesFrom(door).Where(r => r.Target != MapReferenceTarget.SectorTag));
			}
		}

		[Fact]
		public void Ignored_UnknownActionUnusedSlotAndTagZero()
		{
			using(new FakeMap())
			{
				World w = new World();
				Sector zero = w.Sector(0);
				Sector five = w.Sector(5);
				w.Line(999, new[] { 5 });    // unknown action
				w.Line(10, new[] { 0, 5 });  // arg0 is zero, arg1 isn't a tag slot
				w.Line(0, new[] { 5 });      // no action
				MapReferenceIndex index = w.Build();

				Assert.Empty(index.References);
				Assert.False(index.IsReferenced(five));
				Assert.False(index.IsReferenced(zero));
				Assert.Empty(index.Holders(MapReferenceTarget.SectorTag, 0));
			}
		}

		[Fact]
		public void ActionZeroThings_UseTypeArgsAndThingLinks()
		{
			using(new FakeMap())
			{
				World w = new World();
				// A path point (link 9075) names the next point's TID in arg0; a special (link -9070) shares its TID with points
				w.Infos[9070] = Info(9070, 9075, Args(UniversalType.ThingTag));
				w.Infos[9075] = Info(9075, -9070, Args(UniversalType.ThingTag));
				Thing p1 = w.Thing(9070, 1, 0, 2);
				Thing p2 = w.Thing(9070, 2, 0, 0);
				Thing special = w.Thing(9075, 2, 10, 0);
				Thing other = w.Thing(1, 2);
				Thing childargs = w.Thing(9075, 0, 0, 1);  // a child link's own typed args are not references
				MapReferenceIndex index = w.Build();

				Assert.Equal("Thing0:arg0 \u2192 thing TID 2,Thing2:tid \u2192 thing TID 2", Notes(index.ReferencesTo(p2)));
				Assert.Equal("Thing0:arg0 \u2192 thing TID 2", Notes(index.ReferencesTo(other)));
				Assert.Empty(index.ReferencesTo(p1));
				Assert.Empty(index.ReferencesFrom(childargs));
				Assert.Single(index.ReferencesFrom(special));
			}
		}

		[Fact]
		public void LineToLine_TagsPointAtLinesAndSameActionNarrows()
		{
			using(new FakeMap())
			{
				World w = new World();
				Linedef source = w.Line(12, new int[0], 4);
				Linedef plain = w.Line(0, new int[0], 4);
				Linedef narrow = w.Line(13, new int[0], 9);
				Linedef sameaction = w.Line(13, new int[0], 9);
				Linedef otheraction = w.Line(10, new int[0], 9);  // tag 9 too, but another action
				MapReferenceIndex index = w.Build();

				Assert.Equal("Linedef0:tag \u2192 line tag 4", Notes(index.ReferencesTo(plain)));
				Assert.Empty(index.ReferencesTo(source));  // never itself
				Assert.Equal("Linedef2:tag \u2192 line tag 9", Notes(index.ReferencesTo(sameaction)));
				Assert.DoesNotContain(index.ReferencesTo(otheraction), r => r.Referrer == narrow);
			}
		}

		[Fact]
		public void DoomFormat_LineTagPointsAtSectorsAndArgsAreIgnored()
		{
			using(new FakeMap())
			{
				World w = new World(doom: true);
				Sector s = w.Sector(5);
				Sector untriggered = w.Sector(8);
				Sector orphan = w.Sector(9);
				Linedef trigger = w.Line(10, new[] { 8 }, 5);
				w.Line(0, new int[0], 8);  // no action, but Association still pairs its tag with sectors
				MapReferenceIndex index = w.Build();

				Assert.Equal("Linedef0:tag \u2192 sector tag 5", Notes(index.ReferencesTo(s)));
				Assert.Equal(-1, index.ReferencesFrom(trigger).Single().ArgIndex);
				Assert.Equal("Linedef1:tag \u2192 sector tag 8", Notes(index.ReferencesTo(untriggered)));
				Assert.False(index.IsReferenced(orphan));
			}
		}

		[Fact]
		public void MultiTagHolders_AreFoundByEveryTag()
		{
			using(new FakeMap())
			{
				World w = new World();
				Sector multi = w.Sector(5, 8);
				w.Line(10, new[] { 8 });
				MapReferenceIndex index = w.Build();

				Assert.Equal(new MapElement[] { multi }, index.Holders(MapReferenceTarget.SectorTag, 8));
				Assert.Equal(new MapElement[] { multi }, index.Holders(MapReferenceTarget.SectorTag, 5));
				Assert.Equal("Linedef0:arg0 \u2192 sector tag 8", Notes(index.ReferencesTo(multi)));
			}
		}

		[Fact]
		public void ScriptCalls_ByNumberAndByName()
		{
			using(new FakeMap())
			{
				World w = new World();
				Linedef bynumber = w.Line(80, new[] { 12 });
				Linedef byname = w.Line(80, new[] { 0 });
				byname.Fields["arg0str"] = new UniValue(UniversalType.String, "Intro");
				Thing script0 = w.Thing(1, 0, 80, 0);
				MapReferenceIndex index = w.Build();

				Assert.Equal("arg0 \u2192 script 12", index.ReferencesFrom(bynumber).Single().Describe());
				Assert.Equal("arg0str \u2192 script \"Intro\"", index.ReferencesFrom(byname).Single().Describe());
				Assert.Equal(MapReferenceTarget.ScriptNumber, index.ReferencesFrom(script0).Single().Target);
			}
		}

		[Fact]
		public void QuerySubjects_ReferencedReferencesAndCalls()
		{
			foreach(bool doom in new[] { false, true })
			{
				using(new FakeMap())
				{
					World w = new World(doom);
					w.Sector(5);
					w.Sector(6);
					Linedef opener = doom ? w.Line(10, new int[0], 5) : w.Line(10, new[] { 5 });
					Linedef caller = w.Line(80, new[] { 12 });
					Linedef named = w.Line(80, new[] { 0 });
					named.Fields["arg0str"] = new UniValue(UniversalType.String, "Intro");

					MapQuery q = new MapQuery { Kind = MapQueryKind.Sectors };
					q.Rules.Add(new MapQueryRule(MapQuerySubject.Referenced, ThingsFilterRuleOperator.IsFalse, "", ""));
					Assert.Equal("1", string.Join(",", q.Run(w.Map, w.Env).Select(e => e.Index)));
					q.Rules[0] = new MapQueryRule(MapQuerySubject.Referenced, ThingsFilterRuleOperator.IsTrue, "", "");
					Assert.Equal("0", string.Join(",", q.Run(w.Map, w.Env).Select(e => e.Index)));

					MapQuery lines = new MapQuery { Kind = MapQueryKind.Linedefs };
					lines.Rules.Add(new MapQueryRule(MapQuerySubject.References, ThingsFilterRuleOperator.IsOneOf, "sector", "1-5"));
					Assert.Equal(opener.Index.ToString(), string.Join(",", lines.Run(w.Map, w.Env).Select(e => e.Index)));
					lines.Rules[0] = new MapQueryRule(MapQuerySubject.References, ThingsFilterRuleOperator.IsOneOf, "thing", "1-5");
					Assert.Empty(lines.Run(w.Map, w.Env));

					lines.Rules[0] = new MapQueryRule(MapQuerySubject.CallsScriptNumber, ThingsFilterRuleOperator.IsOneOf, "", "10-20");
					Assert.Equal((doom ? "" : caller.Index.ToString()), string.Join(",", lines.Run(w.Map, w.Env).Select(e => e.Index)));
					lines.Rules[0] = new MapQueryRule(MapQuerySubject.CallsScriptName, ThingsFilterRuleOperator.Regex, "", "^int");
					Assert.Equal((doom ? "" : named.Index.ToString()), string.Join(",", lines.Run(w.Map, w.Env).Select(e => e.Index)));
				}
			}
		}

		[Fact]
		public void ThingQuery_CombinesFilterRulesWithReferenceRules()
		{
			using(new FakeMap())
			{
				World w = new World();
				Thing referenced = w.Thing(3001, 7);
				Thing lonely = w.Thing(3001, 8);
				Thing otherkind = w.Thing(2011, 7);
				w.Line(11, new[] { 7 });

				MapQuery q = new MapQuery { Kind = MapQueryKind.Things };
				q.ThingRules.Add(new ThingsFilterRule(ThingsFilterRuleSubject.Type, ThingsFilterRuleOperator.IsOneOf, "", "3001"));
				q.Rules.Add(new MapQueryRule(MapQuerySubject.Referenced, ThingsFilterRuleOperator.IsTrue, "", ""));
				Assert.Null(q.Error(w.Env));
				Assert.Equal(new MapElement[] { referenced }, q.Run(w.Map, w.Env));
				q.MatchMode = ThingsFilterMatchMode.Any;
				Assert.Equal(new MapElement[] { referenced, lonely, otherkind }, q.Run(w.Map, w.Env));
			}
		}
	}
}
