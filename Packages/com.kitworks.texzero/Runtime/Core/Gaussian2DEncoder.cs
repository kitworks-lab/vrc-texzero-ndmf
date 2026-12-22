using System;
using System.Diagnostics;

namespace KitWorks.TexZero.Core
{
    public sealed class Gaussian2DResult
    {
        public Float4 BaseColor;
        public int Count;
        public bool AlphaVaries;
        public Float4[] PackedVectors; // Length 64 (_TZ_P0.._TZ_P63)
        public double EncodeTimeMs;
    }

    public static class Gaussian2DEncoder
    {
        public const int MaxGaussians = 32;
        public const int ParameterBankSize = 64;

        private struct GaussianParam
        {
            public float Cx;
            public float Cy;
            public float LogSx;
            public float LogSy;
            public float Theta;
            public float Dr, Dg, Db, Da;
        }

        public static Gaussian2DResult Encode(RgbaImage image, int gaussianCount = 20, int refineSteps = 35)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            var sw = Stopwatch.StartNew();

            int kTarget = Math.Max(1, Math.Min(MaxGaussians, gaussianCount));
            ImageAnalysisMetrics analysis = ImageAnalyzer.Analyze(image);
            bool alphaVaries = analysis.HasVaryingAlpha;

            int gridW = Math.Min(48, image.Width);
            int gridH = Math.Min(48, image.Height);
            RgbaImage small = image.ResizeBilinear(gridW, gridH);
            int n = gridW * gridH;

            var us = new float[n];
            var vs = new float[n];
            var targetR = new float[n];
            var targetG = new float[n];
            var targetB = new float[n];
            var targetA = new float[n];
            for (int y = 0; y < gridH; y++)
            {
                float v = (y + 0.5f) / gridH;
                for (int x = 0; x < gridW; x++)
                {
                    int idx = y * gridW + x;
                    us[idx] = (x + 0.5f) / gridW;
                    vs[idx] = v;
                    int o = idx * 4;
                    // Canonicalize to 8-bit grid precision so float images and RGBA8 Texture2D readbacks produce bit-identical fits
                    targetR[idx] = (float)Math.Round(Clamp01(small.Pixels[o]) * 255f) / 255f;
                    targetG[idx] = (float)Math.Round(Clamp01(small.Pixels[o + 1]) * 255f) / 255f;
                    targetB[idx] = (float)Math.Round(Clamp01(small.Pixels[o + 2]) * 255f) / 255f;
                    targetA[idx] = (float)Math.Round(Clamp01(small.Pixels[o + 3]) * 255f) / 255f;
                }
            }

            float baseR = analysis.MeanColor.X;
            float baseG = analysis.MeanColor.Y;
            float baseB = analysis.MeanColor.Z;
            float baseA = analysis.MeanColor.W;

            var resR = new float[n];
            var resG = new float[n];
            var resB = new float[n];
            var resA = new float[n];
            for (int i = 0; i < n; i++)
            {
                resR[i] = targetR[i] - baseR;
                resG[i] = targetG[i] - baseG;
                resB[i] = targetB[i] - baseB;
                resA[i] = alphaVaries ? (targetA[i] - baseA) : 0f;
            }

            // Candidate shapes (sx, sy, theta)
            var candSx = new[] { 0.42f, 0.24f, 0.14f, 0.08f, 0.045f, 0.32f, 0.32f, 0.20f, 0.20f, 0.28f, 0.28f };
            var candSy = new[] { 0.42f, 0.24f, 0.14f, 0.08f, 0.045f, 0.08f, 0.08f, 0.05f, 0.05f, 0.06f, 0.06f };
            var candTh = new[] { 0f, 0f, 0f, 0f, 0f, 0f, (float)(Math.PI * 0.5), 0f, (float)(Math.PI * 0.5), (float)(Math.PI * 0.25), (float)(Math.PI * 0.75) };
            int candCount = alphaVaries ? 9 : candSx.Length;

            var gaussians = new GaussianParam[kTarget];
            var basis = new float[kTarget][];
            for (int k = 0; k < kTarget; k++) basis[k] = new float[n];
            var tmpBasis = new float[n];

