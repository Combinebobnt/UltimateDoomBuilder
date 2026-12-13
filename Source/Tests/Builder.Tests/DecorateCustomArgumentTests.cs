using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Data.Scripting;
using CodeImp.DoomBuilder.ZDoom;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Builder.Tests
{
	// Other tests in this collection swap General.Map in and out
	[Collection("GeneralStatics")]
	public class DecorateCustomArgumentTests
	{
		private static DecorateParser Parse(string source, out bool result)
		{
			var parser = new DecorateParser(new Dictionary<string, ActorStructure>()) { NoWarnings = true };

			// Parse() files actors under this resource, and its constructor needs a real DataReader
			var resource = (ScriptResource)RuntimeHelpers.GetUninitializedObject(typeof(ScriptResource));
			typeof(ScriptResource).GetField("entries", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(resource, new HashSet<string>());
			parser.ScriptResources[string.Empty] = resource;

			var stream = new MemoryStream(source.Select(c => (byte)c).ToArray());
			var data = new TextResourceData(stream, new DataLocation(DataLocation.RESOURCE_DIRECTORY, "test", false, false, false, new List<string>()), "DECORATE");
			result = parser.Parse(data, true);
			return parser;
		}

		[Fact]
		public void ArgComments_WithNoMapOpen_ParseIntoArguments()
		{
			// A resource scan before a map is open parses actors like this one
			Assert.Null(General.Map);

			string source = "actor Marker 12345\n{\n"
				+ "\t//$Arg0 \"Amount\"\n"
				+ "\t//$Arg0Type 11\n"
				+ "\t//$Arg0Enum \"keys\"\n"
				+ "\t//$Arg0Default 3\n"
				+ "\t//$Arg1 \"Mode\"\n"
				+ "\t//$Arg1Enum { 0 = \"Off\"; 1 = \"On\"; }\n"
				+ "\tStates { Spawn: TNT1 A -1\n Stop\n }\n}\n"
				+ "actor Last 12346 { }\n";
			DecorateParser parser = Parse(source, out bool result);

			Assert.True(result, parser.ErrorDescription);
			Assert.Contains("last", parser.AllActorsByClass.Keys);

			ActorStructure actor = parser.AllActorsByClass["marker"];
			ArgumentInfo first = actor.GetArgumentInfo(0);
			Assert.True(first.Used);
			Assert.Equal("Amount", first.Title);
			Assert.Equal(11, first.Type);
			Assert.Equal(3, (int)first.DefaultValue);
			Assert.Equal("Mode", actor.GetArgumentInfo(1).Title);
			Assert.Null(actor.GetArgumentInfo(2));
		}
	}
}
