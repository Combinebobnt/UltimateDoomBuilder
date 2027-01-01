using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Compilers;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using System.Text;
using System.Windows.Forms;

namespace Builder.Tests
{
	public class LightmapBakeTests : IDisposable
	{
		private readonly string directory = Path.Combine(Path.GetTempPath(), "lightmap-bake-" + Guid.NewGuid().ToString("N"));

		public LightmapBakeTests() { Directory.CreateDirectory(directory); }

		public void Dispose() { Directory.Delete(directory, true); }

		#region Arguments and progress

		[Fact]
		public void ArgumentsUseZdbspStyleNodesAndCapThreads()
		{
			var settings = new LightmapBakeSettings();
			Assert.Equal("-c -X -m MAP01 -j 4 -S 1024 -o \"/t/out.wad\" \"/t/in.wad\"",
				LightmapBaker.BuildArguments(settings, 16, "MAP01", "/t/in.wad", "/t/out.wad"));
			Assert.Contains("-j 2 ", LightmapBaker.BuildArguments(settings, 2, "MAP01", "in", "out"));

			settings.Threads = 12;
			settings.CpuOnly = true;
			settings.TextureSize = 256;
			Assert.Equal("-c -X -m MAP01 -C -j 12 -S 256 -o \"out\" \"in\"",
				LightmapBaker.BuildArguments(settings, 2, "MAP01", "in", "out"));
		}

		[Fact]
		public void MissingBakerIsReported()
		{
			var settings = new LightmapBakeSettings();
			Assert.NotNull(settings.BakerProblem());
			settings.BakerPath = Path.Combine(directory, "zdray");
			Assert.StartsWith("The ZDRay executable was not found", settings.BakerProblem());
			File.WriteAllText(settings.BakerPath, "");
			Assert.Null(settings.BakerProblem());
		}

		#region Baker list

		private static Configuration Cfg(string text)
		{
			Configuration cfg = new Configuration(true);
			Assert.True(cfg.InputConfiguration(text, true), cfg.ErrorDescription + " line " + cfg.ErrorLine);
			return cfg;
		}

		private static LightmapBakeSettings ListSettings(string bundled = null)
		{
			return new LightmapBakeSettings { BundledBaker = () => bundled };
		}

		private static LightmapBakeSettings ReadList(Configuration cfg, string bundled = null)
		{
			LightmapBakeSettings s = ListSettings(bundled);
			s.ReadBakers(cfg);
			return s;
		}

		private string BakerFile(string name)
		{
			string path = Path.Combine(directory, name);
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			File.WriteAllText(path, "");
			return path;
		}

		private static List<string> Names(LightmapBakeSettings s) { return s.Bakers.ConvertAll(b => b.Name); }

		[Fact]
		public void BakerListRoundTripsAndKeepsThePathForOlderBuilds()
		{
			LightmapBakeSettings s = ListSettings();
			s.AddBaker("/opt/stock/zdray");
			s.Active = s.AddBaker("/opt/fork/zdray").Name;
			Configuration cfg = Cfg("");
			s.WriteBakers(cfg);
			Assert.Equal("/opt/fork/zdray", cfg.ReadSetting("lightmapbaker.path", ""));

			LightmapBakeSettings back = ReadList(Cfg(cfg.OutputConfiguration()));
			Assert.Equal(new List<string> { "zdray", "zdray 2" }, Names(back));
			Assert.Equal(new List<string> { "/opt/stock/zdray", "/opt/fork/zdray" }, back.Bakers.ConvertAll(b => b.Path));
			Assert.Equal("zdray 2", back.Active);
			Assert.Equal("/opt/fork/zdray", back.BakerPath);
		}

		[Fact]
		public void BundledBakerIsNeverWrittenAsAPath()
		{
			string bundled = BakerFile("Baker/zdray");
			LightmapBakeSettings s = ListSettings(bundled);
			s.AddBaker("/opt/stock/zdray");
			Assert.Equal(bundled, s.BakerPath);
			// The configuration an older build left behind still names its baker
			Configuration cfg = Cfg("lightmapbaker { path = \"/opt/stock/zdray\"; }");
			s.WriteBakers(cfg);
			Assert.False(cfg.SettingExists("lightmapbaker.path"));
			Assert.Equal(LightmapBakeSettings.BUNDLED, cfg.ReadSetting("lightmapbaker.active", ""));

			LightmapBakeSettings back = ReadList(Cfg(cfg.OutputConfiguration()), bundled);
			Assert.Equal(new List<string> { "zdray" }, Names(back));
			Assert.Equal(LightmapBakeSettings.BUNDLED, back.Active);
			Assert.Equal(bundled, back.BakerPath);
			Assert.Equal(LightmapBakeSettings.BUNDLED_LABEL, back.ActiveLabel);
		}

		[Fact]
		public void RemovedBakersStayRemovedAfterARestart()
		{
			LightmapBakeSettings s = ListSettings();
			s.Active = s.AddBaker("/opt/a/zdray").Name;
			s.AddBaker("/opt/b/zdray");
			Configuration cfg = Cfg("");
			s.WriteBakers(cfg);

			// The same live configuration is written again at shutdown
			s.RemoveBaker("zdray");
			s.RemoveBaker("zdray 2");
			Assert.Equal(LightmapBakeSettings.BUNDLED, s.Active);
			s.WriteBakers(cfg);

			LightmapBakeSettings back = ReadList(Cfg(cfg.OutputConfiguration()));
			Assert.Equal(0, back.Bakers.Count);
			Assert.Equal(LightmapBakeSettings.BUNDLED, back.Active);
			Assert.Equal("No ZDRay executable is set.", back.BakerProblem());
		}

		[Fact]
		public void OlderConfigurationsMigrate()
		{
			LightmapBakeSettings one = ReadList(Cfg("lightmapbaker { path = \"C:\\\\Tools\\\\ZDRay.exe\"; samples = 8; }"));
			Assert.Equal(new List<string> { "ZDRay" }, Names(one));
			Assert.Equal("ZDRay", one.Active);
			Assert.Equal("C:\\Tools\\ZDRay.exe", one.BakerPath);

			foreach(string text in new[] { "", "lightmapbaker { path = \"\"; }", "lightmapbaker { samples = 8; }" })
			{
				LightmapBakeSettings none = ReadList(Cfg(text));
				Assert.Equal(0, none.Bakers.Count);
				Assert.Equal(LightmapBakeSettings.BUNDLED, none.Active);
			}
		}

