using System;
using System.Diagnostics;

namespace KitWorks.TexZero.Core
{
    public sealed class AdaptiveDctResult
    {
        public int Width;
        public int Height;
        public int TileGrid;
        public bool HasVaryingAlpha;
        public int AlphaWidth;
        public int AlphaHeight;
        public UvCropRect UvCrop;

        /// <summary>
        /// 1024 uints (32x32 macro-tiles):
        ///   bits [31:30] = level (0=Solid/Unused [0B], 1=Smooth256 1x1 DCT64 [8B], 2=Mid512 2x2 DCT64 [32B], 3=Full1024 4x4 DCT64 [128B])
        ///   if level==0: bits [15:0]=rgb565, bits [23:16]=alpha8
        ///   if level>=1: bits [29:0]=baseBlockIndex into BlockWords (2 uints per 64-bit DCT block)
        /// </summary>
        public uint[] TileHeaderWords;

        /// <summary>2 uints per 64-bit 8x8 YCbCr-DCT block.</summary>
        public uint[] BlockWords;

        /// <summary>Optional 4-bit smooth alpha plane (8 texels per uint).</summary>
        public uint[] AlphaWords;

        public int ActiveTileCount;
        public int Level0TileCount;
        public int Level1TileCount; // 1x1 DCT (256px smooth)
        public int Level2TileCount; // 2x2 DCT (512px medium)
        public int Level3TileCount; // 4x4 DCT (1024px full detail)
        public int TotalDctBlocks;
        public int TotalUint4s;
        public int TotalConstantBytes;
        public bool WasBudgetConstrained;
        public string ContentHash;
        public double EncodeTimeMs;

        public double Full1024PercentOfActive => ActiveTileCount > 0 ? 100.0 * Level3TileCount / ActiveTileCount : 0.0;
        public double Full1024PercentOfTotal => (TileGrid * TileGrid) > 0 ? 100.0 * Level3TileCount / (TileGrid * TileGrid) : 0.0;
        public double Mid512PercentOfTotal => (TileGrid * TileGrid) > 0 ? 100.0 * Level2TileCount / (TileGrid * TileGrid) : 0.0;
        public double Smooth256PercentOfTotal => (TileGrid * TileGrid) > 0 ? 100.0 * Level1TileCount / (TileGrid * TileGrid) : 0.0;
        public double SolidPercentOfTotal => (TileGrid * TileGrid) > 0 ? 100.0 * Level0TileCount / (TileGrid * TileGrid) : 0.0;

        public string BuildLevelSummary()
        {
            return $"L3(1024px)={Full1024PercentOfTotal:F0}%({Level3TileCount}) / L2(512px)={Mid512PercentOfTotal:F0}%({Level2TileCount}) / L1(256px)={Smooth256PercentOfTotal:F0}%({Level1TileCount}) / L0={SolidPercentOfTotal:F0}%";
        }
    }

    /// <summary>
    /// Adaptive Multi-Resolution 1024x1024 GPU-JPEG (YCbCr 8x8 DCT) encoder strictly bounded to SM 5.0 60 KB (3840 uint4).
    /// Eliminates BC1 4x4 chroma speckling on smooth skin/cheeks/gradients while allocating Full 1024x1024 4x4 DCT tiles
    /// to high-frequency detail (eyes, eyelashes, hairlines, plaid, text) via marginal rate-distortion optimization.
    /// Zero cos() instructions at runtime (reuses BlockDctEncoder's 17-entry continuous 1D cosine LUT).
    /// </summary>
    public static class AdaptiveDctEncoder
    {
        public const int NativeResolution = 1024;
        public const int TileGrid = 32;
        public const int TileCount = TileGrid * TileGrid; // 1024
        public const int TilePixels = NativeResolution / TileGrid; // 32
        public const int HardMaxUint4s = BlockBC1Encoder.HardMaxUint4s;
        public const int HardMaxConstantBytes = HardMaxUint4s * 16;

        public static AdaptiveDctResult Encode(
            RgbaImage image,
            int maxConstantBytes = HardMaxConstantBytes,
            UvCropRect? uvCrop = null,
            bool[] activeTileMask = null)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            var sw = Stopwatch.StartNew();

            UvCropRect crop = uvCrop ?? UvCropRect.Full;
            int budgetBytes = Math.Min(Math.Max(6144, maxConstantBytes), HardMaxConstantBytes);
            int budgetUint4s = budgetBytes / 16;

            ImageAnalysisMetrics metrics = ImageAnalyzer.Analyze(image);
            bool hasAlpha = metrics.HasVaryingAlpha;

