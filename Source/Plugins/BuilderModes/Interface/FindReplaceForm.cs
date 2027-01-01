
#region ================== Copyright (c) 2007 Pascal vd Heiden

/*
 * Copyright (c) 2007 Pascal vd Heiden, www.codeimp.com
 * This program is released under GNU General Public License
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 */

#endregion

#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public partial class FindReplaceForm : DelayedForm
	{
		#region ================== Constants

		private const string SET_KEY_TIP = "Which argument, flag, texture part or UDMF field to set";
		private const string SET_VALUE_TIP = "The new value. A number list such as 3001,3004-3006 picks one per object.";

		#endregion

		#region ================== Variables

		private FindReplaceMode mode; //mxd
		private FindReplaceType newfinder;
		private FindReplaceType finder;
		private List<FindReplaceType> findtypeslist;
		private bool suppressevents;
		private bool inhibitcheck;
		private ListViewItem clickeditem;
		private bool clickedchecked;
		private Font hintfont; //mxd
		private FindReplaceType queryfinder;
		private readonly int fieldtabsheight;
		private readonly int querytabsheight;
		private bool resultsfromquery;
		private MapQuery lastquery;
		private bool settingup;
		private MapQueryKind setkind = (MapQueryKind)(-1);

		// Lists that Show usages replaced, newest last, for Back
		private sealed class SavedResults
		{
			public FindReplaceObject[] Rows;
			public bool[] Checked;
			public string CountText;
			public FindReplaceType Finder;
			public bool FromQuery;
		}
		private readonly List<SavedResults> history = new List<SavedResults>();

		// A combo entry whose value differs from its title
		private sealed class SetItem
		{
			public readonly object Value;
			private readonly string title;
			public SetItem(object value, string title) { Value = value; this.title = title; }
			public override string ToString() { return title; }
		}

		#endregion

		#region ================== Properties

		internal FindReplaceType Finder { get { return finder; } }

		#endregion

		#region ================== Constructor

		// Constructor
		public FindReplaceForm()
		{
			// Initialize
			InitializeComponent();

			//mxd. Create hint font
			hintfont = new Font(this.Font, FontStyle.Underline);
			Disposed += (sender, e) => hintfont.Dispose();

			// Find all find/replace types
			Type[] findtypes = BuilderPlug.Me.FindClasses(typeof(FindReplaceType));
			findtypeslist = new List<FindReplaceType>(findtypes.Length);
			foreach(Type t in findtypes)
			{
				object[] attr = t.GetCustomAttributes(typeof(FindReplaceAttribute), true);
				if(attr.Length > 0)
				{
					FindReplaceType finderinst;
					try
					{
						// Create instance
						finderinst = (FindReplaceType)Assembly.GetExecutingAssembly().CreateInstance(t.FullName, false, BindingFlags.Default, null, null, CultureInfo.CurrentCulture, new object[0]);
					}
					catch(TargetInvocationException ex)
					{
						// Error!
						General.ErrorLogger.Add(ErrorType.Error, "Failed to create class instance \"" + t.Name + "\"");
						General.WriteLogLine(ex.InnerException.GetType().Name + ": " + ex.InnerException.Message);
						throw;
					}
					catch(Exception ex)
					{
						// Error!
						General.ErrorLogger.Add(ErrorType.Error, "Failed to create class instance \"" + t.Name + "\"");
						General.WriteLogLine(ex.GetType().Name + ": " + ex.Message);
						throw;
					}

					// Add the finder to the list
					findtypeslist.Add(finderinst);
					if(finderinst is FindQueryFinder) queryfinder = finderinst;
				}
			}

			// The Query tab needs more height than the Field tab; 288 to 156 at design size, scaled alike
			fieldtabsheight = tabs.Height;
			querytabsheight = (int)Math.Round(tabs.Height * 288.0 / 156.0);

			tooltip.SetToolTip(gotobutton, "Centre and zoom the map on the highlighted row (or double-click it)");
			tooltip.SetToolTip(editbutton, "Edit the ticked objects (or right-click a row)");
			tooltip.SetToolTip(exportbutton, "Save the ticked rows as a CSV file");
			tooltip.SetToolTip(usagesbutton, "List what points at the ticked rows' tags and TIDs. References in script text aren't seen.");
			tooltip.SetToolTip(backbutton, "Return to the list before Show usages");
			tooltip.SetToolTip(setsubject, "What to set on the ticked rows");
			tooltip.SetToolTip(setkey, SET_KEY_TIP);
			tooltip.SetToolTip(setbrowse, "Browse for the value: thing type, action, effect, texture or flat");
			tooltip.SetToolTip(setvalue, SET_VALUE_TIP);
		}

		#endregion

		#region ================== Events

		// Replace (un)checked
		private void doreplace_CheckedChanged(object sender, EventArgs e)
		{
			findbutton.Text = (doreplace.Checked ? "Replace" : "Find");
			replaceinput.Enabled = doreplace.Checked;
			browsereplace.Enabled = doreplace.Checked && newfinder != null && newfinder.Attributes.BrowseButton;
		}

		// Search type selected
		private void searchtypes_SelectedIndexChanged(object sender, EventArgs e)
		{
			// Create instance of the selected type
			newfinder = (FindReplaceType)searchtypes.SelectedItem;

			// Now setup the interface
			browsefind.Enabled = newfinder.Attributes.BrowseButton;
			browsefind.Image = newfinder.BrowseImage;
			browsereplace.Enabled = newfinder.Attributes.BrowseButton;
			browsereplace.Image = newfinder.BrowseImage;
			if(!newfinder.CanReplace()) doreplace.Checked = false;
			doreplace_CheckedChanged(this, EventArgs.Empty); //mxd. Update the rest of replace controls
			doreplace.Enabled = newfinder.CanReplace();

			//mxd. Update hint text
			if(!string.IsNullOrEmpty(newfinder.UsageHint))
			{
				tooltip.SetToolTip(labelfind, newfinder.UsageHint);
				labelfind.Font = hintfont;
				labelfind.ForeColor = SystemColors.HotTrack;
				labelfind.Cursor = Cursors.Hand;
			}
			else if(UITheme.IsSystemColor(labelfind.ForeColor, KnownColor.HotTrack))
			{
				tooltip.SetToolTip(labelfind, string.Empty);
				labelfind.Font = this.Font;
				labelfind.ForeColor = SystemColors.ControlText;
				labelfind.Cursor = Cursors.Default;
			}
		}

		// Browse find button clicked
		private void browsefind_Click(object sender, EventArgs e)
		{
			findinput.Text = newfinder.Browse(findinput.Text);
		}

		// Browse replacement clicked
		private void browsereplace_Click(object sender, EventArgs e)
		{
			replaceinput.Text = newfinder.BrowseReplace(replaceinput.Text);
		}

		//mxd
		private void findinput_TextChanged(object sender, EventArgs e)
		{
			UpdateFindButton();
		}

		private void tabs_SelectedIndexChanged(object sender, EventArgs e)
		{
			LayoutForTab();
			UpdateFindButton();
		}

		private void queryeditor_QueryChanged(object sender, EventArgs e)
		{
			UpdateFindButton();
		}

		// Find / Replace clicked
		private void findbutton_Click(object sender, EventArgs e)
		{
			if(tabs.SelectedTab == tabfield) RunFieldSearch();
			else if(tabs.SelectedTab == tabquery) RunQuery();
		}

		// A row was ticked or unticked
		private void resultslist_ItemChecked(object sender, ItemCheckedEventArgs e)
		{
			if(!suppressevents) TickedRowsChanged();
		}

		// WinForms toggles a row's checkbox on double-click, which is Go to here
		private void resultslist_ItemCheck(object sender, ItemCheckEventArgs e)
		{
			if(inhibitcheck) e.NewValue = e.CurrentValue;
		}

		// Mono toggles on double-click without that ItemCheck, so remember the state the first click saw
		private void resultslist_MouseDown(object sender, MouseEventArgs e)
		{
			inhibitcheck = (e.Clicks > 1);
			if(e.Clicks == 1)
			{
				clickeditem = resultslist.GetItemAt(e.X, e.Y);
				clickedchecked = (clickeditem != null && clickeditem.Checked);
			}
		}

		private void resultslist_KeyDown(object sender, KeyEventArgs e)
		{
			inhibitcheck = false;
		}

		// Highlighted row changed
		private void resultslist_SelectedIndexChanged(object sender, EventArgs e)
		{
			if(suppressevents) return;
			ShowInfo(GetHighlighted());
			UpdateButtons();
		}

		// Right-click edits the ticked rows when the clicked row is ticked, else just that row
		private void resultslist_MouseUp(object sender, MouseEventArgs e)
		{
			inhibitcheck = false;
			if(e.Button != MouseButtons.Right) return;

			ListViewItem item = resultslist.GetItemAt(e.X, e.Y);
			if(item == null) return;
			item.Selected = true;
			EditRows(item.Checked ? GetChecked() : new[] { (FindReplaceObject)item.Tag });
		}

		// Double clicked
		private void resultslist_MouseDoubleClick(object sender, MouseEventArgs e)
		{
			ListViewItem item = resultslist.GetItemAt(e.X, e.Y);
			if(item == null) return;
			GoTo((FindReplaceObject)item.Tag);

			// After the toggle, wherever the toolkit runs it
			if(item != clickeditem) return;
			bool wanted = clickedchecked;
			BeginInvoke((MethodInvoker)delegate { if(item.ListView != null && item.Checked != wanted) item.Checked = wanted; });
		}

		private void checkallbutton_Click(object sender, EventArgs e)
		{
			SetAllChecked(true);
		}

		private void checknonebutton_Click(object sender, EventArgs e)
		{
			SetAllChecked(false);
		}

		private void gotobutton_Click(object sender, EventArgs e)
		{
			GoTo(GetHighlighted());
		}

		// Edit Selection
		private void editbutton_Click(object sender, EventArgs e)
		{
			EditRows(GetChecked());
		}

		// Selects the ticked rows in the mode of their kind
		private void selectbutton_Click(object sender, EventArgs e)
		{
			FindReplaceObject[] items = GetChecked();
			string modename = SelectTargetMode(items);
			if(modename == null) return;

			List<SelectableElement> elements = new List<SelectableElement>();
			foreach(FindReplaceObject o in items)
			{
				if(ModeFor(o.Object) != modename) continue;
				elements.Add((o.Object is Sidedef) ? o.Sidedef.Line : (SelectableElement)o.Object);
			}

			General.Map.Map.ClearAllSelected();
			foreach(SelectableElement el in elements) el.Selected = true;

			General.Interface.Focus();
			General.Editing.ChangeMode(modename);

			// A mode's OnEngage converts the selection; put back anything it dropped
			bool reapplied = false;
			foreach(SelectableElement el in elements)
			{
				if(!el.IsDisposed && !el.Selected) { el.Selected = true; reapplied = true; }
			}
			if(reapplied) General.Interface.RedrawDisplay();
		}

		// Delete things only: other kinds join or dissolve geometry inside their own modes
		private void deletebutton_Click(object sender, EventArgs e)
		{
			List<Thing> things = new List<Thing>();
			foreach(FindReplaceObject o in GetChecked())
				if(o.Object is Thing) things.Add(o.Thing);
			if(things.Count == 0) return;

			mode.DeleteFoundThings(things);

			suppressevents = true;
			resultslist.BeginUpdate();
			for(int i = resultslist.Items.Count - 1; i >= 0; i--)
			{
				FindReplaceObject o = (FindReplaceObject)resultslist.Items[i].Tag;
				if(o.Object is MapElement && ((MapElement)o.Object).IsDisposed)
					resultslist.Items.RemoveAt(i);
				else
					resultslist.Items[i].SubItems[1].Text = o.Index.ToString(CultureInfo.InvariantCulture);
			}
			resultslist.EndUpdate();
			suppressevents = false;

			resultscount.Text = resultslist.Items.Count + " items left after deleting " + things.Count + (things.Count == 1 ? " thing." : " things.");
			TickedRowsChanged();
		}

		private void exportbutton_Click(object sender, EventArgs e)
		{
			FindReplaceObject[] items = GetChecked();
			if(items.Length == 0) return;

			using(SaveFileDialog dialog = new SaveFileDialog())
			{
				dialog.Title = "Export find results";
				dialog.Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*";
				dialog.DefaultExt = "csv";
				dialog.AddExtension = true;
				dialog.OverwritePrompt = true;
				dialog.FileName = "find-results.csv";
				if(NativeFileDialogs.Show(dialog, this) != DialogResult.OK) return;

				List<FindResultRow> rows = new List<FindResultRow>(items.Length);
				foreach(FindReplaceObject o in items)
					if(o.Object is MapElement) rows.Add(FindResultRow.FromElement((MapElement)o.Object, o.Summary));

				try
				{
					FindResultCsv.WriteFile(rows, dialog.FileName);
					General.Interface.DisplayStatus(StatusType.Info, "Exported " + rows.Count + " find results to " + Path.GetFileName(dialog.FileName));
				}
				catch(Exception ex)
				{
					General.ShowErrorMessage("Could not export the results to \"" + dialog.FileName + "\":\n" + ex.Message, MessageBoxButtons.OK);
				}
			}
		}

		// Replaces the list with whatever points at the ticked rows, one row per referrer
		private void usagesbutton_Click(object sender, EventArgs e)
		{
			FindReplaceObject[] ticked = GetChecked();
			if(ticked.Length == 0 || queryfinder == null) return;

			MapQueryEnvironment env = MapQueryEnvironment.FromCurrentMap(mode.EngageSelection);
			MapReferenceIndex index = MapReferenceIndex.Build(General.Map.Map, env);
			List<FindReplaceObject> rows = new List<FindReplaceObject>();
			Dictionary<MapElement, FindReplaceObject> byreferrer = new Dictionary<MapElement, FindReplaceObject>();
			foreach(FindReplaceObject o in ticked)
			{
				MapElement target = (o.Object is Sidedef ? o.Sidedef.Line : o.Object as MapElement);
				if(target == null) continue;
				foreach(MapReference r in index.ReferencesTo(target))
				{
					FindReplaceObject row;
					string note = r.Describe();
					if(byreferrer.TryGetValue(r.Referrer, out row))
					{
						if(!row.Note.Contains(note)) row.Note += "; " + note;
						continue;
					}
					row = new FindReplaceObject(r.Referrer, FindQueryFinder.TitleFor(r.Referrer)) { Note = note };
					byreferrer[r.Referrer] = row;
					rows.Add(row);
				}
			}
			rows.Sort((a, b) => (a.Kind == b.Kind ? a.Index.CompareTo(b.Index) : string.CompareOrdinal(a.Kind, b.Kind)));

			history.Add(SaveResults());
			finder = queryfinder;
			resultsfromquery = false;
			ShowResults(rows.ToArray(), rows.Count + (rows.Count == 1 ? " usage" : " usages") + " of " + ticked.Length + " ticked rows. Script text isn't searched.", null);
		}

		private void backbutton_Click(object sender, EventArgs e)
		{
			if(history.Count == 0) return;
			SavedResults saved = history[history.Count - 1];
			history.RemoveAt(history.Count - 1);
			finder = saved.Finder;

			// Drop rows whose element was deleted since
			List<FindReplaceObject> rows = new List<FindReplaceObject>();
			List<bool> checks = new List<bool>();
			for(int i = 0; i < saved.Rows.Length; i++)
			{
				MapElement el = saved.Rows[i].Object as MapElement;
				if(el != null && el.IsDisposed) continue;
				rows.Add(saved.Rows[i]);
				checks.Add(saved.Checked[i]);
			}
			resultsfromquery = saved.FromQuery;
			ShowResults(rows.ToArray(), saved.CountText, checks.ToArray());
		}

		private void setsubject_SelectedIndexChanged(object sender, EventArgs e)
		{
			if(!settingup) LoadSetKeys();
		}

		private void setinput_TextChanged(object sender, EventArgs e)
		{
			if(!settingup) UpdateSetButton();
		}

		// Through the same browsers the Field tab's finders open
		private void setbrowse_Click(object sender, EventArgs e)
		{
			if(!(setsubject.SelectedItem is SetItem)) return;
			string value = setvalue.Text;
			int first = FirstNumber(value);
			string result = value;
			switch((FieldSetSubject)((SetItem)setsubject.SelectedItem).Value)
			{
				case FieldSetSubject.Type: result = General.Interface.BrowseThingType(this, first).ToString(CultureInfo.InvariantCulture); break;
				case FieldSetSubject.Action: result = General.Interface.BrowseLinedefActions(this, first).ToString(CultureInfo.InvariantCulture); break;
				case FieldSetSubject.Effect: result = General.Interface.BrowseSectorEffect(this, first).ToString(CultureInfo.InvariantCulture); break;
				case FieldSetSubject.Texture: result = General.Interface.BrowseTexture(this, value); break;
				case FieldSetSubject.FloorFlat:
				case FieldSetSubject.CeilingFlat: result = General.Interface.BrowseFlat(this, value); break;
			}
			if(!string.IsNullOrEmpty(result) && result != value) setvalue.Text = result;
		}

		private void setbutton_Click(object sender, EventArgs e)
		{
			FieldSetter setter = CurrentSetter();
			if(setter == null || mode == null) return;
			if(setter.Error != null)
			{
				General.ShowWarningMessage(setter.Error, MessageBoxButtons.OK);
				return;
			}
			ApplySet(setter);
		}

		private SavedResults SaveResults()
		{
			SavedResults saved = new SavedResults { Rows = new FindReplaceObject[resultslist.Items.Count], Checked = new bool[resultslist.Items.Count], CountText = resultscount.Text, Finder = finder, FromQuery = resultsfromquery };
			for(int i = 0; i < resultslist.Items.Count; i++)
			{
				saved.Rows[i] = (FindReplaceObject)resultslist.Items[i].Tag;
				saved.Checked[i] = resultslist.Items[i].Checked;
			}
			return saved;
		}

		// Window closing
		private void FindReplaceForm_FormClosing(object sender, FormClosingEventArgs e)
		{
			// If the user closes the form, then just cancel the mode
			if(e.CloseReason == CloseReason.UserClosing)
			{
				e.Cancel = true;
				General.Interface.Focus();
				General.Editing.CancelMode();
			}
		}

		// Close button clicked
		private void closebutton_Click(object sender, EventArgs e)
		{
			General.Interface.Focus();
			General.Editing.CancelMode();
		}

		private void FindReplaceForm_HelpRequested(object sender, HelpEventArgs hlpevent)
		{
			General.ShowHelp("e_findreplace.html");
		}

		#endregion

		#region ================== Methods

		// This shows the window
		public void Show(Form owner, FindReplaceMode mode)
		{
			//mxd
			this.mode = mode;

			// Position at left-top of owner
			this.Location = new Point(owner.Location.X + 20, owner.Location.Y + 90);

			// Re-fill the search types list
			searchtypes.Items.Clear();
			foreach(FindReplaceType t in findtypeslist)
			{
				// Check if it should be visible
				if(t.DetermineVisiblity())
				{
					searchtypes.Items.Add(t);
				}
			}

			// Select previously selected item
			for(int i = 0; i < searchtypes.Items.Count; i++)
			{
				if(searchtypes.Items[i] == newfinder)
					searchtypes.SelectedIndex = i;
			}

			// Select first if none was selected
			if(searchtypes.SelectedIndex < 0) searchtypes.SelectedIndex = 0;

			// The Set row reloads its subjects, flags and fields for this map's format
			setkind = (MapQueryKind)(-1);

			// Close results part
			resultspanel.Visible = false;
			LayoutForTab();
			UpdateFindButton();
			tooltip.Active = true;

			// Show window
			base.Show(owner);
		}

		// This hides the window
		new public void Hide()
		{
			// Mono leaves a showing tooltip mapped after its form hides
			tooltip.Active = false;
			base.Hide();

			// Clear search results
			clickeditem = null;
			suppressevents = true;
			resultslist.Items.Clear();
			suppressevents = false;
			history.Clear();
		}

		// Ticked rows, which the map selection, Edit, Delete and Export act on
		internal FindReplaceObject[] GetChecked()
		{
			List<FindReplaceObject> list = new List<FindReplaceObject>();
			foreach(ListViewItem item in resultslist.Items)
				if(item.Checked) list.Add((FindReplaceObject)item.Tag);
			return list.ToArray();
		}

		private FindReplaceObject GetHighlighted()
		{
			return (resultslist.SelectedItems.Count > 0) ? (FindReplaceObject)resultslist.SelectedItems[0].Tag : null;
		}

		private void UpdateFindButton()
		{
			if(tabs.SelectedTab == tabfield)
			{
				findbutton.Enabled = !string.IsNullOrEmpty(findinput.Text);
				findbutton.Text = (doreplace.Checked ? "Replace" : "Find");
			}
			else if(tabs.SelectedTab == tabquery)
			{
				findbutton.Enabled = (General.Map != null && queryfinder != null && queryeditor.Query.Error(MapQueryEnvironment.FromCurrentMap(null)) == null);
				findbutton.Text = "Find";
			}
		}

		// The tab area grows for the Query tab, and the results panel and window follow it
		private void LayoutForTab()
		{
			if(fieldtabsheight == 0) return;
			tabs.Height = (tabs.SelectedTab == tabquery ? querytabsheight : fieldtabsheight);
			resultspanel.Top = tabs.Bottom + 4;
			int bottom = (resultspanel.Visible ? resultspanel.Bottom : resultspanel.Top);
			this.Size = new Size(this.Width, this.Height - this.ClientSize.Height + bottom);
		}

		private void RunQuery()
		{
			General.Interface.HideInfo();
			finder = queryfinder;

			lastquery = queryeditor.Query.Clone();
			FindReplaceObject[] rows = QueryRows(lastquery, MapQueryEnvironment.FromCurrentMap(mode.EngageSelection));
			history.Clear();
			resultsfromquery = true;
			ShowResults(rows, rows.Length + " items found.", null);
		}

		private static FindReplaceObject[] QueryRows(MapQuery query, MapQueryEnvironment env)
		{
			IList<MapElement> found = query.Run(General.Map.Map, env);
			FindReplaceObject[] rows = new FindReplaceObject[found.Count];
			for(int i = 0; i < found.Count; i++) rows[i] = new FindReplaceObject(found[i], FindQueryFinder.TitleFor(found[i]));

			// A script-call query notes which script each row calls and whether the map has it
			if(query.CallsScripts)
			{
				MapReferenceIndex index = MapReferenceIndex.Build(General.Map.Map, env);
				foreach(FindReplaceObject row in rows) row.Note = ScriptNote(index, (MapElement)row.Object, env);
			}
			return rows;
		}

		// Preflight, confirm, then one undo step for the set and its retargets, then the list again
		private void ApplySet(FieldSetter setter)
		{
			MapQueryEnvironment env = MapQueryEnvironment.FromCurrentMap(mode.EngageSelection);
			List<MapElement> targets = new List<MapElement>();
			Dictionary<MapElement, string> refused = new Dictionary<MapElement, string>();
			HashSet<MapElement> seen = new HashSet<MapElement>();
			foreach(FindReplaceObject o in GetChecked())
			{
				MapElement el = o.Object as MapElement;
				if(el == null || el.IsDisposed || !seen.Add(el)) continue;
				string why = setter.Refusal(el, env);
				if(why != null) refused[el] = why; else targets.Add(el);
			}

			if(targets.Count == 0)
			{
				string first = null;
				foreach(string why in refused.Values) { first = why; break; }
				MarkRefused(refused);
				resultscount.Text = "Nothing set: " + (first ?? "no ticked rows") + ".";
				return;
			}

			MapQueryKind kind = FieldSetter.KindOf(targets[0]);
			string what = SetDescription(setter, kind);
			string objects = targets.Count + " " + KindNoun(targets);
			List<string> lines = new List<string>();
			lines.Add("Set " + what + " on " + objects + "?");
			if(refused.Count > 0) lines.Add(refused.Count + (refused.Count == 1 ? " ticked row can't take it and is" : " ticked rows can't take it and are") + " left alone; the Note column says why.");
			if(setter.IsMultiValue) lines.Add("Each object gets one value from the list, picked at random.");
			if(setter.IsTagSet && HasMultiTagTarget(targets)) lines.Add("Objects with several tags get only their first tag replaced.");
			if(setter.Subject == FieldSetSubject.Type) lines.Add("Each thing keeps its TID, so whatever points at it still does.");
			lines.Add("Edit > Undo reverts it.");

			RetargetPlan plan = null;
			string noretarget = null;
			if(setter.IsTagSet)
			{
				plan = RetargetPlan.Build(MapReferenceIndex.Build(General.Map.Map, env), targets);
				noretarget = RetargetBlock(plan, setter, env);
			}

			bool retarget;
			if(!FieldSetConfirmForm.Confirm(this, string.Join("\n", lines.ToArray()), "Set", plan, setter.IsMultiValue, noretarget, out retarget)) return;

			General.Map.UndoRedo.CreateUndo("Find: set " + what + " on " + objects);
			int retargeted = 0;
			try
			{
				Random random = new Random();
				foreach(MapElement el in targets) setter.Apply(el, random, env);
				if(retarget) retargeted = plan.Apply(setter.SingleNumber);
			}
			catch(Exception ex)
			{
				General.ShowErrorMessage("Setting stopped part way: " + ex.Message + "\nEdit > Undo reverts what was written.", MessageBoxButtons.OK);
			}

			foreach(MapElement el in targets)
				if(el is Thing) ((Thing)el).UpdateConfiguration();
			if(setter.Subject == FieldSetSubject.Texture || setter.Subject == FieldSetSubject.FloorFlat || setter.Subject == FieldSetSubject.CeilingFlat)
				General.Map.Data.UpdateUsedTextures();
			General.Map.Map.Update();
			General.Map.IsChanged = true;
			General.Map.ThingsFilter.Update();

			RefreshAfterSet(env);
			MarkRefused(refused);

			string status = "Set " + what + " on " + objects;
			if(retargeted > 0) status += ", retargeted " + retargeted + (retargeted == 1 ? " reference" : " references");
			if(refused.Count > 0) status += ", " + refused.Count + " refused";
			resultscount.Text = status + ".";
		}

		// Why a single new value can't be retargeted, or null when it can
		private static string RetargetBlock(RetargetPlan plan, FieldSetter setter, MapQueryEnvironment env)
		{
			if(setter.IsMultiValue || plan.RetargetCount == 0) return null;
			int n = setter.SingleNumber;
			if(n == 0) return "Retargeting to 0 is off: in an argument or a Doom line tag, 0 means no tag or something else entirely.";
			foreach(RetargetEntry e in plan.Entries)
			{
				if(e.Tier == RetargetTier.Exclusive && e.Reference.ArgIndex >= 0 && (n < env.MinArgument || n > env.MaxArgument))
					return "Retargeting is off: " + n + " doesn't fit an action argument in this map format (" + env.MinArgument + " to " + env.MaxArgument + ").";
			}
			return null;
		}

		// The query that made a list runs again and keeps ticks by object; other lists refresh their rows in place
		private void RefreshAfterSet(MapQueryEnvironment env)
		{
			Dictionary<object, bool> ticks = new Dictionary<object, bool>();
			foreach(ListViewItem item in resultslist.Items) ticks[((FindReplaceObject)item.Tag).Object] = item.Checked;
			string counttext = resultscount.Text;

			FindReplaceObject[] rows;
			if(resultsfromquery && lastquery != null)
			{
				rows = QueryRows(lastquery, env);
			}
			else
			{
				List<FindReplaceObject> kept = new List<FindReplaceObject>();
				foreach(ListViewItem item in resultslist.Items)
				{
					FindReplaceObject o = (FindReplaceObject)item.Tag;
					MapElement el = o.Object as MapElement;
					if(el != null && el.IsDisposed) continue;
					if(finder == queryfinder && el != null) o.Title = FindQueryFinder.TitleFor(el);
					kept.Add(o);
				}
				rows = kept.ToArray();
			}

			bool[] checks = new bool[rows.Length];
			for(int i = 0; i < rows.Length; i++)
			{
				bool c;
				checks[i] = !ticks.TryGetValue(rows[i].Object, out c) || c;
			}
			ShowResults(rows, counttext, checks);
		}

		// Shown on the row only, so Back still has the row's own Note
		private void MarkRefused(Dictionary<MapElement, string> refused)
		{
			if(refused.Count == 0) return;
			foreach(ListViewItem item in resultslist.Items)
			{
				FindReplaceObject o = (FindReplaceObject)item.Tag;
				string why;
				MapElement el = o.Object as MapElement;
				if(el == null || !refused.TryGetValue(el, out why)) continue;
				item.SubItems[3].Text = "Not set: " + why;
			}
		}

		private static bool HasMultiTagTarget(List<MapElement> targets)
		{
			foreach(MapElement el in targets)
			{
				if(el is Sector && ((Sector)el).Tags.Count > 1) return true;
				if(el is Linedef && ((Linedef)el).Tags.Count > 1) return true;
			}
			return false;
		}

		private static string SetDescription(FieldSetter setter, MapQueryKind kind)
		{
			string title = FieldSetter.Title(setter.Subject, kind).ToLowerInvariant();
			switch(setter.Subject)
			{
				case FieldSetSubject.Flag: return "flag " + setter.Key + " " + setter.Value.ToLowerInvariant();
				case FieldSetSubject.Arg: return "arg" + setter.Key + " to " + setter.Value;
				case FieldSetSubject.Texture: return setter.Key.ToLowerInvariant() + " texture to " + setter.Value;
				case FieldSetSubject.Field: return "field " + setter.Key + " to " + setter.Value;
				default: return title + " to " + setter.Value;
			}
		}

		// "thing"/"things" and so on, or "objects" for mixed kinds
		private static string KindNoun(List<MapElement> targets)
		{
			MapQueryKind kind = FieldSetter.KindOf(targets[0]);
			foreach(MapElement el in targets)
				if(FieldSetter.KindOf(el) != kind) return (targets.Count == 1 ? "object" : "objects");
			string noun = MapQuerySubjects.KindTitle(kind).ToLowerInvariant();
			if(targets.Count > 1) return noun;
			return (noun == "vertices" ? "vertex" : noun.Substring(0, noun.Length - 1));
		}

		private static int FirstNumber(string value)
		{
			string error;
			List<KeyValuePair<int, int>> ranges = ThingsFilterRule.ParseNumberList(value, out error);
			return (ranges != null && ranges.Count > 0 ? ranges[0].Key : 0);
		}

		private void RunFieldSearch()
		{
			// Hide object information
			General.Interface.HideInfo();

			// Keep the finder we used for the search
			finder = newfinder;
			resultsfromquery = false;

			// Perform the search / replace and show the results
			FindReplaceObject[] found;
			string counttext;
			if(doreplace.Checked)
			{
				General.Map.UndoRedo.CreateUndo("Replace " + searchtypes.SelectedItem);

				found = finder.Find(findinput.Text, withinselection.Checked, true, replaceinput.Text, false);
				counttext = found.Length + " items found and replaced.";

				// Withdraw the undo step if nothing was replaced
				if(found.Length < 1)
				{
					mode.Volatile = false; //mxd. Otherwice UndoManager.PerformUndo will cancel the mode...
					General.Map.UndoRedo.WithdrawUndo();
					mode.Volatile = true; //mxd
				}
			}
			else
			{
				found = finder.Find(findinput.Text, withinselection.Checked, false, string.Empty, false);
				counttext = found.Length + " items found.";
			}

			history.Clear();
			ShowResults(found, counttext, null);
		}

		private static string ScriptNote(MapReferenceIndex index, MapElement e, MapQueryEnvironment env)
		{
			List<string> notes = new List<string>();
			foreach(MapReference r in index.ReferencesFrom(e))
			{
				if(r.Target == MapReferenceTarget.ScriptNumber)
					notes.Add(r.Describe() + (env.ScriptNumberExists(r.Value) ? "" : " (unknown script)"));
				else if(r.Target == MapReferenceTarget.ScriptName)
					notes.Add(r.Describe() + (env.ScriptNameExists(r.Name) ? "" : " (unknown script)"));
			}
			return string.Join("; ", notes.ToArray());
		}

		// Fills the list, every row ticked unless checks says otherwise, and selects the ticked rows on the map
		private void ShowResults(FindReplaceObject[] found, string counttext, bool[] checks)
		{
			inhibitcheck = false;
			clickeditem = null;
			suppressevents = true;

			// Open results part of window first: Mono paints a blank column header when it opens after filling
			resultspanel.Visible = true;
			LayoutForTab();

			resultslist.BeginUpdate();
			resultslist.Items.Clear();
			ListViewItem[] items = new ListViewItem[found.Length];
			for(int i = 0; i < found.Length; i++)
			{
				items[i] = MakeItem(found[i]);
				if(checks != null && i < checks.Length) items[i].Checked = checks[i];
			}
			resultslist.Items.AddRange(items);
			resultslist.EndUpdate();
			resultscount.Text = counttext;
			resultslist.Invalidate(true);
			suppressevents = false;

			// Set correct presentation mode
			General.Map.Renderer2D.SetPresentation(finder.RenderPresentation);

			TickedRowsChanged();
		}

		private static ListViewItem MakeItem(FindReplaceObject o)
		{
			ListViewItem item = new ListViewItem(o.Kind);
			item.SubItems.Add(o.Index.ToString(CultureInfo.InvariantCulture));
			item.SubItems.Add(o.Summary);
			item.SubItems.Add(o.Note ?? string.Empty);
			item.Tag = o;
			item.Checked = true;
			return item;
		}

		private void SetAllChecked(bool check)
		{
			inhibitcheck = false;
			suppressevents = true;
			resultslist.BeginUpdate();
			foreach(ListViewItem item in resultslist.Items) item.Checked = check;
			resultslist.EndUpdate();
			suppressevents = false;
			TickedRowsChanged();
		}

		// The map selection follows the ticked rows
		private void TickedRowsChanged()
		{
			if(finder == null) return;
			finder.ObjectSelected(GetChecked());
			ShowInfo(GetHighlighted());
			UpdateButtons();
			General.Interface.RedrawDisplay();
		}

		private void EditRows(FindReplaceObject[] items)
		{
			if(items.Length == 0 || finder == null) return;
			suppressevents = true;
			finder.EditObjects(items);
			suppressevents = false;
			TickedRowsChanged();
		}

		private void GoTo(FindReplaceObject o)
		{
			if(o == null || finder == null) return;
			finder.ZoomToSelection(new[] { o });
			ShowInfo(o);
		}

		private static void ShowInfo(FindReplaceObject o)
		{
			if(o == null) return;
			if(o.Object is Linedef) General.Interface.ShowLinedefInfo(o.Linedef);
			else if(o.Object is Sidedef) General.Interface.ShowLinedefInfo(o.Sidedef.Line);
			else if(o.Object is Sector) General.Interface.ShowSectorInfo(o.Sector);
			else if(o.Object is Thing) General.Interface.ShowThingInfo(o.Thing);
			else if(o.Object is Vertex) General.Interface.ShowVertexInfo(o.Vertex);
		}

		private static string ModeFor(object o)
		{
			if(o is Thing) return "ThingsMode";
			if(o is Linedef || o is Sidedef) return "LinedefsMode";
			if(o is Sector) return "SectorsMode";
			if(o is Vertex) return "VerticesMode";
			return null;
		}

		private static string ModeTitle(string modename)
		{
			switch(modename)
			{
				case "ThingsMode": return "Things";
				case "LinedefsMode": return "Linedefs";
				case "SectorsMode": return "Sectors";
				case "VerticesMode": return "Vertices";
				default: return modename;
			}
		}

		// The mode of the kind with the most ticked rows; ties go to the first in this order
		private static string SelectTargetMode(FindReplaceObject[] items)
		{
			string[] order = { "ThingsMode", "LinedefsMode", "SectorsMode", "VerticesMode" };
			int[] counts = new int[order.Length];
			foreach(FindReplaceObject o in items)
			{
				int i = Array.IndexOf(order, ModeFor(o.Object));
				if(i >= 0) counts[i]++;
			}

			int best = -1;
			for(int i = 0; i < order.Length; i++)
				if(counts[i] > 0 && (best < 0 || counts[i] > counts[best])) best = i;
			return (best < 0) ? null : order[best];
		}

		private void UpdateButtons()
		{
			FindReplaceObject[] ticked = GetChecked();
			bool any = (ticked.Length > 0);
			bool things = false;
			bool others = false;
			foreach(FindReplaceObject o in ticked)
			{
				if(o.Object is Thing) things = true; else others = true;
			}

			checkallbutton.Enabled = (resultslist.Items.Count > 0);
			checknonebutton.Enabled = any;
			gotobutton.Enabled = (GetHighlighted() != null);
			editbutton.Enabled = any;
			exportbutton.Enabled = any;
			usagesbutton.Enabled = any && queryfinder != null;
			backbutton.Enabled = (history.Count > 0);
			deletebutton.Enabled = things;
			tooltip.SetToolTip(deletebutton, others
				? "Deletes only the ticked things, as one undo step. Delete sectors, linedefs and vertices in their own mode: Select on map, then Delete."
				: "Delete the ticked things, as one undo step");

			string target = SelectTargetMode(ticked);
			selectbutton.Enabled = (target != null);
			string tip = "Select the ticked rows in their editing mode";
			if(target != null)
			{
				tip = "Select the ticked rows in " + ModeTitle(target) + " mode";
				foreach(FindReplaceObject o in ticked)
				{
					if(ModeFor(o.Object) != target)
					{
						tip += ". Rows of other kinds are dropped: each mode keeps only its own kind.";
						break;
					}
				}
			}
			tooltip.SetToolTip(selectbutton, tip);
			UpdateSetRow(ticked);
		}

		// The Set row offers what the most-ticked kind can take; other kinds are refused at Set
		private void UpdateSetRow(FindReplaceObject[] ticked)
		{
			MapQueryKind[] order = { MapQueryKind.Things, MapQueryKind.Linedefs, MapQueryKind.Sidedefs, MapQueryKind.Sectors, MapQueryKind.Vertices };
			int[] counts = new int[order.Length];
			foreach(FindReplaceObject o in ticked)
				if(o.Object is MapElement) counts[Array.IndexOf(order, FieldSetter.KindOf((MapElement)o.Object))]++;
			int best = -1;
			for(int i = 0; i < order.Length; i++)
				if(counts[i] > 0 && (best < 0 || counts[i] > counts[best])) best = i;
			MapQueryKind kind = (best >= 0 ? order[best] : ((int)setkind >= 0 ? setkind : MapQueryKind.Things));

			if(kind == setkind)
			{
				UpdateSetButton();
				return;
			}

			object current = SelectedSetSubject();
			settingup = true;
			setkind = kind;
			setsubject.Items.Clear();
			int select = 0;
			foreach(FieldSetSubject s in FieldSetter.SubjectsFor(kind))
			{
				if(current != null && (FieldSetSubject)current == s) select = setsubject.Items.Count;
				setsubject.Items.Add(new SetItem(s, FieldSetter.Title(s, kind)));
			}
			setsubject.SelectedIndex = select;
			settingup = false;
			LoadSetKeys();
		}

		private object SelectedSetSubject()
		{
			SetItem item = setsubject.SelectedItem as SetItem;
			return (item != null ? item.Value : null);
		}

		// Key choices for the chosen subject: flags, arg slots, texture parts or UDMF field names
		private void LoadSetKeys()
		{
			object o = SelectedSetSubject();
			settingup = true;
			setkey.Items.Clear();
			setvalue.Items.Clear();
			if(o == null)
			{
				setkey.Enabled = setbrowse.Enabled = false;
				settingup = false;
				UpdateSetButton();
				return;
			}

			FieldSetSubject s = (FieldSetSubject)o;
			setkey.DropDownStyle = (s == FieldSetSubject.Field ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList);
			setkey.Text = "";
			IDictionary<string, string> flags = null;
			switch(s)
			{
				case FieldSetSubject.Arg:
					for(int i = 0; i < Linedef.NUM_ARGS; i++) setkey.Items.Add(new SetItem(i.ToString(CultureInfo.InvariantCulture), "Arg " + i));
					break;
				case FieldSetSubject.Flag:
					if(setkind == MapQueryKind.Things) flags = General.Map.Config.ThingFlags;
					else if(setkind == MapQueryKind.Linedefs) flags = General.Map.Config.LinedefFlags;
					else flags = General.Map.Config.SectorFlags;
					foreach(KeyValuePair<string, string> f in flags) setkey.Items.Add(new SetItem(f.Key, f.Value));
					setvalue.Items.Add("on");
					setvalue.Items.Add("off");
					if(setvalue.Text != "on" && setvalue.Text != "off") setvalue.Text = "on";
					break;
				case FieldSetSubject.Texture:
					foreach(string slot in FieldSetter.TextureSlots) setkey.Items.Add(new SetItem(slot, slot));
					break;
				case FieldSetSubject.Field:
					foreach(UniversalFieldInfo f in FieldsFor(setkind)) setkey.Items.Add(f.Name);
					break;
			}
			if(setkey.DropDownStyle == ComboBoxStyle.DropDownList && setkey.Items.Count > 0) setkey.SelectedIndex = 0;
			setkey.Enabled = FieldSetter.UsesKey(s);
			setbrowse.Enabled = (s == FieldSetSubject.Type || s == FieldSetSubject.Action || s == FieldSetSubject.Effect
				|| s == FieldSetSubject.Texture || s == FieldSetSubject.FloorFlat || s == FieldSetSubject.CeilingFlat);
			settingup = false;
			UpdateSetButton();
		}

		private static List<UniversalFieldInfo> FieldsFor(MapQueryKind kind)
		{
			switch(kind)
			{
				case MapQueryKind.Things: return General.Map.Config.ThingFields;
				case MapQueryKind.Linedefs: return General.Map.Config.LinedefFields;
				case MapQueryKind.Sidedefs: return General.Map.Config.SidedefFields;
				case MapQueryKind.Sectors: return General.Map.Config.SectorFields;
				default: return General.Map.Config.VertexFields;
			}
		}

		private FieldSetter CurrentSetter()
		{
			object s = SelectedSetSubject();
			if(s == null) return null;
			SetItem key = setkey.SelectedItem as SetItem;
			string keytext = (setkey.DropDownStyle == ComboBoxStyle.DropDownList && key != null ? (string)key.Value : setkey.Text);
			return new FieldSetter((FieldSetSubject)s, keytext, setvalue.Text);
		}

		private void UpdateSetButton()
		{
			FieldSetter setter = CurrentSetter();
			bool any = false;
			foreach(ListViewItem item in resultslist.Items) if(item.Checked) { any = true; break; }
			setbutton.Enabled = (any && setter != null && setter.Error == null);
			string tip = "Set the value on the ticked rows, as one undo step";
			if(setter != null && setter.Error != null) tip = setter.Error;
			else if(setter != null && setter.IsTagSet) tip += ". Offers to retarget whatever points at the old value.";
			tooltip.SetToolTip(setbutton, tip);

			// A disabled Set button shows no tooltip on Windows, so the fields it reads carry the error too
			bool error = (setter != null && setter.Error != null);
			tooltip.SetToolTip(setkey, error ? setter.Error : SET_KEY_TIP);
			tooltip.SetToolTip(setvalue, error ? setter.Error : SET_VALUE_TIP);
		}

		#endregion

	}
}
