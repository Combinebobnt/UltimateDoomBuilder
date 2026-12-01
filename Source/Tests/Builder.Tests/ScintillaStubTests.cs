#if MONO_WINFORMS
using System.Drawing;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using ScintillaNET;

namespace Builder.Tests
{
	// Mono builds replace ScintillaNET with a TextBox stub; these pin the Scintilla contract the script editor relies on
	[Collection("WindowsUI")]
	public class ScintillaStubTests
	{
		private static void Pump(int ms)
		{
			DateTime end = DateTime.Now.AddMilliseconds(ms);
			do { Application.DoEvents(); Thread.Sleep(10); } while(DateTime.Now < end);
		}

		private static Form Host(Scintilla editor, int width = 400, int height = 300)
		{
			Form form = new Form { ClientSize = new Size(width, height), StartPosition = FormStartPosition.Manual, Location = new Point(0, 0) };
			editor.Dock = DockStyle.Fill;
			form.Controls.Add(editor);
			form.Show();
			Pump(100);
			return form;
		}

		private static TextBox Inner(Scintilla editor)
		{
			return (TextBox)typeof(Scintilla).GetField("textbox", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(editor);
		}

		// "ab\r\ncd\nef": a CRLF load, then a paste into the TextBox adds a bare LF
		private static Scintilla MixedEndings()
		{
			Scintilla editor = new Scintilla();
			editor.Text = "ab\r\ncd";
			TextBox inner = Inner(editor);
			inner.Select(inner.TextLength, 0);
			inner.SelectedText = "\nef";
			return editor;
		}

		[Fact]
		public void LinesRoundTripOnMixedEndings()
		{
			Scintilla editor = MixedEndings();
			Assert.Equal("ab\r\ncd\nef", editor.Text);
			Assert.Equal(3, editor.Lines.Count);
			Assert.Equal(0, editor.Lines[0].Position);
			Assert.Equal(4, editor.Lines[0].EndPosition);
			Assert.Equal("ab\r\n", editor.Lines[0].Text);
			Assert.Equal(4, editor.Lines[1].Position);
			Assert.Equal(7, editor.Lines[1].EndPosition);
			Assert.Equal("cd\n", editor.Lines[1].Text);
			Assert.Equal("ef", editor.Lines[2].Text);
			Assert.Equal(editor.TextLength, editor.Lines[2].EndPosition);

			for(int line = 0; line < editor.Lines.Count; line++)
				for(int pos = editor.Lines[line].Position; pos < editor.Lines[line].EndPosition; pos++)
					Assert.Equal(line, editor.LineFromPosition(pos));
			Assert.Equal(2, editor.LineFromPosition(editor.TextLength));
		}

		[Fact]
		public void GotoPutsTheCaretOnTheLinesFirstCharacter()
		{
			Scintilla editor = MixedEndings();
			using(Form form = Host(editor))
			{
				string expected = "ace";
				for(int line = 0; line < editor.Lines.Count; line++)
				{
					editor.Lines[line].Goto();
					Assert.Equal(editor.Lines[line].Position, editor.SelectionStart);
					Assert.Equal(expected[line], editor.Text[editor.SelectionStart]);
					Assert.Equal(line, editor.CurrentLine);
				}
			}
		}

		[Fact]
		public void OutOfRangeIndicesClamp()
		{
			Scintilla editor = MixedEndings();
			Assert.Equal(editor.Lines[2].Position, editor.Lines[editor.Lines.Count].Position);
			Assert.Equal(0, editor.Lines[-1].Position);
			Assert.Equal(0, editor.GetCharAt(editor.TextLength));
			Assert.Equal(0, editor.GetCharAt(-1));
			Assert.Equal("f", editor.GetTextRange(editor.TextLength - 1, 50));

			editor.SetEmptySelection(99999);
			Assert.Equal(editor.TextLength, editor.SelectionStart);
			editor.GotoPosition(-5);
			Assert.Equal(0, editor.SelectionStart);
			editor.CurrentPosition = 99999;
			Assert.Equal(editor.TextLength, editor.CurrentPosition);
		}

		[Fact]
		public void EmptyTextHasOneLine()
		{
			Scintilla editor = new Scintilla();
			Assert.Equal(1, editor.Lines.Count);
			Assert.Equal(0, editor.Lines[0].Position);
			Assert.Equal("", editor.Lines[0].Text);
			Assert.Equal(0, editor.LineFromPosition(0));
		}

		[Fact]
		public void SelectionEndSelectsForward()
		{
			Scintilla editor = new Scintilla();
			editor.Text = "0123456789";
			editor.SelectionStart = 2;
			editor.SelectionEnd = 6;
			Assert.Equal("2345", editor.SelectedText);
			Assert.Equal(6, editor.CurrentPosition);

			// The pair FindNext's SelectAndShow uses, starting from a later caret
			editor.SetEmptySelection(9);
			editor.SelectionStart = 3;
			editor.SelectionEnd = 5;
			Assert.Equal("34", editor.SelectedText);
		}

		[Fact]
		public void NavigationBeforeHandleCreationDoesNotThrow()
		{
			Scintilla editor = new Scintilla();
			editor.Text = "a\nb\nc";
			editor.Lines[2].Goto();
			Assert.Equal(editor.Lines[2].Position, editor.SelectionStart);
			Assert.Equal(0, editor.FirstVisibleLine);
			editor.FirstVisibleLine = 1;
		}

		[Fact]
		public void TextPastTheTextBoxDefaultMaxLengthAcceptsInserts()
		{
			Scintilla editor = new Scintilla();
			editor.Text = new string('x', 40000);
			editor.SetEmptySelection(editor.TextLength);
			editor.ReplaceSelection("y");
			Assert.Equal(40001, editor.TextLength);
		}

		[Fact]
		public void GotoScrollsAndFirstVisibleLineFollows()
		{
			StringBuilder text = new StringBuilder();
			for(int i = 0; i < 300; i++) text.Append("line ").Append(i).Append('\n');

			Scintilla editor = new Scintilla();
			using(Form form = Host(editor))
			{
				editor.Text = text.ToString();
				Pump(50);
				Assert.Equal(0, editor.FirstVisibleLine);
				int onscreen = editor.LinesOnScreen;
				Assert.True(onscreen > 1 && onscreen < 200, "LinesOnScreen " + onscreen);

				editor.Lines[200].Goto();
				Pump(50);
				int first = editor.FirstVisibleLine;
				Assert.True(first > 0 && Math.Abs(first - 200) <= onscreen, "FirstVisibleLine " + first + " after Goto(200), " + onscreen + " on screen");

				editor.FirstVisibleLine = 100;
				Pump(50);
				first = editor.FirstVisibleLine;
				Assert.True(Math.Abs(first - 100) <= 1, "FirstVisibleLine " + first + " after setting 100");
			}
		}

		private static string NumberedLines(int count)
		{
			StringBuilder text = new StringBuilder();
			for(int i = 0; i < count; i++) text.Append("line ").Append(i).Append("\r\n");
			return text.ToString();
		}

		// Saving trims trailing whitespace by rejoining with LF, then restores the selection from offsets into that text
		[Fact]
		public void TextKeepsLineEndingsAsGiven()
		{
			Scintilla editor = new Scintilla();
			using(Form form = Host(editor))
			{
				editor.Text = "ab\ncd\r\nef";
				Assert.Equal("ab\ncd\r\nef", editor.Text);
				Assert.Equal(3, editor.Lines[1].Position);
				Assert.Equal(7, editor.Lines[2].Position);
				editor.SelectionStart = 7;
				editor.SelectionEnd = 9;
				Assert.Equal("ef", editor.SelectedText);
				Assert.Equal("ef", Inner(editor).SelectedText);
			}
		}

		// Scintilla's FirstVisibleLine only scrolls; saving sets it right after restoring the selection
		[Fact]
		public void FirstVisibleLineKeepsTheSelection()
		{
			Scintilla editor = new Scintilla();
			using(Form form = Host(editor))
			{
				editor.Text = NumberedLines(300);
				Pump(50);
				int start = editor.Lines[150].Position + 2;
				editor.SelectionStart = start;
				editor.SelectionEnd = start + 3;
				editor.FirstVisibleLine = 100;
				Pump(50);
				Assert.Equal(start, editor.SelectionStart);
				Assert.Equal(start + 3, editor.SelectionEnd);
				int first = editor.FirstVisibleLine;
				Assert.True(Math.Abs(first - 100) <= 1, "FirstVisibleLine " + first + " after setting 100");
			}
		}

		// Opening a tab restores its scroll before the editor has a window
		[Fact]
		public void FirstVisibleLineSetBeforeShowAppliesOnShow()
		{
			Scintilla editor = new Scintilla();
			editor.Text = NumberedLines(300);
			editor.FirstVisibleLine = 100;
			int caret = editor.Lines[105].Position;
			editor.SetEmptySelection(caret);
			using(Form form = Host(editor))
			{
				Pump(100);
				int first = editor.FirstVisibleLine;
				Assert.True(Math.Abs(first - 100) <= 1, "FirstVisibleLine " + first + " after show");
				Assert.Equal(caret, editor.SelectionStart);
			}
		}

		private static KeyEventArgs SendKeyDown(Scintilla editor, Keys keys)
		{
			KeyEventArgs e = new KeyEventArgs(keys);
			typeof(Control).GetMethod("OnKeyDown", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(Inner(editor), new object[] { e });
			return e;
		}

		// The first ctrl+a on Mono's own TextBox handling deleted a character
		[Fact]
		public void CtrlASelectsAllInKeyDown()
		{
			Scintilla editor = new Scintilla();
			editor.Text = "some text";
			KeyEventArgs e = SendKeyDown(editor, Keys.Control | Keys.A);
			Assert.True(e.Handled && e.SuppressKeyPress, "ctrl+a left to Mono");
			Assert.Equal("some text", editor.SelectedText);
		}

		[Fact]
		public void CaretKeyEndsTheTypingGroup()
		{
			Scintilla editor = new Scintilla();
			editor.Text = "ab";
			editor.EmptyUndoBuffer();
			TextBox inner = Inner(editor);
			inner.Select(2, 0);
			inner.SelectedText = "c";
			SendKeyDown(editor, Keys.Left);
			inner.Select(0, 0);
			inner.SelectedText = "d";
			Assert.Equal("dabc", editor.Text);
			editor.Undo();
			Assert.Equal("abc", editor.Text);
		}

		[Fact]
		public void UndoSkipsATypingGroupThatChangedNothing()
		{
			Scintilla editor = new Scintilla();
			editor.Text = "ab";
			editor.EmptyUndoBuffer();
			editor.InsertText(0, "x");
			TextBox inner = Inner(editor);
			inner.Select(3, 0);
			inner.SelectedText = "c";
			inner.Select(3, 1);
			inner.SelectedText = "";
			Assert.Equal("xab", editor.Text);
			editor.Undo();
			Assert.Equal("ab", editor.Text);
		}

		[Fact]
		public void ReplaceSelectionMarksModifiedAndUndoes()
		{
			Scintilla editor = new Scintilla();
			using(Form form = Host(editor))
			{
				editor.Text = "hello";
				editor.EmptyUndoBuffer();
				Assert.False(editor.Modified, "after load");

				int changes = 0;
				editor.TextChanged += (s, e) => changes++;
				editor.SetEmptySelection(5);
				editor.ReplaceSelection("x");
				Assert.Equal("hellox", editor.Text);
				Assert.Equal(6, editor.SelectionStart);
				Assert.True(changes > 0, "TextChanged");
				Assert.True(editor.Modified, "after ReplaceSelection");
				Assert.True(editor.CanUndo, "CanUndo");

				editor.Undo();
				Assert.Equal("hello", editor.Text);
			}
		}

		[Fact]
		public void InsertedLineBreaksBecomeCrLf()
		{
			Scintilla editor = new Scintilla();
			editor.Text = "ab";
			editor.SetEmptySelection(1);
			editor.ReplaceSelection("x\ny\r\nz\r");
			editor.InsertText(0, "\n");
			Assert.Equal("\r\nax\r\ny\r\nz\r\nb", editor.Text);
		}

		// Mono's own TextBox undo garbled text after a replace of a selection
		[Fact]
		public void UndoAndRedoRestoreReplacedSelections()
		{
			Scintilla editor = new Scintilla();
			using(Form form = Host(editor))
			{
				editor.Text = "foo bar foo";
				editor.EmptyUndoBuffer();
				Assert.False(editor.CanUndo, "CanUndo after load");

				editor.SelectionStart = 0;
				editor.SelectionEnd = 3;
				editor.ReplaceSelection("foofoo");
				editor.SelectionStart = 11;
				editor.SelectionEnd = 14;
				editor.ReplaceSelection("foofoo");
				Assert.Equal("foofoo bar foofoo", editor.Text);

				editor.Undo();
				Assert.Equal("foofoo bar foo", editor.Text);
				Assert.True(editor.Modified, "one replace left");
				editor.Undo();
				Assert.Equal("foo bar foo", editor.Text);
				Assert.False(editor.Modified, "back at the save point");
				Assert.False(editor.CanUndo, "CanUndo at the start");
				editor.Undo();
				Assert.Equal("foo bar foo", editor.Text);

				Assert.True(editor.CanRedo, "CanRedo");
				editor.Redo();
				Assert.Equal("foofoo bar foo", editor.Text);
				Assert.True(editor.Modified, "after redo");

				// A new edit drops the redo states
				editor.SetEmptySelection(0);
				editor.ReplaceSelection("x");
				Assert.False(editor.CanRedo, "CanRedo after an edit");
			}
		}

		[Fact]
		public void TypedEditsInQuickSuccessionUndoTogether()
		{
			Scintilla editor = new Scintilla();
			editor.Text = "ab";
			editor.EmptyUndoBuffer();
			TextBox inner = Inner(editor);
			inner.Select(2, 0);
			inner.SelectedText = "c";
			inner.Select(3, 0);
			inner.SelectedText = "d";
			Assert.Equal("abcd", editor.Text);
			editor.Undo();
			Assert.Equal("ab", editor.Text);
		}

		[Fact]
		public void BeginEndUndoActionGroupsEdits()
		{
			Scintilla editor = new Scintilla();
			editor.Text = "abc";
			editor.EmptyUndoBuffer();
			editor.BeginUndoAction();
			editor.InsertText(0, "1");
			editor.InsertText(4, "2");
			editor.EndUndoAction();
			editor.InsertText(0, "3");
			Assert.Equal("31abc2", editor.Text);
			editor.Undo();
			Assert.Equal("1abc2", editor.Text);
			editor.Undo();
			Assert.Equal("abc", editor.Text);
		}

		[Fact]
		public void UndoDoesNothingWhenReadOnly()
		{
			Scintilla editor = new Scintilla();
			editor.Text = "abc";
			editor.EmptyUndoBuffer();
			editor.InsertText(0, "x");
			editor.ReadOnly = true;
			editor.Undo();
			Assert.Equal("xabc", editor.Text);
		}

		// Mono's TextBox selects everything on its first focus unless the selection was set
		[Fact]
		public void LoadedTextIsNotSelectedOnFirstFocus()
		{
			Scintilla editor = new Scintilla();
			editor.Text = "some script text";
			using(Form form = Host(editor))
			{
				Inner(editor).Focus();
				Pump(100);
				Assert.Equal(0, editor.SelectionStart);
				Assert.Equal(0, editor.SelectedText.Length);
			}
		}

		[Fact]
		public void InsertTextAfterSavePointMarksModified()
		{
			Scintilla editor = new Scintilla();
			editor.Text = "hello";
			editor.SetSavePoint();
			Assert.False(editor.Modified, "after save point");
			editor.InsertText(0, "x");
			Assert.Equal("xhello", editor.Text);
			Assert.True(editor.Modified, "after InsertText");
		}

		[Fact]
		public void InsertTextShiftsOnlyASelectionAfterIt()
		{
			Scintilla editor = new Scintilla();
			editor.Text = "0123456789";

			editor.SelectionStart = 4;
			editor.SelectionEnd = 6;
			editor.InsertText(2, "ab");
			Assert.Equal("01ab23456789", editor.Text);
			Assert.Equal(6, editor.SelectionStart);
			Assert.Equal("45", editor.SelectedText);

			editor.InsertText(10, "cd");
			Assert.Equal(6, editor.SelectionStart);
			Assert.Equal("45", editor.SelectedText);

			// Auto-closed brace: the caret stays before the inserted text
			editor.SetEmptySelection(3);
			editor.InsertText(3, "}");
			Assert.Equal(3, editor.CurrentPosition);
			Assert.Equal('}', (char)editor.GetCharAt(3));

			// Inside the selection: its end moves, its start doesn't
			editor.SelectionStart = 0;
			editor.SelectionEnd = 4;
			editor.InsertText(2, "yy");
			Assert.Equal(0, editor.SelectionStart);
			Assert.Equal(6, editor.SelectionEnd);
		}

		// f0 . . _ b4 . . _ f8 . . _ b12 . . _ f16
		private const string FOOS = "foo bar foo baz foo";

		private static int Search(Scintilla editor, int start, int end, string text, SearchFlags flags = SearchFlags.None)
		{
			editor.TargetStart = start;
			editor.TargetEnd = end;
			editor.SearchFlags = flags;
			return editor.SearchInTarget(text);
		}

		[Fact]
		public void SearchForwardBackwardAndMiss()
		{
			Scintilla editor = new Scintilla();
			editor.Text = FOOS;

			Assert.Equal(8, Search(editor, 1, editor.TextLength, "foo"));
			Assert.Equal(8, editor.TargetStart);
			Assert.Equal(11, editor.TargetEnd);
			Assert.Equal(16, Search(editor, 9, editor.TextLength, "foo"));
			Assert.Equal(-1, Search(editor, 17, editor.TextLength, "foo"));

			// FindPrevious from a selection on the last foo searches back from its start - 1
			Assert.Equal(8, Search(editor, 15, 0, "foo"));
			Assert.Equal(0, Search(editor, 7, 0, "foo"));
			Assert.Equal(-1, Search(editor, 0, 0, "foo"));

			Assert.Equal(-1, Search(editor, 0, editor.TextLength, "qux"));
			Assert.Equal(-1, Search(editor, 0, editor.TextLength, ""));
			Assert.Equal(-1, Search(editor, 0, editor.TextLength, "FOO", SearchFlags.MatchCase));
			Assert.Equal(0, Search(editor, 0, editor.TextLength, "FOO"));
		}

		[Fact]
		public void WholeWordRejectsSubstrings()
		{
			Scintilla editor = new Scintilla();
			editor.Text = "food foo_x foo";
			Assert.Equal(0, Search(editor, 0, editor.TextLength, "foo"));
			Assert.Equal(11, Search(editor, 0, editor.TextLength, "foo", SearchFlags.WholeWord));
			Assert.Equal(-1, Search(editor, editor.TextLength, 0, "oo", SearchFlags.WholeWord));
		}

		[Fact]
		public void ExtraWordCharsAppend()
		{
			Scintilla editor = new Scintilla();
			editor.WordChars += "#";
			editor.Text = "#include foo_1;";
			Assert.Equal("#include", editor.GetWordFromPosition(3));
			Assert.Equal("foo_1", editor.GetWordFromPosition(10));
			Assert.Equal(9, editor.WordStartPosition(12, true));
			Assert.Equal(14, editor.WordEndPosition(12, true));
			Assert.Equal("", editor.GetWordFromPosition(editor.TextLength));
		}

		[Fact]
		public void HighlightWordLoopTerminates()
		{
			Scintilla editor = new Scintilla();
			editor.Text = "a foo b foo c foo foofoo";

			// ScriptEditorControl.HighlightWord's loop
			int count = 0;
			editor.SearchFlags = SearchFlags.WholeWord;
			editor.TargetStart = 0;
			editor.TargetEnd = editor.TextLength;
			while(editor.SearchInTarget("foo") != -1 && count < 100)
			{
				count++;
				editor.TargetStart = editor.TargetEnd;
				editor.TargetEnd = editor.TextLength;
			}
			Assert.Equal(3, count);
		}

		[Fact]
		public void ReplaceAllLoopTerminates()
		{
			Scintilla editor = new Scintilla();
			editor.Text = "foo x foo";
			editor.SetEmptySelection(0);

			// FindNext from the selection's far end, then replace, as Replace All does
			int count = 0;
			while(count < 100)
			{
				int found = Search(editor, Math.Max(editor.SelectionStart, editor.SelectionEnd), editor.TextLength, "foo");
				if(found == -1) break;
				editor.SelectionStart = found;
				editor.SelectionEnd = found + 3;
				editor.ReplaceSelection("foofoo");
				count++;
			}
			Assert.Equal(2, count);
			Assert.Equal("foofoo x foofoo", editor.Text);
		}

		[Fact]
		public void UpdateUIIsCoalescedAndHandlersCannotLoopIt()
		{
			Scintilla editor = new Scintilla();
			using(Form form = Host(editor))
			{
				int raised = 0;
				editor.UpdateUI += (s, e) => { raised++; editor.SetEmptySelection(0); };
				editor.Text = "abc def";
				editor.SetEmptySelection(1);
				editor.SetEmptySelection(2);
				Pump(200);
				Assert.Equal(1, raised);

				editor.GotoPosition(5);
				Pump(200);
				Assert.Equal(2, raised);
			}
		}
	}
}
#endif
