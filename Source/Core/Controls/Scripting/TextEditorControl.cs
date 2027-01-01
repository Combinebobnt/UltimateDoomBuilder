using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

#if NO_SCINTILLA

namespace ScintillaNET
{
	public enum Lexer
	{
		Container = 0,
		Null = 1,
		Python = 2,
		Cpp = 3,
		Html = 4,
		Xml = 5,
		Perl = 6,
		Sql = 7,
		Vb = 8,
		Properties = 9,
		Batch = 12,
		Lua = 15,
		Pascal = 18,
		Ada = 20,
		Lisp = 21,
		Ruby = 22,
		VbScript = 28,
		Asm = 34,
		Fortran = 36,
		Css = 38,
		Verilog = 56,
		BlitzBasic = 66,
		PureBasic = 67,
		PhpScript = 69,
		Smalltalk = 72,
		FreeBasic = 75,
		R = 86,
		PowerShell = 88,
		Markdown = 98,
		Json = 120
	}

	public enum WhitespaceMode
    {
		Invisible,
		VisibleAlways,
		VisibleAfterIndent,
		VisibleOnlyIndent
	}

	public enum WrapMode
    {
		None,
		Word,
		Char,
		Whitespace
	}

	public enum Command
    {
		Null
	}

	public enum FoldAction
    {
		Contract
    }

	[Flags]
	public enum FoldFlags
    {
		LineAfterContracted
	}

	// Scintilla semantics: Position is the line start, EndPosition the next line's start, Text includes the EOL
	public class Line
    {
		private readonly Scintilla owner;
		private readonly int index;

		internal Line(Scintilla owner, int index)
		{
			this.owner = owner;
			this.index = index;
		}

		public int Index { get { return index; } }
		public int Position { get { return owner.LineStart(index); } }
		public int EndPosition { get { return owner.LineStart(index + 1); } }
		public string Text { get { int start = Position; return owner.GetTextRange(start, EndPosition - start); } }
		public int WrapCount { get { return 1; } }
		public int Indentation { get; set; }
		public int FoldLevel { get; set; }
		public bool Expanded { get; set; }

		public void FoldLine(FoldAction action) { }
		public void Goto() { owner.GotoPosition(Position); }
		public void MarkerAdd(int marker) { }
	}

	public class LineCollection // : IEnumerable<Line>
    {
		private readonly Scintilla owner;

		internal LineCollection(Scintilla owner)
		{
			this.owner = owner;
		}

		public int Count { get { return owner.LineStarts.Count; } }

		// Clamps like Scintilla, which tolerates Lines[Count]
		public Line this[int index] { get { return new Line(owner, Math.Max(0, Math.Min(index, Count - 1))); } }
	}

	public enum StyleCase
    {
		Mixed
    }

	public class Style
    {
		public const int Default = 0;
		public const int LineNumber = 1;
		public const int CallTip = 2;
		public const int IndentGuide = 3;
		public const int BraceLight = 4;
		public const int BraceBad = 5;
		public const int FoldDisplayText = 6;

		public Color BackColor { get; set; }
		public Color ForeColor { get; set; }
		public string Font { get; set; }
		public int Size { get; set; }
		public bool Bold { get; set; }
		public bool Italic { get; set; }
		public bool Underline { get; set; }
		public StyleCase Case { get; set; }
	}

	public class StyleCollection // : IEnumerable<Style>
    {
		public StyleCollection()
        {
			for (int i = 0; i < styles.Length; i++) styles[i] = new Style();
        }

		public Style this[int index] { get { return styles[index]; } }

		Style[] styles = new Style[256];
	}

	public enum MarginType
    {
		Symbol,
		Number
	}

	public enum MarginCursor
    {
		Arrow
    }

	public class Margin
    {
		public MarginType Type { get; set; }
		public int Width { get; set; }
		public uint Mask { get; set; }
		public MarginCursor Cursor { get; set; }
		public bool Sensitive { get; set; }
	}

