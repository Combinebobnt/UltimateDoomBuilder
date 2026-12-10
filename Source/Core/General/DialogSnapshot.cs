#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Controls;

#endregion

namespace CodeImp.DoomBuilder
{
	// The interaction log's view of a dialog's input controls: their values when it was shown, so the
	// close line can name what changed. Values stay in memory; only control names are ever written.
	internal sealed class DialogSnapshot
	{
		#region ================== Constants

		internal const int MAX_CONTROLS = 2000;
		internal const int MAX_ENTRIES = 16;
		private const int MAX_CLICKS = 1000;

		#endregion

		#region ================== Variables

		private sealed class Item
		{
			internal Control Control;
			internal object Value;
			internal bool Multi; // a texture box shown blank for a selection with mixed names
		}

		private sealed class ClickRecorder
		{
			internal readonly List<string> Clicks = new List<string>();
		}

		private static readonly ConditionalWeakTable<Control, ClickRecorder> recorders = new ConditionalWeakTable<Control, ClickRecorder>();
		private static readonly Regex Identifier = new Regex("^[A-Za-z_][A-Za-z0-9_]*$");

		private readonly Control root;
		private readonly List<Item> items = new List<Item>();
		private readonly ClickRecorder clicks;
		private bool truncated;

		#endregion

		#region ================== Properties

		internal bool Truncated { get { return truncated; } }
		internal IList<string> Clicked { get { return clicks.Clicks; } }

		#endregion

		#region ================== Constructor

		private DialogSnapshot(Control root)
		{
			this.root = root;
			bool attach = false;
			ClickRecorder r;
			if(!recorders.TryGetValue(root, out r))
			{
				r = new ClickRecorder();
				recorders.Add(root, r);
				attach = true; // once per form instance: cached forms are shown again
			}
			clicks = r;
			clicks.Clicks.Clear();
			Walk(attach);
		}

		internal static DialogSnapshot Take(Control root)
		{
			return new DialogSnapshot(root);
		}

		#endregion

		#region ================== Methods

		private void Walk(bool attach)
		{
			Stack<Control> stack = new Stack<Control>();
			stack.Push(root);
			int seen = 0;
			while(stack.Count > 0)
			{
				Control c = stack.Pop();
				if(c != root)
				{
					if(++seen > MAX_CONTROLS) { truncated = true; return; }
					if(attach && c is Button) c.Click += OnButtonClick;
					object v;
					if(TryValue(c, out v))
					{
						ImageSelectorControl image = c as ImageSelectorControl;
						items.Add(new Item { Control = c, Value = v, Multi = image != null && image.MultipleTextures });
						continue; // a value control's children are its own parts
					}
				}
				// Reverse, so the walk visits controls in their collection order
				for(int i = c.Controls.Count - 1; i >= 0; i--) stack.Push(c.Controls[i]);
			}
		}

		private void OnButtonClick(object sender, EventArgs e)
		{
			// Kept past MAX_ENTRIES so Join can write the "+N" overflow count
			if(clicks.Clicks.Count < MAX_CLICKS) clicks.Clicks.Add(Name((Control)sender));
		}

		private static bool TryValue(Control c, out object v)
		{
			if(c is ImageSelectorControl) v = ((ImageSelectorControl)c).TextureName;
			else if(c is TextBoxBase) v = c.Text;
			else if(c is ComboBox) v = c.Text;
			else if(c is CheckBox) v = ((CheckBox)c).CheckState;
			else if(c is RadioButton) v = ((RadioButton)c).Checked;
			else if(c is NumericUpDown) v = ((NumericUpDown)c).Value;
			else if(c is TrackBar) v = ((TrackBar)c).Value;
			else if(c is DataGridView) v = GridHash((DataGridView)c);
			else { v = null; return false; }
			if(c is ImageSelectorControl) ((ImageSelectorControl)c).ResetChangeRoute();
			return true;
		}

		private static long GridHash(DataGridView grid)
		{
			unchecked
			{
				long h = (long)14695981039346656037UL;
				foreach(DataGridViewRow row in grid.Rows)
				{
					foreach(DataGridViewCell cell in row.Cells)
					{
						object o = cell.Value;
						string s = o != null ? o.ToString() : "\u0001";
						foreach(char ch in s) { h ^= ch; h *= 1099511628211L; }
						h ^= 0x1F; h *= 1099511628211L;
					}
					h ^= 0x1E; h *= 1099511628211L;
				}
				return h;
			}
		}

		// Entries for the controls whose value differs from the snapshot, in walk order
		internal List<string> Changed()
		{
			List<string> changed = new List<string>();
			foreach(Item item in items)
			{
				Control c = item.Control;
				if(c.IsDisposed) continue;
				object now;
				if(!TryCurrent(c, out now) || Equals(now, item.Value)) continue;
				string entry = Name(c);
				ImageSelectorControl image = c as ImageSelectorControl;
				if(image != null)
					entry += ":" + (image.ChangeRoute ?? "other") + ":" + (item.Multi ? "multi" : InteractionTexBatch.DiffClass((string)item.Value, (string)now));
				changed.Add(entry);
			}
			return changed;
		}

		private static bool TryCurrent(Control c, out object v)
		{
			if(c is ImageSelectorControl) { v = ((ImageSelectorControl)c).TextureName; return true; }
			if(c is TextBoxBase || c is ComboBox) { v = c.Text; return true; }
			if(c is CheckBox) { v = ((CheckBox)c).CheckState; return true; }
			if(c is RadioButton) { v = ((RadioButton)c).Checked; return true; }
			if(c is NumericUpDown) { v = ((NumericUpDown)c).Value; return true; }
			if(c is TrackBar) { v = ((TrackBar)c).Value; return true; }
			if(c is DataGridView) { v = GridHash((DataGridView)c); return true; }
			v = null;
			return false;
		}

		// "<nearest named ancestor>.<name>", with "#<sibling index>" for a control without a usable name
		internal string Name(Control c)
		{
			string own = Usable(c.Name) ? c.Name : "#" + (c.Parent != null ? c.Parent.Controls.IndexOf(c) : 0);
			for(Control p = c.Parent; p != null && p != root; p = p.Parent)
				if(Usable(p.Name)) return p.Name + "." + own;
			return own;
		}

		private static bool Usable(string name)
		{
			return !string.IsNullOrEmpty(name) && Identifier.IsMatch(name);
		}

		// Up to MAX_ENTRIES, then "+N" for the rest
		internal static string Join(IList<string> entries)
		{
			StringBuilder sb = new StringBuilder();
			int n = Math.Min(entries.Count, MAX_ENTRIES);
			for(int i = 0; i < n; i++)
			{
				if(i > 0) sb.Append(',');
				sb.Append(entries[i]);
			}
			if(entries.Count > n) sb.Append(",+").Append(entries.Count - n);
			return sb.ToString();
		}

		#endregion
	}
}
