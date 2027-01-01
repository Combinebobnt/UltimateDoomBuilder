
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
using CodeImp.DoomBuilder.Map;
using System.Collections.ObjectModel;
using CodeImp.DoomBuilder.IO;

#endregion

namespace CodeImp.DoomBuilder.Geometry
{
	/// <summary>
	/// Responsible for creating sector polygons.
	/// Performs triangulation of sectors by using ear clipping.
	/// </summary>
	public sealed class Triangulation
	{
		#region ================== Delegates

		#if DEBUG
		
		// For debugging purpose only!
		// These are not called in a release build
		public delegate void ShowPolygon(LinkedList<EarClipVertex> p);
		public delegate void ShowEarClip(EarClipVertex[] found, LinkedList<EarClipVertex> remaining);
		public delegate void ShowRemaining(LinkedList<EarClipVertex> remaining);
		
		// For debugging purpose only!
		// These are not called in a release build
		public ShowPolygon OnShowPolygon;
		public ShowEarClip OnShowEarClip;
		public ShowRemaining OnShowRemaining;
		
		#endif

		#endregion

		#region ================== Constants

		#endregion

		#region ================== Fast paths

		// Exact twins of the quadratic steps for sectors with many holes or islands: null uses them past the thresholds below,
		// true always, false never (tests compare both sides)
		internal static bool? ForceFastPaths;
		internal static int FastTracePasses = 16;
		internal static int FastTreePolygons = 16;
		internal static int FastCutHoles = 8;
		internal static int FastReflexes = 64;

		private static bool UseFast(int count, int threshold)
		{
			return ForceFastPaths ?? (count >= threshold);
		}

		#endregion

		#region ================== Variables

		// Number of vertices per island
		private ReadOnlyCollection<int> islandvertices;
		
		// Vertices that result from the triangulation, 3 per triangle.
		private ReadOnlyCollection<Vector2D> vertices;

		// These sidedefs match with the vertices. If a vertex is not the start
		// along a sidedef, this list contains a null entry for that vertex.
		private ReadOnlyCollection<Sidedef> sidedefs;
		
		// Temporary array for the sidedefs deserialization
		private int[] sidedefindices;
		
		#endregion
		
		#region ================== Properties
		
		public ReadOnlyCollection<int> IslandVertices { get { return islandvertices; } }
		public ReadOnlyCollection<Vector2D> Vertices { get { return vertices; } }
		public ReadOnlyCollection<Sidedef> Sidedefs { get { return sidedefs; } }
		
		#endregion
		
		#region ================== Constructor / Disposer

		// Constructor
		public static Triangulation Create(Sector sector)
		{
			Triangulation t = new Triangulation();
			t.Triangulate(sector);
			return t;
		}

		// Constructor
		public Triangulation()
		{
			islandvertices = Array.AsReadOnly(new int[0]);
			vertices = Array.AsReadOnly(new Vector2D[0]);
			sidedefs = Array.AsReadOnly(new Sidedef[0]);
		}

		// This performs the triangulation
		public void Triangulate(Sector s)
		{
			// Initialize
			List<int> islandslist = new List<int>();
			List<Vector2D> verticeslist = new List<Vector2D>();
			List<Sidedef> sidedefslist = new List<Sidedef>();

			// We have no destructor
			GC.SuppressFinalize(this);
			
			/*
			 * This process is divided into several steps:
			 * 
			 * 1) Tracing the sector lines to find clockwise outer polygons
			 * and counter-clockwise inner polygons. These are arranged in a
			 * polygon tree for the next step.
			 * 
			 * 2) Cutting the inner polygons to make a flat list of only
			 * outer polygons.
			 * 
			 * 3) Ear-clipping the polygons to create triangles.
			 * 
			 */

			// TRACING
			List<EarClipPolygon> polys = DoTrace(s);
			
			// CUTTING
			DoCutting(polys);
			
			// EAR-CLIPPING
			foreach(EarClipPolygon p in polys)
				islandslist.Add(DoEarClip(p, verticeslist, sidedefslist));

			// Make arrays
			islandvertices = Array.AsReadOnly(islandslist.ToArray());
			vertices = Array.AsReadOnly(verticeslist.ToArray());
			sidedefs = Array.AsReadOnly(sidedefslist.ToArray());
		}

		#endregion
		
		#region ================== Serialization
		
		// Serialize / deserialize
		internal void ReadWrite(IReadWriteStream s)
		{
			if(s.IsWriting)
			{
				s.wInt(islandvertices.Count);
				for(int i = 0; i < islandvertices.Count; i++) s.wInt(islandvertices[i]);
				
				s.wInt(vertices.Count);
				for(int i = 0; i < vertices.Count; i++) s.wVector2D(vertices[i]);
				
				s.wInt(sidedefs.Count);
				for(int i = 0; i < sidedefs.Count; i++)
				{
					if(sidedefs[i] != null)
						s.wInt(sidedefs[i].SerializedIndex);
					else
						s.wInt(-1);
				}
			}
			else
			{
				int c;
				
				s.rInt(out c);
				int[] islandverticeslist = new int[c];
				for(int i = 0; i < c; i++) s.rInt(out islandverticeslist[i]);
				islandvertices = Array.AsReadOnly(islandverticeslist);
				
				s.rInt(out c);
				Vector2D[] verticeslist = new Vector2D[c];
				for(int i = 0; i < c; i++) s.rVector2D(out verticeslist[i]);
				vertices = Array.AsReadOnly(verticeslist);
				
				s.rInt(out c);
				sidedefindices = new int[c];
				for(int i = 0; i < c; i++) s.rInt(out sidedefindices[i]);
			}
		}
		
		// After deserialization we need to find the actual sidedefs back
		internal void PostDeserialize(MapSet map)
		{
			// Find our sidedefs
			List<Sidedef> sides = new List<Sidedef>(sidedefindices.Length);
			for(int i = 0; i < sidedefindices.Length; i++)
			{
				if(sidedefindices[i] >= 0)
					sides.Add(map.SidedefIndices[sidedefindices[i]]);
				else
					sides.Add(null);
			}
			
			// We don't need this array any longer
			sidedefindices = null;
			
			// Keep readonly array
			sidedefs = Array.AsReadOnly(sides.ToArray());
		}
		
		
		#endregion
		
		#region ================== Tracing

		// This traces sector lines to create a polygon tree
		private static List<EarClipPolygon> DoTrace(Sector s)
		{
			Dictionary<Sidedef, bool> todosides = new Dictionary<Sidedef, bool>(s.Sidedefs.Count);
			Dictionary<Vertex, Vertex> ignores = new Dictionary<Vertex,Vertex>();
			List<EarClipPolygon> root = new List<EarClipPolygon>();

			// Fill the dictionary
			// The bool value is used to indicate lines which has been visited in the trace
			foreach(Sidedef sd in s.Sidedefs) todosides.Add(sd, false);
			
			// First remove all sides that refer to the same sector on both sides of the line
			RemoveDoubleSidedefReferences(todosides, s.Sidedefs);

			// Sidedefs the last trace marked visited, so only those need a reset
			List<Sidedef> visited = new List<Sidedef>();
			bool pruned = false;

			// Fast paths, set up once the sector proves large
			int passes = 0, polygons = 0;
			StartCursor cursor = null;
			List<TreeNode> mirror = null;

			// Continue until all sidedefs have been processed
			while(todosides.Count > 0)
			{
				// Reset all visited indicators
				foreach(Sidedef sd in visited) if(todosides.ContainsKey(sd)) todosides[sd] = false;
				visited.Clear();

				// Find the right-most vertex to start a trace with.
				// This guarantees that we start out with an outer polygon and we just
				// have to check if it is inside a previously found polygon.
				if(cursor == null && UseFast(passes, FastTracePasses)) cursor = new StartCursor(todosides);
				passes++;
				Vertex start = (cursor != null) ? cursor.Next(todosides, ignores) : FindRightMostVertex(todosides, ignores);

				// No more possible start vertex found?
				// Then leave with what we have up till now.
				if(start == null) break;
				
				// Trace to find a polygon
				SidedefsTracePath path = DoTracePath(new SidedefsTracePath(), start, null, s, todosides, visited);

				// If tracing is not possible (sector not closed?)
				// then add the start to the ignore list and try again later
				if(path == null)
				{
					// Ignore vertex as start
					ignores.Add(start, start);

					// The sector has unclosed lines: skip every start that can never close, once
					if(!pruned)
					{
						MarkDeadStarts(todosides, ignores);
						pruned = true;
					}
				}
				else
				{
					// Remove the sides found in the path
					foreach(Sidedef sd in path) todosides.Remove(sd);

					// Vertices of this polygon may now be on no cycle, so the next failure prunes again
					pruned = false;

					// Create the polygon
					EarClipPolygon newpoly = path.MakePolygon();

					// Many polygons: insert through the mirror with bounding boxes
					if(mirror == null && UseFast(polygons, FastTreePolygons)) mirror = BuildMirror(root);
					polygons++;
					if(mirror != null)
					{
						MirrorInsert(mirror, root, newpoly);
						continue;
					}

					// Determine where this polygon goes in our tree
					foreach(EarClipPolygon p in root)
					{
						// Insert if it belongs as a child
						if(p.InsertChild(newpoly))
						{
							// Done
							newpoly = null;
							break;
						}
					}

					// Still not inserted in our tree?
					if(newpoly != null)
					{
						// Then add it at root level as outer polygon
						newpoly.Inner = false;
						root.Add(newpoly);
					}
				}
			}

			// Return result
			return root;
		}

