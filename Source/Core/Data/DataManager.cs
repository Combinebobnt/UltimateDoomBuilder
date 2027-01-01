
#region ================== Copyright (c) 2007 Pascal vd Heiden

/*
 * Copyright (c) 2007 Pascal vd Heiden, www.codeimp.com
 * This program is released under GNU General Public License
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 */

#endregion

#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Compilers;
using CodeImp.DoomBuilder.Data.Scripting;
using CodeImp.DoomBuilder.GZBuilder.Data;
using CodeImp.DoomBuilder.GZBuilder.Models;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Windows;
using CodeImp.DoomBuilder.ZDoom;
using Matrix = CodeImp.DoomBuilder.Rendering.Matrix;
using CodeImp.DoomBuilder.Controls;
using CodeImp.DoomBuilder.Dehacked;
using System.Diagnostics;

#endregion

namespace CodeImp.DoomBuilder.Data
{
	public sealed class DataManager
	{
		#region ================== Constants
		
		public const string INTERNAL_PREFIX = "internal:";
		public const int CLASIC_IMAGE_NAME_LENGTH = 8; //mxd
		private const int MAX_SKYTEXTURE_SIZE = 2048; //mxd
		internal static readonly char[] CATEGORY_SPLITTER = { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }; //mxd

		private long UNKNOWN_THING; //mxd
		private long MISSING_THING; //mxd
		
		#endregion

		#region ================== Variables
		
		// Data containers
		private List<DataReader> containers;
		private string lumpfilterkey = "off"; // "off", or "on:" and the lump filter names applied to the containers
		private DataReader currentreader;
		// Owned by MapManager; null when none was handed over
		private MaterialOverlayStore materialoverlays;
		private MaterialSlotAllocator materialslots;
		private IMaterialShaderDevice materialdevice;

		// Palette
		private Playpal palette;
		private ColorMap mainColormap;

		// Textures, Flats and Sprites
		private Dictionary<long, ImageData> textures;
		private Dictionary<long, long> texturenamesshorttofull; //mxd
		private List<string> texturenames;
		private Dictionary<long, ImageData> flats;
		private Dictionary<long, long> flatnamesshorttofull; //mxd
		private Dictionary<long, long> flatnamesfulltoshort; //mxd
		private List<string> flatnames;
		private Dictionary<long, ImageData> sprites;
		private Dictionary<string, ImageData> graphicdefinitions; // TEXTURES graphic definitions: layer sources only
		private Dictionary<string, ImageData> spritedefinitions; // TEXTURES sprite definitions, for Sprite layers
		private LayerSourceCache layersources;
		private List<MatchingTextureSet> texturesets;
		private List<ResourceTextureSet> resourcetextures;
		private AllTextureSet alltextures;
		private AllTextureSet walltextureset;
		private AllTextureSet flattextureset;
		private TextureAnimator animator;
		private TextureAnimationOrder animationorder;
		private Dictionary<int, ImageData> animationimages;
		private Dictionary<ImageData, int> animationkeys;
		private readonly HashSet<string> switchtextures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		private EmissiveTable emissivetable = EmissiveTable.Empty;
		private struct MaterialImageRegistration
		{
			internal int Resource, Source, Order;
		}
		private Dictionary<ImageData, MaterialImageRegistration> materialregistrations;
		private Dictionary<ImageData, WarpInfo> warps;

		//mxd 
		private Dictionary<int, ModelData> modeldefentries; //Thing.Type, Model entry
		private Dictionary<int, DynamicLightData> gldefsentries; //Thing.Type, Light entry
		private Dictionary<ImageData, GldefsMaterial> materials;
		private readonly Dictionary<ImageData, ResolvedMaterial> resolvedmaterials = new Dictionary<ImageData, ResolvedMaterial>();
		private readonly Dictionary<ImageData, ResolvedMaterial> resolvedwarpmaterials = new Dictionary<ImageData, ResolvedMaterial>();
		private Dictionary<string, KeyValuePair<string, bool>> automaterialfiles;
		private readonly Dictionary<string, ImageData> materialimages = new Dictionary<string, ImageData>(StringComparer.OrdinalIgnoreCase);
		private readonly Dictionary<string, UserShaderProgram> materialprograms = new Dictionary<string, UserShaderProgram>();
		private readonly Dictionary<ImageData, ImageData> shortmaterialimages = new Dictionary<ImageData, ImageData>();
		private readonly Dictionary<string, ImageData> fullmaterialimages = new Dictionary<string, ImageData>(StringComparer.OrdinalIgnoreCase);
		private MapInfo mapinfo;
		private Dictionary<string, KeyValuePair<int, int>> reverbs; //<name, <arg1, arg2> 
		private Dictionary<long, GlowingFlatData> glowingflats; // Texture name hash, Glowing Flat Data
		private Dictionary<string, SkyboxInfo> skyboxes; 
		private string[] soundsequences;
		private string[] terrainnames; 
		private Dictionary<string, string> floorterrains; // TERRAIN floor mappings, engine table first
		private bool modfloorterrain; // A resource maps a flat apart from the engine table
		private string[] damagetypes;
		private Dictionary<string, PixelColor> knowncolors; // Colors parsed from X11R6RGB lump. Color names are lowercase without spaces
		private CvarsCollection cvars; // Variables parsed from CVARINFO
		private Dictionary<int, PixelColor> lockcolors; // Lock colors defined in LOCKDEFS
		private Dictionary<int, int> lockableactions; // <Action number, arg referenceing "keys" enum number>
		private Dictionary<int, AmbientSoundInfo> ambientsounds;

		//mxd. Text resources
		private Dictionary<ScriptType, HashSet<ScriptResource>> scriptresources;

        // Background loading
        private readonly object syncobject = new object();
		private Queue<ImageData> imageque;
		private Thread[] backgroundloader;
		private int waitingloaders;
		private long backgroundloadstart;
		private bool backgrounddrainpending;
		private BackgroundDrainTiming drainparts;
		private long lastenqueue;
		private bool stoploaders; // Under syncobject
		private ResourceFingerprint configurationfingerprint;
		
		// Special images
		private ImageData missingtexture3d;
		private ImageData unknowntexture3d;
		private UnknownImage unknownimage; //mxd
		private ImageData hourglass3d;
		private ImageData crosshair;
		private ImageData crosshairbusy;
		private Dictionary<string, long> internalspriteslookup; //mxd
		private ImageData whitetexture;
		private ImageData blacktexture; //mxd
		private ImageData thingtexture; //mxd

		//mxd. Texture Browser images
		private ImageData foldertexture;
		private ImageData folderuptexture;

		//mxd. Sky textures
		private CubeTexture skybox; // GZDoom skybox

		//mxd. Comment icons
		private ImageData[] commenttextures;
		
		// Things combined with things created from Decorate
		private DecorateParser decorate;
        private ZScriptParser zscript;
        private Dictionary<string, ActorStructure> zdoomclasses;

		// Folds engine class and light messages while a requiredarchives entry isn't loaded
		private EngineArchiveFold enginefold;
		private EngineNames enginenames;
		private List<ThingCategory> thingcategories;
		private Dictionary<int, ThingTypeInfo> thingtypes;
		private readonly HashSet<int> replacedthingtypes = new HashSet<int>(); // Numbers whose class a "replaces" actor took over
		private Dictionary<string, List<int>> classtwins = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase); // Set by CreateActorsByClassList

		// Dehacked
		private DehackedParser dehacked;
		
		// Disposing
		private bool isdisposed;

		#endregion

		#region ================== Properties

		//mxd
		internal Dictionary<int, ModelData> ModeldefEntries { get { return modeldefentries; } }
		internal Dictionary<int, DynamicLightData> GldefsEntries { get { return gldefsentries; } }
		internal Dictionary<ImageData, GldefsMaterial> Materials { get { return materials; } }
		internal MaterialOverlayStore MaterialOverlays { get { return materialoverlays; } set { materialoverlays = value; } }
		public MapInfo MapInfo { get { return mapinfo; } }
		public Dictionary<string, KeyValuePair<int, int>> Reverbs { get { return reverbs; } }
		public Dictionary<long, GlowingFlatData> GlowingFlats { get { return glowingflats; } }
		public string[] SoundSequences { get { return soundsequences; } }
		public string[] TerrainNames { get { return terrainnames; } }
		public string[] DamageTypes { get { return damagetypes; } }
		public Dictionary<string, PixelColor> KnownColors { get { return knowncolors; } }
		internal Dictionary<ScriptType, HashSet<ScriptResource>> ScriptResources { get { return scriptresources; } }
		internal CvarsCollection CVars { get { return cvars; } }
		public Dictionary<int, PixelColor> LockColors { get { return lockcolors; } }
		public Dictionary<int, int> LockableActions { get { return lockableactions; } }
		public Dictionary<int, AmbientSoundInfo> AmbientSounds { get { return ambientsounds; } }

		//mxd
		internal IEnumerable<DataReader> Containers { get { return containers; } }
		internal string LumpFilterKey { get { return lumpfilterkey; } }
		internal LayerSourceCache LayerSources { get { return layersources; } }

		public Playpal Palette { get { return palette; } }
		public ColorMap MainColorMap { get { return mainColormap; } }		
		public ICollection<ImageData> Textures { get { return textures.Values; } }
		public ICollection<ImageData> Flats { get { return flats.Values; } }
		public List<string> TextureNames { get { return texturenames; } }
		public List<string> FlatNames { get { return flatnames; } }
		public bool IsDisposed { get { return isdisposed; } }
		public ImageData MissingTexture3D { get { return missingtexture3d; } }
		public ImageData UnknownTexture3D { get { return unknowntexture3d; } }
        public ImageData UnknownImage {  get { return unknownimage; } }
		public ImageData Hourglass3D { get { return hourglass3d; } }
		public ImageData Crosshair3D { get { return crosshair; } }
		public ImageData CrosshairBusy3D { get { return crosshairbusy; } }
        public Texture LoadingTexture { get; private set; }
        public Texture FailedTexture { get; private set; }
        public ImageData WhiteTexture { get { return whitetexture; } }
		public ImageData BlackTexture { get { return blacktexture; } } //mxd
		public ImageData ThingTexture { get { return thingtexture; } } //mxd
		internal ImageData FolderTexture { get { return foldertexture; } } //mxd
		internal ImageData FolderUpTexture { get { return folderuptexture; } } //mxd
		public ImageData[] CommentTextures { get { return commenttextures; } } //mxd
		internal CubeTexture SkyBox { get { return skybox; } } //mxd
		public List<ThingCategory> ThingCategories { get { return thingcategories; } }
		public ICollection<ThingTypeInfo> ThingTypes { get { return thingtypes.Values; } }
		public IReadOnlyList<DehackedThing> DehackedThings { get { return (dehacked != null) ? dehacked.Things : new List<DehackedThing>(); } }
		public DecorateParser Decorate { get { return decorate; } }
        public ZScriptParser ZScript { get { return zscript; } }
		internal ICollection<MatchingTextureSet> TextureSets { get { return texturesets; } }
		internal ICollection<ResourceTextureSet> ResourceTextureSets { get { return resourcetextures; } }
		internal AllTextureSet AllTextureSet { get { return alltextures; } }
		internal AllTextureSet WallTextureSet { get { return walltextureset; } }
		internal AllTextureSet FlatTextureSet { get { return flattextureset; } }
		public TextureAnimator Animator { get { return animator; } }
		internal EmissiveTable EmissiveTable { get { return emissivetable; } }
		
		public bool IsLoading
		{
			get
			{
				if(imageque != null)
					return (backgroundloader != null) && backgroundloader.Any(x => x.IsAlive) && ((imageque.Count > 0));
				return false;
			}
		}

        internal const float DOOM_PIXEL_RATIO = 1.2f;

        public float VerticalViewStretch
        {
            get
            {
                if (mapinfo == null)
                    return DOOM_PIXEL_RATIO;
                return mapinfo.PixelRatio;
            }
        }

        public float InvertedVerticalViewStretch
        {
            get
            {
                return 1.0f / VerticalViewStretch;
            }
        }

        #endregion

        #region ================== Constructor / Disposer

        // Constructor
        internal DataManager()
		{
            FailedTexture = new Texture(General.Map.Graphics, Properties.Resources.Failed);
            LoadingTexture = new Texture(General.Map.Graphics, Properties.Resources.Hourglass);

            // Load special images (mxd: the rest is loaded in LoadInternalTextures())
            whitetexture = new ResourceImage("CodeImp.DoomBuilder.Resources.White.png") { UseColorCorrection = false };
			blacktexture = new ResourceImage("CodeImp.DoomBuilder.Resources.Black.png") { UseColorCorrection = false }; //mxd
			unknownimage = new UnknownImage(); //mxd. There should be only one!

			//mxd. Textures browser images
			foldertexture = new ResourceImage("CodeImp.DoomBuilder.Resources.Folder96.png") { UseColorCorrection = false };
			folderuptexture = new ResourceImage("CodeImp.DoomBuilder.Resources.Folder96Up.png") { UseColorCorrection = false };

			//mxd. Create comment icons
			commenttextures = new ImageData[]
			                  {
				                  new ResourceImage("CodeImp.DoomBuilder.Resources.CommentRegular.png") { UseColorCorrection = false },
								  new ResourceImage("CodeImp.DoomBuilder.Resources.CommentInfo.png") { UseColorCorrection = false },
								  new ResourceImage("CodeImp.DoomBuilder.Resources.CommentQuestion.png") { UseColorCorrection = false },
								  new ResourceImage("CodeImp.DoomBuilder.Resources.CommentProblem.png") { UseColorCorrection = false },
								  new ResourceImage("CodeImp.DoomBuilder.Resources.CommentSmile.png") { UseColorCorrection = false },
			                  };
		}
		
		// Disposer
		internal void Dispose()
		{
			// Not already disposed?
			if(!isdisposed)
			{
				// Clean up
				Unload();
				missingtexture3d.Dispose();
				missingtexture3d = null;
				unknowntexture3d.Dispose();
				unknowntexture3d = null;
				hourglass3d.Dispose();
				hourglass3d = null;
				crosshair.Dispose();
				crosshair = null;
				crosshairbusy.Dispose();
				crosshairbusy = null;
				whitetexture.Dispose();
				whitetexture = null;
				blacktexture.Dispose(); //mxd
				blacktexture = null; //mxd
				thingtexture.Dispose(); //mxd
				thingtexture = null; //mxd
				unknownimage.Dispose(); //mxd
				unknownimage = null; //mxd
				foldertexture.Dispose(); //mxd
				foldertexture = null; //mxd
				folderuptexture.Dispose(); //mxd
				folderuptexture = null; //mxd
				for(int i = 0; i < commenttextures.Length; i++) //mxd
				{
					commenttextures[i].Dispose();
					commenttextures[i] = null;
				}
				commenttextures = null;
				if(skybox != null) //mxd
				{
					skybox.Dispose();
					skybox = null;
				}
				
				// Done
				isdisposed = true;
			}
		}

		#endregion

		#region ================== Loading / Unloading

		// This loads all data resources
		internal void Load(DataLocationList configlist, DataLocationList maplist, DataLocation maplocation, ResourceReaderPool readers = null)
		{
			//mxd. Don't modify original lists
			DataLocationList configlistcopy = new DataLocationList(configlist);
			DataLocationList maplistcopy = new DataLocationList(maplist);

			//mxd. If maplocation was already added as a resource, make sure it's singular and is the last in the list
			configlistcopy.Remove(maplocation);
			maplistcopy.Remove(maplocation);
			maplistcopy.Add(maplocation);

			Load(configlistcopy, maplistcopy, readers);
		}

		// This loads all data resources
		internal void Load(DataLocationList configlist, DataLocationList maplist, ResourceReaderPool readers = null)
		{
			StageTimer timing = new StageTimer("Load");
			configurationfingerprint = CaptureConfiguration();
			Dictionary<long, ImageData> texturesonly = new Dictionary<long, ImageData>();
			Dictionary<long, ImageData> colormapsonly = new Dictionary<long, ImageData>();
			Dictionary<long, ImageData> flatsonly = new Dictionary<long, ImageData>();

			// Create collections
			containers = new List<DataReader>();
			animator = new TextureAnimator();
			animationorder = new TextureAnimationOrder();
			animationimages = new Dictionary<int, ImageData>();
			animationkeys = new Dictionary<ImageData, int>();
			materialregistrations = new Dictionary<ImageData, MaterialImageRegistration>();
			warps = new Dictionary<ImageData, WarpInfo>();
			textures = new Dictionary<long, ImageData>();
			flats = new Dictionary<long, ImageData>();
			sprites = new Dictionary<long, ImageData>();
			texturenames = new List<string>();
			flatnames = new List<string>();
			texturenamesshorttofull = new Dictionary<long, long>(); //mxd
			flatnamesshorttofull = new Dictionary<long, long>(); //mxd
			flatnamesfulltoshort = new Dictionary<long, long>(); //mxd
			imageque = new Queue<ImageData>();
			texturesets = new List<MatchingTextureSet>();
			thingcategories = General.Map.Config.GetThingCategories();
			thingtypes = General.Map.Config.GetThingTypes();

			//mxd. Create even more collections!
			modeldefentries = new Dictionary<int, ModelData>();
			gldefsentries = new Dictionary<int, DynamicLightData>();
			materials = new Dictionary<ImageData, GldefsMaterial>();
			reverbs = new Dictionary<string, KeyValuePair<int, int>>(StringComparer.Ordinal);
			glowingflats = new Dictionary<long, GlowingFlatData>();
			skyboxes = new Dictionary<string, SkyboxInfo>(StringComparer.Ordinal);
			soundsequences = new string[0];
			terrainnames = new string[0];
			floorterrains = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			scriptresources = new Dictionary<ScriptType, HashSet<ScriptResource>>();
			damagetypes = new string[0];
			knowncolors = new Dictionary<string, PixelColor>(StringComparer.OrdinalIgnoreCase);
			cvars = new CvarsCollection();
			ambientsounds = new Dictionary<int, AmbientSoundInfo>();
			enginefold = new EngineArchiveFold(General.ErrorLogger.Add);

			// Load texture sets
			foreach(DefinedTextureSet ts in General.Map.ConfigSettings.TextureSets)
				texturesets.Add(new MatchingTextureSet(ts));
			
			// Sort the texture sets
			texturesets.Sort();
			
			// Special textures sets
			alltextures = new AllTextureSet();
			walltextureset = new AllTextureSet();
			flattextureset = new AllTextureSet();
			resourcetextures = new List<ResourceTextureSet>();
			
			// Go for all locations
			DataLocationList locations = DataLocationList.Combined(configlist, maplist); //mxd
			if(General.Map.Options != null)
				GeneratedTexturesMapSettings.MoveListedPackLast(locations, General.Map.Options.GeneratedTextures.PackPath, General.Map.FilePathName);
			string prevofficialiwad = string.Empty; //mxd
			timing.Mark("collections");
			foreach(DataLocation dl in locations)
			{
				// Nothing chosen yet
				DataReader c = null;
				bool reused = false;
				int errorcount = General.ErrorLogger.ErrorsCount;

				// TODO: Make this work more elegant using reflection.
				// Make DataLocation.type of type Type and assign the
				// types of the desired reader classes.

				try
				{
					reused = readers != null && readers.TryTake(dl, out c);
					// Choose container type
					if(!reused) switch (dl.type)
					{
						//mxd. Load resource in read-only mode if:
						// 1. UseResourcesInReadonlyMode map option is set.
						// 2. OR file has "Read only" flag set.
						// 3. OR resource has "Exclude from testing parameters" flag set.
						// 4. OR resource is official IWAD.

						// WAD file container
						case DataLocation.RESOURCE_WAD:
							c = new WADReader(dl, General.Map.Config, true);
							break;

						// Directory container
						case DataLocation.RESOURCE_DIRECTORY:
							c = new DirectoryReader(dl, General.Map.Config, true);
							break;

						// PK3 file container
						case DataLocation.RESOURCE_PK3:
							c = new PK3Reader(dl, General.Map.Config, true);
							break;
					}
				}
				catch (Exception e)
				{
					// Unable to load resource
					General.ErrorLogger.Add(ErrorType.Error, "Unable to load resources from location \"" + dl.location + "\". Please make sure the location is accessible and not in use by another program. The resources will now be loaded with this location excluded. You may reload the resources to try again.\n" + e.GetType().Name + " when creating data reader: " + e.Message);
					General.WriteLogLine(e.StackTrace);
					timing.Mark("reader failed \"" + dl.GetDisplayName() + "\"");
					continue;
				}

				// Add container
				if(c != null)
				{
					// Rebuild diagnostic-bearing readers so their construction warnings are reported again.
					if(General.ErrorLogger.ErrorsCount != errorcount) c.Fingerprint = null;
					if(c is WADReader && ((WADReader)c).WadFile.IsOfficialIWAD)
					{
						if(!string.IsNullOrEmpty(prevofficialiwad))
							General.ErrorLogger.Add(ErrorType.Warning, "Using more than one official IWAD as a resource is not recommended. Consider removing \"" + prevofficialiwad + "\" or \"" + dl.GetDisplayName() + "\".");
						prevofficialiwad = dl.GetDisplayName();
					}
					containers.Add(c);
					resourcetextures.Add(c.TextureSet);
					General.WriteLogLine("Resource reader: " + (reused ? "reused" : "rebuilt") + " \"" + dl.GetDisplayName() + "\" (" + c.GetType().Name + ")");
				}
				timing.Mark("reader \"" + dl.GetDisplayName() + "\" (" + (c != null ? c.GetType().Name : "unknown") + ")");
			}

			// Engine filter/<name>/ content, before anything reads the containers
			lumpfilterkey = "off";
			if(General.Map.Config.UseLumpFilters) ApplyLumpFilters();
			if(General.Map.Options != null && !string.IsNullOrEmpty(General.Map.Options.GeneratedTextures.PackPath))
				AlignedFlatBaker.WarnIfClassicTablesStale(containers);
			timing.Mark("lump filters");

			// Load stuff
			LoadX11R6RGB(); //mxd
			LoadPalette();
			LoadMainColorMap();
			timing.Mark("palette colormap and X11R6RGB");
			Dictionary<string, TexturesParser> cachedparsers = new Dictionary<string, TexturesParser>(); //mxd
			StageTimer texturetiming = new StageTimer("Textures");
			TexturesStageTiming textureparts = TexturesStageTiming.Begin();
			int texcount, flatcount, colormapcount;
			try
			{
				texcount = LoadTextures(texturesonly, texturenamesshorttofull, cachedparsers);
				texturetiming.Mark("textures");
				flatcount = LoadFlats(flatsonly, flatnamesshorttofull, cachedparsers);
				texturetiming.Mark("flats");
				colormapcount = LoadColormaps(colormapsonly);
				texturetiming.Mark("colormaps");
				LoadSprites(cachedparsers);
				texturetiming.Mark("sprites");
			}
			finally { TexturesStageTiming.End(); }
			cachedparsers = null; //mxd
			timing.Mark("textures flats colormaps and sprites");
			textureparts.Log();

			//mxd. Load MAPINFO and CVARINFO. Should happen before parisng DECORATE
			LoadMapInfo(out Dictionary<int, string> spawnnums, out Dictionary<int, string> doomednums);
			LoadCvarInfo();
			LoadLockDefs();

			// Load DECALDEF
			LoadDecalDefs();

			//mxd. Load Script Editor-only stuff...
			LoadExtraTextLumps();
			timing.Mark("MAPINFO CVARINFO LOCKDEFS DECALDEF and extra text");

			LoadDehackedThings();
			timing.Mark("DEHACKED");
            LoadZScriptThings();
			timing.Mark("ZScript");
            LoadDecorateThings();
			timing.Mark("DECORATE");
			enginefold.Decide(CheckEngineArchives(), General.Map.Config.Name, GetEngineNames);
			StageTimer thingtiming = new StageTimer("Thing");
			ApplyDehackedThings();
			thingtiming.Mark("dehacked apply");
			FixRenamedDehackedSprites();
			thingtiming.Mark("dehacked sprite renames");
            int thingcount = ApplyZDoomThings(spawnnums, doomednums, thingtiming);
			int spritecount = LoadThingSprites(thingtiming);
			timing.Mark("thing apply fixup and sprites");
			LoadInternalSprites();
			LoadInternalTextures(); //mxd
			timing.Mark("internal sprites and textures");

			//mxd. Load more stuff
			LoadReverbs();
			LoadSndSeq();
			LoadSndInfo();
			LoadVoxels();
			General.MainWindow.DisplayReady();
			timing.Mark("reverbs sndseq sndinfo and voxels");
			
			// Process colormaps (we just put them in as textures)
			foreach(KeyValuePair<long, ImageData> t in colormapsonly)
			{
				textures.Add(t.Key, t.Value);
				texturenames.Add(t.Value.Name);
			}
			
			// Process textures
			foreach(KeyValuePair<long, ImageData> t in texturesonly)
			{
				if(!textures.ContainsKey(t.Key))
				{
					textures.Add(t.Key, t.Value);

					//mxd. Add both short and long names?
					if(t.Value.HasLongName) texturenames.Add(t.Value.ShortName);
					texturenames.Add(t.Value.Name);
				}
			}

			// Process flats
			foreach(KeyValuePair<long, ImageData> f in flatsonly) 
			{
				flats.Add(f.Key, f.Value);

				//mxd. Add both short and long names?
				if(f.Value.HasLongName) flatnames.Add(f.Value.ShortName);
				flatnames.Add(f.Value.Name);
			}

			// Mixed textures and flats?
			if(General.Map.Config.MixTexturesFlats) 
			{
				// Add textures to flats
				foreach(KeyValuePair<long, ImageData> t in texturesonly) 
				{
					if(!flats.ContainsKey(t.Key)) 
					{
						flats.Add(t.Key, t.Value);

						//mxd. Add both short and long names?
						if(t.Value.HasLongName) flatnames.Add(t.Value.ShortName);
						flatnames.Add(t.Value.Name);
					}
					else if(t.Value.TextureNamespace == TextureNamespace.TEXTURE)
					{
						//TODO: check this!
						flats[t.Key] = t.Value;
					}
				}

				//mxd
				foreach(KeyValuePair<long, long> t in texturenamesshorttofull)
					if(!flatnamesshorttofull.ContainsKey(t.Key)) flatnamesshorttofull.Add(t.Key, t.Value);

				//mxd
				flatnamesfulltoshort = flatnamesshorttofull.ToDictionary(t => t.Value, t => t.Key); //flatnamesshorttofull.ToDictionary(kp => kp.Value, kp => kp.Key);

				// Add flats to textures
				foreach(KeyValuePair<long, ImageData> f in flatsonly) 
				{
					if(!textures.ContainsKey(f.Key)) 
					{
						textures.Add(f.Key, f.Value);

						//mxd. Add both short and long names?
						if(f.Value.HasLongName && !texturenames.Contains(f.Value.ShortName)) texturenames.Add(f.Value.ShortName);
						if(!texturenames.Contains(f.Value.Name)) texturenames.Add(f.Value.Name);
					}
				}

				//mxd
				foreach(KeyValuePair<long, long> t in flatnamesshorttofull)
					if(!texturenamesshorttofull.ContainsKey(t.Key)) texturenamesshorttofull.Add(t.Key, t.Value);

				// Do the same on the data readers
				foreach(DataReader dr in containers)
					dr.TextureSet.MixTexturesAndFlats();
			}

			//mxd. Should be done after loading textures...
			timing.Mark("texture and flat merge");
			int hirestexcount = LoadHiResTextures();

			//mxd. Create camera textures. Should be done after loading textures.
			animationorder.Seal();
			AnimdefsParser animdefs = LoadAnimdefs();
			SplitMaterialImageIdentities();
			LoadAnimations(animdefs);
			LoadSwitches(animdefs);
			foreach(int key in animator.FrameKeys) animationimages[key].IsReadyFor(true);

			//mxd
			LoadTerrain();
			
			// Sort names
			texturenames.Sort();
			flatnames.Sort();
			timing.Mark("hires animdefs and terrain");

			// biwa. Moved model processing after texture processing, since the model might need one of those textures
			Dictionary<string, int> actorsbyclass = CreateActorsByClassList();
			LoadModeldefs(actorsbyclass);
			foreach (Thing t in General.Map.Map.Things) t.UpdateCache();

			LoadGldefs(actorsbyclass);
			enginefold.Emit();

			// Sort things
			foreach (ThingCategory tc in thingcategories) tc.SortIfNeeded();
			timing.Mark("modeldefs thing cache and gldefs");

			// Update the used textures
			General.Map.Data.UpdateUsedTextures(timing);

			// Add texture names to texture sets
			foreach(KeyValuePair<long, ImageData> img in textures)
			{
				string upper = img.Value.ShortName.ToUpperInvariant();
				foreach(MatchingTextureSet ms in texturesets)
					ms.AddTexture(img.Value, upper);
			}

			// Add flat names to texture sets
			foreach(KeyValuePair<long, ImageData> img in flats)
			{
				string upper = img.Value.ShortName.ToUpperInvariant();
				foreach(MatchingTextureSet ms in texturesets)
					ms.AddFlat(img.Value, upper);
			}
			timing.Mark("texture set matching");

			// Add to all
			foreach(KeyValuePair<long, ImageData> img in textures)
			{
				alltextures.AddTexture(img.Value);
				walltextureset.AddTexture(img.Value);
			}
			foreach(KeyValuePair<long, ImageData> img in flats)
			{
				alltextures.AddFlat(img.Value);
				flattextureset.AddFlat(img.Value);
			}
			timing.Mark("all texture sets");
			LogTextureSets();

			//mxd. Create skybox texture(s)
			SetupSkybox();

            // [ZZ] clear texture/flat cache in ImageSelectorPanel
            ImageSelectorPanel.ClearCachedPreviews();
			
			// The bake's emissive table: on this thread, before the loader takes the images
			LoadEmitdefs();
			timing.Mark("emitdefs");

			// Start background loading
			StartBackgroundLoader(true);
			timing.Mark("skybox preview clear and loader start");
			
			// Output info
			General.WriteLogLine("Loaded " + texcount + " textures, " + flatcount + " flats, " + hirestexcount + " hires textures, " +
				colormapcount + " colormaps, " + spritecount + " sprites, " + 
				thingcount + " decorate things, " + modeldefentries.Count + " model/voxel definitions, " + 
				gldefsentries.Count + " dynamic light definitions, " + materials.Count + " materials, " +
				glowingflats.Count + " glowing flat definitions, " + skyboxes.Count + " skybox definitions, " +
				reverbs.Count + " sound environment definitions, " + animator.Count + " texture animations");

			if (General.ErrorLogger.HasChanged)
			{
				string key = Actions.Action.GetShortcutKeyDesc(General.Actions.GetActionByName("builder_showerrors").ShortcutKey);
				string keymessage = "";

				if (!string.IsNullOrEmpty(key))
					keymessage = $" ({key})";

				if (General.ErrorLogger.IsWarningAdded)
					General.ToastManager.ShowToast("resourcewarningsanderrors", ToastType.WARNING, ToastManager.TITLE_WARNING, $"There were warnings while loading the resources. Please review the messages in the Warnings and Errors window{keymessage}.", "There were warnings while loading the resources.");
				else if(General.ErrorLogger.IsErrorAdded)
					General.ToastManager.ShowToast("resourcewarningsanderrors", ToastType.ERROR, ToastManager.TITLE_ERROR, $"There were errors while loading the resources. Please review the messages in the Warnings and Errors window{keymessage}.", "There were errors while loading the resources.");
			}
			timing.Done();
		}
		
