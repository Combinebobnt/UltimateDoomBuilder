using CodeImp.DoomBuilder.Compilers;

namespace Builder.Tests
{
	public class GdccAccCompilerTests
	{
		[Fact]
		public void ParsesALocatedError()
		{
			Assert.True(GdccAccCompiler.ParseLine("ERROR: /tmp/x/script.acs:12:5: expected ';'", out GdccDiagnostic d));
			Assert.Equal("/tmp/x/script.acs", d.File);
			Assert.Equal(11, d.Line);
			Assert.Equal(5, d.Column);
			Assert.Equal("expected ';'", d.Message);
		}

		[Fact]
		public void KeepsAWindowsDriveLetterInTheFile()
		{
			Assert.True(GdccAccCompiler.ParseLine("ERROR: C:/Users/a/x.acs:3:1: m\r", out GdccDiagnostic d));
			Assert.Equal("C:/Users/a/x.acs", d.File);
			Assert.Equal(2, d.Line);
			Assert.Equal("m", d.Message);
		}

		[Fact]
		public void AnErrorWithoutOriginHasNoFileOrLine()
		{
			Assert.True(GdccAccCompiler.ParseLine("ERROR: unknown error occurred", out GdccDiagnostic d));
			Assert.Null(d.File);
			Assert.Equal(CompilerError.NO_LINE_NUMBER, d.Line);
			Assert.Equal("unknown error occurred", d.Message);
		}

		[Fact]
		public void RejectsWarningsAndUnprefixedLines()
		{
			Assert.False(GdccAccCompiler.ParseLine("WARNING: a.acs:1:1: unused [--warn-unused]", out _));
			Assert.False(GdccAccCompiler.ParseLine("a.acs:1:1: something", out _));
			Assert.False(GdccAccCompiler.ParseLine("", out _));
			Assert.False(GdccAccCompiler.ParseLine(null, out _));
		}
	}
}
