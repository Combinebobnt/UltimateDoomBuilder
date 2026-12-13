using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;

namespace Builder.Tests
{
	// Filling unlit surfaces at their own level, so they stop brightening near the player in Zandronum GL
	public partial class LightTexturePlannerTests
	{
		// MapSet.Clone reads the linedef colour presets
		private static void CloneablePresets()
		{
			var info = (CodeImp.DoomBuilder.Config.ConfigurationInfo)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(CodeImp.DoomBuilder.Config.ConfigurationInfo));
			GC.SuppressFinalize(info);
			info.LinedefColorPresets = new CodeImp.DoomBuilder.GZBuilder.Data.LinedefColorPreset[0];
			typeof(MapManager).GetField("configinfo", Instance)!.SetValue(General.Map, info);
		}

		// Rooms side by side, x from xs[i] to xs[i + 1], y 0 to 128, floor 0 and ceiling 128, all at one light level.
		// Room i's south and north walls are one-sided; rooms share the line between them, which draws nothing.
		private sealed class Row
		{
			public readonly MapSet Map = new MapSet();
			public readonly List<Sector> Rooms = new List<Sector>();
			public readonly List<Linedef> South = new List<Linedef>(), North = new List<Linedef>();
			public readonly Linedef West, East;
			public readonly FakeSource Source = new FakeSource();
			public readonly LightBakeMapRules Rules = new LightBakeMapRules { Source = LightCurves.UZDoomGl, FillUnlit = true };
			public readonly GeneratedPack Pack = GeneratedPack.Open(Path.Combine(Path.GetTempPath(), "udb-fill-" + Guid.NewGuid().ToString("N") + ".wad"));
			public readonly GeneratedUser User = new GeneratedUser("/maps/m.wad", "MAP01");
			public GeneratedManifest Manifest = new GeneratedManifest();
			public int Progress;

			public Row(int light, params int[] xs) : this(light, xs, 1) { }

			// South holds every room's south wall split into segments lines, in order
			public Row(int light, int[] xs, int segments)
			{
				int n = xs.Length - 1;
				Vertex[] bottom = xs.Select(x => Map.CreateVertex(new Vector2D(x, 0))).ToArray();
				Vertex[] top = xs.Select(x => Map.CreateVertex(new Vector2D(x, 128))).ToArray();
				for(int i = 0; i < n; i++)
				{
					Sector s = Map.CreateSector();
					Set(s, "floorheight", 0);
					Set(s, "ceilheight", 128);
					Set(s, "brightness", light);
					Set(s, "floortexname", "FLOOR");
					Set(s, "ceiltexname", "CEIL");
					Rooms.Add(s);
				}
				for(int i = 0; i < n; i++)
				{
					Vertex from = bottom[i];
					for(int k = 1; k < segments; k++)
					{
						Vertex to = Map.CreateVertex(new Vector2D(xs[i] + (xs[i + 1] - xs[i]) * k / (double)segments, 0));
						South.Add(Line(from, to, Rooms[i], null));
						from = to;
					}
					South.Add(Line(from, bottom[i + 1], Rooms[i], null));
					North.Add(Line(top[i + 1], top[i], Rooms[i], null));
					if(i > 0) Line(top[i], bottom[i], Rooms[i - 1], Rooms[i]);
				}
				West = Line(top[0], bottom[0], Rooms[0], null);
				East = Line(top[n], bottom[n], Rooms[n - 1], null);
			}

			private Linedef Line(Vertex a, Vertex b, Sector front, Sector? back)
			{
				Linedef l = Map.CreateLinedef(a, b);
				Set(l, "length", Vector2D.Distance(a.Position, b.Position));
				LightTexturePlannerTests.Rooms.Texture(Map.CreateSidedef(l, true, front), back == null ? "WALL" : "-", back == null ? "-" : "UPPER", back == null ? "-" : "LOWER");
				if(back != null) LightTexturePlannerTests.Rooms.Texture(Map.CreateSidedef(l, false, back), "-", "UPPER", "LOWER");
				return l;
			}

			// Room i's floor lit on layer 0 (brightening west to east), its ceiling on layer 1 with no light
			public void Light(int room)
			{
				Source.Square(Rooms[room], false, 0, 0, 128, 128);
				Source.Square(Rooms[room], true, 0, 0, 128, 128, 1, 1);
				Source.Light = (layer, uv) => layer == 0 ? new Vector3f(0.3f * (float)uv.x, 0.3f * (float)uv.x, 0.3f * (float)uv.x) : new Vector3f();
			}

