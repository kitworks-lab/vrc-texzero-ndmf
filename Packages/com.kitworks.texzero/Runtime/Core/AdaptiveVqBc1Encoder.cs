using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace KitWorks.TexZero.Core
{
    public sealed class AdaptiveVqBc1Result
    {
        public int Width;
        public int Height;
        public int TileGrid;
        public int DictSize;
        public int DictIndexBits;
        public int BitsPerIndex;
        public bool UseD4Symmetry;
        public bool HasPunchthroughAlpha;
        public bool HasSmoothAlpha;
        public int AlphaWidth;
        public int AlphaHeight;
        public UvCropRect UvCrop;

        /// <summary>
        /// 1024 uints (32x32 macro-tiles):
        ///   bits [31:30] = level (0=Solid/Unused, 1=512px 4x4 blocks, 2=1024px 8x8 blocks)
        ///   if level==0: bits [7:0]=R8, [15:8]=G8, [23:16]=B8, [29:24]=A6 (24-bit RGB888, 0 extra bytes!)
        ///   if level>=1: bits [29:0]=baseBlockIndex into PackedIndexWords
        /// </summary>
        public uint[] TileHeaderWords;

        /// <summary>2 uints per dictionary BC1 block (length = DictSize * 2).</summary>
        public uint[] DictBlockWords;

        /// <summary>Tightly bit-packed dictionary indices (BitsPerIndex bits per block) + 1 sentinel word.</summary>
        public uint[] PackedIndexWords;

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
            return $"L2(1024px)={Level2PercentOfTotal:F0}%({Level2TileCount}) / L1(512px)={Level1PercentOfTotal:F0}%({Level1TileCount}) / L0(Solid)={Level0PercentOfTotal:F0}%({Level0TileCount})";
        }
    }

    /// <summary>
    /// Adaptive Multi-Resolution 1024x1024 VQ-BC1 encoder guaranteed to fit inside SM 5.0's 60 KB (3840 uint4) limit.
    /// Splits 1024x1024 into 32x32 = 1,024 macro-tiles (32x32 px each) and greedily allocates:
    ///   - Level 0 (Unused / Solid): 0 extra bytes (RGB565 + Alpha8 stored directly in tile header)
    ///   - Level 1 (Medium 512px density): 4x4 = 16 BC1 block indices (~18-20 bytes/tile)
    ///   - Level 2 (Full 1024px density): 8x8 = 64 BC1 block indices (~72-80 bytes/tile)
    /// All Level 1 and Level 2 blocks share one LBG-TSVQ BC1 dictionary (D=512 or D=1024).
    /// </summary>
    public static class AdaptiveVqBc1Encoder
    {
        public const int NativeResolution = 1024;
        public const int TileGrid = 32;
        public const int TileCount = TileGrid * TileGrid; // 1024
        public const int TilePixels = NativeResolution / TileGrid; // 32
        public const int HardMaxUint4s = BlockBC1Encoder.HardMaxUint4s;
        public const int HardMaxConstantBytes = HardMaxUint4s * 16;
        public const int ExtendedMaxConstantBytes = TexZeroDataTexturePacker.MaxSupportedBudgetBytes;

        // Perceptual RGB weights (Y-priority: G=2.0, R=1.2, B=0.8) for LBG clustering & global refinement
        private const float WeightR = 1.2f;
        private const float WeightG = 2.0f;
        private const float WeightB = 0.8f;

        /// <summary>Packs 24-bit RGB888 + 6-bit Alpha into the 30 payload bits of a Level 0 tile header (bits [31:30] == 00).</summary>
        public static uint PackSolidRgb888A6(float r, float g, float b, float a)
        {
            uint r8 = (uint)ClampInt((int)Math.Round(Clamp01(r) * 255f), 0, 255);
            uint g8 = (uint)ClampInt((int)Math.Round(Clamp01(g) * 255f), 0, 255);
            uint b8 = (uint)ClampInt((int)Math.Round(Clamp01(b) * 255f), 0, 255);
            uint a6 = (uint)ClampInt((int)Math.Round(Clamp01(a) * 63f), 0, 63);
            return r8 | (g8 << 8) | (b8 << 16) | (a6 << 24);
        }

        /// <summary>Unpacks 24-bit RGB888 + 6-bit Alpha from a Level 0 tile header.</summary>
        public static Float4 UnpackSolidRgb888A6(uint hdr)
        {
            return new Float4(
                (hdr & 0xFFu) * (1f / 255f),
                ((hdr >> 8) & 0xFFu) * (1f / 255f),
                ((hdr >> 16) & 0xFFu) * (1f / 255f),
                ((hdr >> 24) & 0x3Fu) * (1f / 63f));
        }

        private sealed class Cluster
        {
            public List<int> Members;
            public float[] Centroid;
            public double TotalSse;
        }

        /// <summary>
        /// Builds a conservative 32x32 active macro-tile mask from a flat list of triangle UV triplets (3 Float2s per tri).
        /// Expands each triangle AABB by a small UV margin so Bilinear / RGSS / EdgeAdaptiveAA near UV seams never clips.
        /// </summary>
        public static bool[] BuildActiveTileMaskFromUvTriangles(
            IReadOnlyList<Float2> triangleUvs,
            UvCropRect crop,
            float marginUv = 4f / 1024f)
        {
            if (triangleUvs == null || triangleUvs.Count < 3) return null;
            var mask = new bool[TileCount];
            int triCount = triangleUvs.Count / 3;
            bool anyActive = false;

            float invCropW = 1f / crop.Width;
            float invCropH = 1f / crop.Height;
            bool cropped = crop.IsCropped;

            for (int t = 0; t < triCount; t++)
            {
                Float2 a = triangleUvs[t * 3];
                Float2 b = triangleUvs[t * 3 + 1];
                Float2 c = triangleUvs[t * 3 + 2];

                float rawMinU = Math.Min(a.X, Math.Min(b.X, c.X));
                float rawMaxU = Math.Max(a.X, Math.Max(b.X, c.X));
                float rawMinV = Math.Min(a.Y, Math.Min(b.Y, c.Y));
                float rawMaxV = Math.Max(a.Y, Math.Max(b.Y, c.Y));

                // Preserve exact [0, 1] UV triangles (including vertices at u=1.0 / v=1.0!) without frac(1.0)->0.0 collapse!
                int cellU0, cellU1, cellV0, cellV1;
                if (rawMinU >= -1e-5f && rawMaxU <= 1f + 1e-5f)
                {
                    cellU0 = 0; cellU1 = 0;
                }
                else
                {
                    cellU0 = (int)Math.Floor(rawMinU);
                    cellU1 = (int)Math.Ceiling(rawMaxU) - 1;
                    if (cellU1 < cellU0) cellU1 = cellU0;
                    if (cellU1 - cellU0 > 3) cellU1 = cellU0 + 3;
                }

                if (rawMinV >= -1e-5f && rawMaxV <= 1f + 1e-5f)
                {
                    cellV0 = 0; cellV1 = 0;
                }
                else
                {
                    cellV0 = (int)Math.Floor(rawMinV);
                    cellV1 = (int)Math.Ceiling(rawMaxV) - 1;
                    if (cellV1 < cellV0) cellV1 = cellV0;
                    if (cellV1 - cellV0 > 3) cellV1 = cellV0 + 3;
                }

                for (int cv = cellV0; cv <= cellV1; cv++)
                {
                    for (int cu = cellU0; cu <= cellU1; cu++)
                    {
                        Float2 p0 = cropped
                            ? new Float2((a.X - cu - crop.UMin) * invCropW, (a.Y - cv - crop.VMin) * invCropH)
                            : new Float2(a.X - cu, a.Y - cv);
                        Float2 p1 = cropped
                            ? new Float2((b.X - cu - crop.UMin) * invCropW, (b.Y - cv - crop.VMin) * invCropH)
                            : new Float2(b.X - cu, b.Y - cv);
                        Float2 p2 = cropped
                            ? new Float2((c.X - cu - crop.UMin) * invCropW, (c.Y - cv - crop.VMin) * invCropH)
                            : new Float2(c.X - cu, c.Y - cv);

                        float minU = Math.Min(p0.X, Math.Min(p1.X, p2.X)) - marginUv;
                        float maxU = Math.Max(p0.X, Math.Max(p1.X, p2.X)) + marginUv;
                        float minV = Math.Min(p0.Y, Math.Min(p1.Y, p2.Y)) - marginUv;
                        float maxV = Math.Max(p0.Y, Math.Max(p1.Y, p2.Y)) + marginUv;
                        if (maxU < 0f || minU > 1f || maxV < 0f || minV > 1f) continue;

                        int tx0 = ClampInt((int)Math.Floor(minU * TileGrid), 0, TileGrid - 1);
                        int tx1 = ClampInt((int)Math.Floor(maxU * TileGrid), 0, TileGrid - 1);
                        int ty0 = ClampInt((int)Math.Floor(minV * TileGrid), 0, TileGrid - 1);
                        int ty1 = ClampInt((int)Math.Floor(maxV * TileGrid), 0, TileGrid - 1);

                        for (int ty = ty0; ty <= ty1; ty++)
                        {
                            float tileV0 = (float)ty / TileGrid - marginUv;
                            float tileV1 = (float)(ty + 1) / TileGrid + marginUv;
                            for (int tx = tx0; tx <= tx1; tx++)
                            {
                                int idx = ty * TileGrid + tx;
                                if (mask[idx]) continue;
                                float tileU0 = (float)tx / TileGrid - marginUv;
                                float tileU1 = (float)(tx + 1) / TileGrid + marginUv;
                                if (TriangleIntersectsAabb(p0, p1, p2, tileU0, tileV0, tileU1, tileV1))
                                {
                                    mask[idx] = true;
                                    anyActive = true;
                                }
                            }
                        }
                    }
                }
            }
            return anyActive ? mask : null;
        }

        public static AdaptiveVqBc1Result Encode(
            RgbaImage image,
            int maxDictSize = 512,
            int maxConstantBytes = HardMaxConstantBytes,
            UvCropRect? uvCrop = null,
            bool[] activeTileMask = null,
            bool useD4Symmetry = true,
            float boundaryContinuityWeight = 0.45f,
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
            bool hasSmoothAlpha = (metrics.HasVaryingAlpha && !metrics.IsBinaryAlpha)
                               || (!metrics.HasVaryingAlpha && metrics.HasNonOpaqueAlpha);
            bool hasPunchthrough = metrics.HasVaryingAlpha && metrics.IsBinaryAlpha;

            RgbaImage img1024 = image.CropAndResizeBilinear(crop, NativeResolution, NativeResolution);
            RgbaImage img512 = img1024.ResizeBilinear(512, 512);
            RgbaImage img512Up = img512.ResizeBilinear(NativeResolution, NativeResolution);

            // Step 1: Analyze all 1024 macro-tiles (32x32 px each) for activity, solid-ness, variance, and 512->1024 detail loss
            var isActive = new bool[TileCount];
            var tileMean = new Float4[TileCount];
            var tileSolidSse = new double[TileCount];
            var tileDetailLoss512 = new double[TileCount];
            var isSolidTile = new bool[TileCount];

            int activeCount = 0;
            int nonSolidActiveCount = 0;

            for (int ty = 0; ty < TileGrid; ty++)
            {
                for (int tx = 0; tx < TileGrid; tx++)
                {
                    int tIdx = ty * TileGrid + tx;
                    bool active = activeTileMask == null || activeTileMask.Length != TileCount || activeTileMask[tIdx];
                    isActive[tIdx] = active;
                    if (active) activeCount++;

                    double sumR = 0, sumG = 0, sumB = 0, sumA = 0;
                    int baseY = ty * TilePixels;
                    int baseX = tx * TilePixels;

                    for (int ly = 0; ly < TilePixels; ly++)
                    {
                        int rowOff = ((baseY + ly) * NativeResolution + baseX) * 4;
                        for (int lx = 0; lx < TilePixels; lx++)
                        {
                            int o = rowOff + lx * 4;
                            sumR += img1024.Pixels[o];
                            sumG += img1024.Pixels[o + 1];
                            sumB += img1024.Pixels[o + 2];
                            sumA += img1024.Pixels[o + 3];
                        }
                    }

                    const float invN = 1f / (TilePixels * TilePixels);
                    float mr = (float)(sumR * invN);
                    float mg = (float)(sumG * invN);
                    float mb = (float)(sumB * invN);
                    float ma = (float)(sumA * invN);
                    tileMean[tIdx] = new Float4(mr, mg, mb, ma);

                    if (!active)
                    {
                        isSolidTile[tIdx] = true;
                        continue;
                    }

                    float maxDev = 0f;
                    double solidSse = 0.0;
                    double loss512 = 0.0;

                    for (int ly = 0; ly < TilePixels; ly++)
                    {
                        int rowOff = ((baseY + ly) * NativeResolution + baseX) * 4;
                        for (int lx = 0; lx < TilePixels; lx++)
                        {
                            int o = rowOff + lx * 4;
                            float r = img1024.Pixels[o];
                            float g = img1024.Pixels[o + 1];
                            float b = img1024.Pixels[o + 2];
                            float a = img1024.Pixels[o + 3];

                            float dr = r - mr, dg = g - mg, db = b - mb, da = a - ma;
                            solidSse += dr * dr + dg * dg + db * db + (hasPunchthrough ? da * da : 0f);
                            float md = Math.Max(Math.Max(Math.Abs(dr), Math.Abs(dg)), Math.Max(Math.Abs(db), hasPunchthrough ? Math.Abs(da) : 0f));
                            if (md > maxDev) maxDev = md;

                            // True 512->1024 high-frequency detail loss (bilinear upsampled so smooth gradients don't steal L2 tiles!)
                            float er = r - img512Up.Pixels[o];
                            float eg = g - img512Up.Pixels[o + 1];
                            float eb = b - img512Up.Pixels[o + 2];
                            float ea = hasPunchthrough ? (a - img512Up.Pixels[o + 3]) : 0f;
                            loss512 += er * er + eg * eg + eb * eb + ea * ea;
                        }
                    }

                    tileSolidSse[tIdx] = solidSse;
                    tileDetailLoss512[tIdx] = loss512;

                    if (maxDev <= 0.0025f)
                    {
                        isSolidTile[tIdx] = true;
                    }
                    else
                    {
                        nonSolidActiveCount++;
                    }
                }
            }

            // Step 2: Determine exact uint4 budget for headers, optional smooth alpha, dictionary, and block index stream
            const int headerU4 = TileCount / 4; // 256 uint4 = 4096 B
            int alphaW = !hasSmoothAlpha ? 0 : (!metrics.HasVaryingAlpha ? 4 : (isExtended ? (budgetBytes >= 200000 ? 256 : 192) : 128));
            int alphaH = alphaW;
            int alphaU4 = hasSmoothAlpha ? (((alphaW * alphaH + 7) / 8 + 3) / 4) : 0;
            if (hasSmoothAlpha && alphaW > 64 && headerU4 + alphaU4 + 320 > budgetUint4s)
            {
                alphaW = 64;
                alphaH = 64;
                alphaU4 = ((alphaW * alphaH + 7) / 8 + 3) / 4;
            }

            int dictCap = ClampInt(maxDictSize, 128, isExtended ? 2048 : 1024);
            // At 60KB, D=512 with D4 gives 4,096 virtual blocks with 4 KB smaller dict & 12-bit index (vs 13-bit at D=1024).
            // At 128KB/256KB (isExtended), unlock D=1024/2048 with D4 (8,192–16,384 virtual BC1 blocks)!
            if (useD4Symmetry && !isExtended && dictCap > 512) dictCap = 512;
            // Normalize dictCap to power of two (128, 256, 512, 1024, 2048) for optimal bit packing
            if (dictCap > 1024) dictCap = 2048;
            else if (dictCap > 512) dictCap = 1024;
            else if (dictCap > 256) dictCap = 512;
            else if (dictCap > 128) dictCap = 256;
            else dictCap = 128;

            int symBits = useD4Symmetry ? 3 : 0;
            int maxBlocks = 0;
            bool budgetConstrained = false;

            while (true)
            {
                int dictU4 = (dictCap * 2 + 3) / 4;
                int bpi = BitsNeeded(dictCap) + symBits;
                int availIdxU4 = budgetUint4s - headerU4 - dictU4 - alphaU4 - 1; // -1 uint4 alignment safety
                if (availIdxU4 >= 32)
                {
                    // Reserve 1 sentinel uint word in PackedIndexWords
                    int availIdxWords = availIdxU4 * 4 - 1;
                    maxBlocks = (int)(((long)availIdxWords * 32L) / bpi);

                    // Prefer stepping D=1024 -> D=512 (no-D4) or D=512 -> D=256 (with D4 at 60KB)
                    // whenever keeping the larger dict starves Level 2 (1024px) tiles on dense avatar textures!
                    int l2Floor = isExtended ? Math.Min(nonSolidActiveCount, 768) : Math.Min(nonSolidActiveCount, 480);
                    int minDesiredBlocks = nonSolidActiveCount * 16 + l2Floor * 48;
                    if (!isExtended && useD4Symmetry && dictCap == 512 && maxBlocks < minDesiredBlocks)
                    {
                        dictCap = 256;
                        budgetConstrained = true;
                        continue;
                    }
                    if (isExtended && dictCap >= 1024 && maxBlocks < minDesiredBlocks)
                    {
                        dictCap /= 2;
                        budgetConstrained = true;
                        continue;
                    }
                    if (!useD4Symmetry && dictCap == 1024 && maxBlocks < minDesiredBlocks && budgetUint4s < 3200)
                    {
                        dictCap = 512;
                        budgetConstrained = true;
                        continue;
                    }
                    if (maxBlocks >= nonSolidActiveCount * 16 || dictCap <= 128)
                        break;
                }
                if (dictCap > 128)
                {
                    dictCap /= 2;
                    budgetConstrained = true;
                }
                else
                {
                    int dictU4Min = (dictCap * 2 + 3) / 4;
                    int bpiMin = BitsNeeded(dictCap) + symBits;
                    int availIdxU4Min = Math.Max(4, budgetUint4s - headerU4 - dictU4Min - alphaU4 - 1);
                    maxBlocks = Math.Max(0, (int)(((long)(availIdxU4Min * 4 - 1) * 32L) / bpiMin));
                    budgetConstrained = true;
                    break;
                }
            }

            // Step 3: Greedy rate-distortion tile level assignment (Level 0 / Level 1 / Level 2)
            var tileLevel = new byte[TileCount];
            var nonSolidTiles = new List<int>(nonSolidActiveCount);
            for (int t = 0; t < TileCount; t++)
            {
                if (!isSolidTile[t])
                {
                    tileLevel[t] = 1;
                    nonSolidTiles.Add(t);
                }
            }

            int usedBlocks = nonSolidTiles.Count * 16;

            // If even Level 1 exceeds a very tight budget, demote lowest-SSE tiles to Level 0
            if (usedBlocks > maxBlocks)
            {
                budgetConstrained = true;
                nonSolidTiles.Sort((a, b) => tileSolidSse[a].CompareTo(tileSolidSse[b])); // ascending SSE
                int idx = 0;
                while (usedBlocks > maxBlocks && idx < nonSolidTiles.Count)
                {
                    tileLevel[nonSolidTiles[idx]] = 0;
                    usedBlocks -= 16;
                    idx++;
                }
            }

            // Upgrade highest 512->1024 detail-loss tiles to Level 2 (Full 1024x1024!) within block budget
            var candidatesL2 = new List<int>(nonSolidTiles.Count);
            for (int i = 0; i < nonSolidTiles.Count; i++)
            {
                int t = nonSolidTiles[i];
                if (tileLevel[t] == 1 && tileDetailLoss512[t] > 1e-5)
                    candidatesL2.Add(t);
            }
            candidatesL2.Sort((a, b) => tileDetailLoss512[b].CompareTo(tileDetailLoss512[a])); // descending detail loss

            for (int i = 0; i < candidatesL2.Count; i++)
            {
                if (usedBlocks + 48 > maxBlocks)
                {
                    budgetConstrained = true;
                    break;
                }
                tileLevel[candidatesL2[i]] = 2;
                usedBlocks += 48;
            }

            // Step 4: Build Tile Header Table and extract all 4x4 BC1 blocks (Level 1 = 16 blks/tile, Level 2 = 64 blks/tile)
            var tileHeaders = new uint[TileCount];
            int totalBlocks = 0;
            int l0Count = 0, l1Count = 0, l2Count = 0;

            for (int t = 0; t < TileCount; t++)
            {
                byte lvl = tileLevel[t];
                if (lvl == 0)
                {
                    l0Count++;
                    Float4 m = tileMean[t];
                    tileHeaders[t] = PackSolidRgb888A6(m.X, m.Y, m.Z, m.W);
                }
                else
                {
                    if (lvl == 1) l1Count++;
                    else l2Count++;
                    tileHeaders[t] = ((uint)lvl << 30) | (uint)totalBlocks;
                    totalBlocks += (lvl == 2) ? 64 : 16;
                }
            }

            // Handle degenerate all-solid image cleanly
            int actualDictSize = 1;
            int dictIndexBits = 1;
            int bitsPerIndex = 1 + symBits;
            uint[] dictWords;
            uint[] packedIndexWords;

            if (totalBlocks == 0)
            {
                dictWords = new uint[2];
                packedIndexWords = new uint[2];
            }
            else
            {
                var blockRgb = new float[totalBlocks * 48];
                float[] blockAlpha = hasPunchthrough ? new float[totalBlocks * 16] : null;
                byte[] blockSym = useD4Symmetry ? new byte[totalBlocks] : null;
                int writeBlk = 0;

                Span<float> rawRgb = stackalloc float[48];
                Span<float> rawAlpha = stackalloc float[16];
                Span<float> rawLuma = stackalloc float[16];

                for (int ty = 0; ty < TileGrid; ty++)
                {
                    for (int tx = 0; tx < TileGrid; tx++)
                    {
                        int tIdx = ty * TileGrid + tx;
                        byte lvl = tileLevel[tIdx];
                        if (lvl == 0) continue;

                        RgbaImage src = (lvl == 2) ? img1024 : img512;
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
                                    int rowOff = (py * srcRes + tileOriginX + bx * 4) * 4;
                                    for (int lx = 0; lx < 4; lx++)
                                    {
                                        int o = rowOff + lx * 4;
                                        float r = src.Pixels[o];
                                        float g = src.Pixels[o + 1];
                                        float b = src.Pixels[o + 2];
                                        rawRgb[k * 3] = r;
                                        rawRgb[k * 3 + 1] = g;
                                        rawRgb[k * 3 + 2] = b;
                                        rawLuma[k] = 0.299f * r + 0.587f * g + 0.114f * b;
                                        if (hasPunchthrough) rawAlpha[k] = src.Pixels[o + 3];
                                        k++;
                                    }
                                }

                                int dst = writeBlk * 48;
                                int aDst = writeBlk * 16;
                                if (useD4Symmetry)
                                {
                                    byte sym = ChooseCanonicalD4Symmetry(rawLuma);
                                    blockSym[writeBlk] = sym;
                                    for (int pk = 0; pk < 16; pk++)
                                    {
                                        int ck = YCoCgResidualEncoder.D4ForwardMap[sym, pk];
                                        blockRgb[dst + ck * 3] = rawRgb[pk * 3];
                                        blockRgb[dst + ck * 3 + 1] = rawRgb[pk * 3 + 1];
                                        blockRgb[dst + ck * 3 + 2] = rawRgb[pk * 3 + 2];
                                        if (hasPunchthrough) blockAlpha[aDst + ck] = rawAlpha[pk];
                                    }
                                }
                                else
                                {
                                    for (int d = 0; d < 48; d++) blockRgb[dst + d] = rawRgb[d];
                                    if (hasPunchthrough)
                                        for (int pk = 0; pk < 16; pk++) blockAlpha[aDst + pk] = rawAlpha[pk];
                                }
                                writeBlk++;
                            }
                        }
                    }
                }

                // Perceptually-weighted LBG-TSVQ clustering into <= dictCap BC1 blocks
                int targetDict = Math.Min(dictCap, totalBlocks);
                var allMembers = new List<int>(totalBlocks);
                for (int i = 0; i < totalBlocks; i++) allMembers.Add(i);

                var clusters = new List<Cluster>(targetDict);
                clusters.Add(CreateCluster(allMembers, blockRgb));

                while (clusters.Count < targetDict)
                {
                    int bestIdx = -1;
                    double bestSse = 1e-6;
                    for (int c = 0; c < clusters.Count; c++)
                    {
                        if (clusters[c].Members.Count >= 2 && clusters[c].TotalSse > bestSse)
                        {
                            bestSse = clusters[c].TotalSse;
                            bestIdx = c;
                        }
                    }
                    if (bestIdx < 0) break;

                    Cluster target = clusters[bestIdx];
                    if (!SplitCluster(target, blockRgb, out Cluster left, out Cluster right))
                    {
                        target.TotalSse = 0.0;
                        continue;
                    }
                    clusters[bestIdx] = left;
                    clusters.Add(right);
                }

                actualDictSize = clusters.Count;
                dictIndexBits = Math.Max(1, BitsNeeded(actualDictSize));
                bitsPerIndex = dictIndexBits + symBits;

                var centroids = new float[actualDictSize][];
                var blockToDict = new int[totalBlocks];
                for (int c = 0; c < actualDictSize; c++)
                {
                    centroids[c] = clusters[c].Centroid;
                    List<int> mem = clusters[c].Members;
                    for (int m = 0; m < mem.Count; m++)
                        blockToDict[mem[m]] = c;
                }

                // Phase 6: Global Perceptual LBG Refinement (single-threaded, deterministic, exact Jensen mean-color pruning + time guard)
                RefineGlobalLbg(blockRgb, totalBlocks, centroids, blockToDict, maxIters: 4, maxTimeMs: 450.0);

                dictWords = new uint[actualDictSize * 2];
                var tmpR = new float[16];
                var tmpG = new float[16];
                var tmpB = new float[16];
                var tmpA = new float[16];
                double[] alphaSums = hasPunchthrough ? new double[actualDictSize * 16] : null;
                int[] alphaCounts = hasPunchthrough ? new int[actualDictSize] : null;
                if (hasPunchthrough)
                {
                    for (int b = 0; b < totalBlocks; b++)
                    {
                        int c = blockToDict[b];
                        alphaCounts[c]++;
                        int aSrc = b * 16;
                        int aDst = c * 16;
                        for (int k = 0; k < 16; k++) alphaSums[aDst + k] += blockAlpha[aSrc + k];
                    }
                }

                for (int c = 0; c < actualDictSize; c++)
                {
                    float[] cen = centroids[c];
                    for (int k = 0; k < 16; k++)
                    {
                        tmpR[k] = cen[k * 3];
                        tmpG[k] = cen[k * 3 + 1];
                        tmpB[k] = cen[k * 3 + 2];
                        if (hasPunchthrough && alphaCounts[c] > 0)
                            tmpA[k] = (float)(alphaSums[c * 16 + k] / alphaCounts[c]);
                        else
                            tmpA[k] = 1f;
                    }

                    BlockBC1Encoder.EncodeBlock(tmpR, tmpG, tmpB, tmpA, hasPunchthrough, out uint w0, out uint w1);
                    dictWords[c * 2] = w0;
                    dictWords[c * 2 + 1] = w1;
                }

                // Phase 7: Boundary-Aware VQ Assignment against exact BC1-decoded dictionary entries
                // Suppresses 4x4 block-boundary step discontinuities while preserving true source edges!
                if (boundaryContinuityWeight > 1e-5f && actualDictSize > 1)
                {
                    RefineBoundaryAwareAssignment(
                        img1024, img512, tileLevel,
                        dictWords, actualDictSize,
                        blockToDict, blockSym,
                        useD4Symmetry, hasPunchthrough,
                        boundaryContinuityWeight);
                }

                long totalBits = (long)totalBlocks * bitsPerIndex;
                packedIndexWords = new uint[(int)((totalBits + 31L) / 32L) + 1];
                for (int b = 0; b < totalBlocks; b++)
                {
                    uint code = (uint)blockToDict[b];
                    if (useD4Symmetry)
                        code |= ((uint)blockSym[b] << dictIndexBits);
                    long bitPos = (long)b * bitsPerIndex;
                    int wIdx = (int)(bitPos >> 5);
                    int bOff = (int)(bitPos & 31L);
                    packedIndexWords[wIdx] |= (code << bOff);
                    if (bOff + bitsPerIndex > 32)
                        packedIndexWords[wIdx + 1] |= (code >> (32 - bOff));
                }
            }

            // Optional 4-bit smooth alpha plane
            uint[] alphaWords = null;
            if (hasSmoothAlpha)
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

            int finalHdrU4 = (tileHeaders.Length + 3) / 4;
            int finalDictU4 = (dictWords.Length + 3) / 4;
            int finalIdxU4 = (packedIndexWords.Length + 3) / 4;
            int finalAlphaU4 = alphaWords != null ? (alphaWords.Length + 3) / 4 : 0;
            int totalU4 = finalHdrU4 + finalDictU4 + finalIdxU4 + finalAlphaU4;

            sw.Stop();
            return new AdaptiveVqBc1Result
            {
                Width = NativeResolution,
                Height = NativeResolution,
                TileGrid = TileGrid,
                DictSize = actualDictSize,
                DictIndexBits = dictIndexBits,
                BitsPerIndex = bitsPerIndex,
                UseD4Symmetry = useD4Symmetry,
                HasPunchthroughAlpha = hasPunchthrough,
                HasSmoothAlpha = hasSmoothAlpha,
                AlphaWidth = alphaW,
                AlphaHeight = alphaH,
                UvCrop = crop,
                TileHeaderWords = tileHeaders,
                DictBlockWords = dictWords,
                PackedIndexWords = packedIndexWords,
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

        public static Float4 FetchUvPoint(AdaptiveVqBc1Result data, float ru, float rv, out int outLevel)
        {
            ru = Clamp01(ru);
            rv = Clamp01(rv);
            int tx = ClampInt((int)Math.Floor(ru * TileGrid), 0, TileGrid - 1);
            int ty = ClampInt((int)Math.Floor(rv * TileGrid), 0, TileGrid - 1);
            uint hdr = data.TileHeaderWords[ty * TileGrid + tx];
            int lvl = (int)(hdr >> 30);
            outLevel = lvl;

            Float4 col;
            if (lvl == 0)
            {
                col = UnpackSolidRgb888A6(hdr);
            }
            else
            {
                uint baseBlk = hdr & 0x3FFFFFFFu;
                float localU = Clamp01(ru * TileGrid - tx);
                float localV = Clamp01(rv * TileGrid - ty);
                int tileRes = (lvl == 2) ? 32 : 16;
                int blocksPerSide = (lvl == 2) ? 8 : 4;
                int px = ClampInt((int)Math.Floor(localU * tileRes), 0, tileRes - 1);
                int py = ClampInt((int)Math.Floor(localV * tileRes), 0, tileRes - 1);
                uint bIdx = baseBlk + (uint)((py >> 2) * blocksPerSide + (px >> 2));

                int bitPos = (int)bIdx * data.BitsPerIndex;
                int wIdx = bitPos >> 5;
                int bOff = bitPos & 31;
                uint mask = (1u << data.BitsPerIndex) - 1u;
                uint code = data.PackedIndexWords[wIdx] >> bOff;
                if (bOff + data.BitsPerIndex > 32 && wIdx + 1 < data.PackedIndexWords.Length)
                    code |= data.PackedIndexWords[wIdx + 1] << (32 - bOff);
                code &= mask;

                int lx = px & 3;
                int ly = py & 3;
                uint dictIdx;
                if (data.UseD4Symmetry)
                {
                    int dBits = data.DictIndexBits > 0 ? data.DictIndexBits : (data.BitsPerIndex - 3);
                    dictIdx = code & ((1u << dBits) - 1u);
                    uint sym = (code >> dBits) & 7u;
                    int sx = ((sym & 1u) != 0u) ? (3 - lx) : lx;
                    int sy = ((sym & 2u) != 0u) ? (3 - ly) : ly;
                    if ((sym & 4u) != 0u) { int t = sx; sx = sy; sy = t; }
                    lx = sx;
                    ly = sy;
                }
                else
                {
                    dictIdx = code;
                }
                if (dictIdx >= (uint)data.DictSize) dictIdx = 0u;

                col = BlockBC1Encoder.DecodeBlockTexel(
                    data.DictBlockWords[dictIdx * 2],
                    data.DictBlockWords[dictIdx * 2 + 1],
                    lx, ly);
            }

            if (data.HasSmoothAlpha && data.AlphaWords != null)
            {
                float alpha = SampleMask4BitBilinear(data.AlphaWords, data.AlphaWidth, data.AlphaHeight, ru, rv);
                col = new Float4(col.X, col.Y, col.Z, alpha);
            }
            return col;
        }

        public static Float4 Evaluate(AdaptiveVqBc1Result data, float u, float v, bool bilinear = true)
        {
            Float2 ruv = data.UvCrop.RemapUv(u, v);
            Float4 center = FetchUvPoint(data, ruv.X, ruv.Y, out int lvl);
            if (!bilinear) return center;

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
            float u1 = (x0 + 1.5f) * invRes;
            float v1 = (y0 + 1.5f) * invRes;

            Float4 c00 = FetchUvPoint(data, u0, v0, out _);
            Float4 c10 = FetchUvPoint(data, u1, v0, out _);
            Float4 c01 = FetchUvPoint(data, u0, v1, out _);
            Float4 c11 = FetchUvPoint(data, u1, v1, out _);

            float w00 = (1f - tx) * (1f - ty);
            float w10 = tx * (1f - ty);
            float w01 = (1f - tx) * ty;
            float w11 = tx * ty;

            return new Float4(
                c00.X * w00 + c10.X * w10 + c01.X * w01 + c11.X * w11,
                c00.Y * w00 + c10.Y * w10 + c01.Y * w01 + c11.Y * w11,
                c00.Z * w00 + c10.Z * w10 + c01.Z * w01 + c11.Z * w11,
                c00.W * w00 + c10.W * w10 + c01.W * w01 + c11.W * w11);
        }

        public static RgbaImage Decode(AdaptiveVqBc1Result data, int width, int height, bool bilinear = true)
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

        private static bool TriangleIntersectsAabb(
            Float2 p0, Float2 p1, Float2 p2,
            float minX, float minY, float maxX, float maxY)
        {
            // Fast AABB rejection
            float tMinX = Math.Min(p0.X, Math.Min(p1.X, p2.X));
            float tMaxX = Math.Max(p0.X, Math.Max(p1.X, p2.X));
            float tMinY = Math.Min(p0.Y, Math.Min(p1.Y, p2.Y));
            float tMaxY = Math.Max(p0.Y, Math.Max(p1.Y, p2.Y));
            if (tMaxX < minX || tMinX > maxX || tMaxY < minY || tMinY > maxY) return false;

            // Any vertex inside AABB?
            if (PointInAabb(p0, minX, minY, maxX, maxY) ||
                PointInAabb(p1, minX, minY, maxX, maxY) ||
                PointInAabb(p2, minX, minY, maxX, maxY))
                return true;

            // Any AABB corner inside triangle?
            if (PointInTriangle(minX, minY, p0, p1, p2) ||
                PointInTriangle(maxX, minY, p0, p1, p2) ||
                PointInTriangle(minX, maxY, p0, p1, p2) ||
                PointInTriangle(maxX, maxY, p0, p1, p2))
                return true;

            // Any triangle edge intersects any AABB edge?
            return SegmentIntersectsAabb(p0, p1, minX, minY, maxX, maxY) ||
                   SegmentIntersectsAabb(p1, p2, minX, minY, maxX, maxY) ||
                   SegmentIntersectsAabb(p2, p0, minX, minY, maxX, maxY);
        }

        private static bool PointInAabb(Float2 p, float minX, float minY, float maxX, float maxY)
            => p.X >= minX && p.X <= maxX && p.Y >= minY && p.Y <= maxY;

        private static bool PointInTriangle(float px, float py, Float2 a, Float2 b, Float2 c)
        {
            float d1 = (px - b.X) * (a.Y - b.Y) - (a.X - b.X) * (py - b.Y);
            float d2 = (px - c.X) * (b.Y - c.Y) - (b.X - c.X) * (py - c.Y);
            float d3 = (px - a.X) * (c.Y - a.Y) - (c.X - a.X) * (py - a.Y);
            bool hasNeg = (d1 < 0f) || (d2 < 0f) || (d3 < 0f);
            bool hasPos = (d1 > 0f) || (d2 > 0f) || (d3 > 0f);
            return !(hasNeg && hasPos);
        }

        private static bool SegmentIntersectsAabb(Float2 a, Float2 b, float minX, float minY, float maxX, float maxY)
        {
            float dx = b.X - a.X;
            float dy = b.Y - a.Y;
            float t0 = 0f, t1 = 1f;
            if (!ClipEdge(-dx, a.X - minX, ref t0, ref t1)) return false;
            if (!ClipEdge(dx, maxX - a.X, ref t0, ref t1)) return false;
            if (!ClipEdge(-dy, a.Y - minY, ref t0, ref t1)) return false;
            if (!ClipEdge(dy, maxY - a.Y, ref t0, ref t1)) return false;
            return t0 <= t1;
        }

        private static bool ClipEdge(float p, float q, ref float t0, ref float t1)
        {
            if (Math.Abs(p) < 1e-10f) return q >= 0f;
            float r = q / p;
            if (p < 0f) { if (r > t1) return false; if (r > t0) t0 = r; }
            else { if (r < t0) return false; if (r < t1) t1 = r; }
            return true;
        }

        private static Cluster CreateCluster(List<int> members, float[] blockRgb)
        {
            var centroid = new float[48];
            int count = members.Count;
            if (count == 0) return new Cluster { Members = members, Centroid = centroid, TotalSse = 0.0 };

            for (int m = 0; m < count; m++)
            {
                int off = members[m] * 48;
                for (int d = 0; d < 48; d++) centroid[d] += blockRgb[off + d];
            }
            float inv = 1f / count;
            for (int d = 0; d < 48; d++) centroid[d] *= inv;

            double sse = 0.0;
            for (int m = 0; m < count; m++)
            {
                sse += Dist48(blockRgb, members[m] * 48, centroid);
            }
            return new Cluster { Members = members, Centroid = centroid, TotalSse = sse };
        }

        private static byte ChooseCanonicalD4Symmetry(ReadOnlySpan<float> luma16)
        {
            byte bestSym = 0;
            float bestScore = float.NegativeInfinity;
            Span<float> trial = stackalloc float[16];
            for (int sym = 0; sym < 8; sym++)
            {
                for (int k = 0; k < 16; k++)
                    trial[YCoCgResidualEncoder.D4ForwardMap[sym, k]] = luma16[k];
                float q00 = trial[0] + trial[1] + trial[4] + trial[5];
                float q10 = trial[2] + trial[3] + trial[6] + trial[7];
                float q01 = trial[8] + trial[9] + trial[12] + trial[13];
                float score = q00 * 100f + q10 * 10f + q01 + (trial[0] * 0.1f + trial[1] * 0.03f - trial[15] * 0.01f);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestSym = (byte)sym;
                }
            }
            return bestSym;
        }

        private static void RefineBoundaryAwareAssignment(
            RgbaImage img1024,
            RgbaImage img512,
            byte[] tileLevel,
            uint[] dictWords,
            int dictSize,
            int[] blockToDict,
            byte[] blockSym,
            bool useD4Symmetry,
            bool hasPunchthrough,
            float boundaryWeight)
        {
            // Pre-decode exact BC1 dictionary entries & mean colors (takes < 0.2 ms)
            var dictRgb = new float[dictSize * 48];
            var dictMean = new float[dictSize * 3];
            var dictHasAlphaHole = hasPunchthrough ? new bool[dictSize] : null;

            for (int c = 0; c < dictSize; c++)
            {
                uint w0 = dictWords[c * 2];
                uint w1 = dictWords[c * 2 + 1];
                int off = c * 48;
                float sr = 0f, sg = 0f, sb = 0f;
                bool hasHole = false;
                for (int ly = 0; ly < 4; ly++)
                {
                    for (int lx = 0; lx < 4; lx++)
                    {
                        Float4 p = BlockBC1Encoder.DecodeBlockTexel(w0, w1, lx, ly);
                        int k = (ly * 4 + lx) * 3;
                        dictRgb[off + k] = p.X;
                        dictRgb[off + k + 1] = p.Y;
                        dictRgb[off + k + 2] = p.Z;
                        sr += p.X; sg += p.Y; sb += p.Z;
                        if (p.W < 0.5f) hasHole = true;
                    }
                }
                dictMean[c * 3] = sr * (1f / 16f);
                dictMean[c * 3 + 1] = sg * (1f / 16f);
                dictMean[c * 3 + 2] = sb * (1f / 16f);
                if (hasPunchthrough) dictHasAlphaHole[c] = hasHole;
            }

            // Spatial committed boundary caches (in tile-row order)
            // Store reconstructed bottom edge of previous tile row (32 tiles x 32 px x 3) and right edge of previous tile (32 px x 3)
            var prevTileRowBottom = new float[TileGrid * 32 * 3];
            var prevTileRowValid = new bool[TileGrid];
            var curTileRowBottom = new float[TileGrid * 32 * 3];
            var curTileRowValid = new bool[TileGrid];
            var prevTileRight = new float[32 * 3];
            bool prevTileRightValid = false;

            // Intra-tile committed block edges (max 8x8 blocks per tile)
            var intraBottom = new float[8 * 4 * 3];
            var intraRight = new float[4 * 3];

            const int TopK = 12;
            Span<int> topIdx = stackalloc int[TopK];
            Span<float> topDist = stackalloc float[TopK];
            Span<int> symCands = stackalloc int[4];
            Span<float> rawRgb = stackalloc float[48];
            Span<float> targetTop = stackalloc float[12];
            Span<float> targetLeft = stackalloc float[12];

            int blkCursor = 0;

            for (int ty = 0; ty < TileGrid; ty++)
            {
                Array.Clear(curTileRowValid, 0, TileGrid);
                prevTileRightValid = false;

                for (int tx = 0; tx < TileGrid; tx++)
                {
                    int tIdx = ty * TileGrid + tx;
                    byte lvl = tileLevel[tIdx];
                    if (lvl == 0)
                    {
                        prevTileRightValid = false;
                        continue;
                    }

                    RgbaImage src = (lvl == 2) ? img1024 : img512;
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
                            int curC = blockToDict[b];
                            byte curSym = useD4Symmetry ? blockSym[b] : (byte)0;

                            // Preserve exact punchthrough-alpha blocks without altering transparency mask
                            if (hasPunchthrough && dictHasAlphaHole[curC])
                            {
                                WriteCommittedBlockEdges(
                                    dictRgb, curC * 48, curSym, useD4Symmetry,
                                    bx, by, bps, tx, strideScale,
                                    intraBottom, intraRight, curTileRowBottom, prevTileRight);
                                continue;
                            }

                            // Read true source 4x4 RGB + block mean
                            float mbr = 0f, mbg = 0f, mbb = 0f;
                            int k = 0;
                            for (int ly = 0; ly < 4; ly++)
                            {
                                int py = tileOriginY + by * 4 + ly;
                                int rowOff = (py * srcRes + tileOriginX + bx * 4) * 4;
                                for (int lx = 0; lx < 4; lx++)
                                {
                                    int o = rowOff + lx * 4;
                                    float r = src.Pixels[o], g = src.Pixels[o + 1], bl = src.Pixels[o + 2];
                                    rawRgb[k * 3] = r; rawRgb[k * 3 + 1] = g; rawRgb[k * 3 + 2] = bl;
                                    mbr += r; mbg += g; mbb += bl;
                                    k++;
                                }
                            }
                            mbr *= (1f / 16f); mbg *= (1f / 16f); mbb *= (1f / 16f);

                            // Compute Poisson / gradient-domain target edges:
                            //   targetTop[x] = committedTopNeighbor[x] + (src(x,0) - srcTopNeighbor(x,3))
                            // Penalizes ONLY artificial block-boundary jumps while preserving true sharp edges!
                            bool hasTop = false;
                            int topPy = tileOriginY + by * 4 - 1;
                            if (by > 0 && topPy >= 0)
                            {
                                hasTop = true;
                                int rowOff = (topPy * srcRes + tileOriginX + bx * 4) * 4;
                                int ibOff = (bx * 4) * 3;
                                for (int lx = 0; lx < 4; lx++)
                                {
                                    int o = rowOff + lx * 4;
                                    targetTop[lx * 3] = intraBottom[ibOff + lx * 3] + (rawRgb[lx * 3] - src.Pixels[o]);
                                    targetTop[lx * 3 + 1] = intraBottom[ibOff + lx * 3 + 1] + (rawRgb[lx * 3 + 1] - src.Pixels[o + 1]);
                                    targetTop[lx * 3 + 2] = intraBottom[ibOff + lx * 3 + 2] + (rawRgb[lx * 3 + 2] - src.Pixels[o + 2]);
                                }
                            }
                            else if (by == 0 && ty > 0 && prevTileRowValid[tx] && topPy >= 0)
                            {
                                hasTop = true;
                                int rowOff = (topPy * srcRes + tileOriginX + bx * 4) * 4;
                                int tBase = tx * 32 * 3;
                                for (int lx = 0; lx < 4; lx++)
                                {
                                    int o = rowOff + lx * 4;
                                    int tPix = (bx * 4 + lx) * strideScale;
                                    targetTop[lx * 3] = prevTileRowBottom[tBase + tPix * 3] + (rawRgb[lx * 3] - src.Pixels[o]);
                                    targetTop[lx * 3 + 1] = prevTileRowBottom[tBase + tPix * 3 + 1] + (rawRgb[lx * 3 + 1] - src.Pixels[o + 1]);
                                    targetTop[lx * 3 + 2] = prevTileRowBottom[tBase + tPix * 3 + 2] + (rawRgb[lx * 3 + 2] - src.Pixels[o + 2]);
                                }
                            }

                            bool hasLeft = false;
                            int leftPx = tileOriginX + bx * 4 - 1;
                            if (bx > 0 && leftPx >= 0)
                            {
                                hasLeft = true;
                                for (int ly = 0; ly < 4; ly++)
                                {
                                    int o = ((tileOriginY + by * 4 + ly) * srcRes + leftPx) * 4;
                                    int rk = (ly * 4) * 3;
                                    targetLeft[ly * 3] = intraRight[ly * 3] + (rawRgb[rk] - src.Pixels[o]);
                                    targetLeft[ly * 3 + 1] = intraRight[ly * 3 + 1] + (rawRgb[rk + 1] - src.Pixels[o + 1]);
                                    targetLeft[ly * 3 + 2] = intraRight[ly * 3 + 2] + (rawRgb[rk + 2] - src.Pixels[o + 2]);
                                }
                            }
                            else if (bx == 0 && tx > 0 && prevTileRightValid && leftPx >= 0)
                            {
                                hasLeft = true;
                                for (int ly = 0; ly < 4; ly++)
                                {
                                    int o = ((tileOriginY + by * 4 + ly) * srcRes + leftPx) * 4;
                                    int tPix = (by * 4 + ly) * strideScale;
                                    int rk = (ly * 4) * 3;
                                    targetLeft[ly * 3] = prevTileRight[tPix * 3] + (rawRgb[rk] - src.Pixels[o]);
                                    targetLeft[ly * 3 + 1] = prevTileRight[tPix * 3 + 1] + (rawRgb[rk + 1] - src.Pixels[o + 1]);
                                    targetLeft[ly * 3 + 2] = prevTileRight[tPix * 3 + 2] + (rawRgb[rk + 2] - src.Pixels[o + 2]);
                                }
                            }

                            // Gather Top-K candidate dictionary entries by weighted mean-color distance
                            int foundK = 0;
                            float worstTopD = float.MaxValue;
                            int worstTopSlot = 0;

                            for (int c = 0; c < dictSize; c++)
                            {
                                if (hasPunchthrough && dictHasAlphaHole[c]) continue;
                                float dmr = mbr - dictMean[c * 3];
                                float dmg = mbg - dictMean[c * 3 + 1];
                                float dmb = mbb - dictMean[c * 3 + 2];
                                float dm = WeightR * dmr * dmr + WeightG * dmg * dmg + WeightB * dmb * dmb;
                                if (foundK < TopK)
                                {
                                    topIdx[foundK] = c;
                                    topDist[foundK] = dm;
                                    foundK++;
                                    if (foundK == TopK)
                                    {
                                        worstTopD = topDist[0]; worstTopSlot = 0;
                                        for (int j = 1; j < TopK; j++)
                                            if (topDist[j] > worstTopD) { worstTopD = topDist[j]; worstTopSlot = j; }
                                    }
                                }
                                else if (dm < worstTopD)
                                {
                                    topIdx[worstTopSlot] = c;
                                    topDist[worstTopSlot] = dm;
                                    worstTopD = topDist[0]; worstTopSlot = 0;
                                    for (int j = 1; j < TopK; j++)
                                        if (topDist[j] > worstTopD) { worstTopD = topDist[j]; worstTopSlot = j; }
                                }
                            }

                            // Ensure current assigned entry is always tested
                            bool curIncluded = false;
                            for (int j = 0; j < foundK; j++)
                                if (topIdx[j] == curC) { curIncluded = true; break; }
                            if (!curIncluded && foundK > 0) topIdx[worstTopSlot] = curC;

                            // Evaluate exact BC1 block MSE + boundary continuity cost over Top-K candidates
                            int bestC = curC;
                            byte bestSym = curSym;
                            float bestCost = EvaluateBc1CandidateCost(
                                rawRgb, dictRgb, curC * 48, curSym, useD4Symmetry,
                                hasTop, targetTop, hasLeft, targetLeft, boundaryWeight);

                            // Track top 4 lowest-MSE candidates to also test all 8 D4 symmetries (aligns diagonal strands across seams!)
                            int bestMse0 = curC, bestMse1 = -1, bestMse2 = -1, bestMse3 = -1;
                            float mse0 = bestCost, mse1 = float.MaxValue, mse2 = float.MaxValue, mse3 = float.MaxValue;

                            for (int j = 0; j < foundK; j++)
                            {
                                int c = topIdx[j];
                                if (c == curC) continue;
                                float cost = EvaluateBc1CandidateCost(
                                    rawRgb, dictRgb, c * 48, curSym, useD4Symmetry,
                                    hasTop, targetTop, hasLeft, targetLeft, boundaryWeight);
                                if (cost < bestCost)
                                {
                                    bestCost = cost;
                                    bestC = c;
                                    bestSym = curSym;
                                }
                                if (cost < mse0) { mse3 = mse2; bestMse3 = bestMse2; mse2 = mse1; bestMse2 = bestMse1; mse1 = mse0; bestMse1 = bestMse0; mse0 = cost; bestMse0 = c; }
                                else if (cost < mse1) { mse3 = mse2; bestMse3 = bestMse2; mse2 = mse1; bestMse2 = bestMse1; mse1 = cost; bestMse1 = c; }
                                else if (cost < mse2) { mse3 = mse2; bestMse3 = bestMse2; mse2 = cost; bestMse2 = c; }
                                else if (cost < mse3) { mse3 = cost; bestMse3 = c; }
                            }

                            if (useD4Symmetry)
                            {
                                symCands[0] = bestMse0; symCands[1] = bestMse1; symCands[2] = bestMse2; symCands[3] = bestMse3;
                                for (int si = 0; si < 4; si++)
                                {
                                    int c = symCands[si];
                                    if (c < 0) continue;
                                    for (byte sym = 0; sym < 8; sym++)
                                    {
                                        if (sym == curSym) continue;
                                        float cost = EvaluateBc1CandidateCost(
                                            rawRgb, dictRgb, c * 48, sym, true,
                                            hasTop, targetTop, hasLeft, targetLeft, boundaryWeight);
                                        if (cost < bestCost)
                                        {
                                            bestCost = cost;
                                            bestC = c;
                                            bestSym = sym;
                                        }
                                    }
                                }
                            }

                            blockToDict[b] = bestC;
                            if (useD4Symmetry) blockSym[b] = bestSym;

                            WriteCommittedBlockEdges(
                                dictRgb, bestC * 48, bestSym, useD4Symmetry,
                                bx, by, bps, tx, strideScale,
                                intraBottom, intraRight, curTileRowBottom, prevTileRight);
                        }
                    }

                    curTileRowValid[tx] = true;
                    prevTileRightValid = true;
                }

                // Swap tile-row bottom edge caches
                var tmpArr = prevTileRowBottom; prevTileRowBottom = curTileRowBottom; curTileRowBottom = tmpArr;
                var tmpVal = prevTileRowValid; prevTileRowValid = curTileRowValid; curTileRowValid = tmpVal;
            }
        }

        private static float EvaluateBc1CandidateCost(
            ReadOnlySpan<float> rawRgb,
            float[] dictRgb,
            int dOff,
            byte sym,
            bool useD4,
            bool hasTop,
            ReadOnlySpan<float> targetTop,
            bool hasLeft,
            ReadOnlySpan<float> targetLeft,
            float boundaryWeight)
        {
            float sse = 0f;
            for (int pk = 0; pk < 16; pk++)
            {
                int ck = useD4 ? YCoCgResidualEncoder.D4ForwardMap[sym, pk] : pk;
                float dr = rawRgb[pk * 3] - dictRgb[dOff + ck * 3];
                float dg = rawRgb[pk * 3 + 1] - dictRgb[dOff + ck * 3 + 1];
                float db = rawRgb[pk * 3 + 2] - dictRgb[dOff + ck * 3 + 2];
                sse += WeightR * dr * dr + WeightG * dg * dg + WeightB * db * db;
            }

            float bErr = 0f;
            if (hasTop)
            {
                for (int lx = 0; lx < 4; lx++)
                {
                    int ck = useD4 ? YCoCgResidualEncoder.D4ForwardMap[sym, lx] : lx;
                    float dr = dictRgb[dOff + ck * 3] - targetTop[lx * 3];
                    float dg = dictRgb[dOff + ck * 3 + 1] - targetTop[lx * 3 + 1];
                    float db = dictRgb[dOff + ck * 3 + 2] - targetTop[lx * 3 + 2];
                    bErr += WeightR * dr * dr + WeightG * dg * dg + WeightB * db * db;
                }
            }
            if (hasLeft)
            {
                for (int ly = 0; ly < 4; ly++)
                {
                    int pk = ly * 4;
                    int ck = useD4 ? YCoCgResidualEncoder.D4ForwardMap[sym, pk] : pk;
                    float dr = dictRgb[dOff + ck * 3] - targetLeft[ly * 3];
                    float dg = dictRgb[dOff + ck * 3 + 1] - targetLeft[ly * 3 + 1];
                    float db = dictRgb[dOff + ck * 3 + 2] - targetLeft[ly * 3 + 2];
                    bErr += WeightR * dr * dr + WeightG * dg * dg + WeightB * db * db;
                }
            }

            return sse + boundaryWeight * bErr;
        }

        private static void WriteCommittedBlockEdges(
            float[] dictRgb, int dOff, byte sym, bool useD4,
            int bx, int by, int bps, int tx, int strideScale,
            float[] intraBottom, float[] intraRight,
            float[] curTileRowBottom, float[] prevTileRight)
        {
            int ibOff = (bx * 4) * 3;
            for (int lx = 0; lx < 4; lx++)
            {
                int ck = useD4 ? YCoCgResidualEncoder.D4ForwardMap[sym, 12 + lx] : (12 + lx);
                float r = dictRgb[dOff + ck * 3];
                float g = dictRgb[dOff + ck * 3 + 1];
                float b = dictRgb[dOff + ck * 3 + 2];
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
                        curTileRowBottom[p] = r;
                        curTileRowBottom[p + 1] = g;
                        curTileRowBottom[p + 2] = b;
                    }
                }
            }

            for (int ly = 0; ly < 4; ly++)
            {
                int ck = useD4 ? YCoCgResidualEncoder.D4ForwardMap[sym, ly * 4 + 3] : (ly * 4 + 3);
                float r = dictRgb[dOff + ck * 3];
                float g = dictRgb[dOff + ck * 3 + 1];
                float b = dictRgb[dOff + ck * 3 + 2];
                intraRight[ly * 3] = r;
                intraRight[ly * 3 + 1] = g;
                intraRight[ly * 3 + 2] = b;

                if (bx == bps - 1)
                {
                    int p0 = (by * 4 + ly) * strideScale;
                    for (int s = 0; s < strideScale; s++)
                    {
                        int p = (p0 + s) * 3;
                        prevTileRight[p] = r;
                        prevTileRight[p + 1] = g;
                        prevTileRight[p + 2] = b;
                    }
                }
            }
        }

        private static void RefineGlobalLbg(
            float[] blockRgb,
            int totalBlocks,
            float[][] centroids,
            int[] blockToDict,
            int maxIters,
            double maxTimeMs)
        {
            int kCount = centroids.Length;
            if (kCount <= 1 || totalBlocks <= kCount) return;

            var sw = Stopwatch.StartNew();
            var meanB = new float[totalBlocks * 3];
            for (int b = 0; b < totalBlocks; b++)
            {
                int off = b * 48;
                float sr = 0f, sg = 0f, sb = 0f;
                for (int k = 0; k < 16; k++)
                {
                    sr += blockRgb[off + k * 3];
                    sg += blockRgb[off + k * 3 + 1];
                    sb += blockRgb[off + k * 3 + 2];
                }
                meanB[b * 3] = sr * (1f / 16f);
                meanB[b * 3 + 1] = sg * (1f / 16f);
                meanB[b * 3 + 2] = sb * (1f / 16f);
            }

            var meanC = new float[kCount * 3];
            var accum = new double[kCount * 48];
            var counts = new int[kCount];

            for (int it = 0; it < maxIters; it++)
            {
                if (sw.Elapsed.TotalMilliseconds > maxTimeMs) break;

                for (int c = 0; c < kCount; c++)
                {
                    float[] cen = centroids[c];
                    float sr = 0f, sg = 0f, sb = 0f;
                    for (int k = 0; k < 16; k++)
                    {
                        sr += cen[k * 3];
                        sg += cen[k * 3 + 1];
                        sb += cen[k * 3 + 2];
                    }
                    meanC[c * 3] = sr * (1f / 16f);
                    meanC[c * 3 + 1] = sg * (1f / 16f);
                    meanC[c * 3 + 2] = sb * (1f / 16f);
                }

                Array.Clear(accum, 0, accum.Length);
                Array.Clear(counts, 0, counts.Length);
                int changed = 0;

                for (int b = 0; b < totalBlocks; b++)
                {
                    int off = b * 48;
                    float mbr = meanB[b * 3], mbg = meanB[b * 3 + 1], mbb = meanB[b * 3 + 2];
                    int bestC = blockToDict[b];
                    float bestD = Dist48(blockRgb, off, centroids[bestC]);

                    for (int c = 0; c < kCount; c++)
                    {
                        float dmr = mbr - meanC[c * 3];
                        float dmg = mbg - meanC[c * 3 + 1];
                        float dmb = mbb - meanC[c * 3 + 2];
                        // Exact weighted Jensen lower bound: 16 * sum(w_ch * (meanB - meanC)^2) <= Dist48(B, C)
                        float lb = 16f * (WeightR * dmr * dmr + WeightG * dmg * dmg + WeightB * dmb * dmb);
                        if (lb >= bestD) continue;

                        float d = Dist48(blockRgb, off, centroids[c]);
                        if (d < bestD) { bestD = d; bestC = c; }
                    }

                    if (bestC != blockToDict[b]) { blockToDict[b] = bestC; changed++; }
                    counts[bestC]++;
                    int cOff = bestC * 48;
                    for (int d = 0; d < 48; d++) accum[cOff + d] += blockRgb[off + d];
                }

                for (int c = 0; c < kCount; c++)
                {
                    if (counts[c] > 0)
                    {
                        float inv = 1f / counts[c];
                        int cOff = c * 48;
                        float[] cen = centroids[c];
                        for (int d = 0; d < 48; d++) cen[d] = (float)(accum[cOff + d] * inv);
                    }
                }

                if (changed == 0) break;
            }
        }

        private static bool SplitCluster(Cluster target, float[] blockRgb, out Cluster left, out Cluster right)
        {
            List<int> members = target.Members;
            int n = members.Count;
            float[] cen = target.Centroid;

            int seedA = members[0];
            float bestDA = -1f;
            for (int i = 0; i < n; i++)
            {
                float d = Dist48(blockRgb, members[i] * 48, cen);
                if (d > bestDA) { bestDA = d; seedA = members[i]; }
            }
            if (bestDA < 1e-8f) { left = right = null; return false; }

            int offA = seedA * 48;
            int seedB = seedA;
            float bestDB = -1f;
            for (int i = 0; i < n; i++)
            {
                float d = Dist48(blockRgb, members[i] * 48, blockRgb, offA);
                if (d > bestDB) { bestDB = d; seedB = members[i]; }
            }
            if (bestDB < 1e-8f) { left = right = null; return false; }

            var cA = new float[48];
            var cB = new float[48];
            Array.Copy(blockRgb, seedA * 48, cA, 0, 48);
            Array.Copy(blockRgb, seedB * 48, cB, 0, 48);

            var listA = new List<int>(n / 2 + 1);
            var listB = new List<int>(n / 2 + 1);

            for (int iter = 0; iter < 2; iter++)
            {
                listA.Clear();
                listB.Clear();
                for (int i = 0; i < n; i++)
                {
                    int b = members[i];
                    float dA = Dist48(blockRgb, b * 48, cA);
                    float dB = Dist48(blockRgb, b * 48, cB);
                    if (dA <= dB) listA.Add(b);
                    else listB.Add(b);
                }
                if (listA.Count == 0 || listB.Count == 0) { left = right = null; return false; }
                if (iter == 0)
                {
                    ComputeMean48(listA, blockRgb, cA);
                    ComputeMean48(listB, blockRgb, cB);
                }
            }

            left = CreateCluster(listA, blockRgb);
            right = CreateCluster(listB, blockRgb);
            return true;
        }

        private static void ComputeMean48(List<int> members, float[] blockRgb, float[] dst)
        {
            Array.Clear(dst, 0, 48);
            for (int i = 0; i < members.Count; i++)
            {
                int off = members[i] * 48;
                for (int d = 0; d < 48; d++) dst[d] += blockRgb[off + d];
            }
            float inv = 1f / members.Count;
            for (int d = 0; d < 48; d++) dst[d] *= inv;
        }

        private static float Dist48(float[] a, int offA, float[] b)
        {
            float sum = 0f;
            for (int k = 0; k < 48; k += 3)
            {
                float dr = a[offA + k] - b[k];
                float dg = a[offA + k + 1] - b[k + 1];
                float db = a[offA + k + 2] - b[k + 2];
                sum += WeightR * dr * dr + WeightG * dg * dg + WeightB * db * db;
            }
            return sum;
        }

        private static float Dist48(float[] a, int offA, float[] b, int offB)
        {
            float sum = 0f;
            for (int k = 0; k < 48; k += 3)
            {
                float dr = a[offA + k] - b[offB + k];
                float dg = a[offA + k + 1] - b[offB + k + 1];
                float db = a[offA + k + 2] - b[offB + k + 2];
                sum += WeightR * dr * dr + WeightG * dg * dg + WeightB * db * db;
            }
            return sum;
        }

        private static float SampleMask4BitBilinear(uint[] words, int width, int height, float u, float v)
        {
            float fx = u * width - 0.5f;
            float fy = v * height - 0.5f;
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
    }
}
