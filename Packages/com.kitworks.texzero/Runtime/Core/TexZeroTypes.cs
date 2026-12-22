using System;
using System.Security.Cryptography;

namespace KitWorks.TexZero.Core
{
    public enum TexZeroMode
    {
        KeepTexture = 0,
        Auto = 1,
        SolidColor = 2,
        Parametric2DGS = 3,
        TinyNeuralMLP = 4,
        VertexColorBake = 5,
        PackedPaletteShader = 6
    }

    public enum TexZeroQualityPreset
    {
        Light = 0,
        Balanced = 1,
        High = 2
    }

    public enum TexZeroPaletteFilterMode
    {
        Auto = 0,
        Nearest = 1,
        Bilinear = 2
    }

    public enum TexZeroOptimizationProfile
    {
        PracticalAuto = 0,
        AggressiveZeroTex = 1,
        Custom = 2
    }

    public enum TextureMemoryFormat
    {
        BC7_1Bpp = 0,
        BC1_0_5Bpp = 1,
        RGBA32_4Bpp = 2,
        ASTC6x6_0_44Bpp = 3
    }

    public static class TexZeroShaderModeId
    {
        public const int KeepTexture = 0;
        public const int SolidColor = 1;
        public const int Parametric2DGS = 2;
        public const int TinyNeuralMLP = 3;
        public const int VertexColorBake = 4;
    }

    public readonly struct Float4
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;
        public readonly float W;

        public Float4(float x, float y, float z, float w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        public static Float4 Zero => new Float4(0f, 0f, 0f, 0f);
        public static Float4 One => new Float4(1f, 1f, 1f, 1f);
    }

    public readonly struct Float2
    {
        public readonly float X;
        public readonly float Y;

        public Float2(float x, float y)
        {
            X = x;
            Y = y;
        }
    }

    public readonly struct Float3
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;

