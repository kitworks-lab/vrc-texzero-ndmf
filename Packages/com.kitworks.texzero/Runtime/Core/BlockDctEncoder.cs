using System;
using System.Diagnostics;

namespace KitWorks.TexZero.Core
{
    public sealed class BlockDctResult
    {
        public TexZeroDctPreset Preset;
        public int Width;
        public int Height;
        public int BlocksX;
        public int BlocksY;
        /// <summary>4 uints per 8x8 block for Dct256_2bpp (128-bit), or 2 uints per 8x8 block for Dct512_1bpp (64-bit).</summary>
        public int WordsPerBlock;
        public uint[] BlockWords;

        public bool HasVaryingAlpha;
        public int AlphaWidth;
        public int AlphaHeight;
        public uint[] AlphaWords;

        public UvCropRect UvCrop;
        public int TotalUint4s;
        public int TotalConstantBytes;
        public string ContentHash;
        public bool WasDownscaledByBudgetGuard;
        public double EncodeTimeMs;
    }

    /// <summary>
    /// GPU-JPEG Fixed-Length 8x8 YCbCr-DCT Encoder and bit-exact CPU decoder for SM 5.0 _TZ_Blob shaders.
    /// Zero training (encodes in milliseconds), zero cos() calls at runtime (precomputed 1D cosine LUT),
    /// and supports both integer (lx, ly) and continuous fractional 1D-basis evaluation inside each 8x8 block.
    ///
    /// Presets:
    /// - Dct256_2bpp: 256x256 (32x32 = 1,024 blocks x 128 bit [1 uint4] = 16 KB) -> Y DC+14 AC (u+v<=4), Cb DC+3 AC, Cr DC+3 AC + per-block scales.
    /// - Dct512_1bpp: 512x512 (64x64 = 4,096 blocks x  64 bit [uint2]  = 32 KB) -> Y DC+5 AC, Cb DC+2 AC, Cr DC+2 AC + per-block scales.
    /// </summary>
    public static class BlockDctEncoder
    {
        public const int HardMaxUint4s = BlockBC1Encoder.HardMaxUint4s;
        public const int HardMaxConstantBytes = HardMaxUint4s * 16;

        // Orthonormal 8-point 1D DCT-II basis scaled by sqrt(8):
        // B[k, n] = (k == 0 ? 1 : sqrt(2)) * cos(pi * (n + 0.5) * k / 8)
        // Forward: C[v, u] = (1/64) * sum_{y,x} f[y,x] * B[u, x] * B[v, y]
        // Inverse: f[y, x] = sum_{v,u} C[v, u] * B[u, x] * B[v, y]
        public static readonly float[,] CosLut = BuildCosLut();

        // 17-entry half-texel 1D cosine LUT for continuous evaluation over u_block in [0, 1] (m = 0..16 -> s = m * 0.5 in [0, 8]).
        // Odd indices m = 2*n + 1 match CosLut[k, n] bit-exactly; m = 0 and m = 16 hit exact block boundaries without clamping bias!
        public static readonly float[,] CosLut17 = BuildCosLut17();

        private static float[,] BuildCosLut()
        {
            var lut = new float[5, 8];
            double sqrt2 = Math.Sqrt(2.0);
            for (int k = 0; k < 5; k++)
            {
                double scale = k == 0 ? 1.0 : sqrt2;
                for (int n = 0; n < 8; n++)
                {
                    lut[k, n] = (float)(scale * Math.Cos(Math.PI * (n + 0.5) * k / 8.0));
                }
            }
            return lut;
        }

        private static float[,] BuildCosLut17()
        {
            var lut = new float[5, 17];
            double sqrt2 = Math.Sqrt(2.0);
            for (int k = 0; k < 5; k++)
            {
                double scale = k == 0 ? 1.0 : sqrt2;
                for (int m = 0; m < 17; m++)
                {
                    lut[k, m] = (float)(scale * Math.Cos(Math.PI * (m * 0.5) * k / 8.0));
                }
            }
            return lut;
        }

