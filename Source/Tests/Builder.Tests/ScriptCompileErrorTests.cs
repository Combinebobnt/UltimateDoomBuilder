using System.Collections;
using System.Reflection;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Compilers;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.ZDoom.Scripting;

namespace Builder.Tests
{
	[Collection("GeneralStatics")]
	public class ScriptCompileErrorTests : IDisposable
	{
		private readonly string directory = Path.Combine(Path.GetTempPath(), "script-compile-" + Guid.NewGuid().ToString("N"));

		public ScriptCompileErrorTests() { Directory.CreateDirectory(directory); }

		public void Dispose() { Directory.Delete(directory, true); }

		// Map Options flags a rebuild only when the compiler changed and there is a script lump to build
		[Theory]
		[InlineData("UZDoom_DoomUDMF.cfg", "zdoom_acc", "zt_bcc", true, true)]
		[InlineData("UZDoom_DoomUDMF.cfg", "zdoom_acc", "zt_bcc", false, false)]
		[InlineData("UZDoom_DoomUDMF.cfg", "", "zdoom_acc", false, false)]
		[InlineData("UZDoom_DoomUDMF.cfg", "zdoom_acc", "zdoom_acc", true, false)]
		[InlineData("Doom_Doom2Doom.cfg", "zdoom_acc", "zt_bcc", true, false)]
		public void CompilerChangeRebuildsOnlyAScriptLumpThatExists(string configname, string oldcompiler, string newcompiler, bool hasscripts, bool expected)
		{
			List<string> names = new List<string> { "TEMPMAP", "TEXTMAP" };
			if(hasscripts) names.Add("SCRIPTS");
			names.Add("ENDMAP");
			using(var wad = new WAD(Path.Combine(directory, Guid.NewGuid().ToString("N") + ".wad")))
			{
				for(int i = 0; i < names.Count; i++) wad.Insert(names[i], i, 0);
				Dictionary<string, MapLumpInfo> lumps = LightmapRetentionTests.MapLumps(configname);
				Assert.Equal(expected, MapManager.ScriptCompilerChangeNeedsRebuild(oldcompiler, newcompiler, lumps.Values, wad));
			}
		}

		// Header-only objects as the compilers write them for a source with no scripts
		private const string ACC_HEADER = "414353001000000008000000414353650000000000000000";
		private const string BCC_HEADER = "414353004c0000005354524c1400000000000000010000000000000010000000000000004152415908000000000000000100000041494e4908000000000000000000000008000000414353650000000000000000";
		private const string HEXEN_HEADER = "414353000800000000000000";

		private static byte[] BehaviorBytes(string kind)
		{
			switch(kind)
			{
				case "none": return null;
				case "empty": return new byte[0];
				case "junk":
					byte[] junk = new byte[100];
					for(int i = 0; i < junk.Length; i++) junk[i] = (byte)(i + 1);
					return junk;
				case "header": return AcsObjectReaderTests.Bytes(ACC_HEADER);
				case "bccheader": return AcsObjectReaderTests.Bytes(BCC_HEADER);
				case "hexenheader": return AcsObjectReaderTests.Bytes(HEXEN_HEADER);
				case "cut": return AcsObjectReaderTests.Bytes(HEXEN_HEADER.Substring(0, 16) + "01000000"); // Directory claims a script it can't hold
				case "scripts": return AcsObjectReaderTests.Bytes(AcsObjectReaderTests.ZDOOM_ACC);
				default: throw new ArgumentException(kind);
			}
		}

