using System.Reflection;
using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Map.Conversion;
using CodeImp.DoomBuilder.Windows;

namespace Builder.Tests
{
	public class MapFormatConverterTests
	{
		private static string ConfigFolder
		{
			get { return Path.Combine(Path.GetDirectoryName(typeof(XlatTable).Assembly.Location), "Configurations"); }
		}

		private static readonly Dictionary<string, FormatProfile> profiles = new Dictionary<string, FormatProfile>();

		private static FormatProfile Profile(string name)
		{
			lock(profiles)
			{
				FormatProfile p;
				if(!profiles.TryGetValue(name, out p))
					profiles[name] = p = FormatProfile.FromConfigurationFile(Path.Combine(ConfigFolder, name + ".cfg"), Path.Combine(ConfigFolder, "Xlat"));
				return p;
			}
		}

		private static LineRecord DoomRecord(int type, int tag, int bits = 0)
		{
			return new LineRecord { Action = type, Tags = new List<int> { tag }, Bits = bits };
		}

		private static MapRecords Convert(MapRecords map, string from, string to, out ConversionReport report)
		{
			report = new ConversionReport();
			return MapFormatConverter.Convert(map, Profile(from), Profile(to), report);
		}

		private const string AlphaWritten = "written on the line";

		private static LineRecord UdmfRecord(int id, int action = 0, int arg0 = 0, int arg1 = 0, int arg2 = 0)
		{
			LineRecord r = new LineRecord { Action = action, Args = new[] { arg0, arg1, arg2, 0, 0 }, Tags = new List<int> { id } };
			if(action != 0) r.Flags["playercross"] = true;
			return r;
		}

		private static string Indices(ConversionReport report, Func<ConversionIssue, bool> match)
		{
			return string.Join(",", report.Issues.Where(i => i.Element == ConversionElement.Linedef && match(i)).Select(i => i.Index).OrderBy(i => i));
		}

		[Fact]
		public void Profiles_ReadFormatTablesAndWhatTheTargetOffers()
		{
			FormatProfile gz = Profile("GZDoom_DoomDoom"), vanilla = Profile("Doom_DoomDoom"), boom = Profile("Boom_DoomDoom");
			Assert.Equal(MapFormat.Doom, gz.Format);
			Assert.Equal(MapFormat.Hexen, Profile("GZDoom_DoomHexen").Format);
			Assert.Equal(MapFormat.Udmf, Profile("GZDoom_DoomUDMF").Format);
			Assert.NotEmpty(Profile("GZDoom_DoomHexen").LineFlagTable);
			Assert.NotEmpty(gz.ThingFlagTable);
			Assert.Null(Profile("Eternity_DoomUDMF")); // other UDMF namespaces have other special sets
			Assert.Null(Profile("DSDADoom_DoomUDMF"));
			Assert.Null(Profile("Eternity_Doom2Doom")); // no xlattranslator
			Assert.NotNull(Profile("Zandronum_DoomUDMF"));

			Assert.True(gz.OffersLineType(340) && gz.OffersLineType(0x3c01), "GZDoom reads every xlat type");
			Assert.True(boom.OffersLineType(260) && boom.OffersLineType(0x3c01), "Boom has its types and generalized ranges");
			Assert.False(boom.OffersLineType(340), "Boom has no ZDoom slope type");
			Assert.True(vanilla.OffersLineType(1) && !vanilla.OffersLineType(260) && !vanilla.OffersLineType(0x3c01), "vanilla has neither");

			Assert.Equal(0x3fff, gz.DoomLineFlagBits); // doom.txt's bits 0-13
			Assert.Equal(0x1ff, vanilla.DoomLineFlagBits);
			Assert.True(boom.OffersSectorType(9 | 0x80) && !vanilla.OffersSectorType(9 | 0x80), "generalized sector bits");
		}

		// Every Doom type through UDMF and Hexen and back: the same line, or a tie the engine reads the same, or a reported loss
		[Fact]
		public void DoomRoundTrip_EveryTypeKeepsItsLineOrIsReported()
		{
			FormatProfile doom = Profile("GZDoom_DoomDoom");
			LineXlat x = doom.Lines;
			List<int> types = new List<int>(x.Table.SimpleLines.Keys);
			foreach(XlatBoomRange b in x.Table.BoomRanges)
				for(int t = b.FirstType; t <= b.LastType; t += 5) types.Add(t);
			types.Sort();

			MapRecords map = new MapRecords();
			foreach(int type in types)
			{
				map.Lines.Add(DoomRecord(type, 23));
				map.Lines.Add(DoomRecord(type, 0, 0x200 | 0x20 | 0x4)); // passthrough, secret, two-sided
			}

			// The binary load: every tag-23 line gets the last tag-23 TranslucentLine's alpha, and additive if any of them is
			// A UDMF load still reaches the lines up to the last one, so only the lines after it need the alpha written
			double alpha23 = 1.0;
			int last23 = -1, lastadditive23 = -1;
			for(int i = 0; i < map.Lines.Count; i++)
			{
				LineRecord l = map.Lines[i];
				CanonicalLine c = x.Translate(l.Action, l.Bits, l.Tags[0]);
				if(c.Special != 208 || l.Tags[0] != 23) continue;
				alpha23 = c.Args[1] / 255.0;
				if(c.Args[2] != 0) lastadditive23 = i;
				last23 = i;
			}
			bool additive23 = lastadditive23 >= 0;
			List<int> needed = Enumerable.Range(0, map.Lines.Count).Where(i => map.Lines[i].Tags[0] == 23 && (i > last23 || i > lastadditive23 && additive23)).ToList();

			List<string> failures = new List<string>();
			foreach(string via in new[] { "GZDoom_DoomUDMF", "GZDoom_DoomHexen" })
			{
				ConversionReport there, back;
				MapRecords mid = Convert(map, "GZDoom_DoomDoom", via, out there);
				MapRecords result = Convert(mid, via, "GZDoom_DoomDoom", out back);

				// A UDMF load reaches only the tag-23 lines up to each TranslucentLine, so the later ones carry the result themselves
				List<ConversionIssue> written = there.Issues.Where(i => i.Message.Contains(AlphaWritten)).ToList();
				if(via.EndsWith("UDMF") && !written.Select(i => i.Index).SequenceEqual(needed))
					failures.Add(via + ": wrote " + written.Count + " lines, " + needed.Count + " needed: " + string.Join(",", written.Select(i => i.Index).Take(10)));
				foreach(ConversionIssue i in written)
				{
					LineRecord m = mid.Lines[i.Index];
					double alpha = i.Index > last23 ? alpha23 : 1.0;
					if(i.Severity != ConversionSeverity.Note || map.Lines[i.Index].Tags[0] != 23 || m.Alpha != alpha || m.Additive != additive23)
						failures.Add(via + " line " + i.Index + " tag " + map.Lines[i.Index].Tags[0] + ": wrote alpha " + m.Alpha + " additive " + m.Additive + ", expected " + alpha + " " + additive23);
				}

				// Every tag-23 line is ID 23, which the map's TranslucentLine types refer to, so Hexen reports IDs everywhere; only other reasons may skip a line
				string[] known = { "has no Hexen equivalent", "doesn't fit Hexen's one-byte action", "doesn't fit Hexen's one byte", "has no Doom type the target offers" };
				List<ConversionIssue> issues = there.Issues.Concat(back.Issues).Except(written).ToList();
				var lossy = issues.Where(i => i.Element == ConversionElement.Linedef && !i.Message.StartsWith("line ID") && !i.Message.StartsWith("tag ")).ToList();
				HashSet<int> reported = new HashSet<int>(lossy.Select(i => i.Index));
				HashSet<int> idreported = new HashSet<int>(issues.Where(i => i.Message.StartsWith("line ID")).Select(i => i.Index));
				foreach(ConversionIssue i in lossy) if(!known.Any(k => i.Message.Contains(k))) failures.Add(via + " unexpected: " + i);
				if(via.EndsWith("UDMF") && issues.Count > 0) failures.Add(via + ": UDMF reported " + string.Join("; ", issues.Take(5)));
				if(back.HasDropped(ConversionElement.Linedef, "field alpha") || back.HasDropped(ConversionElement.Linedef, "field renderstyle")) failures.Add(via + ": the written alpha is reported dropped on the way back");

				for(int i = 0; i < map.Lines.Count; i++)
				{
					LineRecord a = map.Lines[i], r = result.Lines[i];
					if(reported.Contains(i)) continue;
					string what = via + " line " + i + " type " + a.Action + " bits " + a.Bits;
					// Hexen has no passthrough bit; the engine only reads it on use lines, which UseThrough carries
					bool idlepassthrough = via.EndsWith("Hexen") && (a.Bits ^ r.Bits) == 0x200 && x.Translate(a.Action, a.Bits, 0).Activation != LineActivation.UseThrough;
					if(r.Bits != a.Bits && !idlepassthrough) failures.Add(what + ": bits became " + r.Bits);
					if(r.Tags[0] != a.Tags[0] && !idreported.Contains(i) && x.Translate(a.Action, a.Bits, a.Tags[0]).Special != 0) failures.Add(what + ": tag became " + r.Tags[0]);
					if(r.Action == a.Action) continue;
					CanonicalLine ca = x.Translate(a.Action, a.Bits, a.Tags[0]), cr = x.Translate(r.Action, r.Bits, r.Tags[0]);
					HexenLineCodec.ClearIdArg(ca);
					HexenLineCodec.ClearIdArg(cr);
					if(!ca.SameSpecial(cr)) failures.Add(what + ": became type " + r.Action + ", " + ca + " vs " + cr);
				}
			}
			Assert.True(failures.Count == 0, failures.Count + " failures:\n" + string.Join("\n", failures.Take(40)));
		}