		// One vertex on the trace: its candidate sides and the next one to try
		private struct TraceStep
		{
			public Vertex At;
			public List<Sidedef> Sides;
			public int Next;
		}

		// This traces a path depth-first, with an explicit stack so long loops can't overflow the thread stack
		// Returns the resulting TracePath when the search is complete
		// or returns null when no path found.
		private static SidedefsTracePath DoTracePath(SidedefsTracePath history, Vertex fromhere, Vertex findme, Sector sector, Dictionary<Sidedef, bool> sides, List<Sidedef> visited)
		{
			// Found the vertex we are tracing to?
			if(fromhere == findme) return history;

			// On the first run, findme is null (otherwise the trace would end
			// immeditely when it starts) so set findme here on the first run.
			if(findme == null) findme = fromhere;

			// history holds the sides leading to each step after the first
			int depth = history.Count;
			List<TraceStep> stack = new List<TraceStep>();
			stack.Add(new TraceStep { At = fromhere, Sides = TraceCandidates(history, fromhere, sector, sides) });
			while(stack.Count > 0)
			{
				TraceStep step = stack[stack.Count - 1];

				// All lines from this vertex tried: back up to the previous one
				if(step.Next == step.Sides.Count)
				{
					stack.RemoveAt(stack.Count - 1);
					if(history.Count > depth) history.RemoveAt(history.Count - 1);
					continue;
				}

				// Mark sidedef as visited and move to next vertex
				Sidedef s = step.Sides[step.Next];
				step.Next++;
				stack[stack.Count - 1] = step;
				sides[s] = true;
				visited.Add(s);
				history.Add(s);
				Vertex nextvertex = (s.Line.Start == step.At ? s.Line.End : s.Line.Start);

				// Found the vertex we are tracing to?
				if(nextvertex == findme) return history;
				stack.Add(new TraceStep { At = nextvertex, Sides = TraceCandidates(history, nextvertex, sector, sides) });
			}

			// Nothing found
			return null;
		}

		// The unvisited sides of this sector leaving fromhere, the smallest angle from the previous side first
		private static List<Sidedef> TraceCandidates(SidedefsTracePath history, Vertex fromhere, Sector sector, Dictionary<Sidedef, bool> sides)
		{
			// Make a list of sides referring to the same sector
			List<Sidedef> allsides = new List<Sidedef>(fromhere.Linedefs.Count * 2);
			foreach(Linedef l in fromhere.Linedefs)
			{
				// Should we go along the front or back side?
				// This is very important for clockwise polygon orientation!
				if(l.Start == fromhere)
				{
					// Front side of line connected to sector?
					if((l.Front != null) && (l.Front.Sector == sector))
					{
						// Visit here when not visited yet
						if(sides.ContainsKey(l.Front) && !sides[l.Front]) allsides.Add(l.Front);
					}
				}
				else
				{
					// Back side of line connected to sector?
					if((l.Back != null) && (l.Back.Sector == sector))
					{
						// Visit here when not visited yet
						if(sides.ContainsKey(l.Back) && !sides[l.Back]) allsides.Add(l.Back);
					}
				}
			}

			// Previous line available?
			if(history.Count > 0)
			{
				// This is done to ensure the tracing works along vertices that are shared by
				// more than 2 lines/sides of the same sector. We must continue tracing along
				// the first next smallest delta angle! This sorts the smallest delta angle to
				// the top of the list.
				SidedefAngleSorter sorter = new SidedefAngleSorter(history[history.Count - 1], fromhere);
				allsides.Sort(sorter);
			}

			return allsides;
		}

		// This removes all sidedefs which has a sidedefs on the other side
		// of the same line that refers to the same sector. These are removed
		// because they are useless and make the triangulation inefficient.
		private static void RemoveDoubleSidedefReferences(Dictionary<Sidedef, bool> todosides, ICollection<Sidedef> sides)
		{
			// Go for all sides
			foreach(Sidedef sd in sides)
			{
				// Double sided?
				if(sd.Other != null)
				{
					// Referring to the same sector on both sides?
					if(sd.Sector == sd.Other.Sector)
					{
						// Remove this one
						todosides.Remove(sd);
					}
				}
			}
		}

		// This ignores every vertex on no directed cycle of the remaining sidedefs (front: start to end, back: end to start).
		// A trace only succeeds by returning to its start, so such a vertex can never start a polygon.
		private static void MarkDeadStarts(Dictionary<Sidedef, bool> todosides, Dictionary<Vertex, Vertex> ignores)
		{
			// Number the vertices and collect the directed edges
			Dictionary<Vertex, int> ids = new Dictionary<Vertex, int>();
			List<Vertex> verts = new List<Vertex>();
			int[] tails = new int[todosides.Count];
			int[] heads = new int[todosides.Count];
			int e = 0;
			foreach(Sidedef sd in todosides.Keys)
			{
				Vertex from = sd.IsFront ? sd.Line.Start : sd.Line.End;
				Vertex to = sd.IsFront ? sd.Line.End : sd.Line.Start;
				int a, b;
				if(!ids.TryGetValue(from, out a)) { a = verts.Count; ids.Add(from, a); verts.Add(from); }
				if(!ids.TryGetValue(to, out b)) { b = verts.Count; ids.Add(to, b); verts.Add(to); }
				tails[e] = a;
				heads[e] = b;
				e++;
			}

			// Adjacency in compressed rows: the edges of vertex v are adj[first[v]] to adj[first[v + 1] - 1]
			int n = verts.Count;
			int[] first = new int[n + 1];
			for(int i = 0; i < e; i++) first[tails[i] + 1]++;
			for(int i = 0; i < n; i++) first[i + 1] += first[i];
			int[] adj = new int[e];
			int[] fill = new int[n];
			for(int i = 0; i < e; i++) adj[first[tails[i]] + fill[tails[i]]++] = heads[i];

			// Tarjan's strongly connected components, iterative so long chains can't overflow the stack
			int[] index = new int[n];
			int[] low = new int[n];
			int[] comp = new int[n];
			int[] next = new int[n];
			bool[] onstack = new bool[n];
			int[] sccstack = new int[n];
			int[] callstack = new int[n];
			int counter = 0, sccsize = 0, comps = 0;
			for(int i = 0; i < n; i++) index[i] = -1;
			for(int root = 0; root < n; root++)
			{
				if(index[root] != -1) continue;
				int depth = 0;
				index[root] = low[root] = counter++;
				next[root] = first[root];
				sccstack[sccsize++] = root;
				onstack[root] = true;
				callstack[depth++] = root;
				while(depth > 0)
				{
					int v = callstack[depth - 1];
					if(next[v] < first[v + 1])
					{
						int w = adj[next[v]++];
						if(index[w] == -1)
						{
							index[w] = low[w] = counter++;
							next[w] = first[w];
							sccstack[sccsize++] = w;
							onstack[w] = true;
							callstack[depth++] = w;
						}
						else if(onstack[w] && index[w] < low[v])
						{
							low[v] = index[w];
						}
					}
					else
					{
						depth--;
						if(low[v] == index[v])
						{
							int w;
							do
							{
								w = sccstack[--sccsize];
								onstack[w] = false;
								comp[w] = comps;
							}
							while(w != v);
							comps++;
						}
						if(depth > 0)
						{
							int p = callstack[depth - 1];
							if(low[v] < low[p]) low[p] = low[v];
						}
					}
				}
			}

			// A vertex is on a cycle when one of its edges stays inside its component (self-loops too)
			bool[] live = new bool[n];
			for(int i = 0; i < e; i++) if(comp[tails[i]] == comp[heads[i]]) live[tails[i]] = true;
			for(int i = 0; i < n; i++) if(!live[i]) ignores[verts[i]] = verts[i];
		}

