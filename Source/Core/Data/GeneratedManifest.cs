#region ================== Namespaces

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.ZDoom;

#endregion

namespace CodeImp.DoomBuilder.Data
{
	// What a generated pack writes: game configs name it with the generatedtextures key
	internal enum GeneratedOutputFormat { Vanilla, Boom, ZDoom }

	// LightPatch: a baked light patch PNG, never rebuilt from its recipe
	internal enum GeneratedEntryKind { Flat, Patch, Texture, Composite, LightPatch }

	internal static class GeneratedFormats
	{
		private static readonly string[] FORMAT_NAMES = { "vanilla", "boom", "zdoom" };
		private static readonly string[] KIND_NAMES = { "flat", "patch", "texture", "composite", "lightpatch" };
		private static readonly string[] SURFACE_NAMES = { "floor", "ceiling", "upper", "middle", "lower" };

		// The default when a config has no key: vanilla output loads only with -merge, the safest assumption
		internal static GeneratedOutputFormat ParseFormat(string name)
		{
			int index = Array.IndexOf(FORMAT_NAMES, (name ?? string.Empty).Trim().ToLowerInvariant());
			return index < 0 ? GeneratedOutputFormat.Vanilla : (GeneratedOutputFormat)index;
		}

		internal static bool IsKnownFormat(string name) { return Array.IndexOf(FORMAT_NAMES, (name ?? string.Empty).Trim().ToLowerInvariant()) >= 0; }
		internal static string Name(GeneratedOutputFormat format) { return FORMAT_NAMES[(int)format]; }
		internal static string Name(GeneratedEntryKind kind) { return KIND_NAMES[(int)kind]; }

		internal static bool TryParseKind(string name, out GeneratedEntryKind kind)
		{
			int index = Array.IndexOf(KIND_NAMES, name);
			kind = index < 0 ? GeneratedEntryKind.Flat : (GeneratedEntryKind)index;
			return index >= 0;
		}

		internal static string Name(LightBakeSurface surface) { return SURFACE_NAMES[(int)surface]; }

		internal static bool TryParseSurface(string name, out LightBakeSurface surface)
		{
			int index = Array.IndexOf(SURFACE_NAMES, name);
			surface = index < 0 ? LightBakeSurface.Floor : (LightBakeSurface)index;
			return index >= 0;
		}
	}

	// One of the 8 quarter-turn and mirror transforms of a square image, as R = Q^Rotation * MX^Mirror:
	// first mirror the texel x axis, then turn by Rotation quarter turns. Any rotation and mirror pair reduces to one.
	internal struct FlatOrientation : IEquatable<FlatOrientation>
	{
		internal readonly int Rotation; // 0..3 quarter turns
		internal readonly bool Mirror;

		private FlatOrientation(int rotation, bool mirror)
		{
			Rotation = ((rotation % 4) + 4) % 4;
			Mirror = mirror;
		}

		internal static readonly FlatOrientation Identity = new FlatOrientation(0, false);

		// Mirroring y is mirroring x then turning half way; mirroring both is the half turn
		internal static FlatOrientation From(int quarterturns, bool mirrorx, bool mirrory)
		{
			int rotation = quarterturns + (mirrory ? 2 : 0);
			return new FlatOrientation(rotation, mirrorx != mirrory);
		}

		internal static FlatOrientation Parse(int rotation, bool mirror) { return new FlatOrientation(rotation, mirror); }

		// The 2x2 integer matrix [xx xy; yx yy] acting on (u, v), with Q = [0 -1; 1 0] and MX = [-1 0; 0 1]
		internal void Matrix(out int xx, out int xy, out int yx, out int yy)
		{
			xx = Mirror ? -1 : 1; xy = 0; yx = 0; yy = 1;
			for(int i = 0; i < Rotation; i++)
			{
				int nxx = -yx, nxy = -yy, nyx = xx, nyy = xy;
				xx = nxx; xy = nxy; yx = nyx; yy = nyy;
			}
		}

		internal int Index { get { return Rotation + (Mirror ? 4 : 0); } }

		public bool Equals(FlatOrientation other) { return Rotation == other.Rotation && Mirror == other.Mirror; }
		public override bool Equals(object obj) { return obj is FlatOrientation && Equals((FlatOrientation)obj); }
		public override int GetHashCode() { return Index; }
		public override string ToString() { return "r" + Rotation + (Mirror ? "m" : ""); }
	}

	// How an entry was made from its source, reduced so equal results compare equal
	internal sealed class GeneratedRecipe : IEquatable<GeneratedRecipe>
	{
		internal readonly string SourceName;
		internal readonly GeneratedEntryKind SourceKind;
		internal readonly FlatOrientation Orientation;
		internal readonly int OffsetX;
		internal readonly int OffsetY;
		internal readonly GeneratedOutputFormat Format;

		private GeneratedRecipe(string sourcename, GeneratedEntryKind sourcekind, FlatOrientation orientation, int offsetx, int offsety, GeneratedOutputFormat format)
		{
			if(string.IsNullOrEmpty(sourcename)) throw new ArgumentException("A recipe needs a source name.");
			SourceName = sourcename.ToUpperInvariant();
			SourceKind = sourcekind;
			Orientation = orientation;
			OffsetX = offsetx;
			OffsetY = offsety;
			Format = format;
		}

		// A flat copy: offsets are taken modulo the source size, since a 64-periodic tile shifted by 64 is itself
		internal static GeneratedRecipe ForFlat(string sourcename, GeneratedEntryKind sourcekind, FlatOrientation orientation, int offsetx, int offsety, int width, int height, GeneratedOutputFormat format)
		{
			if(width < 1 || height < 1) throw new ArgumentException("The source size must be positive.");
			return new GeneratedRecipe(sourcename, sourcekind, orientation, Mod(offsetx, width), Mod(offsety, height), format);
		}

		// As stored: already canonical when written by this class
		internal static GeneratedRecipe Stored(string sourcename, GeneratedEntryKind sourcekind, FlatOrientation orientation, int offsetx, int offsety, GeneratedOutputFormat format)
		{
			return new GeneratedRecipe(sourcename, sourcekind, orientation, offsetx, offsety, format);
		}

