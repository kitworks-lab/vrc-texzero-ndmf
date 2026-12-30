using System;
using System.Collections.Generic;

namespace KitWorks.TexZero.Core
{
    public enum DataTexShaderTier
    {
        Full = 0,
        AvqCore = 1,
        YCoCgCore = 2
    }

    public enum TexZeroSkipCategory
    {
        None = 0,
        NonLilToonShader = 1,
        SpecialLilToonVariant = 2,
        UnsupportedLilToonFeature = 3,
        EffectRenderer = 4,
        AnimatorGuard = 5
    }

    public struct TexZeroMultiShaderState
    {
        public bool HasTransparentMode;
        public int TransparentMode;
        public bool UseOutline;
        public bool AsOverlay;
        public bool UseClippingCanceller;
    }

    public sealed class TexZeroShaderEligibilityResult
    {
        public bool IsEligible { get; set; }
        public TexZeroSkipCategory SkipCategory { get; set; }
        public string SkipCode { get; set; }
        public string Reason { get; set; }
        public LilToonRenderVariant RenderVariant { get; set; }
    }

    /// <summary>
    /// Snapshot of lilToon material feature toggles and special parameters used by
    /// <see cref="TexZeroLilToonPolicy.EvaluateFeatureCompatibility"/> (pure C#, testable in dotnet test).
    /// </summary>
    public sealed class TexZeroLilToonFeatureSnapshot
    {
        // Features natively supported since Phase 16 (Glitter / Dissolve / AudioLink) — tracked for UV0/UV3 safety & Baked pruning
        public bool UseAudioLink;
        public bool AudioLinkAnimated;
        public bool AudioLinkUsesUv0;
        public bool AudioLinkUsesLocal;
        public bool AudioLinkUsesVertex;
        public bool UseDissolve;
        public bool UseMain2ndDissolve;
        public bool UseMain3rdDissolve;
        public bool DissolveAnimated;
        public bool DissolveUsesUv0;
        public bool UseGlitter;
        public bool GlitterAnimated;
        public bool GlitterUsesUv0;

        // Special / advanced lilToon features that require dedicated shader compilation (auto-protected)
        public bool UseParallax;
        public bool ParallaxAnimated;
        public bool UseAnisotropy;
        public bool AnisotropyAnimated;
        public bool UseMatCapCustomNormal;
        public bool UseEmissionGradation;
        public bool UseEmission2ndGradation;
        public bool UseShadowLut;
        public bool UseDither;
        public bool DitherAnimated;
        public bool UseDistanceFade;
        public bool DistanceFadeAnimated;
        public bool UseIdMask;
        public bool UseUdimDiscard;

        // Features natively supported since Phase 15 TexZero shaders (recorded for diagnostics / pruning / Core vs Full tier routing)
        public bool UseBump2ndMap;
        public bool Bump2ndAnimated;
        public bool UseEmission2nd;
        public bool Emission2ndAnimated;
        public bool UseMatCap2nd;
        public bool MatCap2ndAnimated;
        public bool HasMainTexScrollRotate;
        public bool HasEmissionScrollRotate;
        public bool HasEmissionMaskScrollRotate;
        public bool HasOutlineScrollRotate;
        public bool UsesUv3Channel;
        public bool HasCustomStencil;
        public bool HasCustomBlendOrCull;
    }

    public sealed class TexZeroFeatureCompatibilityResult
    {
        public bool IsFullySupported => UnsupportedFeatures.Count == 0;
        public readonly List<string> UnsupportedFeatures = new List<string>();
        public string SkipCode { get; set; }
        public string Reason { get; set; }
    }

