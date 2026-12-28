#region

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using Object = UnityEngine.Object;

#endregion

namespace FailCake.VMF
{
    #if UNITY_EDITOR
    internal enum MaterialType
    {
        OPAQUE = 0,
        TRANSPARENT = 1,
        CUSTOM = 2
    }

    internal class TextureArrayInfo
    {
        public int arrayIndex;
        public int textureIndex;
    }

    internal static class VMFTextures
    {
        private static readonly Dictionary<string, VPKReader> _vpks = new Dictionary<string, VPKReader>();
        private static readonly Dictionary<string, Texture2D> _textures = new Dictionary<string, Texture2D>();

        private static readonly int MAIN_TEXTURE = Shader.PropertyToID("_MainTexture");
        private static readonly int SPECULAR_HIGHLIGHTS = Shader.PropertyToID("_SpecularHighlights");
        private static readonly int ENVIRONMENT_REFLECTIONS = Shader.PropertyToID("_EnvironmentReflections");
        private static readonly int GLOSSY_REFLECTIONS = Shader.PropertyToID("_GlossyReflections");

        private static readonly int CLIP = Shader.PropertyToID("_Clip");

        public const int MAX_TEXTURES_PER_ARRAY = 32;
        public const int TEXTURE_ARRAY_SIZE = 512;

        public static void Init() {
            // --- LOAD VPKS ---
            VMFTextures.Shutdown();

            foreach (string path in VMFImporter.Settings.vpkFiles)
            {
                if (string.IsNullOrEmpty(path) || VMFTextures._vpks.ContainsKey(path)) continue;

                VPKReader vpk = new VPKReader();
                if (vpk.Open(path))
                {
                    Debug.Log($"Loaded VPK '{path}'");
                    VMFTextures._vpks[path] = vpk;
                }
                else
                    Debug.LogError($"Failed to load VPK '{path}'");
            }
            //---------

            // Setup error Texture
            Texture2D missing = VPKReader.CreateErrorTexture();
            VMFTextures._textures.Add("__ERROR__", missing);
            // ---------------------
        }

        public static void Shutdown() {
            foreach (VPKReader vpk in VMFTextures._vpks.Values) vpk?.Close();

            VMFTextures._vpks.Clear();
            VMFTextures._textures.Clear();
        }

        public static void LoadTextures(HashSet<string> materials) {
            if (materials == null || materials.Count == 0) return;

            foreach (string material in materials)
            {
                if (string.IsNullOrEmpty(material)) continue;
                if (VMFTextures._textures.ContainsKey(material)) continue;

                Texture2D texture = null;
                foreach (VPKReader vpk in VMFTextures._vpks.Values)
                {
                    if (vpk == null) continue;

                    try
                    {
                        VPKReader.EntryInfo entry = vpk.GetEntry($"{material}.vtf");
                        if (entry == null) continue;

                        texture = vpk.LoadTexture(entry);
                        if (texture) break;
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"Error loading VTF '{material}': {ex.Message}");
                    }
                }

                if (!texture)
                {
                    Debug.LogWarning($"Failed to find VTF '{material}'");
                    texture = VMFTextures._textures["__ERROR__"];
                }

                VMFTextures._textures[material] = texture;
            }
        }

        public static Texture2D GetTexture(string material) {
            if (VMFTextures._textures.TryGetValue(material, out Texture2D texture)) return texture;
            if (VMFTextures._textures.TryGetValue("__ERROR__", out Texture2D missing)) return missing;

            throw new KeyNotFoundException($"Texture '{material}' not found!");
        }

        public static Dictionary<string, TextureArrayInfo> CreateTextureArrays(AssetImportContext ctx,
            Dictionary<MaterialType, List<List<string>>> groups, ref List<Material> materials) {
            if (materials == null) return null;

            Dictionary<string, TextureArrayInfo> mappings = new Dictionary<string, TextureArrayInfo>();
            Shader shader = Shader.Find("FailCake/VMF/VMFLit") ??
                            throw new UnityException("Shader 'FailCake/VMF/VMFLit' not found!");

            int offset = 0;
            foreach (KeyValuePair<MaterialType, List<List<string>>> group in groups)
            {
                MaterialType type = group.Key;
                List<List<string>> batches = group.Value;

                for (int i = 0; i < batches.Count; i++)
                {
                    List<string> batch = batches[i];
                    if (batch.Count == 0) continue;

                    Texture2DArray textures = null;
                    if (type < MaterialType.CUSTOM) textures = VMFTextures.CreateTextureArray(ctx, type, i, batch);

                    Material overrideMaterial = VMFTextures.UploadTextures(textures, batch,
                        i + offset, mappings);

                    Material material = VMFTextures.CreateMaterial(ctx, type, i, shader,
                        textures, overrideMaterial);

                    materials.Add(material);
                }

                offset += batches.Count;
            }

            return mappings;
        }

        public static Dictionary<MaterialType, List<List<string>>> BatchMaterials(
            Dictionary<MaterialType, List<string>> groups) {
            if (groups == null || groups.Count == 0) return null;

            Dictionary<MaterialType, List<List<string>>> batches = new Dictionary<MaterialType, List<List<string>>>();
            foreach (KeyValuePair<MaterialType, List<string>> entry in groups)
            {
                List<List<string>> list = VMFTextures.SplitBatches(entry.Value);
                batches[entry.Key] = list;
            }

            return batches;
        }

