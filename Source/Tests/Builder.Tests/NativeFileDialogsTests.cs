using System.Collections;
using System.Reflection;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Windows;

namespace Builder.Tests
{
	public class NativeFileDialogsTests
	{
		private const BindingFlags ANY = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

		private static bool IsMono { get { return Type.GetType("Mono.Runtime") != null; } }

		// Runs body with a show delegate in place of the real dialog, restoring the helper's statics afterwards
		private static void WithShow(Func<FileDialog, IWin32Window, DialogResult> show, bool? reuse, Action body)
		{
			Func<FileDialog, IWin32Window, DialogResult> oldshow = NativeFileDialogs.ShowHook;
			bool oldreuse = NativeFileDialogs.ReuseInstances;
			NativeFileDialogs.ShowHook = show;
			if(reuse.HasValue) NativeFileDialogs.ReuseInstances = reuse.Value;
			try { body(); }
			finally
			{
				NativeFileDialogs.ShowHook = oldshow;
				NativeFileDialogs.ReuseInstances = oldreuse;
			}
		}

		private static string State(FileDialog d)
		{
			List<string> s = new List<string>
			{
				"Title=" + d.Title, "Filter=" + d.Filter, "FilterIndex=" + d.FilterIndex, "InitialDirectory=" + d.InitialDirectory,
				"FileName=" + d.FileName, "DefaultExt=" + d.DefaultExt, "AddExtension=" + d.AddExtension, "CheckFileExists=" + d.CheckFileExists,
				"CheckPathExists=" + d.CheckPathExists, "ValidateNames=" + d.ValidateNames, "RestoreDirectory=" + d.RestoreDirectory,
				"DereferenceLinks=" + d.DereferenceLinks, "SupportMultiDottedExtensions=" + d.SupportMultiDottedExtensions,
			};
			if(d is OpenFileDialog) s.Add("Multiselect=" + ((OpenFileDialog)d).Multiselect);
			if(d is SaveFileDialog) s.Add("OverwritePrompt=" + ((SaveFileDialog)d).OverwritePrompt + " CreatePrompt=" + ((SaveFileDialog)d).CreatePrompt);
			return string.Join("; ", s);
		}

		private static void Dirty(FileDialog d)
		{
			d.Title = "Dirty"; d.Filter = "A|*.a|B|*.b"; d.FilterIndex = 2; d.InitialDirectory = "/nonexistent/dir";
			d.FileName = "stale.b"; d.DefaultExt = "b"; d.AddExtension = false; d.CheckFileExists = !d.CheckFileExists;
			d.CheckPathExists = false; d.ValidateNames = false; d.RestoreDirectory = true; d.DereferenceLinks = false;
			d.SupportMultiDottedExtensions = true;
			if(d is OpenFileDialog) ((OpenFileDialog)d).Multiselect = true;
			if(d is SaveFileDialog) { ((SaveFileDialog)d).OverwritePrompt = false; ((SaveFileDialog)d).CreatePrompt = true; }
		}

		[Fact]
		public void ReusesOneDialogPerKind()
		{
			List<FileDialog> seen = new List<FileDialog>();
			WithShow((d, o) => { seen.Add(d); return DialogResult.Cancel; }, true, () =>
			{
				NativeFileDialogs.Open(d => d.Title = "a");
				NativeFileDialogs.Open(d => d.Title = "b");
				NativeFileDialogs.Save(d => d.Title = "c");
				NativeFileDialogs.Save(null);
			});
			Assert.Equal(4, seen.Count);
			Assert.Same(seen[0], seen[1]);
			Assert.Same(seen[2], seen[3]);
			Assert.NotSame(seen[0], seen[2]);
		}

		[Fact]
		public void MonoReusesByDefault()
		{
			Assert.Equal(IsMono, NativeFileDialogs.ReuseInstances);
		}

		[Fact]
		public void FreshDialogPerUseWhenNotReusing()
		{
			List<FileDialog> seen = new List<FileDialog>();
			int disposed = 0;
			WithShow((d, o) => { seen.Add(d); d.Disposed += (s, e) => disposed++; return DialogResult.Cancel; }, false, () =>
			{
				NativeFileDialogs.Open(null);
				NativeFileDialogs.Open(null);
				NativeFileDialogs.Save(null);
			});
			Assert.Equal(3, seen.Count);
			Assert.NotSame(seen[0], seen[1]);
			Assert.True(seen[0] is OpenFileDialog && seen[2] is SaveFileDialog, "the kinds");
			Assert.Equal(3, disposed);
		}

		[Fact]
		public void EachUseStartsFromDefaults()
		{
			string freshopen, freshsave;
			using(OpenFileDialog o = new OpenFileDialog()) freshopen = State(o);
			using(SaveFileDialog s = new SaveFileDialog()) freshsave = State(s);

			foreach(DialogResult first in new[] { DialogResult.OK, DialogResult.Cancel })
			{
				List<string> states = new List<string>();
				WithShow((d, o) => { states.Add(State(d)); if(states.Count % 2 == 1) d.FileName = "/tmp/chosen.b"; return states.Count % 2 == 1 ? first : DialogResult.Cancel; }, true, () =>
				{
					NativeFileDialogs.Open(Dirty);
					NativeFileDialogs.Open(null);
					NativeFileDialogs.Save(Dirty);
					NativeFileDialogs.Save(null);
				});
				Assert.Equal(4, states.Count);
				Assert.NotEqual(freshopen, states[0]);
				Assert.Equal(freshopen, states[1]);
				Assert.Equal(freshsave, states[3]);
			}
		}

