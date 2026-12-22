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
        public List<TexZeroSlotRule> ExtraSlotOverrides = new List<TexZeroSlotRule>();
    }

    /// <summary>
    /// Attach one TexZeroAvatarOptimizer to an avatar root to non-destructively replace eligible lilToon
    /// textures with shader-encoded representations during NDMF build.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TexZero/TexZero Avatar Optimizer")]
    public sealed class TexZeroAvatarOptimizer : MonoBehaviour, INDMFEditorOnly
    {
        [Header("Global Defaults")]
        public TexZeroOptimizationProfile OptimizationProfile = TexZeroOptimizationProfile.PracticalAuto;
        public TexZeroMode DefaultMainTexMode = TexZeroMode.Auto;
        public TexZeroQualityPreset QualityPreset = TexZeroQualityPreset.Balanced;
        public TexZeroPaletteFilterMode DefaultPaletteFilter = TexZeroPaletteFilterMode.Auto;
        public bool FoldConstantSecondarySlots = true;
        [Tooltip("In PracticalAuto profile, automatically keep textures on delicate face/eye materials.")]
        public bool ProtectDelicatePartsInAuto = true;
        public string[] DelicatePartKeywords = { "face", "eye", "iris", "lash", "brow", "mouth", "cheek", "option" };

        [Header("Auto Mode Thresholds")]
        [Range(0.001f, 0.1f)] public float SolidMaxAbsError = 0.018f;
        [Range(0.001f, 0.05f)] public float SolidMaxStdDev = 0.008f;
        [Range(0.01f, 0.3f)] public float KeepTextureMinHighFreq = 0.135f;
        public bool AllowPackedPaletteInAuto = true;
        public bool AllowVertexColorInAuto = true;

        [Header("Fallback & Pre-Baked Cache")]
        [Tooltip("Used when PackedPaletteShader is selected but no pre-baked shader exists in cache.")]
        public TexZeroMode PackedPaletteMissingFallback = TexZeroMode.Parametric2DGS;
        public TexZeroBakedShaderCache BakedShaderCache;
        public string PreBakeOutputFolder = "Assets/TexZeroCache";

        [Header("Per-Material Overrides")]
        public List<TexZeroMaterialRule> MaterialRules = new List<TexZeroMaterialRule>();

        public bool IsDelicateProtectedMaterial(Material mat, Texture2D mainTex)
        {
            if (OptimizationProfile == TexZeroOptimizationProfile.AggressiveZeroTex) return false;
            if (!ProtectDelicatePartsInAuto || DelicatePartKeywords == null) return false;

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
            bool aggressive = OptimizationProfile == TexZeroOptimizationProfile.AggressiveZeroTex;
            return new AutoThresholds
            {
                SolidMaxAbsError = SolidMaxAbsError,
                SolidMaxStdDev = SolidMaxStdDev,
                KeepMinHighFreqEnergy = aggressive ? 999f : KeepTextureMinHighFreq,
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
            var created = new TexZeroMaterialRule
            {
                TargetMaterial = mat,
                MainTexMode = DefaultMainTexMode,
                FoldConstantSecondarySlots = FoldConstantSecondarySlots
            };
            MaterialRules.Add(created);
            return created;
        }
    }
}
