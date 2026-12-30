using System;
using System.Diagnostics;

namespace KitWorks.TexZero.Core
{
    public sealed class BlockBC1Result
    {
        public int Width;
        public int Height;
        public int BlocksX;
        public int BlocksY;
        public bool HasPunchthroughAlpha;
        public bool HasSmoothAlpha;
        public int AlphaWidth;
        public int AlphaHeight;
        public UvCropRect UvCrop;

        /// <summary>2 uints per 4x4 block: [2*b] = c0 | (c1 << 16), [2*b+1] = 16x2-bit selector mask.</summary>
        public uint[] BlockWords;

        /// <summary>Optional 4-bit alpha plane (8 texels per uint) when HasSmoothAlpha is true.</summary>
        public uint[] AlphaWords;

        public int TotalUint4s;
        public int TotalConstantBytes;
        public string ContentHash;
        public bool WasDownscaledByBudgetGuard;
        public double EncodeTimeMs;
    }

    /// <summary>
    /// High-quality pure-C# 4x4 BC1 (DXT1) block encoder and bit-exact CPU decoder designed for
    /// SM 5.0 static const uint4 runtime shader decoding (128x128 = 8 KB, 256x256 = 32 KB).
    /// Supports 4-color opaque, 1-bit punchthrough alpha, optional 4-bit smooth alpha plane, and Active-UV crop.
    /// </summary>
    public static class BlockBC1Encoder
    {
        /// <summary>Empirically verified FXC D3D11 SM 5.0 safe limit: 3840 uint4 = 61,440 bytes (60 KB).</summary>
        public const int HardMaxUint4s = 3840;
        public const int HardMaxConstantBytes = HardMaxUint4s * 16;

        public static BlockBC1Result Encode(
            RgbaImage image,
            int targetResolution = 256,
            int maxConstantBytes = HardMaxConstantBytes,
            UvCropRect? uvCrop = null,
            ITexZeroGpuAccelerator gpuAccelerator = null)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            var sw = Stopwatch.StartNew();

            UvCropRect crop = uvCrop ?? UvCropRect.Full;
            int budgetBytes = Math.Min(Math.Max(2048, maxConstantBytes), HardMaxConstantBytes);
            int budgetUint4s = budgetBytes / 16;

            // Detect alpha characteristics
            ImageAnalysisMetrics metrics = ImageAnalyzer.Analyze(image);
            bool hasSmoothAlpha = metrics.HasVaryingAlpha && !metrics.IsBinaryAlpha;
            bool hasPunchthrough = metrics.HasVaryingAlpha && metrics.IsBinaryAlpha;

            int res = AlignTo4(ClampInt(targetResolution, 16, 256));
            bool downscaled = false;

            while (res > 16)
            {
                int bx = res / 4;
                int blocks = bx * bx;
                int bc1Uint4s = (blocks + 1) / 2; // 2 blocks (4 uints) per uint4
                int alphaRes = hasSmoothAlpha ? Math.Max(16, res / 2) : 0;
                int alphaUint4s = hasSmoothAlpha ? ((alphaRes * alphaRes + 31) / 32) : 0; // 4-bit -> 32 texels per uint4
                if (bc1Uint4s + alphaUint4s <= budgetUint4s)
                    break;
                res = AlignTo4(Math.Max(16, (res * 3) / 4));
                downscaled = true;
            }

            RgbaImage working = image.CropAndResizeBilinear(crop, res, res);
            int blocksX = res / 4;
            int blocksY = res / 4;
            int blockCount = blocksX * blocksY;
            var blockWords = new uint[blockCount * 2];

            bool gpuDone = false;
            if (gpuAccelerator != null && gpuAccelerator.IsAvailable)
            {
                var blockRgba = new float[blockCount * 64];
                for (int by = 0; by < blocksY; by++)
                {
                    for (int bx = 0; bx < blocksX; bx++)
                    {
                        int dst = (by * blocksX + bx) * 64;
                        int pIdx = 0;
                        for (int ly = 0; ly < 4; ly++)
                        {
                            int py = by * 4 + ly;
                            for (int lx = 0; lx < 4; lx++)
                            {
                                int px = bx * 4 + lx;
                                int o = (py * res + px) * 4;
                                int d4 = dst + pIdx * 4;
                                blockRgba[d4] = working.Pixels[o];
                                blockRgba[d4 + 1] = working.Pixels[o + 1];
                                blockRgba[d4 + 2] = working.Pixels[o + 2];
                                blockRgba[d4 + 3] = working.Pixels[o + 3];
                                pIdx++;
                            }
                        }
                    }
                }
                gpuDone = gpuAccelerator.TryEncodeBc1Blocks(blockRgba, blockCount, hasPunchthrough, blockWords);
            }

