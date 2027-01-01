#region ================== Copyright (c) 2022 Boris Iwanski

/*
 * This program is free software: you can redistribute it and/or modify
 *
 * it under the terms of the GNU General Public License as published by
 *
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 *    but WITHOUT ANY WARRANTY; without even the implied warranty of
 *
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.See the
 *
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program.If not, see<http://www.gnu.org/licenses/>.
 */

#endregion

#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Actions;

#endregion

namespace CodeImp.DoomBuilder.Controls
{
	// What the palette needs from the editor; MainForm implements it, tests pass a fake
	internal interface ICommandPaletteHost
	{
		IList<CommandEntry> SnapshotCommands();
		CommandEntry ResolveCommand(string id);
		void DispatchCommand(string id);
		void FocusEditor();
		bool BreakMouseInput();
		void ResumeMouseInput();
		void ReleaseKeys();
		Rectangle DisplayBounds { get; }
	}

	public partial class CommandPaletteControl : UserControl
	{
		#region ================== Constants

		private const int MAX_VISIBLE_ROWS = 12;
		private const int MAX_WIDTH = 720;
		private const int EDGE = 8;
		internal const string NO_RESULTS = "No matching commands";
		internal const string GONE = "This command is no longer available";

		#endregion

		#region ================== Variables

		private readonly ICommandPaletteHost host;
		private readonly CommandHistory history = new CommandHistory();
		private IList<CommandEntry> entries = new List<CommandEntry>();
		private List<CommandMatch> matches = new List<CommandMatch>();
		private bool opened;
		private bool mousebroken;
		private int generation;
		private Keys closekey = Keys.None;
		private Control resizesource;
		private Font boldfont;
		private Font smallfont;
		private string messagetext = "";
		private Rectangle messagebounds;

		#endregion

		#region ================== Properties

		internal bool IsOpen { get { return opened; } }

		// Keys go to the palette while it is open and holds the focus
		internal bool OwnsKeys { get { return opened && ContainsFocus; } }

		internal IList<CommandMatch> Matches { get { return matches.AsReadOnly(); } }
		internal int SelectedIndex { get { return commandlist.SelectedIndex; } }
		internal string Query { get { return commandsearch.Text; } set { commandsearch.Text = value; } }
		internal string Message { get { return messagetext; } }
		internal CommandHistory History { get { return history; } }
		internal ListBox List { get { return commandlist; } }
		internal TextBox SearchBox { get { return commandsearch; } }

		#endregion

		#region ================== Constructor

		// For the designer only
		public CommandPaletteControl() : this(null) { }

		internal CommandPaletteControl(ICommandPaletteHost host)
		{
			InitializeComponent();
			this.host = host;
			Visible = false;
			Enabled = false;
			commandlist.LostFocus += AnyLostFocus;
			commandlist.KeyDown += commandsearch_KeyDown;
			commandlist.GotFocus += commandlist_GotFocus;
			commandsearch.LostFocus += AnyLostFocus;
			Leave += AnyLostFocus;
			ApplyFonts();
		}

		private void ApplyFonts()
		{
			if(boldfont != null) boldfont.Dispose();
			if(smallfont != null) smallfont.Dispose();
			boldfont = new Font(Font, FontStyle.Bold);
			smallfont = new Font(Font.FontFamily, Math.Max(6f, Font.Size * 0.9f), FontStyle.Regular);
			commandlist.ItemHeight = Math.Min(255, Font.Height + smallfont.Height + 6);
		}

		protected override void OnFontChanged(EventArgs e)
		{
			base.OnFontChanged(e);
			ApplyFonts();
		}

		private void ReleaseOnDispose()
		{
			Close(false);
			if(boldfont != null) boldfont.Dispose();
			if(smallfont != null) smallfont.Dispose();
			boldfont = smallfont = null;
		}

		#endregion

		#region ================== Open and close

		// Opens the palette with an empty query; opening it again only refocuses the search box
		public void Open()
		{
			if(host == null) return;
			if(opened)
			{
				commandsearch.Focus();
				commandsearch.SelectAll();
				return;
			}

			mousebroken = host.BreakMouseInput();
			opened = true;
			generation++;
			closekey = Keys.None;
			try
			{
				entries = host.SnapshotCommands() ?? new List<CommandEntry>();
				commandsearch.Text = string.Empty;
				Refill();
				Enabled = true;
				Visible = true;
				BringToFront();
				resizesource = Parent;
				if(resizesource != null) resizesource.Resize += Reposition;
				LayoutPalette();
				commandsearch.Focus();
			}
			catch
			{
				Close(false);
				throw;
			}

			// Keys held when it opened never see their release here; end them once the opening action is done
			int gen = generation;
			RunLater(delegate { if(opened && gen == generation) host.ReleaseKeys(); });
		}