			public LightBakeBase Resolve(string name, bool flat, out string refusal)
			{
				refusal = null!;
				return new LightBakeBase(name, 64, 64, new string('a', 64)); // a hash, so the manifest's text parses

			}

			// The dialog's steps over the whole map; failing names the base whose textures fail the dependency check.
			// Without reparse, Prepare writes into Manifest itself, skipping the manifest text round trip.
			public (LightTextureBakePlan plan, LightBakeWrite write, string? refusal) Bake(string? failing = null, bool apply = true, bool reparse = true)
			{
				LightBakeScope all = new LightBakeScope();
				LightTextureBakePlan plan = LightTextureBakeSession.Plan(Map, Source, Manifest, User, all, Resolve, Rules);
				LightTextureBakeSession.Bake(plan, LightCurves.ZandronumGl, CancellationToken.None, n => Progress = n);
				string? refusal = null;
				// The pack is never written here, so its own manifest can't tell which names earlier bakes took
				Func<GeneratedManifest, LightBakeWrite> prepare = m => LightBakeWriter.Prepare(Pack, m, Map, plan.Planned, plan.Baked, User, "bake", "zandronum-gl", Rules, n => m.Find(n) != null, "");
				LightBakeWrite write = reparse
					? LightTextureBakeSession.PrepareChecked(Manifest.ToText(), plan.Baked, prepare,
						(m, name, patches) => m.Find(name).Light.Base == failing ? "needs " + failing : null, out refusal)
					: prepare(Manifest);
				if(apply && refusal == null)
				{
					LightBakeWriter.Apply(write, Map, write.Manifest, User, Rules.SkyFlat, all);
					Manifest = write.Manifest;
				}
				return (plan, write, refusal);
			}

			public LightBakeOutcome Plane(LightTextureBakePlan plan, int room, bool ceiling)
			{
				return plan.Baked.Single(kv => kv.Key.Sidedef == null && kv.Key.Sector.Index == Rooms[room].Index && kv.Key.Ceiling == ceiling).Value;
			}

			public LightBakeOutcome Wall(LightTextureBakePlan plan, Linedef line)
			{
				return plan.Baked.Single(kv => kv.Key.Sidedef != null && kv.Key.Sidedef.Line.Index == line.Index).Value;
			}
		}

		[Fact]
		public void WithFillOnDrawnUnlitSurfacesPlanAsBaseSizeUnlitGroups()
		{
			var r = new Rooms();
			r.Rules.FillUnlit = true;
			r.Source.Square(r.A, false, 0, 0, 128, 128, -1, -1); // A's ceiling has no flat at all
			LightBakeGroup floor = r.Group(r.A, false);
			Assert.True(floor.Unlit);
			Assert.Null(floor.Refusal);
			LightBakePart part = Assert.Single(floor.Parts);
			Assert.Equal((64, 64, 160, 0), (part.Width, part.Height, part.SourceLevel, part.Triangles.Length));
			Assert.True(r.Group(r.A, true).Unlit);

			// A 128x128 one-sided wall gets one base tile, at its level with fake contrast
			LightBakeGroup wall = r.Group(r.South.Front);
			Assert.True(wall.Unlit);
			LightBakePart wallpart = Assert.Single(wall.Parts);
			Assert.Equal((64, 64, 144, LightBakeSurface.Middle), (wallpart.Width, wallpart.Height, wallpart.SourceLevel, wallpart.Surface));
			Assert.Equal(new[] { LightBakeSurface.Upper, LightBakeSurface.Lower }, r.Group(r.Shared.Front).Parts.Select(p => p.Surface));
			// B is inside A's height range, so the shared line's back draws nothing and plans nothing
			Assert.DoesNotContain(r.Plan(), g => g.Sidedef == r.Shared.Back);

			Set(r.B, "ceiltexname", "F_SKY1");
			Assert.Equal(LightTexturePlanner.Sky, r.Group(r.B, true).Refusal);
			Field(r.A.Fields, "fadecolor", 0x202020);
			LightBakeGroup fogged = r.Group(r.A, false);
			Assert.Equal((true, LightTexturePlanner.Fog), (fogged.Unlit, fogged.Refusal));
			Assert.Empty(fogged.Parts);

			r.Rules.FillUnlit = false;
			Assert.Empty(r.Plan());
		}

