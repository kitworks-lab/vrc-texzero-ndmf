using System;
using System.Collections.Generic;
using KitWorks.TexZero.Core;
using nadena.dev.ndmf;
using UnityEngine;

namespace KitWorks.TexZero
{
    [Serializable]
    public sealed class TexZeroSlotRule
    {
        public string PropertyName = "_MainTex";
        public TexZeroMode Mode = TexZeroMode.Auto;
    }

    [Serializable]
    public sealed class TexZeroMaterialRule
    {
        public Material TargetMaterial;
        public TexZeroMode MainTexMode = TexZeroMode.Auto;
        public bool FoldConstantSecondarySlots = true;
        public TexZeroPaletteFilterMode PaletteFilter = TexZeroPaletteFilterMode.Auto;

        // Phase 3: Per-material Secondary Slot & Animator Guard overrides
        public bool OverrideSecondaryPolicies = false;
        public TexZeroSecondaryMaskPolicy SecondaryMaskPolicy = TexZeroSecondaryMaskPolicy.FoldConstantOnly;
        public TexZeroEmissionPolicy EmissionPolicy = TexZeroEmissionPolicy.KeepTexture;
        public TexZeroNormalPolicy NormalPolicy = TexZeroNormalPolicy.KeepTexture;
        public bool IgnoreAnimatorGuard = false;

        // Phase 4/5: Mode-specific inline options (BlockDCT, 4-Mode BlockFilter, Importance UV Repack)
        public TexZeroDctPreset DctPreset = TexZeroDctPreset.Dct256_2bpp;
        public bool OverrideBlockFilter = false;
        public TexZeroBlockFilter BlockFilter = TexZeroBlockFilter.Rgss4x;
        public bool OverrideUvRepack = false;
        public bool EnableUvRepack = false;

        // Phase 7: Per-material Anti-Mosaic override
        public bool OverrideAntiMosaic = false;
        public bool EnableAntiMosaic = true;
        [Range(0f, 1f)] public float AntiMosaicStrength = 0.85f;

        // Phase 9: Per-material High-Res Expression overrides (① Anime4K / ② RCAS / ③ Micro-Normal / ④ Procedural Detail / ⑤ Tiny SR-CNN)
        public bool OverrideSuperRes = false;
        public TexZeroSuperResMode SuperResMode = TexZeroSuperResMode.Off;
        [Range(0f, 1f)] public float SuperResStrength = 0.65f;
        public bool OverrideMicroNormal = false;
        [Range(0f, 1f)] public float MicroNormalStrength = 0.35f;
        public bool OverrideProceduralDetail = false;
        public TexZeroProceduralDetailMode ProceduralDetailMode = TexZeroProceduralDetailMode.AutoByMaterial;
        [Range(0f, 1f)] public float ProceduralDetailStrength = 0.45f;

        // Phase 10/11: Per-material GPU Perf Tier, Parabolic Wave Approx, CrispColorBoundary (v1/v2) & Tex2D Target Res overrides
        public bool OverrideGpuPerfTier = false;
        public TexZeroGpuPerfTier GpuPerfTier = TexZeroGpuPerfTier.QualityFull;
        public bool OverrideProceduralDetailFastApprox = false;
        public bool ProceduralDetailFastApprox = true;
        public bool OverrideCrispColorBoundary = false;
        public bool EnableCrispColorBoundary = false;
        public TexZeroCrispBoundaryVersion CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V1_AxisDiag;
        [Range(0f, 1f)] public float CrispEdgeStrength = 0.85f;
        [Range(0.02f, 0.50f)] public float CrispEdgeThreshold = 0.12f;
        public bool OverrideTex2DTargetResolution = false;
        public TexZeroTex2DTargetResolution Tex2DTargetResolution = TexZeroTex2DTargetResolution.Max512;
        public bool OverrideTex2DDownscaleSecondaries = false;
        public bool DownscaleSecondarySlotsInTex2DCrispEdge = true;

        // Phase 14/17: Per-material DataTexture budget (60/128/256/512KB) & native max source resolution (1024/2048) override
        public bool OverrideDataTexBudget = false;
        public TexZeroDataTexBudget DataTexBudget = TexZeroDataTexBudget.Budget512KB;
        public bool OverrideDataTexMaxSourceResolution = false;
        public TexZeroMaxSourceResolution DataTexMaxSourceResolution = TexZeroMaxSourceResolution.Max2048;

        // Phase 15: Optional per-material override to force conversion even when unsupported special lilToon features are active
        public bool IgnoreUnsupportedFeatureGuard = false;

