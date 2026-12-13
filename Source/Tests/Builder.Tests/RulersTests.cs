using System;
using System.Collections.Generic;
using System.IO;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using Xunit;

namespace Builder.Tests
{
	public class RulersTests
	{
		// Write, serialize to text and parse back, the way a .dbs round-trips
		private static Configuration RoundTrip(Rulers rulers)
		{
			Configuration cfg = new Configuration(true);
			rulers.WriteToConfig(cfg, "rulers");
			Configuration back = new Configuration(true);
			Assert.True(back.InputConfiguration(cfg.OutputConfiguration()));
			return back;
		}

		private static Rulers Read(Configuration cfg)
		{
			Rulers r = new Rulers();
			r.ReadFromConfig(cfg, "rulers");
			return r;
		}

		[Fact]
		public void AddRoundsToTheGivenDecimals()
		{
			Rulers r = new Rulers();
			Assert.True(r.Add(new Vector2D(1.23456, -7.0006), new Vector2D(10.6, -3.4), 3));
			Assert.Equal(new Vector2D(1.235, -7.001), r.Items[0].Start);
			Assert.True(r.Add(new Vector2D(1.4, 2.6), new Vector2D(10.6, -3.4), 0));
			Assert.Equal(new Vector2D(1, 3), r.Items[1].Start);
			Assert.Equal(new Vector2D(11, -3), r.Items[1].End);
		}

		[Fact]
		public void AddRefusesZeroLengthNonFiniteAndPastTheCap()
		{
			Rulers r = new Rulers();
			Assert.False(r.Add(new Vector2D(5, 5), new Vector2D(5, 5), 3));
			Assert.False(r.Add(new Vector2D(5, 5), new Vector2D(5.0001, 5), 3)); // zero once rounded
			Assert.False(r.Add(new Vector2D(double.NaN, 0), new Vector2D(1, 1), 3));
			Assert.False(r.Add(new Vector2D(0, 0), new Vector2D(double.PositiveInfinity, 1), 3));
			Assert.Equal(0, r.Count);

			for(int i = 0; i < Rulers.MAX_RULERS; i++) Assert.True(r.Add(new Vector2D(i, 0), new Vector2D(i, 64), 3));
			int version = r.Version;
			Assert.False(r.Add(new Vector2D(0, 0), new Vector2D(1, 1), 3));
			Assert.Equal(Rulers.MAX_RULERS, r.Count);
			Assert.Equal(version, r.Version);
		}

		[Fact]
		public void RemoveAtTakesTheNewestRulerInRange()
		{
			Rulers r = new Rulers();
			r.Add(new Vector2D(0, 0), new Vector2D(64, 0), 3);
			r.Add(new Vector2D(64, 0), new Vector2D(64, 64), 3); // shares the joint at (64, 0)
			Assert.False(r.RemoveAt(new Vector2D(32, 40), 8));
			Assert.Equal(2, r.Count);

			Assert.True(r.RemoveAt(new Vector2D(66, 1), 8));
			Assert.Equal(1, r.Count);
			Assert.Equal(new Vector2D(64, 0), r.Items[0].End);

			Assert.True(r.RemoveAt(new Vector2D(32, 3), 8));
			Assert.Equal(0, r.Count);
		}

		[Fact]
		public void ChangesRaiseChangedAndBumpVersion()
		{
			Rulers r = new Rulers();
			int raised = 0;
			r.Changed += delegate { raised++; };
			int version = r.Version;

			r.Add(new Vector2D(0, 0), new Vector2D(64, 0), 3);
			r.RemoveAt(new Vector2D(32, 0), 1);
			r.Clear();
			Assert.Equal(3, raised);
			Assert.True(r.Version >= version + 3);

			r.Add(new Vector2D(0, 0), new Vector2D(64, 0), 3);
			version = r.Version;
			raised = 0;
			r.ReadFromConfig(new Configuration(true), "rulers");
			Assert.Equal(0, raised);
			Assert.Equal(0, r.Count);
			Assert.True(r.Version > version);
		}