		[Fact]
		public void AFillMatchesTheZeroLightTexelsOfABakedNeighbour()
		{
			var r = new Rooms();
			r.Rules.FillUnlit = true;
			r.Rules.Source = LightCurves.UZDoomGl;
			var failures = new List<string>();
			// sector level, then the plan's table: Zandronum GL level and the patch's channel (-1: no patch, the base suffices)
			foreach(var (light, level, channel) in new[] { (96, 145, 21), (112, 145, 101), (145, 147, -1), (192, 192, 252), (216, 233, -1) })
			{
				Set(r.A, "brightness", light);
				LightBakeGroup group = r.Group(r.A, false);
				LightBakeOutcome fill = LightTexturePlanner.Fill(group, LightCurves.ZandronumGl);
				int[] patch = fill.Patches[0];
				int got = patch == null ? -1 : patch.Distinct().Single() & 0xff;
				// A lit part's zero-light texel at the same level
				LightTextureRaster dark = new LightTextureRaster(1, 1, group.Parts[0].Ambient, new[] { new Vector3f() });
				int[] texel = LightTextureBaker.Modulation(dark, LightCurves.ZandronumGl, fill.Level, out _);
				int neighbour = texel == null ? -1 : texel[0] & 0xff;
				if(!fill.Fill || fill.Level != level || got != channel || neighbour != got || (patch != null && patch.Length != 64 * 64))
					failures.Add(light + ": level " + fill.Level + " channel " + got + " neighbour " + neighbour + ", expected " + level + "/" + channel);
			}
			Assert.True(failures.Count == 0, string.Join("\n", failures));
		}

		[Fact]
		public void ASessionFillsUnlitSurfacesInAndBesideLitSectorsOnly()
		{
			CloneablePresets();
			var w = new Row(96, 0, 128, 384, 512);
			w.Light(0);
			var (plan, write, refusal) = w.Bake(apply: false);
			Assert.Null(refusal);
			Assert.Equal(plan.Groups.Count, w.Progress);

			LightBakeOutcome floor = w.Plane(plan, 0, false);
			Assert.True(floor.Level >= 0 && !floor.Fill);
			// The lit ceiling's light is zero, so it fills, at base size though its part is the whole ceiling
			LightBakeOutcome ceiling = w.Plane(plan, 0, true);
			Assert.Equal((true, 145), (ceiling.Fill, ceiling.Level));
			Assert.Equal(64 * 64, ceiling.Patches[0].Length);
			Assert.False(plan.Baked.Single(kv => kv.Value == ceiling).Key.Unlit);
			foreach(LightBakeOutcome o in new[] { w.Plane(plan, 1, false), w.Plane(plan, 1, true), w.Wall(plan, w.South[0]), w.Wall(plan, w.West), w.Wall(plan, w.South[1]) })
				Assert.True(o.Fill);
			foreach(LightBakeOutcome o in new[] { w.Plane(plan, 2, false), w.Plane(plan, 2, true), w.Wall(plan, w.South[2]), w.Wall(plan, w.East) })
				Assert.Equal(-1, o.Level);

			Assert.Equal((3, 5, 5), (write.FilledPlanes, write.FilledSidedefs, write.Unlit));
			Assert.Empty(write.Refused);
			string summary = LightTextureBakeSession.Summary(write, 0);
			Assert.Contains("Baked: 1 plane(s), 0 sidedef(s), 1 surface(s).", summary);
			Assert.Contains("Unlit surfaces baked at their own level: 3 plane(s), 5 sidedef(s).", summary);
			Assert.Contains("Left as they are, no baked light: 5.", summary);
			string ceilingname = write.Edits.Single(e => e.Sidedef == null && e.Ceiling && e.Sector.Index == w.Rooms[0].Index).Names[LightBakeSurface.Ceiling];
			Assert.Equal(64, write.Manifest.Find(ceilingname).CompositeWidth);

			// No lit group: nothing fills
			w.Source.Light = (layer, uv) => new Vector3f();
			var (dark, darkwrite, _) = w.Bake(apply: false);
			Assert.All(dark.Baked, kv => Assert.True(kv.Value == null || kv.Value.Level < 0));
			Assert.Equal(0, darkwrite.FilledPlanes + darkwrite.FilledSidedefs);
		}

