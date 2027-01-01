using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;

namespace Builder.Tests
{
	// Doom- and Hexen-format maps: surfaces show their sector's level, so the bake raises sectors
	public partial class LightTexturePlannerTests
	{
		[Fact]
		public void ZandronumGlWallsAddFakeContrastAfterTheRemap()
		{
			LightCurve gl = LightCurves.ZandronumGl;
			for(int level = gl.MinimumLevel; level < 256; level++) Assert.Equal(gl.At(level), LightCurves.ZandronumGlShown(level, 0));
			// Contrast scales the sector level's light by the ratio of light values: identity remap above 192
			AssertNear(gl.At(200) * 216f / 200, LightCurves.ZandronumGlShown(200, 16), 1e-6f);
			AssertNear(gl.At(200) * 184f / 200, LightCurves.ZandronumGlShown(200, -16), 1e-6f);
			Assert.Equal(LightCurves.ZandronumGlRemap(188), 184);
			// 180 remaps to 169, plus 16 is 185
			Assert.Equal(LightCurves.ZandronumGlRemap(180), 169);
			AssertNear(gl.At(180) * 185f / 169, LightCurves.ZandronumGlShown(180, 16), 1e-6f);
			Assert.Equal(gl.At(254), LightCurves.ZandronumGlShown(254, -16));
			Assert.True(LightCurves.ZandronumGlShown(160, -16) < gl.At(160));
		}

		[Fact]
		public void ZandronumGlWallsUseTheSectorLevelsFog()
		{
			float worst = 0f;
			string at = "";
			foreach(int rel in new[] { -16, -8, 8, 16 })
				for(int level = 1; level < 256; level++)
				{
					float error = Math.Abs(LightCurves.ZandronumGlShown(level, rel) - EngineShown(level, rel)) * 255f;
					if(error > worst) { worst = error; at = level + " rel " + rel; }
				}
			Assert.True(worst <= 1.5f, "worst " + worst + "/255 at level " + at);
			// The 128 fog step: a darker wall at 128 keeps 128's light fog, a brighter one at 120 keeps 120's heavy fog
			Assert.InRange(LightCurves.ZandronumGlShown(128, -16) * 255f, 48.5f, 50.5f);
			Assert.InRange(LightCurves.ZandronumGlShown(120, 16) * 255f, 54f, 56.5f);
		}

		// Zandronum GL mode 3 from source alone: gl_CalcLightLevel, then black fog (distfogtable[1], gl_distfog 70) by the sector level at 256 units
		private static float EngineShown(int level, int rel)
		{
			int rellight = level >= 253 ? 0 : level - rel > 256 ? 256 - level + rel : rel;
			int light = level < 192 ? (int)Math.Round(192f - (192 - level) * 1.95f, MidpointRounding.ToEven) : level;
			if(light < 20 && rellight < 0) rellight >>= 1;
			int final = Math.Max(0, Math.Min(255, Math.Max(light, 20) + rellight));
			float density = level < 128 ? 6 + 35 + 70 * (128 - level) / 48 : level < 216 ? (216f - level) / 88f * 70 / 10 : 0;
			return final / 255f * (float)Math.Exp(-density * 256.0 / 64000);
		}

		private static void AssertNear(float expected, float actual, float tolerance)
		{
			Assert.InRange(actual, expected - tolerance, expected + tolerance);
		}

		private void CloneableMap()
		{
			var info = (CodeImp.DoomBuilder.Config.ConfigurationInfo)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(CodeImp.DoomBuilder.Config.ConfigurationInfo));
			GC.SuppressFinalize(info);
			info.LinedefColorPresets = new CodeImp.DoomBuilder.GZBuilder.Data.LinedefColorPreset[0];
			typeof(MapManager).GetField("configinfo", Instance)!.SetValue(General.Map, info);
		}

		// Rooms as a binary map with light on A's floor only
		private static Rooms SectorLevelRooms()
		{
			var r = new Rooms();
			r.Rules.SectorLevels = true;
			r.Source.Square(r.A, false, 0, 0, 128, 128);
			r.Source.Light = (layer, uv) => new Vector3f(0.3f * (float)uv.x, 0.3f * (float)uv.x, 0.3f * (float)uv.x);
			return r;
		}