		private static ResourceFingerprint CaptureConfiguration()
		{
			return ResourceFingerprint.Capture(new DataLocation(DataLocation.RESOURCE_WAD,
				Path.Combine(General.ConfigsPath, General.Map.ConfigSettings.Filename), false, false, false, null));
		}

		internal ResourceReaderPool DetachReadersForReload()
		{
			StopBackgroundLoader();
			ResourceReaderPool readers = new ResourceReaderPool();
			if(isdisposed || containers == null) return readers;
			if(configurationfingerprint == null || !configurationfingerprint.Matches(CaptureConfiguration())) return readers;
			try
			{
				for(int i = containers.Count - 1; i >= 0; i--)
					if(readers.TryAdd(containers[i], General.Map.FilePathName)) containers.RemoveAt(i);
				return readers;
			}
			catch { readers.Dispose(); throw; }
		}

		// This unloads all data
		private void Unload()
		{
			// Stop background loader
			StopBackgroundLoader();
			
			// Dispose decorate
			decorate.Dispose();
			
			// Dispose resources
			ClearMaterialImages();
			foreach(ImageData image in shortmaterialimages.Values) image.Dispose();
			shortmaterialimages.Clear();
			foreach(ImageData image in fullmaterialimages.Values) if(image != null) image.Dispose();
			fullmaterialimages.Clear();
			foreach(KeyValuePair<long, ImageData> i in textures) i.Value.Dispose();
			foreach(KeyValuePair<long, ImageData> i in flats) i.Value.Dispose();
			foreach(KeyValuePair<long, ImageData> i in sprites) i.Value.Dispose();
			ClearLayerDefinitions();
			foreach(ImageData image in animationimages.Values) image.Dispose();
			animationimages.Clear();
			animationkeys.Clear();
			switchtextures.Clear();
			materialregistrations.Clear();
			warps.Clear();
			animator = null;
			animationorder = null;
			emissivetable = EmissiveTable.Empty;
			palette = null;

			//mxd. Dispose models
			foreach(ModelData md in modeldefentries.Values) md.Dispose();
		
			// Dispose containers
			foreach(DataReader c in containers) c.Dispose();
			containers.Clear();
			
			// Trash collections
			decorate = null;
			containers = null;
			textures = null;
			flats = null;
			sprites = null;
			modeldefentries = null; //mxd
			gldefsentries = null; //mxd
			materials = null;
			reverbs = null; //mxd
			glowingflats = null; //mxd
			skyboxes = null; //mxd
			soundsequences = null; //mxd
			terrainnames = null; //mxd
			floorterrains = null;
			scriptresources = null; //mxd
			damagetypes = null; //mxd
			knowncolors = null; //mxd
			cvars = null; //mxd
			texturenames = null;
			flatnames = null;
			imageque = null;
			mapinfo = null; //mxd
		}
		
#endregion
		
#region ================== Suspend / Resume

		// Closes one resource's file so a write can replace it. A suspended reader is never reused, so the next
		// incremental reload rebuilds it on the new file. Returns false when no loaded reader has that file.
		internal bool SuspendReader(string location)
		{
			StopBackgroundLoader();
			DataReader reader = FindLoadedReader(location);
			if(reader == null)
			{
				StartBackgroundLoader();
				return false;
			}
			General.WriteLogLine("Suspended data resource \"" + reader.Location.location + "\"");
			reader.Suspend();
			return true;
		}

		// After a write that failed before its swap: the file is unchanged, so the reader can reopen it
		internal void ResumeReader(string location)
		{
			DataReader reader = FindLoadedReader(location);
			if(reader != null && reader.IsSuspended)
			{
				General.WriteLogLine("Resumed data resource \"" + reader.Location.location + "\"");
				reader.Resume();
			}
			StartBackgroundLoader();
		}

		// True when a loaded resource reads this file
		internal bool IsLoadedResource(string location) { return FindLoadedReader(location) != null; }

		private DataReader FindLoadedReader(string location)
		{
			string full = MaterialEditing.FullPath(location);
			if(full == null || containers == null) return null;
			foreach(DataReader reader in containers)
				if(reader.Location.type != DataLocation.RESOURCE_DIRECTORY && MaterialEditing.SamePath(MaterialEditing.FullPath(reader.Location.location), full)) return reader;
			return null;
		}

		// Every lump name the loaded resources give the engine, except the file named by except
		internal HashSet<string> LoadedLumpNames(string except)
		{
			string skip = MaterialEditing.FullPath(except);
			HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			if(containers == null) return names;
			foreach(DataReader reader in containers)
			{
				if(reader.IsSuspended) continue;
				if(skip != null && reader.Location.type != DataLocation.RESOURCE_DIRECTORY && MaterialEditing.SamePath(MaterialEditing.FullPath(reader.Location.location), skip)) continue;
				names.UnionWith(reader.GetLumpNames());
			}
			return names;
		}

		// This suspends data resources
		internal void Suspend()
		{
			// Stop background loader
			StopBackgroundLoader();
			
			// Go for all containers
			foreach(DataReader d in containers)
			{
				// Suspend
				General.WriteLogLine("Suspended data resource \"" + d.Location.location + "\"");
				d.Suspend();
			}
		}

		// This resumes data resources
		internal void Resume()
		{
			// Go for all containers
			foreach(DataReader d in containers)
			{
				try
				{
					// Resume
					General.WriteLogLine("Resumed data resource \"" + d.Location.location + "\"");
					d.Resume();
				}
				catch(Exception e)
				{
					// Unable to load resource
					General.ErrorLogger.Add(ErrorType.Error, "Unable to load resources from location \"" + d.Location.location + "\". Please make sure the location is accessible and not in use by another program. The resources will now be loaded with this location excluded. You may reload the resources to try again.\n" + e.GetType().Name + " when resuming data reader: " + e.Message + ")");
					General.WriteLogLine(e.StackTrace);
				}
			}
			
			// Start background loading
			StartBackgroundLoader();
		}
		
#endregion

#region ================== Background Loading
		
		// This starts background loading
		private void StartBackgroundLoader(bool measuredrain = false)
		{
			// If a loader is already running, stop it first
			if(backgroundloader != null) StopBackgroundLoader();
			waitingloaders = 0;
			stoploaders = false;
			backgroundloadstart = Stopwatch.GetTimestamp();
			backgrounddrainpending = measuredrain;
			drainparts = measuredrain ? new BackgroundDrainTiming() : null;

			// Start a low priority thread to load images in background
			General.WriteLogLine("Starting background resource loading...");
            int numThreads = Math.Min(Math.Max(Environment.ProcessorCount * 3 / 4, 1), 16); // Use 75% of processors available, minimum one and maximum 16
            backgroundloader = new Thread[numThreads];
            for (int i = 0; i < numThreads; i++)
            {
				backgroundloader[i] = new Thread(BackgroundLoad)
				{
					Name = "Background Loader"
				};
				backgroundloader[i].Start();
            }
		}
		
		// This stops background loading
		private void StopBackgroundLoader()
		{
			General.WriteLogLine("Stopping background resource loading...");
			if(backgroundloader != null)
			{
				EndLoaderThreads();

				// Reset load states on all images in the list
				while(imageque.Count > 0)
				{
					ImageData img = imageque.Dequeue();
					img.ImageState = ImageLoadState.None;
					img.PreviewState = ImageLoadState.None;
				}
				
				// Done
				backgroundloader = null;
				General.MainWindow.UpdateStatus();
			}
		}

		private void EndLoaderThreads()
		{
			// Not Thread.Interrupt: Mono drops one that lands as a loader enters Monitor.Wait, or raises it after the thread returns
			lock(syncobject)
			{
				stoploaders = true;
				Monitor.PulseAll(syncobject);
			}

			// A loader mid-image finishes that image first; a slow one is logged so a hang shows in the log
			foreach(Thread t in backgroundloader)
				while(!t.Join(5000)) General.WriteLogLine("Background loader thread " + t.ManagedThreadId + " is still finishing an image...");
		}

		// The background loader
		private void BackgroundLoad()
		{
			try
			{
				// A short head start for the UI thread's load and mode setup; queued images wait this long to show
				// A monitor wait, not Sleep, so a stop ends it
				long delayend = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 100 / 1000;
				lock(syncobject)
				{
					long left;
					while(!stoploaders && (left = (delayend - Stopwatch.GetTimestamp()) * 1000 / Stopwatch.Frequency) > 0)
						Monitor.Wait(syncobject, (int)left);
				}

				while (true)
				{
					// Get next item
					ImageData image = null;
					BackgroundDrainTiming drain;
					lock(syncobject)
					{
						// Fetch next image to process
						while(imageque.Count == 0 && !stoploaders)
						{
							waitingloaders++;
							try
							{
								// An empty queue can still have images decoding on other threads.
								if(backgrounddrainpending && waitingloaders == backgroundloader.Length)
								{
									backgrounddrainpending = false;
									General.WriteLogLine(StageTimer.FormatLine("Load", "background images drained",
										(Stopwatch.GetTimestamp() - backgroundloadstart) * 1000.0 / Stopwatch.Frequency) + " since loader start");
									drainparts?.Log(backgroundloadstart, lastenqueue, layersources);
								}
								// The layer sources only speed up a burst of composite builds: once every loader is idle they go
								if(waitingloaders == backgroundloader.Length) layersources?.Clear();
								Monitor.Wait(syncobject);
							}
							finally { waitingloaders--; }
						}
						if(stoploaders) return;
						image = imageque.Dequeue();
						drain = backgrounddrainpending ? drainparts : null;
                    }

					try
					{
						long decodestart = drain != null ? Stopwatch.GetTimestamp() : 0;
						image?.BackgroundLoadImage();
						if(drain != null && image != null) drain.Add(image.GetType(), Stopwatch.GetTimestamp() - decodestart);
					}
					catch(ThreadInterruptedException)
					{
						// Interrupted mid-image: unmark it, or QueueLoadImage never loads it again
						if(image.ImageState == ImageLoadState.Loading) image.ImageState = ImageLoadState.None;
						if(image.PreviewState == ImageLoadState.Loading) image.PreviewState = ImageLoadState.None;
						throw;
					}
                }
			}
			catch(ThreadInterruptedException) { }
		}
		
		internal void QueueLoadImage(ImageData img)
		{
			if(img.ImageState == ImageLoadState.None)
			{
				img.ImageState = ImageLoadState.Loading;
                img.PreviewState = ImageLoadState.Loading;
                lock (syncobject)
                {
                    imageque.Enqueue(img);
                    lastenqueue = Stopwatch.GetTimestamp();
                    Monitor.Pulse(syncobject);
                }
			}
		}

        internal void QueueLoadPreview(ImageData img)
        {
            if (img.PreviewState == ImageLoadState.None)
            {
                img.PreviewState = ImageLoadState.Loading;
                lock (syncobject)
                {
                    imageque.Enqueue(img);
                    lastenqueue = Stopwatch.GetTimestamp();
                    Monitor.Pulse(syncobject);
                }
            }
        }

        //mxd. This loads a model
        internal bool ProcessModel(int type) 
		{
			// Loading creates GL objects and needs ImageData's UI-thread finish to have run
			return General.MainWindow.RunOnUIThreadAndWait(() => ProcessModelOnUIThread(type));
		}

		private bool ProcessModelOnUIThread(int type)
		{
			if(modeldefentries[type].LoadState != ModelLoadState.None) return true;

			//create models
			ModelLoader.Load(modeldefentries[type], containers);

			if(modeldefentries[type].Model != null) 
			{
				modeldefentries[type].LoadState = ModelLoadState.Ready;
				return true;
			}

			// A failed model can't be loaded again, so every number sharing it drops it
			ModelData failed = modeldefentries[type];
			foreach(int n in modeldefentries.Where(e => ReferenceEquals(e.Value, failed)).Select(e => e.Key).ToList())
				modeldefentries.Remove(n);
			return false;
		}

#endregion

#region ================== Palette

        // This loads the PLAYPAL palette
        private void LoadPalette()
		{
			// Go for all opened containers
			for(int i = containers.Count - 1; i >= 0; i--)
			{
				// Load palette
				palette = containers[i].LoadPalette();
				if(palette != null) break;
			}

			// Make empty palette when still no palette found
			if(palette == null)
			{
				General.ErrorLogger.Add(ErrorType.Warning, "None of the loaded resources define a color palette. Did you forget to configure an IWAD for this game configuration?");
				palette = new Playpal();
			}
		}

        private void LoadMainColorMap() 
        {
	        // Go for all opened containers
	        for(int i = containers.Count - 1; i >= 0; i--)
	        {
		        // Load palette
		        mainColormap = containers[i].LoadMainColorMap(palette);
		        if(mainColormap != null) break;
	        }

	        // Make empty palette when still no palette found
	        if(mainColormap == null)
	        {
		        General.ErrorLogger.Add(ErrorType.Warning, "None of the loaded resources define a colormap. Did you forget to configure an IWAD for this game configuration?");
		        mainColormap = new ColorMap();
	        }
        }

#endregion

#region ================== Colormaps

		// This loads the colormaps
		private int LoadColormaps(Dictionary<long, ImageData> list)
		{
			int counter = 0;

			// Go for all opened containers
			foreach(DataReader dr in containers)
			{
				// Load colormaps
				ICollection<ImageData> images = dr.LoadColormaps();
				if(images != null)
				{
					// Go for all colormaps
					foreach(ImageData img in images)
					{
						// Add or replace in flats list
						list.Remove(img.LongName);
						list.Add(img.LongName, img);
						counter++;
					}
				}
			}

			// Output info
			return counter;
		}

		// This returns a specific colormap stream
		internal Stream GetColormapData(string pname)
		{
			// Go for all opened containers
			for(int i = containers.Count - 1; i >= 0; i--)
			{
				// This contain provides this flat?
				Stream colormap = containers[i].GetColormapData(pname);
				if(colormap != null) return colormap;
			}

			// No such patch found
			return null;
		}

#endregion

#region ================== Textures

		// This loads the textures
		private int LoadTextures(Dictionary<long, ImageData> list, Dictionary<long, long> nametranslation, Dictionary<string, TexturesParser> cachedparsers)
		{
			PatchNames pnames = new PatchNames();
			int counter = 0;
			TexturesStageTiming parts = TexturesStageTiming.Active;
			long clearstart = parts != null ? parts.Enter(TexturesStageTiming.Part.Registration) : 0;
			ClearLayerDefinitions();
			parts?.Leave(TexturesStageTiming.Part.Registration, clearstart, 0);
			graphicdefinitions = new Dictionary<string, ImageData>(StringComparer.OrdinalIgnoreCase);
			spritedefinitions = new Dictionary<string, ImageData>(StringComparer.OrdinalIgnoreCase);
			layersources = new LayerSourceCache();

			// Go for all opened containers
			foreach(DataReader dr in containers)
			{
				// Load PNAMES info
				// Note that pnames is NOT set to null in the loop
				// because if a container has no pnames, the pnames
				// of the previous (higher) container should be used.
				PatchNames newpnames = dr.LoadPatchNames();
				if(newpnames != null) pnames = newpnames;

				// Load textures
				IEnumerable<ImageData> images = dr.LoadTextures(pnames, cachedparsers);
				RecordAnimationImages(dr.AnimationTextures, dr, images);
				if(dr.GraphicDefinitions != null)
				{
					long registerstart = parts != null ? parts.Enter(TexturesStageTiming.Part.Registration) : 0;
					foreach(ImageData definition in dr.GraphicDefinitions)
					{
						// Later containers and lumps win; a replaced definition is never used again
						var registry = definition.TextureNamespace == TextureNamespace.SPRITE ? spritedefinitions : graphicdefinitions;
						string key = LayerDefinitionKey(((TEXTURESImage)definition).DefinitionName);
						ImageData replaced;
						if(registry.TryGetValue(key, out replaced)) replaced.Dispose();
						registry[key] = definition;
					}
					parts?.Leave(TexturesStageTiming.Part.Registration, registerstart, dr.GraphicDefinitions.Count);
				}
				if(images != null)
				{
					// Go for all textures
					foreach(ImageData img in images)
					{
						// Add or replace in textures list
						list[img.LongName] = img;
						counter++;

						//mxd. Also add as short name when texture name is longer than 8 chars
						// Or remove when a wad image with short name overrides previously added 
						// resource image with long name
						if(img.HasLongName) 
						{
							long longshortname = Lump.MakeLongName(Path.GetFileNameWithoutExtension(img.Name), false);
							nametranslation[longshortname] = img.LongName;
						} 
						else if(img is TextureImage && nametranslation.ContainsKey(img.LongName))
						{
							nametranslation.Remove(img.LongName);
						}
                    }
				}
			}
			
			// Output info
			return counter;
		}
		
		private void ClearLayerDefinitions()
		{
			foreach(var registry in new[] { graphicdefinitions, spritedefinitions })
			{
				if(registry == null) continue;
				foreach(ImageData image in registry.Values) image.Dispose();
				registry.Clear();
			}
			layersources?.Clear();
		}

		private static string LayerDefinitionKey(string name) { return name.Replace('\\', '/'); }

		// A TEXTURES graphic or sprite definition for a composite layer: the preferred kind first, then the other
		internal ImageData GetLayerDefinition(string name, TextureNamespace preferred)
		{
			if(graphicdefinitions == null || string.IsNullOrEmpty(name)) return null;
			string key = LayerDefinitionKey(name);
			ImageData image;
			var first = preferred == TextureNamespace.SPRITE ? spritedefinitions : graphicdefinitions;
			var second = preferred == TextureNamespace.SPRITE ? graphicdefinitions : spritedefinitions;
			if(first.TryGetValue(key, out image) || second.TryGetValue(key, out image)) return image;
			return null;
		}
		
		// This returns a specific patch stream
		internal Stream GetPatchData(string pname, bool longname, ref string patchlocation)
		{
			// Go for all opened containers
			for(int i = containers.Count - 1; i > -1; i--)
			{
				// This contain provides this patch?
				Stream patch = containers[i].GetPatchData(pname, longname, ref patchlocation);
				if(patch != null) return patch;
			}

			// No such patch found
			return null;
		}

		// This returns a specific texture stream
		internal Stream GetTextureData(string pname, bool longname, ref string texturelocation)
		{
			// Go for all opened containers
			for(int i = containers.Count - 1; i >= 0; i--)
			{
				// This container provides this patch?
				Stream patch = containers[i].GetTextureData(pname, longname, ref texturelocation);
				if(patch != null) return patch;
			}

			// No such patch found
			return null;
		}
		
		// This checks if a given texture is known
		public bool GetTextureExists(string name)
		{
			return GetTextureExists(Lump.MakeLongName(name)); //mxd
		}
		
		// This checks if a given texture is known
		public bool GetTextureExists(long longname)
		{
			return textures.ContainsKey(longname) || texturenamesshorttofull.ContainsKey(longname);
		}
		
		// This returns an image by string
		public ImageData GetTextureImage(string name)
		{
			// Get the long name
			long longname = Lump.MakeLongName(name);
			ImageData image = GetTextureImage(longname);
			return image == unknownimage && name.Contains("/") && GldefsMaterial.IsGZDoom(General.Map.Config.MaterialEngineName) ? GetFullMaterialImage(name) ?? unknownimage : image;
		}
		
		// This returns an image by long
		public ImageData GetTextureImage(long longname)
		{
			// Does this texture exist?
			if (textures.ContainsKey(longname))
				return MaterialImageIdentity(textures[longname], longname);
			if (texturenamesshorttofull.ContainsKey(longname)) return MaterialImageIdentity(textures[texturenamesshorttofull[longname]], longname); //mxd
			if (textures.ContainsKey(longname)) return textures[longname];

			// Return null image
			return unknownimage; //mxd
		}

		//mxd. This tries to find and load any image with given name
		internal Bitmap GetTextureBitmap(string name) { return GetTextureBitmap(name, out _); }
		internal Bitmap GetTextureBitmap(string name, out Vector2D scale)
		{
			// Check the textures first...
			ImageData img = GetTextureImage(name);
			if(img is UnknownImage && !General.Map.Config.MixTexturesFlats)
				img = GetFlatImage(name);

			if(!(img is UnknownImage))
			{
				img.LoadImageNow();
				if(!img.LoadFailed)
				{
					// HiResImage will not give us it's actual scale
					Bitmap texture = img.GetSkyboxBitmap();
                    lock (texture)
                    {
                        scale = new Vector2D((float)img.Width / texture.Width, (float)img.Height / texture.Height);
                    }
					return texture;
				}
			}
			
			// Try to find any image...
			scale = new Vector2D(1.0f, 1.0f);
			for(int i = containers.Count - 1; i >= 0; i--)
			{
				// This container has a lump with given name?
				if (containers[i] is PK3StructuredReader reader)
				{
					string foundname = reader.FindFirstFile(name, true);
					if(string.IsNullOrEmpty(foundname)) continue;
					name = foundname;
				}
				else if(!(containers[i] is WADReader))
				{
					throw new NotImplementedException("Unsupported container type!");
				}

				if(!containers[i].FileExists(name)) continue;
				MemoryStream mem = containers[i].LoadFile(name);
				if(mem == null) continue;

				// Is it an image?
				Bitmap bitmap = ImageDataFormat.TryLoadImage(mem, ImageDataFormat.DOOMPICTURE, General.Map.Data.Palette);
				if(bitmap != null) return bitmap;
			}

			// No such image found
			return null;
		}

