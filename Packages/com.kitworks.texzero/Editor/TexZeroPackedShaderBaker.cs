using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using KitWorks.TexZero.Core;
using UnityEditor;
using UnityEngine;

namespace KitWorks.TexZero.Editor
{
    /// <summary>
    /// Explicit Editor-only pre-baker for SM 5.0 BlockBC1, VQ-BC1, AdaptiveVqBc1_1024, YCoCgResidual1024,
    /// AdaptiveDct_1024, BlockDCT, PackedPalette, and Secondary-Blob shaders (including BC5-96 compressed normals
    /// and Importance-Based UV Repacking with UV0 direct overwrite or UV3 fallback).
    /// Phase 6: Uses StartAssetEditing/StopAssetEditing batch import + intra-bake GPU Blit read caching (single-threaded).
    /// NEVER called during NDMF build or NDMF real-time preview.
    /// </summary>
    public static class TexZeroPackedShaderBaker
    {
        /// <summary>Diagnostics/benchmarking only: disables #1 tile header cache for A/B GPU ablation.</summary>
        public static bool DiagnosticDisableTileHeaderCache = false;
        /// <summary>Diagnostics/benchmarking only: disables Phase 12 adaptive high-contrast precision in YCoCgResidual for strict A/B comparison.</summary>
        public static bool DiagnosticDisableAdaptiveYCoCg = false;
        /// <summary>Diagnostics/benchmarking only: disables Phase 12 split constant arrays for strict A/B FXC comparison.</summary>
        public static bool DiagnosticDisableSplitArrays = false;
        /// <summary>Diagnostics/benchmarking only: reproduces Phase 11 160-variant unified-blob FXC build for strict same-session A/B benchmarking.</summary>
        public static bool DiagnosticLegacyPhase11FxcBaseline = false;
        private sealed class PendingBakedShader
        {
            public TexZeroMaterialBakePlan Plan;
            public string ShaderAssetPath;
            public GeneratedBlobShaderInfo Generated;
            public string EncKind;
            public int GridW;
            public int GridH;
            public int PalCount;
            public int ActiveTiles;
            public int Full1024Tiles;
            public int MidTiles;
            public int SolidTiles;
            public string TileStatsSummary;
            public bool UsedUvRepack;
            public double SrCnnValPsnrGainDb;
            public string Phase9Summary;
        }

        public static TexZeroBakedShaderEntry PreBakeMaterial(
            Material material,
            TexZeroAvatarOptimizer optimizer,
            bool bilinearFilter = false)
        {
            if (material == null) throw new ArgumentNullException(nameof(material));
            if (optimizer == null) throw new ArgumentNullException(nameof(optimizer));

            TexZeroTextureReader.BeginReadSession();
            try
            {
                TexZeroMaterialRule rule = optimizer.FindRuleForMaterial(material);
                TexZeroMaterialBakePlan plan = TexZeroMaterialConverter.BuildBakePlan(material, optimizer, rule, null, null);
                plan.PaletteBilinear = bilinearFilter;
                if (!plan.NeedsBakedBlobShader && plan.MainTex != null)
                {
                    plan.EffectiveMainMode = TexZeroMode.PackedPaletteShader;
                    plan.BakedMainKind = BakedMainEncodingKind.PackedPalette;
                }
                return PreBakePlan(plan, optimizer, null);
            }
            finally
            {
                TexZeroTextureReader.EndReadSession();
            }
        }

        public static TexZeroBakedShaderEntry PreBakePlan(
            TexZeroMaterialBakePlan plan,
            TexZeroAvatarOptimizer optimizer,
            List<(Renderer renderer, int submeshIndex)> users = null)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (optimizer == null) throw new ArgumentNullException(nameof(optimizer));
            if (!plan.NeedsBakedBlobShader) return null;

            TexZeroTextureReader.BeginReadSession();
            try
            {
                PendingBakedShader pending = BuildPendingBakedShader(plan, optimizer, users);
                if (pending == null) return null;

                string outputFolder = GetOutputFolder(optimizer);
                string shaderDir = outputFolder + "/Shaders";
                EnsureAssetDirectory(shaderDir);

                File.WriteAllText(pending.ShaderAssetPath, pending.Generated.ShaderSource, new UTF8Encoding(false));
                AssetDatabase.ImportAsset(pending.ShaderAssetPath, ImportAssetOptions.ForceUpdate);
                Shader loadedShader = AssetDatabase.LoadAssetAtPath<Shader>(pending.ShaderAssetPath);
                if (loadedShader == null)
                {
                    AssetDatabase.Refresh();
                    loadedShader = AssetDatabase.LoadAssetAtPath<Shader>(pending.ShaderAssetPath);
                }

                TexZeroBakedShaderCache cache = EnsureCacheAsset(optimizer, outputFolder);
                TexZeroBakedShaderEntry entry = CommitCacheEntry(cache, pending, loadedShader);
                EditorUtility.SetDirty(cache);
                EditorUtility.SetDirty(optimizer);
                AssetDatabase.SaveAssets();
                return entry;
            }
            finally
            {
                TexZeroTextureReader.EndReadSession();
            }
        }

