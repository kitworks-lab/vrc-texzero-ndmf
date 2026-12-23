using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace KitWorks.TexZero.Core
{
    public sealed class DiffusionCurvesFixedResult
    {
        public int CurveCount;
        public Float4[] PackedVectors; // Length 64 (_TZ_P0.._TZ_P63): 0..3 = 2x2 harmonic guide, 4..63 = up to 30 diffusion curves (2 vec4 each)
        public double EncodeTimeMs;
    }

    public sealed class DiffusionCurvesBakedResult
    {
        public int Width;
        public int Height;
        public int GuideWidth;
        public int GuideHeight;
        public int TileGrid;
        public bool HasVaryingAlpha;
        public int AlphaWidth;
        public int AlphaHeight;
        public UvCropRect UvCrop;

        /// <summary>Packed 24-bit RGB888 coarse harmonic guide grid (32x32..48x48).</summary>
        public uint[] GuideRgbWords;

        /// <summary>
        /// 576 uints (24x24 tile headers):
        ///   bits [31:24] = curveCount (0..8)
        ///   bits [23:0]  = firstCurveIdx
        /// </summary>
        public uint[] TileHeaderWords;

        /// <summary>
        /// 2 uints (8 bytes) per tile-local diffusion curve (in 3x3 neighborhood [-1.0, +2.0]):
        ///   word0 = x0(8) | y0(8)<<8 | x1(8)<<16 | y1(8)<<24
        ///   word1 = leftRgb565(16) | rightRgb565(16)<<16
        /// </summary>
        public uint[] CurveWords;

        /// <summary>Optional 4-bit smooth alpha plane.</summary>
        public uint[] AlphaWords;

        public int ActiveTileCount;
        public int CurveTileCount;
        public int TotalCurveEntries;
        public int TotalUint4s;
        public int TotalConstantBytes;
        public string ContentHash;
        public double EncodeTimeMs;

        public string BuildSummary()
        {
            return $"Guide={GuideWidth}px RGB888, 24x24 Tiles={CurveTileCount}/{TileGrid * TileGrid} ({TotalCurveEntries} curves)";
        }
    }

    /// <summary>
    /// Phase 8 Method 3: Real-Time GPU Diffusion Curves Vector Encoder (0.00 MB VRAM, zero texture pre-rasterization!).
    /// Evaluates inverse-distance weighted harmonic color diffusion directly in the pixel shader with fwidth() crisp boundaries.
    /// Supports both Fixed No-Bake (1 KB / up to 30 curves + 2x2 guide) and Pre-Baked SM 5.0 (<= 60 KB / 48x48 guide + 24x24 3x3-tiled curves).
    /// 100% single-threaded and deterministic.
    /// </summary>
    public static class DiffusionCurvesEncoder
    {
        public const int FixedMaxCurves = 30;
        public const int ParameterBankSize = 64;
        public const int NativeResolution = 1024;
        public const int TileGrid = 24;
        public const int TileCount = TileGrid * TileGrid; // 576
        public const int HardMaxUint4s = BlockBC1Encoder.HardMaxUint4s;
        public const int HardMaxConstantBytes = HardMaxUint4s * 16;

        // =========================================================================================
        // 3-a: Fixed No-Bake Encoder (1 KB = 64 float4: 2x2 RGBA guide + up to 30 diffusion curves)
        // =========================================================================================
        public static DiffusionCurvesFixedResult EncodeFixed(RgbaImage image, int maxCurves = 24)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            var sw = Stopwatch.StartNew();

            int curveCap = ClampInt(maxCurves, 0, FixedMaxCurves);
            int workRes = Math.Min(256, Math.Max(64, Math.Min(image.Width, image.Height)));
            RgbaImage workImg = image.ResizeBilinear(workRes, workRes);

            // 1. Fit 2x2 corner harmonic guide (4 corner averages) so far-field regions never wash out
            Float4 c00 = AverageRect(workImg, 0, 0, workRes / 2, workRes / 2);
            Float4 c10 = AverageRect(workImg, workRes / 2, 0, workRes, workRes / 2);
            Float4 c01 = AverageRect(workImg, 0, workRes / 2, workRes / 2, workRes);
            Float4 c11 = AverageRect(workImg, workRes / 2, workRes / 2, workRes, workRes);

            // 2. Extract prominent directed diffusion curves (no base-error suppression needed because curves drive color everywhere)
            List<DirectedContourSegment> rawCurves = EdgeSplitSmoothEncoder.ExtractSharpContourSegments(
                workImg,
                baseUpRgb3: null,
                gradThreshold: 0.14f,
                baseErrThreshold: 0f,
                dpTolerancePx: Math.Max(1.2f, workRes * 0.0085f),
                minSegLenUv: 0.022f,
                minContrast: 0.07f);

            rawCurves.Sort(EdgeSplitSmoothEncoder.CompareSegmentsDesc);
            var chosen = new List<DirectedContourSegment>(curveCap);
            for (int i = 0; i < rawCurves.Count && chosen.Count < curveCap; i++)
            {
                if (IsNearDuplicate(rawCurves[i], chosen, 0.020f)) continue;
                chosen.Add(rawCurves[i]);
            }

            var packed = new Float4[ParameterBankSize];
            packed[0] = c00;
            packed[1] = c10;
            packed[2] = c01;
            packed[3] = c11;

            for (int k = 0; k < chosen.Count; k++)
            {
                DirectedContourSegment s = chosen[k];
                float len = (float)Math.Sqrt((s.X1 - s.X0) * (s.X1 - s.X0) + (s.Y1 - s.Y0) * (s.Y1 - s.Y0));
                uint left565 = EdgeSplitSmoothEncoder.PackRgb565(s.LeftColor);
                uint right565 = EdgeSplitSmoothEncoder.PackRgb565(s.RightColor);
                float weight = Math.Max(0.05f, len);
                float blur = 0.0018f;

                int pOff = 4 + k * 2;
                packed[pOff] = new Float4(s.X0, s.Y0, s.X1, s.Y1);
                packed[pOff + 1] = new Float4((float)left565, (float)right565, weight, blur);
            }

            sw.Stop();
            return new DiffusionCurvesFixedResult
            {
                CurveCount = chosen.Count,
                PackedVectors = packed,
                EncodeTimeMs = sw.Elapsed.TotalMilliseconds
            };
        }

        public static Float4 EvaluateFixed(DiffusionCurvesFixedResult model, float u, float v, float fw = 0.0015f)
        {
            u = u - (float)Math.Floor(u);
            v = v - (float)Math.Floor(v);

            Float4 c00 = model.PackedVectors[0];
            Float4 c10 = model.PackedVectors[1];
            Float4 c01 = model.PackedVectors[2];
            Float4 c11 = model.PackedVectors[3];
            float w00 = (1f - u) * (1f - v);
            float w10 = u * (1f - v);
            float w01 = (1f - u) * v;
            float w11 = u * v;
            Float4 guide = new Float4(
                c00.X * w00 + c10.X * w10 + c01.X * w01 + c11.X * w11,
                c00.Y * w00 + c10.Y * w10 + c01.Y * w01 + c11.Y * w11,
                c00.Z * w00 + c10.Z * w10 + c01.Z * w01 + c11.Z * w11,
                c00.W * w00 + c10.W * w10 + c01.W * w01 + c11.W * w11);

            int count = Math.Min(model.CurveCount, FixedMaxCurves);
            if (count <= 0) return Clamp01(guide);

            const float guideWeight = 2.0f;
            float sumR = guide.X * guideWeight;
            float sumG = guide.Y * guideWeight;
            float sumB = guide.Z * guideWeight;
            float sumW = guideWeight;
            const float eps = 0.00004f;

            for (int k = 0; k < count; k++)
            {
                int pOff = 4 + k * 2;
                Float4 v0 = model.PackedVectors[pOff];
                Float4 v1 = model.PackedVectors[pOff + 1];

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

                float invLen = 1f / (float)Math.Sqrt(len2);
                float sd = (py * ex - px * ey) * invLen;
                float uAlong = (dx * ex + dy * ey) * invLen;
                float aa = Math.Max(fw * 0.85f, v1.W) + Math.Abs(uAlong) * 0.75f;
                float sideMix = SmoothStep(-aa, aa, sd);

                Float3 leftCol = EdgeSplitSmoothEncoder.UnpackRgb565((uint)Math.Round(v1.X));
                Float3 rightCol = EdgeSplitSmoothEncoder.UnpackRgb565((uint)Math.Round(v1.Y));
                float sr = rightCol.X + (leftCol.X - rightCol.X) * sideMix;
                float sg = rightCol.Y + (leftCol.Y - rightCol.Y) * sideMix;
                float sb = rightCol.Z + (leftCol.Z - rightCol.Z) * sideMix;

                float w = v1.Z / (d2 + eps);
                sumR += sr * w;
                sumG += sg * w;
                sumB += sb * w;
                sumW += w;
            }

            float invW = 1f / Math.Max(sumW, 1e-6f);
            return new Float4(Clamp01(sumR * invW), Clamp01(sumG * invW), Clamp01(sumB * invW), Clamp01(guide.W));
        }

        public static RgbaImage DecodeFixed(DiffusionCurvesFixedResult model, int width, int height)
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
        // 3-b: Pre-Baked 60 KB Encoder (48x48 RGB888 Harmonic Guide + 24x24 3x3-Tiled Curves)
        // =========================================================================================
        public static DiffusionCurvesBakedResult EncodeBaked(
            RgbaImage image,
            int targetGuideRes = 48,
            int maxCurvesPerTile = 8,
            int maxConstantBytes = HardMaxConstantBytes,
            UvCropRect? uvCrop = null,
            bool[] activeTileMask32 = null)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            var sw = Stopwatch.StartNew();

            UvCropRect crop = uvCrop ?? UvCropRect.Full;
            int budgetBytes = Math.Min(Math.Max(8192, maxConstantBytes), HardMaxConstantBytes);
            int budgetUint4s = budgetBytes / 16;
            int curvesPerTileCap = ClampInt(maxCurvesPerTile, 1, 8);

            ImageAnalysisMetrics metrics = ImageAnalyzer.Analyze(image);
            bool hasAlpha = metrics.HasVaryingAlpha;

            const int workRes = 512;
            RgbaImage workImg = image.CropAndResizeBilinear(crop, workRes, workRes);
            bool allSolid = EdgeSplitSmoothEncoder.CheckNearSolid(workImg, out Float4 globalMean);

            int alphaW = hasAlpha ? 128 : 0;
            int alphaH = hasAlpha ? 128 : 0;
            int alphaU4 = hasAlpha ? (((alphaW * alphaH + 7) / 8 + 3) / 4) : 0;
            if (hasAlpha && alphaU4 + 800 > budgetUint4s)
            {
                alphaW = 64;
                alphaH = 64;
                alphaU4 = ((alphaW * alphaH + 7) / 8 + 3) / 4;
            }

            const int headerU4 = TileCount / 4; // 576 / 4 = 144 uint4 = 2.25 KB

            int guideRes = allSolid ? 4 : ClampInt(targetGuideRes, 32, 64);
            while (!allSolid && guideRes > 32)
            {
                int gWords = (guideRes * guideRes * 3 + 3) / 4;
                int gU4 = (gWords + 3) / 4;
                if (gU4 + headerU4 + alphaU4 + 900 <= budgetUint4s) break;
                guideRes = Math.Max(32, guideRes - 16);
            }

            // 1. Build smooth 24-bit RGB888 coarse harmonic guide
            uint[] guideRgbWords = EdgeSplitSmoothEncoder.BuildRefinedBaseRgb888(workImg, guideRes, allSolid, globalMean);
            int guideU4Final = (guideRgbWords.Length + 3) / 4;

            int availCurveU4 = Math.Max(1, budgetUint4s - guideU4Final - headerU4 - alphaU4 - 2);
            int maxTotalCurveEntries = availCurveU4 * 2;

            // Map 32x32 active mask to 24x24
            var active24 = new bool[TileCount];
            int activeCount = 0;
            for (int ty = 0; ty < TileGrid; ty++)
            {
                for (int tx = 0; tx < TileGrid; tx++)
                {
                    bool act = true;
                    if (activeTileMask32 != null && activeTileMask32.Length == 1024)
                    {
                        act = false;
                        int sx0 = ClampInt((int)Math.Floor(tx * (32.0 / TileGrid)), 0, 31);
                        int sx1 = ClampInt((int)Math.Ceiling((tx + 1) * (32.0 / TileGrid)) - 1, sx0, 31);
                        int sy0 = ClampInt((int)Math.Floor(ty * (32.0 / TileGrid)), 0, 31);
                        int sy1 = ClampInt((int)Math.Ceiling((ty + 1) * (32.0 / TileGrid)) - 1, sy0, 31);
                        for (int sy = sy0; sy <= sy1 && !act; sy++)
                            for (int sx = sx0; sx <= sx1 && !act; sx++)
                                if (activeTileMask32[sy * 32 + sx]) act = true;
                    }
                    active24[ty * TileGrid + tx] = act;
                    if (act) activeCount++;
                }
            }

            var tileCurveLists = new List<DirectedContourSegment>[TileCount];
            for (int t = 0; t < TileCount; t++) tileCurveLists[t] = new List<DirectedContourSegment>(curvesPerTileCap * 2);

            if (!allSolid && maxTotalCurveEntries > 0)
            {
                var guideUp = new float[workRes * workRes * 3];
                EdgeSplitSmoothEncoder.ReconstructBaseBilinear(guideRgbWords, guideRes, workRes, guideUp);

                List<DirectedContourSegment> globalCurves = EdgeSplitSmoothEncoder.ExtractSharpContourSegments(
                    workImg,
                    guideUp,
                    gradThreshold: 0.10f,
                    baseErrThreshold: 0.016f,
                    dpTolerancePx: 0.65f,
                    minSegLenUv: 0.0045f,
                    minContrast: 0.045f);

                globalCurves.Sort(EdgeSplitSmoothEncoder.CompareSegmentsDesc);

                // Register each curve into every 24x24 tile whose 3x3 neighborhood [-1.0, +2.0] intersects the curve
                for (int i = 0; i < globalCurves.Count; i++)
                {
                    DirectedContourSegment s = globalCurves[i];
                    float minU = Math.Min(s.X0, s.X1) * TileGrid - 0.95f;
                    float maxU = Math.Max(s.X0, s.X1) * TileGrid + 0.95f;
                    float minV = Math.Min(s.Y0, s.Y1) * TileGrid - 0.95f;
                    float maxV = Math.Max(s.Y0, s.Y1) * TileGrid + 0.95f;

                    int tx0 = ClampInt((int)Math.Floor(minU), 0, TileGrid - 1);
                    int tx1 = ClampInt((int)Math.Floor(maxU), 0, TileGrid - 1);
                    int ty0 = ClampInt((int)Math.Floor(minV), 0, TileGrid - 1);
                    int ty1 = ClampInt((int)Math.Floor(maxV), 0, TileGrid - 1);

                    for (int ty = ty0; ty <= ty1; ty++)
                    {
                        for (int tx = tx0; tx <= tx1; tx++)
                        {
                            int tIdx = ty * TileGrid + tx;
                            if (!active24[tIdx]) continue;

                            float lx0 = s.X0 * TileGrid - tx;
                            float ly0 = s.Y0 * TileGrid - ty;
                            float lx1 = s.X1 * TileGrid - tx;
                            float ly1 = s.Y1 * TileGrid - ty;
                            if (!EdgeSplitSmoothEncoder.ClipSegmentToBox(ref lx0, ref ly0, ref lx1, ref ly1, -1.0f, -1.0f, 2.0f, 2.0f))
                                continue;

                            float clippedLen = (float)Math.Sqrt((lx1 - lx0) * (lx1 - lx0) + (ly1 - ly0) * (ly1 - ly0));
                            if (clippedLen < 0.08f) continue;

                            // Prioritize curves closer to the tile interior [0,1]^2 while preserving 3x3 continuity
                            float distToTile = MinDistToUnitSquare(lx0, ly0, lx1, ly1);
                            if (distToTile > 0.95f) continue;
                            float proxW = 1f / (0.15f + distToTile * distToTile);
                            float localImp = clippedLen * EdgeSplitSmoothEncoder.ColorDist(s.LeftColor, s.RightColor) * proxW;

                            List<DirectedContourSegment> list = tileCurveLists[tIdx];
                            if (list.Count < curvesPerTileCap * 3)
                                list.Add(new DirectedContourSegment(lx0, ly0, lx1, ly1, s.LeftColor, s.RightColor, localImp));
                        }
                    }
                }
            }

            // Per-tile pruning + global budget trimming
            var allEntries = new List<(int tileIdx, DirectedContourSegment seg)>(4096);
            for (int t = 0; t < TileCount; t++)
            {
                List<DirectedContourSegment> list = tileCurveLists[t];
                if (list.Count == 0) continue;
                list.Sort(EdgeSplitSmoothEncoder.CompareSegmentsDesc);

                var kept = new List<DirectedContourSegment>(curvesPerTileCap);
                for (int i = 0; i < list.Count && kept.Count < curvesPerTileCap; i++)
                {
                    if (IsNearDuplicate(list[i], kept, 0.10f)) continue;
                    kept.Add(list[i]);
                }
                list.Clear();
                list.AddRange(kept);
                for (int i = 0; i < kept.Count; i++)
                    allEntries.Add((t, kept[i]));
            }

            if (allEntries.Count > maxTotalCurveEntries)
            {
                allEntries.Sort((a, b) => b.seg.Importance.CompareTo(a.seg.Importance));
                for (int t = 0; t < TileCount; t++) tileCurveLists[t].Clear();
                for (int i = 0; i < maxTotalCurveEntries; i++)
                {
                    var e = allEntries[i];
                    if (tileCurveLists[e.tileIdx].Count < curvesPerTileCap)
                        tileCurveLists[e.tileIdx].Add(e.seg);
                }
            }

            var tileHeaders = new uint[TileCount];
            var curveWordList = new List<uint>(Math.Max(2, allEntries.Count * 2));
            int curveTiles = 0;
            int totalEntries = 0;

            for (int t = 0; t < TileCount; t++)
            {
                List<DirectedContourSegment> list = tileCurveLists[t];
                int cnt = Math.Min(list.Count, curvesPerTileCap);
                if (totalEntries + cnt > maxTotalCurveEntries)
                    cnt = Math.Max(0, maxTotalCurveEntries - totalEntries);

                if (cnt > 0)
                {
                    curveTiles++;
                    tileHeaders[t] = ((uint)cnt << 24) | ((uint)totalEntries & 0x00FFFFFFu);
                    for (int i = 0; i < cnt; i++)
                    {
                        DirectedContourSegment s = list[i];
                        uint w0 = EdgeSplitSmoothEncoder.PackTileLocalCoord8(s.X0, -1.0f, 3.0f)
                                | (EdgeSplitSmoothEncoder.PackTileLocalCoord8(s.Y0, -1.0f, 3.0f) << 8)
                                | (EdgeSplitSmoothEncoder.PackTileLocalCoord8(s.X1, -1.0f, 3.0f) << 16)
                                | (EdgeSplitSmoothEncoder.PackTileLocalCoord8(s.Y1, -1.0f, 3.0f) << 24);
                        uint w1 = EdgeSplitSmoothEncoder.PackRgb565(s.LeftColor)
                                | (EdgeSplitSmoothEncoder.PackRgb565(s.RightColor) << 16);
                        curveWordList.Add(w0);
                        curveWordList.Add(w1);
                    }
                    totalEntries += cnt;
                }
            }

            if (curveWordList.Count == 0) { curveWordList.Add(0u); curveWordList.Add(0u); }
            uint[] curveWords = curveWordList.ToArray();
            uint[] alphaWords = hasAlpha ? EdgeSplitSmoothEncoder.EncodeMask4BitPlane(workImg, alphaW, alphaH) : null;

            int curveU4 = (curveWords.Length + 3) / 4;
            int actualAlphaU4 = alphaWords != null ? (alphaWords.Length + 3) / 4 : 0;
            int totalU4 = guideU4Final + headerU4 + curveU4 + actualAlphaU4;

            sw.Stop();
            return new DiffusionCurvesBakedResult
            {
                Width = NativeResolution,
                Height = NativeResolution,
                GuideWidth = guideRes,
                GuideHeight = guideRes,
                TileGrid = TileGrid,
                HasVaryingAlpha = hasAlpha,
                AlphaWidth = alphaW,
                AlphaHeight = alphaH,
                UvCrop = crop,
                GuideRgbWords = guideRgbWords,
                TileHeaderWords = tileHeaders,
                CurveWords = curveWords,
                AlphaWords = alphaWords,
                ActiveTileCount = activeCount,
                CurveTileCount = curveTiles,
                TotalCurveEntries = totalEntries,
                TotalUint4s = totalU4,
                TotalConstantBytes = totalU4 * 16,
                ContentHash = image.ComputeContentHashHex(),
                EncodeTimeMs = sw.Elapsed.TotalMilliseconds
            };
        }

        public static Float4 EvaluateBaked(DiffusionCurvesBakedResult data, float u, float v, float fwUv = 1f / 1024f)
        {
            Float2 ruv = data.UvCrop.RemapUv(u, v);
            Float3 guideRgb = EdgeSplitSmoothEncoder.SampleBaseRgb888Bilinear(data.GuideRgbWords, data.GuideWidth, data.GuideHeight, ruv.X, ruv.Y);

            int tx = ClampInt((int)Math.Floor(ruv.X * TileGrid), 0, TileGrid - 1);
            int ty = ClampInt((int)Math.Floor(ruv.Y * TileGrid), 0, TileGrid - 1);
            uint hdr = data.TileHeaderWords[ty * TileGrid + tx];
            int curveCount = (int)(hdr >> 24);
            int firstIdx = (int)(hdr & 0x00FFFFFFu);

            float outR = guideRgb.X, outG = guideRgb.Y, outB = guideRgb.Z;
            if (curveCount > 0)
            {
                float lu = Clamp01(ruv.X * TileGrid - tx);
                float lv = Clamp01(ruv.Y * TileGrid - ty);
                float fwTile = fwUv * TileGrid;

                const float wGuide = 3.2f;
                float sumR = guideRgb.X * wGuide;
                float sumG = guideRgb.Y * wGuide;
                float sumB = guideRgb.Z * wGuide;
                float sumW = wGuide;

                for (int i = 0; i < curveCount; i++)
                {
                    int wOff = (firstIdx + i) * 2;
                    uint w0 = data.CurveWords[wOff];
                    uint w1 = data.CurveWords[wOff + 1];

                    float x0 = (w0 & 0xFFu) * (3.0f / 255f) - 1.0f;
                    float y0 = ((w0 >> 8) & 0xFFu) * (3.0f / 255f) - 1.0f;
                    float x1 = ((w0 >> 16) & 0xFFu) * (3.0f / 255f) - 1.0f;
                    float y1 = ((w0 >> 24) & 0xFFu) * (3.0f / 255f) - 1.0f;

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
                    if (d2 >= 1.0f) continue;

                    float len = (float)Math.Sqrt(len2);
                    float invLen = 1f / len;
                    float sd = (py * ex - px * ey) * invLen;
                    float uAlong = (dx * ex + dy * ey) * invLen;
                    float aa = Math.Max(fwTile * 0.85f, 0.010f) + Math.Abs(uAlong) * 0.75f;
                    float sideMix = SmoothStep(-aa, aa, sd);

                    Float3 leftCol = EdgeSplitSmoothEncoder.UnpackRgb565(w1 & 0xFFFFu);
                    Float3 rightCol = EdgeSplitSmoothEncoder.UnpackRgb565(w1 >> 16);
                    float sr = rightCol.X + (leftCol.X - rightCol.X) * sideMix;
                    float sg = rightCol.Y + (leftCol.Y - rightCol.Y) * sideMix;
                    float sb = rightCol.Z + (leftCol.Z - rightCol.Z) * sideMix;

                    float win = 1f - d2;
                    float w = (Math.Min(len, 1.5f) * win * win) / (d2 + 0.0005f);
                    sumR += sr * w;
                    sumG += sg * w;
                    sumB += sb * w;
                    sumW += w;
                }

                float invW = 1f / Math.Max(sumW, 1e-6f);
                outR = sumR * invW;
                outG = sumG * invW;
                outB = sumB * invW;
            }

            float alpha = 1f;
            if (data.HasVaryingAlpha && data.AlphaWords != null)
                alpha = EdgeSplitSmoothEncoder.SampleMask4BitBilinear(data.AlphaWords, data.AlphaWidth, data.AlphaHeight, ruv.X, ruv.Y);

            return new Float4(Clamp01(outR), Clamp01(outG), Clamp01(outB), Clamp01(alpha));
        }

        public static RgbaImage DecodeBaked(DiffusionCurvesBakedResult data, int width, int height)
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

        private static Float4 AverageRect(RgbaImage img, int x0, int y0, int x1, int y1)
        {
            double sr = 0, sg = 0, sb = 0, sa = 0;
            int cnt = 0;
            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    Float4 c = img.GetPixel(x, y);
                    sr += c.X; sg += c.Y; sb += c.Z; sa += c.W;
                    cnt++;
                }
            }
            if (cnt == 0) return Float4.One;
            double inv = 1.0 / cnt;
            return new Float4((float)(sr * inv), (float)(sg * inv), (float)(sb * inv), (float)(sa * inv));
        }

        private static bool IsNearDuplicate(DirectedContourSegment cand, List<DirectedContourSegment> existing, float minMidDist)
        {
            float cmx = 0.5f * (cand.X0 + cand.X1);
            float cmy = 0.5f * (cand.Y0 + cand.Y1);
            float d2Thresh = minMidDist * minMidDist;
            for (int i = 0; i < existing.Count; i++)
            {
                DirectedContourSegment ex = existing[i];
                float dx = cmx - 0.5f * (ex.X0 + ex.X1);
                float dy = cmy - 0.5f * (ex.Y0 + ex.Y1);
                if (dx * dx + dy * dy < d2Thresh) return true;
            }
            return false;
        }

        private static float MinDistToUnitSquare(float x0, float y0, float x1, float y1)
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

        private static float SmoothStep(float e0, float e1, float x)
        {
            float t = Clamp01((x - e0) / Math.Max(1e-7f, e1 - e0));
            return t * t * (3f - 2f * t);
        }

        private static int ClampInt(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        private static Float4 Clamp01(Float4 c) => new Float4(Clamp01(c.X), Clamp01(c.Y), Clamp01(c.Z), Clamp01(c.W));
    }
}
