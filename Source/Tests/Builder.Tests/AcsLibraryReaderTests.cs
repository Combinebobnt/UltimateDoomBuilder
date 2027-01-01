using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;

namespace Builder.Tests
{
	// Library lookup in WAD and archive resources, as the engines' ACS library namespace
	[Collection("GeneralStatics")]
	public class AcsLibraryReaderTests : IDisposable
	{
		private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
		private readonly string directory = Path.Combine(Path.GetTempPath(), "acs-library-" + Guid.NewGuid().ToString("N"));
		private readonly object previousmap = typeof(General).GetField("map", Static)!.GetValue(null);
		private readonly object previoustemp = typeof(General).GetField("temppath", Static)!.GetValue(null);
		private readonly GameConfiguration config = ResourceReaderReuseTests.CreateConfiguration();

		public AcsLibraryReaderTests()
		{
			Directory.CreateDirectory(directory);
			typeof(General).GetField("map", Static)!.SetValue(null, null);
			typeof(General).GetField("temppath", Static)!.SetValue(null, directory);
		}

		public void Dispose()
		{
			typeof(General).GetField("map", Static)!.SetValue(null, previousmap);
			typeof(General).GetField("temppath", Static)!.SetValue(null, previoustemp);
			Directory.Delete(directory, true);
		}

		private string WriteWad(string file, params (string name, string text)[] lumps)
		{
			string path = Path.Combine(directory, file);
			using(var wad = new WAD(path))
			{
				for(int i = 0; i < lumps.Length; i++)
				{
					byte[] data = Encoding.ASCII.GetBytes(lumps[i].text);
					Lump lump = wad.Insert(lumps[i].name, i, data.Length);
					lump.Stream.Write(data, 0, data.Length);
				}
			}
			return path;
		}

		private static string Text(Stream stream)
		{
			if(stream == null) return null;
			stream.Position = 0;
			using(var reader = new StreamReader(stream)) return reader.ReadToEnd();
		}

		[Fact]
		public void WadLibraryComesFromTheLastAStartRange()
		{
			string path = WriteWad("libs.wad",
				("LIB", "outside"), ("A_START", ""), ("LIB", "first"), ("A_END", ""),
				("A_START", ""), ("A_END", ""),
				("A_START", ""), ("OTHER", "other"), ("LIB", "second"), ("A_END", ""),
				("LIB", "after"), ("LOADACS", "lib"), ("A_START", ""), ("LIB", "unterminated"));
			using(var reader = new WADReader(new DataLocation(DataLocation.RESOURCE_WAD, path, false, false, false, null), config, true))
			{
				Assert.Equal("second", Text(reader.GetAcsLibraryData("LIB")));
				Assert.Equal("other", Text(reader.GetAcsLibraryData("OTHER")));
				Assert.Null(reader.GetAcsLibraryData("MISSING"));
				Assert.Equal("lib", Text(Assert.Single(reader.GetLoadAcsData()).Stream));
			}

			string outside = WriteWad("outside.wad", ("LIB", "outside"), ("A_START", ""), ("A_END", ""));
			using(var reader = new WADReader(new DataLocation(DataLocation.RESOURCE_WAD, outside, false, false, false, null), config, true))
				Assert.Null(reader.GetAcsLibraryData("LIB"));
		}

		[Fact]
		public void ArchiveLibraryIsTheLastAcsFileInSortedOrder()
		{
			string path = Path.Combine(directory, "libs.pk3");
			using(var stream = File.Create(path))
			using(var zip = new ZipArchive(stream, ZipArchiveMode.Create))
			{
				// Stored order differs from the engines' sorted order: the source must not shadow the object
				void Add(string name, string text) { using(var writer = new StreamWriter(zip.CreateEntry(name).Open())) writer.Write(text); }
				Add("acs/mylib.o", "object");
				Add("acs/mylib.acs", "source");
				Add("acs/longlibraryname.o", "long");
				Add("LOADACS", "mylib longlibr");
			}
			using(var reader = new PK3Reader(new DataLocation(DataLocation.RESOURCE_PK3, path, false, false, false, null), config, true))
			{
				// Sorted, acs/mylib.acs comes before acs/mylib.o; the last wins
				Assert.Equal("object", Text(reader.GetAcsLibraryData("MYLIB")));
				Assert.Equal("long", Text(reader.GetAcsLibraryData("LONGLIBR")));
				Assert.Equal("mylib longlibr", Text(Assert.Single(reader.GetLoadAcsData()).Stream));
			}
		}
	}
}
