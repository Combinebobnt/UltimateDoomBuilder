using System;
using System.IO;
using System.Linq;
using System.Reflection;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.IO;
using Xunit;

namespace Builder.Tests
{
	public class MarqueSelectTouchingActionTests
	{
		// The action must act only where the Select touching button is shown
		[Fact]
		public void AvailableOnlyInLinedefsAndSectorsModes()
		{
			Type[] shown = { typeof(LinedefsMode), typeof(SectorsMode) };
			Type[] hidden = { typeof(VerticesMode), typeof(ThingsMode), typeof(BaseVisualMode), typeof(DragSectorsMode), null };
			foreach(Type t in shown)
				Assert.True(BuilderPlug.MarqueSelectTouchingAvailable(t), t.Name);
			foreach(Type t in hidden)
				Assert.False(BuilderPlug.MarqueSelectTouchingAvailable(t), t == null ? "no mode" : t.Name);
		}

		// A held key repeating a toggle flips it back and forth; an unasked default key steals a user's binding
		[Fact]
		public void ActionIsUnboundAndDoesntRepeat()
		{
			Assembly asm = typeof(BuilderPlug).Assembly;
			string res = asm.GetManifestResourceNames().Single(n => n.EndsWith(".Actions.cfg", StringComparison.OrdinalIgnoreCase));
			Configuration cfg = new Configuration();
			using(StreamReader reader = new StreamReader(asm.GetManifestResourceStream(res)))
				cfg.InputConfiguration(reader.ReadToEnd());
			const string name = "togglemarqueselecttouching";
			Assert.True(cfg.SettingExists(name), name);
			Assert.False(cfg.ReadSetting(name + ".repeat", false), name + " repeats");
			Assert.Equal(0, cfg.ReadSetting(name + ".default", 0));
		}
	}
}
