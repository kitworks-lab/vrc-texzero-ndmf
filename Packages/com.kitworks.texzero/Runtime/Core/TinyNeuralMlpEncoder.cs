using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace KitWorks.TexZero.Core
{
    public sealed class TinyNeuralMlpResult
    {
        public Float4 BaseColor;
        public Float4[] PackedVectors; // Length 64 (_TZ_P0.._TZ_P61 used)
        public string ContentHash;
        public int EpochsRun;
        public bool FromCache;
        public double EncodeTimeMs;
        public double FinalLoss;
    }

    /// <summary>
    /// Fourier-feature SIREN MLP: In(8) -> H1(12, sin) -> H2(8, sin) -> Out(4, residual + BaseColor).
    /// Total parameters: 96+12 + 96+8 + 32+4 = 248 floats = 62 Float4 vectors (_TZ_P0.._TZ_P61).
    /// </summary>
    public static class TinyNeuralMlpEncoder
    {
        public const int InDim = 8;
        public const int H1Dim = 12;
        public const int H2Dim = 8;
        public const int OutDim = 4;
        public const int TotalParams = (InDim * H1Dim + H1Dim) + (H1Dim * H2Dim + H2Dim) + (H2Dim * OutDim + OutDim); // 248
        public const int ParameterBankSize = 64;

        private const int OffW1 = 0;
        private const int OffB1 = OffW1 + H1Dim * InDim;       // 96
        private const int OffW2 = OffB1 + H1Dim;               // 108
        private const int OffB2 = OffW2 + H2Dim * H1Dim;       // 204
        private const int OffW3 = OffB2 + H2Dim;               // 212
        private const int OffB3 = OffW3 + OutDim * H2Dim;      // 244

        private static readonly object CacheLock = new object();
        private static readonly Dictionary<string, TinyNeuralMlpResult> WeightCache = new Dictionary<string, TinyNeuralMlpResult>();

        public static void ClearCache()
        {
            lock (CacheLock) WeightCache.Clear();
        }

        public static TinyNeuralMlpResult Encode(
            RgbaImage image,
            int trainingResolution = 40,
            int maxEpochs = 280,
            int maxTrainingTimeMs = 1100,
            bool useCache = true)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            var sw = Stopwatch.StartNew();

            string imgHash = image.ComputeContentHashHex();
            string cacheKey = imgHash + "_" + trainingResolution + "_" + maxEpochs;

            if (useCache)
            {
                lock (CacheLock)
                {
                    if (WeightCache.TryGetValue(cacheKey, out TinyNeuralMlpResult cached))
                    {
                        sw.Stop();
                        var copy = new Float4[ParameterBankSize];
                        Array.Copy(cached.PackedVectors, copy, ParameterBankSize);
                        return new TinyNeuralMlpResult
                        {
                            BaseColor = cached.BaseColor,
                            PackedVectors = copy,
                            ContentHash = cached.ContentHash,
                            EpochsRun = cached.EpochsRun,
                            FromCache = true,
                            EncodeTimeMs = sw.Elapsed.TotalMilliseconds,
                            FinalLoss = cached.FinalLoss
                        };
                    }
                }
            }

            int gridW = Math.Min(trainingResolution, image.Width);
            int gridH = Math.Min(trainingResolution, image.Height);
            RgbaImage small = image.ResizeBilinear(gridW, gridH);
            int n = gridW * gridH;

            // Compute mean base color
            double sr = 0, sg = 0, sb = 0, sa = 0;
            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                sr += small.Pixels[o];
                sg += small.Pixels[o + 1];
                sb += small.Pixels[o + 2];
                sa += small.Pixels[o + 3];
            }
            var baseColor = new Float4((float)(sr / n), (float)(sg / n), (float)(sb / n), (float)(sa / n));

            // Precompute 8D Fourier inputs and residual targets
            var inputs = new float[n * InDim];
            var targets = new float[n * OutDim];
            for (int y = 0; y < gridH; y++)
            {
                float v = (y + 0.5f) / gridH;
                for (int x = 0; x < gridW; x++)
                {
                    float u = (x + 0.5f) / gridW;
                    int idx = y * gridW + x;
                    ComputeFourierFeatures(u, v, inputs, idx * InDim);
                    int o = idx * 4;
                    targets[o] = small.Pixels[o] - baseColor.X;
                    targets[o + 1] = small.Pixels[o + 1] - baseColor.Y;
                    targets[o + 2] = small.Pixels[o + 2] - baseColor.Z;
                    targets[o + 3] = small.Pixels[o + 3] - baseColor.W;
                }
            }

            // Deterministic SIREN initialization seeded by content hash
            int seed = unchecked((int)Convert.ToUInt32(imgHash.Substring(0, 8), 16));
            var rng = new Random(seed);
            var w = new float[TotalParams];

            // Layer 1: scaled uniform for sin activation
            float scale1 = (float)Math.Sqrt(6.0 / InDim) * 1.4f;
            for (int i = OffW1; i < OffB1; i++) w[i] = (float)(rng.NextDouble() * 2.0 - 1.0) * scale1;
            for (int i = OffB1; i < OffW2; i++) w[i] = (float)(rng.NextDouble() * 2.0 - 1.0) * 0.5f;

            // Layer 2: SIREN hidden init
            float scale2 = (float)Math.Sqrt(6.0 / H1Dim);
            for (int i = OffW2; i < OffB2; i++) w[i] = (float)(rng.NextDouble() * 2.0 - 1.0) * scale2;
            for (int i = OffB2; i < OffW3; i++) w[i] = (float)(rng.NextDouble() * 2.0 - 1.0) * 0.25f;

            // Layer 3: small linear readout
            float scale3 = (float)Math.Sqrt(1.0 / H2Dim) * 0.25f;
            for (int i = OffW3; i < OffB3; i++) w[i] = (float)(rng.NextDouble() * 2.0 - 1.0) * scale3;
            for (int i = OffB3; i < TotalParams; i++) w[i] = 0f;

            var grads = new float[TotalParams];
            var m1 = new float[TotalParams];
            var m2 = new float[TotalParams];
            var bestW = new float[TotalParams];
            Array.Copy(w, bestW, TotalParams);
            double bestLoss = double.MaxValue;

            var z1 = new float[H1Dim];
            var a1 = new float[H1Dim];
            var z2 = new float[H2Dim];
            var a2 = new float[H2Dim];
            var dOut = new float[OutDim];
            var dZ2 = new float[H2Dim];
            var dZ1 = new float[H1Dim];

            const float baseLr = 0.025f;
            const float beta1 = 0.9f;
            const float beta2 = 0.999f;
            const float eps = 1e-8f;
            float invN = 1f / n;

            int epochsRun = 0;
            for (int epoch = 1; epoch <= maxEpochs; epoch++)
            {
                if (epoch > 10 && sw.ElapsedMilliseconds >= maxTrainingTimeMs)
                    break;

                Array.Clear(grads, 0, TotalParams);
                double lossSum = 0.0;

                for (int s = 0; s < n; s++)
                {
                    int inOff = s * InDim;
                    int outOff = s * OutDim;

                    // Forward layer 1
                    for (int j = 0; j < H1Dim; j++)
                    {
                        int wOff = OffW1 + j * InDim;
                        float sum = w[OffB1 + j]
                            + w[wOff] * inputs[inOff]
                            + w[wOff + 1] * inputs[inOff + 1]
                            + w[wOff + 2] * inputs[inOff + 2]
                            + w[wOff + 3] * inputs[inOff + 3]
                            + w[wOff + 4] * inputs[inOff + 4]
                            + w[wOff + 5] * inputs[inOff + 5]
                            + w[wOff + 6] * inputs[inOff + 6]
                            + w[wOff + 7] * inputs[inOff + 7];
                        z1[j] = sum;
                        a1[j] = (float)Math.Sin(sum);
                    }

                    // Forward layer 2
                    for (int k = 0; k < H2Dim; k++)
                    {
                        int wOff = OffW2 + k * H1Dim;
                        float sum = w[OffB2 + k];
                        for (int j = 0; j < H1Dim; j++) sum += w[wOff + j] * a1[j];
                        z2[k] = sum;
                        a2[k] = (float)Math.Sin(sum);
                    }

                    // Forward layer 3 + MSE loss
                    for (int c = 0; c < OutDim; c++)
                    {
                        int wOff = OffW3 + c * H2Dim;
                        float sum = w[OffB3 + c];
                        for (int k = 0; k < H2Dim; k++) sum += w[wOff + k] * a2[k];
                        float err = sum - targets[outOff + c];
                        lossSum += err * err;
                        dOut[c] = 2f * invN * err;
                    }

                    // Backward layer 3
                    for (int k = 0; k < H2Dim; k++) dZ2[k] = 0f;
                    for (int c = 0; c < OutDim; c++)
                    {
                        float dc = dOut[c];
                        grads[OffB3 + c] += dc;
                        int wOff = OffW3 + c * H2Dim;
                        for (int k = 0; k < H2Dim; k++)
                        {
                            grads[wOff + k] += dc * a2[k];
                            dZ2[k] += dc * w[wOff + k];
                        }
                    }

                    // Backward layer 2
                    for (int j = 0; j < H1Dim; j++) dZ1[j] = 0f;
                    for (int k = 0; k < H2Dim; k++)
                    {
                        float dk = dZ2[k] * (float)Math.Cos(z2[k]);
                        grads[OffB2 + k] += dk;
                        int wOff = OffW2 + k * H1Dim;
                        for (int j = 0; j < H1Dim; j++)
                        {
                            grads[wOff + j] += dk * a1[j];
                            dZ1[j] += dk * w[wOff + j];
                        }
                    }

                    // Backward layer 1
                    for (int j = 0; j < H1Dim; j++)
                    {
                        float dj = dZ1[j] * (float)Math.Cos(z1[j]);
                        grads[OffB1 + j] += dj;
                        int wOff = OffW1 + j * InDim;
                        for (int d = 0; d < InDim; d++)
                        {
                            grads[wOff + d] += dj * inputs[inOff + d];
                        }
                    }
                }

                double mse = lossSum / (n * OutDim);
                if (mse < bestLoss)
                {
                    bestLoss = mse;
                    Array.Copy(w, bestW, TotalParams);
                }

                // Cosine-decayed Adam step
                float lr = baseLr * (0.08f + 0.92f * 0.5f * (1f + (float)Math.Cos(Math.PI * epoch / maxEpochs)));
                float bc1 = 1f - (float)Math.Pow(beta1, epoch);
                float bc2 = 1f - (float)Math.Pow(beta2, epoch);
                for (int i = 0; i < TotalParams; i++)
                {
                    float g = grads[i];
                    float v1 = beta1 * m1[i] + (1f - beta1) * g;
                    float v2 = beta2 * m2[i] + (1f - beta2) * g * g;
                    m1[i] = v1;
                    m2[i] = v2;
                    w[i] -= lr * (v1 / bc1) / ((float)Math.Sqrt(v2 / bc2) + eps);
                }

                epochsRun = epoch;
            }

            Float4[] packed = PackWeights(bestW);
            sw.Stop();

            var result = new TinyNeuralMlpResult
            {
                BaseColor = baseColor,
                PackedVectors = packed,
                ContentHash = imgHash,
                EpochsRun = epochsRun,
                FromCache = false,
                EncodeTimeMs = sw.Elapsed.TotalMilliseconds,
                FinalLoss = bestLoss
            };

            if (useCache)
            {
                lock (CacheLock)
                {
                    if (WeightCache.Count > 256) WeightCache.Clear();
                    var cachedCopy = new Float4[ParameterBankSize];
                    Array.Copy(packed, cachedCopy, ParameterBankSize);
                    WeightCache[cacheKey] = new TinyNeuralMlpResult
                    {
                        BaseColor = baseColor,
                        PackedVectors = cachedCopy,
                        ContentHash = imgHash,
                        EpochsRun = epochsRun,
                        FromCache = true,
                        EncodeTimeMs = 0,
                        FinalLoss = bestLoss
                    };
                }
            }

            return result;
        }

        private static Float4[] PackWeights(float[] w)
        {
            var p = new Float4[ParameterBankSize];
            int vecIdx = 0;

            // W1: 12 rows x 2 float4s -> P[0..23]
            for (int j = 0; j < H1Dim; j++)
            {
                int o = OffW1 + j * InDim;
                p[vecIdx++] = new Float4(w[o], w[o + 1], w[o + 2], w[o + 3]);
                p[vecIdx++] = new Float4(w[o + 4], w[o + 5], w[o + 6], w[o + 7]);
            }
            // B1: 12 floats -> P[24..26]
            for (int g = 0; g < 3; g++)
            {
                int o = OffB1 + g * 4;
                p[vecIdx++] = new Float4(w[o], w[o + 1], w[o + 2], w[o + 3]);
            }
            // W2: 8 rows x 3 float4s -> P[27..50]
            for (int k = 0; k < H2Dim; k++)
            {
                int o = OffW2 + k * H1Dim;
                p[vecIdx++] = new Float4(w[o], w[o + 1], w[o + 2], w[o + 3]);
                p[vecIdx++] = new Float4(w[o + 4], w[o + 5], w[o + 6], w[o + 7]);
                p[vecIdx++] = new Float4(w[o + 8], w[o + 9], w[o + 10], w[o + 11]);
            }
            // B2: 8 floats -> P[51..52]
            p[vecIdx++] = new Float4(w[OffB2], w[OffB2 + 1], w[OffB2 + 2], w[OffB2 + 3]);
            p[vecIdx++] = new Float4(w[OffB2 + 4], w[OffB2 + 5], w[OffB2 + 6], w[OffB2 + 7]);
            // W3: 4 rows x 2 float4s -> P[53..60]
            for (int c = 0; c < OutDim; c++)
            {
                int o = OffW3 + c * H2Dim;
                p[vecIdx++] = new Float4(w[o], w[o + 1], w[o + 2], w[o + 3]);
                p[vecIdx++] = new Float4(w[o + 4], w[o + 5], w[o + 6], w[o + 7]);
            }
            // B3: 4 floats -> P[61]
            p[vecIdx++] = new Float4(w[OffB3], w[OffB3 + 1], w[OffB3 + 2], w[OffB3 + 3]);

            return p;
        }

        /// <summary>
        /// Exact CPU evaluator matching TexZeroCustomInsert.hlsl EvalTinyNeuralMLP bit-for-bit.
        /// </summary>
        public static Float4 Evaluate(TinyNeuralMlpResult model, float u, float v)
        {
            u = u - (float)Math.Floor(u);
            v = v - (float)Math.Floor(v);

            float x = u * 2f - 1f;
            float y = v * 2f - 1f;
            const float pi = 3.14159265f;
            var f0 = new Float4(x, y, (float)Math.Sin(pi * x), (float)Math.Cos(pi * x));
            var f1 = new Float4((float)Math.Sin(pi * y), (float)Math.Cos(pi * y), (float)Math.Sin(2f * pi * x), (float)Math.Sin(2f * pi * y));

            Float4[] p = model.PackedVectors;
            var h1 = new float[H1Dim];
            for (int j = 0; j < H1Dim; j++)
            {
                float b = GetComponent(p[24 + (j >> 2)], j & 3);
                float z = Dot4(p[j * 2], f0) + Dot4(p[j * 2 + 1], f1) + b;
                h1[j] = (float)Math.Sin(z);
            }

            var h1a = new Float4(h1[0], h1[1], h1[2], h1[3]);
            var h1b = new Float4(h1[4], h1[5], h1[6], h1[7]);
            var h1c = new Float4(h1[8], h1[9], h1[10], h1[11]);

            var h2 = new float[H2Dim];
            for (int k = 0; k < H2Dim; k++)
            {
                int wIdx = 27 + k * 3;
                float b = GetComponent(p[51 + (k >> 2)], k & 3);
                float z = Dot4(p[wIdx], h1a) + Dot4(p[wIdx + 1], h1b) + Dot4(p[wIdx + 2], h1c) + b;
                h2[k] = (float)Math.Sin(z);
            }

            var h2a = new Float4(h2[0], h2[1], h2[2], h2[3]);
            var h2b = new Float4(h2[4], h2[5], h2[6], h2[7]);

            Float4 b3 = p[61];
            float r = Clamp01(model.BaseColor.X + Dot4(p[53], h2a) + Dot4(p[54], h2b) + b3.X);
            float g = Clamp01(model.BaseColor.Y + Dot4(p[55], h2a) + Dot4(p[56], h2b) + b3.Y);
            float bOut = Clamp01(model.BaseColor.Z + Dot4(p[57], h2a) + Dot4(p[58], h2b) + b3.Z);
            float a = Clamp01(model.BaseColor.W + Dot4(p[59], h2a) + Dot4(p[60], h2b) + b3.W);
            return new Float4(r, g, bOut, a);
        }

        public static RgbaImage Decode(TinyNeuralMlpResult model, int width, int height)
        {
            var img = new RgbaImage(width, height);
            for (int y = 0; y < height; y++)
            {
                float v = (y + 0.5f) / height;
                for (int x = 0; x < width; x++)
                {
                    float u = (x + 0.5f) / width;
                    img.SetPixel(x, y, Evaluate(model, u, v));
                }
            }
            return img;
        }

        private static void ComputeFourierFeatures(float u, float v, float[] dst, int offset)
        {
            float x = u * 2f - 1f;
            float y = v * 2f - 1f;
            const float pi = 3.14159265f;
            dst[offset] = x;
            dst[offset + 1] = y;
            dst[offset + 2] = (float)Math.Sin(pi * x);
            dst[offset + 3] = (float)Math.Cos(pi * x);
            dst[offset + 4] = (float)Math.Sin(pi * y);
            dst[offset + 5] = (float)Math.Cos(pi * y);
            dst[offset + 6] = (float)Math.Sin(2f * pi * x);
            dst[offset + 7] = (float)Math.Sin(2f * pi * y);
        }

        private static float Dot4(Float4 a, Float4 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;

        private static float GetComponent(Float4 v, int c)
        {
            switch (c)
            {
                case 0: return v.X;
                case 1: return v.Y;
                case 2: return v.Z;
                default: return v.W;
            }
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}
