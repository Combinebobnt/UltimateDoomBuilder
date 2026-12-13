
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
using System.IO;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Windows;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.Data;
using CodeImp.DoomBuilder.Geometry;

#endregion

namespace CodeImp.DoomBuilder.Editing
{
	public class GridSetup : IDisposable
	{
		#region ================== Constants

		private const float DEFAULT_GRID_SIZE = 32f;
		internal const float MINIMUM_GRID_SIZE_UDMF = 0.125f; //mxd
		internal const float MINIMUM_GRID_SIZE = 1.0f; //mxd
		internal const int DEFAULT_POLAR_SPOKES = 16;
		internal const int MIN_POLAR_SPOKES = 2;
		internal const int MAX_POLAR_SPOKES = 360;

		public const int SOURCE_TEXTURES = 0;
		public const int SOURCE_FLATS = 1;
		public const int SOURCE_FILE = 2;

		#endregion

		#region ================== Variables

		// Grid
		private int gridsize;
		private double gridsizef;
		private double gridsizefinv;
		private double gridyratio = 1.0; // Y size = X size * ratio
		private double gridsizeyf;
		private double gridsizeyfinv;
		private double gridrotate;
		private double gridoriginx, gridoriginy;
		private int version;
		private static int versioncounter;

		// Polar grid: rings one grid size apart and spokes around the 2D cursor
		private bool polar;
		private int polarspokes = DEFAULT_POLAR_SPOKES;
		private Cursor2D cursor;

		// Background
		private string background = "";
		private int backsource;
		private ImageData backimage = new UnknownImage();
		private int backoffsetx, backoffsety;
		private double backscalex, backscaley;

		// Disposing
		private bool isdisposed;
		
		#endregion

		#region ================== Properties

		public int GridSize { get { return gridsize; } } //mxd
		public double GridSizeF { get { return gridsizef; } }
		public int GridSizeY { get { return (int)Math.Max(1, Math.Round(gridsizeyf)); } }
		public double GridSizeYF { get { return gridsizeyf; } }
		public bool IsSquare { get { return gridsizeyf == gridsizef; } }
		internal bool HasSizeRatio { get { return gridyratio != 1.0; } }
		internal double GridSizeYUnclamped { get { return (gridyratio == 1.0 ? gridsizef : Math.Round(gridsizef * gridyratio, 6)); } }
		public bool IsUniform { get { return IsSquare && !PolarActive; } }
		public bool Polar { get { return polar; } }
		public bool PolarActive { get { return polar && cursor != null && cursor.IsSet; } }
		public int PolarSpokes { get { return polarspokes; } }
		public int Version { get { return version; } }
		public double GridRotate { get { return gridrotate; }}
		public double GridOriginX { get { return gridoriginx; }}
		public double GridOriginY { get { return gridoriginy; }}
		internal string BackgroundName { get { return background; } }
		internal int BackgroundSource { get { return backsource; } }
		internal ImageData Background { get { return backimage; } }
		internal int BackgroundX { get { return backoffsetx; } }
		internal int BackgroundY { get { return backoffsety; } }
		internal double BackgroundScaleX { get { return backscalex; } }
		internal double BackgroundScaleY { get { return backscaley; } }
		internal bool Disposed { get { return isdisposed; } }
		
		#endregion

		#region ================== Constructor / Disposer

		// Constructor
		internal GridSetup()
		{
			// Initialize
			SetGridSize(DEFAULT_GRID_SIZE);
			backscalex = 1.0f;
			backscaley = 1.0f;
			gridrotate = 0.0f;
			gridoriginx = 0;
			gridoriginy = 0;
			
			// Register actions
			General.Actions.BindMethods(this);
			
			// We have no destructor
			GC.SuppressFinalize(this);
		}

		// Disposer
		public void Dispose()
		{
			if(!isdisposed)
			{
				// Dispose image if needed
				if(backimage is FileImage) backimage.Dispose();
				
				// Clean up
				backimage = null;

				// Unregister actions
				General.Actions.UnbindMethods(this);

				// Done
				isdisposed = true;
			}
		}

		#endregion

