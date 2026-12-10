using System.Text.RegularExpressions;

namespace CodeImp.DoomBuilder.Data
{
	// None: no carried shader. Texel: reads the texture only at the fragment's own coordinate, so any size keeps it.
	// Texture: uses texture coordinates otherwise, so its pattern scales with the texture.
	internal enum LightBakeShaderSpace { None, Texel, Texture }

	internal static class LightBakeShaders
	{
		private static readonly Regex comments = new Regex(@"//[^\n]*|/\*.*?(\*/|$)", RegexOptions.Singleline | RegexOptions.Compiled);
		private const string coordinate = @"(gl_TexCoord\s*\[\s*0\s*\]|vTexCoord)\s*\.\s*(st|xy)";
		private static readonly Regex plainfetch = new Regex(@"\b(getTexel\s*\(\s*" + coordinate + @"\s*\)|texture2D\s*\(\s*tex\s*,\s*" + coordinate + @"\s*\))",
			RegexOptions.Compiled);
		// Coordinate and sampler names, and any texture read or query, left outside a plain fetch
		private static readonly Regex texturespace = new Regex(@"\b(gl_TexCoord|vTexCoord|tex|getTexel|texelFetch\w*|texture\w*)\b", RegexOptions.Compiled);

		// Unknown counts as Texture, the side that refuses. Macro bodies are scanned like code, so a macro hiding a read is caught.
		internal static LightBakeShaderSpace Classify(string source)
		{
			if(source == null) return LightBakeShaderSpace.Texture;
			string code = comments.Replace(source, " ");
			code = plainfetch.Replace(code, " ");
			return texturespace.IsMatch(code) ? LightBakeShaderSpace.Texture : LightBakeShaderSpace.Texel;
		}

		internal static string Name(LightBakeShaderSpace space)
		{
			return space == LightBakeShaderSpace.Texel ? "texel" : space == LightBakeShaderSpace.Texture ? "texture" : string.Empty;
		}

		internal static bool TryParse(string name, out LightBakeShaderSpace space)
		{
			space = name == "texel" ? LightBakeShaderSpace.Texel : name == "texture" ? LightBakeShaderSpace.Texture : LightBakeShaderSpace.None;
			return space != LightBakeShaderSpace.None;
		}
	}
}
