using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;

namespace Builder.Tests
{
	// Doom- and Hexen-format bakes beside a 3D floor: its sides show the viewer's level, so a raise darkens a copy of its texture
	public partial class LightTexturePlannerTests
	{
		// Rooms A and B at one level, floor 0 to 128, light on A's floor; B is the target of tag 7
		private static Rooms Bridge(int level = 128)
		{
			var r = new Rooms(0, 128);
			r.Rules.SectorLevels = true;
			Set(r.A, "brightness", level);
			Set(r.B, "brightness", level);
			r.Source.Square(r.A, false, 0, 0, 128, 128);
			r.Source.Light = (layer, uv) => new Vector3f(0.3f * (float)uv.x, 0.3f * (float)uv.x, 0.3f * (float)uv.x);
			Set(r.B, "tags", new List<int> { 7 });
			return r;
		}

		// A closed control sector in the void; its first line carries Sector_Set3DFloor(tag, type, flags, alpha)
		private static Linedef Control(Rooms r, int tag, int type = 1, int flags = 0, int alpha = 255, string mid = "WALL", string upper = "-",
			int floor = 32, int ceil = 48, double x = 1024)
		{
			Sector c = r.Sector(floor, ceil, 160);
			Vertex[] v =
			{
				r.Map.CreateVertex(new Vector2D(x, 0)), r.Map.CreateVertex(new Vector2D(x, 64)),
				r.Map.CreateVertex(new Vector2D(x + 64, 64)), r.Map.CreateVertex(new Vector2D(x + 64, 0)),
			};
			Linedef? first = null;
			for(int k = 0; k < 4; k++)
			{
				Linedef l = r.Line(v[k], v[(k + 1) % 4], c, null);
				Rooms.Texture(l.Front, mid, upper, "-");
				first = first ?? l;
			}
			Set(first!, "action", 160);
			Set(first!, "args", new[] { tag, type, flags, alpha, 0 });
			return first!;
		}

		// A room 128 wide east of west (floor 0 to 128), sharing west's east wall
		private static Sector RoomEast(Rooms r, Sector west, int level)
		{
			double x0 = west.Sidedefs.Max(sd => Math.Max(sd.Line.Start.Position.x, sd.Line.End.Position.x));
			Linedef east = west.Sidedefs.Select(sd => sd.Line).Single(l => l.Back == null && l.Start.Position.x == x0 && l.End.Position.x == x0);
			Sector s = r.Sector(0, 128, level);
			Rooms.Texture(east.Front, "-", "UPPER", "LOWER");
			Rooms.Texture(r.Map.CreateSidedef(east, false, s), "-", "UPPER", "LOWER");
			Vertex top = east.Start.Position.y > east.End.Position.y ? east.Start : east.End, bottom = top == east.Start ? east.End : east.Start;
			Vertex newtop = r.Map.CreateVertex(new Vector2D(x0 + 128, 128)), newbottom = r.Map.CreateVertex(new Vector2D(x0 + 128, 0));
			r.Line(bottom, newbottom, s, null);
			r.Line(newtop, newbottom, s, null);
			r.Line(newtop, top, s, null);
			return s;
		}

		// Plane_Align on another line of control's sector slopes it
		private static void PlaneAlign(Rooms r, Linedef control)
		{
			Linedef other = r.Map.Linedefs.First(l => l.Front != null && l.Front.Sector == control.Front.Sector && l != control);
			Set(other, "action", 181);
			Set(other, "args", new[] { 1, 0, 0, 0, 0 });
		}

		private static ThreeDFloorSide Classify(Rooms r, Func<Sidedef, bool>? inscope = null)
		{
			return LightTexturePlanner.ThreeDFloorSides(r.Map, r.Rules, inscope ?? (sd => true), r.Resolve).Single();
		}

