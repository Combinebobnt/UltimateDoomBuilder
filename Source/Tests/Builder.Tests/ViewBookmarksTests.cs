using System;
using System.Collections;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.VisualModes;
using Xunit;

namespace Builder.Tests
{
	public class ViewBookmarksTests
	{
		private static ViewBookmark View2D(double x, double y, double scale)
		{
			return new ViewBookmark { Kind = ViewBookmarkKind.View2D, Position = new Vector3D(x, y, 0), Scale = scale };
		}

		private static ViewBookmark Camera(double x, double y, double z, double axy, double az)
		{
			return new ViewBookmark { Kind = ViewBookmarkKind.VisualCamera, Position = new Vector3D(x, y, z), AngleXY = axy, AngleZ = az };
		}

		// Serialize to text and parse back, the way a .dbs round-trips
		private static Configuration TextRoundTrip(Configuration cfg)
		{
			string text = cfg.OutputConfiguration();
			Configuration back = new Configuration(true);
			Assert.True(back.InputConfiguration(text));
			Assert.False(back.ErrorResult);
			return back;
		}

		private static ViewBookmarks ReadText(string text)
		{
			Configuration cfg = new Configuration(true);
			Assert.True(cfg.InputConfiguration(text));
			ViewBookmarks read = new ViewBookmarks();
			read.ReadFromConfig(cfg, "bookmarks");
			return read;
		}

		[Fact]
		public void BothKindsRoundTripWithSlotsAndOrderOnUnorderedRoot()
		{
			ViewBookmarks marks = new ViewBookmarks();
			for(int i = 0; i < 12; i++)
			{
				ViewBookmark b = (i % 2 == 0) ? View2D(i * 64, -i * 32.5, 0.5) : Camera(i, i * 2, 73, 1.5708, 3.3);
				b.Name = "Mark " + i;
				if(i < 10) b.Slot = 10 - i;
				Assert.True(marks.Add(b));
			}
			marks.Rename(0, "Say \"hi\" \\ Brücke");

			Configuration cfg = new Configuration(true);
			cfg.Root = new Hashtable();
			marks.WriteToConfig(cfg, "bookmarks");
			Configuration back = TextRoundTrip(cfg);
			back.Root = new Hashtable(back.Root);

			ViewBookmarks read = new ViewBookmarks();
			read.ReadFromConfig(back, "bookmarks");
			Assert.Equal(12, read.Count);
			Assert.Equal("Say \"hi\" \\ Brücke", read[0].Name);
			for(int i = 0; i < 12; i++)
			{
				if(i > 0) Assert.Equal("Mark " + i, read[i].Name);
				Assert.Equal(i < 10 ? 10 - i : 0, read[i].Slot);
				if(i % 2 == 0)
				{
					Assert.Equal(ViewBookmarkKind.View2D, read[i].Kind);
					Assert.Equal(i * 64, read[i].Position.x);
					Assert.Equal(-i * 32.5, read[i].Position.y);
					Assert.Equal(0.5, read[i].Scale, 5);
				}
				else
				{
					Assert.Equal(ViewBookmarkKind.VisualCamera, read[i].Kind);
					Assert.Equal(new Vector3D(i, i * 2, 73), read[i].Position);
					Assert.Equal(1.5708, read[i].AngleXY, 4);
					Assert.Equal(3.3, read[i].AngleZ, 4);
				}
			}
		}

		[Fact]
		public void TinyAndLargeNumbersNeverStopTheParse()
		{
			ViewBookmarks marks = new ViewBookmarks();
			marks.Add(Camera(1e-5, -2e-7, 0.0001, 1e-5, 3.0));
			marks.Add(View2D(123456789.123456, -0.00004, 0.01));

			Configuration cfg = new Configuration(true);
			marks.WriteToConfig(cfg, "bookmarks");
			cfg.WriteSetting("after", 42);
			string text = cfg.OutputConfiguration();
			Assert.DoesNotContain("E-", text);
			Assert.DoesNotContain("E+", text);

			Configuration back = TextRoundTrip(cfg);
			Assert.Equal(42, back.ReadSetting("after", 0));
			ViewBookmarks read = new ViewBookmarks();
			read.ReadFromConfig(back, "bookmarks");
			Assert.Equal(2, read.Count);
			Assert.Equal(new Vector3D(0, 0, 0.0001), read[0].Position);
			Assert.Equal(123456789.1235, read[1].Position.x, 4);
		}

