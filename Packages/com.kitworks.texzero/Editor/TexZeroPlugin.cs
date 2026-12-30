using System;
using System.Collections.Generic;
using KitWorks.TexZero.Core;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;

[assembly: ExportsPlugin(typeof(KitWorks.TexZero.Editor.TexZeroPlugin))]

namespace KitWorks.TexZero.Editor
{
    public sealed class TexZeroPlugin : Plugin<TexZeroPlugin>
    {
        public override string QualifiedName => "com.kitworks.texzero";
        public override string DisplayName => "TexZero NDMF";
        public override Color? ThemeColor => new Color(0.18f, 0.62f, 0.86f, 1f);

        public const string ModularAvatarPluginName = "nadena.dev.modular-avatar";
        public const string AvatarOptimizerPluginName = "com.anatawa12.avatar-optimizer";

        /// <summary>
        /// Diagnostics / EditMode test hook to simulate Android/iOS mobile build targets deterministically
        /// without switching the Unity Editor's global EditorUserBuildSettings.activeBuildTarget.
        /// Always reset to null in a finally block!
        /// </summary>
        public static BuildTarget? DiagnosticBuildTargetOverride = null;

        public static TexZeroBuildReport LastBuildReport { get; private set; }

        public static BuildTarget ResolveEffectiveBuildTarget()
        {
            return DiagnosticBuildTargetOverride ?? EditorUserBuildSettings.activeBuildTarget;
        }

        public static TexZeroTargetPlatformKind ClassifyBuildTarget(BuildTarget target)
        {
            if (target == BuildTarget.Android) return TexZeroTargetPlatformKind.MobileAndroidQuest;
            if (target == BuildTarget.iOS) return TexZeroTargetPlatformKind.MobileIos;
            return TexZeroTargetPlatformKind.DesktopPC;
        }

        protected override void Configure()
        {
            InPhase(BuildPhase.Optimizing)
                .AfterPlugin(ModularAvatarPluginName)
                .BeforePlugin(AvatarOptimizerPluginName)
                .Run("TexZero Texture-to-Shader Optimization", Execute)
                .PreviewingWith(new TexZeroPreviewFilter());
        }

        /// <summary>
        /// Checks via safe reflection whether a Renderer has an AAO (Avatar Optimizer) component
        /// that reads original UV0 coordinates in BuildPhase.Optimizing after TexZero runs
        /// (RemoveMeshByMask / RemoveMeshByUVTile). When true, TexZero preserves UV0 untouched and
        /// places repacked UVs into UV3 so AAO deletes the exact intended polygons.
        /// </summary>
        public static bool HasAaoUvDependentComponent(Renderer renderer)
        {
            if (renderer == null) return false;
            Component[] comps = renderer.GetComponents<Component>();
            for (int i = 0; i < comps.Length; i++)
            {
                Component c = comps[i];
                if (c == null) continue;
                string fullName = c.GetType().FullName ?? string.Empty;
                if (fullName == "Anatawa12.AvatarOptimizer.RemoveMeshByMask" ||
                    fullName == "Anatawa12.AvatarOptimizer.RemoveMeshByUVTile")
                {
                    return true;
                }
            }
            return false;
        }