		// A binary load runs TranslucentLine after every line exists, a UDMF load before the later lines are copied in (udmf.cpp)
		[Fact]
		public void TranslucentLine_ToUdmfWritesAlphaOnlyOnLaterTargets()
		{
			MapRecords map = new MapRecords();
			map.Lines.Add(DoomRecord(0, 7));
			map.Lines.Add(DoomRecord(260, 7)); // TranslucentLine(7, 168)
			map.Lines.Add(DoomRecord(0, 7));
			map.Lines.Add(DoomRecord(287, 8)); // TranslucentLine(8, 128, additive)
			map.Lines.Add(DoomRecord(0, 8));
			map.Lines.Add(DoomRecord(0, 8));
			ConversionReport report;
			MapRecords udmf = Convert(map, "GZDoom_DoomDoom", "GZDoom_DoomUDMF", out report);

			Assert.Equal("2,4,5", Indices(report, i => i.Message.Contains(AlphaWritten)));
			Assert.All(report.Issues, i => Assert.Equal(ConversionSeverity.Note, i.Severity));
			Assert.Contains("TranslucentLine on line 1 (ID 7)", report.Issues[0].Message);
			Assert.Equal(168 / 255.0, udmf.Lines[2].Alpha);
			Assert.False(udmf.Lines[2].Additive);
			Assert.Equal(new[] { "alpha" }, udmf.Lines[2].Fields);
			foreach(int i in new[] { 4, 5 })
			{
				Assert.Equal(128 / 255.0, udmf.Lines[i].Alpha);
				Assert.True(udmf.Lines[i].Additive);
				Assert.Equal(new[] { "alpha", "renderstyle" }, udmf.Lines[i].Fields);
			}
			foreach(int i in new[] { 0, 1, 3 })
				Assert.True(udmf.Lines[i].Alpha == 1.0 && !udmf.Lines[i].Additive && udmf.Lines[i].Fields.Count == 0, "line " + i);

			// And back: the Doom load reproduces the written fields, so nothing is reported and the lines are the same
			MapRecords back = Convert(udmf, "GZDoom_DoomUDMF", "GZDoom_DoomDoom", out report);
			Assert.True(report.Issues.Count == 0 && report.Dropped.Count == 0, report.ToString());
			for(int i = 0; i < map.Lines.Count; i++)
				Assert.True(back.Lines[i].Action == map.Lines[i].Action && back.Lines[i].Bits == map.Lines[i].Bits && back.Lines[i].Tags.SequenceEqual(map.Lines[i].Tags), "line " + i);
		}

		[Fact]
		public void TranslucentLine_HexenToUdmfAndBack()
		{
			MapRecords map = new MapRecords();
			map.Lines.Add(new LineRecord { Action = 208, Args = new[] { 5, 128, 0, 0, 0 } }); // TranslucentLine(5, 128): its own ID is 5
			map.Lines.Add(new LineRecord { Action = 121, Args = new[] { 5, 0, 0, 0, 0 } }); // Line_SetIdentification(5)
			map.Lines.Add(new LineRecord { Action = 208, Args = new[] { 6, 64, 1, 0, 0 } });
			map.Lines.Add(new LineRecord { Action = 121, Args = new[] { 6, 0, 0, 0, 0 } });
			ConversionReport report;
			MapRecords udmf = Convert(map, "GZDoom_DoomHexen", "GZDoom_DoomUDMF", out report);
			Assert.Equal("1,3", Indices(report, i => i.Message.Contains(AlphaWritten)));
			Assert.Equal(128 / 255.0, udmf.Lines[1].Alpha);
			Assert.True(udmf.Lines[3].Alpha == 64 / 255.0 && udmf.Lines[3].Additive);
			Assert.True(udmf.Lines[0].Fields.Count == 0 && udmf.Lines[2].Fields.Count == 0);

			MapRecords back = Convert(udmf, "GZDoom_DoomUDMF", "GZDoom_DoomHexen", out report);
			Assert.True(report.Issues.Count == 0 && report.Dropped.Count == 0, report.ToString());
			for(int i = 0; i < map.Lines.Count; i++)
				Assert.True(back.Lines[i].Action == map.Lines[i].Action && back.Lines[i].Args.SequenceEqual(map.Lines[i].Args), "line " + i + ": " + back.Lines[i].Action + "(" + string.Join(", ", back.Lines[i].Args) + ")");

			// A Hexen 3D floor line gets its ID only after TranslucentLine has run (Spawn3DFloors), so it stays opaque
			map = new MapRecords();
			map.Lines.Add(new LineRecord { Action = 208, Args = new[] { 5, 128, 0, 0, 0 } });
			map.Lines.Add(new LineRecord { Action = 160, Args = new[] { 1, 1, 8, 255, 5 } }); // Sector_Set3DFloor, line ID 5 in arg4
			udmf = Convert(map, "GZDoom_DoomHexen", "GZDoom_DoomUDMF", out report);
			Assert.True(report.Issues.Count == 0 && udmf.Lines[1].Alpha == 1.0, report.ToString());
		}

