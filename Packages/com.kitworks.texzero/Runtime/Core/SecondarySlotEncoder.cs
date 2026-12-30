using System;
using System.Collections.Generic;

namespace KitWorks.TexZero.Core
{
    public sealed class PackedMask4BitResult
    {
        public string SlotPropertyName;
        public int Width;
        public int Height;
        public uint[] PackedWords; // 8 texels per uint (4-bit grayscale)
        public int TotalUint4s;
        public int TotalBytes;
        public string ContentHash;
    }

    public sealed class PackedNormal2ChResult
    {
        public int Width;
        public int Height;
        public int BitsPerChannel; // 4 (8bpp) or 8 (16bpp)
        public uint[] PackedWords; // 4 texels per uint (4bpc) or 2 texels per uint (8bpc)
        public int TotalUint4s;
        public int TotalBytes;
        public string ContentHash;
    }

    /// <summary>
    /// Phase 6 4x4 BC5 (ATI2N-96) Compressed Normal Map (Direct or VQ-BC5-96):
    /// Each 4x4 normal block = 3 uints (96 bits = 6 bpp):
    ///   w0 = x0(8) | (x1(8) << 8) | (y0(8) << 16) | (y1(8) << 24)
    ///   w1 = 16 x 2-bit X linear interpolation selectors (0, 1/3, 2/3, 1)
    ///   w2 = 16 x 2-bit Y linear interpolation selectors (0, 1/3, 2/3, 1)
    /// With VQ-BC5 (IsVq=true), fits 128x128..192x192 (4x-9x more pixels than uncompressed 64x64!) inside 4-8 KB!
    /// </summary>
    public sealed class PackedNormalBc5Result
    {
        public int Width;
        public int Height;
        public int BlocksX;
        public int BlocksY;
        public bool IsVq;
        public int DictSize;
        public int BitsPerIndex;
        /// <summary>3 uints per BC5-96 block (either direct BlocksX*BlocksY blocks, or DictSize dictionary blocks).</summary>
        public uint[] BlockWords;
        /// <summary>When IsVq==true, bit-packed dictionary indices (BitsPerIndex per block) + 1 sentinel word.</summary>
        public uint[] PackedIndexWords;
        public int TotalUint4s;
        public int TotalBytes;
        public string ContentHash;
    }

    public sealed class SecondaryScalarReduction
    {
        public Float4 MeanColor;
        public float MeanRed;
        public bool IsConstant;
        public float MaxDeviation;
    }

    /// <summary>
    /// Pure-C# encoders for secondary texture slots:
    /// - 4-bit grayscale masks (_AlphaMask, _ShadowStrengthMask, _OutlineWidthMask, _MatCapBlendMask, etc.)
    /// - 2-channel XY tangent-space normal maps (_BumpMap)
    /// - Scalar / constant reductions
    /// </summary>
    public static class SecondarySlotEncoder
    {
        public static SecondaryScalarReduction AnalyzeForReduction(RgbaImage image, float constantTolerance = 0.018f)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            SolidColorResult solid = SolidColorEncoder.Encode(image, constantTolerance);
            return new SecondaryScalarReduction
            {
                MeanColor = solid.Color,
                MeanRed = solid.Color.X,
                IsConstant = solid.WithinTolerance,
                MaxDeviation = solid.MaxAbsError
            };
        }

        /// <summary>
        /// Encodes a grayscale mask (reads R channel) at targetRes x targetRes using 4-bit packing (8 texels/uint).
        /// 64x64 = 2 KB (128 uint4), 96x96 = 4.5 KB (288 uint4), 128x128 = 8 KB (512 uint4).
        /// </summary>
        public static PackedMask4BitResult EncodeMask4Bit(
            string slotPropertyName,
            RgbaImage image,
            int targetResolution = 96,
            int maxUint4Budget = 512)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            int res = ClampInt(targetResolution, 16, 256);
            while (res > 16)
            {
                int words = (res * res + 7) / 8;
                int u4 = (words + 3) / 4;
                if (u4 <= maxUint4Budget) break;
                res = Math.Max(16, (res * 3) / 4);
            }

