using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Compilers;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Windows;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Builder.Tests
{
	// The Lighting tab both bake dialogs share: Apply opens with the dialog's own bake purpose, and a binary map's
	// values go to its settings store, not a thing
	[Collection("GeneralStatics")]
	public class LightmapLightingEditTests : IDisposable
	{
		private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
		private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
		private static readonly string[] statics = { "thisasm", "scriptconfigs", "settings" };
		private readonly object[] previous = statics.Select(name => typeof(General).GetField(name, Static)!.GetValue(null)).ToArray();
		private readonly SndInfoParserTests.FakeMap fakemap = new SndInfoParserTests.FakeMap("doom");
		private readonly MapOptions options = new MapOptions();

		public LightmapLightingEditTests()
		{
			typeof(General).GetField("thisasm", Static)!.SetValue(null, typeof(General).Assembly);
			typeof(General).GetField("scriptconfigs", Static)!.SetValue(null, new Dictionary<string, ScriptConfiguration>());
			typeof(General).GetField("settings", Static)!.SetValue(null, new ProgramConfiguration());
			SetMap("maploading", true); // IsChanged leaves the main window alone
			SetMap("options", options);
		}

		public void Dispose()
		{
			for(int i = 0; i < statics.Length; i++) typeof(General).GetField(statics[i], Static)!.SetValue(null, previous[i]);
			fakemap.Dispose();
		}

		private static void SetMap(string field, object? value) { typeof(MapManager).GetField(field, Instance)!.SetValue(General.Map, value); }

		private static MapSet Format<T>() where T : MapSetIO
		{
			SetMap("io", RuntimeHelpers.GetUninitializedObject(typeof(T)));
			MapSet set = new MapSet();
			SetMap("map", set);
			return set;
		}

		private static GameConfiguration Load(string name)
		{
			string dir = Path.Combine(Path.GetDirectoryName(typeof(Configuration).Assembly.Location)!, "Configurations");
			var cfg = new Configuration(Path.Combine(dir, name), true);
			Assert.False(cfg.ErrorResult, name + ": " + cfg.ErrorDescription);
			return new GameConfiguration(cfg);
		}

		[Fact]
		public void ApplyOpensWithTheDialogsOwnPurpose()
		{
			Format<UniversalMapSetIO>();
			SetMap("config", Load("Zandronum_DoomUDMF.cfg"));
			// A UDMF map keeps its bake lighting on its ZDRayInfo thing, never in the store
			Assert.Null(General.Map.LightBakeStore);
			Assert.False(new LightmapLightingEdit(LightmapBakePurpose.Textures).Stored);
			Assert.True(new LightmapLightingEdit(LightmapBakePurpose.Textures).CanApply);
			Assert.False(new LightmapLightingEdit(LightmapBakePurpose.Lightmap).CanApply);
			SetMap("config", Load("UZDoom_DoomUDMF.cfg"));
			Assert.False(new LightmapLightingEdit(LightmapBakePurpose.Textures).CanApply);
			Assert.True(new LightmapLightingEdit(LightmapBakePurpose.Lightmap).CanApply);
		}

		[Fact]
		public void ABinaryMapsEditsGoToItsStoreOnlyWhileApplyIsOpen()
		{
			Format<HexenMapSetIO>();
			string? reason = "closed";
			var edit = new LightmapLightingEdit(() => reason);
			Assert.True(edit.Stored);
			Assert.Equal("closed", edit.NoticeLabel.Text); // a dialog whose bake can't run says why
			Assert.DoesNotContain("Not undoable", edit.ApplyTip);

			edit.Edited["suncolor"] = "ff0000";
			Assert.True(edit.Pending);
			Assert.False(edit.Apply());
			Assert.Empty(options.LightmapBake.Info);
			Assert.True(edit.ConfirmClose(null!, "t", "q")); // nothing to offer while Apply is closed

			reason = null;
			Assert.Contains("Not undoable", edit.ApplyTip);
			Assert.True(edit.Apply());
			Assert.Contains("settings file", edit.NoticeLabel.Text);
			Assert.Contains("isn't undoable", edit.NoticeLabel.Text);
			Assert.Equal("ff0000", options.LightmapBake.Info["suncolor"]);
			Assert.False(edit.Pending);
			Assert.Equal("ff0000", edit.Edited["suncolor"]); // reread from the store
			Assert.False(edit.Apply());
			Assert.True(General.Map.MapDataChanged);
		}

		[Fact]
		public void AFormatChangeMovesTheBakeLightingAndClearsTheOldCopy()
		{
			Format<HexenMapSetIO>();
			var stored = new Dictionary<string, string> { { "suncolor", "ff8000" }, { "sunangle", "90" } };
			// Hexen to UDMF: the store goes onto a new ZDRayInfo thing and is cleared
			var settings = new LightmapBakeMapSettings { Info = new SortedDictionary<string, string>(stored, StringComparer.Ordinal) };
			MapSet set = new MapSet();
			MapManager.MoveBakeLighting(set, settings, LightmapLighting.FromStore(settings.Info, null), false, true);
			Assert.Empty(settings.Info);
			Thing info = Assert.Single(set.Things);
			Assert.Equal(LightmapLighting.INFO_THING_TYPE, info.Type);
			Assert.Equal("ff8000", info.Fields.GetValue("lm_suncolor", ""));
			Assert.Equal(90, info.AngleDoom);
			// An empty store with a ZDRayInfo thing (angle only, no pitch in binary formats) gets the default elevation
			MapSet angled = new MapSet();
			Thing hexeninfo = angled.CreateThing();
			typeof(Thing).GetField("type", Instance)!.SetValue(hexeninfo, LightmapLighting.INFO_THING_TYPE);
			hexeninfo.Rotate(45);
			MapManager.MoveBakeLighting(angled, new LightmapBakeMapSettings(), LightmapLighting.FromStore(null, 45), false, true);
			Assert.Equal(59, Assert.Single(angled.Things).Pitch);
			Assert.Equal(45, hexeninfo.AngleDoom);
			// No store and no thing adds none
			MapSet bare = new MapSet();
			MapManager.MoveBakeLighting(bare, new LightmapBakeMapSettings(), LightmapLighting.FromStore(null, null), false, true);
			Assert.Empty(bare.Things);

			// UDMF to Hexen: the thing's values go into the store, a stale store goes without a thing
			settings = new LightmapBakeMapSettings();
			MapManager.MoveBakeLighting(set, settings, LightmapLighting.Read(info.Fields, info.AngleDoom, info.Pitch), true, false);
			Assert.Equal("ff8000", settings.Info["suncolor"]);
			settings.Info["suncolor"] = "000000";
			MapManager.MoveBakeLighting(bare, settings, LightmapLighting.Read(null, 0, 0), true, false);
			Assert.Empty(settings.Info);
			// Same side: untouched
			settings.Info["suncolor"] = "123456";
			MapManager.MoveBakeLighting(bare, settings, LightmapLighting.Read(null, 0, 0), false, false);
			Assert.Equal("123456", settings.Info["suncolor"]);
		}

		[Fact]
		public void TheNoticeSaysWhatAZDRayInfoThingStillGives()
		{
			Format<HexenMapSetIO>();
			SetMap("config", Load("Zandronum_DoomHexen.cfg"));
			// Built off the open map, whose edits would record undo
			MapSet set = new MapSet();
			Thing info = set.CreateThing();
			typeof(Thing).GetField("type", Instance)!.SetValue(info, 9890);
			info.Rotate(90);
			SetMap("map", set);
			var edit = new LightmapLightingEdit(() => null);
			Assert.Contains("gives only the sun angle", edit.NoticeLabel.Text);
			Assert.Equal(90, edit.Edited.Angle);
			edit.Edited["suncolor"] = "00ff00";
			Assert.True(edit.Apply());
			Assert.DoesNotContain("gives only the sun angle", edit.NoticeLabel.Text);
			Assert.Equal("90", options.LightmapBake.Info["sunangle"]);
		}
	}
}
