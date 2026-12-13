using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.ZDoom;

namespace CodeImp.DoomBuilder.Data
{
	// A surface showing a generated name: its kind, geometry hash and, when asked for, its mapping
	internal struct LightBakeShown
	{
		internal readonly LightBakeSurface Surface;
		internal readonly string Geometry;
		internal readonly string Mapping;
		internal LightBakeShown(LightBakeSurface surface, string geometry, string mapping = null) { Surface = surface; Geometry = geometry; Mapping = mapping; }
	}

	// What a light-baked texture writes to the pack: its TEXTURES definition and light patch lump
	internal static class LightBakeComposite
	{
		// The base tiled over the destination, then the light patch modulating it; the surface keeps its own mapping
		internal static string Definition(string name, LightBakeBase basetex, bool flat, int width, int height, string patch)
		{
			if(basetex == null || basetex.Width < 1 || basetex.Height < 1 || width % basetex.Width != 0 || height % basetex.Height != 0)
				throw new ArgumentException("The destination must hold a whole number of base tiles.");
			CompositeTexture texture = new CompositeTexture
			{
				Name = name, Width = width, Height = height, WorldPanning = basetex.WorldPanning,
				Namespace = flat ? TextureNamespace.FLAT : TextureNamespace.TEXTURE,
			};
			for(int y = 0; y < height; y += basetex.Height)
				for(int x = 0; x < width; x += basetex.Width)
					texture.Layers.Add(new CompositeLayer { Name = basetex.Name, X = x, Y = y });
			texture.Layers.Add(new CompositeLayer { Name = patch, RenderStyle = TexturePathRenderStyle.MODULATE });
			return texture.Write();
		}

		// An opaque RGB PNG; Modulate reads only colour
		internal static byte[] PatchPng(int[] argb, int width, int height)
		{
			CheckPixels(argb, width, height);
			using(Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb))
			{
				BitmapData data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
				try
				{
					byte[] row = new byte[data.Stride];
					for(int y = 0; y < height; y++)
					{
						for(int x = 0; x < width; x++)
						{
							int c = argb[y * width + x];
							row[x * 3] = (byte)c;
							row[x * 3 + 1] = (byte)(c >> 8);
							row[x * 3 + 2] = (byte)(c >> 16);
						}
						Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
					}
				}
				finally { bitmap.UnlockBits(data); }
				return PngLumpWriter.Write(bitmap);
			}
		}

		// SHA-256 over the size and the ARGB pixels, little endian
		internal static string PixelHash(int[] argb, int width, int height)
		{
			CheckPixels(argb, width, height);
			byte[] bytes = new byte[8 + argb.Length * 4];
			BitConverter.GetBytes(width).CopyTo(bytes, 0);
			BitConverter.GetBytes(height).CopyTo(bytes, 4);
			Buffer.BlockCopy(argb, 0, bytes, 8, argb.Length * 4);
			if(!BitConverter.IsLittleEndian)
				for(int i = 0; i < bytes.Length; i += 4) Array.Reverse(bytes, i, 4);
			return GeneratedManifest.Sha256(bytes);
		}