		[Fact]
		public void TranslucentLine_ToUdmfFollowsTheLastOneAndTheAdditiveBit()
		{
			// Two on one ID: the line between them is reached by the later one in UDMF too; the line after both needs its value
			MapRecords map = new MapRecords();
			map.Lines.Add(DoomRecord(284, 9)); // 128
			map.Lines.Add(DoomRecord(0, 9));
			map.Lines.Add(DoomRecord(285, 9)); // 192
			map.Lines.Add(DoomRecord(0, 9));
			ConversionReport report;
			MapRecords udmf = Convert(map, "GZDoom_DoomDoom", "GZDoom_DoomUDMF", out report);
			Assert.Equal("3", Indices(report, i => i.Message.Contains(AlphaWritten)));
			Assert.Equal(192 / 255.0, udmf.Lines[3].Alpha);
			Assert.Equal(1.0, udmf.Lines[1].Alpha);

			// Additive first, then the same alpha without it: only the style is missing, also on the later TranslucentLine's own line
			map = new MapRecords();
			map.Lines.Add(DoomRecord(287, 6)); // 128, additive
			map.Lines.Add(DoomRecord(0, 6));
			map.Lines.Add(DoomRecord(284, 6)); // 128
			udmf = Convert(map, "GZDoom_DoomDoom", "GZDoom_DoomUDMF", out report);
			Assert.Equal("1,2", Indices(report, i => i.Message.Contains(AlphaWritten)));
			Assert.All(report.Issues, i => Assert.StartsWith("additive style from TranslucentLine on line 0", i.Message));
			foreach(int i in new[] { 1, 2 })
				Assert.True(udmf.Lines[i].Additive && udmf.Lines[i].Alpha == 1.0 && udmf.Lines[i].Fields.SequenceEqual(new[] { "renderstyle" }), "line " + i);
		}

		[Fact]
		public void TranslucentLine_FromUdmfReportsWhatTheBinaryLoadChanges()
		{
			MapRecords map = new MapRecords();
			map.Lines.Add(UdmfRecord(5)); // reached in both loads
			map.Lines.Add(UdmfRecord(0, 208, 5, 128)); // no ID; Doom writes 5 as its tag, so it reaches itself
			map.Lines.Add(UdmfRecord(5)); // UDMF leaves it opaque
			LineRecord own = UdmfRecord(5);
			own.Alpha = 0.501960784313725; // what the Doom load gives it anyway, as a saved map's 15 decimals hold it
			own.Fields.Add("alpha");
			map.Lines.Add(own);
			LineRecord plain = UdmfRecord(0);
			plain.Alpha = 0.5;
			plain.Fields.Add("alpha");
			map.Lines.Add(plain);
			LineRecord style = UdmfRecord(0);
			style.Additive = true;
			style.Fields.Add("renderstyle");
			map.Lines.Add(style);

			ConversionReport report;
			Convert(map, "GZDoom_DoomUDMF", "GZDoom_DoomDoom", out report);
			Assert.Equal("1,2", Indices(report, i => i.Severity == ConversionSeverity.Lossy && i.Message.Contains("becomes")));
			Assert.Contains(report.Issues, i => i.Index == 2 && i.Message.StartsWith("alpha 1 becomes 0.502: TranslucentLine on line 1 (ID 5) reaches it"));
			Assert.Equal(new[] { 4 }, report.Dropped["Linedef field alpha"].Indices);
			Assert.Equal(new[] { 5 }, report.Dropped["Linedef field renderstyle"].Indices);

			// Vanilla has no TranslucentLine type: the lines it reached in UDMF lose their alpha
			map = new MapRecords();
			map.Lines.Add(UdmfRecord(5));
			map.Lines.Add(UdmfRecord(5, 208, 5, 128));
			map.Lines.Add(UdmfRecord(5));
			Convert(map, "GZDoom_DoomUDMF", "Doom_DoomDoom", out report);
			Assert.Equal("0,1", Indices(report, i => i.Severity == ConversionSeverity.Lossy && i.Message.Contains("no longer reaches it")));

			// The translucent flag sets 0.75 only on an alpha of 1.0, which the Doom load's TranslucentLine(5, 255) gives after it
			map = new MapRecords();
			map.Lines.Add(UdmfRecord(0, 208, 5, 255));
			LineRecord flagged = UdmfRecord(5);
			flagged.Flags["translucent"] = true;
			map.Lines.Add(flagged);
			Convert(map, "GZDoom_DoomUDMF", "GZDoom_DoomDoom", out report);
			Assert.Equal("1", Indices(report, i => i.Message.Contains("becomes")));
			Assert.Contains(report.Issues, i => i.Message.StartsWith("alpha 0.75 becomes 1"));
		}

		[Fact]
		public void DoomLineFlags_UseTheEnginesBitsNotUdbsTable()
		{
			MapRecords map = new MapRecords();
			map.Lines.Add(DoomRecord(0, 0, (1 << 10) | (1 << 12) | (1 << 13) | 1));
			ConversionReport report;
			MapRecords udmf = Convert(map, "GZDoom_DoomDoom", "GZDoom_DoomUDMF", out report);
			Dictionary<string, bool> f = udmf.Lines[0].Flags;
			Assert.True(f.ContainsKey("midtex3d") && f.ContainsKey("blocklandmonsters") && f.ContainsKey("blockplayers") && f.ContainsKey("blocking"), string.Join(", ", f.Keys));

			Assert.Equal(map.Lines[0].Bits, Convert(udmf, "GZDoom_DoomUDMF", "GZDoom_DoomDoom", out report).Lines[0].Bits);
			Assert.Equal(1, Convert(udmf, "GZDoom_DoomUDMF", "Doom_DoomDoom", out report).Lines[0].Bits); // vanilla has none of the three
			Assert.True(report.HasDropped(ConversionElement.Linedef, "flag midtex3d") && report.HasDropped(ConversionElement.Linedef, "flag blockplayers"), report.ToString());

			MapRecords strife = new MapRecords();
			strife.Lines.Add(DoomRecord(0, 0, 0x200)); // Strife's bit 9 is the railing
			Assert.True(Convert(strife, "ZDoom_StrifeDoom", "ZDoom_StrifeUDMF", out report).Lines[0].Flags.ContainsKey("jumpover"));
		}