		[Fact]
		public void ThreeDFloorsAreClassedByTheirSides()
		{
			var cases = new List<(string name, Action<Rooms> setup, ThreeDFloorKind kind)>
			{
				("solid, closed control, plain texture", r => Control(r, 7), ThreeDFloorKind.Darkenable),
				("non-solid", r => Control(r, 7, type: 3), ThreeDFloorKind.Darkenable),
				("translucent through a #N upper", r => Control(r, 7, alpha: 128, upper: "#128"), ThreeDFloorKind.Darkenable),
				("fog", r => Control(r, 7, flags: 4), ThreeDFloorKind.NoConstraint),
				("thin", r => Control(r, 7, flags: 8), ThreeDFloorKind.NoConstraint),
				("no middle texture", r => Control(r, 7, mid: "-"), ThreeDFloorKind.NoConstraint),
				("alpha 0 by a - upper", r => Control(r, 7, alpha: 128), ThreeDFloorKind.NoConstraint),
				("alpha 0 by #0", r => Control(r, 7, alpha: 128, upper: "#0"), ThreeDFloorKind.NoConstraint),
				("Vavoom", r => Control(r, 7, type: 0), ThreeDFloorKind.Fixed),
				// Vavoom ignores flags and alpha, so neither frees its neighbours
				("Vavoom, alpha 0", r => Control(r, 7, type: 0, alpha: 0), ThreeDFloorKind.Fixed),
				("Vavoom, fog flag", r => Control(r, 7, type: 0, flags: 4), ThreeDFloorKind.Fixed),
				("type 4 draws no sides", r => Control(r, 7, type: 4), ThreeDFloorKind.NoConstraint),
				("zero height", r => Control(r, 7, floor: 40, ceil: 40), ThreeDFloorKind.NoConstraint),
				("inverted control", r => Control(r, 7, floor: 48, ceil: 32), ThreeDFloorKind.Fixed),
				("sloped control", r => PlaneAlign(r, Control(r, 7)), ThreeDFloorKind.Fixed),
				("sloped control of no nominal height", r => PlaneAlign(r, Control(r, 7, floor: 40, ceil: 40)), ThreeDFloorKind.Fixed),
				("sloped control, fog", r => PlaneAlign(r, Control(r, 7, flags: 4)), ThreeDFloorKind.NoConstraint),
				("signed #N upper", r => Control(r, 7, alpha: 128, upper: "#+64"), ThreeDFloorKind.Darkenable),
				("swimmable", r => Control(r, 7, type: 2), ThreeDFloorKind.Fixed),
				("sides drawn from inside", r => Control(r, 7, type: 5), ThreeDFloorKind.Fixed),
				("upper texture sides", r => Control(r, 7, flags: 16), ThreeDFloorKind.Fixed),
				("lower texture sides", r => Control(r, 7, flags: 32), ThreeDFloorKind.Fixed),
				("fade walls", r => Control(r, 7, flags: 512), ThreeDFloorKind.Fixed),
				("refused base", r => Control(r, 7, mid: "ODD"), ThreeDFloorKind.Fixed),
				("open control sector", r =>
				{
					Linedef c = Control(r, 7);
					Linedef other = r.Map.Linedefs.First(l => l.Front != null && l.Front.Sector == c.Front.Sector && l != c);
					Rooms.Texture(r.Map.CreateSidedef(other, false, r.Sector(0, 128, 160)), "-", "-", "-");
				}, ThreeDFloorKind.Fixed),
			};
			var failures = new List<string>();
			foreach(var c in cases)
			{
				Rooms r = Bridge();
				c.setup(r);
				ThreeDFloorSide f = Classify(r);
				if(f.Kind != c.kind) failures.Add(c.name + ": " + f.Kind);
			}
			Assert.True(failures.Count == 0, string.Join("\n", failures));

			Rooms scoped = Bridge();
			Control(scoped, 7);
			Assert.Equal(ThreeDFloorKind.Untouched, Classify(scoped, sd => false).Kind);
			ThreeDFloorSide plain = Classify(scoped);
			Assert.Equal(new[] { scoped.B }, plain.Targets);
			Assert.Equal(new[] { scoped.Shared.Front }, plain.Viewers);
			Assert.Equal("WALL", plain.Base.Name);
		}

		[Fact]
		public void OnlyAFixed3DFloorHoldsItsNeighboursLevel()
		{
			CloneableMap();
			foreach(var c in new (string name, Action<Rooms> setup, bool raised)[]
			{
				("fog", r => Control(r, 7, flags: 4), true),
				("alpha 0", r => Control(r, 7, alpha: 0, upper: "WALL"), true),
				("Vavoom", r => Control(r, 7, type: 0), false),
				("fade walls", r => Control(r, 7, flags: 512), false),
				("darkenable", r => Control(r, 7), true),
			})
			{
				Rooms r = Bridge();
				c.setup(r);
				LightTextureBakePlan plan = SectorLevelBake(r, TempPack("ffkind"), new GeneratedManifest(), new GeneratedUser("/maps/m.wad", "MAP01"), new LightBakeScope(), false);
				Assert.True(c.raised == plan.Levels[r.A.Index].Raised, c.name);
				Assert.Null(plan.Refusal);
			}
		}

