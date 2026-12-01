using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CodeImp.DoomBuilder.Data
{
	internal enum MaterialSourceKind { Gldefs, Shader }

	// One GLDEFS or shader file: a reader's file (a WAD lump by index), or a virtual file not yet saved anywhere
	internal struct MaterialSourceId : IEquatable<MaterialSourceId>
	{
		internal const string VirtualLocation = "(unsaved)";

		internal readonly string Location;
		internal readonly string Path;
		internal readonly int LumpIndex;

		internal MaterialSourceId(string location, string path, int lumpindex)
		{
			Location = location ?? string.Empty;
			Path = path ?? string.Empty;
			LumpIndex = lumpindex;
		}

		internal static MaterialSourceId Virtual(string path) { return new MaterialSourceId(VirtualLocation, path, -1); }
		internal static MaterialSourceId Of(TextResourceData data) { return new MaterialSourceId(data.SourceLocation.location, data.Filename, data.LumpIndex); }

		internal bool IsVirtual { get { return Location == VirtualLocation; } }

		public bool Equals(MaterialSourceId other)
		{
			return LumpIndex == other.LumpIndex && string.Equals(Location, other.Location, StringComparison.Ordinal)
				&& string.Equals(Path, other.Path, StringComparison.OrdinalIgnoreCase);
		}

		public override bool Equals(object obj) { return obj is MaterialSourceId && Equals((MaterialSourceId)obj); }

		public override int GetHashCode()
		{
			return (Location ?? string.Empty).GetHashCode() ^ StringComparer.OrdinalIgnoreCase.GetHashCode(Path ?? string.Empty) ^ LumpIndex;
		}

		public override string ToString()
		{
			return System.IO.Path.Combine(Location, Path) + (LumpIndex != -1 ? ":" + LumpIndex : string.Empty);
		}
	}

	// Where a parsed material block came from
	internal sealed class MaterialSource
	{
		internal MaterialSourceId Id;
		internal int Line;
		internal bool SetsShader;
	}

	internal sealed class MaterialOverlay
	{
		internal readonly MaterialSourceId Id;
		internal readonly MaterialSourceKind Kind;
		// The editor's text, and the last version that parsed or compiled (null until one has)
		internal string Current { get; private set; }
		internal string LastGood { get; private set; }
		internal int Changes { get; private set; }

		internal MaterialOverlay(MaterialSourceId id, MaterialSourceKind kind)
		{
			Id = id;
			Kind = kind;
		}

		internal void SetCurrent(string text)
		{
			if(Current == text) return;
			Current = text;
			Changes++;
		}

		internal void PromoteCurrent() { LastGood = Current; }
	}

	// Unsaved material edits; outlives each DataManager, and no lookup outside GLDEFS and shaders sees it
	internal sealed class MaterialOverlayStore
	{
		private readonly Dictionary<MaterialSourceId, MaterialOverlay> overlays = new Dictionary<MaterialSourceId, MaterialOverlay>();

		internal int Count { get { return overlays.Count; } }
		internal IEnumerable<MaterialOverlay> Overlays { get { return overlays.Values; } }

		internal MaterialOverlay Get(MaterialSourceId id)
		{
			MaterialOverlay overlay;
			return overlays.TryGetValue(id, out overlay) ? overlay : null;
		}

		internal MaterialOverlay GetOrAdd(MaterialSourceId id, MaterialSourceKind kind)
		{
			MaterialOverlay overlay = Get(id);
			if(overlay == null) overlays[id] = overlay = new MaterialOverlay(id, kind);
			return overlay;
		}

		internal bool Remove(MaterialSourceId id) { return overlays.Remove(id); }

		internal bool TryGetLastGood(MaterialSourceId id, out string text)
		{
			MaterialOverlay overlay = Get(id);
			text = overlay != null ? overlay.LastGood : null;
			return text != null;
		}

		// Virtual GLDEFS files with a good version, in a stable order
		internal IEnumerable<MaterialOverlay> VirtualGldefs
		{
			get
			{
				return overlays.Values.Where(overlay => overlay.Id.IsVirtual && overlay.Kind == MaterialSourceKind.Gldefs && overlay.LastGood != null)
					.OrderBy(overlay => overlay.Id.Path, StringComparer.OrdinalIgnoreCase);
			}
		}

		internal static Stream ToStream(string text) { return new MemoryStream(new UTF8Encoding(false).GetBytes(text)); }

		internal static TextResourceData VirtualData(MaterialOverlay overlay)
		{
			var location = new DataLocation { type = DataLocation.RESOURCE_DIRECTORY, location = MaterialSourceId.VirtualLocation };
			return new TextResourceData(ToStream(overlay.LastGood), location, overlay.Id.Path);
		}

		// The data itself, or its LastGood text in its place; disposes the replaced stream
		internal TextResourceData Substitute(TextResourceData data)
		{
			string text;
			if(data == null || data.Stream == null || data.Source == null || !TryGetLastGood(MaterialSourceId.Of(data), out text)) return data;
			data.Stream.Dispose();
			return new TextResourceData(data.Source, ToStream(text), data.Filename, data.LumpIndex, data.Trackable);
		}
	}
}
