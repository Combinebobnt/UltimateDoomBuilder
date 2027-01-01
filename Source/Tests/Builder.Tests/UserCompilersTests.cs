using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.IO;
using System.Collections;

namespace Builder.Tests
{
	public class UserCompilersTests : IDisposable
	{
		private readonly string root;
		private readonly string compilersdir;
		private readonly string scriptsdir;
		private readonly string program;

		public UserCompilersTests()
		{
			root = Path.Combine(Path.GetTempPath(), "user-compilers-" + Guid.NewGuid().ToString("N"));
			compilersdir = Path.Combine(root, "UserCompilers");
			scriptsdir = Path.Combine(root, "UserScripting");
			Directory.CreateDirectory(compilersdir);
			Directory.CreateDirectory(scriptsdir);
			program = Path.Combine(root, "bcc-test");
			File.WriteAllText(program, "");
		}

		public void Dispose()
		{
			try { Directory.Delete(root, true); } catch(IOException) { }
		}

		private UserCompilerSpec Spec(string name = "Stock BCC")
		{
			return new UserCompilerSpec { Name = name, Program = program, Interface = "ZtBccCompiler", BasedOn = "zt_bcs.cfg", IncludeDir = "" };
		}

		private string Validate(UserCompilerSpec spec, bool editing = false, string[] compilers = null, string[] scripts = null)
		{
			return UserCompilers.Validate(spec, UserCompilers.MakeSlug(spec.Name), compilers ?? new[] { "zt-bcc" },
				scripts ?? new[] { "zt_bcs.cfg" }, new[] { "zt_bcs.cfg" }, compilersdir, scriptsdir, editing);
		}

		private static Configuration Parse(string text)
		{
			Configuration cfg = new Configuration(true);
			Assert.True(cfg.InputConfiguration(text, true));
			return cfg;
		}

		[Fact]
		public void SlugFoldsCaseAndCollapsesPunctuation()
		{
			var cases = new Dictionary<string, string>
			{
				{ "Stock BCC", "stock_bcc" },
				{ "  --My  Compiler!! v2.1--  ", "my_compiler_v2_1" },
				{ "ACC", "acc" },
				{ "a__b", "a_b" },
				{ "", null },
				{ "!!! ---", null },
			};
			var failures = new List<string>();
			foreach(var pair in cases)
			{
				string got = UserCompilers.MakeSlug(pair.Key);
				if(got != pair.Value) failures.Add("\"" + pair.Key + "\" -> \"" + got + "\", expected \"" + pair.Value + "\"");
			}
			Assert.True(failures.Count == 0, string.Join("\n", failures));
			Assert.Null(UserCompilers.MakeSlug(null));
		}

		[Fact]
		public void ValidateRejectsEachBadField()
		{
			Assert.Null(Validate(Spec()));

			var bad = new List<UserCompilerSpec>();
			UserCompilerSpec s;
			s = Spec(""); bad.Add(s);
			s = Spec("***"); bad.Add(s);
			s = Spec(); s.Program = ""; bad.Add(s);
			s = Spec(); s.Program = "bcc"; bad.Add(s);
			s = Spec(); s.Program = Path.Combine(root, "missing"); bad.Add(s);
			s = Spec(); s.Program = program + "\""; bad.Add(s);
			s = Spec(); s.Interface = "NodesCompiler"; bad.Add(s);
			s = Spec(); s.BasedOn = "zdoom_decorate.cfg"; bad.Add(s);
			s = Spec(); s.IncludeDir = Path.Combine(root, "nope"); bad.Add(s);
			s = Spec(); s.IncludeDir = root + "\""; bad.Add(s);
			for(int i = 0; i < bad.Count; i++) Assert.True(Validate(bad[i]) != null, "case " + i + " passed");

			s = Spec(); s.IncludeDir = root;
			Assert.Null(Validate(s));
		}

		[Fact]
		public void ValidateRefusesClashesOnlyWhenAdding()
		{
			string[] compilers = { "zt-bcc", "user-stock_bcc" };
			string[] scripts = { "zt_bcs.cfg", "user_stock_bcc.cfg" };
			Assert.NotNull(Validate(Spec(), false, compilers, scripts));
			Assert.Null(Validate(Spec(), true, compilers, scripts));

			File.WriteAllText(UserCompilers.CompilerFile(compilersdir, "leftover"), "broken {");
			Assert.NotNull(Validate(Spec("Leftover")));
			Assert.Null(Validate(Spec("Leftover"), true));
		}

