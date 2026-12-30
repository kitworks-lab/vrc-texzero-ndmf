using System;
using System.Collections.Generic;
using System.Text;
using KitWorks.TexZero.Core;
using UnityEditor;
using UnityEngine;

namespace KitWorks.TexZero.Editor
{
    public sealed class TexZeroMaterialReportEntry
    {
        public string MaterialName;
        public string OriginalShaderName;
        public string ResultShaderName;
        public TexZeroMode RequestedMode;
        public TexZeroMode AppliedMode;
        public LilToonRenderVariant RenderVariant;
        public long OriginalTextureBytes;
        public long FinalTextureBytes;
        public int FoldedSecondarySlots;
        public int BakedSecondarySlots;
        public int ReducedOrStrippedSecondarySlots;
        public bool UsedActiveUvCrop;
        public bool UsedUvRepack;
        public bool UsedUv0Overwrite;
        public float UvRepackAvgDensity = 1f;
        public float UvRepackMaxDensity = 1f;
        public string AdaptiveTileSummary;
        public bool GuardTriggered;
        public string GuardSummary;
        public double MeasuredPsnrDb;
        public double MeasuredSsim;
        public double EncodeTimeMs;
        public string EncodingBackendName;
        public TexZeroEncodeBreakdown EncodeBreakdown;
        public int AddedTriangles;
        public bool UsedFallback;
        public string Note;
    }

    public sealed class TexZeroSkippedMaterialEntry
    {
        public Material Material;
        public string MaterialName;
        public string ShaderName;
        public TexZeroSkipCategory Category;
        public string SkipCode;
        public string Reason;
    }

    public sealed class TexZeroBuildReport
    {
        public readonly List<TexZeroMaterialReportEntry> Entries = new List<TexZeroMaterialReportEntry>();
        public readonly List<string> SkippedNonLilToonMaterials = new List<string>();
        public readonly List<TexZeroSkippedMaterialEntry> SkippedMaterials = new List<TexZeroSkippedMaterialEntry>();
        public long TotalOriginalBytes;
        public long TotalFinalBytes;
        public long UniqueAvatarOriginalBytes;
        public long UniqueAvatarFinalBytes;
        public int ConvertedMaterials;
        public int TotalAddedTriangles;
        public int GuardedMaterials;
        public int ScannedAnimatorControllers;
        public int ScannedAnimationClips;
        public int FallbackMaterials;
        public bool SkippedForMobileBuild;
        public bool MobileDownscaledOnly;
        public int MobileDownscaledTextureCount;
        public string EffectiveBuildTargetName;
        public string EncodingBackendName = TexZeroGpuAcceleratorRegistry.CpuBackendDisplayName;
        public bool UsedGpuCompute;
        public TexZeroEncodeBreakdown TotalEncodeBreakdown = new TexZeroEncodeBreakdown();

        public long SavedBytes => Math.Max(0L, TotalOriginalBytes - TotalFinalBytes);
        public long UniqueAvatarSavedBytes => Math.Max(0L, UniqueAvatarOriginalBytes - UniqueAvatarFinalBytes);
    }

    public sealed class TexZeroSecondarySlotPlan
    {
        public string PropertyName;
        public Texture2D Texture;
        public string ContentHash;
        public bool IsNormalMap;
        public bool IsEmission;
        public bool IsColorBc1;
        public bool IsMask4Bit;
        public int TargetResolution;
    }

    public sealed class TexZeroMaterialBakePlan
    {
        public Material SourceMaterial;
        public LilToonRenderVariant RenderVariant;
        public Texture2D MainTex;
        public string MainTexHash;
        public TexZeroMode RequestedMainMode;
        public TexZeroMode EffectiveMainMode;
        public BakedMainEncodingKind BakedMainKind;
        public bool PaletteBilinear;
        public TexZeroBlockFilter BlockFilter = TexZeroBlockFilter.Rgss4x;
        public bool EnableAntiMosaic = true;
        public float AntiMosaicStrength = 0.85f;
        public TexZeroSuperResMode SuperResMode = TexZeroSuperResMode.Off;
        public float SuperResStrength = 0.65f;
        public float MicroNormalStrength = 0.0f;
        public TexZeroProceduralDetailMode ProceduralDetailMode = TexZeroProceduralDetailMode.Off;
        public float ProceduralDetailStrength = 0.45f;
        public string ProceduralDetailReason;
        public Float4 MicroDetailParams = new Float4(0f, 1f, 96f, 0.7f);
        public TexZeroGpuPerfTier GpuPerfTier = TexZeroGpuPerfTier.QualityFull;
        public bool ProceduralDetailFastApprox = true;
        public bool EnableCrispColorBoundary = false;
        public TexZeroCrispBoundaryVersion CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V1_AxisDiag;
        public float CrispEdgeStrength = 0.85f;
        public float CrispEdgeThreshold = 0.12f;
        public TexZeroTex2DTargetResolution Tex2DTargetResolution = TexZeroTex2DTargetResolution.Max512;
        public bool DownscaleSecondarySlotsInTex2DCrispEdge = true;
        public TexZeroDctPreset DctPreset;
        public bool OutlineSharesMain;
        public UvCropRect MainUvCrop;
        public bool UseRepackedUv;
        public bool UseUv0Overwrite;
        public UvRepackLayout RepackLayout;
        public List<UvSubmeshInput> RepackSubmeshInputs;
        public List<Mesh> RepackSourceMeshes;
        public TexZeroSecondaryMaskPolicy MaskPolicy;
        public TexZeroEmissionPolicy EmissionPolicy;
        public TexZeroNormalPolicy NormalPolicy;
        public TexZeroMaterialGuardInfo Guard;
        public bool RespectGuard;
        public string GuardNote;
        public TexZeroLilToonFeatureSnapshot FeatureSnapshot;
        public TexZeroFeatureCompatibilityResult FeatureCompatibility;
        public bool UnsupportedFeatureBlocked;
        public string AutoReason;
        public HybridClassificationResult HybridClassification;
        public bool IsHybridFocalFace;
        public bool UsesDataTexture;
        public TexZeroDataTexBudget DataTexBudget = TexZeroDataTexBudget.Budget60KB;
        public TexZeroMaxSourceResolution DataTexMaxSourceResolution = TexZeroMaxSourceResolution.Max1024;
        public bool RuntimeLodOptimization = true;
        public BakedLilFeatureMask ActiveFeatures = BakedLilFeatureMask.All;
        public readonly List<TexZeroSecondarySlotPlan> BakedSecondarySlots = new List<TexZeroSecondarySlotPlan>();
        public string CompositeBakeHash;

        public bool NeedsBakedBlobShader =>
            !UsesDataTexture && (BakedMainKind != BakedMainEncodingKind.KeepTexture || BakedSecondarySlots.Count > 0);
    }

    /// <summary>
    /// Shared in-memory cache for fast NDMF build &amp; real-time IRenderFilter preview.
    /// Avoids re-encoding identical textures (2DGS / TinyMLP / Solid) across preview refreshes.
    /// </summary>
    public static class TexZeroEncodingCache
    {
        private static readonly Dictionary<string, Gaussian2DResult> GaussianCache = new Dictionary<string, Gaussian2DResult>();
        private static readonly Dictionary<string, SolidColorResult> SolidCache = new Dictionary<string, SolidColorResult>();
        private static readonly Dictionary<string, EdgeSplitSmoothFixedResult> EdgeSplitFixedCache = new Dictionary<string, EdgeSplitSmoothFixedResult>();
        private static readonly Dictionary<string, DiffusionCurvesFixedResult> DiffusionFixedCache = new Dictionary<string, DiffusionCurvesFixedResult>();
        private static readonly Dictionary<string, UvRepackLayout> RepackLayoutCache = new Dictionary<string, UvRepackLayout>();
        private static readonly Dictionary<string, TexZeroDataTextureBlob> DataTexCache = new Dictionary<string, TexZeroDataTextureBlob>();

        public static TexZeroDataTextureBlob GetOrEncodeDataTex(string key, Func<TexZeroDataTextureBlob> encodeFn)
        {
            if (!string.IsNullOrEmpty(key) && DataTexCache.TryGetValue(key, out TexZeroDataTextureBlob cached))
                return cached;
            TexZeroDataTextureBlob blob = encodeFn();
            if (!string.IsNullOrEmpty(key) && blob != null)
                DataTexCache[key] = blob;
            return blob;
        }

        public static Gaussian2DResult GetOrEncodeGaussian2D(string hash, RgbaImage img, int count, int refineSteps)
        {
            string key = $"{hash}_{count}_{refineSteps}";
            if (GaussianCache.TryGetValue(key, out Gaussian2DResult cached)) return cached;
            Gaussian2DResult res = Gaussian2DEncoder.Encode(img, count, refineSteps);
            GaussianCache[key] = res;
            return res;
        }

        public static EdgeSplitSmoothFixedResult GetOrEncodeEdgeSplitFixed(string hash, RgbaImage img, int maxSegments)
        {
            string key = $"{hash}_{maxSegments}";
            if (EdgeSplitFixedCache.TryGetValue(key, out EdgeSplitSmoothFixedResult cached)) return cached;
            EdgeSplitSmoothFixedResult res = EdgeSplitSmoothEncoder.EncodeFixed(img, maxSegments);
            EdgeSplitFixedCache[key] = res;
            return res;
        }

        public static DiffusionCurvesFixedResult GetOrEncodeDiffusionFixed(string hash, RgbaImage img, int maxCurves)
        {
            string key = $"{hash}_{maxCurves}";
            if (DiffusionFixedCache.TryGetValue(key, out DiffusionCurvesFixedResult cached)) return cached;
            DiffusionCurvesFixedResult res = DiffusionCurvesEncoder.EncodeFixed(img, maxCurves);
            DiffusionFixedCache[key] = res;
            return res;
        }

        public static SolidColorResult GetOrEncodeSolid(string hash, RgbaImage img, float maxErr)
        {
            string key = $"{hash}_{maxErr:F4}";
            if (SolidCache.TryGetValue(key, out SolidColorResult cached)) return cached;
            SolidColorResult res = SolidColorEncoder.Encode(img, maxErr);
            SolidCache[key] = res;
            return res;
        }

        public static UvRepackLayout GetOrComputeRepackLayout(
            string key,
            List<UvSubmeshInput> submeshes,
            RgbaImage analysisImg,
            int targetRes,
            int padding)
        {
            if (RepackLayoutCache.TryGetValue(key, out UvRepackLayout cached)) return cached;
            UvRepackLayout layout = UvImportanceRepacker.ComputeLayout(submeshes, analysisImg, targetRes, padding);
            RepackLayoutCache[key] = layout;
            return layout;
        }

        public static void Clear()
        {
            GaussianCache.Clear();
            SolidCache.Clear();
            EdgeSplitFixedCache.Clear();
            DiffusionFixedCache.Clear();
            RepackLayoutCache.Clear();
            DataTexCache.Clear();
            TinyNeuralMlpEncoder.ClearCache();
        }
    }

    public static class TexZeroMaterialConverter
    {
        /// <summary>Diagnostics/benchmarking only: forces Full monolithic DataTex shaders instead of Phase 20 Core split shaders.</summary>
        public static bool DiagnosticForceFullDataTexShader = false;

        private struct SecondarySlotSpec
        {
            public readonly string TexProp;
            public readonly string ColorOrFloatProp;
            public readonly string FeatureToggleProp;
            public readonly bool IsColor;
            public readonly bool IsShadowColorTex;
            public readonly bool IsAlphaMask;
            public readonly bool SupportsBlobBake;

            public SecondarySlotSpec(
                string texProp,
                string pairedProp,
                bool isColor,
                string featureToggleProp = null,
                bool isShadowColorTex = false,
                bool isAlphaMask = false,
                bool supportsBlobBake = false)
            {
                TexProp = texProp;
                ColorOrFloatProp = pairedProp;
                FeatureToggleProp = featureToggleProp;
                IsColor = isColor;
                IsShadowColorTex = isShadowColorTex;
                IsAlphaMask = isAlphaMask;
                SupportsBlobBake = supportsBlobBake;
            }
        }

        private static readonly SecondarySlotSpec[] SecondaryMaskSlots =
        {
            new SecondarySlotSpec("_AlphaMask", "_AlphaMaskValue", isColor: false, featureToggleProp: "_AlphaMaskMode", isAlphaMask: true, supportsBlobBake: true),
            new SecondarySlotSpec("_EmissionBlendMask", "_EmissionBlend", isColor: false, featureToggleProp: "_UseEmission", supportsBlobBake: true),
            new SecondarySlotSpec("_MatCapBlendMask", "_MatCapBlend", isColor: false, featureToggleProp: "_UseMatCap", supportsBlobBake: true),
            new SecondarySlotSpec("_MatCap2ndBlendMask", "_MatCap2ndBlend", isColor: false, featureToggleProp: "_UseMatCap2nd", supportsBlobBake: false),
            new SecondarySlotSpec("_ShadowStrengthMask", "_ShadowStrength", isColor: false, featureToggleProp: "_UseShadow", supportsBlobBake: true),
            new SecondarySlotSpec("_ShadowBorderMask", "_ShadowBorder", isColor: false, featureToggleProp: "_UseShadow", supportsBlobBake: false),
            new SecondarySlotSpec("_ShadowBlurMask", "_ShadowBlur", isColor: false, featureToggleProp: "_UseShadow", supportsBlobBake: false),
            new SecondarySlotSpec("_ShadowColorTex", "_ShadowColor", isColor: true, featureToggleProp: "_UseShadow", isShadowColorTex: true, supportsBlobBake: true),
            new SecondarySlotSpec("_Shadow2ndColorTex", "_Shadow2ndColor", isColor: true, featureToggleProp: "_UseShadow", isShadowColorTex: true, supportsBlobBake: false),
            new SecondarySlotSpec("_Shadow3rdColorTex", "_Shadow3rdColor", isColor: true, featureToggleProp: "_UseShadow", isShadowColorTex: true, supportsBlobBake: false),
            new SecondarySlotSpec("_RimColorTex", "_RimColor", isColor: true, featureToggleProp: "_UseRim", supportsBlobBake: true),
            new SecondarySlotSpec("_RimShadeMask", "_RimShadeBorder", isColor: false, featureToggleProp: "_UseRimShade", supportsBlobBake: false),
            new SecondarySlotSpec("_BacklightColorTex", "_BacklightColor", isColor: true, featureToggleProp: "_UseBacklight", supportsBlobBake: true),
            new SecondarySlotSpec("_OutlineTex", "_OutlineColor", isColor: true, featureToggleProp: null, supportsBlobBake: false),
            new SecondarySlotSpec("_OutlineWidthMask", "_OutlineWidth", isColor: false, featureToggleProp: null, supportsBlobBake: true),
            new SecondarySlotSpec("_SmoothnessTex", "_Smoothness", isColor: false, featureToggleProp: "_UseReflection", supportsBlobBake: false),
            new SecondarySlotSpec("_MetallicGlossMap", "_Metallic", isColor: false, featureToggleProp: "_UseReflection", supportsBlobBake: false),
            new SecondarySlotSpec("_ReflectionColorTex", "_ReflectionColor", isColor: true, featureToggleProp: "_UseReflection", supportsBlobBake: false)
        };

        /// <summary>
        /// Single source of truth for collecting all eligible standard lilToon materials (including inactive GameObjects
        /// and auxiliary/option parts) plus skipped non-lilToon / special lilToon materials across an avatar hierarchy.
        /// Used identically by PreBakeAllEligibleMaterials, TexZeroPlugin.Execute, TexZeroPreviewFilter, and Inspector Scan.
        /// </summary>
        public static void CollectAvatarMaterials(
            GameObject avatarRoot,
            out Dictionary<Material, List<(Renderer renderer, int submeshIndex)>> materialUsers,
            out List<Material> orderedMaterials,
            out List<Material> skippedNonLilToonMaterials)
        {
            CollectAvatarMaterials(
                avatarRoot,
                out materialUsers,
                out orderedMaterials,
                out skippedNonLilToonMaterials,
                out _);
        }

        public static void CollectAvatarMaterials(
            GameObject avatarRoot,
            out Dictionary<Material, List<(Renderer renderer, int submeshIndex)>> materialUsers,
            out List<Material> orderedMaterials,
            out List<Material> skippedNonLilToonMaterials,
            out List<TexZeroSkippedMaterialEntry> skippedEntries)
        {
            materialUsers = new Dictionary<Material, List<(Renderer renderer, int submeshIndex)>>();
            orderedMaterials = new List<Material>();
            skippedNonLilToonMaterials = new List<Material>();
            skippedEntries = new List<TexZeroSkippedMaterialEntry>();
            if (avatarRoot == null) return;

            var seenSkipped = new HashSet<Material>();
            var seenEffectPairs = new HashSet<(Material, string)>();
            Renderer[] renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
            for (int rIdx = 0; rIdx < renderers.Length; rIdx++)
            {
                Renderer r = renderers[rIdx];
                if (r == null) continue;
                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;

                // Phase 15: Safely auto-skip ParticleSystemRenderer / TrailRenderer / LineRenderer / SpriteRenderer
                // (even when sharing a lilToon material with a SkinnedMeshRenderer, the effect renderer keeps its original material untouched!)
                if (!TexZeroShaderResolver.IsEligibleMeshRenderer(r))
                {
                    string rendTypeName = r.GetType().Name;
                    string skipCode = TexZeroLilToonPolicy.BuildEffectRendererSkipCode(rendTypeName);
                    for (int sm = 0; sm < mats.Length; sm++)
                    {
                        Material m = mats[sm];
                        if (m == null) continue;
                        if (seenEffectPairs.Add((m, rendTypeName)))
                        {
                            skippedEntries.Add(new TexZeroSkippedMaterialEntry
                            {
                                Material = m,
                                MaterialName = m.name,
                                ShaderName = m.shader != null ? m.shader.name : "<null>",
                                Category = TexZeroSkipCategory.EffectRenderer,
                                SkipCode = skipCode,
                                Reason = $"Effect renderer '{r.name}' ({rendTypeName}) is auto-protected; original material preserved."
                            });
                        }
                    }
                    continue;
                }

                for (int sm = 0; sm < mats.Length; sm++)
                {
                    Material m = mats[sm];
                    if (m == null) continue;
                    TexZeroShaderEligibilityResult eval = TexZeroShaderResolver.EvaluateMaterialShader(m);
                    if (!eval.IsEligible)
                    {
                        if (seenSkipped.Add(m))
                        {
                            skippedNonLilToonMaterials.Add(m);
                            skippedEntries.Add(new TexZeroSkippedMaterialEntry
                            {
                                Material = m,
                                MaterialName = m.name,
                                ShaderName = m.shader != null ? m.shader.name : "<null>",
                                Category = eval.SkipCategory,
                                SkipCode = eval.SkipCode,
                                Reason = eval.Reason
                            });
                        }
                        continue;
                    }
                    if (!materialUsers.TryGetValue(m, out var list))
                    {
                        list = new List<(Renderer, int)>();
                        materialUsers[m] = list;
                        orderedMaterials.Add(m);
                    }
                    list.Add((r, sm));
                }
            }
        }

