using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.ZDoom;

namespace CodeImp.DoomBuilder.Data
{
	// A classic engine selects each of these tables independently, not as a set from one WAD.
	internal sealed class ClassicComposite
	{
		internal const string PNAMES = "PNAMES", TEXTURE1 = "TEXTURE1", TEXTURE2 = "TEXTURE2";
		internal static readonly string[] TableNames = { PNAMES, TEXTURE1, TEXTURE2 };
		private readonly Dictionary<string, (string origin, byte[] bytes)> sources = new Dictionary<string, (string, byte[])>();
		private List<AnimatedEntry> animations;
		private string refusal;
		internal string MapRefusal { get; private set; }

		internal static ClassicComposite Read(IEnumerable<DataReader> readers, string packPath, string mapPath, string baseGame,
			IEnumerable<string> physicalNames = null)
		{
			var result = new ClassicComposite();
			if(baseGame == GameType.STRIFE) { result.refusal = "Classic composite output is not supported for Strife's texture format."; return result; }
			packPath = MaterialEditing.FullPath(packPath);
			mapPath = MaterialEditing.FullPath(mapPath);
			var ordered = readers.ToList();
			int iwad = ordered.FindIndex(r => r is WADReader w && w.IsIWAD);
			if(iwad > 0 && ordered.Take(iwad).OfType<WADReader>().Any(w => !w.IsSuspended && TableNames.Any(n => w.WadFile.FindLastLumpIndex(n) >= 0)))
			{
				result.refusal = "Load the IWAD before WADs containing texture tables, so the editor and Test Map use the same tables.";
				return result;
			}
			foreach(DataReader reader in ordered.AsEnumerable().Reverse())
			{
				string path = MaterialEditing.FullPath(reader.Location.location);
				if(MaterialEditing.SamePath(path, packPath) || reader.IsSuspended) continue;
				if(reader is PK3StructuredReader structured)
				{
					var roots = structured.FilesByTitle(string.Empty);
					if(TableNames.Concat(new[] { "ANIMATED" }).Any(n => roots.ContainsKey(n) || structured.Wads.Any(w => w.WadFile.FindLastLumpIndex(n) >= 0)))
					{
						result.refusal = "Move the classic texture or animation tables from " + path + " to a separate WAD before generating wall composites.";
						return result;
					}
				}
				if(!(reader is WADReader wad)) continue;
				bool isMap = MaterialEditing.SamePath(path, mapPath);
				int animationIndex = wad.WadFile.FindLastLumpIndex("ANIMATED");
				if(result.animations == null && animationIndex >= 0 && (!reader.Location.notfortesting || wad.IsIWAD))
					using(var stream = wad.LoadFile("ANIMATED", animationIndex)) result.animations = AnimatedLump.Parse(stream.ToArray());
				string shadowed = isMap && physicalNames != null ? physicalNames.FirstOrDefault(n => wad.WadFile.FindLastLumpIndex(n) >= 0) : null;
				if(shadowed != null)
				{
					result.refusal = result.MapRefusal = "The map WAD already contains " + shadowed + " and would override the generated lump.";
					return result;
				}
				foreach(string name in TableNames)
				{
					int index = wad.WadFile.FindLastLumpIndex(name);
					if(index < 0) continue;
					if(isMap)
					{
						result.refusal = result.MapRefusal = "The map WAD contains " + name + " and loads after the generated pack. Move its texture tables to a separate resource before the pack.";
						return result;
					}
					if(result.sources.ContainsKey(name)) continue;
					if(reader.Location.notfortesting && !wad.IsIWAD)
					{
						result.refusal = name + " comes from " + path + ", which is excluded from testing. Include the resource before generating wall composites.";
						return result;
					}
					using(var stream = reader.LoadFile(name, index)) result.sources.Add(name, (path, stream.ToArray()));
				}
			}
			if(!result.sources.ContainsKey(PNAMES) || !result.sources.ContainsKey(TEXTURE1))
				result.refusal = "Classic wall composites need a loaded WAD with TEXTURE1 and a loaded WAD with PNAMES (usually the IWAD).";
			return result;
		}