            if (!gpuDone)
            {
                var blkR = new float[16];
                var blkG = new float[16];
                var blkB = new float[16];
                var blkA = new float[16];

                for (int by = 0; by < blocksY; by++)
                {
                    for (int bx = 0; bx < blocksX; bx++)
                    {
                        int pIdx = 0;
                        for (int ly = 0; ly < 4; ly++)
                        {
                            int py = by * 4 + ly;
                            for (int lx = 0; lx < 4; lx++)
                            {
                                int px = bx * 4 + lx;
                                int o = (py * res + px) * 4;
                                blkR[pIdx] = working.Pixels[o];
                                blkG[pIdx] = working.Pixels[o + 1];
                                blkB[pIdx] = working.Pixels[o + 2];
                                blkA[pIdx] = working.Pixels[o + 3];
                                pIdx++;
                            }
                        }

                        EncodeBlock(blkR, blkG, blkB, blkA, hasPunchthrough, out uint w0, out uint w1);
                        int bIdx = by * blocksX + bx;
                        blockWords[bIdx * 2] = w0;
                        blockWords[bIdx * 2 + 1] = w1;
                    }
                }
            }

            uint[] alphaWords = null;
            int alphaW = 0, alphaH = 0;
            if (hasSmoothAlpha)
            {
                alphaW = Math.Max(16, res / 2);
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

            int bc1U4 = (blockWords.Length + 3) / 4;
            int alphaU4 = alphaWords != null ? (alphaWords.Length + 3) / 4 : 0;
            int totalU4 = bc1U4 + alphaU4;

            sw.Stop();
            return new BlockBC1Result
            {
                Width = res,
                Height = res,
                BlocksX = blocksX,
                BlocksY = blocksY,
                HasPunchthroughAlpha = hasPunchthrough,
                HasSmoothAlpha = hasSmoothAlpha,
                AlphaWidth = alphaW,
                AlphaHeight = alphaH,
                UvCrop = crop,
                BlockWords = blockWords,
                AlphaWords = alphaWords,
                TotalUint4s = totalU4,
                TotalConstantBytes = totalU4 * 16,
                ContentHash = image.ComputeContentHashHex(),
                WasDownscaledByBudgetGuard = downscaled,
                EncodeTimeMs = sw.Elapsed.TotalMilliseconds
            };
        }

