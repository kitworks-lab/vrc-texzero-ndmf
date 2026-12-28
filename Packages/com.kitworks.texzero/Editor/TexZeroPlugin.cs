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

        public static TexZeroBuildReport LastBuildReport { get; private set; }

        protected override void Configure()
        {
            InPhase(BuildPhase.Optimizing)
                .BeforePlugin("com.anatawa12.avatar-optimizer")
                .Run("TexZero Texture-to-Shader Optimization", Execute)
                .PreviewingWith(new TexZeroPreviewFilter());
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

            // Scan FX / Gesture / Action / Additive / Base / Special / ModularAvatar animators for safety guards
            TexZeroAvatarGuardScanResult guardScan = TexZeroAnimationGuard.ScanAvatar(avatarRoot);
            report.ScannedAnimatorControllers = guardScan.ScannedControllers;
            report.ScannedAnimationClips = guardScan.ScannedClips;

            Renderer[] renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);

            // Map each unique lilToon-compatible Material to all (Renderer, submeshIndex) slots referencing it
            var materialUsers = new Dictionary<Material, List<(Renderer renderer, int submeshIndex)>>();
            var orderedMaterials = new List<Material>();

            for (int rIdx = 0; rIdx < renderers.Length; rIdx++)
            {
                Renderer r = renderers[rIdx];
                if (r == null) continue;
                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;
                for (int sm = 0; sm < mats.Length; sm++)
                {
                    Material m = mats[sm];
                    if (m == null || !TexZeroShaderResolver.IsLilToonCompatible(m.shader)) continue;
                    if (!materialUsers.TryGetValue(m, out var list))
                    {
                        list = new List<(Renderer, int)>();
                        materialUsers[m] = list;
                        orderedMaterials.Add(m);
                    }
                    list.Add((r, sm));
                }
            }

            var materialClones = new Dictionary<Material, Material>();
            var meshReplacements = new Dictionary<Mesh, Mesh>();
            Material resolvedFocalFaceMat = TexZeroMaterialConverter.ResolveAvatarFocalFaceMaterial(
                optimizer, orderedMaterials, materialUsers);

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
                    sourceMaterialIdentity: srcMat);

                report.Entries.Add(entry);
                report.TotalOriginalBytes += entry.OriginalTextureBytes;
                report.TotalFinalBytes += entry.FinalTextureBytes;
                report.TotalAddedTriangles += entry.AddedTriangles;
                if (entry.GuardTriggered) report.GuardedMaterials++;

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

            // Rebind converted cloned materials onto renderers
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
                $"[TexZero] Processed {orderedMaterials.Count} lilToon material(s) ({report.ConvertedMaterials} converted, {report.GuardedMaterials} guarded across {report.ScannedAnimationClips} clips). " +
                $"Avatar Unique Texture Memory: {VramEstimator.BytesToMegabytes(report.UniqueAvatarOriginalBytes):F2} MB -> {VramEstimator.BytesToMegabytes(report.UniqueAvatarFinalBytes):F2} MB " +
                $"({finalTexCount} unique tex, Saved {VramEstimator.BytesToMegabytes(report.UniqueAvatarSavedBytes):F2} MB, +{report.TotalAddedTriangles} tris).");
        }
    }
}
