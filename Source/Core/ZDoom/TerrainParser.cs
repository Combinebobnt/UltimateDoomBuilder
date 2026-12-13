using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Data;

namespace CodeImp.DoomBuilder.ZDoom
{
	internal sealed class TerrainParser : ZDTextParser
	{
		internal override ScriptType ScriptType { get { return ScriptType.TERRAIN; } }
		
		private readonly HashSet<string> terrainnames;
		public HashSet<string> TerrainNames { get { return terrainnames; } }

		// floor <flat> <terrain> mappings, last one wins
		private readonly Dictionary<string, string> floorterrains;
		public Dictionary<string, string> FloorTerrains { get { return floorterrains; } }

		// floor lines that added a mapping or changed one, counted across every Parse
		public int FloorChanges { get; private set; }

		// Zandronum's classic scanner breaks names at whitespace, {}|= and comment starts (; // /*), so WATR-A and A/B stay whole
		private const string FLOOR_OPERAND_TOKENS = "{}|=;";

		public TerrainParser()
		{
			terrainnames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			floorterrains = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		}

		// A parser holding the engine's built-in floor mappings for the current base game
		internal static TerrainParser LoadDefaults()
		{
			TerrainParser parser = new TerrainParser();
			using(Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("CodeImp.DoomBuilder.Resources.DefaultTerrain.txt"))
			{
				MemoryStream copy = new MemoryStream();
				stream.CopyTo(copy);
				copy.Position = 0;
				DataLocation location = new DataLocation(DataLocation.RESOURCE_DIRECTORY, "UDB built-in TERRAIN", false, false, false, null);
				if(!parser.Parse(new TextResourceData(copy, location, "DefaultTerrain.txt"), true)) parser.LogError();
			}
			return parser;
		}

		public override bool Parse(TextResourceData data, bool clearerrors)
		{
			//mxd. Already parsed?
			if(!base.AddTextResource(data))
			{
				if(clearerrors) ClearError();
				return true;
			}

			// Cannot process?
			if(!base.Parse(data, clearerrors)) return false;

			// Continue until at the end of the stream
			bool skipdefinitions = false;
			int skipdepth = 0;
			while(SkipWhitespace(true))
			{
				string token = ReadToken().ToLowerInvariant();
				if(string.IsNullOrEmpty(token)) continue;

				// As Zandronum's ParseOuter: an endif in any case ends a skipped block, unless it is inside braces
				if(skipdefinitions)
				{
					if(token == "{") skipdepth++;
					else if(token == "}") skipdepth = Math.Max(0, skipdepth - 1);
					else if(token == "endif" && skipdepth == 0) skipdefinitions = false;
					continue;
				}

				switch(token)
				{
					case "ifdoom":
					case "ifheretic":
					case "ifhexen":
					case "ifstrife":
						skipdefinitions = !GameType.BlockMatches(token.Substring(2), General.Map.Config.BaseGame);
						break;

					case "terrain":
						SkipWhitespace(true);
						token = ReadToken();
						if(string.IsNullOrEmpty(token))
						{
							ReportError("Expected terrain name");
							return false;
						}

						// Add to collection
						if(!terrainnames.Contains(token)) terrainnames.Add(token);
						break;

					case "floor":
						SkipWhitespace(true);
						string flat = StripQuotes(ReadToken(FLOOR_OPERAND_TOKENS));
						if(string.IsNullOrEmpty(flat))
						{
							ReportError("Expected flat name");
							return false;
						}
						SkipWhitespace(true);
						string terrain = StripQuotes(ReadToken(FLOOR_OPERAND_TOKENS));
						if(string.IsNullOrEmpty(terrain))
						{
							ReportError("Expected terrain name");
							return false;
						}
						string old;
						if(!floorterrains.TryGetValue(flat, out old) || old != terrain) FloorChanges++;
						floorterrains[flat] = terrain;
						break;

					case "{":
						// Skip inner properties
						do
						{
							SkipWhitespace(true);
							token = ReadToken();
						} while(!string.IsNullOrEmpty(token) && token != "}");
						break;
				}
			}

			return true;
		}
	}
}
