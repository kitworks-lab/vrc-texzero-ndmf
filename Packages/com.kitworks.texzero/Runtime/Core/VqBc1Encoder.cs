using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace KitWorks.TexZero.Core
{
    public sealed class VqBc1Result
    {
        public int Width;
        public int Height;
        public int BlocksX;
        public int BlocksY;
        public int DictSize;
        public int BitsPerIndex;
        public bool HasPunchthroughAlpha;
        public bool HasSmoothAlpha;
        public int AlphaWidth;
        public int AlphaHeight;
        public UvCropRect UvCrop;

        /// <summary>2 uints per dictionary BC1 block (length = DictSize * 2).</summary>
        public uint[] DictBlockWords;

        /// <summary>Tightly bit-packed block indices (BitsPerIndex bits per 4x4 block).</summary>
        public uint[] PackedIndexWords;

        /// <summary>Optional 4-bit smooth alpha plane (8 texels per uint).</summary>
        public uint[] AlphaWords;

        public int TotalUint4s;
        public int TotalConstantBytes;
        public string ContentHash;
        public bool WasDownscaledByBudgetGuard;
        public double EncodeTimeMs;
    }

    /// <summary>
    /// Vector-Quantized 4x4 BC1 (VQ-BC1) runtime shader encoder achieving 256x256 - 512x512 effective resolution
    /// inside D3D11 SM 5.0's 60 KB static const uint4 budget (~13 KB for 256x256, ~28-38 KB for 512x512).
    /// Uses fast variance-weighted top-down binary splitting (LBG-TSVQ) so detailed regions (plaid, eyes, hair strands)
    /// receive dense dictionary allocation while flat areas share single blocks.
    /// </summary>
    public static class VqBc1Encoder
    {
        public const int HardMaxUint4s = BlockBC1Encoder.HardMaxUint4s;
        public const int HardMaxConstantBytes = BlockBC1Encoder.HardMaxConstantBytes;

        private sealed class Cluster
        {
            public List<int> Members;
            public float[] Centroid; // 48 RGB floats (or 64 RGBA)
            public double TotalSse;
        }

        public static VqBc1Result Encode(
            RgbaImage image,
            int targetResolution = 512,
            int maxDictSize = 1024,
            int maxConstantBytes = HardMaxConstantBytes,
            UvCropRect? uvCrop = null)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            var sw = Stopwatch.StartNew();

            UvCropRect crop = uvCrop ?? UvCropRect.Full;
            int budgetBytes = Math.Min(Math.Max(4096, maxConstantBytes), HardMaxConstantBytes);
            int budgetUint4s = budgetBytes / 16;

            ImageAnalysisMetrics metrics = ImageAnalyzer.Analyze(image);
            bool hasSmoothAlpha = metrics.HasVaryingAlpha && !metrics.IsBinaryAlpha;
            bool hasPunchthrough = metrics.HasVaryingAlpha && metrics.IsBinaryAlpha;

            int res = AlignTo4(ClampInt(targetResolution, 64, 512));
            int dictCap = ClampInt(maxDictSize, 64, 2048);
            bool downscaled = false;

            // Fit within constant buffer budget by gracefully stepping down dictCap or resolution
            while (true)
            {
                int bpi = BitsNeeded(dictCap);
                int blockCount = (res / 4) * (res / 4);
                int dictU4 = (dictCap + 1) / 2;
                int idxWords = (int)(((long)blockCount * bpi + 31L) / 32L);
                int idxU4 = (idxWords + 3) / 4;
                int alphaRes = hasSmoothAlpha ? Math.Min(128, Math.Max(32, res / 4)) : 0;
                int alphaU4 = hasSmoothAlpha ? ((alphaRes * alphaRes + 31) / 32) : 0;

                if (dictU4 + idxU4 + alphaU4 <= budgetUint4s)
                    break;

                downscaled = true;
                if (dictCap > 512)
                {
                    dictCap = dictCap > 1024 ? 1024 : 512;
                }
                else if (res > 128)
                {
                    res = res >= 512 ? 384 : (res >= 384 ? 256 : 128);
                }
                else if (dictCap > 128)
                {
                    dictCap /= 2;
                }
                else
                {
                    break;
                }
            }

            RgbaImage working = image.CropAndResizeBilinear(crop, res, res);
            int blocksX = res / 4;
            int blocksY = res / 4;
            int numBlocks = blocksX * blocksY;

            // Extract 4x4 block feature vectors (48 RGB floats per block + 16 alpha floats if punchthrough)
            var blockRgb = new float[numBlocks * 48];
            float[] blockAlpha = hasPunchthrough ? new float[numBlocks * 16] : null;
            for (int by = 0; by < blocksY; by++)
            {
                for (int bx = 0; bx < blocksX; bx++)
                {
                    int bIdx = by * blocksX + bx;
                    int dst = bIdx * 48;
                    int aDst = bIdx * 16;
                    int k = 0;
                    for (int ly = 0; ly < 4; ly++)
                    {
                        int py = by * 4 + ly;
                        for (int lx = 0; lx < 4; lx++)
                        {
                            int px = bx * 4 + lx;
                            int o = (py * res + px) * 4;
                            blockRgb[dst + k * 3] = working.Pixels[o];
                            blockRgb[dst + k * 3 + 1] = working.Pixels[o + 1];
                            blockRgb[dst + k * 3 + 2] = working.Pixels[o + 2];
                            if (hasPunchthrough) blockAlpha[aDst + k] = working.Pixels[o + 3];
                            k++;
                        }
                    }
                }
            }

            // Build dictionary via Variance-Weighted LBG-TSVQ splitting
            var allMembers = new List<int>(numBlocks);
            for (int i = 0; i < numBlocks; i++) allMembers.Add(i);

            var clusters = new List<Cluster>(dictCap);
            clusters.Add(CreateCluster(allMembers, blockRgb));

            while (clusters.Count < dictCap)
            {
                // Pick cluster with maximum TotalSse (allocates dictionary capacity to highest-detail regions!)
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

            int actualDictSize = clusters.Count;
            int bitsPerIndex = Math.Max(1, BitsNeeded(actualDictSize));

            var dictWords = new uint[actualDictSize * 2];
            var blockToDict = new int[numBlocks];

            var tmpR = new float[16];
            var tmpG = new float[16];
            var tmpB = new float[16];
            var tmpA = new float[16];

            for (int c = 0; c < actualDictSize; c++)
            {
                Cluster cl = clusters[c];
                for (int m = 0; m < cl.Members.Count; m++)
                    blockToDict[cl.Members[m]] = c;

                for (int k = 0; k < 16; k++)
                {
                    tmpR[k] = cl.Centroid[k * 3];
                    tmpG[k] = cl.Centroid[k * 3 + 1];
                    tmpB[k] = cl.Centroid[k * 3 + 2];
                    if (hasPunchthrough)
                    {
                        double aSum = 0.0;
                        for (int m = 0; m < cl.Members.Count; m++)
                            aSum += blockAlpha[cl.Members[m] * 16 + k];
                        tmpA[k] = (float)(aSum / cl.Members.Count);
                    }
                    else
                    {
                        tmpA[k] = 1f;
                    }
                }

                BlockBC1Encoder.EncodeBlock(tmpR, tmpG, tmpB, tmpA, hasPunchthrough, out uint w0, out uint w1);
                dictWords[c * 2] = w0;
                dictWords[c * 2 + 1] = w1;
            }

            // Bit-pack block indices tightly into uint[] stream
            int totalBits = numBlocks * bitsPerIndex;
            var packedIndexWords = new uint[(totalBits + 31) / 32 + 1]; // +1 safety sentinel word for branchless cross-word read
            for (int b = 0; b < numBlocks; b++)
            {
                uint idxVal = (uint)blockToDict[b];
                int bitPos = b * bitsPerIndex;
                int wIdx = bitPos >> 5;
                int bOff = bitPos & 31;
                packedIndexWords[wIdx] |= (idxVal << bOff);
                if (bOff + bitsPerIndex > 32)
                {
                    packedIndexWords[wIdx + 1] |= (idxVal >> (32 - bOff));
                }
            }

            // Optional 4-bit smooth alpha plane
            uint[] alphaWords = null;
            int alphaW = 0, alphaH = 0;
            if (hasSmoothAlpha)
            {
                alphaW = Math.Min(128, Math.Max(32, res / 4));
                alphaH = alphaW;
                RgbaImage alphaImg = image.CropAndResizeBilinear(crop, alphaW, alphaH);
                int aCount = alphaW * alphaH;
                alphaWords = new uint[(aCount + 7) / 8];
                for (int i = 0; i < aCount; i++)
                {
                    float a = Clamp01(alphaImg.Pixels[i * 4 + 3]);
                    uint q = (uint)Math.Min(15, Math.Max(0, (int)Math.Round(a * 15f)));
                    alphaWords[i >> 3] |= (q << ((i & 7) * 4));
                }
            }

            int finalDictU4 = (dictWords.Length + 3) / 4;
            int finalIdxU4 = (packedIndexWords.Length + 3) / 4;
            int finalAlphaU4 = alphaWords != null ? (alphaWords.Length + 3) / 4 : 0;
            int totalU4 = finalDictU4 + finalIdxU4 + finalAlphaU4;

            sw.Stop();
            return new VqBc1Result
            {
                Width = res,
                Height = res,
                BlocksX = blocksX,
                BlocksY = blocksY,
                DictSize = actualDictSize,
                BitsPerIndex = bitsPerIndex,
                HasPunchthroughAlpha = hasPunchthrough,
                HasSmoothAlpha = hasSmoothAlpha,
                AlphaWidth = alphaW,
                AlphaHeight = alphaH,
                UvCrop = crop,
                DictBlockWords = dictWords,
                PackedIndexWords = packedIndexWords,
                AlphaWords = alphaWords,
                TotalUint4s = totalU4,
                TotalConstantBytes = totalU4 * 16,
                ContentHash = image.ComputeContentHashHex(),
                WasDownscaledByBudgetGuard = downscaled,
                EncodeTimeMs = sw.Elapsed.TotalMilliseconds
            };
        }

        public static Float4 FetchTexel(VqBc1Result data, int x, int y)
        {
            x = ClampInt(x, 0, data.Width - 1);
            y = ClampInt(y, 0, data.Height - 1);
            int bIdx = (y >> 2) * data.BlocksX + (x >> 2);
            int bitPos = bIdx * data.BitsPerIndex;
            int wIdx = bitPos >> 5;
            int bOff = bitPos & 31;
            uint mask = (1u << data.BitsPerIndex) - 1u;
            uint dictIdx = data.PackedIndexWords[wIdx] >> bOff;
            if (bOff + data.BitsPerIndex > 32 && wIdx + 1 < data.PackedIndexWords.Length)
                dictIdx |= data.PackedIndexWords[wIdx + 1] << (32 - bOff);
            dictIdx &= mask;
            if (dictIdx >= (uint)data.DictSize) dictIdx = 0u;

            Float4 col = BlockBC1Encoder.DecodeBlockTexel(
                data.DictBlockWords[dictIdx * 2],
                data.DictBlockWords[dictIdx * 2 + 1],
                x & 3, y & 3);

            if (data.HasSmoothAlpha && data.AlphaWords != null)
            {
                int ax = ClampInt((x * data.AlphaWidth) / data.Width, 0, data.AlphaWidth - 1);
                int ay = ClampInt((y * data.AlphaHeight) / data.Height, 0, data.AlphaHeight - 1);
                int aIdx = ay * data.AlphaWidth + ax;
                uint q = (data.AlphaWords[aIdx >> 3] >> ((aIdx & 7) * 4)) & 0xFu;
                col = new Float4(col.X, col.Y, col.Z, q / 15f);
            }
            return col;
        }

        public static Float4 Evaluate(VqBc1Result data, float u, float v, bool bilinear = true)
        {
            Float2 ruv = data.UvCrop.RemapUv(u, v);
            if (!bilinear)
            {
                int x = ClampInt((int)Math.Floor(ruv.X * data.Width), 0, data.Width - 1);
                int y = ClampInt((int)Math.Floor(ruv.Y * data.Height), 0, data.Height - 1);
                return FetchTexel(data, x, y);
            }

            float fx = ruv.X * data.Width - 0.5f;
            float fy = ruv.Y * data.Height - 0.5f;
            int x0 = (int)Math.Floor(fx);
            int y0 = (int)Math.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;

            Float4 c00 = FetchTexel(data, x0, y0);
            Float4 c10 = FetchTexel(data, x0 + 1, y0);
            Float4 c01 = FetchTexel(data, x0, y0 + 1);
            Float4 c11 = FetchTexel(data, x0 + 1, y0 + 1);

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

        public static RgbaImage Decode(VqBc1Result data, int width, int height, bool bilinear = true)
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
                int off = members[m] * 48;
                for (int d = 0; d < 48; d++)
                {
                    float diff = blockRgb[off + d] - centroid[d];
                    sse += diff * diff;
                }
            }
            return new Cluster { Members = members, Centroid = centroid, TotalSse = sse };
        }

        private static bool SplitCluster(Cluster target, float[] blockRgb, out Cluster left, out Cluster right)
        {
            List<int> members = target.Members;
            int n = members.Count;
            float[] cen = target.Centroid;

            // Find farthest member from centroid as seed A, then farthest from seed A as seed B
            int seedA = members[0];
            float bestDA = -1f;
            for (int i = 0; i < n; i++)
            {
                float d = Dist48(blockRgb, members[i] * 48, cen);
                if (d > bestDA) { bestDA = d; seedA = members[i]; }
            }
            if (bestDA < 1e-8f)
            {
                left = right = null;
                return false;
            }

            int offA = seedA * 48;
            int seedB = seedA;
            float bestDB = -1f;
            for (int i = 0; i < n; i++)
            {
                float d = Dist48(blockRgb, members[i] * 48, blockRgb, offA);
                if (d > bestDB) { bestDB = d; seedB = members[i]; }
            }
            if (bestDB < 1e-8f)
            {
                left = right = null;
                return false;
            }

            var cA = new float[48];
            var cB = new float[48];
            Array.Copy(blockRgb, seedA * 48, cA, 0, 48);
            Array.Copy(blockRgb, seedB * 48, cB, 0, 48);

            var listA = new List<int>(n / 2 + 1);
            var listB = new List<int>(n / 2 + 1);

            // 2 iterations of fast local 2-means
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
                if (listA.Count == 0 || listB.Count == 0)
                {
                    left = right = null;
                    return false;
                }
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
            for (int d = 0; d < 48; d++)
            {
                float diff = a[offA + d] - b[d];
                sum += diff * diff;
            }
            return sum;
        }

        private static float Dist48(float[] a, int offA, float[] b, int offB)
        {
            float sum = 0f;
            for (int d = 0; d < 48; d++)
            {
                float diff = a[offA + d] - b[offB + d];
                sum += diff * diff;
            }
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
