#region ================== Namespaces

using System;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Compilers;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// Polls a running bake on the UI thread for the forms that start one: progress, new log lines and the
	// finish. The form finishes the job with the map (FinishLightmapBake or FinishLightTextureBake).
	internal sealed class LightmapBakeRunner : IDisposable
	{
		private readonly Timer timer = new Timer();
		private int shownlines; // the running bake's lines already reported

		public LightmapBakeJob Job { get; private set; }
		public bool Running { get { return Job != null; } }

		// The status line ("Tracing... (12 s)") and the fraction done, negative when unknown
		public event Action<string, double> Progress;
		// New log lines; replace is true when they are the whole log (older lines were dropped meanwhile)
		public event Action<string[], bool> LogChanged;
		// The baker exited, was cancelled or failed: the job and its exit code. Job is null by then.
		public event Action<LightmapBakeJob, int> Finished;

		public LightmapBakeRunner(int interval = 200)
		{
			timer.Interval = interval;
			timer.Tick += (s, e) => Tick();
		}

		public void Start(LightmapBakeJob job)
		{
			if(Job != null) throw new InvalidOperationException("A bake is already running.");
			Job = job;
			shownlines = 0;
			timer.Start();
		}

		internal void Tick()
		{
			if(Job == null) return;

			string stage;
			double fraction;
			int linecount;
			Job.Baker.Snapshot(out stage, out fraction, out linecount);
			if(Progress != null) Progress(stage + "... (" + Job.Baker.Elapsed.TotalSeconds.ToString("0") + " s)", fraction);
			if(linecount != shownlines)
			{
				// Only new lines are reported, so a long log isn't rewritten every tick
				string[] added = Job.Baker.LinesFrom(shownlines, out linecount);
				if(LogChanged != null) LogChanged(added ?? Job.Baker.Lines, added == null);
				shownlines = linecount;
			}

			int exitcode;
			if(Job.Baker.Poll(out exitcode)) Complete(exitcode);
		}

		public void Cancel()
		{
			if(Job != null) Job.Baker.Cancel();
		}

		// For a closing form: cancels, waits for the baker to exit and finishes
		public void CancelAndWait()
		{
			if(Job == null) return;
			Job.Baker.Cancel();
			Job.Baker.WaitForExit();
			int exitcode;
			Job.Baker.Poll(out exitcode);
			Complete(exitcode);
		}

		private void Complete(int exitcode)
		{
			timer.Stop();
			LightmapBakeJob finished = Job;
			Job = null;
			if(Finished != null) Finished(finished, exitcode);
		}

		public void Dispose()
		{
			timer.Dispose();
		}
	}
}
