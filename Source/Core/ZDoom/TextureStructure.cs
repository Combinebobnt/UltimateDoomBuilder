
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

using System.Collections.Generic;
using System.Globalization;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Data.Scripting;

#endregion

namespace CodeImp.DoomBuilder.ZDoom
{
	public sealed class TextureStructure
	{
		#region ================== Constants

		#endregion

		#region ================== Variables

		// Declaration
		private readonly TextureNamespace texturenamespace;
		private readonly string name;
		private readonly string virtualpath; //mxd
		private readonly int width;
		private readonly int height;
		
		// Properties
		private readonly float xscale;
		private readonly float yscale;
		private readonly int xoffset;
		private readonly int yoffset;
		private readonly bool worldpanning;
		private readonly bool optional; //mxd
		private readonly bool nulltexture; //mxd
		
		// Patches
		private readonly List<PatchStructure> patches;
		private readonly ScriptResource definitionsource;
		private readonly List<string> skippedkeywords;
		
		#endregion

		#region ================== Properties

		public TextureNamespace TextureNamespace { get { return texturenamespace; } }
		public string Name { get { return name; } }
		public int Width { get { return width; } }
		public int Height { get { return height; } }
		public float XScale { get { return xscale; } }
		public float YScale { get { return yscale; } }
		public int XOffset { get { return xoffset; } }
		public int YOffset { get { return yoffset; } }
		public bool Optional { get { return optional; } }
		public bool WorldPanning { get { return worldpanning; } }
		internal IEnumerable<string> SkippedKeywords { get { return (IEnumerable<string>)skippedkeywords ?? System.Linq.Enumerable.Empty<string>(); } }
		public bool NullTexture { get { return nulltexture; } }
		public ICollection<PatchStructure> Patches { get { return patches; } }

		#endregion

		#region ================== Constructor / Disposer

		// Constructor
		internal TextureStructure(TexturesParser parser, TextureNamespace texturenamespace, string virtualpath)
		{
			// Initialize
			this.virtualpath = virtualpath;
			definitionsource = parser.DefinitionSource;
			if(parser.ReportSkippedKeywords) skippedkeywords = new List<string>();
			this.texturenamespace = texturenamespace;
			patches = new List<PatchStructure>(4);
			xscale = 0.0f;
			yscale = 0.0f;
			
			// There should be 3 tokens separated by 2 commas now:
			// Name, Width, Height

			// Only an unquoted Optional before the name is a modifier.
			optional = parser.NextTokenIs("optional", false);
			parser.SkipWhitespace(true);
			if(!parser.ReadTextureName(out name, texturenamespace)) return;

			if(string.IsNullOrEmpty(name))
			{
				parser.ReportError("Expected " + texturenamespace + " name");
				return;
			}

			// Now we should find a comma
			if(!parser.NextTokenIs(",")) return; //mxd

			// Next is the texture width
			parser.SkipWhitespace(true);
			string tokenstr = parser.ReadToken();
			if(string.IsNullOrEmpty(tokenstr) || !int.TryParse(tokenstr, NumberStyles.Integer, CultureInfo.InvariantCulture, out width))
			{
				parser.ReportError("Expected width in pixels");
				return;
			}

			// Now we should find a comma again
			if(!parser.NextTokenIs(",")) return; //mxd

			// Next is the texture height
			parser.SkipWhitespace(true);
			tokenstr = parser.ReadToken();
			if(string.IsNullOrEmpty(tokenstr) || !int.TryParse(tokenstr, NumberStyles.Integer, CultureInfo.InvariantCulture, out height))
			{
				parser.ReportError("Expected height in pixels");
				return;
			}

			// Next token should be the beginning of the texture scope
			if(!parser.NextTokenIs("{", false)) //mxd
			{
				parser.ReportError("Expected begin of structure");
				return;
			}

			// Now parse the contents of texture structure
			bool done = false; //mxd
			while(!done && parser.SkipWhitespace(true))
			{
				string token = parser.ReadToken();
				token = token.ToLowerInvariant();

				switch(token) 
				{
					case "xscale":
						if(!ReadTokenFloat(parser, token, out xscale)) return;
						break;

					case "yscale":
						if(!ReadTokenFloat(parser, token, out yscale)) return;
						break;

					case "worldpanning":
						worldpanning = true;
						break;

					case "nulltexture": //mxd
						nulltexture = true;
						break;

					case "offset":
						// Read x offset
						if(!ReadTokenInt(parser, token, out xoffset)) return;

						// Now we should find a comma
						if(!parser.NextTokenIs(",")) return; //mxd

						// Read y offset
						if(!ReadTokenInt(parser, token, out yoffset)) return;
						break;

					case "patch":
						// Read patch structure
						PatchStructure pt = new PatchStructure(parser, skippedkeywords);
						if(parser.HasError) return;

						// Add the patch
						patches.Add(pt);
						break;

					case "graphic":
					case "sprite":
					{
						// Drawn like Patch layers; the composite editor keeps Graphic layers and lists Sprite ones as dropped.
						TextureLayerKind kind = token == "graphic" ? TextureLayerKind.Graphic : TextureLayerKind.Sprite;
						if(kind == TextureLayerKind.Sprite) RecordSkippedKeyword(skippedkeywords, token);
						if(kind == TextureLayerKind.Sprite && parser.ZandronumTextureBlend)
							parser.LogWarning("Sprite layers are UZDoom-only; Zandronum refuses this TEXTURES lump");
						PatchStructure layer = new PatchStructure(parser, skippedkeywords, kind);
						if(parser.HasError) return;
						patches.Add(layer);
						break;
					}
					case "{": parser.SkipUnknownBlock(); break;
					default: RecordSkippedKeyword(skippedkeywords, token); break;

					case "}":
						// Actor scope ends here,
						// break out of this parse loop
						done = true;
						break;
				}
			}
			if(!done) parser.ReportError("Expected end of texture definition");
		}

