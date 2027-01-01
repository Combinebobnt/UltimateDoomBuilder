#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.Data
{
	// One sector surface's aligned flat: the flat it shows now and the shift, turn and mirror to bake
	public sealed class AlignedFlatRequest
	{
		public string Flat;
		// True: a generated flat is shifted further from how it looks now. False: from its original source (align actions).
		public bool Compose = true;
		public int QuarterTurns;
		public bool MirrorX;
		public bool MirrorY;
		public int PanX;
		public int PanY;
		// A typed name, or null for PREFIX_NN
		public string Name;
		// True: a refused source skips this request instead of failing the whole bake
		public bool SkipRefused;
		public string Result { get; internal set; }
		public string Refusal { get; internal set; }
		// The TERRAIN mapping the result carries after the bake, or null
		public string Terrain { get; internal set; }
		// Why the flat's TERRAIN mapping wasn't carried, or null
		public string TerrainBlocked { get; internal set; }
	}

	// Bakes shifted, quarter-turned or mirrored flat copies into the map's generated texture pack, for map formats with no flat offsets
	public static class AlignedFlatBaker
	{
		#region ================== Source pixels

		private sealed class FlatSource
		{
			internal string Name;
			internal int Width;
			internal int Height;
			internal byte[] Indices; // a raw Doom flat, permuted without a palette lookup
			internal int[] Argb;
			internal string Hash;
			internal FlatTransform Base = FlatTransform.Identity;
		}

		private sealed class BakedFlat
		{
			internal GeneratedRecipe Recipe;
			internal byte[] Lump;
			internal int[] Argb;
			internal int Width;
			internal int Height;
			internal string SourceHash;
		}

		#endregion

		#region ================== Availability

		// Null when the current map can bake
		public static string UnavailableReason
		{
			get
			{
				if(General.Map == null || General.Map.Data == null) return "No map is open.";
				if(General.Map.UDMF) return "UDMF maps have flat offsets, rotation and scale: set them in the sector's properties instead.";
				return null;
			}
		}

		// What the output format means for testing, or null
		public static string FormatNote
		{
			get
			{
				if(General.Map == null) return null;
				switch(General.Map.Config.GeneratedTextures)
				{
					case GeneratedOutputFormat.Vanilla:
						return "Vanilla output: Test Map loads the pack with -merge. doom.exe needs DeuTex or -merge, and engines with no -merge (Woof) don't load it.";
					case GeneratedOutputFormat.Boom: return "Boom output: 64x64 palette flats, loaded with -file.";
					default: return "ZDoom output: Doom flats stay palette-exact, other sources are written as PNG.";
				}
			}
		}

		// The map's pack, or its default path when none is set yet (null for a map never saved)
		public static string PackPath
		{
			get
			{
				if(General.Map == null) return null;
				string path = General.Map.Options.GeneratedTextures.PackPath;
				return !string.IsNullOrEmpty(path) ? path : GeneratedPack.DefaultPath(General.Map.FilePathName);
			}
		}

		// True once the map has written a pack: later bakes don't ask where it goes
		public static bool HasPack { get { return General.Map != null && !string.IsNullOrEmpty(General.Map.Options.GeneratedTextures.PackPath); } }

		// Save picker for the pack, starting at path; null when cancelled
		public static string ChoosePack(IWin32Window owner, string path)
		{
			using(SaveFileDialog dialog = new SaveFileDialog())
			{
				dialog.Title = "Generated texture pack";
				dialog.Filter = "Doom WAD files (*.wad)|*.wad";
				dialog.DefaultExt = "wad";
				dialog.OverwritePrompt = false;
				if(!string.IsNullOrEmpty(path))
				{
					dialog.InitialDirectory = Path.GetDirectoryName(Path.GetFullPath(path));
					dialog.FileName = Path.GetFileName(path);
				}
				return NativeFileDialogs.Show(dialog, owner) == DialogResult.OK ? dialog.FileName : null;
			}
		}

		// Why a file can't be the map's pack, or null
		public static string PackRefusal(string path)
		{
			return PackTargetRefusal(path) ?? GeneratedPack.Open(path).ReadOnlyReason;
		}

		private static string PackTargetRefusal(string path)
		{
			if(General.Map == null) return "No map is open.";
			IEnumerable<DataLocation> resources = General.Map.Options.Resources;
			if(General.Map.ConfigSettings != null) resources = General.Map.ConfigSettings.Resources.Concat(resources);
			// A symlink at a directory resource's root can load a WAD physically outside that directory.
			if(General.Map.Data != null && General.Map.Data.Containers != null)
				resources = resources.Concat(General.Map.Data.Containers.Select(r => r.Location))
					.Concat(General.Map.Data.Containers.OfType<DirectoryReader>().SelectMany(r => r.Wads).Select(r => r.Location));
			return GeneratedPack.TargetRefusal(path, General.Map.FilePathName, General.Map.Options.GeneratedTextures.PackPath, resources.ToList());
		}

		#endregion

		#region ================== Preview

		// The bake as it would look, one tile, or null with the reason in error
		public static Bitmap Preview(AlignedFlatRequest request, string packpath, out string error)
		{
			GeneratedPack pack = OpenForRead(packpath);
			FlatSource source = Resolve(request, pack, out error);
			if(source == null) return null;
			BakedFlat baked = Bake(source, request, General.Map.Config.GeneratedTextures, out error);
			return baked == null ? null : ToBitmap(baked.Argb, baked.Width, baked.Height);
		}

		// The name the bake would get: an equal earlier bake's, else the next free PREFIX_NN
		public static string ProposedName(AlignedFlatRequest request, string packpath)
		{
			GeneratedPack pack = OpenForRead(packpath);
			string error;
			FlatSource source = Resolve(request, pack, out error);
			if(source == null) return null;
			BakedFlat baked = Bake(source, request, General.Map.Config.GeneratedTextures, out error);
			if(baked == null || string.IsNullOrEmpty(packpath)) return null;
			if(pack == null) pack = GeneratedPack.Open(packpath);
			GeneratedEntry existing = pack.Manifest.FindByRecipe(baked.Recipe);
			if(existing != null) return existing.Name;
			HashSet<string> taken = General.Map.Data.LoadedLumpNames(pack.Path);
			return pack.AllocateName(baked.Recipe.SourceName, baked.Recipe, taken.Contains);
		}

		#endregion

		#region ================== Baking

		// Writes every request's flat into the pack in one write and reloads the changed resources.
		// Sets each request's Result; the caller then changes the sectors under its own undo step.
		public static bool Bake(IList<AlignedFlatRequest> requests, string packpath, out string error)
		{
			error = UnavailableReason;
			if(error != null) return false;
			if(requests == null || requests.Count == 0) { error = "Nothing to bake."; return false; }
			if(string.IsNullOrEmpty(packpath)) { error = "Save the map first, or choose a file for the generated texture pack."; return false; }

			error = PackRefusal(packpath);
			if(error != null) return false;
			GeneratedPack pack = GeneratedPack.Open(packpath);
			if(!pack.IsWritable) { error = pack.ReadOnlyReason; return false; }

			GeneratedOutputFormat format = General.Map.Config.GeneratedTextures;
			GeneratedManifest manifest = GeneratedManifest.Parse(pack.Manifest.ToText());
			HashSet<string> taken = General.Map.Data.LoadedLumpNames(pack.Path);
			Dictionary<string, GeneratedLump> lumps = new Dictionary<string, GeneratedLump>(StringComparer.OrdinalIgnoreCase);
			GeneratedUser user = OpenMapUser;
			string palettehash = GeneratedManifest.PaletteHash(General.Map.Data.Palette);

			int baking = 0;
			foreach(AlignedFlatRequest request in requests)
			{
				request.Result = null;
				request.Refusal = null;
				request.Terrain = null;
				request.TerrainBlocked = null;
				FlatSource source = Resolve(request, pack, out error);
				BakedFlat baked = source == null ? null : Bake(source, request, format, out error);
				if(baked == null)
				{
					if(!request.SkipRefused) return false;
					request.Refusal = error;
					continue;
				}
				baking++;

				GeneratedEntry entry = manifest.FindByRecipe(baked.Recipe);
				string typed = string.IsNullOrEmpty(request.Name) ? null : request.Name.Trim().ToUpperInvariant();
				if(entry != null && typed != null && typed != entry.Name)
				{
					error = "This bake already exists as " + entry.Name + ". Leave the name blank to reuse it.";
					return false;
				}
				if(entry == null)
				{
					// Names this batch already gave out are taken as well
					Func<string, bool> takenelsewhere = n => taken.Contains(n) || lumps.ContainsKey(n);
					string name;
					if(typed != null)
					{
						name = typed;
						error = lumps.ContainsKey(name) ? name + " is already used by another flat in this bake." : pack.NameRefusal(name, baked.Recipe, takenelsewhere);
						if(error != null) return false;
					}
					else
					{
						name = pack.AllocateName(baked.Recipe.SourceName, baked.Recipe, takenelsewhere);
						if(name == null) { error = "Every " + GeneratedPack.NamePrefix(baked.Recipe.SourceName) + "_NN name is taken. Type a name instead."; return false; }
					}

					entry = new GeneratedEntry { Name = name, Kind = GeneratedEntryKind.Flat, Recipe = baked.Recipe, PaletteHash = palettehash, SourceHash = baked.SourceHash };
					manifest.Entries.Add(entry);
					lumps[name] = new GeneratedLump(name, GeneratedNamespace.Flats, baked.Lump);
				}
				entry.AddUser(user);
				request.Result = entry.Name;
			}

			if(baking == 0) return false;
			error = null;

			// The bake just made the open map a user of its entries, so they are among the candidates
			DataManager data = General.Map.Data;
			GeneratedTerrainRefresh terrain = GeneratedTerrain.Refresh(manifest, pack, GeneratedTerrain.UsedBy(manifest.Entries, user), lumps.Keys, data.FloorTerrain, data.GetFlatExists, data.HasModFloorTerrain);
			foreach(AlignedFlatRequest request in requests)
			{
				GeneratedEntry entry = request.Result == null ? null : manifest.Find(request.Result);
				if(entry == null) continue;
				if(entry.Terrain.Length > 0) request.Terrain = entry.Terrain;
				if(terrain.Withheld.Contains(entry)) request.TerrainBlocked = terrain.Blocked;
			}

			// Every bake already existed for this map and the pack is this map's, loaded: nothing to write
			if(lumps.Count == 0 && manifest.ToText() == pack.Manifest.ToText() && HasPack
				&& MaterialEditing.SamePath(MaterialEditing.FullPath(General.Map.Options.GeneratedTextures.PackPath), pack.Path)
				&& General.Map.Data.IsLoadedResource(pack.Path)) return true;

			if(!WritePack(pack, manifest, lumps.Values, out error)) return false;
			int kept = requests.Where(r => r.Terrain != null).Select(r => r.Result).Distinct(StringComparer.OrdinalIgnoreCase).Count();
			General.WriteLogLine("Wrote " + lumps.Count + " generated flat(s) to \"" + pack.Path + "\""
				+ (kept > 0 ? ", TERRAIN kept on " + kept : "") + (terrain.Updated > 0 ? ", TERRAIN updated on " + terrain.Updated : "")
				+ (terrain.Cleared > 0 ? ", TERRAIN removed from " + terrain.Cleared : ""));
			LoadWrittenPack(pack);
			return true;
		}

		// The TERRAIN part of a bake's status line, leading space included, or empty; warning when a mapping wasn't carried
		public static string TerrainSummary(IEnumerable<AlignedFlatRequest> requests, out bool warning)
		{
			List<AlignedFlatRequest> done = requests.Where(r => r.Result != null).ToList();
			int kept = done.Where(r => r.Terrain != null).Select(r => r.Result).Distinct(StringComparer.OrdinalIgnoreCase).Count();
			string blocked = done.Select(r => r.TerrainBlocked).FirstOrDefault(b => b != null);
			warning = blocked != null;
			return (kept > 0 ? " TERRAIN kept on " + kept + " flat(s)." : "") + (blocked != null ? " TERRAIN not kept: " + blocked + "." : "");
		}

		private static void LoadWrittenPack(GeneratedPack pack)
		{
			General.Map.Options.GeneratedTextures.PackPath = pack.Path;
			GeneratedTexturesMapSettings.AppendPackResource(General.Map.Options.Resources, pack.Path);
			General.Map.IsChanged = true;
			General.Map.UndoRedo.InvalidateChangedBaseline();
			General.Map.ReloadChangedResources();
		}

		// A null previousDefinition creates a new entry. An edit must name the exact definition the editor opened.
		public static bool SaveComposite(string packpath, string name, string definition, string previousDefinition, out string error)
		{
			if(General.Map == null || General.Map.Data == null) { error = "No map is open."; return false; }
			error = PackTargetRefusal(packpath);
			if(error != null) return false;
			GeneratedPack pack = GeneratedPack.Open(packpath);
			DataManager data = General.Map.Data;
			var config = General.Map.Config;
			var format = config.GeneratedTextures;
			HashSet<string> taken = previousDefinition == null ? data.LoadedLumpNames(pack.Path) : null;
			GeneratedManifest manifest;
			error = pack.PrepareComposite(name, definition, previousDefinition, n => taken != null && (taken.Contains(n) || data.GetTextureExists(n) || data.GetFlatExists(n)), out manifest, format);
			if(error != null) return false;
			List<GeneratedLump> lumps = null;
			if(format == GeneratedOutputFormat.ZDoom)
				error = ZDoom.CompositeTexture.DependencyRefusal(manifest, name, pack.Path);
			else
			{
				var model = ZDoom.CompositeTexture.Parse(definition);
				error = ClassicComposite.OutputRefusal(model, format, config.BaseGame);
				if(error != null) return false;
				try
				{
					var source = ReadClassicTables(pack.Path, manifest, data.Containers);
					if(source.MapRefusal != null) { error = source.MapRefusal; return false; }
					var entry = manifest.Find(name);
					lumps = entry.IsClassicWall ? source.BuildTables(manifest) : new List<GeneratedLump>();
					lumps.Add(FlattenClassic(entry, model, false));
				}
				catch(Exception e) when(IsFlattenError(e))
				{
					error = "Cannot flatten " + name + ": " + e.Message;
				}
			}
			if(error != null || !WritePack(pack, manifest, lumps, out error)) return false;
			General.WriteLogLine("Wrote composite " + name + " to \"" + pack.Path + "\"");
			LoadWrittenPack(pack);
			return true;
		}

		// Save and Regenerate flatten through here; strict refuses a render that dropped any layer
		private static GeneratedLump FlattenClassic(GeneratedEntry entry, ZDoom.CompositeTexture model, bool strict)
		{
			using(var bitmap = model.CreatePreview(true, strict)) return ClassicComposite.Bake(entry, model, bitmap, General.Map.Data.Palette);
		}

		private static bool IsFlattenError(Exception e)
		{
			return e is IOException || e is InvalidDataException || e is ArgumentException || e is InvalidOperationException
				|| e is UnauthorizedAccessException || e is OverflowException;
		}

		// The stored definition's strict render hashed as Bake hashes it, or null with error
		private static string ClassicRenderHash(GeneratedEntry entry, out string error)
		{
			error = null;
			try
			{
				using(var bitmap = ZDoom.CompositeTexture.Parse(entry.Definition).CreatePreview(true, true))
					return ClassicComposite.PixelHash(ToArgb(bitmap));
			}
			catch(Exception e) when(IsFlattenError(e) || e is ExternalException || e is OutOfMemoryException)
			{
				error = e.Message;
				return null;
			}
		}

		// The Align Floor/Ceiling to Front/Back Side bake, requests[i] aligned to lines[i]. An entry is false when
		// its line isn't at a multiple of 90 degrees, so only the panning was baked.
		public static bool[] AlignRequests(IList<AlignedFlatRequest> requests, IList<Linedef> lines, bool front)
		{
			GeneratedPack pack = OpenForRead(PackPath);
			bool[] square = new bool[requests.Count];
			for(int i = 0; i < requests.Count; i++)
				square[i] = AlignRequest(requests[i], pack, lines[i].Start.Position, lines[i].End.Position, lines[i].Angle, front);
			return square;
		}

		private static bool AlignRequest(AlignedFlatRequest request, GeneratedPack pack, Vector2D start, Vector2D end, double lineangle, bool front)
		{
			ImageData image = General.Map.Data.GetFlatImage(request.Flat);
			int width = 64, height = 64;
			GeneratedEntry entry = pack == null ? null : pack.Manifest.Find(request.Flat);
			if(entry != null && entry.Kind == GeneratedEntryKind.Flat) image = General.Map.Data.GetFlatImage(entry.Recipe.SourceName);
			if(image != null && image.IsImageLoaded && image.Width > 0 && image.Height > 0) { width = image.Width; height = image.Height; }

			int turns, panx, pany;
			bool square = FlatBaker.AlignSettings(lineangle, front, start, end, width, height, out turns, out panx, out pany);
			request.Compose = false;
			request.QuarterTurns = turns;
			request.MirrorX = false;
			request.MirrorY = false;
			request.PanX = panx;
			request.PanY = pany;
			return square;
		}

		// Writes a prepared light texture bake and loads the pack; the caller then edits the map under its undo step
		internal static bool WriteLightBake(GeneratedPack pack, LightBakeWrite write, out string error)
		{
			if(!WritePack(pack, write.Manifest, write.Lumps, out error)) return false;
			General.WriteLogLine("Wrote " + write.NewTextures.Count + " light-baked texture(s) to \"" + pack.Path + "\"");
			LoadWrittenPack(pack);
			return true;
		}

		// One pack write with its reader suspended; the caller reloads the changed resources after a true
		private static bool WritePack(GeneratedPack pack, GeneratedManifest manifest, IEnumerable<GeneratedLump> lumps, out string error)
		{
			error = PackTargetRefusal(pack.Path);
			if(error != null) return false;
			bool suspended = General.Map.Data.SuspendReader(pack.Path);
			bool wrote = false;
			try
			{
				pack.Write(manifest, lumps);
				wrote = true;
				return true;
			}
			catch(Exception e) when(e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException || e is FormatException)
			{
				error = "The generated texture pack wasn't written: " + e.Message;
				return false;
			}
			finally
			{
				// A failed write may have found an externally replaced WAD. Resume would reuse its old lump ranges.
				if(!wrote && suspended) General.Map.ReloadChangedResources();
			}
		}

		#endregion

		#region ================== Manager

		// The map's pack as it is on disk, or null when it has none yet
		internal static GeneratedPack OpenMapPack()
		{
			return HasPack ? OpenForRead(General.Map.Options.GeneratedTextures.PackPath) : null;
		}

		private static ClassicComposite ReadClassicTables(string packPath, GeneratedManifest manifest, IEnumerable<DataReader> readers)
		{
			return ClassicComposite.Read(readers, packPath, General.Map.FilePathName, General.Map.Config.BaseGame,
				manifest.Entries.Where(e => e.IsClassicComposite).Select(e => e.Name));
		}

		private static string ClassicStaleReason(GeneratedPack pack, IEnumerable<DataReader> readers)
		{
			if(pack.Manifest.ClassicTables.Count == 0) return null;
			try { return ReadClassicTables(pack.Path, pack.Manifest, readers).StaleReason(pack.Manifest); }
			catch(Exception e) when(e is IOException || e is InvalidDataException || e is UnauthorizedAccessException) { return "cannot read the effective texture tables: " + e.Message; }
		}

		internal static void WarnIfClassicTablesStale(IEnumerable<DataReader> readers)
		{
			var pack = OpenMapPack();
			if(pack == null || !pack.IsWritable) return;
			string reason = ClassicStaleReason(pack, readers);
			if(reason != null)
				General.ErrorLogger.Add(ErrorType.Warning, "Generated texture tables are stale: " + reason + ". Use Tools > Generated Textures > Regenerate Stale.");
		}

		// A map opened from an archive works on a temporary copy, so it is named by the archive and its entry
		internal static GeneratedUser OpenMapUser
		{
			get
			{
				ArchiveMapSource archive = General.Map.ArchiveSource;
				string file = archive != null ? Path.Combine(archive.ArchivePath, archive.EntryName) : General.Map.FilePathName;
				return new GeneratedUser(file, General.Map.Options.CurrentName);
			}
		}

		// What every entry's own check shares, computed once per status pass; the light inputs only when asked for
		private sealed class StatusContext
		{
			internal readonly GeneratedPack Pack;
			internal readonly string PaletteHash;
			internal readonly string TableStale;
			private bool lightready;
			private Dictionary<string, List<LightBakeShown>> shown;
			private LightBakeBaseResolver resolve;
			private string sources;
			private Dictionary<string, string> patchowners;
			internal readonly bool TerrainBlocked, TerrainLoaded;

			internal StatusContext(GeneratedPack pack)
			{
				Pack = pack;
				PaletteHash = GeneratedManifest.PaletteHash(General.Map.Data.Palette);
				TableStale = ClassicStaleReason(pack, General.Map.Data.Containers);
				TerrainBlocked = GeneratedTerrain.Block(pack, pack.Manifest) != null;
				TerrainLoaded = General.Map.Data.HasModFloorTerrain;
			}

			private void PrepareLight()
			{
				if(lightready) return;
				lightready = true;
				List<string> lit = Pack.Manifest.Entries.Where(e => e.Light != null).Select(e => e.Name).ToList();
				if(lit.Count == 0) return;
				shown = LightBakeGeometry.Shown(General.Map.Map, lit, General.Map.Config.SkyFlatName, LightBakeMapRules.FromMap(General.Map));
				resolve = LightBakeBases.FromData(General.Map.Data, General.Map.Config.MixTexturesFlats);
				sources = LightBakeSourceHash.Compute(General.Map.Map, General.Map.EmissiveDigest, General.Map.LightBakeStore);
				patchowners = Pack.Manifest.Entries.Where(e => e.Light != null).ToDictionary(e => e.Light.Patch, e => e.Name, StringComparer.OrdinalIgnoreCase);
			}

			internal GeneratedEntryState LightStatus(GeneratedEntry entry, out string reason)
			{
				PrepareLight();
				LightBakeBase found = resolve(entry.Light.Base, entry.Light.BaseKind == GeneratedEntryKind.Flat, out string refusal);
				shown.TryGetValue(entry.Name, out List<LightBakeShown> surfaces);
				return GeneratedTexturesBookkeeping.LightStaleness(entry, found, refusal, surfaces, OpenMapUser, sources, out reason,
					TerrainBlocked, TerrainLoaded);
			}

			internal string PatchOwner(string name)
			{
				PrepareLight();
				return patchowners != null && patchowners.TryGetValue(name, out string owner) ? owner : null;
			}
		}

		// One entry's own state, before MarkWaiting
		private static GeneratedEntryState OwnStatus(GeneratedEntry entry, StatusContext context, out string reason)
		{
			if(entry.Light != null) return context.LightStatus(entry, out reason);
			if(entry.Kind == GeneratedEntryKind.LightPatch)
			{
				string owner = context.PatchOwner(entry.Name);
				reason = owner != null ? "light of " + owner : "not checked";
				return GeneratedEntryState.NotChecked;
			}
			if(entry.IsClassicComposite)
			{
				// Tables win; Regenerate rebuilds them and checks the image in the same pass
				if(entry.IsClassicWall && context.TableStale != null) { reason = context.TableStale; return GeneratedEntryState.Stale; }
				if(GeneratedTexturesBookkeeping.LayersItself(entry)) { reason = "a layer is its own output"; return GeneratedEntryState.NotChecked; }
				return ClassicImageStatus(entry, context, out reason);
			}
			if(entry.Kind != GeneratedEntryKind.Flat || entry.Recipe.SourceKind != GeneratedEntryKind.Flat)
			{
				reason = "not checked";
				return GeneratedEntryState.NotChecked;
			}
			FlatSource source = LoadSource(entry.Recipe.SourceName, out string error);
			// Only the open map's entries are checked for terrain, so others never log a bad mapping
			bool uses = entry.Users.Contains(OpenMapUser);
			string terrainbase = uses ? GeneratedTerrain.Base(entry) : null;
			string terrain = terrainbase == null ? null : GeneratedTerrain.For(General.Map.Data.FloorTerrain, terrainbase, GeneratedEntryKind.Flat);
			GeneratedEntryState state = GeneratedTexturesBookkeeping.Staleness(entry, source == null ? null : source.Hash, source != null && source.Indices != null, context.PaletteHash, out reason,
				terrain, uses, context.TerrainBlocked, context.TerrainLoaded);
			if(source == null && error != null) reason = error;
			return state;
		}

		private static GeneratedEntryState ClassicImageStatus(GeneratedEntry entry, StatusContext context, out string reason)
		{
			string hash = ClassicRenderHash(entry, out string error);
			return GeneratedTexturesBookkeeping.CompositeStaleness(entry, hash, error, context.PaletteHash, out reason);
		}

		// Each entry's state against the loaded sources, the open map and its undo history
		internal static List<GeneratedEntryStatus> Statuses(GeneratedPack pack)
		{
			List<GeneratedEntryStatus> result = new List<GeneratedEntryStatus>();
			HashSet<string> used = GeneratedTexturesBookkeeping.UsedNames(General.Map.Map);
			List<string> names = pack.Manifest.Entries.Select(e => e.Name).ToList();
			HashSet<string> history = General.Map.UndoRedo.NamesInHistory(names);
			StatusContext context = new StatusContext(pack);
			foreach(GeneratedEntry entry in pack.Manifest.Entries.OrderBy(e => e.Name, StringComparer.Ordinal))
			{
				GeneratedEntryStatus status = new GeneratedEntryStatus { Entry = entry, UsedByOpenMap = used.Contains(entry.Name), InHistory = history.Contains(entry.Name) };
				status.State = OwnStatus(entry, context, out status.Reason);
				result.Add(status);
			}
			GeneratedTexturesBookkeeping.MarkWaiting(result, GeneratedTexturesBookkeeping.Dependents(pack.Manifest));
			GeneratedTexturesBookkeeping.MarkDependencies(result);
			return result;
		}

		// Drops the named entries and their lumps, retiring the names
		internal static bool RemoveEntries(GeneratedPack pack, ICollection<string> names, out string error)
		{
			if(!pack.IsWritable) { error = pack.ReadOnlyReason; return false; }
			GeneratedManifest manifest = GeneratedManifest.Parse(pack.Manifest.ToText());
			GeneratedTexturesBookkeeping.Remove(manifest, names);
			List<GeneratedLump> lumps = new List<GeneratedLump>();
			if(pack.Manifest.Entries.Count(e => e.IsClassicWall) != manifest.Entries.Count(e => e.IsClassicWall)
				&& !RebuildClassicTables(pack, manifest, lumps, out error)) return false;
			if(!WritePack(pack, manifest, lumps, out error)) return false;
			General.WriteLogLine("Removed " + names.Count + " unused generated texture(s) from \"" + pack.Path + "\"");
			General.Map.ReloadChangedResources();
			return true;
		}

		// Rebakes the named entries and the in-pack entries built from them, in passes: each pass rebakes what is
		// stale on its own against the reloaded pack, so a dependent follows its source. A pass writes all or nothing.
		internal static bool Regenerate(GeneratedPack pack, ICollection<string> names, out string error)
		{
			if(!pack.IsWritable) { error = pack.ReadOnlyReason; return false; }
			string path = pack.Path;
			HashSet<string> scope = GeneratedTexturesBookkeeping.WithDependents(names, GeneratedTexturesBookkeeping.Dependents(pack.Manifest));
			List<string> rebaked = new List<string>();
			for(int pass = 1; ; pass++)
			{
				if(pass > 1)
				{
					try { pack = OpenForRead(path); }
					catch(Exception e) when(e is IOException || e is UnauthorizedAccessException || e is InvalidDataException || e is FormatException) { error = "Cannot reopen the generated texture pack: " + e.Message; break; }
					if(pack == null) { error = "The generated texture pack is gone."; break; }
				}
				// The last pass only checks, so a layer cycle that never settles ends here
				List<string> stale;
				if(!RegeneratePass(pack, scope, pass <= scope.Count + 1, rebaked, out stale, out error)) break;
				if(stale.Count == 0) break;
				if(pass > scope.Count + 1) { error = string.Join(", ", stale) + (stale.Count == 1 ? " is" : " are") + " still stale after " + (pass - 1) + " passes."; break; }
			}
			if(rebaked.Count > 0) General.WriteLogLine("Regenerated " + rebaked.Count + " generated texture(s) in \"" + path + "\"");
			if(error != null && rebaked.Count > 0) error = "Regenerated " + string.Join(", ", rebaked) + ". " + error;
			return error == null;
		}

		// stale: the scope's own-stale entries. When write, rebakes them, writes once and reloads.
		private static bool RegeneratePass(GeneratedPack pack, ICollection<string> scope, bool write, List<string> rebaked, out List<string> stale, out string error)
		{
			error = null;
			stale = new List<string>();
			StatusContext context = new StatusContext(pack);
			GeneratedManifest manifest = GeneratedManifest.Parse(pack.Manifest.ToText());
			foreach(GeneratedEntry entry in manifest.Entries.Where(e => scope.Contains(e.Name)).OrderBy(e => e.Name, StringComparer.Ordinal))
				if(OwnStatus(entry, context, out _) == GeneratedEntryState.Stale) stale.Add(entry.Name);
			if(stale.Count == 0 || !write) return true;

			List<GeneratedLump> lumps = new List<GeneratedLump>();
			List<string> done = new List<string>();
			if(context.TableStale != null && stale.Any(n => manifest.Find(n).IsClassicWall) && !RebuildClassicTables(pack, manifest, lumps, out error)) return false;
			foreach(string name in stale)
			{
				GeneratedEntry entry = manifest.Find(name);
				if(entry.IsClassicComposite)
				{
					// A wall stale for its tables alone keeps its image; a missing layer shows up on the next check
					if(entry.IsClassicWall && context.TableStale != null && ClassicImageStatus(entry, context, out _) != GeneratedEntryState.Stale)
					{
						done.Add(name);
						continue;
					}
					try { lumps.Add(FlattenClassic(entry, ZDoom.CompositeTexture.Parse(entry.Definition), true)); }
					catch(Exception e) when(IsFlattenError(e)) { error = name + ": " + e.Message; return false; }
				}
				else if(entry.Kind == GeneratedEntryKind.Flat)
				{
					FlatSource source = LoadSource(entry.Recipe.SourceName, out error);
					if(source == null) { error = name + ": " + error; return false; }
					BakedFlat baked = Bake(source, new FlatTransform(entry.Recipe.Orientation, entry.Recipe.OffsetX, entry.Recipe.OffsetY), entry.Recipe.Format, out error);
					if(baked == null) { error = name + ": " + error; return false; }
					if(!baked.Recipe.Equals(entry.Recipe))
					{
						GeneratedEntry other = manifest.FindByRecipe(baked.Recipe);
						if(other != null) { error = name + ": its source changed size, and the result would equal " + other.Name + "."; return false; }
						entry.Recipe = baked.Recipe;
					}
					entry.SourceHash = baked.SourceHash;
					entry.PaletteHash = context.PaletteHash;
					lumps.Add(new GeneratedLump(entry.Name, GeneratedNamespace.Flats, baked.Lump));
				}
				else continue;
				done.Add(name);
			}
			if(done.Count == 0) { stale.Clear(); return true; }
			// Their LoadSource just succeeded, so the base is loaded; the next pass then sees them current
			GeneratedTerrain.Refresh(manifest, pack, GeneratedTerrain.UsedBy(done.Select(manifest.Find), OpenMapUser), null,
				General.Map.Data.FloorTerrain, n => true, context.TerrainLoaded);
			if(!WritePack(pack, manifest, lumps, out error)) return false;
			foreach(string name in done) if(!rebaked.Contains(name, StringComparer.OrdinalIgnoreCase)) rebaked.Add(name);
			General.Map.ReloadChangedResources();
			return true;
		}

		private static bool RebuildClassicTables(GeneratedPack pack, GeneratedManifest manifest, List<GeneratedLump> lumps, out string error)
		{
			error = null;
			try
			{
				if(manifest.Entries.Any(e => e.IsClassicWall)) lumps.AddRange(ReadClassicTables(pack.Path, manifest, General.Map.Data.Containers).BuildTables(manifest));
				else manifest.ClassicTables.Clear();
				return true;
			}
			catch(Exception e) when(e is IOException || e is InvalidDataException || e is UnauthorizedAccessException || e is OverflowException)
			{
				error = "Cannot rebuild the generated texture tables: " + e.Message;
				return false;
			}
		}

		// After a save into a file: the saved map becomes a user of exactly the entries it shows. Writes only on a
		// change, and a failure is a warning, never a failed save.
		internal static void UpdateUsersAfterSave()
		{
			GeneratedPack pack;
			try { pack = OpenMapPack(); }
			catch(Exception e) when(e is IOException || e is UnauthorizedAccessException) { pack = null; }
			if(pack == null || !pack.Exists || !pack.IsWritable || !General.Map.Data.IsLoadedResource(pack.Path)) return;

			GeneratedManifest manifest = GeneratedManifest.Parse(pack.Manifest.ToText());
			List<string> lit = manifest.Entries.Where(e => e.Light != null).Select(e => e.Name).ToList();
			bool changed = GeneratedTexturesBookkeeping.UpdateAfterSave(manifest, OpenMapUser, GeneratedTexturesBookkeeping.UsedNames(General.Map.Map),
				LightBakeGeometry.Shown(General.Map.Map, lit, General.Map.Config.SkyFlatName),
				lit.Count > 0 ? General.Map.UndoRedo.NamesInHistory(lit) : null);
			if(!changed) return;
			string error;
			if(!WritePack(pack, manifest, null, out error))
			{
				General.ErrorLogger.Add(ErrorType.Warning, "Generated texture users weren't updated. " + error);
				return;
			}
			General.WriteLogLine("Updated the generated texture users of \"" + pack.Path + "\"");
			General.Map.ReloadChangedResources();
		}

		#endregion

		#region ================== Internals

		private static GeneratedPack OpenForRead(string packpath)
		{
			return string.IsNullOrEmpty(packpath) || !File.Exists(packpath) ? null : GeneratedPack.Open(packpath);
		}

		// The flat to bake from: a generated flat's own source, its recipe the base when composing
		private static FlatSource Resolve(AlignedFlatRequest request, GeneratedPack pack, out string error)
		{
			error = null;
			if(request == null || string.IsNullOrEmpty(request.Flat) || request.Flat == "-") { error = "The surface has no flat."; return null; }
			string name = request.Flat;
			FlatTransform basetransform = FlatTransform.Identity;
			GeneratedEntry entry = pack == null ? null : pack.Manifest.Find(name);
			if(entry != null && entry.Kind == GeneratedEntryKind.Flat)
			{
				name = entry.Recipe.SourceName;
				if(request.Compose) basetransform = new FlatTransform(entry.Recipe.Orientation, entry.Recipe.OffsetX, entry.Recipe.OffsetY);
			}

			FlatSource source = LoadSource(name, out error);
			if(source != null) source.Base = basetransform;
			return source;
		}

		private static FlatSource LoadSource(string name, out string error)
		{
			DataManager data = General.Map.Data;
			ImageData image = data.GetFlatImage(name);
			if(image == null || image == data.UnknownImage || image == data.WhiteTexture) { error = name + " isn't a loaded flat."; return null; }
			error = FlatBaker.SourceRefusal(name, General.Map.Config.SkyFlatName, data.IsAnimated(image));
			if(error != null) return null;

			FlatSource source = new FlatSource { Name = image.Name };
			if(image is FlatImage)
			{
				string location = string.Empty;
				Stream stream = data.GetFlatData(image.Name, image.HasLongName, ref location);
				if(stream != null)
				{
					byte[] lump = new byte[stream.Length];
					lock(stream)
					{
						stream.Seek(0, SeekOrigin.Begin);
						stream.Read(lump, 0, lump.Length);
					}
					int size;
					if(ImageDataFormat.IsRawSquareFlat(lump, out size))
					{
						source.Indices = lump;
						source.Width = source.Height = size;
						source.Hash = GeneratedManifest.Sha256(lump);
						return source;
					}
				}
			}

			using(Bitmap bitmap = image.LocalGetBitmapOrNull(false))
			{
				if(bitmap == null) { error = name + " doesn't load, so it can't be baked."; return null; }
				source.Width = bitmap.Width;
				source.Height = bitmap.Height;
				source.Argb = ToArgb(bitmap);
			}
			byte[] bytes = new byte[source.Argb.Length * 4];
			Buffer.BlockCopy(source.Argb, 0, bytes, 0, bytes.Length);
			source.Hash = GeneratedManifest.Sha256(bytes);
			return source;
		}

		private static BakedFlat Bake(FlatSource source, AlignedFlatRequest request, GeneratedOutputFormat format, out string error)
		{
			FlatTransform transform = FlatTransform.FromSettings(request.QuarterTurns, request.MirrorX, request.MirrorY, request.PanX, request.PanY);
			return Bake(source, transform.After(source.Base), format, out error);
		}

		private static BakedFlat Bake(FlatSource source, FlatTransform transform, GeneratedOutputFormat format, out string error)
		{
			transform = transform.Normalized(source.Width, source.Height);

			BakedFlat baked = new BakedFlat { SourceHash = source.Hash };
			byte[] indices = null;
			if(source.Indices != null)
			{
				indices = FlatBaker.Apply(source.Indices, source.Width, source.Height, transform, out baked.Width, out baked.Height);
				baked.Argb = FlatBaker.Expand(indices, General.Map.Data.Palette);
			}
			else
			{
				int[] argb = FlatBaker.Apply(source.Argb, source.Width, source.Height, transform, out baked.Width, out baked.Height);
				for(int i = 0; i < argb.Length; i++) argb[i] |= unchecked((int)0xFF000000);
				if(format != GeneratedOutputFormat.ZDoom)
				{
					indices = FlatBaker.Quantize(argb, General.Map.Data.Palette);
					argb = FlatBaker.Expand(indices, General.Map.Data.Palette);
				}
				baked.Argb = argb;
			}

			error = FlatBaker.SizeRefusal(format, source.Name, baked.Width, baked.Height);
			if(error != null) return null;

			baked.Recipe = GeneratedRecipe.ForFlat(source.Name, GeneratedEntryKind.Flat, transform.Orientation, transform.OffsetX, transform.OffsetY, baked.Width, baked.Height, format);
			if(indices != null)
			{
				baked.Lump = DoomFlatWriter.Write(indices, baked.Width, baked.Height);
			}
			else
			{
				using(Bitmap bitmap = ToBitmap(baked.Argb, baked.Width, baked.Height)) baked.Lump = PngLumpWriter.Write(bitmap);
			}
			return baked;
		}

		internal static int[] ToArgb(Bitmap bitmap)
		{
			// LockBits converts the format pixel for pixel; drawing into a copy would rescale by DPI
			int[] pixels = new int[bitmap.Width * bitmap.Height];
			BitmapData data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
			try
			{
				for(int y = 0; y < bitmap.Height; y++)
					Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * bitmap.Width, bitmap.Width);
			}
			finally { bitmap.UnlockBits(data); }
			return pixels;
		}

		internal static Bitmap ToBitmap(int[] argb, int width, int height)
		{
			Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
			BitmapData data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
			try
			{
				for(int y = 0; y < height; y++)
					Marshal.Copy(argb, y * width, data.Scan0 + y * data.Stride, width);
			}
			finally { bitmap.UnlockBits(data); }
			return bitmap;
		}

		#endregion
	}
}