            RgbaImage img1024 = image.CropAndResizeBilinear(crop, NativeResolution, NativeResolution);
            RgbaImage img512 = img1024.ResizeBilinear(512, 512);
            RgbaImage img256 = img512.ResizeBilinear(256, 256);
            RgbaImage img512Up = img512.ResizeBilinear(NativeResolution, NativeResolution);
            RgbaImage img256Up = img256.ResizeBilinear(NativeResolution, NativeResolution);

            // Step 1: Compute per-tile rate-distortion MSE at Level 0 (solid), Level 1 (256px), Level 2 (512px)
            var isSolid = new bool[TileCount];
            var tileMean = new Float4[TileCount];
            var mse0 = new double[TileCount];
            var mse1 = new double[TileCount];
            var mse2 = new double[TileCount];
            int activeCount = 0;
            int nonSolidActiveCount = 0;

            for (int ty = 0; ty < TileGrid; ty++)
            {
                for (int tx = 0; tx < TileGrid; tx++)
                {
                    int tIdx = ty * TileGrid + tx;
                    bool active = activeTileMask == null || activeTileMask.Length != TileCount || activeTileMask[tIdx];
                    if (active) activeCount++;

                    int baseY = ty * TilePixels;
                    int baseX = tx * TilePixels;
                    double sumR = 0, sumG = 0, sumB = 0, sumA = 0;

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
                        isSolid[tIdx] = true;
                        continue;
                    }

                    float maxDev = 0f;
                    double sse0 = 0.0, sse1 = 0.0, sse2 = 0.0;

                    for (int ly = 0; ly < TilePixels; ly++)
                    {
                        int r1024 = ((baseY + ly) * NativeResolution + baseX) * 4;
                        for (int lx = 0; lx < TilePixels; lx++)
                        {
                            int o = r1024 + lx * 4;
                            float r = img1024.Pixels[o];
                            float g = img1024.Pixels[o + 1];
                            float b = img1024.Pixels[o + 2];

                            float dr0 = r - mr, dg0 = g - mg, db0 = b - mb;
                            sse0 += dr0 * dr0 + dg0 * dg0 + db0 * db0;
                            float md = Math.Max(Math.Abs(dr0), Math.Max(Math.Abs(dg0), Math.Abs(db0)));
                            if (md > maxDev) maxDev = md;

                            // True smooth-reconstruction error (bilinear upsampled so smooth skin stays at Level 1 = 8B/tile!)
                            float dr1 = r - img256Up.Pixels[o], dg1 = g - img256Up.Pixels[o + 1], db1 = b - img256Up.Pixels[o + 2];
                            sse1 += dr1 * dr1 + dg1 * dg1 + db1 * db1;

                            float dr2 = r - img512Up.Pixels[o], dg2 = g - img512Up.Pixels[o + 1], db2 = b - img512Up.Pixels[o + 2];
                            sse2 += dr2 * dr2 + dg2 * dg2 + db2 * db2;
                        }
                    }

                    mse0[tIdx] = sse0;
                    mse1[tIdx] = sse1;
                    mse2[tIdx] = sse2;

                    if (maxDev <= 0.004f)
                        isSolid[tIdx] = true;
                    else
                        nonSolidActiveCount++;
                }
            }

            // Step 2: Exact uint4 block budget
            const int headerU4 = TileCount / 4; // 256 uint4 = 4096 B
            int alphaW = hasAlpha ? 128 : 0;
            int alphaH = hasAlpha ? 128 : 0;
            int alphaU4 = hasAlpha ? (((alphaW * alphaH + 7) / 8 + 3) / 4) : 0;
            if (hasAlpha && headerU4 + alphaU4 + 128 > budgetUint4s)
            {
                alphaW = 64;
                alphaH = 64;
                alphaU4 = ((alphaW * alphaH + 7) / 8 + 3) / 4;
            }

            int availDctU4 = Math.Max(0, budgetUint4s - headerU4 - alphaU4);
            int maxBlocks = availDctU4 * 2; // 2 64-bit DCT blocks per uint4

            // Step 3: Marginal Rate-Distortion Allocation across Level 0 (0 blks), Level 1 (1 blk), Level 2 (4 blks), Level 3 (16 blks)
            var tileLevel = new byte[TileCount];
            int usedBlocks = 0;
            bool budgetConstrained = false;

            for (int t = 0; t < TileCount; t++)
            {
                if (!isSolid[t])
                {
                    tileLevel[t] = 1;
                    usedBlocks += 1;
                }
            }

