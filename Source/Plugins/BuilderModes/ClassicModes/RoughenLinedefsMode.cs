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
	[EditMode(DisplayName = "Roughen Linedefs",
			  AllowCopyPaste = false,
			  Volatile = true)]
	public sealed class RoughenLinedefsMode : BaseClassicMode
	{
		#region ================== Constants

		internal const int DEFAULT_SEGMENT = 32;
		internal const int DEFAULT_DISPLACEMENT = 8;
		internal const int DEFAULT_SEED = 1;
		private const float LINE_THICKNESS = 0.6f;

		#endregion

		#region ================== Structures

		private sealed class Entry
		{
			public Linedef Line;

			// The "into the sector" side: +1 left of start->end (back), -1 right (front)
			public int IntoSign;

			public List<Vector2D> Points;
		}

		#endregion

		#region ================== Variables

		private readonly ICollection<Linedef> selectedlines;
		private readonly ICollection<Linedef> unselectedlines;
		private readonly List<Entry> entries = new List<Entry>();

		// Vertices joining exactly two linedefs, both selected
		private readonly List<Vertex> cornercandidates = new List<Vertex>();
		private readonly Dictionary<Vertex, Vector2D> corners = new Dictionary<Vertex, Vector2D>();
		private RectangleF selectionbox;

		private RoughenProblem problem;
		private HintLabel hintlabel;
		private RoughenLinedefsOptionsPanel panel;

		#endregion

		#region ================== Properties

		// Just keep the base mode button checked
		public override string EditModeButtonName { get { return General.Editing.PreviousStableMode.Name; } }

		#endregion

		#region ================== Constructor / Disposer

		public RoughenLinedefsMode()
		{
			selectedlines = General.Map.Map.GetSelectedLinedefs(true);
			unselectedlines = General.Map.Map.GetSelectedLinedefs(false);

			// Per sector, how many selected lines border it, so two-sided lines pick the sector most of the selection borders
			Dictionary<Sector, int> borders = new Dictionary<Sector, int>();
			foreach(Linedef ld in selectedlines)
			{
				if(ld.Front != null) Count(borders, ld.Front.Sector);
				if(ld.Back != null && (ld.Front == null || ld.Back.Sector != ld.Front.Sector)) Count(borders, ld.Back.Sector);
			}

			HashSet<Vertex> seen = new HashSet<Vertex>();
			bool first = true;
			foreach(Linedef ld in selectedlines)
			{
				int into;
				if(ld.Front != null && ld.Back != null) into = (Prefers(borders, ld.Back.Sector, ld.Front.Sector) ? 1 : -1);
				else into = (ld.Back != null ? 1 : -1);
				entries.Add(new Entry { Line = ld, IntoSign = into });

				foreach(Vertex v in new[] { ld.Start, ld.End })
				{
					if(!seen.Add(v)) continue;
					if(v.Linedefs.Count != 2) continue;
					bool both = true;
					foreach(Linedef other in v.Linedefs) both &= other.Selected;
					if(both) cornercandidates.Add(v);
				}

				RectangleF r = ld.Rect;
				selectionbox = (first ? r : RectangleF.Union(selectionbox, r));
				first = false;
			}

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

		#region ================== Methods

		private static void Count(Dictionary<Sector, int> counts, Sector s)
		{
			int n;
			counts.TryGetValue(s, out n);
			counts[s] = n + 1;
		}

		private static int Borders(Dictionary<Sector, int> counts, Sector s)
		{
			int n;
			counts.TryGetValue(s, out n);
			return n;
		}

		// Whether a beats b as "the sector": more selected lines border it, or on a tie (a pool or a
		// shoreline, both sides of every line) a larger share of its own sides is selected
		private static bool Prefers(Dictionary<Sector, int> counts, Sector a, Sector b)
		{
			int ca = Borders(counts, a);
			int cb = Borders(counts, b);
			if(ca != cb) return ca > cb;
			return (long)ca * Math.Max(1, b.Sidedefs.Count) > (long)cb * Math.Max(1, a.Sidedefs.Count);
		}

		private int SideOf(Entry e)
		{
			switch(panel.Direction)
			{
				case RoughenDirection.Into: return e.IntoSign;
				case RoughenDirection.Away: return -e.IntoSign;
				default: return 0;
			}
		}

		private Vector2D PositionOf(Vertex v)
		{
			Vector2D p;
			return (corners.TryGetValue(v, out p) ? p : v.Position);
		}

		private void Generate()
		{
			RoughenOptions o = new RoughenOptions
			{
				Segment = panel.Segment,
				Displacement = panel.Displacement,
				Seed = panel.Seed,
				Decimals = General.Map.FormatInterface.VertexDecimals,
			};

			Dictionary<Linedef, int> sides = new Dictionary<Linedef, int>();
			foreach(Entry e in entries) sides[e.Line] = SideOf(e);

			// Corners move first, so the lines are generated between their final ends
			corners.Clear();
			if(!panel.KeepCorners)
			{
				foreach(Vertex v in cornercandidates)
				{
					List<Linedef> pair = new List<Linedef>(v.Linedefs);
					Linedef a = pair[0];
					Linedef b = pair[1];
					Vertex prev = (a.End == v ? a.Start : a.End);
					Vertex next = (b.Start == v ? b.End : b.Start);

					// Each line's side, for the walk prev -> v -> next
					int sa = sides[a] * (a.End == v ? 1 : -1);
					int sb = sides[b] * (b.Start == v ? 1 : -1);
					if(sa != sb) continue;

					Vector2D moved = RoughenPath.Corner(prev.Position, v.Position, next.Position, sa, o);
					if(moved != v.Position) corners[v] = moved;
				}
			}

			List<RoughenLine> lines = new List<RoughenLine>(entries.Count);
			foreach(Entry e in entries)
			{
				Linedef ld = e.Line;
				e.Points = RoughenPath.Points(PositionOf(ld.Start), PositionOf(ld.End), ld.Start.Position, ld.End.Position, sides[ld], o);
				bool unchanged = (e.Points.Count == 2 && !corners.ContainsKey(ld.Start) && !corners.ContainsKey(ld.End));
				lines.Add(new RoughenLine { Points = e.Points, StartVertex = ld.Start.Index, EndVertex = ld.End.Index, Unchanged = unchanged });
			}

			// Only unselected lines the roughened ones can reach
			RectangleF box = RectangleF.Inflate(selectionbox, panel.Displacement + 1, panel.Displacement + 1);
			List<RoughenOther> others = new List<RoughenOther>();
			foreach(Linedef ld in unselectedlines)
			{
				if(!ld.Rect.IntersectsWith(box) && !box.Contains(ld.Rect)) continue;
				others.Add(new RoughenOther { Start = ld.Start.Position, End = ld.End.Position, StartVertex = ld.Start.Index, EndVertex = ld.End.Index });
			}

			problem = RoughenPath.Validate(lines, others);
			if(problem != null)
			{
				Vector2D at = entries[problem.Line].Line.GetCenterPoint();
				hintlabel.Text = "Can't roughen: " + problem.Reason;
				hintlabel.Move(at, at);
			}
			else
			{
				hintlabel.Text = string.Empty;
			}
		}

		private bool AnythingToDo()
		{
			if(corners.Count > 0) return true;
			foreach(Entry e in entries) if(e.Points.Count > 2) return true;
			return false;
		}

		// Split puts the straight distance to the line's end on each back piece; the zigzag path is longer
		private static void FixBackOffsets(List<Linedef> pieces, List<Vector2D> points)
		{
			int[] deltas = RoughenPath.BackOffsetDeltas(points);
			for(int k = 0; k < pieces.Count && k < deltas.Length; k++)
			{
				Sidedef back = pieces[k].Back;
				if(deltas[k] == 0 || back == null) continue;
				if(!((back.MiddleRequired() && back.LongMiddleTexture != MapSet.EmptyLongName) || back.HighRequired() || back.LowRequired())) continue;
				if(General.Map.UDMF && General.Map.Config.UseLocalSidedefTextureOffsets) back.SetUdmfTextureOffsetX(deltas[k]);
				else back.OffsetX += deltas[k];
			}
		}

		#endregion

		#region ================== Settings panel

		private void AddInterface()
		{
			panel = new RoughenLinedefsOptionsPanel();
			panel.SetValues(General.Settings.ReadPluginSetting("roughenlinedefsmode.segment", DEFAULT_SEGMENT),
							General.Settings.ReadPluginSetting("roughenlinedefsmode.displacement", DEFAULT_DISPLACEMENT),
							General.Settings.ReadPluginSetting("roughenlinedefsmode.seed", DEFAULT_SEED),
							(RoughenDirection)General.Settings.ReadPluginSetting("roughenlinedefsmode.direction", (int)RoughenDirection.Both),
							General.Settings.ReadPluginSetting("roughenlinedefsmode.keepcorners", true));
			panel.Register();
			panel.OnValueChanged += OnValuesChanged;
		}

		private void RemoveInterface()
		{
			panel.OnValueChanged -= OnValuesChanged;
			General.Settings.WritePluginSetting("roughenlinedefsmode.segment", panel.Segment);
			General.Settings.WritePluginSetting("roughenlinedefsmode.displacement", panel.Displacement);
			General.Settings.WritePluginSetting("roughenlinedefsmode.seed", panel.Seed);
			General.Settings.WritePluginSetting("roughenlinedefsmode.direction", (int)panel.Direction);
			General.Settings.WritePluginSetting("roughenlinedefsmode.keepcorners", panel.KeepCorners);
			panel.Unregister();
		}

		private void OnValuesChanged(object sender, EventArgs e)
		{
			Generate();
			General.Interface.RedrawDisplay();
		}

		#endregion

		#region ================== Events

		public override void OnHelp()
		{
			General.ShowHelp("gzdb/features/classic_modes/mode_roughenlinedefs.html");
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
			Generate();
		}

		public override void OnDisengage()
		{
			base.OnDisengage();
			RemoveInterface();
		}

		public override void OnAccept()
		{
			if(problem != null)
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Can't roughen: " + problem.Reason + ".");
				return;
			}
			if(!AnythingToDo())
			{
				General.Interface.DisplayStatus(StatusType.Warning, "Can't roughen: nothing to roughen.");
				return;
			}

			string rest = (selectedlines.Count == 1 ? "a linedef" : selectedlines.Count + " linedefs");
			General.Map.UndoRedo.CreateUndo("Roughen " + rest);
			General.Map.Map.ClearAllMarks(false);

			// Corners first, so the splits below measure final lengths
			foreach(KeyValuePair<Vertex, Vector2D> c in corners)
			{
				c.Key.Move(c.Value);
				c.Key.Marked = true;
			}

			bool interpolate = (General.Settings.SplitLineBehavior == SplitLineBehavior.Interpolate);
			foreach(Entry e in entries)
			{
				Linedef splitline = e.Line;
				splitline.Marked = true;
				splitline.Start.Marked = true;
				splitline.End.Marked = true;
				List<Linedef> pieces = new List<Linedef> { splitline };

				for(int i = 1; i < e.Points.Count - 1; i++)
				{
					Vertex v = General.Map.Map.CreateVertex(e.Points[i]);
					if(v == null)
					{
						General.Map.UndoRedo.WithdrawUndo();
						return;
					}

					splitline = splitline.Split(v);
					if(splitline == null)
					{
						General.Map.UndoRedo.WithdrawUndo();
						return;
					}

					splitline.Marked = true;
					splitline.Start.Marked = true;
					splitline.End.Marked = true;
					pieces.Add(splitline);
				}

				// Before stitching, which can flip, join or split the pieces
				if(interpolate) FixBackOffsets(pieces, e.Points);
			}

			General.Map.Map.Update();
			General.Map.Map.StitchGeometry(General.Settings.MergeGeometryMode);
			General.Map.Map.SnapAllToAccuracy();
			General.Map.Map.Update();
			General.Map.IsChanged = true;

			General.Interface.DisplayStatus(StatusType.Action, "Roughened " + rest + ".");
			General.Editing.ChangeMode(General.Editing.PreviousStableMode.Name);
		}

		public override void OnRedrawDisplay()
		{
			renderer.RedrawSurface();

			if(renderer.StartPlotter(true))
			{
				renderer.PlotLinedefSet(unselectedlines);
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
				for(int n = 0; n < entries.Count; n++)
				{
					List<Vector2D> points = entries[n].Points;
					PixelColor color = (problem != null && problem.Line == n ? ExtrudeLinedefsMode.ERROR_COLOR : General.Colors.Highlight);
					for(int i = 0; i < points.Count - 1; i++)
						renderer.RenderLine(points[i], points[i + 1], LINE_THICKNESS, color, true);

					for(int i = 1; i < points.Count - 1; i++)
						renderer.RenderRectangleFilled(new RectangleF((float)(points[i].x - vsize), (float)(points[i].y - vsize), vsize * 2.0f, vsize * 2.0f), color, true);
				}

				foreach(Vector2D p in corners.Values)
					renderer.RenderRectangleFilled(new RectangleF((float)(p.x - vsize), (float)(p.y - vsize), vsize * 2.0f, vsize * 2.0f), General.Colors.Highlight, true);

				renderer.RenderText(hintlabel);
				renderer.Finish();
			}

			renderer.Present();
		}

		#endregion

		#region ================== Actions

		// Increase means more points, so a shorter segment
		[BeginAction("increasesubdivlevel")]
		private void IncreaseSubdivLevel() { panel.Segment -= panel.SegmentIncrement; }

		[BeginAction("decreasesubdivlevel")]
		private void DecreaseSubdivLevel() { panel.Segment += panel.SegmentIncrement; }

		[BeginAction("increasebevel")]
		private void IncreaseDisplacement() { panel.Displacement += panel.DisplacementIncrement; }

		[BeginAction("decreasebevel")]
		private void DecreaseDisplacement() { panel.Displacement -= panel.DisplacementIncrement; }

		#endregion
	}
}
