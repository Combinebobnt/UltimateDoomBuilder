using System;
using System.IO;
using System.Linq;
using System.Reflection;
using CodeImp.DoomBuilder.BuilderModes;
using CodeImp.DoomBuilder.IO;
using Xunit;

namespace Builder.Tests
{
	public class PinOffsetActionTests
	{
		// The pin actions must act only where the pin buttons are shown, never in Things mode or Visual mode
		[Fact]
		public void AvailableOnlyInUdmfGeometryModes()
		{
			Type[] shown = { typeof(VerticesMode), typeof(LinedefsMode), typeof(SectorsMode) };
			Type[] hidden = { typeof(ThingsMode), typeof(BaseVisualMode), typeof(DragSectorsMode), null };
			foreach(Type t in shown)
			{
				Assert.True(BuilderPlug.PinOffsetsAvailable(true, t), t.Name);
				Assert.False(BuilderPlug.PinOffsetsAvailable(false, t), t.Name + " outside UDMF");
			}
			foreach(Type t in hidden)
				Assert.False(BuilderPlug.PinOffsetsAvailable(true, t), t == null ? "no mode" : t.Name);
		}

		// A held key repeating a toggle flips it back and forth; an unasked default key steals a user's binding
		[Fact]
		public void ActionsAreUnboundAndDontRepeat()
		{
			Assembly asm = typeof(BuilderPlug).Assembly;
			string res = asm.GetManifestResourceNames().Single(n => n.EndsWith(".Actions.cfg", StringComparison.OrdinalIgnoreCase));
			Configuration cfg = new Configuration();
			using(StreamReader reader = new StreamReader(asm.GetManifestResourceStream(res)))
				cfg.InputConfiguration(reader.ReadToEnd());
			foreach(string name in new[] { "toggletextureoffsetlock", "toggletextureoffset3dfloorlock" })
			{
				Assert.True(cfg.SettingExists(name), name);
				Assert.False(cfg.ReadSetting(name + ".repeat", false), name + " repeats");
				Assert.Equal(0, cfg.ReadSetting(name + ".default", 0));
			}
		}
	}
}