		private string AnimationRefusal()
		{
			if(!sources.TryGetValue(TEXTURE2, out var texture2) || texture2.bytes.Length == 0) return null;
			byte[] texture1 = sources[TEXTURE1].bytes;
			int patches = Count(sources[PNAMES].bytes, 8, PNAMES);
			var first = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var second = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			TextureOffsets(texture1, TEXTURE1, patches, first);
			TextureOffsets(texture2.bytes, TEXTURE2, patches, second);
			// Vanilla uses built-in ranges; Boom may replace them with ANIMATED.
			foreach(var entry in AnimatedLump.LoadDefaults("doom").Concat(animations ?? Enumerable.Empty<AnimatedEntry>()))
				if(entry.IsTexture && first.Contains(entry.First) && !first.Contains(entry.Last) && second.Contains(entry.Last))
					return "Animation " + entry.First + " to " + entry.Last + " spans TEXTURE1 and TEXTURE2. Put its frames in one texture table before generating wall composites.";
			return null;
		}

		internal string StaleReason(GeneratedManifest manifest)
		{
			if(manifest.ClassicTables.Count == 0) return null;
			if(refusal != null) return refusal;
			string animationRefusal = AnimationRefusal();
			if(animationRefusal != null) return animationRefusal;
			foreach(string name in TableNames)
			{
				bool hasSource = sources.TryGetValue(name, out var source);
				bool hasCopy = manifest.ClassicTables.TryGetValue(name, out var copy);
				if(hasSource != hasCopy || (hasSource && (!MaterialEditing.SamePath(source.origin, copy.Origin)
					|| GeneratedManifest.Sha256(source.bytes) != copy.SourceHash)))
					return "the effective " + name + " source changed";
			}
			return null;
		}

		internal List<GeneratedLump> BuildTables(GeneratedManifest manifest)
		{
			var walls = manifest.Entries.Where(e => e.IsClassicWall).OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
			var lumps = new List<GeneratedLump>();
			if(walls.Count == 0) { manifest.ClassicTables.Clear(); return lumps; }
			if(refusal != null) throw new InvalidDataException(refusal);
			string animationRefusal = AnimationRefusal();
			if(animationRefusal != null) throw new InvalidDataException(animationRefusal);

			byte[] pnames = sources[PNAMES].bytes;
			int patchCount = Count(pnames, 8, PNAMES);
			if(patchCount + (long)walls.Count > short.MaxValue + 1L)
				throw new InvalidDataException("Not enough classic PNAMES patch indices for the generated textures.");
			var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			for(int i = 0; i < patchCount; i++) taken.Add(Name(pnames, 4 + 8 * i));
			byte[] texture1 = sources[TEXTURE1].bytes;
			int[] offsets = TextureOffsets(texture1, TEXTURE1, patchCount, taken);
			if(offsets.Length == 0) throw new InvalidDataException("TEXTURE1 must already have a first (reserved) texture.");
			bool hasTexture2 = sources.TryGetValue(TEXTURE2, out var texture2);
			if(hasTexture2 && texture2.bytes.Length > 0) TextureOffsets(texture2.bytes, TEXTURE2, patchCount, taken);
			foreach(var wall in walls)
				if(taken.Contains(wall.Name)) throw new InvalidDataException(wall.Name + " is already named in the source texture tables.");

			manifest.ClassicTables.Clear();
			void Add(string name, byte[] bytes)
			{
				var source = sources[name];
				manifest.ClassicTables.Add(name, new ClassicTableCopy(source.origin, GeneratedManifest.Sha256(source.bytes), GeneratedManifest.Sha256(bytes)));
				lumps.Add(new GeneratedLump(name, GeneratedNamespace.Global, bytes));
			}

			Add(PNAMES, Build(writer => {
				writer.Write(patchCount + walls.Count);
				writer.Write(pnames, 4, patchCount * 8);
				foreach(var wall in walls) WriteName(writer, wall.Name);
				writer.Write(pnames, 4 + patchCount * 8, pnames.Length - (4 + patchCount * 8));
			}));
			Add(TEXTURE1, Build(writer => {
				writer.Write(offsets.Length + walls.Count);
				int extra = 4 * walls.Count;
				foreach(int offset in offsets) writer.Write(checked(offset + extra));
				for(int i = 0; i < walls.Count; i++) writer.Write(checked(texture1.Length + extra + i * 32));
				int body = 4 + 4 * offsets.Length;
				writer.Write(texture1, body, texture1.Length - body);
				for(int i = 0; i < walls.Count; i++)
				{
					var wall = walls[i];
					WriteName(writer, wall.Name);
					writer.Write(0); // masked/scale field
					writer.Write((short)wall.CompositeWidth);
					writer.Write((short)wall.CompositeHeight);
					writer.Write(0); // unused column directory
					writer.Write((short)1);
					writer.Write(0); // X and Y patch origins
					writer.Write((short)(patchCount + i));
					writer.Write(0); // unused stepdir and colormap
				}
			}));
			if(hasTexture2) Add(TEXTURE2, texture2.bytes);
			return lumps;
		}

