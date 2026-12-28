#region

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityMeshSimplifier;
using System.Linq;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.AssetImporters;
#endif

#endregion

namespace FailCake.VMF
{
    #if UNITY_EDITOR
    [ScriptedImporter(1, "vmf")]
    public class VMFImporter : ScriptedImporter
    {
        [Header("Settings"), Tooltip("Generate material data for footsteps")]
        public bool GenerateMaterialData;

        public bool GenerateTextures = true;

        public bool GenerateEntities = true;

        public bool GenerateUVLightmap;

        public bool GenerateColliders;

        public bool IsReadable = true;

        [Range(0, 1)]
        public float Quality = 1F;

        public static VMFSettings Settings;

        #region PRIVATE

        private VMFWorld _vmfWorld;

        #endregion

        private static void LoadSettings() {
            const string path = "Assets/VMFImporterSettings.asset";
            VMFImporter.Settings = AssetDatabase.LoadAssetAtPath<VMFSettings>(path)
                                   ?? ScriptableObject.CreateInstance<VMFSettings>();

            if (!AssetDatabase.Contains(VMFImporter.Settings)) AssetDatabase.CreateAsset(VMFImporter.Settings, path);

            VMFImporter.Settings.Init();
            VMFTextures.Init();
        }

        public override void OnImportAsset(AssetImportContext ctx) {
            try
            {
                VMFImporter.LoadSettings();

                if (!this.ReadAsset(out List<VMFDataBlock> blocks))
                {
                    Debug.LogError($"Failed to read VMF '{ctx.assetPath}'");
                    return;
                }

                GameObject root = new GameObject(ctx.assetPath);

                ctx.AddObjectToAsset(root.name, root);
                ctx.SetMainObject(root);

                // LOAD WORLD ----
                this._vmfWorld = new VMFWorld(blocks);
                if (this.GenerateTextures) this._vmfWorld.LoadTextures(this.GenerateEntities);
                // --------------------------
                
                // WORLD SOLIDS
                List<VMFSolid> worldSolids = this.ParseSolids(this._vmfWorld.GetSolids());
                // --------------------------

                // ENTITY SOLIDS
                List<VMFSolid> entitySolids = this.GenerateEntities ? this.ParseSolids(this._vmfWorld.GetEntitySolids()) : null;
                // --------------------------

                // GENERATE TEXTURES
                Dictionary<string, TextureArrayInfo> textures = null;
                List<Material> materials = new List<Material>();

                if (this.GenerateTextures) textures = this.CreateTextureArrays(ctx, worldSolids, entitySolids, ref materials);
                // --------------------------

                // GENERATE SOLIDS
                if (worldSolids?.Count > 0) this.CreateWorld(ctx, root, worldSolids, textures, materials);
                if (entitySolids?.Count > 0) this.CreateEntitySolids(ctx, root, entitySolids, textures, materials);
                // --------------------------

                // GENERATE COLLIDERS
                if (worldSolids?.Count > 0) this.CreateColliders(worldSolids, root);
                // --------------------------

                // GENERATE ENTITIES
                this.CreateEntities(root);
                // --------------------------
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error importing VMF '{ctx.assetPath}': {ex.Message}");
                throw;
            }
            finally
            {
                VMFTextures.Shutdown();
            }
        }

        private void CreateWorld(AssetImportContext ctx, GameObject root, List<VMFSolid> solids, Dictionary<string, TextureArrayInfo> textures, List<Material> materials) {
            GameObject world = new GameObject("world");
            world.transform.SetParent(root.transform, false);

            Dictionary<string, List<VMFSide>> groups = this.GroupByMaterial(solids);
            if (groups?.Count > 0) this.GenerateModel(ctx, world, groups, textures, materials);
        }