    /// <summary>
    /// Phase 15/16 pure-C# policy for strict lilToon shader variant whitelisting,
    /// special lilToon feature compatibility guarding, UV0/UV3 safety, and effect renderer classification.
    /// AudioLink, Dissolve (main + Main2nd/3rd layer dissolve), and Glitter are natively supported since Phase 16.
    /// Guarantees zero destructive conversion of Fur / Refraction / Gem / FakeShadow / Overlay /
    /// TwoPassTransparent / OnePassTransparent / Lite / Tessellation / Parallax / Anisotropy / DistanceFade / etc.
    /// </summary>
    public static class TexZeroLilToonPolicy
    {
        public static TexZeroShaderEligibilityResult EvaluateShaderEligibility(
            string shaderName,
            TexZeroMultiShaderState multiState = default)
        {
            if (string.IsNullOrEmpty(shaderName))
            {
                return Skip(TexZeroSkipCategory.NonLilToonShader, "SkippedNonLilToon(<null>)", "Material has no shader assigned.");
            }

            // Already a TexZero shader -> eligible (re-entrant idempotency)
            if (shaderName.StartsWith("TexZero/lilToon", StringComparison.Ordinal) ||
                shaderName.StartsWith("Hidden/TexZero/Packed_", StringComparison.Ordinal) ||
                shaderName.StartsWith("Hidden/TexZero/Baked_", StringComparison.Ordinal))
            {
                return Eligible(ClassifyStandardNameVariant(shaderName));
            }

            // Official lilToon internal pass/utility shaders are never user material shaders
            if (shaderName.StartsWith("Hidden/ltspass_", StringComparison.Ordinal) ||
                shaderName.StartsWith("Hidden/ltsother_", StringComparison.Ordinal))
            {
                return Skip(
                    TexZeroSkipCategory.SpecialLilToonVariant,
                    "SkippedSpecialLilToon(InternalPass)",
                    $"Internal lilToon helper shader '{shaderName}' is not a convertible material shader.");
            }

            bool isLilNamespace =
                shaderName.Equals("lilToon", StringComparison.Ordinal) ||
                shaderName.StartsWith("Hidden/lilToon", StringComparison.Ordinal) ||
                shaderName.StartsWith("_lil/", StringComparison.Ordinal) ||
                shaderName.StartsWith("lilToon/", StringComparison.Ordinal);

            if (!isLilNamespace)
            {
                return Skip(
                    TexZeroSkipCategory.NonLilToonShader,
                    $"SkippedNonLilToon({shaderName})",
                    $"Non-lilToon shader '{shaderName}' is preserved untouched.");
            }

            // Explicit special lilToon variant checks (preserve geometry shaders, GrabPass, multi-pass sorting, stencils)
            if (ContainsOrdinalIgnoreCase(shaderName, "Fur"))
            {
                return Skip(
                    TexZeroSkipCategory.SpecialLilToonVariant,
                    "SkippedSpecialLilToon(Fur)",
                    $"Special lilToon Fur shader '{shaderName}' requires geometry fur-shell passes and is safely preserved.");
            }

            if (ContainsOrdinalIgnoreCase(shaderName, "Refraction"))
            {
                return Skip(
                    TexZeroSkipCategory.SpecialLilToonVariant,
                    "SkippedSpecialLilToon(Refraction)",
                    $"Special lilToon Refraction shader '{shaderName}' requires GrabPass and is safely preserved.");
            }

            if (ContainsOrdinalIgnoreCase(shaderName, "Gem"))
            {
                return Skip(
                    TexZeroSkipCategory.SpecialLilToonVariant,
                    "SkippedSpecialLilToon(Gem)",
                    $"Special lilToon Gem shader '{shaderName}' uses specialized multi-pass refraction/reflection and is safely preserved.");
            }

            if (ContainsOrdinalIgnoreCase(shaderName, "FakeShadow"))
            {
                return Skip(
                    TexZeroSkipCategory.SpecialLilToonVariant,
                    "SkippedSpecialLilToon(FakeShadow)",
                    $"Special lilToon FakeShadow shader '{shaderName}' uses dedicated stencil shadow projection and is safely preserved.");
            }

            if (ContainsOrdinalIgnoreCase(shaderName, "Overlay"))
            {
                return Skip(
                    TexZeroSkipCategory.SpecialLilToonVariant,
                    "SkippedSpecialLilToon(Overlay)",
                    $"Special lilToon Overlay shader '{shaderName}' uses dedicated overlay/depth projection and is safely preserved.");
            }

            if (ContainsOrdinalIgnoreCase(shaderName, "Backface"))
            {
                return Skip(
                    TexZeroSkipCategory.SpecialLilToonVariant,
                    "SkippedSpecialLilToon(Backface)",
                    $"Special lilToon Backface shader '{shaderName}' uses dedicated backface rendering and is safely preserved.");
            }

            if (ContainsOrdinalIgnoreCase(shaderName, "OutlineOnly"))
            {
                return Skip(
                    TexZeroSkipCategory.SpecialLilToonVariant,
                    "SkippedSpecialLilToon(OutlineOnly)",
                    $"Special lilToon OutlineOnly shader '{shaderName}' renders outline pass only and is safely preserved.");
            }

            if (ContainsOrdinalIgnoreCase(shaderName, "Tessellation"))
            {
                return Skip(
                    TexZeroSkipCategory.SpecialLilToonVariant,
                    "SkippedSpecialLilToon(Tessellation)",
                    $"Special lilToon Tessellation shader '{shaderName}' requires Hull/Domain tessellation stages and is safely preserved.");
            }

            if (ContainsOrdinalIgnoreCase(shaderName, "TwoPassTransparent"))
            {
                return Skip(
                    TexZeroSkipCategory.SpecialLilToonVariant,
                    "SkippedSpecialLilToon(TwoPassTransparent)",
                    $"Special lilToon TwoPassTransparent shader '{shaderName}' uses back-before-front 2-pass alpha sorting and is safely preserved.");
            }

            if (ContainsOrdinalIgnoreCase(shaderName, "OnePassTransparent"))
            {
                return Skip(
                    TexZeroSkipCategory.SpecialLilToonVariant,
                    "SkippedSpecialLilToon(OnePassTransparent)",
                    $"Special lilToon OnePassTransparent shader '{shaderName}' omits ForwardAdd for 1-pass transparency layering and is safely preserved.");
            }

            if (ContainsOrdinalIgnoreCase(shaderName, "Lite"))
            {
                return Skip(
                    TexZeroSkipCategory.SpecialLilToonVariant,
                    "SkippedSpecialLilToon(Lite)",
                    $"lilToonLite shader '{shaderName}' uses _TriMask/_MatCapMul/simplified shading; safely skipped to guarantee zero visual shift.");
            }

            // lilToonMulti dynamic mode evaluation
            if (shaderName.Equals("_lil/lilToonMulti", StringComparison.Ordinal) ||
                shaderName.Equals("Hidden/lilToonMultiOutline", StringComparison.Ordinal))
            {
                if (multiState.AsOverlay)
                {
                    return Skip(
                        TexZeroSkipCategory.SpecialLilToonVariant,
                        "SkippedSpecialLilToon(Multi:Overlay)",
                        "lilToonMulti has _AsOverlay enabled and is safely preserved.");
                }
                if (multiState.UseClippingCanceller)
                {
                    return Skip(
                        TexZeroSkipCategory.SpecialLilToonVariant,
                        "SkippedSpecialLilToon(Multi:ClippingCanceller)",
                        "lilToonMulti has _UseClippingCanceller enabled and is safely preserved.");
                }

                bool hasOutline = multiState.UseOutline || ContainsOrdinalIgnoreCase(shaderName, "Outline");
                int tm = multiState.HasTransparentMode ? multiState.TransparentMode : 0;
                switch (tm)
                {
                    case 0:
                        return Eligible(hasOutline ? LilToonRenderVariant.OpaqueOutline : LilToonRenderVariant.Opaque);
                    case 1:
                        return Eligible(hasOutline ? LilToonRenderVariant.CutoutOutline : LilToonRenderVariant.Cutout);
                    case 2:
                        return Eligible(hasOutline ? LilToonRenderVariant.TransparentOutline : LilToonRenderVariant.Transparent);
                    case 3:
                        return Skip(TexZeroSkipCategory.SpecialLilToonVariant, "SkippedSpecialLilToon(Multi:Refraction)",
                            "lilToonMulti is in Refraction mode (_TransparentMode=3) and is safely preserved.");
                    case 4:
                    case 5:
                        return Skip(TexZeroSkipCategory.SpecialLilToonVariant, "SkippedSpecialLilToon(Multi:Fur)",
                            $"lilToonMulti is in Fur mode (_TransparentMode={tm}) and is safely preserved.");
                    case 6:
                        return Skip(TexZeroSkipCategory.SpecialLilToonVariant, "SkippedSpecialLilToon(Multi:Gem)",
                            "lilToonMulti is in Gem mode (_TransparentMode=6) and is safely preserved.");
                    default:
                        return Skip(TexZeroSkipCategory.SpecialLilToonVariant, $"SkippedSpecialLilToon(Multi:Mode{tm})",
                            $"lilToonMulti has unsupported _TransparentMode={tm} and is safely preserved.");
                }
            }

            // Strict whitelist of standard lilToon shaders
            switch (shaderName)
            {
                case "lilToon":
                    return Eligible(LilToonRenderVariant.Opaque);
                case "Hidden/lilToonOutline":
                    return Eligible(LilToonRenderVariant.OpaqueOutline);
                case "Hidden/lilToonCutout":
                    return Eligible(LilToonRenderVariant.Cutout);
                case "Hidden/lilToonCutoutOutline":
                    return Eligible(LilToonRenderVariant.CutoutOutline);
                case "Hidden/lilToonTransparent":
                    return Eligible(LilToonRenderVariant.Transparent);
                case "Hidden/lilToonTransparentOutline":
                    return Eligible(LilToonRenderVariant.TransparentOutline);
                default:
                    return Skip(
                        TexZeroSkipCategory.SpecialLilToonVariant,
                        $"SkippedSpecialLilToon(Unknown:{shaderName})",
                        $"Unrecognized lilToon variant '{shaderName}' is safely preserved.");
            }
        }

