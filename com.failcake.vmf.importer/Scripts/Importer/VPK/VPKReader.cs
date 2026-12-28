#region

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using Object = UnityEngine.Object;

#endregion

namespace FailCake.VMF
{
    #if UNITY_EDITOR
    // Based on https://developer.valvesoftware.com/wiki/VPK_(file_format)
    internal class VPKReader
    {
        private const uint VPK_SIGNATURE = 0x55AA1234;
        private const uint VPK_VERSION1 = 1;
        private const uint VPK_VERSION2 = 2;

        private string _vpkPath;
        private string _vpkBaseName;

        private uint _version;
        private uint _treeSize;

        private uint _fileDataSectionSize;
        private uint _archiveMD5SectionSize;
        private uint _otherMD5SectionSize;
        private uint _signatureSectionSize;

        private uint _treeStart;
        private uint _fileDataStart;

        private readonly Dictionary<string, EntryInfo> _fileEntries = new Dictionary<string, EntryInfo>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Texture2D> _textureCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

        public class EntryInfo
        {
            public string path;
            public string filename;
            public string extension;

            public ushort archive;

            public uint offset;
            public uint size;

            public ushort preloadSize;
            public byte[] preload;
            public uint crc;

            public string GetPath() {
                return this.path + "/" + this.filename + "." + this.extension;
            }
        }

        public bool Open(string path) {
            if (string.IsNullOrEmpty(path)) {
                Debug.LogError("VPK path cannot be empty");
                return false;
            }

            try {
                if (!File.Exists(path)) {
                    Debug.LogError($"VPK '{path}' not found!");
                    return false;
                }

                this._vpkPath = path;

                string name = Path.GetFileNameWithoutExtension(path);
                this._vpkBaseName = name.EndsWith("_dir", StringComparison.OrdinalIgnoreCase)
                    ? name.Substring(0, name.Length - 4)
                    : name;

                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, FileOptions.SequentialScan)) {
                    using (BinaryReader reader = new BinaryReader(stream)) {
                        if (!this.ReadHeader(reader)) return false;
                        stream.Position = this._treeStart;

                        this.ReadTree(reader);
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error opening VPK '{path}': {ex.Message}");
                return false;
            }
        }

