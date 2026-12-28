#region

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor;
#endif

#endregion

namespace FailCake.VMF
{
    #if UNITY_EDITOR

    internal static class VMFMesh
    {
        public static Matrix4x4 GetTransform() {
            return Matrix4x4.TRS(
                Vector3.zero,
                Quaternion.Euler(-90, 0, 180),
                new Vector3(-0.022F, 0.022F, 0.022F)
            );
        }

        public static Mesh GenerateMesh(Dictionary<string, List<VMFSide>> groups, Dictionary<string, TextureArrayInfo> textures) {
            if (groups is not { Count: > 0 })
            {
                Debug.LogWarning("No materials to generate the mesh");
                return null;
            }

            Dictionary<int, List<VMFSide>> submeshes = new Dictionary<int, List<VMFSide>>();

            // Process materials --------------------------------
            if (textures?.Count > 0)
                foreach (KeyValuePair<string, List<VMFSide>> entry in groups)
                {
                    string name = entry.Key;
                    if (!textures.TryGetValue(name, out TextureArrayInfo info))
                    {
                        Debug.LogWarning($"Material '{name}' has no texture, skipping");
                        continue;
                    }

                    int index = info.arrayIndex;
                    if (!submeshes.TryGetValue(index, out List<VMFSide> sides))
                    {
                        sides = new List<VMFSide>();
                        submeshes[index] = sides;
                    }

                    foreach (VMFSide side in entry.Value){
                        if (side == null) continue;

                        side.textureIndex = info.textureIndex;
                        side.materialIndex = info.arrayIndex;
                        sides.Add(side);
                    }
                }
            else
            {
                submeshes[0] = new List<VMFSide>();

                foreach (KeyValuePair<string, List<VMFSide>> entry in groups)
                    if (entry.Value != null)
                        submeshes[0].AddRange(entry.Value);
            }
            // -------------

            if (submeshes.Count == 0)
            {
                Debug.LogWarning("No submeshes created");
                return null;
            }

            return VMFMesh.CombineMeshes(submeshes);
        }

        #region PRIVATE

        private static Mesh CombineMeshes(Dictionary<int, List<VMFSide>> submeshes) {
            List<CombineInstance> instances = new List<CombineInstance>();
            List<int> indices = new List<int>(submeshes.Keys);
            indices.Sort();

            Matrix4x4 transform = VMFMesh.GetTransform();

            foreach (int index in indices)
            {
                List<VMFSide> sides = submeshes[index];
                if (sides is not { Count: > 0 })
                {
                    Debug.LogWarning($"Material #{index} has no sides");
                    continue;
                }

                try
                {
                    Mesh submesh = VMFMesh.CreateSubmesh(sides);

                    if (submesh?.vertexCount > 0) {
                        instances.Add(new CombineInstance {
                            mesh = submesh,
                            transform = transform
                        });
                    } else
                        Debug.LogWarning($"Invalid submesh on material #{index}");
                }
                catch (Exception ex)
                {
                    Debug.LogError($"Error creating submesh on material #{index}: {ex.Message}");
                }
            }

            if (instances.Count == 0)
            {
                Debug.LogWarning("No submeshes to combine");
                return null;
            }

            try
            {
                Mesh combined = new Mesh {
                    name = "vmf_combined_mesh",
                    indexFormat = IndexFormat.UInt32
                };

                combined.CombineMeshes(instances.ToArray(), false, true);
                combined.RecalculateBounds();
                combined.Optimize();

                MeshUtility.SetMeshCompression(combined, ModelImporterMeshCompression.High);
                return combined;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error combining meshes: {ex.Message}");
                return null;
            }
        }

        private static Mesh CreateSubmesh(List<VMFSide> sides) {
            if (sides is not { Count: > 0 }) return null;

            List<Vector3> vertices = new List<Vector3>();
            List<Vector3> normals = new List<Vector3>();
            List<Vector4> uvs = new List<Vector4>();
            List<int> triangles = new List<int>();

            int offset = 0;
            foreach (VMFSide side in sides)
            {
                if (side?.vertices == null || side.vertices.Count < 3)
                {
                    Debug.LogWarning($"Side '{side?.material ?? "unknown"}' needs at least 3 vertices, skipping");
                    continue;
                }

                try
                {
                    foreach (Vertex vert in side.vertices){
                        if (vert == null) continue;

                        vertices.Add(vert.position);
                        normals.Add(vert.normal);
                        uvs.Add(new Vector4(vert.uv.x, vert.uv.y, side.materialIndex, side.textureIndex));
                    }

                    List<int> indices = side.GetTriangles();
                    foreach (int index in indices) triangles.Add(offset + index);

                    offset = vertices.Count;
                }
                catch (Exception ex)
                {
                    Debug.LogError($"Error adding side '{side?.material ?? "unknown"}': {ex.Message}");
                }
            }

            if (vertices.Count == 0) return null;

            try
            {
                Mesh mesh = new Mesh {
                    name = "vmf_submesh",
                    indexFormat = IndexFormat.UInt32
                };

                mesh.SetVertices(vertices);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uvs);
                mesh.SetTriangles(triangles, 0);
                mesh.Optimize();

                return mesh;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error creating submesh: {ex.Message}");
                return null;
            }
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