        /// <summary>
        /// Evaluates whether a standard lilToon material enables advanced / specialized lilToon features
        /// that are intentionally not compiled into TexZero shaders (to keep FXC compile fast and avoid breaking gimmicks).
        /// Phase 16 natively supports AudioLink, Dissolve (main + Main2nd/3rd), and Glitter across Fixed/DataTex/Baked shaders.
        /// Any remaining unsupported active feature triggers safe auto-skip unless explicitly overridden by the user.
        /// </summary>
        public static TexZeroFeatureCompatibilityResult EvaluateFeatureCompatibility(TexZeroLilToonFeatureSnapshot snap)
        {
            var res = new TexZeroFeatureCompatibilityResult();
            if (snap == null) return res;

            if (snap.UseParallax || snap.ParallaxAnimated) res.UnsupportedFeatures.Add("Parallax");
            if (snap.UseAnisotropy || snap.AnisotropyAnimated) res.UnsupportedFeatures.Add("Anisotropy");
            if (snap.UseMatCapCustomNormal) res.UnsupportedFeatures.Add("MatCapCustomNormal");
            if (snap.UseEmissionGradation || snap.UseEmission2ndGradation) res.UnsupportedFeatures.Add("EmissionGradation");
            if (snap.UseShadowLut) res.UnsupportedFeatures.Add("ShadowLUT");
            if (snap.UseDither || snap.DitherAnimated) res.UnsupportedFeatures.Add("Dither");
            if (snap.UseDistanceFade || snap.DistanceFadeAnimated) res.UnsupportedFeatures.Add("DistanceFade");
            if (snap.UseIdMask) res.UnsupportedFeatures.Add("IDMask");
            if (snap.UseUdimDiscard) res.UnsupportedFeatures.Add("UDIMDiscard");

            if (res.UnsupportedFeatures.Count > 0)
            {
                string joined = string.Join("+", res.UnsupportedFeatures);
                res.SkipCode = $"SkippedUnsupportedLilFeature({joined})";
                res.Reason = $"Active lilToon special feature(s) [{string.Join(", ", res.UnsupportedFeatures)}] auto-protected to prevent gimmick breakage.";
            }

            return res;
        }