		[Fact]
		public void FindBaseFileMatchesTheKeyCaseInsensitively()
		{
			string file = Path.Combine(scriptsdir, "Mixed_Case.cfg");
			File.WriteAllText(file, "description = \"x\";\n");
			Assert.Equal(file, UserCompilers.FindBaseFile(scriptsdir, "mixed_case.cfg"));
			Assert.Null(UserCompilers.FindBaseFile(scriptsdir, "unknown.cfg"));
		}

		[Fact]
		public void BuiltConfigsParseBackWithTheirKeys()
		{
			UserCompilerSpec spec = Spec();
			spec.IncludeDir = root;
			Configuration compiler = Parse(UserCompilers.BuildCompilerConfig(spec, "stock_bcc", "zt-bcc").OutputConfiguration("\n"));
			IDictionary list = compiler.ReadSetting("compilers", new Hashtable());
			Assert.Equal(1, list.Count);
			IDictionary entry = (IDictionary)list["user-stock_bcc"];
			Assert.Equal(program, entry["program"]);
			Assert.True(Path.IsPathRooted((string)entry["program"]));
			Assert.Equal("ZtBccCompiler", entry["interface"]);
			Assert.Equal("zt-bcc", entry[UserCompilers.KEY_BASECOMPILER]);
			Assert.Equal(root, entry[UserCompilers.KEY_INCLUDEDIR]);
			foreach(object key in entry.Keys) Assert.DoesNotContain(".", key.ToString());

			string baseparams = "-I \"%PT\" -I \"%PS\" %FI %FO";
			Configuration script = Parse(UserCompilers.BuildScriptConfig(spec, "stock_bcc", baseparams).OutputConfiguration("\n"));
			Assert.Equal("zt_bcs.cfg", script.ReadSetting(UserCompilers.KEY_BASEDON, ""));
			Assert.Equal("user-stock_bcc", script.ReadSetting("compiler", ""));
			Assert.Equal("Stock BCC", script.ReadSetting("description", ""));
			Assert.Equal("-I \"" + root + "\" " + baseparams, script.ReadSetting("parameters", ""));

			spec.IncludeDir = "";
			script = Parse(UserCompilers.BuildScriptConfig(spec, "stock_bcc", baseparams).OutputConfiguration("\n"));
			Assert.False(script.SettingExists("parameters"));
		}

		[Fact]
		public void GdccParametersTakeTheEngineFromTheBase()
		{
			string acs = "-I \"%PT\" -I \"%PS\" %FI %FO";
			Assert.Equal("--target-engine Hexen " + acs, UserCompilers.GdccParameters("hexen_acs.cfg", "-H " + acs, ""));
			Assert.Equal("--target-engine Zandronum " + acs, UserCompilers.GdccParameters("zandronum_acs.cfg", acs, null));
			Assert.Equal("--target-engine ZDoom " + acs, UserCompilers.GdccParameters("zdoom_acs.cfg", acs, ""));
			Assert.Equal("--target-engine ZDoom " + acs, UserCompilers.GdccParameters("zdaemon_acs.cfg", acs, ""));
			Assert.Equal("--target-engine ZDoom -I \"" + root + "\" " + acs, UserCompilers.GdccParameters("zdoom_acs.cfg", acs, root));
			Assert.Equal("--target-engine Hexen %FI %FO", UserCompilers.GdccParameters("hexen_acs.cfg", "%FI -H %FO", ""));

			Assert.Equal("--target-engine Hexen %FI %FO", UserCompilers.GdccParameters("hexen_acs.cfg", "-H  -H %FI\t%FO ", ""));
			string odd = "-I \"/x/my-Hdir\" -I \"/x/a -H b\" -I \"/x/c  -H\" %FI %FO";
			Assert.Equal("--target-engine ZDoom " + odd, UserCompilers.GdccParameters("zdoom_acs.cfg", odd, ""));
		}

		[Fact]
		public void GdccScriptConfigAlwaysWritesParameters()
		{
			UserCompilerSpec spec = Spec("GDCC");
			spec.Interface = UserCompilers.GDCC_INTERFACE;
			spec.BasedOn = "hexen_acs.cfg";
			Configuration script = Parse(UserCompilers.BuildScriptConfig(spec, "gdcc", "-H -I \"%PT\" -I \"%PS\" %FI %FO").OutputConfiguration("\n"));
			Assert.Equal("--target-engine Hexen -I \"%PT\" -I \"%PS\" %FI %FO", script.ReadSetting("parameters", ""));
		}

