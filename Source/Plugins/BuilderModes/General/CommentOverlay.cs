#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// Draws map comments in the classic modes: an icon per commented element, and in the text state its first line beside it
	internal sealed class CommentOverlay : IDisposable
	{
		#region ================== Constants

		public const float TEXT_MIN_SCALE = 0.5f; // below this view scale only the icons draw
		public const int TEXT_MAX_LENGTH = 40;
		private const byte DIMMED_ALPHA = 128; // icons and labels of the other element kinds

		#endregion

		#region ================== Variables

		private readonly Dictionary<MapElement, TextLabel> labels = new Dictionary<MapElement, TextLabel>();
		private readonly List<ITextLabel> torender = new List<ITextLabel>();
		private readonly HashSet<MapElement> seen = new HashSet<MapElement>();

		#endregion

		#region ================== Methods

		public static string LabelText(string comment)
		{
			int type;
			return CommentType.FirstLine(CommentType.Split(comment, out type), TEXT_MAX_LENGTH);
		}

		// The full comment of the highlighted element, beside the mouse
		public static void ShowTooltip(MapElement highlighted, Vector2D mousepos)
		{
			if(!General.Settings.RenderComments || highlighted == null || highlighted.IsDisposed) return;
			string comment = BinaryMapComments.GetComment(highlighted);
			if(comment == null) return;
			int type;
			General.Interface.Display.ShowToolTip("Comment:", CommentType.Split(comment, out type),
				(int)(mousepos.x + 32 * MainForm.DPIScaler.Width), (int)(mousepos.y + 8 * MainForm.DPIScaler.Height));
		}

		// Call inside StartOverlay; activekind is the element type the current mode edits
		public void Render(IRenderer2D renderer, Type activekind, MapElement highlighted)
		{
			CommentDisplay display = General.Settings.CommentDisplay;
			if(display == CommentDisplay.Off || General.Map == null) return;
			bool text = display == CommentDisplay.IconsAndText && renderer.Scale >= TEXT_MIN_SCALE;

			torender.Clear();
			seen.Clear();
			foreach(Sector s in General.Map.Map.Sectors) RenderElement(renderer, s, activekind, highlighted, text);
			foreach(Linedef l in General.Map.Map.Linedefs) RenderElement(renderer, l, activekind, highlighted, text);
			foreach(Vertex v in General.Map.Map.Vertices) RenderElement(renderer, v, activekind, highlighted, text);
			foreach(Thing t in General.Map.ThingsFilter.VisibleThings) RenderElement(renderer, t, activekind, highlighted, text);
			if(torender.Count > 0) renderer.RenderText(torender);
			torender.Clear();

			// Labels of elements that lost their comment or were deleted
			if(labels.Count > seen.Count)
			{
				List<MapElement> stale = new List<MapElement>();
				foreach(MapElement e in labels.Keys) if(!seen.Contains(e)) stale.Add(e);
				foreach(MapElement e in stale) { labels[e].Dispose(); labels.Remove(e); }
			}
		}

		// Redraws one element's icon, for a highlight change without a full redraw
		public void RenderOne(IRenderer2D renderer, MapElement e, Type activekind, MapElement highlighted)
		{
			if(General.Settings.CommentDisplay == CommentDisplay.Off || e == null || e.IsDisposed) return;
			torender.Clear();
			RenderElement(renderer, e, activekind, highlighted, false);
			torender.Clear();
		}

		private void RenderElement(IRenderer2D renderer, MapElement e, Type activekind, MapElement highlighted, bool text)
		{
			string comment = BinaryMapComments.GetComment(e);
			if(comment == null) return;

			bool active = e.GetType() == activekind;
			int type;
			CommentType.Split(comment, out type);

			PixelColor c = (e == highlighted && active) ? General.Colors.Highlight
				: ((e is SelectableElement && ((SelectableElement)e).Selected && active) ? General.Colors.Selection : PixelColor.FromColor(Color.White));
			if(!active) c = c.WithAlpha(DIMMED_ALPHA);

			bool first = true;
			foreach(RectangleF rect in IconRects(renderer, e))
			{
				renderer.RenderRectangleFilled(rect, c, true, General.Map.Data.CommentTextures[type]);
				if(text && first) AddLabel(renderer, e, comment, rect, active);
				first = false;
			}
		}

		private IEnumerable<RectangleF> IconRects(IRenderer2D renderer, MapElement e)
		{
			float s = renderer.Scale;
			if(e is Thing)
			{
				Thing t = (Thing)e;
				float size = (((t.FixedSize || General.Settings.FixedThingsScale) && s > 1.0f) ? t.Size / s : t.Size);
				if(size * s < 1.5f) yield break; // too small to see
				yield return new RectangleF((float)(t.Position.x + size - 10 / s), (float)(t.Position.y + size + 18 / s), 16 / s, -16 / s);
			}
			else if(e is Linedef)
			{
				Vector2D center = ((Linedef)e).GetCenterPoint();
				yield return new RectangleF((float)(center.x - 8 / s), (float)(center.y + 18 / s), 16 / s, -16 / s);
			}
			else if(e is Vertex)
			{
				// Up and right of the vertex, clear of its handle
				Vector2D p = ((Vertex)e).Position;
				yield return new RectangleF((float)(p.x + 4 / s), (float)(p.y + 20 / s), 16 / s, -16 / s);
			}
			else if(e is Sector)
			{
				Sector sector = (Sector)e;
				if(sector.Selected) yield break; // the selection labels sit there
				if(sector.Labels.Count > 0)
				{
					foreach(LabelPositionInfo info in sector.Labels)
						yield return new RectangleF((float)(info.position.x - 8 / s), (float)(info.position.y + 8 / s), 16 / s, -16 / s);
				}
				else
				{
					Vector2D center = new Vector2D(sector.BBox.Left + sector.BBox.Width / 2, sector.BBox.Top + sector.BBox.Height / 2);
					yield return new RectangleF((float)(center.x - 8 / s), (float)(center.y + 8 / s), 16 / s, -16 / s);
				}
			}
		}

		private void AddLabel(IRenderer2D renderer, MapElement e, string comment, RectangleF icon, bool active)
		{
			TextLabel label;
			if(!labels.TryGetValue(e, out label))
			{
				label = new TextLabel(TextLabelKind.General);
				label.TransformCoords = true;
				label.AlignX = TextAlignmentX.Left;
				label.AlignY = TextAlignmentY.Middle;
				label.DrawBackground = true;
				labels.Add(e, label);
			}

			label.Text = LabelText(comment);
			label.Color = active ? PixelColor.FromColor(Color.White) : PixelColor.FromColor(Color.White).WithAlpha(DIMMED_ALPHA);
			label.BackColor = General.Colors.LabelBack(active ? (byte)192 : DIMMED_ALPHA);
			Vector2D location = new Vector2D(icon.Right + 3 / renderer.Scale, icon.Y + icon.Height / 2);
			if(label.Location != location) label.Location = location; // the setter rebuilds the label's vertices
			seen.Add(e);
			if(label.Text.Length > 0) torender.Add(label);
		}

		public void Dispose()
		{
			foreach(TextLabel l in labels.Values) l.Dispose();
			labels.Clear();
		}

		#endregion
	}
}