		// This finds the right-most vertex to start tracing with
		private static Vertex FindRightMostVertex(Dictionary<Sidedef, bool> sides, Dictionary<Vertex, Vertex> ignores)
		{
			Vertex found = null;
			
			// Go for all sides to find the right-most side
			foreach(Sidedef sd in sides.Keys)
			{
				// First found?
				if((found == null) && !ignores.ContainsKey(sd.Line.Start)) found = sd.Line.Start;
				if((found == null) && !ignores.ContainsKey(sd.Line.End)) found = sd.Line.End;
				
				// Compare?
				if(found != null)
				{
					// Check if more to the right than the previous found
					if((sd.Line.Start.Position.x > found.Position.x) && !ignores.ContainsKey(sd.Line.Start)) found = sd.Line.Start;
					if((sd.Line.End.Position.x > found.Position.x) && !ignores.ContainsKey(sd.Line.End)) found = sd.Line.End;
				}
			}
			
			// Return result
			return found;
		}

		// FindRightMostVertex as a cursor over the endpoints sorted once: x descending, then the order FindRightMostVertex visits them.
		// Sidedefs only leave and ignores only grow, so an endpoint skipped once stays invalid.
		private sealed class StartCursor
		{
			private readonly Sidedef[] sides;
			private readonly Vertex[] ends;
			private readonly int[] order;
			private int pos;

			public StartCursor(Dictionary<Sidedef, bool> todosides)
			{
				sides = new Sidedef[todosides.Count];
				ends = new Vertex[todosides.Count * 2];
				double[] xs = new double[ends.Length];
				order = new int[ends.Length];
				int k = 0;
				foreach(Sidedef sd in todosides.Keys)
				{
					sides[k] = sd;
					ends[2 * k] = sd.Line.Start;
					ends[2 * k + 1] = sd.Line.End;
					k++;
				}
				for(int i = 0; i < ends.Length; i++) { xs[i] = ends[i].Position.x; order[i] = i; }
				Array.Sort(order, (a, b) => (xs[a] > xs[b]) ? -1 : (xs[a] < xs[b]) ? 1 : a.CompareTo(b));
			}

			public Vertex Next(Dictionary<Sidedef, bool> todosides, Dictionary<Vertex, Vertex> ignores)
			{
				for(; pos < order.Length; pos++)
				{
					int o = order[pos];
					if(todosides.ContainsKey(sides[o >> 1]) && !ignores.ContainsKey(ends[o])) return ends[o];
				}
				return null;
			}
		}

		// Polygon tree node with its own bounding box and one around its whole subtree
		private sealed class TreeNode
		{
			public readonly EarClipPolygon Poly;
			public readonly List<TreeNode> Children = new List<TreeNode>();
			public double MinX = double.MaxValue, MinY = double.MaxValue, MaxX = double.MinValue, MaxY = double.MinValue;
			public double SubMinX, SubMinY, SubMaxX, SubMaxY;

			public TreeNode(EarClipPolygon p)
			{
				Poly = p;
				foreach(EarClipVertex v in p)
				{
					if(v.Position.x < MinX) MinX = v.Position.x;
					if(v.Position.x > MaxX) MaxX = v.Position.x;
					if(v.Position.y < MinY) MinY = v.Position.y;
					if(v.Position.y > MaxY) MaxY = v.Position.y;
				}
				SubMinX = MinX; SubMinY = MinY; SubMaxX = MaxX; SubMaxY = MaxY;
			}

			public void Widen(TreeNode n)
			{
				if(n.SubMinX < SubMinX) SubMinX = n.SubMinX;
				if(n.SubMinY < SubMinY) SubMinY = n.SubMinY;
				if(n.SubMaxX > SubMaxX) SubMaxX = n.SubMaxX;
				if(n.SubMaxY > SubMaxY) SubMaxY = n.SubMaxY;
			}
		}

		private static List<TreeNode> BuildMirror(List<EarClipPolygon> polys)
		{
			List<TreeNode> nodes = new List<TreeNode>(polys.Count);
			foreach(EarClipPolygon p in polys)
			{
				TreeNode n = new TreeNode(p);
				n.Children.AddRange(BuildMirror(p.Children));
				foreach(TreeNode c in n.Children) n.Widen(c);
				nodes.Add(n);
			}
			return nodes;
		}

		// The root loop and fallback of DoTrace, through the mirror
		private static void MirrorInsert(List<TreeNode> mirror, List<EarClipPolygon> root, EarClipPolygon newpoly)
		{
			TreeNode added = new TreeNode(newpoly);
			if(newpoly.Count > 0)
			{
				Vector2D pt = newpoly.First.Value.Position;
				foreach(TreeNode n in mirror) if(MirrorInsertChild(n, newpoly, pt, added)) return;
			}
			newpoly.Inner = false;
			root.Add(newpoly);
			mirror.Add(added);
		}

		// EarClipPolygon.InsertChild: a point outside a polygon's box is never inside it, and Intersect's check of the children
		// can't fail here, as each child already refused p only after its own Intersect was false
		private static bool MirrorInsertChild(TreeNode node, EarClipPolygon p, Vector2D pt, TreeNode added)
		{
			if(pt.x < node.SubMinX || pt.x > node.SubMaxX || pt.y < node.SubMinY || pt.y > node.SubMaxY) return false;
			foreach(TreeNode child in node.Children)
			{
				if(MirrorInsertChild(child, p, pt, added))
				{
					node.Widen(added);
					return true;
				}
			}
			if(pt.x < node.MinX || pt.x > node.MaxX || pt.y < node.MinY || pt.y > node.MaxY) return false;
			if(!CrossesOddEdges(node.Poly, pt)) return false;
			p.Inner = !node.Poly.Inner;
			node.Poly.Children.Add(p);
			node.Children.Add(added);
			node.Widen(added);
			return true;
		}

		// EarClipPolygon.Intersect's edge count, without the children
		private static bool CrossesOddEdges(EarClipPolygon poly, Vector2D p)
		{
			Vector2D v1 = poly.Last.Value.Position;
			LinkedListNode<EarClipVertex> n = poly.First;
			uint c = 0;
			Vector2D v2;
			while(n != null)
			{
				v2 = n.Value.Position;
				if(v1.y != v2.y
				  && p.y >  (v1.y < v2.y ? v1.y : v2.y)
				  && p.y <= (v1.y > v2.y ? v1.y : v2.y)
				  && (p.x < (v1.x < v2.x ? v1.x : v2.x) || (p.x <= (v1.x > v2.x ? v1.x : v2.x)
						&& (v1.x == v2.x || p.x <= ((p.y - v1.y) * (v2.x - v1.x) / (v2.y - v1.y) + v1.x)))))
					c++;
				v1 = v2;
				n = n.Next;
			}
			return c % 2 != 0;
		}

		#endregion

		#region ================== Cutting

