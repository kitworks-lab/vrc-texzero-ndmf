using System;
using System.Collections.Generic;

namespace KitWorks.TexZero.Core
{
    public sealed class TexZeroMaterialGuardInfo
    {
        public bool HasMaterialSwap;
        public bool HasMainTexUvAnimation;
        public bool HasEmissionUvAnimation;
        public readonly HashSet<string> AnimatedProperties = new HashSet<string>(StringComparer.Ordinal);
        public readonly List<string> TriggerClips = new List<string>();
        public readonly List<string> Reasons = new List<string>();

        public bool HasAnyGuard =>
            HasMaterialSwap || HasMainTexUvAnimation || HasEmissionUvAnimation || AnimatedProperties.Count > 0;

        public void AddClip(string clipName)
        {
            if (!string.IsNullOrEmpty(clipName) && !TriggerClips.Contains(clipName))
                TriggerClips.Add(clipName);
        }

        public void AddReason(string reason)
        {
            if (!string.IsNullOrEmpty(reason) && !Reasons.Contains(reason))
                Reasons.Add(reason);
        }

        public bool IsPropertyAnimated(string shaderPropertyName)
        {
            if (string.IsNullOrEmpty(shaderPropertyName)) return false;
            if (AnimatedProperties.Contains(shaderPropertyName)) return true;
            // Color curves in Unity AnimationClip appear as "_Color.r", "_Color.g", "_Color.b", "_Color.a"
            if (AnimatedProperties.Contains(shaderPropertyName + ".r") ||
                AnimatedProperties.Contains(shaderPropertyName + ".g") ||
                AnimatedProperties.Contains(shaderPropertyName + ".b") ||
                AnimatedProperties.Contains(shaderPropertyName + ".a"))
                return true;
            return false;
        }

        public bool IsUvAnimatedForSlot(string texPropertyName)
        {
            if (string.IsNullOrEmpty(texPropertyName)) return false;
            if (texPropertyName == "_MainTex" && HasMainTexUvAnimation) return true;
            if (texPropertyName == "_EmissionMap" && HasEmissionUvAnimation) return true;
            string st = texPropertyName + "_ST";
            string sr = texPropertyName + "_ScrollRotate";
            return AnimatedProperties.Contains(st) ||
                   AnimatedProperties.Contains(st + ".x") ||
                   AnimatedProperties.Contains(st + ".y") ||
                   AnimatedProperties.Contains(st + ".z") ||
                   AnimatedProperties.Contains(st + ".w") ||
                   AnimatedProperties.Contains(sr) ||
                   AnimatedProperties.Contains(sr + ".x") ||
                   AnimatedProperties.Contains(sr + ".y") ||
                   AnimatedProperties.Contains(sr + ".z") ||
                   AnimatedProperties.Contains(sr + ".w");
        }

        public string BuildSummaryLabel()
        {
            if (!HasAnyGuard) return string.Empty;
            string clips = TriggerClips.Count > 0 ? string.Join(", ", TriggerClips) : "Animator";
            string details = Reasons.Count > 0 ? string.Join("; ", Reasons) : string.Join(", ", AnimatedProperties);
            return $"Animator Guard [{clips}]: {details}";
        }
    }

    public sealed class ResolvedProfilePolicies
    {
        public bool ProtectDelicateParts;
        public TexZeroSecondaryMaskPolicy SecondaryMaskPolicy;
        public TexZeroEmissionPolicy EmissionPolicy;
        public TexZeroNormalPolicy NormalPolicy;
        public bool PreferHighFidelityBlockShaders;
        public bool EnableActiveUvCrop;
    }