		[Fact]
		public void FilledWallsShareOneEntryAndRestoreAndRebakeFromTheirBase()
		{
			CloneablePresets();
			var w = new Row(96, 0, 128, 384, 512);
			w.Light(0);
			Sidedef shortwall = w.South[0].Front, longwall = w.South[1].Front;
			w.Bake();
			string name = shortwall.MiddleTexture;
			Assert.StartsWith("LB", name);
			Assert.Equal(name, longwall.MiddleTexture);
			// Rooms 0 and 1's south and north walls all run east-west at level 80
			GeneratedEntry entry = w.Manifest.Find(name);
			Assert.Equal(name, w.North[1].Front.MiddleTexture);
			Assert.Equal(4, entry.Light.Records.Count);
			Assert.Equal((64, 64), (entry.CompositeWidth, entry.CompositeHeight));
			Assert.True(longwall.IsFlagSet("nofakecontrast"));
			Assert.True(longwall.Fields.GetValue("lightabsolute", false));
			Assert.Equal(145, longwall.Fields.GetValue("light", 0));

			// A rebake plans from the base and reuses the entry
			var (plan, again, _) = w.Bake();
			Assert.Equal("WALL", plan.Groups.Single(g => g.Sidedef != null && g.Sidedef.Line.Index == w.South[1].Index).Parts.Single().Base.Name);
			Assert.Empty(again.NewTextures);
			Assert.Equal(name, longwall.MiddleTexture);
			Assert.Equal(4, w.Manifest.Find(name).Light.Records.Count);

			LightBakeRestore.Restore(w.Map, w.Manifest, w.User, w.Rules.SkyFlat, new LightBakeScope());
			foreach(Sidedef sd in new[] { shortwall, longwall })
			{
				Assert.Equal("WALL", sd.MiddleTexture);
				Assert.False(sd.IsFlagSet("nofakecontrast"));
				Assert.False(sd.Fields.ContainsKey("light") || sd.Fields.ContainsKey("lightabsolute"));
			}
			Assert.Equal("CEIL", w.Rooms[1].CeilTexture);
		}

		[Fact]
		public void AFillWhoseBaseFailsTheDependencyCheckStaysNative()
		{
			CloneablePresets();
			var w = new Row(96, 0, 128, 384, 512);
			w.Light(0);

			// Fresh manifest: the ceilings, the class (b) one included, drop out unrefused; the rest is written
			var (_, write, refusal) = w.Bake("CEIL", apply: false);
			Assert.Null(refusal);
			Assert.Empty(write.Refused);
			Assert.Empty(write.KeptPlanes);
			Assert.Equal((1, 5, 7), (write.FilledPlanes, write.FilledSidedefs, write.Unlit));
			Assert.DoesNotContain(write.Manifest.Entries, e => e.Light != null && e.Light.Base == "CEIL");
			Assert.DoesNotContain(write.Manifest.Entries, e => e.Light != null && e.Light.Records.Any(x => x.Surface == LightBakeSurface.Ceiling));
			Assert.DoesNotContain(write.Edits, e => e.Sidedef == null && e.Ceiling);
			Assert.Contains(write.Edits, e => e.Sidedef == null && !e.Ceiling && !e.Fill);
			// A base a lit group uses still fails the write
			Assert.Equal("needs FLOOR", w.Bake("FLOOR", apply: false).refusal);

			// Over an earlier fill the ceiling goes back to its base, not kept on that bake. Only new textures are
			// checked, so the rooms brighten to make the second bake's fills new.
			w.Bake();
			Assert.StartsWith("LB", w.Rooms[0].CeilTexture);
			foreach(Sector s in w.Rooms) Set(s, "brightness", 128);
			Assert.Null(w.Bake("CEIL").refusal);
			Assert.Equal("CEIL", w.Rooms[0].CeilTexture);
			Assert.Equal("CEIL", w.Rooms[1].CeilTexture);
			Assert.StartsWith("LB", w.Rooms[1].FloorTexture);

		}

