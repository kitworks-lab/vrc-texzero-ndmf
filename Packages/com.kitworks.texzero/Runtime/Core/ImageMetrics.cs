using System;

namespace KitWorks.TexZero.Core
{
    public readonly struct QualityMetrics
    {
        public readonly double PsnrRgbDb;
        public readonly double PsnrRgbaDb;
        public readonly double Ssim;
        public readonly double MeanAbsError;
        public readonly double MaxAbsError;

        public QualityMetrics(double psnrRgbDb, double psnrRgbaDb, double ssim, double meanAbsError, double maxAbsError)
        {
            PsnrRgbDb = psnrRgbDb;
            PsnrRgbaDb = psnrRgbaDb;
            Ssim = ssim;
            MeanAbsError = meanAbsError;
            MaxAbsError = maxAbsError;
        }
    }

    /// <summary>
    /// Quantitative blockiness / mosaic metrics measuring 4x4 and 8x8 block-boundary gradient discontinuities
    /// relative to interior gradients, plus gradient roughness error for rotated/projected 3D renders.
    /// Ideal smooth natural image has BlockinessRatio4 ~= 1.00, BlockinessRatio8 ~= 1.00, ExcessBlockiness ~= 0.00.
    /// </summary>
    public readonly struct BlockinessMetrics
    {
        public readonly double BlockinessRatio4;
        public readonly double BlockinessRatio8;
        public readonly double CombinedBlockinessRatio;
        public readonly double ExcessBlockiness;
        public readonly double BoundaryGrad4;
        public readonly double InteriorGrad4;
        public readonly double GradientRoughnessError;
        public readonly double SmoothnessRatio;

        public BlockinessMetrics(
            double blockinessRatio4,
            double blockinessRatio8,
            double combinedBlockinessRatio,
            double excessBlockiness,
            double boundaryGrad4,
            double interiorGrad4,
            double gradientRoughnessError,
            double smoothnessRatio)
        {
            BlockinessRatio4 = blockinessRatio4;
            BlockinessRatio8 = blockinessRatio8;
            CombinedBlockinessRatio = combinedBlockinessRatio;
            ExcessBlockiness = excessBlockiness;
            BoundaryGrad4 = boundaryGrad4;
            InteriorGrad4 = interiorGrad4;
            GradientRoughnessError = gradientRoughnessError;
            SmoothnessRatio = smoothnessRatio;
        }
    }

    /// <summary>
    /// Quantitative perceptual sharpness metrics (Laplacian high-frequency energy &amp; Sobel Tenengrad)
    /// and their ratio relative to the full-resolution reference image (1.00 = matches reference sharpness).
    /// </summary>
    public readonly struct SharpnessMetrics
    {
        public readonly double LaplacianEnergy;
        public readonly double TenengradEnergy;
        public readonly double SharpnessRatio;
        public readonly double TenengradRatio;

        public SharpnessMetrics(double laplacianEnergy, double tenengradEnergy, double sharpnessRatio, double tenengradRatio)
        {
            LaplacianEnergy = laplacianEnergy;
            TenengradEnergy = tenengradEnergy;
            SharpnessRatio = sharpnessRatio;
            TenengradRatio = tenengradRatio;
        }
    }

    public static class ImageMetrics
    {
        /// <summary>
        /// Computes standalone Laplacian and Tenengrad (Sobel) sharpness energies on image luminance.
        /// </summary>
        public static SharpnessMetrics ComputeSharpness(RgbaImage image)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            ComputeSharpnessEnergies(image, out double lap, out double ten);
            return new SharpnessMetrics(lap, ten, 1.0, 1.0);
        }

        /// <summary>
        /// Computes candidate sharpness metrics and their ratios relative to the full-resolution reference image.
        /// </summary>
        public static SharpnessMetrics ComputeSharpness(RgbaImage reference, RgbaImage candidate)
        {
            if (reference == null) throw new ArgumentNullException(nameof(reference));
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            if (reference.Width != candidate.Width || reference.Height != candidate.Height)
            {
                candidate = candidate.ResizeBilinear(reference.Width, reference.Height);
            }

            ComputeSharpnessEnergies(reference, out double refLap, out double refTen);
            ComputeSharpnessEnergies(candidate, out double candLap, out double candTen);

            double lapRatio = refLap > 1e-8 ? (candLap / refLap) : 1.0;
            double tenRatio = refTen > 1e-8 ? (candTen / refTen) : 1.0;
            return new SharpnessMetrics(candLap, candTen, lapRatio, tenRatio);
        }