        private static void Execute(BuildContext context)
        {
            GameObject avatarRoot = context.AvatarRootObject;
            if (avatarRoot == null) return;

            TexZeroAvatarOptimizer optimizer = avatarRoot.GetComponentInChildren<TexZeroAvatarOptimizer>(true);
            if (optimizer == null || !optimizer.enabled)
            {
                LastBuildReport = null;
                return;
            }

            TexZeroShaderVariantStripper.Enabled = optimizer.StripUnusedShaderVariantsOnBuild;
            TexZeroShaderVariantStripper.StripLowPriorityAddVariants = optimizer.StripLowPriorityAddVariants;

            var report = new TexZeroBuildReport();
            TexZeroResolvedBackend resolvedBackend = TexZeroMaterialConverter.ResolveEncodingBackend(optimizer, logWarning: true);
            report.EncodingBackendName = resolvedBackend.DisplayName;
            report.UsedGpuCompute = resolvedBackend.UseGpu;
            report.TotalEncodeBreakdown.BackendName = resolvedBackend.DisplayName;
            report.TotalEncodeBreakdown.UsedGpuCompute = resolvedBackend.UseGpu;
            report.UniqueAvatarOriginalBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(avatarRoot, out int origTexCount);
            BuildTarget effectiveTarget = ResolveEffectiveBuildTarget();
            report.EffectiveBuildTargetName = effectiveTarget.ToString();
            TexZeroTargetPlatformKind platformKind = ClassifyBuildTarget(effectiveTarget);
            TexZeroMobileExecutionAction mobileAction = TexZeroGuardPolicy.ResolveMobileExecutionAction(
                platformKind, optimizer.MobileBuildPolicy);

            if (mobileAction == TexZeroMobileExecutionAction.SkipConversion)
            {
                report.SkippedForMobileBuild = true;
                report.UniqueAvatarFinalBytes = report.UniqueAvatarOriginalBytes;
                LastBuildReport = report;
                Debug.Log(
                    $"[TexZero] Mobile build target ({effectiveTarget}) detected with MobileBuildPolicy=SkipOnMobile. " +
                    $"Skipping PC-only SM 5.0 ZeroTex shader conversion; all materials and mobile shaders remain 100% intact " +
                    $"({origTexCount} unique tex, {VramEstimator.BytesToMegabytes(report.UniqueAvatarOriginalBytes):F2} MB).");
                return;
            }

            if (mobileAction == TexZeroMobileExecutionAction.DownscaleTexturesOnly)
            {
                ExecuteMobileDownscaleOnly(context, avatarRoot, optimizer, report, effectiveTarget);
                return;
            }

            TexZeroTextureReader.BeginReadSession();
            try
            {
                // Scan FX / Gesture / Action / Additive / Base / Special / ModularAvatar animators for safety guards
                TexZeroAvatarGuardScanResult guardScan = TexZeroAnimationGuard.ScanAvatar(avatarRoot);
                report.ScannedAnimatorControllers = guardScan.ScannedControllers;
                report.ScannedAnimationClips = guardScan.ScannedClips;

                // Use the exact same collection order as PreBakeAllEligibleMaterials (including inactive GameObjects)
                TexZeroMaterialConverter.CollectAvatarMaterials(
                    avatarRoot,
                    out Dictionary<Material, List<(Renderer renderer, int submeshIndex)>> materialUsers,
                    out List<Material> orderedMaterials,
                    out _,
                    out List<TexZeroSkippedMaterialEntry> skippedEntries);

                for (int s = 0; s < skippedEntries.Count; s++)
                {
                    TexZeroSkippedMaterialEntry se = skippedEntries[s];
                    report.SkippedMaterials.Add(se);
                    report.SkippedNonLilToonMaterials.Add($"{se.MaterialName} ({se.ShaderName}) [{se.SkipCode}]");
                }
                if (report.SkippedMaterials.Count > 0)
                {
                    Debug.Log($"[TexZero] Safely skipped {report.SkippedMaterials.Count} protected/non-eligible material(s): {string.Join(", ", report.SkippedNonLilToonMaterials)}");
                }

                var materialClones = new Dictionary<Material, Material>();
                var meshReplacements = new Dictionary<Mesh, Mesh>();
                var rendererMeshClones = new Dictionary<Renderer, (Mesh originalMesh, Mesh clonedMesh)>();
                var downscaledTexCache = new Dictionary<(Texture2D tex, int dim, bool isNormal, bool isSrgb), Texture2D>();
                Material resolvedFocalFaceMat = TexZeroMaterialConverter.ResolveAvatarFocalFaceMaterial(
                    optimizer, orderedMaterials, materialUsers);

                // Pass 1: Pre-compute ALL bake plans BEFORE mutating any mesh so shared/multi-submesh meshes
                // produce 100% identical CompositeBakeHashes to PreBakeAllEligibleMaterials!
                var plans = new TexZeroMaterialBakePlan[orderedMaterials.Count];
                for (int i = 0; i < orderedMaterials.Count; i++)
                {
                    Material srcMat = orderedMaterials[i];
                    TexZeroMaterialRule rule = optimizer.FindRuleForMaterial(srcMat);
                    TexZeroMaterialGuardInfo guard = guardScan.GetGuardForMaterial(srcMat);
                    plans[i] = TexZeroMaterialConverter.BuildBakePlan(
                        srcMat, optimizer, rule, materialUsers[srcMat], guard, resolvedFocalFaceMat, srcMat);
                }

                Action<UnityEngine.Object, UnityEngine.Object> onReplaced = (oldObj, newObj) =>
                {
                    if (newObj != null)
                    {
                        if (oldObj != null)
                            ObjectRegistry.RegisterReplacedObject(oldObj, newObj);
                        if (context.AssetSaver != null)
                        {
                            context.AssetSaver.SaveAsset(newObj);
                        }
                    }
                };

                // Pass 2: Convert materials and apply per-renderer isolated mesh clones
                for (int i = 0; i < orderedMaterials.Count; i++)
                {
                    Material srcMat = orderedMaterials[i];
                    TexZeroMaterialRule rule = optimizer.FindRuleForMaterial(srcMat);
                    TexZeroMaterialGuardInfo guard = guardScan.GetGuardForMaterial(srcMat);

                    // Clone material non-destructively (flattening Unity 2022+ Material Variants so shader swap succeeds!)
                    Material clonedMat = TexZeroShaderResolver.CloneMaterialForConversion(srcMat, srcMat.name + "_TexZero");

                    TexZeroMaterialReportEntry entry = TexZeroMaterialConverter.ConvertClonedMaterial(
                        clonedMat,
                        optimizer,
                        rule,
                        materialUsers[srcMat],
                        meshReplacements,
                        onReplaced,
                        guard,
                        isPreviewMode: false,
                        resolvedFocalFaceMat: resolvedFocalFaceMat,
                        sourceMaterialIdentity: srcMat,
                        precomputedPlan: plans[i],
                        rendererMeshClones: rendererMeshClones,
                        downscaledTexCache: downscaledTexCache);

                    report.Entries.Add(entry);
                    report.TotalOriginalBytes += entry.OriginalTextureBytes;
                    report.TotalFinalBytes += entry.FinalTextureBytes;
                    report.TotalAddedTriangles += entry.AddedTriangles;
                    if (entry.EncodeBreakdown != null)
                        report.TotalEncodeBreakdown.AddFrom(entry.EncodeBreakdown);
                    if (entry.GuardTriggered) report.GuardedMaterials++;
                    if (entry.UsedFallback) report.FallbackMaterials++;
                    if (plans[i].UnsupportedFeatureBlocked && plans[i].FeatureCompatibility != null)
                    {
                        report.SkippedMaterials.Add(new TexZeroSkippedMaterialEntry
                        {
                            Material = srcMat,
                            MaterialName = srcMat.name,
                            ShaderName = srcMat.shader != null ? srcMat.shader.name : "<null>",
                            Category = TexZeroSkipCategory.UnsupportedLilToonFeature,
                            SkipCode = plans[i].FeatureCompatibility.SkipCode,
                            Reason = plans[i].FeatureCompatibility.Reason
                        });
                    }

                    bool changed = entry.AppliedMode != TexZeroMode.KeepTexture
                                || entry.FoldedSecondarySlots > 0
                                || entry.BakedSecondarySlots > 0
                                || entry.ReducedOrStrippedSecondarySlots > 0;
                    if (changed)
                    {
                        report.ConvertedMaterials++;
                        materialClones[srcMat] = clonedMat;
                        onReplaced(srcMat, clonedMat);
                    }
                    else
                    {
                        UnityEngine.Object.DestroyImmediate(clonedMat);
                    }
                }

                // Rebind converted cloned materials ONLY onto eligible SkinnedMeshRenderer / MeshRenderer components
                // (never mutating ParticleSystemRenderer / TrailRenderer / LineRenderer / SpriteRenderer even if they share a material!)
                Renderer[] renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
                if (materialClones.Count > 0)
                {
                    for (int rIdx = 0; rIdx < renderers.Length; rIdx++)
                    {
                        Renderer r = renderers[rIdx];
                        if (r == null || !TexZeroShaderResolver.IsEligibleMeshRenderer(r)) continue;
                        Material[] mats = r.sharedMaterials;
                        if (mats == null) continue;
                        bool modified = false;
                        for (int sm = 0; sm < mats.Length; sm++)
                        {
                            if (mats[sm] != null && materialClones.TryGetValue(mats[sm], out Material replacement))
                            {
                                mats[sm] = replacement;
                                modified = true;
                            }
                        }
                        if (modified) r.sharedMaterials = mats;
                    }
                }

                report.UniqueAvatarFinalBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(avatarRoot, out int finalTexCount);
                LastBuildReport = report;
                Debug.Log(
                    $"[TexZero] Processed {orderedMaterials.Count} lilToon material(s) ({report.ConvertedMaterials} converted, {report.GuardedMaterials} guarded, {report.FallbackMaterials} fallback, {report.SkippedNonLilToonMaterials.Count} non-lilToon skipped across {report.ScannedAnimationClips} clips). " +
                    $"Backend: {report.EncodingBackendName} ({report.TotalEncodeBreakdown.TotalEncodeMs:F0} ms: {report.TotalEncodeBreakdown.BuildCompactSummary()}). " +
                    $"Avatar Unique Texture Memory: {VramEstimator.BytesToMegabytes(report.UniqueAvatarOriginalBytes):F2} MB -> {VramEstimator.BytesToMegabytes(report.UniqueAvatarFinalBytes):F2} MB " +
                    $"({finalTexCount} unique tex, Saved {VramEstimator.BytesToMegabytes(report.UniqueAvatarSavedBytes):F2} MB, +{report.TotalAddedTriangles} tris).");
            }
            finally
            {
                TexZeroTextureReader.EndReadSession();
            }
        }