            // If tight budget can't even fit Level 1 on all non-solid tiles, demote lowest-SSE tiles to Level 0
            while (usedBlocks > maxBlocks)
            {
                budgetConstrained = true;
                int worst = -1;
                double minSse = double.MaxValue;
                for (int t = 0; t < TileCount; t++)
                {
                    if (tileLevel[t] == 1 && mse0[t] < minSse)
                    {
                        minSse = mse0[t];
                        worst = t;
                    }
                }
                if (worst < 0) break;
                tileLevel[worst] = 0;
                usedBlocks -= 1;
            }

            // Greedy marginal gain-per-block upgrades:
            //   From L1: consider L1->L2 (+3 blks, gain = mse1 - mse2) OR L1->L3 (+15 blks, gain = mse1)
            //   From L2: consider L2->L3 (+12 blks, gain = mse2)
            while (usedBlocks + 3 <= maxBlocks)
            {
                int bestTile = -1;
                byte bestTargetLvl = 0;
                int bestCost = 0;
                double bestSlope = 1e-5; // utilize budget for subtle gradients until gain is truly negligible

                int rem = maxBlocks - usedBlocks;
                for (int t = 0; t < TileCount; t++)
                {
                    byte lvl = tileLevel[t];
                    if (lvl == 1)
                    {
                        double gain12 = Math.Max(0.0, mse1[t] - mse2[t]);
                        double slope12 = gain12 / 3.0;
                        if (slope12 > bestSlope)
                        {
                            bestSlope = slope12;
                            bestTile = t;
                            bestTargetLvl = 2;
                            bestCost = 3;
                        }
                        if (rem >= 15)
                        {
                            double slope13 = mse1[t] / 15.0;
                            if (slope13 > bestSlope)
                            {
                                bestSlope = slope13;
                                bestTile = t;
                                bestTargetLvl = 3;
                                bestCost = 15;
                            }
                        }
                    }
                    else if (lvl == 2 && rem >= 12)
                    {
                        double slope23 = mse2[t] / 12.0;
                        if (slope23 > bestSlope)
                        {
                            bestSlope = slope23;
                            bestTile = t;
                            bestTargetLvl = 3;
                            bestCost = 12;
                        }
                    }
                }

                if (bestTile < 0) break;
                tileLevel[bestTile] = bestTargetLvl;
                usedBlocks += bestCost;
            }

            // Check if any tile still had meaningful detail left unpromoted
            for (int t = 0; t < TileCount; t++)
            {
                if ((tileLevel[t] == 1 && mse1[t] > 0.05) || (tileLevel[t] == 2 && mse2[t] > 0.05))
                {
                    budgetConstrained = true;
                    break;
                }
            }

            // Step 4: Pack tile headers and encode 64-bit YCbCr-DCT blocks
            var tileHeaders = new uint[TileCount];
            var blockWords = new uint[Math.Max(2, usedBlocks * 2)];
            int l0Count = 0, l1Count = 0, l2Count = 0, l3Count = 0;
            int writeBlk = 0;

            var blkY = new float[64];
            var blkCb = new float[64];
            var blkCr = new float[64];

            for (int ty = 0; ty < TileGrid; ty++)
            {
                for (int tx = 0; tx < TileGrid; tx++)
                {
                    int tIdx = ty * TileGrid + tx;
                    byte lvl = tileLevel[tIdx];

                    if (lvl == 0)
                    {
                        l0Count++;
                        Float4 m = tileMean[tIdx];
                        uint rgb565 = BlockBC1Encoder.PackRgb565(m.X, m.Y, m.Z);
                        uint a8 = (uint)ClampInt((int)Math.Round(Clamp01(m.W) * 255f), 0, 255);
                        tileHeaders[tIdx] = (a8 << 16) | rgb565;
                        continue;
                    }

                    if (lvl == 1) l1Count++;
                    else if (lvl == 2) l2Count++;
                    else l3Count++;

                    tileHeaders[tIdx] = ((uint)lvl << 30) | (uint)writeBlk;

                    RgbaImage src = (lvl == 3) ? img1024 : (lvl == 2 ? img512 : img256);
                    int srcRes = (lvl == 3) ? 1024 : (lvl == 2 ? 512 : 256);
                    int blocksPerSide = (lvl == 3) ? 4 : (lvl == 2 ? 2 : 1);
                    int tileOriginX = tx * (blocksPerSide * 8);
                    int tileOriginY = ty * (blocksPerSide * 8);

                    for (int by = 0; by < blocksPerSide; by++)
                    {
                        for (int bx = 0; bx < blocksPerSide; bx++)
                        {
                            int pIdx = 0;
                            for (int ly = 0; ly < 8; ly++)
                            {
                                int py = tileOriginY + by * 8 + ly;
                                int rowOff = (py * srcRes + tileOriginX + bx * 8) * 4;
                                for (int lx = 0; lx < 8; lx++)
                                {
                                    int o = rowOff + lx * 4;
                                    BlockDctEncoder.RgbToYCbCr(
                                        Clamp01(src.Pixels[o]),
                                        Clamp01(src.Pixels[o + 1]),
                                        Clamp01(src.Pixels[o + 2]),
                                        out blkY[pIdx], out blkCb[pIdx], out blkCr[pIdx]);
                                    pIdx++;
                                }
                            }

                            BlockDctEncoder.EncodeBlock64(blkY, blkCb, blkCr,
                                out blockWords[writeBlk * 2], out blockWords[writeBlk * 2 + 1]);
                            writeBlk++;
                        }
                    }
                }
            }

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

