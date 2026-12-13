using System.Collections;
using System.IO;
using System.Reflection;
using System.Text;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Macros;
using CodeImp.DoomBuilder.Map;

namespace Builder.Tests
{
	[Collection("GeneralStatics")]
	public class RadialMenuTests
	{
		private static Configuration Parse(string text)
		{
			Configuration cfg = new Configuration(true);
			Assert.True(cfg.InputConfiguration(text, true));
			return cfg;
		}

		private static string Saved(Configuration cfg)
		{
			string path = Path.Combine(Path.GetTempPath(), "radial-menu-" + Guid.NewGuid().ToString("N") + ".cfg");
			try
			{
				Assert.True(cfg.SaveConfiguration(path));
				return File.ReadAllText(path);
			}
			finally { File.Delete(path); }
		}

		private static Dictionary<RadialTargetKind, List<RadialSlice>> Rings(RadialTargetKind kind, List<RadialSlice> ring)
		{
			var rings = ProgramConfiguration.NewRadialRings();
			rings[kind] = ring;
			return rings;
		}

		private static string Title(string action) { return action == "builder_undo" ? "Undo" : null; }

		// A stored ring must come back exactly, through the real settings file text
		[Fact]
		public void RingsRoundTripThroughTheSettingsFile()
		{
			Configuration cfg = Parse("currentversion = 1;\n");
			var ring = new List<RadialSlice> { new RadialSlice("buildermodes_resettexture", "Reset UV"), new RadialSlice("builder_undo"), new RadialSlice("plugin_gone", "Gone") };
			RadialMenuSettings.WriteRings(cfg, Rings(RadialTargetKind.Thing, ring), Title);
			Configuration back = Parse(Saved(cfg));
			var read = ProgramConfiguration.ReadRadialRings(back);
			Assert.Null(read[RadialTargetKind.Wall]);
			Assert.Null(read[RadialTargetKind.Flat]);
			Assert.Null(read[RadialTargetKind.None]);
			Assert.Equal(new[] { "buildermodes_resettexture", "builder_undo", "plugin_gone" }, read[RadialTargetKind.Thing].Select(s => s.Action).ToArray());
			Assert.Equal(new[] { "Reset UV", null, "Gone" }, read[RadialTargetKind.Thing].Select(s => s.Label).ToArray());
		}

		[Fact]
		public void EmptyRingStaysEmptyAndMissingRingUsesDefaults()
		{
			Configuration cfg = Parse("currentversion = 1;\n");
			RadialMenuSettings.WriteRings(cfg, Rings(RadialTargetKind.Wall, new List<RadialSlice>()), null);
			Configuration back = Parse(Saved(cfg));
			Assert.Empty(RadialMenuSettings.ReadRing(back, RadialTargetKind.Wall));
			Assert.Null(RadialMenuSettings.ReadRing(back, RadialTargetKind.Flat));
			ProgramConfiguration config = new ProgramConfiguration();
			Assert.NotEmpty(config.EffectiveRing(RadialTargetKind.Flat));
			config.RadialRings[RadialTargetKind.Flat] = new List<RadialSlice>();
			Assert.Empty(config.EffectiveRing(RadialTargetKind.Flat));
		}

		[Fact]
		public void DefaultedRingsWriteNoKeyAndResetDeletesTheRing()
		{
			Configuration cfg = Parse("radialmenu { wall { slice1 { action = \"builder_undo\"; } } flat { slice1 { action = \"builder_redo\"; } } }\n");
			var rings = ProgramConfiguration.ReadRadialRings(cfg);
			rings[RadialTargetKind.Wall] = null;
			RadialMenuSettings.WriteRings(cfg, rings, null);
			Assert.False(cfg.SettingExists("radialmenu.wall"));
			Assert.True(cfg.SettingExists("radialmenu.flat"));
			rings[RadialTargetKind.Flat] = null;
			RadialMenuSettings.WriteRings(cfg, rings, null);
			Assert.False(cfg.SettingExists("radialmenu"));
			Assert.DoesNotContain("radialmenu", Saved(cfg));
		}

		[Fact]
		public void LabelIsWrittenOnlyWhenItDiffersFromTheTitle()
		{
			Configuration cfg = Parse("currentversion = 1;\n");
			RadialMenuSettings.WriteRings(cfg, Rings(RadialTargetKind.None, new List<RadialSlice> { new RadialSlice("builder_undo", "Undo"), new RadialSlice("builder_undo", "Back") }), Title);
			Assert.False(cfg.SettingExists("radialmenu.none.slice1.label"));
			Assert.Equal("Back", cfg.ReadSetting("radialmenu.none.slice2.label", ""));
		}