		private static LightTextureBakePlan SectorLevelBake(Rooms r, GeneratedPack pack, GeneratedManifest manifest, GeneratedUser user, LightBakeScope scope,
			bool apply = true)
		{
			LightTextureBakePlan plan = LightTextureBakeSession.Plan(r.Map, r.Source, manifest, user, scope, Hashed(r), r.Rules);
			LightTextureBakeSession.Bake(plan, LightCurves.ZandronumGl, System.Threading.CancellationToken.None, null);
			if(apply)
				LightBakeWriter.Apply(LightBakeWriter.Prepare(pack, manifest, r.Map, plan.Planned, plan.Baked, user, "bake", "zandronum-gl", r.Rules, n => false, "", plan.Levels),
					r.Map, manifest, user, r.Rules.SkyFlat, scope);
			return plan;
		}

		// Bases with a pixel hash, so the manifest round-trips
		private static LightBakeBaseResolver Hashed(Rooms r)
		{
			return (string name, bool flat, out string refusal) =>
			{
				LightBakeBase b = r.Resolve(name, flat, out refusal);
				return b == null ? null! : new LightBakeBase(b.Name, b.Width, b.Height, new string('a', 64));
			};
		}

		private static GeneratedPack TempPack(string name)
		{
			return GeneratedPack.Open(Path.Combine(Path.GetTempPath(), "udb-" + name + "-" + Guid.NewGuid().ToString("N") + ".wad"));
		}

		[Fact]
		public void ABinaryBakeRaisesALitSectorAndRestorePutsItBack()
		{
			CloneableMap();
			Rooms r = SectorLevelRooms();
			GeneratedPack pack = TempPack("sectorraise");
			GeneratedManifest manifest = new GeneratedManifest();
			GeneratedUser user = new GeneratedUser("/maps/m.wad", "MAP01");
			LightBakeScope all = new LightBakeScope();

			LightTextureBakePlan plan = SectorLevelBake(r, pack, manifest, user, all, false);
			LightBakeGroup floor = plan.Groups.Single(g => g.Sidedef == null && g.Sector.Index == r.A.Index && !g.Ceiling);
			double peak = floor.Parts.Max(p => LightTextureBaker.Rasterize(p.Width, p.Height, p.Ambient, p.Triangles, r.Source.Sample, System.Threading.CancellationToken.None).Peak);
			int raised = LightTextureBakeSession.NeededLevel(peak, 0);
			Assert.True(raised > 160);
			Assert.Equal(160, plan.Levels[r.A.Index].Old);
			Assert.Equal(raised, plan.Levels[r.A.Index].New);
			Assert.False(plan.Levels[r.B.Index].Raised);
			// Every surface A lights is refit to its new level, the unlit walls and ceiling filled though FillUnlit is off
			var ofA = plan.Baked.Where(kv => kv.Key.Sector.Index == r.A.Index).ToList();
			Assert.True(ofA.Count >= 5);
			Assert.All(ofA, kv => Assert.Equal(raised, kv.Value.Level));
			Assert.Contains(ofA, kv => kv.Value.Fill && kv.Key.Sidedef != null);
			Assert.All(plan.Baked.Where(kv => kv.Key.Sector.Index == r.B.Index), kv => Assert.Equal(-1, kv.Value.Level));

			plan = SectorLevelBake(r, pack, manifest, user, all);
			Assert.Equal(raised, r.A.Brightness);
			Assert.Equal(160, r.B.Brightness);
			Assert.StartsWith("LB", r.A.FloorTexture);
			Assert.StartsWith("LB", r.South.Front.MiddleTexture);
			// No UDMF fields on a binary map, and each record holds the levels, through a manifest round trip
			Assert.False(r.A.Fields.ContainsKey("lightfloor"));
			Assert.False(r.South.Front.Fields.ContainsKey("light"));
			Assert.False(r.South.Front.IsFlagSet("nofakecontrast"));
			manifest = GeneratedManifest.Parse(manifest.ToText());
			LightBakeRecord record = manifest.Find(r.A.FloorTexture).Light.Records.Single();
			Assert.Equal(160, record.SectorLevel);
			Assert.Equal(raised, record.RaisedLevel);
			Assert.Empty(record.Fields);
			Assert.Empty(record.Absent);

			// A re-bake starts from the old level, so the level doesn't ratchet
			SectorLevelBake(r, pack, manifest, user, all);
			Assert.Equal(raised, r.A.Brightness);

			// Restoring one wall leaves the level while A still shows a bake; the rest puts it back
			Sidedef south = r.South.Front;
			LightBakeRestoreResult one = LightBakeRestore.Restore(r.Map, manifest, user, "F_SKY1", new LightBakeScope { Plane = (s, c) => false, Side = sd => sd == south });
			Assert.Equal(1, one.Sidedefs);
			Assert.Equal(0, one.Sectors);
			Assert.Equal("WALL", south.MiddleTexture);
			Assert.Equal(raised, r.A.Brightness);
			LightBakeRestoreResult rest = LightBakeRestore.Restore(r.Map, manifest, user, "F_SKY1", all);
			Assert.Equal(1, rest.Sectors);
			Assert.Equal(160, r.A.Brightness);
			Assert.Equal("FLOOR", r.A.FloorTexture);

			// A level changed by hand after the bake stays
			SectorLevelBake(r, pack, manifest, user, all);
			Assert.Equal(raised, r.A.Brightness);
			Set(r.A, "brightness", 200);
			Assert.Equal(0, LightBakeRestore.Restore(r.Map, manifest, user, "F_SKY1", all).Sectors);
			Assert.Equal(200, r.A.Brightness);
		}

