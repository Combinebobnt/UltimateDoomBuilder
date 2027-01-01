using CodeImp.DoomBuilder.Controls;

namespace Builder.Tests
{
	public class ArgFitLayoutTests
	{
		[Theory]
		// Fits already: the designer layout stays
		[InlineData(237, 347, 100, 70, 64, 6, 50, 237, 110, 231, 0, false)]
		// Free room left of the label covers it: the splitter stays put
		[InlineData(237, 347, 160, 70, 64, 6, 50, 187, 160, 181, 0, false)]
		// Left room runs out, the splitter moves for the rest; the label ends up against the checkbox
		[InlineData(150, 260, 200, 70, 50, 6, 80, 126, 200, 120, 66, false)]
		// Panel2 has too little room: the shift stops at its free room and the box is truncated
		[InlineData(150, 260, 200, 70, 50, 6, 30, 126, 164, 120, 30, true)]
		// No String checkbox (Hexen format): the label may go to the panel edge
		[InlineData(150, 260, 200, 6, 50, 6, 80, 62, 200, 56, 2, false)]
		// No room in panel2: left room only
		[InlineData(150, 260, 200, 70, 50, 6, 0, 126, 134, 120, 0, true)]
		[InlineData(150, 260, 200, 70, 50, 6, -5, 126, 134, 120, 0, true)]
		// Label already crowds the checkbox: no left room, splitter only
		[InlineData(150, 260, 200, 120, 50, 6, 40, 150, 150, 144, 40, true)]
		public void FitScriptBox_Layout(int boxleft, int boxright, int desired, int minleft, int labelwidth, int gap, int panel2free,
			int expleft, int expwidth, int explabelright, int expshift, bool exptruncated)
		{
			ScriptBoxFit fit = ArgFitLayout.FitScriptBox(boxleft, boxright, desired, minleft, labelwidth, gap, panel2free);
			Assert.Equal(expleft, fit.BoxLeft);
			Assert.Equal(expwidth, fit.BoxWidth);
			Assert.Equal(explabelright, fit.LabelRight);
			Assert.Equal(expshift, fit.SplitterShift);
			Assert.Equal(exptruncated, fit.Truncated);
		}

		[Fact]
		public void FitScriptBox_NeverCoversPanel2OrCheckbox()
		{
			for(int desired = 50; desired < 400; desired += 7)
			{
				for(int panel2free = 0; panel2free < 120; panel2free += 11)
				{
					ScriptBoxFit fit = ArgFitLayout.FitScriptBox(150, 260, desired, 70, 50, 6, panel2free);
					Assert.True(fit.SplitterShift <= panel2free);
					Assert.True(fit.BoxLeft + fit.BoxWidth == 260 + fit.SplitterShift);
					Assert.True(fit.BoxWidth >= 110);
					if(fit.BoxWidth > 110) Assert.True(fit.LabelRight - 50 >= 70);
				}
			}
		}

		[Theory]
		[InlineData(455, new[] { 400, 420 }, 250, 0)]
		[InlineData(455, new[] { 500, 300 }, 250, 45)]
		[InlineData(455, new[] { 800, 300 }, 250, 250)]
		[InlineData(455, new int[0], 250, 0)]
		public void InfoPanelGrow_ClampsToCap(int innerright, int[] rights, int cap, int expected)
		{
			Assert.Equal(expected, ArgFitLayout.InfoPanelGrow(innerright, rights, cap));
		}
	}
}
