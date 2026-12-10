using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.GZBuilder.Data;
using CodeImp.DoomBuilder.ZDoom;
using System.Text;

namespace Builder.Tests
{
	public class LightBakeShadersTests
	{
		[Fact]
		public void ClassifyKeepsOnlyPlainFetchesAsTexelSpace()
		{
			const LightBakeShaderSpace Texel = LightBakeShaderSpace.Texel, Texture = LightBakeShaderSpace.Texture;
			var cases = new (string source, LightBakeShaderSpace expected)[]
			{
				("vec4 ProcessTexel() { vec4 c = getTexel(gl_TexCoord[0].st); return c * fract(pixelpos.x / 32.0); }", Texel),
				("vec4 ProcessTexel() { vec2 t = gl_TexCoord[0].st; return getTexel(t) * sin(t.x * 5.0); }", Texture),
				("vec4 ProcessTexel() { float s = floor(gl_TexCoord[0].s * 128.0); return getTexel(gl_TexCoord[0].st) * s; }", Texture),
				("// gl_TexCoord[0].st * 4.0\nvec4 ProcessTexel() { /* texture2D(tex, uv) */ return getTexel(gl_TexCoord[0].st); }", Texel),
				("#define UV (gl_TexCoord[0].st * 2.0)\nvec4 ProcessTexel() { return getTexel(UV); }", Texture),
				("#define STRENGTH 0.4\nvec4 ProcessTexel() { return getTexel(gl_TexCoord[0].st) * STRENGTH; }", Texel),
				("vec4 ProcessTexel() { return getTexel( vTexCoord . st ); }", Texel),
				("vec4 ProcessTexel() { return texture2D(tex, gl_TexCoord [ 0 ] .xy); }", Texel),
				("vec4 Process(vec4 color) { return color * 0.5; }", Texel),
				("vec4 ProcessTexel() { return getTexel(pixelpos.xz / 64.0); }", Texture),
				("vec4 ProcessTexel() { return texture2D(othersampler, gl_TexCoord[0].st); }", Texture),
				("vec4 ProcessTexel() { vec2 s = vec2(textureSize(tex, 0)); return getTexel(gl_TexCoord[0].st) / s.x; }", Texture),
				("vec4 shade(sampler2D t) { return vec4(1.0); }\nvec4 ProcessTexel() { return getTexel(gl_TexCoord[0].st) * shade(tex); }", Texture),
				("vec4 ProcessTexel() { return texture(tex, gl_TexCoord[0].st); }", Texture),
				("vec4 ProcessTexel() { return textureLod(tex, gl_TexCoord[0].st, 0.0); }", Texture),
			};
			var failures = cases.Where(c => LightBakeShaders.Classify(c.source) != c.expected).Select(c => c.expected + " expected: " + c.source).ToList();
			Assert.Empty(failures);
			Assert.Equal(Texture, LightBakeShaders.Classify(null!));
		}

		[Fact]
		public void OnlyAHardwareShaderBlockGivesTheShaderZandronumRuns()
		{
			var data = new TextResourceData(new MemoryStream(Encoding.UTF8.GetBytes(
				"HardwareShader flat WATER { Shader \"shaders/a.fp\" Speed 0.5 }\nmaterial flat WATER { Shader \"shaders/b.fp\" }\nmaterial flat ROCK { Shader \"shaders/c.fp\" }")),
				new DataLocation(DataLocation.RESOURCE_DIRECTORY, string.Empty, false, false, false, new List<string>()), "GLDEFS");
			var parser = new GldefsParser();
			Assert.True(parser.Parse(data, true));
			var water = new GldefsMaterial();
			foreach(var m in parser.Materials.Where(m => m.Name == "WATER")) water.Merge(m);
			Assert.Equal("shaders/b.fp", water.Shader);
			Assert.Equal("shaders/a.fp", water.HardwareShader);
			Assert.Equal(0.5f, water.HardwareShaderSpeed);
			Assert.NotNull(water.HardwareShaderSource);
			var rock = new GldefsMaterial();
			rock.Merge(parser.Materials.Single(m => m.Name == "ROCK"));
			Assert.Null(rock.HardwareShader);
		}
	}
}
