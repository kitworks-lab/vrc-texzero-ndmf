using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace KitWorks.TexZero.Core
{
    /// <summary>
    /// Directed high-contrast contour segment extracted in UV [0,1]^2 space with left/right side colors.
    /// Left normal of vector e = (x1-x0, y1-y0) is nLeft = (-ey, ex) / |e|.
    /// </summary>
    public readonly struct DirectedContourSegment
    {
        public readonly float X0;
        public readonly float Y0;
        public readonly float X1;
        public readonly float Y1;
        public readonly Float3 LeftColor;
        public readonly Float3 RightColor;
        public readonly float Importance;

        public DirectedContourSegment(
            float x0, float y0, float x1, float y1,
            Float3 leftColor, Float3 rightColor, float importance)
        {
            X0 = x0;
            Y0 = y0;
            X1 = x1;
            Y1 = y1;
            LeftColor = leftColor;
            RightColor = rightColor;
            Importance = importance;
        }
    }

    public sealed class EdgeSplitSmoothFixedResult
    {
        public int SegmentCount;
        public Float4[] PackedVectors; // Length 64 (_TZ_P0.._TZ_P63): 0..15 = 4x4 RGBA base, 16..63 = up to 16 edges (3 vec4 each)
        public double EncodeTimeMs;
    }

    public sealed class EdgeSplitSmoothBakedResult
    {
        public int Width;
        public int Height;
        public int BaseWidth;
        public int BaseHeight;
        public int TileGrid;
        public float BandRadiusTile;
        public bool HasVaryingAlpha;
        public int AlphaWidth;
        public int AlphaHeight;
        public UvCropRect UvCrop;

        /// <summary>Packed 24-bit RGB888 continuous base layer (3 bytes/px, little-endian uint stream).</summary>
        public uint[] BaseRgbWords;

        /// <summary>
        /// 512 uints (1024 x 16-bit tile headers for 32x32 grid):
        ///   bits [15:13] = segCount (0..6)
        ///   bits [12:0]  = firstSegIdx (0..8191)
        /// </summary>
        public uint[] TileHeaderWords;

        /// <summary>
        /// 2 uints per tile-local directed edge segment:
        ///   word0 = x0(8) | y0(8)<<8 | x1(8)<<16 | y1(8)<<24, each in tile-local [-0.25, +1.25]
        ///   word1 = leftRgb565(16) | rightRgb565(16)<<16
        /// </summary>
        public uint[] SegmentWords;

        /// <summary>Optional 4-bit smooth alpha plane (8 texels per uint).</summary>
        public uint[] AlphaWords;

        public int ActiveTileCount;
        public int EdgeTileCount;
        public int SmoothOnlyTileCount;
        public int TotalSegmentEntries;
        public int TotalUint4s;
        public int TotalConstantBytes;
        public string ContentHash;
        public double EncodeTimeMs;

        public string BuildSummary()
        {
            return $"Base={BaseWidth}px RGB888, EdgeTiles={EdgeTileCount}/{TileGrid * TileGrid} ({TotalSegmentEntries} segs), SmoothOnly={SmoothOnlyTileCount}";
        }
    }

    /// <summary>
    /// Phase 8 Method 1: EdgeSplitSmoothBase (Continuous RGB888 Smooth Base + Crisp High-Contrast Vector Contours ONLY).
    /// Eliminates Phase 4 VectorSDF contour banding completely by keeping smooth shading in a continuous RGB888 base
    /// and extracting vector segments strictly along sharp high-contrast boundaries where the base blurs.
    /// Supports both Fixed No-Bake (1 KB / 64 vec4) and Pre-Baked SM 5.0 (<= 60 KB uint4 blob).
    /// 100% single-threaded and deterministic.
    /// </summary>
    public static class EdgeSplitSmoothEncoder
    {
        public const int FixedMaxSegments = 16;
        public const int ParameterBankSize = 64;
        public const int NativeResolution = 1024;
        public const int TileGrid = 32;
        public const int TileCount = TileGrid * TileGrid;
        public const int HardMaxUint4s = BlockBC1Encoder.HardMaxUint4s;
        public const int HardMaxConstantBytes = HardMaxUint4s * 16;
        public const float DefaultBandRadiusTile = 0.34f;

        // =========================================================================================
        // 1-a: Fixed No-Bake Encoder (1 KB = 64 float4: 4x4 RGBA smooth grid + up to 16 sharp edges)
        // =========================================================================================
        public static EdgeSplitSmoothFixedResult EncodeFixed(RgbaImage image, int maxSegments = FixedMaxSegments)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            var sw = Stopwatch.StartNew();

            int segCap = ClampInt(maxSegments, 0, FixedMaxSegments);
            int workRes = Math.Min(256, Math.Max(64, Math.Min(image.Width, image.Height)));
            RgbaImage workImg = image.ResizeBilinear(workRes, workRes);

            // 1. Fit optimal 4x4 RGBA smooth bilinear grid via exact 16x16 Ridge Least Squares
            Float4[] grid4x4 = FitSmooth4x4Grid(workImg);

            // 2. Reconstruct 4x4 smooth base at workRes so we only extract edges where the smooth base truly blurs
            var baseUp = new float[workRes * workRes * 3];
            for (int y = 0; y < workRes; y++)
            {
                float v = (y + 0.5f) / workRes;
                for (int x = 0; x < workRes; x++)
                {
                    float u = (x + 0.5f) / workRes;
                    Float4 b = Sample4x4Grid(grid4x4, u, v);
                    int o3 = (y * workRes + x) * 3;
                    baseUp[o3] = b.X;
                    baseUp[o3 + 1] = b.Y;
                    baseUp[o3 + 2] = b.Z;
                }
            }

            // 3. Extract high-contrast sharp contour segments (Douglas-Peucker simplified)
            List<DirectedContourSegment> rawSegs = ExtractSharpContourSegments(
                workImg,
                baseUp,
                gradThreshold: 0.20f,
                baseErrThreshold: 0.045f,
                dpTolerancePx: Math.Max(1.25f, workRes * 0.008f),
                minSegLenUv: 0.025f,
                minContrast: 0.09f);

            // Sort deterministically by importance descending and pick non-overlapping top segments
            rawSegs.Sort(CompareSegmentsDesc);
            var chosen = new List<DirectedContourSegment>(segCap);
            for (int i = 0; i < rawSegs.Count && chosen.Count < segCap; i++)
            {
                DirectedContourSegment cand = rawSegs[i];
                if (IsRedundantSegment(cand, chosen, 0.022f)) continue;
                chosen.Add(cand);
            }

            // 4. Pack into 64 float4 (_TZ_P0.._TZ_P63)
            var packed = new Float4[ParameterBankSize];
            for (int i = 0; i < 16; i++)
                packed[i] = grid4x4[i];

            for (int k = 0; k < chosen.Count; k++)
            {
                DirectedContourSegment s = chosen[k];
                float segLen = (float)Math.Sqrt((s.X1 - s.X0) * (s.X1 - s.X0) + (s.Y1 - s.Y0) * (s.Y1 - s.Y0));
                float bandRadius = Clamp(Math.Max(0.035f, Math.Min(0.11f, segLen * 0.45f)), 0.035f, 0.11f);
                float contrast = ColorDist(s.LeftColor, s.RightColor);
                float strength = Clamp(contrast * 2.2f, 0.65f, 1.0f);

                int pOff = 16 + k * 3;
                packed[pOff] = new Float4(s.X0, s.Y0, s.X1, s.Y1);
                packed[pOff + 1] = new Float4(s.LeftColor.X, s.LeftColor.Y, s.LeftColor.Z, bandRadius);
                packed[pOff + 2] = new Float4(s.RightColor.X, s.RightColor.Y, s.RightColor.Z, strength);
            }

            sw.Stop();
            return new EdgeSplitSmoothFixedResult
            {
                SegmentCount = chosen.Count,
                PackedVectors = packed,
                EncodeTimeMs = sw.Elapsed.TotalMilliseconds
            };
        }

        public static Float4 EvaluateFixed(EdgeSplitSmoothFixedResult model, float u, float v, float fw = 0.0015f)
        {
            u = u - (float)Math.Floor(u);
            v = v - (float)Math.Floor(v);

            Float4 baseCol = Sample4x4Grid(model.PackedVectors, u, v);
            int count = Math.Min(model.SegmentCount, FixedMaxSegments);
            if (count <= 0) return Clamp01(baseCol);

            float bestDist = 1e6f;
            float bestSd = 0f;
            float bestUAlong = 0f;
            float bestRadius = 0.05f;
            float bestStrength = 0f;
            Float3 bestLeft = new Float3(0f, 0f, 0f);
            Float3 bestRight = new Float3(0f, 0f, 0f);

            for (int k = 0; k < count; k++)
            {
                int pOff = 16 + k * 3;
                Float4 v0 = model.PackedVectors[pOff];
                Float4 v1 = model.PackedVectors[pOff + 1];
                Float4 v2 = model.PackedVectors[pOff + 2];

                float radius = v1.W;
                float ex = v0.Z - v0.X;
                float ey = v0.W - v0.Y;
                float len2 = ex * ex + ey * ey;
                if (len2 < 1e-8f) continue;

                float px = u - v0.X;
                float py = v - v0.Y;
                float t = Clamp01((px * ex + py * ey) / len2);
                float dx = px - ex * t;
                float dy = py - ey * t;
                float d2 = dx * dx + dy * dy;
                if (d2 >= radius * radius) continue;

                float d = (float)Math.Sqrt(d2);
                if (d < bestDist)
                {
                    float invLen = 1f / (float)Math.Sqrt(len2);
                    bestDist = d;
                    bestSd = (py * ex - px * ey) * invLen;
                    bestUAlong = (dx * ex + dy * ey) * invLen;
                    bestRadius = radius;
                    bestStrength = v2.W;
                    bestLeft = new Float3(v1.X, v1.Y, v1.Z);
                    bestRight = new Float3(v2.X, v2.Y, v2.Z);
                }
            }

            if (bestDist < bestRadius && bestStrength > 1e-4f)
            {
                float aa = Math.Max(fw * 0.85f, 0.0008f) + Math.Abs(bestUAlong) * 0.75f;
                float sideMix = SmoothStep(-aa, aa, bestSd);
                float er = bestRight.X + (bestLeft.X - bestRight.X) * sideMix;
                float eg = bestRight.Y + (bestLeft.Y - bestRight.Y) * sideMix;
                float eb = bestRight.Z + (bestLeft.Z - bestRight.Z) * sideMix;

                float f = Clamp01(1f - bestDist / Math.Max(bestRadius, 1e-4f));
                float falloff = f * f * (3f - 2f * f) * bestStrength;
                return new Float4(
                    Clamp01(baseCol.X + (er - baseCol.X) * falloff),
                    Clamp01(baseCol.Y + (eg - baseCol.Y) * falloff),
                    Clamp01(baseCol.Z + (eb - baseCol.Z) * falloff),
                    Clamp01(baseCol.W));
            }

            return Clamp01(baseCol);
        }

        public static RgbaImage DecodeFixed(EdgeSplitSmoothFixedResult model, int width, int height)
        {
            var img = new RgbaImage(width, height);
            float fw = 1f / Math.Max(width, height);
            for (int y = 0; y < height; y++)
            {
                float v = (y + 0.5f) / height;
                for (int x = 0; x < width; x++)
                {
                    float u = (x + 0.5f) / width;
                    img.SetPixel(x, y, EvaluateFixed(model, u, v, fw));
                }
            }
            return img;
        }

        // =========================================================================================
        // 1-b: Pre-Baked 60 KB Encoder (RGB888 Smooth Base + 32x32 Tiled High-Contrast Vector Edges)
        // =========================================================================================
        public static EdgeSplitSmoothBakedResult EncodeBaked(
            RgbaImage image,
            int targetBaseRes = 80,
            int maxSegmentsPerTile = 6,
            int maxConstantBytes = HardMaxConstantBytes,
            UvCropRect? uvCrop = null,
            bool[] activeTileMask = null)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            var sw = Stopwatch.StartNew();

            UvCropRect crop = uvCrop ?? UvCropRect.Full;
            int budgetBytes = Math.Min(Math.Max(8192, maxConstantBytes), HardMaxConstantBytes);
            int budgetUint4s = budgetBytes / 16;
            int segPerTileCap = ClampInt(maxSegmentsPerTile, 1, 6);

            ImageAnalysisMetrics metrics = ImageAnalyzer.Analyze(image);
            bool hasAlpha = metrics.HasVaryingAlpha;

            // Work at 512x512 for fast single-threaded subpixel contour extraction (1024px subpixel accuracy via parabolic fit!)
            const int workRes = 512;
            RgbaImage workImg = image.CropAndResizeBilinear(crop, workRes, workRes);
            bool allSolid = CheckNearSolid(workImg, out Float4 globalMean);

            int alphaW = hasAlpha ? 128 : 0;
            int alphaH = hasAlpha ? 128 : 0;
            int alphaU4 = hasAlpha ? (((alphaW * alphaH + 7) / 8 + 3) / 4) : 0;
            if (hasAlpha && alphaU4 + 1000 > budgetUint4s)
            {
                alphaW = 64;
                alphaH = 64;
                alphaU4 = ((alphaW * alphaH + 7) / 8 + 3) / 4;
            }

            const int headerU4 = (TileCount / 2) / 4; // 512 uint = 128 uint4 = 2 KB

            // Choose base resolution that leaves generous budget for vector edges
            int baseRes = allSolid ? 4 : ClampInt(targetBaseRes, 48, 96);
            while (!allSolid && baseRes > 48)
            {
                int baseWords = (baseRes * baseRes * 3 + 3) / 4;
                int baseU4 = (baseWords + 3) / 4;
                if (baseU4 + headerU4 + alphaU4 + 900 <= budgetUint4s) break;
                baseRes = Math.Max(48, baseRes - 16);
            }

            // 1. Build bilinear-refined 24-bit RGB888 Smooth Base Layer
            uint[] baseRgbWords = BuildRefinedBaseRgb888(workImg, baseRes, allSolid, globalMean);
            int baseU4Final = (baseRgbWords.Length + 3) / 4;

            // Compute remaining segment capacity (each segment = 2 uint = 0.5 uint4, capped at 8191 for 13-bit index)
            int availSegU4 = Math.Max(1, budgetUint4s - baseU4Final - headerU4 - alphaU4 - 2);
            int maxTotalTileSegs = Math.Min(8191, availSegU4 * 2);

            // 2. Reconstruct smooth base at 512x512 and extract ONLY true sharp contours where base blurs
            var tileSegLists = new List<DirectedContourSegment>[TileCount];
            for (int t = 0; t < TileCount; t++) tileSegLists[t] = new List<DirectedContourSegment>(segPerTileCap + 2);

            if (!allSolid && maxTotalTileSegs > 0)
            {
                var baseUp = new float[workRes * workRes * 3];
                ReconstructBaseBilinear(baseRgbWords, baseRes, workRes, baseUp);

                List<DirectedContourSegment> globalSegs = ExtractSharpContourSegments(
                    workImg,
                    baseUp,
                    gradThreshold: 0.11f,
                    baseErrThreshold: 0.020f,
                    dpTolerancePx: 0.60f,
                    minSegLenUv: 0.0045f,
                    minContrast: 0.050f);

                globalSegs.Sort(CompareSegmentsDesc);

                // Register each segment into every 32x32 tile whose expanded box [-0.22, 1.22] intersects the segment
                const float margin = 0.22f;
                for (int i = 0; i < globalSegs.Count; i++)
                {
                    DirectedContourSegment s = globalSegs[i];
                    float minU = Math.Min(s.X0, s.X1) * TileGrid - margin;
                    float maxU = Math.Max(s.X0, s.X1) * TileGrid + margin;
                    float minV = Math.Min(s.Y0, s.Y1) * TileGrid - margin;
                    float maxV = Math.Max(s.Y0, s.Y1) * TileGrid + margin;

                    int tx0 = ClampInt((int)Math.Floor(minU), 0, TileGrid - 1);
                    int tx1 = ClampInt((int)Math.Floor(maxU), 0, TileGrid - 1);
                    int ty0 = ClampInt((int)Math.Floor(minV), 0, TileGrid - 1);
                    int ty1 = ClampInt((int)Math.Floor(maxV), 0, TileGrid - 1);

                    for (int ty = ty0; ty <= ty1; ty++)
                    {
                        for (int tx = tx0; tx <= tx1; tx++)
                        {
                            int tIdx = ty * TileGrid + tx;
                            if (activeTileMask != null && activeTileMask.Length == TileCount && !activeTileMask[tIdx])
                                continue;

                            // Clip segment to tile-local [-0.25, +1.25] box!
                            float lx0 = s.X0 * TileGrid - tx;
                            float ly0 = s.Y0 * TileGrid - ty;
                            float lx1 = s.X1 * TileGrid - tx;
                            float ly1 = s.Y1 * TileGrid - ty;
                            if (!ClipSegmentToBox(ref lx0, ref ly0, ref lx1, ref ly1, -0.25f, -0.25f, 1.25f, 1.25f))
                                continue;

                            float clippedLen = (float)Math.Sqrt((lx1 - lx0) * (lx1 - lx0) + (ly1 - ly0) * (ly1 - ly0));
                            if (clippedLen < 0.06f) continue;

                            // Only keep segments that actually approach within band radius of [0,1]^2
                            if (MinDistSegmentToUnitSquare(lx0, ly0, lx1, ly1) > DefaultBandRadiusTile * 0.95f)
                                continue;

                            float localImp = clippedLen * ColorDist(s.LeftColor, s.RightColor);
                            var localSeg = new DirectedContourSegment(lx0, ly0, lx1, ly1, s.LeftColor, s.RightColor, localImp);
                            List<DirectedContourSegment> list = tileSegLists[tIdx];
                            if (list.Count < segPerTileCap * 2)
                                list.Add(localSeg);
                        }
                    }
                }
            }

            // 3. Per-tile top-K pruning + global budget trimming by importance
            var allTileEntries = new List<(int tileIdx, DirectedContourSegment seg)>(4096);
            int activeTiles = 0;
            for (int t = 0; t < TileCount; t++)
            {
                bool active = activeTileMask == null || activeTileMask.Length != TileCount || activeTileMask[t];
                if (active) activeTiles++;

                List<DirectedContourSegment> list = tileSegLists[t];
                if (list.Count == 0) continue;
                list.Sort(CompareSegmentsDesc);

                var kept = new List<DirectedContourSegment>(segPerTileCap);
                for (int i = 0; i < list.Count && kept.Count < segPerTileCap; i++)
                {
                    if (IsRedundantSegment(list[i], kept, 0.08f)) continue;
                    kept.Add(list[i]);
                }
                list.Clear();
                list.AddRange(kept);
                for (int i = 0; i < kept.Count; i++)
                    allTileEntries.Add((t, kept[i]));
            }

            if (allTileEntries.Count > maxTotalTileSegs)
            {
                allTileEntries.Sort((a, b) => b.seg.Importance.CompareTo(a.seg.Importance));
                for (int t = 0; t < TileCount; t++) tileSegLists[t].Clear();
                for (int i = 0; i < maxTotalTileSegs; i++)
                {
                    var e = allTileEntries[i];
                    if (tileSegLists[e.tileIdx].Count < segPerTileCap)
                        tileSegLists[e.tileIdx].Add(e.seg);
                }
            }

            // 4. Pack Tile Headers (16-bit x 1024 = 512 uint) & Segment Words (2 uint/seg)
            var tileHeaders = new uint[TileCount / 2];
            var segWordList = new List<uint>(Math.Max(2, allTileEntries.Count * 2));
            int edgeTileCount = 0;
            int totalSegEntries = 0;

            for (int t = 0; t < TileCount; t++)
            {
                List<DirectedContourSegment> list = tileSegLists[t];
                int cnt = Math.Min(list.Count, segPerTileCap);
                if (totalSegEntries + cnt > maxTotalTileSegs)
                    cnt = Math.Max(0, maxTotalTileSegs - totalSegEntries);

                uint hdr16 = 0u;
                if (cnt > 0)
                {
                    edgeTileCount++;
                    hdr16 = ((uint)cnt << 13) | ((uint)totalSegEntries & 0x1FFFu);
                    for (int i = 0; i < cnt; i++)
                    {
                        DirectedContourSegment s = list[i];
                        uint w0 = PackTileLocalCoord8(s.X0, -0.25f, 1.5f)
                                | (PackTileLocalCoord8(s.Y0, -0.25f, 1.5f) << 8)
                                | (PackTileLocalCoord8(s.X1, -0.25f, 1.5f) << 16)
                                | (PackTileLocalCoord8(s.Y1, -0.25f, 1.5f) << 24);
                        uint w1 = PackRgb565(s.LeftColor) | (PackRgb565(s.RightColor) << 16);
                        segWordList.Add(w0);
                        segWordList.Add(w1);
                    }
                    totalSegEntries += cnt;
                }

                if ((t & 1) == 0) tileHeaders[t >> 1] |= hdr16;
                else tileHeaders[t >> 1] |= (hdr16 << 16);
            }

            if (segWordList.Count == 0) { segWordList.Add(0u); segWordList.Add(0u); }
            uint[] segWords = segWordList.ToArray();
            uint[] alphaWords = hasAlpha ? EncodeMask4BitPlane(workImg, alphaW, alphaH) : null;

            int segU4 = (segWords.Length + 3) / 4;
            int actualAlphaU4 = alphaWords != null ? (alphaWords.Length + 3) / 4 : 0;
            int totalU4 = baseU4Final + headerU4 + segU4 + actualAlphaU4;

            sw.Stop();
            return new EdgeSplitSmoothBakedResult
            {
                Width = NativeResolution,
                Height = NativeResolution,
                BaseWidth = baseRes,
                BaseHeight = baseRes,
                TileGrid = TileGrid,
                BandRadiusTile = DefaultBandRadiusTile,
                HasVaryingAlpha = hasAlpha,
                AlphaWidth = alphaW,
                AlphaHeight = alphaH,
                UvCrop = crop,
                BaseRgbWords = baseRgbWords,
                TileHeaderWords = tileHeaders,
                SegmentWords = segWords,
                AlphaWords = alphaWords,
                ActiveTileCount = activeTiles,
                EdgeTileCount = edgeTileCount,
                SmoothOnlyTileCount = TileCount - edgeTileCount,
                TotalSegmentEntries = totalSegEntries,
                TotalUint4s = totalU4,
                TotalConstantBytes = totalU4 * 16,
                ContentHash = image.ComputeContentHashHex(),
                EncodeTimeMs = sw.Elapsed.TotalMilliseconds
            };
        }

        public static Float4 EvaluateBaked(EdgeSplitSmoothBakedResult data, float u, float v, float fwUv = 1f / 1024f)
        {
            Float2 ruv = data.UvCrop.RemapUv(u, v);
            Float3 baseRgb = SampleBaseRgb888Bilinear(data.BaseRgbWords, data.BaseWidth, data.BaseHeight, ruv.X, ruv.Y);

            int tx = ClampInt((int)Math.Floor(ruv.X * TileGrid), 0, TileGrid - 1);
            int ty = ClampInt((int)Math.Floor(ruv.Y * TileGrid), 0, TileGrid - 1);
            int tIdx = ty * TileGrid + tx;
            uint hw = data.TileHeaderWords[tIdx >> 1];
            uint hdr16 = ((tIdx & 1) == 0) ? (hw & 0xFFFFu) : (hw >> 16);
            int segCount = (int)(hdr16 >> 13);
            int firstSeg = (int)(hdr16 & 0x1FFFu);

            float outR = baseRgb.X, outG = baseRgb.Y, outB = baseRgb.Z;

            if (segCount > 0)
            {
                float lu = Clamp01(ruv.X * TileGrid - tx);
                float lv = Clamp01(ruv.Y * TileGrid - ty);
                float radius = data.BandRadiusTile;
                float bestDist = radius;
                float bestSd = 0f;
                float bestUAlong = 0f;
                Float3 bestLeft = new Float3(0f, 0f, 0f);
                Float3 bestRight = new Float3(0f, 0f, 0f);
                bool found = false;

                for (int i = 0; i < segCount; i++)
                {
                    int wOff = (firstSeg + i) * 2;
                    uint w0 = data.SegmentWords[wOff];
                    uint w1 = data.SegmentWords[wOff + 1];

                    float x0 = (w0 & 0xFFu) * (1.5f / 255f) - 0.25f;
                    float y0 = ((w0 >> 8) & 0xFFu) * (1.5f / 255f) - 0.25f;
                    float x1 = ((w0 >> 16) & 0xFFu) * (1.5f / 255f) - 0.25f;
                    float y1 = ((w0 >> 24) & 0xFFu) * (1.5f / 255f) - 0.25f;

                    float ex = x1 - x0;
                    float ey = y1 - y0;
                    float len2 = ex * ex + ey * ey;
                    if (len2 < 1e-6f) continue;

                    float px = lu - x0;
                    float py = lv - y0;
                    float t = Clamp01((px * ex + py * ey) / len2);
                    float dx = px - ex * t;
                    float dy = py - ey * t;
                    float d2 = dx * dx + dy * dy;
                    if (d2 < bestDist * bestDist)
                    {
                        float d = (float)Math.Sqrt(d2);
                        float invLen = 1f / (float)Math.Sqrt(len2);
                        bestDist = d;
                        bestSd = (py * ex - px * ey) * invLen;
                        bestUAlong = (dx * ex + dy * ey) * invLen;
                        bestLeft = UnpackRgb565(w1 & 0xFFFFu);
                        bestRight = UnpackRgb565(w1 >> 16);
                        found = true;
                    }
                }

                if (found)
                {
                    float fwTile = fwUv * TileGrid;
                    float aa = Math.Max(fwTile * 0.85f, 0.012f) + Math.Abs(bestUAlong) * 0.75f;
                    float sideMix = SmoothStep(-aa, aa, bestSd);
                    float er = bestRight.X + (bestLeft.X - bestRight.X) * sideMix;
                    float eg = bestRight.Y + (bestLeft.Y - bestRight.Y) * sideMix;
                    float eb = bestRight.Z + (bestLeft.Z - bestRight.Z) * sideMix;

                    float f = Clamp01(1f - bestDist / radius);
                    float falloff = f * f * (3f - 2f * f);
                    outR = baseRgb.X + (er - baseRgb.X) * falloff;
                    outG = baseRgb.Y + (eg - baseRgb.Y) * falloff;
                    outB = baseRgb.Z + (eb - baseRgb.Z) * falloff;
                }
            }

            float alpha = 1f;
            if (data.HasVaryingAlpha && data.AlphaWords != null)
                alpha = SampleMask4BitBilinear(data.AlphaWords, data.AlphaWidth, data.AlphaHeight, ruv.X, ruv.Y);

            return new Float4(Clamp01(outR), Clamp01(outG), Clamp01(outB), Clamp01(alpha));
        }

        public static RgbaImage DecodeBaked(EdgeSplitSmoothBakedResult data, int width, int height)
        {
            var img = new RgbaImage(width, height);
            float fwUv = 1f / Math.Max(width, height);
            for (int y = 0; y < height; y++)
            {
                float v = (y + 0.5f) / height;
                for (int x = 0; x < width; x++)
                {
                    float u = (x + 0.5f) / width;
                    img.SetPixel(x, y, EvaluateBaked(data, u, v, fwUv));
                }
            }
            return img;
        }

        // =========================================================================================
        // Shared Internal Helpers (Reused by TiledGaussian2DEncoder & DiffusionCurvesEncoder)
        // =========================================================================================
        internal static List<DirectedContourSegment> ExtractSharpContourSegments(
            RgbaImage img,
            float[] baseUpRgb3,
            float gradThreshold,
            float baseErrThreshold,
            float dpTolerancePx,
            float minSegLenUv,
            float minContrast)
        {
            int w = img.Width;
            int h = img.Height;
            int n = w * h;

            var mag = new float[n];
            var gxArr = new float[n];
            var gyArr = new float[n];

            // 1. RGB vector Sobel gradient (captures both luma and isoluminant chroma boundaries!)
            for (int y = 1; y < h - 1; y++)
            {
                for (int x = 1; x < w - 1; x++)
                {
                    int idx = y * w + x;
                    Float4 c00 = img.GetPixel(x - 1, y - 1);
                    Float4 c10 = img.GetPixel(x, y - 1);
                    Float4 c20 = img.GetPixel(x + 1, y - 1);
                    Float4 c01 = img.GetPixel(x - 1, y);
                    Float4 c21 = img.GetPixel(x + 1, y);
                    Float4 c02 = img.GetPixel(x - 1, y + 1);
                    Float4 c12 = img.GetPixel(x, y + 1);
                    Float4 c22 = img.GetPixel(x + 1, y + 1);

                    float gxr = (c20.X + 2f * c21.X + c22.X) - (c00.X + 2f * c01.X + c02.X);
                    float gxg = (c20.Y + 2f * c21.Y + c22.Y) - (c00.Y + 2f * c01.Y + c02.Y);
                    float gxb = (c20.Z + 2f * c21.Z + c22.Z) - (c00.Z + 2f * c01.Z + c02.Z);

                    float gyr = (c02.X + 2f * c12.X + c22.X) - (c00.X + 2f * c10.X + c20.X);
                    float gyg = (c02.Y + 2f * c12.Y + c22.Y) - (c00.Y + 2f * c10.Y + c20.Y);
                    float gyb = (c02.Z + 2f * c12.Z + c22.Z) - (c00.Z + 2f * c10.Z + c20.Z);

                    // Scale by 0.25 so a 0->1 step edge has gradient magnitude ~1.0
                    float gxx = (gxr * gxr + gxg * gxg + gxb * gxb) * 0.0625f;
                    float gyy = (gyr * gyr + gyg * gyg + gyb * gyb) * 0.0625f;
                    float gxy = (gxr * gyr + gxg * gyg + gxb * gyb) * 0.0625f;
                    float m = (float)Math.Sqrt((gxx + gyy) * (1f / 3f));
                    mag[idx] = m;

                    // Dominant gradient direction via 2x2 structure tensor (consistent orientation via luma sign)
                    float lx = 0.299f * gxr + 0.587f * gxg + 0.114f * gxb;
                    float ly = 0.299f * gyr + 0.587f * gyg + 0.114f * gyb;
                    float lLen = (float)Math.Sqrt(lx * lx + ly * ly);
                    if (lLen > 1e-4f)
                    {
                        gxArr[idx] = lx / lLen;
                        gyArr[idx] = ly / lLen;
                    }
                    else
                    {
                        // Isoluminant chroma edge: pick strongest channel
                        float rx = Math.Abs(gxr) + Math.Abs(gyr);
                        float gxC = Math.Abs(gxg) + Math.Abs(gyg);
                        float bx = Math.Abs(gxb) + Math.Abs(gyb);
                        float sx = rx >= gxC && rx >= bx ? gxr : (gxC >= bx ? gxg : gxb);
                        float sy = rx >= gxC && rx >= bx ? gyr : (gxC >= bx ? gyg : gyb);
                        float sLen = (float)Math.Sqrt(sx * sx + sy * sy);
                        if (sLen > 1e-5f) { gxArr[idx] = sx / sLen; gyArr[idx] = sy / sLen; }
                    }
                }
            }

            // 2. Non-Maximum Suppression + Base-Error Gating (ZERO edges on smooth gradients!)
            var isEdge = new byte[n];
            var subX = new float[n];
            var subY = new float[n];

            for (int y = 2; y < h - 2; y++)
            {
                for (int x = 2; x < w - 2; x++)
                {
                    int idx = y * w + x;
                    float m = mag[idx];
                    if (m < gradThreshold) continue;

                    // Check if smooth base actually blurs here (skip smooth gradients that base already matches!)
                    if (baseUpRgb3 != null && baseErrThreshold > 0f)
                    {
                        float maxErr = 0f;
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            int row = (y + dy) * w;
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int p = row + (x + dx);
                                int o4 = p * 4;
                                int o3 = p * 3;
                                float er = Math.Abs(img.Pixels[o4] - baseUpRgb3[o3]);
                                float eg = Math.Abs(img.Pixels[o4 + 1] - baseUpRgb3[o3 + 1]);
                                float eb = Math.Abs(img.Pixels[o4 + 2] - baseUpRgb3[o3 + 2]);
                                float e = Math.Max(er, Math.Max(eg, eb));
                                if (e > maxErr) maxErr = e;
                            }
                        }
                        if (maxErr < baseErrThreshold) continue;
                    }

                    float nx = gxArr[idx];
                    float ny = gyArr[idx];
                    int sdx = (int)Math.Round(nx);
                    int sdy = (int)Math.Round(ny);
                    if (sdx == 0 && sdy == 0) continue;

                    float mPos = mag[(y + sdy) * w + (x + sdx)];
                    float mNeg = mag[(y - sdy) * w + (x - sdx)];
                    if (m >= mPos && m > mNeg)
                    {
                        // Subpixel parabolic peak localization along normal
                        float denom = 2f * (mNeg - 2f * m + mPos);
                        float shift = Math.Abs(denom) > 1e-5f ? Clamp((mNeg - mPos) / denom, -0.5f, 0.5f) : 0f;
                        isEdge[idx] = 1;
                        subX[idx] = x + 0.5f + shift * sdx;
                        subY[idx] = y + 0.5f + shift * sdy;
                    }
                }
            }

            // 3. Deterministic 8-neighbor chain tracing with corner breaking + Douglas-Peucker simplification
            var visited = new byte[n];
            var segments = new List<DirectedContourSegment>(1024);
            var chain = new List<Float2>(128);
            int[] ndx = { 1, 1, 0, -1, -1, -1, 0, 1 };
            int[] ndy = { 0, 1, 1, 1, 0, -1, -1, -1 };

            float invW = 1f / w;
            float invH = 1f / h;
            float sampleOffsetPx = Math.Max(1.8f, w * 0.0045f);

            for (int y = 2; y < h - 2; y++)
            {
                for (int x = 2; x < w - 2; x++)
                {
                    int startIdx = y * w + x;
                    if (isEdge[startIdx] == 0 || visited[startIdx] != 0) continue;

                    chain.Clear();
                    int cx = x, cy = y;
                    float prevTx = 0f, prevTy = 0f;
                    bool hasPrevDir = false;

                    while (true)
                    {
                        int cIdx = cy * w + cx;
                        visited[cIdx] = 1;
                        chain.Add(new Float2(subX[cIdx], subY[cIdx]));
                        if (chain.Count >= 64) break;

                        int bestNx = -1, bestNy = -1;
                        float bestScore = -1e9f;
                        for (int d = 0; d < 8; d++)
                        {
                            int nx = cx + ndx[d];
                            int ny = cy + ndy[d];
                            if (nx < 2 || nx >= w - 2 || ny < 2 || ny >= h - 2) continue;
                            int nIdx = ny * w + nx;
                            if (isEdge[nIdx] == 0 || visited[nIdx] != 0) continue;

                            float stepLen = (ndx[d] != 0 && ndy[d] != 0) ? 1.41421356f : 1f;
                            float tx = ndx[d] / stepLen;
                            float ty = ndy[d] / stepLen;
                            float dirScore = 0f;
                            if (hasPrevDir)
                            {
                                float align = tx * prevTx + ty * prevTy;
                                if (align < 0.35f) continue; // Break sharply at corners (> ~70 deg)
                                dirScore = align * 2f;
                            }
                            float score = dirScore + mag[nIdx];
                            if (score > bestScore)
                            {
                                bestScore = score;
                                bestNx = nx;
                                bestNy = ny;
                            }
                        }

                        if (bestNx < 0) break;
                        float dx = bestNx - cx;
                        float dy = bestNy - cy;
                        float dl = (float)Math.Sqrt(dx * dx + dy * dy);
                        prevTx = dx / dl;
                        prevTy = dy / dl;
                        hasPrevDir = true;
                        cx = bestNx;
                        cy = bestNy;
                    }

                    if (chain.Count < 3) continue;

                    List<Float2> simplified = DouglasPeucker(chain, dpTolerancePx);
                    for (int s = 0; s < simplified.Count - 1; s++)
                    {
                        float ax = simplified[s].X * invW;
                        float ay = simplified[s].Y * invH;
                        float bx = simplified[s + 1].X * invW;
                        float by = simplified[s + 1].Y * invH;
                        float ex = bx - ax;
                        float ey = by - ay;
                        float len = (float)Math.Sqrt(ex * ex + ey * ey);
                        if (len < minSegLenUv) continue;

                        // Sample clean left & right colors along the segment at 3 tap positions
                        float nLx = -ey / len;
                        float nLy = ex / len;
                        float offU = nLx * (sampleOffsetPx * invW);
                        float offV = nLy * (sampleOffsetPx * invH);

                        Float3 leftCol = SampleSideColor3Tap(img, ax, ay, bx, by, offU, offV);
                        Float3 rightCol = SampleSideColor3Tap(img, ax, ay, bx, by, -offU, -offV);
                        float contrast = ColorDist(leftCol, rightCol);
                        if (contrast < minContrast) continue;

                        float importance = len * contrast;
                        segments.Add(new DirectedContourSegment(ax, ay, bx, by, leftCol, rightCol, importance));
                    }
                }
            }

            return segments;
        }

        private static Float3 SampleSideColor3Tap(RgbaImage img, float ax, float ay, float bx, float by, float offU, float offV)
        {
            Float4 c0 = img.SampleBilinearClamped(ax + (bx - ax) * 0.25f + offU, ay + (by - ay) * 0.25f + offV);
            Float4 c1 = img.SampleBilinearClamped(ax + (bx - ax) * 0.50f + offU, ay + (by - ay) * 0.50f + offV);
            Float4 c2 = img.SampleBilinearClamped(ax + (bx - ax) * 0.75f + offU, ay + (by - ay) * 0.75f + offV);
            // Median of 3 taps per channel suppresses outliers near T-junctions & corners!
            return new Float3(
                Median3(c0.X, c1.X, c2.X),
                Median3(c0.Y, c1.Y, c2.Y),
                Median3(c0.Z, c1.Z, c2.Z));
        }

        private static float Median3(float a, float b, float c)
        {
            if (a > b) { float t = a; a = b; b = t; }
            if (b > c) { float t = b; b = c; c = t; }
            if (a > b) { float t = a; a = b; b = t; }
            return b;
        }

        private static List<Float2> DouglasPeucker(List<Float2> pts, float eps)
        {
            int n = pts.Count;
            if (n <= 2) return new List<Float2>(pts);

            var keep = new bool[n];
            keep[0] = true;
            keep[n - 1] = true;
            var stack = new Stack<(int start, int end)>();
            stack.Push((0, n - 1));
            float eps2 = eps * eps;

            while (stack.Count > 0)
            {
                var (s, e) = stack.Pop();
                if (e - s <= 1) continue;
                Float2 a = pts[s];
                Float2 b = pts[e];
                float dx = b.X - a.X;
                float dy = b.Y - a.Y;
                float len2 = dx * dx + dy * dy;

                int maxIdx = -1;
                float maxD2 = -1f;
                for (int i = s + 1; i < e; i++)
                {
                    float px = pts[i].X - a.X;
                    float py = pts[i].Y - a.Y;
                    float t = len2 > 1e-8f ? Clamp01((px * dx + py * dy) / len2) : 0f;
                    float ex = px - dx * t;
                    float ey = py - dy * t;
                    float d2 = ex * ex + ey * ey;
                    if (d2 > maxD2)
                    {
                        maxD2 = d2;
                        maxIdx = i;
                    }
                }

                if (maxIdx > s && maxD2 > eps2)
                {
                    keep[maxIdx] = true;
                    stack.Push((s, maxIdx));
                    stack.Push((maxIdx, e));
                }
            }

            var res = new List<Float2>();
            for (int i = 0; i < n; i++)
                if (keep[i]) res.Add(pts[i]);
            return res;
        }

        private static bool IsRedundantSegment(DirectedContourSegment cand, List<DirectedContourSegment> existing, float minMidDist)
        {
            float cmx = 0.5f * (cand.X0 + cand.X1);
            float cmy = 0.5f * (cand.Y0 + cand.Y1);
            float cdx = cand.X1 - cand.X0;
            float cdy = cand.Y1 - cand.Y0;
            float cLen = (float)Math.Sqrt(cdx * cdx + cdy * cdy);
            if (cLen < 1e-6f) return true;
            cdx /= cLen;
            cdy /= cLen;

            float minDist2 = minMidDist * minMidDist;
            for (int i = 0; i < existing.Count; i++)
            {
                DirectedContourSegment ex = existing[i];
                float emx = 0.5f * (ex.X0 + ex.X1);
                float emy = 0.5f * (ex.Y0 + ex.Y1);
                float dx = cmx - emx;
                float dy = cmy - emy;
                if (dx * dx + dy * dy > minDist2) continue;

                float edx = ex.X1 - ex.X0;
                float edy = ex.Y1 - ex.Y0;
                float eLen = (float)Math.Sqrt(edx * edx + edy * edy);
                if (eLen < 1e-6f) continue;
                float align = Math.Abs((cdx * edx + cdy * edy) / eLen);
                if (align > 0.85f) return true;
            }
            return false;
        }

        internal static bool ClipSegmentToBox(
            ref float x0, ref float y0, ref float x1, ref float y1,
            float minX, float minY, float maxX, float maxY)
        {
            // Liang-Barsky exact line segment clipping
            float dx = x1 - x0;
            float dy = y1 - y0;
            float t0 = 0f, t1 = 1f;
            float[] p = { -dx, dx, -dy, dy };
            float[] q = { x0 - minX, maxX - x0, y0 - minY, maxY - y0 };

            for (int i = 0; i < 4; i++)
            {
                if (Math.Abs(p[i]) < 1e-8f)
                {
                    if (q[i] < 0f) return false;
                }
                else
                {
                    float r = q[i] / p[i];
                    if (p[i] < 0f)
                    {
                        if (r > t1) return false;
                        if (r > t0) t0 = r;
                    }
                    else
                    {
                        if (r < t0) return false;
                        if (r < t1) t1 = r;
                    }
                }
            }

            float nx0 = x0 + t0 * dx;
            float ny0 = y0 + t0 * dy;
            float nx1 = x0 + t1 * dx;
            float ny1 = y0 + t1 * dy;
            x0 = nx0; y0 = ny0; x1 = nx1; y1 = ny1;
            return true;
        }

        private static float MinDistSegmentToUnitSquare(float x0, float y0, float x1, float y1)
        {
            float minD = float.MaxValue;
            for (int s = 0; s <= 4; s++)
            {
                float t = s * 0.25f;
                float x = x0 + (x1 - x0) * t;
                float y = y0 + (y1 - y0) * t;
                float dx = x < 0f ? -x : (x > 1f ? x - 1f : 0f);
                float dy = y < 0f ? -y : (y > 1f ? y - 1f : 0f);
                float d = (float)Math.Sqrt(dx * dx + dy * dy);
                if (d < minD) minD = d;
            }
            return minD;
        }

        internal static Float4[] FitSmooth4x4Grid(RgbaImage img)
        {
            // Solve 16x16 Ridge Least Squares for exact piecewise-bilinear 4x4 RGBA control points
            int sw = Math.Min(64, img.Width);
            int sh = Math.Min(64, img.Height);
            RgbaImage small = img.ResizeBilinear(sw, sh);

            const int m = 16;
            var aMat = new double[m * m];
            var rhs = new double[m * 4];
            var w = new float[16];

            for (int y = 0; y < sh; y++)
            {
                float ty = ((y + 0.5f) / sh) * 3f;
                float wy0 = Clamp01(1f - Math.Abs(ty - 0f));
                float wy1 = Clamp01(1f - Math.Abs(ty - 1f));
                float wy2 = Clamp01(1f - Math.Abs(ty - 2f));
                float wy3 = Clamp01(1f - Math.Abs(ty - 3f));

                for (int x = 0; x < sw; x++)
                {
                    float tx = ((x + 0.5f) / sw) * 3f;
                    float wx0 = Clamp01(1f - Math.Abs(tx - 0f));
                    float wx1 = Clamp01(1f - Math.Abs(tx - 1f));
                    float wx2 = Clamp01(1f - Math.Abs(tx - 2f));
                    float wx3 = Clamp01(1f - Math.Abs(tx - 3f));

                    w[0] = wx0 * wy0; w[1] = wx1 * wy0; w[2] = wx2 * wy0; w[3] = wx3 * wy0;
                    w[4] = wx0 * wy1; w[5] = wx1 * wy1; w[6] = wx2 * wy1; w[7] = wx3 * wy1;
                    w[8] = wx0 * wy2; w[9] = wx1 * wy2; w[10] = wx2 * wy2; w[11] = wx3 * wy2;
                    w[12] = wx0 * wy3; w[13] = wx1 * wy3; w[14] = wx2 * wy3; w[15] = wx3 * wy3;

                    Float4 c = small.GetPixel(x, y);
                    for (int r = 0; r < m; r++)
                    {
                        float wr = w[r];
                        if (wr <= 0f) continue;
                        rhs[r * 4] += wr * c.X;
                        rhs[r * 4 + 1] += wr * c.Y;
                        rhs[r * 4 + 2] += wr * c.Z;
                        rhs[r * 4 + 3] += wr * c.W;
                        for (int col = r; col < m; col++)
                        {
                            float wc = w[col];
                            if (wc <= 0f) continue;
                            double prod = wr * wc;
                            aMat[r * m + col] += prod;
                            if (col != r) aMat[col * m + r] += prod;
                        }
                    }
                }
            }

            for (int i = 0; i < m; i++) aMat[i * m + i] += 1e-2;
            SolveLinearSystem(aMat, rhs, m, 4);

            var grid = new Float4[16];
            for (int i = 0; i < 16; i++)
            {
                grid[i] = new Float4(
                    Clamp01((float)rhs[i * 4]),
                    Clamp01((float)rhs[i * 4 + 1]),
                    Clamp01((float)rhs[i * 4 + 2]),
                    Clamp01((float)rhs[i * 4 + 3]));
            }
            return grid;
        }

        internal static Float4 Sample4x4Grid(Float4[] grid, float u, float v)
        {
            float tx = Clamp01(u) * 3f;
            float ty = Clamp01(v) * 3f;
            float wx0 = Clamp01(1f - Math.Abs(tx - 0f));
            float wx1 = Clamp01(1f - Math.Abs(tx - 1f));
            float wx2 = Clamp01(1f - Math.Abs(tx - 2f));
            float wx3 = Clamp01(1f - Math.Abs(tx - 3f));

            float wy0 = Clamp01(1f - Math.Abs(ty - 0f));
            float wy1 = Clamp01(1f - Math.Abs(ty - 1f));
            float wy2 = Clamp01(1f - Math.Abs(ty - 2f));
            float wy3 = Clamp01(1f - Math.Abs(ty - 3f));

            float r = 0f, g = 0f, b = 0f, a = 0f;
            float[] wy = { wy0, wy1, wy2, wy3 };
            float[] wx = { wx0, wx1, wx2, wx3 };
            for (int j = 0; j < 4; j++)
            {
                float wj = wy[j];
                if (wj <= 0f) continue;
                int row = j * 4;
                for (int i = 0; i < 4; i++)
                {
                    float wij = wj * wx[i];
                    if (wij <= 0f) continue;
                    Float4 c = grid[row + i];
                    r += c.X * wij;
                    g += c.Y * wij;
                    b += c.Z * wij;
                    a += c.W * wij;
                }
            }
            return new Float4(r, g, b, a);
        }

        internal static uint[] BuildRefinedBaseRgb888(RgbaImage srcImg, int baseRes, bool allSolid, Float4 solidMean)
        {
            int pixelCount = baseRes * baseRes;
            int totalBytes = pixelCount * 3;
            var words = new uint[(totalBytes + 3) / 4];

            if (allSolid)
            {
                uint r8 = (uint)ClampInt((int)Math.Round(Clamp01(solidMean.X) * 255f), 0, 255);
                uint g8 = (uint)ClampInt((int)Math.Round(Clamp01(solidMean.Y) * 255f), 0, 255);
                uint b8 = (uint)ClampInt((int)Math.Round(Clamp01(solidMean.Z) * 255f), 0, 255);
                for (int i = 0; i < pixelCount; i++)
                    WriteBaseRgb888(words, i, r8, g8, b8);
                return words;
            }

            var baseFloats = new float[pixelCount * 3];
            float scaleX = (float)srcImg.Width / baseRes;
            float scaleY = (float)srcImg.Height / baseRes;
            for (int by = 0; by < baseRes; by++)
            {
                int y0 = ClampInt((int)Math.Floor(by * scaleY), 0, srcImg.Height - 1);
                int y1 = ClampInt((int)Math.Ceiling((by + 1) * scaleY), y0 + 1, srcImg.Height);
                for (int bx = 0; bx < baseRes; bx++)
                {
                    int x0 = ClampInt((int)Math.Floor(bx * scaleX), 0, srcImg.Width - 1);
                    int x1 = ClampInt((int)Math.Ceiling((bx + 1) * scaleX), x0 + 1, srcImg.Width);
                    double sr = 0, sg = 0, sb = 0;
                    int cnt = 0;
                    for (int py = y0; py < y1; py++)
                    {
                        int row = py * srcImg.Width;
                        for (int px = x0; px < x1; px++)
                        {
                            int o = (row + px) * 4;
                            sr += srcImg.Pixels[o];
                            sg += srcImg.Pixels[o + 1];
                            sb += srcImg.Pixels[o + 2];
                            cnt++;
                        }
                    }
                    double inv = 1.0 / Math.Max(1, cnt);
                    int dst = (by * baseRes + bx) * 3;
                    baseFloats[dst] = Clamp01((float)(sr * inv));
                    baseFloats[dst + 1] = Clamp01((float)(sg * inv));
                    baseFloats[dst + 2] = Clamp01((float)(sb * inv));
                }
            }

            const int refRes = 256;
            RgbaImage img256 = srcImg.ResizeBilinear(refRes, refRes);
            var errAcc = new float[pixelCount * 3];
            var wAcc = new float[pixelCount];
            float invRef = 1f / refRes;

            for (int iter = 0; iter < 2; iter++)
            {
                Array.Clear(errAcc, 0, errAcc.Length);
                Array.Clear(wAcc, 0, wAcc.Length);

                for (int y = 0; y < refRes; y++)
                {
                    float fy = ((y + 0.5f) * invRef) * baseRes - 0.5f;
                    int y0 = (int)Math.Floor(fy);
                    float ty = fy - y0;
                    int iy0 = ClampInt(y0, 0, baseRes - 1);
                    int iy1 = ClampInt(y0 + 1, 0, baseRes - 1);
                    float wy0 = 1f - ty, wy1 = ty;

                    for (int x = 0; x < refRes; x++)
                    {
                        float fx = ((x + 0.5f) * invRef) * baseRes - 0.5f;
                        int x0 = (int)Math.Floor(fx);
                        float tx = fx - x0;
                        int ix0 = ClampInt(x0, 0, baseRes - 1);
                        int ix1 = ClampInt(x0 + 1, 0, baseRes - 1);
                        float wx0 = 1f - tx, wx1 = tx;

                        int i00 = iy0 * baseRes + ix0;
                        int i10 = iy0 * baseRes + ix1;
                        int i01 = iy1 * baseRes + ix0;
                        int i11 = iy1 * baseRes + ix1;
                        float w00 = wx0 * wy0, w10 = wx1 * wy0, w01 = wx0 * wy1, w11 = wx1 * wy1;

                        float pr = baseFloats[i00 * 3] * w00 + baseFloats[i10 * 3] * w10 + baseFloats[i01 * 3] * w01 + baseFloats[i11 * 3] * w11;
                        float pg = baseFloats[i00 * 3 + 1] * w00 + baseFloats[i10 * 3 + 1] * w10 + baseFloats[i01 * 3 + 1] * w01 + baseFloats[i11 * 3 + 1] * w11;
                        float pb = baseFloats[i00 * 3 + 2] * w00 + baseFloats[i10 * 3 + 2] * w10 + baseFloats[i01 * 3 + 2] * w01 + baseFloats[i11 * 3 + 2] * w11;

                        int o4 = (y * refRes + x) * 4;
                        float dr = img256.Pixels[o4] - pr;
                        float dg = img256.Pixels[o4 + 1] - pg;
                        float db = img256.Pixels[o4 + 2] - pb;

                        errAcc[i00 * 3] += dr * w00; errAcc[i00 * 3 + 1] += dg * w00; errAcc[i00 * 3 + 2] += db * w00; wAcc[i00] += w00;
                        errAcc[i10 * 3] += dr * w10; errAcc[i10 * 3 + 1] += dg * w10; errAcc[i10 * 3 + 2] += db * w10; wAcc[i10] += w10;
                        errAcc[i01 * 3] += dr * w01; errAcc[i01 * 3 + 1] += dg * w01; errAcc[i01 * 3 + 2] += db * w01; wAcc[i01] += w01;
                        errAcc[i11 * 3] += dr * w11; errAcc[i11 * 3 + 1] += dg * w11; errAcc[i11 * 3 + 2] += db * w11; wAcc[i11] += w11;
                    }
                }

                for (int i = 0; i < pixelCount; i++)
                {
                    float wt = wAcc[i];
                    if (wt < 1e-5f) continue;
                    float step = 0.65f / wt;
                    baseFloats[i * 3] = Clamp01(baseFloats[i * 3] + errAcc[i * 3] * step);
                    baseFloats[i * 3 + 1] = Clamp01(baseFloats[i * 3 + 1] + errAcc[i * 3 + 1] * step);
                    baseFloats[i * 3 + 2] = Clamp01(baseFloats[i * 3 + 2] + errAcc[i * 3 + 2] * step);
                }
            }

            for (int i = 0; i < pixelCount; i++)
            {
                uint r8 = (uint)ClampInt((int)Math.Round(baseFloats[i * 3] * 255f), 0, 255);
                uint g8 = (uint)ClampInt((int)Math.Round(baseFloats[i * 3 + 1] * 255f), 0, 255);
                uint b8 = (uint)ClampInt((int)Math.Round(baseFloats[i * 3 + 2] * 255f), 0, 255);
                WriteBaseRgb888(words, i, r8, g8, b8);
            }
            return words;
        }

        internal static void WriteBaseRgb888(uint[] words, int pixelIdx, uint r8, uint g8, uint b8)
        {
            int byteOff = pixelIdx * 3;
            WriteByte(words, byteOff, r8);
            WriteByte(words, byteOff + 1, g8);
            WriteByte(words, byteOff + 2, b8);
        }

        private static void WriteByte(uint[] words, int byteOff, uint val)
        {
            int wIdx = byteOff >> 2;
            int shift = (byteOff & 3) * 8;
            words[wIdx] = (words[wIdx] & ~(0xFFu << shift)) | ((val & 0xFFu) << shift);
        }

        internal static Float3 FetchBaseRgb888(uint[] words, int width, int height, int x, int y)
        {
            int wx = ClampInt(x, 0, width - 1);
            int wy = ClampInt(y, 0, height - 1);
            int byteOff = (wy * width + wx) * 3;
            int wIdx = byteOff >> 2;
            int bShift = (byteOff & 3) * 8;
            uint w0 = words[wIdx];
            uint packed = (bShift <= 8) ? (w0 >> bShift) : ((w0 >> bShift) | (words[wIdx + 1] << (32 - bShift)));
            return new Float3(
                (packed & 0xFFu) * (1f / 255f),
                ((packed >> 8) & 0xFFu) * (1f / 255f),
                ((packed >> 16) & 0xFFu) * (1f / 255f));
        }

        internal static Float3 SampleBaseRgb888Bilinear(uint[] words, int width, int height, float u, float v)
        {
            u = Clamp01(u);
            v = Clamp01(v);
            float fx = u * width - 0.5f;
            float fy = v * height - 0.5f;
            int x0 = (int)Math.Floor(fx);
            int y0 = (int)Math.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;
            Float3 c00 = FetchBaseRgb888(words, width, height, x0, y0);
            Float3 c10 = FetchBaseRgb888(words, width, height, x0 + 1, y0);
            Float3 c01 = FetchBaseRgb888(words, width, height, x0, y0 + 1);
            Float3 c11 = FetchBaseRgb888(words, width, height, x0 + 1, y0 + 1);
            float w00 = (1f - tx) * (1f - ty);
            float w10 = tx * (1f - ty);
            float w01 = (1f - tx) * ty;
            float w11 = tx * ty;
            return new Float3(
                c00.X * w00 + c10.X * w10 + c01.X * w01 + c11.X * w11,
                c00.Y * w00 + c10.Y * w10 + c01.Y * w01 + c11.Y * w11,
                c00.Z * w00 + c10.Z * w10 + c01.Z * w01 + c11.Z * w11);
        }

        internal static void ReconstructBaseBilinear(uint[] baseWords, int baseRes, int dstRes, float[] dstRgb3)
        {
            float invDst = 1f / dstRes;
            for (int y = 0; y < dstRes; y++)
            {
                float v = (y + 0.5f) * invDst;
                for (int x = 0; x < dstRes; x++)
                {
                    float u = (x + 0.5f) * invDst;
                    Float3 c = SampleBaseRgb888Bilinear(baseWords, baseRes, baseRes, u, v);
                    int o3 = (y * dstRes + x) * 3;
                    dstRgb3[o3] = c.X;
                    dstRgb3[o3 + 1] = c.Y;
                    dstRgb3[o3 + 2] = c.Z;
                }
            }
        }

        internal static uint[] EncodeMask4BitPlane(RgbaImage img, int w, int h)
        {
            RgbaImage small = img.ResizeBilinear(w, h);
            int total = w * h;
            var words = new uint[(total + 7) / 8];
            for (int i = 0; i < total; i++)
            {
                uint q = (uint)ClampInt((int)Math.Round(Clamp01(small.Pixels[i * 4 + 3]) * 15f), 0, 15);
                words[i >> 3] |= q << ((i & 7) * 4);
            }
            return words;
        }

        internal static float SampleMask4BitBilinear(uint[] words, int w, int h, float u, float v)
        {
            u = Clamp01(u);
            v = Clamp01(v);
            float fx = u * w - 0.5f;
            float fy = v * h - 0.5f;
            int x0 = (int)Math.Floor(fx);
            int y0 = (int)Math.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;
            float m00 = FetchMask4(words, w, h, x0, y0);
            float m10 = FetchMask4(words, w, h, x0 + 1, y0);
            float m01 = FetchMask4(words, w, h, x0, y0 + 1);
            float m11 = FetchMask4(words, w, h, x0 + 1, y0 + 1);
            return (m00 * (1f - tx) + m10 * tx) * (1f - ty) + (m01 * (1f - tx) + m11 * tx) * ty;
        }

        private static float FetchMask4(uint[] words, int w, int h, int x, int y)
        {
            int wx = ClampInt(x, 0, w - 1);
            int wy = ClampInt(y, 0, h - 1);
            int idx = wy * w + wx;
            uint q = (words[idx >> 3] >> ((idx & 7) * 4)) & 0xFu;
            return q * (1f / 15f);
        }

        internal static bool CheckNearSolid(RgbaImage img, out Float4 mean)
        {
            int n = img.Width * img.Height;
            double sr = 0, sg = 0, sb = 0, sa = 0;
            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                sr += img.Pixels[o];
                sg += img.Pixels[o + 1];
                sb += img.Pixels[o + 2];
                sa += img.Pixels[o + 3];
            }
            float mr = (float)(sr / n), mg = (float)(sg / n), mb = (float)(sb / n), ma = (float)(sa / n);
            mean = new Float4(mr, mg, mb, ma);
            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                if (Math.Abs(img.Pixels[o] - mr) > 0.002f ||
                    Math.Abs(img.Pixels[o + 1] - mg) > 0.002f ||
                    Math.Abs(img.Pixels[o + 2] - mb) > 0.002f)
                    return false;
            }
            return true;
        }

        internal static uint PackRgb565(Float3 c)
        {
            uint r = (uint)ClampInt((int)Math.Round(Clamp01(c.X) * 31f), 0, 31);
            uint g = (uint)ClampInt((int)Math.Round(Clamp01(c.Y) * 63f), 0, 63);
            uint b = (uint)ClampInt((int)Math.Round(Clamp01(c.Z) * 31f), 0, 31);
            return (r << 11) | (g << 5) | b;
        }

        internal static Float3 UnpackRgb565(uint c)
        {
            return new Float3(
                ((c >> 11) & 31u) * (1f / 31f),
                ((c >> 5) & 63u) * (1f / 63f),
                (c & 31u) * (1f / 31f));
        }

        internal static uint PackTileLocalCoord8(float val, float minVal, float range)
        {
            float norm = Clamp01((val - minVal) / range);
            return (uint)ClampInt((int)Math.Round(norm * 255f), 0, 255);
        }

        internal static float ColorDist(Float3 a, Float3 b)
        {
            float dr = a.X - b.X;
            float dg = a.Y - b.Y;
            float db = a.Z - b.Z;
            return (float)Math.Sqrt(dr * dr + dg * dg + db * db);
        }

        internal static int CompareSegmentsDesc(DirectedContourSegment a, DirectedContourSegment b)
        {
            int c = b.Importance.CompareTo(a.Importance);
            if (c != 0) return c;
            c = a.X0.CompareTo(b.X0);
            if (c != 0) return c;
            return a.Y0.CompareTo(b.Y0);
        }

        private static void SolveLinearSystem(double[] a, double[] b, int n, int rhsCols)
        {
            for (int col = 0; col < n; col++)
            {
                int pivot = col;
                double maxAbs = Math.Abs(a[col * n + col]);
                for (int r = col + 1; r < n; r++)
                {
                    double v = Math.Abs(a[r * n + col]);
                    if (v > maxAbs) { maxAbs = v; pivot = r; }
                }
                if (maxAbs < 1e-12) continue;
                if (pivot != col)
                {
                    for (int c = col; c < n; c++)
                    {
                        double tmp = a[col * n + c];
                        a[col * n + c] = a[pivot * n + c];
                        a[pivot * n + c] = tmp;
                    }
                    for (int k = 0; k < rhsCols; k++)
                    {
                        double tmp = b[col * rhsCols + k];
                        b[col * rhsCols + k] = b[pivot * rhsCols + k];
                        b[pivot * rhsCols + k] = tmp;
                    }
                }
                double diag = a[col * n + col];
                for (int r = col + 1; r < n; r++)
                {
                    double factor = a[r * n + col] / diag;
                    if (Math.Abs(factor) < 1e-15) continue;
                    for (int c = col + 1; c < n; c++) a[r * n + c] -= factor * a[col * n + c];
                    for (int k = 0; k < rhsCols; k++) b[r * rhsCols + k] -= factor * b[col * rhsCols + k];
                }
            }
            for (int r = n - 1; r >= 0; r--)
            {
                double diag = a[r * n + r];
                if (Math.Abs(diag) < 1e-12) continue;
                for (int k = 0; k < rhsCols; k++)
                {
                    double sum = b[r * rhsCols + k];
                    for (int c = r + 1; c < n; c++) sum -= a[r * n + c] * b[c * rhsCols + k];
                    b[r * rhsCols + k] = sum / diag;
                }
            }
        }

        private static float SmoothStep(float e0, float e1, float x)
        {
            float t = Clamp01((x - e0) / Math.Max(1e-7f, e1 - e0));
            return t * t * (3f - 2f * t);
        }

        private static int ClampInt(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        private static Float4 Clamp01(Float4 c) => new Float4(Clamp01(c.X), Clamp01(c.Y), Clamp01(c.Z), Clamp01(c.W));
    }
}