    /// <summary>
    /// Pure-C# Animator Guard evaluation & Optimization Profile policy resolver (testable in dotnet test).
    /// </summary>
    public static class TexZeroGuardPolicy
    {
        /// <summary>
        /// Classifies a Unity EditorCurveBinding propertyName (e.g. "m_Materials.Array.data[0]", "material._Color.r", "material._MainTex_ST.z")
        /// and records the corresponding guard constraints into <paramref name="info"/>.
        /// </summary>
        public static void RecordAnimatedBinding(TexZeroMaterialGuardInfo info, string clipName, string bindingPropertyName, bool isObjectReferenceCurve)
        {
            if (info == null || string.IsNullOrEmpty(bindingPropertyName)) return;

            if (isObjectReferenceCurve && bindingPropertyName.StartsWith("m_Materials.Array.data[", StringComparison.Ordinal))
            {
                info.HasMaterialSwap = true;
                info.AddClip(clipName);
                info.AddReason("Material swap (" + bindingPropertyName + ")");
                return;
            }

            if (!bindingPropertyName.StartsWith("material.", StringComparison.Ordinal))
                return;

            string rawProp = bindingPropertyName.Substring("material.".Length);
            if (string.IsNullOrEmpty(rawProp)) return;

            info.AnimatedProperties.Add(rawProp);
            int dot = rawProp.IndexOf('.');
            string baseProp = dot > 0 ? rawProp.Substring(0, dot) : rawProp;
            info.AnimatedProperties.Add(baseProp);
            info.AddClip(clipName);

            if (baseProp == "_MainTex_ST" || baseProp == "_MainTex_ScrollRotate")
            {
                info.HasMainTexUvAnimation = true;
                info.AddReason("MainTex UV anim (" + baseProp + ")");
            }
            else if (baseProp == "_EmissionMap_ST" || baseProp == "_EmissionMap_ScrollRotate" ||
                     baseProp == "_EmissionBlendMask_ST" || baseProp == "_EmissionBlendMask_ScrollRotate")
            {
                info.HasEmissionUvAnimation = true;
                info.AddReason("Emission UV anim (" + baseProp + ")");
            }
            else if (baseProp == "_Color" || baseProp == "_EmissionColor" || baseProp == "_ShadowColor" ||
                     baseProp == "_UseBumpMap" || baseProp == "_UseBump2ndMap" || baseProp == "_BumpScale" ||
                     baseProp == "_UseEmission" || baseProp == "_UseEmission2nd" || baseProp == "_EmissionBlend" ||
                     baseProp == "_MatCapBlend" || baseProp == "_ShadowStrength" || baseProp == "_RimColor" ||
                     baseProp == "_OutlineWidth" || baseProp == "_OutlineColor" || baseProp == "_AlphaMaskMode" ||
                     baseProp == "_AlphaMaskValue" || baseProp == "_AlphaMaskScale")
            {
                info.AddReason("Animated prop (" + baseProp + ")");
            }
        }

        /// <summary>
        /// Evaluates how Animator Guard constrains the requested main texture mode.
        /// - Material swap -> forces KeepTexture (protecting runtime material switch).
        /// - MainTex UV animation -> forbids VertexColorBake (incompatible with UV scrolling/offset) and disables Active-UV Crop.
        /// - Animated _Color -> SAFE for all TexZero modes because TexZero keeps _TZ_SolidColor separate and multiplies fd.col *= _Color!
        /// </summary>
        public static TexZeroMode ApplyMainTexGuard(
            TexZeroMode candidateMode,
            TexZeroMaterialGuardInfo guard,
            bool respectGuards,
            out bool disableActiveUvCrop,
            out string guardNote)
        {
            disableActiveUvCrop = false;
            guardNote = null;
            if (!respectGuards || guard == null || !guard.HasAnyGuard)
                return candidateMode;

            if (guard.HasMaterialSwap)
            {
                disableActiveUvCrop = true;
                guardNote = "Protected by Animator Guard: Material swap detected";
                return TexZeroMode.KeepTexture;
            }

            if (guard.HasMainTexUvAnimation)
            {
                disableActiveUvCrop = true;
                if (candidateMode == TexZeroMode.VertexColorBake)
                {
                    guardNote = "Animator Guard avoided VertexColorBake due to _MainTex UV animation (using KeepTexture)";
                    return TexZeroMode.KeepTexture;
                }
                guardNote = "Animator Guard disabled Active-UV Crop due to _MainTex UV animation";
            }

            return candidateMode;
        }