		internal static int Mod(int value, int n) { return ((value % n) + n) % n; }

		internal string Key
		{
			get
			{
				return SourceName + "|" + GeneratedFormats.Name(SourceKind) + "|" + Orientation + "|" + OffsetX.ToString(CultureInfo.InvariantCulture)
					+ "," + OffsetY.ToString(CultureInfo.InvariantCulture) + "|" + GeneratedFormats.Name(Format);
			}
		}

		public bool Equals(GeneratedRecipe other) { return other != null && Key == other.Key; }
		public override bool Equals(object obj) { return Equals(obj as GeneratedRecipe); }
		public override int GetHashCode() { return StringComparer.Ordinal.GetHashCode(Key); }
		public override string ToString() { return Key; }
	}

	// A map that uses an entry: the map file and the map's lump name inside it
	internal struct GeneratedUser : IEquatable<GeneratedUser>
	{
		internal readonly string File;
		internal readonly string Map;

		internal GeneratedUser(string file, string map)
		{
			File = file ?? string.Empty;
			Map = (map ?? string.Empty).ToUpperInvariant();
		}

		public bool Equals(GeneratedUser other) { return string.Equals(File, other.File, StringComparison.Ordinal) && Map == other.Map; }
		public override bool Equals(object obj) { return obj is GeneratedUser && Equals((GeneratedUser)obj); }
		public override int GetHashCode() { return StringComparer.Ordinal.GetHashCode(File) ^ Map.GetHashCode(); }
	}

	// One surface a light bake retextured on one map: found again by geometry, restored from what it had before
	internal sealed class LightBakeRecord
	{
		internal GeneratedUser User;
		internal LightBakeSurface Surface;
		internal string Geometry = string.Empty;
		internal string Mapping = string.Empty;
		// The map's light source hash at the bake; empty means untracked (older build)
		internal string Sources = string.Empty;
		// The bake's UDMF fields and flags as they were; a field in Absent wasn't set
		internal readonly SortedDictionary<string, object> Fields = new SortedDictionary<string, object>(StringComparer.Ordinal);
		internal readonly SortedSet<string> Absent = new SortedSet<string>(StringComparer.Ordinal);
		internal readonly SortedDictionary<string, bool> Flags = new SortedDictionary<string, bool>(StringComparer.Ordinal);
		// A Doom- or Hexen-format bake that raised the surface's sector: its level before and after; -1 when not raised
		internal int SectorLevel = -1, RaisedLevel = -1;

		internal LightBakeRecord CopyFor(GeneratedUser user)
		{
			LightBakeRecord copy = new LightBakeRecord { User = user, Surface = Surface, Geometry = Geometry, Mapping = Mapping, Sources = Sources,
				SectorLevel = SectorLevel, RaisedLevel = RaisedLevel };
			foreach(var f in Fields) copy.Fields.Add(f.Key, f.Value);
			foreach(string a in Absent) copy.Absent.Add(a);
			foreach(var f in Flags) copy.Flags.Add(f.Key, f.Value);
			return copy;
		}
	}

	// An entry's records, with a lookup by user, surface and geometry built on first use and kept in step after.
	// A record's User, Surface and Geometry must not change while it is in the collection.
	internal sealed class LightBakeRecords : System.Collections.ObjectModel.Collection<LightBakeRecord>
	{
		private struct Key : IEquatable<Key>
		{
			private readonly GeneratedUser user;
			private readonly LightBakeSurface surface;
			private readonly string geometry;

			internal Key(GeneratedUser user, LightBakeSurface surface, string geometry)
			{
				this.user = user;
				this.surface = surface;
				this.geometry = geometry ?? string.Empty;
			}

			internal Key(LightBakeRecord r) : this(r.User, r.Surface, r.Geometry) { }

			public bool Equals(Key other) { return user.Equals(other.user) && surface == other.surface && string.Equals(geometry, other.geometry, StringComparison.Ordinal); }
			public override bool Equals(object obj) { return obj is Key && Equals((Key)obj); }
			public override int GetHashCode() { return user.GetHashCode() ^ ((int)surface * 397) ^ StringComparer.Ordinal.GetHashCode(geometry); }
		}

		// The last record of a key and how many records share it
		private sealed class Slot
		{
			internal LightBakeRecord Last;
			internal int Count;
		}

		private Dictionary<Key, Slot> index;

		// The last record of user's surface with this geometry, as a backwards scan would find it
		internal LightBakeRecord Find(GeneratedUser user, LightBakeSurface surface, string geometry)
		{
			Slot slot;
			return Index().TryGetValue(new Key(user, surface, geometry), out slot) ? slot.Last : null;
		}

		// For each record in turn, drops every record of its user, surface and geometry, then appends it; one pass in all
		internal void ReplaceAll(IEnumerable<LightBakeRecord> records)
		{
			List<LightBakeRecord> added = records.ToList();
			if(added.Any(r => r == null)) throw new ArgumentNullException("records");
			Dictionary<Key, int> last = new Dictionary<Key, int>();
			for(int i = 0; i < added.Count; i++) last[new Key(added[i])] = i;
			List<LightBakeRecord> kept = Items.Where(r => !last.ContainsKey(new Key(r))).ToList();
			for(int i = 0; i < added.Count; i++) if(last[new Key(added[i])] == i) kept.Add(added[i]);
			Reset(kept);
		}

		// Drops every record in drop, by reference, in one pass; returns how many went
		internal int RemoveAll(ICollection<LightBakeRecord> drop)
		{
			if(drop.Count == 0) return 0;
			List<LightBakeRecord> kept = Items.Where(r => !drop.Contains(r)).ToList();
			int removed = Count - kept.Count;
			if(removed > 0) Reset(kept);
			return removed;
		}

		private void Reset(List<LightBakeRecord> records)
		{
			Items.Clear();
			foreach(LightBakeRecord r in records) Items.Add(r);
			index = null;
		}