		[Fact]
		public void PlanningAndPreparingABakeLeaveTheChangedFlagAlone()
		{
			CloneableMap();
			Rooms r = SectorLevelRooms();
			GeneratedPack pack = TempPack("bakeunchanged");
			GeneratedManifest manifest = new GeneratedManifest();
			GeneratedUser user = new GeneratedUser("/maps/m.wad", "MAP01");
			LightBakeScope all = new LightBakeScope();
			var changed =typeof(MapManager).GetField("changed", Instance)!;
			// An applied bake first, so the next plan restores it on its copy
			SectorLevelBake(r, pack, manifest, user, all);
			Assert.StartsWith("LB", r.A.FloorTexture);

			foreach(bool before in new[] { false, true })
			{
				changed.SetValue(General.Map, before);
				LightTextureBakePlan plan = SectorLevelBake(r, pack, manifest, user, all, false);
				LightBakeWriter.Prepare(pack, GeneratedManifest.Parse(manifest.ToText()), r.Map, plan.Planned, plan.Baked, user, "bake", "zandronum-gl", r.Rules,
					n => false, "", plan.Levels);
				Assert.Equal(before, General.Map.MapDataChanged);
			}
		}

		[Fact]
		public void SectorsThatCantTakeEveryPatchKeepTheirLevel()
		{
			CloneableMap();
			var cases = new List<(string name, Action<Rooms> setup, Func<Rooms, LightBakeScope>? scope, bool raised)>
			{
				("control", r => { }, null, true),
				("a sky ceiling shows no sector light", r => Set(r.A, "ceiltexname", "F_SKY1"), null, true),
				("a refused wall", r => Set(r.South.Front, "texnamemid", "ODD"), null, false),
				("a masked middle", r => Set(r.Shared.Front, "texnamemid", "GRATE"), null, false),
				("Transfer_FloorLight control sector", r => Set(r.South, "action", 210), null, false),
				("Transfer_CeilingLight control sector", r => Set(r.South, "action", 211), null, false),
				("Transfer_WallLight front sector", r => Set(r.South, "action", 16), null, false),
				("a light special baked anyway", r => { Set(r.A, "effect", 1); r.Rules.BakeLightSpecials = true; }, null, false),
				("a neighbour's glow reads its level", r => Set(r.B, "effect", 72), null, false),
				("a wall out of scope", r => { }, r => new LightBakeScope { Side = sd => sd.Line.Index != r.West.Index }, false),
				("the ceiling out of scope", r => { }, r => new LightBakeScope { Plane = (s, c) => !c }, false),
			};
			var failures = new List<string>();
			foreach(var c in cases)
			{
				Rooms r = SectorLevelRooms();
				c.setup(r);
				LightTextureBakePlan plan;
				try { plan = SectorLevelBake(r, TempPack("noraise"), new GeneratedManifest(), new GeneratedUser("/maps/m.wad", "MAP01"), c.scope != null ? c.scope(r) : new LightBakeScope(), false); }
				catch(Exception e) { failures.Add(c.name + ": " + e.GetType().Name + ": " + e.Message); continue; }
				LightBakeSectorLevel level = plan.Levels[r.A.Index];
				var floor = plan.Baked.Single(kv => kv.Key.Sidedef == null && kv.Key.Sector.Index == r.A.Index && !kv.Key.Ceiling);
				if(level.Raised != c.raised) failures.Add(c.name + ": raised " + level.Raised);
				// A kept level still bakes the lit floor, clipped where the light is brighter than the level shows
				else if(!c.raised && (floor.Value.Level != 160 || floor.Value.Clipped == 0)) failures.Add(c.name + ": floor level " + floor.Value.Level + ", clipped " + floor.Value.Clipped);
			}
			Assert.True(failures.Count == 0, string.Join("\n", failures));
		}