        /// <summary>
        /// Phase 12 deterministic single-threaded focal Face/Eye material selector for HybridFaceTex2D_ZeroRest.
        /// Uses image statistics (bimodal smooth-skin + compact dark eye/lash cluster) and BlendShape count as primary axes.
        /// </summary>
        public static Material ResolveAvatarFocalFaceMaterial(
            TexZeroAvatarOptimizer optimizer,
            IReadOnlyList<Material> orderedMaterials = null,
            Dictionary<Material, List<(Renderer renderer, int submeshIndex)>> materialUsers = null)
        {
            if (optimizer == null) return null;
            if (optimizer.HybridFocalTex2DMaterial != null)
                return optimizer.HybridFocalTex2DMaterial;

            List<Material> mats;
            Dictionary<Material, List<(Renderer renderer, int submeshIndex)>> usersMap = materialUsers;

            if (orderedMaterials != null && orderedMaterials.Count > 0)
            {
                mats = new List<Material>(orderedMaterials);
            }
            else
            {
                mats = new List<Material>();
                usersMap = new Dictionary<Material, List<(Renderer renderer, int submeshIndex)>>();
                Renderer[] renderers = optimizer.GetComponentsInChildren<Renderer>(true);
                for (int r = 0; r < renderers.Length; r++)
                {
                    Renderer rend = renderers[r];
                    if (rend == null || !TexZeroShaderResolver.IsEligibleMeshRenderer(rend)) continue;
                    Material[] shared = rend.sharedMaterials;
                    if (shared == null) continue;
                    for (int sm = 0; sm < shared.Length; sm++)
                    {
                        Material m = shared[sm];
                        if (m == null || !TexZeroShaderResolver.IsLilToonCompatible(m)) continue;
                        if (!usersMap.TryGetValue(m, out var list))
                        {
                            list = new List<(Renderer, int)>();
                            usersMap[m] = list;
                            mats.Add(m);
                        }
                        list.Add((rend, sm));
                    }
                }
            }

            if (mats.Count == 0) return null;

            var candidates = new List<HybridFocalCandidate>(mats.Count);
            for (int i = 0; i < mats.Count; i++)
            {
                Material m = mats[i];
                Texture2D mainTex = m != null && m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") as Texture2D : null;
                RgbaImage analysisImg = mainTex != null ? TexZeroTextureReader.ReadRgbaImage(mainTex, 256) : null;
                int maxBlendShapes = 0;
                if (m != null && usersMap != null && usersMap.TryGetValue(m, out var uList))
                {
                    for (int u = 0; u < uList.Count; u++)
                    {
                        if (uList[u].renderer is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                        {
                            if (smr.sharedMesh.blendShapeCount > maxBlendShapes)
                                maxBlendShapes = smr.sharedMesh.blendShapeCount;
                        }
                    }
                }
                candidates.Add(new HybridFocalCandidate(
                    m != null ? m.name : string.Empty,
                    mainTex != null ? mainTex.name : string.Empty,
                    analysisImg,
                    maxBlendShapes));
            }

            int idx = HybridMaterialClassifier.SelectFocalFaceMaterialIndex(candidates);
            return (idx >= 0 && idx < mats.Count) ? mats[idx] : null;
        }

        private static bool MatchesFocalMaterial(Material candidateIdentity, Material focalMat)
        {
            if (candidateIdentity == null || focalMat == null) return false;
            if (candidateIdentity == focalMat) return true;

            // Handle NDMF cloned materials ("<orig>_TexZero" / "<orig>_TexZeroPreview")
            string cName = candidateIdentity.name ?? string.Empty;
            string fName = focalMat.name ?? string.Empty;
            if (cName == fName + "_TexZero" || cName == fName + "_TexZeroPreview")
            {
                Texture cTex = candidateIdentity.HasProperty("_MainTex") ? candidateIdentity.GetTexture("_MainTex") : null;
                Texture fTex = focalMat.HasProperty("_MainTex") ? focalMat.GetTexture("_MainTex") : null;
                if (cTex == fTex) return true;
            }
            return false;
        }

        /// <summary>
        /// Builds the deterministic pre-bake / conversion plan for a material, incorporating
        /// Auto mode analysis, Phase 12 Hybrid classification, Active-UV tight crop, Secondary slot policies, and FX Animator Guards.
        /// </summary>
        public static TexZeroMaterialBakePlan BuildBakePlan(
            Material srcMat,
            TexZeroAvatarOptimizer optimizer,
            TexZeroMaterialRule rule,
            List<(Renderer renderer, int submeshIndex)> users,
            TexZeroMaterialGuardInfo guard = null,
            Material resolvedFocalFaceMat = null,
            Material sourceMaterialIdentity = null)
        {
            var plan = new TexZeroMaterialBakePlan
            {
                SourceMaterial = srcMat,
                RenderVariant = TexZeroShaderResolver.ClassifyVariant(srcMat),
                Guard = guard,
                RespectGuard = optimizer.RespectAnimatorGuards && (rule == null || !rule.IgnoreAnimatorGuard),
                MainUvCrop = UvCropRect.Full
            };

            plan.Guard = guard;
            plan.RespectGuard = optimizer.RespectAnimatorGuards && (rule == null || !rule.IgnoreAnimatorGuard);
            plan.FeatureSnapshot = TexZeroShaderResolver.BuildFeatureSnapshot(srcMat, plan.RespectGuard ? guard : null);
            plan.FeatureCompatibility = TexZeroLilToonPolicy.EvaluateFeatureCompatibility(plan.FeatureSnapshot);
            bool respectFeatureGuard = optimizer.ProtectUnsupportedLilToonFeatures && (rule == null || !rule.IgnoreUnsupportedFeatureGuard);
            if (respectFeatureGuard && !plan.FeatureCompatibility.IsFullySupported)
            {
                plan.UnsupportedFeatureBlocked = true;
                plan.RequestedMainMode = rule != null ? rule.MainTexMode : optimizer.DefaultMainTexMode;
                plan.EffectiveMainMode = TexZeroMode.KeepTexture;
                plan.BakedMainKind = BakedMainEncodingKind.KeepTexture;
                plan.UsesDataTexture = false;
                plan.UseRepackedUv = false;
                plan.GuardNote = plan.FeatureCompatibility.SkipCode;
                plan.AutoReason = plan.FeatureCompatibility.Reason;
                return plan;
            }

            optimizer.ResolveSecondaryPoliciesForMaterial(rule, out plan.MaskPolicy, out plan.EmissionPolicy, out plan.NormalPolicy);
            TexZeroPresetSettings preset = TexZeroPresetSettings.ForPreset(optimizer.QualityPreset);
            AutoThresholds thresholds = optimizer.BuildAutoThresholds();
            TexZeroPaletteFilterMode filterPref = rule != null ? rule.PaletteFilter : optimizer.DefaultPaletteFilter;
            plan.RequestedMainMode = rule != null ? rule.MainTexMode : optimizer.DefaultMainTexMode;
            plan.BlockFilter = optimizer.ResolveBlockFilter(rule);
            plan.EnableAntiMosaic = optimizer.ResolveAntiMosaic(rule, out plan.AntiMosaicStrength);
            plan.SuperResMode = optimizer.ResolveSuperRes(rule, out plan.SuperResStrength);
            plan.MicroNormalStrength = optimizer.ResolveMicroNormalStrength(rule);
            plan.GpuPerfTier = optimizer.ResolveGpuPerfTier(rule);
            plan.ProceduralDetailFastApprox = optimizer.ResolveProceduralDetailFastApprox(rule);
            plan.EnableCrispColorBoundary = optimizer.ResolveCrispColorBoundary(rule, out plan.CrispEdgeStrength, out plan.CrispEdgeThreshold);
            plan.CrispBoundaryVersion = optimizer.ResolveCrispBoundaryVersion(rule);
            plan.Tex2DTargetResolution = optimizer.ResolveTex2DTargetResolution(rule);
            plan.DownscaleSecondarySlotsInTex2DCrispEdge = optimizer.ResolveTex2DCrispDownscaleSecondaries(rule);
            plan.DataTexBudget = optimizer.ResolveDataTexBudget(rule);
            plan.DataTexMaxSourceResolution = optimizer.ResolveDataTexMaxSourceResolution(rule);
            plan.RuntimeLodOptimization = optimizer.RuntimeLodOptimization;
            plan.DctPreset = rule != null ? rule.DctPreset : optimizer.DefaultDctPreset;

            Texture2D mainTex = srcMat.HasProperty("_MainTex") ? srcMat.GetTexture("_MainTex") as Texture2D : null;
            plan.MainTex = mainTex;
            // Always use sourceMaterialIdentity (pre-clone name without "_TexZero" / "_TexZeroPreview") for name-based checks
            // so PreBake, NDMF Build, and Live Preview produce 100% identical plans and CompositeBakeHashes!
            Material identityMatForChecks = sourceMaterialIdentity != null ? sourceMaterialIdentity : srcMat;
            plan.ProceduralDetailMode = optimizer.ResolveProceduralDetail(
                rule, identityMatForChecks, mainTex, out plan.ProceduralDetailStrength, out plan.ProceduralDetailReason);
            plan.OutlineSharesMain = mainTex != null && srcMat.HasProperty("_OutlineTex") && srcMat.GetTexture("_OutlineTex") == mainTex;

            bool hasMeshUsers = users != null && users.Count > 0;
            TexZeroMode effectiveMain = plan.RequestedMainMode;
            RgbaImage analysisImg = null;

            if (mainTex == null)
            {
                effectiveMain = TexZeroMode.KeepTexture;
            }
            else
            {
                analysisImg = TexZeroTextureReader.ReadRgbaImage(mainTex, 256);
                if (analysisImg == null)
                {
                    effectiveMain = TexZeroMode.KeepTexture;
                }
                else
                {
                    plan.MainTexHash = analysisImg.ComputeContentHashHex();
                    ImageAnalysisMetrics metrics = ImageAnalyzer.Analyze(analysisImg, mainTex.width, mainTex.height);
                    plan.PaletteBilinear = ResolvePaletteBilinear(filterPref, metrics);

                    if (effectiveMain == TexZeroMode.Auto)
                    {
                        if (optimizer.IsDelicateProtectedMaterial(identityMatForChecks, mainTex))
                        {
                            effectiveMain = TexZeroMode.KeepTexture;
                            plan.AutoReason = optimizer.OptimizationProfile + " protected delicate part (" + mainTex.name + ")";
                        }
                        else
                        {
                            AutoModeDecision dec = ImageAnalyzer.DecideAutoMode(
                                analysisImg, mainTex.width, mainTex.height, hasMeshUsers, thresholds,
                                TexZeroTextureReader.InferMemoryFormat(mainTex), mainTex.mipmapCount > 1);
                            effectiveMain = dec.RecommendedMode;
                            plan.AutoReason = "Auto -> " + effectiveMain + " (" + dec.Reason + ")";
                        }
                    }
                    else if (effectiveMain == TexZeroMode.AutoHybridZeroTex)
                    {
                        plan.HybridClassification = HybridMaterialClassifier.ClassifyZeroTex(analysisImg);
                        effectiveMain = plan.HybridClassification.RecommendedZeroTexMode;
                        plan.AutoReason = "AutoHybridZeroTex -> " + effectiveMain + " [" + plan.HybridClassification.BuildSummary() + "]";
                    }
                    else if (effectiveMain == TexZeroMode.AutoHybridDataTex)
                    {
                        plan.HybridClassification = HybridMaterialClassifier.ClassifyZeroTex(analysisImg);
                        effectiveMain = plan.HybridClassification.RecommendedZeroTexMode == TexZeroMode.AdaptiveVqBc1_1024
                            ? TexZeroMode.AdaptiveVqBc1DataTex
                            : TexZeroMode.YCoCgResidualDataTex;
                        plan.AutoReason = $"AutoHybridDataTex({plan.DataTexBudget}) -> {effectiveMain} [{plan.HybridClassification.BuildSummary()}]";
                    }
                    else if (effectiveMain == TexZeroMode.HybridFaceTex2D_DataTexRest)
                    {
                        plan.HybridClassification = HybridMaterialClassifier.ClassifyZeroTex(analysisImg);
                        Material focalMat = resolvedFocalFaceMat != null
                            ? resolvedFocalFaceMat
                            : ResolveAvatarFocalFaceMaterial(optimizer);
                        Material identityMat = sourceMaterialIdentity != null ? sourceMaterialIdentity : srcMat;
                        if (MatchesFocalMaterial(identityMat, focalMat))
                        {
                            plan.IsHybridFocalFace = true;
                            effectiveMain = TexZeroMode.Tex2DCrispEdge;
                            plan.Tex2DTargetResolution = optimizer.ResolveHybridFocalTex2DResolution(rule);
                            if (rule == null || !rule.OverrideCrispColorBoundary)
                            {
                                plan.EnableCrispColorBoundary = true;
                                plan.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
                                if (plan.CrispEdgeStrength <= 0.001f)
                                    plan.CrispEdgeStrength = optimizer.CrispEdgeStrength > 0.001f ? optimizer.CrispEdgeStrength : 0.85f;
                            }
                            plan.AutoReason = $"HybridFocalFace -> Tex2DCrispEdge({plan.Tex2DTargetResolution}) [{plan.HybridClassification.BuildSummary()}]";
                        }
                        else
                        {
                            effectiveMain = plan.HybridClassification.RecommendedZeroTexMode == TexZeroMode.AdaptiveVqBc1_1024
                                ? TexZeroMode.AdaptiveVqBc1DataTex
                                : TexZeroMode.YCoCgResidualDataTex;
                            plan.AutoReason = $"HybridDataTexRest({plan.DataTexBudget}) -> {effectiveMain} [{plan.HybridClassification.BuildSummary()}]";
                        }
                    }
                    else if (effectiveMain == TexZeroMode.HybridFaceTex2D_ZeroRest)
                    {
                        plan.HybridClassification = HybridMaterialClassifier.ClassifyZeroTex(analysisImg);
                        Material focalMat = resolvedFocalFaceMat != null
                            ? resolvedFocalFaceMat
                            : ResolveAvatarFocalFaceMaterial(optimizer);
                        Material identityMat = sourceMaterialIdentity != null ? sourceMaterialIdentity : srcMat;
                        if (MatchesFocalMaterial(identityMat, focalMat))
                        {
                            plan.IsHybridFocalFace = true;
                            effectiveMain = TexZeroMode.Tex2DCrispEdge;
                            plan.Tex2DTargetResolution = optimizer.ResolveHybridFocalTex2DResolution(rule);
                            if (rule == null || !rule.OverrideCrispColorBoundary)
                            {
                                plan.EnableCrispColorBoundary = true;
                                plan.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
                                if (plan.CrispEdgeStrength <= 0.001f)
                                    plan.CrispEdgeStrength = optimizer.CrispEdgeStrength > 0.001f ? optimizer.CrispEdgeStrength : 0.85f;
                            }
                            plan.AutoReason = $"HybridFocalFace -> Tex2DCrispEdge({plan.Tex2DTargetResolution}) [{plan.HybridClassification.BuildSummary()}]";
                        }
                        else
                        {
                            effectiveMain = plan.HybridClassification.RecommendedZeroTexMode;
                            plan.AutoReason = $"HybridZeroRest -> {effectiveMain} [{plan.HybridClassification.BuildSummary()}]";
                        }
                    }
                }
            }

            // Apply FX Animator Guard constraints to MainTex
            effectiveMain = TexZeroGuardPolicy.ApplyMainTexGuard(
                effectiveMain, plan.Guard, plan.RespectGuard, out bool disableUvCrop, out string guardNote);
            plan.GuardNote = guardNote;
            plan.EffectiveMainMode = effectiveMain;

            if (effectiveMain == TexZeroMode.BlockBC1Shader) plan.BakedMainKind = BakedMainEncodingKind.BlockBC1;
            else if (effectiveMain == TexZeroMode.VqBc1Shader) plan.BakedMainKind = BakedMainEncodingKind.VqBc1;
            else if (effectiveMain == TexZeroMode.PackedPaletteShader) plan.BakedMainKind = BakedMainEncodingKind.PackedPalette;
            else if (effectiveMain == TexZeroMode.BlockDctShader) plan.BakedMainKind = BakedMainEncodingKind.BlockDct;
            else if (effectiveMain == TexZeroMode.AdaptiveVqBc1_1024) plan.BakedMainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024;
            else if (effectiveMain == TexZeroMode.AdaptiveDct_1024) plan.BakedMainKind = BakedMainEncodingKind.AdaptiveDct_1024;
            else if (effectiveMain == TexZeroMode.YCoCgResidual1024) plan.BakedMainKind = BakedMainEncodingKind.YCoCgResidual1024;
            else if (effectiveMain == TexZeroMode.YCoCgResidualDataTex)
            {
                plan.UsesDataTexture = true;
                plan.BakedMainKind = BakedMainEncodingKind.YCoCgResidual1024;
            }
            else if (effectiveMain == TexZeroMode.AdaptiveVqBc1DataTex)
            {
                plan.UsesDataTexture = true;
                plan.BakedMainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024;
            }
            else if (effectiveMain == TexZeroMode.EdgeSplitSmoothBaked) plan.BakedMainKind = BakedMainEncodingKind.EdgeSplitSmoothBaked;
            else if (effectiveMain == TexZeroMode.TiledGaussian2DBaked) plan.BakedMainKind = BakedMainEncodingKind.TiledGaussian2DBaked;
            else if (effectiveMain == TexZeroMode.DiffusionCurvesBaked) plan.BakedMainKind = BakedMainEncodingKind.DiffusionCurvesBaked;
            else plan.BakedMainKind = BakedMainEncodingKind.KeepTexture;

            if (filterPref == TexZeroPaletteFilterMode.Auto)
            {
                if (plan.BakedMainKind == BakedMainEncodingKind.BlockDct ||
                    plan.BakedMainKind == BakedMainEncodingKind.AdaptiveDct_1024)
                    plan.PaletteBilinear = plan.BlockFilter != TexZeroBlockFilter.Point1Sample;
                else if (plan.BakedMainKind == BakedMainEncodingKind.BlockBC1 ||
                         plan.BakedMainKind == BakedMainEncodingKind.VqBc1 ||
                         plan.BakedMainKind == BakedMainEncodingKind.AdaptiveVqBc1_1024 ||
                         plan.BakedMainKind == BakedMainEncodingKind.YCoCgResidual1024)
                    plan.PaletteBilinear = plan.BlockFilter != TexZeroBlockFilter.Point1Sample;
            }

            // Shared UV safety check for Importance UV Repack & Active-UV Crop
            bool supportsUvOptimization =
                plan.BakedMainKind == BakedMainEncodingKind.BlockBC1 ||
                plan.BakedMainKind == BakedMainEncodingKind.VqBc1 ||
                plan.BakedMainKind == BakedMainEncodingKind.BlockDct ||
                plan.BakedMainKind == BakedMainEncodingKind.AdaptiveVqBc1_1024 ||
                plan.BakedMainKind == BakedMainEncodingKind.AdaptiveDct_1024 ||
                plan.BakedMainKind == BakedMainEncodingKind.YCoCgResidual1024 ||
                plan.BakedMainKind == BakedMainEncodingKind.EdgeSplitSmoothBaked ||
                plan.BakedMainKind == BakedMainEncodingKind.TiledGaussian2DBaked ||
                plan.BakedMainKind == BakedMainEncodingKind.DiffusionCurvesBaked;

            bool hasScrollRotate = srcMat.HasProperty("_MainTex_ScrollRotate") && srcMat.GetVector("_MainTex_ScrollRotate").sqrMagnitude > 1e-6f;
            Vector2 mainScale = srcMat.HasProperty("_MainTex") ? srcMat.GetTextureScale("_MainTex") : Vector2.one;
            Vector2 mainOff = srcMat.HasProperty("_MainTex") ? srcMat.GetTextureOffset("_MainTex") : Vector2.zero;
            bool identitySt = Mathf.Approximately(mainScale.x, 1f) && Mathf.Approximately(mainScale.y, 1f) &&
                              Mathf.Approximately(mainOff.x, 0f) && Mathf.Approximately(mainOff.y, 0f);

            // VertexColorBake samples raw vertex UV0 and cannot represent tiled/offset _MainTex_ST or scrolling UVs.
            if (effectiveMain == TexZeroMode.VertexColorBake && (!identitySt || hasScrollRotate))
            {
                effectiveMain = TexZeroMode.KeepTexture;
                plan.EffectiveMainMode = TexZeroMode.KeepTexture;
                plan.BakedMainKind = BakedMainEncodingKind.KeepTexture;
                plan.GuardNote = string.IsNullOrEmpty(plan.GuardNote)
                    ? "Avoided VertexColorBake due to non-identity _MainTex_ST / scroll (using KeepTexture)"
                    : plan.GuardNote + "; Avoided VertexColorBake due to non-identity _MainTex_ST";
            }

            // 1. Importance-Based UV Repacking (writes to UV0 directly when safe -> +0 B mesh overhead, else UV3 fallback!)
            bool wantUvRepack = optimizer.ResolveUvRepack(rule);
            bool allowUv3Fallback = !(plan.FeatureSnapshot != null ? plan.FeatureSnapshot.UsesUv3Channel : IsMaterialUsingUv3(srcMat));
            if (wantUvRepack && supportsUvOptimization && !disableUvCrop && hasMeshUsers &&
                analysisImg != null && !hasScrollRotate && identitySt)
            {
                List<UvSubmeshInput> subInputs = TexZeroTextureReader.ExtractSubmeshUvInputs(users, out List<Mesh> uniqueMeshes);
                if (subInputs.Count > 0)
                {
                    bool useNative2048Repack = plan.UsesDataTexture &&
                                               plan.DataTexMaxSourceResolution == TexZeroMaxSourceResolution.Max2048 &&
                                               plan.MainTex != null &&
                                               Math.Max(plan.MainTex.width, plan.MainTex.height) >= 2048;
                    int repackTargetRes = useNative2048Repack ? 2048 : preset.UvRepackResolution;
                    int repackPad = useNative2048Repack ? Math.Max(preset.UvRepackPadding * 2, 8) : preset.UvRepackPadding;
                    string layoutKey = BuildRepackCacheKey(plan.MainTexHash, subInputs, repackTargetRes, repackPad);
                    UvRepackLayout layout = TexZeroEncodingCache.GetOrComputeRepackLayout(
                        layoutKey, subInputs, analysisImg, repackTargetRes, repackPad);
                    if (layout != null && !layout.WasSkipped && layout.MeshRemaps.Count > 0)
                    {
                        plan.UseRepackedUv = true;
                        plan.RepackLayout = layout;
                        plan.RepackSubmeshInputs = subInputs;
                        plan.RepackSourceMeshes = uniqueMeshes;
                        plan.MainUvCrop = UvCropRect.Full;
                    }
                }
            }

            // 2. Fallback to Active-UV Tight Crop when UV Repack is not active
            ResolvedProfilePolicies profilePol = optimizer.ResolveProfilePolicies();
            if (!plan.UseRepackedUv && profilePol.EnableActiveUvCrop && !disableUvCrop && hasMeshUsers &&
                supportsUvOptimization && !hasScrollRotate && identitySt)
            {
                List<Float2> activeUvs = TexZeroTextureReader.ExtractActiveSubmeshUvs(users);
                int targetRes = (plan.BakedMainKind == BakedMainEncodingKind.AdaptiveVqBc1_1024 ||
                                 plan.BakedMainKind == BakedMainEncodingKind.AdaptiveDct_1024 ||
                                 plan.BakedMainKind == BakedMainEncodingKind.YCoCgResidual1024 ||
                                 plan.BakedMainKind == BakedMainEncodingKind.EdgeSplitSmoothBaked ||
                                 plan.BakedMainKind == BakedMainEncodingKind.TiledGaussian2DBaked ||
                                 plan.BakedMainKind == BakedMainEncodingKind.DiffusionCurvesBaked)
                    ? (plan.UsesDataTexture && plan.DataTexMaxSourceResolution == TexZeroMaxSourceResolution.Max2048 ? 2048 : 1024)
                    : (plan.BakedMainKind == BakedMainEncodingKind.VqBc1
                        ? preset.VqBc1Resolution
                        : (plan.BakedMainKind == BakedMainEncodingKind.BlockDct && plan.DctPreset == TexZeroDctPreset.Dct512_1bpp
                            ? 512
                            : preset.BlockBc1Resolution));
                plan.MainUvCrop = UvCropRect.ComputeFromUvs(activeUvs, targetRes);
            }

            // Plan secondary slots eligible for BakeToShader / BakeToPackedNormal
            // (Skip secondary baking if material swap guard triggered, or if Main uses fixed shader modes Solid/2DGS/MLP/VCol)
            bool mainUsesFixedNonBlob =
                effectiveMain == TexZeroMode.SolidColor ||
                effectiveMain == TexZeroMode.Parametric2DGS ||
                effectiveMain == TexZeroMode.TinyNeuralMLP ||
                effectiveMain == TexZeroMode.VertexColorBake ||
                effectiveMain == TexZeroMode.EdgeSplitSmoothFixed ||
                effectiveMain == TexZeroMode.DiffusionCurvesFixed ||
                effectiveMain == TexZeroMode.Tex2DCrispEdge;

            bool allowSecondaryBlobBake = !(plan.RespectGuard && plan.Guard != null && plan.Guard.HasMaterialSwap);

            // If Main is a fixed shader mode AND we have BakeToShader secondary slots, upgrade Main to BlockBC1
            // so everything packs cleanly into ONE SM5.0 blob shader (only if MainTex exists and mode wasn't explicitly fixed).
            if (mainUsesFixedNonBlob && allowSecondaryBlobBake && plan.RequestedMainMode == TexZeroMode.Auto &&
                HasAnyBakeableNonConstantSecondary(srcMat, plan, thresholds.SolidMaxAbsError))
            {
                plan.EffectiveMainMode = TexZeroMode.BlockBC1Shader;
                plan.BakedMainKind = BakedMainEncodingKind.BlockBC1;
                mainUsesFixedNonBlob = false;
            }

            if (allowSecondaryBlobBake && !mainUsesFixedNonBlob)
            {
                CollectBakeableSecondarySlots(srcMat, plan, preset, thresholds.SolidMaxAbsError);
            }

            // Phase 6: Decide whether UV Repack can directly overwrite UV0 (+0 bytes mesh overhead!) or must use UV3
            if (plan.UseRepackedUv)
            {
                bool canOverwriteUv0 =
                    optimizer.UvRepackChannelMode == TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures &&
                    CanSafelyOverwriteUv0(srcMat, plan, users, thresholds.SolidMaxAbsError);
                if (canOverwriteUv0)
                {
                    plan.UseUv0Overwrite = true;
                }
                else if (!allowUv3Fallback)
                {
                    // UV3 is already occupied by the material AND UV0 overwrite isn't safe -> disable UV repack safely
                    plan.UseRepackedUv = false;
                    plan.UseUv0Overwrite = false;
                    plan.RepackLayout = null;
                }
            }

            if (plan.ProceduralDetailMode != TexZeroProceduralDetailMode.Off && analysisImg != null)
            {
                ProceduralMicroDetailAnalysis mdAnalysis = ProceduralMicroDetailAnalyzer.Analyze(
                    analysisImg, plan.ProceduralDetailMode, plan.ProceduralDetailReason);
                plan.MicroDetailParams = mdAnalysis.ToShaderParamsVector();
            }

            plan.ActiveFeatures = ComputeMinimalLilFeatures(srcMat, plan);
            plan.CompositeBakeHash = ComputeCompositeBakeHash(plan, optimizer);
            return plan;
        }

        /// <summary>
        /// Prunes unused LIL_FEATURE_* defines from pre-baked shaders based on the source material's active toggles,
        /// assigned textures, baked secondary slots, and FX Animator Guards (minimizing compiled shader variants &amp; ALU).
        /// </summary>
        private static BakedLilFeatureMask ComputeMinimalLilFeatures(Material mat, TexZeroMaterialBakePlan plan)
        {
            BakedLilFeatureMask f = BakedLilFeatureMask.None;
            TexZeroMaterialGuardInfo g = plan.RespectGuard ? plan.Guard : null;
            bool anim(string p) => g != null && g.IsPropertyAnimated(p);
            bool hasTex(string p) => mat.HasProperty(p) && mat.GetTexture(p) != null;
            bool isBaked(string p)
            {
                for (int i = 0; i < plan.BakedSecondarySlots.Count; i++)
                    if (plan.BakedSecondarySlots[i].PropertyName == p) return true;
                return false;
            }

            if ((mat.HasProperty("_MainTex_ScrollRotate") && mat.GetVector("_MainTex_ScrollRotate").sqrMagnitude > 1e-6f) || anim("_MainTex_ScrollRotate"))
                f |= BakedLilFeatureMask.AnimateMainUv;

            if (mat.HasProperty("_MainTexHSVG"))
            {
                Vector4 hsvg = mat.GetVector("_MainTexHSVG");
                if (Mathf.Abs(hsvg.x) > 1e-4f || Mathf.Abs(hsvg.y - 1f) > 1e-4f || Mathf.Abs(hsvg.z - 1f) > 1e-4f || Mathf.Abs(hsvg.w - 1f) > 1e-4f || anim("_MainTexHSVG"))
                    f |= BakedLilFeatureMask.MainToneCorrection;
            }
            if ((mat.HasProperty("_MainGradationStrength") && mat.GetFloat("_MainGradationStrength") > 1e-4f) || anim("_MainGradationStrength"))
                f |= BakedLilFeatureMask.MainGradationMap;

            if (IsFeatureActive(mat, "_UseMain2ndTex") || anim("_UseMain2ndTex") || anim("_Color2nd"))
                f |= BakedLilFeatureMask.Main2nd;
            if (IsFeatureActive(mat, "_UseMain3rdTex") || anim("_UseMain3rdTex") || anim("_Color3rd"))
                f |= BakedLilFeatureMask.Main3rd;

            if (IsFeatureActive(mat, "_AlphaMaskMode") || isBaked("_AlphaMask") ||
                anim("_AlphaMaskMode") || anim("_AlphaMaskValue") || anim("_AlphaMaskScale") ||
                anim("_AlphaMask_ST") || anim("_AlphaMaskScaleOffset"))
                f |= BakedLilFeatureMask.AlphaMask;

            if (IsFeatureActive(mat, "_UseShadow") || anim("_UseShadow") || anim("_ShadowColor") || anim("_ShadowStrength"))
            {
                f |= BakedLilFeatureMask.Shadow;
                if ((mat.HasProperty("_Shadow3rdColor") && mat.GetColor("_Shadow3rdColor").a > 1e-4f) || anim("_Shadow3rdColor"))
                    f |= BakedLilFeatureMask.Shadow3rd;
                if (hasTex("_ShadowStrengthMask") || isBaked("_ShadowStrengthMask")) f |= BakedLilFeatureMask.ShadowStrengthMask;
                if (hasTex("_ShadowBorderMask")) f |= BakedLilFeatureMask.ShadowBorderMask;
                if (hasTex("_ShadowBlurMask")) f |= BakedLilFeatureMask.ShadowBlurMask;
                if (hasTex("_ShadowColorTex") || hasTex("_Shadow2ndColorTex") || hasTex("_Shadow3rdColorTex") || isBaked("_ShadowColorTex"))
                    f |= BakedLilFeatureMask.ShadowColorTex;
            }

            if (IsFeatureActive(mat, "_UseRimShade") || anim("_UseRimShade")) f |= BakedLilFeatureMask.RimShade;
            if (IsFeatureActive(mat, "_UseBacklight") || anim("_UseBacklight"))
            {
                f |= BakedLilFeatureMask.Backlight;
                if (hasTex("_BacklightColorTex") || isBaked("_BacklightColorTex")) f |= BakedLilFeatureMask.BacklightColorTex;
            }

            if (IsFeatureActive(mat, "_UseReflection") || anim("_UseReflection"))
            {
                f |= BakedLilFeatureMask.Reflection;
                if (hasTex("_SmoothnessTex")) f |= BakedLilFeatureMask.SmoothnessTex;
                if (hasTex("_MetallicGlossMap")) f |= BakedLilFeatureMask.MetallicGlossMap;
                if (hasTex("_ReflectionColorTex")) f |= BakedLilFeatureMask.ReflectionColorTex;
            }

            if (IsFeatureActive(mat, "_UseMatCap") || anim("_UseMatCap") || anim("_MatCapBlend"))
            {
                f |= BakedLilFeatureMask.MatCap;
                if (hasTex("_MatCapTex")) f |= BakedLilFeatureMask.MatCapTex;
                if (hasTex("_MatCapBlendMask") || isBaked("_MatCapBlendMask")) f |= BakedLilFeatureMask.MatCapBlendMask;
            }
            if (IsFeatureActive(mat, "_UseMatCap2nd") || anim("_UseMatCap2nd") || anim("_MatCap2ndBlend"))
            {
                f |= BakedLilFeatureMask.MatCap2nd;
                if (hasTex("_MatCap2ndTex")) f |= BakedLilFeatureMask.MatCap2ndTex;
                if (hasTex("_MatCap2ndBlendMask")) f |= BakedLilFeatureMask.MatCap2ndBlendMask;
            }

            if (IsFeatureActive(mat, "_UseRim") || anim("_UseRim") || anim("_RimColor"))
            {
                f |= BakedLilFeatureMask.RimLight;
                if (hasTex("_RimColorTex") || isBaked("_RimColorTex")) f |= BakedLilFeatureMask.RimColorTex;
            }

            bool willStripEmission = plan.EmissionPolicy == TexZeroEmissionPolicy.Strip &&
                TexZeroGuardPolicy.CanStripOrFoldEmission(g, plan.RespectGuard, "_EmissionMap", "_UseEmission", "_EmissionColor", isSecondaryEmission: false);
            if (!willStripEmission && (IsFeatureActive(mat, "_UseEmission") || anim("_UseEmission") ||
                anim("_EmissionColor") || anim("_EmissionBlend") || anim("_EmissionStrength") || anim("_EmissionMainStrength")))
            {
                f |= BakedLilFeatureMask.Emission1st;
                if (hasTex("_EmissionMap") || isBaked("_EmissionMap")) f |= BakedLilFeatureMask.EmissionMap;
                if (hasTex("_EmissionBlendMask") || isBaked("_EmissionBlendMask")) f |= BakedLilFeatureMask.EmissionBlendMask;
                if ((mat.HasProperty("_EmissionMap_ScrollRotate") && mat.GetVector("_EmissionMap_ScrollRotate").sqrMagnitude > 1e-6f) || anim("_EmissionMap_ScrollRotate"))
                    f |= BakedLilFeatureMask.AnimateEmissionUv;
                if ((mat.HasProperty("_EmissionBlendMask_ScrollRotate") && mat.GetVector("_EmissionBlendMask_ScrollRotate").sqrMagnitude > 1e-6f) || anim("_EmissionBlendMask_ScrollRotate"))
                    f |= BakedLilFeatureMask.AnimateEmissionMaskUv;
            }

            bool willStripEmission2nd = plan.EmissionPolicy == TexZeroEmissionPolicy.Strip &&
                TexZeroGuardPolicy.CanStripOrFoldEmission(g, plan.RespectGuard, "_Emission2ndMap", "_UseEmission2nd", "_Emission2ndColor", isSecondaryEmission: true);
            if (!willStripEmission2nd && (IsFeatureActive(mat, "_UseEmission2nd") || anim("_UseEmission2nd") ||
                anim("_Emission2ndColor") || anim("_Emission2ndBlend")))
            {
                f |= BakedLilFeatureMask.Emission2nd;
                if (hasTex("_Emission2ndMap")) f |= BakedLilFeatureMask.Emission2ndMap;
                if (hasTex("_Emission2ndBlendMask")) f |= BakedLilFeatureMask.Emission2ndBlendMask;
                if ((mat.HasProperty("_Emission2ndMap_ScrollRotate") && mat.GetVector("_Emission2ndMap_ScrollRotate").sqrMagnitude > 1e-6f) || anim("_Emission2ndMap_ScrollRotate"))
                    f |= BakedLilFeatureMask.AnimateEmissionUv;
                if ((mat.HasProperty("_Emission2ndBlendMask_ScrollRotate") && mat.GetVector("_Emission2ndBlendMask_ScrollRotate").sqrMagnitude > 1e-6f) || anim("_Emission2ndBlendMask_ScrollRotate"))
                    f |= BakedLilFeatureMask.AnimateEmissionMaskUv;
            }

            bool willStripBump = plan.NormalPolicy == TexZeroNormalPolicy.StripToFlat &&
                TexZeroGuardPolicy.CanStripFeatureToggle(g, plan.RespectGuard, "_UseBumpMap", "_BumpScale") &&
                TexZeroGuardPolicy.CanBakeSecondarySlot(g, plan.RespectGuard, "_BumpMap");
            if (!willStripBump && (IsFeatureActive(mat, "_UseBumpMap") || anim("_UseBumpMap") || anim("_BumpScale")) && (hasTex("_BumpMap") || isBaked("_BumpMap")))
            {
                f |= BakedLilFeatureMask.Normal1st | BakedLilFeatureMask.BumpMap;
            }
            bool willStripBump2nd = plan.NormalPolicy == TexZeroNormalPolicy.StripToFlat &&
                TexZeroGuardPolicy.CanStripFeatureToggle(g, plan.RespectGuard, "_UseBump2ndMap", "_Bump2ndScale") &&
                TexZeroGuardPolicy.CanBakeSecondarySlot(g, plan.RespectGuard, "_Bump2ndMap");
            if (!willStripBump2nd && (IsFeatureActive(mat, "_UseBump2ndMap") || anim("_UseBump2ndMap") || anim("_Bump2ndScale")) && hasTex("_Bump2ndMap"))
            {
                f |= BakedLilFeatureMask.Normal2nd | BakedLilFeatureMask.Bump2ndMap;
                if (hasTex("_Bump2ndScaleMask")) f |= BakedLilFeatureMask.Bump2ndScaleMask;
            }
            if (plan.MicroNormalStrength > 0.001f || plan.ProceduralDetailMode != TexZeroProceduralDetailMode.Off)
            {
                f |= BakedLilFeatureMask.Normal1st;
            }

            bool hasOutline = plan.RenderVariant == LilToonRenderVariant.OpaqueOutline ||
                              plan.RenderVariant == LilToonRenderVariant.CutoutOutline ||
                              plan.RenderVariant == LilToonRenderVariant.TransparentOutline;
            if (hasOutline)
            {
                if (hasTex("_OutlineTex") || plan.OutlineSharesMain) f |= BakedLilFeatureMask.OutlineTex;
                if ((mat.HasProperty("_OutlineTex_ScrollRotate") && mat.GetVector("_OutlineTex_ScrollRotate").sqrMagnitude > 1e-6f) || anim("_OutlineTex_ScrollRotate"))
                    f |= BakedLilFeatureMask.AnimateOutlineUv;
                if (mat.HasProperty("_OutlineTexHSVG"))
                {
                    Vector4 hsvg = mat.GetVector("_OutlineTexHSVG");
                    if (Mathf.Abs(hsvg.x) > 1e-4f || Mathf.Abs(hsvg.y - 1f) > 1e-4f || Mathf.Abs(hsvg.z - 1f) > 1e-4f || Mathf.Abs(hsvg.w - 1f) > 1e-4f)
                        f |= BakedLilFeatureMask.OutlineToneCorrection;
                }
                if (hasTex("_OutlineWidthMask") && !isBaked("_OutlineWidthMask")) f |= BakedLilFeatureMask.OutlineWidthMask;
            }

            // Phase 16: On-demand Glitter, Dissolve (main + Main2nd/3rd), and AudioLink defines (0 overhead when unused!)
            TexZeroLilToonFeatureSnapshot snap = plan.FeatureSnapshot ?? TexZeroShaderResolver.BuildFeatureSnapshot(mat, g);
            if (snap.UseGlitter || snap.GlitterAnimated)
            {
                f |= BakedLilFeatureMask.Glitter;
                if (hasTex("_GlitterColorTex") || anim("_GlitterColorTex_ST"))
                    f |= BakedLilFeatureMask.GlitterColorTex;
                if (IsFeatureActive(mat, "_GlitterApplyShape") || hasTex("_GlitterShapeTex"))
                    f |= BakedLilFeatureMask.GlitterShapeTex;
            }

            if (snap.UseDissolve || anim("_DissolveParams") || anim("_DissolvePos") || anim("_DissolveColor") ||
                anim("_DissolveNoiseStrength") || anim("_DissolveMask_ST") || anim("_DissolveNoiseMask_ST"))
            {
                f |= BakedLilFeatureMask.Dissolve;
                if (hasTex("_DissolveMask")) f |= BakedLilFeatureMask.DissolveMask;
                if (hasTex("_DissolveNoiseMask")) f |= BakedLilFeatureMask.DissolveNoiseMask;
            }

            if (snap.UseMain2ndDissolve || snap.UseMain3rdDissolve ||
                anim("_Main2ndDissolveParams") || anim("_Main3rdDissolveParams") ||
                anim("_Main2ndDissolveColor") || anim("_Main3rdDissolveColor"))
            {
                f |= BakedLilFeatureMask.LayerDissolve;
                if (snap.UseMain2ndDissolve || anim("_Main2ndDissolveParams") || anim("_Main2ndDissolveColor"))
                    f |= BakedLilFeatureMask.Main2nd;
                if (snap.UseMain3rdDissolve || anim("_Main3rdDissolveParams") || anim("_Main3rdDissolveColor"))
                    f |= BakedLilFeatureMask.Main3rd;
            }

            if (snap.UseAudioLink || snap.AudioLinkAnimated)
            {
                f |= BakedLilFeatureMask.AudioLink;
                if (hasTex("_AudioLinkMask") || snap.AudioLinkUsesLocal || anim("_AudioLinkMask_ST") || anim("_AudioLinkMask_ScrollRotate"))
                    f |= BakedLilFeatureMask.AudioLinkMask;
                if (snap.AudioLinkUsesLocal || hasTex("_AudioLinkLocalMap"))
                    f |= BakedLilFeatureMask.AudioLinkLocal;
                if (snap.AudioLinkUsesVertex)
                    f |= BakedLilFeatureMask.AudioLinkVertex;
            }

            return f;
        }

        /// <summary>
        /// Applies TexZero optimization to a cloned material (and optionally bakes vertex colors onto target meshes).
        /// NEVER generates .shader files or calls AssetDatabase.Refresh()!
        /// </summary>
        public static TexZeroMaterialReportEntry ConvertClonedMaterial(
            Material clonedMat,
            TexZeroAvatarOptimizer optimizer,
            TexZeroMaterialRule rule,
            List<(Renderer renderer, int submeshIndex)> users,
            Dictionary<Mesh, Mesh> meshReplacements,
            Action<UnityEngine.Object, UnityEngine.Object> onAssetReplaced,
            TexZeroMaterialGuardInfo guard = null,
            bool isPreviewMode = false,
            Material resolvedFocalFaceMat = null,
            Material sourceMaterialIdentity = null,
            TexZeroMaterialBakePlan precomputedPlan = null,
            Dictionary<Renderer, (Mesh originalMesh, Mesh clonedMesh)> rendererMeshClones = null,
            Dictionary<(Texture2D tex, int dim, bool isNormal, bool isSrgb), Texture2D> downscaledTexCache = null)
        {
            var entry = new TexZeroMaterialReportEntry
            {
                MaterialName = clonedMat.name,
                OriginalShaderName = clonedMat.shader != null ? clonedMat.shader.name : "<null>",
                RenderVariant = TexZeroShaderResolver.ClassifyVariant(clonedMat),
                OriginalTextureBytes = MeasureMaterialTextureBytes(clonedMat)
            };

            TexZeroMaterialBakePlan plan = precomputedPlan ?? BuildBakePlan(
                clonedMat, optimizer, rule, users, guard, resolvedFocalFaceMat, sourceMaterialIdentity);
            entry.RequestedMode = plan.RequestedMainMode;
            entry.UsedActiveUvCrop = plan.MainUvCrop.IsCropped;

            if (plan.RespectGuard && plan.Guard != null && plan.Guard.HasAnyGuard)
            {
                entry.GuardTriggered = true;
                entry.GuardSummary = plan.Guard.BuildSummaryLabel();
            }

            if (plan.UnsupportedFeatureBlocked && plan.FeatureCompatibility != null)
            {
                entry.GuardTriggered = true;
                entry.GuardSummary = plan.FeatureCompatibility.SkipCode;
                entry.AppliedMode = TexZeroMode.KeepTexture;
                entry.ResultShaderName = clonedMat.shader != null ? clonedMat.shader.name : "<null>";
                entry.FinalTextureBytes = MeasureMaterialTextureBytes(clonedMat);
                entry.Note = plan.FeatureCompatibility.Reason;
                return entry;
            }

            if (plan.RespectGuard && plan.Guard != null && plan.Guard.HasMaterialSwap)
            {
                entry.AppliedMode = TexZeroMode.KeepTexture;
                entry.ResultShaderName = clonedMat.shader != null ? clonedMat.shader.name : "<null>";
                entry.FinalTextureBytes = MeasureMaterialTextureBytes(clonedMat);
                entry.Note = plan.GuardNote ?? "Protected by Animator Guard (material swap)";
                return entry;
            }

            TexZeroPresetSettings preset = TexZeroPresetSettings.ForPreset(optimizer.QualityPreset);
            AutoThresholds thresholds = optimizer.BuildAutoThresholds();
            var notes = new List<string>();
            if (!string.IsNullOrEmpty(plan.AutoReason)) notes.Add(plan.AutoReason);
            if (!string.IsNullOrEmpty(plan.GuardNote)) notes.Add(plan.GuardNote);

            // Step 1: Check if a Pre-Baked Unified Blob Shader (BlockBC1 / VQ-BC1 / PackedPalette / Secondary-Blob) applies
            bool usedBakedBlobShader = false;
            var bakedSecondaryProps = new HashSet<string>(StringComparer.Ordinal);

            if (plan.NeedsBakedBlobShader)
            {
                Shader bakedShader = FindPreBakedShader(optimizer, plan);
                if (bakedShader != null)
                {
                    usedBakedBlobShader = true;
                    Texture2D mainTex = plan.MainTex;
                    bool detachMain = plan.BakedMainKind != BakedMainEncodingKind.KeepTexture && mainTex != null;

                    if (detachMain)
                        DetachMainTexAndDuplicates(clonedMat, mainTex, plan.OutlineSharesMain);

                    TexZeroShaderResolver.AssignShaderPreservingState(clonedMat, bakedShader);
                    if (clonedMat.HasProperty("_TZ_PaletteFilter"))
                        clonedMat.SetFloat("_TZ_PaletteFilter", (plan.PaletteBilinear || plan.BlockFilter != TexZeroBlockFilter.Point1Sample) ? 1f : 0f);
                    if (clonedMat.HasProperty("_TZ_UseForOutline"))
                        clonedMat.SetFloat("_TZ_UseForOutline", (detachMain && plan.OutlineSharesMain) ? 1f : 0f);
                    if (clonedMat.HasProperty("_TZ_AntiMosaicStrength"))
                        clonedMat.SetFloat("_TZ_AntiMosaicStrength", plan.EnableAntiMosaic ? Mathf.Clamp01(plan.AntiMosaicStrength) : 0f);
                    if (clonedMat.HasProperty("_TZ_SuperResStrength"))
                        clonedMat.SetFloat("_TZ_SuperResStrength", plan.SuperResMode != TexZeroSuperResMode.Off ? Mathf.Clamp01(plan.SuperResStrength) : 0f);
                    if (clonedMat.HasProperty("_TZ_MicroNormalStrength"))
                        clonedMat.SetFloat("_TZ_MicroNormalStrength", Mathf.Clamp01(plan.MicroNormalStrength));
                    if (clonedMat.HasProperty("_TZ_ProcDetailStrength"))
                        clonedMat.SetFloat("_TZ_ProcDetailStrength", plan.ProceduralDetailMode != TexZeroProceduralDetailMode.Off ? Mathf.Clamp01(plan.ProceduralDetailStrength) : 0f);
                    if (clonedMat.HasProperty("_TZ_MicroDetailParams") && plan.ProceduralDetailMode != TexZeroProceduralDetailMode.Off && !plan.UseRepackedUv)
                        clonedMat.SetVector("_TZ_MicroDetailParams", ToVec4(plan.MicroDetailParams));
                    if (clonedMat.HasProperty("_TZ_CrispEdgeStrength"))
                        clonedMat.SetFloat("_TZ_CrispEdgeStrength", plan.EnableCrispColorBoundary ? Mathf.Clamp01(plan.CrispEdgeStrength) : 0f);
                    if (clonedMat.HasProperty("_TZ_CrispEdgeThreshold"))
                        clonedMat.SetFloat("_TZ_CrispEdgeThreshold", Mathf.Clamp(plan.CrispEdgeThreshold, 0.02f, 0.50f));

                    if (detachMain)
                        PurgeSavedTextureReference(clonedMat, "_MainTex", mainTex);

                    // Non-destructively write repacked UV0 (when safe, +0 B mesh overhead!) or UV3 onto cloned meshes (+0 tris, 100% BlendShapes!)
                    if (plan.UseRepackedUv && plan.RepackLayout != null && !plan.RepackLayout.WasSkipped && users != null)
                    {
                        ApplyRepackedUvToMeshes(plan, users, meshReplacements, rendererMeshClones, onAssetReplaced);
                        entry.UsedUvRepack = true;
                        entry.UsedUv0Overwrite = plan.UseUv0Overwrite;
                        entry.UvRepackAvgDensity = plan.RepackLayout.AverageDensityMultiplier;
                        entry.UvRepackMaxDensity = plan.RepackLayout.MaxImportantIslandDensityMultiplier;
                        notes.Add($"UvRepack({(plan.UseUv0Overwrite ? "UV0" : "UV3")}) avg={plan.RepackLayout.AverageDensityMultiplier:F2}x max={plan.RepackLayout.MaxImportantIslandDensityMultiplier:F2}x");
                    }

                    // Pull tile summary from cache entry if present
                    if (optimizer.BakedShaderCache != null)
                    {
                        TexZeroBakedShaderEntry cacheEntry = optimizer.BakedShaderCache.FindEntry(plan.CompositeBakeHash, plan.RenderVariant);
                        if (cacheEntry != null && !string.IsNullOrEmpty(cacheEntry.TileStatsSummary))
                            entry.AdaptiveTileSummary = cacheEntry.TileStatsSummary;
                    }

                    // Detach all secondary textures that were baked into _TZ_Blob!
                    for (int s = 0; s < plan.BakedSecondarySlots.Count; s++)
                    {
                        TexZeroSecondarySlotPlan sp = plan.BakedSecondarySlots[s];
                        if (clonedMat.HasProperty(sp.PropertyName))
                        {
                            Texture2D secTex = clonedMat.GetTexture(sp.PropertyName) as Texture2D;
                            clonedMat.SetTexture(sp.PropertyName, null);
                            if (secTex != null) PurgeSavedTextureReference(clonedMat, sp.PropertyName, secTex);
                            bakedSecondaryProps.Add(sp.PropertyName);
                            entry.BakedSecondarySlots++;

                            if (sp.PropertyName == "_OutlineWidthMask" && clonedMat.HasProperty("_OutlineVertexR2Width"))
                            {
                                clonedMat.SetFloat("_OutlineVertexR2Width", 1f);
                            }
                        }
                    }

                    entry.AppliedMode = plan.EffectiveMainMode;
                    entry.ResultShaderName = bakedShader.name;
                    if (plan.MainUvCrop.IsCropped)
                        notes.Add($"ActiveUV {plan.MainUvCrop.AreaFraction * 100f:F0}%");
                    if (entry.BakedSecondarySlots > 0)
                        notes.Add($"Baked {entry.BakedSecondarySlots} sec slot(s)");
                }
                else
                {
                    // Missing pre-bake cache -> safe fallback (NEVER generate .shader during NDMF build or preview!)
                    TexZeroMode fb = optimizer.PackedPaletteMissingFallback;
                    if (fb == TexZeroMode.PackedPaletteShader || fb == TexZeroMode.BlockBC1Shader ||
                        fb == TexZeroMode.VqBc1Shader || fb == TexZeroMode.BlockDctShader ||
                        fb == TexZeroMode.AdaptiveVqBc1_1024 || fb == TexZeroMode.AdaptiveDct_1024 ||
                        fb == TexZeroMode.YCoCgResidual1024 || fb == TexZeroMode.EdgeSplitSmoothBaked ||
                        fb == TexZeroMode.TiledGaussian2DBaked || fb == TexZeroMode.DiffusionCurvesBaked ||
                        fb == TexZeroMode.AutoHybridZeroTex || fb == TexZeroMode.HybridFaceTex2D_ZeroRest ||
                        fb == TexZeroMode.AutoHybridDataTex || fb == TexZeroMode.YCoCgResidualDataTex ||
                        fb == TexZeroMode.AdaptiveVqBc1DataTex || fb == TexZeroMode.HybridFaceTex2D_DataTexRest ||
                        fb == TexZeroMode.Auto)
                    {
                        fb = TexZeroMode.Parametric2DGS;
                    }
                    if (!isPreviewMode)
                    {
                        Debug.LogWarning(
                            $"[TexZero] Pre-baked {plan.EffectiveMainMode} shader not found for '{clonedMat.name}' (key={plan.CompositeBakeHash}, variant={plan.RenderVariant}). " +
                            $"Run 'Pre-Bake Shaders' in TexZeroAvatarOptimizer Inspector. Falling back to {fb}.");
                    }
                    entry.UsedFallback = true;
                    notes.Add($"Missing pre-bake ({plan.EffectiveMainMode}) -> fallback {fb}");
                    if (plan.BakedMainKind != BakedMainEncodingKind.KeepTexture)
                        plan.EffectiveMainMode = fb;
                }
            }
            else if (plan.UsesDataTexture)
            {
                // Phase 14/18/20: Zero-Bake DataTexture path (GPU ComputeShader or CPU Single-Threaded fallback
                // + automatic Core/Full decoder-specialized shared fixed shader selection!)
                Shader fullDataTexShader = TexZeroShaderResolver.FindDataTexShader(plan.RenderVariant, DataTexShaderTier.Full);
                if (fullDataTexShader != null)
                {
                    TexZeroResolvedBackend resolvedBackend = ResolveEncodingBackend(optimizer, logWarning: false);
                    TexZeroEncodeBreakdown localBreakdown = null;
                    string dtCacheKey = string.IsNullOrEmpty(plan.CompositeBakeHash)
                        ? null
                        : $"{plan.CompositeBakeHash}_{resolvedBackend.CacheTag}";

                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    TexZeroDataTextureBlob blob = TexZeroEncodingCache.GetOrEncodeDataTex(
                        dtCacheKey,
                        () => EncodeDataTextureBlob(plan, optimizer, users, resolvedBackend.Accelerator, out localBreakdown, resolvedBackend.DisplayName));
                    sw.Stop();

                    entry.EncodingBackendName = resolvedBackend.DisplayName;
                    entry.EncodeBreakdown = localBreakdown ?? new TexZeroEncodeBreakdown
                    {
                        BackendName = resolvedBackend.DisplayName,
                        UsedGpuCompute = resolvedBackend.UseGpu,
                        TotalEncodeMs = sw.Elapsed.TotalMilliseconds
                    };

                    if (blob != null)
                    {
                        TexZeroLilToonFeatureSnapshot tierSnap = plan.FeatureSnapshot ?? TexZeroShaderResolver.BuildFeatureSnapshot(clonedMat, guard);
                        DataTexShaderTier resolvedTier = (DiagnosticForceFullDataTexShader || !plan.RuntimeLodOptimization)
                            ? DataTexShaderTier.Full
                            : TexZeroLilToonPolicy.ResolveDataTexShaderTier(blob.MainKind, tierSnap);
                        Shader dataTexShader = TexZeroShaderResolver.FindDataTexShader(plan.RenderVariant, resolvedTier) ?? fullDataTexShader;

                        usedBakedBlobShader = true;
                        Texture2D mainTex = plan.MainTex;
                        bool detachMain = plan.BakedMainKind != BakedMainEncodingKind.KeepTexture && mainTex != null;
                        if (detachMain)
                            DetachMainTexAndDuplicates(clonedMat, mainTex, plan.OutlineSharesMain);

                        TexZeroShaderResolver.AssignShaderPreservingState(clonedMat, dataTexShader);

                        Texture2D dataTex = TexZeroTextureReader.CreateDataTexture2D(blob, clonedMat.name + "_TZDataTex");
                        clonedMat.SetTexture("_TZ_DataTex", dataTex);
                        onAssetReplaced?.Invoke(mainTex, dataTex);

                        clonedMat.SetVector("_TZ_DT_Cfg0", ToVec4(blob.Cfg0));
                        clonedMat.SetVector("_TZ_DT_UvCrop", ToVec4(blob.UvCrop));
                        clonedMat.SetVector("_TZ_DT_Main0", ToVec4(blob.Main0));
                        clonedMat.SetVector("_TZ_DT_Main1", ToVec4(blob.Main1));
                        clonedMat.SetVector("_TZ_DT_Main2", ToVec4(blob.Main2));
                        clonedMat.SetVector("_TZ_DT_MainAlpha", ToVec4(blob.MainAlpha));
                        clonedMat.SetVector("_TZ_DT_SecAlpha", ToVec4(blob.SecAlpha));
                        clonedMat.SetVector("_TZ_DT_SecBump0", ToVec4(blob.SecBump0));
                        clonedMat.SetVector("_TZ_DT_SecBump1", ToVec4(blob.SecBump1));
                        clonedMat.SetVector("_TZ_DT_SecEmi", ToVec4(blob.SecEmi));
                        clonedMat.SetVector("_TZ_DT_SecEmiMask", ToVec4(blob.SecEmiMask));
                        clonedMat.SetVector("_TZ_DT_SecShadStr", ToVec4(blob.SecShadStr));
                        clonedMat.SetVector("_TZ_DT_SecShadCol", ToVec4(blob.SecShadCol));
                        clonedMat.SetVector("_TZ_DT_SecOlw", ToVec4(blob.SecOlw));
                        clonedMat.SetVector("_TZ_DT_SecRim", ToVec4(blob.SecRim));
                        clonedMat.SetVector("_TZ_DT_SecMatCap", ToVec4(blob.SecMatCap));
                        clonedMat.SetVector("_TZ_DT_SecBacklight", ToVec4(blob.SecBacklight));

                        int effSrMode = (plan.SuperResMode == TexZeroSuperResMode.RcasOnly || plan.SuperResMode == TexZeroSuperResMode.Anime4kEdgeAndRcas)
                            ? (int)plan.SuperResMode : 0;
                        int effPdMode = (plan.ProceduralDetailMode == TexZeroProceduralDetailMode.Off ||
                                         plan.ProceduralDetailMode == TexZeroProceduralDetailMode.AutoByMaterial)
                            ? 0 : (int)plan.ProceduralDetailMode;

                        clonedMat.SetFloat("_TZ_AntiMosaicStrength", plan.EnableAntiMosaic ? Mathf.Clamp01(plan.AntiMosaicStrength) : 0f);
                        clonedMat.SetFloat("_TZ_SuperResMode", effSrMode);
                        clonedMat.SetFloat("_TZ_SuperResStrength", effSrMode > 0 ? Mathf.Clamp01(plan.SuperResStrength) : 0f);
                        clonedMat.SetFloat("_TZ_MicroNormalStrength", Mathf.Clamp01(plan.MicroNormalStrength));
                        clonedMat.SetFloat("_TZ_ProcDetailMode", effPdMode);
                        clonedMat.SetFloat("_TZ_ProcDetailStrength", effPdMode >= 2 ? Mathf.Clamp01(plan.ProceduralDetailStrength) : 0f);
                        if (effPdMode >= 2)
                            clonedMat.SetVector("_TZ_MicroDetailParams", ToVec4(blob.MicroDetailParams));
                        clonedMat.SetFloat("_TZ_CrispVersion", (float)plan.CrispBoundaryVersion);
                        clonedMat.SetFloat("_TZ_CrispEdgeStrength", plan.EnableCrispColorBoundary ? Mathf.Clamp01(plan.CrispEdgeStrength) : 0f);
                        clonedMat.SetFloat("_TZ_CrispEdgeThreshold", Mathf.Clamp(plan.CrispEdgeThreshold, 0.02f, 0.50f));
                        clonedMat.SetFloat("_TZ_RuntimeLodOpt", plan.RuntimeLodOptimization ? 1f : 0f);

                        if (detachMain)
                            PurgeSavedTextureReference(clonedMat, "_MainTex", mainTex);

                        if (plan.UseRepackedUv && plan.RepackLayout != null && !plan.RepackLayout.WasSkipped && users != null)
                        {
                            ApplyRepackedUvToMeshes(plan, users, meshReplacements, rendererMeshClones, onAssetReplaced);
                            entry.UsedUvRepack = true;
                            entry.UsedUv0Overwrite = plan.UseUv0Overwrite;
                            entry.UvRepackAvgDensity = plan.RepackLayout.AverageDensityMultiplier;
                            entry.UvRepackMaxDensity = plan.RepackLayout.MaxImportantIslandDensityMultiplier;
                            notes.Add($"UvRepack({(plan.UseUv0Overwrite ? "UV0" : "UV3")}) avg={plan.RepackLayout.AverageDensityMultiplier:F2}x max={plan.RepackLayout.MaxImportantIslandDensityMultiplier:F2}x");
                        }

                        // Detach secondary textures that were actually packed into the DataTexture
                        for (int s = 0; s < plan.BakedSecondarySlots.Count; s++)
                        {
                            TexZeroSecondarySlotPlan sp = plan.BakedSecondarySlots[s];
                            if (!IsSecondarySlotPackedInBlob(blob, sp.PropertyName)) continue;
                            if (clonedMat.HasProperty(sp.PropertyName))
                            {
                                Texture2D secTex = clonedMat.GetTexture(sp.PropertyName) as Texture2D;
                                clonedMat.SetTexture(sp.PropertyName, null);
                                if (secTex != null) PurgeSavedTextureReference(clonedMat, sp.PropertyName, secTex);
                                bakedSecondaryProps.Add(sp.PropertyName);
                                entry.BakedSecondarySlots++;
                                if (sp.PropertyName == "_OutlineWidthMask" && clonedMat.HasProperty("_OutlineVertexR2Width"))
                                    clonedMat.SetFloat("_OutlineVertexR2Width", 1f);
                            }
                        }

                        entry.AppliedMode = plan.EffectiveMainMode;
                        entry.ResultShaderName = dataTexShader.name;
                        entry.EncodeTimeMs = sw.Elapsed.TotalMilliseconds;
                        entry.AdaptiveTileSummary = blob.TileStatsSummary;
                        notes.Add($"DataTex({resolvedTier}, {blob.Width}x{blob.Height} {blob.TextureBytes / 1024.0:F1}KB, 0-bake)");
                        if (plan.MainUvCrop.IsCropped)
                            notes.Add($"ActiveUV {plan.MainUvCrop.AreaFraction * 100f:F0}%");
                        if (entry.BakedSecondarySlots > 0)
                            notes.Add($"Packed {entry.BakedSecondarySlots} sec slot(s)");
                    }
                }
                else
                {
                    Debug.LogError($"[TexZero] Fixed DataTex shader '{TexZeroShaderResolver.GetDataTexShaderName(plan.RenderVariant)}' not found!");
                    entry.UsedFallback = true;
                    notes.Add("DataTex shader missing");
                    plan.EffectiveMainMode = TexZeroMode.KeepTexture;
                }
            }

            // Step 2: Process remaining (non-blob-baked) Secondary Slots
            // For HybridFaceTex2D focal face or Tex2DCrispEdge with secondary downscale enabled,
            // preserve active secondary textures (_BumpMap, _EmissionMap, masks, etc.) by downscaling them
            // compactly in ApplyFixedShaderMainMode instead of flattening/stripping them!
            bool preserveSecondariesForTex2DDownscale =
                plan.IsHybridFocalFace ||
                (plan.EffectiveMainMode == TexZeroMode.Tex2DCrispEdge && plan.DownscaleSecondarySlotsInTex2DCrispEdge);
            if (!preserveSecondariesForTex2DDownscale)
            {
                ProcessRemainingSecondarySlots(clonedMat, plan, bakedSecondaryProps, thresholds.SolidMaxAbsError, entry, notes);
            }

            // Step 3: If not already converted via pre-baked blob shader, apply fixed-shader MainTex mode
            if (!usedBakedBlobShader)
            {
                ApplyFixedShaderMainMode(clonedMat, optimizer, plan, preset, thresholds, users, meshReplacements, rendererMeshClones, onAssetReplaced, entry, notes, downscaledTexCache);
            }

            // Step 4: In ExtremeZeroTex, also detach any inactive/orphaned texture slots (e.g. _MatCapTex when _UseMatCap==0)
            if (optimizer.OptimizationProfile == TexZeroOptimizationProfile.ExtremeZeroTex)
            {
                CleanupInactiveTextureSlots(clonedMat, plan, entry);
            }

            entry.ResultShaderName = clonedMat.shader != null ? clonedMat.shader.name : "<null>";
            entry.FinalTextureBytes = MeasureMaterialTextureBytes(clonedMat);
            entry.Note = string.Join(" | ", notes);
            return entry;
        }

        private static bool IsSecondarySlotPackedInBlob(TexZeroDataTextureBlob blob, string propName)
        {
            switch (propName)
            {
                case "_AlphaMask": return blob.SecAlpha.Y > 0.5f;
                case "_BumpMap": return blob.SecBump0.W > 0.5f;
                case "_EmissionMap": return blob.SecEmi.Y > 0.5f;
                case "_EmissionBlendMask": return blob.SecEmiMask.Y > 0.5f;
                case "_ShadowStrengthMask": return blob.SecShadStr.Y > 0.5f;
                case "_ShadowColorTex": return blob.SecShadCol.Y > 0.5f;
                case "_OutlineWidthMask": return blob.SecOlw.Y > 0.5f;
                case "_RimColorTex": return blob.SecRim.Y > 0.5f;
                case "_MatCapBlendMask": return blob.SecMatCap.Y > 0.5f;
                case "_BacklightColorTex": return blob.SecBacklight.Y > 0.5f;
                default: return false;
            }
        }

        public static TexZeroResolvedBackend ResolveEncodingBackend(TexZeroAvatarOptimizer optimizer, bool logWarning = true)
        {
            TexZeroEncodingBackend req = optimizer != null ? optimizer.EncodingBackend : TexZeroEncodingBackend.Auto;
            TexZeroResolvedBackend resolved = TexZeroGpuAcceleratorRegistry.Resolve(req);
            if (logWarning && !string.IsNullOrEmpty(resolved.WarningMessage))
            {
                Debug.LogWarning(resolved.WarningMessage);
            }
            return resolved;
        }

        public static TexZeroDataTextureBlob EncodeDataTextureBlob(
            TexZeroMaterialBakePlan plan,
            TexZeroAvatarOptimizer optimizer,
            List<(Renderer renderer, int submeshIndex)> users)
        {
            TexZeroResolvedBackend resolved = ResolveEncodingBackend(optimizer, logWarning: false);
            return EncodeDataTextureBlob(plan, optimizer, users, resolved.Accelerator, out _, resolved.DisplayName);
        }

        /// <summary>
        /// Phase 14/18 zero-bake on-the-fly DataTexture encoder (GPU ComputeShader or single-threaded deterministic CPU).
        /// Records exact per-stage timing breakdown (TextureRead / UvRepack / AVQ / YCoCg / Secondary BC5-BC1 / Pack).
        /// </summary>
        public static TexZeroDataTextureBlob EncodeDataTextureBlob(
            TexZeroMaterialBakePlan plan,
            TexZeroAvatarOptimizer optimizer,
            List<(Renderer renderer, int submeshIndex)> users,
            ITexZeroGpuAccelerator gpuAccelerator,
            out TexZeroEncodeBreakdown breakdown,
            string backendDisplayName = null)
        {
            var totalSw = System.Diagnostics.Stopwatch.StartNew();
            bool useGpu = gpuAccelerator != null && gpuAccelerator.IsAvailable;
            breakdown = new TexZeroEncodeBreakdown
            {
                BackendName = !string.IsNullOrEmpty(backendDisplayName)
                    ? backendDisplayName
                    : (useGpu ? gpuAccelerator.BackendDisplayName : TexZeroGpuAcceleratorRegistry.CpuBackendDisplayName),
                UsedGpuCompute = useGpu
            };

            TexZeroPresetSettings preset = TexZeroPresetSettings.ForPreset(optimizer.QualityPreset);
            TexZeroDataTexBudgetProfile prof = TexZeroDataTexBudgetProfile.Resolve(plan.DataTexBudget, preset);
            int hardMaxU4 = prof.TotalBudgetUint4s;

            int reservedSecU4 = 0;
            for (int i = 0; i < plan.BakedSecondarySlots.Count; i++)
            {
                TexZeroSecondarySlotPlan sp = plan.BakedSecondarySlots[i];
                if (sp.IsNormalMap) reservedSecU4 += prof.ReservedSecNormalU4;
                else if (sp.IsColorBc1) reservedSecU4 += prof.ReservedSecColorU4;
                else reservedSecU4 += prof.ReservedSecMaskU4;
            }
            if (plan.BakedMainKind != BakedMainEncodingKind.KeepTexture && hardMaxU4 - reservedSecU4 < prof.MinMainBudgetU4)
            {
                reservedSecU4 = Math.Max(0, hardMaxU4 - prof.MinMainBudgetU4);
            }

            int mainBudgetU4 = Math.Max(512, hardMaxU4 - reservedSecU4);
            bool useRepack = plan.UseRepackedUv && plan.RepackLayout != null && !plan.RepackLayout.WasSkipped;
            var payload = new BakedShaderPayload
            {
                CompositeKey = plan.CompositeBakeHash,
                Variant = plan.RenderVariant,
                MainKind = plan.BakedMainKind,
                BilinearFilter = plan.PaletteBilinear,
                BlockFilter = plan.BlockFilter,
                UseRepackedUv = useRepack,
                RepackedUvOnUv0 = useRepack && plan.UseUv0Overwrite,
                OutlineUsesMain = plan.OutlineSharesMain && plan.BakedMainKind != BakedMainEncodingKind.KeepTexture,
                FastForwardAdd = optimizer.FastForwardAdd,
                EnableAntiMosaic = plan.EnableAntiMosaic,
                AntiMosaicStrength = plan.AntiMosaicStrength,
                SuperResMode = plan.SuperResMode,
                SuperResStrength = plan.SuperResStrength,
                MicroNormalStrength = plan.MicroNormalStrength,
                ProceduralDetailMode = plan.ProceduralDetailMode,
                ProceduralDetailStrength = plan.ProceduralDetailStrength,
                MicroDetailParams = plan.MicroDetailParams,
                GpuPerfTier = plan.GpuPerfTier,
                ProceduralDetailFastApprox = plan.ProceduralDetailFastApprox,
                EnableCrispColorBoundary = plan.EnableCrispColorBoundary,
                CrispBoundaryVersion = plan.CrispBoundaryVersion,
                CrispEdgeStrength = plan.CrispEdgeStrength,
                CrispEdgeThreshold = plan.CrispEdgeThreshold,
                ActiveFeatures = plan.ActiveFeatures,
                MainUvCrop = useRepack ? UvCropRect.Full : plan.MainUvCrop
            };

            int usedU4 = 0;
            bool resampleSecWithRepack = payload.RepackedUvOnUv0 && plan.RepackLayout != null && plan.RepackSubmeshInputs != null;
            bool needRepackSession = (payload.UseRepackedUv || resampleSecWithRepack) &&
                                     plan.RepackLayout != null && !plan.RepackLayout.WasSkipped &&
                                     plan.RepackSubmeshInputs != null;

            UvRepackGpuSession uvSession = null;
            try
            {
                if (needRepackSession)
                {
                    var swCtx = System.Diagnostics.Stopwatch.StartNew();
                    uvSession = UvImportanceRepacker.CreateGpuRepackSession(
                        plan.RepackLayout, plan.RepackSubmeshInputs, gpuAccelerator);
                    swCtx.Stop();
                    breakdown.UvRepackMs += swCtx.Elapsed.TotalMilliseconds;
                }

                if (plan.BakedMainKind != BakedMainEncodingKind.KeepTexture && plan.MainTex != null)
                {
                    int maxNativeRes = (int)plan.DataTexMaxSourceResolution;
                    int readRes = (payload.UseRepackedUv || maxNativeRes >= 2048) ? 2048 : 1024;
                    var swRead = System.Diagnostics.Stopwatch.StartNew();
                    RgbaImage mainImg = TexZeroTextureReader.ReadRgbaImage(plan.MainTex, readRes);
                    swRead.Stop();
                    breakdown.TextureReadMs += swRead.Elapsed.TotalMilliseconds;
                    if (mainImg == null) return null;

                    UvCropRect effectiveCrop = plan.MainUvCrop;
                    bool[] activeTileMask = null;

                    var swUv = System.Diagnostics.Stopwatch.StartNew();
                    if (payload.UseRepackedUv && plan.RepackLayout != null && plan.RepackSubmeshInputs != null)
                    {
                        mainImg = uvSession != null
                            ? uvSession.ResampleSlot(mainImg)
                            : UvImportanceRepacker.ResampleRepackedImage(plan.RepackLayout, plan.RepackSubmeshInputs, mainImg, gpuAccelerator);
                        effectiveCrop = UvCropRect.Full;
                        activeTileMask = AdaptiveVqBc1Encoder.BuildActiveTileMaskFromUvTriangles(
                            plan.RepackLayout.RepackedTriangleUvs, UvCropRect.Full);
                    }
                    else if (users != null && users.Count > 0)
                    {
                        List<Float2> triUvs = TexZeroTextureReader.ExtractActiveSubmeshTriangleUvs(users);
                        activeTileMask = AdaptiveVqBc1Encoder.BuildActiveTileMaskFromUvTriangles(triUvs, effectiveCrop);
                    }
                    swUv.Stop();
                    breakdown.UvRepackMs += swUv.Elapsed.TotalMilliseconds;

                    if (plan.ProceduralDetailMode != TexZeroProceduralDetailMode.Off)
                    {
                        RgbaImage detailSource = (!payload.UseRepackedUv && effectiveCrop.IsCropped)
                            ? mainImg.CropAndResizeBilinear(effectiveCrop, 256, 256)
                            : mainImg;
                        ProceduralMicroDetailAnalysis md = ProceduralMicroDetailAnalyzer.Analyze(
                            detailSource, plan.ProceduralDetailMode, plan.ProceduralDetailReason);
                        payload.MicroDetailParams = md.ToShaderParamsVector();
                    }

                    if (plan.BakedMainKind == BakedMainEncodingKind.YCoCgResidual1024)
                    {
                        var swMain = System.Diagnostics.Stopwatch.StartNew();
                        YCoCgResidualResult res = YCoCgResidualEncoder.Encode(
                            mainImg,
                            prof.ResidualBaseResolution,
                            prof.ResidualShapeDictSize,
                            prof.ResidualGainDictSize,
                            mainBudgetU4 * 16,
                            effectiveCrop,
                            activeTileMask,
                            residualSoftShrink: plan.EnableAntiMosaic ? 0.0055f : 0f,
                            boundaryContinuityWeight: plan.EnableAntiMosaic ? 0.45f : 0f,
                            adaptiveHighContrastPrecision: !TexZeroPackedShaderBaker.DiagnosticDisableAdaptiveYCoCg,
                            allowExtendedBudget: true,
                            maxNativeResolution: maxNativeRes,
                            gpuAccelerator: gpuAccelerator);
                        swMain.Stop();
                        breakdown.YCoCgEncodeMs += swMain.Elapsed.TotalMilliseconds;
                        payload.MainYCoCgResidual = res;
                        usedU4 += res.TotalUint4s;
                    }
                    else if (plan.BakedMainKind == BakedMainEncodingKind.AdaptiveVqBc1_1024)
                    {
                        var swMain = System.Diagnostics.Stopwatch.StartNew();
                        AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(
                            mainImg,
                            prof.AdaptiveVqDictSize,
                            mainBudgetU4 * 16,
                            effectiveCrop,
                            activeTileMask,
                            useD4Symmetry: true,
                            boundaryContinuityWeight: plan.EnableAntiMosaic ? 0.45f : 0f,
                            allowExtendedBudget: true,
                            maxNativeResolution: maxNativeRes,
                            gpuAccelerator: gpuAccelerator);
                        swMain.Stop();
                        breakdown.AvqEncodeMs += swMain.Elapsed.TotalMilliseconds;
                        payload.MainAdaptiveVqBc1 = avq;
                        usedU4 += avq.TotalUint4s;

                        // Phase 20: Compact pre-filtered area-box BC1 mip base (64px=2KB for 60KB, 128px=8KB for 128-512KB)
                        // Appended outside mainBudgetU4 so close-up quality & 60KB 0-Diff parity remain 100% untouched!
                        int farMipRes = plan.DataTexBudget == TexZeroDataTexBudget.Budget60KB ? 64 : 128;
                        payload.AvqFarMipBc1 = TexZeroDataTexturePacker.BuildAvqFarMip(
                            mainImg, effectiveCrop, farMipRes, gpuAccelerator);
                    }
                }

                // Encode secondary slots into remaining DataTexture budget (reusing uvSession coverage map on GPU!)
                int remainingSlots = plan.BakedSecondarySlots.Count;
                for (int i = 0; i < plan.BakedSecondarySlots.Count; i++)
                {
                    TexZeroSecondarySlotPlan sp = plan.BakedSecondarySlots[i];
                    int availU4 = Math.Max(0, hardMaxU4 - usedU4 - 16);
                    int slotBudgetU4 = Math.Max(64, availU4 / Math.Max(1, remainingSlots));
                    remainingSlots--;
                    if (availU4 < 64) break;

                    if (sp.IsNormalMap && sp.PropertyName == "_BumpMap")
                    {
                        int nReadRes = resampleSecWithRepack ? 512 : Math.Max(256, sp.TargetResolution);
                        var swR = System.Diagnostics.Stopwatch.StartNew();
                        RgbaImage nImg = TexZeroTextureReader.ReadNormalImage(sp.Texture, nReadRes);
                        swR.Stop();
                        breakdown.TextureReadMs += swR.Elapsed.TotalMilliseconds;
                        if (nImg != null)
                        {
                            if (resampleSecWithRepack)
                            {
                                var swU = System.Diagnostics.Stopwatch.StartNew();
                                nImg = uvSession != null
                                    ? uvSession.ResampleSlot(nImg, outputResolution: sp.TargetResolution)
                                    : UvImportanceRepacker.ResampleRepackedImage(plan.RepackLayout, plan.RepackSubmeshInputs, nImg, gpuAccelerator, sp.TargetResolution);
                                swU.Stop();
                                breakdown.UvRepackMs += swU.Elapsed.TotalMilliseconds;
                            }
                            var swS = System.Diagnostics.Stopwatch.StartNew();
                            PackedNormalBc5Result normBc5 = SecondarySlotEncoder.EncodeNormalBc5(
                                nImg, sp.TargetResolution, Math.Min(slotBudgetU4, availU4), gpuAccelerator: gpuAccelerator);
                            swS.Stop();
                            breakdown.SecondaryBc5Bc1Ms += swS.Elapsed.TotalMilliseconds;
                            payload.BumpMapBc5 = normBc5;
                            usedU4 += normBc5.TotalUint4s + 2;
                        }
                    }
                    else if (sp.IsColorBc1)
                    {
                        int cReadRes = resampleSecWithRepack ? 512 : Math.Max(256, sp.TargetResolution);
                        var swR = System.Diagnostics.Stopwatch.StartNew();
                        RgbaImage cImg = TexZeroTextureReader.ReadRgbaImage(sp.Texture, cReadRes);
                        swR.Stop();
                        breakdown.TextureReadMs += swR.Elapsed.TotalMilliseconds;
                        if (cImg != null)
                        {
                            if (resampleSecWithRepack)
                            {
                                var swU = System.Diagnostics.Stopwatch.StartNew();
                                cImg = uvSession != null
                                    ? uvSession.ResampleSlot(cImg, outputResolution: sp.TargetResolution)
                                    : UvImportanceRepacker.ResampleRepackedImage(plan.RepackLayout, plan.RepackSubmeshInputs, cImg, gpuAccelerator, sp.TargetResolution);
                                swU.Stop();
                                breakdown.UvRepackMs += swU.Elapsed.TotalMilliseconds;
                            }
                            var swS = System.Diagnostics.Stopwatch.StartNew();
                            BlockBC1Result bc1Col = BlockBC1Encoder.Encode(
                                cImg, sp.TargetResolution, Math.Min(slotBudgetU4, availU4) * 16, gpuAccelerator: gpuAccelerator);
                            swS.Stop();
                            breakdown.SecondaryBc5Bc1Ms += swS.Elapsed.TotalMilliseconds;
                            switch (sp.PropertyName)
                            {
                                case "_EmissionMap": payload.EmissionMap = bc1Col; break;
                                case "_ShadowColorTex": payload.ShadowColorTex = bc1Col; break;
                                case "_RimColorTex": payload.RimColorTex = bc1Col; break;
                                case "_BacklightColorTex": payload.BacklightColorTex = bc1Col; break;
                            }
                            usedU4 += bc1Col.TotalUint4s + 1;
                        }
                    }
                    else if (sp.IsMask4Bit)
                    {
                        int mReadRes = resampleSecWithRepack ? 512 : Math.Max(256, sp.TargetResolution);
                        var swR = System.Diagnostics.Stopwatch.StartNew();
                        RgbaImage mImg = TexZeroTextureReader.ReadLinearMaskImage(sp.Texture, mReadRes);
                        swR.Stop();
                        breakdown.TextureReadMs += swR.Elapsed.TotalMilliseconds;
                        if (mImg != null)
                        {
                            if (resampleSecWithRepack)
                            {
                                var swU = System.Diagnostics.Stopwatch.StartNew();
                                mImg = uvSession != null
                                    ? uvSession.ResampleSlot(mImg, outputResolution: sp.TargetResolution)
                                    : UvImportanceRepacker.ResampleRepackedImage(plan.RepackLayout, plan.RepackSubmeshInputs, mImg, gpuAccelerator, sp.TargetResolution);
                                swU.Stop();
                                breakdown.UvRepackMs += swU.Elapsed.TotalMilliseconds;
                            }
                            var swS = System.Diagnostics.Stopwatch.StartNew();
                            PackedMask4BitResult mask = SecondarySlotEncoder.EncodeMask4Bit(sp.PropertyName, mImg, sp.TargetResolution, Math.Min(slotBudgetU4, availU4));
                            swS.Stop();
                            breakdown.SecondaryBc5Bc1Ms += swS.Elapsed.TotalMilliseconds;
                            switch (sp.PropertyName)
                            {
                                case "_AlphaMask": payload.AlphaMask = mask; break;
                                case "_EmissionBlendMask": payload.EmissionBlendMask = mask; break;
                                case "_ShadowStrengthMask": payload.ShadowStrengthMask = mask; break;
                                case "_OutlineWidthMask": payload.OutlineWidthMask = mask; break;
                                case "_RimColorTex": payload.RimColorMask = mask; break;
                                case "_MatCapBlendMask": payload.MatCapBlendMask = mask; break;
                                case "_BacklightColorTex": payload.BacklightColorMask = mask; break;
                            }
                            usedU4 += mask.TotalUint4s + 1;
                        }
                    }
                }
            }
            finally
            {
                if (uvSession != null) uvSession.Dispose();
            }

            var swPack = System.Diagnostics.Stopwatch.StartNew();
            TexZeroDataTextureBlob packed = TexZeroDataTexturePacker.Pack(payload);
            swPack.Stop();
            breakdown.PackMs += swPack.Elapsed.TotalMilliseconds;
            totalSw.Stop();
            breakdown.TotalEncodeMs = totalSw.Elapsed.TotalMilliseconds;
            return packed;
        }

        private static Shader FindPreBakedShader(TexZeroAvatarOptimizer optimizer, TexZeroMaterialBakePlan plan)
        {
            Shader s = null;
            if (optimizer.BakedShaderCache != null)
            {
                s = optimizer.BakedShaderCache.FindBakedShader(plan.CompositeBakeHash, plan.RenderVariant);
                if (s == null && plan.BakedSecondarySlots.Count == 0 &&
                    plan.BakedMainKind == BakedMainEncodingKind.PackedPalette && !string.IsNullOrEmpty(plan.MainTexHash))
                {
                    // Legacy Phase 1/2 cache lookup fallback
                    s = optimizer.BakedShaderCache.FindBakedShader(plan.MainTexHash, plan.RenderVariant);
                }
            }
            if (s == null)
            {
                s = Shader.Find(TexZeroBakedShaderGenerator.BuildShaderName(plan.CompositeBakeHash, plan.RenderVariant));
            }
            if (s == null && plan.BakedSecondarySlots.Count == 0 &&
                plan.BakedMainKind == BakedMainEncodingKind.PackedPalette && !string.IsNullOrEmpty(plan.MainTexHash))
            {
                s = Shader.Find(PackedPaletteEncoder.BuildShaderName(plan.MainTexHash, plan.RenderVariant));
            }
            return s;
        }

        private static void ApplyFixedShaderMainMode(
            Material clonedMat,
            TexZeroAvatarOptimizer optimizer,
            TexZeroMaterialBakePlan plan,
            TexZeroPresetSettings preset,
            AutoThresholds thresholds,
            List<(Renderer renderer, int submeshIndex)> users,
            Dictionary<Mesh, Mesh> meshReplacements,
            Dictionary<Renderer, (Mesh originalMesh, Mesh clonedMesh)> rendererMeshClones,
            Action<UnityEngine.Object, UnityEngine.Object> onAssetReplaced,
            TexZeroMaterialReportEntry entry,
            List<string> notes,
            Dictionary<(Texture2D tex, int dim, bool isNormal, bool isSrgb), Texture2D> downscaledTexCache = null)
        {
            TexZeroMode effectiveMode = plan.EffectiveMainMode;
            Texture2D mainTex = plan.MainTex;

            if (effectiveMode == TexZeroMode.KeepTexture || mainTex == null)
            {
                entry.AppliedMode = TexZeroMode.KeepTexture;
                entry.MeasuredPsnrDb = 99.99;
                entry.MeasuredSsim = 1.0;
                return;
            }

            RgbaImage img = TexZeroTextureReader.ReadRgbaImage(mainTex, 256);
            if (img == null)
            {
                entry.AppliedMode = TexZeroMode.KeepTexture;
                notes.Add("Failed to read _MainTex");
                return;
            }

            Shader fixedShader = TexZeroShaderResolver.FindFixedShader(plan.RenderVariant);
            if (fixedShader == null)
            {
                Debug.LogError($"[TexZero] Fixed shader '{TexZeroShaderResolver.GetFixedShaderName(plan.RenderVariant)}' not found!");
                entry.AppliedMode = TexZeroMode.KeepTexture;
                notes.Add("Fixed shader missing");
                return;
            }

            bool hasMeshUsers = users != null && users.Count > 0;
            uint baseFlags = plan.OutlineSharesMain ? 2u : 0u;
            string hash = !string.IsNullOrEmpty(plan.MainTexHash) ? plan.MainTexHash : img.ComputeContentHashHex();

            switch (effectiveMode)
            {
                case TexZeroMode.Tex2DCrispEdge:
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    int targetDim = plan.Tex2DTargetResolution == TexZeroTex2DTargetResolution.Max256 ? 256
                                  : (plan.Tex2DTargetResolution == TexZeroTex2DTargetResolution.Max512 ? 512
                                  : (plan.Tex2DTargetResolution == TexZeroTex2DTargetResolution.Max1024 ? 1024 : 0));

                    var sharedDownMap = downscaledTexCache ?? new Dictionary<(Texture2D, int, bool, bool), Texture2D>();

                    Texture2D finalTex = mainTex;
                    if (targetDim > 0 && (mainTex.width > targetDim || mainTex.height > targetDim))
                    {
                        var mainKey = (mainTex, targetDim, false, true);
                        if (!sharedDownMap.TryGetValue(mainKey, out finalTex))
                        {
                            finalTex = TexZeroTextureReader.CreateDownscaledTexture2D(mainTex, targetDim, compress: true, isNormalMap: false, isSrgb: true);
                            if (finalTex != null && finalTex != mainTex)
                            {
                                onAssetReplaced?.Invoke(mainTex, finalTex);
                            }
                            sharedDownMap[mainKey] = finalTex;
                        }
                    }

                    TexZeroShaderResolver.AssignShaderPreservingState(clonedMat, fixedShader);
                    if (finalTex != null && finalTex != mainTex)
                    {
                        // Replace EVERY texture slot on the cloned material that referenced the original 2048px mainTex
                        // (_MainTex, _BaseMap, _BaseColorMap, _OutlineTex, etc.) so the full-res source is 100% detached!
                        string[] allTexProps = clonedMat.GetTexturePropertyNames();
                        for (int tp = 0; tp < allTexProps.Length; tp++)
                        {
                            if (clonedMat.GetTexture(allTexProps[tp]) == mainTex)
                                clonedMat.SetTexture(allTexProps[tp], finalTex);
                        }
                        PurgeSavedTextureReference(clonedMat, "_MainTex", mainTex);
                    }

                    // Phase 12/22: Downscale secondary slots (_BumpMap, _EmissionMap, masks, etc.) for HybridFaceTex2D
                    // (capped <= 256px) and standalone Tex2DCrispEdge when DownscaleSecondarySlotsInTex2DCrispEdge is ON
                    // (linked to targetDim: 512/256/1024px, with Streaming Mipmaps enabled and normal/linear preservation).
                    int secDim = plan.IsHybridFocalFace
                        ? (targetDim > 0 ? Math.Min(256, targetDim) : 256)
                        : (plan.DownscaleSecondarySlotsInTex2DCrispEdge ? targetDim : 0);

                    if (secDim > 0)
                    {
                        bool stripInactiveSlots = plan.IsHybridFocalFace || optimizer.OptimizationProfile == TexZeroOptimizationProfile.ExtremeZeroTex;
                        string[] secProps = clonedMat.GetTexturePropertyNames();
                        for (int tp = 0; tp < secProps.Length; tp++)
                        {
                            string prop = secProps[tp];
                            if (prop == "_MainTex" || prop == "_BaseMap" || prop == "_BaseColorMap" ||
                                (prop == "_OutlineTex" && plan.OutlineSharesMain))
                                continue;
                            Texture2D secTex = clonedMat.GetTexture(prop) as Texture2D;
                            if (secTex == null || secTex == finalTex) continue;
                            if (plan.RespectGuard && plan.Guard != null && plan.Guard.IsTextureSwapped(prop))
                                continue;

                            if (stripInactiveSlots)
                            {
                                string toggle = InferFeatureToggleForSlot(prop);
                                if (!string.IsNullOrEmpty(toggle) && !IsFeatureActive(clonedMat, toggle) &&
                                    TexZeroGuardPolicy.CanStripFeatureToggle(plan.Guard, plan.RespectGuard, toggle, null))
                                {
                                    clonedMat.SetTexture(prop, null);
                                    PurgeSavedTextureReference(clonedMat, prop, secTex);
                                    entry.ReducedOrStrippedSecondarySlots++;
                                    continue;
                                }
                            }

                            if (secTex.width > secDim || secTex.height > secDim)
                            {
                                bool isNormal = prop.IndexOf("Bump", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                prop.IndexOf("Normal", StringComparison.OrdinalIgnoreCase) >= 0;
                                bool isLinear = isNormal ||
                                                prop.IndexOf("Mask", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                prop.IndexOf("Gloss", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                prop.IndexOf("Metallic", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                prop.IndexOf("Smoothness", StringComparison.OrdinalIgnoreCase) >= 0;
                                var secKey = (secTex, secDim, isNormal, !isLinear);
                                if (!sharedDownMap.TryGetValue(secKey, out Texture2D downSec))
                                {
                                    downSec = TexZeroTextureReader.CreateDownscaledTexture2D(
                                        secTex, secDim, compress: true, isNormalMap: isNormal, isSrgb: !isLinear);
                                    if (downSec != null && downSec != secTex)
                                        onAssetReplaced?.Invoke(secTex, downSec);
                                    sharedDownMap[secKey] = downSec;
                                }
                                if (downSec != null && downSec != secTex)
                                {
                                    clonedMat.SetTexture(prop, downSec);
                                    PurgeSavedTextureReference(clonedMat, prop, secTex);
                                    entry.ReducedOrStrippedSecondarySlots++;
                                }
                            }
                        }
                    }

                    float crispStr = plan.CrispEdgeStrength > 0.001f
                        ? Mathf.Clamp01(plan.CrispEdgeStrength)
                        : Mathf.Clamp01(optimizer.CrispEdgeStrength > 0.001f ? optimizer.CrispEdgeStrength : 0.85f);
                    float crispThr = Mathf.Clamp(plan.CrispEdgeThreshold, 0.02f, 0.50f);
                    float rcasStr = plan.SuperResMode != TexZeroSuperResMode.Off ? Mathf.Clamp01(plan.SuperResStrength) : 0f;
                    float mnStr = Mathf.Clamp01(plan.MicroNormalStrength);
                    int pdMode = (plan.ProceduralDetailMode == TexZeroProceduralDetailMode.Off ||
                                  plan.ProceduralDetailMode == TexZeroProceduralDetailMode.AutoByMaterial)
                        ? 0 : (int)plan.ProceduralDetailMode;
                    float pdStr = pdMode >= 2 ? Mathf.Clamp01(plan.ProceduralDetailStrength) : 0f;

                    clonedMat.SetFloat("_TZ_Mode", TexZeroShaderModeId.Tex2DCrispEdge);
                    clonedMat.SetFloat("_TZ_Flags", baseFlags);
                    clonedMat.SetFloat("_TZ_ParamCount", 0f);
                    if (clonedMat.HasProperty("_TZ_CrispVersion"))
                        clonedMat.SetFloat("_TZ_CrispVersion", (float)plan.CrispBoundaryVersion);
                    if (clonedMat.HasProperty("_TZ_CrispEdgeStrength"))
                        clonedMat.SetFloat("_TZ_CrispEdgeStrength", crispStr);
                    if (clonedMat.HasProperty("_TZ_CrispEdgeThreshold"))
                        clonedMat.SetFloat("_TZ_CrispEdgeThreshold", crispThr);
                    if (clonedMat.HasProperty("_TZ_RcasStrength"))
                        clonedMat.SetFloat("_TZ_RcasStrength", rcasStr);
                    if (clonedMat.HasProperty("_TZ_MicroNormalStrength"))
                        clonedMat.SetFloat("_TZ_MicroNormalStrength", mnStr);
                    if (clonedMat.HasProperty("_TZ_ProcDetailMode"))
                        clonedMat.SetFloat("_TZ_ProcDetailMode", pdMode);
                    if (clonedMat.HasProperty("_TZ_ProcDetailStrength"))
                        clonedMat.SetFloat("_TZ_ProcDetailStrength", pdStr);
                    if (clonedMat.HasProperty("_TZ_MicroDetailParams") && pdMode >= 2)
                        clonedMat.SetVector("_TZ_MicroDetailParams", ToVec4(plan.MicroDetailParams));

                    sw.Stop();
                    entry.AppliedMode = TexZeroMode.Tex2DCrispEdge;
                    entry.EncodeTimeMs = sw.Elapsed.TotalMilliseconds;
                    notes.Add($"Tex2DCrispEdge({(plan.CrispBoundaryVersion == TexZeroCrispBoundaryVersion.V2_DualDiagLineart ? "v2" : "v1")}, {(finalTex != null ? finalTex.width + "px" : "orig")}, 0-bake)");
                    break;
                }

                case TexZeroMode.SolidColor:
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    SolidColorResult solid = TexZeroEncodingCache.GetOrEncodeSolid(hash, img, thresholds.SolidMaxAbsError);
                    sw.Stop();
                    QualityMetrics qm = ImageMetrics.Compute(img, SolidColorEncoder.Decode(solid, img.Width, img.Height));

                    // Note: _TZ_SolidColor holds the baked texture color while _Color remains UNCHANGED!
                    // This guarantees animated _Color curves continue working seamlessly!
                    DetachMainTexAndDuplicates(clonedMat, mainTex, plan.OutlineSharesMain);
                    TexZeroShaderResolver.AssignShaderPreservingState(clonedMat, fixedShader);
                    clonedMat.SetFloat("_TZ_Mode", TexZeroShaderModeId.SolidColor);
                    clonedMat.SetFloat("_TZ_Flags", baseFlags);
                    clonedMat.SetFloat("_TZ_ParamCount", 0f);
                    clonedMat.SetColor("_TZ_SolidColor", new Color(solid.Color.X, solid.Color.Y, solid.Color.Z, solid.Color.W));
                    PurgeSavedTextureReference(clonedMat, "_MainTex", mainTex);

                    entry.AppliedMode = TexZeroMode.SolidColor;
                    entry.MeasuredPsnrDb = qm.PsnrRgbDb;
                    entry.MeasuredSsim = qm.Ssim;
                    entry.EncodeTimeMs = sw.Elapsed.TotalMilliseconds;
                    break;
                }

                case TexZeroMode.Parametric2DGS:
                {
                    Gaussian2DResult gs = TexZeroEncodingCache.GetOrEncodeGaussian2D(hash, img, preset.GaussianCount, preset.GaussianRefineSteps);
                    QualityMetrics qm = ImageMetrics.Compute(img, Gaussian2DEncoder.Decode(gs, img.Width, img.Height));

                    DetachMainTexAndDuplicates(clonedMat, mainTex, plan.OutlineSharesMain);
                    TexZeroShaderResolver.AssignShaderPreservingState(clonedMat, fixedShader);
                    clonedMat.SetFloat("_TZ_Mode", TexZeroShaderModeId.Parametric2DGS);
                    clonedMat.SetFloat("_TZ_Flags", baseFlags | (gs.AlphaVaries ? 1u : 0u));
                    clonedMat.SetFloat("_TZ_ParamCount", gs.Count);
                    clonedMat.SetVector("_TZ_BaseColor", ToVec4(gs.BaseColor));
                    WriteParameterBank(clonedMat, gs.PackedVectors);
                    PurgeSavedTextureReference(clonedMat, "_MainTex", mainTex);

                    entry.AppliedMode = TexZeroMode.Parametric2DGS;
                    entry.MeasuredPsnrDb = qm.PsnrRgbDb;
                    entry.MeasuredSsim = qm.Ssim;
                    entry.EncodeTimeMs = gs.EncodeTimeMs;
                    break;
                }

                case TexZeroMode.EdgeSplitSmoothFixed:
                {
                    EdgeSplitSmoothFixedResult es = TexZeroEncodingCache.GetOrEncodeEdgeSplitFixed(
                        hash, img, EdgeSplitSmoothEncoder.FixedMaxSegments);
                    QualityMetrics qm = ImageMetrics.Compute(img, EdgeSplitSmoothEncoder.DecodeFixed(es, img.Width, img.Height));

                    DetachMainTexAndDuplicates(clonedMat, mainTex, plan.OutlineSharesMain);
                    TexZeroShaderResolver.AssignShaderPreservingState(clonedMat, fixedShader);
                    clonedMat.SetFloat("_TZ_Mode", TexZeroShaderModeId.EdgeSplitSmoothFixed);
                    clonedMat.SetFloat("_TZ_Flags", baseFlags);
                    clonedMat.SetFloat("_TZ_ParamCount", es.SegmentCount);
                    WriteParameterBank(clonedMat, es.PackedVectors);
                    PurgeSavedTextureReference(clonedMat, "_MainTex", mainTex);

                    entry.AppliedMode = TexZeroMode.EdgeSplitSmoothFixed;
                    entry.MeasuredPsnrDb = qm.PsnrRgbDb;
                    entry.MeasuredSsim = qm.Ssim;
                    entry.EncodeTimeMs = es.EncodeTimeMs;
                    break;
                }

                case TexZeroMode.DiffusionCurvesFixed:
                {
                    DiffusionCurvesFixedResult dc = TexZeroEncodingCache.GetOrEncodeDiffusionFixed(
                        hash, img, preset.DiffusionFixedMaxCurves);
                    QualityMetrics qm = ImageMetrics.Compute(img, DiffusionCurvesEncoder.DecodeFixed(dc, img.Width, img.Height));

                    DetachMainTexAndDuplicates(clonedMat, mainTex, plan.OutlineSharesMain);
                    TexZeroShaderResolver.AssignShaderPreservingState(clonedMat, fixedShader);
                    clonedMat.SetFloat("_TZ_Mode", TexZeroShaderModeId.DiffusionCurvesFixed);
                    clonedMat.SetFloat("_TZ_Flags", baseFlags);
                    clonedMat.SetFloat("_TZ_ParamCount", dc.CurveCount);
                    WriteParameterBank(clonedMat, dc.PackedVectors);
                    PurgeSavedTextureReference(clonedMat, "_MainTex", mainTex);

                    entry.AppliedMode = TexZeroMode.DiffusionCurvesFixed;
                    entry.MeasuredPsnrDb = qm.PsnrRgbDb;
                    entry.MeasuredSsim = qm.Ssim;
                    entry.EncodeTimeMs = dc.EncodeTimeMs;
                    break;
                }

                case TexZeroMode.TinyNeuralMLP:
                {
                    TinyNeuralMlpResult mlp = TinyNeuralMlpEncoder.Encode(
                        img, preset.MlpTrainingResolution, preset.MlpEpochs, preset.MlpMaxTimeMs, useCache: true);
                    QualityMetrics qm = ImageMetrics.Compute(img, TinyNeuralMlpEncoder.Decode(mlp, img.Width, img.Height));

                    DetachMainTexAndDuplicates(clonedMat, mainTex, plan.OutlineSharesMain);
                    TexZeroShaderResolver.AssignShaderPreservingState(clonedMat, fixedShader);
                    clonedMat.SetFloat("_TZ_Mode", TexZeroShaderModeId.TinyNeuralMLP);
                    clonedMat.SetFloat("_TZ_Flags", baseFlags);
                    clonedMat.SetFloat("_TZ_ParamCount", 62f);
                    clonedMat.SetVector("_TZ_BaseColor", ToVec4(mlp.BaseColor));
                    WriteParameterBank(clonedMat, mlp.PackedVectors);
                    PurgeSavedTextureReference(clonedMat, "_MainTex", mainTex);

                    entry.AppliedMode = TexZeroMode.TinyNeuralMLP;
                    entry.MeasuredPsnrDb = qm.PsnrRgbDb;
                    entry.MeasuredSsim = qm.Ssim;
                    entry.EncodeTimeMs = mlp.EncodeTimeMs;
                    break;
                }

                case TexZeroMode.VertexColorBake:
                {
                    if (!hasMeshUsers)
                    {
                        Gaussian2DResult gs = TexZeroEncodingCache.GetOrEncodeGaussian2D(hash, img, preset.GaussianCount, preset.GaussianRefineSteps);
                        QualityMetrics qm = ImageMetrics.Compute(img, Gaussian2DEncoder.Decode(gs, img.Width, img.Height));
                        DetachMainTexAndDuplicates(clonedMat, mainTex, plan.OutlineSharesMain);
                        TexZeroShaderResolver.AssignShaderPreservingState(clonedMat, fixedShader);
                        clonedMat.SetFloat("_TZ_Mode", TexZeroShaderModeId.Parametric2DGS);
                        clonedMat.SetFloat("_TZ_Flags", baseFlags | (gs.AlphaVaries ? 1u : 0u));
                        clonedMat.SetFloat("_TZ_ParamCount", gs.Count);
                        clonedMat.SetVector("_TZ_BaseColor", ToVec4(gs.BaseColor));
                        WriteParameterBank(clonedMat, gs.PackedVectors);
                        PurgeSavedTextureReference(clonedMat, "_MainTex", mainTex);
                        entry.AppliedMode = TexZeroMode.Parametric2DGS;
                        entry.UsedFallback = true;
                        notes.Add("No mesh users for VertexColorBake -> 2DGS");
                        entry.MeasuredPsnrDb = qm.PsnrRgbDb;
                        entry.MeasuredSsim = qm.Ssim;
                        entry.EncodeTimeMs = gs.EncodeTimeMs;
                        break;
                    }

                    int totalAddedTris = 0;
                    double totalBakeMs = 0.0;
                    double psnrSum = 0.0;
                    double ssimSum = 0.0;
                    int evalCount = 0;

                    for (int u = 0; u < users.Count; u++)
                    {
                        Renderer r = users[u].renderer;
                        int smIdx = users[u].submeshIndex;
                        Mesh currentMesh = GetRendererMesh(r);
                        if (currentMesh == null) continue;

                        Mesh origMesh = currentMesh;
                        Mesh workingMesh;
                        if (rendererMeshClones != null)
                        {
                            if (rendererMeshClones.TryGetValue(r, out var tracked) && tracked.clonedMesh != null)
                            {
                                origMesh = tracked.originalMesh;
                                workingMesh = tracked.clonedMesh;
                            }
                            else
                            {
                                workingMesh = currentMesh;
                            }
                        }
                        else
                        {
                            workingMesh = meshReplacements.TryGetValue(currentMesh, out Mesh existingClone) ? existingClone : currentMesh;
                        }

                        MeshGeometryData geom = FromUnityMesh(workingMesh);
                        VertexColorBakeResult bake = VertexColorBaker.Bake(
                            geom, img, smIdx, preset.VertexMaxAddedTriangles, preset.VertexColorErrorThreshold);

                        Mesh bakedUnityMesh = ToUnityMesh(bake.BakedMesh, workingMesh);
                        if (rendererMeshClones != null)
                            rendererMeshClones[r] = (origMesh, bakedUnityMesh);
                        else
                            meshReplacements[origMesh] = bakedUnityMesh;

                        SetRendererMesh(r, bakedUnityMesh);
                        onAssetReplaced?.Invoke(origMesh, bakedUnityMesh);

                        totalAddedTris += bake.AddedTriangles;
                        totalBakeMs += bake.EncodeTimeMs;

                        RgbaImage raster = VertexColorBaker.RasterizeUvColorMap(bake.BakedMesh, Math.Min(128, img.Width), Math.Min(128, img.Height), smIdx);
                        QualityMetrics qm = ImageMetrics.Compute(img, raster);
                        psnrSum += qm.PsnrRgbDb;
                        ssimSum += qm.Ssim;
                        evalCount++;
                    }

                    DetachMainTexAndDuplicates(clonedMat, mainTex, plan.OutlineSharesMain);
                    TexZeroShaderResolver.AssignShaderPreservingState(clonedMat, fixedShader);
                    clonedMat.SetFloat("_TZ_Mode", TexZeroShaderModeId.VertexColorBake);
                    clonedMat.SetFloat("_TZ_Flags", baseFlags);
                    clonedMat.SetFloat("_TZ_ParamCount", 0f);
                    PurgeSavedTextureReference(clonedMat, "_MainTex", mainTex);

                    entry.AppliedMode = TexZeroMode.VertexColorBake;
                    entry.AddedTriangles = totalAddedTris;
                    entry.EncodeTimeMs = totalBakeMs;
                    entry.MeasuredPsnrDb = evalCount > 0 ? psnrSum / evalCount : 0.0;
                    entry.MeasuredSsim = evalCount > 0 ? ssimSum / evalCount : 0.0;
                    break;
                }
            }
        }

        private static bool HasAnyBakeableNonConstantSecondary(Material mat, TexZeroMaterialBakePlan plan, float constantTol)
        {
            if (plan.NormalPolicy == TexZeroNormalPolicy.BakeToPackedNormal &&
                IsFeatureActive(mat, "_UseBumpMap") &&
                mat.HasProperty("_BumpMap") && mat.GetTexture("_BumpMap") is Texture2D)
                return true;

            if (plan.EmissionPolicy == TexZeroEmissionPolicy.BakeToShader &&
                IsFeatureActive(mat, "_UseEmission") &&
                mat.HasProperty("_EmissionMap") && mat.GetTexture("_EmissionMap") is Texture2D)
                return true;

            if (plan.MaskPolicy == TexZeroSecondaryMaskPolicy.BakeToShader)
            {
                for (int i = 0; i < SecondaryMaskSlots.Length; i++)
                {
                    SecondarySlotSpec spec = SecondaryMaskSlots[i];
                    if (!spec.SupportsBlobBake || !mat.HasProperty(spec.TexProp)) continue;
                    if (!IsFeatureActive(mat, spec.FeatureToggleProp)) continue;
                    if (mat.GetTexture(spec.TexProp) is Texture2D tex)
                    {
                        RgbaImage img = TexZeroTextureReader.ReadLinearMaskImage(tex, 64);
                        if (img != null && !SecondarySlotEncoder.AnalyzeForReduction(img, constantTol).IsConstant)
                            return true;
                    }
                }
            }
            return false;
        }

        private static void CollectBakeableSecondarySlots(
            Material mat,
            TexZeroMaterialBakePlan plan,
            TexZeroPresetSettings preset,
            float constantTol)
        {
            TexZeroDataTexBudgetProfile dtProf = plan.UsesDataTexture
                ? TexZeroDataTexBudgetProfile.Resolve(plan.DataTexBudget, preset)
                : null;
            int secNormalRes = dtProf != null ? dtProf.SecondaryNormalBc5Resolution : preset.SecondaryNormalBc5Resolution;
            int secEmiRes = dtProf != null ? dtProf.SecondaryEmissionResolution : preset.SecondaryEmissionResolution;
            int secMaskRes = dtProf != null ? dtProf.SecondaryMaskResolution : preset.SecondaryMaskResolution;

            // 1. Normal map (_BumpMap) -> Phase 6/14 4x4 BC5 / VQ-BC5 (128..256px!)
            if (plan.NormalPolicy == TexZeroNormalPolicy.BakeToPackedNormal &&
                TexZeroGuardPolicy.CanBakeSecondarySlot(plan.Guard, plan.RespectGuard, "_BumpMap") &&
                IsFeatureActive(mat, "_UseBumpMap") &&
                mat.HasProperty("_BumpMap") &&
                mat.GetTexture("_BumpMap") is Texture2D bumpTex)
            {
                RgbaImage nImg = TexZeroTextureReader.ReadNormalImage(bumpTex, 128);
                if (nImg != null)
                {
                    plan.BakedSecondarySlots.Add(new TexZeroSecondarySlotPlan
                    {
                        PropertyName = "_BumpMap",
                        Texture = bumpTex,
                        ContentHash = nImg.ComputeContentHashHex(),
                        IsNormalMap = true,
                        TargetResolution = secNormalRes
                    });
                }
            }

            // 2. Emission map (_EmissionMap)
            if (plan.EmissionPolicy == TexZeroEmissionPolicy.BakeToShader &&
                TexZeroGuardPolicy.CanBakeSecondarySlot(plan.Guard, plan.RespectGuard, "_EmissionMap") &&
                IsFeatureActive(mat, "_UseEmission") &&
                mat.HasProperty("_EmissionMap") &&
                mat.GetTexture("_EmissionMap") is Texture2D emiTex)
            {
                RgbaImage eImg = TexZeroTextureReader.ReadRgbaImage(emiTex, 128);
                if (eImg != null)
                {
                    SecondaryScalarReduction red = SecondarySlotEncoder.AnalyzeForReduction(eImg, constantTol);
                    if (!red.IsConstant || !TexZeroGuardPolicy.CanStripOrFoldEmission(plan.Guard, plan.RespectGuard, "_EmissionMap", "_UseEmission", "_EmissionColor", isSecondaryEmission: false))
                    {
                        plan.BakedSecondarySlots.Add(new TexZeroSecondarySlotPlan
                        {
                            PropertyName = "_EmissionMap",
                            Texture = emiTex,
                            ContentHash = eImg.ComputeContentHashHex(),
                            IsEmission = true,
                            IsColorBc1 = true,
                            TargetResolution = secEmiRes
                        });
                    }
                }
            }

            // 3. Masks
            if (plan.MaskPolicy == TexZeroSecondaryMaskPolicy.BakeToShader)
            {
                for (int i = 0; i < SecondaryMaskSlots.Length; i++)
                {
                    SecondarySlotSpec spec = SecondaryMaskSlots[i];
                    if (!spec.SupportsBlobBake || !mat.HasProperty(spec.TexProp)) continue;
                    if (!TexZeroGuardPolicy.CanBakeSecondarySlot(plan.Guard, plan.RespectGuard, spec.TexProp)) continue;
                    if (spec.TexProp == "_OutlineWidthMask" &&
                        plan.RenderVariant != LilToonRenderVariant.OpaqueOutline &&
                        plan.RenderVariant != LilToonRenderVariant.CutoutOutline &&
                        plan.RenderVariant != LilToonRenderVariant.TransparentOutline)
                        continue;

                    if (!IsFeatureActive(mat, spec.FeatureToggleProp)) continue;

                    Texture2D tex = mat.GetTexture(spec.TexProp) as Texture2D;
                    if (tex == null) continue;

                    // Phase 6 fix: ALL color secondary slots (_ShadowColorTex, _RimColorTex, _BacklightColorTex) must read RGB and bake as BC1!
                    RgbaImage img = spec.IsColor
                        ? TexZeroTextureReader.ReadRgbaImage(tex, 128)
                        : TexZeroTextureReader.ReadLinearMaskImage(tex, 128);
                    if (img == null) continue;

                    SecondaryScalarReduction red = SecondarySlotEncoder.AnalyzeForReduction(img, constantTol);
                    bool canFold = spec.IsAlphaMask
                        ? TexZeroGuardPolicy.CanStripOrFoldAlphaMask(plan.Guard, plan.RespectGuard)
                        : TexZeroGuardPolicy.CanModifyPairedProperty(plan.Guard, plan.RespectGuard, spec.ColorOrFloatProp);
                    if (red.IsConstant && canFold)
                        continue; // Constant mask will be folded cleanly to 0 bytes instead of wasting blob space!

                    plan.BakedSecondarySlots.Add(new TexZeroSecondarySlotPlan
                    {
                        PropertyName = spec.TexProp,
                        Texture = tex,
                        ContentHash = img.ComputeContentHashHex(),
                        IsColorBc1 = spec.IsColor,
                        IsMask4Bit = !spec.IsColor,
                        TargetResolution = spec.IsAlphaMask
                            ? Math.Max(96, secMaskRes)
                            : secMaskRes
                    });
                }
            }
        }

        private static void ProcessRemainingSecondarySlots(
            Material mat,
            TexZeroMaterialBakePlan plan,
            HashSet<string> alreadyBakedProps,
            float constantTol,
            TexZeroMaterialReportEntry entry,
            List<string> notes)
        {
            // 1. Normal maps (_BumpMap, _Bump2ndMap)
            ProcessNormalSlot(mat, "_BumpMap", "_UseBumpMap", "_BumpScale", plan, alreadyBakedProps, entry, notes);
            ProcessNormalSlot(mat, "_Bump2ndMap", "_UseBump2ndMap", "_Bump2ndScale", plan, alreadyBakedProps, entry, notes);

            // 2. Emission maps (_EmissionMap, _Emission2ndMap)
            ProcessEmissionSlot(mat, "_EmissionMap", "_UseEmission", "_EmissionColor", plan, alreadyBakedProps, constantTol, entry, notes);
            ProcessEmissionSlot(mat, "_Emission2ndMap", "_UseEmission2nd", "_Emission2ndColor", plan, alreadyBakedProps, constantTol, entry, notes);

            // 3. Secondary masks
            if (plan.MaskPolicy == TexZeroSecondaryMaskPolicy.KeepTexture) return;

            for (int i = 0; i < SecondaryMaskSlots.Length; i++)
            {
                SecondarySlotSpec spec = SecondaryMaskSlots[i];
                if (alreadyBakedProps.Contains(spec.TexProp)) continue;
                if (!mat.HasProperty(spec.TexProp)) continue;

                Texture2D tex = mat.GetTexture(spec.TexProp) as Texture2D;
                if (tex == null) continue;

                // If the feature toggle is OFF (e.g. _UseMatCap == 0) and not animated, detach unused texture safely
                if (!IsFeatureActive(mat, spec.FeatureToggleProp))
                {
                    if (plan.MaskPolicy != TexZeroSecondaryMaskPolicy.KeepTexture &&
                        TexZeroGuardPolicy.CanStripFeatureToggle(plan.Guard, plan.RespectGuard, spec.FeatureToggleProp, spec.ColorOrFloatProp))
                    {
                        mat.SetTexture(spec.TexProp, null);
                        PurgeSavedTextureReference(mat, spec.TexProp, tex);
                        entry.ReducedOrStrippedSecondarySlots++;
                    }
                    continue;
                }

                // Skip _OutlineTex if it wasn't shared with _MainTex and policy is only FoldConstantOnly
                RgbaImage img = spec.IsColor
                    ? TexZeroTextureReader.ReadRgbaImage(tex, 64)
                    : TexZeroTextureReader.ReadLinearMaskImage(tex, 64);
                if (img == null) continue;

                SecondaryScalarReduction red = SecondarySlotEncoder.AnalyzeForReduction(img, constantTol);

                bool allowScalarReduce =
                    plan.MaskPolicy == TexZeroSecondaryMaskPolicy.ReduceToScalar ||
                    (plan.MaskPolicy == TexZeroSecondaryMaskPolicy.BakeToShader && !alreadyBakedProps.Contains(spec.TexProp));

                if (!red.IsConstant && !allowScalarReduce) continue;

                if (spec.IsShadowColorTex)
                {
                    if (red.MeanColor.W < 0.05f || allowScalarReduce)
                    {
                        mat.SetTexture(spec.TexProp, null);
                        PurgeSavedTextureReference(mat, spec.TexProp, tex);
                        if (red.IsConstant) entry.FoldedSecondarySlots++;
                        else entry.ReducedOrStrippedSecondarySlots++;
                    }
                    continue;
                }

                if (spec.IsAlphaMask)
                {
                    if (TexZeroGuardPolicy.CanStripOrFoldAlphaMask(plan.Guard, plan.RespectGuard))
                    {
                        if (red.MeanRed >= 0.95f)
                        {
                            if (mat.HasProperty("_AlphaMaskMode")) mat.SetFloat("_AlphaMaskMode", 0f);
                        }
                        else if (mat.HasProperty("_AlphaMaskScale") && mat.HasProperty("_AlphaMaskValue"))
                        {
                            float curScale = mat.GetFloat("_AlphaMaskScale");
                            float curVal = mat.GetFloat("_AlphaMaskValue");
                            mat.SetFloat("_AlphaMaskValue", Mathf.Clamp01(red.MeanRed * curScale + curVal));
                            mat.SetFloat("_AlphaMaskScale", 0f);
                        }
                        mat.SetTexture(spec.TexProp, null);
                        PurgeSavedTextureReference(mat, spec.TexProp, tex);
                        if (red.IsConstant) entry.FoldedSecondarySlots++;
                        else entry.ReducedOrStrippedSecondarySlots++;
                    }
                    else
                    {
                        notes.Add("Guard kept _AlphaMask");
                    }
                    continue;
                }

                // Check FX Animator Guard before mutating paired property or swapping/UV-animated texture slot
                if (!TexZeroGuardPolicy.CanBakeSecondarySlot(plan.Guard, plan.RespectGuard, spec.TexProp) ||
                    (plan.RespectGuard && plan.Guard != null && plan.Guard.IsUvAnimatedForSlot(spec.TexProp)) ||
                    !TexZeroGuardPolicy.CanModifyPairedProperty(plan.Guard, plan.RespectGuard, spec.ColorOrFloatProp))
                {
                    notes.Add($"Guard blocked folding {spec.TexProp} (animated {spec.ColorOrFloatProp}/UV/swap)");
                    continue;
                }

                if (spec.IsColor && mat.HasProperty(spec.ColorOrFloatProp))
                {
                    Color cur = mat.GetColor(spec.ColorOrFloatProp);
                    Color mul = new Color(cur.r * red.MeanColor.X, cur.g * red.MeanColor.Y, cur.b * red.MeanColor.Z, cur.a * red.MeanColor.W);
                    mat.SetColor(spec.ColorOrFloatProp, mul);
                    mat.SetTexture(spec.TexProp, null);
                    PurgeSavedTextureReference(mat, spec.TexProp, tex);
                    if (red.IsConstant) entry.FoldedSecondarySlots++;
                    else entry.ReducedOrStrippedSecondarySlots++;
                }
                else if (!spec.IsColor && mat.HasProperty(spec.ColorOrFloatProp))
                {
                    float cur = mat.GetFloat(spec.ColorOrFloatProp);
                    mat.SetFloat(spec.ColorOrFloatProp, cur * red.MeanRed);
                    mat.SetTexture(spec.TexProp, null);
                    PurgeSavedTextureReference(mat, spec.TexProp, tex);
                    if (red.IsConstant) entry.FoldedSecondarySlots++;
                    else entry.ReducedOrStrippedSecondarySlots++;
                }
            }
        }

        private static void ProcessNormalSlot(
            Material mat,
            string texProp,
            string useProp,
            string scaleProp,
            TexZeroMaterialBakePlan plan,
            HashSet<string> alreadyBakedProps,
            TexZeroMaterialReportEntry entry,
            List<string> notes)
        {
            if (alreadyBakedProps.Contains(texProp) || !mat.HasProperty(texProp)) return;
            Texture2D bumpTex = mat.GetTexture(texProp) as Texture2D;
            if (bumpTex == null) return;

            bool shouldStrip =
                plan.NormalPolicy == TexZeroNormalPolicy.StripToFlat ||
                (plan.NormalPolicy == TexZeroNormalPolicy.BakeToPackedNormal && !alreadyBakedProps.Contains(texProp)) ||
                (!IsFeatureActive(mat, useProp) && plan.NormalPolicy != TexZeroNormalPolicy.KeepTexture);

            if (!shouldStrip) return;

            if (!TexZeroGuardPolicy.CanStripFeatureToggle(plan.Guard, plan.RespectGuard, useProp, scaleProp) ||
                !TexZeroGuardPolicy.CanBakeSecondarySlot(plan.Guard, plan.RespectGuard, texProp) ||
                (plan.RespectGuard && plan.Guard != null && plan.Guard.IsUvAnimatedForSlot(texProp)))
            {
                notes.Add($"Guard kept {texProp} (animated {useProp}/{scaleProp}/UV)");
                return;
            }

            if (mat.HasProperty(useProp)) mat.SetFloat(useProp, 0f);
            mat.SetTexture(texProp, null);
            PurgeSavedTextureReference(mat, texProp, bumpTex);
            entry.ReducedOrStrippedSecondarySlots++;
        }

        private static void ProcessEmissionSlot(
            Material mat,
            string texProp,
            string useProp,
            string colorProp,
            TexZeroMaterialBakePlan plan,
            HashSet<string> alreadyBakedProps,
            float constantTol,
            TexZeroMaterialReportEntry entry,
            List<string> notes)
        {
            if (alreadyBakedProps.Contains(texProp) || !mat.HasProperty(texProp)) return;
            if (plan.EmissionPolicy == TexZeroEmissionPolicy.KeepTexture) return;

            Texture2D emiTex = mat.GetTexture(texProp) as Texture2D;
            if (emiTex == null) return;

            bool isSecEmi = texProp == "_Emission2ndMap";
            if (plan.EmissionPolicy == TexZeroEmissionPolicy.Strip || !IsFeatureActive(mat, useProp))
            {
                if (!TexZeroGuardPolicy.CanStripOrFoldEmission(plan.Guard, plan.RespectGuard, texProp, useProp, colorProp, isSecEmi))
                {
                    notes.Add($"Guard blocked stripping {texProp}");
                    return;
                }
                if (mat.HasProperty(useProp)) mat.SetFloat(useProp, 0f);
                mat.SetTexture(texProp, null);
                PurgeSavedTextureReference(mat, texProp, emiTex);
                entry.ReducedOrStrippedSecondarySlots++;
                return;
            }

            RgbaImage img = TexZeroTextureReader.ReadRgbaImage(emiTex, 64);
            if (img == null) return;
            SecondaryScalarReduction red = SecondarySlotEncoder.AnalyzeForReduction(img, constantTol);

            bool allowReduce =
                plan.EmissionPolicy == TexZeroEmissionPolicy.ReduceToScalar ||
                (plan.EmissionPolicy == TexZeroEmissionPolicy.BakeToShader && !alreadyBakedProps.Contains(texProp));

            if (!red.IsConstant && !allowReduce) return;

            if (!TexZeroGuardPolicy.CanStripOrFoldEmission(plan.Guard, plan.RespectGuard, texProp, useProp, colorProp, isSecEmi))
            {
                notes.Add($"Guard blocked folding {texProp} (animated {colorProp}/strength/UV)");
                return;
            }

            if (mat.HasProperty(colorProp))
            {
                Color cur = mat.GetColor(colorProp);
                mat.SetColor(colorProp, new Color(
                    cur.r * red.MeanColor.X, cur.g * red.MeanColor.Y, cur.b * red.MeanColor.Z, cur.a * red.MeanColor.W));
            }
            mat.SetTexture(texProp, null);
            PurgeSavedTextureReference(mat, texProp, emiTex);
            if (red.IsConstant) entry.FoldedSecondarySlots++;
            else entry.ReducedOrStrippedSecondarySlots++;
        }

        private static void CleanupInactiveTextureSlots(Material mat, TexZeroMaterialBakePlan plan, TexZeroMaterialReportEntry entry)
        {
            if (plan.UnsupportedFeatureBlocked) return;
            if (plan.RespectGuard && plan.Guard != null && plan.Guard.HasMaterialSwap) return;
            string[] props = mat.GetTexturePropertyNames();
            for (int i = 0; i < props.Length; i++)
            {
                string prop = props[i];
                Texture2D t = mat.GetTexture(prop) as Texture2D;
                if (t == null) continue;

                // Only detach if slot's parent feature is disabled and not animated
                string toggle = InferFeatureToggleForSlot(prop);
                if (!string.IsNullOrEmpty(toggle) && !IsFeatureActive(mat, toggle) &&
                    TexZeroGuardPolicy.CanStripFeatureToggle(plan.Guard, plan.RespectGuard, toggle, null))
                {
                    mat.SetTexture(prop, null);
                    PurgeSavedTextureReference(mat, prop, t);
                    entry.ReducedOrStrippedSecondarySlots++;
                }
            }
        }

        private static string InferFeatureToggleForSlot(string texProp)
        {
            if (texProp.StartsWith("_MatCap2nd", StringComparison.Ordinal)) return "_UseMatCap2nd";
            if (texProp.StartsWith("_MatCap", StringComparison.Ordinal)) return "_UseMatCap";
            if (texProp.StartsWith("_Emission2nd", StringComparison.Ordinal)) return "_UseEmission2nd";
            if (texProp.StartsWith("_Emission", StringComparison.Ordinal)) return "_UseEmission";
            if (texProp.StartsWith("_Bump2nd", StringComparison.Ordinal)) return "_UseBump2ndMap";
            if (texProp.StartsWith("_Bump", StringComparison.Ordinal)) return "_UseBumpMap";
            if (texProp.StartsWith("_RimShade", StringComparison.Ordinal)) return "_UseRimShade";
            if (texProp.StartsWith("_Rim", StringComparison.Ordinal)) return "_UseRim";
            if (texProp.StartsWith("_Backlight", StringComparison.Ordinal)) return "_UseBacklight";
            if (texProp.StartsWith("_Shadow", StringComparison.Ordinal)) return "_UseShadow";
            if (texProp == "_SmoothnessTex" || texProp == "_MetallicGlossMap" || texProp == "_ReflectionColorTex") return "_UseReflection";
            if (texProp == "_AlphaMask") return "_AlphaMaskMode";
            if (texProp == "_GlitterColorTex" || texProp == "_GlitterShapeTex") return "_UseGlitter";
            if (texProp == "_AudioLinkMask" || texProp == "_AudioLinkLocalMap") return "_UseAudioLink";
            if (texProp.StartsWith("_Main2nd", StringComparison.Ordinal)) return "_UseMain2ndTex";
            if (texProp.StartsWith("_Main3rd", StringComparison.Ordinal)) return "_UseMain3rdTex";
            // _DissolveMask / _DissolveNoiseMask have no bool toggle (controlled by _DissolveParams.x), so never auto-strip them
            return null;
        }

        private static bool IsFeatureActive(Material mat, string toggleProp)
        {
            if (string.IsNullOrEmpty(toggleProp)) return true;
            if (!mat.HasProperty(toggleProp)) return true;
            return mat.GetFloat(toggleProp) > 0.5f;
        }

        private static bool CanSafelyOverwriteUv0(
            Material mat,
            TexZeroMaterialBakePlan plan,
            List<(Renderer renderer, int submeshIndex)> users,
            float constantTol)
        {
            if (mat == null || plan == null || !plan.UseRepackedUv || plan.RepackLayout == null || plan.RepackLayout.WasSkipped)
                return false;
            if (plan.BakedMainKind == BakedMainEncodingKind.KeepTexture)
                return false;
            if (plan.RepackSourceMeshes == null || plan.RepackSourceMeshes.Count == 0 || plan.RepackSubmeshInputs == null)
                return false;
            if (TexZeroLilToonPolicy.RequiresOriginalUv0(plan.FeatureSnapshot))
                return false;

            // Phase 13 AAO compatibility: if any referencing Renderer has AAO RemoveMeshByMask or RemoveMeshByUVTile,
            // keep UV0 100% untouched (use UV3 fallback) so AAO reads the original UV layout after TexZero runs!
            if (users != null)
            {
                for (int u = 0; u < users.Count; u++)
                {
                    if (TexZeroPlugin.HasAaoUvDependentComponent(users[u].renderer))
                        return false;
                }
            }

            // 1. Verify every baked secondary slot has identity ST & UV0 so resampling into repacked UV0 space is 100% exact
            var bakedSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < plan.BakedSecondarySlots.Count; i++)
            {
                string prop = plan.BakedSecondarySlots[i].PropertyName;
                bakedSet.Add(prop);
                if (!HasIdentityTextureSt(mat, prop)) return false;
                if (prop == "_EmissionMap" && mat.HasProperty("_EmissionMap_UVMode") && Mathf.RoundToInt(mat.GetFloat("_EmissionMap_UVMode")) != 0)
                    return false;
                if (plan.RespectGuard && plan.Guard != null && plan.Guard.IsUvAnimatedForSlot(prop))
                    return false;
            }

            // 2. Verify NO remaining active UV0 texture slot will stay as KeepTexture on this material
            string[] allTexProps = mat.GetTexturePropertyNames();
            for (int i = 0; i < allTexProps.Length; i++)
            {
                string prop = allTexProps[i];
                Texture2D tex = mat.GetTexture(prop) as Texture2D;
                if (tex == null) continue;
                if (prop == "_MainTex" || prop == "_BaseMap" || prop == "_BaseColorMap") continue;
                if (prop == "_OutlineTex" && plan.OutlineSharesMain) continue;
                // MatCap samples view-space normal UV, NOT UV0!
                if (prop == "_MatCapTex" || prop == "_MatCap2ndTex") continue;
                if (bakedSet.Contains(prop)) continue;

                // If slot's parent feature is disabled and not animated, it does not sample UV0
                string toggle = InferFeatureToggleForSlot(prop);
                if (!string.IsNullOrEmpty(toggle) && !IsFeatureActive(mat, toggle))
                {
                    if (!plan.RespectGuard || plan.Guard == null || !plan.Guard.IsPropertyAnimated(toggle))
                        continue;
                }

                // Check if this slot will definitely be removed by secondary policies (strip/reduce/fold-constant)
                if (prop == "_BumpMap" || prop == "_Bump2ndMap")
                {
                    string useProp = prop == "_BumpMap" ? "_UseBumpMap" : "_UseBump2ndMap";
                    string scaleProp = prop == "_BumpMap" ? "_BumpScale" : "_Bump2ndScale";
                    if (plan.NormalPolicy == TexZeroNormalPolicy.StripToFlat &&
                        TexZeroGuardPolicy.CanStripFeatureToggle(plan.Guard, plan.RespectGuard, useProp, scaleProp) &&
                        TexZeroGuardPolicy.CanBakeSecondarySlot(plan.Guard, plan.RespectGuard, prop) &&
                        !(plan.RespectGuard && plan.Guard != null && plan.Guard.IsUvAnimatedForSlot(prop)))
                        continue;
                    return false;
                }

                if (prop == "_EmissionMap" || prop == "_Emission2ndMap")
                {
                    string useProp = prop == "_EmissionMap" ? "_UseEmission" : "_UseEmission2nd";
                    string colProp = prop == "_EmissionMap" ? "_EmissionColor" : "_Emission2ndColor";
                    bool isSecEmi = prop == "_Emission2ndMap";
                    if ((plan.EmissionPolicy == TexZeroEmissionPolicy.Strip ||
                         plan.EmissionPolicy == TexZeroEmissionPolicy.ReduceToScalar) &&
                        TexZeroGuardPolicy.CanStripOrFoldEmission(plan.Guard, plan.RespectGuard, prop, useProp, colProp, isSecEmi))
                        continue;
                    return false;
                }

                // Any other active UV0 texture slot (e.g. _Main2ndTex, kept _ShadowBorderMask, unshared _OutlineTex, etc.):
                // Check if it is a handled SecondaryMaskSlot that will be reduced/folded cleanly
                bool willBeRemoved = false;
                for (int s = 0; s < SecondaryMaskSlots.Length; s++)
                {
                    SecondarySlotSpec spec = SecondaryMaskSlots[s];
                    if (spec.TexProp != prop) continue;
                    bool slotUnprotected =
                        TexZeroGuardPolicy.CanBakeSecondarySlot(plan.Guard, plan.RespectGuard, spec.TexProp) &&
                        !(plan.RespectGuard && plan.Guard != null && plan.Guard.IsUvAnimatedForSlot(spec.TexProp));
                    if (!slotUnprotected) break;

                    if (plan.MaskPolicy == TexZeroSecondaryMaskPolicy.ReduceToScalar ||
                        plan.MaskPolicy == TexZeroSecondaryMaskPolicy.BakeToShader)
                    {
                        if (spec.IsShadowColorTex ||
                            (spec.IsAlphaMask && TexZeroGuardPolicy.CanStripOrFoldAlphaMask(plan.Guard, plan.RespectGuard)) ||
                            (!spec.IsAlphaMask && TexZeroGuardPolicy.CanModifyPairedProperty(plan.Guard, plan.RespectGuard, spec.ColorOrFloatProp)))
                        {
                            willBeRemoved = true;
                        }
                    }
                    else if (plan.MaskPolicy == TexZeroSecondaryMaskPolicy.FoldConstantOnly)
                    {
                        RgbaImage img = spec.IsColor ? TexZeroTextureReader.ReadRgbaImage(tex, 64) : TexZeroTextureReader.ReadLinearMaskImage(tex, 64);
                        bool canFold = spec.IsAlphaMask
                            ? TexZeroGuardPolicy.CanStripOrFoldAlphaMask(plan.Guard, plan.RespectGuard)
                            : TexZeroGuardPolicy.CanModifyPairedProperty(plan.Guard, plan.RespectGuard, spec.ColorOrFloatProp);
                        if (img != null && SecondarySlotEncoder.AnalyzeForReduction(img, constantTol).IsConstant && canFold)
                        {
                            willBeRemoved = true;
                        }
                    }
                    break;
                }

                if (!willBeRemoved)
                    return false;
            }

            // 3. Check shared-vertex collision against other submeshes on every mesh
            var targetSubsByMesh = new Dictionary<int, List<int>>();
            for (int i = 0; i < plan.RepackSubmeshInputs.Count; i++)
            {
                UvSubmeshInput sm = plan.RepackSubmeshInputs[i];
                if (!targetSubsByMesh.TryGetValue(sm.MeshIndex, out var list))
                {
                    list = new List<int>();
                    targetSubsByMesh[sm.MeshIndex] = list;
                }
                if (!list.Contains(sm.SubmeshIndex)) list.Add(sm.SubmeshIndex);
            }

            for (int mIdx = 0; mIdx < plan.RepackSourceMeshes.Count; mIdx++)
            {
                Mesh mesh = plan.RepackSourceMeshes[mIdx];
                if (mesh == null || mesh.subMeshCount <= 1) continue;
                if (!targetSubsByMesh.TryGetValue(mIdx, out var targetSubs)) continue;

                var allSubTris = new List<int[]>(mesh.subMeshCount);
                for (int sm = 0; sm < mesh.subMeshCount; sm++)
                    allSubTris.Add(mesh.GetTriangles(sm));

                if (UvImportanceRepacker.HasSubmeshVertexCollision(allSubTris, targetSubs))
                    return false;
            }

            return true;
        }

        private static bool HasIdentityTextureSt(Material mat, string texProp)
        {
            if (!mat.HasProperty(texProp)) return true;
            Vector2 sc = mat.GetTextureScale(texProp);
            Vector2 off = mat.GetTextureOffset(texProp);
            return Mathf.Approximately(sc.x, 1f) && Mathf.Approximately(sc.y, 1f) &&
                   Mathf.Approximately(off.x, 0f) && Mathf.Approximately(off.y, 0f);
        }

        private static string ComputeCompositeBakeHash(TexZeroMaterialBakePlan plan, TexZeroAvatarOptimizer optimizer)
        {
            var sb = new StringBuilder(256);
            sb.Append("v12a|").Append((int)plan.BakedMainKind)
              .Append('|').Append(plan.MainTexHash ?? "none")
              .Append('|').Append((int)optimizer.QualityPreset)
              .Append('|').Append(plan.PaletteBilinear ? "B" : "N")
              .Append("|F").Append((int)plan.BlockFilter)
              .Append("|AM").Append(plan.EnableAntiMosaic ? "1" : "0")
              .Append("|SR").Append((int)plan.SuperResMode)
              .Append("|MN").Append(plan.MicroNormalStrength > 0.001f ? "1" : "0")
              .Append("|PD").Append((int)plan.ProceduralDetailMode)
              .Append("|PDA").Append(plan.ProceduralDetailFastApprox ? "1" : "0")
              .Append("|GPT").Append((int)plan.GpuPerfTier)
              .Append("|CB").Append(plan.EnableCrispColorBoundary ? "1" : "0")
              .Append("|CBV").Append((int)plan.CrispBoundaryVersion)
              .Append(TexZeroPackedShaderBaker.DiagnosticDisableTileHeaderCache ? "|TH0" : "")
              .Append(TexZeroPackedShaderBaker.DiagnosticDisableAdaptiveYCoCg ? "|AY0" : "")
              .Append(TexZeroPackedShaderBaker.DiagnosticDisableSplitArrays ? "|SA0" : "")
              .Append(TexZeroPackedShaderBaker.DiagnosticLegacyPhase11FxcBaseline ? "|P11FXC" : "")
              .Append('|').Append(optimizer.StripUnusedShaderVariantsOnBuild ? "S1" : "S0")
              .Append('|').Append(optimizer.StripLowPriorityAddVariants ? "LA1" : "LA0")
              .Append('|').Append(optimizer.FastForwardAdd ? "FFA1" : "FFA0")
              .Append('|').Append(plan.OutlineSharesMain ? "OM1" : "OM0")
              .Append('|').Append((int)plan.DctPreset)
              .Append('|').Append(plan.UseRepackedUv && plan.RepackLayout != null
                  ? ((plan.UseUv0Overwrite ? "UVR0:" : "UVR3:") + plan.RepackLayout.LayoutHash)
                  : "UV0")
              .Append('|').Append(((ulong)plan.ActiveFeatures).ToString("X14"))
              .Append(plan.UsesDataTexture ? ("|DT" + (int)plan.DataTexBudget) : "")
              .Append(plan.UsesDataTexture && plan.DataTexMaxSourceResolution != TexZeroMaxSourceResolution.Max1024 ? ("|DTR" + (int)plan.DataTexMaxSourceResolution) : "")
              .Append('|').Append(plan.MainUvCrop.ToHashTag());
            for (int i = 0; i < plan.BakedSecondarySlots.Count; i++)
            {
                TexZeroSecondarySlotPlan sp = plan.BakedSecondarySlots[i];
                sb.Append('|').Append(sp.PropertyName).Append(':').Append(sp.ContentHash).Append(':').Append(sp.TargetResolution);
            }
            return RgbaImage.ComputeShortSha256Hex(Encoding.UTF8.GetBytes(sb.ToString()));
        }

        private static bool IsMaterialUsingUv3(Material mat)
        {
            if (mat == null) return false;
            return TexZeroShaderResolver.BuildFeatureSnapshot(mat).UsesUv3Channel;
        }

        private static string BuildRepackCacheKey(string mainTexHash, List<UvSubmeshInput> inputs, int targetRes, int pad)
        {
            var sb = new StringBuilder(128);
            sb.Append(mainTexHash ?? "none").Append('|').Append(targetRes).Append('|').Append(pad);
            for (int i = 0; i < inputs.Count; i++)
            {
                UvSubmeshInput sm = inputs[i];
                int tLen = sm.Triangles != null ? sm.Triangles.Length : 0;
                int uLen = sm.Uv0 != null ? sm.Uv0.Count : 0;
                int sampleHash = 17;
                if (tLen > 0 && uLen > 0)
                {
                    int step = Math.Max(1, tLen / 16);
                    for (int k = 0; k < tLen; k += step)
                    {
                        int vi = sm.Triangles[k];
                        if (vi >= 0 && vi < uLen)
                        {
                            sampleHash = sampleHash * 31 + (int)Math.Round(sm.Uv0[vi].X * 1000f);
                            sampleHash = sampleHash * 31 + (int)Math.Round(sm.Uv0[vi].Y * 1000f);
                        }
                    }
                }
                sb.Append('|').Append(sm.MeshIndex).Append(':').Append(sm.SubmeshIndex).Append(':').Append(tLen).Append(':').Append(uLen).Append(':').Append(sampleHash);
            }
            return sb.ToString();
        }

        private static void ApplyRepackedUvToMeshes(
            TexZeroMaterialBakePlan plan,
            List<(Renderer renderer, int submeshIndex)> users,
            Dictionary<Mesh, Mesh> meshReplacements,
            Dictionary<Renderer, (Mesh originalMesh, Mesh clonedMesh)> rendererMeshClones,
            Action<UnityEngine.Object, UnityEngine.Object> onAssetReplaced)
        {
            if (plan.RepackLayout == null || plan.RepackSourceMeshes == null || plan.RepackSourceMeshes.Count == 0)
                return;

            // Phase 13: Per-renderer mesh clone isolation!
            // When rendererMeshClones is supplied, each Renderer owns its cloned mesh so:
            //   1. Multi-submesh renderers accumulate UV remaps cleanly onto ONE cloned mesh.
            //   2. Two distinct Renderers sharing the same Mesh asset with DIFFERENT materials get SEPARATE clones
            //      and NEVER overwrite each other's repacked UV0/UV3!
            if (rendererMeshClones != null)
            {
                for (int r = 0; r < plan.RepackLayout.MeshRemaps.Count; r++)
                {
                    MeshUvRemap remap = plan.RepackLayout.MeshRemaps[r];
                    if (remap.MeshIndex < 0 || remap.MeshIndex >= plan.RepackSourceMeshes.Count) continue;
                    Mesh srcMesh = plan.RepackSourceMeshes[remap.MeshIndex];
                    if (srcMesh == null) continue;

                    var appliedRenderers = new HashSet<Renderer>();
                    for (int u = 0; u < users.Count; u++)
                    {
                        Renderer rend = users[u].renderer;
                        if (rend == null || !appliedRenderers.Add(rend)) continue;

                        Mesh origForRend;
                        Mesh targetMesh;
                        bool newlyCloned = false;

                        if (rendererMeshClones.TryGetValue(rend, out var tracked) && tracked.clonedMesh != null)
                        {
                            origForRend = tracked.originalMesh;
                            if (origForRend != srcMesh) continue;
                            targetMesh = tracked.clonedMesh;
                        }
                        else
                        {
                            Mesh curMesh = GetRendererMesh(rend);
                            if (curMesh != srcMesh) continue;
                            origForRend = srcMesh;
                            // UnityEngine.Object.Instantiate preserves 100% of vertices, triangles, normals, tangents, boneWeights, bindposes, and ALL BlendShapes!
                            targetMesh = UnityEngine.Object.Instantiate(srcMesh);
                            targetMesh.name = srcMesh.name + (plan.UseUv0Overwrite ? "_TexZeroUV0" : "_TexZeroUV3");
                            rendererMeshClones[rend] = (origForRend, targetMesh);
                            newlyCloned = true;
                        }

                        WriteRepackedUvChannel(targetMesh, remap, plan.UseUv0Overwrite);

                        if (GetRendererMesh(rend) != targetMesh)
                            SetRendererMesh(rend, targetMesh);

                        if (newlyCloned)
                            onAssetReplaced?.Invoke(origForRend, targetMesh);
                    }
                }
                return;
            }

            // Legacy fallback when caller passes only meshReplacements (backward compatibility)
            var existingClones = new HashSet<Mesh>();
            foreach (var kv in meshReplacements)
                if (kv.Value != null) existingClones.Add(kv.Value);

            for (int r = 0; r < plan.RepackLayout.MeshRemaps.Count; r++)
            {
                MeshUvRemap remap = plan.RepackLayout.MeshRemaps[r];
                if (remap.MeshIndex < 0 || remap.MeshIndex >= plan.RepackSourceMeshes.Count) continue;
                Mesh srcMesh = plan.RepackSourceMeshes[remap.MeshIndex];
                if (srcMesh == null) continue;

                Mesh targetMesh;
                bool newlyCloned = false;
                if (existingClones.Contains(srcMesh))
                {
                    targetMesh = srcMesh;
                }
                else if (meshReplacements.TryGetValue(srcMesh, out Mesh alreadyCloned) && alreadyCloned != null)
                {
                    targetMesh = alreadyCloned;
                }
                else
                {
                    targetMesh = UnityEngine.Object.Instantiate(srcMesh);
                    targetMesh.name = srcMesh.name + (plan.UseUv0Overwrite ? "_TexZeroUV0" : "_TexZeroUV3");
                    meshReplacements[srcMesh] = targetMesh;
                    existingClones.Add(targetMesh);
                    newlyCloned = true;
                }

                WriteRepackedUvChannel(targetMesh, remap, plan.UseUv0Overwrite);

                for (int u = 0; u < users.Count; u++)
                {
                    Renderer rend = users[u].renderer;
                    if (rend == null) continue;
                    Mesh cur = GetRendererMesh(rend);
                    if (cur == srcMesh && cur != targetMesh)
                        SetRendererMesh(rend, targetMesh);
                }

                if (newlyCloned)
                    onAssetReplaced?.Invoke(srcMesh, targetMesh);
            }
        }

        private static void WriteRepackedUvChannel(Mesh targetMesh, MeshUvRemap remap, bool useUv0Overwrite)
        {
            int vCount = targetMesh.vertexCount;
            if (useUv0Overwrite)
            {
                Vector2[] uv0 = targetMesh.uv;
                if (uv0 == null || uv0.Length != vCount) uv0 = new Vector2[vCount];
                for (int i = 0; i < remap.VertexIndices.Length; i++)
                {
                    int vi = remap.VertexIndices[i];
                    if (vi >= 0 && vi < vCount)
                        uv0[vi] = new Vector2(remap.RepackedUv[i].X, remap.RepackedUv[i].Y);
                }
                targetMesh.uv = uv0;
            }
            else
            {
                Vector2[] uv3 = targetMesh.uv4;
                if (uv3 == null || uv3.Length != vCount)
                {
                    uv3 = new Vector2[vCount];
                    Vector2[] uv0 = targetMesh.uv;
                    if (uv0 != null && uv0.Length == vCount)
                        Array.Copy(uv0, uv3, vCount);
                }
                for (int i = 0; i < remap.VertexIndices.Length; i++)
                {
                    int vi = remap.VertexIndices[i];
                    if (vi >= 0 && vi < vCount)
                        uv3[vi] = new Vector2(remap.RepackedUv[i].X, remap.RepackedUv[i].Y);
                }
                targetMesh.uv4 = uv3;
            }
        }

        private static void WriteParameterBank(Material mat, Float4[] packed)
        {
            for (int i = 0; i < 64; i++)
            {
                Float4 v = (packed != null && i < packed.Length) ? packed[i] : Float4.Zero;
                mat.SetVector("_TZ_P" + i, new Vector4(v.X, v.Y, v.Z, v.W));
            }
        }

        public static bool ResolvePaletteBilinear(TexZeroPaletteFilterMode pref, ImageAnalysisMetrics metrics)
        {
            if (pref == TexZeroPaletteFilterMode.Nearest) return false;
            if (pref == TexZeroPaletteFilterMode.Bilinear) return true;
            return PackedPaletteEncoder.RecommendBilinearFilter(metrics);
        }

        private static void DetachMainTexAndDuplicates(Material mat, Texture2D mainTex, bool outlineSharesMain)
        {
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", null);
            if (mat.HasProperty("_BaseMap") && mat.GetTexture("_BaseMap") == mainTex) mat.SetTexture("_BaseMap", null);
            if (mat.HasProperty("_BaseColorMap") && mat.GetTexture("_BaseColorMap") == mainTex) mat.SetTexture("_BaseColorMap", null);
            if (outlineSharesMain && mat.HasProperty("_OutlineTex")) mat.SetTexture("_OutlineTex", null);
        }

        private static void PurgeSavedTextureReference(Material mat, string detachedPropName, Texture2D detachedTex)
        {
            if (mat == null || detachedTex == null) return;
            using (var so = new SerializedObject(mat))
            {
                SerializedProperty texEnvs = so.FindProperty("m_SavedProperties.m_TexEnvs");
                if (texEnvs == null || !texEnvs.isArray) return;
                bool changed = false;
                for (int i = texEnvs.arraySize - 1; i >= 0; i--)
                {
                    SerializedProperty elem = texEnvs.GetArrayElementAtIndex(i);
                    string propName = elem.FindPropertyRelative("first")?.stringValue;
                    SerializedProperty texProp = elem.FindPropertyRelative("second.m_Texture");
                    // Only purge the exact detached slot OR orphaned properties not present on the active shader
                    bool isTargetOrOrphan = string.IsNullOrEmpty(propName)
                                         || string.Equals(propName, detachedPropName, StringComparison.Ordinal)
                                         || !mat.HasProperty(propName);
                    if (isTargetOrOrphan && texProp != null && texProp.objectReferenceValue == detachedTex)
                    {
                        texProp.objectReferenceValue = null;
                        changed = true;
                    }
                }
                if (changed) so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        public static long MeasureAvatarUniqueTextureBytes(GameObject avatarRoot, out int uniqueTextureCount)
        {
            uniqueTextureCount = 0;
            if (avatarRoot == null) return 0L;
            var seen = new HashSet<Texture2D>();
            long total = 0L;
            Renderer[] renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                if (renderers[r] == null) continue;
                Material[] mats = renderers[r].sharedMaterials;
                if (mats == null) continue;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null || mat.shader == null) continue;
                    string[] props = mat.GetTexturePropertyNames();
                    for (int p = 0; p < props.Length; p++)
                    {
                        Texture2D t = mat.GetTexture(props[p]) as Texture2D;
                        if (t != null && seen.Add(t))
                        {
                            total += TexZeroTextureReader.EstimateTextureMemoryBytes(t);
                            uniqueTextureCount++;
                        }
                    }
                }
            }
            return total;
        }

        public static long MeasureMaterialTextureBytes(Material mat)
        {
            if (mat == null || mat.shader == null) return 0L;
            var seen = new HashSet<Texture2D>();
            long total = 0L;
            string[] texProps = mat.GetTexturePropertyNames();
            for (int i = 0; i < texProps.Length; i++)
            {
                Texture2D t = mat.GetTexture(texProps[i]) as Texture2D;
                if (t != null && seen.Add(t))
                {
                    total += TexZeroTextureReader.EstimateTextureMemoryBytes(t);
                }
            }
            return total;
        }

        private static Mesh GetRendererMesh(Renderer r)
        {
            if (r is SkinnedMeshRenderer smr) return smr.sharedMesh;
            if (r is MeshRenderer mr)
            {
                var mf = mr.GetComponent<MeshFilter>();
                return mf != null ? mf.sharedMesh : null;
            }
            return null;
        }

        private static void SetRendererMesh(Renderer r, Mesh mesh)
        {
            if (r is SkinnedMeshRenderer smr) smr.sharedMesh = mesh;
            else if (r is MeshRenderer mr)
            {
                var mf = mr.GetComponent<MeshFilter>();
                if (mf != null) mf.sharedMesh = mesh;
            }
        }

        private static MeshGeometryData FromUnityMesh(Mesh m)
        {
            var g = new MeshGeometryData();
            Vector3[] verts = m.vertices;
            Vector3[] norms = m.normals;
            Vector4[] tans = m.tangents;
            Vector2[] uv0 = m.uv;
            Vector2[] uv1 = m.uv2;
            Vector2[] uv2 = m.uv3;
            Vector2[] uv3 = m.uv4;
            Color[] cols = m.colors;
            BoneWeight[] bws = m.boneWeights;

            int n = verts.Length;
            for (int i = 0; i < n; i++) g.Positions.Add(new Float3(verts[i].x, verts[i].y, verts[i].z));
            if (norms != null && norms.Length == n)
                for (int i = 0; i < n; i++) g.Normals.Add(new Float3(norms[i].x, norms[i].y, norms[i].z));
            if (tans != null && tans.Length == n)
                for (int i = 0; i < n; i++) g.Tangents.Add(new Float4(tans[i].x, tans[i].y, tans[i].z, tans[i].w));
            if (uv0 != null && uv0.Length == n)
                for (int i = 0; i < n; i++) g.Uv0.Add(new Float2(uv0[i].x, uv0[i].y));
            if (uv1 != null && uv1.Length == n)
                for (int i = 0; i < n; i++) g.Uv1.Add(new Float2(uv1[i].x, uv1[i].y));
            if (uv2 != null && uv2.Length == n)
                for (int i = 0; i < n; i++) g.Uv2.Add(new Float2(uv2[i].x, uv2[i].y));
            if (uv3 != null && uv3.Length == n)
                for (int i = 0; i < n; i++) g.Uv3.Add(new Float2(uv3[i].x, uv3[i].y));
            if (cols != null && cols.Length == n)
                for (int i = 0; i < n; i++) g.Colors.Add(new Float4(cols[i].r, cols[i].g, cols[i].b, cols[i].a));
            if (bws != null && bws.Length == n)
                for (int i = 0; i < n; i++)
                    g.BoneWeights.Add(new BoneWeightData(
                        bws[i].boneIndex0, bws[i].boneIndex1, bws[i].boneIndex2, bws[i].boneIndex3,
                        bws[i].weight0, bws[i].weight1, bws[i].weight2, bws[i].weight3));

            for (int s = 0; s < m.blendShapeCount; s++)
            {
                string sName = m.GetBlendShapeName(s);
                int fCount = m.GetBlendShapeFrameCount(s);
                for (int f = 0; f < fCount; f++)
                {
                    var dv = new Vector3[n];
                    var dn = new Vector3[n];
                    var dt = new Vector3[n];
                    m.GetBlendShapeFrameVertices(s, f, dv, dn, dt);
                    var frame = new BlendShapeFrameData
                    {
                        ShapeName = sName,
                        FrameWeight = m.GetBlendShapeFrameWeight(s, f)
                    };
                    for (int i = 0; i < n; i++)
                    {
                        frame.DeltaVertices.Add(new Float3(dv[i].x, dv[i].y, dv[i].z));
                        frame.DeltaNormals.Add(new Float3(dn[i].x, dn[i].y, dn[i].z));
                        frame.DeltaTangents.Add(new Float3(dt[i].x, dt[i].y, dt[i].z));
                    }
                    g.BlendShapes.Add(frame);
                }
            }

            for (int sm = 0; sm < m.subMeshCount; sm++)
                g.SubmeshTriangles.Add(m.GetTriangles(sm));
            return g;
        }

        private static Mesh ToUnityMesh(MeshGeometryData g, Mesh template)
        {
            var m = new Mesh { name = template.name + "_TexZeroVCol" };
            int n = g.Positions.Count;
            if (n > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            var verts = new Vector3[n];
            for (int i = 0; i < n; i++) verts[i] = new Vector3(g.Positions[i].X, g.Positions[i].Y, g.Positions[i].Z);
            m.vertices = verts;

            if (g.Normals.Count == n)
            {
                var norms = new Vector3[n];
                for (int i = 0; i < n; i++) norms[i] = new Vector3(g.Normals[i].X, g.Normals[i].Y, g.Normals[i].Z);
                m.normals = norms;
            }
            if (g.Tangents.Count == n)
            {
                var tans = new Vector4[n];
                for (int i = 0; i < n; i++) tans[i] = new Vector4(g.Tangents[i].X, g.Tangents[i].Y, g.Tangents[i].Z, g.Tangents[i].W);
                m.tangents = tans;
            }
            if (g.Uv0.Count == n) m.uv = ToVec2Array(g.Uv0);
            if (g.Uv1.Count == n) m.uv2 = ToVec2Array(g.Uv1);
            if (g.Uv2.Count == n) m.uv3 = ToVec2Array(g.Uv2);
            if (g.Uv3.Count == n) m.uv4 = ToVec2Array(g.Uv3);

            if (g.Colors.Count == n)
            {
                var cols = new Color[n];
                for (int i = 0; i < n; i++) cols[i] = new Color(g.Colors[i].X, g.Colors[i].Y, g.Colors[i].Z, g.Colors[i].W);
                m.colors = cols;
            }

            if (g.BoneWeights.Count == n)
            {
                var bws = new BoneWeight[n];
                for (int i = 0; i < n; i++)
                {
                    BoneWeightData b = g.BoneWeights[i];
                    bws[i] = new BoneWeight
                    {
                        boneIndex0 = b.Bone0, boneIndex1 = b.Bone1, boneIndex2 = b.Bone2, boneIndex3 = b.Bone3,
                        weight0 = b.Weight0, weight1 = b.Weight1, weight2 = b.Weight2, weight3 = b.Weight3
                    };
                }
                m.boneWeights = bws;
                m.bindposes = template.bindposes;
            }

            m.subMeshCount = g.SubmeshTriangles.Count;
            for (int sm = 0; sm < g.SubmeshTriangles.Count; sm++)
                m.SetTriangles(g.SubmeshTriangles[sm], sm);

            for (int bs = 0; bs < g.BlendShapes.Count; bs++)
            {
                BlendShapeFrameData f = g.BlendShapes[bs];
                if (f.DeltaVertices.Count != n) continue;
                var dv = new Vector3[n];
                var dn = new Vector3[n];
                var dt = new Vector3[n];
                for (int i = 0; i < n; i++)
                {
                    dv[i] = new Vector3(f.DeltaVertices[i].X, f.DeltaVertices[i].Y, f.DeltaVertices[i].Z);
                    dn[i] = new Vector3(f.DeltaNormals[i].X, f.DeltaNormals[i].Y, f.DeltaNormals[i].Z);
                    dt[i] = new Vector3(f.DeltaTangents[i].X, f.DeltaTangents[i].Y, f.DeltaTangents[i].Z);
                }
                m.AddBlendShapeFrame(f.ShapeName, f.FrameWeight, dv, dn, dt);
            }

            m.RecalculateBounds();
            return m;
        }

        private static Vector2[] ToVec2Array(List<Float2> list)
        {
            var arr = new Vector2[list.Count];
            for (int i = 0; i < list.Count; i++) arr[i] = new Vector2(list[i].X, list[i].Y);
            return arr;
        }

        private static Vector4 ToVec4(Float4 v) => new Vector4(v.X, v.Y, v.Z, v.W);
    }
}