		[Fact]
		public void APathSetOutsideTheListBecomesTheActiveEntry()
		{
			const string LIST = "active = \"fork\"; bakers { baker0 { name = \"fork\"; path = \"/opt/fork/zdray\"; } baker1 { name = \"stock\"; path = \"/opt/stock/zdray\"; } }";

			// An older build repointed its one path, or an older settings export was imported
			LightmapBakeSettings added = ReadList(Cfg("lightmapbaker { path = \"/opt/test/zdray-test\"; " + LIST + " }"));
			Assert.Equal(new List<string> { "fork", "stock", "zdray-test" }, Names(added));
			Assert.Equal("zdray-test", added.Active);

			LightmapBakeSettings known = ReadList(Cfg("lightmapbaker { path = \"/opt/stock/zdray\"; " + LIST + " }"));
			Assert.Equal(new List<string> { "fork", "stock" }, Names(known));
			Assert.Equal("stock", known.Active);

			LightmapBakeSettings same = ReadList(Cfg("lightmapbaker { path = \"/opt/fork/zdray\"; " + LIST + " }"));
			Assert.Equal("fork", same.Active);
		}

		[Fact]
		public void DamagedListEntriesAreSkipped()
		{
			LightmapBakeSettings s = ReadList(Cfg("lightmapbaker { active = \"gone\"; bakers { baker1 { name = \"b\"; path = \"/b\"; } baker0 { name = \"a\"; path = \"/a\"; } "
				+ "baker2 { name = \"a\"; path = \"/dup\"; } baker3 { name = \"bundled\"; path = \"/x\"; } baker4 { name = \"\"; path = \"/y\"; } baker5 { name = \"nopath\"; } other = 3; } }"));
			Assert.Equal(new List<string> { "a", "b" }, Names(s));
			Assert.Equal(LightmapBakeSettings.BUNDLED, s.Active);
		}

		[Fact]
		public void WithoutABundledBakerTheFirstExistingEntryRuns()
		{
			string real = BakerFile("real/zdray");
			LightmapBakeSettings s = ListSettings();
			Assert.Null(s.ResolvedName);
			Assert.Equal("none", s.ActiveLabel);
			s.AddBaker(Path.Combine(directory, "missing", "zdray"));
			Assert.Equal("", s.BakerPath);
			Assert.Equal("No ZDRay executable is set.", s.BakerProblem());

			s.AddBaker(real);
			Assert.Equal("zdray 2", s.ResolvedName);
			Assert.Equal(real, s.BakerPath);
			Assert.Null(s.BakerProblem());

			// A chosen entry is never swapped for another, even when its file is gone
			s.Active = "zdray";
			Assert.StartsWith("The ZDRay executable was not found", s.BakerProblem());

			// A bundled baker takes the bundled slot back
			string bundled = BakerFile("Baker/zdray");
			s.Active = LightmapBakeSettings.BUNDLED;
			s.BundledBaker = () => bundled;
			Assert.Equal(bundled, s.BakerPath);
		}

		[Fact]
		public void BakerNamesComeFromTheFileAndStayUnique()
		{
			LightmapBakeSettings s = ListSettings();
			Assert.Equal("zdray", s.AddBaker("C:\\Tools\\zdray.EXE").Name);
			Assert.Equal("zdray 2", s.AddBaker("/opt/zdray").Name);
			Assert.Equal("zdray", s.AddBaker("C:\\Tools\\zdray.EXE").Name);
			Assert.Equal("bundled 2", s.AddBaker("/opt/bundled").Name);
			Assert.Equal(3, s.Bakers.Count);
		}

		[Fact]
		public void ABakeCopyKeepsItsBakerWhenTheListChanges()
		{
			LightmapBakeSettings s = ListSettings();
			s.Active = s.AddBaker("/opt/fork/zdray").Name;
			LightmapBakeSettings job = s.With(LightmapBakeQuality.Quick(1024));
			s.Active = s.AddBaker("/opt/stock/zdray").Name;
			Assert.Equal("/opt/stock/zdray", s.BakerPath);
			Assert.Equal("/opt/fork/zdray", job.BakerPath);
			Assert.Equal("zdray 2", s.ActiveLabel);
			s.RemoveBaker("zdray");
			Assert.Equal("zdray", job.ActiveLabel);
		}

		[Fact]
		public void SettingThePathRepointsTheActiveEntryOrAddsOne()
		{
			string bundled = BakerFile("Baker/zdray");
			LightmapBakeSettings s = ListSettings(bundled);
			s.BakerPath = "/opt/fork/zdray";
			Assert.Equal("zdray", s.Active);
			s.AddBaker("/opt/stock/zdray");
			// Typed a character at a time: the entry keeps its place and takes the final file's name
			foreach(string typed in new[] { "/", "/opt/fork/z", "/opt/fork/zdray-new" }) s.BakerPath = typed;
			Assert.Equal(new List<string> { "zdray-new", "zdray 2" }, Names(s));
			Assert.Equal("zdray-new", s.Active);
			Assert.Equal("/opt/fork/zdray-new", s.BakerPath);

			// Clearing the path drops the entry instead of saving one that can't be read back
			s.BakerPath = "";
			Assert.Equal(new List<string> { "zdray 2" }, Names(s));
			Assert.Equal(bundled, s.BakerPath);
		}

		#endregion

		// ZDRay's stdout and stderr for a two-room bake, progress segments ending in '\r'
		private const string STDOUT =
			"----MAP01----\n   Removed 1 line with 0 length.\nThing lights: 3\n\n" +
			"------------- Building side surfaces -------------\n" +
			"Sides: 1 / 20\rSides: 5 / 20\rSides: 20 / 20\nSide surfaces: 10\n\n" +
			"------------- Building subsector surfaces -------------\n" +
			"Subsectors: 1 / 7\rSubsectors: 7 / 7\nLeaf surfaces: 17\nSurfaces total: 24\n\nBuilding level mesh...\n\n" +
			"Ray tracing in progress...\n0.0%\t0/10587\r50.0%\t5293/10587\r100.0%\t10587/10587\n\n" +
			"Ray tracing complete\n   1.686 seconds.\n\nTotal time: 1.686 seconds.\n";
		private const string STDERR = "   BSP:   0.0%\r   BSP: 100.0%\r";

		private static LightmapBakeProgress FeedUpTo(string marker)
		{
			var progress = new LightmapBakeProgress();
			progress.Feed(STDOUT.Substring(0, STDOUT.IndexOf(marker, StringComparison.Ordinal) + marker.Length), false);
			return progress;
		}

		[Fact]
		public void ProgressFollowsEachStage()
		{
			LightmapBakeProgress p = FeedUpTo("Sides: 5 / 20\r");
			Assert.Equal("Building side surfaces", p.Stage);
			Assert.Equal(0.25, p.Fraction);

			p = FeedUpTo("Subsectors: 7 / 7\n");
			Assert.Equal("Building subsector surfaces", p.Stage);
			Assert.Equal(1.0, p.Fraction);

			p = FeedUpTo("5293/10587\r");
			Assert.Equal("Ray tracing", p.Stage);
			Assert.True(Math.Abs(p.Fraction - 0.5) < 0.001, p.Fraction.ToString());

			p = FeedUpTo("Ray tracing complete\n");
			Assert.Equal("Writing output", p.Stage);
			Assert.Equal(-1.0, p.Fraction);

			p = new LightmapBakeProgress();
			p.Feed(STDERR, true);
			Assert.Equal("Building nodes", p.Stage);
			Assert.Equal(1.0, p.Fraction);
		}

