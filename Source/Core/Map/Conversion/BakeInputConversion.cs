#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Geometry;

#endregion

namespace CodeImp.DoomBuilder.Map.Conversion
{
	// The light bake's view of a Hexen-format map: a copy of it converted to its UDMF twin, which ZDRay bakes as it bakes UDMF
	internal sealed class BakeInputConversion
	{
		#region ================== Variables

		private readonly FormatProfile from, to;
		private readonly int activationfilter;

		#endregion

		#region ================== Properties

		// The twin's UDMF namespace, which the bake input is written in
		internal string Namespace { get { return to.Engine; } }
		internal string TwinName { get { return to.Name; } }

		#endregion

		#region ================== Constructor

		internal BakeInputConversion(FormatProfile from, FormatProfile to, int activationfilter)
		{
			if(from.Format != MapFormat.Hexen || to.Format != MapFormat.Udmf) throw new ArgumentException("A bake input converts a Hexen-format map to UDMF");
			this.from = from;
			this.to = to;
			this.activationfilter = activationfilter;
		}

		// The conversion of a map in source's format to twin, or null with why not
		internal static BakeInputConversion Create(ConfigurationInfo source, ConfigurationInfo twin, int activationfilter, out string unavailable)
		{
			unavailable = null;
			if(twin == null)
			{
				unavailable = "no UDMF configuration for this game to bake it as";
				return null;
			}
			FormatProfile from = MapSetConversion.Profile(source, ref unavailable), to = MapSetConversion.Profile(twin, ref unavailable);
			if(from == null || to == null)
			{
				if(unavailable == null) unavailable = "the map format converter doesn't cover \"" + (from == null ? source : twin).Name + "\"";
				return null;
			}
			if(from.Format != MapFormat.Hexen || to.Format != MapFormat.Udmf)
			{
				unavailable = "only Hexen-format maps are baked through their UDMF twin";
				return null;
			}
			return new BakeInputConversion(from, to, activationfilter);
		}

		#endregion

		#region ================== Methods

		// Puts the copy's coordinates and args as the Hexen writer stores them, so a bake matches a reload of the saved map
		internal static void StoreAsBinary(MapSet copy)
		{
			foreach(Vertex v in copy.Vertices)
				v.Move(new Vector2D(Math.Round(v.Position.x), Math.Round(v.Position.y)));
			foreach(Thing t in copy.Things)
			{
				// (Int16) casts cut toward zero
				t.Move(new Vector3D(Math.Truncate(t.Position.x), Math.Truncate(t.Position.y), Math.Truncate(t.Position.z)));
				for(int i = 0; i < t.Args.Length; i++) t.Args[i] &= 0xff;
			}
			foreach(Linedef l in copy.Linedefs)
				for(int i = 0; i < l.Args.Length; i++) l.Args[i] &= 0xff;
		}

		// The planned conversion of copy, which is left as it is (scripts matter only to a Doom-format target)
		internal MapSetConversion Plan(MapSet copy)
		{
			return MapSetConversion.Plan(copy, activationfilter, from, to, false);
		}

		// Stores copy as binary and converts it in place to the twin; returns the conversion for its report
		internal MapSetConversion Convert(MapSet copy)
		{
			StoreAsBinary(copy);
			MapSetConversion conversion = Plan(copy);
			conversion.Apply(copy, null);
			return conversion;
		}

		#endregion
	}
}
