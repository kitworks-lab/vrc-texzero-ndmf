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

        // Phase 4: Mode-specific inline options (BlockDCT & VectorSDF)
        public TexZeroDctPreset DctPreset = TexZeroDctPreset.Dct256_2bpp;
        public TexZeroVectorSdfMode VectorSdfMode = TexZeroVectorSdfMode.SmoothBaseHybrid;
        [Range(4, 24)] public int VectorSdfPaletteColors = 16;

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
        public TexZeroOptimizationProfile OptimizationProfile = TexZeroOptimizationProfile.PracticalAuto;
        public TexZeroMode DefaultMainTexMode = TexZeroMode.Auto;
        public TexZeroQualityPreset QualityPreset = TexZeroQualityPreset.Balanced;
        public TexZeroPaletteFilterMode DefaultPaletteFilter = TexZeroPaletteFilterMode.Auto;
        public TexZeroDctPreset DefaultDctPreset = TexZeroDctPreset.Dct256_2bpp;
        public TexZeroVectorSdfMode DefaultVectorSdfMode = TexZeroVectorSdfMode.SmoothBaseHybrid;
        [Range(4, 24)] public int DefaultVectorSdfPaletteColors = 16;
        [Tooltip("Strip unused VRChat-avatar shader variants (lightmaps, fog, instancing, meta) via IPreprocessShaders on build.")]
        public bool StripUnusedShaderVariantsOnBuild = true;

        [Header("Secondary Texture Policies (Custom Profile / Fallback)")]
        public TexZeroSecondaryMaskPolicy DefaultSecondaryMaskPolicy = TexZeroSecondaryMaskPolicy.FoldConstantOnly;
        public TexZeroEmissionPolicy DefaultEmissionPolicy = TexZeroEmissionPolicy.KeepTexture;
        public TexZeroNormalPolicy DefaultNormalPolicy = TexZeroNormalPolicy.KeepTexture;
        public bool FoldConstantSecondarySlots = true;

        [Header("Protection & High-Fidelity Options")]
        [Tooltip("Protect FX/Gesture/Action Animator material swaps, UV animations, and animated properties.")]
        public bool RespectAnimatorGuards = true;
        [Tooltip("In PracticalAuto / HighCompression profiles, automatically keep _MainTex on delicate face/eye materials.")]
        public bool ProtectDelicatePartsInAuto = true;
        public string[] DelicatePartKeywords = { "face", "eye", "iris", "lash", "brow", "mouth", "cheek", "option" };
        [Tooltip("Tightly crop unused UV atlas margins to boost effective BlockBC1/VQ-BC1 resolution.")]
        public bool EnableActiveUvCrop = true;

        [Header("Auto Mode Thresholds")]
        [Range(0.001f, 0.1f)] public float SolidMaxAbsError = 0.018f;
        [Range(0.001f, 0.05f)] public float SolidMaxStdDev = 0.008f;
        [Range(0.01f, 0.3f)] public float KeepTextureMinHighFreq = 0.135f;
        public bool AllowBlockShadersInAuto = true;
        public bool AllowPackedPaletteInAuto = true;
        public bool AllowVertexColorInAuto = true;

        [Header("Fallback & Pre-Baked Cache")]
        [Tooltip("Used when a pre-baked BlockBC1/VQ-BC1/PackedPalette shader is selected but not yet in cache.")]
        public TexZeroMode PackedPaletteMissingFallback = TexZeroMode.Parametric2DGS;
        public TexZeroBakedShaderCache BakedShaderCache;
        public string PreBakeOutputFolder = "Assets/TexZeroCache";

        [Header("Per-Material Overrides")]
        public List<TexZeroMaterialRule> MaterialRules = new List<TexZeroMaterialRule>();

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

            // Legacy compatibility: if FoldConstantSecondarySlots was explicitly disabled in Custom/rule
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
                VectorSdfMode = DefaultVectorSdfMode,
                VectorSdfPaletteColors = DefaultVectorSdfPaletteColors
            };
            MaterialRules.Add(created);
            return created;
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
