
#region ================== Copyright (c) 2007 Pascal vd Heiden

/*
 * Copyright (c) 2007 Pascal vd Heiden, www.codeimp.com
 * This program is released under GNU General Public License
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 */

#endregion

#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using CodeImp.DoomBuilder.ZDoom;
using System.Linq;
using CodeImp.DoomBuilder.Data.Scripting;
using CodeImp.DoomBuilder.Rendering;

#endregion

namespace CodeImp.DoomBuilder.Data
{
	public enum TextureNamespace
	{
		TEXTURE,
		WALLTEXTURE,
		FLAT,
		SPRITE,
		PATCH,
		GRAPHIC
	}

	internal sealed unsafe class TEXTURESImage : ImageData
	{
		#region ================== Variables

		private readonly List<TexturePatch> patches; //mxd
		private readonly bool optional; //mxd
		private readonly bool nulltexture; //mxd
		private readonly bool measurenames;
		internal ScriptResource DefinitionSource { get; set; }
		internal string DefinitionName { get; private set; }
		internal CompositeLayerSource[] FlatteningSources { get; set; }

		// Composites being built on this thread, innermost last; cycle members get an error when their build ends
		[ThreadStatic] private static List<TEXTURESImage> loadingstack;
		[ThreadStatic] private static Dictionary<TEXTURESImage, string> cyclemembers;
		[ThreadStatic] private static int cyclerejections;

		#endregion

		#region ================== Constructor / Disposer

		// Constructor
		public TEXTURESImage(string name, string virtualpath, int width, int height, int offsetx, int offsety, float scalex, float scaley, 
			bool worldpanning, TextureNamespace texturenamespace, bool optional, bool nulltexture, bool measurenames = true)
		{
			this.measurenames = measurenames;
			// Initialize
			this.width = width;
			this.height = height;
			this.offsetx = offsetx;
			this.offsety = offsety;
			this.scale.x = scalex;
			this.scale.y = scaley;
			this.worldpanning = worldpanning;
			this.optional = optional; //mxd
			this.nulltexture = nulltexture; //mxd
			this.patches = new List<TexturePatch>(1);
			this.texturenamespace = texturenamespace;

			//mxd
			SetName(name);
			DefinitionName = name;
			this.virtualname = (!string.IsNullOrEmpty(virtualpath) ? virtualpath : "[TEXTURES]") + Path.AltDirectorySeparatorChar + this.name;
			
			// We have no destructor
			GC.SuppressFinalize(this);
		}

		#endregion

		#region ================== Methods

		//mxd
		protected override void SetName(string name) 
		{
			if(!General.Map.Config.UseLongTextureNames) 
			{
				if(name.Length > DataManager.CLASIC_IMAGE_NAME_LENGTH)
					name = name.Substring(0, DataManager.CLASIC_IMAGE_NAME_LENGTH);
				name = name.ToUpperInvariant();
			}
			
			SetNameFields(name);

			this.shortname = this.displayname.ToUpperInvariant();
			if(this.shortname.Length > DataManager.CLASIC_IMAGE_NAME_LENGTH)
			{
				this.shortname = this.shortname.Substring(0, DataManager.CLASIC_IMAGE_NAME_LENGTH);
			}

			// Layer definitions never reach a browser unless something reads their widths
			if(measurenames) ComputeNamesWidth(); // biwa
			else DeferNamesWidth();
		}

		// This adds a patch to the texture
		public void AddPatch(TexturePatch patch)
		{
			// Add it
			patches.Add(patch);
			if(patch.LumpName == Name) hasPatchWithSameName = true; //mxd
		}
		
		// The texture and flat twins of one TEXTURES definition are the same image
		internal bool SameDefinition(TEXTURESImage other)
		{
			if(ReferenceEquals(this, other)) return true;
			return DefinitionSource != null && ReferenceEquals(DefinitionSource, other.DefinitionSource)
				&& texturenamespace == other.texturenamespace && string.Equals(DefinitionName, other.DefinitionName, StringComparison.Ordinal);
		}

