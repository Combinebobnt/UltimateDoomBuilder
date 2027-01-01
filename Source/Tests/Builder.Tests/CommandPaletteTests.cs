using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Windows;
using Xunit;
using UdbAction = CodeImp.DoomBuilder.Actions.Action;

namespace Builder.Tests
{
	// The command palette's Find Command ranking, availability check and its one activation path
	public class CommandSearchTests
	{
		private static CommandEntry E(string id, string title, string path = "", string[] keys = null, string desc = "", string[] aliases = null, bool enabled = true, string reason = "")
		{
			return new CommandEntry { Id = id, Title = title, Path = path, Keys = keys ?? new string[0], Description = desc, Aliases = aliases ?? new string[0], Enabled = enabled, Reason = reason };
		}

		private static string[] Ids(string query, IList<CommandEntry> entries, IList<string> recent = null)
		{
			return CommandSearch.Rank(query, entries, recent ?? new string[0]).Select(m => m.Entry.Id).ToArray();
		}

		[Fact]
		public void WordPrefixQueryPutsOpenMapFirst()
		{
			var entries = new[] { E("palette", "Open Command Palette"), E("open", "Open Map") };
			Assert.Equal(new[] { "open", "palette" }, Ids("op ma", entries));
		}

		[Fact]
		public void EveryWordMustHitButMayHitDifferentFields()
		{
			var entries = new[] { E("open", "Open Map", "File"), E("grid", "Grid Setup", "View") };
			Assert.Equal(new[] { "open" }, Ids("file open", entries));
			Assert.Empty(Ids("open zebra", entries));
			Assert.Equal(new[] { "grid" }, Ids("setup", entries));
		}

		[Fact]
		public void FuzzyRunRuleFindsBrightmapButNotScatteredLetters()
		{
			Assert.Single(Ids("brmap", new[] { E("b", "Brightmap") }));
			Assert.Empty(Ids("glow", new[] { E("m", "Merge Layer Down") }));
			Assert.Null(CommandSearch.FuzzyRuns("glow", "merge layer down"));
			Assert.Null(CommandSearch.FuzzyRuns(new string('a', CommandSearch.MAX_TOKEN + 1), new string('a', 200)));
		}

		[Fact]
		public void OrderedTitleHitsBeatLooseFuzzyHits()
		{
			// ActionSearch's own examples stay found, ahead of a looser match
			var entries = new[] { E("loose", "Toggle classic"), E("ordered", "Toggle Assist Mode") };
			Assert.Equal(new[] { "ordered", "loose" }, Ids("tassi", entries));
			Assert.False(ActionSearch.Match("Toggle classic", "tassi"));
			Assert.Single(Ids("le cl", new[] { E("classic", "Toggle classic rendering") }));
		}

		[Theory]
		[InlineData("colour", "Color Balance")]
		[InlineData("color", "Recolour Sector")]
		[InlineData("center", "Centre View")]
		[InlineData("grey", "Gray Things")]
		public void SpellingsFold(string query, string title)
		{
			Assert.Single(Ids(query, new[] { E("x", title) }));
		}

		[Theory]
		[InlineData("ctrl+-", "Ctrl+-")]
		[InlineData("ctrl+=", "Ctrl + =")]
		[InlineData("shift+.", "Shift+.")]
		[InlineData("f5", "F5")]
		public void WholeKeysMatchWithPunctuationKept(string query, string key)
		{
			Assert.Single(Ids(query, new[] { E("x", "Zoom Thing", keys: new[] { key }) }));
		}

