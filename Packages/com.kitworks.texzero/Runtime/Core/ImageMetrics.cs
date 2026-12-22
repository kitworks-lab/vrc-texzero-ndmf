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

    public static class ImageMetrics
    {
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