        /// <summary>
        /// Encodes a single 4x4 block into 64-bit BC1/DXT1 using covariance principal axis + least-squares refinement.
        /// </summary>
        public static void EncodeBlock(
            float[] r, float[] g, float[] b, float[] a,
            bool allowPunchthroughAlpha,
            out uint word0, out uint word1)
        {
            bool hasTransparent = false;
            int opaqueCount = 0;
            float meanR = 0f, meanG = 0f, meanB = 0f;
            float minR = 1f, minG = 1f, minB = 1f;
            float maxR = 0f, maxG = 0f, maxB = 0f;

            for (int i = 0; i < 16; i++)
            {
                if (allowPunchthroughAlpha && a[i] < 0.5f)
                {
                    hasTransparent = true;
                    continue;
                }
                float cr = Clamp01(r[i]);
                float cg = Clamp01(g[i]);
                float cb = Clamp01(b[i]);
                meanR += cr; meanG += cg; meanB += cb;
                if (cr < minR) minR = cr; if (cr > maxR) maxR = cr;
                if (cg < minG) minG = cg; if (cg > maxG) maxG = cg;
                if (cb < minB) minB = cb; if (cb > maxB) maxB = cb;
                opaqueCount++;
            }

            if (opaqueCount == 0)
            {
                // Entire block is transparent in punchthrough mode (c0 <= c1, all selectors = 3)
                word0 = 0u;
                word1 = 0xFFFFFFFFu;
                return;
            }

            meanR /= opaqueCount;
            meanG /= opaqueCount;
            meanB /= opaqueCount;

            // Compute 3x3 covariance matrix of opaque pixels and find principal axis via power iteration
            float cxx = 0f, cxy = 0f, cxz = 0f, cyy = 0f, cyz = 0f, czz = 0f;
            for (int i = 0; i < 16; i++)
            {
                if (allowPunchthroughAlpha && a[i] < 0.5f) continue;
                float dr = Clamp01(r[i]) - meanR;
                float dg = Clamp01(g[i]) - meanG;
                float db = Clamp01(b[i]) - meanB;
                cxx += dr * dr; cxy += dr * dg; cxz += dr * db;
                cyy += dg * dg; cyz += dg * db; czz += db * db;
            }

            float ax = maxR - minR;
            float ay = maxG - minG;
            float az = maxB - minB;
            float aLen = (float)Math.Sqrt(ax * ax + ay * ay + az * az);
            if (aLen < 1e-6f)
            {
                // Solid block
                uint cSolid = PackRgb565(meanR, meanG, meanB);
                if (hasTransparent)
                {
                    word0 = cSolid | (cSolid << 16); // c0 <= c1 -> 3-color + transparent
                    uint sel = 0u;
                    for (int i = 0; i < 16; i++)
                        if (a[i] < 0.5f) sel |= (3u << (i * 2));
                    word1 = sel;
                }
                else
                {
                    // Ensure c0 > c1 or c0 == c1 with selector 0 (both decode to exact cSolid)
                    word0 = cSolid | (cSolid << 16);
                    word1 = 0u;
                }
                return;
            }

            ax /= aLen; ay /= aLen; az /= aLen;
            for (int it = 0; it < 4; it++)
            {
                float nx = cxx * ax + cxy * ay + cxz * az;
                float ny = cxy * ax + cyy * ay + cyz * az;
                float nz = cxz * ax + cyz * ay + czz * az;
                float nl = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (nl < 1e-8f) break;
                ax = nx / nl; ay = ny / nl; az = nz / nl;
            }

            // Project opaque pixels onto principal axis to get initial endpoints
            float minProj = float.MaxValue, maxProj = float.MinValue;
            int minIdx = 0, maxIdx = 0;
            for (int i = 0; i < 16; i++)
            {
                if (allowPunchthroughAlpha && a[i] < 0.5f) continue;
                float proj = (Clamp01(r[i]) - meanR) * ax + (Clamp01(g[i]) - meanG) * ay + (Clamp01(b[i]) - meanB) * az;
                if (proj < minProj) { minProj = proj; minIdx = i; }
                if (proj > maxProj) { maxProj = proj; maxIdx = i; }
            }

            float e0r = Clamp01(r[maxIdx]), e0g = Clamp01(g[maxIdx]), e0b = Clamp01(b[maxIdx]);
            float e1r = Clamp01(r[minIdx]), e1g = Clamp01(g[minIdx]), e1b = Clamp01(b[minIdx]);

            // 2 iterations of alternating least-squares endpoint optimization (stackalloc -> 0 heap alloc per block!)
            bool use3Color = hasTransparent;
            Span<int> idxBuf = stackalloc int[16];
            for (int refine = 0; refine < 2; refine++)
            {
                AssignSelectors(r, g, b, a, allowPunchthroughAlpha, use3Color, e0r, e0g, e0b, e1r, e1g, e1b, idxBuf);
                RefineEndpointsLeastSquares(r, g, b, a, allowPunchthroughAlpha, use3Color, idxBuf,
                    ref e0r, ref e0g, ref e0b, ref e1r, ref e1g, ref e1b);
            }

            uint c0 = PackRgb565(e0r, e0g, e0b);
            uint c1 = PackRgb565(e1r, e1g, e1b);

            if (use3Color)
            {
                if (c0 > c1) { uint tmp = c0; c0 = c1; c1 = tmp; }
            }
            else
            {
                if (c0 < c1) { uint tmp = c0; c0 = c1; c1 = tmp; }
                else if (c0 == c1)
                {
                    word0 = c0 | (c1 << 16);
                    word1 = 0u;
                    return;
                }
            }

            // Decode exact quantized RGB565 endpoints to compute final optimal selectors
            UnpackRgb565(c0, out float p0r, out float p0g, out float p0b);
            UnpackRgb565(c1, out float p1r, out float p1g, out float p1b);

            float pr2, pg2, pb2, pr3, pg3, pb3;
            if (c0 > c1)
            {
                pr2 = (2f * p0r + p1r) / 3f; pg2 = (2f * p0g + p1g) / 3f; pb2 = (2f * p0b + p1b) / 3f;
                pr3 = (p0r + 2f * p1r) / 3f; pg3 = (p0g + 2f * p1g) / 3f; pb3 = (p0b + 2f * p1b) / 3f;
            }
            else
            {
                pr2 = 0.5f * (p0r + p1r); pg2 = 0.5f * (p0g + p1g); pb2 = 0.5f * (p0b + p1b);
                pr3 = 0f; pg3 = 0f; pb3 = 0f;
            }

            uint mask = 0u;
            for (int i = 0; i < 16; i++)
            {
                if (use3Color && a[i] < 0.5f)
                {
                    mask |= (3u << (i * 2));
                    continue;
                }
                float cr = Clamp01(r[i]), cg = Clamp01(g[i]), cb = Clamp01(b[i]);
                float d0 = Dist2(cr, cg, cb, p0r, p0g, p0b);
                float d1 = Dist2(cr, cg, cb, p1r, p1g, p1b);
                float d2 = Dist2(cr, cg, cb, pr2, pg2, pb2);
                uint best = 0u;
                float bestD = d0;
                if (d1 < bestD) { bestD = d1; best = 1u; }
                if (d2 < bestD) { bestD = d2; best = 2u; }
                if (!use3Color)
                {
                    float d3 = Dist2(cr, cg, cb, pr3, pg3, pb3);
                    if (d3 < bestD) best = 3u;
                }
                mask |= (best << (i * 2));
            }

            word0 = c0 | (c1 << 16);
            word1 = mask;
        }