		[Fact]
		public void ABridgeRaisesItsViewerAndDarkensTheControlMiddle()
		{
			CloneableMap();
			Rooms r = Bridge();
			Linedef control = Control(r, 7);
			GeneratedPack pack = TempPack("ffbridge");
			GeneratedManifest manifest = new GeneratedManifest();
			GeneratedUser user = new GeneratedUser("/maps/m.wad", "MAP01");
			LightBakeScope all = new LightBakeScope();
			LightTextureBakePlan plan = SectorLevelBake(r, pack, manifest, user, all, false);
			LightBakeSectorLevel level = plan.Levels[r.A.Index];
			Assert.True(level.Raised);
			Assert.Equal(0, plan.HeldSides);

			// One orientation, so the factor is exact: the side shows as it did at the old level
			int rel = LightTexturePlanner.FakeContrast(r.Shared.Front, r.Rules);
			int channel = (int)Math.Round(255 * LightCurves.ZandronumGlShown(level.Old, rel) / LightCurves.ZandronumGlShown(level.New, rel), MidpointRounding.AwayFromZero);
			var side = plan.Baked.Single(kv => kv.Key.Sidedef != null && kv.Key.Sidedef.Index == control.Front.Index);
			Assert.Null(side.Key.Refusal);
			Assert.True(side.Value.ThreeDFloorSide);
			Assert.True(channel < 255);
			Assert.Equal(64 * 64, side.Value.Patches[0].Length);
			Assert.All(side.Value.Patches[0], p => Assert.Equal(channel, p & 0xff));

			LightBakeWrite write = LightBakeWriter.Prepare(pack, manifest, r.Map, plan.Planned, plan.Baked, user, "bake", "zandronum-gl", r.Rules, n => false, "", plan.Levels);
			Assert.Equal(1, write.DarkenedSides);
			string summary = LightTextureBakeSession.Summary(write, 0);
			Assert.Contains("3D floor sides darkened to match raised neighbours: 1.", summary);
			Assert.DoesNotContain("over tolerance", summary);
			// The darkened control sidedef left the surfaces left as they are: with its planned refused group back, it counts there again
			LightBakeGroup planned = plan.Groups.Single(g => g.Sidedef != null && g.Sidedef.Index == control.Front.Index);
			Assert.Equal(LightTexturePlanner.ThreeDFloor, planned.Refusal);
			var undarkened = plan.Baked.Select(kv => kv.Value != null && kv.Value.ThreeDFloorSide ? new KeyValuePair<LightBakeGroup, LightBakeOutcome>(planned, null!) : kv).ToList();
			LightBakeWrite before = LightBakeWriter.Prepare(TempPack("ffbridge2"), new GeneratedManifest(), r.Map, plan.Planned, undarkened, user, "bake", "zandronum-gl", r.Rules, n => false, "", plan.Levels);
			Assert.Equal(before.Unlit + before.Refused.Values.Sum() - 1, write.Unlit + write.Refused.Values.Sum());
			LightBakeWriter.Apply(write, r.Map, manifest, user, r.Rules.SkyFlat, all);
			Assert.StartsWith("LB", control.Front.MiddleTexture);
			Assert.Equal(level.New, r.A.Brightness);
			// The control sector keeps its level, and its record raises nothing
			Assert.Equal(160, control.Front.Sector.Brightness);
			Assert.Equal(-1, manifest.Find(control.Front.MiddleTexture).Light.Records.Single().RaisedLevel);

			Assert.Equal(1, LightBakeRestore.Restore(r.Map, manifest, user, "F_SKY1", all).Sectors);
			Assert.Equal("WALL", control.Front.MiddleTexture);
			Assert.Equal(128, r.A.Brightness);
		}

		[Fact]
		public void AViewerOutsideThe3DFloorsHeightsIsFree()
		{
			CloneableMap();
			Rooms r = Bridge();
			Control(r, 7, floor: 200, ceil: 220);
			Assert.Empty(Classify(r).Viewers);
			LightTextureBakePlan plan = SectorLevelBake(r, TempPack("ffheight"), new GeneratedManifest(), new GeneratedUser("/maps/m.wad", "MAP01"), new LightBakeScope(), false);
			Assert.True(plan.Levels[r.A.Index].Raised);
			Assert.DoesNotContain(plan.Baked, kv => kv.Value != null && kv.Value.ThreeDFloorSide);
		}

