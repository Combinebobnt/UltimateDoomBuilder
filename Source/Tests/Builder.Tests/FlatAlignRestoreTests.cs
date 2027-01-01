using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Types;

namespace Builder.Tests
{
	public class FlatAlignRestoreTests
	{
		private static readonly string[] Names = { "rotationfloor", "xscalefloor", "yscalefloor", "xpanningfloor", "ypanningfloor" };

		private static void Preview(UniFields fields)
		{
			foreach(string name in Names) fields[name] = new UniValue(UniversalType.Float, 5120.0);
		}

		[Fact]
		public void RestorePreservesPresenceOrderTypesAndExactValues()
		{
			var fields = new UniFields();
			fields[Names[4]] = new UniValue(UniversalType.Float, -12.125);
			fields["other"] = new UniValue(UniversalType.Integer, 3);
			fields[Names[3]] = new UniValue(UniversalType.Integer, 7);
			var keys = fields.Keys.ToArray();
			var snapshot = FlatAlignMode.CaptureFields(fields, Names);
			fields[Names[3]].Value = 42;
			Preview(fields);
			FlatAlignMode.RestoreFields(fields, Names, snapshot);
			Assert.Equal(keys, fields.Keys.ToArray());
			Assert.Equal(3, fields["other"].Value);
			Assert.Equal((int)UniversalType.Integer, fields[Names[3]].Type);
			Assert.Equal(7, fields[Names[3]].Value);
			Assert.Equal((int)UniversalType.Float, fields[Names[4]].Type);
			Assert.Equal(-12.125, fields[Names[4]].Value);
		}

		[Fact]
		public void AcceptWritesInTheSameOrderAsPreview()
		{
			var fields = new UniFields();
			fields["other"] = new UniValue(UniversalType.Integer, 3);
			var snapshot = FlatAlignMode.CaptureFields(fields, Names);
			Preview(fields);
			var keys = fields.Keys.ToArray();
			FlatAlignMode.RestoreFields(fields, Names, snapshot);
			Assert.Single(fields);
			Preview(fields);
			Assert.Equal(keys, fields.Keys.ToArray());
		}
	}
}