		//mxd
		public string GetFullTextureName(string name)
		{
			if(string.IsNullOrEmpty(name)) return name;
			if(Path.GetFileNameWithoutExtension(name) == name && name.Length > CLASIC_IMAGE_NAME_LENGTH) 
				name = name.Substring(0, CLASIC_IMAGE_NAME_LENGTH);
			long hash = MurmurHash2.Hash(name.Trim().ToUpperInvariant());

			if(textures.ContainsKey(hash) && (textures[hash] is TEXTURESImage || textures[hash] is HiResImage))
				return textures[hash].Name; //TEXTURES and HiRes textures should still override regular ones...
			if(texturenamesshorttofull.ContainsKey(hash)) return textures[texturenamesshorttofull[hash]].Name;
			if(textures.ContainsKey(hash)) return textures[hash].Name;
			return name;
		}

		//mxd
		internal long GetFullLongTextureName(long hash)
		{
			if(textures.ContainsKey(hash) && (textures[hash] is TEXTURESImage || textures[hash] is HiResImage))
				return hash; //TEXTURES and HiRes textures should still override regular ones...
			return (General.Map.Config.UseLongTextureNames && texturenamesshorttofull.ContainsKey(hash) ? texturenamesshorttofull[hash] : hash);
		}

		//mxd
		private void LoadInternalTextures()
		{
			missingtexture3d = LoadInternalTexture("MissingTexture3D.png");
			unknowntexture3d = LoadInternalTexture("UnknownTexture3D.png");
			thingtexture = LoadInternalTexture("ThingTexture2D.png");
			hourglass3d = LoadInternalTexture("Hourglass3D.png");
			crosshair = LoadInternalTexture("Crosshair.png");
			crosshairbusy = LoadInternalTexture("CrosshairBusy.png");

			thingtexture.UseColorCorrection = false;
		}

		//mxd
		private static ImageData LoadInternalTexture(string name)
		{
			ImageData result;
			string path = Path.Combine(General.TexturesPath, name);
			if(File.Exists(path))
			{
				result = new FileImage(name, path) { AllowUnload = false };
                result.LoadImageNow();
            }
            else
			{
				General.ErrorLogger.Add(ErrorType.Warning, "Unable to load editor texture \"" + name + "\". Using built-in one instead.");
				result = new ResourceImage("CodeImp.DoomBuilder.Resources." + name);
			}

			return result;
		}
		
#endregion

#region ================== Flats

		// This loads the flats
		private int LoadFlats(Dictionary<long, ImageData> list, Dictionary<long, long> nametranslation, Dictionary<string, TexturesParser> cachedparsers)
		{
			int counter = 0;
			
			// Go for all opened containers
			foreach(DataReader dr in containers)
			{
				// Load flats
				IEnumerable<ImageData> images = dr.LoadFlats(cachedparsers);
				RecordAnimationImages(dr.AnimationFlats, dr, images);
				if(images != null)
				{
					// Go for all flats
					foreach(ImageData img in images)
					{
						// Add or replace in flats list
						list[img.LongName] = img; //mxd
						counter++;

						//mxd. Also add as short name when texture name is longer than 8 chars
						// Or remove when a wad image with short name overrides previously added 
						// resource image with long name
						if(img.HasLongName)
						{
							long longshortname = Lump.MakeLongName(Path.GetFileNameWithoutExtension(img.Name), false);
							nametranslation[longshortname] = img.LongName;
						} 
						else if(img is FlatImage && nametranslation.ContainsKey(img.LongName)) 
						{
							nametranslation.Remove(img.LongName);
						}
                    }
				}
			}

			// Output info
			return counter;
		}

		// This returns a specific flat stream
		internal Stream GetFlatData(string pname, bool longname, ref string flatlocation)
		{
			// Go for all opened containers
			for(int i = containers.Count - 1; i >= 0; i--)
			{
				// This contain provides this flat?
				Stream flat = containers[i].GetFlatData(pname, longname, ref flatlocation);
				if(flat != null) return flat;
			}

			// No such patch found
			return null;
		}

		// This checks if a flat is known
		public bool GetFlatExists(string name)
		{
			return GetFlatExists(Lump.MakeLongName(name)); //mxd
		}

        // This checks if a flat is known
        public bool GetFlatExists(long longname)
        {
            if (flats.ContainsKey(longname))
                return true;

            return flatnamesshorttofull.ContainsKey(longname);
        }
		
		// This returns an image by string
		public ImageData GetFlatImage(string name)
		{
			// Get the long name
			long longname = Lump.MakeLongName(name);
			ImageData image = GetFlatImage(longname);
			return image == unknownimage && name.Contains("/") && GldefsMaterial.IsGZDoom(General.Map.Config.MaterialEngineName) ? GetFullMaterialImage(name) ?? unknownimage : image;
		}

		// This returns an image by long
		public ImageData GetFlatImage(long longname)
		{
			// Does this flat exist?
			if (flats.ContainsKey(longname) && (flats[longname] is TEXTURESImage || flats[longname] is HiResImage))
				return flats[longname]; //TEXTURES and HiRes flats should still override regular ones...
			if (flatnamesshorttofull.ContainsKey(longname))
				return MaterialImageIdentity(flats[flatnamesshorttofull[longname]], longname); //mxd
			if (flats.ContainsKey(longname))
				return MaterialImageIdentity(flats[longname], longname);

			// Return null image
			return unknownimage; //mxd
		}

		// This returns an image by long and doesn't check if it exists
		/*public ImageData GetFlatImageKnown(long longname)
		{
			// Return flat
			return flatnamesshorttofull.ContainsKey(longname) ? flats[flatnamesshorttofull[longname]] : flats[longname]; //mxd
		}*/

		//mxd. Gets full flat name by short flat name
		public string GetFullFlatName(string name)
		{
			if(Path.GetFileNameWithoutExtension(name) == name && name.Length > CLASIC_IMAGE_NAME_LENGTH)
				name = name.Substring(0, CLASIC_IMAGE_NAME_LENGTH);
			long hash = MurmurHash2.Hash(name.ToUpperInvariant());

			if(flats.ContainsKey(hash) && (flats[hash] is TEXTURESImage || flats[hash] is HiResImage))
				return flats[hash].Name; //TEXTURES and HiRes flats should still override regular ones...
			if(flatnamesshorttofull.ContainsKey(hash)) return flats[flatnamesshorttofull[hash]].Name;
			if(flats.ContainsKey(hash)) return flats[hash].Name;
			return name;
		}

		//mxd
		internal long GetFullLongFlatName(long hash)
		{
			if(flats.ContainsKey(hash) && (flats[hash] is TEXTURESImage || flats[hash] is HiResImage))
				return hash; //TEXTURES and HiRes flats should still override regular ones...
			return (General.Map.Config.UseLongTextureNames && flatnamesshorttofull.ContainsKey(hash) ? flatnamesshorttofull[hash] : hash);
		}

		//mxd
		internal long GetShortLongFlatName(long hash)
		{
			return (flatnamesfulltoshort.ContainsKey(hash) ? flatnamesfulltoshort[hash] : hash);
		}
		
#endregion

#region ================== mxd. HiRes textures

		// This loads the textures
		private int LoadHiResTextures()
		{
			int counter = 0;

			// Go for all opened containers
			foreach(DataReader dr in containers)
			{
				//mxd. Load HiRes texures
				IEnumerable<HiResImage> hiresimages = dr.LoadHiResTextures();
				if(hiresimages != null)
				{
					// Go for all textures
					foreach(HiResImage img in hiresimages)
					{
						// Replace when HiRes image name exactly matches a regular texture name, 
						// or when regular texture filename is 8 or less chars long
						//bool replaced = false;
						
						// Replace texture?
						ImageData oldtexture = null;
						HiResImage texturereplacer = null;
						long hash = GetFullLongTextureName(img.LongName);
						if(textures.ContainsKey(hash) && (hash == img.LongName || Path.GetFileNameWithoutExtension(textures[hash].Name).Length <= CLASIC_IMAGE_NAME_LENGTH))
						{
							oldtexture = textures[hash];
							texturereplacer = new HiResImage(img);
							texturereplacer.ApplySettings(oldtexture);
							ReplaceAnimationImage(oldtexture, texturereplacer);
							textures[img.LongName] = texturereplacer;
                            //replaced = true;

                            counter++;
						}

						// Replace flat?
						hash = GetFullLongFlatName(img.LongName);
						if(flats.ContainsKey(hash) && (hash == img.LongName || Path.GetFileNameWithoutExtension(flats[hash].Name).Length <= CLASIC_IMAGE_NAME_LENGTH))
						{
							// Mixed wall/flat references must keep one image-keyed material identity.
							HiResImage replacer = texturereplacer;
							if(!ReferenceEquals(flats[hash], oldtexture))
							{
								replacer = new HiResImage(img);
								replacer.ApplySettings(flats[hash]);
								ReplaceAnimationImage(flats[hash], replacer);
							}
							flats[img.LongName] = replacer;
                            //replaced = true;

                            counter++;
						}

						// Replace sprite?
						if(sprites.ContainsKey(img.LongName))
						{
							HiResImage replacer = new HiResImage(img);
							replacer.ApplySettings(sprites[img.LongName]);
							sprites[img.LongName] = replacer;
                            //replaced = true;

                            counter++;
						}

						// We don't load any graphics and most of the sprites, so this can result in a ton of false warnings...
						/*if(!replaced)
						{
							General.ErrorLogger.Add(ErrorType.Warning, "HiRes texture \"" + Path.Combine(dr.Location.GetDisplayName(), img.FilePathName.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar)) + "\" does not override any existing texture or flat.");
							dr.TextureSet.AddTexture(img);

							// Add to textures and flats
							textures[img.LongName] = img;
							flats[img.LongName] = img;

							// Add to preview manager
							previews.AddImage(img);
						}

						counter++;*/
					}
				}
			}

			// Output info
			return counter;
		}

		//mxd. This returns a specific HiRes texture stream
		internal Stream GetHiResTextureData(string name, ref string hireslocation)
		{
			// Go for all opened containers
			for(int i = containers.Count - 1; i >= 0; i--)
			{
				// This container provides this texture?
				Stream data = containers[i].GetHiResTextureData(name, ref hireslocation);
				if(data != null) return data;
			}

			// No such patch texture
			return null;
		}

#endregion

#region ================== Sprites

		// This loads the hard defined sprites (not all the lumps, we do that on a need-to-know basis, see LoadThingSprites)
		private int LoadSprites(Dictionary<string, TexturesParser> cachedparsers)
		{
			int counter = 0;
			
			// Load all defined sprites. Note that we do not use all sprites,
			// so we don't add them for previews just yet.
			foreach(DataReader dr in containers)
			{
				// Load sprites
				IEnumerable<ImageData> images = dr.LoadSprites(cachedparsers);
				if(images != null)
				{
					// Add or replace in sprites list
					foreach(ImageData img in images)
					{
						sprites[img.LongName] = img;
						counter++;
					}
				}
			}
			
			// Output info
			return counter;
		}
		
		// [ZZ] A newer container's sprite frame shadows that base+frame in older ones (per frame, approximating the engine's per-rotation fill).
		// Known gaps: older rotations the newer frame lacks are dropped, and a kept mirror name (PLAYA2G8) can still serve a shadowed frame.
		internal static HashSet<string> MergeSpriteNames(IList<IEnumerable<string>> containers)
		{
			HashSet<string> spritenames = new HashSet<string>(StringComparer.Ordinal);
			HashSet<string> claimedframes = new HashSet<string>(StringComparer.Ordinal);
			for(int i = containers.Count - 1; i >= 0; i--)
			{
				if(containers[i] == null) continue;
				List<string> names = containers[i].ToList();

				// Keep a name while any of its frames is still unclaimed by a newer container
				foreach(string name in names)
				{
					if(name.Length != 6 && name.Length != 8)
						spritenames.Add(name);
					else if(!claimedframes.Contains(name.Substring(0, 5)) || (name.Length == 8 && !claimedframes.Contains(name.Substring(0, 4) + name[6])))
						spritenames.Add(name);
				}

				// Claim after the pass, so a container never shadows its own rotations
				foreach(string name in names)
				{
					if(name.Length != 6 && name.Length != 8) continue;
					claimedframes.Add(name.Substring(0, 5));
					if(name.Length == 8) claimedframes.Add(name.Substring(0, 4) + name[6]);
				}
			}

			return spritenames;
		}

		// This loads the sprites that we really need for things
		private int LoadThingSprites(StageTimer timing)
		{
			//mxd. Get all sprite names
			List<IEnumerable<string>> containernames = new List<IEnumerable<string>>(containers.Count);
			foreach(DataReader dr in containers) containernames.Add(dr.GetSpriteNames());
			HashSet<string> spritenames = MergeSpriteNames(containernames);

			//mxd. Add sprites from sprites collection (because GetSpriteNames() doesn't return TEXTURES sprites)
			foreach(ImageData data in sprites.Values)
				if(WADReader.IsValidSpriteName(data.Name))
					spritenames.Add(data.Name);
			timing.Mark("sprite names");

			//mxd. Get names of all voxel models, which can be used "as is" (these do not require corresponding sprite to work)
			HashSet<string> voxelnames = new HashSet<string>(StringComparer.Ordinal);
			foreach(DataReader dr in containers)
			{
				IEnumerable<string> result = dr.GetVoxelNames();
				if(result != null) voxelnames.UnionWith(result);
			}
			timing.Mark("voxel names");

			Stopwatch framesetup = new Stopwatch();
			Stopwatch framelookup = new Stopwatch();
			int thingtypecount = 0;
			int framecount = 0;
			int misses = 0;
			HashSet<string> distinctmisses = new HashSet<string>(StringComparer.Ordinal);
			framesetup.Start();
			SpriteNameIndex spriteindex = new SpriteNameIndex(spritenames);
			framesetup.Stop();

			// Go for all things
			foreach(ThingTypeInfo ti in General.Map.Data.ThingTypes)
			{
				thingtypecount++;

				// Valid sprite name?
				if(ti.Sprite.Length == 0 || ti.Sprite.Length > CLASIC_IMAGE_NAME_LENGTH) continue; //mxd

				//mxd. Find all sprite angles
				framesetup.Start();
				bool isvoxel = ti.SetupSpriteFrame(spriteindex, voxelnames);
				framesetup.Stop();
				framelookup.Start();

				//mxd. Create voxel sprite?
				if(isvoxel)
				{
					if(!sprites.ContainsKey(Lump.MakeLongName(ti.Sprite)))
					{
						// Make new voxel image
						VoxelImage image = new VoxelImage(ti.Sprite, ti.Sprite);

						// Add to collection
						sprites.Add(image.LongName, image);
                    }
				}
				else
				{
					//mxd. Load all sprites
					foreach(SpriteFrameInfo info in ti.SpriteFrame)
					{
						ImageData image = null;
						framecount++;

						// Sprite not in our collection yet?
						if(!sprites.ContainsKey(info.SpriteLongName))
						{
							//mxd. Go for all opened containers
							bool spritefound = false;
							if(!string.IsNullOrEmpty(info.Sprite))
							{
								for(int i = containers.Count - 1; i >= 0; i--)
								{
									// This container provides this sprite?
									if(containers[i].GetSpriteExists(info.Sprite))
									{
										spritefound = true;
										break;
									}
								}
							}

							if(spritefound)
							{
								// Make new sprite image
								image = new SpriteImage(info.Sprite);

								// Add to collection
								sprites.Add(info.SpriteLongName, image);
							}
							else
							{
								misses++;
								distinctmisses.Add(info.Sprite ?? string.Empty);
                                if (!ti.Optional)
								    General.ErrorLogger.Add(ErrorType.Error, "Unable to find sprite lump \"" + info.Sprite + "\" used by actor \"" + ti.Title + "\":" + ti.Index + ". Forgot to include required resources?");
							}
						}
						else
						{
							image = sprites[info.SpriteLongName];
						}
                    }
				}
				framelookup.Stop();
			}

			General.WriteLogLine(StageTimer.FormatLine("Thing", "frame setup", framesetup.Elapsed.TotalMilliseconds));
			General.WriteLogLine(StageTimer.FormatLine("Thing", "frame lookup", framelookup.Elapsed.TotalMilliseconds));
			General.WriteLogLine("Thing timing: counts thingtypes=" + thingtypecount + " spritenames=" + spritenames.Count +
				" voxelnames=" + voxelnames.Count + " frames=" + framecount + " misses=" + misses + " distinctmisses=" + distinctmisses.Count);

			// Output info
			return sprites.Count;
		}
		
		// This returns a specific sprite stream
		internal Stream GetSpriteData(string pname, ref string spritelocation)
		{
			if(!string.IsNullOrEmpty(pname))
			{
				// Go for all opened containers
				for(int i = containers.Count - 1; i >= 0; i--)
				{
					// This container provides this sprite?
					Stream spritedata = containers[i].GetSpriteData(pname, ref spritelocation);
					if(spritedata != null)
                        return spritedata;
				}
			}
			
			// No such sprite found
			return null;
		}

		// This tests if a given sprite can be found
		internal bool GetSpriteExists(string pname)
		{
			if(!string.IsNullOrEmpty(pname))
			{
				long longname = Lump.MakeLongName(pname);
				if(sprites.ContainsKey(longname)) return true;
				
				// Go for all opened containers
				for(int i = containers.Count - 1; i >= 0; i--)
				{
					// This contain provides this sprite?
					if(containers[i].GetSpriteExists(pname)) return true;
				}
			}
			
			// No such sprite found
			return false;
		}
		
		// This loads the internal sprites
		private void LoadInternalSprites()
		{
			// Add sprite icon files from directory
			string name;
			string[] files = Directory.GetFiles(General.SpritesPath, "*.png", SearchOption.TopDirectoryOnly);
			internalspriteslookup = new Dictionary<string, long>(files.Length + 2); //mxd
			foreach(string spritefile in files)
			{
				ImageData img = new FileImage(Path.GetFileNameWithoutExtension(spritefile).ToLowerInvariant(), spritefile);
				img.LoadImageNow(false);
				img.AllowUnload = false;
				name = INTERNAL_PREFIX + img.Name;
				long hash = Lump.MakeLongName(name, true); //mxd
				sprites[hash] = img; //mxd
				internalspriteslookup[name] = hash; //mxd
			}
			
			// Add some internal resources.
			// mxd. Doesn't seem to be used anywhere
			/*name = INTERNAL_PREFIX + "nothing";
			if(!internalspriteslookup.ContainsKey(name))
			{
				ImageData img = new ResourceImage("CodeImp.DoomBuilder.Resources.Nothing.png");
				img.AllowUnload = false;
				long hash = Lump.MakeLongName(name, true); //mxd
				sprites[hash] = img; //mxd
				internalspriteslookup[name] = hash; //mxd
			}*/

			name = INTERNAL_PREFIX + "unknownthing";
			UNKNOWN_THING = Lump.MakeLongName(name, true);
			if(!internalspriteslookup.ContainsKey(name))
			{
				ImageData img = new ResourceImage("CodeImp.DoomBuilder.Resources.UnknownThing.png")
				{
					AllowUnload = false
				};
				sprites[UNKNOWN_THING] = img; //mxd
				internalspriteslookup[name] = UNKNOWN_THING; //mxd
			}

			//mxd
			name = INTERNAL_PREFIX + "missingthing";
			MISSING_THING = Lump.MakeLongName(name, true);
			if(!internalspriteslookup.ContainsKey(name)) 
			{
				ImageData img = new ResourceImage("CodeImp.DoomBuilder.Resources.MissingThing.png")
				{
					AllowUnload = false
				};
				sprites[MISSING_THING] = img; //mxd
				internalspriteslookup[name] = MISSING_THING; //mxd
			}
		}
		
		// This returns an image by name
		public ImageData GetSpriteImage(string name)
		{
			// Is this referring to an internal sprite image?
			if((name.Length > INTERNAL_PREFIX.Length) && name.ToLowerInvariant().StartsWith(INTERNAL_PREFIX))
			{
				// Get the internal sprite
				string internalname = name.ToLowerInvariant();
				if(internalspriteslookup.ContainsKey(internalname)) //mxd
					return sprites[internalspriteslookup[internalname]];

				ImageData img = sprites[UNKNOWN_THING]; //mxd
                if (img != null)
                {
                    img.UsedInMap = true;
                }
                return img;
			}
			else
			{
				// Get the long name
				long longname = Lump.MakeLongName(name);

				// Sprite already loaded?
				if(sprites.ContainsKey(longname))
				{
					// Return exiting sprite
					ImageData img = sprites[longname];
                    if (img != null)
                    {
                        img.UsedInMap = true;
                    }
                    return img;
                }
                else
				{
					//mxd. Go for all opened containers
					bool spritefound = false;
					if(!string.IsNullOrEmpty(name))
					{
						for(int i = containers.Count - 1; i >= 0; i--)
						{
							// This contain provides this sprite?
							if(containers[i].GetSpriteExists(name))
							{
								spritefound = true;
								break;
							}
						}
					}
					
					// Found anything?
					if(spritefound)
					{
						// Make new sprite image
						SpriteImage image = new SpriteImage(name);

						// Add to collection
						sprites.Add(longname, image);

                        // Return result
                        if (image != null)
                        {
                            image.UsedInMap = true;
                        }
                        return image;
					}
					else //mxd
					{
						ImageData img = string.IsNullOrEmpty(name) ? sprites[UNKNOWN_THING] : sprites[MISSING_THING];
						
						// Add to collection
						sprites.Add(longname, img);

                        // Return image
                        if (img != null)
                        {
                            img.UsedInMap = true;
                        }
                        return img; 
					}
				}
			}
		}

		//mxd. Returns all sprite names, which start with given string
		internal IEnumerable<string> GetSpriteNames()
		{
			HashSet<string> result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			foreach(DataReader reader in containers)
				result.UnionWith(reader.GetSpriteNames());

			return result;
		}
		
#endregion

#region ================== mxd. Voxels

		// This returns a specific voxel stream
		internal Stream GetVoxelData(string pname, ref string voxellocation)
		{
			if(!string.IsNullOrEmpty(pname))
			{
				// Go for all opened containers
				for(int i = containers.Count - 1; i >= 0; i--)
				{
					// This container provides this sprite?
					Stream spritedata = containers[i].GetVoxelData(pname, ref voxellocation);
					if(spritedata != null) return spritedata;
				}
			}

			// No such voxel found
			return null;
		}

#endregion

#region ================== Things
		
        private void LoadZScriptThings()
        {
            // Create new parser
            zscript = new ZScriptParser { OnInclude = LoadZScriptFromLocation, UnresolvedClassSink = enginefold.OnUnresolvedClass };

            // Only load these when the game configuration supports the use of decorate
            if (!string.IsNullOrEmpty(General.Map.Config.DecorateGames))
            {
                // Go for all opened containers
                foreach (DataReader dr in containers)
                {
					// Load Decorate info cumulatively (the last Decorate is added to the previous)
					// I'm not sure if this is the right thing to do though.
					Stopwatch t = new Stopwatch();
					t.Start();

					currentreader = dr;
                    foreach (TextResourceData data in dr.GetZScriptData("ZSCRIPT", false))
                    {
                        // Parse the data
                        data.Stream.Seek(0, SeekOrigin.Begin);
                        zscript.Parse(data, true);

                        //mxd. DECORATE lumps are interdepandable. Can't carry on...
                        if (zscript.HasError)
                        {
                            zscript.LogError();
                            break;
                        }
					}

					DebugConsole.WriteLine(string.Format("Loading ZScript lumps from {0} took {1}ms", dr.Location.location, t.ElapsedMilliseconds));
                }

				Stopwatch t2 = new Stopwatch();
				t2.Start();
                zscript.Finalize();
				DebugConsole.WriteLine(string.Format("Finalizing ZScript lumps took {0}ms", t2.ElapsedMilliseconds));
				if (zscript.HasError)
                    zscript.LogError();

                //mxd. Add to text resources collection
                scriptresources[zscript.ScriptType] = new HashSet<ScriptResource>(zscript.ScriptResources.Values);
                currentreader = null;
            }

            if (zscript.HasError)
                zscript.ClearActors();
        }

		// This loads the things from Decorate
		private void LoadDecorateThings()
		{
			// Create new parser
			decorate = new DecorateParser(zscript.AllActorsByClass) { OnInclude = LoadDecorateFromLocation, UnresolvedClassSink = enginefold.OnUnresolvedClass };

			// Only load these when the game configuration supports the use of decorate
			if(!string.IsNullOrEmpty(General.Map.Config.DecorateGames))
			{
				// Go for all opened containers
				foreach(DataReader dr in containers)
				{
					// Load Decorate info cumulatively (the last Decorate is added to the previous)
					// I'm not sure if this is the right thing to do though.
					currentreader = dr;
					foreach(TextResourceData data in dr.GetDecorateData("DECORATE", false))
					{
						// Parse the data
						data.Stream.Seek(0, SeekOrigin.Begin);
						decorate.Parse(data, true);

						//mxd. DECORATE lumps are interdepandable. Can't carry on...
						if (decorate.HasError)
						{
							decorate.LogError();
							break;
						}
					}
				}

				//mxd. Add to text resources collection
				scriptresources[decorate.ScriptType] = new HashSet<ScriptResource>(decorate.ScriptResources.Values);
				currentreader = null;
			}

            if (decorate.HasError)
                decorate.ClearActors();
		}

		// The config's requiredarchives no loaded resource provides: every class must be a parsed actor, every lump a file
		private List<RequiredArchive> CheckEngineArchives()
		{
			// A parse error clears the actors, which would make every archive look missing
			if(string.IsNullOrEmpty(General.Map.Config.DecorateGames) || zscript.HasError || decorate.HasError) return new List<RequiredArchive>();

			return EngineArchiveFold.FindMissing(General.Map.Config.RequiredArchives,
				name => decorate.GetArchivedActorByName(name) != null,
				lump => containers.Any(c => c.FileExists(lump)));
		}