        private void CreateEntitySolids(AssetImportContext ctx, GameObject root, List<VMFSolid> solids, Dictionary<string, TextureArrayInfo> textures, List<Material> materials) {
            Dictionary<string, List<VMFSolid>> entities = this.GroupByName(solids);

            foreach (KeyValuePair<string, List<VMFSolid>> entity in entities)
            {
                GameObject obj = new GameObject(entity.Key);
                obj.transform.SetParent(root.transform, false);

                Dictionary<string, List<VMFSide>> groups = this.GroupByMaterial(entity.Value);
                if (groups?.Count > 0) this.GenerateModel(ctx, obj, groups, textures, materials);
            }
        }

        private Dictionary<string, List<VMFSolid>> GroupByName(List<VMFSolid> solids) {
            Dictionary<string, List<VMFSolid>> groups = new Dictionary<string, List<VMFSolid>>();

            foreach (VMFSolid solid in solids)
            {
                if (string.IsNullOrEmpty(solid.id)) continue;

                if (!groups.TryGetValue(solid.id, out List<VMFSolid> list))
                {
                    list = new List<VMFSolid>();
                    groups[solid.id] = list;
                }

                list.Add(solid);
            }

            return groups;
        }

        private bool ReadAsset(out List<VMFDataBlock> blocks) {
            blocks = new List<VMFDataBlock>();

            try
            {
                using StreamReader reader = new StreamReader(File.OpenRead(this.assetPath));
                while (!reader.EndOfStream)
                {
                    VMFDataBlock block = VMFReader.Read(reader);
                    if (block == null) continue;

                    blocks.Add(block);
                }

                return blocks.Count > 0;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error reading VMF '{this.assetPath}': {ex.Message}");
                return false;
            }
        }

        #region COLLISIONS

        private void CreateColliders(List<VMFSolid> solids, GameObject root) {
            if (!this.GenerateColliders || solids is not { Count: > 0 }) return;

            bool useMaterials = this.GenerateMaterialData && this.GenerateTextures;

            GameObject parent = new GameObject("func_colliders");
            parent.transform.SetParent(root.transform, false);
            parent.isStatic = true;

            List<ColliderBox> boxes = new List<ColliderBox>();
            List<(OrientedBox box, string material)> rotated = new List<(OrientedBox, string)>();

            foreach (VMFSolid solid in solids)
            {
                string material = useMaterials ? this.GetMainMaterial(solid) : "default";
                if (string.IsNullOrEmpty(material)) material = "default";

                if (this.IsBox(solid, out OrientedBox box) && box.IsRotated)
                {
                    if (this.IsValid(box)) rotated.Add((box, material));
                    continue;
                }

                Bounds? bounds = this.GetBounds(solid);
                if (!bounds.HasValue || !this.IsValid(bounds.Value)) continue;

                boxes.Add(new ColliderBox(bounds.Value, material));
            }

            List<ColliderBox> merged = this.MergeColliders(boxes);

            int id = 0;
            foreach (ColliderBox entry in merged) this.CreateCollider(entry, id++, parent);
            foreach (var entry in rotated) this.CreateCollider(entry.box, entry.material, id++, parent);
        }

        private List<ColliderBox> MergeColliders(List<ColliderBox> colliders) {
            List<ColliderBox> merged = new List<ColliderBox>();
            foreach (IGrouping<string, ColliderBox> group in colliders.GroupBy(x => x.material))
            {
                List<Bounds> boxes = group.Select(x => x.bounds).ToList();
                VMFImporter.MergeBoxes(boxes);
                foreach (Bounds box in boxes) merged.Add(new ColliderBox(box, group.Key));
            }
            return merged;
        }

        private static void MergeBoxes(List<Bounds> boxes) {
            int i = 0;
            while (i < boxes.Count)
            {
                bool merged = false;
                for (int j = i + 1; j < boxes.Count; j++)
                {
                    if (!VMFImporter.CanMerge(boxes[i], boxes[j], out Bounds box)) continue;

                    boxes[i] = box;
                    boxes.RemoveAt(j);

                    merged = true;
                    break;
                }

                if (!merged) i++;
            }
        }