		[Fact]
		public void NonFiniteIsSkippedAtWrite()
		{
			ViewBookmarks marks = new ViewBookmarks();
			marks.Add(View2D(double.NaN, 0, 1));
			marks.Add(Camera(0, 0, double.PositiveInfinity, 0, 3));
			marks.Add(View2D(1, 2, 1));

			Configuration cfg = new Configuration(true);
			marks.WriteToConfig(cfg, "bookmarks");
			ViewBookmarks read = new ViewBookmarks();
			read.ReadFromConfig(TextRoundTrip(cfg), "bookmarks");
			Assert.Equal(1, read.Count);
			Assert.Equal(1, read[0].Position.x);
			Assert.False(View2D(double.NaN, 0, 1).IsFinite());
		}

		[Fact]
		public void WholeNumberCoordinatesSurvive()
		{
			ViewBookmarks marks = new ViewBookmarks();
			marks.Add(Camera(64, -128, 0, 0, Angle2D.PI));
			Configuration cfg = new Configuration(true);
			marks.WriteToConfig(cfg, "bookmarks");
			ViewBookmarks read = new ViewBookmarks();
			read.ReadFromConfig(TextRoundTrip(cfg), "bookmarks");
			Assert.Equal(1, read.Count);
			Assert.Equal(new Vector3D(64, -128, 0), read[0].Position);
			Assert.Equal(0, read[0].AngleXY);
		}

		[Fact]
		public void TolerantReadSkipsBadEntriesAndNeverThrows()
		{
			string longname = new string('n', 200);
			ViewBookmarks read = ReadText(
				"bookmarks {" +
				" bookmark0 { name = \"Bad kind\"; kind = \"orbit\"; x = 1; y = 2; scale = 1.0; }" +
				" bookmark1 { name = \"String x\"; kind = \"2d\"; x = \"abc\"; y = 2; scale = 1.0; }" +
				" bookmark2 { name = \"Struct x\"; kind = \"2d\"; x { a = 1; } y = 2; scale = 1.0; }" +
				" bookmark3 { name = \"Missing y\"; kind = \"2d\"; x = 1; scale = 1.0; }" +
				" bookmark4 { name = \"Huge slot\"; kind = \"2d\"; slot = 9999999999; x = 1; y = 2; scale = 1.0; }" +
				" bookmark5 { name = \"Slot 0\"; kind = \"2d\"; slot = 11; x = 1; y = 2; scale = 1000.0; }" +
				" bookmark6 { name = \"First 3\"; kind = \"2d\"; slot = 3; x = 1; y = 2; scale = 0.0001; }" +
				" bookmark7 { name = \"Second 3\"; kind = \"visual\"; slot = 3; x = 1; y = 2; z = 3; anglexy = 999999999.0; anglez = 0.1; }" +
				" bookmark8 { name = \"" + longname + "\"; kind = \"2d\"; x = 1; y = 2; scale = 1.0; }" +
				" bookmark9 { name = \"   \"; kind = \"2d\"; x = 1; y = 2; scale = 1.0; }" +
				" bookmark11 { name = \"After gap\"; kind = \"2d\"; x = 1; y = 2; scale = 1.0; }" +
				" }");

			Assert.Equal(new[] { "Huge slot", "Slot 0", "First 3", "Second 3", new string('n', ViewBookmarks.MAX_NAME), "Bookmark" },
				new List<ViewBookmark>(Enumerate(read)).ConvertAll(b => b.Name).ToArray());
			Assert.Equal(0, read[0].Slot);
			Assert.Equal(0, read[1].Slot);
			Assert.Equal(90, read[1].Scale, 3);
			Assert.Equal(3, read[2].Slot);
			Assert.Equal(0.01, read[2].Scale, 4);
			Assert.Equal(0, read[3].Slot);
			Assert.Equal(VisualCamera.MAX_ANGLEZ_LOW, read[3].AngleZ);
			Assert.True(read[3].AngleXY >= 0 && read[3].AngleXY < Angle2D.PI2);
		}

		private static IEnumerable<ViewBookmark> Enumerate(ViewBookmarks marks)
		{
			for(int i = 0; i < marks.Count; i++) yield return marks[i];
		}

		[Fact]
		public void EmptyListWritesNoKeyAndDeletesAnOldOne()
		{
			ViewBookmarks marks = new ViewBookmarks();
			marks.Add(View2D(1, 2, 1));
			Configuration cfg = new Configuration(true);
			marks.WriteToConfig(cfg, "bookmarks");
			Assert.True(cfg.SettingExists("bookmarks"));
			marks.RemoveAt(0);
			marks.WriteToConfig(cfg, "bookmarks");
			Assert.False(cfg.SettingExists("bookmarks"));
		}