		[Fact]
		public void TheSideFactorKeepsEveryFaceWithinTheTolerance()
		{
			Rooms r = Bridge();
			// Shared is vertical (+16), South horizontal (-16), both A's
			var box = new ThreeDFloorSide { Kind = ThreeDFloorKind.Darkenable };
			box.Viewers.Add(r.Shared.Front);
			box.Viewers.Add(r.South.Front);
			Func<int, int, double> ratio = (rel, n) => LightCurves.ZandronumGlShown(n, rel) / (double)LightCurves.ZandronumGlShown(128, rel);
			foreach(int raised in new[] { 160, 235, 255 })
			{
				var levels = new Dictionary<Sector, LightBakeSectorLevel> { { r.A, new LightBakeSectorLevel { Old = 128, New = raised } } };
				double drift, f = LightTextureBakeSession.ThreeDFloorSideFactor(box, s => levels.TryGetValue(s, out var l) ? l : null!, r.Rules, out drift);
				double hi = Math.Max(ratio(16, raised), ratio(-16, raised)), lo = Math.Min(ratio(16, raised), ratio(-16, raised));
				Assert.Equal((hi - lo) / (hi + lo), drift, 6);
				Assert.Equal(2 / (hi + lo), f, 6);
			}
			// The motivating room: 128 raised to 235 drifts under the tolerance
			var b = new Dictionary<Sector, LightBakeSectorLevel> { { r.A, new LightBakeSectorLevel { Old = 128, New = 235 } } };
			double d;
			Func<Sector, LightBakeSectorLevel> ofb = s => b.TryGetValue(s, out var l) ? l : null!;
			LightTextureBakeSession.ThreeDFloorSideFactor(box, ofb, r.Rules, out d);
			Assert.True(d > 0.1 && d < LightTextureBakeSession.ThreeDFloorSideTolerance, d.ToString());
			// A viewer the bake leaves at its level holds the factor at 1 for its faces
			var mixed = new ThreeDFloorSide { Kind = ThreeDFloorKind.Darkenable };
			mixed.Viewers.Add(r.Shared.Front);
			mixed.Viewers.Add(r.Shared.Back);
			LightTextureBakeSession.ThreeDFloorSideFactor(mixed, ofb, r.Rules, out d);
			Assert.True(d > LightTextureBakeSession.ThreeDFloorSideTolerance, d.ToString());
		}

		[Fact]
		public void ResetsReachAFixpointOverSharedViewers()
		{
			CloneableMap();
			foreach(bool second in new[] { false, true })
			{
				// A | B (tag 7) | D | E (tag 8) | F: A and D lit, F unlit
				Rooms r = Bridge();
				Sector d = RoomEast(r, r.B, 128), e = RoomEast(r, d, 128), f = RoomEast(r, e, 128);
				r.Source.Square(d, false, 256, 0, 384, 128);
				Set(e, "tags", new List<int> { 8 });
				Control(r, 7);
				if(second) Control(r, 8, x: 1280);
				LightTextureBakePlan plan = SectorLevelBake(r, TempPack("fffix"), new GeneratedManifest(), new GeneratedUser("/maps/m.wad", "MAP01"), new LightBakeScope(), false);
				// The second 3D floor sees raised D and level F, so D resets; then the first sees raised A and level D, so A resets
				Assert.True(plan.Levels[r.A.Index].Raised != second, "A, second " + second);
				Assert.True(plan.Levels[d.Index].Raised != second, "D, second " + second);
				Assert.False(plan.Levels[f.Index].Raised);
				Assert.Equal(second ? 0 : 1, plan.Baked.Count(kv => kv.Value != null && kv.Value.ThreeDFloorSide));
			}
		}

