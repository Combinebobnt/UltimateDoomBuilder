using CodeImp.DoomBuilder.Collab;
using CodeImp.DoomBuilder.Map;
using System.Reflection;

namespace Builder.Tests
{
	public class CollabFieldPolicyTests
	{
		// Every instance field of the element classes and their bases, plus the custom field classes
		internal static List<string> ElementFields()
		{
			const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
			List<string> found = new List<string>();
			foreach(Type t in CollabTest.ElementTypes)
				for(Type? b = t; b != null && b != typeof(object); b = b.BaseType)
					foreach(FieldInfo f in b.GetFields(flags))
						if(!found.Contains(b.Name + "." + f.Name)) found.Add(b.Name + "." + f.Name);
			foreach(Type t in new[] { typeof(UniFields), typeof(UniValue) })
				foreach(FieldInfo f in t.GetFields(flags)) found.Add(t.Name + "." + f.Name);
			return found;
		}

		[Fact]
		public void EveryElementFieldIsClassified()
		{
			List<string> found = ElementFields();
			List<string> missing = found.Where(k => !ImageFieldPolicy.Fields.ContainsKey(k)).ToList();
			List<string> stale = ImageFieldPolicy.Fields.Keys.Where(k => !found.Contains(k)).ToList();
			string message = "";
			foreach(string k in missing) message += "\nunclassified field, add to ImageFieldPolicy: { \"" + k + "\", X(\"<reason>\") }, or C(\"<slot>\") if the image carries it";
			foreach(string k in stale) message += "\nImageFieldPolicy names a field that no longer exists: " + k;
			Assert.True(missing.Count == 0 && stale.Count == 0, message);
		}

		[Fact]
		public void EveryEntryHasASlotOrAReason()
		{
			foreach(KeyValuePair<string, ImageFieldPolicy.Entry> e in ImageFieldPolicy.Fields)
			{
				if(e.Value.Captured) Assert.False(string.IsNullOrEmpty(e.Value.Slot), e.Key + " is captured with no slot");
				else Assert.False(string.IsNullOrEmpty(e.Value.Reason), e.Key + " is excluded with no reason");
			}
		}
	}
}
