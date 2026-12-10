#region ================== Namespaces

using System.Collections.Generic;
using System.Threading;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	[ErrorChecker("Check unused things", true, 50)]
	public class CheckUnusedThings : ErrorChecker
	{
		#region ================== Constants

		private const int PROGRESS_STEP = 10;

		#endregion

		#region ================== Constructor / Destructor

		public CheckUnusedThings()	
		{
			// Total progress is done when all things are checked
			SetTotalProgress(General.Map.Map.Things.Count / PROGRESS_STEP);
		}

		#endregion

		#region ================== Methods

		// The flag groups a thing is missing to show up in game, or null when it shows up (or is a light bake source,
		// meant to have no skill flags: Check light bake sources covers those)
		public static string MissingFlags(Thing t)
		{
			if(LightBakeSources.IsSource(General.Map.Config, t.Type)) return null;
			HashSet<string> activeflags = new HashSet<string>();
			foreach(KeyValuePair<string, bool> group in t.GetFlags())
				if(group.Value) activeflags.Add(group.Key);
			List<string> warnings = ThingFlagsCompare.CheckFlags(activeflags);
			return warnings.Count > 0 ? string.Join(" ", warnings.ToArray()) : null;
		}

		// This runs the check
		public override void Run() 
		{
			int progress = 0;
			int stepprogress = 0;

			// Go for all things
			foreach(Thing t in General.Map.Map.Things)
			{
				string missing = MissingFlags(t);
				if(missing != null) SubmitResult(new ResultUnusedThing(t, missing));

				// Handle thread interruption
				try { Thread.Sleep(0); } catch(ThreadInterruptedException) { return; }

				// We are making progress!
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
