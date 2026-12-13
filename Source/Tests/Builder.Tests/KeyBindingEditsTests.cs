using System.Collections.Generic;
using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.IO;
using Xunit;
using UdbAction = CodeImp.DoomBuilder.Actions.Action;

namespace Builder.Tests
{
	public class KeyBindingEditsTests
	{
		private const int A = 65;
		private const int B = 66;
		private const int X = 88;
		private const int Shift = 0x10000;
		private const int Control = 0x20000;
		private const int All = ~0;

		private static KeyBindingEdits Create()
		{
			KeyBindingEdits edits = new KeyBindingEdits();
			edits.Add("one", A, 0, A, 0, All);
			edits.Add("two", X, B, 0, 0, All);
			return edits;
		}

		[Fact]
		public void DefaultIsThePrimaryDefaultWithNoAlternate()
		{
			KeyBindingEdits edits = Create();
			Assert.True(edits.IsDefault("one"));
			Assert.False(edits.IsDefault("two"));
			Assert.Equal(1, edits.NonDefaultCount);
			Assert.False(edits.CanUndo);
		}

		[Fact]
		public void DefaultIsMaskedLikeTheActionKeys()
		{
			KeyBindingEdits edits = new KeyBindingEdits();
			edits.Add("s", A, 0, A | Shift, 0, ~Shift);
			Assert.True(edits.IsDefault("s"));
		}

		[Fact]
		public void ResetRestoresDefaultAndUndoRevertsIt()
		{
			KeyBindingEdits edits = Create();
			Assert.True(edits.Reset("two"));
			Assert.Equal(0, edits.GetKey("two", 1));
			Assert.Equal(0, edits.GetKey("two", 2));
			Assert.True(edits.IsDefault("two"));
			Assert.False(edits.Reset("two"));

			Assert.Equal(new List<string> { "two" }, edits.Undo());
			Assert.Equal(X, edits.GetKey("two", 1));
			Assert.Equal(B, edits.GetKey("two", 2));
			Assert.False(edits.CanUndo);
		}

		[Fact]
		public void ResetAllIsOneUndoStep()
		{
			KeyBindingEdits edits = Create();
			edits.SetKey("one", 1, X, false);
			Assert.Equal(2, edits.NonDefaultCount);

			List<string> changed = edits.ResetAll();
			changed.Sort();
			Assert.Equal(new List<string> { "one", "two" }, changed);
			Assert.Equal(0, edits.NonDefaultCount);

			edits.Undo();
			Assert.Equal(X, edits.GetKey("one", 1));
			Assert.Equal(X, edits.GetKey("two", 1));
			edits.Undo();
			Assert.Equal(A, edits.GetKey("one", 1));
			Assert.False(edits.CanUndo);
		}

		[Fact]
		public void UndoStepsBackOneEditAtATime()
		{
			KeyBindingEdits edits = Create();
			edits.SetKey("one", 1, 0, false);
			edits.SetKey("one", 2, B, false);
			edits.Undo();
			Assert.Equal(0, edits.GetKey("one", 1));
			Assert.Equal(0, edits.GetKey("one", 2));
			edits.Undo();
			Assert.Equal(A, edits.GetKey("one", 1));
			Assert.Empty(edits.Undo());
		}

		[Fact]
		public void UnchangedEditsLeaveNoUndoStep()
		{
			KeyBindingEdits edits = Create();
			Assert.False(edits.SetKey("one", 1, A, false));
			Assert.False(edits.SetKey("one", 1, A, true));
			edits.EndTyping("one", 1);
			Assert.False(edits.CanUndo);
		}

		[Fact]
		public void TypedModifierPressesMergeIntoOneStep()
		{
			KeyBindingEdits edits = Create();
			edits.SetKey("one", 1, Control | 17, true);
			edits.SetKey("one", 1, Control | X, true);
			edits.EndTyping("one", 1);
			Assert.Equal(Control | X, edits.GetKey("one", 1));

			edits.Undo();
			Assert.Equal(A, edits.GetKey("one", 1));
			Assert.False(edits.CanUndo);
		}