		[Fact]
		public void AViewerAnEarlierBakeHoldsRaisedDarkensOrRefuses()
		{
			CloneableMap();
			foreach(bool fixedkind in new[] { false, true })
			{
				Rooms r = Bridge();
				GeneratedPack pack = TempPack("ffheld");
				GeneratedManifest manifest = new GeneratedManifest();
				GeneratedUser user = new GeneratedUser("/maps/m.wad", "MAP01");
				SectorLevelBake(r, pack, manifest, user, new LightBakeScope());
				int raised = r.A.Brightness;
				Assert.True(raised > 128);

				// Then a 3D floor appears beside A, with a level viewer D, and a rebake keeps A's west wall out of scope
				Sector d = RoomEast(r, r.B, 128);
				Linedef control = fixedkind ? Control(r, 7, type: 0) : Control(r, 7);
				LightBakeScope part = new LightBakeScope { Side = sd => sd.Line.Index != r.West.Index };
				LightTextureBakePlan plan = SectorLevelBake(r, pack, manifest, user, part, false);
				Assert.Equal(raised, plan.Levels[r.A.Index].New);
				Assert.False(plan.Levels[d.Index].Raised);
				if(fixedkind)
				{
					Assert.Equal(LightTextureBakeSession.ThreeDFloorHeldRefusal, plan.Refusal);
					continue;
				}
				// A can't reset, so the side still darkens for it, over the tolerance, and the summary counts it
				Assert.Null(plan.Refusal);
				Assert.Equal(1, plan.HeldSides);
				Assert.Contains(plan.Baked, kv => kv.Key.Sidedef != null && kv.Key.Sidedef.Index == control.Front.Index && kv.Value.ThreeDFloorSide);
				LightBakeWrite write = LightBakeWriter.Prepare(pack, manifest, r.Map, plan.Planned, plan.Baked, user, "bake", "zandronum-gl", r.Rules, n => false, "", plan.Levels);
				Assert.Contains("3D floor sides over tolerance, kept for a held level: 1.", LightTextureBakeSession.Summary(write, 0, null, plan.HeldSides));
			}
		}

		[Fact]
		public void AViewerBesideAnOutOfScopeControlSideKeepsItsLevel()
		{
			CloneableMap();
			Rooms r = Bridge();
			Linedef control = Control(r, 7);
			LightBakeScope part = new LightBakeScope { Side = sd => sd.Line.Index != control.Index };
			LightTextureBakePlan plan = SectorLevelBake(r, TempPack("ffuntouched"), new GeneratedManifest(), new GeneratedUser("/maps/m.wad", "MAP01"), part, false);
			Assert.False(plan.Levels[r.A.Index].Raised);
			Assert.DoesNotContain(plan.Baked, kv => kv.Value != null && kv.Value.ThreeDFloorSide);
		}

		[Fact]
		public void ARebakeOfTheControlSideAloneSeesAViewerHeldRaised()
		{
			CloneableMap();
			foreach(bool fixedkind in new[] { false, true })
			{
				Rooms r = Bridge();
				Linedef control = Control(r, 7);
				GeneratedPack pack = TempPack("ffcontrolonly");
				GeneratedManifest manifest = new GeneratedManifest();
				GeneratedUser user = new GeneratedUser("/maps/m.wad", "MAP01");
				SectorLevelBake(r, pack, manifest, user, new LightBakeScope());
				Assert.True(r.A.Brightness > 128);
				Assert.StartsWith("LB", control.Front.MiddleTexture);

				// Only the control line in scope: A has no planned surface, but the earlier bake still holds it raised
				if(fixedkind) Set(control, "args", new[] { 7, 0, 0, 255, 0 });
				LightBakeScope only = new LightBakeScope { Plane = (s, c) => false, Side = sd => sd.Line.Index == control.Index };
				LightTextureBakePlan plan = SectorLevelBake(r, pack, manifest, user, only, false);
				Assert.False(plan.Levels.ContainsKey(r.A.Index));
				if(fixedkind) Assert.Equal(LightTextureBakeSession.ThreeDFloorHeldRefusal, plan.Refusal);
				else Assert.Contains(plan.Baked, kv => kv.Key.Sidedef != null && kv.Key.Sidedef.Index == control.Front.Index && kv.Value != null && kv.Value.ThreeDFloorSide);
			}
		}

		[Fact]
		public void ADarkenedSideWhoseBaseFailsRefusesTheWrite()
		{
			CloneableMap();
			Rooms r = Bridge();
			Control(r, 7, mid: "TALL");
			GeneratedPack pack = TempPack("ffbase");
			GeneratedManifest manifest = new GeneratedManifest();
			GeneratedUser user = new GeneratedUser("/maps/m.wad", "MAP01");
			LightTextureBakePlan plan = SectorLevelBake(r, pack, manifest, user, new LightBakeScope(), false);
			Func<GeneratedManifest, LightBakeWrite> prepare = m => LightBakeWriter.Prepare(pack, m, r.Map, plan.Planned, plan.Baked, user, "bake", "zandronum-gl",
				r.Rules, n => m.Find(n) != null, "", plan.Levels);
			// Only the darkened side uses TALL, a fill in an unraised sector; dropping it would leave raised A a bright side
			Func<GeneratedManifest, string, ICollection<string>, string> check = (m, name, patches) => m.Find(name).Light.Base == "TALL" ? "needs TALL" : null;
			string? refusal;
			LightTextureBakeSession.PrepareChecked(manifest.ToText(), plan.Baked, prepare, check, out refusal, plan.Levels);
			Assert.Equal("needs TALL", refusal);
		}

