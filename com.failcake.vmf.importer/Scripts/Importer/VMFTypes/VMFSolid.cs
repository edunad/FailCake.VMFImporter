#region

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

#endregion

namespace FailCake.VMF
{
    #if UNITY_EDITOR
    internal class VMFSolid
    {
        public string id;
        public List<VMFSide> sides = new List<VMFSide>();

        public bool AddSides(VMFDataBlock block, bool generateTextures) {
            if (block == null)
            {
                Debug.LogWarning($"Solid '{this.id}' has no data");
                return false;
            }

            VMFDataBlock[] blocks = block.GetBlocks("side");
            if (blocks.Length == 0)
            {
                Debug.LogWarning($"Solid '{this.id}' has no sides");
                return false;
            }

            // DISPLACEMENT
            bool hasDisplacement = blocks.Any(side => side.Get("dispinfo") != null);
            // ------------

            foreach (VMFDataBlock side in blocks) this.AddSide(side, hasDisplacement, generateTextures);

            return this.sides.Count > 0;
        }

        private void AddSide(VMFDataBlock block, bool hasDisplacement, bool generateTextures) {
            try
            {
                bool isDisplacement = block.Get("dispinfo") != null;
                if (hasDisplacement && !isDisplacement) return;

                string material = block.Get("material") as string;
                if (string.IsNullOrEmpty(material))
                {
                    Debug.LogWarning($"Missing side material on solid '{this.id}'");
                    return;
                }

                bool isTool = VMFImporter.Settings.removeToolTextures && material.ToLower().StartsWith("tools/");

                Texture2D texture = null;
                if (generateTextures && !isTool) texture = VMFTextures.GetTexture(material);

                VMFSide side = new VMFSide
                {
                    isDisplacement = isDisplacement,
                    isTool = isTool,
                    material = material
                };

                string uStr = block.Get("uaxis") as string;
                string vStr = block.Get("vaxis") as string;

                if (string.IsNullOrEmpty(uStr) || string.IsNullOrEmpty(vStr))
                {
                    if (!isTool)
                    {
                        Debug.LogWarning($"Missing side UV axes on solid '{this.id}'");
                        return;
                    }

                    uStr = "[1 0 0 0] 1";
                    vStr = "[0 1 0 0] 1";
                }

                ParsedAxis uAxis = new ParsedAxis(uStr);
                ParsedAxis vAxis = new ParsedAxis(vStr);

                Vector2 size = new Vector2(texture?.width ?? 1, texture?.height ?? 1);

                string[] vertices = this.GetVertices(block);
                if (vertices == null || vertices.Length < 3)
                {
                    Debug.LogWarning($"Side needs at least 3 vertices on solid '{this.id}'");
                    return;
                }

                if (isDisplacement)
                {
                    VMFDataBlock disp = block.Get("dispinfo") as VMFDataBlock;
                    this.ParseDisplacement(disp, ref side, vertices, uAxis, vAxis, size);
                }
                else
                {
                    this.AddFace(ref side, vertices, uAxis, vAxis, size);
                }

                if (side.vertices?.Count > 0)
                {
                    this.sides.Add(side);
                    return;
                }

                Debug.LogWarning($"Side has no vertices on solid '{this.id}'");
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error adding side on solid '{this.id}': {ex.Message}");
            }
        }

        private string[] GetVertices(VMFDataBlock side) {
            if (side == null) throw new UnityException($"Side has no data on solid '{this.id}'");

            VMFDataBlock block = side.Get("vertices_plus") as VMFDataBlock;
            if (block == null)
                throw new UnityException($"Invalid side on solid '{this.id}'! Missing 'vertices_plus', not a hammer++ map?");

            string[] vertices = block.GetStrings("v");
            if (vertices == null || vertices.Length == 0)
                throw new UnityException($"Invalid side on solid '{this.id}'! 'vertices_plus' is empty");

            return vertices;
        }

