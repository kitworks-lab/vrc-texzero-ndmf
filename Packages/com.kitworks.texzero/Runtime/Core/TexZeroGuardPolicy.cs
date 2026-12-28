using System;
using System.Collections.Generic;

namespace KitWorks.TexZero.Core
{
    public sealed class TexZeroMaterialGuardInfo
    {
        public bool HasMaterialSwap;
        public bool HasMainTexTextureSwap;
        public bool HasMainTexUvAnimation;
        public bool HasEmissionUvAnimation;
        public readonly HashSet<string> SwappedTextureProperties = new HashSet<string>(StringComparer.Ordinal);
        public readonly HashSet<string> AnimatedProperties = new HashSet<string>(StringComparer.Ordinal);
        public readonly List<string> TriggerClips = new List<string>();
        public readonly List<string> Reasons = new List<string>();

        public bool HasAnyGuard =>
            HasMaterialSwap || HasMainTexTextureSwap || HasMainTexUvAnimation || HasEmissionUvAnimation ||
            SwappedTextureProperties.Count > 0 || AnimatedProperties.Count > 0;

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

        public bool IsTextureSwapped(string texPropertyName)
        {
            if (string.IsNullOrEmpty(texPropertyName)) return false;
            return HasMaterialSwap || SwappedTextureProperties.Contains(texPropertyName);
        }

        public bool IsPropertyAnimated(string shaderPropertyName)
        {
            if (string.IsNullOrEmpty(shaderPropertyName)) return false;
            if (AnimatedProperties.Contains(shaderPropertyName)) return true;
            // Color curves in Unity AnimationClip appear as "_Color.r", "_Color.g", "_Color.b", "_Color.a"
            // Vector4 / ST curves appear as ".x", ".y", ".z", ".w"
            if (AnimatedProperties.Contains(shaderPropertyName + ".r") ||
                AnimatedProperties.Contains(shaderPropertyName + ".g") ||
                AnimatedProperties.Contains(shaderPropertyName + ".b") ||
                AnimatedProperties.Contains(shaderPropertyName + ".a") ||
                AnimatedProperties.Contains(shaderPropertyName + ".x") ||
                AnimatedProperties.Contains(shaderPropertyName + ".y") ||
                AnimatedProperties.Contains(shaderPropertyName + ".z") ||
                AnimatedProperties.Contains(shaderPropertyName + ".w"))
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
            string so = texPropertyName + "ScaleOffset";
            return IsPropertyAnimated(st) || IsPropertyAnimated(sr) || IsPropertyAnimated(so);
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

            if (isObjectReferenceCurve)
            {
                if (bindingPropertyName.StartsWith("m_Materials.Array.data[", StringComparison.Ordinal))
                {
                    info.HasMaterialSwap = true;
                    info.AddClip(clipName);
                    info.AddReason("Material swap (" + bindingPropertyName + ")");
                    return;
                }
                if (bindingPropertyName.StartsWith("material.", StringComparison.Ordinal))
                {
                    string texProp = bindingPropertyName.Substring("material.".Length);
                    if (!string.IsNullOrEmpty(texProp))
                    {
                        info.SwappedTextureProperties.Add(texProp);
                        info.AnimatedProperties.Add(texProp);
                        info.AddClip(clipName);
                        if (texProp == "_MainTex" || texProp == "_BaseMap" || texProp == "_BaseColorMap")
                            info.HasMainTexTextureSwap = true;
                        info.AddReason("Texture swap (" + texProp + ")");
                    }
                }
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
                     baseProp == "_EmissionBlendMask_ST" || baseProp == "_EmissionBlendMask_ScrollRotate" ||
                     baseProp == "_Emission2ndMap_ST" || baseProp == "_Emission2ndMap_ScrollRotate" ||
                     baseProp == "_Emission2ndBlendMask_ST" || baseProp == "_Emission2ndBlendMask_ScrollRotate")
            {
                info.HasEmissionUvAnimation = true;
                info.AddReason("Emission UV anim (" + baseProp + ")");
            }
            else if (baseProp == "_AlphaMask_ST" || baseProp == "_AlphaMask_ScrollRotate" || baseProp == "_AlphaMaskScaleOffset" ||
                     baseProp == "_BumpMap_ST" || baseProp == "_Bump2ndMap_ST" ||
                     baseProp == "_OutlineTex_ST" || baseProp == "_OutlineTex_ScrollRotate" ||
                     baseProp == "_DissolveMask_ST" || baseProp == "_DissolveNoiseMask_ST" || baseProp == "_DissolveNoiseMask_ScrollRotate" ||
                     baseProp == "_AudioLinkMask_ST" || baseProp == "_AudioLinkMask_ScrollRotate" ||
                     baseProp == "_GlitterColorTex_ST")
            {
                info.AddReason("Secondary UV anim (" + baseProp + ")");
            }
            else if (baseProp == "_Color" || baseProp == "_EmissionColor" || baseProp == "_EmissionStrength" ||
                     baseProp == "_EmissionMainStrength" || baseProp == "_Emission2ndColor" || baseProp == "_Emission2ndBlend" ||
                     baseProp == "_Cutoff" || baseProp == "_ShadowColor" || baseProp == "_MainTexHSVG" ||
                     baseProp == "_UseBumpMap" || baseProp == "_UseBump2ndMap" || baseProp == "_BumpScale" || baseProp == "_Bump2ndScale" ||
                     baseProp == "_UseEmission" || baseProp == "_UseEmission2nd" || baseProp == "_EmissionBlend" ||
                     baseProp == "_UseMatCap" || baseProp == "_MatCapBlend" || baseProp == "_UseMatCap2nd" || baseProp == "_MatCap2ndBlend" ||
                     baseProp == "_ShadowStrength" || baseProp == "_RimColor" ||
                     baseProp == "_OutlineWidth" || baseProp == "_OutlineColor" || baseProp == "_AlphaMaskMode" ||
                     baseProp == "_AlphaMaskValue" || baseProp == "_AlphaMaskScale" ||
                     baseProp == "_UseAudioLink" || baseProp == "_AudioLinkDefaultValue" || baseProp == "_AudioLinkUVParams" ||
                     baseProp == "_AudioLink2Emission" || baseProp == "_AudioLink2Emission2nd" ||
                     baseProp == "_AudioLink2Main2nd" || baseProp == "_AudioLink2Main3rd" ||
                     baseProp == "_AudioLink2Vertex" || baseProp == "_AudioLinkAsLocal" || baseProp == "_AudioLinkLocalMapParams" ||
                     baseProp == "_DissolveParams" || baseProp == "_DissolvePos" || baseProp == "_DissolveColor" || baseProp == "_DissolveNoiseStrength" ||
                     baseProp == "_Main2ndDissolveParams" || baseProp == "_Main3rdDissolveParams" ||
                     baseProp == "_Main2ndDissolveColor" || baseProp == "_Main3rdDissolveColor" ||
                     baseProp == "_UseGlitter" || baseProp == "_GlitterColor" || baseProp == "_GlitterParams1" || baseProp == "_GlitterParams2" ||
                     baseProp == "_UseParallax" || baseProp == "_Parallax" ||
                     baseProp == "_UseAnisotropy" || baseProp == "_UseDither" || baseProp == "_DistanceFade")
            {
                info.AddReason("Animated prop (" + baseProp + ")");
            }
        }