		// A BEHAVIOR that may hold scripts beside a SCRIPTS declaring none locks the SCRIPTS tab; scripts is null for no SCRIPTS lump
		[Theory]
		[InlineData("UZDoom_DoomUDMF.cfg", "junk", null, false, true)]
		[InlineData("UZDoom_DoomUDMF.cfg", "scripts", null, false, true)]
		[InlineData("UZDoom_DoomUDMF.cfg", "cut", null, false, true)]
		[InlineData("UZDoom_DoomUDMF.cfg", "junk", "", false, true)]
		[InlineData("UZDoom_DoomUDMF.cfg", "junk", " \t\r\n \r\n", false, true)]
		[InlineData("UZDoom_DoomUDMF.cfg", "scripts", "\n#include \"zcommon.acs\"\n", true, true)]
		[InlineData("UZDoom_DoomUDMF.cfg", "scripts", "// notes\n/* block\n */\n", true, true)]
		[InlineData("UZDoom_DoomUDMF.cfg", "scripts", "\n#include \"zcommon.acs\"\n", false, false)]
		[InlineData("UZDoom_DoomUDMF.cfg", "junk", "\n#include \"zcommon.acs\"\n", true, true)]
		[InlineData("UZDoom_DoomUDMF.cfg", "header", null, false, false)]
		[InlineData("UZDoom_DoomUDMF.cfg", "header", "", true, false)]
		[InlineData("UZDoom_DoomUDMF.cfg", "bccheader", null, false, false)]
		[InlineData("UZDoom_DoomUDMF.cfg", "hexenheader", null, false, false)]
		[InlineData("UZDoom_DoomUDMF.cfg", "empty", null, true, false)]
		[InlineData("UZDoom_DoomUDMF.cfg", "none", null, true, false)]
		[InlineData("Doom_Doom2Doom.cfg", "scripts", null, true, false)]
		[InlineData("Hexen_HexenHexen.cfg", "junk", null, false, true)]
		public void HasExternalBehavior(string configname, string behaviorkind, string scripts, bool declarenone, bool expected)
		{
			using(var wad = new WAD(Path.Combine(directory, Guid.NewGuid().ToString("N") + ".wad")))
			{
				wad.Insert("TEMPMAP", wad.Lumps.Count, 0);
				wad.Insert("TEXTMAP", wad.Lumps.Count, 0);
				byte[] behavior = BehaviorBytes(behaviorkind);
				if(behavior != null)
					wad.Insert("BEHAVIOR", wad.Lumps.Count, behavior.Length).Stream.Write(behavior, 0, behavior.Length);
				if(scripts != null)
				{
					byte[] text = System.Text.Encoding.ASCII.GetBytes(scripts);
					wad.Insert("SCRIPTS", wad.Lumps.Count, text.Length).Stream.Write(text, 0, text.Length);
				}
				wad.Insert("ENDMAP", wad.Lumps.Count, 0);
				Dictionary<string, MapLumpInfo> lumps = MapLumpsWithScripts(configname);
				Assert.Equal(expected, MapManager.HasExternalBehavior(lumps.Values, wad, declarenone));
			}
		}

		// A script numbered by a constant isn't listed but still counts, so its SCRIPTS doesn't read as declaring none
		[Theory]
		[InlineData("#include \"zcommon.acs\"\n// script 1 OPEN {}\n", 0)]
		[InlineData("#define MYSCRIPT 5\nscript MYSCRIPT OPEN { }\nscript 100+1 (void) { }\n", 2)]
		[InlineData("script 1 OPEN\n{\n}\nscript \"Named\" ENTER { }\n", 2)]
		public void ScriptKeywordCountIncludesUnlistedScripts(string source, int expected)
		{
			var parser = new AcsParserSE { IsMapScriptsLump = true, IgnoreErrors = true };
			var data = new TextResourceData(new MemoryStream(System.Text.Encoding.ASCII.GetBytes(source)),
				new DataLocation(DataLocation.RESOURCE_DIRECTORY, string.Empty, false, false, false, null), "?SCRIPTS");
			Assert.True(parser.Parse(data, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "zcommon.acs" }, true, AcsParserSE.IncludeType.NONE, false));
			Assert.False(parser.HasError);
			Assert.Equal(expected, parser.ScriptKeywordCount);
		}