		// This loads the image
		protected override LocalLoadResult LocalLoadImage()
		{
			// Checks
			if(width == 0 || height == 0) return new LocalLoadResult(null);

			List<LogMessage> messages = new List<LogMessage>();
			if(patches.Count == 0) //mxd
			{
				//mxd. Empty image will suffice here, I suppose...
				if(nulltexture) return new LocalLoadResult(MakeBitmap(new int[width * height], messages), messages);

				// No patches!
				messages.Add(new LogMessage(ErrorType.Error, "No patches are defined for texture \"" + this.Name + "\""));
				return new LocalLoadResult(null, messages);
			}

			if(loadingstack == null)
			{
				loadingstack = new List<TEXTURESImage>();
				cyclemembers = new Dictionary<TEXTURESImage, string>();
			}

			// The layers are drawn straight into the bitmap's memory: a managed canvas would be one more large object per texture
			Bitmap bitmap;
			try { bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb); }
			catch(Exception e) when(e is ArgumentException || e is OutOfMemoryException)
			{
				messages.Add(new LogMessage(ErrorType.Error, "Unable to load texture image \"" + this.Name + "\". " + e.GetType().Name + ": " + e.Message));
				return new LocalLoadResult(null, messages);
			}

			int missingpatches = 0; //mxd
			bool completed = false;
			BitmapData data = null;
			loadingstack.Add(this);
			try
			{
				data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
				int pitch = data.Stride / 4;
				int* canvas = (int*)data.Scan0;
				for(int y = 0; y < height; y++)
				{
					int* row = canvas + (long)y * pitch;
					for(int x = 0; x < width; x++) row[x] = 0;
				}

				for(int index = 0; index < patches.Count; index++)
				{
					TexturePatch p = patches[index];
					// A Graphic or Sprite layer's lookup is fixed, whatever the editor's sources say
					var source = FlatteningSources == null || p.Kind != TextureLayerKind.Patch ? CompositeLayerSource.Automatic : FlatteningSources[index];
					//mxd. Some patches (like "TNT1A0") should be skipped
					if(p.Skip && source != CompositeLayerSource.Wall && source != CompositeLayerSource.Flat) continue;
						
					// Its parse-time warning already said Zandronum refuses the lump
					if(p.ZandronumRefused) { missingpatches++; continue; }

					LayerSource layer = ResolveLayer(p, source, messages);
					if(layer == null) { missingpatches++; continue; }
							
					int lw = layer.Width, lh = layer.Height;
					// Unflipped and unrotated these are the layer cache's shared pixels, so the blend is applied as they are read
					int[] pixels = TransformLayer(layer.Pixels, ref lw, ref lh, p.FlipX, p.FlipY, p.Rotate);
					CompositeLayer(canvas, pitch, width, height, pixels, lw, lh, p.X, p.Y, p.RenderStyle, p.AlphaFixed, new LayerBlend(p.BlendStyle, p.BlendColor));
				}
				completed = true;
			}
			finally
			{
				if(data != null) bitmap.UnlockBits(data);
				loadingstack.RemoveAt(loadingstack.Count - 1);
				// An exception must not leave cycle marks for a later load on this thread
				if(!completed)
				{
					bitmap.Dispose();
					cyclemembers.Remove(this);
					if(loadingstack.Count == 0) cyclemembers.Clear();
				}
			}

			string through;
			if(cyclemembers.TryGetValue(this, out through))
			{
				cyclemembers.Remove(this);
				messages.Add(new LogMessage(ErrorType.Error, "Texture \"" + Name + "\" is part of a circular layer reference through \"" + through + "\""));
			}
			if(loadingstack.Count == 0) cyclemembers.Clear();

			// Without a layer there is nothing the engines would draw either
			if(!nulltexture && missingpatches >= patches.Count && !messages.Any(x => x.Type == ErrorType.Error))
			{
				if(!optional) messages.Add(new LogMessage(ErrorType.Error, "No layer of texture \"" + Name + "\" could be loaded"));
			}

			if(!nulltexture && messages.Any(x => x.Type == ErrorType.Error))
			{
				bitmap.Dispose();
				return new LocalLoadResult(null, messages);
			}
			return new LocalLoadResult(bitmap, messages);
		}

		private Bitmap MakeBitmap(int[] canvas, List<LogMessage> messages)
		{
			try { return PixelsToBitmap(canvas, width, height); }
			catch(Exception e)
			{
				// Unable to make bitmap
				messages.Add(new LogMessage(ErrorType.Error, "Unable to load texture image \"" + this.Name + "\". " + e.GetType().Name + ": " + e.Message));
				return null;
			}
		}