            var pixelErr = new float[n];
            int activeK = 0;
            for (int k = 0; k < kTarget; k++)
            {
                // Find peak residual region using 3x3 smoothed error energy for stable tie-breaking across flat shapes
                float maxPointErr = 0f;
                for (int i = 0; i < n; i++)
                {
                    float e = resR[i] * resR[i] + resG[i] * resG[i] + resB[i] * resB[i] + resA[i] * resA[i];
                    pixelErr[i] = e;
                    if (e > maxPointErr) maxPointErr = e;
                }

                if (maxPointErr < 1e-6f) break;

                int bestIdx = 0;
                float bestLocalErr = -1f;
                for (int y = 0; y < gridH; y++)
                {
                    for (int x = 0; x < gridW; x++)
                    {
                        float sum = 0f;
                        int cnt = 0;
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            int ny = y + dy;
                            if (ny < 0 || ny >= gridH) continue;
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int nx = x + dx;
                                if (nx < 0 || nx >= gridW) continue;
                                sum += pixelErr[ny * gridW + nx];
                                cnt++;
                            }
                        }
                        float avg = sum / cnt;
                        if (avg > bestLocalErr + 1e-5f)
                        {
                            bestLocalErr = avg;
                            bestIdx = y * gridW + x;
                        }
                    }
                }

                float cx = us[bestIdx];
                float cy = vs[bestIdx];

