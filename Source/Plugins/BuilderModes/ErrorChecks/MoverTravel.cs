#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public enum MoverKind { Door, Lift }

	public enum MoverMode
	{
		DoorRaise, DoorOpen, DoorClose, DoorCloseWaitOpen,
		LiftDownWaitUp, LiftDownToNearest, LiftUpNearest, LiftUpHighest,
		LiftUpByValue, LiftDownByValue, LiftPerpetual,
		NonMover
	}

	[Flags]
	public enum RevealedPart { None = 0, Upper = 1, Lower = 2 }

	// One classified door or lift action, with its argument values already read
	public struct MoverAction
	{
		public MoverMode Mode;
		public int Amount; // lip for the to-floor lifts, distance for the by-value ones (map units)
		public bool Manual; // acts on the activating line's back sector whatever the tag
		public int TagArg; // -1: the line's tag (Doom format), else the args index holding the sector tag

		public MoverKind Kind { get { return Mode <= MoverMode.DoorCloseWaitOpen ? MoverKind.Door : MoverKind.Lift; } }

		public MoverAction(MoverMode mode, int amount, bool manual, int tagarg)
		{
			Mode = mode;
			Amount = amount;
			Manual = manual;
			TagArg = tagarg;
		}
	}

	// What the classifier needs to know about one action number, read from the game configuration
	public sealed class MoverActionInfo
	{
		public string Id = "";
		public string Category = "";
		public string Prefix = "";
		public string Title = "";
		public string GeneralizedTitle; // null unless the number is in a generalized range
	}

	// Which actions move a sector as a door or lift, and how far
	public static class MoverClassifier
	{
		// Doom-format lift-category numbers that are not down-wait-up (from UZDoom's xlat/base.txt and strife.txt)
		private static readonly Dictionary<int, MoverAction?> doomlifts = new Dictionary<int, MoverAction?>
		{
			{ 143, new MoverAction(MoverMode.LiftUpByValue, 24, false, -1) },
			{ 148, new MoverAction(MoverMode.LiftUpByValue, 24, false, -1) },
			{ 144, new MoverAction(MoverMode.LiftUpByValue, 32, false, -1) },
			{ 149, new MoverAction(MoverMode.LiftUpByValue, 32, false, -1) },
			{ 155, new MoverAction(MoverMode.LiftUpNearest, 0, false, -1) },
			{ 184, new MoverAction(MoverMode.LiftUpNearest, 0, false, -1) },
			{ 162, new MoverAction(MoverMode.LiftPerpetual, 0, false, -1) },
			{ 181, new MoverAction(MoverMode.LiftPerpetual, 0, false, -1) },
			{ 163, new MoverAction(MoverMode.NonMover, 0, false, -1) },
			{ 182, new MoverAction(MoverMode.NonMover, 0, false, -1) },
			// Floor toggles and elevators are not handled
			{ 211, null }, { 212, null },
			{ 227, null }, { 228, null }, { 229, null }, { 230, null },
			{ 231, null }, { 232, null }, { 233, null }, { 234, null },
			{ 235, null }, { 236, null }, { 237, null }, { 238, null },
		};

		public static MoverAction? Classify(MoverActionInfo info, int action, int[] args, bool argsformat)
		{
			if(info == null || action <= 0) return null;

			if(argsformat) return ClassifyById(info.Id ?? "", args);
			if(info.GeneralizedTitle != null) return ClassifyGeneralized(info.GeneralizedTitle, action);
			return ClassifyDoom(info, action);
		}

		private static MoverAction? ClassifyById(string id, int[] args)
		{
			int Arg(int i) { return args != null && i < args.Length ? args[i] : 0; }

			switch(id.ToLowerInvariant())
			{
				case "door_raise":
				case "door_waitraise": return new MoverAction(MoverMode.DoorRaise, 0, false, 0);
				case "door_open": return new MoverAction(MoverMode.DoorOpen, 0, false, 0);
				case "door_close":
				case "door_waitclose": return new MoverAction(MoverMode.DoorClose, 0, false, 0);
				case "door_closewaitopen": return new MoverAction(MoverMode.DoorCloseWaitOpen, 0, false, 0);
				case "door_lockedraise": return new MoverAction(Arg(2) != 0 ? MoverMode.DoorRaise : MoverMode.DoorOpen, 0, false, 0);
				case "generic_door":
				{
					MoverMode mode;
					switch(Arg(2) & 63)
					{
						case 0: mode = MoverMode.DoorRaise; break;
						case 1: mode = MoverMode.DoorOpen; break;
						case 2: mode = MoverMode.DoorCloseWaitOpen; break;
						case 3: mode = MoverMode.DoorClose; break;
						default: return null;
					}
					// Bit 128 makes arg0 a light tag and the door acts on the back sector
					return new MoverAction(mode, 0, (Arg(2) & 128) != 0, 0);
				}

				case "plat_downwaitupstay": return new MoverAction(MoverMode.LiftDownWaitUp, 8, false, 0);
				case "plat_downwaitupstaylip": return new MoverAction(MoverMode.LiftDownWaitUp, Arg(3), false, 0);
				case "plat_downbyvalue": return new MoverAction(MoverMode.LiftDownByValue, Arg(3) * 8, false, 0);
				case "plat_upbyvalue": return new MoverAction(MoverMode.LiftUpByValue, Arg(3) * 8, false, 0);
				case "plat_upbyvaluestaytx": return new MoverAction(MoverMode.LiftUpByValue, Arg(2) * 8, false, 0);
				case "plat_upwaitdownstay": return new MoverAction(MoverMode.LiftUpHighest, 0, false, 0);
				case "plat_upnearestwaitdownstay":
				case "plat_raiseandstaytx0": return new MoverAction(MoverMode.LiftUpNearest, 0, false, 0);
				case "plat_perpetualraise": return new MoverAction(MoverMode.LiftPerpetual, 8, false, 0);
				case "plat_perpetualraiselip": return new MoverAction(MoverMode.LiftPerpetual, Arg(3), false, 0);
				case "plat_stop": return new MoverAction(MoverMode.NonMover, 0, false, 0);
				case "generic_lift":
					switch(Arg(3))
					{
						case 1: return new MoverAction(MoverMode.LiftDownWaitUp, 0, false, 0);
						case 2: return new MoverAction(MoverMode.LiftDownToNearest, 0, false, 0);
						case 3: return null; // to the lowest neighbour ceiling: not handled
						case 4: return new MoverAction(MoverMode.LiftPerpetual, 0, false, 0);
						default: return new MoverAction(MoverMode.LiftUpByValue, Arg(4) * 8, false, 0);
					}

				default: return null; // Door_Animated, Plat_ToggleCeiling and everything outside the families
			}
		}

		// Boom generalized doors, locked doors and lifts; triggers 6 and 7 are manual (D1, DR)
		private static MoverAction? ClassifyGeneralized(string title, int action)
		{
			bool manual = (action & 7) >= 6;
			switch(title.ToLowerInvariant())
			{
				case "door":
					switch((action & 0x60) >> 5)
					{
						case 0: return new MoverAction(MoverMode.DoorRaise, 0, manual, -1);
						case 1: return new MoverAction(MoverMode.DoorOpen, 0, manual, -1);
						case 2: return new MoverAction(MoverMode.DoorCloseWaitOpen, 0, manual, -1);
						default: return new MoverAction(MoverMode.DoorClose, 0, manual, -1);
					}
				case "locked door":
					return new MoverAction((action & 0x20) != 0 ? MoverMode.DoorOpen : MoverMode.DoorRaise, 0, manual, -1);
				case "lift":
					switch((action & 0x300) >> 8)
					{
						case 0: return new MoverAction(MoverMode.LiftDownWaitUp, 0, manual, -1);
						case 1: return new MoverAction(MoverMode.LiftDownToNearest, 0, manual, -1);
						case 2: return null; // to the lowest neighbour ceiling: not handled
						default: return new MoverAction(MoverMode.LiftPerpetual, 0, manual, -1);
					}
				default: return null;
			}
		}

		private static MoverAction? ClassifyDoom(MoverActionInfo info, int action)
		{
			string category = (info.Category ?? "").ToLowerInvariant();
			bool manual = (info.Prefix ?? "").StartsWith("D", StringComparison.OrdinalIgnoreCase);
			string title = (info.Title ?? "").ToLowerInvariant();

			if(category == "door")
			{
				// Strife's split and sliding doors move differently
				if(title.Contains("split") || title.Contains("sliding")) return null;
				MoverMode mode;
				if(title.Contains("close wait open") || title.Contains("close stay open")) mode = MoverMode.DoorCloseWaitOpen;
				else if(title.StartsWith("door close")) mode = MoverMode.DoorClose;
				else if(title.Contains("stay")) mode = MoverMode.DoorOpen;
				else mode = MoverMode.DoorRaise;
				return new MoverAction(mode, 0, manual, -1);
			}

			if(category == "lift" || category == "platform")
			{
				if(doomlifts.TryGetValue(action, out MoverAction? special)) return special;
				return new MoverAction(MoverMode.LiftDownWaitUp, 0, manual, -1);
			}

			return null;
		}
	}

	// The heights a sector's floor and ceiling pass through while its doors and lifts run
	public sealed class SectorTravel
	{
		public int FloorMin, FloorMax, CeilMin, CeilMax;
		public bool IsDoor, IsLift;
		public readonly HashSet<string> Keys = new HashSet<string>();

		public SectorTravel(Sector s)
		{
			FloorMin = FloorMax = s.FloorHeight;
			CeilMin = CeilMax = s.CeilHeight;
		}

		public void Floor(int z) { FloorMin = Math.Min(FloorMin, z); FloorMax = Math.Max(FloorMax, z); }
		public void Ceil(int z) { CeilMin = Math.Min(CeilMin, z); CeilMax = Math.Max(CeilMax, z); }

		// Same movers on both: one shared tag among others still lets the other tag's action move one alone
		public bool MovesTogether(SectorTravel other)
		{
			return other != null && Keys.SetEquals(other.Keys);
		}

		public string Describe(MoverKind kind)
		{
			return kind == MoverKind.Door ? "ceiling " + CeilMin + " to " + CeilMax : "floor " + FloorMin + " to " + FloorMax;
		}
	}

	// A wall part shown only while a door or lift moves, and the sector whose movement shows it
	public struct RevealedResult
	{
		public RevealedPart Parts;
		public Sector UpperCause, LowerCause;
	}

	// The sector answers the model can't read from the map itself without a game configuration
	public sealed class MoverEnvironment
	{
		public Func<Sector, bool> SkyCeiling = s => false;
		public Func<Sector, bool> SkyFloor = s => false;
		public Func<Sector, bool> Excluded = s => false; // sloped, 3D floor control or target
	}

	public static class MoverTravel
	{
		public static Dictionary<Sector, SectorTravel> Collect(MapSet map, Func<int, int[], MoverAction?> classify, bool argsformat)
		{
			// Each sector's actions first: ranges read neighbours' rest heights, never their travel
			Dictionary<Sector, List<MoverAction>> actions = new Dictionary<Sector, List<MoverAction>>();
			Dictionary<Sector, SectorTravel> result = new Dictionary<Sector, SectorTravel>();

			void Add(Sector s, MoverAction a, string key)
			{
				if(!result.TryGetValue(s, out SectorTravel t))
				{
					t = new SectorTravel(s);
					result.Add(s, t);
					actions.Add(s, new List<MoverAction>());
				}
				actions[s].Add(a);
				t.Keys.Add(key);
				if(a.Kind == MoverKind.Door) t.IsDoor = true; else t.IsLift = true;
			}

			foreach(Linedef ld in map.Linedefs)
			{
				if(ld.Action <= 0) continue;
				MoverAction? c = classify(ld.Action, ld.Args);
				if(c == null || c.Value.Mode == MoverMode.NonMover) continue;
				MoverAction a = c.Value;

				int tag = a.TagArg < 0 ? ld.Tag : (a.TagArg < ld.Args.Length ? ld.Args[a.TagArg] : 0);
				if(a.Manual || (tag == 0 && argsformat))
				{
					// Tag 0 in args formats and manual actions run on the back sector, as UZDoom's tag iterator does
					if(ld.Back != null && ld.Back.Sector != null) Add(ld.Back.Sector, a, "L" + ld.Index);
				}
				else if(tag != 0)
				{
					AddTagged(map, tag, a, Add);
				}
			}

			if(argsformat)
			{
				foreach(Thing t in map.Things)
				{
					if(t.Action <= 0) continue;
					MoverAction? c = classify(t.Action, t.Args);
					if(c == null || c.Value.Mode == MoverMode.NonMover || c.Value.Manual) continue;
					int tag = c.Value.TagArg >= 0 && c.Value.TagArg < t.Args.Length ? t.Args[c.Value.TagArg] : 0;
					if(tag != 0) AddTagged(map, tag, c.Value, Add); // no line means no back sector for tag 0
				}
			}

			foreach(KeyValuePair<Sector, SectorTravel> kv in result)
				foreach(MoverAction a in actions[kv.Key]) Apply(kv.Key, a, kv.Value);

			return result;
		}

		private static void AddTagged(MapSet map, int tag, MoverAction a, Action<Sector, MoverAction, string> add)
		{
			foreach(Sector s in map.Sectors)
				if(s.Tags.Contains(tag)) add(s, a, "T" + tag);
		}

		// Targets from UZDoom's a_doors.cpp (SpawnDoor) and a_plats.cpp (EV_DoPlat)
		private static void Apply(Sector s, MoverAction a, SectorTravel t)
		{
			int f = s.FloorHeight, c = s.CeilHeight;
			NeighbourHeights n = new NeighbourHeights(s);
			int top = n.Any ? n.LowestCeil - 4 : c;

			switch(a.Mode)
			{
				case MoverMode.DoorRaise: t.Ceil(f); t.Ceil(top); break;
				case MoverMode.DoorOpen: t.Ceil(top); break;
				case MoverMode.DoorClose:
				case MoverMode.DoorCloseWaitOpen: t.Ceil(f); break;

				case MoverMode.LiftDownWaitUp: if(n.Any) t.Floor(Math.Min(f, n.LowestFloor + a.Amount)); break;
				case MoverMode.LiftDownToNearest: t.Floor(n.NextLowerFloor(f) + a.Amount); break;
				case MoverMode.LiftUpNearest: t.Floor(Math.Max(f, n.NextHigherFloor(f))); break;
				case MoverMode.LiftUpHighest: if(n.Any) t.Floor(Math.Max(f, n.HighestFloor)); break;
				case MoverMode.LiftUpByValue: t.Floor(f + a.Amount); break;
				case MoverMode.LiftDownByValue: t.Floor(f - a.Amount); break;
				case MoverMode.LiftPerpetual:
					if(n.Any)
					{
						t.Floor(Math.Min(f, n.LowestFloor + a.Amount));
						t.Floor(Math.Max(f, n.HighestFloor));
					}
					break;
			}
		}

		private sealed class NeighbourHeights
		{
			public readonly bool Any;
			public readonly int LowestCeil = int.MaxValue, LowestFloor = int.MaxValue, HighestFloor = int.MinValue;
			private readonly List<int> floors = new List<int>();

			public NeighbourHeights(Sector s)
			{
				foreach(Sidedef sd in s.Sidedefs)
				{
					if(sd.Other == null || sd.Other.Sector == null || sd.Other.Sector == s) continue;
					Sector o = sd.Other.Sector;
					Any = true;
					LowestCeil = Math.Min(LowestCeil, o.CeilHeight);
					LowestFloor = Math.Min(LowestFloor, o.FloorHeight);
					HighestFloor = Math.Max(HighestFloor, o.FloorHeight);
					floors.Add(o.FloorHeight);
				}
			}

			// Like UZDoom's FindNextHighestFloor/FindNextLowestFloor: the own height when there is none
			public int NextHigherFloor(int z)
			{
				int best = int.MaxValue;
				foreach(int h in floors) if(h > z && h < best) best = h;
				return best == int.MaxValue ? z : best;
			}

			public int NextLowerFloor(int z)
			{
				int best = int.MinValue;
				foreach(int h in floors) if(h < z && h > best) best = h;
				return best == int.MinValue ? z : best;
			}
		}

		// Parts of this side that some moment of travel shows, for a two-sided line between sectors A (this side) and B
		public static RevealedResult Revealed(Sidedef side, IReadOnlyDictionary<Sector, SectorTravel> travel, MoverEnvironment env)
		{
			RevealedResult r = new RevealedResult();
			if(side.Other == null || side.Sector == null || side.Other.Sector == null) return r;
			Sector a = side.Sector, b = side.Other.Sector;
			if(a == b) return r;

			travel.TryGetValue(a, out SectorTravel ta);
			travel.TryGetValue(b, out SectorTravel tb);
			if(ta == null && tb == null) return r;
			if(ta != null && ta.MovesTogether(tb)) return r;
			if(env.Excluded(a) || env.Excluded(b)) return r;

			int aFloorMin = ta != null ? ta.FloorMin : a.FloorHeight;
			int aCeilMax = ta != null ? ta.CeilMax : a.CeilHeight;
			int bFloorMax = tb != null ? tb.FloorMax : b.FloorHeight;
			int bCeilMin = tb != null ? tb.CeilMin : b.CeilHeight;

			if(bFloorMax > aFloorMin && !env.SkyFloor(b))
			{
				r.Parts |= RevealedPart.Lower;
				r.LowerCause = tb != null && tb.FloorMax > a.FloorHeight ? b : a;
			}

			if(bCeilMin < aCeilMax && !env.SkyCeiling(b))
			{
				r.Parts |= RevealedPart.Upper;
				r.UpperCause = tb != null && tb.CeilMin < a.CeilHeight ? b : a;
			}

			return r;
		}

		// A revealed part is reported only where no at-rest check or exemption already covers it
		public static bool ShouldReportRevealed(bool textureempty, bool requiredatrest, bool reportedbyfloorhelper, bool exempt)
		{
			return textureempty && !requiredatrest && !reportedbyfloorhelper && !exempt;
		}

		// One-sided lines of pass-through door sectors whose middle texture is pegged to the moving ceiling.
		// A door bordering one sector only is a monster closet, whose walls are not tracks.
		public static List<Linedef> DoorTracks(IReadOnlyDictionary<Sector, SectorTravel> travel, MoverEnvironment env, Func<Linedef, bool> lowerunpegged)
		{
			List<Linedef> lines = new List<Linedef>();
			HashSet<Linedef> seen = new HashSet<Linedef>();
			foreach(KeyValuePair<Sector, SectorTravel> kv in travel)
			{
				if(!kv.Value.IsDoor || env.Excluded(kv.Key) || CountNeighbours(kv.Key) < 2) continue;
				foreach(Sidedef sd in kv.Key.Sidedefs)
				{
					if(sd.Other != null || !HasTexture(sd.MiddleTexture)) continue;
					if(!lowerunpegged(sd.Line) && seen.Add(sd.Line)) lines.Add(sd.Line);
				}
			}
			return lines;
		}

		// Upper parts facing a door that are upper unpegged, so the face stays still while the door moves
		public static List<Sidedef> DoorFaces(IReadOnlyDictionary<Sector, SectorTravel> travel, MoverEnvironment env, Func<Linedef, bool> upperunpegged)
		{
			List<Sidedef> faces = new List<Sidedef>();
			HashSet<Sidedef> seen = new HashSet<Sidedef>();
			foreach(KeyValuePair<Sector, SectorTravel> kv in travel)
			{
				if(!kv.Value.IsDoor || env.Excluded(kv.Key)) continue;
				foreach(Sidedef sd in kv.Key.Sidedefs)
				{
					Sidedef face = sd.Other;
					if(face == null || face.Sector == null || face.Sector == kv.Key) continue;
					if(travel.TryGetValue(face.Sector, out SectorTravel ft) && ft.MovesTogether(kv.Value)) continue;
					if(!HasTexture(face.HighTexture) || !upperunpegged(face.Line) || ContinuesWall(face)) continue;
					if(seen.Add(face)) faces.Add(face);
				}
			}
			return faces;
		}

		private static int CountNeighbours(Sector s)
		{
			HashSet<Sector> others = new HashSet<Sector>();
			foreach(Sidedef sd in s.Sidedefs)
				if(sd.Other != null && sd.Other.Sector != null && sd.Other.Sector != s) others.Add(sd.Other.Sector);
			return others.Count;
		}

		// A face textured like a one-sided wall at either end is a door disguised as that wall, unpegged to line up with it
		private static bool ContinuesWall(Sidedef face)
		{
			foreach(Vertex v in new[] { face.Line.Start, face.Line.End })
				foreach(Linedef ld in v.Linedefs)
					if(ld != face.Line && ld.Back == null && ld.Front != null && ld.Front.MiddleTexture == face.HighTexture) return true;
			return false;
		}

		// The most used texture on the same part of the other sides around the moving sector, else this side's other part, else null
		public static string NeighbourTexture(Sidedef side, SidedefPart part, Sector mover)
		{
			Dictionary<string, int> counts = new Dictionary<string, int>();
			HashSet<Sidedef> seen = new HashSet<Sidedef>();
			foreach(Sidedef own in mover.Sidedefs)
			{
				foreach(Sidedef sd in new[] { own, own.Other })
				{
					if(sd == null || sd == side || !seen.Add(sd)) continue;
					string name = part == SidedefPart.Upper ? sd.HighTexture : sd.LowTexture;
					if(!HasTexture(name)) continue;
					counts.TryGetValue(name, out int n);
					counts[name] = n + 1;
				}
			}

			string best = null;
			foreach(KeyValuePair<string, int> kv in counts)
				if(best == null || kv.Value > counts[best] || (kv.Value == counts[best] && string.CompareOrdinal(kv.Key, best) < 0)) best = kv.Key;
			if(best != null) return best;

			string other = part == SidedefPart.Upper ? side.LowTexture : side.HighTexture;
			return HasTexture(other) ? other : null;
		}

		private static bool HasTexture(string name)
		{
			return !string.IsNullOrEmpty(name) && name != "-";
		}
	}
}