		[Fact]
		public void AlternateOnlyAndReboundKeysAreListed()
		{
			Configuration cfg = new Configuration();
			cfg.InputConfiguration("test { }");
			UdbAction action = new UdbAction(cfg, "builder_test", "test", 0, (int)Keys.F5);
			Assert.Equal(new[] { UdbAction.GetShortcutKeyDesc((int)Keys.F5) }, MainForm.ActionKeyDescriptions(action));

			// The live binding, not the default
			typeof(UdbAction).GetMethod("SetShortcutKeys", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(action, new object[] { (int)Keys.F6, 0 });
			Assert.Equal(new[] { UdbAction.GetShortcutKeyDesc((int)Keys.F6) }, MainForm.ActionKeyDescriptions(action));
		}

		[Fact]
		public void AliasFindsAndExplainsTheHit()
		{
			var entries = new[] { E("builder_preferences", "Preferences", aliases: new[] { "settings", "options" }) };
			List<CommandMatch> found = CommandSearch.Rank("settings", entries, null);
			Assert.Single(found);
			Assert.Equal("settings", found[0].Alias);
			Assert.Equal("", CommandSearch.Rank("pref", entries, null)[0].Alias);

			// A whole alias beats a later title word, so Preferences comes before Export Settings
			var both = new[] { E("builder_exportsettings", "Export Settings"), entries[0] };
			Assert.Equal("builder_preferences", Ids("settings", both)[0]);
		}

		[Fact]
		public void EveryAliasKeyIsARealAction()
		{
			HashSet<string> names = new HashSet<string>(RadialMenuTests.ActionNames(typeof(MainForm).Assembly));
			foreach(string id in CommandSearch.Aliases.Keys) Assert.True(names.Contains(id), id);
		}

		[Fact]
		public void DuplicateTitlesStayDistinctInStableOrder()
		{
			var entries = new[] { E("b_plugin", "Do Thing", "B"), E("a_plugin", "Do Thing", "A") };
			Assert.Equal(new[] { "a_plugin", "b_plugin" }, Ids("do thing", entries));
			Assert.Equal(new[] { "a_plugin", "b_plugin" }, Ids("", entries));
		}

		[Fact]
		public void TiesGoToRecentThenRunnable()
		{
			var entries = new[] { E("b", "Same Words"), E("a", "Same Words", enabled: false), E("c", "Same Words") };
			Assert.Equal(new[] { "c", "b", "a" }, Ids("same", entries, new[] { "c" }));
		}

		[Fact]
		public void HistoryKeepsFiveNewestAndEmptyQueryListsThemFirst()
		{
			CommandHistory history = new CommandHistory();
			foreach(string id in new[] { "one", "two", "three", "four", "five", "six" }) history.Promote(id);
			Assert.Equal(new[] { "six", "five", "four", "three", "two" }, history.Ids.ToArray());
			history.Promote("four");
			Assert.Equal(new[] { "four", "six", "five", "three", "two" }, history.Ids.ToArray());

			// A recent command a plugin no longer provides is skipped; a disabled one stays with its reason
			var entries = new[] { E("zeta", "Zeta"), E("six", "Six", enabled: false, reason: "Open a map first"), E("alpha", "Alpha"), E("four", "Four") };
			Assert.Equal(new[] { "four", "six", "alpha", "zeta" }, Ids("", entries, history.Ids));
		}

		[Fact]
		public void SpansMapToTheTitle()
		{
			List<int[]> spans = CommandSearch.MatchSpans("op ma", "Open Map");
			Assert.Equal(new[] { 0, 2 }, spans[0]);
			Assert.Equal(new[] { 5, 7 }, spans[1]);
			Assert.Empty(CommandSearch.MatchSpans("op", "&Open"));
		}

		[Fact]
		public void RankingTheFullRegistryStaysFast()
		{
			List<CommandEntry> entries = new List<CommandEntry>();
			foreach(string id in RadialMenuTests.ActionNames(typeof(MainForm).Assembly))
				entries.Add(E(id, id.Replace("builder_", "").Replace("_", " ") + " toggle the thing", "Category Name", new[] { "Ctrl+Shift+F" }, "A long description of what this does"));
			while(entries.Count < 800) entries.Add(E("p" + entries.Count, "Plugin Command " + entries.Count, "Plugin", null, "Something"));
			string paste = "toggle the long thing qqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqq";
			var watch = System.Diagnostics.Stopwatch.StartNew();
			for(int i = 1; i <= paste.Length; i += 4) CommandSearch.Rank(paste.Substring(0, i), entries, null);
			Assert.True(watch.ElapsedMilliseconds < 5000, "took " + watch.ElapsedMilliseconds + " ms");
		}
	}