            RgbaImage small = image.ResizeBilinear(res, res);
            int n = res * res;
            var packed = new uint[(n + 7) / 8];
            for (int i = 0; i < n; i++)
            {
                float r = Clamp01(small.Pixels[i * 4]);
                uint q = (uint)ClampInt((int)Math.Round(r * 15f), 0, 15);
                packed[i >> 3] |= (q << ((i & 7) * 4));
            }
            int u4Count = (packed.Length + 3) / 4;
            return new PackedMask4BitResult
            {
                SlotPropertyName = slotPropertyName,
                Width = res,
                Height = res,
                PackedWords = packed,
                TotalUint4s = u4Count,
                TotalBytes = u4Count * 16,
                ContentHash = image.ComputeContentHashHex()
            };
        }

        public static float EvaluateMask4Bit(PackedMask4BitResult mask, float u, float v, bool bilinear = true)
        {
            u = u - (float)Math.Floor(u);
            v = v - (float)Math.Floor(v);
            if (!bilinear)
            {
                int x = ClampInt((int)Math.Floor(u * mask.Width), 0, mask.Width - 1);
                int y = ClampInt((int)Math.Floor(v * mask.Height), 0, mask.Height - 1);
                return FetchMask4Bit(mask, x, y);
            }

            float fx = u * mask.Width - 0.5f;
            float fy = v * mask.Height - 0.5f;
            int x0 = (int)Math.Floor(fx);
            int y0 = (int)Math.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;

            float m00 = FetchMask4Bit(mask, x0, y0);
            float m10 = FetchMask4Bit(mask, x0 + 1, y0);
            float m01 = FetchMask4Bit(mask, x0, y0 + 1);
            float m11 = FetchMask4Bit(mask, x0 + 1, y0 + 1);
            return (m00 * (1f - tx) + m10 * tx) * (1f - ty) + (m01 * (1f - tx) + m11 * tx) * ty;
        }

        public static float FetchMask4Bit(PackedMask4BitResult mask, int x, int y)
        {
            x = ClampInt(x, 0, mask.Width - 1);
            y = ClampInt(y, 0, mask.Height - 1);
            int idx = y * mask.Width + x;
            uint q = (mask.PackedWords[idx >> 3] >> ((idx & 7) * 4)) & 0xFu;
            return q / 15f;
        }

        /// <summary>
        /// Encodes a tangent-space normal map (standard R=nx*0.5+0.5, G=ny*0.5+0.5) into 2-channel XY packed words.
        /// 64x64 @ 8bpc = 8 KB (512 uint4); 64x64 @ 4bpc = 4 KB (256 uint4); 96x96 @ 4bpc = 9 KB (576 uint4).
        /// </summary>
        public static PackedNormal2ChResult EncodeNormal2Ch(
            RgbaImage normalRgba,
            int targetResolution = 64,
            int bitsPerChannel = 8,
            int maxUint4Budget = 512)
        {
            if (normalRgba == null) throw new ArgumentNullException(nameof(normalRgba));
            int bpc = bitsPerChannel >= 8 ? 8 : 4;
            int texelsPerUint = bpc == 8 ? 2 : 4;
            int res = ClampInt(targetResolution, 16, 128);

            while (res > 16)
            {
                int words = (res * res + texelsPerUint - 1) / texelsPerUint;
                int u4 = (words + 3) / 4;
                if (u4 <= maxUint4Budget) break;
                if (bpc == 8 && maxUint4Budget < 512)
                {
                    bpc = 4;
                    texelsPerUint = 4;
                    continue;
                }
                res = Math.Max(16, (res * 3) / 4);
            }

            RgbaImage small = normalRgba.ResizeBilinear(res, res);
            int n = res * res;
            var packed = new uint[(n + texelsPerUint - 1) / texelsPerUint];
            int maxQ = (1 << bpc) - 1;

            for (int i = 0; i < n; i++)
            {
                float nx = Clamp01(small.Pixels[i * 4]);
                float ny = Clamp01(small.Pixels[i * 4 + 1]);
                uint qx = (uint)ClampInt((int)Math.Round(nx * maxQ), 0, maxQ);
                uint qy = (uint)ClampInt((int)Math.Round(ny * maxQ), 0, maxQ);
                uint pair = qx | (qy << bpc);
                int wIdx = i / texelsPerUint;
                int slot = i % texelsPerUint;
                packed[wIdx] |= (pair << (slot * (bpc * 2)));
            }

            int u4Count = (packed.Length + 3) / 4;
            return new PackedNormal2ChResult
            {
                Width = res,
                Height = res,
                BitsPerChannel = bpc,
                PackedWords = packed,
                TotalUint4s = u4Count,
                TotalBytes = u4Count * 16,
                ContentHash = normalRgba.ComputeContentHashHex()
            };
        }

        public static Float3 EvaluateNormal2Ch(PackedNormal2ChResult norm, float u, float v, float bumpScale = 1f)
        {
            u = u - (float)Math.Floor(u);
            v = v - (float)Math.Floor(v);
            float fx = u * norm.Width - 0.5f;
            float fy = v * norm.Height - 0.5f;
            int x0 = (int)Math.Floor(fx);
            int y0 = (int)Math.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;

            Float2 n00 = FetchNormalXy(norm, x0, y0);
            Float2 n10 = FetchNormalXy(norm, x0 + 1, y0);
            Float2 n01 = FetchNormalXy(norm, x0, y0 + 1);
            Float2 n11 = FetchNormalXy(norm, x0 + 1, y0 + 1);

            float nx = ((n00.X * (1f - tx) + n10.X * tx) * (1f - ty) + (n01.X * (1f - tx) + n11.X * tx) * ty) * bumpScale;
            float ny = ((n00.Y * (1f - tx) + n10.Y * tx) * (1f - ty) + (n01.Y * (1f - tx) + n11.Y * tx) * ty) * bumpScale;
            float nz = (float)Math.Sqrt(Math.Max(1e-4f, 1f - Math.Min(0.9999f, nx * nx + ny * ny)));
            float len = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
            return new Float3(nx / len, ny / len, nz / len);
        }

        private static Float2 FetchNormalXy(PackedNormal2ChResult norm, int x, int y)
        {
            x = ClampInt(x, 0, norm.Width - 1);
            y = ClampInt(y, 0, norm.Height - 1);
            int idx = y * norm.Width + x;
            int bpc = norm.BitsPerChannel;
            int tpu = bpc == 8 ? 2 : 4;
            uint mask = (1u << bpc) - 1u;
            uint raw = norm.PackedWords[idx / tpu] >> ((idx % tpu) * (bpc * 2));
            float nx = (raw & mask) / (float)mask * 2f - 1f;
            float ny = ((raw >> bpc) & mask) / (float)mask * 2f - 1f;
            return new Float2(nx, ny);
        }

        // -----------------------------------------------------------------------------------------
        // Phase 6: 4x4 BC5-96 (ATI2N) & VQ-BC5-96 Compressed Normal Maps (4x-9x pixel density in 4-8 KB!)
        // -----------------------------------------------------------------------------------------
        public static PackedNormalBc5Result EncodeNormalBc5(
            RgbaImage normalRgba,
            int targetResolution = 160,
            int maxUint4Budget = 512,
            ITexZeroGpuAccelerator gpuAccelerator = null)
        {
            if (normalRgba == null) throw new ArgumentNullException(nameof(normalRgba));
            int budgetU4 = Math.Max(64, maxUint4Budget);
            int res = AlignTo4(ClampInt(targetResolution, 32, 256));

            // Check if Direct BC5-96 fits cleanly (zero VQ loss!)
            int directBlocks = (res / 4) * (res / 4);
            int directU4 = (directBlocks * 3 + 3) / 4;
            bool useVq = directU4 > budgetU4;

            int dictCap = 0;
            if (useVq)
            {
                // Pick largest resolution <= res that fits a strong VQ-BC5 dictionary (D >= 128..1024) inside budgetU4
                int[] candidates = budgetU4 > 512
                    ? new[] { 1024, 512, 384, 256, 192, 128 }
                    : new[] { 512, 384, 256, 192, 128 };
                while (res >= 64)
                {
                    int blks = (res / 4) * (res / 4);
                    bool found = false;
                    for (int ci = 0; ci < candidates.Length; ci++)
                    {
                        int d = Math.Min(candidates[ci], blks);
                        int bpi = BitsNeeded(d);
                        int dU4 = (d * 3 + 3) / 4;
                        int idxWords = (blks * bpi + 31) / 32 + 1;
                        int iU4 = (idxWords + 3) / 4;
                        if (dU4 + iU4 <= budgetU4)
                        {
                            dictCap = d;
                            found = true;
                            break;
                        }
                    }
                    if (found) break;
                    res = AlignTo4(Math.Max(32, res - 32));
                }

                if (dictCap <= 0)
                {
                    // Very tight budget: fall back to direct BC5-96 at smaller resolution
                    useVq = false;
                    while (res > 32)
                    {
                        int blks = (res / 4) * (res / 4);
                        if ((blks * 3 + 3) / 4 <= budgetU4) break;
                        res = AlignTo4(Math.Max(32, (res * 3) / 4));
                    }
                }
            }

            RgbaImage small = normalRgba.ResizeBilinear(res, res);
            int blocksX = res / 4;
            int blocksY = res / 4;
            int blockCount = blocksX * blocksY;

            if (!useVq || blockCount <= dictCap)
            {
                var words = new uint[blockCount * 3];
                bool gpuDone = false;
                if (gpuAccelerator != null && gpuAccelerator.IsAvailable)
                {
                    var vecs = new float[blockCount * 32];
                    for (int by = 0; by < blocksY; by++)
                    {
                        for (int bx = 0; bx < blocksX; bx++)
                        {
                            int dst = (by * blocksX + bx) * 32;
                            int k = 0;
                            for (int ly = 0; ly < 4; ly++)
                            {
                                int rowOff = ((by * 4 + ly) * res + bx * 4) * 4;
                                for (int lx = 0; lx < 4; lx++)
                                {
                                    int o = rowOff + lx * 4;
                                    vecs[dst + k * 2] = Clamp01(small.Pixels[o]);
                                    vecs[dst + k * 2 + 1] = Clamp01(small.Pixels[o + 1]);
                                    k++;
                                }
                            }
                        }
                    }
                    gpuDone = gpuAccelerator.TryRefineAndEncodeNormalBc5(
                        vecs, blockCount, isVq: false, centroids: null, dictSize: 0, refineIters: 0, words, outAssignments: null);
                }

                if (!gpuDone)
                {
                    Span<float> bxArr = stackalloc float[16];
                    Span<float> byArr = stackalloc float[16];

                    for (int by = 0; by < blocksY; by++)
                    {
                        for (int bx = 0; bx < blocksX; bx++)
                        {
                            int k = 0;
                            for (int ly = 0; ly < 4; ly++)
                            {
                                int rowOff = ((by * 4 + ly) * res + bx * 4) * 4;
                                for (int lx = 0; lx < 4; lx++)
                                {
                                    int o = rowOff + lx * 4;
                                    bxArr[k] = Clamp01(small.Pixels[o]);
                                    byArr[k] = Clamp01(small.Pixels[o + 1]);
                                    k++;
                                }
                            }
                            int bOff = (by * blocksX + bx) * 3;
                            EncodeBc5Block96(bxArr, byArr, out words[bOff], out words[bOff + 1], out words[bOff + 2]);
                        }
                    }
                }

                int u4 = (words.Length + 3) / 4;
                return new PackedNormalBc5Result
                {
                    Width = res,
                    Height = res,
                    BlocksX = blocksX,
                    BlocksY = blocksY,
                    IsVq = false,
                    DictSize = blockCount,
                    BitsPerIndex = 0,
                    BlockWords = words,
                    PackedIndexWords = null,
                    TotalUint4s = u4,
                    TotalBytes = u4 * 16,
                    ContentHash = normalRgba.ComputeContentHashHex()
                };
            }
            else
            {
                // Extract 32D (16x XY) block vectors and run LBG-TSVQ + global refinement
                var vecs = new float[blockCount * 32];
                for (int by = 0; by < blocksY; by++)
                {
                    for (int bx = 0; bx < blocksX; bx++)
                    {
                        int dst = (by * blocksX + bx) * 32;
                        int k = 0;
                        for (int ly = 0; ly < 4; ly++)
                        {
                            int rowOff = ((by * 4 + ly) * res + bx * 4) * 4;
                            for (int lx = 0; lx < 4; lx++)
                            {
                                int o = rowOff + lx * 4;
                                vecs[dst + k * 2] = Clamp01(small.Pixels[o]);
                                vecs[dst + k * 2 + 1] = Clamp01(small.Pixels[o + 1]);
                                k++;
                            }
                        }
                    }
                }

                int actualDict;
                uint[] dictWords;
                int[] assignments;

                bool gpuDone = false;
                if (gpuAccelerator != null && gpuAccelerator.IsAvailable)
                {
                    float[] initCentroids = BuildInitialNormalCodebookFlat(vecs, blockCount, dictCap, out actualDict);
                    dictWords = new uint[actualDict * 3];
                    assignments = new int[blockCount];
                    gpuDone = gpuAccelerator.TryRefineAndEncodeNormalBc5(
                        vecs, blockCount, isVq: true, initCentroids, actualDict, refineIters: 4, dictWords, assignments);
                }
                else
                {
                    actualDict = 0;
                    dictWords = null;
                    assignments = null;
                }

                if (!gpuDone)
                {
                    float[][] centroids = ClusterNormalBlocks(vecs, blockCount, dictCap, out assignments, refineIters: 4);
                    actualDict = centroids.Length;
                    dictWords = new uint[actualDict * 3];
                    Span<float> bxArr = stackalloc float[16];
                    Span<float> byArr = stackalloc float[16];
                    for (int c = 0; c < actualDict; c++)
                    {
                        for (int k = 0; k < 16; k++)
                        {
                            bxArr[k] = centroids[c][k * 2];
                            byArr[k] = centroids[c][k * 2 + 1];
                        }
                        EncodeBc5Block96(bxArr, byArr, out dictWords[c * 3], out dictWords[c * 3 + 1], out dictWords[c * 3 + 2]);
                    }
                }

                int bpi = Math.Max(1, BitsNeeded(actualDict));

                int totalBits = blockCount * bpi;
                var packedIdx = new uint[(totalBits + 31) / 32 + 1];
                for (int b = 0; b < blockCount; b++)
                {
                    uint idxVal = (uint)assignments[b];
                    int bitPos = b * bpi;
                    int wIdx = bitPos >> 5;
                    int bOff = bitPos & 31;
                    packedIdx[wIdx] |= (idxVal << bOff);
                    if (bOff + bpi > 32)
                        packedIdx[wIdx + 1] |= (idxVal >> (32 - bOff));
                }

                int dU4 = (dictWords.Length + 3) / 4;
                int iU4 = (packedIdx.Length + 3) / 4;
                return new PackedNormalBc5Result
                {
                    Width = res,
                    Height = res,
                    BlocksX = blocksX,
                    BlocksY = blocksY,
                    IsVq = true,
                    DictSize = actualDict,
                    BitsPerIndex = bpi,
                    BlockWords = dictWords,
                    PackedIndexWords = packedIdx,
                    TotalUint4s = dU4 + iU4,
                    TotalBytes = (dU4 + iU4) * 16,
                    ContentHash = normalRgba.ComputeContentHashHex()
                };
            }
        }

        public static void EncodeBc5Block96(
            ReadOnlySpan<float> xs, ReadOnlySpan<float> ys,
            out uint w0, out uint w1, out uint w2)
        {
            EncodeSingleChannelBc4_2Bit(xs, out uint x0, out uint x1, out w1);
            EncodeSingleChannelBc4_2Bit(ys, out uint y0, out uint y1, out w2);
            w0 = x0 | (x1 << 8) | (y0 << 16) | (y1 << 24);
        }

        private static void EncodeSingleChannelBc4_2Bit(ReadOnlySpan<float> vals, out uint qMin, out uint qMax, out uint selWord)
        {
            float mn = 1f, mx = 0f;
            for (int i = 0; i < 16; i++)
            {
                float v = Clamp01(vals[i]);
                if (v < mn) mn = v;
                if (v > mx) mx = v;
            }
            qMin = (uint)ClampInt((int)Math.Round(mn * 255f), 0, 255);
            qMax = (uint)ClampInt((int)Math.Round(mx * 255f), 0, 255);

            if (qMax == qMin)
            {
                selWord = 0u;
                return;
            }

            float e0 = qMin * (1f / 255f);
            float e1 = qMax * (1f / 255f);
            float invSpan = 3f / Math.Max(1e-6f, e1 - e0);
            uint mask = 0u;
            for (int i = 0; i < 16; i++)
            {
                float v = Clamp01(vals[i]);
                uint q = (uint)ClampInt((int)Math.Round((v - e0) * invSpan), 0, 3);
                mask |= (q << (i * 2));
            }
            selWord = mask;
        }

        public static Float2 DecodeBc5BlockTexel(uint w0, uint w1, uint w2, int lx, int ly)
        {
            float x0 = (w0 & 0xFFu) * (1f / 255f);
            float x1 = ((w0 >> 8) & 0xFFu) * (1f / 255f);
            float y0 = ((w0 >> 16) & 0xFFu) * (1f / 255f);
            float y1 = ((w0 >> 24) & 0xFFu) * (1f / 255f);
            int shift = ((ly & 3) * 4 + (lx & 3)) * 2;
            float sx = ((w1 >> shift) & 3u) * (1f / 3f);
            float sy = ((w2 >> shift) & 3u) * (1f / 3f);
            float nx = (x0 + (x1 - x0) * sx) * 2f - 1f;
            float ny = (y0 + (y1 - y0) * sy) * 2f - 1f;
            return new Float2(nx, ny);
        }

        public static Float2 FetchNormalBc5Xy(PackedNormalBc5Result norm, int x, int y)
        {
            x = ClampInt(x, 0, norm.Width - 1);
            y = ClampInt(y, 0, norm.Height - 1);
            int bIdx = (y >> 2) * norm.BlocksX + (x >> 2);
            int blockRef = bIdx;
            if (norm.IsVq)
            {
                int bitPos = bIdx * norm.BitsPerIndex;
                int wIdx = bitPos >> 5;
                int bOff = bitPos & 31;
                uint mask = (1u << norm.BitsPerIndex) - 1u;
                uint dIdx = norm.PackedIndexWords[wIdx] >> bOff;
                if (bOff + norm.BitsPerIndex > 32 && wIdx + 1 < norm.PackedIndexWords.Length)
                    dIdx |= norm.PackedIndexWords[wIdx + 1] << (32 - bOff);
                blockRef = (int)(dIdx & mask);
                if (blockRef >= norm.DictSize) blockRef = 0;
            }
            int off = blockRef * 3;
            return DecodeBc5BlockTexel(norm.BlockWords[off], norm.BlockWords[off + 1], norm.BlockWords[off + 2], x & 3, y & 3);
        }

        public static Float3 EvaluateNormalBc5(PackedNormalBc5Result norm, float u, float v, float bumpScale = 1f)
        {
            u = u - (float)Math.Floor(u);
            v = v - (float)Math.Floor(v);
            float fx = u * norm.Width - 0.5f;
            float fy = v * norm.Height - 0.5f;
            int x0 = (int)Math.Floor(fx);
            int y0 = (int)Math.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;

            Float2 n00 = FetchNormalBc5Xy(norm, x0, y0);
            Float2 n10 = FetchNormalBc5Xy(norm, x0 + 1, y0);
            Float2 n01 = FetchNormalBc5Xy(norm, x0, y0 + 1);
            Float2 n11 = FetchNormalBc5Xy(norm, x0 + 1, y0 + 1);

            float nx = ((n00.X * (1f - tx) + n10.X * tx) * (1f - ty) + (n01.X * (1f - tx) + n11.X * tx) * ty) * bumpScale;
            float ny = ((n00.Y * (1f - tx) + n10.Y * tx) * (1f - ty) + (n01.Y * (1f - tx) + n11.Y * tx) * ty) * bumpScale;
            float nz = (float)Math.Sqrt(Math.Max(1e-4f, 1f - Math.Min(0.9999f, nx * nx + ny * ny)));
            float len = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
            return new Float3(nx / len, ny / len, nz / len);
        }

        private struct NormalClusterSlice
        {
            public int Start;
            public int Count;
            public int CentroidIdx;
            public double TotalSse;
        }

        private static float[] BuildInitialNormalCodebookFlat(float[] vecs, int count, int targetK, out int actualK)
        {
            int capK = Math.Min(targetK, count);
            var perm = new int[count];
            for (int i = 0; i < count; i++) perm[i] = i;

            var flatCentroids = new float[capK * 32];
            var slices = new NormalClusterSlice[capK];
            int kCount = 1;
            slices[0] = CreateNormalSlice(perm, 0, count, 0, vecs, flatCentroids);

            var tmpA = new float[32];
            var tmpB = new float[32];

            while (kCount < capK)
            {
                int best = -1;
                double bestSse = 1e-7;
                for (int c = 0; c < kCount; c++)
                {
                    if (slices[c].Count >= 2 && slices[c].TotalSse > bestSse)
                    {
                        bestSse = slices[c].TotalSse;
                        best = c;
                    }
                }
                if (best < 0) break;

                if (!SplitNormalSlice(perm, slices[best], kCount, vecs, flatCentroids, tmpA, tmpB, out NormalClusterSlice left, out NormalClusterSlice right))
                {
                    slices[best].TotalSse = 0.0;
                    continue;
                }
                slices[best] = left;
                slices[kCount] = right;
                kCount++;
            }

            actualK = kCount;
            var ordered = new float[kCount * 32];
            for (int c = 0; c < kCount; c++)
                Array.Copy(flatCentroids, slices[c].CentroidIdx * 32, ordered, c * 32, 32);
            return ordered;
        }

        private static float[][] ClusterNormalBlocks(float[] vecs, int count, int targetK, out int[] assignments, int refineIters)
        {
            assignments = new int[count];
            var perm = new int[count];
            for (int i = 0; i < count; i++) perm[i] = i;

            var flatCentroids = new float[targetK * 32];
            var slices = new NormalClusterSlice[targetK];
            int kCount = 1;
            slices[0] = CreateNormalSlice(perm, 0, count, 0, vecs, flatCentroids);

            var tmpA = new float[32];
            var tmpB = new float[32];

            while (kCount < targetK)
            {
                int best = -1;
                double bestSse = 1e-7;
                for (int c = 0; c < kCount; c++)
                {
                    if (slices[c].Count >= 2 && slices[c].TotalSse > bestSse)
                    {
                        bestSse = slices[c].TotalSse;
                        best = c;
                    }
                }
                if (best < 0) break;

                if (!SplitNormalSlice(perm, slices[best], kCount, vecs, flatCentroids, tmpA, tmpB, out NormalClusterSlice left, out NormalClusterSlice right))
                {
                    slices[best].TotalSse = 0.0;
                    continue;
                }
                slices[best] = left;
                slices[kCount] = right;
                kCount++;
            }

            var centroids = new float[kCount][];
            for (int c = 0; c < kCount; c++)
            {
                centroids[c] = new float[32];
                Array.Copy(flatCentroids, slices[c].CentroidIdx * 32, centroids[c], 0, 32);
                int start = slices[c].Start;
                int end = start + slices[c].Count;
                for (int m = start; m < end; m++)
                    assignments[perm[m]] = c;
            }

            if (refineIters > 0 && kCount > 1)
            {
                const float InvSqrt2 = 0.70710678f;
                var meanB = new float[count * 2];
                var projB = new float[count];
                for (int i = 0; i < count; i++)
                {
                    float sx = 0f, sy = 0f;
                    int off = i * 32;
                    for (int k = 0; k < 32; k += 2) { sx += vecs[off + k]; sy += vecs[off + k + 1]; }
                    float mx = sx * (1f / 16f);
                    float my = sy * (1f / 16f);
                    meanB[i * 2] = mx;
                    meanB[i * 2 + 1] = my;
                    projB[i] = (mx + my) * InvSqrt2;
                }

                var flatC = new float[kCount * 32];
                var meanC = new float[kCount * 2];
                var projC = new float[kCount];
                var order = new int[kCount];
                var sortedProj = new float[kCount];
                var sortedMean = new float[kCount * 2];
                var sortedFlat = new float[kCount * 32];
                var accum = new double[kCount * 32];
                var counts = new int[kCount];

                for (int it = 0; it < refineIters; it++)
                {
                    for (int c = 0; c < kCount; c++)
                    {
                        float sx = 0f, sy = 0f;
                        float[] cen = centroids[c];
                        int cOff = c * 32;
                        for (int k = 0; k < 32; k += 2)
                        {
                            float vx = cen[k], vy = cen[k + 1];
                            flatC[cOff + k] = vx;
                            flatC[cOff + k + 1] = vy;
                            sx += vx; sy += vy;
                        }
                        float mx = sx * (1f / 16f);
                        float my = sy * (1f / 16f);
                        meanC[c * 2] = mx;
                        meanC[c * 2 + 1] = my;
                        projC[c] = (mx + my) * InvSqrt2;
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
                        sortedMean[s * 2] = meanC[c * 2];
                        sortedMean[s * 2 + 1] = meanC[c * 2 + 1];
                        Array.Copy(flatC, c * 32, sortedFlat, s * 32, 32);
                    }

                    Array.Clear(accum, 0, accum.Length);
                    Array.Clear(counts, 0, counts.Length);
                    int changed = 0;

                    for (int i = 0; i < count; i++)
                    {
                        int off = i * 32;
                        float mbx = meanB[i * 2], mby = meanB[i * 2 + 1];
                        float pb = projB[i];
                        int bestC = assignments[i];
                        float bestD = Dist32Flat(vecs, off, flatC, bestC * 32);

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
                                    float dmx = mbx - sortedMean[r * 2];
                                    float dmy = mby - sortedMean[r * 2 + 1];
                                    if (16f * (dmx * dmx + dmy * dmy) < bestD)
                                    {
                                        float d = Dist32FlatEarly(vecs, off, sortedFlat, r * 32, bestD);
                                        if (d < bestD) { bestD = d; bestC = order[r]; }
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
                                    float dmx = mbx - sortedMean[l * 2];
                                    float dmy = mby - sortedMean[l * 2 + 1];
                                    if (16f * (dmx * dmx + dmy * dmy) < bestD)
                                    {
                                        float d = Dist32FlatEarly(vecs, off, sortedFlat, l * 32, bestD);
                                        if (d < bestD) { bestD = d; bestC = order[l]; }
                                    }
                                    l--;
                                }
                            }
                        }

                        if (bestC != assignments[i]) { assignments[i] = bestC; changed++; }
                        counts[bestC]++;
                        int cOff = bestC * 32;
                        for (int d = 0; d < 32; d++) accum[cOff + d] += vecs[off + d];
                    }

                    for (int c = 0; c < kCount; c++)
                    {
                        if (counts[c] > 0)
                        {
                            float inv = 1f / counts[c];
                            int cOff = c * 32;
                            float[] cen = centroids[c];
                            for (int d = 0; d < 32; d++) cen[d] = (float)(accum[cOff + d] * inv);
                        }
                    }
                    if (changed == 0) break;
                }
            }

            return centroids;
        }

        private static NormalClusterSlice CreateNormalSlice(int[] perm, int start, int count, int cenIdx, float[] vecs, float[] flatCentroids)
        {
            int cOff = cenIdx * 32;
            Array.Clear(flatCentroids, cOff, 32);
            if (count == 0) return new NormalClusterSlice { Start = start, Count = 0, CentroidIdx = cenIdx, TotalSse = 0.0 };
            int end = start + count;
            for (int m = start; m < end; m++)
            {
                int off = perm[m] * 32;
                for (int d = 0; d < 32; d++) flatCentroids[cOff + d] += vecs[off + d];
            }
            float inv = 1f / count;
            for (int d = 0; d < 32; d++) flatCentroids[cOff + d] *= inv;
            double sse = 0.0;
            for (int m = start; m < end; m++) sse += Dist32Flat(vecs, perm[m] * 32, flatCentroids, cOff);
            return new NormalClusterSlice { Start = start, Count = count, CentroidIdx = cenIdx, TotalSse = sse };
        }

        private static bool SplitNormalSlice(
            int[] perm, NormalClusterSlice target, int rightCenIdx, float[] vecs, float[] flatCentroids,
            float[] cA, float[] cB, out NormalClusterSlice left, out NormalClusterSlice right)
        {
            int start = target.Start;
            int n = target.Count;
            int end = start + n;
            int cenOff = target.CentroidIdx * 32;
            int step = n > 1024 ? (n / 512) : 1;

            int seedA = perm[start];
            float bestDA = -1f;
            for (int i = start; i < end; i += step)
            {
                float d = Dist32Flat(vecs, perm[i] * 32, flatCentroids, cenOff);
                if (d > bestDA) { bestDA = d; seedA = perm[i]; }
            }
            if (bestDA < 1e-8f) { left = right = default; return false; }

            int seedB = seedA;
            float bestDB = -1f;
            int offA = seedA * 32;
            for (int i = start; i < end; i += step)
            {
                float d = Dist32Flat(vecs, perm[i] * 32, vecs, offA);
                if (d > bestDB) { bestDB = d; seedB = perm[i]; }
            }
            if (bestDB < 1e-8f) { left = right = default; return false; }

            Array.Copy(vecs, seedA * 32, cA, 0, 32);
            Array.Copy(vecs, seedB * 32, cB, 0, 32);

            // Iteration 0: update cA, cB (using strided sample when very large)
            Span<float> accA = stackalloc float[32];
            Span<float> accB = stackalloc float[32];
            int cntA = 0, cntB = 0;
            for (int i = start; i < end; i += step)
            {
                int off = perm[i] * 32;
                if (Dist32(vecs, off, cA) <= Dist32(vecs, off, cB))
                {
                    cntA++;
                    for (int d = 0; d < 32; d++) accA[d] += vecs[off + d];
                }
                else
                {
                    cntB++;
                    for (int d = 0; d < 32; d++) accB[d] += vecs[off + d];
                }
            }
            if (cntA > 0 && cntB > 0)
            {
                float invA = 1f / cntA, invB = 1f / cntB;
                for (int d = 0; d < 32; d++) { cA[d] = accA[d] * invA; cB[d] = accB[d] * invB; }
            }

            // Final exact in-place partition in perm[start..end)
            int writeLeft = start;
            for (int i = start; i < end; i++)
            {
                int idx = perm[i];
                int off = idx * 32;
                if (Dist32(vecs, off, cA) <= Dist32(vecs, off, cB))
                {
                    int tmp = perm[writeLeft];
                    perm[writeLeft] = idx;
                    perm[i] = tmp;
                    writeLeft++;
                }
            }

            int leftCount = writeLeft - start;
            int rightCount = n - leftCount;
            if (leftCount == 0 || rightCount == 0) { left = right = default; return false; }

            left = CreateNormalSlice(perm, start, leftCount, target.CentroidIdx, vecs, flatCentroids);
            right = CreateNormalSlice(perm, writeLeft, rightCount, rightCenIdx, vecs, flatCentroids);
            return true;
        }

        private static float Dist32(float[] a, int offA, float[] b)
        {
            float sum = 0f;
            for (int d = 0; d < 32; d++) { float diff = a[offA + d] - b[d]; sum += diff * diff; }
            return sum;
        }

        private static float Dist32Flat(float[] a, int offA, float[] b, int offB)
        {
            float sum = 0f;
            for (int d = 0; d < 32; d++) { float diff = a[offA + d] - b[offB + d]; sum += diff * diff; }
            return sum;
        }

        private static float Dist32FlatEarly(float[] a, int offA, float[] b, int offB, float limit)
        {
            float sum = 0f;
            for (int d = 0; d < 16; d++) { float diff = a[offA + d] - b[offB + d]; sum += diff * diff; }
            if (sum >= limit) return sum;
            for (int d = 16; d < 32; d++) { float diff = a[offA + d] - b[offB + d]; sum += diff * diff; }
            return sum;
        }

        private static int BitsNeeded(int count)
        {
            if (count <= 1) return 1;
            int bits = 0;
            int v = count - 1;
            while (v > 0) { bits++; v >>= 1; }
            return bits;
        }

        private static int AlignTo4(int v) => Math.Max(4, (v / 4) * 4);
        private static int ClampInt(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}