		[Fact]
		public void ANeighbourOfA3DFloorTargetKeepsItsLevel()
		{
			CloneableMap();
			foreach(bool ffloor in new[] { false, true })
			{
				// B level with A, so the shared line has no wall part a 3D floor refusal could reach
				var r = new Rooms(0, 128);
				r.Rules.SectorLevels = true;
				r.Source.Square(r.A, false, 0, 0, 128, 128);
				r.Source.Light = (layer, uv) => new Vector3f(0.3f * (float)uv.x, 0.3f * (float)uv.x, 0.3f * (float)uv.x);
				if(ffloor)
				{
					Set(r.B, "tags", new List<int> { 7 });
					Linedef east = r.Map.Linedefs.First(l => l.Back == null && l.Front.Sector == r.B);
					Set(east, "action", 160);
					Set(east, "args", new[] { 7, 1, 0, 255, 0 });
				}
				LightTextureBakePlan plan = SectorLevelBake(r, TempPack("ffloor"), new GeneratedManifest(), new GeneratedUser("/maps/m.wad", "MAP01"), new LightBakeScope(), false);
				Assert.Equal(!ffloor, plan.Levels[r.A.Index].Raised);
			}
		}

		[Fact]
		public void APartialRebakeOfARaisedSectorKeepsItsLevelAndTheOldAmbient()
		{
			CloneableMap();
			Rooms r = SectorLevelRooms();
			GeneratedPack pack = TempPack("partialraise");
			GeneratedManifest manifest = new GeneratedManifest();
			GeneratedUser user = new GeneratedUser("/maps/m.wad", "MAP01");
			SectorLevelBake(r, pack, manifest, user, new LightBakeScope());
			int raised = r.A.Brightness;
			Assert.True(raised > 160);

			// West stays baked out of scope, so A shows its raised level throughout; its surfaces' ambient is still level 160's
			Sidedef west = r.West.Front;
			LightBakeScope part = new LightBakeScope { Side = sd => sd.Line.Index != r.West.Index };
			LightTextureBakePlan plan = SectorLevelBake(r, pack, manifest, user, part);
			Assert.Equal(raised, plan.Shown[r.A.Index]);
			Assert.Equal(160, plan.Planned.GetSectorByIndex(r.A.Index).Brightness);
			// Held at its raised level, so every in-scope surface of A refits to it, unlit walls filled though FillUnlit is off
			Assert.Equal(160, plan.Levels[r.A.Index].Old);
			Assert.Equal(raised, plan.Levels[r.A.Index].New);
			var ofA = plan.Baked.Where(kv => kv.Key.Sector.Index == r.A.Index).ToList();
			Assert.All(ofA, kv => Assert.Equal(raised, kv.Value.Level));
			Assert.Contains(ofA, kv => kv.Value.Fill && kv.Key.Sidedef != null);
			Assert.Equal(raised, r.A.Brightness);
			Assert.StartsWith("LB", west.MiddleTexture);
			// West first leaves the level; the rest of A's records still carry the raise, so restoring them puts it back
			Assert.Equal(0, LightBakeRestore.Restore(r.Map, manifest, user, "F_SKY1", new LightBakeScope { Plane = (s, c) => false, Side = sd => sd == west }).Sectors);
			Assert.Equal(raised, r.A.Brightness);
			Assert.Equal(1, LightBakeRestore.Restore(r.Map, manifest, user, "F_SKY1", new LightBakeScope()).Sectors);
			Assert.Equal(160, r.A.Brightness);
		}

