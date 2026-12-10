#region ================== Namespaces

using System.Collections.Generic;

#endregion

namespace CodeImp.DoomBuilder.Map.Conversion
{
	public enum LoadOrder
	{
		Binary, // every line exists before any TranslucentLine runs (maploader.cpp FinishLoadingLineDefs)
		Udmf, // each line is copied in and finished in turn, so a later line's copy undoes what an earlier TranslucentLine wrote (udmf.cpp)
	}

	// One line as the engine's load-time TranslucentLine pass sees it
	public sealed class AlphaLine
	{
		public int Special;
		public int[] Args = new int[5];
		public List<int> Ids = new List<int>();
		public double Alpha = 1.0; // the line's own alpha field; binary lines have none
		public bool Additive; // renderstyle "add"
		public bool Translucent; // the UDMF flags (or Strife's Doom bits): 0.75 / 0.25 when the own alpha is 1.0
		public bool Transparent;
	}

	public struct LineAlpha
	{
		public double Alpha;
		public bool Additive;
		public int AlphaFrom; // the TranslucentLine line that set Alpha, or -1
		public int AdditiveFrom; // the last TranslucentLine line that made it additive, or -1
	}

	// The line alpha and additive style a map loads with (maploader.cpp FinishLoadingLineDef), in either load order.
	// A translucency-map lump named by a TranslucentLine line's mid texture also sets the alpha (Doom-format and UDMF loads, not Hexen);
	// lumps aren't read here, so the arg stands in.
	public static class LineAlphaModel
	{
		// A saved UDMF alpha keeps 15 decimals, and a typed 0.502 means TranslucentLine's 128, so equal is within 0.0005
		public static bool SameAlpha(double a, double b)
		{
			return System.Math.Abs(a - b) < 0.0005;
		}

		public static LineAlpha[] Resolve(IList<AlphaLine> lines, LoadOrder order)
		{
			LineAlpha[] result = new LineAlpha[lines.Count];
			Dictionary<int, List<int>> byid = new Dictionary<int, List<int>>();
			for(int i = 0; i < lines.Count; i++)
			{
				AlphaLine l = lines[i];
				double alpha = l.Alpha;
				if(alpha == 1.0 && l.Translucent) alpha = 0.75;
				else if(alpha == 1.0 && l.Transparent) alpha = 0.25;
				result[i] = new LineAlpha { Alpha = alpha, Additive = l.Additive, AlphaFrom = -1, AdditiveFrom = -1 };

				foreach(int id in l.Ids)
				{
					if(id == 0) continue;
					List<int> withid;
					if(!byid.TryGetValue(id, out withid)) byid[id] = withid = new List<int>();
					if(withid.Count == 0 || withid[withid.Count - 1] != i) withid.Add(i);
				}
			}

			for(int k = 0; k < lines.Count; k++)
			{
				AlphaLine t = lines[k];
				if(t.Special != Specials.TranslucentLine) continue;

				List<int> targets;
				if(t.Args[0] == 0) targets = new List<int> { k };
				else if(!byid.TryGetValue(t.Args[0], out targets)) continue;

				foreach(int j in targets)
				{
					if(order == LoadOrder.Udmf && j > k) continue;
					result[j].Alpha = t.Args[1] / 255.0;
					result[j].AlphaFrom = k;
					if(t.Args[2] != 0)
					{
						result[j].Additive = true;
						result[j].AdditiveFrom = k;
					}
				}
			}
			return result;
		}
	}
}