        private static void ComputeSharpnessEnergies(RgbaImage img, out double lapEnergy, out double tenEnergy)
        {
            int w = img.Width;
            int h = img.Height;
            if (w < 3 || h < 3)
            {
                lapEnergy = 0.0;
                tenEnergy = 0.0;
                return;
            }

            float[] px = img.Pixels;
            var luma = new double[w * h];
            for (int i = 0; i < w * h; i++)
            {
                int o = i * 4;
                luma[i] = 0.299 * px[o] + 0.587 * px[o + 1] + 0.114 * px[o + 2];
            }

            double lapSum = 0.0;
            double tenSum = 0.0;
            long count = 0;
            for (int y = 1; y < h - 1; y++)
            {
                int r0 = (y - 1) * w;
                int r1 = y * w;
                int r2 = (y + 1) * w;
                for (int x = 1; x < w - 1; x++)
                {
                    double y00 = luma[r0 + x - 1], y10 = luma[r0 + x], y20 = luma[r0 + x + 1];
                    double y01 = luma[r1 + x - 1], y11 = luma[r1 + x], y21 = luma[r1 + x + 1];
                    double y02 = luma[r2 + x - 1], y12 = luma[r2 + x], y22 = luma[r2 + x + 1];

                    double lap = Math.Abs(4.0 * y11 - y10 - y12 - y01 - y21);
                    double gx = ((y20 + 2.0 * y21 + y22) - (y00 + 2.0 * y01 + y02)) * 0.25;
                    double gy = ((y02 + 2.0 * y12 + y22) - (y00 + 2.0 * y10 + y20)) * 0.25;

                    lapSum += lap;
                    tenSum += gx * gx + gy * gy;
                    count++;
                }
            }

            lapEnergy = count > 0 ? lapSum / count : 0.0;
            tenEnergy = count > 0 ? Math.Sqrt(tenSum / count) : 0.0;
        }
        /// <summary>
        /// Computes standalone 4x4 / 8x8 Blockiness Ratio (boundary mean abs gradient / interior mean abs gradient).
        /// Values near 1.00 indicate zero grid blockiness; values significantly above 1.00 indicate mosaic block seams.
        /// </summary>
        public static BlockinessMetrics ComputeBlockiness(RgbaImage image)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            double r4 = ComputeGridBlockinessRatio(image, 4, out double b4, out double i4);
            double r8 = ComputeGridBlockinessRatio(image, 8, out _, out _);
            double combined = Math.Max(r4, r8);
            double excess = Math.Max(0.0, combined - 1.0);
            return new BlockinessMetrics(r4, r8, combined, excess, b4, i4, 0.0, 1.0);
        }

        /// <summary>
        /// Computes candidate Blockiness Ratio, ExcessBlockiness over reference, and local GradientRoughnessError
        /// (captures both axis-aligned 4x4/8x8 block seams and projected 3D diagonal staircase/mosaic jaggies).
        /// </summary>
        public static BlockinessMetrics ComputeBlockiness(RgbaImage reference, RgbaImage candidate)
        {
            if (reference == null) throw new ArgumentNullException(nameof(reference));
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            if (reference.Width != candidate.Width || reference.Height != candidate.Height)
            {
                candidate = candidate.ResizeBilinear(reference.Width, reference.Height);
            }

            double refR4 = ComputeGridBlockinessRatio(reference, 4, out _, out _);
            double refR8 = ComputeGridBlockinessRatio(reference, 8, out _, out _);
            double refCombined = Math.Max(refR4, refR8);

            double candR4 = ComputeGridBlockinessRatio(candidate, 4, out double b4, out double i4);
            double candR8 = ComputeGridBlockinessRatio(candidate, 8, out _, out _);
            double candCombined = Math.Max(candR4, candR8);

            double excess = Math.Max(0.0, candCombined - refCombined);
            ComputeGradientRoughness(reference, candidate, out double gradRoughErr, out double smoothnessRatio);

            return new BlockinessMetrics(candR4, candR8, candCombined, excess, b4, i4, gradRoughErr, smoothnessRatio);
        }

        private static double ComputeGridBlockinessRatio(RgbaImage img, int blockSize, out double boundaryGrad, out double interiorGrad)
        {
            int w = img.Width;
            int h = img.Height;
            float[] px = img.Pixels;
            if (w <= blockSize || h <= blockSize)
            {
                boundaryGrad = 0.0;
                interiorGrad = 0.0;
                return 1.0;
            }

            double boundSum = 0.0;
            long boundCnt = 0;
            double interSum = 0.0;
            long interCnt = 0;

            // Horizontal gradients
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 1; x < w; x++)
                {
                    int o1 = (row + x) * 4;
                    int o0 = o1 - 4;
                    double d = (Math.Abs(px[o1] - px[o0]) + Math.Abs(px[o1 + 1] - px[o0 + 1]) + Math.Abs(px[o1 + 2] - px[o0 + 2])) * (1.0 / 3.0);
                    if ((x % blockSize) == 0)
                    {
                        boundSum += d;
                        boundCnt++;
                    }
                    else
                    {
                        interSum += d;
                        interCnt++;
                    }
                }
            }

            // Vertical gradients
            for (int y = 1; y < h; y++)
            {
                int row1 = y * w;
                int row0 = (y - 1) * w;
                bool isBoundY = (y % blockSize) == 0;
                for (int x = 0; x < w; x++)
                {
                    int o1 = (row1 + x) * 4;
                    int o0 = (row0 + x) * 4;
                    double d = (Math.Abs(px[o1] - px[o0]) + Math.Abs(px[o1 + 1] - px[o0 + 1]) + Math.Abs(px[o1 + 2] - px[o0 + 2])) * (1.0 / 3.0);
                    if (isBoundY)
                    {
                        boundSum += d;
                        boundCnt++;
                    }
                    else
                    {
                        interSum += d;
                        interCnt++;
                    }
                }
            }

            boundaryGrad = boundCnt > 0 ? boundSum / boundCnt : 0.0;
            interiorGrad = interCnt > 0 ? interSum / interCnt : 0.0;

            if (boundaryGrad < 1e-6 && interiorGrad < 1e-6) return 1.0;
            if (interiorGrad < 1e-6) return Math.Min(10.0, boundaryGrad / 1e-6);
            return boundaryGrad / interiorGrad;
        }

        private static void ComputeGradientRoughness(RgbaImage refImg, RgbaImage candImg, out double roughnessErr, out double smoothnessRatio)
        {
            int w = refImg.Width;
            int h = refImg.Height;
            float[] a = refImg.Pixels;
            float[] b = candImg.Pixels;
            if (w < 2 || h < 2)
            {
                roughnessErr = 0.0;
                smoothnessRatio = 1.0;
                return;
            }

            double refGradSum = 0.0;
            double candGradSum = 0.0;
            double diffSum = 0.0;
            long count = 0;

            for (int y = 0; y < h - 1; y++)
            {
                int row0 = y * w;
                int row1 = (y + 1) * w;
                for (int x = 0; x < w - 1; x++)
                {
                    int o00 = (row0 + x) * 4;
                    int o10 = o00 + 4;
                    int o01 = (row1 + x) * 4;

                    double arx = a[o10] - a[o00], agx = a[o10 + 1] - a[o00 + 1], abx = a[o10 + 2] - a[o00 + 2];
                    double ary = a[o01] - a[o00], agy = a[o01 + 1] - a[o00 + 1], aby = a[o01 + 2] - a[o00 + 2];

                    double brx = b[o10] - b[o00], bgx = b[o10 + 1] - b[o00 + 1], bbx = b[o10 + 2] - b[o00 + 2];
                    double bry = b[o01] - b[o00], bgy = b[o01 + 1] - b[o00 + 1], bby = b[o01 + 2] - b[o00 + 2];

                    double rMag = (Math.Abs(arx) + Math.Abs(agx) + Math.Abs(abx) + Math.Abs(ary) + Math.Abs(agy) + Math.Abs(aby)) * (1.0 / 6.0);
                    double cMag = (Math.Abs(brx) + Math.Abs(bgx) + Math.Abs(bbx) + Math.Abs(bry) + Math.Abs(bgy) + Math.Abs(bby)) * (1.0 / 6.0);
                    double dErr = (Math.Abs(brx - arx) + Math.Abs(bgx - agx) + Math.Abs(bbx - abx) +
                                   Math.Abs(bry - ary) + Math.Abs(bgy - agy) + Math.Abs(bby - aby)) * (1.0 / 6.0);

                    refGradSum += rMag;
                    candGradSum += cMag;
                    diffSum += dErr;
                    count++;
                }
            }

            roughnessErr = count > 0 ? diffSum / count : 0.0;
            smoothnessRatio = refGradSum > 1e-8 ? (candGradSum / refGradSum) : 1.0;
        }
        public static QualityMetrics Compute(RgbaImage reference, RgbaImage candidate)
        {
            if (reference == null) throw new ArgumentNullException(nameof(reference));
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            if (reference.Width != candidate.Width || reference.Height != candidate.Height)
            {
                candidate = candidate.ResizeBilinear(reference.Width, reference.Height);
            }

            int pixelCount = reference.Width * reference.Height;
            double mseRgb = 0.0;
            double mseRgba = 0.0;
            double sumAbs = 0.0;
            double maxAbs = 0.0;

            float[] a = reference.Pixels;
            float[] b = candidate.Pixels;
            for (int i = 0; i < pixelCount; i++)
            {
                int o = i * 4;
                double dr = Math.Abs(a[o] - b[o]);
                double dg = Math.Abs(a[o + 1] - b[o + 1]);
                double db = Math.Abs(a[o + 2] - b[o + 2]);
                double da = Math.Abs(a[o + 3] - b[o + 3]);

                mseRgb += dr * dr + dg * dg + db * db;
                mseRgba += dr * dr + dg * dg + db * db + da * da;
                sumAbs += dr + dg + db;
                if (dr > maxAbs) maxAbs = dr;
                if (dg > maxAbs) maxAbs = dg;
                if (db > maxAbs) maxAbs = db;
                if (da > maxAbs) maxAbs = da;
            }

            mseRgb /= (pixelCount * 3.0);
            mseRgba /= (pixelCount * 4.0);
            double mae = sumAbs / (pixelCount * 3.0);

            double psnrRgb = mseRgb <= 1e-10 ? 99.99 : Math.Min(99.99, 10.0 * Math.Log10(1.0 / mseRgb));
            double psnrRgba = mseRgba <= 1e-10 ? 99.99 : Math.Min(99.99, 10.0 * Math.Log10(1.0 / mseRgba));
            double ssim = ComputeLumaSsim(reference, candidate);

            return new QualityMetrics(psnrRgb, psnrRgba, ssim, mae, maxAbs);
        }

        private static double ComputeLumaSsim(RgbaImage refImg, RgbaImage candImg)
        {
            int w = refImg.Width;
            int h = refImg.Height;
            const int blockSize = 8;
            const double c1 = 0.01 * 0.01;
            const double c2 = 0.03 * 0.03;

            var yRef = new double[w * h];
            var yCand = new double[w * h];
            for (int i = 0; i < w * h; i++)
            {
                int o = i * 4;
                yRef[i] = 0.299 * refImg.Pixels[o] + 0.587 * refImg.Pixels[o + 1] + 0.114 * refImg.Pixels[o + 2];
                yCand[i] = 0.299 * candImg.Pixels[o] + 0.587 * candImg.Pixels[o + 1] + 0.114 * candImg.Pixels[o + 2];
            }

            int blocks = 0;
            double ssimSum = 0.0;
            int stepY = Math.Max(1, Math.Min(blockSize, h));
            int stepX = Math.Max(1, Math.Min(blockSize, w));

            for (int by = 0; by < h; by += stepY)
            {
                int ey = Math.Min(h, by + stepY);
                for (int bx = 0; bx < w; bx += stepX)
                {
                    int ex = Math.Min(w, bx + stepX);
                    int n = (ex - bx) * (ey - by);
                    if (n <= 0) continue;

                    double meanX = 0.0, meanY = 0.0;
                    for (int y = by; y < ey; y++)
                    {
                        int row = y * w;
                        for (int x = bx; x < ex; x++)
                        {
                            meanX += yRef[row + x];
                            meanY += yCand[row + x];
                        }
                    }
                    meanX /= n;
                    meanY /= n;

                    double varX = 0.0, varY = 0.0, covXY = 0.0;
                    for (int y = by; y < ey; y++)
                    {
                        int row = y * w;
                        for (int x = bx; x < ex; x++)
                        {
                            double dx = yRef[row + x] - meanX;
                            double dy = yCand[row + x] - meanY;
                            varX += dx * dx;
                            varY += dy * dy;
                            covXY += dx * dy;
                        }
                    }
                    double denomN = n > 1 ? (n - 1) : 1.0;
                    varX /= denomN;
                    varY /= denomN;
                    covXY /= denomN;

                    double num = (2.0 * meanX * meanY + c1) * (2.0 * covXY + c2);
                    double den = (meanX * meanX + meanY * meanY + c1) * (varX + varY + c2);
                    ssimSum += den > 1e-12 ? (num / den) : 1.0;
                    blocks++;
                }
            }

            return blocks > 0 ? Math.Max(-1.0, Math.Min(1.0, ssimSum / blocks)) : 1.0;
        }
    }
}
