using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.GZBuilder.Data;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Types;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Builder.Tests
{
	// One mapper's General.Map stand-in: a real MapSet inside a map manager shell with no data or window, and no undo stream unless asked for
	internal sealed class SimStandIn
	{
		private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
		private static readonly FieldInfo MapField = typeof(General).GetField("map", BindingFlags.NonPublic | BindingFlags.Static)!;
		private static readonly FieldInfo SettingsField = typeof(General).GetField("settings", BindingFlags.NonPublic | BindingFlags.Static)!;
		private static readonly ProgramConfiguration SharedSettings = MakeSettings();

		public readonly MapManager Manager;
		public readonly MapSet Map;
		public readonly MapSetIO IO;
		public readonly bool Udmf;

		// Set when the stand-in was made with a working undo manager
		public readonly UndoManager? Undo;
		public readonly HeadlessUndoHost? UndoHost;

		public SimStandIn() : this(typeof(UniversalMapSetIO)) { }

		public SimStandIn(Type io) : this(io, false) { }

		public SimStandIn(Type io, bool undo)
		{
			Udmf = io == typeof(UniversalMapSetIO);
			Manager = Shell<MapManager>();
			Map = new MapSet();
			IO = (MapSetIO)RuntimeHelpers.GetUninitializedObject(io);
			Set(Manager, "map", Map);
			Set(Manager, "io", IO);

			// Keeps IsChanged from reaching for the main window
			Set(Manager, "maploading", true);

			if(undo)
			{
				UndoHost = new HeadlessUndoHost(this);
				Undo = new UndoManager(UndoHost, false);
				Set(Manager, "undoredo", Undo);
			}
			else
			{
				// Uninitialized, so every Rec* call returns before it records
				Set(Manager, "undoredo", Shell<UndoManager>());
			}

			ConfigurationInfo info = Shell<ConfigurationInfo>();
			Set(info, "linedefColorPresets", new LinedefColorPreset[0]);
			Set(Manager, "configinfo", info);

			GameConfiguration config = Shell<GameConfiguration>();
			Set(config, "universalmapformat", Udmf);
			Set(config, "doommapformat", io == typeof(DoomMapSetIO));
			Set(config, "hexenmapformat", io == typeof(HexenMapSetIO));
			Set(config, "impassableflag", Udmf ? "blocking" : "1");
			Set(config, "singlesidedflag", Udmf ? "blocking" : "1");
			Set(config, "doublesidedflag", Udmf ? "twosided" : "4");
			Set(config, "defaultlinedefactivation", "");
			Set(config, "skyflatname", "F_SKY1");

			// The sector trace scans from a vertex to the right map boundary
			Set(config, "leftboundary", -32768);
			Set(config, "rightboundary", 32767);
			Set(config, "topboundary", 32767);
			Set(config, "bottomboundary", -32768);
			Set(config, "safeboundary", 32767);
			Set(config, "linedefflags", new Dictionary<string, string>(StringComparer.Ordinal));
			Set(config, "linedefactivates", new List<LinedefActivateInfo>());
			Set(config, "linedefflagstranslation", new List<FlagTranslation>());
			Set(config, "thingflags", new Dictionary<string, string>(StringComparer.Ordinal));
			Set(config, "thingflagstranslation", new List<FlagTranslation>());
			Set(Manager, "config", config);

			MapOptions options = Shell<MapOptions>();
			Set(options, "defaultfloortexture", "FLOOR0_1");
			Set(options, "defaultceiltexture", "CEIL1_1");
			Set(options, "defaulttoptexture", "STARTAN3");
			Set(options, "defaultwalltexture", "STARTAN3");
			Set(options, "defaultbottomtexture", "STARTAN3");
			Set(Manager, "options", options);

			// Sector.Dispose frees its surface entries; a sector that never built any has none to free
			Renderer2D renderer = Shell<Renderer2D>();
			Set(renderer, "surfaces", Shell<SurfaceManager>());
			Set(Manager, "renderer2d", renderer);
		}

		private static ProgramConfiguration MakeSettings()
		{
			// Interpolate, the default, clamps offsets to a texture's size, which needs the data manager
			ProgramConfiguration settings = new ProgramConfiguration();
			settings.SplitLineBehavior = SplitLineBehavior.CopyXY;
			return settings;
		}

		private static T Shell<T>()
		{
			object o = RuntimeHelpers.GetUninitializedObject(typeof(T));
			GC.SuppressFinalize(o);
			return (T)o;
		}

		private static void Set(object o, string name, object? value) { CollabTest.Set(o, name, value); }

		// The headless part of MapSet.Update(): line caches and sector bounding boxes, which the draw tool's
		// intersection test reads; no triangulation and no surfaces
		public void Refresh()
		{
			Map.Update(true, false);
			foreach(Sector s in Map.Sectors) s.UpdateBBox();
		}

		// Makes this stand-in General.Map until the scope is disposed
		public Scope Enter() { return new Scope(Manager); }

		internal sealed class Scope : IDisposable
		{
			private readonly object? previousmap, previoussettings;

			public Scope(MapManager manager)
			{
				previousmap = MapField.GetValue(null);
				previoussettings = SettingsField.GetValue(null);
				MapField.SetValue(null, manager);
				SettingsField.SetValue(null, SharedSettings);
			}

			public void Dispose()
			{
				MapField.SetValue(null, previousmap);
				SettingsField.SetValue(null, previoussettings);
			}
		}
	}

	// Start maps: a grid of square rooms sharing walls, with textures, tags, things and (UDMF) slopes and custom fields
	internal static class SimMaps
	{
		public const int Cell = 128;

		// Call inside the stand-in's scope
		public static void Grid(SimStandIn peer, int columns, int rows, int things)
		{
			MapSet map = peer.Map;
			map.BeginAddRemove();
			Vertex[,] v = new Vertex[columns + 1, rows + 1];
			for(int y = 0; y <= rows; y++)
				for(int x = 0; x <= columns; x++)
					v[x, y] = map.CreateVertex(new Vector2D(x * Cell, y * Cell));

			Sector[,] s = new Sector[columns, rows];
			for(int y = 0; y < rows; y++)
			{
				for(int x = 0; x < columns; x++)
				{
					Sector sc = map.CreateSector();
					sc.Update(0, 128 + 8 * ((x + y) % 3), "FLOOR4_8", "CEIL3_5", 0, new Dictionary<string, bool>(StringComparer.Ordinal),
						new List<int> { (x + y * columns) % 4 == 3 ? 10 + x : 0 }, 160 + 16 * (x % 3),
						double.NaN, new Vector3D(), double.NaN, new Vector3D());
					if(peer.Udmf && (x + y) % 5 == 4)
					{
						sc.FloorSlope = new Vector3D(0, 0.125, 0.992);
						sc.FloorSlopeOffset = -8;
						sc.Fields.Add("lightcolor", new UniValue(UniversalType.Color, 0xffc080));
					}
					s[x, y] = sc;
				}
			}

			// Horizontal walls: the front is the room below, or the room above on the bottom edge
			for(int y = 0; y <= rows; y++)
			{
				for(int x = 0; x < columns; x++)
				{
					Sector below = y > 0 ? s[x, y - 1] : null;
					Sector above = y < rows ? s[x, y] : null;
					if(below != null) Wall(peer, v[x, y], v[x + 1, y], below, above);
					else Wall(peer, v[x + 1, y], v[x, y], above, null);
				}
			}

			// Vertical walls: the front is the room to the east, or the room to the west on the east edge
			for(int x = 0; x <= columns; x++)
			{
				for(int y = 0; y < rows; y++)
				{
					Sector east = x < columns ? s[x, y] : null;
					Sector west = x > 0 ? s[x - 1, y] : null;
					if(east != null) Wall(peer, v[x, y], v[x, y + 1], east, west);
					else Wall(peer, v[x, y + 1], v[x, y], west, null);
				}
			}

			for(int i = 0; i < things; i++)
			{
				Thing t = map.CreateThing();
				int cx = i % columns, cy = (i / columns) % rows;
				t.Update(i == 0 ? 1 : 3001 + i % 4, cx * Cell + 32 + 16 * (i % 5), cy * Cell + 64, 0, 45 * (i % 8), 0, 0, 1.0, 1.0,
					new Dictionary<string, bool>(StringComparer.Ordinal) { { peer.Udmf ? "skill1" : "1", true } }, 0, 0, 0, new int[Thing.NUM_ARGS]);
			}

			map.EndAddRemove();
			peer.Refresh();
		}

		// Reads a UDMF TEXTMAP into the stand-in's map under the Zandronum UDMF configuration's field types.
		// A float the reader stored on an integer field is rounded, as a mapper would have to before a session starts.
		public static void FromTextmap(SimStandIn peer, byte[] textmap)
		{
			const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
			string[] statics = { "thisasm", "scriptconfigs", "settings", "errorlogger" };
			object?[] previous = statics.Select(name => typeof(General).GetField(name, Static)!.GetValue(null)).ToArray();
			try
			{
				typeof(General).GetField("thisasm", Static)!.SetValue(null, typeof(General).Assembly);
				typeof(General).GetField("scriptconfigs", Static)!.SetValue(null, new Dictionary<string, ScriptConfiguration>());
				typeof(General).GetField("settings", Static)!.SetValue(null, new ProgramConfiguration());
				typeof(General).GetField("errorlogger", Static)!.SetValue(null, new ErrorLogger());
				string dir = Path.Combine(Path.GetDirectoryName(typeof(Configuration).Assembly.Location)!, "Configurations");
				Configuration cfg = new Configuration(Path.Combine(dir, "Zandronum_DoomUDMF.cfg"), true);
				if(cfg.ErrorResult) throw new InvalidOperationException(cfg.ErrorDescription);
				GameConfiguration config = new GameConfiguration(cfg);

				var uifields = new Dictionary<MapElementType, Dictionary<string, UniversalType>>();
				foreach(var (type, data) in new[] { (MapElementType.LINEDEF, config.LinedefFields), (MapElementType.SECTOR, config.SectorFields),
					(MapElementType.SIDEDEF, config.SidedefFields), (MapElementType.THING, config.ThingFields), (MapElementType.VERTEX, config.VertexFields) })
				{
					uifields[type] = new Dictionary<string, UniversalType>(StringComparer.Ordinal);
					foreach(UniversalFieldInfo ufi in data.Where(o => o.Managed)) uifields[type][ufi.Name] = (UniversalType)ufi.Type;
				}

				// The reader asks the map's configuration about fields; the stand-in's own comes back afterwards
				object? shell = CollabTest.Get(peer.Manager, "config");
				CollabTest.Set(peer.Manager, "config", config);
				try
				{
					peer.Map.BeginAddRemove();
					new UniversalStreamReader(uifields).Read(peer.Map, new MemoryStream(textmap));
					peer.Map.EndAddRemove();
				}
				finally
				{
					CollabTest.Set(peer.Manager, "config", shell);
				}
			}
			finally
			{
				for(int i = 0; i < statics.Length; i++) typeof(General).GetField(statics[i], Static)!.SetValue(null, previous[i]);
			}

			foreach(MapElement e in peer.Map.Vertices.Cast<MapElement>().Concat(peer.Map.Linedefs).Concat(peer.Map.Sidedefs).Concat(peer.Map.Sectors).Concat(peer.Map.Things))
			{
				foreach(string key in e.Fields.Keys.ToList())
				{
					UniValue f = e.Fields[key];
					if(f.Type == (int)UniversalType.Integer && f.Value is double) e.Fields[key] = new UniValue(UniversalType.Integer, (int)Math.Round((double)f.Value));
				}
			}
			peer.Refresh();
		}

		private static void Wall(SimStandIn peer, Vertex a, Vertex b, Sector front, Sector back)
		{
			MapSet map = peer.Map;
			Linedef l = map.CreateLinedef(a, b);
			Sidedef f = map.CreateSidedef(l, true, front);
			if(back == null)
			{
				f.SetTextureMid("STARTAN3");
			}
			else
			{
				Sidedef k = map.CreateSidedef(l, false, back);
				f.SetTextureHigh("STONE2");
				k.SetTextureLow("STONE2");
			}
			l.ApplySidedFlags();
		}
	}
}