        public static BlockDctResult Encode(
            RgbaImage image,
            TexZeroDctPreset preset = TexZeroDctPreset.Dct256_2bpp,
            int maxConstantBytes = HardMaxConstantBytes,
            UvCropRect? uvCrop = null)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            var sw = Stopwatch.StartNew();

            UvCropRect crop = uvCrop ?? UvCropRect.Full;
            int budgetBytes = Math.Min(Math.Max(2048, maxConstantBytes), HardMaxConstantBytes);
            int budgetUint4s = budgetBytes / 16;

            ImageAnalysisMetrics metrics = ImageAnalyzer.Analyze(image);
            bool hasAlpha = metrics.HasVaryingAlpha;

            bool is1bpp = preset == TexZeroDctPreset.Dct512_1bpp;
            int wordsPerBlock = is1bpp ? 2 : 4;
            int targetRes = is1bpp ? 512 : 256;
            int res = targetRes;
            bool downscaled = false;

            while (res > 16)
            {
                int bx = res / 8;
                int blocks = bx * bx;
                int dctU4 = (blocks * wordsPerBlock + 3) / 4;
                int alphaRes = hasAlpha ? Math.Min(128, Math.Max(32, res / 4)) : 0;
                int alphaU4 = hasAlpha ? ((alphaRes * alphaRes + 31) / 32) : 0;
                if (dctU4 + alphaU4 <= budgetUint4s)
                    break;
                res = AlignTo8(Math.Max(16, (res * 3) / 4));
                downscaled = true;
            }

            RgbaImage working = image.CropAndResizeBilinear(crop, res, res);
            int blocksX = res / 8;
            int blocksY = res / 8;
            int blockCount = blocksX * blocksY;
            var blockWords = new uint[blockCount * wordsPerBlock];

            var blkY = new float[64];
            var blkCb = new float[64];
            var blkCr = new float[64];

            for (int by = 0; by < blocksY; by++)
            {
                for (int bx = 0; bx < blocksX; bx++)
                {
                    int pIdx = 0;
                    for (int ly = 0; ly < 8; ly++)
                    {
                        int py = by * 8 + ly;
                        for (int lx = 0; lx < 8; lx++)
                        {
                            int px = bx * 8 + lx;
                            int o = (py * res + px) * 4;
                            float r = Clamp01(working.Pixels[o]);
                            float g = Clamp01(working.Pixels[o + 1]);
                            float b = Clamp01(working.Pixels[o + 2]);
                            RgbToYCbCr(r, g, b, out blkY[pIdx], out blkCb[pIdx], out blkCr[pIdx]);
                            pIdx++;
                        }
                    }

                    int bOff = (by * blocksX + bx) * wordsPerBlock;
                    if (!is1bpp)
                    {
                        EncodeBlock128(blkY, blkCb, blkCr,
                            out blockWords[bOff], out blockWords[bOff + 1],
                            out blockWords[bOff + 2], out blockWords[bOff + 3]);
                    }
                    else
                    {
                        EncodeBlock64(blkY, blkCb, blkCr,
                            out blockWords[bOff], out blockWords[bOff + 1]);
                    }
                }
            }

            uint[] alphaWords = null;
            int alphaW = 0, alphaH = 0;
            if (hasAlpha)
            {
                alphaW = Math.Min(128, Math.Max(32, res / 4));
                alphaH = alphaW;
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

            int dctU4Final = (blockWords.Length + 3) / 4;
            int alphaU4Final = alphaWords != null ? (alphaWords.Length + 3) / 4 : 0;
            int totalU4 = dctU4Final + alphaU4Final;

            sw.Stop();
            return new BlockDctResult
            {
                Preset = preset,
                Width = res,
                Height = res,
                BlocksX = blocksX,
                BlocksY = blocksY,
                WordsPerBlock = wordsPerBlock,
                BlockWords = blockWords,
                HasVaryingAlpha = hasAlpha,
                AlphaWidth = alphaW,
                AlphaHeight = alphaH,
                AlphaWords = alphaWords,
                UvCrop = crop,
                TotalUint4s = totalU4,
                TotalConstantBytes = totalU4 * 16,
                ContentHash = image.ComputeContentHashHex(),
                WasDownscaledByBudgetGuard = downscaled,
                EncodeTimeMs = sw.Elapsed.TotalMilliseconds
            };
        }