        /// <summary>
        /// Checks whether a secondary texture slot may be folded/reduced/stripped when its paired property is animated.
        /// </summary>
        public static bool CanModifyPairedProperty(TexZeroMaterialGuardInfo guard, bool respectGuards, string pairedPropertyName)
        {
            if (!respectGuards || guard == null) return true;
            if (guard.HasMaterialSwap) return false;
            return !guard.IsPropertyAnimated(pairedPropertyName);
        }

        public static bool CanStripFeatureToggle(TexZeroMaterialGuardInfo guard, bool respectGuards, string togglePropertyName, string strengthOrColorPropertyName)
        {
            if (!respectGuards || guard == null) return true;
            if (guard.HasMaterialSwap) return false;
            if (guard.IsPropertyAnimated(togglePropertyName)) return false;
            if (!string.IsNullOrEmpty(strengthOrColorPropertyName) && guard.IsPropertyAnimated(strengthOrColorPropertyName)) return false;
            return true;
        }

        /// <summary>
        /// Resolves default policies for the 3 built-in optimization profiles:
        /// - PracticalAuto: protects face/eyes, keeps normals & important emission, folds constant masks, high-fidelity BC1/VQ-BC1 for outfit/hair/body.
        /// - HighCompression: protects face only, bakes/reduces secondary masks, bakes or strips outfit/hair normals (~60-75% VRAM drop).
        /// - ExtremeZeroTex: targets 0.00 MB / 0 Unique Textures across ALL slots (MainTex + Masks + Emission + Normals).
        /// </summary>
        public static ResolvedProfilePolicies ResolveProfile(
            TexZeroOptimizationProfile profile,
            bool customProtectDelicate,
            TexZeroSecondaryMaskPolicy customMaskPolicy,
            TexZeroEmissionPolicy customEmissionPolicy,
            TexZeroNormalPolicy customNormalPolicy,
            bool customEnableActiveUvCrop)
        {
            switch (profile)
            {
                case TexZeroOptimizationProfile.PracticalAuto:
                    return new ResolvedProfilePolicies
                    {
                        ProtectDelicateParts = customProtectDelicate,
                        SecondaryMaskPolicy = TexZeroSecondaryMaskPolicy.FoldConstantOnly,
                        EmissionPolicy = TexZeroEmissionPolicy.KeepTexture,
                        NormalPolicy = TexZeroNormalPolicy.KeepTexture,
                        PreferHighFidelityBlockShaders = true,
                        EnableActiveUvCrop = customEnableActiveUvCrop
                    };

                case TexZeroOptimizationProfile.HighCompression:
                    return new ResolvedProfilePolicies
                    {
                        ProtectDelicateParts = true,
                        SecondaryMaskPolicy = TexZeroSecondaryMaskPolicy.BakeToShader,
                        EmissionPolicy = TexZeroEmissionPolicy.KeepTexture,
                        NormalPolicy = TexZeroNormalPolicy.BakeToPackedNormal,
                        PreferHighFidelityBlockShaders = true,
                        EnableActiveUvCrop = customEnableActiveUvCrop
                    };

                case TexZeroOptimizationProfile.ExtremeZeroTex:
                    return new ResolvedProfilePolicies
                    {
                        ProtectDelicateParts = false,
                        SecondaryMaskPolicy = TexZeroSecondaryMaskPolicy.BakeToShader,
                        EmissionPolicy = TexZeroEmissionPolicy.BakeToShader,
                        NormalPolicy = TexZeroNormalPolicy.BakeToPackedNormal,
                        PreferHighFidelityBlockShaders = true,
                        EnableActiveUvCrop = customEnableActiveUvCrop
                    };

                case TexZeroOptimizationProfile.Custom:
                default:
                    return new ResolvedProfilePolicies
                    {
                        ProtectDelicateParts = customProtectDelicate,
                        SecondaryMaskPolicy = customMaskPolicy,
                        EmissionPolicy = customEmissionPolicy,
                        NormalPolicy = customNormalPolicy,
                        PreferHighFidelityBlockShaders = true,
                        EnableActiveUvCrop = customEnableActiveUvCrop
                    };
            }
        }
    }
}