        public List<TexZeroSlotRule> ExtraSlotOverrides = new List<TexZeroSlotRule>();
    }

    /// <summary>
    /// Attach one TexZeroAvatarOptimizer to an avatar root to non-destructively replace eligible lilToon
    /// textures with shader-encoded representations during NDMF build and real-time Scene/Game preview.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TexZero/TexZero Avatar Optimizer")]
    public sealed class TexZeroAvatarOptimizer : MonoBehaviour, INDMFEditorOnly
    {
        [Header("Optimization Profile & Global Defaults")]
        public TexZeroOptimizationProfile OptimizationProfile = TexZeroOptimizationProfile.ExtremeZeroTex;
        public TexZeroMode DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
        public TexZeroQualityPreset QualityPreset = TexZeroQualityPreset.Balanced;
        public TexZeroBlockFilter DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
        public TexZeroPaletteFilterMode DefaultPaletteFilter = TexZeroPaletteFilterMode.Auto;
        public TexZeroDctPreset DefaultDctPreset = TexZeroDctPreset.Dct256_2bpp;
        [Tooltip("Non-destructively repack UV islands by detail importance (zero extra GPU cost, +0 triangles, 100% BlendShapes preserved).")]
        public bool EnableImportanceUvRepack = true;
        [Tooltip("AutoOverwriteUv0WhenNoTextures overwrites UV0 on cloned meshes (+0 bytes mesh overhead) when no UV0 textures or shared-vertex collisions exist; otherwise falls back to UV3.")]
        public TexZeroUvRepackChannelMode UvRepackChannelMode = TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures;
        [Tooltip("Strip unused VRChat-avatar shader variants (lightmaps, fog, instancing, meta) via IPreprocessShaders on build.")]
        public bool StripUnusedShaderVariantsOnBuild = true;
        [Tooltip("Also strip low-priority ForwardAdd cookie variants (POINT_COOKIE, DIRECTIONAL_COOKIE) while preserving 100% of VRChat essential lights & shadows.")]
        public bool StripLowPriorityAddVariants = true;
        [Tooltip("Use lightweight Bilinear/Point filter in ForwardAdd point-light passes for faster runtime GPU and smaller Shader AB.")]
        public bool FastForwardAdd = true;
        [Tooltip("Phase 7 Anti-Mosaic: enables boundary-aware VQ encoding, flat-area residual soft-shrink, and in-loop GPU 4x4 block-boundary deblocking + directional edge-tangent smoothing.")]
        public bool EnableAntiMosaic = true;
        [Range(0f, 1f)]
        [Tooltip("Strength of runtime GPU Anti-Mosaic deblocking & directional smoothing (0.0 = OFF, 0.85 = natural smooth default, 1.0 = max smoothness).")]
        public float AntiMosaicStrength = 0.85f;

        [Header("Phase 9: High-Resolution Expression (+0.00 MB VRAM)")]
        [Tooltip("Post-decode GPU super-resolution mode (Off / RcasOnly / Anime4kEdgeAndRcas / TinySrCnn trained on original 2048px teacher).")]
        public TexZeroSuperResMode SuperResMode = TexZeroSuperResMode.Off;
        [Range(0f, 1f)]
        [Tooltip("Super-resolution strength (0.0 - 1.0).")]
        public float SuperResStrength = 0.65f;
        [Range(0f, 1f)]
        [Tooltip("Albedo high-frequency gradient to RNM micro-normal synthesis strength (0.0 = OFF, 0.25-0.45 = crisp natural relief).")]
        public float MicroNormalStrength = 0.0f;
        [Tooltip("Analytical 0 B VRAM procedural micro-detail (AutoByMaterial strictly protects Face/Eye/Skin as Off, applies HairStrands to hair and FabricWeave to costumes).")]
        public TexZeroProceduralDetailMode ProceduralDetailMode = TexZeroProceduralDetailMode.Off;
        [Range(0f, 1f)]
        [Tooltip("Procedural micro-detail intensity (auto-faded at distance via fwidth to prevent moire).")]
        public float ProceduralDetailStrength = 0.45f;