        // -----------------------------------------------------------------------------------------
        // 128-bit Block Codec (Dct256_2bpp):
        //   w0: dcY(8)[0..7] | dcCb(7)[8..14] | dcCr(7)[15..21] | scaleY(5)[22..26] | scaleC(5)[27..31]
        //   w1: y10(6)[0..5] | y01(6)[6..11] | y20(5)[12..16] | y11(5)[17..21] | y02(5)[22..26] | y22(5)[27..31]
        //   w2: y30(4)[0..3] | y21(4)[4..7] | y12(4)[8..11] | y03(4)[12..15] | y40(4)[16..19] | y31(4)[20..23] | y13(4)[24..27] | y04(4)[28..31]
        //   w3: cb10(6)[0..5] | cb01(6)[6..11] | cb11(4)[12..15] | cr10(6)[16..21] | cr01(6)[22..27] | cr11(4)[28..31]
        // -----------------------------------------------------------------------------------------
        public static void EncodeBlock128(
            float[] blkY, float[] blkCb, float[] blkCr,
            out uint w0, out uint w1, out uint w2, out uint w3)
        {
            // Phase 6: Separable 1D-DCT (Row -> Col) using stackalloc (zero GC, ~4x fewer MACs, identical math!)
            Span<float> rowY = stackalloc float[40]; // 8 rows x 5 u-freqs (0..4)
            ComputeRowDct1D(blkY, 5, rowY);
            float dcY = ComputeColDctFromRows(rowY, 5, 0, 0);
            float y10 = ComputeColDctFromRows(rowY, 5, 1, 0);
            float y01 = ComputeColDctFromRows(rowY, 5, 0, 1);
            float y20 = ComputeColDctFromRows(rowY, 5, 2, 0);
            float y11 = ComputeColDctFromRows(rowY, 5, 1, 1);
            float y02 = ComputeColDctFromRows(rowY, 5, 0, 2);
            float y22 = ComputeColDctFromRows(rowY, 5, 2, 2);
            float y30 = ComputeColDctFromRows(rowY, 5, 3, 0);
            float y21 = ComputeColDctFromRows(rowY, 5, 2, 1);
            float y12 = ComputeColDctFromRows(rowY, 5, 1, 2);
            float y03 = ComputeColDctFromRows(rowY, 5, 0, 3);
            float y40 = ComputeColDctFromRows(rowY, 5, 4, 0);
            float y31 = ComputeColDctFromRows(rowY, 5, 3, 1);
            float y13 = ComputeColDctFromRows(rowY, 5, 1, 3);
            float y04 = ComputeColDctFromRows(rowY, 5, 0, 4);

            Span<float> rowC = stackalloc float[16]; // 8 rows x 2 u-freqs (0..1)
            ComputeRowDct1D(blkCb, 2, rowC);
            float dcCb = ComputeColDctFromRows(rowC, 2, 0, 0);
            float cb10 = ComputeColDctFromRows(rowC, 2, 1, 0);
            float cb01 = ComputeColDctFromRows(rowC, 2, 0, 1);
            float cb11 = ComputeColDctFromRows(rowC, 2, 1, 1);

            ComputeRowDct1D(blkCr, 2, rowC);
            float dcCr = ComputeColDctFromRows(rowC, 2, 0, 0);
            float cr10 = ComputeColDctFromRows(rowC, 2, 1, 0);
            float cr01 = ComputeColDctFromRows(rowC, 2, 0, 1);
            float cr11 = ComputeColDctFromRows(rowC, 2, 1, 1);

            float maxAcY = MaxAbs(y10, y01, y20, y11, y02, y22, y30, y21, y12, y03, y40, y31, y13, y04);
            float maxAcC = MaxAbs(cb10, cb01, cb11, cr10, cr01, cr11);

            uint qScaleY = QuantizeScale5(maxAcY, 0.004f, 0.65f);
            uint qScaleC = QuantizeScale5(maxAcC, 0.004f, 0.55f);
            float sY = DequantizeScale5(qScaleY, 0.004f, 0.65f);
            float sC = DequantizeScale5(qScaleC, 0.004f, 0.55f);

            uint qDcY = (uint)ClampInt((int)Math.Round(Clamp01(dcY) * 255f), 0, 255);
            uint qDcCb = (uint)ClampInt((int)Math.Round(Clamp01(dcCb + 0.5f) * 127f), 0, 127);
            uint qDcCr = (uint)ClampInt((int)Math.Round(Clamp01(dcCr + 0.5f) * 127f), 0, 127);

            w0 = qDcY | (qDcCb << 8) | (qDcCr << 15) | (qScaleY << 22) | (qScaleC << 27);

            w1 = QuantizeSigned(y10 / sY, 6)
               | (QuantizeSigned(y01 / sY, 6) << 6)
               | (QuantizeSigned(y20 / sY, 5) << 12)
               | (QuantizeSigned(y11 / sY, 5) << 17)
               | (QuantizeSigned(y02 / sY, 5) << 22)
               | (QuantizeSigned(y22 / sY, 5) << 27);

            w2 = QuantizeSigned(y30 / sY, 4)
               | (QuantizeSigned(y21 / sY, 4) << 4)
               | (QuantizeSigned(y12 / sY, 4) << 8)
               | (QuantizeSigned(y03 / sY, 4) << 12)
               | (QuantizeSigned(y40 / sY, 4) << 16)
               | (QuantizeSigned(y31 / sY, 4) << 20)
               | (QuantizeSigned(y13 / sY, 4) << 24)
               | (QuantizeSigned(y04 / sY, 4) << 28);

            w3 = QuantizeSigned(cb10 / sC, 6)
               | (QuantizeSigned(cb01 / sC, 6) << 6)
               | (QuantizeSigned(cb11 / sC, 4) << 12)
               | (QuantizeSigned(cr10 / sC, 6) << 16)
               | (QuantizeSigned(cr01 / sC, 6) << 22)
               | (QuantizeSigned(cr11 / sC, 4) << 28);
        }