        private static bool CanMerge(Bounds a, Bounds b, out Bounds merged) {
            const float extr = 0.001F;

            if (VMFImporter.Contains(a, b, extr)) { merged = a; return true; }
            if (VMFImporter.Contains(b, a, extr)) { merged = b; return true; }

            for (int axis = 0; axis < 3; axis++)
            {
                int ax1 = (axis + 1) % 3;
                int ax2 = (axis + 2) % 3;

                if (Mathf.Abs(a.min[ax1] - b.min[ax1]) > extr) continue;
                if (Mathf.Abs(a.max[ax1] - b.max[ax1]) > extr) continue;
                if (Mathf.Abs(a.min[ax2] - b.min[ax2]) > extr) continue;
                if (Mathf.Abs(a.max[ax2] - b.max[ax2]) > extr) continue;

                if (a.max[axis] < b.min[axis] - extr) continue;
                if (b.max[axis] < a.min[axis] - extr) continue;

                Vector3 min = Vector3.Min(a.min, b.min);
                Vector3 max = Vector3.Max(a.max, b.max);
                merged = new Bounds((min + max) * 0.5F, max - min);
                return true;
            }

            merged = default;
            return false;
        }

        private static bool Contains(Bounds outer, Bounds inner, float extr) {
            return outer.min.x <= inner.min.x + extr && outer.max.x >= inner.max.x - extr
                && outer.min.y <= inner.min.y + extr && outer.max.y >= inner.max.y - extr
                && outer.min.z <= inner.min.z + extr && outer.max.z >= inner.max.z - extr;
        }

        private Bounds? GetBounds(VMFSolid solid) {
            if (solid?.sides == null || solid.sides.Count == 0) return null;

            Matrix4x4 transform = VMFMesh.GetTransform();
            Vector3 min = Vector3.positiveInfinity;
            Vector3 max = Vector3.negativeInfinity;
            bool found = false;

            foreach (VMFSide side in solid.sides)
            {
                if (side?.vertices == null) continue;

                foreach (Vertex vert in side.vertices)
                {
                    if (vert == null) continue;

                    Vector3 pos = transform.MultiplyPoint3x4(vert.position);
                    min = Vector3.Min(min, pos);
                    max = Vector3.Max(max, pos);
                    found = true;
                }
            }

            if (!found) return null;
            return new Bounds((min + max) * 0.5F, max - min);
        }

        private bool IsValid(Bounds bounds) {
            return bounds.size is { x: >= 0.01F, y: >= 0.01F, z: >= 0.01F };
        }

        private void CreateCollider(ColliderBox data, int id, GameObject parent) {
            GameObject obj = new GameObject($"collider_{id}");

            int layer = LayerMask.NameToLayer(VMFImporter.Settings.collisionMask);
            if (layer != -1) obj.layer = layer;

            obj.transform.SetParent(parent.transform, false);
            obj.transform.position = data.bounds.center;
            obj.isStatic = true;

            BoxCollider collider = obj.AddComponent<BoxCollider>();
            collider.center = Vector3.zero;
            collider.size = data.bounds.size;

            this.AddMaterial(obj, data.material);
        }

        private void CreateCollider(OrientedBox box, string material, int id, GameObject parent) {
            GameObject obj = new GameObject($"collider_{id}");

            int layer = LayerMask.NameToLayer(VMFImporter.Settings.collisionMask);
            if (layer != -1) obj.layer = layer;

            obj.transform.SetParent(parent.transform, false);
            obj.transform.localPosition = box.center;
            obj.transform.localRotation = box.rotation;
            obj.isStatic = true;

            BoxCollider collider = obj.AddComponent<BoxCollider>();
            collider.center = Vector3.zero;
            collider.size = box.size;

            this.AddMaterial(obj, material);
        }

        private bool IsValid(OrientedBox box) {
            return box.size is { x: >= 0.01F, y: >= 0.01F, z: >= 0.01F };
        }