        [Header("Phase 10/11: GPU Speedup Tiers, CrispColorBoundary (v1/v2) & Standalone Tex2D CrispEdge")]
        [Tooltip("QualityFull (12-16 tap full quality), BalancedFast5 (12-tap 5-tap cross Anime4K & 1-layer 96B SR-CNN), or UltraFastQuad (4-tap quad-only ultra-fast path).")]
        public TexZeroGpuPerfTier GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
        [Tooltip("Use zero-trig parabolic wave approximation for Procedural Micro-Detail (0 sin/cos calls vs 8 ExactTrig calls).")]
        public bool ProceduralDetailFastApprox = true;
        [Tooltip("Phase 10/11 #6: Color-diff gated continuous edge snap (0 extra fetches; keeps skin/cheeks smooth while making sharp color boundaries razor-crisp).")]
        public bool EnableCrispColorBoundary = true;
        [Tooltip("Phase 11: CrispColorBoundary algorithm version (V1_AxisDiag = Phase 10 H/V+45deg, V2_DualDiagLineart = arbitrary-angle continuous contour + thin dark lineart guard).")]
        public TexZeroCrispBoundaryVersion CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
        [Range(0f, 1f)]
        [Tooltip("CrispColorBoundary snap strength (0.0 - 1.0).")]
        public float CrispEdgeStrength = 0.85f;
        [Range(0.02f, 0.50f)]
        [Tooltip("Minimum RGB color difference required to trigger CrispColorBoundary (protects smooth skin/cheeks below threshold).")]
        public float CrispEdgeThreshold = 0.12f;
        [Tooltip("Phase 11/12: Target resolution when using zero-bake standalone Tex2DCrispEdge mode (KeepOriginal / Max1024 / Max512 / Max256).")]
        public TexZeroTex2DTargetResolution DefaultTex2DCrispTargetRes = TexZeroTex2DTargetResolution.Max512;
        [Tooltip("Phase 22: Also non-destructively downscale secondary Texture2D slots (_BumpMap, _EmissionMap, masks, etc.) in Tex2DCrispEdge mode to match the target resolution (with Streaming Mipmaps enabled).")]
        public bool DownscaleSecondarySlotsInTex2DCrispEdge = true;

        [Header("Phase 12: Part-Optimal Hybrid ZeroTex")]
        [Tooltip("Optional manual override for the single focal Face/Eye material kept as zero-bake Tex2D CrispEdge in HybridFaceTex2D_ZeroRest mode. Leave null for automatic image-statistics + BlendShape selection.")]
        public Material HybridFocalTex2DMaterial;
        [Tooltip("Target texture resolution for the focal Face/Eye material in HybridFaceTex2D_ZeroRest mode (Max512 or Max1024 recommended).")]
        public TexZeroTex2DTargetResolution HybridFocalTex2DResolution = TexZeroTex2DTargetResolution.Max512;

        [Header("Phase 13: Quest / Android & iOS Mobile Safety")]
        [Tooltip("SkipOnMobile (safe default): skips PC-only SM 5.0 ZeroTex/lilCustomShader conversion on Android/iOS so Quest mobile shaders remain 100% intact. DownscaleTexturesOnlyOnMobile: keeps all original shaders untouched while non-destructively downscaling Texture2D assets to save Quest VRAM.")]
        public TexZeroMobileBuildPolicy MobileBuildPolicy = TexZeroMobileBuildPolicy.SkipOnMobile;
        [Tooltip("Target maximum texture dimension when MobileBuildPolicy is DownscaleTexturesOnlyOnMobile (256 / 512 / 1024).")]
        public TexZeroMobileTextureMaxSize MobileDownscaleMaxSize = TexZeroMobileTextureMaxSize.Max512;

        [Header("Phase 14/17: Ultra-Compact DataTexture Mode (0-Bake, Shared Fixed Shaders)")]
        [Tooltip("Per-material RGFloat DataTexture budget: 60KB (~0.29 MB, bit-exact 0-Diff parity with Baked 60KB), 128KB (~0.61 MB), 256KB (~0.98-1.20 MB), or 512KB (~2.20 MB, Native 2048px L3 ultra-high quality default).")]
        public TexZeroDataTexBudget DataTexBudget = TexZeroDataTexBudget.Budget512KB;
        [Tooltip("Phase 17: Maximum native source resolution for DataTexture encoding (Max1024 = L1/L2 up to 1024px, Max2048 = unlocks L3 64x64px/tile native 2048px for 2048px+ source textures).")]
        public TexZeroMaxSourceResolution DataTexMaxSourceResolution = TexZeroMaxSourceResolution.Max2048;

