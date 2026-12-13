#region ================== Namespaces

using System.Collections.Generic;

#endregion

namespace CodeImp.DoomBuilder.Actions
{
	// Key bindings being edited in Preferences: defaults, reset and per-edit undo.
	internal sealed class KeyBindingEdits
	{
		#region ================== Binding

		private sealed class Binding
		{
			public int Primary;
			public int Alternate;
			public readonly int Default;
			public readonly int DefaultAlternate;
			public readonly int Mask;

			public Binding(int primary, int alternate, int defaultkey, int defaultalternate, int mask)
			{
				Primary = primary;
				Alternate = alternate;
				Default = defaultkey == -1 ? -1 : defaultkey & mask;
				DefaultAlternate = defaultalternate & mask;
				if(DefaultAlternate == Default) DefaultAlternate = 0;
				Mask = mask;
			}

			public bool IsDefault { get { return Primary == Default && Alternate == DefaultAlternate; } }
		}

		#endregion

		#region ================== Variables

		private readonly Dictionary<string, Binding> bindings = new Dictionary<string, Binding>();

		// Each step maps an action name to its {primary, alternate} before the step.
		private readonly List<Dictionary<string, int[]>> undo = new List<Dictionary<string, int[]>>();
		private string typingname;
		private int typingslot;

		#endregion

		#region ================== Properties

		public bool CanUndo { get { return undo.Count > 0; } }

		public int NonDefaultCount
		{
			get
			{
				int count = 0;
				foreach(Binding b in bindings.Values) if(!b.IsDefault) count++;
				return count;
			}
		}

		#endregion

		#region ================== Methods

		public void Add(string name, int primary, int alternate, int defaultkey, int defaultalternate, int mask)
		{
			bindings[name] = new Binding(primary, alternate, defaultkey, defaultalternate, mask);
		}

		public int GetKey(string name, int slot)
		{
			Binding b = bindings[name];
			return slot == 1 ? b.Primary : b.Alternate;
		}

		public bool IsDefault(string name) { return bindings[name].IsDefault; }

		// Typed keys for the same action and slot merge into one undo step until EndTyping.
		public bool SetKey(string name, int slot, int key, bool typing)
		{
			Binding b = bindings[name];
			Dictionary<string, int[]> step;
			if(typing && typingname == name && typingslot == slot && undo.Count > 0)
			{
				step = undo[undo.Count - 1];
			}
			else
			{
				EndTyping();
				step = new Dictionary<string, int[]>();
			}

			key &= b.Mask;
			bool changed = Change(step, name, slot == 1 ? key : b.Primary, slot == 2 ? key : b.Alternate);
			if(!typing) changed |= ClearDuplicate(step, name, slot);

			if(typing)
			{
				if(typingname == null && changed)
				{
					undo.Add(step);
					typingname = name;
					typingslot = slot;
				}
			}
			else if(changed)
			{
				undo.Add(step);
			}
			return changed;
		}

		// Ends a typing step, first clearing the other slot if it now holds the typed key.
		public bool EndTyping(string name, int slot)
		{
			bool changed;
			if(typingname == name && typingslot == slot && undo.Count > 0)
			{
				changed = ClearDuplicate(undo[undo.Count - 1], name, slot);
				EndTyping();
				return changed;
			}

			EndTyping();
			Dictionary<string, int[]> step = new Dictionary<string, int[]>();
			changed = ClearDuplicate(step, name, slot);
			if(changed) undo.Add(step);
			return changed;
		}

		public void EndTyping()
		{
			if(typingname != null && undo.Count > 0 && IsNoOp(undo[undo.Count - 1]))
				undo.RemoveAt(undo.Count - 1);
			typingname = null;
		}

		public bool Reset(string name)
		{
			EndTyping();
			Binding b = bindings[name];
			Dictionary<string, int[]> step = new Dictionary<string, int[]>();
			if(!Change(step, name, b.Default, b.DefaultAlternate)) return false;
			undo.Add(step);
			return true;
		}

		public List<string> ResetAll()
		{
			EndTyping();
			Dictionary<string, int[]> step = new Dictionary<string, int[]>();
			foreach(KeyValuePair<string, Binding> p in bindings)
				Change(step, p.Key, p.Value.Default, p.Value.DefaultAlternate);
			if(step.Count > 0) undo.Add(step);
			return new List<string>(step.Keys);
		}

		// Reverts the newest edit and returns the actions it touched.
		public List<string> Undo()
		{
			EndTyping();
			if(undo.Count == 0) return new List<string>();
			Dictionary<string, int[]> step = undo[undo.Count - 1];
			undo.RemoveAt(undo.Count - 1);
			foreach(KeyValuePair<string, int[]> p in step)
			{
				bindings[p.Key].Primary = p.Value[0];
				bindings[p.Key].Alternate = p.Value[1];
			}
			return new List<string>(step.Keys);
		}

		private bool Change(Dictionary<string, int[]> step, string name, int primary, int alternate)
		{
			Binding b = bindings[name];
			if(b.Primary == primary && b.Alternate == alternate) return false;
			if(!step.ContainsKey(name)) step[name] = new[] { b.Primary, b.Alternate };
			b.Primary = primary;
			b.Alternate = alternate;
			return true;
		}

		private bool ClearDuplicate(Dictionary<string, int[]> step, string name, int slot)
		{
			Binding b = bindings[name];
			int key = slot == 1 ? b.Primary : b.Alternate;
			int other = slot == 1 ? b.Alternate : b.Primary;
			if(!Action.SlotsUseKey(other, 0, key, b.Mask)) return false;
			return Change(step, name, slot == 1 ? b.Primary : 0, slot == 2 ? b.Alternate : 0);
		}

		private bool IsNoOp(Dictionary<string, int[]> step)
		{
			foreach(KeyValuePair<string, int[]> p in step)
			{
				Binding b = bindings[p.Key];
				if(b.Primary != p.Value[0] || b.Alternate != p.Value[1]) return false;
			}
			return true;
		}

		#endregion
	}
}
