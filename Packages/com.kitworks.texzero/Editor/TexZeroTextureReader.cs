using System;
using System.Collections.Generic;
using KitWorks.TexZero.Core;
using UnityEditor;
using UnityEngine;

namespace KitWorks.TexZero.Editor
{
    public static class TexZeroTextureReader
    {
        private struct ReadCacheKey : IEquatable<ReadCacheKey>
        {
            public readonly int TextureId;
            public readonly bool LinearRead;
            public readonly bool IsNormalMap;
            public readonly int DesiredWidth;
            public readonly int DesiredHeight;

            public ReadCacheKey(int textureId, bool linearRead, bool isNormalMap, int desiredWidth, int desiredHeight)
            {
                TextureId = textureId;
                LinearRead = linearRead;
                IsNormalMap = isNormalMap;
                DesiredWidth = desiredWidth;
                DesiredHeight = desiredHeight;
            }

            public bool Equals(ReadCacheKey other) =>
                TextureId == other.TextureId &&
                LinearRead == other.LinearRead &&
                IsNormalMap == other.IsNormalMap &&
                DesiredWidth == other.DesiredWidth &&
                DesiredHeight == other.DesiredHeight;

            public override bool Equals(object obj) => obj is ReadCacheKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = TextureId;
                    h = (h * 397) ^ ((LinearRead ? 1 : 0) | (IsNormalMap ? 2 : 0));
                    h = (h * 397) ^ DesiredWidth;
                    h = (h * 397) ^ DesiredHeight;
                    return h;
                }
            }
        }

        private static int _readSessionDepth;
        private static readonly Dictionary<ReadCacheKey, RgbaImage> _sessionReadCache = new Dictionary<ReadCacheKey, RgbaImage>(32);
        private static readonly float[] Inv255Lut = BuildInv255Lut();

        private static float[] BuildInv255Lut()
        {
            var lut = new float[256];
            for (int i = 0; i < 256; i++) lut[i] = i * (1f / 255f);
            return lut;
        }

        /// <summary>
        /// Begins a scoped intra-bake GPU Blit read cache session (single-threaded, ref-counted).
        /// Eliminates duplicate Graphics.Blit + ReadPixels stalls when the same texture is read for analysis and baking.
        /// </summary>
        public static void BeginReadSession()
        {
            _readSessionDepth++;
        }

        public static void EndReadSession()
        {
            if (_readSessionDepth > 0) _readSessionDepth--;
            if (_readSessionDepth == 0) _sessionReadCache.Clear();
        }

        /// <summary>
        /// Reads perceptual sRGB RGBA pixels without modifying texture import settings.
        /// Prefers CPU GetPixels() when readable (works in -batchmode -nographics as well as normal Editor),
        /// falling back to a temporary sRGB RenderTexture blit for non-readable GPU textures.
        /// </summary>
        public static RgbaImage ReadRgbaImage(Texture2D texture, int maxWorkingSize = 512)
        {
            return ReadTextureInternal(texture, maxWorkingSize, linearRead: false, isNormalMap: false);
        }

        /// <summary>
        /// Reads a linear grayscale/mask texture without sRGB gamma conversion.
        /// </summary>
        public static RgbaImage ReadLinearMaskImage(Texture2D texture, int maxWorkingSize = 256)
        {
            return ReadTextureInternal(texture, maxWorkingSize, linearRead: true, isNormalMap: false);
        }

        /// <summary>
        /// Reads a Unity Normal Map (handles both DXT5nm swizzled (A=nx, G=ny) and standard RG tangent-space normal maps)
        /// into normalized [0,1] (R=nx*0.5+0.5, G=ny*0.5+0.5, B=nz*0.5+0.5, A=1).
        /// </summary>
        public static RgbaImage ReadNormalImage(Texture2D texture, int maxWorkingSize = 256)
        {
            return ReadTextureInternal(texture, maxWorkingSize, linearRead: true, isNormalMap: true);
        }

        private static RgbaImage ReadTextureInternal(Texture2D texture, int maxWorkingSize, bool linearRead, bool isNormalMap)
        {
            if (texture == null) return null;

            int srcW = texture.width;
            int srcH = texture.height;
            if (srcW <= 0 || srcH <= 0) return null;

            int desiredW = Math.Min(srcW, maxWorkingSize);
            int desiredH = Math.Min(srcH, maxWorkingSize);
            // Key by exact (TextureId, LinearRead, IsNormalMap, desiredW, desiredH) so GPU Graphics.Blit at 256px
            // is NEVER silently replaced by CPU ResizeBilinear(256,256) from a 2048px read (prevents ±1 LSB hash drift
            // when multiple materials share the same _MainTex, e.g. Manuka_face + Manuka_option!).
            var cacheKey = new ReadCacheKey(texture.GetInstanceID(), linearRead, isNormalMap, desiredW, desiredH);

            if (_readSessionDepth > 0 && _sessionReadCache.TryGetValue(cacheKey, out RgbaImage cached))
            {
                return cached;
            }

            bool isDxt5nm = false;
            if (isNormalMap)
            {
                string path = AssetDatabase.GetAssetPath(texture);
                bool importerNormal = false;
                if (!string.IsNullOrEmpty(path))
                {
                    var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                    if (importer != null && importer.textureType == TextureImporterType.NormalMap)
                        importerNormal = true;
                }
                if (importerNormal &&
                    (texture.format == TextureFormat.DXT5 ||
                     texture.format == TextureFormat.DXT5Crunched ||
                     texture.format == TextureFormat.BC7))
                {
                    isDxt5nm = true;
                }
            }

            RgbaImage raw;
            if (texture.isReadable)
            {
                Color[] cols = texture.GetPixels();
                raw = new RgbaImage(srcW, srcH);
                float[] dst = raw.Pixels;
                for (int i = 0; i < cols.Length; i++)
                {
                    int o = i * 4;
                    dst[o] = cols[i].r;
                    dst[o + 1] = cols[i].g;
                    dst[o + 2] = cols[i].b;
                    dst[o + 3] = cols[i].a;
                }
                if (srcW > maxWorkingSize || srcH > maxWorkingSize)
                {
                    raw = raw.ResizeBilinear(Math.Min(srcW, maxWorkingSize), Math.Min(srcH, maxWorkingSize));
                }
            }
            else
            {
                int readW = Math.Min(srcW, maxWorkingSize);
                int readH = Math.Min(srcH, maxWorkingSize);

                RenderTexture prev = RenderTexture.active;
                RenderTextureReadWrite rw = linearRead ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB;
                RenderTexture rt = RenderTexture.GetTemporary(readW, readH, 0, RenderTextureFormat.ARGB32, rw);
                try
                {
                    Graphics.Blit(texture, rt);
                    RenderTexture.active = rt;
                    var tmp = new Texture2D(readW, readH, TextureFormat.RGBA32, false, linearRead);
                    try
                    {
                        tmp.ReadPixels(new Rect(0, 0, readW, readH), 0, 0, false);
                        var raw32 = tmp.GetRawTextureData<Color32>();
                        int pixCount = readW * readH;
                        raw = new RgbaImage(readW, readH);
                        float[] dst = raw.Pixels;
                        float[] lut = Inv255Lut;
                        for (int i = 0; i < pixCount; i++)
                        {
                            Color32 c = raw32[i];
                            int o = i * 4;
                            dst[o] = lut[c.r];
                            dst[o + 1] = lut[c.g];
                            dst[o + 2] = lut[c.b];
                            dst[o + 3] = lut[c.a];
                        }
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(tmp);
                    }
                }
                finally
                {
                    RenderTexture.active = prev;
                    RenderTexture.ReleaseTemporary(rt);
                }
            }

            if (isNormalMap && raw != null)
            {
                // Auto-detect DXT5nm even for runtime-created/untracked textures: DXT5nm has R ~= 1.0 everywhere while A varies
                float[] p = raw.Pixels;
                int n = raw.Width * raw.Height;
                if (!isDxt5nm)
                {
                    double sumR = 0, varR = 0, varA = 0, sumA = 0;
                    for (int i = 0; i < n; i++) { sumR += p[i * 4]; sumA += p[i * 4 + 3]; }
                    double meanR = sumR / n, meanA = sumA / n;
                    for (int i = 0; i < n; i++)
                    {
                        double dr = p[i * 4] - meanR;
                        double da = p[i * 4 + 3] - meanA;
                        varR += dr * dr;
                        varA += da * da;
                    }
                    if (meanR > 0.96 && varR < 1e-4 && varA > 1e-4)
                        isDxt5nm = true;
                }

                if (isDxt5nm)
                {
                    for (int i = 0; i < n; i++)
                    {
                        int o = i * 4;
                        float nx01 = p[o + 3];
                        float ny01 = p[o + 1];
                        float nx = nx01 * 2f - 1f;
                        float ny = ny01 * 2f - 1f;
                        float nz = Mathf.Sqrt(Mathf.Clamp01(1f - nx * nx - ny * ny));
                        p[o] = nx01;
                        p[o + 1] = ny01;
                        p[o + 2] = nz * 0.5f + 0.5f;
                        p[o + 3] = 1f;
                    }
                }
            }

            if (_readSessionDepth > 0 && raw != null)
            {
                _sessionReadCache[cacheKey] = raw;
            }

            return raw;
        }

        /// <summary>
        /// Extracts all active UV0 coordinates used by the submeshes referencing a given material.
        /// Used for Active-UV Tight Crop computation.
        /// </summary>
        public static List<Float2> ExtractActiveSubmeshUvs(List<(Renderer renderer, int submeshIndex)> users)
        {
            var uvs = new List<Float2>();
            if (users == null || users.Count == 0) return uvs;

            for (int u = 0; u < users.Count; u++)
            {
                Renderer r = users[u].renderer;
                int smIdx = users[u].submeshIndex;
                Mesh mesh = null;
                if (r is SkinnedMeshRenderer smr) mesh = smr.sharedMesh;
                else if (r is MeshRenderer mr)
                {
                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf != null) mesh = mf.sharedMesh;
                }
                if (mesh == null || smIdx < 0 || smIdx >= mesh.subMeshCount) continue;

                Vector2[] meshUvs = mesh.uv;
                if (meshUvs == null || meshUvs.Length == 0) continue;

                int[] tris = mesh.GetTriangles(smIdx);
                for (int t = 0; t < tris.Length; t++)
                {
                    int vIdx = tris[t];
                    if (vIdx >= 0 && vIdx < meshUvs.Length)
                    {
                        Vector2 uv = meshUvs[vIdx];
                        uvs.Add(new Float2(uv.x, uv.y));
                    }
                }
            }
            return uvs;
        }

        /// <summary>
        /// Extracts deterministic submesh UV0 &amp; triangle inputs across all renderers referencing a material.
        /// Used for Adaptive 1024 active-tile masking and Importance-Based UV Repacking (UV3).
        /// </summary>
        public static List<UvSubmeshInput> ExtractSubmeshUvInputs(
            List<(Renderer renderer, int submeshIndex)> users,
            out List<Mesh> uniqueMeshes)
        {
            uniqueMeshes = new List<Mesh>();
            var inputs = new List<UvSubmeshInput>();
            if (users == null || users.Count == 0) return inputs;

            var meshToIdx = new Dictionary<Mesh, int>();
            var uvCache = new Dictionary<Mesh, Float2[]>();
            var seenSubmeshes = new HashSet<(int, int)>();

            for (int u = 0; u < users.Count; u++)
            {
                Renderer r = users[u].renderer;
                int smIdx = users[u].submeshIndex;
                Mesh mesh = null;
                if (r is SkinnedMeshRenderer smr) mesh = smr.sharedMesh;
                else if (r is MeshRenderer mr)
                {
                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf != null) mesh = mf.sharedMesh;
                }
                if (mesh == null || smIdx < 0 || smIdx >= mesh.subMeshCount) continue;

                if (!meshToIdx.TryGetValue(mesh, out int mIdx))
                {
                    mIdx = uniqueMeshes.Count;
                    meshToIdx[mesh] = mIdx;
                    uniqueMeshes.Add(mesh);
                }

                if (!seenSubmeshes.Add((mIdx, smIdx))) continue;

                if (!uvCache.TryGetValue(mesh, out Float2[] uvArr))
                {
                    Vector2[] rawUv = mesh.uv;
                    if (rawUv == null || rawUv.Length == 0) continue;
                    uvArr = new Float2[rawUv.Length];
                    for (int i = 0; i < rawUv.Length; i++)
                        uvArr[i] = new Float2(rawUv[i].x, rawUv[i].y);
                    uvCache[mesh] = uvArr;
                }

                int[] tris = mesh.GetTriangles(smIdx);
                if (tris == null || tris.Length < 3) continue;

                inputs.Add(new UvSubmeshInput
                {
                    MeshIndex = mIdx,
                    SubmeshIndex = smIdx,
                    Uv0 = uvArr,
                    Triangles = tris
                });
            }

            return inputs;
        }

        /// <summary>
        /// Extracts a flat list of triangle UV triplets (3 Float2s per triangle) for conservative active-tile masking.
        /// </summary>
        public static List<Float2> ExtractActiveSubmeshTriangleUvs(List<(Renderer renderer, int submeshIndex)> users)
        {
            var triUvs = new List<Float2>();
            List<UvSubmeshInput> inputs = ExtractSubmeshUvInputs(users, out _);
            for (int i = 0; i < inputs.Count; i++)
            {
                UvSubmeshInput sm = inputs[i];
                int[] tris = sm.Triangles;
                IReadOnlyList<Float2> uvs = sm.Uv0;
                int uvCount = uvs.Count;
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                    if (i0 < 0 || i0 >= uvCount || i1 < 0 || i1 >= uvCount || i2 < 0 || i2 >= uvCount) continue;
                    triUvs.Add(uvs[i0]);
                    triUvs.Add(uvs[i1]);
                    triUvs.Add(uvs[i2]);
                }
            }
            return triUvs;
        }

        public static Texture2D ToUnityTexture(RgbaImage image, string name = "TexZeroPreview")
        {
            var tex = new Texture2D(image.Width, image.Height, TextureFormat.RGBA32, false, false);
            tex.name = name;
            int n = image.Width * image.Height;
            var cols = new Color[n];
            float[] src = image.Pixels;
            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                cols[i] = new Color(src[o], src[o + 1], src[o + 2], src[o + 3]);
            }
            tex.SetPixels(cols);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>
        /// Phase 14/21: Creates a bit-exact linear uncompressed RGFloat (8 B/texel = 2x uint32) DataTexture
        /// (mipChain: false, linear: true, FilterMode.Point, TextureWrapMode.Clamp, anisoLevel = 0) via LoadRawTextureData
        /// for zero unpack ALU 8B 1-Load via HLSL asuint(_TZ_DataTex.Load(int3((wordIdx >> 1) &amp; 127, wordIdx >> 8, 0))).
        /// </summary>
        public static Texture2D CreateDataTexture2D(TexZeroDataTextureBlob blob, string name = "TexZeroDataTex")
        {
            if (blob == null || blob.Rgba32Bytes == null || blob.Width <= 0 || blob.Height <= 0)
                return null;
            var tex = new Texture2D(blob.Width, blob.Height, TextureFormat.RGFloat, mipChain: false, linear: true);
            tex.name = string.IsNullOrEmpty(name) ? "TexZeroDataTex" : name;
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.anisoLevel = 0;
            tex.LoadRawTextureData(blob.Rgba32Bytes);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            return tex;
        }

        /// <summary>
        /// Phase 11/22: Non-destructively creates an aspect-preserving, mipmapped, GPU-compressed downscaled Texture2D
        /// for zero-bake Tex2DCrispEdge mode (1024px / 512px / 256px). Never mutates the source Texture2D asset.
        /// </summary>
        public static Texture2D CreateDownscaledTexture2D(Texture2D source, int maxDimension, bool compress = true)
        {
            return CreateDownscaledTexture2D(source, maxDimension, compress, isNormalMap: false, isSrgb: true);
        }

        /// <summary>
        /// Phase 22: Non-destructively downscales any main or secondary Texture2D slot (sRGB color, linear mask,
        /// or tangent-space normal map with PC DXT5nm swizzle preservation), compresses to BC7/DXT5, and enables Streaming Mipmaps.
        /// </summary>
        public static Texture2D CreateDownscaledTexture2D(
            Texture2D source,
            int maxDimension,
            bool compress,
            bool isNormalMap,
            bool isSrgb)
        {
            if (source == null || maxDimension <= 0) return source;
            int srcW = source.width;
            int srcH = source.height;
            if (srcW <= maxDimension && srcH <= maxDimension) return source;

            string assetPath = AssetDatabase.GetAssetPath(source);
            if (!string.IsNullOrEmpty(assetPath))
            {
                var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (importer != null)
                {
                    if (importer.textureType == TextureImporterType.NormalMap) isNormalMap = true;
                    isSrgb = !isNormalMap && importer.sRGBTexture;
                }
            }

            float scale = (float)maxDimension / Math.Max(srcW, srcH);
            int dstW = Math.Max(4, (int)Math.Round(srcW * scale));
            int dstH = Math.Max(4, (int)Math.Round(srcH * scale));
            if (compress)
            {
                dstW = Math.Max(4, (dstW + 2) & ~3);
                dstH = Math.Max(4, (dstH + 2) & ~3);
            }

            RgbaImage img = isNormalMap
                ? ReadNormalImage(source, maxDimension)
                : (isSrgb ? ReadRgbaImage(source, maxDimension) : ReadLinearMaskImage(source, maxDimension));
            if (img == null) return source;
            if (img.Width != dstW || img.Height != dstH)
                img = img.ResizeBilinear(dstW, dstH);

            var downTex = new Texture2D(dstW, dstH, TextureFormat.RGBA32, mipChain: true, linear: !isSrgb || isNormalMap);
            downTex.name = source.name + "_TZ" + maxDimension;
            downTex.filterMode = FilterMode.Bilinear;
            downTex.wrapMode = source.wrapMode;
            downTex.anisoLevel = source.anisoLevel;

            int n = dstW * dstH;
            var cols = new Color[n];
            float[] src = img.Pixels;
            if (isNormalMap)
            {
                // PC Unity UnpackNormalmapRGorAG expects DXT5nm (R=1, G=ny, B=1, A=nx)
                for (int i = 0; i < n; i++)
                {
                    int o = i * 4;
                    cols[i] = new Color(1f, src[o + 1], 1f, src[o]);
                }
            }
            else
            {
                for (int i = 0; i < n; i++)
                {
                    int o = i * 4;
                    cols[i] = new Color(src[o], src[o + 1], src[o + 2], src[o + 3]);
                }
            }
            downTex.SetPixels(cols);
            downTex.Apply(updateMipmaps: true, makeNoLongerReadable: false);

            if (compress && (dstW & 3) == 0 && (dstH & 3) == 0)
            {
                try
                {
                    EditorUtility.CompressTexture(downTex, TextureFormat.BC7, TextureCompressionQuality.Normal);
                    downTex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                }
                catch
                {
                    try
                    {
                        EditorUtility.CompressTexture(downTex, TextureFormat.DXT5, TextureCompressionQuality.Normal);
                        downTex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                    }
                    catch { }
                }
            }

            EnableStreamingMipmapsOnTexture(downTex);
            return downTex;
        }

        private static void EnableStreamingMipmapsOnTexture(Texture2D tex)
        {
            if (tex == null) return;
            try
            {
                using (var so = new SerializedObject(tex))
                {
                    SerializedProperty prop = so.FindProperty("m_StreamingMipmaps");
                    if (prop != null && !prop.boolValue)
                    {
                        prop.boolValue = true;
                        so.ApplyModifiedPropertiesWithoutUndo();
                    }
                }
            }
            catch { }
        }

        /// <summary>
        /// Phase 13: Non-destructively creates an aspect-preserving, mipmapped downscaled Texture2D for
        /// Quest / Android / iOS DownscaleTexturesOnlyOnMobile mode without changing any material shader.
        /// Preserves normal-map encoding and sRGB/linear color space.
        /// </summary>
        public static Texture2D CreateDownscaledTexture2DForMobile(
            Texture2D source,
            int maxDimension,
            bool isNormalMap = false,
            bool isSrgb = true)
        {
            if (source == null || maxDimension <= 0) return source;
            int srcW = source.width;
            int srcH = source.height;
            if (srcW <= maxDimension && srcH <= maxDimension) return source;

            // Detect importer settings if available
            string assetPath = AssetDatabase.GetAssetPath(source);
            if (!string.IsNullOrEmpty(assetPath))
            {
                var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (importer != null)
                {
                    if (importer.textureType == TextureImporterType.NormalMap) isNormalMap = true;
                    isSrgb = !isNormalMap && importer.sRGBTexture;
                }
            }

            float scale = (float)maxDimension / Math.Max(srcW, srcH);
            int dstW = Math.Max(4, ((int)Math.Round(srcW * scale) + 2) & ~3);
            int dstH = Math.Max(4, ((int)Math.Round(srcH * scale) + 2) & ~3);

            RgbaImage img = isNormalMap
                ? ReadNormalImage(source, maxDimension)
                : (isSrgb ? ReadRgbaImage(source, maxDimension) : ReadLinearMaskImage(source, maxDimension));
            if (img == null) return source;
            if (img.Width != dstW || img.Height != dstH)
                img = img.ResizeBilinear(dstW, dstH);

            var downTex = new Texture2D(dstW, dstH, TextureFormat.RGBA32, mipChain: true, linear: !isSrgb);
            downTex.name = source.name + "_TZMobile" + maxDimension;
            downTex.filterMode = source.filterMode;
            downTex.wrapMode = source.wrapMode;
            downTex.anisoLevel = source.anisoLevel;

            int n = dstW * dstH;
            var cols = new Color[n];
            float[] src = img.Pixels;
            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                cols[i] = new Color(src[o], src[o + 1], src[o + 2], src[o + 3]);
            }
            downTex.SetPixels(cols);
            downTex.Apply(updateMipmaps: true, makeNoLongerReadable: false);

            if ((dstW & 3) == 0 && (dstH & 3) == 0)
            {
                bool compressed = false;
                BuildTarget activeBt = EditorUserBuildSettings.activeBuildTarget;
                if (activeBt == BuildTarget.Android || activeBt == BuildTarget.iOS)
                {
                    try
                    {
                        EditorUtility.CompressTexture(downTex, TextureFormat.ASTC_6x6, TextureCompressionQuality.Normal);
                        downTex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                        compressed = true;
                    }
                    catch { }
                }
                if (!compressed)
                {
                    try
                    {
                        EditorUtility.CompressTexture(downTex, TextureFormat.BC7, TextureCompressionQuality.Normal);
                        downTex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                        compressed = true;
                    }
                    catch
                    {
                        try
                        {
                            EditorUtility.CompressTexture(downTex, TextureFormat.DXT5, TextureCompressionQuality.Normal);
                            downTex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                        }
                        catch { }
                    }
                }
            }

            EnableStreamingMipmapsOnTexture(downTex);
            return downTex;
        }

        public static TextureMemoryFormat InferMemoryFormat(Texture2D texture)
        {
            if (texture == null) return TextureMemoryFormat.BC7_1Bpp;
            switch (texture.format)
            {
                case TextureFormat.DXT1:
                case TextureFormat.DXT1Crunched:
                    return TextureMemoryFormat.BC1_0_5Bpp;
                case TextureFormat.ASTC_6x6:
                    return TextureMemoryFormat.ASTC6x6_0_44Bpp;
                case TextureFormat.RGBA32:
                case TextureFormat.ARGB32:
                case TextureFormat.BGRA32:
                case TextureFormat.RGB24:
                    return TextureMemoryFormat.RGBA32_4Bpp;
                case TextureFormat.RGFloat:
                    return TextureMemoryFormat.RGFloat_8Bpp;
                case TextureFormat.RGBAFloat:
                    return TextureMemoryFormat.RGBAFloat_16Bpp;
                default:
                    return TextureMemoryFormat.BC7_1Bpp;
            }
        }

        public static long EstimateTextureMemoryBytes(Texture2D texture)
        {
            if (texture == null) return 0L;
            bool hasMips = texture.mipmapCount > 1;
            TextureMemoryFormat fmt = InferMemoryFormat(texture);
            return VramEstimator.EstimateTextureBytes(texture.width, texture.height, fmt, hasMips);
        }
    }
}