        /// <summary>
        /// Phase 20 pure-C# policy: returns true when a material enables (or animates) any heavy special lilToon
        /// feature excluded from Core DataTex shaders (Glitter, Dissolve, LayerDissolve, AudioLink, Normal2nd,
        /// MatCap2nd, Emission2nd), requiring automatic routing to the Full 6 DataTex shaders.
        /// </summary>
        public static bool RequiresFullDataTexTier(TexZeroLilToonFeatureSnapshot snap)
        {
            if (snap == null) return false;
            return snap.UseGlitter || snap.GlitterAnimated ||
                   snap.UseDissolve || snap.UseMain2ndDissolve || snap.UseMain3rdDissolve || snap.DissolveAnimated ||
                   snap.UseAudioLink || snap.AudioLinkAnimated ||
                   snap.UseBump2ndMap || snap.Bump2ndAnimated ||
                   snap.UseMatCap2nd || snap.MatCap2ndAnimated ||
                   snap.UseEmission2nd || snap.Emission2ndAnimated;
        }

        /// <summary>
        /// Phase 20 pure-C# DataTex shader tier resolver: picks decoder-specialized Core shaders
        /// (AvqCore / YCoCgCore) for ~95% of standard avatar materials and automatically upgrades to Full
        /// whenever any special feature is active/animated or MainKind is dual/none.
        /// </summary>
        public static DataTexShaderTier ResolveDataTexShaderTier(
            DataTexMainKind mainKind,
            TexZeroLilToonFeatureSnapshot snap)
        {
            if (RequiresFullDataTexTier(snap))
                return DataTexShaderTier.Full;

            switch (mainKind)
            {
                case DataTexMainKind.AdaptiveVqBc1_1024:
                    return DataTexShaderTier.AvqCore;
                case DataTexMainKind.YCoCgResidual1024:
                    return DataTexShaderTier.YCoCgCore;
                default:
                    return DataTexShaderTier.Full;
            }
        }

