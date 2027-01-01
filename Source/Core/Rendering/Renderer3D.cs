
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
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.GZBuilder.Data;
using CodeImp.DoomBuilder.GZBuilder.Models;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.VisualModes;
using CodeImp.DoomBuilder.GZBuilder;

#endregion

namespace CodeImp.DoomBuilder.Rendering
{
	internal sealed class Renderer3D : Renderer, IRenderer3D
	{
		#region ================== Constants

		private const float PROJ_NEAR_PLANE = 1f;
		private const float FOG_RANGE = 0.9f;

		#endregion

		#region ================== Variables

		// Matrices
		private Matrix projection;
		private Matrix inverseprojection;
		private Matrix view3d;
		private Matrix inverseview3d;
		private Matrix billboard;
		private Matrix view2d;
		private Matrix world;
		private Vector3D cameraposition;
        private Vector3D cameravector;
		private ShaderName shaderpass;

        // Window size
        private Size windowsize;
		
		// Frustum
		private ProjectedFrustum2D frustum;
		private ProjectedFrustum2D geometryfrustum; // frustum above the lowest surface
		private float frustumfov;
		private float frustumfovy;
		private float frustumnear;

		// Thing cage
		private bool renderthingcages;
		//mxd
		private VisualVertexHandle vertexhandle;
		private int[] lightOffsets;
		
		private Data.ColorMap classicLightingColorMap = null;
		private Texture classicLightingColorMapTex = null;

		// The map's light model, resolved once per frame
		private LightModelSettings lightsettings;

		// Baked lightmap atlas for the preview it was uploaded from; kept while the preview is hidden so it comes back without an upload
		private Texture lightmapatlas;
		private LightmapPreview lightmapatlassource;
		private long lightmapatlasversion; // MapManager.LightmapSourceVersion it was made under; a new bake frees it
		private bool lightmapdrawn; // this frame
		private LightmapProbeGrid thingprobes; // the drawn preview's probes, null when none
		
		// Slope handle
		private VisualSlopeHandle visualslopehandle;

		// Crosshair
		private FlatVertex[] crosshairverts;
		private FlatVertex[] minimapverts = new FlatVertex[1024];
		private readonly FlatVertex[] overlayimageverts = new FlatVertex[4];
		private int minimapcount;
		private readonly HashSet<Thing> minimapthings = new HashSet<Thing>();
		private const double MINIMAP_THING_SIZE = 3.0;

		// Minimap source cache: map-space lines (x1, y1, x2, y2) and things (x, y) around one camera cell, with colours
		private double[] mmlines = new double[1024];
		private int[] mmlinecolors = new int[256];
		private int mmlinecount;
		private double[] mmthings = new double[256];
		private int[] mmthingcolors = new int[128];
		private int mmthingcount;
		private VisualBlockMap mmblockmap;
		private int mmblockversion, mmrange, mmcellx, mmcelly;
		private long mmchange;
		private VisualMinimapMode mmmode;
		private bool mmshowthings;
		private object mmfilter, mmcolors;
		private bool crosshairbusy;

		// Highlighting
		private IVisualPickable highlighted;
		private float highlightglow;
		private float highlightglowinv;
		private bool showselection;
		private bool showhighlight;
		private bool animatetextures;
		
		//mxd. Solid geometry to be rendered. Must be sorted by sector.
		private Dictionary<ImageData, List<VisualGeometry>> solidgeo;

		//mxd. Masked geometry to be rendered. Must be sorted by sector.
		private Dictionary<ImageData, List<VisualGeometry>> maskedgeo;

		//mxd. Translucent geometry to be rendered. Must be sorted by camera distance.
		private List<VisualGeometry> translucentgeo;

		//mxd. Geometry to be rendered as skybox.
		private List<VisualGeometry> skygeo;

		// Floors and ceilings that get the Visual mode grid drawn over them, and the surface under the crosshair
		private List<VisualGeometry> gridgeo;
		private IVisualPickable gridtarget;

		//mxd. Solid things to be rendered (currently(?) there won't be any). Must be sorted by sector.
		private Dictionary<ImageData, List<VisualThing>> solidthings;

		//mxd. Masked things to be rendered. Must be sorted by sector.
		private Dictionary<ImageData, List<VisualThing>> maskedthings;

		//mxd. Translucent things to be rendered. Must be sorted by camera distance.
		private List<VisualThing> translucentthings;

		//mxd. Things with attached dynamic lights
		private List<VisualThing> lightthings;
		private readonly SurfaceLights surfacelights = new SurfaceLights();
		private int litsurfaces, lightuploads; // per frame, for frame timing
		private int geosurfaces, georuns; // geometry loop draws, and how many would remain if equal-state neighbours merged
		private readonly long[] drawcounters = new long[(int)DrawCounter.Count];
		
		//mxd. Things, which should be rendered as models
		private Dictionary<ModelData, List<VisualThing>> maskedmodelthings;

		//mxd. Things, which should be rendered as translucent models
		private List<VisualThing> translucentmodelthings;

		//mxd. All things. Used to render thing cages
		private List<VisualThing> allthings;

		//mxd. Visual vertices
		private List<VisualVertex> visualvertices;

		// Visual slope handles
		private ICollection<VisualSlope> visualslopehandles;

		//mxd. Event lines
		private List<Line3D> eventlines;

		// Tool overlay lines, drawn last without depth test
		private List<Line3D> overlaylines;

		// Tool grid patch: a quad on the tool's plane, drawn with the grid shader faded out from its centre
		private readonly WorldVertex[] gridpatchverts = new WorldVertex[6];
		private Vector4f gridpatchfocus;
		private bool hasgridpatch;

        // FPS-related
        private int fps = 0;
        private readonly System.Diagnostics.Stopwatch fpsWatch;
        private readonly TextLabel fpsLabel;

        #endregion

        #region ================== Properties

        public ProjectedFrustum2D Frustum2D { get { return frustum; } }
        public ProjectedFrustum2D GeometryFrustum2D { get { return geometryfrustum; } }
		public bool DrawThingCages { get { return renderthingcages; } set { renderthingcages = value; } }
		public bool ShowSelection { get { return showselection; } set { showselection = value; } }
		public bool ShowHighlight { get { return showhighlight; } set { showhighlight = value; } }
		
		public  bool UseIndexedTexture
		{
			get { return General.Settings.ClassicRendering && !fullbrightness; }
		}
		
		#endregion

		#region ================== Constructor / Disposer

		// Constructor
		internal Renderer3D(RenderDevice graphics) : base(graphics)
		{
			// Initialize
			//CreateProjection(); // [ZZ] don't do undefined things once not even ready
			CreateMatrices2D();
			renderthingcages = true;
			showselection = true;
			showhighlight = true;
			eventlines = new List<Line3D>(); //mxd
			overlaylines = new List<Line3D>();

			// Dummy frustum, until CreateProjection sets the real angles
			frustumfov = frustumfovy = (float)Angle2D.DegToRad(General.Settings.VisualFOV);
			frustumnear = PROJ_NEAR_PLANE;
			frustum = new ProjectedFrustum2D(new Vector3D(), 0.0f, (float)Angle2D.PI, frustumnear,
				General.Settings.ViewDistance, frustumfov, frustumfovy, double.NegativeInfinity);
			geometryfrustum = frustum;

			fpsLabel = new TextLabel
			{
				AlignX = TextAlignmentX.Left,
				AlignY = TextAlignmentY.Top,
				Text = "(FPS unavailable)"
			};
			fpsWatch = new System.Diagnostics.Stopwatch();

            // We have no destructor
            GC.SuppressFinalize(this);
		}

		// Disposer
		public override void Dispose()
		{
			// Not already disposed?
			if(!isdisposed)
			{
				// Clean up
				vertexhandle?.Dispose(); //mxd
				visualslopehandle?.Dispose();
				DisposeLightmapAtlas();

				// Done
				base.Dispose();
			}
		}

		#endregion

		#region ================== View

		// This is apparently the only part of the codebase that needs a 4D-vector
		// so I'm not bothering with a full implementation :p
		private struct Vector4D
		{
			public double x;
			public double y;
			public double z;
			public double w;

			public Vector4D(double x, double y, double z, double w)
			{
				this.x = x;
				this.y = y;
				this.z = z;
				this.w = w;
			}

			public static Vector4D operator *(Matrix m, Vector4D v)
			{
				Vector4D r;

				r.x = m.M11 * v.x + m.M21 * v.y + m.M31 * v.z + m.M41 * v.w;
				r.y = m.M12 * v.x + m.M22 * v.y + m.M32 * v.z + m.M42 * v.w;
				r.z = m.M13 * v.x + m.M23 * v.y + m.M33 * v.z + m.M43 * v.w;
				r.w = m.M14 * v.x + m.M24 * v.y + m.M34 * v.z + m.M44 * v.w;

				return r;
			}
		}

		public Vector3D DisplayToWorld(Vector2D mousepos)
		{
			double mousex = (2.0 * mousepos.x / General.Map.Graphics.RenderTarget.ClientSize.Width) - 1.0;
			double mousey = 1.0 - (2.0 * mousepos.y / General.Map.Graphics.RenderTarget.ClientSize.Height);

			Vector4D pos4d = (inverseprojection * inverseview3d) * new Vector4D(mousex, mousey, 0.0, 1.0);
			Vector3D pos = new Vector3D(pos4d.x / pos4d.w, pos4d.y / pos4d.w, pos4d.z / pos4d.w);

			return (pos - cameraposition).GetNormal();
		}

		#endregion

		#region ================== Management

		// This is called before a device is reset
		// (when resized or display adapter was changed)
		public override void UnloadResource()
		{
			crosshairverts = null;
			DisposeLightmapAtlas();
		}
		
		// This is called resets when the device is reset
		// (when resized or display adapter was changed)
		public override void ReloadResource()
		{
			CreateMatrices2D();
		}

		// This makes screen vertices for display
		private void CreateCrosshairVerts(Size texturesize)
		{
			// Determine coordinates
			float width = windowsize.Width;
			float height = windowsize.Height;
			RectangleF rect = new RectangleF((float)Math.Round((width - texturesize.Width) * 0.5f), (float)Math.Round((height - texturesize.Height) * 0.5f), texturesize.Width, texturesize.Height);
			
			// Make vertices
			crosshairverts = new FlatVertex[4];
			crosshairverts[0].x = rect.Left;
			crosshairverts[0].y = rect.Top;
			crosshairverts[0].c = -1;
			crosshairverts[1].x = rect.Right;
			crosshairverts[1].y = rect.Top;
			crosshairverts[1].c = -1;
			crosshairverts[1].u = 1.0f;
			crosshairverts[2].x = rect.Left;
			crosshairverts[2].y = rect.Bottom;
			crosshairverts[2].c = -1;
			crosshairverts[2].v = 1.0f;
			crosshairverts[3].x = rect.Right;
			crosshairverts[3].y = rect.Bottom;
			crosshairverts[3].c = -1;
			crosshairverts[3].u = 1.0f;
			crosshairverts[3].v = 1.0f;
		}
		
		#endregion

		#region ================== Resources

		//mxd
		internal void UpdateVertexHandle()
		{
			if(vertexhandle != null)
			{
				vertexhandle.UnloadResource();
				vertexhandle.ReloadResource();
			}
		}

		internal void UpdateVisualSlopeHandle()
		{
			if (visualslopehandle != null)
			{
				visualslopehandle.UnloadResource();
				visualslopehandle.ReloadResource();
			}
		}

		#endregion

		#region ================== Presentation

		// This creates the projection
		internal void CreateProjection()
		{
			// Calculate aspect
			float screenheight = General.Map.Graphics.RenderTarget.ClientSize.Height * (General.Settings.GZStretchView ? General.Map.Data.InvertedVerticalViewStretch : 1.0f); //mxd
			float aspect = General.Map.Graphics.RenderTarget.ClientSize.Width / screenheight;
			
			// The DirectX PerspectiveFovRH matrix method calculates the scaling in X and Y as follows:
			// yscale = 1 / tan(fovY / 2)
			// xscale = yscale / aspect
			// The fov specified in the method is the FOV over Y, but we want the user to specify the FOV
			// over X, so calculate what it would be over Y first;
			float fov = (float)Angle2D.DegToRad(General.Settings.VisualFOV);
			float reversefov = 1.0f / (float)Math.Tan(fov / 2.0f);
			float reversefovy = reversefov * aspect;
			float fovy = (float)Math.Atan(1.0f / reversefovy);
			
			// Make the projection matrix and its inverse
			projection = Matrix.PerspectiveFov(fovy, aspect, PROJ_NEAR_PLANE, General.Settings.ViewDistance);
			inverseprojection = Matrix.Invert(projection);

			GetRenderedFrustum(projection, out frustumfov, out frustumfovy, out frustumnear);

			// We also need to re-create the 2D matrices, otherwise the corsshair will be distorted after the viewport is resized. See
			// https://github.com/jewalky/UltimateDoomBuilder/issues/321
			// and
			// https://github.com/jewalky/UltimateDoomBuilder/issues/777
			CreateMatrices2D();
			crosshairverts = null;
		}