		// The engine reads Doom and Hexen tags as int16: a line and a sector tagged 40000 must still match
		[Fact]
		public void SixteenBitTags_LineAndSectorStayMatched()
		{
			MapRecords map = new MapRecords();
			map.Lines.Add(DoomRecord(2, 0x9C40)); // W1 Door_Open
			map.Sectors.Add(new SectorRecord { Tags = new List<int> { 0x9C40 } });
			ConversionReport report;
			MapRecords udmf = Convert(map, "GZDoom_DoomDoom", "GZDoom_DoomUDMF", out report);
			Assert.Equal(-25536, udmf.Lines[0].Args[0]);
			Assert.Equal(-25536, udmf.Sectors[0].Tags[0]);

			MapRecords back = Convert(udmf, "GZDoom_DoomUDMF", "GZDoom_DoomDoom", out report);
			Assert.Equal(0x9C40, back.Lines[0].Tags[0]);
			Assert.Equal(0x9C40, back.Sectors[0].Tags[0]);
			Assert.Empty(report.Issues);

			MapRecords hexen = Convert(map, "GZDoom_DoomDoom", "GZDoom_DoomHexen", out report);
			Assert.Equal(0x9C40, hexen.Sectors[0].Tags[0]);
			Assert.Equal(-25536, Convert(hexen, "GZDoom_DoomHexen", "GZDoom_DoomUDMF", out report).Sectors[0].Tags[0]);
		}

		// Hexen has one line ID slot: it goes to the lines some special refers to
		[Fact]
		public void HexenWriter_KeepsReferencedLineIdsAndReportsTheRest()
		{
			MapRecords map = new MapRecords();
			map.Lines.Add(new LineRecord { Tags = new List<int> { 7 } }); // referenced, no special
			map.Lines.Add(new LineRecord { Action = 208, Args = new[] { 7, 128, 0, 0, 0 }, Flags = { { "playercross", true } } }); // TranslucentLine(7)
			map.Lines.Add(new LineRecord { Tags = new List<int> { 9 } }); // nobody refers to 9
			map.Lines.Add(new LineRecord { Action = 12, Args = new[] { 1, 16, 0, 0, 0 }, Tags = new List<int> { 7 }, Flags = { { "playeruse", true } } }); // Door_Raise has no ID arg

			ConversionReport report;
			MapRecords hexen = Convert(map, "GZDoom_DoomUDMF", "GZDoom_DoomHexen", out report);
			Assert.Equal(121, hexen.Lines[0].Action);
			Assert.Equal(7, hexen.Lines[0].Args[0]);
			Assert.Equal(0, hexen.Lines[2].Action);
			Assert.True(report.HasDropped(ConversionElement.Linedef, "line ID no special refers to (scripts may)"), report.ToString());
			Assert.Contains(report.Issues, i => i.Index == 3 && i.Severity == ConversionSeverity.Lossy);
			Assert.Equal(1 << 10, hexen.Lines[3].Activate); // SPAC_Use
		}

		// The eight specials the old Hexen <-> UDMF code translated, through the converter both ways
		[Fact]
		public void HexenUdmfRoundTrip_KeepsTheOldTranslatedSpecials()
		{
			MapRecords map = new MapRecords();
			int[][] lines =
			{
				new[] { 121, 5, 1 | 8, 0, 0, 0 }, // Line_SetIdentification 5, its flags
				new[] { 208, 5, 128, 0, 0, 0 }, // TranslucentLine refers to 5
				new[] { 215, 0, 6, 0, 0, 0 }, // Teleport_Line to 6
				new[] { 215, 6, 0, 0, 0, 0 },
				new[] { 222, 8, 2, 0, 0, 0 }, // Scroll_Texture_Model
				new[] { 1, 1, 0, 0, 0, 0 }, // Polyobj_StartLine
				new[] { 181, 1, 0, 0, 0, 0 }, // Plane_Align
				new[] { 160, 10, 1, 0, 255, 0 }, // Sector_Set3DFloor
			};
			foreach(int[] l in lines) map.Lines.Add(new LineRecord { Action = l[0], Args = l.Skip(1).ToArray() });

			ConversionReport report;
			MapRecords udmf = Convert(map, "GZDoom_DoomHexen", "GZDoom_DoomUDMF", out report);
			Assert.Equal(0, udmf.Lines[0].Action);
			Assert.Equal(5, udmf.Lines[0].Tags[0]);
			Assert.True(udmf.Lines[0].Flags.ContainsKey("zoneboundary") && udmf.Lines[0].Flags.ContainsKey("clipmidtex"));
			Assert.Equal(6, udmf.Lines[3].Tags[0]);
			Assert.Equal(0, udmf.Lines[3].Args[0]);

			MapRecords back = Convert(udmf, "GZDoom_DoomUDMF", "GZDoom_DoomHexen", out report);
			for(int i = 0; i < map.Lines.Count; i++)
			{
				LineRecord a = map.Lines[i], b = back.Lines[i];
				Assert.True(a.Action == b.Action && a.Args.SequenceEqual(b.Args), i + ": " + b.Action + "(" + string.Join(", ", b.Args) + ")\n" + report);
			}
		}

		[Fact]
		public void DowngradeToDoom_NamesEverythingLostAndBlocksWhatCantFit()
		{
			MapRecords map = new MapRecords();
			map.Lines.Add(new LineRecord { Action = 80, Args = new[] { 1, 0, 0, 0, 0 }, Flags = { { "playeruse", true } }, Fields = { "alpha" }, Tags = new List<int> { 3, 4 } }); // ACS_Execute
			map.Sectors.Add(new SectorRecord { Fields = { "lightfloor" }, Flags = { { "silent", true } } });
			map.Things.Add(new ThingRecord { Type = 3004, Tag = 5, Z = 32, Action = 80, Args = new[] { 2, 0, 0, 0, 0 }, Flags = { { "skill1", true }, { "dormant", true } } });
			map.LongTextureNames.Add("TEXTURES/LONGNAME");
			map.FractionalVertices = 2;
			map.HasScripts = true;

			ConversionReport report;
			MapRecords doom = Convert(map, "GZDoom_DoomUDMF", "GZDoom_DoomDoom", out report);
			string text = report.ToString();
			Assert.Equal(0, doom.Lines[0].Action);
			Assert.Contains(report.Issues, i => i.Element == ConversionElement.Linedef && i.Index == 0);
			Assert.Contains(report.Issues, i => i.Element == ConversionElement.Thing && i.Message.Contains("TID 5") && i.Message.Contains("height 32") && i.Message.Contains("special 80"));
			foreach(string key in new[] { "Linedef field alpha", "Linedef extra line ID 4", "Sector field lightfloor", "Sector flag silent", "Thing flag dormant" })
				Assert.True(report.Dropped.ContainsKey(key), key + " missing from\n" + text);
			Assert.Contains("LONGNAME", text);
			Assert.Contains("SCRIPTS", text);
			Assert.Contains("rounded", text);
			Assert.False(report.Blocked);

			map.VertexCount = 70000;
			Convert(map, "GZDoom_DoomUDMF", "GZDoom_DoomHexen", out report);
			Assert.True(report.Blocked);
			Assert.DoesNotContain("SCRIPTS", report.ToString()); // Hexen keeps them
		}