		[Fact]
		public void AnUnlitSwitchInALitSectorIsNotFilledAndAnEarlierFillGoesBack()
		{
			CloneablePresets();
			var w = new Row(96, 0, 128, 384, 512);
			w.Light(0);
			Sidedef switchwall = w.South[0].Front;
			Rooms.Texture(switchwall, "SWITCH", "-", "-");
			Set(w.South[0], "action", 80);
			w.Rules.SwitchTexture = n => n == "SWITCH";

			// The session test's counts with one fill fewer: the switch is refused, counted as left unlit
			var (plan, write, _) = w.Bake();
			Assert.Equal(LightTexturePlanner.Switch, plan.Groups.Single(g => g.Sidedef != null && g.Sidedef.Line.Index == w.South[0].Index).Refusal);
			Assert.Equal((3, 4, 6), (write.FilledPlanes, write.FilledSidedefs, write.Unlit));
			Assert.Equal(0, write.SwitchRestored);
			Assert.Equal("SWITCH", switchwall.MiddleTexture);

			// Filled by a version that didn't know switches, then rebaked
			w.Rules.SwitchTexture = n => false;
			w.Bake();
			Assert.StartsWith("LB", switchwall.MiddleTexture);
			w.Rules.SwitchTexture = n => n == "SWITCH";
			var (_, restored, _) = w.Bake();
			Assert.Equal(1, restored.SwitchRestored);
			Assert.Equal("SWITCH", switchwall.MiddleTexture);
			Assert.False(switchwall.IsFlagSet("nofakecontrast"));
			Assert.False(switchwall.Fields.ContainsKey("light") || switchwall.Fields.ContainsKey("lightabsolute"));
			Assert.StartsWith("LB", w.South[1].Front.MiddleTexture);
		}

		[Fact]
		public void WithFillOffABakeLeavesUnlitSurfacesOut()
		{
			CloneablePresets();
			var w = new Row(96, 0, 128, 384, 512);
			w.Rules.FillUnlit = false;
			w.Light(0);
			var (plan, write, _) = w.Bake(apply: false);
			Assert.Equal(2, plan.Groups.Count);
			Assert.DoesNotContain(plan.Groups, g => g.Unlit);
			Assert.DoesNotContain(plan.Baked, kv => kv.Value != null && kv.Value.Fill);
			Assert.Equal(-1, w.Plane(plan, 0, true).Level);
			Assert.Equal((0, 0, 1), (write.FilledPlanes, write.FilledSidedefs, write.Unlit));
			Assert.DoesNotContain("Unlit surfaces baked", LightTextureBakeSession.Summary(write, 0));
		}

		[Fact]
		public void RecordLookupFollowsEveryChangeToTheRecords()
		{
			GeneratedUser me = new GeneratedUser("/maps/m.wad", "MAP01"), other = new GeneratedUser("/maps/n.wad", "MAP01");
			Func<GeneratedUser, string, LightBakeRecord> rec = (u, g) => new LightBakeRecord { User = u, Surface = LightBakeSurface.Middle, Geometry = g };
			var records = new LightBakeRecords();
			LightBakeRecord a1 = rec(me, "a"), a2 = rec(me, "a"), b = rec(me, "b"), a3 = rec(other, "a");
			records.Add(a1);
			Assert.Same(a1, records.Find(me, LightBakeSurface.Middle, "a")); // builds the index
			records.Add(a2);
			records.Add(b);
			records.Add(a3);
			Assert.Same(a2, records.Find(me, LightBakeSurface.Middle, "a"));
			Assert.Same(a3, records.Find(other, LightBakeSurface.Middle, "a"));
			Assert.Null(records.Find(me, LightBakeSurface.Upper, "a"));
			records.Remove(a2);
			Assert.Same(a1, records.Find(me, LightBakeSurface.Middle, "a"));
			records.Remove(a1);
			Assert.Null(records.Find(me, LightBakeSurface.Middle, "a"));
			records.Insert(0, a1);
			records.Add(a2);
			LightBakeRecord a4 = rec(me, "a");
			records.ReplaceAll(new[] { a4 });
			Assert.Equal(new[] { b, a3, a4 }, records);
			Assert.Same(a4, records.Find(me, LightBakeSurface.Middle, "a"));
			// Within one call a later record of the same key replaces an earlier one, as one call per record would
			LightBakeRecord c1 = rec(me, "c"), c2 = rec(me, "c"), b2 = rec(me, "b");
			records.ReplaceAll(new[] { c1, b2, c2 });
			Assert.Equal(new[] { a3, a4, b2, c2 }, records);
			Assert.Same(c2, records.Find(me, LightBakeSurface.Middle, "c"));
			Assert.Equal(1, records.RemoveAll(new HashSet<LightBakeRecord> { a4, rec(me, "a") }));
			Assert.Equal(new[] { a3, b2, c2 }, records);
			Assert.Null(records.Find(me, LightBakeSurface.Middle, "a"));
			records[1] = rec(me, "d");
			Assert.Null(records.Find(me, LightBakeSurface.Middle, "b"));
			Assert.NotNull(records.Find(me, LightBakeSurface.Middle, "d"));
			records.Clear();
			Assert.Null(records.Find(me, LightBakeSurface.Middle, "d"));
		}

