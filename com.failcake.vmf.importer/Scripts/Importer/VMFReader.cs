#region

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using System.Linq;

#endregion

namespace FailCake.VMF
{
    internal class VMFVariable
    {
        public string name;
        public object value;

        public override string ToString() {
            if (this.value is not VMFDataBlock block) return $"{this.name}";
            return $"{this.name}[{block.variables.Count}]";
        }
    }

    internal class VMFDataBlock
    {
        public string id;
        public List<VMFVariable> variables = new List<VMFVariable>();

        public void Add(string? name, object value) {
            if (value != null)
            {
                this.variables.Add(new VMFVariable { name = name, value = value });
            }
        }

        // TODO: Replace with ZLINQ
        public object? Get(string key) {
            if (string.IsNullOrEmpty(key)) return null;
            return this.variables.Find(x => x.name == key)?.value;
        }

        public T[] GetAll<T>() {
            return this.variables
                .Select(x => x.value)
                .OfType<T>()
                .ToArray();
        }

        public string[] GetStrings(string key) {
            if (string.IsNullOrEmpty(key)) return Array.Empty<string>();

            return this.variables
                .FindAll(x => x.name == key)
                .Select(x => x.value as string)
                .OfType<string>()
                .ToArray();
        }

        public VMFDataBlock[] GetBlocks(string key) {
            if (string.IsNullOrEmpty(key)) return Array.Empty<VMFDataBlock>();

            return this.variables
                .FindAll(x => x.name == key)
                .Select(x => x.value as VMFDataBlock)
                .OfType<VMFDataBlock>()
                .ToArray();
        }

        public override string ToString() {
            return $"{this.id}[{this.variables.Count}]";
        }
    }

    internal static class VMFReader
    {
        public static VMFDataBlock Read(StreamReader reader) {
            if (reader == null || reader.EndOfStream) return null;

            string? name = reader.ReadLine()?.Trim();
            if (string.IsNullOrEmpty(name)) return null;

            try
            {
                VMFDataBlock block = VMFReader.ReadBlock(reader);
                if (block != null)
                {
                    block.id = name;
                }
                return block;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error reading VMF block '{name}': {ex.Message}");
                return null;
            }
        }

        #region PRIVATE

        private static VMFDataBlock ReadBlock(StreamReader reader, bool skipBrace = false) {
            if (reader == null || reader.EndOfStream) return null;

            if (!skipBrace)
            {
                string? start = reader.ReadLine()?.Trim();
                
                if (string.IsNullOrEmpty(start)) throw new UnityException("Invalid VMF block! Missing '{'");
                if (start != "{") throw new UnityException($"Invalid VMF block! Expected '{{', got '{start}'");
            }

            VMFDataBlock root = new VMFDataBlock();
            List<VMFDataBlock> stack = new List<VMFDataBlock> { root };

            try
            {
                do
                {
                    if (reader.EndOfStream) 
                        throw new UnityException("Invalid VMF block! File is truncated");
                    
                    string? line = reader.ReadLine()?.Trim();
                    
                    if (line == null) 
                        throw new UnityException("Invalid VMF block! File is truncated");

                    if (line == "}")
                    {
                        if (stack.Count > 0)
                        {
                            stack.RemoveAt(stack.Count - 1);
                        }
                        
                        continue;
                    }

                    if (line == "{")
                    {
                        VMFDataBlock block = new VMFDataBlock();
                        
                        stack[^1].Add(null, block);
                        stack.Add(block);
                        
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(line) || line.StartsWith("//", StringComparison.Ordinal)) continue;

                    if (line.StartsWith('"'))
                    {
                        VMFReader.ParseVariable(line, stack[^1]);
                    }
                    else
                    {
                        VMFReader.ParseBlock(line, reader, stack[^1]);
                    }
                    
                } 
                    while (stack.Any());
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error parsing VMF block: {ex.Message}");
                throw;
            }

            return root;
        }

        private static void ParseVariable(string line, VMFDataBlock block) {
            try
            {
                int end = line.IndexOf('"', 1);
                if (end == -1)
                {
                    Debug.LogWarning($"Invalid variable '{line}'");
                    return;
                }

                string name = line.Substring(1, end - 1);
                string value = line.Substring(end + 1).Trim();

                if (value.StartsWith('"') && value.EndsWith('"') && value.Length >= 2)
                {
                    value = value.Substring(1, value.Length - 2);
                }

                block.Add(name, value);
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error parsing variable '{line}': {ex.Message}");
            }
        }

        private static void ParseBlock(string name, StreamReader reader, VMFDataBlock parent) {
            try
            {
                string? line = reader.ReadLine()?.Trim();
                if (line == "{")
                {
                    VMFDataBlock block = VMFReader.ReadBlock(reader, true);
                    if (block != null)
                    {
                        parent.Add(name, block);
                    }
                }
                else
                {
                    throw new UnityException($"Invalid VMF block '{name}'! Expected '{{', got '{line}'");
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error parsing block '{name}': {ex.Message}");
                throw;
            }
        }

        #endregion
    }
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