		// The angles and near depth a projection actually shows, for culling
		internal static void GetRenderedFrustum(Matrix projection, out float fov, out float fovy, out float near)
		{
			// The shaders multiply row vectors (v * view * projection), so clip w is M34 * z (about -2z), not -z;
			// that doubles the tangents PerspectiveFov's fov asks for, and leaves no far clip at all
			float w = Math.Abs(projection.M34);
			fov = 2.0f * (float)Math.Atan(w / projection.M11);
			fovy = 2.0f * (float)Math.Atan(w / projection.M22);
			near = projection.M43 / (projection.M33 + projection.M34); // depth where clip z reaches -w
		}
		
		// This creates matrices for a camera view
		public void PositionAndLookAt(Vector3D pos, Vector3D lookat)
		{
			PositionAndLookAt(pos, lookat, double.NegativeInfinity);
		}

		// Same, with no sector geometry drawn below lowestz, so geometry culling can leave that part of the view out
		public void PositionAndLookAt(Vector3D pos, Vector3D lookat, double lowestz)
		{
			// Calculate delta vector
			cameraposition = pos;
            Vector3D delta = lookat - pos;
            cameravector = delta.GetNormal();
			double anglexy = delta.GetAngleXY();
			double anglez = delta.GetAngleZ();

			// Create frustum
			frustum = new ProjectedFrustum2D(pos, (float)anglexy, (float)anglez, frustumnear,
				General.Settings.ViewDistance, frustumfov, frustumfovy, double.NegativeInfinity);
			geometryfrustum = double.IsNegativeInfinity(lowestz) ? frustum : new ProjectedFrustum2D(pos, (float)anglexy, (float)anglez,
				frustumnear, General.Settings.ViewDistance, frustumfov, frustumfovy, lowestz);

            // Make the view matrix and its inverse
            view3d = Matrix.LookAt(RenderDevice.V3(pos), RenderDevice.V3(lookat), new Vector3f(0f, 0f, 1f));
			inverseview3d = Matrix.Invert(view3d);
			
			// Make the billboard matrix
			billboard = Matrix.RotationZ((float)(anglexy + Angle2D.PI));
		}
		
		
		// volte: Set the active colormap for classic lighting
		public void SetClassicLightingColorMap(Data.ColorMap colormap)
		{
			if (colormap == classicLightingColorMap) 
			{
				return;
			}
			classicLightingColorMap = colormap;
			if (classicLightingColorMap == null)
			{
				classicLightingColorMapTex = null;
			}
			else 
			{
				classicLightingColorMapTex = new Texture(graphics, classicLightingColorMap.CreateBitmap());
			}
		}
		
		// This creates 2D view matrix
		private void CreateMatrices2D()
		{
			windowsize = graphics.RenderTarget.ClientSize;
			Matrix scaling = Matrix.Scaling((1f / windowsize.Width) * 2f, (1f / windowsize.Height) * -2f, 1f);
			Matrix translate = Matrix.Translation(-(float)windowsize.Width * 0.5f, -(float)windowsize.Height * 0.5f, 0f);
			view2d = translate * scaling;
		}

		#endregion

		#region ================== Start / Finish

		// This starts rendering
		public bool Start()
		{
			animatetextures = General.Settings.GZAnimateTextures;
			if(animatetextures) General.Map.Data.Animator.Update(Clock.CurrentTime);
            if (General.Settings.ShowFPS && !fpsWatch.IsRunning)
                fpsWatch.Start();

            // Start drawing
            graphics.StartRendering(true, General.Colors.Background.ToColorValue());
			General.Map.Data.CompileMaterialPrograms();

			// Beginning renderstates
			graphics.SetCullMode(Cull.None);
			graphics.SetZEnable(false);
			graphics.SetAlphaBlendEnable(false);
			graphics.SetAlphaTestEnable(false);
			graphics.SetSourceBlend(Blend.SourceAlpha);
			graphics.SetDestinationBlend(Blend.InverseSourceAlpha);
			graphics.SetUniform(UniformName.fogsettings, new Vector4f(-1.0f));
			graphics.SetUniform(UniformName.fogcolor, General.Colors.Background.ToColorValue());
			graphics.SetUniform(UniformName.doomlightlevels, General.Map.Config.DoomLightLevels);
			SetLightModelUniform();
			ResetThingLight();
            graphics.SetUniform(UniformName.highlightcolor, new Color4()); //mxd
			graphics.SetUniform(UniformName.modelnormal, Matrix.Identity);
			TextureFilter texFilter = (!General.Settings.ClassicRendering && General.Settings.VisualBilinear) ? TextureFilter.Linear : TextureFilter.Nearest;
            MipmapFilter mipFilter = General.Settings.ClassicRendering ? MipmapFilter.None : MipmapFilter.Linear;
            float aniso = General.Settings.ClassicRendering ? 0 : General.Settings.FilterAnisotropy;
            graphics.SetSamplerFilter(texFilter, texFilter, mipFilter, aniso);

            // Texture addressing
            graphics.SetSamplerState(TextureAddress.Wrap);

            // Matrices
			world = Matrix.Identity;
            graphics.SetUniform(UniformName.projection, ref projection);
            graphics.SetUniform(UniformName.world, ref world);
            graphics.SetUniform(UniformName.view, ref view3d);

			// Highlight
			if(General.Settings.AnimateVisualSelection)
			{
				highlightglow = (float)Math.Sin(Clock.CurrentTime / 100.0f) * 0.1f + 0.4f;
				highlightglowinv = -highlightglow + 0.8f;
			}
			else
			{
				highlightglow = 0.4f;
				highlightglowinv = 0.3f;
			}
				
			// Determine shader pass to use
			if (fullbrightness)
			{
				shaderpass = ShaderName.world3d_fullbright;
			} 
			else if (General.Settings.ClassicRendering)
			{
				shaderpass = ShaderName.world3d_classic;
			} 
			else
			{
				shaderpass = ShaderName.world3d_main;
			}

			// Create crosshair vertices
			if(crosshairverts == null)
				CreateCrosshairVerts(new Size(General.Map.Data.Crosshair3D.Width, General.Map.Data.Crosshair3D.Height));

			//mxd. Crate vertex handle
			if(vertexhandle == null) vertexhandle = new VisualVertexHandle();

			// Create slope handle
			if (visualslopehandle == null) visualslopehandle = new VisualSlopeHandle();

			// Ready
			return true;
		}
		
		// This begins rendering world geometry
		public void StartGeometry()
		{
			FrameTiming.Lap(FrameBucket.Start);
			if(FrameTiming.Counting) graphics.ReadDrawCounters(drawcounters); // drops draws from before this frame's geometry
			// Make collections
			solidgeo = new Dictionary<ImageData, List<VisualGeometry>>(); //mxd
			maskedgeo = new Dictionary<ImageData, List<VisualGeometry>>(); //mxd
			translucentgeo = new List<VisualGeometry>(); //mxd
			skygeo = new List<VisualGeometry>(); //mxd
			gridgeo = new List<VisualGeometry>();

			solidthings = new Dictionary<ImageData, List<VisualThing>>(); //mxd
			maskedthings = new Dictionary<ImageData, List<VisualThing>>(); //mxd
			translucentthings = new List<VisualThing>(); //mxd
			
			maskedmodelthings = new Dictionary<ModelData, List<VisualThing>>(); //mxd
			translucentmodelthings = new List<VisualThing>(); //mxd
			lightthings = new List<VisualThing>(); //mxd
			allthings = new List<VisualThing>(); //mxd
		}

		// This ends rendering world geometry
		public void FinishGeometry()
		{
			FrameTiming.Lap(FrameBucket.Gather);
			BindLightmap();
			//mxd. Sort lights
			if(General.Settings.GZDrawLightsMode != LightRenderMode.NONE && !fullbrightness && lightthings.Count > 0)
				UpdateLights();
			FrameTiming.Lap(FrameBucket.Lights);
			litsurfaces = lightuploads = 0;
			geosurfaces = georuns = 0;

			// Initial renderstates
			graphics.SetCullMode(Cull.Clockwise);
			graphics.SetZEnable(true);
			graphics.SetZWriteEnable(true);
			graphics.SetAlphaBlendEnable(false);
			graphics.SetAlphaTestEnable(false);

            //mxd. SKY PASS
            if (skygeo.Count > 0)
			{
				world = Matrix.Identity;
                graphics.SetUniform(UniformName.world, ref world);
				RenderSky(skygeo);
				FrameTiming.Lap(FrameBucket.Geometry);
			}

			// SOLID PASS
			world = Matrix.Identity;
            graphics.SetUniform(UniformName.world, ref world);
            RenderSinglePass(solidgeo, solidthings, lightthings);

			//mxd. Render models, without backface culling
			if(maskedmodelthings.Count > 0)
			{
				graphics.SetAlphaTestEnable(true);
				graphics.SetCullMode(Cull.None);
				RenderModels(false, lightthings);
				FrameTiming.Lap(FrameBucket.Models);
                graphics.SetCullMode(Cull.Clockwise);
			}

			// MASK PASS
			if(maskedgeo.Count > 0 || maskedthings.Count > 0)
			{
				world = Matrix.Identity;
                graphics.SetUniform(UniformName.world, ref world);
                graphics.SetAlphaTestEnable(true);
				RenderSinglePass(maskedgeo, maskedthings, lightthings);
			}

			// Visual mode grid, over the solid and masked surfaces and under the translucent ones
			if(gridgeo.Count > 0) RenderGrid();

			// ALPHA AND ADDITIVE PASS
			if(translucentgeo.Count > 0 || translucentthings.Count > 0)
			{
				world = Matrix.Identity;
                graphics.SetUniform(UniformName.world, ref world);
                graphics.SetAlphaBlendEnable(true);
				graphics.SetAlphaTestEnable(false);
				graphics.SetZWriteEnable(false);
				graphics.SetSourceBlend(Blend.SourceAlpha);
				RenderTranslucentPass(translucentgeo, translucentthings, lightthings);
				FrameTiming.Lap(FrameBucket.Translucent);
			}

			//mxd. Render translucent models, with backface culling
			if(translucentmodelthings.Count > 0)
			{
				graphics.SetAlphaBlendEnable(true);
				graphics.SetAlphaTestEnable(false);
				graphics.SetZWriteEnable(false);
				graphics.SetSourceBlend(Blend.SourceAlpha);
                RenderModels(true, lightthings);
                FrameTiming.Lap(FrameBucket.Models);
            }

            // THING CAGES
            if (renderthingcages)
			{
				world = Matrix.Identity;
                graphics.SetUniform(UniformName.world, ref world);
                RenderThingCages();
			}

			//mxd. Visual vertices
			RenderVertices();

			// Slope handles
			if (General.Map.UDMF /* && General.Settings.ShowVisualSlopeHandles */)
				RenderSlopeHandles();

			//mxd. Event lines
			if (General.Settings.GZShowEventLines != EventLinesRenderMode.NONE) RenderArrows(eventlines); //Updating this so Event Lines render in 3D mode for either Highlight or Selection modes

			// Tool overlay, over everything
			if(hasgridpatch) RenderGridPatch();
			if(overlaylines.Count > 0)
			{
				graphics.SetZEnable(false);
				RenderArrows(overlaylines, Blend.InverseSourceAlpha);
				graphics.SetZEnable(true);
			}

			// Remove references
			graphics.SetTexture(null);
			FrameTiming.NoteLights(lightthings.Count, litsurfaces, lightuploads);
			if(FrameTiming.Counting)
			{
				graphics.ReadDrawCounters(drawcounters);
				FrameTiming.NoteDraws(geosurfaces, georuns, drawcounters);
			}

			//mxd. Trash collections
			solidgeo = null;
			maskedgeo = null;
			translucentgeo = null;
			skygeo = null;
			gridgeo = null;

			solidthings = null;
			maskedthings = null;
			translucentthings = null;
			
			allthings = null;
			lightthings = null;
			maskedmodelthings = null;
			translucentmodelthings = null;

			visualvertices = null;

			if (General.Settings.ShowFPS)
			{
				fps++;
				if (fpsWatch.ElapsedMilliseconds > 1000)
				{
					fpsLabel.Text = string.Format("{0} FPS", fps);
					fps = 0;
					fpsWatch.Restart();
				}
			}
        }

        // [ZZ] black renderer magic here.
        //      todo maybe implement proper frustum culling eventually?
        //      Frustum2D.IntersectCircle doesn't seem to work here.
        private bool CullLight(VisualThing t)
        {
            Vector3D lightToCamera = (cameraposition - t.CenterV3D).GetNormal();
            double angdiff = Vector3D.DotProduct(lightToCamera, cameravector);
            if (angdiff <= 0)
                return true; // light in front of the camera. it's not negative because I don't want to calculate things twice and need the vector to point at camera.
            // otherwise check light size: large lights might have center on the back, but radius in front of the camera.
            Vector3D lightToCameraWithRadius = (cameraposition - (t.CenterV3D + lightToCamera * t.LightRadius)).GetNormal();
            double angdiffWithRadius = Vector3D.DotProduct(lightToCameraWithRadius, cameravector);
            if (angdiffWithRadius <= 0)
                return true; // light's radius extension is in front of the camera.
            return false;
        }