        // -----------------------------------------------------------------------------------------
        // 64-bit Block Codec (Dct512_1bpp):
        //   w0: dcY(8)[0..7] | dcCb(6)[8..13] | dcCr(6)[14..19] | scaleY(4)[20..23] | scaleC(4)[24..27] | y11(4)[28..31]
        //   w1: y10(5)[0..4] | y01(5)[5..9] | y20(3)[10..12] | y02(3)[13..15] | cb10(4)[16..19] | cb01(4)[20..23] | cr10(4)[24..27] | cr01(4)[28..31]
        // -----------------------------------------------------------------------------------------
        public static void EncodeBlock64(
            float[] blkY, float[] blkCb, float[] blkCr,
            out uint w0, out uint w1)
        {
            // Phase 6: Separable 1D-DCT (Row -> Col) using stackalloc (zero GC, ~4x fewer MACs)
            Span<float> rowY = stackalloc float[24]; // 8 rows x 3 u-freqs (0..2)
            ComputeRowDct1D(blkY, 3, rowY);
            float dcY = ComputeColDctFromRows(rowY, 3, 0, 0);
            float y10 = ComputeColDctFromRows(rowY, 3, 1, 0);
            float y01 = ComputeColDctFromRows(rowY, 3, 0, 1);
            float y20 = ComputeColDctFromRows(rowY, 3, 2, 0);
            float y11 = ComputeColDctFromRows(rowY, 3, 1, 1);
            float y02 = ComputeColDctFromRows(rowY, 3, 0, 2);

            Span<float> rowC = stackalloc float[16]; // 8 rows x 2 u-freqs (0..1)
            ComputeRowDct1D(blkCb, 2, rowC);
            float dcCb = ComputeColDctFromRows(rowC, 2, 0, 0);
            float cb10 = ComputeColDctFromRows(rowC, 2, 1, 0);
            float cb01 = ComputeColDctFromRows(rowC, 2, 0, 1);

            ComputeRowDct1D(blkCr, 2, rowC);
            float dcCr = ComputeColDctFromRows(rowC, 2, 0, 0);
            float cr10 = ComputeColDctFromRows(rowC, 2, 1, 0);
            float cr01 = ComputeColDctFromRows(rowC, 2, 0, 1);

            float maxAcY = MaxAbs(y10, y01, y20, y11, y02);
            float maxAcC = MaxAbs(cb10, cb01, cr10, cr01);

            uint qScaleY = QuantizeScale4(maxAcY, 0.005f, 0.65f);
            uint qScaleC = QuantizeScale4(maxAcC, 0.005f, 0.55f);
            float sY = DequantizeScale4(qScaleY, 0.005f, 0.65f);
            float sC = DequantizeScale4(qScaleC, 0.005f, 0.55f);

            uint qDcY = (uint)ClampInt((int)Math.Round(Clamp01(dcY) * 255f), 0, 255);
            uint qDcCb = (uint)ClampInt((int)Math.Round(Clamp01(dcCb + 0.5f) * 63f), 0, 63);
            uint qDcCr = (uint)ClampInt((int)Math.Round(Clamp01(dcCr + 0.5f) * 63f), 0, 63);

            w0 = qDcY
               | (qDcCb << 8)
               | (qDcCr << 14)
               | (qScaleY << 20)
               | (qScaleC << 24)
               | (QuantizeSigned(y11 / sY, 4) << 28);

            w1 = QuantizeSigned(y10 / sY, 5)
               | (QuantizeSigned(y01 / sY, 5) << 5)
               | (QuantizeSigned(y20 / sY, 3) << 10)
               | (QuantizeSigned(y02 / sY, 3) << 13)
               | (QuantizeSigned(cb10 / sC, 4) << 16)
               | (QuantizeSigned(cb01 / sC, 4) << 20)
               | (QuantizeSigned(cr10 / sC, 4) << 24)
               | (QuantizeSigned(cr01 / sC, 4) << 28);
        }