        private bool ReadHeader(BinaryReader reader) {
            try
            {
                uint signature = reader.ReadUInt32();
                if (signature != VPKReader.VPK_SIGNATURE)
                {
                    Debug.LogError($"Invalid VPK '{this._vpkPath}', bad signature 0x{signature:X8}");
                    return false;
                }

                this._version = reader.ReadUInt32();
                this._treeSize = reader.ReadUInt32();

                if (this._treeSize == 0)
                {
                    Debug.LogError($"Invalid VPK '{this._vpkPath}', file tree is empty");
                    return false;
                }

                this._treeStart = 12; // V1 header size

                if (this._version == VPKReader.VPK_VERSION2)
                {
                    this._fileDataSectionSize = reader.ReadUInt32();
                    this._archiveMD5SectionSize = reader.ReadUInt32();
                    this._otherMD5SectionSize = reader.ReadUInt32();
                    this._signatureSectionSize = reader.ReadUInt32();

                    this._treeStart = 28; // V2 header size
                    this._fileDataStart = this._treeStart + this._treeSize;
                }
                else if (this._version != VPKReader.VPK_VERSION1)
                {
                    Debug.LogError($"Invalid VPK '{this._vpkPath}', version {this._version} is not supported");
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error reading VPK header '{this._vpkPath}': {ex.Message}");
                return false;
            }
        }

        public EntryInfo GetEntry(string path) {
            if (string.IsNullOrEmpty(path)) return null;
            path = path.ToLowerInvariant().Replace('\\', '/').TrimStart('/');

            if (this._fileEntries.TryGetValue(path, out EntryInfo entry)) return entry; // CACHE
            return this.FindEntry(path);
        }

        private EntryInfo FindEntry(string path) {
            if (!path.EndsWith(".vtf", StringComparison.Ordinal))
            {
                string vtfPath = path + ".vtf";
                if (this._fileEntries.TryGetValue(vtfPath, out EntryInfo entry)) return entry;
            }

            if (!path.StartsWith("materials/", StringComparison.Ordinal))
            {
                string fullPath = "materials/" + path;
                if (this._fileEntries.TryGetValue(fullPath, out EntryInfo entry)) return entry;

                if (!fullPath.EndsWith(".vtf", StringComparison.Ordinal))
                {
                    string vtfPath = fullPath + ".vtf";
                    if (this._fileEntries.TryGetValue(vtfPath, out EntryInfo vtfEntry)) return vtfEntry;
                }
            }

            return null;
        }

        public Texture2D LoadTexture(EntryInfo entry) {
            if (entry == null) return this.GetErrorTexture();

            string path = entry.GetPath();
            if (this._textureCache.TryGetValue(path, out Texture2D cached))
            {
                if (cached) return cached;
                this._textureCache.Remove(path);
            }

            try
            {
                byte[] data = this.ReadFile(path);
                if (data is not { Length: > 0 })
                {
                    Debug.LogError($"Failed to read VTF '{path}', empty file?");
                    return this.GetErrorTexture();
                }

                Texture2D texture = this.ParseVTF(path, data);
                if (!texture)
                {
                    Debug.LogError($"Failed to parse VTF '{path}'");
                    return this.GetErrorTexture();
                }

                texture.filterMode = FilterMode.Point;
                texture.wrapMode = TextureWrapMode.Repeat;

                this._textureCache[path] = texture;
                return texture;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error loading VTF '{path}': {ex.Message}");
                return this.GetErrorTexture();
            }
        }

        public Texture2D LoadTexture(string path) {
            if (string.IsNullOrEmpty(path)) return this.GetErrorTexture();

            EntryInfo entry = this.GetEntry(path);
            if (entry != null) return this.LoadTexture(entry);

            Debug.LogError($"VTF '{path}' not found!");
            return this.GetErrorTexture();
        }

        private byte[] ReadFile(string path) {
            if (string.IsNullOrEmpty(path)) return null;

            string fixedPath = path.ToLowerInvariant();
            if (!this._fileEntries.TryGetValue(fixedPath, out EntryInfo entry))
            {
                Debug.LogWarning($"File '{path}' not found!");
                return null;
            }

            try
            {
                if (entry.preload != null && entry.size == 0) return entry.preload;

                string archivePath = this.GetArchivePath(entry);
                if (string.IsNullOrEmpty(archivePath) || !File.Exists(archivePath))
                {
                    Debug.LogError($"VPK archive '{archivePath}' not found!");
                    return null;
                }

                byte[] data = this.ReadArchive(archivePath, entry);
                if (data == null) return null;

                return this.Combine(entry.preload, data);
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error reading file '{path}': {ex.Message}");
                return null;
            }
        }

        private string GetArchivePath(EntryInfo entry) {
            if (entry.archive == 0x7FFF) return this._vpkPath;

            string folder = Path.GetDirectoryName(this._vpkPath);
            if (string.IsNullOrEmpty(folder)) folder = Environment.CurrentDirectory;

            return Path.Combine(folder, $"{this._vpkBaseName}_{entry.archive:D3}.vpk");
        }

        private byte[] ReadArchive(string path, EntryInfo entry) {
            try
            {
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192))
                {
                    uint offset = entry.offset;
                    if (entry.archive == 0x7FFF && this._version == VPKReader.VPK_VERSION2)
                        offset = this._fileDataStart + entry.offset;

                    if (offset >= stream.Length)
                    {
                        Debug.LogError(
                            $"Invalid offset {offset} on VPK archive '{path}', size is {stream.Length}");
                        return null;
                    }

                    stream.Position = offset;
                    return this.ReadBytes(stream, entry.size);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error reading VPK archive '{path}': {ex.Message}");
                return null;
            }
        }

