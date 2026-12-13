#region ================== Namespaces

using System;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public class ResultRevealedTextureMissing : ErrorResult
	{
		#region ================== Variables

		private readonly Sidedef side;
		private readonly SidedefPart part;
		private readonly Sector mover;
		private readonly string movement;
		private static string imagename = "-";

		#endregion

		#region ================== Properties

		public override int Buttons { get { return 2; } }
		public override string Button1Text { get { return "Use Neighbour Texture"; } }
		public override string Button2Text { get { return "Browse Texture..."; } }

		#endregion

		#region ================== Constructor / Destructor

		public ResultRevealedTextureMissing(Sidedef sd, SidedefPart part, Sector mover, SectorTravel travel)
		{
			this.side = sd;
			this.part = part;
			this.mover = mover;
			MoverKind kind = part == SidedefPart.Upper ? MoverKind.Door : MoverKind.Lift;
			string what = travel.IsDoor && travel.IsLift ? "door or lift" : (travel.IsDoor ? "door" : "lift");
			this.movement = "sector " + mover.Index + "'s " + what + " moves";
			this.viewobjects.Add(sd);
			this.hidden = sd.IgnoredErrorChecks.Contains(this.GetType());
			imagename = "-";
			this.description = "This " + (part == SidedefPart.Upper ? "upper" : "lower") + " texture is not needed at rest, but shows while " +
				movement + " (" + travel.Describe(kind) + "). Without it the wall shows a 'Hall Of Mirrors' effect during travel." +
				" 'Use Neighbour Texture' takes the texture most used on the same part around that sector." +
				" On a line with no action or tag between untagged sectors, the editor's automatic removal of unneeded textures can clear it again.";
		}

		#endregion

		#region ================== Methods

		internal override void Hide(bool hide)
		{
			hidden = hide;
			Type t = this.GetType();
			if(hide) side.IgnoredErrorChecks.Add(t);
			else if(side.IgnoredErrorChecks.Contains(t)) side.IgnoredErrorChecks.Remove(t);
		}

		public override string ToString()
		{
			return "Linedef " + side.Line.Index + " (" + (side.IsFront ? "front" : "back") + " side): " +
				(part == SidedefPart.Upper ? "upper" : "lower") + " texture is missing and shows when " + movement;
		}

		public override void PlotSelection(IRenderer2D renderer)
		{
			renderer.PlotLinedef(side.Line, General.Colors.Selection);
			renderer.PlotVertex(side.Line.Start, ColorCollection.VERTICES);
			renderer.PlotVertex(side.Line.End, ColorCollection.VERTICES);
		}

		// Fix with the neighbours' texture, else the default
		public override bool Button1Click(bool batchMode)
		{
			if(!batchMode) General.Map.UndoRedo.CreateUndo("Revealed texture correction");
			string name = MoverTravel.NeighbourTexture(side, part, mover);
			if(name == null)
			{
				General.Settings.FindDefaultDrawSettings();
				name = part == SidedefPart.Upper ? General.Map.Options.DefaultTopTexture : General.Map.Options.DefaultBottomTexture;
			}
			Apply(name);
			return true;
		}

		public override bool Button2Click(bool batchMode)
		{
			if(!batchMode) General.Map.UndoRedo.CreateUndo("Revealed texture correction");
			if(imagename == "-") imagename = General.Interface.BrowseTexture(General.Interface, imagename);
			if(imagename == "-") return false;
			Apply(imagename);
			return true;
		}

		private void Apply(string name)
		{
			if(part == SidedefPart.Upper) side.SetTextureHigh(name);
			else side.SetTextureLow(name);
			General.Map.Map.Update();
		}

		#endregion
	}
}