		#region ================== Methods

		// Write settings to configuration
		internal void WriteToConfig(Configuration cfg, string path)
		{
			// Write settings
			cfg.WriteSetting(path + ".background", background);
			cfg.WriteSetting(path + ".backsource", backsource);
			cfg.WriteSetting(path + ".backoffsetx", backoffsetx);
			cfg.WriteSetting(path + ".backoffsety", backoffsety);
			cfg.WriteSetting(path + ".backscalex", (int)(backscalex * 100.0f));
			cfg.WriteSetting(path + ".backscaley", (int)(backscaley * 100.0f));
			cfg.WriteSetting(path + ".gridsize", gridsizef);
			WriteSizeY(cfg, path, gridsizef, gridyratio);
			cfg.WriteSetting(path + ".polar", polar);
			cfg.WriteSetting(path + ".polarspokes", polarspokes);
			cfg.WriteSetting(path + ".gridrotate", gridrotate);
			cfg.WriteSetting(path + ".gridoriginx", gridoriginx);
			cfg.WriteSetting(path + ".gridoriginy", gridoriginy);
		}

		// Read settings from configuration
		internal void ReadFromConfig(Configuration cfg, string path)
		{
			// Read settings
			background = cfg.ReadSetting(path + ".background", "");
			backsource = cfg.ReadSetting(path + ".backsource", 0);
			backoffsetx = cfg.ReadSetting(path + ".backoffsetx", 0);
			backoffsety = cfg.ReadSetting(path + ".backoffsety", 0);
			backscalex = cfg.ReadSetting(path + ".backscalex", 100) / 100.0f;
			backscaley = cfg.ReadSetting(path + ".backscaley", 100) / 100.0f;
			gridsizef = cfg.ReadSetting(path + ".gridsize", DEFAULT_GRID_SIZE);
			gridoriginx = cfg.ReadSetting(path + ".gridoriginx", 0);
			gridoriginy = cfg.ReadSetting(path + ".gridoriginy", 0);
			gridrotate = cfg.ReadSetting(path + ".gridrotate", 0.0f);
			gridyratio = ReadSizeRatio(cfg, path);
			polar = ReadPolar(cfg, path);
			polarspokes = ReadPolarSpokes(cfg, path);

			// Setup
			SetGridSize(gridsizef);
			LinkBackground();
		}

		// The smallest grid size the current map format allows
		internal static double MinimumGridSize()
		{
			return (General.Map != null && General.Map.UDMF) ? MINIMUM_GRID_SIZE_UDMF : MINIMUM_GRID_SIZE;
		}

		// This sets the grid size, keeping the vertical ratio
		internal void SetGridSize(double size)
		{
			//mxd. Bad things happen when size <= 0
			double min = MinimumGridSize();
			size = Math.Max(size, min);

			// Change grid
			gridsizef = size;
			gridsize = (int)Math.Max(1, Math.Round(gridsizef)); //mxd
			gridsizefinv = 1f / gridsizef;
			gridsizeyf = DerivedSizeY(gridsizef, gridyratio, min);
			gridsizeyfinv = (gridsizeyf == gridsizef ? gridsizefinv : 1.0 / gridsizeyf);
			Touch();

			// Update in main window
			General.MainWindow.UpdateGrid(this);
		}

		// The vertical size for a horizontal size and ratio, clamped to the format minimum; rounded so 48 x 32 stays 32
		internal static double DerivedSizeY(double sizex, double ratio, double min)
		{
			return (ratio == 1.0 ? sizex : Math.Max(min, Math.Round(sizex * ratio, 6)));
		}

		// Status bar text: "32 mp", "64 x 32 mp", "32 mp, 16 spokes"
		internal string LabelText()
		{
			return LabelText(gridsizef, gridsizeyf, PolarActive ? polarspokes : 0);
		}

		// The 2D cursor the polar grid is centred on
		internal void SetCursor(Cursor2D cursor2d)
		{
			cursor = cursor2d;
			Touch();
		}

		// Turns the polar grid on or off
		internal void SetPolar(bool on)
		{
			polar = on;
			Touch();
			General.MainWindow.UpdateGrid(this);
		}