		// This cuts into outer polygons to solve inner polygons and make the polygon tree flat
		private void DoCutting(List<EarClipPolygon> polys)
		{
			Queue<EarClipPolygon> todo = new Queue<EarClipPolygon>(polys);
			
			// Begin processing outer polygons
			while(todo.Count > 0)
			{
				// Get outer polygon to process
				EarClipPolygon p = todo.Dequeue();

				// Any inner polygons to work with?
				if(p.Children.Count > 0)
				{
					// Go for all the children
					foreach(EarClipPolygon c in p.Children)
					{
						// The children of the children are outer polygons again,
						// so move them to the root and add for processing
						polys.AddRange(c.Children);
						foreach(EarClipPolygon sc in c.Children) todo.Enqueue(sc);

						// Remove from inner polygon
						c.Children.Clear();
					}

					// Now do some cutting on this polygon to merge the inner polygons
					if(UseFast(p.Children.Count, FastCutHoles)) MergeInnerPolysFast(p); else MergeInnerPolys(p);
				}
			}
		}

		// This takes an outer polygon and a set of inner polygons to start cutting on
		private static void MergeInnerPolys(EarClipPolygon p)
		{
			LinkedList<EarClipPolygon> todo = new LinkedList<EarClipPolygon>(p.Children);

			// Continue until no more inner polygons to process
			while(todo.Count > 0)
			{
				// Find the inner polygon with the highest x vertex
				LinkedListNode<EarClipPolygon> found = null;
				LinkedListNode<EarClipVertex> foundstart = null;
				LinkedListNode<EarClipPolygon> ip = todo.First;
				while(ip != null)
				{
					LinkedListNode<EarClipVertex> start = FindRightMostVertex(ip.Value);
					if((foundstart == null) || (start.Value.Position.x > foundstart.Value.Position.x))
					{
						// Found a better start
						found = ip;
						foundstart = start;
					}
					
					// Next!
					ip = ip.Next;
				}
				
				// Remove from todo list
				todo.Remove(found);

				// Get cut start and end
				SplitOuterWithInner(foundstart, p);
			}
			
			// Remove the children, they should be merged in the polygon by now
			p.Children.Clear();
		}

		// This finds the right-most vertex in an inner polygon to use for cut startpoint.
		private static LinkedListNode<EarClipVertex> FindRightMostVertex(EarClipPolygon p)
		{
			LinkedListNode<EarClipVertex> found = p.First;
			LinkedListNode<EarClipVertex> v = found.Next;
			
			// Go for all vertices to find the on with the biggest x value
			while(v != null)
			{
				if(v.Value.Position.x > found.Value.Position.x) found = v;
				v = v.Next;
			}

			// Return result
			return found;
		}
		
		// This finds the cut coordinates and splits the other poly with inner vertices
		private static void SplitOuterWithInner(LinkedListNode<EarClipVertex> start, EarClipPolygon p)
		{
			LinkedListNode<EarClipVertex> insertbefore = null;
			double foundu = double.MaxValue;
			Vector2D foundpos = new Vector2D();

			// Create a line from start that goes beyond the right most vertex of p
			LinkedListNode<EarClipVertex> pr = FindRightMostVertex(p);
			double startx = start.Value.Position.x;
			double endx = pr.Value.Position.x + 10.0f;
			Line2D starttoright = new Line2D(start.Value.Position, new Vector2D(endx, start.Value.Position.y));

			// Calculate a small bonus (0.1 mappixel)
			double bonus = starttoright.GetNearestOnLine(new Vector2D(start.Value.Position.x + 0.1f, start.Value.Position.y));
			
			// Go for all lines in the outer polygon
			LinkedListNode<EarClipVertex> v1 = p.Last;
			LinkedListNode<EarClipVertex> v2 = p.First;
			while(v2 != null)
			{
				// Check if the line goes between startx and endx
				if((v1.Value.Position.x > startx || v2.Value.Position.x > startx) &&
				   (v1.Value.Position.x < endx || v2.Value.Position.x < endx))
				{
					// Find intersection
					Line2D pl = new Line2D(v1.Value.Position, v2.Value.Position);
					double u, ul;
					pl.GetIntersection(starttoright, out u, out ul);
					if(double.IsNaN(u))
					{
						// We have found a line that is perfectly horizontal
						// (parallel to the cut scan line) Check if the line
						// is overlapping the cut scan line.
						if(v1.Value.Position.y == start.Value.Position.y)
						{
							// This is an exceptional situation which causes a bit of a problem, because
							// this could be a previously made cut, which overlaps another line from the
							// same cut and we have to determine which of the two we will join with. If we
							// pick the wrong one, the polygon is no longer valid and triangulation will fail.
							
							// Calculate distance of each vertex in units
							u = starttoright.GetNearestOnLine(v1.Value.Position);
							ul = starttoright.GetNearestOnLine(v2.Value.Position);
							
							// Rule out vertices before the scan line
							if(u < 0.0f) u = double.MaxValue;
							if(ul < 0.0f) ul = double.MaxValue;

							double insert_u = Math.Min(u, ul);
							Vector2D inserpos = starttoright.GetCoordinatesAt(insert_u);
							
							// Check in which direction the line goes.
							if(v1.Value.Position.x > v2.Value.Position.x)
							{
								// The line goes from right to left (towards our start point)
								// so we must always insert our cut after this line.
								
								// If the next line goes up, we consider this a better candidate than
								// a horizontal line that goes from left to right (the other cut line)
								// so we give it a small bonus.
								LinkedListNode<EarClipVertex> v3 = v2.Next ?? v2.List.First;
								if(v3.Value.Position.y < v2.Value.Position.y)
									insert_u -= bonus;
								
								// Remember this when it is a closer match
								if(insert_u <= foundu)
								{
									insertbefore = v2.Next ?? v2.List.First;
									foundu = insert_u;
									foundpos = inserpos;
								}
							}
							else
							{
								// The line goes from left to right (away from our start point)
								// so we must always insert our cut before this line.
								
								// If the previous line goes down, we consider this a better candidate than
								// a horizontal line that goes from right to left (the other cut line)
								// so we give it a small bonus.
								LinkedListNode<EarClipVertex> v3 = v1.Previous ?? v1.List.Last;
								if(v3.Value.Position.y > v1.Value.Position.y)
									insert_u -= bonus;
								
								// Remember this when it is a closer match
								if(insert_u <= foundu)
								{
									insertbefore = v2;
									foundu = insert_u;
									foundpos = inserpos;
								}
							}
						}
					}
					// Found a closer match?
					else if((ul >= 0.0f) && (ul <= 1.0f) && (u > 0.0f) && (u <= foundu))
					{
						// Found a closer intersection
						insertbefore = v2;
						foundu = u;
						foundpos = starttoright.GetCoordinatesAt(u);
					}
				}
				
				// Next
				v1 = v2;
				v2 = v2.Next;
			}
			
			// Found anything?
			if(insertbefore != null)
			{
				Sidedef sd = (insertbefore.Previous == null) ? insertbefore.List.Last.Value.Sidedef : insertbefore.Previous.Value.Sidedef;
				
				// Find the position where we have to split the outer polygon
				EarClipVertex split = new EarClipVertex(foundpos, null);
				
				// Insert manual split vertices
				p.AddBefore(insertbefore, new EarClipVertex(split, sd));
				
				// Start inserting from the start (do I make sense this time?)
				v1 = start;
				do
				{
					// Insert inner polygon vertex
					p.AddBefore(insertbefore, new EarClipVertex(v1.Value));
					v1 = (v1.Next ?? v1.List.First);
				} while(v1 != start);
				
				// Insert manual split vertices
				p.AddBefore(insertbefore, new EarClipVertex(start.Value, sd));
				if(split.Position != insertbefore.Value.Position)
					p.AddBefore(insertbefore, new EarClipVertex(split, sd));
			}
		}

		// MergeInnerPolys for many holes: holes aren't changed by cutting, so their order and start vertices are known up front
		private static void MergeInnerPolysFast(EarClipPolygon p)
		{
			int count = p.Children.Count;
			LinkedListNode<EarClipVertex>[] starts = new LinkedListNode<EarClipVertex>[count];
			double[] xs = new double[count];
			int[] order = new int[count];
			for(int i = 0; i < count; i++)
			{
				starts[i] = FindRightMostVertex(p.Children[i]);
				xs[i] = starts[i].Value.Position.x;
				order[i] = i;
			}
			Array.Sort(order, (a, b) => (xs[a] > xs[b]) ? -1 : (xs[a] < xs[b]) ? 1 : a.CompareTo(b));

			CutRuns runs = CutRuns.Create(p);
			foreach(int i in order)
			{
				if(runs != null) runs.Split(starts[i]); else SplitOuterWithInner(starts[i], p);
			}
			p.Children.Clear();
		}

