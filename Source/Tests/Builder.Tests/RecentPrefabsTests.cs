using System.IO;
using System.Reflection;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Macros;

namespace Builder.Tests
{
	[Collection("GeneralStatics")]
	public class RecentPrefabsTests
	{
		private const BindingFlags Methods = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

		private static Configuration Parse(string text)
		{
			Configuration cfg = new Configuration(true);
			Assert.True(cfg.InputConfiguration(text, true));
			return cfg;
		}

		private static string Saved(Configuration cfg)
		{
			string path = Path.Combine(Path.GetTempPath(), "recent-prefabs-" + Guid.NewGuid().ToString("N") + ".cfg");
			try
			{
				Assert.True(cfg.SaveConfiguration(path));
				return File.ReadAllText(path);
			}
			finally { File.Delete(path); }
		}

		private static RecentPrefabs Added(params string[] paths)
		{
			RecentPrefabs recent = new RecentPrefabs();
			foreach(string path in paths) recent.Add(path);
			return recent;
		}

		[Fact]
		public void AddPutsTheNewestFirstWithoutDuplicatesIgnoringCase()
		{
			RecentPrefabs recent = Added("a.dbprefab", "b.dbprefab", "c.dbprefab");
			Assert.Equal(new[] { "c.dbprefab", "b.dbprefab", "a.dbprefab" }, recent.Entries.ToArray());
			Assert.Equal("c.dbprefab", recent.First);
			recent.Add("A.DBPREFAB");
			Assert.Equal(new[] { "A.DBPREFAB", "c.dbprefab", "b.dbprefab" }, recent.Entries.ToArray());
			recent.Add("");
			recent.Add(null);
			Assert.Equal(3, recent.Entries.Count);
		}

		[Fact]
		public void ListIsCutAtTheCapacityAndRemoveDropsOneEntry()
		{
			RecentPrefabs recent = Added(Enumerable.Range(1, RecentPrefabs.CAPACITY + 4).Select(i => "p" + i).ToArray());
			Assert.Equal(RecentPrefabs.CAPACITY, recent.Entries.Count);
			Assert.Equal("p" + (RecentPrefabs.CAPACITY + 4), recent.First);
			Assert.Equal("p5", recent.Entries[RecentPrefabs.CAPACITY - 1]);
			recent.Remove("P5");
			recent.Remove("missing");
			recent.Remove(null);
			Assert.Equal(RecentPrefabs.CAPACITY - 1, recent.Entries.Count);
			Assert.DoesNotContain("p5", recent.Entries);
			Assert.Null(new RecentPrefabs().First);
		}

		// Insert Previous Prefab survives a restart only if the list comes back from the real settings file text
		[Fact]
		public void ListRoundTripsThroughTheSettingsFile()
		{
			string first = "/tmp/with \"quote\"/door.dbprefab";
			RecentPrefabs recent = Added(@"C:\Prefabs\stairs.dbprefab", "/srv/prefabs/lift.dbprefab", first);
			Configuration cfg = Parse("currentversion = 1;\n");
			recent.Write(cfg);
			RecentPrefabs back = new RecentPrefabs();
			back.Add("stale");
			back.Read(Parse(Saved(cfg)));
			Assert.Equal(recent.Entries.ToArray(), back.Entries.ToArray());
			Assert.Equal(first, back.First);
		}

		[Fact]
		public void EmptyListDeletesTheBlock()
		{
			Configuration cfg = Parse("recentprefabs { file0 = \"a\"; file1 = \"b\"; }\n");
			new RecentPrefabs().Write(cfg);
			Assert.False(cfg.SettingExists(RecentPrefabs.SETTING));
			Assert.DoesNotContain(RecentPrefabs.SETTING, Saved(cfg));

			// A shorter list leaves no stale tail behind
			cfg = Parse("recentprefabs { file0 = \"a\"; file1 = \"b\"; file2 = \"c\"; }\n");
			Added("only").Write(cfg);
			RecentPrefabs back = new RecentPrefabs();
			back.Read(Parse(Saved(cfg)));
			Assert.Equal(new[] { "only" }, back.Entries.ToArray());
		}

