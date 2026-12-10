using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using Xunit;

namespace Builder.Tests
{
	// The interaction log's runtime toggle, tex batches and dialog snapshots. Swaps General.map and the
	// log's static state, so it must not run beside other tests that do.
	[Collection("GeneralStatics")]
	public class InteractionTraceTests : IDisposable
	{
		private readonly string dir;
		private readonly string path;
		private readonly object previousmap;
		private readonly Func<MapSet> previouslive;

		public InteractionTraceTests()
		{
			dir = Path.Combine(Path.GetTempPath(), "ilogtrace-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(dir);
			path = Path.Combine(dir, InteractionLog.FILE_NAME);
			FieldInfo field = typeof(General).GetField("map", BindingFlags.NonPublic | BindingFlags.Static)!;
			previousmap = field.GetValue(null)!;
			// MapSet's Create* methods read the format limits; maploading keeps IsChanged away from the main window
			var map = (MapManager)RuntimeHelpers.GetUninitializedObject(typeof(MapManager));
			GC.SuppressFinalize(map);
			typeof(MapManager).GetField("io", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(map, RuntimeHelpers.GetUninitializedObject(typeof(UniversalMapSetIO)));
			typeof(MapManager).GetField("maploading", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(map, true);
			field.SetValue(null, map);
			previouslive = InteractionLog.LiveMap;
		}

		public void Dispose()
		{
			InteractionLog.Stop();
			InteractionLog.LiveMap = previouslive;
			typeof(General).GetField("map", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, previousmap);
			Directory.Delete(dir, true);
		}

		private List<Dictionary<string, string>> Lines()
		{
			var lines = new List<Dictionary<string, string>>();
			using(var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
			using(var reader = new StreamReader(fs))
			{
				string? line;
				while((line = reader.ReadLine()) != null)
				{
					var d = new Dictionary<string, string>();
					foreach(string part in line.Split('\t'))
					{
						int eq = part.IndexOf('=');
						if(eq > 0) d[part.Substring(0, eq)] = part.Substring(eq + 1);
					}
					lines.Add(d);
				}
			}
			return lines;
		}

		private List<Dictionary<string, string>> Tex() { return Lines().Where(l => l["ev"] == "tex").ToList(); }

		private (MapSet set, Sector west, Sector east, Linedef shared) Rooms()
		{
			var rooms = LightBakePackTests.Rooms(false);
			MapSet set = rooms.map;
			InteractionLog.LiveMap = () => set;
			return (set, rooms.west, rooms.east, rooms.shared);
		}

		private static Linedef LineAt(MapSet set, double x0, double y0, double x1, double y1)
		{
			return set.Linedefs.First(l => l.Start.Position.x == x0 && l.Start.Position.y == y0 && l.End.Position.x == x1 && l.End.Position.y == y1);
		}

		#region ================== Toggle

		[Fact]
		public void StartStopStartWritesTwoSessionsTheSecondLate()
		{
			Assert.True(InteractionLog.StartAt(path, false));
			InteractionLog.Stop();
			Assert.True(InteractionLog.StartAt(path, true));
			InteractionLog.Stop();

			var sessions = Lines().Where(l => l["ev"] == "session").ToList();
			Assert.Equal(2, sessions.Count);
			Assert.False(sessions[0].ContainsKey("late"));
			Assert.Equal("1", sessions[1]["late"]);
			Assert.Equal(2, Lines().Count(l => l["ev"] == "end"));
		}

		[Fact]
		public void ADialogStateFromAnEarlierSessionIsReplaced()
		{
			using(Form form = new Form())
			{
				Assert.True(InteractionLog.StartAt(path, false));
				InteractionLog.DialogState? first = InteractionLog.DialogShown(null, form, false);
				Assert.NotNull(first);
				InteractionLog.Stop();

				Assert.True(InteractionLog.StartAt(path, true));
				InteractionLog.DialogHidden(first, form); // stale: writes nothing
				InteractionLog.DialogState? second = InteractionLog.DialogShown(first, form, true);
				Assert.NotSame(first, second);
				InteractionLog.DialogHidden(second, form);
				InteractionLog.Stop();
			}

			var opens = Lines().Where(l => l["ev"] == "dialog-open").ToList();
			Assert.Equal(2, opens.Count);
			Assert.All(opens, o => { Assert.Equal("1", o["late"]); Assert.False(o.ContainsKey("open_ms")); });
			var closes = Lines().Where(l => l["ev"] == "dialog-close").ToList();
			Assert.Single(closes);
			Assert.Equal(opens[1]["id"], closes[0]["id"]);
		}

		#endregion

		#region ================== Tex batch

		[Fact]
		public void DiffClassesNameTheKindOfChange()
		{
			string[,] cases =
			{
				{ "STARTAN2", "STARTAN2", "same" }, { "startan2", "STARTAN2", "same" }, { "-", "STARTAN2", "set" },
				{ "", "STARTAN2", "set" }, { "STARTAN2", "-", "clear" }, { "STARTAN2", "STARTAN3", "last1" },
				{ "SW1BRN1", "SW1BRN12", "tailnum" }, { "STARTAN2", "STARXAN2", "one" }, { "BRICK1", "BRICKLIT", "stem" },
				{ "STARTAN2", "FLAT1", "other" }, { "AB1", "XY1", "other" },
			};
			for(int i = 0; i < cases.GetLength(0); i++)
				Assert.True(cases[i, 2] == InteractionTexBatch.DiffClass(cases[i, 0], cases[i, 1]), cases[i, 0] + " -> " + cases[i, 1]);
		}

		[Fact]
		public void RepeatedSetsOnOneSurfaceAreOneNetChange()
		{
			var (set, west, east, shared) = Rooms();
			shared.Front.SetTextureMid("STARTAN2");
			Assert.True(InteractionLog.Open(path));
			shared.Front.SetTextureMid("S");
			shared.Front.SetTextureMid("ST");
			shared.Front.SetTextureMid("STARTAN3");
			InteractionLog.Write("undo-create", "desc", "x");
			InteractionLog.Stop();

			var tex = Tex();
			Assert.Single(tex);
			Assert.Equal("1", tex[0]["n"]);
			Assert.Equal("1", tex[0]["mid"]);
			Assert.Equal("1", tex[0]["lines"]);
			Assert.Equal("0", tex[0]["sectors"]);
			Assert.Equal("last1:1", tex[0]["diff"]);
			Assert.Equal("none", tex[0]["prev"]);
			Assert.Equal("-", tex[0]["action"]);
			// Stamped at its first change and written before the line that flushed it
			var lines = Lines();
			Assert.Equal(lines.FindIndex(l => l["ev"] == "undo-create") - 1, lines.FindIndex(l => l["ev"] == "tex"));
		}

		[Fact]
		public void ANetUnchangedSurfaceIsDroppedAndAnEmptyBatchWritesNothing()
		{
			var (set, west, east, shared) = Rooms();
			shared.Front.SetTextureMid("STARTAN2");
			Assert.True(InteractionLog.Open(path));
			shared.Front.SetTextureMid("FLAT1");
			shared.Front.SetTextureMid("STARTAN2");
			InteractionLog.Write("undo-create", "desc", "x");
			InteractionLog.Stop();
			Assert.Empty(Tex());
		}

		[Fact]
		public void OnlyEditBoundariesFlushTheBatch()
		{
			var (set, west, east, shared) = Rooms();
			Assert.True(InteractionLog.Open(path));
			shared.Front.SetTextureMid("STARTAN3");
			foreach(string ev in new[] { "focus", "stall", "mark", "frames", "texcopy", "dialog-open", "browser", "gl" })
				InteractionLog.Write(ev, "x", "1");
			Assert.Empty(Tex());
			foreach(string ev in new[] { "undo-create", "undo", "redo", "withdraw", "mode", "mapnew", "mapload", "mapswitch", "mapsave", "action-end", "dialog-close" })
			{
				west.SetFloorTexture("FLAT" + ev.Length);
				InteractionLog.Write(ev, "x", "1");
				Assert.True(Tex().Count > 0, ev + " should flush");
				Assert.Equal(ev, Lines().Last()["ev"]);
				Assert.Equal("tex", Lines()[Lines().Count - 2]["ev"]);
				west.SetFloorTexture("RESET");
				InteractionLog.Write("undo-create", "desc", "x");
			}
			west.SetFloorTexture("LAST");
			InteractionLog.Stop();
			Assert.Equal("end", Lines().Last()["ev"]);
			Assert.Equal("tex", Lines()[Lines().Count - 2]["ev"]);
		}

		[Fact]
		public void ANestedDialogKeepsTheOuterEditOneBatchUntilItsWithdraw()
		{
			var (set, west, east, shared) = Rooms();
			shared.Front.SetTextureMid("STARTAN2");
			using(Form outer = new Form())
			using(Form browser = new Form())
			{
				Assert.True(InteractionLog.Open(path));
				var outerstate = InteractionLog.DialogShown(null, outer, false);
				shared.Front.SetTextureMid("STARTAN3");
				var browserstate = InteractionLog.DialogShown(null, browser, false);
				InteractionLog.Write("action-end", "name", "x");
				InteractionLog.DialogHidden(browserstate, browser);
				shared.Front.SetTextureMid("STARTAN4");
				Assert.Empty(Tex());
				InteractionLog.Write("withdraw", "levels", "1");
				InteractionLog.DialogHidden(outerstate, outer);
				InteractionLog.Stop();
			}

			var tex = Tex();
			Assert.Single(tex);
			Assert.Equal("1", tex[0]["n"]);
			Assert.Equal("1", tex[0]["withdrawn"]);
			Assert.Equal("last1:1", tex[0]["diff"]);
		}

		[Fact]
		public void RelationsDescribeWhereEachSurfaceIsFromTheOneBefore()
		{
			var (set, west, east, shared) = Rooms();
			Linedef south = LineAt(set, 0, 0, 128, 0);       // west, ends at v1 like shared
			Linedef north = LineAt(set, 128, 128, 0, 128);   // west, no vertex shared with south
			Linedef eastsouth = LineAt(set, 128, 0, 256, 0); // east
			Linedef eastfar = LineAt(set, 256, 0, 256, 128); // east, no vertex shared with south
			Assert.True(InteractionLog.Open(path));

			Action<Action> edit = a => { a(); InteractionLog.Write("undo-create", "desc", "x"); };
			edit(() => south.Front.SetTextureMid("A1"));
			edit(() => south.Front.SetTextureHigh("A2"));      // same-side
			edit(() => shared.Front.SetTextureLow("A3"));      // adjacent
			edit(() => shared.Back.SetTextureLow("A4"));       // same-line
			edit(() => north.Front.SetTextureMid("A5"));       // adjacent (shares v4 with shared)
			edit(() => south.Front.SetTextureLow("A6"));       // same-sector
			edit(() => eastfar.Front.SetTextureMid("A7"));     // far
			edit(() => west.SetFloorTexture("F1"));            // far (wall in east, flat in west)
			edit(() => west.SetCeilTexture("F2"));             // same-sector
			edit(() => east.SetFloorTexture("F3"));            // neighbour
			edit(() => eastsouth.Front.SetTextureMid("A8"));   // same-sector
			// A batch of three: chain holds the second and third keys' relations
			edit(() => { south.Front.SetTextureMid("B1"); shared.Front.SetTextureMid("B2"); eastfar.Front.SetTextureMid("B3"); });
			InteractionLog.Stop();

			var tex = Tex();
			Assert.Equal(new[] { "none", "same-side", "adjacent", "same-line", "adjacent", "same-sector", "far", "far", "same-sector", "neighbour", "same-sector", "adjacent" },
				tex.Select(t => t["prev"]).ToArray());
			Assert.Equal("3", tex.Last()["n"]);
			Assert.Equal("3", tex.Last()["lines"]);
			Assert.Equal("adjacent:1,far:1", tex.Last()["chain"]);
			Assert.Equal("1", tex[7]["floor"]);
			Assert.Equal("1", tex[7]["sectors"]);
		}

		[Fact]
		public void ACopySourceGivesTheNextBatchItsRelation()
		{
			var (set, west, east, shared) = Rooms();
			Assert.True(InteractionLog.Open(path));
			InteractionLog.TextureCopied(shared.Front, InteractionTexBatch.UPPER);
			shared.Back.SetTextureHigh("X1");
			InteractionLog.Write("action-end", "name", "x");
			InteractionLog.TextureCopied(west, InteractionTexBatch.FLOOR);
			east.SetFloorTexture("X2");
			InteractionLog.Write("action-end", "name", "x");
			InteractionLog.Stop();

			var copies = Lines().Where(l => l["ev"] == "texcopy").ToList();
			Assert.Equal(new[] { "wall", "flat" }, copies.Select(c => c["kind"]).ToArray());
			Assert.Equal(new[] { "upper", "floor" }, copies.Select(c => c["part"]).ToArray());
			var tex = Tex();
			Assert.Equal("same-line", tex[0]["src"]);
			Assert.Equal("upper", tex[0]["srcpart"]);
			Assert.Equal("neighbour", tex[1]["src"]);
			Assert.Equal("floor", tex[1]["srcpart"]);
		}

		[Fact]
		public void OtherMapsSuppressedScopesAndRestoresWriteNoTex()
		{
			var (set, west, east, shared) = Rooms();
			var other = LightBakePackTests.Rooms(false);
			string midbefore = shared.Front.MiddleTexture;
			MemoryStream sidebytes = new MemoryStream(), sectorbytes = new MemoryStream();
			using(SerializerStream w = new SerializerStream(sidebytes)) { w.Begin(); shared.Front.ReadWrite(w); w.End(); }
			using(SerializerStream w = new SerializerStream(sectorbytes)) { w.Begin(); west.ReadWrite(w); w.End(); }
			byte[] side = sidebytes.ToArray(), sector = sectorbytes.ToArray();
			shared.Front.SetTextureMid("CHANGED");
			west.SetFloorTexture("CHANGED");

			Assert.True(InteractionLog.Open(path));
			other.shared.Front.SetTextureMid("OTHERMAP");
			other.west.SetFloorTexture("OTHERMAP");
			InteractionLog.BeginSuppressTex();
			try { east.SetCeilTexture("SUPPRESSED"); }
			finally { InteractionLog.EndSuppressTex(); }
			using(DeserializerStream r = new DeserializerStream(new MemoryStream(side))) { r.Begin(); shared.Front.ReadWrite(r); }
			using(DeserializerStream r = new DeserializerStream(new MemoryStream(sector))) { r.Begin(); west.ReadWrite(r); }
			InteractionLog.Write("undo", "levels", "1");
			InteractionLog.Stop();

			Assert.Equal(midbefore, shared.Front.MiddleTexture);
			Assert.Equal("-", west.FloorTexture);
			Assert.Empty(Tex());
		}

		[Fact]
		public void SelectionFieldIsLeftOutWhenNothingIsSelected()
		{
			Assert.Null(InteractionLog.SelectionField(0, 0, 0, 0));
			Assert.Equal("v0,l3,s1,t0", InteractionLog.SelectionField(0, 3, 1, 0));
		}

		#endregion

		#region ================== Dialog snapshot

		[Fact]
		public void ASnapshotNamesTheChangedControlsAndClickedButtons()
		{
			using(Form form = new Form())
			{
				Panel group = new Panel { Name = "flagsgroup" };
				Panel unnamed = new Panel();
				TextBox tag = new TextBox { Name = "tag", Text = "1" };
				TextBox same = new TextBox { Name = "same", Text = "x" };
				ComboBox combo = new ComboBox { Name = "action" };
				CheckBox check = new CheckBox { Name = "blocking" };
				RadioButton radio = new RadioButton { Name = "front" };
				NumericUpDown numeric = new NumericUpDown { Name = "height", Maximum = 1000 };
				TrackBar track = new TrackBar { Name = "alpha" };
				DataGridView grid = new DataGridView { Name = "fields", ColumnCount = 2, AllowUserToAddRows = false };
				grid.Rows.Add("key", "1");
				TextBox inner = new TextBox { Text = "a" };
				Button apply = new Button { Name = "apply" };
				Button odd = new Button { Name = "has space" };
				group.Controls.AddRange(new Control[] { check, radio, inner });
				unnamed.Controls.Add(numeric);
				form.Controls.AddRange(new Control[] { group, unnamed, tag, same, combo, track, grid, apply, odd });

				DialogSnapshot snap = DialogSnapshot.Take(form);
				Assert.Empty(snap.Changed());
				tag.Text = "2";
				combo.Text = "80";
				check.Checked = true;
				radio.Checked = true;
				numeric.Value = 5;
				track.Value = 3;
				grid.Rows[0].Cells[1].Value = "2";
				inner.Text = "b";
				MethodInfo click = typeof(Control).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance)!;
				click.Invoke(apply, new object[] { EventArgs.Empty });
				click.Invoke(odd, new object[] { EventArgs.Empty });

				Assert.Equal(new[] { "flagsgroup.blocking", "flagsgroup.front", "flagsgroup.#2", "height", "tag", "action", "alpha", "fields" }, snap.Changed().ToArray());
				Assert.Equal(new[] { "apply", "#8" }, snap.Clicked.ToArray());

				// A second show of the same form records its clicks once
				DialogSnapshot again = DialogSnapshot.Take(form);
				Assert.Empty(again.Clicked);
				click.Invoke(apply, new object[] { EventArgs.Empty });
				Assert.Equal(new[] { "apply" }, again.Clicked.ToArray());
			}
		}

		[Fact]
		public void JoinCapsTheEntries()
		{
			var entries = Enumerable.Range(0, 20).Select(i => "c" + i).ToList();
			string joined = DialogSnapshot.Join(entries);
			Assert.True(joined.EndsWith(",c15,+4"), joined);
			Assert.Equal(17, joined.Split(',').Length);
		}

		[Fact]
		public void ADialogCloseCarriesItsChangesAndClicks()
		{
			using(Form form = new Form())
			{
				TextBox tag = new TextBox { Name = "tag", Text = "1" };
				Button cancel = new Button { Name = "cancel" };
				form.Controls.AddRange(new Control[] { tag, cancel });
				Assert.True(InteractionLog.Open(path));
				var state = InteractionLog.DialogShown(null, form, false);
				tag.Text = "5";
				typeof(Control).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(cancel, new object[] { EventArgs.Empty });
				InteractionLog.DialogHidden(state, form);
				InteractionLog.Stop();
			}
			var close = Lines().Single(l => l["ev"] == "dialog-close");
			Assert.Equal("1", close["nchanged"]);
			Assert.Equal("tag", close["changed"]);
			Assert.Equal("cancel", close["clicked"]);
			Assert.True(close.ContainsKey("snap_ms"));
		}

		[Fact]
		public void ClicksPastTheCapAreCounted()
		{
			using(Form form = new Form())
			{
				Button apply = new Button { Name = "apply" };
				form.Controls.Add(apply);
				Assert.True(InteractionLog.Open(path));
				var state = InteractionLog.DialogShown(null, form, false);
				MethodInfo click = typeof(Control).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance)!;
				for(int i = 0; i < 20; i++) click.Invoke(apply, new object[] { EventArgs.Empty });
				InteractionLog.DialogHidden(state, form);
				InteractionLog.Stop();
			}
			string clicked = Lines().Single(l => l["ev"] == "dialog-close")["clicked"];
			Assert.True(clicked.EndsWith(",apply,+4"), clicked);
		}

		private sealed class StubImageSelector : ImageSelectorControl
		{
			protected override Image FindImage(string imagename) { return null; }
			protected override ImageData GetImageData(string imagename) { return null; }
			protected override string BrowseImage(string imagename) { return imagename; }
		}

		[Fact]
		public void ATextureBoxReportsItsRouteAndNameDifference()
		{
			using(Form form = new Form())
			{
				var typed = new StubImageSelector { Name = "frontupper", TextureName = "STARTAN2" };
				var mixed = new StubImageSelector { Name = "frontlow", TextureName = "", MultipleTextures = true };
				form.Controls.AddRange(new Control[] { typed, mixed });
				DialogSnapshot snap = DialogSnapshot.Take(form);
				Control box = (Control)typeof(ImageSelectorControl).GetField("name", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(typed)!;
				typeof(Control).GetMethod("OnKeyPress", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(box, new object[] { new KeyPressEventArgs('3') });
				typed.TextureName = "STARTAN3";
				mixed.TextureName = "STARTAN3";
				Assert.Equal(new[] { "frontupper:typed:last1", "frontlow:other:multi" }, snap.Changed().ToArray());
			}
		}

		#endregion
	}
}