		[Fact]
		public void RoundTripsZeroOneAndThreeRulers()
		{
			Rulers r = new Rulers();
			Assert.Equal(0, Read(RoundTrip(r)).Count);

			r.Add(new Vector2D(64, 0), new Vector2D(320.5, 128), 3);
			Rulers back = Read(RoundTrip(r));
			Assert.Equal(1, back.Count);
			Assert.Equal(new Vector2D(64, 0), back.Items[0].Start); // whole numbers come back as ints
			Assert.Equal(new Vector2D(320.5, 128), back.Items[0].End);

			r.Add(new Vector2D(-12.125, 7), new Vector2D(0, -96), 3);
			r.Add(new Vector2D(1000, 2000), new Vector2D(-1000, -2000.75), 3);
			back = Read(RoundTrip(r));
			Assert.Equal(3, back.Count);
			for(int i = 0; i < 3; i++)
			{
				Assert.Equal(r.Items[i].Start, back.Items[i].Start);
				Assert.Equal(r.Items[i].End, back.Items[i].End);
			}
		}

		[Fact]
		public void WritingFewerRulersLeavesNoStaleEntries()
		{
			Rulers r = new Rulers();
			r.Add(new Vector2D(0, 0), new Vector2D(64, 0), 3);
			r.Add(new Vector2D(0, 0), new Vector2D(0, 64), 3);
			Configuration cfg = new Configuration(true);
			r.WriteToConfig(cfg, "rulers");
			r.RemoveAt(new Vector2D(0, 32), 1);
			r.WriteToConfig(cfg, "rulers");
			Assert.False(cfg.SettingExists("rulers.ruler1"));
			Assert.Equal(1, Read(cfg).Count);
		}

		[Fact]
		public void ReadSkipsBadEntriesAndStopsAtTheCap()
		{
			Configuration cfg = new Configuration(true);
			cfg.WriteSetting("rulers.ruler0.x1", 0); cfg.WriteSetting("rulers.ruler0.y1", 0); cfg.WriteSetting("rulers.ruler0.x2", 64); // no y2
			cfg.WriteSetting("rulers.ruler1.x1", 0); cfg.WriteSetting("rulers.ruler1.y1", 0); cfg.WriteSetting("rulers.ruler1.x2", double.NaN); cfg.WriteSetting("rulers.ruler1.y2", 1);
			cfg.WriteSetting("rulers.ruler2.x1", 5); cfg.WriteSetting("rulers.ruler2.y1", 5); cfg.WriteSetting("rulers.ruler2.x2", 5); cfg.WriteSetting("rulers.ruler2.y2", 5);
			cfg.WriteSetting("rulers.ruler3.x1", "a"); cfg.WriteSetting("rulers.ruler3.y1", 0); cfg.WriteSetting("rulers.ruler3.x2", 1); cfg.WriteSetting("rulers.ruler3.y2", 1);
			for(int i = 4; i < 304; i++)
			{
				string p = "rulers.ruler" + i + ".";
				cfg.WriteSetting(p + "x1", i); cfg.WriteSetting(p + "y1", 0);
				cfg.WriteSetting(p + "x2", i); cfg.WriteSetting(p + "y2", 64.5);
			}

			Rulers r = Read(cfg);
			Assert.Equal(Rulers.MAX_RULERS, r.Count);
			Assert.Equal(new Vector2D(4, 0), r.Items[0].Start);
			Assert.Equal(new Vector2D(4, 64.5), r.Items[0].End);
		}