        public static Float4 DecodeBlock128At(uint w0, uint w1, uint w2, uint w3, float fx, float fy, bool continuous = true)
        {
            EvalBasis1D(fx, continuous, out float cx1, out float cx2, out float cx3, out float cx4);
            EvalBasis1D(fy, continuous, out float cy1, out float cy2, out float cy3, out float cy4);

            float dcY = (w0 & 0xFFu) * (1f / 255f);
            float dcCb = ((w0 >> 8) & 0x7Fu) * (1f / 127f) - 0.5f;
            float dcCr = ((w0 >> 15) & 0x7Fu) * (1f / 127f) - 0.5f;
            float sY = DequantizeScale5((w0 >> 22) & 0x1Fu, 0.004f, 0.65f);
            float sC = DequantizeScale5((w0 >> 27) & 0x1Fu, 0.004f, 0.55f);

            float acY =
                DequantizeSigned(w1 & 0x3Fu, 6) * cx1 +
                DequantizeSigned((w1 >> 6) & 0x3Fu, 6) * cy1 +
                DequantizeSigned((w1 >> 12) & 0x1Fu, 5) * cx2 +
                DequantizeSigned((w1 >> 17) & 0x1Fu, 5) * (cx1 * cy1) +
                DequantizeSigned((w1 >> 22) & 0x1Fu, 5) * cy2 +
                DequantizeSigned((w1 >> 27) & 0x1Fu, 5) * (cx2 * cy2) +
                DequantizeSigned(w2 & 0xFu, 4) * cx3 +
                DequantizeSigned((w2 >> 4) & 0xFu, 4) * (cx2 * cy1) +
                DequantizeSigned((w2 >> 8) & 0xFu, 4) * (cx1 * cy2) +
                DequantizeSigned((w2 >> 12) & 0xFu, 4) * cy3 +
                DequantizeSigned((w2 >> 16) & 0xFu, 4) * cx4 +
                DequantizeSigned((w2 >> 20) & 0xFu, 4) * (cx3 * cy1) +
                DequantizeSigned((w2 >> 24) & 0xFu, 4) * (cx1 * cy3) +
                DequantizeSigned((w2 >> 28) & 0xFu, 4) * cy4;

            float acCb =
                DequantizeSigned(w3 & 0x3Fu, 6) * cx1 +
                DequantizeSigned((w3 >> 6) & 0x3Fu, 6) * cy1 +
                DequantizeSigned((w3 >> 12) & 0xFu, 4) * (cx1 * cy1);

            float acCr =
                DequantizeSigned((w3 >> 16) & 0x3Fu, 6) * cx1 +
                DequantizeSigned((w3 >> 22) & 0x3Fu, 6) * cy1 +
                DequantizeSigned((w3 >> 28) & 0xFu, 4) * (cx1 * cy1);

            float y = dcY + sY * acY;
            float cb = dcCb + sC * acCb;
            float cr = dcCr + sC * acCr;
            YCbCrToRgb(y, cb, cr, out float r, out float g, out float b);
            return new Float4(r, g, b, 1f);
        }

