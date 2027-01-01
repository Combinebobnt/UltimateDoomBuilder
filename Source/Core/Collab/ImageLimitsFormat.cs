using CodeImp.DoomBuilder.IO;

namespace CodeImp.DoomBuilder.Collab
{
	// The limits of a map format, read from its writer
	internal sealed partial class ImageLimits
	{
		public static ImageLimits ForFormat(MapSetIO io)
		{
			ImageLimits l = new ImageLimits();
			l.CheckFormat = true;
			l.MinTag = io.MinTag; l.MaxTag = io.MaxTag;
			l.MinAction = io.MinAction; l.MaxAction = io.MaxAction;
			l.MinArgument = io.MinArgument; l.MaxArgument = io.MaxArgument;
			l.MinEffect = io.MinEffect; l.MaxEffect = io.MaxEffect;
			l.MinBrightness = io.MinBrightness; l.MaxBrightness = io.MaxBrightness;
			l.MinThingType = io.MinThingType; l.MaxThingType = io.MaxThingType;
			l.MinThingAngle = io.MinThingAngle; l.MaxThingAngle = io.MaxThingAngle;
			l.MinTextureOffset = io.MinTextureOffset; l.MaxTextureOffset = io.MaxTextureOffset;
			l.MinCoordinate = io.MinCoordinate; l.MaxCoordinate = io.MaxCoordinate;
			l.MaxVertices = io.MaxVertices; l.MaxLinedefs = io.MaxLinedefs; l.MaxSidedefs = io.MaxSidedefs;
			l.MaxSectors = io.MaxSectors; l.MaxThings = io.MaxThings;
			return l;
		}
	}
}