        private void AddFace(ref VMFSide side, string[] vertices, in ParsedAxis uAxis, in ParsedAxis vAxis, Vector2 size) {
            if (side == null || vertices == null || vertices.Length < 3)
            {
                Debug.LogError($"Invalid side on solid '{this.id}'");
                return;
            }

            try
            {
                switch (vertices.Length)
                {
                    case 3:
                        this.AddTriangle(ref side, vertices, uAxis, vAxis, size);
                        break;

                    case 4:
                        this.AddQuad(ref side, vertices, uAxis, vAxis, size);
                        break;

                    default:
                        if (vertices.Length >= 5)
                            this.AddPolygon(ref side, vertices, uAxis, vAxis, size);
                        else
                            Debug.LogError($"Invalid side on solid '{this.id}', got {vertices.Length} vertices");
                        break;
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error adding face on solid '{this.id}': {ex.Message}");
            }
        }

        private void AddTriangle(ref VMFSide side, string[] vertices, in ParsedAxis uAxis, in ParsedAxis vAxis, Vector2 size) {
            try
            {
                Vector3 a = VMFUtils.ParseVector(vertices[0]);
                Vector3 b = VMFUtils.ParseVector(vertices[1]);
                Vector3 c = VMFUtils.ParseVector(vertices[2]);

                Vector2 aUV = VMFSolid.GetUV(a, uAxis, vAxis, size);
                Vector2 bUV = VMFSolid.GetUV(b, uAxis, vAxis, size);
                Vector2 cUV = VMFSolid.GetUV(c, uAxis, vAxis, size);

                Vector3 cross = Vector3.Cross(c - a, b - a);
                Vector3 normal = cross.sqrMagnitude > 0.000001F ? cross.normalized : Vector3.up;

                side.AddVertice(a, normal, aUV);
                side.AddVertice(b, normal, bUV);
                side.AddVertice(c, normal, cUV);
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error adding triangle on solid '{this.id}': {ex.Message}");
            }
        }

        private void AddQuad(ref VMFSide side, string[] vertices, in ParsedAxis uAxis, in ParsedAxis vAxis, Vector2 size) {
            try
            {
                Vector3 a = VMFUtils.ParseVector(vertices[0]);
                Vector3 b = VMFUtils.ParseVector(vertices[1]);
                Vector3 c = VMFUtils.ParseVector(vertices[2]);
                Vector3 d = VMFUtils.ParseVector(vertices[3]);

                Vector2 aUV = VMFSolid.GetUV(a, uAxis, vAxis, size);
                Vector2 bUV = VMFSolid.GetUV(b, uAxis, vAxis, size);
                Vector2 cUV = VMFSolid.GetUV(c, uAxis, vAxis, size);
                Vector2 dUV = VMFSolid.GetUV(d, uAxis, vAxis, size);

                Vector3 cross = Vector3.Cross(d - a, b - a);
                Vector3 normal;

                if (cross.sqrMagnitude > 0.000001F)
                {
                    normal = cross.normalized;
                }
                else
                {
                    cross = Vector3.Cross(c - a, b - a);
                    normal = cross.sqrMagnitude > 0.000001F ? cross.normalized : Vector3.up;
                }

                side.AddVertice(a, normal, aUV);
                side.AddVertice(b, normal, bUV);
                side.AddVertice(c, normal, cUV);

                side.AddVertice(a, normal, aUV);
                side.AddVertice(c, normal, cUV);
                side.AddVertice(d, normal, dUV);
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error adding quad on solid '{this.id}': {ex.Message}");
            }
        }

        private void AddPolygon(ref VMFSide side, string[] vertices, in ParsedAxis uAxis, in ParsedAxis vAxis, Vector2 size) {
            try
            {
                if (vertices.Length < 5) return;

                Vector3 first = VMFUtils.ParseVector(vertices[0]);
                Vector2 firstUV = VMFSolid.GetUV(first, uAxis, vAxis, size);

                Vector3 a = first;
                Vector3 b = VMFUtils.ParseVector(vertices[1]);
                Vector3 c = VMFUtils.ParseVector(vertices[2]);

                Vector3 cross = Vector3.Cross(c - a, b - a);
                Vector3 normal;

                if (cross.sqrMagnitude > 0.000001F)
                {
                    normal = cross.normalized;
                }
                else
                {
                    if (vertices.Length >= 4)
                    {
                        Vector3 d = VMFUtils.ParseVector(vertices[3]);
                        cross = Vector3.Cross(d - a, c - a);
                    }

                    normal = cross.sqrMagnitude > 0.000001F ? cross.normalized : Vector3.up;
                }

                for (int i = 1; i < vertices.Length - 1; i++)
                    try
                    {
                        Vector3 vertB = VMFUtils.ParseVector(vertices[i]);
                        Vector3 vertC = VMFUtils.ParseVector(vertices[i + 1]);

                        Vector2 bUV = VMFSolid.GetUV(vertB, uAxis, vAxis, size);
                        Vector2 cUV = VMFSolid.GetUV(vertC, uAxis, vAxis, size);

                        side.AddVertice(first, normal, firstUV);
                        side.AddVertice(vertB, normal, bUV);
                        side.AddVertice(vertC, normal, cUV);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"Error adding polygon triangle #{i} on solid '{this.id}': {ex.Message}");
                    }
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error adding polygon on solid '{this.id}': {ex.Message}");
            }
        }