		// Closes the palette. With returnfocus the editor gets the focus back, moved off the palette before it hides,
		// but only when the palette has it: focus elsewhere (another control, dialog or program) is left alone.
		internal void Close(bool returnfocus)
		{
			if(!opened) return;
			opened = false;
			generation++;
			try
			{
				if(returnfocus && ContainsFocus && host != null) host.FocusEditor();
				Visible = false;
				Enabled = false;
				messagetext = "";
				if(resizesource != null) resizesource.Resize -= Reposition;
				resizesource = null;
			}
			finally
			{
				if(mousebroken)
				{
					mousebroken = false;
					if(host != null) host.ResumeMouseInput();
				}
			}
		}

		private void RunLater(MethodInvoker action)
		{
			if(IsHandleCreated && !IsDisposed) BeginInvoke(action);
		}

		// Focus moving to a row stays open; only focus outside the whole palette closes it, checked once things settle
		private void AnyLostFocus(object sender, EventArgs e)
		{
			if(!opened) return;
			int gen = generation;
			RunLater(delegate { if(opened && gen == generation && !ContainsFocus) Close(false); });
		}

		// MainForm's key routes ask this first: true swallows the key down (typed into the palette, or the
		// auto-repeat of the key that closed it). Any other key forgets the closing key.
		internal bool SwallowKeyDown(Keys key)
		{
			if(OwnsKeys) return true;
			if(closekey != Keys.None && key == closekey) return true;
			closekey = Keys.None;
			return false;
		}

		// The closing key's release went elsewhere (a dialog the command opened): don't eat its next press
		internal void ForgetCloseKey()
		{
			closekey = Keys.None;
		}

		internal bool ConsumeKeyUp(Keys key)
		{
			if(OwnsKeys) return true;
			if(closekey != Keys.None && key == closekey)
			{
				closekey = Keys.None;
				return true;
			}
			return false;
		}

		#endregion

		#region ================== Layout

		private void Reposition(object sender, EventArgs e)
		{
			Relayout();
		}

		// Also called when the display alone resizes (a docker collapses)
		internal void Relayout()
		{
			if(opened) LayoutPalette();
		}

		private Rectangle Bounds2D()
		{
			Rectangle r = (host != null) ? host.DisplayBounds : Rectangle.Empty;
			if((r.Width <= 0 || r.Height <= 0) && Parent != null) r = Parent.ClientRectangle;
			return r;
		}

		// Width capped to the editor, whole rows only, centered at the top of the display
		private void LayoutPalette()
		{
			Rectangle area = Bounds2D();
			float scale = Font.Height / 13f;
			int border = Height - ClientSize.Height;
			int width = Math.Max(160, Math.Min((int)(MAX_WIDTH * scale), area.Width - EDGE * 2));
			int inner = width - border;
			int pad = 3;

			commandsearch.SetBounds(pad, pad, inner - pad * 2, commandsearch.Height);
			int y = commandsearch.Bottom + pad;

			bool hasmessage = messagetext.Length > 0;
			int msgheight = hasmessage ? Font.Height + pad : 0;
			int fixedheight = y + msgheight + pad + border;
			int maxrows = Math.Max(1, (area.Height - EDGE * 2 - fixedheight - 4) / Math.Max(1, commandlist.ItemHeight));
			int rows = Math.Min(Math.Min(MAX_VISIBLE_ROWS, maxrows), matches.Count);

			commandlist.Visible = rows > 0;
			if(rows > 0)
			{
				commandlist.SetBounds(pad, y, inner - pad * 2, rows * commandlist.ItemHeight + 4);
				y = commandlist.Bottom + pad;
			}
			messagebounds = Rectangle.Empty;
			if(hasmessage)
			{
				messagebounds = new Rectangle(pad * 2, y, inner - pad * 4, Font.Height);
				y = messagebounds.Bottom + pad;
			}

			Size = new Size(width, y + border);
			Location = new Point(area.X + (area.Width - width) / 2, area.Y + 5);
		}

		internal int VisibleRows { get { return Math.Max(1, commandlist.ClientSize.Height / Math.Max(1, commandlist.ItemHeight)); } }