		[Fact]
		public void ChunkBoundariesDoNotChangeTheResult()
		{
			var whole = new LightmapBakeProgress();
			whole.Feed(STDOUT, false);
			whole.End();

			for(int size = 1; size <= 13; size++)
			{
				var chunked = new LightmapBakeProgress();
				for(int i = 0; i < STDOUT.Length; i += size)
				{
					chunked.Feed(STDOUT.Substring(i, Math.Min(size, STDOUT.Length - i)), false);
					// Interleaved stderr must not split a stdout segment
					if(i == 40) chunked.Feed("   BSP:  5.0%\r", true);
				}
				chunked.End();
				Assert.Equal(string.Join("|", whole.Lines), string.Join("|", chunked.Lines));
			}

			// Every line is kept, and progress segments never appear in them
			Assert.Equal("----MAP01----", whole.Lines.First());
			Assert.Equal("Total time: 1.686 seconds.", whole.LastLine);
			Assert.Contains("Leaf surfaces: 17", whole.Lines);
			Assert.False(whole.Lines.Any(l => l.StartsWith("Sides:") || l.Contains("%")));
		}

		[Fact]
		public void LogKeepsTheNewestLinesAndCountsTheRest()
		{
			var p = new LightmapBakeProgress();
			int total = LightmapBakeProgress.MAX_LINES + 3;
			for(int i = 0; i < total; i++) p.Feed("line " + i + "\n", false);

			Assert.Equal(total, p.LineCount);
			Assert.Equal(3, p.DroppedLines);
			string[] lines = p.Lines;
			Assert.Equal(LightmapBakeProgress.MAX_LINES + 1, lines.Length);
			Assert.Contains("3 earlier lines", lines[0]);
			Assert.Equal("line 3", lines[1]);
			Assert.Equal("line " + (total - 1), p.LastLine);

			// New lines since a count; null once some of them are gone
			Assert.Equal(new[] { "line " + (total - 1) }, p.LinesFrom(total - 1, out int end));
			Assert.Equal(total, end);
			Assert.Empty(p.LinesFrom(total, out end));
			Assert.Null(p.LinesFrom(2, out end));
		}

		[Fact]
		public void BakeFailureGivesTheBakersReason()
		{
			const string LIMIT = "The LIGHTMAP lump would reach 2 GB, the most UZDoom can read.";
			Assert.Equal("the baker exited with code 20: The LIGHTMAP lump would reach 2 GB, the most UZDoom can read",
				MapManager.BakeFailure(20, LIMIT));
			Assert.Equal("the baker wrote no output file: Try `zdray --help' for more information",
				MapManager.BakeFailure(0, "Try `zdray --help' for more information."));
			Assert.Equal("the baker exited with code 3", MapManager.BakeFailure(3, null));
			Assert.Equal("the baker wrote no output file", MapManager.BakeFailure(0, ""));
		}

		[Fact]
		public void TheEmissiveTableGoesOnlyToABakerThatReadsIt()
		{
			LightmapBakerFeatures fork = LightmapBakerFeatures.Parse("zdray-features 1\nemissive-table\n");
			Assert.True(LightmapBakeCompat.PassesEmissive(fork, "flat NUKAGE1 ..."));
			Assert.False(LightmapBakeCompat.PassesEmissive(fork, null));
			// Stock ZDRay stops on the unknown option and writes no output
			Assert.False(LightmapBakeCompat.PassesEmissive(LightmapBakerFeatures.None, "flat NUKAGE1 ..."));
			Assert.False(LightmapBakeCompat.PassesEmissive(LightmapBakerFeatures.Parse("zdray-features 1\nbounce\n"), "flat NUKAGE1 ..."));
		}

		[Fact]
		public void AnEditorNoteInTheLogIsNeverTheBakersFailureReason()
		{
			var p = new LightmapBakeProgress();
			p.Note("This baker ignores on this map: sky light.");
			Assert.Null(p.LastLine);
			Assert.Equal(new[] { "This baker ignores on this map: sky light." }, p.Lines);
			Assert.Equal(1, p.LineCount);
			p.Feed("Try `zdray --help' for more information.\n", false);
			Assert.Equal("Try `zdray --help' for more information.", p.LastLine);
			Assert.Equal(2, p.Lines.Length);
		}

		[Fact]
		public void ListLinesNameTheBuildOnceItHasAnswered()
		{
			const string FORK = "zdray-features 1\nbounce\nao\nskylight\n";
			LightmapBakerFeatures dev = LightmapBakerFeatures.Parse(FORK + "version dev\n"), release = LightmapBakerFeatures.Parse(FORK + "version fork.57\n");
			Assert.Null(LightmapBakerFeatures.Parse(FORK).Version);
			Assert.Equal("fork.57", release.Version);
			Assert.True(release.Has("skylight") && !release.Has("version") && !release.Has("fork.57"));

			Assert.Equal("my build", LightmapBakeSettings.ChoiceLabel("my build", true, null));
			Assert.Equal("my build (not found)", LightmapBakeSettings.ChoiceLabel("my build", false, release));
			Assert.Equal("zdray-upstream (stock ZDRay)", LightmapBakeSettings.ChoiceLabel("zdray-upstream", true, LightmapBakerFeatures.None));
			// A build that timed out is not called stock
			Assert.Equal("slow (did not answer)", LightmapBakeSettings.ChoiceLabel("slow", true, LightmapBakerFeatures.Unanswered));
			Assert.True(LightmapBakerFeatures.Unanswered.IsEmpty);
			Assert.Equal("my build (fork, 3 features)", LightmapBakeSettings.ChoiceLabel("my build", true, LightmapBakerFeatures.Parse(FORK)));
			Assert.Equal("my build (fork, 3 features)", LightmapBakeSettings.ChoiceLabel("my build", true, dev));
			Assert.Equal("one (fork, 1 feature)", LightmapBakeSettings.ChoiceLabel("one", true, LightmapBakerFeatures.Parse("zdray-features 1\nao\n")));
			Assert.Equal(LightmapBakeSettings.BUNDLED_LABEL + " (fork.57)", LightmapBakeSettings.ChoiceLabel(LightmapBakeSettings.BUNDLED, true, release));
		}

