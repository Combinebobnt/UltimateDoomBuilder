using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.IO;
using Xunit;
using UdbAction = CodeImp.DoomBuilder.Actions.Action;

namespace Builder.Tests
{
	public class ActionBindingTests
	{
		private class ModeBase
		{
			[BeginAction("zoomin")]
			[EndAction("zoomin")]
			public virtual void ZoomIn() { }
		}

		private class ModeMiddle : ModeBase { }

		private class ModeLeaf : ModeMiddle { }

		private class ModeOverride : ModeMiddle
		{
			public override void ZoomIn() { }
		}

		private class ModeOverrideOwn : ModeMiddle
		{
			[BeginAction("zoomout")]
			public override void ZoomIn() { }
		}

		private class ModeHiding : ModeBase
		{
			private new void ZoomIn() { }
		}

		private class ModeOverridePastHidden : ModeHiding
		{
			[BeginAction("zoomout")]
			public override void ZoomIn() { }
		}

		private class NoActions
		{
			public void ZoomIn() { }
		}

		private static int Delegates(UdbAction action, string field)
		{
			return ((List<ActionDelegate>)typeof(UdbAction).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(action)).Count;
		}

		// Binding and unbinding share a per-type method list: a later cycle must bind and unbind exactly what the first did
		[Fact]
		public void RepeatedBindAndUnbindReturnEachActionToItsStart()
		{
			ActionManager manager = (ActionManager)FormatterServices.GetUninitializedObject(typeof(ActionManager));
			Dictionary<string, UdbAction> actions = new Dictionary<string, UdbAction>();
			foreach(string name in new[] { "zoomin", "zoomout" })
			{
				Configuration cfg = new Configuration();
				cfg.InputConfiguration("test { }");
				actions.Add(Full(name), new UdbAction(cfg, Full(name), "test", 0, 0));
			}
			typeof(ActionManager).GetField("actions", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(manager, actions);
			UdbAction zoomin = actions[Full("zoomin")], zoomout = actions[Full("zoomout")];

			for(int cycle = 0; cycle < 2; cycle++)
			{
				ModeOverrideOwn a = new ModeOverrideOwn(), b = new ModeOverrideOwn();
				NoActions none = new NoActions();
				manager.BindMethods(a); manager.BindMethods(b); manager.BindMethods(none);
				Assert.Equal(2, Delegates(zoomin, "begindelegates"));
				Assert.Equal(2, Delegates(zoomin, "enddelegates"));
				Assert.Equal(2, Delegates(zoomout, "begindelegates"));
				Assert.Equal(0, Delegates(zoomout, "enddelegates"));
				manager.UnbindMethods(a); manager.UnbindMethods(none);
				Assert.True(zoomin.IsBeginBoundTo(b) && !zoomin.IsBeginBoundTo(a));
				manager.UnbindMethods(b);
				foreach(UdbAction action in actions.Values)
				{
					Assert.Equal(0, Delegates(action, "begindelegates"));
					Assert.Equal(0, Delegates(action, "enddelegates"));
				}
			}
		}

		private static List<string> Names(System.Type type, System.Type attributetype)
		{
			MethodInfo m = type.GetMethod("ZoomIn", BindingFlags.Instance | BindingFlags.Public);
			return ActionManager.GetActionNames(m, attributetype, typeof(ActionBindingTests).Assembly);
		}

		private static string Full(string action)
		{
			return typeof(ActionBindingTests).Assembly.GetName().Name.ToLowerInvariant() + "_" + action;
		}

		// Mono returned the base's attribute twice through a subclass, so one wheel notch zoomed two steps
		[Fact]
		public void InheritedVirtualActionMethodBindsEachActionOnce()
		{
			System.Type[] types = { typeof(ModeBase), typeof(ModeMiddle), typeof(ModeLeaf), typeof(ModeOverride) };
			foreach(System.Type type in types)
			{
				Assert.Equal(new List<string> { Full("zoomin") }, Names(type, typeof(BeginActionAttribute)));
				Assert.Equal(new List<string> { Full("zoomin") }, Names(type, typeof(EndActionAttribute)));
			}
		}

		[Fact]
		public void OverrideKeepsItsOwnActionAndTheInheritedOne()
		{
			foreach(System.Type type in new[] { typeof(ModeOverrideOwn), typeof(ModeOverridePastHidden) })
			{
				List<string> names = Names(type, typeof(BeginActionAttribute));
				names.Sort();
				Assert.Equal(new List<string> { Full("zoomin"), Full("zoomout") }, names);
			}
		}
	}
}