        private bool IsBox(VMFSolid solid, out OrientedBox box) {
            box = default;
            if (solid?.sides is not { Count: >= 3 }) return false;

            Matrix4x4 transform = VMFMesh.GetTransform();

            List<Vector3> corners = new List<Vector3>();
            List<Vector3> axes = new List<Vector3>();

            foreach (VMFSide side in solid.sides)
            {
                if (side == null || side.isDisplacement || side.vertices is not { Count: >= 3 }) return false;

                Vector3 normal = VMFImporter.GetNormal(side, transform);
                if (normal == Vector3.zero) return false;

                VMFImporter.AddAxis(axes, normal);

                foreach (Vertex vert in side.vertices)
                {
                    if (vert == null) continue;
                    VMFImporter.AddCorner(corners, transform.MultiplyPoint3x4(vert.position));
                }
            }

            if (corners.Count != 8 || axes.Count != 3) return false;
            if (!VMFImporter.IsOrthogonal(axes[0], axes[1], axes[2])) return false;

            Quaternion rotation = Quaternion.LookRotation(axes[2], axes[1]);

            Vector3 right = rotation * Vector3.right;
            Vector3 up = rotation * Vector3.up;
            Vector3 forward = rotation * Vector3.forward;

            Vector3 min = Vector3.positiveInfinity;
            Vector3 max = Vector3.negativeInfinity;

            foreach (Vector3 corner in corners)
            {
                Vector3 pos = new Vector3(Vector3.Dot(corner, right), Vector3.Dot(corner, up), Vector3.Dot(corner, forward));
                min = Vector3.Min(min, pos);
                max = Vector3.Max(max, pos);
            }

            const float tol = 0.001F;
            foreach (Vector3 corner in corners)
            {
                float r = Vector3.Dot(corner, right);
                float u = Vector3.Dot(corner, up);
                float f = Vector3.Dot(corner, forward);

                bool onR = Mathf.Abs(r - min.x) <= tol || Mathf.Abs(r - max.x) <= tol;
                bool onU = Mathf.Abs(u - min.y) <= tol || Mathf.Abs(u - max.y) <= tol;
                bool onF = Mathf.Abs(f - min.z) <= tol || Mathf.Abs(f - max.z) <= tol;

                if (!onR || !onU || !onF) return false;
            }

            Vector3 center = (min + max) * 0.5F;
            box = new OrientedBox(right * center.x + up * center.y + forward * center.z, max - min, rotation);
            return true;
        }

        private static Vector3 GetNormal(VMFSide side, Matrix4x4 transform) {
            List<Vector3> points = new List<Vector3>();
            foreach (Vertex vert in side.vertices)
            {
                if (vert == null) continue;
                VMFImporter.AddCorner(points, transform.MultiplyPoint3x4(vert.position));
            }

            if (points.Count < 3) return Vector3.zero;

            Vector3 normal = Vector3.zero;
            for (int i = 0; i < points.Count; i++)
            {
                Vector3 current = points[i];
                Vector3 next = points[(i + 1) % points.Count];

                normal.x += (current.y - next.y) * (current.z + next.z);
                normal.y += (current.z - next.z) * (current.x + next.x);
                normal.z += (current.x - next.x) * (current.y + next.y);
            }

            return normal.sqrMagnitude > 1e-10F ? normal.normalized : Vector3.zero;
        }

        private static void AddAxis(List<Vector3> axes, Vector3 normal) {
            foreach (Vector3 axis in axes)
                if (Mathf.Abs(Vector3.Dot(axis, normal)) > 0.999F) return;

            axes.Add(normal);
        }

        private static void AddCorner(List<Vector3> corners, Vector3 pos) {
            foreach (Vector3 corner in corners)
                if ((corner - pos).sqrMagnitude < 1e-8F) return;

            corners.Add(pos);
        }

        private static bool IsOrthogonal(Vector3 a, Vector3 b, Vector3 c) {
            const float tol = 0.02F;
            return Mathf.Abs(Vector3.Dot(a, b)) < tol
                && Mathf.Abs(Vector3.Dot(b, c)) < tol
                && Mathf.Abs(Vector3.Dot(a, c)) < tol;
        }

