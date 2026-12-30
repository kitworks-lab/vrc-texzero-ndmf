using System;
using System.Collections.Generic;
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
        PackedPaletteShader = 6,
        BlockBC1Shader = 7,
        VqBc1Shader = 8,
        BlockDctShader = 9,
        AdaptiveVqBc1_1024 = 10,
        AdaptiveDct_1024 = 11,
        YCoCgResidual1024 = 12,
        EdgeSplitSmoothFixed = 13,
        EdgeSplitSmoothBaked = 14,
        TiledGaussian2DBaked = 15,
        DiffusionCurvesFixed = 16,
        DiffusionCurvesBaked = 17,
        Tex2DCrispEdge = 18,
        AutoHybridZeroTex = 19,
        HybridFaceTex2D_ZeroRest = 20,
        AutoHybridDataTex = 21,
        YCoCgResidualDataTex = 22,
        AdaptiveVqBc1DataTex = 23,
        HybridFaceTex2D_DataTexRest = 24
    }

    /// <summary>
    /// Phase 14/17: Per-material DataTexture byte budget (zero pre-bake, fixed shared shaders,
    /// linear uncompressed RGBA32 Texture2D with width=256 and exact tight row height).
    /// </summary>
    public enum TexZeroDataTexBudget
    {
        /// <summary>~60 KB/mat (~0.28 MB / -99.3% VRAM): bit-exact 0-Diff parity with Baked 60KB.</summary>
        Budget60KB = 0,
        /// <summary>~128 KB/mat (~0.59 MB / -98.5% VRAM): unlocked 60KB ceiling (96px Base, larger dicts/L2, higher-res secondaries).</summary>
        Budget128KB = 1,
        /// <summary>~256 KB/mat (~0.97 MB / -97.6% VRAM): unlocked high-fidelity mode (128px Base, up to 100% L2 1024px or selective L3 2048px, 256px secondaries).</summary>
        Budget256KB = 2,
        /// <summary>~512 KB/mat (~2.0 MB / -95.0% VRAM): ultra-high-fidelity native 2048px (L3) mode (160px Base, D=1024x8D4 / S=256 G=256, 256px direct BC5 normals).</summary>
        Budget512KB = 3
    }

    /// <summary>
    /// Phase 17: Maximum native source resolution encoded by AdaptiveVqBc1 / YCoCgResidual in DataTexture mode.
    /// Max1024 preserves exact Phase 14–16 L0..L2 (1024px) behavior; Max2048 unlocks native L3 (2048px, 64x64/tile)
    /// whenever the source texture exceeds 1024px.
    /// </summary>
    public enum TexZeroMaxSourceResolution
    {
        Max1024 = 1024,
        Max2048 = 2048
    }

    /// <summary>
    /// Phase 22: User-facing quick presets for the compact ComboBox-first Inspector UI.
    /// </summary>
    public enum TexZeroQuickPreset
    {
        RecommendedHighQuality = 0,
        BalancedUltraLight = 1,
        ExtremeZeroTexBaked = 2,
        Tex2DCrispEdge512 = 3,
        Custom = 4
    }

    /// <summary>
    /// Phase 18: Encoding execution backend selection.
    /// Auto uses Unity HLSL ComputeShader GPU encoding when available and transparently falls back to deterministic single-threaded CPU.
    /// </summary>
    public enum TexZeroEncodingBackend
    {
        Auto = 0,
        GpuCompute = 1,
        CpuDeterministic = 2
    }

    /// <summary>
    /// Phase 18: Per-build or per-material encoding stage timing breakdown (ms) and resolved backend metadata.
    /// </summary>
    public sealed class TexZeroEncodeBreakdown
    {
        public string BackendName = "CPU Single-Threaded";
        public bool UsedGpuCompute;
        public double TextureReadMs;
        public double UvRepackMs;
        public double AvqEncodeMs;
        public double YCoCgEncodeMs;
        public double SecondaryBc5Bc1Ms;
        public double PackMs;
        public double TotalEncodeMs;

        public void AddFrom(TexZeroEncodeBreakdown other)
        {
            if (other == null) return;
            TextureReadMs += other.TextureReadMs;
            UvRepackMs += other.UvRepackMs;
            AvqEncodeMs += other.AvqEncodeMs;
            YCoCgEncodeMs += other.YCoCgEncodeMs;
            SecondaryBc5Bc1Ms += other.SecondaryBc5Bc1Ms;
            PackMs += other.PackMs;
            TotalEncodeMs += other.TotalEncodeMs;
        }

        public string BuildCompactSummary()
        {
            return $"Read {TextureReadMs:F0}ms | UV {UvRepackMs:F0}ms | AVQ {AvqEncodeMs:F0}ms | YCoCg {YCoCgEncodeMs:F0}ms | Sec {SecondaryBc5Bc1Ms:F0}ms | Pack {PackMs:F0}ms";
        }
    }

    public sealed class TexZeroDataTexBudgetProfile
    {
        public TexZeroDataTexBudget Budget;
        public int TotalBudgetBytes;
        public int TotalBudgetUint4s;
        public int ResidualBaseResolution;
        public int ResidualShapeDictSize;
        public int ResidualGainDictSize;
        public int AdaptiveVqDictSize;
        public int SecondaryMaskResolution;
        public int SecondaryEmissionResolution;
        public int SecondaryNormalBc5Resolution;
        public int ReservedSecNormalU4;
        public int ReservedSecColorU4;
        public int ReservedSecMaskU4;
        public int MinMainBudgetU4;

        public static TexZeroDataTexBudgetProfile Resolve(TexZeroDataTexBudget budget, TexZeroPresetSettings preset)
        {
            preset = preset ?? TexZeroPresetSettings.ForPreset(TexZeroQualityPreset.Balanced);
            switch (budget)
            {
                case TexZeroDataTexBudget.Budget128KB:
                    return new TexZeroDataTexBudgetProfile
                    {
                        Budget = budget,
                        TotalBudgetBytes = 131072,
                        TotalBudgetUint4s = 8192,
                        ResidualBaseResolution = 96,
                        ResidualShapeDictSize = 256,
                        ResidualGainDictSize = 256,
                        AdaptiveVqDictSize = 512,
                        SecondaryMaskResolution = 160,
                        SecondaryEmissionResolution = 192,
                        SecondaryNormalBc5Resolution = 192,
                        ReservedSecNormalU4 = 1024,
                        ReservedSecColorU4 = 1152,
                        ReservedSecMaskU4 = 800,
                        MinMainBudgetU4 = 4608
                    };
                case TexZeroDataTexBudget.Budget256KB:
                    return new TexZeroDataTexBudgetProfile
                    {
                        Budget = budget,
                        TotalBudgetBytes = 262144,
                        TotalBudgetUint4s = 16384,
                        ResidualBaseResolution = 128,
                        ResidualShapeDictSize = 256,
                        ResidualGainDictSize = 256,
                        AdaptiveVqDictSize = 1024,
                        SecondaryMaskResolution = 256,
                        SecondaryEmissionResolution = 256,
                        SecondaryNormalBc5Resolution = 256,
                        ReservedSecNormalU4 = 2048,
                        ReservedSecColorU4 = 2048,
                        ReservedSecMaskU4 = 2048,
                        MinMainBudgetU4 = 9216
                    };
                case TexZeroDataTexBudget.Budget512KB:
                    return new TexZeroDataTexBudgetProfile
                    {
                        Budget = budget,
                        TotalBudgetBytes = 524288,
                        TotalBudgetUint4s = 32768,
                        ResidualBaseResolution = 160,
                        ResidualShapeDictSize = 256,
                        ResidualGainDictSize = 256,
                        AdaptiveVqDictSize = 1024,
                        SecondaryMaskResolution = 256,
                        SecondaryEmissionResolution = 256,
                        SecondaryNormalBc5Resolution = 256,
                        ReservedSecNormalU4 = 3072,
                        ReservedSecColorU4 = 2048,
                        ReservedSecMaskU4 = 2048,
                        MinMainBudgetU4 = 24576
                    };
                case TexZeroDataTexBudget.Budget60KB:
                default:
                {
                    int hardMaxU4 = Math.Min(BlockBC1Encoder.HardMaxUint4s, preset.ShaderMaxConstantBytes / 16);
                    return new TexZeroDataTexBudgetProfile
                    {
                        Budget = TexZeroDataTexBudget.Budget60KB,
                        TotalBudgetBytes = hardMaxU4 * 16,
                        TotalBudgetUint4s = hardMaxU4,
                        ResidualBaseResolution = preset.ResidualBaseResolution,
                        ResidualShapeDictSize = preset.ResidualShapeDictSize,
                        ResidualGainDictSize = preset.ResidualGainDictSize,
                        AdaptiveVqDictSize = preset.AdaptiveVqDictSize,
                        SecondaryMaskResolution = preset.SecondaryMaskResolution,
                        SecondaryEmissionResolution = preset.SecondaryEmissionResolution,
                        SecondaryNormalBc5Resolution = preset.SecondaryNormalBc5Resolution,
                        ReservedSecNormalU4 = 512,
                        ReservedSecColorU4 = 512,
                        ReservedSecMaskU4 = 288,
                        MinMainBudgetU4 = 2048
                    };
                }
            }
        }
    }

    /// <summary>
    /// Phase 11 CrispColorBoundary algorithm version (selectable in Inspector).
    /// </summary>
    public enum TexZeroCrispBoundaryVersion
    {
        V1_AxisDiag = 0,
        V2_DualDiagLineart = 1
    }

    /// <summary>
    /// Phase 11 target resolution for zero-bake standalone Tex2DCrispEdge mode.
    /// </summary>
    public enum TexZeroTex2DTargetResolution
    {
        KeepOriginal = 0,
        Max512 = 1,
        Max256 = 2,
        Max1024 = 3
    }

    /// <summary>
    /// Phase 13: Safety policy when building for VRChat Quest / Android or iOS mobile targets,
    /// where PC-only SM 5.0 lilCustomShader (static const uint4) is unsupported.
    /// </summary>
    public enum TexZeroMobileBuildPolicy
    {
        /// <summary>Safe default: skip PC-only ZeroTex shader conversion on mobile; keep mobile shaders 100% intact.</summary>
        SkipOnMobile = 0,
        /// <summary>Keep all original shaders untouched while non-destructively downscaling Texture2D assets to save Quest VRAM.</summary>
        DownscaleTexturesOnlyOnMobile = 1
    }

    public enum TexZeroMobileTextureMaxSize
    {
        Max256 = 256,
        Max512 = 512,
        Max1024 = 1024
    }

    public enum TexZeroTargetPlatformKind
    {
        DesktopPC = 0,
        MobileAndroidQuest = 1,
        MobileIos = 2
    }

    public enum TexZeroMobileExecutionAction
    {
        RunNormalPcPipeline = 0,
        SkipConversion = 1,
        DownscaleTexturesOnly = 2
    }

    public enum TexZeroUvRepackChannelMode
    {
        AutoOverwriteUv0WhenNoTextures = 0,
        AlwaysUseUv3 = 1
    }

    public enum TexZeroBlockFilter
    {
        Point1Sample = 0,
        Bilinear4Sample = 1,
        Rgss4x = 2,
        EdgeAdaptiveAA = 3
    }

    public enum TexZeroDctPreset
    {
        Dct256_2bpp = 0,
        Dct512_1bpp = 1
    }

    /// <summary>
    /// Phase 9 post-decode GPU super-resolution modes (0.00 MB VRAM).
    /// </summary>
    public enum TexZeroSuperResMode
    {
        Off = 0,
        RcasOnly = 1,
        Anime4kEdgeAndRcas = 2,
        TinySrCnn = 3
    }

    /// <summary>
    /// Phase 9 analytical procedural micro-detail modes (0 B VRAM, automatic fwidth moire fadeout).
    /// </summary>
    public enum TexZeroProceduralDetailMode
    {
        Off = 0,
        AutoByMaterial = 1,
        HairStrands = 2,
        FabricWeave = 3,
        FineGrain = 4
    }

    /// <summary>
    /// Phase 10 GPU performance / approximation tier (switchable between full quality and fast approximations).
    /// </summary>
    public enum TexZeroGpuPerfTier
    {
        QualityFull = 0,
        BalancedFast5 = 1,
        UltraFastQuad = 2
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
        ExtremeZeroTex = 1,
        Custom = 2,
        HighCompression = 3
    }

    public enum TexZeroSecondaryMaskPolicy
    {
        KeepTexture = 0,
        FoldConstantOnly = 1,
        ReduceToScalar = 2,
        BakeToShader = 3
    }

    public enum TexZeroEmissionPolicy
    {
        KeepTexture = 0,
        FoldConstantOnly = 1,
        ReduceToScalar = 2,
        BakeToShader = 3,
        Strip = 4
    }

    public enum TexZeroNormalPolicy
    {
        KeepTexture = 0,
        StripToFlat = 1,
        BakeToPackedNormal = 2
    }

    public enum TextureMemoryFormat
    {
        BC7_1Bpp = 0,
        BC1_0_5Bpp = 1,
        RGBA32_4Bpp = 2,
        ASTC6x6_0_44Bpp = 3,
        RGFloat_8Bpp = 4,
        RGBAFloat_16Bpp = 5
    }

    public static class TexZeroShaderModeId
    {
        public const int KeepTexture = 0;
        public const int SolidColor = 1;
        public const int Parametric2DGS = 2;
        public const int TinyNeuralMLP = 3;
        public const int VertexColorBake = 4;
        public const int EdgeSplitSmoothFixed = 5;
        public const int DiffusionCurvesFixed = 6;
        public const int Tex2DCrispEdge = 7;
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
    /// Normalized [0,1]x[0,1] Active-UV bounding rectangle used to eliminate unused UV atlas margins
    /// and boost effective texel density in runtime block shaders.
    /// </summary>
    public readonly struct UvCropRect
    {
        public readonly float UMin;
        public readonly float VMin;
        public readonly float UMax;
        public readonly float VMax;

        public UvCropRect(float uMin, float vMin, float uMax, float vMax)
        {
            UMin = uMin;
            VMin = vMin;
            UMax = uMax;
            VMax = vMax;
        }

        public static UvCropRect Full => new UvCropRect(0f, 0f, 1f, 1f);

        public float Width => Math.Max(1e-4f, UMax - UMin);
        public float Height => Math.Max(1e-4f, VMax - VMin);
        public float AreaFraction => Width * Height;
        public bool IsCropped => UMin > 0.001f || VMin > 0.001f || UMax < 0.999f || VMax < 0.999f;

        /// <summary>
        /// Shader remap parameters: (uMin, vMin, 1/width, 1/height).
        /// </summary>
        public Float4 ToShaderRemapVector()
        {
            return new Float4(UMin, VMin, 1f / Width, 1f / Height);
        }

        public Float2 RemapUv(float u, float v)
        {
            if (!IsCropped)
            {
                return new Float2(u - (float)Math.Floor(u), v - (float)Math.Floor(v));
            }
            float wu = u - (float)Math.Floor(u);
            float wv = v - (float)Math.Floor(v);
            float ru = (wu - UMin) / Width;
            float rv = (wv - VMin) / Height;
            if (ru < 0f) ru = 0f; else if (ru > 1f) ru = 1f;
            if (rv < 0f) rv = 0f; else if (rv > 1f) rv = 1f;
            return new Float2(ru, rv);
        }

        public string ToHashTag()
        {
            if (!IsCropped) return "full";
            int a = (int)Math.Round(UMin * 1000f);
            int b = (int)Math.Round(VMin * 1000f);
            int c = (int)Math.Round(UMax * 1000f);
            int d = (int)Math.Round(VMax * 1000f);
            return $"{a}_{b}_{c}_{d}";
        }

        /// <summary>
        /// Computes a safe Active-UV crop rect from submesh UVs.
        /// Automatically disables cropping if UVs wrap/tile outside [0,1] or if savings are negligible (&gt; 85% area).
        /// </summary>
        public static UvCropRect ComputeFromUvs(IReadOnlyList<Float2> uvs, int targetResolution = 256, float maxAreaFraction = 0.85f)
        {
            if (uvs == null || uvs.Count == 0) return Full;

            float minU = float.MaxValue, maxU = float.MinValue;
            float minV = float.MaxValue, maxV = float.MinValue;

            for (int i = 0; i < uvs.Count; i++)
            {
                float u = uvs[i].X;
                float v = uvs[i].Y;
                if (float.IsNaN(u) || float.IsNaN(v) || float.IsInfinity(u) || float.IsInfinity(v))
                    return Full;
                // Wrapping / UDIM UVs cannot be safely cropped
                if (u < -0.02f || u > 1.02f || v < -0.02f || v > 1.02f)
                    return Full;
                if (u < minU) minU = u;
                if (u > maxU) maxU = u;
                if (v < minV) minV = v;
                if (v > maxV) maxV = v;
            }

            if (minU >= maxU || minV >= maxV) return Full;

            float pad = Math.Max(0.008f, 2f / Math.Max(32, targetResolution));
            minU = Math.Max(0f, minU - pad);
            minV = Math.Max(0f, minV - pad);
            maxU = Math.Min(1f, maxU + pad);
            maxV = Math.Min(1f, maxV + pad);

            if (maxU - minU < 0.05f || maxV - minV < 0.05f) return Full;
            var rect = new UvCropRect(minU, minV, maxU, maxV);
            return rect.AreaFraction <= maxAreaFraction ? rect : Full;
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
            float[] srcPix = Pixels;
            float[] dstPix = dst.Pixels;
            int srcW = Width;
            int srcH = Height;

            // Exact 2x downsample fast path (identical to bilinear at (x+0.5)/(W/2) -> 2x+0.5!)
            if (srcW == newWidth * 2 && srcH == newHeight * 2)
            {
                int srcStride = srcW * 4;
                for (int y = 0; y < newHeight; y++)
                {
                    int r0 = (y * 2) * srcStride;
                    int r1 = r0 + srcStride;
                    int dRow = y * newWidth * 4;
                    for (int x = 0; x < newWidth; x++)
                    {
                        int x0 = x * 8;
                        int x1 = x0 + 4;
                        int o00 = r0 + x0, o10 = r0 + x1, o01 = r1 + x0, o11 = r1 + x1;
                        int d = dRow + x * 4;
                        dstPix[d]     = (srcPix[o00]     + srcPix[o10]     + srcPix[o01]     + srcPix[o11])     * 0.25f;
                        dstPix[d + 1] = (srcPix[o00 + 1] + srcPix[o10 + 1] + srcPix[o01 + 1] + srcPix[o11 + 1]) * 0.25f;
                        dstPix[d + 2] = (srcPix[o00 + 2] + srcPix[o10 + 2] + srcPix[o01 + 2] + srcPix[o11 + 2]) * 0.25f;
                        dstPix[d + 3] = (srcPix[o00 + 3] + srcPix[o10 + 3] + srcPix[o01 + 3] + srcPix[o11 + 3]) * 0.25f;
                    }
                }
                return dst;
            }

            // General fast bilinear resize with precomputed X offsets & weights (zero per-pixel Floor/Mod/Float4!)
            var ix0Arr = new int[newWidth];
            var ix1Arr = new int[newWidth];
            var txArr = new float[newWidth];
            float invNewW = 1f / newWidth;
            for (int x = 0; x < newWidth; x++)
            {
                float u = (x + 0.5f) * invNewW;
                float fx = u * srcW - 0.5f;
                int x0 = (int)Math.Floor(fx);
                txArr[x] = fx - x0;
                ix0Arr[x] = Mod(x0, srcW) * 4;
                ix1Arr[x] = Mod(x0 + 1, srcW) * 4;
            }

            float invNewH = 1f / newHeight;
            int rowStride = srcW * 4;
            for (int y = 0; y < newHeight; y++)
            {
                float v = (y + 0.5f) * invNewH;
                float fy = v * srcH - 0.5f;
                int y0 = (int)Math.Floor(fy);
                float ty = fy - y0;
                float ity = 1f - ty;
                int row0 = Mod(y0, srcH) * rowStride;
                int row1 = Mod(y0 + 1, srcH) * rowStride;
                int dRow = y * newWidth * 4;

                for (int x = 0; x < newWidth; x++)
                {
                    float tx = txArr[x];
                    float itx = 1f - tx;
                    float w00 = itx * ity;
                    float w10 = tx * ity;
                    float w01 = itx * ty;
                    float w11 = tx * ty;
                    int x0Off = ix0Arr[x];
                    int x1Off = ix1Arr[x];
                    int o00 = row0 + x0Off, o10 = row0 + x1Off;
                    int o01 = row1 + x0Off, o11 = row1 + x1Off;
                    int d = dRow + x * 4;
                    dstPix[d]     = srcPix[o00]     * w00 + srcPix[o10]     * w10 + srcPix[o01]     * w01 + srcPix[o11]     * w11;
                    dstPix[d + 1] = srcPix[o00 + 1] * w00 + srcPix[o10 + 1] * w10 + srcPix[o01 + 1] * w01 + srcPix[o11 + 1] * w11;
                    dstPix[d + 2] = srcPix[o00 + 2] * w00 + srcPix[o10 + 2] * w10 + srcPix[o01 + 2] * w01 + srcPix[o11 + 2] * w11;
                    dstPix[d + 3] = srcPix[o00 + 3] * w00 + srcPix[o10 + 3] * w10 + srcPix[o01 + 3] * w01 + srcPix[o11 + 3] * w11;
                }
            }
            return dst;
        }

        public RgbaImage CropAndResizeBilinear(UvCropRect crop, int newWidth, int newHeight)
        {
            if (!crop.IsCropped) return ResizeBilinear(newWidth, newHeight);
            var dst = new RgbaImage(newWidth, newHeight);
            float[] srcPix = Pixels;
            float[] dstPix = dst.Pixels;
            int srcW = Width;
            int srcH = Height;
            float uMin = crop.UMin, vMin = crop.VMin;
            float cw = crop.Width, ch = crop.Height;

            var ix0Arr = new int[newWidth];
            var ix1Arr = new int[newWidth];
            var txArr = new float[newWidth];
            float invNewW = 1f / newWidth;
            for (int x = 0; x < newWidth; x++)
            {
                float u = uMin + ((x + 0.5f) * invNewW) * cw;
                if (u < 0f) u = 0f; else if (u > 1f) u = 1f;
                float fx = u * srcW - 0.5f;
                int x0 = (int)Math.Floor(fx);
                txArr[x] = fx - x0;
                ix0Arr[x] = ClampInt(x0, 0, srcW - 1) * 4;
                ix1Arr[x] = ClampInt(x0 + 1, 0, srcW - 1) * 4;
            }

            float invNewH = 1f / newHeight;
            int rowStride = srcW * 4;
            for (int y = 0; y < newHeight; y++)
            {
                float v = vMin + ((y + 0.5f) * invNewH) * ch;
                if (v < 0f) v = 0f; else if (v > 1f) v = 1f;
                float fy = v * srcH - 0.5f;
                int y0 = (int)Math.Floor(fy);
                float ty = fy - y0;
                float ity = 1f - ty;
                int row0 = ClampInt(y0, 0, srcH - 1) * rowStride;
                int row1 = ClampInt(y0 + 1, 0, srcH - 1) * rowStride;
                int dRow = y * newWidth * 4;

                for (int x = 0; x < newWidth; x++)
                {
                    float tx = txArr[x];
                    float itx = 1f - tx;
                    float w00 = itx * ity;
                    float w10 = tx * ity;
                    float w01 = itx * ty;
                    float w11 = tx * ty;
                    int x0Off = ix0Arr[x];
                    int x1Off = ix1Arr[x];
                    int o00 = row0 + x0Off, o10 = row0 + x1Off;
                    int o01 = row1 + x0Off, o11 = row1 + x1Off;
                    int d = dRow + x * 4;
                    dstPix[d]     = srcPix[o00]     * w00 + srcPix[o10]     * w10 + srcPix[o01]     * w01 + srcPix[o11]     * w11;
                    dstPix[d + 1] = srcPix[o00 + 1] * w00 + srcPix[o10 + 1] * w10 + srcPix[o01 + 1] * w01 + srcPix[o11 + 1] * w11;
                    dstPix[d + 2] = srcPix[o00 + 2] * w00 + srcPix[o10 + 2] * w10 + srcPix[o01 + 2] * w01 + srcPix[o11 + 2] * w11;
                    dstPix[d + 3] = srcPix[o00 + 3] * w00 + srcPix[o10 + 3] * w10 + srcPix[o01 + 3] * w01 + srcPix[o11 + 3] * w11;
                }
            }
            return dst;
        }

        /// <summary>
        /// Exact deterministic area-box downsampling within a UV crop rect (hardware mipmap equivalent).
        /// Prevents high-frequency aliasing when generating compact far-distance LOD mip bases.
        /// </summary>
        public RgbaImage CropAndResizeAreaBox(UvCropRect crop, int newWidth, int newHeight)
        {
            if (newWidth <= 0 || newHeight <= 0)
                throw new ArgumentOutOfRangeException(nameof(newWidth));

            if (newWidth >= Width || newHeight >= Height)
                return CropAndResizeBilinear(crop, newWidth, newHeight);

            var dst = new RgbaImage(newWidth, newHeight);
            float[] srcPix = Pixels;
            float[] dstPix = dst.Pixels;
            int srcW = Width;
            int srcH = Height;
            int rowStride = srcW * 4;

            float uMin = crop.IsCropped ? crop.UMin : 0f;
            float vMin = crop.IsCropped ? crop.VMin : 0f;
            float cw = crop.IsCropped ? crop.Width : 1f;
            float ch = crop.IsCropped ? crop.Height : 1f;
            float invNewW = 1f / newWidth;
            float invNewH = 1f / newHeight;

            for (int y = 0; y < newHeight; y++)
            {
                float v0 = vMin + (y * invNewH) * ch;
                float v1 = vMin + ((y + 1) * invNewH) * ch;
                int sy0 = ClampInt((int)Math.Floor(v0 * srcH), 0, srcH - 1);
                int sy1 = ClampInt((int)Math.Ceiling(v1 * srcH), sy0 + 1, srcH);
                int dRow = y * newWidth * 4;

                for (int x = 0; x < newWidth; x++)
                {
                    float u0 = uMin + (x * invNewW) * cw;
                    float u1 = uMin + ((x + 1) * invNewW) * cw;
                    int sx0 = ClampInt((int)Math.Floor(u0 * srcW), 0, srcW - 1);
                    int sx1 = ClampInt((int)Math.Ceiling(u1 * srcW), sx0 + 1, srcW);

                    float sr = 0f, sg = 0f, sb = 0f, sa = 0f;
                    int count = 0;
                    for (int sy = sy0; sy < sy1; sy++)
                    {
                        int rOff = sy * rowStride;
                        for (int sx = sx0; sx < sx1; sx++)
                        {
                            int o = rOff + sx * 4;
                            sr += srcPix[o];
                            sg += srcPix[o + 1];
                            sb += srcPix[o + 2];
                            sa += srcPix[o + 3];
                            count++;
                        }
                    }

                    float inv = count > 0 ? (1f / count) : 1f;
                    int d = dRow + x * 4;
                    dstPix[d] = sr * inv;
                    dstPix[d + 1] = sg * inv;
                    dstPix[d + 2] = sb * inv;
                    dstPix[d + 3] = sa * inv;
                }
            }
            return dst;
        }

        public string ComputeContentHashHex()
        {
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
            return ComputeShortSha256Hex(bytes);
        }

        public static string ComputeShortSha256Hex(byte[] bytes)
        {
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
                case TextureMemoryFormat.RGFloat_8Bpp:
                    bytesPerPixel = 8.0;
                    break;
                case TextureMemoryFormat.RGBAFloat_16Bpp:
                    bytesPerPixel = 16.0;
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
            if (mode == TexZeroMode.KeepTexture || mode == TexZeroMode.Tex2DCrispEdge)
                return EstimateTextureBytes(width, height, format, mipMaps);
            if (mode == TexZeroMode.AutoHybridDataTex ||
                mode == TexZeroMode.YCoCgResidualDataTex ||
                mode == TexZeroMode.AdaptiveVqBc1DataTex)
                return 61440L;
            return 0L;
        }

        public static bool IsDataTextureMode(TexZeroMode mode)
        {
            return mode == TexZeroMode.AutoHybridDataTex ||
                   mode == TexZeroMode.YCoCgResidualDataTex ||
                   mode == TexZeroMode.AdaptiveVqBc1DataTex ||
                   mode == TexZeroMode.HybridFaceTex2D_DataTexRest;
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
        public bool AllowBlockShadersInAuto = true;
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

        // High-Fidelity SM5.0 Block Shaders (empirically verified 0 err/0 warn up to 60 KB = 3840 uint4)
        public int BlockBc1Resolution;
        public int VqBc1Resolution;
        public int VqBc1DictSize;
        public int ShaderMaxConstantBytes;
        public int SecondaryMaskResolution;
        public int SecondaryEmissionResolution;
        public int SecondaryNormalResolution;

        // Phase 4/5/6: BlockDCT, Adaptive 1024x1024, YCoCgResidual1024 & BC5 Normal settings
        public TexZeroDctPreset DefaultDctPreset;
        public int AdaptiveVqDictSize;
        public int UvRepackResolution;
        public int UvRepackPadding;
        public int ResidualBaseResolution;
        public int ResidualShapeDictSize;
        public int ResidualGainDictSize;
        public int SecondaryNormalBc5Resolution;

        // Phase 8: Continuous & Vector (EdgeSplitSmooth, TiledGaussian2D, DiffusionCurves) settings
        public int EdgeSplitBaseResolution;
        public int EdgeSplitMaxSegmentsPerTile;
        public int TiledGaussianBaseResolution;
        public int TiledGaussianMaxCount;
        public int TiledGaussianMaxPerTile;
        public int DiffusionGuideResolution;
        public int DiffusionMaxCurvesPerTile;
        public int DiffusionFixedMaxCurves;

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
                        PaletteMaxConstantBytes = 16384,
                        BlockBc1Resolution = 128,
                        VqBc1Resolution = 256,
                        VqBc1DictSize = 512,
                        ShaderMaxConstantBytes = 40960,
                        SecondaryMaskResolution = 64,
                        SecondaryEmissionResolution = 64,
                        SecondaryNormalResolution = 48,
                        DefaultDctPreset = TexZeroDctPreset.Dct256_2bpp,
                        AdaptiveVqDictSize = 512,
                        UvRepackResolution = 1024,
                        UvRepackPadding = 6,
                        ResidualBaseResolution = 64,
                        ResidualShapeDictSize = 128,
                        ResidualGainDictSize = 128,
                        SecondaryNormalBc5Resolution = 128,
                        EdgeSplitBaseResolution = 64,
                        EdgeSplitMaxSegmentsPerTile = 4,
                        TiledGaussianBaseResolution = 48,
                        TiledGaussianMaxCount = 1800,
                        TiledGaussianMaxPerTile = 10,
                        DiffusionGuideResolution = 32,
                        DiffusionMaxCurvesPerTile = 6,
                        DiffusionFixedMaxCurves = 20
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
                        PaletteMaxConstantBytes = 32768,
                        BlockBc1Resolution = 256,
                        VqBc1Resolution = 512,
                        VqBc1DictSize = 2048,
                        ShaderMaxConstantBytes = 61440,
                        SecondaryMaskResolution = 128,
                        SecondaryEmissionResolution = 128,
                        SecondaryNormalResolution = 96,
                        DefaultDctPreset = TexZeroDctPreset.Dct512_1bpp,
                        AdaptiveVqDictSize = 1024,
                        UvRepackResolution = 1024,
                        UvRepackPadding = 6,
                        ResidualBaseResolution = 96,
                        ResidualShapeDictSize = 128,
                        ResidualGainDictSize = 128,
                        SecondaryNormalBc5Resolution = 192,
                        EdgeSplitBaseResolution = 80,
                        EdgeSplitMaxSegmentsPerTile = 6,
                        TiledGaussianBaseResolution = 64,
                        TiledGaussianMaxCount = 4200,
                        TiledGaussianMaxPerTile = 16,
                        DiffusionGuideResolution = 48,
                        DiffusionMaxCurvesPerTile = 8,
                        DiffusionFixedMaxCurves = 30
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
                        PaletteMaxConstantBytes = 24576,
                        BlockBc1Resolution = 256,
                        VqBc1Resolution = 512,
                        VqBc1DictSize = 1024,
                        ShaderMaxConstantBytes = 61440,
                        SecondaryMaskResolution = 96,
                        SecondaryEmissionResolution = 128,
                        SecondaryNormalResolution = 64,
                        DefaultDctPreset = TexZeroDctPreset.Dct256_2bpp,
                        AdaptiveVqDictSize = 1024,
                        UvRepackResolution = 1024,
                        UvRepackPadding = 6,
                        ResidualBaseResolution = 80,
                        ResidualShapeDictSize = 128,
                        ResidualGainDictSize = 128,
                        SecondaryNormalBc5Resolution = 160,
                        EdgeSplitBaseResolution = 80,
                        EdgeSplitMaxSegmentsPerTile = 6,
                        TiledGaussianBaseResolution = 64,
                        TiledGaussianMaxCount = 3000,
                        TiledGaussianMaxPerTile = 16,
                        DiffusionGuideResolution = 48,
                        DiffusionMaxCurvesPerTile = 8,
                        DiffusionFixedMaxCurves = 24
                    };
            }
        }
    }
}
