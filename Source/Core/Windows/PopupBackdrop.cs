#region ================== Namespaces

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

#endregion

namespace CodeImp.DoomBuilder.Windows
{
	// A screen snapshot taken before a popup shows, painted under its translucent fills.
	// The display is frozen while a popup is up, so the snapshot stays true.
	public sealed class PopupBackdrop : IDisposable
	{
		#region ================== Constants

		// Text on a fill under 60 % opacity gets a halo in the fill's colour
		private const int HALO_BELOW_ALPHA = 153;

		#endregion

		#region ================== Variables

		private Bitmap image;
		private readonly Rectangle area;

		#endregion

		#region ================== Constructor / Disposer

		private PopupBackdrop(Bitmap image, Rectangle area)
		{
			this.image = image;
			this.area = area;
		}

		public void Dispose()
		{
			if(image != null) image.Dispose();
			image = null;
		}

		#endregion

		#region ================== Methods

		// Null (and a log line) when the area is empty or the copy fails
		public static PopupBackdrop Capture(Rectangle screenarea, string who)
		{
			Rectangle area = Rectangle.Intersect(screenarea, SystemInformation.VirtualScreen);
			Bitmap bmp = null;
			try
			{
				if(area.Width <= 0 || area.Height <= 0) throw new ArgumentException("the area is off screen");
				bmp = new Bitmap(area.Width, area.Height);
				using(Graphics g = Graphics.FromImage(bmp)) g.CopyFromScreen(area.Location, Point.Empty, area.Size);
				return new PopupBackdrop(bmp, area);
			}
			catch(Exception e)
			{
				General.WriteLogLine(who + ": no screen snapshot for the backdrop (" + e.GetType().Name + ": " + e.Message + ")");
				if(bmp != null) bmp.Dispose();
				return null;
			}
		}

		// The part of target (screen) inside captured, in the capture's own pixels; null when they don't overlap
		public static Rectangle? SourceRect(Rectangle captured, Rectangle target)
		{
			Rectangle overlap = Rectangle.Intersect(captured, target);
			if(overlap.Width <= 0 || overlap.Height <= 0) return null;
			return new Rectangle(overlap.X - captured.X, overlap.Y - captured.Y, overlap.Width, overlap.Height);
		}

		// Draws the snapshot under clientrect of c, then fill at alpha (0..255) over it; what the snapshot misses is filled opaque
		public void Paint(Graphics g, Control c, Rectangle clientrect, Color fill, int alpha)
		{
			Rectangle target = c.RectangleToScreen(clientrect);
			Rectangle? source = image != null ? SourceRect(area, target) : null;
			Rectangle dest = Rectangle.Empty;
			if(source.HasValue)
			{
				Rectangle src = source.Value;
				dest = new Rectangle(clientrect.X + src.X + area.X - target.X, clientrect.Y + src.Y + area.Y - target.Y, src.Width, src.Height);
				g.DrawImage(image, dest, src, GraphicsUnit.Pixel);
			}
			if(dest.Size != clientrect.Size)
			{
				using(SolidBrush opaque = new SolidBrush(Color.FromArgb(255, fill)))
				using(Region outside = new Region(clientrect))
				{
					outside.Exclude(dest);
					g.FillRegion(opaque, outside);
				}
			}
			if(alpha > 0)
			{
				using(SolidBrush brush = new SolidBrush(Color.FromArgb(Math.Min(255, alpha), fill))) g.FillRectangle(brush, clientrect);
			}
		}

		// Percent to 0..255, rounded
		public static int Alpha(int percent)
		{
			return (int)Math.Round(Math.Max(0, Math.Min(100, percent)) * 255 / 100.0, MidpointRounding.AwayFromZero);
		}

		public static bool NeedsHalo(int alpha) { return alpha < HALO_BELOW_ALPHA; }

		// Writes the colour, alpha included, over what is there instead of blending, so faded fills never stack darker.
		// The compositing mode is put back for the text and images drawn after it
		public static void FillReplacing(Graphics g, Color color, Rectangle rect)
		{
			CompositingMode previous = g.CompositingMode;
			try
			{
				g.CompositingMode = CompositingMode.SourceCopy;
				using(SolidBrush brush = new SolidBrush(color)) g.FillRectangle(brush, rect);
			}
			finally { g.CompositingMode = previous; }
		}

		// The text drawn at the 8 neighbouring pixels in the halo colour, then itself
		public static void DrawHaloString(Graphics g, string text, Font font, Brush brush, Color halo, RectangleF box, StringFormat format)
		{
			using(SolidBrush halobrush = new SolidBrush(halo))
			{
				for(int dx = -1; dx <= 1; dx++)
					for(int dy = -1; dy <= 1; dy++)
						if(dx != 0 || dy != 0) g.DrawString(text, font, halobrush, new RectangleF(box.X + dx, box.Y + dy, box.Width, box.Height), format);
			}
			g.DrawString(text, font, brush, box, format);
		}

		public static void DrawHaloString(Graphics g, string text, Font font, Brush brush, Color halo, float x, float y)
		{
			using(SolidBrush halobrush = new SolidBrush(halo))
			{
				for(int dx = -1; dx <= 1; dx++)
					for(int dy = -1; dy <= 1; dy++)
						if(dx != 0 || dy != 0) g.DrawString(text, font, halobrush, x + dx, y + dy);
			}
			g.DrawString(text, font, brush, x, y);
		}

		#endregion
	}
}
