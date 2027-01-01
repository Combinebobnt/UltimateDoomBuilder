using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Map;

namespace Builder.Tests
{
	// The wire codec and the editor-free copies the standalone server compiles
	public class CollabWireTests
	{
		[Fact]
		public void ArgCountMatchesBothElements()
		{
			Assert.Equal(Linedef.NUM_ARGS, ElementState.ArgCount);
			Assert.Equal(Thing.NUM_ARGS, ElementState.ArgCount);
		}

		[Fact]
		public void UdmfNameMatchesUniValue()
		{
			for(int c = 0; c <= char.MaxValue; c++)
			{
				string alone = ((char)c).ToString();
				string after = "a" + (char)c;
				Assert.Equal(UniValue.ValidateName(alone), UdmfName.Validate(alone));
				Assert.Equal(UniValue.ValidateName(after), UdmfName.Validate(after));
			}

			Random rng = new Random(4404);
			string pool = "abcXYZ_09 -.\tİıßéİK";
			for(int i = 0; i < 10000; i++)
			{
				char[] chars = new char[rng.Next(0, 12)];
				for(int k = 0; k < chars.Length; k++) chars[k] = rng.Next(4) == 0 ? (char)rng.Next(0, 0x3000) : pool[rng.Next(pool.Length)];
				string s = new string(chars);
				Assert.Equal(UniValue.ValidateName(s), UdmfName.Validate(s));
			}
		}
	}
}
