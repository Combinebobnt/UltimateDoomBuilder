using System.Collections.Generic;

namespace CodeImp.DoomBuilder.Collab
{
	// Every instance field of the element classes, captured in the image or excluded with a reason
	internal static class ImageFieldPolicy
	{
		internal sealed class Entry
		{
			public readonly bool Captured;

			// The state field it travels in, or "header" for a record reference
			public readonly string Slot;
			public readonly string Reason;

			public Entry(bool captured, string slotorreason)
			{
				Captured = captured;
				if(captured) Slot = slotorreason; else Reason = slotorreason;
			}
		}

		private const string OWNER = "owner or list bookkeeping";
		private const string ORDER = "array position travels as the order key";
		private const string BACKREF = "back reference rebuilt from the record headers";
		private const string LOCAL = "machine-local";
		private const string TRANSIENT = "per-mapper or transient state, never saved";

		private static Entry C(string slot) { return new Entry(true, slot); }
		private static Entry X(string reason) { return new Entry(false, reason); }

		// Keyed "<DeclaringType>.<field>"
		public static readonly Dictionary<string, Entry> Fields = new Dictionary<string, Entry>
		{
			{ "MapElement.listindex", X(ORDER) },
			{ "MapElement.fields", C("Fields") },
			{ "MapElement.marked", X(TRANSIENT) },
			{ "MapElement.SessionTouched", X("the session's own touched-list flag") },
			{ "MapElement.isdisposed", X(OWNER) },
			{ "MapElement.ignorederrorchecks", X("Map Analysis ignore list, in memory only") },
			{ "MapElement.hashcode", X(LOCAL) },
			{ "MapElement.elementtype", X("constant per class") },

			{ "SelectableElement.selected", X(TRANSIENT) },
			{ "SelectableElement.groups", X("selection groups live in the mapper's .dbs") },

			{ "Vertex.map", X(OWNER) },
			{ "Vertex.selecteditem", X(OWNER) },
			{ "Vertex.pos", C("X, Y") },
			{ "Vertex.zfloor", C("ZFloor") },
			{ "Vertex.zceiling", C("ZCeiling") },
			{ "Vertex.linedefs", X(BACKREF) },
			{ "Vertex.clone", X(TRANSIENT) },
			{ "Vertex.serializedindex", X(TRANSIENT) },

			{ "Linedef.map", X(OWNER) },
			{ "Linedef.startvertexlistitem", X(OWNER) },
			{ "Linedef.endvertexlistitem", X(OWNER) },
			{ "Linedef.selecteditem", X(OWNER) },
			{ "Linedef.start", C("header") },
			{ "Linedef.end", C("header") },
			{ "Linedef.front", C("header") },
			{ "Linedef.back", C("header") },
			{ "Linedef.updateneeded", X("set by Update; the cache refresh clears it") },
			{ "Linedef.lengthsq", X("recomputed by UpdateCache from the vertices") },
			{ "Linedef.lengthsqinv", X("recomputed by UpdateCache from the vertices") },
			{ "Linedef.length", X("recomputed by UpdateCache from the vertices") },
			{ "Linedef.lengthinv", X("recomputed by UpdateCache from the vertices") },
			{ "Linedef.angle", X("recomputed by UpdateCache from the vertices") },
			{ "Linedef.rect", X("recomputed by UpdateCache from the vertices") },
			{ "Linedef.impassableflag", X("recomputed by UpdateCache from the flags") },
			{ "Linedef.flags", C("Flags") },
			{ "Linedef.rawflags", C("RawFlags") },
			{ "Linedef.action", C("Action") },
			{ "Linedef.activate", C("Activate") },
			{ "Linedef.tags", C("Tags") },
			{ "Linedef.args", C("Args") },
			{ "Linedef.frontinterior", X("drawing tool scratch state") },
			{ "Linedef.colorPresetIndex", X("recomputed by UpdateColorPreset on apply") },
			{ "Linedef.serializedindex", X(TRANSIENT) },
			{ "Linedef.lastProcessed", X(LOCAL) },
			{ "Linedef.ExtraFloorFlag", X("2D renderer marker, recomputed by UpdateExtraFloorFlag") },

			{ "Sidedef.map", X(OWNER) },
			{ "Sidedef.sectorlistitem", X(OWNER) },
			{ "Sidedef.linedef", X(BACKREF) },
			{ "Sidedef.sector", C("header") },
			{ "Sidedef.offsetx", C("OffsetX") },
			{ "Sidedef.offsety", C("OffsetY") },
			{ "Sidedef.texnamehigh", C("TexHigh") },
			{ "Sidedef.texnamemid", C("TexMid") },
			{ "Sidedef.texnamelow", C("TexLow") },
			{ "Sidedef.longtexnamehigh", X("hash of the texture name, recomputed by Update") },
			{ "Sidedef.longtexnamemid", X("hash of the texture name, recomputed by Update") },
			{ "Sidedef.longtexnamelow", X("hash of the texture name, recomputed by Update") },
			{ "Sidedef.flags", C("Flags") },
			{ "Sidedef.serializedindex", X(TRANSIENT) },
			{ "Sidedef.lastProcessed", X(LOCAL) },

			{ "Sector.map", X(OWNER) },
			{ "Sector.selecteditem", X(OWNER) },
			{ "Sector.sidedefs", X(BACKREF) },
			{ "Sector.fixedindex", X(LOCAL) },
			{ "Sector.floorheight", C("FloorHeight") },
			{ "Sector.ceilheight", C("CeilHeight") },
			{ "Sector.floortexname", C("FloorTex") },
			{ "Sector.ceiltexname", C("CeilTex") },
			{ "Sector.longfloortexname", X("hash of the texture name, recomputed by Update") },
			{ "Sector.longceiltexname", X("hash of the texture name, recomputed by Update") },
			{ "Sector.effect", C("Effect") },
			{ "Sector.tags", C("Tags") },
			{ "Sector.brightness", C("Brightness") },
			{ "Sector.flags", C("Flags") },
			{ "Sector.clone", X(TRANSIENT) },
			{ "Sector.serializedindex", X(TRANSIENT) },
			{ "Sector.updateneeded", X("set by Update; the cache refresh clears it") },
			{ "Sector.triangulationneeded", X("set when geometry changes; the cache refresh clears it") },
			{ "Sector.bbox", X("recomputed by UpdateBBox and the cache refresh") },
			{ "Sector.triangles", X("recomputed by the cache refresh") },
			{ "Sector.flatvertices", X("recomputed by the cache refresh") },
			{ "Sector.labels", X("recomputed by the cache refresh") },
			{ "Sector.surfaceentries", X("renderer buffer bookkeeping") },
			{ "Sector.fogcolor", X("recomputed by UpdateFogColor after apply") },
			{ "Sector.fogmode", X("recomputed by UpdateFogColor after apply") },
			{ "Sector.lastProcessed", X(LOCAL) },
			{ "Sector.floorslope", C("FloorSlopeX, FloorSlopeY, FloorSlopeZ") },
			{ "Sector.flooroffset", C("FloorOffset") },
			{ "Sector.ceilslope", C("CeilSlopeX, CeilSlopeY, CeilSlopeZ") },
			{ "Sector.ceiloffset", C("CeilOffset") },

			{ "Thing.map", X(OWNER) },
			{ "Thing.sector", X("recomputed by DetermineSector") },
			{ "Thing.selecteditem", X(OWNER) },
			{ "Thing.type", C("ThingType") },
			{ "Thing.dynamiclighttype", X("recomputed by UpdateConfiguration from the type") },
			{ "Thing.pos", C("X, Y, Z") },
			{ "Thing.angledoom", C("AngleDoom") },
			{ "Thing.anglerad", X("recomputed by Update from angledoom; a finer Rotate angle is never saved") },
			{ "Thing.flags", C("Flags") },
			{ "Thing.rawflags", C("RawFlags") },
			{ "Thing.tag", C("Tag") },
			{ "Thing.action", C("Action") },
			{ "Thing.args", C("Args") },
			{ "Thing.scaleX", C("ScaleX") },
			{ "Thing.scaleY", C("ScaleY") },
			{ "Thing.spritescale", X("recomputed by UpdateConfiguration from the type") },
			{ "Thing.pitch", C("Pitch") },
			{ "Thing.roll", C("Roll") },
			{ "Thing.pitchrad", X("recomputed by UpdateCache from pitch") },
			{ "Thing.rollrad", X("recomputed by UpdateCache from roll") },
			{ "Thing.highlighted", X(TRANSIENT) },
			{ "Thing.rendermode", X("recomputed by UpdateConfiguration and UpdateCache") },
			{ "Thing.rollsprite", X("recomputed by UpdateConfiguration from the type") },
			{ "Thing.size", X("recomputed by UpdateConfiguration from the type") },
			{ "Thing.rendersize", X("recomputed by UpdateConfiguration from the type") },
			{ "Thing.height", X("recomputed by UpdateConfiguration from the type") },
			{ "Thing.color", X("recomputed by UpdateConfiguration from the type") },
			{ "Thing.fixedsize", X("recomputed by UpdateConfiguration from the type") },
			{ "Thing.directional", X("recomputed by UpdateConfiguration from the type") },
			{ "Thing.recordundo", X("construction flag of the temporary test start") },
			{ "Thing.lastProcessed", X(LOCAL) },

			{ "UniFields.owner", X("set to the element Apply writes into") },
			{ "UniValue.value", C("Fields") },
			{ "UniValue.type", C("Fields") },
		};
	}
}