        //mxd
        private void UpdateLights()
		{
			// Calculate distance to camera
			foreach(VisualThing t in lightthings) t.CalculateCameraDistance(cameraposition);

			// Sort by it, closer ones first
			lightthings.Sort((t1, t2) => Math.Sign(t1.CameraDistance - t2.CameraDistance));

            // Gather the closest
            List<VisualThing> tl = new List<VisualThing>(lightthings.Count);
            // Break on either end of things of max dynamic lights reached
            for (int i = 0; i < lightthings.Count && tl.Count < General.Settings.GZMaxDynamicLights; i++)
            {
                // Make sure we can see this light at all
                if (!CullLight(lightthings[i]))
                    continue;
                // A drawn lightmap already holds the baked lights, as the engine drops them at runtime
                if (lightmapdrawn && lightthings[i].LightType.LightRenderStyle == GZGeneral.LightRenderStyle.LIGHTMAP)
                    continue;
                tl.Add(lightthings[i]);
            }

            // Update the array
			lightthings = tl;

			// Sort things by light render style
			lightthings.Sort((t1, t2) => Math.Sign(t1.LightType.LightRenderStyle - t2.LightType.LightRenderStyle));
			lightOffsets = new int[4];

			foreach(VisualThing t in lightthings) 
			{
				//add light to apropriate array.
				switch(t.LightType.LightRenderStyle) 
				{
					case GZGeneral.LightRenderStyle.NORMAL:
					case GZGeneral.LightRenderStyle.VAVOOM: lightOffsets[0]++; break;
					case GZGeneral.LightRenderStyle.ADDITIVE: lightOffsets[2]++; break;
                    case GZGeneral.LightRenderStyle.SUBTRACTIVE: lightOffsets[3]++; break;
					case GZGeneral.LightRenderStyle.LIGHTMAP: // Static lights look the same as attenuated lights
					default: lightOffsets[1]++; break; // attenuated
				}
			}
		}

		//mxd.
		//I never particularly liked old ThingCages, so I wrote this instead.
		//It should render faster and it has fancy arrow! :)
		private void RenderThingCages() 
		{
			graphics.SetAlphaBlendEnable(true);
			graphics.SetAlphaTestEnable(false);
			graphics.SetZWriteEnable(false);
			graphics.SetSourceBlend(Blend.SourceAlpha);
			graphics.SetDestinationBlend(Blend.SourceAlpha);

			graphics.SetShader(ShaderName.world3d_constant_color);

			foreach(VisualThing t in allthings)
			{
				// Setup color
				Color4 thingcolor;
				if(t.Selected && showselection) 
				{
					thingcolor = General.Colors.Selection3D.ToColorValue();
				} 
				else
				{
					thingcolor = t.CageColor;
					if(t != highlighted) thingcolor.Alpha = 0.6f;
				}
				graphics.SetUniform(UniformName.vertexColor, thingcolor);

				//Render cage
				graphics.SetVertexBuffer(t.CageBuffer);
				graphics.Draw(PrimitiveType.LineList, 0, t.CageLength);
			}
        }

		//mxd
		private void RenderVertices() 
		{
			if(visualvertices == null) return;

			graphics.SetAlphaBlendEnable(true);
			graphics.SetAlphaTestEnable(false);
			graphics.SetZWriteEnable(false);
			graphics.SetSourceBlend(Blend.SourceAlpha);
			graphics.SetDestinationBlend(Blend.SourceAlpha);

            graphics.SetShader(ShaderName.world3d_constant_color);

			foreach(VisualVertex v in visualvertices) 
			{
				world = v.Position;
                graphics.SetUniform(UniformName.world, ref world);

                // Setup color
                Color4 color;
				if(v.Selected && showselection) 
				{
					color = General.Colors.Selection3D.ToColorValue();
				} 
				else 
				{
					color = v.HaveHeightOffset ? General.Colors.InfoLine.ToColorValue() : General.Colors.Vertices.ToColorValue();
					if(v != highlighted) color.Alpha = 0.6f;
				}
                graphics.SetUniform(UniformName.vertexColor, color);

				//Commence drawing!!11
				graphics.SetVertexBuffer(v.CeilingVertex ? vertexhandle.Upper : vertexhandle.Lower);
				graphics.Draw(PrimitiveType.LineList, 0, 8);
			}
        }

		private void RenderSlopeHandles()
		{
			if (visualslopehandles == null || !showselection) return;

			graphics.SetAlphaBlendEnable(true);
			graphics.SetAlphaTestEnable(false);
			graphics.SetZWriteEnable(false);
			graphics.SetSourceBlend(Blend.SourceAlpha);
			graphics.SetDestinationBlend(Blend.InverseSourceAlpha);

			graphics.SetShader(ShaderName.world3d_slope_handle);

			foreach (VisualSlope handle in visualslopehandles)
			{
				PixelColor color = General.Colors.Vertices;

				if (handle.Pivot)
					color = General.Colors.Guideline;
				else if (handle.Selected)
					color = General.Colors.Selection3D;
				else if (handle == highlighted)
					color = General.Colors.Highlight3D;
				else if (handle.SmartPivot)
					color = General.Colors.Vertices;

				world = handle.Position;
				graphics.SetUniform(UniformName.world, ref world);
				graphics.SetUniform(UniformName.vertexColor, color.ToColorValue());

				if (handle.Type == VisualSlopeType.Line)
				{
					graphics.SetUniform(UniformName.slopeHandleLength, (float)handle.Length);
					graphics.SetVertexBuffer(visualslopehandle.LineGeometry);
					graphics.Draw(PrimitiveType.TriangleList, 0, 2);
				}
				else if (handle.Type == VisualSlopeType.Vertex)
				{
					graphics.SetUniform(UniformName.slopeHandleLength, 1.0f);
					graphics.SetVertexBuffer(visualslopehandle.VertexGeometry);
					graphics.Draw(PrimitiveType.TriangleList, 0, 1);
				}
			}
		}

		//mxd
		private void RenderArrows(ICollection<Line3D> lines) { RenderArrows(lines, Blend.SourceAlpha); }

		private void RenderArrows(ICollection<Line3D> lines, Blend destblend)
		{
			// Calculate required points count
			if(lines.Count == 0) return;
			int pointscount = 0;
			foreach(Line3D line in lines) pointscount += (line.RenderArrowhead ? 6 : 2); // 4 extra points for the arrowhead
			if(pointscount < 2) return;
			
			//create vertices
			WorldVertex[] verts = new WorldVertex[pointscount];
			const float scaler = 20f;
			pointscount = 0;

			foreach(Line3D line in lines)
			{
				int color = line.Color.ToInt();

				// Add regular points
				verts[pointscount].x = (float)line.Start.x;
				verts[pointscount].y = (float)line.Start.y;
				verts[pointscount].z = (float)line.Start.z;
				verts[pointscount].c = color;
				pointscount++;

				verts[pointscount].x = (float)line.End.x;
				verts[pointscount].y = (float)line.End.y;
				verts[pointscount].z = (float)line.End.z;
				verts[pointscount].c = color;
				pointscount++;

				// Add arrowhead
				if(line.RenderArrowhead)
				{
					double nz = line.GetDelta().GetNormal().z * scaler;
					double angle = line.GetAngle();
					Vector3D a1 = new Vector3D(line.End.x - scaler * Math.Sin(angle - 0.46f), line.End.y + scaler * Math.Cos(angle - 0.46f), line.End.z - nz);
					Vector3D a2 = new Vector3D(line.End.x - scaler * Math.Sin(angle + 0.46f), line.End.y + scaler * Math.Cos(angle + 0.46f), line.End.z - nz);

					verts[pointscount] = verts[pointscount - 1];
					verts[pointscount + 1].x = (float)a1.x;
					verts[pointscount + 1].y = (float)a1.y;
					verts[pointscount + 1].z = (float)a1.z;
					verts[pointscount + 1].c = color;

					verts[pointscount + 2] = verts[pointscount - 1];
					verts[pointscount + 3].x = (float)a2.x;
					verts[pointscount + 3].y = (float)a2.y;
					verts[pointscount + 3].z = (float)a2.z;
					verts[pointscount + 3].c = color;

					pointscount += 4;
				}
			}

			VertexBuffer vb = new VertexBuffer();
			graphics.SetBufferData(vb, verts);
			
			//begin rendering
			graphics.SetAlphaBlendEnable(true);
			graphics.SetAlphaTestEnable(false);
			graphics.SetZWriteEnable(false);
			graphics.SetSourceBlend(Blend.SourceAlpha);
			graphics.SetDestinationBlend(destblend);

            graphics.SetShader(ShaderName.world3d_vertex_color);

			world = Matrix.Identity;
            graphics.SetUniform(UniformName.world, ref world);

            //render
            graphics.SetVertexBuffer(vb);
			graphics.Draw(PrimitiveType.LineList, 0, pointscount / 2);

			// Done
            vb.Dispose();
		}

		// Material layer images bind after the brightmap (2) and the seven custom shader textures (3-9)
		private const int FirstLayerUnit = 10, LayerUnits = 4;

		private static bool MaterialImageReady(ImageData image)
		{
			return image != null && image.IsImageLoaded && !image.LoadFailed;
		}

		// Layers are bound for geometry only: sprites get no dynamic lights and UZDoom gives them no world normal
		private ResolvedMaterial BindMaterial(ImageData image, bool clamp, bool layers, bool animate = false)
		{
			ResolvedMaterial material = General.Settings.GZDrawMaterials && !General.Settings.ClassicRendering && !fullbrightness ? General.Map.Data.GetMaterial(image, animate) : null;
			ImageData brightmap = material == null ? null : material.Brightmap;
			bool ready = brightmap != null && brightmap.IsImageLoaded && !brightmap.LoadFailed;
			graphics.SetTexture(ready ? brightmap.Texture : null, 2);
			graphics.SetUniform(UniformName.brightmapEnabled, ready);
			graphics.SetSamplerFilter(General.Settings.VisualBilinear ? TextureFilter.Linear : TextureFilter.Nearest,
				General.Settings.VisualBilinear ? TextureFilter.Linear : TextureFilter.Nearest, MipmapFilter.Linear, General.Settings.FilterAnisotropy, 2);
			graphics.SetSamplerState(clamp ? TextureAddress.Clamp : TextureAddress.Wrap, 2);
			for(int unit = 3; unit < 10; unit++)
			{
				ImageData custom = material != null && unit - 3 < material.Textures.Length ? material.Textures[unit - 3] : null;
				graphics.SetTexture(custom != null && custom.IsImageLoaded && !custom.LoadFailed ? custom.Texture : null, unit);
				graphics.SetSamplerFilter(General.Settings.VisualBilinear ? TextureFilter.Linear : TextureFilter.Nearest,
					General.Settings.VisualBilinear ? TextureFilter.Linear : TextureFilter.Nearest, MipmapFilter.Linear, General.Settings.FilterAnisotropy, unit);
				graphics.SetSamplerState(clamp ? TextureAddress.Clamp : TextureAddress.Wrap, unit);
			}
			ImageData[] layerimages = layers && material != null ? material.Layers : new ImageData[0];
			for(int unit = FirstLayerUnit; unit < FirstLayerUnit + LayerUnits; unit++)
			{
				ImageData layer = unit - FirstLayerUnit < layerimages.Length ? layerimages[unit - FirstLayerUnit] : null;
				graphics.SetTexture(MaterialImageReady(layer) ? layer.Texture : null, unit);
				graphics.SetSamplerFilter(General.Settings.VisualBilinear ? TextureFilter.Linear : TextureFilter.Nearest,
					General.Settings.VisualBilinear ? TextureFilter.Linear : TextureFilter.Nearest, MipmapFilter.Linear, General.Settings.FilterAnisotropy, unit);
				graphics.SetSamplerState(clamp ? TextureAddress.Clamp : TextureAddress.Wrap, unit);
			}
			if(layerimages.Length > 0)
				graphics.SetUniform(UniformName.specularMaterial, new Vector2f(material.Definition.Glossiness ?? GldefsMaterial.DefaultGlossiness,
					material.Definition.SpecularLevel ?? GldefsMaterial.DefaultSpecularLevel));
			return material;
		}

		private ShaderName MaterialShader(ResolvedMaterial material, ShaderName builtin, bool fog, bool vertexcolor, bool layers)
		{
			if(material == null) return builtin;
			UserShaderProgram program = material.Program;
			if(material.Model != MaterialModel.Default)
			{
				// A layered program samples every layer, so it waits for them; a user shader of the model's type wins
				if(!layers) return builtin;
				foreach(ImageData image in material.Layers) if(!MaterialImageReady(image)) return builtin;
				if(program == null || !program.Usable) program = material.LayeredProgram;
			}
			if(program == null || !program.Usable) return builtin;
			if(program == material.Program)
				foreach(ImageData image in material.Textures) if(!MaterialImageReady(image)) return builtin;
			graphics.SetUniform(UniformName.fogEnabled, fog);
			graphics.SetUniform(UniformName.useVertexColorUniform, vertexcolor);
			graphics.SetUniform(UniformName.disableAlphaTest, material.Definition.DisableAlphaTest);
			float speed = material.Definition.Speed;
			// Preserve each program's last timer when Zandronum skips a nonpositive-speed update.
			graphics.SetUniform(UniformName.timer, program.IsWarp ? (float)(Clock.CurrentTime / 1000.0 * speed)
				: program.GetTimer(UserShaderBuilder.Dialect(General.Map.Config.MaterialEngineName), speed, Clock.CurrentTime / 1000.0));
			return program.Index;
		}