		// Sets the polar spoke count
		internal void SetPolarSpokes(int spokes)
		{
			polarspokes = ClampSpokes(spokes);
			Touch();
			General.MainWindow.UpdateGrid(this);
		}

		internal static int ClampSpokes(int spokes)
		{
			return Math.Max(MIN_POLAR_SPOKES, Math.Min(MAX_POLAR_SPOKES, spokes));
		}

		// The polar grid around the 2D cursor; only meaningful while PolarActive
		internal PolarGrid GetPolarGrid()
		{
			int decimals = (General.Map != null && General.Map.FormatInterface != null ? General.Map.FormatInterface.VertexDecimals : 3);
			return new PolarGrid(cursor.Position, gridsizef, polarspokes, gridrotate, decimals);
		}

		// Reads the polar toggle; off when missing or not a boolean
		internal static bool ReadPolar(Configuration cfg, string path)
		{
			try { return cfg.ReadSetting(path + ".polar", false); }
			catch(FormatException) { return false; }
			catch(InvalidCastException) { return false; }
		}

		// Reads the spoke count clamped to 2..360; the default when missing or not a number
		internal static int ReadPolarSpokes(Configuration cfg, string path)
		{
			try { return ClampSpokes(cfg.ReadSetting(path + ".polarspokes", DEFAULT_POLAR_SPOKES)); }
			catch(FormatException) { return DEFAULT_POLAR_SPOKES; }
			catch(InvalidCastException) { return DEFAULT_POLAR_SPOKES; }
			catch(OverflowException) { return DEFAULT_POLAR_SPOKES; }
		}

		// Status bar text for the given sizes; spokes above 0 adds the polar spoke count
		internal static string LabelText(double sizex, double sizey, int spokes)
		{
			if(spokes > 0) return sizex + " mp, " + spokes + " spokes";
			if(sizex == sizey) return sizex + " mp";
			return sizex + " x " + sizey + " mp";
		}

		// This sets the horizontal and vertical grid sizes
		internal void SetGridSizes(double sizex, double sizey)
		{
			double min = MinimumGridSize();
			sizex = Math.Max(sizex, min);
			sizey = Math.Max(sizey, min);
			gridyratio = (sizex == sizey ? 1.0 : sizey / sizex);
			SetGridSize(sizex);
		}

		// Gives the grid a new version number, so cached drawings of it are redone
		private void Touch()
		{
			version = ++versioncounter;
		}

		// Set the rotation angle of the grid
		public void SetGridRotation(double angle)
		{
			gridrotate = angle;
			Touch();
		}

		// Set the origin of the grid
		public void SetGridOrigin(double x, double y)
		{
			gridoriginx = x;
			gridoriginy = y;
			Touch();
		}

		// Whether scaling both sizes by factor keeps the smaller one at or above min and the larger at or below max
		internal static bool CanScaleGrid(double sizex, double sizey, double factor, double min, double max)
		{
			double lo = Math.Min(sizex, sizey) * factor;
			double hi = Math.Max(sizex, sizey) * factor;
			return lo >= min && hi <= max;
		}

		// Reads the vertical to horizontal size ratio; 1 when the key is missing or not a usable number
		internal static double ReadSizeRatio(Configuration cfg, string path)
		{
			try
			{
				if(!cfg.SettingExists(path + ".gridsizey")) return 1.0;
				double x = cfg.ReadSetting(path + ".gridsize", (double)DEFAULT_GRID_SIZE);
				double y = cfg.ReadSetting(path + ".gridsizey", x);
				if(double.IsNaN(x) || double.IsInfinity(x) || double.IsNaN(y) || double.IsInfinity(y) || x <= 0 || y <= 0) return 1.0;
				return y / x;
			}
			catch(FormatException) { return 1.0; }
			catch(InvalidCastException) { return 1.0; }
			catch(OverflowException) { return 1.0; }
		}