		// A room 128 deep north of south (floor 0 to 128), sharing south's north wall
		private static Sector RoomNorth(Rooms r, Sector south, int level)
		{
			double y0 = south.Sidedefs.Max(sd => Math.Max(sd.Line.Start.Position.y, sd.Line.End.Position.y));
			Linedef north = south.Sidedefs.Select(sd => sd.Line).Single(l => l.Back == null && l.Start.Position.y == y0 && l.End.Position.y == y0);
			Sector s = r.Sector(0, 128, level);
			Rooms.Texture(north.Front, "-", "UPPER", "LOWER");
			Rooms.Texture(r.Map.CreateSidedef(north, false, s), "-", "UPPER", "LOWER");
			Vertex east = north.Start.Position.x > north.End.Position.x ? north.Start : north.End, west = east == north.Start ? north.End : north.Start;
			Vertex neweast = r.Map.CreateVertex(new Vector2D(east.Position.x, y0 + 128)), newwest = r.Map.CreateVertex(new Vector2D(west.Position.x, y0 + 128));
			r.Line(newwest, west, s, null);
			r.Line(neweast, newwest, s, null);
			r.Line(east, neweast, s, null);
			return s;
		}

		[Fact]
		public void ABoxIsRaisedOrKeptByTheTolerance()
		{
			CloneableMap();
			var seen = new HashSet<bool>();
			var log = new List<string>();
			const float k = 0.5f;
			foreach(int old in new[] { 64, 96, 128, 160 })
			{
				// A sees the block B on a vertical line (+16), C on a horizontal one (-16); both lit alike
				Func<bool, (Rooms r, Sector c, LightTextureBakePlan plan)> bake = withfloor =>
				{
					Rooms r = Bridge(old);
					Sector c = RoomNorth(r, r.B, old);
					r.Source.Square(c, false, 128, 128, 256, 256);
					r.Source.Light = (layer, uv) => new Vector3f(k, k, k);
					if(withfloor) Control(r, 7);
					return (r, c, SectorLevelBake(r, TempPack("ffbox"), new GeneratedManifest(), new GeneratedUser("/maps/m.wad", "MAP01"), new LightBakeScope(), false));
				};
				var free = bake(false);
				LightBakeSectorLevel a = free.plan.Levels[free.r.A.Index], c = free.plan.Levels[free.c.Index];
				Assert.True(a.Raised && c.Raised, "old " + old);
				var box = new ThreeDFloorSide { Kind = ThreeDFloorKind.Darkenable };
				box.Viewers.Add(free.r.Shared.Front);
				box.Viewers.Add(free.c.Sidedefs.Single(sd => sd.Other != null));
				double drift;
				LightTextureBakeSession.ThreeDFloorSideFactor(box, s => s == free.r.A ? a : s == free.c ? c : null!, free.r.Rules, out drift);
				bool raise = drift <= LightTextureBakeSession.ThreeDFloorSideTolerance;
				seen.Add(raise);
				log.Add(old + ": " + a.New + "/" + c.New + " drift " + drift.ToString("0.000"));

				var held = bake(true);
				Assert.True(raise == held.plan.Levels[held.r.A.Index].Raised, "A, old " + old + ", drift " + drift);
				Assert.True(raise == held.plan.Levels[held.c.Index].Raised, "C, old " + old + ", drift " + drift);
				Assert.Equal(raise ? 1 : 0, held.plan.Baked.Count(kv => kv.Value != null && kv.Value.ThreeDFloorSide));
			}
			// Both outcomes occur, so the constant decides
			Assert.True(seen.Count == 2, string.Join("; ", log));
		}