		// Polyobject po drawn in its own sector at x drawx, a 32-unit square (radius about 22.6) anchored at its centre, from a
		// Polyobj_StartLine; returns its lines, the start line first. The anchor is 9300 for a 9301 spot, else 3000.
		private static Linedef[] Polyobject(Rooms r, double spotx, double spoty, int type = 9301, int po = 1, double drawx = 512, int anchortype = 0)
		{
			Sector c = r.Sector(0, 128, 160);
			Vertex[] v = { r.Map.CreateVertex(new Vector2D(drawx, 0)), r.Map.CreateVertex(new Vector2D(drawx + 32, 0)),
				r.Map.CreateVertex(new Vector2D(drawx + 32, 32)), r.Map.CreateVertex(new Vector2D(drawx, 32)) };
			Linedef[] lines = { r.Line(v[1], v[0], c, null), r.Line(v[2], v[1], c, null), r.Line(v[3], v[2], c, null), r.Line(v[0], v[3], c, null) };
			Set(lines[0], "action", 1);
			Set(lines[0], "args", new[] { po, 0, 0, 0, 0 });
			Thing anchor = r.Map.CreateThing();
			Set(anchor, "type", anchortype != 0 ? anchortype : type == 9301 ? 9300 : 3000);
			Set(anchor, "angledoom", po);
			Set(anchor, "pos", new Vector3D(drawx + 16, 16, 0));
			Thing spot = r.Map.CreateThing();
			Set(spot, "type", type);
			Set(spot, "angledoom", po);
			Set(spot, "pos", new Vector3D(spotx, spoty, 0));
			return lines;
		}

		// Polyobj_StartLine's mirror argument
		private static void Mirror(Linedef[] lines, int po, int mirror) { Set(lines[0], "args", new[] { po, mirror, 0, 0, 0 }); }

		// Polyobj_ExplicitLine on every line in order 1-4, mirrors[i] on the line of order i + 1
		private static void Explicit(Linedef[] lines, int po, params int[] mirrors)
		{
			for(int i = 0; i < lines.Length; i++)
			{
				Set(lines[i], "action", 5);
				Set(lines[i], "args", new[] { po, i + 1, i < mirrors.Length ? mirrors[i] : 0, 0, 0 });
			}
		}

		// A thing running a special once; MoveToSpot targets come from things by tag
		private static Thing Trigger(Rooms r, int action, params int[] args)
		{
			Thing trigger = r.Map.CreateThing();
			Set(trigger, "action", action);
			Set(trigger, "args", args.Concat(new int[5 - args.Length]).ToArray());
			return trigger;
		}

		private static void MapSpot(Rooms r, int tag, double x, double y)
		{
			Thing spot = r.Map.CreateThing();
			Set(spot, "type", 9001);
			Set(spot, "tag", tag);
			Set(spot, "pos", new Vector3D(x, y, 0));
		}