        private byte[] ReadBytes(Stream stream, uint size) {
            if (size == 0) return Array.Empty<byte>();

            byte[] data = new byte[size];
            int total = 0;
            int remaining = (int)size;

            while (remaining > 0)
            {
                int read = stream.Read(data, total, remaining);
                if (read <= 0)
                {
                    Debug.LogWarning($"File is truncated! Expected {size} bytes -> {total}");
                    break;
                }

                total += read;
                remaining -= read;
            }

            if (total != size)
            {
                Debug.LogWarning($"Incomplete file, expected {size} bytes -> {total}");

                byte[] partialData = new byte[total];
                Buffer.BlockCopy(data, 0, partialData, 0, total);

                return partialData;
            }

            return data;
        }

        private byte[] Combine(byte[] preload, byte[] data) {
            if (preload?.Length > 0) {
                byte[] combined = new byte[preload.Length + data.Length];

                Buffer.BlockCopy(preload, 0, combined, 0, preload.Length);
                Buffer.BlockCopy(data, 0, combined, preload.Length, data.Length);

                return combined;
            }

            return data;
        }

        private Texture2D ParseVTF(string path, byte[] data) {
            using (MemoryStream stream = new MemoryStream(data)) {
                using (BinaryReader reader = new BinaryReader(stream)) {
                    try
                    {
                        // SIGNATURE
                        byte[] signature = reader.ReadBytes(4);
                        if (signature[0] != 'V' || signature[1] != 'T' || signature[2] != 'F' || signature[3] != 0)
                        {
                            Debug.LogError($"Invalid VTF '{path}', bad signature");
                            return this.GetErrorTexture();
                        }

                        // VERSION
                        uint major = reader.ReadUInt32();
                        uint minor = reader.ReadUInt32();

                        // HEADER
                        uint headerSize = reader.ReadUInt32();

                        // DIMENSIONS
                        ushort width = reader.ReadUInt16();
                        ushort height = reader.ReadUInt16();

                        if (width == 0 || height == 0 || width > 8192 || height > 8192)
                        {
                            Debug.LogError($"Invalid VTF '{path}', bad size {width}x{height}");
                            return this.GetErrorTexture();
                        }

                        // FLAGS
                        uint flags = reader.ReadUInt32();
                        bool hasAlpha = (flags & 0x3000) != 0; // ONEBITALPHA (0x1000) | EIGHTBITALPHA (0x2000)

                        // FRAMES
                        ushort frames = reader.ReadUInt16();
                        ushort firstFrame = reader.ReadUInt16();

                        reader.BaseStream.Position += 4;
                        reader.BaseStream.Position += 12; // 3 floats (12 bytes)
                        reader.BaseStream.Position += 4;

                        // BUMPSCALE
                        float bumpScale = reader.ReadSingle();

                        // IMAGE FORMAT
                        uint imageFormat = reader.ReadUInt32();

                        // MIPMAP COUNT
                        byte mips = reader.ReadByte();
                        if (mips == 0) mips = 1; // Min 1 mip, else unity complains

                        uint lowFormat = reader.ReadUInt32();
                        byte lowWidth = reader.ReadByte();
                        byte lowHeight = reader.ReadByte();

                        ushort depth = 1;
                        bool hasDepth = major > 7 || (major == 7 && minor >= 2);
                        bool hasResources = major > 7 || (major == 7 && minor >= 3);
                        if (hasDepth) depth = reader.ReadUInt16();

                        int lowSize = this.GetImageSize(lowFormat, lowWidth, lowHeight);
                        if (hasResources)
                        {
                            stream.Position = 68;
                            uint total = reader.ReadUInt32();

                            long start = 80;

                            uint highOffset = 0;
                            for (uint r = 0; r < total && r < 32; r++)
                            {
                                stream.Position = start + r * 8;

                                byte tag0 = reader.ReadByte();
                                byte tag1 = reader.ReadByte();
                                byte tag2 = reader.ReadByte();

                                byte resFlags = reader.ReadByte();
                                uint offset = reader.ReadUInt32();

                                // 0x30 = high-res image data
                                if (tag0 == 0x30 && tag1 == 0x00 && tag2 == 0x00)
                                {
                                    highOffset = offset;
                                    break;
                                }
                            }

                            stream.Position = highOffset > 0 ? highOffset : headerSize + lowSize; // Fallback
                        }
                        else {
                            stream.Position = headerSize + lowSize;
                        }

                        TextureFormat format = this.GetFormat(imageFormat, hasAlpha);
                        if (format == TextureFormat.RGBA32 && !this.IsSupported(imageFormat))
                        {
                            Debug.LogWarning($"VTF '{path}' format {imageFormat} is not supported");
                            return this.GetErrorTexture();
                        }

                        // DXT
                        if (format == TextureFormat.DXT1 || format == TextureFormat.DXT5)
                            if (width % 4 != 0 || height % 4 != 0)
                            {
                                Debug.LogError(
                                    $"VTF '{path}' size must be a multiple of 4, got {width}x{height}, skipping");
                                return this.GetErrorTexture();
                            }

                        Texture2D texture = new Texture2D(width, height, format, mips > 1) {
                            name = Path.GetFileName(path),
                            alphaIsTransparency = hasAlpha
                        };

                        byte[] pixels;
                        if (format is TextureFormat.DXT1 or TextureFormat.DXT5)
                        {
                            int[] mipSizes = new int[mips];
                            int totalSize = 0;

                            for (int i = 0; i < mips; i++)
                            {
                                int mipWidth = Math.Max(1, width >> i);
                                int mipHeight = Math.Max(1, height >> i);
                                mipSizes[i] = this.GetMipSize(imageFormat, mipWidth, mipHeight);
                                totalSize += mipSizes[i];
                            }

                            byte[] raw = reader.ReadBytes(totalSize);

                            if (mips > 1)
                            {
                                pixels = new byte[totalSize];
                                int srcOffset = totalSize;
                                int dstOffset = 0;

                                for (int i = 0; i < mips; i++)
                                {
                                    srcOffset -= mipSizes[i];
                                    Buffer.BlockCopy(raw, srcOffset, pixels, dstOffset, mipSizes[i]);
                                    dstOffset += mipSizes[i];
                                }
                            }
                            else
                                pixels = raw;

                            texture.LoadRawTextureData(pixels);
                        }
                        else
                        {
                            int size = width * height * 4;
                            pixels = new byte[size];

                            int mipSize = this.GetMipSize(imageFormat, width, height);
                            byte[] raw = reader.ReadBytes(mipSize);

                            this.ToRGBA(raw, pixels, imageFormat, width, height, hasAlpha);
                            texture.SetPixelData(pixels, 0);
                        }

                        texture.Apply(mips > 1, false);
                        return texture;
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"Error parsing VTF '{path}': {ex.Message}");
                        return this.GetErrorTexture();
                    }
                }
            }
        }