		#endregion

		#region ================== Layer lookup

		// The layer's pixels (shared, read-only) or null; a layer that can't be drawn is left out with a warning
		private LayerSource ResolveLayer(TexturePatch p, CompositeLayerSource source, List<LogMessage> messages)
		{
			DataManager data = General.Map.Data;
			bool mix = General.Map.Config.MixTexturesFlats;
			LayerSource layer = null;
			bool found;
							
			if(FlatteningSources != null && p.Kind == TextureLayerKind.Patch)
			{
				// The editor's own layer sources pick the lookup
				bool imageonly = source == CompositeLayerSource.Wall || source == CompositeLayerSource.Flat;
				found = !imageonly && TryLump(p, source, messages, out layer);
				if(!found && source != CompositeLayerSource.Patch)
				{
					ImageData img = source == CompositeLayerSource.Flat ? data.GetFlatImage(p.LumpName) : data.GetTextureImage(p.LumpName);
					if((img == null || img is UnknownImage) && source == CompositeLayerSource.Automatic) img = data.GetFlatImage(p.LumpName);
					found = TryImage(img, p, messages, out layer);
				}
			}
			else
			{
				switch(p.Kind)
				{
					case TextureLayerKind.Graphic:
						found = TryImage(data.GetLayerDefinition(p.LumpName, TextureNamespace.GRAPHIC), p, messages, out layer)
							|| TryLump(p, source, messages, out layer)
							|| (mix && TryImage(data.GetTextureImage(p.LumpName), p, messages, out layer))
							|| (mix && TryImage(data.GetFlatImage(p.LumpName), p, messages, out layer));
						break;

					case TextureLayerKind.Sprite:
						found = TryImage(data.GetLayerDefinition(p.LumpName, TextureNamespace.SPRITE), p, messages, out layer)
							|| TrySpriteLump(p, messages, out layer)
							|| TryLump(p, source, messages, out layer)
							|| (mix && TryImage(data.GetTextureImage(p.LumpName), p, messages, out layer))
							|| (mix && TryImage(data.GetFlatImage(p.LumpName), p, messages, out layer));
						break;

					default:
						// Lump first approximates the engines' preference for a wall patch
						found = TryLump(p, source, messages, out layer)
							|| (mix && TryImage(data.GetTextureImage(p.LumpName), p, messages, out layer))
							|| TryImage(data.GetLayerDefinition(p.LumpName, TextureNamespace.GRAPHIC), p, messages, out layer)
							|| (mix && TryImage(data.GetFlatImage(p.LumpName), p, messages, out layer));
						break;
				}
			}
				
			if(!found) DropLayer(messages, "Missing patch lump \"" + p.LumpName + "\" while loading texture \"" + Name + "\"");
			return layer;
		}

		private void DropLayer(List<LogMessage> messages, string text)
		{
			if(nulltexture) return;
			messages.Add(new LogMessage(ErrorType.Warning, text + "; the layer is left out", !optional));
		}

		private static LayerSource Cached(object key, LayerSourceBuilder build)
		{
			LayerSourceCache cache = General.Map.Data.LayerSources;
			if(cache != null) return cache.GetOrBuild(key, build);
			bool cacheable;
			return build(out cacheable);
		}

		// False when no such lump exists, so the next lookup runs
		private bool TryLump(TexturePatch p, CompositeLayerSource source, List<LogMessage> messages, out LayerSource layer)
		{
			layer = null;
			bool flatfallback = source == CompositeLayerSource.Automatic && (General.Map.Config.MixTexturesFlats || (FlatteningSources != null && p.Kind == TextureLayerKind.Patch));
			// A name resolves to the same lump for the whole load, so the key needs no location
			string key = "lump:" + (p.HasLongName ? "L:" : "S:") + (flatfallback ? "F:" : "P:") + p.LumpName;
			LayerSource result = Cached(key, (out bool cacheable) =>
			{
				cacheable = true;
				string location = string.Empty;
				Stream patchdata = General.Map.Data.GetPatchData(p.LumpName, p.HasLongName, ref location);
				if(patchdata == null) return new LayerSource(0, 0, null, null, null, false);
				try
				{
					Bitmap bmp = DecodeLump(patchdata, flatfallback);
					return bmp == null ? new LayerSource(0, 0, null, null, location, true) : BitmapToLayer(bmp, null, location);
				}
				finally { patchdata.Dispose(); }
			});
			if(!result.Exists) return false;
			if(result.Pixels == null)
			{
				//mxd. Data is in an unknown format!
				DropLayer(messages, "Patch lump \"" + Path.Combine(result.Location, p.LumpName) + "\" data format could not be read, while loading texture \"" + this.Name + "\"");
				return true;
			}
			layer = result;
			return true;
		}