		private void UnbindMaterials()
		{
			graphics.SetUniform(UniformName.brightmapEnabled, false);
			for(int unit = 2; unit < RenderDevice.MaxTextureUnits; unit++)
				if(unit != LightmapUnit) graphics.SetTexture(null, unit);
		}

		// The baked lightmap atlas (texture15), after the material layer units
		private const int LightmapUnit = FirstLayerUnit + LayerUnits;

		// Binds the current lightmap preview's atlas, uploading it when the preview changed; sets lightmapdrawn
		private void BindLightmap()
		{
			LightmapPreview preview = General.Map != null ? General.Map.LightmapPreview : null;
			long version = General.Map != null ? General.Map.LightmapSourceVersion : 0;
			if(lightmapatlassource != null && version != lightmapatlasversion) DisposeLightmapAtlas();
			if(preview != null && preview != lightmapatlassource)
			{
				DisposeLightmapAtlas();
				lightmapatlas = CreateLightmapAtlas(preview);
				lightmapatlassource = preview;
				lightmapatlasversion = version;
			}

			lightmapdrawn = preview != null && lightmapatlas != null && !fullbrightness && !General.Settings.ClassicRendering;
			thingprobes = lightmapdrawn ? preview.Probes : null;
			graphics.SetTexture(lightmapdrawn ? lightmapatlas : null, LightmapUnit);
			if(lightmapdrawn)
			{
				graphics.SetSamplerFilter(TextureFilter.Linear, TextureFilter.Linear, MipmapFilter.None, 0f, LightmapUnit);
				graphics.SetSamplerState(TextureAddress.Clamp, LightmapUnit);
			}
			graphics.SetUniform(UniformName.lightmapinfo, lightmapdrawn ? new Vector4f(1f, preview.LayerCount, 0.5f / preview.TextureSize, 0f) : new Vector4f(0f, 1f, 0f, 0f));
		}

		// The layers stacked vertically in one texture (LightmapData caps its height), one upload per layer; null on failure
		private Texture CreateLightmapAtlas(LightmapPreview preview)
		{
			int size = preview.TextureSize, layers = preview.LayerCount;
			if(size < 1 || layers < 1) return null;

			long start = Clock.CurrentTime;
			Texture atlas = new Texture(size, size * layers, TextureFormat.Rgba16f);
			try
			{
				for(int i = 0; i < layers; i++) graphics.SetPixelsRect(atlas, 0, i * size, size, size, preview.GetLayerRgba(i));
			}
			catch(Exception e)
			{
				atlas.Dispose();
				General.ErrorLogger.Add(ErrorType.Warning, "Lightmap preview: the lightmap could not be uploaded (" + e.Message + ").");
				return null;
			}
			General.WriteLogLine("Lightmap preview: uploaded " + layers + " layer" + (layers == 1 ? "" : "s") + " of " + size + "x" + size + " in " + (Clock.CurrentTime - start) + " ms");
			return atlas;
		}

		private void DisposeLightmapAtlas()
		{
			if(lightmapatlas != null) lightmapatlas.Dispose();
			lightmapatlas = null;
			lightmapatlassource = null;
			lightmapdrawn = false;
			thingprobes = null;
		}

		// This performs a single render pass
		private void RenderSinglePass(Dictionary<ImageData, List<VisualGeometry>> geopass, Dictionary<ImageData, List<VisualThing>> thingspass, List<VisualThing> lights)
		{
			ImageData curtexture;
			ShaderName currentshaderpass = shaderpass;
			ShaderName highshaderpass = (ShaderName)(shaderpass + 2);
			bool countruns = FrameTiming.Counting;
			SurfaceDrawState lastrun = new SurfaceDrawState();

            // Begin rendering with this shader
            graphics.SetShader(shaderpass);

            surfacelights.Begin(lights);

            graphics.SetUniform(UniformName.lightsEnabled, lights.Count > 0);
            graphics.SetUniform(UniformName.ignoreNormals, false);

            graphics.SetUniform(UniformName.useLightStrength, General.Map.Data.MapInfo.LightAttenuationMode == "InverseSquare");

            // volte: Set textures for classic lighting
            if (classicLightingColorMap != null)
            {
	            graphics.SetUniform(UniformName.colormapSize, new Vector2i(classicLightingColorMapTex.Width, classicLightingColorMapTex.Height));
	            graphics.SetTexture(classicLightingColorMapTex, 1);
	            graphics.SetSamplerFilter(TextureFilter.Nearest, TextureFilter.Nearest, MipmapFilter.None, 0, 1);
	            graphics.SetSamplerState(TextureAddress.Clamp, 1);
            }

            // Render the geometry collected
            foreach (KeyValuePair<ImageData, List<VisualGeometry>> group in geopass)
			{
				curtexture = group.Key;

        // Apply texture
        ImageData bound = animatetextures ? General.Map.Data.ResolveAnimatedImage(curtexture, UseIndexedTexture) : curtexture;
        Texture texture = UseIndexedTexture ? bound.IndexedTexture : bound.Texture;
        graphics.SetTexture(texture);
        graphics.SetUniform(UniformName.drawPaletted, texture.UserData == ImageData.TEXTURE_INDEXED);
				ResolvedMaterial material = BindMaterial(bound, false, true, animatetextures);

				//mxd. Sort geometry by sector index
				group.Value.Sort((g1, g2) => g1.Sector.Sector.FixedIndex - g2.Sector.Sector.FixedIndex);

				// Go for all geometry that uses this texture
				VisualSector sector = null;
				bool runbreak = true; // a texture group, a light set change or a sector update starts a new run
				
				foreach(VisualGeometry g in group.Value)
				{
					if(SelectSurfaceLights(g.BoundingBox)) runbreak = true;

					// Changing sector?
					if(!object.ReferenceEquals(g.Sector, sector))
					{
						// Update the sector if needed
						if(g.Sector.NeedsUpdateGeo) { g.Sector.Update(graphics); runbreak = true; }

						// Only do this sector when a vertexbuffer is created
						//mxd. No Map means that sector was deleted recently, I suppose
						if(g.Sector.GeometryBuffer != null && g.Sector.Sector.Map != null) 
						{
							// Change current sector
							sector = g.Sector;

							// Set stream source
							graphics.SetVertexBuffer(sector.GeometryBuffer);
						}
						else
						{
							sector = null;
						}
					}

                    if (sector != null) 
					{
						// Determine the shader pass we want to use for this object
						ShaderName wantedshaderpass = (((g == highlighted) && showhighlight) || (g.Selected && showselection)) ? highshaderpass : shaderpass;

						//mxd. Render fog?
						bool fogpass = FogPass(sector.Sector);
						if(fogpass)
							wantedshaderpass += 8;
						wantedshaderpass = MaterialShader(material, wantedshaderpass, fogpass, false, true);

						// Switch shader pass?
						if(currentshaderpass != wantedshaderpass)
						{
							graphics.SetShader(wantedshaderpass);
							currentshaderpass = wantedshaderpass;

							//mxd. Set variables for fog rendering?
							if(fogpass || General.Settings.ClassicRendering || material != null)
							{
                                graphics.SetUniform(UniformName.modelnormal, Matrix.Identity);
                            }
						}
						
						// volte: set sector light level for classic rendering mode
						graphics.SetUniform(UniformName.sectorLightLevel, sector.Sector.Brightness);

						// The sector light needs the camera in every pass
						graphics.SetUniform(UniformName.campos, new Vector4f((float)cameraposition.x, (float)cameraposition.y, (float)cameraposition.z, g.FogFactor));
						Vector4f lightparams = SectorLightParams(sector.Sector);
						graphics.SetUniform(UniformName.lightparams, lightparams);
						bool sendfogcolor = fogpass || General.Settings.ClassicRendering || material != null;
						if(sendfogcolor)
							graphics.SetUniform(UniformName.sectorfogcolor, sector.Sector.FogColor);

						// Set the colors to use
						Color4 highlight = CalculateHighlightColor((g == highlighted) && showhighlight, (g.Selected && showselection));
						graphics.SetUniform(UniformName.highlightcolor, highlight);

                        // [ZZ] include desaturation factor
                        graphics.SetUniform(UniformName.desaturation, (float)sector.Sector.Desaturation);

						// Skew
						graphics.SetUniform(UniformName.skew, g.Skew);
						SetGlowUniforms(g);

						if(countruns)
						{
							SurfaceDrawState state = new SurfaceDrawState {
								Shader = wantedshaderpass, Fog = fogpass, SectorLightLevel = sector.Sector.Brightness, FogFactor = g.FogFactor,
								LightParams = lightparams, SendFogColor = sendfogcolor, SectorFogColor = sector.Sector.FogColor,
								Highlight = highlight, Desaturation = (float)sector.Sector.Desaturation, Skew = g.Skew,
								GlowTopColor = g.GlowTopColor, GlowBottomColor = g.GlowBottomColor,
								GlowTopPlane = g.GlowTopPlane, GlowBottomPlane = g.GlowBottomPlane };
							if(runbreak || !state.SameAs(ref lastrun)) georuns++;
							geosurfaces++;
							lastrun = state;
							runbreak = false;
						}

						// Render!
						graphics.Draw(PrimitiveType.TriangleList, g.VertexOffset, g.Triangles);
					}
				}
			}

			FrameTiming.Lap(FrameBucket.Geometry);
			// Done with geometry, reset potentially lingering skew setting
			graphics.SetUniform(UniformName.skew, new Vector2f(0.0f, 0.0f));
			SetGlowUniforms(null);

			graphics.SetUniform(UniformName.lightsEnabled, false);

            // Get things for this pass
            if (thingspass.Count > 0)
			{
				// Texture addressing
				graphics.SetSamplerState(TextureAddress.Clamp);
				graphics.SetCullMode(Cull.None); //mxd. Disable backside culling, because otherwise sprites with positive ScaleY and negative ScaleX will be facing away from the camera...

				Color4 vertexcolor = new Color4(); //mxd

				// Render things collected
				foreach(KeyValuePair<ImageData, List<VisualThing>> group in thingspass)
				{
					if(group.Key is UnknownImage) continue;
					
					curtexture = group.Key;

          // Apply texture
          Texture texture = UseIndexedTexture ? curtexture.IndexedTexture : curtexture.Texture;
          graphics.SetTexture(texture);
          graphics.SetUniform(UniformName.drawPaletted, texture.UserData == ImageData.TEXTURE_INDEXED);
					ResolvedMaterial material = BindMaterial(curtexture, true, false);

					// Render all things with this texture
					foreach(VisualThing t in group.Value)
					{
						// Update buffer if needed
						t.Update();

						//mxd. Check 3D distance. Check against MaxValue to save doing GetLenthSq if there's not DistanceCheck defined
						if (t.Info.DistanceCheckSq < double.MaxValue)
						{
							t.CalculateCameraDistance(cameraposition);

							if (t.CameraDistance > t.Info.DistanceCheckSq)
								continue;
						}

						// Only do this sector when a vertexbuffer is created
						if (t.GeometryBuffer != null) 
						{
							// Determine the shader pass we want to use for this object
							ShaderName wantedshaderpass = (((t == highlighted) && showhighlight) || (t.Selected && showselection)) ? highshaderpass : shaderpass;

							// Coloured fog (and every fog under the Editor model) uses the fog programs
							bool fogpass = FogPass(t.Thing.Sector);
							if(fogpass)
								wantedshaderpass += 8;

							//mxd. Create the matrix for positioning 
							world = CreateThingPositionMatrix(t);

							//mxd. If current thing is light - set it's color to light color
							int vertexlight = 0;
							Color4 vertexadd = new Color4();
							bool usevertexcolor = false;
							if(t.LightType != null && t.LightType.LightInternal && t.LightType.LightType != GZGeneral.LightType.SUN && !fullbrightness && !General.Settings.ClassicRendering) 
							{
								wantedshaderpass += 4; // Render using one of passes, which uses World3D.VertexColor
								vertexcolor = t.LightColor;
								usevertexcolor = true;
							}
							//mxd. Check if Thing is affected by dynamic lights and set color accordingly
							else if(General.Settings.GZDrawLightsMode != LightRenderMode.NONE && !fullbrightness && !General.Settings.ClassicRendering && lightthings.Count > 0)
							{
								Color4 litcolor = GetLitColorForThing(t);
								if(litcolor.ToArgb() != 0)
								{
									wantedshaderpass += 4; // Render using one of passes, which uses World3D.VertexColor
									vertexcolor = new Color4(t.VertexColor);
									vertexlight = t.VertexLight;
									vertexadd = litcolor;
									usevertexcolor = true;
								}
							}
							else
							{
								vertexcolor = new Color4();
							}

							// Switch shader pass?
							wantedshaderpass = MaterialShader(material, wantedshaderpass, fogpass, usevertexcolor, false);
							if(currentshaderpass != wantedshaderpass) 
							{
								graphics.SetShader(wantedshaderpass);
								currentshaderpass = wantedshaderpass;
							}

							if(fogpass || General.Settings.ClassicRendering || material != null)
								graphics.SetUniform(UniformName.modelnormal, Matrix.Identity);
							graphics.SetUniform(UniformName.campos, new Vector4f((float)cameraposition.x, (float)cameraposition.y, (float)cameraposition.z, t.FogFactor));
							SetSectorLightParams(t.Thing.Sector);

							// Set the colors to use
							if (t.Thing.Sector != null)
							{
								graphics.SetUniform(UniformName.sectorLightLevel, t.Thing.Sector.Brightness);
								graphics.SetUniform(UniformName.sectorfogcolor, t.Thing.Sector.FogColor);
							}
							else graphics.SetUniform(UniformName.sectorfogcolor, new Color4());
                            graphics.SetUniform(UniformName.vertexColor, vertexcolor);
                            graphics.SetUniform(UniformName.lightoverride, LightModel.LightUniform(vertexlight));
                            SetClassicThingLight(t);
                            graphics.SetUniform(UniformName.vertexColorAdd, vertexadd);
                            SetThingProbe(t, false);
                            graphics.SetUniform(UniformName.highlightcolor, CalculateHighlightColor((t == highlighted) && showhighlight, (t.Selected && showselection)));

                            // [ZZ] check if we want stencil
                            graphics.SetUniform(UniformName.stencilColor, t.StencilColor.ToColorValue());

                            // [ZZ] apply desaturation
                            if (t.Thing.Sector != null)
                                graphics.SetUniform(UniformName.desaturation, (float)t.Thing.Sector.Desaturation);
                            else graphics.SetUniform(UniformName.desaturation, 0.0f);

                            // Apply changes
                            graphics.SetUniform(UniformName.world, world);

                            // Apply buffer
                            graphics.SetVertexBuffer(t.GeometryBuffer);

							// Render!
							graphics.Draw(PrimitiveType.TriangleList, 0, t.Triangles);
                        }
					}

                    // [ZZ]
                    graphics.SetUniform(UniformName.stencilColor, new Color4(1f, 1f, 1f, 0f));
                    ResetThingLight();
                }

                // Texture addressing
                graphics.SetSamplerState(TextureAddress.Wrap);
				graphics.SetCullMode(Cull.Clockwise); //mxd
			}
			UnbindMaterials();
			FrameTiming.Lap(FrameBucket.Things);
		}

