#region ================== Namespaces

using System;
using System.Threading.Tasks;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Compilers;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// A bake dialog's Lighting tab values: the map's bake lighting as last read, the dialog's edits, and Apply, which
	// is open while the dialog's own bake purpose is available. A Doom- or Hexen-format map keeps the values in its
	// .dbs (MapManager.LightBakeStore, no undo), any other map on its ZDRayInfo thing.
	internal sealed class LightmapLightingEdit
	{
		#region ================== Variables

		private readonly Func<string> unavailable;
		private LightmapLighting original;
		private LightmapLighting edited;
		private int infocount;

		#endregion

		#region ================== Properties

		public LightmapLighting Edited { get { return edited; } }
		public bool Pending { get { return edited.DiffersFrom(original); } }
		public bool CanApply { get { return unavailable() == null; } }
		public bool Stored { get { return General.Map.LightBakeStore != null; } }
		public Label NoticeLabel { get; private set; }
		public Button ApplyButton { get; private set; }

		public string ApplyTip
		{
			get
			{
				return Stored && CanApply ? "Keeps these values in the map's settings file for the next bake. Not undoable. Baking applies them too."
					: "Writes these values to the map's ZDRayInfo thing as one undo step. Baking applies them too.";
			}
		}

		#endregion

		#region ================== Constructor

		public LightmapLightingEdit(LightmapBakePurpose purpose) : this(() => General.Map.LightmapBakeUnavailable(purpose)) { }

		// unavailable gives the reason Apply is closed, null when it is open
		internal LightmapLightingEdit(Func<string> unavailable)
		{
			this.unavailable = unavailable;
			NoticeLabel = new Label();
			ApplyButton = new Button();
			Reload();
		}

		#endregion

		#region ================== Methods

		public void Reload()
		{
			original = General.Map.ReadLightmapLighting(out infocount);
			edited = original.Clone();
			NoticeLabel.Text = Notice();
		}

		private string Notice()
		{
			// A dialog whose bake can't run on this map says why instead
			if(!CanApply && Stored) return unavailable();
			if(Stored)
			{
				string text = "Doom- and Hexen-format maps keep these values in the map's settings file (.dbs), saved with the map; Apply isn't undoable. " +
					"Per-light and per-surface lm_* keys are UDMF only.";
				if(infocount > 0 && General.Map.LightBakeStore.Count == 0) text += " The map's ZDRayInfo thing gives only the sun angle, until Apply stores one.";
				return text;
			}
			if(!original.HasThing)
				return "Baker default (no ZDRayInfo thing). Apply, or a bake with a changed value, adds one at the map's centre. " +
					"Its first bake differs slightly from a bake without it, since the baker normalises the thing's sun direction but not its default.";
			if(infocount > 1) return infocount + " ZDRayInfo things: the last one is used.";
			return "The map's ZDRayInfo thing. Its thing properties edit the same values.";
		}

		// Writes pending edits when Apply is open; true when anything was written
		public bool Apply()
		{
			if(!Pending || !CanApply) return false;
			General.Map.ApplyLightmapLighting(original, edited);
			Reload();
			return true;
		}

		// Offers pending edits as the dialog closes; false when the close is cancelled
		public bool ConfirmClose(IWin32Window owner, string title, string question)
		{
			if(!Pending || !CanApply) return true;
			DialogResult answer = MessageBox.Show(owner, question, title, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
			if(answer == DialogResult.Cancel) return false;
			if(answer == DialogResult.Yes) Apply();
			return true;
		}

		#endregion
	}

	// The baker's --features, probed off the UI thread once per path. Done runs on the owner's UI thread when the
	// current probe ends.
	internal sealed class LightmapFeatureProbe
	{
		private readonly Control owner;
		private Task<LightmapBakerFeatures> probe;
		private string probepath;

		public event Action Done;

		public bool Probing { get { return probe != null && !probe.IsCompleted; } }

		public LightmapFeatureProbe(Control owner)
		{
			this.owner = owner;
		}

		// With wait, blocks for the answer and probes again when the last one was none, since a probe that timed out isn't cached
		public LightmapBakerFeatures Get(string path, bool wait)
		{
			if(probe == null || probepath != path)
			{
				probepath = path;
				probe = Task.Run(() => LightmapBakerFeatures.Probe(path));
				Task<LightmapBakerFeatures> started = probe;
				started.ContinueWith(t => Finished(started));
			}
			if(!wait) return (probe.IsCompleted ? probe.Result : LightmapBakerFeatures.None);
			if(!probe.Result.IsEmpty) return probe.Result;

			// Stock ZDRay's answer is cached, so this only runs the baker again after a timeout or failure
			probe = Task.FromResult(LightmapBakerFeatures.Probe(path));
			return probe.Result;
		}

		// Raises Done for a probe that ended before the owner had a handle
		public void NotifyIfDone()
		{
			if(probe != null && probe.IsCompleted) Finished(probe);
		}

		private void Finished(Task<LightmapBakerFeatures> finished)
		{
			try
			{
				if(owner.IsDisposed || !owner.IsHandleCreated) return;
				owner.BeginInvoke((Action)delegate
				{
					if(owner.IsDisposed || finished != probe) return;
					if(Done != null) Done();
				});
			}
			catch(InvalidOperationException) { } // the owner closed meanwhile
		}
	}
}