		private bool TrySpriteLump(TexturePatch p, List<LogMessage> messages, out LayerSource layer)
		{
			layer = null;
			LayerSource result = Cached("sprite:" + p.LumpName, (out bool cacheable) =>
			{
				cacheable = true;
				string location = string.Empty;
				Stream spritedata = General.Map.Data.GetSpriteData(p.LumpName, ref location);
				if(spritedata == null) return new LayerSource(0, 0, null, null, null, false);
				try
				{
					Bitmap bmp = DecodeLump(spritedata, false);
					return bmp == null ? new LayerSource(0, 0, null, null, location, true) : BitmapToLayer(bmp, null, location);
				}
				finally { spritedata.Dispose(); }
			});
			if(!result.Exists) return false;
			if(result.Pixels == null)
			{
				DropLayer(messages, "Sprite lump \"" + Path.Combine(result.Location, p.LumpName) + "\" data format could not be read, while loading texture \"" + this.Name + "\"");
				return true;
			}
			layer = result;
			return true;
		}

		private static Bitmap DecodeLump(Stream lumpdata, bool flatfallback)
		{
			// Copy patch data to memory
			byte[] membytes = new byte[(int)lumpdata.Length];
			lock(lumpdata) //mxd
			{
				lumpdata.Seek(0, SeekOrigin.Begin);
				lumpdata.Read(membytes, 0, (int)lumpdata.Length);
			}

			using(MemoryStream mem = new MemoryStream(membytes))
			{
				Bitmap bmp = ImageDataFormat.TryLoadImage(mem, ImageDataFormat.DOOMPICTURE, General.Map.Data.Palette);
				//mxd. Probably that's a flat?..
				if(bmp == null && flatfallback) bmp = ImageDataFormat.TryLoadImage(mem, ImageDataFormat.DOOMFLAT, General.Map.Data.Palette);
				return bmp;
			}
		}

		// False when there is no usable image, so the next lookup runs
		private bool TryImage(ImageData img, TexturePatch p, List<LogMessage> messages, out LayerSource layer)
		{
			layer = null;
			if(img == null || img is UnknownImage) return false;
			TEXTURESImage defined = img as TEXTURESImage;
			if(defined != null && SameDefinition(defined)) return false;

			// A definition already being built further out on this thread closes a cycle
			int at = defined == null ? -1 : loadingstack.FindIndex(x => x.SameDefinition(defined));
			if(at >= 0)
			{
				for(int i = at; i < loadingstack.Count; i++) cyclemembers[loadingstack[i]] = defined.Name;
				cyclerejections++;
				DropLayer(messages, "Cannot load layer \"" + p.LumpName + "\" in texture \"" + Name + "\": circular layer reference");
				return true;
			}

			int rejections = cyclerejections;
			LayerSource result = Cached(img, (out bool cacheable) =>
			{
				// Decode fresh uncorrected pixels; never transform a cached bitmap or correct either image twice.
				var loadmessages = new List<LogMessage>();
				Bitmap bmp = img.LocalGetLayerBitmap(loadmessages);
				// A result shaped by a cycle depends on where the load started, so it is never shared
				cacheable = cyclerejections == rejections;
				return bmp == null ? new LayerSource(0, 0, null, loadmessages, null, true) : BitmapToLayer(bmp, loadmessages, null);
			});

			// The source's own messages travel with it, whether it was built now or earlier
			if(!nulltexture)
				foreach(LogMessage m in result.Messages)
					messages.Add(new LogMessage(m.Type == ErrorType.Error ? ErrorType.Warning : m.Type, "Layer \"" + p.LumpName + "\" of texture \"" + Name + "\": " + m.Text, m.DroppedLayer && !optional));

			if(result.Pixels == null)
			{
				DropLayer(messages, "Cannot load layer \"" + p.LumpName + "\" in texture \"" + Name + "\"");
				return true;
			}
			layer = result;
			return true;
		}