		[Fact]
		public void TypingBackToTheOriginalKeyDropsTheStep()
		{
			KeyBindingEdits edits = Create();
			edits.SetKey("one", 1, B, true);
			edits.SetKey("one", 1, A, true);
			edits.EndTyping("one", 1);
			Assert.False(edits.CanUndo);
		}

		[Fact]
		public void TypedDuplicateIsClearedInTheSameStep()
		{
			KeyBindingEdits edits = Create();
			edits.SetKey("two", 1, B, true);
			Assert.Equal(B, edits.GetKey("two", 2));
			Assert.True(edits.EndTyping("two", 1));
			Assert.Equal(B, edits.GetKey("two", 1));
			Assert.Equal(0, edits.GetKey("two", 2));

			edits.Undo();
			Assert.Equal(X, edits.GetKey("two", 1));
			Assert.Equal(B, edits.GetKey("two", 2));
			Assert.False(edits.CanUndo);
		}

		[Fact]
		public void ChosenDuplicateIsClearedImmediately()
		{
			KeyBindingEdits edits = Create();
			edits.SetKey("two", 2, X, false);
			Assert.Equal(0, edits.GetKey("two", 1));
			Assert.Equal(X, edits.GetKey("two", 2));
			edits.Undo();
			Assert.Equal(X, edits.GetKey("two", 1));
			Assert.Equal(B, edits.GetKey("two", 2));
		}

		[Fact]
		public void AnotherEditEndsTheTypingStep()
		{
			KeyBindingEdits edits = Create();
			edits.SetKey("one", 1, B, true);
			edits.Reset("two");
			edits.SetKey("one", 1, X, true);
			edits.EndTyping("one", 1);

			edits.Undo();
			Assert.Equal(B, edits.GetKey("one", 1));
			edits.Undo();
			Assert.Equal(X, edits.GetKey("two", 1));
			edits.Undo();
			Assert.Equal(A, edits.GetKey("one", 1));
		}

		[Fact]
		public void KeysAreMasked()
		{
			KeyBindingEdits edits = new KeyBindingEdits();
			edits.Add("s", A, 0, A, 0, ~Shift);
			edits.SetKey("s", 1, B | Shift, false);
			Assert.Equal(B, edits.GetKey("s", 1));
		}

		[Fact]
		public void ResetRestoresADefaultAlternate()
		{
			KeyBindingEdits edits = new KeyBindingEdits();
			edits.Add("d", A, B, A, B, All);
			Assert.True(edits.IsDefault("d"));
			edits.SetKey("d", 2, 0, false);
			Assert.False(edits.IsDefault("d"));
			Assert.True(edits.Reset("d"));
			Assert.Equal(B, edits.GetKey("d", 2));
		}

		[Fact]
		public void PairsThatSaveAsTheDefaultCountAsDefault()
		{
			KeyBindingEdits edits = Create();
			// Typing the primary's key into the alternate clears the primary, leaving (0, A).
			edits.SetKey("one", 2, A, true);
			edits.EndTyping("one", 2);
			Assert.Equal(0, edits.GetKey("one", 1));
			Assert.Equal(A, edits.GetKey("one", 2));
			Assert.True(edits.IsDefault("one"));
		}

		[Fact]
		public void EndingTypingWithoutLeaveStillClearsTheDuplicate()
		{
			KeyBindingEdits edits = Create();
			edits.SetKey("two", 1, B, true);
			Assert.True(edits.IsTyping("two", 1));
			Assert.Equal("two", edits.EndTyping());
			Assert.Equal(0, edits.GetKey("two", 2));
			Assert.False(edits.IsTyping("two", 1));

			edits.Undo();
			Assert.Equal(X, edits.GetKey("two", 1));
			Assert.Equal(B, edits.GetKey("two", 2));
		}

		[Fact]
		public void TypingIntoAnotherActionClosesTheFirstStep()
		{
			KeyBindingEdits edits = Create();
			edits.SetKey("two", 1, B, true);
			edits.SetKey("one", 1, X, true);
			Assert.Equal(0, edits.GetKey("two", 2));
			edits.EndTyping("one", 1);
			edits.Undo();
			edits.Undo();
			Assert.Equal(X, edits.GetKey("two", 1));
			Assert.Equal(B, edits.GetKey("two", 2));
		}