		// Read once per DataManager, and only when an engine archive is missing
		private EngineNames GetEngineNames()
		{
			if(enginenames == null)
			{
				enginenames = EngineNames.Load(Path.Combine(General.ConfigsPath, "Includes", "Engine_names.cfg"), out string error);
				if(enginenames == null)
				{
					General.ErrorLogger.Add(ErrorType.Warning, error);
					enginenames = new EngineNames(new string[0], new string[0]);
				}
			}

			return enginenames;
		}

		/// <summary>
		/// Loads Dehacked things
		/// </summary>
		private void LoadDehackedThings()
		{
			// Create new parser
			dehacked = new DehackedParser();

			HashSet<string> availablesprites = new HashSet<string>();

			foreach(DataReader dr in containers)
			{
				availablesprites.UnionWith(dr.GetSpriteNames());
			}

			foreach(DataReader dr in containers)
			{
				List<TextResourceData> dehackedstreams = new List<TextResourceData>(dr.GetDehackedData());

				foreach(TextResourceData trd in dehackedstreams)
				{
					trd.Stream.Seek(0, SeekOrigin.Begin);
					dehacked.Parse(trd, General.Map.Config.DehackedData, availablesprites);
				}
			}
		}

        // [ZZ] this retrieves ZDoom actor structure by class name.
        public ActorStructure GetZDoomActor(string classname)
        {
            classname = classname.ToLowerInvariant();
			if (!zdoomclasses.TryGetValue(classname, out ActorStructure outv))
				return null;
			return outv;
        }

        // [ZZ] this merges in the parsed actor lists from zscript+decorate using the original DECORATE merging code
        private int ApplyZDoomThings(Dictionary<int, string> spawnnumsoverride, Dictionary<int, string> doomednumsoverride, StageTimer timing)
        {
            int counter = 0;

            /////////////// ====================== DAMAGETYPES
            //mxd. Create DamageTypes list
            // Combine damage types from config and decorate
            HashSet<string> dtset = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            dtset.UnionWith(General.Map.Config.DamageTypes);
            if (!decorate.HasError) dtset.UnionWith(decorate.DamageTypes);

            // Sort values
            List<string> dtypes = new List<string>(dtset);
            dtypes.Sort();

            // Apply to collection
            damagetypes = new string[dtypes.Count];
            dtypes.CopyTo(damagetypes);
            /////////////// ====================== /DAMAGETYPES

            // Step 0. Create ThingTypeInfo by classname collection...
            Dictionary<string, ThingTypeInfo> thingtypesbyclass = new Dictionary<string, ThingTypeInfo>(thingtypes.Count, StringComparer.OrdinalIgnoreCase);
            foreach (ThingTypeInfo info in thingtypes.Values)
                if (!string.IsNullOrEmpty(info.ClassName) && (!info.DehackedMoved || !thingtypesbyclass.ContainsKey(info.ClassName))) thingtypesbyclass[info.ClassName] = info;

            // [ZZ] create combined array of actors to process.
            IEnumerable<ActorStructure> mergedActors = zscript.Actors.Union(decorate.Actors);
            IEnumerable<ActorStructure> mergedAllActors = zscript.AllActors.Union(decorate.AllActors);
            Dictionary<string, ActorStructure> mergedActorsByClass = decorate.ActorsByClass.Concat(zscript.ActorsByClass.Where(x => !decorate.ActorsByClass.ContainsKey(x.Key))).ToDictionary(k => k.Key, v => v.Value);
            Dictionary<string, ActorStructure> mergedAllActorsByClass = decorate.AllActorsByClass.Concat(zscript.AllActorsByClass.Where(x => !decorate.AllActorsByClass.ContainsKey(x.Key))).ToDictionary(k => k.Key, v => v.Value);
            zdoomclasses = mergedAllActorsByClass;
			timing.Mark("actor merge");

			replacedthingtypes.Clear();
			// Dictionary of replaced actors that have to be recategorized
			Dictionary<int, ActorStructure> recategorizeactors = new Dictionary<int, ActorStructure>();

            // Step 1. Go for all actors in the decorate to make things or update things
            foreach (ActorStructure actor in mergedActors)
            {
                //mxd. Apply "replaces" DECORATE override...
                if (!string.IsNullOrEmpty(actor.ReplacesClass) && thingtypesbyclass.ContainsKey(actor.ReplacesClass))
                {
					// Update info
					thingtypesbyclass[actor.ReplacesClass].ModifyByDecorateActor(actor);
					replacedthingtypes.Add(thingtypesbyclass[actor.ReplacesClass].Index);

					// A replaced actor might have to go to another category. Only store the last one in case the same actor is replaced multiple times
					if (actor.HasPropertyWithValue("$category"))
						recategorizeactors[thingtypesbyclass[actor.ReplacesClass].Index] = actor;
					else
						recategorizeactors.Remove(thingtypesbyclass[actor.ReplacesClass].Index);

					// Count
					counter++;
                }

                // Check if we want to add this actor
                if (actor.DoomEdNum > 0)
                {
                    // Check if we can find this thing in our existing collection
                    if (thingtypes.ContainsKey(actor.DoomEdNum))
                    {
                        // Update the thing, unless a DEHACKED patch moved another class onto its number
                        ThingTypeInfo existing = thingtypes[actor.DoomEdNum];
                        if (!existing.DehackedMoved || string.Equals(existing.ClassName, actor.ClassName, StringComparison.OrdinalIgnoreCase))
                            existing.ModifyByDecorateActor(actor);
                    }
                    else
                    {
                        // Find the category to put the actor in
                        ThingCategory cat = GetThingCategory(null, thingcategories, GetCategoryInfo(actor)); //mxd

                        // Add new thing
                        ThingTypeInfo t;

						// If the thing inherits from another actor use the base actor's thing type info, otherwise create a new one
						// This makes sure that inherited actors get all properties like the icon color
						if (!string.IsNullOrEmpty(actor.InheritsClass) && thingtypesbyclass.ContainsKey(actor.InheritsClass))
							t = new ThingTypeInfo(cat, actor, thingtypesbyclass[actor.InheritsClass]);
						else
							t = new ThingTypeInfo(cat, actor);

						cat.AddThing(t);
                        thingtypes.Add(t.Index, t);
                    }

                    // Count
                    counter++;
                }
            }

			// Step 1.1. Recategorize actors that replace other actors
			foreach(KeyValuePair<int, ActorStructure> kvp in recategorizeactors)
			{
				int i = kvp.Key;
				ActorStructure actor = kvp.Value;

				// Remove the thing from its old thing category
				thingtypes[i].Category.RemoveThing(thingtypes[i]);

				// Get the new thing category
				ThingCategory tc = GetThingCategory(null, thingcategories, GetCategoryInfo(actor));

				// Remove the existing ThingTypeInfo and create a new one (with the new DoomEdNum)
				ThingTypeInfo replaced = thingtypesbyclass[actor.ReplacesClass];
				thingtypes.Remove(replaced.Index);
				thingtypes[i] = new ThingTypeInfo(i, replaced);
				if(replaced.DehackedMoved) thingtypes[i].SetDehackedClass(thingtypes[i].ClassName, true);

				// Re-add the ThingTypeInfo to the ThingCategory
				tc.AddThing(thingtypes[i]);
			}
			timing.Mark("actor apply");

            //mxd. Step 2. Apply DoomEdNum MAPINFO overrides, remove actors disabled in MAPINFO
            if (doomednumsoverride.Count > 0)
            {
                List<int> toremove = new List<int>();
                foreach (KeyValuePair<int, string> group in doomednumsoverride)
                {
                    // A DEHACKED move wins over MAPINFO, as the engines' class numbers do
                    if (thingtypes.ContainsKey(group.Key) && thingtypes[group.Key].DehackedMoved)
                        continue;

                    // Remove thing from the list?
                    if (group.Value == "none")
                    {
                        toremove.Add(group.Key);
                        continue;
                    }

                    // Skip if already added.
                    if (thingtypes.ContainsKey(group.Key) && thingtypes[group.Key].ClassName.ToLowerInvariant() == group.Value)
                    {
                        continue;
                    }

                    // Try to find the actor...
                    ActorStructure actor = null;

                    //... in ActorsByClass
                    if (mergedActorsByClass.ContainsKey(group.Value))
                    {
                        actor = mergedActorsByClass[group.Value];
                    }
                    // Try finding in ArchivedActors
                    else if (mergedAllActorsByClass.ContainsKey(group.Value))
                    {
                        actor = mergedAllActorsByClass[group.Value];
                    }

                    if (actor != null)
                    {
                        // Find the category to put the actor in
                        ThingCategory cat = GetThingCategory(null, thingcategories, GetCategoryInfo(actor)); //mxd

                        // Add a new ThingTypeInfo, replacing already existing one if necessary
                        ThingTypeInfo info = new ThingTypeInfo(cat, actor, group.Key);
                        thingtypes[group.Key] = info;
                        cat.AddThing(info);
                    }
                    // Check thingtypes...
                    else if (thingtypesbyclass.ContainsKey(group.Value))
                    {
                        ThingTypeInfo t = new ThingTypeInfo(group.Key, thingtypesbyclass[group.Value]);

                        // Add new thing, replacing already existing one if necessary
                        t.Category.AddThing(t);
                        thingtypes[group.Key] = t;
                    }
                    // Loudly give up...
                    else
                    {
                        General.ErrorLogger.Add(ErrorType.Warning, "Failed to apply MAPINFO DoomEdNum override \"" + group.Key + " = " + group.Value + "\": failed to find corresponding actor class...");
                    }
                }

                // Remove items
                foreach (int id in toremove)
                {
                    if (thingtypes.ContainsKey(id))
                    {
                        thingtypes[id].Category.RemoveThing(thingtypes[id]);
                        thingtypes.Remove(id);
                    }
                }
            }

            //mxd. Step 3. Gather DECORATE SpawnIDs
            Dictionary<int, EnumItem> configspawnnums = new Dictionary<int, EnumItem>();

            // Update or create the main enums list
            if (General.Map.Config.Enums.ContainsKey("spawnthing"))
            {
                foreach (EnumItem item in General.Map.Config.Enums["spawnthing"])
                    configspawnnums.Add(item.GetIntValue(), item);
            }

            bool spawnidschanged = false;
            foreach (ActorStructure actor in mergedActors)
            {
                int spawnid = actor.GetPropertyValueInt("spawnid", 0);
                if (spawnid != 0)
                {
                    configspawnnums[spawnid] = new EnumItem(spawnid.ToString(), (actor.HasPropertyWithValue("$title") ? actor.GetPropertyAllValues("$title") : actor.ClassName));
                    spawnidschanged = true;
                }
            }

            //mxd. Step 4. Update SpawnNums using MAPINFO overrides
            if (spawnnumsoverride.Count > 0)
            {
                // Modify by MAPINFO data
                foreach (KeyValuePair<int, string> group in spawnnumsoverride)
                    configspawnnums[group.Key] = new EnumItem(group.Key.ToString(), (thingtypes.ContainsKey(group.Key) ? thingtypes[group.Key].Title : group.Value));

                spawnidschanged = true;
            }

            if (spawnidschanged)
            {
                // Update the main collection
                EnumList newenums = new EnumList();
                newenums.AddRange(configspawnnums.Values);
                newenums.Sort((a, b) => a.Title.CompareTo(b.Title));
                General.Map.Config.Enums["spawnthing"] = newenums;

                // Update all ArgumentInfos...
                foreach (ThingTypeInfo info in thingtypes.Values)
                {
                    foreach (ArgumentInfo ai in info.Args)
                        if (ai.Enum.Name == "spawnthing") ai.Enum = newenums;
                }

                foreach (LinedefActionInfo info in General.Map.Config.LinedefActions.Values)
                {
                    foreach (ArgumentInfo ai in info.Args)
                        if (ai.Enum.Name == "spawnthing") ai.Enum = newenums;
                }
            }
			timing.Mark("mapinfo and spawnids");

            return counter;
        }

		/// <summary>
		/// Adds things defined in a Dehacked patch to the list of things
		/// </summary>
		/// <returns>Number of changed/added Dehacked things</returns>
		private int ApplyDehackedThings()
		{
			int numaddthings = 0;

			// A patch thing spawns as its base thing's class, read from the numbers before any patch applies
			Dictionary<int, string> classbyednum = new Dictionary<int, string>(thingtypes.Count);
			foreach(KeyValuePair<int, ThingTypeInfo> kvp in thingtypes) classbyednum[kvp.Key] = kvp.Value.ClassName;
			Dictionary<int, PatchedThingClass> patchedclasses = DehackedData.PatchedThingClasses(General.Map.Config.DehackedData?.Things.Values, dehacked.Things, classbyednum);

			foreach(DehackedThing t in dehacked.Things)
			{
				if (!t.HasDoomEdNum)
					continue;

				DecorateCategoryInfo dci = GetCategoryInfo(t, thingcategories);
				ThingCategory cat = GetThingCategory(null, thingcategories, dci);
				ThingTypeInfo tti = new ThingTypeInfo(cat, t);
				patchedclasses.TryGetValue(t.DoomEdNum, out PatchedThingClass pc);

				if (!thingtypes.ContainsKey(t.DoomEdNum))
				{
					thingtypes[t.DoomEdNum] = tti;
					cat.AddThing(tti);
				}
				else
				{
					if (!string.IsNullOrEmpty(t.Category))
					{
						// Remove the thing from its old category...
						thingtypes[t.DoomEdNum].Category.RemoveThing(thingtypes[t.DoomEdNum]);
						thingtypes[t.DoomEdNum] = tti;

						// ... and add it to the new one
						cat.AddThing(tti);
					}
					else
					{
						thingtypes[t.DoomEdNum].ModifyByDehackedThing(t);
					}
				}

				if(pc.ClassName != null) thingtypes[t.DoomEdNum].SetDehackedClass(pc.ClassName, pc.Moved);

				numaddthings++;
			}

			return numaddthings;
		}

		/// <summary>
		/// Fixes all thing type infos to use the sprites that were renamed through Dehacked
		/// </summary>
		private void FixRenamedDehackedSprites()
		{
			if (dehacked.Things.Count == 0)
				return;

			foreach(ThingTypeInfo tti in thingtypes.Values)
			{
				tti.ModifyBySpriteReplacement(dehacked.GetSpriteReplacements());
			}
		}

        //mxd
        private static ThingCategory GetThingCategory(ThingCategory parent, List<ThingCategory> categories, DecorateCategoryInfo catinfo) 
		{
			// Find the category to put the actor in
			ThingCategory cat = null;
			string catname = (catinfo.Category.Count > 0 ? catinfo.Category[0].Trim().ToLowerInvariant() : string.Empty); //catnames[0].ToLowerInvariant().Trim();
			if(string.IsNullOrEmpty(catname)) catname = "custom";

			// First search by Title...
			foreach(ThingCategory c in categories) 
			{
				if(string.Equals(c.Title, catname, StringComparison.OrdinalIgnoreCase))
				{
					cat = c;
					break;
				}
			}

			// Make full name
			if(parent != null) catname = parent.Name.ToLowerInvariant() + "." + catname;

			//...then - by Name
			if(cat == null) 
			{
				foreach(ThingCategory c in categories) 
				{
					if(string.Equals(c.Name, catname, StringComparison.OrdinalIgnoreCase))
					{
						cat = c;
						break;
					}
				}
			}

			// Make the category if needed
			if(cat == null)
			{
				string cattitle = (catinfo.Category.Count > 0 ? catinfo.Category[0].Trim() : string.Empty);
				if(string.IsNullOrEmpty(cattitle)) cattitle = "User-defined";
				cat = new ThingCategory(parent, catname, cattitle, catinfo);
				categories.Add(cat); // ^.^
			}

			// Still have subcategories?
			if(catinfo.Category.Count > 1)
			{
				catinfo.Category.RemoveAt(0);
				return GetThingCategory(cat, cat.Children, catinfo);
			}

			return cat;
		}

		private static DecorateCategoryInfo GetCategoryInfo(DehackedThing thing, List<ThingCategory> categories)
		{
			string catname = null;

			// Try to find which category the thing is in
			foreach(ThingCategory c in categories)
			{
				foreach (ThingTypeInfo tti in c.Things)
				{
					if (tti.Index == thing.DoomEdNum)
					{
						catname = c.Title;
						break;
					}
				}

				if (!string.IsNullOrEmpty(catname))
					break;
			}

			DecorateCategoryInfo catinfo = new DecorateCategoryInfo();
			if(string.IsNullOrEmpty(thing.Category)) // No category for the thing was set through Dehacked
			{
				if (!string.IsNullOrEmpty(catname)) // We did find the category the thing was originally in
					catinfo.Category = catname.Split(CATEGORY_SPLITTER, StringSplitOptions.RemoveEmptyEntries).ToList();
				else // The thing wasn't in a category before, put it in the "User-defined" category
					catinfo.Category = new List<string> { "User-defined" };
			}
			else // A category for the thing was set through Dehacked
			{
				catinfo.Category = thing.Category.Split(CATEGORY_SPLITTER, StringSplitOptions.RemoveEmptyEntries).ToList();
			}

			return catinfo;
		}

		//mxd
		private static DecorateCategoryInfo GetCategoryInfo(ActorStructure actor)
		{
			string catname = ZDTextParser.StripQuotes(actor.GetPropertyAllValues("$category")).Trim();
			
			DecorateCategoryInfo catinfo = new DecorateCategoryInfo();
			if(string.IsNullOrEmpty(catname))
			{
				if(actor.CategoryInfo != null)
				{
					catinfo.Category = new List<string>(actor.CategoryInfo.Category);
					catinfo.Properties = new Dictionary<string, List<string>>(actor.CategoryInfo.Properties);
				}
				else
				{
					catinfo.Category = new List<string> { "User-defined" };
				}
			}
			else
			{
				catinfo.Category = catname.Split(CATEGORY_SPLITTER, StringSplitOptions.RemoveEmptyEntries).ToList(); //mxd
			}

			return catinfo;
		}
		
		// This loads Decorate data from a specific file or lump name
		private void LoadDecorateFromLocation(DecorateParser parser, string location)
		{
			//General.WriteLogLine("Including DECORATE resource '" + location + "'...");
			IEnumerable<TextResourceData> decostreams = currentreader.GetDecorateData(location, true);
			foreach(TextResourceData data in decostreams)
			{
				// Parse this data
				parser.Parse(data, false);

				//mxd. DECORATE lumps are interdepandable. Can't carry on...
				if(parser.HasError)
				{
					parser.LogError();
					return;
				}
			}
		}

        private void LoadZScriptFromLocation(ZScriptParser parser, string location)
        {
			IEnumerable<TextResourceData> streams = currentreader.GetZScriptData(location, true);
			foreach (TextResourceData data in streams)
            {
                // Parse this data
                parser.Parse(data, false);

                //mxd. DECORATE lumps are interdepandable. Can't carry on...
                if (parser.HasError)
                {
                    parser.LogError();
                    return;
                }
            }
        }

        // This loads MODELDEF data from a specific file or lump name
        private void LoadModeldefFromLocation(ModeldefParser parser, string location)
        {
            IEnumerable<TextResourceData> streams = currentreader.GetModeldefData(location);
            foreach (TextResourceData data in streams)
            {
                // Parse this data
                parser.Parse(data, false);

                //mxd. DECORATE lumps are interdepandable. Can't carry on...
                if (parser.HasError)
                {
                    parser.LogError();
                    return;
                }
            }
        }
		
		// This gets thing information by index
		public ThingTypeInfo GetThingInfo(int thingtype)
		{
			// Index in config?
			if(thingtypes.ContainsKey(thingtype))
			{
				// Return from config
				return thingtypes[thingtype];
			}

			// Create unknown thing info
			return new ThingTypeInfo(thingtype);
		}

		// This gets thing information by index
		// Returns null when thing type info could not be found
		public ThingTypeInfo GetThingInfoEx(int thingtype)
		{
			// Index in config?
			if(thingtypes.ContainsKey(thingtype))
			{
				// Return from config
				return thingtypes[thingtype];
			}

			// No such thing type known
			return null;
		}
		
#endregion

#region ================== mxd. Modeldef, Voxeldef, Gldefs, Mapinfo

		//mxd. This creates <Actor Class, Thing.Type> dictionary. Should be called after all DECORATE actors are parsed
		private Dictionary<string, int> CreateActorsByClassList() 
		{
			Dictionary<string, int> actors = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			if(string.IsNullOrEmpty(General.Map.Config.DecorateGames)) return actors;

			//read our new shiny ClassNames for default game things
			foreach(KeyValuePair<int, ThingTypeInfo> ti in thingtypes)
			{
				if(!string.IsNullOrEmpty(ti.Value.ClassName) && !ti.Value.DehackedMoved)
				{
					// A "replaces" actor with its own number sits on both numbers by design
					if(actors.ContainsKey(ti.Value.ClassName) && actors[ti.Value.ClassName] != ti.Key
						&& !replacedthingtypes.Contains(ti.Key) && !replacedthingtypes.Contains(actors[ti.Value.ClassName]))
						General.ErrorLogger.Add(ErrorType.Warning, "Actor \"" + ti.Value.ClassName + "\" has several editor numbers (" + actors[ti.Value.ClassName] + " and " + ti.Key + "). Only the last one will be used.");
					actors[ti.Value.ClassName] = ti.Key;
				}
			}

			// A thing a DEHACKED patch moved keeps its class's home number when one exists
			foreach(KeyValuePair<int, ThingTypeInfo> ti in thingtypes)
				if(!string.IsNullOrEmpty(ti.Value.ClassName) && ti.Value.DehackedMoved && !actors.ContainsKey(ti.Value.ClassName))
					actors[ti.Value.ClassName] = ti.Key;

			if(actors.Count == 0) 
				General.ErrorLogger.Add(ErrorType.Warning, "Unable to find any DECORATE actor definitions!");

			classtwins = ReplacedClassTwins(thingtypes.Values.Where(ti => !ti.DehackedMoved).Select(ti => new KeyValuePair<int, string>(ti.Index, ti.ClassName)), replacedthingtypes, actors);
			return actors;
		}

		// The numbers a class holds besides the one actorsbyclass kept, where a "replaces" actor made the pair
		internal static Dictionary<string, List<int>> ReplacedClassTwins(IEnumerable<KeyValuePair<int, string>> numberclasses, ICollection<int> replaced, Dictionary<string, int> actorsbyclass)
		{
			Dictionary<string, List<int>> twins = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
			foreach(KeyValuePair<int, string> nc in numberclasses)
			{
				int kept;
				if(string.IsNullOrEmpty(nc.Value) || !actorsbyclass.TryGetValue(nc.Value, out kept) || kept == nc.Key) continue;
				if(!replaced.Contains(nc.Key) && !replaced.Contains(kept)) continue;
				if(!twins.ContainsKey(nc.Value)) twins[nc.Value] = new List<int>();
				twins[nc.Value].Add(nc.Key);
			}
			return twins;
		}

		// Binds a class's model or light to its kept number and to its twins
		private void BindByClass<T>(Dictionary<int, T> entries, Dictionary<string, int> actorsbyclass, string classname, T value)
		{
			entries[actorsbyclass[classname]] = value;
			List<int> twins;
			if(classtwins.TryGetValue(classname, out twins))
				foreach(int n in twins) entries[n] = value;
		}

		//mxd
		public void ReloadModeldef() 
		{
			if(modeldefentries != null) 
				foreach(ModelData md in modeldefentries.Values) md.Dispose();

			// Bail out when not supported by current game configuration
			if(string.IsNullOrEmpty(General.Map.Config.DecorateGames)) return;

			General.MainWindow.DisplayStatus(StatusType.Busy, "Reloading model definitions...");
			// As in ReloadGldefs: fold against Load's decision, then report this pass's count
			enginefold.ResetCount();
			LoadModeldefs(CreateActorsByClassList());
			enginefold.Emit();

			General.MainWindow.DisplayStatus(StatusType.Busy, "Reloading voxel definitions...");
			LoadVoxels();

			foreach(Thing t in General.Map.Map.Things) t.UpdateCache();

			// Rebuild geometry if in Visual mode
			if(General.Editing.Mode != null && General.Editing.Mode.GetType().Name == "BaseVisualMode") 
			{
				General.Editing.Mode.OnReloadResources();
			}

			General.MainWindow.DisplayReady();
		}

		//mxd
		public void ReloadGldefs() 
		{
			// Bail out when not supported by current game configuration
			if(string.IsNullOrEmpty(General.Map.Config.DecorateGames)) return;
			
			General.MainWindow.DisplayStatus(StatusType.Busy, "Reloading GLDEFS...");

			try
			{
				// Keeps Load's decision on the engine archive, but counts this pass's messages only
				StopBackgroundLoader();
				enginefold.ResetCount();
				LoadGldefs(CreateActorsByClassList());
				enginefold.Emit();
			} 
			catch(ArgumentNullException) 
			{
				MessageBox.Show("GLDEFS reload failed. Try using 'Reload Resources' instead.\nCheck 'Errors and Warnings' window for more details.");
				General.MainWindow.DisplayReady();
				return;
			}
			finally { StartBackgroundLoader(false); }

			// Rebuild skybox texture
			SetupSkybox();

			// Rebuild geometry if in Visual mode
			if(General.Editing.Mode != null && General.Editing.Mode.GetType().Name == "BaseVisualMode") 
			{
				General.Editing.Mode.OnReloadResources();
			}

			General.MainWindow.DisplayReady();
		}