		// A run of consecutive outer nodes with bounds over every edge ending in one of them
		private sealed class CutRun
		{
			public LinkedListNode<EarClipVertex> First;
			public int Count;
			public double MinY, MaxY, MaxX;
			public LinkedListNode<CutRun> Node;
		}

		// SplitOuterWithInner over the outer polygon kept in runs, skipping runs that no edge of can become the cut:
		// right of start is needed for any hit, and a horizontal ray can't reach an edge whose ends are all more than
		// tol above it, or all below (its line parameter rounds to more than 1 or to less than 0)
		private sealed class CutRuns
		{
			private const int RUNLENGTH = 32;
			private const double LARGEST = 1152921504606846976.0; // 2^60
			private const double TOLSCALE = 1.0 / 4294967296.0; // 2^-32

			private readonly EarClipPolygon outer;
			private readonly LinkedList<CutRun> runs = new LinkedList<CutRun>();
			private readonly Dictionary<LinkedListNode<EarClipVertex>, CutRun> runof = new Dictionary<LinkedListNode<EarClipVertex>, CutRun>();
			private double maxx = double.MinValue;
			private double maxabsy;

			private CutRuns(EarClipPolygon outer) { this.outer = outer; }

			// Null when a coordinate is beyond map scale, where the skip's rounding argument doesn't hold
			public static CutRuns Create(EarClipPolygon outer)
			{
				CutRuns r = new CutRuns(outer);
				double largest = 0;
				foreach(EarClipVertex v in outer) largest = Math.Max(largest, Math.Max(Math.Abs(v.Position.x), Math.Abs(v.Position.y)));
				foreach(EarClipPolygon c in outer.Children)
					foreach(EarClipVertex v in c) largest = Math.Max(largest, Math.Max(Math.Abs(v.Position.x), Math.Abs(v.Position.y)));
				if(!(largest < LARGEST)) return null;
				r.maxabsy = largest;
				r.AddRuns(outer.First, null, null);
				return r;
			}

			// Splits nodes from first up to (not including) stop into new runs placed before the given run (null: at the end)
			private void AddRuns(LinkedListNode<EarClipVertex> first, LinkedListNode<EarClipVertex> stop, LinkedListNode<CutRun> before)
			{
				LinkedListNode<EarClipVertex> n = first;
				while(n != stop)
				{
					CutRun run = new CutRun { First = n };
					while(n != stop && run.Count < RUNLENGTH)
					{
						runof[n] = run;
						Vector2D pos = n.Value.Position;
						if(pos.x > maxx) maxx = pos.x;
						if(Math.Abs(pos.y) > maxabsy) maxabsy = Math.Abs(pos.y);
						run.Count++;
						n = n.Next;
					}
					run.Node = (before != null) ? runs.AddBefore(before, run) : runs.AddLast(run);
					SetBounds(run);
				}
			}

			private static void SetBounds(CutRun run)
			{
				LinkedListNode<EarClipVertex> n = run.First;
				Vector2D prev = (n.Previous ?? n.List.Last).Value.Position;
				run.MinY = run.MaxY = prev.y;
				run.MaxX = prev.x;
				for(int i = 0; i < run.Count; i++)
				{
					Vector2D pos = n.Value.Position;
					if(pos.y < run.MinY) run.MinY = pos.y;
					if(pos.y > run.MaxY) run.MaxY = pos.y;
					if(pos.x > run.MaxX) run.MaxX = pos.x;
					n = n.Next;
				}
			}

			public void Split(LinkedListNode<EarClipVertex> start)
			{
				EarClipPolygon p = outer;
				LinkedListNode<EarClipVertex> insertbefore = null;
				double foundu = double.MaxValue;
				Vector2D foundpos = new Vector2D();

				// The ray as SplitOuterWithInner makes it; maxx is its right-most vertex's x
				double startx = start.Value.Position.x;
				double endx = maxx + 10.0f;
				Line2D starttoright = new Line2D(start.Value.Position, new Vector2D(endx, start.Value.Position.y));
				double bonus = starttoright.GetNearestOnLine(new Vector2D(start.Value.Position.x + 0.1f, start.Value.Position.y));

				// The y skip needs a ray of at least unit length, so no product in the line parameter underflows
				double y3 = start.Value.Position.y;
				double tol = (maxabsy + 1.0) * TOLSCALE;
				bool yskip = (endx - startx) >= 1.0;
				double above = y3 + tol, below = y3 - tol;

				// Same edges in the same order as the full scan, minus skipped runs
				for(LinkedListNode<CutRun> rn = runs.First; rn != null; rn = rn.Next)
				{
					CutRun run = rn.Value;
					if(run.MaxX <= startx) continue;
					if(yskip && (run.MinY > above || run.MaxY < below)) continue;
					LinkedListNode<EarClipVertex> v2 = run.First;
					LinkedListNode<EarClipVertex> v1 = v2.Previous ?? v2.List.Last;
					for(int i = 0; i < run.Count; i++)
					{
						CutEdge(v1, v2, start, starttoright, startx, endx, bonus, ref insertbefore, ref foundu, ref foundpos);
						v1 = v2;
						v2 = v2.Next;
					}
				}

				// Found anything?
				if(insertbefore != null)
				{
					// Where insertbefore sits in its run, before new nodes come between
					LinkedListNode<EarClipVertex> before = insertbefore.Previous;
					CutRun run = runof[insertbefore];
					int k = 0;
					for(LinkedListNode<EarClipVertex> n = run.First; n != insertbefore; n = n.Next) k++;

					Sidedef sd = (insertbefore.Previous == null) ? insertbefore.List.Last.Value.Sidedef : insertbefore.Previous.Value.Sidedef;

					// Find the position where we have to split the outer polygon
					EarClipVertex split = new EarClipVertex(foundpos, null);

					// Insert manual split vertices
					p.AddBefore(insertbefore, new EarClipVertex(split, sd));

					// Start inserting from the start (do I make sense this time?)
					LinkedListNode<EarClipVertex> v1 = start;
					do
					{
						// Insert inner polygon vertex
						p.AddBefore(insertbefore, new EarClipVertex(v1.Value));
						v1 = (v1.Next ?? v1.List.First);
					} while(v1 != start);

					// Insert manual split vertices
					p.AddBefore(insertbefore, new EarClipVertex(start.Value, sd));
					if(split.Position != insertbefore.Value.Position)
						p.AddBefore(insertbefore, new EarClipVertex(split, sd));

					// The new nodes become runs before insertbefore, whose run is split there or gets a new predecessor
					if(k > 0)
					{
						CutRun tail = new CutRun { First = insertbefore, Count = run.Count - k };
						run.Count = k;
						tail.Node = runs.AddAfter(run.Node, tail);
						LinkedListNode<EarClipVertex> t = insertbefore;
						for(int i = 0; i < tail.Count; i++) { runof[t] = tail; t = t.Next; }
						SetBounds(run);
						run = tail;
					}
					SetBounds(run);
					AddRuns((before != null) ? before.Next : p.First, insertbefore, run.Node);
				}
			}
		}

