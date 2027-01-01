#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using CodeImp.DoomBuilder.Actions;
using CodeImp.DoomBuilder.BuilderModes.Interface;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Rendering;
using CodeImp.DoomBuilder.Windows;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	[EditMode(DisplayName = "Inset Sector Outline",
			  AllowCopyPaste = false,
			  Volatile = true)]
	public sealed class InsetSectorsMode : BaseClassicMode
	{
		#region ================== Constants

		internal const int DEFAULT_DISTANCE = 16;
		private const float LINE_THICKNESS = 0.6f;
		private static readonly PixelColor ERROR_COLOR = new PixelColor(255, 255, 0, 255);

		#endregion

		#region ================== Structures

		// One boundary loop, walked with the selection on its left
		private sealed class Loop
		{
			public List<Vector2D> Points;
			public List<Linedef> Lines;
			public bool VoidHole;
		}

		private sealed class Outline
		{
			public List<Loop> Loops = new List<Loop>();
			public HashSet<Linedef> Boundary = new HashSet<Linedef>();
		}

		#endregion

		#region ================== Variables

		private readonly List<Sector> selectedsectors;
		private readonly Outline outline;
		private readonly List<IList<Vector2D>> loops = new List<IList<Vector2D>>();
		private readonly bool[] voidholes;
		private readonly List<Linedef> otherlines = new List<Linedef>();
		private readonly List<Linedef> nearlines = new List<Linedef>();
		private readonly Dictionary<Linedef, Vector2D> walknormals = new Dictionary<Linedef, Vector2D>();
		private readonly List<Vector2D> crossings = new List<Vector2D>();
		private RingSet rings;

		// VoidHoles' last result, for the distance and ring count in deepkey
		private bool[] deepholes;
		private int deepkey;

		private HintLabel hintlabel;
		private InsetSectorsOptionsPanel panel;

		// Mouse tracking measures from the anchor, until keyboard input takes over
		private bool tracking = true;
		private bool anchored;
		private Vector2D anchor;
		private Linedef anchorline;
		private int trackeddistance;
		private bool snaptogrid;

		// A left release only accepts after a press seen by this mode
		private bool leftdown;

		#endregion

		#region ================== Properties

		// Just keep the base mode button checked
		public override string EditModeButtonName { get { return General.Editing.PreviousStableMode.Name; } }

		#endregion

		#region ================== Constructor / Disposer

		public InsetSectorsMode()
		{
			selectedsectors = new List<Sector>(General.Map.Map.GetSelectedSectors(true));
			string error;
			outline = BuildOutline(selectedsectors, out error) ?? new Outline();

			voidholes = new bool[outline.Loops.Count];
			for(int i = 0; i < outline.Loops.Count; i++)
			{
				Loop loop = outline.Loops[i];
				loops.Add(loop.Points);
				voidholes[i] = loop.VoidHole;
				for(int j = 0; j < loop.Lines.Count; j++)
					walknormals[loop.Lines[j]] = (loop.Points[(j + 1) % loop.Points.Count] - loop.Points[j]).GetNormal().GetPerpendicular();
			}

			foreach(Linedef ld in General.Map.Map.Linedefs)
				if(!outline.Boundary.Contains(ld)) otherlines.Add(ld);

			hintlabel = new HintLabel(General.Colors.InfoLine);
		}

		public override void Dispose()
		{
			if(!isdisposed)
			{
				if(hintlabel != null) hintlabel.Dispose();
				if(panel != null) panel.Dispose();
				base.Dispose();
			}
		}

		#endregion

		#region ================== Outline

		// Null with a reason when the sectors' outline can't be inset
		internal static string CheckSelection(ICollection<Sector> sectors)
		{
			string error;
			BuildOutline(sectors, out error);
			return error;
		}

		private static Outline BuildOutline(ICollection<Sector> sectors, out string error)
		{
			HashSet<Sector> selected = new HashSet<Sector>(sectors);
			Outline result = new Outline();
			List<Linedef> lines = new List<Linedef>();
			List<int> emptyside = new List<int>();
			foreach(Sector s in selected)
			{
				foreach(Sidedef sd in s.Sidedefs)
				{
					Linedef ld = sd.Line;
					if(result.Boundary.Contains(ld)) continue;
					bool front = (ld.Front != null && selected.Contains(ld.Front.Sector));
					bool back = (ld.Back != null && selected.Contains(ld.Back.Sector));
					if(front == back) continue;
					result.Boundary.Add(ld);
					lines.Add(ld);

					// Orient puts the "empty" side on the walk's left: here that's the selection, on the back when it is the back
					emptyside.Add(back ? 1 : -1);
				}
			}

			if(lines.Count == 0)
			{
				error = "Can't inset: the selection has no outline.";
				return null;
			}

			Dictionary<Vertex, int> indices = new Dictionary<Vertex, int>();
			List<Vertex> vertices = new List<Vertex>();
			int[] starts = new int[lines.Count];
			int[] ends = new int[lines.Count];
			for(int i = 0; i < lines.Count; i++)
			{
				starts[i] = IndexOf(lines[i].Start, indices, vertices);
				ends[i] = IndexOf(lines[i].End, indices, vertices);
			}

			int branch;
			List<ExtrudeChain> chains = ExtrudePath.BuildChains(starts, ends, emptyside, out branch);
			if(chains == null)
			{
				error = "Can't inset: the selection's outline touches itself at vertex " + vertices[branch].Index + ".";
				return null;
			}

			foreach(ExtrudeChain chain in chains)
			{
				if(!chain.Closed || chain.Lines.Count < 3)
				{
					error = "Can't inset: the selection's outline isn't closed.";
					return null;
				}

				Loop loop = new Loop { Points = new List<Vector2D>(), Lines = new List<Linedef>() };
				foreach(int v in chain.Vertices) loop.Points.Add(vertices[v].Position);
				foreach(int l in chain.Lines) loop.Lines.Add(lines[l]);

				// A hole with void beyond any of its lines: an outset into it would fill the ring's middle
				if(OutlineRings.SignedArea(loop.Points) < 0.0)
				{
					for(int j = 0; j < loop.Lines.Count && !loop.VoidHole; j++)
					{
						Vector2D a = loop.Points[j];
						Vector2D b = loop.Points[(j + 1) % loop.Points.Count];
						Vector2D probe = (a + b) * 0.5 - (b - a).GetNormal().GetPerpendicular() * 0.5;
						if(General.Map.Map.GetSectorByCoordinates(probe) == null) loop.VoidHole = true;
					}
				}
				result.Loops.Add(loop);
			}

			error = null;
			return result;
		}

		private static int IndexOf(Vertex v, Dictionary<Vertex, int> indices, List<Vertex> vertices)
		{
			int index;
			if(indices.TryGetValue(v, out index)) return index;
			indices.Add(v, vertices.Count);
			vertices.Add(v);
			return vertices.Count - 1;
		}

		#endregion

		#region ================== Rings

		private void UpdateRings()
		{
			double distance = panel.Distance;
			int count = panel.Rings;

			// Other geometry near enough to matter
			RectangleF box = LoopsBox();
			float grow = (float)(count * Math.Abs(distance) + 2.0);
			box.Inflate(grow, grow);
			List<Line2D> others = new List<Line2D>();
			nearlines.Clear();
			foreach(Linedef ld in otherlines)
			{
				if(ld.IsDisposed) continue;
				if(ld.Rect.Right < box.Left || ld.Rect.Left > box.Right || ld.Rect.Bottom < box.Top || ld.Rect.Top > box.Bottom) continue;
				others.Add(ld.Line);
				nearlines.Add(ld);
			}

			rings = OutlineRings.Build(loops, VoidHoles(distance, count, box), others, distance, count, General.Map.FormatInterface.VertexDecimals);
			UpdateCrossings();

			string text = (distance >= 0 ? "Inset " : "Outset ") + Math.Abs(panel.Distance) + (count > 1 ? " x" + count : string.Empty);
			if(rings.Problem != null)
				text += (count > 1 ? " (" + rings.Fit + " of " + count + " rings fit: " : " (") + rings.Problem.Reason + ")";
			int skipped = SkippedCount();
			if(skipped > 0) text += " (" + skipped + (skipped == 1 ? " outline" : " outlines") + " skipped: empty inside)";
			hintlabel.Text = text;
		}

		// Holes an outset can't fill: void just past their lines, or void where one of the rings would land
		// (a pillar with a thin unselected trim around it), probed per line at each ring's depth
		private bool[] VoidHoles(double distance, int count, RectangleF box)
		{
			if(distance >= 0) return voidholes;
			int key = (int)distance * 64 + count;
			if(deepholes != null && deepkey == key) return deepholes;

			List<Sector> near = new List<Sector>();
			foreach(Sector s in General.Map.Map.Sectors)
				if(!s.IsDisposed && s.BBox.IntersectsWith(box)) near.Add(s);

			bool[] result = (bool[])voidholes.Clone();
			for(int i = 0; i < loops.Count; i++)
			{
				IList<Vector2D> loop = loops[i];
				if(result[i] || OutlineRings.SignedArea(loop) >= 0.0) continue;
				for(int k = 1; k <= count && !result[i]; k++)
				{
					for(int j = 0; j < loop.Count && !result[i]; j++)
					{
						Vector2D a = loop[j], b = loop[(j + 1) % loop.Count];
						Vector2D probe = (a + b) * 0.5 - (b - a).GetNormal().GetPerpendicular() * (k * -distance);
						if(!InAnySector(probe, near)) result[i] = true;
					}
				}
			}

			deepholes = result;
			deepkey = key;
			return result;
		}

		private static bool InAnySector(Vector2D p, List<Sector> sectors)
		{
			foreach(Sector s in sectors)
				if(s.Intersect(p)) return true;
			return false;
		}

		private int SkippedCount()
		{
			int skipped = 0;
			if(rings != null) foreach(bool s in rings.Skipped) if(s) skipped++;
			return skipped;
		}

		private RectangleF LoopsBox()
		{
			double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
			foreach(IList<Vector2D> loop in loops)
			{
				foreach(Vector2D p in loop)
				{
					left = Math.Min(left, p.x);
					top = Math.Min(top, p.y);
					right = Math.Max(right, p.x);
					bottom = Math.Max(bottom, p.y);
				}
			}
			if(left > right) return RectangleF.Empty;
			return RectangleF.FromLTRB((float)left, (float)top, (float)right, (float)bottom);
		}

		// Where the fitting rings cross unselected lines, which Draw Lines will split
		private void UpdateCrossings()
		{
			crossings.Clear();
			for(int k = 0; k < rings.Fit; k++)
			{
				foreach(ExtrudeOffset ring in rings.Rings[k])
				{
					if(ring == null) continue;
					for(int i = 0; i < ring.Points.Count; i++)
					{
						Line2D segment = new Line2D(ring.Points[i], ring.Points[(i + 1) % ring.Points.Count]);
						RectangleF box = RectangleF.FromLTRB((float)Math.Min(segment.v1.x, segment.v2.x), (float)Math.Min(segment.v1.y, segment.v2.y),
															 (float)Math.Max(segment.v1.x, segment.v2.x), (float)Math.Max(segment.v1.y, segment.v2.y));
						foreach(Linedef ld in nearlines)
						{
							if(ld.IsDisposed || ld.Rect.Right < box.Left || ld.Rect.Left > box.Right || ld.Rect.Bottom < box.Top || ld.Rect.Top > box.Bottom) continue;
							double u;
							if(ld.Line.GetIntersection(segment, out u) && u > 0.001 && u < 0.999)
								crossings.Add(segment.GetCoordinatesAt(u));
						}
					}
				}
			}
		}

		private void SetAnchor(Vector2D pos)
		{
			anchor = pos;
			anchorline = MapSet.NearestLinedef(outline.Boundary, pos);
			anchored = true;
		}

		// Distance from the cursor's displacement along the anchor line's inward normal
		private void UpdateTracking()
		{
			snaptogrid = General.Interface.ShiftState ^ General.Interface.SnapToGrid;
			if(anchorline == null || !walknormals.ContainsKey(anchorline)) return;
			Vector2D normal = walknormals[anchorline];
			double distance = Vector2D.DotProduct(mousemappos - anchor, normal);
			double step = (snaptogrid ? General.Map.Grid.GridSize : 1.0);
			panel.SetValues((int)(Math.Round(distance / step) * step), panel.Rings, panel.FloorStep, panel.CeilingStep, panel.BrightnessStep);
			trackeddistance = panel.Distance;
			UpdateRings();
			Vector2D labelpos = mousemappos + new Vector2D(16, 16) / renderer.Scale;
			hintlabel.Move(labelpos, labelpos);
		}

		#endregion

		#region ================== Settings panel

		private void AddInterface()
		{
			panel = new InsetSectorsOptionsPanel();
			panel.SetValues(General.Settings.ReadPluginSetting("insetsectorsmode.distance", DEFAULT_DISTANCE),
							General.Settings.ReadPluginSetting("insetsectorsmode.rings", 1),
							General.Settings.ReadPluginSetting("insetsectorsmode.floorstep", 0),
							General.Settings.ReadPluginSetting("insetsectorsmode.ceilstep", 0),
							General.Settings.ReadPluginSetting("insetsectorsmode.brightstep", 0));
			panel.Register();
			panel.OnValueChanged += OnValuesChanged;
			panel.OnDistanceTyped += OnDistanceTyped;
		}

		private void RemoveInterface()
		{
			panel.OnValueChanged -= OnValuesChanged;
			panel.OnDistanceTyped -= OnDistanceTyped;
			General.Settings.WritePluginSetting("insetsectorsmode.distance", panel.Distance);
			General.Settings.WritePluginSetting("insetsectorsmode.rings", panel.Rings);
			General.Settings.WritePluginSetting("insetsectorsmode.floorstep", panel.FloorStep);
			General.Settings.WritePluginSetting("insetsectorsmode.ceilstep", panel.CeilingStep);
			General.Settings.WritePluginSetting("insetsectorsmode.brightstep", panel.BrightnessStep);
			panel.Unregister();
		}

		// Typing starts before the value commits, and tracking would overwrite the text meanwhile
		private void OnDistanceTyped(object sender, EventArgs e)
		{
			if(!tracking) return;
			tracking = false;
			UpdateRings();
			General.Interface.RedrawDisplay();
		}

		private void OnValuesChanged(object sender, EventArgs e)
		{
			// A typed or stepped distance wins over the mouse for the rest of this session
			if(panel.Distance != trackeddistance) tracking = false;
			UpdateRings();
			General.Interface.RedrawDisplay();
		}

		#endregion

		#region ================== Events

		public override void OnHelp()
		{
			General.ShowHelp("gzdb/features/classic_modes/mode_insetsectors.html");
		}

		public override void OnCancel()
		{
			base.OnCancel();
			General.Editing.ChangeMode(General.Editing.PreviousStableMode.Name);
		}

		// Right-click cancels on release, so the release doesn't reach the mode returned to
		protected override void OnEditEnd()
		{
			bool pressed = editpressed;
			base.OnEditEnd();
			if(pressed) OnCancel();
		}

		// BaseClassicMode turns a double left-click into an edit click, which would cancel here
		public override void OnMouseDoubleClick(MouseEventArgs e) { }

		public override void OnEngage()
		{
			base.OnEngage();
			renderer.SetPresentation(Presentation.Standard);
			AddInterface();
			trackeddistance = panel.Distance;

			// From the menu, mousemappos holds screen coordinates until the mouse enters the map
			if(mouseinside) SetAnchor(mousemappos);
			UpdateRings();
			if(loops.Count > 0) hintlabel.Move(loops[0][0], loops[0][0]);
		}

		public override void OnDisengage()
		{
			base.OnDisengage();
			RemoveInterface();
		}

		public override void OnAccept()
		{
			// A value typed but not yet committed lands now, so the check sees what will be drawn
			if(loops.Count > 0) UpdateRings();
			if(rings == null || loops.Count == 0 || rings.Fit == 0)
			{
				string reason = (loops.Count == 0 ? "nothing selected"
							   : rings != null && rings.Problem != null ? rings.Problem.Reason : "no ring fits");
				General.Interface.DisplayStatus(StatusType.Warning, "Can't inset: " + reason + ".");
				return;
			}

			double distance = panel.Distance;
			int floorstep = panel.FloorStep, ceilstep = panel.CeilingStep, brightstep = panel.BrightnessStep;
			RingSet set = rings;
			string what = (selectedsectors.Count == 1 ? "a sector outline" : selectedsectors.Count + " sectors' outline");
			General.Map.UndoRedo.CreateUndo((distance > 0 ? "Inset " : "Outset ") + what);

			string walltexture = WallTexture(selectedsectors);

			// Where sectors were before drawing, to tell outset band pieces drawn into the void
			RectangleF box = LoopsBox();
			float grow = (float)(set.Fit * Math.Abs(distance) + 2.0);
			box.Inflate(grow, grow);
			List<Vector2D> oldtriangles = new List<Vector2D>();
			if(distance < 0)
			{
				foreach(Sector s in General.Map.Map.Sectors)
					if(s.BBox.IntersectsWith(box) && s.Triangles != null) oldtriangles.AddRange(s.Triangles.Vertices);
			}

			List<Linedef> drawnlines = new List<Linedef>();
			for(int k = 0; k < set.Fit; k++)
			{
				foreach(ExtrudeOffset ring in set.Rings[k])
				{
					if(ring == null) continue;
					List<DrawnVertex> points = new List<DrawnVertex>();
					foreach(Vector2D p in ring.Points) points.Add(Drawn(p));
					points.Add(Drawn(ring.Points[0]));

					if(!Tools.DrawLines(points, false, BuilderPlug.Me.AutoAlignTextureOffsetsOnCreate))
					{
						// Withdrawing also cancels this volatile mode
						General.Map.UndoRedo.WithdrawUndo();
						General.Interface.DisplayStatus(StatusType.Warning, "Inset failed.");
						if(General.Editing.Mode == this) General.Editing.CancelMode();
						return;
					}

					// Marks only last until the next draw
					drawnlines.AddRange(General.Map.Map.GetMarkedLinedefs(true));
				}
			}

			General.Map.Map.SnapAllToAccuracy();

			// Rounding can leave coincident vertices and zero-length lines behind
			drawnlines.RemoveAll(ld => ld.IsDisposed);
			HashSet<Vertex> drawnverts = new HashSet<Vertex>();
			foreach(Linedef ld in drawnlines)
			{
				drawnverts.Add(ld.Start);
				drawnverts.Add(ld.End);
			}
			MapSet.JoinVertices(new List<Vertex>(drawnverts), 0.01f);
			drawnlines.RemoveAll(ld => ld.IsDisposed);
			MapSet.RemoveLoopedLinedefs(drawnlines);
			drawnlines.RemoveAll(ld => ld.IsDisposed);

			General.Map.Map.Update();
			if(General.Settings.SplitJoinedSectors)
			{
				Tools.SplitOuterSectors(drawnlines);
				General.Map.Map.Update();
			}

			// Every draw is done before any value changes, so each sector steps from what it inherited
			Dictionary<Sector, int> levels = new Dictionary<Sector, int>();
			List<Sector> voidpieces = new List<Sector>();
			foreach(Sector s in General.Map.Map.Sectors)
			{
				if(s.IsDisposed || !s.BBox.IntersectsWith(box)) continue;
				Vector2D p;
				if(!InteriorPoint(s, out p)) continue;
				levels[s] = OutlineRings.LevelAt(p, loops, set, distance);
				if(distance < 0 && levels[s] > 0 && !InTriangles(p, oldtriangles)) voidpieces.Add(s);
			}
			CopyAcrossOutline(voidpieces, levels);

			HashSet<Sector> stepped = new HashSet<Sector>();
			if(floorstep != 0 || ceilstep != 0 || brightstep != 0)
			{
				foreach(KeyValuePair<Sector, int> pair in levels)
				{
					int k = pair.Value;
					if(k <= 0) continue;
					Sector s = pair.Key;
					s.FloorHeight += k * floorstep;
					s.CeilHeight = Math.Max(s.FloorHeight, s.CeilHeight + k * ceilstep);
					s.Brightness = General.Clamp(s.Brightness + k * brightstep, 0, 255);
					stepped.Add(s);
				}
			}

			// Uppers and lowers the steps opened up get the selection's wall texture; existing ones stay
			foreach(Sector s in stepped)
			{
				foreach(Sidedef sd in s.Sidedefs)
				{
					FillTextures(sd, walltexture);
					if(sd.Other != null) FillTextures(sd.Other, walltexture);
				}
			}

			// The result stays selected, so the action can be repeated
			General.Map.Map.ClearAllSelected();
			foreach(KeyValuePair<Sector, int> pair in levels)
			{
				bool select = (distance > 0 ? pair.Value == set.Fit : pair.Value >= 0);
				if(select) pair.Key.Selected = true;
			}

			General.Map.Map.Update();
			General.Map.Data.UpdateUsedTextures();
			General.Map.Renderer2D.UpdateExtraFloorFlag();
			General.Map.IsChanged = true;

			General.Editing.ChangeMode(General.Editing.PreviousStableMode.Name);
		}

		// Draw Lines fills a void band piece from whichever sector it finds; it takes the one inward across its ring instead,
		// the selection for ring 1, so the bands step from the selection's values
		private void CopyAcrossOutline(List<Sector> voidpieces, Dictionary<Sector, int> levels)
		{
			HashSet<Sector> selected = new HashSet<Sector>(selectedsectors);
			HashSet<Sector> done = new HashSet<Sector>();
			voidpieces.Sort((a, b) => levels[a].CompareTo(levels[b]));
			foreach(Sector s in voidpieces)
			{
				int k = levels[s];
				Sector source = null;
				foreach(Sidedef sd in s.Sidedefs)
				{
					Sector other = (sd.Other != null ? sd.Other.Sector : null);
					int level;
					if(other == null || !levels.TryGetValue(other, out level) || level != k - 1) continue;
					if(k == 1 ? selected.Contains(other) : done.Contains(other))
					{
						source = other;
						break;
					}
				}
				// No inward piece to follow (a void pillar the band crosses): keep what Draw Lines chose
				if(source == null) continue;
				source.CopyPropertiesTo(s);
				done.Add(s);
			}
		}

		private static bool InTriangles(Vector2D p, List<Vector2D> triangles)
		{
			for(int i = 0; i + 2 < triangles.Count; i += 3)
			{
				Vector2D a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
				double d1 = Cross(a, b, p), d2 = Cross(b, c, p), d3 = Cross(c, a, p);
				bool neg = (d1 < 0 || d2 < 0 || d3 < 0), pos = (d1 > 0 || d2 > 0 || d3 > 0);
				if(!(neg && pos)) return true;
			}
			return false;
		}

		private static double Cross(Vector2D a, Vector2D b, Vector2D p)
		{
			return (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
		}

		private static DrawnVertex Drawn(Vector2D p)
		{
			return new DrawnVertex { pos = p, stitch = true, stitchline = true };
		}

		// The centroid of the sector's first triangle
		internal static bool InteriorPoint(Sector s, out Vector2D p)
		{
			p = new Vector2D();
			if(s.Triangles == null || s.Triangles.Vertices.Count < 3) return false;
			p = (s.Triangles.Vertices[0] + s.Triangles.Vertices[1] + s.Triangles.Vertices[2]) / 3.0;
			return true;
		}

		// The selection's most used wall texture: middles of one-sided lines, else uppers and lowers
		private static string WallTexture(ICollection<Sector> sectors)
		{
			Dictionary<string, int> middles = new Dictionary<string, int>();
			Dictionary<string, int> parts = new Dictionary<string, int>();
			foreach(Sector s in sectors)
			{
				foreach(Sidedef sd in s.Sidedefs)
				{
					if(sd.Other == null) Count(middles, sd.MiddleTexture);
					else
					{
						Count(parts, sd.HighTexture);
						Count(parts, sd.LowTexture);
					}
				}
			}
			string best = MostUsed(middles) ?? MostUsed(parts);
			return best ?? General.Settings.DefaultTexture;
		}

		private static void Count(Dictionary<string, int> counts, string name)
		{
			if(string.IsNullOrEmpty(name) || name == "-") return;
			int n;
			counts.TryGetValue(name, out n);
			counts[name] = n + 1;
		}

		private static string MostUsed(Dictionary<string, int> counts)
		{
			string best = null;
			int most = 0;
			foreach(KeyValuePair<string, int> pair in counts)
			{
				if(pair.Value > most || (pair.Value == most && string.CompareOrdinal(pair.Key, best) < 0))
				{
					best = pair.Key;
					most = pair.Value;
				}
			}
			return best;
		}

		private static void FillTextures(Sidedef sd, string texture)
		{
			if(sd.LongHighTexture == MapSet.EmptyLongName && sd.HighRequired()) sd.SetTextureHigh(texture);
			if(sd.LongLowTexture == MapSet.EmptyLongName && sd.LowRequired()) sd.SetTextureLow(texture);
		}

		public override void OnRedrawDisplay()
		{
			renderer.RedrawSurface();

			if(renderer.StartPlotter(true))
			{
				renderer.PlotLinedefSet(General.Map.Map.Linedefs);
				renderer.PlotVerticesSet(General.Map.Map.Vertices);
				renderer.Finish();
			}

			if(renderer.StartThings(true))
			{
				renderer.RenderThingSet(General.Map.Map.Things, General.Settings.ActiveThingsAlpha);
				renderer.Finish();
			}

			if(renderer.StartOverlay(true))
			{
				float vsize = (renderer.VertexSize + 1.0f) / renderer.Scale;
				foreach(Linedef ld in outline.Boundary)
					renderer.RenderLine(ld.Start.Position, ld.End.Position, LINE_THICKNESS, General.Colors.Selection, true);

				if(rings != null)
				{
					for(int k = 0; k < rings.Rings.Length; k++)
					{
						PixelColor color = (k < rings.Fit ? General.Colors.Highlight : ERROR_COLOR);
						foreach(ExtrudeOffset ring in rings.Rings[k])
						{
							if(ring == null) continue;
							for(int i = 0; i < ring.Points.Count; i++)
								renderer.RenderLine(ring.Points[i], ring.Points[(i + 1) % ring.Points.Count], LINE_THICKNESS, color, true);
							foreach(Vector2D p in ring.Points)
								renderer.RenderRectangleFilled(new RectangleF((float)(p.x - vsize), (float)(p.y - vsize), vsize * 2.0f, vsize * 2.0f), color, true);
						}
					}
				}

				foreach(Vector2D p in crossings)
					renderer.RenderRectangle(new RectangleF((float)(p.x - vsize), (float)(p.y - vsize), vsize * 2.0f, vsize * 2.0f), 1.0f, General.Colors.Indication, true);

				renderer.RenderText(hintlabel);
				renderer.Finish();
			}

			renderer.Present();
		}

		public override void OnMouseDown(MouseEventArgs e)
		{
			base.OnMouseDown(e);
			if(e.Button == MouseButtons.Left) leftdown = true;
		}

		public override void OnMouseUp(MouseEventArgs e)
		{
			base.OnMouseUp(e);
			if(e.Button != MouseButtons.Left || !leftdown) return;
			leftdown = false;
			General.Editing.AcceptMode();
		}

		public override void OnMouseMove(MouseEventArgs e)
		{
			base.OnMouseMove(e);
			if(panning || !tracking || !mouseinside) return;
			if(!anchored)
			{
				SetAnchor(mousemappos);
				return;
			}

			UpdateTracking();
			General.Interface.RedrawDisplay();
		}

		// Shift changes the result without a mouse move
		public override void OnKeyDown(KeyEventArgs e)
		{
			base.OnKeyDown(e);
			UpdateModifiers();
		}

		public override void OnKeyUp(KeyEventArgs e)
		{
			base.OnKeyUp(e);
			UpdateModifiers();
		}

		private void UpdateModifiers()
		{
			if(!tracking || !anchored || !mouseinside) return;
			if(snaptogrid == (General.Interface.ShiftState ^ General.Interface.SnapToGrid)) return;
			UpdateTracking();
			General.Interface.RedrawDisplay();
		}

		#endregion

		#region ================== Actions

		[BeginAction("increasebevel")]
		private void IncreaseDistance() { panel.Distance += General.Map.Grid.GridSize; }

		[BeginAction("decreasebevel")]
		private void DecreaseDistance() { panel.Distance -= General.Map.Grid.GridSize; }

		[BeginAction("increasesubdivlevel")]
		private void IncreaseRings() { panel.Rings += 1; }

		[BeginAction("decreasesubdivlevel")]
		private void DecreaseRings() { panel.Rings -= 1; }

		#endregion
	}
}
