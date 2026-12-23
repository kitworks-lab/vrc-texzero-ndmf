using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace KitWorks.TexZero.Core
{
    public sealed class TiledGaussian2DBakedResult
    {
        public int Width;
        public int Height;
        public int BaseWidth;
        public int BaseHeight;
        public int TileGrid;
        public bool HasVaryingAlpha;
        public int AlphaWidth;
        public int AlphaHeight;
        public UvCropRect UvCrop;

        /// <summary>Packed 24-bit RGB888 continuous base layer (3 bytes/px, little-endian uint stream).</summary>
        public uint[] BaseRgbWords;

        /// <summary>
        /// 576 uints (24x24 tile headers):
        ///   bits [31:24] = gaussianCount (0..32)
        ///   bits [23:0]  = firstGaussianIdx
        /// </summary>
        public uint[] TileHeaderWords;

        /// <summary>
        /// 2 uints (8 bytes) per anisotropic 2D elliptical Gaussian:
        ///   word0 = cx(6) | cy(6)<<6 | theta(6)<<12 | sxCode(7)<<18 | syCode(7)<<25
        ///   word1 = dr11(11) | dg11(11)<<11 | db10(10)<<22 (signed biased RGB residual in [-1.5, +1.5])
        /// </summary>
        public uint[] GaussianWords;

        /// <summary>Optional 4-bit smooth alpha plane.</summary>
        public uint[] AlphaWords;

        public int ActiveTileCount;
        public int NonEmptyTileCount;
        public int TotalGaussians;
        public int TotalUint4s;
        public int TotalConstantBytes;
        public string ContentHash;
        public double EncodeTimeMs;

        public string BuildSummary()
        {
            return $"Base={BaseWidth}px RGB888, 24x24 Tiles={NonEmptyTileCount}/{TileGrid * TileGrid} ({TotalGaussians} 2DGS)";
        }
    }

    /// <summary>
    /// Phase 8 Method 2-b: Tiled Anisotropic 2D Gaussian Splatting Residual Encoder (<= 60 KB SM 5.0).
    /// Layer 1: 64x64 24-bit RGB888 smooth bilinear base (zero mosaic, exact skin/gradient tone).
    /// Layer 2: 24x24 tiled anisotropic elliptical 2D Gaussians with C1 compact support (r < 0.5 tile width),
    ///          enabling mathematically seamless 2x2 nearest-tile GPU evaluation with ZERO tile seams and ZERO duplication!
    /// Fitted in single-threaded deterministic C# using fast closed-form 2x2 PCA covariance eigendecomposition + quantization-in-the-loop.
    /// </summary>
    public static class TiledGaussian2DEncoder
    {
        public const int NativeResolution = 1024;
        public const int TileGrid = 24;
        public const int TileCount = TileGrid * TileGrid; // 576
        public const int HardMaxUint4s = BlockBC1Encoder.HardMaxUint4s;
        public const int HardMaxConstantBytes = HardMaxUint4s * 16;

        // Log-spaced inverse sigma: invS = 55.5556 * 2^(-3.643856 * u), sigma in [0.018 .. 0.225] tile widths
        public const float InvSigmaMax = 55.5556f;
        public const float InvSigmaLog2Span = 3.643856f;
        public const float AmpMax = 1.5f;

        private struct PackedGaussian
        {
            public uint Word0;
            public uint Word1;
        }

        public static TiledGaussian2DBakedResult EncodeBaked(
            RgbaImage image,
            int targetBaseRes = 64,
            int maxTotalGaussians = 3200,
            int maxPerTile = 14,
            int maxConstantBytes = HardMaxConstantBytes,
            UvCropRect? uvCrop = null,
            bool[] activeTileMask32 = null)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            var sw = Stopwatch.StartNew();

            UvCropRect crop = uvCrop ?? UvCropRect.Full;
            int budgetBytes = Math.Min(Math.Max(8192, maxConstantBytes), HardMaxConstantBytes);
            int budgetUint4s = budgetBytes / 16;
            int perTileCap = ClampInt(maxPerTile, 1, 24);

            ImageAnalysisMetrics metrics = ImageAnalyzer.Analyze(image);
            bool hasAlpha = metrics.HasVaryingAlpha;

            const int workRes = 512;
            RgbaImage workImg = image.CropAndResizeBilinear(crop, workRes, workRes);
            bool allSolid = EdgeSplitSmoothEncoder.CheckNearSolid(workImg, out Float4 globalMean);

            int alphaW = hasAlpha ? 128 : 0;
            int alphaH = hasAlpha ? 128 : 0;
            int alphaU4 = hasAlpha ? (((alphaW * alphaH + 7) / 8 + 3) / 4) : 0;
            if (hasAlpha && alphaU4 + 900 > budgetUint4s)
            {
                alphaW = 64;
                alphaH = 64;
                alphaU4 = ((alphaW * alphaH + 7) / 8 + 3) / 4;
            }

            const int headerU4 = TileCount / 4; // 576 / 4 = 144 uint4 = 2.25 KB

            int baseRes = allSolid ? 4 : ClampInt(targetBaseRes, 48, 80);
            while (!allSolid && baseRes > 48)
            {
                int baseWords = (baseRes * baseRes * 3 + 3) / 4;
                int baseU4 = (baseWords + 3) / 4;
                if (baseU4 + headerU4 + alphaU4 + 900 <= budgetUint4s) break;
                baseRes = Math.Max(48, baseRes - 16);
            }

            // 1. Build bilinear-refined RGB888 Base Layer
            uint[] baseRgbWords = EdgeSplitSmoothEncoder.BuildRefinedBaseRgb888(workImg, baseRes, allSolid, globalMean);
            int baseU4Final = (baseRgbWords.Length + 3) / 4;

            int availGaussU4 = Math.Max(1, budgetUint4s - baseU4Final - headerU4 - alphaU4 - 2);
            int gaussBudget = Math.Min(maxTotalGaussians, availGaussU4 * 2);

            // Map optional 32x32 activeTileMask to 24x24 tile grid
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

            var tileGaussians = new List<PackedGaussian>[TileCount];
            for (int t = 0; t < TileCount; t++) tileGaussians[t] = new List<PackedGaussian>(perTileCap);

            if (!allSolid && gaussBudget > 0)
            {
                // 2. Compute residual image at 512x512 against exact GPU-matched bilinear base
                var baseUp = new float[workRes * workRes * 3];
                EdgeSplitSmoothEncoder.ReconstructBaseBilinear(baseRgbWords, baseRes, workRes, baseUp);

                var resR = new float[workRes * workRes];
                var resG = new float[workRes * workRes];
                var resB = new float[workRes * workRes];
                for (int i = 0; i < workRes * workRes; i++)
                {
                    int o4 = i * 4;
                    int o3 = i * 3;
                    resR[i] = workImg.Pixels[o4] - baseUp[o3];
                    resG[i] = workImg.Pixels[o4 + 1] - baseUp[o3 + 1];
                    resB[i] = workImg.Pixels[o4 + 2] - baseUp[o3 + 2];
                }

                // 3. Allocate Gaussian budget across tiles proportionally to initial residual energy (0 for flat tiles!)
                var tileSse = new double[TileCount];
                double totalSse = 0.0;
                float pixPerTile = (float)workRes / TileGrid;

                for (int ty = 0; ty < TileGrid; ty++)
                {
                    int y0 = ClampInt((int)Math.Floor(ty * pixPerTile), 0, workRes - 1);
                    int y1 = ClampInt((int)Math.Ceiling((ty + 1) * pixPerTile), y0 + 1, workRes);
                    for (int tx = 0; tx < TileGrid; tx++)
                    {
                        int tIdx = ty * TileGrid + tx;
                        if (!active24[tIdx]) continue;
                        int x0 = ClampInt((int)Math.Floor(tx * pixPerTile), 0, workRes - 1);
                        int x1 = ClampInt((int)Math.Ceiling((tx + 1) * pixPerTile), x0 + 1, workRes);
                        double sse = 0.0;
                        for (int py = y0; py < y1; py++)
                        {
                            int row = py * workRes;
                            for (int px = x0; px < x1; px++)
                            {
                                int p = row + px;
                                sse += resR[p] * resR[p] + resG[p] * resG[p] + resB[p] * resB[p];
                            }
                        }
                        if (sse > 0.04)
                        {
                            tileSse[tIdx] = sse;
                            totalSse += sse;
                        }
                    }
                }

                if (totalSse > 1e-6)
                {
                    // Sort tiles by residual SSE descending and allocate integer quotas
                    var tileOrder = new List<int>(TileCount);
                    var tileQuota = new int[TileCount];
                    int allocated = 0;
                    for (int t = 0; t < TileCount; t++)
                    {
                        if (tileSse[t] <= 0.0) continue;
                        tileOrder.Add(t);
                        int q = (int)Math.Floor(gaussBudget * (tileSse[t] / totalSse));
                        if (q > perTileCap) q = perTileCap;
                        tileQuota[t] = q;
                        allocated += q;
                    }
                    tileOrder.Sort((a, b) =>
                    {
                        int c = tileSse[b].CompareTo(tileSse[a]);
                        return c != 0 ? c : a.CompareTo(b);
                    });

                    // Distribute remaining budget to highest-SSE tiles not yet at perTileCap
                    int guardLoop = 0;
                    while (allocated < gaussBudget && tileOrder.Count > 0 && guardLoop++ < 32)
                    {
                        bool anyAdded = false;
                        for (int i = 0; i < tileOrder.Count && allocated < gaussBudget; i++)
                        {
                            int t = tileOrder[i];
                            if (tileQuota[t] < perTileCap)
                            {
                                tileQuota[t]++;
                                allocated++;
                                anyAdded = true;
                            }
                        }
                        if (!anyAdded) break;
                    }

                    // 4. Greedy Anisotropic PCA Fitting in 2 interleaved rounds so overlapping tails cooperate cleanly!
                    int maxRounds = perTileCap;
                    int patchRadPx = (int)Math.Ceiling(0.5f * pixPerTile); // 11 px at 512/24
                    float invPixPerTile = 1f / pixPerTile;

                    for (int round = 0; round < maxRounds; round++)
                    {
                        for (int oi = 0; oi < tileOrder.Count; oi++)
                        {
                            int tIdx = tileOrder[oi];
                            if (round >= tileQuota[tIdx]) continue;

                            int tx = tIdx % TileGrid;
                            int ty = tIdx / TileGrid;
                            if (!FitOneAnisotropicGaussian(
                                tx, ty, workRes, pixPerTile, invPixPerTile, patchRadPx,
                                resR, resG, resB, out PackedGaussian pg))
                            {
                                tileQuota[tIdx] = round; // Stop early once tile residual is flat
                                continue;
                            }
                            tileGaussians[tIdx].Add(pg);
                        }
                    }
                }
            }

            // 5. Pack Tile Headers (576 uint) & Gaussian Words (2 uint / Gaussian)
            var tileHeaders = new uint[TileCount];
            var gaussWordList = new List<uint>(Math.Max(2, gaussBudget * 2));
            int nonEmptyTiles = 0;
            int totalGaussians = 0;

            for (int t = 0; t < TileCount; t++)
            {
                List<PackedGaussian> list = tileGaussians[t];
                int cnt = Math.Min(list.Count, 255);
                if (cnt > 0)
                {
                    nonEmptyTiles++;
                    tileHeaders[t] = ((uint)cnt << 24) | ((uint)totalGaussians & 0x00FFFFFFu);
                    for (int i = 0; i < cnt; i++)
                    {
                        gaussWordList.Add(list[i].Word0);
                        gaussWordList.Add(list[i].Word1);
                    }
                    totalGaussians += cnt;
                }
            }

            if (gaussWordList.Count == 0) { gaussWordList.Add(0u); gaussWordList.Add(0u); }
            uint[] gaussWords = gaussWordList.ToArray();
            uint[] alphaWords = hasAlpha ? EdgeSplitSmoothEncoder.EncodeMask4BitPlane(workImg, alphaW, alphaH) : null;

            int gaussU4 = (gaussWords.Length + 3) / 4;
            int actualAlphaU4 = alphaWords != null ? (alphaWords.Length + 3) / 4 : 0;
            int totalU4 = baseU4Final + headerU4 + gaussU4 + actualAlphaU4;

            sw.Stop();
            return new TiledGaussian2DBakedResult
            {
                Width = NativeResolution,
                Height = NativeResolution,
                BaseWidth = baseRes,
                BaseHeight = baseRes,
                TileGrid = TileGrid,
                HasVaryingAlpha = hasAlpha,
                AlphaWidth = alphaW,
                AlphaHeight = alphaH,
                UvCrop = crop,
                BaseRgbWords = baseRgbWords,
                TileHeaderWords = tileHeaders,
                GaussianWords = gaussWords,
                AlphaWords = alphaWords,
                ActiveTileCount = activeCount,
                NonEmptyTileCount = nonEmptyTiles,
                TotalGaussians = totalGaussians,
                TotalUint4s = totalU4,
                TotalConstantBytes = totalU4 * 16,
                ContentHash = image.ComputeContentHashHex(),
                EncodeTimeMs = sw.Elapsed.TotalMilliseconds
            };
        }

        private static bool FitOneAnisotropicGaussian(
            int tx, int ty,
            int workRes,
            float pixPerTile,
            float invPixPerTile,
            int patchRadPx,
            float[] resR, float[] resG, float[] resB,
            out PackedGaussian packed)
        {
            packed = default;
            int x0 = ClampInt((int)Math.Floor(tx * pixPerTile), 0, workRes - 1);
            int x1 = ClampInt((int)Math.Ceiling((tx + 1) * pixPerTile), x0 + 1, workRes);
            int y0 = ClampInt((int)Math.Floor(ty * pixPerTile), 0, workRes - 1);
            int y1 = ClampInt((int)Math.Ceiling((ty + 1) * pixPerTile), y0 + 1, workRes);

            // Find peak residual pixel in tile (slightly smoothed energy for stability)
            int bestPx = x0, bestPy = y0;
            float bestErr = 0f;
            for (int py = y0; py < y1; py++)
            {
                int row = py * workRes;
                for (int px = x0; px < x1; px++)
                {
                    int p = row + px;
                    float e = resR[p] * resR[p] + resG[p] * resG[p] + resB[p] * resB[p];
                    if (e > bestErr)
                    {
                        bestErr = e;
                        bestPx = px;
                        bestPy = py;
                    }
                }
            }

            if (bestErr < 0.00018f) return false; // RMS < 0.008 -> already smooth & accurate

            int peakIdx = bestPy * workRes + bestPx;
            float pr = resR[peakIdx], pg = resG[peakIdx], pb = resB[peakIdx];
            float pLen = (float)Math.Sqrt(pr * pr + pg * pg + pb * pb);
            if (pLen < 1e-4f) return false;
            float dirR = pr / pLen, dirG = pg / pLen, dirB = pb / pLen;

            // Local weighted 2x2 PCA covariance around peak within radius <= 0.45 tile
            int wx0 = Math.Max(0, bestPx - patchRadPx);
            int wx1 = Math.Min(workRes - 1, bestPx + patchRadPx);
            int wy0 = Math.Max(0, bestPy - patchRadPx);
            int wy1 = Math.Min(workRes - 1, bestPy + patchRadPx);

            float peakTx = (bestPx + 0.5f) * invPixPerTile;
            float peakTy = (bestPy + 0.5f) * invPixPerTile;

            double sumW = 0, sumX = 0, sumY = 0;
            for (int py = wy0; py <= wy1; py++)
            {
                float dy = (py + 0.5f) * invPixPerTile - peakTy;
                int row = py * workRes;
                for (int px = wx0; px <= wx1; px++)
                {
                    float dx = (px + 0.5f) * invPixPerTile - peakTx;
                    float r2 = dx * dx + dy * dy;
                    if (r2 >= 0.20f) continue;
                    int p = row + px;
                    float proj = resR[p] * dirR + resG[p] * dirG + resB[p] * dirB;
                    if (proj <= pLen * 0.20f) continue;
                    double w = proj * (1.0 - r2 * 4.5);
                    sumW += w;
                    sumX += w * dx;
                    sumY += w * dy;
                }
            }

            float cxTile = peakTx;
            float cyTile = peakTy;
            if (sumW > 1e-6)
            {
                cxTile = Clamp(peakTx + (float)(sumX / sumW) * 0.35f, tx + 0.01f, tx + 0.99f);
                cyTile = Clamp(peakTy + (float)(sumY / sumW) * 0.35f, ty + 0.01f, ty + 0.99f);
            }

            double cxx = 0, cxy = 0, cyy = 0, covW = 0;
            for (int py = wy0; py <= wy1; py++)
            {
                float dy = (py + 0.5f) * invPixPerTile - cyTile;
                int row = py * workRes;
                for (int px = wx0; px <= wx1; px++)
                {
                    float dx = (px + 0.5f) * invPixPerTile - cxTile;
                    float r2 = dx * dx + dy * dy;
                    if (r2 >= 0.22f) continue;
                    int p = row + px;
                    float proj = resR[p] * dirR + resG[p] * dirG + resB[p] * dirB;
                    if (proj <= pLen * 0.18f) continue;
                    double w = proj * (1.0 - r2 * 4.0);
                    covW += w;
                    cxx += w * dx * dx;
                    cxy += w * dx * dy;
                    cyy += w * dy * dy;
                }
            }

            float baseTheta = 0f;
            float baseSx = 0.06f;
            float baseSy = 0.06f;
            if (covW > 1e-6)
            {
                cxx /= covW;
                cxy /= covW;
                cyy /= covW;
                double trace = cxx + cyy;
                double diff = cxx - cyy;
                double disc = Math.Sqrt(diff * diff + 4.0 * cxy * cxy);
                double lam1 = Math.Max(0.00035, 0.5 * (trace + disc));
                double lam2 = Math.Max(0.00035, 0.5 * (trace - disc));
                baseSx = Clamp((float)Math.Sqrt(lam1) * 1.15f, 0.020f, 0.22f);
                baseSy = Clamp((float)Math.Sqrt(lam2) * 1.15f, 0.020f, 0.22f);
                baseTheta = (float)(0.5 * Math.Atan2(2.0 * cxy, diff));
                if (baseTheta < 0f) baseTheta += (float)Math.PI;
                if (baseTheta >= (float)Math.PI) baseTheta -= (float)Math.PI;
            }

            // Quantize center & theta to exact GPU grid first (quantization-in-the-loop!)
            uint qCx = (uint)ClampInt((int)Math.Round(Clamp01(cxTile - tx) * 63f), 0, 63);
            uint qCy = (uint)ClampInt((int)Math.Round(Clamp01(cyTile - ty) * 63f), 0, 63);
            uint qTh = (uint)ClampInt((int)Math.Round(baseTheta * (64f / (float)Math.PI)), 0, 63) & 63u;

            float qCxTile = tx + qCx * (1f / 63f);
            float qCyTile = ty + qCy * (1f / 63f);
            float qTheta = qTh * ((float)Math.PI / 64f);
            float cs = (float)Math.Cos(qTheta);
            float sn = (float)Math.Sin(qTheta);

            // Evaluate 4 scale candidates (PCA x0.75, PCA x1.05, PCA x1.45, and tight isotropic dot)
            float[] candSx = { baseSx * 0.72f, baseSx * 1.05f, baseSx * 1.45f, 0.032f };
            float[] candSy = { baseSy * 0.72f, baseSy * 1.05f, baseSy * 1.45f, 0.032f };

            uint bestQSx = 0, bestQSy = 0;
            float bestDr = 0f, bestDg = 0f, bestDb = 0f;
            double bestScore = -1.0;

            int ex0 = Math.Max(0, (int)Math.Floor((qCxTile - 0.5f) * pixPerTile));
            int ex1 = Math.Min(workRes - 1, (int)Math.Ceiling((qCxTile + 0.5f) * pixPerTile));
            int ey0 = Math.Max(0, (int)Math.Floor((qCyTile - 0.5f) * pixPerTile));
            int ey1 = Math.Min(workRes - 1, (int)Math.Ceiling((qCyTile + 0.5f) * pixPerTile));

            for (int c = 0; c < 4; c++)
            {
                uint qSx = EncodeSigma7(candSx[c]);
                uint qSy = EncodeSigma7(candSy[c]);
                float invSx = DecodeInvSigma7(qSx);
                float invSy = DecodeInvSigma7(qSy);

                double dotR = 0, dotG = 0, dotB = 0, norm2 = 0;
                for (int py = ey0; py <= ey1; py++)
                {
                    float dy = (py + 0.5f) * invPixPerTile - qCyTile;
                    int row = py * workRes;
                    for (int px = ex0; px <= ex1; px++)
                    {
                        float dx = (px + 0.5f) * invPixPerTile - qCxTile;
                        float r2 = dx * dx + dy * dy;
                        if (r2 >= 0.25f) continue;
                        float xr = dx * cs + dy * sn;
                        float yr = -dx * sn + dy * cs;
                        float q = (xr * invSx) * (xr * invSx) + (yr * invSy) * (yr * invSy);
                        if (q > 16f) continue;
                        float win = 1f - r2 * 4f;
                        float g = (float)Math.Exp(-0.5f * q) * (win * win);
                        int p = row + px;
                        norm2 += g * g;
                        dotR += g * resR[p];
                        dotG += g * resG[p];
                        dotB += g * resB[p];
                    }
                }

                if (norm2 < 1e-6) continue;
                double denom = norm2 + 1e-4;
                double score = (dotR * dotR + dotG * dotG + dotB * dotB) / denom;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestQSx = qSx;
                    bestQSy = qSy;
                    bestDr = Clamp((float)(dotR / denom), -AmpMax, AmpMax);
                    bestDg = Clamp((float)(dotG / denom), -AmpMax, AmpMax);
                    bestDb = Clamp((float)(dotB / denom), -AmpMax, AmpMax);
                }
            }

            if (bestScore < 1e-5) return false;

            // Pack and decode exact quantized amplitude before subtracting from residual!
            uint qDr = (uint)ClampInt((int)Math.Round(bestDr * (1023f / AmpMax)) + 1023, 0, 2046);
            uint qDg = (uint)ClampInt((int)Math.Round(bestDg * (1023f / AmpMax)) + 1023, 0, 2046);
            uint qDb = (uint)ClampInt((int)Math.Round(bestDb * (511f / AmpMax)) + 511, 0, 1022);

            float fDr = ((int)qDr - 1023) * (AmpMax / 1023f);
            float fDg = ((int)qDg - 1023) * (AmpMax / 1023f);
            float fDb = ((int)qDb - 511) * (AmpMax / 511f);
            float fInvSx = DecodeInvSigma7(bestQSx);
            float fInvSy = DecodeInvSigma7(bestQSy);

            for (int py = ey0; py <= ey1; py++)
            {
                float dy = (py + 0.5f) * invPixPerTile - qCyTile;
                int row = py * workRes;
                for (int px = ex0; px <= ex1; px++)
                {
                    float dx = (px + 0.5f) * invPixPerTile - qCxTile;
                    float r2 = dx * dx + dy * dy;
                    if (r2 >= 0.25f) continue;
                    float xr = dx * cs + dy * sn;
                    float yr = -dx * sn + dy * cs;
                    float q = (xr * fInvSx) * (xr * fInvSx) + (yr * fInvSy) * (yr * fInvSy);
                    if (q > 16f) continue;
                    float win = 1f - r2 * 4f;
                    float g = (float)Math.Exp(-0.5f * q) * (win * win);
                    int p = row + px;
                    resR[p] -= fDr * g;
                    resG[p] -= fDg * g;
                    resB[p] -= fDb * g;
                }
            }

            packed = new PackedGaussian
            {
                Word0 = qCx | (qCy << 6) | (qTh << 12) | (bestQSx << 18) | (bestQSy << 25),
                Word1 = qDr | (qDg << 11) | (qDb << 22)
            };
            return true;
        }

        public static Float4 EvaluateBaked(TiledGaussian2DBakedResult data, float u, float v)
        {
            Float2 ruv = data.UvCrop.RemapUv(u, v);
            Float3 baseRgb = EdgeSplitSmoothEncoder.SampleBaseRgb888Bilinear(data.BaseRgbWords, data.BaseWidth, data.BaseHeight, ruv.X, ruv.Y);

            float gx = ruv.X * TileGrid;
            float gy = ruv.Y * TileGrid;
            int tx = ClampInt((int)Math.Floor(gx), 0, TileGrid - 1);
            int ty = ClampInt((int)Math.Floor(gy), 0, TileGrid - 1);
            float fx = gx - tx;
            float fy = gy - ty;
            int stepX = fx < 0.5f ? -1 : 1;
            int stepY = fy < 0.5f ? -1 : 1;

            float rr = baseRgb.X, rg = baseRgb.Y, rb = baseRgb.Z;

            for (int dy = 0; dy < 2; dy++)
            {
                int nty = ty + (dy == 0 ? 0 : stepY);
                if (nty < 0 || nty >= TileGrid) continue;
                for (int dx = 0; dx < 2; dx++)
                {
                    int ntx = tx + (dx == 0 ? 0 : stepX);
                    if (ntx < 0 || ntx >= TileGrid) continue;

                    uint hdr = data.TileHeaderWords[nty * TileGrid + ntx];
                    int gCount = (int)(hdr >> 24);
                    if (gCount == 0) continue;
                    int firstIdx = (int)(hdr & 0x00FFFFFFu);

                    for (int k = 0; k < gCount; k++)
                    {
                        int wOff = (firstIdx + k) * 2;
                        uint w0 = data.GaussianWords[wOff];
                        uint w1 = data.GaussianWords[wOff + 1];

                        float gCx = ntx + (w0 & 63u) * (1f / 63f);
                        float gCy = nty + ((w0 >> 6) & 63u) * (1f / 63f);
                        float ddx = gx - gCx;
                        float ddy = gy - gCy;
                        float r2 = ddx * ddx + ddy * ddy;
                        if (r2 >= 0.25f) continue;

                        float th = ((w0 >> 12) & 63u) * ((float)Math.PI / 64f);
                        float cs = (float)Math.Cos(th);
                        float sn = (float)Math.Sin(th);
                        float invSx = DecodeInvSigma7((w0 >> 18) & 127u);
                        float invSy = DecodeInvSigma7((w0 >> 25) & 127u);

                        float xr = ddx * cs + ddy * sn;
                        float yr = -ddx * sn + ddy * cs;
                        float q = (xr * invSx) * (xr * invSx) + (yr * invSy) * (yr * invSy);
                        float win = 1f - r2 * 4f;
                        float w = (float)Math.Exp(-0.5f * q) * (win * win);

                        float dr = ((int)(w1 & 0x7FFu) - 1023) * (AmpMax / 1023f);
                        float dg = ((int)((w1 >> 11) & 0x7FFu) - 1023) * (AmpMax / 1023f);
                        float db = ((int)((w1 >> 22) & 0x3FFu) - 511) * (AmpMax / 511f);
                        rr += dr * w;
                        rg += dg * w;
                        rb += db * w;
                    }
                }
            }

            float alpha = 1f;
            if (data.HasVaryingAlpha && data.AlphaWords != null)
                alpha = EdgeSplitSmoothEncoder.SampleMask4BitBilinear(data.AlphaWords, data.AlphaWidth, data.AlphaHeight, ruv.X, ruv.Y);

            return new Float4(Clamp01(rr), Clamp01(rg), Clamp01(rb), Clamp01(alpha));
        }

        public static RgbaImage DecodeBaked(TiledGaussian2DBakedResult data, int width, int height)
        {
            var img = new RgbaImage(width, height);
            for (int y = 0; y < height; y++)
            {
                float v = (y + 0.5f) / height;
                for (int x = 0; x < width; x++)
                {
                    float u = (x + 0.5f) / width;
                    img.SetPixel(x, y, EvaluateBaked(data, u, v));
                }
            }
            return img;
        }

        internal static uint EncodeSigma7(float sigma)
        {
            float clamped = Clamp(sigma, 0.018f, 0.225f);
            float invS = 1f / clamped;
            float u = (float)(Math.Log(InvSigmaMax / invS) / (Math.Log(2.0) * InvSigmaLog2Span));
            return (uint)ClampInt((int)Math.Round(Clamp01(u) * 127f), 0, 127);
        }

        internal static float DecodeInvSigma7(uint code)
        {
            float u = (code & 127u) * (1f / 127f);
            return InvSigmaMax * (float)Math.Pow(2.0, -InvSigmaLog2Span * u);
        }

        private static int ClampInt(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}
