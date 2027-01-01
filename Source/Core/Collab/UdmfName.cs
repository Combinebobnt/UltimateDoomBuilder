namespace CodeImp.DoomBuilder.Collab
{
	// UniValue.ValidateName's rule without the editor; a test holds the two equal
	internal static class UdmfName
	{
		private const string NameChars = "abcdefghijklmnopqrstuvwxyz0123456789_";
		private const string StartChars = "abcdefghijklmnopqrstuvwxyz_";

		// The valid part of a UDMF field name
		public static string Validate(string name)
		{
			string fieldname = name.Trim().ToLowerInvariant();
			System.Text.StringBuilder valid = new System.Text.StringBuilder(fieldname.Length);
			for(int c = 0; c < fieldname.Length; c++)
			{
				string chars = valid.Length > 0 ? NameChars : StartChars;
				if(chars.IndexOf(fieldname[c]) > -1) valid.Append(fieldname[c]);
			}
			return valid.ToString();
		}
	}
}