        public void Close() {
            foreach (Texture2D texture in this._textureCache.Values)
                if (texture)
                    Object.DestroyImmediate(texture);

            this._textureCache.Clear();
            this._fileEntries.Clear();

            Debug.Log($"Closed VPK '{this._vpkPath}'");
        }

        #region PRIVATE

        private void ReadTree(BinaryReader reader) {
            this._fileEntries.Clear();

            try
            {
                StringBuilder builder = new StringBuilder(512);
                // extension -> directory -> filename
                while (true)
                {
                    string extension = this.ReadString(reader);
                    if (string.IsNullOrEmpty(extension)) break; // End of extensions

                    bool isVTF = extension.Equals("vtf", StringComparison.OrdinalIgnoreCase);
                    while (true)
                    {
                        string folder = this.ReadString(reader);
                        if (string.IsNullOrEmpty(folder)) break;

                        while (true)
                        {
                            string name = this.ReadString(reader);
                            if (string.IsNullOrEmpty(name)) break;

                            try
                            {
                                EntryInfo entry = this.ReadEntry(reader, extension, folder, name);
                                if (entry == null) continue;

                                if (isVTF)
                                {
                                    string path = this.BuildPath(builder, folder, name, extension);
                                    this._fileEntries[path] = entry;
                                }
                            }
                            catch (Exception ex)
                            {
                                Debug.LogError($"Error reading entry '{folder}/{name}': {ex.Message}");
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error reading VPK tree '{this._vpkPath}': {ex.Message}");
                throw;
            }
        }

        private EntryInfo ReadEntry(BinaryReader reader, string extension, string folder, string name) {
            try
            {
                EntryInfo entry = new EntryInfo {
                    extension = extension,
                    path = folder,
                    filename = name,
                    crc = reader.ReadUInt32()
                };

                ushort preloadSize = reader.ReadUInt16();

                entry.archive = reader.ReadUInt16();
                entry.offset = reader.ReadUInt32();
                entry.size = reader.ReadUInt32();

                ushort terminator = reader.ReadUInt16();
                if (terminator != 0xFFFF) Debug.LogWarning($"Invalid file terminator on '{name}', got 0x{terminator:X4}");

                if (preloadSize > 0)
                {
                    entry.preloadSize = preloadSize;
                    entry.preload = reader.ReadBytes(preloadSize);

                    if (entry.preload.Length != preloadSize)
                        Debug.LogWarning(
                            $"Incomplete preload data on '{name}', expected {preloadSize} bytes, got {entry.preload.Length}");
                }

                return entry;
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error reading entry '{name}': {ex.Message}");
                return null;
            }
        }

        private string BuildPath(StringBuilder builder, string folder, string name, string extension) {
            builder.Clear();

            if (!string.IsNullOrEmpty(folder) && folder.Trim() != "")
            {
                builder.Append(folder.ToLowerInvariant());
                builder.Append('/');
            }

            builder.Append(name.ToLowerInvariant());
            if (string.IsNullOrEmpty(extension)) return builder.ToString();

            builder.Append('.');
            builder.Append(extension.ToLowerInvariant());

            return builder.ToString();
        }

        private string ReadString(BinaryReader reader) {
            try
            {
                List<byte> bytes = new List<byte>(64);

                byte b;
                while ((b = reader.ReadByte()) != 0) {
                    bytes.Add(b);
                    if (bytes.Count <= 1024) continue;

                    Debug.LogWarning("VPK string is too long, truncating");
                    break;
                }

                return bytes.Count == 0 ? string.Empty : Encoding.UTF8.GetString(bytes.ToArray());
            }
            catch (Exception ex)
            {
                Debug.LogError($"Error reading VPK string: {ex.Message}");
                return string.Empty;
            }
        }

        private bool IsSupported(uint format) {
            switch (format)
            {
                case 0: // RGBA8888
                case 2: // ABGR8888
                case 3: // RGB888
                case 4: // BGR888
                case 12: // BGRA8888

                case 13: // DXT1
                case 14: // DXT3
                case 15: // DXT5

                    return true;
                default:
                    return false;
            }
        }

        // Convert to RGBA format for Unity
        private void ToRGBA(byte[] source, byte[] target, uint format, int width, int height, bool hasAlpha) {
            int total = width * height;

            switch (format)
            {
                case 0: // RGBA8888
                    Buffer.BlockCopy(source, 0, target, 0, Math.Min(source.Length, target.Length));
                    break;

                case 2: // ABGR8888
                    for (int i = 0; i < total; i++)
                    {
                        int src = i * 4;
                        int dst = i * 4;

                        if (src + 3 < source.Length && dst + 3 < target.Length)
                        {
                            target[dst] = source[src + 3]; // R = A
                            target[dst + 1] = source[src + 2]; // G = B
                            target[dst + 2] = source[src + 1]; // B = G
                            target[dst + 3] = source[src]; // A = R
                        }
                    }

                    break;

                case 12: // BGRA8888
                    for (int i = 0; i < total; i++)
                    {
                        int src = i * 4;
                        int dst = i * 4;

                        if (src + 3 < source.Length && dst + 3 < target.Length)
                        {
                            target[dst] = source[src + 2]; // R = B
                            target[dst + 1] = source[src + 1]; // G = G
                            target[dst + 2] = source[src]; // B = R
                            target[dst + 3] = source[src + 3]; // A = A
                        }
                    }

                    break;

                case 3: // RGB888
                case 4: // BGR888
                    bool isBGR = format == 4;
                    for (int i = 0; i < total; i++)
                    {
                        int src = i * 3;
                        int dst = i * 4;

                        if (src + 2 < source.Length && dst + 3 < target.Length)
                        {
                            if (isBGR)
                            {
                                target[dst] = source[src + 2]; // R = B
                                target[dst + 1] = source[src + 1]; // G = G
                                target[dst + 2] = source[src]; // B = R
                            }
                            else
                            {
                                target[dst] = source[src]; // R = R
                                target[dst + 1] = source[src + 1]; // G = G
                                target[dst + 2] = source[src + 2]; // B = B
                            }

                            target[dst + 3] = 255; // A
                        }
                    }

                    break;

                default:
                    for (int i = 0; i < total; i++) {
                        int dst = i * 4;

                        if (dst + 3 < target.Length) {
                            target[dst] = 255; // R
                            target[dst + 1] = 0; // G
                            target[dst + 2] = 255; // B
                            target[dst + 3] = 255; // A
                        }
                    }

                    break;
            }
        }

        private int GetImageSize(uint format, int width, int height) {
            if (width <= 0 || height <= 0) return 0;

            switch (format)
            {
                case 13: // DXT1
                    return Math.Max(8, (width + 3) / 4 * ((height + 3) / 4) * 8);
                case 14: // DXT3
                case 15: // DXT5
                    return Math.Max(16, (width + 3) / 4 * ((height + 3) / 4) * 16);
                case 3: // RGB888
                case 4: // BGR888
                    return width * height * 3;
                case 0: // RGBA8888
                case 2: // ABGR8888
                case 12: // BGRA8888
                    return width * height * 4;
                default:
                    return width * height * 4;
            }
        }

        private TextureFormat GetFormat(uint format, bool hasAlpha) {
            switch (format)
            {
                case 0: // RGBA8888
                case 2: // ABGR8888
                case 3: // RGB888
                case 4: // BGR888
                case 12: // BGRA8888
                    return TextureFormat.RGBA32;
                case 13:
                    return TextureFormat.DXT1;
                case 14: // DXT3 - Unity prefers DXT5
                case 15:
                    return TextureFormat.DXT5;
                default:
                    return TextureFormat.RGBA32;
            }
        }

        private int GetMipSize(uint format, int width, int height) {
            return this.GetImageSize(format, width, height);
        }

        #region ERROR TEXTURE

        private Texture2D GetErrorTexture() {
            if (this._textureCache.TryGetValue("__ERROR__", out Texture2D value)) return value;

            Texture2D texture = VPKReader.CreateErrorTexture();
            this._textureCache["__ERROR__"] = texture;

            return texture;
        }

        public static Texture2D CreateErrorTexture() {
            const int SIZE = 32;

            Texture2D texture = new Texture2D(SIZE, SIZE, TextureFormat.RGB24, false) {
                name = "INVALID-TEXTURE"
            };

            Color32[] colors = new Color32[SIZE * SIZE];

            Color32 color1 = new Color32(200, 0, 200, 255);
            Color32 color2 = new Color32(1, 1, 1, 255);

            for (int y = 0; y < SIZE; y++)
                for (int x = 0; x < SIZE; x++)
                {
                    bool isCheckerboard = (x / 8 + y / 8) % 2 == 0;
                    colors[y * SIZE + x] = isCheckerboard ? color1 : color2;
                }

            texture.alphaIsTransparency = false;
            texture.filterMode = FilterMode.Point;

            texture.SetPixels32(colors);
            texture.Apply();

            return texture;
        }

        #endregion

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