		// The engine gives every Doom-format sector SECF_FLOORDROP and no Hexen one; UDMF spells it dropactors
		[Fact]
		public void DropActors_FollowsTheDoomFormatsFloorDrop()
		{
			MapRecords doom = new MapRecords();
			doom.Sectors.Add(new SectorRecord());
			doom.Sectors.Add(new SectorRecord { Special = 9 });

			ConversionReport report;
			MapRecords udmf = Convert(doom, "GZDoom_DoomDoom", "GZDoom_DoomUDMF", out report);
			Assert.True(udmf.Sectors.All(s => s.Flags.ContainsKey("dropactors") && s.Flags["dropactors"]), "Doom -> UDMF sets dropactors");
			Assert.DoesNotContain("dropactors", report.ToString());

			Convert(udmf, "GZDoom_DoomUDMF", "GZDoom_DoomDoom", out report);
			Assert.DoesNotContain("dropactors", report.ToString());

			udmf.Sectors[1].Flags.Remove("dropactors");
			Convert(udmf, "GZDoom_DoomUDMF", "GZDoom_DoomDoom", out report);
			Assert.Contains(report.Issues, i => i.Element == ConversionElement.Map && i.Message.StartsWith("1 sectors without dropactors"));
			Assert.False(report.Dropped.ContainsKey("Sector flag dropactors"));

			Convert(udmf, "GZDoom_DoomUDMF", "GZDoom_DoomHexen", out report);
			Assert.True(report.Dropped.ContainsKey("Sector flag dropactors"), "UDMF -> Hexen drops the flag");

			MapRecords hexen = Convert(doom, "GZDoom_DoomDoom", "GZDoom_DoomHexen", out report);
			Assert.Contains(report.Issues, i => i.Element == ConversionElement.Map && i.Message.Contains("no dropactors: on all 2 sectors"));
			Convert(hexen, "GZDoom_DoomHexen", "GZDoom_DoomDoom", out report);
			Assert.Contains(report.Issues, i => i.Element == ConversionElement.Map && i.Message.StartsWith("2 sectors without dropactors"));
		}

		// Every combination of a binary format's thing flags survives UDMF, and Doom <-> Hexen keeps the shared ones
		[Fact]
		public void ThingFlags_RoundTripThroughUdmfAndBetweenBinaryFormats()
		{
			List<string> failures = new List<string>();
			foreach(string from in new[] { "GZDoom_DoomDoom", "GZDoom_DoomHexen" })
			{
				int all = 0;
				foreach(FlagTranslation f in Profile(from).ThingFlagTable) all |= f.Flag;
				List<int> bits = new List<int>();
				for(int b = 0; b < 16; b++) if((all & (1 << b)) != 0) bits.Add(1 << b);

				MapRecords map = new MapRecords();
				for(int combo = 0; combo < (1 << bits.Count); combo += combo < 64 ? 1 : 37)
				{
					int v = 0;
					for(int b = 0; b < bits.Count; b++) if((combo & (1 << b)) != 0) v |= bits[b];
					map.Things.Add(new ThingRecord { Type = 3004, Bits = v });
				}

				ConversionReport r1, r2;
				MapRecords back = Convert(Convert(map, from, "GZDoom_DoomUDMF", out r1), "GZDoom_DoomUDMF", from, out r2);
				for(int i = 0; i < map.Things.Count; i++)
					if(back.Things[i].Bits != map.Things[i].Bits) failures.Add(from + " via UDMF: " + map.Things[i].Bits + " became " + back.Things[i].Bits);
				if(r1.Dropped.Count + r2.Dropped.Count > 0) failures.Add(from + " via UDMF dropped " + string.Join(", ", r1.Dropped.Keys.Concat(r2.Dropped.Keys)));
			}

			// Skills, ambush and game modes mean the same in both binary formats
			MapRecords doom = new MapRecords();
			doom.Things.Add(new ThingRecord { Type = 3004, Bits = 1 | 8 }); // easy skills, ambush; in single player, coop and DM
			doom.Things.Add(new ThingRecord { Type = 3004, Bits = 4 | 16 }); // hard skills, not single player
			ConversionReport report;
			MapRecords there = Convert(doom, "GZDoom_DoomDoom", "GZDoom_DoomHexen", out report);
			MapRecords again = Convert(there, "GZDoom_DoomHexen", "GZDoom_DoomDoom", out report);
			for(int i = 0; i < doom.Things.Count; i++)
				if(again.Things[i].Bits != doom.Things[i].Bits) failures.Add("Doom via Hexen: " + doom.Things[i].Bits + " became " + again.Things[i].Bits + " (Hexen " + there.Things[i].Bits + ")");
			Assert.True(failures.Count == 0, string.Join("\n", failures.Take(30)));
		}

		[Fact]
		public void DoomWriter_PicksOnlyTypesTheTargetOffers()
		{
			// A Boom generalized door has no vanilla type; Door_Raise has
			MapRecords map = new MapRecords();
			map.Lines.Add(DoomRecord(0x3c06, 9));
			map.Lines.Add(DoomRecord(1, 0));
			ConversionReport report;
			MapRecords udmf = Convert(map, "Boom_DoomDoom", "GZDoom_DoomUDMF", out report);
			MapRecords vanilla = Convert(udmf, "GZDoom_DoomUDMF", "Doom_DoomDoom", out report);
			Assert.Equal(0, vanilla.Lines[0].Action);
			Assert.Contains(report.Issues, i => i.Index == 0 && i.Severity == ConversionSeverity.Lossy);
			Assert.Equal(1, vanilla.Lines[1].Action);
			Assert.Equal(0x3c06, Convert(udmf, "GZDoom_DoomUDMF", "Boom_DoomDoom", out report).Lines[0].Action);

			// Sectors likewise: a generalized secret bit needs generalized sectors
			MapRecords sectors = new MapRecords();
			sectors.Sectors.Add(new SectorRecord { Special = 1 | 0x80 });
			udmf = Convert(sectors, "Boom_DoomDoom", "GZDoom_DoomUDMF", out report);
			Assert.Equal(1 | 0x80, Convert(udmf, "GZDoom_DoomUDMF", "Boom_DoomDoom", out report).Sectors[0].Special);
			Assert.Equal(0, Convert(udmf, "GZDoom_DoomUDMF", "Doom_DoomDoom", out report).Sectors[0].Special);
			Assert.Single(report.Issues);

			// Vanilla has no passthrough bit in its config, so a use-through door (Door_Open, S1 type 103) says so
			MapRecords door = new MapRecords();
			door.Lines.Add(new LineRecord { Action = 11, Args = new[] { 1, 16, 0, 0, 0 }, Flags = { { "playeruse", true }, { "passuse", true } } });
			Assert.Equal(0, Convert(door, "GZDoom_DoomUDMF", "Doom_DoomDoom", out report).Lines[0].Bits & 0x200);
			Assert.Contains(report.Issues, i => i.Message.Contains("passthrough"));
		}