		// The message line is painted here: a Mono Label showed its strip but no text
		protected override void OnPaint(PaintEventArgs e)
		{
			base.OnPaint(e);
			if(messagetext.Length == 0 || messagebounds.IsEmpty) return;
			TextRenderer.DrawText(e.Graphics, messagetext, Font, messagebounds, SystemColors.ControlText,
				TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
		}

		#endregion

		#region ================== Rows

		// List items carry the row's full text for accessibility
		private sealed class Row
		{
			public readonly CommandMatch Match;
			public Row(CommandMatch m) { Match = m; }
			public override string ToString() { return CommandSearch.AccessibleText(Match.Entry); }
		}

		private void ShowMessage(string text)
		{
			messagetext = text ?? "";
			if(opened) LayoutPalette();
			Invalidate();
		}

		private void Refill()
		{
			matches = CommandSearch.Rank(commandsearch.Text, entries, history.Ids);
			commandlist.BeginUpdate();
			commandlist.Items.Clear();
			foreach(CommandMatch m in matches) commandlist.Items.Add(new Row(m));
			commandlist.EndUpdate();
			if(matches.Count > 0) commandlist.SelectedIndex = 0;
			ShowMessage(matches.Count == 0 ? NO_RESULTS : null);
		}

		private void SelectRow(int index)
		{
			if(matches.Count == 0) return;
			commandlist.SelectedIndex = Math.Max(0, Math.Min(matches.Count - 1, index));
		}

		private void MoveSelection(int delta, bool wrap)
		{
			if(matches.Count == 0) return;
			int index = commandlist.SelectedIndex < 0 ? 0 : commandlist.SelectedIndex + delta;
			if(wrap) index = ((index % matches.Count) + matches.Count) % matches.Count;
			SelectRow(index);
		}

		#endregion

		#region ================== Activation

		// The one path Enter and a row click take: re-check the live state, refuse with the reason, else close
		// and run the action once. Returns true when it dispatched.
		internal bool Activate(int index, Keys key)
		{
			if(!opened || host == null || index < 0 || index >= matches.Count) return false;
			string id = matches[index].Entry.Id;
			CommandEntry live = host.ResolveCommand(id);
			if(live == null || !live.Enabled)
			{
				ShowMessage(live == null ? GONE : live.Reason);
				return false;
			}

			closekey = key;
			Close(true);
			history.Promote(id);
			string ilogprevious = InteractionLog.BeginAmbient("palette");
			try { host.DispatchCommand(id); }
			finally { InteractionLog.EndAmbient(ilogprevious); }
			return true;
		}

		#endregion

		#region ================== Events

		private void commandsearch_TextChanged(object sender, EventArgs e)
		{
			if(!opened) return;
			Refill();
			LayoutPalette();
		}

		private void commandsearch_KeyDown(object sender, KeyEventArgs e)
		{
			bool handled = true;
			switch(e.KeyCode)
			{
				case Keys.Escape: closekey = Keys.Escape; Close(true); break;
				case Keys.Down: MoveSelection(1, true); break;
				case Keys.Up: MoveSelection(-1, true); break;
				case Keys.PageDown: MoveSelection(VisibleRows, false); break;
				case Keys.PageUp: MoveSelection(-VisibleRows, false); break;
				case Keys.Enter: Activate(commandlist.SelectedIndex, Keys.Enter); break;
				default: handled = false; break;
			}
			if(handled)
			{
				e.Handled = true;
				e.SuppressKeyPress = true;
			}
		}

		// Typing stays in the search box: a press on a row that never became a click leaves no keyboard dead end
		private void commandlist_GotFocus(object sender, EventArgs e)
		{
			int gen = generation;
			RunLater(delegate { if(opened && gen == generation && commandlist.Focused) commandsearch.Focus(); });
		}

		private void commandlist_MouseClick(object sender, MouseEventArgs e)
		{
			if(e.Button != MouseButtons.Left) return;
			int index = commandlist.IndexFromPoint(e.Location);
			if(index < 0 || index >= matches.Count || !commandlist.GetItemRectangle(index).Contains(e.Location))
			{
				if(opened) commandsearch.Focus();
				return;
			}
			SelectRow(index);
			if(!Activate(index, Keys.None) && opened) commandsearch.Focus();
		}

		private void commandlist_DrawItem(object sender, DrawItemEventArgs e)
		{
			if(e.Index < 0 || e.Index >= matches.Count) return;
			CommandMatch m = matches[e.Index];
			CommandEntry entry = m.Entry;
			bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
			Rectangle r = e.Bounds;
			Graphics g = e.Graphics;

			Color back = (selected && entry.Enabled) ? SystemColors.Highlight : SystemColors.Window;
			Color fore = (selected && entry.Enabled) ? SystemColors.HighlightText : (entry.Enabled ? SystemColors.WindowText : SystemColors.GrayText);
			Color muted = (selected && entry.Enabled) ? SystemColors.HighlightText : SystemColors.GrayText;
			using(SolidBrush b = new SolidBrush(back)) g.FillRectangle(b, r);

			// A disabled row is never filled as a selection: an outline says where Enter would go
			if(selected && !entry.Enabled)
				using(Pen p = new Pen(SystemColors.Highlight)) g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);

			const TextFormatFlags FLAGS = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
			int pad = 4;
			int line1 = r.Y + 2;
			int line2 = line1 + Font.Height + 1;

			// Right side: path, then keys
			string keys = (entry.Keys != null && entry.Keys.Length > 0) ? string.Join(", ", entry.Keys) : "";
			int keyswidth = keys.Length > 0 ? TextRenderer.MeasureText(g, keys, Font, Size.Empty, FLAGS).Width : 0;
			string path = entry.Path ?? "";
			int maxpath = Math.Max(0, r.Width / 3);
			int pathwidth = path.Length > 0 ? Math.Min(maxpath, TextRenderer.MeasureText(g, path, Font, Size.Empty, FLAGS).Width) : 0;
			int right = r.Right - pad;
			if(keyswidth > 0)
			{
				TextRenderer.DrawText(g, keys, Font, new Rectangle(right - keyswidth, line1, keyswidth, Font.Height), fore, FLAGS);
				right -= keyswidth + pad * 3;
			}
			if(pathwidth > 0)
			{
				TextRenderer.DrawText(g, path, Font, new Rectangle(right - pathwidth, line1, pathwidth, Font.Height), muted, FLAGS | TextFormatFlags.EndEllipsis);
				right -= pathwidth + pad * 3;
			}

			// Title with the matched ranges bold, or plain with an ellipsis when it doesn't fit
			Rectangle titlebox = new Rectangle(r.X + pad, line1, Math.Max(0, right - r.X - pad), Font.Height);
			DrawTitle(g, entry.Title ?? "", m.Spans, titlebox, fore, FLAGS);

			// Second line: the reason before the alias before the description
			string second;
			if(!entry.Enabled && !string.IsNullOrEmpty(entry.Reason)) second = entry.Reason;
			else if(!string.IsNullOrEmpty(m.Alias)) second = "Also matches: " + m.Alias;
			else second = entry.Description ?? "";
			if(second.Length > 0)
				TextRenderer.DrawText(g, second, smallfont, new Rectangle(r.X + pad, line2, Math.Max(0, r.Width - pad * 2), smallfont.Height), muted, FLAGS | TextFormatFlags.EndEllipsis);
		}