                float bestScore = -1f;
                int bestCand = 0;
                for (int c = 0; c < candCount; c++)
                {
                    float sx = candSx[c];
                    float sy = candSy[c];
                    float th = alphaVaries ? 0f : candTh[c];
                    ComputePrecision(sx, sy, th, alphaVaries, out float a, out float b, out float cc);

                    double dotR = 0, dotG = 0, dotB = 0, dotA = 0, norm2 = 0;
                    for (int i = 0; i < n; i++)
                    {
                        float du = us[i] - cx;
                        float dv = vs[i] - cy;
                        float q = a * du * du + 2f * b * du * dv + cc * dv * dv;
                        if (q > 18f) continue;
                        float g = (float)Math.Exp(-0.5f * q);
                        norm2 += g * g;
                        dotR += g * resR[i];
                        dotG += g * resG[i];
                        dotB += g * resB[i];
                        if (alphaVaries) dotA += g * resA[i];
                    }
                    float score = (float)((dotR * dotR + dotG * dotG + dotB * dotB + dotA * dotA) / (norm2 + 1e-4));
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestCand = c;
                    }
                }

                gaussians[activeK] = new GaussianParam
                {
                    Cx = cx,
                    Cy = cy,
                    LogSx = (float)Math.Log(candSx[bestCand]),
                    LogSy = (float)Math.Log(candSy[bestCand]),
                    Theta = alphaVaries ? 0f : candTh[bestCand]
                };
                EvalBasis(gaussians[activeK], us, vs, alphaVaries, basis[activeK]);
                activeK++;

                // Joint linear least squares solve for base + all active Gaussian amplitudes
                SolveLinearWeights(
                    activeK, n, basis,
                    targetR, targetG, targetB, targetA,
                    alphaVaries,
                    ref baseR, ref baseG, ref baseB, ref baseA,
                    gaussians,
                    resR, resG, resB, resA);
            }

            // Adam refinement on Gaussian geometry (cx, cy, logSx, logSy, theta) + periodic LS weight solve
            if (activeK > 0 && refineSteps > 0)
            {
                int paramStride = 5;
                int totalGeoParams = activeK * paramStride;
                var m1 = new float[totalGeoParams];
                var m2 = new float[totalGeoParams];
                var grads = new float[totalGeoParams];

                var predR = new float[n];
                var predG = new float[n];
                var predB = new float[n];
                var predA = new float[n];

                const float lr = 0.018f;
                const float beta1 = 0.9f;
                const float beta2 = 0.999f;
                const float eps = 1e-8f;

                for (int step = 1; step <= refineSteps; step++)
                {
                    for (int i = 0; i < n; i++)
                    {
                        predR[i] = baseR;
                        predG[i] = baseG;
                        predB[i] = baseB;
                        predA[i] = baseA;
                    }
                    for (int k = 0; k < activeK; k++)
                    {
                        EvalBasis(gaussians[k], us, vs, alphaVaries, basis[k]);
                        float dr = gaussians[k].Dr;
                        float dg = gaussians[k].Dg;
                        float db = gaussians[k].Db;
                        float da = gaussians[k].Da;
                        float[] bk = basis[k];
                        for (int i = 0; i < n; i++)
                        {
                            float g = bk[i];
                            predR[i] += dr * g;
                            predG[i] += dg * g;
                            predB[i] += db * g;
                            if (alphaVaries) predA[i] += da * g;
                        }
                    }

                    Array.Clear(grads, 0, grads.Length);
                    float invN = 2f / n;

                    for (int k = 0; k < activeK; k++)
                    {
                        GaussianParam gp = gaussians[k];
                        float sx = (float)Math.Exp(gp.LogSx);
                        float sy = (float)Math.Exp(gp.LogSy);
                        float invSx2 = 1f / (sx * sx);
                        float invSy2 = 1f / (sy * sy);
                        float cosT = alphaVaries ? 1f : (float)Math.Cos(gp.Theta);
                        float sinT = alphaVaries ? 0f : (float)Math.Sin(gp.Theta);

                        float gCx = 0f, gCy = 0f, gLogSx = 0f, gLogSy = 0f, gTh = 0f;
                        float[] bk = basis[k];

                        for (int i = 0; i < n; i++)
                        {
                            float g = bk[i];
                            if (g < 1e-5f) continue;

                            float er = predR[i] - targetR[i];
                            float eg = predG[i] - targetG[i];
                            float eb = predB[i] - targetB[i];
                            float ea = alphaVaries ? (predA[i] - targetA[i]) : 0f;

                            float dLdg = invN * (er * gp.Dr + eg * gp.Dg + eb * gp.Db + ea * gp.Da);
                            float dLdq = dLdg * (-0.5f * g);

                            float du = us[i] - gp.Cx;
                            float dv = vs[i] - gp.Cy;
                            float xr = du * cosT + dv * sinT;
                            float yr = -du * sinT + dv * cosT;

                            float dqdXr = 2f * xr * invSx2;
                            float dqdYr = 2f * yr * invSy2;

                            // dxr/dcx = -cosT, dyr/dcx = sinT
                            gCx += dLdq * (-dqdXr * cosT + dqdYr * sinT);
                            // dxr/dcy = -sinT, dyr/dcy = -cosT
                            gCy += dLdq * (-dqdXr * sinT - dqdYr * cosT);
                            // d(xr^2 * exp(-2 logSx))/d(logSx) = -2 xr^2 invSx2
                            gLogSx += dLdq * (-2f * xr * xr * invSx2);
                            gLogSy += dLdq * (-2f * yr * yr * invSy2);
                            if (!alphaVaries)
                            {
                                // dxr/dth = yr, dyr/dth = -xr
                                gTh += dLdq * (dqdXr * yr - dqdYr * xr);
                            }
                        }

                        int pOff = k * paramStride;
                        grads[pOff] = gCx;
                        grads[pOff + 1] = gCy;
                        grads[pOff + 2] = gLogSx;
                        grads[pOff + 3] = gLogSy;
                        grads[pOff + 4] = gTh;
                    }

                    float bc1 = 1f - (float)Math.Pow(beta1, step);
                    float bc2 = 1f - (float)Math.Pow(beta2, step);
                    float stepLr = lr * (0.5f + 0.5f * (float)Math.Cos(Math.PI * step / (refineSteps + 1)));

                    for (int k = 0; k < activeK; k++)
                    {
                        int pOff = k * paramStride;
                        float dCx = AdamDelta(pOff, grads[pOff], m1, m2, beta1, beta2, bc1, bc2, eps, stepLr);
                        float dCy = AdamDelta(pOff + 1, grads[pOff + 1], m1, m2, beta1, beta2, bc1, bc2, eps, stepLr);
                        float dLogSx = AdamDelta(pOff + 2, grads[pOff + 2], m1, m2, beta1, beta2, bc1, bc2, eps, stepLr);
                        float dLogSy = AdamDelta(pOff + 3, grads[pOff + 3], m1, m2, beta1, beta2, bc1, bc2, eps, stepLr);
                        float dTh = AdamDelta(pOff + 4, grads[pOff + 4], m1, m2, beta1, beta2, bc1, bc2, eps, stepLr);

                        gaussians[k].Cx = Clamp(gaussians[k].Cx - dCx, -0.25f, 1.25f);
                        gaussians[k].Cy = Clamp(gaussians[k].Cy - dCy, -0.25f, 1.25f);
                        gaussians[k].LogSx = Clamp(gaussians[k].LogSx - dLogSx, -4.0f, 0.5f);
                        gaussians[k].LogSy = Clamp(gaussians[k].LogSy - dLogSy, -4.0f, 0.5f);
                        if (!alphaVaries) gaussians[k].Theta -= dTh;
                    }

                    if (step % 7 == 0 || step == refineSteps)
                    {
                        for (int k = 0; k < activeK; k++)
                            EvalBasis(gaussians[k], us, vs, alphaVaries, basis[k]);
                        SolveLinearWeights(
                            activeK, n, basis,
                            targetR, targetG, targetB, targetA,
                            alphaVaries,
                            ref baseR, ref baseG, ref baseB, ref baseA,
                            gaussians,
                            resR, resG, resB, resA);
                    }
                }
            }

            // Pack into 64 Float4 vectors (_TZ_P0.._TZ_P63)
            var packed = new Float4[ParameterBankSize];
            for (int k = 0; k < activeK; k++)
            {
                GaussianParam gp = gaussians[k];
                float sx = (float)Math.Exp(gp.LogSx);
                float sy = (float)Math.Exp(gp.LogSy);
                if (!alphaVaries)
                {
                    ComputePrecision(sx, sy, gp.Theta, false, out float a, out float b, out float c);
                    packed[k * 2] = new Float4(gp.Cx, gp.Cy, a, b);
                    packed[k * 2 + 1] = new Float4(gp.Dr, gp.Dg, gp.Db, c);
                }
                else
                {
                    float invSx2 = 1f / (sx * sx);
                    float invSy2 = 1f / (sy * sy);
                    packed[k * 2] = new Float4(gp.Cx, gp.Cy, invSx2, invSy2);
                    packed[k * 2 + 1] = new Float4(gp.Dr, gp.Dg, gp.Db, gp.Da);
                }
            }

            sw.Stop();
            return new Gaussian2DResult
            {
                BaseColor = new Float4(baseR, baseG, baseB, baseA),
                Count = activeK,
                AlphaVaries = alphaVaries,
                PackedVectors = packed,
                EncodeTimeMs = sw.Elapsed.TotalMilliseconds
            };
        }

        /// <summary>
        /// Exact CPU evaluator matching TexZeroCustomInsert.hlsl EvalParametric2DGS bit-for-bit.
        /// </summary>
        public static Float4 Evaluate(Gaussian2DResult model, float u, float v)
        {
            u = u - (float)Math.Floor(u);
            v = v - (float)Math.Floor(v);

            float r = model.BaseColor.X;
            float g = model.BaseColor.Y;
            float b = model.BaseColor.Z;
            float a = model.BaseColor.W;

            Float4[] p = model.PackedVectors;
            int count = Math.Min(model.Count, MaxGaussians);

            if (!model.AlphaVaries)
            {
                for (int k = 0; k < count; k++)
                {
                    Float4 p0 = p[k * 2];
                    Float4 p1 = p[k * 2 + 1];
                    float du = u - p0.X;
                    float dv = v - p0.Y;
                    float q = p0.Z * du * du + 2f * p0.W * du * dv + p1.W * dv * dv;
                    if (q < 0f) q = 0f;
                    float w = (float)Math.Exp(-0.5f * q);
                    r += p1.X * w;
                    g += p1.Y * w;
                    b += p1.Z * w;
                }
            }
            else
            {
                for (int k = 0; k < count; k++)
                {
                    Float4 p0 = p[k * 2];
                    Float4 p1 = p[k * 2 + 1];
                    float du = u - p0.X;
                    float dv = v - p0.Y;
                    float q = p0.Z * du * du + p0.W * dv * dv;
                    float w = (float)Math.Exp(-0.5f * q);
                    r += p1.X * w;
                    g += p1.Y * w;
                    b += p1.Z * w;
                    a += p1.W * w;
                }
            }

            return new Float4(Clamp01(r), Clamp01(g), Clamp01(b), Clamp01(a));
        }

        public static RgbaImage Decode(Gaussian2DResult model, int width, int height)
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

        private static void ComputePrecision(float sx, float sy, float theta, bool axisAligned, out float a, out float b, out float c)
        {
            float invSx2 = 1f / Math.Max(1e-5f, sx * sx);
            float invSy2 = 1f / Math.Max(1e-5f, sy * sy);
            if (axisAligned)
            {
                a = invSx2;
                b = 0f;
                c = invSy2;
                return;
            }
            float cosT = (float)Math.Cos(theta);
            float sinT = (float)Math.Sin(theta);
            a = cosT * cosT * invSx2 + sinT * sinT * invSy2;
            b = cosT * sinT * (invSx2 - invSy2);
            c = sinT * sinT * invSx2 + cosT * cosT * invSy2;
        }

        private static void EvalBasis(GaussianParam gp, float[] us, float[] vs, bool alphaVaries, float[] output)
        {
            float sx = (float)Math.Exp(gp.LogSx);
            float sy = (float)Math.Exp(gp.LogSy);
            ComputePrecision(sx, sy, gp.Theta, alphaVaries, out float a, out float b, out float c);
            int n = us.Length;
            for (int i = 0; i < n; i++)
            {
                float du = us[i] - gp.Cx;
                float dv = vs[i] - gp.Cy;
                float q = a * du * du + 2f * b * du * dv + c * dv * dv;
                if (q < 0f) q = 0f;
                output[i] = q > 24f ? 0f : (float)Math.Exp(-0.5f * q);
            }
        }

        private static void SolveLinearWeights(
            int activeK,
            int n,
            float[][] basis,
            float[] targetR, float[] targetG, float[] targetB, float[] targetA,
            bool alphaVaries,
            ref float baseR, ref float baseG, ref float baseB, ref float baseA,
            GaussianParam[] gaussians,
            float[] resR, float[] resG, float[] resB, float[] resA)
        {
            // Solve (M^T M + lambda I) X = M^T Y where col 0 is constant 1, cols 1..activeK are basis[0..activeK-1]
            int m = activeK + 1;
            int channels = alphaVaries ? 4 : 3;
            var aMat = new double[m * m];
            var rhs = new double[m * channels];

            aMat[0] = n;
            double sumTr = 0, sumTg = 0, sumTb = 0, sumTa = 0;
            for (int i = 0; i < n; i++)
            {
                sumTr += targetR[i];
                sumTg += targetG[i];
                sumTb += targetB[i];
                if (alphaVaries) sumTa += targetA[i];
            }
            rhs[0] = sumTr;
            rhs[1] = sumTg;
            rhs[2] = sumTb;
            if (alphaVaries) rhs[3] = sumTa;

            for (int r = 0; r < activeK; r++)
            {
                float[] br = basis[r];
                double s1 = 0, dr = 0, dg = 0, db = 0, da = 0;
                for (int i = 0; i < n; i++)
                {
                    float v = br[i];
                    s1 += v;
                    dr += v * targetR[i];
                    dg += v * targetG[i];
                    db += v * targetB[i];
                    if (alphaVaries) da += v * targetA[i];
                }
                int row = r + 1;
                aMat[row] = s1;
                aMat[row * m] = s1;
                rhs[row * channels] = dr;
                rhs[row * channels + 1] = dg;
                rhs[row * channels + 2] = db;
                if (alphaVaries) rhs[row * channels + 3] = da;

                for (int c = r; c < activeK; c++)
                {
                    float[] bc = basis[c];
                    double dot = 0;
                    for (int i = 0; i < n; i++) dot += br[i] * bc[i];
                    aMat[row * m + (c + 1)] = dot;
                    aMat[(c + 1) * m + row] = dot;
                }
            }

            // Ridge regularization to prevent ill-conditioned oscillations
            const double ridge = 1e-2;
            for (int d = 1; d < m; d++) aMat[d * m + d] += ridge;

            if (SolveSymmetricLinearSystem(aMat, rhs, m, channels))
            {
                baseR = (float)rhs[0];
                baseG = (float)rhs[1];
                baseB = (float)rhs[2];
                if (alphaVaries) baseA = (float)rhs[3];

                for (int k = 0; k < activeK; k++)
                {
                    int off = (k + 1) * channels;
                    gaussians[k].Dr = Clamp((float)rhs[off], -4f, 4f);
                    gaussians[k].Dg = Clamp((float)rhs[off + 1], -4f, 4f);
                    gaussians[k].Db = Clamp((float)rhs[off + 2], -4f, 4f);
                    gaussians[k].Da = alphaVaries ? Clamp((float)rhs[off + 3], -4f, 4f) : 0f;
                }
            }

            // Update residuals
            for (int i = 0; i < n; i++)
            {
                float pr = baseR, pg = baseG, pb = baseB, pa = baseA;
                for (int k = 0; k < activeK; k++)
                {
                    float g = basis[k][i];
                    pr += gaussians[k].Dr * g;
                    pg += gaussians[k].Dg * g;
                    pb += gaussians[k].Db * g;
                    if (alphaVaries) pa += gaussians[k].Da * g;
                }
                resR[i] = targetR[i] - pr;
                resG[i] = targetG[i] - pg;
                resB[i] = targetB[i] - pb;
                resA[i] = alphaVaries ? (targetA[i] - pa) : 0f;
            }
        }

        private static bool SolveSymmetricLinearSystem(double[] a, double[] b, int n, int rhsCols)
        {
            // Gaussian elimination with partial pivoting
            for (int col = 0; col < n; col++)
            {
                int pivot = col;
                double maxAbs = Math.Abs(a[col * n + col]);
                for (int r = col + 1; r < n; r++)
                {
                    double v = Math.Abs(a[r * n + col]);
                    if (v > maxAbs)
                    {
                        maxAbs = v;
                        pivot = r;
                    }
                }
                if (maxAbs < 1e-12) return false;

                if (pivot != col)
                {
                    for (int c = col; c < n; c++)
                    {
                        double tmp = a[col * n + c];
                        a[col * n + c] = a[pivot * n + c];
                        a[pivot * n + c] = tmp;
                    }
                    for (int k = 0; k < rhsCols; k++)
                    {
                        double tmp = b[col * rhsCols + k];
                        b[col * rhsCols + k] = b[pivot * rhsCols + k];
                        b[pivot * rhsCols + k] = tmp;
                    }
                }

                double diag = a[col * n + col];
                for (int r = col + 1; r < n; r++)
                {
                    double factor = a[r * n + col] / diag;
                    if (Math.Abs(factor) < 1e-15) continue;
                    for (int c = col + 1; c < n; c++)
                        a[r * n + c] -= factor * a[col * n + c];
                    for (int k = 0; k < rhsCols; k++)
                        b[r * rhsCols + k] -= factor * b[col * rhsCols + k];
                }
            }

            for (int r = n - 1; r >= 0; r--)
            {
                double diag = a[r * n + r];
                for (int k = 0; k < rhsCols; k++)
                {
                    double sum = b[r * rhsCols + k];
                    for (int c = r + 1; c < n; c++)
                        sum -= a[r * n + c] * b[c * rhsCols + k];
                    b[r * rhsCols + k] = sum / diag;
                }
            }
            return true;
        }

        private static float AdamDelta(int idx, float grad, float[] m1, float[] m2, float b1, float b2, float bc1, float bc2, float eps, float lr)
        {
            float v1 = b1 * m1[idx] + (1f - b1) * grad;
            float v2 = b2 * m2[idx] + (1f - b2) * grad * grad;
            m1[idx] = v1;
            m2[idx] = v2;
            float mh = v1 / bc1;
            float vh = v2 / bc2;
            return lr * mh / ((float)Math.Sqrt(vh) + eps);
        }

        private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}
