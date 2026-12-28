using System;
using System.Diagnostics;

namespace KitWorks.TexZero.Core
{
    /// <summary>
    /// Material-specific 2-layer residual Tiny SR-CNN weights (9 -> 8 -> 4 -> 1 LeakyReLU, 121 floats
    /// packed into 31 float4 = 496 bytes, 0.00 MB VRAM) trained single-threaded against the original
    /// high-resolution (2048px / 1024px) teacher texture.
    /// </summary>
    public sealed class TinySrCnnResult
    {
        public const int InputDim = 9;
        public const int Hidden1 = 8;
        public const int Hidden2 = 4;
        public const int TotalParams = 121;
        public const int PackedFloat4Count = 31; // 31 * 16 B = 496 bytes!
        public const int Fast5InputDim = 4;
        public const int Fast5Hidden = 4;
        public const int Fast5TotalParams = 24;
        public const int Fast5PackedFloat4Count = 6; // 6 * 16 B = 96 bytes!
        public const float LeakySlope = 0.1f;
        public const float MaxResidualClamp = 0.22f;

        public readonly Float4[] PackedWeights;
        public readonly bool IsFast5;
        public readonly double ValPsnrBeforeDb;
        public readonly double ValPsnrAfterDb;
        public readonly double ValPsnrGainDb;
        public readonly float RecommendedGain;
        public readonly bool FallbackTriggered;
        public readonly int TrainPatchCount;
        public readonly int ValPatchCount;
        public readonly int EpochsRun;
        public readonly double TrainTimeMs;

        public int ConstantBytes => (PackedWeights != null ? PackedWeights.Length : (IsFast5 ? Fast5PackedFloat4Count : PackedFloat4Count)) * 16;

        public TinySrCnnResult(
            Float4[] packedWeights,
            double valPsnrBeforeDb,
            double valPsnrAfterDb,
            float recommendedGain,
            bool fallbackTriggered,
            int trainPatchCount,
            int valPatchCount,
            int epochsRun,
            double trainTimeMs,
            bool isFast5 = false)
        {
            IsFast5 = isFast5;
            PackedWeights = packedWeights ?? (isFast5 ? CreateZeroFast5Weights() : CreateZeroWeights());
            ValPsnrBeforeDb = valPsnrBeforeDb;
            ValPsnrAfterDb = valPsnrAfterDb;
            ValPsnrGainDb = valPsnrAfterDb - valPsnrBeforeDb;
            RecommendedGain = recommendedGain;
            FallbackTriggered = fallbackTriggered;
            TrainPatchCount = trainPatchCount;
            ValPatchCount = valPatchCount;
            EpochsRun = epochsRun;
            TrainTimeMs = trainTimeMs;
        }

        public static Float4[] CreateZeroWeights()
        {
            var arr = new Float4[PackedFloat4Count];
            for (int i = 0; i < arr.Length; i++) arr[i] = Float4.Zero;
            return arr;
        }

        public static Float4[] CreateZeroFast5Weights()
        {
            var arr = new Float4[Fast5PackedFloat4Count];
            for (int i = 0; i < arr.Length; i++) arr[i] = Float4.Zero;
            return arr;
        }

        public static TinySrCnnResult CreateIdentityFallback(double valPsnrDb, double trainTimeMs, bool isFast5 = false)
        {
            return new TinySrCnnResult(
                isFast5 ? CreateZeroFast5Weights() : CreateZeroWeights(),
                valPsnrDb,
                valPsnrDb,
                recommendedGain: 0f,
                fallbackTriggered: true,
                trainPatchCount: 0,
                valPatchCount: 0,
                epochsRun: 0,
                trainTimeMs: trainTimeMs,
                isFast5: isFast5);
        }
    }

