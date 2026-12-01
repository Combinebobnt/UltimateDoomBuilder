using System.Diagnostics;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Windows;

namespace Builder.Tests
{
	public class MonoBeepTests
	{
		// Mono's null audio device spins a pool thread at a full core per beep; the guard must leave none
		[Fact]
		public void WarningBeepsLeaveNoSpinningThread()
		{
			if(Type.GetType("Mono.Runtime") == null) return;

			Process self = Process.GetCurrentProcess();
			self.Refresh();
			TimeSpan before = self.TotalProcessorTime;

			for(int i = 0; i < 3; i++)
			{
				General.MessageBeep(MessageBeepType.Warning);
				Thread.Sleep(200);
			}
			Thread.Sleep(1500);

			self.Refresh();
			double cpums = (self.TotalProcessorTime - before).TotalMilliseconds;
			Assert.True(cpums < 500, "CPU used over the beeps' window: " + cpums.ToString("0") + " ms");
		}
	}
}
