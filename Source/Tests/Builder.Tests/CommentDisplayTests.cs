using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Types;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Windows;

namespace Builder.Tests
{
	public class CommentDisplayTests
	{
		[Theory]
		[InlineData("[i]info", 1, "info")]
		[InlineData("[?]why", 2, "why")]
		[InlineData("[!]bad", 3, "bad")]
		[InlineData("[:]yay", 4, "yay")]
		[InlineData("plain", 0, "plain")]
		[InlineData("[i]i like it", 1, "i like it")] // the old TrimStart also ate the leading i
		[InlineData("", 0, "")]
		public void Split_RemovesTheTypePrefix(string comment, int type, string text)
		{
			int t;
			Assert.Equal(text, CommentType.Split(comment, out t));
			Assert.Equal(type, t);
		}

		[Fact]
		public void FirstLine_TakesTheFirstNonBlankLine_AndCutsLongText()
		{
			Assert.Equal("short", CommentType.FirstLine("short", 40));
			Assert.Equal("second", CommentType.FirstLine("\n  \nsecond\nthird", 40));
			string cut = CommentType.FirstLine(new string('x', 60), 40);
			Assert.Equal(40, cut.Length);
			Assert.True(cut.EndsWith("…"));
			Assert.Equal(new string('y', 40), CommentType.FirstLine(new string('y', 40), 40));
		}

		[Fact]
		public void CommentDisplay_MigratesTheOldBool()
		{
			Configuration none = new Configuration(true);
			Assert.Equal(CommentDisplay.IconsAndText, ProgramConfiguration.ReadCommentDisplay(none));

			Configuration on = new Configuration(true);
			on.WriteSetting("rendercomments", true);
			Assert.Equal(CommentDisplay.IconsAndText, ProgramConfiguration.ReadCommentDisplay(on));

			Configuration off = new Configuration(true);
			off.WriteSetting("rendercomments", false);
			Assert.Equal(CommentDisplay.Off, ProgramConfiguration.ReadCommentDisplay(off));

			Configuration both = new Configuration(true);
			both.WriteSetting("rendercomments", false);
			both.WriteSetting("commentdisplay", (int)CommentDisplay.Icons);
			Assert.Equal(CommentDisplay.Icons, ProgramConfiguration.ReadCommentDisplay(both));
		}

		[Theory]
		[InlineData("[i]item closet")] // the old TrimStart showed "tem closet" and wrote "[i]tem closet"
		[InlineData("[!]![x] fix")]
		[InlineData("plain [i] text")]
		public void CommentEditor_OkWithoutEditing_KeepsTheComment(string comment)
		{
			UniFields fields = new UniFields();
			fields.Add("comment", new UniValue(UniversalType.String, comment));
			using(CommentEditor editor = new CommentEditor())
			{
				editor.SetValues(fields, true);
				editor.FinishSetup();
				UniFields result = new UniFields();
				editor.Apply(result);
				Assert.Equal(comment, result.GetValue("comment", string.Empty));
			}
		}

		[Fact]
		public void Toggle_CyclesTheThreeStates()
		{
			Assert.Equal(CommentDisplay.Icons, MainForm.NextCommentDisplay(CommentDisplay.Off));
			Assert.Equal(CommentDisplay.IconsAndText, MainForm.NextCommentDisplay(CommentDisplay.Icons));
			Assert.Equal(CommentDisplay.Off, MainForm.NextCommentDisplay(CommentDisplay.IconsAndText));
		}
	}
}
