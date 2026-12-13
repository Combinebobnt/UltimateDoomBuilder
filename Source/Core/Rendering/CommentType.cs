namespace CodeImp.DoomBuilder.Rendering
{
	/// <summary>What the classic modes draw for map comments; cycled by the Toggle Comments action.</summary>
	public enum CommentDisplay
	{
		Off = 0,
		Icons = 1,
		IconsAndText = 2,
	}

	public struct CommentType
	{
		private const string REGULAR = "";
		private const string INFO = "[i]";
		private const string QUESTION = "[?]";
		private const string PROBLEM = "[!]";
		private const string SMILE = "[:]";

		public static readonly string[] Types = new[] { REGULAR, INFO, QUESTION, PROBLEM, SMILE };
		public static readonly string[] Names = new[] { "Regular", "Info", "Question", "Problem", "Smile" };

		private static readonly string[] ICON_RESOURCES = new[] { "CommentRegular", "CommentInfo", "CommentQuestion", "CommentProblem", "CommentSmile" };
		private static System.Drawing.Image[] icons;

		/// <summary>The type's icon as a 16 px bitmap, for lists (the 2D view uses DataManager.CommentTextures).</summary>
		public static System.Drawing.Image GetIcon(int type)
		{
			if(icons == null)
			{
				icons = new System.Drawing.Image[ICON_RESOURCES.Length];
				System.Reflection.Assembly a = typeof(CommentType).Assembly;
				for(int i = 0; i < icons.Length; i++)
				{
					using(System.IO.Stream s = a.GetManifestResourceStream("CodeImp.DoomBuilder.Resources." + ICON_RESOURCES[i] + ".png"))
					using(System.Drawing.Image full = System.Drawing.Image.FromStream(s))
						icons[i] = new System.Drawing.Bitmap(full, 16, 16);
				}
			}
			return icons[type < 0 || type >= icons.Length ? 0 : type];
		}

		/// <summary>Returns the comment without its type prefix; type is the index into Types (0 when there is no prefix).</summary>
		public static string Split(string comment, out int type)
		{
			type = 0;
			if(string.IsNullOrEmpty(comment)) return string.Empty;
			for(int i = 1; i < Types.Length; i++)
			{
				if(comment.StartsWith(Types[i], System.StringComparison.Ordinal))
				{
					type = i;
					return comment.Substring(Types[i].Length);
				}
			}
			return comment;
		}

		public const int LABEL_MAX_LENGTH = 40;

		/// <summary>The short form shown on the map and in the info panels: the first line without the type prefix, cut to LABEL_MAX_LENGTH.</summary>
		public static string LabelText(string comment)
		{
			int type;
			return FirstLine(Split(comment, out type), LABEL_MAX_LENGTH);
		}

		/// <summary>The first non-blank line of the text, cut to max characters with an ellipsis.</summary>
		public static string FirstLine(string text, int max)
		{
			if(string.IsNullOrEmpty(text)) return string.Empty;
			string line = string.Empty;
			foreach(string l in text.Split('\n'))
			{
				line = l.Trim();
				if(line.Length > 0) break;
			}
			return line.Length > max ? line.Substring(0, max - 1).TrimEnd() + "…" : line;
		}
	}
}
