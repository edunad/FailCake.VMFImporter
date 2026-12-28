#region

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

#endregion

namespace FailCake.VMF
{
    internal class VMFWorld
    {
        #region PRIVATE

        private readonly VMFDataBlock _worldBlock;

        private readonly List<VMFDataBlock> _root;
        private readonly List<VMFDataBlock> _solids;
        private readonly List<VMFDataBlock> _entitySolids;
        private readonly List<VMFDataBlock> _entities;

        #endregion

        public VMFWorld(List<VMFDataBlock> root) {
            this._root = root ?? throw new UnityException("VMF data cannot be null");

            try
            {
                this._worldBlock = this._root.FirstOrDefault(data => data.id == "world");
                if (this._worldBlock == null) 
                    throw new UnityException("Invalid VMF! Missing 'world' block");

                this._solids = this._worldBlock.GetBlocks("solid").ToList();
                this._entities = this._root.Where(data => data.id == "entity").ToList();
                this._entitySolids = this.LoadEntitySolids();
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error loading VMF world: {ex.Message}");
                throw;
            }
        }

        private List<VMFDataBlock> LoadEntitySolids() {
            List<VMFDataBlock> entitySolids = new List<VMFDataBlock>();

            foreach (VMFDataBlock entity in this._entities)
                try
                {
                    string classname = entity.Get("classname") as string ?? "unknown_entity";
                    entity.id = classname;

                    VMFDataBlock[] solids = entity.GetBlocks("solid");
                    foreach (VMFDataBlock solid in solids)
                        if (solid != null)
                        {
                            solid.id = classname;
                            entitySolids.Add(solid);
                        }
                }
                catch (Exception ex)
                {
                    Debug.LogError($"Error loading entity solids: {ex.Message}");
                }

            return entitySolids;
        }

        public List<VMFDataBlock> GetSolids() {
            return this._solids;
        }

        public List<VMFDataBlock> GetEntitySolids() {
            return this._entitySolids;
        }

        public List<VMFDataBlock> GetEntities() {
            return this._entities;
        }

        public void LoadTextures(bool includeEntities) {
            try
            {
                List<VMFDataBlock> solids = new List<VMFDataBlock>(this.GetSolids());
                if (includeEntities && this._entitySolids?.Count > 0) solids.AddRange(this._entitySolids);

                HashSet<string> materials = this.GetMaterials(solids);
                VMFTextures.LoadTextures(materials);
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error loading textures: {ex.Message}");
            }
        }

        private HashSet<string> GetMaterials(List<VMFDataBlock> solids) {
            HashSet<string> materials = new HashSet<string>();

            foreach (VMFDataBlock solid in solids)
            {
                if (solid == null) continue;

                try
                {
                    List<VMFDataBlock> sides = this.GetSides(solid);
                    foreach (VMFDataBlock side in sides)
                    {
                        if (side == null) continue;

                        string material = side.Get("material") as string;
                        if (!string.IsNullOrEmpty(material)) materials.Add(material);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogError($"Error getting solid materials: {ex.Message}");
                }
            }

            return materials;
        }

        #region PRIVATE

        private List<VMFDataBlock> GetSides(VMFDataBlock solid) {
            if (solid == null) return new List<VMFDataBlock>();

            try
            {
                return solid.GetBlocks("side").ToList();
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error getting solid sides: {ex.Message}");
                return new List<VMFDataBlock>();
            }
        }

        #endregion
    }
}

/*# MIT License Copyright (c) 2025 FailCake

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