		[Fact]
		public void SlicesReadInNumberOrderSkipBadEntriesAndCutAtTheLimit()
		{
			StringBuilder text = new StringBuilder("radialmenu { wall { ");
			for(int i = 20; i >= 1; i--) text.Append("slice" + i + " { action = \"a" + i + "\"; } ");
			text.Append("slice0x { action = \"bad\"; } other { action = \"bad\"; } slice21 { label = \"no action\"; } slice22 = \"flat\"; } }\n");
			var ring = RadialMenuSettings.ReadRing(Parse(text.ToString()), RadialTargetKind.Wall);
			Assert.Equal(Enumerable.Range(1, RadialMenuSettings.MAX_SLICES).Select(i => "a" + i).ToArray(), ring.Select(s => s.Action).ToArray());

			Configuration cfg = Parse("currentversion = 1;\n");
			var many = Enumerable.Range(1, 20).Select(i => new RadialSlice("a" + i)).ToList();
			RadialMenuSettings.WriteRings(cfg, Rings(RadialTargetKind.Wall, many), null);
			Assert.Equal(RadialMenuSettings.MAX_SLICES, RadialMenuSettings.ReadRing(cfg, RadialTargetKind.Wall).Count);
		}

		[Fact]
		public void KindFollowsTheHighlightedObject()
		{
			Assert.Equal(RadialTargetKind.Wall, RadialMenuSettings.KindOf(Uninitialized.Create<Linedef>()));
			Assert.Equal(RadialTargetKind.Wall, RadialMenuSettings.KindOf(Uninitialized.Create<Sidedef>()));
			Assert.Equal(RadialTargetKind.Flat, RadialMenuSettings.KindOf(Uninitialized.Create<Sector>()));
			Assert.Equal(RadialTargetKind.Thing, RadialMenuSettings.KindOf(Uninitialized.Create<Thing>()));
			Assert.Equal(RadialTargetKind.None, RadialMenuSettings.KindOf(Uninitialized.Create<Vertex>()));
			Assert.Equal(RadialTargetKind.None, RadialMenuSettings.KindOf(null));
		}

		// A renamed action would silently drop a shipped slice
		[Fact]
		public void EveryDefaultIsAnAssignableAction()
		{
			HashSet<string> actions = new HashSet<string>(ActionNames(typeof(General).Assembly).Concat(ActionNames(typeof(CodeImp.DoomBuilder.BuilderModes.BuilderPlug).Assembly)));
			foreach(RadialTargetKind kind in RadialMenuSettings.Kinds)
			{
				var ring = RadialMenuSettings.Defaults(kind);
				Assert.True(ring.Count >= 1 && ring.Count <= RadialMenuSettings.MAX_SLICES);
				foreach(RadialSlice slice in ring)
				{
					Assert.True(actions.Contains(slice.Action), slice.Action + " is not an action");
					Assert.False(MacroRecording.HeldInputActions.Contains(slice.Action), slice.Action + " is held input");
					Assert.False(string.IsNullOrEmpty(slice.Label));
				}
			}
			Assert.NotSame(RadialMenuSettings.Defaults(RadialTargetKind.Wall)[0], RadialMenuSettings.Defaults(RadialTargetKind.Wall)[0]);
		}

		[Fact]
		public void HeldInputActionsAreActionsAndNeverRecorded()
		{
			HashSet<string> actions = new HashSet<string>(ActionNames(typeof(General).Assembly).Concat(ActionNames(typeof(CodeImp.DoomBuilder.BuilderModes.BuilderPlug).Assembly)));
			foreach(string name in MacroRecording.HeldInputActions)
			{
				Assert.True(actions.Contains(name), name + " is not an action");
				Assert.Contains(name, MacroRecording.NotRecordable);
			}
		}

		internal static IEnumerable<string> ActionNames(Assembly asm)
		{
			string res = asm.GetManifestResourceNames().Single(n => n.EndsWith(".Actions.cfg", StringComparison.OrdinalIgnoreCase));
			Configuration cfg = new Configuration();
			using(StreamReader reader = new StreamReader(asm.GetManifestResourceStream(res)))
				cfg.InputConfiguration(reader.ReadToEnd());
			Assert.False(cfg.ErrorResult);
			string prefix = asm.GetName().Name.ToLowerInvariant() + "_";
			List<string> names = new List<string>();
			foreach(DictionaryEntry e in cfg.Root) names.Add(prefix + e.Key);
			return names;
		}
	}
}