		[Fact]
		public void TheListStartsWithTheBundledBakerWhenThisBuildHasOne()
		{
			LightmapBakeSettings s = ListSettings();
			s.AddBaker("/opt/stock/zdray");
			Assert.Equal(new List<string> { "zdray" }, s.Choices().ConvertAll(c => c.Name));

			string bundled = BakerFile("Baker/zdray");
			s.BundledBaker = () => bundled;
			Assert.Equal(new List<string> { LightmapBakeSettings.BUNDLED, "zdray" }, s.Choices().ConvertAll(c => c.Name));
			Assert.Equal(bundled, s.Choices()[0].Path);
			Assert.Equal(1, s.Bakers.Count);
		}

		[Fact]
		public void UnterminatedLastLineIsKeptAtEnd()
		{
			var p = new LightmapBakeProgress();
			p.Feed("Could not open input file", false);
			Assert.Empty(p.Lines);
			Assert.Null(p.LastLine);
			p.End();
			Assert.Equal(new[] { "Could not open input file" }, p.Lines);
		}

		#endregion

		#region Fingerprint and thing swap

		private const string GEOMETRY =
			"namespace = \"zdoom\";\n" +
			"vertex // 0\n{\nx = 0.0;\ny = 0.0;\n}\n" +
			"vertex // 1\n{\nx = 64.0;\ny = 0.0;\nuser_v = 3;\n}\n" +
			"linedef // 0\n{\nv1 = 0;\nv2 = 1;\nsidefront = 0;\n}\n" +
			"sidedef // 0\n{\nsector = 0;\n}\n" +
			"sector // 0\n{\ntexturefloor = \"FLAT\";\ntextureceiling = \"CEIL\";\nheightceiling = 128;\n}\n";

		private static string Thing(int type, double x, string extra = "")
		{
			return "thing\n{\nx = " + x.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + ";\ny = 32.0;\ntype = " + type + ";\n" + extra + "}\n";
		}

		private static string[] Lines(string text) { return BakedTextmap.Lines(text); }

		private static string Fingerprint(string textmap) { return BakeFingerprint.Compute(Lines(textmap)); }

		[Fact]
		public void FingerprintIgnoresThingsTheBakerDoesNotRead()
		{
			string lights = Thing(9876, 32) + Thing(9881, 64, "angle = 90;\n");
			string baseline = Fingerprint(GEOMETRY + Thing(1, 16) + Thing(9876, 32) + Thing(3004, 40) + Thing(9881, 64, "angle = 90;\n") + Thing(2011, 80) + Thing(32000, 48));
			Assert.NotNull(baseline);

			// A monster, an item, player 1 start and the 3D-mode camera moved, added or removed
			Assert.Equal(baseline, Fingerprint(GEOMETRY + lights));
			Assert.Equal(baseline, Fingerprint(GEOMETRY + Thing(1, 24) + Thing(9876, 32) + Thing(3004, 8) + Thing(9881, 64, "angle = 90;\n") + Thing(2011, 0) + Thing(32000, 96)));
			Assert.Equal(baseline, Fingerprint(GEOMETRY + Thing(3004, 0) + Thing(2011, 0) + lights + Thing(1, 8) + Thing(32000, 8) + Thing(3004, 99)));
			// The monster between the two lights deleted
			Assert.Equal(baseline, Fingerprint(GEOMETRY + Thing(1, 16) + Thing(9876, 32) + Thing(9881, 64, "angle = 90;\n") + Thing(2011, 80) + Thing(32000, 48)));
			// Index comments changed
			Assert.Equal(baseline, Fingerprint(GEOMETRY.Replace("// 1", "// 7") + lights));

			// A vertex, a custom field, the lights' order
			Assert.NotEqual(baseline, Fingerprint(GEOMETRY.Replace("x = 64.0;", "x = 65.0;") + lights));
			Assert.NotEqual(baseline, Fingerprint(GEOMETRY.Replace("user_v = 3;", "user_v = 4;") + lights));
			Assert.NotEqual(baseline, Fingerprint(GEOMETRY + Thing(9881, 64, "angle = 90;\n") + Thing(9876, 32)));

			Assert.Null(Fingerprint("vertex { x = bogus; }"));
		}

		[Theory]
		[InlineData(9875)]
		[InlineData(9876)]
		[InlineData(9881)]
		[InlineData(9890)]
		[InlineData(9300)]
		[InlineData(3000)]
		[InlineData(1504)]
		[InlineData(9500)]
		public void FingerprintTracksEveryBakerThing(int type)
		{
			Assert.True(BakeFingerprint.BAKER_THING_TYPES.Contains(type));
			string others = Thing(3004, 40) + Thing(9876, 200);
			string baseline = Fingerprint(GEOMETRY + Thing(type, 16, "angle = 0;\narg0 = 1;\n") + others);
			Assert.NotNull(baseline);

			// Moved, a field changed, removed, added again
			Assert.NotEqual(baseline, Fingerprint(GEOMETRY + Thing(type, 17, "angle = 0;\narg0 = 1;\n") + others));
			Assert.NotEqual(baseline, Fingerprint(GEOMETRY + Thing(type, 16, "angle = 0;\narg0 = 2;\n") + others));
			Assert.NotEqual(baseline, Fingerprint(GEOMETRY + Thing(type, 16, "angle = 45;\narg0 = 1;\n") + others));
			Assert.NotEqual(baseline, Fingerprint(GEOMETRY + others));
			Assert.NotEqual(baseline, Fingerprint(GEOMETRY + Thing(type, 16, "angle = 0;\narg0 = 1;\n") + others + Thing(type, 96)));

			// Retyped from a monster, or to one
			Assert.NotEqual(Fingerprint(GEOMETRY + Thing(3004, 16) + others), Fingerprint(GEOMETRY + Thing(type, 16) + others));
			Assert.NotEqual(baseline, Fingerprint(GEOMETRY + Thing(3004, 16, "angle = 0;\narg0 = 1;\n") + others));
		}

		[Fact]
		public void FingerprintTracksHexenPolySpawnsOnlyWithAnAnchor()
		{
			foreach(int spawn in new[] { 3001, 3002 })
			{
				Assert.True(BakeFingerprint.HEXEN_POLY_SPAWN_TYPES.Contains(spawn));
				Assert.False(BakeFingerprint.BAKER_THING_TYPES.Contains(spawn));

				// No anchor: Doom's Imp and Demon, moved, removed or added
				string doom = Fingerprint(GEOMETRY + Thing(9876, 32) + Thing(spawn, 16, "angle = 1;\n"));
				Assert.Equal(doom, Fingerprint(GEOMETRY + Thing(9876, 32) + Thing(spawn, 80, "angle = 1;\n")));
				Assert.Equal(doom, Fingerprint(GEOMETRY + Thing(9876, 32)));

				// With an anchor: polyobject spawn spots
				string anchor = Thing(3000, 48, "angle = 1;\n");
				string hexen = Fingerprint(GEOMETRY + Thing(9876, 32) + Thing(spawn, 16, "angle = 1;\n") + anchor);
				Assert.NotEqual(hexen, Fingerprint(GEOMETRY + Thing(9876, 32) + Thing(spawn, 80, "angle = 1;\n") + anchor));
				Assert.NotEqual(hexen, Fingerprint(GEOMETRY + Thing(9876, 32) + Thing(spawn, 16, "angle = 2;\n") + anchor));
				Assert.NotEqual(hexen, Fingerprint(GEOMETRY + Thing(9876, 32) + anchor));

				// The first anchor added
				Assert.NotEqual(doom, hexen);
			}
		}

