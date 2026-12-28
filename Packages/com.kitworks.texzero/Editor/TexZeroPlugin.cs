using System;
using System.Collections.Generic;
using KitWorks.TexZero.Core;
using nadena.dev.ndmf;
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

        public static TexZeroBuildReport LastBuildReport { get; private set; }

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
            report.UniqueAvatarOriginalBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(avatarRoot, out _);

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
                    out List<Material> skippedNonLilToonMaterials);

                for (int s = 0; s < skippedNonLilToonMaterials.Count; s++)
                {
                    Material skipped = skippedNonLilToonMaterials[s];
                    string shName = skipped != null && skipped.shader != null ? skipped.shader.name : "<null>";
                    report.SkippedNonLilToonMaterials.Add($"{skipped?.name} ({shName})");
                }
                if (report.SkippedNonLilToonMaterials.Count > 0)
                {
                    Debug.Log($"[TexZero] Safely skipped {report.SkippedNonLilToonMaterials.Count} non-lilToon material(s): {string.Join(", ", report.SkippedNonLilToonMaterials)}");
                }

                var materialClones = new Dictionary<Material, Material>();
                var meshReplacements = new Dictionary<Mesh, Mesh>();
                var rendererMeshClones = new Dictionary<Renderer, (Mesh originalMesh, Mesh clonedMesh)>();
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
                    if (oldObj != null && newObj != null)
                    {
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

                    // Clone material non-destructively so source assets are NEVER modified
                    var clonedMat = new Material(srcMat);
                    clonedMat.name = srcMat.name + "_TexZero";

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
                        rendererMeshClones: rendererMeshClones);

                    report.Entries.Add(entry);
                    report.TotalOriginalBytes += entry.OriginalTextureBytes;
                    report.TotalFinalBytes += entry.FinalTextureBytes;
                    report.TotalAddedTriangles += entry.AddedTriangles;
                    if (entry.GuardTriggered) report.GuardedMaterials++;
                    if (entry.UsedFallback) report.FallbackMaterials++;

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

                // Rebind converted cloned materials onto renderers (including inactive GameObjects)
                Renderer[] renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
                if (materialClones.Count > 0)
                {
                    for (int rIdx = 0; rIdx < renderers.Length; rIdx++)
                    {
                        Renderer r = renderers[rIdx];
                        if (r == null) continue;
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
                    $"Avatar Unique Texture Memory: {VramEstimator.BytesToMegabytes(report.UniqueAvatarOriginalBytes):F2} MB -> {VramEstimator.BytesToMegabytes(report.UniqueAvatarFinalBytes):F2} MB " +
                    $"({finalTexCount} unique tex, Saved {VramEstimator.BytesToMegabytes(report.UniqueAvatarSavedBytes):F2} MB, +{report.TotalAddedTriangles} tris).");
            }
            finally
            {
                TexZeroTextureReader.EndReadSession();
            }
        }
    }
}
