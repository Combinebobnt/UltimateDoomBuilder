using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CodeImp.DoomBuilder.Data;

namespace CodeImp.DoomBuilder.ZDoom
{
	public enum CompositeLayerSource { Automatic, Patch, Wall, Flat }

	public sealed class CompositeLayer
	{
		public string Name { get; set; }
		[Description("Which resource to use if a patch, wall, and flat share this name. Classic output only.")]
		public CompositeLayerSource Source { get; set; }
		public int X { get; set; }
		public int Y { get; set; }
		[Description("Omit this layer from the preview and saved definition.")]
		public bool Hidden { get; set; }
		public bool FlipX { get; set; }
		public bool FlipY { get; set; }
		[Description("Clockwise rotation in degrees: 0, 90, 180 or 270.")]
		public int Rotation { get; set; }
		public float Alpha { get; set; } = 1f;
		public TexturePathRenderStyle RenderStyle { get; set; }
		public TexturePathBlendStyle BlendStyle { get; set; }
		public Color BlendColor { get; set; } = Color.White;
		[Description("Tint strength, from 1 to 254.")]
		public byte TintAmount { get; set; } = 127;

		public override string ToString() { return Name ?? "(unnamed)"; }
	}

	public sealed class CompositeTexture
	{
		private sealed class CompositeNamespaceConverter : EnumConverter
		{
			public CompositeNamespaceConverter() : base(typeof(TextureNamespace)) { }
			public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext context)
			{
				return new StandardValuesCollection(new[] { TextureNamespace.TEXTURE, TextureNamespace.WALLTEXTURE, TextureNamespace.FLAT });
			}
		}

		public string Name { get; set; } = "NEWCOMP";
		public int Width { get; set; } = 64;
		public int Height { get; set; } = 64;
		[TypeConverter(typeof(CompositeNamespaceConverter))]
		public TextureNamespace Namespace { get; set; } = TextureNamespace.TEXTURE;
		[Description("TEXTURES XScale; zero uses the game default.")]
		public float XScale { get; set; }
		[Description("TEXTURES YScale; zero uses the game default.")]
		public float YScale { get; set; }
		public int XOffset { get; set; }
		public int YOffset { get; set; }
		public bool WorldPanning { get; set; }
		public bool Optional { get; set; }
		public bool NullTexture { get; set; }
		[Browsable(false)] public List<CompositeLayer> Layers { get; } = new List<CompositeLayer>();
		[Browsable(false)] public IList<string> SkippedKeywords { get; private set; } = new List<string>().AsReadOnly();

		public string Write()
		{
			return Write(false);
		}

