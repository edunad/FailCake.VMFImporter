#region

using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Scripting;

#endregion

namespace FailCake.VMF
{
    [Serializable, Preserve]
    public enum VMFMaterial : byte
    {
        TILE = 0,
        METAL,
        CONCRETE,
        WOOD,
        STONE,
        GRASS,
        SAND,
        CARPET
    }

    public class VMFMaterials : MonoBehaviour
    {
        // Maps array index -> texture index -> material type
        public SerializedDictionary<byte, SerializedDictionary<byte, VMFMaterial>> materialDictionary =new SerializedDictionary<byte, SerializedDictionary<byte, VMFMaterial>>();

        #if UNITY_EDITOR
        [ReadOnly]
        #endif
        public MeshFilter meshFilter;

        public static VMFMaterial GetMaterial(string name) {
            VMFMaterial type;

            if (name.Contains("sand", StringComparison.OrdinalIgnoreCase))
                type = VMFMaterial.SAND;
            else if (name.Contains("concrete", StringComparison.OrdinalIgnoreCase))
                type = VMFMaterial.CONCRETE;
            else if (name.Contains("metal", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("fence", StringComparison.OrdinalIgnoreCase))
                type = VMFMaterial.METAL;
            else if (name.Contains("wood", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("planks", StringComparison.OrdinalIgnoreCase))
                type = VMFMaterial.WOOD;
            else if (name.Contains("stone", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("rock", StringComparison.OrdinalIgnoreCase))
                type = VMFMaterial.STONE;
            else if (name.Contains("grass", StringComparison.OrdinalIgnoreCase))
                type = VMFMaterial.GRASS;
            else if (name.Contains("carpet", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("rug", StringComparison.OrdinalIgnoreCase))
                type = VMFMaterial.CARPET;
            else
                type = VMFMaterial.TILE;

            return type;
        }
    }
}