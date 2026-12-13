#region ================== Namespaces

using System;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public class ResultDoorFacePegging : ErrorResult
	{
		#region ================== Variables

		private readonly Sidedef side;

		#endregion

		#region ================== Properties

		public override int Buttons { get { return 1; } }
		public override string Button1Text { get { return "Clear Upper Unpegged"; } }

		#endregion

		#region ================== Constructor / Destructor

		public ResultDoorFacePegging(Sidedef sd)
		{
			side = sd;
			viewobjects.Add(sd.Line);
			hidden = sd.Line.IgnoredErrorChecks.Contains(this.GetType());
			description = "The upper texture facing this door is upper unpegged, so it stays still while the door opens and closes instead of moving with it." +
				" Click 'Clear Upper Unpegged' to make the door face move with the door.";
		}

		#endregion

		#region ================== Methods

		internal override void Hide(bool hide)
		{
			hidden = hide;
			Type t = this.GetType();
			if(hide) side.Line.IgnoredErrorChecks.Add(t);
			else if(side.Line.IgnoredErrorChecks.Contains(t)) side.Line.IgnoredErrorChecks.Remove(t);
		}

		public override string ToString()
		{
			return "Linedef " + side.Line.Index + " (" + (side.IsFront ? "front" : "back") + " side): door face is upper unpegged";
		}

		public override void PlotSelection(IRenderer2D renderer)
		{
			renderer.PlotLinedef(side.Line, General.Colors.Selection);
			renderer.PlotVertex(side.Line.Start, ColorCollection.VERTICES);
			renderer.PlotVertex(side.Line.End, ColorCollection.VERTICES);
		}

		public override bool Button1Click(bool batchMode)
		{
			if(!batchMode) General.Map.UndoRedo.CreateUndo("Door face pegging correction");
			side.Line.SetFlag(General.Map.Config.UpperUnpeggedFlag, false);
			General.Map.Map.Update();
			return true;
		}

		#endregion
	}
}
