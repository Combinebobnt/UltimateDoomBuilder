using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Compilers;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.IO;
using System.Reflection;

namespace Builder.Tests
{
	[Collection("GeneralStatics")]
	public class LightTextureBakeRunTests : IDisposable
	{
		private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
		private static readonly string[] statics = { "thisasm", "scriptconfigs", "settings" };
		private readonly object[] previous = statics.Select(name => typeof(General).GetField(name, Static)!.GetValue(null)).ToArray();
		private readonly SndInfoParserTests.FakeMap fakemap = new SndInfoParserTests.FakeMap("doom");
		private readonly string directory = Path.Combine(Path.GetTempPath(), "udb-lighttexturebake-" + Guid.NewGuid().ToString("N"));

		public LightTextureBakeRunTests()
		{
			Directory.CreateDirectory(directory);
			// GameConfiguration's constructor reads these, as in MaterialOverlayTests
			typeof(General).GetField("thisasm", Static)!.SetValue(null, typeof(General).Assembly);
			typeof(General).GetField("scriptconfigs", Static)!.SetValue(null, new Dictionary<string, ScriptConfiguration>());
			typeof(General).GetField("settings", Static)!.SetValue(null, new ProgramConfiguration());
		}

		public void Dispose()
		{
			for(int i = 0; i < statics.Length; i++) typeof(General).GetField(statics[i], Static)!.SetValue(null, previous[i]);
			fakemap.Dispose();
			Directory.Delete(directory, true);
		}

		private static GameConfiguration Load(string name)
		{
			string dir = Path.Combine(Path.GetDirectoryName(typeof(Configuration).Assembly.Location)!, "Configurations");
			var cfg = new Configuration(Path.Combine(dir, name), true);
			Assert.False(cfg.ErrorResult, name + ": " + cfg.ErrorDescription);
			return new GameConfiguration(cfg);
		}

		[Fact]
		public void EachPurposeIsGatedByItsOwnConfigKeyAndUdmf()
		{
			const LightmapBakePurpose L = LightmapBakePurpose.Lightmap, T = LightmapBakePurpose.Textures;
			// purpose, lightmapbaking, lighttexturebaking, udmf, refusal start (null: available)
			var cases = new (LightmapBakePurpose purpose, bool lm, bool lt, bool udmf, string? refusal)[]
			{
				(L, true, false, true, null),
				(L, true, false, false, "Lightmap baking needs a UDMF map"),
				(L, false, true, true, "The game configuration does not support lightmap baking"),
				(T, false, true, true, null),
				(T, false, true, false, "Baking light into textures needs a UDMF map"),
				(T, true, false, true, "This engine reads baked lightmaps"),
				(T, false, false, true, "The game configuration does not support baking light into textures"),
				(L, false, false, true, "The game configuration does not support lightmap baking"),
			};
			var failures = new List<string>();
			foreach(var c in cases)
			{
				string? got = MapManager.BakeUnavailable(c.purpose, c.lm, c.lt, c.udmf);
				bool ok = c.refusal == null ? got == null : got != null && got.StartsWith(c.refusal);
				if(!ok) failures.Add(c.purpose + " lm=" + c.lm + " lt=" + c.lt + " udmf=" + c.udmf + ": " + (got ?? "available"));
			}
			Assert.Empty(failures);
		}

		[Theory]
		[InlineData("Zandronum_DoomUDMF.cfg", false, true)]
		[InlineData("Zandronum_HereticUDMF.cfg", false, true)]
		[InlineData("Zandronum_HexenUDMF.cfg", false, true)]
		[InlineData("Zandronum_StrifeUDMF.cfg", false, true)]
		[InlineData("Zandronum_DoomDoom.cfg", false, false)]
		[InlineData("UZDoom_DoomUDMF.cfg", true, false)]
		[InlineData("GZDoom_DoomUDMF.cfg", false, false)]
		public void ConfigsDeclareWhichBakeTheirEngineUses(string name, bool lightmap, bool textures)
		{
			GameConfiguration config = Load(name);
			Assert.Equal(lightmap, config.LightmapBaking);
			Assert.Equal(textures, config.LightTextureBaking);
			// Unused-things exempts sources only where they are bake sources, and flags them (unless skill-less) elsewhere
			foreach(int type in new[] { 9876, 9881, 9890 })
				Assert.Equal(textures, LightBakeSources.IsSource(config, type));
			Assert.False(LightBakeSources.IsSource(config, 9800));
			if(textures)
			{
				// ZDRay reads the zdoom namespace: specials, 3D floors and slopes
				Assert.Equal("zdoom", config.EngineName);
				Assert.Contains("skill1", LightBakeSources.SkillFlags(config));
				Assert.Contains("skill5", LightBakeSources.SkillFlags(config));
			}
		}

		[Fact]
		public void ASourceSpawnsOnlyWithASkillFlag()
		{
			string[] skills = { "skill1", "skill2", "skill3", "skill4", "skill5" };
			Assert.Empty(LightBakeSources.SkillFlagsSet(new Dictionary<string, bool> { { "skill1", false }, { "single", true }, { "dm", true } }, skills));
			Assert.Equal(new[] { "skill2", "skill4" }, LightBakeSources.SkillFlagsSet(new Dictionary<string, bool> { { "skill4", true }, { "skill2", true }, { "coop", true } }, skills));
			Assert.False(LightBakeSources.IsSource(null!, 9876));
		}

		[Fact]
		public void ATexturesBakeIsNeverFinishedAsTheMapsLightmap()
		{
			string input = Path.Combine(directory, "in.wad"), output = Path.Combine(directory, "out.wad");
			File.WriteAllBytes(input, new byte[] { 1 });
			using(var job = new LightmapBakeJob(LightmapBakePurpose.Textures, input, output, "fp"))
			{
				string message;
				Assert.Throws<InvalidOperationException>(() => General.Map.FinishLightmapBake(job, 0, out message));
			}
			using(var job = new LightmapBakeJob(LightmapBakePurpose.Lightmap, input, output, "fp"))
			{
				Assert.Throws<InvalidOperationException>(() =>
				{
					CodeImp.DoomBuilder.Map.LightmapPreview preview;
					string bakeid, message;
					General.Map.FinishLightTextureBake(job, 0, out preview, out bakeid, out message);
				});
			}
		}

		[Fact]
		public void BakeIdIsTheInflatedLightmapsSha()
		{
			byte[] raw = new byte[5000];
			new Random(5000).NextBytes(raw);
			string expected;
			using(var sha = System.Security.Cryptography.SHA256.Create())
				expected = BitConverter.ToString(sha.ComputeHash(raw)).Replace("-", "").ToLowerInvariant();
			Assert.Equal(expected, MapManager.InflatedLightmapSha(LightmapPreviewDataTests.Zlib(raw)));
			Assert.Null(MapManager.InflatedLightmapSha(null!));
		}
	}
}