		// One edge of SplitOuterWithInner's scan, unchanged
		private static void CutEdge(LinkedListNode<EarClipVertex> v1, LinkedListNode<EarClipVertex> v2, LinkedListNode<EarClipVertex> start, Line2D starttoright,
			double startx, double endx, double bonus, ref LinkedListNode<EarClipVertex> insertbefore, ref double foundu, ref Vector2D foundpos)
		{
			// Check if the line goes between startx and endx
			if((v1.Value.Position.x > startx || v2.Value.Position.x > startx) &&
			   (v1.Value.Position.x < endx || v2.Value.Position.x < endx))
			{
				// Find intersection
				Line2D pl = new Line2D(v1.Value.Position, v2.Value.Position);
				double u, ul;
				pl.GetIntersection(starttoright, out u, out ul);
				if(double.IsNaN(u))
				{
					// We have found a line that is perfectly horizontal
					// (parallel to the cut scan line) Check if the line
					// is overlapping the cut scan line.
					if(v1.Value.Position.y == start.Value.Position.y)
					{
						// Calculate distance of each vertex in units
						u = starttoright.GetNearestOnLine(v1.Value.Position);
						ul = starttoright.GetNearestOnLine(v2.Value.Position);

						// Rule out vertices before the scan line
						if(u < 0.0f) u = double.MaxValue;
						if(ul < 0.0f) ul = double.MaxValue;

						double insert_u = Math.Min(u, ul);
						Vector2D inserpos = starttoright.GetCoordinatesAt(insert_u);

						// Check in which direction the line goes.
						if(v1.Value.Position.x > v2.Value.Position.x)
						{
							// The line goes from right to left (towards our start point)
							// so we must always insert our cut after this line.
							LinkedListNode<EarClipVertex> v3 = v2.Next ?? v2.List.First;
							if(v3.Value.Position.y < v2.Value.Position.y)
								insert_u -= bonus;

							// Remember this when it is a closer match
							if(insert_u <= foundu)
							{
								insertbefore = v2.Next ?? v2.List.First;
								foundu = insert_u;
								foundpos = inserpos;
							}
						}
						else
						{
							// The line goes from left to right (away from our start point)
							// so we must always insert our cut before this line.
							LinkedListNode<EarClipVertex> v3 = v1.Previous ?? v1.List.Last;
							if(v3.Value.Position.y > v1.Value.Position.y)
								insert_u -= bonus;

							// Remember this when it is a closer match
							if(insert_u <= foundu)
							{
								insertbefore = v2;
								foundu = insert_u;
								foundpos = inserpos;
							}
						}
					}
				}
				// Found a closer match?
				else if((ul >= 0.0f) && (ul <= 1.0f) && (u > 0.0f) && (u <= foundu))
				{
					// Found a closer intersection
					insertbefore = v2;
					foundu = u;
					foundpos = starttoright.GetCoordinatesAt(u);
				}
			}
		}

		#endregion

		#region ================== Ear Clipping

		// This clips a polygon and returns the triangles
		// The polygon may not have any holes or islands
		// See: http://www.geometrictools.com/Documentation/TriangulationByEarClipping.pdf
		private int DoEarClip(EarClipPolygon poly, List<Vector2D> verticeslist, List<Sidedef> sidedefslist)
		{
			LinkedList<EarClipVertex> verts = new LinkedList<EarClipVertex>();
			List<EarClipVertex> convexes = new List<EarClipVertex>(poly.Count);
			LinkedList<EarClipVertex> reflexes = new LinkedList<EarClipVertex>();
			LinkedList<EarClipVertex> eartips = new LinkedList<EarClipVertex>();
			LinkedListNode<EarClipVertex> n2;
			EarClipVertex[] t;
			int countvertices = 0;

			// Go for all vertices to fill list
			foreach(EarClipVertex vec in poly)
				vec.SetVertsLink(verts.AddLast(vec));

			// Remove any zero-length lines, these will give problems
			LinkedListNode<EarClipVertex> n1 = verts.First;
			do
			{
				// Continue until adjacent zero-length lines are removed
				n2 = n1.Next ?? verts.First;
				Vector2D d = n1.Value.Position - n2.Value.Position;
				while((Math.Abs(d.x) < 0.00001f) && (Math.Abs(d.y) < 0.00001f))
				{
					n2.Value.Remove();
					n2 = n1.Next ?? verts.First;
					if(n2 != null) d = n1.Value.Position - n2.Value.Position; else break;
				}

				// Next!
				n1 = n2;
			}
			while(n1 != verts.First);
			
			// Optimization: Vertices which have lines with the
			// same angle are useless. Remove them!
			n1 = verts.First;
			while(n1 != null)
			{
				// Get the next vertex
				n2 = n1.Next;
				
				// Get triangle for v
				t = GetTriangle(n1.Value);
				
				// Check if both lines have the same angle
				Line2D a = new Line2D(t[0].Position, t[1].Position);
				Line2D b = new Line2D(t[1].Position, t[2].Position);
				if(Math.Abs(Angle2D.Difference(a.GetAngle(), b.GetAngle())) < 0.00001f)
				{
					// Same angles, remove vertex
					n1.Value.Remove();
				}
				
				// Next!
				n1 = n2;
			}

			// Go for all vertices to determine reflex or convex
			foreach(EarClipVertex vv in verts)
			{
				// Add to reflex or convex list
				if(IsReflex(GetTriangle(vv))) vv.AddReflex(reflexes); else convexes.Add(vv);
			}

			// Many reflex vertices: the same clipping, with a grid to find the ones near an ear
			if(UseFast(reflexes.Count, FastReflexes)) return ClipWithGrid(verts, convexes, reflexes, verticeslist, sidedefslist);

			// Go for all convex vertices to see if they are ear tips
			foreach(EarClipVertex cv in convexes)
			{
				// Add when this is a valid ear
				t = GetTriangle(cv);
				if(CheckValidEar(t, reflexes)) cv.AddEarTip(eartips);
			}

			#if DEBUG
			if(OnShowPolygon != null) OnShowPolygon(verts);
			#endif
			
			// Process ears until done
			while((eartips.Count > 0) && (verts.Count > 2))
			{
				// Get next ear
				EarClipVertex v = eartips.First.Value;
				t = GetTriangle(v);

				// Only save this triangle when it has an area
				if(TriangleHasArea(t))
				{
					// Add ear as triangle
					AddTriangleToList(t, verticeslist, sidedefslist, (verts.Count == 3));
					countvertices += 3;
				}
				
				// Remove this ear from all lists
				v.Remove();
				EarClipVertex v1 = t[0];
				EarClipVertex v2 = t[2];

				#if DEBUG
				if(TriangleHasArea(t))
				{
					if(OnShowEarClip != null) OnShowEarClip(t, verts);
				}
				#endif
				
				// Test first neighbour
				EarClipVertex[] t1 = GetTriangle(v1);
				//bool t1a = true;	//TriangleHasArea(t1);
				if(/*t1a && */IsReflex(t1))
				{
					// List as reflex if not listed yet
					if(!v1.IsReflex) v1.AddReflex(reflexes);
					v1.RemoveEarTip();
				}
				else
				{
					// Remove from reflexes
					v1.RemoveReflex();
				}
				
				// Test second neighbour
				EarClipVertex[] t2 = GetTriangle(v2);
				//bool t2a = true;	//TriangleHasArea(t2);
				if(/*t2a && */IsReflex(t2))
				{
					// List as reflex if not listed yet
					if(!v2.IsReflex) v2.AddReflex(reflexes);
					v2.RemoveEarTip();
				}
				else
				{
					// Remove from reflexes
					v2.RemoveReflex();
				}
				
				// Check if any neightbour have become a valid or invalid ear
				if(!v1.IsReflex && (/*!t1a || */CheckValidEar(t1, reflexes))) v1.AddEarTip(eartips); else v1.RemoveEarTip();
				if(!v2.IsReflex && (/*!t2a || */CheckValidEar(t2, reflexes))) v2.AddEarTip(eartips); else v2.RemoveEarTip();
			}

			#if DEBUG
			if(OnShowRemaining != null) OnShowRemaining(verts);
			#endif
			
			// Dispose remaining vertices
			foreach(EarClipVertex ecv in verts) ecv.Dispose();

			// Return the number of vertices in the result
			return countvertices;
		}