		[Fact]
		public void SectorsAPolyobjectCanOverlapKeepTheirLevel()
		{
			CloneableMap();
			// B spans x 128-256; A's level is kept when the polyobject can reach it
			var cases = new List<(string name, Action<Rooms> setup, bool raised)>
			{
				("spot in B, clear of A", r => Polyobject(r, 200, 64), true),
				("spot in A", r => Polyobject(r, 64, 64), false),
				("Hexen spawn spot in A, Hexen game", r => { Polyobject(r, 64, 64, 3001); r.Rules.HexenPolyobjectThings = true; }, false),
				("Hexen spawn spot in A, another game", r => Polyobject(r, 64, 64, 3001), true),
				("9300 anchor, Hexen spawn spot in A, Hexen game", r => { Polyobject(r, 64, 64, 3001, anchortype: 9300); r.Rules.HexenPolyobjectThings = true; }, false),
				("Polyobj_MoveTo into A", r => { Polyobject(r, 200, 64); Trigger(r, 88, 1, 8, 64, 64); }, false),
				("Polyobj_OR_MoveTo into A", r => { Polyobject(r, 200, 64); Trigger(r, 89, 1, 8, 64, 64); }, false),
				("Polyobj_MoveTo within B", r => { Polyobject(r, 200, 64); Trigger(r, 88, 1, 8, 220, 64); }, true),
				("Polyobj_MoveToSpot into A", r => { Polyobject(r, 200, 64); MapSpot(r, 5, 64, 64); Trigger(r, 86, 1, 8, 5); }, false),
				("Polyobj_OR_MoveToSpot into A", r => { Polyobject(r, 200, 64); MapSpot(r, 5, 64, 64); Trigger(r, 59, 1, 8, 5); }, false),
				("Polyobj_MoveToSpot within B", r => { Polyobject(r, 200, 64); MapSpot(r, 5, 220, 64); Trigger(r, 86, 1, 8, 5); }, true),
				// Polyobject 1 moves east; a mirror moves west from B into A
				("a mirror moving into A", r =>
				{
					Mirror(Polyobject(r, 600, 64), 1, 2);
					Polyobject(r, 200, 64, po: 2, drawx: 600);
					Trigger(r, 4, 1, 8, 0, 64);
				}, false),
				("a mirror's mirror", r =>
				{
					Mirror(Polyobject(r, 600, 64), 1, 2);
					Mirror(Polyobject(r, 600, 64, po: 2, drawx: 600), 2, 3);
					Polyobject(r, 200, 64, po: 3, drawx: 688);
					Trigger(r, 4, 1, 8, 0, 64);
				}, false),
				("no mirror, the same move", r =>
				{
					Polyobject(r, 600, 64);
					Polyobject(r, 200, 64, po: 2, drawx: 600);
					Trigger(r, 4, 1, 8, 0, 64);
				}, true),
				// Zandronum ignores an ExplicitLine of a polyobject with a StartLine, its zero mirror too
				("a StartLine's mirror beside a stray ExplicitLine", r =>
				{
					Linedef[] lines = Polyobject(r, 600, 64);
					Mirror(lines, 1, 2);
					Set(lines[1], "action", 5);
					Set(lines[1], "args", new[] { 1, 1, 0, 0, 0 });
					Polyobject(r, 200, 64, po: 2, drawx: 600);
					Trigger(r, 4, 1, 8, 0, 64);
				}, false),
				("ExplicitLine polyobject spot in A", r => Explicit(Polyobject(r, 64, 64), 1), false),
				("ExplicitLine mirror from its first line", r =>
				{
					Explicit(Polyobject(r, 600, 64), 1, 2);
					Polyobject(r, 200, 64, po: 2, drawx: 600);
					Trigger(r, 4, 1, 8, 0, 64);
				}, false),
				// Zandronum reads the mirror off the first line only, none here
				("ExplicitLine mirror on a later line", r =>
				{
					Explicit(Polyobject(r, 600, 64), 1, 0, 2);
					Polyobject(r, 200, 64, po: 2, drawx: 600);
					Trigger(r, 4, 1, 8, 0, 64);
				}, true),
				("spot in B, within its radius of A", r => Polyobject(r, 140, 64), false),
				("Polyobj_Move west into A", r =>
				{
					Polyobject(r, 200, 64);
					Thing trigger = r.Map.CreateThing();
					Set(trigger, "action", 4);
					Set(trigger, "args", new[] { 1, 8, 128, 64, 0 });
				}, false),
				("Polyobj_Move east, away from A", r =>
				{
					Polyobject(r, 200, 64);
					Thing trigger = r.Map.CreateThing();
					Set(trigger, "action", 4);
					Set(trigger, "args", new[] { 1, 8, 0, 64, 0 });
				}, true),
			};
			var failures = new List<string>();
			foreach(var c in cases)
			{
				Rooms r = SectorLevelRooms();
				c.setup(r);
				LightTextureBakePlan plan;
				try { plan = SectorLevelBake(r, TempPack("polyraise"), new GeneratedManifest(), new GeneratedUser("/maps/m.wad", "MAP01"), new LightBakeScope(), false); }
				catch(Exception e) { failures.Add(c.name + ": " + e.GetType().Name + ": " + e.Message); continue; }
				if(plan.Levels[r.A.Index].Raised != c.raised) failures.Add(c.name + ": raised " + plan.Levels[r.A.Index].Raised);
			}
			Assert.True(failures.Count == 0, string.Join("\n", failures));
		}