        [Header("Phase 18: GPU Compute Encoder Backend")]
        [Tooltip("Auto (default): uses Pure Unity HLSL ComputeShader GPU encoding when supported, transparently falling back to single-threaded CPU otherwise. GpuCompute: prefers GPU with fallback warning if unavailable. CpuDeterministic: forces single-threaded CPU encoder.")]
        public TexZeroEncodingBackend EncodingBackend = TexZeroEncodingBackend.Auto;

        [Header("Phase 20: Runtime GPU Time Optimization (Core/Full Split & Far-Distance LOD)")]
        [Tooltip("ON (recommended default): automatically routes eligible DataTexture materials to lightweight AvqCore/YCoCgCore shaders and enables ddx/ddy far-distance Mip-equivalent LOD (beats original lilToon GPU frame time while preserving close-up quality). OFF: forces monolithic Full DataTex shader with legacy cross-block loop for A/B benchmarking and 60KB legacy 0-Diff verification.")]
        public bool RuntimeLodOptimization = true;

        [Header("Secondary Texture Policies (Custom Profile / Fallback)")]
        public TexZeroSecondaryMaskPolicy DefaultSecondaryMaskPolicy = TexZeroSecondaryMaskPolicy.BakeToShader;
        public TexZeroEmissionPolicy DefaultEmissionPolicy = TexZeroEmissionPolicy.BakeToShader;
        public TexZeroNormalPolicy DefaultNormalPolicy = TexZeroNormalPolicy.BakeToPackedNormal;
        public bool FoldConstantSecondarySlots = true;

        [Header("Protection & High-Fidelity Options")]
        [Tooltip("Protect FX/Gesture/Action Animator material swaps, UV animations, and animated properties.")]
        public bool RespectAnimatorGuards = true;
        [Tooltip("Phase 15/16: Automatically skip materials with active unsupported special lilToon features (Parallax, Anisotropy, EmissionGradation, ShadowLUT, Dither, DistanceFade, IDMask, UDIMDiscard, MatCapCustomNormal) to prevent gimmick breakage. AudioLink, Dissolve, and Glitter are natively supported.")]
        public bool ProtectUnsupportedLilToonFeatures = true;
        [Tooltip("In PracticalAuto / HighCompression profiles, automatically keep _MainTex on delicate face/eye materials.")]
        public bool ProtectDelicatePartsInAuto = false;
        public string[] DelicatePartKeywords = { "face", "eye", "iris", "lash", "brow", "mouth", "cheek", "option" };
        [Tooltip("Tightly crop unused UV atlas margins to boost effective BlockBC1/VQ-BC1/Adaptive1024 resolution.")]
        public bool EnableActiveUvCrop = true;

        [Header("Auto Mode Thresholds")]
        [Range(0.001f, 0.1f)] public float SolidMaxAbsError = 0.018f;
        [Range(0.001f, 0.05f)] public float SolidMaxStdDev = 0.008f;
        [Range(0.01f, 0.3f)] public float KeepTextureMinHighFreq = 0.135f;
        public bool AllowBlockShadersInAuto = true;
        public bool AllowPackedPaletteInAuto = true;
        public bool AllowVertexColorInAuto = true;

        [Header("Fallback & Pre-Baked Cache")]
        [Tooltip("Used when a pre-baked Block/Adaptive shader is selected but not yet in cache.")]
        public TexZeroMode PackedPaletteMissingFallback = TexZeroMode.Parametric2DGS;
        public TexZeroBakedShaderCache BakedShaderCache;
        public string PreBakeOutputFolder = "Assets/TexZeroCache";

        [Header("Per-Material Overrides")]
        public List<TexZeroMaterialRule> MaterialRules = new List<TexZeroMaterialRule>();

        public TexZeroBlockFilter ResolveBlockFilter(TexZeroMaterialRule rule)
        {
            if (rule != null && rule.OverrideBlockFilter)
                return rule.BlockFilter;
            return DefaultBlockFilter;
        }

        public bool ResolveUvRepack(TexZeroMaterialRule rule)
        {
            if (rule != null && rule.OverrideUvRepack)
                return rule.EnableUvRepack;
            return EnableImportanceUvRepack;
        }

        public bool ResolveAntiMosaic(TexZeroMaterialRule rule, out float strength)
        {
            if (rule != null && rule.OverrideAntiMosaic)
            {
                strength = rule.EnableAntiMosaic ? Mathf.Clamp01(rule.AntiMosaicStrength) : 0f;
                return rule.EnableAntiMosaic;
            }
            strength = EnableAntiMosaic ? Mathf.Clamp01(AntiMosaicStrength) : 0f;
            return EnableAntiMosaic;
        }