		private static UdbAction CreateAction(string name, string options, int key = 0, int altkey = 0)
		{
			Configuration cfg = new Configuration();
			cfg.InputConfiguration(name + " { " + options + " }");
			Assert.False(cfg.ErrorResult);
			return new UdbAction(cfg, "builder_" + name, name, key, altkey);
		}

		[Fact]
		public void ShippedKeysMatchWhatStartupBinds()
		{
			Configuration shipped = new Configuration();
			shipped.InputConfiguration("shortcuts { builder_a = 13; builder_b = 0; builder_d = 27; builder_g = 0; builder_h = 40; }"
				+ " shortcutsalt { builder_c = 30; builder_g = 31; builder_h = 40; }");
			Assert.False(shipped.ErrorResult);
			string[][] specs =
			{
				new[] { "a", "default = 14;" },
				new[] { "b", "default = 15;" },
				new[] { "c", "default = 13;" },
				new[] { "x", "default = 27;" },
				new[] { "y", "default = 50;" },
				new[] { "z", "default = 50;" },
				new[] { "g", "" },
				new[] { "h", "" },
				new[] { "s", "default = 196691; disregardshift = true;" },
			};

			List<UdbAction> computed = new List<UdbAction>();
			List<UdbAction> started = new List<UdbAction>();
			foreach(string[] s in specs)
			{
				computed.Add(CreateAction(s[0], s[1]));
				int key, altkey;
				ActionManager.ReadKeys(shipped, "builder_" + s[0], out key, out altkey);
				started.Add(CreateAction(s[0], s[1], key, altkey));
			}
			ActionManager.ApplyDefaultShortcutKeys(started);

			Dictionary<string, int[]> keys = ActionManager.GetShippedKeys(shipped, computed);
			foreach(UdbAction a in started)
				Assert.Equal(new[] { a.ShortcutKey, a.AlternateShortcutKey }, keys[a.Name]);
		}

		[Fact]
		public void ShippedSettingsKeysWinOverActionsCfgDefault()
		{
			Configuration shipped = new Configuration();
			shipped.InputConfiguration("shortcuts { builder_listed = 27; builder_unbound = 0; builder_paired = 65; }"
				+ " shortcutsalt { builder_paired = 66; }");
			Assert.False(shipped.ErrorResult);
			List<UdbAction> actions = new List<UdbAction>
			{
				CreateAction("listed", "default = 13;"),
				CreateAction("unbound", "default = 14;"),
				CreateAction("paired", ""),
				CreateAction("unlisted", "default = 13;"),
			};

			Dictionary<string, int[]> keys = ActionManager.GetShippedKeys(shipped, actions);
			Assert.Equal(new[] { 27, 0 }, keys["builder_listed"]);
			Assert.Equal(new[] { 0, 0 }, keys["builder_unbound"]);
			Assert.Equal(new[] { 65, 66 }, keys["builder_paired"]);
			Assert.Equal(new[] { 13, 0 }, keys["builder_unlisted"]);

			keys = ActionManager.GetShippedKeys(null, actions);
			Assert.Equal(new[] { 13, 0 }, keys["builder_listed"]);
			Assert.Equal(new[] { 14, 0 }, keys["builder_unbound"]);
		}

		[Fact]
		public void UnlistedDefaultTakenByAnotherActionIsUnbound()
		{
			Configuration shipped = new Configuration();
			shipped.InputConfiguration("shortcuts { builder_owner = 13; }");
			List<UdbAction> actions = new List<UdbAction>
			{
				CreateAction("first", "default = 20;"),
				CreateAction("owner", ""),
				CreateAction("clash", "default = 13;"),
				CreateAction("second", "default = 20;"),
			};

			Dictionary<string, int[]> keys = ActionManager.GetShippedKeys(shipped, actions);
			Assert.Equal(new[] { 0, 0 }, keys["builder_clash"]);
			Assert.Equal(new[] { 20, 0 }, keys["builder_first"]);
			Assert.Equal(new[] { 0, 0 }, keys["builder_second"]);
		}
	}
}