		private Dictionary<Key, Slot> Index()
		{
			if(index != null) return index;
			index = new Dictionary<Key, Slot>();
			foreach(LightBakeRecord r in this) Note(r);
			return index;
		}

		private void Note(LightBakeRecord r)
		{
			Slot slot;
			Key key = new Key(r);
			if(!index.TryGetValue(key, out slot)) index.Add(key, slot = new Slot());
			slot.Last = r;
			slot.Count++;
		}

		protected override void InsertItem(int i, LightBakeRecord item)
		{
			if(item == null) throw new ArgumentNullException("item");
			base.InsertItem(i, item);
			if(index == null) return;
			if(i == Count - 1) Note(item);
			else index = null;
		}

		// Removing a key's last record while another shares the key leaves no cheap way to its new last: rebuild later
		protected override void RemoveItem(int i)
		{
			LightBakeRecord item = this[i];
			base.RemoveItem(i);
			if(index == null) return;
			Slot slot;
			Key key = new Key(item);
			if(!index.TryGetValue(key, out slot) || (slot.Last == item && slot.Count > 1)) index = null;
			else if(--slot.Count == 0) index.Remove(key);
		}

		protected override void SetItem(int i, LightBakeRecord item)
		{
			if(item == null) throw new ArgumentNullException("item");
			base.SetItem(i, item);
			index = null;
		}

		protected override void ClearItems()
		{
			base.ClearItems();
			index = null;
		}
	}

	// What a light-baked composite was made from. The dedup key is base, base kind and patch hash.
	internal sealed class GeneratedLight
	{
		internal string Base = string.Empty;
		internal GeneratedEntryKind BaseKind;
		internal string BaseHash = string.Empty;
		internal string Patch = string.Empty;
		internal string PatchHash = string.Empty;
		internal string Bake = string.Empty;
		internal string Curve = string.Empty;
		// The base's GLDEFS HardwareShader, carried onto the light-baked texture; empty when none
		internal string Shader = string.Empty;
		internal LightBakeShaderSpace ShaderSpace;
		internal float ShaderSpeed = 1;
		internal readonly LightBakeRecords Records = new LightBakeRecords();

		internal bool Matches(string basename, GeneratedEntryKind basekind, string patchhash)
		{
			return string.Equals(Base, basename, StringComparison.OrdinalIgnoreCase) && BaseKind == basekind && PatchHash == patchhash;
		}
	}

	internal sealed class GeneratedEntry
	{
		internal string Name;
		internal GeneratedEntryKind Kind;
		internal GeneratedRecipe Recipe;
		// ZDoom definitions are virtual; classic definitions describe a same-named physical lump.
		private string definition;
		internal string[] LayerNames { get; private set; }
		// Distinct name-and-kind pairs; the dependency walk follows each with its own lookup
		internal Tuple<string, TextureLayerKind>[] LayerUses { get; private set; }
		internal bool HasGraphicLayer { get { return LayerUses != null && LayerUses.Any(u => u.Item2 == TextureLayerKind.Graphic); } }
		internal TextureNamespace CompositeNamespace { get; private set; }
		internal int CompositeWidth { get; private set; }
		internal int CompositeHeight { get; private set; }
		internal bool IsClassicComposite { get { return Definition != null && Recipe.Format != GeneratedOutputFormat.ZDoom; } }
		internal bool IsClassicWall { get { return IsClassicComposite && CompositeNamespace != TextureNamespace.FLAT; } }
		internal string Definition
		{
			get { return definition; }
			set
			{
				CompositeTexture texture;
				try { texture = CompositeTexture.Parse(value); }
				catch(InvalidDataException e) { throw new FormatException("Invalid composite definition: " + e.Message, e); }
				if(!string.Equals(texture.Name, Name, StringComparison.OrdinalIgnoreCase) || texture.SkippedKeywords.Count > 0 || !texture.HasPortableScales || texture.Width <= 0 || texture.Height <= 0)
					throw new FormatException("Expected one supported composite definition named " + Name + ".");
				LayerNames = texture.Layers.Select(l => l.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
				LayerUses = texture.Layers.GroupBy(l => Tuple.Create(l.Name.ToUpperInvariant(), l.Kind)).Select(g => Tuple.Create(g.First().Name, g.Key.Item2)).ToArray();
				CompositeNamespace = texture.Namespace;
				CompositeWidth = texture.Width;
				CompositeHeight = texture.Height;
				definition = value;
			}
		}
		internal string PaletteHash = string.Empty;
		internal string SourceHash = string.Empty;
		// Only on a ZDoom composite made by Bake Light into Textures
		internal GeneratedLight Light;
		// The base flat's TERRAIN mapping on a light-baked or aligned ZDoom flat; empty when none. Stored in the
		// light block for a light entry, at entry level (version 7) for an aligned flat.
		internal string Terrain = string.Empty;
		internal readonly List<GeneratedUser> Users = new List<GeneratedUser>();

		internal bool AddUser(GeneratedUser user)
		{
			if(Users.Contains(user)) return false;
			Users.Add(user);
			return true;
		}
	}

	internal sealed class ClassicTableCopy
	{
		internal readonly string Origin, SourceHash, CopyHash;

		internal ClassicTableCopy(string origin, string sourceHash, string copyHash)
		{
			Origin = origin;
			SourceHash = sourceHash;
			CopyHash = copyHash;
		}
	}

	// The pack's UDBGEN lump, in UDB's configuration syntax: which lumps UDB owns and how each was made
	internal sealed class GeneratedManifest
	{
		#region ================== Constants

		internal const string LUMP_NAME = "UDBGEN";
		internal const int VERSION = 9;
		internal const int LIGHT_VERSION = 4;
		internal const int SHADER_VERSION = 5;
		internal const int TERRAIN_VERSION = 6;
		// Terrain at entry level, on an aligned flat
		internal const int FLAT_TERRAIN_VERSION = 7;
		// A composite definition with a TEXTURES Graphic layer
		internal const int GRAPHIC_VERSION = 8;
		// A light record holding the sector level a Doom- or Hexen-format bake raised
		internal const int SECTOR_LEVEL_VERSION = 9;
		internal const string TEXTURES = "TEXTURES";
		internal const string GLDEFS = "GLDEFS";
		internal const string TERRAIN = "TERRAIN";