		private static UniversalParser Parse(string text)
		{
			var parser = new UniversalParser();
			Assert.True(parser.InputConfiguration(Lines(text)), parser.ErrorDescription);
			return parser;
		}

		private static string Entry(UniversalEntry e)
		{
			var single = new UniversalParser();
			single.Root.Add(e);
			return single.OutputConfiguration();
		}

		[Fact]
		public void ThingSwapKeepsTheBakedGeometryAndTakesTheCurrentThings()
		{
			// The baker renumbered: vertices swapped, a zero-length line and an unused sector gone, things after sectors
			string baked =
				"namespace = \"zdoom\";\n" +
				"vertex\n{\nx = 64.0;\ny = 0.0;\nuser_v = 3;\n}\nvertex\n{\nx = 0.0;\ny = 0.0;\n}\n" +
				"linedef\n{\nv1 = 1;\nv2 = 0;\nsidefront = 0;\n}\nsidedef\n{\nsector = 0;\n}\n" +
				"sector\n{\ntexturefloor = \"FLAT\";\ntextureceiling = \"CEIL\";\n}\n" +
				Thing(1, 16) + Thing(9876, 32) + Thing(3004, 0) +
				"customblock\n{\nfoo = 1;\n}\n";
			// Since the bake: the start moved, the monster removed, a thing with a custom field added, order changed
			string current = GEOMETRY + Thing(9876, 32) + Thing(2001, 8, "user_t = \"x\";\n") + Thing(1, 40);

			string swapped = BakedTextmap.ReplaceThings(Lines(baked), Lines(current));
			Assert.NotNull(swapped);

			List<UniversalEntry> result = Parse(swapped).Root;
			List<UniversalEntry> bakedentries = Parse(baked).Root;
			List<UniversalEntry> currentthings = Parse(current).Root.Where(BakeFingerprint.IsThing).ToList();

			string[] expected = bakedentries.Where(e => !BakeFingerprint.IsThing(e)).Select(Entry).ToArray();
			Assert.Equal(expected, result.Where(e => !BakeFingerprint.IsThing(e)).Select(Entry).ToArray());
			Assert.Equal(currentthings.Select(Entry).ToArray(), result.Where(BakeFingerprint.IsThing).Select(Entry).ToArray());

			// The things sit where the baked ones started: after the sector, before the unknown block
			string[] keys = result.Select(e => e.Key).ToArray();
			Assert.Equal(new[] { "namespace", "vertex", "vertex", "linedef", "sidedef", "sector", "thing", "thing", "thing", "customblock" }, keys);

			// A bake with no things gets the current ones at the end
			string nothings = BakedTextmap.ReplaceThings(Lines(GEOMETRY), Lines(current));
			Assert.Equal(3, Parse(nothings).Root.Count(BakeFingerprint.IsThing));
			Assert.True(BakeFingerprint.IsThing(Parse(nothings).Root.Last()));

			Assert.Null(BakedTextmap.ReplaceThings(Lines("vertex { x = bogus; }"), Lines(current)));
		}

		#endregion

		#region Output validation

		private WAD CreateWad(string[] names, Func<string, byte[]> data)
		{
			var wad = new WAD(Path.Combine(directory, Guid.NewGuid().ToString("N") + ".wad"));
			for(int i = 0; i < names.Length; i++)
			{
				byte[] bytes = data(names[i]);
				Lump lump = wad.Insert(names[i], i, bytes.Length);
				lump.Stream.Write(bytes, 0, bytes.Length);
			}
			return wad;
		}

		[Fact]
		public void LightmapShaIsTheLumpBytesAlone()
		{
			// 4095 bytes: a 4096-byte read of the lump stream returns one byte of whatever follows
			byte[] lightmap = new byte[4095];
			new Random(4095).NextBytes(lightmap);
			string expected;
			using(var sha = System.Security.Cryptography.SHA256.Create())
				expected = BitConverter.ToString(sha.ComputeHash(lightmap)).Replace("-", "").ToLowerInvariant();

			string[] names = { "MAP01", "TEXTMAP", "LIGHTMAP", "ENDMAP", "XTRA" };
			foreach(byte next in new byte[] { 0x00, 0xff })
				using(WAD wad = CreateWad(names, n => n == "LIGHTMAP" ? lightmap : n == "XTRA" ? new[] { next, next } : n == "ENDMAP" ? new byte[0] : Ascii("x")))
					Assert.Equal(expected, MapManager.LightmapLumpSha(wad, "MAP01"));

			using(WAD wad = CreateWad(new[] { "MAP01", "TEXTMAP", "ENDMAP" }, n => Ascii("x")))
				Assert.Null(MapManager.LightmapLumpSha(wad, "MAP01"));
		}

		private static byte[] GoodLightmap()
		{
			return LightmapRetentionTests.Zlib(LightmapRetentionTests.Header(0, 16, 1, 1, 4, 0, 1), 20 + 4 * 8 + 16 * 16 * 6);
		}

		private string Validate(string nodesmagic, byte[] lightmap, params string[] names)
		{
			using(WAD wad = CreateWad(names, n => n == "ZNODES" ? Encoding.ASCII.GetBytes(nodesmagic + "rest")
				: n == "LIGHTMAP" ? lightmap : n == "TEXTMAP" ? new byte[] { 0x20 } : new byte[0]))
			{
				LightmapLump header;
				return MapManager.ValidateBakeOutput(wad, "MAP01", out header);
			}
		}