        public static string GetDataTexShaderName(LilToonRenderVariant variant, DataTexShaderTier tier)
        {
            string prefix;
            switch (tier)
            {
                case DataTexShaderTier.AvqCore:
                    prefix = "TexZero/lilToonDataTexAvq";
                    break;
                case DataTexShaderTier.YCoCgCore:
                    prefix = "TexZero/lilToonDataTexYCoCg";
                    break;
                case DataTexShaderTier.Full:
                default:
                    prefix = "TexZero/lilToonDataTex";
                    break;
            }

            switch (variant)
            {
                case LilToonRenderVariant.OpaqueOutline: return prefix + "Outline";
                case LilToonRenderVariant.Cutout: return prefix + "Cutout";
                case LilToonRenderVariant.CutoutOutline: return prefix + "CutoutOutline";
                case LilToonRenderVariant.Transparent: return prefix + "Transparent";
                case LilToonRenderVariant.TransparentOutline: return prefix + "TransparentOutline";
                case LilToonRenderVariant.Opaque:
                default: return prefix;
            }
        }

        /// <summary>
        /// Pure-C# safety check: returns true when active lilToon features require the mesh's original UV0
        /// coordinates to remain unmodified (preventing UV0 Repack overwrite and forcing automatic UV3 fallback).
        /// Covers Dissolve (main &amp; Main2nd/3rd), Glitter on UV0, AudioLink on UV0, and secondary UV ScrollRotate.
        /// </summary>
        public static bool RequiresOriginalUv0(TexZeroLilToonFeatureSnapshot snap)
        {
            if (snap == null) return false;
            return snap.UseDissolve ||
                   snap.UseMain2ndDissolve ||
                   snap.UseMain3rdDissolve ||
                   snap.DissolveAnimated ||
                   snap.DissolveUsesUv0 ||
                   snap.GlitterUsesUv0 ||
                   snap.GlitterAnimated ||
                   snap.AudioLinkUsesUv0 ||
                   snap.AudioLinkAnimated ||
                   snap.HasEmissionScrollRotate ||
                   snap.HasEmissionMaskScrollRotate ||
                   snap.HasOutlineScrollRotate;
        }

        /// <summary>
        /// Pure-C# renderer type classifier: only SkinnedMeshRenderer and MeshRenderer are eligible
        /// for TexZero shader/UV optimization; ParticleSystemRenderer / TrailRenderer / LineRenderer /
        /// SpriteRenderer / BillboardRenderer are always safely protected as effect renderers.
        /// </summary>
        public static bool IsEligibleMeshRendererTypeName(string rendererTypeName)
        {
            if (string.IsNullOrEmpty(rendererTypeName)) return false;
            return rendererTypeName.Equals("SkinnedMeshRenderer", StringComparison.Ordinal) ||
                   rendererTypeName.Equals("MeshRenderer", StringComparison.Ordinal);
        }

        public static string BuildEffectRendererSkipCode(string rendererTypeName)
        {
            string label = string.IsNullOrEmpty(rendererTypeName) ? "UnknownRenderer" : rendererTypeName;
            return $"SkippedEffectRenderer({label})";
        }

        private static LilToonRenderVariant ClassifyStandardNameVariant(string name)
        {
            bool hasOutline = ContainsOrdinalIgnoreCase(name, "Outline");
            bool isCutout = ContainsOrdinalIgnoreCase(name, "Cutout");
            bool isTransparent = ContainsOrdinalIgnoreCase(name, "Transparent");
            if (isTransparent)
                return hasOutline ? LilToonRenderVariant.TransparentOutline : LilToonRenderVariant.Transparent;
            if (isCutout)
                return hasOutline ? LilToonRenderVariant.CutoutOutline : LilToonRenderVariant.Cutout;
            return hasOutline ? LilToonRenderVariant.OpaqueOutline : LilToonRenderVariant.Opaque;
        }

        private static TexZeroShaderEligibilityResult Eligible(LilToonRenderVariant variant)
        {
            return new TexZeroShaderEligibilityResult
            {
                IsEligible = true,
                SkipCategory = TexZeroSkipCategory.None,
                SkipCode = string.Empty,
                Reason = string.Empty,
                RenderVariant = variant
            };
        }

        private static TexZeroShaderEligibilityResult Skip(TexZeroSkipCategory cat, string code, string reason)
        {
            return new TexZeroShaderEligibilityResult
            {
                IsEligible = false,
                SkipCategory = cat,
                SkipCode = code,
                Reason = reason,
                RenderVariant = LilToonRenderVariant.Opaque
            };
        }

        private static bool ContainsOrdinalIgnoreCase(string text, string value)
        {
            return !string.IsNullOrEmpty(text) &&
                   text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