		[Fact]
		public void OkReturnsThePathAndCancelReturnsNull()
		{
			DialogResult answer = DialogResult.OK;
			FileDialog last = null;
			WithShow((d, o) => { last = d; d.FileName = "/tmp/maps/" + d.Title + ".wad"; if(d.Title == "two") d.FilterIndex = 2; return answer; }, true, () =>
			{
				int index;
				string one = NativeFileDialogs.Save(d => d.Title = "one");
				string two = NativeFileDialogs.Save(d => { d.Title = "two"; d.Filter = "A|*.a|B|*.b"; }, null, out index);
				Assert.Equal("/tmp/maps/one.wad", one);
				Assert.Equal("/tmp/maps/two.wad", two);
				Assert.Equal(2, index);
				Assert.Equal("", last.FileName);

				answer = DialogResult.Cancel;
				Assert.Null(NativeFileDialogs.Open(d => d.Title = "three", null, out index));
				Assert.Equal(0, index);
				answer = DialogResult.None;
				Assert.Null(NativeFileDialogs.Open(null));
			});
		}

		[Fact]
		public void NestedRequestsAreRefused()
		{
			int shows = 0;
			string nestedopen = "unset", nestedsave = "unset", titleafter = null;
			WithShow((d, o) =>
			{
				shows++;
				if(shows == 1)
				{
					nestedopen = NativeFileDialogs.Open(x => x.Title = "nested");
					nestedsave = NativeFileDialogs.Save(x => x.Title = "nested");
					titleafter = d.Title;
				}
				d.FileName = "/tmp/outer.txt";
				return DialogResult.OK;
			}, true, () =>
			{
				Assert.Equal("/tmp/outer.txt", NativeFileDialogs.Open(d => d.Title = "outer"));
			});
			Assert.Equal(1, shows);
			Assert.Null(nestedopen);
			Assert.Null(nestedsave);
			Assert.Equal("outer", titleafter);
		}

		[Fact]
		public void RecoversAfterExceptions()
		{
			bool throwinshow = true;
			WithShow((d, o) => { if(throwinshow) throw new InvalidOperationException("show"); d.FileName = "/tmp/ok.txt"; return DialogResult.OK; }, true, () =>
			{
				string caught = null;
				try { NativeFileDialogs.Open(d => { throw new InvalidOperationException("setup"); }); }
				catch(InvalidOperationException e) { caught = e.Message; }
				Assert.Equal("setup", caught);

				caught = null;
				try { NativeFileDialogs.Save(d => d.Title = "leftover"); }
				catch(InvalidOperationException e) { caught = e.Message; }
				Assert.Equal("show", caught);

				throwinshow = false;
				string title = null;
				Assert.Equal("/tmp/ok.txt", NativeFileDialogs.Save(d => title = d.Title));
				Assert.Equal("", title);
				Assert.Equal("/tmp/ok.txt", NativeFileDialogs.Open(null));
			});
		}

		private static int LiveHwnds()
		{
			Type t = typeof(Control).Assembly.GetType("System.Windows.Forms.Hwnd");
			Hashtable ht = (Hashtable)t.GetField("windows", ANY).GetValue(null);
			FieldInfo zombie = t.GetField("zombie", ANY);
			int n = 0;
			lock(ht) foreach(DictionaryEntry e in ht) if(!(bool)zombie.GetValue(e.Value)) n++;
			return n;
		}

		[Fact]
		public void MonoRepeatedUseMakesNoWindows()
		{
			if(!IsMono) return;
			WithShow((d, o) => DialogResult.Cancel, null, () =>
			{
				NativeFileDialogs.Open(null);
				NativeFileDialogs.Save(null);
				int before = LiveHwnds();
				for(int i = 0; i < 5; i++)
				{
					NativeFileDialogs.Open(d => d.Title = "x" + i);
					NativeFileDialogs.Save(d => d.Title = "y" + i);
					new FolderSelectDialog { Title = "z", InitialDirectory = "/tmp/a" };
				}
				// Other tests' windows may still die meanwhile; none may be added
				int after = LiveHwnds();
				Assert.True(after <= before, "live Hwnd records " + before + " -> " + after);
			});
		}

		[Fact]
		public void FolderSelectDialogKeepsItsPathSplitting()
		{
			FolderSelectDialog f = new FolderSelectDialog();
			f.Title = null;
			Assert.Equal("Select a folder", f.Title);
			f.Title = "Pick";
			Assert.Equal("Pick", f.Title);

			f.InitialDirectory = "/srv/wads/maps";
			Assert.Equal("\\srv\\wads", f.InitialDirectory);
			Assert.Equal("maps", f.FileName);

			f.InitialDirectory = "";
			Assert.Equal(Environment.CurrentDirectory, f.InitialDirectory);
			Assert.Equal("", f.FileName);
		}
	}
}