		//mxd. This parses modeldefs. Should be called after all DECORATE actors are parsed
		private void LoadModeldefs(Dictionary<string, int> actorsbyclass) 
		{
			// Abort if no classnames are defined in DECORATE or game config...
			if(actorsbyclass.Count == 0) return;

			ModeldefParser parser = new ModeldefParser(actorsbyclass) { OnInclude = LoadModeldefFromLocation, UnresolvedClassSink = enginefold.OnUnresolvedClass };
			foreach(DataReader dr in containers)
			{
				currentreader = dr;

				IEnumerable<TextResourceData> streams = dr.GetTextLumpData(ScriptType.MODELDEF, false, true);
				foreach(TextResourceData data in streams) 
				{
					// Parse the data
					parser.Parse(data, true);

					// Modeldefs are independable, so parsing fail in one file should not affect the others
					if(parser.HasError) parser.LogError();
				}
			}

			// Add to text resources collection
			scriptresources[parser.ScriptType] = new HashSet<ScriptResource>(parser.ScriptResources.Values);
			currentreader = null;

			foreach(KeyValuePair<string, ModelData> e in parser.Entries) 
			{
				if(actorsbyclass.ContainsKey(e.Key))
					BindByClass(modeldefentries, actorsbyclass, e.Key, parser.Entries[e.Key]);
				else if(!decorate.ActorsByClass.ContainsKey(e.Key))
					General.ErrorLogger.Add(ErrorType.Warning, "MODELDEF model \"" + e.Key + "\" doesn't match any Decorate actor class");
			}
		}

		//mxd
		private void LoadVoxels() 
		{
			// Bail out when not supported by current game configuration
			if(string.IsNullOrEmpty(General.Map.Config.DecorateGames)) return;
			
			// Go for all things
			Dictionary<string, List<int>> allsprites = new Dictionary<string, List<int>>(StringComparer.Ordinal);
			foreach(ThingTypeInfo ti in thingtypes.Values) 
			{
				// Valid sprite name?
				if(string.IsNullOrEmpty(ti.Sprite) || ti.Sprite.Length > CLASIC_IMAGE_NAME_LENGTH) continue;
				if(!allsprites.ContainsKey(ti.Sprite)) allsprites.Add(ti.Sprite, new List<int>());
				allsprites[ti.Sprite].Add(ti.Index);
			}

			VoxeldefParser parser = new VoxeldefParser();
			HashSet<string> processed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			// Parse VOXLEDEF
			foreach(DataReader dr in containers) 
			{
				currentreader = dr;

				IEnumerable<TextResourceData> streams = dr.GetTextLumpData(ScriptType.VOXELDEF, false, false);
				foreach(TextResourceData data in streams)
				{
					if(parser.Parse(data, true))
					{
						foreach(KeyValuePair<string, ModelData> entry in parser.Entries)
						{
							foreach(KeyValuePair<string, List<int>> sc in allsprites)
							{
								if(sc.Key.StartsWith(entry.Key, StringComparison.OrdinalIgnoreCase))
								{
									foreach(int id in sc.Value) modeldefentries[id] = entry.Value;
									processed.Add(sc.Key);

									// Create preview image if it doesn't exist...
									ImageData sprite = GetSpriteImage(sc.Key);
									if(sprite == null)
									{
										// Make new voxel image
										sprite = new VoxelImage(sc.Key, entry.Value.ModelNames[0]);

										// Add to collection
										sprites.Add(sprite.LongName, sprite);
                                    }

									// Apply VOXELDEF settings to the preview image...
									if (sprite is VoxelImage vi)
									{
										vi.AngleOffset = (int)Math.Round(entry.Value.AngleOffset);
										vi.OverridePalette = entry.Value.OverridePalette;
									}
								}
							}
						}
					}

					// Report errors?
					if(parser.HasError) parser.LogError();
				}
			}

			// Add to text resources collection
			scriptresources[parser.ScriptType] = new HashSet<ScriptResource>(parser.ScriptResources.Values);
			currentreader = null;

			// Get voxel models
			foreach(KeyValuePair<string, List<int>> sc in allsprites)
			{
				if(processed.Contains(sc.Key)) continue;

				if (GetSpriteImage(sc.Key) is VoxelImage vi)
				{
					// It's a model without a definition, and it corresponds to a sprite we can display, so let's add it
					ModelData data = new ModelData { IsVoxel = true };
					data.ModelNames.Add(vi.VoxelName);

					foreach (int id in sc.Value) modeldefentries[id] = data;
				}
			}
		}

		//mxd. This parses gldefs. Should be called after all DECORATE actors are parsed
		private void LoadGldefs(Dictionary<string, int> actorsbyclass)
		{
			GldefsParse parse = ParseGldefs(null);
			if(parse.Success)
			{
				CommitGldefs(parse, actorsbyclass, true);
				return;
			}

			//mxd. Add to text resources collection; the previous materials, programs and light bindings stay
			scriptresources[parse.Parser.ScriptType] = new HashSet<ScriptResource>(parse.Parser.ScriptResources.Values);
			ReleaseGldefsMessages(parse);
			parse.Parser.LogError();
		}

		// One GLDEFS parse, its warnings and unresolved classes held back until it is committed
		private sealed class GldefsParse
		{
			internal readonly GldefsParser Parser = new GldefsParser();
			internal readonly List<ErrorItem> Warnings = new List<ErrorItem>();
			internal readonly List<KeyValuePair<string, ErrorItem>> Unresolved = new List<KeyValuePair<string, ErrorItem>>();
			internal bool Success { get { return !Parser.HasError; } }
		}

		// Every container's GLDEFS, overlays substituted (Current for ids in current, else LastGood), then the virtual GLDEFS files.
		// Stops at the first error and writes no DataManager state.
		private GldefsParse ParseGldefs(ICollection<MaterialSourceId> current)
		{
			var parse = new GldefsParse();
			GldefsParser parser = parse.Parser;
			parser.WarningBuffer = parse.Warnings;
			parser.UnresolvedClassSink = (name, item) => { parse.Unresolved.Add(new KeyValuePair<string, ErrorItem>(name, item)); return true; };
			DataReader including = null;
			parser.OnInclude = (target, location, clearerrors) => ParseGldefsInclude(target, location, clearerrors, including, current);

			foreach(DataReader dr in containers)
			{
				including = dr;
				parser.ClearIncludesList();
				foreach(TextResourceData data in dr.GetGldefsData(General.Map.Config.BaseGame))
				{
					// Gldefs can be interdependable. Can't carry on
					parser.Parse(materialoverlays != null ? materialoverlays.Substitute(data, current) : data, false);
					if(parser.HasError) return parse;
				}
			}

			if(materialoverlays == null) return parse;
			including = null;
			parser.ClearIncludesList();
			foreach(TextResourceData data in materialoverlays.VirtualGldefs(current))
			{
				parser.Parse(data, false);
				if(parser.HasError) return parse;
			}
			return parse;
		}

		private void ReleaseGldefsMessages(GldefsParse parse)
		{
			foreach(ErrorItem item in parse.Warnings) General.ErrorLogger.Add(item);
			foreach(KeyValuePair<string, ErrorItem> e in parse.Unresolved)
				if(!enginefold.OnUnresolvedClass(e.Key, e.Value)) General.ErrorLogger.Add(e.Value);
			parse.Warnings.Clear();
			parse.Unresolved.Clear();
		}

		// Replaces the material table, material programs and GLDEFS light bindings with a successful parse's
		private void CommitGldefs(GldefsParse parse, Dictionary<string, int> actorsbyclass, bool timing)
		{
			StageTimer stages = timing ? new StageTimer("Gldefs") : null;
			GldefsParser parser = parse.Parser;
			scriptresources[parser.ScriptType] = new HashSet<ScriptResource>(parser.ScriptResources.Values);
			ReleaseGldefsMessages(parse);
			ClearMaterialImages();
			materials.Clear();
			gldefsentries.Clear();

			// Create Gldefs Entries dictionary
			foreach(KeyValuePair<string, string> e in parser.Objects) //<ClassName, Light name>
			{
				// Check if we have decorate actor and light definition for given ClassName
				//INFO: objects without corresponding actors are already reported by the parser
				if(actorsbyclass.ContainsKey(e.Key))
				{
					if(parser.LightsByName.ContainsKey(e.Value))
					{
						BindByClass(gldefsentries, actorsbyclass, e.Key, parser.LightsByName[e.Value]);
					}
					else
					{
						//INFO: Lights CAN be defiend after Objects, so we can't perform any object->light matching checks while parsing
						ErrorItem item = new ErrorItem(ErrorType.Error, "GLDEFS object \"" + e.Key + "\" references undefined light \"" + e.Value + "\"");
						if(!enginefold.Route(EngineNameKind.Light, e.Value, item)) General.ErrorLogger.Add(item);
					}
				}
			}

			// Apply dynamic lights defined using Light() state expression
			foreach(ThingTypeInfo info in thingtypes.Values)
			{
				if(string.IsNullOrEmpty(info.LightName)) continue;
				if(parser.LightsByName.ContainsKey(info.LightName))
					gldefsentries[info.Index] = parser.LightsByName[info.LightName];
				else
				{
					ErrorItem item = new ErrorItem(ErrorType.Error, "Actor \"" + info.Title + "\":" + info.Index + " references undefined light \"" + info.LightName + "\"");
					if(!enginefold.Route(EngineNameKind.Light, info.LightName, item)) General.ErrorLogger.Add(item);
				}
			}

			// Grab them glowy flats!
			glowingflats = parser.GlowingFlats;

			// And skyboxes
			skyboxes = parser.Skyboxes;
			if(stages != null) stages.Mark("bindings");
			MaterialTargetTiming targettiming = timing ? new MaterialTargetTiming(containers.Count) : null;
			Stopwatch merge = timing ? new Stopwatch() : null;
			MaterialTargetIndex targetindex = new MaterialTargetIndex(this);
			foreach(GldefsMaterial definition in parser.Materials)
			{
				ImageData image = FindMaterialTargetIn(definition, targetindex, targettiming);
				if(image == null) continue;
				if(merge != null) merge.Start();
				GldefsMaterial material;
				if(!materials.TryGetValue(image, out material)) materials[image] = material = new GldefsMaterial();
				material.Merge(definition);
				if(merge != null) merge.Stop();
			}
			if(stages != null)
			{
				stages.Mark("material loop");
			}
			if(GldefsMaterial.IsGZDoom(General.Map.Config.MaterialEngineName))
			{
				foreach(ImageData image in textures.Values.Concat(flats.Values).Select(value => MaterialImageIdentity(value, Lump.MakeLongName(value.ShortName))).Concat(sprites.Values).Distinct())
					AddAutoMaterials(image);
			}
			if(stages != null) stages.Mark("auto materials");
			DeclareMaterialPrograms(timing);
			if(stages != null)
			{
				stages.Mark("material programs");
				targettiming.Log(containers);
				General.WriteLogLine(StageTimer.FormatLine("Gldefs", "merge", merge.Elapsed.TotalMilliseconds));
			}
		}

		// Per-part cost of FindMaterialTargetIn across one commit, logged as Gldefs timing lines
		private sealed class MaterialTargetTiming
		{
			internal readonly Stopwatch FullPath = new Stopwatch(), SpriteProbe = new Stopwatch(), SpriteImage = new Stopwatch(), Registration = new Stopwatch();
			internal readonly double[] ContainerProbe;
			internal int Definitions, FullPaths, SpriteHits;

			internal MaterialTargetTiming(int containers) { ContainerProbe = new double[containers]; }

			internal void Log(List<DataReader> containers)
			{
				General.WriteLogLine(StageTimer.FormatLine("Gldefs", "target full path (" + FullPaths + " of " + Definitions + " definitions)", FullPath.Elapsed.TotalMilliseconds));
				General.WriteLogLine(StageTimer.FormatLine("Gldefs", "target sprite probe (" + SpriteHits + " hits)", SpriteProbe.Elapsed.TotalMilliseconds));
				General.WriteLogLine(StageTimer.FormatLine("Gldefs", "target sprite image", SpriteImage.Elapsed.TotalMilliseconds));
				General.WriteLogLine(StageTimer.FormatLine("Gldefs", "target registration candidates", Registration.Elapsed.TotalMilliseconds));
				for(int i = 0; i < containers.Count; i++)
					General.WriteLogLine(StageTimer.FormatLine("Gldefs", "sprite probe \"" + containers[i].Location.GetDisplayName() + "\" (" + containers[i].GetType().Name
						+ ", " + containers[i].CountLongSpriteTitles() + " long sprite titles)", ContainerProbe[i]));
			}
		}

		// A material's shader source: a virtual file's or a container file's LastGood text, else the file itself
		internal string GetMaterialShaderSource(string path)
		{
			string text;
			if(materialoverlays != null && materialoverlays.TryGetLastGood(MaterialSourceId.Virtual(path), out text)) return text;
			TextResourceData data = GetTextResourceData(path);
			if(data == null || data.Stream == null) return null;
			if(materialoverlays != null && materialoverlays.TryGetLastGood(MaterialSourceId.Of(data), out text))
			{
				data.Stream.Dispose();
				return text;
			}
			using(var reader = new StreamReader(data.Stream)) return reader.ReadToEnd();
		}

		// Previews changed overlays: a shader by a staged compile, GLDEFS by a parse and commit. A failure changes nothing
		// and returns its errors; the caller redraws (a GLDEFS commit has already rebuilt Visual mode's geometry).
		internal List<CompilerError> PreviewMaterials(ICollection<MaterialSourceId> changed)
		{
			var errors = new List<CompilerError>();
			if(materialoverlays == null) return errors;
			List<MaterialOverlay> overlays = changed.Select(id => materialoverlays.Get(id)).Where(overlay => overlay != null && overlay.Current != null).ToList();
			foreach(MaterialOverlay overlay in overlays.Where(overlay => overlay.Kind == MaterialSourceKind.Shader))
				errors.AddRange(PreviewShader(overlay));
			List<MaterialSourceId> gldefs = overlays.Where(overlay => overlay.Kind == MaterialSourceKind.Gldefs).Select(overlay => overlay.Id).ToList();
			if(gldefs.Count > 0) errors.AddRange(PreviewGldefs(gldefs));
			return errors;
		}

		// The ReloadGldefs path with Current text for the changed files
		private List<CompilerError> PreviewGldefs(ICollection<MaterialSourceId> changed)
		{
			var errors = new List<CompilerError>();
			if(string.IsNullOrEmpty(General.Map.Config.DecorateGames))
			{
				errors.Add(new CompilerError("This game configuration does not read GLDEFS"));
				return errors;
			}

			GldefsParse parse;
			StopBackgroundLoader();
			try
			{
				parse = ParseGldefs(changed);
				if(parse.Success)
				{
					enginefold.ResetCount();
					CommitGldefs(parse, CreateActorsByClassList(), false);
					enginefold.Emit();
				}
			}
			catch(ArgumentNullException)
			{
				errors.Add(new CompilerError("GLDEFS preview failed. Try Reload Resources instead; the Errors and Warnings window has details"));
				return errors;
			}
			finally { StartBackgroundLoader(false); }

			if(!parse.Success)
			{
				errors.Add(new CompilerError(parse.Parser.ErrorDescription, parse.Parser.SourceId.ToString(), parse.Parser.ErrorLine));
				return errors;
			}
			foreach(MaterialSourceId id in changed) materialoverlays.Get(id).PromoteCurrent();
			SetupSkybox();
			if(General.Editing.Mode != null && General.Editing.Mode.GetType().Name == "BaseVisualMode") General.Editing.Mode.OnReloadResources();
			return errors;
		}

		// Builds every program reading the shader into fresh slots and swaps them in only when all compile. A shader no material
		// uses yet compiles against a plain material, as a check.
		private List<CompilerError> PreviewShader(MaterialOverlay overlay)
		{
			var errors = new List<CompilerError>();
			string file = overlay.Id.ToString();
			UserShaderDialect dialect = UserShaderBuilder.Dialect(General.Map.Config.MaterialEngineName);
			if(dialect == UserShaderDialect.None)
			{
				errors.Add(new CompilerError("This game configuration does not use hardware shaders", file));
				return errors;
			}

			var staged = new List<KeyValuePair<string, UserShaderProgram>>();
			foreach(GldefsMaterial material in materials.Values)
			{
				if(string.IsNullOrEmpty(material.Shader) || !ShaderSourceId(material.Shader).Equals(overlay.Id)) continue;
				MaterialModel shadermodel = MaterialModels.DeclaredShaderModel(material, LayerModel(material, dialect), dialect);
				string key = UserShaderBuilder.Key(material, dialect, shadermodel);
				if(!staged.Any(entry => entry.Key == key)) staged.Add(new KeyValuePair<string, UserShaderProgram>(key, UserShaderBuilder.Build(material, dialect, overlay.Current, shadermodel)));
			}
			if(staged.Count == 0) staged.Add(new KeyValuePair<string, UserShaderProgram>(null, UserShaderBuilder.Build(new GldefsMaterial { Shader = overlay.Id.Path }, dialect, overlay.Current)));

			try
			{
				CompileStaged(staged, file, errors);
			}
			catch
			{
				foreach(KeyValuePair<string, UserShaderProgram> entry in staged)
					if(entry.Value.Compiled) ReleaseMaterialSlot(entry.Value.Index);
				throw;
			}

			foreach(KeyValuePair<string, UserShaderProgram> entry in staged)
			{
				if(errors.Count > 0 || entry.Key == null)
				{
					ReleaseMaterialSlot(entry.Value.Index);
					continue;
				}
				UserShaderProgram old;
				if(materialprograms.TryGetValue(entry.Key, out old) && old != null) ReleaseMaterialSlot(old.Index);
				materialprograms[entry.Key] = entry.Value;
			}
			if(errors.Count > 0) return errors;
			resolvedmaterials.Clear();
			resolvedwarpmaterials.Clear();
			overlay.PromoteCurrent();
			return errors;
		}

		// Declares and compiles each staged program in a fresh slot; Compiled marks a program holding a slot
		private void CompileStaged(List<KeyValuePair<string, UserShaderProgram>> staged, string file, List<CompilerError> errors)
		{
			foreach(KeyValuePair<string, UserShaderProgram> entry in staged)
			{
				UserShaderProgram program = entry.Value;
				program.Index = (ShaderName)MaterialSlots.Allocate();
				program.Compiled = true;
				MaterialDevice.DeclareShader(program.Index, program.Path, program.VertexSource, program.FragmentSource);
				string log;
				program.Usable = MaterialDevice.TryCompileShader(program.Index, out log);
				if(program.Usable) continue;
				foreach(ShaderDiagnostic diagnostic in ShaderLogParser.Parse(log))
				{
					var error = new CompilerError(diagnostic.Message, file, diagnostic.Line);
					if(!errors.Any(other => other.Equals(error))) errors.Add(error);
				}
				if(errors.Count == 0) errors.Add(new CompilerError("Hardware shader " + program.Path + " did not compile", file));
			}
		}

		// The overlay identity of the file GetMaterialShaderSource reads for a path; virtual when a good virtual file or nothing else has it
		private MaterialSourceId ShaderSourceId(string path)
		{
			MaterialSourceId virtualid = MaterialSourceId.Virtual(path);
			string text;
			if(materialoverlays != null && materialoverlays.TryGetLastGood(virtualid, out text)) return virtualid;
			try
			{
				if(Path.IsPathRooted(path)) return new MaterialSourceId(path, path, -1);
			}
			catch(ArgumentException) { return virtualid; }
			for(int i = containers.Count - 1; i >= 0; i--)
				if(containers[i].FileExists(path)) return MaterialSourceId.Of(new TextResourceData(containers[i], null, path, true));
			return virtualid;
		}

		internal MaterialSourceId MaterialShaderSourceId(string path) { return ShaderSourceId(path); }

		// The reader holding a file: a container or a WAD inside one; null for a virtual or vanished file
		internal DataReader FindMaterialSourceReader(MaterialSourceId id)
		{
			if(id.IsVirtual) return null;
			foreach(DataReader reader in containers)
			{
				if(MaterialSourceId.LocationOf(reader) == id.Location) return reader;
				var archive = reader as PK3StructuredReader;
				if(archive == null) continue;
				foreach(WADReader wad in archive.Wads)
					if(MaterialSourceId.LocationOf(wad) == id.Location) return wad;
			}
			return null;
		}

		// A file's text as loaded, overlays ignored; null when it is virtual or gone
		internal string LoadMaterialSourceText(MaterialSourceId id)
		{
			DataReader reader = FindMaterialSourceReader(id);
			if(reader == null || !reader.FileExists(id.Path, id.LumpIndex)) return null;
			MemoryStream stream = reader.LoadFile(id.Path, id.LumpIndex);
			if(stream == null) return null;
			using(var text = new StreamReader(stream)) return text.ReadToEnd();
		}

		// The merged GLDEFS definition bound to an image; null when it has none yet
		internal GldefsMaterial GetMaterialDefinition(ImageData image)
		{
			GldefsMaterial material;
			return image != null && materials != null && materials.TryGetValue(image, out material) ? material : null;
		}

		// Drops overlays and, when one had been previewed, rebuilds the materials from what remains
		internal List<CompilerError> RevertMaterialOverlays(ICollection<MaterialSourceId> ids)
		{
			bool previewed = false;
			if(materialoverlays != null)
			{
				foreach(MaterialSourceId id in ids)
				{
					MaterialOverlay overlay = materialoverlays.Get(id);
					if(overlay == null) continue;
					previewed |= overlay.LastGood != null;
					materialoverlays.Remove(id);
				}
			}
			return previewed ? PreviewGldefs(new MaterialSourceId[0]) : new List<CompilerError>();
		}

		// Compiles shader text under both dialects in scratch slots, as the first material using it would; errors name the dialect
		internal List<CompilerError> CheckShaderDialects(MaterialSourceId id, string text)
		{
			var errors = new List<CompilerError>();
			string file = id.ToString();
			GldefsMaterial material = materials.Values.FirstOrDefault(m => !string.IsNullOrEmpty(m.Shader) && ShaderSourceId(m.Shader).Equals(id))
				?? new GldefsMaterial { Shader = id.Path };
			foreach(UserShaderDialect dialect in new[] { UserShaderDialect.UZDoom, UserShaderDialect.Zandronum })
			{
				MaterialModel model = MaterialModels.DeclaredShaderModel(material, LayerModel(material, dialect), dialect);
				var staged = new List<KeyValuePair<string, UserShaderProgram>> { new KeyValuePair<string, UserShaderProgram>(null, UserShaderBuilder.Build(material, dialect, text, model)) };
				var found = new List<CompilerError>();
				try { CompileStaged(staged, file, found); }
				finally { if(staged[0].Value.Compiled) ReleaseMaterialSlot(staged[0].Value.Index); }
				foreach(CompilerError error in found) errors.Add(new CompilerError(dialect + ": " + error.description, error.filename, error.linenumber));
			}
			return errors;
		}

		private void DeclareMaterialPrograms(bool timing)
		{
			Stopwatch warp = new Stopwatch(), layered = new Stopwatch(), keys = new Stopwatch(), reads = new Stopwatch(), build = new Stopwatch(), declare = new Stopwatch();
			int warpcount = 0, layereds = 0, materialcount = 0, readcount = 0, builds = 0;
			warp.Start();
			UserShaderDialect warpdialect = UserShaderBuilder.WarpDialect(General.Map.Config.MaterialEngineName);
			if(!string.IsNullOrEmpty(General.Map.Config.DecorateGames) || General.Map.Config.BaseGame == GameType.HEXEN)
				foreach(int style in warps.Values.Select(w => w.Style).Distinct())
				{
					DeclareMaterialProgram(UserShaderBuilder.WarpKey(style, warpdialect), UserShaderBuilder.BuildWarp(style, warpdialect));
					warpcount++;
				}
			warp.Stop();
			UserShaderDialect dialect = UserShaderBuilder.Dialect(General.Map.Config.MaterialEngineName);
			if(dialect != UserShaderDialect.None)
			{
				layered.Start();
				// Both built-ins, also when only auto layers exist, since GetMaterial can find those later
				if(dialect == UserShaderDialect.UZDoom && (materials.Values.Any(material => LayerModel(material, dialect) != MaterialModel.Default)
					|| AutoMaterialFiles().Values.Any(file => file.Value)))
					foreach(MaterialModel model in new[] { MaterialModel.Specular, MaterialModel.Pbr })
					{
						DeclareMaterialProgram(UserShaderBuilder.LayeredKey(model), UserShaderBuilder.BuildLayered(model));
						layereds++;
					}
				layered.Stop();
				foreach(GldefsMaterial material in materials.Values)
				{
					if(string.IsNullOrEmpty(material.Shader)) continue;
					materialcount++;
					keys.Start();
					MaterialModel shadermodel = MaterialModels.DeclaredShaderModel(material, LayerModel(material, dialect), dialect);
					string key = UserShaderBuilder.Key(material, dialect, shadermodel);
					bool known = materialprograms.ContainsKey(key);
					keys.Stop();
					if(known) continue;
					reads.Start();
					string source = GetMaterialShaderSource(material.Shader);
					reads.Stop();
					readcount++;
					if(source == null)
					{
						materialprograms[key] = null;
						General.ErrorLogger.Add(ErrorType.Warning, "Hardware shader not found: " + material.Shader);
						continue;
					}
					build.Start();
					UserShaderProgram program = UserShaderBuilder.Build(material, dialect, source, shadermodel);
					build.Stop();
					builds++;
					declare.Start();
					DeclareMaterialProgram(key, program);
					declare.Stop();
				}
			}
			if(!timing) return;
			General.WriteLogLine(StageTimer.FormatLine("Gldefs", "programs warp (" + warpcount + ")", warp.Elapsed.TotalMilliseconds));
			General.WriteLogLine(StageTimer.FormatLine("Gldefs", "programs layered (" + layereds + ")", layered.Elapsed.TotalMilliseconds));
			General.WriteLogLine(StageTimer.FormatLine("Gldefs", "programs keys (" + materialcount + " materials)", keys.Elapsed.TotalMilliseconds));
			General.WriteLogLine(StageTimer.FormatLine("Gldefs", "programs shader source (" + readcount + " reads)", reads.Elapsed.TotalMilliseconds));
			General.WriteLogLine(StageTimer.FormatLine("Gldefs", "programs build (" + builds + ")", build.Elapsed.TotalMilliseconds));
			General.WriteLogLine(StageTimer.FormatLine("Gldefs", "programs declare", declare.Elapsed.TotalMilliseconds));
		}

		// Material programs take the shader slots after every built-in one
		internal static readonly int FirstMaterialProgram = Enum.GetValues(typeof(ShaderName)).Cast<int>().Max() + 1;