		[Fact]
		public void ValidateRefusesGdccOnANonAcsBase()
		{
			string[] bases = { "zt_bcs.cfg", "zdoom_acs.cfg" };
			string[] nonacc = { "zt_bcs.cfg" };
			UserCompilerSpec spec = Spec("GDCC");
			spec.Interface = UserCompilers.GDCC_INTERFACE;
			Assert.NotNull(UserCompilers.Validate(spec, "gdcc", new string[0], new string[0], bases, compilersdir, scriptsdir, false, nonacc));
			spec.BasedOn = "zdoom_acs.cfg";
			Assert.Null(UserCompilers.Validate(spec, "gdcc", new string[0], new string[0], bases, compilersdir, scriptsdir, false, nonacc));

			foreach(string iface in new[] { "AccCompiler", "BccCompiler", "ZtBccCompiler" })
			{
				UserCompilerSpec other = Spec();
				other.Interface = iface;
				Assert.Null(UserCompilers.Validate(other, "stock_bcc", new string[0], new string[0], bases, compilersdir, scriptsdir, false, nonacc));
			}
		}

		[Fact]
		public void HeaderSetUnitesBaseAndIncludeFiles()
		{
			string inc = Path.Combine(root, "inc");
			Directory.CreateDirectory(Path.Combine(inc, "sub"));
			File.WriteAllText(Path.Combine(inc, "mylib.acs"), "");
			File.WriteAllText(Path.Combine(inc, "sub", "x.acs"), "");
			File.WriteAllText(Path.Combine(inc, "ZCOMMON.ACS"), "");

			HashSet<string> set = UserCompilers.BuildHeaderSet(new[] { "zcommon.acs", "zcommon.h.bcs" }, inc);
			Assert.Equal(Path.DirectorySeparatorChar == '/' ? 4 : 5, set.Count);
			Assert.Contains("sub/x.acs", set);
			Assert.Contains("sub" + Path.DirectorySeparatorChar + "x.acs", set);
			Assert.Contains("mylib.acs", set);
			Assert.Contains("zcommon.h.bcs", set);
			Assert.Contains("ZCommon.acs", set);

			Assert.Equal(2, UserCompilers.BuildHeaderSet(new[] { "a.acs", "b.acs" }, Path.Combine(root, "missing")).Count);
			Assert.Empty(UserCompilers.BuildHeaderSet(null, null));
		}

		[Fact]
		public void BasedOnOverlaysTheUserKeysOnTheBase()
		{
			File.WriteAllText(Path.Combine(scriptsdir, "Mixed_Case.cfg"),
				"compiler = \"zt-bcc\";\nparameters = \"%FI %FO\";\ndescription = \"Base\";\nscripttype = \"ACS\";\nkeywords\n{\n\tScript = \"Script\";\n}\n");
			Configuration user = Parse("basedon = \"mixed_case.cfg\";\ncompiler = \"user-x\";\ndescription = \"Mine\";\nparameters = \"-I \\\"/inc\\\" %FI %FO\";\n");

			Configuration merged = UserCompilers.ResolveBasedOn(user, scriptsdir);
			Assert.Equal("user-x", merged.ReadSetting("compiler", ""));
			Assert.Equal("Mine", merged.ReadSetting("description", ""));
			Assert.Equal("-I \"/inc\" %FI %FO", merged.ReadSetting("parameters", ""));
			Assert.Equal("ACS", merged.ReadSetting("scripttype", ""));
			Assert.Equal("Script", merged.ReadSetting("keywords.Script", ""));
			Assert.False(merged.SettingExists(UserCompilers.KEY_BASEDON));

			Assert.ThrowsAny<Exception>(() => UserCompilers.ResolveBasedOn(Parse("basedon = \"gone.cfg\";\n"), scriptsdir));
			Assert.ThrowsAny<Exception>(() => UserCompilers.ResolveBasedOn(Parse("compiler = \"x\";\n"), scriptsdir));
		}

		[Fact]
		public void SaveCreatesAndReplacesWithoutLeavingATempFile()
		{
			string path = Path.Combine(compilersdir, "a.cfg");
			UserCompilers.Save(Parse("x = \"1\";\n"), path);
			Assert.Equal("1", new Configuration(path, true).ReadSetting("x", ""));
			UserCompilers.Save(Parse("x = \"2\";\n"), path);
			Assert.Equal("2", new Configuration(path, true).ReadSetting("x", ""));
			Assert.Equal(new[] { path }, Directory.GetFiles(compilersdir));
		}
	}
}