	public class MarginCollection // : IEnumerable<Margin>
	{
		public MarginCollection()
        {
			for (int i = 0; i < margins.Length; i++) margins[i] = new Margin();
        }

		public int Count { get { return margins.Length; } }
		public Margin this[int index] { get { return margins[index]; } }

		Margin[] margins = new Margin[4];
	}

	public enum MarkerSymbol
    {
		BoxPlus,
		BoxMinus,
		BoxPlusConnected,
		BoxMinusConnected,
		TCorner,
		LCorner,
		VLine,
		RgbaImage
	}

	public class Marker
    {
		public const uint MaskFolders = 0xfe000000;
		public const int FolderEnd = 25;
		public const int FolderOpenMid = 26;
		public const int FolderMidTail = 27;
		public const int FolderTail = 28;
		public const int FolderSub = 29;
		public const int Folder = 30;
		public const int FolderOpen = 31;

		public MarkerSymbol Symbol { get; set; }

		public void SetBackColor(Color color) { }
		public void SetForeColor(Color color) { }
		public void DefineRgbaImage(Bitmap image) { }
	}

	public class MarkerCollection // : IEnumerable<Marker>
	{
		public MarkerCollection()
        {
			for (int i = 0; i < marker.Length; i++) marker[i] = new Marker();
        }

		public int Count { get { return marker.Length; } }
		public Marker this[int index] { get { return marker[index]; } }

		Marker[] marker = new Marker[32];
	}

	public enum IndicatorStyle
    {
		RoundBox
    }

	public class Indicator
    {
		public IndicatorStyle Style { get; set; }
		public bool Under { get; set; }
		public Color ForeColor { get; set; }
		public int OutlineAlpha { get; set; }
		public int Alpha { get; set; }
	}

	public class IndicatorCollection // : IEnumerable<Indicator>
    {
		public IndicatorCollection()
        {
			for (int i = 0; i < indicators.Length; i++) indicators[i] = new Indicator();
        }

		public Indicator this[int index] { get { return indicators[index]; } }

		Indicator[] indicators = new Indicator[32];
	}

	[Flags]
	public enum AutomaticFold
    {
		None = 0,
		Show = 1,
		Click = 2,
		Change = 4
	}

	[Flags]
	public enum SearchFlags
    {
		None = 0,
		MatchCase = 1,
		WholeWord = 2
	}

	public enum FontQuality
    {
		Default,
		LcdOptimized
	}

	public enum Order
    {
		Presorted,
		PerformSort,
		Custom
	}

