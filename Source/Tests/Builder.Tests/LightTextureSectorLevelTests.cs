using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Data;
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
			// Above 192 the remap is the identity, so contrast moves by levels; below it, by remapped light: 200 - 16 is level 188's 184
			Assert.Equal(gl.At(216), LightCurves.ZandronumGlShown(200, 16));
			Assert.Equal(LightCurves.ZandronumGlRemap(188), 184);
			Assert.Equal(gl.At(188), LightCurves.ZandronumGlShown(200, -16));
			// 180 remaps to 169, plus 16 is 185, between levels 188 (184) and 189 (186)
			float between = LightCurves.ZandronumGlShown(180, 16);
			Assert.InRange(between, gl.At(188), gl.At(189));
			Assert.Equal(gl.At(254), LightCurves.ZandronumGlShown(254, -16));
			Assert.True(LightCurves.ZandronumGlShown(160, -16) < gl.At(160));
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
			Assert.Equal(-1, GeneratedManifest.Parse(manifest.ToText()).Find(r.A.FloorTexture).Light.Records.Single().RaisedLevel);
		}
	}
}