		// MapLumps plus the script lumps, each script configuration reduced to its real file's script type and result lump
		private static Dictionary<string, MapLumpInfo> MapLumpsWithScripts(string configname)
		{
			string dir = Path.GetDirectoryName(typeof(Configuration).Assembly.Location);
			var cfg = new Configuration(Path.Combine(dir, "Configurations", configname), true);
			Assert.False(cfg.ErrorResult, configname + ": " + cfg.ErrorDescription);
			var scriptconfigs = new Dictionary<string, ScriptConfiguration>(StringComparer.Ordinal);
			foreach(DictionaryEntry entry in cfg.ReadSetting("maplumpnames", new Hashtable()))
			{
				string name = cfg.ReadSetting("maplumpnames." + entry.Key + ".script", "");
				if(name.Length == 0 || scriptconfigs.ContainsKey(name.ToLowerInvariant())) continue;
				var real = new Configuration(Path.Combine(dir, "Scripting", name), true);
				Assert.False(real.ErrorResult, name + ": " + real.ErrorDescription);
				var reduced = new Configuration(true);
				reduced.WriteSetting("scripttype", real.ReadSetting("scripttype", ""));
				reduced.WriteSetting("resultlump", real.ReadSetting("resultlump", ""));
				scriptconfigs.Add(name.ToLowerInvariant(), new ScriptConfiguration(reduced));
			}

			FieldInfo field = typeof(General).GetField("scriptconfigs", BindingFlags.Static | BindingFlags.NonPublic)!;
			object previous = field.GetValue(null);
			field.SetValue(null, scriptconfigs);
			try
			{
				var lumps = new Dictionary<string, MapLumpInfo>(StringComparer.Ordinal);
				foreach(DictionaryEntry entry in cfg.ReadSetting("maplumpnames", new Hashtable()))
					lumps.Add(entry.Key.ToString(), new MapLumpInfo(entry.Key.ToString(), cfg));
				return lumps;
			}
			finally { field.SetValue(null, previous); }
		}

		// Save Map's compile skips only SCRIPTS, and only while locked
		[Theory]
		[InlineData(true, "SCRIPTS", true)]
		[InlineData(false, "SCRIPTS", false)]
		[InlineData(true, "DIALOGUE", false)]
		[InlineData(false, "DIALOGUE", false)]
		public void SkipLockedScripts(bool locked, string lumpname, bool expected)
		{
			Assert.Equal(expected, MapManager.SkipLockedScripts(locked, lumpname));
		}

		// Names come from BEHAVIOR only when SCRIPTS parsed cleanly and declared no scripts
		[Theory]
		[InlineData(false, 0, true)]
		[InlineData(false, 3, false)]
		[InlineData(true, 0, false)]
		[InlineData(true, 3, false)]
		public void UseBehaviorScriptNames(bool parsefailed, int parsedcount, bool expected)
		{
			Assert.Equal(expected, MapManager.UseBehaviorScriptNames(parsefailed, parsedcount));
		}

		// Save Map's warning for a compile that ran but failed
		[Fact]
		public void LumpNameDropsQuestionMarkAndLineIsOneBased()
		{
			List<CompilerError> errors = new List<CompilerError>
			{
				new CompilerError("syntax error: unexpected identifier", "?SCRIPTS", 19),
				new CompilerError("expecting `;` here", "?SCRIPTS", 19),
			};

			Assert.Equal("Scripts failed to compile (2 errors; first: SCRIPTS line 20: syntax error: unexpected identifier). "
				+ "Saving keeps the edited script text, but BEHAVIOR still holds the previous compiled scripts. "
				+ "Script compiler (Map Options): BCS (zt-bcc).",
				MapManager.DescribeScriptCompileErrors(errors, "BCS (zt-bcc)"));
		}

		[Fact]
		public void FilePathIsReducedToItsFileName()
		{
			List<CompilerError> errors = new List<CompilerError> { new CompilerError("Invalid declarator.", "/tmp/udb/source/inc.acs", 4) };

			string text = MapManager.DescribeScriptCompileErrors(errors, "ZDoom ACS");
			Assert.Contains("(1 error; first: inc.acs line 5: Invalid declarator.). ", text);
			Assert.DoesNotContain("/tmp/udb", text);
		}

		[Fact]
		public void NoLineNumberAndNoFileOmitLocationAndUseFirstLine()
		{
			List<CompilerError> errors = new List<CompilerError> { new CompilerError("zt-bcc crashed\nsecond line") };

			string text = MapManager.DescribeScriptCompileErrors(errors, null);
			Assert.Contains("(1 error; first: zt-bcc crashed). ", text);
			Assert.DoesNotContain("line ", text);
			Assert.DoesNotContain("second", text);
			Assert.DoesNotContain("Script compiler", text);
		}
	}
}