        public static Float4 DecodeBlock64At(uint w0, uint w1, float fx, float fy, bool continuous = true)
        {
            EvalBasis1DLow(fx, continuous, out float cx1, out float cx2);
            EvalBasis1DLow(fy, continuous, out float cy1, out float cy2);

            float dcY = (w0 & 0xFFu) * (1f / 255f);
            float dcCb = ((w0 >> 8) & 0x3Fu) * (1f / 63f) - 0.5f;
            float dcCr = ((w0 >> 14) & 0x3Fu) * (1f / 63f) - 0.5f;
            float sY = DequantizeScale4((w0 >> 20) & 0xFu, 0.005f, 0.65f);
            float sC = DequantizeScale4((w0 >> 24) & 0xFu, 0.005f, 0.55f);
            float y11 = DequantizeSigned((w0 >> 28) & 0xFu, 4);

            float acY =
                DequantizeSigned(w1 & 0x1Fu, 5) * cx1 +
                DequantizeSigned((w1 >> 5) & 0x1Fu, 5) * cy1 +
                DequantizeSigned((w1 >> 10) & 0x7u, 3) * cx2 +
                DequantizeSigned((w1 >> 13) & 0x7u, 3) * cy2 +
                y11 * (cx1 * cy1);

            float acCb =
                DequantizeSigned((w1 >> 16) & 0xFu, 4) * cx1 +
                DequantizeSigned((w1 >> 20) & 0xFu, 4) * cy1;

            float acCr =
                DequantizeSigned((w1 >> 24) & 0xFu, 4) * cx1 +
                DequantizeSigned((w1 >> 28) & 0xFu, 4) * cy1;

            float y = dcY + sY * acY;
            float cb = dcCb + sC * acCb;
            float cr = dcCr + sC * acCr;
            YCbCrToRgb(y, cb, cr, out float r, out float g, out float b);
            return new Float4(r, g, b, 1f);
        }

        public static Float4 Evaluate(BlockDctResult data, float u, float v, bool continuous = true)
        {
            Float2 ruv = data.UvCrop.RemapUv(u, v);
            float gx = ruv.X * data.BlocksX;
            float gy = ruv.Y * data.BlocksY;
            int bx = ClampInt((int)Math.Floor(gx), 0, data.BlocksX - 1);
            int by = ClampInt((int)Math.Floor(gy), 0, data.BlocksY - 1);
            float fx = (gx - bx) * 8f - 0.5f;
            float fy = (gy - by) * 8f - 0.5f;

            int bOff = (by * data.BlocksX + bx) * data.WordsPerBlock;
            Float4 col = data.WordsPerBlock == 4
                ? DecodeBlock128At(data.BlockWords[bOff], data.BlockWords[bOff + 1], data.BlockWords[bOff + 2], data.BlockWords[bOff + 3], fx, fy, continuous)
                : DecodeBlock64At(data.BlockWords[bOff], data.BlockWords[bOff + 1], fx, fy, continuous);

            if (data.HasVaryingAlpha && data.AlphaWords != null)
            {
                float alpha = SampleMask4BitBilinear(data.AlphaWords, data.AlphaWidth, data.AlphaHeight, ruv.X, ruv.Y);
                col = new Float4(col.X, col.Y, col.Z, alpha);
            }
            return col;
        }

