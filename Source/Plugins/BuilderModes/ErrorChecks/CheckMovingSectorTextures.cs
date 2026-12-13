#region ================== Namespaces

using System.Collections.Generic;
using System.Threading;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	[ErrorChecker("Check doors and lifts (revealed textures, pegging)", true, 60)]
	public class CheckMovingSectorTextures : BaseCheckTextures
	{
		#region ================== Constants

		private const int PROGRESS_STEP = 1000;

		#endregion

		#region ================== Constructor / Destructor

		public CheckMovingSectorTextures() : base()
		{
		}

		#endregion

		#region ================== Methods

		public override void Run()
		{
			int progress = 0;
			int stepprogress = 0;
			bool argsformat = General.Map.HEXEN || General.Map.UDMF;

			Build3DFloorCache();

			Dictionary<int, MoverActionInfo> infos = new Dictionary<int, MoverActionInfo>();
			Dictionary<Sector, SectorTravel> travel = MoverTravel.Collect(General.Map.Map,
				(action, args) => MoverClassifier.Classify(GetInfo(infos, action), action, args, argsformat), argsformat);

			HashSet<Sector> excluded = FindExcludedSectors();
			MoverEnvironment env = new MoverEnvironment
			{
				SkyCeiling = s => s.HasSkyCeiling,
				SkyFloor = s => s.HasSkyFloor,
				Excluded = s => excluded.Contains(s),
			};

			if(travel.Count > 0)
			{
				foreach(Sidedef sd in General.Map.Map.Sidedefs)
				{
					if(sd.Other != null && (travel.ContainsKey(sd.Sector) || travel.ContainsKey(sd.Other.Sector)))
					{
						RevealedResult r = MoverTravel.Revealed(sd, travel, env);
						LinedefActionInfo own = sd.Line.Action > 0 ? General.Map.Config.GetLinedefActionInfo(sd.Line.Action) : null;

						if((r.Parts & RevealedPart.Upper) != 0 && MoverTravel.ShouldReportRevealed(
							sd.LongHighTexture == MapSet.EmptyLongName,
							sd.HighRequired() || sd.Line.HasSkyTransfer(),
							false,
							own != null && own.ErrorCheckerExemptions.IgnoreUpperTexture))
						{
							SubmitResult(new ResultRevealedTextureMissing(sd, SidedefPart.Upper, r.UpperCause, travel[r.UpperCause]));
						}

						if((r.Parts & RevealedPart.Lower) != 0 && MoverTravel.ShouldReportRevealed(
							sd.LongLowTexture == MapSet.EmptyLongName,
							sd.LowRequired(),
							ReportedByFloorHelpers(sd),
							own != null && own.ErrorCheckerExemptions.IgnoreLowerTexture))
						{
							SubmitResult(new ResultRevealedTextureMissing(sd, SidedefPart.Lower, r.LowerCause, travel[r.LowerCause]));
						}
					}

					try { Thread.Sleep(0); }
					catch(ThreadInterruptedException) { return; }

					if((++progress / PROGRESS_STEP) > stepprogress)
					{
						stepprogress = (progress / PROGRESS_STEP);
						AddProgress(1);
					}
				}

				string lowerflag = General.Map.Config.LowerUnpeggedFlag;
				string upperflag = General.Map.Config.UpperUnpeggedFlag;
				foreach(Linedef ld in MoverTravel.DoorTracks(travel, env, l => l.IsFlagSet(lowerflag)))
					SubmitResult(new ResultDoorTrackPegging(ld));
				foreach(Sidedef face in MoverTravel.DoorFaces(travel, env, l => l.IsFlagSet(upperflag)))
					SubmitResult(new ResultDoorFacePegging(face));
			}
		}

		private static MoverActionInfo GetInfo(Dictionary<int, MoverActionInfo> cache, int action)
		{
			if(cache.TryGetValue(action, out MoverActionInfo info)) return info;

			LinedefActionInfo li = General.Map.Config.GetLinedefActionInfo(action);
			info = new MoverActionInfo { Id = li.Id ?? "", Category = li.Category ?? "", Prefix = li.Prefix ?? "", Title = li.Name ?? "" };
			if(li.IsGeneralized)
			{
				GeneralizedCategory gc = General.Map.Config.GetGeneralizedActionCategory(action);
				info.GeneralizedTitle = gc != null ? gc.Title : "";
			}
			cache.Add(action, info);
			return info;
		}

		// The cases CheckMissingTextures already reports through its three floor action helpers
		private bool ReportedByFloorHelpers(Sidedef sd)
		{
			foreach(int tag in sd.Sector.Tags)
				if(tag > 0 && floorlowertolowest.RequiresTexture(sd, tag)) return true;
			foreach(int tag in sd.Other.Sector.Tags)
				if(tag > 0 && (floorraisetonexthigher.RequiresTexture(sd.Other, tag) || floorraisetohighest.RequiresTexture(sd.Other, tag))) return true;
			return false;
		}

		// Sloped sectors and 3D floor control and target sectors are skipped, never guessed
		private HashSet<Sector> FindExcludedSectors()
		{
			HashSet<Sector> result = new HashSet<Sector>();

			foreach(Sector s in General.Map.Map.Sectors)
			{
				if(s.FloorSlope.GetLengthSq() > 0 || s.CeilSlope.GetLengthSq() > 0) { result.Add(s); continue; }
				foreach(int tag in s.Tags)
					if(tag != 0 && sector3dfloors.ContainsKey(tag)) { result.Add(s); break; }
				if(s.Sidedefs.Count == 3)
				{
					foreach(Sidedef sd in s.Sidedefs)
					{
						if(!double.IsNaN(sd.Line.Start.ZFloor) || !double.IsNaN(sd.Line.Start.ZCeiling)) { result.Add(s); break; }
					}
				}
			}

			HashSet<int> tags3d = new HashSet<int>();
			foreach(Linedef ld in General.Map.Map.Linedefs)
			{
				if(ld.Action <= 0) continue;
				string id = (General.Map.Config.GetLinedefActionInfo(ld.Action).Id ?? "").ToLowerInvariant();
				if(id == "sector_set3dfloor") tags3d.Add(ld.Args[0]);
				if(id == "sector_set3dfloor" || id == "plane_align" || id == "plane_copy")
				{
					if(ld.Front != null && ld.Front.Sector != null) result.Add(ld.Front.Sector);
					if(id != "sector_set3dfloor" && ld.Back != null && ld.Back.Sector != null) result.Add(ld.Back.Sector);
				}
			}

			// Every 3D floor target, not only the flag combinations the texture cache records
			foreach(Sector s in General.Map.Map.Sectors)
				foreach(int tag in s.Tags)
					if(tag != 0 && tags3d.Contains(tag)) { result.Add(s); break; }

			return result;
		}

		#endregion
	}
}