        public TexZeroSuperResMode ResolveSuperRes(TexZeroMaterialRule rule, out float strength)
        {
            if (rule != null && rule.OverrideSuperRes)
            {
                strength = rule.SuperResMode != TexZeroSuperResMode.Off ? Mathf.Clamp01(rule.SuperResStrength) : 0f;
                return rule.SuperResMode;
            }
            strength = SuperResMode != TexZeroSuperResMode.Off ? Mathf.Clamp01(SuperResStrength) : 0f;
            return SuperResMode;
        }

        public float ResolveMicroNormalStrength(TexZeroMaterialRule rule)
        {
            if (rule != null && rule.OverrideMicroNormal)
                return Mathf.Clamp01(rule.MicroNormalStrength);
            return Mathf.Clamp01(MicroNormalStrength);
        }

        public TexZeroGpuPerfTier ResolveGpuPerfTier(TexZeroMaterialRule rule)
        {
            if (rule != null && rule.OverrideGpuPerfTier)
                return rule.GpuPerfTier;
            return GpuPerfTier;
        }

        public bool ResolveProceduralDetailFastApprox(TexZeroMaterialRule rule)
        {
            if (rule != null && rule.OverrideProceduralDetailFastApprox)
                return rule.ProceduralDetailFastApprox;
            return ProceduralDetailFastApprox;
        }

        public bool ResolveCrispColorBoundary(TexZeroMaterialRule rule, out float strength, out float threshold)
        {
            if (rule != null && rule.OverrideCrispColorBoundary)
            {
                strength = rule.EnableCrispColorBoundary ? Mathf.Clamp01(rule.CrispEdgeStrength) : 0f;
                threshold = Mathf.Clamp(rule.CrispEdgeThreshold, 0.02f, 0.50f);
                return rule.EnableCrispColorBoundary;
            }
            strength = EnableCrispColorBoundary ? Mathf.Clamp01(CrispEdgeStrength) : 0f;
            threshold = Mathf.Clamp(CrispEdgeThreshold, 0.02f, 0.50f);
            return EnableCrispColorBoundary;
        }

        public TexZeroCrispBoundaryVersion ResolveCrispBoundaryVersion(TexZeroMaterialRule rule)
        {
            if (rule != null && rule.OverrideCrispColorBoundary)
                return rule.CrispBoundaryVersion;
            return CrispBoundaryVersion;
        }

        public TexZeroTex2DTargetResolution ResolveTex2DTargetResolution(TexZeroMaterialRule rule)
        {
            if (rule != null && rule.OverrideTex2DTargetResolution)
                return rule.Tex2DTargetResolution;
            return DefaultTex2DCrispTargetRes;
        }

        public bool ResolveTex2DCrispDownscaleSecondaries(TexZeroMaterialRule rule)
        {
            if (rule != null && rule.OverrideTex2DDownscaleSecondaries)
                return rule.DownscaleSecondarySlotsInTex2DCrispEdge;
            return DownscaleSecondarySlotsInTex2DCrispEdge;
        }

        public TexZeroTex2DTargetResolution ResolveHybridFocalTex2DResolution(TexZeroMaterialRule rule)
        {
            if (rule != null && rule.OverrideTex2DTargetResolution)
                return rule.Tex2DTargetResolution;
            return HybridFocalTex2DResolution;
        }

        public TexZeroDataTexBudget ResolveDataTexBudget(TexZeroMaterialRule rule)
        {
            if (rule != null && rule.OverrideDataTexBudget)
                return rule.DataTexBudget;
            return DataTexBudget;
        }

        public TexZeroMaxSourceResolution ResolveDataTexMaxSourceResolution(TexZeroMaterialRule rule)
        {
            if (rule != null && rule.OverrideDataTexMaxSourceResolution)
                return rule.DataTexMaxSourceResolution;
            return DataTexMaxSourceResolution;
        }

        public TexZeroProceduralDetailMode ResolveProceduralDetail(
            TexZeroMaterialRule rule,
            Material mat,
            Texture2D mainTex,
            out float strength,
            out string reason)
        {
            TexZeroProceduralDetailMode requested = (rule != null && rule.OverrideProceduralDetail)
                ? rule.ProceduralDetailMode
                : ProceduralDetailMode;
            float rawStr = (rule != null && rule.OverrideProceduralDetail)
                ? Mathf.Clamp01(rule.ProceduralDetailStrength)
                : Mathf.Clamp01(ProceduralDetailStrength);

            string matName = mat != null ? (mat.name ?? string.Empty) : string.Empty;
            string texName = mainTex != null ? (mainTex.name ?? string.Empty) : string.Empty;
            TexZeroProceduralDetailMode eff = ProceduralMicroDetailAnalyzer.ResolveModeForMaterial(
                requested, matName, texName, out reason);
            strength = eff != TexZeroProceduralDetailMode.Off ? rawStr : 0f;
            return eff;
        }