		[Fact]
		public void ADroppedFillInARaisedSectorRefusesTheWrite()
		{
			CloneableMap();
			Rooms r = SectorLevelRooms();
			GeneratedPack pack = TempPack("raisedfill");
			GeneratedManifest manifest = new GeneratedManifest();
			GeneratedUser user = new GeneratedUser("/maps/m.wad", "MAP01");
			LightTextureBakePlan plan = SectorLevelBake(r, pack, manifest, user, new LightBakeScope(), false);
			Assert.True(plan.Levels[r.A.Index].Raised);
			Func<GeneratedManifest, LightBakeWrite> prepare = m => LightBakeWriter.Prepare(pack, m, r.Map, plan.Planned, plan.Baked, user, "bake", "zandronum-gl",
				r.Rules, n => m.Find(n) != null, "", plan.Levels);
			// Only fills use WALL: in raised A they can't drop back to the base, which would show the raised level
			Func<GeneratedManifest, string, ICollection<string>, string> check = (m, name, patches) => m.Find(name).Light.Base == "WALL" ? "needs WALL" : null;
			string? refusal;
			LightTextureBakeSession.PrepareChecked(manifest.ToText(), plan.Baked, prepare, check, out refusal, plan.Levels);
			Assert.Equal("needs WALL", refusal);
			Assert.Contains(plan.Baked, kv => kv.Value.Fill && kv.Key.Sidedef != null && kv.Value.Level >= 0);
			// Without the levels the fills drop and the write goes ahead
			LightTextureBakeSession.PrepareChecked(manifest.ToText(), plan.Baked, prepare, check, out refusal);
			Assert.Null(refusal);
		}

		[Fact]
		public void ASectorLevelRecordNeedsItsManifestVersion()
		{
			CloneableMap();
			Rooms r = SectorLevelRooms();
			GeneratedManifest manifest = new GeneratedManifest();
			SectorLevelBake(r, TempPack("levelversion"), manifest, new GeneratedUser("/maps/m.wad", "MAP01"), new LightBakeScope());
			string text = manifest.ToText();
			Assert.Equal(GeneratedManifest.SECTOR_LEVEL_VERSION, GeneratedManifest.Parse(text).Version);
			string older = text.Replace("version = " + GeneratedManifest.SECTOR_LEVEL_VERSION + ";", "version = " + (GeneratedManifest.SECTOR_LEVEL_VERSION - 1) + ";");
			Assert.NotEqual(text, older);
			Assert.Contains("needs version " + GeneratedManifest.SECTOR_LEVEL_VERSION, Assert.Throws<FormatException>(() => GeneratedManifest.Parse(older)).Message);
		}

		[Fact]
		public void AUdmfRecordWritesNoSectorLevel()
		{
			CloneableMap();
			var r = new Rooms();
			r.Source.Square(r.A, false, 0, 0, 128, 128);
			r.Source.Light = (layer, uv) => new Vector3f(0.3f, 0.3f, 0.3f);
			GeneratedManifest manifest = new GeneratedManifest();
			LightTextureBakePlan plan = SectorLevelBake(r, TempPack("udmfrecord"), manifest, new GeneratedUser("/maps/m.wad", "MAP01"), new LightBakeScope());
			Assert.Null(plan.Levels);
			Assert.True(r.A.Fields.GetValue("lightfloorabsolute", false));
			Assert.DoesNotContain("sectorlevel", manifest.ToText());
			Assert.True(GeneratedManifest.Parse(manifest.ToText()).Version < GeneratedManifest.SECTOR_LEVEL_VERSION);
			Assert.Equal(-1, GeneratedManifest.Parse(manifest.ToText()).Find(r.A.FloorTexture).Light.Records.Single().RaisedLevel);
		}
	}
}
