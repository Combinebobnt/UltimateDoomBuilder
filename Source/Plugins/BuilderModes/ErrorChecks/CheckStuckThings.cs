
#region ================== Copyright (c) 2007 Pascal vd Heiden

/*
 * Copyright (c) 2007 Pascal vd Heiden, www.codeimp.com
 * This program is released under GNU General Public License
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 */

#endregion

#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Config;
using System.Threading;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	[ErrorChecker("Check stuck things", true, 1000)]
	public class CheckStuckThings : ErrorChecker
	{
		#region ================== Constants

		private const int PROGRESS_STEP = 10;

		#endregion

		#region ================== Constructor / Destructor

		// Constructor
		public CheckStuckThings()
		{
			// Total progress is done when all things are checked
			SetTotalProgress(General.Map.Map.Things.Count / PROGRESS_STEP);
		}
		
		#endregion
		
		#region ================== Methods
		
		// This runs the check
		public override void Run()
		{
			BlockMap<BlockEntry> blockmap = BuilderPlug.Me.ErrorCheckForm.BlockMap;
			StuckRules rules = StuckRules.FromMap();
			int progress = 0;
			int stepprogress = 0;
			Dictionary<Thing, HashSet<Thing>> processedthingpairs = new Dictionary<Thing, HashSet<Thing>>(); //mxd

			// Go for all the things
			foreach(Thing t in General.Map.Map.Things)
			{
				ThingTypeInfo info = General.Map.Data.GetThingInfo(t.Type);
				bool stuck = false;

				// mxd. Each pair of things is compared once
				Func<Thing, bool> skipother = ot => processedthingpairs.ContainsKey(t) && processedthingpairs[t].Contains(ot);
				Action<Thing> visitedother = ot =>
				{
					if(!processedthingpairs.ContainsKey(t)) processedthingpairs.Add(t, new HashSet<Thing>());
					if(!processedthingpairs.ContainsKey(ot)) processedthingpairs.Add(ot, new HashSet<Thing>());
					processedthingpairs[t].Add(ot);
					processedthingpairs[ot].Add(t);
				};

				foreach(StuckHit hit in ThingPlacementCheck.FindStuck(t, blockmap, rules, false, skipother, visitedother))
				{
					stuck = true;
					if(hit.Line != null) SubmitResult(new ResultStuckThingInLine(t, hit.Line));
					else SubmitResult(new ResultStuckThingInThing(t, hit.Other));
				}

				// Check this thing for being outside the map?
				if(!stuck && info.ErrorCheck >= ThingTypeInfo.THING_ERROR_INSIDE) 
				{
					// Get the nearest line to see if the thing is outside the map
					bool outside;
					Linedef l = General.Map.Map.NearestLinedef(t.Position);
					if(l.SideOfLine(t.Position) <= 0) 
					{
						outside = (l.Front == null);
					} 
					else 
					{
						outside = (l.Back == null);
					}

					// Outside the map?
					if(outside) 
					{
						// Make result
						SubmitResult(new ResultThingOutside(t));
					}
				}
				
				// Handle thread interruption
				try { Thread.Sleep(0); }
				catch(ThreadInterruptedException) { return; }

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
