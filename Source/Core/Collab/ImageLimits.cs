using CodeImp.DoomBuilder.IO;

namespace CodeImp.DoomBuilder.Collab
{
	// Caps and format ranges the image parser checks
	internal sealed class ImageLimits
	{
		// Flag keys are written raw into TEXTMAP, so they get a fixed rule
		public const int MaxFlagKey = 64;

		public int MaxImageBytes = 1 << 20;
		public int MaxTextureName = 1024;
		public int MaxFieldKey = 256;
		public int MaxFieldString = 65536;
		public int MaxFlags = 1024;
		public int MaxFields = 1024;
		public int MaxTags = 4096;

		// Format tier, on only when built by ForFormat
		public bool CheckFormat;
		public int MinTag, MaxTag;
		public int MinAction, MaxAction;
		public int MinArgument, MaxArgument;
		public int MinEffect, MaxEffect;
		public int MinBrightness, MaxBrightness;
		public int MinThingType, MaxThingType;
		public int MinThingAngle, MaxThingAngle;
		public int MinTextureOffset, MaxTextureOffset;
		public double MinCoordinate, MaxCoordinate;

		// Element counts, for table-level checks; one image cannot check a count
		public int MaxVertices, MaxLinedefs, MaxSidedefs, MaxSectors, MaxThings;

		// A fresh instance each time, so no caller can change another's limits
		public static ImageLimits Default { get { return new ImageLimits(); } }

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