		[Fact]
		public void BakeOutputNeedsTextmapGlNodesAndALitLightmap()
		{
			string[] full = { "MAP01", "TEXTMAP", "ZNODES", "LIGHTMAP", "ENDMAP" };
			Assert.Null(Validate("XGLN", GoodLightmap(), full));
			Assert.Null(Validate("ZGL3", GoodLightmap(), full));

			Assert.Equal("the output ZNODES are not GL nodes", Validate("XNOD", GoodLightmap(), full));
			Assert.Equal("the output map has no LIGHTMAP", Validate("XGLN", GoodLightmap(), "MAP01", "TEXTMAP", "ZNODES", "ENDMAP"));
			Assert.Equal("the output map has no LIGHTMAP", Validate("XGLN", GoodLightmap(), "MAP01", "TEXTMAP", "ZNODES", "ENDMAP", "LIGHTMAP"));
			Assert.Equal("the output map has no ZNODES", Validate("XGLN", GoodLightmap(), "MAP01", "TEXTMAP", "LIGHTMAP", "ENDMAP"));
			Assert.Equal("the output map has no TEXTMAP", Validate("XGLN", GoodLightmap(), "MAP01", "ZNODES", "LIGHTMAP", "ENDMAP"));
			Assert.Equal("the output has no map MAP01", Validate("XGLN", GoodLightmap(), "MAP02", "TEXTMAP", "ZNODES", "LIGHTMAP", "ENDMAP"));

			byte[] unlit = LightmapRetentionTests.Zlib(LightmapRetentionTests.Header(0, 16, 1, 0, 0, 0, 1), 16 * 16 * 6);
			Assert.StartsWith("the bake lit no surfaces", Validate("XGLN", unlit, full));
			byte[] truncated = LightmapRetentionTests.Zlib(LightmapRetentionTests.Header(0, 16, 1, 1, 4, 0, 1), 10);
			Assert.StartsWith("the output LIGHTMAP is unreadable: truncated", Validate("XGLN", truncated, full));
		}

		#endregion

		#region Applying a bake

		private static byte[] Bytes(Lump lump)
		{
			lump.Stream.Seek(0, SeekOrigin.Begin);
			return lump.Stream.ReadAllBytes();
		}

		[Fact]
		public void BakeReplacesEveryNodebuildLumpAndKeepsTheRest()
		{
			Dictionary<string, MapLumpInfo> lumps = LightmapRetentionTests.MapLumps("UZDoom_DoomUDMF.cfg");
			byte[] lightmap = GoodLightmap();
			using(WAD temp = CreateWad(new[] { "TEMPMAP", "TEXTMAP", "BEHAVIOR", "ZNODES", "BLOCKMAP", "REJECT", "LIGHTMAP", "ENDMAP" }, n => Encoding.ASCII.GetBytes("old " + n)))
			using(WAD baked = CreateWad(new[] { "MAP01", "TEXTMAP", "ZNODES", "LIGHTMAP", "ENDMAP" }, n => n == "LIGHTMAP" ? lightmap : Encoding.ASCII.GetBytes("baked " + n)))
			{
				byte[] textmap = Encoding.ASCII.GetBytes("swapped");
				Assert.True(MapManager.CopyBakeLumps(temp, "TEMPMAP", baked, "MAP01", lumps, textmap));

				Assert.Equal(new[] { "TEMPMAP", "TEXTMAP", "ZNODES", "LIGHTMAP", "BEHAVIOR", "ENDMAP" }, temp.Lumps.Select(l => l.Name).ToArray());
				Assert.Equal(textmap, Bytes(temp.Lumps[1]));
				Assert.Equal(Encoding.ASCII.GetBytes("baked ZNODES"), Bytes(temp.Lumps[2]));
				Assert.Equal(lightmap, Bytes(temp.Lumps[3]));
				Assert.Equal(Encoding.ASCII.GetBytes("old BEHAVIOR"), Bytes(temp.Lumps[4]));
				Assert.Equal(3, MapManager.FindLightmapIndex(temp, "TEMPMAP"));
			}
		}

		[Fact]
		public void BakeWithoutATextmapChangesNothing()
		{
			Dictionary<string, MapLumpInfo> lumps = LightmapRetentionTests.MapLumps("UZDoom_DoomUDMF.cfg");
			string[] names = { "TEMPMAP", "TEXTMAP", "ZNODES", "ENDMAP" };
			using(WAD temp = CreateWad(names, n => Encoding.ASCII.GetBytes("old " + n)))
			using(WAD baked = CreateWad(new[] { "MAP01", "ZNODES", "LIGHTMAP", "ENDMAP" }, n => Encoding.ASCII.GetBytes("baked " + n)))
			{
				Assert.False(MapManager.CopyBakeLumps(temp, "TEMPMAP", baked, "MAP01", lumps, new byte[] { 1 }));
				Assert.False(MapManager.CopyBakeLumps(temp, "TEMPMAP", baked, "MAP02", lumps, new byte[] { 1 }));
				Assert.Equal(names, temp.Lumps.Select(l => l.Name).ToArray());
				Assert.Equal(Encoding.ASCII.GetBytes("old TEXTMAP"), Bytes(temp.Lumps[1]));
			}
		}

		[Fact]
		public void UnchangedSaveIsReroutedOnlyToBringBackAMatchingBake()
		{
			foreach(SavePurpose purpose in Enum.GetValues(typeof(SavePurpose)))
			{
				bool expected = (purpose != SavePurpose.Autosave);
				Assert.Equal(expected, MapManager.ShouldRerouteToBake(purpose, true, false, false));
				Assert.False(MapManager.ShouldRerouteToBake(purpose, false, false, false));
				Assert.False(MapManager.ShouldRerouteToBake(purpose, true, true, false));
				Assert.False(MapManager.ShouldRerouteToBake(purpose, true, false, true));
			}
		}

		[Fact]
		public void MissLogShowsTheStartOfBothFingerprints()
		{
			Assert.Equal("0123456789AB", MapManager.ShortFingerprint("0123456789ABCDEF"));
			Assert.Equal("ABC", MapManager.ShortFingerprint("ABC"));
			Assert.Equal("unparsed", MapManager.ShortFingerprint(null));
		}

		#endregion

		#region Seeding from the opened map

		private static byte[] Ascii(string text) { return Encoding.ASCII.GetBytes(text); }

		private string SeedPath() { return Path.Combine(directory, Guid.NewGuid().ToString("N") + ".wad"); }

		[Theory]
		[InlineData(true, false, true, true)]
		[InlineData(true, true, true, false)]
		[InlineData(true, false, false, false)]
		[InlineData(true, true, false, false)]
		[InlineData(false, false, true, false)]
		[InlineData(false, true, true, false)]
		[InlineData(false, false, false, false)]
		[InlineData(false, true, false, false)]
		public void OnlyAnOpenedUdmfMapWithALightmapIsSeeded(bool udmf, bool maprestored, bool haslightmap, bool expected)
		{
			Assert.Equal(expected, MapManager.ShouldSeedLightmapBake(udmf, maprestored, haslightmap));
		}