        private static bool IsAligned(Vector3 v) {
            const float tol = 0.001F;
            int alignedAxes = 0;

            if (Mathf.Abs(Mathf.Abs(v.x) - 1F) < tol) alignedAxes++;
            else if (Mathf.Abs(v.x) > tol) return false;

            if (Mathf.Abs(Mathf.Abs(v.y) - 1F) < tol) alignedAxes++;
            else if (Mathf.Abs(v.y) > tol) return false;

            if (Mathf.Abs(Mathf.Abs(v.z) - 1F) < tol) alignedAxes++;
            else if (Mathf.Abs(v.z) > tol) return false;

            return alignedAxes == 1;
        }

        private readonly struct ColliderBox
        {
            public readonly Bounds bounds;
            public readonly string material;

            public ColliderBox(Bounds bounds, string material) {
                this.bounds = bounds;
                this.material = material;
            }
        }

        private readonly struct OrientedBox {
            public readonly Vector3 center;
            public readonly Vector3 size;
            public readonly Quaternion rotation;

            public OrientedBox(Vector3 center, Vector3 size, Quaternion rotation) {
                this.center = center;
                this.size = size;
                this.rotation = rotation;
            }

            public bool IsRotated => !(VMFImporter.IsAligned(this.rotation * Vector3.right)
                  && VMFImporter.IsAligned(this.rotation * Vector3.up)
                  && VMFImporter.IsAligned(this.rotation * Vector3.forward));
        }

        private void AddMaterial(GameObject obj, string material) {
            if (string.IsNullOrEmpty(material) || material == "default") return;

            if (material.Contains("LAYER_TEXTURE", StringComparison.OrdinalIgnoreCase))
            {
                VMFLayerMaterial mat = obj.AddComponent<VMFLayerMaterial>();
                mat.layer = VMFUtils.GetLayer(material);
            }
            else
            {
                VMFBoxMaterial mat = obj.AddComponent<VMFBoxMaterial>();
                mat.materialType = VMFMaterials.GetMaterial(material);
            }
        }

        private string GetMainMaterial(VMFSolid solid) {
            if (solid?.sides == null || solid.sides.Count == 0) return null;

            var sides = solid.sides
                .Where(side =>!side.isTool && !string.IsNullOrEmpty(side.material) &&
                    (!VMFImporter.Settings.HasMaterialOverride(side.material) || side.material.Contains("LAYER_TEXTURE", StringComparison.OrdinalIgnoreCase))
                );

            if (!sides.Any()) return null;

            var top = sides.GroupBy(side => side.material)
                .Select(g => new { Material = g.Key, Count = g.Count() })
                .OrderByDescending(x => x.Count)
                .FirstOrDefault();

            return top?.Material;
        }

        #endregion

        #region ENTITIES

        private void CreateEntities(GameObject root) {
            if (!this.GenerateEntities) return;

            List<VMFDataBlock> entities = this._vmfWorld.GetEntities();
            if (entities is not { Count: > 0 }) return;

            Dictionary<string, GameObject> overrides = VMFImporter.Settings.GetEntityOverrides();
            Matrix4x4 mtx = VMFMesh.GetTransform();

            foreach (VMFDataBlock entity in entities)
                this.CreateEntity(entity, overrides, mtx, root);
        }

        private bool CreateEntity(VMFDataBlock entity, Dictionary<string, GameObject> overrides, Matrix4x4 mtx, GameObject root) {
            string classname = entity.Get("classname") as string;

            if (string.IsNullOrEmpty(classname)) return false;
            if (classname.StartsWith("func_", StringComparison.OrdinalIgnoreCase)) return false;

            string id = entity.Get("id") as string;
            if (string.IsNullOrEmpty(id))
            {
                Debug.LogWarning($"Entity of type '{classname}' no ID, skipping");
                return false;
            }

            string origin = entity.Get("origin") as string;
            if (string.IsNullOrEmpty(origin))
            {
                Debug.LogWarning($"Entity '{classname}' -> '{id}' no origin, skipping");
                return false;
            }

            try
            {
                GameObject obj = this.CreateEntityObject(classname, id, overrides);
                if (!obj) return false;

                obj.transform.SetParent(root.transform, false);
                obj.transform.localPosition = mtx.MultiplyPoint3x4(VMFUtils.ParseVector(origin));
                obj.transform.localRotation = Quaternion.identity;

                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error creating entity '{classname}' -> '{id}': {ex.Message}");
                return false;
            }
        }