        public static RgbaImage Decode(BlockDctResult data, int width, int height, bool continuous = true)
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

        private static void EvalBasis1D(float f, bool continuous, out float c1, out float c2, out float c3, out float c4)
        {
            if (!continuous)
            {
                int idx = ClampInt((int)Math.Floor(f + 0.5f), 0, 7);
                c1 = CosLut[1, idx];
                c2 = CosLut[2, idx];
                c3 = CosLut[3, idx];
                c4 = CosLut[4, idx];
                return;
            }
            // f is in [-0.5, 7.5] -> s = f + 0.5 in [0, 8] -> p = s * 2 in [0, 16]
            float p = (f + 0.5f) * 2f;
            if (p < 0f) p = 0f; else if (p > 16f) p = 16f;
            int i0 = (int)Math.Floor(p);
            if (i0 > 15) i0 = 15;
            int i1 = i0 + 1;
            float t = p - i0;
            c1 = CosLut17[1, i0] + (CosLut17[1, i1] - CosLut17[1, i0]) * t;
            c2 = CosLut17[2, i0] + (CosLut17[2, i1] - CosLut17[2, i0]) * t;
            c3 = CosLut17[3, i0] + (CosLut17[3, i1] - CosLut17[3, i0]) * t;
            c4 = CosLut17[4, i0] + (CosLut17[4, i1] - CosLut17[4, i0]) * t;
        }

        private static void EvalBasis1DLow(float f, bool continuous, out float c1, out float c2)
        {
            if (!continuous)
            {
                int idx = ClampInt((int)Math.Floor(f + 0.5f), 0, 7);
                c1 = CosLut[1, idx];
                c2 = CosLut[2, idx];
                return;
            }
            float p = (f + 0.5f) * 2f;
            if (p < 0f) p = 0f; else if (p > 16f) p = 16f;
            int i0 = (int)Math.Floor(p);
            if (i0 > 15) i0 = 15;
            int i1 = i0 + 1;
            float t = p - i0;
            c1 = CosLut17[1, i0] + (CosLut17[1, i1] - CosLut17[1, i0]) * t;
            c2 = CosLut17[2, i0] + (CosLut17[2, i1] - CosLut17[2, i0]) * t;
        }

        /// <summary>Reference direct 2D DCT-II coefficient (kept public for unit-test parity verification against Separable 1D-DCT).</summary>
        public static float ComputeDctCoeffReference2D(float[] blk, int u, int v)
        {
            float sum = 0f;
            for (int y = 0; y < 8; y++)
            {
                float cy = CosLut[v, y];
                int row = y * 8;
                float rowSum = 0f;
                for (int x = 0; x < 8; x++)
                {
                    rowSum += blk[row + x] * CosLut[u, x];
                }
                sum += rowSum * cy;
            }
            return sum * (1f / 64f);
        }

        public static void ComputeRowDct1D(float[] blk, int uCount, Span<float> rowOut)
        {
            for (int y = 0; y < 8; y++)
            {
                int srcRow = y * 8;
                int dstRow = y * uCount;
                float s0 = blk[srcRow], s1 = blk[srcRow + 1], s2 = blk[srcRow + 2], s3 = blk[srcRow + 3];
                float s4 = blk[srcRow + 4], s5 = blk[srcRow + 5], s6 = blk[srcRow + 6], s7 = blk[srcRow + 7];
                rowOut[dstRow] = s0 + s1 + s2 + s3 + s4 + s5 + s6 + s7;
                for (int u = 1; u < uCount; u++)
                {
                    rowOut[dstRow + u] =
                        s0 * CosLut[u, 0] + s1 * CosLut[u, 1] + s2 * CosLut[u, 2] + s3 * CosLut[u, 3] +
                        s4 * CosLut[u, 4] + s5 * CosLut[u, 5] + s6 * CosLut[u, 6] + s7 * CosLut[u, 7];
                }
            }
        }