		[Fact]
		public void TheSideFactorIsTheBestSingleFactor()
		{
			Rooms r = Bridge();
			Sector c = RoomNorth(r, r.B, 128);
			var box = new ThreeDFloorSide { Kind = ThreeDFloorKind.Darkenable };
			box.Viewers.Add(r.Shared.Front);
			box.Viewers.Add(c.Sidedefs.Single(sd => sd.Other != null));
			foreach(var (na, nc) in new[] { (160, 160), (235, 235), (200, 250), (255, 140) })
			{
				var levels = new Dictionary<Sector, LightBakeSectorLevel>
				{
					{ r.A, new LightBakeSectorLevel { Old = 128, New = na } }, { c, new LightBakeSectorLevel { Old = 128, New = nc } },
				};
				double drift, f = LightTextureBakeSession.ThreeDFloorSideFactor(box, s => levels.TryGetValue(s, out var l) ? l : null!, r.Rules, out drift);
				// Brute force over every factor: none keeps the worst face closer to its old look
				Func<double, double> worst = g => box.Viewers.Max(sd =>
				{
					LightBakeSectorLevel l = levels[sd.Sector];
					int rel = LightTexturePlanner.FakeContrast(sd, r.Rules);
					return Math.Abs(g * LightCurves.ZandronumGlShown(l.New, rel) / LightCurves.ZandronumGlShown(l.Old, rel) - 1);
				});
				double best = Enumerable.Range(0, 10001).Min(i => worst(i / 10000.0));
				Assert.Equal(worst(f), drift, 9);
				Assert.True(Math.Abs(drift - best) < 1e-3, na + "/" + nc + ": " + drift + " vs " + best);
			}
		}

		[Fact]
		public void AViewerWithTransferredWallLightKeepsItsFace()
		{
			CloneableMap();
			foreach(int flags in new[] { 1, 2 })
			{
				// Transfer_WallLight from a void sector to the line A sees the block across; flags 1 lights A's side, 2 B's
				Rooms r = Bridge();
				Control(r, 7);
				Linedef transfer = Control(r, 9, x: 1280);
				Set(transfer, "action", 16);
				Set(transfer, "args", new[] { 5, flags, 0, 0, 0 });
				r.Shared.Tags = new List<int> { 5 };
				ThreeDFloorSide f = LightTexturePlanner.ThreeDFloorSides(r.Map, r.Rules, sd => true, r.Resolve).Single(x => x.Control != transfer);
				Assert.Equal(flags == 1, f.TransferredLight.ContainsKey(r.Shared.Front));
				LightTextureBakePlan plan = SectorLevelBake(r, TempPack("fftransfer"), new GeneratedManifest(), new GeneratedUser("/maps/m.wad", "MAP01"), new LightBakeScope(), false);
				LightBakeSectorLevel level = plan.Levels[r.A.Index];
				Assert.True(level.Raised, "flags " + flags);
				Assert.True(level.New < 253, "the raise stays below the contrast cut: " + level.New);
				// Below 253, A's face shows the transferred level and contrast whatever A's level is, so nothing is darkened for it
				Assert.Equal(flags == 1 ? 0 : 1, plan.Baked.Count(kv => kv.Value != null && kv.Value.ThreeDFloorSide));
			}
		}

		[Fact]
		public void ATransferredFaceChangesOnlyThroughTheContrastCut()
		{
			// gl_walls.cpp GLWall::Process: the viewer sector's own level from 253 drops the contrast of a wall with absolute light
			Rooms r = Bridge();
			var side = new ThreeDFloorSide { Kind = ThreeDFloorKind.Darkenable };
			// A horizontal face (-16): dropping its contrast brightens it, so the factor can make up for it
			side.Viewers.Add(r.South.Front);
			int rel = LightTexturePlanner.FakeContrast(r.South.Front, r.Rules);
			Assert.True(rel < 0);
			foreach(var (transferred, raised, unchanged) in new[] { (128, 200, true), (128, 252, true), (128, 253, false), (128, 255, false), (-1, 255, true) })
			{
				side.TransferredLight[r.South.Front] = transferred;
				var a = new LightBakeSectorLevel { Old = 128, New = raised };
				double drift, f = LightTextureBakeSession.ThreeDFloorSideFactor(side, s => s == r.A ? a : null!, r.Rules, out drift);
				string name = transferred + " raised to " + raised;
				if(unchanged) Assert.True(f == 1, name + ": " + f);
				// The -16 contrast is gone, so the face brightens by about (raw + 0) / (raw - 16) and the copy darkens to match
				else Assert.True(f < 0.95, name + ": " + f);
				Assert.Equal(0, drift, 9);
			}
		}