        /// <summary>
        /// Phase 13 Quest / Android &amp; iOS safe mode: keeps 100% of original mobile shaders (VRChat/Mobile/*, etc.)
        /// completely untouched while non-destructively downscaling Texture2D assets to reduce Quest VRAM.
        /// </summary>
        private static void ExecuteMobileDownscaleOnly(
            BuildContext context,
            GameObject avatarRoot,
            TexZeroAvatarOptimizer optimizer,
            TexZeroBuildReport report,
            BuildTarget effectiveTarget)
        {
            report.MobileDownscaledOnly = true;
            int maxDim = Math.Max(64, (int)optimizer.MobileDownscaleMaxSize);

            TexZeroTextureReader.BeginReadSession();
            try
            {
                TexZeroAvatarGuardScanResult guardScan = TexZeroAnimationGuard.ScanAvatar(avatarRoot);
                report.ScannedAnimatorControllers = guardScan.ScannedControllers;
                report.ScannedAnimationClips = guardScan.ScannedClips;

                Renderer[] renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
                var uniqueMaterials = new List<Material>();
                var seenMats = new HashSet<Material>();
                for (int r = 0; r < renderers.Length; r++)
                {
                    if (renderers[r] == null || !TexZeroShaderResolver.IsEligibleMeshRenderer(renderers[r])) continue;
                    Material[] mats = renderers[r].sharedMaterials;
                    if (mats == null) continue;
                    for (int sm = 0; sm < mats.Length; sm++)
                    {
                        Material m = mats[sm];
                        if (m != null && seenMats.Add(m))
                            uniqueMaterials.Add(m);
                    }
                }

                var materialClones = new Dictionary<Material, Material>();
                var downscaledTexMap = new Dictionary<Texture2D, Texture2D>();

                Action<UnityEngine.Object, UnityEngine.Object> onReplaced = (oldObj, newObj) =>
                {
                    if (oldObj != null && newObj != null)
                    {
                        ObjectRegistry.RegisterReplacedObject(oldObj, newObj);
                        if (context.AssetSaver != null)
                            context.AssetSaver.SaveAsset(newObj);
                    }
                };

                for (int i = 0; i < uniqueMaterials.Count; i++)
                {
                    Material srcMat = uniqueMaterials[i];
                    if (srcMat == null || srcMat.shader == null) continue;

                    TexZeroMaterialGuardInfo guard = guardScan.GetGuardForMaterial(srcMat);
                    bool respectGuard = optimizer.RespectAnimatorGuards;
                    var entry = new TexZeroMaterialReportEntry
                    {
                        MaterialName = srcMat.name,
                        OriginalShaderName = srcMat.shader.name,
                        ResultShaderName = srcMat.shader.name,
                        RequestedMode = TexZeroMode.KeepTexture,
                        AppliedMode = TexZeroMode.KeepTexture,
                        OriginalTextureBytes = TexZeroMaterialConverter.MeasureMaterialTextureBytes(srcMat)
                    };

                    if (respectGuard && guard != null && guard.HasMaterialSwap)
                    {
                        entry.GuardTriggered = true;
                        entry.GuardSummary = guard.BuildSummaryLabel();
                        entry.FinalTextureBytes = entry.OriginalTextureBytes;
                        entry.Note = "Mobile DownscaleOnly skipped material swap";
                        report.Entries.Add(entry);
                        report.GuardedMaterials++;
                        report.TotalOriginalBytes += entry.OriginalTextureBytes;
                        report.TotalFinalBytes += entry.FinalTextureBytes;
                        continue;
                    }

                    string[] texProps = srcMat.GetTexturePropertyNames();
                    bool needsClone = false;
                    for (int p = 0; p < texProps.Length; p++)
                    {
                        Texture2D t = srcMat.GetTexture(texProps[p]) as Texture2D;
                        if (t != null && (t.width > maxDim || t.height > maxDim))
                        {
                            if (respectGuard && guard != null && guard.IsTextureSwapped(texProps[p])) continue;
                            needsClone = true;
                            break;
                        }
                    }

                    if (needsClone)
                    {
                        var cloned = new Material(srcMat);
                        cloned.name = srcMat.name + "_TexZeroMobile";
                        int downCountForMat = 0;
                        for (int p = 0; p < texProps.Length; p++)
                        {
                            string prop = texProps[p];
                            Texture2D origTex = cloned.GetTexture(prop) as Texture2D;
                            if (origTex == null || (origTex.width <= maxDim && origTex.height <= maxDim)) continue;
                            if (respectGuard && guard != null && guard.IsTextureSwapped(prop)) continue;

                            if (!downscaledTexMap.TryGetValue(origTex, out Texture2D downTex))
                            {
                                bool isNormal = prop.IndexOf("Bump", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                prop.IndexOf("Normal", StringComparison.OrdinalIgnoreCase) >= 0;
                                bool isLinear = isNormal || prop.IndexOf("Mask", StringComparison.OrdinalIgnoreCase) >= 0;
                                downTex = TexZeroTextureReader.CreateDownscaledTexture2DForMobile(
                                    origTex, maxDim, isNormalMap: isNormal, isSrgb: !isLinear);
                                if (downTex != null && downTex != origTex)
                                {
                                    onReplaced(origTex, downTex);
                                    report.MobileDownscaledTextureCount++;
                                }
                                downscaledTexMap[origTex] = downTex;
                            }

                            if (downTex != null && downTex != origTex)
                            {
                                cloned.SetTexture(prop, downTex);
                                downCountForMat++;
                            }
                        }

                        if (downCountForMat > 0)
                        {
                            materialClones[srcMat] = cloned;
                            onReplaced(srcMat, cloned);
                            report.ConvertedMaterials++;
                            entry.FinalTextureBytes = TexZeroMaterialConverter.MeasureMaterialTextureBytes(cloned);
                            entry.Note = $"Mobile DownscaleOnly ({effectiveTarget}, <= {maxDim}px, shader preserved: {cloned.shader.name})";
                        }
                        else
                        {
                            UnityEngine.Object.DestroyImmediate(cloned);
                            entry.FinalTextureBytes = entry.OriginalTextureBytes;
                            entry.Note = "Mobile DownscaleOnly: textures already <= maxDim";
                        }
                    }
                    else
                    {
                        entry.FinalTextureBytes = entry.OriginalTextureBytes;
                        entry.Note = "Mobile DownscaleOnly: textures already <= maxDim";
                    }

                    report.Entries.Add(entry);
                    report.TotalOriginalBytes += entry.OriginalTextureBytes;
                    report.TotalFinalBytes += entry.FinalTextureBytes;
                }

                if (materialClones.Count > 0)
                {
                    for (int rIdx = 0; rIdx < renderers.Length; rIdx++)
                    {
                        Renderer r = renderers[rIdx];
                        if (r == null || !TexZeroShaderResolver.IsEligibleMeshRenderer(r)) continue;
                        Material[] mats = r.sharedMaterials;
                        if (mats == null) continue;
                        bool modified = false;
                        for (int sm = 0; sm < mats.Length; sm++)
                        {
                            if (mats[sm] != null && materialClones.TryGetValue(mats[sm], out Material replacement))
                            {
                                mats[sm] = replacement;
                                modified = true;
                            }
                        }
                        if (modified) r.sharedMaterials = mats;
                    }
                }

                report.UniqueAvatarFinalBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(avatarRoot, out int finalTexCount);
                LastBuildReport = report;
                Debug.Log(
                    $"[TexZero] Mobile DownscaleOnly ({effectiveTarget}, max={maxDim}px): preserved 100% of original shaders, " +
                    $"downscaled {report.MobileDownscaledTextureCount} unique texture(s) across {report.ConvertedMaterials} material(s). " +
                    $"Avatar Unique Texture Memory: {VramEstimator.BytesToMegabytes(report.UniqueAvatarOriginalBytes):F2} MB -> {VramEstimator.BytesToMegabytes(report.UniqueAvatarFinalBytes):F2} MB " +
                    $"({finalTexCount} unique tex, Saved {VramEstimator.BytesToMegabytes(report.UniqueAvatarSavedBytes):F2} MB).");
            }
            finally
            {
                TexZeroTextureReader.EndReadSession();
            }
        }
    }
}
