#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Globalization;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Types;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public enum FieldSetSubject
	{
		Type = 0,
		Angle = 1,
		Tag = 2,
		Action = 3,
		Arg = 4,
		Flag = 5,
		Texture = 6,
		Effect = 7,
		FloorHeight = 8,
		CeilingHeight = 9,
		FloorFlat = 10,
		CeilingFlat = 11,
		Brightness = 12,
		Field = 13,
	}

	// Writes one value onto found elements. Preflight refuses elements before any write, since the
	// Tag setters write first and throw after
	public sealed class FieldSetter
	{
		#region ================== Tables

		public static readonly string[] TextureSlots = { "front upper", "front middle", "front lower", "back upper", "back middle", "back lower" };

		private static readonly FieldSetSubject[] ThingSubjects =
		{
			FieldSetSubject.Type, FieldSetSubject.Angle, FieldSetSubject.Tag, FieldSetSubject.Action,
			FieldSetSubject.Arg, FieldSetSubject.Flag, FieldSetSubject.Field,
		};

		private static readonly FieldSetSubject[] LinedefSubjects =
		{
			FieldSetSubject.Action, FieldSetSubject.Tag, FieldSetSubject.Arg, FieldSetSubject.Flag,
			FieldSetSubject.Texture, FieldSetSubject.Field,
		};

		private static readonly FieldSetSubject[] SectorSubjects =
		{
			FieldSetSubject.Tag, FieldSetSubject.Effect, FieldSetSubject.FloorHeight, FieldSetSubject.CeilingHeight,
			FieldSetSubject.FloorFlat, FieldSetSubject.CeilingFlat, FieldSetSubject.Brightness, FieldSetSubject.Flag,
			FieldSetSubject.Field,
		};

		private static readonly FieldSetSubject[] FieldOnly = { FieldSetSubject.Field };

		#endregion

		#region ================== Variables

		private readonly FieldSetSubject subject;
		private readonly string key;
		private readonly string value;
		private readonly string error;
		private readonly List<int> numbers;
		private readonly bool flagvalue;
		private readonly int argindex = -1;

		#endregion

		#region ================== Properties

		public FieldSetSubject Subject { get { return subject; } }
		public string Key { get { return key; } }
		public string Value { get { return value; } }
		public string Error { get { return error; } }

		// A list of values picks one per element, as the Field tab's replace does, so it can't retarget
		public bool IsMultiValue { get { return numbers != null && numbers.Count > 1; } }
		public int SingleNumber { get { return (numbers != null && numbers.Count > 0 ? numbers[0] : 0); } }
		public bool IsTagSet { get { return subject == FieldSetSubject.Tag; } }

		#endregion

		#region ================== Constructor

		public FieldSetter(FieldSetSubject subject, string key, string value)
		{
			this.subject = subject;
			this.key = (key ?? string.Empty).Trim();
			this.value = (value ?? string.Empty).Trim();

			switch(subject)
			{
				case FieldSetSubject.Flag:
					if(this.key.Length == 0) { error = "Pick a flag"; return; }
					if(!ParseBool(this.value, out flagvalue)) error = "Value must be on or off";
					return;

				case FieldSetSubject.Texture:
					if(Array.IndexOf(TextureSlots, this.key.ToLowerInvariant()) < 0) error = "Pick a texture part";
					else if(this.value.Length == 0) error = "Enter a texture name";
					return;

				case FieldSetSubject.FloorFlat:
				case FieldSetSubject.CeilingFlat:
					if(this.value.Length == 0) error = "Enter a flat name";
					return;

				case FieldSetSubject.Field:
					if(this.key.Length == 0) error = "Enter a field name";
					return;

				case FieldSetSubject.Arg:
					if(!int.TryParse(this.key, NumberStyles.Integer, CultureInfo.InvariantCulture, out argindex) || argindex < 0 || argindex >= Linedef.NUM_ARGS)
					{
						error = "Argument index must be 0 to " + (Linedef.NUM_ARGS - 1);
						return;
					}
					break;
			}

			// Number subjects: a list picks one value per element
			string listerror;
			List<KeyValuePair<int, int>> ranges = ThingsFilterRule.ParseNumberList(this.value, out listerror);
			if(listerror != null) { error = listerror; return; }
			if(ranges == null || ranges.Count == 0) { error = "Enter a number"; return; }
			numbers = new List<int>();
			foreach(KeyValuePair<int, int> r in ranges)
				for(long n = r.Key; n <= r.Value && numbers.Count < 4096; n++) numbers.Add((int)n);
		}

		#endregion

		#region ================== Static

		public static FieldSetSubject[] SubjectsFor(MapQueryKind kind)
		{
			switch(kind)
			{
				case MapQueryKind.Things: return ThingSubjects;
				case MapQueryKind.Linedefs: return LinedefSubjects;
				case MapQueryKind.Sectors: return SectorSubjects;
				default: return FieldOnly;
			}
		}

		public static bool UsesKey(FieldSetSubject s)
		{
			return s == FieldSetSubject.Arg || s == FieldSetSubject.Flag || s == FieldSetSubject.Texture || s == FieldSetSubject.Field;
		}

		public static string Title(FieldSetSubject s, MapQueryKind kind)
		{
			switch(s)
			{
				case FieldSetSubject.Type: return "Type";
				case FieldSetSubject.Angle: return "Angle";
				case FieldSetSubject.Tag: return (kind == MapQueryKind.Things ? "Tag (TID)" : "Tag");
				case FieldSetSubject.Action: return "Action";
				case FieldSetSubject.Arg: return "Argument";
				case FieldSetSubject.Flag: return "Flag";
				case FieldSetSubject.Texture: return "Texture";
				case FieldSetSubject.Effect: return "Effect";
				case FieldSetSubject.FloorHeight: return "Floor height";
				case FieldSetSubject.CeilingHeight: return "Ceiling height";
				case FieldSetSubject.FloorFlat: return "Floor flat";
				case FieldSetSubject.CeilingFlat: return "Ceiling flat";
				case FieldSetSubject.Brightness: return "Brightness";
				case FieldSetSubject.Field: return "UDMF field";
				default: return s.ToString();
			}
		}

		public static MapQueryKind KindOf(MapElement e)
		{
			if(e is Thing) return MapQueryKind.Things;
			if(e is Linedef) return MapQueryKind.Linedefs;
			if(e is Sidedef) return MapQueryKind.Sidedefs;
			if(e is Sector) return MapQueryKind.Sectors;
			return MapQueryKind.Vertices;
		}

		private static bool ParseBool(string s, out bool b)
		{
			switch(s.ToLowerInvariant())
			{
				case "on": case "true": case "1": case "yes": b = true; return true;
				case "off": case "false": case "0": case "no": b = false; return true;
				default: b = false; return false;
			}
		}

		#endregion

		#region ================== Preflight

		// Null when the element can take the value; otherwise why not, for the Note column
		public string Refusal(MapElement e, MapQueryEnvironment env)
		{
			if(error != null) return error;
			MapQueryKind kind = KindOf(e);
			if(Array.IndexOf(SubjectsFor(kind), subject) < 0) return Title(subject, kind) + " doesn't apply to " + MapQuerySubjects.KindTitle(kind).ToLowerInvariant();

			switch(subject)
			{
				case FieldSetSubject.Tag:
					if(e is Thing && !env.HasThingTag) return "this map format has no thing tags";
					if(e is Linedef && !env.HasLinedefTag) return "this map format has no linedef tags";
					return OutOfRange("tag", env.MinTag, env.MaxTag);
				case FieldSetSubject.Type:
					return OutOfRange("thing type", env.MinThingType, env.MaxThingType);
				case FieldSetSubject.Action:
					if(e is Thing && !env.HasActionArgs) return "this map format has no thing actions";
					return OutOfRange("action", env.MinAction, env.MaxAction);
				case FieldSetSubject.Arg:
					if(!env.HasActionArgs) return "this map format has no action arguments";
					return OutOfRange("argument", env.MinArgument, env.MaxArgument);
				case FieldSetSubject.Effect:
					return OutOfRange("effect", env.MinEffect, env.MaxEffect);
				case FieldSetSubject.Angle:
					return OutOfRange("angle", env.MinThingAngle, env.MaxThingAngle);
				case FieldSetSubject.Flag:
					return (env.FlagExists(kind, key) ? null : "flag " + key + " doesn't exist in this map format");
				case FieldSetSubject.Field:
					return (env.IsUdmf ? null : "UDMF fields need a UDMF map");
				case FieldSetSubject.Texture:
					Linedef l = (Linedef)e;
					return ((key.StartsWith("back", StringComparison.OrdinalIgnoreCase) ? l.Back : l.Front) == null ? "the line has no " + key.Split(' ')[0] + " side" : null);
				default:
					return null;
			}
		}

		private string OutOfRange(string what, int min, int max)
		{
			foreach(int n in numbers)
				if(n < min || n > max) return what + " " + n + " is outside " + min + " to " + max;
			return null;
		}

		#endregion

		#region ================== Writing

		// Writes through recording setters only, so the caller's one undo step covers everything
		public void Apply(MapElement e, Random random, MapQueryEnvironment env)
		{
			int n = (numbers != null && numbers.Count > 0 ? numbers[numbers.Count == 1 ? 0 : random.Next(numbers.Count)] : 0);

			switch(subject)
			{
				case FieldSetSubject.Type: ((Thing)e).Type = n; break;
				case FieldSetSubject.Angle: ((Thing)e).Rotate(n); break;
				case FieldSetSubject.Tag:
					if(e is Thing) ((Thing)e).Tag = n;
					else if(e is Linedef) ((Linedef)e).Tag = n;
					else ((Sector)e).Tag = n;
					break;
				case FieldSetSubject.Action:
					if(e is Thing) ((Thing)e).Action = n; else ((Linedef)e).Action = n;
					break;
				case FieldSetSubject.Arg:
					if(e is Thing) ((Thing)e).SetArg(argindex, n); else ((Linedef)e).SetArg(argindex, n);
					break;
				case FieldSetSubject.Flag:
					if(e is Thing) ((Thing)e).SetFlag(key, flagvalue);
					else if(e is Linedef) ((Linedef)e).SetFlag(key, flagvalue);
					else ((Sector)e).SetFlag(key, flagvalue);
					break;
				case FieldSetSubject.Texture:
					string[] parts = key.ToLowerInvariant().Split(' ');
					Linedef l = (Linedef)e;
					Sidedef sd = (parts[0] == "back" ? l.Back : l.Front);
					if(parts[1] == "upper") sd.SetTextureHigh(value);
					else if(parts[1] == "middle") sd.SetTextureMid(value);
					else sd.SetTextureLow(value);
					break;
				case FieldSetSubject.Effect: ((Sector)e).Effect = n; break;
				case FieldSetSubject.FloorHeight: ((Sector)e).FloorHeight = n; break;
				case FieldSetSubject.CeilingHeight: ((Sector)e).CeilHeight = n; break;
				case FieldSetSubject.FloorFlat: ((Sector)e).SetFloorTexture(value); break;
				case FieldSetSubject.CeilingFlat: ((Sector)e).SetCeilTexture(value); break;
				case FieldSetSubject.Brightness: ((Sector)e).Brightness = n; break;
				case FieldSetSubject.Field: SetField(e, env); break;
			}
		}

		// The configured type wins; other configured types and unlisted fields take what the text parses as
		private void SetField(MapElement e, MapQueryEnvironment env)
		{
			int type = (env != null ? env.FieldType(KindOf(e), key) : -1);
			int i;
			double d;
			bool b;
			object v;
			if(type == (int)UniversalType.String) v = value;
			else if(type == (int)UniversalType.Boolean) { ParseBool(value, out b); v = b; }
			else if(type == (int)UniversalType.Float) { double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out d); v = d; }
			else if(type == (int)UniversalType.Integer) { int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out i); v = i; }
			else if(int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out i)) { v = i; if(type < 0) type = (int)UniversalType.Integer; }
			else if(double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) { v = d; if(type < 0) type = (int)UniversalType.Float; }
			else { v = value; if(type < 0) type = (int)UniversalType.String; }

			// Loading lowercases field names, and UniFields keys are case-sensitive
			e.Fields.BeforeFieldsChange();
			e.Fields[key.ToLowerInvariant()] = new UniValue(type, v);
		}

		#endregion
	}
}
