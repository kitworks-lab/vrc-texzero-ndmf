using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace KitWorks.TexZero.Core
{
    public enum BakedMainEncodingKind
    {
        KeepTexture = 0,
        PackedPalette = 1,
        BlockBC1 = 2,
        VqBc1 = 3,
        BlockDct = 4,
        AdaptiveVqBc1_1024 = 5,
        AdaptiveDct_1024 = 6,
        YCoCgResidual1024 = 7,
        EdgeSplitSmoothBaked = 8,
        TiledGaussian2DBaked = 9,
        DiffusionCurvesBaked = 10
    }

    [Flags]
    public enum BakedLilFeatureMask : ulong
    {
        None = 0UL,
        Shadow = 1UL << 0,
        Shadow3rd = 1UL << 1,
        RimShade = 1UL << 2,
        Backlight = 1UL << 3,
        Reflection = 1UL << 4,
        MatCap = 1UL << 5,
        RimLight = 1UL << 6,
        Emission1st = 1UL << 7,
        Normal1st = 1UL << 8,
        AlphaMask = 1UL << 9,
        MainToneCorrection = 1UL << 10,
        MainGradationMap = 1UL << 11,
        AnimateMainUv = 1UL << 12,
        OutlineToneCorrection = 1UL << 13,
        OutlineTex = 1UL << 14,
        OutlineWidthMask = 1UL << 15,
        ShadowStrengthMask = 1UL << 16,
        ShadowBorderMask = 1UL << 17,
        ShadowBlurMask = 1UL << 18,
        ShadowColorTex = 1UL << 19,
        RimColorTex = 1UL << 20,
        BacklightColorTex = 1UL << 21,
        MatCapTex = 1UL << 22,
        MatCapBlendMask = 1UL << 23,
        EmissionMap = 1UL << 24,
        EmissionBlendMask = 1UL << 25,
        SmoothnessTex = 1UL << 26,
        MetallicGlossMap = 1UL << 27,
        ReflectionColorTex = 1UL << 28,
        BumpMap = 1UL << 29,
        Main2nd = 1UL << 30,
        Main3rd = 1UL << 31,
        AnimateEmissionUv = 1UL << 32,
        AnimateEmissionMaskUv = 1UL << 33,
        AnimateOutlineUv = 1UL << 34,
        Normal2nd = 1UL << 35,
        Bump2ndMap = 1UL << 36,
        Bump2ndScaleMask = 1UL << 37,
        MatCap2nd = 1UL << 38,
        MatCap2ndTex = 1UL << 39,
        MatCap2ndBlendMask = 1UL << 40,
        Emission2nd = 1UL << 41,
        Emission2ndMap = 1UL << 42,
        Emission2ndBlendMask = 1UL << 43,
        Glitter = 1UL << 44,
        GlitterColorTex = 1UL << 45,
        GlitterShapeTex = 1UL << 46,
        Dissolve = 1UL << 47,
        DissolveMask = 1UL << 48,
        DissolveNoiseMask = 1UL << 49,
        LayerDissolve = 1UL << 50,
        AudioLink = 1UL << 51,
        AudioLinkMask = 1UL << 52,
        AudioLinkLocal = 1UL << 53,
        AudioLinkVertex = 1UL << 54,
        All = 0x007FFFFFFFFFFFFFUL
    }

    public sealed class BakedShaderPayload
    {
        public string CompositeKey;
        public LilToonRenderVariant Variant;
        public BakedMainEncodingKind MainKind;
        public bool BilinearFilter = false;
        public TexZeroBlockFilter BlockFilter = TexZeroBlockFilter.Rgss4x;
        public bool UseRepackedUv = false;
        public bool RepackedUvOnUv0 = false;
        public bool OutlineUsesMain = false;
        public bool FastForwardAdd = true;
        public bool StripUnusedVariants = true;
        public bool StripLowPriorityAddVariants = true;
        public bool EnableAntiMosaic = true;
        public float AntiMosaicStrength = 0.85f;
        public bool DisableBlockShare = false; // Diagnostics/testing only: verifies 0.00 dB parity
        public bool DisableTileHeaderCache = false; // Phase 10 #1 diagnostics/testing: verifies 0.0000 diff parity & GPU ablation
        public bool UseSplitConstantArrays = true; // Phase 12: split per-table static const uint4 arrays (0.0000 diff, 3-11x faster FXC!)
        public bool LegacyPhase11FxcBaseline = false; // Diagnostics/benchmarking only: reproduces Phase 11 160-variant unified-blob FXC build

        // Phase 10/11: GPU Perf Tier (#2 BalancedFast5 / #3 UltraFastQuad), #4 Parabolic Wave, #6 CrispColorBoundary (v1/v2)
        public TexZeroGpuPerfTier GpuPerfTier = TexZeroGpuPerfTier.QualityFull;
        public bool ProceduralDetailFastApprox = true;
        public bool EnableCrispColorBoundary = false;
        public TexZeroCrispBoundaryVersion CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V1_AxisDiag;
        public float CrispEdgeStrength = 0.85f;
        public float CrispEdgeThreshold = 0.12f;

        // Phase 9: High-Resolution Expression (+0.00 MB VRAM)
        public TexZeroSuperResMode SuperResMode = TexZeroSuperResMode.Off;
        public float SuperResStrength = 0.65f;
        public float MicroNormalStrength = 0.0f;
        public TexZeroProceduralDetailMode ProceduralDetailMode = TexZeroProceduralDetailMode.Off;
        public float ProceduralDetailStrength = 0.45f;
        public Float4 MicroDetailParams = new Float4(0f, 1f, 96f, 0.7f);
        public TinySrCnnResult TinySrCnn;

        public BakedLilFeatureMask ActiveFeatures = BakedLilFeatureMask.All;
        public UvCropRect MainUvCrop = UvCropRect.Full;

        // Main payloads (at most one non-null according to MainKind)
        public BlockBC1Result MainBlockBc1;
        public VqBc1Result MainVqBc1;
        public PackedPaletteResult MainPackedPalette;
        public BlockDctResult MainBlockDct;
        public AdaptiveVqBc1Result MainAdaptiveVqBc1;
        public BlockBC1Result AvqFarMipBc1;
        public AdaptiveDctResult MainAdaptiveDct;
        public YCoCgResidualResult MainYCoCgResidual;
        public EdgeSplitSmoothBakedResult MainEdgeSplitSmooth;
        public TiledGaussian2DBakedResult MainTiledGaussian2D;
        public DiffusionCurvesBakedResult MainDiffusionCurves;

        // Optional baked secondary payloads (all packed into the SAME single static const uint4 _TZ_Blob[])
        public PackedMask4BitResult AlphaMask;
        public PackedNormal2ChResult BumpMap;
        public PackedNormalBc5Result BumpMapBc5;
        public BlockBC1Result EmissionMap;
        public PackedMask4BitResult EmissionBlendMask;
        public PackedMask4BitResult ShadowStrengthMask;
        public BlockBC1Result ShadowColorTex;
        public PackedMask4BitResult OutlineWidthMask;
        public PackedMask4BitResult RimColorMask;
        public BlockBC1Result RimColorTex;
        public PackedMask4BitResult MatCapBlendMask;
        public PackedMask4BitResult BacklightColorMask;
        public BlockBC1Result BacklightColorTex;
    }

    public sealed class GeneratedBlobShaderInfo
    {
        public string ShaderName;
        public string ShaderSource;
        public int TotalUint4s;
        public int TotalBytes;
        public List<string> BakedSlots = new List<string>();
    }

    /// <summary>
    /// Generates SM 5.0 lilCustomShader .shader sources with a single unified static const uint4 _TZ_Blob[]
    /// (strictly <= 3840 uint4 = 60 KB, empirically verified 0 err / 0 warn on Unity 2022.3.22f1 FXC).
    /// Supports BlockBC1 (128/256px), VQ-BC1 (256/512px), PackedPalette, Active-UV Crop,
    /// AND baked secondary slots (_AlphaMask, _BumpMap, _EmissionMap, _ShadowStrengthMask, _OutlineWidthMask, etc.).
    /// </summary>
    public static class TexZeroBakedShaderGenerator
    {
        public const int HardMaxUint4s = BlockBC1Encoder.HardMaxUint4s; // 3840 uint4 = 60 KB

        public static string BuildShaderName(string compositeHash, LilToonRenderVariant variant)
        {
            return "Hidden/TexZero/Baked_" + compositeHash + "_" + variant;
        }

        public static GeneratedBlobShaderInfo Generate(BakedShaderPayload payload)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));

            var blobWords = new List<uint>(8192);
            var secBlobWords = new List<uint>(1024);
            var mainAlphaWords = new List<uint>(512);
            var splitMainArrays = new List<(string arrName, string countMacro, uint[] words)>();
            var defines = new StringBuilder(1024);
            var bakedSlots = new List<string>();
            bool useSplit = payload.UseSplitConstantArrays && !payload.LegacyPhase11FxcBaseline;
            if (useSplit)
            {
                defines.AppendLine("        #define TZ_SPLIT_ARRAYS 1");
            }

            // Helper: align list to 4-uint (uint4) boundary and append uint[] returning start word & uint4 offset
            Func<List<uint>, uint[], (int wordOff, int u4Off)> appendAlignedTo = (target, words) =>
            {
                while ((target.Count & 3) != 0) target.Add(0u);
                int wOff = target.Count;
                int u4Off = wOff >> 2;
                if (words != null) target.AddRange(words);
                while ((target.Count & 3) != 0) target.Add(0u);
                return (wOff, u4Off);
            };
            Func<uint[], (int wordOff, int u4Off)> appendAligned = words => appendAlignedTo(blobWords, words);
            Func<uint[], (int wordOff, int u4Off)> appendSecAligned = words => appendAlignedTo(useSplit ? secBlobWords : blobWords, words);
            Action<string, string, uint[]> addSplitArray = (arrName, countMacro, words) =>
            {
                uint[] safe = PadToUint4Array(words);
                splitMainArrays.Add((arrName, countMacro, safe));
            };
            Action<uint[], int, int> attachMainSmoothAlpha = (alphaWords, aW, aH) =>
            {
                defines.AppendLine("        #define TZ_MAIN_HAS_SMOOTH_ALPHA");
                if (useSplit)
                {
                    var (aWordOff, _) = appendAlignedTo(mainAlphaWords, alphaWords);
                    defines.AppendLine("        #define TZ_MAIN_ALPHA_WORD_OFF " + aWordOff + "u");
                }
                else
                {
                    var (aWordOff, _) = appendAligned(alphaWords);
                    defines.AppendLine("        #define TZ_MAIN_ALPHA_WORD_OFF " + aWordOff + "u");
                }
                defines.AppendLine("        #define TZ_MAIN_ALPHA_W " + aW + "u");
                defines.AppendLine("        #define TZ_MAIN_ALPHA_H " + aH + "u");
            };

            // Compile-time filter, anti-mosaic, Phase 9 high-res expression, repacked UV, outline, and pass optimization defines (zero FXC X4121 warnings)
            defines.AppendLine("        #define TZ_BLOCK_FILTER " + (int)payload.BlockFilter);
            defines.AppendLine("        #define TZ_ANTI_MOSAIC " + (payload.EnableAntiMosaic ? "1" : "0"));
            defines.AppendLine("        #define TZ_OUTLINE_USES_MAIN " + (payload.OutlineUsesMain ? "1" : "0"));

            bool srCnnActive = payload.SuperResMode == TexZeroSuperResMode.TinySrCnn
                            && payload.TinySrCnn != null
                            && !payload.TinySrCnn.FallbackTriggered
                            && payload.TinySrCnn.RecommendedGain > 1e-4f;
            int effSuperResMode = (payload.SuperResMode == TexZeroSuperResMode.TinySrCnn && !srCnnActive)
                ? 0
                : (int)payload.SuperResMode;
            bool effMicroNormal = payload.MicroNormalStrength > 0.001f;
            int effProcDetail = (payload.ProceduralDetailMode == TexZeroProceduralDetailMode.Off ||
                                 payload.ProceduralDetailMode == TexZeroProceduralDetailMode.AutoByMaterial)
                ? 0
                : (int)payload.ProceduralDetailMode;

            defines.AppendLine("        #define TZ_SUPERRES_MODE " + effSuperResMode);
            defines.AppendLine("        #define TZ_MICRO_NORMAL_ENABLED " + (effMicroNormal ? "1" : "0"));
            defines.AppendLine("        #define TZ_PROC_DETAIL_MODE " + effProcDetail);
            defines.AppendLine("        #define TZ_PROC_DETAIL_APPROX " + (payload.ProceduralDetailFastApprox ? "1" : "0"));
            defines.AppendLine("        #define TZ_GPU_PERF_TIER " + (int)payload.GpuPerfTier);
            bool effCrispBoundary = payload.EnableCrispColorBoundary && payload.CrispEdgeStrength > 0.001f;
            defines.AppendLine("        #define TZ_CRISP_BOUNDARY_ENABLED " + (effCrispBoundary ? "1" : "0"));
            defines.AppendLine("        #define TZ_CRISP_BOUNDARY_VERSION " + (int)payload.CrispBoundaryVersion);
            if (effCrispBoundary)
            {
                bakedSlots.Add(payload.CrispBoundaryVersion == TexZeroCrispBoundaryVersion.V2_DualDiagLineart
                    ? "CrispBoundary(v2)"
                    : "CrispBoundary(v1)");
            }
            if (srCnnActive)
            {
                if (payload.TinySrCnn.IsFast5)
                {
                    defines.AppendLine("        #define TZ_HAS_SR_CNN_FAST5 1");
                    bakedSlots.Add("TinySrCnnFast5(96B,+" + payload.TinySrCnn.ValPsnrGainDb.ToString("F2", CultureInfo.InvariantCulture) + "dB)");
                }
                else
                {
                    defines.AppendLine("        #define TZ_HAS_SR_CNN 1");
                    bakedSlots.Add("TinySrCnn(496B,+" + payload.TinySrCnn.ValPsnrGainDb.ToString("F2", CultureInfo.InvariantCulture) + "dB)");
                }
            }
            else if (effSuperResMode == (int)TexZeroSuperResMode.RcasOnly)
            {
                bakedSlots.Add("RCAS");
            }
            else if (effSuperResMode == (int)TexZeroSuperResMode.Anime4kEdgeAndRcas)
            {
                bakedSlots.Add("Anime4K+RCAS");
            }
            if (effMicroNormal)
            {
                bakedSlots.Add("MicroNormal");
            }
            if (effProcDetail > 0)
            {
                bakedSlots.Add("ProcDetail(" + payload.ProceduralDetailMode + ")");
            }
            if (payload.FastForwardAdd)
            {
                defines.AppendLine("        #define TZ_FAST_FORWARD_ADD 1");
            }
            if (payload.DisableBlockShare)
            {
                defines.AppendLine("        #define TZ_DISABLE_BLOCK_SHARE 1");
            }
            if (payload.DisableTileHeaderCache)
            {
                defines.AppendLine("        #define TZ_DISABLE_TILE_HDR_CACHE 1");
            }
            if (payload.BlockFilter == TexZeroBlockFilter.Point1Sample)
            {
                defines.AppendLine("        #define TZ_STATIC_1SAMPLE");
            }
            if (payload.UseRepackedUv)
            {
                defines.AppendLine("        #define TZ_USE_REPACKED_UV");
                if (payload.RepackedUvOnUv0)
                    defines.AppendLine("        #define TZ_REPACKED_ON_UV0");
            }

            // 1. Pack MainTex payload
            bool mainShadowNeedsRgbBlob = false;
            if (payload.MainKind == BakedMainEncodingKind.BlockBC1 && payload.MainBlockBc1 != null)
            {
                BlockBC1Result bc1 = payload.MainBlockBc1;
                var (_, u4Off) = appendAligned(bc1.BlockWords);
                defines.AppendLine("        #define TZ_MAIN_MODE_BC1");
                defines.AppendLine("        #define TZ_MAIN_BC1_U4_OFF " + u4Off + "u");
                defines.AppendLine("        #define TZ_MAIN_WIDTH " + bc1.Width);
                defines.AppendLine("        #define TZ_MAIN_HEIGHT " + bc1.Height);
                defines.AppendLine("        #define TZ_MAIN_BLOCKS_X " + bc1.BlocksX);
                if (bc1.HasSmoothAlpha && bc1.AlphaWords != null)
                {
                    attachMainSmoothAlpha(bc1.AlphaWords, bc1.AlphaWidth, bc1.AlphaHeight);
                }
                else if (HasBc1PunchthroughAlpha(bc1.BlockWords))
                {
                    mainShadowNeedsRgbBlob = true;
                }
                if (!payload.UseRepackedUv && bc1.UvCrop.IsCropped) AppendUvCropDefine(defines, bc1.UvCrop);
                bakedSlots.Add("_MainTex(BlockBC1 " + bc1.Width + "px " + payload.BlockFilter + (payload.UseRepackedUv ? " +UvRepack" : "") + ")");
            }
            else if (payload.MainKind == BakedMainEncodingKind.VqBc1 && payload.MainVqBc1 != null)
            {
                VqBc1Result vq = payload.MainVqBc1;
                int dictU4 = 0;
                int idxWordOff = 0;
                if (useSplit)
                {
                    addSplitArray("_TZ_VqDict", "TZ_VQ_DICT_U4S", vq.DictBlockWords);
                    (idxWordOff, _) = appendAligned(vq.PackedIndexWords);
                }
                else
                {
                    (_, dictU4) = appendAligned(vq.DictBlockWords);
                    (idxWordOff, _) = appendAligned(vq.PackedIndexWords);
                }
                defines.AppendLine("        #define TZ_MAIN_MODE_VQBC1");
                defines.AppendLine("        #define TZ_MAIN_DICT_U4_OFF " + dictU4 + "u");
                defines.AppendLine("        #define TZ_MAIN_IDX_WORD_OFF " + idxWordOff + "u");
                defines.AppendLine("        #define TZ_MAIN_WIDTH " + vq.Width);
                defines.AppendLine("        #define TZ_MAIN_HEIGHT " + vq.Height);
                defines.AppendLine("        #define TZ_MAIN_BLOCKS_X " + vq.BlocksX);
                defines.AppendLine("        #define TZ_MAIN_DICT_SIZE " + vq.DictSize);
                defines.AppendLine("        #define TZ_MAIN_BPI " + vq.BitsPerIndex);
                defines.AppendLine("        #define TZ_MAIN_IDX_MASK " + ((1u << vq.BitsPerIndex) - 1u) + "u");
                if (vq.HasSmoothAlpha && vq.AlphaWords != null)
                {
                    attachMainSmoothAlpha(vq.AlphaWords, vq.AlphaWidth, vq.AlphaHeight);
                }
                else if (HasBc1PunchthroughAlpha(vq.DictBlockWords))
                {
                    mainShadowNeedsRgbBlob = true;
                }
                if (!payload.UseRepackedUv && vq.UvCrop.IsCropped) AppendUvCropDefine(defines, vq.UvCrop);
                bakedSlots.Add("_MainTex(VQ-BC1 " + vq.Width + "px D=" + vq.DictSize + " " + payload.BlockFilter + (payload.UseRepackedUv ? " +UvRepack" : "") + ")");
            }
            else if (payload.MainKind == BakedMainEncodingKind.PackedPalette && payload.MainPackedPalette != null)
            {
                PackedPaletteResult pal = payload.MainPackedPalette;
                var (palWordOff, _) = appendAligned(pal.PaletteRgba8);
                var (pixWordOff, _) = appendAligned(pal.PackedPixels);
                defines.AppendLine("        #define TZ_MAIN_MODE_PALETTE");
                defines.AppendLine("        #define TZ_MAIN_PAL_WORD_OFF " + palWordOff + "u");
                defines.AppendLine("        #define TZ_MAIN_PIX_WORD_OFF " + pixWordOff + "u");
                defines.AppendLine("        #define TZ_MAIN_WIDTH " + pal.GridWidth);
                defines.AppendLine("        #define TZ_MAIN_HEIGHT " + pal.GridHeight);
                defines.AppendLine("        #define TZ_MAIN_PAL_COUNT " + pal.PaletteSize);
                defines.AppendLine("        #define TZ_MAIN_BPP " + pal.BitsPerPixel);
                defines.AppendLine("        #define TZ_MAIN_PPU " + pal.PixelsPerUint);
                defines.AppendLine("        #define TZ_MAIN_PAL_MASK " + ((1u << pal.BitsPerPixel) - 1u) + "u");
                if (payload.MainUvCrop.IsCropped) AppendUvCropDefine(defines, payload.MainUvCrop);
                mainShadowNeedsRgbBlob = true;
                bakedSlots.Add("_MainTex(PackedPal " + pal.GridWidth + "px)");
            }
            else if (payload.MainKind == BakedMainEncodingKind.BlockDct && payload.MainBlockDct != null)
            {
                BlockDctResult dct = payload.MainBlockDct;
                var (_, dctU4Off) = appendAligned(dct.BlockWords);
                defines.AppendLine(dct.WordsPerBlock == 4
                    ? "        #define TZ_MAIN_MODE_DCT128"
                    : "        #define TZ_MAIN_MODE_DCT64");
                defines.AppendLine("        #define TZ_MAIN_DCT_U4_OFF " + dctU4Off + "u");
                defines.AppendLine("        #define TZ_MAIN_WIDTH " + dct.Width);
                defines.AppendLine("        #define TZ_MAIN_HEIGHT " + dct.Height);
                defines.AppendLine("        #define TZ_MAIN_BLOCKS_X " + dct.BlocksX);
                defines.AppendLine("        #define TZ_MAIN_BLOCKS_Y " + dct.BlocksY);
                if (dct.HasVaryingAlpha && dct.AlphaWords != null)
                {
                    attachMainSmoothAlpha(dct.AlphaWords, dct.AlphaWidth, dct.AlphaHeight);
                }
                if (!payload.UseRepackedUv && dct.UvCrop.IsCropped) AppendUvCropDefine(defines, dct.UvCrop);
                bakedSlots.Add("_MainTex(BlockDCT " + dct.Width + "px " + (dct.WordsPerBlock == 4 ? "2bpp" : "1bpp") + " " + payload.BlockFilter + (payload.UseRepackedUv ? " +UvRepack" : "") + ")");
            }
            else if (payload.MainKind == BakedMainEncodingKind.AdaptiveVqBc1_1024 && payload.MainAdaptiveVqBc1 != null)
            {
                AdaptiveVqBc1Result avq = payload.MainAdaptiveVqBc1;
                int hdrWordOff = 0, dictU4 = 0, idxWordOff = 0;
                if (useSplit)
                {
                    addSplitArray("_TZ_AvqHdr", "TZ_AVQ_HDR_U4S", avq.TileHeaderWords);
                    addSplitArray("_TZ_AvqDict", "TZ_AVQ_DICT_U4S", avq.DictBlockWords);
                    (idxWordOff, _) = appendAligned(avq.PackedIndexWords);
                }
                else
                {
                    (hdrWordOff, _) = appendAligned(avq.TileHeaderWords);
                    (_, dictU4) = appendAligned(avq.DictBlockWords);
                    (idxWordOff, _) = appendAligned(avq.PackedIndexWords);
                }

                defines.AppendLine("        #define TZ_MAIN_MODE_ADAPTIVE_VQBC1");
                defines.AppendLine("        #define TZ_MAIN_TILE_HDR_WORD_OFF " + hdrWordOff + "u");
                defines.AppendLine("        #define TZ_MAIN_DICT_U4_OFF " + dictU4 + "u");
                defines.AppendLine("        #define TZ_MAIN_IDX_WORD_OFF " + idxWordOff + "u");
                defines.AppendLine("        #define TZ_MAIN_WIDTH " + avq.Width);
                defines.AppendLine("        #define TZ_MAIN_HEIGHT " + avq.Height);
                defines.AppendLine("        #define TZ_MAIN_DICT_SIZE " + avq.DictSize);
                defines.AppendLine("        #define TZ_MAIN_BPI " + avq.BitsPerIndex);
                defines.AppendLine("        #define TZ_MAIN_IDX_MASK " + ((1u << avq.BitsPerIndex) - 1u) + "u");
                if (avq.UseD4Symmetry)
                {
                    int dBits = avq.DictIndexBits > 0 ? avq.DictIndexBits : Math.Max(1, avq.BitsPerIndex - 3);
                    defines.AppendLine("        #define TZ_MAIN_D4_SYM 1");
                    defines.AppendLine("        #define TZ_MAIN_DICT_BITS " + dBits + "u");
                    defines.AppendLine("        #define TZ_MAIN_DICT_MASK " + ((1u << dBits) - 1u) + "u");
                }
                if (avq.HasSmoothAlpha && avq.AlphaWords != null)
                {
                    attachMainSmoothAlpha(avq.AlphaWords, avq.AlphaWidth, avq.AlphaHeight);
                }
                else if (HasBc1PunchthroughAlpha(avq.DictBlockWords) || HasAvqSolidAlphaLessThanOpaque(avq.TileHeaderWords))
                {
                    mainShadowNeedsRgbBlob = true;
                }
                if (!payload.UseRepackedUv && avq.UvCrop.IsCropped) AppendUvCropDefine(defines, avq.UvCrop);
                bakedSlots.Add("_MainTex(AdaptiveVQ-1024 D=" + avq.DictSize + (avq.UseD4Symmetry ? "x8D4" : "") + " L2=" + avq.Level2TileCount + "/1024 " + payload.BlockFilter + (payload.UseRepackedUv ? (payload.RepackedUvOnUv0 ? " +Uv0Repack" : " +Uv3Repack") : "") + ")");
            }
            else if (payload.MainKind == BakedMainEncodingKind.YCoCgResidual1024 && payload.MainYCoCgResidual != null)
            {
                YCoCgResidualResult res = payload.MainYCoCgResidual;
                int baseWordOff = 0, hdrWordOff = 0, shapeU4Off = 0, gainWordOff = 0, blkWordOff = 0;
                if (useSplit)
                {
                    addSplitArray("_TZ_ResBase", "TZ_RES_BASE_U4S", res.BaseRgbWords);
                    addSplitArray("_TZ_ResHdr", "TZ_RES_HDR_U4S", res.TileHeaderWords);
                    addSplitArray("_TZ_ResShape", "TZ_RES_SHAPE_U4S", res.ShapeDictWords);
                    addSplitArray("_TZ_ResGain", "TZ_RES_GAIN_U4S", res.GainDictWords);
                    (blkWordOff, _) = appendAligned(res.PackedBlockWords);
                }
                else
                {
                    (baseWordOff, _) = appendAligned(res.BaseRgbWords);
                    (hdrWordOff, _) = appendAligned(res.TileHeaderWords);
                    (_, shapeU4Off) = appendAligned(res.ShapeDictWords);
                    (gainWordOff, _) = appendAligned(res.GainDictWords);
                    (blkWordOff, _) = appendAligned(res.PackedBlockWords);
                }

                defines.AppendLine("        #define TZ_MAIN_MODE_YCOCG_RESIDUAL");
                defines.AppendLine("        #define TZ_RES_BASE_WORD_OFF " + baseWordOff + "u");
                defines.AppendLine("        #define TZ_RES_BASE_W " + res.BaseWidth);
                defines.AppendLine("        #define TZ_RES_BASE_H " + res.BaseHeight);
                defines.AppendLine("        #define TZ_RES_HDR_WORD_OFF " + hdrWordOff + "u");
                defines.AppendLine("        #define TZ_RES_SHAPE_U4_OFF " + shapeU4Off + "u");
                defines.AppendLine("        #define TZ_RES_SHAPE_COUNT " + res.ShapeDictSize);
                defines.AppendLine("        #define TZ_RES_SHAPE_BITS " + res.ShapeBits + "u");
                defines.AppendLine("        #define TZ_RES_SHAPE_MASK " + ((1u << res.ShapeBits) - 1u) + "u");
                defines.AppendLine("        #define TZ_RES_GAIN_WORD_OFF " + gainWordOff + "u");
                defines.AppendLine("        #define TZ_RES_GAIN_COUNT " + res.GainDictSize);
                defines.AppendLine("        #define TZ_RES_GAIN_BITS " + res.GainBits + "u");
                defines.AppendLine("        #define TZ_RES_GAIN_MASK " + ((1u << res.GainBits) - 1u) + "u");
                defines.AppendLine("        #define TZ_RES_BLK_WORD_OFF " + blkWordOff + "u");
                defines.AppendLine("        #define TZ_RES_BPB " + res.BitsPerBlock + "u");
                defines.AppendLine("        #define TZ_RES_CODE_MASK " + ((1u << res.BitsPerBlock) - 1u) + "u");
                if (res.HasVaryingAlpha && res.AlphaWords != null)
                {
                    attachMainSmoothAlpha(res.AlphaWords, res.AlphaWidth, res.AlphaHeight);
                }
                if (!payload.UseRepackedUv && res.UvCrop.IsCropped) AppendUvCropDefine(defines, res.UvCrop);
                bakedSlots.Add("_MainTex(YCoCgResidual-1024 Base=" + res.BaseWidth + "px S=" + res.ShapeDictSize + "x8D4 G=" + res.GainDictSize + " L2=" + res.Level2TileCount + "/1024 " + payload.BlockFilter + (payload.UseRepackedUv ? (payload.RepackedUvOnUv0 ? " +Uv0Repack" : " +Uv3Repack") : "") + ")");
            }
            else if (payload.MainKind == BakedMainEncodingKind.AdaptiveDct_1024 && payload.MainAdaptiveDct != null)
            {
                AdaptiveDctResult adct = payload.MainAdaptiveDct;
                int hdrWordOff = 0, dctU4Off = 0;
                if (useSplit)
                {
                    addSplitArray("_TZ_AdctHdr", "TZ_ADCT_HDR_U4S", adct.TileHeaderWords);
                    (_, dctU4Off) = appendAligned(adct.BlockWords);
                }
                else
                {
                    (hdrWordOff, _) = appendAligned(adct.TileHeaderWords);
                    (_, dctU4Off) = appendAligned(adct.BlockWords);
                }

                defines.AppendLine("        #define TZ_MAIN_MODE_ADAPTIVE_DCT");
                defines.AppendLine("        #define TZ_MAIN_TILE_HDR_WORD_OFF " + hdrWordOff + "u");
                defines.AppendLine("        #define TZ_MAIN_DCT_U4_OFF " + dctU4Off + "u");
                defines.AppendLine("        #define TZ_MAIN_WIDTH " + adct.Width);
                defines.AppendLine("        #define TZ_MAIN_HEIGHT " + adct.Height);
                if (adct.HasVaryingAlpha && adct.AlphaWords != null)
                {
                    attachMainSmoothAlpha(adct.AlphaWords, adct.AlphaWidth, adct.AlphaHeight);
                }
                if (!payload.UseRepackedUv && adct.UvCrop.IsCropped) AppendUvCropDefine(defines, adct.UvCrop);
                bakedSlots.Add("_MainTex(AdaptiveDCT-1024 L3=" + adct.Level3TileCount + "/1024 " + payload.BlockFilter + (payload.UseRepackedUv ? " +UvRepack" : "") + ")");
            }
            else if (payload.MainKind == BakedMainEncodingKind.EdgeSplitSmoothBaked && payload.MainEdgeSplitSmooth != null)
            {
                EdgeSplitSmoothBakedResult es = payload.MainEdgeSplitSmooth;
                int baseWordOff = 0, hdrWordOff = 0, segU4Off = 0;
                if (useSplit)
                {
                    addSplitArray("_TZ_P8Base", "TZ_P8_BASE_U4S", es.BaseRgbWords);
                    addSplitArray("_TZ_P8Hdr", "TZ_P8_HDR_U4S", es.TileHeaderWords);
                    (_, segU4Off) = appendAligned(es.SegmentWords);
                }
                else
                {
                    (baseWordOff, _) = appendAligned(es.BaseRgbWords);
                    (hdrWordOff, _) = appendAligned(es.TileHeaderWords);
                    (_, segU4Off) = appendAligned(es.SegmentWords);
                }

                defines.AppendLine("        #define TZ_MAIN_MODE_EDGE_SPLIT_SMOOTH");
                defines.AppendLine("        #define TZ_P8_BASE_WORD_OFF " + baseWordOff + "u");
                defines.AppendLine("        #define TZ_P8_BASE_W " + es.BaseWidth);
                defines.AppendLine("        #define TZ_P8_BASE_H " + es.BaseHeight);
                defines.AppendLine("        #define TZ_ES_HDR_WORD_OFF " + hdrWordOff + "u");
                defines.AppendLine("        #define TZ_ES_SEG_U4_OFF " + segU4Off + "u");
                if (es.TotalSegmentEntries > 0) defines.AppendLine("        #define TZ_ES_HAS_DATA 1");
                defines.AppendLine(string.Format(CultureInfo.InvariantCulture, "        #define TZ_ES_BAND_RADIUS {0:F4}", es.BandRadiusTile));
                if (es.HasVaryingAlpha && es.AlphaWords != null)
                {
                    attachMainSmoothAlpha(es.AlphaWords, es.AlphaWidth, es.AlphaHeight);
                }
                if (!payload.UseRepackedUv && es.UvCrop.IsCropped) AppendUvCropDefine(defines, es.UvCrop);
                bakedSlots.Add("_MainTex(EdgeSplitSmooth Base=" + es.BaseWidth + "px Segs=" + es.TotalSegmentEntries + (payload.UseRepackedUv ? (payload.RepackedUvOnUv0 ? " +Uv0Repack" : " +Uv3Repack") : "") + ")");
            }
            else if (payload.MainKind == BakedMainEncodingKind.TiledGaussian2DBaked && payload.MainTiledGaussian2D != null)
            {
                TiledGaussian2DBakedResult tgs = payload.MainTiledGaussian2D;
                int baseWordOff = 0, hdrWordOff = 0, gaussU4Off = 0;
                if (useSplit)
                {
                    addSplitArray("_TZ_P8Base", "TZ_P8_BASE_U4S", tgs.BaseRgbWords);
                    addSplitArray("_TZ_P8Hdr", "TZ_P8_HDR_U4S", tgs.TileHeaderWords);
                    (_, gaussU4Off) = appendAligned(tgs.GaussianWords);
                }
                else
                {
                    (baseWordOff, _) = appendAligned(tgs.BaseRgbWords);
                    (hdrWordOff, _) = appendAligned(tgs.TileHeaderWords);
                    (_, gaussU4Off) = appendAligned(tgs.GaussianWords);
                }

                defines.AppendLine("        #define TZ_MAIN_MODE_TILED_2DGS");
                defines.AppendLine("        #define TZ_P8_BASE_WORD_OFF " + baseWordOff + "u");
                defines.AppendLine("        #define TZ_P8_BASE_W " + tgs.BaseWidth);
                defines.AppendLine("        #define TZ_P8_BASE_H " + tgs.BaseHeight);
                defines.AppendLine("        #define TZ_TGS_HDR_WORD_OFF " + hdrWordOff + "u");
                defines.AppendLine("        #define TZ_TGS_DATA_U4_OFF " + gaussU4Off + "u");
                if (tgs.TotalGaussians > 0) defines.AppendLine("        #define TZ_TGS_HAS_DATA 1");
                if (tgs.HasVaryingAlpha && tgs.AlphaWords != null)
                {
                    attachMainSmoothAlpha(tgs.AlphaWords, tgs.AlphaWidth, tgs.AlphaHeight);
                }
                if (!payload.UseRepackedUv && tgs.UvCrop.IsCropped) AppendUvCropDefine(defines, tgs.UvCrop);
                bakedSlots.Add("_MainTex(Tiled2DGS Base=" + tgs.BaseWidth + "px N=" + tgs.TotalGaussians + (payload.UseRepackedUv ? (payload.RepackedUvOnUv0 ? " +Uv0Repack" : " +Uv3Repack") : "") + ")");
            }
            else if (payload.MainKind == BakedMainEncodingKind.DiffusionCurvesBaked && payload.MainDiffusionCurves != null)
            {
                DiffusionCurvesBakedResult dc = payload.MainDiffusionCurves;
                int baseWordOff = 0, hdrWordOff = 0, curveU4Off = 0;
                if (useSplit)
                {
                    addSplitArray("_TZ_P8Base", "TZ_P8_BASE_U4S", dc.GuideRgbWords);
                    addSplitArray("_TZ_P8Hdr", "TZ_P8_HDR_U4S", dc.TileHeaderWords);
                    (_, curveU4Off) = appendAligned(dc.CurveWords);
                }
                else
                {
                    (baseWordOff, _) = appendAligned(dc.GuideRgbWords);
                    (hdrWordOff, _) = appendAligned(dc.TileHeaderWords);
                    (_, curveU4Off) = appendAligned(dc.CurveWords);
                }

                defines.AppendLine("        #define TZ_MAIN_MODE_DIFFUSION_CURVES");
                defines.AppendLine("        #define TZ_P8_BASE_WORD_OFF " + baseWordOff + "u");
                defines.AppendLine("        #define TZ_P8_BASE_W " + dc.GuideWidth);
                defines.AppendLine("        #define TZ_P8_BASE_H " + dc.GuideHeight);
                defines.AppendLine("        #define TZ_DC_HDR_WORD_OFF " + hdrWordOff + "u");
                defines.AppendLine("        #define TZ_DC_CURVE_U4_OFF " + curveU4Off + "u");
                if (dc.TotalCurveEntries > 0) defines.AppendLine("        #define TZ_DC_HAS_DATA 1");
                if (dc.HasVaryingAlpha && dc.AlphaWords != null)
                {
                    attachMainSmoothAlpha(dc.AlphaWords, dc.AlphaWidth, dc.AlphaHeight);
                }
                if (!payload.UseRepackedUv && dc.UvCrop.IsCropped) AppendUvCropDefine(defines, dc.UvCrop);
                bakedSlots.Add("_MainTex(DiffusionCurves Guide=" + dc.GuideWidth + "px Curves=" + dc.TotalCurveEntries + (payload.UseRepackedUv ? (payload.RepackedUvOnUv0 ? " +Uv0Repack" : " +Uv3Repack") : "") + ")");
            }

            if (useSplit && payload.MainKind != BakedMainEncodingKind.KeepTexture && !mainShadowNeedsRgbBlob)
            {
                defines.AppendLine("        #define TZ_SHADOW_ALPHA_ONLY 1");
            }

            // 2. Pack Secondary Slots (into dedicated compact _TZ_SecBlob when split arrays enabled!)
            if (payload.AlphaMask != null)
            {
                var (wOff, _) = appendSecAligned(payload.AlphaMask.PackedWords);
                defines.AppendLine("        #define TZ_HAS_SEC_ALPHAMASK");
                defines.AppendLine("        #define TZ_SEC_ALPHAMASK_WORD_OFF " + wOff + "u");
                defines.AppendLine("        #define TZ_SEC_ALPHAMASK_W " + payload.AlphaMask.Width + "u");
                defines.AppendLine("        #define TZ_SEC_ALPHAMASK_H " + payload.AlphaMask.Height + "u");
                bakedSlots.Add("_AlphaMask(" + payload.AlphaMask.Width + "px)");
            }

            if (payload.BumpMapBc5 != null)
            {
                PackedNormalBc5Result bc5 = payload.BumpMapBc5;
                var (blkWordOff, _) = appendSecAligned(bc5.BlockWords);
                defines.AppendLine("        #define TZ_HAS_SEC_BUMPMAP_BC5");
                defines.AppendLine("        #define TZ_SEC_BUMP_BC5_WORD_OFF " + blkWordOff + "u");
                defines.AppendLine("        #define TZ_SEC_BUMP_W " + bc5.Width);
                defines.AppendLine("        #define TZ_SEC_BUMP_H " + bc5.Height);
                defines.AppendLine("        #define TZ_SEC_BUMP_BX " + bc5.BlocksX);
                if (bc5.IsVq && bc5.PackedIndexWords != null)
                {
                    var (idxWordOff, _) = appendSecAligned(bc5.PackedIndexWords);
                    defines.AppendLine("        #define TZ_SEC_BUMP_BC5_IS_VQ 1");
                    defines.AppendLine("        #define TZ_SEC_BUMP_BC5_IDX_WORD_OFF " + idxWordOff + "u");
                    defines.AppendLine("        #define TZ_SEC_BUMP_BC5_DICT_SIZE " + bc5.DictSize);
                    defines.AppendLine("        #define TZ_SEC_BUMP_BC5_BPI " + bc5.BitsPerIndex + "u");
                    defines.AppendLine("        #define TZ_SEC_BUMP_BC5_IDX_MASK " + ((1u << bc5.BitsPerIndex) - 1u) + "u");
                }
                bakedSlots.Add("_BumpMap(" + bc5.Width + "px " + (bc5.IsVq ? ("VQ-BC5 D=" + bc5.DictSize) : "BC5") + ")");
            }
            else if (payload.BumpMap != null)
            {
                var (wOff, _) = appendSecAligned(payload.BumpMap.PackedWords);
                int tpu = payload.BumpMap.BitsPerChannel >= 8 ? 2 : 4;
                defines.AppendLine("        #define TZ_HAS_SEC_BUMPMAP");
                defines.AppendLine("        #define TZ_SEC_BUMP_WORD_OFF " + wOff + "u");
                defines.AppendLine("        #define TZ_SEC_BUMP_W " + payload.BumpMap.Width);
                defines.AppendLine("        #define TZ_SEC_BUMP_H " + payload.BumpMap.Height);
                defines.AppendLine("        #define TZ_SEC_BUMP_BPC " + payload.BumpMap.BitsPerChannel);
                defines.AppendLine("        #define TZ_SEC_BUMP_TPU " + tpu);
                bakedSlots.Add("_BumpMap(" + payload.BumpMap.Width + "px " + payload.BumpMap.BitsPerChannel + "bpc)");
            }

            if (payload.EmissionMap != null)
            {
                var (_, u4Off) = appendSecAligned(payload.EmissionMap.BlockWords);
                defines.AppendLine("        #define TZ_HAS_SEC_EMISSION");
                defines.AppendLine("        #define TZ_SEC_EMI_U4_OFF " + u4Off + "u");
                defines.AppendLine("        #define TZ_SEC_EMI_W " + payload.EmissionMap.Width + "u");
                defines.AppendLine("        #define TZ_SEC_EMI_H " + payload.EmissionMap.Height + "u");
                defines.AppendLine("        #define TZ_SEC_EMI_BX " + payload.EmissionMap.BlocksX + "u");
                bakedSlots.Add("_EmissionMap(" + payload.EmissionMap.Width + "px BC1)");
            }

            if (payload.EmissionBlendMask != null)
            {
                var (wOff, _) = appendSecAligned(payload.EmissionBlendMask.PackedWords);
                defines.AppendLine("        #define TZ_HAS_SEC_EMISSION_MASK");
                defines.AppendLine("        #define TZ_SEC_EMIMASK_WORD_OFF " + wOff + "u");
                defines.AppendLine("        #define TZ_SEC_EMIMASK_W " + payload.EmissionBlendMask.Width + "u");
                defines.AppendLine("        #define TZ_SEC_EMIMASK_H " + payload.EmissionBlendMask.Height + "u");
                bakedSlots.Add("_EmissionBlendMask(" + payload.EmissionBlendMask.Width + "px)");
            }

            if (payload.ShadowStrengthMask != null)
            {
                var (wOff, _) = appendSecAligned(payload.ShadowStrengthMask.PackedWords);
                defines.AppendLine("        #define TZ_HAS_SEC_SHADOW_STRENGTH");
                defines.AppendLine("        #define TZ_SEC_SHADSTR_WORD_OFF " + wOff + "u");
                defines.AppendLine("        #define TZ_SEC_SHADSTR_W " + payload.ShadowStrengthMask.Width + "u");
                defines.AppendLine("        #define TZ_SEC_SHADSTR_H " + payload.ShadowStrengthMask.Height + "u");
                bakedSlots.Add("_ShadowStrengthMask(" + payload.ShadowStrengthMask.Width + "px)");
            }

            if (payload.ShadowColorTex != null)
            {
                var (_, u4Off) = appendSecAligned(payload.ShadowColorTex.BlockWords);
                defines.AppendLine("        #define TZ_HAS_SEC_SHADOW_COLOR");
                defines.AppendLine("        #define TZ_SEC_SHADCOL_U4_OFF " + u4Off + "u");
                defines.AppendLine("        #define TZ_SEC_SHADCOL_W " + payload.ShadowColorTex.Width + "u");
                defines.AppendLine("        #define TZ_SEC_SHADCOL_H " + payload.ShadowColorTex.Height + "u");
                defines.AppendLine("        #define TZ_SEC_SHADCOL_BX " + payload.ShadowColorTex.BlocksX + "u");
                bakedSlots.Add("_ShadowColorTex(" + payload.ShadowColorTex.Width + "px BC1)");
            }

            bool hasBakedOutlineWidth = payload.OutlineWidthMask != null;
            if (hasBakedOutlineWidth)
            {
                var (wOff, _) = appendSecAligned(payload.OutlineWidthMask.PackedWords);
                defines.AppendLine("        #define TZ_HAS_SEC_OUTLINE_WIDTH");
                defines.AppendLine("        #define TZ_SEC_OLW_WORD_OFF " + wOff + "u");
                defines.AppendLine("        #define TZ_SEC_OLW_W " + payload.OutlineWidthMask.Width + "u");
                defines.AppendLine("        #define TZ_SEC_OLW_H " + payload.OutlineWidthMask.Height + "u");
                bakedSlots.Add("_OutlineWidthMask(" + payload.OutlineWidthMask.Width + "px)");
            }

            if (payload.RimColorTex != null)
            {
                var (_, u4Off) = appendSecAligned(payload.RimColorTex.BlockWords);
                defines.AppendLine("        #define TZ_HAS_SEC_RIM_COLOR_BC1");
                defines.AppendLine("        #define TZ_SEC_RIM_U4_OFF " + u4Off + "u");
                defines.AppendLine("        #define TZ_SEC_RIM_W " + payload.RimColorTex.Width + "u");
                defines.AppendLine("        #define TZ_SEC_RIM_H " + payload.RimColorTex.Height + "u");
                defines.AppendLine("        #define TZ_SEC_RIM_BX " + payload.RimColorTex.BlocksX + "u");
                bakedSlots.Add("_RimColorTex(" + payload.RimColorTex.Width + "px BC1)");
            }
            else if (payload.RimColorMask != null)
            {
                var (wOff, _) = appendSecAligned(payload.RimColorMask.PackedWords);
                defines.AppendLine("        #define TZ_HAS_SEC_RIM_COLOR");
                defines.AppendLine("        #define TZ_SEC_RIM_WORD_OFF " + wOff + "u");
                defines.AppendLine("        #define TZ_SEC_RIM_W " + payload.RimColorMask.Width + "u");
                defines.AppendLine("        #define TZ_SEC_RIM_H " + payload.RimColorMask.Height + "u");
                bakedSlots.Add("_RimColorTex(" + payload.RimColorMask.Width + "px)");
            }

            if (payload.MatCapBlendMask != null)
            {
                var (wOff, _) = appendSecAligned(payload.MatCapBlendMask.PackedWords);
                defines.AppendLine("        #define TZ_HAS_SEC_MATCAP_MASK");
                defines.AppendLine("        #define TZ_SEC_MATCAP_WORD_OFF " + wOff + "u");
                defines.AppendLine("        #define TZ_SEC_MATCAP_W " + payload.MatCapBlendMask.Width + "u");
                defines.AppendLine("        #define TZ_SEC_MATCAP_H " + payload.MatCapBlendMask.Height + "u");
                bakedSlots.Add("_MatCapBlendMask(" + payload.MatCapBlendMask.Width + "px)");
            }

            if (payload.BacklightColorTex != null)
            {
                var (_, u4Off) = appendSecAligned(payload.BacklightColorTex.BlockWords);
                defines.AppendLine("        #define TZ_HAS_SEC_BACKLIGHT_COLOR_BC1");
                defines.AppendLine("        #define TZ_SEC_BACKLIGHT_U4_OFF " + u4Off + "u");
                defines.AppendLine("        #define TZ_SEC_BACKLIGHT_W " + payload.BacklightColorTex.Width + "u");
                defines.AppendLine("        #define TZ_SEC_BACKLIGHT_H " + payload.BacklightColorTex.Height + "u");
                defines.AppendLine("        #define TZ_SEC_BACKLIGHT_BX " + payload.BacklightColorTex.BlocksX + "u");
                bakedSlots.Add("_BacklightColorTex(" + payload.BacklightColorTex.Width + "px BC1)");
            }
            else if (payload.BacklightColorMask != null)
            {
                var (wOff, _) = appendSecAligned(payload.BacklightColorMask.PackedWords);
                defines.AppendLine("        #define TZ_HAS_SEC_BACKLIGHT_COLOR");
                defines.AppendLine("        #define TZ_SEC_BACKLIGHT_WORD_OFF " + wOff + "u");
                defines.AppendLine("        #define TZ_SEC_BACKLIGHT_W " + payload.BacklightColorMask.Width + "u");
                defines.AppendLine("        #define TZ_SEC_BACKLIGHT_H " + payload.BacklightColorMask.Height + "u");
                bakedSlots.Add("_BacklightColorTex(" + payload.BacklightColorMask.Width + "px)");
            }

            // Ensure non-empty primary blob
            if (blobWords.Count == 0) { blobWords.Add(0u); blobWords.Add(0u); blobWords.Add(0u); blobWords.Add(0u); }
            while ((blobWords.Count & 3) != 0) blobWords.Add(0u);
            while ((secBlobWords.Count & 3) != 0) secBlobWords.Add(0u);
            while ((mainAlphaWords.Count & 3) != 0) mainAlphaWords.Add(0u);

            int primaryBlobU4s = blobWords.Count >> 2;
            int splitExtraU4s = 0;
            for (int i = 0; i < splitMainArrays.Count; i++) splitExtraU4s += splitMainArrays[i].words.Length >> 2;
            int mainAlphaU4s = mainAlphaWords.Count >> 2;
            int secBlobU4s = secBlobWords.Count >> 2;
            int totalUint4s = primaryBlobU4s + splitExtraU4s + mainAlphaU4s + secBlobU4s;
            if (totalUint4s > HardMaxUint4s)
            {
                throw new InvalidOperationException(
                    $"Baked shader blob exceeded SM 5.0 hard constant limit: {totalUint4s} uint4 ({totalUint4s * 16} B) > {HardMaxUint4s} uint4 ({HardMaxUint4s * 16} B).");
            }

            string shaderName = BuildShaderName(payload.CompositeKey, payload.Variant);
            int lilRender = (payload.Variant == LilToonRenderVariant.Cutout || payload.Variant == LilToonRenderVariant.CutoutOutline) ? 1
                          : (payload.Variant == LilToonRenderVariant.Transparent || payload.Variant == LilToonRenderVariant.TransparentOutline) ? 2 : 0;
            bool hasOutline = payload.Variant == LilToonRenderVariant.OpaqueOutline
                           || payload.Variant == LilToonRenderVariant.CutoutOutline
                           || payload.Variant == LilToonRenderVariant.TransparentOutline;

            string tags = lilRender == 0 ? "{\"RenderType\" = \"Opaque\" \"Queue\" = \"Geometry\"}"
                        : lilRender == 1 ? "{\"RenderType\" = \"TransparentCutout\" \"Queue\" = \"AlphaTest\"}"
                                         : "{\"RenderType\" = \"Transparent\" \"Queue\" = \"Transparent\"}";

            BakedLilFeatureMask effectiveFeatures = payload.ActiveFeatures;
            if (effMicroNormal || effProcDetail > 0)
            {
                effectiveFeatures |= BakedLilFeatureMask.Normal1st;
            }

            var sb = new StringBuilder(totalUint4s * 48 + 16384);
            sb.AppendLine("// Auto-generated by TexZero NDMF Phase 3 Pre-Baker (SM 5.0 Unified uint4 Blob Shader)");
            sb.AppendLine("// Key: " + payload.CompositeKey + " | Variant: " + payload.Variant + " | Blob: " + totalUint4s + " uint4 (" + (totalUint4s * 16) + " B)");
            sb.AppendLine("// Baked Slots: " + string.Join(", ", bakedSlots));
            sb.AppendLine("Shader \"" + shaderName + "\"");
            sb.AppendLine("{");
            sb.AppendLine("    Properties");
            sb.AppendLine("    {");
            sb.AppendLine(PackedPaletteEncoder.GetMinimalLilToonPropertiesBlock());
            if ((effectiveFeatures & BakedLilFeatureMask.Glitter) != 0)
                sb.AppendLine(PackedPaletteEncoder.GetGlitterPropertiesBlock());
            if ((effectiveFeatures & BakedLilFeatureMask.AudioLink) != 0)
                sb.AppendLine(PackedPaletteEncoder.GetAudioLinkPropertiesBlock());
            if ((effectiveFeatures & BakedLilFeatureMask.Dissolve) != 0)
                sb.AppendLine(PackedPaletteEncoder.GetDissolvePropertiesBlock());
            bool defaultFilterOn = payload.BilinearFilter || payload.BlockFilter != TexZeroBlockFilter.Point1Sample;
            sb.AppendLine("        [HideInInspector] _TZ_PaletteFilter (\"TexZero Filter Mode\", Int) = " + (defaultFilterOn ? "1" : "0"));
            sb.AppendLine("        [HideInInspector] _TZ_UseForOutline (\"TexZero Outline Reuse\", Float) = 0");
            float clampedAntiMosaic = payload.EnableAntiMosaic ? Math.Max(0f, Math.Min(1f, payload.AntiMosaicStrength)) : 0f;
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "        _TZ_AntiMosaicStrength (\"TexZero Anti-Mosaic Strength\", Range(0, 1)) = {0:F3}",
                clampedAntiMosaic));
            float clampedSr = effSuperResMode > 0 ? Math.Max(0f, Math.Min(1f, payload.SuperResStrength)) : 0f;
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "        _TZ_SuperResStrength (\"TexZero Super-Res Strength\", Range(0, 1)) = {0:F3}",
                clampedSr));
            float clampedMn = effMicroNormal ? Math.Max(0f, Math.Min(1f, payload.MicroNormalStrength)) : 0f;
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "        _TZ_MicroNormalStrength (\"TexZero Micro-Normal Strength\", Range(0, 1)) = {0:F3}",
                clampedMn));
            float clampedPd = effProcDetail > 0 ? Math.Max(0f, Math.Min(1f, payload.ProceduralDetailStrength)) : 0f;
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "        _TZ_ProcDetailStrength (\"TexZero Procedural Detail Strength\", Range(0, 1)) = {0:F3}",
                clampedPd));
            Float4 mdp = payload.MicroDetailParams;
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "        _TZ_MicroDetailParams (\"TexZero Micro-Detail Params\", Vector) = ({0:F4}, {1:F4}, {2:F2}, {3:F3})",
                mdp.X, mdp.Y, mdp.Z, mdp.W));
            float clampedCrispStr = effCrispBoundary ? Math.Max(0f, Math.Min(1f, payload.CrispEdgeStrength)) : 0f;
            float clampedCrispThr = Math.Max(0.02f, Math.Min(0.50f, payload.CrispEdgeThreshold));
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "        _TZ_CrispEdgeStrength (\"TexZero Crisp Boundary Strength\", Range(0, 1)) = {0:F3}",
                clampedCrispStr));
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "        _TZ_CrispEdgeThreshold (\"TexZero Crisp Boundary Threshold\", Range(0.02, 0.50)) = {0:F3}",
                clampedCrispThr));
            sb.AppendLine("    }");
            sb.AppendLine();
            bool shadowNeedsMainRgb = useSplit
                ? (lilRender > 0 && mainShadowNeedsRgbBlob)
                : (lilRender > 0 || hasBakedOutlineWidth);
            bool metaNeedsBlob = !payload.StripUnusedVariants &&
                                 (payload.MainKind != BakedMainEncodingKind.KeepTexture
                                  || payload.EmissionMap != null
                                  || payload.EmissionBlendMask != null);
            string mainBlobPassGuard = BuildPassGuard(shadowNeedsMainRgb, metaNeedsBlob);
            bool shadowNeedsDefines = lilRender > 0 || hasBakedOutlineWidth || payload.AlphaMask != null;
            string definesPassGuard = BuildPassGuard(shadowNeedsDefines, metaNeedsBlob);

            sb.AppendLine("    HLSLINCLUDE");
            sb.AppendLine("        #define LIL_RENDER " + lilRender);
            sb.AppendLine("        #define TZ_BLOB_UINT4S " + primaryBlobU4s);
            sb.AppendLine("        #if " + definesPassGuard);
            sb.Append(defines.ToString());
            sb.AppendLine("        #endif");
            sb.AppendLine("        #if " + mainBlobPassGuard);
            sb.AppendLine("        #define TZ_MAIN_BLOB_DECLARED 1");
            EmitUint4Array(sb, "_TZ_Blob", "TZ_BLOB_UINT4S", blobWords);
            if (useSplit)
            {
                for (int i = 0; i < splitMainArrays.Count; i++)
                {
                    sb.AppendLine("        #define " + splitMainArrays[i].countMacro + " " + (splitMainArrays[i].words.Length >> 2));
                    EmitUint4Array(sb, splitMainArrays[i].arrName, splitMainArrays[i].countMacro, splitMainArrays[i].words);
                }
            }
            if (srCnnActive)
            {
                sb.AppendLine("        #if defined(UNITY_PASS_FORWARDBASE)");
                if (payload.TinySrCnn.IsFast5)
                {
                    sb.AppendLine("        static const float4 _TZ_SrW5[6] = {");
                    Float4[] srw = payload.TinySrCnn.PackedWeights;
                    for (int i = 0; i < TinySrCnnResult.Fast5PackedFloat4Count; i++)
                    {
                        Float4 v = srw[i];
                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "            float4({0:F6}, {1:F6}, {2:F6}, {3:F6}){4}\n",
                            v.X, v.Y, v.Z, v.W,
                            i + 1 < TinySrCnnResult.Fast5PackedFloat4Count ? "," : "");
                    }
                    sb.AppendLine("        };");
                }
                else
                {
                    sb.AppendLine("        static const float4 _TZ_SrW[31] = {");
                    Float4[] srw = payload.TinySrCnn.PackedWeights;
                    for (int i = 0; i < TinySrCnnResult.PackedFloat4Count; i++)
                    {
                        Float4 v = srw[i];
                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "            float4({0:F6}, {1:F6}, {2:F6}, {3:F6}){4}\n",
                            v.X, v.Y, v.Z, v.W,
                            i + 1 < TinySrCnnResult.PackedFloat4Count ? "," : "");
                    }
                    sb.AppendLine("        };");
                }
                sb.AppendLine("        #endif");
            }
            sb.AppendLine("        #endif");
            if (useSplit && mainAlphaU4s > 0)
            {
                string alphaGuard = BuildPassGuard(lilRender > 0, metaNeedsBlob);
                sb.AppendLine("        #if " + alphaGuard);
                sb.AppendLine("        #define TZ_MAIN_ALPHA_U4S " + mainAlphaU4s);
                EmitUint4Array(sb, "_TZ_MainAlpha", "TZ_MAIN_ALPHA_U4S", mainAlphaWords);
                sb.AppendLine("        #endif");
            }
            if (useSplit && secBlobU4s > 0)
            {
                bool shadowNeedsSec = (lilRender > 0 && payload.AlphaMask != null) || hasBakedOutlineWidth;
                bool metaNeedsSec = !payload.StripUnusedVariants && (payload.EmissionMap != null || payload.EmissionBlendMask != null);
                string secGuard = BuildPassGuard(shadowNeedsSec, metaNeedsSec);
                sb.AppendLine("        #if " + secGuard);
                sb.AppendLine("        #define TZ_SEC_BLOB_U4S " + secBlobU4s);
                EmitUint4Array(sb, "_TZ_SecBlob", "TZ_SEC_BLOB_U4S", secBlobWords);
                sb.AppendLine("        #endif");
            }
            sb.AppendLine("    ENDHLSL");
            sb.AppendLine();
            sb.AppendLine("    SubShader");
            sb.AppendLine("    {");
            sb.AppendLine("        Tags " + tags);
            sb.AppendLine("        HLSLINCLUDE");
            sb.AppendLine(BuildPrunedFeatureDefines(effectiveFeatures, hasBakedOutlineWidth, hasOutline, lilRender));
            if (payload.StripUnusedVariants)
            {
                string skipKws = payload.LegacyPhase11FxcBaseline
                    ? "LIGHTMAP_ON DIRLIGHTMAP_COMBINED DYNAMICLIGHTMAP_ON LIGHTMAP_SHADOW_MIXING SHADOWS_SHADOWMASK FOG_LINEAR FOG_EXP FOG_EXP2 INSTANCING_ON PROCEDURAL_INSTANCING_ON EDITOR_VISUALIZATION"
                    : "LIGHTMAP_ON DIRLIGHTMAP_COMBINED DYNAMICLIGHTMAP_ON LIGHTMAP_SHADOW_MIXING SHADOWS_SHADOWMASK FOG_LINEAR FOG_EXP FOG_EXP2 INSTANCING_ON PROCEDURAL_INSTANCING_ON EDITOR_VISUALIZATION UNITY_SINGLE_PASS_STEREO STEREO_MULTIVIEW_ON LOD_FADE_CROSSFADE";
                if (payload.StripLowPriorityAddVariants)
                    skipKws += " POINT_COOKIE DIRECTIONAL_COOKIE";
                sb.AppendLine("            #pragma skip_variants " + skipKws);
            }
            sb.AppendLine("            #pragma target 5.0");
            sb.AppendLine("            #pragma fragmentoption ARB_precision_hint_fastest");
            sb.AppendLine("        ENDHLSL");
            sb.AppendLine();

            string extraPreInclude = string.Empty;
            if (hasBakedOutlineWidth) extraPreInclude += "#define LIL_REQUIRE_APP_COLOR\n            ";
            if (payload.UseRepackedUv && !payload.RepackedUvOnUv0) extraPreInclude += "#define LIL_REQUIRE_APP_TEXCOORD3\n            ";
            string mainPassFeatures = BuildMainPassFeatureDefines(effectiveFeatures);
            string outlinePassFeatures = BuildOutlinePassFeatureDefines(effectiveFeatures);
            string addMultiCompile = payload.StripLowPriorityAddVariants
                ? "#pragma multi_compile_fragment POINT DIRECTIONAL SPOT"
                : "#pragma multi_compile_fragment POINT DIRECTIONAL SPOT POINT_COOKIE DIRECTIONAL_COOKIE";
            bool outlineNeedsBlob = payload.OutlineUsesMain || hasBakedOutlineWidth || payload.AlphaMask != null;

            sb.AppendLine(BuildPassBlock("FORWARD", "ForwardBase", false,
                "#pragma multi_compile_fwdbase\n            #pragma multi_compile_vertex _ FOG_LINEAR FOG_EXP FOG_EXP2\n            #pragma multi_compile_instancing\n            #define LIL_PASS_FORWARD",
                "lil_pass_forward.hlsl", false, true, mainPassFeatures + extraPreInclude));
            if (hasOutline)
            {
                sb.AppendLine(BuildPassBlock("FORWARD_OUTLINE", "ForwardBase", true,
                    "#pragma multi_compile_fwdbase\n            #pragma multi_compile_vertex _ FOG_LINEAR FOG_EXP FOG_EXP2\n            #pragma multi_compile_instancing\n            #define LIL_PASS_FORWARD\n            #define LIL_OUTLINE",
                    "lil_pass_forward.hlsl", false, outlineNeedsBlob, outlinePassFeatures + (outlineNeedsBlob ? extraPreInclude : "")));
            }
            sb.AppendLine(BuildPassBlock("FORWARD_ADD", "ForwardAdd", false,
                addMultiCompile + "\n            #pragma multi_compile_vertex _ FOG_LINEAR FOG_EXP FOG_EXP2\n            #pragma multi_compile_instancing\n            #define LIL_PASS_FORWARDADD",
                "lil_pass_forward.hlsl", true, true, mainPassFeatures + extraPreInclude));
            if (hasOutline)
            {
                sb.AppendLine(BuildPassBlock("FORWARD_ADD_OUTLINE", "ForwardAdd", true,
                    addMultiCompile + "\n            #pragma multi_compile_vertex _ FOG_LINEAR FOG_EXP FOG_EXP2\n            #pragma multi_compile_instancing\n            #define LIL_PASS_FORWARDADD\n            #define LIL_OUTLINE",
                    "lil_pass_forward.hlsl", true, outlineNeedsBlob, outlinePassFeatures + (outlineNeedsBlob ? extraPreInclude : "")));
            }
            bool shadowPassNeedsInclude = lilRender > 0 || (hasOutline && hasBakedOutlineWidth);
            if (payload.LegacyPhase11FxcBaseline)
            {
                sb.AppendLine(BuildShadowCasterPass(false, shadowPassNeedsInclude, extraPreInclude, false));
                if (hasOutline)
                {
                    sb.AppendLine(BuildShadowCasterPass(true, shadowPassNeedsInclude, extraPreInclude, false));
                }
            }
            else
            {
                // Match official lilToon (lts_o.shader): emit ONLY SHADOW_CASTER_OUTLINE for outline variants, SHADOW_CASTER for non-outline!
                sb.AppendLine(BuildShadowCasterPass(hasOutline, shadowPassNeedsInclude, extraPreInclude, payload.StripUnusedVariants));
            }
            if (!payload.StripUnusedVariants)
            {
                sb.AppendLine(BuildMetaPass(metaNeedsBlob));
            }
            sb.AppendLine("    }");
            sb.AppendLine("    Fallback \"Unlit/Texture\"");
            sb.AppendLine("    CustomEditor \"lilToon.lilToonInspector\"");
            sb.AppendLine("}");

            return new GeneratedBlobShaderInfo
            {
                ShaderName = shaderName,
                ShaderSource = sb.ToString().Replace("\r\n", "\n"),
                TotalUint4s = totalUint4s,
                TotalBytes = totalUint4s * 16,
                BakedSlots = bakedSlots
            };
        }

        private static void AppendUvCropDefine(StringBuilder defines, UvCropRect crop)
        {
            Float4 r = crop.ToShaderRemapVector();
            defines.AppendLine("        #define TZ_HAS_UV_CROP");
            defines.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "        #define TZ_UV_CROP_RECT float4({0:F6}, {1:F6}, {2:F6}, {3:F6})",
                r.X, r.Y, r.Z, r.W));
        }

        private static string BuildMainPassFeatureDefines(BakedLilFeatureMask f)
        {
            var sb = new StringBuilder(256);
            if ((f & BakedLilFeatureMask.Glitter) != 0)
            {
                sb.Append("#define LIL_FEATURE_GLITTER\n            ");
                if ((f & BakedLilFeatureMask.GlitterColorTex) != 0)
                    sb.Append("#define LIL_FEATURE_GlitterColorTex\n            ");
                if ((f & BakedLilFeatureMask.GlitterShapeTex) != 0)
                    sb.Append("#define LIL_FEATURE_GlitterShapeTex\n            ");
            }
            if ((f & BakedLilFeatureMask.AudioLink) != 0)
            {
                sb.Append("#define LIL_FEATURE_AUDIOLINK\n            ");
                if ((f & BakedLilFeatureMask.AudioLinkMask) != 0)
                    sb.Append("#define LIL_FEATURE_AudioLinkMask\n            ");
                if ((f & BakedLilFeatureMask.AudioLinkLocal) != 0)
                {
                    sb.Append("#define LIL_FEATURE_AUDIOLINK_LOCAL\n            ");
                    sb.Append("#define LIL_FEATURE_AudioLinkLocalMap\n            ");
                    if ((f & BakedLilFeatureMask.AudioLinkMask) == 0)
                        sb.Append("#define LIL_FEATURE_AudioLinkMask\n            ");
                }
                if ((f & BakedLilFeatureMask.AudioLinkVertex) != 0)
                    sb.Append("#define LIL_FEATURE_AUDIOLINK_VERTEX\n            ");
            }
            return sb.ToString();
        }

        private static string BuildOutlinePassFeatureDefines(BakedLilFeatureMask f)
        {
            if ((f & BakedLilFeatureMask.AudioLink) == 0 || (f & BakedLilFeatureMask.AudioLinkVertex) == 0)
                return string.Empty;
            var sb = new StringBuilder(192);
            sb.Append("#define LIL_FEATURE_AUDIOLINK\n            ");
            sb.Append("#define LIL_FEATURE_AUDIOLINK_VERTEX\n            ");
            if ((f & BakedLilFeatureMask.AudioLinkMask) != 0)
                sb.Append("#define LIL_FEATURE_AudioLinkMask\n            ");
            if ((f & BakedLilFeatureMask.AudioLinkLocal) != 0)
            {
                sb.Append("#define LIL_FEATURE_AUDIOLINK_LOCAL\n            ");
                sb.Append("#define LIL_FEATURE_AudioLinkLocalMap\n            ");
            }
            return sb.ToString();
        }

        private static string BuildPrunedFeatureDefines(BakedLilFeatureMask f, bool omitOutlineWidthMaskFeature, bool hasOutline, int lilRender)
        {
            var sb = new StringBuilder(1024);
            if ((f & BakedLilFeatureMask.AnimateMainUv) != 0) sb.AppendLine("            #define LIL_FEATURE_ANIMATE_MAIN_UV");
            if ((f & BakedLilFeatureMask.MainToneCorrection) != 0)
            {
                sb.AppendLine("            #define LIL_FEATURE_MAIN_TONE_CORRECTION");
                sb.AppendLine("            #define LIL_FEATURE_MainColorAdjustMask");
            }
            if ((f & BakedLilFeatureMask.MainGradationMap) != 0)
            {
                sb.AppendLine("            #define LIL_FEATURE_MAIN_GRADATION_MAP");
                sb.AppendLine("            #define LIL_FEATURE_MainGradationTex");
                if ((f & BakedLilFeatureMask.MainToneCorrection) == 0)
                    sb.AppendLine("            #define LIL_FEATURE_MainColorAdjustMask");
            }
            bool hasMain2nd = (f & BakedLilFeatureMask.Main2nd) != 0;
            bool hasMain3rd = (f & BakedLilFeatureMask.Main3rd) != 0;
            if (hasMain2nd || hasMain3rd)
            {
                sb.AppendLine("            #define LIL_FEATURE_DECAL");
                sb.AppendLine("            #define LIL_FEATURE_ANIMATE_DECAL");
            }
            if (hasMain2nd)
            {
                sb.AppendLine("            #define LIL_FEATURE_MAIN2ND");
                sb.AppendLine("            #define LIL_FEATURE_Main2ndTex");
                sb.AppendLine("            #define LIL_FEATURE_Main2ndBlendMask");
                sb.AppendLine("            #define LIL_FEATURE_Main2ndDissolveMask");
                sb.AppendLine("            #define LIL_FEATURE_Main2ndDissolveNoiseMask");
            }
            if (hasMain3rd)
            {
                sb.AppendLine("            #define LIL_FEATURE_MAIN3RD");
                sb.AppendLine("            #define LIL_FEATURE_Main3rdTex");
                sb.AppendLine("            #define LIL_FEATURE_Main3rdBlendMask");
                sb.AppendLine("            #define LIL_FEATURE_Main3rdDissolveMask");
                sb.AppendLine("            #define LIL_FEATURE_Main3rdDissolveNoiseMask");
            }
            if ((hasMain2nd || hasMain3rd) && (f & BakedLilFeatureMask.LayerDissolve) != 0)
            {
                sb.AppendLine("            #define LIL_FEATURE_LAYER_DISSOLVE");
            }
            if (lilRender > 0 && (f & BakedLilFeatureMask.Dissolve) != 0)
            {
                sb.AppendLine("            #define LIL_FEATURE_DISSOLVE");
                if ((f & BakedLilFeatureMask.DissolveMask) != 0) sb.AppendLine("            #define LIL_FEATURE_DissolveMask");
                if ((f & BakedLilFeatureMask.DissolveNoiseMask) != 0) sb.AppendLine("            #define LIL_FEATURE_DissolveNoiseMask");
            }
            if ((f & BakedLilFeatureMask.AlphaMask) != 0)
            {
                sb.AppendLine("            #define LIL_FEATURE_ALPHAMASK");
                sb.AppendLine("            #define LIL_FEATURE_AlphaMask");
            }
            if ((f & BakedLilFeatureMask.Shadow) != 0)
            {
                sb.AppendLine("            #define LIL_FEATURE_SHADOW");
                sb.AppendLine("            #define LIL_FEATURE_RECEIVE_SHADOW");
                if ((f & BakedLilFeatureMask.Shadow3rd) != 0) sb.AppendLine("            #define LIL_FEATURE_SHADOW_3RD");
                if ((f & BakedLilFeatureMask.ShadowStrengthMask) != 0) sb.AppendLine("            #define LIL_FEATURE_ShadowStrengthMask");
                if ((f & BakedLilFeatureMask.ShadowBorderMask) != 0) sb.AppendLine("            #define LIL_FEATURE_ShadowBorderMask");
                if ((f & BakedLilFeatureMask.ShadowBlurMask) != 0) sb.AppendLine("            #define LIL_FEATURE_ShadowBlurMask");
                if ((f & BakedLilFeatureMask.ShadowColorTex) != 0)
                {
                    sb.AppendLine("            #define LIL_FEATURE_ShadowColorTex");
                    sb.AppendLine("            #define LIL_FEATURE_Shadow2ndColorTex");
                    if ((f & BakedLilFeatureMask.Shadow3rd) != 0) sb.AppendLine("            #define LIL_FEATURE_Shadow3rdColorTex");
                }
            }
            if ((f & BakedLilFeatureMask.RimShade) != 0)
            {
                sb.AppendLine("            #define LIL_FEATURE_RIMSHADE");
                sb.AppendLine("            #define LIL_FEATURE_RimShadeMask");
            }
            if ((f & BakedLilFeatureMask.Emission1st) != 0)
            {
                sb.AppendLine("            #define LIL_FEATURE_EMISSION_1ST");
                if ((f & BakedLilFeatureMask.EmissionMap) != 0) sb.AppendLine("            #define LIL_FEATURE_EmissionMap");
                if ((f & BakedLilFeatureMask.EmissionBlendMask) != 0) sb.AppendLine("            #define LIL_FEATURE_EmissionBlendMask");
                if ((f & BakedLilFeatureMask.AnimateEmissionUv) != 0) sb.AppendLine("            #define LIL_FEATURE_ANIMATE_EMISSION_UV");
                if ((f & BakedLilFeatureMask.AnimateEmissionMaskUv) != 0) sb.AppendLine("            #define LIL_FEATURE_ANIMATE_EMISSION_MASK_UV");
            }
            if ((f & BakedLilFeatureMask.Emission2nd) != 0)
            {
                sb.AppendLine("            #define LIL_FEATURE_EMISSION_2ND");
                if ((f & BakedLilFeatureMask.Emission2ndMap) != 0) sb.AppendLine("            #define LIL_FEATURE_Emission2ndMap");
                if ((f & BakedLilFeatureMask.Emission2ndBlendMask) != 0) sb.AppendLine("            #define LIL_FEATURE_Emission2ndBlendMask");
                if ((f & BakedLilFeatureMask.AnimateEmissionUv) != 0) sb.AppendLine("            #define LIL_FEATURE_ANIMATE_EMISSION_UV");
                if ((f & BakedLilFeatureMask.AnimateEmissionMaskUv) != 0) sb.AppendLine("            #define LIL_FEATURE_ANIMATE_EMISSION_MASK_UV");
            }
            if ((f & BakedLilFeatureMask.Normal1st) != 0)
            {
                sb.AppendLine("            #define LIL_FEATURE_NORMAL_1ST");
                if ((f & BakedLilFeatureMask.BumpMap) != 0) sb.AppendLine("            #define LIL_FEATURE_BumpMap");
            }
            if ((f & BakedLilFeatureMask.Normal2nd) != 0)
            {
                sb.AppendLine("            #define LIL_FEATURE_NORMAL_2ND");
                if ((f & BakedLilFeatureMask.Bump2ndMap) != 0) sb.AppendLine("            #define LIL_FEATURE_Bump2ndMap");
                if ((f & BakedLilFeatureMask.Bump2ndScaleMask) != 0) sb.AppendLine("            #define LIL_FEATURE_Bump2ndScaleMask");
            }
            if ((f & BakedLilFeatureMask.Reflection) != 0)
            {
                sb.AppendLine("            #define LIL_FEATURE_REFLECTION");
                if ((f & BakedLilFeatureMask.SmoothnessTex) != 0) sb.AppendLine("            #define LIL_FEATURE_SmoothnessTex");
                if ((f & BakedLilFeatureMask.MetallicGlossMap) != 0) sb.AppendLine("            #define LIL_FEATURE_MetallicGlossMap");
                if ((f & BakedLilFeatureMask.ReflectionColorTex) != 0) sb.AppendLine("            #define LIL_FEATURE_ReflectionColorTex");
            }
            if ((f & BakedLilFeatureMask.MatCap) != 0)
            {
                sb.AppendLine("            #define LIL_FEATURE_MATCAP");
                if ((f & BakedLilFeatureMask.MatCapTex) != 0) sb.AppendLine("            #define LIL_FEATURE_MatCapTex");
                if ((f & BakedLilFeatureMask.MatCapBlendMask) != 0) sb.AppendLine("            #define LIL_FEATURE_MatCapBlendMask");
            }
            if ((f & BakedLilFeatureMask.MatCap2nd) != 0)
            {
                sb.AppendLine("            #define LIL_FEATURE_MATCAP_2ND");
                if ((f & BakedLilFeatureMask.MatCap2ndTex) != 0) sb.AppendLine("            #define LIL_FEATURE_MatCap2ndTex");
                if ((f & BakedLilFeatureMask.MatCap2ndBlendMask) != 0) sb.AppendLine("            #define LIL_FEATURE_MatCap2ndBlendMask");
            }
            if ((f & BakedLilFeatureMask.RimLight) != 0)
            {
                sb.AppendLine("            #define LIL_FEATURE_RIMLIGHT");
                if ((f & BakedLilFeatureMask.RimColorTex) != 0) sb.AppendLine("            #define LIL_FEATURE_RimColorTex");
            }
            if ((f & BakedLilFeatureMask.Backlight) != 0)
            {
                sb.AppendLine("            #define LIL_FEATURE_BACKLIGHT");
                if ((f & BakedLilFeatureMask.BacklightColorTex) != 0) sb.AppendLine("            #define LIL_FEATURE_BacklightColorTex");
            }
            if (hasOutline)
            {
                if ((f & BakedLilFeatureMask.OutlineToneCorrection) != 0) sb.AppendLine("            #define LIL_FEATURE_OUTLINE_TONE_CORRECTION");
                if ((f & BakedLilFeatureMask.AnimateOutlineUv) != 0) sb.AppendLine("            #define LIL_FEATURE_ANIMATE_OUTLINE_UV");
                sb.AppendLine("            #define LIL_FEATURE_OUTLINE_RECEIVE_SHADOW");
                if ((f & BakedLilFeatureMask.OutlineTex) != 0) sb.AppendLine("            #define LIL_FEATURE_OutlineTex");
                if (!omitOutlineWidthMaskFeature && (f & BakedLilFeatureMask.OutlineWidthMask) != 0)
                    sb.AppendLine("            #define LIL_FEATURE_OutlineWidthMask");
            }
            sb.AppendLine("            #define LIL_OPTIMIZE_APPLY_SHADOW_FA");
            sb.AppendLine("            #define LIL_OPTIMIZE_USE_FORWARDADD");
            sb.Append("            #define LIL_OPTIMIZE_USE_VERTEXLIGHT");
            return sb.ToString();
        }

        private static string BuildPassBlock(string passName, string lightMode, bool outline, string pragmas, string passInclude, bool isAdd, bool needsBlob, string extraPreInclude)
        {
            string pfx = outline ? "_Outline" : "_";
            string zWrite = isAdd ? "Off" : "[" + pfx + "ZWrite]";
            string zTest = isAdd ? "LEqual" : "[" + pfx + "ZTest]";
            string blend = isAdd
                ? "[" + pfx + "SrcBlendFA] [" + pfx + "DstBlendFA], Zero One"
                : "[" + pfx + "SrcBlend] [" + pfx + "DstBlend], [" + pfx + "SrcBlendAlpha] [" + pfx + "DstBlendAlpha]";
            string blendOp = isAdd
                ? "[" + pfx + "BlendOpFA], [" + pfx + "BlendOpAlphaFA]"
                : "[" + pfx + "BlendOp], [" + pfx + "BlendOpAlpha]";
            string blobDef = needsBlob ? "\n            #define TZ_INCLUDE_BLOB" : "";
            string blockInclude = needsBlob
                ? "\n            #include \"Packages/com.kitworks.texzero/Shaders/Includes/TexZeroBlockCommon.hlsl\""
                : "";

            return
@"        Pass
        {
            Name """ + passName + @"""
            Tags {""LightMode"" = """ + lightMode + @"""}
            Stencil
            {
                Ref [" + pfx + @"StencilRef]
                ReadMask [" + pfx + @"StencilReadMask]
                WriteMask [" + pfx + @"StencilWriteMask]
                Comp [" + pfx + @"StencilComp]
                Pass [" + pfx + @"StencilPass]
                Fail [" + pfx + @"StencilFail]
                ZFail [" + pfx + @"StencilZFail]
            }
            Cull [" + pfx + @"Cull]
            ZClip [" + pfx + @"ZClip]
            ZWrite " + zWrite + @"
            ZTest " + zTest + @"
            ColorMask [" + pfx + @"ColorMask]
            Offset [" + pfx + @"OffsetFactor], [" + pfx + @"OffsetUnits]
            BlendOp " + blendOp + @"
            Blend " + blend + @"
            AlphaToMask [" + pfx + @"AlphaToMask]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag" + blobDef + @"
            " + pragmas + @"
            " + extraPreInclude + @"#define LIL_CUSTOM_PROPERTIES float _TZ_PaletteFilter; float _TZ_UseForOutline; float _TZ_AntiMosaicStrength; float _TZ_SuperResStrength; float _TZ_MicroNormalStrength; float _TZ_ProcDetailStrength; float4 _TZ_MicroDetailParams; float _TZ_CrispEdgeStrength; float _TZ_CrispEdgeThreshold;
            #include ""Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pipeline_brp.hlsl""
            #include ""Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_common.hlsl""" + blockInclude + @"
            #include ""Packages/jp.lilxyzw.liltoon/Shader/Includes/" + passInclude + @"""
            ENDHLSL
        }";
        }

        private static string BuildShadowCasterPass(bool outline, bool needsBlob, string extraPreInclude, bool stripUnusedVariants)
        {
            string name = outline ? "SHADOW_CASTER_OUTLINE" : "SHADOW_CASTER";
            string olDef = outline ? "\n            #define LIL_OUTLINE" : "";
            string blobDef = needsBlob ? "\n            #define TZ_INCLUDE_BLOB" : "";
            string stereoSkip = stripUnusedVariants
                ? "\n            #pragma skip_variants STEREO_INSTANCING_ON UNITY_SINGLE_PASS_STEREO STEREO_MULTIVIEW_ON"
                : "";
            string blockInclude = needsBlob
                ? "\n            #include \"Packages/com.kitworks.texzero/Shaders/Includes/TexZeroBlockCommon.hlsl\""
                : "";
            string preInc = needsBlob ? extraPreInclude : "";
            return
@"        Pass
        {
            Name """ + name + @"""
            Tags {""LightMode"" = ""ShadowCaster""}
            Offset 1, 1
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_shadowcaster
            #pragma multi_compile_instancing" + stereoSkip + @"
            #define LIL_PASS_SHADOWCASTER" + olDef + blobDef + @"
            " + preInc + @"#define LIL_CUSTOM_PROPERTIES float _TZ_PaletteFilter; float _TZ_UseForOutline; float _TZ_AntiMosaicStrength; float _TZ_SuperResStrength; float _TZ_MicroNormalStrength; float _TZ_ProcDetailStrength; float4 _TZ_MicroDetailParams; float _TZ_CrispEdgeStrength; float _TZ_CrispEdgeThreshold;
            #include ""Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pipeline_brp.hlsl""
            #include ""Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_common.hlsl""" + blockInclude + @"
            #include ""Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pass_shadowcaster.hlsl""
            ENDHLSL
        }";
        }

        private static string BuildPassGuard(bool includeShadow, bool includeMeta)
        {
            if (includeShadow && includeMeta)
                return "defined(UNITY_PASS_FORWARDBASE) || defined(UNITY_PASS_FORWARDADD) || defined(UNITY_PASS_SHADOWCASTER) || defined(UNITY_PASS_META)";
            if (includeShadow)
                return "defined(UNITY_PASS_FORWARDBASE) || defined(UNITY_PASS_FORWARDADD) || defined(UNITY_PASS_SHADOWCASTER)";
            if (includeMeta)
                return "defined(UNITY_PASS_FORWARDBASE) || defined(UNITY_PASS_FORWARDADD) || defined(UNITY_PASS_META)";
            return "defined(UNITY_PASS_FORWARDBASE) || defined(UNITY_PASS_FORWARDADD)";
        }

        private static uint[] PadToUint4Array(uint[] words)
        {
            int len = words != null ? words.Length : 0;
            int padded = Math.Max(4, ((len + 3) >> 2) << 2);
            var res = new uint[padded];
            if (words != null && len > 0) Array.Copy(words, res, len);
            return res;
        }

        private static void EmitUint4Array(StringBuilder sb, string arrName, string countMacro, IReadOnlyList<uint> words)
        {
            int u4Count = words.Count >> 2;
            sb.Append("        static const uint4 ").Append(arrName).Append('[').Append(countMacro).AppendLine("] = {");
            for (int i = 0; i < u4Count; i++)
            {
                int w = i * 4;
                sb.Append("            uint4(0x").Append(words[w].ToString("X8")).Append("u, 0x")
                  .Append(words[w + 1].ToString("X8")).Append("u, 0x")
                  .Append(words[w + 2].ToString("X8")).Append("u, 0x")
                  .Append(words[w + 3].ToString("X8")).Append(i + 1 < u4Count ? "u)," : "u)").AppendLine();
            }
            sb.AppendLine("        };");
        }

        private static bool HasBc1PunchthroughAlpha(uint[] bc1Words)
        {
            if (bc1Words == null || bc1Words.Length < 2) return false;
            for (int i = 0; i + 1 < bc1Words.Length; i += 2)
            {
                uint c0 = bc1Words[i] & 0xFFFFu;
                uint c1 = bc1Words[i] >> 16;
                if (c0 <= c1)
                {
                    uint sel = bc1Words[i + 1];
                    for (int p = 0; p < 16; p++)
                    {
                        if (((sel >> (p * 2)) & 3u) == 3u) return true;
                    }
                }
            }
            return false;
        }

        private static bool HasAvqSolidAlphaLessThanOpaque(uint[] tileHeaders)
        {
            if (tileHeaders == null) return false;
            for (int i = 0; i < tileHeaders.Length; i++)
            {
                uint hdr = tileHeaders[i];
                if ((hdr >> 30) == 0u && ((hdr >> 24) & 0x3Fu) < 63u)
                    return true;
            }
            return false;
        }

        private static string BuildMetaPass(bool needsBlob)
        {
            string blobDef = needsBlob ? "\n            #define TZ_INCLUDE_BLOB" : "";
            string blockInclude = needsBlob
                ? "\n            #include \"Packages/com.kitworks.texzero/Shaders/Includes/TexZeroBlockCommon.hlsl\""
                : "";
            return
@"        Pass
        {
            Name ""META""
            Tags {""LightMode"" = ""Meta""}
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature EDITOR_VISUALIZATION
            #define LIL_PASS_META" + blobDef + @"
            #define LIL_CUSTOM_PROPERTIES float _TZ_PaletteFilter; float _TZ_UseForOutline; float _TZ_AntiMosaicStrength; float _TZ_SuperResStrength; float _TZ_MicroNormalStrength; float _TZ_ProcDetailStrength; float4 _TZ_MicroDetailParams; float _TZ_CrispEdgeStrength; float _TZ_CrispEdgeThreshold;
            #include ""Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pipeline_brp.hlsl""
            #include ""Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_common.hlsl""" + blockInclude + @"
            #include ""Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pass_meta.hlsl""
            ENDHLSL
        }";
        }
    }
}
