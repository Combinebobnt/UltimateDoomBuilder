using System.Text;
using CodeImp.DoomBuilder.ZDoom;

namespace Builder.Tests
{
	public class SwitchesLumpTests
	{
		private static void Record(byte[] data, int index, string off, string on, short episode)
		{
			int offset = index * 20;
			Encoding.ASCII.GetBytes(off).CopyTo(data, offset);
			Encoding.ASCII.GetBytes(on).CopyTo(data, offset + 9);
			data[offset + 18] = (byte)episode;
			data[offset + 19] = (byte)(episode >> 8);
		}

		[Fact]
		public void RecordsStopAtTheTerminatorAndSkipSameNamePairs()
		{
			var data = new byte[100];
			Record(data, 0, "SW1A", "sw2a", 1);
			Record(data, 1, "SAME", "SAME", 2);
			Record(data, 2, "SW1B", "SW2B", 3);
			Record(data, 3, "", "", 0);
			Record(data, 4, "SW1C", "SW2C", 1);
			Assert.Equal(new[] { "SW1A", "SW2A", "SW1B", "SW2B" }, SwitchesLump.Parse(data).ToArray());
		}

		[Fact]
		public void TruncatedTailWarnsWithoutThrowing()
		{
			var data = new byte[30];
			Record(data, 0, "SW1A", "SW2A", 1);
			int warnings = 0;
			Assert.Equal(2, SwitchesLump.Parse(data, message => warnings++).Count);
			Assert.Equal(1, warnings);
		}

		[Theory]
		[InlineData("doom", 80)]
		[InlineData("heretic", 4)]
		[InlineData("hexen", 20)]
		[InlineData("strife", 131)]
		public void DefaultsAreEmbeddedPerGame(string game, int count)
		{
			Assert.Equal(count, SwitchesLump.LoadDefaults(game).Count);
		}

		[Fact]
		public void DefaultsHoldBothStatesOfKnownSwitches()
		{
			var doom = SwitchesLump.LoadDefaults("doom");
			Assert.Contains("SW1BRCOM", doom);
			Assert.Contains("SW2BRCOM", doom);
			Assert.DoesNotContain("GLASS01", doom);
			var strife = SwitchesLump.LoadDefaults("strife");
			Assert.Contains("GLASS01", strife);
			Assert.Contains("DORWS05", strife);
		}
	}
}