            int finalHdrU4 = (tileHeaders.Length + 3) / 4;
            int finalBlkU4 = (blockWords.Length + 3) / 4;
            int finalAlphaU4 = alphaWords != null ? (alphaWords.Length + 3) / 4 : 0;
            int totalU4 = finalHdrU4 + finalBlkU4 + finalAlphaU4;

            sw.Stop();
            return new AdaptiveDctResult
            {
                Width = NativeResolution,
                Height = NativeResolution,
                TileGrid = TileGrid,
                HasVaryingAlpha = hasAlpha,
                AlphaWidth = alphaW,
                AlphaHeight = alphaH,
                UvCrop = crop,
                TileHeaderWords = tileHeaders,
                BlockWords = blockWords,
                AlphaWords = alphaWords,
                ActiveTileCount = activeCount,
                Level0TileCount = l0Count,
                Level1TileCount = l1Count,
                Level2TileCount = l2Count,
                Level3TileCount = l3Count,
                TotalDctBlocks = writeBlk,
                TotalUint4s = totalU4,
                TotalConstantBytes = totalU4 * 16,
                WasBudgetConstrained = budgetConstrained,
                ContentHash = image.ComputeContentHashHex(),
                EncodeTimeMs = sw.Elapsed.TotalMilliseconds
            };
        }

        public static Float4 Evaluate(AdaptiveDctResult data, float u, float v, bool continuous = true)
        {
            Float2 ruv = data.UvCrop.RemapUv(u, v);
            float ru = Clamp01(ruv.X);
            float rv = Clamp01(ruv.Y);
            int tx = ClampInt((int)Math.Floor(ru * TileGrid), 0, TileGrid - 1);
            int ty = ClampInt((int)Math.Floor(rv * TileGrid), 0, TileGrid - 1);
            uint hdr = data.TileHeaderWords[ty * TileGrid + tx];
            int lvl = (int)(hdr >> 30);

            Float4 col;
            if (lvl == 0)
            {
                BlockBC1Encoder.UnpackRgb565(hdr & 0xFFFFu, out float r, out float g, out float b);
                float a = ((hdr >> 16) & 0xFFu) * (1f / 255f);
                col = new Float4(r, g, b, a);
            }
            else
            {
                uint baseBlk = hdr & 0x3FFFFFFFu;
                float localU = Clamp01(ru * TileGrid - tx);
                float localV = Clamp01(rv * TileGrid - ty);
                int blocksPerSide = (lvl == 3) ? 4 : (lvl == 2 ? 2 : 1);
                float gx = localU * blocksPerSide;
                float gy = localV * blocksPerSide;
                int bx = ClampInt((int)Math.Floor(gx), 0, blocksPerSide - 1);
                int by = ClampInt((int)Math.Floor(gy), 0, blocksPerSide - 1);
                float fx = (gx - bx) * 8f - 0.5f;
                float fy = (gy - by) * 8f - 0.5f;

                int bOff = (int)(baseBlk + (uint)(by * blocksPerSide + bx)) * 2;
                col = BlockDctEncoder.DecodeBlock64At(data.BlockWords[bOff], data.BlockWords[bOff + 1], fx, fy, continuous);
            }

            if (data.HasVaryingAlpha && data.AlphaWords != null)
            {
                float alpha = SampleMask4BitBilinear(data.AlphaWords, data.AlphaWidth, data.AlphaHeight, ru, rv);
                col = new Float4(col.X, col.Y, col.Z, alpha);
            }
            return col;
        }

        public static RgbaImage Decode(AdaptiveDctResult data, int width, int height, bool continuous = true)
        {
            var img = new RgbaImage(width, height);
            for (int y = 0; y < height; y++)
            {
                float v = (y + 0.5f) / height;
                for (int x = 0; x < width; x++)
                {
                    float u = (x + 0.5f) / width;
                    img.SetPixel(x, y, Evaluate(data, u, v, continuous));
                }
            }
            return img;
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

        private static int ClampInt(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}
