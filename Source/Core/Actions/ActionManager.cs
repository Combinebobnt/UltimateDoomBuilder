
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
using System.Text;
using System.IO;
using CodeImp.DoomBuilder.IO;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Actions
{
    public class ActionManager
    {
        #region ================== Constants

        private const string ACTIONS_RESOURCE = "Actions.cfg";

        #endregion

        #region ================== Variables

        // Actions
        private Dictionary<string, Action> actions;

        // Categories
        private SortedDictionary<string, string> categories;

        // Keys state
        private int modifiers;
        private List<int> pressedkeys;

        // Begun actions
        private List<Action> activeactions;
        private HashSet<Action> begunactions;
        private Action currentaction;

        // Exclusive invokation
        private bool exclusiverequested;

        // Macro recording: user-input nesting, action delegate nesting and the key that began each active action
        private int userscope;
        private Dictionary<Action, int> triggerkeys;
        private Dictionary<Action, int> TriggerKeys { get { return triggerkeys ?? (triggerkeys = new Dictionary<Action, int>()); } }

        // Disposing
        private bool isdisposed;

        #endregion

        #region ================== Properties

        internal SortedDictionary<string, string> Categories { get { return categories; } }
        internal Action this[string action] { get { if (actions.ContainsKey(action)) return actions[action]; else throw new ArgumentException("There is no such action \"" + action + "\""); } }
        public bool IsDisposed { get { return isdisposed; } }
        internal bool ExclusiveRequested { get { return exclusiverequested; } }

        /// <summary>
        /// Current executing action. This returns Null when no action is invoked.
        /// </summary>
        public Action Current { get { return currentaction; } internal set { currentaction = value; } }

        // Raised after an action invoked from user input returns
        internal event ActionInvokedHandler ActionInvoked;

        #endregion

        #region ================== Constructor / Disposer

        // Constructor
        internal ActionManager()
        {
            // Initialize
            General.WriteLogLine("Starting action manager...");
            actions = new Dictionary<string, Action>();
            pressedkeys = new List<int>();
            activeactions = new List<Action>();
            begunactions = new HashSet<Action>();
            categories = new SortedDictionary<string, string>();

            // Before any action reads its keys
            MigrateRenamedShortcuts(General.Settings.Config);

            // Load all actions in this assembly
            LoadActions(General.ThisAssembly);

            // We have no destructor
            GC.SuppressFinalize(this);
        }

        // Disposer
        internal void Dispose()
        {
            // Not already disposed?
            if (!isdisposed)
            {
                // Clean up

                // Done
                isdisposed = true;
            }
        }

        #endregion

        #region ================== Actions

        // This loads all actions from an assembly
        internal void LoadActions(Assembly asm)
        {
            AssemblyName asmname = asm.GetName();

            // Find a resource named Actions.cfg
            string[] resnames = asm.GetManifestResourceNames();
            foreach (string rn in resnames)
            {
                // Found one?
                if (rn.EndsWith(ACTIONS_RESOURCE, StringComparison.OrdinalIgnoreCase))
                {
                    // Get a stream from the resource
                    Stream actionsdata = asm.GetManifestResourceStream(rn);
                    StreamReader actionsreader = new StreamReader(actionsdata, Encoding.ASCII);

                    // Load configuration from stream
                    Configuration cfg = new Configuration();
                    cfg.InputConfiguration(actionsreader.ReadToEnd());
                    if (cfg.ErrorResult)
                    {
                        string errordesc = "Error in Actions configuration on line " + cfg.ErrorLine + ": " + cfg.ErrorDescription;
                        General.CancelAutoMapLoad();
                        General.ErrorLogger.Add(ErrorType.Error, "Unable to read Actions configuration from assembly " + Path.GetFileName(asm.Location));
                        General.WriteLogLine(errordesc);
                        General.ShowErrorMessage("Unable to read Actions configuration from assembly " + Path.GetFileName(asm.Location) + "!\n" + errordesc, MessageBoxButtons.OK);
                    }
                    else
                    {
                        // Read the categories structure
                        IDictionary cats = cfg.ReadSetting("categories", new Hashtable());
                        foreach (DictionaryEntry c in cats)
                        {
                            // Make the category if not already added
                            if (!categories.ContainsKey(c.Key.ToString()))
                                categories.Add(c.Key.ToString(), c.Value.ToString());
                        }

                        // Go for all objects in the configuration
                        foreach (DictionaryEntry a in cfg.Root)
                        {
                            // Get action properties
                            string shortname = a.Key.ToString();
                            string name = asmname.Name.ToLowerInvariant() + "_" + shortname;
                            bool debugonly = cfg.ReadSetting(a.Key + ".debugonly", false);

                            // Not the categories structure?
                            if (shortname.ToLowerInvariant() != "categories")
                            {
                                // Check if action should be included
                                if (General.DebugBuild || !debugonly)
                                {
                                    // Create an action
                                    CreateAction(cfg, name, shortname);
                                }
                            }
                        }
                    }

                    // Done with the resource
                    actionsreader.Dispose();
                    break; //mxd. Usually we have a single "Actions.cfg", right?
                }
            }
        }

        // This manually creates an action
        private void CreateAction(Configuration cfg, string name, string shortname)
        {
            // Action does not exist yet?
            if (!actions.ContainsKey(name))
            {
                // Read the key from configuration
                int key, altkey;
                ReadKeys(General.Settings.Config, name, out key, out altkey);

                // Create an action
                actions.Add(name, new Action(cfg, name, shortname, key, altkey));
            }
            else
            {
                // Action already exists!
                General.ErrorLogger.Add(ErrorType.Warning, "Action \"" + name + "\" already exists. Action names must be unique.");
            }
        }

        // This binds all methods marked with this attribute
        public void BindMethods(Type type)
        {
            // Bind static methods
            BindMethods(null, type);
        }

        // This binds all methods marked with this attribute
        public void BindMethods(object obj)
        {
            // Bind instance methods
            BindMethods(obj, obj.GetType());
        }

        // This binds all methods marked with this attribute
        private void BindMethods(object obj, Type type)
        {
            if (obj == null)
                General.WriteLogLine("Binding static action methods for class " + type.Name + "...");
            else
                General.WriteLogLine("Binding action methods for " + type.Name + " object...");

            foreach (ActionMethod am in GetActionMethods(type))
            {
                MethodInfo m = am.Method;

                // Go for all action names this method begins
                foreach (string actionname in am.Begin)
                {
                    // Create a delegate for this method
                    ActionDelegate del = (ActionDelegate)Delegate.CreateDelegate(typeof(ActionDelegate), obj, m);

                    // Bind method to action
                    if (Exists(actionname))
                        actions[actionname].BindBegin(del);
                    else
                        throw new ArgumentException("Could not bind " + m.ReflectedType.Name + "." + m.Name + " to action \"" + actionname + "\", that action does not exist! Refer to, or edit Actions.cfg for all available application actions.");
                }

                // Go for all action names this method ends
                foreach (string actionname in am.End)
                {
                    // Create a delegate for this method
                    ActionDelegate del = (ActionDelegate)Delegate.CreateDelegate(typeof(ActionDelegate), obj, m);

                    // Bind method to action
                    if (Exists(actionname))
                        actions[actionname].BindEnd(del);
                    else
                        throw new ArgumentException("Could not bind " + m.ReflectedType.Name + "." + m.Name + " to action \"" + actionname + "\", that action does not exist. Refer to, or edit Actions.cfg for all available application actions.");
                }
            }
        }

        // This binds a delegate manually
        internal void BindBeginDelegate(Assembly asm, ActionDelegate d, BeginActionAttribute a)
        {
            // Make proper name
            string actionname = a.GetFullActionName(asm);

            // Bind delegate to action
            if (Exists(actionname))
                actions[actionname].BindBegin(d);
            else
                General.ErrorLogger.Add(ErrorType.Warning, "Could not bind delegate for " + d.Method.Name + " to action \"" + a.ActionName + "\" (" + actionname + "), that action does not exist. Refer to, or edit Actions.cfg for all available application actions.");
        }

        // This binds a delegate manually
        internal void BindEndDelegate(Assembly asm, ActionDelegate d, EndActionAttribute a)
        {
            // Make proper name
            string actionname = a.GetFullActionName(asm);

            // Bind delegate to action
            if (Exists(actionname))
                actions[actionname].BindEnd(d);
            else
                General.ErrorLogger.Add(ErrorType.Warning, "Could not bind delegate for " + d.Method.Name + " to action \"" + a.ActionName + "\" (" + actionname + "), that action does not exist. Refer to, or edit Actions.cfg for all available application actions.");
        }

        // This unbinds all methods marked with this attribute
        public void UnbindMethods(Type type)
        {
            // Unbind static methods
            UnbindMethods(null, type);
        }

        // This unbinds all methods marked with this attribute
        public void UnbindMethods(object obj)
        {
            // Unbind instance methods
            UnbindMethods(obj, obj.GetType());
        }

        // This unbinds all methods marked with this attribute
        private void UnbindMethods(object obj, Type type)
        {
            if (obj == null)
                General.WriteLogLine("Unbinding static action methods for class " + type.Name + "...");
            else
                General.WriteLogLine("Unbinding action methods for " + type.Name + " object...");

            foreach (ActionMethod am in GetActionMethods(type))
            {
                // Go for all action names this method begins
                foreach (string actionname in am.Begin)
                {
                    // Create a delegate for this method
                    ActionDelegate del = (ActionDelegate)Delegate.CreateDelegate(typeof(ActionDelegate), obj, am.Method);

                    // Unbind method from action
                    actions[actionname].UnbindBegin(del);
                }

                // Go for all action names this method ends
                foreach (string actionname in am.End)
                {
                    // Create a delegate for this method
                    ActionDelegate del = (ActionDelegate)Delegate.CreateDelegate(typeof(ActionDelegate), obj, am.Method);

                    // Unbind method from action
                    actions[actionname].UnbindEnd(del);
                }
            }
        }

        // A method with action attributes and the full action names it begins and ends
        private sealed class ActionMethod
        {
            public MethodInfo Method;
            public List<string> Begin;
            public List<string> End;
        }

        // Per type, its methods that have action names. Attributes are fixed once a type is loaded, and walking
        // every method's override chain costs tens of ms for a form, so binding and unbinding share one walk per type.
        private static readonly Dictionary<Type, ActionMethod[]> actionmethods = new Dictionary<Type, ActionMethod[]>();

        private static ActionMethod[] GetActionMethods(Type type)
        {
            lock (actionmethods)
            {
                ActionMethod[] result;
                if (actionmethods.TryGetValue(type, out result)) return result;

                List<ActionMethod> found = new List<ActionMethod>();
                foreach (MethodInfo m in type.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static))
                {
                    List<string> begin = GetActionNames(m, typeof(BeginActionAttribute), type.Assembly);
                    List<string> end = GetActionNames(m, typeof(EndActionAttribute), type.Assembly);
                    if (begin.Count > 0 || end.Count > 0) found.Add(new ActionMethod { Method = m, Begin = begin, End = end });
                }
                result = found.ToArray();
                actionmethods.Add(type, result);
                return result;
            }
        }

        // The full action names of a method's attributes of this type and those of every method it overrides, each once.
        // Walked by hand: Mono's inherited lookup repeats attributes, and .NET's drops the base's when the override has its own.
        internal static List<string> GetActionNames(MethodInfo m, Type attributetype, Assembly asm)
        {
            List<string> names = new List<string>();
            foreach (MethodInfo level in OverrideChain(m))
                foreach (ActionAttribute a in level.GetCustomAttributes(attributetype, false))
                {
                    string actionname = a.GetFullActionName(asm);
                    if (!names.Contains(actionname)) names.Add(actionname);
                }
            return names;
        }

        // The method, then each base class method it overrides, up to the one that declared the virtual slot
        private static IEnumerable<MethodInfo> OverrideChain(MethodInfo m)
        {
            yield return m;
            if (!m.IsVirtual || m.DeclaringType == null) yield break;
            MethodInfo root = m.GetBaseDefinition();
            if (root.MethodHandle == m.MethodHandle) yield break;

            BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            for (Type t = m.DeclaringType.BaseType; t != null; t = t.BaseType)
            {
                foreach (MethodInfo b in t.GetMethods(flags))
                    if (b.Name == m.Name && b.IsVirtual && b.GetBaseDefinition().MethodHandle == root.MethodHandle)
                        yield return b;
                if (t == root.DeclaringType) yield break;
            }
        }

        // This unbinds a delegate manually
        internal void UnbindBeginDelegate(Assembly asm, ActionDelegate d, BeginActionAttribute a)
        {
            // Make proper name
            string actionname = a.GetFullActionName(asm);

            // Unbind delegate to action
            actions[actionname].UnbindBegin(d);
        }

        // This unbinds a delegate manually
        internal void UnbindEndDelegate(Assembly asm, ActionDelegate d, EndActionAttribute a)
        {
            // Make proper name
            string actionname = a.GetFullActionName(asm);

            // Unbind delegate to action
            actions[actionname].UnbindEnd(d);
        }

        // This checks if a given action exists
        public bool Exists(string action)
        {
            return actions.ContainsKey(action);
        }

        // This returns a list of all actions
        internal Action[] GetAllActions()
        {
            Action[] list = new Action[actions.Count];
            actions.Values.CopyTo(list, 0);
            return list;
        }

        // This returns the specified action
        public Action GetActionByName(string fullname)
        {
            return actions[fullname];
        }

        // This appends the action's shortcut key to a tooltip text, when it has one
        public string WithShortcut(string text, string action)
        {
            if(!actions.ContainsKey(action) || actions[action].ShortcutKey == 0) return text;
            string key = Action.GetShortcutKeyDesc(actions[action].ShortcutKey);
            return string.IsNullOrEmpty(key) ? text : text + " (" + key + ")";
        }

        // As above, for callers that may run before the actions exist
        public static string ShortcutTip(string text, string action)
        {
            return (General.Actions != null) ? General.Actions.WithShortcut(text, action) : text;
        }

        // This saves the control settings
        internal void SaveSettings()
        {
            // Go for all actions
            foreach (KeyValuePair<string, Action> a in actions)
            {
                // Write to configuration
                WriteKeys(General.Settings.Config, a.Value);
            }
        }

        // Old action name -> its replacement. The old key wins: it only exists in a pre-rename config or export
        internal static readonly KeyValuePair<string, string>[] RenamedActions = {
            new KeyValuePair<string, string>("builder_togglevisualcursor", "builder_unlockcursor"),
        };

        internal static void MigrateRenamedShortcuts(Configuration cfg)
        {
            foreach (KeyValuePair<string, string> r in RenamedActions)
            {
                if (!cfg.SettingExists("shortcuts." + r.Key)) continue;
                cfg.WriteSetting("shortcuts." + r.Value, cfg.ReadSetting("shortcuts." + r.Key, 0));
                cfg.DeleteSetting("shortcuts." + r.Key);

                // The alternate moves as a pair with the primary, so a missing old one clears the new one
                if (cfg.SettingExists("shortcutsalt." + r.Key))
                {
                    cfg.WriteSetting("shortcutsalt." + r.Value, cfg.ReadSetting("shortcutsalt." + r.Key, 0));
                    cfg.DeleteSetting("shortcutsalt." + r.Key);
                }
                else if (cfg.SettingExists("shortcutsalt." + r.Value))
                {
                    cfg.DeleteSetting("shortcutsalt." + r.Value);
                }
            }
        }

        internal static void ReadKeys(Configuration cfg, string name, out int primary, out int alternate)
        {
            primary = cfg.ReadSetting("shortcuts." + name, -1);
            alternate = cfg.ReadSetting("shortcutsalt." + name, 0);
        }

        // The {primary, alternate} keys a fresh install gives each action: the shipped settings file,
        // then ApplyDefaultShortcutKeys' pass over the rest, which leaves a colliding default unbound.
        internal static Dictionary<string, int[]> GetShippedKeys(Configuration shipped, ICollection<Action> actions)
        {
            Dictionary<string, int[]> keys = new Dictionary<string, int[]>();
            foreach (Action a in actions)
            {
                int primary = -1, alternate = 0;
                if (shipped != null) ReadKeys(shipped, a.Name, out primary, out alternate);
                if (primary != -1) primary &= a.ShortcutMask;
                alternate &= a.ShortcutMask;
                KeyBindingEdits.Normalize(ref primary, ref alternate);
                keys[a.Name] = new[] { primary, alternate };
            }

            foreach (Action a in actions)
            {
                int[] k = keys[a.Name];
                if (k[0] != -1) continue;
                bool used = false;
                foreach (Action d in actions)
                {
                    int[] dk = keys[d.Name];
                    if (Action.SlotsUseKey(dk[0], dk[1], a.DefaultShortcutKey, a.ShortcutMask)) { used = true; break; }
                }
                k[0] = used ? 0 : a.DefaultShortcutKey & a.ShortcutMask;
                KeyBindingEdits.Normalize(ref k[0], ref k[1]);
            }
            return keys;
        }

        internal static void WriteKeys(Configuration cfg, Action action)
        {
            cfg.WriteSetting("shortcuts." + action.Name, action.ShortcutKey);
            string altsetting = "shortcutsalt." + action.Name;
            if (action.AlternateShortcutKey != 0)
                cfg.WriteSetting(altsetting, action.AlternateShortcutKey);
            else if (cfg.SettingExists(altsetting))
                cfg.DeleteSetting(altsetting);
        }

        // This invokes the Begin and End of the given action
        public bool InvokeAction(string actionname)
        {
            if (Exists(actionname))
            {
                Action a = actions[actionname];
                int depth = Action.DelegateDepth;
                bool volatilebefore = VolatileModeActive();
                a.Invoke();
                RaiseActionInvoked(a, 0, depth, volatilebefore);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Invokes an action on behalf of the user (a button or menu click), so a macro being recorded can include it.
        /// </summary>
        public bool InvokeUserAction(string actionname)
        {
            userscope++;
            try { return InvokeAction(actionname); }
            finally { userscope--; }
        }

        private static bool VolatileModeActive()
        {
            return (General.Editing != null) && (General.Editing.Mode != null) && General.Editing.Mode.Attributes.Volatile;
        }

        private void RaiseActionInvoked(Action a, int key, int depthatentry, bool volatilebefore)
        {
            if ((userscope > 0) && (ActionInvoked != null))
                ActionInvoked(new ActionInvokedArgs(a, key, depthatentry, volatilebefore));
        }

        #endregion

        #region ================== Shortcut Keys

        // This applies default keys if they are not already in use
        internal void ApplyDefaultShortcutKeys()
        {
            ApplyDefaultShortcutKeys(actions.Values);
        }

        internal static void ApplyDefaultShortcutKeys(IEnumerable<Action> actions)
        {
            // Find actions that have no key set
            foreach (Action a in actions)
            {
                // Key set?
                if (a.ShortcutKey == -1)
                {
                    // Check if the default key is not already used
                    bool keyused = false;
                    foreach (Action d in actions)
                    {
                        // Check if the keys are the same
                        // Note that I use the mask of the source action to check if they match any combination
                        if (d.UsesKey(a.DefaultShortcutKey, a.ShortcutMask))
                        {
                            // No party.
                            keyused = true;
                            break;
                        }
                    }

                    // Party?
                    if (!keyused)
                    {
                        // Apply the default key
                        a.SetShortcutKey(a.DefaultShortcutKey);
                    }
                    else
                    {
                        // No party.
                        a.SetShortcutKey(0);
                    }
                }
            }
        }

        // This checks if a given action is active
        public bool CheckActionActive(Assembly asm, string actionname)
        {
            if (asm == null) asm = General.ThisAssembly;

            // Find active action
            string fullname = asm.GetName().Name.ToLowerInvariant() + "_" + actionname;
            foreach (Action a in activeactions)
            {
                if (a.Name == fullname) return true;
            }

            // No such active action
            return false;
        }

        // Removes all shortcut keys
        internal void RemoveShortcutKeys()
        {
            // Clear all keys
            foreach (KeyValuePair<string, Action> a in actions)
                a.Value.SetShortcutKeys(0, 0);
        }

        // This notifies a key has been pressed
        // Returns true when the key press has been absorbed
        internal bool KeyPressed(int key)
        {
            userscope++;
            try { return KeyPressedCore(key); }
            finally { userscope--; }
        }

        private bool KeyPressedCore(int key)
        {
            int strippedkey = key & ~((int)Keys.Alt | (int)Keys.Shift | (int)Keys.Control);
            if ((strippedkey == (int)Keys.ShiftKey) || (strippedkey == (int)Keys.ControlKey) || (strippedkey == (int)Keys.Alt)) key = strippedkey;
            bool repeat = pressedkeys.Contains(strippedkey);

            // Update pressed keys
            if (!repeat) pressedkeys.Add(strippedkey);

			if (key == 0) {
				return false;
			}

            // Add action to active list
            Action[] acts = GetActionsByKey(key);
            bool absorbed = acts.Length > 0;
#if MONO_WINFORMS
            // A shortcut from an inactive mode must not suppress the menu mnemonic.
            if (absorbed && (key & (int)Keys.Alt) != 0)
                absorbed = Array.Exists(acts, a => a.BeginBound || a.EndBound);
#endif
            foreach (Action a in acts) if (!activeactions.Contains(a)) { activeactions.Add(a); TriggerKeys[a] = key; }
            if (InteractionLog.Enabled) foreach (Action a in acts) if (!a.BeginBound) InteractionLog.KeyTrigger(a, key);

            // Invoke actions
            absorbed |= BeginActionByKey(key, repeat);

            return absorbed;
        }

        // This notifies a key has been released
        // Returns true when the key release has been absorbed
        internal bool KeyReleased(int key)
        {
            int strippedkey = key & ~((int)Keys.Alt | (int)Keys.Shift | (int)Keys.Control);

            // Update pressed keys
            if (pressedkeys.Contains(strippedkey)) pressedkeys.Remove(strippedkey);

            // End actions that no longer match
            userscope++;
            try { return EndActiveActions("up", key, null); }
            finally { userscope--; }
        }

        // True while the key's press, modifiers ignored, is still unreleased
        internal bool IsKeyHeld(int key)
        {
            return pressedkeys.Contains(key & ~((int)Keys.Alt | (int)Keys.Shift | (int)Keys.Control));
        }

        // This releases all pressed keys
        internal void ReleaseAllKeys([CallerMemberName] string by = "")
        {
            // Clear pressed keys
            pressedkeys.Clear();

            // End actions
            userscope++;
            try { EndActiveActions("all", 0, by); }
            finally { userscope--; }
        }

        // True when a key or mouse button began the executing action, false for a menu or the command palette
        internal bool CurrentHasTrigger()
        {
            return currentaction != null && TriggerKeys.ContainsKey(currentaction);
        }

        // The key or mouse button (a Keys code, modifiers stripped) that began the executing action; 0 for a menu or the wheel
        internal int CurrentTrigger()
        {
            int key;
            if (currentaction == null || !TriggerKeys.TryGetValue(currentaction, out key)) return 0;
            int code = (int)((Keys)key & Keys.KeyCode);
            switch (code)
            {
                case (int)SpecialKeys.MScrollUp: case (int)SpecialKeys.MScrollDown:
                case (int)SpecialKeys.MScrollLeft: case (int)SpecialKeys.MScrollRight:
                    return 0;
            }
            return code;
        }

        // The keyboard key, without modifiers, that began the executing action; None for a menu, mouse button or wheel
        internal Keys CurrentTriggerKey()
        {
            Keys code = (Keys)CurrentTrigger();
            switch (code)
            {
                case Keys.LButton: case Keys.RButton: case Keys.MButton:
                case Keys.XButton1: case Keys.XButton2:
                    return Keys.None;
            }
            return code;
        }

        // This updates the modifiers
        internal void UpdateModifiers(int mods)
        {
            // Update modifiers
            modifiers = mods;

            // End actions that no longer match
            userscope++;
            try { EndActiveActions("mods", 0, null); }
            finally { userscope--; }
        }

        // This will call the associated actions for a keypress
        // Returns true when the key invokes any action
        internal bool BeginActionByKey(int key, bool repeated)
        {
            bool invoked = false;

            // Get all actions for which a begin is bound
            List<Action> boundactions = new List<Action>(actions.Count);
            foreach (KeyValuePair<string, Action> a in actions)
                if (a.Value.BeginBound) boundactions.Add(a.Value);

            // Go for all actions
            foreach (Action a in boundactions)
            {
                // This action is associated with this key?
                if (a.BeginBound && a.KeyMatches(key) && activeactions.Contains(a))
                {
                    invoked = true;

                    // Allowed to repeat?
                    if (a.Repeat || !(repeated || begunactions.Contains(a)))
                    {
                        // Invoke action
                        begunactions.Add(a);
                        if (InteractionLog.Enabled) InteractionLog.KeyTrigger(a, key);
                        int depth = Action.DelegateDepth;
                        bool volatilebefore = VolatileModeActive();
                        a.Begin();
                        RaiseActionInvoked(a, key, depth, volatilebefore);
                    }
                    else
                    {
                        //General.WriteLogLine("Action \"" + a.Value.Name + "\" failed because it does not support repeating activation!");
                    }
                }
            }

            return invoked;
        }

        // This will end active actions for which the pressed keys do not match
        // Returns true when actions have been ended
        // why, key and by say what ended them, for the interaction log
        private bool EndActiveActions(string why, int key, string by)
        {
            object previous = InteractionLog.BeginEndCause(why, key, by);
            try { return EndMismatchedActions(); }
            finally { InteractionLog.EndEndCause(previous); }
        }

        private bool EndMismatchedActions()
        {
            bool listchanged;
            bool actionsended = false;

            do
            {
                // Go for all active actions
                listchanged = false;
                for (int i = 0; i < activeactions.Count; i++)
                {
                    Action a = activeactions[i];

                    // Go for all pressed keys
                    bool stillactive = false;
                    foreach (int k in pressedkeys)
                    {
                        if ((k == (int)Keys.ShiftKey) || (k == (int)Keys.ControlKey))
                            stillactive |= a.KeyMatches(k);
                        else
                            stillactive |= a.KeyMatches(k | modifiers);
                    }

                    // End the action if no longer matches any of the keys
                    if (!stillactive)
                    {
                        actionsended = true;
                        activeactions.RemoveAt(i);
                        begunactions.Remove(a);
                        listchanged = true;
                        int key;
                        if (TriggerKeys.TryGetValue(a, out key)) TriggerKeys.Remove(a);
                        bool endonly = !a.BeginBound && a.EndBound;
                        int depth = Action.DelegateDepth;
                        bool volatilebefore = VolatileModeActive();
                        a.End();
                        if (endonly) RaiseActionInvoked(a, key, depth, volatilebefore);
                        break;
                    }
                }
            }
            while (listchanged);

            return actionsended;
        }

        // This returns all action names for a given key
        public string[] GetActionNamesByKey(int key)
        {
            List<string> actionnames = new List<string>();

            // Go for all actions
            foreach (KeyValuePair<string, Action> a in actions)
            {
                // This action is associated with this key?
                if (a.Value.KeyMatches(key))
                {
                    // List short name
                    actionnames.Add(a.Value.ShortName);
                }
            }

            // Return result;
            return actionnames.ToArray();
        }

        // This returns all action names for a given key
        public Action[] GetActionsByKey(int key)
        {
            List<Action> actionnames = new List<Action>();

            // Go for all actions
            foreach (KeyValuePair<string, Action> a in actions)
            {
                // This action is associated with this key?
                if (a.Value.KeyMatches(key))
                {
                    // List short name
                    actionnames.Add(a.Value);
                }
            }

            // Return result;
            return actionnames.ToArray();
        }

        #endregion

        #region ================== Exclusive Invokation

        // This resets the exclusive request
        internal void ResetExclusiveRequest()
        {
            exclusiverequested = false;
        }

        /// <summary>
        /// This asks for exclusive invokation of the current BeginAction or EndAction.
        /// Returns true when successull, false when denied (already given to another caller)
        /// </summary>
        public bool RequestExclusiveInvokation()
        {
            if (exclusiverequested) return false; // Already given out

            // Success
            exclusiverequested = true;
            return true;
        }

        #endregion
    }
}