		internal string Write(bool classic)
		{
			if(Width <= 0 || Height <= 0) throw new InvalidOperationException("Width and height must be positive.");
			if(!HasPortableScales) throw new InvalidOperationException("Generated pack scales must fit signed 16.16 fixed point for ZDoom-family ports. Use zero for the default scale.");
			string type;
			switch(Namespace)
			{
				case TextureNamespace.TEXTURE: type = "Texture"; break;
				case TextureNamespace.WALLTEXTURE: type = "WallTexture"; break;
				case TextureNamespace.FLAT: type = "Flat"; break;
				default: throw new InvalidOperationException("Choose the Texture, WallTexture or Flat namespace.");
			}

			var text = new StringBuilder();
			var active = Layers.Where(l => !l.Hidden).ToList();
			if(classic && active.Any(l => l.Source != CompositeLayerSource.Automatic))
				text.Append(LAYER_SOURCES).Append(string.Join(" ", active.Select(l => l.Source.ToString()))).Append('\n');
			text.AppendFormat(CultureInfo.InvariantCulture, "{0}{1} {2}, {3}, {4}\n{{\n", type, Optional ? " Optional" : "", Quote(Name), Width, Height);
			if(XScale != 0f) text.Append("\tXScale ").Append(Number(XScale)).Append('\n');
			if(YScale != 0f) text.Append("\tYScale ").Append(Number(YScale)).Append('\n');
			if(XOffset != 0 || YOffset != 0) text.AppendFormat(CultureInfo.InvariantCulture, "\tOffset {0}, {1}\n", XOffset, YOffset);
			if(WorldPanning) text.Append("\tWorldPanning\n");
			if(NullTexture) text.Append("\tNullTexture\n");
			foreach(CompositeLayer layer in active)
			{
				text.AppendFormat(CultureInfo.InvariantCulture, "\tPatch {0}, {1}, {2}\n", Quote(layer.Name), layer.X, layer.Y);
				if(!layer.FlipX && !layer.FlipY && layer.Rotation == 0 && layer.Alpha == 1f && layer.RenderStyle == TexturePathRenderStyle.COPY && layer.BlendStyle == TexturePathBlendStyle.NONE) continue;
				text.Append("\t{\n");
				if(layer.FlipX) text.Append("\t\tFlipX\n");
				if(layer.FlipY) text.Append("\t\tFlipY\n");
				if(layer.Rotation != 0)
				{
					if(layer.Rotation != 90 && layer.Rotation != 180 && layer.Rotation != 270) throw new InvalidOperationException("Rotation must be 0, 90, 180 or 270.");
					text.AppendFormat(CultureInfo.InvariantCulture, "\t\tRotate {0}\n", layer.Rotation);
				}
				if(layer.Alpha < 0 || layer.Alpha > 1) throw new InvalidOperationException("Alpha must be between 0 and 1.");
				if(layer.Alpha != 1f) text.Append("\t\tAlpha ").Append(Number(layer.Alpha)).Append('\n');
				if(layer.RenderStyle != TexturePathRenderStyle.COPY) text.Append("\t\tStyle ").Append(PatchStructure.RenderStyleName(layer.RenderStyle)).Append('\n');
				if(layer.BlendStyle != TexturePathBlendStyle.NONE)
				{
					// Quoted hex avoids the different numeric Blend comma rules in ZDoom and Zandronum.
					text.AppendFormat(CultureInfo.InvariantCulture, "\t\tBlend \"#{0:X2}{1:X2}{2:X2}\"", layer.BlendColor.R, layer.BlendColor.G, layer.BlendColor.B);
					if(layer.BlendStyle == TexturePathBlendStyle.TINT)
					{
						if(layer.TintAmount == 0 || layer.TintAmount == 255) throw new InvalidOperationException("Tint amount must be between 1 and 254.");
						text.Append(", ").Append(TintNumber(layer.TintAmount));
					}
					text.Append('\n');
				}
				text.Append("\t}\n");
			}
			return text.Append("}\n").ToString();
		}

		private static string Number(float value)
		{
			if(float.IsNaN(value) || float.IsInfinity(value)) throw new InvalidOperationException("A texture property is not a finite number.");
			return value.ToString("R", CultureInfo.InvariantCulture);
		}

		// The shortest decimal the engines read back as this 0-255 amount: they store int(value * 255) from a double
		private static string TintNumber(int amount)
		{
			for(int digits = 3; digits <= 17; digits++)
			{
				string text = (amount / 255.0).ToString("G" + digits, CultureInfo.InvariantCulture);
				if((int)(double.Parse(text, CultureInfo.InvariantCulture) * 255) == amount) return text;
			}
			return ((amount + 0.5) / 255.0).ToString("R", CultureInfo.InvariantCulture);
		}

		internal bool HasPortableScales { get { return FitsFixedScale(XScale) && FitsFixedScale(YScale); } }

		private static bool FitsFixedScale(float scale)
		{
			double units = scale * 65536.0;
			return scale == 0 || (Math.Abs(units) >= 1 && units >= int.MinValue && units <= int.MaxValue);
		}

		private static string Quote(string name)
		{
			if(string.IsNullOrWhiteSpace(name) || name.Any(c => c < 32 || c > 126 || c == '"'))
				throw new InvalidOperationException("Texture and layer names must be printable ASCII without quotes.");
			return "\"" + name.Replace(Path.DirectorySeparatorChar, '/') + "\"";
		}

