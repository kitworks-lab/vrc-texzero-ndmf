using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text;
using System.Threading.Tasks;
using KitWorks.TexZero.Core;
using nadena.dev.ndmf.preview;
using UnityEngine;

namespace KitWorks.TexZero.Editor
{
    /// <summary>
    /// NDMF 1.14.8 IRenderFilter providing live Scene View &amp; Game View preview of TexZero optimizations
    /// without mutating source assets, without generating .shader files during preview, and with full
    /// temporary Material / Mesh disposal on teardown.
    /// </summary>
    public sealed class TexZeroPreviewFilter : IRenderFilter
    {
        public static readonly TogglablePreviewNode PreviewToggleNode = TogglablePreviewNode.Create(
            () => "TexZero Optimizer",
            qualifiedName: "com.kitworks.texzero/preview",
            initialState: true);

        public IEnumerable<TogglablePreviewNode> GetPreviewControlNodes()
        {
            yield return PreviewToggleNode;
        }

        public bool IsEnabled(ComputeContext context)
        {
            return context.Observe(PreviewToggleNode.IsEnabled);
        }

        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var groups = ImmutableList.CreateBuilder<RenderGroup>();
            ImmutableList<TexZeroAvatarOptimizer> optimizers = context.GetComponentsByType<TexZeroAvatarOptimizer>();

            for (int i = 0; i < optimizers.Count; i++)
            {
                TexZeroAvatarOptimizer opt = optimizers[i];
                if (opt == null || !context.ActiveAndEnabled(opt)) continue;

                GameObject avatarRoot = context.GetAvatarRoot(opt.gameObject) ?? opt.gameObject;
                if (avatarRoot == null || !context.ActiveInHierarchy(avatarRoot)) continue;

                // Observe optimizer config signature so Inspector changes trigger live preview updates
                context.Observe(opt, BuildOptimizerConfigSignature);

                Renderer[] renderers = context.GetComponentsInChildren<Renderer>(avatarRoot, true);
                var targets = new List<Renderer>();
                for (int r = 0; r < renderers.Length; r++)
                {
                    Renderer rend = renderers[r];
                    if (rend == null || !TexZeroShaderResolver.IsEligibleMeshRenderer(rend)) continue;
                    Material[] mats = context.Observe(rend, x => x != null ? x.sharedMaterials : Array.Empty<Material>(), MaterialsSequenceEqual);
                    if (HasAnyLilToonMaterial(mats))
                    {
                        targets.Add(rend);
                    }
                }

                if (targets.Count > 0)
                {
                    groups.Add(RenderGroup.For(targets).WithData(opt, ReferenceEquals));
                }
            }

            return groups.ToImmutable();
        }