		// The map's light model for the sector light in the shaders
		private void SetLightModelUniform()
		{
			LightModelSettings s = LightModel.ResolveForMap(General.Settings.GZDrawFog);
			lightsettings = s;
			graphics.SetUniform(UniformName.lightmodel, new Vector4f((float)s.Kind, s.DoomCurve ? 1f : 0f, s.HardwareMode, s.Distance ? 1f : 0f));
			SetSectorLightParams(null);
		}

		// Whether a sector's fog is drawn by the fog programs (the +8 shader passes)
		private bool FogPass(Sector s)
		{
			return General.Settings.GZDrawFog && !fullbrightness && !General.Settings.ClassicRendering && s != null && s.FogMode != SectorFogMode.NONE
				&& LightModel.UsesFogPrograms(lightsettings, s.HasBlackFade);
		}

		// Fog boundaries take their own program, and draw only where the fog programs run; false skips the geometry
		internal static bool TranslucentGeometryProgram(VisualGeometryType type, bool fogpass, ref ShaderName program)
		{
			if(type != VisualGeometryType.FOG_BOUNDARY) return true;
			program = ShaderName.world3d_fogboundary;
			return fogpass;
		}

		// The sector light's per-sector parameters (black fog density) for the geometry or thing drawn next
		private void SetSectorLightParams(Sector s)
		{
			graphics.SetUniform(UniformName.lightparams, SectorLightParams(s));
		}

		private Vector4f SectorLightParams(Sector s)
		{
			float density = s != null ? LightModel.BlackFogDensity(lightsettings, s.HasBlackFade, VisualGeometry.SectorFogDensity(s)) : -1f;
			return new Vector4f(lightsettings.GlobVis, density, 0f, 0f);
		}

		// Clears the thing light uniforms so the geometry drawn next reads its own vertex light
		private void ResetThingLight()
		{
			graphics.SetUniform(UniformName.lightoverride, new Vector4f());
			graphics.SetUniform(UniformName.vertexColorAdd, new Color4());
			graphics.SetUniform(UniformName.thingprobe, new Vector4f());
			graphics.SetUniform(UniformName.classicLightOverride, 0);
		}

		// Classic rendering lights a sprite at its unglowed level, as the software renderer has no sprite glow
		private void SetClassicThingLight(VisualThing t)
		{
			graphics.SetUniform(UniformName.classicLightOverride, General.Settings.ClassicRendering ? t.ClassicLight : 0);
		}

		// The baked probe light of a thing (the engine skips fullbright sprites, never models), or none
		private void SetThingProbe(VisualThing t, bool model)
		{
			bool lit = thingprobes != null && (model || !(t.LightType != null && t.LightType.LightInternal) && t.Thing.Type != 9875 && !t.Info.Bright);
			if(!lit)
			{
				graphics.SetUniform(UniformName.thingprobe, new Vector4f());
				return;
			}
			Vector3f c = t.ActorCenter;
			if(t.ProbeGrid != thingprobes || t.ProbeAt != c)
			{
				Vector3f color;
				t.ProbeColor = thingprobes.TryFind(c.X, c.Y, c.Z, out color) ? new Vector4f(color.X, color.Y, color.Z, 1f) : new Vector4f();
				t.ProbeGrid = thingprobes;
				t.ProbeAt = c;
			}
			graphics.SetUniform(UniformName.thingprobe, t.ProbeColor);
		}

		// Wall glow of one geometry, or none
		private void SetGlowUniforms(VisualGeometry g)
		{
			graphics.SetUniform(UniformName.glowTopColor, g != null ? g.GlowTopColor : new Vector4f());
			graphics.SetUniform(UniformName.glowBottomColor, g != null ? g.GlowBottomColor : new Vector4f());
			graphics.SetUniform(UniformName.glowTopPlane, g != null ? g.GlowTopPlane : new Vector4f());
			graphics.SetUniform(UniformName.glowBottomPlane, g != null ? g.GlowBottomPlane : new Vector4f());
		}

		//mxd
		private void RenderTranslucentPass(List<VisualGeometry> geopass, List<VisualThing> thingspass, List<VisualThing> lights)
		{
			ShaderName currentshaderpass = shaderpass;
			ShaderName highshaderpass = (ShaderName)(shaderpass + 2);

			// Sort geometry by camera distance. First vertex of the BoundingBox is it's center
            geopass.Sort(delegate(VisualGeometry vg1, VisualGeometry vg2)
			{

                if (vg1 == vg2)
                    return 0;

                double dist1, dist2;
                Vector3D cameraPos = General.Map.VisualCamera.Position;
                Vector2D cameraPos2 = new Vector2D(cameraPos);

                // if one of the things being compared is a plane, use easier formula. (3d floor compatibility)
                if (vg1.GeometryType == VisualGeometryType.FLOOR || vg1.GeometryType == VisualGeometryType.CEILING ||
                    vg2.GeometryType == VisualGeometryType.FLOOR || vg2.GeometryType == VisualGeometryType.CEILING)
                {
                    // more magic
                    dist1 = Math.Abs(vg1.BoundingBox[0].z - cameraPos.z);
                    dist2 = Math.Abs(vg2.BoundingBox[0].z - cameraPos.z);
                }
                else
                {
                    dist1 = (General.Map.VisualCamera.Position - vg1.BoundingBox[0]).GetLengthSq();
                    dist2 = (General.Map.VisualCamera.Position - vg2.BoundingBox[0]).GetLengthSq();
                }

                return (int)(dist2 - dist1);

			});

			ImageData curtexture = null;
			VisualSector sector = null;
			RenderPass currentpass = RenderPass.Solid;
			ResolvedMaterial material = null;

			// Begin rendering with this shader
			graphics.SetShader(shaderpass);


            surfacelights.Begin(lights);

            graphics.SetUniform(UniformName.lightsEnabled, lights.Count > 0);
            graphics.SetUniform(UniformName.ignoreNormals, false);

            graphics.SetUniform(UniformName.useLightStrength, General.Map.Data.MapInfo.LightAttenuationMode == "InverseSquare");

            // Go for all geometry
            foreach (VisualGeometry g in geopass)
			{
                SelectSurfaceLights(g.BoundingBox);

                // Change blend mode?
                if (g.RenderPass != currentpass)
				{
					switch(g.RenderPass)
					{
						case RenderPass.Additive:
							graphics.SetDestinationBlend(Blend.One);
							break;

						case RenderPass.Alpha:
							graphics.SetDestinationBlend(Blend.InverseSourceAlpha);
							break;
					}

					currentpass = g.RenderPass;
				}

				// Change texture?
				if(!object.ReferenceEquals(g.Texture, curtexture))
				{
					curtexture = g.Texture;

					// Apply texture
					ImageData bound = animatetextures ? General.Map.Data.ResolveAnimatedImage(curtexture, UseIndexedTexture) : curtexture;
					Texture texture = UseIndexedTexture ? bound.IndexedTexture : bound.Texture;
					graphics.SetTexture(texture);
					graphics.SetUniform(UniformName.drawPaletted, texture.UserData == ImageData.TEXTURE_INDEXED);
					material = BindMaterial(bound, false, true, animatetextures);
					
				}

				// Changing sector?
				if(!object.ReferenceEquals(g.Sector, sector))
				{
					// Update the sector if needed
					if(g.Sector.NeedsUpdateGeo) g.Sector.Update(graphics);

					// Only do this sector when a vertexbuffer is created
					//mxd. No Map means that sector was deleted recently, I suppose
					if(g.Sector.GeometryBuffer != null && g.Sector.Sector.Map != null)
					{
						// Change current sector
						sector = g.Sector;

						// Set stream source
						graphics.SetVertexBuffer(sector.GeometryBuffer);
					}
					else
					{
						sector = null;
					}
				}

                if (sector != null)
                {
                    // Determine the shader pass we want to use for this object
                    ShaderName wantedshaderpass = (((g == highlighted) && showhighlight) || (g.Selected && showselection)) ? highshaderpass : shaderpass;

                    //mxd. Render fog?
                    bool fogpass = FogPass(sector.Sector);
                    if (fogpass)
                        wantedshaderpass += 8;
					wantedshaderpass = MaterialShader(material, wantedshaderpass, fogpass, false, true);
					if(!TranslucentGeometryProgram(g.GeometryType, fogpass, ref wantedshaderpass)) continue;

                    // Switch shader pass?
                    if (currentshaderpass != wantedshaderpass)
                    {
                        graphics.SetShader(wantedshaderpass);
                        currentshaderpass = wantedshaderpass;

                        //mxd. Set variables for fog rendering?
                        if (fogpass || General.Settings.ClassicRendering || material != null)
                        {
                            graphics.SetUniform(UniformName.modelnormal, Matrix.Identity);
                        }
                    }

                    // The sector light needs the camera in every pass
                    graphics.SetUniform(UniformName.campos, new Vector4f((float)cameraposition.x, (float)cameraposition.y, (float)cameraposition.z, g.FogFactor));
                    SetSectorLightParams(sector.Sector);

                    //
                    graphics.SetUniform(UniformName.desaturation, (float)sector.Sector.Desaturation);

					// Skew
					graphics.SetUniform(UniformName.skew, g.Skew);
					SetGlowUniforms(g);

					// Set the colors to use
					graphics.SetUniform(UniformName.sectorfogcolor, sector.Sector.FogColor);
                    graphics.SetUniform(UniformName.highlightcolor, CalculateHighlightColor((g == highlighted) && showhighlight, (g.Selected && showselection)));

                    // Render!
                    graphics.Draw(PrimitiveType.TriangleList, g.VertexOffset, g.Triangles);
                }
                else graphics.SetUniform(UniformName.desaturation, 0.0f);
            }

			// Done with geometry, reset potentially lingering skew setting
			graphics.SetUniform(UniformName.skew, new Vector2f(0.0f, 0.0f));
			SetGlowUniforms(null);

			graphics.SetUniform(UniformName.lightsEnabled, false);

            // Get things for this pass
            if (thingspass.Count > 0)
			{
				// Texture addressing
				graphics.SetSamplerState(TextureAddress.Clamp);
				graphics.SetCullMode(Cull.None); //mxd. Disable backside culling, because otherwise sprites with positive ScaleY and negative ScaleX will be facing away from the camera...

				// Sort geometry by camera distance. First vertex of the BoundingBox is it's center
				thingspass.Sort(delegate(VisualThing vt1, VisualThing vt2)
				{
					if(vt1 == vt2) return 0;
					return (int)((General.Map.VisualCamera.Position - vt2.BoundingBox[0]).GetLengthSq()
							   - (General.Map.VisualCamera.Position - vt1.BoundingBox[0]).GetLengthSq());
				});

				// Reset vars
				currentpass = RenderPass.Solid;
				curtexture = null;
				material = null;
				Color4 vertexcolor = new Color4();

				// Render things collected
				foreach(VisualThing t in thingspass)
				{
					// Update buffer if needed
					t.Update();

					//mxd. Check 3D distance. Check against MaxValue to save doing GetLenthSq if there's not DistanceCheck defined
					if (t.Info.DistanceCheckSq < double.MaxValue)
					{
						t.CalculateCameraDistance(cameraposition);

						if (t.CameraDistance > t.Info.DistanceCheckSq)
							continue;
					}

					t.UpdateSpriteFrame(); // Set correct texture, geobuffer and triangles count
					if(t.Texture is UnknownImage) continue;
					
					// Change blend mode?
					if(t.RenderPass != currentpass)
					{
						switch(t.RenderPass)
						{
							case RenderPass.Additive:
								graphics.SetDestinationBlend(Blend.One);
								break;

							case RenderPass.Alpha:
								graphics.SetDestinationBlend(Blend.InverseSourceAlpha);
								break;
						}

						currentpass = t.RenderPass;
					}

					// Change texture?
					if(!object.ReferenceEquals(t.Texture, curtexture))
					{
						curtexture = t.Texture;

						// Apply texture
						Texture texture = UseIndexedTexture ? curtexture.IndexedTexture : curtexture.Texture;
						graphics.SetTexture(texture);
						graphics.SetUniform(UniformName.drawPaletted, texture.UserData == ImageData.TEXTURE_INDEXED);
						material = BindMaterial(curtexture, true, false);
						
					}

					// Only do this sector when a vertexbuffer is created
					if(t.GeometryBuffer != null)
					{
						// Determine the shader pass we want to use for this object
						ShaderName wantedshaderpass = (((t == highlighted) && showhighlight) || (t.Selected && showselection)) ? highshaderpass : shaderpass;

						// Coloured fog (and every fog under the Editor model) uses the fog programs
						bool fogpass = FogPass(t.Thing.Sector);
						if(fogpass)
							wantedshaderpass += 8;

						//mxd. Create the matrix for positioning 
						world = CreateThingPositionMatrix(t);

						//mxd. If current thing is light - set it's color to light color
						int vertexlight = 0;
						Color4 vertexadd = new Color4();
						bool usevertexcolor = false;
						if(t.LightType != null && t.LightType.LightInternal && !fullbrightness && !General.Settings.ClassicRendering)
						{
							wantedshaderpass += 4; // Render using one of passes, which uses World3D.VertexColor
							vertexcolor = t.LightColor;
							usevertexcolor = true;
						}
						//mxd. Check if Thing is affected by dynamic lights and set color accordingly
						else if(General.Settings.GZDrawLightsMode != LightRenderMode.NONE && !fullbrightness && !General.Settings.ClassicRendering && lightthings.Count > 0)
						{
							Color4 litcolor = GetLitColorForThing(t);
							if(litcolor.ToArgb() != 0)
							{
								wantedshaderpass += 4; // Render using one of passes, which uses World3D.VertexColor
								vertexcolor = new Color4(t.VertexColor);
								vertexlight = t.VertexLight;
								vertexadd = litcolor;
								usevertexcolor = true;
							}
						}
						else
						{
							vertexcolor = new Color4();
						}

						// Switch shader pass?
						wantedshaderpass = MaterialShader(material, wantedshaderpass, fogpass, usevertexcolor, false);
						if(currentshaderpass != wantedshaderpass)
						{
							graphics.SetShader(wantedshaderpass);
							currentshaderpass = wantedshaderpass;
						}

						if(fogpass || General.Settings.ClassicRendering || material != null)
							graphics.SetUniform(UniformName.modelnormal, Matrix.Identity);
						graphics.SetUniform(UniformName.campos, new Vector4f((float)cameraposition.x, (float)cameraposition.y, (float)cameraposition.z, t.FogFactor));
						SetSectorLightParams(t.Thing.Sector);

                        // Set the colors to use
                        graphics.SetUniform(UniformName.sectorfogcolor, t.Thing.Sector.FogColor);
                        graphics.SetUniform(UniformName.vertexColor, vertexcolor);
                        graphics.SetUniform(UniformName.lightoverride, LightModel.LightUniform(vertexlight));
                        SetClassicThingLight(t);
                        graphics.SetUniform(UniformName.vertexColorAdd, vertexadd);
                        SetThingProbe(t, false);
                        graphics.SetUniform(UniformName.highlightcolor, CalculateHighlightColor((t == highlighted) && showhighlight, (t.Selected && showselection)));

                        // [ZZ] check if we want stencil
                        graphics.SetUniform(UniformName.stencilColor, t.StencilColor.ToColorValue());

                        //
                        graphics.SetUniform(UniformName.desaturation, (float)t.Thing.Sector.Desaturation);

						// Apply changes
						graphics.SetUniform(UniformName.world, world);

                        // Apply buffer
                        graphics.SetVertexBuffer(t.GeometryBuffer);

						// Render!
						graphics.Draw(PrimitiveType.TriangleList, 0, t.Triangles);
					}
				}

                // [ZZ] check if we want stencil
                graphics.SetUniform(UniformName.stencilColor, new Color4(1f, 1f, 1f, 0f));
                ResetThingLight();

                // Texture addressing
                graphics.SetSamplerState(TextureAddress.Wrap);
				graphics.SetCullMode(Cull.Clockwise); //mxd
			}
			UnbindMaterials();
		}