		// MeasureText drops edge spaces, which glued a bold match to the word before it
		internal static int SegmentWidth(IDeviceContext g, string text, Font font, TextFormatFlags flags)
		{
			if(string.IsNullOrEmpty(text)) return 0;
			int spaces = (text.Length - text.TrimStart(' ').Length) + (text.Length - text.TrimEnd(' ').Length);
			if(text.Trim(' ').Length == 0) spaces = text.Length;
			int space = TextRenderer.MeasureText(g, "a a", font, Size.Empty, flags).Width - TextRenderer.MeasureText(g, "aa", font, Size.Empty, flags).Width;
			int core = text.Trim(' ').Length == 0 ? 0 : TextRenderer.MeasureText(g, text.Trim(' '), font, Size.Empty, flags).Width;
			return core + spaces * Math.Max(1, space);
		}

		private void DrawTitle(Graphics g, string title, List<int[]> spans, Rectangle box, Color color, TextFormatFlags flags)
		{
			if(spans == null || spans.Count == 0)
			{
				TextRenderer.DrawText(g, title, Font, box, color, flags | TextFormatFlags.EndEllipsis);
				return;
			}

			// Segments alternate regular and bold
			List<KeyValuePair<string, bool>> parts = new List<KeyValuePair<string, bool>>();
			int at = 0;
			foreach(int[] s in spans)
			{
				int start = Math.Max(at, Math.Min(title.Length, s[0]));
				int end = Math.Max(start, Math.Min(title.Length, s[1]));
				if(start > at) parts.Add(new KeyValuePair<string, bool>(title.Substring(at, start - at), false));
				if(end > start) parts.Add(new KeyValuePair<string, bool>(title.Substring(start, end - start), true));
				at = end;
			}
			if(at < title.Length) parts.Add(new KeyValuePair<string, bool>(title.Substring(at), false));

			int total = 0;
			int[] widths = new int[parts.Count];
			for(int i = 0; i < parts.Count; i++)
			{
				widths[i] = SegmentWidth(g, parts[i].Key, parts[i].Value ? boldfont : Font, flags);
				total += widths[i];
			}
			if(total > box.Width)
			{
				TextRenderer.DrawText(g, title, Font, box, color, flags | TextFormatFlags.EndEllipsis);
				return;
			}

			int x = box.X;
			for(int i = 0; i < parts.Count; i++)
			{
				TextRenderer.DrawText(g, parts[i].Key, parts[i].Value ? boldfont : Font, new Rectangle(x, box.Y, widths[i], box.Height), color, flags);
				x += widths[i];
			}
		}

		#endregion
	}
}
