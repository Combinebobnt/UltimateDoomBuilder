#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// Edits one MapQuery: kind, match mode, scope and the rule list, laid out like the Things filter dialog's rules
	internal class MapQueryRulesEditor : UserControl
	{
		#region ================== Types

		private sealed class Item
		{
			public readonly object Value;
			private readonly string title;
			public Item(object value, string title) { Value = value; this.title = title; }
			public override string ToString() { return title; }
		}

		#endregion

		#region ================== Variables

		private readonly MapQuery query = new MapQuery();
		private bool settingup;

		private ComboBox kindcombo, modecombo, scopecombo;
		private DataGridView grid;
		private ComboBox subjectcombo, keycombo, operatorcombo, valuecombo;
		private Button browsebutton, addbutton, removebutton;
		private Label errorlabel;
		private ToolTip tooltip;

		#endregion

		#region ================== Properties

		public MapQuery Query { get { return query; } }
		public event EventHandler QueryChanged;

		private int RuleCount { get { return (query.Kind == MapQueryKind.Things ? query.ThingRules.Count : 0) + query.Rules.Count; } }
		private int SelectedIndex { get { return (grid.SelectedRows.Count > 0 ? grid.SelectedRows[0].Index : -1); } }

		#endregion

		#region ================== Constructor

		public MapQueryRulesEditor()
		{
			BuildControls();
			settingup = true;
			foreach(MapQueryKind k in Enum.GetValues(typeof(MapQueryKind))) kindcombo.Items.Add(new Item(k, MapQuerySubjects.KindTitle(k)));
			modecombo.Items.Add(new Item(ThingsFilterMatchMode.All, "All rules"));
			modecombo.Items.Add(new Item(ThingsFilterMatchMode.Any, "Any rule"));
			kindcombo.SelectedIndex = 0;
			modecombo.SelectedIndex = 0;
			settingup = false;
			FillScopes();
			ShowRules(0);
		}

		private void BuildControls()
		{
			SuspendLayout();
			Size = new Size(356, 256);
			tooltip = new ToolTip();

			Controls.Add(MakeLabel("Kind:", 0, 6));
			kindcombo = MakeCombo(44, 3, 104, ComboBoxStyle.DropDownList);
			kindcombo.SelectedIndexChanged += kindcombo_SelectedIndexChanged;
			Controls.Add(MakeLabel("Scope:", 156, 6));
			scopecombo = MakeCombo(202, 3, 154, ComboBoxStyle.DropDownList);
			scopecombo.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
			scopecombo.SelectedIndexChanged += delegate { if(!settingup && scopecombo.SelectedItem != null) { query.Scope = (MapQueryScope)((Item)scopecombo.SelectedItem).Value; OnQueryChanged(); } };
			Controls.Add(MakeLabel("Match:", 0, 33));
			modecombo = MakeCombo(44, 30, 104, ComboBoxStyle.DropDownList);
			modecombo.SelectedIndexChanged += delegate { if(!settingup && modecombo.SelectedItem != null) { query.MatchMode = (ThingsFilterMatchMode)((Item)modecombo.SelectedItem).Value; OnQueryChanged(); } };
			tooltip.SetToolTip(scopecombo, "Selection scopes use what was selected when Find and Replace opened");

			grid = new DataGridView();
			grid.Location = new Point(0, 57);
			grid.Size = new Size(356, 108);
			grid.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
			grid.AllowUserToAddRows = false;
			grid.AllowUserToDeleteRows = false;
			grid.AllowUserToResizeRows = false;
			grid.BackgroundColor = SystemColors.Window;
			grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
			grid.MultiSelect = false;
			grid.ReadOnly = true;
			grid.RowHeadersVisible = false;
			grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
			grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
			grid.Columns.Add("subject", "Subject");
			grid.Columns.Add("key", "Key");
			grid.Columns.Add("operator", "Operator");
			grid.Columns.Add("value", "Value");
			foreach(DataGridViewColumn c in grid.Columns) c.SortMode = DataGridViewColumnSortMode.NotSortable;
			grid.Columns[1].FillWeight = 60;
			grid.Columns[2].FillWeight = 130;
			grid.SelectionChanged += delegate { if(!settingup) LoadEditor(); };
			Controls.Add(grid);

			subjectcombo = MakeCombo(0, 170, 124, ComboBoxStyle.DropDownList);
			subjectcombo.Anchor = AnchorStyles.Top | AnchorStyles.Left;
			subjectcombo.SelectedIndexChanged += subjectcombo_SelectedIndexChanged;
			keycombo = MakeCombo(128, 170, 100, ComboBoxStyle.DropDownList);
			keycombo.Anchor = AnchorStyles.Top | AnchorStyles.Left;
			keycombo.SelectedIndexChanged += delegate { KeyEdited(); };
			keycombo.TextUpdate += delegate { KeyEdited(); };
			operatorcombo = MakeCombo(232, 170, 124, ComboBoxStyle.DropDownList);
			operatorcombo.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
			operatorcombo.SelectedIndexChanged += operatorcombo_SelectedIndexChanged;

			valuecombo = MakeCombo(0, 197, 326, ComboBoxStyle.DropDown);
			valuecombo.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
			valuecombo.TextChanged += delegate { ValueEdited(); };
			tooltip.SetToolTip(valuecombo, "Numbers: a list with ranges, like 3001-3006, 9. Text: case-insensitive.");
			browsebutton = new Button();
			browsebutton.Location = new Point(330, 196);
			browsebutton.Size = new Size(26, 23);
			browsebutton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
			browsebutton.Text = "...";
			browsebutton.UseVisualStyleBackColor = true;
			browsebutton.Click += browsebutton_Click;
			Controls.Add(browsebutton);

			addbutton = MakeButton("Add rule", 0, 226);
			addbutton.Click += addbutton_Click;
			removebutton = MakeButton("Remove", 80, 226);
			removebutton.Click += removebutton_Click;

			errorlabel = new Label();
			errorlabel.Location = new Point(162, 224);
			errorlabel.Size = new Size(194, 32);
			errorlabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
			errorlabel.ForeColor = UITheme.Pick(Color.Red, UITheme.DarkWarningText);
			Controls.Add(errorlabel);
			ResumeLayout(false);
		}

		// Rows stack up from the bottom by their real heights and the grid takes what's left; with
		// bottom anchors, Mono let the grid grow over the edit row
		protected override void OnLayout(LayoutEventArgs e)
		{
			base.OnLayout(e);
			if(grid == null) return;
			const int gap = 4;
			int y = ClientSize.Height - addbutton.Height;
			addbutton.Top = removebutton.Top = y;
			errorlabel.Top = y - 2;
			errorlabel.Height = addbutton.Height + 7;
			y -= gap + Math.Max(valuecombo.Height, browsebutton.Height);
			valuecombo.Top = y;
			browsebutton.Top = y + (valuecombo.Height - browsebutton.Height) / 2;
			y -= gap + subjectcombo.Height;
			subjectcombo.Top = keycombo.Top = operatorcombo.Top = y;
			grid.Height = Math.Max(48, y - gap - grid.Top);
		}

		private Label MakeLabel(string text, int x, int y)
		{
			Label l = new Label();
			l.AutoSize = true;
			l.Location = new Point(x, y);
			l.Text = text;
			return l;
		}

		private ComboBox MakeCombo(int x, int y, int width, ComboBoxStyle style)
		{
			ComboBox c = new ComboBox();
			c.DropDownStyle = style;
			c.Location = new Point(x, y);
			c.Size = new Size(width, 21);
			c.MaxDropDownItems = 16;
			Controls.Add(c);
			return c;
		}

		private Button MakeButton(string text, int x, int y)
		{
			Button b = new Button();
			b.Location = new Point(x, y);
			b.Size = new Size(76, 25);
			b.Anchor = AnchorStyles.Top | AnchorStyles.Left;
			b.Text = text;
			b.UseVisualStyleBackColor = true;
			Controls.Add(b);
			return b;
		}

		#endregion

		#region ================== Rule access

		// Thing rules and other rules share the editor through these. A thing query lists its
		// ThingsFilterRules first, then its reference rules
		private bool IsThingRow(int i) { return (query.Kind == MapQueryKind.Things && i < query.ThingRules.Count); }
		private int OtherIndex(int i) { return (query.Kind == MapQueryKind.Things ? i - query.ThingRules.Count : i); }
		private object SubjectOf(int i) { return (IsThingRow(i) ? (object)query.ThingRules[i].Subject : query.Rules[OtherIndex(i)].Subject); }
		private ThingsFilterRuleOperator OperatorOf(int i) { return (IsThingRow(i) ? query.ThingRules[i].Operator : query.Rules[OtherIndex(i)].Operator); }
		private string KeyOf(int i) { return (IsThingRow(i) ? query.ThingRules[i].Key : query.Rules[OtherIndex(i)].Key); }
		private string ValueOf(int i) { return (IsThingRow(i) ? query.ThingRules[i].Value : query.Rules[OtherIndex(i)].Value); }

		// Moving a thing rule to a reference subject (or back) moves it between the lists; returns its new row
		private int SetSubject(int i, object s)
		{
			if(IsThingRow(i) && s is ThingsFilterRuleSubject) { query.ThingRules[i].Subject = (ThingsFilterRuleSubject)s; return i; }
			if(!IsThingRow(i) && s is MapQuerySubject) { query.Rules[OtherIndex(i)].Subject = (MapQuerySubject)s; return i; }

			string value = ValueOf(i);
			if(IsThingRow(i))
			{
				query.ThingRules.RemoveAt(i);
				query.Rules.Add(new MapQueryRule((MapQuerySubject)s, MapQuerySubjects.OperatorsFor((MapQuerySubject)s)[0], "", value));
				return RuleCount - 1;
			}
			query.Rules.RemoveAt(OtherIndex(i));
			ThingsFilterRuleSubject ts = (ThingsFilterRuleSubject)s;
			query.ThingRules.Add(new ThingsFilterRule(ts, ThingsFilterRule.OperatorsFor(ts)[0], "", value));
			return query.ThingRules.Count - 1;
		}

		private void SetOperator(int i, ThingsFilterRuleOperator o)
		{
			if(IsThingRow(i)) query.ThingRules[i].Operator = o;
			else query.Rules[OtherIndex(i)].Operator = o;
		}

		private void SetKey(int i, string k)
		{
			if(IsThingRow(i)) query.ThingRules[i].Key = k;
			else query.Rules[OtherIndex(i)].Key = k;
		}

		private void SetValue(int i, string v)
		{
			if(IsThingRow(i)) query.ThingRules[i].Value = v;
			else query.Rules[OtherIndex(i)].Value = v;
		}

		private IEnumerable<Item> Subjects()
		{
			if(query.Kind == MapQueryKind.Things)
				foreach(ThingsFilterRuleSubject s in ThingsFilterRule.AllSubjects) yield return new Item(s, ThingsFilterRule.SubjectTitle(s));
			foreach(MapQuerySubject s in MapQuerySubjects.SubjectsFor(query.Kind)) yield return new Item(s, MapQuerySubjects.SubjectTitle(s));
		}

		private const string ScriptTextHint = "References in script text, like Thing_Activate(5) in ACS, aren't seen";

		private string SubjectTitle(object s)
		{
			return (s is ThingsFilterRuleSubject ? ThingsFilterRule.SubjectTitle((ThingsFilterRuleSubject)s) : MapQuerySubjects.SubjectTitle((MapQuerySubject)s));
		}

		private ThingsFilterRuleOperator[] OperatorsFor(object s)
		{
			return (s is ThingsFilterRuleSubject ? ThingsFilterRule.OperatorsFor((ThingsFilterRuleSubject)s) : MapQuerySubjects.OperatorsFor((MapQuerySubject)s));
		}

		private string OperatorTitle(object s, ThingsFilterRuleOperator o)
		{
			return (s is ThingsFilterRuleSubject ? ThingsFilterRule.OperatorTitle((ThingsFilterRuleSubject)s, o) : MapQuerySubjects.OperatorTitle((MapQuerySubject)s, o));
		}

		private bool UsesKey(object s)
		{
			return (s is ThingsFilterRuleSubject ? ThingsFilterRule.UsesKey((ThingsFilterRuleSubject)s) : MapQuerySubjects.UsesKey((MapQuerySubject)s));
		}

		private bool UsesValue(object s, ThingsFilterRuleOperator o)
		{
			return (s is ThingsFilterRuleSubject ? ThingsFilterRule.UsesValue((ThingsFilterRuleSubject)s, o) : MapQuerySubjects.UsesValue((MapQuerySubject)s, o));
		}

		// Free-text keys are UDMF field names; the rest pick from a list
		private static bool KeyIsText(object s)
		{
			return (s is ThingsFilterRuleSubject ? (ThingsFilterRuleSubject)s == ThingsFilterRuleSubject.Field : (MapQuerySubject)s == MapQuerySubject.Field);
		}

		private List<Item> KeyItems(object s)
		{
			List<Item> items = new List<Item>();
			IDictionary<string, string> flags = null;
			if(s is ThingsFilterRuleSubject)
			{
				switch((ThingsFilterRuleSubject)s)
				{
					case ThingsFilterRuleSubject.Flag: flags = General.Map.Config.ThingFlags; break;
					case ThingsFilterRuleSubject.Arg: for(int i = 0; i < 5; i++) items.Add(new Item(i.ToString(CultureInfo.InvariantCulture), "Arg " + i)); break;
					case ThingsFilterRuleSubject.MatchesFilter:
						HashSet<string> seen = new HashSet<string>();
						IEnumerable<ThingsFilter> filters = ThingsRuleSet.CurrentMapFilters;
						if(filters != null)
							foreach(ThingsFilter f in filters)
								if(seen.Add(f.Name)) items.Add(new Item(f.Name, f.Name));
						break;
				}
			}
			else
			{
				switch((MapQuerySubject)s)
				{
					case MapQuerySubject.Flag: flags = (query.Kind == MapQueryKind.Sectors ? General.Map.Config.SectorFlags : General.Map.Config.LinedefFlags); break;
					case MapQuerySubject.Arg: for(int i = 0; i < 5; i++) items.Add(new Item(i.ToString(CultureInfo.InvariantCulture), "Arg " + i)); break;
					case MapQuerySubject.FrontTexture:
					case MapQuerySubject.BackTexture:
						foreach(string slot in MapQuerySubjects.TextureSlots) items.Add(new Item(slot, slot));
						break;
					case MapQuerySubject.References:
						foreach(string slot in MapQuerySubjects.TargetSlots) items.Add(new Item(slot, slot));
						break;
				}
			}
			if(flags != null)
				foreach(KeyValuePair<string, string> f in flags) items.Add(new Item(f.Key, f.Value));
			return items;
		}

		private string KeyTitle(object s, string key)
		{
			if(!UsesKey(s) || KeyIsText(s)) return key;
			foreach(Item item in KeyItems(s))
				if(string.Equals((string)item.Value, key, StringComparison.Ordinal)) return item.ToString();
			return key;
		}

		private string RuleError(int i)
		{
			if(!IsThingRow(i)) return query.Rules[OtherIndex(i)].ErrorFor(query.Kind);
			return new ThingsRuleSet(query.ThingRules, query.MatchMode, ThingsRuleSet.CurrentMapFilters).RuleError(query.ThingRules[i]);
		}

		private bool RuleSkipped(int i)
		{
			if(!IsThingRow(i)) return false;
			return !new ThingsRuleSet(query.ThingRules, query.MatchMode, ThingsRuleSet.CurrentMapFilters).IsAvailable(query.ThingRules[i]);
		}

		#endregion

		#region ================== Grid and editor

		private void FillScopes()
		{
			settingup = true;
			scopecombo.Items.Clear();
			foreach(MapQueryScope s in MapQuerySubjects.ScopesFor(query.Kind)) scopecombo.Items.Add(new Item(s, MapQuerySubjects.ScopeTitle(s)));
			if(Array.IndexOf(MapQuerySubjects.ScopesFor(query.Kind), query.Scope) < 0) query.Scope = MapQueryScope.WholeMap;
			scopecombo.SelectedIndex = FindItem(scopecombo, query.Scope);
			settingup = false;
		}

		private void ShowRules(int select)
		{
			settingup = true;
			grid.Rows.Clear();
			for(int i = 0; i < RuleCount; i++) grid.Rows.Add();
			RefreshRows();
			grid.ClearSelection();
			if(RuleCount > 0)
			{
				select = Math.Max(0, Math.Min(select, RuleCount - 1));
				grid.Rows[select].Selected = true;
				grid.CurrentCell = grid.Rows[select].Cells[0];
			}
			settingup = false;
			LoadEditor();
		}

		private void RefreshRows()
		{
			for(int i = 0; i < RuleCount && i < grid.Rows.Count; i++)
			{
				object s = SubjectOf(i);
				ThingsFilterRuleOperator o = OperatorOf(i);
				DataGridViewRow row = grid.Rows[i];
				row.Cells[0].Value = SubjectTitle(s);
				row.Cells[1].Value = (UsesKey(s) ? KeyTitle(s, KeyOf(i)) : "");
				row.Cells[2].Value = OperatorTitle(s, o);
				row.Cells[3].Value = (UsesValue(s, o) ? ValueOf(i) : "");

				string error = RuleError(i);
				string tip = (s is MapQuerySubject && MapQuerySubjects.NeedsReferences((MapQuerySubject)s) ? ScriptTextHint : "");
				Color color = SystemColors.WindowText;
				if(RuleSkipped(i))
				{
					color = SystemColors.GrayText;
					tip = "Not available in this map format; this rule is skipped";
				}
				else if(error != null)
				{
					color = UITheme.Pick(Color.Red, UITheme.DarkWarningText);
					tip = error;
				}
				row.DefaultCellStyle.ForeColor = color;
				row.DefaultCellStyle.SelectionForeColor = (color == SystemColors.WindowText ? SystemColors.HighlightText : color);
				foreach(DataGridViewCell cell in row.Cells) cell.ToolTipText = tip;
			}

			// Mono doesn't repaint the selected row when only its style changes
			grid.Invalidate();
		}

		// Shows the selected rule in the edit row
		private void LoadEditor()
		{
			int i = SelectedIndex;
			bool has = (i >= 0 && i < RuleCount);
			settingup = true;

			removebutton.Enabled = has;
			subjectcombo.Enabled = operatorcombo.Enabled = valuecombo.Enabled = has;
			subjectcombo.Items.Clear();
			foreach(Item item in Subjects()) subjectcombo.Items.Add(item);

			if(!has)
			{
				subjectcombo.SelectedIndex = -1;
				keycombo.Items.Clear();
				keycombo.Enabled = false;
				operatorcombo.Items.Clear();
				valuecombo.Items.Clear();
				valuecombo.Text = "";
				browsebutton.Enabled = false;
				errorlabel.Text = (RuleCount == 0 ? "No rules: everything in scope matches." : "");
				settingup = false;
				return;
			}

			object s = SubjectOf(i);
			subjectcombo.SelectedIndex = FindItem(subjectcombo, s);
			tooltip.SetToolTip(subjectcombo, (s is MapQuerySubject && MapQuerySubjects.NeedsReferences((MapQuerySubject)s) ? ScriptTextHint : ""));

			// Key
			keycombo.Items.Clear();
			bool keytext = KeyIsText(s);
			keycombo.DropDownStyle = (keytext ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList);
			keycombo.Enabled = UsesKey(s);
			if(keytext)
			{
				keycombo.Text = KeyOf(i);
			}
			else if(UsesKey(s))
			{
				foreach(Item item in KeyItems(s)) keycombo.Items.Add(item);
				string key = KeyOf(i);
				if(key.Length > 0 && FindItem(keycombo, key) < 0) keycombo.Items.Add(new Item(key, key + " (unknown)"));
				keycombo.SelectedIndex = FindItem(keycombo, key);
			}

			// Operators
			operatorcombo.Items.Clear();
			foreach(ThingsFilterRuleOperator o in OperatorsFor(s)) operatorcombo.Items.Add(new Item(o, OperatorTitle(s, o)));
			operatorcombo.SelectedIndex = FindItem(operatorcombo, OperatorOf(i));

			// Value, with category names offered for the category subject
			valuecombo.Items.Clear();
			if(s is ThingsFilterRuleSubject && (ThingsFilterRuleSubject)s == ThingsFilterRuleSubject.Category && General.Map.Data != null)
				AddCategoryNames(General.Map.Data.ThingCategories);
			if(valuecombo.Text != ValueOf(i)) valuecombo.Text = ValueOf(i);
			valuecombo.Enabled = UsesValue(s, OperatorOf(i));
			browsebutton.Enabled = valuecombo.Enabled && CanBrowse(s);

			errorlabel.Text = (RuleError(i) ?? "");
			settingup = false;
		}

		private void AddCategoryNames(IEnumerable<ThingCategory> cats)
		{
			foreach(ThingCategory c in cats)
			{
				valuecombo.Items.Add(c.Name);
				AddCategoryNames(c.Children);
			}
		}

		private static int FindItem(ComboBox box, object value)
		{
			for(int i = 0; i < box.Items.Count; i++)
			{
				Item item = box.Items[i] as Item;
				if(item != null && Equals(item.Value, value)) return i;
			}
			return -1;
		}

		private void RuleEdited()
		{
			RefreshRows();
			int i = SelectedIndex;
			if(i >= 0 && i < RuleCount) errorlabel.Text = (RuleError(i) ?? "");
			OnQueryChanged();
		}

		private void OnQueryChanged()
		{
			if(QueryChanged != null) QueryChanged(this, EventArgs.Empty);
		}

		#endregion

		#region ================== Events

		// Rules that don't apply to the new kind are dropped
		private void kindcombo_SelectedIndexChanged(object sender, EventArgs e)
		{
			if(settingup || kindcombo.SelectedItem == null) return;
			MapQueryKind kind = (MapQueryKind)((Item)kindcombo.SelectedItem).Value;
			if(kind == query.Kind) return;
			if(query.Kind == MapQueryKind.Things) query.ThingRules.Clear();
			query.Kind = kind;
			query.Rules.RemoveAll(r => !MapQuerySubjects.AppliesTo(r.Subject, kind));
			FillScopes();
			ShowRules(0);
			OnQueryChanged();
		}

		private void subjectcombo_SelectedIndexChanged(object sender, EventArgs e)
		{
			int i = SelectedIndex;
			if(settingup || i < 0 || subjectcombo.SelectedItem == null) return;
			object s = ((Item)subjectcombo.SelectedItem).Value;
			if(Equals(s, SubjectOf(i))) return;

			// A new subject starts with its first operator and an empty key
			i = SetSubject(i, s);
			SetKey(i, "");
			SetOperator(i, OperatorsFor(s)[0]);
			ShowRules(i);
			RuleEdited();
		}

		private void KeyEdited()
		{
			int i = SelectedIndex;
			if(settingup || i < 0) return;
			object s = SubjectOf(i);
			if(KeyIsText(s)) SetKey(i, keycombo.Text.Trim());
			else if(keycombo.SelectedItem is Item) SetKey(i, (string)((Item)keycombo.SelectedItem).Value);
			RuleEdited();
		}

		private void operatorcombo_SelectedIndexChanged(object sender, EventArgs e)
		{
			int i = SelectedIndex;
			if(settingup || i < 0 || operatorcombo.SelectedItem == null) return;
			SetOperator(i, (ThingsFilterRuleOperator)((Item)operatorcombo.SelectedItem).Value);
			settingup = true;
			valuecombo.Enabled = UsesValue(SubjectOf(i), OperatorOf(i));
			browsebutton.Enabled = valuecombo.Enabled && CanBrowse(SubjectOf(i));
			settingup = false;
			RuleEdited();
		}

		private void ValueEdited()
		{
			int i = SelectedIndex;
			if(settingup || i < 0) return;
			SetValue(i, valuecombo.Text);
			RuleEdited();
		}

		private void addbutton_Click(object sender, EventArgs e)
		{
			int row;
			if(query.Kind == MapQueryKind.Things)
			{
				query.ThingRules.Add(new ThingsFilterRule(ThingsFilterRuleSubject.Type, ThingsFilterRuleOperator.IsOneOf, "", ""));
				row = query.ThingRules.Count - 1;
			}
			else
			{
				query.Rules.Add(new MapQueryRule(MapQuerySubjects.SubjectsFor(query.Kind)[0], ThingsFilterRuleOperator.IsOneOf, "", ""));
				row = RuleCount - 1;
			}
			ShowRules(row);
			valuecombo.Focus();
			OnQueryChanged();
		}

		private void removebutton_Click(object sender, EventArgs e)
		{
			int i = SelectedIndex;
			if(i < 0 || i >= RuleCount) return;
			if(IsThingRow(i)) query.ThingRules.RemoveAt(i); else query.Rules.RemoveAt(OtherIndex(i));
			ShowRules(i);
			OnQueryChanged();
		}

		#endregion

		#region ================== Browsing

		private static bool CanBrowse(object s)
		{
			if(s is ThingsFilterRuleSubject)
			{
				ThingsFilterRuleSubject t = (ThingsFilterRuleSubject)s;
				return (t == ThingsFilterRuleSubject.Type || t == ThingsFilterRuleSubject.Action);
			}
			switch((MapQuerySubject)s)
			{
				case MapQuerySubject.Action:
				case MapQuerySubject.Effect:
				case MapQuerySubject.FrontTexture:
				case MapQuerySubject.BackTexture:
				case MapQuerySubject.UpperTexture:
				case MapQuerySubject.MiddleTexture:
				case MapQuerySubject.LowerTexture:
				case MapQuerySubject.FloorFlat:
				case MapQuerySubject.CeilingFlat:
				case MapQuerySubject.AnyFlat:
					return true;
				default:
					return false;
			}
		}

		// Through the same browsers the Field tab's finders open
		private void browsebutton_Click(object sender, EventArgs e)
		{
			int i = SelectedIndex;
			if(i < 0) return;
			object s = SubjectOf(i);
			IWin32Window owner = FindForm();
			string value = valuecombo.Text;
			string result = value;

			if(s is ThingsFilterRuleSubject)
			{
				if((ThingsFilterRuleSubject)s == ThingsFilterRuleSubject.Type)
					result = ThingsFilterRule.FormatNumberList(ThingMultipleBrowserForm.BrowseThings(owner, ParseList(value)));
				else
					result = General.Interface.BrowseLinedefActions(owner, FirstNumber(value), true).ToString(CultureInfo.InvariantCulture);
			}
			else
			{
				switch((MapQuerySubject)s)
				{
					case MapQuerySubject.Action: result = General.Interface.BrowseLinedefActions(owner, FirstNumber(value), true).ToString(CultureInfo.InvariantCulture); break;
					case MapQuerySubject.Effect: result = General.Interface.BrowseSectorEffect(owner, FirstNumber(value), true).ToString(CultureInfo.InvariantCulture); break;
					case MapQuerySubject.FloorFlat:
					case MapQuerySubject.CeilingFlat:
					case MapQuerySubject.AnyFlat: result = General.Interface.BrowseFlat(owner, value); break;
					default: result = General.Interface.BrowseTexture(owner, value); break;
				}
			}

			if(!string.IsNullOrEmpty(result) && result != value) valuecombo.Text = result;
		}

		// Singles in the list, ranges expanded; an unparsable list browses from nothing
		private static int[] ParseList(string value)
		{
			string error;
			List<KeyValuePair<int, int>> ranges = ThingsFilterRule.ParseNumberList(value, out error);
			List<int> list = new List<int>();
			if(ranges != null)
				foreach(KeyValuePair<int, int> r in ranges)
					for(int n = r.Key; n <= r.Value && list.Count < 4096; n++) list.Add(n);
			return list.ToArray();
		}

		private static int FirstNumber(string value)
		{
			int[] list = ParseList(value);
			return (list.Length > 0 ? list[0] : 0);
		}

		#endregion
	}
}