    /// <summary>
    /// 100% single-threaded deterministic C# Adam trainer for per-material Tiny SR-CNN (Phase 9 ⑤).
    /// Learns to predict high-resolution luma residual DeltaY from the 3x3 decoded neighborhood
    /// using the full-resolution (2048px / 1024px) source image as teacher.
    /// </summary>
    public static class TinySrCnnTrainer
    {
        public static TinySrCnnResult Train(
            RgbaImage highResTeacher,
            RgbaImage decodedStudent,
            int totalPatches = 6144,
            int epochs = 100,
            bool simulateAntiMosaicOnStudent = true,
            float antiMosaicStrength = 0.85f,
            uint seed = 0x7E905211u,
            bool[] activeTileMask = null)
        {
            if (highResTeacher == null) throw new ArgumentNullException(nameof(highResTeacher));
            if (decodedStudent == null) throw new ArgumentNullException(nameof(decodedStudent));

            var sw = Stopwatch.StartNew();

            RgbaImage studentWork = (simulateAntiMosaicOnStudent && antiMosaicStrength > 0.02f)
                ? ApplyAntiMosaicSimulation(decodedStudent, antiMosaicStrength)
                : decodedStudent;

            int swW = studentWork.Width;
            int swH = studentWork.Height;
            if (swW < 4 || swH < 4)
            {
                sw.Stop();
                return TinySrCnnResult.CreateIdentityFallback(99.99, sw.Elapsed.TotalMilliseconds);
            }

            // Precompute student luminance grid for O(1) patch extraction
            var stuLuma = new float[swW * swH];
            float[] spx = studentWork.Pixels;
            for (int i = 0; i < stuLuma.Length; i++)
            {
                int o = i * 4;
                stuLuma[i] = 0.299f * spx[o] + 0.587f * spx[o + 1] + 0.114f * spx[o + 2];
            }

            int twW = highResTeacher.Width;
            int twH = highResTeacher.Height;
            var teaLuma = new float[twW * twH];
            float[] tpx = highResTeacher.Pixels;
            for (int i = 0; i < teaLuma.Length; i++)
            {
                int o = i * 4;
                teaLuma[i] = 0.299f * tpx[o] + 0.587f * tpx[o + 1] + 0.114f * tpx[o + 2];
            }

            // Collect candidate high-detail pixels (importance sampling) and uniform pixels
            int maxPixels = swW * swH;
            int targetPatches = Math.Max(256, Math.Min(totalPatches, maxPixels * 2));
            int importantTarget = (targetPatches * 3) / 4;

            bool hasActiveMask = activeTileMask != null && activeTileMask.Length == 1024;
            Func<int, int, bool> isActivePixel = (px, py) =>
            {
                if (!hasActiveMask) return true;
                int tx = (px * 32) / swW; if (tx < 0) tx = 0; else if (tx > 31) tx = 31;
                int ty = (py * 32) / swH; if (ty < 0) ty = 0; else if (ty > 31) ty = 31;
                return activeTileMask[ty * 32 + tx];
            };

            // Sub-grid stride so scanning 1024x1024 stays < 25ms single-threaded
            int stride = (swW >= 768) ? 2 : 1;
            int candCap = ((swW / stride) * (swH / stride));
            var highGradCoords = new int[Math.Min(candCap, 131072)];
            int highGradCount = 0;
            var activeCoords = hasActiveMask ? new int[Math.Min(candCap, 131072)] : null;
            int activeCoordCount = 0;

            for (int y = 1; y < swH - 1; y += stride)
            {
                int r0 = (y - 1) * swW;
                int r1 = y * swW;
                int r2 = (y + 1) * swW;
                for (int x = 1; x < swW - 1; x += stride)
                {
                    if (!isActivePixel(x, y)) continue;
                    if (activeCoords != null && activeCoordCount < activeCoords.Length)
                    {
                        activeCoords[activeCoordCount++] = (y << 16) | x;
                    }
                    float c = stuLuma[r1 + x];
                    float mn = c, mx = c;
                    float v;
                    v = stuLuma[r0 + x]; if (v < mn) mn = v; if (v > mx) mx = v;
                    v = stuLuma[r2 + x]; if (v < mn) mn = v; if (v > mx) mx = v;
                    v = stuLuma[r1 + x - 1]; if (v < mn) mn = v; if (v > mx) mx = v;
                    v = stuLuma[r1 + x + 1]; if (v < mn) mn = v; if (v > mx) mx = v;
                    if (mx - mn > 0.025f && highGradCount < highGradCoords.Length)
                    {
                        highGradCoords[highGradCount++] = (y << 16) | x;
                    }
                }
            }

            // Deterministic XorShift32 PRNG
            uint rng = seed == 0u ? 0x7E905211u : seed;
            Func<uint> nextU32 = () =>
            {
                rng ^= rng << 13;
                rng ^= rng >> 17;
                rng ^= rng << 5;
                return rng;
            };
            Func<float> nextFloat = () => (nextU32() & 0x00FFFFFFu) * (1f / 16777216f);

            var featX = new float[targetPatches * TinySrCnnResult.InputDim];
            var gates = new float[targetPatches];
            var targetDelta = new float[targetPatches];

            float invSwW = 1f / swW;
            float invSwH = 1f / swH;
            bool subTexelJitter = (twW > swW || twH > swH);

            for (int p = 0; p < targetPatches; p++)
            {
                float u, v;
                if (p < importantTarget && highGradCount > 0)
                {
                    int packed = highGradCoords[(int)(nextU32() % (uint)highGradCount)];
                    int px = packed & 0xFFFF;
                    int py = packed >> 16;
                    float jx = subTexelJitter ? (nextFloat() - 0.5f) * 0.75f : 0f;
                    float jy = subTexelJitter ? (nextFloat() - 0.5f) * 0.75f : 0f;
                    u = Clamp01((px + 0.5f + jx) * invSwW);
                    v = Clamp01((py + 0.5f + jy) * invSwH);
                }
                else if (activeCoords != null && activeCoordCount > 0)
                {
                    int packed = activeCoords[(int)(nextU32() % (uint)activeCoordCount)];
                    int px = packed & 0xFFFF;
                    int py = packed >> 16;
                    u = Clamp01((px + 0.5f) * invSwW);
                    v = Clamp01((py + 0.5f) * invSwH);
                }
                else
                {
                    u = (1.5f + nextFloat() * (swW - 3f)) * invSwW;
                    v = (1.5f + nextFloat() * (swH - 3f)) * invSwH;
                }

                float y0 = SampleLumaBilinear(stuLuma, swW, swH, u - invSwW, v - invSwH);
                float y1 = SampleLumaBilinear(stuLuma, swW, swH, u, v - invSwH);
                float y2 = SampleLumaBilinear(stuLuma, swW, swH, u + invSwW, v - invSwH);
                float y3 = SampleLumaBilinear(stuLuma, swW, swH, u - invSwW, v);
                float y4 = SampleLumaBilinear(stuLuma, swW, swH, u, v);
                float y5 = SampleLumaBilinear(stuLuma, swW, swH, u + invSwW, v);
                float y6 = SampleLumaBilinear(stuLuma, swW, swH, u - invSwW, v + invSwH);
                float y7 = SampleLumaBilinear(stuLuma, swW, swH, u, v + invSwH);
                float y8 = SampleLumaBilinear(stuLuma, swW, swH, u + invSwW, v + invSwH);

                float mn = y4, mx = y4;
                if (y0 < mn) mn = y0; if (y0 > mx) mx = y0;
                if (y1 < mn) mn = y1; if (y1 > mx) mx = y1;
                if (y2 < mn) mn = y2; if (y2 > mx) mx = y2;
                if (y3 < mn) mn = y3; if (y3 > mx) mx = y3;
                if (y5 < mn) mn = y5; if (y5 > mx) mx = y5;
                if (y6 < mn) mn = y6; if (y6 > mx) mx = y6;
                if (y7 < mn) mn = y7; if (y7 > mx) mx = y7;
                if (y8 < mn) mn = y8; if (y8 > mx) mx = y8;
                float cRng = mx - mn;

                int fOff = p * TinySrCnnResult.InputDim;
                featX[fOff + 0] = y0 - y4;
                featX[fOff + 1] = y1 - y4;
                featX[fOff + 2] = y2 - y4;
                featX[fOff + 3] = y3 - y4;
                featX[fOff + 4] = y5 - y4;
                featX[fOff + 5] = y6 - y4;
                featX[fOff + 6] = y7 - y4;
                featX[fOff + 7] = y8 - y4;
                featX[fOff + 8] = cRng;

                gates[p] = Clamp01((cRng - 0.015f) * 18.0f);

                float yGt = SampleLumaBilinear(teaLuma, twW, twH, u, v);
                float diff = yGt - y4;
                if (diff < -TinySrCnnResult.MaxResidualClamp) diff = -TinySrCnnResult.MaxResidualClamp;
                else if (diff > TinySrCnnResult.MaxResidualClamp) diff = TinySrCnnResult.MaxResidualClamp;
                targetDelta[p] = diff;
            }

            // Deterministic Fisher-Yates shuffle so train/val split has identical distribution
            var order = new int[targetPatches];
            for (int i = 0; i < targetPatches; i++) order[i] = i;
            for (int i = targetPatches - 1; i > 0; i--)
            {
                int j = (int)(nextU32() % (uint)(i + 1));
                int tmp = order[i]; order[i] = order[j]; order[j] = tmp;
            }

            int valCount = Math.Max(64, targetPatches / 5);
            int trainCount = targetPatches - valCount;

            // Compute baseline validation MSE & PSNR (before SR-CNN)
            double valMseBefore = 0.0;
            for (int vi = 0; vi < valCount; vi++)
            {
                double d = targetDelta[order[trainCount + vi]];
                valMseBefore += d * d;
            }
            valMseBefore /= valCount;
            double valPsnrBefore = valMseBefore <= 1e-10 ? 99.99 : Math.Min(99.99, 10.0 * Math.Log10(1.0 / valMseBefore));

            // Flat / already near-lossless image -> skip training cleanly
            if (valMseBefore < 1e-7 || highGradCount < 16)
            {
                sw.Stop();
                return TinySrCnnResult.CreateIdentityFallback(valPsnrBefore, sw.Elapsed.TotalMilliseconds);
            }

            // Flat parameter vector (121 floats):
            //   [0..71]   W1 (8 x 9)
            //   [72..79]  b1 (8)
            //   [80..111] W2 (4 x 8)
            //   [112..115] b2 (4)
            //   [116..119] W3 (4)
            //   [120]     b3 (1)
            const int NParams = TinySrCnnResult.TotalParams;
            const int OffB1 = 72;
            const int OffW2 = 80;
            const int OffB2 = 112;
            const int OffW3 = 116;
            const int OffB3 = 120;

            var theta = new float[NParams];
            var grad = new float[NParams];
            var adamM = new float[NParams];
            var adamV = new float[NParams];
            var bestTheta = new float[NParams];

            // Xavier/He deterministic initialization (near-zero output layer so epoch 0 starts cleanly at baseline PSNR!)
            float s1 = (float)Math.Sqrt(2.0 / 9.0);
            for (int i = 0; i < 72; i++) theta[i] = (nextFloat() * 2f - 1f) * s1;
            float s2 = (float)Math.Sqrt(2.0 / 8.0);
            for (int i = 0; i < 32; i++) theta[OffW2 + i] = (nextFloat() * 2f - 1f) * s2;
            for (int i = 0; i < 4; i++) theta[OffW3 + i] = (nextFloat() * 2f - 1f) * 0.008f;

            double bestValMse = valMseBefore;
            Array.Copy(theta, bestTheta, NParams);

            const int batchSize = 128;
            const float beta1 = 0.9f;
            const float beta2 = 0.999f;
            const float eps = 1e-8f;
            const float weightDecay = 5e-5f;
            int adamStep = 0;

            var z1 = new float[8];
            var a1 = new float[8];
            var z2 = new float[4];
            var a2 = new float[4];
            var dz2 = new float[4];
            var dz1 = new float[8];

            int clampedEpochs = Math.Max(10, Math.Min(250, epochs));
            for (int ep = 0; ep < clampedEpochs; ep++)
            {
                // Calibrated cosine learning rate 0.0035 -> 0.0002 (never overshoots subtle 30-40 dB real-texture residuals!)
                float progress = (float)ep / Math.Max(1, clampedEpochs - 1);
                float lr = 0.0002f + 0.5f * (0.0035f - 0.0002f) * (1f + (float)Math.Cos(Math.PI * progress));

                // Deterministic per-epoch shuffle of training slice
                for (int i = trainCount - 1; i > 0; i--)
                {
                    int j = (int)(nextU32() % (uint)(i + 1));
                    int tmp = order[i]; order[i] = order[j]; order[j] = tmp;
                }

                for (int bStart = 0; bStart < trainCount; bStart += batchSize)
                {
                    int bEnd = Math.Min(trainCount, bStart + batchSize);
                    int bCnt = bEnd - bStart;
                    Array.Clear(grad, 0, NParams);

                    for (int bi = bStart; bi < bEnd; bi++)
                    {
                        int pIdx = order[bi];
                        float gate = gates[pIdx];
                        if (gate <= 1e-5f) continue;

                        int fOff = pIdx * 9;

                        // Forward L1: 9 -> 8
                        for (int h = 0; h < 8; h++)
                        {
                            int wOff = h * 9;
                            float sum = theta[OffB1 + h]
                                + theta[wOff + 0] * featX[fOff + 0]
                                + theta[wOff + 1] * featX[fOff + 1]
                                + theta[wOff + 2] * featX[fOff + 2]
                                + theta[wOff + 3] * featX[fOff + 3]
                                + theta[wOff + 4] * featX[fOff + 4]
                                + theta[wOff + 5] * featX[fOff + 5]
                                + theta[wOff + 6] * featX[fOff + 6]
                                + theta[wOff + 7] * featX[fOff + 7]
                                + theta[wOff + 8] * featX[fOff + 8];
                            z1[h] = sum;
                            a1[h] = sum >= 0f ? sum : sum * TinySrCnnResult.LeakySlope;
                        }

                        // Forward L2: 8 -> 4
                        for (int j = 0; j < 4; j++)
                        {
                            int wOff = OffW2 + j * 8;
                            float sum = theta[OffB2 + j]
                                + theta[wOff + 0] * a1[0]
                                + theta[wOff + 1] * a1[1]
                                + theta[wOff + 2] * a1[2]
                                + theta[wOff + 3] * a1[3]
                                + theta[wOff + 4] * a1[4]
                                + theta[wOff + 5] * a1[5]
                                + theta[wOff + 6] * a1[6]
                                + theta[wOff + 7] * a1[7];
                            z2[j] = sum;
                            a2[j] = sum >= 0f ? sum : sum * TinySrCnnResult.LeakySlope;
                        }

                        // Forward L3: 4 -> 1
                        float rawOut = theta[OffB3]
                            + theta[OffW3 + 0] * a2[0]
                            + theta[OffW3 + 1] * a2[1]
                            + theta[OffW3 + 2] * a2[2]
                            + theta[OffW3 + 3] * a2[3];
                        float pred = rawOut * gate;

                        // Huber-smoothed L2 gradient (prevents single outlier edges destabilizing weights)
                        float err = pred - targetDelta[pIdx];
                        float dLossDPred = err;
                        if (dLossDPred > 0.15f) dLossDPred = 0.15f;
                        else if (dLossDPred < -0.15f) dLossDPred = -0.15f;
                        float dRaw = dLossDPred * gate;

                        // Backprop L3
                        grad[OffB3] += dRaw;
                        for (int j = 0; j < 4; j++)
                        {
                            grad[OffW3 + j] += dRaw * a2[j];
                            float da2 = dRaw * theta[OffW3 + j];
                            dz2[j] = z2[j] >= 0f ? da2 : da2 * TinySrCnnResult.LeakySlope;
                        }

                        // Backprop L2
                        for (int h = 0; h < 8; h++) dz1[h] = 0f;
                        for (int j = 0; j < 4; j++)
                        {
                            float dj = dz2[j];
                            grad[OffB2 + j] += dj;
                            int wOff = OffW2 + j * 8;
                            for (int h = 0; h < 8; h++)
                            {
                                grad[wOff + h] += dj * a1[h];
                                dz1[h] += dj * theta[wOff + h];
                            }
                        }

                        // Backprop L1
                        for (int h = 0; h < 8; h++)
                        {
                            float dh = z1[h] >= 0f ? dz1[h] : dz1[h] * TinySrCnnResult.LeakySlope;
                            grad[OffB1 + h] += dh;
                            int wOff = h * 9;
                            for (int i = 0; i < 9; i++)
                            {
                                grad[wOff + i] += dh * featX[fOff + i];
                            }
                        }
                    }

                    // Adam update with tiny L2 decay
                    adamStep++;
                    float invB = 2f / bCnt;
                    float bc1 = 1f - (float)Math.Pow(beta1, adamStep);
                    float bc2 = 1f - (float)Math.Pow(beta2, adamStep);

                    for (int k = 0; k < NParams; k++)
                    {
                        float g = grad[k] * invB + weightDecay * theta[k];
                        if (g > 1.0f) g = 1.0f;
                        else if (g < -1.0f) g = -1.0f;

                        adamM[k] = beta1 * adamM[k] + (1f - beta1) * g;
                        adamV[k] = beta2 * adamV[k] + (1f - beta2) * g * g;

                        float mHat = adamM[k] / bc1;
                        float vHat = adamV[k] / bc2;
                        theta[k] -= lr * mHat / ((float)Math.Sqrt(vHat) + eps);
                    }
                }

                // Track best validation checkpoint every 5 epochs and on final epoch
                if (((ep + 1) % 5) == 0 || ep == clampedEpochs - 1)
                {
                    double valMse = EvaluateValidationMse(theta, featX, gates, targetDelta, order, trainCount, valCount);
                    if (valMse < bestValMse)
                    {
                        bestValMse = valMse;
                        Array.Copy(theta, bestTheta, NParams);
                    }
                }
            }

            double valPsnrAfter = bestValMse <= 1e-10 ? 99.99 : Math.Min(99.99, 10.0 * Math.Log10(1.0 / bestValMse));
            bool improved = (valPsnrAfter > valPsnrBefore + 0.02);

            sw.Stop();
            if (!improved)
            {
                return TinySrCnnResult.CreateIdentityFallback(valPsnrBefore, sw.Elapsed.TotalMilliseconds);
            }

            Float4[] packedWeights = PackWeights(bestTheta, recommendedGain: 1.0f);
            return new TinySrCnnResult(
                packedWeights,
                valPsnrBefore,
                valPsnrAfter,
                recommendedGain: 1.0f,
                fallbackTriggered: false,
                trainPatchCount: trainCount,
                valPatchCount: valCount,
                epochsRun: clampedEpochs,
                trainTimeMs: sw.Elapsed.TotalMilliseconds);
        }

