using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Builder.Tests
{
	// Swaps General.map, so it must not run beside other tests that do
	[Collection("GeneralStatics")]
	public class FindResultCsvTests
	{
		private sealed class FakeMap : IDisposable
		{
			private readonly object previousmap;

			public FakeMap()
			{
				FieldInfo field = typeof(General).GetField("map", BindingFlags.NonPublic | BindingFlags.Static)!;
				previousmap = field.GetValue(null);
				var map = (MapManager)RuntimeHelpers.GetUninitializedObject(typeof(MapManager));
				GC.SuppressFinalize(map);

				// Sidedef's constructor sets IsChanged, which reaches the main window unless loading
				typeof(MapManager).GetField("maploading", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(map, true);
				field.SetValue(null, map);
			}

			public void Dispose()
			{
				typeof(General).GetField("map", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, previousmap);
			}
		}

		private static void SetField(object o, string name, object value)
		{
			FieldInfo? f = null;
			for(Type? t = o.GetType(); t != null && f == null; t = t.BaseType)
				f = t.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
			f!.SetValue(o, value);
		}

		private static string Csv(params FindResultRow[] rows)
		{
			StringWriter w = new StringWriter();
			FindResultCsv.Write(rows, w);
			return w.ToString();
		}

		private static string Header(string csv)
		{
			return csv.Substring(0, csv.IndexOf("\r\n", StringComparison.Ordinal));
		}

		[Fact]
		public void EmptyListWritesOnlyTheHeader()
		{
			Assert.Equal(string.Join(",", FindResultCsv.BaseColumns) + "\r\n", Csv());
		}

		[Fact]
		public void QuotesCommasQuotesAndNewlines()
		{
			string[] cells = { "plain", "a,b", "say \"hi\"", "two\nlines", "cr\rhere" };
			string[] expected = { "plain", "\"a,b\"", "\"say \"\"hi\"\"\"", "\"two\nlines\"", "\"cr\rhere\"" };
			for(int i = 0; i < cells.Length; i++)
				Assert.Equal(expected[i], FindResultCsv.Quote(cells[i]));

			FindResultRow r = new FindResultRow { Kind = "Thing", Index = 3, Summary = "Imp, \"angry\"", X = 1.5, Y = -2 };
			string csv = Csv(r);
			Assert.Equal("Thing,3,\"Imp, \"\"angry\"\"\",1.5,-2\r\n", csv.Substring(csv.IndexOf("\r\n", StringComparison.Ordinal) + 2));
		}

		[Fact]
		public void MixedKindsShareOneHeaderAndLeaveForeignCellsEmpty()
		{
			FindResultRow a = new FindResultRow { Kind = "Thing", Index = 0 };
			a.Fields.Add(new KeyValuePair<string, string>("type", "3001"));
			FindResultRow b = new FindResultRow { Kind = "Vertex", Index = 1 };
			b.Fields.Add(new KeyValuePair<string, string>("extra", "x"));

			string[] lines = Csv(a, b).Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
			Assert.Equal("kind,index,summary,x,y,type,extra", lines[0]);
			Assert.Equal("Thing,0,,0,0,3001,", lines[1]);
			Assert.Equal("Vertex,1,,0,0,,x", lines[2]);
		}

		[Fact]
		public void EachKindExportsItsColumns()
		{
			using(new FakeMap())
			{
				MapSet set = new MapSet();
				Vertex v1 = new Vertex(set, 0, new Vector2D(0, 0));
				Vertex v2 = new Vertex(set, 1, new Vector2D(64, 32));
				Sector s = new Sector(set, 0, 0);
				SetField(s, "floorheight", 8);
				SetField(s, "ceilheight", 128);
				SetField(s, "brightness", 160);
				SetField(s, "floortexname", "FLOOR4_8");
				SetField(s, "ceiltexname", "CEIL3_5");
				Linedef l = new Linedef(set, 0, v1, v2);
				Sidedef sd = new Sidedef(set, 0, l, true, s);
				SetField(sd, "texnamehigh", "STARTAN2");
				SetField(sd, "texnamemid", "-");
				SetField(sd, "texnamelow", "STEP1");
				Thing t = new Thing(set, 0, false);
				SetField(t, "type", 3001);
				SetField(t, "angledoom", 90);
				SetField(t, "tag", 7);
				SetField(t, "action", 80);
				SetField(t, "pos", new Vector3D(16, -8, 0));

				var cases = new (MapElement element, string header, string row)[]
				{
					(t, "type,angle,tag,action", "Thing,0,Imp,16,-8,3001,90,7,80"),
					(l, "action,tag,front sector,back sector", "Linedef,0,Imp,32,16,0,0,0,"),
					(sd, "line,side,upper,middle,lower", "Sidedef,0,Imp,32,16,0,front,STARTAN2,-,STEP1"),
					(s, "floor height,ceiling height,brightness,tag,floor flat,ceiling flat", "Sector,0,Imp,32,16,8,128,160,0,FLOOR4_8,CEIL3_5"),
					(v2, "", "Vertex,1,Imp,64,32"),
				};

				List<string> failures = new List<string>();
				foreach(var c in cases)
				{
					string csv = Csv(FindResultRow.FromElement(c.element, "Imp"));
					string header = "kind,index,summary,x,y" + (c.header.Length > 0 ? "," + c.header : "");
					string expected = header + "\r\n" + c.row + "\r\n";
					if(csv != expected) failures.Add(c.element.GetType().Name + ": " + csv.Replace("\r\n", " | "));
				}
				Assert.Empty(failures);
			}
		}

		[Fact]
		public void SummaryDropsTheKindAndIndexPrefix()
		{
			var cases = new (string title, string summary)[]
			{
				("Thing 12 (Imp)", "Imp"),
				("Sector 40", ""),
				("Sector 40 (ceiling) - FLAT", "(ceiling) - FLAT"),
				("Sidedef 3 (front, middle)", "front, middle"),
				("Linedef 7 (Door (fast))", "(Door (fast))"),
				("Custom title", "Custom title"),
			};
			foreach(var c in cases) Assert.Equal(c.summary, FindResultRow.SummaryOf(c.title));
		}

		[Fact]
		public void WriteFileReplacesAnExistingFile()
		{
			string dir = Path.Combine(Path.GetTempPath(), "findcsv-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(dir);
			try
			{
				string path = Path.Combine(dir, "out.csv");
				FindResultCsv.WriteFile(new[] { new FindResultRow { Kind = "Vertex", Index = 1 } }, path);
				FindResultCsv.WriteFile(new[] { new FindResultRow { Kind = "Vertex", Index = 2 } }, path);
				Assert.Equal("kind,index,summary,x,y\r\nVertex,2,,0,0\r\n", File.ReadAllText(path));
				Assert.Single(Directory.GetFiles(dir));
			}
			finally
			{
				Directory.Delete(dir, true);
			}
		}
	}
}