        public static Float4 DecodeBlockTexel(uint word0, uint word1, int lx, int ly)
        {
            uint c0 = word0 & 0xFFFFu;
            uint c1 = word0 >> 16;
            uint sel = (word1 >> (((ly & 3) * 4 + (lx & 3)) * 2)) & 3u;

            UnpackRgb565(c0, out float r0, out float g0, out float b0);
            UnpackRgb565(c1, out float r1, out float g1, out float b1);

            if (c0 > c1)
            {
                if (sel == 0u) return new Float4(r0, g0, b0, 1f);
                if (sel == 1u) return new Float4(r1, g1, b1, 1f);
                if (sel == 2u) return new Float4((2f * r0 + r1) / 3f, (2f * g0 + g1) / 3f, (2f * b0 + b1) / 3f, 1f);
                return new Float4((r0 + 2f * r1) / 3f, (g0 + 2f * g1) / 3f, (b0 + 2f * b1) / 3f, 1f);
            }
            else
            {
                if (sel == 0u) return new Float4(r0, g0, b0, 1f);
                if (sel == 1u) return new Float4(r1, g1, b1, 1f);
                if (sel == 2u) return new Float4(0.5f * (r0 + r1), 0.5f * (g0 + g1), 0.5f * (b0 + b1), 1f);
                return new Float4(0f, 0f, 0f, 0f);
            }
        }