        /// <summary>
        /// Phase 10 #2: 100% single-threaded deterministic C# Adam trainer for ultra-lightweight 5-tap cross
        /// 1-hidden-layer Tiny SR-CNN (4 diffs (yN-yC, yS-yC, yW-yC, yE-yC) -> 4 LeakyReLU -> 1 output).
        /// Packs into 6 float4 = 96 bytes and runs in only 5 float4 dot products (1/5 ALU of 2-layer SR-CNN)
        /// with ZERO extra _TZ_Blob fetches!
        /// </summary>
        public static TinySrCnnResult TrainFast5(
            RgbaImage highResTeacher,
            RgbaImage decodedStudent,
            int totalPatches = 6144,
            int epochs = 100,
            bool simulateAntiMosaicOnStudent = true,
            float antiMosaicStrength = 0.85f,
            uint seed = 0x7E905215u,
            bool[] activeTileMask = null)
        {
            if (highResTeacher == null) throw new ArgumentNullException(nameof(highResTeacher));
            if (decodedStudent == null) throw new ArgumentNullException(nameof(decodedStudent));

            var sw = Stopwatch.StartNew();

            RgbaImage studentWork = (simulateAntiMosaicOnStudent && antiMosaicStrength > 0.02f)
                ? ApplyAntiMosaicSimulation(decodedStudent, antiMosaicStrength)
                : decodedStudent;

            int swW = studentWork.Width;
            int swH = studentWork.Height;
            if (swW < 4 || swH < 4)
            {
                sw.Stop();
                return TinySrCnnResult.CreateIdentityFallback(99.99, sw.Elapsed.TotalMilliseconds, isFast5: true);
            }

            var stuLuma = new float[swW * swH];
            float[] spx = studentWork.Pixels;
            for (int i = 0; i < stuLuma.Length; i++)
            {
                int o = i * 4;
                stuLuma[i] = 0.299f * spx[o] + 0.587f * spx[o + 1] + 0.114f * spx[o + 2];
            }

            int twW = highResTeacher.Width;
            int twH = highResTeacher.Height;
            var teaLuma = new float[twW * twH];
            float[] tpx = highResTeacher.Pixels;
            for (int i = 0; i < teaLuma.Length; i++)
            {
                int o = i * 4;
                teaLuma[i] = 0.299f * tpx[o] + 0.587f * tpx[o + 1] + 0.114f * tpx[o + 2];
            }

            int maxPixels = swW * swH;
            int targetPatches = Math.Max(256, Math.Min(totalPatches, maxPixels * 2));
            int importantTarget = (targetPatches * 3) / 4;

            bool hasActiveMask = activeTileMask != null && activeTileMask.Length == 1024;
            Func<int, int, bool> isActivePixel = (px, py) =>
            {
                if (!hasActiveMask) return true;
                int tx = (px * 32) / swW; if (tx < 0) tx = 0; else if (tx > 31) tx = 31;
                int ty = (py * 32) / swH; if (ty < 0) ty = 0; else if (ty > 31) ty = 31;
                return activeTileMask[ty * 32 + tx];
            };

            int stride = (swW >= 768) ? 2 : 1;
            int candCap = (swW / stride) * (swH / stride);
            var highGradCoords = new int[Math.Min(candCap, 131072)];
            int highGradCount = 0;
            var activeCoords = hasActiveMask ? new int[Math.Min(candCap, 131072)] : null;
            int activeCoordCount = 0;

            for (int y = 1; y < swH - 1; y += stride)
            {
                int r0 = (y - 1) * swW;
                int r1 = y * swW;
                int r2 = (y + 1) * swW;
                for (int x = 1; x < swW - 1; x += stride)
                {
                    if (!isActivePixel(x, y)) continue;
                    if (activeCoords != null && activeCoordCount < activeCoords.Length)
                        activeCoords[activeCoordCount++] = (y << 16) | x;

                    float c = stuLuma[r1 + x];
                    float mn = c, mx = c;
                    float v;
                    v = stuLuma[r0 + x]; if (v < mn) mn = v; if (v > mx) mx = v;
                    v = stuLuma[r2 + x]; if (v < mn) mn = v; if (v > mx) mx = v;
                    v = stuLuma[r1 + x - 1]; if (v < mn) mn = v; if (v > mx) mx = v;
                    v = stuLuma[r1 + x + 1]; if (v < mn) mn = v; if (v > mx) mx = v;
                    if (mx - mn > 0.025f && highGradCount < highGradCoords.Length)
                        highGradCoords[highGradCount++] = (y << 16) | x;
                }
            }

            uint rng = seed == 0u ? 0x7E905215u : seed;
            Func<uint> nextU32 = () =>
            {
                rng ^= rng << 13;
                rng ^= rng >> 17;
                rng ^= rng << 5;
                return rng;
            };
            Func<float> nextFloat = () => (nextU32() & 0x00FFFFFFu) * (1f / 16777216f);

            var featX = new float[targetPatches * TinySrCnnResult.Fast5InputDim];
            var gates = new float[targetPatches];
            var targetDelta = new float[targetPatches];

            float invSwW = 1f / swW;
            float invSwH = 1f / swH;
            bool subTexelJitter = (twW > swW || twH > swH);

            for (int p = 0; p < targetPatches; p++)
            {
                float u, v;
                if (p < importantTarget && highGradCount > 0)
                {
                    int packed = highGradCoords[(int)(nextU32() % (uint)highGradCount)];
                    int px = packed & 0xFFFF;
                    int py = packed >> 16;
                    float jx = subTexelJitter ? (nextFloat() - 0.5f) * 0.75f : 0f;
                    float jy = subTexelJitter ? (nextFloat() - 0.5f) * 0.75f : 0f;
                    u = Clamp01((px + 0.5f + jx) * invSwW);
                    v = Clamp01((py + 0.5f + jy) * invSwH);
                }
                else if (activeCoords != null && activeCoordCount > 0)
                {
                    int packed = activeCoords[(int)(nextU32() % (uint)activeCoordCount)];
                    int px = packed & 0xFFFF;
                    int py = packed >> 16;
                    u = Clamp01((px + 0.5f) * invSwW);
                    v = Clamp01((py + 0.5f) * invSwH);
                }
                else
                {
                    u = (1.5f + nextFloat() * (swW - 3f)) * invSwW;
                    v = (1.5f + nextFloat() * (swH - 3f)) * invSwH;
                }

                float yC = SampleLumaBilinear(stuLuma, swW, swH, u, v);
                float yN = SampleLumaBilinear(stuLuma, swW, swH, u, v + invSwH);
                float yS = SampleLumaBilinear(stuLuma, swW, swH, u, v - invSwH);
                float yW = SampleLumaBilinear(stuLuma, swW, swH, u - invSwW, v);
                float yE = SampleLumaBilinear(stuLuma, swW, swH, u + invSwW, v);

                float mn = yC, mx = yC;
                if (yN < mn) mn = yN; if (yN > mx) mx = yN;
                if (yS < mn) mn = yS; if (yS > mx) mx = yS;
                if (yW < mn) mn = yW; if (yW > mx) mx = yW;
                if (yE < mn) mn = yE; if (yE > mx) mx = yE;
                float cRng = mx - mn;

                int fOff = p * 4;
                featX[fOff + 0] = yN - yC;
                featX[fOff + 1] = yS - yC;
                featX[fOff + 2] = yW - yC;
                featX[fOff + 3] = yE - yC;

                gates[p] = Clamp01((cRng - 0.015f) * 18.0f);

                float yGt = SampleLumaBilinear(teaLuma, twW, twH, u, v);
                float diff = yGt - yC;
                if (diff < -TinySrCnnResult.MaxResidualClamp) diff = -TinySrCnnResult.MaxResidualClamp;
                else if (diff > TinySrCnnResult.MaxResidualClamp) diff = TinySrCnnResult.MaxResidualClamp;
                targetDelta[p] = diff;
            }

            var order = new int[targetPatches];
            for (int i = 0; i < targetPatches; i++) order[i] = i;
            for (int i = targetPatches - 1; i > 0; i--)
            {
                int j = (int)(nextU32() % (uint)(i + 1));
                int tmp = order[i]; order[i] = order[j]; order[j] = tmp;
            }

            int valCount = Math.Max(64, targetPatches / 5);
            int trainCount = targetPatches - valCount;

            double valMseBefore = 0.0;
            for (int vi = 0; vi < valCount; vi++)
            {
                double d = targetDelta[order[trainCount + vi]];
                valMseBefore += d * d;
            }
            valMseBefore /= valCount;
            double valPsnrBefore = valMseBefore <= 1e-10 ? 99.99 : Math.Min(99.99, 10.0 * Math.Log10(1.0 / valMseBefore));

            if (valMseBefore < 1e-7 || highGradCount < 16)
            {
                sw.Stop();
                return TinySrCnnResult.CreateIdentityFallback(valPsnrBefore, sw.Elapsed.TotalMilliseconds, isFast5: true);
            }

            // Flat parameter vector (24 floats -> 6 float4 = 96 bytes!):
            //   [0..15]  W1 (4 x 4)
            //   [16..19] b1 (4)
            //   [20..23] W2 (4)
            const int NParams = TinySrCnnResult.Fast5TotalParams;
            const int OffB1 = 16;
            const int OffW2 = 20;

            var theta = new float[NParams];
            var grad = new float[NParams];
            var adamM = new float[NParams];
            var adamV = new float[NParams];
            var bestTheta = new float[NParams];

            float s1 = (float)Math.Sqrt(2.0 / 4.0);
            for (int i = 0; i < 16; i++) theta[i] = (nextFloat() * 2f - 1f) * s1;
            for (int i = 0; i < 4; i++) theta[OffW2 + i] = (nextFloat() * 2f - 1f) * 0.01f;

            double bestValMse = valMseBefore;
            Array.Copy(theta, bestTheta, NParams);

            const int batchSize = 128;
            const float beta1 = 0.9f;
            const float beta2 = 0.999f;
            const float eps = 1e-8f;
            const float weightDecay = 5e-5f;
            int adamStep = 0;

            var z1 = new float[4];
            var a1 = new float[4];

            int clampedEpochs = Math.Max(10, Math.Min(250, epochs));
            for (int ep = 0; ep < clampedEpochs; ep++)
            {
                float progress = (float)ep / Math.Max(1, clampedEpochs - 1);
                float lr = 0.0002f + 0.5f * (0.0050f - 0.0002f) * (1f + (float)Math.Cos(Math.PI * progress));

                for (int i = trainCount - 1; i > 0; i--)
                {
                    int j = (int)(nextU32() % (uint)(i + 1));
                    int tmp = order[i]; order[i] = order[j]; order[j] = tmp;
                }

                for (int bStart = 0; bStart < trainCount; bStart += batchSize)
                {
                    int bEnd = Math.Min(trainCount, bStart + batchSize);
                    int bCnt = bEnd - bStart;
                    Array.Clear(grad, 0, NParams);

                    for (int bi = bStart; bi < bEnd; bi++)
                    {
                        int pIdx = order[bi];
                        float gate = gates[pIdx];
                        if (gate <= 1e-5f) continue;

                        int fOff = pIdx * 4;
                        float f0 = featX[fOff + 0], f1 = featX[fOff + 1], f2 = featX[fOff + 2], f3 = featX[fOff + 3];

                        // Forward L1: 4 -> 4 (LeakyReLU)
                        for (int h = 0; h < 4; h++)
                        {
                            int wOff = h * 4;
                            float sum = theta[OffB1 + h]
                                + theta[wOff + 0] * f0
                                + theta[wOff + 1] * f1
                                + theta[wOff + 2] * f2
                                + theta[wOff + 3] * f3;
                            z1[h] = sum;
                            a1[h] = sum >= 0f ? sum : sum * TinySrCnnResult.LeakySlope;
                        }

                        // Forward L2: 4 -> 1 (zero DC bias)
                        float rawOut =
                            theta[OffW2 + 0] * a1[0] +
                            theta[OffW2 + 1] * a1[1] +
                            theta[OffW2 + 2] * a1[2] +
                            theta[OffW2 + 3] * a1[3];
                        float pred = rawOut * gate;

                        float err = pred - targetDelta[pIdx];
                        float dLoss = err;
                        if (dLoss > 0.15f) dLoss = 0.15f;
                        else if (dLoss < -0.15f) dLoss = -0.15f;
                        float dRaw = dLoss * gate;

                        for (int h = 0; h < 4; h++)
                        {
                            grad[OffW2 + h] += dRaw * a1[h];
                            float da1 = dRaw * theta[OffW2 + h];
                            float dz1 = z1[h] >= 0f ? da1 : da1 * TinySrCnnResult.LeakySlope;
                            grad[OffB1 + h] += dz1;
                            int wOff = h * 4;
                            grad[wOff + 0] += dz1 * f0;
                            grad[wOff + 1] += dz1 * f1;
                            grad[wOff + 2] += dz1 * f2;
                            grad[wOff + 3] += dz1 * f3;
                        }
                    }

                    adamStep++;
                    float invB = 2f / bCnt;
                    float bc1 = 1f - (float)Math.Pow(beta1, adamStep);
                    float bc2 = 1f - (float)Math.Pow(beta2, adamStep);

                    for (int k = 0; k < NParams; k++)
                    {
                        float g = grad[k] * invB + weightDecay * theta[k];
                        if (g > 1.0f) g = 1.0f;
                        else if (g < -1.0f) g = -1.0f;

                        adamM[k] = beta1 * adamM[k] + (1f - beta1) * g;
                        adamV[k] = beta2 * adamV[k] + (1f - beta2) * g * g;

                        float mHat = adamM[k] / bc1;
                        float vHat = adamV[k] / bc2;
                        theta[k] -= lr * mHat / ((float)Math.Sqrt(vHat) + eps);
                    }
                }

                if (((ep + 1) % 5) == 0 || ep == clampedEpochs - 1)
                {
                    double valMse = EvaluateValidationMseFast5(theta, featX, gates, targetDelta, order, trainCount, valCount);
                    if (valMse < bestValMse)
                    {
                        bestValMse = valMse;
                        Array.Copy(theta, bestTheta, NParams);
                    }
                }
            }

            double valPsnrAfter = bestValMse <= 1e-10 ? 99.99 : Math.Min(99.99, 10.0 * Math.Log10(1.0 / bestValMse));
            bool improved = (valPsnrAfter > valPsnrBefore + 0.02);

            sw.Stop();
            if (!improved)
            {
                return TinySrCnnResult.CreateIdentityFallback(valPsnrBefore, sw.Elapsed.TotalMilliseconds, isFast5: true);
            }

            Float4[] packedWeights = PackFast5Weights(bestTheta, recommendedGain: 1.0f);
            return new TinySrCnnResult(
                packedWeights,
                valPsnrBefore,
                valPsnrAfter,
                recommendedGain: 1.0f,
                fallbackTriggered: false,
                trainPatchCount: trainCount,
                valPatchCount: valCount,
                epochsRun: clampedEpochs,
                trainTimeMs: sw.Elapsed.TotalMilliseconds,
                isFast5: true);
        }