        public static float ComputeColDctFromRows(ReadOnlySpan<float> rowOut, int uCount, int u, int v)
        {
            float sum =
                rowOut[0 * uCount + u] * CosLut[v, 0] +
                rowOut[1 * uCount + u] * CosLut[v, 1] +
                rowOut[2 * uCount + u] * CosLut[v, 2] +
                rowOut[3 * uCount + u] * CosLut[v, 3] +
                rowOut[4 * uCount + u] * CosLut[v, 4] +
                rowOut[5 * uCount + u] * CosLut[v, 5] +
                rowOut[6 * uCount + u] * CosLut[v, 6] +
                rowOut[7 * uCount + u] * CosLut[v, 7];
            return sum * (1f / 64f);
        }

        public static void RgbToYCbCr(float r, float g, float b, out float y, out float cb, out float cr)
        {
            y = 0.299f * r + 0.587f * g + 0.114f * b;
            cb = -0.168736f * r - 0.331264f * g + 0.5f * b;
            cr = 0.5f * r - 0.418688f * g - 0.081312f * b;
        }

        public static void YCbCrToRgb(float y, float cb, float cr, out float r, out float g, out float b)
        {
            r = Clamp01(y + 1.402f * cr);
            g = Clamp01(y - 0.344136f * cb - 0.714136f * cr);
            b = Clamp01(y + 1.772f * cb);
        }

        private static uint QuantizeScale5(float maxVal, float minScale, float span)
        {
            float norm = (maxVal - minScale) / span;
            if (norm <= 0f) return 0u;
            if (norm >= 1f) return 31u;
            // Ceiling ensures no AC coefficient exceeds quantized scale (prevents clipping)
            int q = (int)Math.Ceiling(Math.Sqrt(norm) * 31.0);
            return (uint)ClampInt(q, 0, 31);
        }

        private static float DequantizeScale5(uint q, float minScale, float span)
        {
            float t = q * (1f / 31f);
            return minScale + t * t * span;
        }

        private static uint QuantizeScale4(float maxVal, float minScale, float span)
        {
            float norm = (maxVal - minScale) / span;
            if (norm <= 0f) return 0u;
            if (norm >= 1f) return 15u;
            int q = (int)Math.Ceiling(Math.Sqrt(norm) * 15.0);
            return (uint)ClampInt(q, 0, 15);
        }

        private static float DequantizeScale4(uint q, float minScale, float span)
        {
            float t = q * (1f / 15f);
            return minScale + t * t * span;
        }

        private static uint QuantizeSigned(float normalized, int bits)
        {
            int half = (1 << (bits - 1)) - 1; // e.g., 6 bits -> 31, 5 bits -> 15, 4 bits -> 7, 3 bits -> 3
            if (normalized < -1f) normalized = -1f;
            else if (normalized > 1f) normalized = 1f;
            int q = (int)Math.Round(normalized * half);
            q = ClampInt(q, -half, half);
            return (uint)(q + half);
        }

        private static float DequantizeSigned(uint q, int bits)
        {
            int half = (1 << (bits - 1)) - 1;
            int signed = (int)q - half;
            if (signed < -half) signed = -half;
            else if (signed > half) signed = half;
            return signed / (float)half;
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

        private static float MaxAbs(params float[] vals)
        {
            float m = 0f;
            for (int i = 0; i < vals.Length; i++)
            {
                float a = Math.Abs(vals[i]);
                if (a > m) m = a;
            }
            return m;
        }

        private static int AlignTo8(int v) => Math.Max(8, (v / 8) * 8);
        private static int ClampInt(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}
