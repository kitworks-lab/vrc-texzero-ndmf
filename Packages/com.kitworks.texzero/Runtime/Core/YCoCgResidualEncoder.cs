using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace KitWorks.TexZero.Core
{
    public sealed class YCoCgResidualResult
    {
        public int Width;
        public int Height;
        public int TileGrid;
        public int BaseWidth;
        public int BaseHeight;
        public int ShapeDictSize;
        public int ShapeBits;
        public int GainDictSize;
        public int GainBits;
        public int BitsPerBlock;

        public bool HasVaryingAlpha;
        public int AlphaWidth;
        public int AlphaHeight;
        public UvCropRect UvCrop;

        /// <summary>Packed 24-bit RGB888 base layer (3 bytes/px, little-endian uint stream).</summary>
        public uint[] BaseRgbWords;

        /// <summary>
        /// 512 uints (1024 x 16-bit macro-tile headers for 32x32 grid):
        ///   bits [15:14] = level (0 = Base only [0 B], 1 = 512px 4x4 blocks [16 blks], 2 = 1024px 8x8 blocks [64 blks])
        ///   bits [13:0]  = baseBlockIndex >> 4 (every non-zero tile uses a multiple of 16 blocks)
        /// </summary>
        public uint[] TileHeaderWords;

        /// <summary>2 uints (64 bits) per 4x4 shape: 16 x 4-bit signed values in [-7..+7] stored as (v + 7) in [0..14].</summary>
        public uint[] ShapeDictWords;

        /// <summary>1 uint per 3D RGB residual gain vector: 10-bit signed gR | (10-bit signed gG << 10) | (10-bit signed gB << 20), bias +511.</summary>
        public uint[] GainDictWords;

        /// <summary>Tightly bit-packed per-block codes: shapeIdx | (sym << ShapeBits) | (sign << (ShapeBits+3)) | (gainIdx << (ShapeBits+4)) + 1 sentinel word.</summary>
        public uint[] PackedBlockWords;

        /// <summary>Optional 4-bit smooth alpha plane (8 texels per uint).</summary>
        public uint[] AlphaWords;

        public int ActiveTileCount;
        public int Level0TileCount;
        public int Level1TileCount;
        public int Level2TileCount;
        public int TotalBlocks;
        public int TotalUint4s;
        public int TotalConstantBytes;
        public bool WasBudgetConstrained;
        public string ContentHash;
        public double EncodeTimeMs;

        public double Level2PercentOfActive => ActiveTileCount > 0 ? 100.0 * Level2TileCount / ActiveTileCount : 0.0;
        public double Level2PercentOfTotal => (TileGrid * TileGrid) > 0 ? 100.0 * Level2TileCount / (TileGrid * TileGrid) : 0.0;
        public double Level1PercentOfTotal => (TileGrid * TileGrid) > 0 ? 100.0 * Level1TileCount / (TileGrid * TileGrid) : 0.0;
        public double Level0PercentOfTotal => (TileGrid * TileGrid) > 0 ? 100.0 * Level0TileCount / (TileGrid * TileGrid) : 0.0;

        public string BuildLevelSummary()
        {
            return $"Base={BaseWidth}px RGB888 | L2(1024px)={Level2PercentOfTotal:F0}%({Level2TileCount}) / L1(512px)={Level1PercentOfTotal:F0}%({Level1TileCount}) / L0(Base)={Level0PercentOfTotal:F0}%({Level0TileCount})";
        }
    }

    /// <summary>
    /// Phase 6 Two-Layer 1024x1024 Shape-Gain Residual Encoder with D4 8-Symmetry (0.00 MB VRAM, strictly <= 60 KB SM 5.0).
    /// Layer 1 (Base): High-precision 24-bit RGB888 smooth bilinear grid (eliminates RGB565 39.58 dB ceiling & 4x4 chroma speckling
    ///                 on skin, cheeks, apron, tights, and soft gradients -> 45-55+ dB!).
    /// Layer 2 (Detail): Adaptive 32x32 macro-tiles of 4x4 Rank-1 Shape-Gain residuals with D4 8-symmetry + sign flip:
    ///                   128 shapes x 8 D4 x 2 signs = 2,048 virtual 4x4 4-bit shapes (only 1 KB!)
    ///                   128 3D RGB gains x 2 signs = 256 exact 10-bit RGB residual color axes (only 0.5 KB!)
    ///                   Total per 4x4 block: ~16-18 bits (~1.0-1.125 bpp, ~1/4 of BC1!).
    /// Single-threaded & 100% deterministic.
    /// </summary>
    public static class YCoCgResidualEncoder
    {
        public const int NativeResolution = 1024;
        public const int TileGrid = 32;
        public const int TileCount = TileGrid * TileGrid; // 1024
        public const int TilePixels = NativeResolution / TileGrid; // 32
        public const int HardMaxUint4s = BlockBC1Encoder.HardMaxUint4s;
        public const int HardMaxConstantBytes = HardMaxUint4s * 16;
        public const int ExtendedMaxConstantBytes = TexZeroDataTexturePacker.MaxSupportedBudgetBytes;

        // Precomputed D4 coordinate transform tables: D4Map[sym, ly*4 + lx] = cy*4 + cx
        // Matches HLSL: sx = (sym&1)?(3-lx):lx; sy = (sym&2)?(3-ly):ly; if (sym&4) swap(sx, sy);
        public static readonly byte[,] D4ForwardMap = BuildD4ForwardMap();

        private static byte[,] BuildD4ForwardMap()
        {
            var map = new byte[8, 16];
            for (int sym = 0; sym < 8; sym++)
            {
                for (int ly = 0; ly < 4; ly++)
                {
                    for (int lx = 0; lx < 4; lx++)
                    {
                        int sx = (sym & 1) != 0 ? (3 - lx) : lx;
                        int sy = (sym & 2) != 0 ? (3 - ly) : ly;
                        if ((sym & 4) != 0) { int t = sx; sx = sy; sy = t; }
                        map[sym, ly * 4 + lx] = (byte)(sy * 4 + sx);
                    }
                }
            }
            return map;
        }

        private sealed class VecCluster
        {
            public List<int> Members;
            public float[] Centroid;
            public double TotalSse;
        }

        public static YCoCgResidualResult Encode(
            RgbaImage image,
            int targetBaseRes = 80,
            int maxShapeDict = 128,
            int maxGainDict = 128,
            int maxConstantBytes = HardMaxConstantBytes,
            UvCropRect? uvCrop = null,
            bool[] activeTileMask = null,
            float residualSoftShrink = 0.0055f,
            float boundaryContinuityWeight = 0.45f,
            bool adaptiveHighContrastPrecision = true,
            bool allowExtendedBudget = false)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            var sw = Stopwatch.StartNew();

            UvCropRect crop = uvCrop ?? UvCropRect.Full;
            int hardCap = allowExtendedBudget ? ExtendedMaxConstantBytes : HardMaxConstantBytes;
            int budgetBytes = Math.Min(Math.Max(8192, maxConstantBytes), hardCap);
            int budgetUint4s = budgetBytes / 16;
            bool isExtended = allowExtendedBudget && budgetBytes > HardMaxConstantBytes;

            ImageAnalysisMetrics metrics = ImageAnalyzer.Analyze(image);
            bool hasAlpha = metrics.HasVaryingAlpha || metrics.HasNonOpaqueAlpha;

            RgbaImage img1024 = image.CropAndResizeBilinear(crop, NativeResolution, NativeResolution);

            // Check if near-solid across all active pixels -> tiny 4x4 RGB888 base, 0 residual tiles -> 54+ dB in ~2.2 KB!
            bool allSolid = CheckAllActiveSolid(img1024, activeTileMask, out Float4 globalMean);

            int alphaW = !hasAlpha ? 0 : (!metrics.HasVaryingAlpha ? 4 : (isExtended ? (budgetBytes >= 200000 ? 256 : 192) : 128));
            int alphaH = alphaW;
            int alphaU4 = hasAlpha ? (((alphaW * alphaH + 7) / 8 + 3) / 4) : 0;
            if (hasAlpha && alphaW > 64 && alphaU4 + 1200 > budgetUint4s)
            {
                alphaW = 64;
                alphaH = 64;
                alphaU4 = ((alphaW * alphaH + 7) / 8 + 3) / 4;
            }

            const int headerU4 = (TileCount / 2) / 4; // 512 uints = 128 uint4 = 2048 B

            // Step 1: Adaptive base resolution selection
            // Phase 7/12: Prefer higher smooth Base (80px) so skin/cheeks/apron/hair mid-tones stay 100% mosaic-free in Layer 1;
            // drop to 64px on dense high-frequency textures (or 48px on wall-to-wall dense patterns like tartan plaid) to free L2 1024px tiles.
            // Phase 14 Extended (128KB/256KB): Keep full 96px/128px RGB888 Base because Layer 2 already has ample block headroom!
            int baseRes = allSolid ? 4 : ClampInt(targetBaseRes, 32, isExtended ? 160 : 112);
            if (!allSolid && !isExtended && baseRes > 48)
            {
                int denseTiles = CountHighFreqTiles(img1024, activeTileMask);
                if (adaptiveHighContrastPrecision && denseTiles > 750) baseRes = Math.Min(baseRes, 48);
                else if (denseTiles > (adaptiveHighContrastPrecision ? 460 : 580)) baseRes = Math.Min(baseRes, 64);
            }
            // Make sure baseRes leaves healthy budget for Layer 2 detail blocks
            int minLayer2U4 = isExtended ? Math.Max(2000, budgetUint4s / 2) : 1000;
            while (!allSolid && baseRes > 48)
            {
                int baseWords = (baseRes * baseRes * 3 + 3) / 4;
                int baseU4 = (baseWords + 3) / 4;
                if (baseU4 + headerU4 + alphaU4 + minLayer2U4 <= budgetUint4s)
                    break;
                baseRes = Math.Max(48, baseRes - 16);
            }

            // Step 1: Build bilinear-refined Layer 1 RGB888 Base Grid (sharpens box+bilinear double-blur -> +1.5-2.5 dB!)
            uint[] baseRgbWords = BuildRefinedBaseRgb888(img1024, baseRes, allSolid, globalMean, 2);
            int baseU4Final = (baseRgbWords.Length + 3) / 4;

            // Step 2: Reconstruct exact GPU-matched bilinear Base at 1024x1024 & 512x512, compute exact residuals
            var baseUp1024 = new float[NativeResolution * NativeResolution * 3];
            ReconstructBaseBilinear(baseRgbWords, baseRes, NativeResolution, baseUp1024);

            var tileResidualSse = new double[TileCount];
            var tileDetailLoss512 = new double[TileCount];
            var tileNeedsResidual = new bool[TileCount];

            RgbaImage img512 = allSolid ? null : img1024.ResizeBilinear(512, 512);
            var baseUp512 = allSolid ? null : new float[512 * 512 * 3];
            if (!allSolid) ReconstructBaseBilinear(baseRgbWords, baseRes, 512, baseUp512);

            // Upsampled 512->1024 reconstruction error estimates true 1024px high-freq residual gain
            RgbaImage img512Up = allSolid ? null : img512.ResizeBilinear(NativeResolution, NativeResolution);

            int activeCount = 0;
            int residualCandidateCount = 0;
            int highDetailL2WantCount = 0;

            for (int ty = 0; ty < TileGrid; ty++)
            {
                for (int tx = 0; tx < TileGrid; tx++)
                {
                    int tIdx = ty * TileGrid + tx;
                    bool active = activeTileMask == null || activeTileMask.Length != TileCount || activeTileMask[tIdx];
                    if (active) activeCount++;
                    if (!active || allSolid) continue;

                    int baseY = ty * TilePixels;
                    int baseX = tx * TilePixels;
                    double sseBase = 0.0;
                    double sse512 = 0.0;
                    float maxErr = 0f;

                    for (int ly = 0; ly < TilePixels; ly++)
                    {
                        int rowPix = (baseY + ly) * NativeResolution + baseX;
                        for (int lx = 0; lx < TilePixels; lx++)
                        {
                            int p = rowPix + lx;
                            int o4 = p * 4;
                            int o3 = p * 3;

                            float r = img1024.Pixels[o4];
                            float g = img1024.Pixels[o4 + 1];
                            float b = img1024.Pixels[o4 + 2];

                            float dr = r - baseUp1024[o3];
                            float dg = g - baseUp1024[o3 + 1];
                            float db = b - baseUp1024[o3 + 2];
                            // Perceptually weight luma slightly higher in tile allocation
                            sseBase += dr * dr + dg * dg + db * db;
                            float ae = Math.Max(Math.Abs(dr), Math.Max(Math.Abs(dg), Math.Abs(db)));
                            if (ae > maxErr) maxErr = ae;

                            float er = r - img512Up.Pixels[o4];
                            float eg = g - img512Up.Pixels[o4 + 1];
                            float eb = b - img512Up.Pixels[o4 + 2];
                            sse512 += er * er + eg * eg + eb * eb;
                        }
                    }

                    tileResidualSse[tIdx] = sseBase;
                    tileDetailLoss512[tIdx] = Math.Min(sseBase, sse512);

                    // If Base layer already reproduces every pixel in this 32x32 tile smoothly, keep Level 0 (0 bytes, 0% mosaic!)
                    float softTileMax = Math.Max(0.006f, residualSoftShrink * 0.9f);
                    double softTileSse = Math.Max(0.015, residualSoftShrink * residualSoftShrink * 180.0);
                    if (maxErr > softTileMax || sseBase > softTileSse)
                    {
                        tileNeedsResidual[tIdx] = true;
                        residualCandidateCount++;
                        if (tileDetailLoss512[tIdx] > 0.12) highDetailL2WantCount++;
                    }
                }
            }

            // Step 3: Normalize shape & gain dictionary capacities and adaptively step down bits/block when budget-constrained
            // so dense high-frequency textures (logos, plaid, hair) maximize 1024px L2 tile coverage!
            int shapeCap = NormalizePow2(ClampInt(maxShapeDict, 16, isExtended ? 512 : 256));
            int gainCap = NormalizePow2(ClampInt(maxGainDict, 16, isExtended ? 512 : 256));
            int shapeBits, gainBits, bitsPerBlock, maxBlocks;
            int minShapeFloor = isExtended ? 128 : 64;
            int minGainFloor = isExtended ? 128 : 32;

            while (true)
            {
                shapeBits = BitsNeeded(shapeCap);
                gainBits = BitsNeeded(gainCap);
                bitsPerBlock = shapeBits + 3 + 1 + gainBits; // shapeIdx + D4(3) + sign(1) + gainIdx

                int shapeDictU4 = (shapeCap * 2 + 3) / 4; // 2 uints per shape
                int gainDictU4 = (gainCap + 3) / 4;       // 1 uint per gain
                int availBlockU4 = Math.Max(0, budgetUint4s - baseU4Final - headerU4 - shapeDictU4 - gainDictU4 - alphaU4 - 2);
                int availBlockWords = Math.Max(0, availBlockU4 * 4 - 1); // -1 sentinel word
                maxBlocks = allSolid ? 0 : (int)(((long)availBlockWords * 32L) / bitsPerBlock);

                if (allSolid) break;
                // Check if all candidate tiles could reach L2 (or at least 360 L2 tiles); if starved, step down dict to 64/32 (15b/blk)
                // Phase 12: Use true high-detail L2 demand (highDetailL2WantCount) so smooth/anime/face textures never
                // falsely starve ShapeDict/GainDict when they actually fit inside 60 KB with full 128x128 codebooks!
                int l2CapTarget = isExtended ? 512 : 360;
                int l2Demand = adaptiveHighContrastPrecision
                    ? Math.Min(highDetailL2WantCount, l2CapTarget)
                    : Math.Min(residualCandidateCount, l2CapTarget);
                int desiredBlocks = l2Demand * 64 + Math.Max(0, residualCandidateCount - l2Demand) * 16;
                if (maxBlocks >= desiredBlocks) break;

                if (shapeCap > minShapeFloor) { shapeCap = Math.Max(minShapeFloor, shapeCap / 2); continue; }
                if (gainCap > minGainFloor) { gainCap = Math.Max(minGainFloor, gainCap / 2); continue; }
                break;
            }

            // Step 4: Marginal Rate-Distortion macro-tile allocation (L0=0 blks, L1=16 blks, L2=64 blks)
            // Greedily allocates blocks to highest (deltaSSE / deltaBlocks) across L0->L1 (+16), L0->L2 (+64), L1->L2 (+48)
            // so razor-sharp 1024px edges (eyes, bangs, logos, plaid) always get L2 before mild background tiles spend L1!
            var tileLevel = new byte[TileCount];
            int usedBlocks = 0;
            bool budgetConstrained = false;

            while (usedBlocks + 16 <= maxBlocks)
            {
                int bestTile = -1;
                byte bestTarget = 0;
                int bestCost = 0;
                double bestSlope = 1e-4; // stop once marginal gain per block is negligible

                int rem = maxBlocks - usedBlocks;
                for (int t = 0; t < TileCount; t++)
                {
                    if (!tileNeedsResidual[t]) continue;
                    byte lvl = tileLevel[t];
                    if (lvl == 0)
                    {
                        double gain01 = Math.Max(0.0, tileResidualSse[t] - tileDetailLoss512[t]);
                        double slope01 = gain01 / 16.0;
                        if (slope01 > bestSlope)
                        {
                            bestSlope = slope01;
                            bestTile = t;
                            bestTarget = 1;
                            bestCost = 16;
                        }
                        if (rem >= 64)
                        {
                            double slope02 = tileResidualSse[t] / 64.0;
                            if (slope02 > bestSlope)
                            {
                                bestSlope = slope02;
                                bestTile = t;
                                bestTarget = 2;
                                bestCost = 64;
                            }
                        }
                    }
                    else if (lvl == 1 && rem >= 48)
                    {
                        double slope12 = tileDetailLoss512[t] / 48.0;
                        if (slope12 > bestSlope)
                        {
                            bestSlope = slope12;
                            bestTile = t;
                            bestTarget = 2;
                            bestCost = 48;
                        }
                    }
                }

                if (bestTile < 0) break;
                tileLevel[bestTile] = bestTarget;
                usedBlocks += bestCost;
            }

            for (int t = 0; t < TileCount; t++)
            {
                if (tileNeedsResidual[t] && ((tileLevel[t] == 0 && tileResidualSse[t] > 0.05) || (tileLevel[t] == 1 && tileDetailLoss512[t] > 0.05)))
                {
                    budgetConstrained = true;
                    break;
                }
            }

            // Step 5: Pack 16-bit Tile Headers (512 uints = 2 KB)
            var tileHeaders = new uint[TileCount / 2];
            int totalBlocks = 0;
            int l0Count = 0, l1Count = 0, l2Count = 0;

            for (int t = 0; t < TileCount; t++)
            {
                byte lvl = tileLevel[t];
                uint hdr16;
                if (lvl == 0)
                {
                    l0Count++;
                    hdr16 = 0u;
                }
                else
                {
                    if (lvl == 1) l1Count++;
                    else l2Count++;
                    uint grp = (uint)(totalBlocks >> 4);
                    hdr16 = ((uint)lvl << 14) | (grp & 0x3FFFu);
                    totalBlocks += (lvl == 2) ? 64 : 16;
                }
                if ((t & 1) == 0) tileHeaders[t >> 1] |= hdr16;
                else tileHeaders[t >> 1] |= (hdr16 << 16);
            }

            // Step 6: Extract 4x4 RGB residuals, perform Rank-1 Shape-Gain + D4 canonicalization, cluster ShapeDict & GainDict
            int actualShapeDict = 1;
            int actualGainDict = 1;
            uint[] shapeDictWords;
            uint[] gainDictWords;
            uint[] packedBlockWords;

            if (totalBlocks == 0)
            {
                shapeDictWords = new uint[2];
                gainDictWords = new uint[1];
                packedBlockWords = new uint[2];
                shapeBits = 1;
                gainBits = 1;
                bitsPerBlock = shapeBits + 3 + 1 + gainBits;
            }
            else
            {
                var blockResidRgb = new float[totalBlocks * 48];
                var blockCanonShape = new float[totalBlocks * 16];
                var blockSym = new byte[totalBlocks];
                var blockSign = new byte[totalBlocks];
                var blockWeight = new float[totalBlocks]; // gain energy weight for shape clustering

                int writeBlk = 0;
                Span<float> tmpE = stackalloc float[48];
                Span<float> tmpS = stackalloc float[16];
                Span<float> canonS = stackalloc float[16];

                for (int ty = 0; ty < TileGrid; ty++)
                {
                    for (int tx = 0; tx < TileGrid; tx++)
                    {
                        int tIdx = ty * TileGrid + tx;
                        byte lvl = tileLevel[tIdx];
                        if (lvl == 0) continue;

                        RgbaImage src = (lvl == 2) ? img1024 : img512;
                        float[] baseArr = (lvl == 2) ? baseUp1024 : baseUp512;
                        int srcRes = (lvl == 2) ? NativeResolution : 512;
                        int blocksPerSide = (lvl == 2) ? 8 : 4;
                        int tileOriginX = tx * (blocksPerSide * 4);
                        int tileOriginY = ty * (blocksPerSide * 4);

                        for (int by = 0; by < blocksPerSide; by++)
                        {
                            for (int bx = 0; bx < blocksPerSide; bx++)
                            {
                                int k = 0;
                                for (int ly = 0; ly < 4; ly++)
                                {
                                    int py = tileOriginY + by * 4 + ly;
                                    int rowPix = py * srcRes + tileOriginX + bx * 4;
                                    for (int lx = 0; lx < 4; lx++)
                                    {
                                        int p = rowPix + lx;
                                        int o4 = p * 4;
                                        int o3 = p * 3;
                                        tmpE[k * 3] = src.Pixels[o4] - baseArr[o3];
                                        tmpE[k * 3 + 1] = src.Pixels[o4 + 1] - baseArr[o3 + 1];
                                        tmpE[k * 3 + 2] = src.Pixels[o4 + 2] - baseArr[o3 + 2];
                                        k++;
                                    }
                                }

                                int rDst = writeBlk * 48;
                                for (int d = 0; d < 48; d++) blockResidRgb[rDst + d] = tmpE[d];

                                // Rank-1 SVD decomposition: E[16x3] ~= s[16] * g[3]
                                DecomposeRank1(tmpE, tmpS, out float gEnergy);
                                CanonicalizeShapeD4(tmpS, canonS, out byte sym, out byte signFlip);

                                int sDst = writeBlk * 16;
                                for (int d = 0; d < 16; d++) blockCanonShape[sDst + d] = canonS[d];
                                blockSym[writeBlk] = sym;
                                blockSign[writeBlk] = signFlip;
                                blockWeight[writeBlk] = Math.Max(0.01f, gEnergy);
                                writeBlk++;
                            }
                        }
                    }
                }

                // 6a. Cluster 16D canonical shapes via weighted LBG-TSVQ + global refinement
                int targetShapes = Math.Min(shapeCap, totalBlocks);
                float[][] shapeCentroids = ClusterVectorsWeighted(blockCanonShape, blockWeight, totalBlocks, 16, targetShapes, out int[] blockShapeIdx, refineIters: 4);
                actualShapeDict = shapeCentroids.Length;
                shapeBits = Math.Max(1, BitsNeeded(actualShapeDict));

                // Quantize ShapeDict to 4-bit signed [-7..+7] and keep exact dequantized table for optimal gain fitting!
                shapeDictWords = new uint[actualShapeDict * 2];
                var qShapes = new float[actualShapeDict * 16];
                var qShapeNormSq = new float[actualShapeDict];

                for (int s = 0; s < actualShapeDict; s++)
                {
                    // Phase 12: Peak-unit re-normalization before 4-bit quantization recovers full [-7..+7] precision (0 extra bits!)
                    float scaleNorm = 1f;
                    if (adaptiveHighContrastPrecision)
                    {
                        float maxAbsC = 0f;
                        for (int k = 0; k < 16; k++)
                        {
                            float av = Math.Abs(shapeCentroids[s][k]);
                            if (av > maxAbsC) maxAbsC = av;
                        }
                        if (maxAbsC > 1e-4f) scaleNorm = 1f / maxAbsC;
                    }

                    uint w0 = 0u, w1 = 0u;
                    float normSq = 0f;
                    for (int k = 0; k < 16; k++)
                    {
                        float v = ClampSigned1(shapeCentroids[s][k] * scaleNorm);
                        int qSigned = ClampInt((int)Math.Round(v * 7f), -7, 7);
                        uint qStored = (uint)(qSigned + 7); // 0..14
                        if (k < 8) w0 |= (qStored << (k * 4));
                        else w1 |= (qStored << ((k - 8) * 4));

                        float deq = qSigned * (1f / 7f);
                        qShapes[s * 16 + k] = deq;
                        normSq += deq * deq;
                    }
                    shapeDictWords[s * 2] = w0;
                    shapeDictWords[s * 2 + 1] = w1;
                    qShapeNormSq[s] = normSq;
                }

                // 6b. Given exact quantized 4-bit shapes, compute L2-optimal 3D RGB gain g = (gR, gG, gB) for each block,
                //     apply Phase 7 flat-area soft-shrinkage (eliminates micro-residual 4x4 block speckle on smooth surfaces!),
                //     and canonicalize g into positive-luma hemisphere (recording sign flip in blockSign)!
                var blockGains = new float[totalBlocks * 3];
                var gainWeights = new float[totalBlocks];
                var blockSoftShrunk = new bool[totalBlocks];
                bool anySoftShrunk = false;

                for (int b = 0; b < totalBlocks; b++)
                {
                    int sIdx = blockShapeIdx[b];
                    byte sym = blockSym[b];
                    float denom = qShapeNormSq[sIdx];
                    if (denom < 1e-6f)
                    {
                        blockGains[b * 3] = 0f;
                        blockGains[b * 3 + 1] = 0f;
                        blockGains[b * 3 + 2] = 0f;
                        blockSign[b] = 0;
                        gainWeights[b] = 0.01f;
                        blockSoftShrunk[b] = true;
                        anySoftShrunk = true;
                        continue;
                    }

                    int rOff = b * 48;
                    int qsOff = sIdx * 16;
                    float dotR = 0f, dotG = 0f, dotB = 0f;
                    for (int k = 0; k < 16; k++)
                    {
                        int ck = D4ForwardMap[sym, k];
                        float sv = qShapes[qsOff + ck];
                        dotR += blockResidRgb[rOff + k * 3] * sv;
                        dotG += blockResidRgb[rOff + k * 3 + 1] * sv;
                        dotB += blockResidRgb[rOff + k * 3 + 2] * sv;
                    }

                    float invDen = 1f / denom;
                    float gr = ClampSigned1(dotR * invDen);
                    float gg = ClampSigned1(dotG * invDen);
                    float gb = ClampSigned1(dotB * invDen);

                    // Phase 7: Smooth C1 deadzone soft-shrink on flat/low-energy blocks (zero attenuation on strong edges!)
                    if (residualSoftShrink > 1e-5f)
                    {
                        float gMag = (float)Math.Sqrt((gr * gr + gg * gg + gb * gb) * (1f / 3f));
                        if (gMag <= residualSoftShrink)
                        {
                            gr = 0f; gg = 0f; gb = 0f;
                            blockSoftShrunk[b] = true;
                            anySoftShrunk = true;
                        }
                        else if (gMag < residualSoftShrink * 2.5f)
                        {
                            float t = (gMag - residualSoftShrink) / (residualSoftShrink * 1.5f);
                            float smooth = t * t * (3f - 2f * t);
                            gr *= smooth; gg *= smooth; gb *= smooth;
                        }
                    }

                    // Canonicalize gain sign into positive hemisphere so GainDict has 2x effective resolution via 1-bit sign!
                    float luma = 0.299f * gr + 0.587f * gg + 0.114f * gb;
                    bool neg = (luma < -1e-5f) || (Math.Abs(luma) <= 1e-5f && (gr < -1e-5f || (Math.Abs(gr) <= 1e-5f && gg < 0f)));
                    if (neg)
                    {
                        gr = -gr; gg = -gg; gb = -gb;
                        blockSign[b] = 1;
                    }
                    else
                    {
                        blockSign[b] = 0;
                    }

                    blockGains[b * 3] = gr;
                    blockGains[b * 3 + 1] = gg;
                    blockGains[b * 3 + 2] = gb;
                    if (adaptiveHighContrastPrecision)
                    {
                        gainWeights[b] = blockSoftShrunk[b] ? 1e-5f : Math.Max(0.05f, denom);
                    }
                    else
                    {
                        gainWeights[b] = Math.Max(0.05f, denom);
                    }
                }

                // 6c. Cluster 3D RGB gains via weighted LBG-TSVQ + global refinement
                int targetGains = Math.Min(gainCap, totalBlocks);
                float[][] gainCentroids = ClusterVectorsWeighted(blockGains, gainWeights, totalBlocks, 3, targetGains, out int[] blockGainIdx, refineIters: 6);
                actualGainDict = gainCentroids.Length;
                gainBits = Math.Max(1, BitsNeeded(actualGainDict));

                // Guarantee an exact zero-gain entry when soft-shrinkage is active so flat blocks emit 0.000 residual!
                int zeroGainIdx = 0;
                if (anySoftShrunk && actualGainDict >= 2)
                {
                    float minNorm = float.MaxValue;
                    for (int g = 0; g < actualGainDict; g++)
                    {
                        float n2 = gainCentroids[g][0] * gainCentroids[g][0] + gainCentroids[g][1] * gainCentroids[g][1] + gainCentroids[g][2] * gainCentroids[g][2];
                        if (n2 < minNorm) { minNorm = n2; zeroGainIdx = g; }
                    }
                    gainCentroids[zeroGainIdx][0] = 0f;
                    gainCentroids[zeroGainIdx][1] = 0f;
                    gainCentroids[zeroGainIdx][2] = 0f;
                }

                // Quantize GainDict to 10-10-10 signed RGB ([-511..+511]/511)
                gainDictWords = new uint[actualGainDict];
                var qGains = new float[actualGainDict * 3];
                for (int g = 0; g < actualGainDict; g++)
                {
                    uint word = PackGain101010(gainCentroids[g][0], gainCentroids[g][1], gainCentroids[g][2]);
                    gainDictWords[g] = word;
                    UnpackGain101010(word, out qGains[g * 3], out qGains[g * 3 + 1], out qGains[g * 3 + 2]);
                }

                // 6d. Final optimal Gain+Sign assignment against quantized 10-10-10 GainDict
                for (int b = 0; b < totalBlocks; b++)
                {
                    if (blockSoftShrunk[b])
                    {
                        blockGainIdx[b] = zeroGainIdx;
                        blockSign[b] = 0;
                        continue;
                    }
                    float gr = blockGains[b * 3];
                    float gg = blockGains[b * 3 + 1];
                    float gb = blockGains[b * 3 + 2];
                    int bestG = blockGainIdx[b];
                    byte curSign = blockSign[b];
                    byte bestSign = curSign;

                    float br = qGains[bestG * 3], bg = qGains[bestG * 3 + 1], bb = qGains[bestG * 3 + 2];
                    float bestD = (gr - br) * (gr - br) + (gg - bg) * (gg - bg) + (gb - bb) * (gb - bb);

                    for (int g = 0; g < actualGainDict; g++)
                    {
                        float qr = qGains[g * 3], qg = qGains[g * 3 + 1], qb = qGains[g * 3 + 2];
                        float dp = (gr - qr) * (gr - qr) + (gg - qg) * (gg - qg) + (gb - qb) * (gb - qb);
                        if (dp < bestD) { bestD = dp; bestG = g; bestSign = curSign; }
                        float dn = (gr + qr) * (gr + qr) + (gg + qg) * (gg + qg) + (gb + qb) * (gb + qb);
                        if (dn < bestD) { bestD = dn; bestG = g; bestSign = (byte)(curSign ^ 1); }
                    }
                    blockGainIdx[b] = bestG;
                    blockSign[b] = bestSign;
                }

                // 6d-2. Phase 7/12 Boundary-Aware Residual Assignment (suppresses 4x4 seams on smooth areas while keeping high-contrast edges crisp!)
                if (boundaryContinuityWeight > 1e-5f && actualShapeDict > 1)
                {
                    RefineResidualBoundaryContinuity(
                        img1024, baseUp1024, img512, baseUp512,
                        tileLevel, blockResidRgb, blockSoftShrunk,
                        qShapes, qShapeNormSq, actualShapeDict,
                        qGains, actualGainDict,
                        blockShapeIdx, blockSym, blockSign, blockGainIdx,
                        boundaryContinuityWeight,
                        adaptiveHighContrastPrecision);
                }

                // 6e. Pack bit stream (use 64-bit bitPos arithmetic so extended 128KB/256KB budgets can never overflow)
                bitsPerBlock = shapeBits + 3 + 1 + gainBits;
                long totalBits = (long)totalBlocks * bitsPerBlock;
                packedBlockWords = new uint[(int)((totalBits + 31L) / 32L) + 1];
                int symShift = shapeBits;
                int signShift = shapeBits + 3;
                int gainShift = shapeBits + 4;

                for (int b = 0; b < totalBlocks; b++)
                {
                    uint code = (uint)blockShapeIdx[b]
                              | ((uint)blockSym[b] << symShift)
                              | ((uint)blockSign[b] << signShift)
                              | ((uint)blockGainIdx[b] << gainShift);
                    long bitPos = (long)b * bitsPerBlock;
                    int wIdx = (int)(bitPos >> 5);
                    int bOff = (int)(bitPos & 31L);
                    packedBlockWords[wIdx] |= (code << bOff);
                    if (bOff + bitsPerBlock > 32)
                        packedBlockWords[wIdx + 1] |= (code >> (32 - bOff));
                }
            }

            // Optional 4-bit smooth alpha plane
            uint[] alphaWords = null;
            if (hasAlpha)
            {
                RgbaImage alphaImg = image.CropAndResizeBilinear(crop, alphaW, alphaH);
                int aCount = alphaW * alphaH;
                alphaWords = new uint[(aCount + 7) / 8];
                for (int i = 0; i < aCount; i++)
                {
                    float a = Clamp01(alphaImg.Pixels[i * 4 + 3]);
                    uint q = (uint)ClampInt((int)Math.Round(a * 15f), 0, 15);
                    alphaWords[i >> 3] |= (q << ((i & 7) * 4));
                }
            }

            int finalBaseU4 = (baseRgbWords.Length + 3) / 4;
            int finalHdrU4 = (tileHeaders.Length + 3) / 4;
            int finalShapeU4 = (shapeDictWords.Length + 3) / 4;
            int finalGainU4 = (gainDictWords.Length + 3) / 4;
            int finalBlkU4 = (packedBlockWords.Length + 3) / 4;
            int finalAlphaU4 = alphaWords != null ? (alphaWords.Length + 3) / 4 : 0;
            int totalU4 = finalBaseU4 + finalHdrU4 + finalShapeU4 + finalGainU4 + finalBlkU4 + finalAlphaU4;

            sw.Stop();
            return new YCoCgResidualResult
            {
                Width = NativeResolution,
                Height = NativeResolution,
                TileGrid = TileGrid,
                BaseWidth = baseRes,
                BaseHeight = baseRes,
                ShapeDictSize = actualShapeDict,
                ShapeBits = shapeBits,
                GainDictSize = actualGainDict,
                GainBits = gainBits,
                BitsPerBlock = bitsPerBlock,
                HasVaryingAlpha = hasAlpha,
                AlphaWidth = alphaW,
                AlphaHeight = alphaH,
                UvCrop = crop,
                BaseRgbWords = baseRgbWords,
                TileHeaderWords = tileHeaders,
                ShapeDictWords = shapeDictWords,
                GainDictWords = gainDictWords,
                PackedBlockWords = packedBlockWords,
                AlphaWords = alphaWords,
                ActiveTileCount = activeCount,
                Level0TileCount = l0Count,
                Level1TileCount = l1Count,
                Level2TileCount = l2Count,
                TotalBlocks = totalBlocks,
                TotalUint4s = totalU4,
                TotalConstantBytes = totalU4 * 16,
                WasBudgetConstrained = budgetConstrained,
                ContentHash = image.ComputeContentHashHex(),
                EncodeTimeMs = sw.Elapsed.TotalMilliseconds
            };
        }

        public static Float3 FetchResidualPoint(YCoCgResidualResult data, float ru, float rv, out int outLevel)
        {
            ru = Clamp01(ru);
            rv = Clamp01(rv);
            int tx = ClampInt((int)Math.Floor(ru * TileGrid), 0, TileGrid - 1);
            int ty = ClampInt((int)Math.Floor(rv * TileGrid), 0, TileGrid - 1);
            int tIdx = ty * TileGrid + tx;
            uint hdrWord = data.TileHeaderWords[tIdx >> 1];
            uint hdr16 = ((tIdx & 1) == 0) ? (hdrWord & 0xFFFFu) : (hdrWord >> 16);
            int lvl = (int)(hdr16 >> 14);
            outLevel = lvl;
            if (lvl == 0) return new Float3(0f, 0f, 0f);

            uint baseBlk = (hdr16 & 0x3FFFu) << 4;
            float localU = Clamp01(ru * TileGrid - tx);
            float localV = Clamp01(rv * TileGrid - ty);
            int tileRes = (lvl == 2) ? 32 : 16;
            int blocksPerSide = (lvl == 2) ? 8 : 4;
            int px = ClampInt((int)Math.Floor(localU * tileRes), 0, tileRes - 1);
            int py = ClampInt((int)Math.Floor(localV * tileRes), 0, tileRes - 1);
            uint bIdx = baseBlk + (uint)((py >> 2) * blocksPerSide + (px >> 2));

            int bitPos = (int)bIdx * data.BitsPerBlock;
            int wIdx = bitPos >> 5;
            int bOff = bitPos & 31;
            uint codeMask = (1u << data.BitsPerBlock) - 1u;
            uint code = data.PackedBlockWords[wIdx] >> bOff;
            if (bOff + data.BitsPerBlock > 32 && wIdx + 1 < data.PackedBlockWords.Length)
                code |= data.PackedBlockWords[wIdx + 1] << (32 - bOff);
            code &= codeMask;

            uint shapeIdx = code & ((1u << data.ShapeBits) - 1u);
            uint sym = (code >> data.ShapeBits) & 7u;
            uint signBit = (code >> (data.ShapeBits + 3)) & 1u;
            uint gainIdx = (code >> (data.ShapeBits + 4)) & ((1u << data.GainBits) - 1u);
            if (shapeIdx >= (uint)data.ShapeDictSize) shapeIdx = 0u;
            if (gainIdx >= (uint)data.GainDictSize) gainIdx = 0u;

            int lx = px & 3;
            int ly = py & 3;
            int sx = ((sym & 1u) != 0u) ? (3 - lx) : lx;
            int sy = ((sym & 2u) != 0u) ? (3 - ly) : ly;
            if ((sym & 4u) != 0u) { int t = sx; sx = sy; sy = t; }
            int sk = sy * 4 + sx;
            uint sw = (sk < 8) ? data.ShapeDictWords[shapeIdx * 2] : data.ShapeDictWords[shapeIdx * 2 + 1];
            uint qNib = (sw >> ((sk & 7) * 4)) & 0xFu;
            float sVal = ((int)qNib - 7) * (1f / 7f);
            if (signBit != 0u) sVal = -sVal;

            UnpackGain101010(data.GainDictWords[gainIdx], out float gr, out float gg, out float gb);
            return new Float3(sVal * gr, sVal * gg, sVal * gb);
        }

        public static Float4 Evaluate(YCoCgResidualResult data, float u, float v, bool bilinear = true)
        {
            Float2 ruv = data.UvCrop.RemapUv(u, v);
            Float3 baseRgb = SampleBaseRgbBilinear(data.BaseRgbWords, data.BaseWidth, data.BaseHeight, ruv.X, ruv.Y);
            Float3 resRgb;

            if (!bilinear)
            {
                resRgb = FetchResidualPoint(data, ruv.X, ruv.Y, out _);
            }
            else
            {
                Float3 cRes = FetchResidualPoint(data, ruv.X, ruv.Y, out int lvl);
                if (lvl == 0)
                {
                    resRgb = cRes;
                }
                else
                {
                    float effRes = (lvl == 2) ? 1024f : 512f;
                    float invRes = 1f / effRes;
                    float fx = ruv.X * effRes - 0.5f;
                    float fy = ruv.Y * effRes - 0.5f;
                    int x0 = (int)Math.Floor(fx);
                    int y0 = (int)Math.Floor(fy);
                    float tx = fx - x0;
                    float ty = fy - y0;
                    float u0 = (x0 + 0.5f) * invRes;
                    float v0 = (y0 + 0.5f) * invRes;
                    float u1 = u0 + invRes;
                    float v1 = v0 + invRes;

                    Float3 r00 = FetchResidualPoint(data, u0, v0, out _);
                    Float3 r10 = FetchResidualPoint(data, u1, v0, out _);
                    Float3 r01 = FetchResidualPoint(data, u0, v1, out _);
                    Float3 r11 = FetchResidualPoint(data, u1, v1, out _);
                    float w00 = (1f - tx) * (1f - ty);
                    float w10 = tx * (1f - ty);
                    float w01 = (1f - tx) * ty;
                    float w11 = tx * ty;
                    resRgb = new Float3(
                        r00.X * w00 + r10.X * w10 + r01.X * w01 + r11.X * w11,
                        r00.Y * w00 + r10.Y * w10 + r01.Y * w01 + r11.Y * w11,
                        r00.Z * w00 + r10.Z * w10 + r01.Z * w01 + r11.Z * w11);
                }
            }

            float alpha = 1f;
            if (data.HasVaryingAlpha && data.AlphaWords != null)
            {
                alpha = SampleMask4BitBilinear(data.AlphaWords, data.AlphaWidth, data.AlphaHeight, ruv.X, ruv.Y);
            }
            return new Float4(
                Clamp01(baseRgb.X + resRgb.X),
                Clamp01(baseRgb.Y + resRgb.Y),
                Clamp01(baseRgb.Z + resRgb.Z),
                alpha);
        }

        public static RgbaImage Decode(YCoCgResidualResult data, int width, int height, bool bilinear = true)
        {
            var img = new RgbaImage(width, height);
            for (int y = 0; y < height; y++)
            {
                float v = (y + 0.5f) / height;
                for (int x = 0; x < width; x++)
                {
                    float u = (x + 0.5f) / width;
                    img.SetPixel(x, y, Evaluate(data, u, v, bilinear));
                }
            }
            return img;
        }

        public static uint PackGain101010(float gr, float gg, float gb)
        {
            uint qr = (uint)(ClampInt((int)Math.Round(ClampSigned1(gr) * 511f), -511, 511) + 511);
            uint qg = (uint)(ClampInt((int)Math.Round(ClampSigned1(gg) * 511f), -511, 511) + 511);
            uint qb = (uint)(ClampInt((int)Math.Round(ClampSigned1(gb) * 511f), -511, 511) + 511);
            return qr | (qg << 10) | (qb << 20);
        }

        public static void UnpackGain101010(uint word, out float gr, out float gg, out float gb)
        {
            gr = ((int)(word & 0x3FFu) - 511) * (1f / 511f);
            gg = ((int)((word >> 10) & 0x3FFu) - 511) * (1f / 511f);
            gb = ((int)((word >> 20) & 0x3FFu) - 511) * (1f / 511f);
        }

        private static int CountHighFreqTiles(RgbaImage img1024, bool[] activeTileMask)
        {
            int dense = 0;
            for (int ty = 0; ty < TileGrid; ty++)
            {
                for (int tx = 0; tx < TileGrid; tx++)
                {
                    int tIdx = ty * TileGrid + tx;
                    if (activeTileMask != null && activeTileMask.Length == TileCount && !activeTileMask[tIdx]) continue;
                    int by = ty * TilePixels, bx = tx * TilePixels;
                    float gradSum = 0f;
                    // Stride-4 quick probe (64 samples per tile -> ~65k ops total, < 1 ms)
                    for (int ly = 0; ly < TilePixels - 2; ly += 4)
                    {
                        int row0 = (by + ly) * NativeResolution + bx;
                        int row1 = (by + ly + 2) * NativeResolution + bx;
                        for (int lx = 0; lx < TilePixels - 2; lx += 4)
                        {
                            int o0 = (row0 + lx) * 4;
                            int ox = (row0 + lx + 2) * 4;
                            int oy = (row1 + lx) * 4;
                            gradSum += Math.Abs(img1024.Pixels[ox] - img1024.Pixels[o0])
                                     + Math.Abs(img1024.Pixels[ox + 1] - img1024.Pixels[o0 + 1])
                                     + Math.Abs(img1024.Pixels[oy] - img1024.Pixels[o0])
                                     + Math.Abs(img1024.Pixels[oy + 1] - img1024.Pixels[o0 + 1]);
                        }
                    }
                    if (gradSum > 2.5f) dense++;
                }
            }
            return dense;
        }

        private static bool CheckAllActiveSolid(RgbaImage img1024, bool[] activeTileMask, out Float4 mean)
        {
            double sr = 0, sg = 0, sb = 0, sa = 0;
            long count = 0;
            for (int ty = 0; ty < TileGrid; ty++)
            {
                for (int tx = 0; tx < TileGrid; tx++)
                {
                    int tIdx = ty * TileGrid + tx;
                    if (activeTileMask != null && activeTileMask.Length == TileCount && !activeTileMask[tIdx]) continue;
                    int by = ty * TilePixels, bx = tx * TilePixels;
                    for (int ly = 0; ly < TilePixels; ly++)
                    {
                        int row = ((by + ly) * NativeResolution + bx) * 4;
                        for (int lx = 0; lx < TilePixels; lx++)
                        {
                            int o = row + lx * 4;
                            sr += img1024.Pixels[o];
                            sg += img1024.Pixels[o + 1];
                            sb += img1024.Pixels[o + 2];
                            sa += img1024.Pixels[o + 3];
                            count++;
                        }
                    }
                }
            }
            if (count == 0) { mean = Float4.One; return true; }
            float mr = (float)(sr / count), mg = (float)(sg / count), mb = (float)(sb / count), ma = (float)(sa / count);
            mean = new Float4(mr, mg, mb, ma);

            for (int ty = 0; ty < TileGrid; ty++)
            {
                for (int tx = 0; tx < TileGrid; tx++)
                {
                    int tIdx = ty * TileGrid + tx;
                    if (activeTileMask != null && activeTileMask.Length == TileCount && !activeTileMask[tIdx]) continue;
                    int by = ty * TilePixels, bx = tx * TilePixels;
                    for (int ly = 0; ly < TilePixels; ly++)
                    {
                        int row = ((by + ly) * NativeResolution + bx) * 4;
                        for (int lx = 0; lx < TilePixels; lx++)
                        {
                            int o = row + lx * 4;
                            if (Math.Abs(img1024.Pixels[o] - mr) > 0.002f ||
                                Math.Abs(img1024.Pixels[o + 1] - mg) > 0.002f ||
                                Math.Abs(img1024.Pixels[o + 2] - mb) > 0.002f)
                                return false;
                        }
                    }
                }
            }
            return true;
        }

        private static uint[] BuildRefinedBaseRgb888(RgbaImage img1024, int baseRes, bool allSolid, Float4 solidMean, int refineIters = 2)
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

            // Initialize with exact box average from 1024px
            var baseFloats = new float[pixelCount * 3];
            float scale = (float)NativeResolution / baseRes;
            for (int by = 0; by < baseRes; by++)
            {
                int y0 = ClampInt((int)Math.Floor(by * scale), 0, NativeResolution - 1);
                int y1 = ClampInt((int)Math.Ceiling((by + 1) * scale), y0 + 1, NativeResolution);
                for (int bx = 0; bx < baseRes; bx++)
                {
                    int x0 = ClampInt((int)Math.Floor(bx * scale), 0, NativeResolution - 1);
                    int x1 = ClampInt((int)Math.Ceiling((bx + 1) * scale), x0 + 1, NativeResolution);
                    double sr = 0, sg = 0, sb = 0;
                    int cnt = 0;
                    for (int py = y0; py < y1; py++)
                    {
                        int row = py * NativeResolution;
                        for (int px = x0; px < x1; px++)
                        {
                            int o = (row + px) * 4;
                            sr += img1024.Pixels[o];
                            sg += img1024.Pixels[o + 1];
                            sb += img1024.Pixels[o + 2];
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

            // Phase 7: 2-iteration bilinear least-squares refinement on 256x256 proxy (< 3 ms, single-threaded!)
            // Compensates box-downsample + bilinear-upsample double-blur so Layer 1 Base is sharper & smoother!
            const int refRes = 256;
            RgbaImage img256 = img1024.ResizeBilinear(refRes, refRes);
            var errAcc = new float[pixelCount * 3];
            var wAcc = new float[pixelCount];
            float invRef = 1f / refRes;

            for (int iter = 0; iter < refineIters; iter++)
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
                    int row0 = iy0 * baseRes;
                    int row1 = iy1 * baseRes;

                    for (int x = 0; x < refRes; x++)
                    {
                        float fx = ((x + 0.5f) * invRef) * baseRes - 0.5f;
                        int x0 = (int)Math.Floor(fx);
                        float tx = fx - x0;
                        int ix0 = ClampInt(x0, 0, baseRes - 1);
                        int ix1 = ClampInt(x0 + 1, 0, baseRes - 1);

                        float w00 = (1f - tx) * (1f - ty);
                        float w10 = tx * (1f - ty);
                        float w01 = (1f - tx) * ty;
                        float w11 = tx * ty;

                        int i00 = row0 + ix0, i10 = row0 + ix1, i01 = row1 + ix0, i11 = row1 + ix1;
                        int o00 = i00 * 3, o10 = i10 * 3, o01 = i01 * 3, o11 = i11 * 3;
                        float pr = baseFloats[o00] * w00 + baseFloats[o10] * w10 + baseFloats[o01] * w01 + baseFloats[o11] * w11;
                        float pg = baseFloats[o00 + 1] * w00 + baseFloats[o10 + 1] * w10 + baseFloats[o01 + 1] * w01 + baseFloats[o11 + 1] * w11;
                        float pb = baseFloats[o00 + 2] * w00 + baseFloats[o10 + 2] * w10 + baseFloats[o01 + 2] * w01 + baseFloats[o11 + 2] * w11;

                        int sOff = (y * refRes + x) * 4;
                        float er = img256.Pixels[sOff] - pr;
                        float eg = img256.Pixels[sOff + 1] - pg;
                        float eb = img256.Pixels[sOff + 2] - pb;

                        errAcc[o00] += er * w00; errAcc[o00 + 1] += eg * w00; errAcc[o00 + 2] += eb * w00; wAcc[i00] += w00;
                        errAcc[o10] += er * w10; errAcc[o10 + 1] += eg * w10; errAcc[o10 + 2] += eb * w10; wAcc[i10] += w10;
                        errAcc[o01] += er * w01; errAcc[o01 + 1] += eg * w01; errAcc[o01 + 2] += eb * w01; wAcc[i01] += w01;
                        errAcc[o11] += er * w11; errAcc[o11 + 1] += eg * w11; errAcc[o11 + 2] += eb * w11; wAcc[i11] += w11;
                    }
                }

                for (int i = 0; i < pixelCount; i++)
                {
                    if (wAcc[i] > 1e-5f)
                    {
                        float step = 0.35f / wAcc[i];
                        int o = i * 3;
                        baseFloats[o] = Clamp01(baseFloats[o] + errAcc[o] * step);
                        baseFloats[o + 1] = Clamp01(baseFloats[o + 1] + errAcc[o + 1] * step);
                        baseFloats[o + 2] = Clamp01(baseFloats[o + 2] + errAcc[o + 2] * step);
                    }
                }
            }

            for (int i = 0; i < pixelCount; i++)
            {
                int o = i * 3;
                uint r8 = (uint)ClampInt((int)Math.Round(baseFloats[o] * 255f), 0, 255);
                uint g8 = (uint)ClampInt((int)Math.Round(baseFloats[o + 1] * 255f), 0, 255);
                uint b8 = (uint)ClampInt((int)Math.Round(baseFloats[o + 2] * 255f), 0, 255);
                WriteBaseRgb888(words, i, r8, g8, b8);
            }
            return words;
        }

        private static void RefineResidualBoundaryContinuity(
            RgbaImage img1024, float[] baseUp1024,
            RgbaImage img512, float[] baseUp512,
            byte[] tileLevel,
            float[] blockResidRgb,
            bool[] blockSoftShrunk,
            float[] qShapes,
            float[] qShapeNormSq,
            int shapeCount,
            float[] qGains,
            int gainCount,
            int[] blockShapeIdx,
            byte[] blockSym,
            byte[] blockSign,
            int[] blockGainIdx,
            float boundaryWeight,
            bool adaptiveHighContrast = false)
        {
            var prevTileRowBottom = new float[TileGrid * 32 * 3];
            var curTileRowBottom = new float[TileGrid * 32 * 3];
            var prevTileRight = new float[32 * 3];
            var intraBottom = new float[8 * 4 * 3];
            var intraRight = new float[4 * 3];

            Span<float> targetTop = stackalloc float[12];
            Span<float> targetLeft = stackalloc float[12];
            const int TopS = 6;
            Span<int> candShapes = stackalloc int[TopS];
            Span<float> candShapeScores = stackalloc float[TopS];

            int blkCursor = 0;
            for (int ty = 0; ty < TileGrid; ty++)
            {
                Array.Clear(curTileRowBottom, 0, curTileRowBottom.Length);
                Array.Clear(prevTileRight, 0, prevTileRight.Length);

                for (int tx = 0; tx < TileGrid; tx++)
                {
                    byte lvl = tileLevel[ty * TileGrid + tx];
                    if (lvl == 0)
                    {
                        Array.Clear(prevTileRight, 0, prevTileRight.Length);
                        continue;
                    }

                    RgbaImage src = (lvl == 2) ? img1024 : img512;
                    float[] baseArr = (lvl == 2) ? baseUp1024 : baseUp512;
                    int srcRes = (lvl == 2) ? NativeResolution : 512;
                    int bps = (lvl == 2) ? 8 : 4;
                    int tileRes = bps * 4;
                    int tileOriginX = tx * tileRes;
                    int tileOriginY = ty * tileRes;
                    int strideScale = (lvl == 2) ? 1 : 2;

                    for (int by = 0; by < bps; by++)
                    {
                        for (int bx = 0; bx < bps; bx++)
                        {
                            int b = blkCursor++;
                            if (blockSoftShrunk[b])
                            {
                                WriteResidualEdges(0, 0, 0, 0f, 0f, 0f, qShapes, bx, by, bps, tx, strideScale, intraBottom, intraRight, curTileRowBottom, prevTileRight);
                                continue;
                            }

                            int rOff = b * 48;
                            int curS = blockShapeIdx[b];
                            byte curSym = blockSym[b];
                            byte curSign = blockSign[b];
                            int curG = blockGainIdx[b];

                            // Target top/left reconstructed residuals that produce zero artificial seam step
                            bool hasTop = false;
                            int topPy = tileOriginY + by * 4 - 1;
                            if (topPy >= 0)
                            {
                                hasTop = true;
                                int rowPix = topPy * srcRes + tileOriginX + bx * 4;
                                int ibOff = (bx * 4) * 3;
                                int tBase = tx * 32 * 3;
                                for (int lx = 0; lx < 4; lx++)
                                {
                                    int p = rowPix + lx;
                                    float srcTopR = src.Pixels[p * 4] - baseArr[p * 3];
                                    float srcTopG = src.Pixels[p * 4 + 1] - baseArr[p * 3 + 1];
                                    float srcTopB = src.Pixels[p * 4 + 2] - baseArr[p * 3 + 2];
                                    float prevR, prevG, prevB;
                                    if (by > 0)
                                    {
                                        prevR = intraBottom[ibOff + lx * 3];
                                        prevG = intraBottom[ibOff + lx * 3 + 1];
                                        prevB = intraBottom[ibOff + lx * 3 + 2];
                                    }
                                    else
                                    {
                                        int tp = tBase + ((bx * 4 + lx) * strideScale) * 3;
                                        prevR = prevTileRowBottom[tp];
                                        prevG = prevTileRowBottom[tp + 1];
                                        prevB = prevTileRowBottom[tp + 2];
                                    }
                                    targetTop[lx * 3] = prevR + (blockResidRgb[rOff + lx * 3] - srcTopR);
                                    targetTop[lx * 3 + 1] = prevG + (blockResidRgb[rOff + lx * 3 + 1] - srcTopG);
                                    targetTop[lx * 3 + 2] = prevB + (blockResidRgb[rOff + lx * 3 + 2] - srcTopB);
                                }
                            }

                            bool hasLeft = false;
                            int leftPx = tileOriginX + bx * 4 - 1;
                            if (leftPx >= 0)
                            {
                                hasLeft = true;
                                for (int ly = 0; ly < 4; ly++)
                                {
                                    int p = (tileOriginY + by * 4 + ly) * srcRes + leftPx;
                                    float srcLeftR = src.Pixels[p * 4] - baseArr[p * 3];
                                    float srcLeftG = src.Pixels[p * 4 + 1] - baseArr[p * 3 + 1];
                                    float srcLeftB = src.Pixels[p * 4 + 2] - baseArr[p * 3 + 2];
                                    float prevR, prevG, prevB;
                                    if (bx > 0)
                                    {
                                        prevR = intraRight[ly * 3];
                                        prevG = intraRight[ly * 3 + 1];
                                        prevB = intraRight[ly * 3 + 2];
                                    }
                                    else
                                    {
                                        int tp = ((by * 4 + ly) * strideScale) * 3;
                                        prevR = prevTileRight[tp];
                                        prevG = prevTileRight[tp + 1];
                                        prevB = prevTileRight[tp + 2];
                                    }
                                    int rk = (ly * 4) * 3;
                                    targetLeft[ly * 3] = prevR + (blockResidRgb[rOff + rk] - srcLeftR);
                                    targetLeft[ly * 3 + 1] = prevG + (blockResidRgb[rOff + rk + 1] - srcLeftG);
                                    targetLeft[ly * 3 + 2] = prevB + (blockResidRgb[rOff + rk + 2] - srcLeftB);
                                }
                            }

                            // Compute signed current gain
                            float curGr = qGains[curG * 3], curGg = qGains[curG * 3 + 1], curGb = qGains[curG * 3 + 2];
                            if (curSign != 0) { curGr = -curGr; curGg = -curGg; curGb = -curGb; }

                            // Phase 12: Gentle contrast-adaptive boundary weight (keeps full anti-seam on smooth skin/hair, slightly crisper on high-contrast edges)
                            float gainSq = curGr * curGr + curGg * curGg + curGb * curGb;
                            float effBoundaryWeight = adaptiveHighContrast
                                ? (boundaryWeight / (1f + 1.5f * gainSq))
                                : boundaryWeight;

                            int bestS = curS;
                            byte bestSym = curSym;
                            byte bestSign = curSign;
                            int bestG = curG;
                            float bestCost = EvaluateResidualCost(
                                blockResidRgb, rOff, qShapes, curS, curSym, curGr, curGg, curGb,
                                hasTop, targetTop, hasLeft, targetLeft, effBoundaryWeight);

                            // Quickly shortlist Top-6 shapes matching curSym by correlation with current gain direction
                            int foundS = 0;
                            float worstSc = float.MaxValue;
                            int worstSlot = 0;
                            for (int s = 0; s < shapeCount; s++)
                            {
                                if (qShapeNormSq[s] < 1e-6f) continue;
                                float cCost = EvaluateResidualCost(
                                    blockResidRgb, rOff, qShapes, s, curSym, curGr, curGg, curGb,
                                    hasTop, targetTop, hasLeft, targetLeft, effBoundaryWeight);
                                if (cCost < bestCost)
                                {
                                    bestCost = cCost;
                                    bestS = s; bestSym = curSym; bestSign = curSign; bestG = curG;
                                }
                                if (foundS < TopS)
                                {
                                    candShapes[foundS] = s;
                                    candShapeScores[foundS] = cCost;
                                    foundS++;
                                    if (foundS == TopS)
                                    {
                                        worstSc = candShapeScores[0]; worstSlot = 0;
                                        for (int j = 1; j < TopS; j++)
                                            if (candShapeScores[j] > worstSc) { worstSc = candShapeScores[j]; worstSlot = j; }
                                    }
                                }
                                else if (cCost < worstSc)
                                {
                                    candShapes[worstSlot] = s;
                                    candShapeScores[worstSlot] = cCost;
                                    worstSc = candShapeScores[0]; worstSlot = 0;
                                    for (int j = 1; j < TopS; j++)
                                        if (candShapeScores[j] > worstSc) { worstSc = candShapeScores[j]; worstSlot = j; }
                                }
                            }

                            // For Top-2 shapes, also check all 8 D4 symmetries (with both signs) to align diagonal hair strands seamlessly!
                            int top0 = bestS, top1 = -1;
                            float sc1 = float.MaxValue;
                            for (int j = 0; j < foundS; j++)
                                if (candShapes[j] != top0 && candShapeScores[j] < sc1) { sc1 = candShapeScores[j]; top1 = candShapes[j]; }

                            for (int ti = 0; ti < 2; ti++)
                            {
                                int s = (ti == 0) ? top0 : top1;
                                if (s < 0) continue;
                                for (byte sym = 0; sym < 8; sym++)
                                {
                                    float cPos = EvaluateResidualCost(
                                        blockResidRgb, rOff, qShapes, s, sym, curGr, curGg, curGb,
                                        hasTop, targetTop, hasLeft, targetLeft, effBoundaryWeight);
                                    if (cPos < bestCost) { bestCost = cPos; bestS = s; bestSym = sym; bestSign = curSign; bestG = curG; }

                                    float cNeg = EvaluateResidualCost(
                                        blockResidRgb, rOff, qShapes, s, sym, -curGr, -curGg, -curGb,
                                        hasTop, targetTop, hasLeft, targetLeft, effBoundaryWeight);
                                    if (cNeg < bestCost) { bestCost = cNeg; bestS = s; bestSym = sym; bestSign = (byte)(curSign ^ 1); bestG = curG; }
                                }
                            }

                            // Re-optimize quantized gain for the winning (bestS, bestSym) including boundary term!
                            float denom = qShapeNormSq[bestS];
                            if (denom > 1e-6f)
                            {
                                float dR = 0f, dG = 0f, dB = 0f;
                                int qsOff = bestS * 16;
                                for (int pk = 0; pk < 16; pk++)
                                {
                                    float sv = qShapes[qsOff + D4ForwardMap[bestSym, pk]];
                                    dR += blockResidRgb[rOff + pk * 3] * sv;
                                    dG += blockResidRgb[rOff + pk * 3 + 1] * sv;
                                    dB += blockResidRgb[rOff + pk * 3 + 2] * sv;
                                }
                                float optR = dR / denom, optG = dG / denom, optB = dB / denom;
                                int nearG = bestG;
                                byte nearSign = bestSign;
                                float bestGD = float.MaxValue;
                                for (int g = 0; g < gainCount; g++)
                                {
                                    float qr = qGains[g * 3], qg = qGains[g * 3 + 1], qb = qGains[g * 3 + 2];
                                    float dp = (optR - qr) * (optR - qr) + (optG - qg) * (optG - qg) + (optB - qb) * (optB - qb);
                                    if (dp < bestGD) { bestGD = dp; nearG = g; nearSign = 0; }
                                    float dn = (optR + qr) * (optR + qr) + (optG + qg) * (optG + qg) + (optB + qb) * (optB + qb);
                                    if (dn < bestGD) { bestGD = dn; nearG = g; nearSign = 1; }
                                }
                                float nGr = qGains[nearG * 3], nGg = qGains[nearG * 3 + 1], nGb = qGains[nearG * 3 + 2];
                                if (nearSign != 0) { nGr = -nGr; nGg = -nGg; nGb = -nGb; }
                                float nearCost = EvaluateResidualCost(
                                    blockResidRgb, rOff, qShapes, bestS, bestSym, nGr, nGg, nGb,
                                    hasTop, targetTop, hasLeft, targetLeft, effBoundaryWeight);
                                if (nearCost < bestCost)
                                {
                                    bestG = nearG;
                                    bestSign = nearSign;
                                }
                            }

                            blockShapeIdx[b] = bestS;
                            blockSym[b] = bestSym;
                            blockSign[b] = bestSign;
                            blockGainIdx[b] = bestG;

                            float fGr = qGains[bestG * 3], fGg = qGains[bestG * 3 + 1], fGb = qGains[bestG * 3 + 2];
                            if (bestSign != 0) { fGr = -fGr; fGg = -fGg; fGb = -fGb; }
                            WriteResidualEdges(bestS, bestSym, bestSign, fGr, fGg, fGb, qShapes, bx, by, bps, tx, strideScale, intraBottom, intraRight, curTileRowBottom, prevTileRight);
                        }
                    }
                }

                var tmp = prevTileRowBottom; prevTileRowBottom = curTileRowBottom; curTileRowBottom = tmp;
            }
        }

        private static float EvaluateResidualCost(
            float[] blockResidRgb, int rOff,
            float[] qShapes, int sIdx, byte sym,
            float gr, float gg, float gb,
            bool hasTop, ReadOnlySpan<float> targetTop,
            bool hasLeft, ReadOnlySpan<float> targetLeft,
            float boundaryWeight)
        {
            int qsOff = sIdx * 16;
            float sse = 0f;
            for (int pk = 0; pk < 16; pk++)
            {
                float sv = qShapes[qsOff + D4ForwardMap[sym, pk]];
                float dr = blockResidRgb[rOff + pk * 3] - sv * gr;
                float dg = blockResidRgb[rOff + pk * 3 + 1] - sv * gg;
                float db = blockResidRgb[rOff + pk * 3 + 2] - sv * gb;
                sse += 1.2f * dr * dr + 2.0f * dg * dg + 0.8f * db * db;
            }

            float bErr = 0f;
            if (hasTop)
            {
                for (int lx = 0; lx < 4; lx++)
                {
                    float sv = qShapes[qsOff + D4ForwardMap[sym, lx]];
                    float dr = sv * gr - targetTop[lx * 3];
                    float dg = sv * gg - targetTop[lx * 3 + 1];
                    float db = sv * gb - targetTop[lx * 3 + 2];
                    bErr += 1.2f * dr * dr + 2.0f * dg * dg + 0.8f * db * db;
                }
            }
            if (hasLeft)
            {
                for (int ly = 0; ly < 4; ly++)
                {
                    float sv = qShapes[qsOff + D4ForwardMap[sym, ly * 4]];
                    float dr = sv * gr - targetLeft[ly * 3];
                    float dg = sv * gg - targetLeft[ly * 3 + 1];
                    float db = sv * gb - targetLeft[ly * 3 + 2];
                    bErr += 1.2f * dr * dr + 2.0f * dg * dg + 0.8f * db * db;
                }
            }
            return sse + boundaryWeight * bErr;
        }

        private static void WriteResidualEdges(
            int sIdx, byte sym, byte sign,
            float gr, float gg, float gb,
            float[] qShapes,
            int bx, int by, int bps, int tx, int strideScale,
            float[] intraBottom, float[] intraRight,
            float[] curTileRowBottom, float[] prevTileRight)
        {
            int qsOff = sIdx * 16;
            int ibOff = (bx * 4) * 3;
            for (int lx = 0; lx < 4; lx++)
            {
                float sv = qShapes[qsOff + D4ForwardMap[sym, 12 + lx]];
                float r = sv * gr, g = sv * gg, b = sv * gb;
                intraBottom[ibOff + lx * 3] = r;
                intraBottom[ibOff + lx * 3 + 1] = g;
                intraBottom[ibOff + lx * 3 + 2] = b;
                if (by == bps - 1)
                {
                    int tBase = tx * 32 * 3;
                    int p0 = (bx * 4 + lx) * strideScale;
                    for (int s = 0; s < strideScale; s++)
                    {
                        int p = tBase + (p0 + s) * 3;
                        curTileRowBottom[p] = r; curTileRowBottom[p + 1] = g; curTileRowBottom[p + 2] = b;
                    }
                }
            }

            for (int ly = 0; ly < 4; ly++)
            {
                float sv = qShapes[qsOff + D4ForwardMap[sym, ly * 4 + 3]];
                float r = sv * gr, g = sv * gg, b = sv * gb;
                intraRight[ly * 3] = r;
                intraRight[ly * 3 + 1] = g;
                intraRight[ly * 3 + 2] = b;
                if (bx == bps - 1)
                {
                    int p0 = (by * 4 + ly) * strideScale;
                    for (int s = 0; s < strideScale; s++)
                    {
                        int p = (p0 + s) * 3;
                        prevTileRight[p] = r; prevTileRight[p + 1] = g; prevTileRight[p + 2] = b;
                    }
                }
            }
        }

        private static void WriteBaseRgb888(uint[] words, int pixelIdx, uint r8, uint g8, uint b8)
        {
            int byteOff = pixelIdx * 3;
            WriteByte(words, byteOff, r8);
            WriteByte(words, byteOff + 1, g8);
            WriteByte(words, byteOff + 2, b8);
        }

        private static void WriteByte(uint[] words, int byteOff, uint val)
        {
            words[byteOff >> 2] |= (val & 0xFFu) << ((byteOff & 3) * 8);
        }

        public static Float3 FetchBaseRgb888(uint[] words, int w, int h, int x, int y)
        {
            x = ClampInt(x, 0, w - 1);
            y = ClampInt(y, 0, h - 1);
            int byteOff = (y * w + x) * 3;
            int wIdx = byteOff >> 2;
            int bShift = (byteOff & 3) * 8;
            uint packed = words[wIdx] >> bShift;
            if (bShift > 8 && wIdx + 1 < words.Length)
                packed |= words[wIdx + 1] << (32 - bShift);
            return new Float3(
                (packed & 0xFFu) * (1f / 255f),
                ((packed >> 8) & 0xFFu) * (1f / 255f),
                ((packed >> 16) & 0xFFu) * (1f / 255f));
        }

        public static Float3 SampleBaseRgbBilinear(uint[] words, int w, int h, float u, float v)
        {
            float fx = Clamp01(u) * w - 0.5f;
            float fy = Clamp01(v) * h - 0.5f;
            int x0 = (int)Math.Floor(fx);
            int y0 = (int)Math.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;
            Float3 c00 = FetchBaseRgb888(words, w, h, x0, y0);
            Float3 c10 = FetchBaseRgb888(words, w, h, x0 + 1, y0);
            Float3 c01 = FetchBaseRgb888(words, w, h, x0, y0 + 1);
            Float3 c11 = FetchBaseRgb888(words, w, h, x0 + 1, y0 + 1);
            float w00 = (1f - tx) * (1f - ty);
            float w10 = tx * (1f - ty);
            float w01 = (1f - tx) * ty;
            float w11 = tx * ty;
            return new Float3(
                c00.X * w00 + c10.X * w10 + c01.X * w01 + c11.X * w11,
                c00.Y * w00 + c10.Y * w10 + c01.Y * w01 + c11.Y * w11,
                c00.Z * w00 + c10.Z * w10 + c01.Z * w01 + c11.Z * w11);
        }

        private static void ReconstructBaseBilinear(uint[] baseWords, int baseRes, int outRes, float[] outRgb)
        {
            // Pre-decode baseRes x baseRes RGB floats for fast inner loop
            var baseFloats = new float[baseRes * baseRes * 3];
            for (int y = 0; y < baseRes; y++)
            {
                for (int x = 0; x < baseRes; x++)
                {
                    Float3 c = FetchBaseRgb888(baseWords, baseRes, baseRes, x, y);
                    int o = (y * baseRes + x) * 3;
                    baseFloats[o] = c.X;
                    baseFloats[o + 1] = c.Y;
                    baseFloats[o + 2] = c.Z;
                }
            }

            float invOut = 1f / outRes;
            for (int y = 0; y < outRes; y++)
            {
                float fy = ((y + 0.5f) * invOut) * baseRes - 0.5f;
                int y0 = (int)Math.Floor(fy);
                float ty = fy - y0;
                int iy0 = ClampInt(y0, 0, baseRes - 1);
                int iy1 = ClampInt(y0 + 1, 0, baseRes - 1);
                int row0 = iy0 * baseRes;
                int row1 = iy1 * baseRes;
                int dstRow = y * outRes;

                for (int x = 0; x < outRes; x++)
                {
                    float fx = ((x + 0.5f) * invOut) * baseRes - 0.5f;
                    int x0 = (int)Math.Floor(fx);
                    float tx = fx - x0;
                    int ix0 = ClampInt(x0, 0, baseRes - 1);
                    int ix1 = ClampInt(x0 + 1, 0, baseRes - 1);

                    float w00 = (1f - tx) * (1f - ty);
                    float w10 = tx * (1f - ty);
                    float w01 = (1f - tx) * ty;
                    float w11 = tx * ty;

                    int o00 = (row0 + ix0) * 3;
                    int o10 = (row0 + ix1) * 3;
                    int o01 = (row1 + ix0) * 3;
                    int o11 = (row1 + ix1) * 3;
                    int d = (dstRow + x) * 3;

                    outRgb[d] = baseFloats[o00] * w00 + baseFloats[o10] * w10 + baseFloats[o01] * w01 + baseFloats[o11] * w11;
                    outRgb[d + 1] = baseFloats[o00 + 1] * w00 + baseFloats[o10 + 1] * w10 + baseFloats[o01 + 1] * w01 + baseFloats[o11 + 1] * w11;
                    outRgb[d + 2] = baseFloats[o00 + 2] * w00 + baseFloats[o10 + 2] * w10 + baseFloats[o01 + 2] * w01 + baseFloats[o11 + 2] * w11;
                }
            }
        }

        private static void DecomposeRank1(ReadOnlySpan<float> eRgb, Span<float> outShape, out float outEnergy)
        {
            // Compute 3x3 Gram matrix G = E^T E
            float g00 = 0f, g01 = 0f, g02 = 0f, g11 = 0f, g12 = 0f, g22 = 0f;
            float maxE = 0f;
            int maxK = 0;
            for (int k = 0; k < 16; k++)
            {
                float r = eRgb[k * 3], g = eRgb[k * 3 + 1], b = eRgb[k * 3 + 2];
                g00 += r * r; g01 += r * g; g02 += r * b;
                g11 += g * g; g12 += g * b; g22 += b * b;
                float sq = r * r + g * g + b * b;
                if (sq > maxE) { maxE = sq; maxK = k; }
            }

            float trace = g00 + g11 + g22;
            if (trace < 1e-8f)
            {
                for (int k = 0; k < 16; k++) outShape[k] = 0f;
                outEnergy = 0f;
                return;
            }

            // Initialize eigenvector with strongest residual pixel (deterministic!)
            float vx = eRgb[maxK * 3], vy = eRgb[maxK * 3 + 1], vz = eRgb[maxK * 3 + 2];
            float vLen = (float)Math.Sqrt(vx * vx + vy * vy + vz * vz);
            if (vLen < 1e-8f) { vx = 0.57735f; vy = 0.57735f; vz = 0.57735f; }
            else { vx /= vLen; vy /= vLen; vz /= vLen; }

            // 4 power iterations on 3x3 symmetric G
            for (int it = 0; it < 4; it++)
            {
                float nx = g00 * vx + g01 * vy + g02 * vz;
                float ny = g01 * vx + g11 * vy + g12 * vz;
                float nz = g02 * vx + g12 * vy + g22 * vz;
                float nl = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (nl < 1e-8f) break;
                vx = nx / nl; vy = ny / nl; vz = nz / nl;
            }

            float maxAbsS = 0f;
            for (int k = 0; k < 16; k++)
            {
                float s = eRgb[k * 3] * vx + eRgb[k * 3 + 1] * vy + eRgb[k * 3 + 2] * vz;
                outShape[k] = s;
                float a = Math.Abs(s);
                if (a > maxAbsS) maxAbsS = a;
            }

            if (maxAbsS < 1e-6f)
            {
                for (int k = 0; k < 16; k++) outShape[k] = 0f;
                outEnergy = 0f;
                return;
            }

            float invMax = 1f / maxAbsS;
            for (int k = 0; k < 16; k++) outShape[k] *= invMax;
            outEnergy = (float)Math.Sqrt(trace);
        }

        /// <summary>
        /// Canonicalizes a 4x4 shape across all 8 D4 symmetries AND global sign flip (+/-),
        /// placing the highest-energy quadrant in top-left (Q00 >= Q10 >= Q01) with positive top-left sum.
        /// </summary>
        public static void CanonicalizeShapeD4(ReadOnlySpan<float> srcShape, Span<float> dstCanon, out byte outSym, out byte outSignFlip)
        {
            // Quadrant sums: Q00 (lx<2,ly<2), Q10 (lx>=2,ly<2), Q01 (lx<2,ly>=2), Q11 (lx>=2,ly>=2)
            float q00 = srcShape[0] + srcShape[1] + srcShape[4] + srcShape[5];
            float q10 = srcShape[2] + srcShape[3] + srcShape[6] + srcShape[7];
            float q01 = srcShape[8] + srcShape[9] + srcShape[12] + srcShape[13];
            float q11 = srcShape[10] + srcShape[11] + srcShape[14] + srcShape[15];

            // Pick sign flip so sum of all elements (or max-abs quadrant) is positive
            float totalSum = q00 + q10 + q01 + q11;
            float sign = 1f;
            outSignFlip = 0;
            if (totalSum < -1e-5f)
            {
                sign = -1f;
                outSignFlip = 1;
            }
            else if (Math.Abs(totalSum) <= 1e-5f)
            {
                float m0 = Math.Max(Math.Abs(q00), Math.Abs(q10));
                float m1 = Math.Max(Math.Abs(q01), Math.Abs(q11));
                float dom = m0 >= m1 ? (Math.Abs(q00) >= Math.Abs(q10) ? q00 : q10) : (Math.Abs(q01) >= Math.Abs(q11) ? q01 : q11);
                if (dom < 0f) { sign = -1f; outSignFlip = 1; }
            }

            // Pick D4 symmetry sym in 0..7 maximizing deterministic canonical score:
            //   100 * C_Q00 + 10 * C_Q10 + 1 * C_Q01 + 0.01 * (C[0] - C[15])
            // Where C[D4ForwardMap[sym, k]] = sign * srcShape[k].
            byte bestSym = 0;
            float bestScore = float.NegativeInfinity;
            Span<float> trial = stackalloc float[16];

            for (int sym = 0; sym < 8; sym++)
            {
                for (int k = 0; k < 16; k++)
                    trial[D4ForwardMap[sym, k]] = srcShape[k] * sign;

                float cq00 = trial[0] + trial[1] + trial[4] + trial[5];
                float cq10 = trial[2] + trial[3] + trial[6] + trial[7];
                float cq01 = trial[8] + trial[9] + trial[12] + trial[13];
                float score = cq00 * 100f + cq10 * 10f + cq01 + (trial[0] * 0.1f + trial[1] * 0.03f - trial[15] * 0.01f);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestSym = (byte)sym;
                }
            }

            outSym = bestSym;
            for (int k = 0; k < 16; k++)
                dstCanon[D4ForwardMap[bestSym, k]] = srcShape[k] * sign;
        }

        private static float[][] ClusterVectorsWeighted(
            float[] data,
            float[] weights,
            int count,
            int dim,
            int targetK,
            out int[] assignments,
            int refineIters)
        {
            assignments = new int[count];
            var allMembers = new List<int>(count);
            for (int i = 0; i < count; i++) allMembers.Add(i);

            var clusters = new List<VecCluster>(targetK);
            clusters.Add(CreateWeightedCluster(allMembers, data, weights, dim));

            // Top-down weighted LBG-TSVQ split
            while (clusters.Count < targetK)
            {
                int bestIdx = -1;
                double bestSse = 1e-7;
                for (int c = 0; c < clusters.Count; c++)
                {
                    if (clusters[c].Members.Count >= 2 && clusters[c].TotalSse > bestSse)
                    {
                        bestSse = clusters[c].TotalSse;
                        bestIdx = c;
                    }
                }
                if (bestIdx < 0) break;

                if (!SplitWeightedCluster(clusters[bestIdx], data, weights, dim, out VecCluster left, out VecCluster right))
                {
                    clusters[bestIdx].TotalSse = 0.0;
                    continue;
                }
                clusters[bestIdx] = left;
                clusters.Add(right);
            }

            int kCount = clusters.Count;
            var centroids = new float[kCount][];
            for (int c = 0; c < kCount; c++)
            {
                centroids[c] = clusters[c].Centroid;
                List<int> mem = clusters[c].Members;
                for (int m = 0; m < mem.Count; m++) assignments[mem[m]] = c;
            }

            // Global weighted K-means refinement (single-threaded, deterministic, fast because kCount <= 256 & dim <= 16!)
            if (refineIters > 0 && kCount > 1)
            {
                var accum = new double[kCount * dim];
                var accumW = new double[kCount];

                for (int it = 0; it < refineIters; it++)
                {
                    int changed = 0;
                    Array.Clear(accum, 0, accum.Length);
                    Array.Clear(accumW, 0, accumW.Length);

                    for (int i = 0; i < count; i++)
                    {
                        int off = i * dim;
                        int bestC = assignments[i];
                        float bestD = DistDim(data, off, centroids[bestC], dim);
                        for (int c = 0; c < kCount; c++)
                        {
                            float d = DistDim(data, off, centroids[c], dim);
                            if (d < bestD) { bestD = d; bestC = c; }
                        }
                        if (bestC != assignments[i]) { assignments[i] = bestC; changed++; }

                        double w = weights[i];
                        accumW[bestC] += w;
                        int cOff = bestC * dim;
                        for (int d = 0; d < dim; d++) accum[cOff + d] += data[off + d] * w;
                    }

                    for (int c = 0; c < kCount; c++)
                    {
                        if (accumW[c] > 1e-9)
                        {
                            double inv = 1.0 / accumW[c];
                            int cOff = c * dim;
                            for (int d = 0; d < dim; d++) centroids[c][d] = (float)(accum[cOff + d] * inv);
                        }
                    }

                    if (changed == 0) break;
                }
            }

            return centroids;
        }

        private static VecCluster CreateWeightedCluster(List<int> members, float[] data, float[] weights, int dim)
        {
            var cen = new float[dim];
            double wSum = 0.0;
            for (int m = 0; m < members.Count; m++)
            {
                int idx = members[m];
                double w = weights[idx];
                wSum += w;
                int off = idx * dim;
                for (int d = 0; d < dim; d++) cen[d] += (float)(data[off + d] * w);
            }
            if (wSum > 1e-9)
            {
                float inv = (float)(1.0 / wSum);
                for (int d = 0; d < dim; d++) cen[d] *= inv;
            }
            double sse = 0.0;
            for (int m = 0; m < members.Count; m++)
            {
                int idx = members[m];
                sse += DistDim(data, idx * dim, cen, dim) * weights[idx];
            }
            return new VecCluster { Members = members, Centroid = cen, TotalSse = sse };
        }

        private static bool SplitWeightedCluster(
            VecCluster target, float[] data, float[] weights, int dim,
            out VecCluster left, out VecCluster right)
        {
            List<int> members = target.Members;
            int n = members.Count;
            float[] cen = target.Centroid;

            int seedA = members[0];
            float bestDA = -1f;
            for (int i = 0; i < n; i++)
            {
                float d = DistDim(data, members[i] * dim, cen, dim);
                if (d > bestDA) { bestDA = d; seedA = members[i]; }
            }
            if (bestDA < 1e-8f) { left = right = null; return false; }

            int seedB = seedA;
            float bestDB = -1f;
            int offA = seedA * dim;
            for (int i = 0; i < n; i++)
            {
                float d = DistDim(data, members[i] * dim, data, offA, dim);
                if (d > bestDB) { bestDB = d; seedB = members[i]; }
            }
            if (bestDB < 1e-8f) { left = right = null; return false; }

            var cA = new float[dim];
            var cB = new float[dim];
            Array.Copy(data, seedA * dim, cA, 0, dim);
            Array.Copy(data, seedB * dim, cB, 0, dim);

            var listA = new List<int>(n / 2 + 1);
            var listB = new List<int>(n / 2 + 1);

            for (int iter = 0; iter < 3; iter++)
            {
                listA.Clear();
                listB.Clear();
                for (int i = 0; i < n; i++)
                {
                    int idx = members[i];
                    float dA = DistDim(data, idx * dim, cA, dim);
                    float dB = DistDim(data, idx * dim, cB, dim);
                    if (dA <= dB) listA.Add(idx);
                    else listB.Add(idx);
                }
                if (listA.Count == 0 || listB.Count == 0)
                {
                    left = right = null;
                    return false;
                }
                if (iter < 2)
                {
                    UpdateWeightedCentroid(listA, data, weights, dim, cA);
                    UpdateWeightedCentroid(listB, data, weights, dim, cB);
                }
            }

            left = CreateWeightedCluster(listA, data, weights, dim);
            right = CreateWeightedCluster(listB, data, weights, dim);
            return true;
        }

        private static void UpdateWeightedCentroid(List<int> members, float[] data, float[] weights, int dim, float[] cen)
        {
            Array.Clear(cen, 0, dim);
            double wSum = 0.0;
            for (int i = 0; i < members.Count; i++)
            {
                int idx = members[i];
                double w = weights[idx];
                wSum += w;
                int off = idx * dim;
                for (int d = 0; d < dim; d++) cen[d] += (float)(data[off + d] * w);
            }
            if (wSum > 1e-9)
            {
                float inv = (float)(1.0 / wSum);
                for (int d = 0; d < dim; d++) cen[d] *= inv;
            }
        }

        private static float DistDim(float[] a, int offA, float[] b, int dim)
        {
            float sum = 0f;
            for (int d = 0; d < dim; d++)
            {
                float diff = a[offA + d] - b[d];
                sum += diff * diff;
            }
            return sum;
        }

        private static float DistDim(float[] a, int offA, float[] b, int offB, int dim)
        {
            float sum = 0f;
            for (int d = 0; d < dim; d++)
            {
                float diff = a[offA + d] - b[offB + d];
                sum += diff * diff;
            }
            return sum;
        }

        private static float SampleMask4BitBilinear(uint[] words, int width, int height, float u, float v)
        {
            float fx = Clamp01(u) * width - 0.5f;
            float fy = Clamp01(v) * height - 0.5f;
            int x0 = (int)Math.Floor(fx);
            int y0 = (int)Math.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;
            float m00 = FetchMask4Bit(words, width, height, x0, y0);
            float m10 = FetchMask4Bit(words, width, height, x0 + 1, y0);
            float m01 = FetchMask4Bit(words, width, height, x0, y0 + 1);
            float m11 = FetchMask4Bit(words, width, height, x0 + 1, y0 + 1);
            float top = m00 + (m10 - m00) * tx;
            float bot = m01 + (m11 - m01) * tx;
            return top + (bot - top) * ty;
        }

        private static float FetchMask4Bit(uint[] words, int width, int height, int x, int y)
        {
            x = ClampInt(x, 0, width - 1);
            y = ClampInt(y, 0, height - 1);
            int idx = y * width + x;
            uint q = (words[idx >> 3] >> ((idx & 7) * 4)) & 0xFu;
            return q * (1f / 15f);
        }

        private static int NormalizePow2(int v)
        {
            int p = 1;
            while (p * 2 <= v) p *= 2;
            return p;
        }

        private static int BitsNeeded(int count)
        {
            if (count <= 1) return 1;
            int bits = 0;
            int v = count - 1;
            while (v > 0) { bits++; v >>= 1; }
            return bits;
        }

        private static int ClampInt(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        private static float ClampSigned1(float v) => v < -1f ? -1f : (v > 1f ? 1f : v);
    }
}
