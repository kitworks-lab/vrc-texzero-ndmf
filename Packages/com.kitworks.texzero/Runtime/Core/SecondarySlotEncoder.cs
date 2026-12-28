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
            int maxUint4Budget = 512)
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

                float[][] centroids = ClusterNormalBlocks(vecs, blockCount, dictCap, out int[] assignments, refineIters: 4);
                int actualDict = centroids.Length;
                int bpi = Math.Max(1, BitsNeeded(actualDict));

                var dictWords = new uint[actualDict * 3];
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

        private sealed class NormalCluster
        {
            public List<int> Members;
            public float[] Centroid;
            public double TotalSse;
        }

        private static float[][] ClusterNormalBlocks(float[] vecs, int count, int targetK, out int[] assignments, int refineIters)
        {
            assignments = new int[count];
            var all = new List<int>(count);
            for (int i = 0; i < count; i++) all.Add(i);

            var clusters = new List<NormalCluster>(targetK);
            clusters.Add(CreateNormalCluster(all, vecs));

            while (clusters.Count < targetK)
            {
                int best = -1;
                double bestSse = 1e-7;
                for (int c = 0; c < clusters.Count; c++)
                {
                    if (clusters[c].Members.Count >= 2 && clusters[c].TotalSse > bestSse)
                    {
                        bestSse = clusters[c].TotalSse;
                        best = c;
                    }
                }
                if (best < 0) break;
                if (!SplitNormalCluster(clusters[best], vecs, out NormalCluster left, out NormalCluster right))
                {
                    clusters[best].TotalSse = 0.0;
                    continue;
                }
                clusters[best] = left;
                clusters.Add(right);
            }

            int kCount = clusters.Count;
            var centroids = new float[kCount][];
            for (int c = 0; c < kCount; c++)
            {
                centroids[c] = clusters[c].Centroid;
                for (int m = 0; m < clusters[c].Members.Count; m++)
                    assignments[clusters[c].Members[m]] = c;
            }

            if (refineIters > 0 && kCount > 1)
            {
                var meanB = new float[count * 2];
                for (int i = 0; i < count; i++)
                {
                    float sx = 0f, sy = 0f;
                    int off = i * 32;
                    for (int k = 0; k < 16; k++) { sx += vecs[off + k * 2]; sy += vecs[off + k * 2 + 1]; }
                    meanB[i * 2] = sx * (1f / 16f);
                    meanB[i * 2 + 1] = sy * (1f / 16f);
                }

                var meanC = new float[kCount * 2];
                var accum = new double[kCount * 32];
                var counts = new int[kCount];

                for (int it = 0; it < refineIters; it++)
                {
                    for (int c = 0; c < kCount; c++)
                    {
                        float sx = 0f, sy = 0f;
                        float[] cen = centroids[c];
                        for (int k = 0; k < 16; k++) { sx += cen[k * 2]; sy += cen[k * 2 + 1]; }
                        meanC[c * 2] = sx * (1f / 16f);
                        meanC[c * 2 + 1] = sy * (1f / 16f);
                    }

                    Array.Clear(accum, 0, accum.Length);
                    Array.Clear(counts, 0, counts.Length);
                    int changed = 0;

                    for (int i = 0; i < count; i++)
                    {
                        int off = i * 32;
                        float mbx = meanB[i * 2], mby = meanB[i * 2 + 1];
                        int bestC = assignments[i];
                        float bestD = Dist32(vecs, off, centroids[bestC]);

                        for (int c = 0; c < kCount; c++)
                        {
                            float dmx = mbx - meanC[c * 2];
                            float dmy = mby - meanC[c * 2 + 1];
                            // Exact Jensen lower bound: 16 * ||mean(X) - mean(C)||^2 <= ||X - C||^2
                            if (16f * (dmx * dmx + dmy * dmy) >= bestD) continue;
                            float d = Dist32(vecs, off, centroids[c]);
                            if (d < bestD) { bestD = d; bestC = c; }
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
                            for (int d = 0; d < 32; d++) centroids[c][d] = (float)(accum[cOff + d] * inv);
                        }
                    }
                    if (changed == 0) break;
                }
            }

            return centroids;
        }

        private static NormalCluster CreateNormalCluster(List<int> members, float[] vecs)
        {
            var cen = new float[32];
            int n = members.Count;
            if (n == 0) return new NormalCluster { Members = members, Centroid = cen, TotalSse = 0.0 };
            for (int m = 0; m < n; m++)
            {
                int off = members[m] * 32;
                for (int d = 0; d < 32; d++) cen[d] += vecs[off + d];
            }
            float inv = 1f / n;
            for (int d = 0; d < 32; d++) cen[d] *= inv;
            double sse = 0.0;
            for (int m = 0; m < n; m++) sse += Dist32(vecs, members[m] * 32, cen);
            return new NormalCluster { Members = members, Centroid = cen, TotalSse = sse };
        }

        private static bool SplitNormalCluster(NormalCluster target, float[] vecs, out NormalCluster left, out NormalCluster right)
        {
            List<int> mem = target.Members;
            int n = mem.Count;
            int seedA = mem[0];
            float bestDA = -1f;
            for (int i = 0; i < n; i++)
            {
                float d = Dist32(vecs, mem[i] * 32, target.Centroid);
                if (d > bestDA) { bestDA = d; seedA = mem[i]; }
            }
            if (bestDA < 1e-8f) { left = right = null; return false; }

            int seedB = seedA;
            float bestDB = -1f;
            int offA = seedA * 32;
            for (int i = 0; i < n; i++)
            {
                float d = Dist32(vecs, mem[i] * 32, vecs, offA);
                if (d > bestDB) { bestDB = d; seedB = mem[i]; }
            }
            if (bestDB < 1e-8f) { left = right = null; return false; }

            var cA = new float[32];
            var cB = new float[32];
            Array.Copy(vecs, seedA * 32, cA, 0, 32);
            Array.Copy(vecs, seedB * 32, cB, 0, 32);

            var listA = new List<int>(n / 2 + 1);
            var listB = new List<int>(n / 2 + 1);
            for (int it = 0; it < 2; it++)
            {
                listA.Clear(); listB.Clear();
                for (int i = 0; i < n; i++)
                {
                    int idx = mem[i];
                    if (Dist32(vecs, idx * 32, cA) <= Dist32(vecs, idx * 32, cB)) listA.Add(idx);
                    else listB.Add(idx);
                }
                if (listA.Count == 0 || listB.Count == 0) { left = right = null; return false; }
                if (it == 0)
                {
                    Array.Clear(cA, 0, 32); Array.Clear(cB, 0, 32);
                    for (int i = 0; i < listA.Count; i++) { int o = listA[i] * 32; for (int d = 0; d < 32; d++) cA[d] += vecs[o + d]; }
                    for (int i = 0; i < listB.Count; i++) { int o = listB[i] * 32; for (int d = 0; d < 32; d++) cB[d] += vecs[o + d]; }
                    float invA = 1f / listA.Count, invB = 1f / listB.Count;
                    for (int d = 0; d < 32; d++) { cA[d] *= invA; cB[d] *= invB; }
                }
            }
            left = CreateNormalCluster(listA, vecs);
            right = CreateNormalCluster(listB, vecs);
            return true;
        }

        private static float Dist32(float[] a, int offA, float[] b)
        {
            float sum = 0f;
            for (int d = 0; d < 32; d++) { float diff = a[offA + d] - b[d]; sum += diff * diff; }
            return sum;
        }

        private static float Dist32(float[] a, int offA, float[] b, int offB)
        {
            float sum = 0f;
            for (int d = 0; d < 32; d++) { float diff = a[offA + d] - b[offB + d]; sum += diff * diff; }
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
