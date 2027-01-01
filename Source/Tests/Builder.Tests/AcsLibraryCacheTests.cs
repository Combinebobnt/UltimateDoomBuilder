using CodeImp.DoomBuilder.GZBuilder.Data;
using CodeImp.DoomBuilder.ZDoom.Scripting;

namespace Builder.Tests
{
	public class AcsLibraryCacheTests
	{
		private static readonly byte[] lib = AcsLibrariesTests.Library(new[] { "Lib" }, new int[0]);

		[Fact]
		public void ResolveReadsOncePerReaderAndFilterKey()
		{
			AcsLibraryCache cache = new AcsLibraryCache();
			int reads = 0;
			Func<byte[]> read = () => { reads++; return lib; };

			AcsLibraryLookup first = cache.Resolve(1, "", "LIB", read);
			Assert.True(first.Found);
			Assert.Equal("Lib", first.Module.Named[0].Name);
			Assert.Same(first, cache.Resolve(1, "", "LIB", read));
			Assert.Equal(1, reads);

			// A rebuilt reader and a changed lump filter both ask again
			cache.Resolve(2, "", "LIB", read);
			Assert.Equal(2, reads);
			cache.Resolve(1, "doom.doom2", "LIB", read);
			Assert.Equal(3, reads);
		}

		[Fact]
		public void NotFoundIsCachedAndExceptionsAreNot()
		{
			AcsLibraryCache cache = new AcsLibraryCache();
			int reads = 0;
			Assert.False(cache.Resolve(1, "", "GONE", () => { reads++; return null; }).Found);
			Assert.False(cache.Resolve(1, "", "GONE", () => { reads++; return null; }).Found);
			Assert.Equal(1, reads);

			bool threw = false;
			try { cache.Resolve(1, "", "BAD", () => { throw new IOException("suspended"); }); }
			catch(IOException) { threw = true; }
			Assert.True(threw);
			Assert.True(cache.Resolve(1, "", "BAD", () => lib).Found);
		}

		[Fact]
		public void LoadAcsNamesMemoizedPerReader()
		{
			AcsLibraryCache cache = new AcsLibraryCache();
			int reads = 0;
			Func<List<string>> read = () => { reads++; return new List<string> { "osacs" }; };
			cache.LoadAcsNames(1, "", read);
			Assert.Equal("osacs", cache.LoadAcsNames(1, "", read)[0]);
			Assert.Equal(1, reads);
			cache.LoadAcsNames(1, "x", read);
			Assert.Equal(2, reads);
		}

		[Fact]
		public void AcsFilesMemoizedPerReaderAndPruned()
		{
			AcsLibraryCache cache = new AcsLibraryCache();
			int reads = 0;
			Func<string[]> read = () => { reads++; return new[] { "acs_src/a.acs" }; };
			cache.AcsFiles(1, "", read);
			Assert.Equal("acs_src/a.acs", cache.AcsFiles(1, "", read)[0]);
			Assert.Equal(1, reads);
			cache.AcsFiles(1, "x", read);
			Assert.Equal(2, reads);
			cache.Prune(new long[0]);
			cache.AcsFiles(1, "x", read);
			Assert.Equal(3, reads);
		}

		[Fact]
		public void BehaviorReusedOnlyForEqualBytes()
		{
			AcsLibraryCache cache = new AcsLibraryCache();
			AcsObjectScripts a = cache.Behavior((byte[])lib.Clone());
			Assert.NotNull(a);
			Assert.Same(a, cache.Behavior((byte[])lib.Clone()));
			byte[] other = AcsLibrariesTests.Library(new[] { "Other" }, new int[0]);
			AcsObjectScripts b = cache.Behavior(other);
			Assert.NotSame(a, b);
			Assert.Equal("Other", b.Named[0].Name);
		}

		[Fact]
		public void SortByNameIgnoresCaseAndPutsIncludesLast()
		{
			List<ScriptItem> items = new List<ScriptItem>
			{
				new ScriptItem("beta", 0, false), new ScriptItem("Lib", 0, true), new ScriptItem("ALPHA", 0, false),
				new ScriptItem("alp", 0, false), new ScriptItem("Beta2", 0, false), new ScriptItem("abc", 0, true),
			};
			items.Sort(ScriptItem.SortByName);
			Assert.Equal("alp,ALPHA,beta,Beta2,abc,Lib", string.Join(",", items.Select(x => x.Name)));
		}

		[Fact]
		public void PruneDropsDeadReaders()
		{
			AcsLibraryCache cache = new AcsLibraryCache();
			int reads = 0;
			Func<byte[]> read = () => { reads++; return lib; };
			cache.Resolve(1, "", "LIB", read);
			cache.Resolve(2, "", "LIB", read);
			cache.Prune(new long[] { 2 });
			cache.Resolve(2, "", "LIB", read);
			Assert.Equal(2, reads);
			cache.Resolve(1, "", "LIB", read);
			Assert.Equal(3, reads);
		}

		[Fact]
		public void CollectThroughCacheReadsSharedLibraryOnce()
		{
			// LOADACS and a module's import name the same library: one read across both Collect calls
			AcsLibraryCache cache = new AcsLibraryCache();
			Dictionary<string, byte[]> wad = new Dictionary<string, byte[]>
			{
				{ "AUTO", AcsLibrariesTests.Library(new[] { "Auto" }, new int[0], "shared") },
				{ "SHARED", AcsLibrariesTests.Library(new[] { "Shared" }, new[] { 5 }) },
			};
			List<string> asked = new List<string>();
			Func<string, AcsLibraryLookup> resolve = lump => cache.Resolve(1, "", lump, () => { asked.Add(lump); return wad.ContainsKey(lump) ? wad[lump] : null; });

			List<string> missing = new List<string>(), loaded = new List<string>();
			AcsObjectScripts first = AcsLibraries.CollectParsed(new string[0], new[] { "auto" }, resolve, missing, loaded);
			AcsObjectScripts second = AcsLibraries.CollectParsed(new[] { "shared" }, new string[0], resolve, missing, loaded);
			Assert.Equal("AUTO,SHARED", string.Join(",", asked));
			Assert.Equal("Auto,Shared", string.Join(",", first.Named.Select(x => x.Name)));
			Assert.Equal("Shared", string.Join(",", second.Named.Select(x => x.Name)));
			Assert.Empty(missing);
		}
	}
}
