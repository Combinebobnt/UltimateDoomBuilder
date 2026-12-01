#region ================== Namespaces

using System;
using CodeImp.DoomBuilder.Editing;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public enum MapQueryKind
	{
		Things = 0,
		Linedefs = 1,
		Sidedefs = 2,
		Sectors = 3,
		Vertices = 4,
	}

	public enum MapQueryScope
	{
		WholeMap = 0,
		Selection = 1,
		InSelectedSectors = 2,
		VisibleThingsOnly = 3,
	}

	// Subjects of non-thing rules; thing rules use ThingsFilterRuleSubject
	public enum MapQuerySubject
	{
		Index = 0,
		Action = 1,
		Tag = 2,
		Arg = 3,
		Flag = 4,
		Activation = 5,
		Field = 6,
		FrontTexture = 7,
		BackTexture = 8,
		FrontSector = 9,
		BackSector = 10,
		Length = 11,
		OneSided = 12,
		UpperTexture = 13,
		MiddleTexture = 14,
		LowerTexture = 15,
		OffsetX = 16,
		OffsetY = 17,
		Effect = 18,
		FloorHeight = 19,
		CeilingHeight = 20,
		FloorFlat = 21,
		CeilingFlat = 22,
		AnyFlat = 23,
		Brightness = 24,
		X = 25,
		Y = 26,
		Referenced = 27,
		References = 28,
		CallsScriptNumber = 29,
		CallsScriptName = 30,
	}

	public enum MapQueryValueType
	{
		Number,
		Text,
		Bool,
		Field,
	}

	public static class MapQuerySubjects
	{
		#region ================== Tables

		public static readonly string[] TextureSlots = { "any", "upper", "middle", "lower" };
		public static readonly string[] TargetSlots = { "any", "sector", "line", "thing" };

		// Thing queries combine these with their ThingsFilterRules
		private static readonly MapQuerySubject[] ThingSubjects =
		{
			MapQuerySubject.Referenced, MapQuerySubject.References, MapQuerySubject.CallsScriptNumber, MapQuerySubject.CallsScriptName,
		};

		private static readonly MapQuerySubject[] LinedefSubjects =
		{
			MapQuerySubject.Index, MapQuerySubject.Action, MapQuerySubject.Tag, MapQuerySubject.Arg,
			MapQuerySubject.Flag, MapQuerySubject.Activation, MapQuerySubject.Field,
			MapQuerySubject.FrontTexture, MapQuerySubject.BackTexture,
			MapQuerySubject.FrontSector, MapQuerySubject.BackSector,
			MapQuerySubject.Length, MapQuerySubject.OneSided,
			MapQuerySubject.Referenced, MapQuerySubject.References, MapQuerySubject.CallsScriptNumber, MapQuerySubject.CallsScriptName,
		};

		private static readonly MapQuerySubject[] SidedefSubjects =
		{
			MapQuerySubject.Index, MapQuerySubject.UpperTexture, MapQuerySubject.MiddleTexture, MapQuerySubject.LowerTexture,
			MapQuerySubject.OffsetX, MapQuerySubject.OffsetY, MapQuerySubject.Field,
		};

		private static readonly MapQuerySubject[] SectorSubjects =
		{
			MapQuerySubject.Index, MapQuerySubject.Tag, MapQuerySubject.Effect,
			MapQuerySubject.FloorHeight, MapQuerySubject.CeilingHeight,
			MapQuerySubject.FloorFlat, MapQuerySubject.CeilingFlat, MapQuerySubject.AnyFlat,
			MapQuerySubject.Brightness, MapQuerySubject.Flag, MapQuerySubject.Field, MapQuerySubject.Referenced,
		};

		private static readonly MapQuerySubject[] VertexSubjects =
		{
			MapQuerySubject.Index, MapQuerySubject.X, MapQuerySubject.Y, MapQuerySubject.Field,
		};

		private static readonly ThingsFilterRuleOperator[] NumberOps =
		{
			ThingsFilterRuleOperator.IsOneOf, ThingsFilterRuleOperator.IsNotOneOf,
			ThingsFilterRuleOperator.Less, ThingsFilterRuleOperator.LessOrEqual,
			ThingsFilterRuleOperator.Greater, ThingsFilterRuleOperator.GreaterOrEqual,
		};

		private static readonly ThingsFilterRuleOperator[] TextOps =
		{
			ThingsFilterRuleOperator.Equals, ThingsFilterRuleOperator.NotEquals,
			ThingsFilterRuleOperator.Contains, ThingsFilterRuleOperator.Matches,
			ThingsFilterRuleOperator.Regex,
		};

		private static readonly ThingsFilterRuleOperator[] BoolOps = { ThingsFilterRuleOperator.IsTrue, ThingsFilterRuleOperator.IsFalse };

		private static readonly ThingsFilterRuleOperator[] FieldOps =
		{
			ThingsFilterRuleOperator.Exists, ThingsFilterRuleOperator.IsAbsent,
			ThingsFilterRuleOperator.Equals, ThingsFilterRuleOperator.NotEquals,
			ThingsFilterRuleOperator.Less, ThingsFilterRuleOperator.LessOrEqual,
			ThingsFilterRuleOperator.Greater, ThingsFilterRuleOperator.GreaterOrEqual,
			ThingsFilterRuleOperator.Contains, ThingsFilterRuleOperator.Regex,
		};

		#endregion

		#region ================== Methods

		public static MapQuerySubject[] SubjectsFor(MapQueryKind kind)
		{
			switch(kind)
			{
				case MapQueryKind.Linedefs: return LinedefSubjects;
				case MapQueryKind.Sidedefs: return SidedefSubjects;
				case MapQueryKind.Sectors: return SectorSubjects;
				case MapQueryKind.Vertices: return VertexSubjects;
				case MapQueryKind.Things: return ThingSubjects;
				default: return new MapQuerySubject[0];
			}
		}

		public static bool AppliesTo(MapQuerySubject s, MapQueryKind kind)
		{
			return Array.IndexOf(SubjectsFor(kind), s) >= 0;
		}

		public static MapQueryValueType ValueTypeOf(MapQuerySubject s)
		{
			switch(s)
			{
				case MapQuerySubject.Flag:
				case MapQuerySubject.OneSided:
				case MapQuerySubject.Referenced:
					return MapQueryValueType.Bool;

				case MapQuerySubject.Field:
					return MapQueryValueType.Field;

				case MapQuerySubject.FrontTexture:
				case MapQuerySubject.BackTexture:
				case MapQuerySubject.UpperTexture:
				case MapQuerySubject.MiddleTexture:
				case MapQuerySubject.LowerTexture:
				case MapQuerySubject.FloorFlat:
				case MapQuerySubject.CeilingFlat:
				case MapQuerySubject.AnyFlat:
				case MapQuerySubject.CallsScriptName:
					return MapQueryValueType.Text;

				default:
					return MapQueryValueType.Number;
			}
		}

		public static ThingsFilterRuleOperator[] OperatorsFor(MapQuerySubject s)
		{
			switch(ValueTypeOf(s))
			{
				case MapQueryValueType.Bool: return BoolOps;
				case MapQueryValueType.Field: return FieldOps;
				case MapQueryValueType.Text: return TextOps;
				default: return NumberOps;
			}
		}

		public static bool UsesKey(MapQuerySubject s)
		{
			return s == MapQuerySubject.Arg || s == MapQuerySubject.Flag || s == MapQuerySubject.Field
				|| s == MapQuerySubject.FrontTexture || s == MapQuerySubject.BackTexture || s == MapQuerySubject.References;
		}

		public static bool UsesValue(MapQuerySubject s, ThingsFilterRuleOperator o)
		{
			switch(ValueTypeOf(s))
			{
				case MapQueryValueType.Bool: return false;
				case MapQueryValueType.Field: return o != ThingsFilterRuleOperator.Exists && o != ThingsFilterRuleOperator.IsAbsent;
				default: return true;
			}
		}

		public static string SubjectTitle(MapQuerySubject s)
		{
			switch(s)
			{
				case MapQuerySubject.Index: return "Index";
				case MapQuerySubject.Action: return "Action";
				case MapQuerySubject.Tag: return "Tag";
				case MapQuerySubject.Arg: return "Argument";
				case MapQuerySubject.Flag: return "Flag";
				case MapQuerySubject.Activation: return "Activation";
				case MapQuerySubject.Field: return "UDMF field";
				case MapQuerySubject.FrontTexture: return "Front texture";
				case MapQuerySubject.BackTexture: return "Back texture";
				case MapQuerySubject.FrontSector: return "Front sector";
				case MapQuerySubject.BackSector: return "Back sector";
				case MapQuerySubject.Length: return "Length";
				case MapQuerySubject.OneSided: return "One-sided";
				case MapQuerySubject.UpperTexture: return "Upper texture";
				case MapQuerySubject.MiddleTexture: return "Middle texture";
				case MapQuerySubject.LowerTexture: return "Lower texture";
				case MapQuerySubject.OffsetX: return "Offset X";
				case MapQuerySubject.OffsetY: return "Offset Y";
				case MapQuerySubject.Effect: return "Effect";
				case MapQuerySubject.FloorHeight: return "Floor height";
				case MapQuerySubject.CeilingHeight: return "Ceiling height";
				case MapQuerySubject.FloorFlat: return "Floor flat";
				case MapQuerySubject.CeilingFlat: return "Ceiling flat";
				case MapQuerySubject.AnyFlat: return "Any flat";
				case MapQuerySubject.Brightness: return "Brightness";
				case MapQuerySubject.X: return "X";
				case MapQuerySubject.Y: return "Y";
				case MapQuerySubject.Referenced: return "Is referenced";
				case MapQuerySubject.References: return "References";
				case MapQuerySubject.CallsScriptNumber: return "Calls script number";
				case MapQuerySubject.CallsScriptName: return "Calls script named";
				default: return "Unknown subject " + (int)s;
			}
		}

		public static string OperatorTitle(MapQuerySubject s, ThingsFilterRuleOperator o)
		{
			if(o == ThingsFilterRuleOperator.IsTrue) return (s == MapQuerySubject.Flag ? "is set" : (s == MapQuerySubject.Referenced ? "yes" : "is true"));
			if(o == ThingsFilterRuleOperator.IsFalse) return (s == MapQuerySubject.Flag ? "is not set" : (s == MapQuerySubject.Referenced ? "no" : "is false"));
			return ThingsFilterRule.OperatorTitle(ThingsFilterRuleSubject.Title, o);
		}

		public static string KindTitle(MapQueryKind k)
		{
			switch(k)
			{
				case MapQueryKind.Things: return "Things";
				case MapQueryKind.Linedefs: return "Linedefs";
				case MapQueryKind.Sidedefs: return "Sidedefs";
				case MapQueryKind.Sectors: return "Sectors";
				case MapQueryKind.Vertices: return "Vertices";
				default: return k.ToString();
			}
		}

		public static string ScopeTitle(MapQueryScope s)
		{
			switch(s)
			{
				case MapQueryScope.WholeMap: return "Whole map";
				case MapQueryScope.Selection: return "Selection";
				case MapQueryScope.InSelectedSectors: return "In selected sectors";
				case MapQueryScope.VisibleThingsOnly: return "Visible things only";
				default: return s.ToString();
			}
		}

		public static MapQueryScope[] ScopesFor(MapQueryKind k)
		{
			if(k == MapQueryKind.Things) return new[] { MapQueryScope.WholeMap, MapQueryScope.Selection, MapQueryScope.InSelectedSectors, MapQueryScope.VisibleThingsOnly };
			if(k == MapQueryKind.Sectors) return new[] { MapQueryScope.WholeMap, MapQueryScope.Selection };
			return new[] { MapQueryScope.WholeMap, MapQueryScope.Selection, MapQueryScope.InSelectedSectors };
		}

		// Rules on these read the reference index
		public static bool NeedsReferences(MapQuerySubject s)
		{
			return s == MapQuerySubject.Referenced || s == MapQuerySubject.References
				|| s == MapQuerySubject.CallsScriptNumber || s == MapQuerySubject.CallsScriptName;
		}

		#endregion
	}
}
