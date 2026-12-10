using System.Drawing;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Windows.Forms;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Windows;
using UdbAction = CodeImp.DoomBuilder.Actions.Action;

namespace Builder.Tests
{
	// Builds the real Find and Replace form without a map: the results checkboxes, both tab pages and the Set row
	// render and respond on the toolkit the tests run on (real WinForms in CI, Mono under Xvfb locally)
	[Collection("GeneralStatics")]
	public class FindReplaceFormTests
	{
		private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
		private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
		private static readonly string[] statics = { "settings", "actions", "mainwindow", "thisasm" };

		// Result rows are internal to the plugin
		private static readonly Type rowtype = typeof(BuilderPlug).Assembly.GetType("CodeImp.DoomBuilder.BuilderModes.FindReplaceObject")!;
		private static object Row(string title) => Activator.CreateInstance(rowtype, new object[] { title, title })!;

		private static T Get<T>(object target, string name) => (T)target.GetType().GetField(name, Instance)!.GetValue(target)!;
		private static void Set(object target, string name, object? value) => target.GetType().GetField(name, Instance)!.SetValue(target, value);
		private static object? Call(object target, string name) => target.GetType().GetMethod(name, Instance, null, Type.EmptyTypes, null)!.Invoke(target, null);

		// The form reads the plugin, action manager, settings and main window; each gets the least that works
		private static void WithForm(Action<FindReplaceForm> test)
		{
			object?[] previous = statics.Select(name => typeof(General).GetField(name, Static)!.GetValue(null)).ToArray();
			FieldInfo plugfield = typeof(BuilderPlug).GetField("me", Static)!;
			object? previousplug = plugfield.GetValue(null);
			Exception? error = null;
			var thread = new Thread(() =>
			{
				FindReplaceForm? form = null;
				try
				{
					// As the editor starts, whatever test ran first on this process
					Application.EnableVisualStyles();
					var config = new Configuration();
					config.WriteSetting("windows.findreplaceform.positionx", 40);
					config.WriteSetting("windows.findreplaceform.positiony", 40);
					var settings = new ProgramConfiguration();
					Set(settings, "cfg", config);
					typeof(General).GetField("settings", Static)!.SetValue(null, settings);

					// DelayedForm binds the two screenshot base actions
					typeof(General).GetField("thisasm", Static)!.SetValue(null, typeof(General).Assembly);
					var actions = (ActionManager)RuntimeHelpers.GetUninitializedObject(typeof(ActionManager));
					var known = new Dictionary<string, UdbAction>();
					foreach(string name in new[] { "savescreenshot", "saveeditareascreenshot" })
					{
						string full = typeof(General).Assembly.GetName().Name!.ToLowerInvariant() + "_" + name;
						var cfg = new Configuration();
						cfg.InputConfiguration(name + " { }");
						known.Add(full, new UdbAction(cfg, full, name, 0, 0));
					}
					Set(actions, "actions", known);
					typeof(General).GetField("actions", Static)!.SetValue(null, actions);

					// Only OnLoad's centring fallback reads it, when the saved position above is off-screen
					typeof(General).GetField("mainwindow", Static)!.SetValue(null, Uninitialized.Create<MainForm>());

					var plug = (BuilderPlug)RuntimeHelpers.GetUninitializedObject(typeof(BuilderPlug));
					GC.SuppressFinalize(plug);
					plugfield.SetValue(null, plug);

					form = new FindReplaceForm { ShowInTaskbar = false };
					form.Show();
					Application.DoEvents();
					test(form);
				}
				catch(Exception e) { error = e; }
				finally
				{
					try
					{
						if(form != null) { form.Hide(); form.Dispose(); }
					}
					catch(Exception e) { error ??= e; }
				}
			});
			thread.SetApartmentState(ApartmentState.STA);
			thread.Start();
			thread.Join();
			for(int i = 0; i < statics.Length; i++) typeof(General).GetField(statics[i], Static)!.SetValue(null, previous[i]);
			plugfield.SetValue(null, previousplug);
			if(error != null) ExceptionDispatchInfo.Capture(error).Throw();
		}

		private static void ShowResultsPanel(FindReplaceForm form)
		{
			Get<Panel>(form, "resultspanel").Visible = true;
			Call(form, "LayoutForTab");
			Application.DoEvents();
		}

