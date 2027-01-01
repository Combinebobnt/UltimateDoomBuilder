using System;

namespace CodeImp.DoomBuilder.Collab
{
	// Caps and format ranges the image parser checks
	internal sealed partial class ImageLimits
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

		// Every field, in a fixed order, for a session's start message
		public void Write(ImageWriter w)
		{
			foreach(int v in Caps()) w.I32(v);
			w.Bool(CheckFormat);
			foreach(int v in Ranges()) w.I32(v);
			w.F64(MinCoordinate);
			w.F64(MaxCoordinate);
			foreach(int v in Counts()) w.I32(v);
		}

		private int[] Caps() { return new[] { MaxImageBytes, MaxTextureName, MaxFieldKey, MaxFieldString, MaxFlags, MaxFields, MaxTags }; }

		private int[] Ranges()
		{
			return new[] { MinTag, MaxTag, MinAction, MaxAction, MinArgument, MaxArgument, MinEffect, MaxEffect, MinBrightness, MaxBrightness,
				MinThingType, MaxThingType, MinThingAngle, MaxThingAngle, MinTextureOffset, MaxTextureOffset };
		}

		private int[] Counts() { return new[] { MaxVertices, MaxLinedefs, MaxSidedefs, MaxSectors, MaxThings }; }

		// Throws ImageFormatException on limits no editor would send: a cap over the default's, a range upside down, a count of 0
		public static ImageLimits Read(ImageCursor c)
		{
			ImageLimits d = Default;
			ImageLimits l = new ImageLimits();
			int[] caps = new int[7];
			int[] defaults = d.Caps();
			for(int i = 0; i < caps.Length; i++)
			{
				int at = c.Offset;
				caps[i] = c.I32("limits cap");
				if(caps[i] < 1 || caps[i] > defaults[i]) throw ImageCursor.Refuse(at, "limits cap " + caps[i] + " is outside 1 to " + defaults[i]);
			}
			l.MaxImageBytes = caps[0]; l.MaxTextureName = caps[1]; l.MaxFieldKey = caps[2]; l.MaxFieldString = caps[3];
			l.MaxFlags = caps[4]; l.MaxFields = caps[5]; l.MaxTags = caps[6];

			l.CheckFormat = c.Bool("limits format check");
			int[] r = new int[16];
			for(int i = 0; i < r.Length; i++) r[i] = c.I32("limits range");
			int coordat = c.Offset;
			double mincoord = c.F64("limits minimum coordinate");
			double maxcoord = c.F64("limits maximum coordinate");
			int[] n = new int[5];
			int countat = c.Offset;
			for(int i = 0; i < n.Length; i++) n[i] = c.I32("limits count");

			if(l.CheckFormat)
			{
				for(int i = 0; i < r.Length; i += 2)
					if(r[i] > r[i + 1]) throw ImageCursor.Refuse(coordat - 64 + i * 4, "limits range " + r[i] + " to " + r[i + 1] + " is upside down");
				if(double.IsNaN(mincoord) || double.IsInfinity(mincoord) || double.IsNaN(maxcoord) || double.IsInfinity(maxcoord) || mincoord > maxcoord)
					throw ImageCursor.Refuse(coordat, "limits coordinate range is not finite or upside down");
				foreach(int v in n)
					if(v < 1) throw ImageCursor.Refuse(countat, "limits count " + v + " is under 1");
			}
			else
			{
				// Without the format tier the rest is unused, and kept at the default's zeros so one set of limits has one encoding
				foreach(int v in r) if(v != 0) throw ImageCursor.Refuse(coordat, "limits range set without the format check");
				if(BitConverter.DoubleToInt64Bits(mincoord) != 0 || BitConverter.DoubleToInt64Bits(maxcoord) != 0) throw ImageCursor.Refuse(coordat, "limits coordinates set without the format check");
				foreach(int v in n) if(v != 0) throw ImageCursor.Refuse(countat, "limits count set without the format check");
			}
			l.MinTag = r[0]; l.MaxTag = r[1]; l.MinAction = r[2]; l.MaxAction = r[3]; l.MinArgument = r[4]; l.MaxArgument = r[5];
			l.MinEffect = r[6]; l.MaxEffect = r[7]; l.MinBrightness = r[8]; l.MaxBrightness = r[9]; l.MinThingType = r[10]; l.MaxThingType = r[11];
			l.MinThingAngle = r[12]; l.MaxThingAngle = r[13]; l.MinTextureOffset = r[14]; l.MaxTextureOffset = r[15];
			l.MinCoordinate = mincoord; l.MaxCoordinate = maxcoord;
			l.MaxVertices = n[0]; l.MaxLinedefs = n[1]; l.MaxSidedefs = n[2]; l.MaxSectors = n[3]; l.MaxThings = n[4];
			return l;
		}

		public static bool TryRead(byte[] bytes, out ImageLimits limits, out string error)
		{
			limits = null;
			try
			{
				ImageCursor c = new ImageCursor(bytes, 0, bytes.Length);
				ImageLimits l = Read(c);
				if(c.Remaining != 0) throw ImageCursor.Refuse(c.Offset, c.Remaining + " trailing bytes");
				limits = l;
				error = null;
				return true;
			}
			catch(ImageFormatException e)
			{
				error = e.Message;
				return false;
			}
		}

		// A copy whose caps are no wider than the default's, whatever another side sent
		public ImageLimits Clamp()
		{
			ImageLimits l = (ImageLimits)MemberwiseClone();
			ImageLimits d = Default;
			l.MaxImageBytes = Math.Min(l.MaxImageBytes, d.MaxImageBytes);
			l.MaxTextureName = Math.Min(l.MaxTextureName, d.MaxTextureName);
			l.MaxFieldKey = Math.Min(l.MaxFieldKey, d.MaxFieldKey);
			l.MaxFieldString = Math.Min(l.MaxFieldString, d.MaxFieldString);
			l.MaxFlags = Math.Min(l.MaxFlags, d.MaxFlags);
			l.MaxFields = Math.Min(l.MaxFields, d.MaxFields);
			l.MaxTags = Math.Min(l.MaxTags, d.MaxTags);
			return l;
		}
	}
}