		// This checks if a given ear is a valid (no intersections from reflex vertices)
		private static bool CheckValidEar(EarClipVertex[] t, LinkedList<EarClipVertex> reflexes)
		{
			//mxd
			Vector2D pos0 = t[0].Position;
			Vector2D pos1 = t[1].Position;
			Vector2D pos2 = t[2].Position;
			Vector2D vpos;
			LinkedListNode<EarClipVertex> p;
			
			// Go for all reflex vertices
			foreach(EarClipVertex rv in reflexes)
			{
				// Not one of the triangle corners?
				if((rv.Position != pos0) && (rv.Position != pos1) && (rv.Position != pos2))
				{
					// Return false on intersection

					// This checks if a point is inside a triangle
					// When the point is on an edge of the triangle, it depends on the lines
					// adjacent to the point if it is considered inside or not
					// NOTE: vertices in t must be in clockwise order!

					// If the triangle has no area, there can never be a point inside
					if(TriangleHasArea(t))
					{
						//mxd
						pos0 = t[0].Position;
						pos1 = t[1].Position;
						pos2 = t[2].Position;
						p = rv.MainListNode;
						vpos = p.Value.Position;

						//mxd. Check bounds first...
						if( vpos.x < Math.Min(pos0.x, Math.Min(pos1.x, pos2.x)) ||
							vpos.x > Math.Max(pos0.x, Math.Max(pos1.x, pos2.x)) ||
							vpos.y < Math.Min(pos0.y, Math.Min(pos1.y, pos2.y)) ||
							vpos.y > Math.Max(pos0.y, Math.Max(pos1.y, pos2.y))) continue;

						double lineside01 = Line2D.GetSideOfLine(pos0, pos1, vpos);
						double lineside12 = Line2D.GetSideOfLine(pos1, pos2, vpos);
						double lineside20 = Line2D.GetSideOfLine(pos2, pos0, vpos);
						double u_on_line = 0.5f;

						// If point p is on the line of an edge, find out where on the edge segment p is.
						if(lineside01 == 0.0f)
							u_on_line = Line2D.GetNearestOnLine(pos0, pos1, vpos);
						else if(lineside12 == 0.0f)
							u_on_line = Line2D.GetNearestOnLine(pos1, pos2, vpos);
						else if(lineside20 == 0.0f)
							u_on_line = Line2D.GetNearestOnLine(pos2, pos0, vpos);

						// If any of the lineside results are 0 then that means the point p lies on that edge and we
						// need to test if the lines adjacent to the point p are in the triangle or not.
						// If the lines are intersecting the triangle, we also consider the point inside.
						if(lineside01 == 0.0f || lineside12 == 0.0f || lineside20 == 0.0f)
						{
							// When the point p is outside the edge segment, then it is not inside the triangle
							if(u_on_line < 0.0f || u_on_line > 1.0f) continue;

							// Point p is on an edge segment. We'll have to decide by it's lines if we call it inside or outside the triangle.
							LinkedListNode<EarClipVertex> p1 = p.Previous ?? p.List.Last;
							if(LineInsideTriangle(t, vpos, p1.Value.Position)) return false;

							LinkedListNode<EarClipVertex> p2 = p.Next ?? p.List.First;
							if(LineInsideTriangle(t, vpos, p2.Value.Position)) return false;

							continue;
						}

						if(lineside01 < 0.0f && lineside12 < 0.0f && lineside20 < 0.0f) return false;
					}
				}
			}

			// Valid ear!
			return true;
		}

		// DoEarClip's clipping loop with ReflexGrid.ValidEar for CheckValidEar; ear order and triangles unchanged
		private int ClipWithGrid(LinkedList<EarClipVertex> verts, List<EarClipVertex> convexes, LinkedList<EarClipVertex> reflexes,
			List<Vector2D> verticeslist, List<Sidedef> sidedefslist)
		{
			LinkedList<EarClipVertex> eartips = new LinkedList<EarClipVertex>();
			ReflexGrid grid = new ReflexGrid(verts, reflexes);
			EarClipVertex[] t;
			int countvertices = 0;

			// Go for all convex vertices to see if they are ear tips
			foreach(EarClipVertex cv in convexes)
			{
				// Add when this is a valid ear
				t = GetTriangle(cv);
				if(grid.ValidEar(t)) cv.AddEarTip(eartips);
			}

			#if DEBUG
			if(OnShowPolygon != null) OnShowPolygon(verts);
			#endif

			// Process ears until done
			while((eartips.Count > 0) && (verts.Count > 2))
			{
				// Get next ear
				EarClipVertex v = eartips.First.Value;
				t = GetTriangle(v);

				// Only save this triangle when it has an area
				if(TriangleHasArea(t))
				{
					// Add ear as triangle
					AddTriangleToList(t, verticeslist, sidedefslist, (verts.Count == 3));
					countvertices += 3;
				}

				// Remove this ear from all lists
				v.Remove();
				EarClipVertex v1 = t[0];
				EarClipVertex v2 = t[2];

				#if DEBUG
				if(TriangleHasArea(t))
				{
					if(OnShowEarClip != null) OnShowEarClip(t, verts);
				}
				#endif

				// Test first neighbour
				EarClipVertex[] t1 = GetTriangle(v1);
				if(IsReflex(t1))
				{
					// List as reflex if not listed yet
					if(!v1.IsReflex) { v1.AddReflex(reflexes); grid.Add(v1); }
					v1.RemoveEarTip();
				}
				else
				{
					// Remove from reflexes
					v1.RemoveReflex();
				}

				// Test second neighbour
				EarClipVertex[] t2 = GetTriangle(v2);
				if(IsReflex(t2))
				{
					// List as reflex if not listed yet
					if(!v2.IsReflex) { v2.AddReflex(reflexes); grid.Add(v2); }
					v2.RemoveEarTip();
				}
				else
				{
					// Remove from reflexes
					v2.RemoveReflex();
				}

				// Check if any neightbour have become a valid or invalid ear
				if(!v1.IsReflex && grid.ValidEar(t1)) v1.AddEarTip(eartips); else v1.RemoveEarTip();
				if(!v2.IsReflex && grid.ValidEar(t2)) v2.AddEarTip(eartips); else v2.RemoveEarTip();
			}

			#if DEBUG
			if(OnShowRemaining != null) OnShowRemaining(verts);
			#endif

			// Dispose remaining vertices
			foreach(EarClipVertex ecv in verts) ecv.Dispose();

			// Return the number of vertices in the result
			return countvertices;
		}

		// The reflex vertices in a uniform grid over the polygon's box. Entries stay when a vertex stops being reflex
		// (queries skip those), so a vertex may be listed twice; CheckValidEar's test is the same in any order.
		private sealed class ReflexGrid
		{
			private const int MAXCELLS = 512;
			private readonly double ox, oy, sx, sy;
			private readonly int nx, ny;
			private readonly List<EarClipVertex>[] cells;

			public ReflexGrid(LinkedList<EarClipVertex> verts, LinkedList<EarClipVertex> reflexes)
			{
				double minx = double.MaxValue, miny = double.MaxValue, maxx = double.MinValue, maxy = double.MinValue;
				foreach(EarClipVertex v in verts)
				{
					if(v.Position.x < minx) minx = v.Position.x;
					if(v.Position.x > maxx) maxx = v.Position.x;
					if(v.Position.y < miny) miny = v.Position.y;
					if(v.Position.y > maxy) maxy = v.Position.y;
				}
				int side = Math.Max(1, Math.Min(MAXCELLS, (int)Math.Sqrt(verts.Count)));
				ox = minx;
				oy = miny;
				nx = side;
				ny = side;
				sx = nx / (maxx - minx);
				sy = ny / (maxy - miny);
				if(!(maxx > minx) || double.IsInfinity(sx) || double.IsNaN(sx)) { nx = 1; sx = 0; }
				if(!(maxy > miny) || double.IsInfinity(sy) || double.IsNaN(sy)) { ny = 1; sy = 0; }
				cells = new List<EarClipVertex>[nx * ny];
				foreach(EarClipVertex rv in reflexes) Add(rv);
			}

			// Monotone in the coordinate, so every vertex inside a box lies in the cells between its corners' cells
			private static int Cell(double v, double origin, double scale, int count)
			{
				double f = Math.Floor((v - origin) * scale);
				if(!(f >= 0.0)) return 0;
				if(f > count - 1) return count - 1;
				return (int)f;
			}

			public void Add(EarClipVertex v)
			{
				int i = Cell(v.Position.y, oy, sy, ny) * nx + Cell(v.Position.x, ox, sx, nx);
				if(cells[i] == null) cells[i] = new List<EarClipVertex>();
				cells[i].Add(v);
			}