		// A hand-edited or damaged block must not throw at startup
		[Fact]
		public void ReadStopsAtAGapAndDropsEmptyAndDuplicateEntries()
		{
			RecentPrefabs recent = new RecentPrefabs();
			recent.Read(Parse("recentprefabs { file0 = \"a\"; file1 = \"\"; file2 = \"A\"; file3 = \"b\"; file5 = \"late\"; other = \"x\"; }\n"));
			Assert.Equal(new[] { "a", "b" }, recent.Entries.ToArray());
			recent.Read(Parse("recentprefabs { file0 = 5; file1 { nested = 1; } file2 = \"c\"; }\n"));
			Assert.Equal(new[] { "c" }, recent.Entries.ToArray());
			recent.Read(Parse("recentprefabs = 3;\n"));
			Assert.Empty(recent.Entries);
			recent.Read(Parse("currentversion = 1;\n"));
			Assert.Empty(recent.Entries);

			string many = string.Join(" ", Enumerable.Range(0, 20).Select(i => "file" + i + " = \"p" + i + "\";"));
			recent.Read(Parse("recentprefabs { " + many + " }\n"));
			Assert.Equal(Enumerable.Range(0, RecentPrefabs.CAPACITY).Select(i => "p" + i).ToArray(), recent.Entries.ToArray());
		}

		// Two wedges with the same text can't be told apart
		[Fact]
		public void LabelsAreFileNamesAndRepeatedNamesGetTheirFolder()
		{
			string a = Path.Combine("lib", "castle", "door.dbprefab");
			string b = Path.Combine("lib", "tech", "Door.dbprefab");
			string c = Path.Combine("lib", "tech", "lift.dbprefab");
			Assert.Equal(new[] { "door (castle)", "Door (tech)", "lift" }, RecentPrefabs.Labels(new[] { a, b, c }).ToArray());
			Assert.Equal(new[] { "door" }, RecentPrefabs.Labels(new[] { a }).ToArray());
			// No folder to tell them apart: the bare names stay
			Assert.Equal(new[] { "door", "door (castle)" }, RecentPrefabs.Labels(new[] { "door.dbprefab", a }).ToArray());
			Assert.Equal(new[] { "noextension" }, RecentPrefabs.Labels(new[] { "noextension" }).ToArray());
			Assert.Empty(RecentPrefabs.Labels(new string[0]));
		}

		[Fact]
		public void ListIsMachineStateAndThePickerIsNotRecorded()
		{
			Assert.Contains(RecentPrefabs.SETTING, SettingsTransfer.EXCLUDED);
			Assert.Contains("builder_insertrecentprefab", MacroRecording.NotRecordable);
			Assert.Contains("builder_insertrecentprefab", RadialMenuTests.ActionNames(typeof(CodeImp.DoomBuilder.General).Assembly));
			// The real load and save go through the list
			Assert.Contains(TexturePaletteTests.Calls(typeof(ProgramConfiguration).GetMethod("Load", Methods)), call => call.Value.Name == "Read" && call.Value.DeclaringType == typeof(RecentPrefabs));
			Assert.Contains(TexturePaletteTests.Calls(typeof(ProgramConfiguration).GetMethod("Save", Methods)), call => call.Value.Name == "Write" && call.Value.DeclaringType == typeof(RecentPrefabs));
		}

		// A cancelled ring must leave the mode and selection alone: nothing prepares a paste until a wedge is picked
		[Fact]
		public void RingOpensBeforeAnyPasteIsPrepared()
		{
			MethodInfo action = typeof(CopyPasteManager).GetMethod("InsertRecentPrefab", Methods);
			var calls = TexturePaletteTests.Calls(action);
			Assert.Contains(calls, call => call.Value.Name == "ShowChoiceRing");
			Assert.DoesNotContain(calls, call => call.Value.Name == "OnPasteBegin" || call.Value.Name == "InsertPrefabFromFile" || call.Value.Name == "DisengageVolatileMode");

			IEnumerable<MethodInfo> lambdas = typeof(CopyPasteManager).GetNestedTypes(BindingFlags.NonPublic).SelectMany(t => t.GetMethods(Methods))
				.Where(m => m.Name.Contains("InsertRecentPrefab") && m.GetMethodBody() != null);
			MethodInfo callback = lambdas.Single(m => TexturePaletteTests.Calls(m).Any(call => call.Value.Name == "InsertPrefabFromFile"));
			Assert.Contains(TexturePaletteTests.Calls(callback), call => call.Value.Name == "InsertPrefabFile");

			// Insert Previous Prefab and the ring share one paste path, which keeps the list current
			var previous = TexturePaletteTests.Calls(typeof(CopyPasteManager).GetMethod("InsertPreviousPrefab", Methods));
			Assert.Contains(previous, call => call.Value.Name == "InsertPrefabFromFile");
			var insert = TexturePaletteTests.Calls(typeof(CopyPasteManager).GetMethod("InsertPrefabFromFile", Methods));
			Assert.True(insert.First(call => call.Value.Name == "PastePrefab").Key < insert.Last(call => call.Value.Name == "Add").Key);
			Assert.Contains(insert, call => call.Value.Name == "Remove");
		}
	}
}