		//mxd
		private Matrix CreateThingPositionMatrix(VisualThing t)
		{
			// Use normal ThingRenderMode when model rendering is disabled for this thing
			ThingRenderMode rendermode = t.Thing.RenderMode;
			if((t.Thing.RenderMode == ThingRenderMode.MODEL || t.Thing.RenderMode == ThingRenderMode.VOXEL) &&
			   (General.Settings.GZDrawModelsMode == ModelRenderMode.NONE ||
			   (General.Settings.GZDrawModelsMode == ModelRenderMode.SELECTION && !t.Selected)))
			{
				rendermode = ThingRenderMode.NORMAL;
			}
			
			// Create the matrix for positioning
			switch(rendermode)
			{
				case ThingRenderMode.NORMAL:
					if(t.Info.XYBillboard) // Apply billboarding?
					{
						return Matrix.Translation(0f, 0f, -t.LocalCenterZ)
							* Matrix.RotationX((float)(Angle2D.PI - General.Map.VisualCamera.AngleZ))
							* Matrix.Translation(0f, 0f, t.LocalCenterZ)
							* billboard
							* t.Position;
					}
					return billboard * t.Position;

				case ThingRenderMode.FLATSPRITE:
				case ThingRenderMode.WALLSPRITE:
				case ThingRenderMode.MODEL:
				case ThingRenderMode.VOXEL:
					return t.Position;

				default: throw new NotImplementedException("Unknown ThingRenderMode");
			}
		}

        //mxd. Render models
        private void RenderModels(bool trans, List<VisualThing> lights) 
		{
			ShaderName shaderpass = (fullbrightness ? ShaderName.world3d_fullbright : ShaderName.world3d_main_vertexcolor);
			ShaderName currentshaderpass = shaderpass;
			ShaderName highshaderpass = (ShaderName)(shaderpass + 2);

            RenderPass currentpass = RenderPass.Solid;

            // Begin rendering with this shader
            graphics.SetShader(currentshaderpass);

            surfacelights.Begin(lights);

            graphics.SetUniform(UniformName.lightsEnabled, lights.Count > 0);
            graphics.SetUniform(UniformName.ignoreNormals, true);

            graphics.SetUniform(UniformName.useLightStrength, General.Map.Data.MapInfo.LightAttenuationMode == "InverseSquare");

            List<VisualThing> things;
            if (trans)
            {
                // Sort models by camera distance. First vertex of the BoundingBox is it's center
                translucentmodelthings.Sort((vt1, vt2) => (int)((General.Map.VisualCamera.Position - vt2.BoundingBox[0]).GetLengthSq()
                                              - (General.Map.VisualCamera.Position - vt1.BoundingBox[0]).GetLengthSq()));
                things = translucentmodelthings;
            }
            else
            {
                things = new List<VisualThing>();
                foreach (KeyValuePair<ModelData, List<VisualThing>> group in maskedmodelthings)
                    foreach (VisualThing t in group.Value)
                        things.Add(t);
            }
            
			foreach(VisualThing t in things) 
			{

                if (trans)
                {
                    // Change blend mode?
                    if (t.RenderPass != currentpass)
                    {
                        switch (t.RenderPass)
                        {
                            case RenderPass.Additive:
                                graphics.SetDestinationBlend(Blend.One);
                                break;

                            case RenderPass.Alpha:
                                graphics.SetDestinationBlend(Blend.InverseSourceAlpha);
                                break;
                        }

                        currentpass = t.RenderPass;
                    }
                }

				// Update buffer if needed
				t.Update();

				// Check 3D distance. Check against MaxValue to save doing GetLenthSq if there's not DistanceCheck defined
				if (t.Info.DistanceCheckSq < double.MaxValue)
				{
					t.CalculateCameraDistance(cameraposition);

					if (t.CameraDistance > t.Info.DistanceCheckSq)
						continue;
				}
					
				Color4 vertexcolor = new Color4(t.VertexColor);

                // Check if model is affected by dynamic lights and set color accordingly
                graphics.SetUniform(UniformName.vertexColor, vertexcolor);
                graphics.SetUniform(UniformName.lightoverride, LightModel.LightUniform(t.VertexLight));
                SetThingProbe(t, true);

				// Determine the shader pass we want to use for this object
				ShaderName wantedshaderpass = ((((t == highlighted) && showhighlight) || (t.Selected && showselection)) ? highshaderpass : shaderpass);

				// Coloured fog (and every fog under the Editor model) uses the fog programs
				if (FogPass(t.Thing.Sector))
					wantedshaderpass += 8;

				// Switch shader pass?
				if (currentshaderpass != wantedshaderpass)
				{
					graphics.SetShader(wantedshaderpass);
					currentshaderpass = wantedshaderpass;
				}

                // Set the colors to use
                graphics.SetUniform(UniformName.highlightcolor, CalculateHighlightColor((t == highlighted) && showhighlight, (t.Selected && showselection)));

				// Create the matrix for positioning / rotation
				double sx = t.Thing.ScaleX * t.Thing.ActorScale.Width;
				double sy = t.Thing.ScaleY * t.Thing.ActorScale.Height;
                
				Matrix modelscale = Matrix.Scaling((float)sx, (float)sx, (float)sy);
				Matrix modelrotation = Matrix.RotationY((float)-t.Thing.RollRad) * Matrix.RotationX((float)-t.Thing.PitchRad) * Matrix.RotationZ((float)t.Thing.Angle);

				if(General.Map.Data.ModeldefEntries[t.Thing.Type].UseRotationCenter)
					world = General.Map.Data.ModeldefEntries[t.Thing.Type].Transform * modelscale * Matrix.Translation(-General.Map.Data.ModeldefEntries[t.Thing.Type].RotationCenter) * modelrotation * Matrix.Translation(General.Map.Data.ModeldefEntries[t.Thing.Type].RotationCenter) * t.Position;
				else
					world = General.Map.Data.ModeldefEntries[t.Thing.Type].Transform * modelscale * modelrotation  * t.Position;
                graphics.SetUniform(UniformName.world, world);

                // Normals for dynamic lights in every pass; fog colour for the fog programs
                graphics.SetUniform(UniformName.modelnormal, General.Map.Data.ModeldefEntries[t.Thing.Type].TransformRotation * modelrotation);
                if (wantedshaderpass > ShaderName.world3d_p7 && t.Thing.Sector != null)
                    graphics.SetUniform(UniformName.sectorfogcolor, t.Thing.Sector.FogColor);
                graphics.SetUniform(UniformName.campos, new Vector4f((float)cameraposition.x, (float)cameraposition.y, (float)cameraposition.z, t.FogFactor));
                SetSectorLightParams(t.Thing.Sector);

                if (t.Thing.Sector != null)
                    graphics.SetUniform(UniformName.desaturation, (float)t.Thing.Sector.Desaturation);
                else graphics.SetUniform(UniformName.desaturation, 0.0f);

                SelectSurfaceLights(t.BoundingBox);

                GZModel model = General.Map.Data.ModeldefEntries[t.Thing.Type].Model;
                for (int j = 0; j < model.Meshes.Count; j++)
                {
                    graphics.SetTexture(model.Textures[j]);

                    // Render!
                    model.Meshes[j].Draw(graphics);
                }
			}

            graphics.SetUniform(UniformName.lightsEnabled, false);
            ResetThingLight();
        }

		//mxd
		private void RenderSky(IEnumerable<VisualGeometry> geo)
		{
			VisualSector sector = null;
			
			// Set render settings
			graphics.SetShader(ShaderName.world3d_skybox);
            graphics.SetTexture(General.Map.Data.SkyBox);
			graphics.SetUniform(UniformName.campos, new Vector4f((float)cameraposition.x, (float)cameraposition.y, (float)cameraposition.z, 0f));

			foreach(VisualGeometry g in geo)
			{
				// Changing sector?
				if(!object.ReferenceEquals(g.Sector, sector))
				{
					// Update the sector if needed
					if(g.Sector.NeedsUpdateGeo) g.Sector.Update(graphics);

					// Only do this sector when a vertexbuffer is created
					//mxd. No Map means that sector was deleted recently, I suppose
					if(g.Sector.GeometryBuffer != null && g.Sector.Sector.Map != null)
					{
						// Change current sector
						sector = g.Sector;

						// Set stream source
						graphics.SetVertexBuffer(sector.GeometryBuffer);
					}
					else
					{
						sector = null;
					}
				}

				if(sector != null)
				{
					graphics.SetUniform(UniformName.highlightcolor, CalculateHighlightColor((g == highlighted) && showhighlight, (g.Selected && showselection)));
					graphics.Draw(PrimitiveType.TriangleList, g.VertexOffset, g.Triangles);
				}
			}
		}