		private static TextureStructure ReadDefinition(string definition)
		{
			if(string.IsNullOrWhiteSpace(definition)) throw new InvalidDataException("Expected a texture definition.");
			using(var stream = new MemoryStream(Encoding.ASCII.GetBytes(definition)))
			{
				var location = new DataLocation(DataLocation.RESOURCE_DIRECTORY, string.Empty, false, false, false, null);
				return new TexturesParser { ReportSkippedKeywords = true }.ParseDefinition(new TextResourceData(stream, location, "TEXTURES"));
			}
		}

		private const string LAYER_SOURCES = "// UDB layer sources: ";

		public static CompositeTexture Parse(string definition)
		{
			var model = Copy(ReadDefinition(definition));
			if(!definition.StartsWith(LAYER_SOURCES, StringComparison.Ordinal)) return model;
			string[] sources = definition.Substring(LAYER_SOURCES.Length, definition.IndexOf('\n') - LAYER_SOURCES.Length)
				.Split(new[] { ' ', '\r' }, StringSplitOptions.RemoveEmptyEntries);
			if(sources.Length != model.Layers.Count) throw new FormatException("Invalid composite layer sources.");
			for(int i = 0; i < sources.Length; i++)
			{
				if(!Enum.TryParse(sources[i], out CompositeLayerSource source) || !Enum.IsDefined(typeof(CompositeLayerSource), source))
					throw new FormatException("Invalid composite layer source: " + sources[i]);
				model.Layers[i].Source = source;
			}
			return model;
		}

		private static CompositeTexture Copy(TextureStructure source)
		{
			var copy = new CompositeTexture
			{
				Name = source.Name, Namespace = source.TextureNamespace, Width = source.Width, Height = source.Height,
				XScale = source.XScale, YScale = source.YScale, XOffset = source.XOffset, YOffset = source.YOffset,
				WorldPanning = source.WorldPanning, Optional = source.Optional, NullTexture = source.NullTexture,
				SkippedKeywords = source.SkippedKeywords.ToList().AsReadOnly()
			};
			foreach(PatchStructure patch in source.Patches)
			{
				if(patch.Kind != TextureLayerKind.Patch) continue; // Listed in SkippedKeywords
				var layer = new CompositeLayer
				{
					Name = patch.Name.Replace(Path.DirectorySeparatorChar, '/'), X = patch.OffsetX, Y = patch.OffsetY,
					FlipX = patch.FlipX, FlipY = patch.FlipY, Alpha = patch.Alpha, Rotation = patch.Rotation,
					RenderStyle = patch.RenderStyle, BlendStyle = patch.BlendStyle
				};
				if(patch.BlendStyle != TexturePathBlendStyle.NONE)
					layer.BlendColor = Color.FromArgb(patch.BlendColor.r, patch.BlendColor.g, patch.BlendColor.b);
				if(patch.BlendStyle == TexturePathBlendStyle.TINT) layer.TintAmount = patch.BlendColor.a;
				copy.Layers.Add(layer);
			}
			return copy;
		}

