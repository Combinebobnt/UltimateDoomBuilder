using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.IO;
using Xunit;
using UdbAction = CodeImp.DoomBuilder.Actions.Action;

namespace Builder.Tests
{
	[Collection("GeneralStatics")]
	public class CursorUnlockMigrationTests
	{
		private const string OLD = "builder_togglevisualcursor";
		private const string NEW = "builder_unlockcursor";
		private const int Z = 90;
		private const int CtrlZ = 0x20000 | Z;

		private static Configuration Parse(string text)
		{
			Configuration cfg = new Configuration();
			cfg.InputConfiguration(text);
			Assert.False(cfg.ErrorResult);
			return cfg;
		}

		private static void AssertKeys(Configuration cfg, int primary, int alternate)
		{
			Assert.False(cfg.SettingExists("shortcuts." + OLD));
			Assert.False(cfg.SettingExists("shortcutsalt." + OLD));
			int p, a;
			ActionManager.ReadKeys(cfg, NEW, out p, out a);
			Assert.Equal(primary, p);
			Assert.Equal(alternate, a);
		}

		[Fact]
		public void OldKeysMoveToTheNewAction()
		{
			Configuration cfg = Parse("shortcuts { " + OLD + " = 90; } shortcutsalt { " + OLD + " = 77; }");
			ActionManager.MigrateRenamedShortcuts(cfg);
			AssertKeys(cfg, Z, 77);
		}

		// A pre-rename export imported over a post-rename config: the new keys were saved unbound
		[Fact]
		public void OldKeysWinOverSavedNewKeys()
		{
			Configuration cfg = Parse("shortcuts { " + OLD + " = 90; " + NEW + " = 0; } shortcutsalt { " + NEW + " = 66; }");
			ActionManager.MigrateRenamedShortcuts(cfg);
			AssertKeys(cfg, Z, 0);
		}

		[Fact]
		public void WithoutOldKeysNothingChanges()
		{
			Configuration cfg = Parse("shortcuts { " + NEW + " = 66; } shortcutsalt { " + NEW + " = 67; }");
			ActionManager.MigrateRenamedShortcuts(cfg);
			AssertKeys(cfg, 66, 67);
		}

		// Fresh install: Z lands on Unlock Cursor, and Ctrl+Z stays Undo only
		[Fact]
		public void DefaultsGiveZToUnlockCursorButNotCtrlZ()
		{
			Configuration defaults = new Configuration();
			Assert.True(defaults.LoadConfiguration(DefaultSettingsPath()));
			List<UdbAction> actions = new List<UdbAction>();
			foreach(Assembly asm in new[] { typeof(General).Assembly, typeof(CodeImp.DoomBuilder.BuilderModes.BuilderPlug).Assembly })
				actions.AddRange(LoadActions(asm, defaults));
			ActionManager.ApplyDefaultShortcutKeys(actions);

			UdbAction unlock = actions.Single(a => a.Name == NEW);
			UdbAction undo = actions.Single(a => a.Name == "builder_undo");
			Assert.Equal(Z, unlock.ShortcutKey);
			Assert.True(undo.UsesKey(CtrlZ, undo.ShortcutMask));
			Assert.False(unlock.UsesKey(CtrlZ, unlock.ShortcutMask));
		}

		private static IEnumerable<UdbAction> LoadActions(Assembly asm, Configuration settings)
		{
			string res = asm.GetManifestResourceNames().Single(n => n.EndsWith(".Actions.cfg", StringComparison.OrdinalIgnoreCase));
			Configuration cfg = new Configuration();
			using(StreamReader reader = new StreamReader(asm.GetManifestResourceStream(res)))
				cfg.InputConfiguration(reader.ReadToEnd());
			Assert.False(cfg.ErrorResult);
			string prefix = asm.GetName().Name.ToLowerInvariant() + "_";
			foreach(DictionaryEntry e in cfg.Root)
			{
				string shortname = e.Key.ToString();
				if(shortname == "categories" || cfg.ReadSetting(shortname + ".debugonly", false)) continue;
				int primary, alternate;
				ActionManager.ReadKeys(settings, prefix + shortname, out primary, out alternate);
				yield return new UdbAction(cfg, prefix + shortname, shortname, primary, alternate);
			}
		}

		private static string DefaultSettingsPath()
		{
			foreach(string start in new[] { typeof(General).Assembly.Location, typeof(CursorUnlockMigrationTests).Assembly.Location })
				for(DirectoryInfo d = new FileInfo(start).Directory; d != null; d = d.Parent)
				{
					string p = Path.Combine(d.FullName, "Assets", "Common", "UDBuilder.default.cfg");
					if(File.Exists(p)) return p;
				}
			Assert.True(false, "Assets/Common/UDBuilder.default.cfg not found above the test binaries");
			return null;
		}
	}
}