        public Float3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }
    }

    /// <summary>
    /// Engine-independent RGBA image stored in perceptual sRGB [0, 1].
    /// Row-major bottom-to-top (y = 0 corresponds to UV v = 0), matching Unity Texture2D.GetPixels().
    /// </summary>
    public sealed class RgbaImage
    {
        public int Width { get; }
        public int Height { get; }
        public float[] Pixels { get; }

        public RgbaImage(int width, int height)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
            Width = width;
            Height = height;
            Pixels = new float[width * height * 4];
        }

        public RgbaImage(int width, int height, float[] pixels)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
            if (pixels == null || pixels.Length != width * height * 4)
                throw new ArgumentException("Pixel buffer length mismatch.", nameof(pixels));
            Width = width;
            Height = height;
            Pixels = pixels;
        }

        public Float4 GetPixel(int x, int y)
        {
            x = ClampInt(x, 0, Width - 1);
            y = ClampInt(y, 0, Height - 1);
            int idx = (y * Width + x) * 4;
            return new Float4(Pixels[idx], Pixels[idx + 1], Pixels[idx + 2], Pixels[idx + 3]);
        }

        public void SetPixel(int x, int y, Float4 color)
        {
            int idx = (y * Width + x) * 4;
            Pixels[idx] = color.X;
            Pixels[idx + 1] = color.Y;
            Pixels[idx + 2] = color.Z;
            Pixels[idx + 3] = color.W;
        }

        public Float4 SampleBilinear(float u, float v)
        {
            // Wrap repeat UV to [0, 1)
            u = u - (float)Math.Floor(u);
            v = v - (float)Math.Floor(v);

            float fx = u * Width - 0.5f;
            float fy = v * Height - 0.5f;
            int x0 = (int)Math.Floor(fx);
            int y0 = (int)Math.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;

            int ix0 = Mod(x0, Width);
            int iy0 = Mod(y0, Height);
            int ix1 = Mod(x0 + 1, Width);
            int iy1 = Mod(y0 + 1, Height);

            Float4 c00 = GetPixel(ix0, iy0);
            Float4 c10 = GetPixel(ix1, iy0);
            Float4 c01 = GetPixel(ix0, iy1);
            Float4 c11 = GetPixel(ix1, iy1);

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

        public Float4 SampleBilinearClamped(float u, float v)
        {
            if (u < 0f) u = 0f; else if (u > 1f) u = 1f;
            if (v < 0f) v = 0f; else if (v > 1f) v = 1f;

            float fx = u * Width - 0.5f;
            float fy = v * Height - 0.5f;
            int x0 = (int)Math.Floor(fx);
            int y0 = (int)Math.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;

            int ix0 = ClampInt(x0, 0, Width - 1);
            int iy0 = ClampInt(y0, 0, Height - 1);
            int ix1 = ClampInt(x0 + 1, 0, Width - 1);
            int iy1 = ClampInt(y0 + 1, 0, Height - 1);

            Float4 c00 = GetPixel(ix0, iy0);
            Float4 c10 = GetPixel(ix1, iy0);
            Float4 c01 = GetPixel(ix0, iy1);
            Float4 c11 = GetPixel(ix1, iy1);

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

        public RgbaImage ResizeBilinear(int newWidth, int newHeight)
        {
            if (newWidth == Width && newHeight == Height)
            {
                var copy = new float[Pixels.Length];
                Array.Copy(Pixels, copy, Pixels.Length);
                return new RgbaImage(Width, Height, copy);
            }

            var dst = new RgbaImage(newWidth, newHeight);
            for (int y = 0; y < newHeight; y++)
            {
                float v = (y + 0.5f) / newHeight;
                for (int x = 0; x < newWidth; x++)
                {
                    float u = (x + 0.5f) / newWidth;
                    dst.SetPixel(x, y, SampleBilinear(u, v));
                }
            }
            return dst;
        }

        public string ComputeContentHashHex()
        {
            // Hash on a canonical 64x64 quantized grid for fast deterministic caching.
            RgbaImage small = (Width <= 64 && Height <= 64) ? this : ResizeBilinear(64, 64);
            var bytes = new byte[8 + small.Width * small.Height * 4];
            bytes[0] = (byte)(Width & 0xFF);
            bytes[1] = (byte)((Width >> 8) & 0xFF);
            bytes[2] = (byte)(Height & 0xFF);
            bytes[3] = (byte)((Height >> 8) & 0xFF);
            bytes[4] = (byte)(small.Width & 0xFF);
            bytes[5] = (byte)(small.Height & 0xFF);
            int offset = 8;
            for (int i = 0; i < small.Pixels.Length; i++)
            {
                float v = small.Pixels[i];
                if (v < 0f) v = 0f;
                else if (v > 1f) v = 1f;
                bytes[offset + i] = (byte)Math.Round(v * 255f);
            }
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                var chars = new char[16];
                const string hex = "0123456789abcdef";
                for (int i = 0; i < 8; i++)
                {
                    chars[i * 2] = hex[hash[i] >> 4];
                    chars[i * 2 + 1] = hex[hash[i] & 0xF];
                }
                return new string(chars);
            }
        }

        private static int ClampInt(int v, int min, int max) => v < min ? min : (v > max ? max : v);

        private static int Mod(int a, int m)
        {
            int r = a % m;
            return r < 0 ? r + m : r;
        }
    }

    public static class VramEstimator
    {
        public static long EstimateTextureBytes(
            int width,
            int height,
            TextureMemoryFormat format = TextureMemoryFormat.BC7_1Bpp,
            bool mipMaps = true)
        {
            if (width <= 0 || height <= 0) return 0;
            double bytesPerPixel;
            switch (format)
            {
                case TextureMemoryFormat.BC1_0_5Bpp:
                    bytesPerPixel = 0.5;
                    break;
                case TextureMemoryFormat.RGBA32_4Bpp:
                    bytesPerPixel = 4.0;
                    break;
                case TextureMemoryFormat.ASTC6x6_0_44Bpp:
                    bytesPerPixel = 16.0 / 36.0;
                    break;
                case TextureMemoryFormat.BC7_1Bpp:
                default:
                    bytesPerPixel = 1.0;
                    break;
            }

            double baseBytes = (double)width * height * bytesPerPixel;
            if (mipMaps)
            {
                baseBytes *= 4.0 / 3.0;
            }
            return (long)Math.Ceiling(baseBytes);
        }

        public static long EstimateModeRuntimeTextureBytes(TexZeroMode mode, int width, int height, TextureMemoryFormat format = TextureMemoryFormat.BC7_1Bpp, bool mipMaps = true)
        {
            if (mode == TexZeroMode.KeepTexture)
                return EstimateTextureBytes(width, height, format, mipMaps);
            return 0L;
        }

        public static double BytesToMegabytes(long bytes) => bytes / (1024.0 * 1024.0);
        public static double BytesToKilobytes(long bytes) => bytes / 1024.0;
    }

    public sealed class AutoThresholds
    {
        public float SolidMaxAbsError = 0.018f;
        public float SolidMaxStdDev = 0.008f;
        public int PaletteMaxUniqueColors = 28;
        public float PaletteMinSharpEdgeFraction = 0.03f;
        public float SmoothMaxHighFreqEnergy = 0.032f;
        public float MlpMaxHighFreqEnergy = 0.095f;
        public float KeepMinHighFreqEnergy = 0.135f;
        public bool AllowPackedPaletteInAuto = true;
        public bool AllowVertexColorInAuto = true;
    }

    public sealed class TexZeroPresetSettings
    {
        public int GaussianCount;
        public int GaussianRefineSteps;
        public int MlpTrainingResolution;
        public int MlpEpochs;
        public int MlpMaxTimeMs;
        public int VertexMaxAddedTriangles;
        public float VertexColorErrorThreshold;
        public int PaletteResolution;
        public int PaletteColors;
        public int PaletteMaxConstantBytes;

        public static TexZeroPresetSettings ForPreset(TexZeroQualityPreset preset)
        {
            switch (preset)
            {
                case TexZeroQualityPreset.Light:
                    return new TexZeroPresetSettings
                    {
                        GaussianCount = 12,
                        GaussianRefineSteps = 20,
                        MlpTrainingResolution = 32,
                        MlpEpochs = 160,
                        MlpMaxTimeMs = 450,
                        VertexMaxAddedTriangles = 500,
                        VertexColorErrorThreshold = 0.08f,
                        PaletteResolution = 32,
                        PaletteColors = 16,
                        PaletteMaxConstantBytes = 16384
                    };
                case TexZeroQualityPreset.High:
                    return new TexZeroPresetSettings
                    {
                        GaussianCount = 32,
                        GaussianRefineSteps = 60,
                        MlpTrainingResolution = 48,
                        MlpEpochs = 420,
                        MlpMaxTimeMs = 2200,
                        VertexMaxAddedTriangles = 4000,
                        VertexColorErrorThreshold = 0.03f,
                        PaletteResolution = 64,
                        PaletteColors = 64,
                        PaletteMaxConstantBytes = 32768
                    };
                case TexZeroQualityPreset.Balanced:
                default:
                    return new TexZeroPresetSettings
                    {
                        GaussianCount = 20,
                        GaussianRefineSteps = 35,
                        MlpTrainingResolution = 40,
                        MlpEpochs = 280,
                        MlpMaxTimeMs = 1100,
                        VertexMaxAddedTriangles = 1500,
                        VertexColorErrorThreshold = 0.05f,
                        PaletteResolution = 64,
                        PaletteColors = 32,
                        PaletteMaxConstantBytes = 24576
                    };
            }
        }
    }
}