        private static PendingBakedShader BuildPendingBakedShader(
            TexZeroMaterialBakePlan plan,
            TexZeroAvatarOptimizer optimizer,
            List<(Renderer renderer, int submeshIndex)> users)
        {
            TexZeroPresetSettings preset = TexZeroPresetSettings.ForPreset(optimizer.QualityPreset);
            TexZeroResolvedBackend resolvedBackend = TexZeroMaterialConverter.ResolveEncodingBackend(optimizer, logWarning: false);
            ITexZeroGpuAccelerator gpuAcc = resolvedBackend.Accelerator;
            int hardMaxU4 = Math.Min(TexZeroBakedShaderGenerator.HardMaxUint4s, preset.ShaderMaxConstantBytes / 16);

            // Estimate conservative secondary budget reservation so Main + Secondary always fit <= 3840 uint4 (60 KB)
            int reservedSecU4 = 0;
            for (int i = 0; i < plan.BakedSecondarySlots.Count; i++)
            {
                TexZeroSecondarySlotPlan sp = plan.BakedSecondarySlots[i];
                if (sp.IsNormalMap) reservedSecU4 += 512;          // up to 8 KB (128-192px VQ-BC5-96!)
                else if (sp.IsColorBc1) reservedSecU4 += 512;      // up to 8 KB (128x128 BC1 RGB)
                else reservedSecU4 += 288;                         // up to 4.5 KB (96x96 4-bit mask)
            }
            if (plan.BakedMainKind != BakedMainEncodingKind.KeepTexture && hardMaxU4 - reservedSecU4 < 2048)
            {
                reservedSecU4 = Math.Max(0, hardMaxU4 - 2048);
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
                StripUnusedVariants = optimizer.StripUnusedShaderVariantsOnBuild,
                StripLowPriorityAddVariants = optimizer.StripLowPriorityAddVariants,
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
                DisableTileHeaderCache = DiagnosticDisableTileHeaderCache,
                UseSplitConstantArrays = !DiagnosticDisableSplitArrays && !DiagnosticLegacyPhase11FxcBaseline,
                LegacyPhase11FxcBaseline = DiagnosticLegacyPhase11FxcBaseline,
                ActiveFeatures = plan.ActiveFeatures,
                MainUvCrop = useRepack ? UvCropRect.Full : plan.MainUvCrop
            };

            int usedU4 = 0;
            int gridW = 0, gridH = 0, palCount = 0;
            int activeTiles = 0, full1024Tiles = 0, midTiles = 0, solidTiles = 0;
            string tileStatsSummary = string.Empty;
            string encKind = "SecondaryBlob";
            double srCnnGainDb = 0.0;
            var p9Parts = new List<string>();

            // 1. Encode MainTex at full working resolution (reusing a single GPU UV repack coverage session across MainTex + secondary slots!)
            bool resampleSecWithRepack = payload.RepackedUvOnUv0 && plan.RepackLayout != null && plan.RepackSubmeshInputs != null;
            bool needRepackSession = (payload.UseRepackedUv || resampleSecWithRepack) &&
                                     plan.RepackLayout != null && !plan.RepackLayout.WasSkipped &&
                                     plan.RepackSubmeshInputs != null;
            UvRepackGpuSession uvSession = null;
            try
            {
                if (needRepackSession)
                {
                    uvSession = UvImportanceRepacker.CreateGpuRepackSession(
                        plan.RepackLayout, plan.RepackSubmeshInputs, gpuAcc);
                }

                if (plan.BakedMainKind != BakedMainEncodingKind.KeepTexture && plan.MainTex != null)
            {
                bool need2048Source = payload.UseRepackedUv || plan.SuperResMode == TexZeroSuperResMode.TinySrCnn;
                int readRes = need2048Source
                    ? 2048
                    : ((plan.MainUvCrop.IsCropped ||
                        plan.BakedMainKind == BakedMainEncodingKind.AdaptiveVqBc1_1024 ||
                        plan.BakedMainKind == BakedMainEncodingKind.AdaptiveDct_1024 ||
                        plan.BakedMainKind == BakedMainEncodingKind.YCoCgResidual1024 ||
                        plan.BakedMainKind == BakedMainEncodingKind.EdgeSplitSmoothBaked ||
                        plan.BakedMainKind == BakedMainEncodingKind.TiledGaussian2DBaked ||
                        plan.BakedMainKind == BakedMainEncodingKind.DiffusionCurvesBaked) ? 1024 : 512);

                RgbaImage mainImg = TexZeroTextureReader.ReadRgbaImage(plan.MainTex, readRes);
                if (mainImg == null) return null;

                // Preserve 2048px teacher in the exact UV layout before encoding when Tiny SR-CNN is requested
                RgbaImage srTeacherImg = null;
                UvCropRect effectiveCrop = plan.MainUvCrop;
                bool[] activeTileMask = null;

                if (payload.UseRepackedUv && plan.RepackLayout != null && plan.RepackSubmeshInputs != null)
                {
                    if (plan.SuperResMode == TexZeroSuperResMode.TinySrCnn)
                    {
                        // Resample teacher at up to 2048px when source is 2048px, or 1024px otherwise
                        srTeacherImg = uvSession != null
                            ? uvSession.ResampleSlot(mainImg)
                            : UvImportanceRepacker.ResampleRepackedImage(plan.RepackLayout, plan.RepackSubmeshInputs, mainImg, gpuAcc);
                        mainImg = srTeacherImg;
                    }
                    else
                    {
                        mainImg = uvSession != null
                            ? uvSession.ResampleSlot(mainImg)
                            : UvImportanceRepacker.ResampleRepackedImage(plan.RepackLayout, plan.RepackSubmeshInputs, mainImg, gpuAcc);
                    }
                    effectiveCrop = UvCropRect.Full;
                    activeTileMask = AdaptiveVqBc1Encoder.BuildActiveTileMaskFromUvTriangles(
                        plan.RepackLayout.RepackedTriangleUvs, UvCropRect.Full);
                }
                else
                {
                    if (plan.SuperResMode == TexZeroSuperResMode.TinySrCnn)
                    {
                        srTeacherImg = effectiveCrop.IsCropped
                            ? mainImg.CropAndResizeBilinear(effectiveCrop, Math.Min(2048, mainImg.Width), Math.Min(2048, mainImg.Height))
                            : mainImg;
                    }
                    if ((plan.BakedMainKind == BakedMainEncodingKind.AdaptiveVqBc1_1024 ||
                         plan.BakedMainKind == BakedMainEncodingKind.AdaptiveDct_1024 ||
                         plan.BakedMainKind == BakedMainEncodingKind.YCoCgResidual1024 ||
                         plan.BakedMainKind == BakedMainEncodingKind.EdgeSplitSmoothBaked ||
                         plan.BakedMainKind == BakedMainEncodingKind.TiledGaussian2DBaked ||
                         plan.BakedMainKind == BakedMainEncodingKind.DiffusionCurvesBaked) &&
                        users != null && users.Count > 0)
                    {
                        List<Float2> triUvs = TexZeroTextureReader.ExtractActiveSubmeshTriangleUvs(users);
                        activeTileMask = AdaptiveVqBc1Encoder.BuildActiveTileMaskFromUvTriangles(triUvs, effectiveCrop);
                    }
                }

                // Analyze dominant tangent & high-frequency energy in the exact baked UV space for ④ Procedural Micro-Detail
                if (plan.ProceduralDetailMode != TexZeroProceduralDetailMode.Off)
                {
                    RgbaImage detailSource = (!payload.UseRepackedUv && effectiveCrop.IsCropped)
                        ? mainImg.CropAndResizeBilinear(effectiveCrop, 256, 256)
                        : mainImg;
                    ProceduralMicroDetailAnalysis md = ProceduralMicroDetailAnalyzer.Analyze(
                        detailSource, plan.ProceduralDetailMode, plan.ProceduralDetailReason);
                    payload.MicroDetailParams = md.ToShaderParamsVector();
                    p9Parts.Add($"PD:{md.EffectiveMode}(f={md.FrequencyScale:F0},g={md.AutoGain:F2})");
                }

                if (plan.BakedMainKind == BakedMainEncodingKind.YCoCgResidual1024)
                {
                    YCoCgResidualResult res = YCoCgResidualEncoder.Encode(
                        mainImg,
                        preset.ResidualBaseResolution,
                        preset.ResidualShapeDictSize,
                        preset.ResidualGainDictSize,
                        mainBudgetU4 * 16,
                        effectiveCrop,
                        activeTileMask,
                        residualSoftShrink: plan.EnableAntiMosaic ? 0.0055f : 0f,
                        boundaryContinuityWeight: plan.EnableAntiMosaic ? 0.45f : 0f,
                        adaptiveHighContrastPrecision: !DiagnosticDisableAdaptiveYCoCg,
                        gpuAccelerator: gpuAcc);
                    payload.MainYCoCgResidual = res;
                    usedU4 += res.TotalUint4s;
                    gridW = res.Width;
                    gridH = res.Height;
                    palCount = res.ShapeDictSize;
                    activeTiles = res.ActiveTileCount;
                    full1024Tiles = res.Level2TileCount;
                    midTiles = res.Level1TileCount;
                    solidTiles = res.Level0TileCount;
                    tileStatsSummary = res.BuildLevelSummary();
                    encKind = "YCoCgResidual1024";
                }
                else if (plan.BakedMainKind == BakedMainEncodingKind.AdaptiveVqBc1_1024)
                {
                    AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(
                        mainImg,
                        preset.AdaptiveVqDictSize,
                        mainBudgetU4 * 16,
                        effectiveCrop,
                        activeTileMask,
                        useD4Symmetry: true,
                        boundaryContinuityWeight: plan.EnableAntiMosaic ? 0.45f : 0f,
                        gpuAccelerator: gpuAcc);
                    payload.MainAdaptiveVqBc1 = avq;
                    usedU4 += avq.TotalUint4s;
                    gridW = avq.Width;
                    gridH = avq.Height;
                    palCount = avq.DictSize;
                    activeTiles = avq.ActiveTileCount;
                    full1024Tiles = avq.Level2TileCount;
                    midTiles = avq.Level1TileCount;
                    solidTiles = avq.Level0TileCount;
                    tileStatsSummary = avq.BuildLevelSummary();
                    encKind = "AdaptiveVqBc1_1024";
                }
                else if (plan.BakedMainKind == BakedMainEncodingKind.AdaptiveDct_1024)
                {
                    AdaptiveDctResult adct = AdaptiveDctEncoder.Encode(
                        mainImg,
                        mainBudgetU4 * 16,
                        effectiveCrop,
                        activeTileMask);
                    payload.MainAdaptiveDct = adct;
                    usedU4 += adct.TotalUint4s;
                    gridW = adct.Width;
                    gridH = adct.Height;
                    palCount = adct.TotalDctBlocks;
                    activeTiles = adct.ActiveTileCount;
                    full1024Tiles = adct.Level3TileCount;
                    midTiles = adct.Level2TileCount + adct.Level1TileCount;
                    solidTiles = adct.Level0TileCount;
                    tileStatsSummary = adct.BuildLevelSummary();
                    encKind = "AdaptiveDct_1024";
                }
                else if (plan.BakedMainKind == BakedMainEncodingKind.VqBc1)
                {
                    VqBc1Result vq = VqBc1Encoder.Encode(
                        mainImg,
                        preset.VqBc1Resolution,
                        preset.VqBc1DictSize,
                        mainBudgetU4 * 16,
                        effectiveCrop);
                    payload.MainVqBc1 = vq;
                    usedU4 += vq.TotalUint4s;
                    gridW = vq.Width;
                    gridH = vq.Height;
                    palCount = vq.DictSize;
                    encKind = "VqBc1";
                }
                else if (plan.BakedMainKind == BakedMainEncodingKind.BlockBC1)
                {
                    BlockBC1Result bc1 = BlockBC1Encoder.Encode(
                        mainImg,
                        preset.BlockBc1Resolution,
                        mainBudgetU4 * 16,
                        effectiveCrop,
                        gpuAccelerator: gpuAcc);
                    payload.MainBlockBc1 = bc1;
                    usedU4 += bc1.TotalUint4s;
                    gridW = bc1.Width;
                    gridH = bc1.Height;
                    palCount = bc1.BlocksX * bc1.BlocksY;
                    encKind = "BlockBC1";
                }
                else if (plan.BakedMainKind == BakedMainEncodingKind.BlockDct)
                {
                    BlockDctResult dct = BlockDctEncoder.Encode(
                        mainImg,
                        plan.DctPreset,
                        mainBudgetU4 * 16,
                        effectiveCrop);
                    payload.MainBlockDct = dct;
                    usedU4 += dct.TotalUint4s;
                    gridW = dct.Width;
                    gridH = dct.Height;
                    palCount = dct.BlocksX * dct.BlocksY;
                    encKind = plan.DctPreset == TexZeroDctPreset.Dct512_1bpp ? "BlockDct512" : "BlockDct256";
                }
                else if (plan.BakedMainKind == BakedMainEncodingKind.PackedPalette)
                {
                    RgbaImage cropped = mainImg.CropAndResizeBilinear(effectiveCrop, Math.Min(256, mainImg.Width), Math.Min(256, mainImg.Height));
                    PackedPaletteResult pal = PackedPaletteEncoder.Encode(
                        cropped,
                        preset.PaletteResolution,
                        preset.PaletteColors,
                        Math.Min(preset.PaletteMaxConstantBytes, mainBudgetU4 * 16));
                    payload.MainPackedPalette = pal;
                    usedU4 += (pal.PaletteRgba8.Length + pal.PackedPixels.Length + 7) / 4;
                    gridW = pal.GridWidth;
                    gridH = pal.GridHeight;
                    palCount = pal.PaletteSize;
                    encKind = "PackedPalette";
                }
                else if (plan.BakedMainKind == BakedMainEncodingKind.EdgeSplitSmoothBaked)
                {
                    EdgeSplitSmoothBakedResult es = EdgeSplitSmoothEncoder.EncodeBaked(
                        mainImg,
                        preset.EdgeSplitBaseResolution,
                        preset.EdgeSplitMaxSegmentsPerTile,
                        mainBudgetU4 * 16,
                        effectiveCrop,
                        activeTileMask);
                    payload.MainEdgeSplitSmooth = es;
                    usedU4 += es.TotalUint4s;
                    gridW = es.Width;
                    gridH = es.Height;
                    palCount = es.TotalSegmentEntries;
                    activeTiles = es.ActiveTileCount;
                    full1024Tiles = es.EdgeTileCount;
                    solidTiles = es.SmoothOnlyTileCount;
                    tileStatsSummary = es.BuildSummary();
                    encKind = "EdgeSplitSmoothBaked";
                }
                else if (plan.BakedMainKind == BakedMainEncodingKind.TiledGaussian2DBaked)
                {
                    TiledGaussian2DBakedResult tgs = TiledGaussian2DEncoder.EncodeBaked(
                        mainImg,
                        preset.TiledGaussianBaseResolution,
                        preset.TiledGaussianMaxCount,
                        preset.TiledGaussianMaxPerTile,
                        mainBudgetU4 * 16,
                        effectiveCrop,
                        activeTileMask);
                    payload.MainTiledGaussian2D = tgs;
                    usedU4 += tgs.TotalUint4s;
                    gridW = tgs.Width;
                    gridH = tgs.Height;
                    palCount = tgs.TotalGaussians;
                    activeTiles = tgs.ActiveTileCount;
                    full1024Tiles = tgs.NonEmptyTileCount;
                    tileStatsSummary = tgs.BuildSummary();
                    encKind = "TiledGaussian2DBaked";
                }
                else if (plan.BakedMainKind == BakedMainEncodingKind.DiffusionCurvesBaked)
                {
                    DiffusionCurvesBakedResult dc = DiffusionCurvesEncoder.EncodeBaked(
                        mainImg,
                        preset.DiffusionGuideResolution,
                        preset.DiffusionMaxCurvesPerTile,
                        mainBudgetU4 * 16,
                        effectiveCrop,
                        activeTileMask);
                    payload.MainDiffusionCurves = dc;
                    usedU4 += dc.TotalUint4s;
                    gridW = dc.Width;
                    gridH = dc.Height;
                    palCount = dc.TotalCurveEntries;
                    activeTiles = dc.ActiveTileCount;
                    full1024Tiles = dc.CurveTileCount;
                    tileStatsSummary = dc.BuildSummary();
                    encKind = "DiffusionCurvesBaked";
                }

                // 1b. Phase 9/10 ⑤: Train per-material Tiny SR-CNN (496 B 2-layer for QualityFull, or 96 B 1-layer Fast5 for BalancedFast5/UltraFastQuad)
                if (plan.SuperResMode == TexZeroSuperResMode.TinySrCnn && srTeacherImg != null)
                {
                    RgbaImage decodedStudent = DecodeMainPayloadForSrTraining(payload);
                    if (decodedStudent != null)
                    {
                        bool useFast5Sr = plan.GpuPerfTier != TexZeroGpuPerfTier.QualityFull;
                        TinySrCnnResult srModel = useFast5Sr
                            ? TinySrCnnTrainer.TrainFast5(
                                srTeacherImg,
                                decodedStudent,
                                totalPatches: 6144,
                                epochs: 120,
                                simulateAntiMosaicOnStudent: plan.EnableAntiMosaic && plan.GpuPerfTier != TexZeroGpuPerfTier.UltraFastQuad,
                                antiMosaicStrength: plan.AntiMosaicStrength,
                                activeTileMask: activeTileMask)
                            : TinySrCnnTrainer.Train(
                                srTeacherImg,
                                decodedStudent,
                                totalPatches: 6144,
                                epochs: 120,
                                simulateAntiMosaicOnStudent: plan.EnableAntiMosaic,
                                antiMosaicStrength: plan.AntiMosaicStrength,
                                activeTileMask: activeTileMask);
                        payload.TinySrCnn = srModel;
                        srCnnGainDb = srModel.ValPsnrGainDb;
                        string srTag = useFast5Sr ? "SR-CNN-Fast5(96B)" : "SR-CNN(496B)";
                        p9Parts.Add(srModel.FallbackTriggered
                            ? $"{srTag}(Fallback {srModel.ValPsnrBeforeDb:F2}dB)"
                            : $"{srTag}(+{srModel.ValPsnrGainDb:F2}dB,{srModel.TrainTimeMs:F0}ms)");
                        Debug.Log($"[TexZero Phase 10 {srTag}] '{plan.SourceMaterial?.name}' teacher={srTeacherImg.Width}px -> val PSNR {srModel.ValPsnrBeforeDb:F2}->{srModel.ValPsnrAfterDb:F2} dB ({(srModel.FallbackTriggered ? "FALLBACK" : $"+{srModel.ValPsnrGainDb:F2} dB")}) in {srModel.TrainTimeMs:F0}ms");
                    }
                }
                else if (plan.SuperResMode != TexZeroSuperResMode.Off)
                {
                    p9Parts.Add("SR:" + plan.SuperResMode);
                }
                if (plan.MicroNormalStrength > 0.001f)
                {
                    p9Parts.Add($"MN:{plan.MicroNormalStrength:F2}");
                }
                if (plan.EnableCrispColorBoundary && plan.CrispEdgeStrength > 0.001f)
                {
                    string vTag = plan.CrispBoundaryVersion == TexZeroCrispBoundaryVersion.V2_DualDiagLineart ? "v2" : "v1";
                    p9Parts.Add($"Crisp({vTag},s={plan.CrispEdgeStrength:F2},t={plan.CrispEdgeThreshold:F2})");
                }
                if (plan.GpuPerfTier != TexZeroGpuPerfTier.QualityFull)
                {
                    p9Parts.Add("Tier:" + plan.GpuPerfTier);
                }
                if (plan.ProceduralDetailMode != TexZeroProceduralDetailMode.Off)
                {
                    p9Parts.Add(plan.ProceduralDetailFastApprox ? "Wave:FastParabolic" : "Wave:ExactTrig");
                }
            }

            // 2. Encode Secondary Slots into remaining uint4 budget (strictly <= hardMaxU4)
            //    When RepackedUvOnUv0 is true, also resample baked secondary textures through RepackLayout so they
            //    stay 100% aligned with overwritten UV0 and gain importance-weighted resolution!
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
                    RgbaImage nImg = TexZeroTextureReader.ReadNormalImage(sp.Texture, nReadRes);
                    if (nImg != null)
                    {
                        if (resampleSecWithRepack)
                            nImg = uvSession != null
                                ? uvSession.ResampleSlot(nImg, outputResolution: sp.TargetResolution)
                                : UvImportanceRepacker.ResampleRepackedImage(plan.RepackLayout, plan.RepackSubmeshInputs, nImg, gpuAcc, sp.TargetResolution);
                        PackedNormalBc5Result normBc5 = SecondarySlotEncoder.EncodeNormalBc5(
                            nImg, sp.TargetResolution, Math.Min(slotBudgetU4, availU4), gpuAccelerator: gpuAcc);
                        payload.BumpMapBc5 = normBc5;
                        usedU4 += normBc5.TotalUint4s + 2;
                    }
                }
                else if (sp.IsColorBc1)
                {
                    int cReadRes = resampleSecWithRepack ? 512 : 256;
                    RgbaImage cImg = TexZeroTextureReader.ReadRgbaImage(sp.Texture, cReadRes);
                    if (cImg != null)
                    {
                        if (resampleSecWithRepack)
                            cImg = uvSession != null
                                ? uvSession.ResampleSlot(cImg, outputResolution: sp.TargetResolution)
                                : UvImportanceRepacker.ResampleRepackedImage(plan.RepackLayout, plan.RepackSubmeshInputs, cImg, gpuAcc, sp.TargetResolution);
                        BlockBC1Result bc1Col = BlockBC1Encoder.Encode(cImg, sp.TargetResolution, Math.Min(slotBudgetU4, availU4) * 16, gpuAccelerator: gpuAcc);
                        AssignColorBc1ToPayload(payload, sp.PropertyName, bc1Col);
                        usedU4 += bc1Col.TotalUint4s + 1;
                    }
                }
                else if (sp.IsMask4Bit)
                {
                    int mReadRes = resampleSecWithRepack ? 512 : 256;
                    RgbaImage mImg = TexZeroTextureReader.ReadLinearMaskImage(sp.Texture, mReadRes);
                    if (mImg != null)
                    {
                        if (resampleSecWithRepack)
                            mImg = uvSession != null
                                ? uvSession.ResampleSlot(mImg, outputResolution: sp.TargetResolution)
                                : UvImportanceRepacker.ResampleRepackedImage(plan.RepackLayout, plan.RepackSubmeshInputs, mImg, gpuAcc, sp.TargetResolution);
                        PackedMask4BitResult mask = SecondarySlotEncoder.EncodeMask4Bit(sp.PropertyName, mImg, sp.TargetResolution, Math.Min(slotBudgetU4, availU4));
                        AssignMaskToPayload(payload, sp.PropertyName, mask);
                        usedU4 += mask.TotalUint4s + 1;
                    }
                }
            }
            }
            finally
            {
                if (uvSession != null) uvSession.Dispose();
            }

            GeneratedBlobShaderInfo generated = TexZeroBakedShaderGenerator.Generate(payload);
            string outputFolder = GetOutputFolder(optimizer);
            string shaderAssetPath = $"{outputFolder}/Shaders/TexZero_Baked_{plan.CompositeBakeHash}_{plan.RenderVariant}.shader";

            return new PendingBakedShader
            {
                Plan = plan,
                ShaderAssetPath = shaderAssetPath,
                Generated = generated,
                EncKind = encKind,
                GridW = gridW,
                GridH = gridH,
                PalCount = palCount,
                ActiveTiles = activeTiles,
                Full1024Tiles = full1024Tiles,
                MidTiles = midTiles,
                SolidTiles = solidTiles,
                TileStatsSummary = tileStatsSummary,
                UsedUvRepack = payload.UseRepackedUv,
                SrCnnValPsnrGainDb = srCnnGainDb,
                Phase9Summary = string.Join(" + ", p9Parts)
            };
        }

        private static RgbaImage DecodeMainPayloadForSrTraining(BakedShaderPayload payload)
        {
            if (payload.MainAdaptiveVqBc1 != null)
                return AdaptiveVqBc1Encoder.Decode(payload.MainAdaptiveVqBc1, 1024, 1024, bilinear: true);
            if (payload.MainYCoCgResidual != null)
                return YCoCgResidualEncoder.Decode(payload.MainYCoCgResidual, 1024, 1024, bilinear: true);
            if (payload.MainVqBc1 != null)
                return VqBc1Encoder.Decode(payload.MainVqBc1, payload.MainVqBc1.Width, payload.MainVqBc1.Height, bilinear: true);
            if (payload.MainBlockBc1 != null)
                return BlockBC1Encoder.Decode(payload.MainBlockBc1, payload.MainBlockBc1.Width, payload.MainBlockBc1.Height, bilinear: true);
            return null;
        }

        private static TexZeroBakedShaderEntry CommitCacheEntry(
            TexZeroBakedShaderCache cache,
            PendingBakedShader pending,
            Shader loadedShader)
        {
            TexZeroMaterialBakePlan plan = pending.Plan;
            var entry = new TexZeroBakedShaderEntry
            {
                ContentHash = plan.CompositeBakeHash,
                Variant = plan.RenderVariant,
                EncodingKind = pending.EncKind,
                GridWidth = pending.GridW,
                GridHeight = pending.GridH,
                PaletteSize = pending.PalCount,
                TotalConstantBytes = pending.Generated.TotalBytes,
                BilinearFilter = plan.PaletteBilinear,
                BlockFilter = plan.BlockFilter,
                UsedUvRepack = pending.UsedUvRepack,
                UvRepackAvgDensity = (pending.UsedUvRepack && plan.RepackLayout != null) ? plan.RepackLayout.AverageDensityMultiplier : 1f,
                UvRepackMaxDensity = (pending.UsedUvRepack && plan.RepackLayout != null) ? plan.RepackLayout.MaxImportantIslandDensityMultiplier : 1f,
                ActiveTileCount = pending.ActiveTiles,
                Full1024TileCount = pending.Full1024Tiles,
                MidTileCount = pending.MidTiles,
                SolidTileCount = pending.SolidTiles,
                TileStatsSummary = pending.TileStatsSummary,
                BakedSlotsSummary = string.Join(", ", pending.Generated.BakedSlots),
                SrCnnValPsnrGainDb = pending.SrCnnValPsnrGainDb,
                Phase9Summary = pending.Phase9Summary,
                BakedShader = loadedShader
            };
            cache.Upsert(entry);

            if (plan.BakedMainKind == BakedMainEncodingKind.PackedPalette &&
                plan.BakedSecondarySlots.Count == 0 && !string.IsNullOrEmpty(plan.MainTexHash) &&
                plan.MainTexHash != plan.CompositeBakeHash)
            {
                cache.Upsert(new TexZeroBakedShaderEntry
                {
                    ContentHash = plan.MainTexHash,
                    Variant = plan.RenderVariant,
                    EncodingKind = pending.EncKind,
                    GridWidth = pending.GridW,
                    GridHeight = pending.GridH,
                    PaletteSize = pending.PalCount,
                    TotalConstantBytes = pending.Generated.TotalBytes,
                    BilinearFilter = plan.PaletteBilinear,
                    BlockFilter = plan.BlockFilter,
                    BakedSlotsSummary = entry.BakedSlotsSummary,
                    BakedShader = loadedShader
                });
            }
            return entry;
        }

        public static TexZeroBakedShaderEntry PreBakeImage(
            RgbaImage image,
            LilToonRenderVariant variant,
            TexZeroPresetSettings preset,
            TexZeroAvatarOptimizer optimizer,
            bool bilinearFilter = false)
        {
            PackedPaletteResult packed = PackedPaletteEncoder.Encode(
                image, preset.PaletteResolution, preset.PaletteColors, preset.PaletteMaxConstantBytes);

            string outputFolder = GetOutputFolder(optimizer);
            string shaderDir = outputFolder + "/Shaders";
            EnsureAssetDirectory(shaderDir);

            string shaderAssetPath = $"{shaderDir}/TexZero_Packed_{packed.ContentHash}_{variant}.shader";
            string shaderSource = PackedPaletteEncoder.GenerateShaderSource(packed, variant, bilinearFilter);
            File.WriteAllText(shaderAssetPath, shaderSource, new UTF8Encoding(false));

            AssetDatabase.ImportAsset(shaderAssetPath, ImportAssetOptions.ForceUpdate);
            Shader loadedShader = AssetDatabase.LoadAssetAtPath<Shader>(shaderAssetPath);
            if (loadedShader == null)
            {
                AssetDatabase.Refresh();
                loadedShader = AssetDatabase.LoadAssetAtPath<Shader>(shaderAssetPath);
            }

            TexZeroBakedShaderCache cache = EnsureCacheAsset(optimizer, outputFolder);
            var entry = new TexZeroBakedShaderEntry
            {
                ContentHash = packed.ContentHash,
                Variant = variant,
                EncodingKind = "PackedPalette",
                GridWidth = packed.GridWidth,
                GridHeight = packed.GridHeight,
                PaletteSize = packed.PaletteSize,
                TotalConstantBytes = packed.TotalConstantBytes,
                BilinearFilter = bilinearFilter,
                BakedSlotsSummary = "_MainTex(PackedPal)",
                BakedShader = loadedShader
            };
            cache.Upsert(entry);
            EditorUtility.SetDirty(cache);
            EditorUtility.SetDirty(optimizer);
            AssetDatabase.SaveAssets();
            return entry;
        }

        /// <summary>
        /// Phase 6 Single-Threaded Batch Pre-Baker:
        /// 1. Opens a scoped GPU Blit read cache session (zero duplicate texture reads across BuildBakePlan & encoding).
        /// 2. Encodes all eligible materials and writes all .shader files inside ONE AssetDatabase.StartAssetEditing() batch.
        /// 3. Imports & saves all assets ONCE at the end (eliminating per-material ImportAsset/SaveAssets stalls!).
        /// </summary>
        public static int PreBakeAllEligibleMaterials(TexZeroAvatarOptimizer optimizer)
        {
            if (optimizer == null) return 0;

            TexZeroTextureReader.BeginReadSession();
            try
            {
                TexZeroAvatarGuardScanResult guardScan = TexZeroAnimationGuard.ScanAvatar(optimizer.gameObject);
                TexZeroMaterialConverter.CollectAvatarMaterials(
                    optimizer.gameObject,
                    out Dictionary<Material, List<(Renderer renderer, int submeshIndex)>> materialUsers,
                    out List<Material> orderedMaterials,
                    out _);

                int alreadyCachedCount = 0;
                var pendingList = new List<PendingBakedShader>(orderedMaterials.Count);
                var queuedKeys = new HashSet<string>(StringComparer.Ordinal);
                Material resolvedFocalFaceMat = TexZeroMaterialConverter.ResolveAvatarFocalFaceMaterial(
                    optimizer, orderedMaterials, materialUsers);

                // Pass 1: Build ALL bake plans first (identical read/analysis order to NDMF Execute, zero cross-material cache drift)
                var plans = new List<(TexZeroMaterialBakePlan plan, List<(Renderer renderer, int submeshIndex)> users)>(orderedMaterials.Count);
                for (int i = 0; i < orderedMaterials.Count; i++)
                {
                    Material m = orderedMaterials[i];
                    TexZeroMaterialRule rule = optimizer.FindRuleForMaterial(m);
                    TexZeroMaterialGuardInfo guard = guardScan.GetGuardForMaterial(m);
                    List<(Renderer renderer, int submeshIndex)> users = materialUsers[m];
                    TexZeroMaterialBakePlan plan = TexZeroMaterialConverter.BuildBakePlan(
                        m, optimizer, rule, users, guard, resolvedFocalFaceMat, m);
                    plans.Add((plan, users));
                }

                // Pass 2: Encode pending blob shaders
                for (int i = 0; i < plans.Count; i++)
                {
                    TexZeroMaterialBakePlan plan = plans[i].plan;
                    List<(Renderer renderer, int submeshIndex)> users = plans[i].users;
                    if (!plan.NeedsBakedBlobShader) continue;

                    if (optimizer.BakedShaderCache != null &&
                        optimizer.BakedShaderCache.FindBakedShader(plan.CompositeBakeHash, plan.RenderVariant) != null)
                    {
                        alreadyCachedCount++;
                        continue;
                    }

                    string dedupKey = plan.CompositeBakeHash + "_" + (int)plan.RenderVariant;
                    if (!queuedKeys.Add(dedupKey))
                    {
                        alreadyCachedCount++;
                        continue;
                    }

                    PendingBakedShader pending = BuildPendingBakedShader(plan, optimizer, users);
                    if (pending != null) pendingList.Add(pending);
                }

                if (pendingList.Count == 0)
                    return alreadyCachedCount;

                string outputFolder = GetOutputFolder(optimizer);
                string shaderDir = outputFolder + "/Shaders";
                EnsureAssetDirectory(shaderDir);

                // Batch write & import all generated .shader files in ONE AssetDatabase edit block!
                AssetDatabase.StartAssetEditing();
                try
                {
                    for (int i = 0; i < pendingList.Count; i++)
                    {
                        PendingBakedShader p = pendingList[i];
                        File.WriteAllText(p.ShaderAssetPath, p.Generated.ShaderSource, new UTF8Encoding(false));
                        AssetDatabase.ImportAsset(p.ShaderAssetPath, ImportAssetOptions.ForceUpdate);
                    }
                }
                finally
                {
                    AssetDatabase.StopAssetEditing();
                }

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                TexZeroBakedShaderCache cache = EnsureCacheAsset(optimizer, outputFolder);
                int newlyBakedCount = 0;
                for (int i = 0; i < pendingList.Count; i++)
                {
                    PendingBakedShader p = pendingList[i];
                    Shader loadedShader = AssetDatabase.LoadAssetAtPath<Shader>(p.ShaderAssetPath);
                    if (loadedShader != null)
                    {
                        CommitCacheEntry(cache, p, loadedShader);
                        newlyBakedCount++;
                    }
                }

                EditorUtility.SetDirty(cache);
                EditorUtility.SetDirty(optimizer);
                AssetDatabase.SaveAssets();
                return alreadyCachedCount + newlyBakedCount;
            }
            finally
            {
                TexZeroTextureReader.EndReadSession();
            }
        }

        private static string GetOutputFolder(TexZeroAvatarOptimizer optimizer)
        {
            return string.IsNullOrEmpty(optimizer.PreBakeOutputFolder)
                ? "Assets/TexZeroCache"
                : optimizer.PreBakeOutputFolder.TrimEnd('/', '\\');
        }

        private static void AssignColorBc1ToPayload(BakedShaderPayload payload, string prop, BlockBC1Result bc1)
        {
            switch (prop)
            {
                case "_EmissionMap": payload.EmissionMap = bc1; break;
                case "_ShadowColorTex": payload.ShadowColorTex = bc1; break;
                case "_RimColorTex": payload.RimColorTex = bc1; break;
                case "_BacklightColorTex": payload.BacklightColorTex = bc1; break;
            }
        }

        private static void AssignMaskToPayload(BakedShaderPayload payload, string prop, PackedMask4BitResult mask)
        {
            switch (prop)
            {
                case "_AlphaMask": payload.AlphaMask = mask; break;
                case "_EmissionBlendMask": payload.EmissionBlendMask = mask; break;
                case "_ShadowStrengthMask": payload.ShadowStrengthMask = mask; break;
                case "_OutlineWidthMask": payload.OutlineWidthMask = mask; break;
                case "_RimColorTex": payload.RimColorMask = mask; break;
                case "_MatCapBlendMask": payload.MatCapBlendMask = mask; break;
                case "_BacklightColorTex": payload.BacklightColorMask = mask; break;
            }
        }

        private static TexZeroBakedShaderCache EnsureCacheAsset(TexZeroAvatarOptimizer optimizer, string outputFolder)
        {
            if (optimizer.BakedShaderCache != null) return optimizer.BakedShaderCache;
            EnsureAssetDirectory(outputFolder);
            string cachePath = outputFolder + "/TexZeroBakedShaderCache.asset";
            TexZeroBakedShaderCache existing = AssetDatabase.LoadAssetAtPath<TexZeroBakedShaderCache>(cachePath);
            if (existing != null)
            {
                optimizer.BakedShaderCache = existing;
                return existing;
            }
            var created = ScriptableObject.CreateInstance<TexZeroBakedShaderCache>();
            AssetDatabase.CreateAsset(created, cachePath);
            optimizer.BakedShaderCache = created;
            return created;
        }

        private static void EnsureAssetDirectory(string assetFolderPath)
        {
            string normalized = assetFolderPath.Replace('\\', '/').TrimEnd('/');
            if (AssetDatabase.IsValidFolder(normalized)) return;
            string[] parts = normalized.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }
    }
}