		private static int Count(byte[] data, int entrySize, string name)
		{
			int count = data.Length < 4 ? -1 : BitConverter.ToInt32(data, 0);
			if(count < 0 || count > (data.Length - 4) / entrySize) throw new InvalidDataException(name + " has a truncated or invalid directory.");
			return count;
		}

		private static int[] TextureOffsets(byte[] data, string name, int patches, HashSet<string> taken)
		{
			int count = Count(data, 4, name), body = 4 + 4 * count;
			var offsets = new int[count];
			for(int i = 0; i < count; i++)
			{
				int offset = offsets[i] = BitConverter.ToInt32(data, 4 + 4 * i);
				if(offset < body || offset > data.Length - 22 || BitConverter.ToInt16(data, offset + 16) != 0)
					throw new InvalidDataException(name + " does not have a valid Doom texture directory.");
				int numPatches = BitConverter.ToInt16(data, offset + 20);
				if(numPatches < 0 || numPatches > (data.Length - offset - 22) / 10)
					throw new InvalidDataException(name + " has a truncated or invalid patch list.");
				for(int p = 0; p < numPatches; p++)
					if(BitConverter.ToUInt16(data, offset + 26 + 10 * p) >= patches)
						throw new InvalidDataException(name + " refers to a patch index outside the effective PNAMES.");
				taken.Add(Name(data, offset));
			}
			return offsets;
		}

		private static string Name(byte[] data, int offset) { return Encoding.ASCII.GetString(data, offset, 8).Split('\0')[0]; }
		private static void WriteName(BinaryWriter writer, string name) { writer.Write(Encoding.ASCII.GetBytes(name.PadRight(8, '\0'))); }

		private static byte[] Build(Action<BinaryWriter> write)
		{
			using(var stream = new MemoryStream())
			using(var writer = new BinaryWriter(stream))
			{
				write(writer);
				return stream.ToArray();
			}
		}

		internal static string OutputRefusal(CompositeTexture model, GeneratedOutputFormat format, string baseGame)
		{
			if(format == GeneratedOutputFormat.ZDoom) return null;
			if(baseGame == GameType.STRIFE) return "Classic composite output is not supported for Strife's texture format.";
			if(model.Namespace == TextureNamespace.FLAT && (model.Width != 64 || model.Height != 64))
				return "Classic flat composites must be 64x64.";
			if(model.Width < 1 || model.Height < 1 || model.Width > short.MaxValue || model.Height > short.MaxValue)
				return "Classic composite dimensions must be positive and fit in 16 bits.";
			if(format == GeneratedOutputFormat.Vanilla && model.Height > DoomPictureWriter.MAX_ABSOLUTE_TOP)
				return "Vanilla composite patches cannot be taller than 254 pixels.";
			return null;
		}

		// The rendered ARGB's hash, stored as a classic entry's SourceHash
		internal static string PixelHash(int[] argb)
		{
			byte[] source = new byte[argb.Length * sizeof(int)];
			Buffer.BlockCopy(argb, 0, source, 0, source.Length);
			return GeneratedManifest.Sha256(source);
		}

		internal static GeneratedLump Bake(GeneratedEntry entry, CompositeTexture model, Bitmap pixels, Playpal palette)
		{
			int[] argb = AlignedFlatBaker.ToArgb(pixels);
			entry.SourceHash = PixelHash(argb);
			entry.PaletteHash = GeneratedManifest.PaletteHash(palette);
			byte[] indices = FlatBaker.Quantize(argb, palette);
			if(model.Namespace == TextureNamespace.FLAT)
				return new GeneratedLump(entry.Name, GeneratedNamespace.Flats, DoomFlatWriter.Write(indices, model.Width, model.Height));
			bool[] opaque = Array.ConvertAll(argb, c => (uint)c >> 24 >= 128);
		byte[] patch = DoomPictureWriter.Write(indices, opaque, model.Width, model.Height, 0, 0);
		if(entry.Recipe.Format == GeneratedOutputFormat.Vanilla && BitConverter.ToInt32(patch, 8 + 4 * (model.Width - 1)) > ushort.MaxValue - 3)
			throw new InvalidDataException("The patch is too large for Vanilla's 16-bit column offsets. Reduce its size or use Boom output.");
		return new GeneratedLump(entry.Name, GeneratedNamespace.Patches, patch);
		}
	}
}
