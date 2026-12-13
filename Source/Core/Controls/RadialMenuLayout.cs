#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.Controls
{
	// Radial menu geometry and drawing. Slice 0 is centred at 12 o'clock and the rest go clockwise;
	// angles here are degrees clockwise from 12 o'clock unless named Gdi.
	public static class RadialMenuLayout
	{
		#region ================== Constants

		public const int BASE_OUTER_RADIUS = 150;
		public const float INNER_FRACTION = 0.3f;
		public const int MARGIN = 6;
		private const float MIN_FONT_SIZE = 7f;

		#endregion

		#region ================== Geometry

		public static int OuterRadius() { return Math.Max(60, (int)Math.Round(BASE_OUTER_RADIUS * MainForm.DPIScaler.Width)); }

		public static int InnerRadius(int outerradius) { return (int)Math.Round(outerradius * INNER_FRACTION); }

		// Window client size for a ring of this outer radius
		public static Size WindowSize(int outerradius) { return new Size(2 * (outerradius + MARGIN), 2 * (outerradius + MARGIN)); }

		public static float SliceSweep(int count) { return count > 0 ? 360f / count : 360f; }

		public static float SliceCentreAngle(int index, int count) { return index * SliceSweep(count); }

		// -1 inside the hole (or no slices); else the wedge in the point's direction, at any distance
		public static int SliceAt(Point centre, Point p, int count, int innerradius)
		{
			if(count <= 0) return -1;
			double dx = p.X - centre.X;
			double dy = p.Y - centre.Y;
			if(dx * dx + dy * dy < (double)innerradius * innerradius) return -1;
			double angle = Math.Atan2(dx, -dy) * 180.0 / Math.PI;
			if(angle < 0) angle += 360.0;
			double sweep = 360.0 / count;
			return (int)Math.Floor((angle + sweep / 2) / sweep) % count;
		}

		// Point at the given radius along a clockwise-from-12 angle
		public static PointF PointAt(PointF centre, float radius, float angle)
		{
			double rad = angle * Math.PI / 180.0;
			return new PointF(centre.X + (float)(Math.Sin(rad) * radius), centre.Y - (float)(Math.Cos(rad) * radius));
		}

		// Box the slice's label is fitted into, centred at the ring's mid radius
		public static RectangleF LabelBox(PointF centre, int index, int count, int innerradius, int outerradius)
		{
			float depth = outerradius - innerradius;
			float mid = (innerradius + outerradius) / 2f;
			float sweep = SliceSweep(count);
			float chord = sweep >= 180f ? depth * 1.6f : (float)(2 * mid * Math.Sin(sweep * Math.PI / 360.0)) * 0.85f;
			float width = Math.Min(chord, depth * 1.6f);
			float height = depth * 0.8f;
			PointF anchor = count == 1 ? new PointF(centre.X, centre.Y - mid) : PointAt(centre, mid, SliceCentreAngle(index, count));
			return new RectangleF(anchor.X - width / 2, anchor.Y - height / 2, width, height);
		}

		#endregion

		#region ================== Drawing

		private static GraphicsPath WedgePath(RectangleF outer, RectangleF inner, int index, int count)
		{
			GraphicsPath path = new GraphicsPath();
			if(count <= 1)
			{
				path.AddEllipse(outer);
				path.AddEllipse(inner);
				return path;
			}
			float sweep = SliceSweep(count);
			float start = SliceCentreAngle(index, count) - sweep / 2 - 90f;
			path.AddArc(outer, start, sweep);
			path.AddArc(inner, start + sweep, -sweep);
			path.CloseFigure();
			return path;
		}

		// Draws the ring centred in bounds; hover is a slice index or -1
		public static void Draw(Graphics g, Rectangle bounds, IList<string> labels, int hover, string centretext, Font font)
		{
			int count = labels.Count;
			int outerradius = Math.Max(10, Math.Min(bounds.Width, bounds.Height) / 2 - MARGIN);
			int innerradius = InnerRadius(outerradius);
			PointF centre = new PointF(bounds.Left + bounds.Width / 2f, bounds.Top + bounds.Height / 2f);
			RectangleF outer = new RectangleF(centre.X - outerradius, centre.Y - outerradius, 2 * outerradius, 2 * outerradius);
			RectangleF inner = new RectangleF(centre.X - innerradius, centre.Y - innerradius, 2 * innerradius, 2 * innerradius);

			Color fill = UITheme.Semantic(SystemColors.Control, p => p.Colors[KnownColor.Control]);
			Color text = UITheme.Semantic(SystemColors.ControlText, p => p.Colors[KnownColor.ControlText]);
			Color hoverfill = UITheme.Semantic(SystemColors.Highlight, p => p.Colors[KnownColor.Highlight]);
			Color hovertext = UITheme.Semantic(SystemColors.HighlightText, p => p.Colors[KnownColor.HighlightText]);
			Color border = UITheme.Semantic(SystemColors.ControlDark, p => p.Border);

			SmoothingMode oldsmoothing = g.SmoothingMode;
			g.SmoothingMode = SmoothingMode.AntiAlias;
			try
			{
				using(SolidBrush fillbrush = new SolidBrush(fill))
				using(SolidBrush hoverbrush = new SolidBrush(hoverfill))
				using(Pen pen = new Pen(border, 1.5f))
				{
					if(count == 0)
					{
						using(GraphicsPath path = WedgePath(outer, inner, 0, 1)) { g.FillPath(fillbrush, path); g.DrawPath(pen, path); }
					}
					for(int i = 0; i < count; i++)
					{
						using(GraphicsPath path = WedgePath(outer, inner, i, count))
						{
							g.FillPath(i == hover ? hoverbrush : fillbrush, path);
							g.DrawPath(pen, path);
						}
					}
					g.FillEllipse(fillbrush, inner);
					g.DrawEllipse(pen, inner);
				}

				using(StringFormat format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
				using(Font numberfont = new Font(font.FontFamily, MIN_FONT_SIZE, FontStyle.Regular))
				{
					for(int i = 0; i < count; i++)
					{
						RectangleF box = LabelBox(centre, i, count, innerradius, outerradius);
						using(SolidBrush brush = new SolidBrush(i == hover ? hovertext : text))
						{
							float numberheight = numberfont.GetHeight(g);
							RectangleF numberbox = new RectangleF(box.X, box.Y, box.Width, numberheight);
							RectangleF labelbox = new RectangleF(box.X, box.Y + numberheight, box.Width, box.Height - numberheight);
							if(i < 10) g.DrawString(((i + 1) % 10).ToString(), numberfont, brush, numberbox, format);
							using(Font labelfont = FitFont(g, labels[i] ?? string.Empty, font, labelbox.Size))
								g.DrawString(labels[i] ?? string.Empty, labelfont, brush, labelbox, format);
						}
					}

					if(!string.IsNullOrEmpty(centretext))
					{
						float side = innerradius * 1.4f;
						RectangleF box = new RectangleF(centre.X - side / 2, centre.Y - side / 2, side, side);
						using(SolidBrush brush = new SolidBrush(text))
						using(Font centrefont = FitFont(g, centretext, font, box.Size))
							g.DrawString(centretext, centrefont, brush, box, format);
					}
				}
			}
			finally { g.SmoothingMode = oldsmoothing; }
		}

		// The base font, shrunk in 0.5 pt steps down to 7 pt until the wrapped text fits
		private static Font FitFont(Graphics g, string text, Font basefont, SizeF box)
		{
			float size = basefont.SizeInPoints;
			while(true)
			{
				Font f = new Font(basefont.FontFamily, size, basefont.Style);
				SizeF needed = g.MeasureString(text, f, (int)Math.Max(1, box.Width));
				if((needed.Height <= box.Height && needed.Width <= box.Width) || size <= MIN_FONT_SIZE) return f;
				f.Dispose();
				size = Math.Max(MIN_FONT_SIZE, size - 0.5f);
			}
		}

		#endregion
	}
}