		// Null in an uninitialized test instance until first use, like the device
		private MaterialSlotAllocator MaterialSlots { get { return materialslots ?? (materialslots = new MaterialSlotAllocator(FirstMaterialProgram)); } }
		private IMaterialShaderDevice MaterialDevice { get { return materialdevice ?? (materialdevice = new GraphicsMaterialShaderDevice()); } }

		private void DeclareMaterialProgram(string key, UserShaderProgram program)
		{
			program.Index = (ShaderName)MaterialSlots.Allocate();
			materialprograms[key] = program;
			MaterialDevice.DeclareShader(program.Index, program.Path, program.VertexSource, program.FragmentSource);
		}

		private void ReleaseMaterialSlot(ShaderName index)
		{
			MaterialDevice.DeclareShader(index, string.Empty, string.Empty, string.Empty);
			MaterialSlots.Release((int)index);
		}

		internal void CompileMaterialPrograms()
		{
			foreach(UserShaderProgram program in materialprograms.Values)
			{
				if(program == null || program.Compiled) continue;
				program.Compiled = true;
				string error;
				program.Usable = MaterialDevice.TryCompileShader(program.Index, out error);
				if(!program.Usable) General.ErrorLogger.Add(ErrorType.Warning, "Hardware shader " + program.Path + " disabled; using built-in rendering. " + error);
			}
		}

		private void AddAutoMaterials(ImageData image)
		{
			if(image.HasLongName) return;
			GldefsMaterial material;
			materials.TryGetValue(image, out material);
			material = GldefsMaterial.AddAutoLayers(material, image.ShortName, FindAutoMaterialFile);
			if(material != null) materials[image] = material;
		}

		// Every file in the auto material directories, keyed "<directory>/<title>", the last container winning,
		// with whether it is a lighting layer. Built once per load: a lookup per image and layer would rescan each container.
		private Dictionary<string, KeyValuePair<string, bool>> AutoMaterialFiles()
		{
			if(automaterialfiles != null) return automaterialfiles;
			automaterialfiles = new Dictionary<string, KeyValuePair<string, bool>>(StringComparer.OrdinalIgnoreCase);
			for(int i = containers.Count - 1; i >= 0; i--)
			{
				var reader = containers[i] as PK3StructuredReader;
				if(reader == null) continue;
				foreach(var directory in GldefsMaterial.AutoLayerDirectories)
					foreach(var file in reader.FilesByTitle(directory.Key.TrimEnd('/')))
						if(!automaterialfiles.ContainsKey(directory.Key + file.Key))
							automaterialfiles[directory.Key + file.Key] = new KeyValuePair<string, bool>(file.Value, directory.Value);
			}
			return automaterialfiles;
		}

		private string FindAutoMaterialFile(string name)
		{
			int slash = name.LastIndexOf('/');
			KeyValuePair<string, bool> file;
			return AutoMaterialFiles().TryGetValue(name.Substring(0, slash + 1) + Path.GetFileNameWithoutExtension(name.Substring(slash + 1)), out file) ? file.Key : null;
		}

		// UZDoom's light model for a definition, from the layers whose images exist: its GLDEFS parser drops a missing one
		private MaterialModel LayerModel(GldefsMaterial material, UserShaderDialect dialect)
		{
			if(dialect != UserShaderDialect.UZDoom) return MaterialModel.Default;
			return MaterialModels.Select(MaterialLayerExists(material, "normal"), MaterialLayerExists(material, "specular"),
				MaterialLayerExists(material, "metallic"), MaterialLayerExists(material, "roughness"), MaterialLayerExists(material, "ao"), dialect);
		}

		// Checks without loading; a missing image warns once
		private bool MaterialLayerExists(GldefsMaterial material, string layer)
		{
			string path;
			if(!material.Layers.TryGetValue(layer, out path) || string.IsNullOrEmpty(path)) return false;
			ImageData image;
			if(materialimages.TryGetValue(path, out image)) return image != null;
			string filename;
			return FindMaterialImage(path, out filename) >= 0 || LoadMaterialImage(path) != null;
		}

		// The container index holding a material image, last container first, or -1
		private int FindMaterialImage(string path, out string filename)
		{
			for(int i = containers.Count - 1; i >= 0; i--)
			{
				var reader = containers[i] as PK3StructuredReader;
				filename = reader == null ? path : reader.FindMaterialFile(path, false);
				if(filename != null && containers[i].FileExists(filename)) return i;
			}
			filename = null;
			return -1;
		}

		private void ClearMaterialImages()
		{
			automaterialfiles = null;
			MaterialDevice.UnbindMaterialTextures();
			foreach(int slot in MaterialSlots.Live.ToList()) ReleaseMaterialSlot((ShaderName)slot);
			materialprograms.Clear();
			resolvedmaterials.Clear();
			resolvedwarpmaterials.Clear();
			foreach(ImageData image in materialimages.Values) if(image != null) image.Dispose();
			materialimages.Clear();
		}

		internal ResolvedMaterial GetMaterial(ImageData image, bool animate = false)
		{
			WarpInfo? warpinfo = !string.IsNullOrEmpty(General.Map.Config.DecorateGames) || General.Map.Config.BaseGame == GameType.HEXEN ? GetWarp(image) : null;
			WarpInfo? warp = animate ? warpinfo : null;
			var cache = warp.HasValue ? resolvedwarpmaterials : resolvedmaterials;
			ResolvedMaterial resolved;
			if(cache.TryGetValue(image, out resolved)) return resolved;
			GldefsMaterial definition;
			if(!materials.TryGetValue(image, out definition) && GldefsMaterial.IsGZDoom(General.Map.Config.MaterialEngineName))
			{
				AddAutoMaterials(image);
				materials.TryGetValue(image, out definition);
			}
			if(warp.HasValue)
			{
				UserShaderDialect dialect = UserShaderBuilder.WarpDialect(General.Map.Config.MaterialEngineName);
				UserShaderProgram program;
				materialprograms.TryGetValue(UserShaderBuilder.WarpKey(warp.Value.Style, dialect), out program);
				resolved = new ResolvedMaterial { Definition = new GldefsMaterial { Speed = (float)warp.Value.Speed },
					Brightmap = dialect == UserShaderDialect.Zandronum || definition == null ? null : LoadMaterialImage(definition.Brightmap),
					Textures = new ImageData[0], Program = program };
			}
			else if(definition != null)
			{
				UserShaderDialect dialect = UserShaderBuilder.Dialect(General.Map.Config.MaterialEngineName);
				resolved = new ResolvedMaterial { Definition = definition, Brightmap = LoadMaterialImage(definition.Brightmap),
					Textures = definition.Textures.Select(pair => LoadMaterialImage(pair.Value)).ToArray() };
				// Zandronum has no layered materials, so its layers stay metadata. UZDoom gives a warped texture
				// none either, animated or not. Only the layers the model samples are loaded.
				resolved.Model = warpinfo.HasValue ? MaterialModel.Default : LayerModel(definition, dialect);
				if(resolved.Model != MaterialModel.Default) resolved.Normal = LoadMaterialLayer(definition, "normal");
				if(resolved.Model == MaterialModel.Specular) resolved.Specular = LoadMaterialLayer(definition, "specular");
				if(resolved.Model == MaterialModel.Pbr)
				{
					resolved.Metallic = LoadMaterialLayer(definition, "metallic");
					resolved.Roughness = LoadMaterialLayer(definition, "roughness");
					resolved.Ao = LoadMaterialLayer(definition, "ao");
				}
				UserShaderProgram program = null;
				if(!string.IsNullOrEmpty(definition.Shader) && MaterialModels.ShaderApplies(definition, resolved.Model, dialect))
					materialprograms.TryGetValue(UserShaderBuilder.Key(definition, dialect, resolved.Model), out program);
				resolved.Program = program;
				if(resolved.Model != MaterialModel.Default) materialprograms.TryGetValue(UserShaderBuilder.LayeredKey(resolved.Model), out resolved.LayeredProgram);
			}
			cache[image] = resolved;
			return resolved;
		}

		private ImageData LoadMaterialLayer(GldefsMaterial definition, string layer)
		{
			string path;
			return definition.Layers.TryGetValue(layer, out path) ? LoadMaterialImage(path) : null;
		}

		private ImageData LoadMaterialImage(string path)
		{
			if(string.IsNullOrEmpty(path)) return null;
			ImageData image;
			if(materialimages.TryGetValue(path, out image)) return image;
			string filename;
			int i = FindMaterialImage(path, out filename);
			if(i >= 0)
			{
				var reader = containers[i] as PK3StructuredReader;
				image = reader == null ? new MaterialLumpImage(containers[i], filename) : reader.CreateMaterialImage(filename);
				image.AllowUnload = false;
				image.UsedInMap = true;
				image.UseColorCorrection = false;
				materialimages[path] = image;
				QueueLoadImage(image);
				return image;
			}
			materialimages[path] = null;
			General.ErrorLogger.Add(ErrorType.Warning, "Material image not found: " + path);
			return null;
		}

		private void SplitMaterialImageIdentities()
		{
			if(!GldefsMaterial.IsGZDoom(General.Map.Config.MaterialEngineName)) return;
			foreach(ImageData image in textures.Values.Concat(flats.Values).Distinct())
			{
				if(!image.HasLongName || !(image is PK3FileImage || image is FileImage)) continue;
				ImageData copy;
				if(image.AnimationSource is PK3Reader) copy = new PK3FileImage((PK3Reader)image.AnimationSource, image.FilePathName, image.AnimationUseType == 1, true);
				else if(image.AnimationSource is DirectoryReader) copy = new FileImage(image.ShortName, image.FilePathName, image.AnimationUseType == 1);
				else continue;
				shortmaterialimages[image] = copy;
				copy.AnimationSource = image.AnimationSource;
				copy.AnimationUseType = image.AnimationUseType;
				int key;
				if(animationkeys.TryGetValue(image, out key))
				{
					animationkeys.Remove(image);
					animationkeys[copy] = key;
					animationimages[key] = copy;
				}
				MaterialImageRegistration registration;
				if(materialregistrations.TryGetValue(image, out registration))
				{
					materialregistrations.Remove(image);
					materialregistrations[copy] = registration;
				}
			}
		}

		private ImageData MaterialImageIdentity(ImageData image, long requested)
		{
			ImageData copy;
			return requested != image.LongName && shortmaterialimages != null && shortmaterialimages.TryGetValue(image, out copy) ? copy : image;
		}

		private ImageData GetFullMaterialImage(string path)
		{
			ImageData image;
			if(fullmaterialimages.TryGetValue(path, out image)) return image;
			for(int i = containers.Count - 1; i >= 0; i--)
			{
				var reader = containers[i] as PK3StructuredReader;
				string filename = reader == null ? null : reader.FindMaterialFile(path, false);
				if(filename == null) continue;
				image = reader.CreateMaterialImage(filename);
				image.AnimationSource = reader;
				image.AnimationUseType = 2;
				image.AllowUnload = false;
				fullmaterialimages[path] = image;
				return image;
			}
			fullmaterialimages[path] = null;
			return null;
		}

		private ImageData FindMaterialTarget(GldefsMaterial definition)
		{
			return FindMaterialTargetIn(definition, new MaterialTargetIndex(this), null);
		}

		// Container sprite probes and registration candidates for one GLDEFS commit; never kept past it
		private sealed class MaterialTargetIndex
		{
			private readonly DataManager data;
			private readonly Func<string, bool>[] probes;
			private Dictionary<string, List<ImageData>> candidates;

			internal MaterialTargetIndex(DataManager data)
			{
				this.data = data;
				probes = new Func<string, bool>[data.containers.Count];
			}

			// Built on first use, so a commit without definitions pays nothing
			private void BuildCandidates()
			{
				candidates = new Dictionary<string, List<ImageData>>(StringComparer.OrdinalIgnoreCase);
				var groups = new Dictionary<string, List<ImageData>>(StringComparer.OrdinalIgnoreCase);
				foreach(ImageData image in data.materialregistrations.Keys)
				{
					AddCandidate(groups, image.ShortName, image);
					if(!string.Equals(image.Name, image.ShortName, StringComparison.OrdinalIgnoreCase)) AddCandidate(groups, image.Name, image);
				}
				foreach(KeyValuePair<string, List<ImageData>> group in groups)
					candidates.Add(group.Key, data.SortMaterialCandidates(group.Value));
			}

			private static void AddCandidate(Dictionary<string, List<ImageData>> groups, string key, ImageData image)
			{
				if(key == null) return;
				List<ImageData> list;
				if(!groups.TryGetValue(key, out list)) groups.Add(key, list = new List<ImageData>());
				list.Add(image);
			}

			internal bool SpriteExists(int container, string name)
			{
				if(probes[container] == null) probes[container] = data.containers[container].CreateSpriteProbe();
				return probes[container](name);
			}

			// A copy, since the caller inserts the sprite into it
			internal List<ImageData> Candidates(string name)
			{
				if(candidates == null) BuildCandidates();
				List<ImageData> list;
				return candidates.TryGetValue(name, out list) ? new List<ImageData>(list) : new List<ImageData>();
			}
		}

		// Newest first: resource, source, use type (full material paths above textures), registration order
		private List<ImageData> SortMaterialCandidates(IEnumerable<ImageData> images)
		{
			return images.OrderByDescending(image => materialregistrations[image].Resource).ThenByDescending(image => materialregistrations[image].Source)
				.ThenByDescending(image => image.AnimationUseType == 2 ? 3 : image.AnimationUseType).ThenByDescending(image => materialregistrations[image].Order).ToList();
		}

		private ImageData FindMaterialTargetIn(GldefsMaterial definition, MaterialTargetIndex index, MaterialTargetTiming timing)
		{
			bool gzdoom = GldefsMaterial.IsGZDoom(General.Map.Config.MaterialEngineName);
			if(timing != null) timing.Definitions++;
			if(definition.Name.Contains("/"))
			{
				if(timing != null) { timing.FullPaths++; timing.FullPath.Start(); }
				ImageData exact = textures.Values.Concat(flats.Values).FirstOrDefault(image => string.Equals(image.Name.Replace('\\', '/'), definition.Name, StringComparison.OrdinalIgnoreCase));
				ImageData result = exact ?? (gzdoom ? GetFullMaterialImage(definition.Name) : null);
				if(timing != null) timing.FullPath.Stop();
				return result;
			}
			ImageData sprite = null;
			if(timing != null) timing.SpriteProbe.Start();
			int spritereader = -1;
			for(int i = containers.Count - 1; i >= 0 && spritereader < 0; i--)
			{
				long start = timing != null ? timing.SpriteProbe.ElapsedTicks : 0;
				if(index.SpriteExists(i, definition.Name)) spritereader = i;
				if(timing != null) timing.ContainerProbe[i] += (timing.SpriteProbe.ElapsedTicks - start) * 1000.0 / Stopwatch.Frequency;
			}
			if(timing != null) { timing.SpriteProbe.Stop(); timing.SpriteImage.Start(); }
			if(spritereader >= 0)
			{
				sprite = GetSpriteImage(definition.Name);
				if(timing != null) timing.SpriteHits++;
			}
			if(timing != null) { timing.SpriteImage.Stop(); timing.Registration.Start(); }
			List<ImageData> candidates = index.Candidates(definition.Name);
			if(sprite != null)
			{
				int position = candidates.FindIndex(image => materialregistrations[image].Resource < spritereader || (materialregistrations[image].Resource == spritereader && image.AnimationUseType != 2));
				candidates.Insert(position < 0 ? candidates.Count : position, sprite);
			}
			ImageData target = GldefsMaterial.SelectTarget(candidates, definition.Target, gzdoom && definition.Overridable);
			if(timing != null) timing.Registration.Stop();
			return target;
		}

		//mxd. This updates mapinfo class only
		internal void ReloadMapInfoPartial()
		{
			LoadMapInfo(out _, out _);
		}

		//mxd. This loads (Z)MAPINFO
		private void LoadMapInfo(out Dictionary<int, string> spawnnums, out Dictionary<int, string> doomednums)
		{
			MapinfoParser parser = new MapinfoParser { OnInclude = ParseFromLocation };

			// Parse mapinfo 
			foreach(DataReader dr in containers)
			{
				currentreader = dr;
				IEnumerable<TextResourceData> streams = dr.GetMapinfoData();

				foreach(TextResourceData data in streams)
				{
					// Parse the data
					parser.Parse(data, General.Map.Options.LevelName, false);

					//MAPINFO lumps are interdependable. Can't carry on...
					if(parser.HasError)
					{
						parser.LogError();
						break;
					}
				}
			}
			
			if(!parser.HasError)
			{
				// Store parsed data
				spawnnums = parser.SpawnNums;
				doomednums = parser.DoomEdNums;
				mapinfo = parser.MapInfo;
			}
			else
			{
				// No nulls allowed!
				spawnnums = new Dictionary<int, string>();
				doomednums = new Dictionary<int, string>();
				mapinfo = new MapInfo();
			}

			//mxd. Add to text resources collection
			scriptresources[parser.ScriptType] = new HashSet<ScriptResource>(parser.ScriptResources.Values);
			currentreader = null;
		}

		private void ParseFromLocation(ZDTextParser parser, string location, bool clearerrors)
		{
			if(currentreader.IsSuspended) throw new Exception("Data reader is suspended");
			parser.Parse(new TextResourceData(currentreader, currentreader.LoadFile(location), location, true), clearerrors);
		}

		// ParseFromLocation for GLDEFS: overlays apply, and a virtual file (no reader) includes from the containers, last first
		private void ParseGldefsInclude(GldefsParser parser, string location, bool clearerrors, DataReader reader, ICollection<MaterialSourceId> current)
		{
			for(int i = containers.Count - 1; i >= 0 && reader == null; i--)
				if(containers[i].FileExists(location)) reader = containers[i];
			if(reader == null)
			{
				// No stream: the parser reports "Unable to load" against the including file
				parser.Parse(new TextResourceData(null, new DataLocation(), location), clearerrors);
				return;
			}
			if(reader.IsSuspended) throw new Exception("Data reader is suspended");
			TextResourceData data = new TextResourceData(reader, reader.LoadFile(location), location, true);
			parser.Parse(materialoverlays != null ? materialoverlays.Substitute(data, current) : data, clearerrors);
		}

		//mxd. This loads REVERBS
		private void LoadReverbs() 
		{
			reverbs.Clear();

			// Bail out when not supported by current game configuration
			if(string.IsNullOrEmpty(General.Map.Config.DecorateGames)) return;

			ReverbsParser parser = new ReverbsParser();
			foreach(DataReader dr in containers) 
			{
				currentreader = dr;
				IEnumerable<TextResourceData> streams = dr.GetTextLumpData(ScriptType.REVERBS, false, false);
				foreach(TextResourceData data in streams) 
				{
					// Parse the data
					parser.Parse(data, true);

					// Report errors?
					if(parser.HasError) parser.LogError();
				}
			}

			//mxd. Add to text resources collection
			scriptresources[parser.ScriptType] = new HashSet<ScriptResource>(parser.ScriptResources.Values);
			currentreader = null;
			reverbs = parser.GetReverbs();
		}

		//mxd. This loads SNDINFO
		private void LoadSndInfo()
		{
			// Bail out when not supported by current game configuration
			if(string.IsNullOrEmpty(General.Map.Config.DecorateGames)) return;

			SndInfoParser parser = new SndInfoParser();
			foreach(DataReader dr in containers)
			{
				currentreader = dr;
				IEnumerable<TextResourceData> streams = dr.GetTextLumpData(ScriptType.SNDINFO, false, false);

				// Parse the data
				foreach(TextResourceData data in streams)
				{
					parser.Parse(data, true);

					// Report errors?
					if(parser.HasError) parser.LogError();
				}
			}

			// Add to text resources collection
			scriptresources[parser.ScriptType] = new HashSet<ScriptResource>(parser.ScriptResources.Values);
			currentreader = null;

			// Anything to do?
			parser.FinishSetup();
			if(parser.AmbientSounds.Count > 0)
			{
				// Update or create the main enums list
				Dictionary<int, EnumItem> configenums = new Dictionary<int, EnumItem>();
				if(General.Map.Config.Enums.ContainsKey("ambient_sounds"))
				{
					foreach(EnumItem item in General.Map.Config.Enums["ambient_sounds"])
						configenums.Add(item.GetIntValue(), item);
				}
				if(configenums.ContainsKey(0)) configenums.Remove(0);

				foreach(KeyValuePair<int, AmbientSoundInfo> group in parser.AmbientSounds)
				{
					configenums[group.Key] = new EnumItem(group.Key.ToString(), group.Value.SoundDescription);
				}

				// Store results in "ambient_sounds" enum
				EnumList newenums = new EnumList();
				newenums.AddRange(configenums.Values);
				newenums.Sort(); // Sort by ambient sound index
				newenums.Insert(0, new EnumItem("0", "None")); // Add "None" value
				General.Map.Config.Enums["ambient_sounds"] = newenums;

				// Update all ArgumentInfos...
				foreach(ThingTypeInfo info in thingtypes.Values)
				{
					foreach(ArgumentInfo ai in info.Args)
						if(ai.Enum.Name == "ambient_sounds") ai.Enum = newenums;
				}

				foreach(LinedefActionInfo info in General.Map.Config.LinedefActions.Values)
				{
					foreach(ArgumentInfo ai in info.Args)
						if(ai.Enum.Name == "ambient_sounds") ai.Enum = newenums;
				}

				// Update "Ambient Sound XX" thing names. Hardcoded for things 14001 - 14064 for now...
				for(int i = 14001; i < 14065; i++)
				{
					int ambsoundindex = i - 14000;

					// Attach AmbientSoundInfo
					if(parser.AmbientSounds.ContainsKey(ambsoundindex)) 
						thingtypes[i].AmbientSound = parser.AmbientSounds[ambsoundindex];

					// Update title
					if(configenums.ContainsKey(ambsoundindex) && thingtypes.ContainsKey(i) && !string.IsNullOrEmpty(thingtypes[i].ClassName) && thingtypes[i].ClassName.StartsWith("$AmbientSound"))
						thingtypes[i].Title += " (" + configenums[ambsoundindex] + ")";
				}
			}

			// Store collection
			ambientsounds = parser.AmbientSounds;
		}

		//mxd. This loads SNDSEQ
		private void LoadSndSeq()
		{
			// Bail out when not supported by current game configuration
			if(string.IsNullOrEmpty(General.Map.Config.DecorateGames)) return;

			SndSeqParser parser = new SndSeqParser();
			foreach(DataReader dr in containers) 
			{
				currentreader = dr;
				IEnumerable<TextResourceData> streams = dr.GetTextLumpData(ScriptType.SNDSEQ, false, false);

				// Parse the data
				foreach(TextResourceData data in streams)
				{
					parser.Parse(data, true);

					// Report errors?
					if(parser.HasError) parser.LogError();
				}
			}

			// Add to text resources collection
			scriptresources[parser.ScriptType] = new HashSet<ScriptResource>(parser.ScriptResources.Values);
			currentreader = null;
			soundsequences = parser.GetSoundSequences();
		}

		//mxd. This loads cameratextures from ANIMDEFS
		private AnimdefsParser LoadAnimdefs()
		{
			// Bail out when not supported by current game configuration
			bool cameras = !string.IsNullOrEmpty(General.Map.Config.DecorateGames);
			if(!cameras && General.Map.Config.BaseGame != GameType.HEXEN) return null;

			AnimdefsParser parser = new AnimdefsParser();
			foreach(DataReader dr in containers)
			{
				currentreader = dr;
				IEnumerable<TextResourceData> streams = dr.GetTextLumpData(ScriptType.ANIMDEFS, false, false);

				// Parse the data
				foreach(TextResourceData data in streams)
				{
					parser.Parse(data, true);

					// Report errors?
					if(parser.HasError) parser.LogError();

					// Create images
					foreach(var g in parser.CameraTextures)
					{
						if(!cameras) break;
						// Grab a local copy
						CameraTextureData camtexdata = g.Value;

						// Apply texture size override?
						if(!camtexdata.FitTexture)
						{
							long longname = Lump.MakeLongName(camtexdata.Name);

							if(textures.ContainsKey(longname))
							{
								camtexdata.ScaleX = (float)textures[longname].Width / camtexdata.Width;
								camtexdata.ScaleY = (float)textures[longname].Height / camtexdata.Height;
							}
							else if(flats.ContainsKey(longname))
							{
								camtexdata.ScaleX = (float)flats[longname].Width / camtexdata.Width;
								camtexdata.ScaleY = (float)flats[longname].Height / camtexdata.Height;
							}
						}

						// Create texture
						CameraTextureImage camteximage = new CameraTextureImage(camtexdata);

						// Add to flats and textures
						texturenames.Add(camteximage.Name);
						flatnames.Add(camteximage.Name);

						//TODO: Do cameratextures override stuff like this?..
						textures[camteximage.LongName] = camteximage;
						flats[camteximage.LongName] = camteximage;

                        // Add to container's texture set
                        currentreader.TextureSet.AddFlat(camteximage);
						currentreader.TextureSet.AddTexture(camteximage);
					}
				}
			}

			//mxd. Add to text resources collection
			scriptresources[parser.ScriptType] = new HashSet<ScriptResource>(parser.ScriptResources.Values);
			currentreader = null;
			return parser;
		}

		private void RecordAnimationImages(IEnumerable<ImageData> images, DataReader container, IEnumerable<ImageData> effectiveimages)
		{
			if(images == null) return;
			int resource = containers.IndexOf(container);
			var archive = container as PK3StructuredReader;
			var effective = (effectiveimages ?? Enumerable.Empty<ImageData>()).ToLookup(image => image.LongName);
			foreach(ImageData image in images)
			{
				if(animationkeys.ContainsKey(image)) continue;
				int key = animationimages.Count;
				animationkeys[image] = key;
				animationimages[key] = image;
				animationorder.Register(key, image.AnimationSource, image.AnimationUseType);
				// Keep other namespaces for TryAny, but not an exact-name/type registration the reader shadowed.
				ImageData winner = effective[image.LongName].LastOrDefault(value => value.AnimationUseType == image.AnimationUseType);
				// PK3 geometry lookup gives embedded WADs priority over its own entries, later WADs first.
				int source = archive == null ? 0 : archive.Wads.IndexOf(image.AnimationSource as WADReader) + 1;
				if(winner == null || winner == image) materialregistrations[image] = new MaterialImageRegistration { Resource = resource, Source = source, Order = key };
			}
		}

