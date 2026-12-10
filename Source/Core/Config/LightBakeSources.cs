#region ================== Namespaces

using System.Collections.Generic;

#endregion

namespace CodeImp.DoomBuilder.Config
{
	// The things Bake Light into Textures reads as light: ZDRay's point light, spotlight and ZDRayInfo.
	// Zandronum spawns a thing only on a skill it has a flag for, so a source with none never appears in game.
	public static class LightBakeSources
	{
		public const string SKILL_GROUP = "skills";
		private static readonly HashSet<int> TYPES = new HashSet<int> { 9876, 9881, 9890 };

		// A bake source in a configuration that bakes light into textures
		public static bool IsSource(GameConfiguration config, int type)
		{
			return config != null && config.LightTextureBaking && TYPES.Contains(type);
		}

		// A bake source type, whatever the configuration
		public static bool IsSourceType(int type) { return TYPES.Contains(type); }

		// The configuration's skill flags, the "skills" group of its thingflagscompare
		public static ICollection<string> SkillFlags(GameConfiguration config)
		{
			ThingFlagsCompareGroup group;
			return config != null && config.ThingFlagsCompare.TryGetValue(SKILL_GROUP, out group) ? (ICollection<string>)group.Flags.Keys : new string[0];
		}

		// The skill flags set among a thing's flags; empty when it never spawns
		public static List<string> SkillFlagsSet(IDictionary<string, bool> flags, IEnumerable<string> skillflags)
		{
			List<string> set = new List<string>();
			bool value;
			foreach(string f in skillflags)
				if(flags.TryGetValue(f, out value) && value) set.Add(f);
			return set;
		}

		// Clears the skill flags only; game mode and other flags stay. The caller has made the undo step.
		public static void ClearSkillFlags(Map.Thing t, GameConfiguration config)
		{
			foreach(string f in SkillFlagsSet(t.GetFlags(), SkillFlags(config))) t.SetFlag(f, false);
		}
	}
}
