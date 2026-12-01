#region ================== Namespaces

using System;
using CodeImp.DoomBuilder.Geometry;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// Angles (Doom degrees) the thing placement tools give the things they place
	public static class PlacementAngles
	{
		// Turning steps of the rotate actions: 45 when sprites have 8 rotations, else 5
		public static int RotateStep(bool doomangles)
		{
			return doomangles ? 45 : 5;
		}

		// An angle turned by increment, kept on 45° steps when doomangles is set (as Things mode rotates)
		public static int Turn(int angle, int increment, bool doomangles)
		{
			int newangle = angle + increment;
			if(doomangles) newangle = newangle / 45 * 45;
			return General.ClampAngle(newangle);
		}

		// A random angle on 45° steps when doomangles is set, else on 5° steps
		public static int Random(Random rng, bool doomangles)
		{
			return doomangles ? rng.Next(8) * 45 : rng.Next(72) * 5;
		}

		// The angle from pos toward target (or away from it), rounded to 45° when doomangles is set
		public static int Facing(Vector2D pos, Vector2D target, bool away, bool doomangles)
		{
			if(pos == target) return 0;
			double angle = Vector2D.GetAngle(target, pos);
			if(away) angle += Angle2D.PI;
			int doomangle = Angle2D.RealToDoom(angle);
			if(doomangles) doomangle = (int)Math.Round(doomangle / 45.0) * 45;
			return General.ClampAngle(doomangle);
		}
	}
}