		[Fact]
		public void ASelectionTouchingA3DFloorTakesItsWholeUnit()
		{
			CloneableMap();
			foreach(string trigger in new[] { "viewer sector", "viewer sector alone", "control line", "facing line", "baked middle, shape edited" })
			{
				// A | B (tag 7) | D, A and D lit: both raised, the bridge's side darkened
				Rooms r = Bridge();
				Sector d = RoomEast(r, r.B, 128);
				r.Source.Square(d, false, 256, 0, 384, 128);
				// For the facing line, also a selected line between D and an unrelated room X: it keeps X's side once D comes in
				Sector? x = trigger == "facing line" ? RoomEast(r, d, 128) : null;
				Linedef? dx = x == null ? null : r.Map.Linedefs.Single(l => l.Front != null && l.Back != null
					&& new[] { l.Front.Sector, l.Back.Sector }.Contains(d) && new[] { l.Front.Sector, l.Back.Sector }.Contains(x));
				Linedef control = Control(r, 7);
				GeneratedManifest manifest = new GeneratedManifest();
				GeneratedUser user = new GeneratedUser("/maps/m.wad", "MAP01");
				SectorLevelBake(r, TempPack("ffunit"), manifest, user, new LightBakeScope());
				Assert.True(r.A.Brightness > 128 && d.Brightness > 128, trigger);
				Assert.StartsWith("LB", control.Front.MiddleTexture);

				if(trigger == "control line") control.Selected = true;
				else if(trigger == "facing line") { r.Shared.Selected = true; dx!.Selected = true; }
				else if(trigger == "viewer sector alone") r.A.Selected = true;
				else
				{
					// Sectors mode selects the boundary lines too
					r.A.Selected = true;
					foreach(Sidedef sd in r.A.Sidedefs) sd.Line.Selected = true;
				}
				if(trigger.StartsWith("baked")) Set(control, "args", new[] { 7, 0, 0, 255, 0 });
				Func<string, bool> lightbaked = n => manifest.Find(n) != null && manifest.Find(n).Light != null;
				int added = LightTextureBakeSession.Selection(r.Map, r.Rules, lightbaked, out HashSet<int> sectors, out HashSet<int> lines);
				Assert.True(sectors.Contains(r.A.Index) && sectors.Contains(d.Index), trigger);
				Assert.Contains(control.Index, lines);
				Assert.Equal(trigger.StartsWith("viewer sector") || trigger.StartsWith("baked") ? 1 : 2, added);
				if(dx != null) Assert.Contains(dx.Index, lines);

				LightBakeScope scope = LightTextureBakeSession.Scope(new LightTextureBakeOptions { SelectionOnly = true }, sectors, lines);
				LightBakeRestore.Restore(r.Map, manifest, user, "F_SKY1", scope);
				Assert.Equal("WALL", control.Front.MiddleTexture);
				Assert.Equal(128, r.A.Brightness);
				Assert.Equal(128, d.Brightness);
				Assert.DoesNotContain(r.Map.Sidedefs, sd => (sd.Sector == r.A || sd.Sector == d) && sd.MiddleTexture.StartsWith("LB"));
				Assert.Equal("FLOOR", r.A.FloorTexture);
				Assert.Equal("FLOOR", d.FloorTexture);
			}

			// A selected sector beside a darkenable 3D floor whose heights it doesn't see bakes as in a whole-map bake: raised
			Rooms h = Bridge();
			Control(h, 7, floor: 200, ceil: 220);
			h.A.Selected = true;
			foreach(Sidedef sd in h.A.Sidedefs) sd.Line.Selected = true;
			Assert.Equal(0, LightTextureBakeSession.Selection(h.Map, h.Rules, null, out HashSet<int> hs, out HashSet<int> hl));
			LightBakeScope hscope = LightTextureBakeSession.Scope(new LightTextureBakeOptions { SelectionOnly = true }, hs, hl);
			LightTextureBakePlan hplan = SectorLevelBake(h, TempPack("ffunitheight"), new GeneratedManifest(), new GeneratedUser("/maps/m.wad", "MAP01"), hscope, false);
			Assert.Equal(ThreeDFloorKind.Untouched, hplan.ThreeDFloors.Single().Kind);
			Assert.True(hplan.Levels[h.A.Index].Raised);

			// Without sector levels (a UDMF map) the selection stays as it is
			Rooms u = Bridge();
			RoomEast(u, u.B, 128);
			Control(u, 7);
			u.Rules.SectorLevels = false;
			u.A.Selected = true;
			Assert.Equal(0, LightTextureBakeSession.Selection(u.Map, u.Rules, null, out HashSet<int> only, out HashSet<int> none));
			Assert.Equal(new[] { u.A.Index }, only);
			Assert.Empty(none);
		}
	}
}