		// The engine reads Doom-format thing bit 128 as MBF friendly outside Strife, and reads unknown sector types as no special
		[Fact]
		public void FriendlyThingsAndUnknownSectorTypes_FollowTheEngine()
		{
			MapRecords map = new MapRecords();
			map.Things.Add(new ThingRecord { Type = 3004, Bits = 128 | 7 });
			foreach(int type in new[] { 6, 6 | 0x20, 9 | 0x20, 9, 7 | 0x20 }) map.Sectors.Add(new SectorRecord { Special = type });
			ConversionReport report;
			MapRecords udmf = Convert(map, "GZDoom_DoomDoom", "GZDoom_DoomUDMF", out report);
			Assert.True(udmf.Things[0].Flags.ContainsKey("friend") && udmf.Things[0].Flags["friend"], string.Join(", ", udmf.Things[0].Flags.Keys));
			int[] specials = udmf.Sectors.Select(s => s.Special).ToArray();
			Assert.True(specials.Take(3).SequenceEqual(new[] { 0, 0x100, 0x100 }), string.Join(", ", specials)); // nobitmask secret 9 keeps only the damage bits
			Assert.True(udmf.Sectors[3].Special != 0 && (udmf.Sectors[4].Special & ~0x100) != 0, "known types keep their special");
			string[] sectorissues = report.Issues.Where(i => i.Element == ConversionElement.Sector).Select(i => i.Index + " " + i.Severity + ": " + i.Message).ToArray();
			Assert.True(sectorissues.Length == 3 && sectorissues[0].StartsWith("0 Lossy") && sectorissues[1].StartsWith("1 Lossy") && sectorissues[2].StartsWith("2 Lossy"), string.Join("\n", sectorissues));
			Assert.Equal(128 | 7, Convert(udmf, "GZDoom_DoomUDMF", "GZDoom_DoomDoom", out report).Things[0].Bits);

			foreach(string cfg in new[] { "ZDoom_DoomDoom", "Zandronum_DoomDoom", "GZDoom_HereticDoom", "ZDoom_HereticDoom", "Zandronum_HereticDoom", "MBF21_Doom2Doom" })
				Assert.True(Profile(cfg).ThingFlagTable.Any(f => f.Flag == 128 && f.Fields.SequenceEqual(new[] { "friend" })), cfg);
			Assert.DoesNotContain(Profile("GZDoom_StrifeDoom").ThingFlagTable, f => f.Flag == 128);
		}

		// One line refers to ID 7 per case; a Hexen write must keep ID 7 on the plain line
		[Fact]
		public void ReferencedLineIds_EverySpecialThatLooksUpALine()
		{
			var cases = new List<Tuple<string, LineRecord, ThingRecord>>();
			foreach(int s in new[] { 16, 48, 52, 53, 55, 56, 150, 156, 183, 184, 208, 222, 281, 282 })
				cases.Add(Tuple.Create("special " + s, new LineRecord { Action = s, Args = new[] { 7, 0, 0, 0, 0 } }, (ThingRecord)null));
			cases.Add(Tuple.Create("Scroll_Texture_Both back side", new LineRecord { Action = 221, Args = new[] { -7, 0, 0, 0, 0 } }, (ThingRecord)null));
			cases.Add(Tuple.Create("Sector_SetPortal type 5", new LineRecord { Action = 57, Args = new[] { 7, 5, 0, 0, 0 } }, (ThingRecord)null));
			cases.Add(Tuple.Create("Line_SetPortalTarget arg1", new LineRecord { Action = 107, Args = new[] { 3, 7, 0, 0, 0 } }, (ThingRecord)null));
			cases.Add(Tuple.Create("Teleport_Line", new LineRecord { Action = 215, Args = new[] { 0, 7, 0, 0, 0 } }, (ThingRecord)null));
			cases.Add(Tuple.Create("Scroll_Texture_Offsets", new LineRecord { Action = 225, Args = new[] { 0, 7, 0, 0, 0 } }, (ThingRecord)null));
			cases.Add(Tuple.Create("Static_Init sector link", new LineRecord { Action = 190, Args = new[] { 7, 3, 0, 0, 0 } }, (ThingRecord)null));
			cases.Add(Tuple.Create("slope thing", (LineRecord)null, new ThingRecord { Type = 9500, Args = new[] { 7, 0, 0, 0, 0 } }));
			cases.Add(Tuple.Create("thing special", (LineRecord)null, new ThingRecord { Type = 3004, Action = 55, Args = new[] { 7, 0, 0, 0, 0 } }));

			List<string> failures = new List<string>();
			foreach(var c in cases)
			{
				MapRecords map = new MapRecords();
				map.Lines.Add(new LineRecord { Tags = new List<int> { 7 } });
				if(c.Item2 != null) { c.Item2.Flags["playercross"] = true; map.Lines.Add(c.Item2); }
				if(c.Item3 != null) map.Things.Add(c.Item3);
				ConversionReport report;
				LineRecord l = Convert(map, "GZDoom_DoomUDMF", "GZDoom_DoomHexen", out report).Lines[0];
				if(l.Action != 121 || l.Args[0] != 7) failures.Add(c.Item1 + ": " + l.Action + "(" + string.Join(", ", l.Args) + ")");
			}
			Assert.True(failures.Count == 0, string.Join("\n", failures));
		}

		// Line_SetIdentification's flags reach Doom bits, and Doom's bits reach Line_SetIdentification
		[Fact]
		public void IdentificationFlags_CrossBetweenHexenArgsAndDoomBits()
		{
			MapRecords hexen = new MapRecords();
			hexen.Lines.Add(new LineRecord { Action = 121, Args = new[] { 5, 32, 0, 0, 0 } }); // midtex3d
			ConversionReport report;
			MapRecords doom = Convert(hexen, "GZDoom_DoomHexen", "GZDoom_DoomDoom", out report);
			Assert.Equal(1 << 10, doom.Lines[0].Bits);

			MapRecords back = Convert(doom, "GZDoom_DoomDoom", "GZDoom_DoomHexen", out report);
			Assert.Equal(121, back.Lines[0].Action);
			Assert.Equal(32, back.Lines[0].Args[1]);
			Assert.True(report.Dropped.Count == 0, report.ToString());
		}

