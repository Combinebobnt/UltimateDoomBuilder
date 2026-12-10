#region ================== Namespaces

using System.Collections.Generic;
using System.Threading;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// Light bake sources only light the bake; one with a skill flag also spawns in Zandronum as an unknown thing
	[ErrorChecker("Check light bake sources", true, 50)]
	public class CheckLightBakeSources : ErrorChecker
	{
		#region ================== Constants

		private const int PROGRESS_STEP = 10;

		#endregion

		#region ================== Properties

		public override bool SkipCheck { get { return !General.Map.Config.LightTextureBaking; } }

		#endregion

		#region ================== Constructor / Destructor

		public CheckLightBakeSources()
		{
			SetTotalProgress(General.Map.Map.Things.Count / PROGRESS_STEP);
		}

		#endregion

		#region ================== Methods

		// The skill flags that make a light bake source spawn in game; null for other things or none set
		public static List<string> SpawningFlags(Thing t, ICollection<string> skillflags)
		{
			if(!LightBakeSources.IsSource(General.Map.Config, t.Type)) return null;
			List<string> set = LightBakeSources.SkillFlagsSet(t.GetFlags(), skillflags);
			return set.Count > 0 ? set : null;
		}

		public override void Run()
		{
			int progress = 0;
			int stepprogress = 0;
			ICollection<string> skillflags = LightBakeSources.SkillFlags(General.Map.Config);

			foreach(Thing t in General.Map.Map.Things)
			{
				List<string> set = SpawningFlags(t, skillflags);
				if(set != null) SubmitResult(new ResultLightBakeSourceSpawns(t, set));

				// Handle thread interruption
				try { Thread.Sleep(0); } catch(ThreadInterruptedException) { return; }

				if((++progress / PROGRESS_STEP) > stepprogress)
				{
					stepprogress = (progress / PROGRESS_STEP);
					AddProgress(1);
				}
			}
		}

		#endregion
	}
}