        public static Float4 FetchTexel(BlockBC1Result data, int x, int y)
        {
            x = ClampInt(x, 0, data.Width - 1);
            y = ClampInt(y, 0, data.Height - 1);
            int bIdx = (y >> 2) * data.BlocksX + (x >> 2);
            Float4 col = DecodeBlockTexel(data.BlockWords[bIdx * 2], data.BlockWords[bIdx * 2 + 1], x & 3, y & 3);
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

        public static Float4 Evaluate(BlockBC1Result data, float u, float v, bool bilinear = true)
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

        public static RgbaImage Decode(BlockBC1Result data, int width, int height, bool bilinear = true)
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

        public static uint PackRgb565(float r, float g, float b)
        {
            uint r5 = (uint)ClampInt((int)Math.Round(Clamp01(r) * 31f), 0, 31);
            uint g6 = (uint)ClampInt((int)Math.Round(Clamp01(g) * 63f), 0, 63);
            uint b5 = (uint)ClampInt((int)Math.Round(Clamp01(b) * 31f), 0, 31);
            return (r5 << 11) | (g6 << 5) | b5;
        }

        public static void UnpackRgb565(uint c, out float r, out float g, out float b)
        {
            r = ((c >> 11) & 31u) / 31f;
            g = ((c >> 5) & 63u) / 63f;
            b = (c & 31u) / 31f;
        }

        private static void AssignSelectors(
            float[] r, float[] g, float[] b, float[] a,
            bool allowPunch, bool use3Color,
            float e0r, float e0g, float e0b, float e1r, float e1g, float e1b,
            Span<int> idxBuf)
        {
            float p2r = use3Color ? 0.5f * (e0r + e1r) : (2f * e0r + e1r) / 3f;
            float p2g = use3Color ? 0.5f * (e0g + e1g) : (2f * e0g + e1g) / 3f;
            float p2b = use3Color ? 0.5f * (e0b + e1b) : (2f * e0b + e1b) / 3f;
            float p3r = (e0r + 2f * e1r) / 3f;
            float p3g = (e0g + 2f * e1g) / 3f;
            float p3b = (e0b + 2f * e1b) / 3f;

            for (int i = 0; i < 16; i++)
            {
                if (allowPunch && a[i] < 0.5f) { idxBuf[i] = 3; continue; }
                float cr = Clamp01(r[i]), cg = Clamp01(g[i]), cb = Clamp01(b[i]);
                float d0 = Dist2(cr, cg, cb, e0r, e0g, e0b);
                float d1 = Dist2(cr, cg, cb, e1r, e1g, e1b);
                float d2 = Dist2(cr, cg, cb, p2r, p2g, p2b);
                int best = 0; float bestD = d0;
                if (d1 < bestD) { bestD = d1; best = 1; }
                if (d2 < bestD) { bestD = d2; best = 2; }
                if (!use3Color)
                {
                    float d3 = Dist2(cr, cg, cb, p3r, p3g, p3b);
                    if (d3 < bestD) best = 3;
                }
                idxBuf[i] = best;
            }
        }

        private static void RefineEndpointsLeastSquares(
            float[] r, float[] g, float[] b, float[] a,
            bool allowPunch, bool use3Color, ReadOnlySpan<int> idxBuf,
            ref float e0r, ref float e0g, ref float e0b,
            ref float e1r, ref float e1g, ref float e1b)
        {
            double a00 = 0, a01 = 0, a11 = 0;
            double br0 = 0, br1 = 0, bg0 = 0, bg1 = 0, bb0 = 0, bb1 = 0;

            for (int i = 0; i < 16; i++)
            {
                if (allowPunch && a[i] < 0.5f) continue;
                int s = idxBuf[i];
                double w1;
                if (use3Color)
                {
                    if (s == 3) continue;
                    w1 = s == 0 ? 0.0 : (s == 1 ? 1.0 : 0.5);
                }
                else
                {
                    w1 = s == 0 ? 0.0 : (s == 1 ? 1.0 : (s == 2 ? 1.0 / 3.0 : 2.0 / 3.0));
                }
                double w0 = 1.0 - w1;
                a00 += w0 * w0;
                a01 += w0 * w1;
                a11 += w1 * w1;
                float cr = Clamp01(r[i]), cg = Clamp01(g[i]), cb = Clamp01(b[i]);
                br0 += w0 * cr; br1 += w1 * cr;
                bg0 += w0 * cg; bg1 += w1 * cg;
                bb0 += w0 * cb; bb1 += w1 * cb;
            }

            double det = a00 * a11 - a01 * a01;
            if (Math.Abs(det) < 1e-6) return;
            double invDet = 1.0 / det;
            e0r = Clamp01((float)((a11 * br0 - a01 * br1) * invDet));
            e1r = Clamp01((float)((-a01 * br0 + a00 * br1) * invDet));
            e0g = Clamp01((float)((a11 * bg0 - a01 * bg1) * invDet));
            e1g = Clamp01((float)((-a01 * bg0 + a00 * bg1) * invDet));
            e0b = Clamp01((float)((a11 * bb0 - a01 * bb1) * invDet));
            e1b = Clamp01((float)((-a01 * bb0 + a00 * bb1) * invDet));
        }

        private static float Dist2(float r0, float g0, float b0, float r1, float g1, float b1)
        {
            float dr = r0 - r1, dg = g0 - g1, db = b0 - b1;
            return dr * dr + dg * dg + db * db;
        }

        private static int AlignTo4(int v) => Math.Max(4, (v / 4) * 4);
        private static int ClampInt(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}
