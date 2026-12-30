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
        public int Level3TileCount;
        public int TotalBlocks;
        public int TotalUint4s;
        public int TotalConstantBytes;
        public bool WasBudgetConstrained;
        public string ContentHash;
        public double EncodeTimeMs;

        public double Level3PercentOfActive => ActiveTileCount > 0 ? 100.0 * Level3TileCount / ActiveTileCount : 0.0;
        public double Level3PercentOfTotal => (TileGrid * TileGrid) > 0 ? 100.0 * Level3TileCount / (TileGrid * TileGrid) : 0.0;
        public double Level2PercentOfActive => ActiveTileCount > 0 ? 100.0 * Level2TileCount / ActiveTileCount : 0.0;
        public double Level2PercentOfTotal => (TileGrid * TileGrid) > 0 ? 100.0 * Level2TileCount / (TileGrid * TileGrid) : 0.0;
        public double Level1PercentOfTotal => (TileGrid * TileGrid) > 0 ? 100.0 * Level1TileCount / (TileGrid * TileGrid) : 0.0;
        public double Level0PercentOfTotal => (TileGrid * TileGrid) > 0 ? 100.0 * Level0TileCount / (TileGrid * TileGrid) : 0.0;

        public string BuildLevelSummary()
        {
            if (Level3TileCount > 0)
            {
                return $"L3(2048px)={Level3PercentOfTotal:F0}%({Level3TileCount}) / L2(1024px)={Level2PercentOfTotal:F0}%({Level2TileCount}) / L1(512px)={Level1PercentOfTotal:F0}%({Level1TileCount}) / L0(Solid)={Level0PercentOfTotal:F0}%({Level0TileCount})";
            }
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
        public const int MaxNativeResolution = 2048;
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
        private static readonly float SqrtWeightR = (float)Math.Sqrt(WeightR);
        private static readonly float SqrtWeightG = (float)Math.Sqrt(WeightG);
        private static readonly float SqrtWeightB = (float)Math.Sqrt(WeightB);
        private static readonly float InvSqrtWeightR = 1f / SqrtWeightR;
        private static readonly float InvSqrtWeightG = 1f / SqrtWeightG;
        private static readonly float InvSqrtWeightB = 1f / SqrtWeightB;
        private const float InvSqrt3 = 0.577350269f;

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

        private struct ClusterSlice
        {
            public int Start;
            public int Count;
            public int CentroidIdx;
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
            bool allowExtendedBudget = false,
            int maxNativeResolution = NativeResolution,
            ITexZeroGpuAccelerator gpuAccelerator = null)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            var sw = Stopwatch.StartNew();

            UvCropRect crop = uvCrop ?? UvCropRect.Full;
            int hardCap = allowExtendedBudget ? ExtendedMaxConstantBytes : HardMaxConstantBytes;
            int budgetBytes = Math.Min(Math.Max(8192, maxConstantBytes), hardCap);
            int budgetUint4s = budgetBytes / 16;
            bool isExtended = allowExtendedBudget && budgetBytes > HardMaxConstantBytes;
            bool enableL3 = allowExtendedBudget && maxNativeResolution >= MaxNativeResolution &&
                            (image.Width > NativeResolution || image.Height > NativeResolution);
            int workRes = enableL3 ? MaxNativeResolution : NativeResolution;
            int workTilePixels = workRes / TileGrid; // 64 for 2048px, 32 for 1024px

            ImageAnalysisMetrics metrics = ImageAnalyzer.Analyze(image);
            bool hasSmoothAlpha = (metrics.HasVaryingAlpha && !metrics.IsBinaryAlpha)
                               || (!metrics.HasVaryingAlpha && metrics.HasNonOpaqueAlpha);
            bool hasPunchthrough = metrics.HasVaryingAlpha && metrics.IsBinaryAlpha;

            RgbaImage img2048 = enableL3 ? image.CropAndResizeBilinear(crop, MaxNativeResolution, MaxNativeResolution) : null;
            RgbaImage img1024 = enableL3 ? img2048.ResizeBilinear(NativeResolution, NativeResolution) : image.CropAndResizeBilinear(crop, NativeResolution, NativeResolution);
            RgbaImage img512 = img1024.ResizeBilinear(512, 512);
            float[] pix2048 = img2048 != null ? img2048.Pixels : null;
            float[] pix1024 = img1024.Pixels;
            float[] pix512 = img512.Pixels;

            // Step 1: Analyze all 1024 macro-tiles (32x32 or 64x64 px each) for activity, solid-ness, variance, 512->1024 & 1024->2048 detail loss
            var isActive = new bool[TileCount];
            var tileMean = new Float4[TileCount];
            var tileSolidSse = new double[TileCount];
            var tileDetailLoss512 = new double[TileCount];
            var tileDetailLoss1024 = enableL3 ? new double[TileCount] : null;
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

                    if (enableL3)
                    {
                        double sumR = 0, sumG = 0, sumB = 0, sumA = 0;
                        int baseY2 = ty * 64, baseX2 = tx * 64;
                        for (int ly = 0; ly < 64; ly++)
                        {
                            int rowOff = ((baseY2 + ly) * 2048 + baseX2) * 4;
                            for (int lx = 0; lx < 64; lx++)
                            {
                                int o = rowOff + lx * 4;
                                sumR += pix2048[o]; sumG += pix2048[o + 1]; sumB += pix2048[o + 2]; sumA += pix2048[o + 3];
                            }
                        }
                        const float invN2 = 1f / (64f * 64f);
                        float mr = (float)(sumR * invN2), mg = (float)(sumG * invN2), mb = (float)(sumB * invN2), ma = (float)(sumA * invN2);
                        tileMean[tIdx] = new Float4(mr, mg, mb, ma);

                        if (!active) { isSolidTile[tIdx] = true; continue; }

                        float maxDev = 0f;
                        double solidSse = 0.0;
                        double loss1024 = 0.0;
                        for (int ly = 0; ly < 64; ly++)
                        {
                            int py = baseY2 + ly;
                            int rowOff = (py * 2048 + baseX2) * 4;
                            int hy0 = py >> 1;
                            int hy1 = (py & 1) == 0 ? ((hy0 - 1) & 1023) : ((hy0 + 1) & 1023);
                            int hRow0 = hy0 * 1024 * 4;
                            int hRow1 = hy1 * 1024 * 4;
                            for (int lx = 0; lx < 64; lx++)
                            {
                                int px = baseX2 + lx;
                                int o = rowOff + lx * 4;
                                float r = pix2048[o], g = pix2048[o + 1], b = pix2048[o + 2], a = pix2048[o + 3];
                                float dr = r - mr, dg = g - mg, db = b - mb, da = a - ma;
                                solidSse += dr * dr + dg * dg + db * db + (hasPunchthrough ? da * da : 0f);
                                float md = Math.Max(Math.Max(Math.Abs(dr), Math.Abs(dg)), Math.Max(Math.Abs(db), hasPunchthrough ? Math.Abs(da) : 0f));
                                if (md > maxDev) maxDev = md;

                                int hx0 = px >> 1;
                                int hx1 = (px & 1) == 0 ? ((hx0 - 1) & 1023) : ((hx0 + 1) & 1023);
                                int o00 = hRow0 + hx0 * 4, o10 = hRow0 + hx1 * 4;
                                int o01 = hRow1 + hx0 * 4, o11 = hRow1 + hx1 * 4;
                                float ur = pix1024[o00] * 0.5625f + (pix1024[o10] + pix1024[o01]) * 0.1875f + pix1024[o11] * 0.0625f;
                                float ug = pix1024[o00 + 1] * 0.5625f + (pix1024[o10 + 1] + pix1024[o01 + 1]) * 0.1875f + pix1024[o11 + 1] * 0.0625f;
                                float ub = pix1024[o00 + 2] * 0.5625f + (pix1024[o10 + 2] + pix1024[o01 + 2]) * 0.1875f + pix1024[o11 + 2] * 0.0625f;
                                float er = r - ur, eg = g - ug, eb = b - ub;
                                float ea = hasPunchthrough
                                    ? (a - (pix1024[o00 + 3] * 0.5625f + (pix1024[o10 + 3] + pix1024[o01 + 3]) * 0.1875f + pix1024[o11 + 3] * 0.0625f))
                                    : 0f;
                                loss1024 += er * er + eg * eg + eb * eb + ea * ea;
                            }
                        }

                        // 512->1024 detail loss scaled x4 to match 2048px area units!
                        double loss512 = 0.0;
                        int baseY1 = ty * 32, baseX1 = tx * 32;
                        for (int ly = 0; ly < 32; ly++)
                        {
                            int py = baseY1 + ly;
                            int rowOff = (py * 1024 + baseX1) * 4;
                            int hy0 = py >> 1;
                            int hy1 = (py & 1) == 0 ? ((hy0 - 1) & 511) : ((hy0 + 1) & 511);
                            int hRow0 = hy0 * 512 * 4;
                            int hRow1 = hy1 * 512 * 4;
                            for (int lx = 0; lx < 32; lx++)
                            {
                                int px = baseX1 + lx;
                                int o = rowOff + lx * 4;
                                float r = pix1024[o], g = pix1024[o + 1], b = pix1024[o + 2], a = pix1024[o + 3];
                                int hx0 = px >> 1;
                                int hx1 = (px & 1) == 0 ? ((hx0 - 1) & 511) : ((hx0 + 1) & 511);
                                int o00 = hRow0 + hx0 * 4, o10 = hRow0 + hx1 * 4;
                                int o01 = hRow1 + hx0 * 4, o11 = hRow1 + hx1 * 4;
                                float ur = pix512[o00] * 0.5625f + (pix512[o10] + pix512[o01]) * 0.1875f + pix512[o11] * 0.0625f;
                                float ug = pix512[o00 + 1] * 0.5625f + (pix512[o10 + 1] + pix512[o01 + 1]) * 0.1875f + pix512[o11 + 1] * 0.0625f;
                                float ub = pix512[o00 + 2] * 0.5625f + (pix512[o10 + 2] + pix512[o01 + 2]) * 0.1875f + pix512[o11 + 2] * 0.0625f;
                                float er = r - ur, eg = g - ug, eb = b - ub;
                                float ea = hasPunchthrough
                                    ? (a - (pix512[o00 + 3] * 0.5625f + (pix512[o10 + 3] + pix512[o01 + 3]) * 0.1875f + pix512[o11 + 3] * 0.0625f))
                                    : 0f;
                                loss512 += er * er + eg * eg + eb * eb + ea * ea;
                            }
                        }

                        tileSolidSse[tIdx] = solidSse;
                        tileDetailLoss512[tIdx] = loss512 * 4.0;
                        tileDetailLoss1024[tIdx] = loss1024;

                        if (maxDev <= 0.0025f) isSolidTile[tIdx] = true;
                        else nonSolidActiveCount++;
                        continue;
                    }

                    double sumR1 = 0, sumG1 = 0, sumB1 = 0, sumA1 = 0;
                    int baseY = ty * TilePixels;
                    int baseX = tx * TilePixels;

                    for (int ly = 0; ly < TilePixels; ly++)
                    {
                        int rowOff = ((baseY + ly) * NativeResolution + baseX) * 4;
                        for (int lx = 0; lx < TilePixels; lx++)
                        {
                            int o = rowOff + lx * 4;
                            sumR1 += pix1024[o];
                            sumG1 += pix1024[o + 1];
                            sumB1 += pix1024[o + 2];
                            sumA1 += pix1024[o + 3];
                        }
                    }

                    const float invN = 1f / (TilePixels * TilePixels);
                    float mr1 = (float)(sumR1 * invN);
                    float mg1 = (float)(sumG1 * invN);
                    float mb1 = (float)(sumB1 * invN);
                    float ma1 = (float)(sumA1 * invN);
                    tileMean[tIdx] = new Float4(mr1, mg1, mb1, ma1);

                    if (!active)
                    {
                        isSolidTile[tIdx] = true;
                        continue;
                    }

                    float maxDev1 = 0f;
                    double solidSse1 = 0.0;
                    double loss512_1 = 0.0;

                    for (int ly = 0; ly < TilePixels; ly++)
                    {
                        int py = baseY + ly;
                        int rowOff = (py * NativeResolution + baseX) * 4;
                        int hy0 = py >> 1;
                        int hy1 = (py & 1) == 0 ? ((hy0 - 1) & 511) : ((hy0 + 1) & 511);
                        int hRow0 = hy0 * 512 * 4;
                        int hRow1 = hy1 * 512 * 4;

                        for (int lx = 0; lx < TilePixels; lx++)
                        {
                            int px = baseX + lx;
                            int o = rowOff + lx * 4;
                            float r = pix1024[o];
                            float g = pix1024[o + 1];
                            float b = pix1024[o + 2];
                            float a = pix1024[o + 3];

                            float dr = r - mr1, dg = g - mg1, db = b - mb1, da = a - ma1;
                            solidSse1 += dr * dr + dg * dg + db * db + (hasPunchthrough ? da * da : 0f);
                            float md = Math.Max(Math.Max(Math.Abs(dr), Math.Abs(dg)), Math.Max(Math.Abs(db), hasPunchthrough ? Math.Abs(da) : 0f));
                            if (md > maxDev1) maxDev1 = md;

                            // Exact inline 2x bilinear upsample of img512 (weights 9/16, 3/16, 3/16, 1/16)
                            int hx0 = px >> 1;
                            int hx1 = (px & 1) == 0 ? ((hx0 - 1) & 511) : ((hx0 + 1) & 511);
                            int o00 = hRow0 + hx0 * 4, o10 = hRow0 + hx1 * 4;
                            int o01 = hRow1 + hx0 * 4, o11 = hRow1 + hx1 * 4;
                            float ur = pix512[o00] * 0.5625f + (pix512[o10] + pix512[o01]) * 0.1875f + pix512[o11] * 0.0625f;
                            float ug = pix512[o00 + 1] * 0.5625f + (pix512[o10 + 1] + pix512[o01 + 1]) * 0.1875f + pix512[o11 + 1] * 0.0625f;
                            float ub = pix512[o00 + 2] * 0.5625f + (pix512[o10 + 2] + pix512[o01 + 2]) * 0.1875f + pix512[o11 + 2] * 0.0625f;
                            float er = r - ur, eg = g - ug, eb = b - ub;
                            float ea = hasPunchthrough
                                ? (a - (pix512[o00 + 3] * 0.5625f + (pix512[o10 + 3] + pix512[o01 + 3]) * 0.1875f + pix512[o11 + 3] * 0.0625f))
                                : 0f;
                            loss512_1 += er * er + eg * eg + eb * eb + ea * ea;
                        }
                    }

                    tileSolidSse[tIdx] = solidSse1;
                    tileDetailLoss512[tIdx] = loss512_1;

                    if (maxDev1 <= 0.0025f)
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

            // Upgrade tiles via marginal rate-distortion (L1->L2 [+48 blks], and when enableL3: L2->L3 [+192 blks] / L1->L3 [+240 blks]!)
            if (enableL3)
            {
                while (usedBlocks + 48 <= maxBlocks)
                {
                    int rem = maxBlocks - usedBlocks;
                    int bestTile = -1;
                    byte bestTarget = 0;
                    int bestCost = 0;
                    double bestSlope = 1e-5;

                    for (int i = 0; i < nonSolidTiles.Count; i++)
                    {
                        int t = nonSolidTiles[i];
                        byte lvl = tileLevel[t];
                        if (lvl == 1)
                        {
                            double g12 = tileDetailLoss512[t];
                            double s12 = g12 / 48.0;
                            if (s12 > bestSlope)
                            {
                                bestSlope = s12; bestTile = t; bestTarget = 2; bestCost = 48;
                            }
                            if (rem >= 240)
                            {
                                double s13 = (g12 + tileDetailLoss1024[t]) / 240.0;
                                if (s13 > bestSlope)
                                {
                                    bestSlope = s13; bestTile = t; bestTarget = 3; bestCost = 240;
                                }
                            }
                        }
                        else if (lvl == 2 && rem >= 192)
                        {
                            double s23 = tileDetailLoss1024[t] / 192.0;
                            if (s23 > bestSlope)
                            {
                                bestSlope = s23; bestTile = t; bestTarget = 3; bestCost = 192;
                            }
                        }
                    }

                    if (bestTile < 0) break;
                    tileLevel[bestTile] = bestTarget;
                    usedBlocks += bestCost;
                }
                for (int i = 0; i < nonSolidTiles.Count; i++)
                {
                    int t = nonSolidTiles[i];
                    if ((tileLevel[t] == 1 && tileDetailLoss512[t] > 0.05) ||
                        (tileLevel[t] == 2 && tileDetailLoss1024[t] > 0.05))
                    {
                        budgetConstrained = true;
                        break;
                    }
                }
            }
            else
            {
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
            }

            // Step 4: Build Tile Header Table and extract all 4x4 BC1 blocks (L1=16, L2=64, L3=256 blks/tile)
            var tileHeaders = new uint[TileCount];
            int totalBlocks = 0;
            int l0Count = 0, l1Count = 0, l2Count = 0, l3Count = 0;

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
                    else if (lvl == 2) l2Count++;
                    else l3Count++;
                    tileHeaders[t] = ((uint)lvl << 30) | (uint)totalBlocks;
                    totalBlocks += (lvl == 3) ? 256 : ((lvl == 2) ? 64 : 16);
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
                bool tryGpu = gpuAccelerator != null && gpuAccelerator.IsAvailable;
                bool gpuSucceeded = false;
                dictWords = null;
                var blockToDict = new int[totalBlocks];
                byte[] blockSym = useD4Symmetry ? new byte[totalBlocks] : null;

                if (tryGpu)
                {
                    // Phase 18 GPU path: extract raw un-canonicalized perceptually-weighted 4x4 blocks
                    // so GPU ComputeShader evaluates ALL D x 8 exact D4 symmetries (no canonical D4 approximation!).
                    var rawWeightedRgb = new float[totalBlocks * 48];
                    float[] rawAlphaAll = hasPunchthrough ? new float[totalBlocks * 16] : null;
                    int writeBlk = 0;
                    float swR = SqrtWeightR, swG = SqrtWeightG, swB = SqrtWeightB;

                    for (int ty = 0; ty < TileGrid; ty++)
                    {
                        for (int tx = 0; tx < TileGrid; tx++)
                        {
                            int tIdx = ty * TileGrid + tx;
                            byte lvl = tileLevel[tIdx];
                            if (lvl == 0) continue;

                            RgbaImage src = (lvl == 3) ? img2048 : ((lvl == 2) ? img1024 : img512);
                            int srcRes = (lvl == 3) ? MaxNativeResolution : ((lvl == 2) ? NativeResolution : 512);
                            int blocksPerSide = 2 << lvl;
                            int tileOriginX = tx * (blocksPerSide * 4);
                            int tileOriginY = ty * (blocksPerSide * 4);
                            float[] srcPix = src.Pixels;

                            for (int by = 0; by < blocksPerSide; by++)
                            {
                                for (int bx = 0; bx < blocksPerSide; bx++)
                                {
                                    int dst = writeBlk * 48;
                                    int aDst = writeBlk * 16;
                                    int k = 0;
                                    for (int ly = 0; ly < 4; ly++)
                                    {
                                        int py = tileOriginY + by * 4 + ly;
                                        int rowOff = (py * srcRes + tileOriginX + bx * 4) * 4;
                                        for (int lx = 0; lx < 4; lx++)
                                        {
                                            int o = rowOff + lx * 4;
                                            int d3 = dst + k * 3;
                                            rawWeightedRgb[d3] = srcPix[o] * swR;
                                            rawWeightedRgb[d3 + 1] = srcPix[o + 1] * swG;
                                            rawWeightedRgb[d3 + 2] = srcPix[o + 2] * swB;
                                            if (hasPunchthrough) rawAlphaAll[aDst + k] = srcPix[o + 3];
                                            k++;
                                        }
                                    }
                                    writeBlk++;
                                }
                            }
                        }
                    }

                    // Fast deterministic strided TSVQ seeding (<= 6,144 canonical blocks; GPU LBG refines over 100% of all blocks!)
                    int targetDict = Math.Min(dictCap, totalBlocks);
                    int maxSeedBlocks = Math.Max(targetDict * 6, 3072);
                    int seedStep = totalBlocks > maxSeedBlocks ? Math.Max(1, totalBlocks / maxSeedBlocks) : 1;
                    int seedCount = (totalBlocks + seedStep - 1) / seedStep;
                    var seedRgb = new float[seedCount * 48];
                    Span<float> tmpLuma = stackalloc float[16];
                    float iswR = InvSqrtWeightR, iswG = InvSqrtWeightG, iswB = InvSqrtWeightB;
                    for (int si = 0; si < seedCount; si++)
                    {
                        int srcOff = (si * seedStep) * 48;
                        int dstOff = si * 48;
                        if (useD4Symmetry)
                        {
                            for (int pk = 0; pk < 16; pk++)
                            {
                                int p3 = srcOff + pk * 3;
                                tmpLuma[pk] = 0.299f * (rawWeightedRgb[p3] * iswR)
                                            + 0.587f * (rawWeightedRgb[p3 + 1] * iswG)
                                            + 0.114f * (rawWeightedRgb[p3 + 2] * iswB);
                            }
                            byte sym = ChooseCanonicalD4Symmetry(tmpLuma);
                            for (int pk = 0; pk < 16; pk++)
                            {
                                int ck3 = YCoCgResidualEncoder.D4ForwardMap[sym, pk] * 3;
                                int p3 = pk * 3;
                                seedRgb[dstOff + ck3] = rawWeightedRgb[srcOff + p3];
                                seedRgb[dstOff + ck3 + 1] = rawWeightedRgb[srcOff + p3 + 1];
                                seedRgb[dstOff + ck3 + 2] = rawWeightedRgb[srcOff + p3 + 2];
                            }
                        }
                        else
                        {
                            Array.Copy(rawWeightedRgb, srcOff, seedRgb, dstOff, 48);
                        }
                    }

                    var seedPerm = new int[seedCount];
                    for (int i = 0; i < seedCount; i++) seedPerm[i] = i;
                    var flatCentroids = new float[targetDict * 48];
                    var slices = new ClusterSlice[targetDict];
                    int clusterCount = 1;
                    slices[0] = CreateClusterSlice(seedPerm, 0, seedCount, 0, seedRgb, flatCentroids);
                    var tmpCA = new float[48];
                    var tmpCB = new float[48];
                    while (clusterCount < targetDict)
                    {
                        int bestIdx = -1;
                        double bestSse = 1e-6;
                        for (int c = 0; c < clusterCount; c++)
                        {
                            if (slices[c].Count >= 2 && slices[c].TotalSse > bestSse)
                            {
                                bestSse = slices[c].TotalSse;
                                bestIdx = c;
                            }
                        }
                        if (bestIdx < 0) break;
                        if (!SplitClusterSlice(seedPerm, slices[bestIdx], clusterCount, seedRgb, flatCentroids, tmpCA, tmpCB, out ClusterSlice left, out ClusterSlice right))
                        {
                            slices[bestIdx].TotalSse = 0.0;
                            continue;
                        }
                        slices[bestIdx] = left;
                        slices[clusterCount] = right;
                        clusterCount++;
                    }

                    actualDictSize = clusterCount;
                    dictIndexBits = Math.Max(1, BitsNeeded(actualDictSize));
                    bitsPerIndex = dictIndexBits + symBits;

                    var orderedCentroids = new float[actualDictSize * 48];
                    for (int c = 0; c < actualDictSize; c++)
                        Array.Copy(flatCentroids, slices[c].CentroidIdx * 48, orderedCentroids, c * 48, 48);

                    dictWords = new uint[actualDictSize * 2];
                    GpuBlockBoundaryMeta[] boundaryMeta = (boundaryContinuityWeight > 1e-5f && actualDictSize > 1)
                        ? TexZeroGpuBoundaryHelper.BuildBlockBoundaryMeta(tileLevel, totalBlocks)
                        : null;

                    gpuSucceeded = gpuAccelerator.TryRefineAndAssignAdaptiveVqBc1(
                        rawWeightedRgb,
                        rawAlphaAll,
                        totalBlocks,
                        orderedCentroids,
                        actualDictSize,
                        useD4Symmetry,
                        hasPunchthrough,
                        lbgIterations: 4,
                        boundaryContinuityWeight,
                        boundaryMeta,
                        dictWords,
                        blockToDict,
                        blockSym);
                }

                if (!gpuSucceeded)
                {
                    var blockRgb = new float[totalBlocks * 48];
                    float[] blockAlpha = hasPunchthrough ? new float[totalBlocks * 16] : null;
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

                            RgbaImage src = (lvl == 3) ? img2048 : ((lvl == 2) ? img1024 : img512);
                            int srcRes = (lvl == 3) ? MaxNativeResolution : ((lvl == 2) ? NativeResolution : 512);
                            int blocksPerSide = 2 << lvl; // L1=4, L2=8, L3=16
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
                                    float swR = SqrtWeightR, swG = SqrtWeightG, swB = SqrtWeightB;
                                    if (useD4Symmetry)
                                    {
                                        byte sym = ChooseCanonicalD4Symmetry(rawLuma);
                                        blockSym[writeBlk] = sym;
                                        for (int pk = 0; pk < 16; pk++)
                                        {
                                            int ck = YCoCgResidualEncoder.D4ForwardMap[sym, pk];
                                            blockRgb[dst + ck * 3] = rawRgb[pk * 3] * swR;
                                            blockRgb[dst + ck * 3 + 1] = rawRgb[pk * 3 + 1] * swG;
                                            blockRgb[dst + ck * 3 + 2] = rawRgb[pk * 3 + 2] * swB;
                                            if (hasPunchthrough) blockAlpha[aDst + ck] = rawAlpha[pk];
                                        }
                                    }
                                    else
                                    {
                                        for (int pk = 0; pk < 16; pk++)
                                        {
                                            int p3 = pk * 3;
                                            blockRgb[dst + p3] = rawRgb[p3] * swR;
                                            blockRgb[dst + p3 + 1] = rawRgb[p3 + 1] * swG;
                                            blockRgb[dst + p3 + 2] = rawRgb[p3 + 2] * swB;
                                        }
                                        if (hasPunchthrough)
                                            for (int pk = 0; pk < 16; pk++) blockAlpha[aDst + pk] = rawAlpha[pk];
                                    }
                                    writeBlk++;
                                }
                            }
                        }
                    }

                    // Phase 17: Zero-alloc flat-slice LBG-TSVQ clustering into <= dictCap BC1 blocks (100% single-threaded deterministic!)
                    int targetDict = Math.Min(dictCap, totalBlocks);
                    var perm = new int[totalBlocks];
                    for (int i = 0; i < totalBlocks; i++) perm[i] = i;

                    var flatCentroids = new float[targetDict * 48];
                    var slices = new ClusterSlice[targetDict];
                    int clusterCount = 1;
                    slices[0] = CreateClusterSlice(perm, 0, totalBlocks, 0, blockRgb, flatCentroids);

                    var tmpCA = new float[48];
                    var tmpCB = new float[48];
                    while (clusterCount < targetDict)
                    {
                        int bestIdx = -1;
                        double bestSse = 1e-6;
                        for (int c = 0; c < clusterCount; c++)
                        {
                            if (slices[c].Count >= 2 && slices[c].TotalSse > bestSse)
                            {
                                bestSse = slices[c].TotalSse;
                                bestIdx = c;
                            }
                        }
                        if (bestIdx < 0) break;

                        if (!SplitClusterSlice(perm, slices[bestIdx], clusterCount, blockRgb, flatCentroids, tmpCA, tmpCB, out ClusterSlice left, out ClusterSlice right))
                        {
                            slices[bestIdx].TotalSse = 0.0;
                            continue;
                        }
                        slices[bestIdx] = left;
                        slices[clusterCount] = right;
                        clusterCount++;
                    }

                    actualDictSize = clusterCount;
                    dictIndexBits = Math.Max(1, BitsNeeded(actualDictSize));
                    bitsPerIndex = dictIndexBits + symBits;

                    var orderedCentroids = new float[actualDictSize * 48];
                    for (int c = 0; c < actualDictSize; c++)
                    {
                        Array.Copy(flatCentroids, slices[c].CentroidIdx * 48, orderedCentroids, c * 48, 48);
                        int start = slices[c].Start;
                        int end = start + slices[c].Count;
                        for (int m = start; m < end; m++)
                            blockToDict[perm[m]] = c;
                    }

                    // Phase 17: Exact 3-Stage Lower-Bound Global Perceptual LBG Refinement (1D luma sort + 3D mean + 4-quadrant bound, 0.00 dB loss!)
                    RefineGlobalLbgFast(blockRgb, totalBlocks, orderedCentroids, actualDictSize, blockToDict, maxIters: 4);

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

                    float iswR = InvSqrtWeightR, iswG = InvSqrtWeightG, iswB = InvSqrtWeightB;
                    for (int c = 0; c < actualDictSize; c++)
                    {
                        int cOff = c * 48;
                        for (int k = 0; k < 16; k++)
                        {
                            tmpR[k] = orderedCentroids[cOff + k * 3] * iswR;
                            tmpG[k] = orderedCentroids[cOff + k * 3 + 1] * iswG;
                            tmpB[k] = orderedCentroids[cOff + k * 3 + 2] * iswB;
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
                            img2048, img1024, img512, enableL3, tileLevel,
                            dictWords, actualDictSize,
                            blockToDict, blockSym,
                            useD4Symmetry, hasPunchthrough,
                            boundaryContinuityWeight);
                    }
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
                Width = workRes,
                Height = workRes,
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
                Level3TileCount = l3Count,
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
                int tileRes = 8 << lvl;       // L1=16, L2=32, L3=64
                int blocksPerSide = 2 << lvl; // L1=4,  L2=8,  L3=16
                int px = ClampInt((int)Math.Floor(localU * tileRes), 0, tileRes - 1);
                int py = ClampInt((int)Math.Floor(localV * tileRes), 0, tileRes - 1);
                uint bIdx = baseBlk + (uint)((py >> 2) * blocksPerSide + (px >> 2));

                long bitPos = (long)bIdx * data.BitsPerIndex;
                int wIdx = (int)(bitPos >> 5);
                int bOff = (int)(bitPos & 31L);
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

            float effRes = (lvl >= 3) ? 2048f : ((lvl == 2) ? 1024f : 512f);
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

        private static ClusterSlice CreateClusterSlice(
            int[] perm, int start, int count, int cenIdx, float[] blockRgb, float[] flatCentroids)
        {
            int cOff = cenIdx * 48;
            Array.Clear(flatCentroids, cOff, 48);
            if (count == 0) return new ClusterSlice { Start = start, Count = 0, CentroidIdx = cenIdx, TotalSse = 0.0 };

            int end = start + count;
            for (int m = start; m < end; m++)
            {
                int off = perm[m] * 48;
                for (int d = 0; d < 48; d++) flatCentroids[cOff + d] += blockRgb[off + d];
            }
            float inv = 1f / count;
            for (int d = 0; d < 48; d++) flatCentroids[cOff + d] *= inv;

            double sse = 0.0;
            for (int m = start; m < end; m++)
            {
                sse += Dist48Unweighted(blockRgb, perm[m] * 48, flatCentroids, cOff);
            }
            return new ClusterSlice { Start = start, Count = count, CentroidIdx = cenIdx, TotalSse = sse };
        }

        private static byte ChooseCanonicalD4Symmetry(ReadOnlySpan<float> luma16)
        {
            float origQ0 = luma16[0] + luma16[1] + luma16[4] + luma16[5];
            float origQ1 = luma16[2] + luma16[3] + luma16[6] + luma16[7];
            float origQ2 = luma16[8] + luma16[9] + luma16[12] + luma16[13];
            float origQ3 = luma16[10] + luma16[11] + luma16[14] + luma16[15];
            Span<float> origQ = stackalloc float[4];
            origQ[0] = origQ0; origQ[1] = origQ1; origQ[2] = origQ2; origQ[3] = origQ3;

            byte bestSym = 0;
            float bestScore = float.NegativeInfinity;
            byte[,] invMap = YCoCgResidualEncoder.D4InverseMap;
            byte[,] qPerm = YCoCgResidualEncoder.D4QuadInvPerm;
            for (int sym = 0; sym < 8; sym++)
            {
                float q00 = origQ[qPerm[sym, 0]];
                float q10 = origQ[qPerm[sym, 1]];
                float q01 = origQ[qPerm[sym, 2]];
                float score = q00 * 100f + q10 * 10f + q01
                    + (luma16[invMap[sym, 0]] * 0.1f + luma16[invMap[sym, 1]] * 0.03f - luma16[invMap[sym, 15]] * 0.01f);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestSym = (byte)sym;
                }
            }
            return bestSym;
        }

        private static void RefineBoundaryAwareAssignment(
            RgbaImage img2048,
            RgbaImage img1024,
            RgbaImage img512,
            bool enableL3,
            byte[] tileLevel,
            uint[] dictWords,
            int dictSize,
            int[] blockToDict,
            byte[] blockSym,
            bool useD4Symmetry,
            bool hasPunchthrough,
            float boundaryWeight)
        {
            // Pre-decode exact BC1 dictionary entries (both raw RGB for edge caches and pre-weighted RGB for fast L2!)
            var dictRgb = new float[dictSize * 48];
            var dictWRgb = new float[dictSize * 48];
            var dictWMean = new float[dictSize * 3];
            var dictProj = new float[dictSize];
            var dictQuadLuma = new float[dictSize * 4];
            var dictHasAlphaHole = hasPunchthrough ? new bool[dictSize] : null;
            float swR = SqrtWeightR, swG = SqrtWeightG, swB = SqrtWeightB;

            for (int c = 0; c < dictSize; c++)
            {
                uint w0 = dictWords[c * 2];
                uint w1 = dictWords[c * 2 + 1];
                int off = c * 48;
                float sr = 0f, sg = 0f, sb = 0f;
                bool hasHole = false;
                float q0 = 0f, q1 = 0f, q2 = 0f, q3 = 0f;
                for (int ly = 0; ly < 4; ly++)
                {
                    for (int lx = 0; lx < 4; lx++)
                    {
                        Float4 p = BlockBC1Encoder.DecodeBlockTexel(w0, w1, lx, ly);
                        int k = (ly * 4 + lx) * 3;
                        dictRgb[off + k] = p.X;
                        dictRgb[off + k + 1] = p.Y;
                        dictRgb[off + k + 2] = p.Z;
                        float wr = p.X * swR, wg = p.Y * swG, wb = p.Z * swB;
                        dictWRgb[off + k] = wr;
                        dictWRgb[off + k + 1] = wg;
                        dictWRgb[off + k + 2] = wb;
                        sr += wr; sg += wg; sb += wb;
                        float wl = (wr + wg + wb) * InvSqrt3;
                        int qIdx = ((ly >> 1) << 1) | (lx >> 1);
                        if (qIdx == 0) q0 += wl;
                        else if (qIdx == 1) q1 += wl;
                        else if (qIdx == 2) q2 += wl;
                        else q3 += wl;
                        if (p.W < 0.5f) hasHole = true;
                    }
                }
                float mr = sr * (1f / 16f), mg = sg * (1f / 16f), mb = sb * (1f / 16f);
                dictWMean[c * 3] = mr;
                dictWMean[c * 3 + 1] = mg;
                dictWMean[c * 3 + 2] = mb;
                dictProj[c] = (mr + mg + mb) * InvSqrt3;
                dictQuadLuma[c * 4] = q0 * 0.25f;
                dictQuadLuma[c * 4 + 1] = q1 * 0.25f;
                dictQuadLuma[c * 4 + 2] = q2 * 0.25f;
                dictQuadLuma[c * 4 + 3] = q3 * 0.25f;
                if (hasPunchthrough) dictHasAlphaHole[c] = hasHole;
            }

            // Sort non-hole dictionary entries by 1D weighted luma projection for O(log D + K) exact Top-K search!
            var validOrderList = new int[dictSize];
            int validDictCount = 0;
            for (int c = 0; c < dictSize; c++)
            {
                if (hasPunchthrough && dictHasAlphaHole[c]) continue;
                validOrderList[validDictCount++] = c;
            }
            Array.Sort(validOrderList, 0, validDictCount, Comparer<int>.Create((a, b) =>
            {
                int cmp = dictProj[a].CompareTo(dictProj[b]);
                return cmp != 0 ? cmp : a.CompareTo(b);
            }));
            var sortedDictProj = new float[validDictCount];
            var sortedDictWMean = new float[validDictCount * 3];
            for (int s = 0; s < validDictCount; s++)
            {
                int c = validOrderList[s];
                sortedDictProj[s] = dictProj[c];
                sortedDictWMean[s * 3] = dictWMean[c * 3];
                sortedDictWMean[s * 3 + 1] = dictWMean[c * 3 + 1];
                sortedDictWMean[s * 3 + 2] = dictWMean[c * 3 + 2];
            }

            // Spatial committed boundary caches (in tile-row order; 64 px/tile when enableL3, 32 px/tile otherwise)
            int maxTileRes = enableL3 ? 64 : 32;
            var prevTileRowBottom = new float[TileGrid * maxTileRes * 3];
            var prevTileRowValid = new bool[TileGrid];
            var curTileRowBottom = new float[TileGrid * maxTileRes * 3];
            var curTileRowValid = new bool[TileGrid];
            var prevTileRight = new float[maxTileRes * 3];
            bool prevTileRightValid = false;

            var intraBottom = new float[(enableL3 ? 16 : 8) * 4 * 3];
            var intraRight = new float[4 * 3];

            const int TopK = 12;
            Span<int> topIdx = stackalloc int[TopK];
            Span<float> topDist = stackalloc float[TopK];
            Span<int> symCands = stackalloc int[4];
            Span<float> rawRgb = stackalloc float[48];
            Span<float> rawWRgb = stackalloc float[48];
            Span<float> rawQuadLuma = stackalloc float[4];
            Span<float> targetWTop = stackalloc float[12];
            Span<float> targetWLeft = stackalloc float[12];
            byte[,] d4Map = YCoCgResidualEncoder.D4ForwardMap;
            byte[,] qPerm = YCoCgResidualEncoder.D4QuadInvPerm;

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

                    RgbaImage src = (lvl == 3) ? img2048 : ((lvl == 2) ? img1024 : img512);
                    int srcRes = (lvl == 3) ? MaxNativeResolution : ((lvl == 2) ? NativeResolution : 512);
                    int bps = 2 << lvl; // L1=4, L2=8, L3=16
                    int tileRes = bps * 4;
                    int tileOriginX = tx * tileRes;
                    int tileOriginY = ty * tileRes;
                    int strideScale = maxTileRes / tileRes;
                    float[] srcPix = src.Pixels;

                    for (int by = 0; by < bps; by++)
                    {
                        for (int bx = 0; bx < bps; bx++)
                        {
                            int b = blkCursor++;
                            int curC = blockToDict[b];
                            byte curSym = useD4Symmetry ? blockSym[b] : (byte)0;

                            if (hasPunchthrough && dictHasAlphaHole[curC])
                            {
                                WriteCommittedBlockEdges(
                                    dictRgb, curC * 48, curSym, useD4Symmetry,
                                    bx, by, bps, tx, maxTileRes, strideScale,
                                    intraBottom, intraRight, curTileRowBottom, prevTileRight);
                                continue;
                            }

                            // Read true source 4x4 RGB + pre-weighted RGB + block mean + 4-quadrant luma
                            float mbr = 0f, mbg = 0f, mbb = 0f;
                            float rq0 = 0f, rq1 = 0f, rq2 = 0f, rq3 = 0f;
                            int k = 0;
                            for (int ly = 0; ly < 4; ly++)
                            {
                                int py = tileOriginY + by * 4 + ly;
                                int rowOff = (py * srcRes + tileOriginX + bx * 4) * 4;
                                for (int lx = 0; lx < 4; lx++)
                                {
                                    int o = rowOff + lx * 4;
                                    float r = srcPix[o], g = srcPix[o + 1], bl = srcPix[o + 2];
                                    int k3 = k * 3;
                                    rawRgb[k3] = r; rawRgb[k3 + 1] = g; rawRgb[k3 + 2] = bl;
                                    float wr = r * swR, wg = g * swG, wb = bl * swB;
                                    rawWRgb[k3] = wr; rawWRgb[k3 + 1] = wg; rawWRgb[k3 + 2] = wb;
                                    mbr += wr; mbg += wg; mbb += wb;
                                    float wl = (wr + wg + wb) * InvSqrt3;
                                    int qi = ((ly >> 1) << 1) | (lx >> 1);
                                    if (qi == 0) rq0 += wl;
                                    else if (qi == 1) rq1 += wl;
                                    else if (qi == 2) rq2 += wl;
                                    else rq3 += wl;
                                    k++;
                                }
                            }
                            mbr *= (1f / 16f); mbg *= (1f / 16f); mbb *= (1f / 16f);
                            float pb = (mbr + mbg + mbb) * InvSqrt3;
                            rawQuadLuma[0] = rq0 * 0.25f;
                            rawQuadLuma[1] = rq1 * 0.25f;
                            rawQuadLuma[2] = rq2 * 0.25f;
                            rawQuadLuma[3] = rq3 * 0.25f;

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
                                    targetWTop[lx * 3] = (intraBottom[ibOff + lx * 3] + (rawRgb[lx * 3] - srcPix[o])) * swR;
                                    targetWTop[lx * 3 + 1] = (intraBottom[ibOff + lx * 3 + 1] + (rawRgb[lx * 3 + 1] - srcPix[o + 1])) * swG;
                                    targetWTop[lx * 3 + 2] = (intraBottom[ibOff + lx * 3 + 2] + (rawRgb[lx * 3 + 2] - srcPix[o + 2])) * swB;
                                }
                            }
                            else if (by == 0 && ty > 0 && prevTileRowValid[tx] && topPy >= 0)
                            {
                                hasTop = true;
                                int rowOff = (topPy * srcRes + tileOriginX + bx * 4) * 4;
                                int tBase = tx * maxTileRes * 3;
                                for (int lx = 0; lx < 4; lx++)
                                {
                                    int o = rowOff + lx * 4;
                                    int tPix = (bx * 4 + lx) * strideScale;
                                    targetWTop[lx * 3] = (prevTileRowBottom[tBase + tPix * 3] + (rawRgb[lx * 3] - srcPix[o])) * swR;
                                    targetWTop[lx * 3 + 1] = (prevTileRowBottom[tBase + tPix * 3 + 1] + (rawRgb[lx * 3 + 1] - srcPix[o + 1])) * swG;
                                    targetWTop[lx * 3 + 2] = (prevTileRowBottom[tBase + tPix * 3 + 2] + (rawRgb[lx * 3 + 2] - srcPix[o + 2])) * swB;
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
                                    targetWLeft[ly * 3] = (intraRight[ly * 3] + (rawRgb[rk] - srcPix[o])) * swR;
                                    targetWLeft[ly * 3 + 1] = (intraRight[ly * 3 + 1] + (rawRgb[rk + 1] - srcPix[o + 1])) * swG;
                                    targetWLeft[ly * 3 + 2] = (intraRight[ly * 3 + 2] + (rawRgb[rk + 2] - srcPix[o + 2])) * swB;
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
                                    targetWLeft[ly * 3] = (prevTileRight[tPix * 3] + (rawRgb[rk] - srcPix[o])) * swR;
                                    targetWLeft[ly * 3 + 1] = (prevTileRight[tPix * 3 + 1] + (rawRgb[rk + 1] - srcPix[o + 1])) * swG;
                                    targetWLeft[ly * 3 + 2] = (prevTileRight[tPix * 3 + 2] + (rawRgb[rk + 2] - srcPix[o + 2])) * swB;
                                }
                            }

                            // Exact Top-K candidate search using 1D luma-sorted binary search + expanding window!
                            int foundK = 0;
                            float worstTopD = float.MaxValue;
                            int worstTopSlot = 0;

                            if (validDictCount > 0)
                            {
                                int lo = 0, hi = validDictCount - 1;
                                while (lo < hi)
                                {
                                    int mid = (lo + hi) >> 1;
                                    if (sortedDictProj[mid] < pb) lo = mid + 1;
                                    else hi = mid;
                                }
                                int l = lo - 1, r = lo;
                                while (l >= 0 || r < validDictCount)
                                {
                                    if (r < validDictCount)
                                    {
                                        float dp = sortedDictProj[r] - pb;
                                        if (foundK == TopK && dp * dp >= worstTopD) { r = validDictCount; }
                                        else
                                        {
                                            float dmr = mbr - sortedDictWMean[r * 3];
                                            float dmg = mbg - sortedDictWMean[r * 3 + 1];
                                            float dmb = mbb - sortedDictWMean[r * 3 + 2];
                                            float dm = dmr * dmr + dmg * dmg + dmb * dmb;
                                            if (foundK < TopK)
                                            {
                                                topIdx[foundK] = validOrderList[r];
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
                                                topIdx[worstTopSlot] = validOrderList[r];
                                                topDist[worstTopSlot] = dm;
                                                worstTopD = topDist[0]; worstTopSlot = 0;
                                                for (int j = 1; j < TopK; j++)
                                                    if (topDist[j] > worstTopD) { worstTopD = topDist[j]; worstTopSlot = j; }
                                            }
                                            r++;
                                        }
                                    }
                                    if (l >= 0)
                                    {
                                        float dp = pb - sortedDictProj[l];
                                        if (foundK == TopK && dp * dp >= worstTopD) { l = -1; }
                                        else
                                        {
                                            float dmr = mbr - sortedDictWMean[l * 3];
                                            float dmg = mbg - sortedDictWMean[l * 3 + 1];
                                            float dmb = mbb - sortedDictWMean[l * 3 + 2];
                                            float dm = dmr * dmr + dmg * dmg + dmb * dmb;
                                            if (foundK < TopK)
                                            {
                                                topIdx[foundK] = validOrderList[l];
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
                                                topIdx[worstTopSlot] = validOrderList[l];
                                                topDist[worstTopSlot] = dm;
                                                worstTopD = topDist[0]; worstTopSlot = 0;
                                                for (int j = 1; j < TopK; j++)
                                                    if (topDist[j] > worstTopD) { worstTopD = topDist[j]; worstTopSlot = j; }
                                            }
                                            l--;
                                        }
                                    }
                                }
                            }

                            bool curIncluded = false;
                            for (int j = 0; j < foundK; j++)
                                if (topIdx[j] == curC) { curIncluded = true; break; }
                            if (!curIncluded && foundK > 0) topIdx[worstTopSlot] = curC;

                            int bestC = curC;
                            byte bestSym = curSym;
                            float bestCost = EvaluateBc1CandidateCostFast(
                                rawWRgb, dictWRgb, curC * 48, curSym, useD4Symmetry, d4Map,
                                hasTop, targetWTop, hasLeft, targetWLeft, boundaryWeight, float.MaxValue);

                            int bestMse0 = curC, bestMse1 = -1, bestMse2 = -1, bestMse3 = -1;
                            float mse0 = bestCost, mse1 = float.MaxValue, mse2 = float.MaxValue, mse3 = float.MaxValue;

                            for (int j = 0; j < foundK; j++)
                            {
                                int c = topIdx[j];
                                if (c == curC) continue;
                                // Note: for tracking top-4 MSE candidates, only prune against mse3 (4th best)
                                float limit = mse3;
                                float cost = EvaluateBc1CandidateCostFast(
                                    rawWRgb, dictWRgb, c * 48, curSym, useD4Symmetry, d4Map,
                                    hasTop, targetWTop, hasLeft, targetWLeft, boundaryWeight, limit);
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
                                    int c4 = c * 4;
                                    float dq0 = dictQuadLuma[c4], dq1 = dictQuadLuma[c4 + 1], dq2 = dictQuadLuma[c4 + 2], dq3 = dictQuadLuma[c4 + 3];
                                    for (byte sym = 0; sym < 8; sym++)
                                    {
                                        if (sym == curSym) continue;
                                        // Exact 4-quadrant luma lower bound on interior SSE (<= total cost, 0.00 dB loss!)
                                        float qd0 = rawQuadLuma[qPerm[sym, 0]] - dq0;
                                        float qd1 = rawQuadLuma[qPerm[sym, 1]] - dq1;
                                        float qd2 = rawQuadLuma[qPerm[sym, 2]] - dq2;
                                        float qd3 = rawQuadLuma[qPerm[sym, 3]] - dq3;
                                        if (4f * (qd0 * qd0 + qd1 * qd1 + qd2 * qd2 + qd3 * qd3) >= bestCost) continue;

                                        float cost = EvaluateBc1CandidateCostFast(
                                            rawWRgb, dictWRgb, c * 48, sym, true, d4Map,
                                            hasTop, targetWTop, hasLeft, targetWLeft, boundaryWeight, bestCost);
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
                                bx, by, bps, tx, maxTileRes, strideScale,
                                intraBottom, intraRight, curTileRowBottom, prevTileRight);
                        }
                    }

                    curTileRowValid[tx] = true;
                    prevTileRightValid = true;
                }

                var tmpArr = prevTileRowBottom; prevTileRowBottom = curTileRowBottom; curTileRowBottom = tmpArr;
                var tmpVal = prevTileRowValid; prevTileRowValid = curTileRowValid; curTileRowValid = tmpVal;
            }
        }

        private static float EvaluateBc1CandidateCostFast(
            ReadOnlySpan<float> rawWRgb,
            float[] dictWRgb,
            int dOff,
            byte sym,
            bool useD4,
            byte[,] d4Map,
            bool hasTop,
            ReadOnlySpan<float> targetWTop,
            bool hasLeft,
            ReadOnlySpan<float> targetWLeft,
            float boundaryWeight,
            float limit)
        {
            float sse = 0f;
            if (!useD4 || sym == 0)
            {
                for (int k = 0; k < 24; k++)
                {
                    float d = rawWRgb[k] - dictWRgb[dOff + k];
                    sse += d * d;
                }
                if (sse >= limit) return sse;
                for (int k = 24; k < 48; k++)
                {
                    float d = rawWRgb[k] - dictWRgb[dOff + k];
                    sse += d * d;
                }
            }
            else
            {
                for (int pk = 0; pk < 8; pk++)
                {
                    int ck3 = d4Map[sym, pk] * 3;
                    int p3 = pk * 3;
                    float dr = rawWRgb[p3] - dictWRgb[dOff + ck3];
                    float dg = rawWRgb[p3 + 1] - dictWRgb[dOff + ck3 + 1];
                    float db = rawWRgb[p3 + 2] - dictWRgb[dOff + ck3 + 2];
                    sse += dr * dr + dg * dg + db * db;
                }
                if (sse >= limit) return sse;
                for (int pk = 8; pk < 16; pk++)
                {
                    int ck3 = d4Map[sym, pk] * 3;
                    int p3 = pk * 3;
                    float dr = rawWRgb[p3] - dictWRgb[dOff + ck3];
                    float dg = rawWRgb[p3 + 1] - dictWRgb[dOff + ck3 + 1];
                    float db = rawWRgb[p3 + 2] - dictWRgb[dOff + ck3 + 2];
                    sse += dr * dr + dg * dg + db * db;
                }
            }
            if (sse >= limit) return sse;

            float bErr = 0f;
            if (hasTop)
            {
                for (int lx = 0; lx < 4; lx++)
                {
                    int ck3 = (useD4 ? d4Map[sym, lx] : lx) * 3;
                    float dr = dictWRgb[dOff + ck3] - targetWTop[lx * 3];
                    float dg = dictWRgb[dOff + ck3 + 1] - targetWTop[lx * 3 + 1];
                    float db = dictWRgb[dOff + ck3 + 2] - targetWTop[lx * 3 + 2];
                    bErr += dr * dr + dg * dg + db * db;
                }
            }
            if (hasLeft)
            {
                for (int ly = 0; ly < 4; ly++)
                {
                    int pk = ly * 4;
                    int ck3 = (useD4 ? d4Map[sym, pk] : pk) * 3;
                    float dr = dictWRgb[dOff + ck3] - targetWLeft[ly * 3];
                    float dg = dictWRgb[dOff + ck3 + 1] - targetWLeft[ly * 3 + 1];
                    float db = dictWRgb[dOff + ck3 + 2] - targetWLeft[ly * 3 + 2];
                    bErr += dr * dr + dg * dg + db * db;
                }
            }

            return sse + boundaryWeight * bErr;
        }

        private static void WriteCommittedBlockEdges(
            float[] dictRgb, int dOff, byte sym, bool useD4,
            int bx, int by, int bps, int tx, int maxTileRes, int strideScale,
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
                    int tBase = tx * maxTileRes * 3;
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

        /// <summary>
        /// Phase 17 exact 3-stage lower-bound Global Perceptual LBG Refinement (100% single-threaded &amp; deterministic):
        ///   Stage 1: 1D luma-projection sorted expanding window -> breaks immediately when 16*(pB - pC)^2 >= bestD
        ///   Stage 2: 3D weighted-mean Jensen bound -> skips when 16*||meanB - meanC||^2 >= bestD
        ///   Stage 3: 4-quadrant luma Cauchy-Schwarz/Jensen bound -> skips when 4*sum_q(qB - qC)^2 >= bestD
        /// Mathematically exact nearest neighbor (0.000 dB loss vs brute force, 10x-20x faster!).
        /// </summary>
        private static void RefineGlobalLbgFast(
            float[] blockRgb,
            int totalBlocks,
            float[] flatCentroids,
            int kCount,
            int[] blockToDict,
            int maxIters)
        {
            if (kCount <= 1 || totalBlocks <= kCount) return;

            var meanB = new float[totalBlocks * 3];
            var projB = new float[totalBlocks];
            var quadB = new float[totalBlocks * 4];

            for (int b = 0; b < totalBlocks; b++)
            {
                int off = b * 48;
                float sr = 0f, sg = 0f, sb = 0f;
                float q0 = 0f, q1 = 0f, q2 = 0f, q3 = 0f;
                for (int k = 0; k < 16; k++)
                {
                    int o = off + k * 3;
                    float wr = blockRgb[o], wg = blockRgb[o + 1], wb = blockRgb[o + 2];
                    sr += wr; sg += wg; sb += wb;
                    float wl = (wr + wg + wb) * InvSqrt3;
                    int ly = k >> 2, lx = k & 3;
                    int qi = ((ly >> 1) << 1) | (lx >> 1);
                    if (qi == 0) q0 += wl;
                    else if (qi == 1) q1 += wl;
                    else if (qi == 2) q2 += wl;
                    else q3 += wl;
                }
                float mr = sr * (1f / 16f), mg = sg * (1f / 16f), mb = sb * (1f / 16f);
                meanB[b * 3] = mr;
                meanB[b * 3 + 1] = mg;
                meanB[b * 3 + 2] = mb;
                projB[b] = (mr + mg + mb) * InvSqrt3;
                int b4 = b * 4;
                quadB[b4] = q0 * 0.25f;
                quadB[b4 + 1] = q1 * 0.25f;
                quadB[b4 + 2] = q2 * 0.25f;
                quadB[b4 + 3] = q3 * 0.25f;
            }

            var meanC = new float[kCount * 3];
            var projC = new float[kCount];
            var quadC = new float[kCount * 4];
            var order = new int[kCount];
            var sortedProj = new float[kCount];
            var sortedMean = new float[kCount * 3];
            var sortedQuad = new float[kCount * 4];
            var sortedFlat = new float[kCount * 48];
            var accum = new double[kCount * 48];
            var counts = new int[kCount];

            for (int it = 0; it < maxIters; it++)
            {
                for (int c = 0; c < kCount; c++)
                {
                    int off = c * 48;
                    float sr = 0f, sg = 0f, sb = 0f;
                    float q0 = 0f, q1 = 0f, q2 = 0f, q3 = 0f;
                    for (int k = 0; k < 16; k++)
                    {
                        int o = off + k * 3;
                        float wr = flatCentroids[o], wg = flatCentroids[o + 1], wb = flatCentroids[o + 2];
                        sr += wr; sg += wg; sb += wb;
                        float wl = (wr + wg + wb) * InvSqrt3;
                        int ly = k >> 2, lx = k & 3;
                        int qi = ((ly >> 1) << 1) | (lx >> 1);
                        if (qi == 0) q0 += wl;
                        else if (qi == 1) q1 += wl;
                        else if (qi == 2) q2 += wl;
                        else q3 += wl;
                    }
                    float mr = sr * (1f / 16f), mg = sg * (1f / 16f), mb = sb * (1f / 16f);
                    meanC[c * 3] = mr;
                    meanC[c * 3 + 1] = mg;
                    meanC[c * 3 + 2] = mb;
                    projC[c] = (mr + mg + mb) * InvSqrt3;
                    int c4 = c * 4;
                    quadC[c4] = q0 * 0.25f;
                    quadC[c4 + 1] = q1 * 0.25f;
                    quadC[c4 + 2] = q2 * 0.25f;
                    quadC[c4 + 3] = q3 * 0.25f;
                    order[c] = c;
                }

                Array.Sort(order, (a, b) =>
                {
                    int cmp = projC[a].CompareTo(projC[b]);
                    return cmp != 0 ? cmp : a.CompareTo(b);
                });
                for (int s = 0; s < kCount; s++)
                {
                    int c = order[s];
                    sortedProj[s] = projC[c];
                    sortedMean[s * 3] = meanC[c * 3];
                    sortedMean[s * 3 + 1] = meanC[c * 3 + 1];
                    sortedMean[s * 3 + 2] = meanC[c * 3 + 2];
                    int s4 = s * 4, c4 = c * 4;
                    sortedQuad[s4] = quadC[c4];
                    sortedQuad[s4 + 1] = quadC[c4 + 1];
                    sortedQuad[s4 + 2] = quadC[c4 + 2];
                    sortedQuad[s4 + 3] = quadC[c4 + 3];
                    Array.Copy(flatCentroids, c * 48, sortedFlat, s * 48, 48);
                }

                Array.Clear(accum, 0, accum.Length);
                Array.Clear(counts, 0, counts.Length);
                int changed = 0;
                // Deterministic strided centroid update on early iterations for very large block counts (> 24k),
                // always followed by a 100% full exact assignment pass on the final iteration!
                int iterStep = (it < maxIters - 1)
                    ? (totalBlocks > 80000 ? 4 : (totalBlocks > 24000 ? 2 : 1))
                    : 1;

                for (int b = 0; b < totalBlocks; b += iterStep)
                {
                    int off = b * 48;
                    float mbr = meanB[b * 3], mbg = meanB[b * 3 + 1], mbb = meanB[b * 3 + 2];
                    float pb = projB[b];
                    int b4 = b * 4;
                    float qb0 = quadB[b4], qb1 = quadB[b4 + 1], qb2 = quadB[b4 + 2], qb3 = quadB[b4 + 3];

                    int bestC = blockToDict[b];
                    float bestD = Dist48Unweighted(blockRgb, off, flatCentroids, bestC * 48);

                    int lo = 0, hi = kCount - 1;
                    while (lo < hi)
                    {
                        int mid = (lo + hi) >> 1;
                        if (sortedProj[mid] < pb) lo = mid + 1;
                        else hi = mid;
                    }

                    int l = lo - 1, r = lo;
                    while (l >= 0 || r < kCount)
                    {
                        if (r < kCount)
                        {
                            float dp = sortedProj[r] - pb;
                            if (16f * dp * dp >= bestD) { r = kCount; }
                            else
                            {
                                float dmr = mbr - sortedMean[r * 3];
                                float dmg = mbg - sortedMean[r * 3 + 1];
                                float dmb = mbb - sortedMean[r * 3 + 2];
                                if (16f * (dmr * dmr + dmg * dmg + dmb * dmb) < bestD)
                                {
                                    int r4 = r * 4;
                                    float qd0 = qb0 - sortedQuad[r4];
                                    float qd1 = qb1 - sortedQuad[r4 + 1];
                                    float qd2 = qb2 - sortedQuad[r4 + 2];
                                    float qd3 = qb3 - sortedQuad[r4 + 3];
                                    if (4f * (qd0 * qd0 + qd1 * qd1 + qd2 * qd2 + qd3 * qd3) < bestD)
                                    {
                                        float d = Dist48UnweightedEarly(blockRgb, off, sortedFlat, r * 48, bestD);
                                        if (d < bestD) { bestD = d; bestC = order[r]; }
                                    }
                                }
                                r++;
                            }
                        }
                        if (l >= 0)
                        {
                            float dp = pb - sortedProj[l];
                            if (16f * dp * dp >= bestD) { l = -1; }
                            else
                            {
                                float dmr = mbr - sortedMean[l * 3];
                                float dmg = mbg - sortedMean[l * 3 + 1];
                                float dmb = mbb - sortedMean[l * 3 + 2];
                                if (16f * (dmr * dmr + dmg * dmg + dmb * dmb) < bestD)
                                {
                                    int l4 = l * 4;
                                    float qd0 = qb0 - sortedQuad[l4];
                                    float qd1 = qb1 - sortedQuad[l4 + 1];
                                    float qd2 = qb2 - sortedQuad[l4 + 2];
                                    float qd3 = qb3 - sortedQuad[l4 + 3];
                                    if (4f * (qd0 * qd0 + qd1 * qd1 + qd2 * qd2 + qd3 * qd3) < bestD)
                                    {
                                        float d = Dist48UnweightedEarly(blockRgb, off, sortedFlat, l * 48, bestD);
                                        if (d < bestD) { bestD = d; bestC = order[l]; }
                                    }
                                }
                                l--;
                            }
                        }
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
                        for (int d = 0; d < 48; d++) flatCentroids[cOff + d] = (float)(accum[cOff + d] * inv);
                    }
                }

                if (changed == 0 && iterStep == 1) break;
            }
        }

        private static bool SplitClusterSlice(
            int[] perm, ClusterSlice target, int rightCenIdx, float[] blockRgb, float[] flatCentroids,
            float[] cA, float[] cB, out ClusterSlice left, out ClusterSlice right)
        {
            int start = target.Start;
            int n = target.Count;
            int end = start + n;
            int cenOff = target.CentroidIdx * 48;
            int step = n > 1024 ? (n / 512) : 1;

            int seedA = perm[start];
            float bestDA = -1f;
            for (int i = start; i < end; i += step)
            {
                float d = Dist48Unweighted(blockRgb, perm[i] * 48, flatCentroids, cenOff);
                if (d > bestDA) { bestDA = d; seedA = perm[i]; }
            }
            if (bestDA < 1e-8f) { left = right = default; return false; }

            int offA = seedA * 48;
            int seedB = seedA;
            float bestDB = -1f;
            for (int i = start; i < end; i += step)
            {
                float d = Dist48Unweighted(blockRgb, perm[i] * 48, blockRgb, offA);
                if (d > bestDB) { bestDB = d; seedB = perm[i]; }
            }
            if (bestDB < 1e-8f) { left = right = default; return false; }

            Array.Copy(blockRgb, seedA * 48, cA, 0, 48);
            Array.Copy(blockRgb, seedB * 48, cB, 0, 48);

            // Warmup 2-means step (deterministic strided sample when large)
            Span<float> accA = stackalloc float[48];
            Span<float> accB = stackalloc float[48];
            int cntA = 0, cntB = 0;
            for (int i = start; i < end; i += step)
            {
                int off = perm[i] * 48;
                if (Dist48Unweighted(blockRgb, off, cA, 0) <= Dist48Unweighted(blockRgb, off, cB, 0))
                {
                    cntA++;
                    for (int d = 0; d < 48; d++) accA[d] += blockRgb[off + d];
                }
                else
                {
                    cntB++;
                    for (int d = 0; d < 48; d++) accB[d] += blockRgb[off + d];
                }
            }
            if (cntA > 0 && cntB > 0)
            {
                float invA = 1f / cntA, invB = 1f / cntB;
                for (int d = 0; d < 48; d++) { cA[d] = accA[d] * invA; cB[d] = accB[d] * invB; }
            }

            // Final exact in-place partition in perm[start..end), accumulating centroids simultaneously!
            int leftCenOff = target.CentroidIdx * 48;
            int rightCenOff = rightCenIdx * 48;
            Array.Clear(flatCentroids, leftCenOff, 48);
            Array.Clear(flatCentroids, rightCenOff, 48);

            int writeLeft = start;
            for (int i = start; i < end; i++)
            {
                int b = perm[i];
                int off = b * 48;
                if (Dist48Unweighted(blockRgb, off, cA, 0) <= Dist48Unweighted(blockRgb, off, cB, 0))
                {
                    int tmp = perm[writeLeft];
                    perm[writeLeft] = b;
                    perm[i] = tmp;
                    writeLeft++;
                    for (int d = 0; d < 48; d++) flatCentroids[leftCenOff + d] += blockRgb[off + d];
                }
                else
                {
                    for (int d = 0; d < 48; d++) flatCentroids[rightCenOff + d] += blockRgb[off + d];
                }
            }

            int leftCount = writeLeft - start;
            int rightCount = n - leftCount;
            if (leftCount == 0 || rightCount == 0) { left = right = default; return false; }

            float invL = 1f / leftCount;
            for (int d = 0; d < 48; d++) flatCentroids[leftCenOff + d] *= invL;
            double sseL = 0.0;
            for (int m = start; m < writeLeft; m++) sseL += Dist48Unweighted(blockRgb, perm[m] * 48, flatCentroids, leftCenOff);

            float invR = 1f / rightCount;
            for (int d = 0; d < 48; d++) flatCentroids[rightCenOff + d] *= invR;
            double sseR = 0.0;
            for (int m = writeLeft; m < end; m++) sseR += Dist48Unweighted(blockRgb, perm[m] * 48, flatCentroids, rightCenOff);

            left = new ClusterSlice { Start = start, Count = leftCount, CentroidIdx = target.CentroidIdx, TotalSse = sseL };
            right = new ClusterSlice { Start = writeLeft, Count = rightCount, CentroidIdx = rightCenIdx, TotalSse = sseR };
            return true;
        }

        private static float Dist48Unweighted(float[] a, int offA, float[] b, int offB)
        {
            float sum = 0f;
            for (int k = 0; k < 48; k += 4)
            {
                float d0 = a[offA + k] - b[offB + k];
                float d1 = a[offA + k + 1] - b[offB + k + 1];
                float d2 = a[offA + k + 2] - b[offB + k + 2];
                float d3 = a[offA + k + 3] - b[offB + k + 3];
                sum += d0 * d0 + d1 * d1 + d2 * d2 + d3 * d3;
            }
            return sum;
        }

        private static float Dist48UnweightedEarly(float[] a, int offA, float[] b, int offB, float limit)
        {
            float sum = 0f;
            for (int k = 0; k < 24; k += 4)
            {
                float d0 = a[offA + k] - b[offB + k];
                float d1 = a[offA + k + 1] - b[offB + k + 1];
                float d2 = a[offA + k + 2] - b[offB + k + 2];
                float d3 = a[offA + k + 3] - b[offB + k + 3];
                sum += d0 * d0 + d1 * d1 + d2 * d2 + d3 * d3;
            }
            if (sum >= limit) return sum;
            for (int k = 24; k < 48; k += 4)
            {
                float d0 = a[offA + k] - b[offB + k];
                float d1 = a[offA + k + 1] - b[offB + k + 1];
                float d2 = a[offA + k + 2] - b[offB + k + 2];
                float d3 = a[offA + k + 3] - b[offB + k + 3];
                sum += d0 * d0 + d1 * d1 + d2 * d2 + d3 * d3;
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
