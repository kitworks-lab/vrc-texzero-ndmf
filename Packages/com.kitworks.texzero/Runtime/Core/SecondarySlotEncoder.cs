using System;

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
            int res = ClampInt(targetResolution, 16, 128);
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

        private static int ClampInt(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}