        public ResolvedProfilePolicies ResolveProfilePolicies()
        {
            return TexZeroGuardPolicy.ResolveProfile(
                OptimizationProfile,
                ProtectDelicatePartsInAuto,
                DefaultSecondaryMaskPolicy,
                DefaultEmissionPolicy,
                DefaultNormalPolicy,
                EnableActiveUvCrop);
        }

        public void ResolveSecondaryPoliciesForMaterial(
            TexZeroMaterialRule rule,
            out TexZeroSecondaryMaskPolicy maskPolicy,
            out TexZeroEmissionPolicy emissionPolicy,
            out TexZeroNormalPolicy normalPolicy)
        {
            if (rule != null && rule.OverrideSecondaryPolicies)
            {
                maskPolicy = rule.SecondaryMaskPolicy;
                emissionPolicy = rule.EmissionPolicy;
                normalPolicy = rule.NormalPolicy;
                return;
            }

            ResolvedProfilePolicies profile = ResolveProfilePolicies();
            maskPolicy = profile.SecondaryMaskPolicy;
            emissionPolicy = profile.EmissionPolicy;
            normalPolicy = profile.NormalPolicy;

            bool allowFold = rule != null ? rule.FoldConstantSecondarySlots : FoldConstantSecondarySlots;
            if (!allowFold && maskPolicy == TexZeroSecondaryMaskPolicy.FoldConstantOnly)
                maskPolicy = TexZeroSecondaryMaskPolicy.KeepTexture;
        }

