using System;
using System.Collections.Generic;

namespace CodeImp.DoomBuilder.Rendering
{
	// Shader slots for material programs: the lowest free slot first, then above the high-water mark
	internal sealed class MaterialSlotAllocator
	{
		private readonly int first;
		private int highwater;
		private readonly SortedSet<int> free = new SortedSet<int>();
		private readonly HashSet<int> live = new HashSet<int>();

		internal MaterialSlotAllocator(int first)
		{
			this.first = first;
			highwater = first;
		}

		internal int First { get { return first; } }
		internal ICollection<int> Live { get { return live; } }

		internal int Allocate()
		{
			int slot;
			if(free.Count > 0)
			{
				slot = free.Min;
				free.Remove(slot);
			}
			else slot = highwater++;
			live.Add(slot);
			return slot;
		}

		internal void Release(int slot)
		{
			if(!live.Remove(slot)) throw new InvalidOperationException("Material shader slot " + slot + " is not allocated");
			free.Add(slot);
		}
	}

	// The GL calls material programs need; tests stand in for the device
	internal interface IMaterialShaderDevice
	{
		void DeclareShader(ShaderName index, string name, string vertexsource, string fragmentsource);
		bool TryCompileShader(ShaderName index, out string error);
		// Unbinds the texture units material layers use
		void UnbindMaterialTextures();
	}

	internal sealed class GraphicsMaterialShaderDevice : IMaterialShaderDevice
	{
		public void DeclareShader(ShaderName index, string name, string vertexsource, string fragmentsource)
		{
			General.Map.Graphics.DeclareShader(index, name, vertexsource, fragmentsource);
		}

		public bool TryCompileShader(ShaderName index, out string error)
		{
			return General.Map.Graphics.TryCompileShader(index, out error);
		}

		public void UnbindMaterialTextures()
		{
			for(int unit = 2; unit < RenderDevice.MaxTextureUnits; unit++) General.Map.Graphics.SetTexture(null, unit);
		}
	}
}