		// True when the image is a frame of an ANIMATED or ANIMDEFS sequence
		internal bool IsAnimated(ImageData image)
		{
			int key;
			return image != null && animator != null && animationkeys.TryGetValue(image, out key) && animator.SequenceOf(key) != null;
		}

		// Switch textures as the engine finds them: its own list for the base game, matching ANIMDEFS switch blocks and the last SWITCHES lump
		private void LoadSwitches(AnimdefsParser parser)
		{
			switchtextures.Clear();
			string game = General.Map.Config.BaseGame == GameType.CHEX ? GameType.DOOM : General.Map.Config.BaseGame;
			switchtextures.UnionWith(SwitchesLump.LoadDefaults(game));
			if(parser != null)
				foreach(AnimdefsSwitch block in parser.Switches)
					if(block.Game == null || GameType.BlockMatches(block.Game, General.Map.Config.BaseGame)) switchtextures.UnionWith(block.Names);
			List<string> lump = null;
			foreach(DataReader reader in containers)
			{
				using(Stream stream = reader.GetSwitchesData())
				{
					if(stream == null) continue;
					using(var data = new MemoryStream())
					{
						stream.CopyTo(data);
						lump = SwitchesLump.Parse(data.ToArray(), message => General.ErrorLogger.Add(ErrorType.Warning, reader.Location.GetDisplayName() + ": " + message));
					}
				}
			}
			if(lump != null) switchtextures.UnionWith(lump);
		}

		// True when the engine treats a wall texture of this name as a switch
		internal bool IsSwitchTexture(string name) { return !string.IsNullOrEmpty(name) && switchtextures.Contains(name); }

		// Every LOADACS lump's names, in container (load) order; a reader's are read once while it stays loaded
		internal List<string> GetLoadAcsNames(ZDoom.Scripting.AcsLibraryCache cache)
		{
			List<string> names = new List<string>();
			if(containers == null) return names;
			foreach(DataReader container in containers)
			{
				DataReader reader = container;
				// One broken resource keeps the others' names
				try { names.AddRange(cache.LoadAcsNames(reader.Serial, lumpfilterkey, () => ReadLoadAcsNames(reader))); }
				catch(Exception e) { General.WriteLogLine("ACS libraries: LOADACS in " + reader.Location.GetDisplayName() + " could not be read: " + e.Message); }
			}
			return names;
		}

		private static List<string> ReadLoadAcsNames(DataReader reader)
		{
			List<string> names = new List<string>();
			foreach(TextResourceData trd in reader.GetLoadAcsData())
			{
				if(trd.Stream == null) continue;
				trd.Stream.Position = 0;
				using(StreamReader text = new StreamReader(trd.Stream, System.Text.Encoding.ASCII, false, 1024, true))
					names.AddRange(ZDoom.Scripting.AcsLibraries.ParseLoadAcs(text.ReadToEnd()));
			}
			return names;
		}

		// A compiled ACS library by lump name, parsed; the last-loaded container that has it wins
		internal ZDoom.Scripting.AcsLibraryLookup ResolveAcsLibrary(ZDoom.Scripting.AcsLibraryCache cache, string lumpname)
		{
			if(containers == null) return ZDoom.Scripting.AcsLibraryLookup.NotFound;
			for(int i = containers.Count - 1; i >= 0; i--)
			{
				DataReader reader = containers[i];
				ZDoom.Scripting.AcsLibraryLookup lookup = cache.Resolve(reader.Serial, lumpfilterkey, lumpname, () => ReadAcsLibrary(reader, lumpname));
				if(lookup.Found) return lookup;
			}
			return ZDoom.Scripting.AcsLibraryLookup.NotFound;
		}

		private static byte[] ReadAcsLibrary(DataReader reader, string lumpname)
		{
			using(Stream stream = reader.GetAcsLibraryData(lumpname))
			{
				if(stream == null) return null;
				using(MemoryStream data = new MemoryStream())
				{
					stream.CopyTo(data);
					return data.ToArray();
				}
			}
		}

		// Serials of the containers whose files can't change while loaded (as the reader pool reuses), for per-reader caches
		internal List<long> ReusableContainerSerials()
		{
			List<long> serials = new List<long>();
			if(containers == null) return serials;
			foreach(DataReader reader in containers)
				if(ResourceReaderPool.IsReusable(reader, General.Map != null ? General.Map.FilePathName : null)) serials.Add(reader.Serial);
			return serials;
		}

		private void ReplaceAnimationImage(ImageData original, ImageData replacement)
		{
			int key;
			if(!animationkeys.TryGetValue(original, out key)) return;
			replacement.AnimationSource = original.AnimationSource;
			replacement.AnimationUseType = original.AnimationUseType;
			MaterialImageRegistration registration;
			if(materialregistrations.TryGetValue(original, out registration))
			{
				materialregistrations.Remove(original);
				materialregistrations[replacement] = registration;
			}
			animationkeys[replacement] = key;
			animationimages[key] = replacement;
		}

		private ImageData FindAnimationImage(string name, bool texture, bool any)
		{
			ImageData image = texture ? GetTextureImage(name) : GetFlatImage(name);
			if(any && image == unknownimage) image = texture ? GetFlatImage(name) : GetTextureImage(name);
			if(!any && image != unknownimage && (image.AnimationUseType == 1) == texture) return unknownimage;
			// Full-path pics are independent of the short-name slot used by ranges and numbered frames.
			if(any && name.Contains("/") && image != unknownimage && !animationkeys.ContainsKey(image))
			{
				int key = animationimages.Count;
				animationkeys[image] = key;
				animationimages[key] = image;
			}
			return image;
		}

		private void LoadAnimations(AnimdefsParser parser)
		{
			List<AnimatedEntry> entries = null;
			foreach(DataReader reader in containers)
			{
				using(Stream stream = reader.GetAnimatedData())
				{
					if(stream == null) continue;
					using(var data = new MemoryStream())
					{
						stream.CopyTo(data);
						entries = AnimatedLump.Parse(data.ToArray(), message => General.ErrorLogger.Add(ErrorType.Warning, reader.Location.GetDisplayName() + ": " + message));
					}
				}
			}
			if(entries == null)
			{
				string engine = General.Map.Config.MaterialEngineName.ToLowerInvariant();
				string table = engine == "zandronum" || engine == "zdaemon" ? "zandronum" : General.Map.Config.BaseGame;
				entries = AnimatedLump.LoadDefaults(table == GameType.CHEX ? GameType.DOOM : table);
			}
			AddAnimatedEntries(entries);
			if(parser == null) return;
			AnimationType type;
			foreach(AnimdefsAnimation animation in parser.Animations)
			{
				Action<string> warning = message => General.ErrorLogger.Add(ErrorType.Warning, "ANIMDEFS " + animation.Source + ", line " + (animation.Line + 1) + ": " + message);
				ImageData image = FindAnimationImage(animation.Name, animation.IsTexture, true);
				int basekey;
				if(image == unknownimage || !animationkeys.TryGetValue(image, out basekey))
				{
					if(!animation.Optional) warning("Can't find " + animation.Name);
					continue;
				}
				var frames = new List<int>();
				foreach(AnimdefsFrame frame in animation.Frames)
				{
					int? key = null;
					if(frame.Number.HasValue) key = animationorder.Frame(basekey, frame.Number.Value);
					else
					{
						ImageData target = FindAnimationImage(frame.Name, animation.IsTexture, true);
						int targetkey;
						if(target != unknownimage && animationkeys.TryGetValue(target, out targetkey)) key = targetkey;
					}
					if(!key.HasValue) { warning("Unknown texture " + (frame.Name ?? frame.Number.ToString())); break; }
					frames.Add(key.Value);
				}
				if(frames.Count != animation.Frames.Count) continue;
				if(animation.Kind == AnimationKind.Range)
				{
					bool backward;
					int[] range = animationorder.Range(basekey, frames[0], out backward);
					if(range == null) { warning("Range frames must differ and share a resource and use type"); continue; }
					type = animation.Type;
					if(backward && type == AnimationType.Forward) type = AnimationType.Backward;
					if(backward && type == AnimationType.OscillateUp) type = AnimationType.OscillateDown;
					animator.Add(range[0], new AnimDef(range, new[] { animation.Frames[0].MinMs }, new[] { animation.Frames[0].MaxMs }, false, type), warning);
				}
				else animator.Add(basekey, new AnimDef(frames.ToArray(), animation.Frames.Select(f => f.MinMs).ToArray(), animation.Frames.Select(f => f.MaxMs).ToArray(), true, animation.Type), warning);
			}
			foreach(AnimdefsWarp warp in parser.Warps)
			{
				ImageData image = FindAnimationImage(warp.Name, warp.IsTexture, true);
				if(image != unknownimage) SetWarp(image, warp.Style, warp.Speed);
			}
		}

		internal void AddAnimatedEntries(IEnumerable<AnimatedEntry> entries)
		{
			AnimationType type = AnimationType.Forward;
			foreach(AnimatedEntry entry in entries)
			{
				ImageData first = FindAnimationImage(entry.First, entry.IsTexture, false);
				ImageData last = FindAnimationImage(entry.Last, entry.IsTexture, false);
				if(first == unknownimage || last == unknownimage) continue;
				if(entry.Tics > 65535 && !warps.ContainsKey(first)) { SetWarp(first, 2, 1); continue; }
				int a, b;
				if(!animationkeys.TryGetValue(first, out a) || !animationkeys.TryGetValue(last, out b)) continue;
				bool backward;
				int[] frames = animationorder.Range(a, b, out backward);
				if(backward) type = AnimationType.Backward;
				if(frames == null)
				{
					General.WriteLogLine("Skipped ANIMATED range " + entry.First + " to " + entry.Last + ": frames must differ and share a resource and use type");
					continue;
				}
				int duration = (int)Math.Min(int.MaxValue, (long)entry.Tics * 1000 / 35);
				animator.Add(frames[0], new AnimDef(frames, new[] { duration }, new[] { duration }, false, type), message => General.ErrorLogger.Add(ErrorType.Warning, "ANIMATED " + entry.First + ": " + message));
			}
		}

		private void SetWarp(ImageData image, int style, double speed)
		{
			WarpInfo previous;
			warps[image] = new WarpInfo { Style = warps.TryGetValue(image, out previous) ? previous.Style : style, Speed = speed };
		}

		internal ImageData ResolveAnimatedImage(ImageData image, bool indexed)
		{
			int key;
			if(!animationkeys.TryGetValue(image, out key)) return image;
			ImageData frame = animationimages[animator.Resolve(key)];
			return frame == image || frame.IsReadyFor(indexed) ? frame : image;
		}

		internal WarpInfo? GetWarp(ImageData image)
		{
			WarpInfo warp;
			return warps.TryGetValue(image, out warp) ? (WarpInfo?)warp : null;
		}

		// Merges EMITDEFS from every resource in load order into the bake's emissive texture table
		private void LoadEmitdefs()
		{
			Action<string> warn = message => General.ErrorLogger.Add(ErrorType.Warning, "EMITDEFS " + message);
			var entries = new List<EmitdefsEntry>();
			foreach(DataReader dr in containers)
			{
				foreach(TextResourceData data in dr.GetEmitdefsData())
				{
					string text;
					data.Stream.Seek(0, SeekOrigin.Begin);
					using(StreamReader reader = new StreamReader(data.Stream, System.Text.Encoding.UTF8, true, 1024, true)) text = reader.ReadToEnd();
					string source = Path.Combine(dr.Location.GetDisplayName(), data.Filename);
					entries.AddRange(EmitdefsParser.Parse(text, source, warn));
				}
			}
			emissivetable = entries.Count == 0 ? EmissiveTable.Empty : EmissiveTable.Build(entries, CreateEmissiveResolver(), warn);
			if(emissivetable.EntryCount > 0)
				General.WriteLogLine("Loaded " + emissivetable.EntryCount + " emissive texture entries (" + emissivetable.Items.Count + " with animation frames).");
		}

		// Images are keyed by their original: a short name of a long-named image returns its split
		// material copy (MaterialImageIdentity), which must match the same entry as its full path
		internal EmissiveResolver CreateEmissiveResolver()
		{
			var originals = shortmaterialimages.ToDictionary(p => p.Value, p => p.Key);
			Func<ImageData, ImageData> original = image => { ImageData o; return originals.TryGetValue(image, out o) ? o : image; };
			return new EmissiveResolver
			{
				Resolve = (name, kind) =>
				{
					ImageData image = kind == EmissiveSurface.Walls ? GetTextureImage(name) : GetFlatImage(name);
					return image == unknownimage ? null : original(image);
				},
				Frames = image => AnimationFramesOf((ImageData)image, original),
				AutoColor = image =>
				{
					ImageColorStats stats = ((ImageData)image).ComputeFullColorStats();
					return stats.HasColor ? EmissiveTable.ScaleToFull(stats.Mean.r, stats.Mean.g, stats.Mean.b) : null;
				},
				Describe = image => ((ImageData)image).Name,
			};
		}

		// The images of the ANIMATED/ANIMDEFS sequence holding image (an original), or null.
		// The animation keys may hold split material copies, mapped back through original.
		private IEnumerable<object> AnimationFramesOf(ImageData image, Func<ImageData, ImageData> original)
		{
			int key;
			ImageData copy;
			if(animator == null) return null;
			if(!animationkeys.TryGetValue(image, out key) && !(shortmaterialimages.TryGetValue(image, out copy) && animationkeys.TryGetValue(copy, out key))) return null;
			int[] frames = animator.SequenceOf(key);
			if(frames == null) return null;
			var result = new List<object>();
			foreach(int frame in frames)
			{
				ImageData frameimage;
				if(animationimages.TryGetValue(frame, out frameimage)) result.Add(original(frameimage));
			}
			return result;
		}

		//mxd. This loads TERRAIN
		private void LoadTerrain()
		{
			// Bail out when not supported by current game configuration
			if(string.IsNullOrEmpty(General.Map.Config.DecorateGames)) return;

			TerrainParser parser = TerrainParser.LoadDefaults();
			modfloorterrain = false;
			foreach(DataReader dr in containers)
			{
				currentreader = dr;
				IEnumerable<TextResourceData> streams = dr.GetTextLumpData(ScriptType.TERRAIN, false, false);
				// A generated pack only maps its own light-baked and aligned flat names
				bool generated = dr.GetLumpNames().Contains(GeneratedManifest.LUMP_NAME, StringComparer.OrdinalIgnoreCase);

				// Parse the data
				foreach(TextResourceData data in streams)
				{
					int changes = parser.FloorChanges;
					parser.Parse(data, true);
					if(!generated && parser.FloorChanges > changes) modfloorterrain = true;

					// Report errors?
					if(parser.HasError) parser.LogError();
				}
			}

			// Add to text resources collection
			scriptresources[parser.ScriptType] = new HashSet<ScriptResource>(parser.ScriptResources.Values);
			currentreader = null;

			// Sort
			List<string> names = new List<string>(parser.TerrainNames);
			names.Sort();

			// Set as collection
			terrainnames = names.ToArray();
			floorterrains = parser.FloorTerrains;
		}

		// The terrain a TERRAIN floor line maps the flat to, or null
		internal string FloorTerrain(string name)
		{
			string terrain;
			return floorterrains != null && floorterrains.TryGetValue(name, out terrain) ? terrain : null;
		}

		// Whether a loaded resource other than a generated pack maps a flat apart from the engine table (the engine
		// archive repeats it), so a flat no mapping names has truly lost its terrain
		internal bool HasModFloorTerrain { get { return modfloorterrain; } }

		//mxd. This loads X11R6RGB
		private void LoadX11R6RGB()
		{
			X11R6RGBParser parser = new X11R6RGBParser();

			foreach(DataReader dr in containers)
			{
				currentreader = dr;
				IEnumerable<TextResourceData> streams = dr.GetTextLumpData(ScriptType.X11R6RGB, true, false);

				// Parse the data
				foreach(TextResourceData data in streams)
				{
					parser.Parse(data, true);

					// Report errors?
					if(parser.HasError) parser.LogError();
				}
			}

			// Add to text resources collection
			scriptresources[parser.ScriptType] = new HashSet<ScriptResource>(parser.ScriptResources.Values);
			currentreader = null;

			// Set as collection
			knowncolors = parser.KnownColors;
		}

		//mxd. This loads CVARINFO lumps
		private void LoadCvarInfo()
		{
			CvarInfoParser parser = new CvarInfoParser();

			foreach(DataReader dr in containers)
			{
				currentreader = dr;
				IEnumerable<TextResourceData> streams = dr.GetTextLumpData(ScriptType.CVARINFO, false, false);

				// Parse the data
				foreach(TextResourceData data in streams)
				{
					parser.Parse(data, true);

					// Report errors?
					if(parser.HasError) parser.LogError();
				}
			}

			// Add to text resources collection
			scriptresources[parser.ScriptType] = new HashSet<ScriptResource>(parser.ScriptResources.Values);
			currentreader = null;

			// Set as collection
			cvars = parser.Cvars;
		}

		//mxd. This loads LOCKDEFS lumps
		private void LoadLockDefs()
		{
			LockDefsParser parser = new LockDefsParser();

			foreach(DataReader dr in containers)
			{
				currentreader = dr;
				IEnumerable<TextResourceData> streams = dr.GetTextLumpData(ScriptType.LOCKDEFS, false, false);

				// Parse the data
				foreach(TextResourceData data in streams)
				{
					parser.Parse(data, true);

					// Report errors?
					if(parser.HasError) parser.LogError();
				}
			}

			// Add to text resources collection
			scriptresources[parser.ScriptType] = new HashSet<ScriptResource>(parser.ScriptResources.Values);
			currentreader = null;

			// Apply to the enums list?
			EnumList keys = parser.GetLockDefs();
			lockableactions = new Dictionary<int, int>();
			if(keys.Count > 0)
			{
				keys.Sort((a, b) => a.Title.CompareTo(b.Title));
				keys.Insert(0, new EnumItem("0", "None"));
				General.Map.Config.Enums["keys"] = keys;
				
				// Update all ArgumentInfos...
				foreach(ThingTypeInfo info in thingtypes.Values)
				{
					foreach(ArgumentInfo ai in info.Args)
						if(ai.Enum.Name == "keys") ai.Enum = General.Map.Config.Enums["keys"];
				}

				foreach(LinedefActionInfo info in General.Map.Config.LinedefActions.Values)
				{
					for(int i = 0; i < info.Args.Length; i++)
					{
						if(info.Args[i].Enum.Name == "keys")
						{
							info.Args[i].Enum = General.Map.Config.Enums["keys"];
							lockableactions[info.Index] = i;
						}
					}
				}

				// Also store lock colors
				lockcolors = parser.MapColors;
			}
			else
			{
				lockcolors = new Dictionary<int, PixelColor>();
			}
		}

		/// <summary>
		/// Load DECALDEF decal definitions
		/// </summary>
		private void LoadDecalDefs()
		{
			// Bail out when not supported by current game configuration
			if (string.IsNullOrEmpty(General.Map.Config.DecorateGames)) return;

			DecalDefsParser parser = new DecalDefsParser();

			foreach(DataReader dr in containers)
			{
				currentreader = dr; // Why?
				IEnumerable<TextResourceData> streams = dr.GetTextLumpData(ScriptType.DECALDEF, false, false);

				// Parse the data
				foreach(TextResourceData data in streams)
				{
					parser.Parse(data, true);

					// Report errors?
					if (parser.HasError) parser.LogError();
				}
			}

			currentreader = null; // Why?

			if(parser.Decals.Count > 0)
			{
				// Update or create the main enums list
				Dictionary<int, EnumItem> configenums = new Dictionary<int, EnumItem>();
				if (General.Map.Config.Enums.ContainsKey("decals"))
				{
					foreach (EnumItem item in General.Map.Config.Enums["decals"])
						configenums.Add(item.GetIntValue(), item);
				}
				if (configenums.ContainsKey(0)) configenums.Remove(0);

				foreach (KeyValuePair<int, DecalInfo> group in parser.GetDecalDefsById())
				{
					configenums[group.Key] = new EnumItem(group.Key.ToString(), group.Value.Description);
				}

				// Store results in "decals" enum
				EnumList newenums = new EnumList();
				newenums.AddRange(configenums.Values);
				newenums.Sort();
				newenums.Insert(0, new EnumItem("0", "None"));
				General.Map.Config.Enums["decals"] = newenums;

				// Update all ArgumentInfos...
				foreach (ThingTypeInfo info in thingtypes.Values)
				{
					foreach (ArgumentInfo ai in info.Args)
						if (ai.Enum.Name == "decals") ai.Enum = newenums;
				}
			}
		}

		//mxd. This collects ZDoom text lumps, which are not used by the editor anywhere outside the Script Editor
		private void LoadExtraTextLumps()
		{
			Dictionary<ScriptType, bool> extralumptypes = new Dictionary<ScriptType, bool> // <script type, singular>
			{
				{ ScriptType.MENUDEF, true },
				{ ScriptType.SBARINFO, true }, //TODO: SBARINFO supports #include
				{ ScriptType.GAMEINFO, true },
				{ ScriptType.KEYCONF, true },
				{ ScriptType.FONTDEFS, true },
				//TODO: load/create SCRIPTS and DIALOG here?
			};

			foreach(KeyValuePair<ScriptType, bool> group in extralumptypes)
			{
				HashSet<ScriptResource> resources = new HashSet<ScriptResource>();
				foreach(DataReader dr in containers)
				{
					currentreader = dr;
					IEnumerable<TextResourceData> streams = dr.GetTextLumpData(group.Key, group.Value, false);

					// Add text tesources
					foreach(TextResourceData data in streams) resources.Add(new ScriptResource(data, group.Key));
				}

				// Add to collection
				if(resources.Count > 0) scriptresources[group.Key] = resources;
			}
		}

		//mxd
		internal TextResourceData GetTextResourceData(string name) 
		{
			// Filesystem path?
			try
			{
				if (Path.IsPathRooted(name))
				{
					if (File.Exists(name))
					{
						DataLocation location = new DataLocation { location = name, type = DataLocation.RESOURCE_DIRECTORY };
						return new TextResourceData(File.OpenRead(name), location, name);
					}

					return null;
				}
			}
			catch (ArgumentException)
			{
				// File and/or path contained illegal characters
				return null;
			}

			// Search in resources
			for(int i = containers.Count - 1; i >= 0; i--)
			{
				if(containers[i].FileExists(name))
					return new TextResourceData(containers[i], containers[i].LoadFile(name), name, true);
			}

			return null;
		}

#endregion

#region ================== Tools

		// This finds the first IWAD or IPK3 resource
		// Returns false when not found
		public bool FindFirstIWAD(out DataLocation result)
		{
			DataReader dr = FindFirstIWADReader();
			result = (dr != null ? dr.Location : new DataLocation());
			return (dr != null);
		}

		// This finds the first IWAD or IPK3 container, else null
		private DataReader FindFirstIWADReader()
		{
			// Go for all data containers
			foreach(DataReader dr in containers)
			{
				// Container is a WAD file?
				if(dr is WADReader)
				{
					// Check if it is an IWAD
					WADReader wr = dr as WADReader;
					if(wr.IsIWAD) return wr;
				}
				else if(dr is PK3Reader)
				{
					PK3Reader pk3r = dr as PK3Reader;
					if(pk3r.GetIWadInfos().Count == 1) return pk3r;
				}
			}

			// No IWAD found
			return null;
		}

		// Applies the engine's filter/<name>/ rules (LumpFilters) to every PK3 and directory container
		private void ApplyLumpFilters()
		{
			// Each loaded IWADINFO in load order, then UZDoom's stock table, so a mod's IWADINFO can't hide the stock IWADs
			List<IWadInfo> table = new List<IWadInfo>();
			foreach(DataReader dr in containers) table.AddRange(dr.GetIWadInfos());
			table.AddRange(LumpFilters.GetBundledIWadInfos());

			// An IPK3 with one IWADINFO entry names it (d_iwad.cpp CheckIWADInfo); only a WAD IWAD is scanned
			DataReader iwadreader = FindFirstIWADReader();
			IWadInfo iwad = null;
			if(iwadreader is PK3Reader) iwad = iwadreader.GetIWadInfos()[0];
			else if(iwadreader != null) iwad = LumpFilters.IdentifyIWad(iwadreader.GetIWadScanNames(), table);

			string game = (iwad != null ? LumpFilters.GameFromBaseGame(iwad.Game) : null) ?? LumpFilters.GameFromBaseGame(General.Map.Config.BaseGame);
			List<string> names = LumpFilters.BuildFilterNames(game, (iwad != null ? iwad.AutoName : null));
			lumpfilterkey = "on:" + string.Join("|", names);

			foreach(DataReader dr in containers)
				if(dr is PK3StructuredReader) ((PK3StructuredReader)dr).ApplyLumpFilters(names);

			General.WriteLogLine("Lump filters: " + string.Join(", ", names) + (iwad != null
				? " (IWAD \"" + iwadreader.Location.GetDisplayName() + "\" identified as \"" + iwad.Name + "\")"
				: " (no IWAD identified)"));
		}

		private void LogTextureSets()
		{
			int filtercount = 0, exact = 0, prefix = 0, pattern = 0;
			foreach(MatchingTextureSet ms in texturesets)
			{
				foreach(string filter in ms.Filters)
				{
					string literal;
					switch(MatchingTextureSet.ClassifyFilter(filter, out literal))
					{
						case MatchingTextureSet.FilterKind.Exact: exact++; break;
						case MatchingTextureSet.FilterKind.Prefix: prefix++; break;
						default: pattern++; break;
					}
					filtercount++;
				}
			}

			General.WriteLogLine("Texture sets: " + texturesets.Count + " sets, " + filtercount + " filters (" +
				exact + " exact, " + prefix + " prefix, " + pattern + " pattern)");
			foreach(MatchingTextureSet ms in texturesets)
			{
				General.WriteLogLine("Texture set \"" + ms.Name + "\": " + ms.Textures.Count + " textures, " +
					ms.Flats.Count + " flats, hash " + ms.MembershipHash().ToString("x8"));
			}
		}

		// This signals the background thread to update the
		// used-in-map status on all textures and flats
		public void UpdateUsedTextures()
		{
			UpdateUsedTextures(null);
		}

