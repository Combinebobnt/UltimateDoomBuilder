using CodeImp.DoomBuilder.IO;
using System.Collections;
using System.Reflection;
using System.Text;

namespace Builder.Tests
{
	public class WadIwadCheckCacheTests : IDisposable
	{
		private readonly string directory = Path.Combine(Path.GetTempPath(), "wad-iwad-check-tests-" + Guid.NewGuid().ToString("N"));
		private readonly string path;

		public WadIwadCheckCacheTests()
		{
			Directory.CreateDirectory(directory);
			path = Path.Combine(directory, "game.wad");
			WriteIwad(path, 0);
		}

		public void Dispose()
		{
			Cache().Remove(Path.GetFullPath(path));
			Directory.Delete(directory, true);
		}

		// An IWAD with no lumps and extra padding bytes, so its length can be changed
		private static void WriteIwad(string file, int padding)
		{
			using(var stream = new FileStream(file, FileMode.Create))
			using(var writer = new BinaryWriter(stream))
			{
				writer.Write(Encoding.ASCII.GetBytes("IWAD"));
				writer.Write(0);
				writer.Write(12 + padding);
				writer.Write(new byte[padding]);
			}
		}

		private static IDictionary Cache()
		{
			return (IDictionary)typeof(WAD).GetField("iwadchecks", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
		}

		// Stands in for a hash result that said official, since no official IWAD is available here
		private void StoreOfficial()
		{
			Type type = typeof(WAD).GetNestedType("IwadCheck", BindingFlags.NonPublic)!;
			object check = Activator.CreateInstance(type)!;
			type.GetField("Length")!.SetValue(check, new FileInfo(path).Length);
			type.GetField("Stamp")!.SetValue(check, File.GetLastWriteTimeUtc(path).Ticks);
			type.GetField("Official")!.SetValue(check, true);
			lock(Cache()) Cache()[Path.GetFullPath(path)] = check;
		}

		private bool OpenOfficial()
		{
			using(var wad = new WAD(path, true)) return wad.IsOfficialIWAD;
		}

		[Fact]
		public void UnchangedFileReusesTheStoredResult()
		{
			Assert.False(OpenOfficial());
			Assert.True(Cache().Contains(Path.GetFullPath(path)));
			StoreOfficial();
			Assert.True(OpenOfficial());
		}

		[Fact]
		public void NewWriteTimeHashesAgain()
		{
			StoreOfficial();
			File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddSeconds(5));
			Assert.False(OpenOfficial());
		}

		[Fact]
		public void NewLengthHashesAgain()
		{
			StoreOfficial();
			DateTime stamp = File.GetLastWriteTimeUtc(path);
			WriteIwad(path, 16);
			File.SetLastWriteTimeUtc(path, stamp);
			Assert.False(OpenOfficial());
		}
	}
}