        public Task<IRenderFilterNode> Instantiate(
            RenderGroup group,
            IEnumerable<(Renderer, Renderer)> proxyPairs,
            ComputeContext context)
        {
            TexZeroAvatarOptimizer opt = group.GetData<TexZeroAvatarOptimizer>();
            if (opt == null) return Task.FromResult<IRenderFilterNode>(new TexZeroPreviewNode());

            // Respect Quest/Android/iOS SkipOnMobile in Live Preview too so preview matches mobile build behavior!
            TexZeroTargetPlatformKind platformKind = TexZeroPlugin.ClassifyBuildTarget(TexZeroPlugin.ResolveEffectiveBuildTarget());
            if (TexZeroGuardPolicy.ResolveMobileExecutionAction(platformKind, opt.MobileBuildPolicy) == TexZeroMobileExecutionAction.SkipConversion)
            {
                return Task.FromResult<IRenderFilterNode>(new TexZeroPreviewNode());
            }

            context.Observe(opt, BuildOptimizerConfigSignature);
            if (opt.BakedShaderCache != null)
            {
                context.Observe(opt.BakedShaderCache, BuildCacheSignature);
            }

            GameObject avatarRoot = context.GetAvatarRoot(opt.gameObject) ?? opt.gameObject;
            TexZeroAvatarGuardScanResult guardScan = TexZeroAnimationGuard.ScanAvatar(avatarRoot);

            var pairList = new List<(Renderer original, Renderer proxy)>();
            foreach (var pair in proxyPairs)
            {
                if (pair.Item1 != null && pair.Item2 != null)
                    pairList.Add(pair);
            }

            // Group unique lilToon materials across the proxy renderers
            var materialUsers = new Dictionary<Material, List<(Renderer renderer, int submeshIndex)>>();
            var orderedMaterials = new List<Material>();
            for (int i = 0; i < pairList.Count; i++)
            {
                Renderer proxy = pairList[i].proxy;
                if (!TexZeroShaderResolver.IsEligibleMeshRenderer(proxy)) continue;
                Material[] mats = proxy.sharedMaterials;
                if (mats == null) continue;
                for (int sm = 0; sm < mats.Length; sm++)
                {
                    Material m = mats[sm];
                    if (m == null || !TexZeroShaderResolver.IsLilToonCompatible(m)) continue;
                    if (!materialUsers.TryGetValue(m, out var list))
                    {
                        list = new List<(Renderer, int)>();
                        materialUsers[m] = list;
                        orderedMaterials.Add(m);
                    }
                    list.Add((proxy, sm));
                }
            }

            var node = new TexZeroPreviewNode();
            var materialClones = new Dictionary<Material, Material>();
            var meshReplacements = new Dictionary<Mesh, Mesh>();
            var rendererMeshClones = new Dictionary<Renderer, (Mesh originalMesh, Mesh clonedMesh)>();
            var downscaledTexCache = new Dictionary<(Texture2D tex, int dim, bool isNormal, bool isSrgb), Texture2D>();

            TexZeroTextureReader.BeginReadSession();
            try
            {
                Material resolvedFocalFaceMat = TexZeroMaterialConverter.ResolveAvatarFocalFaceMaterial(
                    opt, orderedMaterials, materialUsers);

                var plans = new TexZeroMaterialBakePlan[orderedMaterials.Count];
                for (int i = 0; i < orderedMaterials.Count; i++)
                {
                    Material srcMat = orderedMaterials[i];
                    TexZeroMaterialRule rule = opt.FindRuleForMaterial(srcMat);
                    TexZeroMaterialGuardInfo guard = guardScan.GetGuardForMaterial(srcMat);
                    plans[i] = TexZeroMaterialConverter.BuildBakePlan(
                        srcMat, opt, rule, materialUsers[srcMat], guard, resolvedFocalFaceMat, srcMat);
                }

                for (int i = 0; i < orderedMaterials.Count; i++)
                {
                    Material srcMat = orderedMaterials[i];
                    TexZeroMaterialRule rule = opt.FindRuleForMaterial(srcMat);
                    TexZeroMaterialGuardInfo guard = guardScan.GetGuardForMaterial(srcMat);

                    Material clonedMat = TexZeroShaderResolver.CloneMaterialForConversion(srcMat, srcMat.name + "_TexZeroPreview");
                    clonedMat.hideFlags = HideFlags.HideAndDontSave;

                    TexZeroMaterialReportEntry entry = TexZeroMaterialConverter.ConvertClonedMaterial(
                        clonedMat,
                        opt,
                        rule,
                        materialUsers[srcMat],
                        meshReplacements,
                        (oldObj, newObj) =>
                        {
                            if (newObj is Mesh m)
                            {
                                m.hideFlags = HideFlags.HideAndDontSave;
                                node.TrackDisposable(m);
                            }
                            else if (newObj is Texture2D t)
                            {
                                t.hideFlags = HideFlags.HideAndDontSave;
                                node.TrackDisposable(t);
                            }
                        },
                        guard,
                        isPreviewMode: true,
                        resolvedFocalFaceMat: resolvedFocalFaceMat,
                        sourceMaterialIdentity: srcMat,
                        precomputedPlan: plans[i],
                        rendererMeshClones: rendererMeshClones,
                        downscaledTexCache: downscaledTexCache);

                    bool changed = entry.AppliedMode != TexZeroMode.KeepTexture
                                || entry.FoldedSecondarySlots > 0
                                || entry.BakedSecondarySlots > 0
                                || entry.ReducedOrStrippedSecondarySlots > 0;
                    if (changed)
                    {
                        node.TrackDisposable(clonedMat);
                        materialClones[srcMat] = clonedMat;
                    }
                    else
                    {
                        UnityEngine.Object.DestroyImmediate(clonedMat);
                    }
                }
            }
            finally
            {
                TexZeroTextureReader.EndReadSession();
            }

            if (materialClones.Count > 0)
            {
                for (int i = 0; i < pairList.Count; i++)
                {
                    Renderer proxy = pairList[i].proxy;
                    if (!TexZeroShaderResolver.IsEligibleMeshRenderer(proxy)) continue;
                    Material[] mats = proxy.sharedMaterials;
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
                    if (modified) proxy.sharedMaterials = mats;
                }
            }

            return Task.FromResult<IRenderFilterNode>(node);
        }

