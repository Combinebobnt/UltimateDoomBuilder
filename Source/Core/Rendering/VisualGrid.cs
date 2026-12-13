using System;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.VisualModes;

namespace CodeImp.DoomBuilder.Rendering
{
	// The Visual mode floor and ceiling grid: which surfaces show it and the shader's grid parameters
	public static class VisualGrid
	{
		// Major lines are drawn every this many map units when the grid is finer
		public const double MAJOR_SPACING = 64.0;

		public static VisualGridMode Next(VisualGridMode mode)
		{
			switch(mode)
			{
				case VisualGridMode.NONE: return VisualGridMode.AIMED;
				case VisualGridMode.AIMED: return VisualGridMode.ALL;
				default: return VisualGridMode.NONE;
			}
		}

		public static bool Shows(VisualGridMode mode, VisualGeometryType type, bool aimed, bool selected)
		{
			if(type != VisualGeometryType.FLOOR && type != VisualGeometryType.CEILING) return false;
			switch(mode)
			{
				case VisualGridMode.ALL: return true;
				case VisualGridMode.AIMED: return aimed || selected;
				default: return false;
			}
		}

		// Fine cells per major cell, or 0 when the grid has no separate major lines
		public static double MajorRatio(double gridsize)
		{
			return (gridsize > 0 && gridsize < MAJOR_SPACING) ? MAJOR_SPACING / gridsize : 0;
		}

		// Major ratios per axis: an axis at 64 or more gets 1 (its own lines) when the other axis has majors, else both are 0
		public static void MajorRatios(double sizex, double sizey, out double majorx, out double majory)
		{
			majorx = MajorRatio(sizex);
			majory = MajorRatio(sizey);
			if(majorx > 0 || majory > 0)
			{
				if(majorx == 0) majorx = 1;
				if(majory == 0) majory = 1;
			}
		}

		public static void Uniforms(double size, double rotate, double ox, double oy, out Vector4f transform, out Vector4f gridparams)
		{
			Uniforms(size, size, rotate, ox, oy, out transform, out gridparams);
		}

		// gridparams: (1 / size x, major ratio x, 1 / size y, major ratio y)
		public static void Uniforms(double sizex, double sizey, double rotate, double ox, double oy, out Vector4f transform, out Vector4f gridparams)
		{
			transform = Transform(rotate, ox, oy);
			double majorx, majory;
			MajorRatios(sizex, sizey, out majorx, out majory);
			gridparams = new Vector4f((float)(1.0 / sizex), (float)majorx, (float)(1.0 / sizey), (float)majory);
		}

		private static Vector4f Transform(double rotate, double ox, double oy)
		{
			double cos = 1.0, sin = 0.0;
			if(Transformed(rotate, ox, oy))
			{
				cos = Math.Cos(-rotate);
				sin = Math.Sin(-rotate);
			}
			return new Vector4f((float)ox, (float)oy, (float)cos, (float)sin);
		}

		// The snap grid's own rule, so the drawn grid matches where points snap
		public static bool Transformed(double rotate, double ox, double oy)
		{
			return Editing.GridSetup.IsTransformed(rotate, ox, oy);
		}

		// Mirror of gridCoord() in world3d.shader: grid cell coordinates of a world point
		public static Vector2D GridCoord(Vector2D p, Vector4f transform, Vector4f gridparams)
		{
			double dx = p.x - transform.X;
			double dy = p.y - transform.Y;
			double rx = transform.Z * dx - transform.W * dy;
			double ry = transform.W * dx + transform.Z * dy;
			return new Vector2D(rx * gridparams.X, ry * gridparams.Z);
		}
	}
}
