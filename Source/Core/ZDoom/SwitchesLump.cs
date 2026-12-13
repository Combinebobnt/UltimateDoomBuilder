using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace CodeImp.DoomBuilder.ZDoom
{
	// Switch texture names from a Boom SWITCHES lump and the engine's own ANIMDEFS switch list
	internal static class SwitchesLump
	{
		private const int RECORD = 20;

		internal static List<string> Parse(byte[] data, Action<string> warning = null)
		{
			var result = new List<string>();
			for(int offset = 0; offset < data.Length; offset += RECORD)
			{
				if(data.Length - offset < RECORD)
				{
					if(warning != null) warning("Truncated SWITCHES entry");
					break;
				}
				if(data[offset + 18] == 0 && data[offset + 19] == 0) break;
				string off = Name(data, offset), on = Name(data, offset + 9);
				if(off == on) continue;
				result.Add(off);
				result.Add(on);
			}
			return result;
		}

		private static string Name(byte[] data, int offset)
		{
			int length = 0;
			while(length < 9 && data[offset + length] != 0) length++;
			return Encoding.ASCII.GetString(data, offset, length).ToUpperInvariant();
		}

		// Names for the given base game; "any" rows count for every game
		internal static List<string> LoadDefaults(string game)
		{
			var result = new List<string>();
			using(Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("CodeImp.DoomBuilder.Resources.DefaultSwitches.cfg"))
			using(var reader = new StreamReader(stream))
			{
				string line;
				while((line = reader.ReadLine()) != null)
				{
					string[] fields = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
					if(fields.Length != 2 || fields[0].StartsWith("//")) continue;
					if(fields[0] == game || fields[0] == "any") result.Add(fields[1].ToUpperInvariant());
				}
			}
			return result;
		}
	}
}