		[Fact]
		public void SeedHoldsTheOpenedNodebuildLumpsAsABakeOutput()
		{
			Dictionary<string, MapLumpInfo> lumps = LightmapRetentionTests.MapLumps("UZDoom_DoomUDMF.cfg");
			byte[] lightmap = GoodLightmap();
			Func<string, byte[]> data = n => n == "ZNODES" ? Ascii("XGLNopened") : n == "LIGHTMAP" ? lightmap : Ascii("opened " + n);
			string[] names = { "TEMPMAP", "TEXTMAP", "BEHAVIOR", "ZNODES", "BLOCKMAP", "LIGHTMAP", "ENDMAP" };
			using(WAD temp = CreateWad(names, data))
			{
				string path = SeedPath();
				LightmapLump header;
				Assert.Null(MapManager.WriteSeedWad(temp, "TEMPMAP", path, lumps, out header));
				Assert.NotNull(header);
				Assert.Equal(1u, header.SurfaceCount);
				Assert.Equal(names, temp.Lumps.Select(l => l.Name).ToArray());

				// A stray BLOCKMAP goes too: a hit writes what the unchanged branch would
				using(WAD seed = new WAD(path, true))
				{
					Assert.Equal(new[] { "MAP01", "TEXTMAP", "ZNODES", "BLOCKMAP", "LIGHTMAP", "ENDMAP" }, seed.Lumps.Select(l => l.Name).ToArray());
					for(int i = 1; i < 5; i++) Assert.Equal(data(seed.Lumps[i].Name), Bytes(seed.Lumps[i]));
					Assert.Equal(0, seed.Lumps[0].Length);
					Assert.Equal(0, seed.Lumps[5].Length);
				}
			}
		}

		private string Seed(string nodesmagic, byte[] lightmap, string path, params string[] names)
		{
			Dictionary<string, MapLumpInfo> lumps = LightmapRetentionTests.MapLumps("UZDoom_DoomUDMF.cfg");
			using(WAD temp = CreateWad(names, n => n == "ZNODES" ? Ascii(nodesmagic + "rest") : n == "LIGHTMAP" ? lightmap : Ascii("opened " + n)))
			{
				LightmapLump header;
				string error = MapManager.WriteSeedWad(temp, "TEMPMAP", path, lumps, out header);
				if(error != null) Assert.Null(header);
				return error;
			}
		}

		[Fact]
		public void SeedIsRefusedAndRemovedWhenTheOpenedLumpsDoNotValidate()
		{
			string[] full = { "TEMPMAP", "TEXTMAP", "ZNODES", "LIGHTMAP", "ENDMAP" };
			byte[] unlit = LightmapRetentionTests.Zlib(LightmapRetentionTests.Header(0, 16, 1, 0, 0, 0, 1), 16 * 16 * 6);
			byte[] truncated = LightmapRetentionTests.Zlib(LightmapRetentionTests.Header(0, 16, 1, 1, 4, 0, 1), 10);
			var cases = new List<Tuple<string, Func<string, string>>>
			{
				Tuple.Create("the output map has no LIGHTMAP", (Func<string, string>)(p => Seed("XGLN", GoodLightmap(), p, "TEMPMAP", "TEXTMAP", "ZNODES", "ENDMAP"))),
				Tuple.Create("the output map has no ZNODES", (Func<string, string>)(p => Seed("XGLN", GoodLightmap(), p, "TEMPMAP", "TEXTMAP", "LIGHTMAP", "ENDMAP"))),
				Tuple.Create("the output ZNODES are not GL nodes", (Func<string, string>)(p => Seed("XNOD", GoodLightmap(), p, full))),
				Tuple.Create("the output LIGHTMAP is unreadable: truncated", (Func<string, string>)(p => Seed("XGLN", truncated, p, full))),
				Tuple.Create("the bake lit no surfaces", (Func<string, string>)(p => Seed("XGLN", unlit, p, full))),
				Tuple.Create("the map has no TEMPMAP", (Func<string, string>)(p => Seed("XGLN", GoodLightmap(), p, "MAP01", "TEXTMAP", "ZNODES", "LIGHTMAP", "ENDMAP"))),
			};
			foreach(Tuple<string, Func<string, string>> c in cases)
			{
				string path = SeedPath();
				string error = c.Item2(path);
				Assert.NotNull(error);
				Assert.StartsWith(c.Item1, error);
				Assert.False(File.Exists(path), c.Item1);
			}
			Assert.Null(Seed("XGLN", GoodLightmap(), SeedPath(), full));
		}

		[Fact]
		public void SeededBakeBringsBackTheOpenedLumpsAfterTheMapIsRewritten()
		{
			Dictionary<string, MapLumpInfo> lumps = LightmapRetentionTests.MapLumps("UZDoom_DoomUDMF.cfg");
			string opened = GEOMETRY + Thing(1, 16) + Thing(9876, 32);
			byte[] znodes = Ascii("XGLNopened nodes");
			byte[] lightmap = GoodLightmap();
			Func<string, byte[]> data = n => n == "TEXTMAP" ? UniversalStreamReader.ENCODING.GetBytes(opened)
				: n == "ZNODES" ? znodes : n == "LIGHTMAP" ? lightmap : Ascii("opened " + n);
			using(WAD temp = CreateWad(new[] { "TEMPMAP", "TEXTMAP", "BEHAVIOR", "ZNODES", "LIGHTMAP", "ENDMAP" }, data))
			{
				string path = SeedPath();
				LightmapLump header;
				Assert.Null(MapManager.WriteSeedWad(temp, "TEMPMAP", path, lumps, out header));

				// The save rewrites the TEXTMAP (same map, other formatting), dropping the LIGHTMAP; a nodes rebuild replaced ZNODES
				string rewritten = Parse(opened).OutputConfiguration();
				Assert.NotEqual(opened, rewritten);
				Assert.Equal(Fingerprint(opened), Fingerprint(rewritten));
				ReplaceLump(temp, "TEXTMAP", UniversalStreamReader.ENCODING.GetBytes(rewritten));
				ReplaceLump(temp, "ZNODES", Ascii("XGLNrebuilt"));
				Assert.NotNull(MapManager.RemoveStaleLightmap(temp, "TEMPMAP"));

				using(WAD seed = new WAD(path, true))
				{
					string swapped = BakedTextmap.ReplaceThings(BakedTextmap.ReadLines(seed.Lumps[seed.FindLumpIndex("TEXTMAP")]), Lines(rewritten));
					Assert.NotNull(swapped);
					Assert.True(MapManager.CopyBakeLumps(temp, "TEMPMAP", seed, "MAP01", lumps, UniversalStreamReader.ENCODING.GetBytes(swapped)));
				}

				Assert.Equal(new[] { "TEMPMAP", "TEXTMAP", "ZNODES", "LIGHTMAP", "BEHAVIOR", "ENDMAP" }, temp.Lumps.Select(l => l.Name).ToArray());
				Assert.Equal(znodes, Bytes(temp.Lumps[2]));
				Assert.Equal(lightmap, Bytes(temp.Lumps[3]));
				Assert.Equal(Ascii("opened BEHAVIOR"), Bytes(temp.Lumps[4]));
				string result = UniversalStreamReader.ENCODING.GetString(Bytes(temp.Lumps[1]));
				Assert.Equal(Parse(opened).Root.Select(Entry).ToArray(), Parse(result).Root.Select(Entry).ToArray());
			}
		}