		[Fact]
		public void StoreSlotCreatesOrOverwritesKeepingNameAndPlace()
		{
			ViewBookmarks marks = new ViewBookmarks();
			marks.Add(new ViewBookmark { Name = "Other", Kind = ViewBookmarkKind.View2D, Scale = 1 });
			ViewBookmark made = marks.StoreSlot(4, View2D(10, 20, 2));
			Assert.Equal("Bookmark 4", made.Name);
			Assert.Equal(4, made.Slot);
			marks.Rename(1, "Renamed");
			marks.Move(1, -1);

			ViewBookmark again = marks.StoreSlot(4, Camera(5, 6, 7, 1, 3));
			Assert.Same(marks[0], again);
			Assert.Equal("Renamed", again.Name);
			Assert.Equal(ViewBookmarkKind.VisualCamera, again.Kind);
			Assert.Equal(new Vector3D(5, 6, 7), again.Position);
			Assert.Equal(2, marks.Count);
			Assert.Null(marks.StoreSlot(0, View2D(0, 0, 1)));
			Assert.Null(marks.StoreSlot(11, View2D(0, 0, 1)));
		}

		[Fact]
		public void SetSlotTakesItFromItsHolderAndAddRefusesAtCap()
		{
			ViewBookmarks marks = new ViewBookmarks();
			marks.Add(new ViewBookmark { Name = "A", Slot = 2 });
			marks.Add(new ViewBookmark { Name = "B" });
			marks.SetSlot(1, 2);
			Assert.Equal(0, marks[0].Slot);
			Assert.Equal(2, marks[1].Slot);
			Assert.Same(marks[1], marks.FindSlot(2));

			while(marks.Count < ViewBookmarks.MAX_COUNT) Assert.True(marks.Add(View2D(0, 0, 1)));
			Assert.False(marks.Add(View2D(0, 0, 1)));
			Assert.Null(marks.StoreSlot(7, View2D(0, 0, 1)));
			Assert.NotNull(marks.StoreSlot(2, View2D(0, 0, 1)));
		}

		[Fact]
		public void ReplaceAllKeepsTheFirstSlotHolderAndCleansNames()
		{
			ViewBookmarks marks = new ViewBookmarks();
			List<ViewBookmark> items = new List<ViewBookmark>
			{
				new ViewBookmark { Name = "  ", Slot = 5 },
				new ViewBookmark { Name = "Two", Slot = 5 },
			};
			marks.ReplaceAll(items);
			Assert.Equal("Bookmark", marks[0].Name);
			Assert.Equal(5, marks[0].Slot);
			Assert.Equal(0, marks[1].Slot);
			Assert.NotSame(items[1], marks[1]);
		}

		[Fact]
		public void RecallRouteCoversEveryPair()
		{
			Assert.Equal(ViewBookmarkRoute.InPlace, ViewBookmarks.RecallRoute(ViewBookmarkKind.View2D, true, false));
			Assert.Equal(ViewBookmarkRoute.SwitchToClassic, ViewBookmarks.RecallRoute(ViewBookmarkKind.View2D, false, true));
			Assert.Equal(ViewBookmarkRoute.Unavailable, ViewBookmarks.RecallRoute(ViewBookmarkKind.View2D, false, false));
			Assert.Equal(ViewBookmarkRoute.InPlace, ViewBookmarks.RecallRoute(ViewBookmarkKind.VisualCamera, false, true));
			Assert.Equal(ViewBookmarkRoute.SwitchToVisual, ViewBookmarks.RecallRoute(ViewBookmarkKind.VisualCamera, true, false));
			Assert.Equal(ViewBookmarkRoute.Unavailable, ViewBookmarks.RecallRoute(ViewBookmarkKind.VisualCamera, false, false));
		}

		[Fact]
		public void VersionBumpsOnEveryChangeAndReadButReadRaisesNoChanged()
		{
			ViewBookmarks marks = new ViewBookmarks();
			int raised = 0;
			marks.Changed += delegate { raised++; };
			int v = marks.Version;
			marks.Add(View2D(0, 0, 1)); Assert.True(marks.Version > v); v = marks.Version;
			marks.Add(View2D(1, 0, 1)); v = marks.Version;
			marks.Rename(0, "x"); Assert.True(marks.Version > v); v = marks.Version;
			marks.SetSlot(0, 1); Assert.True(marks.Version > v); v = marks.Version;
			marks.Move(0, 1); Assert.True(marks.Version > v); v = marks.Version;
			marks.StoreSlot(1, View2D(2, 2, 1)); Assert.True(marks.Version > v); v = marks.Version;
			marks.RemoveAt(0); Assert.True(marks.Version > v); v = marks.Version;
			marks.ReplaceAll(new ViewBookmark[0]); Assert.True(marks.Version > v); v = marks.Version;
			int before = raised;
			marks.ReadFromConfig(new Configuration(true), "bookmarks");
			Assert.True(marks.Version > v);
			Assert.Equal(before, raised);
		}
	}
}
