#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// One rule on a linedef, sidedef, sector or vertex; thing rules are ThingsFilterRules
	public sealed class MapQueryRule
	{
		#region ================== Variables

		private MapQuerySubject subject;
		private ThingsFilterRuleOperator op;
		private string key;
		private string value;

		// Parsed matcher
		private string error;
		private List<KeyValuePair<int, int>> ranges;
		private double number;
		private Regex pattern;
		private int argindex;
		private ThingsFilterRule fieldrule;

		#endregion

		#region ================== Properties

		public MapQuerySubject Subject { get { return subject; } set { subject = value; Parse(); } }
		public ThingsFilterRuleOperator Operator { get { return op; } set { op = value; Parse(); } }
		public string Key { get { return key; } set { key = value ?? string.Empty; Parse(); } }
		public string Value { get { return value; } set { this.value = value ?? string.Empty; Parse(); } }
		public bool IsValidRule { get { return error == null; } }
		public string Error { get { return error; } }

		#endregion

		#region ================== Constructor

		public MapQueryRule(MapQuerySubject subject, ThingsFilterRuleOperator op, string key, string value)
		{
			this.subject = subject;
			this.op = op;
			this.key = key ?? string.Empty;
			this.value = value ?? string.Empty;
			Parse();
		}

		#endregion

		#region ================== Parsing

		private void Parse()
		{
			error = null;
			ranges = null;
			pattern = null;
			argindex = -1;
			fieldrule = null;

			if(!Enum.IsDefined(typeof(MapQuerySubject), subject)) { error = "Unknown subject " + (int)subject; return; }
			if(Array.IndexOf(MapQuerySubjects.OperatorsFor(subject), op) < 0)
			{
				error = "Operator \"" + MapQuerySubjects.OperatorTitle(subject, op) + "\" doesn't apply to " + MapQuerySubjects.SubjectTitle(subject);
				return;
			}

			if(subject == MapQuerySubject.Arg)
			{
				int i;
				if(!int.TryParse(key.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out i) || i < 0 || i >= Linedef.NUM_ARGS)
				{
					error = "Argument index must be 0 to " + (Linedef.NUM_ARGS - 1);
					return;
				}
				argindex = i;
			}
			else if(subject == MapQuerySubject.FrontTexture || subject == MapQuerySubject.BackTexture)
			{
				if(key.Trim().Length > 0 && Array.IndexOf(MapQuerySubjects.TextureSlots, key.Trim().ToLowerInvariant()) < 0)
				{
					error = "Texture part must be any, upper, middle or lower";
					return;
				}
			}
			else if(subject == MapQuerySubject.References)
			{
				if(key.Trim().Length > 0 && Array.IndexOf(MapQuerySubjects.TargetSlots, key.Trim().ToLowerInvariant()) < 0)
				{
					error = "Target must be any, sector, line or thing";
					return;
				}
			}
			else if(subject == MapQuerySubject.Flag && key.Trim().Length == 0)
			{
				error = "Pick a flag";
				return;
			}

			switch(MapQuerySubjects.ValueTypeOf(subject))
			{
				case MapQueryValueType.Number:
					if(ThingsFilterRule.IsCompare(op))
					{
						if(!double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out number))
							error = "Expected one number";
					}
					else
					{
						ranges = ThingsFilterRule.ParseNumberList(value, out error);
					}
					break;

				case MapQueryValueType.Text:
					if(op == ThingsFilterRuleOperator.Matches) pattern = ThingsFilterRule.WildcardRegex(value);
					else if(op == ThingsFilterRuleOperator.Regex) pattern = ThingsFilterRule.CompileRegex(value, out error);
					break;

				case MapQueryValueType.Field:
					// Reuse the Things filter's UDMF field matcher, so both read fields the same way
					fieldrule = new ThingsFilterRule(ThingsFilterRuleSubject.Field, op, key, value);
					if(!fieldrule.IsValidRule) error = fieldrule.Error;
					break;
			}
		}

		// Null when the rule can run on elements of this kind
		public string ErrorFor(MapQueryKind kind)
		{
			if(!MapQuerySubjects.AppliesTo(subject, kind))
				return MapQuerySubjects.SubjectTitle(subject) + " doesn't apply to " + MapQuerySubjects.KindTitle(kind).ToLowerInvariant();
			return error;
		}

		#endregion

		#region ================== Matching

		// An invalid rule never matches
		public bool Matches(MapElement e)
		{
			return Matches(e, null);
		}

		// Reference subjects need the index and never match without one
		public bool Matches(MapElement e, MapReferenceIndex refs)
		{
			if(error != null || e == null) return false;
			if(MapQuerySubjects.NeedsReferences(subject)) return (refs != null && MatchReferences(e, refs));

			if(subject == MapQuerySubject.Field) return fieldrule.MatchesFields(e.Fields);
			if(subject == MapQuerySubject.Index) return MatchNumber(e.Index);

			if(e is Linedef) return MatchLinedef((Linedef)e);
			if(e is Sidedef) return MatchSidedef((Sidedef)e);
			if(e is Sector) return MatchSector((Sector)e);
			if(e is Vertex) return MatchVertex((Vertex)e);
			return false;
		}

		private bool MatchLinedef(Linedef l)
		{
			switch(subject)
			{
				case MapQuerySubject.Action: return MatchNumber(l.Action);
				case MapQuerySubject.Tag: return MatchAnyNumber(l.Tags);
				case MapQuerySubject.Arg: return MatchNumber(l.Args[argindex]);
				case MapQuerySubject.Flag: return MatchBool(l.IsFlagSet(key));
				case MapQuerySubject.Activation: return MatchNumber(l.Activate);
				case MapQuerySubject.FrontTexture: return MatchSideTextures(l.Front);
				case MapQuerySubject.BackTexture: return MatchSideTextures(l.Back);
				case MapQuerySubject.FrontSector: return MatchNumber((l.Front != null && l.Front.Sector != null) ? l.Front.Sector.Index : -1);
				case MapQuerySubject.BackSector: return MatchNumber((l.Back != null && l.Back.Sector != null) ? l.Back.Sector.Index : -1);
				case MapQuerySubject.Length: return MatchNumber(l.Length);
				case MapQuerySubject.OneSided: return MatchBool(l.Front == null || l.Back == null);
				default: return false;
			}
		}

		private bool MatchSidedef(Sidedef sd)
		{
			switch(subject)
			{
				case MapQuerySubject.UpperTexture: return MatchText(sd.HighTexture);
				case MapQuerySubject.MiddleTexture: return MatchText(sd.MiddleTexture);
				case MapQuerySubject.LowerTexture: return MatchText(sd.LowTexture);
				case MapQuerySubject.OffsetX: return MatchNumber(sd.OffsetX);
				case MapQuerySubject.OffsetY: return MatchNumber(sd.OffsetY);
				default: return false;
			}
		}

		private bool MatchSector(Sector s)
		{
			switch(subject)
			{
				case MapQuerySubject.Tag: return MatchAnyNumber(s.Tags);
				case MapQuerySubject.Effect: return MatchNumber(s.Effect);
				case MapQuerySubject.FloorHeight: return MatchNumber(s.FloorHeight);
				case MapQuerySubject.CeilingHeight: return MatchNumber(s.CeilHeight);
				case MapQuerySubject.FloorFlat: return MatchText(s.FloorTexture);
				case MapQuerySubject.CeilingFlat: return MatchText(s.CeilTexture);
				case MapQuerySubject.AnyFlat: return MatchAnyText(s.FloorTexture, s.CeilTexture);
				case MapQuerySubject.Brightness: return MatchNumber(s.Brightness);
				case MapQuerySubject.Flag: return MatchBool(s.IsFlagSet(key));
				default: return false;
			}
		}

		private bool MatchVertex(Vertex v)
		{
			switch(subject)
			{
				case MapQuerySubject.X: return MatchNumber(v.Position.x);
				case MapQuerySubject.Y: return MatchNumber(v.Position.y);
				default: return false;
			}
		}

		// An element without a reference of the asked kind never matches, "is not one of" included
		private bool MatchReferences(MapElement e, MapReferenceIndex refs)
		{
			if(subject == MapQuerySubject.Referenced) return MatchBool(refs.IsReferenced(e));

			List<int> numbers = new List<int>();
			List<string> names = new List<string>();
			string slot = key.Trim().ToLowerInvariant();
			foreach(MapReference r in refs.ReferencesFrom(e))
			{
				switch(subject)
				{
					case MapQuerySubject.References:
						if(r.Target == MapReferenceTarget.ScriptNumber || r.Target == MapReferenceTarget.ScriptName) break;
						if((slot == "sector" && r.Target != MapReferenceTarget.SectorTag) || (slot == "line" && r.Target != MapReferenceTarget.LinedefTag)
							|| (slot == "thing" && r.Target != MapReferenceTarget.ThingTag)) break;
						numbers.Add(r.Value);
						break;
					case MapQuerySubject.CallsScriptNumber:
						if(r.Target == MapReferenceTarget.ScriptNumber) numbers.Add(r.Value);
						break;
					case MapQuerySubject.CallsScriptName:
						if(r.Target == MapReferenceTarget.ScriptName) names.Add(r.Name);
						break;
				}
			}

			if(subject == MapQuerySubject.CallsScriptName) return (names.Count > 0 && MatchAnyText(names.ToArray()));
			return (numbers.Count > 0 && MatchAnyNumber(numbers));
		}

		// A missing side has no textures, so it matches nothing, "not equals" included
		private bool MatchSideTextures(Sidedef sd)
		{
			if(sd == null) return false;
			switch(key.Trim().ToLowerInvariant())
			{
				case "upper": return MatchText(sd.HighTexture);
				case "middle": return MatchText(sd.MiddleTexture);
				case "lower": return MatchText(sd.LowTexture);
				default: return MatchAnyText(sd.HighTexture, sd.MiddleTexture, sd.LowTexture);
			}
		}

		private bool MatchNumber(double n)
		{
			switch(op)
			{
				case ThingsFilterRuleOperator.IsOneOf: return InRanges(n);
				case ThingsFilterRuleOperator.IsNotOneOf: return !InRanges(n);
				case ThingsFilterRuleOperator.Less: return n < number;
				case ThingsFilterRuleOperator.LessOrEqual: return n <= number;
				case ThingsFilterRuleOperator.Greater: return n > number;
				case ThingsFilterRuleOperator.GreaterOrEqual: return n >= number;
				default: return false;
			}
		}

		// Multi-tag elements: "is not one of" means none of the tags is in the list, the rest mean any tag
		private bool MatchAnyNumber(IList<int> numbers)
		{
			if(op == ThingsFilterRuleOperator.IsNotOneOf)
			{
				foreach(int n in numbers) if(InRanges(n)) return false;
				return true;
			}
			foreach(int n in numbers) if(MatchNumber(n)) return true;
			return false;
		}

		private bool InRanges(double n)
		{
			foreach(KeyValuePair<int, int> r in ranges)
				if(n >= r.Key && n <= r.Value) return true;
			return false;
		}

		private bool MatchText(string s)
		{
			s = s ?? string.Empty;
			switch(op)
			{
				case ThingsFilterRuleOperator.Equals: return string.Equals(s, value, StringComparison.OrdinalIgnoreCase);
				case ThingsFilterRuleOperator.NotEquals: return !string.Equals(s, value, StringComparison.OrdinalIgnoreCase);
				case ThingsFilterRuleOperator.Contains: return s.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
				case ThingsFilterRuleOperator.Matches:
				case ThingsFilterRuleOperator.Regex: return pattern.IsMatch(s);
				default: return false;
			}
		}

		// "Not equals" over several slots means no slot equals the value
		private bool MatchAnyText(params string[] texts)
		{
			if(op == ThingsFilterRuleOperator.NotEquals)
			{
				foreach(string t in texts) if(string.Equals(t ?? string.Empty, value, StringComparison.OrdinalIgnoreCase)) return false;
				return true;
			}
			foreach(string t in texts) if(MatchText(t)) return true;
			return false;
		}

		private bool MatchBool(bool b)
		{
			return (op == ThingsFilterRuleOperator.IsTrue) ? b : !b;
		}

		public override string ToString()
		{
			string s = MapQuerySubjects.SubjectTitle(subject);
			if(MapQuerySubjects.UsesKey(subject) && key.Length > 0) s += " " + key;
			s += " " + MapQuerySubjects.OperatorTitle(subject, op);
			if(MapQuerySubjects.UsesValue(subject, op)) s += " " + value;
			return s;
		}

		#endregion
	}
}
