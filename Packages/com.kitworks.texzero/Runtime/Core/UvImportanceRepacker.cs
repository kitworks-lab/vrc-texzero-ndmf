using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace KitWorks.TexZero.Core
{
    public sealed class UvSubmeshInput
    {
        public int MeshIndex;
        public int SubmeshIndex;
        public IReadOnlyList<Float2> Uv0;
        public int[] Triangles;
    }

    public sealed class UvRepackedIsland
    {
        public int IslandId;
        public float OrigMinU;
        public float OrigMinV;
        public float OrigMaxU;
        public float OrigMaxV;
        public float OrigWidth => Math.Max(1e-5f, OrigMaxU - OrigMinU);
        public float OrigHeight => Math.Max(1e-5f, OrigMaxV - OrigMinV);

        public float ImportanceScore;
        public float GradEnergy;
        public float ColorStdDev;
        public bool IsSolid;

        // Packed pixel rect in [0, TargetResolution)
        public int DstX;
        public int DstY;
        public int DstW;
        public int DstH;

        /// <summary>Linear texel density multiplier vs original [0,1] UV space (e.g. 1.8x = 1.8x more texels per axis).</summary>
        public float LinearDensityMultiplier;
    }

    public sealed class MeshUvRemap
    {
        public int MeshIndex;
        public int[] VertexIndices;
        public Float2[] RepackedUv;
    }

    public sealed class UvRepackLayout
    {
        public bool WasSkipped;
        public string SkipReason;
        public int TargetResolution;
        public int Padding;
        public int IslandCount;
        public int SolidIslandCount;
        public float OriginalUsedUvAreaFraction;
        public float ActiveAtlasFillFraction;
        public float AverageDensityMultiplier;
        public float ImportanceWeightedDensityMultiplier;
        public float MaxImportantIslandDensityMultiplier;
        public string LayoutHash;
        public double LayoutTimeMs;

        public readonly List<UvRepackedIsland> Islands = new List<UvRepackedIsland>();
        public readonly List<MeshUvRemap> MeshRemaps = new List<MeshUvRemap>();
        /// <summary>Repacked triangle UV triplets (3 Float2s per triangle) ready for active-tile mask generation.</summary>
        public readonly List<Float2> RepackedTriangleUvs = new List<Float2>();

        // Internal map from (MeshIndex, VertexIndex) -> Island index for fast resampling
        internal Dictionary<long, int> VertexToIsland;
    }

    /// <summary>
    /// Phase 19: Reusable multi-slot UV repack session for a single material layout.
    /// Holds an optional GPU-resident coverage context (built once, reused across MainTex + all secondary slots)
    /// and transparently falls back to the deterministic CPU implementation when GPU is unavailable.
    /// </summary>
    public sealed class UvRepackGpuSession : IDisposable
    {
        private readonly UvRepackLayout _layout;
        private readonly IReadOnlyList<UvSubmeshInput> _submeshes;
        private ITexZeroGpuUvRepackContext _context;
        private bool _disposed;

        internal UvRepackGpuSession(
            UvRepackLayout layout,
            IReadOnlyList<UvSubmeshInput> submeshes,
            ITexZeroGpuUvRepackContext context)
        {
            _layout = layout;
            _submeshes = submeshes;
            _context = context;
        }

        public bool UsesGpu => !_disposed && _context != null;
        public int GpuResampleCalls => _context != null ? _context.ResampleCallCount : 0;

        /// <summary>
        /// Resamples a single texture slot (MainTex or secondary mask/normal/emission) using the cached
        /// GPU coverage map when available, or deterministic CPU fallback otherwise.
        /// When <paramref name="outputResolution"/> is in (0, TargetResolution), downsamples directly on GPU
        /// before readback (cutting secondary PCIe transfer &amp; managed allocations up to 64x).
        /// </summary>
        public RgbaImage ResampleSlot(RgbaImage fullResSourceImage, int outputResolution = 0)
        {
            if (_layout == null || _layout.WasSkipped || fullResSourceImage == null)
                return fullResSourceImage;

            int res = _layout.TargetResolution;
            int effOutRes = (outputResolution > 0 && outputResolution < res) ? outputResolution : res;

            if (!_disposed && _context != null)
            {
                int dilatePasses = Math.Max(6, _layout.Padding + 2);
                uint[] srcRgba8 = UvImportanceRepacker.PackRgba8(fullResSourceImage);
                var outRgba8 = new uint[effOutRes * effOutRes];
                if (_context.TryResampleAndDilateSlot(
                    srcRgba8,
                    fullResSourceImage.Width,
                    fullResSourceImage.Height,
                    dilatePasses,
                    effOutRes,
                    outRgba8))
                {
                    return UvImportanceRepacker.UnpackRgba8(outRgba8, effOutRes, effOutRes);
                }
            }

            RgbaImage cpuImg = UvImportanceRepacker.ResampleRepackedImageCpu(_layout, _submeshes, fullResSourceImage);
            if (cpuImg != null && effOutRes < cpuImg.Width)
                return cpuImg.ResizeBilinear(effOutRes, effOutRes);
            return cpuImg;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_context != null)
            {
                _context.Dispose();
                _context = null;
            }
        }
    }

    /// <summary>
    /// Non-destructive importance-based UV repacker for NDMF runtime shader encoding.
    /// Zero vertex/triangle additions, 100% BlendShape &amp; BoneWeight preservation (writes repacked UVs to UV3 / TEXCOORD3
    /// so UV0 remains untouched for KeepTexture normal maps &amp; secondary slots).
    /// Eliminates wasted atlas margins, shrinks solid/low-frequency islands, enlarges high-detail islands (eyes, plaid,
    /// bangs, logos), packs via MaxRects-BSSF aligned to 4px blocks, and resamples with triangle-masked edge dilation.
    /// </summary>
    public static class UvImportanceRepacker
    {
        private struct RectInt
        {
            public int X, Y, W, H;
            public RectInt(int x, int y, int w, int h) { X = x; Y = y; W = w; H = h; }
        }

        private sealed class RawIsland
        {
            public readonly List<long> VertKeys = new List<long>();
            public float MinU = float.MaxValue, MinV = float.MaxValue;
            public float MaxU = float.MinValue, MaxV = float.MinValue;
            public float TriArea;
        }

        public static UvRepackLayout ComputeLayout(
            IReadOnlyList<UvSubmeshInput> submeshes,
            RgbaImage sourceImage,
            int targetResolution = 1024,
            int padding = 6,
            bool skipSingleFullCanvasIsland = true)
        {
            var sw = Stopwatch.StartNew();
            var layout = new UvRepackLayout
            {
                TargetResolution = Math.Max(128, targetResolution),
                Padding = Math.Max(4, padding)
            };

            if (submeshes == null || submeshes.Count == 0 || sourceImage == null)
            {
                layout.WasSkipped = true;
                layout.SkipReason = "No submeshes or source image";
                return layout;
            }

            // 1. Validate all referenced vertex UVs (skip tiled/wrapping/UDIM UVs outside [0,1]!)
            var vertKeyToLocal = new Dictionary<long, int>(4096);
            var localVertKeys = new List<long>(4096);
            var localUv0 = new List<Float2>(4096);
            var allTrisLocal = new List<(int a, int b, int c)>(4096);

            for (int s = 0; s < submeshes.Count; s++)
            {
                UvSubmeshInput sm = submeshes[s];
                if (sm == null || sm.Uv0 == null || sm.Triangles == null || sm.Triangles.Length < 3) continue;
                int uvCount = sm.Uv0.Count;
                int[] tris = sm.Triangles;

                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                    if (i0 < 0 || i0 >= uvCount || i1 < 0 || i1 >= uvCount || i2 < 0 || i2 >= uvCount)
                        continue;

                    Float2 u0 = sm.Uv0[i0];
                    Float2 u1 = sm.Uv0[i1];
                    Float2 u2 = sm.Uv0[i2];

                    if (!IsSafeUnitUv(u0) || !IsSafeUnitUv(u1) || !IsSafeUnitUv(u2))
                    {
                        layout.WasSkipped = true;
                        layout.SkipReason = "UV coordinates outside [0,1] (tiled/UDIM wrap)";
                        return layout;
                    }

                    int l0 = GetOrAddLocalVert(sm.MeshIndex, i0, u0, vertKeyToLocal, localVertKeys, localUv0);
                    int l1 = GetOrAddLocalVert(sm.MeshIndex, i1, u1, vertKeyToLocal, localVertKeys, localUv0);
                    int l2 = GetOrAddLocalVert(sm.MeshIndex, i2, u2, vertKeyToLocal, localVertKeys, localUv0);
                    allTrisLocal.Add((l0, l1, l2));
                }
            }

            if (allTrisLocal.Count == 0 || localVertKeys.Count == 0)
            {
                layout.WasSkipped = true;
                layout.SkipReason = "No valid UV triangles";
                return layout;
            }

            // 2. Connected components (UV islands) via Union-Find over shared mesh vertices
            int vCount = localVertKeys.Count;
            var parent = new int[vCount];
            for (int i = 0; i < vCount; i++) parent[i] = i;

            for (int t = 0; t < allTrisLocal.Count; t++)
            {
                var tri = allTrisLocal[t];
                Union(parent, tri.a, tri.b);
                Union(parent, tri.b, tri.c);
            }

            var rootToRaw = new Dictionary<int, RawIsland>();
            var rawIslands = new List<RawIsland>();

            for (int v = 0; v < vCount; v++)
            {
                int r = Find(parent, v);
                if (!rootToRaw.TryGetValue(r, out RawIsland isl))
                {
                    isl = new RawIsland();
                    rootToRaw[r] = isl;
                    rawIslands.Add(isl);
                }
                isl.VertKeys.Add(localVertKeys[v]);
                Float2 uv = ClampUv01(localUv0[v]);
                if (uv.X < isl.MinU) isl.MinU = uv.X;
                if (uv.X > isl.MaxU) isl.MaxU = uv.X;
                if (uv.Y < isl.MinV) isl.MinV = uv.Y;
                if (uv.Y > isl.MaxV) isl.MaxV = uv.Y;
            }

            for (int t = 0; t < allTrisLocal.Count; t++)
            {
                var tri = allTrisLocal[t];
                int r = Find(parent, tri.a);
                Float2 a = localUv0[tri.a], b = localUv0[tri.b], c = localUv0[tri.c];
                float area = 0.5f * Math.Abs((b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y));
                rootToRaw[r].TriArea += area;
            }

            // 3. Merge overlapping/mirrored UV islands (e.g. L/R symmetrical sleeves, eyes, hands sharing identical UV space!)
            // Deterministic sort by (MinU, MinV, MaxU, MaxV) before merging
            rawIslands.Sort((x, y) =>
            {
                int c = x.MinU.CompareTo(y.MinU);
                if (c != 0) return c;
                c = x.MinV.CompareTo(y.MinV);
                if (c != 0) return c;
                c = y.MaxU.CompareTo(x.MaxU);
                return c != 0 ? c : y.MaxV.CompareTo(x.MaxV);
            });

            var mergedIslands = new List<RawIsland>(rawIslands.Count);
            var consumed = new bool[rawIslands.Count];
            for (int i = 0; i < rawIslands.Count; i++)
            {
                if (consumed[i]) continue;
                RawIsland baseIsl = rawIslands[i];
                consumed[i] = true;

                bool mergedAny = true;
                while (mergedAny)
                {
                    mergedAny = false;
                    for (int j = i + 1; j < rawIslands.Count; j++)
                    {
                        if (consumed[j]) continue;
                        if (BoxesOverlapStrongly(baseIsl, rawIslands[j], overlapThreshold: 0.45f))
                        {
                            RawIsland other = rawIslands[j];
                            baseIsl.VertKeys.AddRange(other.VertKeys);
                            baseIsl.MinU = Math.Min(baseIsl.MinU, other.MinU);
                            baseIsl.MinV = Math.Min(baseIsl.MinV, other.MinV);
                            baseIsl.MaxU = Math.Max(baseIsl.MaxU, other.MaxU);
                            baseIsl.MaxV = Math.Max(baseIsl.MaxV, other.MaxV);
                            baseIsl.TriArea += other.TriArea;
                            consumed[j] = true;
                            mergedAny = true;
                        }
                    }
                }
                mergedIslands.Add(baseIsl);
            }

            // If there is only 1 island already covering > 90% of the canvas, repacking cannot gain density
            if (skipSingleFullCanvasIsland && mergedIslands.Count == 1)
            {
                RawIsland only = mergedIslands[0];
                float area = (only.MaxU - only.MinU) * (only.MaxV - only.MinV);
                if (area > 0.90f)
                {
                    layout.WasSkipped = true;
                    layout.SkipReason = "Single full-canvas island (already optimal)";
                    return layout;
                }
            }

            // 4. Compute per-island importance score (high-frequency gradient energy + color variance) on sourceImage
            // Use a fast 512px analysis copy if source is larger, keeping layout computation < 15 ms!
            RgbaImage analysisImg = (sourceImage.Width > 512 || sourceImage.Height > 512)
                ? sourceImage.ResizeBilinear(Math.Min(512, sourceImage.Width), Math.Min(512, sourceImage.Height))
                : sourceImage;

            var vertexToIsland = new Dictionary<long, int>(vCount);
            float origUsedArea = 0f;
            int solidCount = 0;

            for (int i = 0; i < mergedIslands.Count; i++)
            {
                RawIsland raw = mergedIslands[i];
                for (int k = 0; k < raw.VertKeys.Count; k++)
                    vertexToIsland[raw.VertKeys[k]] = i;

                float w = Math.Max(1f / layout.TargetResolution, raw.MaxU - raw.MinU);
                float h = Math.Max(1f / layout.TargetResolution, raw.MaxV - raw.MinV);
                origUsedArea += w * h;

                AnalyzeIslandContent(analysisImg, raw.MinU, raw.MinV, raw.MaxU, raw.MaxV,
                    out float gradEnergy, out float stdDev, out float maxDev);

                bool isSolid = maxDev <= 0.025f && stdDev <= 0.012f;
                if (isSolid) solidCount++;

                // Importance density weight:
                //   - Solid islands shrink to tiny patches (so complex islands get maximum canvas!)
                //   - High-frequency islands (eyes, plaid, lace, bangs, text) get up to ~3x linear density priority
                float importance = isSolid
                    ? 0.04f
                    : ClampFloat(0.28f + 7.5f * gradEnergy + 2.8f * stdDev, 0.22f, 4.2f);

                layout.Islands.Add(new UvRepackedIsland
                {
                    IslandId = i,
                    OrigMinU = raw.MinU,
                    OrigMinV = raw.MinV,
                    OrigMaxU = Math.Max(raw.MinU + 1e-4f, raw.MaxU),
                    OrigMaxV = Math.Max(raw.MinV + 1e-4f, raw.MaxV),
                    GradEnergy = gradEnergy,
                    ColorStdDev = stdDev,
                    IsSolid = isSolid,
                    ImportanceScore = importance
                });
            }

            layout.IslandCount = layout.Islands.Count;
            layout.SolidIslandCount = solidCount;
            layout.OriginalUsedUvAreaFraction = Math.Min(1f, origUsedArea);
            layout.VertexToIsland = vertexToIsland;

            // 5. Binary-search global scale multiplier S using MaxRects-BSSF (4px-aligned for BC1/DCT block hygiene!)
            int res = layout.TargetResolution;
            int pad = ((layout.Padding + 3) / 4) * 4; // 4px-aligned padding (e.g. 8px)
            if (pad < 4) pad = 4;

            var desiredW = new float[layout.Islands.Count];
            var desiredH = new float[layout.Islands.Count];
            double totalDesiredArea = 0.0;

            for (int i = 0; i < layout.Islands.Count; i++)
            {
                UvRepackedIsland isl = layout.Islands[i];
                if (isl.IsSolid)
                {
                    // Tiny 12x12 patch in 1024px space -> frees huge space for important islands!
                    desiredW[i] = 12f;
                    desiredH[i] = 12f;
                }
                else
                {
                    float linWeight = (float)Math.Sqrt(isl.ImportanceScore);
                    // Preserve exact aspect ratio of every island so circles/eyes stay distortion-free!
                    desiredW[i] = Math.Max(12f, isl.OrigWidth * res * linWeight);
                    desiredH[i] = Math.Max(12f, isl.OrigHeight * res * linWeight);
                }
                totalDesiredArea += (desiredW[i] + pad) * (desiredH[i] + pad);
            }

            float initScale = totalDesiredArea > 1.0 ? (float)Math.Sqrt((res * (double)res * 0.90) / totalDesiredArea) : 1f;
            float lo = 0.05f;
            float hi = Math.Max(initScale * 2.5f, 4.0f);
            RectInt[] bestPlacement = null;

            // Ensure lo always fits
            while (lo > 0.005f && !TryPackMaxRects(layout.Islands, desiredW, desiredH, lo, res, pad, out bestPlacement))
                lo *= 0.5f;

            if (bestPlacement == null)
            {
                layout.WasSkipped = true;
                layout.SkipReason = "Too many UV islands to pack cleanly with padding";
                return layout;
            }

            for (int iter = 0; iter < 14; iter++)
            {
                float mid = 0.5f * (lo + hi);
                if (TryPackMaxRects(layout.Islands, desiredW, desiredH, mid, res, pad, out RectInt[] trial))
                {
                    bestPlacement = trial;
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            // Commit final placements and compute density metrics
            double sumOrigArea = 0.0;
            double sumWeightedDens = 0.0;
            double sumImpArea = 0.0;
            double sumImpWeightedDens = 0.0;
            double packedPixels = 0.0;
            float maxImpDens = 1.0f;

            for (int i = 0; i < layout.Islands.Count; i++)
            {
                UvRepackedIsland isl = layout.Islands[i];
                RectInt r = bestPlacement[i];
                isl.DstX = r.X;
                isl.DstY = r.Y;
                isl.DstW = r.W;
                isl.DstH = r.H;

                float newW = (float)r.W / res;
                float newH = (float)r.H / res;
                float origArea = isl.OrigWidth * isl.OrigHeight;
                float newArea = newW * newH;
                float linGain = origArea > 1e-8f ? (float)Math.Sqrt(newArea / origArea) : 1f;
                isl.LinearDensityMultiplier = linGain;

                packedPixels += (double)r.W * r.H;
                sumOrigArea += origArea;
                sumWeightedDens += origArea * linGain;

                if (!isl.IsSolid)
                {
                    double wImp = origArea * isl.ImportanceScore;
                    sumImpArea += wImp;
                    sumImpWeightedDens += wImp * linGain;
                    if (origArea >= 0.0005f && linGain > maxImpDens)
                        maxImpDens = linGain;
                }
            }

            layout.ActiveAtlasFillFraction = (float)(packedPixels / (res * (double)res));
            layout.AverageDensityMultiplier = sumOrigArea > 1e-8 ? (float)(sumWeightedDens / sumOrigArea) : 1f;
            layout.ImportanceWeightedDensityMultiplier = sumImpArea > 1e-8 ? (float)(sumImpWeightedDens / sumImpArea) : layout.AverageDensityMultiplier;
            layout.MaxImportantIslandDensityMultiplier = maxImpDens;

            // 6. Build per-mesh vertex UV3 remap tables & repacked triangle UV list
            var perMeshVerts = new Dictionary<int, (List<int> indices, List<Float2> uvs)>();
            var hashSb = new StringBuilder(512);
            hashSb.Append("uvr5|").Append(res).Append('|').Append(pad).Append('|').Append(layout.Islands.Count);

            for (int i = 0; i < layout.Islands.Count; i++)
            {
                UvRepackedIsland isl = layout.Islands[i];
                hashSb.Append('|').Append(isl.DstX).Append(',').Append(isl.DstY).Append(',').Append(isl.DstW).Append(',').Append(isl.DstH);
            }
            layout.LayoutHash = RgbaImage.ComputeShortSha256Hex(Encoding.UTF8.GetBytes(hashSb.ToString()));

            for (int v = 0; v < vCount; v++)
            {
                long key = localVertKeys[v];
                int meshIdx = (int)(key >> 32);
                int vertIdx = (int)(key & 0xFFFFFFFFL);
                int islIdx = vertexToIsland[key];
                Float2 newUv = TransformUv(layout.Islands[islIdx], localUv0[v], res);

                if (!perMeshVerts.TryGetValue(meshIdx, out var bucket))
                {
                    bucket = (new List<int>(), new List<Float2>());
                    perMeshVerts[meshIdx] = bucket;
                }
                bucket.indices.Add(vertIdx);
                bucket.uvs.Add(newUv);
            }

            foreach (var kv in perMeshVerts)
            {
                layout.MeshRemaps.Add(new MeshUvRemap
                {
                    MeshIndex = kv.Key,
                    VertexIndices = kv.Value.indices.ToArray(),
                    RepackedUv = kv.Value.uvs.ToArray()
                });
            }

            for (int t = 0; t < allTrisLocal.Count; t++)
            {
                var tri = allTrisLocal[t];
                int iA = vertexToIsland[localVertKeys[tri.a]];
                int iB = vertexToIsland[localVertKeys[tri.b]];
                int iC = vertexToIsland[localVertKeys[tri.c]];
                layout.RepackedTriangleUvs.Add(TransformUv(layout.Islands[iA], localUv0[tri.a], res));
                layout.RepackedTriangleUvs.Add(TransformUv(layout.Islands[iB], localUv0[tri.b], res));
                layout.RepackedTriangleUvs.Add(TransformUv(layout.Islands[iC], localUv0[tri.c], res));
            }

            sw.Stop();
            layout.LayoutTimeMs = sw.Elapsed.TotalMilliseconds;
            return layout;
        }

        /// <summary>
        /// Checks whether any vertex index used by <paramref name="targetSubmeshes"/> is also referenced by
        /// any OTHER submesh of the same mesh. When false (and no KeepTexture UV0 slots remain), repacked UVs
        /// can safely overwrite UV0 directly on the NDMF-cloned mesh with +0 bytes mesh size overhead!
        /// </summary>
        public static bool HasSubmeshVertexCollision(
            IReadOnlyList<int[]> allSubmeshTriangles,
            IReadOnlyList<int> targetSubmeshes)
        {
            if (allSubmeshTriangles == null || allSubmeshTriangles.Count <= 1 || targetSubmeshes == null || targetSubmeshes.Count == 0)
                return false;

            var targetSet = new HashSet<int>(targetSubmeshes);
            var targetVerts = new HashSet<int>();
            for (int s = 0; s < allSubmeshTriangles.Count; s++)
            {
                if (!targetSet.Contains(s)) continue;
                int[] tris = allSubmeshTriangles[s];
                if (tris == null) continue;
                for (int i = 0; i < tris.Length; i++) targetVerts.Add(tris[i]);
            }

            if (targetVerts.Count == 0) return false;

            for (int s = 0; s < allSubmeshTriangles.Count; s++)
            {
                if (targetSet.Contains(s)) continue;
                int[] tris = allSubmeshTriangles[s];
                if (tris == null) continue;
                for (int i = 0; i < tris.Length; i++)
                {
                    if (targetVerts.Contains(tris[i]))
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Phase 6: Fixed-length int[] queue Frontier BFS Edge Dilation (zero full-canvas Array.Copy per pass!).
        /// Preserves exact wave-front order and same-island color averaging semantics while cutting dilation time >10x.
        /// </summary>
        public static void DilateFrontierBfs(
            float[] pixels,
            bool[] triValid,
            int[] ownerIsland,
            int res,
            int dilatePasses,
            IReadOnlyList<UvRepackedIsland> islands = null)
        {
            int totalPix = res * res;
            var queued = new bool[totalPix];
            var curFrontier = new int[totalPix];
            var nextFrontier = new int[totalPix];
            int curCount = 0;

            // Seed initial frontier: empty pixels immediately adjacent (8-neighbor) to any valid pixel.
            // Scan only island bounding boxes (+1px) when available to skip empty canvas space!
            if (islands != null && islands.Count > 0)
            {
                for (int i = 0; i < islands.Count; i++)
                {
                    UvRepackedIsland isl = islands[i];
                    int x0 = Math.Max(0, isl.DstX - 1);
                    int y0 = Math.Max(0, isl.DstY - 1);
                    int x1 = Math.Min(res - 1, isl.DstX + isl.DstW);
                    int y1 = Math.Min(res - 1, isl.DstY + isl.DstH);
                    for (int py = y0; py <= y1; py++)
                    {
                        int rowOff = py * res;
                        for (int px = x0; px <= x1; px++)
                        {
                            int idx = rowOff + px;
                            if (triValid[idx] || queued[idx]) continue;
                            if (HasValidNeighbor8(triValid, res, px, py))
                            {
                                queued[idx] = true;
                                curFrontier[curCount++] = idx;
                            }
                        }
                    }
                }
            }
            else
            {
                for (int py = 0; py < res; py++)
                {
                    int rowOff = py * res;
                    for (int px = 0; px < res; px++)
                    {
                        int idx = rowOff + px;
                        if (triValid[idx]) continue;
                        if (HasValidNeighbor8(triValid, res, px, py))
                        {
                            queued[idx] = true;
                            curFrontier[curCount++] = idx;
                        }
                    }
                }
            }

            if (curCount == 0) return;

            // Compact staging buffers sized dynamically only to frontier width (typically < 3% of canvas)
            var stageRgba = new float[Math.Min(totalPix, Math.Max(curCount * 2, 4096)) * 4];
            var stageOwner = new int[Math.Min(totalPix, Math.Max(curCount * 2, 4096))];

            for (int pass = 0; pass < dilatePasses && curCount > 0; pass++)
            {
                if (stageOwner.Length < curCount)
                {
                    int newLen = Math.Min(totalPix, Math.Max(curCount, stageOwner.Length * 2));
                    stageOwner = new int[newLen];
                    stageRgba = new float[newLen * 4];
                }

                // 1. Evaluate all current frontier pixels against the previous wave-front state
                for (int f = 0; f < curCount; f++)
                {
                    int idx = curFrontier[f];
                    int py = idx / res;
                    int px = idx - py * res;

                    float sr = 0f, sg = 0f, sb = 0f, sa = 0f;
                    int cnt = 0;
                    int firstOwner = 0;

                    int ny0 = py > 0 ? py - 1 : 0;
                    int ny1 = py + 1 < res ? py + 1 : res - 1;
                    int nx0 = px > 0 ? px - 1 : 0;
                    int nx1 = px + 1 < res ? px + 1 : res - 1;

                    for (int ny = ny0; ny <= ny1; ny++)
                    {
                        int nRow = ny * res;
                        for (int nx = nx0; nx <= nx1; nx++)
                        {
                            if (nx == px && ny == py) continue;
                            int nIdx = nRow + nx;
                            if (!triValid[nIdx]) continue;
                            int nOwn = ownerIsland[nIdx];
                            if (firstOwner == 0) firstOwner = nOwn;
                            if (nOwn != firstOwner) continue;
                            int o = nIdx * 4;
                            sr += pixels[o];
                            sg += pixels[o + 1];
                            sb += pixels[o + 2];
                            sa += pixels[o + 3];
                            cnt++;
                        }
                    }

                    if (cnt > 0)
                    {
                        float inv = 1f / cnt;
                        int so = f * 4;
                        stageRgba[so] = sr * inv;
                        stageRgba[so + 1] = sg * inv;
                        stageRgba[so + 2] = sb * inv;
                        stageRgba[so + 3] = sa * inv;
                        stageOwner[f] = firstOwner;
                    }
                    else
                    {
                        stageOwner[f] = 0;
                    }
                }

                // 2. Commit wave-front synchronously and enqueue next frontier ring
                int nextCount = 0;
                bool wantNext = pass + 1 < dilatePasses;
                for (int f = 0; f < curCount; f++)
                {
                    int own = stageOwner[f];
                    if (own == 0) continue;
                    int idx = curFrontier[f];
                    int o = idx * 4;
                    int so = f * 4;
                    pixels[o] = stageRgba[so];
                    pixels[o + 1] = stageRgba[so + 1];
                    pixels[o + 2] = stageRgba[so + 2];
                    pixels[o + 3] = stageRgba[so + 3];
                    triValid[idx] = true;
                    ownerIsland[idx] = own;

                    if (!wantNext) continue;
                    int py = idx / res;
                    int px = idx - py * res;
                    int ny0 = py > 0 ? py - 1 : 0;
                    int ny1 = py + 1 < res ? py + 1 : res - 1;
                    int nx0 = px > 0 ? px - 1 : 0;
                    int nx1 = px + 1 < res ? px + 1 : res - 1;
                    for (int ny = ny0; ny <= ny1; ny++)
                    {
                        int nRow = ny * res;
                        for (int nx = nx0; nx <= nx1; nx++)
                        {
                            int nIdx = nRow + nx;
                            if (!triValid[nIdx] && !queued[nIdx])
                            {
                                queued[nIdx] = true;
                                nextFrontier[nextCount++] = nIdx;
                            }
                        }
                    }
                }

                int[] tmp = curFrontier;
                curFrontier = nextFrontier;
                nextFrontier = tmp;
                curCount = nextCount;
            }
        }

        private static bool HasValidNeighbor8(bool[] triValid, int res, int px, int py)
        {
            int ny0 = py > 0 ? py - 1 : 0;
            int ny1 = py + 1 < res ? py + 1 : res - 1;
            int nx0 = px > 0 ? px - 1 : 0;
            int nx1 = px + 1 < res ? px + 1 : res - 1;
            for (int ny = ny0; ny <= ny1; ny++)
            {
                int nRow = ny * res;
                for (int nx = nx0; nx <= nx1; nx++)
                {
                    if ((nx != px || ny != py) && triValid[nRow + nx])
                        return true;
                }
            }
            return false;
        }

        public const int GpuRasterTileSize = 32;

        /// <summary>Diagnostics/benchmarking only: forces CPU UV repack even when a GPU accelerator is available (for Phase 18 vs Phase 19 A/B).</summary>
        public static bool DiagnosticDisableGpuUvRepack = false;

        private static readonly float[] Inv255Lut = BuildInv255Lut();

        private static float[] BuildInv255Lut()
        {
            var lut = new float[256];
            for (int i = 0; i < 256; i++) lut[i] = i * (1f / 255f);
            return lut;
        }

        public static uint[] PackRgba8(RgbaImage image)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            int n = image.Width * image.Height;
            var packed = new uint[n];
            float[] src = image.Pixels;
            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                float rf = src[o], gf = src[o + 1], bf = src[o + 2], af = src[o + 3];
                uint r = (uint)(rf <= 0f ? 0 : (rf >= 1f ? 255 : (int)(rf * 255f + 0.5f)));
                uint g = (uint)(gf <= 0f ? 0 : (gf >= 1f ? 255 : (int)(gf * 255f + 0.5f)));
                uint b = (uint)(bf <= 0f ? 0 : (bf >= 1f ? 255 : (int)(bf * 255f + 0.5f)));
                uint a = (uint)(af <= 0f ? 0 : (af >= 1f ? 255 : (int)(af * 255f + 0.5f)));
                packed[i] = r | (g << 8) | (b << 16) | (a << 24);
            }
            return packed;
        }

        public static RgbaImage UnpackRgba8(uint[] packed, int width, int height)
        {
            if (packed == null) throw new ArgumentNullException(nameof(packed));
            int n = width * height;
            var dst = new RgbaImage(width, height);
            float[] px = dst.Pixels;
            float[] lut = Inv255Lut;
            for (int i = 0; i < n; i++)
            {
                uint v = packed[i];
                int o = i * 4;
                px[o]     = lut[v & 255u];
                px[o + 1] = lut[(v >> 8) & 255u];
                px[o + 2] = lut[(v >> 16) & 255u];
                px[o + 3] = lut[(v >> 24) & 255u];
            }
            return dst;
        }

        /// <summary>
        /// Phase 19: Packs islands, repacked triangles, and &lt;= 32x32 pixel raster tiles for 100% deterministic GPU coverage rasterization.
        /// Pure C# (no UnityEngine dependency).
        /// </summary>
        public static void BuildGpuRepackGeometry(
            UvRepackLayout layout,
            IReadOnlyList<UvSubmeshInput> submeshes,
            out GpuUvRepackIsland[] islands,
            out GpuUvRepackTriangle[] triangles,
            out GpuUvRepackTriTile[] triTiles)
        {
            int res = layout.TargetResolution;
            int islCount = layout.Islands.Count;
            islands = new GpuUvRepackIsland[islCount];
            for (int i = 0; i < islCount; i++)
            {
                UvRepackedIsland isl = layout.Islands[i];
                islands[i] = new GpuUvRepackIsland
                {
                    OrigMinU = isl.OrigMinU,
                    OrigMinV = isl.OrigMinV,
                    OrigWidth = isl.OrigWidth,
                    OrigHeight = isl.OrigHeight,
                    DstX = isl.DstX,
                    DstY = isl.DstY,
                    DstW = isl.DstW,
                    DstH = isl.DstH
                };
            }

            var triList = new List<GpuUvRepackTriangle>(Math.Max(64, layout.RepackedTriangleUvs.Count / 3));
            var tileList = new List<GpuUvRepackTriTile>(Math.Max(64, layout.RepackedTriangleUvs.Count / 3));

            if (submeshes != null && layout.VertexToIsland != null)
            {
                for (int s = 0; s < submeshes.Count; s++)
                {
                    UvSubmeshInput sm = submeshes[s];
                    if (sm == null || sm.Uv0 == null || sm.Triangles == null) continue;
                    int[] tris = sm.Triangles;
                    int uvCount = sm.Uv0.Count;
                    for (int t = 0; t + 2 < tris.Length; t += 3)
                    {
                        int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                        if (i0 < 0 || i0 >= uvCount || i1 < 0 || i1 >= uvCount || i2 < 0 || i2 >= uvCount) continue;
                        long k0 = MakeVertKey(sm.MeshIndex, i0);
                        if (!layout.VertexToIsland.TryGetValue(k0, out int islIdx)) continue;
                        UvRepackedIsland isl = layout.Islands[islIdx];
                        Float2 p0 = TransformUv(isl, sm.Uv0[i0], res);
                        Float2 p1 = TransformUv(isl, sm.Uv0[i1], res);
                        Float2 p2 = TransformUv(isl, sm.Uv0[i2], res);

                        float x0 = p0.X * res, y0 = p0.Y * res;
                        float x1 = p1.X * res, y1 = p1.Y * res;
                        float x2 = p2.X * res, y2 = p2.Y * res;

                        int rectMaxX = Math.Min(res - 1, isl.DstX + isl.DstW - 1);
                        int rectMaxY = Math.Min(res - 1, isl.DstY + isl.DstH - 1);
                        if (rectMaxX < isl.DstX || rectMaxY < isl.DstY) continue;

                        int minX = ClampInt((int)Math.Floor(Math.Min(x0, Math.Min(x1, x2))) - 1, isl.DstX, rectMaxX);
                        int maxX = ClampInt((int)Math.Ceiling(Math.Max(x0, Math.Max(x1, x2))) + 1, isl.DstX, rectMaxX);
                        int minY = ClampInt((int)Math.Floor(Math.Min(y0, Math.Min(y1, y2))) - 1, isl.DstY, rectMaxY);
                        int maxY = ClampInt((int)Math.Ceiling(Math.Max(y0, Math.Max(y1, y2))) + 1, isl.DstY, rectMaxY);
                        if (maxX < minX || maxY < minY) continue;

                        int triIndex = triList.Count;
                        triList.Add(new GpuUvRepackTriangle
                        {
                            X0 = x0, Y0 = y0,
                            X1 = x1, Y1 = y1,
                            X2 = x2, Y2 = y2,
                            IslandIndex = islIdx,
                            Reserved = 0
                        });

                        for (int ty = minY; ty <= maxY; ty += GpuRasterTileSize)
                        {
                            int tMaxY = Math.Min(maxY, ty + GpuRasterTileSize - 1);
                            for (int tx = minX; tx <= maxX; tx += GpuRasterTileSize)
                            {
                                int tMaxX = Math.Min(maxX, tx + GpuRasterTileSize - 1);
                                tileList.Add(new GpuUvRepackTriTile
                                {
                                    TriIndex = triIndex,
                                    MinX = tx,
                                    MinY = ty,
                                    MaxX = tMaxX,
                                    MaxY = tMaxY,
                                    Reserved = 0
                                });
                            }
                        }
                    }
                }
            }

            triangles = triList.ToArray();
            triTiles = tileList.ToArray();
        }

        /// <summary>
        /// Phase 19: Creates a reusable multi-slot UV repack session for a single material.
        /// When <paramref name="gpuAccelerator"/> is available, builds the triangle coverage map ONCE on GPU
        /// so MainTex and all secondary slots share it with zero duplicate rasterization.
        /// </summary>
        public static UvRepackGpuSession CreateGpuRepackSession(
            UvRepackLayout layout,
            IReadOnlyList<UvSubmeshInput> submeshes,
            ITexZeroGpuAccelerator gpuAccelerator)
        {
            ITexZeroGpuUvRepackContext ctx = null;
            if (!DiagnosticDisableGpuUvRepack &&
                gpuAccelerator != null && gpuAccelerator.IsAvailable &&
                layout != null && !layout.WasSkipped && layout.Islands.Count > 0 && submeshes != null)
            {
                BuildGpuRepackGeometry(layout, submeshes, out var islands, out var triangles, out var triTiles);
                if (!gpuAccelerator.TryCreateUvRepackContext(islands, triangles, triTiles, layout.TargetResolution, out ctx))
                {
                    ctx = null;
                }
            }
            return new UvRepackGpuSession(layout, submeshes, ctx);
        }

        /// <summary>
        /// Resamples full-resolution (2048/1024px) source texture into the repacked atlas layout with
        /// supersampled downscaling for shrunk islands + conservative triangle-masked edge dilation (anti-bleed!).
        /// Uses GPU ComputeShader when <paramref name="gpuAccelerator"/> is provided and available;
        /// transparently falls back to deterministic single-threaded CPU otherwise.
        /// </summary>
        public static RgbaImage ResampleRepackedImage(
            UvRepackLayout layout,
            IReadOnlyList<UvSubmeshInput> submeshes,
            RgbaImage fullResSourceImage,
            ITexZeroGpuAccelerator gpuAccelerator = null,
            int outputResolution = 0)
        {
            if (layout == null || layout.WasSkipped || fullResSourceImage == null)
                return fullResSourceImage;

            if (gpuAccelerator != null && gpuAccelerator.IsAvailable)
            {
                using (var session = CreateGpuRepackSession(layout, submeshes, gpuAccelerator))
                {
                    if (session.UsesGpu)
                        return session.ResampleSlot(fullResSourceImage, outputResolution);
                }
            }

            RgbaImage cpuImg = ResampleRepackedImageCpu(layout, submeshes, fullResSourceImage);
            if (cpuImg != null && outputResolution > 0 && outputResolution < cpuImg.Width)
                return cpuImg.ResizeBilinear(outputResolution, outputResolution);
            return cpuImg;
        }

        /// <summary>
        /// Deterministic single-threaded CPU reference implementation of repacked atlas resampling &amp; dilation.
        /// </summary>
        internal static RgbaImage ResampleRepackedImageCpu(
            UvRepackLayout layout,
            IReadOnlyList<UvSubmeshInput> submeshes,
            RgbaImage fullResSourceImage)
        {
            if (layout == null || layout.WasSkipped || fullResSourceImage == null)
                return fullResSourceImage;

            int res = layout.TargetResolution;
            var dst = new RgbaImage(res, res);
            var ownerIsland = new int[res * res]; // 0 = empty, >0 = islandId + 1
            var triValid = new bool[res * res];

            // 1. Rasterize all repacked triangles into triValid mask (with 1px conservative expansion)
            int triCount = layout.RepackedTriangleUvs.Count / 3;
            for (int s = 0; s < submeshes.Count; s++)
            {
                UvSubmeshInput sm = submeshes[s];
                if (sm == null || sm.Uv0 == null || sm.Triangles == null) continue;
                int[] tris = sm.Triangles;
                int uvCount = sm.Uv0.Count;
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                    if (i0 < 0 || i0 >= uvCount || i1 < 0 || i1 >= uvCount || i2 < 0 || i2 >= uvCount) continue;
                    long k0 = MakeVertKey(sm.MeshIndex, i0);
                    if (layout.VertexToIsland == null || !layout.VertexToIsland.TryGetValue(k0, out int islIdx)) continue;
                    UvRepackedIsland isl = layout.Islands[islIdx];
                    Float2 p0 = TransformUv(isl, sm.Uv0[i0], res);
                    Float2 p1 = TransformUv(isl, sm.Uv0[i1], res);
                    Float2 p2 = TransformUv(isl, sm.Uv0[i2], res);
                    RasterizeTriangleMask(p0, p1, p2, isl, res, triValid, ownerIsland);
                }
            }

            // 2. Sample full-res source texture for every triangle-covered pixel (with box supersampling when shrinking!)
            for (int i = 0; i < layout.Islands.Count; i++)
            {
                UvRepackedIsland isl = layout.Islands[i];
                int idTag = i + 1;
                float origW = isl.OrigWidth;
                float origH = isl.OrigHeight;
                float invDstW = 1f / Math.Max(1, isl.DstW);
                float invDstH = 1f / Math.Max(1, isl.DstH);

                // Determine supersampling factor when downscaling relative to fullResSourceImage
                float srcTexelsPerDstPxX = (origW * fullResSourceImage.Width) * invDstW;
                float srcTexelsPerDstPxY = (origH * fullResSourceImage.Height) * invDstH;
                int ss = (Math.Max(srcTexelsPerDstPxX, srcTexelsPerDstPxY) >= 2.0f) ? 3 : 1;

                int xEnd = Math.Min(res, isl.DstX + isl.DstW);
                int yEnd = Math.Min(res, isl.DstY + isl.DstH);
                int validInIsland = 0;

                for (int py = isl.DstY; py < yEnd; py++)
                {
                    for (int px = isl.DstX; px < xEnd; px++)
                    {
                        int pIdx = py * res + px;
                        if (!triValid[pIdx]) continue;
                        validInIsland++;
                        ownerIsland[pIdx] = idTag;
                        Float4 col = SampleIslandPixel(fullResSourceImage, isl, px, py, invDstW, invDstH, ss);
                        dst.SetPixel(px, py, col);
                    }
                }

                // Fallback for degenerate/sub-pixel islands where no pixel center fell inside triangle: fill rect directly
                if (validInIsland == 0)
                {
                    for (int py = isl.DstY; py < yEnd; py++)
                    {
                        for (int px = isl.DstX; px < xEnd; px++)
                        {
                            int pIdx = py * res + px;
                            triValid[pIdx] = true;
                            ownerIsland[pIdx] = idTag;
                            Float4 col = SampleIslandPixel(fullResSourceImage, isl, px, py, invDstW, invDstH, ss);
                            dst.SetPixel(px, py, col);
                        }
                    }
                }
            }

            // 3. Frontier BFS 8-neighbor Edge Dilation (extends island boundary colors cleanly into padding gutter -> zero dark seam bleed, 0 full-canvas copies!)
            int dilatePasses = Math.Max(6, layout.Padding + 2);
            DilateFrontierBfs(dst.Pixels, triValid, ownerIsland, res, dilatePasses, layout.Islands);

            // Fill remaining empty gutter with neutral mean of valid pixels so DCT/BC1 blocks near edge are clean
            if (triCount > 0)
            {
                double mr = 0, mg = 0, mb = 0;
                int vCnt = 0;
                for (int i = 0; i < triValid.Length; i++)
                {
                    if (!triValid[i]) continue;
                    mr += dst.Pixels[i * 4];
                    mg += dst.Pixels[i * 4 + 1];
                    mb += dst.Pixels[i * 4 + 2];
                    vCnt++;
                }
                if (vCnt > 0)
                {
                    float fr = (float)(mr / vCnt), fg = (float)(mg / vCnt), fb = (float)(mb / vCnt);
                    for (int i = 0; i < triValid.Length; i++)
                    {
                        if (triValid[i]) continue;
                        int o = i * 4;
                        dst.Pixels[o] = fr;
                        dst.Pixels[o + 1] = fg;
                        dst.Pixels[o + 2] = fb;
                        dst.Pixels[o + 3] = 1f;
                    }
                }
            }

            return dst;
        }

        private static Float4 SampleIslandPixel(
            RgbaImage src, UvRepackedIsland isl, int px, int py, float invDstW, float invDstH, int ss)
        {
            float[] sp = src.Pixels;
            int sw = src.Width;
            int sh = src.Height;
            int swM1 = sw - 1;
            int shM1 = sh - 1;
            int rowStride = sw * 4;
            float origMinU = isl.OrigMinU, origMinV = isl.OrigMinV;
            float origW = isl.OrigWidth, origH = isl.OrigHeight;
            int dstX = isl.DstX, dstY = isl.DstY;

            if (ss <= 1)
            {
                float u = origMinU + ((px + 0.5f - dstX) * invDstW) * origW;
                float v = origMinV + ((py + 0.5f - dstY) * invDstH) * origH;
                return SampleBilinearClampedDirect(sp, sw, sh, swM1, shM1, rowStride, u, v);
            }

            float r = 0f, g = 0f, b = 0f, a = 0f;
            float invSs = 1f / ss;
            for (int sy = 0; sy < ss; sy++)
            {
                float ly = (py + (sy + 0.5f) * invSs - dstY) * invDstH;
                if (ly < 0f) ly = 0f; else if (ly > 1f) ly = 1f;
                float v = origMinV + ly * origH;
                if (v < 0f) v = 0f; else if (v > 1f) v = 1f;
                float fy = v * sh - 0.5f;
                int y0 = (int)Math.Floor(fy);
                float ty = fy - y0;
                float ity = 1f - ty;
                int iy0 = y0 < 0 ? 0 : (y0 > shM1 ? shM1 : y0);
                int iy1 = y0 + 1 < 0 ? 0 : (y0 + 1 > shM1 ? shM1 : y0 + 1);
                int r0 = iy0 * rowStride;
                int r1 = iy1 * rowStride;

                for (int sx = 0; sx < ss; sx++)
                {
                    float lx = (px + (sx + 0.5f) * invSs - dstX) * invDstW;
                    if (lx < 0f) lx = 0f; else if (lx > 1f) lx = 1f;
                    float u = origMinU + lx * origW;
                    if (u < 0f) u = 0f; else if (u > 1f) u = 1f;
                    float fx = u * sw - 0.5f;
                    int x0 = (int)Math.Floor(fx);
                    float tx = fx - x0;
                    float itx = 1f - tx;
                    int ix0 = (x0 < 0 ? 0 : (x0 > swM1 ? swM1 : x0)) * 4;
                    int ix1 = (x0 + 1 < 0 ? 0 : (x0 + 1 > swM1 ? swM1 : x0 + 1)) * 4;
                    float w00 = itx * ity, w10 = tx * ity, w01 = itx * ty, w11 = tx * ty;
                    int o00 = r0 + ix0, o10 = r0 + ix1, o01 = r1 + ix0, o11 = r1 + ix1;
                    r += sp[o00]     * w00 + sp[o10]     * w10 + sp[o01]     * w01 + sp[o11]     * w11;
                    g += sp[o00 + 1] * w00 + sp[o10 + 1] * w10 + sp[o01 + 1] * w01 + sp[o11 + 1] * w11;
                    b += sp[o00 + 2] * w00 + sp[o10 + 2] * w10 + sp[o01 + 2] * w01 + sp[o11 + 2] * w11;
                    a += sp[o00 + 3] * w00 + sp[o10 + 3] * w10 + sp[o01 + 3] * w01 + sp[o11 + 3] * w11;
                }
            }
            float invN = 1f / (ss * ss);
            return new Float4(r * invN, g * invN, b * invN, a * invN);
        }

        private static Float4 SampleBilinearClampedDirect(
            float[] sp, int sw, int sh, int swM1, int shM1, int rowStride, float u, float v)
        {
            if (u < 0f) u = 0f; else if (u > 1f) u = 1f;
            if (v < 0f) v = 0f; else if (v > 1f) v = 1f;
            float fx = u * sw - 0.5f;
            float fy = v * sh - 0.5f;
            int x0 = (int)Math.Floor(fx);
            int y0 = (int)Math.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;
            float itx = 1f - tx, ity = 1f - ty;
            int ix0 = (x0 < 0 ? 0 : (x0 > swM1 ? swM1 : x0)) * 4;
            int ix1 = (x0 + 1 < 0 ? 0 : (x0 + 1 > swM1 ? swM1 : x0 + 1)) * 4;
            int r0 = (y0 < 0 ? 0 : (y0 > shM1 ? shM1 : y0)) * rowStride;
            int r1 = (y0 + 1 < 0 ? 0 : (y0 + 1 > shM1 ? shM1 : y0 + 1)) * rowStride;
            float w00 = itx * ity, w10 = tx * ity, w01 = itx * ty, w11 = tx * ty;
            int o00 = r0 + ix0, o10 = r0 + ix1, o01 = r1 + ix0, o11 = r1 + ix1;
            return new Float4(
                sp[o00]     * w00 + sp[o10]     * w10 + sp[o01]     * w01 + sp[o11]     * w11,
                sp[o00 + 1] * w00 + sp[o10 + 1] * w10 + sp[o01 + 1] * w01 + sp[o11 + 1] * w11,
                sp[o00 + 2] * w00 + sp[o10 + 2] * w10 + sp[o01 + 2] * w01 + sp[o11 + 2] * w11,
                sp[o00 + 3] * w00 + sp[o10 + 3] * w10 + sp[o01 + 3] * w01 + sp[o11 + 3] * w11);
        }

        private static void RasterizeTriangleMask(
            Float2 p0, Float2 p1, Float2 p2,
            UvRepackedIsland isl, int res, bool[] triValid, int[] ownerIsland)
        {
            float x0 = p0.X * res, y0 = p0.Y * res;
            float x1 = p1.X * res, y1 = p1.Y * res;
            float x2 = p2.X * res, y2 = p2.Y * res;

            int minX = ClampInt((int)Math.Floor(Math.Min(x0, Math.Min(x1, x2))) - 1, isl.DstX, Math.Min(res - 1, isl.DstX + isl.DstW - 1));
            int maxX = ClampInt((int)Math.Ceiling(Math.Max(x0, Math.Max(x1, x2))) + 1, isl.DstX, Math.Min(res - 1, isl.DstX + isl.DstW - 1));
            int minY = ClampInt((int)Math.Floor(Math.Min(y0, Math.Min(y1, y2))) - 1, isl.DstY, Math.Min(res - 1, isl.DstY + isl.DstH - 1));
            int maxY = ClampInt((int)Math.Ceiling(Math.Max(y0, Math.Max(y1, y2))) + 1, isl.DstY, Math.Min(res - 1, isl.DstY + isl.DstH - 1));

            float denom = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2);
            if (Math.Abs(denom) < 1e-6f)
            {
                // Thin/degenerate triangle -> mark pixels along longest edge so it still gets sampled
                for (int py = minY; py <= maxY; py++)
                    for (int px = minX; px <= maxX; px++)
                    {
                        triValid[py * res + px] = true;
                        ownerIsland[py * res + px] = isl.IslandId + 1;
                    }
                return;
            }

            float invDenom = 1f / denom;
            // Conservative ~0.75px edge margin so edge pixels touching the triangle are always included
            float edgeTol = 0.75f / Math.Max(1f, (float)Math.Sqrt(Math.Abs(denom)));
            float tol = Math.Min(0.18f, edgeTol);

            for (int py = minY; py <= maxY; py++)
            {
                float cy = py + 0.5f;
                int rowOff = py * res;
                for (int px = minX; px <= maxX; px++)
                {
                    if (triValid[rowOff + px]) continue;
                    float cx = px + 0.5f;
                    float w0 = ((y1 - y2) * (cx - x2) + (x2 - x1) * (cy - y2)) * invDenom;
                    float w1 = ((y2 - y0) * (cx - x2) + (x0 - x2) * (cy - y2)) * invDenom;
                    float w2 = 1f - w0 - w1;
                    if (w0 >= -tol && w1 >= -tol && w2 >= -tol)
                    {
                        triValid[rowOff + px] = true;
                        ownerIsland[rowOff + px] = isl.IslandId + 1;
                    }
                }
            }
        }

        private static bool TryPackMaxRects(
            List<UvRepackedIsland> islands,
            float[] desiredW,
            float[] desiredH,
            float scale,
            int atlasSize,
            int pad,
            out RectInt[] placements)
        {
            int n = islands.Count;
            placements = new RectInt[n];

            // Compute integer 4px-aligned island sizes (keep exact aspect ratio, min 8px)
            var order = new int[n];
            var reqW = new int[n];
            var reqH = new int[n];
            var packW = new int[n];
            var packH = new int[n];

            int maxDim = atlasSize - pad;
            for (int i = 0; i < n; i++)
            {
                order[i] = i;
                int w = Math.Max(8, (int)Math.Round(desiredW[i] * scale));
                int h = Math.Max(8, (int)Math.Round(desiredH[i] * scale));
                if (w > maxDim || h > maxDim) return false;
                reqW[i] = w;
                reqH[i] = h;
                // Snap cell stride (w + pad) to multiple of 4px so every island starts on a 4x4 BC1 block boundary!
                packW[i] = ((w + pad + 3) / 4) * 4;
                packH[i] = ((h + pad + 3) / 4) * 4;
                if (packW[i] > atlasSize || packH[i] > atlasSize) return false;
            }

            // Sort descending by max(packW, packH), then area (classic MaxRects heuristic)
            Array.Sort(order, (a, b) =>
            {
                int ma = Math.Max(packW[a], packH[a]);
                int mb = Math.Max(packW[b], packH[b]);
                if (ma != mb) return mb.CompareTo(ma);
                int aa = packW[a] * packH[a];
                int ab = packW[b] * packH[b];
                if (aa != ab) return ab.CompareTo(aa);
                return a.CompareTo(b);
            });

            var freeRects = new List<RectInt>(64) { new RectInt(0, 0, atlasSize, atlasSize) };
            int halfPad = pad / 2;

            for (int k = 0; k < n; k++)
            {
                int idx = order[k];
                int pw = packW[idx];
                int ph = packH[idx];

                int bestRectIdx = -1;
                int bestShortSide = int.MaxValue;
                int bestLongSide = int.MaxValue;

                for (int r = 0; r < freeRects.Count; r++)
                {
                    RectInt fr = freeRects[r];
                    if (pw <= fr.W && ph <= fr.H)
                    {
                        int leftX = fr.W - pw;
                        int leftY = fr.H - ph;
                        int shortSide = Math.Min(leftX, leftY);
                        int longSide = Math.Max(leftX, leftY);
                        if (shortSide < bestShortSide || (shortSide == bestShortSide && longSide < bestLongSide))
                        {
                            bestShortSide = shortSide;
                            bestLongSide = longSide;
                            bestRectIdx = r;
                        }
                    }
                }

                if (bestRectIdx < 0) return false;

                RectInt chosen = freeRects[bestRectIdx];
                var usedNode = new RectInt(chosen.X, chosen.Y, pw, ph);
                placements[idx] = new RectInt(
                    Math.Min(atlasSize - reqW[idx], chosen.X + halfPad),
                    Math.Min(atlasSize - reqH[idx], chosen.Y + halfPad),
                    reqW[idx],
                    reqH[idx]);

                // Split all intersecting free rectangles
                int freeCount = freeRects.Count;
                for (int r = 0; r < freeCount; r++)
                {
                    if (SplitFreeRect(freeRects[r], usedNode, freeRects))
                    {
                        freeRects.RemoveAt(r);
                        r--;
                        freeCount--;
                    }
                }

                // Prune redundant free rectangles contained inside others
                PruneFreeRects(freeRects);
            }

            return true;
        }

        private static bool SplitFreeRect(RectInt freeNode, RectInt usedNode, List<RectInt> freeRects)
        {
            if (usedNode.X >= freeNode.X + freeNode.W || usedNode.X + usedNode.W <= freeNode.X ||
                usedNode.Y >= freeNode.Y + freeNode.H || usedNode.Y + usedNode.H <= freeNode.Y)
                return false;

            if (usedNode.X < freeNode.X + freeNode.W && usedNode.X + usedNode.W > freeNode.X)
            {
                if (usedNode.Y > freeNode.Y && usedNode.Y < freeNode.Y + freeNode.H)
                    freeRects.Add(new RectInt(freeNode.X, freeNode.Y, freeNode.W, usedNode.Y - freeNode.Y));
                if (usedNode.Y + usedNode.H < freeNode.Y + freeNode.H)
                    freeRects.Add(new RectInt(freeNode.X, usedNode.Y + usedNode.H, freeNode.W, (freeNode.Y + freeNode.H) - (usedNode.Y + usedNode.H)));
            }

            if (usedNode.Y < freeNode.Y + freeNode.H && usedNode.Y + usedNode.H > freeNode.Y)
            {
                if (usedNode.X > freeNode.X && usedNode.X < freeNode.X + freeNode.W)
                    freeRects.Add(new RectInt(freeNode.X, freeNode.Y, usedNode.X - freeNode.X, freeNode.H));
                if (usedNode.X + usedNode.W < freeNode.X + freeNode.W)
                    freeRects.Add(new RectInt(usedNode.X + usedNode.W, freeNode.Y, (freeNode.X + freeNode.W) - (usedNode.X + usedNode.W), freeNode.H));
            }
            return true;
        }

        private static void PruneFreeRects(List<RectInt> freeRects)
        {
            for (int i = 0; i < freeRects.Count; i++)
            {
                RectInt a = freeRects[i];
                for (int j = i + 1; j < freeRects.Count; j++)
                {
                    RectInt b = freeRects[j];
                    if (IsContainedIn(a, b))
                    {
                        freeRects.RemoveAt(i);
                        i--;
                        break;
                    }
                    if (IsContainedIn(b, a))
                    {
                        freeRects.RemoveAt(j);
                        j--;
                    }
                }
            }
        }

        private static bool IsContainedIn(RectInt a, RectInt b)
            => a.X >= b.X && a.Y >= b.Y && (a.X + a.W) <= (b.X + b.W) && (a.Y + a.H) <= (b.Y + b.H);

        private static void AnalyzeIslandContent(
            RgbaImage img, float minU, float minV, float maxU, float maxV,
            out float gradEnergy, out float stdDev, out float maxDev)
        {
            int x0 = ClampInt((int)Math.Floor(minU * img.Width), 0, img.Width - 1);
            int x1 = ClampInt((int)Math.Ceiling(maxU * img.Width) - 1, x0, img.Width - 1);
            int y0 = ClampInt((int)Math.Floor(minV * img.Height), 0, img.Height - 1);
            int y1 = ClampInt((int)Math.Ceiling(maxV * img.Height) - 1, y0, img.Height - 1);

            int stepX = Math.Max(1, (x1 - x0 + 1) / 48);
            int stepY = Math.Max(1, (y1 - y0 + 1) / 48);

            double sr = 0, sg = 0, sb = 0;
            int cnt = 0;
            for (int y = y0; y <= y1; y += stepY)
            {
                for (int x = x0; x <= x1; x += stepX)
                {
                    Float4 c = img.GetPixel(x, y);
                    sr += c.X; sg += c.Y; sb += c.Z;
                    cnt++;
                }
            }
            if (cnt == 0) { gradEnergy = 0f; stdDev = 0f; maxDev = 0f; return; }

            float mr = (float)(sr / cnt), mg = (float)(sg / cnt), mb = (float)(sb / cnt);
            double varSum = 0.0;
            double gradSum = 0.0;
            float md = 0f;

            for (int y = y0; y <= y1; y += stepY)
            {
                int yn = Math.Min(y + 1, img.Height - 1);
                for (int x = x0; x <= x1; x += stepX)
                {
                    int xn = Math.Min(x + 1, img.Width - 1);
                    Float4 c = img.GetPixel(x, y);
                    float dr = c.X - mr, dg = c.Y - mg, db = c.Z - mb;
                    varSum += (dr * dr + dg * dg + db * db) / 3.0;
                    float d = Math.Max(Math.Abs(dr), Math.Max(Math.Abs(dg), Math.Abs(db)));
                    if (d > md) md = d;

                    Float4 cx = img.GetPixel(xn, y);
                    Float4 cy = img.GetPixel(x, yn);
                    float gx = (Math.Abs(cx.X - c.X) + Math.Abs(cx.Y - c.Y) + Math.Abs(cx.Z - c.Z)) / 3f;
                    float gy = (Math.Abs(cy.X - c.X) + Math.Abs(cy.Y - c.Y) + Math.Abs(cy.Z - c.Z)) / 3f;
                    gradSum += Math.Sqrt(gx * gx + gy * gy);
                }
            }

            stdDev = (float)Math.Sqrt(varSum / cnt);
            gradEnergy = (float)(gradSum / cnt);
            maxDev = md;
        }

        private static bool BoxesOverlapStrongly(RawIsland a, RawIsland b, float overlapThreshold)
        {
            float ix0 = Math.Max(a.MinU, b.MinU);
            float iy0 = Math.Max(a.MinV, b.MinV);
            float ix1 = Math.Min(a.MaxU, b.MaxU);
            float iy1 = Math.Min(a.MaxV, b.MaxV);
            if (ix1 <= ix0 || iy1 <= iy0) return false;
            float inter = (ix1 - ix0) * (iy1 - iy0);
            float areaA = Math.Max(1e-7f, (a.MaxU - a.MinU) * (a.MaxV - a.MinV));
            float areaB = Math.Max(1e-7f, (b.MaxU - b.MinU) * (b.MaxV - b.MinV));
            return inter >= Math.Min(areaA, areaB) * overlapThreshold;
        }

        private static Float2 TransformUv(UvRepackedIsland isl, Float2 uv0, int res)
        {
            float u = Clamp01(uv0.X);
            float v = Clamp01(uv0.Y);
            float nu = (u - isl.OrigMinU) / isl.OrigWidth;
            float nv = (v - isl.OrigMinV) / isl.OrigHeight;
            nu = Clamp01(nu);
            nv = Clamp01(nv);
            float outU = (isl.DstX + nu * isl.DstW) / res;
            float outV = (isl.DstY + nv * isl.DstH) / res;
            return new Float2(outU, outV);
        }

        private static int GetOrAddLocalVert(
            int meshIdx, int vertIdx, Float2 uv,
            Dictionary<long, int> map, List<long> keys, List<Float2> uvs)
        {
            long key = MakeVertKey(meshIdx, vertIdx);
            if (map.TryGetValue(key, out int existing)) return existing;
            int id = keys.Count;
            map[key] = id;
            keys.Add(key);
            uvs.Add(uv);
            return id;
        }

        private static long MakeVertKey(int meshIdx, int vertIdx)
            => ((long)meshIdx << 32) | (uint)vertIdx;

        private static int Find(int[] parent, int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }
            return x;
        }

        private static void Union(int[] parent, int a, int b)
        {
            int ra = Find(parent, a);
            int rb = Find(parent, b);
            if (ra != rb) parent[rb] = ra;
        }

        private static bool IsSafeUnitUv(Float2 uv)
        {
            if (float.IsNaN(uv.X) || float.IsNaN(uv.Y) || float.IsInfinity(uv.X) || float.IsInfinity(uv.Y))
                return false;
            return uv.X >= -0.02f && uv.X <= 1.02f && uv.Y >= -0.02f && uv.Y <= 1.02f;
        }

        private static Float2 ClampUv01(Float2 uv) => new Float2(Clamp01(uv.X), Clamp01(uv.Y));
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        private static float ClampFloat(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        private static int ClampInt(int v, int min, int max) => v < min ? min : (v > max ? max : v);
    }
}