		// Every path that scans an entry's records once per surface, over n filled walls on one entry
		private static double RecordPipelineSeconds(int n, out int manifestchars)
		{
			var w = new Row(96, new[] { 0, 2 * n }, n);
			w.Light(0);
			System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
			var (_, write, refusal) = w.Bake();
			Assert.Null(refusal);
			Assert.Equal(n + 3, write.FilledSidedefs);
			List<string> lit = w.Manifest.Entries.Where(e => e.Light != null).Select(e => e.Name).ToList();
			Dictionary<string, List<LightBakeShown>> shown = LightBakeGeometry.Shown(w.Map, lit, w.Rules.SkyFlat, w.Rules);
			GeneratedTexturesBookkeeping.UpdateLightRecords(w.Manifest, w.User, shown, null);
			foreach(string name in lit)
			{
				GeneratedEntry e = w.Manifest.Find(name);
				string why;
				Assert.Equal(GeneratedEntryState.Current, GeneratedTexturesBookkeeping.LightStaleness(e,
					new LightBakeBase(e.Light.Base, 64, 64, e.Light.BaseHash), null!, shown[name], w.User, "", out why));
			}
			Assert.Equal(0, LightBakeSourceHash.StaleCount(w.Manifest, shown, w.User, ""));
			// The text round trip is upstream's parser, quadratic in one entry's records, so it runs off the clock
			clock.Stop();
			string text = w.Manifest.ToText();
			GeneratedManifest reloaded = GeneratedManifest.Parse(text);
			clock.Start();
			// A reload sorts records by geometry hash, out of the surfaces' order
			Assert.False(GeneratedTexturesBookkeeping.UpdateLightRecords(reloaded, w.User, shown, null));
			LightBakeRestoreResult restored = LightBakeRestore.Restore(w.Map, reloaded, w.User, w.Rules.SkyFlat, new LightBakeScope());
			Assert.Equal((2, n + 3), (restored.Planes, restored.Sidedefs));
			w.Manifest = reloaded;
			var (_, rebake, _) = w.Bake(reparse: false);
			Assert.Equal(n + 3, rebake.FilledSidedefs);
			// A Save As copies every record
			Assert.True(GeneratedTexturesBookkeeping.UpdateLightRecords(w.Manifest, new GeneratedUser("/maps/copy.wad", "MAP01"), shown, null));
			Assert.Equal(2 * (n + 5), w.Manifest.Entries.Where(e => e.Light != null).Sum(e => e.Light.Records.Count));
			manifestchars = text.Length;
			return clock.Elapsed.TotalSeconds;
		}

		[Fact]
		public void RecordHandlingStaysLinearInTheSurfacesOneFillShares()
		{
			CloneablePresets();
			int chars;
			RecordPipelineSeconds(200, out chars); // JIT warm-up, untimed
			// Best of two per size: a stall on a busy machine lands in one run, not both
			double small = Math.Min(RecordPipelineSeconds(2000, out chars), RecordPipelineSeconds(2000, out chars));
			int smallchars = chars;
			double large = Math.Min(RecordPipelineSeconds(8000, out chars), RecordPipelineSeconds(8000, out chars));
			Console.WriteLine("record pipeline: 2000 walls " + small.ToString("0.000") + " s (" + smallchars + " chars), 8000 walls "
				+ large.ToString("0.000") + " s (" + chars + " chars), ratio " + (large / small).ToString("0.00"));
			// Linear is 4; a per-surface scan of the records on reload or Save As gives about 8.5
			Assert.True(large <= 6 * small, "8000 walls took " + large + " s, 2000 took " + small + " s");
		}
	}
}