        private void ParseDisplacement(VMFDataBlock disp, ref VMFSide side, string[] vertices, in ParsedAxis uAxis, in ParsedAxis vAxis, Vector2 size) { // Aka dark magic area
            if (vertices.Length != 4)
            {
                Debug.LogError($"Invalid displacement on solid '{this.id}'! Needs 4 vertices, got {vertices.Length}");
                return;
            }

            if (!int.TryParse(disp.Get("power") as string, out int power) || power < 2 || power > 4)
            {
                Debug.LogError($"Invalid displacement on solid '{this.id}'! Power must be between 2 and 4");
                return;
            }

            int resolution = (1 << power) + 1;

            Vector3 start = Vector3.zero;
            if (disp.Get("startposition") is string startStr) start = VMFUtils.ParseVector(startStr);

            float elevation = 0F;
            if (disp.Get("elevation") is string elevStr) float.TryParse(elevStr, out elevation);

            bool subdiv = false;
            if (disp.Get("subdiv") is string subdivStr) subdiv = subdivStr == "1";

            float[][] normals = this.ParseFloats((disp.Get("normals") as VMFDataBlock)?.GetAll<string>());

            float[][] distances = this.ParseFloats((disp.Get("distances") as VMFDataBlock)?.GetAll<string>());

            float[][] offsets = this.ParseFloats((disp.Get("offsets") as VMFDataBlock)?.GetAll<string>());

            float[][] offsetNormals = null;
            if (disp.Get("offset_normals") is VMFDataBlock block) offsetNormals = this.ParseFloats(block.GetAll<string>());

            if (normals.Length != resolution || distances.Length != resolution || offsets.Length != resolution)
            {
                Debug.LogError($"Invalid displacement on solid '{this.id}'! Expected {resolution} rows, got {normals.Length} normals, {distances.Length} distances, {offsets.Length} offsets");
                return;
            }

            Vector3 topLeft = VMFUtils.ParseVector(vertices[0]);
            Vector3 topRight = VMFUtils.ParseVector(vertices[1]);

            Vector3 bottomRight = VMFUtils.ParseVector(vertices[2]);
            Vector3 bottomLeft = VMFUtils.ParseVector(vertices[3]);

            if (start != Vector3.zero)
            {
                Vector3[] corners = { bottomLeft, bottomRight, topRight, topLeft };
                float min = float.MaxValue;
                int closest = 0;

                for (int i = 0; i < 4; i++)
                {
                    float dist = Vector3.SqrMagnitude(corners[i] - start);
                    if (!(dist < min)) continue;

                    min = dist;
                    closest = i;
                }

                if (closest != 0)
                {
                    Vector3[] reordered = new Vector3[4];
                    for (int i = 0; i < 4; i++) reordered[i] = corners[(closest + i) % 4];

                    bottomLeft = reordered[0];
                    bottomRight = reordered[1];
                    topRight = reordered[2];
                    topLeft = reordered[3];
                }
            }

            Vector3 faceNormal = Vector3.Cross(bottomLeft - topLeft, topRight - topLeft).normalized;

            Vector3[,] grid = new Vector3[resolution, resolution];
            Vector2[,] uvGrid = new Vector2[resolution, resolution];

            for (int y = 0; y < resolution; y++){
                for (int x = 0; x < resolution; x++)
                {
                    float u = x / (float)(resolution - 1);
                    float v = y / (float)(resolution - 1);

                    Vector3 origin = this.LerpCorners(topLeft, topRight, bottomLeft, bottomRight, u, v);
                    Vector3 dir = faceNormal;

                    if (y < normals.Length && x * 3 + 2 < normals[y].Length)
                    {
                        dir = new Vector3(
                            normals[y][x * 3],
                            normals[y][x * 3 + 1],
                            normals[y][x * 3 + 2]
                        );

                        if (dir.sqrMagnitude > 0.0001F) dir.Normalize();
                    }

                    float distance = 0F;
                    if (y < distances.Length && x < distances[y].Length) distance = distances[y][x];

                    Vector3 offset = Vector3.zero;
                    if (y < offsets.Length && x * 3 + 2 < offsets[y].Length)
                        offset = new Vector3(
                            offsets[y][x * 3],
                            offsets[y][x * 3 + 1],
                            offsets[y][x * 3 + 2]
                        );

                    if (offsetNormals != null && y < offsetNormals.Length && x * 3 + 2 < offsetNormals[y].Length)
                    {
                        Vector3 offsetNormal = new Vector3(
                            offsetNormals[y][x * 3],
                            offsetNormals[y][x * 3 + 1],
                            offsetNormals[y][x * 3 + 2]
                        );
                        offset += offsetNormal;
                    }

                    Vector3 pos = origin + dir * (distance + elevation) + offset;
                    Vector2 uv = VMFSolid.GetUV(pos, uAxis, vAxis, size);

                    grid[y, x] = pos;
                    uvGrid[y, x] = uv;
                }
            }

            Vector3[,] renderNormals = new Vector3[resolution, resolution];
            for (int y = 0; y < resolution; y++){
                for (int x = 0; x < resolution; x++){
                    renderNormals[y, x] = faceNormal;
                }
            }


            for (int y = 0; y < resolution - 1; y++) {
                for (int x = 0; x < resolution - 1; x++) {
                    Vector3 v00 = grid[y, x];
                    Vector3 v10 = grid[y + 1, x];
                    Vector3 v01 = grid[y, x + 1];
                    Vector3 v11 = grid[y + 1, x + 1];

                    Vector3 n1 = Vector3.Cross(v01 - v00, v10 - v00).normalized;
                    Vector3 n2 = Vector3.Cross(v10 - v11, v01 - v11).normalized;

                    if (Vector3.Dot(n1, faceNormal) < 0) n1 = -n1;
                    if (Vector3.Dot(n2, faceNormal) < 0) n2 = -n2;

                    Vector3 avgNormal = (n1 + n2).normalized;
                    renderNormals[y, x] += n1;
                    renderNormals[y + 1, x] += avgNormal;
                    renderNormals[y, x + 1] += avgNormal;
                    renderNormals[y + 1, x + 1] += n2;
                }
            }

            // NORMALS
            for (int y = 0; y < resolution; y++) {
                for (int x = 0; x < resolution; x++) {
                    if (renderNormals[y, x].sqrMagnitude > 0.0001F)
                        renderNormals[y, x].Normalize();
                    else
                        renderNormals[y, x] = faceNormal;
                }
            }

            // TRIANGLE GEN
            for (int y = 0; y < resolution - 1; y++) {
                for (int x = 0; x < resolution - 1; x++) {
                    Vector3 v00 = grid[y, x];
                    Vector3 v01 = grid[y, x + 1];
                    Vector3 v10 = grid[y + 1, x];
                    Vector3 v11 = grid[y + 1, x + 1];

                    Vector3 n00 = renderNormals[y, x];
                    Vector3 n01 = renderNormals[y, x + 1];
                    Vector3 n10 = renderNormals[y + 1, x];
                    Vector3 n11 = renderNormals[y + 1, x + 1];

                    if (subdiv) // Four
                    {
                        Vector3 center = (v00 + v01 + v10 + v11) / 4F;
                        Vector3 centerNormal = (n00 + n01 + n10 + n11).normalized;
                        Vector2 centerUV = (uvGrid[y, x] + uvGrid[y, x + 1] +
                                        uvGrid[y + 1, x] + uvGrid[y + 1, x + 1]) / 4F;

                        side.AddVertice(v00, n00, uvGrid[y, x]);
                        side.AddVertice(v10, n10, uvGrid[y + 1, x]);
                        side.AddVertice(center, centerNormal, centerUV);

                        side.AddVertice(v10, n10, uvGrid[y + 1, x]);
                        side.AddVertice(v11, n11, uvGrid[y + 1, x + 1]);
                        side.AddVertice(center, centerNormal, centerUV);

                        side.AddVertice(v11, n11, uvGrid[y + 1, x + 1]);
                        side.AddVertice(v01, n01, uvGrid[y, x + 1]);
                        side.AddVertice(center, centerNormal, centerUV);

                        side.AddVertice(v01, n01, uvGrid[y, x + 1]);
                        side.AddVertice(v00, n00, uvGrid[y, x]);
                        side.AddVertice(center, centerNormal, centerUV);
                    }
                    else // Two
                    {
                        side.AddVertice(v00, n00, uvGrid[y, x]);
                        side.AddVertice(v10, n10, uvGrid[y + 1, x]);
                        side.AddVertice(v01, n01, uvGrid[y, x + 1]);

                        side.AddVertice(v01, n01, uvGrid[y, x + 1]);
                        side.AddVertice(v10, n10, uvGrid[y + 1, x]);
                        side.AddVertice(v11, n11, uvGrid[y + 1, x + 1]);
                    }
                }
            }
        }