		#endregion

		#region ================== Pixels

		private static LayerSource BitmapToLayer(Bitmap bmp, List<LogMessage> messages, string location)
		{
			try { return new LayerSource(bmp.Width, bmp.Height, BitmapToPixels(bmp), messages, location, true); }
			finally { bmp.Dispose(); }
		}

		// ARGB, row-major, as Format32bppArgb stores it
		internal static int[] BitmapToPixels(Bitmap bmp)
		{
			int w = bmp.Width, h = bmp.Height;
			int[] pixels = new int[w * h];
			BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
			try
			{
				for(int y = 0; y < h; y++) Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), pixels, y * w, w);
			}
			finally { bmp.UnlockBits(data); }
			return pixels;
		}

		internal static Bitmap PixelsToBitmap(int[] pixels, int w, int h)
		{
			Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
			BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
			try
			{
				for(int y = 0; y < h; y++) Marshal.Copy(pixels, y * w, IntPtr.Add(data.Scan0, y * data.Stride), w);
			}
			finally { bmp.UnlockBits(data); }
			return bmp;
		}

		//mxd. Flip, then rotate clockwise: RotateFlip rotates THEN flips, and GZDoom does it the other way around.
		internal static int[] TransformLayer(int[] src, ref int w, ref int h, bool flipx, bool flipy, int rotate)
		{
			if(flipx || flipy)
			{
				int[] flipped = new int[src.Length];
				for(int y = 0; y < h; y++)
				{
					int sy = flipy ? h - 1 - y : y;
					for(int x = 0; x < w; x++) flipped[y * w + x] = src[sy * w + (flipx ? w - 1 - x : x)];
				}
				src = flipped;
			}

			if(rotate == 90 || rotate == 180 || rotate == 270)
			{
				int[] rotated = new int[src.Length];
				int nw = rotate == 180 ? w : h, nh = rotate == 180 ? h : w;
				for(int dy = 0; dy < nh; dy++)
					for(int dx = 0; dx < nw; dx++)
					{
						int sx, sy;
						if(rotate == 90) { sx = dy; sy = h - 1 - dx; }
						else if(rotate == 180) { sx = w - 1 - dx; sy = h - 1 - dy; }
						else { sx = w - 1 - dy; sy = dx; }
						rotated[dy * nw + dx] = src[sy * w + sx];
					}
				src = rotated;
				w = nw;
				h = nh;
			}
			return src;
		}

		// A layer's blend in 16.16 as both engines' truecolor compositor does; alpha is kept. The default blends nothing.
		internal struct LayerBlend
		{
			private readonly TexturePathBlendStyle style;
			private readonly int r, g, b, inv;

			public LayerBlend(TexturePathBlendStyle style, PixelColor color)
			{
				this.style = style;
				if(style == TexturePathBlendStyle.TINT)
				{
					// color.a is the stored 1..254 of 255
					int f = color.a * 65536 / 255;
					inv = 65536 - f;
					r = color.r * f; g = color.g * f; b = color.b * f;
				}
				else
				{
					inv = 0;
					r = color.r * 65536 / 255; g = color.g * 65536 / 255; b = color.b * 65536 / 255;
				}
			}

			public bool Active { get { return style == TexturePathBlendStyle.BLEND || style == TexturePathBlendStyle.TINT; } }

			public int Apply(int c)
			{
				int cr = (c >> 16) & 255, cg = (c >> 8) & 255, cb = c & 255;
				if(style == TexturePathBlendStyle.BLEND) { cr = cr * r >> 16; cg = cg * g >> 16; cb = cb * b >> 16; }
				else if(style == TexturePathBlendStyle.TINT) { cr = (cr * inv + r) >> 16; cg = (cg * inv + g) >> 16; cb = (cb * inv + b) >> 16; }
				else return c;
				return (c & unchecked((int)0xFF000000)) | (cr << 16) | (cg << 8) | cb;
			}
		}

		internal static void ApplyBlend(int[] pixels, TexturePathBlendStyle style, PixelColor color)
		{
			LayerBlend blend = new LayerBlend(style, color);
			if(!blend.Active) return;
			for(int i = 0; i < pixels.Length; i++) pixels[i] = blend.Apply(pixels[i]);
		}

		internal static void CompositeLayer(int[] canvas, int cw, int ch, int[] src, int sw, int sh, int px, int py, TexturePathRenderStyle style, int a)
		{
			CompositeLayer(canvas, cw, ch, src, sw, sh, px, py, style, a, default(LayerBlend));
		}

		// One layer onto the canvas with the engines' per-style operators (zdoom-agent-docs textures/concepts/patch-blocks.md).
		// A layer pixel with alpha 0 is skipped; any other is blended, then written with the operator's colour. src is only read.
		internal static void CompositeLayer(int[] canvas, int cw, int ch, int[] src, int sw, int sh, int px, int py, TexturePathRenderStyle style, int a, LayerBlend blend)
		{
			if(canvas.Length < cw * ch) throw new ArgumentException("The canvas is smaller than its size");
			fixed(int* c = canvas) CompositeLayer(c, cw, cw, ch, src, sw, sh, px, py, style, a, blend);
		}

		// The same onto a canvas of pitch ints per row, such as a locked bitmap
		internal static void CompositeLayer(int* canvas, int pitch, int cw, int ch, int[] src, int sw, int sh, int px, int py, TexturePathRenderStyle style, int a, LayerBlend blend)
		{
			bool blending = blend.Active;
			int x0 = Math.Max(px, 0), y0 = Math.Max(py, 0);
			int x1 = Math.Min(px + sw, cw), y1 = Math.Min(py + sh, ch);
			for(int y = y0; y < y1; y++)
			{
				int srow = (y - py) * sw - px;
				long drow = (long)y * pitch;
				for(int x = x0; x < x1; x++)
				{
					int s = src[srow + x];
					int pa = (s >> 24) & 255;
					if(pa == 0) continue;
					if(blending) s = blend.Apply(s);
					int d = canvas[drow + x];
					int sr = (s >> 16) & 255, sg = (s >> 8) & 255, sb = s & 255;
					int dr = (d >> 16) & 255, dg = (d >> 8) & 255, db = d & 255, da = (d >> 24) & 255;
					int r, g, b, outa = pa;
					switch(style)
					{
						case TexturePathRenderStyle.BLEND: // Translucent
							r = (dr * (65536 - a) + sr * a) >> 16; g = (dg * (65536 - a) + sg * a) >> 16; b = (db * (65536 - a) + sb * a) >> 16;
							break;
						case TexturePathRenderStyle.ADD:
							r = Math.Min((dr * 65536 + sr * a) >> 16, 255); g = Math.Min((dg * 65536 + sg * a) >> 16, 255); b = Math.Min((db * 65536 + sb * a) >> 16, 255);
							break;
						case TexturePathRenderStyle.SUBTRACT:
							r = Math.Max((dr * 65536 - sr * a) >> 16, 0); g = Math.Max((dg * 65536 - sg * a) >> 16, 0); b = Math.Max((db * 65536 - sb * a) >> 16, 0);
							break;
						case TexturePathRenderStyle.REVERSE_SUBTRACT:
							r = Math.Max((sr * a - dr * 65536) >> 16, 0); g = Math.Max((sg * a - dg * 65536) >> 16, 0); b = Math.Max((sb * a - db * 65536) >> 16, 0);
							break;
						case TexturePathRenderStyle.MODULATE:
							r = sr * dr / 255; g = sg * dg / 255; b = sb * db / 255;
							break;
						case TexturePathRenderStyle.COPY_ALPHA:
							r = (sr * pa + dr * (255 - pa)) / 255; g = (sg * pa + dg * (255 - pa)) / 255; b = (sb * pa + db * (255 - pa)) / 255;
							break;
						case TexturePathRenderStyle.COPY_NEW_ALPHA:
							r = sr; g = sg; b = sb; outa = (pa * a) >> 16;
							break;
						case TexturePathRenderStyle.OVERLAY:
							r = (sr * pa + dr * (255 - pa)) / 255; g = (sg * pa + dg * (255 - pa)) / 255; b = (sb * pa + db * (255 - pa)) / 255;
							outa = Math.Max(pa, da);
							break;
						default: // Copy
							r = sr; g = sg; b = sb;
							break;
					}
					canvas[drow + x] = (outa << 24) | (r << 16) | (g << 8) | b;
				}
			}
		}

		#endregion
	}
}