		internal void UpdateUsedTextures(StageTimer timing)
		{
            var usedtextures = new Dictionary<long, bool>();
            var usedflats = new Dictionary<long, bool>();

            if (General.Map.Config.MixTexturesFlats)
			{
				// Go through the map to find the used textures
				foreach(Sidedef sd in General.Map.Map.Sidedefs)
				{
					// Add used textures to dictionary
					if(sd.LongHighTexture != MapSet.EmptyLongName)
					{
						usedtextures[sd.LongHighTexture] = true;

						//mxd. Part of long name support shennanigans
						if(texturenamesshorttofull.ContainsKey(sd.LongHighTexture))
							usedtextures[texturenamesshorttofull[sd.LongHighTexture]] = true;
					}
					if(sd.LongMiddleTexture != MapSet.EmptyLongName)
					{
						usedtextures[sd.LongMiddleTexture] = true;

						//mxd. Part of long name support shennanigans
						if(texturenamesshorttofull.ContainsKey(sd.LongMiddleTexture))
							usedtextures[texturenamesshorttofull[sd.LongMiddleTexture]] = true;
					}
					if(sd.LongLowTexture != MapSet.EmptyLongName)
					{
						usedtextures[sd.LongLowTexture] = true;

						//mxd. Part of long name support shennanigans
						if(texturenamesshorttofull.ContainsKey(sd.LongLowTexture))
							usedtextures[texturenamesshorttofull[sd.LongLowTexture]] = true;
					}
				}

				// Go through the map to find the used flats
				foreach(Sector s in General.Map.Map.Sectors)
				{
					// Add used flats to dictionary
					usedtextures[s.LongFloorTexture] = false;
					usedtextures[s.LongCeilTexture] = false;

					//mxd. Part of long name support shennanigans
					if(flatnamesshorttofull.ContainsKey(s.LongFloorTexture))
						usedtextures[flatnamesshorttofull[s.LongFloorTexture]] = false;
					if(flatnamesshorttofull.ContainsKey(s.LongCeilTexture))
						usedtextures[flatnamesshorttofull[s.LongCeilTexture]] = false;
				}
			}
			else
			{

				// Go through the map to find the used textures
				foreach(Sidedef sd in General.Map.Map.Sidedefs)
				{
					// Add used textures to dictionary
					if(sd.LongHighTexture != MapSet.EmptyLongName)
					{
						usedtextures[sd.LongHighTexture] = true;

						//mxd. Part of long name support shennanigans
						if(texturenamesshorttofull.ContainsKey(sd.LongHighTexture))
							usedtextures[texturenamesshorttofull[sd.LongHighTexture]] = true;
					}
					if(sd.LongMiddleTexture != MapSet.EmptyLongName)
					{
						usedtextures[sd.LongMiddleTexture] = true;

						//mxd. Part of long name support shennanigans
						if(texturenamesshorttofull.ContainsKey(sd.LongMiddleTexture))
							usedtextures[texturenamesshorttofull[sd.LongMiddleTexture]] = true;
					}
					if(sd.LongLowTexture != MapSet.EmptyLongName)
					{
						usedtextures[sd.LongLowTexture] = true;

						//mxd. Part of long name support shennanigans
						if(texturenamesshorttofull.ContainsKey(sd.LongLowTexture))
							usedtextures[texturenamesshorttofull[sd.LongLowTexture]] = true;
					}
				}

				// Go through the map to find the used flats
				foreach(Sector s in General.Map.Map.Sectors)
				{
					// Add used flats to dictionary
					usedflats[s.LongFloorTexture] = false;
					usedflats[s.LongCeilTexture] = false;

					//mxd. Part of long name support shennanigans
					if(flatnamesshorttofull.ContainsKey(s.LongFloorTexture))
						usedflats[flatnamesshorttofull[s.LongFloorTexture]] = false;
					if(flatnamesshorttofull.ContainsKey(s.LongCeilTexture))
						usedflats[flatnamesshorttofull[s.LongCeilTexture]] = false;
				}
			}
			timing?.Mark("used textures map scan");

			// Notify the background thread that it needs to update the images
			if(General.Map.Config.MixTexturesFlats)
			{
				// Set used on all textures
				foreach(KeyValuePair<long, ImageData> i in textures)
				{
                    if (i.Value.LoadFailed)
                        continue;
					i.Value.UsedInMap = usedtextures.ContainsKey(i.Key);
				}

				// Set used on all flats
				foreach(KeyValuePair<long, ImageData> i in flats)
				{
                    if (i.Value.LoadFailed)
                        continue;
                    i.Value.UsedInMap = usedtextures.ContainsKey(i.Key);
				}
			}
			//mxd. Use separate collections
			else
			{
				// Set used on all textures
				foreach(KeyValuePair<long, ImageData> i in textures)
				{
                    if (i.Value.LoadFailed)
                        continue;
                    i.Value.UsedInMap = usedtextures.ContainsKey(i.Key);
				}

				// Set used on all flats
				foreach(KeyValuePair<long, ImageData> i in flats)
				{
                    if (i.Value.LoadFailed)
                        continue;
                    i.Value.UsedInMap = usedflats.ContainsKey(i.Key);
				}
			}
			timing?.Mark("used textures flags");

            // Update icon
            General.MainWindow.UpdateStatus();
			timing?.Mark("used textures status");
        }

#endregion

#region ================== mxd. Skybox Making

        internal void SetupSkybox()
		{
			// Get rid of old texture
			skybox?.Dispose(); skybox = null;

			// Determine which texture name to use
			string skytex = string.Empty;
			if(!string.IsNullOrEmpty(mapinfo.Sky1))
			{
				skytex = mapinfo.Sky1;
			}
			// Use vanilla sky only when current map doesn't have a MAPINFO entry
			else if(!mapinfo.IsDefined)
			{
				if(General.Map.Config.DefaultSkyTextures.ContainsKey(General.Map.Options.CurrentName))
					skytex = General.Map.Config.DefaultSkyTextures[General.Map.Options.CurrentName];
				else
					skytex = General.GetByIndex(General.Map.Config.DefaultSkyTextures, 0).Value;
			}
			
			// Create sky texture
			if(!string.IsNullOrEmpty(skytex))
			{
				if(skyboxes.ContainsKey(skytex))
				{
					// Create cubemap texture
					skybox = (skyboxes[skytex].Textures.Count == 6 ? MakeSkyBox6(skyboxes[skytex]) : MakeSkyBox3(skyboxes[skytex]));
				}
				else
				{
					// Create classic texture
					Bitmap sky1 = GetTextureBitmap(skytex, out Vector2D scale);
					if (sky1 != null)
					{
						// Special handling for wide skies. They are drawn from the east, but normal skyboxes are not,
						// to we have to rearrange the texture a bit (paste the right half to the left and vice versa)
						if(sky1.Width == 1024)
						{
							Bitmap tmpbmp = new Bitmap(sky1);
							Graphics g = Graphics.FromImage(tmpbmp);
							g.DrawImage(sky1, 512, 0, new Rectangle(0, 0, 512, sky1.Height), GraphicsUnit.Pixel);
							g.DrawImage(sky1, 0, 0, new Rectangle(512, 0, 512, sky1.Height), GraphicsUnit.Pixel);
							sky1 = tmpbmp;
						}

						// Double skies?
						if(mapinfo.DoubleSky)
						{
							Bitmap sky2 = GetTextureBitmap(mapinfo.Sky2);
							if(sky2 != null)
							{
								// Special handling for wide skies. They are drawn from the east, but normal skyboxes are not,
								// to we have to rearrange the texture a bit (paste the right half to the left and vice versa)
								if (sky2.Width == 1024)
								{
									Bitmap tmpbmp = new Bitmap(sky2);
									Graphics g = Graphics.FromImage(tmpbmp);
									g.DrawImage(sky2, 512, 0, new Rectangle(0, 0, 512, sky2.Height), GraphicsUnit.Pixel);
									g.DrawImage(sky2, 0, 0, new Rectangle(512, 0, 512, sky2.Height), GraphicsUnit.Pixel);
									sky2 = tmpbmp;
								}

								// Resize if needed
								if (sky2.Width != sky1.Width || sky2.Height != sky1.Height)
									ResizeImage(sky2, sky1.Width, sky1.Height);

								// Combine both textures. Sky2 is below Sky1
								using(Graphics g = Graphics.FromImage(sky2))
									g.DrawImageUnscaled(sky1, 0, 0);

								// Use the composite one
								sky1 = sky2;
							}
						}

						skybox = MakeClassicSkyBox(sky1, scale);
					}
				}
			}

			// Sky texture will be missing in ZDoom. Use internal texture
			if(skybox == null)
			{
				// Whine and moan
				if(string.IsNullOrEmpty(skytex))
					General.ErrorLogger.Add(ErrorType.Warning, "Skybox creation failed: Sky1 property is missing from the MAPINFO map definition");
				else
					General.ErrorLogger.Add(ErrorType.Warning, "Skybox creation failed: unable to load texture \"" + skytex + "\"");
				
				// Use the built-in texture
				ImageData tex = LoadInternalTexture("MissingSky3D.png");
                Bitmap bmp = tex.GetSkyboxBitmap();
                Bitmap sky;
                lock (bmp)
                {
                    sky = new Bitmap(bmp);
                }
				sky.RotateFlip(RotateFlipType.RotateNoneFlipX); // We don't want our built-in image mirrored...
				skybox = MakeClassicSkyBox(sky);
				tex.Dispose();
			}
		}

		//INFO: 1. Looks like GZDoom tries to tile a sky texture into a 1024 pixel width texture.
		//INFO: 2. If sky texture width <= height, it will be tiled to fit into 512 pixel height texture vertically.
		private static CubeTexture MakeClassicSkyBox(Bitmap img) { return MakeClassicSkyBox(img, new Vector2D(1.0f, 1.0f)); }
		private static CubeTexture MakeClassicSkyBox(Bitmap img, Vector2D scale)
		{
			// Get averaged top and bottom colors from the original image
			int tr = 0, tg = 0, tb = 0, br = 0, bg = 0, bb = 0;
			int defaultcolorsampleheight = (int)Math.Round(28 / scale.x);
			int colorsampleheight = Math.Max(1, Math.Min(defaultcolorsampleheight, img.Height / 2)); // TODO: is this value calculated from the image's height?
			int scaledwidth = (int)Math.Round(img.Width * scale.x);
			int scaledheight = (int)Math.Round(img.Height * scale.y);
			bool dogradients = colorsampleheight < img.Height / 2;

			for(int w = 0; w < img.Width; w++)
			{
				for(int h = 0; h < colorsampleheight; h++)
				{
					Color c = img.GetPixel(w, h);
					tr += c.R;
					tg += c.G;
					tb += c.B;

					c = img.GetPixel(w, img.Height - 1 - h);
					br += c.R;
					bg += c.G;
					bb += c.B;
				}
			}

			int pixelscount = img.Width * colorsampleheight;
			Color topcolor = Color.FromArgb(255, tr / pixelscount, tg / pixelscount, tb / pixelscount);
			Color bottomcolor = Color.FromArgb(255, br / pixelscount, bg / pixelscount, bb / pixelscount);

			// Make tiling image. Take custom scale into account
			int horiztiles = (int)Math.Ceiling(1024.0f / scaledwidth);
			int verttiles = scaledheight > 256 ? 1 : 2;

			Bitmap skyimage = new Bitmap((int)Math.Round(1024 / scale.x), img.Height * verttiles, img.PixelFormat);

			// Draw original image
			using(Graphics g = Graphics.FromImage(skyimage))
			{
				for(int w = 0; w < horiztiles; w++)
				{
					for(int h = 0; h < verttiles; h++)
					{
						g.DrawImage(img, img.Width * w, img.Height * h);
					}
				}
			}

			// Make top and bottom images
			int capsimgsize = (int)Math.Round(16 / scale.x);
			Bitmap topimg = new Bitmap(capsimgsize, capsimgsize);
			using(Graphics g = Graphics.FromImage(topimg))
			{
				using(SolidBrush b = new SolidBrush(topcolor))
					g.FillRectangle(b, 0, 0, capsimgsize, capsimgsize);
			}

			Bitmap bottomimg = new Bitmap(capsimgsize, capsimgsize);
			using(Graphics g = Graphics.FromImage(bottomimg))
			{
				using(SolidBrush b = new SolidBrush(bottomcolor))
					g.FillRectangle(b, 0, 0, capsimgsize, capsimgsize);
			}

			// Apply top/bottom gradients
			if(dogradients)
			{
				using(Graphics g = Graphics.FromImage(skyimage))
				{
					Rectangle area = new Rectangle(0, 0, skyimage.Width, colorsampleheight);
					using(LinearGradientBrush b = new LinearGradientBrush(area, topcolor, Color.FromArgb(0, topcolor), 90f))
					{
						g.FillRectangle(b, area);
					}

					area = new Rectangle(0, skyimage.Height - colorsampleheight, skyimage.Width, colorsampleheight);
					using(LinearGradientBrush b = new LinearGradientBrush(area, Color.FromArgb(0, bottomcolor), bottomcolor, 90f))
					{
						area.Y += 1;
						g.FillRectangle(b, area);
					}
				}
			}

			// Rendering errors occure when image size exceeds MAX_SKYTEXTURE_SIZE...
			if(skyimage.Width > MAX_SKYTEXTURE_SIZE || skyimage.Height > MAX_SKYTEXTURE_SIZE)
			{
				float scaler = (float)MAX_SKYTEXTURE_SIZE / Math.Max(skyimage.Width, skyimage.Height);
				skyimage = ResizeImage(skyimage, (int)Math.Round(skyimage.Width * scaler), (int)Math.Round(skyimage.Height * scaler));
			}

			// Make custom rendertarget
			const int cubemaptexsize = 1024;
			Texture rendertarget = new Texture(cubemaptexsize, cubemaptexsize, TextureFormat.Rgba8);

            // Start rendering
            General.Map.Graphics.StartRendering(true, new Color4(), rendertarget, true);

			// Load the skysphere model...
			BoundingBoxSizes bbs = new BoundingBoxSizes();
			Stream modeldata = General.ThisAssembly.GetManifestResourceStream("CodeImp.DoomBuilder.Resources.SkySphere.md3");
			ModelLoadResult meshes = MD3ModelLoader.Load(ref bbs, new Dictionary<int, string>(), modeldata, 0);
			if(meshes.Meshes.Count != 3) throw new Exception("Skybox creation failed: " 
				+ (string.IsNullOrEmpty(meshes.Errors) ? "skybox model must contain 3 surfaces" : meshes.Errors));

			// Make skysphere textures...
			Texture texside = TextureFromBitmap(skyimage);
			Texture textop = TextureFromBitmap(topimg);
			Texture texbottom = TextureFromBitmap(bottomimg);

			// Calculate model scaling (gl.skydone.cpp:RenderDome() in GZDoom)
			float yscale;
			if(scaledheight < 128) yscale = 128 / 230.0f;
			else if(scaledheight < 200) yscale = scaledheight / 230.0f;
			else if(scaledheight < 241) yscale = 1.0f + ((scaledheight - 200.0f) / 200.0f) * 1.17f;
			else yscale = 1.2f * 1.17f;

			// I guess my sky model doesn't exactly match the one GZDoom generates...
			yscale *= 1.65f;

			// Make cubemap texture
			CubeTexture cubemap = new CubeTexture(General.Map.Graphics, cubemaptexsize);

            // Set render settings...
            General.Map.Graphics.SetZEnable(false);
            General.Map.Graphics.SetCullMode(Cull.None);
            General.Map.Graphics.SetSamplerState(TextureAddress.Clamp);
			
			// Setup matrices
			Vector3f offset = new Vector3f(0f, 0f, -1.8f); // Sphere size is 10 mu
			Matrix mworld = Matrix.Translation(offset) * Matrix.Scaling(1.0f, 1.0f, yscale);
			Matrix mprojection = Matrix.PerspectiveFov((float)Angle2D.PIHALF, 1.0f, 0.5f, 100.0f);

            // Place camera at origin
            General.Map.Graphics.SetUniform(UniformName.campos, new Vector4f());

            // Begin fullbright shaderpass
            General.Map.Graphics.SetShader(ShaderName.world3d_fullbright);
            General.Map.Graphics.SetUniform(UniformName.fogsettings, new Vector4f(-1.0f));

            // Render to the six faces of the cube map
            for (int i = 0; i < 6; i++)
			{
				Matrix faceview = GetCubeMapViewMatrix((CubeMapFace)i);
                General.Map.Graphics.SetUniform(UniformName.world, mworld);
                General.Map.Graphics.SetUniform(UniformName.view, faceview);
                General.Map.Graphics.SetUniform(UniformName.projection, mprojection);

				// Render the skysphere meshes
				for(int j = 0; j < meshes.Meshes.Count; j++)
				{
					// Set appropriate texture
					switch(meshes.Skins[j])
					{
						case "top.png": General.Map.Graphics.SetTexture(textop); break;
						case "bottom.png": General.Map.Graphics.SetTexture(texbottom); break;
						case "side.png": General.Map.Graphics.SetTexture(texside); break;
						default: throw new Exception("Unexpected skin!");
					}

					// Render mesh
					meshes.Meshes[j].Draw(General.Map.Graphics);
				}

                General.Map.Graphics.CopyTexture(cubemap, (CubeMapFace)i);
			}

			// End rendering
			General.Map.Graphics.FinishRendering();

			// Dispose unneeded stuff
			rendertarget.Dispose();
			textop.Dispose();
			texside.Dispose();
			texbottom.Dispose();

			// Dispose skybox meshes
			foreach(Mesh m in meshes.Meshes) m.Dispose();

			// All done...
			return cubemap;
		}

		// Makes CubeTexture from 6 images
		private CubeTexture MakeSkyBox6(SkyboxInfo info)
		{
			// Gather images. They should be defined in this order: North, East, South, West, Top, Bottom
			Bitmap[] sides = new Bitmap[6];
			int targetsize = 0;
			for(int i = 0; i < info.Textures.Count; i++)
			{
				sides[i] = GetTextureBitmap(info.Textures[i]);
				if(sides[i] != null)
				{
					targetsize = Math.Max(targetsize, Math.Max(sides[i].Width, sides[i].Height));
				}
				else
				{
					General.ErrorLogger.Add(ErrorType.Error, "Unable to create \"" + info.Name + "\" skybox: unable to find \"" + info.Textures[i] + "\" texture");
					return null;
				}
			}

			// All images must be square and have the same size
			if(targetsize == 0)
			{
				General.ErrorLogger.Add(ErrorType.Error, "Unable to create \"" + info.Name + "\" skybox: invalid texture size");
				return null;
			}

			// Make it Po2
			targetsize = Math.Min(General.NextPowerOf2(targetsize), MAX_SKYTEXTURE_SIZE);

			for(int i = 0; i < sides.Length; i++)
			{
				if(sides[i].Width != targetsize || sides[i].Height != targetsize)
					sides[i] = ResizeImage(sides[i], targetsize, targetsize);
			}

			// Return cubemap texture
			return MakeSkyBox(sides, targetsize, info.FlipTop);
		}

		// Makes CubeTexture from 3 images
		private CubeTexture MakeSkyBox3(SkyboxInfo info)
		{
			// Gather images. They should be defined in this order: Sides, Top, Bottom
			Bitmap[] sides = new Bitmap[6];
			int targetsize = 0;

			// Create NWSE images from the side texture
			Bitmap sideimg = GetTextureBitmap(info.Textures[0]);
			if(sideimg != null)
			{
				// This should be 4x1 format image. If it's not, we'll need to resize it
				targetsize = Math.Max(sideimg.Width / 4, sideimg.Height);

				if(targetsize == 0)
				{
					General.ErrorLogger.Add(ErrorType.Error, "Unable to create \"" + info.Name + "\" skybox: invalid texture size");
					return null;
				}

				// Make it Po2
				targetsize = Math.Min(General.NextPowerOf2(targetsize), MAX_SKYTEXTURE_SIZE);

				// Resize if needed
				if(sideimg.Width != targetsize * 4 || sideimg.Height != targetsize)
				{
					sideimg = ResizeImage(sideimg, targetsize * 4, targetsize);
				}

				// Chop into tiny pieces
				for(int i = 0; i < 4; i++)
				{
					// Create square image
					Bitmap img = new Bitmap(targetsize, targetsize);
					using(Graphics g = Graphics.FromImage(img))
					{
						// Copy area from the side image
						g.DrawImage(sideimg, 0, 0, new Rectangle(targetsize * i, 0, targetsize, targetsize), GraphicsUnit.Pixel);
					}

					// Add to collection
					sides[i] = img;
				}
			}

			// Sanity check...
			if(sides[0] == null || sides[1] == null || sides[2] == null || sides[3] == null)
			{
				General.ErrorLogger.Add(ErrorType.Error, "Unable to create \"" + info.Name + "\" skybox: unable to find \"" + info.Textures[0] + "\" texture");
				return null;
			}

			// Create top
			Bitmap topimg = GetTextureBitmap(info.Textures[1]);
			if(topimg != null)
			{
				// Resize if needed
				if(topimg.Width != targetsize || topimg.Height != targetsize)
					topimg = ResizeImage(topimg, targetsize, targetsize);

				// Add to collection
				sides[4] = topimg;
			}
			else
			{
				General.ErrorLogger.Add(ErrorType.Error, "Unable to create \"" + info.Name + "\" skybox: unable to find \"" + info.Textures[1] + "\" texture");
				return null;
			}

			// Create bottom
			Bitmap bottomimg = GetTextureBitmap(info.Textures[2]);
			if(bottomimg != null)
			{
				// Resize if needed
				if(bottomimg.Width != targetsize || bottomimg.Height != targetsize)
					bottomimg = ResizeImage(bottomimg, targetsize, targetsize);

				// Add to collection
				sides[5] = bottomimg;
			}
			else
			{
				General.ErrorLogger.Add(ErrorType.Error, "Unable to create \"" + info.Name + "\" skybox: unable to find \"" + info.Textures[2] + "\" texture");
				return null;
			}

			// Return cubemap texture
			return MakeSkyBox(sides, targetsize, info.FlipTop);
		}

		// Makes CubeTexture from 6 images.
		// sides[] must contain 6 square Po2 images in this order: North, East, South, West, Top, Bottom
		private static CubeTexture MakeSkyBox(Bitmap[] sides, int targetsize, bool fliptop)
		{
			CubeTexture cubemap = new CubeTexture(General.Map.Graphics, targetsize);

			// Draw faces
			sides[3].RotateFlip(RotateFlipType.Rotate90FlipNone);
			DrawCubemapFace(cubemap, CubeMapFace.NegativeX, sides[3]); // West

			DrawCubemapFace(cubemap, CubeMapFace.NegativeY, sides[0]); // North

			sides[1].RotateFlip(RotateFlipType.Rotate270FlipNone);
			DrawCubemapFace(cubemap, CubeMapFace.PositiveX, sides[1]); // East

			sides[2].RotateFlip(RotateFlipType.Rotate180FlipNone);
			DrawCubemapFace(cubemap, CubeMapFace.PositiveY, sides[2]); // South

			if(!fliptop) sides[4].RotateFlip(RotateFlipType.Rotate180FlipX);
			DrawCubemapFace(cubemap, CubeMapFace.PositiveZ, sides[4]); // Top

			sides[5].RotateFlip(RotateFlipType.Rotate180FlipNone);
			DrawCubemapFace(cubemap, CubeMapFace.NegativeZ, sides[5]); // Bottom

			// All done...
			return cubemap;
		}

		private static void DrawCubemapFace(CubeTexture texture, CubeMapFace face, Bitmap image)
		{
            General.Map.Graphics.SetPixels(texture, face, image);
		}

		private static Bitmap ResizeImage(Image image, int width, int height)
		{
			var destrect = new Rectangle(0, 0, width, height);
			var destimage = new Bitmap(width, height);

			destimage.SetResolution(image.HorizontalResolution, image.VerticalResolution);

			using(var graphics = Graphics.FromImage(destimage))
			{
				graphics.CompositingMode = CompositingMode.SourceCopy;
				graphics.CompositingQuality = CompositingQuality.HighQuality;
				graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
				graphics.SmoothingMode = SmoothingMode.HighQuality;
				graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

				using(var wrapmode = new ImageAttributes())
				{
					wrapmode.SetWrapMode(WrapMode.TileFlipXY);
					graphics.DrawImage(image, destrect, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, wrapmode);
				}
			}

			return destimage;
		}

		private static Matrix GetCubeMapViewMatrix(CubeMapFace face)
		{
			Vector3f lookdir, updir;

			switch(face)
			{
				case CubeMapFace.PositiveX:
					lookdir = new Vector3f(-1.0f, 0.0f, 0.0f);
					updir = new Vector3f(0.0f, 1.0f, 0.0f);
					break;

				case CubeMapFace.NegativeX:
					lookdir = new Vector3f(1.0f, 0.0f, 0.0f);
					updir = new Vector3f(0.0f, 1.0f, 0.0f);
					break;

				case CubeMapFace.PositiveY:
					lookdir = new Vector3f(0.0f, -1.0f, 0.0f);
					updir = new Vector3f(0.0f, 0.0f, 1.0f);
					break;

				case CubeMapFace.NegativeY:
					lookdir = new Vector3f(0.0f, 1.0f, 0.0f);
					updir = new Vector3f(0.0f, 0.0f, -1.0f);
					break;

				case CubeMapFace.PositiveZ:
					lookdir = new Vector3f(0.0f, 0.0f, 1.0f);
					updir = new Vector3f(0.0f, 1.0f, 0.0f);
					break;

				case CubeMapFace.NegativeZ:
					lookdir = new Vector3f(0.0f, 0.0f, -1.0f);
					updir = new Vector3f(0.0f, 1.0f, 0.0f);
					break;

				default:
					throw new Exception("Unknown CubeMapFace!");
			}

			Vector3f eye = new Vector3f();
			return Matrix.LookAt(eye, lookdir, updir);
		}

		private static Texture TextureFromBitmap(Image image)
		{
            using (var bitmap = new Bitmap(image))
            {
                return new Texture(General.Map.Graphics, bitmap);
            }
		}
		
#endregion
	}
}