        private Vector3 LerpCorners(Vector3 topLeft, Vector3 topRight, Vector3 bottomLeft, Vector3 bottomRight, float u, float v) {
            Vector3 top = Vector3.Lerp(topLeft, topRight, u);
            Vector3 bottom = Vector3.Lerp(bottomLeft, bottomRight, u);

            return Vector3.Lerp(bottom, top, v);
        }

        private float[][] ParseFloats(string[] rows) {
            if (rows == null || rows.Length == 0) return Array.Empty<float[]>();

            return rows
                .Select(row => row.Split(' ')
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Select(s =>
                        float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float val)
                            ? val
                            : 0F)
                    .ToArray())
                .ToArray();
        }

        private struct ParsedAxis
        {
            public readonly Vector3 direction;
            public readonly float translation;
            public readonly float scale;

            public ParsedAxis(string axis) {
                float[] data = VMFUtils.ParseAxis(axis);
                this.direction = new Vector3(data[0], data[1], data[2]);
                this.translation = data[3];
                this.scale = data[4];
            }
        }

        private static Vector2 GetUV(Vector3 pos, in ParsedAxis uAxis, in ParsedAxis vAxis, Vector2 size) {
            float u = Vector3.Dot(pos, uAxis.direction) / uAxis.scale + uAxis.translation;
            float v = Vector3.Dot(pos, vAxis.direction) / vAxis.scale + vAxis.translation;

            return new Vector2(u / size.x, v / size.y);
        }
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