        // [ZZ] this is copied from GZDoom
        private float Smoothstep(float edge0, float edge1, float x)
        {
            double t = Math.Min(Math.Max((x - edge0) / (edge1 - edge0), 0.0), 1.0);
            return (float)(t * t * (3.0 - 2.0 * t));
        }

		private float Clamp(float v, float mn, float mx)
		{
			return Math.Min(Math.Max(v, mn), mx);
		}

		private float Mix(float a, float b, float v)
		{
			return a * (1 - v) + b * v;
		}

		float InverseSquareDistanceAttenuation(float dist, float radius, float strength, float linearity)
		{
			float a = dist / radius;
			float b = Clamp(1.0f - a * a * a * a, 0.0f, 1.0f);
			return Mix((b * b) / (dist * dist + 1.0f) * strength, Clamp((radius - dist) / radius, 0.0f, 1.0f), linearity);
		}

		//mxd. This gets color from dynamic lights based on distance to thing. 
		//thing position must be in absolute cordinates 
		//(thing.Position.Z value is relative to floor of the sector the thing is in)
		private Color4 GetLitColorForThing(VisualThing t) 
		{
			Color4 litColor = new Color4();
			foreach(VisualThing lt in lightthings)
			{
				// Don't light self
				if(General.Map.Data.GldefsEntries.ContainsKey(t.Thing.Type) && General.Map.Data.GldefsEntries[t.Thing.Type].DontLightSelf && t.Thing.Index == lt.Thing.Index)
					continue;

				float distSquared = Vector3f.DistanceSquared(lt.Center, t.Center);
                float radiusSquared = lt.LightRadius * lt.LightRadius;
				if(distSquared < radiusSquared) 
				{
                    int sign = (lt.LightType.LightRenderStyle == GZGeneral.LightRenderStyle.SUBTRACTIVE ? -1 : 1);
                    Vector3f L = (t.Center - lt.Center);
                    float dist = L.Length();
					float attn;
					
					if(General.Map.Data.MapInfo.LightAttenuationMode == "InverseSquare")
					{
						float diameter = lt.LightRadius * 2;
						attn = InverseSquareDistanceAttenuation(Math.Max(dist, (float)Math.Sqrt(lt.LightRadius) * 2), diameter, Math.Min(1500.0f, (diameter * diameter) / 10), lt.LightLinearity);
					}
					else
					{
						attn = 1 - dist / lt.LightRadius;
					}

                    float scaler = attn * lt.LightColor.Alpha;

                    if (lt.LightType.LightType == GZGeneral.LightType.SPOT)
                    {
                        Vector3f lookAt = lt.VectorLookAt;
                        L.Normalize();
                        float cosDir = Vector3f.Dot(-L, lookAt);
                        scaler *= (float)Smoothstep(SurfaceLights.CosDeg(lt.LightSpotRadius2), SurfaceLights.CosDeg(lt.LightSpotRadius1), cosDir);
                    }

                    if (scaler > 0)
                    {
                        litColor.Red += lt.LightColor.Red * scaler * sign;
                        litColor.Green += lt.LightColor.Green * scaler * sign;
                        litColor.Blue += lt.LightColor.Blue * scaler * sign;
                    }
				}
			}

			return litColor;
		}

		// This calculates the highlight/selection color
		private Color4 CalculateHighlightColor(bool ishighlighted, bool isselected)
		{
			if(!ishighlighted && !isselected) return new Color4(); //mxd
			Color4 highlightcolor = isselected ? General.Colors.Selection.ToColorValue() : General.Colors.Highlight.ToColorValue();
			highlightcolor.Alpha = ishighlighted ? highlightglowinv : highlightglow;
			return highlightcolor;
		}
		
		// This finishes rendering
		public void Finish()
		{
			General.Plugins.OnPresentDisplayBegin();

			// Done
			graphics.FinishRendering();
			graphics.Present();
			highlighted = null;
			gridtarget = null;
		}
		
		#endregion
		
		#region ================== Rendering
		
		// This sets the highlighted object for the rendering
		public void SetHighlightedObject(IVisualPickable obj)
		{
			highlighted = obj;
		}

		// The surface under the crosshair for the Aimed grid mode, set every frame whatever the highlight setting
		public void SetGridTarget(IVisualPickable obj)
		{
			gridtarget = obj;
		}

		// Draws the grid over the floors and ceilings in gridgeo, depth tested against what is already drawn
		private void RenderGrid()
		{
			SetGridShader(new Vector4f());

			gridgeo.Sort((g1, g2) => g1.Sector.Sector.FixedIndex - g2.Sector.Sector.FixedIndex);
			VisualSector sector = null;
			foreach(VisualGeometry g in gridgeo)
			{
				if(!object.ReferenceEquals(g.Sector, sector))
				{
					if(g.Sector.NeedsUpdateGeo) g.Sector.Update(graphics);
					if(g.Sector.GeometryBuffer != null && g.Sector.Sector.Map != null)
					{
						sector = g.Sector;
						graphics.SetVertexBuffer(sector.GeometryBuffer);
					}
					else
					{
						sector = null;
					}
				}
				if(sector != null) graphics.Draw(PrimitiveType.TriangleList, g.VertexOffset, g.Triangles);
			}

			graphics.SetAlphaBlendEnable(false);
			graphics.SetZWriteEnable(true);
			FrameTiming.Lap(FrameBucket.Grid);
		}

		// The tool's grid patch, over everything like the overlay lines
		private void RenderGridPatch()
		{
			SetGridShader(gridpatchfocus);
			graphics.SetCullMode(Cull.None);
			graphics.SetZEnable(false);

			VertexBuffer vb = new VertexBuffer();
			graphics.SetBufferData(vb, gridpatchverts);
			graphics.SetVertexBuffer(vb);
			graphics.Draw(PrimitiveType.TriangleList, 0, 2);
			vb.Dispose();

			graphics.SetZEnable(true);
			graphics.SetCullMode(Cull.Clockwise);
			graphics.SetAlphaBlendEnable(false);
			graphics.SetZWriteEnable(true);
		}

		// The grid shader with the map grid's uniforms and alpha blending; focus as in world3d.shader's gridfocus
		private void SetGridShader(Vector4f focus)
		{
			world = Matrix.Identity;
			graphics.SetUniform(UniformName.world, ref world);
			graphics.SetShader(ShaderName.world3d_grid);

			Vector4f transform, gridparams;
			Editing.GridSetup grid = General.Map.Grid;
			if(grid.PolarActive)
				VisualGrid.PolarUniforms(grid.GetPolarGrid(), out transform, out gridparams);
			else
				VisualGrid.Uniforms(grid.GridSizeF, grid.GridSizeYF, grid.GridRotate, grid.GridOriginX, grid.GridOriginY, out transform, out gridparams);
			graphics.SetUniform(UniformName.gridtransform, transform);
			graphics.SetUniform(UniformName.gridparams, gridparams);
			PixelColor major = General.Colors.Grid64;
			graphics.SetUniform(UniformName.gridmajorcolor, new Vector4f((major.r + 255) / 510f, (major.g + 255) / 510f, (major.b + 255) / 510f, 1f));
			graphics.SetUniform(UniformName.gridfocus, focus);

			graphics.SetAlphaTestEnable(false);
			graphics.SetAlphaBlendEnable(true);
			graphics.SetSourceBlend(Blend.SourceAlpha);
			graphics.SetDestinationBlend(Blend.InverseSourceAlpha);
			graphics.SetZWriteEnable(false);
		}

		// This collects a visual sector's geometry for rendering
		public void AddSectorGeometry(VisualGeometry g)
		{
			// Must have a texture and vertices
			if(g.Texture != null && g.Triangles > 0)
			{
				if(VisualGrid.Shows(General.Settings.VisualGridMode, g.GeometryType, g == gridtarget, g.Selected))
					gridgeo.Add(g);

				if(g.RenderAsSky && General.Settings.GZDrawSky)
				{
					skygeo.Add(g);
				}
				else
				{
					switch(g.RenderPass)
					{
						case RenderPass.Solid:
							if(!solidgeo.ContainsKey(g.Texture))
								solidgeo.Add(g.Texture, new List<VisualGeometry>());
							solidgeo[g.Texture].Add(g);
							break;

						case RenderPass.Mask:
							if(!maskedgeo.ContainsKey(g.Texture))
								maskedgeo.Add(g.Texture, new List<VisualGeometry>());
							maskedgeo[g.Texture].Add(g);
							break;

						case RenderPass.Additive:
						case RenderPass.Alpha:
							translucentgeo.Add(g);
							break;

						default:
							throw new NotImplementedException("Geometry rendering of " + g.RenderPass + " render pass is not implemented!");
					}
				}
			}
		}

		// This collects a visual sector's geometry for rendering
		public void AddThingGeometry(VisualThing t)
		{
			// The thing might have changed, especially when doing realtime editing from the edit thing dialog, so update it if necessary
			t.Update();

			//mxd. Gather lights
			if (General.Settings.GZDrawLightsMode != LightRenderMode.NONE && !fullbrightness && t.LightType != null)
			{
				t.UpdateLightRadius();
                if (t.LightRadius > 0)
				{
                    if (t.LightType != null && t.LightType.LightAnimated)
                        t.UpdateBoundingBox();
					lightthings.Add(t);
				}
			}

			//mxd. Gather models
			if((t.Thing.RenderMode == ThingRenderMode.MODEL || t.Thing.RenderMode == ThingRenderMode.VOXEL) && 
				(General.Settings.GZDrawModelsMode == ModelRenderMode.ALL ||
				 General.Settings.GZDrawModelsMode == ModelRenderMode.ACTIVE_THINGS_FILTER ||
				(General.Settings.GZDrawModelsMode == ModelRenderMode.SELECTION && t.Selected))) 
			{
                if (t.RenderPass == RenderPass.Mask ||
                    t.RenderPass == RenderPass.Solid ||
                    (t.RenderPass == RenderPass.Alpha && (t.VertexColor & 0xFF000000) == 0xFF000000))
                {
                    ModelData mde = General.Map.Data.ModeldefEntries[t.Thing.Type];
                    if (!maskedmodelthings.ContainsKey(mde)) maskedmodelthings.Add(mde, new List<VisualThing>());
                    maskedmodelthings[mde].Add(t);
                }
                else if (t.RenderPass == RenderPass.Alpha || t.RenderPass == RenderPass.Additive)
                {
                    translucentmodelthings.Add(t);
                }
                else
                {
                    throw new NotImplementedException("Thing model rendering of " + t.RenderPass + " render pass is not implemented!");
                }
			}
			// Gather regular things
			else 
			{
				//mxd. Set correct texture, geobuffer and triangles count
				t.UpdateSpriteFrame();

				//Must have a texture!
				if(t.Texture != null)
				{
					//mxd
					switch(t.RenderPass)
					{
						case RenderPass.Solid:
							if(!solidthings.ContainsKey(t.Texture)) solidthings.Add(t.Texture, new List<VisualThing>());
							solidthings[t.Texture].Add(t);
							break;

						case RenderPass.Mask:
							if(!maskedthings.ContainsKey(t.Texture)) maskedthings.Add(t.Texture, new List<VisualThing>());
							maskedthings[t.Texture].Add(t);
							break;

						case RenderPass.Additive:
						case RenderPass.Alpha:
							translucentthings.Add(t);
							break;

						default:
							throw new NotImplementedException("Thing rendering of " + t.RenderPass + " render pass is not implemented!");
					}
				}
			}

			//mxd. Add to the plain list
			allthings.Add(t);
		}

		//mxd
		public void SetVisualVertices(List<VisualVertex> verts) { visualvertices = verts; }

		public void SetVisualSlopeHandles(ICollection<VisualSlope> handles) { visualslopehandles = handles; }

		//mxd
		public void SetEventLines(List<Line3D> lines) { eventlines = lines; }

		public void SetOverlayLines(List<Line3D> lines) { overlaylines = lines ?? new List<Line3D>(); }

		// A grid patch of the given radius around centre, lying on plane; radius 0 removes it
		public void SetOverlayGridPatch(Plane plane, Vector2D centre, double radius)
		{
			hasgridpatch = radius > 0.0;
			if(!hasgridpatch) return;
			gridpatchfocus = new Vector4f((float)centre.x, (float)centre.y, (float)radius, 0.6f);
			double[] xs = { centre.x - radius, centre.x + radius, centre.x + radius, centre.x - radius, centre.x - radius, centre.x + radius };
			double[] ys = { centre.y - radius, centre.y - radius, centre.y + radius, centre.y - radius, centre.y + radius, centre.y + radius };
			for(int i = 0; i < 6; i++)
			{
				gridpatchverts[i] = new WorldVertex();
				gridpatchverts[i].x = (float)xs[i];
				gridpatchverts[i].y = (float)ys[i];
				gridpatchverts[i].z = (float)plane.GetZ(xs[i], ys[i]);
				gridpatchverts[i].c = -1;
			}
		}

		// Picks one surface's dynamic lights and uploads them when the set changed; true when it uploaded
		private bool SelectSurfaceLights(Vector3D[] box)
		{
			bool upload = surfacelights.Select(box);
			if(surfacelights.SelectedCount > 0) litsurfaces++;
			if(!upload) return false;
			surfacelights.Upload(graphics);
			lightuploads++;
			return true;
		}

