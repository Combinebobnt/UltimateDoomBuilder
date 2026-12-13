#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Geometry;

#endregion

namespace CodeImp.DoomBuilder.Editing
{
	// Where one copy of an array duplicate goes: turned about Pivot, then moved by Offset
	public struct ArrayPlacement
	{
		public int Index;
		public Vector2D Offset;
		public double Rotation;
		public Vector2D Pivot;

		public Vector2D Apply(Vector2D p)
		{
			if(Rotation != 0.0) p = PivotMath.RotatedAbout(p, Pivot, Rotation);
			return p + Offset;
		}
	}

	public struct CapturedThing
	{
		public Vector2D Position;
		public float Size;
		public double Angle;
	}

	// A selection captured by CopyPasteManager.CaptureSelection: its payload, element counts and what a preview draws
	public sealed class CapturedSelection
	{
		public byte[] Payload;
		public int VertexCount, LinedefCount, SidedefCount, SectorCount, ThingCount;
		public readonly List<Line2D> Lines = new List<Line2D>();
		public readonly List<CapturedThing> Things = new List<CapturedThing>();

		// Every captured vertex and thing position
		public readonly List<Vector2D> Points = new List<Vector2D>();

		public bool IsEmpty { get { return Points.Count == 0; } }

		// The center of the points' bounding box
		public Vector2D Center
		{
			get
			{
				if(Points.Count == 0) return new Vector2D();
				double minx = double.MaxValue, miny = double.MaxValue, maxx = double.MinValue, maxy = double.MinValue;
				foreach(Vector2D p in Points)
				{
					minx = Math.Min(minx, p.x); miny = Math.Min(miny, p.y);
					maxx = Math.Max(maxx, p.x); maxy = Math.Max(maxy, p.y);
				}
				return new Vector2D((minx + maxx) * 0.5, (miny + maxy) * 0.5);
			}
		}
	}

	// Placement lists for array duplicate; copy k (1-based) of n new copies, the original staying put
	public static class ArrayDuplicate
	{
		public const int MAX_COPIES = 128;

		public static List<ArrayPlacement> Linear(int copies, Vector2D offset)
		{
			List<ArrayPlacement> result = new List<ArrayPlacement>(Math.Max(copies, 0));
			for(int k = 1; k <= copies; k++)
				result.Add(new ArrayPlacement { Index = k, Offset = offset * k });
			return result;
		}

		// Step in degrees, counterclockwise. Without rotate, a copy keeps its orientation and only its center swings round.
		public static List<ArrayPlacement> Radial(int copies, Vector2D pivot, double stepdegrees, bool rotate, Vector2D selectioncenter)
		{
			List<ArrayPlacement> result = new List<ArrayPlacement>(Math.Max(copies, 0));
			for(int k = 1; k <= copies; k++)
			{
				double angle = Angle2D.DegToRad(stepdegrees * k);
				if(rotate)
				{
					result.Add(new ArrayPlacement { Index = k, Rotation = angle, Pivot = pivot });
				}
				else
				{
					Vector2D moved = PivotMath.RotatedAbout(selectioncenter, pivot, angle);
					result.Add(new ArrayPlacement { Index = k, Offset = moved - selectioncenter });
				}
			}
			return result;
		}

		public static double FillCircleStep(int copies)
		{
			return 360.0 / (Math.Max(copies, 0) + 1);
		}
	}
}