		#endregion

		#region ================== Properties

		internal int Version { get; private set; }
		internal bool IsKnownVersion { get { return Version >= 1 && Version <= VERSION; } }
		internal readonly List<GeneratedEntry> Entries = new List<GeneratedEntry>();
		internal readonly Dictionary<string, ClassicTableCopy> ClassicTables = new Dictionary<string, ClassicTableCopy>(StringComparer.Ordinal);
		// Names given up by removed entries, never handed to another recipe
		internal readonly SortedSet<string> Retired = new SortedSet<string>(StringComparer.Ordinal);

		#endregion

		#region ================== Constructor

		internal GeneratedManifest() { Version = 1; }

		#endregion

		#region ================== Methods

		internal GeneratedEntry Find(string name)
		{
			return Entries.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
		}

		// Light patches name their base as the recipe source, which an aligned flat's recipe could equal
		internal GeneratedEntry FindByRecipe(GeneratedRecipe recipe)
		{
			return Entries.FirstOrDefault(e => e.Kind != GeneratedEntryKind.LightPatch && recipe.Equals(e.Recipe));
		}

		internal GeneratedEntry FindLight(string basename, GeneratedEntryKind basekind, string patchhash)
		{
			return Entries.FirstOrDefault(e => e.Light != null && e.Light.Matches(basename, basekind, patchhash));
		}

		private bool HasLight { get { return Entries.Any(e => e.Light != null || e.Kind == GeneratedEntryKind.LightPatch); } }
		private IEnumerable<GeneratedEntry> ShaderEntries { get { return Entries.Where(e => e.Light != null && e.Light.Shader.Length > 0); } }
		internal IEnumerable<GeneratedEntry> TerrainEntries { get { return Entries.Where(e => e.Terrain.Length > 0); } }

		// Lumps written from the manifest itself on every write, never by a caller
		internal static bool IsDerivedLumpName(string name) { return name == TEXTURES || name == GLDEFS || name == TERRAIN; }

		// Derive shared ownership from the recipes so removing the last definition also releases the lump.
		internal IEnumerable<string> SharedLumps
		{
			get
			{
				if(Entries.Any(e => e.Definition != null && !e.IsClassicComposite)) yield return TEXTURES;
				if(ShaderEntries.Any()) yield return GLDEFS;
				if(TerrainEntries.Any()) yield return TERRAIN;
				foreach(string name in ClassicComposite.TableNames) if(ClassicTables.ContainsKey(name)) yield return name;
			}
		}

		internal IEnumerable<string> OwnedLumps
		{
			get { return Entries.Where(e => e.Definition == null || e.IsClassicComposite).Select(e => e.Name).Concat(SharedLumps); }
		}

		// Each shared lump the manifest derives, with its bytes
		internal IEnumerable<KeyValuePair<string, byte[]>> DerivedLumps
		{
			get
			{
				foreach(string name in SharedLumps)
				{
					if(name == TEXTURES) yield return new KeyValuePair<string, byte[]>(name, TexturesData());
					else if(name == GLDEFS) yield return new KeyValuePair<string, byte[]>(name, GldefsData());
					else if(name == TERRAIN) yield return new KeyValuePair<string, byte[]>(name, TerrainData());
				}
			}
		}

		// One HardwareShader block per light-baked texture that carries its base's shader, by name
		internal byte[] GldefsData()
		{
			StringBuilder text = new StringBuilder();
			foreach(GeneratedEntry e in ShaderEntries.OrderBy(e => e.Name, StringComparer.Ordinal))
			{
				text.Append("HardwareShader ").Append(e.CompositeNamespace == TextureNamespace.FLAT ? "flat " : "texture ").Append(e.Name)
					.Append(" { Shader \"").Append(e.Light.Shader).Append('"');
				if(e.Light.ShaderSpeed != 1) text.Append(" Speed ").Append(e.Light.ShaderSpeed.ToString("R", CultureInfo.InvariantCulture));
				text.Append(" }\n");
			}
			return Encoding.UTF8.GetBytes(text.ToString());
		}

		// One floor line per generated flat that carries its base's terrain, by name
		internal byte[] TerrainData()
		{
			StringBuilder text = new StringBuilder("// Generated by Ultimate Doom Builder\n");
			foreach(GeneratedEntry e in TerrainEntries.OrderBy(e => e.Name, StringComparer.Ordinal))
				text.Append("floor ").Append(e.Name).Append(" \"").Append(e.Terrain).Append("\"\n");
			return Encoding.UTF8.GetBytes(text.ToString());
		}

		internal byte[] TexturesData()
		{
			// Dependencies must precede textures that use them, including after edits to an older entry.
			var composites = Entries.Where(e => e.Definition != null && !e.IsClassicComposite).ToList();
			var users = composites.ToDictionary(e => e.Name, e => new List<GeneratedEntry>(), StringComparer.OrdinalIgnoreCase);
			var pending = new Dictionary<GeneratedEntry, int>();
			var ready = new Queue<GeneratedEntry>();
			foreach(var entry in composites)
			{
				int count = 0;
				foreach(string layer in entry.LayerNames)
					if(users.TryGetValue(layer, out var list)) { list.Add(entry); count++; }
				pending.Add(entry, count);
				if(count == 0) ready.Enqueue(entry);
			}
			var ordered = new List<string>();
			while(ready.Count > 0)
			{
				var entry = ready.Dequeue();
				ordered.Add(entry.Definition);
				foreach(var user in users[entry.Name]) if(--pending[user] == 0) ready.Enqueue(user);
			}
			if(ordered.Count != composites.Count) throw new FormatException("Composite layers form a circular reference.");
			return Encoding.UTF8.GetBytes(string.Join("\n", ordered));
		}