			// CheckValidEar over the reflex vertices in the cells under the triangle's box
			public bool ValidEar(EarClipVertex[] t)
			{
				// If the triangle has no area, there can never be a point inside
				if(!TriangleHasArea(t)) return true;
				Vector2D pos0 = t[0].Position;
				Vector2D pos1 = t[1].Position;
				Vector2D pos2 = t[2].Position;
				int x0 = Cell(Math.Min(pos0.x, Math.Min(pos1.x, pos2.x)), ox, sx, nx), x1 = Cell(Math.Max(pos0.x, Math.Max(pos1.x, pos2.x)), ox, sx, nx);
				int y0 = Cell(Math.Min(pos0.y, Math.Min(pos1.y, pos2.y)), oy, sy, ny), y1 = Cell(Math.Max(pos0.y, Math.Max(pos1.y, pos2.y)), oy, sy, ny);
				for(int cy = y0; cy <= y1; cy++)
				{
					for(int cx = x0; cx <= x1; cx++)
					{
						List<EarClipVertex> cell = cells[cy * nx + cx];
						if(cell == null) continue;
						foreach(EarClipVertex rv in cell)
							if(rv.IsReflex && ReflexInsideEar(t, rv)) return false;
					}
				}
				return true;
			}
		}

		// CheckValidEar's test of one reflex vertex for a triangle with area: true where it returns false
		private static bool ReflexInsideEar(EarClipVertex[] t, EarClipVertex rv)
		{
			Vector2D pos0 = t[0].Position;
			Vector2D pos1 = t[1].Position;
			Vector2D pos2 = t[2].Position;

			// Not one of the triangle corners?
			if((rv.Position == pos0) || (rv.Position == pos1) || (rv.Position == pos2)) return false;

			LinkedListNode<EarClipVertex> p = rv.MainListNode;
			Vector2D vpos = p.Value.Position;

			// Check bounds first...
			if( vpos.x < Math.Min(pos0.x, Math.Min(pos1.x, pos2.x)) ||
				vpos.x > Math.Max(pos0.x, Math.Max(pos1.x, pos2.x)) ||
				vpos.y < Math.Min(pos0.y, Math.Min(pos1.y, pos2.y)) ||
				vpos.y > Math.Max(pos0.y, Math.Max(pos1.y, pos2.y))) return false;

			double lineside01 = Line2D.GetSideOfLine(pos0, pos1, vpos);
			double lineside12 = Line2D.GetSideOfLine(pos1, pos2, vpos);
			double lineside20 = Line2D.GetSideOfLine(pos2, pos0, vpos);
			double u_on_line = 0.5f;

			// If point p is on the line of an edge, find out where on the edge segment p is.
			if(lineside01 == 0.0f)
				u_on_line = Line2D.GetNearestOnLine(pos0, pos1, vpos);
			else if(lineside12 == 0.0f)
				u_on_line = Line2D.GetNearestOnLine(pos1, pos2, vpos);
			else if(lineside20 == 0.0f)
				u_on_line = Line2D.GetNearestOnLine(pos2, pos0, vpos);

			// On an edge: inside when one of its lines enters the triangle
			if(lineside01 == 0.0f || lineside12 == 0.0f || lineside20 == 0.0f)
			{
				// When the point p is outside the edge segment, then it is not inside the triangle
				if(u_on_line < 0.0f || u_on_line > 1.0f) return false;

				LinkedListNode<EarClipVertex> p1 = p.Previous ?? p.List.Last;
				if(LineInsideTriangle(t, vpos, p1.Value.Position)) return true;

				LinkedListNode<EarClipVertex> p2 = p.Next ?? p.List.First;
				return LineInsideTriangle(t, vpos, p2.Value.Position);
			}

			return (lineside01 < 0.0f && lineside12 < 0.0f && lineside20 < 0.0f);
		}

		// This returns the 3-vertex array triangle for an ear
		private static EarClipVertex[] GetTriangle(EarClipVertex v)
		{
			return new []
			{
				(v.MainListNode.Previous == null) ? v.MainListNode.List.Last.Value : v.MainListNode.Previous.Value,
				v,
				(v.MainListNode.Next == null) ? v.MainListNode.List.First.Value : v.MainListNode.Next.Value
			};
		}
		
		// This checks if a vertex is reflex (corner > 180 deg) or convex (corner < 180 deg)
		private static bool IsReflex(EarClipVertex[] t)
		{
			// Return true when corner is > 180 deg
			return (Line2D.GetSideOfLine(t[0].Position, t[2].Position, t[1].Position) < 0.0f);
		}
		
		// This checks if a line is inside a triangle (touching the triangle is allowed)
		// NOTE: We already know p1 is on an edge segment of the triangle
		private static bool LineInsideTriangle(EarClipVertex[] t, Vector2D p1, Vector2D p2)
		{
			double s01 = Line2D.GetSideOfLine(t[0].Position, t[1].Position, p2);
			double s12 = Line2D.GetSideOfLine(t[1].Position, t[2].Position, p2);
			double s20 = Line2D.GetSideOfLine(t[2].Position, t[0].Position, p2);
			double p2_on_edge = 2.0f;		// somewhere outside the 0 .. 1 range
			double p1_on_same_edge = 2.0f;
			
			// Test if p2 is inside the triangle
			if((s01 < 0.0f) && (s12 < 0.0f) && (s20 < 0.0f))
			{
				// Line is inside triangle, because p2 is
				return true;
			}

			// Test if p2 is on an edge of the triangle and if it is we would
			// like to know where on the edge segment p2 is
			if(s01 == 0.0f)
			{
				p2_on_edge = Line2D.GetNearestOnLine(t[0].Position, t[1].Position, p2);
				p1_on_same_edge = Line2D.GetSideOfLine(t[0].Position, t[1].Position, p1);
			}
			else if(s12 == 0.0f)
			{
				p2_on_edge = Line2D.GetNearestOnLine(t[1].Position, t[2].Position, p2);
				p1_on_same_edge = Line2D.GetSideOfLine(t[1].Position, t[2].Position, p1);
			}
			else if(s20 == 0.0f)
			{
				p2_on_edge = Line2D.GetNearestOnLine(t[2].Position, t[0].Position, p2);
				p1_on_same_edge = Line2D.GetSideOfLine(t[2].Position, t[0].Position, p1);
			}

			// Is p2 actually on the edge segment?
			if((p2_on_edge >= 0.0f) && (p2_on_edge <= 1.0f))
			{
				// If p1 is on the same edge (or the unlimited line of that edge)
				// then the line is not inside this triangle.
				if(p1_on_same_edge == 0.0f)
					return false;
			}
			
			// Do a complete line-triangle intersection test
			// We already know p1 is not inside the triangle (possibly on an edge)
			Line2D p = new Line2D(p1, p2);
			Line2D t01 = new Line2D(t[0].Position, t[1].Position);
			Line2D t12 = new Line2D(t[1].Position, t[2].Position);
			Line2D t20 = new Line2D(t[2].Position, t[0].Position);
			double pu, pt;
			
			//mxd. Test intersections
			if(t01.GetIntersection(p, out pu, out pt)) return true;
			if(t12.GetIntersection(p, out pu, out pt)) return true;
			if(t20.GetIntersection(p, out pu, out pt)) return true;
			
			return false;
		}
		
		// This checks if the triangle has an area greater than 0
		private static bool TriangleHasArea(EarClipVertex[] t)
		{
			Vector2D tp0 = t[0].Position;
			Vector2D tp1 = t[1].Position;
			Vector2D tp2 = t[2].Position;

			return ((tp0.x * (tp1.y - tp2.y) +
					 tp1.x * (tp2.y - tp0.y) +
					 tp2.x * (tp0.y - tp1.y)) != 0.0f);
		}
		
		// This adds an array of vertices
		private static void AddTriangleToList(EarClipVertex[] triangle, List<Vector2D> verticeslist, List<Sidedef> sidedefslist, bool last)
		{
			//mxd
			EarClipVertex v0 = triangle[0];
			EarClipVertex v1 = triangle[1];
			EarClipVertex v2 = triangle[2];
			
			// Create triangle
			verticeslist.Add(v0.Position);
			sidedefslist.Add(v0.Sidedef);
			verticeslist.Add(v1.Position);
			sidedefslist.Add(v1.Sidedef);
			verticeslist.Add(v2.Position);
			sidedefslist.Add(!last ? null : v2.Sidedef);

			// Modify the first earclipvertex of this triangle, it no longer lies along a sidedef
			v0.Sidedef = null;
		}
		
		#endregion
	}
}