		// Doom-format things are in every game mode unless a bit clears it, which vanilla's table can't express
		[Fact]
		public void ThingModes_FollowTheDoomFormatsDefaults()
		{
			MapRecords map = new MapRecords();
			map.Things.Add(new ThingRecord { Type = 3004, Bits = 1 });
			ConversionReport report;
			Dictionary<string, bool> f = Convert(map, "Doom_Doom2Doom", "GZDoom_DoomUDMF", out report).Things[0].Flags;
			Assert.True(f["single"] && f["coop"] && f["dm"], string.Join(", ", f));

			MapRecords udmf = new MapRecords();
			udmf.Things.Add(new ThingRecord { Type = 3004, Flags = { { "skill1", true }, { "skill2", true }, { "single", true } } }); // single player only
			Convert(udmf, "GZDoom_DoomUDMF", "Doom_Doom2Doom", out report);
			Assert.True(report.HasDropped(ConversionElement.Thing, "flag coop (set by the format)"), report.ToString());
			Assert.Equal(1 | 32 | 64, Convert(udmf, "GZDoom_DoomUDMF", "GZDoom_DoomDoom", out report).Things[0].Bits); // Boom's not-DM, not-coop

			// Hexen TIDs are int16 in the engine
			MapRecords hx = new MapRecords();
			hx.Things.Add(new ThingRecord { Type = 3004, Tag = 0x9C40 });
			MapRecords u = Convert(hx, "GZDoom_DoomHexen", "GZDoom_DoomUDMF", out report);
			Assert.Equal(-25536, u.Things[0].Tag);
			Assert.Equal(0x9C40, Convert(u, "GZDoom_DoomUDMF", "GZDoom_DoomHexen", out report).Things[0].Tag);
		}

		// UDMF vertex heights and fields, and thing positions a binary format can't store, are reported; long name lists are capped
		[Fact]
		public void DowngradeToBinary_ReportsVerticesThingPositionsAndCapsNameLists()
		{
			MapRecords map = new MapRecords();
			map.VertexFields["zfloor"] = 3;
			map.VertexFields["user_x"] = 1;
			map.FractionalThings = 2;
			for(int i = 0; i < MapFormatConverter.MAX_LISTED_NAMES + 5; i++) map.LongTextureNames.Add("TEXTURES/LONGNAME" + i);

			ConversionReport report;
			Convert(map, "GZDoom_DoomUDMF", "GZDoom_DoomHexen", out report);
			string text = report.ToString();
			Assert.Contains("zfloor on 3", text);
			Assert.Contains("user_x on 1", text);
			Assert.Contains("2 things with fractional coordinates", text);
			Assert.Contains("(and 5 more)", text);
			Assert.DoesNotContain("LONGNAME" + MapFormatConverter.MAX_LISTED_NAMES, text);
			Assert.False(report.Blocked);

			map.OutOfRangeThings = 1;
			Convert(map, "GZDoom_DoomUDMF", "GZDoom_DoomDoom", out report);
			Assert.True(report.Blocked, report.ToString());

			Convert(map, "GZDoom_DoomUDMF", "GZDoom_DoomUDMF", out report);
			Assert.Empty(report.Issues);
		}

		// The flag dictionary wins for the bits it names; bits the config doesn't name (doom.txt's 10-13) survive, SPAC goes to Activate
		[Fact]
		public void RawBitsAndBitsToKeys_KeepUnnamedBitsAndMaskActivation()
		{
			Dictionary<string, bool> flags = new Dictionary<string, bool> { { "1", false }, { "4", true }, { "blocking", true } };
			ushort raw = 0x3C00 | 0x1 | 0x200;
			Assert.Equal(0x3C00 | 0x4 | 0x200, MapSetConversion.RawBits(raw, flags));
			Assert.Equal(0x2000 | 0x4 | 0x200, MapSetConversion.HexenBits(raw, flags, 0x1C00)); // 0x2000 is Hexen's monster activation, not SPAC

			Dictionary<string, string> config = new Dictionary<string, string> { { "1", "Impassable" }, { "4", "Double sided" }, { "48", "two bits" }, { "blocking", "UDMF name" } };
			Dictionary<string, bool> keys = MapSetConversion.BitsToKeys(0x4 | 0x10, config);
			Assert.Equal(3, keys.Count);
			Assert.False(keys["1"]);
			Assert.True(keys["4"]);
			Assert.False(keys["48"]); // every bit of a multi-bit key must be set
			Assert.True(MapSetConversion.BitsToKeys(0x30, config)["48"]);
		}

		// Apply runs while the data manager is down, and undo history is cleared only once resources are back
		[Fact]
		public void ApplyConfiguration_ClearsHistoryAfterReloadAndApplyAvoidsTheDataManager()
		{
			const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
			List<MethodBase> calls = TextureFavoritesRuntimeTests.Calls(typeof(MapManager).GetMethod("ApplyConfiguration", instance)).ToList();
			int reload = calls.FindIndex(m => m.Name == "ReloadResources");
			Assert.True(reload >= 0);
			Assert.True(calls.FindIndex(m => m.Name == "ClearAllUndos") > reload);
			Assert.True(calls.FindIndex(m => m.Name == "ClearAllRedosAndBranch") > reload);
			int fits = calls.FindIndex(m => m.Name == "Fits");
			Assert.True(fits >= 0 && fits < calls.FindIndex(m => m.Name == "Dispose"));

			List<MethodBase> apply = TextureFavoritesRuntimeTests.Calls(typeof(MapSetConversion).GetMethod("Apply", instance)).ToList();
			Assert.Contains(apply, m => m.Name == "SetConvertedProperties");
			Assert.Contains(apply, m => m.DeclaringType == typeof(UniFields) && m.Name == "SetFloat"); // a converted line's alpha
			Assert.Contains(apply, m => m.DeclaringType == typeof(UniFields) && m.Name == "SetString"); // and renderstyle
			Assert.DoesNotContain(apply, m => m.DeclaringType == typeof(Thing) && (m.Name == "Update" || m.Name == "UpdateCache"));
			Assert.Contains(apply, m => m.Name == "TranslateFromUDMF" && m.DeclaringType == typeof(Sidedef) && m.GetParameters().Length == 1);
			// The binary writers store a long name whole, which shifts every later SIDEDEFS record
			foreach(string setter in new[] { "SetTextureHigh", "SetTextureMid", "SetTextureLow", "SetFloorTexture", "SetCeilTexture" })
				Assert.Contains(apply, m => m.Name == setter);
		}

