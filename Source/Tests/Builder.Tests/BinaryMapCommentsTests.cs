using CodeImp.DoomBuilder;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.IO;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Map.Conversion;
using CodeImp.DoomBuilder.Types;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Builder.Tests
{
	// Swaps General.map, so it must not run beside other tests that do
	[Collection("GeneralStatics")]
	public class BinaryMapCommentsTests
	{
		private sealed class FakeMap : IDisposable
		{
			private readonly object previousmap;

			public FakeMap()
			{
				FieldInfo field = typeof(General).GetField("map", BindingFlags.NonPublic | BindingFlags.Static)!;
				previousmap = field.GetValue(null);
				var map = (MapManager)RuntimeHelpers.GetUninitializedObject(typeof(MapManager));
				GC.SuppressFinalize(map);
				var io = RuntimeHelpers.GetUninitializedObject(typeof(UniversalMapSetIO));
				typeof(MapManager).GetField("io", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(map, io);
				typeof(MapManager).GetField("maploading", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(map, true);
				field.SetValue(null, map);
			}

			public void Dispose()
			{
				typeof(General).GetField("map", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, previousmap);
			}
		}

		private static void SetField(object o, string name, object value)
		{
			o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(o, value);
		}

		// One square room (sector 0, linedefs 0-3, vertices 0-3), plus the given things in order
		private sealed class Room
		{
			public readonly MapSet Map = new MapSet();
			public readonly Sector S;
			public readonly List<Vertex> V = new List<Vertex>();
			public readonly List<Linedef> L = new List<Linedef>();
			public readonly List<Thing> T = new List<Thing>();

			public Room(bool flipfirstline = false, params (int type, double x)[] things)
			{
				S = Map.CreateSector();
				S.Update(0, 128, "FLOOR4_8", "CEIL3_5", 0, 0, 160);
				foreach(Vector2D p in new[] { new Vector2D(0, 0), new Vector2D(128, 0), new Vector2D(128, 128), new Vector2D(0, 128) })
					V.Add(Map.CreateVertex(p));
				for(int i = 0; i < 4; i++)
				{
					Vertex a = V[i], b = V[(i + 1) % 4];
					Linedef l = (i == 0 && flipfirstline) ? Map.CreateLinedef(b, a) : Map.CreateLinedef(a, b);
					Map.CreateSidedef(l, true, S);
					L.Add(l);
				}
				foreach(var (type, x) in things)
				{
					Thing t = Map.CreateThing();
					SetField(t, "type", type);
					SetField(t, "pos", new Vector3D(x, 32, 0));
					T.Add(t);
				}
			}
		}

		private static void Comment(MapElement e, string text)
		{
			e.Fields[UniFields.CommentField] = new UniValue(UniversalType.String, text);
		}

		private static string? CommentOf(MapElement e)
		{
			return BinaryMapComments.GetComment(e);
		}

		// Through the text form, as the .dbs is saved and loaded
		private static Configuration Reload(Configuration cfg)
		{
			Configuration back = new Configuration(true);
			Assert.True(back.InputConfiguration(cfg.OutputConfiguration(), true));
			return back;
		}

		[Fact]
		public void RoundTrip_EveryKind_ThroughTheTextForm()
		{
			using(new FakeMap())
			{
				Room a = new Room(false, (3001, 64.5), (3004, 96));
				Comment(a.T[0], "[!]fractional");
				Comment(a.T[1], "whole");
				Comment(a.L[2], "door track");
				Comment(a.S, "[i]room");
				Comment(a.V[3], "corner");
				Configuration cfg = new Configuration(true);
				BinaryMapComments.Write(a.Map, null, cfg, false);

				Room b = new Room(false, (3001, 64.5), (3004, 96));
				List<DetachedComment> detached = BinaryMapComments.Read(Reload(cfg), b.Map, false);

				Assert.Empty(detached);
				Assert.Equal("[!]fractional", CommentOf(b.T[0]));
				Assert.Equal("whole", CommentOf(b.T[1]));
				Assert.Equal("door track", CommentOf(b.L[2]));
				Assert.Null(CommentOf(b.L[0]));
				Assert.Equal("[i]room", CommentOf(b.S));
				Assert.Equal("corner", CommentOf(b.V[3]));
				Assert.Null(CommentOf(b.V[0]));
			}
		}

		[Fact]
		public void Text_WithQuoteBackslashNewlineAndNonAscii_RoundTrips()
		{
			using(new FakeMap())
			{
				const string text = "say \"hi\" C:\\maps\nline two, caf\u00e9 \u2192 \u65e5\u672c";
				Room a = new Room(false, (1, 0));
				Comment(a.T[0], text);
				Configuration cfg = new Configuration(true);
				BinaryMapComments.Write(a.Map, null, cfg, false);

				Room b = new Room(false, (1, 0));
				BinaryMapComments.Read(Reload(cfg), b.Map, false);
				Assert.Equal(text, CommentOf(b.T[0]));
			}
		}

		[Fact]
		public void ShiftedIndex_WithUniqueFingerprint_Reattaches()
		{
			using(new FakeMap())
			{
				Room a = new Room(false, (3001, 0), (3004, 64));
				Comment(a.T[1], "the zombieman");
				Configuration cfg = new Configuration(true);
				BinaryMapComments.Write(a.Map, null, cfg, false);

				// The thing before it is gone, so the commented one is now index 0
				Room b = new Room(false, (3004, 64));
				Assert.Empty(BinaryMapComments.Read(cfg, b.Map, false));
				Assert.Equal("the zombieman", CommentOf(b.T[0]));
			}
		}

		[Fact]
		public void FlippedLinedef_StillMatches()
		{
			using(new FakeMap())
			{
				Room a = new Room();
				Comment(a.L[0], "south wall");
				Configuration cfg = new Configuration(true);
				BinaryMapComments.Write(a.Map, null, cfg, false);

				Room b = new Room(true);
				Assert.Empty(BinaryMapComments.Read(cfg, b.Map, false));
				Assert.Equal("south wall", CommentOf(b.L[0]));
			}
		}

		[Fact]
		public void AmbiguousOrMissingElement_Detaches_WithItsPosition()
		{
			using(new FakeMap())
			{
				Room a = new Room(false, (3001, 0), (3001, 64), (3004, 200));
				Comment(a.T[2], "gone");
				Configuration cfg = new Configuration(true);
				BinaryMapComments.Write(a.Map, null, cfg, false);
				// Points index 2 at a thing that no longer matches: two identical candidates remain
				cfg.WriteSetting("comments.things.c1", MakeThingEntry(2, 0, 32, 3001, "twin"));

				Room b = new Room(false, (3001, 0), (3001, 0));
				List<DetachedComment> detached = BinaryMapComments.Read(cfg, b.Map, false);

				Assert.Equal(2, detached.Count);
				DetachedComment gone = detached.Single(d => d.Text == "gone");
				Assert.Equal(BinaryMapComments.KIND_THING, gone.Kind);
				Assert.Equal(200, gone.Position.x, 3);
				Assert.Equal(32, gone.Position.y, 3);
				Assert.Contains(detached, d => d.Text == "twin");
				Assert.All(b.T, t => Assert.Null(CommentOf(t)));
			}
		}

		private static IDictionary MakeThingEntry(int index, double x, double y, int type, string text)
		{
			return new System.Collections.Specialized.ListDictionary { { "x", x }, { "y", y }, { "type", type }, { "index", index }, { "text", text } };
		}

		[Fact]
		public void AnElementWithAComment_IsNotACandidate()
		{
			using(new FakeMap())
			{
				Room a = new Room(false, (3001, 0));
				Comment(a.T[0], "stored");
				Configuration cfg = new Configuration(true);
				BinaryMapComments.Write(a.Map, null, cfg, false);

				Room b = new Room(false, (3001, 0));
				Comment(b.T[0], "already");
				Assert.Single(BinaryMapComments.Read(cfg, b.Map, false));
				Assert.Equal("already", CommentOf(b.T[0]));
			}
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void Detached_SurviveWriteAndRead(bool udmf)
		{
			using(new FakeMap())
			{
				Room a = new Room(false, (3001, 0));
				Comment(a.T[0], "attached");
				List<DetachedComment> kept = new List<DetachedComment> { new DetachedComment(BinaryMapComments.KIND_SECTOR, new Vector2D(32, 48.25), "lost room") };
				Configuration cfg = new Configuration(true);
				BinaryMapComments.Write(a.Map, kept, cfg, udmf);

				Assert.Equal(udmf, cfg.ReadSetting("comments.things", (IDictionary?)null) == null);
				Room b = new Room(false, (3001, 0));
				List<DetachedComment> detached = BinaryMapComments.Read(Reload(cfg), b.Map, udmf);

				DetachedComment d = Assert.Single(detached);
				Assert.Equal("lost room", d.Text);
				Assert.Equal(BinaryMapComments.KIND_SECTOR, d.Kind);
				Assert.Equal(48.25, d.Position.y, 3);
				Assert.Equal(udmf ? null : "attached", CommentOf(b.T[0]));
			}
		}

		[Fact]
		public void Rewrite_LeavesNoStaleEntries_AndNothingToWriteDeletesTheSection()
		{
			using(new FakeMap())
			{
				Room a = new Room(false, (3001, 0), (3004, 64));
				Comment(a.T[0], "one");
				Comment(a.T[1], "two");
				Configuration cfg = new Configuration(true);
				BinaryMapComments.Write(a.Map, null, cfg, false);
				Assert.Equal(2, cfg.ReadSetting("comments.things", (IDictionary?)null)!.Count);

				a.T[0].Fields.Remove(UniFields.CommentField);
				BinaryMapComments.Write(a.Map, null, cfg, false);
				IDictionary things = cfg.ReadSetting("comments.things", (IDictionary?)null)!;
				Assert.Equal(1, things.Count);
				Assert.True(things.Contains("c0"));

				a.T[1].Fields.Remove(UniFields.CommentField);
				BinaryMapComments.Write(a.Map, null, cfg, false);
				Assert.Null(cfg.ReadSetting("comments", (IDictionary?)null));
			}
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void NewerVersionSection_IsNeitherReadNorRewritten(bool udmf)
		{
			using(new FakeMap())
			{
				Configuration cfg = new Configuration(true);
				cfg.WriteSetting("comments.version", 2);
				cfg.WriteSetting("comments.things.c0", MakeThingEntry(0, 0, 32, 3001, "future"));
				string before = cfg.OutputConfiguration();

				Room a = new Room(false, (3001, 0));
				Assert.Empty(BinaryMapComments.Read(cfg, a.Map, udmf));
				Assert.Null(CommentOf(a.T[0]));

				Comment(a.T[0], "now");
				BinaryMapComments.Write(a.Map, new List<DetachedComment> { new DetachedComment("thing", new Vector2D(), "x") }, cfg, udmf);
				Assert.Equal(before, cfg.OutputConfiguration());
			}
		}

		[Fact]
		public void AttachedEntry_IsDroppedWhileCarried_AndWrittenAgainOnceUndone()
		{
			using(new FakeMap())
			{
				Room a = new Room(false, (3001, 0));
				DetachedComment c = new DetachedComment(BinaryMapComments.KIND_THING, new Vector2D(5, 6), "moved here");
				List<DetachedComment> list = new List<DetachedComment> { c };

				// Attach to Selection: the field is set and the entry marked
				Comment(a.T[0], "moved here");
				c.Attached = true;
				Assert.False(BinaryMapComments.IsDetached(a.Map, c));
				Configuration cfg = new Configuration(true);
				BinaryMapComments.Write(a.Map, list, cfg, false);
				Assert.Null(cfg.ReadSetting("comments.detached", (IDictionary?)null));

				// Undo removed the field again
				a.T[0].Fields.Remove(UniFields.CommentField);
				Assert.True(BinaryMapComments.IsDetached(a.Map, c));
				BinaryMapComments.Write(a.Map, list, cfg, false);
				Assert.Equal(1, cfg.ReadSetting("comments.detached", (IDictionary?)null)!.Count);
			}
		}

		[Fact]
		public void RestoredMap_ReadsOnlyTheDetachedGroup()
		{
			Assert.False(BinaryMapComments.ShouldReadElements(true));
			Assert.True(BinaryMapComments.ShouldReadElements(false));
		}

		[Fact]
		public void ClearExceptEditorFields_KeepsOnlyTheComment()
		{
			UniFields f = new UniFields();
			f["comment"] = new UniValue(UniversalType.String, "keep");
			f["user_x"] = new UniValue(UniversalType.Integer, 3);
			f.ClearExceptEditorFields();
			Assert.Single(f);
			Assert.Equal("keep", f["comment"].Value);
		}

		[Fact]
		public void FieldWipes_KeepComments_AndASidedefCommentMovesToItsLine()
		{
			using(new FakeMap())
			{
				Room a = new Room(false, (3001, 0));
				Comment(a.T[0], "thing");
				a.T[0].Fields["user_x"] = new UniValue(UniversalType.Integer, 1);
				a.T[0].ClearUDMFProperties();
				Assert.Equal("thing", CommentOf(a.T[0]));
				Assert.False(a.T[0].Fields.ContainsKey("user_x"));

				Comment(a.S, "sector");
				a.S.Fields[MapSet.VirtualSectorField] = MapSet.VirtualSectorValue;
				a.S.Fields["user_x"] = new UniValue(UniversalType.Integer, 1);
				a.S.TranslateFromUDMF();
				Assert.Equal("sector", CommentOf(a.S));
				Assert.True(a.S.Fields.ContainsKey(MapSet.VirtualSectorField));
				Assert.False(a.S.Fields.ContainsKey("user_x"));

				// Line 0 has no comment: the sidedef's moves there; line 1 has one: the sidedef's is dropped
				Comment(a.L[0].Front, "side zero");
				Comment(a.L[1].Front, "side one");
				Comment(a.L[1], "line one");
				a.L[0].Front.TranslateFromUDMF(null);
				a.L[1].Front.TranslateFromUDMF(null);
				Assert.Equal("side zero", CommentOf(a.L[0]));
				Assert.Equal("line one", CommentOf(a.L[1]));
				Assert.Empty(a.L[0].Front.Fields);
				Assert.Empty(a.L[1].Front.Fields);
			}
		}

		[Fact]
		public void ConversionRead_BinaryTarget_ReportsNoMovableComment()
		{
			using(new FakeMap())
			{
				Room a = new Room(false, (3001, 0));
				Comment(a.T[0], "t");
				Comment(a.V[0], "v");
				Comment(a.S, "s");
				Comment(a.L[0], "l");
				Comment(a.L[1].Front, "moves"); // line 1 has none
				Comment(a.L[0].Front, "stuck"); // line 0 has one
				a.T[0].Fields["user_x"] = new UniValue(UniversalType.Integer, 1);

				MethodInfo read = typeof(MapSetConversion).GetMethod("Read", BindingFlags.NonPublic | BindingFlags.Static)!;
				object[] args = { a.Map, MapFormat.Udmf, true, 0, null! };
				MapRecords m = (MapRecords)read.Invoke(null, args)!;

				Assert.DoesNotContain("comment", m.VertexFields.Keys);
				Assert.Equal(new[] { "user_x" }, m.Things[0].Fields);
				Assert.DoesNotContain("comment", m.Sectors[0].Fields);
				Assert.Equal(new[] { "front.comment" }, m.Lines[0].Fields);
				Assert.Empty(m.Lines[1].Fields);

				// A UDMF target keeps reporting nothing special: every key is listed as before
				args = new object[] { a.Map, MapFormat.Udmf, false, 0, null! };
				m = (MapRecords)read.Invoke(null, args)!;
				Assert.Contains("comment", m.Things[0].Fields);
			}
		}
	}
}