		// Writes the unclamped vertical size, or removes it when the grid is square
		internal static void WriteSizeY(Configuration cfg, string path, double sizex, double ratio)
		{
			if(ratio == 1.0) cfg.DeleteSetting(path + ".gridsizey");
			else cfg.WriteSetting(path + ".gridsizey", Math.Round(sizex * ratio, 6));
		}

		// This sets the background
		internal void SetBackground(string name, int source)
		{
			// Set background
			if(name == null) name = "";
			this.backsource = source;
			this.background = name;

			// Find this image
			LinkBackground();
		}

		// This sets the background view
		internal void SetBackgroundView(int offsetx, int offsety, float scalex, float scaley)
		{
			// Set background offset
			this.backoffsetx = offsetx;
			this.backoffsety = offsety;
			this.backscalex = scalex;
			this.backscaley = scaley;
		}
		
		// This finds and links the background image
		internal void LinkBackground()
		{
			// Dispose image if needed
			if(backimage is FileImage) backimage.Dispose();
			
			// Where to load background from?
			switch(backsource)
			{
				case SOURCE_TEXTURES:
					backimage = General.Map.Data.GetTextureImage(background);
					break;

				case SOURCE_FLATS:
					backimage = General.Map.Data.GetFlatImage(background);
					break;

				case SOURCE_FILE:
					backimage = new FileImage(Path.GetFileNameWithoutExtension(background), background, false, 1.0f, 1.0f);
					break;
			}

			// Make sure it is loaded
			backimage.LoadImageNow();
		}
		
		// This returns the next higher coordinate
		public double GetHigher(double offset)
		{
			return Math.Round((offset + (gridsizef * 0.5f)) * gridsizefinv) * gridsizef;
		}

		// This returns the next lower coordinate
		public double GetLower(double offset)
		{
			return Math.Round((offset - (gridsizef * 0.5f)) * gridsizefinv) * gridsizef;
		}

		// This returns the next higher coordinate on the vertical axis
		public double GetHigherY(double offset)
		{
			return Math.Round((offset + (gridsizeyf * 0.5f)) * gridsizeyfinv) * gridsizeyf;
		}
		
		// This snaps to the nearest grid coordinate: a ring and spoke crossing while the polar grid is active
		public Vector2D SnappedToGrid(Vector2D v)
		{
			if(PolarActive) return ClampToBoundary(GetPolarGrid().Snap(v));
			return SnappedToRectGrid(v);
		}

		// This snaps to the nearest point of the rectangular grid (both sizes, rotation and origin)
		public Vector2D SnappedToRectGrid(Vector2D v)
		{
			if(IsSquare) return SnappedToGrid(v, gridsizef, gridsizefinv, gridrotate, gridoriginx, gridoriginy);
			return ClampToBoundary(SnappedToGridXY(v, gridsizef, gridsizeyf, gridrotate, gridoriginx, gridoriginy));
		}

		// This snaps to the nearest grid coordinate
		public static Vector2D SnappedToGrid(Vector2D v, double gridsize, double gridsizeinv, double gridrotate = 0.0f, double gridoriginx = 0, double gridoriginy = 0)
		{
			return ClampToBoundary(SnappedToGridUnbounded(v, gridsize, gridsizeinv, gridrotate, gridoriginx, gridoriginy));
		}

		// Keeps a snapped point inside the map format's boundaries
		internal static Vector2D ClampToBoundary(Vector2D sv)
		{
			if(sv.x < General.Map.Config.LeftBoundary) sv.x = General.Map.Config.LeftBoundary;
			else if(sv.x > General.Map.Config.RightBoundary) sv.x = General.Map.Config.RightBoundary;

			if(sv.y > General.Map.Config.TopBoundary) sv.y = General.Map.Config.TopBoundary;
			else if(sv.y < General.Map.Config.BottomBoundary) sv.y = General.Map.Config.BottomBoundary;

			return sv;
		}

		// Whether snapping rotates and offsets: a tiny rotation counts only when the origin is moved too
		public static bool IsTransformed(double gridrotate, double gridoriginx, double gridoriginy)
		{
			return Math.Abs(gridrotate) > 1e-4 || gridoriginx != 0 || gridoriginy != 0;
		}