		// A binary map keeps 8 bytes: a pk3 path keeps the engine's short name (filesystem.cpp), anything else its first 8 characters
		[Fact]
		public void LongTextureNames_CutToTheEnginesShortName()
		{
			Assert.Equal("BRICK01", MapFormatConverter.ShortTextureName("textures/walls/brick01.png"));
			Assert.Equal("ABCDEFGH", MapFormatConverter.ShortTextureName("textures/abcdefghijk.png"));
			Assert.Equal("VERYLONG", MapFormatConverter.ShortTextureName("VERYLONGNAME1"));
			Assert.Equal("STARTAN2", MapFormatConverter.ShortTextureName("STARTAN2"));

			MapRecords map = new MapRecords();
			map.LongTextureNames.Add("textures/walls/brick01.png");
			ConversionReport report;
			Convert(map, "GZDoom_DoomUDMF", "GZDoom_DoomDoom", out report);
			Assert.Contains("textures/walls/brick01.png -> BRICK01", report.ToString());
			Assert.DoesNotContain("short name another", report.ToString());
			map.LongTextureNames.Add("textures/other/brick01.png");
			Convert(map, "GZDoom_DoomUDMF", "GZDoom_DoomDoom", out report);
			Assert.Contains("1 of them get a short name another long name also gets", report.ToString());
		}

		// The engine ignores Doom thing bits 5-7 when bit 8 is set (maploader.cpp LoadThings), except in Strife, where bit 8 is a flag
		[Fact]
		public void BadEditorBit_VoidsTheBoomAndMbfThingBits()
		{
			MapRecords map = new MapRecords();
			map.Things.Add(new ThingRecord { Type = 3004, Bits = 0x100 | 0x80 | 0x40 | 0x20 | 0x8 | 0x7 });
			ConversionReport report;
			Dictionary<string, bool> f = Convert(map, "GZDoom_DoomDoom", "GZDoom_DoomUDMF", out report).Things[0].Flags;
			string keys = string.Join(", ", f.Where(k => k.Value).Select(k => k.Key));
			Assert.True(f["dm"] && f["coop"] && f["ambush"] && f["skill1"] && !(f.ContainsKey("friend") && f["friend"]), keys);
			Assert.True(report.HasDropped(ConversionElement.Thing, "flag bits 0x1e0 (the engine ignores them with bit 0x100 set)"), report.ToString());

			map.Things[0].Bits = 0x100 | 0x7;
			Assert.True(Profile("GZDoom_StrifeDoom").ThingFlagTable.Any(t => t.Flag == 0x100), "Strife names bit 8");
			Convert(map, "GZDoom_StrifeDoom", "GZDoom_StrifeUDMF", out report);
			Assert.Empty(report.Dropped);
		}

		// With no line ID, a push type and the switch type with tag 0 translate alike, but only the push type works in Boom
		[Fact]
		public void TagZero_PrefersPushTypesAndReportsTaggedTypesOutsideXlat()
		{
			MapRecords map = new MapRecords();
			map.Lines.Add(DoomRecord(0x7fff, 0)); // generalized floor, DR (push)
			map.Lines.Add(DoomRecord(62, 0)); // SR lift with no tag
			map.Lines.Add(DoomRecord(0x3c07, 0)); // generalized DR door: its tag is a light tag, 0 is fine in Boom
			map.Lines.Add(DoomRecord(260, 0)); // TranslucentLine: tag 0 means this line
			ConversionReport report;
			MapRecords udmf = Convert(map, "GZDoom_DoomDoom", "GZDoom_DoomUDMF", out report);
			foreach(string target in new[] { "Boom_DoomDoom", "GZDoom_DoomDoom" })
			{
				MapRecords back = Convert(udmf, "GZDoom_DoomUDMF", target, out report);
				Assert.Equal(0x7fff, back.Lines[0].Action);
				Assert.Equal(62, back.Lines[1].Action);
				bool reported = report.Issues.Any(i => i.Index == 1 && i.Message.Contains("tag 0"));
				Assert.True(reported == target.StartsWith("Boom"), target + ":\n" + report);
				Assert.True(back.Lines[2].Action == 0x3c07 && back.Lines[3].Action == 260, target);
				Assert.DoesNotContain(report.Issues, i => i.Index != 1);
			}
		}

		// The conversion dialog preselects the source's own port, whatever the configs' engine keys say
		[Fact]
		public void ConvertDialog_PreselectsTheSamePort()
		{
			var configs = new List<Tuple<string, Configuration>>();
			foreach(string path in Directory.GetFiles(ConfigFolder, "*.cfg").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
			{
				var cfg = new Configuration(path, true);
				if(!cfg.ErrorResult && FormatProfile.Covers(cfg)) configs.Add(Tuple.Create(Path.GetFileName(path), cfg));
			}
			Func<Configuration, string> game = c => c.ReadSetting("basegame", "").ToLowerInvariant();
			Func<string, string> port = n => n.Substring(0, n.IndexOf('_')).ToLowerInvariant().Replace("uzdoom", "gzdoom");

			List<string> failures = new List<string>();
			int checkedpairs = 0;
			foreach(var source in configs)
			{
				foreach(MapFormat format in new[] { MapFormat.Doom, MapFormat.Hexen, MapFormat.Udmf })
				{
					if(FormatProfile.FormatOf(source.Item2) == format) continue;
					var candidates = configs.Where(c => FormatProfile.FormatOf(c.Item2) == format && game(c.Item2) == game(source.Item2)).ToList();
					if(candidates.Count == 0) continue;
					int pick = ConvertMapFormatForm.PickConfig(candidates.Select(c => c.Item1).ToList(), candidates.Select(c => c.Item2.ReadSetting("engine", "")).ToList(),
					                                           source.Item1, source.Item2.ReadSetting("engine", ""));
					bool samePortExists = candidates.Any(c => port(c.Item1) == port(source.Item1));
					if(pick < 0) failures.Add(source.Item1 + " -> " + format + ": nothing picked");
					else if(samePortExists && port(candidates[pick].Item1) != port(source.Item1)) failures.Add(source.Item1 + " -> " + format + ": picked " + candidates[pick].Item1);
					else checkedpairs++;
				}
			}
			Assert.True(failures.Count == 0, string.Join("\n", failures));
			Assert.True(checkedpairs >= 20, checkedpairs + " pairs checked");

			var gz = configs.Where(c => FormatProfile.FormatOf(c.Item2) == MapFormat.Udmf && game(c.Item2) == "doom").ToList();
			Assert.Contains(gz, c => c.Item1 == "DnD_UDMF.cfg"); // the row the old engine-key match fell back to
			int gzpick = ConvertMapFormatForm.PickConfig(gz.Select(c => c.Item1).ToList(), gz.Select(c => c.Item2.ReadSetting("engine", "")).ToList(), "GZDoom_DoomDoom.cfg", "gzdoom");
			Assert.StartsWith("GZDoom_", gz[gzpick].Item1);
		}
	}
}