        public bool IsDelicateProtectedMaterial(Material mat, Texture2D mainTex)
        {
            ResolvedProfilePolicies profile = ResolveProfilePolicies();
            if (!profile.ProtectDelicateParts || DelicatePartKeywords == null) return false;

            string matName = mat != null ? (mat.name ?? string.Empty) : string.Empty;
            string texName = mainTex != null ? (mainTex.name ?? string.Empty) : string.Empty;
            for (int i = 0; i < DelicatePartKeywords.Length; i++)
            {
                string kw = DelicatePartKeywords[i];
                if (string.IsNullOrEmpty(kw)) continue;
                if (matName.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    texName.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        public AutoThresholds BuildAutoThresholds()
        {
            bool extreme = OptimizationProfile == TexZeroOptimizationProfile.ExtremeZeroTex;
            bool highComp = OptimizationProfile == TexZeroOptimizationProfile.HighCompression;
            return new AutoThresholds
            {
                SolidMaxAbsError = SolidMaxAbsError,
                SolidMaxStdDev = SolidMaxStdDev,
                KeepMinHighFreqEnergy = (extreme || highComp) ? 999f : KeepTextureMinHighFreq,
                AllowBlockShadersInAuto = AllowBlockShadersInAuto,
                AllowPackedPaletteInAuto = AllowPackedPaletteInAuto,
                AllowVertexColorInAuto = AllowVertexColorInAuto
            };
        }

        public TexZeroMaterialRule FindRuleForMaterial(Material mat)
        {
            if (mat == null || MaterialRules == null) return null;
            for (int i = 0; i < MaterialRules.Count; i++)
            {
                if (MaterialRules[i] != null && MaterialRules[i].TargetMaterial == mat)
                    return MaterialRules[i];
            }
            return null;
        }

        public TexZeroMaterialRule GetOrCreateRule(Material mat)
        {
            TexZeroMaterialRule existing = FindRuleForMaterial(mat);
            if (existing != null) return existing;
            if (MaterialRules == null) MaterialRules = new List<TexZeroMaterialRule>();
            ResolvedProfilePolicies profile = ResolveProfilePolicies();
            var created = new TexZeroMaterialRule
            {
                TargetMaterial = mat,
                MainTexMode = DefaultMainTexMode,
                PaletteFilter = DefaultPaletteFilter,
                FoldConstantSecondarySlots = FoldConstantSecondarySlots,
                SecondaryMaskPolicy = profile.SecondaryMaskPolicy,
                EmissionPolicy = profile.EmissionPolicy,
                NormalPolicy = profile.NormalPolicy,
                DctPreset = DefaultDctPreset,
                OverrideBlockFilter = false,
                BlockFilter = DefaultBlockFilter,
                OverrideUvRepack = false,
                EnableUvRepack = EnableImportanceUvRepack,
                OverrideAntiMosaic = false,
                EnableAntiMosaic = EnableAntiMosaic,
                AntiMosaicStrength = AntiMosaicStrength,
                OverrideSuperRes = false,
                SuperResMode = SuperResMode,
                SuperResStrength = SuperResStrength,
                OverrideMicroNormal = false,
                MicroNormalStrength = MicroNormalStrength > 0.001f ? MicroNormalStrength : 0.35f,
                OverrideProceduralDetail = false,
                ProceduralDetailMode = ProceduralDetailMode,
                ProceduralDetailStrength = ProceduralDetailStrength,
                OverrideGpuPerfTier = false,
                GpuPerfTier = GpuPerfTier,
                OverrideProceduralDetailFastApprox = false,
                ProceduralDetailFastApprox = ProceduralDetailFastApprox,
                OverrideCrispColorBoundary = false,
                EnableCrispColorBoundary = EnableCrispColorBoundary,
                CrispBoundaryVersion = CrispBoundaryVersion,
                CrispEdgeStrength = CrispEdgeStrength,
                CrispEdgeThreshold = CrispEdgeThreshold,
                OverrideTex2DTargetResolution = false,
                Tex2DTargetResolution = DefaultTex2DCrispTargetRes,
                OverrideTex2DDownscaleSecondaries = false,
                DownscaleSecondarySlotsInTex2DCrispEdge = DownscaleSecondarySlotsInTex2DCrispEdge,
                OverrideDataTexBudget = false,
                DataTexBudget = DataTexBudget,
                OverrideDataTexMaxSourceResolution = false,
                DataTexMaxSourceResolution = DataTexMaxSourceResolution
            };
            MaterialRules.Add(created);
            return created;
        }

        /// <summary>
        /// Phase 22: Detects which of the 4 curated quick presets matches the current global optimizer configuration.
        /// </summary>
        public TexZeroQuickPreset DetectActiveQuickPreset()
        {
            if (DefaultMainTexMode == TexZeroMode.AutoHybridDataTex &&
                OptimizationProfile == TexZeroOptimizationProfile.ExtremeZeroTex &&
                DataTexBudget == TexZeroDataTexBudget.Budget512KB &&
                DataTexMaxSourceResolution == TexZeroMaxSourceResolution.Max2048 &&
                RuntimeLodOptimization &&
                EnableImportanceUvRepack)
            {
                return TexZeroQuickPreset.RecommendedHighQuality;
            }
            if (DefaultMainTexMode == TexZeroMode.AutoHybridDataTex &&
                OptimizationProfile == TexZeroOptimizationProfile.ExtremeZeroTex &&
                DataTexBudget == TexZeroDataTexBudget.Budget128KB &&
                DataTexMaxSourceResolution == TexZeroMaxSourceResolution.Max1024 &&
                RuntimeLodOptimization)
            {
                return TexZeroQuickPreset.BalancedUltraLight;
            }
            if (DefaultMainTexMode == TexZeroMode.AutoHybridZeroTex &&
                OptimizationProfile == TexZeroOptimizationProfile.ExtremeZeroTex)
            {
                return TexZeroQuickPreset.ExtremeZeroTexBaked;
            }
            if (DefaultMainTexMode == TexZeroMode.Tex2DCrispEdge &&
                DefaultTex2DCrispTargetRes == TexZeroTex2DTargetResolution.Max512 &&
                EnableCrispColorBoundary &&
                CrispBoundaryVersion == TexZeroCrispBoundaryVersion.V2_DualDiagLineart &&
                DownscaleSecondarySlotsInTex2DCrispEdge)
            {
                return TexZeroQuickPreset.Tex2DCrispEdge512;
            }
            return TexZeroQuickPreset.Custom;
        }

        /// <summary>
        /// Phase 22: Applies one of the 4 curated quick presets cleanly and resets per-material preset overrides
        /// while preserving user guard/protection flags.
        /// </summary>
        public void ApplyQuickPreset(TexZeroQuickPreset preset)
        {
            if (preset == TexZeroQuickPreset.Custom) return;

            switch (preset)
            {
                case TexZeroQuickPreset.RecommendedHighQuality:
                    ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                    DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
                    DataTexBudget = TexZeroDataTexBudget.Budget512KB;
                    DataTexMaxSourceResolution = TexZeroMaxSourceResolution.Max2048;
                    EncodingBackend = TexZeroEncodingBackend.Auto;
                    RuntimeLodOptimization = true;
                    DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
                    EnableImportanceUvRepack = true;
                    UvRepackChannelMode = TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures;
                    GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
                    EnableCrispColorBoundary = true;
                    CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
                    CrispEdgeStrength = 0.85f;
                    CrispEdgeThreshold = 0.12f;
                    SuperResMode = TexZeroSuperResMode.Off;
                    MicroNormalStrength = 0f;
                    ProceduralDetailMode = TexZeroProceduralDetailMode.Off;
                    ProceduralDetailFastApprox = true;
                    break;

                case TexZeroQuickPreset.BalancedUltraLight:
                    ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                    DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
                    DataTexBudget = TexZeroDataTexBudget.Budget128KB;
                    DataTexMaxSourceResolution = TexZeroMaxSourceResolution.Max1024;
                    EncodingBackend = TexZeroEncodingBackend.Auto;
                    RuntimeLodOptimization = true;
                    DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
                    EnableImportanceUvRepack = true;
                    UvRepackChannelMode = TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures;
                    GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
                    EnableCrispColorBoundary = true;
                    CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
                    CrispEdgeStrength = 0.85f;
                    CrispEdgeThreshold = 0.12f;
                    SuperResMode = TexZeroSuperResMode.Off;
                    MicroNormalStrength = 0f;
                    ProceduralDetailMode = TexZeroProceduralDetailMode.Off;
                    ProceduralDetailFastApprox = true;
                    break;

                case TexZeroQuickPreset.ExtremeZeroTexBaked:
                    ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                    DefaultMainTexMode = TexZeroMode.AutoHybridZeroTex;
                    DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
                    EnableImportanceUvRepack = true;
                    UvRepackChannelMode = TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures;
                    GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
                    EnableCrispColorBoundary = true;
                    CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
                    CrispEdgeStrength = 0.85f;
                    CrispEdgeThreshold = 0.12f;
                    ProceduralDetailFastApprox = true;
                    break;

                case TexZeroQuickPreset.Tex2DCrispEdge512:
                    ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.PracticalAuto);
                    DefaultMainTexMode = TexZeroMode.Tex2DCrispEdge;
                    DefaultTex2DCrispTargetRes = TexZeroTex2DTargetResolution.Max512;
                    DownscaleSecondarySlotsInTex2DCrispEdge = true;
                    EnableCrispColorBoundary = true;
                    CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
                    CrispEdgeStrength = 0.85f;
                    CrispEdgeThreshold = 0.12f;
                    SuperResMode = TexZeroSuperResMode.Off;
                    MicroNormalStrength = 0f;
                    ProceduralDetailMode = TexZeroProceduralDetailMode.Off;
                    break;
            }

            if (MaterialRules != null)
            {
                for (int i = 0; i < MaterialRules.Count; i++)
                {
                    TexZeroMaterialRule r = MaterialRules[i];
                    if (r == null) continue;
                    r.MainTexMode = DefaultMainTexMode;
                    r.OverrideDataTexBudget = false;
                    r.DataTexBudget = DataTexBudget;
                    r.OverrideDataTexMaxSourceResolution = false;
                    r.DataTexMaxSourceResolution = DataTexMaxSourceResolution;
                    r.OverrideTex2DTargetResolution = false;
                    r.Tex2DTargetResolution = DefaultTex2DCrispTargetRes;
                    r.OverrideTex2DDownscaleSecondaries = false;
                    r.DownscaleSecondarySlotsInTex2DCrispEdge = DownscaleSecondarySlotsInTex2DCrispEdge;
                    r.OverrideGpuPerfTier = false;
                    r.OverrideCrispColorBoundary = false;
                }
            }
        }

        public void ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile profile)
        {
            OptimizationProfile = profile;
            ResolvedProfilePolicies p = TexZeroGuardPolicy.ResolveProfile(
                profile, true,
                TexZeroSecondaryMaskPolicy.FoldConstantOnly,
                TexZeroEmissionPolicy.KeepTexture,
                TexZeroNormalPolicy.KeepTexture,
                EnableActiveUvCrop);
            ProtectDelicatePartsInAuto = p.ProtectDelicateParts;
            DefaultSecondaryMaskPolicy = p.SecondaryMaskPolicy;
            DefaultEmissionPolicy = p.EmissionPolicy;
            DefaultNormalPolicy = p.NormalPolicy;
        }
    }
}