        /// <summary>
        /// Evaluates a trained Tiny SR-CNN (2-layer Full or 1-layer Fast5) on a full RgbaImage on CPU
        /// (exact bit-for-bit algorithmic parity with the HLSL GPU inference path in TexZeroBlockCommon.hlsl).
        /// </summary>
        public static RgbaImage ApplyCpu(RgbaImage decoded, TinySrCnnResult model, float strength = 1.0f)
        {
            if (decoded == null) throw new ArgumentNullException(nameof(decoded));
            int w = decoded.Width;
            int h = decoded.Height;
            var dst = new RgbaImage(w, h);
            Array.Copy(decoded.Pixels, dst.Pixels, decoded.Pixels.Length);

            if (model == null || model.FallbackTriggered || strength <= 1e-4f || model.RecommendedGain <= 1e-4f)
                return dst;

            float effStr = Clamp01(strength) * (model.IsFast5 ? 1.0f : model.RecommendedGain);
            var luma = new float[w * h];
            float[] src = decoded.Pixels;
            for (int i = 0; i < luma.Length; i++)
            {
                int o = i * 4;
                luma[i] = 0.299f * src[o] + 0.587f * src[o + 1] + 0.114f * src[o + 2];
            }

            Float4[] W = model.PackedWeights;
            float[] outPx = dst.Pixels;

            for (int y = 0; y < h; y++)
            {
                int ym1 = y > 0 ? y - 1 : 0;
                int yp1 = y + 1 < h ? y + 1 : h - 1;
                int r0 = ym1 * w;
                int r1 = y * w;
                int r2 = yp1 * w;

                for (int x = 0; x < w; x++)
                {
                    int xm1 = x > 0 ? x - 1 : 0;
                    int xp1 = x + 1 < w ? x + 1 : w - 1;

                    float deltaY;
                    if (model.IsFast5)
                    {
                        float yC = luma[r1 + x];
                        float yS = luma[r0 + x];
                        float yN = luma[r2 + x];
                        float yW = luma[r1 + xm1];
                        float yE = luma[r1 + xp1];

                        float mn = yC, mx = yC;
                        if (yN < mn) mn = yN; if (yN > mx) mx = yN;
                        if (yS < mn) mn = yS; if (yS > mx) mx = yS;
                        if (yW < mn) mn = yW; if (yW > mx) mx = yW;
                        if (yE < mn) mn = yE; if (yE > mx) mx = yE;

                        float cRng = mx - mn;
                        float gate = Clamp01((cRng - 0.015f) * 18.0f);
                        if (gate <= 1e-5f) continue;

                        var f = new Float4(yN - yC, yS - yC, yW - yC, yE - yC);
                        Float4 h1 = Leaky4(Add4(
                            new Float4(Dot4(W[0], f), Dot4(W[1], f), Dot4(W[2], f), Dot4(W[3], f)),
                            W[4]));
                        float rawDelta = Dot4(W[5], h1);
                        deltaY = rawDelta * gate;
                    }
                    else
                    {
                        float y0 = luma[r0 + xm1], y1 = luma[r0 + x], y2 = luma[r0 + xp1];
                        float y3 = luma[r1 + xm1], y4 = luma[r1 + x], y5 = luma[r1 + xp1];
                        float y6 = luma[r2 + xm1], y7 = luma[r2 + x], y8 = luma[r2 + xp1];

                        float mn = y4, mx = y4;
                        if (y0 < mn) mn = y0; if (y0 > mx) mx = y0;
                        if (y1 < mn) mn = y1; if (y1 > mx) mx = y1;
                        if (y2 < mn) mn = y2; if (y2 > mx) mx = y2;
                        if (y3 < mn) mn = y3; if (y3 > mx) mx = y3;
                        if (y5 < mn) mn = y5; if (y5 > mx) mx = y5;
                        if (y6 < mn) mn = y6; if (y6 > mx) mx = y6;
                        if (y7 < mn) mn = y7; if (y7 > mx) mx = y7;
                        if (y8 < mn) mn = y8; if (y8 > mx) mx = y8;

                        float cRng = mx - mn;
                        float gate = Clamp01((cRng - 0.015f) * 18.0f);
                        if (gate <= 1e-5f) continue;

                        var f0 = new Float4(y0 - y4, y1 - y4, y2 - y4, y3 - y4);
                        var f1 = new Float4(y5 - y4, y6 - y4, y7 - y4, y8 - y4);

                        Float4 h1a = Leaky4(Add4(
                            new Float4(
                                Dot4(W[0], f0) + Dot4(W[1], f1),
                                Dot4(W[2], f0) + Dot4(W[3], f1),
                                Dot4(W[4], f0) + Dot4(W[5], f1),
                                Dot4(W[6], f0) + Dot4(W[7], f1)),
                            Add4(Scale4(W[16], cRng), W[18])));

                        Float4 h1b = Leaky4(Add4(
                            new Float4(
                                Dot4(W[8], f0) + Dot4(W[9], f1),
                                Dot4(W[10], f0) + Dot4(W[11], f1),
                                Dot4(W[12], f0) + Dot4(W[13], f1),
                                Dot4(W[14], f0) + Dot4(W[15], f1)),
                            Add4(Scale4(W[17], cRng), W[19])));

                        Float4 h2 = Leaky4(Add4(
                            new Float4(
                                Dot4(W[20], h1a) + Dot4(W[21], h1b),
                                Dot4(W[22], h1a) + Dot4(W[23], h1b),
                                Dot4(W[24], h1a) + Dot4(W[25], h1b),
                                Dot4(W[26], h1a) + Dot4(W[27], h1b)),
                            W[28]));

                        float rawDelta = Dot4(W[29], h2) + W[30].X;
                        deltaY = rawDelta * gate;
                    }

                    if (deltaY < -TinySrCnnResult.MaxResidualClamp) deltaY = -TinySrCnnResult.MaxResidualClamp;
                    else if (deltaY > TinySrCnnResult.MaxResidualClamp) deltaY = TinySrCnnResult.MaxResidualClamp;
                    deltaY *= effStr;

                    int o = (r1 + x) * 4;
                    outPx[o + 0] = Clamp01(src[o + 0] + deltaY);
                    outPx[o + 1] = Clamp01(src[o + 1] + deltaY);
                    outPx[o + 2] = Clamp01(src[o + 2] + deltaY);
                }
            }

            return dst;
        }