		// Mono keeps ItemChecked in Events under a static key, .NET in a delegate field: match both by type, never by name
		private static List<Delegate> ItemCheckedHandlers(ListView list)
		{
			var events = (System.ComponentModel.EventHandlerList)typeof(System.ComponentModel.Component).GetProperty("Events", Instance)!.GetValue(list)!;
			var found = new List<Delegate>();
			foreach(FieldInfo key in typeof(ListView).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
			{
				object? value = (key.FieldType == typeof(object) ? key.GetValue(null) : null);
				if(value != null && events[value] is ItemCheckedEventHandler handler) found.AddRange(handler.GetInvocationList());
			}
			foreach(FieldInfo field in typeof(ListView).GetFields(Instance))
				if(field.GetValue(list) is ItemCheckedEventHandler handler) found.AddRange(handler.GetInvocationList());
			return found;
		}

		private static void AssertInside(Control control, Control parent, List<string> failures)
		{
			if(control.Width <= 0 || control.Height <= 0) failures.Add(control.Name + " has size " + control.Size);
			else if(!parent.ClientRectangle.Contains(control.Bounds)) failures.Add(control.Name + " " + control.Bounds + " outside " + parent.Name + " " + parent.ClientRectangle);
		}

		[Fact]
		public void TickingRowsByCodeDrivesTheActionsFromExactlyTheTickedRows()
		{
			WithForm(form =>
			{
				ListView list = Get<ListView>(form, "resultslist");
				Assert.True(list.CheckBoxes);

				// Every finder's ObjectSelected needs a loaded map, so with no finder the handler stops before it
				// and the test runs the button and Set row update that follows it
				Assert.Contains(ItemCheckedHandlers(list), d => d.Target == form && d.Method.Name == "resultslist_ItemChecked");
				ShowResultsPanel(form);
				object[] rows = { Row("a"), Row("b"), Row("c") };
				foreach(object row in rows) list.Items.Add(new ListViewItem(new[] { "Row", "0", row.ToString()!, "" }) { Tag = row });
				Application.DoEvents();
				int raised = 0;
				list.ItemChecked += (s, e) => raised++;
				Button edit = Get<Button>(form, "editbutton");
				Button checknone = Get<Button>(form, "checknonebutton");

				list.Items[0].Checked = true;
				list.Items[2].Checked = true;
				Application.DoEvents();
				Assert.Equal(2, raised);
				Assert.Equal(new[] { rows[0], rows[2] }, ((Array)Call(form, "GetChecked")!).Cast<object>().ToArray());
				Call(form, "UpdateButtons");
				Assert.True(edit.Enabled, "Edit stays disabled with rows ticked");
				Assert.True(checknone.Enabled, "Check none stays disabled with rows ticked");

				list.Items[0].Checked = false;
				list.Items[2].Checked = false;
				Application.DoEvents();
				Assert.Equal(4, raised);
				Assert.Empty((Array)Call(form, "GetChecked")!);
				Call(form, "UpdateButtons");
				Assert.False(edit.Enabled, "Edit stays enabled with no rows ticked");
				Assert.False(checknone.Enabled, "Check none stays enabled with no rows ticked");
				Assert.False(Get<Button>(form, "setbutton").Enabled, "Set stays enabled with no rows ticked");
			});
		}

		[Fact]
		public void BothTabPagesSelectAndKeepTheirControlsInside()
		{
			WithForm(form =>
			{
				TabControl tabs = Get<TabControl>(form, "tabs");
				TabPage field = Get<TabPage>(form, "tabfield");
				TabPage query = Get<TabPage>(form, "tabquery");
				Assert.Equal(new[] { field, query }, tabs.TabPages.Cast<TabPage>().ToArray());

				var failures = new List<string>();
				foreach(TabPage page in new[] { query, field })
				{
					tabs.SelectedTab = page;
					Application.DoEvents();
					Assert.Same(page, tabs.SelectedTab);
					Assert.True(page.Visible, page.Name + " is hidden while selected");
					AssertInside(tabs, form, failures);
					foreach(Control control in page.Controls)
						if(control.Visible) AssertInside(control, page, failures);
				}
				Assert.True(failures.Count == 0, string.Join("; ", failures));
			});
		}

		[Fact]
		public void SetRowIsBuiltVisibleAndOffersSubjects()
		{
			WithForm(form =>
			{
				ShowResultsPanel(form);
				Call(form, "UpdateButtons");
				Application.DoEvents();

				Panel panel = Get<Panel>(form, "resultspanel");
				var failures = new List<string>();
				AssertInside(panel, form, failures);
				foreach(string name in new[] { "setsubject", "setkey", "setvalue", "setbrowse", "setbutton", "resultslist" })
				{
					Control control = Get<Control>(form, name);
					if(!control.Visible) failures.Add(name + " is hidden");
					AssertInside(control, panel, failures);
				}
				Assert.True(failures.Count == 0, string.Join("; ", failures));

				ComboBox subject = Get<ComboBox>(form, "setsubject");
				Assert.NotEmpty(subject.Items);
				Assert.True(subject.SelectedIndex >= 0, "no Set subject is selected");
			});
		}
	}
}
