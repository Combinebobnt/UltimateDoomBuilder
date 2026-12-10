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

	internal enum GeneratedEntryKind { Flat, Patch, Texture, Composite }

	internal static class GeneratedFormats
	{
		private static readonly string[] FORMAT_NAMES = { "vanilla", "boom", "zdoom" };
		private static readonly string[] KIND_NAMES = { "flat", "patch", "texture", "composite" };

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

	internal sealed class GeneratedEntry
	{
		internal string Name;
		internal GeneratedEntryKind Kind;
		internal GeneratedRecipe Recipe;
		// ZDoom definitions are virtual; classic definitions describe a same-named physical lump.
		private string definition;
		internal string[] LayerNames { get; private set; }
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
				CompositeNamespace = texture.Namespace;
				CompositeWidth = texture.Width;
				CompositeHeight = texture.Height;
				definition = value;
			}
		}
		internal string PaletteHash = string.Empty;
		internal string SourceHash = string.Empty;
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
		internal const int VERSION = 3;
		internal const string TEXTURES = "TEXTURES";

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

		internal GeneratedEntry FindByRecipe(GeneratedRecipe recipe)
		{
			return Entries.FirstOrDefault(e => recipe.Equals(e.Recipe));
		}

		// Derive shared ownership from the recipes so removing the last definition also releases the lump.
		internal IEnumerable<string> SharedLumps
		{
			get
			{
				if(Entries.Any(e => e.Definition != null && !e.IsClassicComposite)) yield return TEXTURES;
				foreach(string name in ClassicComposite.TableNames) if(ClassicTables.ContainsKey(name)) yield return name;
			}
		}

		internal IEnumerable<string> OwnedLumps
		{
			get { return Entries.Where(e => e.Definition == null || e.IsClassicComposite).Select(e => e.Name).Concat(SharedLumps); }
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
			Configuration cfg = new Configuration(true);
			if(!cfg.InputConfiguration(text ?? string.Empty, true) || cfg.ErrorResult)
				throw new FormatException("The " + LUMP_NAME + " lump doesn't parse: " + cfg.ErrorDescription + " (line " + cfg.ErrorLine + ")");
			int version = cfg.ReadSetting("version", 0);
			if(version < 1) throw new FormatException("The " + LUMP_NAME + " lump has no version.");

			GeneratedManifest manifest = new GeneratedManifest { Version = version };
			if(!manifest.IsKnownVersion) return manifest;

			foreach(string name in cfg.ReadSetting("retired", string.Empty).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
				manifest.Retired.Add(name.ToUpperInvariant());

			IDictionary entries = cfg.ReadSetting("entries", new ListDictionary());
			foreach(DictionaryEntry item in entries)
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
			bool hasWalls = manifest.Entries.Any(e => e.IsClassicWall);
			if(hasWalls ? !manifest.ClassicTables.ContainsKey(ClassicComposite.PNAMES) || !manifest.ClassicTables.ContainsKey(ClassicComposite.TEXTURE1)
				: manifest.ClassicTables.Count != 0) throw new FormatException("Classic wall composites and their copied tables must be stored together.");
			var sharedNames = manifest.SharedLumps.ToList();
			string shared = string.Join(" ", sharedNames);
			if(cfg.ReadSetting("ownedlumps", string.Empty) != shared || (shared.Length > 0 && (version < 2 || sharedNames.Any(n => manifest.Find(n) != null))))
				throw new FormatException("The shared lump list does not match the manifest entries.");
			return manifest;
		}

		private static bool IsHash(string value) { return value.Length == 64 && value.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')); }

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
			}

			IDictionary users = fields["users"] as IDictionary;
			if(users != null)
			{
				foreach(DictionaryEntry user in users)
				{
					IDictionary userfields = user.Value as IDictionary;
					if(userfields != null) entry.AddUser(new GeneratedUser(Text(userfields, "file"), Text(userfields, "map")));
				}
			}
			return entry;
		}

		internal string ToText()
		{
			Configuration cfg = new Configuration(true);
			string shared = string.Join(" ", SharedLumps);
			cfg.WriteSetting("version", Entries.Any(e => e.IsClassicComposite) || ClassicTables.Count > 0 ? 3 : shared.Length > 0 ? 2 : 1);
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
