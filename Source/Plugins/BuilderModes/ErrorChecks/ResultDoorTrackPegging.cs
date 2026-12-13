#region ================== Namespaces

using System;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public class ResultDoorTrackPegging : ErrorResult
	{
		#region ================== Variables

		private readonly Linedef line;

		#endregion

		#region ================== Properties

		public override int Buttons { get { return 1; } }
		public override string Button1Text { get { return "Set Lower Unpegged"; } }

		#endregion

		#region ================== Constructor / Destructor

		public ResultDoorTrackPegging(Linedef l)
		{
			line = l;
			viewobjects.Add(l);
			hidden = l.IgnoredErrorChecks.Contains(this.GetType());
			description = "This one-sided line belongs to a door sector but is not lower unpegged, so its texture (a door track) is pegged to the door's ceiling and moves up and down with the door." +
				" Click 'Set Lower Unpegged' to keep it still.";
		}

		#endregion

		#region ================== Methods

		internal override void Hide(bool hide)
		{
			hidden = hide;
			Type t = this.GetType();
			if(hide) line.IgnoredErrorChecks.Add(t);
			else if(line.IgnoredErrorChecks.Contains(t)) line.IgnoredErrorChecks.Remove(t);
		}

		public override string ToString()
		{
			return "Linedef " + line.Index + " is a door track that is not lower unpegged";
		}

		public override void PlotSelection(IRenderer2D renderer)
		{
			renderer.PlotLinedef(line, General.Colors.Selection);
			renderer.PlotVertex(line.Start, ColorCollection.VERTICES);
			renderer.PlotVertex(line.End, ColorCollection.VERTICES);
		}

		public override bool Button1Click(bool batchMode)
		{
			if(!batchMode) General.Map.UndoRedo.CreateUndo("Door track pegging correction");
			line.SetFlag(General.Map.Config.LowerUnpeggedFlag, true);
			General.Map.Map.Update();
			return true;
		}

		#endregion
	}
}