		internal static void RecordSkippedKeyword(List<string> skipped, string token)
		{
			if(skipped != null && token.Length > 0 && char.IsLetter(token[0]) && !skipped.Contains(token)) skipped.Add(token);
		}

		#endregion

		#region ================== Methods

		// This reads the next token and sets a floating point value, returns false when failed
		private static bool ReadTokenFloat(TexturesParser parser, string propertyname, out float value)
		{
			// Next token is the property value to set
			parser.SkipWhitespace(true);
			string strvalue = parser.ReadToken();
			if(!string.IsNullOrEmpty(strvalue))
			{
				// Try parsing as value
				if(!float.TryParse(strvalue, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
				{
					parser.ReportError("Expected numeric value for property \"" + propertyname + "\"");
					return false;
				}

				// Success
				return true;
			}

			// Can't find the property value!
			parser.ReportError("Expected a value for property \"" + propertyname + "\"");
			value = 0.0f;
			return false;
		}

		// This reads the next token and sets an integral value, returns false when failed
		private static bool ReadTokenInt(TexturesParser parser, string propertyname, out int value)
		{
			// Next token is the property value to set
			parser.SkipWhitespace(true);
			string strvalue = parser.ReadToken();
			if(!string.IsNullOrEmpty(strvalue))
			{
				// Try parsing as value
				if(!int.TryParse(strvalue, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
				{
					parser.ReportError("Expected integral value for property \"" + propertyname + "\"");
					return false;
				}

				// Success
				return true;
			}

			// Can't find the property value!
			parser.ReportError("Expected a value for property \"" + propertyname + "\"");
			value = 0;
			return false;
		}

		// This makes a HighResImage texture for this texture
		internal TEXTURESImage MakeImage(bool measurenames = true)
		{
			// Determine scale for texture
			float scalex = ((xscale == 0.0f) ? General.Map.Config.DefaultTextureScale : 1f / xscale);
			float scaley = ((yscale == 0.0f) ? General.Map.Config.DefaultTextureScale : 1f / yscale);

			// Make texture
			TEXTURESImage tex = new TEXTURESImage(name, virtualpath, width, height, xoffset, yoffset, scalex, scaley, worldpanning, texturenamespace, optional, nulltexture, measurenames);
			tex.DefinitionSource = definitionsource;

			// Add patches
			foreach(PatchStructure p in patches) tex.AddPatch(new TexturePatch(p));//mxd
			
			return tex;
		}
		
		#endregion
	}
}