		private static void CheckPixels(int[] argb, int width, int height)
		{
			if(argb == null || width < 1 || height < 1 || argb.Length != (long)width * height) throw new ArgumentException("The pixels don't match the size.");
		}
	}

	// Geometry hashes find a baked surface again after indexes renumber. Mapping is kept apart, in the record.
	internal static class LightBakeGeometry
	{
		internal static string Plane(Sector s, bool ceiling)
		{
			IEnumerable<string> segments = s.Sidedefs.Select(Segment).OrderBy(x => x, StringComparer.Ordinal);
			return Hash((ceiling ? "ceiling|" + s.CeilHeight : "floor|" + s.FloorHeight) + "|" + string.Join(";", segments));
		}

		// Only the heights that bound the part, as the planner's wall spans use them
		internal static string Wall(Sidedef sd, LightBakeSurface part, string skyflat)
		{
			Sector front = sd.Sector, back = sd.Other != null ? sd.Other.Sector : null;
			StringBuilder text = new StringBuilder(GeneratedFormats.Name(part)).Append('|').Append(Segment(sd));
			text.Append('|').Append(front.FloorHeight).Append(',').Append(front.CeilHeight);
			if(back != null && part == LightBakeSurface.Upper)
				text.Append("|bc").Append(back.CeilHeight).Append(front.CeilTexture == skyflat && back.CeilTexture == skyflat ? "|sky" : "");
			else if(back != null && part == LightBakeSurface.Lower)
				text.Append("|bf").Append(back.FloorHeight);
			else if(back != null)
				text.Append("|b").Append(back.FloorHeight).Append(',').Append(back.CeilHeight);
			return Hash(text.ToString());
		}

		// Every surface showing one of names, by name. With rules, each also carries its mapping.
		internal static Dictionary<string, List<LightBakeShown>> Shown(MapSet map, ICollection<string> names, string skyflat, LightBakeMapRules rules = null)
		{
			Dictionary<string, List<LightBakeShown>> result = new Dictionary<string, List<LightBakeShown>>(StringComparer.OrdinalIgnoreCase);
			HashSet<string> wanted = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
			Action<string, Func<LightBakeShown>> add = (name, shown) =>
			{
				if(string.IsNullOrEmpty(name) || !wanted.Contains(name)) return;
				List<LightBakeShown> list;
				if(!result.TryGetValue(name, out list)) result.Add(name, list = new List<LightBakeShown>());
				list.Add(shown());
			};
			foreach(Sector s in map.Sectors)
			{
				add(s.FloorTexture, () => new LightBakeShown(LightBakeSurface.Floor, Plane(s, false), rules != null ? LightBakeFields.PlaneMapping(s, false) : null));
				add(s.CeilTexture, () => new LightBakeShown(LightBakeSurface.Ceiling, Plane(s, true), rules != null ? LightBakeFields.PlaneMapping(s, true) : null));
			}
			Func<Sidedef, LightBakeSurface, LightBakeShown> wall = (sd, part) =>
				new LightBakeShown(part, Wall(sd, part, skyflat), rules != null ? LightBakeFields.WallMapping(sd, part, rules) : null);
			foreach(Sidedef sd in map.Sidedefs)
			{
				add(sd.HighTexture, () => wall(sd, LightBakeSurface.Upper));
				add(sd.MiddleTexture, () => wall(sd, LightBakeSurface.Middle));
				add(sd.LowTexture, () => wall(sd, LightBakeSurface.Lower));
			}
			return result;
		}

		// The sidedef's edge in its own direction, so the two sides of a line differ
		private static string Segment(Sidedef sd)
		{
			Vertex a = sd.IsFront ? sd.Line.Start : sd.Line.End, b = sd.IsFront ? sd.Line.End : sd.Line.Start;
			return Number(a.Position.x) + "," + Number(a.Position.y) + ">" + Number(b.Position.x) + "," + Number(b.Position.y);
		}

		private static string Number(double value) { return value.ToString("R", CultureInfo.InvariantCulture); }

		internal static string Hash(string text) { return GeneratedManifest.Sha256(Encoding.UTF8.GetBytes(text)).Substring(0, 16); }
	}

	// What the base resolver learns about one texture or flat
	internal sealed class LightBakeBaseFacts
	{
		internal bool Found, Animated, Glows, Brightmap, WorldPanning;
		internal double ScaleX = 1, ScaleY = 1;
		internal int Width, Height;
		// The image as UDB draws it; null when it doesn't load
		internal int[] Pixels;
		// What a TEXTURES "Patch <name>" draws in UDB; null when nothing or something unreadable
		internal int[] LayerPixels;
		internal int LayerWidth, LayerHeight;
		// The HardwareShader path the engine runs on it, null when none; its saved text, null when unreadable
		internal string Shader, ShaderSource;
		internal float ShaderSpeed = 1;
		// The TERRAIN floor mapping a light-baked copy carries; empty when none
		internal string Terrain = string.Empty;
	}

	internal static class LightBakeBases
	{
		internal const string Missing = "missing texture", Animated = "animated", Scaled = "scaled texture", Glowing = "glowing texture",
			Brightmapped = "brightmapped texture", Unreadable = "unreadable texture", Translucent = "translucent texture",
			AmbiguousPatch = "patch name resolves to another image", ShaderNotFound = "shader not found";

		// Null with a refusal when the image can't be the composite's tiled patch
		internal static LightBakeBase Check(string name, LightBakeBaseFacts f, out string refusal)
		{
			refusal = !f.Found ? Missing : f.Animated ? Animated : f.ScaleX != 1 || f.ScaleY != 1 ? Scaled : f.Glows ? Glowing
				: f.Brightmap ? Brightmapped : f.Shader != null && f.ShaderSource == null ? ShaderNotFound
				: f.Pixels == null || f.Width < 1 || f.Height < 1 || f.Pixels.Length != f.Width * f.Height ? Unreadable
				: f.Pixels.Any(p => (p >> 24 & 0xff) != 0xff) ? Translucent
				: f.LayerPixels == null || f.LayerWidth != f.Width || f.LayerHeight != f.Height || !f.LayerPixels.SequenceEqual(f.Pixels) ? AmbiguousPatch
				: null;
			if(refusal != null) return null;
			LightBakeShaderSpace space = f.Shader != null ? LightBakeShaders.Classify(f.ShaderSource) : LightBakeShaderSpace.None;
			return new LightBakeBase(name, f.Width, f.Height, LightBakeComposite.PixelHash(f.Pixels, f.Width, f.Height), f.WorldPanning, f.Shader, space, f.ShaderSpeed, f.Terrain);
		}

		// The terrain a light-baked copy of basename carries: the last TERRAIN floor mapping of a flat base, else empty.
		// Both the bake and Generated Textures' staleness ask this, so they never disagree.
		internal static string TerrainFor(Func<string, string> floorterrain, string basename, GeneratedEntryKind basekind)
		{
			if(basekind != GeneratedEntryKind.Flat || floorterrain == null) return string.Empty;
			string terrain = floorterrain(basename);
			if(string.IsNullOrEmpty(terrain)) return string.Empty;
			if(GeneratedManifest.IsValidTerrain(terrain)) return terrain;
			General.WriteLogLine("Light bake: TERRAIN maps " + basename + " to a terrain name with a quote, backslash or line break; not carried.");
			return string.Empty;
		}

		// Whether an entry storing stored should take current. With no mod's floor mappings loaded (the mod left out),
		// a missing mapping proves nothing, so a stored terrain is kept.
		internal static bool TerrainChanges(string current, string stored, bool terrainloaded)
		{
			return !string.Equals(current, stored, StringComparison.Ordinal) && (current.Length > 0 || terrainloaded);
		}

		// Why no terrain can be carried, or null: the derived lump would collide with a texture or a lump of that name
		internal static string TerrainBlock(GeneratedPack pack, GeneratedManifest manifest)
		{
			if(manifest.Find(GeneratedManifest.TERRAIN) != null) return "the pack has a texture named TERRAIN; rename it to carry terrain";
			if(pack != null && pack.HasUnownedLump(GeneratedManifest.TERRAIN)) return "the pack has a TERRAIN lump UDB doesn't own; move it to another resource to carry terrain";
			return null;
		}

		// Each light-baked texture's base, by its LB name
		internal static Dictionary<string, string> BaseNames(GeneratedManifest manifest)
		{
			Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			if(manifest == null) return names;
			foreach(GeneratedEntry e in manifest.Entries)
				if(e.Light != null) names[e.Name] = e.Light.Base;
			return names;
		}

		internal static string BaseName(IDictionary<string, string> basenames, string name)
		{
			string result;
			return basenames != null && name != null && basenames.TryGetValue(name, out result) ? result : name;
		}

		// The first light-baked name ("LB" and six base-36 digits) on the map that basenames lacks; null when none
		internal static string UnknownLightName(MapSet set, IDictionary<string, string> basenames)
		{
			Func<string, bool> unknown = n => n != null && n.Length == 8 && n.StartsWith(GeneratedPack.LIGHT_TEXTURE_PREFIX, StringComparison.OrdinalIgnoreCase)
				&& n.Skip(2).All(char.IsLetterOrDigit) && (basenames == null || !basenames.ContainsKey(n));
			foreach(Sidedef sd in set.Sidedefs)
				foreach(string n in new[] { sd.HighTexture, sd.MiddleTexture, sd.LowTexture })
					if(unknown(n)) return n;
			foreach(Sector s in set.Sectors)
			{
				if(unknown(s.FloorTexture)) return s.FloorTexture;
				if(unknown(s.CeilTexture)) return s.CeilTexture;
			}
			return null;
		}

		// Puts the base back on every light-baked surface of a copy, so a bake sees the original textures; returns the count
		internal static int SubstituteBaseNames(MapSet set, IDictionary<string, string> basenames)
		{
			if(basenames == null || basenames.Count == 0) return 0;
			int count = 0;
			string b;
			foreach(Sidedef sd in set.Sidedefs)
			{
				if(basenames.TryGetValue(sd.HighTexture, out b)) { sd.SetTextureHigh(b); count++; }
				if(basenames.TryGetValue(sd.MiddleTexture, out b)) { sd.SetTextureMid(b); count++; }
				if(basenames.TryGetValue(sd.LowTexture, out b)) { sd.SetTextureLow(b); count++; }
			}
			foreach(Sector s in set.Sectors)
			{
				if(basenames.TryGetValue(s.FloorTexture, out b)) { s.SetFloorTexture(b); count++; }
				if(basenames.TryGetValue(s.CeilTexture, out b)) { s.SetCeilTexture(b); count++; }
			}
			return count;
		}

		// The resolver over loaded resources; answers are cached for one bake
		internal static LightBakeBaseResolver FromData(DataManager data, bool mixtexturesflats)
		{
			Dictionary<string, KeyValuePair<LightBakeBase, string>> cache = new Dictionary<string, KeyValuePair<LightBakeBase, string>>(StringComparer.OrdinalIgnoreCase);
			return (string name, bool flat, out string refusal) =>
			{
				string key = (flat ? "F|" : "T|") + name;
				KeyValuePair<LightBakeBase, string> answer;
				if(!cache.TryGetValue(key, out answer))
				{
					LightBakeBase result = Check(name, Facts(data, name, flat, mixtexturesflats), out refusal);
					cache.Add(key, answer = new KeyValuePair<LightBakeBase, string>(result, refusal));
				}
				refusal = answer.Value;
				return answer.Key;
			};
		}

		private static LightBakeBaseFacts Facts(DataManager data, string name, bool flat, bool mixtexturesflats)
		{
			LightBakeBaseFacts f = new LightBakeBaseFacts();
			f.Terrain = TerrainFor(data.FloorTerrain, name, flat ? GeneratedEntryKind.Flat : GeneratedEntryKind.Texture);
			ImageData image = flat ? data.GetFlatImage(name) : data.GetTextureImage(name);
			if(image == null || image is UnknownImage || image == data.UnknownImage || image == data.WhiteTexture) return f;
			f.Found = true;
			// A flat's scale is set only when it loads, and a resource reload unloads it. Callers are on the UI thread.
			if(!image.IsImageLoaded) image.LoadImageNow();
			f.Animated = data.IsAnimated(image);
			f.ScaleX = image.Scale.x;
			f.ScaleY = image.Scale.y;
			f.WorldPanning = image.WorldPanning;
			f.Glows = data.GlowingFlats != null && data.GlowingFlats.ContainsKey(image.LongName);
			GZBuilder.Data.GldefsMaterial material = data.GetMaterialDefinition(image);
			f.Brightmap = material != null && material.Brightmap != null;
			// Zandronum runs only HardwareShader blocks and drops a warped texture's shader; an unsaved block runs nowhere
			if(material != null && material.HardwareShader != null && material.HardwareShaderSource != null
				&& !material.HardwareShaderSource.Id.IsVirtual && data.GetWarp(image) == null)
			{
				f.Shader = material.HardwareShader;
				f.ShaderSpeed = material.HardwareShaderSpeed;
				f.ShaderSource = SavedText(data, f.Shader);
			}
			using(Bitmap bitmap = image.LocalGetBitmapOrNull(false))
			{
				if(bitmap == null) return f;
				f.Width = bitmap.Width;
				f.Height = bitmap.Height;
				f.Pixels = AlignedFlatBaker.ToArgb(bitmap);
			}
			using(Bitmap layer = LayerBitmap(data, name, mixtexturesflats))
			{
				if(layer == null) return f;
				f.LayerWidth = layer.Width;
				f.LayerHeight = layer.Height;
				f.LayerPixels = AlignedFlatBaker.ToArgb(layer);
			}
			return f;
		}

		// The file as saved, not a live-edit overlay, since the engine runs the file
		private static string SavedText(DataManager data, string path)
		{
			TextResourceData text = data.GetTextResourceData(path);
			if(text == null || text.Stream == null) return null;
			using(StreamReader reader = new StreamReader(text.Stream)) return reader.ReadToEnd();
		}

		// As TEXTURESImage draws an automatic layer: a patch lump first, else the texture by that name
		private static Bitmap LayerBitmap(DataManager data, string name, bool mixtexturesflats)
		{
			string location = string.Empty;
			using(Stream stream = data.GetPatchData(name, Path.GetFileNameWithoutExtension(name) != name, ref location))
			{
				if(stream != null)
				{
					byte[] bytes;
					lock(stream)
					{
						stream.Seek(0, SeekOrigin.Begin);
						bytes = new byte[stream.Length];
						int read = 0;
						while(read < bytes.Length) { int n = stream.Read(bytes, read, bytes.Length - read); if(n <= 0) break; read += n; }
					}
					using(MemoryStream mem = new MemoryStream(bytes))
					{
						Bitmap patch = ImageDataFormat.TryLoadImage(mem, ImageDataFormat.DOOMPICTURE, data.Palette);
						if(patch == null && mixtexturesflats)
						{
							mem.Seek(0, SeekOrigin.Begin);
							patch = ImageDataFormat.TryLoadImage(mem, ImageDataFormat.DOOMFLAT, data.Palette);
						}
						return patch;
					}
				}
			}
			if(!mixtexturesflats) return null;
			ImageData texture = data.GetTextureImage(name);
			return texture == null || texture is UnknownImage ? null : texture.LocalGetBitmapOrNull(false);
		}
	}
}