		// This snaps to the nearest grid coordinate without clamping to the map boundaries
		public static Vector2D SnappedToGridUnbounded(Vector2D v, double gridsize, double gridsizeinv, double gridrotate = 0.0f, double gridoriginx = 0, double gridoriginy = 0)
		{
			Vector2D origin = new Vector2D(gridoriginx, gridoriginy);
			bool transformed = IsTransformed(gridrotate, gridoriginx, gridoriginy);
			if (transformed)
			{
				// Grid is transformed, so reverse the transformation first
				v = ((v - origin).GetRotated(-gridrotate));
			}
		
			Vector2D sv = new Vector2D(Math.Round(v.x * gridsizeinv) * gridsize,
								Math.Round(v.y * gridsizeinv) * gridsize);

			if (transformed)
			{
				// Put back into original frame
				sv = sv.GetRotated(gridrotate) + origin;
			}

			return sv;
		}

		// Length step for drawing along a constrained direction on a non-square grid: each axis moves in whole cells
		public static double ConstrainedLengthStep(Vector2D dir, double sizex, double sizey)
		{
			const double EPS = 1e-6;
			if(Math.Abs(dir.y) < EPS) return sizex;
			if(Math.Abs(dir.x) < EPS) return sizey;
			return Math.Max(sizex, sizey) * Math.Sqrt(2.0);
		}

		// Moves from start along dir by the nearest whole number of steps to dist, rounded to the map format's decimals
		public static Vector2D StepAlong(Vector2D start, Vector2D dir, double dist, double step, int decimals)
		{
			double len = Math.Round(dist / step) * step;
			Vector2D p = start + dir * len;
			return new Vector2D(Math.Round(p.x, decimals), Math.Round(p.y, decimals));
		}

		// This snaps to a grid with separate horizontal and vertical sizes, without clamping to the map boundaries
		public static Vector2D SnappedToGridXY(Vector2D v, double sizex, double sizey, double gridrotate = 0.0, double gridoriginx = 0, double gridoriginy = 0)
		{
			Vector2D origin = new Vector2D(gridoriginx, gridoriginy);
			bool transformed = IsTransformed(gridrotate, gridoriginx, gridoriginy);
			if(transformed) v = (v - origin).GetRotated(-gridrotate);

			Vector2D sv = new Vector2D(Math.Round(v.x / sizex) * sizex, Math.Round(v.y / sizey) * sizey);

			if(transformed) sv = sv.GetRotated(gridrotate) + origin;
			return sv;
		}

		#endregion

		#region ================== Actions

		// This shows the grid setup dialog
		internal static void ShowGridSetup()
		{
			// Show preferences dialog
			GridSetupForm gridform = new GridSetupForm();
			if(gridform.ShowDialog(General.MainWindow) == DialogResult.OK)
			{
				// Redraw display
				General.MainWindow.RedrawDisplay();
			}

			// Done
			gridform.Dispose();
		}
		
		// This changes grid size
		// Note: these were incorrectly swapped before, hence the wrong action name
		[BeginAction("gridinc")]
		internal void DecreaseGrid()
		{
			//mxd. Not lower than 0.125 in UDMF or 1 otherwise
			if(CanScaleGrid(gridsizef, gridsizef * gridyratio, 0.5, MinimumGridSize(), 1024))
			{
				//mxd. Disable automatic grid resizing
				General.MainWindow.DisableDynamicGridResize();
				
				// Change grid
				SetGridSize(gridsizef / 2);
				
				// Redraw display
				General.MainWindow.RedrawDisplay();
			}
		}

		// This changes grid size
		// Note: these were incorrectly swapped before, hence the wrong action name
		[BeginAction("griddec")]
		internal void IncreaseGrid()
		{
			// Not higher than 1024
			if(CanScaleGrid(gridsizef, gridsizef * gridyratio, 2.0, 0, 1024))
			{
				//mxd. Disable automatic grid resizing
				General.MainWindow.DisableDynamicGridResize();
				
				// Change grid
				SetGridSize(gridsizef * 2);

				// Redraw display
				General.MainWindow.RedrawDisplay();
			}
		}

		#endregion
	}
}