		public static CompositeTexture FromImage(ImageData image)
		{
			if(image == null) throw new ArgumentNullException(nameof(image));
			var defined = image as TEXTURESImage;
			if(defined != null)
			{
				// Virtual browser folders need not be unique. Keep the exact defining resource and lump index instead.
				var source = defined.DefinitionSource;
				var reader = source?.Resource;
				if(reader == null) throw new InvalidOperationException("The defining TEXTURES resource is no longer available.");
				using(var stream = reader.LoadFile(source.Filename, source.LumpIndex))
				{
					if(stream == null) throw new InvalidOperationException("Cannot read the defining TEXTURES lump.");
					var parser = new TexturesParser { ReportSkippedKeywords = true };
					if(!parser.Parse(new TextResourceData(reader, stream, source.Filename, source.LumpIndex, false), true)) throw new InvalidDataException(parser.ErrorDescription);
					var match = parser.Textures.Concat(parser.WallTextures).Concat(parser.Flats).Concat(parser.Sprites)
						.FirstOrDefault(t => t.TextureNamespace == defined.TextureNamespace && t.Name == defined.DefinitionName);
					if(match == null) throw new InvalidOperationException("The texture is no longer in its defining lump.");
					return Copy(match);
				}
			}

			var copy = new CompositeTexture
			{
				Name = image.Name, Width = image.Width, Height = image.Height,
				Namespace = image.TextureNamespace == TextureNamespace.WALLTEXTURE || image.TextureNamespace == TextureNamespace.FLAT ? image.TextureNamespace : TextureNamespace.TEXTURE,
				XScale = image.Scale.x == 0 ? 0 : (float)(1 / image.Scale.x), YScale = image.Scale.y == 0 ? 0 : (float)(1 / image.Scale.y),
				WorldPanning = image.WorldPanning, XOffset = image.OffsetX, YOffset = image.OffsetY
			};
			var classic = image as TextureImage;
			if(classic != null)
				foreach(TexturePatch patch in classic.Patches)
					copy.Layers.Add(new CompositeLayer { Name = patch.LumpName, X = patch.X, Y = patch.Y, Source = CompositeLayerSource.Patch });
			else
			{
				if(copy.Width <= 0 || copy.Height <= 0)
					using(var bitmap = image.LocalGetBitmapOrNull(false))
					{
						if(bitmap == null) throw new InvalidOperationException("Unable to read the source image.");
						copy.Width = bitmap.Width;
						copy.Height = bitmap.Height;
					}
				copy.Layers.Add(new CompositeLayer { Name = image.Name,
					Source = image.TextureNamespace == TextureNamespace.FLAT ? CompositeLayerSource.Flat : CompositeLayerSource.Wall });
			}
			return copy;
		}

