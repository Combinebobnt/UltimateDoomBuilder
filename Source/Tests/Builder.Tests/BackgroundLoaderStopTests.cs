using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Windows;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Builder.Tests
{
	// StopBackgroundLoader must end every loader thread, whatever a load does with a thread interrupt
	[Collection("GeneralStatics")]
	public class BackgroundLoaderStopTests : IDisposable
	{
		private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
		private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
		private readonly object previouswindow = typeof(General).GetField("mainwindow", Static)!.GetValue(null);

		public BackgroundLoaderStopTests()
		{
			// A loaded image hands its result to MainWindow.RunOnUIThread
			var window = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
			GC.SuppressFinalize(window);
			typeof(General).GetField("mainwindow", Static)!.SetValue(null, window);
		}

		public void Dispose()
		{
			typeof(General).GetField("mainwindow", Static)!.SetValue(null, previouswindow);
		}

		// Blocks until released, eating any interrupt like a catch-all around a blocking call would
		private sealed class SwallowingImage : ImageData
		{
			internal readonly ManualResetEventSlim Entered = new ManualResetEventSlim();
			internal readonly ManualResetEventSlim Release = new ManualResetEventSlim();
			internal Thread Loader;

			internal SwallowingImage()
			{
				name = shortname = "SWALLOW";
			}

			protected override LocalLoadResult LocalLoadImage()
			{
				Loader = Thread.CurrentThread;
				Entered.Set();
				try { Release.Wait(30000); }
				catch(Exception) { }
				return new LocalLoadResult(null);
			}
		}

		private static void Set(object target, string name, object value) => target.GetType().GetField(name, Instance)!.SetValue(target, value);
		private static T Get<T>(object target, string name) => (T)target.GetType().GetField(name, Instance)!.GetValue(target);
		private static void Call(object target, string name, params object[] args) => target.GetType().GetMethod(name, Instance)!.Invoke(target, args);

		[Fact]
		public void StopEndsALoaderWhoseImageSwallowedTheInterrupt()
		{
			// Only Mono's WinForms is known to run RunOnUIThread inline on an uninitialized MainForm; a throw there kills the run
			if(Type.GetType("Mono.Runtime") == null) return;

			var data = (DataManager)RuntimeHelpers.GetUninitializedObject(typeof(DataManager));
			GC.SuppressFinalize(data);
			Set(data, "syncobject", new object());
			var image = new SwallowingImage();
			Set(data, "imageque", new Queue<ImageData>(new ImageData[] { image }));

			Call(data, "StartBackgroundLoader", false);
			Thread[] loaders = Get<Thread[]>(data, "backgroundloader");
			// A loader left waiting must not keep the test process alive
			foreach(Thread t in loaders) t.IsBackground = true;

			Assert.True(image.Entered.Wait(10000), "no loader took the image");
			var timer = Stopwatch.StartNew();
			while((image.Loader.ThreadState & System.Threading.ThreadState.WaitSleepJoin) == 0 && timer.ElapsedMilliseconds < 5000)
				Thread.Sleep(1);

			Exception failure = null;
			var stopper = new Thread(() =>
			{
				try { Call(data, "EndLoaderThreads"); }
				catch(Exception e) { failure = e; }
			}) { IsBackground = true };
			stopper.Start();

			// The image in progress finishes before its loader ends
			Assert.True(!stopper.Join(300), "the stop returned while a loader was still mid-image");
			image.Release.Set();
			Assert.True(stopper.Join(10000), "the stop is still waiting on a loader thread");
			Assert.Null(failure);
			Assert.True(loaders.All(t => !t.IsAlive), "a loader thread is still running");
		}
	}
}