		// This renders the crosshair
		public void RenderCrosshair()
		{
			//mxd
			world = Matrix.Identity;
            graphics.SetUniform(UniformName.world, world);

            // Set renderstates
            graphics.SetCullMode(Cull.None);
			graphics.SetZEnable(false);
			graphics.SetAlphaBlendEnable(true);
			graphics.SetAlphaTestEnable(false);
			graphics.SetSourceBlend(Blend.SourceAlpha);
			graphics.SetDestinationBlend(Blend.InverseSourceAlpha);
            graphics.SetShader(ShaderName.display2d_normal);
            graphics.SetUniform(UniformName.projection, world * view2d);
            graphics.SetUniform(UniformName.rendersettings, new Vector4f(1.0f, 1.0f, 0.0f, 1.0f));
            graphics.SetSamplerFilter(General.Settings.VisualBilinear ? TextureFilter.Linear : TextureFilter.Nearest);

            // Texture
            if (crosshairbusy)
			{
				graphics.SetTexture(General.Map.Data.CrosshairBusy3D.Texture);
			}
			else
			{
				graphics.SetTexture(General.Map.Data.Crosshair3D.Texture);
			}
			
			// Draw
            graphics.Draw(PrimitiveType.TriangleStrip, 0, 2, crosshairverts);

			if (General.Settings.ShowFPS)
				General.Map.Renderer2D.RenderText(fpsLabel);
        }

		// Visual mode minimap: the map around the camera in an inset at the top right
		public void RenderMinimap(VisualBlockMap blockmap, bool things)
		{
			VisualMinimapMode mode = General.Settings.VisualMinimapMode;
			if(mode == VisualMinimapMode.NONE || blockmap == null) return;
			FrameTiming.Lap(FrameBucket.Draw);

			world = Matrix.Identity;
			graphics.SetUniform(UniformName.world, world);
			graphics.SetCullMode(Cull.None);
			graphics.SetZEnable(false);
			graphics.SetAlphaTestEnable(false);
			graphics.SetAlphaBlendEnable(true);
			graphics.SetSourceBlend(Blend.SourceAlpha);
			graphics.SetDestinationBlend(Blend.InverseSourceAlpha);
			graphics.SetShader(ShaderName.display2d_normal);
			graphics.SetUniform(UniformName.projection, view2d);
			graphics.SetUniform(UniformName.rendersettings, new Vector4f(1.0f, 1.0f, 0.0f, 1.0f));
			graphics.SetUniform(UniformName.desaturation, 0.0f);
			graphics.SetTexture(General.Map.Data.WhiteTexture.Texture);
			graphics.SetSamplerFilter(TextureFilter.Nearest);

			Rectangle rect = VisualMinimap.Rect(windowsize);
			RectangleF clip = VisualMinimap.ClipRect(rect);
			VisualCamera camera = General.Map.VisualCamera;
			VisualMinimap.View view = new VisualMinimap.View(new Vector2D(camera.Position.x, camera.Position.y),
				VisualMinimap.Facing(camera.AngleXY), General.Settings.VisualMinimapRange, rect, mode);
			UpdateMinimapCache(blockmap, things, new Vector2D(camera.Position.x, camera.Position.y), mode);
			minimapcount = 0;

			// Opaque background, two triangles
			int bg = General.Colors.Background.WithAlpha(255).ToInt();
			AddMinimapVertex(rect.Left, rect.Top, bg);
			AddMinimapVertex(rect.Right, rect.Top, bg);
			AddMinimapVertex(rect.Left, rect.Bottom, bg);
			AddMinimapVertex(rect.Right, rect.Top, bg);
			AddMinimapVertex(rect.Right, rect.Bottom, bg);
			AddMinimapVertex(rect.Left, rect.Bottom, bg);
			int linestart = minimapcount;

			// Border through the outermost pixel centres
			int border = General.Colors.Grid64.WithAlpha(255).ToInt();
			float l = rect.Left + 0.5f, t = rect.Top + 0.5f, r = rect.Right - 0.5f, b = rect.Bottom - 0.5f;
			AddMinimapLine(new Vector2D(l, t), new Vector2D(r, t), border);
			AddMinimapLine(new Vector2D(r, t), new Vector2D(r, b), border);
			AddMinimapLine(new Vector2D(r, b), new Vector2D(l, b), border);
			AddMinimapLine(new Vector2D(l, b), new Vector2D(l, t), border);

			for(int i = 0; i < mmlinecount; i++)
			{
				int k = i * 4;
				Vector2D p1 = view.ToScreen(new Vector2D(mmlines[k], mmlines[k + 1]));
				Vector2D p2 = view.ToScreen(new Vector2D(mmlines[k + 2], mmlines[k + 3]));
				AddMinimapClippedLine(p1, p2, clip, mmlinecolors[i]);
			}

			for(int i = 0; i < mmthingcount; i++)
			{
				Vector2D p = view.ToScreen(new Vector2D(mmthings[i * 2], mmthings[i * 2 + 1]));
				int c = mmthingcolors[i];
				AddMinimapClippedLine(new Vector2D(p.x - MINIMAP_THING_SIZE, p.y), new Vector2D(p.x + MINIMAP_THING_SIZE, p.y), clip, c);
				AddMinimapClippedLine(new Vector2D(p.x, p.y - MINIMAP_THING_SIZE), new Vector2D(p.x, p.y + MINIMAP_THING_SIZE), clip, c);
			}

			// View cone edges at the angle really on screen
			int hl = General.Colors.Highlight.WithAlpha(255).ToInt();
			Vector2D centre = view.ScreenCenter;
			double conelength = rect.Width * 0.3;
			AddMinimapClippedLine(centre, view.ConeEdge(frustumfov * 0.5, true, conelength), clip, hl);
			AddMinimapClippedLine(centre, view.ConeEdge(frustumfov * 0.5, false, conelength), clip, hl);
			int arrowstart = minimapcount;

			// Camera arrow along the facing
			Vector2D dir = view.ConeEdge(0.0, false, 1.0) - centre;
			Vector2D side = new Vector2D(-dir.y, dir.x);
			Vector2D tip = centre + dir * 6.0;
			Vector2D back = centre - dir * 3.0;
			AddMinimapVertex(tip.x, tip.y, hl);
			AddMinimapVertex(back.x + side.x * 4.0, back.y + side.y * 4.0, hl);
			AddMinimapVertex(back.x - side.x * 4.0, back.y - side.y * 4.0, hl);

			// GL lines measured faster than one draw with lines as quads on llvmpipe
			graphics.Draw(PrimitiveType.TriangleList, 0, 2, minimapverts);
			graphics.Draw(PrimitiveType.LineList, linestart, (arrowstart - linestart) / 2, minimapverts);
			graphics.Draw(PrimitiveType.TriangleList, arrowstart, 1, minimapverts);
			FrameTiming.Lap(FrameBucket.Minimap);
		}

		// Visual mode gadgets (the pinned radial ring) on top of everything else
		public void RenderVisualGadgets()
		{
			if(General.MainWindow == null || !General.MainWindow.VisualGadgets.Any) return;
			General.MainWindow.VisualGadgets.Render(graphics, RenderOverlayImage);
		}

		// A texture drawn 1:1 at a pixel rectangle of the view, alpha blended
		internal void RenderOverlayImage(Texture texture, Rectangle rect)
		{
			world = Matrix.Identity;
			graphics.SetUniform(UniformName.world, world);
			graphics.SetCullMode(Cull.None);
			graphics.SetZEnable(false);
			graphics.SetAlphaTestEnable(false);
			graphics.SetAlphaBlendEnable(true);
			graphics.SetSourceBlend(Blend.SourceAlpha);
			graphics.SetDestinationBlend(Blend.InverseSourceAlpha);
			graphics.SetShader(ShaderName.display2d_normal);
			graphics.SetUniform(UniformName.projection, view2d);
			graphics.SetUniform(UniformName.rendersettings, new Vector4f(1.0f, 1.0f, 0.0f, 1.0f));
			graphics.SetUniform(UniformName.desaturation, 0.0f);
			graphics.SetTexture(texture);
			graphics.SetSamplerFilter(TextureFilter.Nearest);

			float[] xs = { rect.Left, rect.Right, rect.Left, rect.Right };
			float[] ys = { rect.Top, rect.Top, rect.Bottom, rect.Bottom };
			for(int i = 0; i < 4; i++)
			{
				overlayimageverts[i].x = xs[i];
				overlayimageverts[i].y = ys[i];
				overlayimageverts[i].z = 0f;
				overlayimageverts[i].c = -1;
				overlayimageverts[i].u = (i & 1) != 0 ? 1f : 0f;
				overlayimageverts[i].v = i >= 2 ? 1f : 0f;
			}
			graphics.Draw(PrimitiveType.TriangleStrip, 0, 2, overlayimageverts);
		}

		// Regathers the minimap's lines and things when the camera cell, settings, blockmap or map changed
		private void UpdateMinimapCache(VisualBlockMap blockmap, bool things, Vector2D camera, VisualMinimapMode mode)
		{
			int range = General.Settings.VisualMinimapRange;
			RectangleF box = VisualMinimap.GatherBox(camera, range, mode, out int cellx, out int celly);
			long change = General.Map.UndoRedo != null ? General.Map.UndoRedo.ChangeVersion : 0;
			if(ReferenceEquals(blockmap, mmblockmap) && blockmap.Version == mmblockversion && change == mmchange
				&& range == mmrange && mode == mmmode && cellx == mmcellx && celly == mmcelly && things == mmshowthings
				&& ReferenceEquals(General.Map.ThingsFilter, mmfilter) && ReferenceEquals(General.Colors, mmcolors))
				return;

			mmblockmap = blockmap;
			mmblockversion = blockmap.Version;
			mmchange = change;
			mmrange = range;
			mmmode = mode;
			mmcellx = cellx;
			mmcelly = celly;
			mmshowthings = things;
			mmfilter = General.Map.ThingsFilter;
			mmcolors = General.Colors;
			mmlinecount = 0;
			mmthingcount = 0;

			Renderer2D colors = General.Map.CRenderer2D;
			List<VisualBlockEntry> entries = blockmap.GetBlocks(box);
			foreach(VisualBlockEntry entry in entries)
			{
				foreach(Linedef ld in entry.Lines)
				{
					if(ld.IsDisposed) continue;
					if(mmlinecount == mmlinecolors.Length)
					{
						Array.Resize(ref mmlinecolors, mmlinecount * 2);
						Array.Resize(ref mmlines, mmlinecount * 8);
					}
					int k = mmlinecount * 4;
					mmlines[k] = ld.Start.Position.x;
					mmlines[k + 1] = ld.Start.Position.y;
					mmlines[k + 2] = ld.End.Position.x;
					mmlines[k + 3] = ld.End.Position.y;
					mmlinecolors[mmlinecount++] = colors.DetermineLinedefColor(ld, true).ToInt();
				}
			}

			if(!things) return;
			minimapthings.Clear();
			foreach(VisualBlockEntry entry in entries)
			{
				foreach(Thing th in entry.Things)
				{
					if(th.IsDisposed || !General.Map.ThingsFilter.IsThingVisible(th) || !minimapthings.Add(th)) continue;
					if(mmthingcount == mmthingcolors.Length)
					{
						Array.Resize(ref mmthingcolors, mmthingcount * 2);
						Array.Resize(ref mmthings, mmthingcount * 4);
					}
					mmthings[mmthingcount * 2] = th.Position.x;
					mmthings[mmthingcount * 2 + 1] = th.Position.y;
					mmthingcolors[mmthingcount++] = colors.DetermineThingColor(th, true).ToInt();
				}
			}
			minimapthings.Clear();
		}

		private void AddMinimapVertex(double x, double y, int c)
		{
			if(minimapcount == minimapverts.Length) Array.Resize(ref minimapverts, minimapverts.Length * 2);
			minimapverts[minimapcount].x = (float)x;
			minimapverts[minimapcount].y = (float)y;
			minimapverts[minimapcount].z = 0f;
			minimapverts[minimapcount].c = c;
			minimapverts[minimapcount].u = 0f;
			minimapverts[minimapcount].v = 0f;
			minimapcount++;
		}

		private void AddMinimapLine(Vector2D a, Vector2D b, int c)
		{
			AddMinimapVertex(a.x, a.y, c);
			AddMinimapVertex(b.x, b.y, c);
		}

		private void AddMinimapClippedLine(Vector2D a, Vector2D b, RectangleF clip, int c)
		{
			if(VisualMinimap.ClipLine(ref a, ref b, clip)) AddMinimapLine(a, b, c);
		}

        // This switches fog on and off
        public void SetFogMode(bool usefog)
		{
            if (usefog)
            {
                graphics.SetUniform(UniformName.fogsettings, new Vector4f(General.Settings.ViewDistance * FOG_RANGE, General.Settings.ViewDistance, 0.0f, 0.0f));
            }
            else
            {
                graphics.SetUniform(UniformName.fogsettings, new Vector4f(-1.0f));
            }
		}

		// This siwtches crosshair busy icon on and off
		public void SetCrosshairBusy(bool busy)
		{
			crosshairbusy = busy;
		}
		
		#endregion
	}
}