		// Validate the proposed definition, not the previously loaded image that preview can still resolve.
		// packPatches: patch lumps the same pack write adds, resolved by the pack itself
		internal static string DependencyRefusal(GeneratedManifest manifest, string name, string packPath, ICollection<string> packPatches = null)
		{
			var data = General.Map.Data;
			var config = General.Map.Config;
			bool zandronum = string.Equals(config.MaterialEngineName, "zandronum", StringComparison.OrdinalIgnoreCase)
				|| string.Equals(config.EngineName, "zandronum", StringComparison.OrdinalIgnoreCase) || config.ZandronumTextureBlend;
			string mapPath = MaterialEditing.FullPath(General.Map.FilePathName);
			packPath = MaterialEditing.FullPath(packPath);
			var readers = data.Containers.Reverse().ToList();
			var generated = manifest.Entries.Where(e => e.Definition != null).ToDictionary(e => e.Name, StringComparer.OrdinalIgnoreCase);
			var shortPatches = new Dictionary<string, DataReader>(StringComparer.OrdinalIgnoreCase);
			var longPatches = new Dictionary<string, DataReader>(StringComparer.OrdinalIgnoreCase);
			var externalImages = new HashSet<ImageData>();
			var internalNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var externalNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var root = generated[name];
			internalNames.Add(root.Name);

			string Check(string layer, bool crossedResource, bool patchOnly, int depth)
			{
				if(depth > 128) return "Cannot verify the layer chain through " + layer + ": it is too deeply nested.";
				string key = layer.Replace('/', Path.DirectorySeparatorChar).ToUpperInvariant();
				if(!patchOnly && key == "TNT1A0") return null; // Empty patch in TEXTURESImage.
				if(!crossedResource && packPatches != null && packPatches.Contains(key)) return null;
				bool longName = !patchOnly && Path.GetFileNameWithoutExtension(key) != key;
				var patches = longName ? longPatches : shortPatches;
				if(!patches.TryGetValue(key, out var patchReader))
				{
					string location = string.Empty;
					foreach(var reader in readers)
						using(var stream = reader.GetPatchData(key, longName, ref location))
							if(stream != null) { patchReader = reader; break; }
					patches.Add(key, patchReader);
				}

				// A physical patch ends the chain, even if a TEXTURES definition has the same name.
				var image = patchReader == null && !patchOnly && config.MixTexturesFlats ? data.GetTextureImage(key) : null;
				var defined = image as TEXTURESImage;
				var owner = patchReader ?? defined?.DefinitionSource?.Resource ?? image?.AnimationSource;
				string ownerPath = MaterialEditing.FullPath(owner?.Location.location);
				if(zandronum && MaterialEditing.SamePath(mapPath, ownerPath))
					return "Layer " + layer + " resolves to the map WAD, which Zandronum loads after the generated pack. Move the layer to a separate resource loaded before the pack.";
				if(patchReader != null) return null;

				GeneratedEntry entry;
				if(!patchOnly && generated.TryGetValue(defined != null && MaterialEditing.SamePath(packPath, ownerPath) ? defined.DefinitionName : layer, out entry))
				{
					if(image != null && !(image is UnknownImage) && !MaterialEditing.SamePath(packPath, ownerPath))
						return "Layer " + layer + " is both a generated definition and a texture in a separate resource. Choose an unambiguous layer.";
					if(crossedResource && entry == root)
						return "Saving " + name + " would create a circular layer reference through a separate resource back to " + name + ".";
					if(crossedResource && zandronum)
						return "A separate resource needs generated layer " + layer + " before Zandronum loads the pack. Move that layer to an earlier resource.";
					// GeneratedManifest handles all-pack cycles and ordering. Only follow these edges to find external dependencies.
					if(!(crossedResource ? externalNames : internalNames).Add(entry.Name)) return null;
					foreach(string child in entry.LayerNames)
					{
						string refusal = Check(child, crossedResource, false, depth + 1);
						if(refusal != null) return refusal;
					}
					return null;
				}
				if(image == null || image is UnknownImage || (zandronum && owner == null))
					return "Cannot verify the resource supplying layer " + layer + ". Use a separate resource loaded before the generated pack.";
				if(!externalImages.Add(image)) return null;
				if(defined != null)
				{
					var copy = FromImage(defined);
					if(copy.SkippedKeywords.Count != 0)
						return "Cannot verify all dependencies of external texture " + layer + " (unsupported: " + string.Join(", ", copy.SkippedKeywords) + "). Use its patches directly.";
					foreach(var child in copy.Layers)
					{
						string refusal = Check(child.Name, true, false, depth + 1);
						if(refusal != null) return refusal;
					}
				}
				else if(zandronum && image is TextureImage classic)
					foreach(var child in classic.Patches)
					{
						string refusal = Check(child.LumpName, true, true, depth + 1);
						if(refusal != null) return refusal;
					}
				return null;
			}

			try
			{
				foreach(string layer in root.LayerNames)
				{
					string refusal = Check(layer, false, false, 1);
					if(refusal != null) return refusal;
				}
				return null;
			}
			catch(Exception e) when(e is IOException || e is InvalidOperationException || e is InvalidDataException || e is ArgumentException)
			{
				return "Cannot verify the layers of " + name + " before saving: " + e.Message;
			}
		}

		// The bitmap is independent of the image cache and is owned by the caller.
		public Bitmap CreatePreview()
		{
			return CreatePreview(false);
		}

		internal Bitmap CreatePreview(bool flatten)
		{
			return CreatePreview(flatten, false);
		}

		// strict: any layer load message fails the render, even an Optional layer's warning
		internal Bitmap CreatePreview(bool flatten, bool strict)
		{
			if((long)Width * Height > 16777216) throw new InvalidOperationException("Preview is limited to 16 megapixels.");
			var definition = ReadDefinition(Write());
			if(definition.Patches.Count == 0) return new Bitmap(Width, Height);
			using(var image = definition.MakeImage())
			{
				if(flatten) image.FlatteningSources = Layers.Where(l => !l.Hidden).Select(l => l.Source).ToArray();
				if(!strict) return image.LocalGetBitmapOrNull(false, true) ?? throw new InvalidOperationException("Unable to render the composite. Check that the layer images exist.");
				return image.LocalGetBitmapStrict(out string error) ?? throw new InvalidOperationException(error);
			}
		}
	}
}