        /// <summary>
        /// Lightweight separable C2 B-spline smoothing matching Phase 7 Anti-Mosaic softening on the GPU
        /// so the Tiny SR-CNN trains on the exact post-Anti-Mosaic student distribution.
        /// </summary>
        public static RgbaImage ApplyAntiMosaicSimulation(RgbaImage src, float strength)
        {
            float wBlend = Clamp01(strength) * 0.78f;
            if (wBlend <= 1e-4f) return src;

            int w = src.Width;
            int h = src.Height;
            float[] sp = src.Pixels;
            var tmp = new float[sp.Length];
            var dst = new float[sp.Length];

            // Horizontal 1D B-spline [1/6, 4/6, 1/6]
            const float a = 1f / 6f;
            const float b = 4f / 6f;
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    int xm = (x > 0 ? x - 1 : 0);
                    int xp = (x + 1 < w ? x + 1 : w - 1);
                    int o0 = (row + xm) * 4;
                    int o1 = (row + x) * 4;
                    int o2 = (row + xp) * 4;
                    for (int c = 0; c < 3; c++)
                    {
                        float smooth = a * sp[o0 + c] + b * sp[o1 + c] + a * sp[o2 + c];
                        tmp[o1 + c] = sp[o1 + c] + (smooth - sp[o1 + c]) * wBlend;
                    }
                    tmp[o1 + 3] = sp[o1 + 3];
                }
            }