		private static void ReplaceLump(WAD wad, string name, byte[] data)
		{
			int index = wad.FindLumpIndex(name);
			wad.RemoveAt(index);
			Lump lump = wad.Insert(name, index, data.Length);
			lump.Stream.Seek(0, SeekOrigin.Begin);
			lump.Stream.Write(data, 0, data.Length);
		}

		#endregion

		#region Test launch

		[Theory]
		[InlineData("-file x.wad", true, "-enablelightmaps", "-file x.wad -enablelightmaps")]
		[InlineData("-file x.wad", false, "-enablelightmaps", "-file x.wad")]
		[InlineData("-file x.wad", true, "", "-file x.wad")]
		[InlineData("-file x.wad -enablelightmaps", true, "-enablelightmaps", "-file x.wad -enablelightmaps")]
		[InlineData("-file x-enablelightmaps.wad", true, "-enablelightmaps", "-file x-enablelightmaps.wad -enablelightmaps")]
		[InlineData("", true, "-enablelightmaps", "-enablelightmaps")]
		public void TestLaunchAddsTheLightmapParameterOnce(string args, bool haslightmap, string parameter, string expected)
		{
			Assert.Equal(expected, Launcher.AddLightmapParameter(args, haslightmap, parameter));
		}

		// Every input combination: a lightmap that was written needs nothing; a stale episode asks (or,
		// opted in, auto-bakes) once, and after that, including after a failed auto-bake, only warns
		[Fact]
		public void TestAsksOrAutoBakesOncePerStaleBakeThenWarns()
		{
			List<string> wrong = new List<string>();
			foreach(bool savedwithlightmap in new[] { false, true })
			foreach(bool stale in new[] { false, true })
			foreach(bool asked in new[] { false, true })
			foreach(bool autobake in new[] { false, true })
			{
				Launcher.StaleLightmapAction expected;
				if(savedwithlightmap || !stale) expected = Launcher.StaleLightmapAction.None;
				else if(asked) expected = Launcher.StaleLightmapAction.Warn;
				else expected = (autobake ? Launcher.StaleLightmapAction.Rebake : Launcher.StaleLightmapAction.Ask);
				Launcher.StaleLightmapAction got = Launcher.StaleLightmapNotice(savedwithlightmap, stale, asked, autobake);
				if(got != expected) wrong.Add(string.Format("saved={0} stale={1} asked={2} autobake={3}: {4}, expected {5}", savedwithlightmap, stale, asked, autobake, got, expected));
			}
			Assert.Empty(wrong);
		}

		// Below the target is fewer rays or a coarser scale, never the texture size alone; unknown
		// quality, no stored target or a save without the lightmap is never below
		[Fact]
		public void OnlyASavedCoarserBakeIsBelowTheMapsQuality()
		{
			LightmapBakeQuality final = LightmapBakeQuality.FromPreset(LightmapQualityPreset.Final, 1024);
			LightmapBakeQuality quick = LightmapBakeQuality.Quick(1024);
			Assert.True(MapManager.LightmapBelowTarget(true, quick, final));
			Assert.False(MapManager.LightmapBelowTarget(false, quick, final));
			Assert.False(MapManager.LightmapBelowTarget(true, final, final));
			Assert.False(MapManager.LightmapBelowTarget(true, LightmapBakeQuality.FromPreset(LightmapQualityPreset.Final, 256), final));
			Assert.False(MapManager.LightmapBelowTarget(true, final, quick));
			Assert.False(MapManager.LightmapBelowTarget(true, null, final));
			Assert.False(MapManager.LightmapBelowTarget(true, quick, null));
		}

		// A stale episode is declined once Test asked or an auto-bake failed in it; a bake that isn't
		// stale once an auto-bake ran on it or produced it, so a target the baker can't reach rebakes once
		[Fact]
		public void AutoBakeIsDeclinedPerStaleEpisodeOrPerBake()
		{
			Assert.False(MapManager.AutoBakeDeclined(true, false, true));
			Assert.True(MapManager.AutoBakeDeclined(true, true, false));
			Assert.False(MapManager.AutoBakeDeclined(false, true, false));
			Assert.True(MapManager.AutoBakeDeclined(false, false, true));
		}

		// Only a save into a file of an opted-in map that had a bake, once per stale episode or bake,
		// with a baker that can run. Autosave and Test saves never auto-bake (the save on close is
		// kept out by its caller, which SavePurpose can't express).
		[Fact]
		public void SaveAutoBakesOnlyWhenOptedInStaleAndNotDeclined()
		{
			List<string> wrong = new List<string>();
			foreach(SavePurpose purpose in Enum.GetValues(typeof(SavePurpose)))
			foreach(LightmapAutoBake optin in Enum.GetValues(typeof(LightmapAutoBake)))
			foreach(bool stale in new[] { false, true })
			foreach(bool below in new[] { false, true })
			foreach(bool declined in new[] { false, true })
			foreach(bool canbake in new[] { false, true })
			{
				bool intofile = (purpose == SavePurpose.Normal || purpose == SavePurpose.AsNewFile || purpose == SavePurpose.IntoFile);
				bool expected = intofile && optin == LightmapAutoBake.OnSaveAndTest && (stale || below) && !declined && canbake;
				if(MapManager.AutoBakeAfterSave(purpose, optin, stale, below, declined, canbake) != expected)
					wrong.Add(string.Format("{0} {1} stale={2} below={3} declined={4} canbake={5}: expected {6}", purpose, optin, stale, below, declined, canbake, expected));
			}
			Assert.Empty(wrong);
		}

		[Fact]
		public void StaleQuestionOffersARebakeOnlyWhenTheMapCanBeBaked()
		{
			MessageBoxButtons buttons;
			MessageBoxDefaultButton defaultbutton;

			string withbake = Launcher.StaleLightmapQuestion(true, out buttons, out defaultbutton);
			Assert.Equal(MessageBoxButtons.YesNoCancel, buttons);
			Assert.Equal(MessageBoxDefaultButton.Button2, defaultbutton); // No: test without

			string withoutbake = Launcher.StaleLightmapQuestion(false, out buttons, out defaultbutton);
			Assert.Equal(MessageBoxButtons.OKCancel, buttons);
			Assert.Equal(MessageBoxDefaultButton.Button1, defaultbutton); // OK: test without

			Assert.StartsWith(withoutbake.Substring(0, withoutbake.IndexOf('\n')), withbake);
			Assert.Contains("Yes", withbake);
			Assert.DoesNotContain("Yes", withoutbake);
		}

		#endregion
	}
}