	[Collection("GeneralStatics")]
	public class CommandAvailabilityTests
	{
		private static UdbAction Act(string name, bool begin, bool end)
		{
			Configuration cfg = new Configuration();
			cfg.InputConfiguration("test { }");
			UdbAction a = new UdbAction(cfg, name, "test", 0, 0);
			ActionDelegate d = delegate { };
			if(begin) typeof(UdbAction).GetMethod("BindBegin", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(a, new object[] { d });
			if(end) typeof(UdbAction).GetMethod("BindEnd", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(a, new object[] { d });
			return a;
		}

		private static List<MainForm.MenuRoute> Route(string name, bool enabled, bool parentvisible = true, bool parentenabled = true)
		{
			ToolStripMenuItem item = new ToolStripMenuItem("Item") { Tag = name, Enabled = enabled };
			ToolStripMenuItem sub = new ToolStripMenuItem("&Sub...", null, item) { Enabled = parentenabled };
			ToolStripMenuItem top = new ToolStripMenuItem("&Edit", null, sub) { Visible = parentvisible };
			ToolStrip strip = new MenuStrip();
			strip.Items.Add(top);
			return MainForm.CollectMenuRoutes(strip.Items)[name];
		}

		[Fact]
		public void UnboundEndOnlyAndMissing()
		{
			Assert.Equal(MainForm.REASON_MODE, MainForm.CommandUnavailableReason(null, true, null));
			Assert.Equal(MainForm.REASON_MODE, MainForm.CommandUnavailableReason(Act("buildermodes_x", false, false), true, null));
			Assert.Equal(MainForm.REASON_NO_MAP, MainForm.CommandUnavailableReason(Act("buildermodes_x", false, false), false, null));
			Assert.Null(MainForm.CommandUnavailableReason(Act("buildermodes_x", false, true), true, null));
		}

		[Fact]
		public void BoundButMenuDisabledIsUnavailableWithAProvenReason()
		{
			Assert.Equal(MainForm.REASON_CONTEXT, MainForm.CommandUnavailableReason(Act("builder_x", true, false), true, Route("builder_x", false)));
			Assert.Equal("Nothing to undo", MainForm.CommandUnavailableReason(Act("builder_undo", true, false), true, Route("builder_undo", false)));

			// A disabled parent menu vetoes too; a hidden one is no route at all, so it doesn't veto
			Assert.Equal(MainForm.REASON_CONTEXT, MainForm.CommandUnavailableReason(Act("builder_x", true, false), true, Route("builder_x", true, true, false)));
			Assert.Null(MainForm.CommandUnavailableReason(Act("builder_x", true, false), true, Route("builder_x", false, false)));
		}

		[Fact]
		public void ClosedSubmenuStillCountsAndPathDropsMnemonics()
		{
			List<MainForm.MenuRoute> route = Route("builder_x", true);
			Assert.True(route[0].Runnable);
			Assert.Equal("Edit > Sub", route[0].Path);
			Assert.Null(MainForm.CommandUnavailableReason(Act("builder_x", true, false), true, route));
		}

		[Fact]
		public void WithoutAMapOnlyCoreCommandsWithAShownMenuEntryRun()
		{
			Assert.Null(MainForm.CommandUnavailableReason(Act("builder_openmap", true, false), false, Route("builder_openmap", true)));
			Assert.Equal(MainForm.REASON_NO_MAP, MainForm.CommandUnavailableReason(Act("builder_savemap", true, false), false, null));
			Assert.Equal(MainForm.REASON_NO_MAP, MainForm.CommandUnavailableReason(Act("someplugin_x", true, false), false, Route("someplugin_x", true)));
			Assert.Equal(MainForm.REASON_CONTEXT, MainForm.CommandUnavailableReason(Act("builder_x", true, false), false, Route("builder_x", false)));

			// In a map a plugin item's possibly stale menu state doesn't veto; its handler validates
			Assert.Null(MainForm.CommandUnavailableReason(Act("someplugin_x", true, false), true, Route("someplugin_x", false)));

			// With a map a bound command with no menu entry is not vetoed
			Assert.Null(MainForm.CommandUnavailableReason(Act("someplugin_x", true, false), true, null));
		}
	}

	[Collection("WindowsUI")]
	public class CommandPaletteActivationTests
	{
		private sealed class FakeHost : ICommandPaletteHost
		{
			public List<CommandEntry> Entries = new List<CommandEntry>();
			public Dictionary<string, CommandEntry> Live = new Dictionary<string, CommandEntry>();
			public List<string> Dispatched = new List<string>();
			public Control Editor;
			public bool CountBreak = true;
			public int Breaks, Resumes, Releases;

			public IList<CommandEntry> SnapshotCommands() { return Entries; }
			public CommandEntry ResolveCommand(string id) { CommandEntry e; return Live.TryGetValue(id, out e) ? e : null; }
			public void DispatchCommand(string id) { Dispatched.Add(id); }
			public void FocusEditor() { Editor.Focus(); }
			public bool BreakMouseInput() { Breaks++; return CountBreak; }
			public void ResumeMouseInput() { Resumes++; }
			public void ReleaseKeys() { Releases++; }
			public Rectangle DisplayBounds { get { return new Rectangle(0, 0, 800, 600); } }
		}

		private static void Pump(int ms = 50)
		{
			DateTime end = DateTime.Now.AddMilliseconds(ms);
			do { Application.DoEvents(); Thread.Sleep(5); } while(DateTime.Now < end);
		}

		private static CommandEntry E(string id, string title, bool enabled = true)
		{
			return new CommandEntry { Id = id, Title = title, Path = "Test", Enabled = enabled, Reason = enabled ? "" : "Open a map first" };
		}

		private static void Run(System.Action<Form, FakeHost, CommandPaletteControl> body)
		{
			using(Form form = new Form { Size = new Size(820, 640), StartPosition = FormStartPosition.Manual, Location = new Point(0, 0) })
			{
				TextBox editor = new TextBox { Location = new Point(10, 500) };
				form.Controls.Add(editor);
				FakeHost host = new FakeHost { Editor = editor };
				host.Entries.Add(E("builder_openmap", "Open Map"));
				host.Entries.Add(E("builder_savemap", "Save Map", false));
				host.Entries.Add(E("builder_stale", "Stale Thing"));
				foreach(CommandEntry e in host.Entries) host.Live[e.Id] = e;
				CommandPaletteControl palette = new CommandPaletteControl(host);
				form.Controls.Add(palette);
				form.Show();
				Pump();
				palette.Open();
				Pump();
				body(form, host, palette);
			}
		}

		private static void Key(CommandPaletteControl palette, Keys key)
		{
			MethodInfo m = typeof(CommandPaletteControl).GetMethod("commandsearch_KeyDown", BindingFlags.Instance | BindingFlags.NonPublic);
			m.Invoke(palette, new object[] { palette.SearchBox, new KeyEventArgs(key) });
		}

		private static void Click(CommandPaletteControl palette, Point p)
		{
			MethodInfo m = typeof(CommandPaletteControl).GetMethod("commandlist_MouseClick", BindingFlags.Instance | BindingFlags.NonPublic);
			m.Invoke(palette, new object[] { palette.List, new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0) });
		}

		private static int IndexOf(CommandPaletteControl palette, string id)
		{
			for(int i = 0; i < palette.Matches.Count; i++) if(palette.Matches[i].Entry.Id == id) return i;
			return -1;
		}

		[Fact]
		public void EnterRunsOnceAndClosesAndReturnsFocus()
		{
			Run((form, host, palette) =>
			{
				Assert.True(palette.Visible);
				Assert.True(palette.OwnsKeys);
				palette.Query = "op ma";
				Key(palette, Keys.Enter);
				Pump();
				Assert.Equal(new[] { "builder_openmap" }, host.Dispatched.ToArray());
				Assert.False(palette.IsOpen);
				Assert.False(palette.Visible);
				Assert.True(host.Editor.Focused);
				Assert.Equal("builder_openmap", palette.History.Ids[0]);

				// The release and auto-repeat of Enter never reach the editor; the next key does
				Assert.True(palette.SwallowKeyDown(Keys.Enter));
				Assert.True(palette.ConsumeKeyUp(Keys.Enter));
				Assert.False(palette.ConsumeKeyUp(Keys.Enter));
				Assert.False(palette.SwallowKeyDown(Keys.V));
				Assert.Equal(1, host.Breaks);
				Assert.Equal(1, host.Resumes);
			});
		}

		[Fact]
		public void DisabledRowStaysOpenWithItsReasonAndNeverRuns()
		{
			Run((form, host, palette) =>
			{
				palette.Query = "save";
				Key(palette, Keys.Enter);
				Assert.Empty(host.Dispatched);
				Assert.True(palette.IsOpen);
				Assert.Equal("save", palette.Query);
				Assert.Equal("Open a map first", palette.Message);
				Assert.Empty(palette.History.Ids);
			});
		}

		[Fact]
		public void StaleResultIsRecheckedBeforeDispatch()
		{
			Run((form, host, palette) =>
			{
				palette.Query = "stale";
				host.Live["builder_stale"] = E("builder_stale", "Stale Thing", false);
				Key(palette, Keys.Enter);
				Assert.Empty(host.Dispatched);
				Assert.True(palette.IsOpen);

				host.Live.Remove("builder_stale");
				Key(palette, Keys.Enter);
				Assert.Empty(host.Dispatched);
				Assert.Equal(CommandPaletteControl.GONE, palette.Message);
				Assert.Empty(palette.History.Ids);
			});
		}

		[Fact]
		public void NoResultsBlankAreaAndEscapeRunNothing()
		{
			Run((form, host, palette) =>
			{
				palette.Query = "zzzzqqq";
				Assert.Empty(palette.Matches);
				Assert.Equal(CommandPaletteControl.NO_RESULTS, palette.Message);
				Key(palette, Keys.Enter);
				Key(palette, Keys.Down);
				Assert.Empty(host.Dispatched);

				palette.Query = "";
				Click(palette, new Point(5, palette.List.Items.Count * palette.List.ItemHeight + 500));
				Assert.Empty(host.Dispatched);
				Assert.True(palette.IsOpen);

				Key(palette, Keys.Escape);
				Pump();
				Assert.Empty(host.Dispatched);
				Assert.False(palette.Visible);
				Assert.True(host.Editor.Focused);
				Assert.True(palette.ConsumeKeyUp(Keys.Escape));
				Assert.Equal(1, host.Resumes);
			});
		}

		[Fact]
		public void RowClickRunsOnceAndCloses()
		{
			Run((form, host, palette) =>
			{
				int index = IndexOf(palette, "builder_openmap");
				Rectangle r = palette.List.GetItemRectangle(index);
				Click(palette, new Point(r.X + 5, r.Y + r.Height / 2));
				Pump(100);
				Assert.Equal(new[] { "builder_openmap" }, host.Dispatched.ToArray());
				Assert.False(palette.IsOpen);
			});
		}

		[Fact]
		public void FocusLeavingClosesWithoutRunningOrStealingFocus()
		{
			Run((form, host, palette) =>
			{
				palette.List.Focus(); // a row click focuses the list: still inside, stays open
				Pump();
				Assert.True(palette.IsOpen);

				host.Editor.Focus();
				Pump();
				Assert.False(palette.IsOpen);
				Assert.False(palette.Visible);
				Assert.True(host.Editor.Focused);
				Assert.Empty(host.Dispatched);
				Assert.Equal(1, host.Resumes);
			});
		}

		[Fact]
		public void FocusedListStillTakesEscapeAndHandsTypingBack()
		{
			Run((form, host, palette) =>
			{
				palette.List.Focus();
				Pump();
				Assert.True(palette.SearchBox.Focused);
				MethodInfo m = typeof(CommandPaletteControl).GetMethod("commandsearch_KeyDown", BindingFlags.Instance | BindingFlags.NonPublic);
				m.Invoke(palette, new object[] { palette.List, new KeyEventArgs(Keys.Escape) });
				Assert.False(palette.IsOpen);
				Assert.True(palette.SwallowKeyDown(Keys.Escape));
				palette.ForgetCloseKey();
				Assert.False(palette.SwallowKeyDown(Keys.Escape));
			});
		}

		[Fact]
		public void TitleSegmentsKeepTheirEdgeSpaces()
		{
			using(Bitmap bmp = new Bitmap(10, 10))
			using(Graphics g = Graphics.FromImage(bmp))
			using(Font font = new Font(FontFamily.GenericSansSerif, 9f))
			{
				TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
				int plain = CommandPaletteControl.SegmentWidth(g, "Export", font, flags);
				Assert.True(CommandPaletteControl.SegmentWidth(g, "Export ", font, flags) > plain);
				Assert.True(CommandPaletteControl.SegmentWidth(g, " Export", font, flags) > plain);
				Assert.True(CommandPaletteControl.SegmentWidth(g, " ", font, flags) > 0);
			}
		}

		[Fact]
		public void ReopenIsIdempotentAndUncountedBreaksAreNotResumed()
		{
			Run((form, host, palette) =>
			{
				palette.Open();
				Assert.Equal(1, host.Breaks);
				Key(palette, Keys.Escape);
				Assert.Equal(1, host.Resumes);
				palette.Close(true);
				Assert.Equal(1, host.Resumes);

				host.CountBreak = false;
				palette.Open();
				Key(palette, Keys.Escape);
				Assert.Equal(2, host.Breaks);
				Assert.Equal(1, host.Resumes);
				Assert.True(host.Releases >= 1);
			});
		}

		[Fact]
		public void UpDownWrapAndPagesClamp()
		{
			Run((form, host, palette) =>
			{
				int count = palette.Matches.Count;
				Assert.Equal(0, palette.SelectedIndex);
				Key(palette, Keys.Up);
				Assert.Equal(count - 1, palette.SelectedIndex);
				Key(palette, Keys.Down);
				Assert.Equal(0, palette.SelectedIndex);
				Key(palette, Keys.PageDown);
				Assert.Equal(count - 1, palette.SelectedIndex);
				Key(palette, Keys.PageUp);
				Assert.Equal(0, palette.SelectedIndex);
			});
		}
	}
}