        private GameObject CreateEntityObject(string classname, string id, Dictionary<string, GameObject> overrides) {
            string name = $"{classname}_{id}";
            if (!overrides.TryGetValue(classname, out GameObject prefab)) return new GameObject(name);

            GameObject obj = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            if (!obj) return null;

            obj.name = name;
            return obj;
        }

        private List<VMFSolid> ParseSolids(List<VMFDataBlock> blocks) {
            if (blocks is not { Count: > 0 }) return null;

            List<VMFSolid> solids = new List<VMFSolid>();
            foreach (VMFDataBlock block in blocks)
                try
                {
                    VMFSolid solid = this.ParseSolid(block);
                    if (solid != null) solids.Add(solid);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"Error parsing solid: {ex.Message}");
                }

            return solids.Count > 0 ? solids : null;
        }

        private VMFSolid ParseSolid(VMFDataBlock block) {
            if (block == null) return null;
            VMFSolid solid = new VMFSolid { id = block.id };

            try
            {
                if (solid.AddSides(block, this.GenerateTextures) && solid.sides?.Count > 0) return solid;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error adding sides on solid '{solid.id}': {ex.Message}");
            }

            return null;
        }

        private void GenerateModel(AssetImportContext ctx, GameObject obj, Dictionary<string, List<VMFSide>> groups, Dictionary<string, TextureArrayInfo> textures = null, List<Material> sharedMaterials = null) {
            if (groups is not { Count: > 0 }) return;

            try
            {
                VMFMaterials vmfMaterials = null;
                if (this.GenerateTextures && this.GenerateMaterialData) vmfMaterials = obj.AddComponent<VMFMaterials>();

                List<Material> materials = null;
                if (this.GenerateTextures) materials = sharedMaterials?.Count > 0 ? sharedMaterials : new List<Material>();

                Mesh combined;
                if (this.GenerateTextures && textures != null)
                {
                    combined = VMFMesh.GenerateMesh(groups, textures);

                    if (vmfMaterials) this.FillMaterials(vmfMaterials, groups, textures);
                    if (materials != null && combined) materials = this.GetSubmeshMaterials(sharedMaterials, groups, textures);
                }
                else
                    combined = VMFMesh.GenerateMesh(groups, null);

                if (!combined)
                {
                    Debug.LogError($"Failed to generate mesh '{obj.name}'");
                    return;
                }

                Mesh mesh = this.Simplify(combined);
                mesh.name = "default";
                
                if(this.GenerateUVLightmap) Unwrapping.GenerateSecondaryUVSet(mesh);

                ctx.AddObjectToAsset(mesh.name, mesh);
                this.SetupMesh(obj, mesh, materials, vmfMaterials);

                mesh.UploadMeshData(!this.IsReadable);
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error generating model '{obj.name}': {ex.Message}");
            }
        }

