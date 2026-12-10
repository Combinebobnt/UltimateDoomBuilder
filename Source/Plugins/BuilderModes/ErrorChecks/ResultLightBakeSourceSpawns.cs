#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public class ResultLightBakeSourceSpawns : ErrorResult
	{
		#region ================== Variables

		private readonly Thing thing;
		private readonly List<string> skillflags;

		#endregion

		#region ================== Properties

		public override int Buttons { get { return 1; } }
		public override string Button1Text { get { return "Clear Skill Flags"; } }

		#endregion

		#region ================== Constructor / Destructor

		public ResultLightBakeSourceSpawns(Thing t, List<string> skillflags)
		{
			this.thing = t;
			this.skillflags = skillflags;
			this.viewobjects.Add(t);
			this.hidden = t.IgnoredErrorChecks.Contains(this.GetType());
			this.description = "This thing is a light source for Bake Light into Textures. With any skill flag set it also spawns in the game, " +
				"where the engine doesn't know it. Clear its skill flags so it only lights the bake.";
		}

		#endregion

		#region ================== Methods

		internal override void Hide(bool hide)
		{
			hidden = hide;
			Type t = this.GetType();
			if(hide) thing.IgnoredErrorChecks.Add(t);
			else if(thing.IgnoredErrorChecks.Contains(t)) thing.IgnoredErrorChecks.Remove(t);
		}

		public override string ToString()
		{
			return "Thing " + thing.Index + " (" + General.Map.Data.GetThingInfo(thing.Type).Title + ") spawns in game on " + string.Join(", ", skillflags.ToArray());
		}

		public override void RenderOverlaySelection(IRenderer2D renderer)
		{
			renderer.RenderThing(thing, General.Colors.Selection, General.Settings.ActiveThingsAlpha);
		}

		// Clears the skill flags only; game mode and other flags stay
		public static void ClearSkillFlags(Thing t)
		{
			foreach(string f in LightBakeSources.SkillFlagsSet(t.GetFlags(), LightBakeSources.SkillFlags(General.Map.Config))) t.SetFlag(f, false);
		}

		public override bool Button1Click(bool batchMode)
		{
			if(!batchMode) General.Map.UndoRedo.CreateUndo("Clear light bake source skill flags");
			ClearSkillFlags(thing);
			General.Map.IsChanged = true;
			General.Map.ThingsFilter.Update();
			return true;
		}

		#endregion
	}
}
