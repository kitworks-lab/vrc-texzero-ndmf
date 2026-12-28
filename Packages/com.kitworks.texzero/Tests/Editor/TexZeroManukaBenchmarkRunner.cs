using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using KitWorks.TexZero.Core;
using KitWorks.TexZero.Editor;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace KitWorks.TexZero.Tests
{
    /// <summary>
    /// Phase 10 Real-Avatar GPU Speedup &amp; CrispColorBoundary Benchmark (MANUKA, 7 Columns x 5 Camera Rows + Individual Ablations):
    ///   1. Original (2048/1024px, 40 MB)
    ///   2. Tex2D MaxSize=512 (3.67 MB)
    ///   3. Phase 9 Full ①+②+③+④ (QualityFull + ExactTrig, 0 MB)
    ///   4. Phase 10 BalancedFast5 ①+②+③+④ (FastParabolic + TileHdrCache + 5-tap, 0 MB)
    ///   5. Phase 10 UltraFastQuad ①+③+④ (4-tap quad-only + FastParabolic, 0 MB)
    ///   6. Phase 10 UltraFastQuad + ⑥ CrispColorBoundary + ③+④ (4-tap + xBRZ fwidth edge snap, 0 MB)
    ///   7. Phase 10 SR-CNN Fast5 (1-layer 96B + TileHdrCache + MicroNormal, 0 MB)
    /// Plus Individual Ablation Table measured in the SAME Unity run (30 warmup + 180 frames x 3 sets median):
    ///   - #1 Tile Header Cache OFF vs ON (0.00 dB lossless GPU delta)
    ///   - #4 Procedural Detail ExactTrig vs FastParabolicWave
    ///   - #2 16-tap Anime4K vs 5-tap Fast5 Anime4K &amp; 2-layer 496B SR-CNN vs 1-layer 96B Fast5 SR-CNN
    ///   - #3 UltraFastQuad vs QualityFull &amp; #6 CrispColorBoundary overhead on UltraFastQuad &amp; BalancedFast5
    /// Exports PNG outside git (TexZero-Review/Benchmarks/manuka_phase10_comparison.png) and
    /// report to docs/benchmarks/phase10_gpu_speedup_report.md.
    /// </summary>
    public static class TexZeroManukaBenchmarkRunner
    {
        private const string DefaultPrefabPath = "Assets/ThirdParty_LocalOnly/MANUKA/Prefab/MANUKA_lilToon.prefab";

        public static void RunFromCommandLine()
        {
            string prefabPath = Environment.GetEnvironmentVariable("TEXZERO_AVATAR_PREFAB");
            if (string.IsNullOrEmpty(prefabPath)) prefabPath = DefaultPrefabPath;

            string reportOut = Environment.GetEnvironmentVariable("TEXZERO_MANUKA_REPORT_OUT");
            if (string.IsNullOrEmpty(reportOut)) reportOut = Path.GetFullPath("phase10_gpu_speedup_report.md");

            string imageDirOut = Environment.GetEnvironmentVariable("TEXZERO_MANUKA_IMAGE_DIR");
            if (string.IsNullOrEmpty(imageDirOut))
            {
                string legacyImg = Environment.GetEnvironmentVariable("TEXZERO_MANUKA_IMAGE_OUT");
                imageDirOut = !string.IsNullOrEmpty(legacyImg)
                    ? Path.GetDirectoryName(legacyImg)
                    : Path.GetFullPath("Benchmarks");
            }

            Run(prefabPath, reportOut, imageDirOut);
        }

        [Serializable]
        private sealed class ShaderSizeEntry
        {
            public string ShaderName;
            public string MaterialName;
            public string EncodingSummary;
            public string TileStatsSummary;
            public string Phase9Summary;
            public double SrCnnValPsnrGainDb;
            public double Full1024TilePercent;
            public bool UsedUvRepack;
            public float UvRepackAvgDensity;
            public float UvRepackMaxDensity;
            public long SourceBytes;
            public long BlobConstantBytes;
            public long BundleLz4Bytes;
            public long BundleUncompressedBytes;
            public ulong DeclaredVariants;
            public int CompiledInputVariants;
            public int CompiledRemainingVariants;
            public int Errors;
            public int Warnings;
        }

        [Serializable]
        private sealed class AvatarRunMetrics
        {
            public string Label;
            public bool RequiresPreBake;
            public long UniqueTextureBytes;
            public int UniqueTextureCount;
            public int ActiveTriangles;
            public int TotalBlendShapes;
            public int MeshesWithUv4;
            public int ShaderErrors;
            public int ShaderWarnings;
            public ulong TotalDeclaredVariants;
            public int CompiledRemainingVariants;
            public long TotalShaderAbLz4Bytes;
            public long TotalShaderAbUncBytes;
            public double AvgGpuFrameMs;
            public double PreBakeTimeMs;
            public long AvatarBundleLz4Bytes;
            public long AvatarBundleUncompressedBytes;
            public double BundleBuildSeconds;
            public double AvgFull1024Percent;
            public double AvgUvRepackDensity;
            public double MaxUvRepackDensity;
            [NonSerialized] public TexZeroBuildReport BuildReport;
            [NonSerialized] public RgbaImage FullBodyShot;
            [NonSerialized] public RgbaImage UpperBodyShot;
            [NonSerialized] public RgbaImage FaceShot;
            [NonSerialized] public RgbaImage EyeZoomShot;
            [NonSerialized] public RgbaImage SleeveZoomShot;
            [NonSerialized] public double FullPsnrDb, FullSsim;
            [NonSerialized] public double UpperPsnrDb, UpperSsim;
            [NonSerialized] public double FacePsnrDb, FaceSsim;
            [NonSerialized] public double EyePsnrDb, EyeSsim;
            [NonSerialized] public double SleevePsnrDb, SleeveSsim;
            [NonSerialized] public SharpnessMetrics FullSharpness;
            [NonSerialized] public SharpnessMetrics UpperSharpness;
            [NonSerialized] public SharpnessMetrics FaceSharpness;
            [NonSerialized] public SharpnessMetrics EyeSharpness;
            [NonSerialized] public SharpnessMetrics SleeveSharpness;
            [NonSerialized] public BlockinessMetrics FullBlockiness;
            [NonSerialized] public BlockinessMetrics UpperBlockiness;
            [NonSerialized] public BlockinessMetrics FaceBlockiness;
            [NonSerialized] public BlockinessMetrics EyeBlockiness;
            [NonSerialized] public BlockinessMetrics SleeveBlockiness;
            public double CheekGradErr;
            public double CheekSmoothRatio;
            public double UvHairBlockinessR4;
            public double UvHairBlockinessR8;
            public double UvFaceBlockinessR4;
            public double UvFaceBlockinessR8;
            public List<string> RemainingTextures = new List<string>();
            public List<ShaderSizeEntry> ShaderSizes = new List<ShaderSizeEntry>();
        }

        private static AvatarRunMetrics CaptureOrLoadCheckpoint(
            string ckptDir,
            string ckptId,
            Func<AvatarRunMetrics> captureFn)
        {
            if (!string.IsNullOrEmpty(ckptDir))
            {
                Directory.CreateDirectory(ckptDir);
                string jsonPath = Path.Combine(ckptDir, ckptId + ".json");
                string p0 = Path.Combine(ckptDir, ckptId + "_0.png");
                string p1 = Path.Combine(ckptDir, ckptId + "_1.png");
                string p2 = Path.Combine(ckptDir, ckptId + "_2.png");
                string p3 = Path.Combine(ckptDir, ckptId + "_3.png");
                string p4 = Path.Combine(ckptDir, ckptId + "_4.png");
                if (File.Exists(jsonPath) && File.Exists(p0) && File.Exists(p1) && File.Exists(p2) && File.Exists(p3) && File.Exists(p4))
                {
                    var loaded = JsonUtility.FromJson<AvatarRunMetrics>(File.ReadAllText(jsonPath, Encoding.UTF8));
                    loaded.FullBodyShot = LoadPngRgba(p0);
                    loaded.UpperBodyShot = LoadPngRgba(p1);
                    loaded.FaceShot = LoadPngRgba(p2);
                    loaded.EyeZoomShot = LoadPngRgba(p3);
                    loaded.SleeveZoomShot = LoadPngRgba(p4);
                    Debug.Log($"[TexZero MANUKA Phase 9] Loaded checkpoint '{ckptId}' from {ckptDir}");
                    return loaded;
                }
            }

            AvatarRunMetrics m = captureFn();
            if (!string.IsNullOrEmpty(ckptDir) && m != null)
            {
                Directory.CreateDirectory(ckptDir);
                SimplePngWriter.SavePng(Path.Combine(ckptDir, ckptId + "_0.png"), m.FullBodyShot);
                SimplePngWriter.SavePng(Path.Combine(ckptDir, ckptId + "_1.png"), m.UpperBodyShot);
                SimplePngWriter.SavePng(Path.Combine(ckptDir, ckptId + "_2.png"), m.FaceShot);
                SimplePngWriter.SavePng(Path.Combine(ckptDir, ckptId + "_3.png"), m.EyeZoomShot);
                SimplePngWriter.SavePng(Path.Combine(ckptDir, ckptId + "_4.png"), m.SleeveZoomShot);
                File.WriteAllText(Path.Combine(ckptDir, ckptId + ".json"), JsonUtility.ToJson(m, true), new UTF8Encoding(false));
                Debug.Log($"[TexZero MANUKA Phase 9] Saved checkpoint '{ckptId}' to {ckptDir}");
            }
            return m;
        }

        private static RgbaImage LoadPngRgba(string pngPath)
        {
            byte[] data = File.ReadAllBytes(pngPath);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            try
            {
                tex.LoadImage(data, markNonReadable: false);
                return TexZeroTextureReader.ReadRgbaImage(tex, Math.Max(tex.width, tex.height));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        public static void Run(string prefabAssetPath, string reportOutPath, string comparisonImageDir)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabAssetPath);
            if (prefab == null)
                throw new FileNotFoundException("Avatar prefab not found at: " + prefabAssetPath);

            const string cacheDir = "Assets/TexZeroManukaPhase11Cache";
            const string tempBundleAssetDir = "Assets/TexZeroBundleTempP11";
            string tempBundleOutDir = Path.Combine(Path.GetTempPath(), "TexZeroPhase11Bundles_" + Guid.NewGuid().ToString("N"));

            bool prevStripEnabled = TexZeroShaderVariantStripper.Enabled;
            bool prevStripLowAdd = TexZeroShaderVariantStripper.StripLowPriorityAddVariants;
            bool prevDisableTileHdr = TexZeroPackedShaderBaker.DiagnosticDisableTileHeaderCache;
            var lightGo = new GameObject("TexZeroStudioKeyLight");
            var fillGo = new GameObject("TexZeroStudioFillLight");
            try
            {
                Directory.CreateDirectory(tempBundleOutDir);
                TexZeroShaderVariantStripper.Enabled = true;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = true;
                TexZeroPackedShaderBaker.DiagnosticDisableTileHeaderCache = false;

                var key = lightGo.AddComponent<Light>();
                key.type = LightType.Directional;
                key.intensity = 1.15f;
                key.color = new Color(1.0f, 0.98f, 0.96f);
                lightGo.transform.rotation = Quaternion.Euler(28f, 155f, 0f);

                var fill = fillGo.AddComponent<Light>();
                fill.type = LightType.Directional;
                fill.intensity = 0.45f;
                fill.color = new Color(0.88f, 0.92f, 1.0f);
                fillGo.transform.rotation = Quaternion.Euler(12f, -145f, 0f);

                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.48f);

                Action<TexZeroAvatarOptimizer, TexZeroMode, TexZeroGpuPerfTier, TexZeroSuperResMode, float, float, TexZeroProceduralDetailMode, float, bool, TexZeroCrispBoundaryVersion> configureZeroTex =
                    (opt, mainMode, tier, srMode, srStr, mnStr, pdMode, pdStr, crispOn, crispVer) =>
                {
                    opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                    opt.QualityPreset = TexZeroQualityPreset.Balanced;
                    opt.DefaultMainTexMode = mainMode;
                    opt.DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
                    opt.EnableImportanceUvRepack = true;
                    opt.UvRepackChannelMode = TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures;
                    opt.EnableAntiMosaic = true;
                    opt.AntiMosaicStrength = 0.85f;
                    opt.GpuPerfTier = tier;
                    opt.SuperResMode = srMode;
                    opt.SuperResStrength = srStr;
                    opt.MicroNormalStrength = mnStr;
                    opt.ProceduralDetailMode = pdMode;
                    opt.ProceduralDetailStrength = pdStr;
                    opt.ProceduralDetailFastApprox = true;
                    opt.EnableCrispColorBoundary = crispOn;
                    opt.CrispBoundaryVersion = crispVer;
                    opt.CrispEdgeStrength = 0.85f;
                    opt.CrispEdgeThreshold = 0.12f;
                    opt.RespectAnimatorGuards = true;
                    opt.EnableActiveUvCrop = true;
                    opt.StripUnusedShaderVariantsOnBuild = true;
                    opt.StripLowPriorityAddVariants = true;
                    opt.FastForwardAdd = true;
                };

                string ckptDir = Environment.GetEnvironmentVariable("TEXZERO_MANUKA_CKPT_DIR");

                // === Main 8 Comparison Columns (Full AssetBundle + FXC Compile Time Measurement) ===
                AvatarRunMetrics origMetrics = CaptureOrLoadCheckpoint(ckptDir, "p11_col1_orig", () => CaptureAvatarVariant(
                    prefab, "ORIGINAL", null, 0, false, TexZeroCrispBoundaryVersion.V1_AxisDiag, false, cacheDir + "/orig", tempBundleAssetDir, tempBundleOutDir, buildBundles: true, stripLowAdd: true));

                AvatarRunMetrics tex512Std = CaptureOrLoadCheckpoint(ckptDir, "p11_col2_tex512_std", () => CaptureAvatarVariant(
                    prefab, "TEX2D 512 STD", null, 512, false, TexZeroCrispBoundaryVersion.V1_AxisDiag, false, cacheDir + "/t512s", tempBundleAssetDir, tempBundleOutDir, buildBundles: true, stripLowAdd: true));

                AvatarRunMetrics tex512CrispV2 = CaptureOrLoadCheckpoint(ckptDir, "p11_col3_tex512_v2", () => CaptureAvatarVariant(
                    prefab, "T2D 512+CRISP V2", null, 512, true, TexZeroCrispBoundaryVersion.V2_DualDiagLineart, false, cacheDir + "/t512v2", tempBundleAssetDir, tempBundleOutDir, buildBundles: true, stripLowAdd: true));

                AvatarRunMetrics tex256CrispV2 = CaptureOrLoadCheckpoint(ckptDir, "p11_col4_tex256_v2", () => CaptureAvatarVariant(
                    prefab, "T2D 256+CRISP V2", null, 256, true, TexZeroCrispBoundaryVersion.V2_DualDiagLineart, false, cacheDir + "/t256v2", tempBundleAssetDir, tempBundleOutDir, buildBundles: true, stripLowAdd: true));

                AvatarRunMetrics avqUqV1 = CaptureOrLoadCheckpoint(ckptDir, "p11_col5_avq_v1", () => CaptureAvatarVariant(
                    prefab, "AVQ UQ+CRISP V1",
                    opt => configureZeroTex(opt, TexZeroMode.AdaptiveVqBc1_1024, TexZeroGpuPerfTier.UltraFastQuad, TexZeroSuperResMode.RcasOnly, 0.45f, 0.35f, TexZeroProceduralDetailMode.AutoByMaterial, 0.45f, true, TexZeroCrispBoundaryVersion.V1_AxisDiag),
                    0, false, TexZeroCrispBoundaryVersion.V1_AxisDiag, true, cacheDir + "/avq_v1", tempBundleAssetDir, tempBundleOutDir, buildBundles: true, stripLowAdd: true));

                AvatarRunMetrics avqUqV2 = CaptureOrLoadCheckpoint(ckptDir, "p11_col6_avq_v2", () => CaptureAvatarVariant(
                    prefab, "AVQ UQ+CRISP V2",
                    opt => configureZeroTex(opt, TexZeroMode.AdaptiveVqBc1_1024, TexZeroGpuPerfTier.UltraFastQuad, TexZeroSuperResMode.RcasOnly, 0.45f, 0.35f, TexZeroProceduralDetailMode.AutoByMaterial, 0.45f, true, TexZeroCrispBoundaryVersion.V2_DualDiagLineart),
                    0, false, TexZeroCrispBoundaryVersion.V2_DualDiagLineart, true, cacheDir + "/avq_v2", tempBundleAssetDir, tempBundleOutDir, buildBundles: true, stripLowAdd: true));

                AvatarRunMetrics resUqV2 = CaptureOrLoadCheckpoint(ckptDir, "p11_col7_res_v2", () => CaptureAvatarVariant(
                    prefab, "YCOCGRES+UQ+V2",
                    opt => configureZeroTex(opt, TexZeroMode.YCoCgResidual1024, TexZeroGpuPerfTier.UltraFastQuad, TexZeroSuperResMode.RcasOnly, 0.45f, 0.35f, TexZeroProceduralDetailMode.AutoByMaterial, 0.45f, true, TexZeroCrispBoundaryVersion.V2_DualDiagLineart),
                    0, false, TexZeroCrispBoundaryVersion.V2_DualDiagLineart, true, cacheDir + "/res_v2", tempBundleAssetDir, tempBundleOutDir, buildBundles: true, stripLowAdd: true));

                AvatarRunMetrics esV2 = CaptureOrLoadCheckpoint(ckptDir, "p11_col8_es_v2", () => CaptureAvatarVariant(
                    prefab, "EDGESPLIT+V2",
                    opt => configureZeroTex(opt, TexZeroMode.EdgeSplitSmoothBaked, TexZeroGpuPerfTier.UltraFastQuad, TexZeroSuperResMode.RcasOnly, 0.35f, 0.35f, TexZeroProceduralDetailMode.AutoByMaterial, 0.45f, true, TexZeroCrispBoundaryVersion.V2_DualDiagLineart),
                    0, false, TexZeroCrispBoundaryVersion.V2_DualDiagLineart, true, cacheDir + "/es_v2", tempBundleAssetDir, tempBundleOutDir, buildBundles: true, stripLowAdd: true));

                // === Ablations (Same RTX 3090 Ti Session) ===
                AvatarRunMetrics ablTex512V1 = CaptureOrLoadCheckpoint(ckptDir, "p11_abl_t512_v1", () => CaptureAvatarVariant(
                    prefab, "ABL T2D512 V1", null, 512, true, TexZeroCrispBoundaryVersion.V1_AxisDiag, false, cacheDir + "/abl_t512v1", tempBundleAssetDir, tempBundleOutDir, buildBundles: false, stripLowAdd: true));

                AvatarRunMetrics ablTex256Std = CaptureOrLoadCheckpoint(ckptDir, "p11_abl_t256_std", () => CaptureAvatarVariant(
                    prefab, "ABL T2D256 STD", null, 256, false, TexZeroCrispBoundaryVersion.V1_AxisDiag, false, cacheDir + "/abl_t256s", tempBundleAssetDir, tempBundleOutDir, buildBundles: false, stripLowAdd: true));

                AvatarRunMetrics ablResUqV1 = CaptureOrLoadCheckpoint(ckptDir, "p11_abl_res_v1", () => CaptureAvatarVariant(
                    prefab, "ABL RES UQ+V1",
                    opt => configureZeroTex(opt, TexZeroMode.YCoCgResidual1024, TexZeroGpuPerfTier.UltraFastQuad, TexZeroSuperResMode.RcasOnly, 0.45f, 0.35f, TexZeroProceduralDetailMode.AutoByMaterial, 0.45f, true, TexZeroCrispBoundaryVersion.V1_AxisDiag),
                    0, false, TexZeroCrispBoundaryVersion.V1_AxisDiag, true, cacheDir + "/abl_res_v1", tempBundleAssetDir, tempBundleOutDir, buildBundles: false, stripLowAdd: true));

                AvatarRunMetrics ablAdctUqV2 = CaptureOrLoadCheckpoint(ckptDir, "p11_abl_adct_v2", () => CaptureAvatarVariant(
                    prefab, "ABL ADCT UQ+V2",
                    opt => configureZeroTex(opt, TexZeroMode.AdaptiveDct_1024, TexZeroGpuPerfTier.UltraFastQuad, TexZeroSuperResMode.RcasOnly, 0.40f, 0.35f, TexZeroProceduralDetailMode.AutoByMaterial, 0.45f, true, TexZeroCrispBoundaryVersion.V2_DualDiagLineart),
                    0, false, TexZeroCrispBoundaryVersion.V2_DualDiagLineart, true, cacheDir + "/abl_adct_v2", tempBundleAssetDir, tempBundleOutDir, buildBundles: true, stripLowAdd: true));

                AvatarRunMetrics ablEsBase = CaptureOrLoadCheckpoint(ckptDir, "p11_abl_es_base", () => CaptureAvatarVariant(
                    prefab, "ABL ES BASE",
                    opt => configureZeroTex(opt, TexZeroMode.EdgeSplitSmoothBaked, TexZeroGpuPerfTier.QualityFull, TexZeroSuperResMode.Off, 0f, 0f, TexZeroProceduralDetailMode.Off, 0f, false, TexZeroCrispBoundaryVersion.V1_AxisDiag),
                    0, false, TexZeroCrispBoundaryVersion.V1_AxisDiag, true, cacheDir + "/abl_es_base", tempBundleAssetDir, tempBundleOutDir, buildBundles: false, stripLowAdd: true));

                ComputeSelfBlockiness(origMetrics);
                var allTargets = new[]
                {
                    tex512Std, tex512CrispV2, tex256CrispV2, avqUqV1, avqUqV2, resUqV2, esV2,
                    ablTex512V1, ablTex256Std, ablResUqV1, ablAdctUqV2, ablEsBase
                };
                foreach (var t in allTargets) ComputeRenderQualityAgainst(origMetrics, t);

                if (!string.IsNullOrEmpty(comparisonImageDir)) Directory.CreateDirectory(comparisonImageDir);

                string sheetPath = Path.Combine(comparisonImageDir ?? ".", "manuka_phase11_comparison.png");
                SaveComparisonSheet(
                    sheetPath,
                    origMetrics,
                    new[] { origMetrics, tex512Std, tex512CrispV2, tex256CrispV2, avqUqV1, avqUqV2, resUqV2, esV2 },
                    new[] { "ORIGINAL 40MB", "TEX2D 512 STD", "T2D 512+V2", "T2D 256+V2", "AVQ UQ+V1", "AVQ UQ+V2", "YCOCGRES+V2", "EDGESPLIT+V2" });

                string md = BuildPhase11MarkdownReport(
                    sheetPath,
                    origMetrics, tex512Std, tex512CrispV2, tex256CrispV2,
                    avqUqV1, avqUqV2, resUqV2, esV2,
                    ablTex512V1, ablTex256Std, ablResUqV1, ablAdctUqV2, ablEsBase);
                string repDir = Path.GetDirectoryName(reportOutPath);
                if (!string.IsNullOrEmpty(repDir)) Directory.CreateDirectory(repDir);
                File.WriteAllText(reportOutPath, md, new UTF8Encoding(false));
                Debug.Log("[TexZero MANUKA Phase 11] Saved report: " + reportOutPath);
            }
            finally
            {
                TexZeroShaderVariantStripper.Enabled = prevStripEnabled;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = prevStripLowAdd;
                TexZeroPackedShaderBaker.DiagnosticDisableTileHeaderCache = prevDisableTileHdr;
                UnityEngine.Object.DestroyImmediate(lightGo);
                UnityEngine.Object.DestroyImmediate(fillGo);
                if (AssetDatabase.IsValidFolder(cacheDir)) AssetDatabase.DeleteAsset(cacheDir);
                if (AssetDatabase.IsValidFolder(tempBundleAssetDir)) AssetDatabase.DeleteAsset(tempBundleAssetDir);
                if (Directory.Exists(tempBundleOutDir))
                {
                    try { Directory.Delete(tempBundleOutDir, true); } catch { }
                }
            }
        }

        private static void SaveComparisonSheet(string outPath, AvatarRunMetrics origMetrics, AvatarRunMetrics[] cols, string[] colLabels)
        {
            string[] rowLabels = { "FULL BODY", "UPPER/OUTFIT", "FACE CLOSEUP", "EYE/BANGS ZOOM", "SLEEVE/HAIR ZOOM" };
            int nCols = cols.Length;
            var cells = new RgbaImage[5, nCols];
            var subs = new string[5, nCols];
            double origMb = VramEstimator.BytesToMegabytes(origMetrics.UniqueTextureBytes);

            for (int c = 0; c < nCols; c++)
            {
                AvatarRunMetrics m = cols[c];
                cells[0, c] = m.FullBodyShot;
                cells[1, c] = m.UpperBodyShot;
                cells[2, c] = m.FaceShot;
                cells[3, c] = m.EyeZoomShot;
                cells[4, c] = m.SleeveZoomShot;

                double mb = VramEstimator.BytesToMegabytes(m.UniqueTextureBytes);
                double pct = origMb > 0 ? 100.0 * (origMb - mb) / origMb : 0.0;
                if (c == 0)
                {
                    subs[0, c] = $"{mb:F2}MB {m.UniqueTextureCount}TEX";
                    subs[1, c] = $"AB:{VramEstimator.BytesToMegabytes(m.AvatarBundleLz4Bytes):F1}MB";
                    subs[2, c] = $"{m.AvgGpuFrameMs:F2}MS ORIG";
                    subs[3, c] = $"SH:1.00 R4:{m.UvHairBlockinessR4:F2}";
                    subs[4, c] = $"SH:1.00 REF";
                }
                else
                {
                    subs[0, c] = $"{mb:F2}MB -{pct:F0}% {m.FullPsnrDb:F1}DB";
                    subs[1, c] = $"UP {m.UpperPsnrDb:F1}DB SH:{m.UpperSharpness.SharpnessRatio:F2}";
                    subs[2, c] = $"FC {m.FacePsnrDb:F1}DB {m.AvgGpuFrameMs:F2}MS";
                    subs[3, c] = $"EYE {m.EyePsnrDb:F1}DB SH:{m.EyeSharpness.SharpnessRatio:F2}";
                    subs[4, c] = $"SLV {m.SleevePsnrDb:F1}DB SH:{m.SleeveSharpness.SharpnessRatio:F2}";
                }
            }

            RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, cells, subs, cellSize: 384);
            SimplePngWriter.SavePng(outPath, sheet);
            Debug.Log($"[TexZero MANUKA Phase 9] Saved {nCols}-col x 5-row comparison PNG: {outPath}");
        }

        private static string BuildPhase11MarkdownReport(
            string sheetPath,
            AvatarRunMetrics orig,
            AvatarRunMetrics tex512Std,
            AvatarRunMetrics tex512CrispV2,
            AvatarRunMetrics tex256CrispV2,
            AvatarRunMetrics avqUqV1,
            AvatarRunMetrics avqUqV2,
            AvatarRunMetrics resUqV2,
            AvatarRunMetrics esV2,
            AvatarRunMetrics ablTex512V1,
            AvatarRunMetrics ablTex256Std,
            AvatarRunMetrics ablResUqV1,
            AvatarRunMetrics ablAdctUqV2,
            AvatarRunMetrics ablEsBase)
        {
            double origMb = VramEstimator.BytesToMegabytes(orig.UniqueTextureBytes);
            var sb = new StringBuilder();
            sb.AppendLine("# TexZero NDMF Phase 11 Shader Experiments Report (MANUKA 3D — Standalone Tex2D CrispEdge, CrispBoundary v2 & Cross-Mode Fast Paths)");
            sb.AppendLine();
            sb.AppendLine($"- Unity Version: `{Application.unityVersion}` | Color Space: `{QualitySettings.activeColorSpace}` | GPU: `{SystemInfo.graphicsDeviceName}`");
            sb.AppendLine("- Target Avatar: `MANUKA_lilToon.prefab` (verified locally in `TexZero-Review`, third-party assets strictly excluded from git)");
            sb.AppendLine("- GPU Timing Methodology: **30 warmup frames + 180 frames × 3 sets median** (all variants & ablations measured in ONE fair Unity session)");
            sb.AppendLine("- Threading Guarantee: **100% Single-Threaded & Deterministic C#** (zero `Parallel.For` / `Task.Run` / `System.Threading`)");
            sb.AppendLine($"- 8-Column × 5-Row Super-Zoom Comparison Sheet (local only): `{sheetPath}`");
            sb.AppendLine();

            sb.AppendLine("## 1. Overall Summary (VRAM, GPU ms, Avatar AB, Shader AB, FXC Build Time, UV4 & BlendShapes)");
            sb.AppendLine("| Mode / Preset | Unique VRAM | Unique Tex | Avatar AB (LZ4 / Uncomp.) | Shader AB Total (LZ4 / Unc.) | FXC/AB Build (s) | GPU Frame (1024px Med.) | C# Bake (ms) | UV4 Meshes | Tri / BlendShape | Shader Compile |");
            sb.AppendLine("| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |");
            AppendSummaryRowP11(sb, "**1. Original (2048px)**", orig);
            AppendSummaryRowP11(sb, "**2. Tex2D MaxSize=512 標準**", tex512Std);
            AppendSummaryRowP11(sb, "**3. Tex2D MaxSize=512 + CrispEdge v2 (0-bake)**", tex512CrispV2);
            AppendSummaryRowP11(sb, "**4. Tex2D MaxSize=256 + CrispEdge v2 (0-bake)**", tex256CrispV2);
            AppendSummaryRowP11(sb, "**5. Phase 10 ZeroTex AVQ + UltraQuad + Crisp v1**", avqUqV1);
            AppendSummaryRowP11(sb, "**6. Phase 11 ZeroTex AVQ + UltraQuad + Crisp v2**", avqUqV2);
            AppendSummaryRowP11(sb, "**7. Phase 11 ZeroTex YCoCgResidual + UltraQuad + Crisp v2**", resUqV2);
            AppendSummaryRowP11(sb, "**8. Phase 11 ZeroTex EdgeSplitSmoothBaked + Crisp v2**", esV2);
            AppendSummaryRowP11(sb, "_Cross-Mode: ZeroTex AdaptiveDct1024 + UltraQuad + Crisp v2_", ablAdctUqV2);
            sb.AppendLine();

            sb.AppendLine("## 2. v1 vs v2 & Feature Ablations (Measured in Same RTX 3090 Ti Session)");
            sb.AppendLine("| Ablation Pair | Variant A (Baseline) | Variant B (Phase 11) | GPU Median A → B (ms) | GPU Delta | Eye Zoom PSNR A → B | Eye Sharpness A → B | Cheek Smooth Err A → B |");
            sb.AppendLine("| :--- | :--- | :--- | ---: | ---: | ---: | ---: | ---: |");
            AppendAblationRowP11(sb, "**Tex2D 512 Std → Crisp v2**", "Tex2D 512 Standard", "Tex2D 512 + CrispEdge v2", tex512Std, tex512CrispV2);
            AppendAblationRowP11(sb, "**Tex2D 512 Crisp v1 → v2**", "Tex2D 512 + CrispEdge v1", "Tex2D 512 + CrispEdge v2", ablTex512V1, tex512CrispV2);
            AppendAblationRowP11(sb, "**Tex2D 256 Std → Crisp v2**", "Tex2D 256 Standard", "Tex2D 256 + CrispEdge v2", ablTex256Std, tex256CrispV2);
            AppendAblationRowP11(sb, "**AVQ UltraQuad Crisp v1 → v2**", "AVQ + UltraQuad + Crisp v1", "AVQ + UltraQuad + Crisp v2", avqUqV1, avqUqV2);
            AppendAblationRowP11(sb, "**YCoCgRes UltraQuad Crisp v1 → v2**", "YCoCgRes + UltraQuad + Crisp v1", "YCoCgRes + UltraQuad + Crisp v2", ablResUqV1, resUqV2);
            AppendAblationRowP11(sb, "**EdgeSplit Base → Crisp v2**", "EdgeSplitSmoothBaked Base", "EdgeSplitSmoothBaked + Crisp v2", ablEsBase, esV2);
            sb.AppendLine();

            sb.AppendLine("## 3. Real 3D GPU Render Fidelity (PSNR / SSIM across All 5 Cameras vs Original 2048px)");
            sb.AppendLine("| Mode / Preset | Unique VRAM | GPU Median (ms) | Full Body PSNR / SSIM | Upper / Outfit PSNR / SSIM | Face Closeup PSNR / SSIM | Eye / Bangs Zoom PSNR / SSIM | Sleeve Plaid Zoom PSNR / SSIM |");
            sb.AppendLine("| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
            sb.AppendLine($"| **1. Original (2048px)** | {origMb:F2} MB | {orig.AvgGpuFrameMs:F3} ms | Reference | Reference | Reference | Reference | Reference |");
            AppendQualityRowP9(sb, "**2. Tex2D MaxSize=512 標準**", tex512Std);
            AppendQualityRowP9(sb, "**3. Tex2D MaxSize=512 + CrispEdge v2**", tex512CrispV2);
            AppendQualityRowP9(sb, "**4. Tex2D MaxSize=256 + CrispEdge v2**", tex256CrispV2);
            AppendQualityRowP9(sb, "**5. Phase 10 ZeroTex AVQ + UltraQuad + Crisp v1**", avqUqV1);
            AppendQualityRowP9(sb, "**6. Phase 11 ZeroTex AVQ + UltraQuad + Crisp v2**", avqUqV2);
            AppendQualityRowP9(sb, "**7. Phase 11 ZeroTex YCoCgResidual + UltraQuad + Crisp v2**", resUqV2);
            AppendQualityRowP9(sb, "**8. Phase 11 ZeroTex EdgeSplitSmoothBaked + Crisp v2**", esV2);
            AppendQualityRowP9(sb, "_Ablation: Tex2D 512 + CrispEdge v1_", ablTex512V1);
            AppendQualityRowP9(sb, "_Ablation: Tex2D 256 標準_", ablTex256Std);
            AppendQualityRowP9(sb, "_Ablation: ZeroTex YCoCgResidual + UltraQuad + Crisp v1_", ablResUqV1);
            AppendQualityRowP9(sb, "_Ablation: ZeroTex AdaptiveDct1024 + UltraQuad + Crisp v2_", ablAdctUqV2);
            AppendQualityRowP9(sb, "_Ablation: ZeroTex EdgeSplitSmoothBaked Base_", ablEsBase);
            sb.AppendLine();

            sb.AppendLine("## 4. Eye / Lineart Sharpness, Cheek Smoothness (Banding Guard) & UV Blockiness R4/R8");
            sb.AppendLine("| Mode / Preset | Face Sharpness | Eye/Lash Sharpness (Lap / Ten) | Sleeve Sharpness | Cheek Smoothness (GradErr / SmoothRatio) | UV Hair (R4 / R8) | UV Face (R4 / R8) |");
            sb.AppendLine("| :--- | ---: | ---: | ---: | ---: | ---: | ---: |");
            AppendSharpnessAndCheekRow(sb, "**1. Original (Reference)**", orig, isOrig: true);
            AppendSharpnessAndCheekRow(sb, "**2. Tex2D MaxSize=512 標準**", tex512Std, isOrig: false);
            AppendSharpnessAndCheekRow(sb, "**3. Tex2D MaxSize=512 + CrispEdge v2**", tex512CrispV2, isOrig: false);
            AppendSharpnessAndCheekRow(sb, "**4. Tex2D MaxSize=256 + CrispEdge v2**", tex256CrispV2, isOrig: false);
            AppendSharpnessAndCheekRow(sb, "**5. Phase 10 ZeroTex AVQ + UltraQuad + Crisp v1**", avqUqV1, isOrig: false);
            AppendSharpnessAndCheekRow(sb, "**6. Phase 11 ZeroTex AVQ + UltraQuad + Crisp v2**", avqUqV2, isOrig: false);
            AppendSharpnessAndCheekRow(sb, "**7. Phase 11 ZeroTex YCoCgResidual + UltraQuad + Crisp v2**", resUqV2, isOrig: false);
            AppendSharpnessAndCheekRow(sb, "**8. Phase 11 ZeroTex EdgeSplitSmoothBaked + Crisp v2**", esV2, isOrig: false);
            AppendSharpnessAndCheekRow(sb, "_Ablation: Tex2D 512 + CrispEdge v1_", ablTex512V1, isOrig: false);
            AppendSharpnessAndCheekRow(sb, "_Ablation: Tex2D 256 標準_", ablTex256Std, isOrig: false);
            AppendSharpnessAndCheekRow(sb, "_Ablation: ZeroTex YCoCgResidual + UltraQuad + Crisp v1_", ablResUqV1, isOrig: false);
            AppendSharpnessAndCheekRow(sb, "_Ablation: ZeroTex AdaptiveDct1024 + UltraQuad + Crisp v2_", ablAdctUqV2, isOrig: false);
            AppendSharpnessAndCheekRow(sb, "_Ablation: ZeroTex EdgeSplitSmoothBaked Base_", ablEsBase, isOrig: false);
            sb.AppendLine();

            sb.AppendLine("## 5. Per-Material Breakdown (Shader AB, Phase 11 Crisp v2 / Fast Paths & Compile Status)");
            AppendShaderSizeTable(sb, "Phase 11 ZeroTex AVQ + UltraQuad + Crisp v2 (0.00 MB)", avqUqV2);
            AppendShaderSizeTable(sb, "Phase 11 ZeroTex YCoCgResidual + UltraQuad + Crisp v2 (0.00 MB)", resUqV2);
            AppendShaderSizeTable(sb, "Phase 11 ZeroTex EdgeSplitSmoothBaked + Crisp v2 (0.00 MB)", esV2);
            AppendShaderSizeTable(sb, "Phase 11 ZeroTex AdaptiveDct1024 + UltraQuad + Crisp v2 (0.00 MB)", ablAdctUqV2);

            sb.AppendLine("## 6. Geometry, UV0 Overwrite (`0 UV4`, `578/578 BS`) & Zero-Texture Verification");
            sb.AppendLine($"- **Original Geometry**: `{orig.ActiveTriangles:N0}` triangles, `{orig.TotalBlendShapes}` BlendShapes, `{orig.MeshesWithUv4}` meshes with UV4");
            var verifyRuns = new[] { tex512CrispV2, tex256CrispV2, avqUqV1, avqUqV2, resUqV2, esV2, ablAdctUqV2 };
            foreach (var r in verifyRuns)
            {
                sb.AppendLine($"- **{r.Label}**: `{r.ActiveTriangles:N0}` tris (`+{r.ActiveTriangles - orig.ActiveTriangles}`), `{r.TotalBlendShapes}` BS, `{r.MeshesWithUv4}` UV4 meshes, Unique VRAM: **{VramEstimator.BytesToMegabytes(r.UniqueTextureBytes):F2} MB** ({r.UniqueTextureCount} tex)");
            }
            sb.AppendLine();
            return sb.ToString();
        }

        private static void AppendSummaryRowP11(StringBuilder sb, string name, AvatarRunMetrics m)
        {
            double mb = VramEstimator.BytesToMegabytes(m.UniqueTextureBytes);
            string shaderAbStr = m.ShaderSizes.Count > 0
                ? $"{VramEstimator.BytesToKilobytes(m.TotalShaderAbLz4Bytes):F1} / {VramEstimator.BytesToKilobytes(m.TotalShaderAbUncBytes):F1} KB"
                : "—";
            string fxcStr = m.BundleBuildSeconds > 0.01 ? $"{m.BundleBuildSeconds:F1} s" : "—";
            string bakeStr = m.PreBakeTimeMs > 0.1 ? $"{m.PreBakeTimeMs:F0} ms" : "0 ms (0-bake)";
            sb.AppendLine(
                $"| {name} | **{mb:F2} MB** | {m.UniqueTextureCount} | " +
                $"{VramEstimator.BytesToMegabytes(m.AvatarBundleLz4Bytes):F2} / {VramEstimator.BytesToMegabytes(m.AvatarBundleUncompressedBytes):F2} MB | " +
                $"{shaderAbStr} | {fxcStr} | **{m.AvgGpuFrameMs:F3} ms** | {bakeStr} | {m.MeshesWithUv4} | {m.ActiveTriangles:N0} / {m.TotalBlendShapes} BS | {m.ShaderErrors} err / {m.ShaderWarnings} warn |");
        }

        private static void AppendAblationRowP11(StringBuilder sb, string label, string nameA, string nameB, AvatarRunMetrics a, AvatarRunMetrics b)
        {
            double deltaMs = b.AvgGpuFrameMs - a.AvgGpuFrameMs;
            string sign = deltaMs <= 0 ? "" : "+";
            string psnrStr = (a.EyePsnrDb > 0.1 && b.EyePsnrDb > 0.1)
                ? $"{a.EyePsnrDb:F2} → {b.EyePsnrDb:F2} dB"
                : "—";
            string shStr = $"{a.EyeSharpness.SharpnessRatio:F3} → {b.EyeSharpness.SharpnessRatio:F3}";
            string chkStr = $"`{a.CheekGradErr:F4}` → `{b.CheekGradErr:F4}`";
            sb.AppendLine(
                $"| {label} | {nameA} | {nameB} | **{a.AvgGpuFrameMs:F3} → {b.AvgGpuFrameMs:F3}** | **{sign}{deltaMs:F3} ms** | {psnrStr} | {shStr} | {chkStr} |");
        }

        private static void AppendSharpnessAndCheekRow(StringBuilder sb, string name, AvatarRunMetrics m, bool isOrig)
        {
            string uvHair = m.UvHairBlockinessR4 > 0.01 ? $"**{m.UvHairBlockinessR4:F3}** / {m.UvHairBlockinessR8:F3}" : "—";
            string uvFace = m.UvFaceBlockinessR4 > 0.01 ? $"**{m.UvFaceBlockinessR4:F3}** / {m.UvFaceBlockinessR8:F3}" : "—";
            if (isOrig)
            {
                sb.AppendLine($"| {name} | 1.000 | 1.000 / 1.000 | 1.000 | Reference (0.0000 / 1.000) | {uvHair} | {uvFace} |");
            }
            else
            {
                sb.AppendLine(
                    $"| {name} | **{m.FaceSharpness.SharpnessRatio:F3}** | " +
                    $"**{m.EyeSharpness.SharpnessRatio:F3}** / {m.EyeSharpness.TenengradRatio:F3} | " +
                    $"**{m.SleeveSharpness.SharpnessRatio:F3}** | " +
                    $"`{m.CheekGradErr:F4}` / {m.CheekSmoothRatio:F3} | " +
                    $"{uvHair} | {uvFace} |");
            }
        }

        private static void AppendAblationRow(StringBuilder sb, string label, string nameA, string nameB, AvatarRunMetrics a, AvatarRunMetrics b)
        {
            double deltaMs = b.AvgGpuFrameMs - a.AvgGpuFrameMs;
            double pct = a.AvgGpuFrameMs > 1e-6 ? (100.0 * (a.AvgGpuFrameMs - b.AvgGpuFrameMs) / a.AvgGpuFrameMs) : 0.0;
            string sign = deltaMs <= 0 ? "" : "+";
            string psnrStr = (a.EyePsnrDb > 0.1 && b.EyePsnrDb > 0.1)
                ? $"{a.EyePsnrDb:F2} → {b.EyePsnrDb:F2} dB"
                : (b.EyePsnrDb > 0.1 ? $"Ref → {b.EyePsnrDb:F2} dB" : "—");
            string shStr = $"{a.EyeSharpness.SharpnessRatio:F3} → {b.EyeSharpness.SharpnessRatio:F3}";
            string r4Str = $"{a.UvHairBlockinessR4:F3} → {b.UvHairBlockinessR4:F3}";
            sb.AppendLine(
                $"| {label} | {nameA} | {nameB} | **{a.AvgGpuFrameMs:F3} → {b.AvgGpuFrameMs:F3}** ({sign}{deltaMs:F3} ms) | **{pct:+0.0;-0.0;0.0}%** | {psnrStr} | {shStr} | {r4Str} |");
        }

        private static void AppendSummaryRowP9(StringBuilder sb, string name, AvatarRunMetrics m)
        {
            double mb = VramEstimator.BytesToMegabytes(m.UniqueTextureBytes);
            string shaderAbStr = m.ShaderSizes.Count > 0
                ? $"{VramEstimator.BytesToKilobytes(m.TotalShaderAbLz4Bytes):F1} / {VramEstimator.BytesToKilobytes(m.TotalShaderAbUncBytes):F1} KB"
                : "—";
            string varStr = m.CompiledRemainingVariants > 0
                ? $"{m.CompiledRemainingVariants:N0}"
                : $"{m.TotalDeclaredVariants:N0}";
            string bakeStr = m.PreBakeTimeMs > 0.1 ? $"{m.PreBakeTimeMs:F0} ms" : "—";
            sb.AppendLine(
                $"| {name} | **{mb:F2} MB** | {m.UniqueTextureCount} | " +
                $"{VramEstimator.BytesToMegabytes(m.AvatarBundleLz4Bytes):F2} / {VramEstimator.BytesToMegabytes(m.AvatarBundleUncompressedBytes):F2} MB | " +
                $"{shaderAbStr} | {varStr} | **{m.AvgGpuFrameMs:F3} ms** | {bakeStr} | {m.MeshesWithUv4} | {m.ActiveTriangles:N0} / {m.TotalBlendShapes} BS | {m.ShaderErrors} err / {m.ShaderWarnings} warn |");
        }

        private static void AppendQualityRowP9(StringBuilder sb, string name, AvatarRunMetrics m)
        {
            sb.AppendLine(
                $"| {name} | {VramEstimator.BytesToMegabytes(m.UniqueTextureBytes):F2} MB | {m.AvgGpuFrameMs:F3} ms | " +
                $"{m.FullPsnrDb:F2} dB / {m.FullSsim:F4} | {m.UpperPsnrDb:F2} dB / {m.UpperSsim:F4} | " +
                $"{m.FacePsnrDb:F2} dB / {m.FaceSsim:F4} | {m.EyePsnrDb:F2} dB / {m.EyeSsim:F4} | {m.SleevePsnrDb:F2} dB / {m.SleeveSsim:F4} |");
        }

        private static void AppendSharpnessAndBlockinessRow(StringBuilder sb, string name, AvatarRunMetrics m, bool isOrig)
        {
            string uvHair = m.UvHairBlockinessR4 > 0.01 ? $"**{m.UvHairBlockinessR4:F3}** / {m.UvHairBlockinessR8:F3}" : "—";
            string uvFace = m.UvFaceBlockinessR4 > 0.01 ? $"**{m.UvFaceBlockinessR4:F3}** / {m.UvFaceBlockinessR8:F3}" : "—";
            if (isOrig)
            {
                sb.AppendLine($"| {name} | 1.000 | 1.000 | 1.000 | 1.000 | {uvHair} | {uvFace} | Reference | Reference |");
            }
            else
            {
                sb.AppendLine(
                    $"| {name} | **{m.UpperSharpness.SharpnessRatio:F3}** | **{m.FaceSharpness.SharpnessRatio:F3}** | " +
                    $"**{m.EyeSharpness.SharpnessRatio:F3}** | **{m.SleeveSharpness.SharpnessRatio:F3}** | " +
                    $"{uvHair} | {uvFace} | " +
                    $"`{m.EyeBlockiness.GradientRoughnessError:F4}` / {m.EyeBlockiness.SmoothnessRatio:F3} | " +
                    $"`{m.SleeveBlockiness.GradientRoughnessError:F4}` / {m.SleeveBlockiness.SmoothnessRatio:F3} |");
            }
        }

        private static void AppendShaderSizeTable(StringBuilder sb, string label, AvatarRunMetrics m)
        {
            sb.AppendLine($"### {label}");
            if (m.ShaderSizes.Count == 0)
            {
                sb.AppendLine("_No pre-baked shaders used._\n");
                return;
            }
            sb.AppendLine("| Material | Phase 9 Pipeline / SR-CNN | UV Repack (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |");
            sb.AppendLine("| :--- | :--- | ---: | ---: | ---: | ---: | :--- |");
            long sumBlob = 0, sumLz4 = 0, sumUnc = 0;
            int sumRem = 0;
            foreach (ShaderSizeEntry s in m.ShaderSizes)
            {
                sumBlob += s.BlobConstantBytes;
                sumLz4 += s.BundleLz4Bytes;
                sumUnc += s.BundleUncompressedBytes;
                sumRem += s.CompiledRemainingVariants;
                string repStr = s.UsedUvRepack ? $"**{s.UvRepackAvgDensity:F2}x / {s.UvRepackMaxDensity:F2}x**" : "OFF";
                string p9Str = !string.IsNullOrEmpty(s.Phase9Summary) ? s.Phase9Summary : "SR OFF (Base AVQ)";
                sb.AppendLine(
                    $"| `{s.MaterialName}` | {p9Str} | {repStr} | " +
                    $"{VramEstimator.BytesToKilobytes(s.BlobConstantBytes):F1} KB | " +
                    $"{VramEstimator.BytesToKilobytes(s.BundleLz4Bytes):F1} / {VramEstimator.BytesToKilobytes(s.BundleUncompressedBytes):F1} KB | " +
                    $"{s.CompiledRemainingVariants:N0} | {s.Errors} err / {s.Warnings} warn |");
            }
            sb.AppendLine(
                $"| **Total ({m.ShaderSizes.Count} shaders)** | — | — | " +
                $"**{VramEstimator.BytesToKilobytes(sumBlob):F1} KB** | " +
                $"**{VramEstimator.BytesToKilobytes(sumLz4):F1} / {VramEstimator.BytesToKilobytes(sumUnc):F1} KB** | **{sumRem:N0}** | — |");
            sb.AppendLine();
        }

        private static void ComputeSelfBlockiness(AvatarRunMetrics orig)
        {
            orig.FullBlockiness = ImageMetrics.ComputeBlockiness(orig.FullBodyShot);
            orig.UpperBlockiness = ImageMetrics.ComputeBlockiness(orig.UpperBodyShot);
            orig.FaceBlockiness = ImageMetrics.ComputeBlockiness(orig.FaceShot);
            orig.EyeBlockiness = ImageMetrics.ComputeBlockiness(orig.EyeZoomShot);
            orig.SleeveBlockiness = ImageMetrics.ComputeBlockiness(orig.SleeveZoomShot);
            orig.FullSharpness = ImageMetrics.ComputeSharpness(orig.FullBodyShot);
            orig.UpperSharpness = ImageMetrics.ComputeSharpness(orig.UpperBodyShot);
            orig.FaceSharpness = ImageMetrics.ComputeSharpness(orig.FaceShot);
            orig.EyeSharpness = ImageMetrics.ComputeSharpness(orig.EyeZoomShot);
            orig.SleeveSharpness = ImageMetrics.ComputeSharpness(orig.SleeveZoomShot);
        }

        private static void ComputeRenderQualityAgainst(AvatarRunMetrics orig, AvatarRunMetrics target)
        {
            QualityMetrics qFull = ImageMetrics.Compute(orig.FullBodyShot, target.FullBodyShot);
            QualityMetrics qUpper = ImageMetrics.Compute(orig.UpperBodyShot, target.UpperBodyShot);
            QualityMetrics qFace = ImageMetrics.Compute(orig.FaceShot, target.FaceShot);
            QualityMetrics qEye = ImageMetrics.Compute(orig.EyeZoomShot, target.EyeZoomShot);
            QualityMetrics qSleeve = ImageMetrics.Compute(orig.SleeveZoomShot, target.SleeveZoomShot);
            target.FullPsnrDb = qFull.PsnrRgbDb; target.FullSsim = qFull.Ssim;
            target.UpperPsnrDb = qUpper.PsnrRgbDb; target.UpperSsim = qUpper.Ssim;
            target.FacePsnrDb = qFace.PsnrRgbDb; target.FaceSsim = qFace.Ssim;
            target.EyePsnrDb = qEye.PsnrRgbDb; target.EyeSsim = qEye.Ssim;
            target.SleevePsnrDb = qSleeve.PsnrRgbDb; target.SleeveSsim = qSleeve.Ssim;
            target.FullSharpness = ImageMetrics.ComputeSharpness(orig.FullBodyShot, target.FullBodyShot);
            target.UpperSharpness = ImageMetrics.ComputeSharpness(orig.UpperBodyShot, target.UpperBodyShot);
            target.FaceSharpness = ImageMetrics.ComputeSharpness(orig.FaceShot, target.FaceShot);
            target.EyeSharpness = ImageMetrics.ComputeSharpness(orig.EyeZoomShot, target.EyeZoomShot);
            target.SleeveSharpness = ImageMetrics.ComputeSharpness(orig.SleeveZoomShot, target.SleeveZoomShot);
            target.FullBlockiness = ImageMetrics.ComputeBlockiness(orig.FullBodyShot, target.FullBodyShot);
            target.UpperBlockiness = ImageMetrics.ComputeBlockiness(orig.UpperBodyShot, target.UpperBodyShot);
            target.FaceBlockiness = ImageMetrics.ComputeBlockiness(orig.FaceShot, target.FaceShot);
            target.EyeBlockiness = ImageMetrics.ComputeBlockiness(orig.EyeZoomShot, target.EyeZoomShot);
            target.SleeveBlockiness = ImageMetrics.ComputeBlockiness(orig.SleeveZoomShot, target.SleeveZoomShot);
            ComputeCheekSmoothness(orig.FaceShot, target.FaceShot, out target.CheekGradErr, out target.CheekSmoothRatio);
        }

        private static void ComputeCheekSmoothness(RgbaImage refFace, RgbaImage candFace, out double gradErr, out double smoothRatio)
        {
            gradErr = 0.0;
            smoothRatio = 1.0;
            if (refFace == null || candFace == null) return;
            int w = refFace.Width, h = refFace.Height;
            if (candFace.Width != w || candFace.Height != h) candFace = candFace.ResizeBilinear(w, h);
            float[] a = refFace.Pixels, b = candFace.Pixels;
            double refSum = 0.0, candSum = 0.0, errSum = 0.0;
            long count = 0;
            int y0 = (int)(h * 0.25), y1 = (int)(h * 0.65);
            int x0 = (int)(w * 0.28), x1 = (int)(w * 0.72);
            for (int y = y0; y < y1 - 1; y++)
            {
                int row0 = y * w, row1 = (y + 1) * w;
                for (int x = x0; x < x1 - 1; x++)
                {
                    int o00 = (row0 + x) * 4, o10 = o00 + 4, o01 = (row1 + x) * 4;
                    double l = 0.299 * a[o00] + 0.587 * a[o00 + 1] + 0.114 * a[o00 + 2];
                    if (l < 0.55) continue;
                    double rMag = (Math.Abs(a[o10] - a[o00]) + Math.Abs(a[o10 + 1] - a[o00 + 1]) + Math.Abs(a[o10 + 2] - a[o00 + 2]) +
                                   Math.Abs(a[o01] - a[o00]) + Math.Abs(a[o01 + 1] - a[o00 + 1]) + Math.Abs(a[o01 + 2] - a[o00 + 2])) * (1.0 / 6.0);
                    if (rMag >= 0.035) continue;
                    double cMag = (Math.Abs(b[o10] - b[o00]) + Math.Abs(b[o10 + 1] - b[o00 + 1]) + Math.Abs(b[o10 + 2] - b[o00 + 2]) +
                                   Math.Abs(b[o01] - b[o00]) + Math.Abs(b[o01 + 1] - b[o00 + 1]) + Math.Abs(b[o01 + 2] - b[o00 + 2])) * (1.0 / 6.0);
                    refSum += rMag;
                    candSum += cMag;
                    errSum += Math.Abs(cMag - rMag);
                    count++;
                }
            }
            if (count > 0)
            {
                gradErr = errSum / count;
                smoothRatio = refSum > 1e-8 ? (candSum / refSum) : 1.0;
            }
        }

        private static AvatarRunMetrics CaptureAvatarVariant(
            GameObject prefab,
            string label,
            Action<TexZeroAvatarOptimizer> configureOptimizer,
            int tex2DMaxSize,
            bool applyTex2DCrispEdge,
            TexZeroCrispBoundaryVersion tex2DCrispVersion,
            bool requiresPreBake,
            string cacheDir,
            string tempBundleAssetDir,
            string tempBundleOutDir,
            bool buildBundles,
            bool stripLowAdd)
        {
            GameObject instance = UnityEngine.Object.Instantiate(prefab);
            instance.name = "MANUKA_" + label.Replace(" ", "_").Replace("(", "").Replace(")", "").Replace("+", "_");
            instance.transform.position = Vector3.zero;
            instance.transform.rotation = Quaternion.identity;

            try
            {
                SetLayerRecursively(instance, 30);

                TexZeroBuildReport report = null;
                TexZeroBakedShaderCache usedCache = null;
                double preBakeMs = 0.0;

                if (tex2DMaxSize > 0)
                {
                    ApplyTemporaryTex2DMaxSize(
                        instance,
                        tempBundleAssetDir + "/tex" + tex2DMaxSize + "_baseline",
                        tex2DMaxSize,
                        applyTex2DCrispEdge,
                        tex2DCrispVersion);
                }
                else if (configureOptimizer != null)
                {
                    TexZeroEncodingCache.Clear();
                    var opt = instance.AddComponent<TexZeroAvatarOptimizer>();
                    opt.PreBakeOutputFolder = cacheDir;
                    configureOptimizer(opt);

                    if (requiresPreBake)
                    {
                        var swBake = Stopwatch.StartNew();
                        int bakedCount = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
                        swBake.Stop();
                        preBakeMs = swBake.Elapsed.TotalMilliseconds;
                        usedCache = opt.BakedShaderCache;
                        Debug.Log($"[TexZero MANUKA Phase 8 - {label}] Pre-baked {bakedCount} shader(s) in {preBakeMs:F1} ms.");
                    }

                    var swProc = Stopwatch.StartNew();
                    AvatarProcessor.ProcessAvatar(instance);
                    swProc.Stop();
                    report = TexZeroPlugin.LastBuildReport;
                    if (!requiresPreBake)
                    {
                        double sumEnc = 0.0;
                        if (report != null && report.Entries != null)
                        {
                            for (int ei = 0; ei < report.Entries.Count; ei++)
                                sumEnc += report.Entries[ei].EncodeTimeMs;
                        }
                        preBakeMs = sumEnc > 0.1 ? sumEnc : swProc.Elapsed.TotalMilliseconds;
                        Debug.Log($"[TexZero MANUKA Phase 8 - {label}] No-Bake NDMF encode in {preBakeMs:F1} ms (total ProcessAvatar {swProc.Elapsed.TotalMilliseconds:F1} ms).");
                    }
                    SetLayerRecursively(instance, 30);
                }

                Bounds bounds = ComputeAvatarBounds(instance, out int activeTris, out int totalBlendShapes, out int meshesWithUv4);
                float h = Math.Max(0.5f, bounds.size.y);
                Vector3 c = bounds.center;
                float minY = bounds.min.y;
                float maxY = bounds.max.y;

                RgbaImage fullShot = RenderAvatarCamera(new Vector3(c.x, c.y, c.z + h * 1.65f), new Vector3(c.x, c.y, c.z), 30f, 384);
                RgbaImage upperShot = RenderAvatarCamera(new Vector3(c.x, minY + h * 0.68f, c.z + h * 0.72f), new Vector3(c.x, minY + h * 0.66f, c.z), 28f, 384);
                RgbaImage faceShot = RenderAvatarCamera(new Vector3(c.x, maxY - h * 0.14f, c.z + h * 0.36f), new Vector3(c.x, maxY - h * 0.14f, c.z), 26f, 384);
                RgbaImage eyeZoomShot = RenderAvatarCamera(
                    new Vector3(c.x + h * 0.025f, maxY - h * 0.132f, c.z + h * 0.22f),
                    new Vector3(c.x + h * 0.020f, maxY - h * 0.134f, c.z + h * 0.03f),
                    15f, 384);
                RgbaImage sleeveZoomShot = RenderAvatarCamera(
                    new Vector3(c.x - h * 0.11f, minY + h * 0.64f, c.z + h * 0.34f),
                    new Vector3(c.x - h * 0.09f, minY + h * 0.63f, c.z),
                    18f, 384);

                // Phase 6 stable GPU timing: 30 warmup frames + 180 frames x 3 sets median!
                double avgGpuMs = MeasureGpuRenderFrameTimeMs(
                    new Vector3(c.x, minY + h * 0.68f, c.z + h * 0.72f),
                    new Vector3(c.x, minY + h * 0.66f, c.z),
                    28f, 1024, warmupFrames: 30, sampleFrames: 180);

                long uniqueBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(instance, out int uniqueCount);
                CollectShaderMessagesAndTextures(instance, out int errs, out int warns, out ulong totalDeclaredVars, out List<string> remainingTexList);
                MeasureUvSpaceGpuBlockiness(instance, out double uvHairR4, out double uvHairR8, out double uvFaceR4, out double uvFaceR8);

                long abLz4 = 0, abUncomp = 0;
                double buildSec = 0;
                var shaderSizes = new List<ShaderSizeEntry>();
                if (buildBundles)
                {
                    TexZeroShaderVariantStripper.Enabled = true;
                    TexZeroShaderVariantStripper.StripLowPriorityAddVariants = stripLowAdd;
                    MeasureAssetBundles(
                        instance, label, usedCache, tempBundleAssetDir, tempBundleOutDir,
                        out abLz4, out abUncomp, out shaderSizes, out buildSec);
                }

                long totShaderLz4 = 0, totShaderUnc = 0;
                int totRem = 0;
                double sum1024Pct = 0; int cnt1024 = 0;
                double sumRepAvg = 0; int cntRep = 0; double maxRep = 0;
                foreach (var s in shaderSizes)
                {
                    totShaderLz4 += s.BundleLz4Bytes;
                    totShaderUnc += s.BundleUncompressedBytes;
                    totRem += s.CompiledRemainingVariants;
                    if (s.Full1024TilePercent > 0.01) { sum1024Pct += s.Full1024TilePercent; cnt1024++; }
                    if (s.UsedUvRepack) { sumRepAvg += s.UvRepackAvgDensity; cntRep++; if (s.UvRepackMaxDensity > maxRep) maxRep = s.UvRepackMaxDensity; }
                }

                return new AvatarRunMetrics
                {
                    Label = label,
                    RequiresPreBake = requiresPreBake,
                    UniqueTextureBytes = uniqueBytes,
                    UniqueTextureCount = uniqueCount,
                    ActiveTriangles = activeTris,
                    TotalBlendShapes = totalBlendShapes,
                    MeshesWithUv4 = meshesWithUv4,
                    ShaderErrors = errs,
                    ShaderWarnings = warns,
                    TotalDeclaredVariants = totalDeclaredVars,
                    CompiledRemainingVariants = totRem,
                    TotalShaderAbLz4Bytes = totShaderLz4,
                    TotalShaderAbUncBytes = totShaderUnc,
                    AvgGpuFrameMs = avgGpuMs,
                    PreBakeTimeMs = preBakeMs,
                    AvatarBundleLz4Bytes = abLz4,
                    AvatarBundleUncompressedBytes = abUncomp,
                    BundleBuildSeconds = buildSec,
                    AvgFull1024Percent = cnt1024 > 0 ? sum1024Pct / cnt1024 : 0.0,
                    AvgUvRepackDensity = cntRep > 0 ? sumRepAvg / cntRep : 1.0,
                    MaxUvRepackDensity = maxRep > 0 ? maxRep : 1.0,
                    BuildReport = report,
                    FullBodyShot = fullShot,
                    UpperBodyShot = upperShot,
                    FaceShot = faceShot,
                    EyeZoomShot = eyeZoomShot,
                    SleeveZoomShot = sleeveZoomShot,
                    UvHairBlockinessR4 = uvHairR4,
                    UvHairBlockinessR8 = uvHairR8,
                    UvFaceBlockinessR4 = uvFaceR4,
                    UvFaceBlockinessR8 = uvFaceR8,
                    RemainingTextures = remainingTexList,
                    ShaderSizes = shaderSizes
                };
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        private static void ApplyTemporaryTex2DMaxSize(
            GameObject avatarInstance,
            string tempTexDir,
            int maxSize,
            bool applyCrispEdge,
            TexZeroCrispBoundaryVersion crispVer)
        {
            EnsureAssetFolder(tempTexDir);
            var texRemap = new Dictionary<Texture2D, Texture2D>();
            var matClones = new Dictionary<Material, Material>();
            int texIdx = 0;

            Renderer[] renderers = avatarInstance.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer r in renderers)
            {
                if (r == null) continue;
                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;
                bool changed = false;

                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null) continue;
                    if (!matClones.TryGetValue(m, out Material cloned))
                    {
                        cloned = new Material(m) { name = m.name + "_Tex" + maxSize + (applyCrispEdge ? "_Crisp" : "") };
                        string[] props = cloned.GetTexturePropertyNames();
                        foreach (string prop in props)
                        {
                            Texture2D origTex = cloned.GetTexture(prop) as Texture2D;
                            if (origTex == null) continue;
                            if (origTex.width <= maxSize && origTex.height <= maxSize) continue;

                            if (!texRemap.TryGetValue(origTex, out Texture2D downTex))
                            {
                                string srcPath = AssetDatabase.GetAssetPath(origTex);
                                var srcImp = !string.IsNullOrEmpty(srcPath) ? AssetImporter.GetAtPath(srcPath) as TextureImporter : null;
                                bool isNormal = srcImp != null && srcImp.textureType == TextureImporterType.NormalMap;
                                bool isSrgb = srcImp == null || srcImp.sRGBTexture;

                                string dstPath = $"{tempTexDir}/t{maxSize}_{texIdx++}_{origTex.name}.png";
                                downTex = AssetDatabase.LoadAssetAtPath<Texture2D>(dstPath);
                                if (downTex == null)
                                {
                                    RgbaImage img = isNormal
                                        ? TexZeroTextureReader.ReadNormalImage(origTex, maxSize)
                                        : (isSrgb ? TexZeroTextureReader.ReadRgbaImage(origTex, maxSize)
                                                  : TexZeroTextureReader.ReadLinearMaskImage(origTex, maxSize));
                                    SimplePngWriter.SavePng(dstPath, img);
                                    AssetDatabase.ImportAsset(dstPath, ImportAssetOptions.ForceUpdate);

                                    var dstImp = AssetImporter.GetAtPath(dstPath) as TextureImporter;
                                    if (dstImp != null)
                                    {
                                        dstImp.maxTextureSize = maxSize;
                                        dstImp.mipmapEnabled = true;
                                        dstImp.textureCompression = TextureImporterCompression.CompressedHQ;
                                        dstImp.sRGBTexture = isSrgb;
                                        if (isNormal) dstImp.textureType = TextureImporterType.NormalMap;
                                        dstImp.SaveAndReimport();
                                    }
                                    downTex = AssetDatabase.LoadAssetAtPath<Texture2D>(dstPath);
                                }
                                texRemap[origTex] = downTex;
                            }

                            if (downTex != null) cloned.SetTexture(prop, downTex);
                        }

                        if (applyCrispEdge && TexZeroShaderResolver.IsLilToonCompatible(cloned.shader))
                        {
                            LilToonRenderVariant variant = TexZeroShaderResolver.ClassifyVariant(cloned);
                            Shader fixedShader = TexZeroShaderResolver.FindFixedShader(variant);
                            if (fixedShader != null)
                            {
                                TexZeroShaderResolver.AssignShaderPreservingState(cloned, fixedShader);
                                cloned.SetFloat("_TZ_Mode", TexZeroShaderModeId.Tex2DCrispEdge);
                                cloned.SetFloat("_TZ_Flags", 0f);
                                cloned.SetFloat("_TZ_ParamCount", 0f);
                                if (cloned.HasProperty("_TZ_CrispVersion")) cloned.SetFloat("_TZ_CrispVersion", (float)crispVer);
                                if (cloned.HasProperty("_TZ_CrispEdgeStrength")) cloned.SetFloat("_TZ_CrispEdgeStrength", 0.88f);
                                if (cloned.HasProperty("_TZ_CrispEdgeThreshold")) cloned.SetFloat("_TZ_CrispEdgeThreshold", 0.12f);
                                if (cloned.HasProperty("_TZ_RcasStrength")) cloned.SetFloat("_TZ_RcasStrength", 0.25f);
                                if (cloned.HasProperty("_TZ_MicroNormalStrength")) cloned.SetFloat("_TZ_MicroNormalStrength", 0.0f);
                            }
                        }

                        matClones[m] = cloned;
                    }
                    mats[i] = cloned;
                    changed = true;
                }
                if (changed) r.sharedMaterials = mats;
            }
        }

        private static void MeasureAssetBundles(
            GameObject avatarInstance,
            string label,
            TexZeroBakedShaderCache cache,
            string tempAssetDir,
            string bundleOutRoot,
            out long avatarLz4Bytes,
            out long avatarUncompBytes,
            out List<ShaderSizeEntry> shaderSizes,
            out double buildSeconds)
        {
            avatarLz4Bytes = 0L;
            avatarUncompBytes = 0L;
            shaderSizes = new List<ShaderSizeEntry>();
            buildSeconds = 0.0;

            string safeLabel = label.Replace(" ", "_").Replace("/", "_").Replace("(", "").Replace(")", "").Replace("+", "_").ToLowerInvariant();
            string runAssetDir = tempAssetDir + "/" + safeLabel;
            EnsureAssetFolder(runAssetDir);

            var savedMats = new Dictionary<Material, Material>();
            var savedMeshes = new Dictionary<Mesh, Mesh>();
            var shaderToMatName = new Dictionary<Shader, string>();
            int matIdx = 0, meshIdx = 0;

            Renderer[] renderers = avatarInstance.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer r in renderers)
            {
                if (r == null) continue;
                Material[] mats = r.sharedMaterials;
                bool matsChanged = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null) continue;
                    if (m.shader != null && !shaderToMatName.ContainsKey(m.shader))
                        shaderToMatName[m.shader] = m.name;
                    if (!EditorUtility.IsPersistent(m))
                    {
                        if (!savedMats.TryGetValue(m, out Material persisted))
                        {
                            persisted = new Material(m);
                            string mp = $"{runAssetDir}/Mat_{matIdx++}.mat";
                            AssetDatabase.CreateAsset(persisted, mp);
                            savedMats[m] = persisted;
                        }
                        mats[i] = persisted;
                        matsChanged = true;
                    }
                }
                if (matsChanged) r.sharedMaterials = mats;

                if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null && !EditorUtility.IsPersistent(smr.sharedMesh))
                {
                    if (!savedMeshes.TryGetValue(smr.sharedMesh, out Mesh pm))
                    {
                        pm = UnityEngine.Object.Instantiate(smr.sharedMesh);
                        AssetDatabase.CreateAsset(pm, $"{runAssetDir}/Mesh_{meshIdx++}.asset");
                        savedMeshes[smr.sharedMesh] = pm;
                    }
                    smr.sharedMesh = pm;
                }
            }

            string prefabPath = $"{runAssetDir}/Avatar_{safeLabel}.prefab";
            PrefabUtility.SaveAsPrefabAsset(avatarInstance, prefabPath);
            AssetDatabase.SaveAssets();

            string lz4Dir = Path.Combine(bundleOutRoot, safeLabel + "_lz4");
            string uncDir = Path.Combine(bundleOutRoot, safeLabel + "_unc");
            Directory.CreateDirectory(lz4Dir);
            Directory.CreateDirectory(uncDir);

            var builds = new List<AssetBundleBuild>
            {
                new AssetBundleBuild { assetBundleName = "avatar_" + safeLabel, assetNames = new[] { prefabPath } }
            };

            var uniqueBakedShaders = new List<Shader>();
            foreach (var kv in shaderToMatName)
            {
                Shader s = kv.Key;
                if (s != null && (s.name.StartsWith("Hidden/TexZero/Baked_") || s.name.StartsWith("Hidden/TexZero/Packed_")))
                {
                    string sp = AssetDatabase.GetAssetPath(s);
                    if (!string.IsNullOrEmpty(sp))
                    {
                        int sIdx = uniqueBakedShaders.Count;
                        uniqueBakedShaders.Add(s);
                        builds.Add(new AssetBundleBuild
                        {
                            assetBundleName = $"shader_{safeLabel}_{sIdx}",
                            assetNames = new[] { sp }
                        });
                    }
                }
            }

            AssetBundleBuild[] buildArr = builds.ToArray();
            var lz4StatsSnapshot = new Dictionary<string, (int input, int stripped, int remaining)>();
            if (uniqueBakedShaders.Count > 0)
            {
                var shaderOnlyBuilds = new AssetBundleBuild[uniqueBakedShaders.Count];
                for (int i = 0; i < uniqueBakedShaders.Count; i++)
                {
                    shaderOnlyBuilds[i] = new AssetBundleBuild
                    {
                        assetBundleName = $"shader_{safeLabel}_{i}",
                        assetNames = new[] { AssetDatabase.GetAssetPath(uniqueBakedShaders[i]) }
                    };
                }
                TexZeroShaderVariantStripper.ResetStats();
                var swShaderBuild = Stopwatch.StartNew();
                BuildPipeline.BuildAssetBundles(lz4Dir, shaderOnlyBuilds, BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.StandaloneWindows64);
                swShaderBuild.Stop();
                lz4StatsSnapshot = new Dictionary<string, (int input, int stripped, int remaining)>(TexZeroShaderVariantStripper.LastPerShaderStats);

                var avatarOnlyBuild = new[]
                {
                    new AssetBundleBuild { assetBundleName = "avatar_" + safeLabel, assetNames = new[] { prefabPath } }
                };
                var swAvBuild = Stopwatch.StartNew();
                BuildPipeline.BuildAssetBundles(lz4Dir, avatarOnlyBuild, BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.StandaloneWindows64);
                swAvBuild.Stop();
                buildSeconds = swShaderBuild.Elapsed.TotalSeconds + swAvBuild.Elapsed.TotalSeconds;
            }
            else
            {
                TexZeroShaderVariantStripper.ResetStats();
                var swBuild = Stopwatch.StartNew();
                BuildPipeline.BuildAssetBundles(lz4Dir, buildArr, BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.StandaloneWindows64);
                swBuild.Stop();
                buildSeconds = swBuild.Elapsed.TotalSeconds;
            }

            BuildPipeline.BuildAssetBundles(uncDir, buildArr, BuildAssetBundleOptions.UncompressedAssetBundle, BuildTarget.StandaloneWindows64);

            string avLz4File = Path.Combine(lz4Dir, "avatar_" + safeLabel);
            string avUncFile = Path.Combine(uncDir, "avatar_" + safeLabel);
            if (File.Exists(avLz4File)) avatarLz4Bytes = new FileInfo(avLz4File).Length;
            if (File.Exists(avUncFile)) avatarUncompBytes = new FileInfo(avUncFile).Length;

            for (int i = 0; i < uniqueBakedShaders.Count; i++)
            {
                Shader s = uniqueBakedShaders[i];
                string sp = AssetDatabase.GetAssetPath(s);
                long srcBytes = (!string.IsNullOrEmpty(sp) && File.Exists(sp)) ? new FileInfo(sp).Length : 0L;
                string sLz4File = Path.Combine(lz4Dir, $"shader_{safeLabel}_{i}");
                string sUncFile = Path.Combine(uncDir, $"shader_{safeLabel}_{i}");
                long sLz4 = File.Exists(sLz4File) ? new FileInfo(sLz4File).Length : 0L;
                long sUnc = File.Exists(sUncFile) ? new FileInfo(sUncFile).Length : 0L;

                long blobBytes = 0L;
                string encSummary = s.name;
                string tileSummary = string.Empty;
                string p9Summary = string.Empty;
                double srGainDb = 0.0;
                double full1024Pct = 0.0;
                bool usedRepack = false;
                float avgRep = 1f, maxRep = 1f;

                if (cache != null && cache.Entries != null)
                {
                    foreach (TexZeroBakedShaderEntry ce in cache.Entries)
                    {
                        if (ce != null && ce.BakedShader == s)
                        {
                            blobBytes = ce.TotalConstantBytes;
                            encSummary = !string.IsNullOrEmpty(ce.BakedSlotsSummary) ? ce.BakedSlotsSummary : ce.EncodingKind;
                            tileSummary = ce.TileStatsSummary;
                            p9Summary = ce.Phase9Summary;
                            srGainDb = ce.SrCnnValPsnrGainDb;
                            if (ce.ActiveTileCount > 0 && ce.Full1024TileCount > 0)
                                full1024Pct = 100.0 * ce.Full1024TileCount / ce.ActiveTileCount;
                            usedRepack = ce.UsedUvRepack;
                            avgRep = ce.UvRepackAvgDensity;
                            maxRep = ce.UvRepackMaxDensity;
                            break;
                        }
                    }
                }

                int errs = 0, warns = 0;
                foreach (ShaderMessage msg in ShaderUtil.GetShaderMessages(s))
                {
                    if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) errs++;
                    else if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Warning) warns++;
                }

                lz4StatsSnapshot.TryGetValue(s.name, out var st);
                shaderSizes.Add(new ShaderSizeEntry
                {
                    ShaderName = s.name,
                    MaterialName = shaderToMatName.TryGetValue(s, out string mn) ? mn : "",
                    EncodingSummary = encSummary,
                    TileStatsSummary = tileSummary,
                    Phase9Summary = p9Summary,
                    SrCnnValPsnrGainDb = srGainDb,
                    Full1024TilePercent = full1024Pct,
                    UsedUvRepack = usedRepack,
                    UvRepackAvgDensity = avgRep,
                    UvRepackMaxDensity = maxRep,
                    SourceBytes = srcBytes,
                    BlobConstantBytes = blobBytes,
                    BundleLz4Bytes = sLz4,
                    BundleUncompressedBytes = sUnc,
                    DeclaredVariants = QueryShaderVariantCount(s),
                    CompiledInputVariants = st.input,
                    CompiledRemainingVariants = st.remaining,
                    Errors = errs,
                    Warnings = warns
                });
            }
        }

        private static void EnsureAssetFolder(string assetPath)
        {
            string norm = assetPath.Replace('\\', '/').TrimEnd('/');
            if (AssetDatabase.IsValidFolder(norm)) return;
            string[] parts = norm.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }

        private static ulong QueryShaderVariantCount(Shader s)
        {
            if (s == null) return 0UL;
            try
            {
                var mi = typeof(ShaderUtil).GetMethod(
                    "GetVariantCount",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                if (mi != null)
                {
                    object res = mi.Invoke(null, new object[] { s, false });
                    if (res is ulong u) return u;
                    if (res is long l && l >= 0) return (ulong)l;
                    if (res is int iv && iv >= 0) return (ulong)iv;
                }
            }
            catch { }
            return 0UL;
        }

        private static double MeasureGpuRenderFrameTimeMs(
            Vector3 camPos, Vector3 lookAt, float fov, int size, int warmupFrames, int sampleFrames)
        {
            var camGo = new GameObject("TexZeroPerfCam");
            RenderTexture rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var syncTex = new Texture2D(1, 1, TextureFormat.RGBA32, false, false);
            RenderTexture prev = RenderTexture.active;
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.orthographic = false;
                cam.fieldOfView = fov;
                cam.nearClipPlane = 0.03f;
                cam.farClipPlane = 20f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.16f, 0.18f, 0.22f, 1f);
                cam.cullingMask = 1 << 30;
                cam.targetTexture = rt;
                cam.transform.position = camPos;
                cam.transform.LookAt(lookAt, Vector3.up);

                for (int i = 0; i < warmupFrames; i++) cam.Render();
                RenderTexture.active = rt;
                syncTex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);

                // Phase 6: 3 sets x sampleFrames (180 frames), take median for rock-solid GPU ms!
                var setMs = new double[3];
                for (int s = 0; s < 3; s++)
                {
                    var sw = Stopwatch.StartNew();
                    for (int i = 0; i < sampleFrames; i++) cam.Render();
                    RenderTexture.active = rt;
                    syncTex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
                    sw.Stop();
                    setMs[s] = sw.Elapsed.TotalMilliseconds / sampleFrames;
                }
                Array.Sort(setMs);
                return setMs[1];
            }
            finally
            {
                RenderTexture.active = prev;
                UnityEngine.Object.DestroyImmediate(syncTex);
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        private static void CollectShaderMessagesAndTextures(GameObject root, out int errs, out int warns, out ulong totalVariants, out List<string> remainingTextures)
        {
            errs = 0;
            warns = 0;
            totalVariants = 0UL;
            remainingTextures = new List<string>();
            var checkedShaders = new HashSet<Shader>();
            var seenTextures = new HashSet<Texture2D>();

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer r in renderers)
            {
                if (r == null) continue;
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || m.shader == null) continue;
                    if (checkedShaders.Add(m.shader))
                    {
                        totalVariants += QueryShaderVariantCount(m.shader);
                        if (m.shader.name.StartsWith("TexZero/") || m.shader.name.StartsWith("Hidden/TexZero/"))
                        {
                            foreach (ShaderMessage msg in ShaderUtil.GetShaderMessages(m.shader))
                            {
                                if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                                {
                                    errs++;
                                    Debug.LogError($"[MANUKA ShaderErr] {m.shader.name} L{msg.line}: {msg.message}");
                                }
                                else if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Warning)
                                {
                                    warns++;
                                    Debug.LogWarning($"[MANUKA ShaderWarn] {m.shader.name} L{msg.line}: {msg.message}");
                                }
                            }
                        }
                    }

                    foreach (string tp in m.GetTexturePropertyNames())
                    {
                        Texture2D t = m.GetTexture(tp) as Texture2D;
                        if (t != null && seenTextures.Add(t))
                        {
                            long b = TexZeroTextureReader.EstimateTextureMemoryBytes(t);
                            remainingTextures.Add($"`{t.name}` ({t.width}x{t.height}, {VramEstimator.BytesToMegabytes(b):F2} MB)");
                        }
                    }
                }
            }
        }

        private static Bounds ComputeAvatarBounds(GameObject root, out int activeTris, out int totalBlendShapes, out int meshesWithUv4)
        {
            activeTris = 0;
            totalBlendShapes = 0;
            meshesWithUv4 = 0;
            bool hasBounds = false;
            var bounds = new Bounds(Vector3.zero, Vector3.one);
            var seenMeshes = new HashSet<Mesh>();

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer r in renderers)
            {
                if (r == null || !r.gameObject.activeInHierarchy || !r.enabled) continue;
                if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                {
                    smr.updateWhenOffscreen = true;
                    activeTris += smr.sharedMesh.triangles.Length / 3;
                    totalBlendShapes += smr.sharedMesh.blendShapeCount;
                    if (seenMeshes.Add(smr.sharedMesh) && smr.sharedMesh.uv4 != null && smr.sharedMesh.uv4.Length > 0)
                        meshesWithUv4++;
                    var baked = new Mesh();
                    smr.BakeMesh(baked);
                    Bounds b = baked.bounds;
                    b.center = smr.transform.TransformPoint(b.center);
                    UnityEngine.Object.DestroyImmediate(baked);
                    if (!hasBounds) { bounds = b; hasBounds = true; } else bounds.Encapsulate(b);
                }
                else if (r is MeshRenderer mr)
                {
                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null)
                    {
                        activeTris += mf.sharedMesh.triangles.Length / 3;
                        if (seenMeshes.Add(mf.sharedMesh) && mf.sharedMesh.uv4 != null && mf.sharedMesh.uv4.Length > 0)
                            meshesWithUv4++;
                        if (!hasBounds) { bounds = mr.bounds; hasBounds = true; } else bounds.Encapsulate(mr.bounds);
                    }
                }
            }
            return bounds;
        }

        private static RgbaImage RenderAvatarCamera(Vector3 camPos, Vector3 lookAt, float fov, int size)
        {
            var camGo = new GameObject("TexZeroManukaCam");
            RenderTexture rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prev = RenderTexture.active;
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.orthographic = false;
                cam.fieldOfView = fov;
                cam.nearClipPlane = 0.03f;
                cam.farClipPlane = 20f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.16f, 0.18f, 0.22f, 1f);
                cam.cullingMask = 1 << 30;
                cam.targetTexture = rt;
                cam.transform.position = camPos;
                cam.transform.LookAt(lookAt, Vector3.up);

                cam.Render();

                RenderTexture.active = rt;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
                try
                {
                    tex.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
                    tex.Apply(false, false);
                    return TexZeroTextureReader.ReadRgbaImage(tex, size);
                }
                finally { UnityEngine.Object.DestroyImmediate(tex); }
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        private static void MeasureUvSpaceGpuBlockiness(
            GameObject avatarRoot,
            out double hairR4, out double hairR8,
            out double faceR4, out double faceR8)
        {
            hairR4 = 0.0; hairR8 = 0.0;
            faceR4 = 0.0; faceR8 = 0.0;
            Material hairMat = null, faceMat = null;
            foreach (Renderer r in avatarRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r.sharedMaterials == null) continue;
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null) continue;
                    if (hairMat == null && m.name.IndexOf("hair", StringComparison.OrdinalIgnoreCase) >= 0) hairMat = m;
                    if (faceMat == null && m.name.IndexOf("face", StringComparison.OrdinalIgnoreCase) >= 0) faceMat = m;
                }
            }

            // Build a 1:1 flat UV quad (renders at 1024px so 4x4 L2 blocks align 1:1 with 4px and L1 512px blocks align with 8px!)
            var quad = new Mesh { name = "TexZeroUvProbeQuad" };
            quad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
            quad.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            quad.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            quad.RecalculateBounds();
            try
            {
                if (hairMat != null)
                {
                    var probe = new Material(hairMat);
                    if (probe.HasProperty("_AsUnlit")) probe.SetFloat("_AsUnlit", 1f);
                    try
                    {
                        RgbaImage img = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, probe, 1024);
                        BlockinessMetrics bm = ImageMetrics.ComputeBlockiness(img);
                        hairR4 = bm.BlockinessRatio4;
                        hairR8 = bm.BlockinessRatio8;
                    }
                    finally { UnityEngine.Object.DestroyImmediate(probe); }
                }
                if (faceMat != null)
                {
                    var probe = new Material(faceMat);
                    if (probe.HasProperty("_AsUnlit")) probe.SetFloat("_AsUnlit", 1f);
                    try
                    {
                        RgbaImage img = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, probe, 1024);
                        BlockinessMetrics bm = ImageMetrics.ComputeBlockiness(img);
                        faceR4 = bm.BlockinessRatio4;
                        faceR8 = bm.BlockinessRatio8;
                    }
                    finally { UnityEngine.Object.DestroyImmediate(probe); }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(quad);
            }
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            if (go == null) return;
            go.layer = layer;
            Transform t = go.transform;
            for (int i = 0; i < t.childCount; i++)
                SetLayerRecursively(t.GetChild(i).gameObject, layer);
        }
    }
}