        private Mesh Simplify(Mesh mesh) {
            try
            {
                MeshSimplifier simplifier = new MeshSimplifier();
                simplifier.Initialize(mesh);
                simplifier.SimplifyMesh(this.Quality);

                return simplifier.ToMesh();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"Failed to simplify mesh -> {ex.Message}");
                return mesh;
            }
        }

        private void SetupMesh(GameObject obj, Mesh mesh, List<Material> materials, VMFMaterials vmfMaterials) {
            MeshFilter filter = obj.AddComponent<MeshFilter>();
            filter.mesh = mesh;

            if (!this.GenerateTextures || materials == null) return;

            MeshRenderer renderer = obj.AddComponent<MeshRenderer>();
            renderer.materials = materials.ToArray();
            renderer.staticShadowCaster = true;

            if (!vmfMaterials) return;

            vmfMaterials.meshFilter = filter;
            EditorUtility.SetDirty(vmfMaterials);
        }

        private Dictionary<string, List<VMFSide>> GroupByMaterial(List<VMFSolid> solids) {
            Dictionary<string, List<VMFSide>> groups = new Dictionary<string, List<VMFSide>>();
            if (solids == null || solids.Count == 0) return null;

            foreach (VMFSolid solid in solids)
            {
                foreach (VMFSide side in solid.sides)
                {
                    if (side.isTool) continue;

                    string material = this.GenerateTextures ? side.material : "__IGNORE__";

                    if (string.IsNullOrEmpty(material)) continue;
                    if (!groups.TryGetValue(material, out List<VMFSide> list))
                    {
                        list = new List<VMFSide>();
                        groups[material] = list;
                    }

                    list.Add(side);
                }
            }

            return groups.Count > 0 ? groups : null;
        }

        private Dictionary<string, TextureArrayInfo> CreateTextureArrays(AssetImportContext ctx, List<VMFSolid> worldSolids, List<VMFSolid> entitySolids, ref List<Material> sharedMaterials) {
            HashSet<string> materials = new HashSet<string>();

            if (worldSolids?.Count > 0)
            {
                Dictionary<string, List<VMFSide>> world = this.GroupByMaterial(worldSolids);
                if (world != null)
                    foreach (string material in world.Keys)
                        materials.Add(material);
            }

            if (entitySolids?.Count > 0)
            {
                Dictionary<string, List<VMFSide>> entities = this.GroupByMaterial(entitySolids);
                if (entities != null)
                    foreach (string material in entities.Keys)
                        materials.Add(material);
            }

            if (materials.Count == 0) return new Dictionary<string, TextureArrayInfo>();

            Dictionary<MaterialType, List<string>> groups = VMFTextures.GroupMaterials(materials);
            Dictionary<MaterialType, List<List<string>>> batches = VMFTextures.BatchMaterials(groups);

            return VMFTextures.CreateTextureArrays(ctx, batches, ref sharedMaterials);
        }

        private void FillMaterials(VMFMaterials vmfMaterials, Dictionary<string, List<VMFSide>> groups, Dictionary<string, TextureArrayInfo> textures) {
            foreach (KeyValuePair<string, List<VMFSide>> group in groups)
            {
                string name = group.Key;
                if (textures.TryGetValue(name, out TextureArrayInfo info))
                {
                    VMFMaterial type = VMFMaterials.GetMaterial(name);

                    byte arrayIndex = (byte)info.arrayIndex;
                    byte textureIndex = (byte)info.textureIndex;

                    if (!vmfMaterials.materialDictionary.TryGetValue(arrayIndex, out SerializedDictionary<byte, VMFMaterial> types)) {
                        types = new SerializedDictionary<byte, VMFMaterial>();
                        vmfMaterials.materialDictionary[arrayIndex] = types;
                    }

                    types[textureIndex] = type;
                }
            }
        }

        private List<Material> GetSubmeshMaterials(List<Material> materials, Dictionary<string, List<VMFSide>> groups, Dictionary<string, TextureArrayInfo> textures) {
            Dictionary<int, Material> used = new Dictionary<int, Material>();
            foreach (KeyValuePair<string, List<VMFSide>> group in groups)
            {
                string name = group.Key;
                if (textures.TryGetValue(name, out TextureArrayInfo info))
                {
                    int index = info.arrayIndex;
                    if (index < materials.Count && !used.ContainsKey(index)) used[index] = materials[index];
                }
            }

            List<Material> result = new List<Material>();
            List<int> indices = new List<int>(used.Keys);
            indices.Sort();

            foreach (int index in indices) result.Add(used[index]);
            return result;
        }

        #endregion
    }
    #endif
}

/*# MIT License Copyright (c) 2026 FailCake

# Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the
# "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish,
# distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to
# the following conditions:
#
# The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.
#
# THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
# MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR
# ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
# SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.*/