            // Vertical 1D B-spline [1/6, 4/6, 1/6]
            for (int y = 0; y < h; y++)
            {
                int ym = (y > 0 ? y - 1 : 0) * w;
                int y0 = y * w;
                int yp = (y + 1 < h ? y + 1 : h - 1) * w;
                for (int x = 0; x < w; x++)
                {
                    int o0 = (ym + x) * 4;
                    int o1 = (y0 + x) * 4;
                    int o2 = (yp + x) * 4;
                    for (int c = 0; c < 3; c++)
                    {
                        float smooth = a * tmp[o0 + c] + b * tmp[o1 + c] + a * tmp[o2 + c];
                        dst[o1 + c] = tmp[o1 + c] + (smooth - tmp[o1 + c]) * wBlend;
                    }
                    dst[o1 + 3] = tmp[o1 + 3];
                }
            }

            return new RgbaImage(w, h, dst);
        }

        private static double EvaluateValidationMseFast5(
            float[] theta, float[] featX, float[] gates, float[] targetDelta, int[] order, int trainCount, int valCount)
        {
            const int OffB1 = 16, OffW2 = 20;
            double mse = 0.0;
            var a1 = new float[4];

            for (int vi = 0; vi < valCount; vi++)
            {
                int pIdx = order[trainCount + vi];
                float gate = gates[pIdx];
                float pred = 0f;
                if (gate > 1e-5f)
                {
                    int fOff = pIdx * 4;
                    float f0 = featX[fOff + 0], f1 = featX[fOff + 1], f2 = featX[fOff + 2], f3 = featX[fOff + 3];
                    for (int h = 0; h < 4; h++)
                    {
                        int wOff = h * 4;
                        float s = theta[OffB1 + h]
                            + theta[wOff + 0] * f0 + theta[wOff + 1] * f1
                            + theta[wOff + 2] * f2 + theta[wOff + 3] * f3;
                        a1[h] = s >= 0f ? s : s * TinySrCnnResult.LeakySlope;
                    }
                    float raw = theta[OffW2 + 0] * a1[0] + theta[OffW2 + 1] * a1[1]
                              + theta[OffW2 + 2] * a1[2] + theta[OffW2 + 3] * a1[3];
                    pred = raw * gate;
                    if (pred < -TinySrCnnResult.MaxResidualClamp) pred = -TinySrCnnResult.MaxResidualClamp;
                    else if (pred > TinySrCnnResult.MaxResidualClamp) pred = TinySrCnnResult.MaxResidualClamp;
                }
                double d = pred - targetDelta[pIdx];
                mse += d * d;
            }
            return mse / valCount;
        }

        private static Float4[] PackFast5Weights(float[] theta, float recommendedGain)
        {
            const int OffB1 = 16, OffW2 = 20;
            var w = new Float4[TinySrCnnResult.Fast5PackedFloat4Count];
            for (int h = 0; h < 4; h++)
            {
                int o = h * 4;
                w[h] = new Float4(theta[o + 0], theta[o + 1], theta[o + 2], theta[o + 3]);
            }
            w[4] = new Float4(theta[OffB1 + 0], theta[OffB1 + 1], theta[OffB1 + 2], theta[OffB1 + 3]);
            w[5] = new Float4(
                theta[OffW2 + 0] * recommendedGain,
                theta[OffW2 + 1] * recommendedGain,
                theta[OffW2 + 2] * recommendedGain,
                theta[OffW2 + 3] * recommendedGain);
            return w;
        }

        private static double EvaluateValidationMse(
            float[] theta, float[] featX, float[] gates, float[] targetDelta, int[] order, int trainCount, int valCount)
        {
            const int OffB1 = 72, OffW2 = 80, OffB2 = 112, OffW3 = 116, OffB3 = 120;
            double mse = 0.0;
            var a1 = new float[8];
            var a2 = new float[4];

            for (int vi = 0; vi < valCount; vi++)
            {
                int pIdx = order[trainCount + vi];
                float gate = gates[pIdx];
                float pred = 0f;
                if (gate > 1e-5f)
                {
                    int fOff = pIdx * 9;
                    for (int h = 0; h < 8; h++)
                    {
                        int wOff = h * 9;
                        float s = theta[OffB1 + h];
                        for (int i = 0; i < 9; i++) s += theta[wOff + i] * featX[fOff + i];
                        a1[h] = s >= 0f ? s : s * TinySrCnnResult.LeakySlope;
                    }
                    for (int j = 0; j < 4; j++)
                    {
                        int wOff = OffW2 + j * 8;
                        float s = theta[OffB2 + j];
                        for (int h = 0; h < 8; h++) s += theta[wOff + h] * a1[h];
                        a2[j] = s >= 0f ? s : s * TinySrCnnResult.LeakySlope;
                    }
                    float raw = theta[OffB3]
                        + theta[OffW3 + 0] * a2[0] + theta[OffW3 + 1] * a2[1]
                        + theta[OffW3 + 2] * a2[2] + theta[OffW3 + 3] * a2[3];
                    pred = raw * gate;
                    if (pred < -TinySrCnnResult.MaxResidualClamp) pred = -TinySrCnnResult.MaxResidualClamp;
                    else if (pred > TinySrCnnResult.MaxResidualClamp) pred = TinySrCnnResult.MaxResidualClamp;
                }
                double d = pred - targetDelta[pIdx];
                mse += d * d;
            }
            return mse / valCount;
        }

        private static Float4[] PackWeights(float[] theta, float recommendedGain)
        {
            const int OffB1 = 72, OffW2 = 80, OffB2 = 112, OffW3 = 116, OffB3 = 120;
            var w = new Float4[TinySrCnnResult.PackedFloat4Count];

            // [0..15]: W1[h, 0..3] and W1[h, 4..7] for h = 0..7
            for (int h = 0; h < 8; h++)
            {
                int o = h * 9;
                w[h * 2 + 0] = new Float4(theta[o + 0], theta[o + 1], theta[o + 2], theta[o + 3]);
                w[h * 2 + 1] = new Float4(theta[o + 4], theta[o + 5], theta[o + 6], theta[o + 7]);
            }
            // [16..17]: W1[0..3, 8] and W1[4..7, 8] (cRng weights)
            w[16] = new Float4(theta[0 * 9 + 8], theta[1 * 9 + 8], theta[2 * 9 + 8], theta[3 * 9 + 8]);
            w[17] = new Float4(theta[4 * 9 + 8], theta[5 * 9 + 8], theta[6 * 9 + 8], theta[7 * 9 + 8]);
            // [18..19]: b1[0..3] and b1[4..7]
            w[18] = new Float4(theta[OffB1 + 0], theta[OffB1 + 1], theta[OffB1 + 2], theta[OffB1 + 3]);
            w[19] = new Float4(theta[OffB1 + 4], theta[OffB1 + 5], theta[OffB1 + 6], theta[OffB1 + 7]);
            // [20..27]: W2[j, 0..3] and W2[j, 4..7] for j = 0..3
            for (int j = 0; j < 4; j++)
            {
                int o = OffW2 + j * 8;
                w[20 + j * 2 + 0] = new Float4(theta[o + 0], theta[o + 1], theta[o + 2], theta[o + 3]);
                w[20 + j * 2 + 1] = new Float4(theta[o + 4], theta[o + 5], theta[o + 6], theta[o + 7]);
            }
            // [28]: b2[0..3]
            w[28] = new Float4(theta[OffB2 + 0], theta[OffB2 + 1], theta[OffB2 + 2], theta[OffB2 + 3]);
            // [29]: W3[0..3]
            w[29] = new Float4(theta[OffW3 + 0], theta[OffW3 + 1], theta[OffW3 + 2], theta[OffW3 + 3]);
            // [30]: (b3, recommendedGain, 0, 0)
            w[30] = new Float4(theta[OffB3], recommendedGain, 0f, 0f);
            return w;
        }

        private static float SampleLumaBilinear(float[] luma, int w, int h, float u, float v)
        {
            u = Clamp01(u);
            v = Clamp01(v);
            float fx = u * w - 0.5f;
            float fy = v * h - 0.5f;
            int x0 = (int)Math.Floor(fx);
            int y0 = (int)Math.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;

            int ix0 = ClampInt(x0, 0, w - 1);
            int ix1 = ClampInt(x0 + 1, 0, w - 1);
            int iy0 = ClampInt(y0, 0, h - 1);
            int iy1 = ClampInt(y0 + 1, 0, h - 1);

            float c00 = luma[iy0 * w + ix0];
            float c10 = luma[iy0 * w + ix1];
            float c01 = luma[iy1 * w + ix0];
            float c11 = luma[iy1 * w + ix1];
            return (c00 * (1f - tx) + c10 * tx) * (1f - ty) + (c01 * (1f - tx) + c11 * tx) * ty;
        }

        private static float Dot4(Float4 a, Float4 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
        private static Float4 Add4(Float4 a, Float4 b) => new Float4(a.X + b.X, a.Y + b.Y, a.Z + b.Z, a.W + b.W);
        private static Float4 Scale4(Float4 a, float s) => new Float4(a.X * s, a.Y * s, a.Z * s, a.W * s);
        private static Float4 Leaky4(Float4 a) => new Float4(
            a.X >= 0f ? a.X : a.X * TinySrCnnResult.LeakySlope,
            a.Y >= 0f ? a.Y : a.Y * TinySrCnnResult.LeakySlope,
            a.Z >= 0f ? a.Z : a.Z * TinySrCnnResult.LeakySlope,
            a.W >= 0f ? a.W : a.W * TinySrCnnResult.LeakySlope);

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        private static int ClampInt(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}