	public class Scintilla : UserControl
	{
		private const string DEFAULT_WORD_CHARS = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_";
		private static readonly System.Reflection.FieldInfo VSCROLL_FIELD = typeof(TextBoxBase).GetField("vscroll", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

		TextBox textbox;
		private string cachedtext;
		private List<int> linestarts;
		private bool modified;
		private string wordchars = DEFAULT_WORD_CHARS;
		private WrapMode wrapmode;
		private bool updateuipending;
		private bool inupdateui;
		private int pendingfirstline = -1;

		// Mono's TextBox undo garbles text after programmatic replaces, so the stub keeps text snapshots
		private const int MAX_UNDO_STATES = 200;
		private const long MAX_UNDO_CHARS = 16 * 1024 * 1024;
		private const double TYPING_GROUP_SECONDS = 1.5;
		private const double TYPING_GROUP_MAX_SECONDS = 10.0;
		private readonly List<string> undostack = new List<string>();
		private long undochars;
		private DateTime typinggroupstart;
		private readonly List<string> redostack = new List<string>();
		private string lasttext = string.Empty;
		private string savedtext = string.Empty;
		private int undogroupdepth;
		private bool undogrouprecorded;
		private bool restoring;
		private bool lastedittyped;
		private DateTime lasttypedtime;

		public Scintilla()
		{
			Lines = new LineCollection(this);
			Styles = new StyleCollection();
			Margins = new MarginCollection();
			Markers = new MarkerCollection();
			Indicators = new IndicatorCollection();

			textbox = new CodeImp.DoomBuilder.Controls.MenuSafeTextBox();
			textbox.Location = new Point(0, 0);
			textbox.Multiline = true;
			textbox.WordWrap = false;
			textbox.ScrollBars = ScrollBars.Both;
			textbox.HideSelection = false;
			textbox.MaxLength = int.MaxValue;
			textbox.Font = new Font(FontFamily.GenericMonospace, 10.0f);
			textbox.TextChanged += (s, e) =>
			{
				InvalidateText();
				string text = CachedText;
				if(!restoring) RecordUndo(lasttext);
				lasttext = text;
				modified = (!restoring || text != savedtext);
				// Scintilla raises TextChanged on every edit; the editor tabs' change tracking listens for it
				OnTextChanged(e);
				RequestUpdateUI();
			};
			textbox.KeyDown += (s, e) =>
			{
				// Mono's own handling of these runs only when KeyDown leaves them unhandled
				bool handled = true;
				switch(e.KeyData)
				{
					// The first ctrl+a on Mono's TextBox deletes a character instead of selecting
					case Keys.Control | Keys.A: SelectAll(); break;
					case Keys.Control | Keys.Z: Undo(); break;
					case Keys.Control | Keys.Y: Redo(); break;
					default: handled = false; break;
				}

				// A caret move ends the current typing undo group
				switch(e.KeyCode)
				{
					case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down:
					case Keys.Home: case Keys.End: case Keys.PageUp: case Keys.PageDown:
						lastedittyped = false;
						break;
				}
				if(handled)
				{
					e.Handled = true;
					e.SuppressKeyPress = true;
				}
			};
			textbox.KeyUp += (s, e) => RequestUpdateUI();
			textbox.MouseUp += (s, e) => { lastedittyped = false; RequestUpdateUI(); };

			// Tab switches and closes show another editor, whose status readout must refresh; the hidden one stays quiet
			textbox.VisibleChanged += (s, e) =>
			{
				if(!textbox.Visible) return;
				RequestUpdateUI();
				if(pendingfirstline >= 0 && textbox.IsHandleCreated) textbox.BeginInvoke(new Action(ApplyPendingFirstLine));
			};
			textbox.HandleCreated += (s, e) =>
			{
				if(pendingfirstline >= 0) textbox.BeginInvoke(new Action(ApplyPendingFirstLine));
			};
			textbox.GotFocus += (s, e) => RequestUpdateUI();

			Controls.Add(textbox);
			Size = textbox.PreferredSize;
		}

		// Positions are TextBox character indices; the text and its line starts are cached per edit
		internal string CachedText
		{
			get
			{
				if(cachedtext == null) cachedtext = textbox.Text;
				return cachedtext;
			}
		}

		internal List<int> LineStarts
		{
			get
			{
				if(linestarts == null) linestarts = ScanLineStarts(CachedText);
				return linestarts;
			}
		}

		private void InvalidateText()
		{
			cachedtext = null;
			linestarts = null;
		}

		// CRLF, LF and lone CR all end a line: typed and inserted text can mix them
		internal static List<int> ScanLineStarts(string text)
		{
			List<int> starts = new List<int> { 0 };
			for(int i = 0; i < text.Length; i++)
			{
				char c = text[i];
				if(c == '\r')
				{
					if(i + 1 < text.Length && text[i + 1] == '\n') i++;
					starts.Add(i + 1);
				}
				else if(c == '\n')
				{
					starts.Add(i + 1);
				}
			}
			return starts;
		}

		internal int LineStart(int line)
		{
			List<int> starts = LineStarts;
			if(line < 0) return 0;
			return (line < starts.Count ? starts[line] : CachedText.Length);
		}

		private int ClampPosition(int position)
		{
			return Math.Max(0, Math.Min(position, TextLength));
		}

		private void SelectRange(int start, int length)
		{
			start = ClampPosition(start);
			length = Math.Max(0, Math.Min(length, TextLength - start));
			textbox.Select(start, length);
			lastedittyped = false;
			RequestUpdateUI();
		}

		private void ScrollCaretIntoView()
		{
			if(textbox.IsHandleCreated) textbox.ScrollToCaret();
		}

		private bool IsWordChar(char c)
		{
			return c >= 0x80 || wordchars.IndexOf(c) != -1;
		}

		private bool IsWholeWordAt(string text, int position, int length)
		{
			if(IsWordChar(text[position]) && position > 0 && IsWordChar(text[position - 1])) return false;
			int end = position + length;
			if(IsWordChar(text[end - 1]) && end < text.Length && IsWordChar(text[end])) return false;
			return true;
		}

		// The editor's context menu sits on this control; without it the TextBox shows Mono's own, with its native Undo
		protected override void OnContextMenuStripChanged(EventArgs e)
		{
			base.OnContextMenuStripChanged(e);
			textbox.ContextMenuStrip = ContextMenuStrip;
		}

		// One snapshot per programmatic edit or undo group; typed edits within a short pause share one
		private void RecordUndo(string before)
		{
			if(undogroupdepth > 0)
			{
				if(undogrouprecorded) return;
				undogrouprecorded = true;
				lastedittyped = false;
			}
			else
			{
				// A typing group ends at a pause, a caret move or its maximum length
				DateTime now = DateTime.UtcNow;
				bool coalesce = (lastedittyped && (now - lasttypedtime).TotalSeconds < TYPING_GROUP_SECONDS
					&& (now - typinggroupstart).TotalSeconds < TYPING_GROUP_MAX_SECONDS);
				if(!coalesce) typinggroupstart = now;
				lastedittyped = true;
				lasttypedtime = now;
				if(coalesce) return;
			}

			PushUndo(before);
			redostack.Clear();
		}

		// Capped by state count and total size, oldest dropped first
		private void PushUndo(string text)
		{
			undostack.Add(text);
			undochars += text.Length;
			while(undostack.Count > 1 && (undostack.Count > MAX_UNDO_STATES || undochars > MAX_UNDO_CHARS))
			{
				undochars -= undostack[0].Length;
				undostack.RemoveAt(0);
			}
		}

		private string PopUndo()
		{
			string text = undostack[undostack.Count - 1];
			undostack.RemoveAt(undostack.Count - 1);
			undochars -= text.Length;
			return text;
		}

		// Puts the caret where the restored text first differs from the current one
		private void RestoreText(string text)
		{
			string current = CachedText;
			int caret = 0;
			int common = Math.Min(current.Length, text.Length);
			while(caret < common && current[caret] == text[caret]) caret++;

			restoring = true;
			try
			{
				textbox.Text = text;
			}
			finally
			{
				restoring = false;
			}
			InvalidateText();
			lasttext = CachedText;
			lastedittyped = false;
			GotoPosition(caret);
		}

		private static string NormalizeNewLines(string text)
		{
			return text.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n");
		}

		// Mono's TextBox leaves stale rows on screen after a programmatic multi-line edit
		private void AfterEdit(string text)
		{
			InvalidateText();
			if(text.IndexOf('\n') != -1) textbox.Invalidate();
			RequestUpdateUI();
		}

		// Coalesced to one raise per message-loop turn; handlers that move the selection don't re-trigger it
		private void RequestUpdateUI()
		{
			if(updateuipending || inupdateui || !IsHandleCreated || IsDisposed) return;
			updateuipending = true;
			BeginInvoke(new Action(RaiseUpdateUI));
		}

		internal void RaiseUpdateUI()
		{
			updateuipending = false;
			if(inupdateui || IsDisposed) return;
			inupdateui = true;
			try
			{
				if(UpdateUI != null) UpdateUI(this, new UpdateUIEventArgs());
			}
			finally
			{
				inupdateui = false;
			}
		}

		protected override void OnResize(EventArgs e)
        {
			base.OnResize(e);
			textbox.Size = Size;
        }

		public const int InvalidPosition = -1;

		[DefaultValue(BorderStyle.Fixed3D)]
		[Category("Appearance")]
		[Description("Indicates whether the control should have a border.")]
		public new BorderStyle BorderStyle { get { return textbox.BorderStyle; } set { textbox.BorderStyle = value; } }

		[DefaultValue(1)]
		[Category("Caret")]
		[Description("The width of the caret line measured in pixels (between 0 and 3).")]
		public int CaretWidth { get; set; }

		[DefaultValue(0)]
		[Category("Whitespace")]
		[Description("Extra whitespace added to the ascent (top) of each line.")]
		public int ExtraAscent { get; set; }

		[DefaultValue(0)]
		[Category("Whitespace")]
		[Description("Extra whitespace added to the descent (bottom) of each line.")]
		public int ExtraDescent { get; set; }

		[DefaultValue(FontQuality.Default)]
		[Category("Misc")]
		[Description("Specifies the anti-aliasing method to use when rendering fonts.")]
		public FontQuality FontQuality { get; set; }

		[DefaultValue(2000)]
		[Category("Scrolling")]
		[Description("The range in pixels of the horizontal scroll bar.")]
		public int ScrollWidth { get; set; }

		[DefaultValue(1)]
		[Category("Whitespace")]
		[Description("The size of whitespace dots.")]
		public int WhitespaceSize { get; set; }

		[DefaultValue(false)]
		[Category("Autocompletion")]
		[Description("Whether autocompletion word matching can ignore case.")]
		public bool AutoCIgnoreCase { get; set; }

		[DefaultValue(5)]
		[Category("Autocompletion")]
		[Description("The maximum number of rows to display in an autocompletion list.")]
		public int AutoCMaxHeight { get; set; }

		[DefaultValue(Order.Presorted)]
		[Category("Autocompletion")]
		[Description("The order of words in an autocompletion list.")]
		public Order AutoCOrder { get; set; }

		public override string Text
		{
			get { return CachedText; }
			set
			{
				// Kept as given, like Scintilla: callers set the selection from offsets into this exact text
				BeginUndoAction();
				textbox.Text = value ?? string.Empty;
				EndUndoAction();
				InvalidateText();

				// Setting the selection stops Mono's TextBox selecting everything when it first gets focus
				textbox.SelectionStart = 0;
				textbox.SelectionLength = 0;
			}
		}

		public int TextLength { get { return CachedText.Length; } }

		// 0 outside the text, like Scintilla
		public int GetCharAt(int position)
		{
			string text = CachedText;
			return (position >= 0 && position < text.Length ? text[position] : 0);
		}

		// The moving end of a selection; a TextBox doesn't expose direction, so this is its end
		public int CurrentPosition
		{
			get { return textbox.SelectionStart + textbox.SelectionLength; }
			set { SetEmptySelection(value); }
		}

		public int CurrentLine { get { return LineFromPosition(CurrentPosition); } }
		public int IndicatorCurrent { get; set; }
		public int TargetStart { get; set; }
		public int TargetEnd { get; set; }

		public int FirstVisibleLine
		{
			get
			{
				if(!textbox.IsHandleCreated) return 0;

				// Mono's GetCharIndexFromPosition takes document coordinates, so add its private scroll offset
				int scrolly = 0;
				ScrollBar vscroll = InnerVScroll();
				if(vscroll != null) scrolly = vscroll.Value;
				return LineFromPosition(textbox.GetCharIndexFromPosition(new Point(1, scrolly + 1)));
			}
			set
			{
				// Before the handle exists nothing can scroll; the first time the text box is shown applies it
				if(!textbox.IsHandleCreated || !textbox.Visible)
				{
					pendingfirstline = value;
					return;
				}
				pendingfirstline = -1;
				ScrollToFirstLine(value);
			}
		}

		// Scrolls only, like Scintilla: the selection is put back without moving the view again
		private void ScrollToFirstLine(int value)
		{
			int line = Math.Max(0, Math.Min(value, Lines.Count - 1));
			int selstart = textbox.SelectionStart;
			int sellength = textbox.SelectionLength;

			// Scrolling to the last line first makes the second scroll put the target at the top
			textbox.Select(TextLength, 0);
			textbox.ScrollToCaret();
			textbox.Select(LineStart(line), 0);
			textbox.ScrollToCaret();

			// Mono's Select scrolls the caret back into view, so the scroll offset is put back after it
			ScrollBar vscroll = InnerVScroll();
			int scrolly = (vscroll != null ? vscroll.Value : -1);
			textbox.Select(selstart, sellength);
			if(vscroll != null && vscroll.Value != scrolly) vscroll.Value = Math.Max(vscroll.Minimum, Math.Min(scrolly, vscroll.Maximum));
			RequestUpdateUI();
		}

		private ScrollBar InnerVScroll()
		{
			return (VSCROLL_FIELD != null ? VSCROLL_FIELD.GetValue(textbox) as ScrollBar : null);
		}

		private void ApplyPendingFirstLine()
		{
			if(pendingfirstline < 0 || !textbox.IsHandleCreated || !textbox.Visible) return;
			int line = pendingfirstline;
			pendingfirstline = -1;
			ScrollToFirstLine(line);
		}

		public int LinesOnScreen
		{
			get
			{
				int lineheight = textbox.Font.Height;
				return (lineheight > 0 ? Math.Max(1, textbox.ClientSize.Height / lineheight) : 1);
			}
		}

		public bool AutoCActive { get; private set; }
		public bool CallTipActive { get; private set; }
		public Lexer Lexer { get; set; }

		// Setting the start keeps the end, setting the end keeps the start (Scintilla's anchor rules)
		public int SelectionStart
		{
			get { return textbox.SelectionStart; }
			set
			{
				int start = ClampPosition(value);
				SelectRange(start, Math.Max(0, SelectionEnd - start));
			}
		}

		public int SelectionEnd
		{
			get { return textbox.SelectionStart + textbox.SelectionLength; }
			set
			{
				int end = ClampPosition(value);
				int start = textbox.SelectionStart;
				if(end < start) SelectRange(end, 0);
				else SelectRange(start, end - start);
			}
		}

		public string SelectedText { get { return GetTextRange(textbox.SelectionStart, textbox.SelectionLength); } }
		public int TabWidth { get; set; }
		public bool ReadOnly { get { return textbox.ReadOnly; } set { textbox.ReadOnly = value; } }
		public bool CanUndo { get { return undostack.Count > 0; } }
		public bool CanRedo { get { return redostack.Count > 0; } }
		public bool CanPaste { get { return true; } }

		// Set by any edit, cleared by SetSavePoint and EmptyUndoBuffer, as in Scintilla
		public bool Modified { get { return modified; } }

		public Color CaretForeColor { get; set; }
		public int CaretPeriod { get; set; }
		public bool UseTabs { get; set; }
		public WhitespaceMode ViewWhitespace { get; set; }

		public WrapMode WrapMode
		{
			get { return wrapmode; }
			set
			{
				wrapmode = value;
				textbox.WordWrap = (value != WrapMode.None);
			}
		}

		public AutomaticFold AutomaticFold { get; set; }
		public SearchFlags SearchFlags { get; set; }

		public LineCollection Lines { get; private set; }
		public StyleCollection Styles { get; private set; }
		public MarginCollection Margins { get; private set; }
		public MarkerCollection Markers { get; private set; }
		public IndicatorCollection Indicators { get; private set; }

		public int WordStartPosition(int position, bool onlyWordCharacters)
		{
			string text = CachedText;
			int pos = ClampPosition(position);
			while(pos > 0 && IsWordChar(text[pos - 1])) pos--;
			return pos;
		}

		public int WordEndPosition(int position, bool onlyWordCharacters)
		{
			string text = CachedText;
			int pos = ClampPosition(position);
			while(pos < text.Length && IsWordChar(text[pos])) pos++;
			return pos;
		}

		public int LineFromPosition(int position)
		{
			int index = LineStarts.BinarySearch(ClampPosition(position));
			return (index >= 0 ? index : ~index - 1);
		}

		public string GetWordFromPosition(int position)
		{
			int start = WordStartPosition(position, true);
			return GetTextRange(start, WordEndPosition(position, true) - start);
		}

		public string GetTextRange(int position, int length)
		{
			int start = ClampPosition(position);
			return CachedText.Substring(start, Math.Max(0, Math.Min(length, TextLength - start)));
		}

		// Doesn't scroll, like Scintilla
		public void SetEmptySelection(int pos) { SelectRange(pos, 0); }

		// Inserted line breaks become CRLF like the rest of the text, which upstream's offset math assumes
		public void ReplaceSelection(string text)
		{
			text = NormalizeNewLines(text ?? string.Empty);
			BeginUndoAction();
			textbox.SelectedText = text;
			EndUndoAction();
			AfterEdit(text);
		}

		public int PointXFromPosition(int pos) { return 0; }
		public int PointYFromPosition(int pos) { return 0; }
		public int CharPositionFromPointClose(int x, int y) { return 0; }
		public void ShowLines(int lineStart, int lineEnd) { }

		public void GotoPosition(int position)
		{
			pendingfirstline = -1;
			SelectRange(position, 0);
			ScrollCaretIntoView();
		}

		public void MarkerDeleteAll(int marker) { }
		public void IndicatorClearRange(int position, int length) { }
		public void IndicatorFillRange(int position, int length) { }

		// Also the save point, as in Scintilla
		public void EmptyUndoBuffer()
		{
			textbox.ClearUndo();
			undostack.Clear();
			undochars = 0;
			redostack.Clear();
			SetSavePoint();
		}

		public void BeginUndoAction()
		{
			if(undogroupdepth++ == 0) undogrouprecorded = false;
		}

		public void EndUndoAction()
		{
			if(undogroupdepth > 0) undogroupdepth--;
		}

		// States equal to the current text (typed then deleted within one group) are skipped
		public void Undo()
		{
			if(ReadOnly) return;
			while(undostack.Count > 0 && undostack[undostack.Count - 1] == CachedText) PopUndo();
			if(undostack.Count == 0) return;
			string text = PopUndo();
			redostack.Add(CachedText);
			RestoreText(text);
		}

		public void Redo()
		{
			if(ReadOnly) return;
			while(redostack.Count > 0 && redostack[redostack.Count - 1] == CachedText) redostack.RemoveAt(redostack.Count - 1);
			if(redostack.Count == 0) return;
			string text = redostack[redostack.Count - 1];
			redostack.RemoveAt(redostack.Count - 1);
			PushUndo(CachedText);
			RestoreText(text);
		}

		public void Cut() { BeginUndoAction(); textbox.Cut(); EndUndoAction(); InvalidateText(); }
		public void Copy() { textbox.Copy(); }
		public void Paste() { BeginUndoAction(); textbox.Paste(); EndUndoAction(); AfterEdit(CachedText); }
		public void SelectAll() { textbox.SelectAll(); RequestUpdateUI(); }

		public void DeleteRange(int position, int length)
		{
			SelectRange(position, length);
			BeginUndoAction();
			textbox.SelectedText = string.Empty;
			EndUndoAction();
			AfterEdit(string.Empty);
		}

		// Forward when TargetStart <= TargetEnd, else backward; on a hit the target becomes the match
		public int SearchInTarget(string text)
		{
			if(string.IsNullOrEmpty(text)) return -1;

			string doc = CachedText;
			int start = ClampPosition(TargetStart);
			int end = ClampPosition(TargetEnd);
			StringComparison comparison = ((SearchFlags & SearchFlags.MatchCase) != 0 ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
			bool wholeword = ((SearchFlags & SearchFlags.WholeWord) != 0);
			int found = -1;

			if(start <= end)
			{
				int from = start;
				while(from <= end - text.Length)
				{
					int index = doc.IndexOf(text, from, end - from, comparison);
					if(index == -1 || index + text.Length > end) break;
					if(!wholeword || IsWholeWordAt(doc, index, text.Length)) { found = index; break; }
					from = index + 1;
				}
			}
			else
			{
				for(int index = start - text.Length; index >= end; index--)
				{
					if(string.Compare(doc, index, text, 0, text.Length, comparison) == 0 && (!wholeword || IsWholeWordAt(doc, index, text.Length)))
					{
						found = index;
						break;
					}
				}
			}

			if(found == -1) return -1;
			TargetStart = found;
			TargetEnd = found + text.Length;
			return found;
		}

		// Each end of the caller's selection shifts only when it lies after the insert point, like Scintilla
		public void InsertText(int position, string text)
		{
			if(string.IsNullOrEmpty(text)) return;
			text = NormalizeNewLines(text);
			int pos = (position < 0 ? CurrentPosition : ClampPosition(position));
			int selstart = textbox.SelectionStart;
			int sellength = textbox.SelectionLength;
			int oldlength = TextLength;

			textbox.Select(pos, 0);
			BeginUndoAction();
			textbox.SelectedText = text;
			EndUndoAction();
			AfterEdit(text);

			int selend = selstart + sellength;
			int shift = TextLength - oldlength;
			if(selstart > pos) selstart += shift;
			if(selend > pos) selend += shift;
			SelectRange(selstart, selend - selstart);
		}

		public void SetSavePoint()
		{
			textbox.Modified = false;
			modified = false;
			savedtext = CachedText;
			lastedittyped = false;
		}

		public void RegisterRgbaImage(int type, Bitmap image) { }
		public int TextWidth(int style, string text) { return 0; }

		public void BraceHighlight(int position1, int position2) { }
		public int BraceMatch(int position) { return InvalidPosition; }
		public void BraceBadLight(int position) { }

		// Letters, digits and '_' by default, so script configs' extra word chars append
		public string WordChars
		{
			get { return wordchars; }
			set { wordchars = (string.IsNullOrEmpty(value) ? DEFAULT_WORD_CHARS : value); }
		}

		public int GetStyleAt(int position) { return 0; }
		public void StyleClearAll() { }
		public void ClearDocumentStyle() { }
		public void StyleResetDefault() { }
		public void SetKeywords(int set, string keywords) { }
		public void SetProperty(string name, string value) { }
		public void SetWhitespaceBackColor(bool use, Color color) { }
		public void SetWhitespaceForeColor(bool use, Color color) { }
		public void SetSelectionBackColor(bool use, Color color) { }
		public void SetSelectionForeColor(bool use, Color color) { }
		public void SetFoldMarginColor(bool use, Color color) { }
		public void SetFoldMarginHighlightColor(bool use, Color color) { }
		public void SetFoldFlags(FoldFlags flags) { }

		public void AutoCCancel() { }
		public void AutoCShow(int lenEntered, string list) { }

		public void CallTipShow(int posStart, string definition) { }
		public void CallTipCancel() { }
		public void CallTipSetHlt(int hlStart, int hlEnd) { }

		public void DirectMessage(int message, IntPtr param1, IntPtr param2) { }

		public void AssignCmdKey(Keys keyDefinition, Command sciCommand) { }

		[Category("Notifications")]
		[Description("Occurs when the user types a character.")]
		public event EventHandler<CharAddedEventArgs> CharAdded;

		[Category("Notifications")]
		[Description("Occurs after autocompleted text has been inserted.")]
		public event EventHandler<AutoCSelectionEventArgs> AutoCCompleted;

		[Category("Notifications")]
		[Description("Occurs before text is inserted. Permits changing the inserted text.")]
		public event EventHandler<InsertCheckEventArgs> InsertCheck;

		[Category("Notifications")]
		[Description("Occurs when the control UI is updated.")]
		public event EventHandler<UpdateUIEventArgs> UpdateUI;
	}

	public class UpdateUIEventArgs
	{
	}

	public class CharAddedEventArgs
	{
		public char Char { get; set; }
	}

	public class InsertCheckEventArgs
	{
		public string Text { get; set; }
	}

	public class AutoCSelectionEventArgs
	{
		public string Text { get; set; }
	}
}

#endif