		// Throws FormatException when the text isn't a manifest. An unknown version parses its version only.
		internal static GeneratedManifest Parse(string text)
		{
			// Configuration's typed reads cast, so a wrongly typed or oversized value is a damaged manifest too
			try { return ParseUnchecked(text); }
			catch(Exception e) when(e is InvalidCastException || e is OverflowException) { throw new FormatException("A setting in the " + LUMP_NAME + " lump has the wrong type.", e); }
		}

		private static GeneratedManifest ParseUnchecked(string text)
		{
			Configuration cfg = new Configuration(false);
			if(!cfg.InputConfiguration(text ?? string.Empty, false) || cfg.ErrorResult)
				throw new FormatException("The " + LUMP_NAME + " lump doesn't parse: " + cfg.ErrorDescription + " (line " + cfg.ErrorLine + ")");
			int version = cfg.ReadSetting("version", 0);
			if(version < 1) throw new FormatException("The " + LUMP_NAME + " lump has no version.");

			GeneratedManifest manifest = new GeneratedManifest { Version = version };
			if(!manifest.IsKnownVersion) return manifest;

			foreach(string name in cfg.ReadSetting("retired", string.Empty).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
				manifest.Retired.Add(name.ToUpperInvariant());

			IDictionary entries = cfg.ReadSetting("entries", new ListDictionary());
			foreach(DictionaryEntry item in InOrder(entries, "entry"))
			{
				IDictionary fields = item.Value as IDictionary;
				if(fields == null) throw new FormatException("Manifest entry " + item.Key + " is not a structure.");
				GeneratedEntry entry = ParseEntry(item.Key.ToString(), fields, version);
				if(manifest.Find(entry.Name) != null) throw new FormatException("Manifest entry " + entry.Name + " appears twice.");
				manifest.Entries.Add(entry);
			}
			foreach(DictionaryEntry item in cfg.ReadSetting("classictables", new ListDictionary()))
			{
				string name = item.Key.ToString().ToUpperInvariant();
				var fields = item.Value as IDictionary;
				if(version < 3 || !ClassicComposite.TableNames.Contains(name) || fields == null || manifest.ClassicTables.ContainsKey(name))
					throw new FormatException("Invalid classic texture table metadata.");
				var copy = new ClassicTableCopy(Text(fields, "origin"), Text(fields, "sourcehash"), Text(fields, "copyhash"));
				if(copy.Origin.Length == 0 || !IsHash(copy.SourceHash) || !IsHash(copy.CopyHash))
					throw new FormatException("Invalid source or hash for " + name + ".");
				manifest.ClassicTables.Add(name, copy);
			}
			foreach(GeneratedEntry entry in manifest.Entries.Where(e => e.Light != null))
			{
				GeneratedEntry patch = manifest.Find(entry.Light.Patch);
				if(patch == null || patch.Kind != GeneratedEntryKind.LightPatch)
					throw new FormatException("Light-baked texture " + entry.Name + " has no light patch entry " + entry.Light.Patch + ".");
				// Remove Unused keeps a generated base alive through the patch's recipe
				if(!string.Equals(patch.Recipe.SourceName, entry.Light.Base, StringComparison.OrdinalIgnoreCase) || patch.Recipe.SourceKind != entry.Light.BaseKind)
					throw new FormatException("Light patch " + patch.Name + " doesn't name the base of " + entry.Name + ".");
				if(manifest.Entries.Any(e => e != entry && e.Light != null && string.Equals(e.Light.Patch, entry.Light.Patch, StringComparison.OrdinalIgnoreCase)))
					throw new FormatException("Light patch " + patch.Name + " belongs to more than one texture.");
			}
			if(manifest.HasLight && manifest.Entries.Any(e => e.IsClassicComposite))
				throw new FormatException("Light-baked textures and classic composites can't share a pack.");
			bool hasWalls = manifest.Entries.Any(e => e.IsClassicWall);
			if(hasWalls ? !manifest.ClassicTables.ContainsKey(ClassicComposite.PNAMES) || !manifest.ClassicTables.ContainsKey(ClassicComposite.TEXTURE1)
				: manifest.ClassicTables.Count != 0) throw new FormatException("Classic wall composites and their copied tables must be stored together.");
			var sharedNames = manifest.SharedLumps.ToList();
			string shared = string.Join(" ", sharedNames);
			if(cfg.ReadSetting("ownedlumps", string.Empty) != shared || (shared.Length > 0 && (version < 2 || sharedNames.Any(n => manifest.Find(n) != null))))
				throw new FormatException("The shared lump list does not match the manifest entries.");
			return manifest;
		}

		// The parse is unsorted (a sorted one is quadratic per block), so order comes from the key numbers ToText writes
		private static IEnumerable<DictionaryEntry> InOrder(IDictionary block, string prefix)
		{
			return block.Cast<DictionaryEntry>().Select(e => new { Entry = e, Key = e.Key.ToString(), Number = KeyNumber(e.Key.ToString(), prefix) })
				.OrderBy(e => e.Number == null ? 1 : 0).ThenBy(e => e.Number == null ? 0 : e.Number.Length)
				.ThenBy(e => e.Number ?? string.Empty, StringComparer.Ordinal).ThenBy(e => e.Key, StringComparer.Ordinal).Select(e => e.Entry);
		}

		// The digits after the prefix without leading zeros, or null when the key isn't <prefix><ASCII digits>
		private static string KeyNumber(string key, string prefix)
		{
			if(key.Length <= prefix.Length || !key.StartsWith(prefix, StringComparison.Ordinal)) return null;
			for(int i = prefix.Length; i < key.Length; i++) if(key[i] < '0' || key[i] > '9') return null;
			return key.Substring(prefix.Length).TrimStart('0');
		}

		private static bool IsGeometryHash(string value) { return value.Length == 16 && IsHex(value); }
		private static bool IsHex(string value) { return value.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')); }

		private static bool IsHash(string value) { return value.Length == 64 && IsHex(value); }

		// Markers and the manifest's own lump can never be entries: dropping one would break the pack
		internal static bool IsReservedName(string name)
		{
			return name == LUMP_NAME || name.EndsWith("_START", StringComparison.Ordinal) || name.EndsWith("_END", StringComparison.Ordinal);
		}

		private static GeneratedEntry ParseEntry(string key, IDictionary fields, int version)
		{
			string name = Text(fields, "name").ToUpperInvariant();
			if(!GeneratedPack.IsValidName(name) || IsReservedName(name)) throw new FormatException("Manifest entry " + key + " has no valid name.");
			GeneratedEntryKind kind, sourcekind;
			if(!GeneratedFormats.TryParseKind(Text(fields, "kind"), out kind)) throw new FormatException("Manifest entry " + name + " has an unknown kind.");
			if(!GeneratedFormats.TryParseKind(Text(fields, "sourcekind"), out sourcekind)) throw new FormatException("Manifest entry " + name + " has an unknown source kind.");
			string source = Text(fields, "source");
			if(source.Length == 0) throw new FormatException("Manifest entry " + name + " has no source.");

			GeneratedEntry entry = new GeneratedEntry
			{
				Name = name,
				Kind = kind,
				Recipe = GeneratedRecipe.Stored(source, sourcekind, FlatOrientation.Parse(Int(fields, "rotation"), Bool(fields, "mirror")),
					Int(fields, "offsetx"), Int(fields, "offsety"), GeneratedFormats.ParseFormat(Text(fields, "format"))),
				PaletteHash = Text(fields, "palette"),
				SourceHash = Text(fields, "sourcehash"),
			};
			if(fields.Contains("definition"))
			{
				if(kind != GeneratedEntryKind.Composite || (entry.Recipe.Format != GeneratedOutputFormat.ZDoom && version < 3))
					throw new FormatException("Manifest entry " + name + " has an invalid composite definition.");
				entry.Definition = fields["definition"] as string;
				string refusal = ClassicComposite.OutputRefusal(CompositeTexture.Parse(entry.Definition), entry.Recipe.Format, null);
				if(refusal != null) throw new FormatException(refusal);
				if(version < GRAPHIC_VERSION && entry.HasGraphicLayer)
					throw new FormatException("Manifest entry " + name + " has a Graphic layer, which needs version " + GRAPHIC_VERSION + ".");
			}
			if(kind == GeneratedEntryKind.LightPatch && (version < LIGHT_VERSION || entry.Recipe.Format != GeneratedOutputFormat.ZDoom))
				throw new FormatException("Manifest entry " + name + " is a light patch, which needs version " + LIGHT_VERSION + " and ZDoom output.");
			if(fields.Contains("light"))
			{
				IDictionary light = fields["light"] as IDictionary;
				if(version < LIGHT_VERSION || light == null || kind != GeneratedEntryKind.Composite || entry.Definition == null || entry.Recipe.Format != GeneratedOutputFormat.ZDoom)
					throw new FormatException("Manifest entry " + name + " has an invalid light block.");
				entry.Light = ParseLight(name, light, version);
				entry.Terrain = ParseLightTerrain(name, entry.Light, light, version);
				if(!entry.LayerNames.Contains(entry.Light.Patch, StringComparer.OrdinalIgnoreCase))
					throw new FormatException("Light-baked texture " + name + " doesn't draw its light patch.");
			}
			if(fields.Contains("terrain"))
			{
				// An older build refuses the version instead of dropping the key and keeping a mismatched TERRAIN
				string terrain = Text(fields, "terrain");
				if(version < FLAT_TERRAIN_VERSION || entry.Light != null || GeneratedTerrain.Base(entry) == null || !IsValidTerrain(terrain))
					throw new FormatException("Manifest entry " + name + " has an invalid terrain" + (version < FLAT_TERRAIN_VERSION ? ", which needs version " + FLAT_TERRAIN_VERSION : "") + ".");
				entry.Terrain = terrain;
			}

			IDictionary users = fields["users"] as IDictionary;
			if(users != null)
			{
				foreach(DictionaryEntry user in InOrder(users, "user"))
				{
					IDictionary userfields = user.Value as IDictionary;
					if(userfields != null) entry.AddUser(new GeneratedUser(Text(userfields, "file"), Text(userfields, "map")));
				}
			}
			return entry;
		}

		private static GeneratedLight ParseLight(string name, IDictionary fields, int version)
		{
			GeneratedLight light = new GeneratedLight
			{
				Base = Text(fields, "base"), BaseHash = Text(fields, "basehash"), Patch = Text(fields, "patch").ToUpperInvariant(),
				PatchHash = Text(fields, "patchhash"), Bake = Text(fields, "bake"), Curve = Text(fields, "curve"),
			};
			GeneratedEntryKind basekind;
			if(light.Base.Length == 0 || !GeneratedFormats.TryParseKind(Text(fields, "basekind"), out basekind)
				|| (basekind != GeneratedEntryKind.Flat && basekind != GeneratedEntryKind.Texture)
				|| !GeneratedPack.IsValidName(light.Patch) || !IsHash(light.BaseHash) || !IsHash(light.PatchHash))
				throw new FormatException("Light-baked texture " + name + " has an invalid base or patch.");
			light.BaseKind = basekind;
			ParseShader(name, light, fields, version);
			IDictionary records = fields["records"] as IDictionary;
			if(records == null) return light;
			foreach(DictionaryEntry item in InOrder(records, "record"))
			{
				IDictionary r = item.Value as IDictionary;
				LightBakeSurface surface;
				if(r == null || !GeneratedFormats.TryParseSurface(Text(r, "surface"), out surface) || Text(r, "file").Length == 0 || !IsGeometryHash(Text(r, "geometry"))
					|| (Text(r, "sources").Length > 0 && !IsGeometryHash(Text(r, "sources"))))
					throw new FormatException("Light-baked texture " + name + " has an invalid surface record.");
				LightBakeRecord record = new LightBakeRecord
				{
					User = new GeneratedUser(Text(r, "file"), Text(r, "map")), Surface = surface,
					Geometry = Text(r, "geometry"), Mapping = Text(r, "mapping"), Sources = Text(r, "sources"),
				};
				if(r["fields"] is IDictionary)
					foreach(DictionaryEntry field in (IDictionary)r["fields"]) record.Fields.Add(field.Key.ToString(), DecodeValue(name, field.Value as string));
				if(r["flags"] is IDictionary)
					foreach(DictionaryEntry flag in (IDictionary)r["flags"])
					{
						if(!(flag.Value is bool)) throw new FormatException("Light-baked texture " + name + " has a flag that isn't true or false.");
						record.Flags.Add(flag.Key.ToString(), (bool)flag.Value);
					}
				foreach(string field in Text(r, "absent").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
					if(record.Fields.ContainsKey(field) || !record.Absent.Add(field)) throw new FormatException("Light-baked texture " + name + " lists field " + field + " twice.");
				if(r.Contains("sectorlevel") || r.Contains("raisedlevel"))
				{
					if(version < SECTOR_LEVEL_VERSION || !(r["sectorlevel"] is int) || !(r["raisedlevel"] is int) || (int)r["sectorlevel"] < 0 || (int)r["sectorlevel"] > 255
						|| (int)r["raisedlevel"] < 0 || (int)r["raisedlevel"] > 255)
						throw new FormatException("Light-baked texture " + name + " has an invalid sector level"
							+ (version < SECTOR_LEVEL_VERSION ? ", which needs version " + SECTOR_LEVEL_VERSION : "") + ".");
					record.SectorLevel = (int)r["sectorlevel"];
					record.RaisedLevel = (int)r["raisedlevel"];
				}
				light.Records.Add(record);
			}
			return light;
		}

		// A light entry keeps its terrain inside its light block, so light-only packs stay readable by older builds
		private static string ParseLightTerrain(string name, GeneratedLight light, IDictionary fields, int version)
		{
			if(!fields.Contains("terrain")) return string.Empty;
			string terrain = Text(fields, "terrain");
			if(version < TERRAIN_VERSION || light.BaseKind != GeneratedEntryKind.Flat || !IsValidTerrain(terrain))
				throw new FormatException("Light-baked texture " + name + " has an invalid terrain" + (version < TERRAIN_VERSION ? ", which needs version " + TERRAIN_VERSION : "") + ".");
			return terrain;
		}

		// A terrain name is a quoted TERRAIN string: no quotes, line breaks or backslashes (the engine reads \" as a quote)
		internal static bool IsValidTerrain(string terrain)
		{
			return !string.IsNullOrEmpty(terrain) && terrain.IndexOfAny(new[] { '"', '\n', '\r', '\\' }) < 0;
		}

		// A shader path is a GLDEFS string: no quotes or line breaks. Speed is a finite number, written as text.
		private static void ParseShader(string name, GeneratedLight light, IDictionary fields, int version)
		{
			if(!fields.Contains("shader") && !fields.Contains("shaderspace") && !fields.Contains("shaderspeed")) return;
			LightBakeShaderSpace space;
			float speed = 1;
			string speedtext = Text(fields, "shaderspeed");
			light.Shader = Text(fields, "shader");
			if(version < SHADER_VERSION || light.Shader.Length == 0 || light.Shader.IndexOfAny(new[] { '"', '\n', '\r' }) >= 0
				|| !LightBakeShaders.TryParse(Text(fields, "shaderspace"), out space)
				|| (speedtext.Length > 0 && (!float.TryParse(speedtext, NumberStyles.Float, CultureInfo.InvariantCulture, out speed) || float.IsNaN(speed) || float.IsInfinity(speed))))
				throw new FormatException("Light-baked texture " + name + " has an invalid shader" + (version < SHADER_VERSION ? ", which needs version " + SHADER_VERSION : "") + ".");
			light.ShaderSpace = space;
			light.ShaderSpeed = speed;
		}

		// UDMF values keep their type and full precision: Configuration floats are single precision
		private static object DecodeValue(string entry, string text)
		{
			int colon = text == null ? -1 : text.IndexOf(':');
			string type = colon < 0 ? string.Empty : text.Substring(0, colon), value = colon < 0 ? string.Empty : text.Substring(colon + 1);
			int i; double d; bool b;
			switch(type)
			{
				case "int": if(int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out i)) return i; break;
				case "float": if(double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && !double.IsNaN(d) && !double.IsInfinity(d)) return d; break;
				case "bool": if(bool.TryParse(value, out b)) return b; break;
				case "string": return value;
			}
			throw new FormatException("Light-baked texture " + entry + " has an unreadable field value \"" + text + "\".");
		}

		internal static string EncodeValue(object value)
		{
			if(value is int) return "int:" + ((int)value).ToString(CultureInfo.InvariantCulture);
			if(value is double || value is float) return "float:" + Convert.ToDouble(value, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture);
			if(value is bool) return (bool)value ? "bool:true" : "bool:false";
			if(value is string) return "string:" + value;
			throw new ArgumentException("A UDMF field value must be an int, float, bool or string.");
		}

		private static ListDictionary LightFields(GeneratedLight light, string terrain)
		{
			ListDictionary fields = new ListDictionary
			{
				{ "base", light.Base }, { "basekind", GeneratedFormats.Name(light.BaseKind) }, { "basehash", light.BaseHash },
				{ "patch", light.Patch }, { "patchhash", light.PatchHash }, { "bake", light.Bake ?? string.Empty }, { "curve", light.Curve ?? string.Empty },
			};
			if(!string.IsNullOrEmpty(light.Shader))
			{
				fields.Add("shader", light.Shader);
				fields.Add("shaderspace", LightBakeShaders.Name(light.ShaderSpace));
				if(light.ShaderSpeed != 1) fields.Add("shaderspeed", light.ShaderSpeed.ToString("R", CultureInfo.InvariantCulture));
			}
			if(!string.IsNullOrEmpty(terrain)) fields.Add("terrain", terrain);
			if(light.Records.Count == 0) return fields;
			// Ordered like a ListDictionary, without its duplicate scan per Add: one fill can hold thousands of records
			OrderedDictionary records = new OrderedDictionary();
			int counter = 1;
			foreach(LightBakeRecord record in light.Records.OrderBy(r => r.User.File, StringComparer.Ordinal).ThenBy(r => r.User.Map, StringComparer.Ordinal)
				.ThenBy(r => r.Surface).ThenBy(r => r.Geometry, StringComparer.Ordinal).ThenBy(r => r.Mapping, StringComparer.Ordinal))
			{
				ListDictionary r = new ListDictionary
				{
					{ "file", record.User.File }, { "map", record.User.Map }, { "surface", GeneratedFormats.Name(record.Surface) },
					{ "geometry", record.Geometry ?? string.Empty }, { "mapping", record.Mapping ?? string.Empty },
				};
				if(!string.IsNullOrEmpty(record.Sources)) r.Add("sources", record.Sources);
				if(record.Fields.Count > 0)
				{
					ListDictionary values = new ListDictionary();
					foreach(var field in record.Fields) values.Add(field.Key, EncodeValue(field.Value));
					r.Add("fields", values);
				}
				if(record.Absent.Count > 0) r.Add("absent", string.Join(" ", record.Absent));
				if(record.Flags.Count > 0)
				{
					ListDictionary flags = new ListDictionary();
					foreach(var flag in record.Flags) flags.Add(flag.Key, flag.Value);
					r.Add("flags", flags);
				}
				if(record.RaisedLevel >= 0)
				{
					r.Add("sectorlevel", record.SectorLevel);
					r.Add("raisedlevel", record.RaisedLevel);
				}
				records.Add("record" + counter++, r);
			}
			fields.Add("records", records);
			return fields;
		}

		internal string ToText()
		{
			Configuration cfg = new Configuration(true);
			string shared = string.Join(" ", SharedLumps);
			cfg.WriteSetting("version", Entries.Any(e => e.Light != null && e.Light.Records.Any(r => r.RaisedLevel >= 0)) ? SECTOR_LEVEL_VERSION
				: Entries.Any(e => e.Definition != null && e.HasGraphicLayer) ? GRAPHIC_VERSION : TerrainEntries.Any(e => e.Light == null) ? FLAT_TERRAIN_VERSION : TerrainEntries.Any() ? TERRAIN_VERSION : ShaderEntries.Any() ? SHADER_VERSION : HasLight ? LIGHT_VERSION : Entries.Any(e => e.IsClassicComposite) || ClassicTables.Count > 0 ? 3 : shared.Length > 0 ? 2 : 1);
			if(shared.Length > 0) cfg.WriteSetting("ownedlumps", shared);
			if(ClassicTables.Count > 0)
			{
				var tables = new ListDictionary();
				foreach(string name in ClassicComposite.TableNames)
					if(ClassicTables.TryGetValue(name, out var table))
						tables.Add(name.ToLowerInvariant(), new ListDictionary { { "origin", table.Origin }, { "sourcehash", table.SourceHash }, { "copyhash", table.CopyHash } });
				cfg.WriteSetting("classictables", tables);
			}
			if(Retired.Count > 0) cfg.WriteSetting("retired", string.Join(" ", Retired));

			ListDictionary entries = new ListDictionary();
			int counter = 1;
			// Preserve declaration order: a later composite may use an earlier one as a patch.
			foreach(GeneratedEntry entry in Entries.Where(e => e.Definition == null).OrderBy(e => e.Name, StringComparer.Ordinal)
				.Concat(Entries.Where(e => e.Definition != null)))
			{
				ListDictionary fields = new ListDictionary
				{
					{ "name", entry.Name },
					{ "kind", GeneratedFormats.Name(entry.Kind) },
					{ "source", entry.Recipe.SourceName },
					{ "sourcekind", GeneratedFormats.Name(entry.Recipe.SourceKind) },
					{ "rotation", entry.Recipe.Orientation.Rotation },
					{ "mirror", entry.Recipe.Orientation.Mirror },
					{ "offsetx", entry.Recipe.OffsetX },
					{ "offsety", entry.Recipe.OffsetY },
					{ "format", GeneratedFormats.Name(entry.Recipe.Format) },
					{ "palette", entry.PaletteHash ?? string.Empty },
					{ "sourcehash", entry.SourceHash ?? string.Empty },
				};
				if(entry.Definition != null) fields.Add("definition", entry.Definition);
				if(entry.Light != null) fields.Add("light", LightFields(entry.Light, entry.Terrain));
				else if(!string.IsNullOrEmpty(entry.Terrain)) fields.Add("terrain", entry.Terrain);
				if(entry.Users.Count > 0)
				{
					ListDictionary users = new ListDictionary();
					int usercounter = 1;
					foreach(GeneratedUser user in entry.Users.OrderBy(u => u.File, StringComparer.Ordinal).ThenBy(u => u.Map, StringComparer.Ordinal))
						users.Add("user" + usercounter++, new ListDictionary { { "file", user.File }, { "map", user.Map } });
					fields.Add("users", users);
				}
				entries.Add("entry" + counter++, fields);
			}
			if(entries.Count > 0) cfg.WriteSetting("entries", entries);
			return cfg.OutputConfiguration("\n", true);
		}

		internal static string Sha256(byte[] data)
		{
			using(SHA256 sha = SHA256.Create())
			{
				StringBuilder hex = new StringBuilder(64);
				foreach(byte b in sha.ComputeHash(data ?? new byte[0])) hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
				return hex.ToString();
			}
		}

		internal static string PaletteHash(Playpal palette)
		{
			if(palette == null) return string.Empty;
			byte[] rgb = new byte[palette.Length * 3];
			for(int i = 0; i < palette.Length; i++)
			{
				rgb[i * 3] = palette[i].r;
				rgb[i * 3 + 1] = palette[i].g;
				rgb[i * 3 + 2] = palette[i].b;
			}
			return Sha256(rgb);
		}

		private static string Text(IDictionary fields, string key) { return fields.Contains(key) && fields[key] != null ? fields[key].ToString() : string.Empty; }
		private static int Int(IDictionary fields, string key) { return fields[key] is int ? (int)fields[key] : 0; }
		private static bool Bool(IDictionary fields, string key) { return fields[key] is bool && (bool)fields[key]; }

		#endregion
	}
}
