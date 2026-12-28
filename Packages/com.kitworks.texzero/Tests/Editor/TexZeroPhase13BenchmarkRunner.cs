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
    /// Phase 13 Real-Avatar &amp; Edge-Case 3D RTX 3090 Ti Verification Runner:
    /// 1. RunManukaEdgeCaseVerification: MANUKA with Manuka_option enabled (verifying 0 fallback, 0 err / 0 warn,
    ///    AutoHybridZeroTex 0.00 MB, HybridFaceTex2D 512, Tex2DCrispEdge 512, plus Quest SkipOnMobile &amp; DownscaleOnly)
    ///    -> exports Benchmarks/manuka_phase13_edgecases.png + metrics JSON.
    /// 2. RunOtherAvatarsVerification: Runs on real third-party avatars (e.g. Chocolat, rurune, and MA/AAO kaihen prefabs
    ///    when locally available in a review project) -> exports Benchmarks/other_avatar_phase13_comparison.png + metrics JSON.
    /// </summary>
    public static class TexZeroPhase13BenchmarkRunner
    {
        private const string DefaultManukaPrefab = "Assets/ThirdParty_LocalOnly/MANUKA/Prefab/MANUKA_lilToon.prefab";

        [Serializable]
        public sealed class AvatarModeResult
        {
            public string AvatarName;
            public string ModeLabel;
            public int LilToonMaterialCount;
            public int ConvertedMaterials;
            public int FallbackMaterials;
            public int GuardedMaterials;
            public int SkippedNonLilToonCount;
            public long OriginalVramBytes;
            public long FinalVramBytes;
            public int FinalUniqueTexCount;
            public int ActiveTriangles;
            public int TotalBlendShapes;
            public int MeshesWithUv4;
            public int ShaderErrors;
            public int ShaderWarnings;
            public double PreBakeMs;
            public double ProcessMs;
            public double FullPsnrDb;
            public double FullSsim;
            public double FacePsnrDb;
            public double FaceSsim;
            public double EyePsnrDb;
            public double EyeSsim;
            public List<string> MaterialLines = new List<string>();
        }

        [Serializable]
        public sealed class Phase13SummaryPayload
        {
            public string UnityVersion;
            public string GpuName;
            public string ColorSpace;
            public List<AvatarModeResult> Results = new List<AvatarModeResult>();
        }

        public static void RunManukaEdgeCaseFromCommandLine()
        {
            string prefabPath = Environment.GetEnvironmentVariable("TEXZERO_AVATAR_PREFAB");
            if (string.IsNullOrEmpty(prefabPath)) prefabPath = DefaultManukaPrefab;

            string imageOut = Environment.GetEnvironmentVariable("TEXZERO_P13_IMAGE_OUT");
            if (string.IsNullOrEmpty(imageOut)) imageOut = Path.GetFullPath("Benchmarks/manuka_phase13_edgecases.png");

            string jsonOut = Environment.GetEnvironmentVariable("TEXZERO_P13_JSON_OUT");
            if (string.IsNullOrEmpty(jsonOut)) jsonOut = Path.GetFullPath("Benchmarks/manuka_phase13_metrics.json");

            RunManukaEdgeCase(prefabPath, imageOut, jsonOut);
        }

        public static void RunOtherAvatarsFromCommandLine()
        {
            string avatarListEnv = Environment.GetEnvironmentVariable("TEXZERO_P13_OTHER_AVATARS");
            string imageOut = Environment.GetEnvironmentVariable("TEXZERO_P13_IMAGE_OUT");
            if (string.IsNullOrEmpty(imageOut)) imageOut = Path.GetFullPath("Benchmarks/other_avatar_phase13_comparison.png");

            string jsonOut = Environment.GetEnvironmentVariable("TEXZERO_P13_JSON_OUT");
            if (string.IsNullOrEmpty(jsonOut)) jsonOut = Path.GetFullPath("Benchmarks/other_avatar_phase13_metrics.json");

            string[] prefabs = string.IsNullOrEmpty(avatarListEnv)
                ? new[]
                {
                    "Assets/Amatousagi/Chocolat/Chocolat.prefab",
                    "Assets/IKUSIA/rurune/Prefab/rurune.prefab",
                    "Assets/Amatousagi/Chocolat/Kaihen_prefab/Chocolat_kaihen.prefab"
                }
                : avatarListEnv.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);

            RunOtherAvatars(prefabs, imageOut, jsonOut);
        }

        public static void RunManukaEdgeCase(string prefabAssetPath, string pngOutPath, string jsonOutPath)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabAssetPath);
            if (prefab == null)
                throw new FileNotFoundException("MANUKA prefab not found: " + prefabAssetPath);

            const string cacheRoot = "Assets/TexZeroPhase13ManukaCache";
            var summary = CreateBaseSummary();
            GameObject keyLight = null, fillLight = null;
            try
            {
                SetupStudioLights(out keyLight, out fillLight);

                // Run 4 visual columns on MANUKA (with Manuka_option explicitly activated so option parts render & verify!)
                var orig = EvaluateAvatarMode(prefab, "MANUKA(+Option)", "ORIGINAL", activateAllChildren: true,
                    configure: null, requiresPreBake: false, cacheRoot + "/orig", out RgbaImage[] origShots);
                summary.Results.Add(orig);

                var autoHyb = EvaluateAvatarMode(prefab, "MANUKA(+Option)", "AUTOHYBRID 0MB", activateAllChildren: true,
                    configure: opt => ConfigurePhase12Hybrid(opt, TexZeroMode.AutoHybridZeroTex, TexZeroTex2DTargetResolution.Max512),
                    requiresPreBake: true, cacheRoot + "/autohybrid", out RgbaImage[] hybShots);
                ComputeShotsMetrics(origShots, hybShots, autoHyb);
                summary.Results.Add(autoHyb);

                var hybFace512 = EvaluateAvatarMode(prefab, "MANUKA(+Option)", "HYB FACE512", activateAllChildren: true,
                    configure: opt => ConfigurePhase12Hybrid(opt, TexZeroMode.HybridFaceTex2D_ZeroRest, TexZeroTex2DTargetResolution.Max512),
                    requiresPreBake: true, cacheRoot + "/hybface512", out RgbaImage[] hfShots);
                ComputeShotsMetrics(origShots, hfShots, hybFace512);
                summary.Results.Add(hybFace512);

                var tex2d512 = EvaluateAvatarMode(prefab, "MANUKA(+Option)", "T2D 512 CRISP", activateAllChildren: true,
                    configure: opt =>
                    {
                        opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.PracticalAuto);
                        opt.DefaultMainTexMode = TexZeroMode.Tex2DCrispEdge;
                        opt.DefaultTex2DCrispTargetRes = TexZeroTex2DTargetResolution.Max512;
                        opt.EnableCrispColorBoundary = true;
                        opt.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
                        opt.CrispEdgeStrength = 0.85f;
                        opt.CrispEdgeThreshold = 0.12f;
                    },
                    requiresPreBake: false, cacheRoot + "/t2d512", out RgbaImage[] t2dShots);
                ComputeShotsMetrics(origShots, t2dShots, tex2d512);
                summary.Results.Add(tex2d512);

                // Also verify Quest Android SkipOnMobile & DownscaleTexturesOnlyOnMobile on real MANUKA!
                TexZeroPlugin.DiagnosticBuildTargetOverride = BuildTarget.Android;
                try
                {
                    var questSkip = EvaluateAvatarMode(prefab, "MANUKA(Quest)", "QUEST SKIP", activateAllChildren: true,
                        configure: opt =>
                        {
                            ConfigurePhase12Hybrid(opt, TexZeroMode.AutoHybridZeroTex, TexZeroTex2DTargetResolution.Max512);
                            opt.MobileBuildPolicy = TexZeroMobileBuildPolicy.SkipOnMobile;
                        },
                        requiresPreBake: false, cacheRoot + "/qskip", out _);
                    summary.Results.Add(questSkip);

                    var questDown = EvaluateAvatarMode(prefab, "MANUKA(Quest)", "QUEST DOWN 512", activateAllChildren: true,
                        configure: opt =>
                        {
                            ConfigurePhase12Hybrid(opt, TexZeroMode.AutoHybridZeroTex, TexZeroTex2DTargetResolution.Max512);
                            opt.MobileBuildPolicy = TexZeroMobileBuildPolicy.DownscaleTexturesOnlyOnMobile;
                            opt.MobileDownscaleMaxSize = TexZeroMobileTextureMaxSize.Max512;
                        },
                        requiresPreBake: false, cacheRoot + "/qdown", out RgbaImage[] qdShots);
                    ComputeShotsMetrics(origShots, qdShots, questDown);
                    summary.Results.Add(questDown);

                    // Save 5-column x 3-row comparison PNG (Full / Face / Eye Zoom)
                    SaveGrid(
                        pngOutPath,
                        new[] { "FULL BODY", "FACE CLOSEUP", "EYE/OPTION ZOOM" },
                        new[] { "ORIG 40MB", "AUTOHYBRID 0MB", "HYB FACE512", "T2D 512 CRISP", "QUEST DOWN512" },
                        new[] { origShots, hybShots, hfShots, t2dShots, qdShots },
                        new[] { orig, autoHyb, hybFace512, tex2d512, questDown });
                }
                finally
                {
                    TexZeroPlugin.DiagnosticBuildTargetOverride = null;
                }

                WriteSummaryJson(jsonOutPath, summary);
            }
            finally
            {
                if (keyLight != null) UnityEngine.Object.DestroyImmediate(keyLight);
                if (fillLight != null) UnityEngine.Object.DestroyImmediate(fillLight);
                if (AssetDatabase.IsValidFolder(cacheRoot)) AssetDatabase.DeleteAsset(cacheRoot);
            }
        }

        public static void RunOtherAvatars(string[] prefabAssetPaths, string pngOutPath, string jsonOutPath)
        {
            const string cacheRoot = "Assets/TexZeroPhase13OtherCache";
            var summary = CreateBaseSummary();
            GameObject keyLight = null, fillLight = null;
            var allRowLabels = new List<string>();
            var allShotSets = new List<(RgbaImage[] orig, RgbaImage[] autoHyb, RgbaImage[] hybFace, RgbaImage[] t2d)>();
            var allResultSets = new List<(AvatarModeResult orig, AvatarModeResult autoHyb, AvatarModeResult hybFace, AvatarModeResult t2d)>();

            try
            {
                SetupStudioLights(out keyLight, out fillLight);

                for (int i = 0; i < prefabAssetPaths.Length; i++)
                {
                    string path = prefabAssetPaths[i].Trim();
                    if (string.IsNullOrEmpty(path)) continue;
                    GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null)
                    {
                        Debug.LogWarning("[TexZero Phase 13] Skipping missing avatar prefab: " + path);
                        continue;
                    }

                    string avName = Path.GetFileNameWithoutExtension(path);
                    string safeName = avName.Replace(" ", "_");

                    var orig = EvaluateAvatarMode(prefab, avName, "ORIGINAL", activateAllChildren: false,
                        configure: null, requiresPreBake: false, $"{cacheRoot}/{safeName}_orig", out RgbaImage[] origShots);
                    summary.Results.Add(orig);

                    var autoHyb = EvaluateAvatarMode(prefab, avName, "AUTOHYBRID 0MB", activateAllChildren: false,
                        configure: opt => ConfigurePhase12Hybrid(opt, TexZeroMode.AutoHybridZeroTex, TexZeroTex2DTargetResolution.Max512),
                        requiresPreBake: true, $"{cacheRoot}/{safeName}_hyb0", out RgbaImage[] hybShots);
                    ComputeShotsMetrics(origShots, hybShots, autoHyb);
                    summary.Results.Add(autoHyb);

                    var hybFace = EvaluateAvatarMode(prefab, avName, "HYB FACE512", activateAllChildren: false,
                        configure: opt => ConfigurePhase12Hybrid(opt, TexZeroMode.HybridFaceTex2D_ZeroRest, TexZeroTex2DTargetResolution.Max512),
                        requiresPreBake: true, $"{cacheRoot}/{safeName}_hf512", out RgbaImage[] hfShots);
                    ComputeShotsMetrics(origShots, hfShots, hybFace);
                    summary.Results.Add(hybFace);

                    var t2d = EvaluateAvatarMode(prefab, avName, "T2D 512 CRISP", activateAllChildren: false,
                        configure: opt =>
                        {
                            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.PracticalAuto);
                            opt.DefaultMainTexMode = TexZeroMode.Tex2DCrispEdge;
                            opt.DefaultTex2DCrispTargetRes = TexZeroTex2DTargetResolution.Max512;
                            opt.EnableCrispColorBoundary = true;
                            opt.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
                            opt.CrispEdgeStrength = 0.85f;
                            opt.CrispEdgeThreshold = 0.12f;
                        },
                        requiresPreBake: false, $"{cacheRoot}/{safeName}_t2d512", out RgbaImage[] t2dShots);
                    ComputeShotsMetrics(origShots, t2dShots, t2d);
                    summary.Results.Add(t2d);

                    allRowLabels.Add(avName.ToUpperInvariant() + " FULL");
                    allRowLabels.Add(avName.ToUpperInvariant() + " FACE");
                    allShotSets.Add((origShots, hybShots, hfShots, t2dShots));
                    allResultSets.Add((orig, autoHyb, hybFace, t2d));
                }

                // Compose multi-avatar 4-column comparison grid (2 rows per avatar: Full Body + Face Closeup)
                if (allShotSets.Count > 0)
                {
                    int rows = allShotSets.Count * 2;
                    string[] colLabels = { "ORIGINAL", "AUTOHYBRID 0MB", "HYB FACE512", "T2D 512 CRISP" };
                    var cells = new RgbaImage[rows, 4];
                    var subs = new string[rows, 4];

                    for (int a = 0; a < allShotSets.Count; a++)
                    {
                        int rFull = a * 2;
                        int rFace = a * 2 + 1;
                        var s = allShotSets[a];
                        var m = allResultSets[a];

                        cells[rFull, 0] = s.orig[0]; cells[rFull, 1] = s.autoHyb[0]; cells[rFull, 2] = s.hybFace[0]; cells[rFull, 3] = s.t2d[0];
                        cells[rFace, 0] = s.orig[1]; cells[rFace, 1] = s.autoHyb[1]; cells[rFace, 2] = s.hybFace[1]; cells[rFace, 3] = s.t2d[1];

                        subs[rFull, 0] = $"{VramEstimator.BytesToMegabytes(m.orig.FinalVramBytes):F1}MB {m.orig.FinalUniqueTexCount}T";
                        subs[rFull, 1] = $"{VramEstimator.BytesToMegabytes(m.autoHyb.FinalVramBytes):F2}MB FB:{m.autoHyb.FallbackMaterials} {m.autoHyb.FullPsnrDb:F1}DB";
                        subs[rFull, 2] = $"{VramEstimator.BytesToMegabytes(m.hybFace.FinalVramBytes):F2}MB FB:{m.hybFace.FallbackMaterials} {m.hybFace.FullPsnrDb:F1}DB";
                        subs[rFull, 3] = $"{VramEstimator.BytesToMegabytes(m.t2d.FinalVramBytes):F2}MB {m.t2d.FullPsnrDb:F1}DB";

                        subs[rFace, 0] = $"BS:{m.orig.TotalBlendShapes} REF";
                        subs[rFace, 1] = $"FC {m.autoHyb.FacePsnrDb:F1}DB BS:{m.autoHyb.TotalBlendShapes}";
                        subs[rFace, 2] = $"FC {m.hybFace.FacePsnrDb:F1}DB BS:{m.hybFace.TotalBlendShapes}";
                        subs[rFace, 3] = $"FC {m.t2d.FacePsnrDb:F1}DB BS:{m.t2d.TotalBlendShapes}";
                    }

                    string outDir = Path.GetDirectoryName(pngOutPath);
                    if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
                    RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(allRowLabels.ToArray(), colLabels, cells, subs, cellSize: 384);
                    SimplePngWriter.SavePng(pngOutPath, sheet);
                    Debug.Log("[TexZero Phase 13] Saved multi-avatar PNG: " + pngOutPath);
                }

                WriteSummaryJson(jsonOutPath, summary);
            }
            finally
            {
                if (keyLight != null) UnityEngine.Object.DestroyImmediate(keyLight);
                if (fillLight != null) UnityEngine.Object.DestroyImmediate(fillLight);
                if (AssetDatabase.IsValidFolder(cacheRoot)) AssetDatabase.DeleteAsset(cacheRoot);
            }
        }

        private static void ConfigurePhase12Hybrid(TexZeroAvatarOptimizer opt, TexZeroMode mode, TexZeroTex2DTargetResolution focalRes)
        {
            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            opt.QualityPreset = TexZeroQualityPreset.Balanced;
            opt.DefaultMainTexMode = mode;
            opt.HybridFocalTex2DResolution = focalRes;
            opt.DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
            opt.EnableImportanceUvRepack = true;
            opt.UvRepackChannelMode = TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures;
            opt.EnableAntiMosaic = true;
            opt.AntiMosaicStrength = 0.85f;
            opt.GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
            opt.SuperResMode = TexZeroSuperResMode.RcasOnly;
            opt.SuperResStrength = 0.45f;
            opt.MicroNormalStrength = 0.35f;
            opt.ProceduralDetailMode = TexZeroProceduralDetailMode.AutoByMaterial;
            opt.ProceduralDetailStrength = 0.45f;
            opt.ProceduralDetailFastApprox = true;
            opt.EnableCrispColorBoundary = true;
            opt.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
            opt.CrispEdgeStrength = 0.85f;
            opt.CrispEdgeThreshold = 0.12f;
            opt.RespectAnimatorGuards = true;
            opt.EnableActiveUvCrop = true;
        }

        private static AvatarModeResult EvaluateAvatarMode(
            GameObject prefab,
            string avatarName,
            string label,
            bool activateAllChildren,
            Action<TexZeroAvatarOptimizer> configure,
            bool requiresPreBake,
            string cacheDir,
            out RgbaImage[] shots)
        {
            GameObject instance = UnityEngine.Object.Instantiate(prefab);
            instance.name = avatarName + "_" + label.Replace(" ", "_");
            instance.transform.position = Vector3.zero;
            instance.transform.rotation = Quaternion.identity;

            try
            {
                if (activateAllChildren)
                {
                    foreach (Transform t in instance.GetComponentsInChildren<Transform>(true))
                    {
                        if (t != null && t.name.IndexOf("option", StringComparison.OrdinalIgnoreCase) >= 0)
                            t.gameObject.SetActive(true);
                    }
                }

                SetLayerRecursively(instance, 30);
                long origBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(instance, out _);
                double preBakeMs = 0.0, procMs = 0.0;
                TexZeroBuildReport report = null;

                if (configure != null)
                {
                    TexZeroEncodingCache.Clear();
                    var opt = instance.AddComponent<TexZeroAvatarOptimizer>();
                    opt.PreBakeOutputFolder = cacheDir;
                    configure(opt);

                    if (requiresPreBake)
                    {
                        var swBake = Stopwatch.StartNew();
                        TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
                        swBake.Stop();
                        preBakeMs = swBake.Elapsed.TotalMilliseconds;
                    }

                    var swProc = Stopwatch.StartNew();
                    AvatarProcessor.ProcessAvatar(instance);
                    swProc.Stop();
                    procMs = swProc.Elapsed.TotalMilliseconds;
                    report = TexZeroPlugin.LastBuildReport;
                    SetLayerRecursively(instance, 30);
                }
                else
                {
                    // Run baseline NDMF (MA/AAO if present, without TexZero) so Original comparison is apples-to-apples!
                    AvatarProcessor.ProcessAvatar(instance);
                    SetLayerRecursively(instance, 30);
                }

                Bounds bounds = ComputeAvatarBounds(instance, out int activeTris, out int totalBs, out int uv4Meshes);
                float h = Math.Max(0.5f, bounds.size.y);
                Vector3 c = bounds.center;
                float maxY = bounds.max.y;

                RgbaImage fullShot = RenderCam(new Vector3(c.x, c.y, c.z + h * 1.65f), new Vector3(c.x, c.y, c.z), 30f, 384);
                RgbaImage faceShot = RenderCam(new Vector3(c.x, maxY - h * 0.14f, c.z + h * 0.36f), new Vector3(c.x, maxY - h * 0.14f, c.z), 26f, 384);
                RgbaImage eyeShot = RenderCam(
                    new Vector3(c.x + h * 0.025f, maxY - h * 0.132f, c.z + h * 0.22f),
                    new Vector3(c.x + h * 0.020f, maxY - h * 0.134f, c.z + h * 0.03f),
                    15f, 384);
                shots = new[] { fullShot, faceShot, eyeShot };

                long finalBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(instance, out int finalTexCount);
                CheckShaderMessages(instance, out int errs, out int warns);

                var res = new AvatarModeResult
                {
                    AvatarName = avatarName,
                    ModeLabel = label,
                    LilToonMaterialCount = report != null ? report.Entries.Count : 0,
                    ConvertedMaterials = report != null ? report.ConvertedMaterials : 0,
                    FallbackMaterials = report != null ? report.FallbackMaterials : 0,
                    GuardedMaterials = report != null ? report.GuardedMaterials : 0,
                    SkippedNonLilToonCount = report != null ? report.SkippedNonLilToonMaterials.Count : 0,
                    OriginalVramBytes = origBytes,
                    FinalVramBytes = finalBytes,
                    FinalUniqueTexCount = finalTexCount,
                    ActiveTriangles = activeTris,
                    TotalBlendShapes = totalBs,
                    MeshesWithUv4 = uv4Meshes,
                    ShaderErrors = errs,
                    ShaderWarnings = warns,
                    PreBakeMs = preBakeMs,
                    ProcessMs = procMs
                };

                if (report != null)
                {
                    foreach (TexZeroMaterialReportEntry e in report.Entries)
                    {
                        res.MaterialLines.Add(
                            $"{e.MaterialName} -> {e.AppliedMode} (fallback={e.UsedFallback}, guard={e.GuardTriggered}, " +
                            $"{VramEstimator.BytesToMegabytes(e.OriginalTextureBytes):F2}->{VramEstimator.BytesToMegabytes(e.FinalTextureBytes):F2} MB): {e.Note}");
                    }
                }

                Debug.Log(
                    $"[TexZero Phase 13] {avatarName} | {label}: VRAM {VramEstimator.BytesToMegabytes(origBytes):F2} -> {VramEstimator.BytesToMegabytes(finalBytes):F2} MB " +
                    $"({finalTexCount} tex), conv={res.ConvertedMaterials}, fallback={res.FallbackMaterials}, guard={res.GuardedMaterials}, " +
                    $"skipNonLil={res.SkippedNonLilToonCount}, tris={activeTris}, BS={totalBs}, uv4={uv4Meshes}, err={errs}, warn={warns}");
                return res;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        private static void ComputeShotsMetrics(RgbaImage[] origShots, RgbaImage[] candShots, AvatarModeResult res)
        {
            QualityMetrics q0 = ImageMetrics.Compute(origShots[0], candShots[0]);
            QualityMetrics q1 = ImageMetrics.Compute(origShots[1], candShots[1]);
            QualityMetrics q2 = ImageMetrics.Compute(origShots[2], candShots[2]);
            res.FullPsnrDb = q0.PsnrRgbDb; res.FullSsim = q0.Ssim;
            res.FacePsnrDb = q1.PsnrRgbDb; res.FaceSsim = q1.Ssim;
            res.EyePsnrDb = q2.PsnrRgbDb; res.EyeSsim = q2.Ssim;
        }

        private static void SaveGrid(string outPath, string[] rowLabels, string[] colLabels, RgbaImage[][] colShots, AvatarModeResult[] colMetrics)
        {
            int rows = rowLabels.Length;
            int cols = colLabels.Length;
            var cells = new RgbaImage[rows, cols];
            var subs = new string[rows, cols];
            for (int c = 0; c < cols; c++)
            {
                for (int r = 0; r < rows; r++)
                    cells[r, c] = colShots[c][r];
                var m = colMetrics[c];
                double mb = VramEstimator.BytesToMegabytes(m.FinalVramBytes);
                if (c == 0)
                {
                    subs[0, c] = $"{mb:F2}MB {m.FinalUniqueTexCount}TEX";
                    subs[1, c] = $"BS:{m.TotalBlendShapes}";
                    subs[2, c] = $"TRIS:{m.ActiveTriangles}";
                }
                else
                {
                    subs[0, c] = $"{mb:F2}MB FB:{m.FallbackMaterials} {m.FullPsnrDb:F1}DB";
                    subs[1, c] = $"FC {m.FacePsnrDb:F1}DB SSIM:{m.FaceSsim:F3}";
                    subs[2, c] = $"EYE {m.EyePsnrDb:F1}DB E:{m.ShaderErrors}/W:{m.ShaderWarnings}";
                }
            }
            string dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, cells, subs, cellSize: 384);
            SimplePngWriter.SavePng(outPath, sheet);
            Debug.Log("[TexZero Phase 13] Saved comparison PNG: " + outPath);
        }

        private static Phase13SummaryPayload CreateBaseSummary() => new Phase13SummaryPayload
        {
            UnityVersion = Application.unityVersion,
            GpuName = SystemInfo.graphicsDeviceName,
            ColorSpace = QualitySettings.activeColorSpace.ToString()
        };

        private static void WriteSummaryJson(string jsonOutPath, Phase13SummaryPayload payload)
        {
            string dir = Path.GetDirectoryName(jsonOutPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(jsonOutPath, JsonUtility.ToJson(payload, true), new UTF8Encoding(false));
            Debug.Log("[TexZero Phase 13] Saved metrics JSON: " + jsonOutPath);
        }

        private static void SetupStudioLights(out GameObject keyGo, out GameObject fillGo)
        {
            keyGo = new GameObject("P13KeyLight");
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.15f;
            key.color = new Color(1.0f, 0.98f, 0.96f);
            keyGo.transform.rotation = Quaternion.Euler(28f, 155f, 0f);

            fillGo = new GameObject("P13FillLight");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.45f;
            fill.color = new Color(0.88f, 0.92f, 1.0f);
            fillGo.transform.rotation = Quaternion.Euler(12f, -145f, 0f);

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.48f);
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            if (go == null) return;
            go.layer = layer;
            foreach (Transform child in go.transform)
                SetLayerRecursively(child.gameObject, layer);
        }

        private static Bounds ComputeAvatarBounds(GameObject root, out int activeTris, out int totalBlendShapes, out int meshesWithUv4)
        {
            activeTris = 0;
            totalBlendShapes = 0;
            meshesWithUv4 = 0;
            bool hasBounds = false;
            var bounds = new Bounds(Vector3.zero, Vector3.one);
            var seenMeshes = new HashSet<Mesh>();

            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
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

        private static RgbaImage RenderCam(Vector3 camPos, Vector3 lookAt, float fov, int size)
        {
            var camGo = new GameObject("P13BenchCam");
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
                finally
                {
                    UnityEngine.Object.DestroyImmediate(tex);
                }
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        private static void CheckShaderMessages(GameObject root, out int errs, out int warns)
        {
            errs = 0;
            warns = 0;
            var checkedShaders = new HashSet<Shader>();
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || m.shader == null || !checkedShaders.Add(m.shader)) continue;
                    if (m.shader.name.StartsWith("TexZero/") || m.shader.name.StartsWith("Hidden/TexZero/"))
                    {
                        foreach (ShaderMessage msg in ShaderUtil.GetShaderMessages(m.shader))
                        {
                            if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) errs++;
                            else if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Warning) warns++;
                        }
                    }
                }
            }
        }
    }
}
