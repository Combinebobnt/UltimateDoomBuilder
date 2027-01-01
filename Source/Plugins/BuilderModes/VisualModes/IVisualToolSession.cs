#region ================== Namespaces

using System.Collections.Generic;
using CodeImp.DoomBuilder.Geometry;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// A Visual mode tool that owns the select (primary) and edit (secondary) buttons while it is on
	internal interface IVisualToolSession
	{
		// Names the tool in the status line when something turns it off
		string Name { get; }

		// True when an undo or redo turns the tool off instead of ending its stroke
		bool EndsOnUndo { get; }

		void PrimaryBegin();
		void PrimaryEnd();
		void SecondaryBegin();
		void SecondaryEnd();

		// Called every processor tick, after picking
		void Process(long deltatime);

		// Ends a held stroke but keeps the tool on (undo, redo)
		void EndStroke();

		// Ends the stroke and turns the tool off
		void End(string reason);

		// Adds the tool's overlay lines for this frame
		void AddOverlay(List<Line3D> lines);

		// The grid patch to draw this frame, if any: radius map units around centre, on plane
		bool GridPatch(out Plane plane, out Vector2D centre, out double radius);
	}
}