        private static bool HasAnyLilToonMaterial(Material[] mats)
        {
            if (mats == null) return false;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] != null && TexZeroShaderResolver.IsLilToonCompatible(mats[i]))
                    return true;
            }
            return false;
        }

        private static bool MaterialsSequenceEqual(Material[] a, Material[] b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        private static string BuildCacheSignature(TexZeroBakedShaderCache cache)
        {
            if (cache == null || cache.Entries == null) return string.Empty;
            var sb = new StringBuilder(128);
            sb.Append(cache.Entries.Count);
            for (int i = 0; i < cache.Entries.Count; i++)
            {
                TexZeroBakedShaderEntry e = cache.Entries[i];
                if (e == null) continue;
                sb.Append('|').Append(e.ContentHash).Append(':').Append((int)e.Variant)
                  .Append(':').Append(e.BakedShader != null ? e.BakedShader.GetInstanceID() : 0);
            }
            return sb.ToString();
        }

        private static string BuildOptimizerConfigSignature(TexZeroAvatarOptimizer opt)
        {
            if (opt == null) return string.Empty;
            var sb = new StringBuilder(256);
            sb.Append((int)opt.OptimizationProfile).Append('|')
              .Append((int)opt.QualityPreset).Append('|')
              .Append((int)opt.DefaultMainTexMode).Append('|')
              .Append((int)opt.DefaultBlockFilter).Append('|')
              .Append((int)opt.DefaultPaletteFilter).Append('|')
              .Append((int)opt.DefaultDctPreset).Append('|')
              .Append(opt.EnableImportanceUvRepack).Append('|')
              .Append((int)opt.UvRepackChannelMode).Append('|')
              .Append(opt.StripUnusedShaderVariantsOnBuild).Append('|')
              .Append(opt.StripLowPriorityAddVariants).Append('|')
              .Append(opt.FastForwardAdd).Append('|')
              .Append(opt.EnableAntiMosaic).Append('|')
              .Append(Mathf.RoundToInt(opt.AntiMosaicStrength * 100f)).Append('|')
              .Append((int)opt.SuperResMode).Append('|')
              .Append(Mathf.RoundToInt(opt.SuperResStrength * 100f)).Append('|')
              .Append(Mathf.RoundToInt(opt.MicroNormalStrength * 100f)).Append('|')
              .Append((int)opt.ProceduralDetailMode).Append('|')
              .Append(Mathf.RoundToInt(opt.ProceduralDetailStrength * 100f)).Append('|')
              .Append((int)opt.GpuPerfTier).Append('|')
              .Append(opt.ProceduralDetailFastApprox).Append('|')
              .Append(opt.EnableCrispColorBoundary).Append('|')
              .Append((int)opt.CrispBoundaryVersion).Append('|')
              .Append(Mathf.RoundToInt(opt.CrispEdgeStrength * 100f)).Append('|')
              .Append(Mathf.RoundToInt(opt.CrispEdgeThreshold * 100f)).Append('|')
              .Append((int)opt.DefaultTex2DCrispTargetRes).Append('|')
              .Append(opt.DownscaleSecondarySlotsInTex2DCrispEdge).Append('|')
              .Append(opt.HybridFocalTex2DMaterial != null ? opt.HybridFocalTex2DMaterial.GetInstanceID() : 0).Append('|')
              .Append((int)opt.HybridFocalTex2DResolution).Append('|')
              .Append((int)opt.MobileBuildPolicy).Append('|')
              .Append((int)opt.MobileDownscaleMaxSize).Append('|')
              .Append((int)opt.DataTexBudget).Append('|')
              .Append((int)opt.DataTexMaxSourceResolution).Append('|')
              .Append((int)opt.EncodingBackend).Append('|')
              .Append(opt.RuntimeLodOptimization).Append('|')
              .Append((int)opt.DefaultSecondaryMaskPolicy).Append('|')
              .Append((int)opt.DefaultEmissionPolicy).Append('|')
              .Append((int)opt.DefaultNormalPolicy).Append('|')
              .Append(opt.RespectAnimatorGuards).Append('|')
              .Append(opt.ProtectUnsupportedLilToonFeatures).Append('|')
              .Append(opt.ProtectDelicatePartsInAuto).Append('|')
              .Append(opt.EnableActiveUvCrop).Append('|')
              .Append(opt.AllowBlockShadersInAuto).Append('|')
              .Append(opt.AllowPackedPaletteInAuto).Append('|')
              .Append(opt.AllowVertexColorInAuto).Append('|')
              .Append((int)opt.PackedPaletteMissingFallback).Append('|')
              .Append(opt.BakedShaderCache != null ? opt.BakedShaderCache.GetInstanceID() : 0);

            if (opt.MaterialRules != null)
            {
                for (int i = 0; i < opt.MaterialRules.Count; i++)
                {
                    TexZeroMaterialRule r = opt.MaterialRules[i];
                    if (r == null) continue;
                    sb.Append(';').Append(r.TargetMaterial != null ? r.TargetMaterial.GetInstanceID() : 0)
                      .Append(':').Append((int)r.MainTexMode)
                      .Append(':').Append(r.OverrideBlockFilter).Append(':').Append((int)r.BlockFilter)
                      .Append(':').Append((int)r.PaletteFilter)
                      .Append(':').Append((int)r.DctPreset)
                      .Append(':').Append(r.OverrideUvRepack).Append(':').Append(r.EnableUvRepack)
                      .Append(':').Append(r.OverrideSecondaryPolicies)
                      .Append(':').Append((int)r.SecondaryMaskPolicy)
                      .Append(':').Append((int)r.EmissionPolicy)
                      .Append(':').Append((int)r.NormalPolicy)
                      .Append(':').Append(r.OverrideAntiMosaic).Append(':').Append(r.EnableAntiMosaic).Append(':').Append(Mathf.RoundToInt(r.AntiMosaicStrength * 100f))
                      .Append(':').Append(r.OverrideSuperRes).Append(':').Append((int)r.SuperResMode).Append(':').Append(Mathf.RoundToInt(r.SuperResStrength * 100f))
                      .Append(':').Append(r.OverrideMicroNormal).Append(':').Append(Mathf.RoundToInt(r.MicroNormalStrength * 100f))
                      .Append(':').Append(r.OverrideProceduralDetail).Append(':').Append((int)r.ProceduralDetailMode).Append(':').Append(Mathf.RoundToInt(r.ProceduralDetailStrength * 100f))
                      .Append(':').Append(r.OverrideGpuPerfTier).Append(':').Append((int)r.GpuPerfTier)
                      .Append(':').Append(r.OverrideProceduralDetailFastApprox).Append(':').Append(r.ProceduralDetailFastApprox)
                      .Append(':').Append(r.OverrideCrispColorBoundary).Append(':').Append(r.EnableCrispColorBoundary).Append(':').Append((int)r.CrispBoundaryVersion).Append(':').Append(Mathf.RoundToInt(r.CrispEdgeStrength * 100f)).Append(':').Append(Mathf.RoundToInt(r.CrispEdgeThreshold * 100f))
                      .Append(':').Append(r.OverrideTex2DTargetResolution).Append(':').Append((int)r.Tex2DTargetResolution)
                      .Append(':').Append(r.OverrideTex2DDownscaleSecondaries).Append(':').Append(r.DownscaleSecondarySlotsInTex2DCrispEdge)
                      .Append(':').Append(r.OverrideDataTexBudget).Append(':').Append((int)r.DataTexBudget)
                      .Append(':').Append(r.OverrideDataTexMaxSourceResolution).Append(':').Append((int)r.DataTexMaxSourceResolution)
                      .Append(':').Append(r.IgnoreAnimatorGuard)
                      .Append(':').Append(r.IgnoreUnsupportedFeatureGuard);
                }
            }
            return sb.ToString();
        }

        private sealed class TexZeroPreviewNode : IRenderFilterNode
        {
            private readonly List<UnityEngine.Object> _ownedAssets = new List<UnityEngine.Object>();

            public RenderAspects WhatChanged => RenderAspects.Material | RenderAspects.Mesh;

            public void TrackDisposable(UnityEngine.Object asset)
            {
                if (asset != null && !_ownedAssets.Contains(asset))
                    _ownedAssets.Add(asset);
            }

            public void OnFrame(Renderer original, Renderer proxy)
            {
            }

            public void Dispose()
            {
                for (int i = _ownedAssets.Count - 1; i >= 0; i--)
                {
                    UnityEngine.Object obj = _ownedAssets[i];
                    if (obj != null)
                    {
                        UnityEngine.Object.DestroyImmediate(obj);
                    }
                }
                _ownedAssets.Clear();
            }
        }
    }
}
