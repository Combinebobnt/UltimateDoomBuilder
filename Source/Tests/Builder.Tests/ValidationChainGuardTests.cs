using System.Collections;
using System.Drawing;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Windows;

namespace Builder.Tests
{
	// Mono only: removing a docker whose controls wait in the form's postponed validation chain.
	// Passes vacuously on Windows, where the guard is off.
	[Collection("WindowsUI")]
	public class ValidationChainGuardTests
	{
		private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
		private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;

		// A form with the editor's layout: a non-validating display beside the dockers, both on the form
		private sealed class Harness : IDisposable
		{
			private readonly object previouswindow = typeof(General).GetField("mainwindow", Static).GetValue(null);
			public readonly Form Form = new Form { ClientSize = new Size(800, 600), StartPosition = FormStartPosition.Manual };
			public readonly RenderTargetControl Display = new RenderTargetControl { CausesValidation = false, Dock = DockStyle.Fill };
			public readonly DockersControl Dockers = new DockersControl { Dock = DockStyle.Right, Width = 300 };

			public Harness()
			{
				Form.Controls.Add(Display);
				Form.Controls.Add(Dockers);
				// DockersControl hands focus to General.MainWindow's display; that field is all it reads
				MainForm window = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
				GC.SuppressFinalize(window);
				typeof(MainForm).GetField("display", Instance).SetValue(window, Display);
				typeof(General).GetField("mainwindow", Static).SetValue(null, window);
			}

			public void Dispose()
			{
				Form.Dispose();
				typeof(General).GetField("mainwindow", Static).SetValue(null, previouswindow);
			}
		}

		private static void Pump(int ms)
		{
			DateTime end = DateTime.Now.AddMilliseconds(ms);
			while(DateTime.Now < end) { Application.DoEvents(); Thread.Sleep(10); }
		}

		private static ArrayList Chain(Form form)
		{
			return (ArrayList)typeof(ContainerControl).GetField("pending_validation_chain", Instance).GetValue(form);
		}

		// True when the chain holds the control or anything inside it
		private static bool Holds(ArrayList chain, Control root)
		{
			if(chain == null) return false;
			foreach(object entry in chain)
			{
				Control c = entry as Control;
				if(c == root || (c != null && root.Contains(c))) return true;
			}
			return false;
		}

		private static Docker MakeDocker(string name, Control field)
		{
			Panel content = new Panel();
			content.Controls.Add(field);
			return new Docker(name, name, content);
		}

		private static Control MakeField(string kind)
		{
			switch(kind)
			{
				case "numericupdown": return new NumericUpDown();
				case "treeview": TreeView tree = new TreeView(); tree.Nodes.Add("sector 1"); return tree;
				default: return new TextBox();
			}
		}

		[Theory]
		[InlineData("textbox")]
		[InlineData("numericupdown")]
		[InlineData("treeview")]
		public void DockerRemovedWhileItsFieldAwaitsValidation(string kind)
		{
			if(!ValidationChainGuard.Enabled) return;
			using(Harness h = new Harness())
			{
				Control field = MakeField(kind);
				Docker docker = MakeDocker("portals", field);
				h.Dockers.Add(docker, false);
				h.Form.Show();
				Pump(200);

				// Leaving a docker field for the display postpones its validation
				h.Form.ActiveControl = field;
				h.Form.ActiveControl = h.Display;
				Assert.True(Holds(Chain(h.Form), field), "the field was not left pending");

				// Without the guard, Mono throws a NullReferenceException here
				Control page = docker.Control.Parent;
				h.Dockers.Remove(docker);
				Assert.False(Holds(Chain(h.Form), page), "a removed control is still pending");
				Assert.False(Holds(Chain(h.Form), docker.Control), "a removed control is still pending");
			}
		}

		[Fact]
		public void DockerRemovedWhileItsFieldHasFocus()
		{
			if(!ValidationChainGuard.Enabled) return;
			using(Harness h = new Harness())
			{
				Docker other = MakeDocker("tags", new TextBox());
				NumericUpDown field = new NumericUpDown();
				Docker docker = MakeDocker("portalalign", field);
				h.Dockers.Add(other, false);
				h.Dockers.Add(docker, false);
				h.Form.Show();
				Pump(200);
				h.Dockers.SelectDocker(docker);
				Pump(100);

				// Removal selects the previous docker, moving focus via the tab control to the display, so the
				// field is validated on the way rather than postponed; nothing of the page may stay pending
				h.Form.ActiveControl = field;
				Assert.True(h.Dockers.ContainsFocus, "the field did not take focus");

				Control page = docker.Control.Parent;
				h.Dockers.Remove(docker);
				Assert.False(Holds(Chain(h.Form), page), "a removed control is still pending");
				Assert.False(Holds(Chain(h.Form), docker.Control), "a removed control is still pending");
			}
		}

		[Fact]
		public void OnlyDockerRemovedWhileItsFieldHasFocus()
		{
			if(!ValidationChainGuard.Enabled) return;
			using(Harness h = new Harness())
			{
				NumericUpDown field = new NumericUpDown();
				Docker docker = MakeDocker("portalalign", field);
				h.Dockers.Add(docker, false);
				h.Form.Show();
				Pump(200);

				// No other docker to select, so focus is still in the page when it is cleared
				h.Form.ActiveControl = field;
				Assert.True(h.Dockers.ContainsFocus, "the field did not take focus");

				Control page = docker.Control.Parent;
				h.Dockers.Remove(docker);
				Assert.False(Holds(Chain(h.Form), page), "a removed control is still pending");
				Assert.False(Holds(Chain(h.Form), docker.Control), "a removed control is still pending");
			}
		}

		[Fact]
		public void ForgetDropsOnlyTheSubtreeAndClearsAnEmptiedChain()
		{
			if(!ValidationChainGuard.Enabled) return;
			using(Form form = new Form())
			{
				Panel removed = new Panel();
				TextBox inside = new TextBox();
				TextBox outside = new TextBox();
				removed.Controls.Add(inside);
				form.Controls.Add(removed);
				form.Controls.Add(outside);
				FieldInfo field = typeof(ContainerControl).GetField("pending_validation_chain", Instance);

				field.SetValue(form, new ArrayList { inside, outside, removed });
				ValidationChainGuard.Forget(removed);
				Assert.Equal(1, Chain(form).Count);
				Assert.Same(outside, Chain(form)[0]);

				field.SetValue(form, new ArrayList { inside, removed });
				ValidationChainGuard.Forget(removed);
				Assert.Null(Chain(form));
			}
		}
	}
}
