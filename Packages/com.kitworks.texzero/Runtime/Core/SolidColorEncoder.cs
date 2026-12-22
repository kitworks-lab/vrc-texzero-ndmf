using System;

namespace KitWorks.TexZero.Core
{
    public sealed class SolidColorResult
    {
        public Float4 Color;
        public float MaxAbsError;
        public float MeanAbsError;
        public bool WithinTolerance;
    }

    public static class SolidColorEncoder
    {
        public static SolidColorResult Encode(RgbaImage image, float maxAllowedError = 0.03f)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            int n = image.Width * image.Height;
            float[] p = image.Pixels;

            double sr = 0, sg = 0, sb = 0, sa = 0;
            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                sr += p[o];
                sg += p[o + 1];
                sb += p[o + 2];
                sa += p[o + 3];
            }

            var mean = new Float4((float)(sr / n), (float)(sg / n), (float)(sb / n), (float)(sa / n));
            float maxErr = 0f;
            double sumErr = 0.0;
            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                float dr = Math.Abs(p[o] - mean.X);
                float dg = Math.Abs(p[o + 1] - mean.Y);
                float db = Math.Abs(p[o + 2] - mean.Z);
                float da = Math.Abs(p[o + 3] - mean.W);
                if (dr > maxErr) maxErr = dr;
                if (dg > maxErr) maxErr = dg;
                if (db > maxErr) maxErr = db;
                if (da > maxErr) maxErr = da;
                sumErr += (dr + dg + db + da) * 0.25;
            }

            return new SolidColorResult
            {
                Color = mean,
                MaxAbsError = maxErr,
                MeanAbsError = (float)(sumErr / n),
                WithinTolerance = maxErr <= maxAllowedError
            };
        }

        public static RgbaImage Decode(SolidColorResult encoded, int width, int height)
        {
            var img = new RgbaImage(width, height);
            float[] p = img.Pixels;
            Float4 c = encoded.Color;
            for (int i = 0; i < width * height; i++)
            {
                int o = i * 4;
                p[o] = c.X;
                p[o + 1] = c.Y;
                p[o + 2] = c.Z;
                p[o + 3] = c.W;
            }
            return img;
        }
    }
}