        private static List<List<string>> SplitBatches(List<string> materials) {
            List<List<string>> batches = new List<List<string>>();
            List<string> batch = new List<string>();

            foreach (string material in materials)
                if (batch.Count < VMFTextures.MAX_TEXTURES_PER_ARRAY)
                    batch.Add(material);
                else
                {
                    if (batch.Count > 0)
                    {
                        batches.Add(batch);
                        batch = new List<string>();
                    }

                    batch.Add(material);
                }

            if (batch.Count > 0) batches.Add(batch);
            return batches;
        }

        public static Dictionary<MaterialType, List<string>> GroupMaterials(IEnumerable<string> materials) {
            if (materials == null) return null;

            Dictionary<MaterialType, List<string>> groups = new Dictionary<MaterialType, List<string>>();
            HashSet<string> done = new HashSet<string>();

            int customCount = 0;
            foreach (string material in materials)
            {
                if (string.IsNullOrEmpty(material)) continue;
                if (material == "__IGNORE__") continue;

                if (!done.Add(material)) continue;

                if (VMFImporter.Settings.HasMaterialOverride(material))
                {
                    groups.Add(MaterialType.CUSTOM + customCount,
                        new List<string> { material }); // Allow additional custom material override
                    customCount++;
                    continue;
                }

                Texture2D texture = VMFTextures.GetTexture(material);
                if (!texture) continue;

                MaterialType type = VMFTextures.IsTransparent(texture) ? MaterialType.TRANSPARENT : MaterialType.OPAQUE;
                if (!groups.TryGetValue(type, out List<string> list))
                {
                    list = new List<string>();
                    groups[type] = list;
                }

                groups[type].Add(material);
            }

            return groups;
        }

        #region PRIVATE

        private static Texture2DArray CreateTextureArray(AssetImportContext ctx, MaterialType type, int index, List<string> batch) {
            Texture2DArray textures = new Texture2DArray(VMFTextures.TEXTURE_ARRAY_SIZE, VMFTextures.TEXTURE_ARRAY_SIZE, batch.Count,
                TextureFormat.DXT5, false, false) {
                name = $"{type}_TextureArray_{index}",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat
            };

            ctx.AddObjectToAsset(textures.name, textures);
            return textures;
        }

        private static Material CreateMaterial(AssetImportContext ctx, MaterialType type, int index, Shader shader, Texture2DArray textures, Material overrideMaterial) {
            Material material;

            if (overrideMaterial)
                material = new Material(overrideMaterial) {
                    parent = overrideMaterial,
                    name = $"{type}_OverrideMaterial_{index}"
                };
            else
            {
                material = new Material(shader) {
                    name = $"{type}_Material_{index}"
                };

                VMFTextures.SetupMaterial(material, type);
            }


            if (!overrideMaterial && material.HasTexture(VMFTextures.MAIN_TEXTURE)) material.SetTexture(VMFTextures.MAIN_TEXTURE, textures);

            ctx.AddObjectToAsset(material.name, material);
            return material;
        }

        private static Material UploadTextures(Texture2DArray textures, List<string> batch, int index, Dictionary<string, TextureArrayInfo> mappings) {
            Material overrideMaterial = null;

            for (int i = 0; i < batch.Count; i++)
            {
                string material = batch[i];
                if (string.IsNullOrEmpty(material)) continue;

                if (mappings.ContainsKey(material)) continue;

                if (textures)
                {
                    Texture2D texture = VMFTextures.GetTexture(material);
                    if (!texture) continue;

                    Texture2D resized = VMFTextures.Resize(texture, VMFTextures.TEXTURE_ARRAY_SIZE, VMFTextures.TEXTURE_ARRAY_SIZE);

                    EditorUtility.CompressTexture(resized, TextureFormat.DXT5,
                        TextureCompressionQuality.Fast);
                    Graphics.CopyTexture(resized, 0, 0, textures, i, 0);

                    if (texture != resized) Object.DestroyImmediate(resized);
                }

                mappings[material] = new TextureArrayInfo {
                    arrayIndex = index,
                    textureIndex = i
                };

                if (VMFImporter.Settings && !overrideMaterial) overrideMaterial = VMFImporter.Settings.GetMaterialOverride(material);
            }

            return overrideMaterial;
        }

        private static Texture2D Resize(Texture2D source, int width, int height) {
            if (!source) return null;

            Texture2D resized = new Texture2D(width, height, TextureFormat.RGBA32, false);

            RenderTexture rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            RenderTexture old = RenderTexture.active;

            Graphics.Blit(source, rt);
            RenderTexture.active = rt;

            resized.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            resized.Apply();

            // Clean up
            RenderTexture.active = old;
            RenderTexture.ReleaseTemporary(rt);

            return resized;
        }

        private static void SetupMaterial(Material material, MaterialType type) {
            if (type == MaterialType.TRANSPARENT)
            {
                material.EnableKeyword("_ALPHATEST_ON");
                material.SetFloat(VMFTextures.CLIP, 0.015F);
            }
            else
            {
                material.DisableKeyword("_ALPHATEST_ON");
                material.SetFloat(VMFTextures.CLIP, 0F);
            }

            material.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            material.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");

            material.SetFloat(VMFTextures.SPECULAR_HIGHLIGHTS, 0);
            material.SetFloat(VMFTextures.ENVIRONMENT_REFLECTIONS, 0);
            material.SetFloat(VMFTextures.GLOSSY_REFLECTIONS, 0);
        }

        private static bool IsTransparent(Texture2D texture) {
            return texture.format == TextureFormat.RGBA32 ||
                   texture.format == TextureFormat.ARGB32 ||
                   texture.format == TextureFormat.RGBA4444 ||
                   texture.format == TextureFormat.ARGB4444 ||
                   texture.alphaIsTransparency;
        }

        #endregion
    }
    #endif
}