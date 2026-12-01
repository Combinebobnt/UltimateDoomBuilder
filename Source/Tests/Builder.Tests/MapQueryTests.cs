using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Builder.Tests
{
	// Swaps General.map, so it must not run beside other tests that do
	[Collection("GeneralStatics")]
	public class MapQueryTests
	{
		// MapSet's Create* methods read the format limits, so the fake map carries an IO with no state;
		// maploading keeps IsChanged (set when a sidedef joins a sector) away from the main window
		private sealed class FakeMap : IDisposable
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

		private static void SetField(object o, string name, object value)
		{
			o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(o, value);
		}

		// Two square rooms side by side, sectors 0 and 1, sharing linedef 3
		private sealed class TwoRooms
		{
			public readonly MapSet Map = new MapSet();
			public readonly Sector A, B;
			public readonly List<Linedef> Lines = new List<Linedef>();

			public TwoRooms()
			{
				A = Map.CreateSector();
				B = Map.CreateSector();
				Vertex[] v =
				{
					Map.CreateVertex(new Vector2D(0, 0)), Map.CreateVertex(new Vector2D(64, 0)), Map.CreateVertex(new Vector2D(128, 0)),
					Map.CreateVertex(new Vector2D(0, 64)), Map.CreateVertex(new Vector2D(64, 64)), Map.CreateVertex(new Vector2D(128, 64)),
				};
				Line(v[0], v[1], A, null);
				Line(v[1], v[2], B, null);
				Line(v[3], v[0], A, null);
				Line(v[1], v[4], B, A);
				Line(v[5], v[2], B, null);
				Line(v[4], v[3], A, null);
				Line(v[5], v[4], B, null);
			}

			private void Line(Vertex a, Vertex b, Sector front, Sector? back)
			{
				Linedef l = Map.CreateLinedef(a, b);
				Map.CreateSidedef(l, true, front);
				if(back != null) Map.CreateSidedef(l, false, back);
				Lines.Add(l);
			}

			public Thing Thing(int type, double x, int angle = 0)
			{
				Thing t = Map.CreateThing();
				SetField(t, "type", type);
				SetField(t, "pos", new Vector3D(x, 32, 0));
				SetField(t, "angledoom", angle);
				SetField(t, "anglerad", Angle2D.DoomToReal(angle));
				return t;
			}
		}

		private static ThingTypeInfo Info(int type, string title, string category, bool known = true)
		{
			ThingTypeInfo ti = new ThingTypeInfo(new ThingCategory(null, category, category, null), type, title);
			SetField(ti, "isknown", known);
			return ti;
		}

		private static MapQueryEnvironment Env(params MapElement[] selection)
		{
			Dictionary<int, ThingTypeInfo> infos = new Dictionary<int, ThingTypeInfo>
			{
				{ 3001, Info(3001, "Imp", "monsters") },
				{ 3004, Info(3004, "Zombieman", "monsters") },
				{ 2011, Info(2011, "Stimpack", "health") },
			};
			MapQueryEnvironment env = new MapQueryEnvironment();
			// Like GetThingInfo, an unknown type gets an info marked unknown, never null
			env.ThingInfo = type => infos.TryGetValue(type, out ThingTypeInfo? ti) ? ti : Info(type, "Unknown", "unknown", false);
			env.Selection = new HashSet<MapElement>(selection);
			return env;
		}

		private static MapQueryRule Rule(MapQuerySubject s, ThingsFilterRuleOperator o, string key, string value)
		{
			return new MapQueryRule(s, o, key, value);
		}

		private static ThingsFilterRule TRule(ThingsFilterRuleSubject s, ThingsFilterRuleOperator o, string key, string value)
		{
			return new ThingsFilterRule(s, o, key, value);
		}

		private static string Indices(IEnumerable<MapElement> list)
		{
			return string.Join(",", list.Select(e => e.Index));
		}

		[Fact]
		public void MatchModes_AllAndAnyOverNumberLists()
		{
			using(new FakeMap())
			{
				TwoRooms r = new TwoRooms();
				r.A.Brightness = 128;
				r.B.Brightness = 200;
				r.A.Effect = 9;

				MapQuery q = new MapQuery { Kind = MapQueryKind.Sectors };
				q.Rules.Add(Rule(MapQuerySubject.Brightness, ThingsFilterRuleOperator.IsOneOf, "", "100-150, 255"));
				q.Rules.Add(Rule(MapQuerySubject.Effect, ThingsFilterRuleOperator.IsNotOneOf, "", "9"));
				Assert.Equal("", Indices(q.Run(r.Map, Env())));
				q.MatchMode = ThingsFilterMatchMode.Any;
				Assert.Equal("0,1", Indices(q.Run(r.Map, Env())));

				q.Rules.Clear();
				Assert.Equal("0,1", Indices(q.Run(r.Map, Env())));
				q.Rules.Add(Rule(MapQuerySubject.Brightness, ThingsFilterRuleOperator.GreaterOrEqual, "", "150"));
				Assert.Equal("1", Indices(q.Run(r.Map, Env())));
				Assert.Null(q.Error(Env()));

				// A result list reruns its own copy after the editor moves on
				MapQuery copy = q.Clone();
				q.Kind = MapQueryKind.Things;
				q.Rules[0].Value = "0";
				Assert.Equal("1", Indices(copy.Run(r.Map, Env())));
			}
		}

		[Fact]
		public void TextSubjects_WildcardVersusRegexAndCase()
		{
			using(new FakeMap())
			{
				TwoRooms r = new TwoRooms();
				SetField(r.A, "floortexname", "NUKAGE1");
				SetField(r.B, "floortexname", "FLOOR_NUKAGE");
				SetField(r.B, "ceiltexname", "nukage3");

				var table = new (MapQuerySubject s, ThingsFilterRuleOperator o, string value, string want)[]
				{
					(MapQuerySubject.FloorFlat, ThingsFilterRuleOperator.Regex, "^NUKAGE", "0"),
					(MapQuerySubject.FloorFlat, ThingsFilterRuleOperator.Matches, "^NUKAGE", ""),
					(MapQuerySubject.FloorFlat, ThingsFilterRuleOperator.Matches, "nukage*", "0"),
					(MapQuerySubject.FloorFlat, ThingsFilterRuleOperator.Contains, "nukage", "0,1"),
					(MapQuerySubject.FloorFlat, ThingsFilterRuleOperator.Equals, "nukage1", "0"),
					(MapQuerySubject.FloorFlat, ThingsFilterRuleOperator.NotEquals, "nukage1", "1"),
					(MapQuerySubject.AnyFlat, ThingsFilterRuleOperator.Regex, "^nukage\\d$", "0,1"),
					(MapQuerySubject.AnyFlat, ThingsFilterRuleOperator.NotEquals, "NUKAGE3", "0"),
				};
				List<string> failures = new List<string>();
				foreach(var c in table)
				{
					MapQuery q = new MapQuery { Kind = MapQueryKind.Sectors };
					q.Rules.Add(Rule(c.s, c.o, "", c.value));
					string got = Indices(q.Run(r.Map, Env()));
					if(got != c.want) failures.Add(c.s + " " + c.o + " \"" + c.value + "\": " + got);
				}
				Assert.True(failures.Count == 0, string.Join("; ", failures));
			}
		}

		[Fact]
		public void MultiTagSector_MatchesAnyOfItsTags()
		{
			using(new FakeMap())
			{
				TwoRooms r = new TwoRooms();
				r.A.Tags = new List<int> { 3, 7 };
				r.B.Tags = new List<int> { 4 };

				MapQuery q = new MapQuery { Kind = MapQueryKind.Sectors };
				q.Rules.Add(Rule(MapQuerySubject.Tag, ThingsFilterRuleOperator.IsOneOf, "", "7"));
				Assert.Equal("0", Indices(q.Run(r.Map, Env())));
				q.Rules[0] = Rule(MapQuerySubject.Tag, ThingsFilterRuleOperator.IsNotOneOf, "", "7");
				Assert.Equal("1", Indices(q.Run(r.Map, Env())));
				q.Rules[0] = Rule(MapQuerySubject.Tag, ThingsFilterRuleOperator.IsNotOneOf, "", "3,4");
				Assert.Equal("", Indices(q.Run(r.Map, Env())));
			}
		}

		[Fact]
		public void Scopes_SelectionSectorsAndVisibility()
		{
			using(new FakeMap())
			{
				TwoRooms r = new TwoRooms();
				Thing imp = r.Thing(3001, 32);
				Thing zombie = r.Thing(3004, 96);
				Thing stim = r.Thing(2011, 100);
				Func<Thing, Sector> sectorof = t => (t.Position.x < 64 ? r.A : r.B);

				MapQuery things = new MapQuery { Kind = MapQueryKind.Things };
				MapQueryEnvironment env = Env(zombie, r.Lines[0], r.A);
				env.ThingSector = sectorof;
				env.IsThingVisible = t => t != zombie;
				Assert.Equal("0,1,2", Indices(things.Run(r.Map, env)));
				things.Scope = MapQueryScope.Selection;
				Assert.Equal("1", Indices(things.Run(r.Map, env)));
				things.Scope = MapQueryScope.InSelectedSectors;
				Assert.Equal("0", Indices(things.Run(r.Map, env)));
				things.Scope = MapQueryScope.VisibleThingsOnly;
				Assert.Equal("0,2", Indices(things.Run(r.Map, env)));

				// Sidedefs are numbered in line order; 3 and 4 are the shared linedef's front (B) and back (A)
				MapQuery sides = new MapQuery { Kind = MapQueryKind.Sidedefs, Scope = MapQueryScope.InSelectedSectors };
				Assert.Equal("0,2,4,6", Indices(sides.Run(r.Map, Env(r.A))));
				sides.Scope = MapQueryScope.Selection;
				Assert.Equal("3,4", Indices(sides.Run(r.Map, Env(r.Lines[3]))));

				MapQuery lines = new MapQuery { Kind = MapQueryKind.Linedefs, Scope = MapQueryScope.InSelectedSectors };
				Assert.Equal("1,3,4,6", Indices(lines.Run(r.Map, Env(r.B))));
				MapQuery verts = new MapQuery { Kind = MapQueryKind.Vertices, Scope = MapQueryScope.InSelectedSectors };
				Assert.Equal("1,2,4,5", Indices(verts.Run(r.Map, Env(r.B))));

				MapQuery sectors = new MapQuery { Kind = MapQueryKind.Sectors, Scope = MapQueryScope.VisibleThingsOnly };
				Assert.NotNull(sectors.Error(Env()));
				Assert.Empty(sectors.Run(r.Map, Env()));
			}
		}

		[Fact]
		public void SidedefResults_TextureSlotsAndOffsets()
		{
			using(new FakeMap())
			{
				TwoRooms r = new TwoRooms();
				Sidedef shared = r.Lines[3].Back;
				SetField(shared, "texnamelow", "STEP1");
				SetField(r.Lines[3].Front, "texnamehigh", "STARTAN2");
				SetField(shared, "offsetx", 16);

				MapQuery q = new MapQuery { Kind = MapQueryKind.Sidedefs };
				q.Rules.Add(Rule(MapQuerySubject.LowerTexture, ThingsFilterRuleOperator.Matches, "", "step*"));
				IList<MapElement> found = q.Run(r.Map, Env());
				Assert.Single(found);
				Assert.Same(shared, found[0]);

				q.Rules[0] = Rule(MapQuerySubject.OffsetX, ThingsFilterRuleOperator.Greater, "", "8");
				Assert.Equal(shared.Index.ToString(), Indices(q.Run(r.Map, Env())));

				// The linedef's side-texture subjects read either slot, and a missing side matches nothing
				MapQuery lines = new MapQuery { Kind = MapQueryKind.Linedefs };
				lines.Rules.Add(Rule(MapQuerySubject.BackTexture, ThingsFilterRuleOperator.Equals, "", "step1"));
				Assert.Equal("3", Indices(lines.Run(r.Map, Env())));
				lines.Rules[0] = Rule(MapQuerySubject.FrontTexture, ThingsFilterRuleOperator.Equals, "upper", "startan2");
				Assert.Equal("3", Indices(lines.Run(r.Map, Env())));
				lines.Rules[0] = Rule(MapQuerySubject.BackTexture, ThingsFilterRuleOperator.NotEquals, "", "step1");
				Assert.Equal("", Indices(lines.Run(r.Map, Env())));
			}
		}

		[Fact]
		public void ThingRules_AgreeWithThingsFilter()
		{
			using(new FakeMap())
			{
				TwoRooms r = new TwoRooms();
				r.Thing(3001, 10, 90);
				r.Thing(3004, 20, 90);
				r.Thing(3001, 30, 180);
				r.Thing(2011, 40, 90);
				r.Thing(9999, 50, 90);

				var table = new (ThingsFilterMatchMode mode, ThingsFilterRule[] rules)[]
				{
					(ThingsFilterMatchMode.All, new[] { TRule(ThingsFilterRuleSubject.Type, ThingsFilterRuleOperator.IsOneOf, "", "3001-3006"), TRule(ThingsFilterRuleSubject.Angle, ThingsFilterRuleOperator.IsOneOf, "", "90") }),
					(ThingsFilterMatchMode.Any, new[] { TRule(ThingsFilterRuleSubject.Category, ThingsFilterRuleOperator.Equals, "", "health"), TRule(ThingsFilterRuleSubject.Angle, ThingsFilterRuleOperator.Greater, "", "100") }),
					(ThingsFilterMatchMode.All, new[] { TRule(ThingsFilterRuleSubject.Title, ThingsFilterRuleOperator.Regex, "", "^(imp|zombie)") }),
					(ThingsFilterMatchMode.All, new[] { TRule(ThingsFilterRuleSubject.UnknownType, ThingsFilterRuleOperator.IsTrue, "", "") }),
					(ThingsFilterMatchMode.Any, new[] { TRule(ThingsFilterRuleSubject.Type, ThingsFilterRuleOperator.IsOneOf, "", "x"), TRule(ThingsFilterRuleSubject.Type, ThingsFilterRuleOperator.IsOneOf, "", "2011") }),
					(ThingsFilterMatchMode.All, new ThingsFilterRule[0]),
				};
				MapQueryEnvironment env = Env();
				List<string> failures = new List<string>();
				foreach(var c in table)
				{
					ThingsFilter f = new ThingsFilter();
					f.MatchMode = c.mode;
					f.Rules.AddRange(c.rules);
					ThingsFilterContext ctx = ThingsFilterContext.FromMap(null);
					string want = string.Join(",", r.Map.Things.Where(t => f.Qualifies(t, env.ThingInfo(t.Type), ctx)).Select(t => t.Index));

					MapQuery q = new MapQuery { Kind = MapQueryKind.Things, MatchMode = c.mode };
					q.ThingRules.AddRange(c.rules);
					string got = Indices(q.Run(r.Map, env));
					string label = c.mode + " " + string.Join(" / ", c.rules.Select(x => x.ToString()));
					if(got != want) failures.Add(label + ": query " + got + ", filter " + want);
					// Only the empty rule list may pass everything
					if(c.rules.Length > 0 && (want.Length == 0 || want == "0,1,2,3,4")) failures.Add(label + ": table row doesn't discriminate (" + want + ")");
				}
				Assert.True(failures.Count == 0, string.Join("; ", failures));
			}
		}

		[Fact]
		public void InvalidRules_ReportErrorsAndNeverMatch()
		{
			using(new FakeMap())
			{
				TwoRooms r = new TwoRooms();
				r.Thing(3001, 10);

				MapQueryRule badregex = Rule(MapQuerySubject.FloorFlat, ThingsFilterRuleOperator.Regex, "", "[");
				Assert.False(badregex.IsValidRule);
				MapQuery q = new MapQuery { Kind = MapQueryKind.Sectors, MatchMode = ThingsFilterMatchMode.Any };
				q.Rules.Add(badregex);
				Assert.NotNull(q.Error(Env()));
				Assert.Empty(q.Run(r.Map, Env()));

				MapQuery wrongkind = new MapQuery { Kind = MapQueryKind.Vertices };
				wrongkind.Rules.Add(Rule(MapQuerySubject.Brightness, ThingsFilterRuleOperator.IsOneOf, "", "1"));
				Assert.NotNull(wrongkind.Error(Env()));
				Assert.Empty(wrongkind.Run(r.Map, Env()));

				MapQuery things = new MapQuery { Kind = MapQueryKind.Things };
				things.ThingRules.Add(TRule(ThingsFilterRuleSubject.ClassName, ThingsFilterRuleOperator.Regex, "", "(unclosed"));
				Assert.NotNull(things.Error(Env()));
				Assert.Empty(things.Run(r.Map, Env()));
			}
		}
	}
}
