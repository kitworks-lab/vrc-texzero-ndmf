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
        public bool PackedPaletteBilinear = false;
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
        public TexZeroMode DefaultMainTexMode = TexZeroMode.Auto;
        public TexZeroQualityPreset QualityPreset = TexZeroQualityPreset.Balanced;
        public bool FoldConstantSecondarySlots = true;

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

        public AutoThresholds BuildAutoThresholds()
        {
            return new AutoThresholds
            {
                SolidMaxAbsError = SolidMaxAbsError,
                SolidMaxStdDev = SolidMaxStdDev,
                KeepMinHighFreqEnergy = KeepTextureMinHighFreq,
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