		// A hand-edited tiny value would be written back in exponent form, which the .dbs parser rejects
		[Fact]
		public void TinyValuesReadAndWriteWithoutExponentForm()
		{
			Configuration cfg = new Configuration(true);
			cfg.WriteSetting("rulers.ruler0.x1", 0.0000001); cfg.WriteSetting("rulers.ruler0.y1", 0);
			cfg.WriteSetting("rulers.ruler0.x2", 64); cfg.WriteSetting("rulers.ruler0.y2", -0.00002);
			Rulers r = Read(cfg);
			Assert.Equal(1, r.Count);
			Assert.Equal(new Vector2D(0, 0), r.Items[0].Start);

			Configuration written = new Configuration(true);
			r.WriteToConfig(written, "rulers");
			string text = written.OutputConfiguration();
			Assert.False(text.Contains("E-"), text);
			Assert.Equal(1, Read(RoundTrip(r)).Count);
		}

		[Fact]
		public void FormatLabelReadsLengthAngleAndFloorDifference()
		{
			Vector2D a = new Vector2D(0, 0);
			Vector2D east = new Vector2D(189, 0);
			string plain = Rulers.FormatLabel(a, east, null);
			Assert.StartsWith("L:189; A:", plain);
			Assert.Equal(plain, Rulers.FormatLabel(a, east, 0));
			Assert.Equal(plain + "; F:+64", Rulers.FormatLabel(a, east, 64));
			Assert.Equal(plain + "; F:-8", Rulers.FormatLabel(a, east, -8));
			Assert.Equal(plain + "; F:+0.5", Rulers.FormatLabel(a, east, 0.5));

			// Draw Lines' wording: angle from Angle2D, length with no decimals
			Vector2D diag = new Vector2D(160, -100);
			int angle = (int)Math.Round(Angle2D.RadToDeg(diag.GetAngle()));
			Assert.Equal("L:189; A:" + angle, Rulers.FormatLabel(a, diag, null));
			Assert.NotEqual(Rulers.FormatLabel(a, east, null), Rulers.FormatLabel(a, new Vector2D(-189, 0), null));
		}

		[Fact]
		public void MeasureStatusAddsAxisRunsBeforeTheFloor()
		{
			Vector2D a = new Vector2D(0, 0), b = new Vector2D(160, -100);
			string plain = Rulers.FormatLabel(a, b, null);
			Assert.Equal(plain + "; dx 160, dy -100; F:+64", MeasureModeStatus(a, b, 64));
			Assert.Equal(plain + "; dx 160, dy -100", MeasureModeStatus(a, b, null));
		}

		private static string MeasureModeStatus(Vector2D a, Vector2D b, double? floor)
		{
			System.Reflection.MethodInfo m = typeof(MeasureMode).GetMethod("FormatStatus", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
			Assert.NotNull(m);
			return (string)m.Invoke(null, new object[] { a, b, floor });
		}

		// Rulers are view data: none of their code may create undo levels, mark the map changed or build geometry
		[Fact]
		public void RulerCodeNeverTouchesTheMap()
		{
			string root = null;
			for(DirectoryInfo d = new FileInfo(typeof(General).Assembly.Location).Directory; d != null && root == null; d = d.Parent)
				if(Directory.Exists(Path.Combine(d.FullName, "Source", "Plugins"))) root = Path.Combine(d.FullName, "Source");
			for(DirectoryInfo d = new FileInfo(typeof(RulersTests).Assembly.Location).Directory; d != null && root == null; d = d.Parent)
				if(Directory.Exists(Path.Combine(d.FullName, "Source", "Plugins"))) root = Path.Combine(d.FullName, "Source");
			Assert.True(root != null, "Source not found above the test binaries");

			string[] files = {
				Path.Combine(root, "Core", "Editing", "Rulers.cs"),
				Path.Combine(root, "Plugins", "BuilderModes", "ClassicModes", "MeasureMode.cs"),
				Path.Combine(root, "Plugins", "BuilderModes", "General", "RulerSession.cs"),
			};
			foreach(string f in files)
			{
				string text = File.ReadAllText(f);
				foreach(string bad in new[] { "CreateUndo", "IsChanged", "Map.Create", "SnapAllToAccuracy", "BeginAddRemove" })
					Assert.False(text.Contains(bad), Path.GetFileName(f) + " contains " + bad);
			}
		}
	}
}