        /// <summary>
        /// Evaluates how Animator Guard constrains the requested main texture mode.
        /// - Material swap / MainTex texture swap -> forces KeepTexture (protecting runtime switch).
        /// - MainTex UV animation -> forbids VertexColorBake and disables UV Repack + Active-UV Crop.
        /// - Animated _Color / _Cutoff / _EmissionColor / _OutlineColor / _OutlineWidth -> SAFE for TexZero modes
        ///   because TexZero keeps these shader properties live and never constant-folds them!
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

            if (guard.HasMainTexTextureSwap)
            {
                disableActiveUvCrop = true;
                guardNote = "Protected by Animator Guard: _MainTex texture swap detected";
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
                guardNote = "Animator Guard disabled UV Repack & Active-UV Crop due to _MainTex UV animation";
            }

            return candidateMode;
        }

        public static bool CanBakeSecondarySlot(TexZeroMaterialGuardInfo guard, bool respectGuards, string texPropertyName)
        {
            if (!respectGuards || guard == null) return true;
            if (guard.HasMaterialSwap || guard.IsTextureSwapped(texPropertyName)) return false;
            return true;
        }

        public static bool CanStripOrFoldAlphaMask(TexZeroMaterialGuardInfo guard, bool respectGuards)
        {
            if (!respectGuards || guard == null) return true;
            if (guard.HasMaterialSwap || guard.IsTextureSwapped("_AlphaMask")) return false;
            if (guard.IsUvAnimatedForSlot("_AlphaMask")) return false;
            if (guard.IsPropertyAnimated("_AlphaMaskMode") ||
                guard.IsPropertyAnimated("_AlphaMaskValue") ||
                guard.IsPropertyAnimated("_AlphaMaskScale"))
                return false;
            return true;
        }

        public static bool CanStripOrFoldEmission(
            TexZeroMaterialGuardInfo guard,
            bool respectGuards,
            string texPropertyName,
            string togglePropertyName,
            string colorPropertyName,
            bool isSecondaryEmission = false)
        {
            if (!respectGuards || guard == null) return true;
            if (guard.HasMaterialSwap || guard.IsTextureSwapped(texPropertyName)) return false;
            if (guard.IsUvAnimatedForSlot(texPropertyName)) return false;
            if (guard.IsPropertyAnimated(togglePropertyName) || guard.IsPropertyAnimated(colorPropertyName)) return false;
            if (!isSecondaryEmission)
            {
                if (guard.IsPropertyAnimated("_EmissionBlend") ||
                    guard.IsPropertyAnimated("_EmissionStrength") ||
                    guard.IsPropertyAnimated("_EmissionMainStrength"))
                    return false;
            }
            else
            {
                if (guard.IsPropertyAnimated("_Emission2ndBlend") ||
                    guard.IsPropertyAnimated("_Emission2ndMainStrength"))
                    return false;
            }
            return true;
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
        /// Pure-C# resolver for Quest / Android &amp; iOS mobile build safety (testable in dotnet test).
        /// </summary>
        public static TexZeroMobileExecutionAction ResolveMobileExecutionAction(
            TexZeroTargetPlatformKind platform,
            TexZeroMobileBuildPolicy policy)
        {
            if (platform == TexZeroTargetPlatformKind.DesktopPC)
                return TexZeroMobileExecutionAction.RunNormalPcPipeline;

            return policy == TexZeroMobileBuildPolicy.DownscaleTexturesOnlyOnMobile
                ? TexZeroMobileExecutionAction.DownscaleTexturesOnly
                : TexZeroMobileExecutionAction.SkipConversion;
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
